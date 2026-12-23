using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// HPA-1165 black-box smoke for the song-select corner tabs on skins that ship
/// the five art files (song list header + three tab icons + selection ring):
/// the control loads only for such skins, and tabs switch by icon click, Tab
/// key and floor tom alike. A generated minimal skin (solid-colour PNGs written
/// with the standard library) makes the fixture skin validate, so both launches
/// really run on it — telemetry must report its SkinPath before the first
/// click, or everything below would pass or fail on the bundled CX Neon
/// fallback instead:
/// 1. Full pack: clicking Recent, Bookmarks and All Songs in turn lands on
///    each tab.
/// 2. Three Tab presses and, separately, three floor tom hits (spaced beyond
///    the 0.5 s double-hit window, measured from each observed switch) cycle
///    Recent -> Bookmarks -> All Songs. Each Tab tap is held down until the
///    new tab is observed and only then released: a press and release of one
///    tap drained in the same update would lose the rising edge. Two
///    completed screenshots follow, one after the other, before the next
///    input: the first capture can catch a draw already under way while the
///    second follows another update.
/// 3. Partial pack (no 5_tab cursor.png): the control is off, so a click on
///    the Bookmarks slot is ignored and a following Tab press goes All Songs
///    -> Recent; had the click been honored, Tab would have gone Bookmarks
///    -> All Songs and the wait below would time out instead.
/// </summary>
[Trait("Category", "E2E")]
public sealed class SongSelectCornerTabsSmokeTests
{
    // GM high floor tom note, seeded as MIDI.<note> -> lane 7 (floor tom), the
    // pad that cycles song-select tabs like the Tab key. Hits stay more than
    // the stage's 0.5 s double-hit window apart so each one cycles exactly once.
    private const int FloorTomNote = 43;
    private const int FloorTomLaneIndex = 7;
    private const double FloorTomQuietMilliseconds = 700;

    // Corner-tab hit areas in 1280x720 space (SongSelectionUILayout.CornerTabs).
    private const int TabClickY = 47;
    private const int AllSongsClickX = 841;
    private const int RecentClickX = 936;
    private const int BookmarksClickX = 1031;

