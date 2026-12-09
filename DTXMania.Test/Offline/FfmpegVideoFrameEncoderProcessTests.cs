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
