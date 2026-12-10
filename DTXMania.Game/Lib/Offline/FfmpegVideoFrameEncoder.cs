using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// H.264/yuv420p raw-RGBA encoder process for offline capture (HPA-1019).
/// </summary>
/// <remarks>
/// Reads the already-rendered 1280x720 virtual target into one reused buffer and
/// writes it synchronously into the validated FFmpeg stdin: backpressure is
/// intentional and no raw frames are queued or dropped. stderr is drained
/// concurrently so a chatty encoder cannot block; the temporary MP4 is only
/// published (moved to the session's unique output path) after a clean exit and
/// a non-empty file.
/// </remarks>
internal sealed class FfmpegVideoFrameEncoder : IVideoFrameEncoder
{
    private const int OutputWidth = GameConstants.Display.VirtualWidth;
    private const int OutputHeight = GameConstants.Display.VirtualHeight;
    private static readonly TimeSpan DefaultFrameWriteTimeout = TimeSpan.FromSeconds(10);
    // A killed child may need a moment to terminate; only then does the OS release
    // its handle on the temporary MP4 (Windows refuses the delete before that).
    private static readonly TimeSpan AbortExitWaitTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DeleteRetryWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DeleteRetryInterval = TimeSpan.FromMilliseconds(50);

    private readonly object _sync = new();
    private readonly object _abortSync = new();
    private readonly Process _process;
    private readonly Stream _standardInput;
    private readonly Task<string> _standardError;
    private readonly byte[] _frameBuffer = new byte[OutputWidth * OutputHeight * 4];
    private readonly string? _ffprobePath;
    private readonly string _temporaryPath;
    private readonly string _muxTemporaryPath;
    private readonly string _outputPath;
    private readonly TimeSpan _frameWriteTimeout;
    private bool _standardInputClosed;
    private bool _aborted;
    private Process? _muxProcess;
    private bool _abortCleanupDone;

    private FfmpegVideoFrameEncoder(
        Process process,
        string temporaryPath,
        string? ffprobePath,
        string outputPath,
        TimeSpan frameWriteTimeout)
    {
        _process = process;
        _standardInput = process.StandardInput.BaseStream;
        _standardError = process.StandardError.ReadToEndAsync();
        // Observe a failed stderr drain after Abort kills the process; finalization
        // still awaits the same task to report a real encoder failure.
        _ = _standardError.ContinueWith(
            static task => task.Exception,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        _temporaryPath = temporaryPath;
        _muxTemporaryPath = outputPath + ".mux.partial.mp4";
        _ffprobePath = ffprobePath;
        _outputPath = outputPath;
        _frameWriteTimeout = frameWriteTimeout;
    }

    /// <summary>
    /// Test seam: attaches the encoder around an already-started real child process
    /// with stdin/stderr redirected, so the bounded write/finalize failure paths can
    /// be exercised with a real non-reading child instead of FFmpeg.
    /// </summary>
    internal static IVideoFrameEncoder AttachForTesting(
        Process process,
        string temporaryPath,
        string outputPath,
        TimeSpan? frameWriteTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentException.ThrowIfNullOrWhiteSpace(temporaryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        return new FfmpegVideoFrameEncoder(
            process,
            temporaryPath,
            ffprobePath: null,
            outputPath,
            frameWriteTimeout ?? DefaultFrameWriteTimeout);
    }

    /// <summary>
    /// Starts the validated FFmpeg with an argument-list invocation writing a raw
    /// RGBA 1280x720 60 fps stream to a temporary MP4 next to the final path.
    /// </summary>
    public static IVideoFrameEncoder Start(string ffmpegPath, string outputPath) =>
        Start(ffmpegPath, ffprobePath: null, outputPath);

    public static IVideoFrameEncoder Start(string ffmpegPath, string? ffprobePath, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var temporaryPath = outputPath + ".partial.mp4";
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        AddArguments(startInfo, temporaryPath);

        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Unable to start the FFmpeg encoder '{ffmpegPath}'.");
            }
        }
        catch (Exception ex)
        {
            process.Dispose();
            throw new InvalidOperationException(
                $"Unable to start the FFmpeg encoder '{ffmpegPath}': {ex.Message}",
                ex);
        }

        return new FfmpegVideoFrameEncoder(
            process,
            temporaryPath,
            ffprobePath,
            outputPath,
            DefaultFrameWriteTimeout);
    }

