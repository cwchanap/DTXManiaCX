using System;
using System.Collections.Generic;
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
    private readonly Queue<string> _pendingFailures = new();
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
    private long _writtenFrames;
    private long _capturedFrames;
    private bool _frameWrittenPendingCommit;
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
    /// Mode-aware fatal load failure (HPA-1019). Thread-safe: decode workers and
    /// the game thread both report, but the sticky failure is only <em>queued</em>
    /// here. It is consumed on the game thread by
    /// <see cref="ConsumeGameThreadFailures"/> (every render update, and before
    /// stop), so a worker can never publish a state snapshot that races a
    /// game-thread frame commit or sealing. A failure reported while no capture
    /// exists is dropped: pre-capture preview or skin audio is outside the captured
    /// run and must not consume the single capture attempt. Only the first failure
    /// is retained as the root cause; later ones are logged.
    /// </summary>
    public void ReportFatalFailure(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            error = "A required offline render audio source failed.";
        }

        EnterSealingLock();
        try
        {
            QueueFailureLocked(error);
        }
        finally
        {
            Monitor.Exit(_sync);
        }
    }

    /// <summary>
    /// Acquires the sealing lock for a reporter. Production blocks exactly like
    /// <c>lock (_sync)</c>. The internal test seam instead performs a real
    /// non-blocking acquisition first and signals only when that attempt loses to
    /// the sealing thread, so the deterministic seal-race test observes genuine
    /// lock contention rather than a merely delayed worker.
    /// </summary>
    private void EnterSealingLock()
    {
        if (_sealingLockContentionReporter == null)
        {
            Monitor.Enter(_sync);
            return;
        }

        if (Monitor.TryEnter(_sync))
        {
            return;
        }

        _sealingLockContentionReporter();
        Monitor.Enter(_sync);
    }

    private void QueueFailureLocked(string error)
    {
        if (_snapshot.State == OfflineCaptureState.Capturing)
        {
            if (_pendingFailures.Count == 0)
            {
                _pendingFailures.Enqueue(error);
            }

            _logger.LogError("Offline render failure queued for the game thread: {Error}", error);
            return;
        }

        _logger.LogWarning(
            "Offline capture failure ignored in state {State}: {Error}",
            _snapshot.State,
            error);
    }

    /// <summary>
    /// Consumes queued failures on the game thread. A queued failure fails an
    /// active capture with its original cause and is only logged once the capture
    /// sealed or already failed.
    /// </summary>
    public void ConsumeGameThreadFailures()
    {
        string? failure;
        int discarded;
        lock (_sync)
        {
            (failure, discarded) = ConsumeQueuedFailuresLocked();
        }

        LogDiscardedFailures(discarded);

        if (failure != null)
        {
            // Still Capturing: fail with the original cause on the game thread.
            Fail(failure);
        }
    }

    /// <summary>
    /// Dequeues and applies the queued failure. The caller must already hold the
    /// sealing lock: <see cref="StopCapture"/> consumes inside its critical
    /// section so a worker cannot enqueue between consume and seal.
    /// </summary>
    /// <param name="consumeCompletedGate">
    /// Test-only seam invoked after all consumption and state work — including the
    /// empty-queue path — while the caller still holds the sealing lock. Ordinary
    /// consumption passes null. Passing the hook as an argument of the consumption
    /// call keeps the gate coupled to consumption: moving this call outside the
    /// lock necessarily moves the gate too.
    /// </param>
    private (string? Failure, int Discarded) ConsumeQueuedFailuresLocked(
        Action? consumeCompletedGate = null)
    {
        var result = ConsumeQueuedFailuresCoreLocked();
        consumeCompletedGate?.Invoke();
        return result;
    }

    private (string? Failure, int Discarded) ConsumeQueuedFailuresCoreLocked()
    {
        if (_pendingFailures.Count == 0)
        {
            return (null, 0);
        }

        var failure = _pendingFailures.Dequeue();
        var discarded = _pendingFailures.Count;
        _pendingFailures.Clear();

        if (_snapshot.State != OfflineCaptureState.Capturing)
        {
            _logger.LogWarning(
                "Offline capture failure ignored in state {State}: {Error}",
                _snapshot.State,
                failure);
            failure = null;
        }

        return (failure, discarded);
    }

    private void LogDiscardedFailures(int discarded)
    {
        if (discarded > 0)
        {
            _logger.LogWarning(
                "Offline render reported {Count} additional failure(s); the first one is the root cause.",
                discarded);
        }
    }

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
        // Test seam: a worker can report a failure between the per-update drain and
        // this call's critical section. The gate runs in exactly that window, so the
        // deterministic race test reports one there.
        _startupRaceGate?.Invoke();

        OfflineCaptureStartResult result;
        IVideoFrameEncoder? failedEncoder = null;
        IOfflineAudioTrack? abandonedAudio = null;
        string? failureToCleanUp = null;
        lock (_sync)
        {
            // Consume under the same lock as the lifecycle transition. Only failures
            // from an active capture are queued; pre-capture reports are dropped at
            // ReportFatalFailure and can never consume this start.
            var (queuedFailure, discarded) = ConsumeQueuedFailuresLocked();
            LogDiscardedFailures(discarded);
            if (queuedFailure != null)
            {
                // Same deferred cleanup as StopCapture: transition here, abort
                // the encoder after the lock is released.
                (failedEncoder, abandonedAudio) = TransitionToFailedLocked(queuedFailure);
                failureToCleanUp = queuedFailure;
            }

            if (_disposed)
            {
                result = new OfflineCaptureStartResult(
                    false,
                    "The offline capture session is disposed.",
                    null,
                    _snapshot);
            }
            else
            {
                var rejection = _snapshot.State switch
                {
                    OfflineCaptureState.Capturing => "A capture is already in progress.",
                    OfflineCaptureState.Finalizing => "The capture is finalizing; a second capture is not allowed.",
                    OfflineCaptureState.Done => "This process already completed its single capture.",
                    OfflineCaptureState.Failed => _failure is null
                        ? "This process already used its single capture attempt."
                        : $"This process already used its single capture attempt: {_failure}",
                    _ => null
                };
                if (rejection != null)
                {
                    result = new OfflineCaptureStartResult(false, rejection, null, _snapshot);
                }
                else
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
                        result = new OfflineCaptureStartResult(false, _failure, null, _snapshot);
                    }
                    else
                    {
                        _encoder = encoder;
                        _outputPath = outputPath;
                        _startFrameIndex = _clock.CompletedFrameCount;
                        _audioTrack?.BeginCapture(_startFrameIndex);
                        _writtenFrames = 0;
                        _capturedFrames = 0;
                        _frameWrittenPendingCommit = false;
                        _failure = null;
                        SetStateLocked(OfflineCaptureState.Capturing);
                        _logger.LogInformation(
                            "Offline capture started at frame {StartFrame}: {OutputPath}",
                            _startFrameIndex,
                            outputPath);
                        result = new OfflineCaptureStartResult(true, null, outputPath, _snapshot);
                    }
                }
            }
        }

        if (failureToCleanUp != null)
        {
            CleanupFailedCapture(failedEncoder, abandonedAudio, failureToCleanUp);
        }

        return result;
    }

    public OfflineCaptureSealResult StopCapture()
    {
        OfflineCaptureSealResult result;
        IVideoFrameEncoder? failedEncoder = null;
        IOfflineAudioTrack? abandonedAudio = null;
        string? failureToCleanUp = null;
        lock (_sync)
        {
            // Consume and seal under one lock: a worker's ReportFatalFailure
            // cannot land between them, so a failure either rejects the stop or
            // (after sealing made the state non-Capturing) is logged as ignored.
            // The test-only gate is an argument of the consumption call, so it
            // runs after consumption and moves with it.
            var (queuedFailure, discarded) = ConsumeQueuedFailuresLocked(_sealingRaceGate);
            LogDiscardedFailures(discarded);
            if (queuedFailure != null)
            {
                // Transition under the lock, clean up after releasing it: the
                // encoder abort can block for seconds and must not stall
                // off-thread failure reporters queued on _sync.
                (failedEncoder, abandonedAudio) = TransitionToFailedLocked(queuedFailure);
                failureToCleanUp = queuedFailure;
                result = new OfflineCaptureSealResult(
                    false,
                    DescribeStopRejection(),
                    null,
                    _snapshot);
            }
            else if (_snapshot.State != OfflineCaptureState.Capturing || _encoder == null)
            {
                result = new OfflineCaptureSealResult(
                    false,
                    DescribeStopRejection(),
                    null,
                    _snapshot);
            }
            else if (_frameWrittenPendingCommit)
            {
                // The last frame reached the encoder but its Draw never completed:
                // the pair is broken, so it cannot be sealed as a complete frame.
                failureToCleanUp =
                    "The last captured frame never completed its Draw; the capture cannot be sealed.";
                (failedEncoder, abandonedAudio) = TransitionToFailedLocked(failureToCleanUp);
                result = new OfflineCaptureSealResult(
                    false,
                    _failure ?? "The last captured frame never completed its Draw.",
                    null,
                    _snapshot);
            }
            else if (_capturedFrames == 0)
            {
                // Paired start+stop drained before a frame was rendered: reject the
                // zero-frame stop and leave the capture active (no sealed event log).
                result = new OfflineCaptureSealResult(
                    false,
                    "Capture stop was rejected before the first frame was completed; the capture remains active.",
                    null,
                    _snapshot);
            }
            else
            {
                _audioTrack?.EndCapture(_capturedFrames);
                var seal = new SealedCapture(
                    this,
                    _encoder,
                    _audioTrack,
                    _capturedFrames,
                    _outputPath ?? throw new InvalidOperationException("Capture output path is missing."));
                // Finalization now owns the sealed log; the session must not abandon it
                // (e.g. from Dispose during finalization) or double-retain it.
                _audioTrack = null;
                SetStateLocked(OfflineCaptureState.Finalizing);
                try
                {
                    _logger.LogInformation(
                        "Offline capture sealed after {FrameCount} frames: {OutputPath}",
                        _capturedFrames,
                        _outputPath);
                }
                catch (Exception)
                {
                    // Logging is diagnostic only; ownership has already moved to the seal.
                }
                result = new OfflineCaptureSealResult(true, null, seal, _snapshot);
            }
        }

        if (failureToCleanUp != null)
        {
            CleanupFailedCapture(failedEncoder, abandonedAudio, failureToCleanUp);
        }

        return result;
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
        if (relativeFrame != _writtenFrames)
        {
            Fail(
                $"The capture frame sequence broke: expected captured frame {_writtenFrames} "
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

        _writtenFrames++;
        _frameWrittenPendingCommit = true;
    }

    /// <summary>
    /// Publishes the captured frame count after the complete Draw succeeded. A
    /// failed Draw never reaches this commit, so telemetry cannot report a frame
    /// whose Update/Draw pair did not complete.
    /// </summary>
    public void CommitCapturedFrame()
    {
        if (_snapshot.State != OfflineCaptureState.Capturing || !_frameWrittenPendingCommit)
        {
            return;
        }

        _frameWrittenPendingCommit = false;
        _capturedFrames = _writtenFrames;
        PublishSnapshot(OfflineCaptureState.Capturing);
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

        IVideoFrameEncoder? encoder;
        IOfflineAudioTrack? abandonedAudio;
        lock (_sync)
        {
            if (_snapshot.State != OfflineCaptureState.Capturing)
            {
                _logger.LogWarning("Offline capture failure ignored in state {State}: {Error}", _snapshot.State, error);
                return;
            }

            (encoder, abandonedAudio) = TransitionToFailedLocked(error);
        }

        CleanupFailedCapture(encoder, abandonedAudio, error);
    }

    /// <summary>
    /// Transitions an active capture to Failed and extracts the encoder/audio
    /// log for cleanup. The caller must hold the sealing lock; the (blocking)
    /// cleanup itself runs in <see cref="CleanupFailedCapture"/> after the lock
    /// is released, so a nested failure transition never holds _sync through
    /// the encoder abort wait.
    /// </summary>
    private (IVideoFrameEncoder? Encoder, IOfflineAudioTrack? AbandonedAudio)
        TransitionToFailedLocked(string error)
    {
        _failure = error;
        var encoder = _encoder;
        _encoder = null;
        // The failed capture never renders audio: stop the log and release it
        // (and its retained PCM) instead of letting every later decision append.
        var abandonedAudio = _audioTrack;
        _audioTrack = null;
        SetStateLocked(OfflineCaptureState.Failed);
        return (encoder, abandonedAudio);
    }

    private void CleanupFailedCapture(
        IVideoFrameEncoder? encoder,
        IOfflineAudioTrack? abandonedAudio,
        string error)
    {
        abandonedAudio?.AbandonCapture();
        _logger.LogError("Offline capture failed: {Error}", error);
        try
        {
            encoder?.Abort();
            encoder?.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Offline capture encoder cleanup failed after a capture failure");
        }
    }

    private string DescribeStopRejection()
    {
        return _snapshot.State switch
        {
            OfflineCaptureState.Ready => "No capture has been started; startCapture must run before stopCapture.",
            OfflineCaptureState.Finalizing => "The capture is already finalizing; a duplicate stopCapture is rejected.",
            OfflineCaptureState.Done => "The capture has already completed; there is nothing left to stop.",
            OfflineCaptureState.Failed => FailureMessage("The capture has already failed."),
            _ => "The capture cannot be stopped in its current state."
        };
    }

    private string FailureMessage(string fallback) => _failure ?? fallback;

    private string CreateUniqueOutputPath() =>
        Path.Combine(
            _outputDirectory,
            $"capture-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}.mp4");

    private void CompleteFinalization(
        bool success,
        string? outputPath,
        long frameCount,
        string? error)
    {
        lock (_sync)
        {
            _encoder = null;
            _failure = success ? null : error;
            SetStateLocked(success ? OfflineCaptureState.Done : OfflineCaptureState.Failed);
        }

        if (success)
        {
            _logger.LogInformation(
                "Offline capture completed: {FrameCount} frames -> {OutputPath}",
                frameCount,
                outputPath);
        }
        else
        {
            _logger.LogError(
                "Offline capture finalization failed after {FrameCount} frames: {Error}",
                frameCount,
                error);
        }
    }

    private void SetStateLocked(OfflineCaptureState state) =>
        PublishSnapshot(state);

    private void PublishSnapshot(OfflineCaptureState state) =>
        Volatile.Write(ref _snapshot, new OfflineCaptureSnapshot(state, _capturedFrames));

    public void Dispose()
    {
        IVideoFrameEncoder? encoder;
        IOfflineAudioTrack? abandonedAudio;
        bool sealedCaptureOwnsEncoder;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            encoder = _encoder;
            _encoder = null;
            // While Finalizing, the SealedCapture owns the encoder and disposes
            // it when finalization ends; disposing it here would race that
            // finalization. In every other state no seal owns the encoder, so
            // disposal must release its process handle here.
            sealedCaptureOwnsEncoder = _snapshot.State == OfflineCaptureState.Finalizing;
            // A capture that never sealed has no finalization to render its log.
            abandonedAudio = _audioTrack;
            _audioTrack = null;
        }

        abandonedAudio?.AbandonCapture();
        try
        {
            encoder?.Abort();
            if (!sealedCaptureOwnsEncoder)
            {
                encoder?.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Offline capture encoder abort failed during disposal");
        }
    }

    private sealed class SealedCapture : IOfflineCaptureSeal
    {
        private readonly OfflineCaptureSession _session;
        private readonly IVideoFrameEncoder _encoder;
        private readonly IOfflineAudioTrack? _audioTrack;
        private readonly long _frameCount;
        private readonly string _outputPath;
        private int _finalizeStarted;

        public SealedCapture(
            OfflineCaptureSession session,
            IVideoFrameEncoder encoder,
            IOfflineAudioTrack? audioTrack,
            long frameCount,
            string outputPath)
        {
            _session = session;
            _encoder = encoder;
            _audioTrack = audioTrack;
            _frameCount = frameCount;
            _outputPath = outputPath;
        }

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
                    _frameCount);
            }

            try
            {
                await _encoder
                    .FinalizeAsync(timeout, cancellationToken, _audioTrack, _frameCount)
                    .ConfigureAwait(false);
                _session.CompleteFinalization(
                    success: true,
                    _outputPath,
                    _frameCount,
                    error: null);
                return new OfflineCaptureFinalizeResult(
                    true,
                    null,
                    _outputPath,
                    _frameCount);
            }
            catch (Exception ex)
            {
                var message = DescribeFinalizeFailure(ex);
                _session.CompleteFinalization(
                    success: false,
                    outputPath: null,
                    _frameCount,
                    message);
                return new OfflineCaptureFinalizeResult(
                    false,
                    message,
                    null,
                    _frameCount);
            }
            finally
            {
                _encoder.Dispose();
                // The mixer has copied its snapshot by now (or finalization
                // failed before it could); release the sealed event log so its
                // decoded PCM is not retained for the rest of the process.
                _audioTrack?.AbandonCapture();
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
