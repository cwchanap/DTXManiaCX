using System.Text;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.UI.Layout;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// DTXCX-85 black-box smoke for the Latest songs tab on CX Neon: a mixed fake library list
/// with one downloaded local song. The tab's count, first title and downloaded state come from
/// game state; confirm on a song that is not downloaded stays in song select; confirm on the
/// downloaded one plays it and returns to the same row; then the fake server refuses and the
/// next visit removes the tab, opens All Songs and leaves the other six tabs working.
/// </summary>
[Trait("Category", "E2E")]
public sealed class LatestSongsSmokeTests
{
    private const string FreshSongId = "online-fresh";
    private const string FreshSongTitle = "Online Fresh";
    private const string DownloadedLocalTitle = "E2E Latest Downloaded";
    private const string DownloadedChartFileName = "latest-downloaded.dtx";
    private const string DownloadedAudioFileName = "latest.wav";
    private const string DownloadedListId = "online-downloaded";
    private const string ListAuthor = "approvedtx";
    private const string ThirdSongId = "online-third";
    private const string ThirdSongTitle = "Online Third";

    [Fact(Timeout = 420_000)]
    public async Task CxNeon_LatestSongs_ShouldShowMixedListPlayDownloadedAndHideTabWhenRefused()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(390));
        var token = cancellation.Token;
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var downloadedChartBytes = BuildDownloadedChart();
        var songs = CreateLibrarySongs(downloadedChartBytes.Length);
        using var server = new FakeLibraryServer(songs);
        var fixture = E2EFixtureBuilder.BuildNeonSongSelectFixture(
            Path.Combine(Path.GetTempPath(), $"dtxmaniacx-e2e-latest-songs-{Guid.NewGuid():N}"),
            repoRoot,
            E2EGameLaunch.ResolveApiPort(),
            useBundledDefaultSkin: true,
            libraryUrl: server.BaseUrl);
        fixture = fixture with { ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "latest-songs") };
        WriteDownloadedLocalSong(fixture, downloadedChartBytes);

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var (process, client) = (bundle.Process, bundle.Client);
        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture));
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                token);
            var title = await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), token);
            AssertBundledSystemSkin(fixture, title.SkinPath);
            await Task.Delay(500, token);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), token);

            // All Songs is open with the list already available, so the header has seven tabs.
            await WaitSongSelectAsync(
                client,
                s => s.StagePhase == "Normal"
                    && s.SongSelectTab == nameof(SongSelectionTab.AllSongs)
                    && s.LatestSongCount == songs.Length,
                TimeSpan.FromSeconds(45),
                "All Songs with the online list available",
                token);

            await ClickNeonTabAsync(client, SongSelectionTab.LatestSongs, tabCount: 7, token);
            var latest = await WaitSongSelectAsync(
                client,
                s => s.StagePhase == "Normal"
                    && s.SongSelectTab == nameof(SongSelectionTab.LatestSongs)
                    && s.LatestSongCount == songs.Length
                    && s.SelectedSongTitle == FreshSongTitle
                    && s.SelectedSongDownloaded == false,
                TimeSpan.FromSeconds(20),
                $"the Latest songs tab showing '{FreshSongTitle}'",
                token);
            Assert.Equal(ListAuthor, latest.SelectedChartAuthor);
            Assert.Contains(server.Requests, request =>
                request.Path == "/library/songs" && request.Status == 200);

            // Confirm on a song that is not downloaded stays in song select with no error.
            // Hold Enter through two completed frames so a stalled runner cannot drain the
            // press and release into one update and lose the rising edge.
            await DrawTwiceAsync(client, fixture, "latest-before-not-downloaded-confirm", token);
            await client.SendKeyDownAsync("Enter", token);
            var whileHeld = await DrawTwiceAsync(client, fixture, "latest-not-downloaded-confirm-held", token);
            await client.SendKeyUpAsync("Enter", token);
            var afterNotDownloaded = await DrawTwiceAsync(client, fixture, "latest-not-downloaded-confirm", token);
            AssertNotDownloadedConfirmKeptSongSelect(whileHeld, songs.Length);
            AssertNotDownloadedConfirmKeptSongSelect(afterNotDownloaded, songs.Length);

            // The downloaded row is next and shows the local title.
            await client.SendKeyAsync("Down", TimeSpan.FromMilliseconds(50), token);
            var downloadedRow = await WaitSongSelectAsync(
                client,
                s => s.SongSelectTab == nameof(SongSelectionTab.LatestSongs)
                    && s.SelectedSongTitle == DownloadedLocalTitle
                    && s.SelectedSongDownloaded == true,
                TimeSpan.FromSeconds(20),
                $"the downloaded Latest row '{DownloadedLocalTitle}'",
                token);
            Assert.Equal(ListAuthor, downloadedRow.SelectedChartAuthor);
            await DrawTwiceAsync(client, fixture, "latest-downloaded-selected", token);

            // Confirm starts the downloaded song and the result returns to the same row.
            await StartSongAsync(client, DownloadedLocalTitle, token);
            var result = await WaitForCompletedResultAsync(client, token);
            Assert.Equal(DownloadedLocalTitle, result.SelectedSongTitle);
            Assert.Equal(1, result.TotalNotes);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "latest-result-state.json", result);

            await LeaveResultAsync(client, token);
            var returned = await WaitSongSelectAsync(
                client,
                s => s.StagePhase == "Normal"
                    && s.SongSelectTab == nameof(SongSelectionTab.LatestSongs)
                    && s.SelectedSongTitle == DownloadedLocalTitle
                    && s.SelectedSongDownloaded == true
                    && s.LatestSongCount == songs.Length,
                TimeSpan.FromSeconds(45),
                $"the same Latest row '{DownloadedLocalTitle}' after the result",
                token);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "latest-returned-state.json", returned);

            // Next visit with a refusing server: the tab is gone, All Songs opens, others work.
            await DrawTwiceAsync(client, fixture, "latest-before-leave", token);
            var listRequestsBeforeRefusal = server.Requests.Count(request => request.Path == "/library/songs");
            server.Answer = FakeLibraryAnswer.Unauthorized;
            await client.SendKeyAsync("Escape", TimeSpan.FromMilliseconds(50), token);
            await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), token);
            await Task.Delay(500, token);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), token);
            var afterRefusal = await WaitSongSelectAsync(
                client,
                s => s.StagePhase == "Normal"
                    && s.SongSelectTab == nameof(SongSelectionTab.AllSongs)
                    && s.LatestSongCount == null
                    && s.SelectedSongDownloaded == null,
                TimeSpan.FromSeconds(45),
                "All Songs with the Latest songs tab gone after the refused visit",
                token);
            Assert.Contains(server.Requests, request =>
                request.Path == "/library/songs" && request.Status == 401);
            Assert.True(
                server.Requests.Count(request => request.Path == "/library/songs") > listRequestsBeforeRefusal,
                "The refused visit must have sent a new list request.");
            Assert.Equal(nameof(SongSelectionTab.AllSongs), afterRefusal.SongSelectTab);

            // The cycle now has six tabs (Recent ... All Songs) and no Latest songs.
            foreach (var tab in new[]
                     {
                         SongSelectionTab.RecentPlays, SongSelectionTab.Bookmarks, SongSelectionTab.ByLevel,
                         SongSelectionTab.ByArtist, SongSelectionTab.ByAuthor, SongSelectionTab.AllSongs
                     })
            {
                await PressKeyUntilAsync(client, "Tab", t => WaitTabAsync(client, tab, t), token);
                // The release has to be processed before the next tap.
                await DrawTwiceAsync(client, fixture, $"latest-refused-tab-{tab}", token);
            }

            // Header clicks use six slots again; Recent is the second icon from the left.
            await ClickNeonTabAsync(client, SongSelectionTab.RecentPlays, tabCount: 6, token);
            await WaitTabAsync(client, SongSelectionTab.RecentPlays, token);
            Assert.Null((await client.GetGameStateAsync(token)).LatestSongCount);
        }
        catch (Exception exception)
        {
            await WriteFailureArtifactsAsync(client, fixture, "latest-songs", lastState: null, exception);
            throw;
        }
        finally
        {
            try
            {
                E2EArtifactWriter.CopyFixtureFiles(fixture);
                await E2EArtifactWriter.WriteTextAsync(fixture, "latest-songs-stdout.log", process.StandardOutput);
                await E2EArtifactWriter.WriteTextAsync(fixture, "latest-songs-stderr.log", process.StandardError);
            }
            catch (Exception cleanup)
            {
                Console.Error.WriteLine($"[latest-songs] cleanup write failed: {cleanup}");
            }
        }
    }

    /// <summary>
    /// The local downloaded chart: title, artist, BPM 120 and raw DLEVEL 35, one snare note
    /// and one BGM event at bar 1. Its exact bytes are what the fake list matches by size.
    /// </summary>
    private static byte[] BuildDownloadedChart()
    {
        const string chart = """
            #TITLE: E2E Latest Downloaded
            #ARTIST: CI
            #BPM: 120
            #DLEVEL: 35
            #WAV01: latest.wav
            #PREVIEW: latest.wav
            #00012: 01
            #00101: 01

            """;
        return Encoding.UTF8.GetBytes(chart);
    }

    private static void WriteDownloadedLocalSong(E2EFixture fixture, byte[] downloadedChartBytes)
    {
        var directory = Path.Combine(fixture.DtxRoot, "LatestDownloaded");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, DownloadedChartFileName), downloadedChartBytes);
        File.Copy(fixture.AudioPath, Path.Combine(directory, DownloadedAudioFileName), overwrite: true);
    }

    private static FakeLibrarySong[] CreateLibrarySongs(long downloadedChartBytes) => new[]
    {
        new FakeLibrarySong(
            FreshSongId,
            FreshSongTitle,
            "Online Artist",
            ListAuthor,
            "2026-12-20",
            128,
            180,
            9_000_000,
            true,
            true,
            new[] { new FakeLibraryChart("MASTER", 45, 90_001, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }) }),
        new FakeLibrarySong(
            DownloadedListId,
            "Online Download Candidate",
            "CI",
            ListAuthor,
            "2026-12-19",
            120,
            60,
            3_000_000,
            true,
            true,
            new[]
            {
                new FakeLibraryChart("BASIC", 35, downloadedChartBytes, new[] { 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 })
            }),
        new FakeLibrarySong(
            ThirdSongId,
            ThirdSongTitle,
            "Online Artist",
            ListAuthor,
            "2026-12-18",
            110,
            200,
            8_000_000,
            true,
            false,
            new[] { new FakeLibraryChart("ADVANCED", 70, 80_003, new[] { 2, 0, 0, 4, 0, 0, 0, 0, 1, 0 }) })
    };

    private static void AssertNotDownloadedConfirmKeptSongSelect(GameStateSnapshot state, int songCount)
    {
        Assert.Equal("SongSelect", state.StageType);
        Assert.False(state.IsTransitioning, $"Confirm left song select: {state}");
        Assert.Equal(nameof(SongSelectionTab.LatestSongs), state.SongSelectTab);
        Assert.Equal(FreshSongTitle, state.SelectedSongTitle);
        Assert.False(state.SelectedSongDownloaded);
        Assert.Equal(songCount, state.LatestSongCount);
    }

    private static Task<GameStateSnapshot> WaitSongSelectAsync(
        JsonRpcGameClient client,
        Func<GameStateSnapshot, bool> predicate,
        TimeSpan timeout,
        string description,
        CancellationToken cancellationToken) =>
        Eventually.UntilAsync(
            t => client.GetGameStateAsync(t),
            s => s.StageType == "SongSelect" && !s.IsTransitioning && predicate(s),
            timeout,
            TimeSpan.FromMilliseconds(50),
            description,
            cancellationToken);

    private static Task<GameStateSnapshot> WaitTabAsync(
        JsonRpcGameClient client, SongSelectionTab tab, CancellationToken cancellationToken) =>
        WaitSongSelectAsync(
            client,
            s => s.SongSelectTab == tab.ToString(),
            TimeSpan.FromSeconds(20),
            $"the {tab} tab",
            cancellationToken);

    private static Task ClickNeonTabAsync(
        JsonRpcGameClient client, SongSelectionTab tab, int tabCount, CancellationToken cancellationToken)
    {
        var index = SongSelectionNeonLayout.Tabs.Cells.Select(cell => cell.Tab).ToList().IndexOf(tab);
        var centre = SongSelectionNeonLayout.Tabs.Slot(index, tabCount).Center;
        return client.ClickAsync(centre.X, centre.Y, cancellationToken);
    }

    private static async Task<GameStateSnapshot> DrawTwiceAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        string name,
        CancellationToken cancellationToken)
    {
        await CaptureCompletedFrameAsync(client, fixture, $"{name}-a.png", cancellationToken);
        await CaptureCompletedFrameAsync(client, fixture, $"{name}-b.png", cancellationToken);
        return await client.GetGameStateAsync(cancellationToken);
    }

    /// <summary>
    /// Enter leaves Result, but while the entrance plays it only finishes that, so it is pressed
    /// again if the game is still there.
    /// </summary>
    private static async Task LeaveResultAsync(JsonRpcGameClient client, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), token);
            try
            {
                await Eventually.UntilAsync(
                    t => client.GetGameStateAsync(t),
                    s => s.StageType != "Result" || s.IsTransitioning,
                    TimeSpan.FromSeconds(5),
                    TimeSpan.FromMilliseconds(50),
                    "Enter to leave Result",
                    token);
                return;
            }
            catch (TimeoutException) when (attempt < 5)
            {
            }
        }
    }
}
