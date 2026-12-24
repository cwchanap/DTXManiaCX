using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.SongTransition;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public sealed class NeonSongTransitionContentTests
    {
        [Fact]
        public void Create_TwoChartsOfOneSong_ShouldGiveEachChartsOwnFacts()
        {
            var basic = new SongChart
            {
                FilePath = "basic.dtx",
                HasDrumChart = true,
                DrumLevel = 245,
                DifficultyLevel = 0,
                DifficultyLabel = "basic",
                Bpm = 142,
                Duration = 198,
                DrumNoteCount = 321,
                GuitarNoteCount = 99
            };
            var extreme = new SongChart
            {
                FilePath = "extreme.dtx",
                HasDrumChart = true,
                DrumLevel = 735,
                DifficultyLevel = 3,
                DifficultyLabel = "extreme",
                Bpm = 175.6,
                Duration = 222,
                DrumNoteCount = 1186
            };
            var node = Node(basic, extreme);

            var first = NeonSongTransitionContent.Create(node, 0, 100, 0);
            var second = NeonSongTransitionContent.Create(node, 1, 100, 0);

            Assert.Equal((true, 0, "BASIC", "2.45", "142", "3:18", "321"), Facts(first));
            Assert.Equal((true, 2, "EXTREME", "7.35", "176", "3:42", "1,186"), Facts(second));
            Assert.Equal("Song", first.Title);
            Assert.Equal("Artist", first.Artist);
        }

        [Fact]
        public void Create_LevelWithDecimals_ShouldKeepTheWholeLevelNextToALongDifficultyName()
        {
            var name = new string('L', 80);
            var chart = new SongChart
            {
                FilePath = "drum.dtx",
                HasDrumChart = true,
                DrumLevel = 360,
                DifficultyLevel = 1,
                DifficultyLabel = name
            };

            var content = NeonSongTransitionContent.Create(Node(chart), 0, 100, 0);

            Assert.True(content.HasChart);
            Assert.Equal(name, content.DifficultyName);
            Assert.Equal("3.60", content.Level);
        }

        [Fact]
        public void Create_ChartWithoutBpmOrArtist_ShouldShowDashAndAnEmptyArtist()
        {
            var chart = new SongChart
            {
                FilePath = "drum.dtx",
                HasDrumChart = true,
                DrumLevel = 100,
                DifficultyLabel = "basic"
            };
            var node = Node(chart);
            node.DatabaseSong!.Artist = "";

            var content = NeonSongTransitionContent.Create(node, 0, 100, 0);

            Assert.True(content.HasChart);
            Assert.Equal("—", content.Bpm);
            Assert.Equal(string.Empty, content.Artist);
        }

        [Fact]
        public void Create_SongWithoutAChart_ShouldHaveNoBadgeAndTheEmptyFacts()
        {
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                DatabaseSong = new SongEntity { Title = "Song", Artist = "Artist", Charts = new List<SongChart>() }
            };

            var content = NeonSongTransitionContent.Create(node, 0, 100, 0);

            Assert.Equal("Song", content.Title);
            Assert.Equal("Artist", content.Artist);
            Assert.False(content.HasChart);
            Assert.Equal(0, content.Tier);
            Assert.Equal(string.Empty, content.DifficultyName);
            Assert.Equal(string.Empty, content.Level);
            Assert.Equal("—", content.Bpm);
            Assert.Equal("0:00", content.Duration);
            Assert.Equal("0", content.Notes);
        }

        [Fact]
        public void Create_NoSong_ShouldBeEmptyWithoutThrowing()
        {
            var content = NeonSongTransitionContent.Create(null, 0, 100, 0);

            Assert.Equal(string.Empty, content.Title);
            Assert.Equal(string.Empty, content.Artist);
            Assert.False(content.HasChart);
            Assert.Equal(string.Empty, content.DifficultyName);
            Assert.Equal(string.Empty, content.Level);
            Assert.Equal(string.Empty, content.Bpm);
            Assert.Equal(string.Empty, content.Duration);
            Assert.Equal(string.Empty, content.Notes);
            Assert.Equal(string.Empty, content.PlaybackProfile);
        }

        [Theory]
        [InlineData("The Paradiddles [1.25x]", "The Paradiddles")]
        [InlineData("Song [1.50x]", "Song [1.50x]")]
        [InlineData("Song", "Song")]
        public void Create_RecentSong_ShouldDropOnlyItsOwnSpeedAndKeepTheArtistUnchanged(
            string title, string expectedTitle)
        {
            var chart = new SongChart
            {
                FilePath = "drum.dtx",
                HasDrumChart = true,
                DrumLevel = 100
            };
            var node = Node(chart);
            node.DatabaseSong!.Artist = "The Artist";
            node.RecentPlaySpeedPercent = 125;
            node.Title = title;

            var content = NeonSongTransitionContent.Create(node, 0, 100, 0);

            Assert.Equal(expectedTitle, content.Title);
            Assert.Equal("The Artist", content.Artist);
        }

        [Theory]
        [InlineData(100, 0, "")]
        [InlineData(125, 0, "PLAY 1.25x · PITCH 0 st")]
        [InlineData(100, 2, "PLAY 1.00x · PITCH +2 st")]
        [InlineData(75, 3, "PLAY 0.75x · PITCH +3 st")]
        public void Create_PlaybackProfile_ShouldShowOnlyOffTheDefault(
            int playSpeedPercent, int pitchSemitones, string expected)
        {
            var chart = new SongChart
            {
                FilePath = "drum.dtx",
                HasDrumChart = true,
                DrumLevel = 100
            };

            var content = NeonSongTransitionContent.Create(Node(chart), 0, playSpeedPercent, pitchSemitones);

            Assert.Equal(expected, content.PlaybackProfile);
            Assert.Equal(
                expected,
                PlaybackProfileFormatter.IsDefault(playSpeedPercent, pitchSemitones)
                    ? string.Empty
                    : PlaybackProfileFormatter.Format(playSpeedPercent, pitchSemitones));
        }

        private static (bool HasChart, int Tier, string Name, string Level, string Bpm, string Duration, string Notes)
            Facts(NeonSongTransitionContent content) => (
            content.HasChart, content.Tier, content.DifficultyName, content.Level,
            content.Bpm, content.Duration, content.Notes);

        private static SongListNode Node(params SongChart[] charts)
        {
            var song = new SongEntity { Title = "Song", Artist = "Artist", Charts = charts.ToList() };
            return new SongListNode
            {
                Type = NodeType.Score,
                Title = song.Title,
                DatabaseSong = song,
                DatabaseChart = charts[0],
                ExistingCharts = charts
            };
        }
    }
}
