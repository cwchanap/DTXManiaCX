using System;
using DTXMania.Game.Lib.Stage.Performance;

namespace DTXMania.Game.Lib;

public sealed class GameTelemetrySnapshot
{
    public string StageName { get; set; } = "Unknown";
    public string StageType { get; set; } = "Unknown";
    public string StagePhase { get; set; } = "Unknown";
    public bool IsTransitioning { get; set; }
    public string? SkinPath { get; set; }

    /// <summary>Active <see cref="Song.SongSelectionTab"/> name; null outside song select.</summary>
    public string? SongSelectTab { get; set; }

    /// <summary>Name of the open song select folder; null at the top of a tab.</summary>
    public string? SongSelectFolder { get; set; }

    /// <summary>Drum level of the chart that would start, such as 7.35; null when there is none.</summary>
    public double? SelectedChartLevel { get; set; }

    /// <summary>
    /// Chart author of the selected song, as set by the player or, for a song without a
    /// setting, the online library list; empty for a song without one and null when no song
    /// is selected.
    /// </summary>
    public string? SelectedChartAuthor { get; set; }

    public string? SelectedSongTitle { get; set; }
    public int? SelectedDifficulty { get; set; }
    public bool? ChartLoaded { get; set; }

    public bool? PerformanceReady { get; set; }
    public int? PlaySpeedPercent { get; set; }
    public int? PitchSemitones { get; set; }
    public bool? PlaybackProfileFrozen { get; set; }
    public int? AudioPreparationCompleted { get; set; }
    public int? AudioPreparationTotal { get; set; }
    public int? AudioPreparationCacheHits { get; set; }
    public long? PreparedAudioBytes { get; set; }
    public string? PreparedChartIdentity { get; set; }
    public string? PreparedPreviewState { get; set; }
    public double? PreparedPreviewElapsedMs { get; set; }
    /// <summary>One pass of the prepared preview sound in ms (0 when unknown).</summary>
    public double? PreparedPreviewDurationMs { get; set; }
    /// <summary>Song select's preview image has finished loading for the selection.</summary>
    public bool? SelectedPreviewImageReady { get; set; }
    /// <summary>Songs in the Latest songs tab, or null while the tab is not there.</summary>
    public int? LatestSongCount { get; set; }
    /// <summary>Whether the selected Latest songs row is downloaded; null outside that tab.</summary>
    public bool? SelectedSongDownloaded { get; set; }
    /// <summary>Result-stage cue that actually started (its Play returned an instance).</summary>
    public string? ResultSoundPath { get; set; }
    /// <summary>Whether this run set a new record (null before the result model exists).</summary>
    public bool? NewRecord { get; set; }
    /// <summary>Whether the NEW RECORD cue actually started after the reveal.</summary>
    public bool? NewRecordSoundStarted { get; set; }
    public bool? AutoPlayEnabled { get; set; }
    public bool? StageCompleted { get; set; }
    public double? CurrentSongTimeMs { get; set; }
    public double? ChartBpm { get; set; }
    public double? EffectiveBpm { get; set; }
    public int? CurrentMeasure { get; set; }
    public int? TotalMeasures { get; set; }
    public int? Score { get; set; }
    public int? CurrentCombo { get; set; }
    public int? MaxCombo { get; set; }
    public float? Gauge { get; set; }
    public bool? HasFailed { get; set; }
    public bool? MidiAvailable { get; set; }
    public string? NoteDisplayStyle { get; set; }

    /// <summary>Config stage selection facts (HPA-1120); null outside Config or on menu focus.</summary>
    public string? ConfigSelectedItem { get; set; }
    public string? ConfigSelectedValue { get; set; }
    public bool? ConfigValueEditing { get; set; }

    /// <summary>
    /// Applied graphics settings from GraphicsManager.Settings (HPA-1120): back-buffer
    /// width/height in pixels, fullscreen and VSync. Not config.db rows, and not measured
    /// native-window bounds (a macOS fullscreen window spans the display while these keep
    /// the back-buffer size). Null without a graphics manager.
    /// </summary>
    public int? DisplayWidth { get; set; }
    public int? DisplayHeight { get; set; }
    public bool? DisplayFullscreen { get; set; }
    public bool? DisplayVSync { get; set; }

    public int? PerfectCount { get; set; }
    public int? GreatCount { get; set; }
    public int? GoodCount { get; set; }
    public int? PoorCount { get; set; }
    public int? MissCount { get; set; }
    public int? TotalNotes { get; set; }
    public int? LastLaneHitLane { get; set; }
    public string? LastLaneHitButtonId { get; set; }
    public double? LastLaneHitSongTimeMs { get; set; }
    public bool? ClearFlag { get; set; }
    public string? CompletionReason { get; set; }
    public string? ScoreSaveStatus { get; set; }
    public string? ScoreSaveError { get; set; }

    /// <summary>
    /// Offline capture lifecycle (HPA-1019); <c>Disabled</c> represents live play.
    /// </summary>
    public string? CaptureState { get; set; }

    /// <summary>Captured frames in offline render mode (stable after finalization).</summary>
    public long? CapturedFrameCount { get; set; }

    /// <summary>
    /// Sealed frames at the first readable playback frame (song-clock
    /// start). Recorded once per Performance and carried in the Result
    /// transition payload so Result keeps publishing it without an API poll.
    /// </summary>
    public long? PlaybackAnchorCapturedFrameCount { get; set; }

    /// <summary>
    /// Captured frame index of the first frame the current stage drew; null
    /// when that frame was not captured.
    /// </summary>
    public long? StageFirstCapturedFrameCount { get; set; }

    /// <summary>Song time at <see cref="PlaybackAnchorCapturedFrameCount"/> (near zero).</summary>
    public double? PlaybackAnchorSongTimeMs { get; set; }

    public int TotalJudgements =>
        (PerfectCount ?? 0) +
        (GreatCount ?? 0) +
        (GoodCount ?? 0) +
        (PoorCount ?? 0) +
        (MissCount ?? 0);

    public void ApplyPerformanceSummary(PerformanceSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        Score = summary.Score;
        MaxCombo = summary.MaxCombo;
        PlaySpeedPercent = summary.PlaySpeedPercent;
        PitchSemitones = summary.PitchSemitones;
        PlaybackProfileFrozen = true;
        ClearFlag = summary.ClearFlag;
        PerfectCount = summary.PerfectCount;
        GreatCount = summary.GreatCount;
        GoodCount = summary.GoodCount;
        PoorCount = summary.PoorCount;
        MissCount = summary.MissCount;
        TotalNotes = summary.TotalNotes;
        Gauge = summary.FinalLife;
        CompletionReason = summary.CompletionReason.ToString();
    }
}
