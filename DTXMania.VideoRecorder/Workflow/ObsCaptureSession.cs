using DTXMania.Automation.Telemetry;
using DTXMania.VideoRecorder.Diagnostics;
using DTXMania.VideoRecorder.Obs;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// OBS capture adapter: owns the existing connect/status/start, five-second
/// Result hold and 15-second owned stop (even on failure), including
/// diagnostics and cancellation-independent cleanup.
/// </summary>
internal sealed class ObsCaptureSession : ICaptureSession
{
    private static readonly TimeSpan ResultHold = TimeSpan.FromSeconds(5);

    private readonly IObsRecorder _obs;
    private readonly RecordWorkflowOptions _options;
    private readonly RecorderDiagnostics? _diagnostics;
    private bool _owned;
    private bool _disposed;

    public ObsCaptureSession(
        IObsRecorder obs,
        RecordWorkflowOptions options,
        RecorderDiagnostics? diagnostics = null)
    {
        _obs = obs ?? throw new ArgumentNullException(nameof(obs));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _diagnostics = diagnostics;
    }

    public string BackendName => "obs";

    public async Task StartAsync(CancellationToken token)
    {
        ThrowIfDisposed();
        try
        {
            await RunExternalAsync(
                    innerToken => _obs.ConnectAsync(innerToken),
                    token)
                .ConfigureAwait(false);
            _diagnostics?.RecordObsOutcome("Connect", succeeded: true);
        }
        catch (Exception exception)
        {
            _diagnostics?.RecordObsOutcome("Connect", succeeded: false, exception.Message);
            throw;
        }

        ObsRecordStatus status;
        try
        {
            status = await RunExternalAsync(
                    innerToken => _obs.GetRecordStatusAsync(innerToken),
                    token)
                .ConfigureAwait(false);
            _diagnostics?.RecordObsOutcome(
                "Status",
                succeeded: true,
                status.IsRecording ? "active" : "inactive");
        }
        catch (Exception exception)
        {
            _diagnostics?.RecordObsOutcome("Status", succeeded: false, exception.Message);
            throw;
        }

        if (status.IsRecording)
        {
            _diagnostics?.RecordObsOutcome(
                "Start",
                succeeded: false,
                "already recording");
            throw new InvalidOperationException(
                "OBS is already recording; stop the existing recording before starting dtx-video.");
        }

        try
        {
            await RunExternalAsync(
                    innerToken => _obs.StartRecordAsync(innerToken),
                    token)
                .ConfigureAwait(false);
            _diagnostics?.RecordObsOutcome("Start", succeeded: true);
        }
        catch (Exception exception)
        {
            _diagnostics?.RecordObsOutcome("Start", succeeded: false, exception.Message);
            throw;
        }

        _owned = true;
    }

    public async Task<CaptureHoldEvidence?> HoldResultAsync(CancellationToken token)
    {
        ThrowIfDisposed();
        // This is a deliberate no-input hold. Do not send a key to advance
        // Result; the captured frame must remain visible for five seconds.
        await _options.DelayAsync(ResultHold, token).ConfigureAwait(false);
        return null;
    }

    public async Task<CaptureStopEvidence?> StopAsync(bool journeySucceeded)
    {
        ThrowIfDisposed();
        if (!_owned)
            return null;

        _owned = false;
        try
        {
            using var timeout = new CancellationTokenSource(_options.ExternalIoTimeout);
            var rawOutputPath = await _obs.StopRecordAsync(timeout.Token).ConfigureAwait(false);
            _diagnostics?.RecordObsOutcome("Stop", succeeded: true);
            _diagnostics?.SetRawOutputPath(rawOutputPath);
            return journeySucceeded ? new CaptureStopEvidence(rawOutputPath, SealedFrameCount: null) : null;
        }
        catch (Exception exception)
        {
            _diagnostics?.RecordObsOutcome("Stop", succeeded: false, exception.Message);
            throw;
        }
    }

    public void ThrowIfFailed(GameStateSnapshot snapshot)
    {
        // Live OBS telemetry carries no capture state; normal live Disabled is
        // not a failure. Preview failures are reported by the journey's
        // preview predicate itself.
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return ValueTask.CompletedTask;

        _disposed = true;
        return _obs.DisposeAsync();
    }

    private async Task RunExternalAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ExternalIoTimeout);
        await operation(timeout.Token).ConfigureAwait(false);
    }

    private async Task<T> RunExternalAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ExternalIoTimeout);
        return await operation(timeout.Token).ConfigureAwait(false);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
