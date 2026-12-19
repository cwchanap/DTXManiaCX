using System;
using System.Globalization;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using Xunit;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// Unit tests for SongScore class
    /// Tests score tracking, rank calculation, and skill computation
    /// </summary>
    [Trait("Category", "SongScore")]
    public class SongScoreTests
    {
        #region Basic Property Tests

        [Fact]
        public void DefaultValues_ShouldBeZeroOrEmpty()
        {
            var score = new SongScore();

            Assert.Equal(0, score.BestScore);
            Assert.Equal(0, score.BestRank);
            Assert.Equal(0, score.PlayCount);
            Assert.Equal(0, score.MaxCombo);
            Assert.Equal(0, score.ClearCount);
            Assert.Equal(0.0, score.BestSkillPoint);
            Assert.Equal(0.0, score.BestAchievementRate);
            Assert.Equal(0.0, score.HighSkill);
            Assert.Equal(0.0, score.SongSkill);
            Assert.Equal("", score.DifficultyLabel);
            Assert.Equal("", score.ProgressBar);
            Assert.False(score.FullCombo);
            Assert.False(score.Excellent);
            Assert.False(score.HasBeenPlayed);
            Assert.Null(score.LastPlayedAt);
        }

        [Fact]
        public void DifficultyLevel_WithoutChart_ShouldReturnPrivateField()
        {
            var score = new SongScore { DifficultyLevel = 75 };
            Assert.Equal(75, score.DifficultyLevel);
        }

        [Fact]
        public void DifficultyLevel_WithDrumsInstrumentAndChart_ShouldReturnChartDrumLevel()
        {
            var chart = new SongChart { DrumLevel = 88, GuitarLevel = 72, BassLevel = 60 };
            var score = new SongScore
            {
                Chart = chart,
                Instrument = EInstrumentPart.DRUMS
            };

            Assert.Equal(88, score.DifficultyLevel);
        }

        [Fact]
        public void DifficultyLevel_WithGuitarInstrumentAndChart_ShouldReturnChartGuitarLevel()
        {
            var chart = new SongChart { DrumLevel = 88, GuitarLevel = 72, BassLevel = 60 };
            var score = new SongScore
            {
                Chart = chart,
                Instrument = EInstrumentPart.GUITAR
            };

            Assert.Equal(72, score.DifficultyLevel);
        }

        [Fact]
        public void DifficultyLevel_WithBassInstrumentAndChart_ShouldReturnChartBassLevel()
        {
            var chart = new SongChart { DrumLevel = 88, GuitarLevel = 72, BassLevel = 60 };
            var score = new SongScore
            {
                Chart = chart,
                Instrument = EInstrumentPart.BASS
            };

            Assert.Equal(60, score.DifficultyLevel);
        }

        [Fact]
        public void IsNewRecord_DefaultValue_ShouldBeFalse()
        {
            var score = new SongScore();
            Assert.False(score.IsNewRecord);
        }

        [Fact]
        public void InputMethodFlags_DefaultValues_ShouldBeFalse()
        {
            var score = new SongScore();
            Assert.False(score.UsedDrumPad);
            Assert.False(score.UsedKeyboard);
            Assert.False(score.UsedMidi);
            Assert.False(score.UsedJoypad);
            Assert.False(score.UsedMouse);
        }

        #endregion

        #region Rank Tests

        [Theory]
        [InlineData(95.00, SongRank.SS)]
        [InlineData(94.99, SongRank.S)]
        [InlineData(80.00, SongRank.S)]
        [InlineData(79.99, SongRank.A)]
        [InlineData(73.00, SongRank.A)]
        [InlineData(72.99, SongRank.B)]
        [InlineData(63.00, SongRank.B)]
        [InlineData(62.99, SongRank.C)]
        [InlineData(53.00, SongRank.C)]
        [InlineData(52.99, SongRank.D)]
        [InlineData(45.00, SongRank.D)]
        [InlineData(44.99, SongRank.E)]
        [InlineData(77.00, SongRank.A)]
        [InlineData(100, SongRank.SS)]
        [InlineData(0, SongRank.E)]
        [InlineData(-5, SongRank.E)]
        [InlineData(150, SongRank.SS)]
        [InlineData(double.NaN, SongRank.E)]
        [InlineData(double.PositiveInfinity, SongRank.E)]
        [InlineData(double.NegativeInfinity, SongRank.E)]
        public void ComputeRank_ShouldUseNxRankTable(double achievementRate, SongRank expectedRank)
        {
            Assert.Equal(expectedRank, SongScore.ComputeRank(achievementRate));
        }

        [Fact]
        public void ComputeRank_ShouldGradeDisplayedAchievementRate()
        {
            Assert.Equal("73.00", SkillValueFormatter.Format(72.995));
            Assert.Equal(SongRank.A, SongScore.ComputeRank(72.995));
        }

        [Fact]
        public void ComputeRank_WhenCultureUsesCommaSeparator_ShouldClassifyDisplayedSkill()
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                Assert.Equal(SongRank.A, SongScore.ComputeRank(72.995));
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Theory]
        [InlineData(44.99499999999995, "44.99", SongRank.E)]
        [InlineData(52.99499999999995, "52.99", SongRank.D)]
        [InlineData(62.99499999999995, "62.99", SongRank.C)]
        [InlineData(72.99499999999995, "72.99", SongRank.B)]
        [InlineData(79.99499999999995, "79.99", SongRank.A)]
        [InlineData(94.99499999999995, "94.99", SongRank.S)]
        public void ComputeRank_WhenBinaryRoundingIsNearBoundary_ShouldMatchDisplayedSkill(
            double achievementRate, string expectedText, SongRank expectedRank)
        {
            Assert.Equal(expectedText, SkillValueFormatter.Format(achievementRate));
            Assert.Equal(expectedRank, SongScore.ComputeRank(achievementRate));
        }

        [Theory]
        [InlineData(SongRank.SS, "SS")]
        [InlineData(SongRank.S, "S")]
        [InlineData(SongRank.A, "A")]
        [InlineData(SongRank.B, "B")]
        [InlineData(SongRank.C, "C")]
        [InlineData(SongRank.D, "D")]
        [InlineData(SongRank.E, "E")]
        [InlineData((SongRank)99, "---")]
        public void RankString_ShouldFormatSongRank(SongRank rank, string expected)
        {
            Assert.Equal(expected, SongScore.RankString(rank));
        }

        [Fact]
        public void BestRankGrade_ShouldRankBestAchievementRate_NotBestRank()
        {
            var score = new SongScore { BestRank = 70, BestAchievementRate = 77 };
            Assert.Equal(SongRank.A, score.BestRankGrade);
        }

        [Theory]
        [InlineData(0.0, true)]
        [InlineData(77.0, true)]
        [InlineData(100.0, true)]
        [InlineData(-0.1, false)]
        [InlineData(100.1, false)]
        [InlineData(double.NaN, false)]
        [InlineData(double.PositiveInfinity, false)]
        [InlineData(double.NegativeInfinity, false)]
        public void IsValidAchievementRate_ShouldMatchPersistentDomain(double achievementRate, bool expected)
        {
            Assert.Equal(expected, SongScore.IsValidAchievementRate(achievementRate));
        }

        #endregion

        #region Score Update Tests

        [Theory]
        // DTXManiaNX formula: SongSkill = PlayingSkill * actualLevel * 0.2
        // For DifficultyLevel < 100 → actualLevel = DifficultyLevel / 10.0
        // PlayingSkill = Perfect%*0.85 + Great%*0.35 + Combo%*0.15
        [InlineData(1000000, 85, 100, 100, 0, 100, 170.0)] // All perfect FC: PS=100, actualLevel=8.5 → 100*8.5*0.2=170
        [InlineData(950000, 85, 100, 50, 50, 100, 127.5)] // PS=50*0.85+50*0.35+100*0.15=75, actualLevel=8.5 → 75*8.5*0.2=127.5
        [InlineData(0, 85, 100, 100, 0, 100, 0.0)] // No score → 0
        [InlineData(1000000, 0, 100, 100, 0, 100, 0.0)] // No difficulty → 0
        public void CalculateSkill_ShouldComputeCorrectValue(int bestScore, int difficultyLevel, int totalNotes, int bestPerfect, int bestGreat, int maxCombo, double expectedSkill)
        {
            // Arrange
            var score = new SongScore
            {
                BestScore = bestScore,
                DifficultyLevel = difficultyLevel,
                TotalNotes = totalNotes,
                BestPerfect = bestPerfect,
                BestGreat = bestGreat,
                MaxCombo = maxCombo
            };

            // Act
            score.CalculateSkill();

            // Assert
            Assert.Equal(expectedSkill, score.SongSkill, 2); // 2 decimal places precision

            if (expectedSkill > score.HighSkill)
            {
                Assert.Equal(expectedSkill, score.HighSkill, 2);
            }
        }

        #endregion

        #region HasBeenPlayed Tests

        [Fact]
        public void HasBeenPlayed_WhenPlayCountIsZero_ShouldReturnFalse()
        {
            var score = new SongScore { PlayCount = 0 };
            Assert.False(score.HasBeenPlayed);
        }

        [Fact]
        public void HasBeenPlayed_WhenPlayCountIsPositive_ShouldReturnTrue()
        {
            var score = new SongScore { PlayCount = 1 };
            Assert.True(score.HasBeenPlayed);
        }

        #endregion

        #region Clone Tests

        [Fact]
        public void Clone_ShouldPreserveAllFields()
        {
            var lastPlayed = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            var score = new SongScore
            {
                ChartId = 7,
                Instrument = DTXMania.Game.Lib.Song.Entities.EInstrumentPart.DRUMS,
                DifficultyLabel = "EXTREME",
                BestScore = 950000,
                BestRank = 90,
                BestSkillPoint = 88.5,
                BestAchievementRate = 97.3,
                PlayCount = 5,
                ClearCount = 3,
                MaxCombo = 512,
                FullCombo = true,
                Excellent = false,
                HighSkill = 91.2,
                SongSkill = 89.0,
                TotalNotes = 600,
                BestPerfect = 100,
                BestGreat = 10,
                BestGood = 5,
                BestPoor = 2,
                BestMiss = 1,
                ProgressBar = "##########",
                LastPlayedAt = lastPlayed,
                LastScore = 940000,
                LastSkillPoint = 87.1,
                UsedDrumPad = true,
                UsedKeyboard = false,
                UsedMidi = true,
                UsedJoypad = false,
                UsedMouse = false,
                NxImportedPlayCount = 79,
                NxImportedClearCount = 72,
            };
            var clone = score.Clone();
            Assert.Equal(score.ChartId, clone.ChartId);
            Assert.Equal(score.Instrument, clone.Instrument);
            Assert.Equal(score.DifficultyLabel, clone.DifficultyLabel);
            Assert.Equal(score.BestScore, clone.BestScore);
            // BestRank is no longer copied into clones (HPA-1121); it stays default.
            Assert.Equal(0, clone.BestRank);
            Assert.Equal(score.BestSkillPoint, clone.BestSkillPoint);
            Assert.Equal(score.BestAchievementRate, clone.BestAchievementRate);
            Assert.Equal(score.PlayCount, clone.PlayCount);
            Assert.Equal(score.ClearCount, clone.ClearCount);
            Assert.Equal(score.MaxCombo, clone.MaxCombo);
            Assert.Equal(score.FullCombo, clone.FullCombo);
            Assert.Equal(score.Excellent, clone.Excellent);
            Assert.Equal(score.HighSkill, clone.HighSkill);
            Assert.Equal(score.SongSkill, clone.SongSkill);
            Assert.Equal(score.TotalNotes, clone.TotalNotes);
            Assert.Equal(score.BestPerfect, clone.BestPerfect);
            Assert.Equal(score.BestGreat, clone.BestGreat);
            Assert.Equal(score.BestGood, clone.BestGood);
            Assert.Equal(score.BestPoor, clone.BestPoor);
            Assert.Equal(score.BestMiss, clone.BestMiss);
            Assert.Equal(score.ProgressBar, clone.ProgressBar);
            Assert.Equal(score.LastPlayedAt, clone.LastPlayedAt);
            Assert.Equal(score.LastScore, clone.LastScore);
            Assert.Equal(score.LastSkillPoint, clone.LastSkillPoint);
            Assert.Equal(score.UsedDrumPad, clone.UsedDrumPad);
            Assert.Equal(score.UsedKeyboard, clone.UsedKeyboard);
            Assert.Equal(score.UsedMidi, clone.UsedMidi);
            Assert.Equal(score.UsedJoypad, clone.UsedJoypad);
            Assert.Equal(score.UsedMouse, clone.UsedMouse);
            Assert.Equal(score.NxImportedPlayCount, clone.NxImportedPlayCount);
            Assert.Equal(score.NxImportedClearCount, clone.NxImportedClearCount);
        }

        [Fact]
        public void Clone_ShouldZeroPerformanceHistoryIdsSoSnapshotsAreNeverEfAttachable()
        {
            // A cloned snapshot is a publication view only. If a caller ever
            // attaches it to a DbContext, retained primary keys would collide
            // with tracked entities and throw. The clone must therefore hand
            // out fresh, untracked PerformanceHistory rows with Id = 0 while
            // preserving the scalar display values and the SongScoreId scope
            // filter used by SongLibrary.CreateScoreSnapshot.
            var history = new PerformanceHistory
            {
                Id = 42,
                SongScoreId = 7,
                SongId = 3,
                PerformedAt = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                PitchSemitones = -2,
                HistoryLine = "2025/06/01 12:00:00  SS  950000",
                DisplayOrder = 0,
            };
            var score = new SongScore
            {
                Id = 7,
                ChartId = 3,
                PerformanceHistory = new[] { history },
            };

            var clone = score.Clone();

            var clonedHistory = Assert.Single(clone.PerformanceHistory);
            Assert.NotSame(history, clonedHistory);
            Assert.Equal(0, clonedHistory.Id);
            Assert.Equal(7, clonedHistory.SongScoreId);
            Assert.Equal(-2, clonedHistory.PitchSemitones);
            Assert.Equal("2025/06/01 12:00:00  SS  950000", clonedHistory.HistoryLine);
        }


        #endregion
    }
}
