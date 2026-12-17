using System.Runtime.ExceptionServices;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.VideoRecorder.Diagnostics;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// Runs one exact chart through the normal CX journey while owning only the
/// process and the capture started by this run. The capture adapter
/// (OBS or offline) owns capture-specific timing, deadlines and ownership;
/// this workflow keeps one journey with no render-mode branches.
/// </summary>
internal sealed class RecordWorkflow
{
    private static readonly TimeSpan EnterHold = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan PreviewMinimum = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LeadPollInterval = TimeSpan.FromMilliseconds(15);

    /// <summary>How long before the end of the preview sound an offline render moves on.</summary>
    internal static readonly TimeSpan WholePreviewEndTrim = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The preview plays for <see cref="PreviewMinimum"/>. With
    /// <paramref name="wholePreview"/> (offline render) it plays one pass of the
    /// chart's preview sound up to <see cref="WholePreviewEndTrim"/> before its end
    /// (typically about 11.5 s) when the game reports its length, and still at
    /// least <see cref="PreviewMinimum"/>.
    /// </summary>
    internal static double PreviewTargetMs(GameStateSnapshot state, bool wholePreview) =>
        wholePreview
            ? Math.Max(
                PreviewMinimum.TotalMilliseconds,
                state.PreparedPreviewDurationMs - WholePreviewEndTrim.TotalMilliseconds)
            : PreviewMinimum.TotalMilliseconds;

    private readonly IGameRecordingControl _game;
    private readonly ICaptureSession _capture;
    private readonly string _chartPath;
    private readonly GameProcessStartOptions _startOptions;
    private readonly RecordWorkflowOptions _options;
    private readonly RecorderDiagnostics? _diagnostics;

