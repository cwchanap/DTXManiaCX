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
    // The worker may be alive but unresponsive (e.g. a stuck encoder): failure
    // diagnostics must never delay the log-writing finally block.
    private static readonly TimeSpan FailureDiagnosticsTimeout = TimeSpan.FromSeconds(5);
    // The generated chart has three drum notes in each of bars 0 and 1.
    private const int ExpectedDrumNotes = 6;

    // One automated visual comparison (HPA-1019 design): the stable prepared
    // SongSelect screenshot and the matching captured frame(s) are area-downscaled
    // to a small RGB24 grid, so YUV420p 4:2:0 chroma subsampling and H.264 CRF-18
    // ringing average out while orientation/layout/color errors stay visible.
    // Tolerances are per channel sample (0..255) on the downscaled grid. The
    // same SongSelect content measures ~1.9 mean absolute error with <1% of
    // samples above a 12-level delta (H.264 CRF-18 + yuv420p rounding), while a
    // different screen measures ~40, so:
    // - mean absolute error at most 3.0,
    // - at most 2% of samples above a 12-level delta,
    // - no sample above a 64-level delta (isolated high-contrast ringing only).
    private const int VisualComparisonWidth = 160;
    private const int VisualComparisonHeight = 90;
    private const int VisualPerSampleTolerance = 12;
    private const double VisualOutOfToleranceFraction = 0.02;
    private const int VisualMaxChannelDelta = 64;
    private const double VisualMeanAbsoluteError = 3.0;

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
        var smokeFailed = false;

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

            // The single automated visual comparison: hold the prepared SongSelect
            // presentation stable (list at rest, preview already playing for one
            // simulated second) and bracket the existing screenshot RPC with
            // captured-frame telemetry. The screenshot is fulfilled in the same
            // Draw that writes a captured frame: CaptureFrame runs before it and
            // CommitCapturedFrame publishes the count after it, so the screenshot's
            // media frame lies in the inclusive [before, after - 1] range.
            var visualBefore = await client.GetGameStateAsync(cancellation.Token);
            var screenshotPath = await SaveScreenshotAsync(
                client, fixture, "offline-song-select.png", cancellation.Token);
            Assert.False(
                string.IsNullOrWhiteSpace(screenshotPath),
                "The visual comparison screenshot returned no image data.");
            await AssertCompletePngAsync(
                screenshotPath!, "offline-song-select.png", cancellation.Token);
            var visualAfter = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => state.CapturedFrameCount >= visualBefore.CapturedFrameCount + 1,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(50),
                "captured frame publication after the screenshot draw",
                cancellation.Token);
            var visualFirstFrame = visualBefore.CapturedFrameCount;
            var visualLastFrame = visualAfter.CapturedFrameCount - 1;
            Assert.True(
                visualLastFrame >= visualFirstFrame,
                $"The screenshot bracket is empty ({visualFirstFrame}..{visualLastFrame}).");
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-visual-bracket.json", new
            {
                screenshot = "offline-song-select.png",
                capturedFrameCountBefore = visualFirstFrame,
                capturedFrameCountAfter = visualAfter.CapturedFrameCount,
                candidateFirstFrame = visualFirstFrame,
                candidateLastFrame = visualLastFrame,
            });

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
            await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-probe.json", probe);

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

            // Compare the bracketed screenshot with the bounded candidate range of
            // decoded MP4 frames; save the screenshot, matching frame and probe
            // evidence in the artifact directory.
            await CompareStableSongSelectFrameAsync(
                ffmpegPath!,
                stop.OutputPath,
                screenshotPath!,
                visualFirstFrame,
                visualLastFrame,
                fixture,
                cancellation.Token);

            Directory.CreateDirectory(fixture.ArtifactRoot);
            File.Copy(
                stop.OutputPath,
                Path.Combine(fixture.ArtifactRoot, "offline-render.mp4"),
                overwrite: true);
        }
        catch (Exception exception)
        {
            smokeFailed = true;
            // Catch-block diagnostics are best-effort and independent: an
            // unwritable artifact directory must not replace the capture failure.
            try
            {
                await E2EArtifactWriter.WriteTextAsync(fixture, "failure.txt", exception.ToString());
            }
            catch (Exception)
            {
            }

            var failureState = await TryReadFailureStateAsync(client, FailureDiagnosticsTimeout);
            if (failureState != null)
            {
                try
                {
                    await E2EArtifactWriter.WriteJsonAsync(fixture, "failure-state.json", failureState);
                }
                catch (Exception)
                {
                }
            }

            throw;
        }
        finally
        {
            if (smokeFailed)
            {
                // Diagnostics are best-effort here: each write is independent
                // so an artifact error can neither skip the process logs nor
                // mask the primary smoke failure escaping this finally.
                try
                {
                    E2EArtifactWriter.CopyFixtureFiles(fixture);
                }
                catch (Exception)
                {
                }

                try
                {
                    await E2EArtifactWriter.WriteTextAsync(fixture, "game-stdout.log", process.StandardOutput);
                }
                catch (Exception)
                {
                }

                try
                {
                    await E2EArtifactWriter.WriteTextAsync(fixture, "game-stderr.log", process.StandardError);
                }
                catch (Exception)
                {
                }
            }
            else
            {
                E2EArtifactWriter.CopyFixtureFiles(fixture);
                await E2EArtifactWriter.WriteTextAsync(fixture, "game-stdout.log", process.StandardOutput);
                await E2EArtifactWriter.WriteTextAsync(fixture, "game-stderr.log", process.StandardError);
            }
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

    /// <summary>
    /// Bounded diagnostic state read for the failure path. The render client uses
    /// an infinite HTTP timeout so stopCapture can wait for encoding; without its
    /// own token an unresponsive game would hang diagnostics before the
    /// log-writing finally block runs. Never replaces the original failure.
    /// </summary>
    internal static async Task<GameStateSnapshot?> TryReadFailureStateAsync(
        JsonRpcGameClient client,
        TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        try
        {
            return await client.GetGameStateAsync(deadline.Token);
        }
        catch
        {
            // Preserve the original failure if the game exited or never answers.
            return null;
        }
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

    private static Task DecodeAudioAsync(
        string ffmpegPath,
        string mediaPath,
        string pcmPath,
        CancellationToken cancellationToken) =>
        RunFfmpegAsync(
            ffmpegPath,
            new[]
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
            },
            TimeSpan.FromSeconds(120),
            "audio decode",
            cancellationToken);

    /// <summary>
    /// The one visual check (HPA-1019): decode only the bracketed candidate frame
    /// range, compare RGB samples against the screenshot on a small area-downscaled
    /// grid within the documented lossy YUV420p tolerance, and persist the
    /// screenshot, matching frame and comparison/probe evidence.
    /// </summary>
    private static async Task CompareStableSongSelectFrameAsync(
        string ffmpegPath,
        string videoPath,
        string screenshotPath,
        long candidateFirstFrame,
        long candidateLastFrame,
        E2EFixture fixture,
        CancellationToken cancellationToken)
    {
        Assert.True(
            candidateLastFrame >= candidateFirstFrame,
            $"The screenshot bracket is empty ({candidateFirstFrame}..{candidateLastFrame}).");
        var candidateCount = checked((int)(candidateLastFrame - candidateFirstFrame + 1));
        var frameByteCount = VisualComparisonWidth * VisualComparisonHeight * 3;
        var comparisonDirectory = Path.Combine(fixture.ArtifactRoot, "visual");
        Directory.CreateDirectory(comparisonDirectory);
        var screenshotRgbPath = Path.Combine(comparisonDirectory, "song-select.rgb");
        var framesRgbPath = Path.Combine(comparisonDirectory, "candidate-frames.rgb");

        await RunFfmpegAsync(
            ffmpegPath,
            new[]
            {
                "-v", "error",
                "-y",
                "-i", screenshotPath,
                "-vf", $"scale={VisualComparisonWidth}:{VisualComparisonHeight}:flags=area",
                "-f", "rawvideo",
                "-pix_fmt", "rgb24",
                screenshotRgbPath
            },
            TimeSpan.FromSeconds(30),
            "screenshot RGB decode",
            cancellationToken);

        // Only the bracketed range is written; no whole-video search.
        await RunFfmpegAsync(
            ffmpegPath,
            new[]
            {
                "-v", "error",
                "-y",
                "-i", videoPath,
                "-vf",
                $"select=between(n\\,{candidateFirstFrame}\\,{candidateLastFrame}),"
                + $"scale={VisualComparisonWidth}:{VisualComparisonHeight}:flags=area",
                "-fps_mode", "passthrough",
                "-f", "rawvideo",
                "-pix_fmt", "rgb24",
                framesRgbPath
            },
            TimeSpan.FromSeconds(120),
            "candidate frame RGB decode",
            cancellationToken);

        var screenshot = await File.ReadAllBytesAsync(screenshotRgbPath, cancellationToken);
        var frames = await File.ReadAllBytesAsync(framesRgbPath, cancellationToken);
        Assert.Equal(frameByteCount, screenshot.Length);
        Assert.Equal(candidateCount * frameByteCount, frames.Length);

        var (bestIndex, difference) = FrameComparison.FindBestMatch(
            screenshot,
            frames,
            frameByteCount,
            VisualPerSampleTolerance,
            VisualMeanAbsoluteError,
            VisualOutOfToleranceFraction,
            VisualMaxChannelDelta);
        var matchingFrameIndex = candidateFirstFrame + bestIndex;

        var matchingFramePath = Path.Combine(fixture.ArtifactRoot, "offline-visual-frame.png");
        await RunFfmpegAsync(
            ffmpegPath,
            new[]
            {
                "-v", "error",
                "-y",
                "-i", videoPath,
                "-vf", $"select=eq(n\\,{matchingFrameIndex})",
                "-frames:v", "1",
                matchingFramePath
            },
            TimeSpan.FromSeconds(120),
            "matching frame extraction",
            cancellationToken);

        await E2EArtifactWriter.WriteJsonAsync(fixture, "offline-visual-compare.json", new
        {
            screenshot = "offline-song-select.png",
            matchingFrame = "offline-visual-frame.png",
            candidateFirstFrame,
            candidateLastFrame,
            matchingFrameIndex,
            meanAbsoluteError = difference.MeanAbsoluteError,
            maxChannelDelta = difference.MaxChannelDelta,
            fractionAboveTolerance = difference.FractionAboveTolerance,
            perSampleTolerance = VisualPerSampleTolerance,
            tolerance = new
            {
                meanAbsoluteError = VisualMeanAbsoluteError,
                maxChannelDelta = VisualMaxChannelDelta,
                fractionAboveTolerance = VisualOutOfToleranceFraction,
            },
            comparisonGrid = $"{VisualComparisonWidth}x{VisualComparisonHeight} area-downscaled RGB24",
        });

        Assert.True(
            difference.MeanAbsoluteError <= VisualMeanAbsoluteError,
            $"Captured frame {matchingFrameIndex} differs from the SongSelect screenshot: "
            + $"mean absolute error {difference.MeanAbsoluteError:0.###} > {VisualMeanAbsoluteError}. "
            + "See offline-visual-compare.json.");
        Assert.True(
            difference.FractionAboveTolerance <= VisualOutOfToleranceFraction,
            $"Captured frame {matchingFrameIndex} differs from the SongSelect screenshot: "
            + $"{difference.FractionAboveTolerance:P2} of channel samples exceed a "
            + $"{VisualPerSampleTolerance}-level delta (limit {VisualOutOfToleranceFraction:P2}). "
            + "See offline-visual-compare.json.");
        Assert.True(
            difference.MaxChannelDelta <= VisualMaxChannelDelta,
            $"Captured frame {matchingFrameIndex} differs from the SongSelect screenshot: "
            + $"max channel delta {difference.MaxChannelDelta} > {VisualMaxChannelDelta}. "
            + "See offline-visual-compare.json.");

        File.Delete(screenshotRgbPath);
        File.Delete(framesRgbPath);
    }

    /// <summary>
    /// Runs one bounded ffmpeg command with the recorder's process pattern
    /// (argument list, concurrent stdout/stderr drain, kill on timeout/failure).
    /// </summary>
    private static async Task RunFfmpegAsync(
        string ffmpegPath,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        string purpose,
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
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), $"Unable to start ffmpeg for {purpose}.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(timeout);
        try
        {
            await Task.WhenAll(
                    standardOutput,
                    standardError,
                    process.WaitForExitAsync(bounded.Token))
                .WaitAsync(bounded.Token);
        }
        catch
        {
            TryKill(process);
            throw;
        }

        Assert.True(
            process.ExitCode == 0,
            $"ffmpeg {purpose} failed (exit code {process.ExitCode}): {await standardError}");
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
