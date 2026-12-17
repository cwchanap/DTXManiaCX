using System.Text.Json;
using System.Text.Json.Serialization;
using DTXMania.Automation.Telemetry;

namespace DTXMania.VideoRecorder.Diagnostics;

/// <summary>
/// Writes the recorder's deliberately small evidence bundle. This is a
/// recorder-local writer rather than a reusable redaction service: only the
/// known API key and OBS password are removed from the three output files.
/// </summary>
internal sealed class RecorderDiagnostics
{
    private readonly string _apiKey;
    private readonly string _obsPassword;
    private readonly List<RecorderStepEvidence> _steps = new();
    private readonly List<RecorderObsOutcome> _obsOutcomes = new();
    private RecorderRunStatus _status = RecorderRunStatus.Running;
    private string? _lastCompletedStep;
    private string? _failure;
    private string? _failureType;
    private int? _gameApiPort;
    private string? _retainedSandboxPath;
    private string? _rawOutputPath;
    private string? _publishedPath;
    private string? _verifierWarning;
    private string? _captureBackend;
    private CaptureHoldEvidence? _holdEvidence;
    private long? _sealedFrameCount;
    private readonly Dictionary<string, byte[]> _screenshots = new(StringComparer.Ordinal);

    /// <summary>Fixed screenshot file names persisted as PNGs in the diagnostics directory.</summary>
    public const string PreparedSongSelectScreenshotFileName = "prepared-song-select.png";

    /// <summary>Fixed screenshot file names persisted as PNGs in the diagnostics directory.</summary>
    public const string CompletedResultScreenshotFileName = "completed-result.png";

    public RecorderDiagnostics(
        string outputDirectory,
        string runId,
        string? apiKey = null,
        string? obsPassword = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);

        var normalizedRunId = Path.GetFileName(runId);
        if (!string.Equals(normalizedRunId, runId, StringComparison.Ordinal) ||
            normalizedRunId is "." or "..")
        {
            throw new ArgumentException("runId must be a single path component.", nameof(runId));
        }

