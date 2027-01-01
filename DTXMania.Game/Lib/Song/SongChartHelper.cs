using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;
using SongChart = DTXMania.Game.Lib.Song.Entities.SongChart;

namespace DTXMania.Game.Lib.Song
{
    public static class SongChartHelper
    {
        /// <summary>
        /// Orders a song's charts into its difficulty slots: drum charts by ascending
        /// DrumLevel, then charts without a drum level; ties go by set.def slot, then
        /// file path. Scanned and cached song lists and <see cref="GetCurrentDifficultyChart"/>
        /// all use this order, so a slot's label and score belong to the chart it plays.
        /// </summary>
        internal static IOrderedEnumerable<DTXMania.Game.Lib.Song.Entities.SongChart> OrderByDifficultySlot(
            this IEnumerable<DTXMania.Game.Lib.Song.Entities.SongChart> charts) =>
            charts
                .OrderBy(chart => HasDrumLevel(chart) ? 0 : 1)
                .ThenBy(chart => chart.DrumLevel)
                .ThenBy(chart => chart.DifficultyLevel)
                .ThenBy(chart => chart.FilePath, SongPathIdentity.CanonicalComparer);

        /// <summary>
        /// The charts that fill a song's difficulty slots, in slot order. Gameplay plays
        /// only drum charts (<see cref="GetCurrentDifficultyChart"/>), so once a song has
        /// one, charts without a drum level get no slot.
        /// </summary>
        internal static List<DTXMania.Game.Lib.Song.Entities.SongChart> GetDifficultySlotCharts(
            this IEnumerable<DTXMania.Game.Lib.Song.Entities.SongChart> charts)
        {
            var ordered = charts.OrderByDifficultySlot().ToList();
            var drumCharts = ordered.Where(HasDrumLevel).ToList();
            return drumCharts.Count > 0 ? drumCharts : ordered;
        }

        private static bool HasDrumLevel(DTXMania.Game.Lib.Song.Entities.SongChart chart) =>
            chart.HasDrumChart && chart.DrumLevel > 0;

        /// <summary>
        /// The level a drum-played slot displays when the chart has no #DLEVEL:
        /// the drum level when authored, otherwise the guitar or bass level, then
        /// the legacy 50 fallback. The decimal part stays with the selected level.
        /// </summary>
        internal static (int Level, int LevelDec) GetDrumSlotLevel(
            DTXMania.Game.Lib.Song.Entities.SongChart chart)
        {
            if (chart.DrumLevel > 0)
                return (chart.DrumLevel, chart.DrumLevelDec);
            if (chart.GuitarLevel > 0)
                return (chart.GuitarLevel, chart.GuitarLevelDec);
            if (chart.BassLevel > 0)
                return (chart.BassLevel, chart.BassLevelDec);
            return (50, 0);
        }

        /// <summary>
        /// Gets the chart for the current difficulty level
        /// </summary>
        public static DTXMania.Game.Lib.Song.Entities.SongChart? GetCurrentDifficultyChart(this SongListNode? currentSong, int currentDifficulty)
        {
            // If no song is selected, return null
            if (currentSong?.DatabaseSong == null)
            {
                return null;
            }

            // Prefer the chart set the node's slots were built from: the warm
            // rebuild drops charts whose files no longer exist, which the
            // entity's navigation collection still carries.
            var allCharts = currentSong.ExistingCharts?.ToList()
                ?? currentSong.DatabaseSong.Charts?.ToList();

            if (allCharts == null || allCharts.Count == 0)
            {
                var fallbackChart = currentSong.DatabaseChart;
                return fallbackChart; // Fallback to primary chart
            }

            // Map difficulty index to chart (0=easiest, higher=harder)
            var slotCharts = SongGroupBuilder.IsOnlineListRow(currentSong)
                ? SongGroupBuilder.SlotCharts(currentSong)
                : allCharts.GetDifficultySlotCharts();
            return slotCharts[Math.Clamp(currentDifficulty, 0, slotCharts.Count - 1)];
        }

        /// <summary>
        /// Maps the song-select difficulty cursor to the score-slot index of the
        /// chart <see cref="GetCurrentDifficultyChart"/> resolves for it
        /// (HPA-732). Score slots are keyed by position in
        /// <see cref="GetDifficultySlotCharts"/>, but the cursor is not always
        /// that position: a cursor past the last slot chart clamps onto the
        /// final chart. Reading
        /// <c>Scores[cursor]</c> in those cases shows another chart's score —
        /// or none — for the chart actually played. Returns the cursor
        /// unchanged when it is outside the score-slot range or no chart
        /// resolves, preserving legacy behavior for chart-less nodes.
        /// </summary>
        internal static int ResolveEffectiveDifficultyIndex(
            this SongListNode? node,
            int difficultyCursor)
        {
            var scoreSlotCount = node?.Scores?.Length ?? 0;
            if (node == null ||
                difficultyCursor < 0 ||
                difficultyCursor >= scoreSlotCount)
            {
                return difficultyCursor;
            }

            var chart = node.GetCurrentDifficultyChart(difficultyCursor);
            var charts = (IEnumerable<SongChart>?)node.ExistingCharts
                ?? node.DatabaseSong?.Charts;
            if (chart == null || charts == null)
                return difficultyCursor;

            IReadOnlyList<SongChart> slotCharts = SongGroupBuilder.IsOnlineListRow(node)
                ? SongGroupBuilder.SlotCharts(node)
                : charts.GetDifficultySlotCharts();
            int slot = -1;
            for (int index = 0; index < slotCharts.Count; index++)
            {
                if (ReferenceEquals(slotCharts[index], chart))
                {
                    slot = index;
                    break;
                }
            }
            return slot >= 0 ? slot : difficultyCursor;
        }

