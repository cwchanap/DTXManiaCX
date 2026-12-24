using System;
using System.Globalization;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>What the Neon screens show for one chart.</summary>
    internal readonly record struct NeonChartFacts(
        bool HasChart, int Tier, string Name, string Level, string Bpm, string Duration, string Notes)
    {
        private const string Dash = "—";

        /// <summary>
        /// The facts of <paramref name="chart"/>. Without one there is no tier, name or
        /// level, and the other values are the empty ones song select shows.
        /// </summary>
        public static NeonChartFacts For(SongChart? chart)
        {
            if (chart == null)
                return new(false, 0, string.Empty, string.Empty, Dash, SongStatusPanel.FormatDuration(0), "0");

            var (level, levelDec) = SongChartHelper.GetDrumSlotLevel(chart);
            return new(
                true,
                Math.Clamp(chart.DifficultyLevel - 1, 0, 4),
                SongChartHelper.GetDisplayName(chart),
                ChartLevelFormatter.Format(level, levelDec),
                chart.Bpm > 0 ? chart.Bpm.ToString("F0", CultureInfo.InvariantCulture) : Dash,
                SongStatusPanel.FormatDuration(chart.Duration),
                chart.DrumNoteCount.ToString("N0", CultureInfo.InvariantCulture));
        }
    }
}
