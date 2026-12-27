using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Result
{
    /// <summary>What the slot below the score shows.</summary>
    internal enum NeonResultNotice
    {
        None,
        Saving,
        SaveError,
        RefreshError,
        NewRecord
    }

    /// <summary>One judgment row. <paramref name="Share"/> of all notes, 0 to 1, is the bar's length.</summary>
    internal readonly record struct NeonJudgmentRow(string Label, string Count, string Percent, double Share);

    /// <summary>The timing strip: hits judged early and late, their split and the average.</summary>
    internal sealed record NeonTimingStrip(string Fast, string Slow, double FastShare, string Average);

    /// <summary>
    /// Plain data for the CX Neon results screen (DTXCX-92), built from the result model,
    /// the played chart and the player's name. Only the notice depends on the save state,
    /// which can still change while the screen is open.
    /// </summary>
    internal sealed record NeonResultContent
    {
        public const string SavingText = "Saving score…";
        public const string RefreshErrorText = "Score saved. The song list could not be refreshed.";
        public const string FastLabel = "FAST";
        public const string SlowLabel = "SLOW";

        /// <summary>The model's own line under the save error banner.</summary>
        public static readonly string RetryHint =
            ResultScreenModel.FormatSaveGuidance(new ResultSavePresentation(ResultSaveState.Failed));

        /// <summary>The same line when the score itself is stored.</summary>
        public static readonly string RefreshHint =
            ResultScreenModel.FormatSaveGuidance(new ResultSavePresentation(ResultSaveState.Failed, Stored: true));

        // Header badge: only with a chart.
        public bool HasChart { get; init; }
        public int Tier { get; init; }
        public string DifficultyName { get; init; } = string.Empty;
        public string Level { get; init; } = string.Empty;

        // Left column.
        public string RankTexture { get; init; } = string.Empty;
        public Color RaysTint { get; init; }
        public string OutcomeTexture { get; init; } = string.Empty;
        public bool Failed { get; init; }
        public string Score { get; init; } = string.Empty;
        public bool NewRecord { get; init; }

        // Song and player.
        public string Title { get; init; } = string.Empty;
        public string Artist { get; init; } = string.Empty;
        /// <summary>Pictures to try for the jacket, best first; the placeholder follows them.</summary>
        public IReadOnlyList<string> JacketPaths { get; init; } = Array.Empty<string>();
        public string PlayerName { get; init; } = string.Empty;
        public string Rate { get; init; } = string.Empty;
        /// <summary>Empty at the default speed and pitch.</summary>
        public string PlaybackProfile { get; init; } = string.Empty;

        /// <summary>PERFECT, GREAT, GOOD, POOR and MISS, in <see cref="JudgementType"/> order.</summary>
        public IReadOnlyList<NeonJudgmentRow> Judgments { get; init; } = Array.Empty<NeonJudgmentRow>();

        // Facts.
        public string MaxCombo { get; init; } = string.Empty;
        public string Skill { get; init; } = string.Empty;
        public string Notes { get; init; } = string.Empty;

        /// <summary>Null when the player hit no note, which hides the strip.</summary>
        public NeonTimingStrip? Timing { get; init; }

        /// <summary>The first that applies; NEW RECORD only once the score is stored.</summary>
        public NeonResultNotice Notice(ResultSaveState state, bool stored = false) => state switch
        {
            ResultSaveState.Saving => NeonResultNotice.Saving,
            ResultSaveState.Failed when stored => NeonResultNotice.RefreshError,
            ResultSaveState.Failed => NeonResultNotice.SaveError,
            ResultSaveState.Saved when NewRecord => NeonResultNotice.NewRecord,
            _ => NeonResultNotice.None
        };

        public static NeonResultContent Create(ResultScreenModel model, SongChart? chart, string playerName)
        {
            var summary = model.Summary;
            var facts = NeonChartFacts.For(chart);
            bool failed = model.PlateKind == ResultPlateKind.Failed;
            return new NeonResultContent
            {
                HasChart = facts.HasChart,
                Tier = facts.Tier,
                DifficultyName = facts.Name,
                Level = facts.Level,
                RankTexture = BadgeOf(model.Rank),
                RaysTint = failed ? NeonPalette.ResultRaysPink
                    : model.Rank == SongRank.S ? NeonPalette.ResultRaysGold
                    : NeonPalette.ResultRaysBlue,
                OutcomeTexture = LetteringOf(model.PlateKind),
                Failed = failed,
                Score = Number(Math.Clamp(summary.Score, 0, 9_999_999)),
                NewRecord = model.NewRecord,
                Title = NeonText.SingleLine(model.Title),
                Artist = NeonText.SingleLine(model.Artist),
                JacketPaths = new[] { model.PreviewImagePath, TexturePath.ResultDefaultPreview }
                    .Distinct().ToArray(),
                PlayerName = NeonText.SingleLine(playerName),
                Rate = model.PlayingSkillText + "%",
                PlaybackProfile = PlaybackProfileFormatter.IsDefault(
                    summary.PlaySpeedPercent, summary.PitchSemitones)
                    ? string.Empty
                    : model.PlaybackProfileText,
                Judgments = Enum.GetValues<JudgementType>().Select(type => Row(summary, type)).ToArray(),
                MaxCombo = Number(summary.MaxCombo),
                Skill = model.GameSkillText,
                Notes = Number(summary.TotalNotes),
                Timing = TimingOf(summary)
            };
        }

        private static NeonJudgmentRow Row(PerformanceSummary summary, JudgementType type)
        {
            int count = Math.Max(0, summary.GetJudgementCount(type));
            // Shares of all notes, as on the classic screen: a failed run adds up to less than 100%.
            double share = summary.TotalNotes > 0 ? Math.Min(1.0, (double)count / summary.TotalNotes) : 0.0;
            // Not share * 100: dividing first can put a tie such as 23 of 80 just below its half.
            double percent = summary.TotalNotes > 0
                ? Math.Round(
                    Math.Min(100.0, count * 100.0 / summary.TotalNotes), 1, MidpointRounding.AwayFromZero)
                : 0.0;
            return new NeonJudgmentRow(
                type.ToString().ToUpperInvariant(), Number(count),
                percent.ToString("0.0", CultureInfo.InvariantCulture) + "%", share);
        }

        private static NeonTimingStrip? TimingOf(PerformanceSummary summary)
        {
            if (summary.AverageHitTimingMs is not double average)
                return null;

            // Hits at exactly 0 ms are neither fast nor slow, so there may be none of both.
            int hits = summary.FastCount + summary.SlowCount;
            return new NeonTimingStrip(
                Number(summary.FastCount), Number(summary.SlowCount),
                hits > 0 ? (double)summary.FastCount / hits : 0.5,
                "AVG " + InputAdjustRange.Format((int)Math.Round(average, MidpointRounding.AwayFromZero)));
        }

        private static string BadgeOf(SongRank rank) => rank switch
        {
            SongRank.SS => TexturePath.NeonResultRankSS,
            SongRank.S => TexturePath.NeonResultRankS,
            SongRank.A => TexturePath.NeonResultRankA,
            SongRank.B => TexturePath.NeonResultRankB,
            SongRank.C => TexturePath.NeonResultRankC,
            SongRank.D => TexturePath.NeonResultRankD,
            _ => TexturePath.NeonResultRankE
        };

        private static string LetteringOf(ResultPlateKind kind) => kind switch
        {
            ResultPlateKind.Excellent => TexturePath.NeonResultExcellent,
            ResultPlateKind.FullCombo => TexturePath.NeonResultFullCombo,
            ResultPlateKind.StageCleared => TexturePath.NeonResultClear,
            _ => TexturePath.NeonResultFailed
        };

        private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}
