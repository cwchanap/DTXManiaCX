using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Config;
using DTXMania.VideoRecorder.Media;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// HPA-1019 Task 1 vertical slice: the render-mode process drives the prepared
/// chart journey through the real stages at a fixed 60 fps and writes a
/// video-only MP4. Audio assertions arrive in the next step.
/// </summary>
[Trait("Category", "E2E")]
public sealed class OfflineRenderSmokeTests
{
    private const int RenderFramesPerSecond = 60;
    private const int RenderWidth = 1280;
    private const int RenderHeight = 720;
    // The generated chart has three drum notes in each of bars 0 and 1.
    private const int ExpectedDrumNotes = 6;

    [Fact(Timeout = 300_000)]
    public async Task OfflineRender_ShouldCapturePreparedChartJourneyAsVideoOnlyMp4()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(270));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-e2e-offline-render-" + Guid.NewGuid().ToString("N"));
        var apiPort = E2EGameLaunch.ResolveApiPort();
        // Extra BGM tail bars stretch the simulated journey so the durable Result
        // state (not a fleeting Performance window) proves clear completion.
        var fixture = E2EFixtureBuilder.Build(
            runRoot,
            repoRoot,
            apiPort,
            enableAutoPlayLanes: true,
            extraChartBars: 3);
        var renderDirectory = Path.Combine(runRoot, "render-output");

        // Encoding/finalization needs more than the five-second default request budget.
        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture, Timeout.InfiniteTimeSpan);
        var process = bundle.Process;
        var client = bundle.Client;

        try
        {
            process.Start(E2EGameLaunch.CreateOptions(
                fixture,
                extraEnvironment: new Dictionary<string, string?>
                {
                    [GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable] = renderDirectory
                }));
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);

            await WaitForStageAsync(
                client, "Title", TimeSpan.FromSeconds(45), cancellation.Token, pollIntervalMilliseconds: 100);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellation.Token);

            var songSelect = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                    && string.Equals(
                        state.SelectedSongTitle,
                        E2EFixtureBuilder.SongTitle,
                        StringComparison.Ordinal),
                TimeSpan.FromSeconds(45),
                TimeSpan.FromMilliseconds(250),
                "SongSelect fixture chart",
                cancellation.Token);
            // Render mode (not live play) is proven by the Ready capture state.
            Assert.Equal("Ready", songSelect.CaptureState);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-song-select.json", songSelect);

            await client.PrepareVideoChartAsync(fixture.ChartPath, cancellation.Token);
            var prepared = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                    && string.Equals(state.PreparedPreviewState, "Prepared", StringComparison.Ordinal)
                    && string.Equals(state.CaptureState, "Ready", StringComparison.Ordinal),
                TimeSpan.FromSeconds(15),
                TimeSpan.FromMilliseconds(250),
                "prepared preview while capture is ready",
                cancellation.Token);
            Assert.Equal("Prepared", prepared.PreparedPreviewState);

            // Capture starts before prepared-preview playback, after the prepare
            // command stopped any earlier preview.
            var start = await client.StartCaptureAsync(cancellation.Token);
            Assert.Equal("Capturing", start.State);
            Assert.StartsWith(
                Path.GetFullPath(renderDirectory),
                start.OutputPath,
                StringComparison.Ordinal);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-capture-start.json", start);

            await client.StartPreparedPreviewAsync(cancellation.Token);
            var playing = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                    && string.Equals(state.PreparedPreviewState, "Playing", StringComparison.Ordinal)
                    && state.PreparedPreviewElapsedMs >= 1_000.0,
                TimeSpan.FromSeconds(30),
                TimeSpan.FromMilliseconds(250),
                "one simulated second of prepared preview",
                cancellation.Token);
            Assert.Equal("Capturing", playing.CaptureState);
            Assert.True(
                playing.CapturedFrameCount > 0,
                "The capture should have recorded frames before activation.");
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-preview.json", playing);

            await client.ActivatePreparedChartAsync(cancellation.Token);
            var resultState = await WaitForCompletedResultAsync(client, cancellation.Token);

            // Durable Result facts: clear completion with the authored note count.
            Assert.Equal(E2EFixtureBuilder.SongTitle, resultState.SelectedSongTitle);
            Assert.True(resultState.StageCompleted);
            Assert.Equal("SongComplete", resultState.CompletionReason);
            Assert.True(resultState.ClearFlag);
            Assert.Equal(ExpectedDrumNotes, resultState.TotalNotes);
            Assert.Equal(resultState.TotalNotes, resultState.TotalJudgements);
            Assert.Equal(resultState.TotalNotes, resultState.PerfectCount);
            Assert.Equal("Capturing", resultState.CaptureState);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-result.json", resultState);

            var stop = await StopCaptureBoundedAsync(client, cancellation.Token);

            Assert.Equal(start.OutputPath, stop.OutputPath);
            Assert.Equal("Done", stop.State);
            Assert.True(stop.FrameCount > 0, "The capture must seal at least one frame.");
            Assert.True(File.Exists(stop.OutputPath), $"Capture output was not published: {stop.OutputPath}");
            Assert.True(new FileInfo(stop.OutputPath).Length > 0, "Capture output is empty.");
            Assert.Empty(Directory.EnumerateFiles(renderDirectory, "*.partial.mp4"));
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-capture-stop.json", stop);

            // Published telemetry stays stable after finalization.
            var doneState = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => string.Equals(state.CaptureState, "Done", StringComparison.Ordinal)
                    && state.CapturedFrameCount == stop.FrameCount,
                TimeSpan.FromSeconds(15),
                TimeSpan.FromMilliseconds(250),
                "terminal capture telemetry",
                cancellation.Token);
            Assert.Equal(stop.FrameCount, doneState.CapturedFrameCount);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-terminal-state.json", doneState);

            var ffprobePath = RecordingArtifactVerifier.FindFfprobeOnPath();
            // A full FFmpeg build on PATH is an explicit prerequisite of this gate
            // (the Windows CI job installs it); render mode itself prefers a capable
            // bundled pair for encoding, but the verifier must not depend on it.
            Assert.False(
                string.IsNullOrWhiteSpace(ffprobePath),
                "The render smoke verifies the artifact with a PATH ffprobe; install a full "
                + "FFmpeg build and put ffprobe on PATH.");
            var probe = await ProbeVideoAsync(ffprobePath!, stop.OutputPath, cancellation.Token);

            Assert.Equal("h264", probe.CodecName);
            Assert.Equal(RenderWidth, probe.Width);
            Assert.Equal(RenderHeight, probe.Height);
            Assert.Equal("yuv420p", probe.PixelFormat);
            Assert.Equal("60/1", probe.FrameRate);
            Assert.Equal(stop.FrameCount, probe.FrameCount);

            var expectedDuration = stop.FrameCount / (double)RenderFramesPerSecond;
            Assert.InRange(probe.DurationSeconds, expectedDuration - 0.05, expectedDuration + 0.05);

            Directory.CreateDirectory(fixture.ArtifactRoot);
            File.Copy(
                stop.OutputPath,
                Path.Combine(fixture.ArtifactRoot, "offline-render.mp4"),
                overwrite: true);
        }
        catch (Exception exception)
        {
            await E2EArtifactWriter.WriteTextAsync(fixture, "failure.txt", exception.ToString());
            try
            {
                var failureState = await client.GetGameStateAsync(CancellationToken.None);
                await E2EArtifactWriter.WriteJsonAsync(fixture, "failure-state.json", failureState);
            }
            catch
            {
                // Preserve the original failure if the game has already exited.
            }

            throw;
        }
        finally
        {
            E2EArtifactWriter.CopyFixtureFiles(fixture);
            await E2EArtifactWriter.WriteTextAsync(fixture, "game-stdout.log", process.StandardOutput);
            await E2EArtifactWriter.WriteTextAsync(fixture, "game-stderr.log", process.StandardError);
        }
    }

    private static async Task<CaptureStopResult> StopCaptureBoundedAsync(
        JsonRpcGameClient client,
        CancellationToken cancellationToken)
    {
        // Encoding/muxing needs a budget beyond a normal state poll; the bounded
        // token keeps the call explicit while the HTTP client timeout stays infinite.
        using var stopCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stopCancellation.CancelAfter(TimeSpan.FromSeconds(120));
        return await client.StopCaptureAsync(stopCancellation.Token);
    }

    private sealed record VideoProbe(
        string CodecName,
        int Width,
        int Height,
        string PixelFormat,
        string FrameRate,
        long FrameCount,
        double DurationSeconds);

    /// <summary>
    /// Reuses the recorder's ffprobe process pattern (argument list, concurrent
    /// stdout/stderr drain, bounded lifetime) to assert the actual encoded stream.
    /// </summary>
    private static async Task<VideoProbe> ProbeVideoAsync(
        string ffprobePath,
        string videoPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-v", "error",
            "-count_frames",
            "-select_streams", "v:0",
            "-show_entries", "stream=codec_name,width,height,pix_fmt,r_frame_rate,nb_read_frames:format=duration",
            "-of", "json",
            videoPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Unable to start ffprobe.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));

        try
        {
            await Task.WhenAll(
                    standardOutput,
                    standardError,
                    process.WaitForExitAsync(timeout.Token))
                .WaitAsync(timeout.Token);
        }
        catch
        {
            TryKill(process);
            throw;
        }

        var error = await standardError;
        Assert.True(
            process.ExitCode == 0,
            $"ffprobe failed while validating '{videoPath}' (exit code {process.ExitCode}): {error}");

        using var document = JsonDocument.Parse(await standardOutput);
        var stream = document.RootElement.GetProperty("streams")[0];
        var format = document.RootElement.GetProperty("format");
        return new VideoProbe(
            stream.GetProperty("codec_name").GetString() ?? string.Empty,
            stream.GetProperty("width").GetInt32(),
            stream.GetProperty("height").GetInt32(),
            stream.GetProperty("pix_fmt").GetString() ?? string.Empty,
            stream.GetProperty("r_frame_rate").GetString() ?? string.Empty,
            long.Parse(
                stream.GetProperty("nb_read_frames").GetString() ?? "0",
                CultureInfo.InvariantCulture),
            double.Parse(
                format.GetProperty("duration").GetString() ?? "0",
                CultureInfo.InvariantCulture));
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
