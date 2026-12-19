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
/// HPA-1121 black-box proof that a 77% run grades A on the Result screen and —
/// once a matching unassisted row exists — on song select after relaunch.
///
/// The rank fixture plays 77 AutoPlay BD chips (channel 0x13 -> lane 5) then 23
/// manual SN chips (channel 0x12 -> lane 3), so the assisted run lands on
/// exactly 77.00% Playing Skill: Perfect%·0.85 + Combo%·0.15 with a max combo
/// of 77. Because any AutoPlay lane makes the run unsavable, the assisted run
/// writes no score row; the test then persists the equivalent unassisted 77%
/// summary through the production <see cref="SongScoreStore"/> while the game
/// is shut down, stamps the legacy <see cref="SongScore.BestRank"/> bucket a
/// pre-HPA-1121 build would have left behind, and relaunches against the same
/// app-data. The relaunch capture must show the A regrade while PlayCount
/// proves no new play happened.
/// </summary>
[Trait("Category", "E2E")]
public sealed class GameplayRankSmokeTests
{
    // Fixture oracle: 77 judged Perfect + 23 judged Miss out of 100 notes, all
    // 77 hits chained (every SN chip lands after the last BD chip).
    private const int RankPerfectCount = 77;
    private const int RankMissCount = 23;
    private const int RankTotalNotes = 100;
    private const int RankMaxCombo = 77;
    private const double RankAchievementRate = 77.0;

    // Legacy bucket a pre-HPA-1121 build stored for a ~77% run (B). The column
    // is tombstoned; the regrade reads BestAchievementRate instead.
    private const int StaleLegacyBestRank = 70;

