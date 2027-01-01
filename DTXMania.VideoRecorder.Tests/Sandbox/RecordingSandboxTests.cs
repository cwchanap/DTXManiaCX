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
            "AutoPlay.99=True",
            "LibraryUrl=Default"));

        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var rows = LoadSandboxRows(sandbox);

            Assert.Equal("True", rows["EnableGameApi"]);
            Assert.Equal(sandbox.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture), rows["GameApiPort"]);
            Assert.Equal(sandbox.ApiKey, rows["GameApiKey"]);
            // Full-lane AutoPlay is emitted as generated AutoPlay.{lane} rows:
            // the inherited bare AutoPlay key is stripped and lanes 0..9 are
            // overwritten, while unrecognized prefixed rows remain opaque.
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
            Assert.Equal("", rows["LibraryUrl"]);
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
        var sourceDatabaseBefore = ReadAllBytesShared(sourceDatabasePath);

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
                Assert.Equal(sourceDatabaseBefore, ReadAllBytesShared(sourceDatabasePath));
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
    public async Task DeleteOnSuccessAsync_WhenRunRootCannotBeDeleted_ShouldNotThrow()
    {
        // Best-effort cleanup: a locked temp file (e.g. still held briefly
        // after the game exits on Windows) must not fail the run. On Unix a
        // read-only appdata directory refuses the recursive delete; on
        // Windows the delete simply succeeds — both paths must not throw.
        var sourceRoot = CreateSourceRoot(BuildRows());
        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            if (!OperatingSystem.IsWindows() && Directory.Exists(sandbox.AppDataRoot))
            {
                File.SetUnixFileMode(
                    sandbox.AppDataRoot,
                    UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            await sandbox.DeleteOnSuccessAsync();
        }
        finally
        {
            if (sandbox is not null && Directory.Exists(sandbox.AppDataRoot))
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(
                        sandbox.AppDataRoot,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }

                Delete(sandbox.RunRoot);
            }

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
    public void Create_WhenSourceDatabaseIsLiveWal_ShouldReadWalRowsWithoutChangingSourceDataBytes()
    {
        // Design ruling ("allow WAL coordination"): SQLite read-only access
        // may create or update -shm as reader coordination, while the source
        // DB and WAL data stay byte-read-only. This fixture holds a REAL
        // writer open with a committed row that exists only in the WAL —
        // never checkpointed into the main database — then proves the
        // recorder sandbox receives that row plus the valid settings, and
        // that the source config.db and config.db-wal bytes are unchanged by
        // the read. -shm bytes are deliberately unasserted: coordination
        // writes there are allowed.
        var sourceRoot = Path.Combine(Path.GetTempPath(), "dtx-video-source", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sourceRoot);
        var databasePath = Path.Combine(sourceRoot, TestSourceConfigDatabase.DatabaseFileName);
        const string walOnlyKey = "WalOnlyProbeRow";
        var walOnlyValue = "wal-only-probe-" + Guid.NewGuid().ToString("N");
        var validRows = BuildRows();
        RecordingSandbox? sandbox = null;
        // Pooling=false and the writer stays open for the whole probe: with
        // an open writer the committed rows live in the WAL and no close-time
        // checkpoint can move them into the main database.
        var writer = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        writer.Open();
        try
        {
            using (var mode = writer.CreateCommand())
            {
                mode.CommandText = "PRAGMA journal_mode=WAL;";
                Assert.Equal("wal", (string)mode.ExecuteScalar()!);
            }

            using (var transaction = writer.BeginTransaction())
            {
                void Exec(string sql)
                {
                    using var command = writer.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = sql;
                    command.ExecuteNonQuery();
                }

                Exec("CREATE TABLE ConfigEntries (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);");
                Exec("PRAGMA user_version = 1;");
                using (var insert = writer.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = "INSERT INTO ConfigEntries (Key, Value) VALUES ($key, $value)";
                    var keyParameter = insert.Parameters.AddWithValue("$key", string.Empty);
                    var valueParameter = insert.Parameters.AddWithValue("$value", string.Empty);
                    foreach (var pair in validRows)
                    {
                        keyParameter.Value = pair.Key;
                        valueParameter.Value = pair.Value;
                        insert.ExecuteNonQuery();
                    }
                    keyParameter.Value = walOnlyKey;
                    valueParameter.Value = walOnlyValue;
                    insert.ExecuteNonQuery();
                }
                transaction.Commit();
            }

            // Sanity-prove the probe row is genuinely WAL-resident: its value
            // bytes appear in the -wal file but not in the main database,
            // otherwise the regression would pass without exercising WAL
            // coordination at all. Latin1 is byte-preserving for the search.
            var walPath = databasePath + "-wal";
            Assert.True(File.Exists(walPath), "WAL file must exist while the writer is open.");
            var dbBytesBefore = ReadAllBytesShared(databasePath);
            var walBytesBefore = ReadAllBytesShared(walPath);
            Assert.DoesNotContain(walOnlyValue, System.Text.Encoding.Latin1.GetString(dbBytesBefore));
            Assert.Contains(walOnlyValue, System.Text.Encoding.Latin1.GetString(walBytesBefore));

            sandbox = RecordingSandbox.Create(sourceRoot);
            var rows = LoadSandboxRows(sandbox);

            // The logical read through WAL coordination delivers the
            // WAL-resident row and the ordinary valid settings.
            Assert.Equal(walOnlyValue, rows[walOnlyKey]);
            Assert.Equal(validRows["ScrollSpeed"], rows["ScrollSpeed"]);
            Assert.Equal(validRows["SystemSkinRoot"], rows["SystemSkinRoot"]);
            // Recorder-owned overrides still apply on top.
            Assert.Equal("True", rows["EnableGameApi"]);

            // Source data files are byte-identical: neither the main database
            // nor the WAL was modified by the read. The -shm wal-index is
            // coordination memory and is intentionally not asserted.
            Assert.Equal(dbBytesBefore, ReadAllBytesShared(databasePath));
            Assert.Equal(walBytesBefore, ReadAllBytesShared(walPath));
        }
        finally
        {
            writer.Dispose();
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
        }
    }

    [Fact]
    public void Create_WhenClosedWalSourceHasNoWal_ShouldReadRowsWithoutWritingSourceData()
    {
        var sourceRows = BuildRows("ScrollSpeed=73", "PlaySpeedPercent=75", "EnableGameApi=False");
        var sourceRoot = CreateSourceRoot(sourceRows);
        var databasePath = Path.Combine(sourceRoot, TestSourceConfigDatabase.DatabaseFileName);
        var walPath = databasePath + "-wal";
        RecordingSandbox? sandbox = null;

        try
        {
            using (var writer = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString()))
            {
                writer.Open();
                using var command = writer.CreateCommand();
                command.CommandText = "PRAGMA journal_mode=WAL;";
                Assert.Equal("wal", (string)command.ExecuteScalar()!);
                command.CommandText = "UPDATE ConfigEntries SET Value = '97' WHERE Key = 'ScrollSpeed';";
                Assert.Equal(1, command.ExecuteNonQuery());
                Assert.True(File.Exists(walPath));
            }

            Assert.False(File.Exists(walPath));
            var dbBytesBefore = ReadAllBytesShared(databasePath);
            // SQLite header bytes 18 and 19 record WAL mode without reopening the source.
            Assert.Equal(2, dbBytesBefore[18]);
            Assert.Equal(2, dbBytesBefore[19]);

            sandbox = RecordingSandbox.Create(sourceRoot);
            var rows = LoadSandboxRows(sandbox);

            Assert.Equal("97", rows["ScrollSpeed"]);
            Assert.Equal(sourceRows["PlaySpeedPercent"], rows["PlaySpeedPercent"]);
            Assert.Equal(sourceRows["SongRoot.0"], rows["SongRoot.0"]);
            Assert.Equal(sourceRows["SystemSkinRoot"], rows["SystemSkinRoot"]);
            Assert.Equal(sourceRows["SkinPath"], rows["SkinPath"]);
            Assert.Equal("True", rows["EnableGameApi"]);
            Assert.Equal(dbBytesBefore, ReadAllBytesShared(databasePath));
            // SQLite may delete the sidecar on close; any retained WAL must be empty.
            if (File.Exists(walPath))
                Assert.Equal(0L, new FileInfo(walPath).Length);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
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

    /// <summary>
    /// Reads raw bytes of a file that a live SQLite writer holds open.
    /// Windows sharing validation is bidirectional: the requested share mode
    /// must tolerate access already granted to existing handles, and the
    /// writer holds the database/WAL open read-write. File.ReadAllBytes opens
    /// with FileShare.Read, so Windows rejects it with a sharing violation
    /// while the writer is live; FileShare.ReadWrite matches the sharing
    /// SQLite itself grants. POSIX ignores share modes entirely, which is why
    /// the unshared reads only failed on Windows.
    /// </summary>
    private static byte[] ReadAllBytesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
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

    private static void Delete(string path) => TestSourceConfigDatabase.DeleteDirectory(path);

    [Fact]
    public void CreateForRender_ShouldSeedCanonicalConfigWithoutReadingSource()
    {
        RecordingSandbox? sandbox = null;
        var songRoot = CreateSongRoot();
        // A source-looking directory with no config.db at all: render must
        // never read or inherit source config, so its absence is irrelevant.
        var decoySource = Path.Combine(Path.GetTempPath(), "dtx-video-decoy", Guid.NewGuid().ToString("N"));

        try
        {
            sandbox = RecordingSandbox.CreateForRender(songRoot);
            var rows = LoadSandboxRows(sandbox);

            Assert.Equal("Default", rows["SkinPath"]);
            Assert.Equal(Path.Combine(sandbox.AppDataRoot, "System"), rows["SystemSkinRoot"]);
            Assert.Equal(songRoot, rows["SongRoot.0"]);
            Assert.Equal("False", rows["UseBoxDefSkin"]);
            Assert.Equal("False", rows["VSyncWait"]);
            Assert.Equal("True", rows["NoFail"]);
            Assert.Equal("1280", rows["ScreenWidth"]);
            Assert.Equal("720", rows["ScreenHeight"]);
            Assert.Equal("False", rows["FullScreen"]);
            Assert.Equal("True", rows["EnableGameApi"]);
            Assert.Equal("100", rows["PlaySpeedPercent"]);
            Assert.Equal("0", rows["PitchSemitones"]);
            Assert.Equal("False", rows["Metronome"]);
            Assert.Equal("True", rows["ColorCodeLeftBass"]);
            Assert.Equal("", rows["LibraryUrl"]);
            Assert.False(rows.ContainsKey("ScrollSpeed"));
            for (var lane = 0; lane < 10; lane++)
                Assert.Equal("True", rows[$"AutoPlay.{lane}"]);
            Assert.False(rows.ContainsKey("AutoPlay"));
            Assert.False(string.IsNullOrWhiteSpace(rows["GameApiKey"]));
            Assert.True(int.TryParse(rows["GameApiPort"], out var port) && port is >= 1 and <= 65535);

            Assert.False(Directory.Exists(decoySource));
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(songRoot);
        }
    }

    [Fact]
    public void CreateForRender_ShouldOwnAbsoluteRawDirectoryUnderRunRoot()
    {
        RecordingSandbox? sandbox = null;
        var songRoot = CreateSongRoot();

        try
        {
            sandbox = RecordingSandbox.CreateForRender(songRoot);

            Assert.NotNull(sandbox.RawCaptureDirectory);
            Assert.True(Path.IsPathFullyQualified(sandbox.RawCaptureDirectory));
            Assert.True(Directory.Exists(sandbox.RawCaptureDirectory));
            Assert.StartsWith(
                sandbox.RunRoot + Path.DirectorySeparatorChar,
                sandbox.RawCaptureDirectory,
                StringComparison.Ordinal);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(songRoot);
        }
    }

    [Fact]
    public void CreateForRender_ShouldMintFreshCredentialsPerSandbox()
    {
        RecordingSandbox? first = null;
        RecordingSandbox? second = null;
        var songRoot = CreateSongRoot();

        try
        {
            first = RecordingSandbox.CreateForRender(songRoot);
            second = RecordingSandbox.CreateForRender(songRoot);

            Assert.NotEqual(first.RunRoot, second.RunRoot);
            Assert.NotEqual(first.ApiKey, second.ApiKey);
            // Ports are claimed per sandbox then released, so the second
            // allocation may legitimately reuse the first port: assert each
            // port's validity and its persisted config value, not inequality.
            Assert.InRange(first.ApiPort, 1, 65535);
            Assert.InRange(second.ApiPort, 1, 65535);
            Assert.Equal(
                first.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
                LoadSandboxRows(first)["GameApiPort"]);
            Assert.Equal(
                second.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
                LoadSandboxRows(second)["GameApiPort"]);
            Assert.NotEqual(first.RawCaptureDirectory, second.RawCaptureDirectory);
        }
        finally
        {
            if (first is not null)
                Delete(first.RunRoot);
            if (second is not null)
                Delete(second.RunRoot);
            Delete(songRoot);
        }
    }

    [Fact]
    public void CreateForRender_WithSkinAndScrollSpeed_ShouldSeedThemAndKeepTheRestCanonical()
    {
        RecordingSandbox? sandbox = null;
        var songRoot = CreateSongRoot();
        var skin = Path.Combine(Path.GetTempPath(), "dtx-video-skin", Guid.NewGuid().ToString("N"), "GALAXY WAVE JPN");

        try
        {
            sandbox = RecordingSandbox.CreateForRender(songRoot, skin, scrollSpeedPercent: 400);
            var rows = LoadSandboxRows(sandbox);

            Assert.Equal(skin, rows["SkinPath"]);
            Assert.Equal("400", rows["ScrollSpeed"]);
            Assert.Equal(Path.Combine(sandbox.AppDataRoot, "System"), rows["SystemSkinRoot"]);
            Assert.Equal("False", rows["UseBoxDefSkin"]);
            Assert.Equal("100", rows["PlaySpeedPercent"]);
            Assert.Equal("True", rows["NoFail"]);
            for (var lane = 0; lane < 10; lane++)
                Assert.Equal("True", rows[$"AutoPlay.{lane}"]);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(songRoot);
        }
    }

    [Fact]
    public void CreateForRender_WithRelativeSkin_ShouldReject()
    {
        var songRoot = CreateSongRoot();

        try
        {
            Assert.Throws<InvalidOperationException>(
                () => RecordingSandbox.CreateForRender(songRoot, Path.Combine("skins", "NX")));
        }
        finally
        {
            Delete(songRoot);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(125)]
    [InlineData(450)]
    public void CreateForRender_WithScrollSpeedOutsideTheGameSteps_ShouldReject(int percent)
    {
        var songRoot = CreateSongRoot();

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(
                () => RecordingSandbox.CreateForRender(songRoot, skinPath: null, scrollSpeedPercent: percent));

            Assert.Contains("--scroll-speed", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            Delete(songRoot);
        }
    }

    [Fact]
    public void CreateForRender_WhenSongRootMissing_ShouldReject()
    {
        var missing = Path.Combine(Path.GetTempPath(), "dtx-video-song-root", Guid.NewGuid().ToString("N"));

        Assert.Throws<InvalidOperationException>(
            () => RecordingSandbox.CreateForRender(missing));
    }

    [Fact]
    public void Create_RecordSandbox_ShouldHaveNoRawCaptureDirectory()
    {
        RecordingSandbox? sandbox = null;
        var sourceRoot = CreateSourceRoot();

        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);

            Assert.Null(sandbox.RawCaptureDirectory);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
        }
    }

    private static string CreateSongRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-video-song-root", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
