using DTXMania.VideoRecorder.Media;

namespace DTXMania.VideoRecorder.Tests.Media;

public sealed class RecordingArtifactVerifierTests
{
    [Fact]
    public async Task VerifyAndPublishAsync_ShouldRejectRelativeRawPath()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync("recordings\\capture.mp4", obsRoot, Path.Combine(root, "published")));

            Assert.Contains("fully qualified", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_ShouldRejectRawPathOutsideObsRoot()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var outside = Path.Combine(root, "outside.mp4");
            await File.WriteAllTextAsync(outside, "raw");
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(outside, obsRoot, Path.Combine(root, "published")));

            Assert.Contains("outside", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifyAndPublishAsync_ShouldRejectMissingOrEmptyRawFile(bool empty)
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            if (empty)
                await File.WriteAllBytesAsync(raw, Array.Empty<byte>());
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, Path.Combine(root, "published")));

            Assert.Contains(empty ? "empty" : "not found", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_ShouldRejectDestinationCollision()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var publishRoot = Directory.CreateDirectory(Path.Combine(root, "published")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            var destination = Path.Combine(publishRoot, "capture.mp4");
            await File.WriteAllTextAsync(raw, "raw");
            await File.WriteAllTextAsync(destination, "existing");
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, publishRoot));

            Assert.Contains("collision", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_ShouldCopySuccessfullyAndPreserveRawWithFfprobeWarning()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var publishRoot = Directory.CreateDirectory(Path.Combine(root, "published")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            var bytes = new byte[] { 1, 2, 3, 4 };
            await File.WriteAllBytesAsync(raw, bytes);
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);

            var result = await verifier.VerifyAndPublishAsync(raw, obsRoot, publishRoot);

            Assert.Equal(raw, result.RawPath);
            Assert.Equal(Path.Combine(publishRoot, "capture.mp4"), result.PublishedPath);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(raw));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(result.PublishedPath));
            Assert.Contains("ffprobe", result.Warning, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WhenFfprobeReportsOnlyVideo_ShouldFailClosed()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllTextAsync(raw, "raw");
            var ffprobe = CreateFfprobeFixture(
                root,
                "video-only",
                "{\"streams\":[{\"codec_type\":\"video\"}]}");
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(2), () => ffprobe);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, Path.Combine(root, "published")));

            Assert.Contains("video", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("audio", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WhenFfprobeReportsAudioAndVideo_ShouldPublishWithoutWarning()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var publishRoot = Directory.CreateDirectory(Path.Combine(root, "published")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllTextAsync(raw, "raw");
            var ffprobe = CreateFfprobeFixture(
                root,
                "audio-video",
                "{\"streams\":[{\"codec_type\":\"video\"},{\"codec_type\":\"audio\"}]}");
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(2), () => ffprobe);

            var result = await verifier.VerifyAndPublishAsync(raw, obsRoot, publishRoot);

            Assert.Null(result.Warning);
            Assert.True(File.Exists(result.PublishedPath));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WhenFfprobeHangs_ShouldFailWithTimeout()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllTextAsync(raw, "raw");
            var ffprobe = CreateSleepingFfprobeFixture(root, "sleeping");
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromMilliseconds(200), () => ffprobe);

            var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, Path.Combine(root, "published")));

            Assert.Contains("ffprobe", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WhenFfprobeExitsNonZero_ShouldFailWithExitCodeAndStdError()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllTextAsync(raw, "raw");
            var ffprobe = CreateFailingFfprobeFixture(root, "failing", "no such file or stream");
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(2), () => ffprobe);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, Path.Combine(root, "published")));

            Assert.Contains("ffprobe failed", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("exit code 1", exception.Message, StringComparison.Ordinal);
            Assert.Contains("no such file or stream", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData("capture.mkv")]
    [InlineData("capture")]
    public async Task VerifyAndPublishAsync_WithNonMp4RawFile_ShouldRejectUnfinalized(string fileName)
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, fileName);
            await File.WriteAllBytesAsync(raw, new byte[] { 1, 2, 3, 4 });
            var verifier = new RecordingArtifactVerifier(
                TimeSpan.FromSeconds(1), () => null, requireFinalizedMp4: true);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, Path.Combine(root, "published")));

            Assert.Contains("MP4", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WithPartialRawFile_ShouldRejectPartial()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.partial.mp4");
            await File.WriteAllBytesAsync(raw, new byte[] { 1, 2, 3, 4 });
            var verifier = new RecordingArtifactVerifier(
                TimeSpan.FromSeconds(1), () => null, requireFinalizedMp4: true);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, Path.Combine(root, "published")));

            Assert.Contains("partial", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WithMkvRawFileWithoutFinalizedMp4Requirement_ShouldPublish()
    {
        // Record mode: OBS may be configured for MKV/MOV/FLV; the verifier
        // must publish those exactly as it did before render shared it.
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mkv");
            await File.WriteAllBytesAsync(raw, new byte[] { 1, 2, 3, 4 });
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);

            var result = await verifier.VerifyAndPublishAsync(
                raw, obsRoot, Path.Combine(root, "published"));

            Assert.True(File.Exists(result.PublishedPath));
            Assert.EndsWith(".mkv", result.PublishedPath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WithRequireFfprobeAndMissingTool_ShouldFailClosed()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllBytesAsync(raw, new byte[] { 1, 2, 3, 4 });
            var verifier = new RecordingArtifactVerifier(
                TimeSpan.FromSeconds(1),
                () => null,
                requireFfprobe: true);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, Path.Combine(root, "published")));

            Assert.Contains("ffprobe", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(Path.Combine(root, "published")));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WithoutRequireFfprobe_ShouldWarnAndPublish()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllBytesAsync(raw, new byte[] { 1, 2, 3, 4 });
            var verifier = new RecordingArtifactVerifier(
                TimeSpan.FromSeconds(1),
                () => null,
                requireFfprobe: false);

            var result = await verifier.VerifyAndPublishAsync(
                raw, obsRoot, Path.Combine(root, "published"));

            Assert.Contains("ffprobe", result.Warning, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(result.PublishedPath));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WhenCanceledBeforeCopy_ShouldLeaveNoPublishedOrStagingFiles()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var publishRoot = Path.Combine(root, "published");
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllBytesAsync(raw, new byte[] { 1, 2, 3, 4 });
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                verifier.VerifyAndPublishAsync(raw, obsRoot, publishRoot, cancellation.Token));

            Assert.False(File.Exists(Path.Combine(publishRoot, "capture.mp4")));
            Assert.Empty(Directory.Exists(publishRoot)
                ? Directory.EnumerateFiles(publishRoot, "*.staging-*")
                : Array.Empty<string>());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WhenCanceledDuringCopy_ShouldLeaveNoPublishedOrStagingFiles()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var publishRoot = Path.Combine(root, "published");
            var raw = Path.Combine(obsRoot, "capture.mp4");
            // 256 MiB keeps the staged copy in flight long enough for the
            // cancel below to land mid-copy; both the copy-abort and the
            // post-copy commit check must leave nothing published. The cancel
            // is issued synchronously once VerifyAndPublishAsync has run to
            // its first incomplete await (the staged copy on the threadpool),
            // not via CancelAfter: a wall-clock timer flaked twice on the
            // loaded macOS CI runner, where the timer was starved past the
            // end of the copy even at 256 MiB.
            await using (var stream = File.Create(raw))
            {
                var chunk = new byte[1024 * 1024];
                for (var written = 0; written < 256; written++)
                    await stream.WriteAsync(chunk);
            }
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(30), () => null);
            using var cancellation = new CancellationTokenSource();

            var publishTask = verifier.VerifyAndPublishAsync(
                raw, obsRoot, publishRoot, cancellation.Token);
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publishTask);

            Assert.False(File.Exists(Path.Combine(publishRoot, "capture.mp4")));
            Assert.Empty(Directory.Exists(publishRoot)
                ? Directory.EnumerateFiles(publishRoot, "*.staging-*")
                : Array.Empty<string>());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task VerifyAndPublishAsync_WhenCommitSucceeds_ShouldLeaveNoStagingFiles()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var obsRoot = Directory.CreateDirectory(Path.Combine(root, "obs")).FullName;
            var publishRoot = Directory.CreateDirectory(Path.Combine(root, "published")).FullName;
            var raw = Path.Combine(obsRoot, "capture.mp4");
            await File.WriteAllBytesAsync(raw, new byte[] { 1, 2, 3, 4 });
            var verifier = new RecordingArtifactVerifier(TimeSpan.FromSeconds(1), () => null);

            var result = await verifier.VerifyAndPublishAsync(raw, obsRoot, publishRoot);

            Assert.True(File.Exists(result.PublishedPath));
            Assert.Empty(Directory.EnumerateFiles(publishRoot, "*.staging-*"));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FilterSupportedWindowsExtensions_WhenPathExtMissing_ShouldFallBackToCanonicalOrder(
        string? pathExt)
    {
        var extensions = RecordingArtifactVerifier.FilterSupportedWindowsExtensions(pathExt);

        Assert.Equal(new[] { ".com", ".exe", ".cmd", ".bat" }, extensions);
    }

    [Fact]
    public void FilterSupportedWindowsExtensions_ShouldExcludeUnsupportedScriptExtensions()
    {
        // Stock Windows PATHEXT plus Python installer entries; only
        // .com/.exe/.cmd/.bat can be launched by CreateFfprobeStartInfo with
        // UseShellExecute=false (.com/.exe directly, .cmd/.bat via cmd.exe).
        var pathExt = ".COM;.EXE;.BAT;.CMD;.VBS;.VBE;.JS;.JSE;.WSF;.WSH;.MSC;.PY;.PYW";

        var extensions = RecordingArtifactVerifier.FilterSupportedWindowsExtensions(pathExt);

        Assert.Equal(new[] { ".COM", ".EXE", ".BAT", ".CMD" }, extensions);
    }

    [Fact]
    public void FilterSupportedWindowsExtensions_ShouldPreservePathExtPrecedenceAndDeduplicateCaseInsensitively()
    {
        // A user who reordered PATHEXT to prefer .cmd shims should get that order;
        // the duplicate .CMD later in the list must be dropped.
        var pathExt = ".CMD;.exe;.bat;.CMD";

        var extensions = RecordingArtifactVerifier.FilterSupportedWindowsExtensions(pathExt);

        Assert.Equal(new[] { ".CMD", ".exe", ".bat" }, extensions);
    }

    [Fact]
    public void FilterSupportedWindowsExtensions_ShouldReturnEmptyWhenPathExtHasNoSupportedEntries()
    {
        var pathExt = ".VBS;.JS;.PY";

        var extensions = RecordingArtifactVerifier.FilterSupportedWindowsExtensions(pathExt);

        Assert.Empty(extensions);
    }

    private static string CreateFfprobeFixture(string root, string name, string json)
    {
        if (OperatingSystem.IsWindows())
        {
            var windowsPath = Path.Combine(root, name + ".cmd");
            File.WriteAllText(
                windowsPath,
                $"@echo off{Environment.NewLine}echo {json}{Environment.NewLine}");
            return windowsPath;
        }

        var path = Path.Combine(root, name);
        File.WriteAllText(path, $"#!/bin/sh{Environment.NewLine}printf '%s' '{json}'{Environment.NewLine}");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static string CreateSleepingFfprobeFixture(string root, string name)
    {
        if (OperatingSystem.IsWindows())
        {
            var windowsPath = Path.Combine(root, name + ".cmd");
            // ping is used as a portable sleep that works under cmd with redirected streams.
            File.WriteAllText(
                windowsPath,
                $"@echo off{Environment.NewLine}ping 127.0.0.1 -n 30 >nul{Environment.NewLine}");
            return windowsPath;
        }

        var path = Path.Combine(root, name);
        File.WriteAllText(path, $"#!/bin/sh{Environment.NewLine}sleep 30{Environment.NewLine}");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static string CreateFailingFfprobeFixture(string root, string name, string stderr)
    {
        if (OperatingSystem.IsWindows())
        {
            var windowsPath = Path.Combine(root, name + ".cmd");
            File.WriteAllText(
                windowsPath,
                $"@echo off{Environment.NewLine}echo {stderr} 1>&2{Environment.NewLine}exit /b 1{Environment.NewLine}");
            return windowsPath;
        }

        var path = Path.Combine(root, name);
        File.WriteAllText(
            path,
            $"#!/bin/sh{Environment.NewLine}echo '{stderr}' >&2{Environment.NewLine}exit 1{Environment.NewLine}");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "dtx-video-artifact-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }
}
