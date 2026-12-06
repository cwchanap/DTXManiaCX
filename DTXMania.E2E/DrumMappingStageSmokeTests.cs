using System.Text.Json;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// Black-box smoke for the visual drum-mapping stage (<c>StageType.DrumConfig</c>): navigate to
/// the stage, listen on the focused lane, hit a key to bind it, then Back (= save &amp; exit),
/// and assert the new binding was persisted to the sandbox <c>config.db</c> (the authoritative
/// SQLite store since HPA-190). This exercises the live render + capture + save round-trip that
/// the headless unit suite structurally cannot reach.
/// </summary>
[Trait("Category", "E2E")]
public sealed class DrumMappingStageSmokeTests
{
    // Focus starts on the first lane row (Left Cymbal, lane 0). We append "Key.Z", a key not
    // otherwise bound and not reserved for navigation, so the capture is accepted (append model).
    private const int DefaultFocusedLane = 0;
    private const string BindKey = "Z";
    private const string ExpectedBindingId = "Key.Z";
    // Lane 0 (Left Cymbal) default binding restored by Reset: Key.A.
    private const string DefaultLaneKeyAfterReset = "A";
    private const string DefaultLaneButtonIdAfterReset = "Key.A";
    // Drum-note tail bars (2 s each at 120 BPM) for the fixtures whose relaunch enters gameplay.
    private const int RelaunchTailBars = 5;

    [Fact(Timeout = 360_000)]
    public async Task DrumMapping_BindKeyThenBack_PersistsBindingToConfig()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-drum-" + Guid.NewGuid().ToString("N"));
        var apiPort = E2EGameLaunch.ResolveApiPort();
        // Manual-play fixture: no AutoPlay rows, so relaunch gameplay publishes
        // lane-hit telemetry only for real input instead of automated hits.
        // The tail bars keep the relaunch gameplay alive for ~10 s so the lane-hit
        // probes cannot run into Result behind a slow runner.
        var fixture = E2EFixtureBuilder.Build(
            runRoot, repoRoot, apiPort, enableAutoPlayLanes: false, drumNoteTailBars: RelaunchTailBars);
        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var process = bundle.Process;
        var client = bundle.Client;
        E2EClientBundle? relaunchBundle = null;

        try
        {
            var startOptions = E2EGameLaunch.CreateOptions(fixture);
            process.Start(startOptions);
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);

