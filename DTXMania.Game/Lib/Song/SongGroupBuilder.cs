using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Builds the By level, By artist and By author folders of song select from the loaded library.
    /// Works in memory only and leaves the library's own nodes unchanged.
    /// </summary>
    internal static class SongGroupBuilder
    {
        internal const string UnknownArtist = "Unknown Artist";
        internal const string NoAuthor = "No author";

        /// <summary>The folder ranges in hundredths, low to high, both ends included.</summary>
        internal static readonly IReadOnlyList<(int Min, int Max)> LevelRanges = CreateLevelRanges();

        /// <summary>
        /// One folder for each level range that has a chart. A song is in every folder that
        /// has one of its charts, as a view that holds only those charts.
        /// </summary>
        internal static List<SongListNode> BuildLevelFolders(IEnumerable<SongListNode> rootNodes)
        {
            var folders = LevelRanges
                .Select(_ => new List<(SongListNode View, int LowestLevel)>())
                .ToList();

            foreach (var song in CollectSongs(rootNodes))
            {
                var charts = SlotCharts(song);
                var levels = charts.Select(LevelOf).ToList();
                var ranges = levels.ConvertAll(RangeIndexOf);
                foreach (int range in ranges.Distinct())
                {
                    var slots = Enumerable.Range(0, charts.Count).Where(slot => ranges[slot] == range).ToArray();
                    folders[range].Add((CreateView(song, charts, slots), slots.Min(slot => levels[slot])));
                }
            }

            return folders
                .Select((songs, index) => (Songs: songs, Range: LevelRanges[index]))
                .Where(folder => folder.Songs.Count > 0)
                .Select(folder => CreateFolder(
                    $"Level {FormatRange(folder.Range.Min, folder.Range.Max)}",
                    new SongGroupInfo(
                        SongGroupKind.Level,
                        "level:" + folder.Range.Min.ToString(CultureInfo.InvariantCulture),
                        folder.Range.Min,
                        folder.Range.Max),
                    // The songs come in title order and OrderBy keeps it for equal levels.
                    folder.Songs.OrderBy(song => song.LowestLevel).Select(song => song.View)))
                .ToList();
        }

        /// <summary>
        /// One folder for each artist, with the library's own nodes. Names that differ only in
        /// case or outer spaces are one artist; songs without a name come last.
        /// </summary>
        internal static List<SongListNode> BuildArtistFolders(IEnumerable<SongListNode> rootNodes)
        {
            return CollectSongs(rootNodes)
                .GroupBy(ArtistOf, StringComparer.OrdinalIgnoreCase)
                .OrderBy(artist => IsUnknown(artist.Key))
                .ThenBy(artist => artist.Key, StringComparer.OrdinalIgnoreCase)
                .Select(artist => CreateFolder(
                    IsUnknown(artist.Key) ? UnknownArtist : artist.Key,
                    new SongGroupInfo(SongGroupKind.Artist, "artist:" + artist.Key.ToUpperInvariant()),
                    artist))
                .ToList();
        }

        /// <summary>
        /// One folder for each chart author, with the library's own nodes. Names that differ
        /// only in case are one author; songs without an author come last.
        /// </summary>
        internal static List<SongListNode> BuildAuthorFolders(
            IEnumerable<SongListNode> rootNodes, SongAuthors authors)
        {
            return CollectSongs(rootNodes)
                .GroupBy(authors.Of, StringComparer.OrdinalIgnoreCase)
                .OrderBy(author => author.Key.Length == 0)
                .ThenBy(author => author.Key, StringComparer.OrdinalIgnoreCase)
                .Select(author => CreateFolder(
                    author.Key.Length == 0 ? NoAuthor : author.Key,
                    new SongGroupInfo(SongGroupKind.Author, AuthorKey(author.Key)),
                    author))
                .ToList();
        }

        /// <summary>
        /// The <see cref="SongGroupInfo.Key"/> of an author's folder. An empty name is the
        /// "No author" folder, which an author of that name does not share.
        /// </summary>
        internal static string AuthorKey(string name) =>
            name.Length == 0 ? "no-author" : "author:" + name.ToUpperInvariant();

        /// <summary>
        /// The drum level of a chart in hundredths, as the game shows it: a chart without a
        /// drum level has the substitute of <see cref="SongChartHelper.GetDrumSlotLevel"/>.
        /// </summary>
        internal static int LevelOf(SongChart chart)
        {
            var (level, levelDec) = SongChartHelper.GetDrumSlotLevel(chart);
            return ChartLevelFormatter.ToHundredths(level, levelDec);
        }

        /// <summary>
        /// True for a Latest songs row that is not downloaded: its charts are the list's
        /// own, in list order and whatever their level. A downloaded row has a
        /// <see cref="SongListNode.ViewSource"/> and uses the local song's charts.
        /// </summary>
        internal static bool IsOnlineListRow(SongListNode? song) =>
            song is { OnlineSong: not null, ViewSource: null };

        /// <summary>The charts song select offers for the song, in slot order.</summary>
        internal static IReadOnlyList<SongChart> SlotCharts(SongListNode song)
        {
            // A level folder's entry and a downloaded row were made from slot charts.
            if (song is { ViewSource: not null, ExistingCharts: { } slotCharts })
                return slotCharts;
            // A not-downloaded list row keeps every list chart.
            if (IsOnlineListRow(song))
                return AllSlotCharts(song);

            return AllSlotCharts(song).Take(song.Scores?.Length ?? 5).ToList();
        }

        /// <summary>
        /// The song's charts in slot order, also those beyond its last slot. The online
        /// list's charts stay in list order.
        /// </summary>
        internal static IReadOnlyList<SongChart> AllSlotCharts(SongListNode song)
        {
            return IsOnlineListRow(song)
                ? song.OfferedCharts.ToList()
                : song.OfferedCharts.GetDifficultySlotCharts();
        }

        internal static string FormatRange(int min, int max) =>
            $"{ChartLevelFormatter.FormatHundredths(min)} – {ChartLevelFormatter.FormatHundredths(max)}";

        /// <summary>
        /// Copies the scores of a level folder's entry from its library node, before the first
        /// use and again when that node has new ones: a save that finishes late updates only the
        /// library's node. Building the folders leaves this out, as it would double their time.
        /// Does nothing for other nodes.
        /// </summary>
        internal static void RenewScores(SongListNode? node)
        {
            if (node?.ViewSource is not { } source
                || ReferenceEquals(source.CopiedScores, source.Node.ScoreVariants))
            {
                return;
            }

            var published = source.Node.ScoreVariants;
            var scores = new List<KeyValuePair<ScoreVariantKey, SongScore>>();
            for (int slot = 0; slot < source.Slots.Count; slot++)
            {
                int sourceSlot = source.Slots[slot];
                foreach (var (key, score) in published)
                {
                    if (key.DifficultyIndex == sourceSlot)
                        scores.Add(new(new ScoreVariantKey(slot, key.PlaySpeedPercent), score));
                }

                // A slot needs a normal-speed entry to count as a difficulty. Nodes whose
                // score array was filled directly have it only there.
                if (!published.ContainsKey(new ScoreVariantKey(sourceSlot, PlaySpeedRange.Default))
                    && source.Node.Scores[sourceSlot] is { } unpublished)
                {
                    scores.Add(new(new ScoreVariantKey(slot, PlaySpeedRange.Default), unpublished));
                }
            }

            node.PublishScoreVariants(scores);
            source.CopiedScores = published;
        }

        private static List<(int Min, int Max)> CreateLevelRanges()
        {
            var ranges = new List<(int, int)> { (0, 299), (300, 399), (400, 499) };
            void AddSteps(int from, int to, int step)
            {
                for (int min = from; min < to; min += step)
                    ranges.Add((min, min + step - 1));
            }

            AddSteps(500, 800, 50);
            AddSteps(800, 900, 20);
            AddSteps(900, 1000, 10);
            return ranges;
        }

        // Levels above the last range belong to it, so 10.00 is in 9.90 – 9.99.
        private static int RangeIndexOf(int level)
        {
            int index = LevelRanges.Count - 1;
            while (index > 0 && level < LevelRanges[index].Min)
                index--;
            return index;
        }

        /// <summary>Every song below the nodes once, in title order. Songs without charts are left out.</summary>
        internal static List<SongListNode> CollectSongs(IEnumerable<SongListNode> rootNodes)
        {
            var songs = new List<SongListNode>();
            var seen = new HashSet<object>();

            void Visit(IEnumerable<SongListNode> nodes)
            {
                foreach (var node in nodes)
                {
                    if (node.Type == NodeType.Box)
                        Visit(node.Children);
                    else if (node.Type == NodeType.Score && seen.Add(SongKey(node)) && SlotCharts(node).Count > 0)
                        songs.Add(node);
                }
            }

            Visit(rootNodes);
            songs.Sort(SongHierarchyBuilder.CompareSiblings);
            return songs;
        }

        private static object SongKey(SongListNode node)
        {
            int id = node.DatabaseSongId ?? node.DatabaseSong?.Id ?? 0;
            return id > 0 ? id : (object?)node.DatabaseSong ?? node;
        }

        private static string ArtistOf(SongListNode song)
        {
            var artist = song.DatabaseSong?.Artist?.Trim();
            return string.IsNullOrEmpty(artist) ? UnknownArtist : artist;
        }

        private static bool IsUnknown(string artist) =>
            string.Equals(artist, UnknownArtist, StringComparison.OrdinalIgnoreCase);

        private static SongListNode CreateFolder(
            string title, SongGroupInfo group, IEnumerable<SongListNode> songs) => new()
            {
                Type = NodeType.Box,
                Title = title,
                BreadcrumbPath = title,
                Group = group,
                // Not AddChild: it would move the library's nodes out of their own folders.
                Children = songs.ToList()
            };

        /// <summary>
        /// A view of a library node showing only <paramref name="slots"/> of its chart set.
        /// Shared by the By level folders and the Latest songs tab's downloaded rows.
        /// </summary>
        internal static SongListNode CreateView(
            SongListNode song, IReadOnlyList<SongChart> charts, IReadOnlyList<int> slots)
        {
            var view = new SongListNode
            {
                Type = NodeType.Score,
                Title = song.Title,
                Genre = song.Genre,
                TextColor = song.TextColor,
                BreadcrumbPath = song.BreadcrumbPath,
                SkinPath = song.SkinPath,
                DirectoryPath = song.DirectoryPath,
                DatabaseSong = song.DatabaseSong,
                DatabaseSongId = song.DatabaseSongId,
                // Jacket and preview sound come from this one, as on All Songs. The chart to
                // play comes from ExistingCharts.
                DatabaseChart = song.DatabaseChart,
                ExistingCharts = slots.Select(slot => charts[slot]).ToArray(),
                ViewSource = new SongViewSource(song, slots)
            };
            for (int slot = 0; slot < slots.Count; slot++)
                view.DifficultyLabels[slot] = song.DifficultyLabels[slots[slot]];
            return view;
        }
    }
}
