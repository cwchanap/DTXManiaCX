using System;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using Xunit;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// Tests for the SongScoreStore.UpdateScoreAsync overload that takes a
    /// PerformanceSummary and persists score + skill values.
    /// Shared SqliteConnection lifecycle pattern mirrors SongDbContextTests
    /// (which has notes on coverlet "using var" quirks for EF disposables).
    /// </summary>
    [Trait("Category", "Unit")]
    public class SongScoreStoreSkillSaveTests : System.IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<SongDbContext> _options;
        private readonly SongDatabase _svc;

        public SongScoreStoreSkillSaveTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            _connection.Open();

            _options = new DbContextOptionsBuilder<SongDbContext>().UseSqlite(_connection).Options;

            var setupCtx = new SongDbContext(_options);
            try { setupCtx.Database.EnsureCreated(); }
            finally { setupCtx.Dispose(); }

            _svc = new SongDatabase(_options);
        }

        public void Dispose() { _connection.Dispose(); }

        private async Task<SongChart> SeedChartAsync(int level = 78, int levelDec = 33)
        {
            var ctx = new SongDbContext(_options);
            try
            {
                var song = new SongEntity { Title = "Test Song" };
                var chart = new SongChart { Song = song, FilePath = "test.dtx", DrumLevel = level, DrumLevelDec = levelDec };
                ctx.SongCharts.Add(chart);
                await ctx.SaveChangesAsync();
                return chart;
            }
            finally { ctx.Dispose(); }
        }

        private async Task SeedScoreAsync(int chartId, SongScore? seed = null)
        {
            var ctx = new SongDbContext(_options);
            try
            {
                seed ??= new SongScore { ChartId = chartId, Instrument = EInstrumentPart.DRUMS };
                seed.ChartId = chartId;
                seed.Instrument = EInstrumentPart.DRUMS;
                ctx.SongScores.Add(seed);
                await ctx.SaveChangesAsync();
            }
            finally { ctx.Dispose(); }
        }

        private async Task<SongScore> LoadSavedScoreAsync(int chartId)
        {
            var ctx = new SongDbContext(_options);
            try
            {
                return await ctx.SongScores.AsNoTracking().FirstAsync(s => s.ChartId == chartId);
            }
            finally { ctx.Dispose(); }
        }

        [Fact]
        public async Task UpdateScoreAsync_WithSummary_PersistsBestSkill()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id);

            var summary = new PerformanceSummary
            {
                Score = 800000,
                MaxCombo = 100,
                ClearFlag = true,
                PerfectCount = 100,
                GreatCount = 0,
                GoodCount = 0,
                PoorCount = 0,
                MissCount = 0,
                TotalNotes = 100,
                PlayingSkill = 100.0,
                GameSkill = 162.6,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(800000, saved.BestScore);
            Assert.Equal(100, saved.BestPerfect);
            Assert.Equal(100, saved.MaxCombo);
            Assert.True(saved.FullCombo);
            Assert.Equal(162.6, saved.HighSkill, 4);
            Assert.Equal(162.6, saved.SongSkill, 4);
            Assert.Equal(162.6, saved.LastSkillPoint, 4);
            Assert.Equal(1, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_LowerScore_KeepsExistingBestButUpdatesLast()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 900000,
                BestPerfect = 95,
                MaxCombo = 90,
                HighSkill = 170.0,
                SongSkill = 170.0,
                PlayCount = 5
            });

            var lowerSummary = new PerformanceSummary
            {
                Score = 500000,
                MaxCombo = 50,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 50,
                MissCount = 50,
                PlayingSkill = 50.0,
                GameSkill = 78.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, lowerSummary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(900000, saved.BestScore);
            Assert.Equal(170.0, saved.HighSkill, 4);
            Assert.Equal(500000, saved.LastScore);
            Assert.Equal(78.0, saved.LastSkillPoint, 4);
            Assert.Equal(6, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_LowerScoreWithBetterRunAggregates_UpdatesThemIndependently()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 900000,
                BestAchievementRate = 50,
                MaxCombo = 50,
                FullCombo = false,
                PlayCount = 1
            });

            var summary = new PerformanceSummary
            {
                Score = 500000,
                MaxCombo = 100,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 90,
                GreatCount = 10,
                PlayingSkill = 90.0,
                GameSkill = 78.0
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(900000, saved.BestScore);
            Assert.Equal(90.0, saved.BestAchievementRate);
            Assert.Equal(SongRank.S, saved.BestRankGrade);
            Assert.Equal(100, saved.MaxCombo);
            Assert.True(saved.FullCombo);
        }

        [Fact]
        public async Task UpdateScoreAsync_FirstZeroScoreRun_InitializesBestRunFields()
        {
            var chart = await SeedChartAsync();
            var summary = new PerformanceSummary
            {
                Score = 0,
                MaxCombo = 30,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 70,
                MissCount = 30,
                PlayingSkill = 70.0,
                GameSkill = 0.0
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(0, saved.BestScore);
            Assert.Equal(70.0, saved.BestAchievementRate);
            Assert.Equal(SongRank.B, saved.BestRankGrade);
            Assert.Equal(100, saved.TotalNotes);
            Assert.Equal(70, saved.BestPerfect);
            Assert.Equal(30, saved.BestMiss);
            Assert.Equal(30, saved.MaxCombo);
            Assert.Equal(1, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_FirstPlay_CreatesScoreRow()
        {
            var chart = await SeedChartAsync();
            // Note: do NOT seed a score row — verifies create-on-miss behavior

            var summary = new PerformanceSummary
            {
                Score = 600000,
                MaxCombo = 80,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 80,
                GreatCount = 20,
                PlayingSkill = 87.0,
                GameSkill = 141.31,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(600000, saved.BestScore);
            Assert.Equal(80, saved.MaxCombo);
            Assert.Equal(141.31, saved.HighSkill, 4);
            Assert.Equal(1, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_NullSummary_ShouldThrow()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id);

            await Assert.ThrowsAsync<System.ArgumentNullException>(
                () => new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, null!));
        }

        [Fact]
        public async Task UpdateScoreAsync_ClearFlagFalse_DoesNotIncrementClearCount()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore { ClearCount = 3 });

            var summary = new PerformanceSummary
            {
                Score = 100000,
                MaxCombo = 10,
                ClearFlag = false,
                TotalNotes = 100,
                PerfectCount = 5,
                MissCount = 95,
                PlayingSkill = 5.75,
                GameSkill = 9.35,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(3, saved.ClearCount); // unchanged
            Assert.Equal(1, saved.PlayCount);  // incremented
        }

        [Fact]
        public async Task UpdateScoreAsync_ClearedWithMisses_FullComboIsFalse()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id);

            var summary = new PerformanceSummary
            {
                Score = 700000,
                MaxCombo = 90,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 80,
                GreatCount = 15,
                MissCount = 5,
                PlayingSkill = 80.0,
                GameSkill = 130.08,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.False(saved.FullCombo); // had misses, so not full combo despite clearing
        }

        /// <summary>
        /// Regression guard: when the PerformanceHistory insert in MergeAsync fails
        /// mid-transaction, the score changes from the first SaveChangesAsync must be
        /// rolled back. This exercises the transaction boundary in UpdateScoreAsync — a
        /// separate code path from the NxImporter rollback tested in NxScoreImporterTests.
        /// </summary>
        [Fact]
        public async Task UpdateScoreAsync_WhenHistorySaveFails_ShouldRollbackScoreChanges()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 900000,
                PlayCount = 3,
            });

            // Delete the Song row (with FK temporarily off) so that the PerformanceHistory
            // insert inside MergeAsync hits a FK violation. The score was already loaded
            // and its first SaveChangesAsync succeeded, so only the transaction rollback
            // can undo the PlayCount increment.
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA foreign_keys = OFF";
                cmd.ExecuteNonQuery();
                cmd.CommandText = $"DELETE FROM Songs WHERE Id = {chart.SongId}";
                cmd.ExecuteNonQuery();
                cmd.CommandText = "PRAGMA foreign_keys = ON";
                cmd.ExecuteNonQuery();
            }

            var summary = new PerformanceSummary
            {
                Score = 950000,
                MaxCombo = 100,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 95,
                GreatCount = 5,
                PlayingSkill = 95.0,
                GameSkill = 155.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            // The MergeAsync call should throw due to the dangling SongId FK.
            await Assert.ThrowsAnyAsync<DbUpdateException>(
                () => new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary));

            // Verify the score's PlayCount was NOT incremented (transaction rolled back).
            var score = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(3, score.PlayCount);
        }

        /// <summary>
        /// Regression guard for the NX-imported best-score data-loss bug.
        /// NxScoreData.HasDrumData allows BestScore > 0 with PlayCount == 0,
        /// and NxScoreImporter writes best fields without requiring PlayCount > 0.
        /// The save path previously used PlayCount == 0 alone as the "first play"
        /// signal, which treated the imported row as empty and overwrote the
        /// imported best (and rank) even when the new CX result was worse.
        /// The current save path treats a row as empty only when it has no
        /// cleared best (ClearCount == 0 AND BestScore == 0), so the imported
        /// best survives.
        /// </summary>
        [Fact]
        public async Task UpdateScoreAsync_ImportedBestWithZeroPlayCount_LowerScoreKeepsImportedBest()
        {
            var chart = await SeedChartAsync();
            // Simulate an NX-imported row: BestScore > 0, PlayCount == 0.
            // This is the exact state NxScoreImporter produces when the source
            // .score.ini has a high score but zero play count.
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 950000,
                BestPerfect = 95,
                BestGreat = 5,
                BestGood = 0,
                BestPoor = 0,
                BestMiss = 0,
                BestAchievementRate = 90,
                TotalNotes = 100,
                MaxCombo = 95,
                HighSkill = 180.0,
                PlayCount = 0,
            });

            // First CX play with a score lower than the imported best.
            var worseSummary = new PerformanceSummary
            {
                Score = 600000,
                MaxCombo = 60,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 60,
                GreatCount = 30,
                GoodCount = 10,
                PlayingSkill = 60.0,
                GameSkill = 95.0,
                ChartLevel = 78,
                ChartLevelDec = 33,
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, worseSummary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            // The imported best must survive the worse first CX play.
            Assert.Equal(950000, saved.BestScore);
            Assert.Equal(95, saved.BestPerfect);
            Assert.Equal(5, saved.BestGreat);
            Assert.Equal(0, saved.BestGood);
            Assert.Equal(0, saved.BestPoor);
            Assert.Equal(0, saved.BestMiss);
            Assert.Equal(100, saved.TotalNotes);
            Assert.Equal(95, saved.MaxCombo);
            Assert.Equal(180.0, saved.HighSkill, 4);
            Assert.Equal(90.0, saved.BestAchievementRate);
            Assert.Equal(SongRank.S, saved.BestRankGrade);
            // Last-play fields reflect the new CX play.
            Assert.Equal(600000, saved.LastScore);
            Assert.Equal(95.0, saved.LastSkillPoint, 4);
            Assert.Equal(1, saved.PlayCount);
            Assert.Equal(1, saved.ClearCount);
        }

        /// <summary>
        /// Companion to the regression above: when the first CX play on an
        /// imported row beats the imported best, the new best is recorded.
        /// Ensures the fix does not over-correct and block legitimate best
        /// updates on imported rows.
        /// </summary>
        [Fact]
        public async Task UpdateScoreAsync_ImportedBestWithZeroPlayCount_HigherScoreUpdatesBest()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 500000,
                BestPerfect = 50,
                BestGreat = 50,
                BestAchievementRate = 50,
                TotalNotes = 100,
                MaxCombo = 50,
                HighSkill = 80.0,
                PlayCount = 0,
            });

            var betterSummary = new PerformanceSummary
            {
                Score = 900000,
                MaxCombo = 90,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 90,
                GreatCount = 10,
                PlayingSkill = 90.0,
                GameSkill = 150.0,
                ChartLevel = 78,
                ChartLevelDec = 33,
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, betterSummary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(900000, saved.BestScore);
            Assert.Equal(90, saved.BestPerfect);
            Assert.Equal(10, saved.BestGreat);
            Assert.Equal(90.0, saved.BestAchievementRate);
            Assert.Equal(SongRank.S, saved.BestRankGrade);
            Assert.Equal(90, saved.MaxCombo);
            Assert.Equal(150.0, saved.HighSkill, 4);
            Assert.Equal(1, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_LevelZeroChart_ShouldRecordAchievementRate()
        {
            var chart = await SeedChartAsync(level: 0, levelDec: 0);
            var summary = new PerformanceSummary { ClearFlag = true, PlayingSkill = 77.0, GameSkill = 0.0 };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(77.0, saved.BestAchievementRate);
            Assert.Equal(SongRank.A, saved.BestRankGrade);
            Assert.Equal(0.0, saved.HighSkill);
        }

        [Theory]
        [InlineData(100.0, SongRank.SS, "SS: 100.00")]
        [InlineData(95.0, SongRank.SS, "SS: 95.00")]
        [InlineData(94.995, SongRank.SS, "SS: 95.00")]
        [InlineData(94.99, SongRank.S, "S: 94.99")]
        [InlineData(80.0, SongRank.S, "S: 80.00")]
        [InlineData(79.995, SongRank.S, "S: 80.00")]
        [InlineData(79.99, SongRank.A, "A: 79.99")]
        [InlineData(77.0, SongRank.A, "A: 77.00")]
        [InlineData(73.0, SongRank.A, "A: 73.00")]
        [InlineData(72.99, SongRank.B, "B: 72.99")]
        [InlineData(63.0, SongRank.B, "B: 63.00")]
        [InlineData(62.99, SongRank.C, "C: 62.99")]
        [InlineData(53.0, SongRank.C, "C: 53.00")]
        [InlineData(52.99, SongRank.D, "D: 52.99")]
        [InlineData(45.0, SongRank.D, "D: 45.00")]
        [InlineData(44.99, SongRank.E, "E: 44.99")]
        [InlineData(0.0, SongRank.E, "E: 0.00")]
        public async Task UpdateScoreAsync_NewRun_ShouldStoreRateAndHistoryRank(
            double playingSkill, SongRank expectedGrade, string expectedHistory)
        {
            await AssertNewRunRankAsync(playingSkill, expectedGrade, expectedHistory);
        }

        [Fact]
        public async Task UpdateScoreAsync_CalculatedSkillJustBelowFiftyThree_ShouldSaveC()
        {
            var skill = SongScore.CalculatePlayingSkill(500, 45, 434, 499);
            Assert.True(skill < 53);
            await AssertNewRunRankAsync(skill, SongRank.C, "C: 53.00");
        }

        private async Task AssertNewRunRankAsync(double playingSkill, SongRank expectedGrade, string expectedHistory)
        {
            var chart = await SeedChartAsync();
            var summary = new PerformanceSummary
            {
                Score = 500000,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 50,
                GreatCount = 50,
                MaxCombo = 100,
                PlayingSkill = playingSkill,
                GameSkill = 100.0
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(playingSkill, saved.BestAchievementRate);
            Assert.Equal(expectedGrade, saved.BestRankGrade);

            var ctx = new SongDbContext(_options);
            try
            {
                var row = await ctx.PerformanceHistory.AsNoTracking()
                    .SingleAsync(p => p.SongScoreId == saved.Id);
                Assert.Contains($"({expectedHistory})", row.HistoryLine);
            }
            finally { ctx.Dispose(); }
        }

        [Fact]
        public async Task UpdateScoreAsync_WorseRunThanStoredBest_ShouldKeepBestRateButHistoryShowsRunRank()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 900000,
                BestRank = 90, // Legacy bucket disagrees with the stored rate.
                BestAchievementRate = 77.0,
                HighSkill = 170.0,
                PlayCount = 3
            });

            var summary = new PerformanceSummary
            {
                Score = 400000,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 30,
                MissCount = 70,
                MaxCombo = 20,
                PlayingSkill = 30.0,
                GameSkill = 50.0
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(77.0, saved.BestAchievementRate);
            Assert.Equal(SongRank.A, saved.BestRankGrade);

            var ctx = new SongDbContext(_options);
            try
            {
                var row = await ctx.PerformanceHistory.AsNoTracking()
                    .SingleAsync(p => p.SongScoreId == saved.Id);
                Assert.Contains(" (E: 30.00)", row.HistoryLine);
            }
            finally { ctx.Dispose(); }
        }

        [Theory]
        [InlineData(150.0)]
        [InlineData(double.PositiveInfinity)]
        public async Task UpdateScoreAsync_ValidPlayingSkill_ShouldReplaceInvalidStoredAchievementRate(double storedRate)
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestAchievementRate = storedRate,
                PlayCount = 1,
            });

            var summary = new PerformanceSummary
            {
                Score = 100000,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 85,
                MissCount = 15,
                MaxCombo = 85,
                PlayingSkill = 85.0,
                GameSkill = 100.0
            };

            var result = await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            Assert.True(result.IsSuccess);
            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(85.0, saved.BestAchievementRate);
            Assert.Equal(SongRank.S, saved.BestRankGrade);
        }

        /// <summary>
        /// Regression guard: BestAchievementRate only accepts the persistent
        /// domain — a finite percentage from 0 through 100. A non-finite or
        /// out-of-domain PlayingSkill must not become the stored maximum (an
        /// Infinity would be unbeatable; a NaN could break the SQLite write).
        /// The rest of the run is still saved normally.
        /// </summary>
        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(150.0)]
        [InlineData(-5.0)]
        public async Task UpdateScoreAsync_OutOfDomainPlayingSkill_ShouldNotWriteBestAchievementRate(double playingSkill)
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestAchievementRate = 77.0,
                PlayCount = 1,
            });

            var summary = new PerformanceSummary
            {
                Score = 100000,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 10,
                MissCount = 90,
                MaxCombo = 5,
                PlayingSkill = playingSkill,
                GameSkill = 10.0
            };

            var result = await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            Assert.True(result.IsSuccess);
            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(77.0, saved.BestAchievementRate);
            Assert.Equal(2, saved.PlayCount); // the run itself is still recorded
        }

        /// <summary>
        /// HPA-734: the first play is not a best until it is cleared. A failed
        /// run counts the play and records the last-attempt fields, the history
        /// line and the progress record, but leaves every best field untouched.
        /// </summary>
        [Fact]
        public async Task UpdateScoreAsync_FirstPlayFailed_ShouldCountPlayWithoutAnyBest()
        {
            var chart = await SeedChartAsync();
            var progressRecord = new string('2', 10) + new string('0', NxProgressRecord.SectionCount - 10);

            var summary = new PerformanceSummary
            {
                Score = 1000,
                MaxCombo = 5,
                ClearFlag = false,
                TotalNotes = 100,
                PerfectCount = 5,
                PlayingSkill = 20.0,
                GameSkill = 5.0,
                ProgressRecord = progressRecord
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(1, saved.PlayCount);
            Assert.Equal(0, saved.ClearCount);
            Assert.Equal(0, saved.BestScore);
            Assert.Equal(0, saved.BestPerfect);
            Assert.Equal(0, saved.BestGreat);
            Assert.Equal(0, saved.BestGood);
            Assert.Equal(0, saved.BestPoor);
            Assert.Equal(0, saved.BestMiss);
            Assert.Equal(0, saved.TotalNotes);
            Assert.Equal(0, saved.MaxCombo);
            Assert.Equal(0.0, saved.HighSkill, 4);
            Assert.Equal(0.0, saved.BestAchievementRate, 4);
            Assert.False(saved.FullCombo);
            Assert.Equal(1000, saved.LastScore);
            Assert.Equal(5.0, saved.LastSkillPoint, 4);
            Assert.Equal(5.0, saved.SongSkill, 4);
            Assert.NotNull(saved.LastPlayedAt);
            Assert.Equal(progressRecord, saved.ProgressBar);

            var ctx = new SongDbContext(_options);
            try
            {
                var row = await ctx.PerformanceHistory.AsNoTracking()
                    .SingleAsync(p => p.SongScoreId == saved.Id);
                Assert.Contains("Failed", row.HistoryLine);
            }
            finally { ctx.Dispose(); }
        }

        /// <summary>
        /// HPA-734: a failed run that beats every stored best must still not
        /// touch them — bests only move on a clear.
        /// </summary>
        [Fact]
        public async Task UpdateScoreAsync_FailedAfterClear_ShouldKeepEveryBestAndClearRecord()
        {
            var chart = await SeedChartAsync();

            // Seed one clean full-combo clear.
            var clear = new PerformanceSummary
            {
                Score = 500,
                MaxCombo = 50,
                ClearFlag = true,
                TotalNotes = 50,
                PerfectCount = 50,
                PlayingSkill = 80.0,
                GameSkill = 40.0
            };
            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, clear);

            // A failed run that beats every value, with a distinguishable
            // breakdown (70/5/5 over 80 notes vs the seed's all-Perfect 50).
            var failed = new PerformanceSummary
            {
                Score = 900,
                MaxCombo = 80,
                ClearFlag = false,
                TotalNotes = 80,
                PerfectCount = 70,
                GreatCount = 5,
                GoodCount = 5,
                PlayingSkill = 95.0,
                GameSkill = 60.0
            };
            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, failed);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(500, saved.BestScore);
            Assert.Equal(50, saved.BestPerfect);
            Assert.Equal(0, saved.BestGreat);
            Assert.Equal(0, saved.BestGood);
            Assert.Equal(0, saved.BestPoor);
            Assert.Equal(0, saved.BestMiss);
            Assert.Equal(50, saved.TotalNotes);
            Assert.Equal(50, saved.MaxCombo);
            Assert.Equal(40.0, saved.HighSkill, 4);
            Assert.Equal(80.0, saved.BestAchievementRate, 4);
            Assert.True(saved.FullCombo);
            Assert.Equal(1, saved.ClearCount);
            Assert.Equal(2, saved.PlayCount);
            Assert.Equal(900, saved.LastScore);
        }

        /// <summary>
        /// HPA-734: first-clear initialization. A zero-score clear after a
        /// failed run still seeds the note breakdown, because no cleared run
        /// has recorded a best yet.
        /// </summary>
        [Fact]
        public async Task UpdateScoreAsync_ZeroScoreClearAfterFailure_ShouldInitializeBestBreakdown()
        {
            var chart = await SeedChartAsync();

            var failed = new PerformanceSummary
            {
                Score = 1000,
                ClearFlag = false,
                TotalNotes = 100,
                PerfectCount = 100,
                PlayingSkill = 90.0,
                GameSkill = 50.0
            };
            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, failed);

            var zeroScoreClear = new PerformanceSummary
            {
                Score = 0,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 70,
                MissCount = 30,
                PlayingSkill = 70.0,
                GameSkill = 0.0
            };
            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, zeroScoreClear);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(30, saved.BestMiss);
            Assert.Equal(100, saved.TotalNotes);
            Assert.Equal(1, saved.ClearCount);
        }

        /// <summary>
        /// HPA-734: the ticket's full fail/clear/fail/clear sequence on one
        /// chart. Only clears set the bests and the NEW RECORD badge; a failed
        /// run — even one beating every stored best — records only play count,
        /// history, last-attempt fields and the progress record. The NEW
        /// assertions here need the ResultScreenModel.IsNewRecord ClearFlag
        /// guard, which is why this test lands with the guard, not Task 1.
        /// </summary>
        [Fact]
        public async Task UpdateScoreAsync_FailClearFailClear_ShouldOnlyLetClearsSetBestsAndNewRecord()
        {
            var chart = await SeedChartAsync();
            // Unplayed placeholder row: attempt 1 gets a real non-null
            // previousScore whose HasBeenPlayed is false, so the NEW check
            // exercises the guard instead of the null suppression path.
            await SeedScoreAsync(chart.Id, new SongScore { PlayCount = 0 });

            static string Reached(int sections) =>
                new string('2', sections) + new string('0', NxProgressRecord.SectionCount - sections);

            async Task<SongScore> RunAttemptAsync(PerformanceSummary summary, bool expectedNewRecord)
            {
                Assert.True(summary.IsSavable);
                var preSave = await new SongScoreStore(_svc)
                    .GetScoreWithHistoryAsync(chart.Id, EInstrumentPart.DRUMS, 100);
                var model = ResultScreenModel.Create(summary, null, 0, null, preSave);
                Assert.Equal(expectedNewRecord, model.NewRecord);

                await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

                var saved = await new SongScoreStore(_svc)
                    .GetScoreWithHistoryAsync(chart.Id, EInstrumentPart.DRUMS, 100);
                Assert.NotNull(saved);
                return saved!;
            }

            // Attempt 1: fresh failure with a real score — counts the play,
            // leaves every best at zero, history line says Failed.
            var failed1 = new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                CompletionReason = CompletionReason.PlayerFailed,
                Score = 1000,
                ClearFlag = false,
                TotalNotes = 100,
                PerfectCount = 10,
                PlayingSkill = 20.0,
                GameSkill = 5.0
            };
            var after1 = await RunAttemptAsync(failed1, expectedNewRecord: false);
            Assert.Equal(1, after1.PlayCount);
            Assert.Equal(0, after1.ClearCount);
            // A fresh failure leaves EVERY best field untouched, not just the
            // score: none of these may carry attempt 1's numbers.
            Assert.Equal(0, after1.BestScore);
            Assert.Equal(0, after1.BestPerfect);
            Assert.Equal(0, after1.BestGreat);
            Assert.Equal(0, after1.BestGood);
            Assert.Equal(0, after1.BestPoor);
            Assert.Equal(0, after1.BestMiss);
            Assert.Equal(0, after1.TotalNotes);
            Assert.Equal(0, after1.MaxCombo);
            Assert.Equal(0.0, after1.HighSkill, 4);
            Assert.Equal(0.0, after1.BestAchievementRate, 4);
            Assert.False(after1.FullCombo);
            Assert.Contains("Failed", Assert.Single(after1.PerformanceHistory).HistoryLine);

            // Attempt 2: first clear (below the failure's score) — the first
            // cleared best is recorded and the skill record lands.
            var clear1 = new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                CompletionReason = CompletionReason.SongComplete,
                Score = 500,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 50,
                MissCount = 50,
                MaxCombo = 50,
                PlayingSkill = 50.0,
                GameSkill = 40.0,
                ProgressRecord = Reached(20)
            };
            var after2 = await RunAttemptAsync(clear1, expectedNewRecord: true);
            Assert.Equal(500, after2.BestScore);
            Assert.Equal(1, after2.ClearCount);
            Assert.Equal(40.0, after2.HighSkill, 4);
            // `after2` is the bests snapshot attempt 3 is compared against.

            // Attempt 3: failure beating every stored best (score, MaxCombo,
            // GameSkill, PlayingSkill) — still no NEW and no best change. Its
            // breakdown differs from attempt 2's in every field so an
            // accidental best overwrite cannot go undetected.
            var failed2 = new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                CompletionReason = CompletionReason.PlayerFailed,
                Score = 900,
                ClearFlag = false,
                TotalNotes = 95,
                PerfectCount = 65,
                GreatCount = 10,
                GoodCount = 5,
                PoorCount = 5,
                MissCount = 10,
                MaxCombo = 80,
                PlayingSkill = 95.0,
                GameSkill = 60.0,
                ProgressRecord = Reached(30)
            };
            var after3 = await RunAttemptAsync(failed2, expectedNewRecord: false);
            // Every best still equals attempt 2's snapshot, field by field.
            Assert.Equal(after2.BestScore, after3.BestScore);
            Assert.Equal(after2.BestPerfect, after3.BestPerfect);
            Assert.Equal(after2.BestGreat, after3.BestGreat);
            Assert.Equal(after2.BestGood, after3.BestGood);
            Assert.Equal(after2.BestPoor, after3.BestPoor);
            Assert.Equal(after2.BestMiss, after3.BestMiss);
            Assert.Equal(after2.TotalNotes, after3.TotalNotes);
            Assert.Equal(after2.MaxCombo, after3.MaxCombo);
            Assert.Equal(after2.HighSkill, after3.HighSkill, 4);
            Assert.Equal(after2.BestAchievementRate, after3.BestAchievementRate, 4);
            Assert.Equal(after2.FullCombo, after3.FullCombo);
            Assert.Equal(after2.ClearCount, after3.ClearCount);
            Assert.Equal(3, after3.PlayCount);
            Assert.Equal(900, after3.LastScore);
            Assert.Equal(3, after3.PerformanceHistory.Count);
            Assert.Equal(2, after3.PerformanceHistory.Count(h => h.HistoryLine.Contains("Failed")));
            Assert.Single(after3.PerformanceHistory, h => h.HistoryLine.Contains("Cleared"));
            // Failed-run progress rule (NxProgressRecord.ShouldReplace): the
            // stored record reaches 20 of 64 sections (not complete) and this
            // failed run reached 30 >= 20, so its record takes over.
            Assert.Equal(Reached(30), after3.ProgressBar);

            // Attempt 4: second clear — the best moves to 600 and the clear
            // count reaches 2.
            var clear2 = new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                CompletionReason = CompletionReason.SongComplete,
                Score = 600,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 60,
                MissCount = 40,
                MaxCombo = 60,
                PlayingSkill = 60.0,
                GameSkill = 45.0
            };
            var after4 = await RunAttemptAsync(clear2, expectedNewRecord: true);
            Assert.Equal(600, after4.BestScore);
            Assert.Equal(2, after4.ClearCount);
        }
    }
}
