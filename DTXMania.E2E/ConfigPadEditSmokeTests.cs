using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// Black-box pads-only Config smoke (HPA-1120): a player with only drum pads can
/// take the item list from the category menu, navigate to Input Adjust, edit its
/// value up and down in NX-style value-edit mode (CY starts/ends editing, HT
/// raises, LT lowers), leave editing both via CY and LC while keeping item focus,
/// flip the deferred VSync Wait toggle, and see VSync applied to the live window
/// only when leaving Config for Title. Every pad hit is followed by an
/// <see cref="Eventually.UntilAsync"/> wait on the telemetry value that hit
/// changes, so two hits can never collapse into one frame on a slow runner.
/// </summary>
[Trait("Category", "E2E")]
public sealed class ConfigPadEditSmokeTests
{
    // Pad lanes through the production DrumPadSystemKeys mapping (non-Performance stages):
    // HT (lane 4) -> MoveUp, LT (lane 6) -> MoveDown, CY (lane 8) -> Activate,
    // LC (lane 0) -> Back (Title excluded so a stray hit cannot open the quit prompt).
    private const int HighTomNote = 48;
    private const int LowTomNote = 45;
    private const int CymbalNote = 49;
    private const int LeftCymbalNote = 57;

    // Steps 9–11 apply VSync to the live window; on macOS the DesktopGL swap blocks
    // until a vblank arrives, so these steps time out when the display is asleep —
    // run unattended sessions under `caffeinate -d -u -t <seconds>`.
    [Fact(Timeout = 240_000)]
    public async Task PadsOnly_ShouldEditInputAdjustBothWaysAndApplyVSyncOnLeave()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-config-pads-" + Guid.NewGuid().ToString("N"));
        var apiPort = E2EGameLaunch.ResolveApiPort();
        var fixture = E2EFixtureBuilder.Build(runRoot, repoRoot, apiPort, enableAutoPlayLanes: false);
        // The fixture already seeds InputAdjustMs=0, VSyncWait=False, FullScreen=False.
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        E2EConfigPersistence.SeedRows(fixture, new Dictionary<string, string>
        {
            [$"MIDI.{HighTomNote}"] = 4.ToString(invariant),
            [$"MIDI.{LowTomNote}"] = 6.ToString(invariant),
            [$"MIDI.{CymbalNote}"] = 8.ToString(invariant),
            [$"MIDI.{LeftCymbalNote}"] = 0.ToString(invariant),
        });

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var process = bundle.Process;
        var client = bundle.Client;

        Task HitAsync(int note, CancellationToken token) =>
            client.SendMidiNoteAsync(note, velocity: 100, TimeSpan.FromMilliseconds(20), token);

        // The last state observed during the run and the screenshot taken right
        // before disposal, so failure artifacts survive a game that is already
        // gone (post-dispose persistence checks, crashed process).
        GameStateSnapshot? lastState = null;
        byte[]? preDisposeScreenshot = null;

        // Same probe the waits already run; it just remembers the freshest answer.
        async Task<GameStateSnapshot> ProbeAsync(CancellationToken token)
        {
            var state = await client.GetGameStateAsync(token);
            lastState = state;
            return state;
        }