    [Fact(Timeout = 420_000)]
    public async Task GameplayRank_77Percent_ShouldGradeAOnResultAndSongSelect()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(390));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-rank-" + Guid.NewGuid().ToString("N"));
        var fixture = E2EFixtureBuilder.BuildRankFixture(
            runRoot, repoRoot, E2EGameLaunch.ResolveApiPort());
        // Keep this run's artifacts out of the shared names other smokes write.
        fixture = fixture with
        {
            ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "rank-smoke")
        };

        E2EClientBundle? bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var process = bundle.Process;
        var client = bundle.Client;
        E2EClientBundle? relaunchBundle = null;

        try
        {
            // === Launch 1: the assisted run grades the Result screen ===
            await NavigateToSongSelectAsync(process, client, fixture, cancellation.Token);
            await StartSongAsync(client, E2EFixtureBuilder.RankSongTitle, cancellation.Token);

            // BD-only AutoPlay: lane 5 is automated, every other lane is manual,
            // so the SN tail misses on its own. WaitForCompletedResultAsync is
            // deliberately not AutoPlay-gated — AutoPlayEnabled telemetry is
            // only true when all ten lanes are automated.
            var resultState = await WaitForCompletedResultAsync(client, cancellation.Token);
            Assert.Equal(E2EFixtureBuilder.RankSongTitle, resultState.SelectedSongTitle);
            Assert.Equal(RankPerfectCount, resultState.PerfectCount);
            Assert.Equal(RankMissCount, resultState.MissCount);
            Assert.Equal(RankTotalNotes, resultState.TotalNotes);
            Assert.Equal(RankMaxCombo, resultState.MaxCombo);
            Assert.Equal("SongComplete", resultState.CompletionReason);
            // The assisted run is never persisted: no save was attempted.
            Assert.Equal("NotStarted", resultState.ScoreSaveStatus);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "result-state.json", resultState);

            // The game-written PNG lands only after the Result reveal
            // completes, so it is the frame that shows the A badge — never
            // takeScreenshot, which can capture before the reveal finishes.
            var resultScreenshot = await WaitForResultScreenshotAsync(fixture, cancellation.Token);
            await CopyValidatedPngAsync(
                resultScreenshot, "result-rank.png", fixture.ArtifactRoot, cancellation.Token);

            // Shut the first game down so songs.db is released before the
            // in-process write that stands in for the unassisted 77% run.
            var firstRun = bundle;
            bundle = null;
            await DisposeAndWriteProcessLogsAsync(firstRun, fixture, "rank-first-run");

            // === In-process write: the unassisted 77% row via the production store ===
            var songsDbPath = Path.Combine(fixture.AppDataRoot, "songs.db");
            var dbOptions = new DbContextOptionsBuilder<SongDbContext>()
                .UseSqlite($"Data Source={songsDbPath}")
                .Options;

            int chartId;
            int chartLevel;
            int chartLevelDec;
            await using (var context = new SongDbContext(dbOptions))
            {
                var chart = await context.SongCharts
                    .Where(c => c.Song.Title == E2EFixtureBuilder.RankSongTitle)
                    .Select(c => new { c.Id, c.DrumLevel, c.DrumLevelDec })
                    .SingleAsync(cancellation.Token);
                chartId = chart.Id;
                chartLevel = chart.DrumLevel;
                chartLevelDec = chart.DrumLevelDec;
            }

            var summary = new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                PlaySpeedPercent = PlaySpeedRange.Default,
                PitchSemitones = PitchRange.Default,
                Score = RankPerfectCount * (ScoreManager.MaxScore / RankTotalNotes),
                ClearFlag = true,
                PerfectCount = RankPerfectCount,
                GreatCount = 0,
                GoodCount = 0,
                PoorCount = 0,
                MissCount = RankMissCount,
                MaxCombo = RankMaxCombo,
                TotalNotes = RankTotalNotes,
                PlayingSkill = RankAchievementRate,
                GameSkill = SongScore.CalculateGameSkill(
                    RankAchievementRate, chartLevel, chartLevelDec),
                ChartLevel = chartLevel,
                ChartLevelDec = chartLevelDec,
                UsedAutoPlay = false,
                CompletionReason = CompletionReason.SongComplete,
            };

            ScoreSaveResult saveResult;
            using (var database = new SongDatabase(dbOptions))
            {
                saveResult = await new SongScoreStore(database)
                    .UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, summary, cancellation.Token);
            }
            Assert.True(saveResult.IsSuccess, saveResult.ErrorMessage);

            await using (var context = new SongDbContext(dbOptions))
            {
                var score = await context.SongScores
                    .AsNoTracking()
                    .SingleAsync(
                        s => s.ChartId == chartId
                            && s.Instrument == EInstrumentPart.DRUMS
                            && s.PlaySpeedPercent == PlaySpeedRange.Default,
                        cancellation.Token);
                Assert.Equal(RankAchievementRate, score.BestAchievementRate, 3);
                Assert.Equal(SongRank.A, score.BestRankGrade);
                Assert.Equal(1, score.PlayCount);
                var newestHistory = await context.PerformanceHistory
                    .AsNoTracking()
                    .Where(p => p.SongScoreId == score.Id)
                    .OrderBy(p => p.DisplayOrder)
                    .FirstAsync(cancellation.Token);
                Assert.Contains("(A: 77.00)", newestHistory.HistoryLine);
            }

            // Simulate a row the pre-HPA-1121 code graded B: the tombstoned
            // bucket column still reads 70 while BestAchievementRate already
            // carries the 77.00 the relaunch must regrade to A.
            await using (var context = new SongDbContext(dbOptions))
            {
                var score = await context.SongScores
                    .SingleAsync(
                        s => s.ChartId == chartId
                            && s.Instrument == EInstrumentPart.DRUMS
                            && s.PlaySpeedPercent == PlaySpeedRange.Default,
                        cancellation.Token);
                score.BestRank = StaleLegacyBestRank;
                await context.SaveChangesAsync(cancellation.Token);
            }

            // Release the test process's pooled connections before the second
            // launch opens the same file.
            SqliteConnection.ClearAllPools();

            // === Launch 2: same app-data, no new play ===
            relaunchBundle = E2EGameLaunch.CreateClientBundle(fixture);
            var relaunchProcess = relaunchBundle.Process;
            var relaunchClient = relaunchBundle.Client;
            await NavigateToSongSelectAsync(relaunchProcess, relaunchClient, fixture, cancellation.Token);
            await WaitForSettledStageAsync(
                relaunchClient, "SongSelect", TimeSpan.FromSeconds(45), cancellation.Token);
            // SongSelect publishes its stage type before the async song list
            // applies its selection; wait for the real selection so the capture
            // shows this song's regraded rank rather than an empty highlight.
            await Eventually.UntilAsync(
                token => relaunchClient.GetGameStateAsync(token),
                state => state.StageType == "SongSelect"
                    && state.SelectedSongTitle == E2EFixtureBuilder.RankSongTitle
                    && !state.IsTransitioning,
                TimeSpan.FromSeconds(45),
                TimeSpan.FromMilliseconds(250),
                $"SongSelect showing '{E2EFixtureBuilder.RankSongTitle}'",
                cancellation.Token);
            await CaptureRequiredScreenshotAsync(
                relaunchClient, fixture, "songselect-regraded.png", cancellation.Token);
            var relaunch = relaunchBundle;
            relaunchBundle = null;
            await DisposeAndWriteProcessLogsAsync(relaunch, fixture, "rank-relaunch");

            // No play happened on relaunch: the score row is untouched.
            await using (var context = new SongDbContext(dbOptions))
            {
                var score = await context.SongScores
                    .AsNoTracking()
                    .SingleAsync(
                        s => s.ChartId == chartId
                            && s.Instrument == EInstrumentPart.DRUMS
                            && s.PlaySpeedPercent == PlaySpeedRange.Default,
                        cancellation.Token);
                Assert.Equal(1, score.PlayCount);
                Assert.Equal(RankAchievementRate, score.BestAchievementRate, 3);
                Assert.Equal(StaleLegacyBestRank, score.BestRank);
            }

            File.Copy(songsDbPath, Path.Combine(fixture.ArtifactRoot, "songs.db"), overwrite: true);
        }
        catch (Exception ex)
        {
            await E2EArtifactWriter.WriteTextAsync(fixture, "rank-failure.txt", ex.ToString());
            await TryWriteScreenshotAsync(
                relaunchBundle?.Client ?? client, fixture, "rank-failure.png", cancellation.Token);
            throw;
        }
        finally
        {
            if (relaunchBundle is not null)
            {
                var relaunch = relaunchBundle;
                relaunchBundle = null;
                await DisposeAndWriteProcessLogsAsync(relaunch, fixture, "rank-relaunch");
            }

            if (bundle is not null)
            {
                var firstRun = bundle;
                bundle = null;
                await DisposeAndWriteProcessLogsAsync(firstRun, fixture, "rank-first-run");
            }

            E2EArtifactWriter.CopyFixtureFiles(fixture);
        }
    }

    /// <summary>
    /// Shared journey head for both launches: start the game process, wait for
    /// the API, then advance Title -> SongSelect.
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
