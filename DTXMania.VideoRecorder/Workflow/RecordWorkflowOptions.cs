namespace DTXMania.VideoRecorder.Workflow;

internal sealed record RecordWorkflowOptions
{
    public TimeSpan SetupTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan StageTimeout { get; init; } = TimeSpan.FromMinutes(2);

    public TimeSpan PerformanceTimeout { get; init; } = TimeSpan.FromMinutes(20);

    public TimeSpan ExternalIoTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Bounded budget for the offline frame-based Result hold
    /// (<see cref="ResultHoldFrames"/> captured frames). Live OBS holds use a fixed wall-clock delay instead.
    /// </summary>
    public TimeSpan CaptureHoldTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Offline only. When set, the prepared song select stays still (no
    /// preview) for this many captured frames before the preview starts. Null starts the preview as soon as the capture starts.
    /// </summary>
    public long? SongSelectLeadFrames { get; init; }

    /// <summary>
    /// Offline render only. The preview plays one pass of the chart's preview
    /// sound up to 0.5 s before its end (at least ten seconds) instead of the
    /// fixed ten-second OBS preview.
    /// </summary>
    public bool PlayWholePreview { get; init; }

    /// <summary>
    /// Render: after preparing the chart, wait until song select's preview image
    /// has loaded, so the opening frames never show its placeholder.
    /// </summary>
    public bool WaitForPreparedPreviewImage { get; init; }

    /// <summary>
    /// Offline Result hold in captured frames. Counted from the first frame
    /// Result drew when the game reports it, else from the hold's baseline.
    /// </summary>
    public long ResultHoldFrames { get; init; } = 300;

    public Func<TimeSpan, CancellationToken, Task> DelayAsync { get; init; } =
        static (delay, token) => Task.Delay(delay, token);

    internal void Validate()
    {
        if (SetupTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(SetupTimeout));
        if (StageTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(StageTimeout));
        if (PerformanceTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(PerformanceTimeout));
        if (ExternalIoTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ExternalIoTimeout));
        if (CaptureHoldTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(CaptureHoldTimeout));
        if (PollInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(PollInterval));
        if (SongSelectLeadFrames is <= 0)
            throw new ArgumentOutOfRangeException(nameof(SongSelectLeadFrames));
        if (ResultHoldFrames <= 0)
            throw new ArgumentOutOfRangeException(nameof(ResultHoldFrames));
        ArgumentNullException.ThrowIfNull(DelayAsync);
    }
}
