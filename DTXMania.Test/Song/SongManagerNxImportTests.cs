using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Test.TestData;
using Microsoft.EntityFrameworkCore;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using Xunit;

namespace DTXMania.Test.Song
{
    [Trait("Category", "Unit")]
    public class SongManagerNxImportTests : IDisposable
    {
        private readonly string _root;
        private readonly string _dbPath;
        private readonly SongLibrary _manager;

        public SongManagerNxImportTests()
        {
            _root = Path.Combine(Path.GetTempPath(), $"nximport_{Guid.NewGuid()}");
            Directory.CreateDirectory(_root);
            _dbPath = Path.Combine(_root, "songs.db");
            _manager = new SongLibrary(new SongDatabase(_dbPath));
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { }
        }

        /// <summary>
        /// The initialized database service is stored in a private field swapped
        /// under the manager lock; tests read it via the established reflection
        /// seam after the test-only DatabaseService accessor was removed
        /// (HPA-801 Decision 0).
        /// </summary>
        private SongDatabase ManagerDatabaseService => _manager.Database;


        /// <summary>
        /// Writes a chart with a sibling NX score.ini whose 10-chip records hit
        /// <paramref name="perfect"/> Perfects. NX's own Score value is a fixed number
        /// the import must not use: CX re-derives 100,000 points per Perfect here.
        /// </summary>
        private string WriteChartAndScore(string fileName, int playCount, int perfect, bool withScoreIni = true)
        {
            var dtxPath = Path.Combine(_root, fileName);
            File.WriteAllText(dtxPath, "; dummy chart");
            if (withScoreIni)
            {
                File.WriteAllText(dtxPath + ".score.ini",
                    "[File]\n" +
                    $"PlayCountDrums={playCount}\nClearCountDrums={playCount}\nBestRankDrums=1\n" +
                    "[HiScore.Drums]\n" +
                    $"Score=958247\nPerfect={perfect}\nMaxCombo={perfect}\nTotalChips=10\nUseMIDIIN=1\n" +
                    "[HiSkill.Drums]\nSkill=100.0\n" +
                    "[LastPlay.Drums]\n" +
                    $"Score=958247\nPerfect={perfect}\nTotalChips=10\nSkill=100.0\nDateTime=5/15/2026 5:54:24 PM\n");
            }
            return dtxPath;
        }

        private async Task<int> SeedChartAsync(string dtxPath, string title)
        {
            var db = ManagerDatabaseService!;
            using var ctx = db.CreateContext();
            var chart = new SongChart
            {
                Song = new SongEntity { Title = title },
                FilePath = dtxPath,
                HasDrumChart = true,
                DrumLevel = 50
            };
            ctx.SongCharts.Add(chart);
            await ctx.SaveChangesAsync();
            return chart.Id;
        }

        [Fact]
        public async Task SiblingIniPresent_ShouldImportDrumScore()
        {
            Assert.True(await _manager.InitializeAsync());
            var dtx = WriteChartAndScore("mas.dtx", playCount: 79, perfect: 9);
            var chartId = await SeedChartAsync(dtx, "Against The Wind");

            var result = await _manager.Scores.ImportNxScoresAsync();

            Assert.Equal(1, result.Scanned);
            Assert.Equal(1, result.Imported);

            using var ctx = ManagerDatabaseService!.CreateContext();
            var s = ctx.SongScores.AsNoTracking().First(x => x.ChartId == chartId);
            Assert.Equal(900000, s.BestScore); // CX scale, not NX's 958247
            Assert.Equal(900000, s.LastScore);
            Assert.Equal(79, s.PlayCount);
        }

