using System.Text.Json;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Song;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// DTXCX-96 black-box smoke for deleting a song from song select, on its own two-song
/// fixture so the CX Neon test's row order and time limit stay as they are. Delete and
/// Escape keep the song's files; Delete, Right and Enter remove its whole folder and the
/// cursor lands on the next row. The confirmed delete lands while the song's prepared
/// preview is playing — the file-in-use case the design calls out, with the game
/// stopping the preview before the first file goes.
///
/// The game runs in real time while the runner only talks HTTP, so an injected press can
/// land in an update that also drains its release (the Delete key is polled on raw state
/// and then shows no edge) or share an update with the next press (the confirmation
/// prompt answers a move and ignores an Activate in the same frame). Every press that
/// decides something is therefore followed by a wait for its observable effect — the
/// list only answers Up/Down, Left/Right step a song's difficulty — and a press that
/// provably did not reach the prompt is sent again, up to a small attempt budget.
/// </summary>
[Trait("Category", "E2E")]
public sealed class SongDeleteSmokeTests
{
    private const string TargetTitle = E2EFixtureBuilder.DeleteTargetSongTitle;
    private const string KeeperTitle = E2EFixtureBuilder.DeleteKeeperSongTitle;

    // Held long enough that only a runner stall of the same length can drain a press
    // and its release into one game update.
    private static readonly TimeSpan KeyHold = TimeSpan.FromMilliseconds(150);

    // A runner processes an injected key within a frame or two; this delay only
    // separates two presses so the second cannot land in the same batch.
    private static readonly TimeSpan PressGap = TimeSpan.FromMilliseconds(400);

    // Two seconds into the looping prepared preview prove playback is under way and
    // leave over ten seconds of margin before any wait could outlast the sound.
    private const double PreviewPlayingFloorMs = 2000.0;

    // A confirmed delete refreshes the list well inside this budget, so a selection
    // that stays on the target song for the whole wait means the Enter never reached
    // the still-open prompt and may be sent again.
    private static readonly TimeSpan ConfirmEffectBudget = TimeSpan.FromSeconds(6);

    private const int MaxAttempts = 3;

