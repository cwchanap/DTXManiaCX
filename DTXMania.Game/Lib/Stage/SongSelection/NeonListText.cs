using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// What a list row says (HPA-1107). A library folder, Back or Random row has a title only.
    /// A folder made by <see cref="SongGroupBuilder"/> has its songs' number too, and on the
    /// selected row a summary in the artist's place.
    /// </summary>
    internal readonly record struct NeonRowModel(
        string Title, string Artist, bool IsSong, bool IsBookmarked, int Tier, string Level, string Tag,
        int? FolderSongs = null, bool IsLatest = false, bool IsDownloaded = false,
        string SecondLine = "", string StateLabel = "")
    {
        /// <summary>A song shows the chart that <paramref name="difficulty"/> would start on it.</summary>
        /// <param name="brushTitle">The title is drawn in the brush font, as on the selected plate.</param>
        public static NeonRowModel From(SongListNode node, int difficulty, bool brushTitle = false)
        {
            if (node.Group is { } group)
            {
                return new(
                    node.DisplayTitle, brushTitle ? Summarize(group, node.Children) : "", false, false, 0, "", "",
                    node.Children.Count);
            }
            if (node.Type != NodeType.Score)
                return new(SongBarRenderer.GetDisplayText(node), "", false, false, 0, "", "");

            var title = SongBarRenderer.GetDisplayText(node);
            var artist = node.DatabaseSong?.Artist ?? "";
            if (brushTitle)
                (title, artist) = MoveRecentSpeed(node, title, artist);

            bool isLatest = node.OnlineSong != null;
            bool isDownloaded = isLatest && !SongGroupBuilder.IsOnlineListRow(node);
            var online = node.OnlineSong;
            var row = new NeonRowModel(
                title, artist, true,
                SongBookmarkIndicator.ShouldShow(node) && !SongGroupBuilder.IsOnlineListRow(node),
                0, "", "",
                IsLatest: isLatest,
                IsDownloaded: isDownloaded,
                SecondLine: online == null ? "" : LatestSongsText.RowSecondLine(online.Published, artist),
                StateLabel: isLatest ? LatestSongsText.StateLabel(isDownloaded) : "");

            var chart = node.GetCurrentDifficultyChart(difficulty);
            if (chart == null)
                return row;

            var facts = NeonChartFacts.For(chart);
            return row with
            {
                Tier = facts.Tier,
                Level = facts.Level,
                Tag = facts.Name[..Math.Min(3, facts.Name.Length)].ToUpperInvariant()
            };
        }

        private static string Summarize(SongGroupInfo group, IReadOnlyList<SongListNode> songs)
        {
            if (group.Kind == SongGroupKind.Level)
                return songs.Count == 1 ? "1 song" : $"{songs.Count} songs";

            var levels = songs.SelectMany(SongGroupBuilder.SlotCharts).Select(SongGroupBuilder.LevelOf).ToList();
            int min = levels.Min(), max = levels.Max();
            return min == max
                ? $"Drum level {ChartLevelFormatter.FormatHundredths(min)}"
                : $"Drum levels {SongGroupBuilder.FormatRange(min, max)}";
        }

        /// <summary>
        /// The brush font writes 1 and 0 like I and O, so where a brush title is drawn a
        /// Recent row's play speed goes before the artist instead.
        /// </summary>
        public static (string Title, string Artist) MoveRecentSpeed(SongListNode node, string title, string artist)
        {
            var (withoutSpeed, speed) = NeonRecentTitle.TakePlaySpeed(node, title);
            if (speed == null)
                return (title, artist);

            return (withoutSpeed, artist.Length == 0 ? speed : $"{speed} {artist}");
        }
    }

    /// <summary>The line above the list: what is shown, and which song of how many.</summary>
    internal readonly record struct NeonListHeading(
        bool ShowSearch, string TabName, string Filter, string Position, string Total)
    {
        public static NeonListHeading For(
            SongSelectionTab tab, int selectedIndex, int songCount, string filterSummary,
            SongListNode? openFolder)
        {
            // The list wraps, so its selected index runs past both ends.
            int position = songCount > 0 ? ((selectedIndex % songCount) + songCount) % songCount + 1 : 0;
            bool allSongs = tab == SongSelectionTab.AllSongs;
            return new(
                allSongs,
                NameFor(tab, openFolder),
                allSongs ? filterSummary : "",
                FormatCounter(position),
                " / " + FormatCounter(songCount));
        }

        /// <summary>At least two digits, with a thousands separator on every tab.</summary>
        private static string FormatCounter(int value)
        {
            var text = value.ToString("N0", CultureInfo.InvariantCulture);
            return text.Length < 2 ? "0" + text : text;
        }

        private static string NameFor(SongSelectionTab tab, SongListNode? openFolder)
        {
            var name = SongSelectionNeonLayout.Tabs.For(tab).Heading;
            return openFolder?.Group is not { } group
                ? name
                : group.Kind == SongGroupKind.Level
                    ? $"{name} › {SongGroupBuilder.FormatRange(group.MinLevel, group.MaxLevel)}"
                    : $"{name} › {openFolder.DisplayTitle.ToUpperInvariant()}";
        }
    }
}
