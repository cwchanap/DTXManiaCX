using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Test.TestData;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;

namespace DTXMania.Test.Config
{
    /// <summary>
    /// Pins the DB-authoritative contract of <see cref="ConfigManager"/>:
    /// DB read when present; a missing DB creates defaults even beside an
    /// ignored stale Config.ini; invalid DB fails loudly; obsolete rows are
    /// ignored and not re-emitted; deferred saves and immediate song-root
    /// saves target the SQLite store.
    /// </summary>
    [Collection("AppPaths")]
    [Trait("Category", "Unit")]
    public sealed class ConfigManagerSqlitePersistenceTests : IDisposable
    {
        private readonly string _root;
        private readonly string? _previousAppDataRoot;

        public ConfigManagerSqlitePersistenceTests()
        {
            _root = Path.Combine(
                Path.GetTempPath(),
                "dtx-config-sqlite-pins-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);

            // Sandbox the app-data root: LoadConfig normalization resolves and
            // creates default app-data directories (System skin root, managed
            // songs root); without this those would land in the real user
            // app-data directory.
            _previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _root);
        }

        public void Dispose()
        {
            SqliteTestPools.ClearForFile(DbPath);
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _previousAppDataRoot);
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // Best effort; temp dirs are cleaned by the OS.
            }
        }

        private string DbPath => Path.Combine(_root, "config.db");
        private string IniPath => Path.Combine(_root, "Config.ini");

        private ConfigManager CreateManager(string? baseDir = null) =>
            new(DbPath, baseDir: baseDir);

        [Fact]
        public void LoadConfig_WithStaleIniAndNoDatabase_ShouldIgnoreIniAndCreateDefaults()
        {
            // A stale legacy INI next to the database location is neither read
            // nor deleted: the game creates default rows regardless of it.
            File.WriteAllText(IniPath, string.Join('\n', new[]
            {
                "[System]",
                "DTXPath=/tmp/stale-dtx-root",
                "[Display]",
                "ScreenWidth=1024",
                "ScreenHeight=600",
                "[Game]",
                "RandomFromSubBox=1",
                "AutoPlay=1",
            }));
            var iniBytesBefore = File.ReadAllBytes(IniPath);
            var logger = new Mock<ILogger<ConfigManager>>();

            var manager = new ConfigManager(DbPath, logger: logger.Object);
            manager.LoadConfig();

            logger.Verify(l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) =>
                    v!.ToString()!.Contains("Config.ini", StringComparison.Ordinal) &&
                    v.ToString()!.Contains("ignored", StringComparison.OrdinalIgnoreCase) &&
                    v.ToString()!.Contains(DbPath, StringComparison.Ordinal)),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
            Assert.Equal(1280, manager.Config.ScreenWidth);
            Assert.Equal(720, manager.Config.ScreenHeight);
            Assert.False(manager.Config.RandomSelectFromSubBox);
            Assert.Empty(manager.Config.AutoPlayLanes);
            var rows = ReadRows();
            Assert.Equal("1280", rows["ScreenWidth"]);
            Assert.False(rows.ContainsKey("DTXPath"));
            Assert.False(rows.ContainsKey("RandomFromSubBox"));
            Assert.False(rows.ContainsKey("AutoPlay"));
            // The stale INI is left exactly as it was: never read, never deleted.
            Assert.Equal(iniBytesBefore, File.ReadAllBytes(IniPath));
        }

        [Fact]
        public void LoadConfig_WithObsoleteRowsInDatabase_ShouldIgnoreAndNotReemit()
        {
            // Obsolete legacy aliases seeded directly in the database are ignored
            // on load and dropped from the next written snapshot.
            new SqliteConfigStore(DbPath).Save(new Dictionary<string, string>
            {
                ["ScreenWidth"] = "1024",
                ["DTXPath"] = "/tmp/obsolete-dtx-root",
                ["RandomFromSubBox"] = "1",
                ["AutoPlay"] = "true",
            });

            var manager = CreateManager();
            manager.LoadConfig();

            // DTXPath is not a song-root source: no SongRoot.N rows exist, so the
            // managed default applies instead of the obsolete row's path.
            Assert.Equal(1024, manager.Config.ScreenWidth);
            Assert.False(manager.Config.RandomSelectFromSubBox);
            Assert.Empty(manager.Config.AutoPlayLanes);
            Assert.DoesNotContain(manager.Config.SongRoots, root => root.Contains("obsolete-dtx-root", StringComparison.Ordinal));

            // Trigger a save and verify the obsolete rows were not re-emitted.
            manager.Set(ConfigSettings.NoFail, !manager.Config.NoFail);
            manager.FlushPendingSave();
            var rows = ReadRows();
            Assert.False(rows.ContainsKey("DTXPath"));
            Assert.False(rows.ContainsKey("RandomFromSubBox"));
            Assert.False(rows.ContainsKey("AutoPlay"));
        }

        private IReadOnlyDictionary<string, string> ReadRows() =>
            new SqliteConfigStore(DbPath).Load();

        private static HashSet<int> GetAutoPlayLanes(ConfigManager manager)
        {
            var property = typeof(ConfigData).GetProperty("AutoPlayLanes");
            Assert.NotNull(property);
            return Assert.IsType<HashSet<int>>(property!.GetValue(manager.Config));
        }

        private static void InvokeAutoPlayMutation(ConfigManager manager, string methodName, params object[] arguments)
        {
            var method = typeof(ConfigManager).GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(method);
            method!.Invoke(manager, arguments);
        }

        private static bool HasPendingSave(ConfigManager manager) =>
            ReflectionHelpers.GetPrivateField<bool>(manager, "_hasPendingSave");

        // ── 2.1 pins ──────────────────────────────────────────────────────

        [Fact]
        public void LoadConfig_WithNoDbAndNoIni_ShouldLoadDefaultsAndCreateDb()
        {
            var manager = CreateManager();

            manager.LoadConfig();

            Assert.True(File.Exists(DbPath), "First launch must create the config database.");
            Assert.Equal(1280, manager.Config.ScreenWidth);
            Assert.Equal(720, manager.Config.ScreenHeight);
            Assert.Equal(ScrollSpeedRange.Default, manager.Config.ScrollSpeed);
            Assert.Equal(ConfigManager.DefaultSkinPathToken, manager.Config.SkinPath);

            var rows = ReadRows();
            Assert.Equal("1280", rows["ScreenWidth"]);
            Assert.Equal("720", rows["ScreenHeight"]);
            Assert.Equal(ConfigManager.DefaultSkinPathToken, rows["SkinPath"]);
        }



        [Fact]
        public void LoadConfig_WithInvalidDbVersion_ShouldFailWithoutIniFallback()
        {
            // Seed a VALID v1 store first, then bump the version: without a
            // valid schema the load would fail on the missing ConfigEntries
            // table and the test would not prove version rejection.
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["ScrollSpeed"] = "250" });
            WriteDatabaseWithUserVersion(DbPath, 2);
            File.WriteAllText(IniPath, "[Display]\nScreenWidth=1920\n");

            var manager = CreateManager();

            var exception = Assert.Throws<InvalidOperationException>(() => manager.LoadConfig());
            Assert.Contains("schema version", exception.Message);
        }


        [Fact]
        public void LoadConfig_WhenNormalizationCorrectsSongRoots_ShouldPersistCorrectionToDb()
        {
            // A NUL character is an illegal path character; normalization must
            // discard the entry, fall back to the managed default, and persist
            // the corrected root so the malformed row does not survive a reload.
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["SongRoot.0"] = "bad\0root" });

            var manager = CreateManager();
            manager.LoadConfig();

            var rows = ReadRows();
            Assert.True(rows.TryGetValue("SongRoot.0", out var correctedRoot));
            Assert.Equal(
                Path.GetFullPath(Path.Combine(_root, "DTXFiles")),
                Path.GetFullPath(correctedRoot!));
        }

        [Fact]
        public void LoadConfig_WithNoDatabaseAndUnwritableDbDestination_ShouldFailLoudly()
        {
            // Deterministically unwritable destination: the database path is
            // an existing directory, so the first-create snapshot save cannot
            // open a database file there. Swallowing this would run the game
            // with no store at all (MarkDirty refuses to persist before a
            // successful load/first-create), silently losing every edit.
            File.WriteAllText(IniPath, "[Display]\nScreenWidth=1920\n");
            Directory.CreateDirectory(DbPath);

            var manager = CreateManager();

            Assert.ThrowsAny<Exception>(() => manager.LoadConfig());
        }

        [Fact]
        public void LoadConfig_WhenCorrectionSaveFailsOnLoadedStore_ShouldRemainPendingAndRetryOnFlush()
        {
            // Seed a store whose SongRoot.0 needs a normalization correction,
            // then make the database file read-only: the load (read-only
            // open) succeeds, but the correction save inside LoadConfig must
            // fail — without silently dropping the correction.
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["SongRoot.0"] = "bad\0root" });
            SqliteTestPools.ClearForFile(DbPath);
            File.SetAttributes(DbPath, FileAttributes.ReadOnly);

            var manager = CreateManager();
            manager.LoadConfig();

            // In-memory values were corrected despite the failed save.
            var correctedRoot = Path.GetFullPath(Path.Combine(_root, "DTXFiles"));
            Assert.Equal(correctedRoot, Path.GetFullPath(manager.Config.SongRoots[0]));
            // And the failed correction demonstrably stayed pending — this is
            // the proof the save was really blocked (SQLite rejects writes to
            // a read-only file on Windows and macOS); without it the test
            // would also pass if the block silently stopped working.
            Assert.True(HasPendingSave(manager),
                "The correction save must have failed and stayed pending.");

            // Repair write access and flush: the pending correction lands.
            SqliteTestPools.ClearForFile(DbPath);
            File.SetAttributes(DbPath, FileAttributes.Normal);
            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.True(rows.TryGetValue("SongRoot.0", out var persistedRoot));
            Assert.Equal(correctedRoot, Path.GetFullPath(persistedRoot!));
        }

        [Fact]
        public void LoadConfig_WhenGameApiEnabledWithoutKey_ShouldGenerateAndPersistKeyToDb()
        {
            new SqliteConfigStore(DbPath).Save(new Dictionary<string, string>
            {
                ["EnableGameApi"] = "true",
            });

            var manager = CreateManager();
            manager.LoadConfig();

            Assert.True(manager.Config.EnableGameApi);
            Assert.False(string.IsNullOrWhiteSpace(manager.Config.GameApiKey));
            Assert.Equal(32, manager.Config.GameApiKey.Length);

            var rows = ReadRows();
            Assert.Equal(manager.Config.GameApiKey, rows["GameApiKey"]);
        }

        [Fact]
        public void LoadConfig_WhenApiKeyProvisioningSaveFails_ShouldRollbackKeyInMemoryAndLeaveDiskUnchanged()
        {
            // Seed a valid store with the API enabled and no key, then arm a
            // trigger that rejects every insert. Unlike permission bits (which
            // a privileged test runner bypasses), the trigger blocks writes
            // deterministically at any privilege level while reads keep working,
            // which matters here because the load read and the provisioning
            // write happen inside the same LoadConfig call.
            new SqliteConfigStore(DbPath).Save(new Dictionary<string, string>
            {
                ["EnableGameApi"] = "true",
            });
            SqliteTestPools.ClearForFile(DbPath);
            using (var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = DbPath, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "CREATE TRIGGER block_config_writes BEFORE INSERT ON ConfigEntries " +
                    "BEGIN SELECT RAISE(ABORT, 'blocked write'); END;";
                command.ExecuteNonQuery();
            }
            SqliteTestPools.ClearForFile(DbPath);

            var manager = CreateManager();
            manager.LoadConfig();

            // In-memory key rolled back to the original empty value.
            Assert.True(manager.Config.EnableGameApi);
            Assert.True(string.IsNullOrEmpty(manager.Config.GameApiKey),
                "The generated key must be rolled back when its provisioning save fails.");

            // On disk the snapshot is unchanged: the transactional save failed
            // as a whole, so no GameApiKey row (or value) was ever written.
            var rows = ReadRows();
            Assert.False(rows.ContainsKey("GameApiKey") && rows["GameApiKey"].Length > 0,
                "No generated key may reach the database when the provisioning save fails.");
            Assert.Equal("true", rows["EnableGameApi"]);
        }

        [Fact]
        public void FlushPendingSave_WithDeferredEdit_ShouldUpdateDb()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.Set(ConfigSettings.NoFail, true);
            // The deferred write must not land before the flush.
            Assert.Equal("False", ReadRows()["NoFail"]);

            manager.FlushPendingSave();

            Assert.Equal("True", ReadRows()["NoFail"]);
        }

        [Fact]
        public void LaneVisibilitySettings_RoundTrip_ShouldPersistAllValues()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.Set(ConfigSettings.LaneDisplayMode, DrumsLaneDisplayMode.LaneOff);
            manager.Set(ConfigSettings.ShowJudgementLine, false);
            manager.Set(ConfigSettings.EnableLaneFlush, true);
            manager.Set(ConfigSettings.ShowCombo, false);
            manager.Set(ConfigSettings.ShowHitTimingFeedback, true);
            manager.Set(ConfigSettings.ShareCymbalLanes, true);
            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.Equal("LaneOff", rows["LaneDisplayMode"]);
            Assert.NotEqual("1", rows["LaneDisplayMode"]);
            Assert.NotEqual("LANE OFF", rows["LaneDisplayMode"]);
            Assert.Equal("False", rows["ShowJudgementLine"]);
            Assert.Equal("True", rows["EnableLaneFlush"]);
            Assert.Equal("False", rows["ShowCombo"]);
            Assert.Equal("True", rows["ShowHitTimingFeedback"]);
            Assert.Equal("True", rows["ShareCymbalLanes"]);

            var reloaded = CreateManager();
            reloaded.LoadConfig();

            Assert.Equal(DrumsLaneDisplayMode.LaneOff, reloaded.Config.LaneDisplayMode);
            Assert.False(reloaded.Config.ShowJudgementLine);
            Assert.True(reloaded.Config.EnableLaneFlush);
            Assert.False(reloaded.Config.ShowCombo);
            Assert.True(reloaded.Config.ShowHitTimingFeedback);
            Assert.True(reloaded.Config.ShareCymbalLanes);
        }

        [Fact]
        public void ShowHitTimingFeedback_WhenMissing_ShouldRetainFalseDefault()
        {
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["ScreenWidth"] = "1280" });

            var manager = CreateManager();
            manager.LoadConfig();

            Assert.False(manager.Config.ShowHitTimingFeedback);
        }

        [Fact]
        public void LaneDisplayMode_WhenMissing_ShouldRetainAllOnDefault()
        {
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["ScreenWidth"] = "1280" });

            var manager = CreateManager();
            manager.LoadConfig();

            Assert.Equal(DrumsLaneDisplayMode.AllOn, manager.Config.LaneDisplayMode);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("LANE OFF")]
        [InlineData("unrecognized")]
        public void LaneDisplayMode_WhenUnrecognized_ShouldRetainAllOnDefault(string value)
        {
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["LaneDisplayMode"] = value });

            var manager = CreateManager();
            manager.LoadConfig();

            Assert.Equal(DrumsLaneDisplayMode.AllOn, manager.Config.LaneDisplayMode);
        }

        [Fact]
        public void TabOptions_ShouldSurviveARestart()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.Set(ConfigSettings.ShowTabPadNames, true);
            manager.Set(ConfigSettings.ColorTabNotes, false);
            manager.FlushPendingSave();

            var reloaded = CreateManager();
            reloaded.LoadConfig();

            Assert.True(reloaded.Config.ShowTabPadNames);
            Assert.False(reloaded.Config.ColorTabNotes);
        }

        [Fact]
        public void NoteDisplayStyle_RoundTrip_ShouldPersistCanonicalName()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.Set(ConfigSettings.NoteDisplayStyle, DrumsNoteDisplayStyle.Tab);
            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.Equal("Tab", rows["NoteDisplayStyle"]);
            Assert.NotEqual("1", rows["NoteDisplayStyle"]);
            Assert.NotEqual("TAB", rows["NoteDisplayStyle"]);

            var reloaded = CreateManager();
            reloaded.LoadConfig();

            Assert.Equal(DrumsNoteDisplayStyle.Tab, reloaded.Config.NoteDisplayStyle);
        }

        [Fact]
        public void NoteDisplayStyle_WhenMissing_ShouldRetainLanesDefault()
        {
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["ScreenWidth"] = "1280" });

            var manager = CreateManager();
            manager.LoadConfig();

            Assert.Equal(DrumsNoteDisplayStyle.Lanes, manager.Config.NoteDisplayStyle);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("LANE OFF")]
        [InlineData("unrecognized")]
        public void NoteDisplayStyle_WhenUnrecognized_ShouldRetainLanesDefault(string value)
        {
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["NoteDisplayStyle"] = value });

            var manager = CreateManager();
            manager.LoadConfig();

            Assert.Equal(DrumsNoteDisplayStyle.Lanes, manager.Config.NoteDisplayStyle);
        }

        [Fact]
        public void RandomSelectFromSubBox_RoundTrip_ShouldPersistOnlyCanonicalKey()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Set(ConfigSettings.RandomSelectFromSubBox, true);
            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.Equal("True", rows["RandomSelectFromSubBox"]);
            Assert.DoesNotContain("RandomFromSubBox", rows.Keys);
            Assert.DoesNotContain("RandSubBox", rows.Keys);

            var reloaded = CreateManager();
            reloaded.LoadConfig();
            Assert.True(reloaded.Config.RandomSelectFromSubBox);
        }

        [Fact]
        public void FlushPendingSave_WhenSaveFails_ShouldRemainPendingAndRetryLater()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Set(ConfigSettings.NoFail, true);

            using (var blocker = new ConfigStoreFailureScope(_root))
            {
                // The failed flush must not throw and must keep the edit pending.
                manager.FlushPendingSave();
                Assert.True(manager.Config.NoFail);

                // Repair and retry: the pending edit now lands.
                blocker.Repair();
                manager.FlushPendingSave();
            }

            Assert.Equal("True", ReadRows()["NoFail"]);
        }

        [Fact]
        public void AutoPlayLanes_EmptyRoundTrip_ShouldPersistNoSparseRows()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.DoesNotContain(rows.Keys, key => key.StartsWith("AutoPlay.", StringComparison.Ordinal));
            Assert.DoesNotContain("AutoPlayLaneDefinitions", rows.Keys);
            Assert.DoesNotContain("AutoPlayLanes", rows.Keys);

            var reloaded = CreateManager();
            reloaded.LoadConfig();
            Assert.Empty(GetAutoPlayLanes(reloaded));
        }

        [Fact]
        public void AutoPlayLanes_OneLaneRoundTrip_ShouldPersistOnlyEnabledNumericRow()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            InvokeAutoPlayMutation(manager, "SetAutoPlayLane", 0, true);
            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.Equal("true", rows["AutoPlay.0"]);
            Assert.Single(rows.Keys, key => key.StartsWith("AutoPlay.", StringComparison.Ordinal));
            Assert.DoesNotContain("AutoPlayLaneDefinitions", rows.Keys);
            Assert.DoesNotContain("AutoPlayLanes", rows.Keys);

            var reloaded = CreateManager();
            reloaded.LoadConfig();
            Assert.True(GetAutoPlayLanes(reloaded).SetEquals(new[] { 0 }));

            InvokeAutoPlayMutation(reloaded, "SetAutoPlayLane", 0, false);
            reloaded.FlushPendingSave();
            Assert.DoesNotContain("AutoPlay.0", ReadRows().Keys);
        }

        [Fact]
        public void AutoPlayLanes_AllLaneRoundTrip_ShouldPersistRowsZeroThroughNine()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            InvokeAutoPlayMutation(manager, "SetAllAutoPlayLanes", true);
            manager.FlushPendingSave();

            var rows = ReadRows();
            var sparseKeys = rows.Keys
                .Where(key => key.StartsWith("AutoPlay.", StringComparison.Ordinal))
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(
                new[]
                {
                    "AutoPlay.0", "AutoPlay.1", "AutoPlay.2", "AutoPlay.3", "AutoPlay.4",
                    "AutoPlay.5", "AutoPlay.6", "AutoPlay.7", "AutoPlay.8", "AutoPlay.9",
                },
                sparseKeys);
            Assert.All(sparseKeys, key => Assert.Equal("true", rows[key]));
            Assert.DoesNotContain("AutoPlayLaneDefinitions", rows.Keys);
            Assert.DoesNotContain("AutoPlayLanes", rows.Keys);

            var reloaded = CreateManager();
            reloaded.LoadConfig();
            Assert.True(GetAutoPlayLanes(reloaded).SetEquals(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
        }

        [Fact]
        public void AutoPlayLanes_Load_ShouldAcceptOnlyTrueNumericSuffixesWithinBounds()
        {
            new SqliteConfigStore(DbPath).Save(new Dictionary<string, string>
            {
                ["AutoPlay.0"] = "true",
                ["AutoPlay.3"] = "false",
                ["AutoPlay.9"] = "1",
                ["AutoPlay.10"] = "true",
                ["AutoPlay.-1"] = "true",
                ["AutoPlay.bad"] = "true",
                ["AutoPlay.8"] = "invalid",
            });

            var manager = CreateManager();
            manager.LoadConfig();

            Assert.True(GetAutoPlayLanes(manager).SetEquals(new[] { 0, 9 }));
        }

        [Fact]
        public void SetSongRoots_WhenImmediateSaveFails_ShouldRestorePriorValues()
        {
            var oldRoot = Path.Combine(_root, "old-root");
            var newRoot = Path.Combine(_root, "new-root");
            Directory.CreateDirectory(oldRoot);
            Directory.CreateDirectory(newRoot);

            var manager = CreateManager();
            manager.LoadConfig();
            manager.Config.SongRoots.Clear();
            manager.Config.SongRoots.Add(oldRoot);

            using (new ConfigStoreFailureScope(_root))
            {
                var result = manager.SetSongRoots([newRoot]);

                Assert.Equal(SongRootUpdateStatus.PersistenceFailed, result.Status);
                Assert.Equal([oldRoot], manager.Config.SongRoots);
            }
        }

        [Fact]
        public void FlushPendingSave_AfterSnapshotReplacement_ShouldDropStaleDynamicRows()
        {
            new SqliteConfigStore(DbPath).Save(new Dictionary<string, string>
            {
                ["SongRoot.0"] = Path.Combine(_root, "songs"),
                ["Key.X"] = "2",
                ["SystemKey.IncreaseScrollSpeed"] = "F1",
                ["MidiVelocity.36"] = "20",
            });

            var manager = CreateManager();
            manager.LoadConfig();
            Assert.Equal(2, manager.Config.KeyBindings["Key.X"]);

            // Reset bindings/MIDI state through the public setters so the next
            // snapshot no longer contains the stale dynamic rows.
            manager.SetKeyBindings(new KeyBindings());
            manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>());
            manager.SetMidiVelocityThreshold(36, 0);
            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.False(rows.ContainsKey("Key.X"));
            Assert.False(rows.ContainsKey("MidiVelocity.36"));
            // The row may legitimately be absent (no system keys bound); the
            // stale hand-planted value must simply never survive.
            Assert.NotEqual("F1", rows.GetValueOrDefault("SystemKey.IncreaseScrollSpeed"));
        }

        [Fact]
        public void SetScrollSpeed_DeferredUntilFlush_ShouldPersistViaDbRoundTrip()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.Set(ConfigSettings.ScrollSpeed, 250);
            Assert.Equal(250, manager.Config.ScrollSpeed);
            manager.FlushPendingSave();

            var reloaded = CreateManager();
            reloaded.LoadConfig();
            Assert.Equal(250, reloaded.Config.ScrollSpeed);
        }

        [Fact]
        public void Save_WhenDatabaseHasNewerSchemaVersion_ShouldRefuseAndNotDowngrade()
        {
            // A newer build wrote user_version=2; an older build saving over
            // it must refuse rather than silently downgrade the version (and
            // strand v2-only data behind the v1 loader's version check).
            new SqliteConfigStore(DbPath).Save(
                new Dictionary<string, string> { ["ScrollSpeed"] = "250" });
            WriteDatabaseWithUserVersion(DbPath, 2);

            Assert.Throws<InvalidOperationException>(() =>
                new SqliteConfigStore(DbPath).Save(
                    new Dictionary<string, string> { ["ScrollSpeed"] = "120" }));

            // The refused save changed nothing: still v2, still the old row.
            using (var connection = new SqliteConnection($"Data Source={DbPath}"))
            {
                connection.Open();
                using var version = connection.CreateCommand();
                version.CommandText = "PRAGMA user_version;";
                Assert.Equal(2L, (long)version.ExecuteScalar()!);
                using var select = connection.CreateCommand();
                select.CommandText = "SELECT Value FROM ConfigEntries WHERE Key = 'ScrollSpeed';";
                Assert.Equal("250", select.ExecuteScalar());
            }
        }

        private static void WriteDatabaseWithUserVersion(string dbPath, long version)
        {
            using var connection = new SqliteConnection($"Data Source={dbPath}");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA user_version = {version};";
            command.ExecuteNonQuery();
        }
    }
}
