using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Offline;

namespace DTXMania.Test.Offline;

/// <summary>
/// Real-child-process coverage for the offline encoder's bounded failure paths
/// (HPA-1019 finding: a live-but-not-reading encoder or a hung finalize must not
/// freeze or leak child processes/temporary files).
/// </summary>
[Trait("Category", "Unit")]
public sealed class FfmpegVideoFrameEncoderProcessTests
{
    [Fact]
    public void WriteWithTimeout_WhenChildStaysAliveButStopsReading_ShouldAbortThroughProductionPath()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-write-timeout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        File.WriteAllBytes(temporaryPath, new byte[] { 1, 2, 3 });

        var process = StartNonReadingChild();
        // Attach around the real child so the production Abort callback (not a test
        // substitute) performs the kill and temporary-file cleanup.
        var encoder = FfmpegVideoFrameEncoder.AttachForTesting(
            process,
            temporaryPath,
            outputPath,
            frameWriteTimeout: TimeSpan.FromMilliseconds(500));
        try
        {
            // Larger than any platform pipe buffer so the write cannot complete
            // while the child never drains stdin.
            var frame = new byte[4 * 1024 * 1024];
            var stopwatch = Stopwatch.StartNew();

            Task? abortedWrite = null;
            var exception = Assert.Throws<InvalidOperationException>(() =>
                FfmpegVideoFrameEncoder.WriteWithTimeout(
                    process.StandardInput.BaseStream,
                    frame,
                    TimeSpan.FromMilliseconds(500),
                    encoder.Abort,
                    out abortedWrite));

            stopwatch.Stop();
            Assert.Contains("stopped reading capture frames", exception.Message, StringComparison.Ordinal);
            Assert.True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                $"The bounded write took {stopwatch.Elapsed}.");
            Assert.NotNull(abortedWrite);
            Assert.True(
                SpinWait.SpinUntil(
                    () => abortedWrite!.IsCompleted,
                    TimeSpan.FromSeconds(5)),
                "The aborted pipe write task was still pending after the production Abort returned.");
            Assert.True(
                process.WaitForExit(5_000),
                "The production Abort path did not kill the non-reading child.");
            Assert.False(
                File.Exists(temporaryPath),
                "The production Abort path did not delete the temporary output.");
            Assert.False(File.Exists(outputPath), "A failed write must not publish an output.");
        }
        finally
        {
            TryKill(process);
            process.WaitForExit(5_000);
            encoder.Dispose();
            process.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task FinalizeAsync_WhenChildNeverExits_ShouldTimeOutKillChildAndDeleteTemporaryFile()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-encoder-timeout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        File.WriteAllBytes(temporaryPath, new byte[] { 1, 2, 3 });

        var process = StartNonReadingChild();
        var encoder = FfmpegVideoFrameEncoder.AttachForTesting(
            process,
            temporaryPath,
            outputPath,
            frameWriteTimeout: TimeSpan.FromSeconds(1));
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
                encoder.FinalizeAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None));
            stopwatch.Stop();

            Assert.Contains("did not finish", exception.Message, StringComparison.Ordinal);
            Assert.True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                $"Finalization deadline took {stopwatch.Elapsed}.");
            Assert.True(
                process.WaitForExit(5_000),
                "The timed-out encoder child process did not exit.");
            Assert.False(File.Exists(temporaryPath), "The temporary output was not deleted.");
            Assert.False(File.Exists(outputPath), "A failed capture must not publish an output.");
        }
        finally
        {
            TryKill(process);
            process.WaitForExit(5_000);
            encoder.Dispose();
            process.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [UnixFact]
    public async Task FinalizeAsync_WhenMuxChildNeverReadsStdin_ShouldHitTheDeadlineAndKillTheMux()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-mux-timeout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var muxTemporaryPath = Path.Combine(root, "capture.mp4.mux.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        // A pre-existing, non-empty video stream: the attached child never writes
        // it, but finalization only requires the encoded video file to exist.
        File.WriteAllBytes(temporaryPath, new byte[] { 1, 2, 3 });
        var muxPidPath = Path.Combine(root, "mux.pid");
        var scriptPath = WriteMuxBehaviourScript(root, muxPidPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = scriptPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Could not start the mux-behaviour test child.");

        var encoder = FfmpegVideoFrameEncoder.AttachForTesting(
            process,
            temporaryPath,
            outputPath,
            frameWriteTimeout: TimeSpan.FromSeconds(1));
        try
        {
            var stopwatch = Stopwatch.StartNew();
            // The mux child sleeps without draining stdin, and the audio writer uses
            // synchronous stream writes that cannot observe cancellation while
            // blocked. The budget includes the shell startup needed before the
            // deadline can cut off the blocked write.
            var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
                encoder.FinalizeAsync(
                    TimeSpan.FromSeconds(2),
                    CancellationToken.None,
                    new BlockingAudioTrack(),
                    frameCount: 60));
            stopwatch.Stop();

            Assert.Contains("audio mux", exception.Message, StringComparison.Ordinal);
            Assert.True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                $"The mux deadline took {stopwatch.Elapsed}.");
            Assert.False(File.Exists(muxTemporaryPath), "The stuck mux temporary file was not deleted.");
            Assert.False(File.Exists(outputPath), "A timed-out mux must not publish an output.");
            Assert.False(File.Exists(temporaryPath), "The video temporary file was not deleted.");

            // The mux child itself must have exited, not merely been reported
            // as timed out: its pid file and partial file were written before
            // it blocked, and both are asserted before the finally cleanup.
            Assert.True(
                SpinWait.SpinUntil(() => File.Exists(muxPidPath), TimeSpan.FromSeconds(5)),
                "The mux stub never started.");
            var muxPid = int.Parse(File.ReadAllText(muxPidPath).Trim());
            Assert.True(
                SpinWait.SpinUntil(() => !IsProcessRunning(muxPid), TimeSpan.FromSeconds(5)),
                "The timed-out mux child did not exit.");
        }
        finally
        {
            TryKill(process);
            process.WaitForExit(5_000);
            encoder.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [UnixFact]
    public async Task FinalizeAsync_WhenMuxFails_ShouldKeepTheErrorAndDeleteBothPartialFiles()
    {
        var root = Directory.CreateTempSubdirectory("mux-failure-");
        try
        {
            var output = Path.Combine(root.FullName, "capture.mp4");
            var ffmpeg = WriteExecutableScript(root.FullName, "ffmpeg.sh", """
                #!/bin/sh
                for a in "$@"; do last=$a; done
                cat > /dev/null
                printf x > "$last"
                case "$last" in *.mux.partial.mp4) echo "mux failed" >&2; exit 7;; esac
                """);
            using var encoder = FfmpegVideoFrameEncoder.Start(ffmpeg, output);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                encoder.FinalizeAsync(TimeSpan.FromSeconds(10), CancellationToken.None, new MinimalAudioTrack(), 60));

            Assert.Contains("audio mux exited with code 7: mux failed", error.Message, StringComparison.Ordinal);
            Assert.Empty(root.GetFiles("*.mp4"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [UnixFact]
    public async Task FinalizeAsync_WhenMuxFileVanishesAfterProbe_ShouldFailInsteadOfPublishingVideoOnly()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-mux-vanish-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        // One script serves as both encoder and mux: drain stdin, then write a
        // non-empty file to the output argument (the last argument in both
        // invocations). The probe script deletes the mux file it is asked to
        // verify, then reports a valid 60-frame / 1-second capture.
        var ffmpegPath = WriteExecutableScript(root, "ffmpeg.sh", """
            #!/bin/sh
            for a in "$@"; do last=$a; done
            cat > /dev/null
            printf x > "$last"
            """);
        var ffprobePath = WriteExecutableScript(root, "ffprobe.sh", """
            #!/bin/sh
            for a in "$@"; do last=$a; done
            rm -f "$last"
            printf '%s' '{"streams":[{"codec_type":"video","codec_name":"h264","width":1280,"height":720,"pix_fmt":"yuv420p","nb_read_frames":"60","duration":"1.000000"},{"codec_type":"audio","codec_name":"aac","sample_rate":"48000","channels":2,"duration":"1.000000"}],"format":{"duration":"1.000000"}}'
            """);

        var encoder = FfmpegVideoFrameEncoder.Start(ffmpegPath, ffprobePath, outputPath);
        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                encoder.FinalizeAsync(
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None,
                    new MinimalAudioTrack(),
                    frameCount: 60));

            Assert.Contains("Unable to publish", exception.Message, StringComparison.Ordinal);
            Assert.False(File.Exists(outputPath), "A vanished mux file must not publish the video-only file.");
            Assert.False(File.Exists(temporaryPath), "The video temporary file was not deleted.");
        }
        finally
        {
            encoder.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [UnixFact]
    public async Task FinalizeAsync_WhenSharedDeadlineExpiresDuringProbe_ShouldReportTimeout()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-probe-deadline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var outputPath = Path.Combine(root, "capture.mp4");
        var temporaryPath = outputPath + ".partial.mp4";
        var muxTemporaryPath = outputPath + ".mux.partial.mp4";
        var ffmpegPath = WriteExecutableScript(root, "ffmpeg.sh", """
            #!/bin/sh
            for a in "$@"; do last=$a; done
            cat > /dev/null
            printf x > "$last"
            """);
        var ffprobePath = WriteExecutableScript(root, "ffprobe.sh", """
            #!/bin/sh
            sleep 30
            """);

        var encoder = FfmpegVideoFrameEncoder.Start(ffmpegPath, ffprobePath, outputPath);
        try
        {
            // The shared deadline also covers encoder exit and mux startup.
            var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
                encoder.FinalizeAsync(
                    TimeSpan.FromSeconds(5),
                    CancellationToken.None,
                    new MinimalAudioTrack(),
                    frameCount: 60));

            Assert.Contains("probe", exception.Message, StringComparison.Ordinal);
            Assert.False(File.Exists(outputPath), "A probe timeout must not publish an output.");
            Assert.False(File.Exists(temporaryPath), "The video temporary file was not deleted.");
            Assert.False(File.Exists(muxTemporaryPath), "The mux temporary file was not deleted.");
        }
        finally
        {
            encoder.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [UnixFact]
    public async Task FinalizeAsync_WhenHelperHoldsStderrPipeOpen_ShouldHitTheDeadlineAndDeleteTemporaryFile()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-stderr-hold-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        File.WriteAllBytes(temporaryPath, new byte[] { 1, 2, 3 });
        // The launcher exits at once, but its background helper inherits the
        // stderr pipe and holds it open, so the drain cannot reach EOF until
        // the helper ends. The finalization deadline must still win.
        var scriptPath = WriteExecutableScript(root, "stderr-holder.sh", """
            #!/bin/sh
            sleep 10 >&2 &
            exit 0
            """);

        var startInfo = new ProcessStartInfo
        {
            FileName = scriptPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Could not start the stderr-holder test child.");

        var encoder = FfmpegVideoFrameEncoder.AttachForTesting(
            process,
            temporaryPath,
            outputPath,
            frameWriteTimeout: TimeSpan.FromSeconds(1));
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
                encoder.FinalizeAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None));
            stopwatch.Stop();

            Assert.Contains("did not finish", exception.Message, StringComparison.Ordinal);
            Assert.True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(5),
                $"The stderr-drain deadline took {stopwatch.Elapsed}.");
            Assert.False(File.Exists(temporaryPath), "The temporary output was not deleted.");
            Assert.False(File.Exists(outputPath), "A timed-out drain must not publish an output.");
        }
        finally
        {
            TryKill(process);
            process.WaitForExit(5_000);
            encoder.Dispose();
            process.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    private static string WriteExecutableScript(string root, string name, string content)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();

        var scriptPath = Path.Combine(root, name);
        File.WriteAllText(scriptPath, content + "\n");
        File.SetUnixFileMode(
            scriptPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return scriptPath;
    }

    private sealed class MinimalAudioTrack : IOfflineAudioTrack
    {
        public long SamplesPerFrame => 800;

        public void BeginCapture(long startFrameIndex)
        {
        }

        public void EndCapture(long frameCount)
        {
        }

        public void AbandonCapture()
        {
        }

        public void WritePcm(Stream destination, long frameCount, CancellationToken cancellationToken) =>
            destination.Write(new byte[] { 1, 2, 3, 4 }, 0, 4);
    }

    /// <summary>
    /// A child that behaves like the encoder for the video invocation (cat, exits
    /// on stdin close) and like a hung mux for the pipe:0 invocation (sleeps
    /// without reading stdin).
    /// </summary>
    private static bool IsProcessRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string WriteMuxBehaviourScript(string root, string muxPidPath)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();

        var scriptPath = Path.Combine(root, "mux-child.sh");
        File.WriteAllText(scriptPath,
            "#!/bin/sh\n"
            + "for argument in \"$@\"; do\n"
            + "  if [ \"$argument\" = \"pipe:0\" ]; then\n"
            + "    echo $$ > '" + muxPidPath + "'\n"
            + "    for a in \"$@\"; do last=$a; done\n"
            + "    : > \"$last\"\n"
            + "    sleep 60\n"
            + "    exit 0\n"
            + "  fi\n"
            + "done\n"
            + "cat > /dev/null\n");
        File.SetUnixFileMode(
            scriptPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return scriptPath;
    }

    private sealed class BlockingAudioTrack : IOfflineAudioTrack
    {
        public long SamplesPerFrame => 800;

        public void BeginCapture(long startFrameIndex)
        {
        }

        public void EndCapture(long frameCount)
        {
        }

        public void AbandonCapture()
        {
        }

        public void WritePcm(Stream destination, long frameCount, CancellationToken cancellationToken)
        {
            // Far larger than any platform pipe buffer: the child never drains it.
            var chunk = new byte[1024 * 1024];
            for (var i = 0; i < 64; i++)
            {
                destination.Write(chunk, 0, chunk.Length);
            }
        }
    }

    /// <summary>
    /// A killed child can still hold its temporary MP4 open on Windows; abort must
    /// reap the process before deleting rather than silently leaking the partial.
    /// </summary>
    [WindowsFact]
    public void Abort_WhenTheChildHoldsTheTemporaryFile_ShouldReapItBeforeDeleting()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-abort-file-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        var holderMarker = Path.Combine(root, "held.marker");
        File.WriteAllBytes(temporaryPath, new byte[] { 1, 2, 3 });

        var process = StartExclusiveFileHolder(temporaryPath, holderMarker);
        var encoder = FfmpegVideoFrameEncoder.AttachForTesting(process, temporaryPath, outputPath);
        try
        {
            // PowerShell cold start on a loaded Windows runner can exceed
            // 10 s (observed in CI: the wait consumed its full timeout
            // while the sibling cmd.exe-based child test passed in 2 s).
            // Allow 60 s, but stop waiting immediately if the child exits
            // so a holder crash fails fast with its exit code instead of
            // looking like a slow start.
            var signaled = SpinWait.SpinUntil(
                () => File.Exists(holderMarker) || process.HasExited,
                TimeSpan.FromSeconds(60));
            Assert.True(
                signaled && File.Exists(holderMarker),
                process.HasExited
                    ? $"The holder child exited with code {process.ExitCode} before opening the temporary file exclusively."
                    : "The holder child never opened the temporary file exclusively within 60 seconds.");

            encoder.Abort();

            Assert.True(
                process.WaitForExit(5_000),
                "Abort returned before the file-holding child was reaped.");
            Assert.False(
                File.Exists(temporaryPath),
                "The temporary file was still held by the child when Abort returned.");
            Assert.False(File.Exists(outputPath), "A failed capture must not publish an output.");
        }
        finally
        {
            TryKill(process);
            process.WaitForExit(5_000);
            encoder.Dispose();
            process.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Abort must not latch out cleanup: a delete blocked by an open handle is
    /// retried by the next abort (Dispose) once the handle is released.
    /// </summary>
    [WindowsFact]
    public void Abort_WhenTheTemporaryFileIsStillHeld_ShouldRetryTheDeleteOnTheNextAbort()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-abort-retry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        File.WriteAllBytes(temporaryPath, new byte[] { 1, 2, 3 });

        var process = StartNonReadingChild();
        var encoder = FfmpegVideoFrameEncoder.AttachForTesting(process, temporaryPath, outputPath);
        var encoderDisposed = false;
        try
        {
            using (new FileStream(
                       temporaryPath,
                       FileMode.Open,
                       FileAccess.ReadWrite,
                       FileShare.None))
            {
                encoder.Abort();
                Assert.True(
                    File.Exists(temporaryPath),
                    "The temporary file cannot be deleted while its handle is held.");
            }

            // The first abort could not delete it; Dispose (a second abort) must
            // retry instead of returning early on the latched _aborted flag.
            encoder.Dispose();
            encoderDisposed = true;

            Assert.False(
                File.Exists(temporaryPath),
                "The second abort did not retry the temporary-file cleanup.");
        }
        finally
        {
            TryKill(process);
            if (!encoderDisposed)
            {
                // The encoder was never disposed: it still owns the child, so
                // reap and release it here. Otherwise Dispose already waited
                // (bounded), retried the delete, and disposed the process.
                process.WaitForExit(5_000);
                process.Dispose();
            }
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Runs only where a POSIX shell can drive the non-reading mux child.</summary>
    public sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (OperatingSystem.IsWindows())
            {
                Skip = "Uses a POSIX shell script for the deterministic non-reading mux child.";
            }
        }
    }

    /// <summary>Runs only where an exclusive file handle blocks deletion (Windows).</summary>
    public sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Windows locks an open file against deletion; POSIX unlink ignores it.";
            }
        }
    }

    /// <summary>
    /// Windows child that opens the temporary file with FileShare.None (an
    /// exclusive handle) and signals once the lock is held.
    /// </summary>
    private static Process StartExclusiveFileHolder(string filePath, string markerPath)
    {
        var escapedFile = filePath.Replace("'", "''", StringComparison.Ordinal);
        var escapedMarker = markerPath.Replace("'", "''", StringComparison.Ordinal);
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(
            $"$stream=[System.IO.File]::Open('{escapedFile}','Open','ReadWrite','None'); "
            + $"Set-Content -LiteralPath '{escapedMarker}' -Value 'held'; "
            + "Start-Sleep -Seconds 60");

        var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Could not start the exclusive file holder child.");
        }

        return process;
    }

    private static Process StartNonReadingChild()
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        if (OperatingSystem.IsWindows())
        {
            startInfo.FileName = "cmd.exe";
            startInfo.ArgumentList.Add("/c");
            // ping never reads stdin; the pipe fills and blocks the writer.
            startInfo.ArgumentList.Add("ping -n 60 127.0.0.1 > nul");
        }
        else
        {
            startInfo.FileName = "/bin/sh";
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("sleep 60");
        }

        var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Could not start the non-reading test child process.");
        }

        return process;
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
