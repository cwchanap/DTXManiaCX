using System.Globalization;
using System.Text.Json;

namespace DTXMania.Automation.Telemetry;

public sealed class GameStateSnapshot
{
    public string CurrentStage { get; set; } = string.Empty;

    public Dictionary<string, JsonElement> CustomData { get; set; } = new();

    public JsonElement Telemetry
    {
        get
        {
            if (CustomData.TryGetValue("telemetry", out var telemetry))
                return telemetry;

            // Return a default empty object so downstream accessors degrade gracefully
            // instead of throwing when telemetry is absent (e.g. game not fully started).
            return _emptyTelemetry;
        }
    }

    private static readonly JsonElement _emptyTelemetry =
        JsonDocument.Parse("{}").RootElement;

    public string StageType => GetTelemetryString("stageType") ?? string.Empty;

    public string? SelectedSongTitle => GetTelemetryString("selectedSongTitle");

    public int? SelectedDifficulty => GetTelemetryInt("selectedDifficulty");

    /// <summary>
    /// Active song select tab name (AllSongs, RecentPlays, Bookmarks, ByLevel,
    /// ByArtist, ByAuthor, LatestSongs); null outside song select.
    /// </summary>
    public string? SongSelectTab => GetTelemetryString("songSelectTab");

    /// <summary>Name of the open song select folder; null at the top of a tab.</summary>
    public string? SongSelectFolder => GetTelemetryString("songSelectFolder");

    /// <summary>Drum level of the chart that would start, such as 7.35.</summary>
    public double? SelectedChartLevel => GetTelemetryDouble("selectedChartLevel");

    /// <summary>
    /// Chart author of the selected song; empty for a song without one and null when no
    /// song is selected.
    /// </summary>
    public string? SelectedChartAuthor => GetTelemetryString("selectedChartAuthor");

    /// <summary>
    /// True while the stage manager is mid transition. Base telemetry, so it
    /// is published regardless of which stage owns the rest of the snapshot.
    /// </summary>
    public bool IsTransitioning => GetTelemetryBool("isTransitioning") ?? false;

    public string? StagePhase => GetTelemetryString("stagePhase");

    public string? CompletionReason => GetTelemetryString("completionReason");

    public string? ScoreSaveStatus => GetTelemetryString("scoreSaveStatus");

    public string? ScoreSaveError => GetTelemetryString("scoreSaveError");

    public int TotalNotes => GetTelemetryInt("totalNotes") ?? 0;

    public int TotalJudgements => GetTelemetryInt("totalJudgements") ?? 0;

    public int Score => GetTelemetryInt("score") ?? 0;

    public int MaxCombo => GetTelemetryInt("maxCombo") ?? 0;

    public int PerfectCount => GetTelemetryInt("perfectCount") ?? 0;

    public int GreatCount => GetTelemetryInt("greatCount") ?? 0;

    public int GoodCount => GetTelemetryInt("goodCount") ?? 0;

    public int PoorCount => GetTelemetryInt("poorCount") ?? 0;

    public int MissCount => GetTelemetryInt("missCount") ?? 0;

    public bool PerformanceReady => GetTelemetryBool("performanceReady") ?? false;

    public int PlaySpeedPercent => GetTelemetryInt("playSpeedPercent") ?? 100;

    public int PitchSemitones => GetTelemetryInt("pitchSemitones") ?? 0;

    public bool PlaybackProfileFrozen => GetTelemetryBool("playbackProfileFrozen") ?? false;

    public int AudioPreparationCompleted => GetTelemetryInt("audioPreparationCompleted") ?? 0;

    public int AudioPreparationTotal => GetTelemetryInt("audioPreparationTotal") ?? 0;

    public int AudioPreparationCacheHits => GetTelemetryInt("audioPreparationCacheHits") ?? 0;

    public long PreparedAudioBytes => GetTelemetryLong("preparedAudioBytes") ?? 0L;

    public string? PreparedChartIdentity => GetTelemetryString("preparedChartIdentity");

    public string? PreparedPreviewState => GetTelemetryString("preparedPreviewState");

    public double PreparedPreviewElapsedMs => GetTelemetryDouble("preparedPreviewElapsedMs") ?? 0.0;

    /// <summary>One pass of the prepared preview sound in ms; 0 when the game does not report it.</summary>
    public double PreparedPreviewDurationMs => GetTelemetryDouble("preparedPreviewDurationMs") ?? 0.0;

    /// <summary>
    /// Whether song select's preview image has finished loading for the selection;
    /// null when the game does not report it.
    /// </summary>
    public bool? SelectedPreviewImageReady => GetTelemetryBool("selectedPreviewImageReady");

    /// <summary>Songs in the Latest songs tab; null while the tab is not there.</summary>
    public int? LatestSongCount => GetTelemetryInt("latestSongCount");

    /// <summary>Whether the selected Latest songs row is downloaded; null outside that tab.</summary>
    public bool? SelectedSongDownloaded => GetTelemetryBool("selectedSongDownloaded");

    /// <summary>
    /// Result-stage cue that actually started; null when the game does not report it.
    /// </summary>
    public string? ResultSoundPath => GetTelemetryString("resultSoundPath");

    /// <summary>
    /// Whether this run set a new record; null when the game does not report it.
    /// </summary>
    public bool? NewRecord => GetTelemetryBool("newRecord");

    /// <summary>
    /// Whether the NEW RECORD cue actually started after the reveal; null when the
    /// game does not report it.
    /// </summary>
    public bool? NewRecordSoundStarted => GetTelemetryBool("newRecordSoundStarted");

