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
    [Trait("Category", "Unit")]
    public class SongScoreStoreHighSkillTests : System.IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<SongDbContext> _options;
        private readonly SongDatabase _svc;

        public SongScoreStoreHighSkillTests()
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

        private async Task<SongChart> SeedChartAsync()
        {
            var ctx = new SongDbContext(_options);
            try
            {
                var song = new SongEntity { Title = "HighSkill Test" };
                var chart = new SongChart { Song = song, FilePath = "highskill-test.dtx", DrumLevel = 78, DrumLevelDec = 33 };
                ctx.SongCharts.Add(chart);
                await ctx.SaveChangesAsync();
                return chart;
            }
            finally { ctx.Dispose(); }
        }

        private async Task SeedScoreAsync(int chartId, SongScore seed)
        {
            var ctx = new SongDbContext(_options);
            try
            {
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
        public async Task UpdateScoreAsync_WithPerformanceSummary_ShouldUpdateHighSkill()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 900000,
                HighSkill = 150.0,
                SongSkill = 150.0,
                PlayCount = 3
            });

            var summary = new PerformanceSummary
            {
                Score = 800000,
                MaxCombo = 90,
                ClearFlag = true,
                PerfectCount = 90,
                GreatCount = 10,
                GoodCount = 0,
                PoorCount = 0,
                MissCount = 0,
                TotalNotes = 100,
                PlayingSkill = 92.5,
                GameSkill = 162.6,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(900000, saved.BestScore);
            Assert.Equal(162.6, saved.HighSkill, 4);
            Assert.Equal(162.6, saved.SongSkill, 4);
            Assert.Equal(162.6, saved.LastSkillPoint, 4);
            Assert.Equal(800000, saved.LastScore);
            Assert.Equal(4, saved.PlayCount);
            // On a new skill record the achievement rate (達成率 / playing skill) is persisted too,
            // so the song-select panel shows the actual percentage instead of a stale value.
            Assert.Equal(92.5, saved.BestAchievementRate, 4);
        }

        [Fact]
        public async Task UpdateScoreAsync_NewSkillRecord_ShouldPersistBestAchievementRate()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                HighSkill = 100.0,
                BestAchievementRate = 60.0,
                PlayCount = 1
            });

            var summary = new PerformanceSummary
            {
                Score = 850000,
                ClearFlag = true,
                PerfectCount = 95,
                GreatCount = 5,
                TotalNotes = 100,
                MaxCombo = 100,
                PlayingSkill = 96.25,  // new playing-skill best
                GameSkill = 150.0,     // > stored HighSkill (100) → new skill record
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(150.0, saved.HighSkill, 4);
            Assert.Equal(96.25, saved.BestAchievementRate, 4);
        }

        [Fact]
        public async Task UpdateScoreAsync_LowerRate_ShouldPreserveBestAchievementRate()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                HighSkill = 180.0,
                BestAchievementRate = 95.0,
                PlayCount = 2
            });

            var summary = new PerformanceSummary
            {
                Score = 500000,
                ClearFlag = true,
                PerfectCount = 40,
                MissCount = 60,
                TotalNotes = 100,
                PlayingSkill = 36.0,  // worse playing skill
                GameSkill = 60.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(180.0, saved.HighSkill, 4);
            Assert.Equal(95.0, saved.BestAchievementRate, 4); // preserved, not regressed
        }

        [Theory]
        [InlineData(180.0)]
        [InlineData(150.0)]
        public async Task UpdateScoreAsync_HigherRateWithoutNewSkillRecord_ShouldOnlyRaiseBestAchievementRate(double gameSkill)
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                HighSkill = 180.0,
                BestAchievementRate = 77.0,
                PlayCount = 2
            });

            var summary = new PerformanceSummary { ClearFlag = true, PlayingSkill = 85.0, GameSkill = gameSkill };
            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(85.0, saved.BestAchievementRate);
            Assert.Equal(180.0, saved.HighSkill);
        }

        [Fact]
        public async Task UpdateScoreAsync_GameSkillNotHigher_ShouldPreserveHighSkill()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 950000,
                HighSkill = 180.0,
                SongSkill = 180.0,
                PlayCount = 2
            });

            var summary = new PerformanceSummary
            {
                Score = 700000,
                MaxCombo = 50,
                ClearFlag = true,
                PerfectCount = 50,
                MissCount = 50,
                TotalNotes = 100,
                PlayingSkill = 42.5,
                GameSkill = 70.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(950000, saved.BestScore);
            Assert.Equal(180.0, saved.HighSkill, 4);
            Assert.Equal(70.0, saved.SongSkill, 4);
            Assert.Equal(70.0, saved.LastSkillPoint, 4);
            Assert.Equal(3, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_ClearWithPoorButNoMiss_FullComboIsFalse()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore { PlayCount = 0 });

            var summary = new PerformanceSummary
            {
                Score = 600000,
                MaxCombo = 80,
                ClearFlag = true,
                PerfectCount = 80,
                GreatCount = 0,
                GoodCount = 0,
                PoorCount = 20,
                MissCount = 0,
                TotalNotes = 100,
                PlayingSkill = 72.0,
                GameSkill = 118.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.False(saved.FullCombo);
            Assert.Equal(1, saved.ClearCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_NewBestScoreWithLowerGameSkill_ShouldUpdateBestButNotHighSkill()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 800000,
                BestPerfect = 80,
                HighSkill = 160.0,
                SongSkill = 140.0,
                PlayCount = 5
            });

            var summary = new PerformanceSummary
            {
                Score = 850000,
                MaxCombo = 85,
                ClearFlag = true,
                PerfectCount = 85,
                GreatCount = 15,
                GoodCount = 0,
                PoorCount = 0,
                MissCount = 0,
                TotalNotes = 100,
                PlayingSkill = 78.625,
                GameSkill = 130.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(850000, saved.BestScore);
            Assert.Equal(85, saved.BestPerfect);
            Assert.Equal(85, saved.MaxCombo);
            Assert.True(saved.FullCombo);
            Assert.Equal(160.0, saved.HighSkill, 4);
            Assert.Equal(130.0, saved.SongSkill, 4);
            Assert.Equal(130.0, saved.LastSkillPoint, 4);
            Assert.Equal(6, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_ClearFlagTrue_ShouldIncrementClearCount()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore { ClearCount = 2, PlayCount = 3 });

            var summary = new PerformanceSummary
            {
                Score = 500000,
                MaxCombo = 30,
                ClearFlag = true,
                PerfectCount = 30,
                MissCount = 70,
                TotalNotes = 100,
                PlayingSkill = 25.5,
                GameSkill = 40.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(3, saved.ClearCount);
            Assert.Equal(4, saved.PlayCount);
        }

        [Fact]
        public async Task UpdateScoreAsync_WithPerformanceSummary_ShouldAppendScopedPlayHistory()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore { PlayCount = 0 });

            var summary = new PerformanceSummary
            {
                Score = 800000,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 80,
                GreatCount = 10,
                MaxCombo = 90,
                PlayingSkill = 91.25,
                GameSkill = 142.0
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            using var ctx = new SongDbContext(_options);
            var score = await ctx.SongScores.AsNoTracking().SingleAsync(s => s.ChartId == chart.Id);
            var row = await ctx.PerformanceHistory.AsNoTracking().SingleAsync(p => p.SongScoreId == score.Id);

            Assert.Equal(chart.SongId, row.SongId);
            Assert.Equal(1, row.DisplayOrder);
            Assert.Contains("Cleared (S: 91.25)", row.HistoryLine);
        }

        [Theory]
        [InlineData(0.345, "E", "0.35")]
        [InlineData(78.625, "A", "78.63")]
        public async Task UpdateScoreAsync_WithPerformanceSummary_ShouldFormatHistorySkillToTwoDecimals(
            double skill, string rank, string expectedText)
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore { PlayCount = 0 });

            var summary = new PerformanceSummary
            {
                Score = 700000,
                ClearFlag = true,
                TotalNotes = 100,
                PerfectCount = 78,
                GreatCount = 12,
                MaxCombo = 80,
                PlayingSkill = skill,
                GameSkill = 127.8
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            using var ctx = new SongDbContext(_options);
            var score = await ctx.SongScores.AsNoTracking().SingleAsync(s => s.ChartId == chart.Id);
            var row = await ctx.PerformanceHistory.AsNoTracking().SingleAsync(p => p.SongScoreId == score.Id);

            Assert.Contains($"({rank}: {expectedText})", row.HistoryLine);
        }

        [Fact]
        public async Task UpdateScoreAsync_WithSixPerformanceSummaries_ShouldKeepNewestFiveHistoryRows()
        {
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore { PlayCount = 0 });

            for (int i = 0; i < 6; i++)
            {
                await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, new PerformanceSummary
                {
                    Score = 100000 + i,
                    ClearFlag = i % 2 == 0,
                    TotalNotes = 100,
                    PerfectCount = 50 + i,
                    GreatCount = 10,
                    MaxCombo = 60 + i,
                    PlayingSkill = 70 + i,
                    GameSkill = 100 + i
                });
            }

            using var ctx = new SongDbContext(_options);
            var score = await ctx.SongScores.AsNoTracking().SingleAsync(s => s.ChartId == chart.Id);
            var rows = await ctx.PerformanceHistory.AsNoTracking()
                .Where(p => p.SongScoreId == score.Id)
                .OrderBy(p => p.DisplayOrder)
                .ToListAsync();

            Assert.Equal(5, rows.Count);
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, rows.Select(r => r.DisplayOrder).ToArray());
            Assert.DoesNotContain(rows, r => r.HistoryLine.StartsWith("1.", StringComparison.Ordinal));
            Assert.Contains(rows, r => r.HistoryLine.StartsWith("6.", StringComparison.Ordinal));
        }

        [Fact]
        public async Task UpdateScoreAsync_NewBestScoreWithoutFullCombo_ShouldPreserveExistingFullCombo()
        {
            // Regression: previously the code unconditionally assigned FullCombo on new best,
            // erasing a previously-earned full combo when the higher score had misses/poors.
            var chart = await SeedChartAsync();
            await SeedScoreAsync(chart.Id, new SongScore
            {
                BestScore = 800_000,
                FullCombo = true,
                PlayCount = 3
            });

            var summary = new PerformanceSummary
            {
                Score = 950_000,           // new best → enters the if-block
                ClearFlag = true,
                PerfectCount = 90,
                GreatCount = 5,
                GoodCount = 0,
                PoorCount = 3,             // not a full combo
                MissCount = 2,             // not a full combo
                MaxCombo = 90,
                TotalNotes = 100,
                PlayingSkill = 85.0,
                GameSkill = 140.0,
                ChartLevel = 78,
                ChartLevelDec = 33
            };

            await new SongScoreStore(_svc).UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            var saved = await LoadSavedScoreAsync(chart.Id);
            Assert.Equal(950_000, saved.BestScore);
            Assert.True(saved.FullCombo);   // preserved, not overwritten
        }
    }
}