    [Fact(Timeout = 420_000)]
    public async Task CornerTabSkins_ShouldSwitchTabsByClicksTabKeyAndFloorTom()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(400));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        E2EFixture? currentFixture = null;
        GameProcessDriver? currentProcess = null;
        JsonRpcGameClient? currentClient = null;
        GameStateSnapshot? lastState = null;
        var currentPrefix = "corner-tabs";

        async Task<GameStateSnapshot> ProbeAsync(CancellationToken token)
        {
            var state = await currentClient!.GetGameStateAsync(token);
            lastState = state;
            return state;
        }

        Task<GameStateSnapshot> WaitTabAsync(string expectedTab, CancellationToken token) =>
            Eventually.UntilAsync(
                ProbeAsync,
                state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                    && !state.IsTransitioning
                    && string.Equals(state.SongSelectTab, expectedTab, StringComparison.Ordinal),
                TimeSpan.FromSeconds(15),
                TimeSpan.FromMilliseconds(50),
                $"active song-select tab becomes '{expectedTab}'",
                token);

        Task<GameStateSnapshot> WaitSettledSongSelectAsync(string expectedTab, CancellationToken token) =>
            Eventually.UntilAsync(
                ProbeAsync,
                state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                    && !state.IsTransitioning
                    && string.Equals(state.StagePhase, "Normal", StringComparison.Ordinal)
                    && string.Equals(
                        state.SelectedSongTitle,
                        E2EFixtureBuilder.SongTitle,
                        StringComparison.Ordinal)
                    && string.Equals(state.SongSelectTab, expectedTab, StringComparison.Ordinal),
                TimeSpan.FromSeconds(45),
                TimeSpan.FromMilliseconds(250),
                $"settled SongSelect showing '{E2EFixtureBuilder.SongTitle}' on tab '{expectedTab}'",
                token);

        Task CaptureCompletedScreenshotAsync(string fileName, CancellationToken token) =>
            CaptureCompletedFrameAsync(currentClient!, currentFixture!, fileName, token);

        async Task ClickAndExpectTabAsync(int x, string expectedTab, CancellationToken token)
        {
            await currentClient!.ClickAsync(x, TabClickY, token);
            await WaitTabAsync(expectedTab, token);
        }

        async Task AwaitTabBarrierAsync(string expectedTab, string artifactPrefix, CancellationToken token)
        {
            await WaitTabAsync(expectedTab, token);
            // Two completed captures before the next input: the first can catch
            // a draw already under way, the second follows another update, so
            // the next press can never share one update with this input.
            await CaptureCompletedScreenshotAsync($"{artifactPrefix}-a.png", token);
            await CaptureCompletedScreenshotAsync($"{artifactPrefix}-b.png", token);
        }

        // Hold Tab until telemetry observes the switch (see PressKeyUntilAsync).
        Task PressTabAndWaitAsync(string expectedTab, CancellationToken token) =>
            PressKeyUntilAsync(currentClient!, "Tab", t => WaitTabAsync(expectedTab, t), token);

        async Task TapTabKeyAndExpectTabAsync(string expectedTab, string artifactPrefix, CancellationToken token)
        {
            await PressTabAndWaitAsync(expectedTab, token);
            await AwaitTabBarrierAsync(expectedTab, artifactPrefix, token);
        }

        async Task TapFloorTomAndExpectTabAsync(string expectedTab, string artifactPrefix, CancellationToken token)
        {
            await currentClient!.SendMidiNoteAsync(
                FloorTomNote, velocity: 100, TimeSpan.FromMilliseconds(20), token);
            // The quiet period starts at the OBSERVED switch, not at the send:
            // a delayed first delivery could otherwise leave processed hits
            // closer than the 0.5 s double-hit window, and the next hit would
            // open Search & Filter instead of cycling exactly one tab.
            await WaitTabAsync(expectedTab, token);
            await Task.Delay(TimeSpan.FromMilliseconds(FloorTomQuietMilliseconds), token);
            await CaptureCompletedScreenshotAsync($"{artifactPrefix}-a.png", token);
            await CaptureCompletedScreenshotAsync($"{artifactPrefix}-b.png", token);
        }

        async Task LaunchAndEnterSongSelectAsync(
            GameProcessDriver process,
            JsonRpcGameClient client,
            bool enableSimulatedMidi,
            string expectedTab,
            CancellationToken token)
        {
            process.Start(E2EGameLaunch.CreateOptions(currentFixture!, enableSimulatedMidi));
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                token);
            await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), token);

            // Before the FIRST click of the launch, telemetry must report the
            // fixture skin: without a validating background file the game
            // silently falls back to bundled CX Neon and every tab assertion
            // below would run on the wrong skin.
            AssertFixtureSkin(currentFixture!, (await ProbeAsync(token)).SkinPath);

            await Task.Delay(500, token);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), token);
            await WaitSettledSongSelectAsync(expectedTab, token);
        }

        // One guarded launch per fixture: currentFixture is set FIRST so every
        // setup step, the scenario and any failure artifacts bind to THIS
        // fixture — nothing after Build may run outside this try. The catch
        // captures live state and a screenshot from the still-running game
        // BEFORE the finally disposes the bundle.
        async Task RunLaunchAsync(
            E2EFixture fixture,
            string prefix,
            string artifactSubFolder,
            bool includeTabCursor,
            bool seedMidiRow,
            bool enableSimulatedMidi,
            Func<CancellationToken, Task> scenario,
            CancellationToken token)
        {
            E2EClientBundle? bundle = null;
            try
            {
                currentFixture = null;
                // Each launch starts with no stale state, so a failure before the
                // game ever answers a probe cannot report the previous game's state.
                lastState = null;
                currentPrefix = prefix;
                fixture = fixture with
                {
                    ArtifactRoot = Path.Combine(fixture.ArtifactRoot, artifactSubFolder)
                };
                currentFixture = fixture;
                WriteCornerTabSkinArt(fixture.SkinRoot, includeTabCursor);
                if (seedMidiRow)
                {
                    E2EConfigPersistence.SeedRows(fixture, new Dictionary<string, string>
                    {
                        [$"MIDI.{FloorTomNote}"] = FloorTomLaneIndex.ToString(invariant),
                    });
                }

                bundle = E2EGameLaunch.CreateClientBundle(fixture);
                currentProcess = bundle.Process;
                currentClient = bundle.Client;

                await LaunchAndEnterSongSelectAsync(
                    bundle.Process, bundle.Client, enableSimulatedMidi, "AllSongs", token);
                await scenario(token);
            }
            catch (Exception ex)
            {
                if (currentFixture is not null)
                {
                    await WriteFailureArtifactsAsync(
                        currentClient, currentFixture, currentPrefix, lastState, ex);
                }
                throw;
            }
            finally
            {
                try
                {
                    if (currentFixture is not null)
                    {
                        E2EArtifactWriter.CopyFixtureFiles(currentFixture);
                        if (currentProcess is not null)
                        {
                            await E2EArtifactWriter.WriteTextAsync(
                                currentFixture, $"{currentPrefix}-stdout.log", currentProcess.StandardOutput);
                            await E2EArtifactWriter.WriteTextAsync(
                                currentFixture, $"{currentPrefix}-stderr.log", currentProcess.StandardError);
                        }
                    }
                }
                catch (Exception cleanup)
                {
                    // A cleanup write throwing here must not replace the in-flight failure.
                    Console.Error.WriteLine($"[corner-tabs] cleanup write failed: {cleanup}");
                }

                // Dispose after the log writes; on the failure path the catch
                // has already taken the live state and screenshot. A dispose
                // failure must not replace the in-flight result either.
                if (bundle is not null)
                {
                    try
                    {
                        await bundle.DisposeAsync();
                    }
                    catch (Exception dispose)
                    {
                        Console.Error.WriteLine($"[corner-tabs] bundle dispose failed: {dispose}");
                    }
                }
                currentProcess = null;
                currentClient = null;
            }
        }

        async Task FullPackScenarioAsync(CancellationToken token)
        {
            // 1. Full pack: clicks land on each tab in turn.
            await ClickAndExpectTabAsync(RecentClickX, "RecentPlays", token);
            await ClickAndExpectTabAsync(BookmarksClickX, "Bookmarks", token);
            await ClickAndExpectTabAsync(AllSongsClickX, "AllSongs", token);

            // 2. Tab key three times cycles Recent -> Bookmarks -> All Songs.
            await TapTabKeyAndExpectTabAsync("RecentPlays", "corner-tabs-full-key-tap-1", token);
            await TapTabKeyAndExpectTabAsync("Bookmarks", "corner-tabs-full-key-tap-2", token);
            await TapTabKeyAndExpectTabAsync("AllSongs", "corner-tabs-full-key-tap-3", token);

            // Floor tom three times does the same, spaced beyond the double-hit
            // window so each hit cycles exactly one tab.
            await TapFloorTomAndExpectTabAsync("RecentPlays", "corner-tabs-full-floor-tom-1", token);
            await TapFloorTomAndExpectTabAsync("Bookmarks", "corner-tabs-full-floor-tom-2", token);
            await TapFloorTomAndExpectTabAsync("AllSongs", "corner-tabs-full-floor-tom-3", token);
        }

        async Task PartialPackScenarioAsync(CancellationToken token)
        {
            // 3. The control is off without the cursor art, so the click on the
            // Bookmarks slot is ignored and the tab stays AllSongs: the same
            // barrier the Tab taps use (tab wait + two completed screenshots)
            // proves the click has settled before Tab is pressed, so a stalled
            // runner cannot race it. A honored click would have moved to
            // Bookmarks, where Tab goes to AllSongs and the wait below would
            // time out instead.
            await currentClient!.ClickAsync(BookmarksClickX, TabClickY, token);
            await AwaitTabBarrierAsync("AllSongs", $"{currentPrefix}-click", token);
            await PressTabAndWaitAsync("RecentPlays", token);
        }

        // Full pack: all five corner-tab files plus the validating background.
        var builtFull = E2EFixtureBuilder.Build(
            Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-corner-tabs-full-" + Guid.NewGuid().ToString("N")),
            repoRoot,
            E2EGameLaunch.ResolveApiPort(),
            enableAutoPlayLanes: false);
        await RunLaunchAsync(
            builtFull,
            "corner-tabs-full",
            "full-pack",
            includeTabCursor: true,
            seedMidiRow: true,
            enableSimulatedMidi: true,
            FullPackScenarioAsync,
            cancellation.Token);

        // Partial pack: everything except 5_tab cursor.png, so the corner
        // tabs must NOT load and icon clicks must be ignored.
        var builtPartial = E2EFixtureBuilder.Build(
            Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-corner-tabs-partial-" + Guid.NewGuid().ToString("N")),
            repoRoot,
            E2EGameLaunch.ResolveApiPort(),
            enableAutoPlayLanes: false);
        await RunLaunchAsync(
            builtPartial,
            "corner-tabs-partial",
            "partial-pack",
            includeTabCursor: false,
            seedMidiRow: false,
            enableSimulatedMidi: false,
            PartialPackScenarioAsync,
            cancellation.Token);
    }

    /// <summary>
    /// Writes the corner-tab skin art into the fixture skin as solid-colour
    /// generated PNGs (never real skin art). The tab images use distinct
    /// colours so screenshots are readable.
    /// </summary>
    private static void WriteCornerTabSkinArt(string skinRoot, bool includeTabCursor)
    {
        var graphics = Path.Combine(skinRoot, "Graphics");
        // shortcut: 1_background.jpg is PNG content (StbImageSharp decodes by content, not extension); a real JPEG encoder is the upgrade if decoding ever keys on extension.
        TestPngWriter.WritePng(Path.Combine(graphics, "1_background.jpg"), 1280, 720, 0x10, 0x18, 0x20);
        TestPngWriter.WritePng(Path.Combine(graphics, "5_header song list.png"), 1280, 500, 0x20, 0x28, 0x34);
        TestPngWriter.WritePng(Path.Combine(graphics, "5_tab all.png"), 67, 63, 0xD8, 0x43, 0x3B);
        TestPngWriter.WritePng(Path.Combine(graphics, "5_tab recent.png"), 72, 63, 0x3B, 0xB5, 0x4F);
        TestPngWriter.WritePng(Path.Combine(graphics, "5_tab bookmarks.png"), 72, 63, 0x2F, 0x6F, 0xDE);
        if (includeTabCursor)
        {
            TestPngWriter.WritePng(Path.Combine(graphics, "5_tab cursor.png"), 120, 93, 0xF2, 0xC1, 0x2E);
        }
    }
}
