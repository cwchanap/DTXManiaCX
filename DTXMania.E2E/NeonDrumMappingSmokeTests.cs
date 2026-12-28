using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// DTXCX-90 black-box smoke for the CX Neon drum mapping screen on the bundled skin: a second
/// key is bound with the keyboard, then a note with drum pads only. Each time the page is left
/// again and the binding read from <c>config.db</c>. Pictures of browsing and listening are
/// kept, and must show the Neon list with the pad that the input selected.
/// </summary>
[Trait("Category", "E2E")]
public sealed class NeonDrumMappingSmokeTests
{
    private const int LeftCymbalLane = 0, HiHatLane = 1;
    private const int LeftCymbalNote = 49, LowTomNote = 45, CymbalNote = 57, NewNote = 46;

    private static readonly IReadOnlyDictionary<string, string> PadRows = new Dictionary<string, string>
    {
        [$"MIDI.{LeftCymbalNote}"] = "0",
        [$"MIDI.{LowTomNote}"] = "6",
        [$"MIDI.{CymbalNote}"] = "8",
    };

    [Fact(Timeout = 240_000)]
    public async Task CxNeon_ShouldBindByKeysAndByPadsAndKeepTheBindings()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(220));
        var token = cancellation.Token;
        var fixture = E2EFixtureBuilder.Build(
            Path.Combine(Path.GetTempPath(), $"dtxmaniacx-e2e-neon-drum-{Guid.NewGuid():N}"),
            E2EGameLaunch.ResolveRepoRoot(),
            E2EGameLaunch.ResolveApiPort(),
            enableAutoPlayLanes: false,
            useBundledDefaultSkin: true);
        fixture = fixture with { ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "neon-drum-mapping") };
        E2EConfigPersistence.SeedRows(fixture, PadRows);

        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var (process, client) = (bundle.Process, bundle.Client);
        try
        {
            process.Start(E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true));
            await process.WaitForStartupAsync(
                client.GetHealthAsync, TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), token);
            var title = await WaitForSettledStageAsync(client, "Title", TimeSpan.FromSeconds(45), token);
            AssertBundledSystemSkin(fixture, title.SkinPath);

            // By keys: the hi-hat gets a second key.
            await OpenAsync(client, fixture, token);
            await KeyAsync(client, fixture, "Down", token);
            await KeyAsync(client, fixture, "Enter", token);
            await KeyAsync(client, fixture, "Z", token);
            await ShowsSelectedRowAsync(client, fixture, "neon-drum-listening.png", HiHatLane, token);
            await KeyAsync(client, fixture, "Escape", token);
            await client.SendKeyAsync("Escape", TimeSpan.FromMilliseconds(50), token);
            await WaitForSettledStageAsync(client, "Config", TimeSpan.FromSeconds(45), token);
            AssertBound(fixture, "Key.Z", HiHatLane);
            AssertBound(fixture, "Key.J", HiHatLane);

            // By pads only: low tom moves down, a cymbal takes one hit, the left cymbal leaves.
            await OpenAsync(client, fixture, token);
            await ShowsSelectedRowAsync(client, fixture, "neon-drum-browsing.png", LeftCymbalLane, token);
            await HitAsync(client, fixture, LowTomNote, token);
            await HitAsync(client, fixture, CymbalNote, token);
            await HitAsync(client, fixture, NewNote, token);
            await ShowsSelectedRowAsync(client, fixture, "neon-drum-pads.png", HiHatLane, token);
            await client.SendMidiNoteAsync(LeftCymbalNote, 100, TimeSpan.FromMilliseconds(20), token);
            await WaitForSettledStageAsync(client, "Config", TimeSpan.FromSeconds(45), token);
            AssertBound(fixture, $"MIDI.{NewNote}", HiHatLane);
            foreach (var (button, lane) in PadRows)
                AssertBound(fixture, button, int.Parse(lane));

            Assert.DoesNotContain(
                process.StandardOutput.Split('\n'),
                line => line.Contains("CX Neon drum mapping screen unavailable", StringComparison.Ordinal));
        }
        catch (Exception ex)
        {
            await WriteFailureArtifactsAsync(client, fixture, "neon-drum", lastState: null, ex);
            throw;
        }
        finally
        {
            E2EArtifactWriter.CopyFixtureFiles(fixture);
            await E2EArtifactWriter.WriteTextAsync(fixture, "neon-drum-stdout.log", process.StandardOutput);
            await E2EArtifactWriter.WriteTextAsync(fixture, "neon-drum-stderr.log", process.StandardError);
        }
    }

    private static async Task OpenAsync(JsonRpcGameClient client, E2EFixture fixture, CancellationToken token)
    {
        await client.ChangeStageAsync("DrumConfig", token);
        await WaitForSettledStageAsync(client, "DrumConfig", TimeSpan.FromSeconds(45), token);
        await DrawTwiceAsync(client, fixture, token);
    }

    private static async Task KeyAsync(
        JsonRpcGameClient client, E2EFixture fixture, string key, CancellationToken token)
    {
        await client.SendKeyAsync(key, TimeSpan.FromMilliseconds(50), token);
        await DrawTwiceAsync(client, fixture, token);
    }

    private static async Task HitAsync(
        JsonRpcGameClient client, E2EFixture fixture, int note, CancellationToken token)
    {
        await client.SendMidiNoteAsync(note, velocity: 100, TimeSpan.FromMilliseconds(20), token);
        await DrawTwiceAsync(client, fixture, token);
    }

    /// <summary>The page has no telemetry of its own, so two frames prove that an input was processed.</summary>
    private static async Task DrawTwiceAsync(JsonRpcGameClient client, E2EFixture fixture, CancellationToken token)
    {
        await CaptureCompletedFrameAsync(client, fixture, "neon-drum-last.png", token);
        await CaptureCompletedFrameAsync(client, fixture, "neon-drum-last.png", token);
    }

    private static void AssertBound(E2EFixture fixture, string button, int lane) =>
        Assert.Equal(lane.ToString(), E2EConfigPersistence.LoadRows(fixture).GetValueOrDefault(button));

    /// <summary>
    /// The frame must hold the plain part of the Neon selected row, between name and key, at
    /// this lane: that proves the layout and the selection at once.
    /// </summary>
    private static async Task ShowsSelectedRowAsync(
        JsonRpcGameClient client, E2EFixture fixture, string fileName, int lane, CancellationToken token)
    {
        const int tolerance = 8;
        // A hit colours its row for a moment; wait until that is over.
        await Task.Delay(TimeSpan.FromSeconds(DrumConfigUILayout.HitFlashSeconds + 0.5), token);
        await CaptureCompletedFrameAsync(client, fixture, fileName, token);

        var row = Assert.IsType<DecodedImage>(ImageFileDecoder.TryDecode(
            Path.Combine(E2EGameLaunch.ResolveRepoRoot(), "System", TexturePath.NeonDrumMapRowSelected), out _));
        var screen = Assert.IsType<DecodedImage>(ImageFileDecoder.TryDecode(
            Path.Combine(fixture.ArtifactRoot, fileName), out _));
        var place = DrumConfigNeonLayout.Rows.Art(lane);
        for (int y = 6; y < 38; y++)
        {
            for (int x = 260; x < 310; x++)
            {
                int from = (y * row.Width + x) * 4;
                int at = ((y + place.Y) * screen.Width + x + place.X) * 4;
                Assert.True(
                    Enumerable.Range(0, 3).All(c => Math.Abs(row.Pixels[from + c] - screen.Pixels[at + c]) <= tolerance),
                    $"{fileName} does not show lane {lane} selected in the CX Neon list.");
            }
        }
    }
}
