using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.UI.Layout;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// HPA-1107 black-box smoke for the CX Neon song select: clicks, keys and drum pads browse the
/// library and start one chart, and Result's note count proves that chart was played. A level
/// folder then starts the same song on its hardest chart and is still open afterwards
/// (DTXCX-98), and so is the author folder of a song that got its chart author from the pads
/// (DTXCX-87). The same run keeps a picture of the CX Neon gameplay screen (DTXCX-93) and the
/// game's picture of the CX Neon results screen (DTXCX-92). A second launch on a skin without
/// a Theme.ini shows that the Neon click targets are not there on classic skins.
/// </summary>
[Trait("Category", "E2E")]
public sealed class NeonSongSelectSmokeTests
{
    // GM drum notes, seeded as MIDI.<note> -> lane.
    private const int HiHatNote = 42;
    private const int HighTomNote = 48;
    private const int LowTomNote = 45;
    private const int FloorTomNote = 43;
    private const int RideNote = 51;

    private static readonly IReadOnlyDictionary<string, string> PadRows = new Dictionary<string, string>
    {
        [$"MIDI.{HiHatNote}"] = "1",
        [$"MIDI.{HighTomNote}"] = "4",
        [$"MIDI.{LowTomNote}"] = "6",
        [$"MIDI.{FloorTomNote}"] = "7",
        [$"MIDI.{RideNote}"] = "9",
    };

    private static readonly SongSelectionTab[] TabCycle =
    {
        SongSelectionTab.RecentPlays,
        SongSelectionTab.Bookmarks,
        SongSelectionTab.ByLevel,
        SongSelectionTab.ByArtist,
        SongSelectionTab.ByAuthor,
        SongSelectionTab.AllSongs,
    };