    public RecordWorkflow(
        IGameRecordingControl game,
        ICaptureSession capture,
        string chartPath,
        GameProcessStartOptions startOptions,
        RecordWorkflowOptions? options = null,
        RecorderDiagnostics? diagnostics = null)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        ArgumentException.ThrowIfNullOrWhiteSpace(chartPath);
        _chartPath = chartPath;
        _startOptions = startOptions ?? throw new ArgumentNullException(nameof(startOptions));
        _options = options ?? new RecordWorkflowOptions();
        _options.Validate();
        _diagnostics = diagnostics;
    }

    /// <summary>
    /// Runs the journey and returns the finalized capture output path when the
    /// capture stops on a successful journey. The caller owns verifier
    /// publication and final diagnostics writing after this method has
    /// completed its ownership cleanup.
    /// </summary>
    public async Task<string?> RunAsync(CancellationToken cancellationToken)
    {
        var captureStarted = false;
        var captureStopped = false;
        CaptureStopEvidence? stopEvidence = null;
        Exception? primaryFailure = null;

        try
        {
            _game.Start(_startOptions);
            RecordStep("Started");

            await _game.WaitForStartupAsync(_options.SetupTimeout, cancellationToken)
                .ConfigureAwait(false);
            RecordStep("StartupReady");

            var title = await WaitForStateAsync(
                    state => string.Equals(state.StageType, "Title", StringComparison.Ordinal),
                    _options.SetupTimeout,
                    "Title",
                    cancellationToken)
                .ConfigureAwait(false);
            RecordStep("TitleReady", title);

            await _game.SendKeyAsync("Enter", EnterHold, cancellationToken).ConfigureAwait(false);
            var songSelect = await WaitForStateAsync(
                    state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                        && !string.IsNullOrWhiteSpace(state.SelectedSongTitle),
                    _options.SetupTimeout,
                    "populated Song Select",
                    cancellationToken)
                .ConfigureAwait(false);
            RecordStep("SongSelectReady", songSelect);
            var selectedBeforePrepare = songSelect.SelectedSongTitle!;

            // Preparation is intentionally one-shot. Retrying a permanent
            // chart/library failure for the full setup timeout obscures the
            // actionable error returned by CX.
            using (var prepareTimeout = CreateTimeoutSource(
                        _options.SetupTimeout,
                        cancellationToken))
            {
                await _game.PrepareVideoChartAsync(_chartPath, prepareTimeout.Token)
                    .ConfigureAwait(false);
            }
            RecordStep("ChartPrepared");
            if (_options.WaitForPreparedPreviewImage)
            {
                // Preparing can change the selection, which reloads the preview
                // image after a short rest; capture must not open on its placeholder.
                // A game that does not report the image (null) is not waited on.
                var settled = await WaitForStateAsync(
                        state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                            && state.SelectedPreviewImageReady != false,
                        _options.SetupTimeout,
                        "prepared song select preview image loaded",
                        cancellationToken)
                    .ConfigureAwait(false);
                RecordStep("PreviewImageReady", settled);
            }
            var preparedScreenshot = await EnsureScreenshotAsync(cancellationToken).ConfigureAwait(false);
            _diagnostics?.SetScreenshot(
                RecorderDiagnostics.PreparedSongSelectScreenshotFileName,
                preparedScreenshot);
            RecordStep("ScreenshotBeforeRecording");

            _diagnostics?.SetCaptureBackend(_capture.BackendName);
            await _capture.StartAsync(cancellationToken).ConfigureAwait(false);
            captureStarted = true;
            RecordStep("CaptureStarted");

            if (_options.SongSelectLeadFrames is { } leadFrames)
            {
                // Offline lead: the prepared song select stays still (no
                // preview yet) for the lead frames before the preview starts.
                var lead = await WaitForStateAsync(
                        state =>
                        {
                            _capture.ThrowIfFailed(state);
                            return string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                                && state.CapturedFrameCount >= leadFrames;
                        },
                        _options.StageTimeout,
                        "song select lead frames captured",
                        cancellationToken,
                        // About once a frame, so the lead ends near its target.
                        _options.PollInterval < LeadPollInterval ? _options.PollInterval : LeadPollInterval)
                    .ConfigureAwait(false);
                RecordStep("LeadReady", lead);
            }

            await RunStageOperationAsync(
                    token => _game.StartPreparedPreviewAsync(token),
                    cancellationToken)
                .ConfigureAwait(false);
            // A whole-preview (render) wait polls about once a frame so it stops
            // close to the end of the pass; a live record keeps the normal interval.
            var previewPollInterval = !_options.PlayWholePreview || _options.PollInterval < LeadPollInterval
                ? (TimeSpan?)null
                : LeadPollInterval;
            bool IsPlaying(GameStateSnapshot state)
            {
                _capture.ThrowIfFailed(state);
                ThrowIfPreviewFailed(state);
                return string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                    && string.Equals(state.PreparedPreviewState, "Playing", StringComparison.Ordinal);
            }

            GameStateSnapshot preview;
            if (_options.PlayWholePreview)
            {
                // A whole pass can outlast the stage timeout on a slow render,
                // so the timeout bounds stalls instead: each wait ends as soon
                // as the preview advances, and only a preview that stops
                // advancing for the whole stage timeout fails the render.
                preview = await WaitForStateAsync(
                        IsPlaying,
                        _options.StageTimeout,
                        "prepared preview playing",
                        cancellationToken,
                        previewPollInterval)
                    .ConfigureAwait(false);
                while (preview.PreparedPreviewElapsedMs < PreviewTargetMs(preview, wholePreview: true))
                {
                    // Each wait returns on its first probe when the preview has
                    // advanced, so pause between waits to keep the poll cadence.
                    await _options.DelayAsync(previewPollInterval ?? _options.PollInterval, cancellationToken)
                        .ConfigureAwait(false);
                    var progress = preview.PreparedPreviewElapsedMs;
                    preview = await WaitForStateAsync(
                            state => IsPlaying(state)
                                && (state.PreparedPreviewElapsedMs >= PreviewTargetMs(state, wholePreview: true)
                                    || state.PreparedPreviewElapsedMs > progress),
                            _options.StageTimeout,
                            "prepared preview played through",
                            cancellationToken,
                            // A render stops the preview close to the end of its
                            // pass rather than up to a whole poll interval later.
                            previewPollInterval)
                        .ConfigureAwait(false);
                }
            }
            else
            {
                preview = await WaitForStateAsync(
                        state => IsPlaying(state)
                            && state.PreparedPreviewElapsedMs >= PreviewTargetMs(state, wholePreview: false),
                        _options.StageTimeout,
                        "prepared preview played through",
                        cancellationToken,
                        previewPollInterval)
                    .ConfigureAwait(false);
            }

            RecordStep("PreviewReady", preview);
            // The expected selection comes from the prepared-preview snapshot:
            // prepare projects the requested chart's selection, so the title
            // open before prepare (song A selected, chart B requested) must not
            // be trusted after this point. A blank preview title keeps the
            // pre-prepare title only as a degraded fallback (real telemetry
            // always re-titles); blank never authorizes the Result shortcut.
            var preparedTitle = !string.IsNullOrWhiteSpace(preview.SelectedSongTitle)
                ? preview.SelectedSongTitle
                : selectedBeforePrepare;

            await RunStageOperationAsync(
                    token => _game.ActivatePreparedChartAsync(token),
                    cancellationToken)
                .ConfigureAwait(false);
            // A transient poll can miss SongTransition entirely; accept a
            // ready AutoPlay Performance or a terminal valid Result observed
            // after activation instead of fabricating the missed stage.
            var advanced = await WaitForStateAsync(
                    state =>
                    {
                        _capture.ThrowIfFailed(state);
                        ThrowIfWrongChartResult(state, preparedTitle);
                        ThrowIfInvalidPerformance(state);
                        return IsTransition(state)
                            || IsValidPerformance(state)
                            || IsTerminalValidResultForShortcut(state, preparedTitle);
                    },
                    _options.StageTimeout,
                    "SongTransition, ready AutoPlay Performance or completed Result",
                    cancellationToken)
                .ConfigureAwait(false);

            GameStateSnapshot? performance = null;
            GameStateSnapshot? result = null;
            if (IsTerminalValidResultForShortcut(advanced, preparedTitle))
            {
                result = advanced;
            }
            else if (IsValidPerformance(advanced))
            {
                performance = advanced;
                RecordStep("PerformanceReady", performance);
            }
            else
            {
                RecordStep("SongTransition", advanced);
                var performanceOrResult = await WaitForStateAsync(
                        state =>
                        {
                            _capture.ThrowIfFailed(state);
                            ThrowIfWrongChartResult(state, preparedTitle);
                            ThrowIfInvalidPerformance(state);
                            return IsValidPerformance(state)
                                || IsTerminalValidResultForShortcut(state, preparedTitle);
                        },
                        _options.StageTimeout,
                        "ready AutoPlay Performance or completed Result",
                        cancellationToken)
                    .ConfigureAwait(false);
                if (IsTerminalValidResultForShortcut(performanceOrResult, preparedTitle))
                    result = performanceOrResult;
                else
                {
                    performance = performanceOrResult;
                    RecordStep("PerformanceReady", performance);
                }
            }

            result ??= await WaitForStateAsync(
                    state =>
                    {
                        _capture.ThrowIfFailed(state);
                        ThrowIfWrongChartResult(state, preparedTitle);
                        ThrowIfInvalidPerformance(state);
                        return IsTerminalValidResult(state, preparedTitle);
                    },
                    _options.PerformanceTimeout,
                    "completed cleared Result",
                    cancellationToken)
                .ConfigureAwait(false);
            RecordStep("ResultCompleted", result);

            var resultScreenshot = await EnsureScreenshotAsync(cancellationToken).ConfigureAwait(false);
            _diagnostics?.SetScreenshot(
                RecorderDiagnostics.CompletedResultScreenshotFileName,
                resultScreenshot);
            RecordStep("ScreenshotAfterResult");

            // The completed Result frame must stay visible through the hold;
            // the adapter owns hold timing (frame-based offline, wall-clock
            // live). Do not send a key to advance Result.
            var hold = await _capture.HoldResultAsync(cancellationToken).ConfigureAwait(false);
            if (hold is not null)
                _diagnostics?.RecordHoldResult(
                    hold.BaselineFrameCount,
                    hold.TargetFrameCount,
                    hold.ObservedFrameCount,
                    hold.StartFrameCount);
            RecordStep("ResultHold", result);

            // Mark stopped before awaiting: both adapters clear ownership
            // before their stop RPC, so a throw here leaves nothing for the
            // finally's StopAsync(false) retry to do — without this the
            // retry would be a no-op returning null and run.json would
            // mislabel the failure as a CaptureStopAborted step.
            captureStopped = true;
            try
            {
                stopEvidence = await _capture.StopAsync(journeySucceeded: true).ConfigureAwait(false);
            }
            catch
            {
                RecordStep("CaptureStopFailed");
                throw;
            }
            if (stopEvidence is null || string.IsNullOrWhiteSpace(stopEvidence.OutputPath))
            {
                throw new InvalidOperationException(
                    $"{_capture.BackendName} capture did not return a raw output path after stopping.");
            }
            if (stopEvidence.SealedFrameCount.HasValue)
                _diagnostics?.SetSealedFrameCount(stopEvidence.SealedFrameCount.Value);
            _diagnostics?.SetRawOutputPath(stopEvidence.OutputPath);
            RecordStep("CaptureStopped");
        }
        catch (Exception exception)
        {
            primaryFailure = exception;
            _diagnostics?.MarkFailure(exception);
            throw;
        }
        finally
        {
            Exception? cleanupFailure = null;
            if (captureStarted && !captureStopped)
            {
                try
                {
                    // StopAsync(false) releases ownership without publishing:
                    // the offline adapter aborts on game disposal and the OBS
                    // adapter stops its recording, both returning null
                    // evidence. Record the abort accurately instead of a stop
                    // that never sealed anything.
                    var abortEvidence = await _capture.StopAsync(journeySucceeded: false).ConfigureAwait(false);
                    captureStopped = abortEvidence is not null;
                    RecordStep(abortEvidence is null ? "CaptureStopAborted" : "CaptureStopped");
                }
                catch (Exception exception)
                {
                    RecordStep("CaptureStopFailed");
                    cleanupFailure = exception;
                }
            }

            try
            {
                await _game.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                cleanupFailure ??= exception;
            }

            try
            {
                await _capture.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                cleanupFailure ??= exception;
            }

            // Never replace the actionable journey/cancellation failure with a
            // secondary cleanup failure. If the journey itself succeeded, a
            // cleanup failure is still a failed recording run.
            if (primaryFailure is null && cleanupFailure is not null)
                ExceptionDispatchInfo.Capture(cleanupFailure).Throw();
        }

        return stopEvidence?.OutputPath;
    }

    private static bool IsTransition(GameStateSnapshot state) =>
        string.Equals(state.StageType, "SongTransition", StringComparison.Ordinal);

    private static bool IsValidPerformance(GameStateSnapshot state) =>
        string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
        && state.PerformanceReady
        && state.AutoPlayEnabled
        && state.TotalNotes > 0;

    private static bool IsTerminalValidResultForShortcut(GameStateSnapshot state, string preparedTitle) =>
        // The display title is not an exact chart ID, and a blank one proves
        // nothing about chart identity: the direct-to-Result shortcut (no
        // observed Performance) requires a non-blank exact match. The final
        // Result wait below keeps accepting a blank title because the owned
        // prepare/activate sequence plus an observed valid Performance is the
        // primary identity guarantee there.
        !string.IsNullOrWhiteSpace(state.SelectedSongTitle)
        && IsTerminalValidResult(state, preparedTitle);

    /// <summary>
    /// Rejects a ready Performance that violates the journey contract instead
    /// of ignoring it: a ready snapshot with AutoPlay off or zero notes can
    /// never clear into the valid Result this journey waits for, so waiting
    /// through it would accept an unrelated Result from a different run.
    /// Loading (not ready) Performance is still waited through.
    /// </summary>
    private static void ThrowIfInvalidPerformance(GameStateSnapshot state)
    {
        if (string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
            && state.PerformanceReady
            && (!state.AutoPlayEnabled || state.TotalNotes <= 0))
        {
            throw new InvalidOperationException(
                $"Ready Performance violates the recording journey contract " +
                $"(AutoPlayEnabled={state.AutoPlayEnabled}, TotalNotes={state.TotalNotes}); " +
                "aborting instead of waiting for an unrelated Result.");
        }
    }

    private static bool IsTerminalValidResult(GameStateSnapshot state, string preparedTitle) =>
        string.Equals(state.StageType, "Result", StringComparison.Ordinal)
        && state.StageCompleted
        && state.ClearFlag
        && string.Equals(
            state.CompletionReason,
            "SongComplete",
            StringComparison.Ordinal)
        && state.TotalNotes > 0
        && state.TotalJudgements == state.TotalNotes
        && (string.IsNullOrWhiteSpace(state.SelectedSongTitle)
            || string.Equals(state.SelectedSongTitle, preparedTitle, StringComparison.Ordinal));

    /// <summary>
    /// Rejects a completed Result for a different chart without accepting it:
    /// the journey prepared one exact chart, so a cleared terminal Result for
    /// another title proves the wrong run.
    /// </summary>
    private static void ThrowIfWrongChartResult(GameStateSnapshot state, string preparedTitle)
    {
        if (string.Equals(state.StageType, "Result", StringComparison.Ordinal)
            && state.StageCompleted
            && !string.IsNullOrWhiteSpace(state.SelectedSongTitle)
            && !string.Equals(state.SelectedSongTitle, preparedTitle, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Completed Result is for '{state.SelectedSongTitle}', not the prepared chart '{preparedTitle}'.");
        }
    }

    /// <summary>
    /// Fails the prepared-preview wait promptly on an explicit preview
    /// failure. Scoped to this phase so ordinary interactive states never
    /// trip it; never throws from the probe itself.
    /// </summary>
    private static void ThrowIfPreviewFailed(GameStateSnapshot state)
    {
        if (string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
            && string.Equals(state.PreparedPreviewState, "Failed", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Prepared preview entered the Failed state; aborting the recording journey.");
        }
    }

    private void RecordStep(string name, GameStateSnapshot? snapshot = null)
        => _diagnostics?.RecordStep(name, snapshot);

    private async Task<GameStateSnapshot> WaitForStateAsync(
        Func<GameStateSnapshot, bool> predicate,
        TimeSpan timeout,
        string description,
        CancellationToken cancellationToken,
        TimeSpan? pollInterval = null)
    {
        return await Eventually.UntilAsync(
                token => _game.GetGameStateAsync(token),
                predicate,
                timeout,
                pollInterval ?? _options.PollInterval,
                description,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<string> EnsureScreenshotAsync(CancellationToken cancellationToken)
    {
        var screenshot = await RunExternalAsync(
                token => _game.TakeScreenshotBase64Async(token),
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(screenshot))
        {
            throw new InvalidOperationException(
                "CX returned an empty screenshot at a recording barrier.");
        }

        return screenshot;
    }

    private async Task RunStageOperationAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeoutSource(
            _options.StageTimeout,
            cancellationToken);
        await operation(timeout.Token).ConfigureAwait(false);
    }

    private async Task RunExternalAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeoutSource(
            _options.ExternalIoTimeout,
            cancellationToken);
        await operation(timeout.Token).ConfigureAwait(false);
    }

    private async Task<T> RunExternalAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeoutSource(
            _options.ExternalIoTimeout,
            cancellationToken);
        return await operation(timeout.Token).ConfigureAwait(false);
    }

    private static CancellationTokenSource CreateTimeoutSource(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(timeout);
        return source;
    }
}