            // Let the game boot fully before jumping stages.
            await WaitForStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);

            // Jump straight to the drum-mapping stage via the API (the menu wiring itself is
            // covered by unit tests); this keeps the smoke independent of menu ordering.
            await client.ChangeStageAsync("DrumConfig", cancellation.Token);
            await WaitForStageAsync(client, "DrumConfig", TimeSpan.FromSeconds(45), cancellation.Token);
            // The stage reports its type as soon as the transition is queued; this settle covers
            // the fade transition + OnActivate (focus init) before we send input.
            await Task.Delay(500, cancellation.Token);

            // Enter on the focused lane (Left Cymbal, lane 0) starts listening.
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellation.Token);
            // Let listening start and the one-frame capture-skip clear before sending the bind key.
            await Task.Delay(700, cancellation.Token);

            // Hit the key to bind — captured and appended to the focused lane.
            await client.SendKeyAsync(BindKey, TimeSpan.FromMilliseconds(50), cancellation.Token);
            // Let the capture register before stopping.
            await Task.Delay(700, cancellation.Token);

            // First Back stops listening...
            await client.SendKeyAsync("Escape", TimeSpan.FromMilliseconds(50), cancellation.Token);
            // Let the stop propagate before the second Back triggers flush-and-exit.
            await Task.Delay(700, cancellation.Token);

            // ...second Back exits the stage; the capture was already live-applied to Config,
            // and Back flushes the deferred save on the way out.
            await client.SendKeyAsync("Escape", TimeSpan.FromMilliseconds(50), cancellation.Token);

            // Returning to Config proves the flush-on-exit path ran.
            await WaitForStageAsync(client, "Config", TimeSpan.FromSeconds(45), cancellation.Token);

            // ExitStage flushes the pending save before changing stage, so by the time we are
            // back in Config the authoritative config database already contains the binding.
            // The fixture seed contains no custom binding row, so a raw binding row
            // here can only exist because the game captured and saved it. Read the raw
            // rows through SqliteConfigStore: a ConfigManager load can rewrite the
            // database when migrations fire, manufacturing the state under test.
            var persistedRows = E2EConfigPersistence.LoadRows(fixture);
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                "drum-config-bindings.txt",
                FormatKeyBindings(persistedRows));

            // Assert the lane too so an entry bound to a different lane can't pass.
            Assert.True(persistedRows.TryGetValue(ExpectedBindingId, out var boundLaneRaw));
            Assert.Equal(
                DefaultFocusedLane.ToString(System.Globalization.CultureInfo.InvariantCulture),
                boundLaneRaw);

            // Section-4 persistence proof: verify the binding after relaunch.
            // Dispose the first game, then relaunch against the SAME app-data
            // (no fixture rebuild — the seeded database now carries whatever
            // the first run actually saved) and drive the bound key in manual
            // gameplay. The lane-hit telemetry can only report Key.Z on lane 0
            // if the relaunched game loaded the persisted binding into its
            // effective configuration.
            await bundle.DisposeAsync();
            relaunchBundle = E2EGameLaunch.CreateClientBundle(fixture);
            await EnterManualGameplayAsync(relaunchBundle, fixture, cancellation.Token);
            await relaunchBundle.Client.SendKeyAsync(
                BindKey, TimeSpan.FromMilliseconds(50), cancellation.Token);

            var laneHit = await Eventually.UntilAsync(
                token => relaunchBundle.Client.GetGameStateAsync(token),
                state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                    && state.LastLaneHitLane == DefaultFocusedLane
                    && string.Equals(state.LastLaneHitButtonId, ExpectedBindingId, StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "relaunch lane hit for the persisted binding",
                cancellation.Token);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "drum-relaunch-lane-hit.json", laneHit);
        }
        catch (Exception ex)
        {
            var artifactPrefix = relaunchBundle is null
                ? "drum-bind-first-run"
                : "drum-bind-relaunch";
            await WriteFailureArtifactsAsync(
                fixture,
                ex,
                relaunchBundle?.Client ?? client,
                artifactPrefix);
            throw;
        }
        finally
        {
            if (relaunchBundle is not null)
            {
                try
                {
                    await WriteProcessLogsAsync(fixture, relaunchBundle.Process, "drum-bind-relaunch");
                }
                finally
                {
                    await relaunchBundle.DisposeAsync();
                }
            }

            E2EArtifactWriter.CopyFixtureFiles(fixture);
            await WriteProcessLogsAsync(fixture, process, "drum-bind-first-run");
        }
    }

    /// <summary>
    /// Pads-only smoke for the drum-mapping stage through the simulated MIDI device and the
    /// production pad resolver: LT, LT, HT move the focus from Left Cymbal to Hi-Hat, a CY hit
    /// starts a one-hit listen, an unbound note is captured onto Hi-Hat, and an LC hit leaves
    /// (save &amp; exit). No keyboard input is sent after the stage jump, so the persisted row can
    /// only come from the pad route.
    /// </summary>
    [Fact(Timeout = 240_000)]
    public async Task DrumMapping_PadsOnly_MoveListenCaptureAndLeave_PersistsBinding()
    {
        const int highTomNote = 48, lowTomNote = 45, cymbalNote = 51, leftCymbalNote = 49;
        const int capturedNote = 46;
        const int hiHatLane = 1;
        var capturedButtonId = $"MIDI.{capturedNote}";

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-drum-pads-" + Guid.NewGuid().ToString("N"));
        var apiPort = E2EGameLaunch.ResolveApiPort();
        var fixture = E2EFixtureBuilder.Build(runRoot, repoRoot, apiPort, enableAutoPlayLanes: false);
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        E2EConfigPersistence.SeedRows(fixture, new Dictionary<string, string>
        {
            [$"MIDI.{leftCymbalNote}"] = 0.ToString(invariant),
            [$"MIDI.{highTomNote}"] = 4.ToString(invariant),
            [$"MIDI.{lowTomNote}"] = 6.ToString(invariant),
            [$"MIDI.{cymbalNote}"] = 8.ToString(invariant),
        });
        Assert.False(E2EConfigPersistence.LoadRows(fixture).ContainsKey(capturedButtonId));

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var process = bundle.Process;
        var client = bundle.Client;

        Task HitAsync(int note, CancellationToken token) =>
            client.SendMidiNoteAsync(note, velocity: 100, TimeSpan.FromMilliseconds(20), token);

        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true));
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);

            await WaitForStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);
            await client.ChangeStageAsync("DrumConfig", cancellation.Token);
            await WaitForStageAsync(client, "DrumConfig", TimeSpan.FromSeconds(45), cancellation.Token);
            // Settle past the fade + OnActivate (focus init) before sending input.
            await Task.Delay(500, cancellation.Token);

            // Focus starts on Left Cymbal (row 0): LT, LT, HT ends on Hi-Hat (row 1).
            foreach (var note in new[] { lowTomNote, lowTomNote, highTomNote })
            {
                await HitAsync(note, cancellation.Token);
                await Task.Delay(300, cancellation.Token);
            }

            // CY starts a one-hit listen on Hi-Hat (that frame only browses, so CY itself is
            // not captured); let the listen start before the next hit.
            await HitAsync(cymbalNote, cancellation.Token);
            await Task.Delay(700, cancellation.Token);

            // The unbound note is captured onto Hi-Hat and the pad-started listen stops.
            await HitAsync(capturedNote, cancellation.Token);
            await Task.Delay(700, cancellation.Token);

            // LC = Back while browsing: flush the save and leave.
            await HitAsync(leftCymbalNote, cancellation.Token);
            await WaitForStageAsync(client, "Config", TimeSpan.FromSeconds(45), cancellation.Token);

            var persistedRows = E2EConfigPersistence.LoadRows(fixture);
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                "drum-pads-config-bindings.txt",
                FormatKeyBindings(persistedRows));

            Assert.True(persistedRows.TryGetValue(capturedButtonId, out var capturedLane));
            Assert.Equal(hiHatLane.ToString(invariant), capturedLane);
            // The navigation pads kept their lanes: none was captured as a binding.
            Assert.Equal(0.ToString(invariant), persistedRows[$"MIDI.{leftCymbalNote}"]);
            Assert.Equal(4.ToString(invariant), persistedRows[$"MIDI.{highTomNote}"]);
            Assert.Equal(6.ToString(invariant), persistedRows[$"MIDI.{lowTomNote}"]);
            Assert.Equal(8.ToString(invariant), persistedRows[$"MIDI.{cymbalNote}"]);
        }
        catch (Exception ex)
        {
            await WriteFailureArtifactsAsync(fixture, ex, client, "drum-pads");
            throw;
        }
        finally
        {
            E2EArtifactWriter.CopyFixtureFiles(fixture);
            await WriteProcessLogsAsync(fixture, process, "drum-pads");
        }
    }

    /// <summary>
    /// Black-box smoke for the keyboard-reachable Reset-to-defaults flow on the drum-mapping
    /// stage: bind a non-default key to the default focused lane, advance keyboard focus onto the
    /// Reset action, Activate to open the confirmation, move to RESET and Activate to reset Config
    /// back to defaults (live-applied), then Back (= flush
    /// &amp; exit), and assert the custom binding was NOT persisted (i.e. Reset overwrote it before
    /// the flush). Exercises the live focus + Activate-dispatch + reset + flush round-trip the
    /// headless unit suite cannot reach.
    /// </summary>
    [Fact(Timeout = 360_000)]
    public async Task DrumMapping_ResetViaKeyboard_WipesCustomBindingOnSave()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-reset-" + Guid.NewGuid().ToString("N"));
        var apiPort = E2EGameLaunch.ResolveApiPort();
        // Manual-play fixture: relaunch gameplay publishes lane-hit telemetry
        // only for real input instead of automated hits.
        var fixture = E2EFixtureBuilder.Build(
            runRoot, repoRoot, apiPort, enableAutoPlayLanes: false, drumNoteTailBars: RelaunchTailBars);

        // Seed a custom binding row directly: the fixture's seeded config.db
        // is authoritative from the first launch, so the reset must genuinely
        // remove this row. Asserting the raw row exists pre-launch means the
        // post-reset absence cannot pass vacuously — if reset/flush leaves
        // the seeded row unchanged, this test fails.
        E2EConfigPersistence.SeedRows(fixture, new Dictionary<string, string>
        {
            [ExpectedBindingId] = DefaultFocusedLane.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        var seededRows = E2EConfigPersistence.LoadRows(fixture);
        Assert.True(seededRows.TryGetValue(ExpectedBindingId, out var seededLane));
        Assert.Equal(DefaultFocusedLane.ToString(System.Globalization.CultureInfo.InvariantCulture), seededLane);

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var process = bundle.Process;
        var client = bundle.Client;
        E2EClientBundle? relaunchBundle = null;

        try
        {
            var startOptions = E2EGameLaunch.CreateOptions(fixture);
            process.Start(startOptions);
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);

            await WaitForStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);

            // Jump straight to the drum-mapping stage via the API (menu wiring is unit-tested).
            await client.ChangeStageAsync("DrumConfig", cancellation.Token);
            await WaitForStageAsync(client, "DrumConfig", TimeSpan.FromSeconds(45), cancellation.Token);
            // Settle past the fade + OnActivate (focus init) before sending input.
            await Task.Delay(500, cancellation.Token);

            // Advance focus through all ten lane rows onto the Reset action (index 10).
            // Tab is read via ConsumePressedButtons, which records every injected press event
            // regardless of a same-frame release, and parses server-side via Enum.TryParse<Keys>.
            for (int i = 0; i < 10; i++)
            {
                await client.SendKeyAsync("Tab", TimeSpan.FromMilliseconds(40), cancellation.Token);
                await Task.Delay(60, cancellation.Token);
            }

            // Activate on the focused Reset action asks first (CANCEL has focus). Right moves to
            // RESET and Activate there live-applies the default bindings to Config.
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellation.Token);
            await Task.Delay(200, cancellation.Token);
            await client.SendKeyAsync("Right", TimeSpan.FromMilliseconds(50), cancellation.Token);
            await Task.Delay(200, cancellation.Token);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellation.Token);
            await Task.Delay(500, cancellation.Token);

            // Back = flush & exit: persists the (now reset) Config to disk.
            await client.SendKeyAsync("Escape", TimeSpan.FromMilliseconds(50), cancellation.Token);
            await WaitForStageAsync(client, "Config", TimeSpan.FromSeconds(45), cancellation.Token);

            // Reset overwrote the custom binding in Config before the flush, so the raw
            // row must be gone from the authoritative config database. Reading the rows
            // directly proves an actual persisted row was removed, not merely that the
            // parsed Config lacks the binding (the positive binding smoke covers capture).
            var rowsAfterExit = E2EConfigPersistence.LoadRows(fixture);
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                "drum-reset-config-bindings.txt",
                string.Join('\n', rowsAfterExit
                    .Where(pair => pair.Key.StartsWith("Key.", StringComparison.Ordinal))
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={pair.Value}")));
            Assert.False(rowsAfterExit.ContainsKey(ExpectedBindingId));

            // Section-4 persistence proof: verify the reset binding state after
            // relaunch against the SAME app-data (no fixture rebuild). Probe the
            // wiped custom key first in fresh gameplay, then use the reset default
            // (Key.A on lane 0) as the positive control proving the input pipeline
            // and the loaded default binding.
            await bundle.DisposeAsync();
            relaunchBundle = E2EGameLaunch.CreateClientBundle(fixture);
            await EnterManualGameplayAsync(relaunchBundle, fixture, cancellation.Token);

            var negativeProbe = await ProbeWipedKeyForLaneHitAsync(
                token => relaunchBundle.Client.GetGameStateAsync(token),
                token => relaunchBundle.Client.SendKeyAsync(
                    BindKey, TimeSpan.FromMilliseconds(50), token),
                ExpectedBindingId,
                requiredSongTimeAdvanceMs: 500.0,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                cancellation.Token);
            await E2EArtifactWriter.WriteJsonAsync(
                fixture,
                "drum-reset-relaunch-negative-probe.json",
                negativeProbe);

            await relaunchBundle.Client.SendKeyAsync(
                DefaultLaneKeyAfterReset, TimeSpan.FromMilliseconds(50), cancellation.Token);
            var defaultHit = await Eventually.UntilAsync(
                token => relaunchBundle.Client.GetGameStateAsync(token),
                state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                    && state.LastLaneHitLane == DefaultFocusedLane
                    && string.Equals(state.LastLaneHitButtonId, DefaultLaneButtonIdAfterReset, StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "relaunch lane hit for the reset default binding",
                cancellation.Token);
            await E2EArtifactWriter.WriteJsonAsync(fixture, "drum-reset-relaunch-default-hit.json", defaultHit);
        }
        catch (Exception ex)
        {
            var artifactPrefix = relaunchBundle is null
                ? "drum-reset-first-run"
                : "drum-reset-relaunch";
            await WriteFailureArtifactsAsync(
                fixture,
                ex,
                relaunchBundle?.Client ?? client,
                artifactPrefix);
            throw;
        }
        finally
        {
            if (relaunchBundle is not null)
            {
                try
                {
                    await WriteProcessLogsAsync(fixture, relaunchBundle.Process, "drum-reset-relaunch");
                }
                finally
                {
                    await relaunchBundle.DisposeAsync();
                }
            }

            E2EArtifactWriter.CopyFixtureFiles(fixture);
            await WriteProcessLogsAsync(fixture, process, "drum-reset-first-run");
        }
    }

    private static async Task WriteFailureArtifactsAsync(
        E2EFixture fixture,
        Exception exception,
        JsonRpcGameClient activeClient,
        string artifactPrefix)
    {
        await E2EArtifactWriter.WriteTextAsync(
            fixture,
            $"{artifactPrefix}-failure.txt",
            exception.ToString());
        await TryWriteScreenshotAsync(
            activeClient,
            fixture,
            $"{artifactPrefix}-failure-screenshot.png");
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

    internal static async Task<GameStateSnapshot> ProbeWipedKeyForLaneHitAsync(
        Func<CancellationToken, Task<GameStateSnapshot>> getState,
        Func<CancellationToken, Task> sendWipedKey,
        string wipedButtonId,
        double requiredSongTimeAdvanceMs,
        TimeSpan timeout,
        TimeSpan pollInterval,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getState);
        ArgumentNullException.ThrowIfNull(sendWipedKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(wipedButtonId);
        if (requiredSongTimeAdvanceMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(requiredSongTimeAdvanceMs));

        var before = await getState(cancellationToken);
        if (!IsLiveGameplay(before))
        {
            throw new InvalidOperationException(
                "The wiped-key probe must start in live advancing gameplay, observed "
                + DescribeGameplayState(before));
        }
        if (before.LastLaneHitLane is not null
            || before.LastLaneHitButtonId is not null
            || before.LastLaneHitSongTimeMs is not null)
        {
            throw new InvalidOperationException(
                "The wiped-key probe requires fresh lane-hit telemetry, observed "
                + $"lane={FormatNullable(before.LastLaneHitLane)}, "
                + $"button={before.LastLaneHitButtonId ?? "<null>"}, "
                + $"hitSongTimeMs={FormatNullable(before.LastLaneHitSongTimeMs)}.");
        }

        await sendWipedKey(cancellationToken);

        // Both injected press/release events have been accepted when sendWipedKey
        // returns, but they are drained on a later gameplay update. Measure the
        // probe from the post-send clock: any advancement after this baseline is
        // produced by updates that must already have drained both events. Because
        // last-hit telemetry is persistent and no other gameplay input is sent
        // during the probe, a wiped-key hit cannot be overwritten or missed.
        var afterSend = await getState(cancellationToken);
        if (!IsLiveGameplay(afterSend))
        {
            throw new InvalidOperationException(
                "The wiped-key probe left live advancing gameplay immediately after input, observed "
                + DescribeGameplayState(afterSend));
        }
        if (IsLaneHitForButton(afterSend, wipedButtonId))
        {
            throw CreateWipedKeyHitException(afterSend, wipedButtonId);
        }

        var targetSongTimeMs = afterSend.CurrentSongTimeMs + requiredSongTimeAdvanceMs;
        GameStateSnapshot observed;
        try
        {
            observed = await Eventually.UntilAsync(
                getState,
                state => IsLaneHitForButton(state, wipedButtonId)
                    || !IsLiveGameplay(state)
                    || state.CurrentSongTimeMs >= targetSongTimeMs,
                timeout,
                pollInterval,
                $"{requiredSongTimeAdvanceMs} ms of live advancing gameplay without a {wipedButtonId} hit",
                cancellationToken);
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException(
                $"The wiped-key probe did not observe {requiredSongTimeAdvanceMs} ms of live advancing gameplay "
                + $"within {timeout} (post-input clock={afterSend.CurrentSongTimeMs}, target={targetSongTimeMs}).",
                exception);
        }

        if (IsLaneHitForButton(observed, wipedButtonId))
            throw CreateWipedKeyHitException(observed, wipedButtonId);
        if (!IsLiveGameplay(observed))
        {
            throw new InvalidOperationException(
                "The wiped-key probe left live advancing gameplay before the required song-time advance, observed "
                + DescribeGameplayState(observed)
                + $" (targetSongTimeMs={targetSongTimeMs}).");
        }

        return observed;
    }

    private static bool IsLiveGameplay(GameStateSnapshot state)
    {
        return string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
            && state.PerformanceReady
            && !state.StageCompleted;
    }

    private static bool IsLaneHitForButton(GameStateSnapshot state, string buttonId)
    {
        return string.Equals(state.LastLaneHitButtonId, buttonId, StringComparison.Ordinal);
    }

    private static InvalidOperationException CreateWipedKeyHitException(
        GameStateSnapshot state,
        string wipedButtonId)
    {
        return new InvalidOperationException(
            $"The wiped key {wipedButtonId} generated a lane hit during gameplay "
            + $"(lane={FormatNullable(state.LastLaneHitLane)}, hitSongTimeMs={FormatNullable(state.LastLaneHitSongTimeMs)}); "
            + "reset did not remove the binding.");
    }

    private static string DescribeGameplayState(GameStateSnapshot state)
    {
        return $"stage={state.StageType}, performanceReady={state.PerformanceReady}, "
            + $"stageCompleted={state.StageCompleted}, songTimeMs={state.CurrentSongTimeMs}";
    }

    private static string FormatNullable<T>(T? value) where T : struct
    {
        return value?.ToString() ?? "<null>";
    }

    /// <summary>
    /// Relaunches the game against the fixture's existing app-data (the fixture
    /// is NOT rebuilt, so the database exactly as the previous run left it is
    /// what the new process loads) and drives it into manual gameplay with the
    /// song clock running, ready for lane-hit input probes.
    /// </summary>
    private static async Task EnterManualGameplayAsync(
        E2EClientBundle bundle,
        E2EFixture fixture,
        CancellationToken cancellationToken)
    {
        var process = bundle.Process;
        var client = bundle.Client;
        process.Start(E2EGameLaunch.CreateOptions(fixture));
        await process.WaitForStartupAsync(
            client.GetHealthAsync,
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMilliseconds(500),
            cancellationToken);

        await WaitForStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellationToken);
        await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellationToken);
        await StartSongAsync(client, E2EFixtureBuilder.SongTitle, cancellationToken);

        await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                && state.PerformanceReady,
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMilliseconds(250),
            "Performance ready with prepared audio",
            cancellationToken);
        await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                && state.CurrentSongTimeMs > 100,
            TimeSpan.FromSeconds(15),
            TimeSpan.FromMilliseconds(50),
            "song clock running",
            cancellationToken);
    }

    /// <summary>
    /// Serializes the persisted key bindings ("<buttonId>=<lane>" per line, ordinal order) as
    /// the artifact evidence for the database-backed persistence assertions.
    /// </summary>
    /// <summary>
    /// Serializes the raw binding rows ("<buttonId>=<lane>" per line, ordinal order). Binding
    /// rows are keyed by button id, so the "Key."/"MIDI."/"Pad." prefixes select them.
    /// </summary>
    private static string FormatKeyBindings(IReadOnlyDictionary<string, string> rows)
    {
        return string.Join('\n', rows
            .Where(kvp => kvp.Key.StartsWith("Key.", StringComparison.Ordinal)
                || kvp.Key.StartsWith("MIDI.", StringComparison.Ordinal)
                || kvp.Key.StartsWith("Pad.", StringComparison.Ordinal))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}"));
    }

}

