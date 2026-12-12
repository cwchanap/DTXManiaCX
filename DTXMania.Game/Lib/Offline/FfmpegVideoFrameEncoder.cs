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
    private int _standardInputClosed;
    private volatile bool _aborted;
    private Process? _muxProcess;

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
        ObserveFailure(_standardError);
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
        var startInfo = CreateStartInfo(ffmpegPath);
        AddArguments(startInfo, temporaryPath);

        var process = OfflineMediaProcess.Start(startInfo, "the FFmpeg encoder");
        return new FfmpegVideoFrameEncoder(
            process,
            temporaryPath,
            ffprobePath,
            outputPath,
            DefaultFrameWriteTimeout);
    }

    private static ProcessStartInfo CreateStartInfo(string ffmpegPath, params string[] arguments) =>
        new(ffmpegPath, arguments)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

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

        if (_aborted)
        {
            throw new InvalidOperationException("The FFmpeg encoder was aborted.");
        }

        renderTarget.GetData(_frameBuffer);

        WriteWithTimeout(_standardInput, _frameBuffer, _frameWriteTimeout, Abort, out _);
    }

    /// <summary>
    /// Bound the pipe write by aborting a stalled encoder. Expose the task so
    /// tests can verify that abort also unblocks the underlying write.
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

        string standardError;
        try
        {
            await _process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            try
            {
                // A helper can hold the pipe open after FFmpeg exits.
                standardError = await _standardError.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                standardError = $"<stderr drain failed: {ex.Message}>";
            }
        }
        catch (OperationCanceledException)
        {
            var cancelled = cancellationToken.IsCancellationRequested;
            Abort();
            if (cancelled)
            {
                throw;
            }

            throw new TimeoutException(
                $"The FFmpeg encoder did not finish within {timeout.TotalSeconds:0.#} seconds.");
        }

        if (_aborted)
        {
            throw new OperationCanceledException(
                "The FFmpeg encoder was aborted before finalization completed.");
        }

        try
        {
            ValidateOutput(_process, _temporaryPath, "encoder", standardError);
            var artifact = _temporaryPath;
            if (audioTrack != null && frameCount > 0)
            {
                await MuxAudioAsync(audioTrack, frameCount, deadline.Token, cancellationToken).ConfigureAwait(false);
                // Never fall back to video-only output if the verified mux disappears.
                artifact = _muxTemporaryPath;
            }

            Publish(artifact, timeout, deadline.Token, cancellationToken);
        }
        finally
        {
            DeleteTemporaryFiles();
        }
    }

    private void Publish(
        string artifact,
        TimeSpan timeout,
        CancellationToken deadline,
        CancellationToken cancellationToken)
    {
        // Publish atomically with respect to abort and temporary file cleanup.
        lock (_abortSync)
        {
            if (_aborted)
            {
                throw new OperationCanceledException("The FFmpeg encoder was aborted before publication.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"The FFmpeg encoder did not finish within {timeout.TotalSeconds:0.#} seconds.");
            }

            try
            {
                File.Move(artifact, _outputPath, overwrite: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException(
                    $"Unable to publish the captured video to '{_outputPath}': {ex.Message}", ex);
            }
        }
    }

    private static void ValidateOutput(Process process, string path, string stage, string standardError)
    {
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The FFmpeg {stage} exited with code {process.ExitCode}: {OfflineMediaProcess.ErrorTail(standardError)}");
        }

        if (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            throw new InvalidOperationException(
                $"The FFmpeg {stage} produced no output file; the capture is invalid.");
        }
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
        CancellationToken deadline,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(
            _process.StartInfo.FileName,
            "-hide_banner", "-loglevel", "error", "-y",
            "-f", "s16le",
            "-ar", GameConstants.OfflineCapture.SampleRate.ToString(),
            "-ac", GameConstants.OfflineCapture.Channels.ToString(),
            "-i", "pipe:0",
            "-i", _temporaryPath,
            "-c:v", "copy",
            "-c:a", "aac",
            "-movflags", "+faststart",
            "-f", "mp4",
            _muxTemporaryPath);

        using var mux = new Process { StartInfo = startInfo };
        StartMux(mux);
        try
        {
            await WriteAudioAsync(mux, audioTrack, frameCount, deadline, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(_ffprobePath))
            {
                return;
            }

            // Counting frames decodes the whole video. Scale the probe budget
            // with the recording length, bounded by the shared deadline.
            try
            {
                await OfflineMediaProbe.VerifyAsync(
                    _ffprobePath,
                    _muxTemporaryPath,
                    frameCount,
                    OfflineMediaProbe.ComputeVerifyTimeout(frameCount),
                    deadline).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    "The offline capture probe did not finish within the finalization deadline.");
            }
        }
        finally
        {
            // Unregister before disposal so Abort never sees a disposed process.
            lock (_abortSync)
            {
                if (ReferenceEquals(_muxProcess, mux))
                {
                    _muxProcess = null;
                }
            }
        }
    }

    private void StartMux(Process mux)
    {
        try
        {
            // Abort either prevents launch or sees the registered process.
            lock (_abortSync)
            {
                if (_aborted)
                {
                    throw new OperationCanceledException(
                        "The FFmpeg encoder was aborted before the audio mux started.");
                }

                if (mux.Start())
                {
                    _muxProcess = mux;
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"Unable to start the FFmpeg mux process: {ex.Message}", ex);
        }

        throw new InvalidOperationException("Unable to start the FFmpeg mux process.");
    }

    private async Task WriteAudioAsync(
        Process mux,
        IOfflineAudioTrack audioTrack,
        long frameCount,
        CancellationToken deadline,
        CancellationToken cancellationToken)
    {
        // Capture both handles before scheduling. The writer can outlive the process.
        var input = mux.StandardInput;
        var stream = input.BaseStream;
        var standardError = mux.StandardError.ReadToEndAsync(deadline);
        var audioWrite = Task.Run(WritePcm, deadline);

        // A synchronous writer blocked on a full pipe cannot observe cancellation.
        // Bound the combined wait so we can kill the mux and unblock the writer.
        var muxWork = Task.WhenAll(audioWrite, mux.WaitForExitAsync(deadline));
        try
        {
            await muxWork.WaitAsync(deadline).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var timedOut = ex is OperationCanceledException && !cancellationToken.IsCancellationRequested;
            OfflineMediaProcess.TryKill(mux);
            ObserveFailure(audioWrite);
            ObserveFailure(muxWork);
            ObserveFailure(standardError);
            if (timedOut)
            {
                throw new TimeoutException("The offline audio mux did not finish within the deadline.");
            }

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

        ValidateOutput(mux, _muxTemporaryPath, "audio mux", stderr);

        void WritePcm()
        {
            try
            {
                audioTrack.WritePcm(stream, frameCount, deadline);
            }
            finally
            {
                try
                {
                    input.Close();
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException)
                {
                    // The mux may already have closed the pipe.
                }
            }
        }
    }

    public void Abort()
    {
        // Advertise cancellation before waiting on mux startup or publication.
        _aborted = true;
        lock (_abortSync)
        {
            CloseStandardInput();
            OfflineMediaProcess.TryKill(_process);
            OfflineMediaProcess.TryKill(_muxProcess);

            // Both waits return immediately for exited children. Retry any files
            // still held open on Windows, including on a later Dispose.
            WaitForExitBounded(_process);
            WaitForExitBounded(_muxProcess);
            DeleteTemporaryFiles();
        }
    }

    public void Dispose()
    {
        Abort();
        _process.Dispose();
    }

    private static void WaitForExitBounded(Process? process)
    {
        try
        {
            process?.WaitForExit(AbortExitWaitTimeout);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The process may already have been disposed.
        }
    }

    private void CloseStandardInput()
    {
        if (Interlocked.Exchange(ref _standardInputClosed, 1) != 0)
        {
            return;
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
}