        [Fact]
        public async Task Reimport_ShouldGiveTheBestBackToTheNxRunAWorseCxRunTook()
        {
            // Before scores were re-derived, a worse CX clear (850000 on CX's scale)
            // beat the imported NX best stored on NX's lower scale and took it over.
            Assert.True(await _manager.InitializeAsync());
            var dtx = WriteChartAndScore("taken.dtx", playCount: 3, perfect: 9);
            var chartId = await SeedChartAsync(dtx, "Taken Over");
            var cxPlayedAt = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
            using (var seed = ManagerDatabaseService!.CreateContext())
            {
                seed.SongScores.Add(new SongScore
                {
                    ChartId = chartId,
                    Instrument = EInstrumentPart.DRUMS,
                    BestScore = 850000,
                    BestPerfect = 8,
                    BestGood = 1,
                    BestMiss = 1,
                    PlayCount = 4,
                    ClearCount = 4,
                    NxImportedPlayCount = 3,
                    NxImportedClearCount = 3,
                    LastScore = 850000,
                    LastPlayedAt = cxPlayedAt,
                });
                await seed.SaveChangesAsync();
            }

            await _manager.Scores.ImportNxScoresAsync();
            await _manager.Scores.ImportNxScoresAsync();

            using var ctx = ManagerDatabaseService!.CreateContext();
            var s = ctx.SongScores.AsNoTracking().Single(x => x.ChartId == chartId);
            Assert.Equal(900000, s.BestScore);
            Assert.Equal(9, s.BestPerfect);
            Assert.Equal(0, s.BestGood);
            Assert.Equal(0, s.BestMiss);
            Assert.Equal(4, s.PlayCount);       // nothing counted twice
            Assert.Equal(4, s.ClearCount);
            Assert.Equal(850000, s.LastScore);  // the newer CX play stays the last play
            Assert.Equal(cxPlayedAt, DateTime.SpecifyKind(s.LastPlayedAt!.Value, DateTimeKind.Utc));
        }

        [Fact]
        public async Task ChartsWithoutScoreIni_ShouldBeSkipped()
        {
            Assert.True(await _manager.InitializeAsync());
            var dtx = WriteChartAndScore("no.dtx", 0, 0, withScoreIni: false);
            await SeedChartAsync(dtx, "Lonely");

            var result = await _manager.Scores.ImportNxScoresAsync();

            Assert.Equal(1, result.Scanned);
            Assert.Equal(0, result.Imported);
            Assert.Equal(1, result.Skipped);
        }

        [Fact]
        public async Task RepeatedRun_ShouldNotInflatePlayCount()
        {
            Assert.True(await _manager.InitializeAsync());
            var dtx = WriteChartAndScore("mas.dtx", playCount: 79, perfect: 9);
            var chartId = await SeedChartAsync(dtx, "Against The Wind");

            await _manager.Scores.ImportNxScoresAsync();
            await _manager.Scores.ImportNxScoresAsync();

            using var ctx = ManagerDatabaseService!.CreateContext();
            var s = ctx.SongScores.AsNoTracking().First(x => x.ChartId == chartId);
            Assert.Equal(79, s.PlayCount);
        }

        [Fact]
        public async Task NoDatabaseService_ShouldReturnEmptyResult()
        {
            // Do not initialize the database service.
            var result = await _manager.Scores.ImportNxScoresAsync();
            Assert.Equal(0, result.Scanned);
            Assert.Equal(0, result.Imported);
            Assert.Equal(0, result.Skipped);
            Assert.Equal(0, result.Errors);
            Assert.True(result.DbUnavailable);
        }

        [Fact]
        public async Task ChartWithEmptyFilePath_ShouldBeSkipped()
        {
            Assert.True(await _manager.InitializeAsync());
            using var ctx = ManagerDatabaseService!.CreateContext();
            var chart = new SongChart
            {
                Song = new SongEntity { Title = "Ghost" },
                FilePath = "",
                HasDrumChart = true,
                DrumLevel = 50
            };
            ctx.SongCharts.Add(chart);
            await ctx.SaveChangesAsync();

            var result = await _manager.Scores.ImportNxScoresAsync();

            Assert.Equal(1, result.Scanned);
            Assert.Equal(0, result.Imported);
            Assert.Equal(1, result.Skipped);
        }

