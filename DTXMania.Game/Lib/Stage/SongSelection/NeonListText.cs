using System.Globalization;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>What a list row says (HPA-1107). A folder, Back or Random row has a title only.</summary>
    internal readonly record struct NeonRowModel(
        string Title, string Artist, bool IsSong, bool IsBookmarked, int Tier, string Level, string Tag)
    {
        /// <summary>A song shows the chart that <paramref name="difficulty"/> would start on it.</summary>
        public static NeonRowModel From(SongListNode node, int difficulty)
        {
            if (node.Type != NodeType.Score)
                return new(SongBarRenderer.GetDisplayText(node), "", false, false, 0, "", "");

            var row = new NeonRowModel(
                SongBarRenderer.GetDisplayText(node), node.DatabaseSong?.Artist ?? "",
                true, SongBookmarkIndicator.ShouldShow(node), 0, "", "");

            var chart = node.GetCurrentDifficultyChart(difficulty);
            if (chart == null)
                return row;

            var (level, levelDec) = SongChartHelper.GetDrumSlotLevel(chart);
            var name = SongChartHelper.GetDisplayName(chart);
            return row with
            {
                Tier = NeonSongSelectContent.TierOf(chart),
                Level = ChartLevelFormatter.Format(level, levelDec),
                Tag = name[..System.Math.Min(3, name.Length)].ToUpperInvariant()
            };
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
