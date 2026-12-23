using System;
using System.Globalization;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>What a list row says (HPA-1107). A folder, Back or Random row has a title only.</summary>
    internal readonly record struct NeonRowModel(
        string Title, string Artist, bool IsSong, bool IsBookmarked, int Tier, string Level, string Tag)
    {
        /// <summary>A song shows the chart that <paramref name="difficulty"/> would start on it.</summary>
        /// <param name="brushTitle">The title is drawn in the brush font, as on the selected plate.</param>
        public static NeonRowModel From(SongListNode node, int difficulty, bool brushTitle = false)
        {
            if (node.Type != NodeType.Score)
                return new(SongBarRenderer.GetDisplayText(node), "", false, false, 0, "", "");

            var title = SongBarRenderer.GetDisplayText(node);
            var artist = node.DatabaseSong?.Artist ?? "";
            if (brushTitle)
                (title, artist) = MoveRecentSpeed(node, title, artist);

            var row = new NeonRowModel(
                title, artist, true, SongBookmarkIndicator.ShouldShow(node), 0, "", "");

            var chart = node.GetCurrentDifficultyChart(difficulty);
            if (chart == null)
                return row;

            var (level, levelDec) = SongChartHelper.GetDrumSlotLevel(chart);
            var name = SongChartHelper.GetDisplayName(chart);
            return row with
            {
                Tier = NeonSongSelectContent.TierOf(chart),
                Level = ChartLevelFormatter.Format(level, levelDec),
                Tag = name[..Math.Min(3, name.Length)].ToUpperInvariant()
            };
        }

        /// <summary>
        /// The brush font writes 1 and 0 like I and O, so where a brush title is drawn a
        /// Recent row's play speed goes before the artist instead.
        /// </summary>
        public static (string Title, string Artist) MoveRecentSpeed(SongListNode node, string title, string artist)
        {
            if (node.RecentPlaySpeedPercent is not { } percent)
                return (title, artist);

            var speed = $"[{PlaySpeedRange.Format(percent)}]";
            if (!title.EndsWith(" " + speed, StringComparison.Ordinal))
                return (title, artist);

            return (title[..^(speed.Length + 1)], artist.Length == 0 ? speed : $"{speed} {artist}");
        }
    }

    /// <summary>The line above the list: what is shown, and which song of how many.</summary>
    internal readonly record struct NeonListHeading(
        bool ShowSearch, string TabName, string Filter, string Position, string Total)
    {
        public static NeonListHeading For(
            SongSelectionTab tab, int selectedIndex, int songCount, string filterSummary)
        {
            // The list wraps, so its selected index runs past both ends.
            int position = songCount > 0 ? ((selectedIndex % songCount) + songCount) % songCount + 1 : 0;
            bool allSongs = tab == SongSelectionTab.AllSongs;
            return new(
                allSongs,
                tab switch
                {
                    SongSelectionTab.RecentPlays => "RECENTLY PLAYED",
                    SongSelectionTab.Bookmarks => "SAVED SONGS",
                    _ => ""
                },
                allSongs ? filterSummary : "",
                position.ToString("00", CultureInfo.InvariantCulture),
                " / " + songCount.ToString("00", CultureInfo.InvariantCulture));
        }
    }
}
