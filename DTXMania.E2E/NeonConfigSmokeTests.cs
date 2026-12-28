using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// DTXCX-91 black-box smoke for the CX Neon config screen, with keys only: edits a System
/// setting, switches to Drums with Tab, visits Drum Key Mapping from the first row, changes a
/// Drums setting and finds both in config.db after leaving. A second visit restores them.
/// </summary>
[Trait("Category", "E2E")]
public sealed class NeonConfigSmokeTests
{
    private const string InputAdjust = "Input Adjust";
    private const string DrumKeyMapping = "Drum Key Mapping";
    private const string ScrollSpeed = "Scroll Speed";

    [Fact(Timeout = 300_000)]
    public async Task CxNeon_ShouldChangeSaveAndRestoreSettingsByKeys()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(280));
        var token = cancellation.Token;
        var fixture = E2EFixtureBuilder.Build(
            Path.Combine(Path.GetTempPath(), $"dtxmaniacx-e2e-neon-config-{Guid.NewGuid():N}"),
            E2EGameLaunch.ResolveRepoRoot(),
            E2EGameLaunch.ResolveApiPort(),
            useBundledDefaultSkin: true);
        fixture = fixture with { ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "neon-config") };
        var before = E2EConfigPersistence.LoadRows(fixture);
        Assert.Equal("0", before["InputAdjustMs"]);

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var (process, client) = (bundle.Process, bundle.Client);
        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture));
            await process.WaitForStartupAsync(
                client.GetHealthAsync, TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), token);
            var state = await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), token);
            AssertBundledSystemSkin(fixture, state.SkinPath);

            // CONFIG is the second entry of the title menu.
            await client.SendKeyAsync("Down", TimeSpan.FromMilliseconds(50), token);
            await Task.Delay(300, token);
            await TapUntilAsync(client, "Enter", s => s.StageType == "Config", "Config to open", token);
            await WaitForSettledStageAsync(client, "Config", TimeSpan.FromSeconds(45), token);

            // System: Input Adjust, through an edit.
            await FocusFirstSystemRowAsync(client, token);
            await MoveDownToAsync(client, InputAdjust, token);
            await TapUntilAsync(client, "Enter", s => s.ConfigValueEditing == true, "the edit to start", token);
            state = await TapUntilAsync(client, "Up", s => s.ConfigSelectedValue != "0 ms", "a higher value", token);
            Assert.Equal("+1 ms", state.ConfigSelectedValue);
            await CaptureRequiredScreenshotAsync(client, fixture, "neon-config-editing.png", token);
            state = await TapUntilAsync(client, "Enter", s => s.ConfigValueEditing == false, "the edit to end", token);
            Assert.Equal((InputAdjust, "+1 ms"), (state.ConfigSelectedItem, state.ConfigSelectedValue));

            // Only the Neon layout lists Drum Key Mapping first.
            state = await SwitchToDrumsAsync(client, token);
            Assert.Equal(DrumKeyMapping, state.ConfigSelectedItem);
            await CaptureRequiredScreenshotAsync(client, fixture, "neon-config-browsing.png", token);

            await TapUntilAsync(client, "Enter", s => s.StageType == "DrumConfig", "the mapping screen", token);
            await WaitForSettledStageAsync(client, "DrumConfig", TimeSpan.FromSeconds(45), token);
            await TapUntilAsync(client, "Escape", s => s.StageType == "Config", "Config again", token);
            await WaitForSettledStageAsync(client, "Config", TimeSpan.FromSeconds(45), token);

            // Drums: Scroll Speed, without an edit.
            await FocusFirstSystemRowAsync(client, token);
            await SwitchToDrumsAsync(client, token);
            state = await MoveDownToAsync(client, ScrollSpeed, token);
            var speed = Assert.IsType<string>(state.ConfigSelectedValue);
            state = await TapUntilAsync(client, "Right", s => s.ConfigSelectedValue != speed, "a new speed", token);
            var newSpeed = state.ConfigSelectedValue;
            await LeaveToTitleAsync(client, token);

            var changed = E2EConfigPersistence.LoadRows(fixture);
            Assert.Equal("1", changed["InputAdjustMs"]);
            Assert.True(int.Parse(changed["ScrollSpeed"]) > int.Parse(before["ScrollSpeed"]));

            // The second visit shows what was saved and puts it back.
            await client.ChangeStageAsync("Config", token);
            await WaitForSettledStageAsync(client, "Config", TimeSpan.FromSeconds(45), token);
            await FocusFirstSystemRowAsync(client, token);
            state = await MoveDownToAsync(client, InputAdjust, token);
            Assert.Equal("+1 ms", state.ConfigSelectedValue);
            await TapUntilAsync(client, "Left", s => s.ConfigSelectedValue == "0 ms", "0 ms", token);
            await SwitchToDrumsAsync(client, token);
            state = await MoveDownToAsync(client, ScrollSpeed, token);
            Assert.Equal(newSpeed, state.ConfigSelectedValue);
            await TapUntilAsync(client, "Left", s => s.ConfigSelectedValue == speed, $"speed {speed}", token);
            await LeaveToTitleAsync(client, token);

            var restored = E2EConfigPersistence.LoadRows(fixture);
            Assert.Equal(before["InputAdjustMs"], restored["InputAdjustMs"]);
            Assert.Equal(before["ScrollSpeed"], restored["ScrollSpeed"]);

            // Read last, to include a fallback at any time during the run.
            Assert.DoesNotContain(
                process.StandardOutput.Split('\n'),
                line => line.Contains("CX Neon config screen unavailable", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            await WriteFailureArtifactsAsync(client, fixture, "neon-config", lastState: null, ex);
            throw;
        }
        finally
        {
            try
            {
                E2EArtifactWriter.CopyFixtureFiles(fixture);
                await E2EArtifactWriter.WriteTextAsync(fixture, "neon-config-stdout.log", process.StandardOutput);
                await E2EArtifactWriter.WriteTextAsync(fixture, "neon-config-stderr.log", process.StandardError);
            }
            catch (Exception cleanup)
            {
                Console.Error.WriteLine($"[neon-config] cleanup write failed: {cleanup}");
            }
        }
    }

    /// <summary>A fresh visit starts on the System category, with the focus on the categories.</summary>
    private static async Task FocusFirstSystemRowAsync(JsonRpcGameClient client, CancellationToken token)
    {
        const string row = "Screen Resolution";
        // A repeated Enter that opened Config may already have put the focus there. One more
        // would start an edit, and the next steps would change the resolution.
        if ((await client.GetGameStateAsync(token)).ConfigSelectedItem != row)
            await TapUntilAsync(client, "Enter", s => s.ConfigSelectedItem == row, "the first System row", token);
        Assert.False((await client.GetGameStateAsync(token)).ConfigValueEditing);
    }

    private static async Task<GameStateSnapshot> SwitchToDrumsAsync(JsonRpcGameClient client, CancellationToken token)
    {
        var row = (await client.GetGameStateAsync(token)).ConfigSelectedItem;
        return await TapUntilAsync(
            client, "Tab", s => s.ConfigSelectedItem != null && s.ConfigSelectedItem != row, "the Drums rows", token);
    }

    private static async Task<GameStateSnapshot> MoveDownToAsync(
        JsonRpcGameClient client, string item, CancellationToken token)
    {
        var state = await client.GetGameStateAsync(token);
        for (var step = 0; step < 12 && state.ConfigSelectedItem != item; step++)
        {
            var row = state.ConfigSelectedItem;
            state = await TapUntilAsync(
                client,
                "Down",
                s => s.ConfigSelectedItem != null && s.ConfigSelectedItem != row,
                $"the row below '{row}'",
                token);
        }

        Assert.Equal(item, state.ConfigSelectedItem);
        return state;
    }

    private static async Task LeaveToTitleAsync(JsonRpcGameClient client, CancellationToken token)
    {
        await TapUntilAsync(client, "Escape", s => s.ConfigSelectedItem == null, "the categories", token);
        await TapUntilAsync(client, "Escape", s => s.StageType == "Title", "the title screen", token);
        await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), token);
    }

    /// <summary>
    /// Taps a key and waits for what it does. A slow runner can take the press and the release
    /// in one update and miss the tap, so it is sent again if nothing happened for five seconds.
    /// </summary>
    private static async Task<GameStateSnapshot> TapUntilAsync(
        JsonRpcGameClient client,
        string key,
        Func<GameStateSnapshot, bool> predicate,
        string description,
        CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            await client.SendKeyAsync(key, TimeSpan.FromMilliseconds(50), token);
            try
            {
                return await Eventually.UntilAsync(
                    t => client.GetGameStateAsync(t),
                    predicate,
                    TimeSpan.FromSeconds(5),
                    TimeSpan.FromMilliseconds(20),
                    $"{key} to give {description}",
                    token);
            }
            catch (TimeoutException) when (attempt < 4)
            {
            }
        }
    }
}
