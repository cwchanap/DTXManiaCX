using System.Text.Json;
using DTXMania.Automation.Telemetry;
using DTXMania.VideoRecorder.Diagnostics;

namespace DTXMania.VideoRecorder.Tests.Diagnostics;

public sealed class RecorderDiagnosticsTests
{
    /// <summary>
    /// Neither the bootstrap/sandbox configuration file nor the authoritative
    /// SQLite source database may ever leak into diagnostic output.
    /// </summary>
    private static readonly string[] ForbiddenDiagnosticFiles = { "Config.ini", "config.db" };

    [Fact]
    public async Task WriteAsync_ShouldEmitExactlyThreeSanitizedFilesAndSelectedEvidence()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            const string apiKey = "api-secret-123";
            const string obsPassword = "obs-password-456";
            var diagnostics = new RecorderDiagnostics(output, "run-1", apiKey, obsPassword);
            diagnostics.RecordStep("SongSelectReady", Snapshot("SongSelect", "indexed chart"));
            diagnostics.RecordObsOutcome("Connect", succeeded: true, detail: "connected");
            diagnostics.RecordObsOutcome("Start", succeeded: true, detail: "password=obs-password-456");
            diagnostics.SetRawOutputPath(Path.Combine(output, "raw.mp4"));
            diagnostics.SetPublishedPath(Path.Combine(output, "published.mp4"));
            diagnostics.SetVerifierWarning("ffprobe unavailable on PATH");
            diagnostics.MarkCompleted();

            await diagnostics.WriteAsync(
                $"CX started with API key {apiKey}\nConfig.ini should never be copied",
                $"OBS password {obsPassword}");

            var runDirectory = Path.Combine(output, "diagnostics", "run-1");
            Assert.True(Directory.Exists(runDirectory));
            Assert.Equal(
                new[] { "cx-stderr.log", "cx-stdout.log", "run.json" },
                Directory.EnumerateFiles(runDirectory)
                    .Select(Path.GetFileName)
                    .OrderBy(static name => name, StringComparer.Ordinal)
                    .ToArray());
            Assert.DoesNotContain(
                Directory.EnumerateFiles(runDirectory, "*", SearchOption.AllDirectories),
                path => ForbiddenDiagnosticFiles.Contains(
                    Path.GetFileName(path),
                    StringComparer.OrdinalIgnoreCase));

