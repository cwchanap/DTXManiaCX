using System.Buffers.Binary;
using System.Text.Json;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.E2E.Support;

/// <summary>
/// Shared stage polling and screenshot helpers for the out-of-process E2E
/// smoke tests.
/// </summary>
internal static class E2EStageHelpers
{
    /// <summary>Waits until song select rests in a state that matches.</summary>
    internal static Task<GameStateSnapshot> WaitSongSelectAsync(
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

    internal static Task<GameStateSnapshot> WaitTabAsync(
        JsonRpcGameClient client, SongSelectionTab tab, CancellationToken cancellationToken) =>
        WaitSongSelectAsync(
            client,
            s => s.SongSelectTab == tab.ToString(),
            TimeSpan.FromSeconds(20),
            $"the {tab} tab",
            cancellationToken);

    /// <summary>Clicks the middle of a tab's CX Neon icon, with the tab count on screen.</summary>
    internal static Task ClickNeonTabAsync(
        JsonRpcGameClient client, SongSelectionTab tab, int tabCount, CancellationToken cancellationToken)
    {
        var index = SongSelectionNeonLayout.Tabs.Cells.Select(cell => cell.Tab).ToList().IndexOf(tab);
        var centre = SongSelectionNeonLayout.Tabs.Slot(index, tabCount).Center;
        return client.ClickAsync(centre.X, centre.Y, cancellationToken);
    }

    /// <summary>
    /// Two completed screenshots, so that every input sent before has been processed. Returns
    /// the state after them.
    /// </summary>
    internal static async Task<GameStateSnapshot> DrawTwiceAsync(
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
    internal static async Task LeaveResultAsync(JsonRpcGameClient client, CancellationToken token)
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

    private const string TourArtifactFolderName = "hpa-797-tour";

    private const int VirtualWidth = 1280;
    private const int VirtualHeight = 720;

    private static readonly byte[] PngSignature =
        { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };

    private static readonly byte[] PngIEndChunk =
        { 0x00, 0x00, 0x00, 0x00, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0xAE, 0x42, 0x60, 0x82 };

    internal static async Task<GameStateSnapshot> WaitForStageAsync(
        JsonRpcGameClient client,
        string expectedStageType,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        int pollIntervalMilliseconds = 500)
    {
        return await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state => string.Equals(state.StageType, expectedStageType, StringComparison.Ordinal),
            timeout,
            TimeSpan.FromMilliseconds(pollIntervalMilliseconds),
            expectedStageType,
            cancellationToken);
    }

    /// <summary>
    /// Waits until the stage is current, its transition has finished and it is
    /// in its normal phase. Stage type alone can be reported while a fade is
    /// still running, which would capture a half-faded frame.
    /// </summary>
    internal static async Task<GameStateSnapshot> WaitForSettledStageAsync(
        JsonRpcGameClient client,
        string expectedStageType,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        return await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state =>
                string.Equals(state.StageType, expectedStageType, StringComparison.Ordinal)
                && !state.IsTransitioning
                && string.Equals(state.StagePhase, "Normal", StringComparison.Ordinal),
            timeout,
            TimeSpan.FromMilliseconds(250),
            $"{expectedStageType} active with its transition finished",
            cancellationToken);
    }

