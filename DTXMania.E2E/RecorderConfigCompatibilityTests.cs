using DTXMania.Game.Lib.Config;
using DTXMania.VideoRecorder.Sandbox;
using Microsoft.Data.Sqlite;

namespace DTXMania.E2E;

/// <summary>
/// Cross-project compatibility proof: the recorder's read-only source-database
/// contract must stay compatible with the production ConfigManager that writes
/// it, and the sandbox config.db the recorder seeds must load through the
/// production ConfigManager that runs inside the sandbox game. This is the
/// test that catches future schema/reader drift on either side.
/// </summary>
[Trait("Category", "E2E-Support")]
public sealed class RecorderConfigCompatibilityTests
{
    [Fact]
    public async Task SandboxRoundTrip_FromRealConfigManagerSource_ShouldLoadOverridesAndPreserveSource()
    {
        var root = CreateTempDirectory();
        RecordingSandbox? sandbox = null;
        try
        {
            // 1. Create the source config.db through the real explicit-path
            //    ConfigManager, with distinct persisted values.
            var sourceAppData = Path.Combine(root, "source-appdata");
            Directory.CreateDirectory(sourceAppData);
            var sourceDatabasePath = Path.Combine(sourceAppData, "config.db");
            var songsRoot = Path.Combine(root, "Songs");
            var moreSongsRoot = Path.Combine(root, "MoreSongs");
            var systemSkinRoot = Path.Combine(root, "System");
            Directory.CreateDirectory(songsRoot);
            Directory.CreateDirectory(moreSongsRoot);
            Directory.CreateDirectory(systemSkinRoot);

            var sourceManager = new ConfigManager(sourceDatabasePath);
            sourceManager.LoadConfig();
            sourceManager.Config.SystemSkinRoot = systemSkinRoot;
            // Persist a DISTINCT absolute custom skin path (created on disk
            // so both sides' normalization keep it verbatim) — this pins the
            // recorder's SkinPath contract (nonblank: Default or absolute)
            // through the whole round trip.
            var customSkinPath = Path.Combine(root, "CustomSkin");
            Directory.CreateDirectory(customSkinPath);
            sourceManager.SetSkinPath(customSkinPath);
            var songRootsResult = sourceManager.SetSongRoots(new[] { songsRoot, moreSongsRoot });
            Assert.Equal(SongRootUpdateStatus.Updated, songRootsResult.Status);
            sourceManager.Set(ConfigSettings.ScrollSpeed, 150);
            sourceManager.FlushPendingSave();
            var expectedSongRoots = songRootsResult.CanonicalRoots.ToArray();

            // No pool clearing here or below: every read/write in this test
            // flows through the pooling-free shared store, so handles must
            // already be released by disposal. If pooling ever turns back on,
            // the sandbox deletion below fails instead of being masked — the
            // only ClearAllPools left is the safety net in teardown.
            var sourceDatabaseBefore = File.ReadAllBytes(sourceDatabasePath);

            // 2. Run the real RecordingSandbox.Create against the source root.
            sandbox = RecordingSandbox.Create(sourceAppData);

            // 3. The recorder seeds the sandbox config.db directly; no
            //    bootstrap INI exists anywhere in the sandbox.
            Assert.True(File.Exists(sandbox.ConfigDatabasePath));
            Assert.False(File.Exists(Path.Combine(sandbox.AppDataRoot, "Config.ini")));
            Assert.False(File.Exists(sandbox.ConfigDatabasePath + "-wal"));
            Assert.False(File.Exists(sandbox.ConfigDatabasePath + "-shm"));

            // 4. Load the sandbox database through the real ConfigManager:
            //    it is the authoritative store the sandbox game reads.
            var sandboxManager = new ConfigManager(sandbox.ConfigDatabasePath);
            sandboxManager.LoadConfig();

            // 5. Source values survived; recorder overrides were applied.
            Assert.Equal(expectedSongRoots, sandboxManager.Config.SongRoots);
            Assert.Equal(systemSkinRoot, sandboxManager.Config.SystemSkinRoot);
            Assert.Equal(customSkinPath, sandboxManager.Config.SkinPath);
            Assert.Equal(150, sandboxManager.Config.ScrollSpeed);
            Assert.True(sandboxManager.Config.EnableGameApi);
            // The recorder's full-lane AutoPlay patch lands as exactly lanes 0..9.
            Assert.True(
                sandboxManager.Config.AutoPlayLanes.SetEquals(Enumerable.Range(0, 10)));
            Assert.True(sandboxManager.Config.NoFail);
            Assert.Equal(1280, sandboxManager.Config.ScreenWidth);
            Assert.Equal(720, sandboxManager.Config.ScreenHeight);
            Assert.False(sandboxManager.Config.FullScreen);
            Assert.Equal(sandbox.ApiPort, sandboxManager.Config.GameApiPort);
            Assert.Equal(sandbox.ApiKey, sandboxManager.Config.GameApiKey);

            // 6. The source database remains unchanged (read-only recorder).
            Assert.Equal(sourceDatabaseBefore, File.ReadAllBytes(sourceDatabasePath));
            var verifyManager = new ConfigManager(sourceDatabasePath);
            verifyManager.LoadConfig();
            Assert.Equal(expectedSongRoots, verifyManager.Config.SongRoots);
            Assert.Equal(systemSkinRoot, verifyManager.Config.SystemSkinRoot);
            Assert.Equal(customSkinPath, verifyManager.Config.SkinPath);
            Assert.Equal(150, verifyManager.Config.ScrollSpeed);

            await sandbox.DeleteOnSuccessAsync();
            // Explicit immediate-deletion proof after writing AND reading the
            // same sandbox, before any pool clear: a pooled handle surviving
            // disposal would lock the files and fail this assertion.
            Assert.False(Directory.Exists(sandbox.RunRoot));
            sandbox = null;
        }
        finally
        {
            // Release pooled source-database handles (the verification load
            // above) before deleting the temp roots — Windows keeps files
            // locked while pooled handles are open.
            SqliteConnection.ClearAllPools();
            if (sandbox is not null)
                TryDelete(sandbox.RunRoot);
            TryDelete(root);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "dtxmaniacx-recorder-compat", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp artifacts.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp artifacts.
        }
    }
}
