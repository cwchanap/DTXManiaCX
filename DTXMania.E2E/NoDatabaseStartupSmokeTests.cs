using System.Text;
using DTXMania.Automation.Process;
using DTXMania.E2E.Fixtures;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song.Online;

namespace DTXMania.E2E;

/// <summary>
/// HPA-803 permanent regression proof: a game launched with no config.db but a
/// stale legacy Config.ini present must create the current default database
/// itself and ignore the INI entirely — never reading, importing, modifying,
/// or deleting it. The launch deliberately skips the API health wait because
/// the default configuration does not enable the Game API: if the stale INI
/// (which enables it) were ever imported again, the API would come up and the
/// default-row assertions below would fail first. With no health endpoint, the
/// test waits for the Startup→Title transition log so a crash after the early
/// config write cannot pass.
/// </summary>
[Trait("Category", "E2E")]
public sealed class NoDatabaseStartupSmokeTests
{
    [Fact(Timeout = 240_000)]
    public async Task FirstLaunch_WithStaleIniAndNoDatabase_ShouldCreateDefaultDatabaseAndIgnoreIni()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var runRoot = Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-e2e-nodb-" + Guid.NewGuid().ToString("N"));
        var appDataRoot = Path.Combine(runRoot, "appdata");
        Directory.CreateDirectory(appDataRoot);
        var iniPath = Path.Combine(appDataRoot, "Config.ini");
        var databasePath = Path.Combine(appDataRoot, "config.db");

        // A stale INI with distinctive non-default values plus every obsolete
        // alias the importer used to honor. None of these may influence the
        // database the game creates.
        var staleDtxRoot = Path.Combine(runRoot, "stale-dtx-root");
        var iniContent = string.Join('\n', new[]
        {
            "[System]",
            $"DTXPath={staleDtxRoot}",
            "",
            "[Display]",
            "ScreenWidth=1024",
            "ScreenHeight=600",
            "",
            "[Game]",
            "RandomFromSubBox=1",
            "AutoPlay=1",
            "NoFail=1",
            "",
            "[Api]",
            "EnableGameApi=1",
            "",
        });
        File.WriteAllText(iniPath, iniContent, Encoding.UTF8);
        var iniBytesBefore = File.ReadAllBytes(iniPath);
        Assert.False(File.Exists(databasePath));

        var process = new GameProcessDriver();
        try
        {
            // No E2EFixtureBuilder here: the whole point is that appdata holds
            // NO config.db, so nothing may seed one. No client bundle either —
            // the default configuration keeps the Game API disabled, so there
            // is no health endpoint to wait on.
            process.Start(new GameProcessStartOptions(
                E2EGameLaunch.ResolveRepoRoot(),
                E2EGameProject.ResolveLaunchTarget(),
                appDataRoot,
                Guid.NewGuid().ToString("N"),
                new Dictionary<string, string?>
                {
                    [OnlineLibrary.DisableEnvironmentVariable] = "1"
                }));

            // Bounded-wait for the game-created database: the snapshot is
            // written transactionally during startup, so a successful
            // read-only load with rows is a completed snapshot. Nothing in
            // this test writes the database, so its existence is proof the
            // game itself created it.
            var rows = await WaitForCompletedSnapshotAsync(
                databasePath,
                process,
                TimeSpan.FromSeconds(120),
                cancellation.Token);

            // The rows are written early in Initialize, so wait for the
            // Startup→Title transition (the only readiness signal with the API
            // disabled) before treating startup as successful.
            await WaitForTitleAsync(
                process,
                TimeSpan.FromSeconds(120),
                cancellation.Token);

            // Default display rows — not the stale INI's 1024x600.
            Assert.Equal("1280", rows["ScreenWidth"]);
            Assert.Equal("720", rows["ScreenHeight"]);

            // NoFail default is false; the stale INI's NoFail=1 is ignored.
            Assert.Equal("False", rows["NoFail"]);

            // Obsolete aliases are never re-emitted in a current snapshot.
            Assert.False(rows.ContainsKey("DTXPath"));
            Assert.False(rows.ContainsKey("RandomFromSubBox"));
            Assert.False(rows.ContainsKey("AutoPlay"));

            // The managed default song root — not the stale INI's DTXPath.
            Assert.True(rows.TryGetValue("SongRoot.0", out var songRoot),
                "Expected a managed default SongRoot.0 row.");
            Assert.Contains("DTXFiles", songRoot);
            Assert.DoesNotContain("stale-dtx-root", songRoot);

            // The Game API keeps its disabled default: if the stale INI had
            // been imported, EnableGameApi would parse as enabled.
            Assert.False(
                rows.TryGetValue("EnableGameApi", out var apiEnabled) &&
                string.Equals(apiEnabled, "true", StringComparison.OrdinalIgnoreCase),
                "EnableGameApi must not be enabled from the stale INI.");

            // The stale INI is neither modified nor deleted.
            Assert.True(File.Exists(iniPath));
            Assert.Equal(iniBytesBefore, File.ReadAllBytes(iniPath));
        }
        finally
        {
            // Kill and drain the game before deleting its app-data root, including
            // the failure path; then clean up only this test's own temp run root.
            await process.DisposeAsync();
            try
            {
                if (Directory.Exists(runRoot))
                    Directory.Delete(runRoot, recursive: true);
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

    private static async Task<IReadOnlyDictionary<string, string>> WaitForCompletedSnapshotAsync(
        string databasePath,
        GameProcessDriver process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode is int exitCode)
            {
                throw new InvalidOperationException(
                    $"The game exited with code {exitCode} before creating a readable config database." +
                    $"\n--- game stdout ---\n{process.StandardOutput}\n--- game stderr ---\n{process.StandardError}");
            }

            if (File.Exists(databasePath))
            {
                try
                {
                    // Read-only inspection: SQLite locking plus the
                    // transactional write mean a successful load is the
                    // committed snapshot; a mid-write read simply fails and
                    // is retried below.
                    var rows = new SqliteConfigStore(databasePath).Load();
                    if (rows.Count > 0)
                        return rows;
                }
                catch (Exception)
                {
                    // Database not yet fully written (or mid-transaction): retry.
                }
            }

            await Task.Delay(500, cancellationToken);
        }

        throw new TimeoutException(
            $"The game did not create a readable config database at '{databasePath}' within {timeout}." +
            $"\n--- game stdout ---\n{process.StandardOutput}\n--- game stderr ---\n{process.StandardError}");
    }

    private static async Task WaitForTitleAsync(
        GameProcessDriver process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        const string titleMarker = "Stage transition to Title completed";
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.StandardOutput.Contains(titleMarker, StringComparison.Ordinal))
                return;

            if (process.ExitCode is int exitCode)
            {
                throw new InvalidOperationException(
                    $"The game exited with code {exitCode} before reaching Title." +
                    $"\n--- game stdout ---\n{process.StandardOutput}\n--- game stderr ---\n{process.StandardError}");
            }

            await Task.Delay(500, cancellationToken);
        }

        throw new TimeoutException(
            $"The game did not reach Title within {timeout}." +
            $"\n--- game stdout ---\n{process.StandardOutput}\n--- game stderr ---\n{process.StandardError}");
    }
}