    internal static void AddArguments(ProcessStartInfo startInfo, string outputPath)
    {
        var arguments = new[]
        {
            "-hide_banner",
            "-loglevel", "error",
            "-f", "rawvideo",
            "-pixel_format", "rgba",
            "-video_size", $"{OutputWidth}x{OutputHeight}",
            "-framerate", GameConstants.OfflineCapture.FramesPerSecond.ToString(),
            "-i", "pipe:0",
            "-an",
            "-c:v", "libx264",
            "-preset", "veryfast",
            "-crf", "18",
            "-pix_fmt", "yuv420p",
            "-r", GameConstants.OfflineCapture.FramesPerSecond.ToString(),
            "-f", "mp4",
            "-y",
            outputPath
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
    }

    public void WriteFrame(RenderTarget2D renderTarget)
    {
        ArgumentNullException.ThrowIfNull(renderTarget);

        if (renderTarget.Width != OutputWidth || renderTarget.Height != OutputHeight)
        {
            throw new InvalidOperationException(
                $"Offline capture requires the {OutputWidth}x{OutputHeight} virtual render "
                + $"target, but the bound target is {renderTarget.Width}x{renderTarget.Height}.");
        }

        lock (_sync)
        {
            if (_aborted)
            {
                throw new InvalidOperationException("The FFmpeg encoder was aborted.");
            }
        }

        renderTarget.GetData(_frameBuffer);

        WriteWithTimeout(_standardInput, _frameBuffer, _frameWriteTimeout, Abort);
    }

    /// <summary>
    /// Writes one raw frame with the intended backpressure, but bounded: if the
    /// child stays alive without draining stdin, the abort callback kills it so the
    /// blocked pipe write unblocks and the game thread regains control to fail the
    /// capture instead of freezing the render loop.
    /// </summary>
    internal static void WriteWithTimeout(
        Stream destination,
        byte[] buffer,
        TimeSpan timeout,
        Action abort) =>
        WriteWithTimeout(destination, buffer, timeout, abort, out _);

    /// <summary>
    /// Same bounded write, exposing the underlying write task so a test can prove
    /// the aborted pipe write really unblocks (not merely that the caller returned
    /// after its own wait). Production uses the overload that discards the task.
    /// </summary>
    internal static void WriteWithTimeout(
        Stream destination,
        byte[] buffer,
        TimeSpan timeout,
        Action abort,
        out Task writeTask)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(abort);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        writeTask = destination.WriteAsync(buffer.AsMemory(), CancellationToken.None).AsTask();
        try
        {
            if (writeTask.Wait(timeout))
            {
                return;
            }
        }
        catch (AggregateException exception)
        {
            throw new InvalidOperationException(
                "The FFmpeg encoder rejected a frame (its process exited or the input pipe closed).",
                exception.GetBaseException());
        }

        // Still blocked: kill the child so the pending write cannot outlive the
        // capture. The session fails the capture from the thrown exception.
        abort();
        try
        {
            writeTask.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // The aborted child faults the pending write; its failure is the
            // timeout reported below.
        }

        ObserveFailure(writeTask);
        throw new InvalidOperationException(
            $"The FFmpeg encoder stopped reading capture frames for more than "
            + $"{timeout.TotalSeconds:0.#} seconds.");
    }

    private static void ObserveFailure(Task task) =>
        _ = task.ContinueWith(
            static failed => _ = failed.Exception,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);