        OutputDirectory = Path.GetFullPath(outputDirectory);
        RunId = runId;
        DiagnosticsDirectory = Path.Combine(OutputDirectory, "diagnostics", RunId);
        _apiKey = apiKey ?? string.Empty;
        _obsPassword = obsPassword ?? string.Empty;
    }

    public string OutputDirectory { get; }

    public string RunId { get; }

    public string DiagnosticsDirectory { get; }

    public void RecordStep(string name, GameStateSnapshot? snapshot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var evidence = new RecorderStepEvidence(
            Sanitize(name)!,
            DateTimeOffset.UtcNow,
            snapshot is null ? null : SelectTelemetry(snapshot));
        _steps.Add(evidence);
        if (_status == RecorderRunStatus.Running)
            _lastCompletedStep = evidence.Name;
    }

    public void RecordObsOutcome(string operation, bool succeeded, string? detail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        _obsOutcomes.Add(new RecorderObsOutcome(
            Sanitize(operation)!,
            succeeded,
            Sanitize(detail)));
    }

    public void SetRawOutputPath(string? path) => _rawOutputPath = Sanitize(path);

    // The actual path is retained for the rollback filesystem check in
    // MarkFailure; Sanitize runs only when run.json is written. Storing
    // the sanitized form would make File.Exists probe a "<redacted>"
    // path whenever a secret happens to be a path substring (e.g. an
    // OBS password of "renders" and an output folder named renders).
    public void SetPublishedPath(string? path) => _publishedPath = path;

    public void SetVerifierWarning(string? warning) => _verifierWarning = Sanitize(warning);

    public void SetCaptureBackend(string backend)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backend);
        _captureBackend = Sanitize(backend);
    }

    /// <summary>
    /// Records the owned game API port (non-secret: chosen fresh per run).
    /// Lets a failed run's diagnostics name the actual child port so the
    /// harness can prove the owned game exited, instead of probing an
    /// unrelated fixture port.
    /// </summary>
    public void SetGameApiPort(int port)
    {
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));

        _gameApiPort = port;
    }

    /// <param name="startFrameCount">
    /// The frame the hold counts from (the first Result frame); null means the baseline.
    /// </param>
    public void RecordHoldResult(
        long baselineFrameCount,
        long targetFrameCount,
        long observedFrameCount,
        long? startFrameCount = null)
    {
        if (baselineFrameCount < 0)
            throw new ArgumentOutOfRangeException(nameof(baselineFrameCount));
        // A hold anchored to the first Result frame can end before the
        // recorder's baseline read, when the hold was already complete.
        if (targetFrameCount < 0)
            throw new ArgumentOutOfRangeException(nameof(targetFrameCount));
        if (observedFrameCount < targetFrameCount)
            throw new ArgumentOutOfRangeException(nameof(observedFrameCount));
        var start = startFrameCount ?? baselineFrameCount;
        if (start < 0 || start > targetFrameCount)
            throw new ArgumentOutOfRangeException(nameof(startFrameCount));

        _holdEvidence = new CaptureHoldEvidence(baselineFrameCount, start, targetFrameCount, observedFrameCount);
    }

    public void SetSealedFrameCount(long sealedFrameCount)
    {
        if (sealedFrameCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(sealedFrameCount));

        _sealedFrameCount = sealedFrameCount;
    }

    /// <summary>
    /// Stores a barrier screenshot for PNG persistence. The base64 payload is
    /// decoded eagerly so a corrupt game payload fails fast; run.json never
    /// carries image bytes, only the PNG file lands in the diagnostics
    /// directory (including captured evidence on failure).
    /// </summary>
    public void SetScreenshot(string fileName, string base64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(base64);

        var normalized = Path.GetFileName(fileName);
        if (!string.Equals(normalized, fileName, StringComparison.Ordinal)
            || normalized is "." or "..")
        {
            throw new ArgumentException("Screenshot file name must be a single file name.", nameof(fileName));
        }

        _screenshots[normalized] = Convert.FromBase64String(base64);
    }

    public void MarkCompleted()
    {
        _status = RecorderRunStatus.Completed;
        _failure = null;
        _failureType = null;
        _retainedSandboxPath = null;
    }

    public void MarkFailure(Exception exception, string? retainedSandboxPath = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        // Reconcile recorded publication/completion evidence regardless of
        // the prior status: finalization records the artifact and the
        // "Completed" step BEFORE MarkCompleted, so a cancellation landing
        // between RecordArtifact and MarkCompleted leaves _status Running
        // with "Completed" as the last completed step and a published
        // path rollback is about to remove. Failure evidence must claim
        // neither. A published file rollback could not remove still
        // exists, so its path stays recorded and truthful.
        if (string.Equals(_lastCompletedStep, "Completed", StringComparison.Ordinal))
        {
            _lastCompletedStep = _steps
                .Select(step => step.Name)
                .LastOrDefault(name =>
                    !string.Equals(name, "Completed", StringComparison.Ordinal));
        }

        if (_publishedPath is not null && !File.Exists(_publishedPath))
        {
            _publishedPath = null;
        }

        _status = RecorderRunStatus.Failed;
        _failure = Sanitize(exception.Message);
        _failureType = Sanitize(exception.GetType().FullName);
        _retainedSandboxPath = Sanitize(retainedSandboxPath);
    }

    public async Task WriteAsync(
        string? cxStandardOutput,
        string? cxStandardError,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(DiagnosticsDirectory);

        var run = new RecorderRunEvidence(
            RunId,
            _status.ToString(),
            _steps,
            _obsOutcomes,
            _captureBackend,
            _holdEvidence,
            _sealedFrameCount,
            _rawOutputPath,
            Sanitize(_publishedPath),
            _verifierWarning,
            _failure,
            _failureType,
            _lastCompletedStep,
            _retainedSandboxPath,
            _gameApiPort,
            DateTimeOffset.UtcNow);

        var json = JsonSerializer.Serialize(
            run,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            });

        await File.WriteAllTextAsync(
                Path.Combine(DiagnosticsDirectory, "run.json"),
                json,
                cancellationToken)
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(DiagnosticsDirectory, "cx-stdout.log"),
                Sanitize(cxStandardOutput),
                cancellationToken)
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(DiagnosticsDirectory, "cx-stderr.log"),
                Sanitize(cxStandardError),
                cancellationToken)
            .ConfigureAwait(false);
        foreach (var screenshot in _screenshots)
        {
            await File.WriteAllBytesAsync(
                    Path.Combine(DiagnosticsDirectory, screenshot.Key),
                    screenshot.Value,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private RecorderTelemetryEvidence SelectTelemetry(GameStateSnapshot snapshot) =>
        new(
            Sanitize(snapshot.StageType)!,
            Sanitize(snapshot.SelectedSongTitle),
            Sanitize(snapshot.PreparedPreviewState),
            snapshot.PreparedPreviewElapsedMs,
            snapshot.PerformanceReady,
            snapshot.AutoPlayEnabled,
            snapshot.TotalNotes,
            snapshot.TotalJudgements,
            snapshot.ClearFlag,
            snapshot.StageCompleted,
            Sanitize(snapshot.CompletionReason),
            snapshot.Score,
            snapshot.MaxCombo,
            snapshot.MissCount,
            snapshot.PlaySpeedPercent,
            snapshot.PitchSemitones,
            snapshot.PlaybackProfileFrozen,
            snapshot.AudioPreparationCompleted,
            snapshot.AudioPreparationTotal,
            snapshot.AudioPreparationCacheHits,
            snapshot.PreparedAudioBytes,
            Sanitize(snapshot.PreparedChartIdentity),
            snapshot.CapturedFrameCount,
            snapshot.CurrentSongTimeMs,
            snapshot.PlaybackAnchorCapturedFrameCount,
            snapshot.PlaybackAnchorSongTimeMs);

    private string? Sanitize(string? value)
    {
        if (value is null)
            return null;

        var sanitized = value;
        if (!string.IsNullOrEmpty(_apiKey))
            sanitized = sanitized.Replace(_apiKey, "<redacted>", StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(_obsPassword))
            sanitized = sanitized.Replace(_obsPassword, "<redacted>", StringComparison.Ordinal);
        return sanitized;
    }

    private enum RecorderRunStatus
    {
        Running,
        Completed,
        Failed
    }

    private sealed record RecorderStepEvidence(
        string Name,
        DateTimeOffset CompletedAtUtc,
        RecorderTelemetryEvidence? Telemetry);

    private sealed record RecorderObsOutcome(
        string Operation,
        bool Succeeded,
        string? Detail);

    private sealed record RecorderTelemetryEvidence(
        string StageType,
        string? SelectedSongTitle,
        string? PreparedPreviewState,
        double PreparedPreviewElapsedMs,
        bool PerformanceReady,
        bool AutoPlayEnabled,
        int TotalNotes,
        int TotalJudgements,
        bool ClearFlag,
        bool StageCompleted,
        string? CompletionReason,
        int Score,
        int MaxCombo,
        int MissCount,
        int PlaySpeedPercent,
        int PitchSemitones,
        bool PlaybackProfileFrozen,
        int AudioPreparationCompleted,
        int AudioPreparationTotal,
        int AudioPreparationCacheHits,
        long PreparedAudioBytes,
        string? PreparedChartIdentity,
        // Capture anchor: frames sealed by this snapshot alongside the song
        // position at the same instant, so consumers can map a chart time
        // to a sealed-frame offset per run instead of assuming a fixed
        // preview prefix length.
        long CapturedFrameCount,
        double CurrentSongTimeMs,
        // Persistent playback-start anchor (game-owned): sealed frames and
        // song time at the first readable playback frame. Present on
        // every post-start snapshot including Result, so consumers keep a
        // valid anchor even when polling never observed Performance or
        // the PerformanceReady snapshot fell in the ready countdown
        // (where CurrentSongTimeMs is the unreadable-clock 0 placeholder).
        long? PlaybackAnchorCapturedFrameCount,
        double? PlaybackAnchorSongTimeMs);

    private sealed record RecorderRunEvidence(
        string RunId,
        string Status,
        IReadOnlyList<RecorderStepEvidence> Steps,
        IReadOnlyList<RecorderObsOutcome> ObsOutcomes,
        string? CaptureBackend,
        CaptureHoldEvidence? Hold,
        long? SealedFrameCount,
        string? RawOutputPath,
        string? PublishedPath,
        string? VerifierWarning,
        string? Failure,
        string? FailureType,
        string? LastCompletedStep,
        string? RetainedSandboxPath,
        int? GameApiPort,
        DateTimeOffset WrittenAtUtc);

    private sealed record CaptureHoldEvidence(
        long BaselineFrameCount,
        long StartFrameCount,
        long TargetFrameCount,
        long ObservedFrameCount)
    {
        public long Overshoot => ObservedFrameCount - TargetFrameCount;
    }
}
