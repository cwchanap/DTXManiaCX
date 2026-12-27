#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Result;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>The column texts that stay the same for the whole song.</summary>
    internal sealed record NeonLanesSongTexts(
        string PlayerName, string Title, string Artist, bool HasChart, int Tier, string DifficultyName, string Level);

    /// <summary>
    /// The column texts that follow the run. <paramref name="Counts"/> is PERFECT, GREAT,
    /// GOOD, POOR and MISS, in <see cref="JudgementType"/> order; Life has no percent sign.
    /// </summary>
    internal sealed record NeonLanesFrameTexts(
        string Score, IReadOnlyList<string> Counts, string Life, string Tempo, string ScrollSpeed,
        string MaxCombo, string Fast, string Slow, string Rate, string Skill, string Elapsed, string Total);

    /// <summary>
    /// What the CX Neon gameplay columns write (DTXCX-93). The jacket, the combo (digit
    /// pictures) and the bar lengths are not texts.
    /// </summary>
    internal sealed class NeonLanesContent
    {
        private const string NoTempo = "—";

        // The values the frame texts are written from, as they are shown: while these stay
        // the same, so do the texts.
        private readonly record struct Shown(
            int Score, int Perfect, int Great, int Good, int Poor, int Miss, int Life, double? Tempo,
            int ScrollSpeed, int MaxCombo, int Fast, int Slow, double Achievement, int Elapsed, int Total);

        private readonly int _level;
        private readonly int _levelDec;
        private Shown _shown;
        private NeonLanesFrameTexts? _texts;

        public NeonLanesContent(SongListNode? node, int difficulty, ISkinTheme theme)
        {
            var chart = node?.GetCurrentDifficultyChart(difficulty);
            var facts = NeonChartFacts.For(chart);
            _level = chart?.DrumLevel ?? 0;
            _levelDec = chart?.DrumLevelDec ?? 0;
            var title = node == null ? string.Empty : NeonRecentTitle.TakePlaySpeed(node, node.DisplayTitle).Title;
            Song = new NeonLanesSongTexts(
                NeonText.SingleLine(ResultScreenRenderer.ResolvePlayerName(theme)),
                NeonText.SingleLine(title),
                NeonText.SingleLine(node?.DatabaseSong?.Artist ?? string.Empty),
                facts.HasChart, facts.Tier, facts.Name, facts.Level);
        }

        public NeonLanesSongTexts Song { get; }

        /// <summary>A bar's filled share: 0 to 1, and 0 for a value that is not a number.</summary>
        public static float Share(float value) => TabHudDisplay.Clamp01(value);

        /// <summary>
        /// The texts for the drawn frame. The same object comes back, with no string built,
        /// until a shown value changes.
        /// </summary>
        public NeonLanesFrameTexts Texts(in PerformanceFrameState frame, int scrollSpeedPercent)
        {
            int total = (int)TabHudDisplay.ToSafeSeconds(frame.TotalMs);
            var shown = new Shown(
                Math.Clamp(frame.Score, 0, 9_999_999),
                // The note states, as Results counts: the event counts miss a failing note.
                frame.StatusPerfectCount, frame.StatusGreatCount, frame.StatusGoodCount,
                frame.StatusPoorCount, frame.StatusMissCount,
                (int)MathF.Round(Share(frame.Life) * 100f),
                frame.Position?.EffectiveBpm,
                scrollSpeedPercent, frame.MaxCombo, frame.FastCount, frame.SlowCount, frame.Achievement,
                (int)Math.Min(TabHudDisplay.ToSafeSeconds(frame.ElapsedMs), total), total);
            if (_texts == null || shown != _shown)
            {
                _shown = shown;
                _texts = Write(shown);
            }
            return _texts;
        }

        private NeonLanesFrameTexts Write(in Shown shown) => new(
            shown.Score.ToString("N0", CultureInfo.InvariantCulture),
            new[] { Number(shown.Perfect), Number(shown.Great), Number(shown.Good), Number(shown.Poor), Number(shown.Miss) },
            Number(shown.Life),
            shown.Tempo is double tempo ? tempo.ToString("F0", CultureInfo.InvariantCulture) : NoTempo,
            ScrollSpeedRange.Format(shown.ScrollSpeed),
            Number(shown.MaxCombo),
            Number(shown.Fast),
            Number(shown.Slow),
            SkillValueFormatter.Format(shown.Achievement) + "%",
            SkillValueFormatter.Format(SongScore.CalculateGameSkill(shown.Achievement, _level, _levelDec)),
            SongStatusPanel.FormatDuration(shown.Elapsed),
            SongStatusPanel.FormatDuration(shown.Total));

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
