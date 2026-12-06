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
    // Dense bass-drum run: one BD note every 125 ms (16 per 2000 ms bar at 120 BPM) over
    // bars 1..10 (~2 s to ~22 s). Any hit while the clock is inside the run lands within
    // 62.5 ms of a note, inside the pedal Great range (HitRanges.Pedals), so the test needs
    // no timing against the song clock and survives runner hitches.
    private const int RunBars = 10;
    private const int NotesPerBar = 16;
    private const int ExpectedNoteCount = RunBars * NotesPerBar;
    private const double ClockInsideRunMs = 2_500.0;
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
            await WaitForSongClockAsync(client, TimeSpan.FromSeconds(30), cancellation.Token);
            await client.SendMidiNoteAsync(MidiNote, velocity: 100, TimeSpan.FromMilliseconds(20), cancellation.Token);

            var laneHit = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => string.Equals(state.StageType, "Performance", StringComparison.Ordinal)
                    && state.LastLaneHitLane == MidiLane
                    && string.Equals(state.LastLaneHitButtonId, $"MIDI.{MidiNote}", StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "simulated MIDI lane hit",
                cancellation.Token);

            await E2EArtifactWriter.WriteJsonAsync(fixture, "midi-lane-hit-state.json", laneHit);

            var judged = await Eventually.UntilAsync(
                token => client.GetGameStateAsync(token),
                state => state.PerfectCount + state.GreatCount > 0 && state.Score > 0,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(20),
                "simulated MIDI gameplay judgement",
                cancellation.Token);

            await E2EArtifactWriter.WriteJsonAsync(fixture, "midi-final-state.json", judged);

            // The other notes of the run are expected to miss (NoFail keeps the song going), so
            // only the player's own hit is asserted: Perfect or Great, never a Miss.
            Assert.False(judged.AutoPlayEnabled, judged.ToString());
            Assert.Equal(ExpectedNoteCount, judged.TotalNotes);
            Assert.True(judged.PerfectCount + judged.GreatCount >= 1, judged.ToString());
            Assert.True(judged.Score > 0, judged.ToString());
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
            "; Dense bass-drum run: one note every 125 ms from bar 1 (2 s) to the end of bar 10.",
            string.Join('\n', Enumerable.Range(1, RunBars).Select(bar =>
                $"#{bar:D3}13: {string.Concat(Enumerable.Repeat("01", NotesPerBar))}")),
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
                && state.TotalNotes == ExpectedNoteCount,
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
                && state.CurrentSongTimeMs >= ClockInsideRunMs,
            timeout,
            TimeSpan.FromMilliseconds(50),
            "manual MIDI song clock inside the bass-drum run",
            cancellationToken);
    }
}
