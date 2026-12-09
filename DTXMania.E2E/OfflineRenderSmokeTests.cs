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
/// HPA-1019 render smoke: the render-mode process drives the prepared chart
/// journey through the real stages at a fixed 60 fps and writes an H.264/AAC MP4.
/// The fixture's three narrowband markers prove the actual audible output: the
/// preview tone while SongSelect is previewing, the BGM marker at chart time
/// zero and the first chip at the authored chart offset.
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
            renderAudioMarkers: true);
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

            // Audio stream: 48 kHz stereo AAC, duration matching the sealed frames
            // within AAC priming/padding tolerance.
            Assert.Equal("aac", probe.AudioCodecName);
            Assert.Equal(48_000, probe.AudioSampleRate);
            Assert.Equal(2, probe.AudioChannels);
            Assert.InRange(probe.AudioDurationSeconds, expectedDuration - 0.15, expectedDuration + 0.15);

            // Decode the actual output and prove audible markers, not stream presence.
            var ffmpegPath = FindOnPath("ffmpeg");
            Assert.False(
                string.IsNullOrWhiteSpace(ffmpegPath),
                "The render smoke decodes the artifact with a PATH ffmpeg; install a full "
                + "FFmpeg build and put ffmpeg on PATH.");
            var pcmPath = Path.Combine(fixture.ArtifactRoot, "offline-render.pcm");
            await DecodeAudioAsync(ffmpegPath!, stop.OutputPath, pcmPath, cancellation.Token);
            var pcm = ReadStereoFloatPcm(pcmPath);
            // AAC priming/padding means the decoded PCM length matches the sealed
            // mixer length only within codec padding tolerance.
            var expectedSamples = stop.FrameCount * GameConstants.OfflineCapture.SamplesPerFrame;
            Assert.InRange(pcm.Length, expectedSamples * 2 - 4096, expectedSamples * 2 + 4096);

            var previewOnset = ToneOnsetDetector.FindOnset(
                pcm,
                GameConstants.OfflineCapture.SampleRate,
                E2EFixtureBuilder.RenderPreviewFrequencyHz);
            var bgmOnset = ToneOnsetDetector.FindOnset(
                pcm,
                GameConstants.OfflineCapture.SampleRate,
                E2EFixtureBuilder.RenderBgmFrequencyHz);
            var chipOnset = ToneOnsetDetector.FindOnset(
                pcm,
                GameConstants.OfflineCapture.SampleRate,
                E2EFixtureBuilder.RenderChipFrequencyHz);
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                "offline-audio-onsets.txt",
                $"preview={previewOnset}\nbgm={bgmOnset}\nchip={chipOnset}\n");

            Assert.True(previewOnset >= 0, "The prepared preview tone was not audible.");
            Assert.True(bgmOnset >= 0, "The chart time-zero BGM marker was not audible.");
            Assert.True(chipOnset >= 0, "The first chip marker was not audible.");
            Assert.True(
                previewOnset < bgmOnset,
                $"The preview tone ({previewOnset}) must precede the BGM marker ({bgmOnset}).");
            Assert.True(
                bgmOnset < chipOnset,
                $"The BGM marker ({bgmOnset}) must precede the chip marker ({chipOnset}).");

            // onset(chip) - onset(BGM) equals the independently authored chart
            // offset within one video frame (800 samples per channel).
            var authoredOffsetSamples =
                E2EFixtureBuilder.RenderChipChartOffsetMs
                * (long)GameConstants.OfflineCapture.SampleRate / 1000;
            var measuredOffsetSamples = chipOnset - bgmOnset;
            Assert.InRange(
                measuredOffsetSamples,
                authoredOffsetSamples - GameConstants.OfflineCapture.SamplesPerFrame,
                authoredOffsetSamples + GameConstants.OfflineCapture.SamplesPerFrame);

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
        double DurationSeconds,
        string? AudioCodecName,
        int AudioSampleRate,
        int AudioChannels,
        double AudioDurationSeconds);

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
            "-show_entries",
            "stream=codec_type,codec_name,width,height,pix_fmt,r_frame_rate,nb_read_frames,sample_rate,channels,duration:format=duration",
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
        var streams = document.RootElement.GetProperty("streams");
        JsonElement? video = null;
        JsonElement? audio = null;
        foreach (var stream in streams.EnumerateArray())
        {
            var codecType = stream.GetProperty("codec_type").GetString();
            if (string.Equals(codecType, "video", StringComparison.Ordinal))
                video = stream;
            else if (string.Equals(codecType, "audio", StringComparison.Ordinal))
                audio = stream;
        }

        Assert.NotNull(video);
        Assert.NotNull(audio);
        var format = document.RootElement.GetProperty("format");
        return new VideoProbe(
            video!.Value.GetProperty("codec_name").GetString() ?? string.Empty,
            video!.Value.GetProperty("width").GetInt32(),
            video!.Value.GetProperty("height").GetInt32(),
            video!.Value.GetProperty("pix_fmt").GetString() ?? string.Empty,
            video!.Value.GetProperty("r_frame_rate").GetString() ?? string.Empty,
            long.Parse(
                video!.Value.GetProperty("nb_read_frames").GetString() ?? "0",
                CultureInfo.InvariantCulture),
            double.Parse(
                format.GetProperty("duration").GetString() ?? "0",
                CultureInfo.InvariantCulture),
            audio!.Value.GetProperty("codec_name").GetString(),
            int.Parse(audio!.Value.GetProperty("sample_rate").GetString() ?? "0", CultureInfo.InvariantCulture),
            audio!.Value.GetProperty("channels").GetInt32(),
            double.Parse(
                audio!.Value.TryGetProperty("duration", out var audioDuration)
                    ? audioDuration.GetString() ?? "0"
                    : format.GetProperty("duration").GetString() ?? "0",
                CultureInfo.InvariantCulture));
    }

    private static async Task DecodeAudioAsync(
        string ffmpegPath,
        string mediaPath,
        string pcmPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-v", "error",
            "-y",
            "-i", mediaPath,
            "-vn",
            "-acodec", "pcm_s16le",
            "-ar", GameConstants.OfflineCapture.SampleRate.ToString(CultureInfo.InvariantCulture),
            "-ac", GameConstants.OfflineCapture.Channels.ToString(CultureInfo.InvariantCulture),
            "-f", "s16le",
            pcmPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Unable to start ffmpeg to decode the captured audio.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));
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

        Assert.True(
            process.ExitCode == 0,
            $"ffmpeg audio decode failed (exit code {process.ExitCode}): {await standardError}");
    }

    private static float[] ReadStereoFloatPcm(string pcmPath)
    {
        var bytes = File.ReadAllBytes(pcmPath);
        var samples = new float[bytes.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        }

        return samples;
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var names = OperatingSystem.IsWindows()
            ? new[] { fileName, fileName + ".exe" }
            : new[] { fileName };
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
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
