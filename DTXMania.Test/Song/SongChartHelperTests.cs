using System.Collections.Generic;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using Xunit;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// Tests for the SongChartHelper extension methods
    /// </summary>
    [Trait("Category", "Unit")]
    public class SongChartHelperTests
    {
        #region Null/Empty Handling

        [Fact]
        public void GetCurrentDifficultyChart_NullNode_ShouldReturnNull()
        {
            SongListNode? node = null;
            var result = node.GetCurrentDifficultyChart(0);
            Assert.Null(result);
        }

        [Fact]
        public void GetCurrentDifficultyChart_NullDatabaseSong_ShouldReturnNull()
        {
            var node = new SongListNode { DatabaseSong = null };
            var result = node.GetCurrentDifficultyChart(0);
            Assert.Null(result);
        }

        [Fact]
        public void GetCurrentDifficultyChart_SongWithNullCharts_ShouldReturnDatabaseChart()
        {
            var chart = new SongChart { FilePath = "/test/song.dtx" };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = null
            };
            var node = new SongListNode
            {
                DatabaseSong = song,
                DatabaseChart = chart
            };

            var result = node.GetCurrentDifficultyChart(0);
            Assert.Equal(chart, result);
        }

        [Fact]
        public void GetCurrentDifficultyChart_SongWithEmptyCharts_ShouldReturnDatabaseChart()
        {
            var chart = new SongChart { FilePath = "/test/song.dtx" };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart>()
            };
            var node = new SongListNode
            {
                DatabaseSong = song,
                DatabaseChart = chart
            };

            var result = node.GetCurrentDifficultyChart(0);
            Assert.Equal(chart, result);
        }

        #endregion

        #region Single Chart

        [Fact]
        public void GetCurrentDifficultyChart_SingleChart_ShouldReturnThatChart()
        {
            var chart = new SongChart { FilePath = "/test/song.dtx", DrumLevel = 50, HasDrumChart = true };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { chart }
            };
            var node = new SongListNode { DatabaseSong = song };

            var result = node.GetCurrentDifficultyChart(0);
            Assert.Equal(chart, result);
        }

        #endregion

        #region Multiple Charts - Drum Level Selection

        [Fact]
        public void GetCurrentDifficultyChart_MultipleCharts_DifficultyZero_ShouldReturnEasiestDrum()
        {
            var easyChart = new SongChart { FilePath = "/easy.dtx", DrumLevel = 30, HasDrumChart = true };
            var hardChart = new SongChart { FilePath = "/hard.dtx", DrumLevel = 90, HasDrumChart = true };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { hardChart, easyChart } // unordered
            };
            var node = new SongListNode { DatabaseSong = song };

            var result = node.GetCurrentDifficultyChart(0);
            Assert.Equal(easyChart, result);
        }

        [Fact]
        public void GetCurrentDifficultyChart_MultipleCharts_HighestDifficulty_ShouldReturnHardestDrum()
        {
            var easyChart = new SongChart { FilePath = "/easy.dtx", DrumLevel = 30, HasDrumChart = true };
            var hardChart = new SongChart { FilePath = "/hard.dtx", DrumLevel = 90, HasDrumChart = true };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { easyChart, hardChart }
            };
            var node = new SongListNode { DatabaseSong = song };

            var result = node.GetCurrentDifficultyChart(10); // clamps to max
            Assert.Equal(hardChart, result);
        }

        [Fact]
        public void GetCurrentDifficultyChart_MultipleCharts_DifficultyClamps_ShouldNotExceedBounds()
        {
            var chart1 = new SongChart { FilePath = "/1.dtx", DrumLevel = 30, HasDrumChart = true };
            var chart2 = new SongChart { FilePath = "/2.dtx", DrumLevel = 60, HasDrumChart = true };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { chart1, chart2 }
            };
            var node = new SongListNode { DatabaseSong = song };

            // Difficulty of 999 should clamp to last available chart
            var result = node.GetCurrentDifficultyChart(999);
            Assert.Equal(chart2, result);
        }

        [Fact]
        public void GetCurrentDifficultyChart_NoDrumCharts_ShouldFallbackToFirstChart()
        {
            var guitarOnly = new SongChart { FilePath = "/guitar.dtx", GuitarLevel = 80, HasDrumChart = false, DrumLevel = 0 };
            var anotherGuitar = new SongChart { FilePath = "/guitar2.dtx", GuitarLevel = 50, HasDrumChart = false, DrumLevel = 0 };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Guitar Song",
                Charts = new List<SongChart> { guitarOnly, anotherGuitar }
            };
            var node = new SongListNode { DatabaseSong = song };

            var result = node.GetCurrentDifficultyChart(0);
            Assert.Equal(guitarOnly, result); // First chart fallback
        }

        [Fact]
        public void GetCurrentDifficultyChart_ChartWithZeroDrumLevel_ShouldNotBeIncluded()
        {
            var noDrums = new SongChart { FilePath = "/nodrum.dtx", DrumLevel = 0, HasDrumChart = true };
            var withDrums = new SongChart { FilePath = "/drum.dtx", DrumLevel = 50, HasDrumChart = true };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { noDrums, withDrums }
            };
            var node = new SongListNode { DatabaseSong = song };

            var result = node.GetCurrentDifficultyChart(0);
            Assert.Equal(withDrums, result);
        }

        #endregion

        #region Filtered chart set

        [Fact]
        public void GetCurrentDifficultyChart_NodeCarriesFilteredCharts_ShouldSelectOnlyFromThem()
        {
            // The warm rebuild drops charts whose files no longer exist into
            // ExistingCharts while DatabaseSong.Charts still carries every
            // persisted row: selection must not reach the missing chart.
            var missing = new SongChart { FilePath = "/gone/bas.dtx", DrumLevel = 30, HasDrumChart = true };
            var existing = new SongChart { FilePath = "/ok/adv.dtx", DrumLevel = 70, HasDrumChart = true };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { missing, existing }
            };
            var node = new SongListNode
            {
                DatabaseSong = song,
                ExistingCharts = new[] { existing }
            };

            Assert.Equal(existing, node.GetCurrentDifficultyChart(0));
        }

        #endregion

        #region Difficulty labels (HPA-732)

        [Fact]
        public void GetDisplayName_NullChart_ShouldReturnDtx()
        {
            Assert.Equal("DTX", SongChartHelper.GetDisplayName(null));
        }

        [Fact]
        public void GetDisplayName_UnlabeledStandaloneChart_ShouldReturnDtx()
        {
            var chart = new SongChart { DifficultyLabel = "", DifficultyLevel = 0 };

            Assert.Equal("DTX", SongChartHelper.GetDisplayName(chart));
        }

        [Fact]
        public void GetDisplayName_WhitespaceLabel_ShouldFallThroughToSlotPolicy()
        {
            var standalone = new SongChart { DifficultyLabel = "   ", DifficultyLevel = 0 };
            var setDefSlot = new SongChart { DifficultyLabel = "  ", DifficultyLevel = 3 };

            Assert.Equal("DTX", SongChartHelper.GetDisplayName(standalone));
            Assert.Equal("Level 3", SongChartHelper.GetDisplayName(setDefSlot));
        }

        [Fact]
        public void GetDisplayName_AuthoredTierLabel_ShouldNormalizeToUppercase()
        {
            var lower = new SongChart { DifficultyLabel = "basic" };
            var mixed = new SongChart { DifficultyLabel = " Advanced " };

            Assert.Equal("BASIC", SongChartHelper.GetDisplayName(lower));
            Assert.Equal("ADVANCED", SongChartHelper.GetDisplayName(mixed));
        }

        [Fact]
        public void GetDisplayName_CustomLabel_ShouldPreserveAuthoredSpelling()
        {
            var chart = new SongChart { DifficultyLabel = "Futsuu Mode" };

            Assert.Equal("Futsuu Mode", SongChartHelper.GetDisplayName(chart));
        }

        [Fact]
        public void GetDisplayName_SetDefSlotWithoutLabel_ShouldReturnLevelN()
        {
            // Level N survives only for actual SET.def rows (DifficultyLevel > 0).
            var chart = new SongChart { DifficultyLabel = "", DifficultyLevel = 4 };

            Assert.Equal("Level 4", SongChartHelper.GetDisplayName(chart));
        }

        [Fact]
        public void GetDisplayName_AuthoredLabel_ShouldBeatSetDefSlotLevel()
        {
            var chart = new SongChart { DifficultyLabel = "EXTREME", DifficultyLevel = 2 };

            Assert.Equal("EXTREME", SongChartHelper.GetDisplayName(chart));
        }

        [Fact]
        public void GetBadgeTier_RecognizedLabel_ShouldReturnUppercaseTier()
        {
            var lower = new SongChart { DifficultyLabel = "expert" };
            var padded = new SongChart { DifficultyLabel = "  MASTER  " };

            Assert.Equal("EXPERT", SongChartHelper.GetBadgeTier(lower));
            Assert.Equal("MASTER", SongChartHelper.GetBadgeTier(padded));
        }

        [Fact]
        public void GetBadgeTier_CustomOrAbsentLabel_ShouldReturnDtx()
        {
            var custom = new SongChart { DifficultyLabel = "Futsuu Mode" };
            var levelSlot = new SongChart { DifficultyLabel = "", DifficultyLevel = 3 };
            var empty = new SongChart { DifficultyLabel = "" };

            Assert.Equal("DTX", SongChartHelper.GetBadgeTier(custom));
            Assert.Equal("DTX", SongChartHelper.GetBadgeTier(levelSlot));
            Assert.Equal("DTX", SongChartHelper.GetBadgeTier(empty));
            Assert.Equal("DTX", SongChartHelper.GetBadgeTier(null));
        }

        [Theory]
        [InlineData("DTX", 0)]
        [InlineData("DEBUT", 1)]
        [InlineData("NOVICE", 2)]
        [InlineData("REGULAR", 3)]
        [InlineData("EXPERT", 4)]
        [InlineData("MASTER", 5)]
        [InlineData("BASIC", 6)]
        [InlineData("ADVANCED", 7)]
        [InlineData("EXTREME", 8)]
        [InlineData("RAW", 9)]
        [InlineData("RWS", 10)]
        [InlineData("REAL", 11)]
        [InlineData("extreme", 8)]   // case-insensitive
        [InlineData("  BASIC  ", 6)] // trimmed
        public void TryGetDifficultyTierRow_KnownTier_ShouldReturnAtlasRow(string label, int expectedRow)
        {
            Assert.True(SongChartHelper.TryGetDifficultyTierRow(label, out var row));
            Assert.Equal(expectedRow, row);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Level 3")]
        [InlineData("SPECIAL")]
        [InlineData("Futsuu Mode")]
        public void TryGetDifficultyTierRow_UnknownLabel_ShouldReturnFalse(string? label)
        {
            Assert.False(SongChartHelper.TryGetDifficultyTierRow(label, out _));
        }

        #endregion

        #region Difficulty label cap (HPA-732)

        [Fact]
        public void CapDifficultyLabel_WithinLimit_ShouldReturnUnchanged()
        {
            Assert.Equal("BASIC", SongChartHelper.CapDifficultyLabel("BASIC"));
            Assert.Equal(new string('X', 50), SongChartHelper.CapDifficultyLabel(new string('X', 50)));
        }

        [Fact]
        public void CapDifficultyLabel_OverLimit_ShouldCapAt50CodeUnits()
        {
            var label = new string('X', 60);

            var result = SongChartHelper.CapDifficultyLabel(label);

            Assert.Equal(50, result.Length);
            Assert.Equal(new string('X', 50), result);
        }

        [Fact]
        public void CapDifficultyLabel_SurrogatePairAtBoundary_ShouldDropWholePair()
        {
            // 49 BMP chars + an emoji (surrogate pair) = 51 code units; a naive
            // [..50] slice would persist a lone high surrogate.
            var label = new string('X', 49) + "\U0001F600TAIL";

            var result = SongChartHelper.CapDifficultyLabel(label);

            Assert.Equal(49, result.Length);
            Assert.Equal(new string('X', 49), result);
        }

        [Fact]
        public void CapDifficultyLabel_PairFullyInsideLimit_ShouldKeepIt()
        {
            // 48 BMP chars + emoji + tail = 58 units; the pair sits wholly
            // before the cut so only the tail is dropped.
            var label = new string('X', 48) + "\U0001F600" + "TAILTAIL";

            var result = SongChartHelper.CapDifficultyLabel(label);

            Assert.Equal(50, result.Length);
            Assert.Equal(new string('X', 48) + "\U0001F600", result);
        }

        #endregion

        #region ResolveEffectiveDifficultyIndex (HPA-732)

        [Fact]
        public void ResolveEffectiveDifficultyIndex_SingleChart_AnyCursor_ResolvesSlotZero()
        {
            // The finding's case: one chart resolves for every cursor, so every
            // cursor's score lives in slot 0 regardless of cursor position.
            var chart = new SongChart { FilePath = "/only.dtx", HasDrumChart = true, DrumLevel = 40 };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { chart }
            };
            var node = new SongListNode { DatabaseSong = song };

            Assert.Equal(0, node.ResolveEffectiveDifficultyIndex(0));
            Assert.Equal(0, node.ResolveEffectiveDifficultyIndex(1));
            Assert.Equal(0, node.ResolveEffectiveDifficultyIndex(4));
        }

        [Fact]
        public void ResolveEffectiveDifficultyIndex_CursorWithinRange_ReturnsCursor()
        {
            var easy = new SongChart { FilePath = "/easy.dtx", HasDrumChart = true, DrumLevel = 30 };
            var hard = new SongChart { FilePath = "/hard.dtx", HasDrumChart = true, DrumLevel = 90 };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { easy, hard }
            };
            var node = new SongListNode { DatabaseSong = song };

            Assert.Equal(0, node.ResolveEffectiveDifficultyIndex(0));
            Assert.Equal(1, node.ResolveEffectiveDifficultyIndex(1));
        }

        [Fact]
        public void ResolveEffectiveDifficultyIndex_CursorBeyondLastChart_ResolvesClampedChartSlot()
        {
            // A cursor past the last slot chart clamps onto the final chart in
            // GetCurrentDifficultyChart, so its score is the final slot's.
            var easy = new SongChart { FilePath = "/easy.dtx", HasDrumChart = true, DrumLevel = 30 };
            var hard = new SongChart { FilePath = "/hard.dtx", HasDrumChart = true, DrumLevel = 90 };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { easy, hard }
            };
            var node = new SongListNode { DatabaseSong = song };

            Assert.Equal(1, node.ResolveEffectiveDifficultyIndex(4));
        }

        [Fact]
        public void ResolveEffectiveDifficultyIndex_NoDrumCharts_ResolvesFirstChartsTrueSlot()
        {
            // Without drum-level charts GetCurrentDifficultyChart returns the
            // raw first chart for every cursor; the score slot is that chart's
            // position in slot order, which raw order does not guarantee.
            var rawFirst = new SongChart { FilePath = "/z.dtx", HasGuitarChart = true, GuitarLevel = 50 };
            var sortsFirst = new SongChart { FilePath = "/a.dtx", HasGuitarChart = true, GuitarLevel = 10 };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { rawFirst, sortsFirst }
            };
            var node = new SongListNode { DatabaseSong = song };

            // "/a.dtx" sorts into slot 0, so the played "/z.dtx" chart's score
            // lives in slot 1 even though it is Charts[0].
            Assert.Equal(1, node.ResolveEffectiveDifficultyIndex(0));
            Assert.Equal(1, node.ResolveEffectiveDifficultyIndex(3));
        }

        [Fact]
        public void ResolveEffectiveDifficultyIndex_ChartlessNode_ReturnsCursor()
        {
            var node = new SongListNode { Type = NodeType.Score };

            Assert.Equal(2, node.ResolveEffectiveDifficultyIndex(2));
        }

        [Fact]
        public void ResolveEffectiveDifficultyIndex_OutOfRangeCursor_ReturnsCursor()
        {
            var chart = new SongChart { FilePath = "/only.dtx", HasDrumChart = true, DrumLevel = 40 };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { chart }
            };
            var node = new SongListNode { DatabaseSong = song };

            Assert.Equal(-1, node.ResolveEffectiveDifficultyIndex(-1));
            Assert.Equal(5, node.ResolveEffectiveDifficultyIndex(5));
        }

        [Fact]
        public void ResolveEffectiveDifficultyIndex_ExistingCharts_PreferredOverDatabaseSongCharts()
        {
            // Mirrors GetCurrentDifficultyChart: the filtered ExistingCharts set
            // wins over the entity's full Charts collection.
            var missing = new SongChart { FilePath = "/gone/bas.dtx", HasDrumChart = true, DrumLevel = 30 };
            var existing = new SongChart { FilePath = "/ok/adv.dtx", HasDrumChart = true, DrumLevel = 70 };
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Charts = new List<SongChart> { missing, existing }
            };
            var node = new SongListNode
            {
                DatabaseSong = song,
                ExistingCharts = new[] { existing }
            };

            Assert.Equal(0, node.ResolveEffectiveDifficultyIndex(3));
        }

        #endregion
    }
}