    [Fact(Timeout = 360_000)]
    public async Task SongDelete_ShouldKeepFilesOnEscapeAndRemoveFolderOnConfirm()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(300));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-e2e-song-delete-" + Guid.NewGuid().ToString("N"));
        var fixture = E2EFixtureBuilder.BuildSongDeleteFixture(
            runRoot,
            repoRoot,
            E2EGameLaunch.ResolveApiPort());

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var (process, client) = (bundle.Process, bundle.Client);
        // The successful case deletes these inputs. Copy them before the game starts
        // so the artifact keeps what was deleted instead of failing after the fact.
        E2EArtifactWriter.CopyFixtureFiles(fixture);

        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture));
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);
            await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);
            await Task.Delay(500, cancellation.Token);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellation.Token);

            await DeleteAndEscapeShouldKeepFilesAsync(client, fixture, cancellation.Token);
            await DeleteWhilePreviewPlaysShouldRemoveFolderAsync(client, fixture, cancellation.Token);
        }
        catch (Exception exception)
        {
            await E2EArtifactWriter.WriteTextAsync(fixture, "failure.txt", exception.ToString());
            try
            {
                var failureState = await client.GetGameStateAsync(CancellationToken.None);
                await E2EArtifactWriter.WriteJsonAsync(fixture, "failure-state.json", failureState);
            }
            catch
            {
                // Preserve the original failure if the game has already exited.
            }

            throw;
        }
        finally
        {
            // Inputs were copied before the delete. The process logs are independent:
            // one artifact write must not suppress the other.
            try
            {
                await E2EArtifactWriter.WriteTextAsync(fixture, "song-delete-stdout.log", process.StandardOutput);
            }
            catch (Exception cleanup)
            {
                Console.Error.WriteLine($"[song-delete] stdout artifact write failed: {cleanup}");
            }

            try
            {
                await E2EArtifactWriter.WriteTextAsync(fixture, "song-delete-stderr.log", process.StandardError);
            }
            catch (Exception cleanup)
            {
                Console.Error.WriteLine($"[song-delete] stderr artifact write failed: {cleanup}");
            }
        }
    }

    /// <summary>
    /// Delete opens the prompt, Escape closes it without leaving song select, and every
    /// file of the song is still on disk. A Down press afterwards must move the list:
    /// that is the proof the prompt really consumed the input and is gone again.
    /// </summary>
    private static async Task DeleteAndEscapeShouldKeepFilesAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            await EnsureTargetSelectedAsync(client, token);

            await PressAsync(client, "Delete", token);
            await Task.Delay(PressGap, token);
            await PressAsync(client, "Down", token);

            var afterDown = await WaitTargetOrKeeperAsync(client, token);
            if (afterDown.SelectedSongTitle == KeeperTitle)
            {
                // The Down moved the list: the Delete press never opened the prompt.
                // Undo the move and send Delete again.
                if (attempt >= MaxAttempts)
                    throw new TimeoutException(
                        $"The Delete key never opened the prompt in {MaxAttempts} attempts; last state: {afterDown}");
                await PressAsync(client, "Up", token);
                continue;
            }

            // The prompt consumed the Down (it toggles the button focus, which Escape
            // does not care about). Escape is its Back answer — or, had the prompt not
            // opened, the key that leaves song select for the title screen.
            await PressAsync(client, "Escape", token);
            await Task.Delay(PressGap, token);
            var leftForTitle = false;
            try
            {
                await Eventually.UntilAsync(
                    t => client.GetGameStateAsync(t),
                    s => string.Equals(s.StageType, "Title", StringComparison.Ordinal),
                    TimeSpan.FromSeconds(3),
                    TimeSpan.FromMilliseconds(50),
                    "Escape to close the prompt or leave for the title screen",
                    token);
                leftForTitle = true;
            }
            catch (TimeoutException)
            {
                // Still in song select: Escape answered the open prompt.
            }

            if (leftForTitle)
            {
                // The prompt was never open. Return to song select and try again.
                if (attempt >= MaxAttempts)
                    throw new TimeoutException(
                        $"Escape reached the title screen in {MaxAttempts} attempts; the prompt never opened.");
                await PressAsync(client, "Enter", token);
                continue;
            }

            // Back in song select with the prompt closed: the list must be live again,
            // so a Down press now has to move it off the target song.
            await PressAsync(client, "Down", token);
            var live = await WaitTargetOrKeeperAsync(client, token);
            if (live.SelectedSongTitle != KeeperTitle)
            {
                if (attempt >= MaxAttempts)
                    throw new TimeoutException(
                        $"The list never answered a Down press after Escape in {MaxAttempts} attempts; last state: {live}");
                continue;
            }

            await E2EArtifactWriter.WriteJsonAsync(fixture, "escape-state.json", live);
            await PressAsync(client, "Up", token);
            await WaitTargetSelectedAsync(client, TimeSpan.FromSeconds(3), "Up to return to the target song", token);
            break;
        }

        AssertTargetFilesExist(fixture);
        AssertKeeperFilesExist(fixture);
    }

    /// <summary>
    /// Starts the target song's prepared preview, waits until the game reports it playing,
    /// then confirms the delete with the exact destructive sequence — Delete opens the
    /// prompt, Right focuses its DELETE button, Enter confirms (no Down in between: it
    /// would only toggle the focus and mask a missed Right). Whether the Delete press
    /// really opened the prompt is observed independently first: an Escape afterwards
    /// closes an open prompt and leaves for the title screen when none opened. The game
    /// stops the preview before the first file goes, the folder leaves the disk and the
    /// next row (the keeper) is selected.
    /// </summary>
    private static async Task DeleteWhilePreviewPlaysShouldRemoveFolderAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            await PrepareAndStartPreviewAsync(client, fixture, token);

            // The probe: Escape closes an open prompt (song select keeps the target) and
            // leaves for the title screen when the Delete press never opened one.
            await PressAsync(client, "Delete", token);
            await Task.Delay(PressGap, token);
            await PressAsync(client, "Escape", token);
            await Task.Delay(PressGap, token);
            var leftForTitle = await WaitLeftSongSelectAsync(client, token);
            if (leftForTitle)
            {
                if (attempt >= MaxAttempts)
                    throw new TimeoutException(
                        $"The Delete key never opened the prompt in {MaxAttempts} attempts.");
                await PressAsync(client, "Enter", token);
                await WaitSongSelectAsync(
                    client,
                    _ => true,
                    TimeSpan.FromSeconds(10),
                    "the return to song select from the title screen",
                    token);
                continue;
            }

            // The prompt opened and the probe closed it. Re-arm the preview (the exact
            // file-in-use case the design calls out) and run the real sequence.
            await PrepareAndStartPreviewAsync(client, fixture, token);
            await PressAsync(client, "Delete", token);
            await Task.Delay(PressGap, token);
            await PressAsync(client, "Right", token);
            await Task.Delay(PressGap, token);
            var confirmed = await ConfirmDeleteAsync(client, token);
            if (confirmed == null)
            {
                // The Enter started a song: the second Delete never opened the prompt.
                if (attempt >= MaxAttempts)
                    throw new TimeoutException(
                        $"The confirm sequence never confirmed the prompt in {MaxAttempts} attempts.");
                continue;
            }

            await E2EArtifactWriter.WriteJsonAsync(fixture, "deleted-state.json", confirmed);

            // The delete stopped the prepared preview with itself.
            Assert.Equal("None", confirmed.PreparedPreviewState);
            Assert.False(
                Directory.Exists(TargetDirectory(fixture)),
                $"The deleted song's folder is still on disk: {TargetDirectory(fixture)}");
            AssertKeeperFilesExist(fixture);
            return;
        }
    }

    /// <summary>
    /// Confirms the open prompt and waits for the refresh to select the keeper. An Enter
    /// that shares an update with the earlier Right is ignored by the prompt by design; a
    /// selection that stays on the target song for the whole effect budget means the
    /// prompt is still open with DELETE in focus, and the Enter is sent again. Null says
    /// the Enter started a song instead — the prompt was not open; the performance is
    /// backed out and the caller retries the whole sequence.
    /// </summary>
    private static async Task<GameStateSnapshot?> ConfirmDeleteAsync(
        JsonRpcGameClient client,
        CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            await PressAsync(client, "Enter", token);

            GameStateSnapshot state;
            try
            {
                state = await Eventually.UntilAsync(
                    t => client.GetGameStateAsync(t),
                    s => !string.Equals(s.StageType, "SongSelect", StringComparison.Ordinal)
                        || (s.SelectedSongTitle == KeeperTitle && !s.IsTransitioning),
                    ConfirmEffectBudget,
                    TimeSpan.FromMilliseconds(50),
                    "the delete to refresh the list onto the keeper song",
                    token);
            }
            catch (TimeoutException)
            {
                // The selection stayed on the target song for the whole budget: the
                // prompt is still open with DELETE in focus and the Enter missed it —
                // send the Enter again.
                if (attempt >= MaxAttempts)
                    throw new TimeoutException(
                        $"The Enter key never confirmed the prompt in {MaxAttempts} attempts.");
                continue;
            }

            if (state.SelectedSongTitle == KeeperTitle
                && string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal))
            {
                return state;
            }

            // UntilAsync only returns on a predicate match, so reaching this point
            // means the stage left song select: the prompt was not open and the Enter
            // started the target song. Back out of the performance; the caller retries.
            await BackOutStartedSongAsync(client, token);
            return null;
        }
    }

    /// <summary>
    /// Backs out a song that an unconfirmed Enter started. The first observable
    /// non-song-select state can still be the song transition, where Escape is inside
    /// the 0.5 s stage-transition debounce and disappears. Wait for Performance to be
    /// live and past that debounce, then retry only while no Escape visibly starts the
    /// exit transition; once one does, wait for song select without sending another
    /// Escape that could carry on to the title screen.
    /// </summary>
    private static async Task BackOutStartedSongAsync(
        JsonRpcGameClient client,
        CancellationToken token)
    {
        await Eventually.UntilAsync(
            t => client.GetGameStateAsync(t),
            s => s.StageType == "Performance" && !s.IsTransitioning,
            TimeSpan.FromSeconds(15),
            TimeSpan.FromMilliseconds(50),
            "the mistaken song start to reach live Performance",
            token);
        await Task.Delay(600, token);

        for (var attempt = 1; ; attempt++)
        {
            await PressAsync(client, "Escape", token);
            bool exitStarted;
            try
            {
                await Eventually.UntilAsync(
                    t => client.GetGameStateAsync(t),
                    s => s.StageType != "Performance" || s.IsTransitioning,
                    TimeSpan.FromSeconds(2),
                    TimeSpan.FromMilliseconds(50),
                    "Escape to start the performance exit",
                    token);
                exitStarted = true;
            }
            catch (TimeoutException)
            {
                exitStarted = false;
            }

            if (!exitStarted)
            {
                if (attempt >= MaxAttempts)
                    throw new TimeoutException(
                        $"Escape never started the performance exit in {MaxAttempts} attempts.");
                continue;
            }

            await WaitSongSelectAsync(
                client,
                _ => true,
                TimeSpan.FromSeconds(15),
                "the backed-out song to return to song select",
                token);
            return;
        }
    }

    /// <summary>
    /// Set only by the hosted Windows gameplay job, whose runner is known not to have
    /// an audio endpoint. Local Windows runs and every other platform keep playback
    /// failures fatal.
    /// </summary>
    internal const string WindowsSilentAudioHostEnvironmentVariable = "DTXMANIA_E2E_WINDOWS_SILENT_AUDIO_HOST";

    /// <summary>
    /// Prepares the target chart through the prepared-chart command, starts its preview
    /// and waits until the game reports it playing, with the target song selected. On a
    /// Windows host explicitly marked as having no audio endpoint (hosted runners) the
    /// preview fails at once with nothing played — see <see cref="IsSilentAudioHostFailure"/> —
    /// and the scenario continues with the still-prepared chart instead of waiting forever.
    /// </summary>
    private static async Task PrepareAndStartPreviewAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        CancellationToken token)
    {
        await client.PrepareVideoChartAsync(fixture.ChartPath, token);
        await Eventually.UntilAsync(
            t => client.GetGameStateAsync(t),
            s => s.StageType == "SongSelect"
                && string.Equals(s.PreparedPreviewState, "Prepared", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(250),
            "the prepared preview to be armed",
            token);

        await client.StartPreparedPreviewAsync(token);
        var playing = await Eventually.UntilAsync(
            t => client.GetGameStateAsync(t),
            s => s.StageType == "SongSelect"
                && (IsPreviewPlayingForTwoSeconds(s) || IsSilentAudioHostFailure(s)),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMilliseconds(250),
            "the prepared preview to be playing for two seconds",
            token);

        if (IsSilentAudioHostFailure(playing))
        {
            // WindowsDX drives playback through XAudio2 (SharpDX). The hosted Windows
            // runner has no audio endpoint: SoundEffect.MasterVoice is null, Play() is
            // a no-op and the instance's State stays Stopped, so the game marks the
            // prepared preview Failed with 0 ms elapsed right after the start command
            // succeeded (ALSOFT_DRIVERS=null only silences OpenAL/DesktopGL, not
            // XAudio2). Nothing will ever report Playing on that host, and the
            // still-prepared chart already proves the preview sound loaded, so the
            // explicitly opted-in workflow continues without the playback assertion.
            // Every runner without the opt-in keeps the strict assertion below.
            await E2EArtifactWriter.WriteJsonAsync(fixture, "silent-audio-host-state.json", playing);
            Assert.Equal(TargetTitle, playing.SelectedSongTitle);
            return;
        }

        await E2EArtifactWriter.WriteJsonAsync(fixture, "playing-state.json", playing);
        Assert.Equal(TargetTitle, playing.SelectedSongTitle);
    }

    private static bool IsPreviewPlayingForTwoSeconds(GameStateSnapshot state) =>
        string.Equals(state.PreparedPreviewState, "Playing", StringComparison.Ordinal)
        && state.PreparedPreviewElapsedMs >= PreviewPlayingFloorMs;

    /// <summary>
    /// True when a start that just succeeded reports Failed with nothing played on a
    /// Windows runner explicitly marked as having no audio endpoint. The signature is
    /// not enough by itself: the same zero-elapsed failure can be a real playback
    /// regression, so runners without the opt-in keep it fatal.
    /// </summary>
    private static bool IsSilentAudioHostFailure(GameStateSnapshot state) =>
        IsSilentAudioHostFailure(
            state,
            OperatingSystem.IsWindows(),
            Environment.GetEnvironmentVariable(WindowsSilentAudioHostEnvironmentVariable));

    internal static bool IsSilentAudioHostFailure(
        GameStateSnapshot state,
        bool isWindows,
        string? silentAudioHostOptIn) =>
        isWindows
        && IsTruthyOptIn(silentAudioHostOptIn)
        && string.Equals(state.PreparedPreviewState, "Failed", StringComparison.Ordinal)
        && state.PreparedPreviewElapsedMs == 0.0;

    internal static bool IsTruthyOptIn(string? value) =>
        string.Equals(value, "1", StringComparison.Ordinal)
        || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Waits briefly and reports whether the game left song select — the probe's answer:
    /// Escape without an open prompt leaves for the title screen.
    /// </summary>
    private static async Task<bool> WaitLeftSongSelectAsync(
        JsonRpcGameClient client,
        CancellationToken token)
    {
        try
        {
            await Eventually.UntilAsync(
                t => client.GetGameStateAsync(t),
                s => !string.Equals(s.StageType, "SongSelect", StringComparison.Ordinal),
                TimeSpan.FromSeconds(3),
                TimeSpan.FromMilliseconds(50),
                "Escape to close the prompt or leave for the title screen",
                token);
            return true;
        }
        catch (TimeoutException)
        {
            // Still in song select: Escape answered the open prompt.
            return false;
        }
    }

    /// <summary>
    /// Waits until song select is settled with the target or the keeper selected — the
    /// two outcomes a Down press can produce, with or without an open prompt.
    /// </summary>
    private static Task<GameStateSnapshot> WaitTargetOrKeeperAsync(
        JsonRpcGameClient client,
        CancellationToken token) =>
        WaitSongSelectAsync(
            client,
            s => s.SelectedSongTitle is TargetTitle or KeeperTitle,
            TimeSpan.FromSeconds(3),
            "the Down press to be consumed by the prompt or move the list",
            token);

    /// <summary>
    /// Waits until song select is settled on the All Songs tab with the target song
    /// selected — the state every retry starts from.
    /// </summary>
    private static async Task EnsureTargetSelectedAsync(
        JsonRpcGameClient client,
        CancellationToken token)
    {
        await WaitSongSelectAsync(
            client,
            s => s.SongSelectTab == nameof(SongSelectionTab.AllSongs)
                && s.SelectedSongTitle == TargetTitle,
            TimeSpan.FromSeconds(45),
            $"'{TargetTitle}' selected in All Songs",
            token);
        // Covers stage debounces before the next press.
        await Task.Delay(500, token);
    }

    private static Task<GameStateSnapshot> WaitTargetSelectedAsync(
        JsonRpcGameClient client,
        TimeSpan timeout,
        string description,
        CancellationToken token) =>
        WaitSongSelectAsync(
            client,
            s => s.SelectedSongTitle == TargetTitle,
            timeout,
            description,
            token);

    private static Task PressAsync(JsonRpcGameClient client, string key, CancellationToken token) =>
        client.SendKeyAsync(key, KeyHold, token);

    private static string TargetDirectory(E2EFixture fixture) => Path.Combine(
        fixture.DtxRoot,
        E2EFixtureBuilder.DeleteTargetDirectoryName);

    private static void AssertTargetFilesExist(E2EFixture fixture)
    {
        var directory = TargetDirectory(fixture);
        Assert.True(Directory.Exists(directory), $"The song's folder is missing: {directory}");
        Assert.True(File.Exists(fixture.ChartPath), $"The chart is missing: {fixture.ChartPath}");
        Assert.True(
            File.Exists(Path.Combine(directory, E2EFixtureBuilder.AudioFileName)),
            $"The chart audio is missing in {directory}");
        Assert.True(
            File.Exists(Path.Combine(directory, E2EFixtureBuilder.DeletePreviewFileName)),
            $"The preview sound is missing in {directory}");
    }

    private static void AssertKeeperFilesExist(E2EFixture fixture)
    {
        var chart = Path.Combine(
            fixture.DtxRoot,
            E2EFixtureBuilder.DeleteKeeperDirectoryName,
            E2EFixtureBuilder.DeleteKeeperChartFileName);
        Assert.True(File.Exists(chart), $"The keeper song's chart is missing: {chart}");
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
}

/// <summary>Fast coverage for the silent-audio opt-in predicate.</summary>
[Trait("Category", "E2E-Support")]
public sealed class SongDeleteSmokeSupportTests
{
    [Theory]
    [InlineData(true, "1", true)]
    [InlineData(true, "true", true)]
    [InlineData(true, "TRUE", true)]
    [InlineData(true, null, false)]
    [InlineData(true, "", false)]
    [InlineData(true, "0", false)]
    [InlineData(false, "1", false)]
    public void SilentAudioHostFailure_RequiresWindowsAndTheExplicitOptIn(
        bool isWindows,
        string? optIn,
        bool expected)
    {
        var state = PreviewState("Failed", elapsedMs: 0.0);

        Assert.Equal(
            expected,
            SongDeleteSmokeTests.IsSilentAudioHostFailure(state, isWindows, optIn));
    }

    [Theory]
    [InlineData("Failed", 1.0)]
    [InlineData("Playing", 0.0)]
    [InlineData("Stopped", 0.0)]
    public void SilentAudioHostFailure_DoesNotMatchOtherPlaybackOutcomes(string state, double elapsedMs)
    {
        Assert.False(SongDeleteSmokeTests.IsSilentAudioHostFailure(
            PreviewState(state, elapsedMs),
            isWindows: true,
            silentAudioHostOptIn: "1"));
    }

    private static GameStateSnapshot PreviewState(string preparedPreviewState, double elapsedMs)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            preparedPreviewState,
            preparedPreviewElapsedMs = elapsedMs,
        }));
        return new GameStateSnapshot
        {
            CustomData = new Dictionary<string, JsonElement>
            {
                ["telemetry"] = document.RootElement.Clone(),
            },
        };
    }
}