    /// <summary>
    /// Starts the highlighted song with one Enter, like NX. The press is gated
    /// on telemetry instead of a fixed delay: SongSelect reports its stage
    /// type as soon as the transition completes, but the selected node can
    /// still be unset while the async song-list publication is applied on the
    /// update thread, and HandleActivateInput silently swallows Activate in
    /// that window. <paramref name="activate"/> replaces the Enter press (the
    /// MIDI smoke starts the song with one cymbal pad hit).
    /// </summary>
    internal static async Task StartSongAsync(
        JsonRpcGameClient client,
        string expectedSongTitle,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task>? activate = null)
    {
        await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state => string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal)
                && string.Equals(state.SelectedSongTitle, expectedSongTitle, StringComparison.Ordinal)
                && !state.IsTransitioning,
            TimeSpan.FromSeconds(45),
            TimeSpan.FromMilliseconds(250),
            $"SongSelect with '{expectedSongTitle}' selected",
            cancellationToken);

        // Covers the 0.5s stage-transition debounce counted from the Title ->
        // SongSelect mark, so SelectSong cannot reject the Enter.
        await Task.Delay(500, cancellationToken);
        if (activate is not null)
            await activate(cancellationToken);
        else
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellationToken);
    }

    /// <summary>
    /// Waits for the completed Result stage. StageCompleted is NOT screenshot
    /// readiness: it is published as soon as Result has a PerformanceSummary,
    /// roughly 1.15 seconds before the reveal completes on an un-fast-forwarded
    /// result. Callers awaiting a game-owned screenshot file poll for it with
    /// <see cref="WaitForResultScreenshotAsync"/>; this wait exists for journey
    /// completion only.
    /// </summary>
    internal static async Task<GameStateSnapshot> WaitForCompletedResultAsync(
        JsonRpcGameClient client,
        CancellationToken cancellationToken)
    {
        await WaitForStageAsync(client, "Result", TimeSpan.FromSeconds(120), cancellationToken);
        return await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state =>
                string.Equals(state.StageType, "Result", StringComparison.Ordinal) &&
                state.StageCompleted,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMilliseconds(250),
            "Result stage completion",
            cancellationToken);
    }

    /// <summary>
    /// Waits for the game-written automatic Result screenshot under the
    /// fixture's temp appdata Screenshots root. The production path writes the
    /// PNG with <c>File.WriteAllBytesAsync</c>, which opens with
    /// <c>FileShare.Read</c>, so a concurrent reader can observe an empty or
    /// partial file without throwing. The signature only proves it is a PNG;
    /// the trailing IEND chunk (length 0 + type "IEND" + its constant CRC)
    /// proves the write reached the end of the encoded image. Requiring exactly
    /// one file keeps a stale earlier result from passing.
    /// </summary>
    internal static async Task<string> WaitForResultScreenshotAsync(
        E2EFixture fixture,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var screenshotsRoot = Path.Combine(fixture.AppDataRoot, "Screenshots");
        var screenshotPath = await Eventually.UntilAsync(
            async token =>
            {
                if (!Directory.Exists(screenshotsRoot))
                    return (string?)null;

                var paths = Directory.EnumerateFiles(screenshotsRoot, "result-*.png").ToList();
                if (paths.Count != 1)
                    return (string?)null;

                var path = paths[0];
                try
                {
                    var bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
                    if (bytes.Length < PngSignature.Length + PngIEndChunk.Length)
                        return (string?)null;
                    if (!bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
                        return (string?)null;
                    if (!bytes.AsSpan(bytes.Length - PngIEndChunk.Length).SequenceEqual(PngIEndChunk))
                        return (string?)null;
                    return path;
                }
                catch (IOException)
                {
                    // Write still in progress / file locked: treat as
                    // not-yet-ready and let Eventually retry.
                    return (string?)null;
                }
            },
            path => path is not null,
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(250),
            "exactly one readable automatic result screenshot that is a complete PNG (signature + trailing IEND chunk) under the game-owned Screenshots root",
            cancellationToken);

        Assert.NotNull(screenshotPath);
        return screenshotPath!;
    }

    /// <summary>
    /// Shared HPA-797 screenshot-tour folder: a sibling of each test's fixture
    /// artifact root. Per-test roots stay isolated for logs and fixture
    /// evidence; only the seven required tour PNGs are written here.
    /// </summary>
    internal static string ResolveTourArtifactRoot(E2EFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(fixture.ArtifactRoot));
        if (string.IsNullOrEmpty(parent))
        {
            throw new InvalidOperationException(
                $"Fixture artifact root has no parent directory: {fixture.ArtifactRoot}");
        }

        return Path.Combine(parent, TourArtifactFolderName);
    }

    /// <summary>
    /// Captures a stage screenshot that is required evidence: a skipped capture,
    /// an empty frame or a truncated image fails the run. An explicit
    /// destination directory routes the file outside the fixture's own root.
    /// </summary>
    internal static async Task CaptureRequiredScreenshotAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        string fileName,
        CancellationToken cancellationToken,
        string? destinationDirectory = null)
    {
        var path = await SaveScreenshotAsync(
            client, fixture, fileName, cancellationToken, destinationDirectory);
        Assert.True(path is not null, $"takeScreenshot returned no image data for {fileName}.");
        await AssertCompletePngAsync(path!, fileName, cancellationToken);
    }

    /// <summary>
    /// A solid-colour 1280x720 frame compresses to a couple of KB; rendered
    /// stage art is far larger, so the size floor stays deliberately loose.
    /// The dimension read assumes an IHDR at the canonical PNG offset.
    /// </summary>
    internal static async Task AssertCompletePngAsync(
        string path,
        string fileName,
        CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        Assert.True(
            bytes.Length > 8 * 1024,
            $"{fileName} should contain rendered stage content ({bytes.Length} bytes).");
        AssertPngFrame(bytes, fileName);
    }

    /// <summary>A whole PNG of the 1280x720 game screen.</summary>
    private static void AssertPngFrame(byte[] bytes, string fileName)
    {
        Assert.True(
            bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature),
            $"{fileName} must be a PNG.");
        Assert.Equal(VirtualWidth, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)));
        Assert.Equal(VirtualHeight, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
        Assert.True(
            bytes.AsSpan(bytes.Length - PngIEndChunk.Length).SequenceEqual(PngIEndChunk),
            $"{fileName} must be a complete PNG (trailing IEND chunk).");
    }

    /// <summary>
    /// Copies a locally validated PNG to the shared tour folder and revalidates
    /// the copy, so a partial read of a game-written file cannot be published.
    /// </summary>
    internal static async Task CopyValidatedPngAsync(
        string sourcePath,
        string fileName,
        string destinationDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        Directory.CreateDirectory(destinationDirectory);
        var destinationPath = Path.Combine(destinationDirectory, fileName);
        File.Copy(sourcePath, destinationPath, overwrite: true);
        await AssertCompletePngAsync(destinationPath, fileName, cancellationToken);
    }

    /// <summary>
    /// Captures a screenshot and returns its artifact path, or null when the
    /// game returned no image. Transport/RPC failures propagate so a missing
    /// required artifact keeps its real cause.
    /// </summary>
    internal static async Task<string?> SaveScreenshotAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        string fileName,
        CancellationToken cancellationToken,
        string? destinationDirectory = null)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, timeoutCts.Token);
        var imageData = await client.TakeScreenshotBase64Async(cancellation.Token);
        if (string.IsNullOrWhiteSpace(imageData))
            return null;

        var imageBytes = Convert.FromBase64String(imageData);
        var directory = destinationDirectory ?? fixture.ArtifactRoot;
        Directory.CreateDirectory(directory);
        var screenshotPath = Path.Combine(directory, fileName);
        await File.WriteAllBytesAsync(screenshotPath, imageBytes, cancellation.Token);
        return screenshotPath;
    }

    /// <summary>
    /// Best-effort failure artifact: never hides the original assertion or
    /// launch error.
    /// </summary>
    internal static async Task TryWriteScreenshotAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await SaveScreenshotAsync(client, fixture, fileName, cancellationToken);
        }
        catch
        {
            // Failure artifacts must never hide the original E2E assertion.
        }
    }

    /// <summary>
    /// Holds a key down until <paramref name="observedAsync"/> returns, then releases it. A
    /// press and release of one short tap drained in the same update would lose the rising
    /// edge. The release runs even when the wait throws, on its own five-second token.
    /// </summary>
    internal static async Task PressKeyUntilAsync(
        JsonRpcGameClient client,
        string key,
        Func<CancellationToken, Task> observedAsync,
        CancellationToken cancellationToken)
    {
        await client.SendKeyDownAsync(key, cancellationToken);
        var waitFailed = true;
        try
        {
            await observedAsync(cancellationToken);
            waitFailed = false;
        }
        finally
        {
            try
            {
                using var releaseTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await client.SendKeyUpAsync(key, releaseTimeout.Token);
            }
            catch (Exception releaseFailure) when (waitFailed)
            {
                Console.Error.WriteLine($"{key} release failed after its wait failed: {releaseFailure}");
            }
        }
    }

    /// <summary>
    /// Takes a screenshot as a draw barrier and keeps it as an artifact. Two in a row prove
    /// that an earlier input was processed: the first can catch a draw already under way, the
    /// second follows another update. No size floor: a generated solid-colour skin
    /// legitimately compresses far below a themed frame.
    /// </summary>
    internal static async Task CaptureCompletedFrameAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        string fileName,
        CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var base64 = await client.TakeScreenshotBase64Async(linked.Token);
        Assert.False(
            string.IsNullOrWhiteSpace(base64),
            $"takeScreenshot returned no image data for {fileName}.");
        var bytes = Convert.FromBase64String(base64);
        Assert.True(
            bytes.Length >= PngSignature.Length + 25 + PngIEndChunk.Length,
            $"{fileName} is truncated ({bytes.Length} bytes).");
        AssertPngFrame(bytes, fileName);
        Directory.CreateDirectory(fixture.ArtifactRoot);
        await File.WriteAllBytesAsync(Path.Combine(fixture.ArtifactRoot, fileName), bytes, cancellationToken);
    }

    /// <summary>
    /// Best-effort failure evidence from a still-running game: telemetry (or
    /// <paramref name="lastState"/> when the game no longer answers), a screenshot and the
    /// exception. Never hides the original failure.
    /// </summary>
    internal static async Task WriteFailureArtifactsAsync(
        JsonRpcGameClient? client,
        E2EFixture fixture,
        string prefix,
        GameStateSnapshot? lastState,
        Exception exception)
    {
        var notes = new List<string>();

        GameStateSnapshot? failureState = null;
        if (client is not null)
        {
            try
            {
                using var stateTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                failureState = await client.GetGameStateAsync(stateTimeout.Token);
            }
            catch
            {
                // The game is gone or already disposed; fall back below.
            }
        }

        failureState ??= lastState;
        if (failureState is not null)
        {
            try
            {
                await E2EArtifactWriter.WriteJsonAsync(fixture, $"{prefix}-failure-state.json", failureState);
            }
            catch (Exception write)
            {
                notes.Add($"Game-state JSON write failed: {write.Message}");
            }
        }
        else
        {
            notes.Add("No game-state JSON available.");
        }

        try
        {
            if (client is not null
                && await SaveScreenshotAsync(client, fixture, $"{prefix}-failure-screenshot.png", default) is null)
            {
                notes.Add("takeScreenshot returned no image data.");
            }
        }
        catch (Exception capture)
        {
            notes.Add($"Live failure screenshot capture failed (the game may be gone): {capture.Message}");
        }

        try
        {
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                $"{prefix}-failure.txt",
                notes.Count == 0
                    ? exception.ToString()
                    : exception.ToString() + "\n\n" + string.Join('\n', notes));
        }
        catch
        {
            // Failure artifacts must never hide the original failure.
        }
    }

    /// <summary>Verifies that telemetry reports the fixture's own skin root.</summary>
    internal static void AssertFixtureSkin(E2EFixture fixture, string? activeSkinPath)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.False(
            string.IsNullOrWhiteSpace(activeSkinPath),
            "Telemetry did not report the active skin path.");
        // The game normalizes the skin path with a trailing directory separator.
        Assert.Equal(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(fixture.SkinRoot)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(activeSkinPath!)));
    }

    /// <summary>
    /// Verifies that the active skin path reported by telemetry points to the
    /// validating bundled <c>System</c> root next to the executable, rather than
    /// the sandbox's <c>&lt;runRoot&gt;/System</c> or <c>&lt;appdata&gt;/System</c>.
    /// </summary>
    internal static void AssertBundledSystemSkin(E2EFixture fixture, string? activeSkinPath)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.False(
            string.IsNullOrWhiteSpace(activeSkinPath),
            "Telemetry did not report the active skin path.");
        Assert.True(
            SkinManager.ValidateSkinPath(activeSkinPath!),
            $"The active skin root has no valid skin assets: {activeSkinPath}");
        Assert.Equal(
            "System",
            Path.GetFileName(Path.TrimEndingDirectorySeparator(activeSkinPath!)));

        var normalizedSkinPath = Path.GetFullPath(activeSkinPath!);
        var appDataPrefix = Path.GetFullPath(fixture.AppDataRoot) + Path.DirectorySeparatorChar;
        Assert.False(
            normalizedSkinPath.StartsWith(appDataPrefix, StringComparison.OrdinalIgnoreCase),
            $"The game fell back to the app-data skin root: {activeSkinPath}");

        var runRootPrefix = Path.GetFullPath(fixture.RunRoot) + Path.DirectorySeparatorChar;
        Assert.False(
            normalizedSkinPath.StartsWith(runRootPrefix, StringComparison.OrdinalIgnoreCase),
            $"The game used a sandbox skin root instead of the bundled System root: {activeSkinPath}");
    }

    /// <summary>
    /// Shared mid-song capture helper for Lanes and Tab tour frames: polls until
    /// <see cref="IsMidSongCaptureState"/> matches, asserts the predicate and
    /// optionally the bundled skin before capturing, captures a complete PNG,
    /// then re-asserts the predicate so a finished staff or stage change fails.
    /// Returns the bracketing telemetry states read immediately before and
    /// after the capture so callers can pin what the frame may show.
    /// </summary>
    internal static async Task<(GameStateSnapshot Before, GameStateSnapshot After)> CaptureMidSongScreenshotAsync(
        JsonRpcGameClient client,
        E2EFixture fixture,
        string fileName,
        string destinationDirectory,
        string expectedNoteDisplayStyle,
        double minSongTimeMs,
        TimeSpan timeout,
        TimeSpan pollInterval,
        string waitDescription,
        CancellationToken cancellationToken,
        bool requireAutoPlay = true,
        bool requireBundledSkin = false)
    {
        await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state => IsMidSongCaptureState(
                state,
                expectedNoteDisplayStyle,
                minSongTimeMs,
                requireAutoPlay),
            timeout,
            pollInterval,
            waitDescription,
            cancellationToken);

        var acceptedState = await client.GetGameStateAsync(cancellationToken);
        AssertMidSongCaptureState(
            acceptedState,
            "before capture",
            expectedNoteDisplayStyle,
            minSongTimeMs,
            requireAutoPlay);

        if (requireBundledSkin)
        {
            AssertBundledSystemSkin(fixture, acceptedState.SkinPath);
        }

        await CaptureRequiredScreenshotAsync(
            client, fixture, fileName, cancellationToken, destinationDirectory);

        var afterState = await client.GetGameStateAsync(cancellationToken);
        AssertMidSongCaptureState(
            afterState,
            "after capture",
            expectedNoteDisplayStyle,
            minSongTimeMs,
            requireAutoPlay);
        return (acceptedState, afterState);
    }

    internal static bool IsMidSongCaptureState(
        GameStateSnapshot state,
        string expectedNoteDisplayStyle,
        double minSongTimeMs,
        bool requireAutoPlay = true)
    {
        ArgumentNullException.ThrowIfNull(state);
        return string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
            && state.PerformanceReady
            && (!requireAutoPlay || state.AutoPlayEnabled)
            && !state.IsTransitioning
            && string.Equals(
                state.NoteDisplayStyle,
                expectedNoteDisplayStyle,
                StringComparison.Ordinal)
            && state.CurrentSongTimeMs >= minSongTimeMs
            && state.TotalNotes > 0
            && state.TotalJudgements < state.TotalNotes;
    }

    internal static void AssertMidSongCaptureState(
        GameStateSnapshot state,
        string phase,
        string expectedNoteDisplayStyle,
        double minSongTimeMs,
        bool requireAutoPlay = true)
    {
        Assert.True(
            IsMidSongCaptureState(state, expectedNoteDisplayStyle, minSongTimeMs, requireAutoPlay),
            $"Refusing {phase} {expectedNoteDisplayStyle} evidence: expected mid-song {expectedNoteDisplayStyle} Performance " +
            $"(ready, unjudged notes, songTimeMs >= {minSongTimeMs}, not transitioning" +
            (requireAutoPlay ? ", AutoPlay" : string.Empty) +
            $"), observed {state}.");
    }

    internal static GameStateSnapshot CreateTelemetrySnapshot(
        string stageType,
        bool performanceReady,
        bool isTransitioning,
        string noteDisplayStyle,
        int totalNotes,
        int totalJudgements,
        double currentSongTimeMs,
        bool autoPlayEnabled = true)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            stageType,
            performanceReady,
            autoPlayEnabled,
            isTransitioning,
            noteDisplayStyle,
            totalNotes,
            totalJudgements,
            currentSongTimeMs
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
