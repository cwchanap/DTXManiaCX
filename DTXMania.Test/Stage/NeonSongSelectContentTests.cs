using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Test.TestData;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public sealed class NeonSongSelectContentTests
    {
        private const string Dash = "—";

        [Fact]
        [Trait("Category", "Integration")]
        public async Task Create_SetDefWithSixDrumCharts_ShouldShowFiveCardsThatCyclingVisits()
        {
            var directory = Directory.CreateTempSubdirectory("neon-content-");
            var database = Path.Combine(directory.FullName, "songs.db");
            try
            {
                // Listed out of level order; 9.00 is the sixth and no cursor reaches it.
                int[] levels = { 50, 20, 90, 35, 80, 65 };
                var setDef = new StringBuilder("#TITLE Six charts\n");
                for (int i = 0; i < levels.Length; i++)
                {
                    setDef.Append($"#L{i + 1}FILE chart{i}.dtx\n");
                    File.WriteAllText(
                        Path.Combine(directory.FullName, $"chart{i}.dtx"),
                        $"#TITLE: Six charts\n#DLEVEL: {levels[i]}\n",
                        Encoding.UTF8);
                }
                File.WriteAllText(Path.Combine(directory.FullName, "set.def"), setDef.ToString(), Encoding.UTF8);

                using var library = new SongLibrary(new SongDatabase(database));
                await library.InitializeAsync();
                await library.EnumerateAndImportSongsAsync(new[] { directory.FullName });
                var node = Assert.Single(library.RootSongs, n => n.Type == NodeType.Score);
                var display = new SongListDisplay { CurrentList = new List<SongListNode> { node } };

                var visited = new Dictionary<int, string>();
                for (int press = 0; press < 10; press++)
                {
                    var content = NeonSongSelectContent.Create(node, display.CurrentDifficulty, 100);
                    Assert.Equal(
                        new[] { "2.00", "3.50", "5.00", "6.50", "8.00" },
                        content.Cards.Select(card => card.Level));
                    var starts = node.GetCurrentDifficultyChart(display.CurrentDifficulty)!;
                    var selected = content.Cards[content.SelectedCard];
                    Assert.Equal(ChartLevelFormatter.Format(starts.DrumLevel, starts.DrumLevelDec), selected.Level);
                    visited[content.SelectedCard] = selected.Level;
                    display.CycleDifficulty();
                }

                Assert.Equal(new[] { 0, 1, 2, 3, 4 }, visited.Keys.OrderBy(index => index));
            }
            finally
            {
                SqliteTestPools.ClearForDirectory(directory.FullName);
                directory.Delete(true);
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void Create_SongWithDrumGuitarAndBassCharts_ShouldShowOnlyDrumCardsAndSelectTheChartThatStarts(int drumCount)
        {
            // SET.def slots 1, 3, 4, 5... leave a gap, and the charts arrive out of order.
            var charts = new List<SongChart>
            {
                new SongChart { FilePath = "guitar.dtx", HasGuitarChart = true, GuitarLevel = 11 },
                new SongChart { FilePath = "bass.dtx", HasBassChart = true, BassLevel = 12 }
            };
            for (int i = drumCount - 1; i >= 0; i--)
            {
                var drum = Drum(30 + 10 * i, slot: i == 0 ? 1 : i + 2);
                drum.HasGuitarChart = true;
                drum.GuitarLevel = 99;
                charts.Add(drum);
            }
            var node = Node(charts.ToArray());

            for (int cursor = 0; cursor < 5; cursor++)
            {
                var content = NeonSongSelectContent.Create(node, cursor, 100);

                Assert.Equal(
                    Enumerable.Range(0, drumCount).Select(i => ChartLevelFormatter.Format(30 + 10 * i)),
                    content.Cards.Select(card => card.Level));
                var starts = node.GetCurrentDifficultyChart(cursor)!;
                Assert.Equal(
                    ChartLevelFormatter.Format(starts.DrumLevel),
                    content.Cards[content.SelectedCard].Level);
            }
        }

        [Fact]
        public void Create_MoreThanFiveChartsAndNoDrumChart_ShouldRaiseNoCardForTheSixth()
        {
            // Without a drum chart song select starts the first chart listed, here the sixth slot.
            var charts = new[] { 6, 1, 2, 3, 4, 5 }
                .Select(slot => new SongChart
                {
                    FilePath = $"guitar{slot}.dtx",
                    HasGuitarChart = true,
                    GuitarLevel = 10 * slot,
                    DifficultyLevel = slot
                })
                .ToArray();
            var node = Node(charts);

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal(5, content.Cards.Count);
            Assert.Equal(-1, content.SelectedCard);
        }

        [Fact]
        public void Create_ChartSlots_ShouldColourCardsBySlotAndClampToTheFiveTiers()
        {
            var node = Node(
                Drum(10, slot: 0), Drum(20, slot: 2), Drum(30, slot: 3), Drum(40, slot: 5), Drum(50, slot: 9));

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal(new[] { 0, 1, 2, 4, 4 }, content.Cards.Select(card => card.Tier));
        }

        [Fact]
        public void Create_Cards_ShouldNameChartsAsSongSelectDoes()
        {
            var node = Node(Drum(10, slot: 1, label: "basic"), Drum(20, slot: 2));

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal(new[] { "BASIC", "Level 2" }, content.Cards.Select(card => card.Name));
        }

        [Theory]
        [InlineData(100, "85.50%", "4,321")]
        [InlineData(75, "70.00%", "1,000")]
        public void Create_PlayedScore_ShouldShowTheRecordOfTheActivePlaySpeed(int speed, string rate, string bestScore)
        {
            var chart = Drum(50);
            var node = Node(chart);
            AddScore(node, chart, 0, new SongScore
            {
                PlayCount = 3,
                ClearCount = 2,
                BestScore = 4321,
                BestAchievementRate = 85.5,
                HighSkill = 12.34,
                MaxCombo = 700
            });
            AddScore(node, chart, 0, new SongScore
            {
                PlaySpeedPercent = 75,
                PlayCount = 1,
                ClearCount = 1,
                BestScore = 1000,
                BestAchievementRate = 70,
                HighSkill = 5,
                MaxCombo = 80
            });

            var content = NeonSongSelectContent.Create(node, 0, speed);

            Assert.Equal(rate, Assert.Single(content.Cards).Rate);
            Assert.Equal(bestScore, content.Record!.BestScore);
            Assert.Equal(speed == 100 ? "12.34" : "5.00", content.Record.Skill);
            Assert.Equal(speed == 100 ? "700" : "80", content.Record.MaxCombo);
            Assert.Equal(speed == 100 ? "2" : "1", content.Record.Clears);
        }

        [Theory]
        [InlineData(100)]
        [InlineData(75)]
        public void Create_FailedOnlyScore_ShouldShowTheRingDashesAndNoClears(int speed)
        {
            var chart = Drum(50);
            var node = Node(chart);
            // A failed run writes no best (HPA-734): only the play count moves.
            AddScore(node, chart, 0, new SongScore { PlaySpeedPercent = speed, PlayCount = 1 });

            var content = NeonSongSelectContent.Create(node, 0, speed);

            Assert.Equal(Dash, Assert.Single(content.Cards).Rate);
            Assert.Equal(
                new NeonRecord(TexturePath.NeonRankEmpty, Dash, Dash, Dash, "0"),
                content.Record);
        }

        [Theory]
        [InlineData(100)]
        [InlineData(75)]
        public void Create_UnplayedChart_ShouldShowTheRingAndDashes(int speed)
        {
            var chart = Drum(50);
            var node = Node(chart);
            // The slot placeholder of a never played chart, and a record at another speed only.
            AddScore(node, chart, 0, new SongScore());
            AddScore(node, chart, 0, new SongScore
            {
                PlaySpeedPercent = 150,
                PlayCount = 1,
                ClearCount = 1,
                BestScore = 9,
                BestAchievementRate = 99
            });

            var content = NeonSongSelectContent.Create(node, 0, speed);

            Assert.Equal(Dash, Assert.Single(content.Cards).Rate);
            Assert.Equal(
                new NeonRecord(TexturePath.NeonRankEmpty, Dash, Dash, Dash, Dash),
                content.Record);
        }

        [Theory]
        [InlineData(false, "—", false)]
        [InlineData(true, "85.50%", true)]
        public void Create_Card_ShouldSayWhetherItsChartWasPlayed(bool played, string rate, bool expected)
        {
            var chart = Drum(50);
            var node = Node(chart);
            if (played)
                AddScore(node, chart, 0, new SongScore { PlayCount = 1, ClearCount = 1, BestAchievementRate = 85.5 });

            var card = Assert.Single(NeonSongSelectContent.Create(node, 0, 100).Cards);

            Assert.Equal((rate, expected), (card.Rate, card.Played));
        }

        [Theory]
        [InlineData("The Paradiddles", "[1.25x] The Paradiddles")]
        [InlineData("", "[1.25x]")]
        public void Create_RecentRow_ShouldMoveThePlaySpeedOutOfTheTitle(string artist, string expected)
        {
            var node = Node(Drum(10));
            node.DatabaseSong!.Artist = artist;
            node.RecentPlaySpeedPercent = 125;
            node.Title = SongSelectionTabs.FormatRecentPlayDisplayTitle(node);

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal("Song", content.Title);
            Assert.Equal(expected, content.Artist);
        }

        [Fact]
        public void Create_PerfectRate_ShouldShowHundredPercent()
        {
            var chart = Drum(50);
            var node = Node(chart);
            AddScore(node, chart, 0, new SongScore { PlayCount = 1, ClearCount = 1, BestAchievementRate = 100 });

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal("100.00%", Assert.Single(content.Cards).Rate);
        }

        [Theory]
        [InlineData(96, TexturePath.NeonRankSS)]
        [InlineData(85, TexturePath.NeonRankS)]
        [InlineData(75, TexturePath.NeonRankA)]
        [InlineData(65, TexturePath.NeonRankB)]
        [InlineData(55, TexturePath.NeonRankC)]
        [InlineData(48, TexturePath.NeonRankD)]
        [InlineData(10, TexturePath.NeonRankE)]
        public void Create_RankedScore_ShouldShowThatRanksBadge(double rate, string expected)
        {
            var chart = Drum(50);
            var node = Node(chart);
            AddScore(node, chart, 0, new SongScore { PlayCount = 1, ClearCount = 1, BestAchievementRate = rate });

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal(expected, content.Record!.BadgePath);
        }

        [Fact]
        public void Create_Song_ShouldShowTitleArtistBookmarkAndTheFactsOfTheSelectedChart()
        {
            var easy = Drum(10);
            easy.Bpm = 120;
            easy.Duration = 61;
            easy.DrumNoteCount = 100;
            var hard = Drum(20);
            hard.Bpm = 175.6;
            hard.Duration = 222;
            hard.DrumNoteCount = 1186;
            hard.GuitarNoteCount = 50; // drum notes only
            hard.DrumLaneNoteCounts = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
            var node = Node(easy, hard);
            node.DatabaseSong!.IsBookmarked = true;

            var content = NeonSongSelectContent.Create(node, 1, 100);

            Assert.Equal(NeonContentKind.Song, content.Kind);
            Assert.Equal("Song", content.Title);
            Assert.Equal("Artist", content.Artist);
            Assert.True(content.IsBookmarked);
            Assert.Equal("176", content.Bpm);
            Assert.Equal("3:42", content.Duration);
            Assert.Equal("1,186", content.Notes);
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, content.LaneCounts);
            Assert.Equal(1, content.SelectedCard);
        }

        [Fact]
        public void Create_ChartWithoutBpmOrArtist_ShouldShowDashAndNoArtist()
        {
            var node = Node(Drum(10));
            node.DatabaseSong!.Artist = "";

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal(Dash, content.Bpm);
            Assert.Equal(string.Empty, content.Artist);
            Assert.False(content.IsBookmarked);
        }

        [Theory]
        [InlineData(1, 0, "1 song · 0 folders")]
        [InlineData(0, 1, "0 songs · 1 folder")]
        [InlineData(3, 2, "3 songs · 2 folders")]
        public void Create_Folder_ShouldCountItsSongsAndFoldersWithoutBackAndRandomRows(
            int songs, int folders, string expected)
        {
            var box = SongListNode.CreateBoxNode("Folder", "/folder");
            box.AddChild(SongListNode.CreateBackNode(box));
            box.AddChild(SongListNode.CreateRandomNode());
            for (int i = 0; i < songs; i++)
                box.AddChild(new SongListNode { Type = NodeType.Score });
            for (int i = 0; i < folders; i++)
                box.AddChild(SongListNode.CreateBoxNode("Sub", "/folder/sub"));

            var content = NeonSongSelectContent.Create(box, 0, 100);

            Assert.Equal(NeonContentKind.Folder, content.Kind);
            Assert.Equal("Folder", content.Title);
            Assert.Equal(expected, content.FolderSummary);
            AssertNoChartParts(content);
        }

        [Theory]
        [InlineData(NodeType.BackBox, ".. (Back)")]
        [InlineData(NodeType.Random, "Random Select")]
        public void Create_BackOrRandomRow_ShouldShowTitleOnly(NodeType type, string title)
        {
            var node = type == NodeType.Random
                ? SongListNode.CreateRandomNode()
                : SongListNode.CreateBackNode(SongListNode.CreateBoxNode("Folder", "/folder"));

            var content = NeonSongSelectContent.Create(node, 0, 100);

            Assert.Equal(type == NodeType.Random ? NeonContentKind.Random : NeonContentKind.Back, content.Kind);
            Assert.Equal(title, content.Title);
            Assert.Equal(string.Empty, content.FolderSummary);
            AssertNoChartParts(content);
        }

        [Fact]
        public void Create_NoSelection_ShouldBeEmpty()
        {
            var content = NeonSongSelectContent.Create(null, 0, 100);

            Assert.Equal(NeonContentKind.None, content.Kind);
            Assert.Equal(string.Empty, content.Title);
            AssertNoChartParts(content);
        }

        private static void AssertNoChartParts(NeonSongSelectContent content)
        {
            Assert.Empty(content.Cards);
            Assert.Empty(content.LaneCounts);
            Assert.Equal(-1, content.SelectedCard);
            Assert.Null(content.Record);
            Assert.False(content.IsBookmarked);
        }

        private static SongChart Drum(int level, int slot = 0, string label = "") => new()
        {
            FilePath = $"drum{level}.dtx",
            HasDrumChart = true,
            DrumLevel = level,
            DifficultyLevel = slot,
            DifficultyLabel = label
        };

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

        /// <summary>Stores a drum score where the game does: on the chart and on the node's slot.</summary>
        private static void AddScore(SongListNode node, SongChart chart, int slot, SongScore score)
        {
            score.Instrument = EInstrumentPart.DRUMS;
            chart.Scores.Add(score);
            node.SetScoreVariant(slot, score.PlaySpeedPercent, score);
        }
    }
}
