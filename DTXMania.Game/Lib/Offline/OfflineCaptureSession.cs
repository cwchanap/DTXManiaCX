using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Game-owned one-shot offline capture session (HPA-1019).
/// </summary>
/// <remarks>
/// Lifecycle: Ready → Capturing → Finalizing → Done/Failed. Exactly one capture is
/// allowed per process, including failures; a second start, duplicate stop or
/// stop-before-start returns a clear error and no reset/retry exists. Start and
/// stop run on the game thread and use the fixed frame clock to keep the
/// capture-relative frame index aligned with media time; finalization runs off
/// the game thread against a sealed immutable frame count.
/// </remarks>
public sealed class OfflineCaptureSession : IOfflineCaptureControl, IDisposable
{
    private readonly object _sync = new();
    private readonly FixedFrameClock _clock;
    private readonly string _outputDirectory;
    private readonly Func<string, IVideoFrameEncoder> _encoderFactory;
    private readonly ILogger _logger;
    private readonly Action? _sealingRaceGate;
    private readonly Action? _sealingLockContentionReporter;
    private readonly Action? _startupRaceGate;
    private OfflineCaptureSnapshot _snapshot = new(OfflineCaptureState.Ready, 0);
    private IVideoFrameEncoder? _encoder;
    private IOfflineAudioTrack? _audioTrack;
    private string? _outputPath;
    private long _startFrameIndex;
    private bool _frameWrittenPendingCommit;
    private string? _pendingFailure;
    private string? _failure;
    private bool _disposed;

    public OfflineCaptureSession(
        FixedFrameClock clock,
        string outputDirectory,
        OfflineEncoderSelection encoder,
        ILogger<OfflineCaptureSession>? logger = null)
        : this(
            clock,
            outputDirectory,
            CreateEncoderFactory(encoder),
            logger)
    {
    }

