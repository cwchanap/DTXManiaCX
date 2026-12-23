using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    internal enum NeonContentKind { None, Song, Folder, Back, Random }

    /// <summary>One difficulty card. <paramref name="Tier"/> (0..4) picks the card colour.</summary>
    internal readonly record struct NeonChartCard(string Name, string Level, int Tier, string Rate, bool Played);

    /// <summary>The record strip of the chart that will start.</summary>
    internal sealed record NeonRecord(string BadgePath, string BestScore, string Skill, string MaxCombo, string Clears);

    /// <summary>
    /// Plain data for the left side of the Neon song select (HPA-1107), following the
    /// rules of the NX status panel. Only a song has facts, lane counts, cards and a record.
    /// </summary>
    internal sealed record NeonSongSelectContent
    {
        private const string Dash = "—";

        public NeonContentKind Kind { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Artist { get; init; } = string.Empty;
        public bool IsBookmarked { get; init; }
        public string Bpm { get; init; } = string.Empty;
        public string Duration { get; init; } = string.Empty;
        public string Notes { get; init; } = string.Empty;
        public IReadOnlyList<int> LaneCounts { get; init; } = Array.Empty<int>();
        public IReadOnlyList<NeonChartCard> Cards { get; init; } = Array.Empty<NeonChartCard>();

        /// <summary>Index into <see cref="Cards"/> of the chart that will start, or -1 when no card shows it.</summary>
        public int SelectedCard { get; init; } = -1;

        public NeonRecord? Record { get; init; }

        /// <summary>"5 songs · 1 folder" for a folder, otherwise empty.</summary>
        public string FolderSummary { get; init; } = string.Empty;

        public static NeonSongSelectContent Create(SongListNode? node, int difficulty, int playSpeedPercent)
        {
            if (node == null)
                return new NeonSongSelectContent();

            var content = new NeonSongSelectContent { Title = node.DisplayTitle };
            return node.Type switch
            {
                NodeType.Score => WithChart(content, node, difficulty, playSpeedPercent),
                NodeType.Box => content with { Kind = NeonContentKind.Folder, FolderSummary = Summarize(node) },
                NodeType.BackBox => content with { Kind = NeonContentKind.Back },
                _ => content with { Kind = NeonContentKind.Random }
            };
        }

        /// <summary>The five card colours, by the chart's SET.def slot as in the NX grid.</summary>
        public static int TierOf(SongChart chart) => Math.Clamp(chart.DifficultyLevel - 1, 0, 4);

        private static NeonSongSelectContent WithChart(
            NeonSongSelectContent content, SongListNode node, int difficulty, int playSpeedPercent)
        {
            var chart = node.GetCurrentDifficultyChart(difficulty);
            // Song select reaches five slots only, so a sixth chart has no card.
            var charts = (node.ExistingCharts ?? node.DatabaseSong?.Charts ?? Enumerable.Empty<SongChart>())
                .GetDifficultySlotCharts()
                .Take(node.Scores.Length)
                .ToList();
            int selected = node.ResolveEffectiveDifficultyIndex(difficulty);
            var (title, artist) = NeonRowModel.MoveRecentSpeed(
                node, content.Title, node.DatabaseSong?.Artist ?? string.Empty);

            return content with
            {
                Kind = NeonContentKind.Song,
                Title = title,
                Artist = artist,
                IsBookmarked = SongBookmarkIndicator.ShouldShow(node),
                Bpm = chart is { Bpm: > 0 } ? chart.Bpm.ToString("F0", CultureInfo.InvariantCulture) : Dash,
                Duration = SongStatusPanel.FormatDuration(chart?.Duration ?? 0),
                Notes = (chart?.DrumNoteCount ?? 0).ToString("N0", CultureInfo.InvariantCulture),
                LaneCounts = chart?.DrumLaneNoteCounts ?? Array.Empty<int>(),
                Cards = charts.Select(slotChart => CardFor(slotChart, playSpeedPercent)).ToList(),
                SelectedCard = selected < charts.Count ? selected : -1,
                Record = RecordFor(SongStatusPanel.ResolveScore(node, difficulty, playSpeedPercent))
            };
        }

        private static NeonChartCard CardFor(SongChart chart, int playSpeedPercent)
        {
            var (level, levelDec) = SongChartHelper.GetDrumSlotLevel(chart);
            var score = SongStatusPanel.ResolveChartScore(chart, EInstrumentPart.DRUMS, playSpeedPercent);
            bool played =
                SongStatusPanel.ClassifyAchievementRate(score) != SongStatusPanel.AchievementRateMode.Skip;
            var rate = played
                ? Math.Clamp(score!.BestAchievementRate, 0.0, 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "%"
                : Dash;

            return new NeonChartCard(
                SongChartHelper.GetDisplayName(chart),
                ChartLevelFormatter.Format(level, levelDec),
                TierOf(chart),
                rate,
                played);
        }

        private static NeonRecord RecordFor(SongScore? score)
        {
            bool played = score?.HasBeenPlayed == true;
            return new NeonRecord(
                BadgePath(score != null && SongStatusPanel.HasRankToShow(score) ? score.BestRankGrade : null),
                score is { BestScore: > 0 } ? score.BestScore.ToString("N0", CultureInfo.InvariantCulture) : Dash,
                // A failed run keeps no skill (HPA-734), so 0 means there is none to show.
                score is { HighSkill: > 0 } ? SkillValueFormatter.Format(score.HighSkill) : Dash,
                score is { MaxCombo: > 0 } ? score.MaxCombo.ToString("N0", CultureInfo.InvariantCulture) : Dash,
                score != null && (played || score.ClearCount > 0)
                    ? score.ClearCount.ToString(CultureInfo.InvariantCulture)
                    : Dash);
        }

        private static string BadgePath(SongRank? rank) => rank switch
        {
            SongRank.SS => TexturePath.NeonRankSS,
            SongRank.S => TexturePath.NeonRankS,
            SongRank.A => TexturePath.NeonRankA,
            SongRank.B => TexturePath.NeonRankB,
            SongRank.C => TexturePath.NeonRankC,
            SongRank.D => TexturePath.NeonRankD,
            SongRank.E => TexturePath.NeonRankE,
            _ => TexturePath.NeonRankEmpty
        };

        private static string Summarize(SongListNode folder)
        {
            static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

            return Count(folder.Children.Count(child => child.Type == NodeType.Score), "song")
                + " · "
                + Count(folder.Children.Count(child => child.Type == NodeType.Box), "folder");
        }
    }
}
