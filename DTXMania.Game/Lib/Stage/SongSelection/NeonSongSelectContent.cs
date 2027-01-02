using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    internal enum NeonContentKind { None, Song, Folder, Back, Random }

    /// <summary>One difficulty card. <paramref name="Tier"/> (0..4) picks the card colour.</summary>
    internal readonly record struct NeonChartCard(string Name, string Level, int Tier, string Rate, bool Played);

    /// <summary>The record strip of the chart that will start.</summary>
    internal sealed record NeonRecord(string BadgePath, string BestScore, string Skill, string MaxCombo, string Clears);

    /// <summary>One chart of a folder's song: its level in the colour of its difficulty.</summary>
    internal readonly record struct NeonFolderChip(string Level, int Tier);

    internal sealed record NeonFolderSong(string Title, string Artist, IReadOnlyList<NeonFolderChip> Charts);

    /// <summary>A folder made by <see cref="SongGroupBuilder"/>. <paramref name="First"/> is its first songs.</summary>
    internal sealed record NeonFolderContent(
        string Subtitle, int Songs, int Charts, int Cleared, IReadOnlyList<NeonFolderSong> First)
    {
        /// <summary>The folder's row, whose bar holds the jackets.</summary>
        public SongListNode? Node { get; init; }

        /// <summary>The songs that are not in <see cref="First"/>.</summary>
        public int More => Songs - First.Count;
    }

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

        /// <summary>"5 songs · 1 folder" for a library folder, otherwise empty.</summary>
        public string FolderSummary { get; init; } = string.Empty;

        /// <summary>Only for a folder made by <see cref="SongGroupBuilder"/>.</summary>
        public NeonFolderContent? Folder { get; init; }

        /// <summary>"Only charts in 7.00 – 7.49" when the open folder hides charts of the song, otherwise empty.</summary>
        public string RangeNote { get; init; } = string.Empty;

        /// <summary>The song's chart author, or the one set on this library folder itself; empty for none.</summary>
        public string Author { get; init; } = string.Empty;

        /// <summary>True for any row of the Latest songs tab (DTXCX-85).</summary>
        public bool IsLatest { get; init; }

        /// <summary>True for a Latest row that is not downloaded: cloud badge and the download strip.</summary>
        public bool IsNotDownloaded { get; init; }

        /// <summary>"11.2 MB" on a Latest row; empty otherwise.</summary>
        public string LatestSize { get; init; } = string.Empty;

        /// <summary>"2026-12-16" on a Latest row; empty otherwise.</summary>
        public string LatestPublished { get; init; } = string.Empty;

        /// <param name="openFolder">The built folder the list shows, if any.</param>
        /// <param name="author">See <see cref="Author"/>.</param>
        public static NeonSongSelectContent Create(
            SongListNode? node, int difficulty, int playSpeedPercent, SongGroupInfo? openFolder = null,
            string? author = null)
        {
            if (node == null)
                return new NeonSongSelectContent();

            var online = node.OnlineSong;
            var content = new NeonSongSelectContent
            {
                Title = node.DisplayTitle,
                Author = author ?? string.Empty,
                IsLatest = online != null,
                IsNotDownloaded = SongGroupBuilder.IsOnlineListRow(node),
                LatestSize = online == null ? string.Empty : LatestSongsText.FormatSize(online.Bytes),
                LatestPublished = online == null ? string.Empty : LatestSongsText.FormatPublished(online.Published)
            };
            return node.Type switch
            {
                NodeType.Score => WithChart(content, node, difficulty, playSpeedPercent) with
                {
                    RangeNote = RangeNoteFor(node, openFolder)
                },
                NodeType.Box when node.Group is { } group => content with
                {
                    Kind = NeonContentKind.Folder,
                    Folder = FolderFor(group, node.Children, playSpeedPercent) with { Node = node }
                },
                NodeType.Box => content with { Kind = NeonContentKind.Folder, FolderSummary = Summarize(node) },
                NodeType.BackBox => content with { Kind = NeonContentKind.Back },
                _ => content with { Kind = NeonContentKind.Random }
            };
        }

        private static NeonSongSelectContent WithChart(
            NeonSongSelectContent content, SongListNode node, int difficulty, int playSpeedPercent)
        {
            var chart = node.GetCurrentDifficultyChart(difficulty);
            var facts = NeonChartFacts.For(chart);
            // Song select reaches five slots only, so a sixth chart has no card.
            IReadOnlyList<SongChart> charts = SongGroupBuilder.IsOnlineListRow(node)
                ? SongGroupBuilder.SlotCharts(node)
                : (node.ExistingCharts ?? node.DatabaseSong?.Charts ?? Enumerable.Empty<SongChart>())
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
                IsBookmarked = !SongGroupBuilder.IsOnlineListRow(node) && SongBookmarkIndicator.ShouldShow(node),
                Bpm = facts.Bpm,
                Duration = facts.Duration,
                Notes = facts.Notes,
                LaneCounts = chart?.DrumLaneNoteCounts ?? Array.Empty<int>(),
                Cards = charts.Select(slotChart => CardFor(slotChart, playSpeedPercent)).ToList(),
                SelectedCard = selected < charts.Count ? selected : -1,
                Record = SongGroupBuilder.IsOnlineListRow(node)
                    ? null
                    : RecordFor(SongStatusPanel.ResolveScore(node, difficulty, playSpeedPercent))
            };
        }

        private static string RangeNoteFor(SongListNode song, SongGroupInfo? openFolder)
        {
            if (openFolder is not { Kind: SongGroupKind.Level } || song.ViewSource is not { } source
                || source.Slots.Count == SongGroupBuilder.SlotCharts(source.Node).Count)
            {
                return string.Empty;
            }

            return $"Only charts in {SongGroupBuilder.FormatRange(openFolder.MinLevel, openFolder.MaxLevel)}";
        }

        private static NeonFolderContent FolderFor(
            SongGroupInfo group, IReadOnlyList<SongListNode> songs, int playSpeedPercent)
        {
            var subtitle = group.Kind switch
            {
                SongGroupKind.Level => $"Drum charts from {ChartLevelFormatter.FormatHundredths(group.MinLevel)}"
                    + $" to {ChartLevelFormatter.FormatHundredths(group.MaxLevel)}",
                SongGroupKind.Artist => "Artist folder",
                SongGroupKind.Author => "Charts by this author",
                _ => throw new ArgumentOutOfRangeException(nameof(group), group.Kind, "No text for this kind of folder.")
            };
            return new NeonFolderContent(
                subtitle,
                songs.Count,
                songs.Sum(song => SongGroupBuilder.SlotCharts(song).Count),
                songs.Count(song => IsCleared(song, playSpeedPercent)),
                songs.Take(SongListDisplay.FolderJacketCount).Select(FolderSongFor).ToList());
        }

        /// <summary>
        /// Reads a level folder's entry from its library node. Copying the scores of a whole
        /// folder just to count it takes longer than a frame.
        /// </summary>
        private static bool IsCleared(SongListNode song, int playSpeedPercent) =>
            song.ViewSource is { } source
                ? source.Slots.Any(slot => SongListFilterService.ResolveScore(source.Node, slot, playSpeedPercent)
                    is { PlayCount: > 0, ClearCount: > 0 })
                : SongListFilterService.Match(song, PlayedStatus.Cleared, playSpeedPercent);

        private static NeonFolderSong FolderSongFor(SongListNode song) => new(
            song.DisplayTitle,
            song.DatabaseSong?.Artist ?? string.Empty,
            SongGroupBuilder.SlotCharts(song)
                .Select(chart => NeonChartFacts.For(chart))
                .Select(facts => new NeonFolderChip(facts.Level, facts.Tier))
                .ToList());

        private static NeonChartCard CardFor(SongChart chart, int playSpeedPercent)
        {
            var facts = NeonChartFacts.For(chart);
            var score = SongStatusPanel.ResolveChartScore(chart, EInstrumentPart.DRUMS, playSpeedPercent);
            bool played =
                SongStatusPanel.ClassifyAchievementRate(score) != SongStatusPanel.AchievementRateMode.Skip;
            var rate = played
                ? Math.Clamp(score!.BestAchievementRate, 0.0, 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "%"
                : Dash;

            return new NeonChartCard(facts.Name, facts.Level, facts.Tier, rate, played);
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
