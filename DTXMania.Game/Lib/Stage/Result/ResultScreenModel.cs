using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Result
{
    public enum ResultRank
    {
        SS = 0,
        S = 1,
        A = 2,
        B = 3,
        C = 4,
        D = 5,
        E = 6,
        F = 7
    }

    public enum ResultPlateKind
    {
        Excellent,
        FullCombo,
        StageCleared,
        Failed
    }

    public enum ResultSaveState
    {
        NotStarted,
        Saving,
        Saved,
        Failed
    }

    /// <summary>
    /// Presentation-only score-save state published by ResultStage.
    /// </summary>
    public readonly record struct ResultSavePresentation(
        ResultSaveState State,
        string? ErrorText = null);

    public sealed class ResultScreenModel
    {
        private const string UnknownSongTitle = "Unknown Song";
        private const string UnknownArtistName = "Unknown Artist";

        private ResultScreenModel()
        {
        }

        public PerformanceSummary Summary { get; private init; } = new();
        public ResultRank Rank { get; private init; }
        public string RankLabel { get; private init; } = "---";
        public ResultPlateKind PlateKind { get; private init; }
        public string ScoreText { get; private init; } = "0000000";
        public string MaxComboText { get; private init; } = "0";
        public string PerfectCountText { get; private init; } = "0";
        public string GreatCountText { get; private init; } = "0";
        public string GoodCountText { get; private init; } = "0";
        public string PoorCountText { get; private init; } = "0";
        public string MissCountText { get; private init; } = "0";
        public string PerfectPercentText { get; private init; } = "0%";
        public string GreatPercentText { get; private init; } = "0%";
        public string GoodPercentText { get; private init; } = "0%";
        public string PoorPercentText { get; private init; } = "0%";
        public string MissPercentText { get; private init; } = "0%";
        public string MaxComboPercentText { get; private init; } = "0%";
        public string PlayingSkillText { get; private init; } = "0.00";
        public string GameSkillText { get; private init; } = "0.00";
        public string ChartLevelText { get; private init; } = "--";
        /// <summary>
        /// Difficulty-tier name for the played chart ("BASIC", "MASTER", ...);
        /// empty when neither the song-select slot nor the chart carries a real
        /// tier name (synthetic labels like "DRUMS Lv.36" are ignored).
        /// </summary>
        public string DifficultyLabelText { get; private init; } = string.Empty;
        public string Title { get; private init; } = UnknownSongTitle;
        public string Artist { get; private init; } = UnknownArtistName;
        public string PreviewImagePath { get; private init; } = TexturePath.ResultDefaultPreview;
        public bool NewRecord { get; private init; }
        public string PlaybackProfileText { get; private init; } =
            FormatPlaybackProfile(PlaySpeedRange.Default, PitchRange.Default);
        public string ScoreBucketText { get; private init; } =
            FormatScoreBucket(PlaySpeedRange.Default);
        /// <summary>
        /// The run's average player hit timing with its fast/slow counts, so Input Adjust can
        /// be tuned in one play; empty when the player hit no note.
        /// </summary>
        public string HitTimingText { get; private init; } = string.Empty;
        public ResultSavePresentation SavePresentation { get; private set; } =
            new(ResultSaveState.NotStarted);
        public string SaveStatusText { get; private set; } =
            FormatSaveStatus(ResultSaveState.NotStarted);
        /// <summary>
        /// Persisted failure detail shown inline after the FAILED status row
        /// (whitespace-normalized, length-capped). Empty for every other state.
        /// The renderer truncates it to the row's remaining pixel width.
        /// </summary>
        public string SaveErrorText { get; private set; } = string.Empty;
        public string SaveGuidanceText { get; private set; } = string.Empty;

        public static ResultScreenModel Create(
            PerformanceSummary? summary,
            SongListNode? selectedSong,
            int selectedDifficulty,
            SongChart? chart,
            SongScore? previousScore,
            ResultSavePresentation? savePresentation = null)
        {
            var safeSummary = summary ?? new PerformanceSummary();
            var resolvedChart = ResolveChart(selectedSong, selectedDifficulty, chart);
            var rank = ComputeRank(safeSummary.PlayingSkill);
            var resolvedSavePresentation =
                savePresentation ?? new ResultSavePresentation(ResultSaveState.NotStarted);

            return new ResultScreenModel
            {
                Summary = safeSummary,
                Rank = rank,
                RankLabel = GetRankLabel(rank),
                PlateKind = ComputePlateKind(safeSummary),
                ScoreText = FormatScore(safeSummary.Score),
                MaxComboText = FormatCount(safeSummary.MaxCombo),
                PerfectCountText = FormatCount(safeSummary.PerfectCount),
                GreatCountText = FormatCount(safeSummary.GreatCount),
                GoodCountText = FormatCount(safeSummary.GoodCount),
                PoorCountText = FormatCount(safeSummary.PoorCount),
                MissCountText = FormatCount(safeSummary.MissCount),
                PerfectPercentText = FormatPercent(safeSummary.PerfectCount, safeSummary.TotalNotes),
                GreatPercentText = FormatPercent(safeSummary.GreatCount, safeSummary.TotalNotes),
                GoodPercentText = FormatPercent(safeSummary.GoodCount, safeSummary.TotalNotes),
                PoorPercentText = FormatPercent(safeSummary.PoorCount, safeSummary.TotalNotes),
                MissPercentText = FormatPercent(safeSummary.MissCount, safeSummary.TotalNotes),
                MaxComboPercentText = FormatPercent(safeSummary.MaxCombo, safeSummary.TotalNotes),
                PlayingSkillText = SkillValueFormatter.Format(safeSummary.PlayingSkill),
                GameSkillText = SkillValueFormatter.Format(safeSummary.GameSkill),
                ChartLevelText = FormatLevel(
                    resolvedChart?.DrumLevel ?? safeSummary.ChartLevel,
                    resolvedChart?.DrumLevelDec ?? safeSummary.ChartLevelDec),
                DifficultyLabelText = ResolveDifficultyLabelText(
                    GetSlotLabel(selectedSong, selectedDifficulty),
                    resolvedChart?.DifficultyLabel),
                Title = ResolveTitle(selectedSong),
                Artist = ResolveArtist(selectedSong),
                PreviewImagePath = ResolvePreviewImagePath(resolvedChart),
                NewRecord = IsNewRecord(safeSummary, previousScore),
                PlaybackProfileText = FormatPlaybackProfile(
                    safeSummary.PlaySpeedPercent,
                    safeSummary.PitchSemitones),
                ScoreBucketText = FormatScoreBucket(safeSummary.PlaySpeedPercent),
                HitTimingText = FormatHitTiming(safeSummary),
                SavePresentation = resolvedSavePresentation,
                SaveStatusText = FormatSaveStatus(resolvedSavePresentation.State),
                SaveErrorText = FormatSaveErrorText(resolvedSavePresentation),
                SaveGuidanceText = FormatSaveGuidance(resolvedSavePresentation)
            };
        }

        /// <summary>
        /// Publishes the latest persistence state for the renderer.
        /// ResultStage should call this on its stage thread after an async save changes state.
        /// </summary>
        public void SetSavePresentation(ResultSavePresentation presentation)
        {
            SavePresentation = presentation;
            SaveStatusText = FormatSaveStatus(presentation.State);
            SaveErrorText = FormatSaveErrorText(presentation);
            SaveGuidanceText = FormatSaveGuidance(presentation);
        }

        public static string FormatPlaybackProfile(int playSpeedPercent, int pitchSemitones)
            => PlaybackProfileFormatter.Format(playSpeedPercent, pitchSemitones);

        public static string FormatScoreBucket(int playSpeedPercent)
        {
            return $"SCORE BUCKET: {PlaySpeedRange.Format(playSpeedPercent)} · ALL PITCHES";
        }

        /// <summary>
        /// "TIMING: AVG +12 ms (FAST 40 / SLOW 120)": the mean signed player hit timing,
        /// rounded to whole ms (positive is late), or empty without player hits.
        /// </summary>
        public static string FormatHitTiming(PerformanceSummary summary)
        {
            if (summary.AverageHitTimingMs is not double averageMs)
                return string.Empty;

            var rounded = (int)Math.Round(averageMs, MidpointRounding.AwayFromZero);
            return string.Create(CultureInfo.InvariantCulture,
                $"TIMING: AVG {InputAdjustRange.Format(rounded)} (FAST {summary.FastCount} / SLOW {summary.SlowCount})");
        }

        public static string FormatSaveStatus(ResultSaveState state)
        {
            return state switch
            {
                ResultSaveState.NotStarted => "SCORE SAVE: NOT STARTED",
                ResultSaveState.Saving => "SCORE SAVE: SAVING…",
                ResultSaveState.Saved => "SCORE SAVE: SAVED",
                ResultSaveState.Failed => "SCORE SAVE: FAILED",
                _ => "SCORE SAVE: NOT STARTED"
            };
        }

        public static string FormatSaveGuidance(ResultSavePresentation presentation)
        {
            if (presentation.State != ResultSaveState.Failed)
                return string.Empty;

            return "PRESS ENTER TO RETRY · BACK TO LEAVE WITHOUT SAVING";
        }

        /// <summary>
        /// Normalizes the persisted failure detail for inline display:
        /// line breaks and tabs collapse to single spaces (WrapText only
        /// splits on spaces, so a raw '\n' would escape the row's height
        /// bound), then the result is capped at a fixed character budget —
        /// a sanity bound only; the renderer truncates to the row's actual
        /// pixel width. The marker is plain "..." because the shipped
        /// NotoSerifJP fonts have no U+2026 glyph (SanitizeText would
        /// render it as a sentence-ending '.').
        /// </summary>
        public static string FormatSaveErrorText(ResultSavePresentation presentation)
        {
            if (presentation.State != ResultSaveState.Failed
                || string.IsNullOrWhiteSpace(presentation.ErrorText))
                return string.Empty;

            var errorText = presentation.ErrorText
                .Trim()
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Replace('\t', ' ');
            if (errorText.Length > ResultUILayout.PlaybackPresentation.MaxSaveErrorTextLength)
            {
                var cut = ResultUILayout.PlaybackPresentation.MaxSaveErrorTextLength;
                if (char.IsHighSurrogate(errorText[cut - 1]))
                    cut--;
                errorText = errorText.Substring(0, cut).TrimEnd() + "...";
            }
            return errorText;
        }

        public static ResultRank ComputeRank(double playingSkill)
        {
            return (ResultRank)SongScore.ComputeRankIndex(SongScore.RunRankBucket(playingSkill));
        }

        public static ResultPlateKind ComputePlateKind(PerformanceSummary summary)
        {
            if (IsExcellent(summary))
                return ResultPlateKind.Excellent;

            if (summary.ClearFlag && Math.Max(0, summary.PoorCount) == 0 && Math.Max(0, summary.MissCount) == 0)
                return ResultPlateKind.FullCombo;

            if (summary.ClearFlag)
                return ResultPlateKind.StageCleared;

            return ResultPlateKind.Failed;
        }

        public static string GetRankLabel(ResultRank rank)
        {
            return rank switch
            {
                ResultRank.SS => "SS",
                ResultRank.S => "S",
                ResultRank.A => "A",
                ResultRank.B => "B",
                ResultRank.C => "C",
                ResultRank.D => "D",
                ResultRank.E => "E",
                ResultRank.F => "F",
                _ => "---"
            };
        }

        public static string FormatScore(int score)
        {
            return Math.Clamp(score, 0, 9_999_999).ToString("0000000", CultureInfo.InvariantCulture);
        }

        public static string FormatCount(int count)
        {
            return Math.Max(0, count).ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatPercent(int value, int total)
        {
            if (total <= 0)
                return "0%";

            var safeValue = Math.Max(0, value);
            var percent = (int)Math.Round(safeValue * 100.0 / total, MidpointRounding.AwayFromZero);
            return $"{Math.Clamp(percent, 0, 100)}%";
        }

        /// <summary>
        /// Formats a DTX difficulty level using its two encoding schemes:
        /// <list type="bullet">
        ///   <item>level >= 100: hundredths encoding (e.g. 120 → 1.20)</item>
        ///   <item>level &lt; 100: tenths from level + hundredths from levelDec (e.g. level=78, levelDec=33 → 8.13)</item>
        /// </list>
        /// Returns "--" when level <= 0. Uses InvariantCulture for consistent formatting.
        /// </summary>
        public static string FormatLevel(int level, int levelDec)
            => ChartLevelFormatter.Format(level, levelDec);

        /// <summary>
        /// Picks the difficulty-tier name to show next to the level value. Mirrors
        /// the performance-stage badge logic: prefer a song-select slot label that
        /// names a real tier, else the chart's persisted SET.def label; synthetic
        /// display strings ("DRUMS Lv.36") yield an empty result.
        /// </summary>
        public static string ResolveDifficultyLabelText(string? slotLabel, string? chartLabel)
        {
            if (SkillPanelDisplay.IsKnownDifficultyTier(slotLabel))
                return slotLabel!.Trim().ToUpperInvariant();
            if (SkillPanelDisplay.IsKnownDifficultyTier(chartLabel))
                return chartLabel!.Trim().ToUpperInvariant();
            return string.Empty;
        }

        private static string? GetSlotLabel(SongListNode? selectedSong, int selectedDifficulty)
        {
            var labels = selectedSong?.DifficultyLabels;
            return labels != null && selectedDifficulty >= 0 && selectedDifficulty < labels.Length
                ? labels[selectedDifficulty]
                : null;
        }

        private static bool IsExcellent(PerformanceSummary summary)
        {
            return summary.TotalNotes > 0
                && Math.Max(0, summary.PerfectCount) == summary.TotalNotes
                && Math.Max(0, summary.GreatCount) == 0
                && Math.Max(0, summary.GoodCount) == 0
                && Math.Max(0, summary.PoorCount) == 0
                && Math.Max(0, summary.MissCount) == 0;
        }

        private static SongChart? ResolveChart(SongListNode? selectedSong, int selectedDifficulty, SongChart? chart)
        {
            if (chart != null)
                return chart;

            if (selectedSong == null)
                return null;

            return selectedSong.GetCurrentDifficultyChart(selectedDifficulty) ?? selectedSong.DatabaseChart;
        }

        private static string ResolveTitle(SongListNode? selectedSong)
        {
            if (selectedSong == null)
                return UnknownSongTitle;

            var databaseSong = selectedSong.DatabaseSong;
            if (databaseSong != null && !string.IsNullOrWhiteSpace(databaseSong.Title))
                return databaseSong.Title;

            if (HasText(selectedSong.Title))
                return selectedSong.Title;

            if (databaseSong != null && HasMeaningfulTitle(databaseSong.DisplayTitle))
                return databaseSong.DisplayTitle;

            if (HasMeaningfulTitle(selectedSong.DisplayTitle))
                return selectedSong.DisplayTitle;

            return UnknownSongTitle;
        }

        private static string ResolveArtist(SongListNode? selectedSong)
        {
            var artist = selectedSong?.DatabaseSong?.Artist;
            if (!string.IsNullOrWhiteSpace(artist))
                return artist;

            return UnknownArtistName;
        }

        private static string ResolvePreviewImagePath(SongChart? chart)
        {
            if (chart == null || !HasText(chart.PreviewImage))
                return TexturePath.ResultDefaultPreview;

            var previewImagePath = NormalizePreviewImagePath(chart.PreviewImage);

            if (IsRootedPreviewImagePath(previewImagePath))
                return previewImagePath;

            var chartDirectory = HasText(chart.FilePath)
                ? Path.GetDirectoryName(chart.FilePath)
                : null;

            return HasText(chartDirectory)
                ? Path.Combine(chartDirectory!, previewImagePath)
                : previewImagePath;
        }

        private static bool IsNewRecord(PerformanceSummary summary, SongScore? previousScore)
        {
            // Assisted or non-completed runs are never persisted, so they can
            // never be a record — suppress the NEW RECORD badge and sound too.
            if (!summary.IsSavable)
                return false;

            if (previousScore == null)
                return false;

            if (!previousScore.HasBeenPlayed)
                return summary.Score > 0 || summary.GameSkill > 0.0;

            return summary.Score > previousScore.BestScore
                || summary.GameSkill > previousScore.HighSkill;
        }

        private static bool HasMeaningfulTitle([NotNullWhen(true)] string? value)
        {
            return HasText(value)
                && !string.Equals(value, "Unknown", StringComparison.Ordinal)
                && !string.Equals(value, UnknownSongTitle, StringComparison.Ordinal);
        }

        private static bool HasText([NotNullWhen(true)] string? value)
        {
            return !string.IsNullOrWhiteSpace(value);
        }

        private static string NormalizePreviewImagePath(string previewImagePath)
        {
            return previewImagePath.Replace('\\', Path.DirectorySeparatorChar);
        }

        private static bool IsRootedPreviewImagePath(string previewImagePath)
        {
            return Path.IsPathRooted(previewImagePath) || IsWindowsAbsolutePath(previewImagePath);
        }

        private static bool IsWindowsAbsolutePath(string previewImagePath)
        {
            return previewImagePath.Length >= 3
                && char.IsLetter(previewImagePath[0])
                && previewImagePath[1] == ':'
                && (previewImagePath[2] == '/' || previewImagePath[2] == '\\');
        }
    }
}
