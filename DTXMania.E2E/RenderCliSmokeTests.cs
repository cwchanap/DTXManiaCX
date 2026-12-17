using System.Diagnostics;
using System.Text.Json;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Song;

namespace DTXMania.E2E;

/// <summary>
/// Task-1 vertical slice: runs the actual <c>dtx-video render</c> CLI
/// out-of-process against the six-note render chart with BGA enabled and
/// asserts the published MP4, diagnostics, preview/Result frame hold, clear
/// completion, sealed count and successful sandbox cleanup. This is a
/// black-box CLI substitute for neither the in-process workflow mocks nor the
/// direct-RPC engine smoke.
/// </summary>
[Trait("Category", "E2E")]
public sealed class RenderCliSmokeTests
{
    private static readonly TimeSpan CliTimeout = TimeSpan.FromMinutes(4).Add(TimeSpan.FromSeconds(30));

    [Fact(Timeout = 300_000)]
    public async Task RenderCli_ShouldRenderSixNoteBgaChartToMp4()
    {
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-e2e-render-cli-" + Guid.NewGuid().ToString("N"));
        var recorderDll = Path.Combine(
            repoRoot, "DTXMania.VideoRecorder", "bin", "Debug", "net10.0", "dtx-video.dll");
        Assert.True(
            File.Exists(recorderDll),
            $"Recorder Debug output was not found at '{recorderDll}'. "
            + "Build it first: dotnet build DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj -c Debug");
        var fixture = E2EFixtureBuilder.Build(
            runRoot,
            repoRoot,
            E2EGameLaunch.ResolveApiPort(),
            renderAudioMarkers: true,
            includeBackgroundVideo: true);
        var outputDirectory = Path.Combine(runRoot, "cli-output");
        Directory.CreateDirectory(outputDirectory);
        var smokeFailed = false;

        try
        {
            var (exitCode, standardOutput, standardError) = await RunRenderCliAsync(
                repoRoot,
                recorderDll,
                fixture.ChartPath,
                outputDirectory,
                CliTimeout,
                CancellationToken.None);

            Assert.True(
                exitCode == 0,
                $"dtx-video render exited with code {exitCode}.\nSTDOUT:\n{standardOutput}\nSTDERR:\n{standardError}");

            await VerifySuccessfulRender(outputDirectory, expectedTotalNotes: 6, CancellationToken.None);

            var sandboxRoot = FindSandboxRoot(standardOutput);
            Assert.False(
                string.IsNullOrWhiteSpace(sandboxRoot),
                $"CLI output did not report the sandbox path.\nSTDOUT:\n{standardOutput}");
            Assert.False(
                Directory.Exists(sandboxRoot),
                $"Successful render must delete its sandbox, but '{sandboxRoot}' still exists.");
        }
        catch (Exception exception)
        {
            smokeFailed = true;
            try
            {
                await E2EArtifactWriter.WriteTextAsync(fixture, "render-cli-failure.txt", exception.ToString());
            }
            catch (Exception)
            {
            }

            throw;
        }
        finally
        {
            if (smokeFailed)
            {
                // Independent best-effort copies: a fixture-copy failure
                // must not skip the CLI diagnostics (and vice versa).
                try
                {
                    E2EArtifactWriter.CopyFixtureFiles(fixture);
                }
                catch (Exception)
                {
                }

                CopyCliDiagnostics(fixture, outputDirectory, "six-note");
            }
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact(Timeout = 300_000)]
    public async Task RenderCli_ShouldRenderMixedCaseSetDefChartToMp4()
    {
        // HPA-1020 §2d: the same CLI smoke against the mixed-case library
        // (uppercase SET.DEF, nested backslash chart reference,
        // case-drifted chip/BGM/preview/AVI/jacket media) with --song-root to
        // the enclosing folder. The prepared preview can only play and the
        // run can only complete when every fallback resolved a real file, and
        // the decoded gameplay frames prove advancing content while #AVI01
        // triggers are active.
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-e2e-render-cli-mixed-" + Guid.NewGuid().ToString("N"));
        var recorderDll = Path.Combine(
            repoRoot, "DTXMania.VideoRecorder", "bin", "Debug", "net10.0", "dtx-video.dll");
        Assert.True(
            File.Exists(recorderDll),
            $"Recorder Debug output was not found at '{recorderDll}'. "
            + "Build it first: dotnet build DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj -c Debug");
        var fixture = E2EFixtureBuilder.BuildMixedCaseRenderFixture(
            runRoot,
            repoRoot,
            E2EGameLaunch.ResolveApiPort());
        var outputDirectory = Path.Combine(runRoot, "cli-output");
        Directory.CreateDirectory(outputDirectory);
        var smokeFailed = false;
        // One shared deadline for both renders and every media check: the
        // per-render CLI budget alone would let two 155-second renders fit
        // their subprocess budgets while exceeding the 300-second test
        // timeout, killing the test mid-render. 270 seconds leaves the
        // outer timeout room for child kill and failure diagnostics.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(270));

        try
        {
            var (exitCode, standardOutput, standardError) = await RunRenderCliAsync(
                repoRoot,
                recorderDll,
                fixture.ChartPath,
                outputDirectory,
                CliTimeout,
                deadline.Token,
                songRoot: fixture.DtxRoot);

            Assert.True(
                exitCode == 0,
                $"dtx-video render exited with code {exitCode}.\nSTDOUT:\n{standardOutput}\nSTDERR:\n{standardError}");

            var runFile = await VerifySuccessfulRender(outputDirectory, expectedTotalNotes: 6, deadline.Token);

            // Gameplay-frame evidence: decode two frames and prove non-blank
            // advancing content (not a frozen or black capture) while the #AVI01
            // trigger is active, then resolve every mixed-case media
            // reference and run the no-BGA control comparison below.
            var ffmpegPath = MediaProbe.FindOnPath("ffmpeg");
            Assert.False(
                string.IsNullOrWhiteSpace(ffmpegPath),
                "The mixed-case smoke inspects BGA frames with a PATH ffmpeg; install a full "
                + "FFmpeg build and put ffmpeg on PATH.");
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(runFile, deadline.Token));
            var sealedCount = document.RootElement.GetProperty("sealedFrameCount").GetInt64();
            var published = Assert.Single(Directory.EnumerateFiles(outputDirectory, "*.mp4"));
            await AssertGameplayBgaEvidenceAsync(
                ffmpegPath!,
                published,
                sealedCount,
                runFile,
                fixture,
                deadline.Token);

            AssertMixedCaseMediaResolved(fixture);
            await AssertBgaControlComparisonAsync(
                repoRoot,
                recorderDll,
                runRoot,
                ffmpegPath!,
                published,
                runFile,
                sealedCount,
                fixture,
                deadline.Token);

            var sandboxRoot = FindSandboxRoot(standardOutput);
            Assert.False(
                string.IsNullOrWhiteSpace(sandboxRoot),
                $"CLI output did not report the sandbox path.\nSTDOUT:\n{standardOutput}");
            Assert.False(
                Directory.Exists(sandboxRoot),
                $"Successful render must delete its sandbox, but '{sandboxRoot}' still exists.");
        }
        catch (Exception exception)
        {
            smokeFailed = true;
            try
            {
                await E2EArtifactWriter.WriteTextAsync(fixture, "render-cli-mixed-failure.txt", exception.ToString());
            }
            catch (Exception)
            {
            }

            throw;
        }
        finally
        {
            if (smokeFailed)
            {
                try
                {
                    E2EArtifactWriter.CopyFixtureFiles(fixture);
                }
                catch (Exception)
                {
                }

                CopyCliDiagnostics(fixture, outputDirectory, "mixed");
                // The no-BGA control render runs under runRoot/control;
                // its diagnostics are copied too (no-op when the control
                // never ran).
                CopyCliDiagnostics(
                    fixture,
                    Path.Combine(runRoot, "control", "cli-output"),
                    "mixed-control");
            }
        }
    }