        /// <summary>
        /// The next difficulty slot of a song in the given direction (1 or -1), counted
        /// from the chart it shows for the cursor and wrapping around. Counts the charts
        /// that fill the slots so a song without scores still steps (DTXCX-85). Null when
        /// the song has fewer than two charts, so there is nothing to step to.
        /// </summary>
        internal static int? StepDifficulty(this SongListNode? node, int difficultyCursor, int direction)
        {
            if (node == null)
                return null;

            var charts = SongGroupBuilder.SlotCharts(node);
            if (charts.Count < 2)
                return null;

            int slot = Math.Clamp(node.ResolveEffectiveDifficultyIndex(difficultyCursor), 0, charts.Count - 1);
            return (slot + direction + charts.Count) % charts.Count;
        }

        /// <summary>
        /// The display name a chart's difficulty slot and score carry (HPA-732):
        /// the persisted <see cref="SongChart.DifficultyLabel"/> — a recognized
        /// authored tier normalized to uppercase, a custom name preserved — or,
        /// when the chart has no label, "Level N" for a SET.def slot
        /// (<see cref="SongChart.DifficultyLevel"/> &gt; 0) and "DTX" otherwise.
        /// </summary>
        public static string GetDisplayName(SongChart? chart)
        {
            var label = chart?.DifficultyLabel?.Trim();
            if (!string.IsNullOrEmpty(label))
            {
                return TryGetDifficultyTierRow(label, out _)
                    ? label.ToUpperInvariant()
                    : label;
            }

            return chart is { DifficultyLevel: > 0 }
                ? $"Level {chart.DifficultyLevel}"
                : "DTX";
        }

        /// <summary>
        /// The tier name the performance-stage badge and result screen show for
        /// a chart: the persisted label when it names a real badge tier
        /// (uppercase), otherwise "DTX". Never derived from the song-select
        /// cursor or slot position.
        /// </summary>
        public static string GetBadgeTier(SongChart? chart)
        {
            var label = chart?.DifficultyLabel?.Trim();
            return !string.IsNullOrEmpty(label) && TryGetDifficultyTierRow(label, out _)
                ? label.ToUpperInvariant()
                : "DTX";
        }

        /// <summary>
        /// The row <paramref name="label"/> selects in the performance-stage
        /// difficulty badge atlas (7_Difficulty.png), or false when the label
        /// does not name a real tier. Case-insensitive; surrounding whitespace
        /// is ignored.
        /// </summary>
        internal static bool TryGetDifficultyTierRow(string? label, out int row)
        {
            row = 0;
            return !string.IsNullOrWhiteSpace(label) &&
                   DifficultyTierRows.TryGetValue(label.Trim(), out row);
        }

        /// <summary>
        /// Largest whole-second duration guaranteed safe for <see cref="TimeSpan.FromSeconds(double)"/>.
        /// <see cref="TimeSpan.MaxValue"/>.<see cref="TimeSpan.TotalSeconds"/> rounds past
        /// <see cref="long.MaxValue"/> ticks when rescaled inside <see cref="TimeSpan.FromSeconds(double)"/>
        /// and throws <see cref="OverflowException"/>.
        /// </summary>
        internal static readonly double MaxRepresentableDurationSeconds =
            TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond;

        /// <summary>
        /// Whether a chart duration in seconds is finite, non-negative and small
        /// enough for <see cref="TimeSpan.FromSeconds"/> to represent. The catalog
        /// persists only representable durations and the song-select TIME
        /// formatter relies on the same bound, so a malformed timing header can
        /// never produce a value that crashes display code (HPA-732).
        /// </summary>
        internal static bool IsRepresentableDurationSeconds(double durationSeconds) =>
            double.IsFinite(durationSeconds)
            && durationSeconds >= 0
            && durationSeconds <= MaxRepresentableDurationSeconds;

        /// <summary>
        /// Caps an authored difficulty label at the 50-code-unit
        /// <see cref="SongChart.DifficultyLabel"/> column limit without
        /// splitting a surrogate pair at the boundary — an emoji straddling
        /// the cut drops the whole pair instead of persisting a lone
        /// surrogate (HPA-732). Shared by the #DLABEL and SET.def #LnLABEL
        /// ingestion paths.
        /// </summary>
        public static string CapDifficultyLabel(string label)
        {
            const int maxLength = 50;
            if (label.Length <= maxLength)
                return label;

            var cut = char.IsHighSurrogate(label[maxLength - 1]) &&
                      char.IsLowSurrogate(label[maxLength])
                ? maxLength - 1
                : maxLength;
            return label[..cut];
        }

        /// <summary>
        /// Shared, case-insensitive table of authentic difficulty-tier names to
        /// their row in 7_Difficulty.png (scene 7 of Script/difficult.dtxs).
        /// Drives the badge atlas lookup, the display-name normalization and
        /// the badge tier so every surface classifies a name against the one
        /// map (HPA-732).
        /// </summary>
        private static readonly Dictionary<string, int> DifficultyTierRows =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["DTX"] = 0,
                ["DEBUT"] = 1,
                ["NOVICE"] = 2,
                ["REGULAR"] = 3,
                ["EXPERT"] = 4,
                ["MASTER"] = 5,
                ["BASIC"] = 6,
                ["ADVANCED"] = 7,
                ["EXTREME"] = 8,
                ["RAW"] = 9,
                ["RWS"] = 10,
                ["REAL"] = 11,
            };
    }
}
