using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Test.TestData;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace DTXMania.Test.Song
{
    [Trait("Category", "Unit")]
    public class SongQueryServiceRecentPlaysTests : IDisposable
    {
        private sealed class SqlCaptureInterceptor : DbCommandInterceptor
        {
            public List<string> Statements { get; } = new();

            public override InterceptionResult<DbDataReader> ReaderExecuting(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result)
            {
                Statements.Add(command.CommandText);
                return base.ReaderExecuting(command, eventData, result);
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                Statements.Add(command.CommandText);
                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }
        }

        private readonly SongDatabase _db;
        private readonly string _dbPath;
        private readonly string _chartsRoot;

        public SongQueryServiceRecentPlaysTests()
        {
            _dbPath = Path.Combine(Path.GetTempPath(), $"recent_db_{Guid.NewGuid()}.db");
            _chartsRoot = Path.Combine(Path.GetTempPath(), $"recent_charts_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_chartsRoot);
            _db = new SongDatabase(_dbPath);
        }

        public void Dispose()
        {
            _db?.Dispose();
            if (File.Exists(_dbPath))
            {
                try { File.Delete(_dbPath); } catch { /* ignore */ }
            }
            try
            {
                if (Directory.Exists(_chartsRoot))
                    Directory.Delete(_chartsRoot, true);
            }
            catch { /* ignore */ }
        }

        // One played PerformanceSummary: a cleared run whose save stamps
        // LastPlayedAt = UtcNow through the live score-save path.
        private static PerformanceSummary CreatePlaySummary(int score)
        {
            return new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                PlaySpeedPercent = 100,
                Score = score,
                MaxCombo = 100,
                ClearFlag = true,
                PerfectCount = 100,
                TotalNotes = 100,
                PlayingSkill = 90.0,
                GameSkill = 90.0,
                ChartLevel = 30,
                CompletionReason = CompletionReason.SongComplete,
            };
        }

        // The recent-play SQL lives on SongQueryService since HPA-801 Task 7;
        // these tests exercise it directly over a real SQLite database.
        private SongQueryService CreateQueryService(
            SongDatabase? database = null,
            Func<string[]>? currentSearchPathsSnapshot = null)
        {
            database ??= _db;
            return new SongQueryService(
                database,
                new SongHierarchyBuilder(
                    new SongCatalogStore(database),
                    new SongDefinitionReader(),
                    SongRootPolicy.ForCurrentPlatform(),
                    BundledSongs.Root),
                currentSearchPathsSnapshot: currentSearchPathsSnapshot,
                readsAsNeverInitialized: () => false);
        }

        private static async Task<(SqliteConnection Connection, DbContextOptions<SongDbContext> Options)>
            CreateInMemorySchemaAsync(SqlCaptureInterceptor? capture = null)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var builder = new DbContextOptionsBuilder<SongDbContext>()
                .UseSqlite(connection);
            if (capture != null)
                builder.AddInterceptors(capture);
            var options = builder.Options;
            using (var schema = new SongDbContext(options))
                await schema.Database.EnsureCreatedAsync();
            return (connection, options);
        }

        private static DTXMania.Game.Lib.Song.Entities.Song PlayedSong(
            string title, string filePath, DateTime playedAt)
        {
            var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = title, Artist = "A" };
            var chart = new SongChart
            {
                Song = song,
                FilePath = filePath,
                HasDrumChart = true,
                DrumLevel = 30,
                DifficultyLevel = 30,
            };
            chart.Scores.Add(new SongScore
            {
                Instrument = EInstrumentPart.DRUMS,
                PlaySpeedPercent = 100,
                LastPlayedAt = playedAt,
                PlayCount = 1,
            });
            song.Charts.Add(chart);
            return song;
        }

        private static void WriteChartFile(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(path, "#TITLE: T\n#DLEVEL: 30\n");
        }

        // Adds a song with one drum chart and records a play (sets LastPlayedAt = UtcNow).
        private async Task<int> AddAndPlayAsync(string title)
        {
            var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = title, Artist = "A" };
            var chart = new SongChart { FilePath = $"/c/{Guid.NewGuid():N}.dtx", HasDrumChart = true, DrumLevel = 30 };
            await _db.SeedSongAsync(song, chart);
            var stored = (await new SongCatalogStore(_db).GetSongsAsync()).Single(s => s.Title == title);
            var chartId = stored.Charts.Single().Id;
            await new SongScoreStore(_db).UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, CreatePlaySummary(100000));
            return stored.Id;
        }

        // A chart on disk: the Recent queries leave charts whose file is gone
        // out of the ranking and the rows (DTXCX-96 section 3).
        private string NewChartFile()
        {
            var path = Path.Combine(_chartsRoot, $"{Guid.NewGuid():N}.dtx");
            WriteChartFile(path);
            return path;
        }

        // Adds a song with one real chart file and records a play; returns the
        // chart id and its file path so a test can delete the file.
        private async Task<(int ChartId, string FilePath)> AddPlayedSongWithFileAsync(string title)
        {
            var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = title, Artist = "A" };
            var chart = new SongChart { FilePath = NewChartFile(), HasDrumChart = true, DrumLevel = 30 };
            await _db.SeedSongAsync(song, chart);
            var stored = (await new SongCatalogStore(_db).GetSongsAsync()).Single(s => s.Title == title);
            var chartId = stored.Charts.Single().Id;
            await new SongScoreStore(_db).UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, CreatePlaySummary(100000));
            return (chartId, chart.FilePath);
        }

        [Fact]
        public async Task GetRecentlyPlayedSongsAsync_OrdersByMostRecentFirst()
        {
            await _db.InitializeDatabaseAsync();
            await AddAndPlayAsync("First");
            await Task.Delay(50);
            await AddAndPlayAsync("Second");
            await Task.Delay(50);
            await AddAndPlayAsync("Third");

            var recent = await CreateQueryService().GetRecentlyPlayedSongsAsync(20);

            Assert.Equal(new[] { "Third", "Second", "First" }, recent.Select(s => s.Title).ToArray());
        }

        // Stronger ordering guard: insertion order diverges from recency order.
        // Inserts A,B,C (ascending recency), then replays A so it becomes most recent.
        // Expected: A,C,B — the client-side reorder loop (which compensates for the
        // IN query's unordered delivery) is essential for this to pass.
        [Fact]
        public async Task GetRecentlyPlayedSongsAsync_WhenRecencyDivergesFromInsertionOrder_StillCorrect()
        {
            await _db.InitializeDatabaseAsync();
            var idA = await AddAndPlayAsync("A");
            await Task.Delay(50);
            var idB = await AddAndPlayAsync("B");
            await Task.Delay(50);
            var idC = await AddAndPlayAsync("C");
            await Task.Delay(50);

            // Replay A so it becomes the most recent, diverging from insertion order.
            await new SongScoreStore(_db).UpdateScoreAsync(
                (await new SongCatalogStore(_db).GetSongsAsync()).Single(s => s.Id == idA).Charts.Single().Id,
                EInstrumentPart.DRUMS, CreatePlaySummary(200000));

            var recent = await CreateQueryService().GetRecentlyPlayedSongsAsync(20);

            Assert.Equal(new[] { "A", "C", "B" }, recent.Select(s => s.Title).ToArray());
        }

        [Fact]
        public async Task GetRecentlyPlayedSongsAsync_ExcludesNeverPlayedSongs()
        {
            await _db.InitializeDatabaseAsync();
            await AddAndPlayAsync("Played");
            // A song with a chart but no recorded play:
            var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = "Unplayed", Artist = "A" };
            await _db.SeedSongAsync(song, new SongChart { FilePath = "/c/unplayed.dtx", HasDrumChart = true, DrumLevel = 20 });

            var recent = await CreateQueryService().GetRecentlyPlayedSongsAsync(20);

            Assert.Single(recent);
            Assert.Equal("Played", recent[0].Title);
        }

        [Fact]
        public async Task GetRecentlyPlayedSongsAsync_RespectsLimit()
        {
            await _db.InitializeDatabaseAsync();
            for (int i = 0; i < 25; i++)
            {
                await AddAndPlayAsync($"Song {i:D2}");
                await Task.Delay(2);
            }

            var recent = await CreateQueryService().GetRecentlyPlayedSongsAsync(20);

            Assert.Equal(20, recent.Count);
        }

        [Fact]
        public async Task GetRecentlyPlayedSongsAsync_GroupsMultiChartSongIntoSingleRow()
        {
            await _db.InitializeDatabaseAsync();
            // One song with two drum charts (two difficulties of the same song).
            var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = "Multi", Artist = "A" };
            var bas = new SongChart { Song = song, FilePath = "/c/multi-bas.dtx", HasDrumChart = true, DrumLevel = 30 };
            var adv = new SongChart { Song = song, FilePath = "/c/multi-adv.dtx", HasDrumChart = true, DrumLevel = 60 };
            using (var ctx = _db.CreateContext())
            {
                ctx.Songs.Add(song);
                ctx.SongCharts.AddRange(bas, adv);
                await ctx.SaveChangesAsync();
            }
            var charts = (await new SongCatalogStore(_db).GetSongsAsync()).Single(s => s.Title == "Multi")
                .Charts.OrderBy(c => c.DrumLevel).ToArray();

            // Play the easier chart, then later the harder chart.
            await new SongScoreStore(_db).UpdateScoreAsync(charts[0].Id, EInstrumentPart.DRUMS, CreatePlaySummary(50000));
            await Task.Delay(50);
            await new SongScoreStore(_db).UpdateScoreAsync(charts[1].Id, EInstrumentPart.DRUMS, CreatePlaySummary(90000));

            var recent = await CreateQueryService().GetRecentlyPlayedSongsAsync(20);

            Assert.Single(recent);
            Assert.Equal("Multi", recent[0].Title);
            Assert.Equal(2, recent[0].Charts.Count);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-100)]
        public async Task GetRecentlyPlayedSongsAsync_WithNonPositiveLimit_ReturnsEmptyList(int limit)
        {
            await _db.InitializeDatabaseAsync();
            // Add a played song so the database is non-empty; the guard should still
            // short-circuit before any query is issued.
            await AddAndPlayAsync("Played");

            var recent = await CreateQueryService().GetRecentlyPlayedSongsAsync(limit);

            Assert.Empty(recent);
        }

        [Fact]
        public async Task MissingFileProbe_WithActiveRoots_ShouldScopeItsQueryToThoseRoots()
        {
            var capture = new SqlCaptureInterceptor();
            var (connection, options) = await CreateInMemorySchemaAsync(capture);
            using (connection)
            {
                var activeRoot = Path.Combine(_chartsRoot, "Active");
                var inactiveRoot = Path.Combine(_chartsRoot, "Inactive");
                var activePath = Path.Combine(activeRoot, "active.dtx");
                var inactivePath = Path.Combine(inactiveRoot, "inactive.dtx");
                WriteChartFile(activePath);
                WriteChartFile(inactivePath);
                using (var seed = new SongDbContext(options))
                {
                    seed.Songs.AddRange(
                        PlayedSong("Active", activePath, DateTime.UtcNow.AddMinutes(-2)),
                        PlayedSong("Inactive", inactivePath, DateTime.UtcNow));
                    await seed.SaveChangesAsync();
                }
                capture.Statements.Clear();

                var database = new SongDatabase(options);
                var nodes = await CreateQueryService(
                    database,
                    () => new[] { activeRoot }).GetRecentlyPlayedNodesAsync(20);

                Assert.Single(nodes);
                Assert.Equal("Active", nodes[0].Title);
                var probeSql = capture.Statements.Count > 1 ? capture.Statements[1] : null;
                Assert.True(
                    probeSql != null && probeSql.Contains("json_each", StringComparison.OrdinalIgnoreCase),
                    "The missing-file probe should be limited to active chart IDs. Captured SQL:\n" +
                    string.Join("\n---\n", capture.Statements));
            }
        }

        [Fact]
        public async Task MissingFileProbe_WhenNoActiveChart_ShouldNotRun()
        {
            var (connection, options) = await CreateInMemorySchemaAsync();
            using (connection)
            {
                var activeRoot = Path.Combine(_chartsRoot, "EmptyActive");
                var inactivePath = Path.Combine(_chartsRoot, "InactiveEmpty", "inactive.dtx");
                Directory.CreateDirectory(activeRoot);
                WriteChartFile(inactivePath);
                using (var seed = new SongDbContext(options))
                {
                    seed.Songs.Add(PlayedSong("Inactive", inactivePath, DateTime.UtcNow));
                    await seed.SaveChangesAsync();
                }

                var contextCreations = 0;
                var database = new SongDatabase(options, () =>
                {
                    contextCreations++;
                    return new SongDbContext(options);
                });
                var nodes = await CreateQueryService(
                    database,
                    () => new[] { activeRoot }).GetRecentlyPlayedNodesAsync(20);

                Assert.Empty(nodes);
                Assert.True(
                    contextCreations <= 2,
                    $"Expected no separate missing-file probe context when no chart is active; created {contextCreations}.");
            }
        }

        // After the latest song is deleted, Recent with a limit of 1 shows the
        // second one (DTXCX-96 section 3).
        [Fact]
        public async Task GetRecentlyPlayedNodesAsync_WhenTheLatestSongIsDeleted_ShouldShowTheNextOne()
        {
            await _db.InitializeDatabaseAsync();
            await AddPlayedSongWithFileAsync("First");
            await Task.Delay(50);
            var latest = await AddPlayedSongWithFileAsync("Second");

            File.Delete(latest.FilePath);

            var nodes = await CreateQueryService().GetRecentlyPlayedNodesAsync(limit: 1);

            Assert.Single(nodes);
            Assert.Equal("First", nodes[0].Title);
        }

        // A deleted chart that was played last no longer ranks its song first:
        // the song's recency falls back to its remaining charts (DTXCX-96 section 3).
        [Fact]
        public async Task GetRecentlyPlayedNodesAsync_WhenADeletedChartWasPlayedLast_ShouldNotRankItsSongFirst()
        {
            await _db.InitializeDatabaseAsync();
            var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = "Multi", Artist = "A" };
            var bas = new SongChart { Song = song, FilePath = NewChartFile(), HasDrumChart = true, DrumLevel = 30 };
            var adv = new SongChart { Song = song, FilePath = NewChartFile(), HasDrumChart = true, DrumLevel = 60 };
            using (var ctx = _db.CreateContext())
            {
                ctx.Songs.Add(song);
                ctx.SongCharts.AddRange(bas, adv);
                await ctx.SaveChangesAsync();
            }
            var charts = (await new SongCatalogStore(_db).GetSongsAsync()).Single(s => s.Title == "Multi")
                .Charts.OrderBy(c => c.DrumLevel).ToArray();
            var scoreStore = new SongScoreStore(_db);
            await scoreStore.UpdateScoreAsync(charts[0].Id, EInstrumentPart.DRUMS, CreatePlaySummary(50000));
            await Task.Delay(50);
            await AddPlayedSongWithFileAsync("Other");
            await Task.Delay(50);
            // The multi song's second chart was played last, then deleted.
            await scoreStore.UpdateScoreAsync(charts[1].Id, EInstrumentPart.DRUMS, CreatePlaySummary(90000));
            File.Delete(adv.FilePath);

            var nodes = await CreateQueryService().GetRecentlyPlayedNodesAsync(20);

            Assert.Equal(new[] { "Other", "Multi" }, nodes.Select(node => node.Title).ToArray());
            Assert.Single(nodes[1].DatabaseSong!.Charts);
            Assert.Equal(bas.FilePath, nodes[1].DatabaseSong!.Charts.Single().FilePath);
        }
    }
}