    public bool AutoPlayEnabled => GetTelemetryBool("autoPlayEnabled") ?? false;

    public double CurrentSongTimeMs => GetTelemetryDouble("currentSongTimeMs") ?? 0.0;

    public double? ChartBpm => GetTelemetryDouble("chartBpm");

    public double? EffectiveBpm => GetTelemetryDouble("effectiveBpm");

    public int? CurrentMeasure => GetTelemetryInt("currentMeasure");

    public int? TotalMeasures => GetTelemetryInt("totalMeasures");

    public int? LastLaneHitLane => GetTelemetryInt("lastLaneHitLane");

    public string? LastLaneHitButtonId => GetTelemetryString("lastLaneHitButtonId");

    public double? LastLaneHitSongTimeMs => GetTelemetryDouble("lastLaneHitSongTimeMs");

    public bool ClearFlag => GetTelemetryBool("clearFlag") ?? false;

    public bool StageCompleted => GetTelemetryBool("stageCompleted") ?? false;

    public string? NoteDisplayStyle => GetTelemetryString("noteDisplayStyle");

    /// <summary>
    /// Effective skin root the game is rendering with (bundled Default root or
    /// a selected custom skin).
    /// </summary>
    public string? SkinPath => GetTelemetryString("skinPath");

    /// <summary>
    /// Config stage facts (HPA-1120): which item is selected and its value text —
    /// null both on menu focus AND outside Config; <see cref="ConfigValueEditing"/> is
    /// false on menu focus (and before the stage's first update) and null outside
    /// Config (the snapshot only carries Config fields while a Config provider ran).
    /// </summary>
    public string? ConfigSelectedItem => GetTelemetryString("configSelectedItem");

    public string? ConfigSelectedValue => GetTelemetryString("configSelectedValue");

    public bool? ConfigValueEditing => GetTelemetryBool("configValueEditing");

    /// <summary>
    /// Applied graphics settings (HPA-1120): back-buffer width/height in pixels, fullscreen
    /// and VSync from the graphics manager. Not config.db rows, and not measured native-window
    /// bounds (a macOS fullscreen window spans the display while these keep the back-buffer size).
    /// </summary>
    public int? DisplayWidth => GetTelemetryInt("displayWidth");

    public int? DisplayHeight => GetTelemetryInt("displayHeight");

    public bool? DisplayFullscreen => GetTelemetryBool("displayFullscreen");

    public bool? DisplayVSync => GetTelemetryBool("displayVSync");

    /// <summary>
    /// Offline capture lifecycle (HPA-1019): Disabled, Ready, Capturing,
    /// Finalizing, Done or Failed. Disabled represents live play.
    /// </summary>
    public string? CaptureState => GetTelemetryString("captureState");

    /// <summary>Captured frame count published by the game-owned render session.</summary>
    public long CapturedFrameCount => GetTelemetryLong("capturedFrameCount") ?? 0L;

    /// <summary>
    /// Sealed frames at playback start (persistent anchor, published on
    /// every post-start snapshot including Result); null before start.
    /// </summary>
    public long? PlaybackAnchorCapturedFrameCount => GetTelemetryLong("playbackAnchorCapturedFrameCount");

    /// <summary>
    /// Captured frame index of the first frame the current stage drew; null
    /// when that frame was not captured (live play, or the stage started
    /// before the capture).
    /// </summary>
    public long? StageFirstCapturedFrameCount => GetTelemetryLong("stageFirstCapturedFrameCount");

    /// <summary>Song time at <see cref="PlaybackAnchorCapturedFrameCount"/>.</summary>
    public double? PlaybackAnchorSongTimeMs => GetTelemetryDouble("playbackAnchorSongTimeMs");

    /// <summary>
    /// Compact one-line summary of the fields that explain a failed wait, so a
    /// timeout message ("Last value: ...") carries the facts in the job log.
    /// </summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture,
            $"stage={StageType} phase={StagePhase ?? "-"} transitioning={IsTransitioning} " +
            $"songMs={CurrentSongTimeMs:0.#} ready={PerformanceReady} completed={StageCompleted} " +
            $"autoPlay={AutoPlayEnabled} style={NoteDisplayStyle ?? "-"} " +
            $"notes={TotalNotes} judged={TotalJudgements} score={Score} " +
            $"perfect/great/good/poor/miss={PerfectCount}/{GreatCount}/{GoodCount}/{PoorCount}/{MissCount} " +
            $"reason={CompletionReason ?? "-"} " +
            $"lastHit={(LastLaneHitLane is int lane ? $"lane{lane}:{LastLaneHitButtonId}" : "-")} " +
            $"tab={SongSelectTab ?? "-"} folder={SongSelectFolder ?? "-"} " +
            $"level={SelectedChartLevel?.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
            $"author={SelectedChartAuthor ?? "-"} " +
            $"latest={LatestSongCount?.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
            $"downloaded={SelectedSongDownloaded?.ToString() ?? "-"}");

    private string? GetTelemetryString(string propertyName) =>
        Telemetry.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private int? GetTelemetryInt(string propertyName) =>
        Telemetry.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    private double? GetTelemetryDouble(string propertyName) =>
        Telemetry.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;

    private long? GetTelemetryLong(string propertyName) =>
        Telemetry.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : null;

    private bool? GetTelemetryBool(string propertyName) =>
        Telemetry.TryGetProperty(propertyName, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;
}