        // Set only after every assertion passed; while false, the finally cleanup
        // writes are best-effort so they cannot replace the in-flight failure.
        var succeeded = false;

        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true));
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);

            // 1. Boot to a settled Title, then jump into Config through its DTXMania fade.
            lastState = await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);
            await client.ChangeStageAsync("Config", cancellation.Token);
            lastState = await WaitForSettledStageAsync(client, "Config", TimeSpan.FromSeconds(45), cancellation.Token);

            // 2. CY takes the item list from the menu; it lands on the first item.
            await HitAsync(CymbalNote, cancellation.Token);
            var selectedItem = (await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => string.Equals(state.ConfigSelectedItem, "Screen Resolution", StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "item list focus on 'Screen Resolution'",
                cancellation.Token)).ConfigSelectedItem;

            // 3. LT walks down one item per hit until Input Adjust (at most 20 hits);
            // each hit waits for a NON-NULL selection that CHANGED from the previous one —
            // "not equal to old" alone would also be satisfied by losing the selection
            // (e.g. focus snapping back to the menu) instead of a real item move.
            for (var hits = 0; hits < 20 && !string.Equals(selectedItem, "Input Adjust", StringComparison.Ordinal); hits++)
            {
                await HitAsync(LowTomNote, cancellation.Token);
                var previous = selectedItem;
                selectedItem = (await Eventually.UntilAsync(
                    token => ProbeAsync(token),
                    state => state.ConfigSelectedItem != null
                        && !string.Equals(state.ConfigSelectedItem, previous, StringComparison.Ordinal),
                    TimeSpan.FromSeconds(10),
                    TimeSpan.FromMilliseconds(20),
                    $"item selection moves off '{previous}' to another item",
                    cancellation.Token)).ConfigSelectedItem;
            }

            Assert.Equal("Input Adjust", selectedItem);

            // 4. CY on the integer item starts value editing; the value is unchanged.
            await HitAsync(CymbalNote, cancellation.Token);
            await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => state.ConfigValueEditing == true
                    && string.Equals(state.ConfigSelectedValue, "0 ms", StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "value editing starts with '0 ms'",
                cancellation.Token);

            // 5. HT raises (+1 step each) and LT lowers; wait on the value after every hit.
            await HitAndWaitValueAsync(client, ProbeAsync, HighTomNote, "+1 ms", cancellation.Token);
            await HitAndWaitValueAsync(client, ProbeAsync, HighTomNote, "+2 ms", cancellation.Token);
            await HitAndWaitValueAsync(client, ProbeAsync, HighTomNote, "+3 ms", cancellation.Token);
            await HitAndWaitValueAsync(client, ProbeAsync, LowTomNote, "+2 ms", cancellation.Token);

            // 6. CY while editing ends editing; item focus and value are kept.
            await HitAsync(CymbalNote, cancellation.Token);
            var afterCommit = await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => state.ConfigValueEditing == false,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "CY ends value editing",
                cancellation.Token);
            Assert.Equal("Input Adjust", afterCommit.ConfigSelectedItem);
            Assert.Equal("+2 ms", afterCommit.ConfigSelectedValue);

            // 7. CY re-enters editing, then LC ends editing too — and keeps item focus,
            // so the stage stays in Config with the list still focused on Input Adjust.
            await HitAsync(CymbalNote, cancellation.Token);
            await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => state.ConfigValueEditing == true,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "value editing restarts",
                cancellation.Token);
            await HitAsync(LeftCymbalNote, cancellation.Token);
            var afterBack = await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => state.ConfigValueEditing == false
                    && string.Equals(state.ConfigSelectedItem, "Input Adjust", StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "LC ends editing while keeping the item focus",
                cancellation.Token);
            Assert.Equal("+2 ms", afterBack.ConfigSelectedValue);

            // 8. HT moves to VSync Wait; CY flips the toggle without an edit mode.
            // The change is deferred: the live window still runs without VSync.
            await HitAsync(HighTomNote, cancellation.Token);
            await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => string.Equals(state.ConfigSelectedItem, "VSync Wait", StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "item selection on 'VSync Wait'",
                cancellation.Token);
            await HitAsync(CymbalNote, cancellation.Token);
            var afterToggle = await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => string.Equals(state.ConfigSelectedValue, "ON", StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "VSync Wait toggled to 'ON'",
                cancellation.Token);
            Assert.False(afterToggle.ConfigValueEditing);
            Assert.False(afterToggle.DisplayVSync);

            // 9. LC returns focus to the category menu, LC there exits to Title
            // through ExitToTitle's 0.3 s crossfade (which also applies VSync). The wait
            // requires the CONFIG stage settled (not transitioning) with no selected
            // item — a regression where the first LC exits to Title must not satisfy it
            // (on Title the selection is null too, but the stage is not Config).
            await HitAsync(LeftCymbalNote, cancellation.Token);
            var menuState = await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => state.ConfigSelectedItem == null
                    && string.Equals(state.StageType, "Config", StringComparison.Ordinal)
                    && !state.IsTransitioning,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "menu focus (no selected item) while Config is settled",
                cancellation.Token);
            Assert.False(menuState.DisplayVSync);
            await HitAsync(LeftCymbalNote, cancellation.Token);
            lastState = await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);

            // 10. The live window picked up the deferred VSync change on leaving Config.
            await Eventually.UntilAsync(
                token => ProbeAsync(token),
                state => state.DisplayVSync == true,
                TimeSpan.FromSeconds(15),
                TimeSpan.FromMilliseconds(50),
                "live window VSync applied after leaving Config",
                cancellation.Token);

            // 11. Dispose the game, then read the authoritative rows: the edits were
            // flushed on exit, so the database carries both persisted values. Keep the
            // last live state and a screenshot from before disposal so a persistence
            // failure keeps its diagnostics once the game is gone.
            try
            {
                using var stateTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                lastState = await client.GetGameStateAsync(stateTimeout.Token);
            }
            catch
            {
                // Best-effort: the run's probes already populated lastState.
            }
            try
            {
                using var preDisposeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var imageData = await client.TakeScreenshotBase64Async(preDisposeTimeout.Token);
                if (!string.IsNullOrWhiteSpace(imageData))
                {
                    preDisposeScreenshot = Convert.FromBase64String(imageData);
                }
            }
            catch
            {
                // Best-effort: the failure artifacts note when no capture exists.
            }
            await bundle.DisposeAsync();
            var persistedRows = E2EConfigPersistence.LoadRows(fixture);
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                "config-pads-persisted-rows.txt",
                string.Join('\n', persistedRows
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={pair.Value}")));
            Assert.Equal("2", persistedRows["InputAdjustMs"]);
            Assert.Equal("True", persistedRows["VSyncWait"]);
            succeeded = true;
        }
        catch (Exception ex)
        {
            await WriteFailureArtifactsAsync(
                fixture, ex, client, "config-pads", lastState, preDisposeScreenshot);
            throw;
        }
        finally
        {
            if (succeeded)
            {
                E2EArtifactWriter.CopyFixtureFiles(fixture);
                await WriteProcessLogsAsync(fixture, process, "config-pads");
            }
            else
            {
                // A failure is already in flight; a cleanup write throwing here
                // would replace it. Swallow — but never silently: collect every
                // suppressed exception and record it durably as an artifact too
                // (Console.Error alone is invisible at default VSTest verbosity).
                var suppressed = new List<(string Write, Exception Exception)>();
                try
                {
                    E2EArtifactWriter.CopyFixtureFiles(fixture);
                }
                catch (Exception cleanup)
                {
                    suppressed.Add(("CopyFixtureFiles", cleanup));
                    Console.Error.WriteLine($"[config-pads] cleanup failure suppressed (CopyFixtureFiles): {cleanup}");
                }
                try
                {
                    await WriteProcessLogsAsync(fixture, process, "config-pads");
                }
                catch (Exception cleanup)
                {
                    suppressed.Add(("process logs", cleanup));
                    Console.Error.WriteLine($"[config-pads] cleanup failure suppressed (process logs): {cleanup}");
                }
                if (suppressed.Count > 0)
                {
                    var report = string.Join(
                        "\n\n",
                        suppressed.Select(entry => $"[{entry.Write}] {entry.Exception}"));
                    // Guarded too: the artifact write must never replace the
                    // original failure either.
                    try
                    {
                        await E2EArtifactWriter.WriteTextAsync(
                            fixture,
                            "config-pads-cleanup-suppressed.txt",
                            "Suppressed cleanup failures (the original test failure is still the one reported):\n\n"
                            + report + "\n");
                    }
                    catch (Exception write)
                    {
                        Console.Error.WriteLine($"[config-pads] cleanup failure suppressed (suppressed-exceptions artifact): {write}");
                    }
                }
            }
        }
    }

    /// <summary>
    /// One pad hit followed by a wait on the <c>ConfigSelectedValue</c> that hit
    /// changes, so the next hit can never collapse into the same frame.
    /// </summary>
    private static async Task HitAndWaitValueAsync(
        JsonRpcGameClient client,
        Func<CancellationToken, Task<GameStateSnapshot>> probe,
        int note,
        string expectedValue,
        CancellationToken cancellationToken)
    {
        await client.SendMidiNoteAsync(note, velocity: 100, TimeSpan.FromMilliseconds(20), cancellationToken);
        await Eventually.UntilAsync(
            probe,
            state => string.Equals(state.ConfigSelectedValue, expectedValue, StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(20),
            $"ConfigSelectedValue becomes '{expectedValue}'",
            cancellationToken);
    }

    /// <summary>
    /// Failure artifacts covering the WHOLE run, including the post-dispose
    /// persistence checks: final state JSON (fetched live while the game still
    /// answers, otherwise the last state observed during the run), the exception
    /// text, and a screenshot (live capture, else the capture taken right before
    /// disposal, else a note). Every write is individually guarded so artifact
    /// collection can never hide the original failure.
    /// </summary>
    private static async Task WriteFailureArtifactsAsync(
        E2EFixture fixture,
        Exception exception,
        JsonRpcGameClient client,
        string artifactPrefix,
        GameStateSnapshot? lastObservedState,
        byte[]? preDisposeScreenshot)
    {
        var notes = new List<string>();

        GameStateSnapshot? failureState = null;
        try
        {
            using var stateTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            failureState = await client.GetGameStateAsync(stateTimeout.Token);
        }
        catch
        {
            // The game is gone or disposed; fall back to the last observed state.
        }
        failureState ??= lastObservedState;
        if (failureState is not null)
        {
            try
            {
                await E2EArtifactWriter.WriteJsonAsync(
                    fixture, $"{artifactPrefix}-failure-state.json", failureState);
            }
            catch (Exception write)
            {
                notes.Add($"Game-state JSON write failed: {write}");
            }
        }
        else
        {
            notes.Add("No game-state JSON available: the game never answered a probe.");
        }

        var screenshotWritten = false;
        try
        {
            using var screenshotTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            screenshotWritten = await SaveScreenshotAsync(
                client,
                fixture,
                $"{artifactPrefix}-failure-screenshot.png",
                screenshotTimeout.Token) is not null;
        }
        catch (Exception captureOrWrite)
        {
            // Transport failure means the game is gone; a write failure inside the save
            // must surface as the actual error, not as "game unavailable".
            notes.Add($"Live failure screenshot capture/save failed: {captureOrWrite.Message}");
        }
        if (!screenshotWritten && preDisposeScreenshot is not null)
        {
            try
            {
                Directory.CreateDirectory(fixture.ArtifactRoot);
                await File.WriteAllBytesAsync(
                    Path.Combine(fixture.ArtifactRoot, $"{artifactPrefix}-failure-screenshot.png"),
                    preDisposeScreenshot);
                screenshotWritten = true;
            }
            catch (Exception write)
            {
                notes.Add($"Pre-dispose screenshot file write failed: {write}");
            }
        }
        if (!screenshotWritten)
        {
            notes.Add("No screenshot available: the game was not alive and no pre-dispose capture succeeded.");
        }

        try
        {
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                $"{artifactPrefix}-failure.txt",
                notes.Count == 0
                    ? exception.ToString()
                    : exception.ToString() + "\n\n" + string.Join('\n', notes));
        }
        catch
        {
            // Failure artifacts must never hide the original failure.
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
