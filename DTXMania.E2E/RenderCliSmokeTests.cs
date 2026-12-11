using System.Diagnostics;
using System.Text.Json;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;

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

            var published = Assert.Single(Directory.EnumerateFiles(outputDirectory, "*.mp4"));
            Assert.True(new FileInfo(published).Length > 0, "Published MP4 is empty.");

            var diagnosticsRoot = Path.Combine(outputDirectory, "diagnostics");
            var runFile = Assert.Single(Directory.EnumerateFiles(diagnosticsRoot, "run.json", SearchOption.AllDirectories));
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(runFile));
            var root = document.RootElement;
            Assert.Equal("Completed", root.GetProperty("status").GetString());
            Assert.Equal("offline", root.GetProperty("captureBackend").GetString());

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
            Assert.Equal(6, resultTelemetry.GetProperty("totalNotes").GetInt32());
            Assert.Equal(
                resultTelemetry.GetProperty("totalNotes").GetInt32(),
                resultTelemetry.GetProperty("totalJudgements").GetInt32());

            var hold = root.GetProperty("hold");
            Assert.True(
                hold.GetProperty("observedFrameCount").GetInt64()
                    >= hold.GetProperty("targetFrameCount").GetInt64(),
                "Offline hold must seal at least baseline + 300 frames.");
            Assert.Equal(
                hold.GetProperty("observedFrameCount").GetInt64()
                    - hold.GetProperty("targetFrameCount").GetInt64(),
                hold.GetProperty("overshoot").GetInt64());
            var sealedCount = root.GetProperty("sealedFrameCount").GetInt64();
            Assert.True(sealedCount > 0, "Sealed frame count must be positive.");

            var diagnosticsDirectory = Path.GetDirectoryName(runFile)!;
            foreach (var name in new[] { "prepared-song-select.png", "completed-result.png" })
            {
                var png = await File.ReadAllBytesAsync(Path.Combine(diagnosticsDirectory, name));
                Assert.Equal(
                    new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                    png.Take(8).ToArray());
            }

            AssertMediaStreams(published);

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
                try
                {
                    E2EArtifactWriter.CopyFixtureFiles(fixture);
                }
                catch (Exception)
                {
                }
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
                exitCode == 0,
                $"dtx-video render exited with code {exitCode}.\nSTDOUT:\n{standardOutput}\nSTDERR:\n{standardError}");

            var runFile = VerifySuccessfulRender(outputDirectory, standardOutput, expectedTotalNotes: 6);

            // The mixed-case #AVI01 must resolve to a real video: decode two
            // gameplay frames and prove non-blank advancing content, retaining
            // the PNGs as evidence. Deeper visual parity stays Task 3.
            var ffmpegPath = FindOnPath("ffmpeg");
            Assert.False(
                string.IsNullOrWhiteSpace(ffmpegPath),
                "The mixed-case smoke inspects BGA frames with a PATH ffmpeg; install a full "
                + "FFmpeg build and put ffmpeg on PATH.");
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(runFile));
            var sealedCount = document.RootElement.GetProperty("sealedFrameCount").GetInt64();
            var published = Assert.Single(Directory.EnumerateFiles(outputDirectory, "*.mp4"));
            await AssertGameplayBgaEvidenceAsync(
                ffmpegPath!,
                published,
                sealedCount,
                fixture,
                CancellationToken.None);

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
        var apiPort = E2EGameLaunch.ResolveApiPort();
        var fixture = E2EFixtureBuilder.BuildMixedCaseRenderFixture(
            runRoot,
            repoRoot,
            apiPort,
            includePreviewAudio: false);
        var outputDirectory = Path.Combine(runRoot, "cli-output");
        Directory.CreateDirectory(outputDirectory);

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
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(runFile));
        Assert.Equal("Failed", document.RootElement.GetProperty("status").GetString());
        Assert.Contains(
            "preview",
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

        // The owned game must be gone with the CLI: its API port no longer answers.
        await AssertGamePortClosedAsync(apiPort);
    }

    /// <summary>
    /// Shared success assertions for both render smokes (Task-1 six-note
    /// chart and the mixed-case library): exit, published MP4, diagnostics
    /// preview/Result frame hold, clear completion, sealed count and the two
    /// retained screenshots. Returns the diagnostics run.json path.
    /// </summary>
    private static string VerifySuccessfulRender(
        string outputDirectory,
        string standardOutput,
        int expectedTotalNotes)
    {
        var published = Assert.Single(Directory.EnumerateFiles(outputDirectory, "*.mp4"));
        Assert.True(new FileInfo(published).Length > 0, "Published MP4 is empty.");

        var diagnosticsRoot = Path.Combine(outputDirectory, "diagnostics");
        var runFile = Assert.Single(Directory.EnumerateFiles(diagnosticsRoot, "run.json", SearchOption.AllDirectories));
        using var document = JsonDocument.Parse(File.ReadAllText(runFile));
        var root = document.RootElement;
        Assert.Equal("Completed", root.GetProperty("status").GetString());
        Assert.Equal("offline", root.GetProperty("captureBackend").GetString());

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

        var hold = root.GetProperty("hold");
        Assert.True(
            hold.GetProperty("observedFrameCount").GetInt64()
                >= hold.GetProperty("targetFrameCount").GetInt64(),
            "Offline hold must seal at least baseline + 300 frames.");
        Assert.Equal(
            hold.GetProperty("observedFrameCount").GetInt64()
                - hold.GetProperty("targetFrameCount").GetInt64(),
            hold.GetProperty("overshoot").GetInt64());
        var sealedCount = root.GetProperty("sealedFrameCount").GetInt64();
        Assert.True(sealedCount > 0, "Sealed frame count must be positive.");

        var diagnosticsDirectory = Path.GetDirectoryName(runFile)!;
        foreach (var name in new[] { "prepared-song-select.png", "completed-result.png" })
        {
            var png = File.ReadAllBytes(Path.Combine(diagnosticsDirectory, name));
            Assert.Equal(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                png.Take(8).ToArray());
        }

        AssertMediaStreams(published);
        return runFile;
    }

    /// <summary>
    /// Decodes two gameplay frames from the published MP4 and proves
    /// non-blank advancing content (not a frozen or black capture) while #AVI01
    /// triggers are active, retaining the PNGs plus a timestamp record in the
    /// artifact root. Deeper BGA visual parity stays Task 3.
    /// </summary>
    private static async Task AssertGameplayBgaEvidenceAsync(
        string ffmpegPath,
        string publishedPath,
        long sealedFrameCount,
        E2EFixture fixture,
        CancellationToken cancellationToken)
    {
        var durationSeconds = sealedFrameCount / 60.0;
        var firstSeconds = Math.Max(2.0, durationSeconds * 0.4);
        var secondSeconds = durationSeconds * 0.6;
        Assert.True(
            secondSeconds - firstSeconds >= 1.0,
            $"Published video is too short for BGA advancement evidence ({durationSeconds:F1}s).");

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
    /// Lightweight stream-presence probe on the published MP4 (audio + video).
    /// The CLI already ran the strict N/60 verifier; this only proves the
    /// published artifact is a real audio/video file.
    /// </summary>
    private static void AssertMediaStreams(string publishedPath)
    {
        var ffprobePath = FindOnPath("ffprobe");
        Assert.False(
            string.IsNullOrWhiteSpace(ffprobePath),
            "The CLI smoke verifies the artifact with a PATH ffprobe; install a full "
            + "FFmpeg build and put ffprobe on PATH.");

        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-v", "error",
            "-show_entries", "stream=codec_type",
            "-of", "json",
            publishedPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit((int)TimeSpan.FromSeconds(60).TotalMilliseconds), "ffprobe timed out.");
        Assert.True(process.ExitCode == 0, $"ffprobe failed (exit {process.ExitCode}): {error}");

        using var document = JsonDocument.Parse(output);
        var codecs = document.RootElement
            .GetProperty("streams")
            .EnumerateArray()
            .Select(stream => stream.GetProperty("codec_type").GetString())
            .ToArray();
        Assert.Contains("video", codecs);
        Assert.Contains("audio", codecs);
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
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
