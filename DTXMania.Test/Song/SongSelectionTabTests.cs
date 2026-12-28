using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Song;
using Xunit;

namespace DTXMania.Test.Song
{
    [Trait("Category", "Unit")]
    public class SongSelectionTabTests
    {
        [Fact]
        public void Next_CyclesThroughEveryTab_AndWraps()
        {
            Assert.Equal(SongSelectionTab.RecentPlays, SongSelectionTab.AllSongs.Next());
            Assert.Equal(SongSelectionTab.Bookmarks, SongSelectionTab.RecentPlays.Next());
            Assert.Equal(SongSelectionTab.ByLevel, SongSelectionTab.Bookmarks.Next());
            Assert.Equal(SongSelectionTab.ByArtist, SongSelectionTab.ByLevel.Next());
            Assert.Equal(SongSelectionTab.ByAuthor, SongSelectionTab.ByArtist.Next());
            Assert.Equal(SongSelectionTab.AllSongs, SongSelectionTab.ByAuthor.Next());
        }

        [Fact]
        public void DisplayLabel_ReturnsExpectedLabels()
        {
            Assert.Equal("All Songs", SongSelectionTab.AllSongs.DisplayLabel());
            Assert.Equal("Recent", SongSelectionTab.RecentPlays.DisplayLabel());
            Assert.Equal("Bookmarks", SongSelectionTab.Bookmarks.DisplayLabel());
            Assert.Equal("By Level", SongSelectionTab.ByLevel.DisplayLabel());
            Assert.Equal("By Artist", SongSelectionTab.ByArtist.DisplayLabel());
            Assert.Equal("By Author", SongSelectionTab.ByAuthor.DisplayLabel());
        }

        [Theory]
        [InlineData(SongSelectionTab.AllSongs, true)]
        [InlineData(SongSelectionTab.RecentPlays, false)]
        [InlineData(SongSelectionTab.Bookmarks, false)]
        [InlineData(SongSelectionTab.ByLevel, true)]
        [InlineData(SongSelectionTab.ByArtist, true)]
        [InlineData(SongSelectionTab.ByAuthor, true)]
        public void HasFolders_ShouldBeTrueForTheTabsWithFolders(SongSelectionTab tab, bool expected)
        {
            Assert.Equal(expected, tab.HasFolders());
        }

        // The Next() switch has no default arm by design: a future enum member that lacks an
        // explicit arm must fail loudly (SwitchExpressionException) instead of silently
        // falling through to AllSongs. This guards the exhaustive-switch contract.
        [Fact]
        public void Next_ForUnhandledEnumValue_ShouldThrow()
        {
            Assert.Throws<SwitchExpressionException>(() => ((SongSelectionTab)999).Next());
        }

        [Fact]
        public void DisplayLabel_ForInvalidEnumValue_FallsBackToString()
        {
            Assert.Equal("999", ((SongSelectionTab)999).DisplayLabel());
        }
    }
}