    [Fact(Timeout = 420_000)]
    public async Task CxNeon_ShouldBrowseAndPlayByClicksKeysAndPads()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(400));

        await RunLaunchAsync("neon", useBundledDefaultSkin: true, cancellation.Token,
            async (fixture, client, process, state, token) =>
            {
                AssertBundledSystemSkin(fixture, state.SkinPath);

                // Clicks, the Recent icon first.
                foreach (var tab in TabCycle)
                {
                    await ClickNeonTabAsync(client, tab, tabCount: 6, token);
                    await WaitTabAsync(client, tab, token);
                }

                foreach (var tab in TabCycle)
                {
                    await PressKeyUntilAsync(client, "Tab", t => WaitTabAsync(client, tab, t), token);
                    // The release has to be processed before the next tap.
                    await DrawTwiceAsync(client, fixture, $"neon-key-{tab}", token);
                }

                foreach (var tab in TabCycle)
                {
                    await HitAsync(client, FloorTomNote, token);
                    await WaitTabAsync(client, tab, token);
                    await DrawTwiceAsync(client, fixture, $"neon-tom-{tab}", token);
                }

                // Hits within 500 ms of each other count too; they do not open Search & Filter.
                foreach (var tab in new[] { SongSelectionTab.ByLevel, SongSelectionTab.AllSongs })
                {
                    await HitAsync(client, FloorTomNote, token);
                    await HitAsync(client, FloorTomNote, token);
                    await HitAsync(client, FloorTomNote, token);
                    await WaitTabAsync(client, tab, token);
                }

                // All Songs lists the BOX first, then the songs A-Z.
                await WaitSongAsync(client, E2EFixtureBuilder.NeonBoxTitle, token);
                await HitAsync(client, LowTomNote, token);
                await WaitSongAsync(client, E2EFixtureBuilder.NeonMultiSongTitle, token);
                await HitAsync(client, LowTomNote, token);
                await WaitSongAsync(client, E2EFixtureBuilder.NeonSoloSongTitle, token);
                await HitAsync(client, HighTomNote, token);
                state = await WaitSongAsync(client, E2EFixtureBuilder.NeonMultiSongTitle, token);

                var firstDifficulty = state.SelectedDifficulty;
                await DoubleHitUntilAsync(
                    client,
                    HiHatNote,
                    s => s.SelectedDifficulty != firstDifficulty,
                    "a hi-hat double hit to change the difficulty",
                    token);
                // A slow runner may still hold a resent pair: let it land before reading.
                state = await DrawTwiceAsync(client, fixture, "neon-double-hit", token);
                var title = E2EFixtureBuilder.NeonMultiSongTitle;
                Assert.Equal(title, state.SelectedSongTitle);
                var difficulty = Assert.NotNull(state.SelectedDifficulty);

                // "?" opens the drum guide, which telemetry does not show. The ride then only
                // closes it: without the guide it would have started the song.
                await PressKeyUntilAsync(
                    client, "OemQuestion", t => DrawTwiceAsync(client, fixture, "neon-guide", t), token);
                await HitAsync(client, RideNote, token);
                state = await DrawTwiceAsync(client, fixture, "neon-guide-closed", token);
                Assert.Equal("SongSelect", state.StageType);
                Assert.False(state.IsTransitioning, $"The ride hit left song select: {state}");

                await HitAsync(client, RideNote, token);
                // While a stage is still transitioning in, a snapshot can miss what it was given.
                var loading = await Eventually.UntilAsync(
                    t => client.GetGameStateAsync(t),
                    s => s.StageType is "SongTransition" or "Performance" or "Result" && !s.IsTransitioning,
                    TimeSpan.FromSeconds(45),
                    TimeSpan.FromMilliseconds(50),
                    "one ride hit to leave song select",
                    token);
                Assert.Equal(title, loading.SelectedSongTitle);
                Assert.Equal(difficulty, loading.SelectedDifficulty);

                // The chart plays for well over 10 s, so this wait cannot miss it.
                await Eventually.UntilAsync(
                    t => client.GetGameStateAsync(t),
                    s => s.StageType == "Performance" && !s.IsTransitioning && s.CurrentSongTimeMs >= 1000,
                    TimeSpan.FromSeconds(60),
                    TimeSpan.FromMilliseconds(100),
                    "the song to be playing",
                    token);
                await CaptureCompletedFrameAsync(client, fixture, "neon-gameplay.png", token);
                AssertShowsNeonLanes(Path.Combine(fixture.ArtifactRoot, "neon-gameplay.png"));

                var result = await WaitForCompletedResultAsync(client, token);
                Assert.DoesNotContain(
                    process.StandardOutput.Split('\n'),
                    line => line.Contains("CX Neon gameplay screen unavailable", StringComparison.Ordinal));
                // Startup scans this small library too fast to catch, so the log speaks for it: the
                // first frame was Neon, and no later one fell back.
                Assert.Contains("CX Neon startup screen drawn", process.StandardOutput);
                Assert.DoesNotContain(
                    process.StandardOutput.Split('\n'),
                    line => line.Contains("CX Neon startup screen unavailable", StringComparison.Ordinal));
                // Loading lasts about 3 s, too short to rely on catching; the log proves it ran.
                Assert.Contains("Stage transition to SongTransition completed", process.StandardOutput);
                // The bundled skin has the loading art and font, so the Neon view must not fall back.
                Assert.DoesNotContain(
                    process.StandardOutput.Split('\n'),
                    line => line.Contains("CX Neon loading screen unavailable", StringComparison.Ordinal));
                Assert.Equal(title, result.SelectedSongTitle);
                Assert.Equal(difficulty, result.SelectedDifficulty);
                // Title and difficulty only repeat the request; the note count names the file.
                Assert.Equal(E2EFixtureBuilder.NeonMultiNoteCounts[difficulty], result.TotalNotes);
                await E2EArtifactWriter.WriteJsonAsync(fixture, "neon-result-state.json", result);

                // The game writes this picture by itself once the entrance is over.
                var picture = await WaitForResultScreenshotAsync(fixture, token);
                await CopyValidatedPngAsync(picture, "neon-result.png", fixture.ArtifactRoot, token);
                // The classic screen writes the same picture, so only the log tells them apart.
                // Read it last, to include a fallback during the entrance.
                Assert.DoesNotContain(
                    process.StandardOutput.Split('\n'),
                    line => line.Contains("CX Neon results screen unavailable", StringComparison.Ordinal));

                await PlayFromLevelFolderAsync(client, token);
                await SetAuthorAndPlayFromItsFolderAsync(client, fixture, token);
            });
    }

    /// <summary>
    /// From Result: opens the level folder that holds only the song's third chart, plays it and
    /// comes back to the same row.
    /// </summary>
    private static async Task PlayFromLevelFolderAsync(JsonRpcGameClient client, CancellationToken token)
    {
        const string folder = "Level 7.00 \u2013 7.49";
        const string song = E2EFixtureBuilder.NeonMultiSongTitle;

        await LeaveResultAsync(client, token);
        await WaitSongAsync(client, song, token);
        await ClickNeonTabAsync(client, SongSelectionTab.ByLevel, tabCount: 6, token);
        var state = await WaitTabAsync(client, SongSelectionTab.ByLevel, token);

        // The bundled practice songs have level folders of their own, so walk down the list.
        for (var row = 0; row < 24 && state.SelectedSongTitle != folder; row++)
        {
            var left = state.SelectedSongTitle;
            await HitAsync(client, LowTomNote, token);
            state = await WaitSongSelectAsync(
                client, s => s.SelectedSongTitle != left, TimeSpan.FromSeconds(20), $"the row after '{left}'", token);
        }

        Assert.Equal(folder, state.SelectedSongTitle);
        await HitAsync(client, RideNote, token);
        await WaitSongSelectAsync(
            client, s => s.SongSelectFolder == folder, TimeSpan.FromSeconds(20), $"'{folder}' open", token);
        // A folder opens on its Back row.
        await HitAsync(client, LowTomNote, token);
        state = await WaitSongAsync(client, song, token);
        Assert.Equal(7.0, state.SelectedChartLevel);

        await HitAsync(client, RideNote, token);
        var result = await WaitForCompletedResultAsync(client, token);
        Assert.Equal(song, result.SelectedSongTitle);
        Assert.Equal(E2EFixtureBuilder.NeonMultiNoteCounts[2], result.TotalNotes);

        await LeaveResultAsync(client, token);
        await WaitSongSelectAsync(
            client,
            s => s.SongSelectTab == nameof(SongSelectionTab.ByLevel)
                && s.SongSelectFolder == folder
                && s.SelectedSongTitle == song,
            TimeSpan.FromSeconds(45),
            $"'{song}' in '{folder}' again",
            token);
    }

    /// <summary>
    /// From the song's row: gives it the one author there is with E and the pads, opens that
    /// author's folder, plays the song from there and comes back to the same row.
    /// </summary>
    private static async Task SetAuthorAndPlayFromItsFolderAsync(
        JsonRpcGameClient client, E2EFixture fixture, CancellationToken token)
    {
        const string author = E2EFixtureBuilder.NeonAuthor;
        const string song = E2EFixtureBuilder.NeonMultiSongTitle;

        // E does nothing while the list still moves.
        var state = await DrawTwiceAsync(client, fixture, "neon-before-author", token);
        Assert.Equal(song, state.SelectedSongTitle);
        Assert.Equal("", state.SelectedChartAuthor);
        await PressKeyUntilAsync(
            client, "E", t => DrawTwiceAsync(client, fixture, "neon-author-window", t), token);

        // The author is above "No author", which the song has now.
        await HitAsync(client, HighTomNote, token);
        await DrawTwiceAsync(client, fixture, "neon-author-window-moved", token);
        await HitAsync(client, RideNote, token);
        state = await WaitSongSelectAsync(
            client, s => s.SelectedChartAuthor == author, TimeSpan.FromSeconds(20), $"the author '{author}'", token);
        Assert.Equal(song, state.SelectedSongTitle);

        await ClickNeonTabAsync(client, SongSelectionTab.ByAuthor, tabCount: 6, token);
        await WaitTabAsync(client, SongSelectionTab.ByAuthor, token);
        await WaitSongAsync(client, author, token);
        await HitAsync(client, RideNote, token);
        await WaitSongSelectAsync(
            client, s => s.SongSelectFolder == author, TimeSpan.FromSeconds(20), $"'{author}' open", token);
        await HitAsync(client, LowTomNote, token);
        await WaitSongAsync(client, song, token);

        await HitAsync(client, RideNote, token);
        var result = await WaitForCompletedResultAsync(client, token);
        Assert.Equal(song, result.SelectedSongTitle);

        await LeaveResultAsync(client, token);
        await WaitSongSelectAsync(
            client,
            s => s.SongSelectTab == nameof(SongSelectionTab.ByAuthor)
                && s.SongSelectFolder == author
                && s.SelectedSongTitle == song,
            TimeSpan.FromSeconds(45),
            $"'{song}' in '{author}' again",
            token);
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

    [Fact(Timeout = 240_000)]
    public async Task SkinWithoutThemeIni_ShouldIgnoreTheNeonTabClick()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(220));

        await RunLaunchAsync("classic", useBundledDefaultSkin: false, cancellation.Token,
            async (fixture, client, _, state, token) =>
            {
                AssertFixtureSkin(fixture, state.SkinPath);

                await ClickNeonTabAsync(client, SongSelectionTab.RecentPlays, tabCount: 6, token);
                state = await DrawTwiceAsync(client, fixture, "classic-click", token);
                Assert.Equal(nameof(SongSelectionTab.AllSongs), state.SongSelectTab);

                // Tab goes from All Songs to Recent. A click honored late would leave Bookmarks.
                await PressKeyUntilAsync(
                    client, "Tab", t => WaitTabAsync(client, SongSelectionTab.RecentPlays, t), token);
                state = await DrawTwiceAsync(client, fixture, "classic-tab", token);
                Assert.Equal(nameof(SongSelectionTab.RecentPlays), state.SongSelectTab);
            });
    }

    /// <summary>
    /// Runs one game on a fresh fixture: starts it, waits for All Songs with the first row
    /// selected, runs the scenario and keeps the evidence.
    /// </summary>
    private static async Task RunLaunchAsync(
        string prefix,
        bool useBundledDefaultSkin,
        CancellationToken cancellationToken,
        Func<E2EFixture, JsonRpcGameClient, GameProcessDriver, GameStateSnapshot, CancellationToken, Task> scenario)
    {
        var fixture = E2EFixtureBuilder.BuildNeonSongSelectFixture(
            Path.Combine(Path.GetTempPath(), $"dtxmaniacx-e2e-neon-{prefix}-{Guid.NewGuid():N}"),
            E2EGameLaunch.ResolveRepoRoot(),
            E2EGameLaunch.ResolveApiPort(),
            useBundledDefaultSkin);
        fixture = fixture with { ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "neon-song-select", prefix) };
        E2EConfigPersistence.SeedRows(fixture, PadRows);

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var (process, client) = (bundle.Process, bundle.Client);
        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true));
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellationToken);
            await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellationToken);
            await Task.Delay(500, cancellationToken);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellationToken);
            var state = await Eventually.UntilAsync(
                t => client.GetGameStateAsync(t),
                s => s.StageType == "SongSelect"
                    && !s.IsTransitioning
                    && s.StagePhase == "Normal"
                    && s.SongSelectTab == nameof(SongSelectionTab.AllSongs)
                    && s.SelectedSongTitle == E2EFixtureBuilder.NeonBoxTitle,
                TimeSpan.FromSeconds(45),
                TimeSpan.FromMilliseconds(250),
                $"All Songs showing '{E2EFixtureBuilder.NeonBoxTitle}'",
                cancellationToken);

            await scenario(fixture, client, process, state, cancellationToken);
        }
        catch (Exception ex)
        {
            await WriteFailureArtifactsAsync(client, fixture, prefix, lastState: null, ex);
            throw;
        }
        finally
        {
            try
            {
                E2EArtifactWriter.CopyFixtureFiles(fixture);
                await E2EArtifactWriter.WriteTextAsync(fixture, $"{prefix}-stdout.log", process.StandardOutput);
                await E2EArtifactWriter.WriteTextAsync(fixture, $"{prefix}-stderr.log", process.StandardError);
            }
            catch (Exception cleanup)
            {
                Console.Error.WriteLine($"[neon-song-select] cleanup write failed: {cleanup}");
            }
        }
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

    private static Task<GameStateSnapshot> WaitSongAsync(
        JsonRpcGameClient client, string title, CancellationToken cancellationToken) =>
        WaitSongSelectAsync(
            client,
            s => s.SelectedSongTitle == title,
            TimeSpan.FromSeconds(20),
            $"'{title}' selected",
            cancellationToken);

    /// <summary>Clicks the middle of a tab's CX Neon icon, with the tab count on screen.</summary>
    private static Task ClickNeonTabAsync(
        JsonRpcGameClient client, SongSelectionTab tab, int tabCount, CancellationToken cancellationToken)
    {
        var index = SongSelectionNeonLayout.Tabs.Cells.Select(cell => cell.Tab).ToList().IndexOf(tab);
        var centre = SongSelectionNeonLayout.Tabs.Slot(index, tabCount).Center;
        return client.ClickAsync(centre.X, centre.Y, cancellationToken);
    }

    /// <summary>
    /// The solid part of the CX Neon lane frame, both sides, above the pads. The classic
    /// playfield plays the same chart to the same result but has no such frame there.
    /// </summary>
    private static void AssertShowsNeonLanes(string screenshotPath)
    {
        // The chart has snare notes only, so no chip, word or spark reaches the frame.
        const int tolerance = 8;
        var sheetPath = Path.Combine(E2EGameLaunch.ResolveRepoRoot(), "System", TexturePath.NeonPlayLanes);
        var sheet = Assert.IsType<DecodedImage>(ImageFileDecoder.TryDecode(sheetPath, out _));
        var screen = Assert.IsType<DecodedImage>(ImageFileDecoder.TryDecode(screenshotPath, out _));

        int compared = 0, different = 0;
        foreach (var side in new[] { PerformanceNeonLayout.LanesLeftFrame, PerformanceNeonLayout.LanesRightFrame })
        {
            for (int y = side.Top; y < PerformanceNeonLayout.PadStrip.Top; y++)
            {
                for (int x = side.Left; x < side.Right; x++)
                {
                    int from = (y * sheet.Width + x) * 4;
                    if (sheet.Pixels[from + 3] != 255)
                        continue;
                    int at = ((y + PerformanceNeonLayout.Lanes.Y) * screen.Width
                        + x + PerformanceNeonLayout.Lanes.X) * 4;
                    compared++;
                    if (Enumerable.Range(0, 3).Any(
                        channel => Math.Abs(sheet.Pixels[from + channel] - screen.Pixels[at + channel]) > tolerance))
                        different++;
                }
            }
        }

        Assert.True(compared > 0, $"{sheetPath} has no solid lane frame.");
        Assert.True(
            different == 0,
            $"{different} of {compared} CX Neon lane frame pixels are not in {screenshotPath}: was classic Lanes drawn?");
    }

    // Released at once, which keeps the two hits of a double hit close together.
    private static Task HitAsync(JsonRpcGameClient client, int note, CancellationToken cancellationToken) =>
        client.SendMidiNoteAsync(note, velocity: 100, TimeSpan.Zero, cancellationToken);

    /// <summary>
    /// Hits a pad twice inside the stage's 0.5 s double-hit window. A slow runner can deliver
    /// the two further apart; the stage then only remembers the second, so the pair is sent
    /// again, after a wait that is longer than the window.
    /// </summary>
    private static async Task<GameStateSnapshot> DoubleHitUntilAsync(
        JsonRpcGameClient client,
        int note,
        Func<GameStateSnapshot, bool> predicate,
        string description,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            await HitAsync(client, note, cancellationToken);
            await HitAsync(client, note, cancellationToken);
            try
            {
                return await WaitSongSelectAsync(
                    client, predicate, TimeSpan.FromSeconds(3), description, cancellationToken);
            }
            catch (TimeoutException) when (attempt < 5)
            {
            }
        }
    }

    /// <summary>
    /// Two completed screenshots, so that every input sent before has been processed. Returns
    /// the state after them.
    /// </summary>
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
}
