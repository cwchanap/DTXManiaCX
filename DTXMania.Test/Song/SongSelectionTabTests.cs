using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage.SongSelection;
using Xunit;

namespace DTXMania.Test.Song
{
    [Trait("Category", "Unit")]
    public class SongSelectionTabTests
    {
        [Fact]
        public void AllTabs_ShouldListEveryTabInCycleOrder()
        {
            Assert.Equal(
                new[]
                {
                    SongSelectionTab.AllSongs,
                    SongSelectionTab.RecentPlays,
                    SongSelectionTab.Bookmarks,
                    SongSelectionTab.ByLevel,
                    SongSelectionTab.ByArtist,
                    SongSelectionTab.ByAuthor,
                    SongSelectionTab.LatestSongs
                },
                SongSelectionTabs.AllTabs);
            Assert.Equal(
                SongSelectionTabs.AllTabs.Take(6),
                SongSelectionTabs.TabsWithoutLatestSongs);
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
            Assert.Equal("Latest", SongSelectionTab.LatestSongs.DisplayLabel());
        }

        [Theory]
        [InlineData(SongSelectionTab.AllSongs, true)]
        [InlineData(SongSelectionTab.RecentPlays, false)]
        [InlineData(SongSelectionTab.Bookmarks, false)]
        [InlineData(SongSelectionTab.ByLevel, true)]
        [InlineData(SongSelectionTab.ByArtist, true)]
        [InlineData(SongSelectionTab.ByAuthor, true)]
        [InlineData(SongSelectionTab.LatestSongs, false)]
        public void HasFolders_ShouldBeTrueForTheTabsWithFolders(SongSelectionTab tab, bool expected)
        {
            Assert.Equal(expected, tab.HasFolders());
        }

        [Fact]
        public void DisplayLabel_ForInvalidEnumValue_FallsBackToString()
        {
            Assert.Equal("999", ((SongSelectionTab)999).DisplayLabel());
        }
    }
}