            var allText = string.Join(
                "\n",
                Directory.EnumerateFiles(runDirectory).Select(File.ReadAllText));
            Assert.DoesNotContain(apiKey, allText, StringComparison.Ordinal);
            Assert.DoesNotContain(obsPassword, allText, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(runDirectory, "run.json")));
            var root = document.RootElement;
            Assert.Equal("Completed", root.GetProperty("status").GetString());
            Assert.Equal("SongSelectReady", root.GetProperty("lastCompletedStep").GetString());
            Assert.Equal("SongSelect", root.GetProperty("steps")[0].GetProperty("telemetry").GetProperty("stageType").GetString());
            Assert.Equal("indexed chart", root.GetProperty("steps")[0].GetProperty("telemetry").GetProperty("selectedSongTitle").GetString());
            Assert.Equal("raw.mp4", Path.GetFileName(root.GetProperty("rawOutputPath").GetString()));
            Assert.Equal("published.mp4", Path.GetFileName(root.GetProperty("publishedPath").GetString()));
            Assert.Equal("ffprobe unavailable on PATH", root.GetProperty("verifierWarning").GetString());
            Assert.Equal(2, root.GetProperty("obsOutcomes").GetArrayLength());
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_WhenGameApiPortSet_ShouldRecordNonSecretChildPort()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "run-port", "api-secret", "obs-secret");
            diagnostics.SetGameApiPort(43210);
            diagnostics.MarkCompleted();

            await diagnostics.WriteAsync("stdout", "stderr");

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(output, "diagnostics", "run-port", "run.json")));
            Assert.Equal(43210, document.RootElement.GetProperty("gameApiPort").GetInt32());
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_OnFailure_ShouldRetainFailureAndSandboxEvidence()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "run-failure", "api-secret", "obs-secret");
            diagnostics.RecordStep("ObsStarted");
            diagnostics.MarkFailure(
                new InvalidOperationException("capture failed"),
                retainedSandboxPath: Path.Combine(output, "sandbox", "run-failure"));

            await diagnostics.WriteAsync("stdout", "stderr");

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(output, "diagnostics", "run-failure", "run.json")));
            var root = document.RootElement;
            Assert.Equal("Failed", root.GetProperty("status").GetString());
            Assert.Equal("ObsStarted", root.GetProperty("lastCompletedStep").GetString());
            Assert.Equal("capture failed", root.GetProperty("failure").GetString());
            Assert.Equal(
                Path.Combine(output, "sandbox", "run-failure"),
                root.GetProperty("retainedSandboxPath").GetString());
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_WhenFailureFollowsCompletionAfterRollback_ShouldNotClaimPublishedFileOrCompletedStep()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            // Rolled-back publish: the published file no longer exists when
            // the failure is recorded, so evidence must not keep claiming it
            // (or "Completed" as the last completed step).
            var rolledBack = new RecorderDiagnostics(output, "run-rolled-back", string.Empty, string.Empty);
            rolledBack.RecordStep("ArtifactVerified");
            rolledBack.RecordStep("Completed");
            rolledBack.SetPublishedPath(Path.Combine(output, "capture.mp4"));
            rolledBack.MarkCompleted();
            rolledBack.MarkFailure(new IOException("sandbox locked"));

            await rolledBack.WriteAsync("stdout", "stderr");

            using var rolledBackDocument = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(output, "diagnostics", "run-rolled-back", "run.json")));
            var rolledBackRoot = rolledBackDocument.RootElement;
            Assert.Equal("Failed", rolledBackRoot.GetProperty("status").GetString());
            Assert.False(rolledBackRoot.TryGetProperty("publishedPath", out _));
            Assert.Equal("ArtifactVerified", rolledBackRoot.GetProperty("lastCompletedStep").GetString());

            // Refused rollback: the published file still exists, so its
            // recorded path stays truthful while "Completed" is still
            // demoted for the run that failed finalization.
            var retainedPath = Path.Combine(output, "capture.mp4");
            await File.WriteAllBytesAsync(retainedPath, new byte[] { 1, 2, 3, 4 });
            var retained = new RecorderDiagnostics(output, "run-retained", string.Empty, string.Empty);
            retained.RecordStep("ArtifactVerified");
            retained.RecordStep("Completed");
            retained.SetPublishedPath(retainedPath);
            retained.MarkCompleted();
            retained.MarkFailure(new IOException("sandbox locked"));

            await retained.WriteAsync("stdout", "stderr");

            using var retainedDocument = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(output, "diagnostics", "run-retained", "run.json")));
            var retainedRoot = retainedDocument.RootElement;
            Assert.Equal(retainedPath, retainedRoot.GetProperty("publishedPath").GetString());
            Assert.Equal("ArtifactVerified", retainedRoot.GetProperty("lastCompletedStep").GetString());
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_WhenFailureBeforeMarkCompletedAfterRollback_ShouldNotClaimPublishedFileOrCompletedStep()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            // Cancellation lands between RecordArtifact and MarkCompleted:
            // the published path and "Completed" step are recorded but the
            // status is still Running when rollback removes the file and
            // the failure is marked. Evidence must reconcile identically
            // to the post-completion case above.
            var diagnostics = new RecorderDiagnostics(output, "run-cancelled", string.Empty, string.Empty);
            diagnostics.RecordStep("ArtifactVerified");
            diagnostics.RecordStep("Completed");
            diagnostics.SetPublishedPath(Path.Combine(output, "capture.mp4"));
            diagnostics.MarkFailure(new OperationCanceledException());

            await diagnostics.WriteAsync("stdout", "stderr");

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(output, "diagnostics", "run-cancelled", "run.json")));
            var root = document.RootElement;
            Assert.Equal("Failed", root.GetProperty("status").GetString());
            Assert.False(root.TryGetProperty("publishedPath", out _));
            Assert.Equal("ArtifactVerified", root.GetProperty("lastCompletedStep").GetString());
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_WhenSecretIsPathSubstringAndRollbackRetainedFile_ShouldKeepPublishedPath()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            // The actual published path is retained for the filesystem
            // check even when sanitization would rewrite it (secret
            // "renders" appears in the output path): a retained file
            // must keep its diagnostic path, sanitized only on write.
            var rendersDirectory = Path.Combine(output, "renders");
            Directory.CreateDirectory(rendersDirectory);
            var published = Path.Combine(rendersDirectory, "capture.mp4");
            await File.WriteAllBytesAsync(published, new byte[] { 1, 2, 3, 4 });

            var diagnostics = new RecorderDiagnostics(output, "run-secret-path", string.Empty, "renders");
            diagnostics.RecordStep("ArtifactVerified");
            diagnostics.RecordStep("Completed");
            diagnostics.SetPublishedPath(published);
            diagnostics.MarkCompleted();
            diagnostics.MarkFailure(new IOException("sandbox locked"));

            await diagnostics.WriteAsync("stdout", "stderr");

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(output, "diagnostics", "run-secret-path", "run.json")));
            var publishedPath = document.RootElement.GetProperty("publishedPath").GetString();
            Assert.NotNull(publishedPath);
            Assert.Contains("<redacted>", publishedPath, StringComparison.Ordinal);
            Assert.Equal("ArtifactVerified", document.RootElement.GetProperty("lastCompletedStep").GetString());
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_WhenTelemetryHasPlaybackAnchor_ShouldPersistAnchorOnStep()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            using var anchorDocument = JsonDocument.Parse(
                "{\"stageType\":\"Result\",\"playbackAnchorCapturedFrameCount\":900,\"playbackAnchorSongTimeMs\":12.5}");
            var snapshot = new GameStateSnapshot
            {
                CustomData = new Dictionary<string, JsonElement>
                {
                    ["telemetry"] = anchorDocument.RootElement.Clone()
                }
            };
            var diagnostics = new RecorderDiagnostics(output, "run-anchor", string.Empty, string.Empty);
            diagnostics.RecordStep("ResultCompleted", snapshot);

            await diagnostics.WriteAsync("stdout", "stderr");

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(output, "diagnostics", "run-anchor", "run.json")));
            var telemetry = document.RootElement.GetProperty("steps")[0].GetProperty("telemetry");
            Assert.Equal(900L, telemetry.GetProperty("playbackAnchorCapturedFrameCount").GetInt64());
            Assert.Equal(12.5, telemetry.GetProperty("playbackAnchorSongTimeMs").GetDouble());
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    private static GameStateSnapshot Snapshot(string stage, string selectedSongTitle)
    {
        using var document = JsonDocument.Parse(
            $"{{\"stageType\":\"{stage}\",\"selectedSongTitle\":\"{selectedSongTitle}\",\"totalNotes\":3}}");
        return new GameStateSnapshot
        {
            CustomData = new Dictionary<string, JsonElement>
            {
                ["telemetry"] = document.RootElement.Clone()
            }
        };
    }

    [Fact]
    public void RecordHoldResult_TargetBeforeBaseline_ShouldAcceptAnAlreadyCompleteHold()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "run-late", "api-secret", "obs-secret");

            // Result first drew at 1000; 189 frames later is 1189, before the 1250 baseline.
            diagnostics.RecordHoldResult(
                baselineFrameCount: 1250, targetFrameCount: 1189, observedFrameCount: 1250, startFrameCount: 1000);

            Assert.Throws<ArgumentOutOfRangeException>(
                () => diagnostics.RecordHoldResult(baselineFrameCount: 1250, targetFrameCount: -1, observedFrameCount: 1250));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => diagnostics.RecordHoldResult(baselineFrameCount: 1250, targetFrameCount: 1189, observedFrameCount: 1100));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => diagnostics.RecordHoldResult(
                    baselineFrameCount: 1250, targetFrameCount: 1189, observedFrameCount: 1250, startFrameCount: 1200));
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_WithScreenshotsAndCaptureEvidence_ShouldPersistPngsAndEvidenceWithoutBase64()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "run-shots", "api-secret", "obs-secret");
            diagnostics.SetCaptureBackend("offline");
            diagnostics.RecordHoldResult(
                baselineFrameCount: 120,
                targetFrameCount: 420,
                observedFrameCount: 431);
            diagnostics.SetSealedFrameCount(431);
            const string shot = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
            diagnostics.SetScreenshot(
                RecorderDiagnostics.PreparedSongSelectScreenshotFileName,
                shot);
            diagnostics.SetScreenshot(
                RecorderDiagnostics.CompletedResultScreenshotFileName,
                shot);
            diagnostics.MarkCompleted();

            await diagnostics.WriteAsync("stdout", "stderr");

            var runDirectory = Path.Combine(output, "diagnostics", "run-shots");
            Assert.Equal(
                new[] { "completed-result.png", "cx-stderr.log", "cx-stdout.log", "prepared-song-select.png", "run.json" },
                Directory.EnumerateFiles(runDirectory)
                    .Select(Path.GetFileName)
                    .OrderBy(static name => name, StringComparer.Ordinal)
                    .ToArray());

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(runDirectory, "run.json")));
            var root = document.RootElement;
            Assert.Equal("offline", root.GetProperty("captureBackend").GetString());
            var hold = root.GetProperty("hold");
            Assert.Equal(120, hold.GetProperty("baselineFrameCount").GetInt64());
            Assert.Equal(120, hold.GetProperty("startFrameCount").GetInt64());
            Assert.Equal(420, hold.GetProperty("targetFrameCount").GetInt64());
            Assert.Equal(431, hold.GetProperty("observedFrameCount").GetInt64());
            Assert.Equal(11, hold.GetProperty("overshoot").GetInt64());
            Assert.Equal(431, root.GetProperty("sealedFrameCount").GetInt64());
            var allText = string.Join(
                "\n",
                Directory.EnumerateFiles(runDirectory).Select(File.ReadAllText));
            Assert.DoesNotContain(shot, allText, StringComparison.Ordinal);

            var expected = Convert.FromBase64String(shot);
            Assert.Equal(
                expected,
                await File.ReadAllBytesAsync(
                    Path.Combine(runDirectory, "prepared-song-select.png")));
            Assert.Equal(
                expected,
                await File.ReadAllBytesAsync(
                    Path.Combine(runDirectory, "completed-result.png")));
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task WriteAsync_OnFailure_ShouldRetainCapturedScreenshots()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "run-partial", "api-secret", string.Empty);
            const string shot = "aGVsbG8=";
            diagnostics.SetScreenshot(
                RecorderDiagnostics.PreparedSongSelectScreenshotFileName,
                shot);
            diagnostics.MarkFailure(new InvalidOperationException("Result screenshot failed"));

            await diagnostics.WriteAsync("stdout", "stderr");

            var runDirectory = Path.Combine(output, "diagnostics", "run-partial");
            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(runDirectory, "run.json")));
            Assert.Equal("Failed", document.RootElement.GetProperty("status").GetString());
            Assert.Equal(
                Convert.FromBase64String(shot),
                await File.ReadAllBytesAsync(
                    Path.Combine(runDirectory, "prepared-song-select.png")));
            Assert.False(File.Exists(Path.Combine(runDirectory, "completed-result.png")));
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-base64!!")]
    public void SetScreenshot_WithInvalidPayload_ShouldReject(string? payload)
    {
        // The constructor touches no filesystem state, so no cleanup is needed.
        var diagnostics = new RecorderDiagnostics(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            "run-invalid");

        Assert.ThrowsAny<Exception>(
            () => diagnostics.SetScreenshot("shot.png", payload!));
    }

    [Fact]
    public void SetScreenshot_WithPathTraversalName_ShouldReject()
    {
        var diagnostics = new RecorderDiagnostics(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            "run-traversal");

        Assert.Throws<ArgumentException>(
            () => diagnostics.SetScreenshot("../escape.png", "aGVsbG8="));
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "dtx-video-diagnostics-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }
}