        [Fact]
        public async Task StaleChart_DeletedFileWithScoreIni_ShouldBeSkipped()
        {
            // Simulate a chart whose .dtx was deleted but .score.ini remains on disk.
            Assert.True(await _manager.InitializeAsync());
            var dtx = WriteChartAndScore("stale.dtx", playCount: 30, perfect: 7);
            await SeedChartAsync(dtx, "Deleted Song");

            // Delete the chart file but leave the .score.ini
            File.Delete(dtx);
            Assert.False(File.Exists(dtx));
            Assert.True(File.Exists(dtx + ".score.ini"));

            var result = await _manager.Scores.ImportNxScoresAsync();

            Assert.Equal(1, result.Scanned);
            Assert.Equal(0, result.Imported);
            Assert.Equal(1, result.Skipped);
        }

        [Fact]
        public async Task CanceledToken_ShouldThrowOperationCanceledException()
        {
            Assert.True(await _manager.InitializeAsync());
            var cts = new System.Threading.CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => _manager.Scores.ImportNxScoresAsync(cancellationToken: cts.Token));
        }

        private sealed class ImmediateProgress : IProgress<NxImportProgress>
        {
            public readonly System.Collections.Generic.List<NxImportProgress> Reports = new();
            public void Report(NxImportProgress value) => Reports.Add(value);
        }

        [Fact]
        public async Task ProgressReporter_ShouldReceiveUpdates()
        {
            Assert.True(await _manager.InitializeAsync());
            var dtx = WriteChartAndScore("prog.dtx", playCount: 10, perfect: 5);
            await SeedChartAsync(dtx, "Progress Song");

            var progress = new ImmediateProgress();

            await _manager.Scores.ImportNxScoresAsync(progress);

            Assert.NotEmpty(progress.Reports);
            var last = progress.Reports[^1];
            Assert.Equal(1, last.Scanned);
            Assert.Equal(1, last.Imported);
            Assert.Equal(0, last.Skipped);
            Assert.Equal("prog.dtx", last.CurrentFile);
        }

        [Fact]
        public async Task MultipleCharts_ShouldImportAllWithoutMemoryLeak()
        {
            // Verify that ChangeTracker.Clear() after each successful merge
            // does not break multi-chart imports.
            Assert.True(await _manager.InitializeAsync());
            var dtx1 = WriteChartAndScore("chart1.dtx", playCount: 10, perfect: 5);
            var dtx2 = WriteChartAndScore("chart2.dtx", playCount: 20, perfect: 6);
            var dtx3 = WriteChartAndScore("chart3.dtx", playCount: 30, perfect: 7);
            var id1 = await SeedChartAsync(dtx1, "Song A");
            var id2 = await SeedChartAsync(dtx2, "Song B");
            var id3 = await SeedChartAsync(dtx3, "Song C");

            var result = await _manager.Scores.ImportNxScoresAsync();

            Assert.Equal(3, result.Scanned);
            Assert.Equal(3, result.Imported);
            Assert.Equal(0, result.Errors);

            using var ctx = ManagerDatabaseService!.CreateContext();
            var s1 = ctx.SongScores.AsNoTracking().First(x => x.ChartId == id1);
            var s2 = ctx.SongScores.AsNoTracking().First(x => x.ChartId == id2);
            var s3 = ctx.SongScores.AsNoTracking().First(x => x.ChartId == id3);
            Assert.Equal(500000, s1.BestScore);
            Assert.Equal(600000, s2.BestScore);
            Assert.Equal(700000, s3.BestScore);
            Assert.Equal(10, s1.PlayCount);
            Assert.Equal(20, s2.PlayCount);
            Assert.Equal(30, s3.PlayCount);
        }
    }
}
