using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Test.TestData;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using Xunit;

namespace DTXMania.Test.Song
{
    [Trait("Category", "Unit")]
    public sealed class SongDatabaseSchemaVersionTests : IDisposable
    {
        private readonly string _tempRoot;
        private readonly string _dbPath;

        public SongDatabaseSchemaVersionTests()
        {
            _tempRoot = Path.Combine(
                Path.GetTempPath(),
                "DTXManiaCX_Tests",
                nameof(SongDatabaseSchemaVersionTests),
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            _dbPath = Path.Combine(_tempRoot, "songs.db");
        }

        public void Dispose()
        {
            SqliteTestPools.ClearForFile(_dbPath);
            SqliteTestPools.ClearForFile(Path.Combine(_tempRoot, "config.db"));
            try
            {
                if (Directory.Exists(_tempRoot))
                    Directory.Delete(_tempRoot, recursive: true);
            }
            catch
            {
            }
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenFresh_ShouldCreateSchemaMetadataAndStampVersion()
        {
            using var service = new SongDatabase(_dbPath);

            await service.InitializeDatabaseAsync();

            Assert.Equal(
                SongDatabase.CurrentSongSchemaVersion,
                await ReadUserVersionAsync(_dbPath));
            foreach (var table in new[]
            {
                "Songs",
                "SongCharts",
                "SongScores",
                "SongHierarchy",
                "PerformanceHistory",
                "ScoreSaveReceipts",
                "__EnumerationMetadata"
            })
            {
                Assert.Equal(1, await TableCountAsync(_dbPath, table));
            }
            Assert.Equal(0, await TableCountAsync(_dbPath, "__DatabaseVersion"));

            using var context = service.CreateContext();
            var receiptType = context.Model.FindEntityType(typeof(ScoreSaveReceipt));
            Assert.NotNull(receiptType);
            Assert.Equal(
                nameof(ScoreSaveReceipt.RunId),
                Assert.Single(receiptType!.FindPrimaryKey()!.Properties).Name);
            Assert.Equal(
                100,
                receiptType.FindProperty(nameof(ScoreSaveReceipt.PlaySpeedPercent))!
                    .GetDefaultValue());
            Assert.Equal(
                DeleteBehavior.SetNull,
                Assert.Single(receiptType.GetForeignKeys()).DeleteBehavior);
            Assert.Contains(
                receiptType.GetIndexes(),
                index => !index.IsUnique
                    && index.Properties.Select(property => property.Name)
                        .SequenceEqual(new[] { nameof(ScoreSaveReceipt.SongScoreId) }));
        }

        [Fact]
        public async Task InitializeDatabaseAsync_JapaneseTitleAndPath_ShouldRoundTrip()
        {
            using var service = new SongDatabase(_dbPath);
            await service.InitializeDatabaseAsync();

            var songFolder = Path.Combine(_tempRoot, "楽曲");
            Directory.CreateDirectory(songFolder);
            var chartPath = Path.Combine(songFolder, "桜色のメロディ.dtx");
            await File.WriteAllTextAsync(chartPath, "#TITLE:桜色のメロディ");

            await service.SeedSongAsync(
                new SongEntity
                {
                    Title = "桜色のメロディ",
                    Artist = "夢見るドラマー",
                    Genre = "和風ポップ"
                },
                new SongChart
                {
                    FilePath = chartPath,
                    HasDrumChart = true,
                    DrumLevel = 45
                });

            var stored = Assert.Single(await new SongCatalogStore(service).GetSongsAsync());
            Assert.Equal("桜色のメロディ", stored.Title);
            Assert.Equal("夢見るドラマー", stored.Artist);
            var storedChart = Assert.Single(stored.Charts);
            Assert.Equal(chartPath, storedChart.FilePath);
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenReopeningCurrentVersion_ShouldPreserveLibraryState()
        {
            var watermark = new DateTime(2026, 11, 7, 12, 0, 0, DateTimeKind.Utc);
            var canonicalRoot = SongPathIdentity.Normalize(_tempRoot);
            int songId;
            int chartId;

            using (var first = new CountingPurgeService(_dbPath))
            {
                await first.InitializeDatabaseAsync();

                var chartPath = Path.Combine(_tempRoot, "retain.dtx");
                await File.WriteAllTextAsync(chartPath, "#TITLE:Retain Me");
                var chart = new SongChart
                {
                    FilePath = chartPath,
                    HasDrumChart = true,
                    DrumLevel = 50
                };
                songId = await first.SeedSongAsync(
                    new SongEntity { Title = "Retain Me", Artist = "Keeper" },
                    chart);
                chartId = chart.Id;
                await CreateQueryService(first).SetBookmarkAsync(songId, true);
                await new SongScoreStore(first).UpdateScoreAsync(
                    chartId,
                    EInstrumentPart.DRUMS,
                    new PerformanceSummary
                    {
                        RunId = Guid.NewGuid(),
                        PlaySpeedPercent = 100,
                        Score = 900_000,
                        MaxCombo = 100,
                        ClearFlag = true,
                        PerfectCount = 100,
                        TotalNotes = 100,
                        PlayingSkill = 95.0,
                        GameSkill = 95.0,
                        ChartLevel = 50,
                        CompletionReason = CompletionReason.SongComplete,
                    });

                using (var context = first.CreateContext())
                {
                    var score = await context.SongScores
                        .SingleAsync(saved => saved.ChartId == chartId);
                    score.BestRank = 95;
                    context.PerformanceHistory.Add(new PerformanceHistory
                    {
                        SongId = songId,
                        SongScoreId = score.Id,
                        PerformedAt = watermark,
                        HistoryLine = "retained run",
                        DisplayOrder = 0
                    });
                    await context.SaveChangesAsync();
                }

                Assert.True(await new SongCatalogStore(first).SetEnumerationWatermarkAtomicallyAsync(
                    watermark, new[] { canonicalRoot }));
                await new SongCatalogStore(first).SetRejectedChartCountsAsync(
                    new Dictionary<string, int> { [canonicalRoot] = 3 });
            }

            using (var second = new CountingPurgeService(_dbPath))
            {
                await second.InitializeDatabaseAsync();

                Assert.Equal(0, second.PurgeCalls);
                Assert.Equal(
                    SongDatabase.CurrentSongSchemaVersion,
                    await ReadUserVersionAsync(_dbPath));

                var songs = await new SongCatalogStore(second).GetSongsAsync();
                var reloaded = Assert.Single(songs, saved => saved.Id == songId);
                Assert.True(reloaded.IsBookmarked);
                var reloadedChart = Assert.Single(reloaded.Charts);
                var score = Assert.Single(
                    reloadedChart.Scores,
                    saved => saved.Instrument == EInstrumentPart.DRUMS);
                Assert.Equal(900_000, score.BestScore);
                Assert.Equal(95, score.BestRank);
                Assert.Equal(1, score.PlayCount);
                Assert.Equal(1, score.ClearCount);
                Assert.True(score.FullCombo);
                // The summary save also records its own run line; the seeded
                // retained run must survive the reopen alongside it.
                Assert.Contains(
                    score.PerformanceHistory,
                    entry => entry.HistoryLine == "retained run");

                Assert.Equal(
                    watermark,
                    await new SongCatalogStore(second).GetLastSuccessfulEnumerationUtcAsync());
                Assert.Equal(
                    watermark,
                    await new SongCatalogStore(second).GetLastSuccessfulEnumerationUtcAsync(canonicalRoot));
                Assert.Equal(
                    3,
                    await new SongCatalogStore(second).GetRejectedChartCountAsync(new[] { canonicalRoot }));
            }
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenVersionIsLegacyZero_ShouldPurgeOnceAndRebuild()
        {
            await CreateLegacyVersionZeroDatabaseAsync();

            using var service = new CountingPurgeService(_dbPath);
            await service.InitializeDatabaseAsync();

            Assert.Equal(1, service.PurgeCalls);
            Assert.Equal(
                SongDatabase.CurrentSongSchemaVersion,
                await ReadUserVersionAsync(_dbPath));
            Assert.Equal(0, await TableCountAsync(_dbPath, "__DatabaseVersion"));
            Assert.Equal(0, await TableCountAsync(_dbPath, "LegacySentinel"));
            Assert.Equal(0, await ScalarAsync(_dbPath, "SELECT COUNT(*) FROM Songs"));
            Assert.Equal(1, await TableCountAsync(_dbPath, "__EnumerationMetadata"));

            var songId = await service.SeedSongAsync(
                new SongEntity { Title = "Rebuilt", Artist = "Fresh" },
                new SongChart
                {
                    FilePath = Path.Combine(_tempRoot, "rebuilt.dtx"),
                    HasDrumChart = true,
                    DrumLevel = 40
                });
            var songs = await new SongCatalogStore(service).GetSongsAsync();
            Assert.Single(songs, saved => saved.Id == songId);
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenVersionOneDatabase_ShouldPurgeOnceAndPreserveV2OnReopen()
        {
            // HPA-732: songs.db v1 -> v2 adds SongCharts.DrumLaneNoteCounts.
            // The purge/recreate policy (no migration) drops scores, bookmarks,
            // history and receipts; chart files and config.db stay untouched.
            var chartPath = Path.Combine(_tempRoot, "legacy.dtx");
            await File.WriteAllTextAsync(chartPath, "#TITLE:Legacy");
            var configPath = Path.Combine(_tempRoot, "config.db");
            var configStore = new SqliteConfigStore(configPath);
            configStore.Save(new Dictionary<string, string>
            {
                ["SongRoot.0"] = _tempRoot
            });

            // Seed a real v1-shaped database; its library state must not
            // survive. EnsureCreated produces the current schema and EF
            // persists the song/chart, then the v2-only DrumLaneNoteCounts
            // column is dropped so SongCharts matches what v1 actually
            // stored — stamping user_version on a v2-shaped file would not
            // exercise the real upgrade path.
            var legacyOptions = new DbContextOptionsBuilder<SongDbContext>()
                .UseSqlite($"Data Source={_dbPath}")
                .Options;
            await using (var context = new SongDbContext(legacyOptions))
            {
                await context.Database.EnsureCreatedAsync();
                var song = new SongEntity { Title = "V1 Song", Artist = "Old" };
                song.Charts.Add(new SongChart
                {
                    Song = song,
                    FilePath = chartPath,
                    HasDrumChart = true,
                    DrumLevel = 30,
                    DrumNoteCount = 4
                });
                context.Songs.Add(song);
                await context.SaveChangesAsync();
            }
            await ExecuteSqlAsync(
                "ALTER TABLE SongCharts DROP COLUMN DrumLaneNoteCounts");
            await ExecuteSqlAsync(SongDatabase.EnumerationMetadataTableDdl);
            await ExecuteSqlAsync("PRAGMA user_version = 1");

            // Fixture fidelity: the legacy file must really lack the v2
            // column, otherwise the purge assertion below proves nothing.
            Assert.Equal(
                0,
                await ScalarAsync(
                    _dbPath,
                    "SELECT COUNT(*) FROM pragma_table_info('SongCharts') " +
                    "WHERE name = 'DrumLaneNoteCounts'"));

            using (var first = new CountingPurgeService(_dbPath))
            {
                await first.InitializeDatabaseAsync();

                Assert.Equal(1, first.PurgeCalls);
                Assert.Equal(
                    SongDatabase.CurrentSongSchemaVersion,
                    await ReadUserVersionAsync(_dbPath));
                Assert.Equal(0, await ScalarAsync(_dbPath, "SELECT COUNT(*) FROM Songs"));
            }

            // Seed v2 data; a later initialization must preserve it untouched.
            int songId;
            using (var second = new CountingPurgeService(_dbPath))
            {
                await second.InitializeDatabaseAsync();
                Assert.Equal(0, second.PurgeCalls);

                songId = await second.SeedSongAsync(
                    new SongEntity { Title = "V2 Song", Artist = "New" },
                    new SongChart
                    {
                        FilePath = Path.Combine(_tempRoot, "v2.dtx"),
                        HasDrumChart = true,
                        DrumLevel = 40,
                        DrumNoteCount = 55,
                        DrumLaneNoteCounts = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }
                    });
            }

            using (var third = new CountingPurgeService(_dbPath))
            {
                await third.InitializeDatabaseAsync();
                Assert.Equal(0, third.PurgeCalls);

                var songs = await new SongCatalogStore(third).GetSongsAsync();
                var reloaded = Assert.Single(songs, saved => saved.Id == songId);
                var chart = Assert.Single(reloaded.Charts);
                Assert.Equal(
                    new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 },
                    chart.DrumLaneNoteCounts);
            }

            Assert.Equal("#TITLE:Legacy", await File.ReadAllTextAsync(chartPath));
            Assert.Equal(_tempRoot, configStore.Load()["SongRoot.0"]);
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenVersionMismatch_ShouldPurgeAndRebuild()
        {
            using (var first = new SongDatabase(_dbPath))
            {
                await first.InitializeDatabaseAsync();
                await first.SeedSongAsync(
                    new SongEntity { Title = "Old Data", Artist = "Old" },
                    new SongChart
                    {
                        FilePath = Path.Combine(_tempRoot, "old.dtx"),
                        HasDrumChart = true,
                        DrumLevel = 30
                    });
            }
            await ExecuteSqlAsync("PRAGMA user_version = 999");

            using var service = new CountingPurgeService(_dbPath);
            await service.InitializeDatabaseAsync();

            Assert.Equal(1, service.PurgeCalls);
            Assert.Equal(
                SongDatabase.CurrentSongSchemaVersion,
                await ReadUserVersionAsync(_dbPath));
            Assert.Equal(0, await ScalarAsync(_dbPath, "SELECT COUNT(*) FROM Songs"));
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenFileIsNotSqlite_ShouldPurgeAndRebuild()
        {
            await File.WriteAllTextAsync(_dbPath, "not a SQLite database");

            using var service = new CountingPurgeService(_dbPath);
            await service.InitializeDatabaseAsync();

            Assert.Equal(1, service.PurgeCalls);
            Assert.Equal(
                SongDatabase.CurrentSongSchemaVersion,
                await ReadUserVersionAsync(_dbPath));
            Assert.True(await service.CanConnectAsync());
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenDatabaseCorruptInLaterPages_ShouldPurgeAndRebuild()
        {
            using (var first = new SongDatabase(_dbPath))
            {
                await first.InitializeDatabaseAsync();
                for (int i = 0; i < 20; i++)
                {
                    await first.SeedSongAsync(
                        new SongEntity { Title = $"Song {i}", Artist = "Artist" },
                        new SongChart
                        {
                            FilePath = Path.Combine(_tempRoot, $"song_{i}.dtx"),
                            HasDrumChart = true,
                            DrumLevel = 30
                        });
                }
            }
            SqliteTestPools.ClearForFile(_dbPath);

            // Corrupt database pages beyond page 1 header (header is at offset 0-100)
            await using (var fileStream = new FileStream(_dbPath, FileMode.Open, FileAccess.ReadWrite))
            {
                Assert.True(fileStream.Length > 4096, "Database should have multiple pages");
                fileStream.Seek(4096, SeekOrigin.Begin);
                var garbage = new byte[512];
                Array.Fill<byte>(garbage, 0xFF);
                await fileStream.WriteAsync(garbage);
            }

            // Verify user_version header on page 1 is still 1
            Assert.Equal(
                SongDatabase.CurrentSongSchemaVersion,
                await ReadUserVersionAsync(_dbPath));

            using var service = new CountingPurgeService(_dbPath);
            await service.InitializeDatabaseAsync();

            Assert.Equal(1, service.PurgeCalls);
            Assert.Equal(
                SongDatabase.CurrentSongSchemaVersion,
                await ReadUserVersionAsync(_dbPath));
            Assert.True(await service.CanConnectAsync());
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenProbeFailsWithNonCorruptionError_ShouldPropagate()
        {
            using (var first = new SongDatabase(_dbPath))
            {
                await first.InitializeDatabaseAsync();
            }

            var probeError = new IOException("simulated permission failure");
            using var service = new CountingPurgeService(
                _dbPath,
                readVersion: () => throw probeError);

            var thrown = await Assert.ThrowsAsync<IOException>(
                () => service.InitializeDatabaseAsync());

            Assert.Same(probeError, thrown);
            Assert.Equal(0, service.PurgeCalls);
            Assert.Equal(
                SongDatabase.CurrentSongSchemaVersion,
                await ReadUserVersionAsync(_dbPath));
            Assert.Throws<InvalidOperationException>(() => service.CreateContext());
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenPurgeFails_ShouldPropagateWithoutInitialization()
        {
            await CreateLegacyVersionZeroDatabaseAsync();

            var deleteError = new IOException("simulated delete failure");
            using var service = new CountingPurgeService(
                _dbPath,
                purgeBehavior: () => Task.FromException(deleteError));

            var thrown = await Assert.ThrowsAsync<IOException>(
                () => service.InitializeDatabaseAsync());

            Assert.Same(deleteError, thrown);
            Assert.Equal(1, service.PurgeCalls);
            Assert.True(File.Exists(_dbPath));
            Assert.Equal(0, await ReadUserVersionAsync(_dbPath));
            Assert.Throws<InvalidOperationException>(() => service.CreateContext());
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenDatabasePathIsDirectory_ShouldPropagateWithoutDeleting()
        {
            var directoryDbPath = Path.Combine(_tempRoot, "not-a-db");
            Directory.CreateDirectory(directoryDbPath);

            using var service = new SongDatabase(directoryDbPath);
            var exception = await Record.ExceptionAsync(
                () => service.InitializeDatabaseAsync());

            Assert.NotNull(exception);
            Assert.True(Directory.Exists(directoryDbPath));
            Assert.Throws<InvalidOperationException>(() => service.CreateContext());
        }

        [Fact]
        public async Task InitializeDatabaseAsync_WhenResettingSongDatabase_ShouldLeaveConfigDatabaseUntouched()
        {
            var configPath = Path.Combine(_tempRoot, "config.db");
            var configStore = new SqliteConfigStore(configPath);
            configStore.Save(new Dictionary<string, string>
            {
                ["SongRoot.0"] = _tempRoot,
                ["GameApiPort"] = "3777"
            });

            await CreateLegacyVersionZeroDatabaseAsync();
            using var service = new SongDatabase(_dbPath);
            await service.InitializeDatabaseAsync();

            var entries = configStore.Load();
            Assert.Equal(_tempRoot, entries["SongRoot.0"]);
            Assert.Equal("3777", entries["GameApiPort"]);
        }

        [Fact]
        public async Task CurrentSongSchemaHash_WhenSchemaChanges_ShouldFailWithBumpInstruction()
        {
            Assert.Equal(2, SongDatabase.CurrentSongSchemaVersion);

            var options = new DbContextOptionsBuilder<SongDbContext>()
                .UseSqlite("Data Source=:memory:")
                .Options;
            await using var context = new SongDbContext(options);
            var createScript = context.Database.GenerateCreateScript()
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var metadataDdl = SongDatabase.EnumerationMetadataTableDdl
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(createScript + metadataDdl)));

            Assert.True(
                hash == ExpectedSongSchemaHash,
                "schema changed → bump CurrentSongSchemaVersion and update hash " +
                $"(expected {ExpectedSongSchemaHash}, actual {hash})");
        }

        private const string ExpectedSongSchemaHash =
            "0B6CC3747CBB8B5BAD5F1ED6A460C0F87029B57EF29A94A115FA358F921D8DB1";

        private async Task CreateLegacyVersionZeroDatabaseAsync()
        {
            var options = new DbContextOptionsBuilder<SongDbContext>()
                .UseSqlite($"Data Source={_dbPath}")
                .Options;

            await using (var context = new SongDbContext(options))
            {
                await context.Database.EnsureCreatedAsync();
                context.Songs.Add(new SongEntity
                {
                    Title = "Legacy Song",
                    Artist = "Legacy Artist"
                });
                await context.SaveChangesAsync();
            }

            await ExecuteSqlAsync(@"
                CREATE TABLE __DatabaseVersion (
                    Feature TEXT PRIMARY KEY,
                    Version INTEGER NOT NULL,
                    AppliedAt TEXT NOT NULL)");
            await ExecuteSqlAsync("CREATE TABLE LegacySentinel (Id INTEGER PRIMARY KEY)");

            Assert.Equal(0, await ReadUserVersionAsync(_dbPath));
        }

        // Bookmark read/toggle SQL lives on SongQueryService since HPA-801 Task 7.
        private static SongQueryService CreateQueryService(SongDatabase database) => new(
            database,
            new SongHierarchyBuilder(
                new SongCatalogStore(database),
                new SongDefinitionReader(),
                SongRootPolicy.ForCurrentPlatform(),
                BundledSongs.Root),
            readsAsNeverInitialized: () => false);

        private static async Task<long> ReadUserVersionAsync(string databasePath)
        {
            SqliteTestPools.ClearForFile(databasePath);
            await using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Pooling = false
                }.ToString());
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version;";
            return (long)(await command.ExecuteScalarAsync())!;
        }

        private Task<long> TableCountAsync(string databasePath, string table) =>
            ScalarAsync(
                databasePath,
                $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{table}'");

        private static async Task<long> ScalarAsync(string databasePath, string sql)
        {
            SqliteTestPools.ClearForFile(databasePath);
            await using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Pooling = false
                }.ToString());
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return (long)(await command.ExecuteScalarAsync())!;
        }

        private async Task ExecuteSqlAsync(string sql)
        {
            SqliteTestPools.ClearForFile(_dbPath);
            await using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = _dbPath,
                    Pooling = false
                }.ToString());
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        private sealed class CountingPurgeService : SongDatabase
        {
            private readonly Func<long>? _readVersion;
            private readonly Func<Task>? _purgeBehavior;
            private readonly Func<bool>? _fileExists;

            public CountingPurgeService(
                string databasePath,
                Func<long>? readVersion = null,
                Func<Task>? purgeBehavior = null,
                Func<bool>? fileExists = null)
                : base(databasePath)
            {
                _readVersion = readVersion;
                _purgeBehavior = purgeBehavior;
                _fileExists = fileExists;
            }

            public int PurgeCalls { get; private set; }

            internal override bool InitializationDatabaseFileExists() =>
                _fileExists?.Invoke() ?? base.InitializationDatabaseFileExists();

            internal override Task<long> ReadSchemaVersionOrMismatchAsync() =>
                _readVersion != null
                    ? Task.FromResult(_readVersion())
                    : base.ReadSchemaVersionOrMismatchAsync();

            public override async Task PurgeDatabaseAsync()
            {
                PurgeCalls++;
                if (_purgeBehavior != null)
                {
                    await _purgeBehavior();
                    return;
                }
                await base.PurgeDatabaseAsync();
            }
        }
    }
}