    /// <summary>
    /// HPA-1020 §2d failure smoke: a genuinely broken fixture (the chart
    /// references a missing preview, which prepared-chart validation rejects
    /// after launch) must exit nonzero with no published MP4, retained
    /// diagnostics, a retained sandbox, and a terminated owned game.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    [Fact(Timeout = 300_000)]
    public async Task RenderCli_WithMissingPreview_ShouldFailWithoutPublishing()
    {
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-e2e-render-cli-broken-" + Guid.NewGuid().ToString("N"));
        var recorderDll = Path.Combine(
            repoRoot, "DTXMania.VideoRecorder", "bin", "Debug", "net10.0", "dtx-video.dll");
        Assert.True(
            File.Exists(recorderDll),
            $"Recorder Debug output was not found at '{recorderDll}'. "
            + "Build it first: dotnet build DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj -c Debug");
        var fixture = E2EFixtureBuilder.BuildMixedCaseRenderFixture(
            runRoot,
            repoRoot,
            E2EGameLaunch.ResolveApiPort(),
            includePreviewAudio: false);
        var outputDirectory = Path.Combine(runRoot, "cli-output");
        Directory.CreateDirectory(outputDirectory);
        var smokeFailed = false;

        try
        {
            var (exitCode, standardOutput, standardError) = await RunRenderCliAsync(
                repoRoot,
                recorderDll,
                fixture.ChartPath,
                outputDirectory,
                CliTimeout,
                CancellationToken.None,
                songRoot: fixture.DtxRoot);

            Assert.True(
                exitCode != 0,
                $"dtx-video render with a missing preview must fail, but exited {exitCode}.\nSTDOUT:\n{standardOutput}\nSTDERR:\n{standardError}");
            Assert.Empty(Directory.EnumerateFiles(outputDirectory, "*.mp4"));

            var diagnosticsRoot = Path.Combine(outputDirectory, "diagnostics");
            var runFile = Assert.Single(Directory.EnumerateFiles(diagnosticsRoot, "run.json", SearchOption.AllDirectories));
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(runFile, CancellationToken.None));
            Assert.Equal("Failed", document.RootElement.GetProperty("status").GetString());
            // The fixture's preview file is genuinely missing, so preparation must
            // fail with the missing-file error ("...preview file was not
            // found."), not the distinct load-failure error an existing but
            // unreadable preview would produce — a bare "preview" substring
            // would accept either.
            Assert.Contains(
                "preview file was not found",
                document.RootElement.GetProperty("failure").GetString() ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);

            // The failed run keeps its sandbox for diagnosis.
            var sandboxRoot = FindSandboxRoot(standardOutput);
            Assert.False(
                string.IsNullOrWhiteSpace(sandboxRoot),
                $"CLI output did not report the sandbox path.\nSTDOUT:\n{standardOutput}");
            Assert.True(
                Directory.Exists(sandboxRoot),
                $"Failed render must retain its sandbox, but '{sandboxRoot}' is gone.");

            // The owned game must be gone with the CLI: the sandbox's own API
            // port (recorded in non-secret diagnostics, chosen fresh per run) no
            // longer answers. The fixture-seeded port is never used by render.
            Assert.True(
                document.RootElement.TryGetProperty("gameApiPort", out var portProperty),
                "Failed-run diagnostics must record the owned game API port.");
            Assert.True(
                portProperty.TryGetInt32(out var childPort),
                "Failed-run diagnostics must record the owned game API port as an integer.");
            await AssertGamePortClosedAsync(childPort);
        }
        catch (Exception)
        {
            smokeFailed = true;
            throw;
        }
        finally
        {
            if (smokeFailed)
            {
                CopyCliDiagnostics(fixture, outputDirectory, "missing-preview");
            }
        }
    }

    /// <summary>
    /// Copies the CLI run's diagnostics (run.json, game logs, screenshots)
    /// from the temp-owned output directory into the fixture artifact root
    /// so the workflow failure upload contains the actual failure evidence
    /// instead of only the test assertion. The raw capture and sandbox stay
    /// out of the artifact. Best-effort: evidence copying must never mask
    /// the failure it exists to explain.
    /// </summary>
    private static void CopyCliDiagnostics(E2EFixture fixture, string outputDirectory, string destinationName)
    {
        try
        {
            var source = Path.Combine(outputDirectory, "diagnostics");
            if (!Directory.Exists(source))
                return;

            // Test/run-specific subfolder: the artifact root is shared, so
            // a single "cli-diagnostics" folder would lump runs together.
            var destination = Path.Combine(fixture.ArtifactRoot, "cli-diagnostics", destinationName);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(destination, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// Shared success assertions for both render smokes (Task-1 six-note
    /// chart and the mixed-case library): published MP4 in the chosen
    /// destination, diagnostics preview/Result frame hold, clear completion,
    /// sealed count and the two retained screenshots. Returns the diagnostics
    /// run.json path. Media shape and the sealed frame count come from a real
    /// ffprobe of the published artifact (shared narrowly with the HPA-1019
    /// engine smoke via <see cref="MediaProbe"/>); engine PCM/tone suites
    /// stay authoritative there and are not duplicated here.
    /// </summary>
    private static async Task<string> VerifySuccessfulRender(
        string outputDirectory,
        int expectedTotalNotes,
        CancellationToken cancellationToken)
    {
        var published = Assert.Single(Directory.EnumerateFiles(outputDirectory, "*.mp4"));
        Assert.True(new FileInfo(published).Length > 0, "Published MP4 is empty.");
        Assert.Empty(Directory.EnumerateFiles(outputDirectory, "*.partial.mp4", SearchOption.AllDirectories));

        var diagnosticsRoot = Path.Combine(outputDirectory, "diagnostics");
        var runFile = Assert.Single(Directory.EnumerateFiles(diagnosticsRoot, "run.json", SearchOption.AllDirectories));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(runFile, cancellationToken));
        var root = document.RootElement;
        Assert.Equal("Completed", root.GetProperty("status").GetString());
        Assert.Equal("offline", root.GetProperty("captureBackend").GetString());

        var stepNames = root.GetProperty("steps")
            .EnumerateArray()
            .Select(step => step.GetProperty("name").GetString())
            .ToArray();
        Assert.Contains("CaptureStopped", stepNames);
        Assert.DoesNotContain("CaptureStopFailed", stepNames);

        var previewElapsed = root.GetProperty("steps")
            .EnumerateArray()
            .Where(step => string.Equals(
                step.GetProperty("name").GetString(),
                "PreviewReady",
                StringComparison.Ordinal))
            .Select(step => step.GetProperty("telemetry").GetProperty("preparedPreviewElapsedMs").GetDouble())
            .Single();
        Assert.True(previewElapsed >= 10_000.0, $"Preview hold was {previewElapsed} ms, expected >= 10000 ms.");

        var resultTelemetry = root.GetProperty("steps")
            .EnumerateArray()
            .Where(step => string.Equals(
                step.GetProperty("name").GetString(),
                "ResultCompleted",
                StringComparison.Ordinal))
            .Select(step => step.GetProperty("telemetry"))
            .Single();
        Assert.True(resultTelemetry.GetProperty("stageCompleted").GetBoolean());
        Assert.True(resultTelemetry.GetProperty("clearFlag").GetBoolean());
        Assert.Equal("SongComplete", resultTelemetry.GetProperty("completionReason").GetString());
        Assert.Equal(expectedTotalNotes, resultTelemetry.GetProperty("totalNotes").GetInt32());
        Assert.Equal(
            resultTelemetry.GetProperty("totalNotes").GetInt32(),
            resultTelemetry.GetProperty("totalJudgements").GetInt32());

        // The render hold counts DTXMania.VideoRecorder.Program.RenderResultHoldFrames
        // from the first frame Result drew, which is at or before the hold's
        // baseline (the target can precede the baseline when the hold was
        // already complete at the baseline read).
        var hold = root.GetProperty("hold");
        var holdStart = hold.GetProperty("startFrameCount").GetInt64();
        Assert.True(
            holdStart <= hold.GetProperty("baselineFrameCount").GetInt64(),
            "The hold must count from a frame at or before its baseline.");
        Assert.Equal(
            DTXMania.VideoRecorder.Program.RenderResultHoldFrames,
            hold.GetProperty("targetFrameCount").GetInt64() - holdStart);
        Assert.True(
            hold.GetProperty("observedFrameCount").GetInt64()
                >= hold.GetProperty("targetFrameCount").GetInt64(),
            "Offline hold must seal at least its target frame.");
        Assert.Equal(
            hold.GetProperty("observedFrameCount").GetInt64()
                - hold.GetProperty("targetFrameCount").GetInt64(),
            hold.GetProperty("overshoot").GetInt64());
        var sealedCount = root.GetProperty("sealedFrameCount").GetInt64();
        Assert.True(sealedCount > 0, "Sealed frame count must be positive.");
        Assert.True(
            sealedCount >= hold.GetProperty("observedFrameCount").GetInt64(),
            "Sealed frame count must cover the held Result frames.");

        var diagnosticsDirectory = Path.GetDirectoryName(runFile)!;
        foreach (var name in new[] { "prepared-song-select.png", "completed-result.png" })
        {
            var png = File.ReadAllBytes(Path.Combine(diagnosticsDirectory, name));
            Assert.Equal(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                png.Take(8).ToArray());
        }

        // Sealed-N frame math (HPA-1020 §3a): the published artifact decodes
        // to exactly the sealed frame count at 60 fps (duration N/60) with
        // the render contract shape (1280x720 H.264/yuv420p video, 48 kHz
        // stereo AAC audio).
        var ffprobePath = MediaProbe.FindOnPath("ffprobe");
        Assert.False(
            string.IsNullOrWhiteSpace(ffprobePath),
            "The CLI smoke verifies the artifact with a PATH ffprobe; install a full "
            + "FFmpeg build and put ffprobe on PATH.");
        var probe = await MediaProbe.ProbeVideoAsync(ffprobePath!, published, cancellationToken);
        Assert.Equal("h264", probe.CodecName);
        Assert.Equal(1280, probe.Width);
        Assert.Equal(720, probe.Height);
        Assert.Equal("yuv420p", probe.PixelFormat);
        Assert.Equal("60/1", probe.FrameRate);
        Assert.Equal(sealedCount, probe.FrameCount);
        var expectedDuration = sealedCount / 60.0;
        Assert.InRange(probe.DurationSeconds, expectedDuration - 0.05, expectedDuration + 0.05);
        Assert.Equal("aac", probe.AudioCodecName);
        Assert.Equal(48_000, probe.AudioSampleRate);
        Assert.Equal(2, probe.AudioChannels);
        Assert.InRange(probe.AudioDurationSeconds, expectedDuration - 0.15, expectedDuration + 0.15);
        return runFile;
    }

    /// <summary>
    /// Decodes two gameplay frames from the published MP4 and proves
    /// non-blank advancing content (not a frozen or black capture) while the
    /// #AVI01 trigger is active, retaining the PNGs plus a timestamp record
    /// in the artifact root. Samples are anchored to chart 3000/3500 ms via
    /// the run's playback-start anchor (in-clip for the 2000-5000 ms probe,
    /// opposite flash phases 500 ms apart), not fractions of the total
    /// duration: a delayed stop lets the unpaced Result tail dominate the
    /// sealed count, which would move percentage samples onto the static
    /// Result screen and fail a correct render.
    /// </summary>
    private static async Task AssertGameplayBgaEvidenceAsync(
        string ffmpegPath,
        string publishedPath,
        long sealedFrameCount,
        string runFile,
        E2EFixture fixture,
        CancellationToken cancellationToken)
    {
        var firstSeconds = await ChartTimeSampleSecondsAsync(runFile, 3000, cancellationToken);
        var secondSeconds = await ChartTimeSampleSecondsAsync(runFile, 3500, cancellationToken);
        var durationSeconds = sealedFrameCount / 60.0;
        Assert.True(
            firstSeconds >= 0 && secondSeconds < durationSeconds - 0.5,
            $"Published video ({durationSeconds:F1}s) cannot sample chart 3000/3500 ms at {firstSeconds:F2}s/{secondSeconds:F2}s.");

        var firstPng = Path.Combine(fixture.ArtifactRoot, "render-bga-frame-1.png");
        var secondPng = Path.Combine(fixture.ArtifactRoot, "render-bga-frame-2.png");
        await DecodeFrameAsync(ffmpegPath, publishedPath, firstSeconds, firstPng, cancellationToken);
        await DecodeFrameAsync(ffmpegPath, publishedPath, secondSeconds, secondPng, cancellationToken);

        var firstBytes = await File.ReadAllBytesAsync(firstPng, cancellationToken);
        var secondBytes = await File.ReadAllBytesAsync(secondPng, cancellationToken);
        Assert.True(firstBytes.Length > 10_000, $"First gameplay frame looks blank ({firstBytes.Length} bytes).");
        Assert.True(secondBytes.Length > 10_000, $"Second gameplay frame looks blank ({secondBytes.Length} bytes).");
        Assert.False(
            firstBytes.SequenceEqual(secondBytes),
            "Gameplay frames at two timestamps must differ (advancing content, not a frozen capture).");
        await E2EArtifactWriter.WriteTextAsync(
            fixture,
            "render-bga-evidence.txt",
            $"sealedFrames={sealedFrameCount}\nfirstSeconds={firstSeconds:F2}\nsecondSeconds={secondSeconds:F2}\n"
            + $"firstBytes={firstBytes.Length}\nsecondBytes={secondBytes.Length}\n");
    }

    private static Task DecodeFrameAsync(
        string ffmpegPath,
        string videoPath,
        double seconds,
        string outputPng,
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
            "-ss", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-i", videoPath,
            "-frames:v", "1",
            outputPng
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        return RunBoundedProcessAsync(startInfo, TimeSpan.FromSeconds(60), "frame decode", cancellationToken);
    }

    private static async Task RunBoundedProcessAsync(
        ProcessStartInfo startInfo,
        TimeSpan timeout,
        string operation,
        CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), $"Unable to start ffmpeg for {operation}.");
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
            throw new TimeoutException($"ffmpeg {operation} did not finish within {timeout}.");
        }

        var error = await standardError;
        Assert.True(process.ExitCode == 0, $"ffmpeg {operation} failed (exit {process.ExitCode}): {error}");
    }

    private static async Task AssertGamePortClosedAsync(int apiPort)
    {
        using var client = new System.Net.Sockets.TcpClient();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(System.Net.IPAddress.Loopback, apiPort, timeout.Token);
        }
        catch
        {
            // Refused or timed out: the owned game is gone.
            return;
        }

        Assert.Fail($"The owned game is still listening on port {apiPort} after the failed render exited.");
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunRenderCliAsync(
        string repoRoot,
        string recorderDll,
        string chartPath,
        string outputDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string? songRoot = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(recorderDll);
        startInfo.ArgumentList.Add("render");
        startInfo.ArgumentList.Add(chartPath);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(outputDirectory);
        if (!string.IsNullOrWhiteSpace(songRoot))
        {
            startInfo.ArgumentList.Add("--song-root");
            startInfo.ArgumentList.Add(songRoot);
        }

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Unable to start the dtx-video render CLI.");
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
            throw new TimeoutException(
                $"dtx-video render did not exit within {timeout}.");
        }

        return (process.ExitCode, await standardOutput, await standardError);
    }

    private static string? FindSandboxRoot(string standardOutput)
    {
        const string marker = "Recorder sandbox ready at '";
        foreach (var line in standardOutput.Split('\n'))
        {
            var start = line.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
                continue;

            start += marker.Length;
            var end = line.IndexOf('\'', start);
            if (end < 0)
                continue;

            return line[start..end];
        }

        return null;
    }

    /// <summary>
    /// Proves the mixed-case authored chart references resolve through the
    /// real <see cref="SongFileLookup"/> chokepoint to existing files with
    /// the expected media content (RIFF for WAV/AVI, full 8-byte PNG magic
    /// for the jacket) — not merely a successful library scan. The green run
    /// itself proves preview playback; these assertions pin every fallback
    /// target (chip, BGM, preview, jacket, AVI) to real bytes. The AVI
    /// reference is the chart's lowercase spelling; the staged on-disk file
    /// carries drifted casing, so Linux proves the fallback while
    /// case-insensitive volumes hit the exact path.
    /// </summary>
    private static void AssertMixedCaseMediaResolved(E2EFixture fixture)
    {
        AssertMediaFile(fixture.SongDirectory, "chip.wav", "RIFF"u8.ToArray());
        AssertMediaFile(fixture.SongDirectory, "bgm.wav", "RIFF"u8.ToArray());
        AssertMediaFile(fixture.SongDirectory, "preview.wav", "RIFF"u8.ToArray());
        AssertMediaFile(
            fixture.SongDirectory,
            E2EFixtureBuilder.BgaPresenceVideoFileName,
            "RIFF"u8.ToArray());
        AssertMediaFile(
            fixture.SongDirectory,
            "jacket.png",
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    }

    private static void AssertMediaFile(string songDirectory, string authoredReference, byte[] expectedMagic)
    {
        var resolved = SongFileLookup.Resolve(
            songDirectory,
            authoredReference,
            File.Exists,
            Directory.EnumerateFileSystemEntries);
        Assert.False(
            string.IsNullOrWhiteSpace(resolved),
            $"Authored reference '{authoredReference}' did not resolve to a real file.");
        Assert.True(File.Exists(resolved), $"Resolved media file is missing: '{resolved}'.");
        Assert.Equal(expectedMagic, File.ReadAllBytes(resolved!).Take(expectedMagic.Length).ToArray());
        Assert.True(
            new FileInfo(resolved).Length > expectedMagic.Length,
            $"Resolved media file looks truncated: '{resolved}'.");
    }

    /// <summary>
    /// HPA-1020 BGA presence gate: renders the same mixed-case scene without
    /// #AVI01/channel-54 triggers, then compares both MP4s at two known
    /// in-clip chart times (3000/3500 ms) inside the visible in-bounds
    /// region. Sample timestamps are derived per run from that run's own
    /// playback-start anchor (sealed frames + song time at the first
    /// readable playback frame): preview poll overshoot and activation delay
    /// change the sealed preview prefix per run, so no fixed video
    /// timestamp names the same chart time in both renders. The probe clip
    /// alternates full-frame red/blue at 10 fps, so a
    /// working pipeline churns the region by tens of levels between the BGA
    /// run and the control AND between the two BGA samples (opposite flash
    /// phases 500 ms apart), while the control stays static. All four
    /// comparisons are asserted: presence twice, BGA advancement (proves the
    /// churn is the flash, not a frozen frame), and control stillness
    /// (attributes the churn to the video, not animation). The verdict and
    /// the margin MADs are recorded in render-bga-evidence.txt.
    /// </summary>
    private static async Task AssertBgaControlComparisonAsync(
        string repoRoot,
        string recorderDll,
        string runRoot,
        string ffmpegPath,
        string bgaPublishedPath,
        string bgaRunFile,
        long bgaSealedCount,
        E2EFixture fixture,
        CancellationToken cancellationToken)
    {
        var controlFixture = E2EFixtureBuilder.BuildMixedCaseRenderFixture(
            Path.Combine(runRoot, "control"),
            repoRoot,
            E2EGameLaunch.ResolveApiPort(),
            includeBackgroundVideo: false);
        var controlOutput = Path.Combine(controlFixture.RunRoot, "cli-output");
        Directory.CreateDirectory(controlOutput);

        var (controlExit, controlStdout, controlStderr) = await RunRenderCliAsync(
            repoRoot,
            recorderDll,
            controlFixture.ChartPath,
            controlOutput,
            CliTimeout,
            cancellationToken,
            songRoot: controlFixture.DtxRoot);
        Assert.True(
            controlExit == 0,
            $"Control (no-BGA) render exited with code {controlExit}.\nSTDOUT:\n{controlStdout}\nSTDERR:\n{controlStderr}");
        var controlRunFile = await VerifySuccessfulRender(controlOutput, expectedTotalNotes: 6, cancellationToken);
        using var controlDocument = JsonDocument.Parse(await File.ReadAllTextAsync(controlRunFile, cancellationToken));
        var controlSealed = controlDocument.RootElement.GetProperty("sealedFrameCount").GetInt64();
        var controlPublished = Assert.Single(Directory.EnumerateFiles(controlOutput, "*.mp4"));

        // Anchor each run to its own playback-start anchor instead of
        // sampling both renders at fixed timestamps: preview poll
        // overshoot and activation delay extend the sealed preview prefix
        // by a run-varying amount, so equal video timestamps need not name
        // equal chart times (or land inside the three-second clip at all).
        var bgaFirstSeconds = await ChartTimeSampleSecondsAsync(bgaRunFile, 3000, cancellationToken);
        var bgaSecondSeconds = await ChartTimeSampleSecondsAsync(bgaRunFile, 3500, cancellationToken);
        var controlFirstSeconds = await ChartTimeSampleSecondsAsync(controlRunFile, 3000, cancellationToken);
        var controlSecondSeconds = await ChartTimeSampleSecondsAsync(controlRunFile, 3500, cancellationToken);
        var bgaDuration = bgaSealedCount / 60.0;
        var controlDuration = controlSealed / 60.0;
        Assert.True(
            bgaFirstSeconds >= 0 && bgaSecondSeconds < bgaDuration - 0.5,
            $"BGA render ({bgaDuration:F1}s) cannot sample chart 3000/3500 ms at {bgaFirstSeconds:F2}s/{bgaSecondSeconds:F2}s.");
        Assert.True(
            controlFirstSeconds >= 0 && controlSecondSeconds < controlDuration - 0.5,
            $"Control render ({controlDuration:F1}s) cannot sample chart 3000/3500 ms at {controlFirstSeconds:F2}s/{controlSecondSeconds:F2}s.");

        // Left of the lane field (lanes start at x=295) but inside the
        // aspect-fit video rect (64x48 into 1280x720 = 960x720 at x160-1120):
        // the gauge panel covers the right side, so the left strip is the
        // quiet in-bounds window (control self-diff <= ~2 levels).
        const int left = 160;
        const int top = 250;
        const int right = 295;
        const int bottom = 470;
        foreach (var stale in Directory.EnumerateFiles(
            fixture.ArtifactRoot,
            "render-bga-control-*.rgb"))
        {
            File.Delete(stale);
        }

        var bgaFirst = await DecodeRawFrameAsync(ffmpegPath, bgaPublishedPath, bgaFirstSeconds, fixture.ArtifactRoot, "bga-first", cancellationToken);
        var bgaSecond = await DecodeRawFrameAsync(ffmpegPath, bgaPublishedPath, bgaSecondSeconds, fixture.ArtifactRoot, "bga-second", cancellationToken);
        var controlFirst = await DecodeRawFrameAsync(ffmpegPath, controlPublished, controlFirstSeconds, fixture.ArtifactRoot, "control-first", cancellationToken);
        var controlSecond = await DecodeRawFrameAsync(ffmpegPath, controlPublished, controlSecondSeconds, fixture.ArtifactRoot, "control-second", cancellationToken);
        var presenceFirst = RectMeanAbsDelta(bgaFirst, controlFirst, left, top, right, bottom);
        var presenceSecond = RectMeanAbsDelta(bgaSecond, controlSecond, left, top, right, bottom);
        var bgaAdvances = RectMeanAbsDelta(bgaFirst, bgaSecond, left, top, right, bottom);
        var controlStill = RectMeanAbsDelta(controlFirst, controlSecond, left, top, right, bottom);

        // Presence gate: the flash clip must churn the region at both
        // in-clip samples (tens of levels measured; threshold 10 keeps an
        // order of magnitude over the <= ~2.5 control self-diff noise).
        Assert.True(
            presenceFirst > 10.0,
            $"BGA run must differ from the no-BGA control at chart 3000 ms (MAD {presenceFirst:F1}, want > 10).");
        Assert.True(
            presenceSecond > 10.0,
            $"BGA run must differ from the no-BGA control at chart 3500 ms (MAD {presenceSecond:F1}, want > 10).");
        Assert.True(
            bgaAdvances > 10.0,
            $"BGA run must advance between opposite flash phases (MAD {bgaAdvances:F1}, want > 10).");
        Assert.True(
            controlStill < 5.0,
            $"Control run must stay static between the samples (MAD {controlStill:F1}, want < 5).");

        var lines = new System.Text.StringBuilder();
        lines.AppendLine($"controlSealedFrames={controlSealed}");
        lines.AppendLine($"bgaVsControl@chart3000ms MAD={presenceFirst:F2} (bga {bgaFirstSeconds:F2}s, control {controlFirstSeconds:F2}s)");
        lines.AppendLine($"bgaVsControl@chart3500ms MAD={presenceSecond:F2} (bga {bgaSecondSeconds:F2}s, control {controlSecondSeconds:F2}s)");
        lines.AppendLine($"bgaAdvances chart3000->3500ms MAD={bgaAdvances:F2}");
        lines.AppendLine($"controlStill chart3000->3500ms MAD={controlStill:F2}");
        lines.AppendLine(
            "BGA attribution verdict: PROVEN - the in-clip in-bounds region churns "
            + "tens of levels BGA-vs-control at both chart-anchored samples, advances "
            + "between opposite flash phases, and the control is static; the signal "
            + "is composited background video, not gameplay animation.");
        var evidencePath = Path.Combine(fixture.ArtifactRoot, "render-bga-evidence.txt");
        var prior = File.Exists(evidencePath)
            ? await File.ReadAllTextAsync(evidencePath, cancellationToken)
            : string.Empty;
        await File.WriteAllTextAsync(evidencePath, prior + lines.ToString(), cancellationToken);

        var evidence = await File.ReadAllTextAsync(evidencePath, cancellationToken);
        Assert.Contains("controlSealedFrames=", evidence);
        Assert.Contains("BGA attribution verdict:", evidence);
    }

    /// <summary>
    /// Maps a chart time to a video timestamp for one render from that
    /// run's own playback-start anchor: the game-owned (sealed frames,
    /// song time) pair recorded at the first readable playback frame and
    /// re-published on every later step's telemetry (including Result).
    /// The published clip is one frame per sealed frame at 60 fps
    /// (proven by <see cref="VerifySuccessfulRender"/>), so
    /// sampleFrame = anchorFrames + (chartMs - anchorSongMs) * 60 / 1000.
    /// The last anchor-bearing step wins: a PerformanceReady step taken
    /// during the ready countdown carries no anchor (its song time is
    /// the unreadable-clock 0 placeholder), and a run whose Performance
    /// was never polled has no PerformanceReady step at all — both still
    /// leave a valid anchor on the Result steps.
    /// </summary>
    private static async Task<double> ChartTimeSampleSecondsAsync(
        string runFile,
        double chartMs,
        CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(runFile, cancellationToken));
        JsonElement? anchorTelemetry = null;
        foreach (var step in document.RootElement.GetProperty("steps").EnumerateArray())
        {
            if (step.TryGetProperty("telemetry", out var telemetry)
                && telemetry.TryGetProperty("playbackAnchorCapturedFrameCount", out _)
                && telemetry.TryGetProperty("playbackAnchorSongTimeMs", out _))
            {
                anchorTelemetry = telemetry;
            }
        }

        Assert.True(
            anchorTelemetry.HasValue,
            "Run diagnostics must carry a playback-start anchor on some step telemetry.");
        var telemetryValue = anchorTelemetry!.Value;
        var anchorFrames = telemetryValue.GetProperty("playbackAnchorCapturedFrameCount").GetInt64();
        var anchorSongMs = telemetryValue.GetProperty("playbackAnchorSongTimeMs").GetDouble();
        Assert.True(
            anchorFrames > 0,
            "Playback-start anchor must record the sealed capture frames at playback start.");
        return (anchorFrames + (chartMs - anchorSongMs) * 60.0 / 1000.0) / 60.0;
    }

    private static async Task<byte[]> DecodeRawFrameAsync(
        string ffmpegPath,
        string videoPath,
        double seconds,
        string artifactRoot,
        string tag,
        CancellationToken cancellationToken)
    {
        const int width = 1280;
        const int height = 720;
        var outputPath = Path.Combine(
            artifactRoot,
            $"render-bga-control-{tag}-{seconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}.rgb");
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
            "-ss", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-i", videoPath,
            "-frames:v", "1",
            "-f", "rawvideo",
            "-pix_fmt", "rgb24",
            outputPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        await RunBoundedProcessAsync(startInfo, TimeSpan.FromSeconds(60), "control frame decode", cancellationToken);
        var bytes = await File.ReadAllBytesAsync(outputPath, cancellationToken);
        Assert.Equal(width * height * 3, bytes.Length);
        return bytes;
    }

    private static double RectMeanAbsDelta(byte[] first, byte[] second, int left, int top, int right, int bottom)
    {
        const int width = 1280;
        Assert.Equal(first.Length, second.Length);
        var total = 0L;
        var count = 0L;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var offset = (y * width + x) * 3;
                total += Math.Abs(first[offset] - second[offset]);
                total += Math.Abs(first[offset + 1] - second[offset + 1]);
                total += Math.Abs(first[offset + 2] - second[offset + 2]);
                count += 3;
            }
        }

        return (double)total / count;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
