using System.Text;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Support;
using DTXMania.Automation.Telemetry;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

[Trait("Category", "E2E")]
public sealed class MidiGameplaySmokeTests
{
    private const int MidiNote = 36;
    private const int MidiLane = 5;
    private const int MidiVelocityThreshold = 20;
    // A cymbal pad: on song select its hit is Activate (DrumPadSystemKeys), so one hit starts the song.
    private const int CymbalMidiNote = 51;
    private const int CymbalLane = 8;
    private const double TargetNoteTimeMs = 10_000.0;
    private const string MidiSongTitle = "E2E MIDI Gameplay Smoke";

    [Fact(Timeout = 180_000)]
    public async Task SimulatedMidiNote_ShouldRegisterGameplayJudgement()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(Path.GetTempPath(), "dtxmaniacx-e2e-midi-" + Guid.NewGuid().ToString("N"));
        var apiPort = E2EGameLaunch.ResolveApiPort();
        // Manual-play fixture: the seeded config.db carries no AutoPlay.{lane}
        // rows, so the game loads an empty automated-lane set.
        var fixture = E2EFixtureBuilder.Build(runRoot, repoRoot, apiPort, enableAutoPlayLanes: false);
        ConfigureMidiGameplayFixture(fixture);
        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var process = bundle.Process;
        var client = bundle.Client;

        try
        {
            var startOptions = E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true);
            process.Start(startOptions);
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);

            await WaitForStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);
            await client.SendKeyAsync("Enter", TimeSpan.FromMilliseconds(50), cancellation.Token);

            // One CY hit through the simulated MIDI device starts the song: the production pad
            // resolver turns the lane hit into Activate on song select.
            await StartSongAsync(
                client,
                MidiSongTitle,
                cancellation.Token,
                token => client.SendMidiNoteAsync(CymbalMidiNote, velocity: 100, TimeSpan.FromMilliseconds(20), token));

            await WaitForPerformanceReadyAsync(client, TimeSpan.FromSeconds(60), cancellation.Token);
            await WaitForSongClockAsync(client, TimeSpan.FromSeconds(15), cancellation.Token);
            await SendMidiNearNoteAsync(client, TargetNoteTimeMs, cancellation.Token);

            var laneHit = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                    && state.LastLaneHitLane == MidiLane
                    && string.Equals(state.LastLaneHitButtonId, $"MIDI.{MidiNote}", StringComparison.Ordinal),
                TimeSpan.FromSeconds(3),
                TimeSpan.FromMilliseconds(20),
                "simulated MIDI lane hit",
                cancellation.Token);

            await E2EArtifactWriter.WriteJsonAsync(fixture, "midi-lane-hit-state.json", laneHit);

            var judged = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => state.TotalJudgements > 0 && state.Score > 0,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "simulated MIDI gameplay judgement",
                cancellation.Token);

            await E2EArtifactWriter.WriteJsonAsync(fixture, "midi-final-state.json", judged);

            Assert.False(judged.AutoPlayEnabled);
            Assert.Equal(1, judged.TotalNotes);
            Assert.Equal(1, judged.TotalJudgements);
            Assert.True(judged.Score > 0);
            Assert.True(judged.MaxCombo >= 1);
            Assert.Equal(0, judged.MissCount);
        }
        catch (Exception ex)
        {
            await E2EArtifactWriter.WriteTextAsync(fixture, "failure.txt", ex.ToString());
            try
            {
                var failureState = await client.GetGameStateAsync(CancellationToken.None);
                await E2EArtifactWriter.WriteJsonAsync(fixture, "failure-state.json", failureState);
            }
            catch
            {
            }
            throw;
        }
        finally
        {
            E2EArtifactWriter.CopyFixtureFiles(fixture);
            await E2EArtifactWriter.WriteTextAsync(fixture, "game-stdout.log", process.StandardOutput);
            await E2EArtifactWriter.WriteTextAsync(fixture, "game-stderr.log", process.StandardError);
        }
    }

    private static void ConfigureMidiGameplayFixture(E2EFixture fixture)
    {
        // Overlay the MIDI binding rows onto the preseeded config.db before
        // launch. The fixture was built without AutoPlay.{lane} rows, so
        // nothing needs to be disabled — manual play comes from absent rows.
        E2EConfigPersistence.SeedRows(fixture, new Dictionary<string, string>
        {
            [$"MIDI.{MidiNote}"] = MidiLane.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [$"MidiVelocity.{MidiNote}"] = MidiVelocityThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [$"MIDI.{CymbalMidiNote}"] = CymbalLane.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        File.WriteAllText(fixture.ChartPath, BuildMidiChart(), Encoding.UTF8);
    }

    private static string BuildMidiChart()
    {
        return string.Join('\n', new[]
        {
            $"#TITLE: {MidiSongTitle}",
            "#ARTIST: CI",
            "#BPM: 120",
            "#DLEVEL: 10",
            string.Empty,
            "; Single bass-drum lane note at measure 5, about ten seconds into playback.",
            "#00513: 01",
            string.Empty
        });
    }

    private static async Task<GameStateSnapshot> WaitForPerformanceReadyAsync(
        JsonRpcGameClient client,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        return await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                && state.PerformanceReady
                && !state.AutoPlayEnabled
                && state.TotalNotes == 1,
            timeout,
            TimeSpan.FromMilliseconds(250),
            "manual MIDI Performance readiness",
            cancellationToken);
    }

    private static async Task<GameStateSnapshot> WaitForSongClockAsync(
        JsonRpcGameClient client,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        return await Eventually.UntilAsync(
            token => client.GetGameStateAsync(token),
            state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                && state.CurrentSongTimeMs > 100,
            timeout,
            TimeSpan.FromMilliseconds(50),
            "manual MIDI song clock start",
            cancellationToken);
    }

    private static async Task SendMidiNearNoteAsync(
        JsonRpcGameClient client,
        double targetSongTimeMs,
        CancellationToken cancellationToken)
    {
        // Lead time must account for JSON-RPC round-trip latency, poll granularity (up to 50 ms),
        // and CI scheduling jitter. 100 ms keeps the bass note inside the ±153 ms NX pedal Poor
        // range even under load: worst case (50 ms poll + ~195 ms round trip) lands at ~+145 ms,
        // while the fast path lands at ~−95 ms — both non-Miss.
        const double leadMs = 100.0;
        var sendAtMs = targetSongTimeMs - leadMs;

        while (true)
        {
            var state = await client.GetGameStateAsync(cancellationToken);
            if (!string.Equals(state.StageType, "Performance", StringComparison.Ordinal))
                throw new InvalidOperationException($"Expected Performance stage before MIDI note injection, got {state.StageType}.");

            var delayMs = sendAtMs - state.CurrentSongTimeMs;
            if (delayMs <= 0)
                break;

            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(delayMs, 50.0)), cancellationToken);
        }

        await client.SendMidiNoteAsync(MidiNote, velocity: 100, TimeSpan.FromMilliseconds(20), cancellationToken);
    }

}