    private static Func<string, IVideoFrameEncoder> CreateEncoderFactory(
        OfflineEncoderSelection encoder)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        return outputPath => FfmpegVideoFrameEncoder.Start(
            encoder.FfmpegPath,
            encoder.FfprobePath,
            outputPath);
    }

    internal OfflineCaptureSession(
        FixedFrameClock clock,
        string outputDirectory,
        Func<string, IVideoFrameEncoder> encoderFactory,
        ILogger? logger = null,
        Action? sealingRaceGate = null,
        Action? sealingLockContentionReporter = null,
        Action? startupRaceGate = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        _outputDirectory = Path.GetFullPath(outputDirectory);
        _encoderFactory = encoderFactory ?? throw new ArgumentNullException(nameof(encoderFactory));
        _logger = logger ?? NullLogger<OfflineCaptureSession>.Instance;
        _sealingRaceGate = sealingRaceGate;
        _sealingLockContentionReporter = sealingLockContentionReporter;
        _startupRaceGate = startupRaceGate;
    }

    public OfflineCaptureSnapshot GetSnapshot() => Volatile.Read(ref _snapshot);

    /// <summary>
    /// Attaches the game-owned simulated-voice track. Called once during render
    /// startup, before the single capture can start; the track then records only
    /// the capture-relative decisions and renders the mux PCM after sealing.
    /// </summary>
    internal void AttachAudioTrack(IOfflineAudioTrack audioTrack)
    {
        ArgumentNullException.ThrowIfNull(audioTrack);
        lock (_sync)
        {
            if (_snapshot.State != OfflineCaptureState.Ready)
            {
                throw new InvalidOperationException(
                    "The offline audio track must be attached before the capture starts.");
            }

            _audioTrack = audioTrack;
        }
    }

    /// <summary>
    /// Workers report failures for the game thread to apply before sealing.
    /// Keep the first cause and ignore reports outside capture.
    /// </summary>
    public void ReportFatalFailure(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            error = "A required offline render audio source failed.";
        }

        // The test hook only fires after a real failed lock acquisition.
        if (_sealingLockContentionReporter != null && IsSealingLockHeldByAnotherThreadForTest())
        {
            _sealingLockContentionReporter();
        }

        lock (_sync)
        {
            if (_snapshot.State != OfflineCaptureState.Capturing)
            {
                LogIgnoredFailure(error);
                return;
            }

            _pendingFailure ??= error;
            _logger.LogError("Offline render failure queued for the game thread: {Error}", error);
        }
    }

    public void ConsumeGameThreadFailures()
    {
        string? failure;
        lock (_sync)
        {
            failure = TakePendingFailureLocked();
        }

        if (failure != null)
        {
            Fail(failure);
        }
    }

    private string? TakePendingFailureLocked(Action? afterConsume = null)
    {
        var failure = _pendingFailure;
        _pendingFailure = null;
        if (failure != null && _snapshot.State != OfflineCaptureState.Capturing)
        {
            LogIgnoredFailure(failure);
            failure = null;
        }

        // Exercise the consume-to-seal race even when no failure was pending.
        afterConsume?.Invoke();
        return failure;
    }

    private void LogIgnoredFailure(string error) =>
        _logger.LogWarning("Offline capture failure ignored in state {State}: {Error}", _snapshot.State, error);

    /// <summary>
    /// Test-only: true when another thread currently owns the sealing lock. Used
    /// by the deterministic consume→seal race test to prove the consume point is
    /// inside the sealing critical section.
    /// </summary>
    internal bool IsSealingLockHeldByAnotherThreadForTest()
    {
        if (!Monitor.TryEnter(_sync))
        {
            return true;
        }

        Monitor.Exit(_sync);
        return false;
    }

    public OfflineCaptureStartResult StartCapture()
    {
        // Allow a test reporter to run between the update drain and this lock.
        _startupRaceGate?.Invoke();

        Action? cleanup = null;
        OfflineCaptureStartResult result;
        lock (_sync)
        {
            if (TakePendingFailureLocked() is { } failure)
            {
                cleanup = TransitionToFailedLocked(failure);
            }

            var rejection = _snapshot.State switch
            {
                _ when _disposed => "The offline capture session is disposed.",
                OfflineCaptureState.Capturing => "A capture is already in progress.",
                OfflineCaptureState.Finalizing => "The capture is finalizing; a second capture is not allowed.",
                OfflineCaptureState.Done => "This process already completed its single capture.",
                OfflineCaptureState.Failed => _failure is null
                    ? "This process already used its single capture attempt."
                    : $"This process already used its single capture attempt: {_failure}",
                _ => null
            };
            result = rejection == null
                ? StartEncoderLocked()
                : new OfflineCaptureStartResult(false, rejection, null, _snapshot);
        }

        cleanup?.Invoke();
        return result;
    }

    private OfflineCaptureStartResult StartEncoderLocked()
    {
        var outputPath = CreateUniqueOutputPath();
        IVideoFrameEncoder? encoder = null;
        try
        {
            Directory.CreateDirectory(_outputDirectory);
            encoder = _encoderFactory(outputPath);
        }
        catch (Exception ex)
        {
            SetStateLocked(OfflineCaptureState.Failed);
            _failure = $"The video encoder could not be started: {ex.Message}";
            _logger.LogError(ex, "Offline capture encoder start failed: {Error}", _failure);
        }

        if (encoder == null)
        {
            return new OfflineCaptureStartResult(false, _failure, null, _snapshot);
        }

        _encoder = encoder;
        _outputPath = outputPath;
        _startFrameIndex = _clock.CompletedFrameCount;
        _audioTrack?.BeginCapture(_startFrameIndex);
        SetStateLocked(OfflineCaptureState.Capturing);
        _logger.LogInformation(
            "Offline capture started at frame {StartFrame}: {OutputPath}",
            _startFrameIndex,
            outputPath);
        return new OfflineCaptureStartResult(true, null, outputPath, _snapshot);
    }

    public OfflineCaptureSealResult StopCapture()
    {
        Action? cleanup = null;
        OfflineCaptureSealResult result;
        lock (_sync)
        {
            // A worker failure must either reject this stop or arrive after sealing.
            if (TakePendingFailureLocked(_sealingRaceGate) is { } failure)
            {
                cleanup = TransitionToFailedLocked(failure);
            }
            else if (_snapshot.State == OfflineCaptureState.Capturing && _encoder != null)
            {
                if (!_frameWrittenPendingCommit)
                {
                    return SealLocked(_encoder);
                }

                cleanup = TransitionToFailedLocked(
                    "The last captured frame never completed its Draw; the capture cannot be sealed.");
            }

            result = new OfflineCaptureSealResult(false, DescribeStopRejection(), null, _snapshot);
        }

        cleanup?.Invoke();
        return result;
    }

    private OfflineCaptureSealResult SealLocked(IVideoFrameEncoder encoder)
    {
        var frameCount = _snapshot.CapturedFrameCount;
        if (frameCount == 0)
        {
            return new OfflineCaptureSealResult(
                false,
                "Capture stop was rejected before the first frame was completed; the capture remains active.",
                null,
                _snapshot);
        }

        _audioTrack?.EndCapture(frameCount);
        var seal = new SealedCapture(
            this,
            encoder,
            _audioTrack,
            frameCount,
            _outputPath ?? throw new InvalidOperationException("Capture output path is missing."));
        // Only the seal may release the audio log, even during session disposal.
        _audioTrack = null;
        SetStateLocked(OfflineCaptureState.Finalizing);
        try
        {
            _logger.LogInformation(
                "Offline capture sealed after {FrameCount} frames: {OutputPath}",
                frameCount,
                _outputPath);
        }
        catch (Exception)
        {
            // Logging is diagnostic only. Ownership has already moved to the seal.
        }

        return new OfflineCaptureSealResult(true, null, seal, _snapshot);
    }

    /// <summary>
    /// Writes the bound virtual render target for the current logical frame. Called
    /// once per completed Update/Draw pair on the game thread while the target is
    /// still bound; a skipped or duplicated frame fails the capture. The published
    /// captured count still advances only in <see cref="CommitCapturedFrame"/> after
    /// the whole Draw (including base.Draw) succeeded.
    /// </summary>
    public void CaptureFrame(RenderTarget2D renderTarget)
    {
        if (_snapshot.State != OfflineCaptureState.Capturing || _encoder == null)
        {
            return;
        }

        if (_frameWrittenPendingCommit)
        {
            Fail(
                "The previous captured frame reached the encoder but its Draw never completed.");
            return;
        }

        var relativeFrame = _clock.CompletedFrameCount - _startFrameIndex;
        var expectedFrame = _snapshot.CapturedFrameCount;
        if (relativeFrame != expectedFrame)
        {
            Fail(
                $"The capture frame sequence broke: expected captured frame {expectedFrame} "
                + $"but the render loop produced frame {relativeFrame}.");
            return;
        }

        try
        {
            _encoder.WriteFrame(renderTarget);
        }
        catch (Exception ex)
        {
            Fail($"The video encoder rejected captured frame {relativeFrame}: {ex.Message}");
            return;
        }

        _frameWrittenPendingCommit = true;
    }

    /// <summary>
    /// Publishes the captured frame count after the complete Draw succeeded. A
    /// failed Draw never reaches this commit, so telemetry cannot report a frame
    /// whose Update/Draw pair did not complete.
    /// </summary>
    public void CommitCapturedFrame()
    {
        var snapshot = _snapshot;
        if (snapshot.State != OfflineCaptureState.Capturing || !_frameWrittenPendingCommit)
        {
            return;
        }

        _frameWrittenPendingCommit = false;
        Volatile.Write(ref _snapshot, snapshot with { CapturedFrameCount = snapshot.CapturedFrameCount + 1 });
    }

    /// <summary>
    /// Fails the active capture with a root-cause message. A failure outside
    /// <see cref="OfflineCaptureState.Capturing"/> only logs: it cannot consume the
    /// single capture attempt of a capture that already sealed.
    /// </summary>
    /// <remarks>
    /// Game thread only. Off-thread reporters (decode workers) must use
    /// <see cref="ReportFatalFailure"/>, whose queued failure is consumed on the
    /// game thread so it cannot race a frame commit or sealing.
    /// </remarks>
    public void Fail(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            error = "The offline capture failed.";
        }

        Action cleanup;
        lock (_sync)
        {
            if (_snapshot.State != OfflineCaptureState.Capturing)
            {
                LogIgnoredFailure(error);
                return;
            }

            cleanup = TransitionToFailedLocked(error);
        }

        cleanup();
    }

    private Action TransitionToFailedLocked(string error)
    {
        _failure = error;
        var cleanup = DetachResourcesLocked(error);
        SetStateLocked(OfflineCaptureState.Failed);
        return cleanup;
    }

    // Take ownership while locked. Abort can block, so run cleanup after unlocking.
    private Action DetachResourcesLocked(string? failure = null)
    {
        var encoder = _encoder;
        var audio = _audioTrack;
        _encoder = null;
        _audioTrack = null;

        // During finalization the seal owns disposal. We may still request abort.
        var finalizing = _snapshot.State == OfflineCaptureState.Finalizing;
        return () =>
        {
            audio?.AbandonCapture();
            if (failure != null)
            {
                _logger.LogError("Offline capture failed: {Error}", failure);
            }

            try
            {
                encoder?.Abort();
                if (!finalizing)
                {
                    encoder?.Dispose();
                }
            }
            catch (Exception ex)
            {
                if (failure == null)
                {
                    _logger.LogWarning(ex, "Offline capture encoder abort failed during disposal");
                }
                else
                {
                    _logger.LogWarning(ex, "Offline capture encoder cleanup failed after a capture failure");
                }
            }
        };
    }

    private string DescribeStopRejection()
    {
        return _snapshot.State switch
        {
            OfflineCaptureState.Ready => "No capture has been started; startCapture must run before stopCapture.",
            OfflineCaptureState.Finalizing => "The capture is already finalizing; a duplicate stopCapture is rejected.",
            OfflineCaptureState.Done => "The capture has already completed; there is nothing left to stop.",
            OfflineCaptureState.Failed => _failure ?? "The capture has already failed.",
            _ => "The capture cannot be stopped in its current state."
        };
    }

    private string CreateUniqueOutputPath() =>
        Path.Combine(
            _outputDirectory,
            $"capture-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}.mp4");

    private OfflineCaptureFinalizeResult CompleteFinalization(OfflineCaptureFinalizeResult result)
    {
        lock (_sync)
        {
            _encoder = null;
            _failure = result.Error;
            SetStateLocked(result.Success ? OfflineCaptureState.Done : OfflineCaptureState.Failed);
        }

        if (result.Success)
        {
            _logger.LogInformation(
                "Offline capture completed: {FrameCount} frames -> {OutputPath}",
                result.FrameCount,
                result.OutputPath);
        }
        else
        {
            _logger.LogError(
                "Offline capture finalization failed after {FrameCount} frames: {Error}",
                result.FrameCount,
                result.Error);
        }

        return result;
    }

    private void SetStateLocked(OfflineCaptureState state) =>
        Volatile.Write(ref _snapshot, _snapshot with { State = state });

    public void Dispose()
    {
        Action cleanup;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            cleanup = DetachResourcesLocked();
        }

        cleanup();
    }

    private sealed class SealedCapture(
        OfflineCaptureSession session,
        IVideoFrameEncoder encoder,
        IOfflineAudioTrack? audioTrack,
        long frameCount,
        string outputPath) : IOfflineCaptureSeal
    {
        private int _finalizeStarted;

        public async Task<OfflineCaptureFinalizeResult> FinalizeAsync(
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _finalizeStarted, 1) != 0)
            {
                return new OfflineCaptureFinalizeResult(
                    false,
                    "The capture is already finalizing.",
                    null,
                    frameCount);
            }

            try
            {
                await encoder
                    .FinalizeAsync(timeout, cancellationToken, audioTrack, frameCount)
                    .ConfigureAwait(false);
                return session.CompleteFinalization(new(true, null, outputPath, frameCount));
            }
            catch (Exception ex)
            {
                return session.CompleteFinalization(new(false, DescribeFinalizeFailure(ex), null, frameCount));
            }
            finally
            {
                encoder.Dispose();
                // The mixer has copied its snapshot by now (or finalization
                // failed before it could); release the sealed event log so its
                // decoded PCM is not retained for the rest of the process.
                audioTrack?.AbandonCapture();
            }
        }

        private static string DescribeFinalizeFailure(Exception exception)
        {
            return exception switch
            {
                TimeoutException => $"Capture finalization timed out: {exception.Message}",
                OperationCanceledException =>
                    "Capture finalization was cancelled (server shutdown or process exit).",
                _ => $"Capture finalization failed: {exception.Message}"
            };
        }
    }
}
