using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// Offline capture adapter: owns the Ready/Capturing start, frame-based hold
/// and bounded stop. Stop finalizes only on a successful journey; on failure
/// the game disposal aborts the capture with no publication.
/// </summary>
internal sealed class OfflineCaptureSession : ICaptureSession
{
    private static readonly TimeSpan HoldPollInterval = TimeSpan.FromMilliseconds(15);

    /// <summary>
    /// Bounded stop deadline on success (300 s engine finalization + margin).
    /// </summary>
    internal static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(330);

    private readonly IGameRecordingControl _game;
    private readonly RecordWorkflowOptions _options;
    private bool _started;

    public OfflineCaptureSession(
        IGameRecordingControl game,
        RecordWorkflowOptions options)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public string BackendName => "offline";

    public async Task StartAsync(CancellationToken token)
    {
        var before = await RunExternalAsync(
                innerToken => _game.GetGameStateAsync(innerToken),
                token)
            .ConfigureAwait(false);
        if (!string.Equals(before.CaptureState, "Ready", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Offline capture was not Ready before start (captureState='{before.CaptureState ?? "<none>"}').");
        }

        var start = await RunExternalAsync(
                innerToken => _game.StartCaptureAsync(innerToken),
                token)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(start.OutputPath))
        {
            throw new InvalidOperationException(
                "Offline capture start did not return a game-owned output path.");
        }
        if (!string.Equals(start.State, "Capturing", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Offline capture did not reach Capturing on start (state='{start.State ?? "<none>"}').");
        }

        _started = true;
    }

    public async Task<CaptureHoldEvidence?> HoldResultAsync(CancellationToken token)
    {
        var baseline = await RunExternalAsync(
                innerToken => _game.GetGameStateAsync(innerToken),
                token)
            .ConfigureAwait(false);
        ThrowIfFailed(baseline);
        // Count the hold from the first frame Result drew when the game
        // reports it, so the Result screen lasts exactly ResultHoldFrames
        // however late the recorder observed it; otherwise from the baseline.
        var holdStart = string.Equals(baseline.StageType, "Result", StringComparison.Ordinal)
            && baseline.StageFirstCapturedFrameCount is { } resultFirstFrame
            ? resultFirstFrame
            : baseline.CapturedFrameCount;
        var target = holdStart + _options.ResultHoldFrames;

        var observed = await Eventually.UntilAsync(
                probeToken => _game.GetGameStateAsync(probeToken),
                state =>
                {
                    ThrowIfFailed(state);
                    return string.Equals(state.StageType, "Result", StringComparison.Ordinal)
                        && state.StageCompleted
                        && state.ClearFlag
                        && string.Equals(
                            state.CompletionReason,
                            "SongComplete",
                            StringComparison.Ordinal)
                        && string.Equals(state.CaptureState, "Capturing", StringComparison.Ordinal)
                        && state.CapturedFrameCount >= target;
                },
                _options.CaptureHoldTimeout,
                // Poll about once a frame so the hold stops close to its
                // target instead of running on for a whole poll interval.
                _options.PollInterval < HoldPollInterval ? _options.PollInterval : HoldPollInterval,
                "additional captured frames after the completed Result",
                token)
            .ConfigureAwait(false);

        return new CaptureHoldEvidence(baseline.CapturedFrameCount, target, observed.CapturedFrameCount, holdStart);
    }

    public async Task<CaptureStopEvidence?> StopAsync(bool journeySucceeded)
    {
        if (!_started)
            return null;

        _started = false;
        if (!journeySucceeded)
        {
            // No finalize on a failed journey: disposing the owned game
            // process aborts the capture; nothing is published.
            return null;
        }

        // Cancellation-independent cleanup: the caller's token may already be
        // canceled on late failure paths, but a successful journey must still
        // drain the encoder within its bounded deadline.
        using var timeout = new CancellationTokenSource(StopTimeout);
        var stop = await _game.StopCaptureAsync(timeout.Token).ConfigureAwait(false);
        if (!string.Equals(stop.State, "Done", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Offline capture did not reach Done on stop (state='{stop.State ?? "<none>"}').");
        }
        if (stop.FrameCount <= 0)
        {
            throw new InvalidOperationException(
                "Offline capture sealed a non-positive frame count.");
        }
        if (string.IsNullOrWhiteSpace(stop.OutputPath))
        {
            throw new InvalidOperationException(
                "Offline capture stop did not return a finalized output path.");
        }

        return new CaptureStopEvidence(stop.OutputPath, stop.FrameCount);
    }

    public void ThrowIfFailed(GameStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.Equals(snapshot.CaptureState, "Failed", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Offline capture entered the Failed state; aborting the render journey.");
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<T> RunExternalAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ExternalIoTimeout);
        return await operation(timeout.Token).ConfigureAwait(false);
    }
}
