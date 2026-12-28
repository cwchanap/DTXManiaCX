namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Identifies which tab is active in the Song Selection stage.
    /// The cycle order is an explicit map in <see cref="SongSelectionTabExtensions.Next"/>,
    /// not driven by declaration order; add new arms there when extending this enum.
    /// </summary>
    public enum SongSelectionTab
    {
        AllSongs = 0,
        RecentPlays = 1,
        Bookmarks = 2,
        ByLevel = 3,
        ByArtist = 4,
        ByAuthor = 5
    }

    public static class SongSelectionTabExtensions
    {
        /// <summary>Cycles to the next tab, wrapping back to the first.</summary>
        public static SongSelectionTab Next(this SongSelectionTab tab)
        {
            // No default arm: a future enum value must add an explicit arm here so the
            // switch stays exhaustive instead of silently falling through to AllSongs.
            return tab switch
            {
                SongSelectionTab.AllSongs => SongSelectionTab.RecentPlays,
                SongSelectionTab.RecentPlays => SongSelectionTab.Bookmarks,
                SongSelectionTab.Bookmarks => SongSelectionTab.ByLevel,
                SongSelectionTab.ByLevel => SongSelectionTab.ByArtist,
                SongSelectionTab.ByArtist => SongSelectionTab.ByAuthor,
                SongSelectionTab.ByAuthor => SongSelectionTab.AllSongs,
            };
        }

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
                _ => tab.ToString()
            };
        }
    }
}
