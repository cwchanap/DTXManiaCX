using DTXMania.Automation.Telemetry;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// The small capture seam owned by the record workflow. Each adapter owns
/// capture-specific timing, deadlines, ownership and diagnostics; the
/// workflow keeps one journey with no render-mode branches.
/// </summary>
internal interface ICaptureSession : IAsyncDisposable
{
    /// <summary>Backend label recorded in diagnostics ("obs" or "offline").</summary>
    string BackendName { get; }

    /// <summary>Starts the owned capture. Throws when the capture cannot start.</summary>
    Task StartAsync(CancellationToken token);

    /// <summary>
    /// Holds the completed Result so its frame stays visible. Returns the
    /// frame-count evidence, or null when the backend has no frame hold.
    /// </summary>
    Task<CaptureHoldEvidence?> HoldResultAsync(CancellationToken token);

    /// <summary>
    /// Stops the owned capture. On a successful journey this seals and
    /// finalizes; on a failed journey it releases ownership without
    /// publishing. Never retries an ambiguous one-shot command and never
    /// stops another session. Stopping is bounded and independent of the
    /// caller's cancellation so cleanup still releases the capture.
    /// </summary>
    Task<CaptureStopEvidence?> StopAsync(bool journeySucceeded);

    /// <summary>
    /// Throws when the snapshot proves an explicit capture failure. Scoped to
    /// the active adapter so normal live Disabled telemetry is not an error.
    /// Called from the Eventually predicate (outside the probe retry catch)
    /// so the first fatal snapshot stops polling promptly.
    /// </summary>
    void ThrowIfFailed(GameStateSnapshot snapshot);
}

/// <summary>Frame-count evidence for the completed-Result hold.</summary>
/// <param name="StartFrameCount">
/// The frame the hold counts from: the first frame Result drew when the game
/// reports it, otherwise the baseline. Null means the baseline.
/// </param>
internal sealed record CaptureHoldEvidence(
    long BaselineFrameCount,
    long TargetFrameCount,
    long ObservedFrameCount,
    long? StartFrameCount = null)
{
    /// <summary>
    /// Recorded overshoot (observed minus target). Polling/scheduler speed
    /// varies, so this is evidence, never an upper-bound assertion.
    /// </summary>
    public long Overshoot => ObservedFrameCount - TargetFrameCount;
}

/// <summary>Sealed capture evidence returned by a successful stop.</summary>
internal sealed record CaptureStopEvidence(
    string OutputPath,
    long? SealedFrameCount);
