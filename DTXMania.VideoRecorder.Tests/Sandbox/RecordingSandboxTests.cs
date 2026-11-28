using DTXMania.VideoRecorder.Config;
using DTXMania.VideoRecorder.Sandbox;
using Microsoft.Data.Sqlite;

namespace DTXMania.VideoRecorder.Tests.Sandbox;

public sealed class RecordingSandboxTests
{
    private static IReadOnlyDictionary<string, string> LoadSandboxRows(RecordingSandbox sandbox) =>
        new SqliteConfigStore(sandbox.ConfigDatabasePath).Load();

    [Theory]
    [InlineData("Default")]
    [InlineData("default")]
    [InlineData(" DEFAULT ")]
    public void Create_DefaultSkinToken_ShouldSurviveUnchanged(string skinPath)
    {
        RecordingSandbox? sandbox = null;
        var sourceRoot = CreateSourceRoot(BuildRows($"SkinPath={skinPath}"));

        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);

            Assert.Equal(skinPath, LoadSandboxRows(sandbox)["SkinPath"]);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_NormalizedAbsolutePaths_ShouldSurviveUnchanged()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-video-source", Guid.NewGuid().ToString("N"));
        var songRoot1 = Path.Combine(root, "MoreSongs");
        var systemSkinRoot = Path.Combine(root, "System");
        var customSkinPath = Path.Combine(root, "Skins", "X");
        var sourceRoot = CreateSourceRoot(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SkinPath"] = customSkinPath,
            ["SongRoot.0"] = Path.Combine(root, "Songs"),
            ["SongRoot.1"] = songRoot1,
            ["SystemSkinRoot"] = systemSkinRoot
        });

        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var rows = LoadSandboxRows(sandbox);

            Assert.Equal(Path.Combine(root, "Songs"), rows["SongRoot.0"]);
            Assert.Equal(songRoot1, rows["SongRoot.1"]);
            Assert.Equal(systemSkinRoot, rows["SystemSkinRoot"]);
            Assert.Equal(customSkinPath, rows["SkinPath"]);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
        }
    }

    [Theory]
    [InlineData("SongRoot.0", "~/charts")]
    [InlineData("SkinPath", "Skins/X")]
    [InlineData("SystemSkinRoot", "System")]
    public void Create_RelativePath_ShouldRejectWithNormalizationGuidance(string key, string value)
    {
        var sourceRoot = CreateSourceRoot(BuildRows($"{key}={value}"));

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains($"Source config database key '{key}' is not normalized.", exception.Message);
            Assert.Contains("Open CX once and exit normally, then retry dtx-video.", exception.Message);
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WithoutSkinPathRow_ShouldRejectWithNormalizationGuidance()
    {
        // The contract requires a nonblank SkinPath (Default token or
        // absolute): an absent row must be rejected like a blank one, not
        // silently accepted.
        var rows = BuildRows();
        rows.Remove("SkinPath");
        var sourceRoot = CreateSourceRoot(rows);

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains("Source config database key 'SkinPath' is not normalized.", exception.Message);
            Assert.Contains("Open CX once and exit normally, then retry dtx-video.", exception.Message);
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithBlankSkinPath_ShouldRejectWithNormalizationGuidance(string skinPath)
    {
        var sourceRoot = CreateSourceRoot(BuildRows($"SkinPath={skinPath}"));

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains("Source config database key 'SkinPath' is not normalized.", exception.Message);
            Assert.Contains("Open CX once and exit normally, then retry dtx-video.", exception.Message);
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WithoutIndexedSongRoot_ShouldReject()
    {
        var rows = BuildRows();
        rows.Remove("SongRoot.0");
        var sourceRoot = CreateSourceRoot(rows);

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains("SongRoot", exception.Message);
            Assert.Contains("Open CX once and exit normally, then retry dtx-video.", exception.Message);
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WhenSourceDatabaseMissing_ShouldReject()
    {
        var sourceRoot = Path.Combine(Path.GetTempPath(), "dtx-video-source", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sourceRoot);

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains("Source config database was not found", exception.Message);
            Assert.Contains("config.db", exception.Message);
            Assert.Contains("Open CX once and exit normally, then retry dtx-video.", exception.Message);
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WhenSchemaVersionUnsupported_ShouldReject()
    {
        var sourceRoot = Path.Combine(Path.GetTempPath(), "dtx-video-source", Guid.NewGuid().ToString("N"));
        TestSourceConfigDatabase.Create(sourceRoot, BuildRows(), userVersion: 2);

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains("schema version", exception.Message);
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WhenConfigEntriesTableMissing_ShouldReject()
    {
        var sourceRoot = Path.Combine(Path.GetTempPath(), "dtx-video-source", Guid.NewGuid().ToString("N"));
        TestSourceConfigDatabase.Create(
            sourceRoot,
            BuildRows(),
            createConfigEntriesTable: false);

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains("ConfigEntries", exception.Message);
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_ShouldPreserveLiveUnownedSettingsAndOpaqueRows()
    {
        var sourceRoot = CreateSourceRoot(BuildRows(
            "ScrollSpeed=73",
            "PlaySpeedPercent=75",
            "PitchSemitones=-2",
            "VSyncWait=True",
            "Metronome=True",
            "Risky=7",
            "UnrelatedSetting=keep-this"));

        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var rows = LoadSandboxRows(sandbox);

            Assert.Equal("73", rows["ScrollSpeed"]);
            Assert.Equal("75", rows["PlaySpeedPercent"]);
            Assert.Equal("-2", rows["PitchSemitones"]);
            Assert.Equal("True", rows["VSyncWait"]);
            Assert.Equal("True", rows["Metronome"]);
            Assert.Equal("7", rows["Risky"]);
            // Opaque rows the recorder does not know pass through verbatim.
            Assert.Equal("keep-this", rows["UnrelatedSetting"]);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_ShouldOverrideOnlyRecorderOwnedKeys()
    {
        var sourceRoot = CreateSourceRoot(BuildRows(
            "EnableGameApi=False",
            "GameApiPort=1",
            "GameApiKey=source-key",
            "NoFail=False",
            "ScreenWidth=640",
            "ScreenHeight=480",
            "FullScreen=True",
            "AutoPlay=True",
            "AutoPlay.3=False",
            "AutoPlay.99=True"));

        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var rows = LoadSandboxRows(sandbox);

            Assert.Equal("True", rows["EnableGameApi"]);
            Assert.Equal(sandbox.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture), rows["GameApiPort"]);
            Assert.Equal(sandbox.ApiKey, rows["GameApiKey"]);
            // Full-lane AutoPlay is emitted as generated AutoPlay.{lane} rows;
            // inherited bare/stale rows are stripped so the sandbox database
            // carries only canonical rows.
            for (var lane = 0; lane < 10; lane++)
            {
                Assert.Equal("True", rows[$"AutoPlay.{lane}"]);
            }
            Assert.False(rows.ContainsKey("AutoPlay"));
            // Unrecognized prefixed rows are opaque: the game only parses
            // lanes 0..9, so AutoPlay.99 survives verbatim like any other
            // unknown setting instead of being stripped.
            Assert.Equal("True", rows["AutoPlay.99"]);
            Assert.Equal("True", rows["NoFail"]);
            Assert.Equal("1280", rows["ScreenWidth"]);
            Assert.Equal("720", rows["ScreenHeight"]);
            Assert.Equal("False", rows["FullScreen"]);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_ShouldWriteSandboxConfigDatabaseOnlyAndNeverTouchSourceDatabase()
    {
        var sourceRoot = CreateSourceRoot(BuildRows());
        var sourceDatabasePath = Path.Combine(sourceRoot, TestSourceConfigDatabase.DatabaseFileName);
        File.WriteAllText(Path.Combine(sourceRoot, "songs.db"), "database");
        File.WriteAllText(Path.Combine(sourceRoot, "songs.db-wal"), "wal");
        Directory.CreateDirectory(Path.Combine(sourceRoot, "Cache"));
        Directory.CreateDirectory(Path.Combine(sourceRoot, "CrashReports"));

        SqliteConnection.ClearAllPools();
        var sourceDatabaseBefore = File.ReadAllBytes(sourceDatabasePath);

        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var files = Directory.GetFiles(sandbox.AppDataRoot, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(sandbox.AppDataRoot, path))
                .ToArray();

            // Exactly one artifact: the seeded sandbox config.db. No bootstrap
            // Config.ini exists anywhere in the sandbox.
            Assert.Equal(new[] { "config.db" }, files);
            Assert.False(File.Exists(Path.Combine(sandbox.AppDataRoot, "Config.ini")));
            Assert.True(File.Exists(sourceDatabasePath));
            Assert.True(Directory.Exists(Path.Combine(sourceRoot, "Cache")));
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            SqliteConnection.ClearAllPools();
            try
            {
                // Source-database assertions run after cleanup completes, but
                // sourceRoot deletion must still happen if they fail.
                Assert.Equal(sourceDatabaseBefore, File.ReadAllBytes(sourceDatabasePath));
                Assert.False(File.Exists(sourceDatabasePath + "-wal"));
                Assert.False(File.Exists(sourceDatabasePath + "-shm"));
            }
            finally
            {
                Delete(sourceRoot);
            }
        }
    }

    [Fact]
    public async Task DeleteOnSuccessAsync_AfterWriteAndRead_ShouldDeleteRunRootWithoutPooledHandleCleanup()
    {
        var sourceRoot = CreateSourceRoot(BuildRows());
        try
        {
            var sandbox = RecordingSandbox.Create(sourceRoot);
            Assert.True(Directory.Exists(sandbox.RunRoot));

            // Exercise BOTH handle kinds on the sandbox database before the
            // deletion: Create already wrote it, and this read-only load is
            // the same access pattern the compatibility round-trip performs.
            var rows = LoadSandboxRows(sandbox);
            Assert.Equal("True", rows["NoFail"]);

            // No SqliteConnection.ClearAllPools() before the assertion: the
            // shared store disables pooling, so ordinary read/write disposal
            // must already have released every handle. If pooling silently
            // turns back on, this deletion fails on locked files instead of
            // being masked by an explicit pool clear.
            await sandbox.DeleteOnSuccessAsync();

            Assert.False(Directory.Exists(sandbox.RunRoot));
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WhenFailureOccursAfterRunRootCreation_ShouldLeaveRunRootForDiagnostics()
    {
        var sourceRoot = CreateSourceRoot(BuildRows());
        string? runRoot = null;

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() =>
                RecordingSandbox.CreateForTests(
                    sourceRoot,
                    createdRunRoot =>
                    {
                        runRoot = createdRunRoot;
                        throw new InvalidOperationException("injected post-create failure");
                    }));

            Assert.Equal("injected post-create failure", exception.Message);
            Assert.NotNull(runRoot);
            Assert.True(Directory.Exists(runRoot));
            Assert.True(Directory.Exists(Path.Combine(runRoot!, "appdata")));
        }
        finally
        {
            if (runRoot is not null)
                Delete(runRoot);
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WhenSourceDatabaseIsWalMode_ShouldRejectWithoutTouchingSidecars()
    {
        // WAL-mode sources are rejected before any SQLite open: opening a WAL
        // database even read-only physically creates -wal/-shm (or writes
        // reader marks into an existing -shm), violating the recorder's
        // never-modify-source guarantee. The game never writes WAL mode, so
        // this only refuses out-of-band converted databases. This fixture is
        // a cleanly closed WAL database: no sidecars exist yet, so their
        // continued absence proves the rejection happens before any open.
        var sourceRoot = Path.Combine(Path.GetTempPath(), "dtx-video-source", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sourceRoot);
        var databasePath = Path.Combine(sourceRoot, TestSourceConfigDatabase.DatabaseFileName);
        using (var connection = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using (var mode = connection.CreateCommand())
            {
                mode.CommandText = "PRAGMA journal_mode=WAL;";
                Assert.Equal("wal", (string)mode.ExecuteScalar()!);
            }
            using (var setup = connection.CreateCommand())
            {
                setup.CommandText =
                    "CREATE TABLE ConfigEntries (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);" +
                    "PRAGMA user_version = 1;" +
                    "INSERT INTO ConfigEntries (Key, Value) VALUES ('ScreenWidth', '1280');";
                setup.ExecuteNonQuery();
            }
        }

        Assert.False(File.Exists(databasePath + "-wal"));
        Assert.False(File.Exists(databasePath + "-shm"));
        var sourceBytesBefore = File.ReadAllBytes(databasePath);
        var directoryBefore = Directory.GetFiles(sourceRoot).OrderBy(path => path, StringComparer.Ordinal).ToArray();

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => RecordingSandbox.Create(sourceRoot));

            Assert.Contains("WAL", exception.Message);
            Assert.Contains("journal_mode=DELETE", exception.Message);
            // The rejection happened before any SQLite open: no sidecars were
            // created, the main database is byte-identical and the directory
            // contents are exactly what they were.
            Assert.False(File.Exists(databasePath + "-wal"));
            Assert.False(File.Exists(databasePath + "-shm"));
            Assert.Equal(sourceBytesBefore, File.ReadAllBytes(databasePath));
            Assert.Equal(
                directoryBefore,
                Directory.GetFiles(sourceRoot).OrderBy(path => path, StringComparer.Ordinal).ToArray());
        }
        finally
        {
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_RollbackJournalSource_ShouldLeaveNoSourceSidecarFiles()
    {
        // The in-contract case: rollback-journal sources (the only kind the
        // game writes) gain no -wal/-shm sidecars from the read-only load.
        var sourceRoot = CreateSourceRoot(BuildRows());
        var databasePath = Path.Combine(sourceRoot, TestSourceConfigDatabase.DatabaseFileName);

        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);

            Assert.False(File.Exists(databasePath + "-wal"));
            Assert.False(File.Exists(databasePath + "-shm"));
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
        }
    }

    private static string CreateSourceRoot(Dictionary<string, string>? rows = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-video-source", Guid.NewGuid().ToString("N"));
        TestSourceConfigDatabase.Create(root, rows ?? BuildRows());
        return root;
    }

    private static Dictionary<string, string> BuildRows(params string[] overrides)
    {
        var fixtureRoot = Path.Combine(Path.GetTempPath(), "dtx-video-config-fixture");
        return TestSourceConfigDatabase.BuildValidRows(fixtureRoot, overrides);
    }

    private static void Delete(string path)
    {
        // RecordingSandbox.Create opens a read-only SqliteConnection to
        // <sourceRoot>/config.db via SourceConfigDatabase.Load (Pooling=false,
        // so the native handle releases on dispose). TestSourceConfigDatabase
        // also uses Pooling=false, but ClearAllPools() is kept as a safety net
        // in case any other pooled connection lingers in the AppDomain.
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }
}