/// <summary>
/// Fast coverage for the wiped-key probe state machine: a retained binding must
/// fail even though injected releases republish lane-hit telemetry, and a probe
/// whose song clock never advances must never pass vacuously.
/// </summary>
[Trait("Category", "E2E-Support")]
public sealed class DrumMappingStageSmokeTestsSupport
{
    [Fact]
    public async Task ProbeWipedKey_WhenGameplayAdvancesWithoutHit_ShouldReturnFinalState()
    {
        var getState = ScriptStates(
            Snapshot(100),
            Snapshot(100),
            Snapshot(300),
            Snapshot(650));
        var sendCalls = 0;

        var result = await DrumMappingStageSmokeTests.ProbeWipedKeyForLaneHitAsync(
            getState,
            token =>
            {
                sendCalls++;
                return Task.CompletedTask;
            },
            "Key.Z",
            requiredSongTimeAdvanceMs: 500,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromMilliseconds(1),
            CancellationToken.None);

        Assert.Equal(650, result.CurrentSongTimeMs);
        Assert.Equal(1, sendCalls);
    }

    [Fact]
    public async Task ProbeWipedKey_WhenForbiddenButtonHitIsPublished_ShouldFail()
    {
        var getState = ScriptStates(
            Snapshot(100),
            Snapshot(100),
            Snapshot(130, lastLaneHitButtonId: "Key.Z"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DrumMappingStageSmokeTests.ProbeWipedKeyForLaneHitAsync(
                getState,
                token => Task.CompletedTask,
                "Key.Z",
                requiredSongTimeAdvanceMs: 500,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(1),
                CancellationToken.None));

        Assert.Contains("Key.Z", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProbeWipedKey_WhenGameplayEndsBeforeRequiredAdvance_ShouldFail()
    {
        var getState = ScriptStates(
            Snapshot(100),
            Snapshot(100),
            Snapshot(300, stageCompleted: true));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DrumMappingStageSmokeTests.ProbeWipedKeyForLaneHitAsync(
                getState,
                token => Task.CompletedTask,
                "Key.Z",
                requiredSongTimeAdvanceMs: 500,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(1),
                CancellationToken.None));

        Assert.Contains("live advancing gameplay", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProbeWipedKey_WhenSongClockStalls_ShouldTimeOut()
    {
        var getState = ScriptStates(Snapshot(100));

        var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
            DrumMappingStageSmokeTests.ProbeWipedKeyForLaneHitAsync(
                getState,
                token => Task.CompletedTask,
                "Key.Z",
                requiredSongTimeAdvanceMs: 500,
                TimeSpan.FromMilliseconds(30),
                TimeSpan.FromMilliseconds(1),
                CancellationToken.None));

        Assert.Contains("500", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProbeWipedKey_WhenClockAdvancePredatesSendCompletion_ShouldNotCountIt()
    {
        var getState = ScriptStates(
            Snapshot(100),
            Snapshot(550),
            Snapshot(600));

        await Assert.ThrowsAsync<TimeoutException>(() =>
            DrumMappingStageSmokeTests.ProbeWipedKeyForLaneHitAsync(
                getState,
                token => Task.CompletedTask,
                "Key.Z",
                requiredSongTimeAdvanceMs: 500,
                TimeSpan.FromMilliseconds(30),
                TimeSpan.FromMilliseconds(1),
                CancellationToken.None));
    }

    [Fact]
    public async Task ProbeWipedKey_WhenGameplayTelemetryIsNotFresh_ShouldFailBeforeSendingInput()
    {
        var getState = ScriptStates(
            Snapshot(100, lastLaneHitButtonId: "Key.A"));
        var sendCalls = 0;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DrumMappingStageSmokeTests.ProbeWipedKeyForLaneHitAsync(
                getState,
                token =>
                {
                    sendCalls++;
                    return Task.CompletedTask;
                },
                "Key.Z",
                requiredSongTimeAdvanceMs: 500,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(1),
                CancellationToken.None));

        Assert.Contains("fresh", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, sendCalls);
    }

    private static Func<CancellationToken, Task<GameStateSnapshot>> ScriptStates(
        params GameStateSnapshot[] snapshots)
    {
        var queue = new Queue<GameStateSnapshot>(snapshots);
        return token => Task.FromResult(
            queue.Count > 1 ? queue.Dequeue() : queue.Peek());
    }

    private static GameStateSnapshot Snapshot(
        double currentSongTimeMs,
        bool stageCompleted = false,
        string? lastLaneHitButtonId = null)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            stageType = "Performance",
            performanceReady = true,
            stageCompleted,
            currentSongTimeMs,
            lastLaneHitLane = lastLaneHitButtonId is null ? (int?)null : 0,
            lastLaneHitButtonId,
            lastLaneHitSongTimeMs = lastLaneHitButtonId is null ? (double?)null : currentSongTimeMs,
        }));
        return new GameStateSnapshot
        {
            CustomData = new Dictionary<string, JsonElement>
            {
                ["telemetry"] = document.RootElement.Clone()
            }
        };
    }
}
