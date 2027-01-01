namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Identifies which tab is active in the Song Selection stage. Which tabs are
    /// available now (all but <see cref="LatestSongs"/> without a library list) and
    /// their cycle order belong to <see cref="Stage.SongSelection.SongSelectionTabs"/>.
    /// </summary>
    public enum SongSelectionTab
    {
        AllSongs = 0,
        RecentPlays = 1,
        Bookmarks = 2,
        ByLevel = 3,
        ByArtist = 4,
        ByAuthor = 5,
        LatestSongs = 6
    }

    public static class SongSelectionTabExtensions
    {
        /// <summary>True for the tabs whose list has folders to open; the others are flat.</summary>
        public static bool HasFolders(this SongSelectionTab tab) =>
            tab is SongSelectionTab.AllSongs or SongSelectionTab.ByLevel or SongSelectionTab.ByArtist
                or SongSelectionTab.ByAuthor;

        /// <summary>Human-readable label shown on the tab bar.</summary>
        public static string DisplayLabel(this SongSelectionTab tab)
        {
            return tab switch
            {
                SongSelectionTab.AllSongs => "All Songs",
                SongSelectionTab.RecentPlays => "Recent",
                SongSelectionTab.Bookmarks => "Bookmarks",
                SongSelectionTab.ByLevel => "By Level",
                SongSelectionTab.ByArtist => "By Artist",
                SongSelectionTab.ByAuthor => "By Author",
                SongSelectionTab.LatestSongs => "Latest",
                _ => tab.ToString()
            };
        }
    }
}
