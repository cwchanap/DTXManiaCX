using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// DTXCX-89 black-box smoke for the CX Neon title screen: keys and then drum pads move the
/// focus and choose all three entries. Telemetry does not report the focused entry, so the
/// lit button on the screen is read instead.
/// </summary>
[Trait("Category", "E2E")]
public sealed class NeonTitleSmokeTests
{
    private const int Start = 0;
    private const int Config = 1;
    private const int Exit = 2;

    // GM drum notes, seeded as MIDI.<note> -> lane.
    private const int HighTomNote = 48;
    private const int LowTomNote = 45;
    private const int CymbalNote = 49;
    private const int LeftCymbalNote = 57;

    private static readonly IReadOnlyDictionary<string, string> PadRows = new Dictionary<string, string>
    {
        [$"MIDI.{HighTomNote}"] = "4",
        [$"MIDI.{LowTomNote}"] = "6",
        [$"MIDI.{CymbalNote}"] = "8",
        [$"MIDI.{LeftCymbalNote}"] = "0",
    };

    [Fact(Timeout = 240_000)]
    public async Task CxNeon_ShouldMoveAndChooseByKeysAndPads()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var token = cancellation.Token;
        var fixture = E2EFixtureBuilder.Build(
            Path.Combine(Path.GetTempPath(), $"dtxmaniacx-e2e-neon-title-{Guid.NewGuid():N}"),
            E2EGameLaunch.ResolveRepoRoot(),
            E2EGameLaunch.ResolveApiPort(),
            enableAutoPlayLanes: false,
            useBundledDefaultSkin: true);
        fixture = fixture with { ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "neon-title") };
        E2EConfigPersistence.SeedRows(fixture, PadRows);

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var (process, client) = (bundle.Process, bundle.Client);

        Task KeyAsync(string key) => client.SendKeyAsync(key, TimeSpan.FromMilliseconds(50), token);
        Task HitAsync(int note) => client.SendMidiNoteAsync(note, velocity: 100, TimeSpan.FromMilliseconds(20), token);
        Task<GameStateSnapshot> SettledAsync(string stage) =>
            WaitForSettledStageAsync(client, stage, TimeSpan.FromSeconds(45), token);

        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true));
            await process.WaitForStartupAsync(
                client.GetHealthAsync, TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), token);
            var state = await SettledAsync("Title");
            AssertBundledSystemSkin(fixture, state.SkinPath);
            await WaitFocusAsync(client, fixture, Start, token);
            await CaptureRequiredScreenshotAsync(client, fixture, "neon-title.png", token);

            // Keys down to EXIT and back; EXIT asks first, and Escape there stays in the game.
            foreach (var (key, focus) in new[]
            {
                ("Down", Config), ("Down", Exit), ("Up", Config), ("Down", Exit)
            })
            {
                await KeyAsync(key);
                await WaitFocusAsync(client, fixture, focus, token);
            }
            await KeyAsync("Enter");
            // The prompt dims the whole screen, so no button is lit until it closes.
            await WaitFocusAsync(client, fixture, null, token);
            await KeyAsync("Escape");
            await WaitFocusAsync(client, fixture, Exit, token);
            Assert.Equal("Title", (await client.GetGameStateAsync(token)).StageType);

            // Pads: up to CONFIG, in with the crash and back out with the left crash.
            await HitAsync(HighTomNote);
            await WaitFocusAsync(client, fixture, Config, token);
            await HitAsync(CymbalNote);
            await SettledAsync("Config");
            await HitAsync(LeftCymbalNote);
            await SettledAsync("Title");
            await WaitFocusAsync(client, fixture, Start, token);

            await HitAsync(LowTomNote);
            await WaitFocusAsync(client, fixture, Config, token);
            await HitAsync(HighTomNote);
            await WaitFocusAsync(client, fixture, Start, token);
            await HitAsync(CymbalNote);
            await SettledAsync("SongSelect");

            // The bundled skin has the title art and fonts, so the Neon view must not fall back.
            Assert.DoesNotContain(
                process.StandardOutput.Split('\n'),
                line => line.Contains("CX Neon title screen unavailable", StringComparison.Ordinal));
        }
        catch (Exception ex)
        {
            await WriteFailureArtifactsAsync(client, fixture, "neon-title", lastState: null, ex);
            throw;
        }
        finally
        {
            try
            {
                E2EArtifactWriter.CopyFixtureFiles(fixture);
                await E2EArtifactWriter.WriteTextAsync(fixture, "neon-title-stdout.log", process.StandardOutput);
                await E2EArtifactWriter.WriteTextAsync(fixture, "neon-title-stderr.log", process.StandardError);
            }
            catch (Exception cleanup)
            {
                Console.Error.WriteLine($"[neon-title] cleanup write failed: {cleanup}");
            }
        }
    }

    private static async Task WaitFocusAsync(
        JsonRpcGameClient client, E2EFixture fixture, int? expected, CancellationToken cancellationToken)
    {
        await Eventually.UntilAsync(
            async token =>
            {
                await CaptureCompletedFrameAsync(client, fixture, "neon-title-focus.png", token);
                return LitButtons(Path.Combine(fixture.ArtifactRoot, "neon-title-focus.png"));
            },
            lit => expected is { } button ? lit.SequenceEqual(new[] { button }) : lit.Count == 0,
            TimeSpan.FromSeconds(15),
            TimeSpan.FromMilliseconds(50),
            expected is { } index ? $"only {TitleNeonLayout.Menu.Labels[index]} to be lit" : "no button to be lit",
            cancellationToken);
    }

    /// <summary>The menu buttons with the bright fill of the chosen one, read below their text.</summary>
    private static IReadOnlyList<int> LitButtons(string screenshotPath)
    {
        const int x = 300;
        const int fromBottom = 7;
        const int bright = 200;
        var screen = Assert.IsType<DecodedImage>(ImageFileDecoder.TryDecode(screenshotPath, out _));
        return Enumerable.Range(0, TitleNeonLayout.Menu.Labels.Count).Where(i =>
        {
            int y = TitleNeonLayout.Menu.ArtBounds(i, focused: false).Bottom - fromBottom;
            return screen.Pixels[((y * screen.Width) + x) * 4 + 1] > bright;
        }).ToList();
    }
}
