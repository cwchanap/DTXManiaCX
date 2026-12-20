using System.Text.Json;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// HPA-734 black-box proof that an unassisted zero-input failure stays out of
/// the best-record columns: the run ends PlayerFailed, the Result screen
/// celebrates nothing, and the persisted songs.db row records the play
/// (PlayCount 1, Failed history line) without polluting BestMiss/TotalNotes
/// — the two fields a failed run still wrote before the fix.
/// </summary>
[Trait("Category", "E2E")]
public sealed class FailedRunSmokeTests
{
    [Fact(Timeout = 300_000)]
    public async Task UnassistedZeroInputFailure_ShouldKeepBestRecordColumnsAtZero()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(270));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-failed-" + Guid.NewGuid().ToString("N"));
        var fixture = E2EFixtureBuilder.Build(
            runRoot, repoRoot, E2EGameLaunch.ResolveApiPort(),
            enableAutoPlayLanes: false, useBundledDefaultSkin: true,
            drumNoteTailBars: 8, noFail: false);
        // Keep this run's artifacts out of the shared names other smokes write.
        fixture = fixture with
        {
            ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "failed-run")
        };

        E2EClientBundle? bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var client = bundle.Client;

        try
        {
            await NavigateToSongSelectAsync(bundle.Process, client, fixture, cancellation.Token);
            await StartSongAsync(client, E2EFixtureBuilder.SongTitle, cancellation.Token);

            // Send no input: the fixture's 30 manual notes (6 + 3x8 tail bars)
            // all miss and the gauge fails at the 17th miss (~10.4 s in, bar 5)
            // with StartingLife 50 and Miss -3 per hit.
            var resultState = await WaitForCompletedResultAsync(client, cancellation.Token);
            Assert.Equal(E2EFixtureBuilder.SongTitle, resultState.SelectedSongTitle);
            Assert.Equal("PlayerFailed", resultState.CompletionReason);
            Assert.False(resultState.ClearFlag);
            // Null (missing telemetry) must fail here: Assert.False(bool?) throws on null.
            Assert.False(resultState.NewRecord);
            // The bundled CX Neon has no fail cue, and the run must not have
            // started Stage Clear.ogg either. Require an explicit null so a
            // missing telemetry key cannot pass as silence.
            Assert.Equal(
                JsonValueKind.Null,
                resultState.Telemetry.GetProperty("resultSoundPath").ValueKind);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "result-state.json", resultState);

            // The save only commits for savable runs; wait for it so songs.db
            // is final before the dispose-time read below.
            await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => string.Equals(state.ScoreSaveStatus, "Saved", StringComparison.Ordinal),
                TimeSpan.FromSeconds(30),
                TimeSpan.FromMilliseconds(250),
                "ScoreSaveStatus Saved",
                cancellation.Token);

            // The game-written PNG lands only after the Result reveal
            // completes, so it is both the evidence frame and the gate: read
            // the reveal-time record-sound field only after it exists.
            var resultScreenshot = await WaitForResultScreenshotAsync(fixture, cancellation.Token);
            var revealedState = await client.GetGameStateAsync(cancellation.Token);
            Assert.False(revealedState.NewRecordSoundStarted);
            await CopyValidatedPngAsync(
                resultScreenshot, "failed-result.png", fixture.ArtifactRoot, cancellation.Token);

            // Shut the game down so songs.db is released before the read.
            var run = bundle;
            bundle = null;
            await DisposeAndWriteProcessLogsAsync(run, fixture, "failed-run");

            // === Persisted oracle: the failed play is recorded, the bests are not ===
            var songsDbPath = Path.Combine(fixture.AppDataRoot, "songs.db");
            var dbOptions = new DbContextOptionsBuilder<SongDbContext>()
                .UseSqlite($"Data Source={songsDbPath}")
                .Options;

            await using (var context = new SongDbContext(dbOptions))
            {
                var chartId = await context.SongCharts
                    .Where(c => c.Song.Title == E2EFixtureBuilder.SongTitle)
                    .Select(c => c.Id)
                    .SingleAsync(cancellation.Token);
                var score = await context.SongScores
                    .AsNoTracking()
                    .SingleAsync(
                        s => s.ChartId == chartId
                            && s.Instrument == EInstrumentPart.DRUMS
                            && s.PlaySpeedPercent == PlaySpeedRange.Default,
                        cancellation.Token);

                Assert.Equal(1, score.PlayCount);
                Assert.Equal(0, score.ClearCount);
                Assert.Equal(0, score.BestScore);
                Assert.Equal(0, score.BestPerfect);
                // BestMiss and TotalNotes are the fields a zero-input failure
                // still polluted before the fix (miss count and note total).
                Assert.Equal(0, score.BestMiss);
                Assert.Equal(0, score.TotalNotes);
                Assert.Equal(0, score.MaxCombo);
                Assert.Equal(0, score.HighSkill);
                Assert.Equal(0, score.BestAchievementRate);
                Assert.False(score.FullCombo);
                Assert.NotNull(score.LastPlayedAt);

                var newestHistory = await context.PerformanceHistory
                    .AsNoTracking()
                    .Where(p => p.SongScoreId == score.Id)
                    .OrderBy(p => p.DisplayOrder)
                    .FirstAsync(cancellation.Token);
                Assert.Contains("Failed", newestHistory.HistoryLine);
            }

            SqliteConnection.ClearAllPools();
            File.Copy(songsDbPath, Path.Combine(fixture.ArtifactRoot, "songs.db"), overwrite: true);
        }
        catch (Exception ex)
        {
            await E2EArtifactWriter.WriteTextAsync(fixture, "failed-run-failure.txt", ex.ToString());
            await TryWriteScreenshotAsync(
                client, fixture, "failed-run-failure.png", cancellation.Token);
            throw;
        }
        finally
        {
            if (bundle is not null)
            {
                var run = bundle;
                bundle = null;
                await DisposeAndWriteProcessLogsAsync(run, fixture, "failed-run");
            }

            E2EArtifactWriter.CopyFixtureFiles(fixture);
        }
    }

    /// <summary>
    /// Journey head: start the game process, wait for the API, then advance
    /// Title -> SongSelect.
    /// </summary>
    private static async Task NavigateToSongSelectAsync(
        GameProcessDriver process,
        JsonRpcGameClient client,
        E2EFixture fixture,
        CancellationToken cancellationToken)
    {
        process.Start(E2EGameLaunch.CreateOptions(fixture));
        await process.WaitForStartupAsync(
            client.GetHealthAsync,
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMilliseconds(500),
            cancellationToken);

        await WaitForStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellationToken);
        await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellationToken);
        await WaitForStageAsync(client, "SongSelect", TimeSpan.FromSeconds(45), cancellationToken);
    }

    private static async Task DisposeAndWriteProcessLogsAsync(
        E2EClientBundle bundle,
        E2EFixture fixture,
        string artifactPrefix)
    {
        try
        {
            await bundle.DisposeAsync();
        }
        finally
        {
            await WriteProcessLogsAsync(fixture, bundle.Process, artifactPrefix);
        }
    }

    private static async Task WriteProcessLogsAsync(
        E2EFixture fixture,
        GameProcessDriver process,
        string artifactPrefix)
    {
        await E2EArtifactWriter.WriteTextAsync(
            fixture,
            $"{artifactPrefix}-stdout.log",
            process.StandardOutput);
        await E2EArtifactWriter.WriteTextAsync(
            fixture,
            $"{artifactPrefix}-stderr.log",
            process.StandardError);
    }
}
