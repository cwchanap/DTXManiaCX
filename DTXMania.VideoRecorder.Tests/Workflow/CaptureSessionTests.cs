using System.Text.Json;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Telemetry;
using DTXMania.VideoRecorder.Diagnostics;
using DTXMania.VideoRecorder.Obs;
using DTXMania.VideoRecorder.Workflow;

namespace DTXMania.VideoRecorder.Tests.Workflow;

public sealed class CaptureSessionTests
{
    [Fact]
    public async Task ObsCaptureSession_HappyPath_ShouldOwnConnectStartHoldStopAndOutcomes()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "obs-happy");
            var obs = new FakeObs();
            var options = TestOptions();
            var session = new ObsCaptureSession(obs, options, diagnostics);

            Assert.Equal("obs", session.BackendName);
            await session.StartAsync(CancellationToken.None);
            var hold = await session.HoldResultAsync(CancellationToken.None);
            Assert.Null(hold);
            var stop = await session.StopAsync(journeySucceeded: true);

            Assert.NotNull(stop);
            Assert.Equal("raw-output.mp4", stop.OutputPath);
            Assert.Null(stop.SealedFrameCount);
            Assert.Equal(
                new[] { "connect", "status", "start", "stop" },
                obs.Events);

            await diagnostics.WriteAsync("stdout", "stderr");
            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(
                    Path.Combine(diagnostics.DiagnosticsDirectory, "run.json")));
            var outcomes = document.RootElement
                .GetProperty("obsOutcomes")
                .EnumerateArray()
                .Select(outcome => outcome.GetProperty("operation").GetString()
                    + ":" + outcome.GetProperty("succeeded").GetBoolean())
                .ToArray();
            Assert.Equal(
                new[] { "Connect:True", "Status:True", "Start:True", "Stop:True" },
                outcomes);

            await session.DisposeAsync();
            Assert.Equal(1, obs.DisposeCallCount);
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task ObsCaptureSession_PreExistingRecording_ShouldRejectWithoutOwnership()
    {
        var obs = new FakeObs { IsRecording = true };
        var session = new ObsCaptureSession(obs, TestOptions());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.StartAsync(CancellationToken.None));

        Assert.Contains("already recording", exception.Message, StringComparison.OrdinalIgnoreCase);
        var stop = await session.StopAsync(journeySucceeded: false);
        Assert.Null(stop);
        Assert.DoesNotContain("stop", obs.Events);
    }

    [Fact]
    public async Task ObsCaptureSession_StartFailure_ShouldNotOwnStop()
    {
        var obs = new FakeObs { ThrowOnStart = true };
        var session = new ObsCaptureSession(obs, TestOptions());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.StartAsync(CancellationToken.None));

        var stop = await session.StopAsync(journeySucceeded: false);
        Assert.Null(stop);
        Assert.DoesNotContain("stop", obs.Events);
    }

    [Fact]
    public async Task ObsCaptureSession_StopOnFailure_ShouldStillStopOwnedRecording()
    {
        var obs = new FakeObs();
        var session = new ObsCaptureSession(obs, TestOptions());

        await session.StartAsync(CancellationToken.None);
        var stop = await session.StopAsync(journeySucceeded: false);

        Assert.Null(stop);
        Assert.Contains("stop", obs.Events);
    }

    [Fact]
    public void ObsCaptureSession_ThrowIfFailed_ShouldIgnoreLiveDisabledTelemetry()
    {
        var session = new ObsCaptureSession(new FakeObs(), TestOptions());

        // Normal live play reports Disabled; the OBS adapter must not treat it
        // as a failure.
        session.ThrowIfFailed(new GameStateSnapshot());
    }

    [Fact]
    public async Task OfflineCaptureSession_HappyPath_ShouldRequireReadyAndCapturing()
    {
        var game = new FakeOfflineGame(
            Snapshot("SongSelect", "\"captureState\":\"Ready\",\"capturedFrameCount\":10"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":400"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":650"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":720"));
        var session = new OfflineCaptureSession(game, TestOptions());

        Assert.Equal("offline", session.BackendName);
        await session.StartAsync(CancellationToken.None);

        Assert.Equal("game-output.mp4", game.StartOutputPath);
        var hold = await session.HoldResultAsync(CancellationToken.None);

        Assert.NotNull(hold);
        Assert.Equal(400, hold.BaselineFrameCount);
        Assert.Equal(400, hold.StartFrameCount);
        Assert.Equal(700, hold.TargetFrameCount);
        Assert.Equal(720, hold.ObservedFrameCount);
        Assert.Equal(20, hold.Overshoot);

        var stop = await session.StopAsync(journeySucceeded: true);

        Assert.NotNull(stop);
        Assert.Equal("game-output.mp4", stop.OutputPath);
        Assert.Equal(410, stop.SealedFrameCount);
    }

    [Fact]
    public async Task OfflineCaptureSession_ResultFirstFrameReported_ShouldHoldFromThatFrame()
    {
        // Result drew its first captured frame at 380, but the recorder only
        // observed it at 400: the hold counts from 380 so Result lasts exactly
        // the configured frames.
        var game = new FakeOfflineGame(
            Snapshot("SongSelect", "\"captureState\":\"Ready\",\"capturedFrameCount\":0"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":400,\"stageFirstCapturedFrameCount\":380"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":499,\"stageFirstCapturedFrameCount\":380"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":500,\"stageFirstCapturedFrameCount\":380"));
        var options = TestOptions() with { ResultHoldFrames = 120 };
        var session = new OfflineCaptureSession(game, options);

        await session.StartAsync(CancellationToken.None);
        var hold = await session.HoldResultAsync(CancellationToken.None);

        Assert.NotNull(hold);
        Assert.Equal(400, hold.BaselineFrameCount);
        Assert.Equal(380, hold.StartFrameCount);
        Assert.Equal(500, hold.TargetFrameCount);
        Assert.Equal(500, hold.ObservedFrameCount);
    }

    [Fact]
    public async Task OfflineCaptureSession_SlowCounter_ShouldStillReachTargetBeforeDeadline()
    {
        // A slow counter emits the same count repeatedly before advancing;
        // the hold must keep polling until the target is actually reached.
        var game = new FakeOfflineGame(
            Snapshot("SongSelect", "\"captureState\":\"Ready\",\"capturedFrameCount\":0"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":100"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":100"),
            Snapshot("Result", CompletedResultJson("indexed chart") + ",\"captureState\":\"Capturing\",\"capturedFrameCount\":400"));
        var session = new OfflineCaptureSession(game, TestOptions());

        await session.StartAsync(CancellationToken.None);
        var hold = await session.HoldResultAsync(CancellationToken.None);

        Assert.NotNull(hold);
        Assert.Equal(100, hold.BaselineFrameCount);
        Assert.Equal(400, hold.TargetFrameCount);
        Assert.Equal(400, hold.ObservedFrameCount);
        Assert.Equal(0, hold.Overshoot);
    }

    [Fact]
    public async Task OfflineCaptureSession_StartWhenNotReady_ShouldFailWithoutOwnership()
    {
        var game = new FakeOfflineGame(
            Snapshot("SongSelect", "\"captureState\":\"Disabled\",\"capturedFrameCount\":0"));
        var session = new OfflineCaptureSession(game, TestOptions());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.StartAsync(CancellationToken.None));

        Assert.Contains("Ready", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, game.StartCallCount);
        var stop = await session.StopAsync(journeySucceeded: true);
        Assert.Null(stop);
        Assert.Equal(0, game.StopCallCount);
    }

    [Fact]
    public async Task OfflineCaptureSession_StopOnFailure_ShouldNotFinalize()
    {
        var game = new FakeOfflineGame(
            Snapshot("SongSelect", "\"captureState\":\"Ready\",\"capturedFrameCount\":0"));
        var session = new OfflineCaptureSession(game, TestOptions());

        await session.StartAsync(CancellationToken.None);
        var stop = await session.StopAsync(journeySucceeded: false);

        Assert.Null(stop);
        Assert.Equal(0, game.StopCallCount);
    }

    [Fact]
    public async Task OfflineCaptureSession_StopWithoutDone_ShouldFail()
    {
        var game = new FakeOfflineGame(
            Snapshot("SongSelect", "\"captureState\":\"Ready\",\"capturedFrameCount\":0"))
        {
            StopState = "Finalizing",
            StopFrameCount = 100
        };
        var session = new OfflineCaptureSession(game, TestOptions());

        await session.StartAsync(CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.StopAsync(journeySucceeded: true));
    }

    [Fact]
    public async Task OfflineCaptureSession_StopWithNonPositiveSeal_ShouldFail()
    {
        var game = new FakeOfflineGame(
            Snapshot("SongSelect", "\"captureState\":\"Ready\",\"capturedFrameCount\":0"))
        {
            StopFrameCount = 0
        };
        var session = new OfflineCaptureSession(game, TestOptions());

        await session.StartAsync(CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.StopAsync(journeySucceeded: true));
    }

    [Fact]
    public void OfflineCaptureSession_ThrowIfFailed_ShouldFailFastOnFailedCapture()
    {
        var session = new OfflineCaptureSession(
            new FakeOfflineGame(Snapshot("SongSelect")),
            TestOptions());

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.ThrowIfFailed(
                Snapshot("SongSelect", "\"captureState\":\"Failed\"")));
        Assert.Contains("Failed", exception.Message, StringComparison.Ordinal);

        session.ThrowIfFailed(Snapshot("SongSelect", "\"captureState\":\"Capturing\""));
        session.ThrowIfFailed(new GameStateSnapshot());
    }

    private static RecordWorkflowOptions TestOptions() =>
        new()
        {
            SetupTimeout = TimeSpan.FromSeconds(1),
            StageTimeout = TimeSpan.FromSeconds(1),
            PerformanceTimeout = TimeSpan.FromSeconds(1),
            ExternalIoTimeout = TimeSpan.FromSeconds(5),
            CaptureHoldTimeout = TimeSpan.FromSeconds(5),
            PollInterval = TimeSpan.FromMilliseconds(1),
            DelayAsync = (delay, token) => Task.Delay(delay, token)
        };

    private static string CompletedResultJson(string title) =>
        $"\"selectedSongTitle\":{JsonSerializer.Serialize(title)},"
        + "\"stageCompleted\":true,\"clearFlag\":true,\"completionReason\":\"SongComplete\","
        + "\"totalNotes\":3,\"totalJudgements\":3";

    private static GameStateSnapshot Snapshot(string stage, string extra = "")
    {
        var suffix = string.IsNullOrWhiteSpace(extra) ? string.Empty : "," + extra;
        var telemetry = JsonDocument.Parse($"{{\"stageType\":{JsonSerializer.Serialize(stage)}{suffix}}}")
            .RootElement
            .Clone();
        return new GameStateSnapshot
        {
            CustomData = new Dictionary<string, JsonElement> { ["telemetry"] = telemetry }
        };
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-capture-session-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    private sealed class FakeObs : IObsRecorder
    {
        public List<string> Events { get; } = new();
        public bool IsRecording { get; init; }
        public bool ThrowOnStart { get; init; }
        public int DisposeCallCount { get; private set; }

        public Task ConnectAsync(CancellationToken token)
        {
            Events.Add("connect");
            return Task.CompletedTask;
        }

        public Task<ObsRecordStatus> GetRecordStatusAsync(CancellationToken token)
        {
            Events.Add("status");
            return Task.FromResult(new ObsRecordStatus(IsRecording));
        }

        public Task StartRecordAsync(CancellationToken token)
        {
            Events.Add("start");
            if (ThrowOnStart)
                throw new InvalidOperationException("start failed");
            return Task.CompletedTask;
        }

        public Task<string> StopRecordAsync(CancellationToken token)
        {
            Events.Add("stop");
            return Task.FromResult("raw-output.mp4");
        }

        public ValueTask DisposeAsync()
        {
            DisposeCallCount++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeOfflineGame : IGameRecordingControl
    {
        private readonly Queue<GameStateSnapshot> _states;

        public FakeOfflineGame(params GameStateSnapshot[] states) => _states = new(states);

        public string StandardOutput => "stdout";
        public string StandardError => "stderr";
        public int StartCallCount { get; private set; }
        public int StopCallCount { get; private set; }
        public string StartOutputPath { get; } = "game-output.mp4";
        public string StopState { get; init; } = "Done";
        public long StopFrameCount { get; init; } = 410;

        public void Start(GameProcessStartOptions options)
        {
        }

        public Task WaitForStartupAsync(TimeSpan timeout, CancellationToken token) =>
            Task.CompletedTask;

        public Task<GameStateSnapshot> GetGameStateAsync(CancellationToken token) =>
            Task.FromResult(_states.Count > 0 ? _states.Dequeue() : new GameStateSnapshot());

        public Task SendKeyAsync(string key, TimeSpan hold, CancellationToken token) =>
            Task.CompletedTask;

        public Task PrepareVideoChartAsync(string chartPath, CancellationToken token) =>
            Task.CompletedTask;

        public Task<string?> TakeScreenshotBase64Async(CancellationToken token) =>
            Task.FromResult<string?>("c2NyZWVuc2hvdA==");

        public Task StartPreparedPreviewAsync(CancellationToken token) =>
            Task.CompletedTask;

        public Task ActivatePreparedChartAsync(CancellationToken token) =>
            Task.CompletedTask;

        public Task<CaptureStartResult> StartCaptureAsync(CancellationToken token)
        {
            StartCallCount++;
            return Task.FromResult(new CaptureStartResult("Capturing", 0, StartOutputPath));
        }

        public Task<CaptureStopResult> StopCaptureAsync(CancellationToken token)
        {
            StopCallCount++;
            return Task.FromResult(new CaptureStopResult(StartOutputPath, StopFrameCount, StopState));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