    public async Task FinalizeAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IOfflineAudioTrack? audioTrack = null,
        long frameCount = 0)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        CloseStandardInput();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            await _process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Abort();
            throw new TimeoutException(
                $"The FFmpeg encoder did not finish within {timeout.TotalSeconds:0.#} seconds.");
        }
        catch (OperationCanceledException)
        {
            Abort();
            throw;
        }

        string standardError;
        try
        {
            // The process can exit while a helper still holds its stderr pipe
            // open, so the drain gets the same deadline as the process wait:
            // without it this await can outlive the caller's timeout.
            standardError = await _standardError.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Abort();
            throw new TimeoutException(
                $"The FFmpeg encoder did not finish within {timeout.TotalSeconds:0.#} seconds.");
        }
        catch (OperationCanceledException)
        {
            Abort();
            throw;
        }
        catch (Exception ex)
        {
            // A failed stderr drain (aborted stream) must not leak the temporary file.
            standardError = $"<stderr drain failed: {ex.Message}>";
        }

        bool aborted;
        lock (_sync)
        {
            aborted = _aborted;
        }

        if (aborted)
        {
            throw new OperationCanceledException(
                "The FFmpeg encoder was aborted before finalization completed.");
        }

        if (_process.ExitCode != 0)
        {
            DeleteTemporaryFiles();
            throw new InvalidOperationException(
                $"The FFmpeg encoder exited with code {_process.ExitCode}: {Tail(standardError)}");
        }

        if (!File.Exists(_temporaryPath) || new FileInfo(_temporaryPath).Length == 0)
        {
            DeleteTemporaryFiles();
            throw new InvalidOperationException(
                "The FFmpeg encoder produced no output file; the capture is invalid.");
        }

        // Publish the artifact the finalization branch selected, never one
        // chosen by later file existence: if the verified mux file vanished,
        // the move must fail instead of silently publishing video-only output.
        var publishedTemporaryPath = _temporaryPath;
        if (audioTrack != null && frameCount > 0)
        {
            await MuxAudioAsync(audioTrack, frameCount, deadline, cancellationToken).ConfigureAwait(false);
            publishedTemporaryPath = _muxTemporaryPath;
        }

        try
        {
            // Serialize with Abort: either publication wins under this lock
            // (Abort then only deletes temp files, the artifact is retained)
            // or abort/the deadline wins and nothing is published.
            lock (_abortSync)
            {
                bool abortedAtPublication;
                lock (_sync)
                {
                    abortedAtPublication = _aborted;
                }

                if (abortedAtPublication)
                {
                    throw new OperationCanceledException(
                        "The FFmpeg encoder was aborted before publication.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (deadline.Token.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"The FFmpeg encoder did not finish within {timeout.TotalSeconds:0.#} seconds.");
                }

                File.Move(publishedTemporaryPath, _outputPath, overwrite: false);
            }
        }
        catch (OperationCanceledException)
        {
            DeleteTemporaryFiles();
            throw;
        }
        catch (TimeoutException)
        {
            DeleteTemporaryFiles();
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeleteTemporaryFiles();
            throw new InvalidOperationException(
                $"Unable to publish the captured video to '{_outputPath}': {ex.Message}",
                ex);
        }

        DeleteTemporaryFiles();
    }

    /// <summary>
    /// Copies the encoded video and encodes the exact capture-length AAC audio in
    /// one mux process. The audio is mixed and streamed straight into the mux
    /// stdin as s16le in small writes (no temporary WAV, no second full-size
    /// buffer); the muxed file is only published after a clean exit and a probe.
    /// </summary>
    private async Task MuxAudioAsync(
        IOfflineAudioTrack audioTrack,
        long frameCount,
        CancellationTokenSource deadline,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _process.StartInfo.FileName,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-hide_banner",
            "-loglevel", "error",
            "-y",
            "-f", "s16le",
            "-ar", GameConstants.OfflineCapture.SampleRate.ToString(),
            "-ac", GameConstants.OfflineCapture.Channels.ToString(),
            "-i", "pipe:0",
            "-i", _temporaryPath,
            "-c:v", "copy",
            "-c:a", "aac",
            "-movflags", "+faststart",
            "-f", "mp4",
            _muxTemporaryPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var mux = new Process { StartInfo = startInfo };
        bool muxStarted;
        try
        {
            // Serialize with Abort: check the abort flag, start, and register
            // the mux under the same lock Abort cleanup takes, so an abort
            // either prevents the launch or can kill the registered mux.
            lock (_abortSync)
            {
                bool aborted;
                lock (_sync)
                {
                    aborted = _aborted;
                }

                if (aborted)
                {
                    throw new OperationCanceledException(
                        "The FFmpeg encoder was aborted before the audio mux started.");
                }

                muxStarted = mux.Start();
                if (muxStarted)
                {
                    _muxProcess = mux;
                }
            }
        }
        catch (OperationCanceledException)
        {
            DeleteTemporaryFiles();
            throw;
        }
        catch (Exception ex)
        {
            DeleteTemporaryFiles();
            throw new InvalidOperationException(
                $"Unable to start the FFmpeg mux process: {ex.Message}", ex);
        }

        if (!muxStarted)
        {
            DeleteTemporaryFiles();
            throw new InvalidOperationException("Unable to start the FFmpeg mux process.");
        }

        // Capture the input stream/writer before the background write: on a
        // deadline exit the mux is disposed here without waiting for the
        // writer, so the writer's finally must not go through the disposed
        // Process again.
        var muxInput = mux.StandardInput;
        var muxStream = muxInput.BaseStream;
        var standardError = mux.StandardError.ReadToEndAsync(deadline.Token);
        var audioWrite = Task.Run(
            () =>
            {
                try
                {
                    audioTrack.WritePcm(muxStream, frameCount, deadline.Token);
                }
                finally
                {
                    try
                    {
                        muxInput.Close();
                    }
                    catch (Exception ex) when (
                        ex is IOException or ObjectDisposedException
                            or InvalidOperationException)
                    {
                    }
                }
            },
            deadline.Token);

        try
        {
            // The synchronous audio writer does not observe cancellation while it is
            // blocked on a full pipe, so the combined work is raced against the
            // deadline directly: cancellation of WaitForExitAsync alone would never
            // complete Task.WhenAll and the kill below would be unreachable.
            var muxWork = Task.WhenAll(audioWrite, mux.WaitForExitAsync(deadline.Token));
            try
            {
                await muxWork.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                KillAfterDeadline(mux, audioWrite, muxWork, standardError);
                DeleteTemporaryFiles();
                throw new TimeoutException("The offline audio mux did not finish within the deadline.");
            }
            catch (OperationCanceledException)
            {
                KillAfterDeadline(mux, audioWrite, muxWork, standardError);
                DeleteTemporaryFiles();
                throw;
            }
            catch
            {
                KillAfterDeadline(mux, audioWrite, muxWork, standardError);
                DeleteTemporaryFiles();
                throw;
            }

            string stderr;
            try
            {
                stderr = await standardError.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                stderr = $"<stderr drain failed: {ex.Message}>";
            }

            if (mux.ExitCode != 0)
            {
                DeleteTemporaryFiles();
                throw new InvalidOperationException(
                    $"The FFmpeg audio mux exited with code {mux.ExitCode}: {Tail(stderr)}");
            }

            if (!File.Exists(_muxTemporaryPath) || new FileInfo(_muxTemporaryPath).Length == 0)
            {
                DeleteTemporaryFiles();
                throw new InvalidOperationException(
                    "The FFmpeg audio mux produced no output file; the capture is invalid.");
            }

            if (!string.IsNullOrWhiteSpace(_ffprobePath))
            {
                try
                {
                    // The probe decodes the whole video for -count_frames: scale its
                    // budget with the recording length and keep it bounded by the
                    // caller's finalization deadline (shared token).
                    await OfflineMediaProbe.VerifyAsync(
                        _ffprobePath!,
                        _muxTemporaryPath,
                        frameCount,
                        OfflineMediaProbe.ComputeVerifyTimeout(frameCount),
                        deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // VerifyAsync receives the shared finalization token, so it
                    // cannot distinguish its expiry from caller cancellation.
                    DeleteTemporaryFiles();
                    throw new TimeoutException(
                        "The offline capture probe did not finish within the finalization deadline.");
                }
                catch
                {
                    DeleteTemporaryFiles();
                    throw;
                }
            }
        }
        finally
        {
            // Unregister before `using var mux` disposes the process, so a
            // later Abort never touches a disposed Process through _muxProcess.
            lock (_abortSync)
            {
                if (ReferenceEquals(_muxProcess, mux))
                {
                    _muxProcess = null;
                }
            }
        }
    }

    /// <summary>
    /// Kills the stuck mux so a blocked pipe writer cannot outlive finalization,
    /// then observes the now-abandoned work so its failure is not unobserved.
    /// </summary>
    private static void KillAfterDeadline(
        Process mux,
        Task audioWrite,
        Task muxWork,
        Task standardError)
    {
        TryKill(mux);
        ObserveFailure(audioWrite);
        ObserveFailure(muxWork);
        ObserveFailure(standardError);
    }

    public void Abort()
    {
        lock (_sync)
        {
            _aborted = true;
        }

        // Cleanup is idempotent and retried: a killed child can still hold its
        // temporary file open, so deletion waits (bounded) for the process to exit
        // instead of failing silently and leaving the partial file behind. Once
        // a full cleanup has actually completed (processes exited, temp files
        // gone), a repeat Abort (e.g. Dispose after a deadline Abort) only
        // re-attempts termination and does not repeat the wait/delete retry
        // budget, so the caller's stop deadline covers cleanup once. While a
        // temp file remains (its handle was held through the first abort), the
        // next abort still retries the delete.
        lock (_abortSync)
        {
            CloseStandardInput();
            TryKill(_process);
            if (_muxProcess != null)
            {
                TryKill(_muxProcess);
            }

            if (_abortCleanupDone
                && !File.Exists(_temporaryPath)
                && !File.Exists(_muxTemporaryPath)
                && HasExited(_process)
                && (_muxProcess == null || HasExited(_muxProcess)))
            {
                return;
            }

            WaitForExitBounded(_process);
            if (_muxProcess != null)
            {
                WaitForExitBounded(_muxProcess);
            }

            DeleteTemporaryFiles();
            _abortCleanupDone =
                !File.Exists(_temporaryPath) && !File.Exists(_muxTemporaryPath);
        }
    }

    public void Dispose()
    {
        Abort();
        _process.Dispose();
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or ObjectDisposedException)
        {
            // A disposed process has exited by definition here.
            return true;
        }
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
        catch (Exception ex) when (
            ex is InvalidOperationException or System.ComponentModel.Win32Exception
                or NotSupportedException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Waits, bounded, for the terminated child to fully exit so its file handles
    /// are released before the temporary outputs are deleted.
    /// </summary>
    private static void WaitForExitBounded(Process process)
    {
        try
        {
            process.WaitForExit(AbortExitWaitTimeout);
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or System.ComponentModel.Win32Exception
                or ObjectDisposedException)
        {
        }
    }

    private void CloseStandardInput()
    {
        lock (_sync)
        {
            if (_standardInputClosed)
            {
                return;
            }

            _standardInputClosed = true;
        }

        try
        {
            _standardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The encoder may already have closed its end of the pipe.
        }
    }

    private void DeleteTemporaryFiles()
    {
        DeleteFile(_temporaryPath);
        DeleteFile(_muxTemporaryPath);
    }

    /// <summary>
    /// Deletes one temporary file, waiting (bounded) while another process still
    /// holds it open; Windows kills the child first, so this normally succeeds on
    /// the first or second attempt instead of silently leaking the partial file.
    /// </summary>
    private static void DeleteFile(string path)
    {
        var deadline = Environment.TickCount64 + (long)DeleteRetryWindow.TotalMilliseconds;
        while (true)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                File.Delete(path);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Environment.TickCount64 >= deadline)
                {
                    return;
                }

                Thread.Sleep(DeleteRetryInterval);
            }
        }
    }

    private static string Tail(string value)
    {
        const int maximumLength = 2_000;
        var trimmed = value.Trim();
        return trimmed.Length <= maximumLength
            ? trimmed
            : trimmed[^maximumLength..];
    }
}
