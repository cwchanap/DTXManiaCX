using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Test.Stage;
using Microsoft.Xna.Framework.Audio;
using Moq;

namespace DTXMania.Test.GameApi;

[Trait("Category", "Unit")]
public sealed class GameApiCaptureCommandTests
{
    [Fact]
    public async Task StartCaptureAsync_WhenRenderModeIsDisabled_ShouldReturnActionableErrorWithoutQueueing()
    {
        var context = new Mock<IGameContext>();
        var api = new GameApiImplementation(context.Object);

        var result = await api.StartCaptureAsync();

        Assert.False(result.Success);
        Assert.Contains("DTXMANIA_RENDER_DIR", result.Error!, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Disabled.ToString(), result.State);
        context.Verify(game => game.QueueMainThreadAction(It.IsAny<Action>()), Times.Never);
    }

    [Fact]
    public async Task StartCaptureAsync_WhenSettingsAreNotV1Defaults_ShouldRejectBeforeStarting()
    {
        var control = new FakeCaptureControl();
        var config = new ConfigData { PlaySpeedPercent = 120, PitchSemitones = 0, Metronome = false };
        var (context, queued) = CreateContext(control, config);
        var api = new GameApiImplementation(context.Object);

        var task = api.StartCaptureAsync();
        Assert.Single(queued);
        queued[0]();

        var result = await task;

        Assert.False(result.Success);
        Assert.Contains("PlaySpeedPercent=100", result.Error!, StringComparison.Ordinal);
        Assert.False(control.Started);
    }

    [Fact]
    public async Task StartCaptureAsync_WhenReady_ShouldReturnSessionMetadataAfterUpdateBoundary()
    {
        var control = new FakeCaptureControl
        {
            StartResult = new OfflineCaptureStartResult(
                true,
                null,
                "/render/capture.mp4",
                new OfflineCaptureSnapshot(OfflineCaptureState.Ready, 0))
        };
        var (context, queued) = CreateContext(control, new ConfigData());
        var api = new GameApiImplementation(context.Object);

        var task = api.StartCaptureAsync();
        Assert.False(task.IsCompleted);
        Assert.False(control.Started);

        queued[0]();
        var result = await task;

        Assert.True(result.Success, result.Error);
        Assert.True(control.Started);
        Assert.Equal("/render/capture.mp4", result.OutputPath);
        Assert.Equal(OfflineCaptureState.Ready.ToString(), result.State);
        Assert.Equal(0, result.CapturedFrameCount);
    }

    [Fact]
    public async Task StartCaptureAsync_WithPreCanceledToken_ShouldNotStartCapture()
    {
        var control = new FakeCaptureControl();
        var (context, queued) = CreateContext(control, new ConfigData());
        var api = new GameApiImplementation(context.Object);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await api.StartCaptureAsync(cancellation.Token);
        foreach (var action in queued)
        {
            action();
        }

        Assert.False(result.Success);
        Assert.Contains("canceled", result.Error!, StringComparison.Ordinal);
        Assert.False(control.Started);
    }

    [Fact]
    public async Task StartCaptureAsync_WhenQueueMainThreadActionThrows_ShouldReturnFailure()
    {
        var control = new FakeCaptureControl();
        var (context, _) = CreateContext(control, new ConfigData());
        context
            .Setup(game => game.QueueMainThreadAction(It.IsAny<Action>()))
            .Throws(new InvalidOperationException("queue unavailable"));
        var api = new GameApiImplementation(context.Object);

        var result = await api.StartCaptureAsync();

        Assert.False(result.Success);
        Assert.Equal("The capture command could not be completed.", result.Error);
    }

    [Fact]
    public async Task StopCaptureAsync_WhenSealRejected_ShouldReturnErrorWithoutFinalizing()
    {
        var control = new FakeCaptureControl
        {
            StopResult = new OfflineCaptureSealResult(
                false,
                "No capture has been started; startCapture must run before stopCapture.",
                null,
                new OfflineCaptureSnapshot(OfflineCaptureState.Ready, 0))
        };
        var seal = new FakeSeal();
        var (context, queued) = CreateContext(control, new ConfigData());
        var api = new GameApiImplementation(context.Object);

        var task = api.StopCaptureAsync();
        Assert.Single(queued);
        queued[0]();
        var result = await task;

        Assert.False(result.Success);
        Assert.Contains("startCapture", result.Error!, StringComparison.Ordinal);
        Assert.Equal(0, seal.Calls);
        Assert.Equal(OfflineCaptureState.Ready.ToString(), result.State);
    }

    [Fact]
    public async Task StopCaptureAsync_WhenSealed_ShouldReturnPublishedPathAndFrameCount()
    {
        var seal = new FakeSeal();
        var control = new FakeCaptureControl
        {
            StopResult = new OfflineCaptureSealResult(
                true,
                null,
                seal,
                new OfflineCaptureSnapshot(OfflineCaptureState.Finalizing, 42)),
            Snapshot = new OfflineCaptureSnapshot(OfflineCaptureState.Done, 42)
        };
        var (context, queued) = CreateContext(control, new ConfigData());
        var api = new GameApiImplementation(context.Object);

        var task = api.StopCaptureAsync();
        Assert.Single(queued);
        queued[0]();

        var result = await task;

        Assert.True(result.Success, result.Error);
        Assert.Equal("/render/final.mp4", result.OutputPath);
        Assert.Equal(42, result.FrameCount);
        Assert.Equal(OfflineCaptureState.Done.ToString(), result.State);
        Assert.Equal(1, seal.Calls);
        Assert.Equal(TimeSpan.FromSeconds(300), seal.ReceivedTimeout);
    }

    [Fact]
    public async Task StopCaptureAsync_AfterDispatch_ShouldIgnoreRequestCancellationDuringFinalization()
    {
        var gate = new TaskCompletionSource<OfflineCaptureFinalizeResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var seal = new FakeSeal { Gate = gate.Task };
        var control = new FakeCaptureControl
        {
            StopResult = new OfflineCaptureSealResult(
                true,
                null,
                seal,
                new OfflineCaptureSnapshot(OfflineCaptureState.Finalizing, 5)),
            Snapshot = new OfflineCaptureSnapshot(OfflineCaptureState.Done, 5)
        };
        var (context, queued) = CreateContext(control, new ConfigData());
        var api = new GameApiImplementation(context.Object);
        using var requestCancellation = new CancellationTokenSource();

        var stopTask = api.StopCaptureAsync(requestCancellation.Token);
        Assert.Single(queued);
        queued[0]();

        await seal.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        requestCancellation.Cancel();

        Assert.False(stopTask.IsCompleted);
        Assert.False(seal.ReceivedToken.IsCancellationRequested,
            "Finalization must use the process lifecycle token, not the request token.");

        gate.SetResult(new OfflineCaptureFinalizeResult(true, null, "/render/final.mp4", 5));
        var result = await stopTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.Success, result.Error);
        Assert.Equal(5, result.FrameCount);
    }

    [Fact]
    public async Task StopCaptureAsync_WhenFinalizationFails_ShouldReportRootCause()
    {
        var seal = new FakeSeal
        {
            Gate = Task.FromResult(
                new OfflineCaptureFinalizeResult(false, "Capture finalization failed: encoder died", null, 7))
        };
        var control = new FakeCaptureControl
        {
            StopResult = new OfflineCaptureSealResult(
                true,
                null,
                seal,
                new OfflineCaptureSnapshot(OfflineCaptureState.Finalizing, 7)),
            Snapshot = new OfflineCaptureSnapshot(OfflineCaptureState.Failed, 7)
        };
        var (context, queued) = CreateContext(control, new ConfigData());
        var api = new GameApiImplementation(context.Object);

        var task = api.StopCaptureAsync();
        queued[0]();
        var result = await task;

        Assert.False(result.Success);
        Assert.Contains("encoder died", result.Error!, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed.ToString(), result.State);
        Assert.Equal(7, result.FrameCount);
    }

    [Fact]
    public async Task StopCaptureAsync_WithPreCanceledToken_ShouldNotSealCapture()
    {
        var control = new FakeCaptureControl();
        var (context, queued) = CreateContext(control, new ConfigData());
        var api = new GameApiImplementation(context.Object);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await api.StopCaptureAsync(cancellation.Token);
        foreach (var action in queued)
        {
            action();
        }

        Assert.False(result.Success);
        Assert.Contains("canceled", result.Error!, StringComparison.Ordinal);
        Assert.Equal(0, control.StopCalls);
    }

    [Fact]
    public async Task StopCaptureAsync_WhenRenderModeIsDisabled_ShouldReturnActionableError()
    {
        var context = new Mock<IGameContext>();
        var api = new GameApiImplementation(context.Object);

        var result = await api.StopCaptureAsync();

        Assert.False(result.Success);
        Assert.Contains("DTXMANIA_RENDER_DIR", result.Error!, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Disabled.ToString(), result.State);
    }

    [Fact]
    public async Task StartAndStopDrainedInOneUpdate_ShouldRejectZeroFrameStopAndKeepCaptureActive()
    {
        var outputDirectory = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-fifo-" + Guid.NewGuid().ToString("N"));
        var clock = new FixedFrameClock();
        var encoder = new NoOpEncoder();
        using var session = new OfflineCaptureSession(
            clock,
            outputDirectory,
            _ => encoder);
        var configManager = new Mock<IConfigManager>();
        configManager.SetupGet(manager => manager.Config).Returns(new ConfigData());
        var queued = new List<Action>();
        var context = new Mock<IGameContext>();
        context.SetupGet(game => game.OfflineCapture).Returns(session);
        context.SetupGet(game => game.ConfigManager).Returns(configManager.Object);
        context
            .Setup(game => game.QueueMainThreadAction(It.IsAny<Action>()))
            .Callback<Action>(queued.Add);
        var api = new GameApiImplementation(context.Object);

        // start + preview + stop sibling commands queued in FIFO order within one drain.
        var startTask = api.StartCaptureAsync();
        var stopTask = api.StopCaptureAsync();
        Assert.Equal(2, queued.Count);

        queued[0]();
        var start = await startTask;
        queued[1]();
        var stop = await stopTask;

        Assert.True(start.Success, start.Error);
        Assert.False(stop.Success);
        Assert.Contains("before the first frame", stop.Error!, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);

        // The rejected stop did not seal anything: later frames still append.
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());
        Assert.Equal(1, session.GetSnapshot().CapturedFrameCount);
        Assert.Equal(1, encoder.FramesWritten);

        Directory.Delete(outputDirectory, recursive: true);
    }

    [Fact]
    public async Task QueuedSiblings_StartPreviewStop_ShouldRunFifoAndKeepCaptureActive()
    {
        var outputDirectory = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-fifo-siblings-" + Guid.NewGuid().ToString("N"));
        var clock = new FixedFrameClock();
        var encoder = new NoOpEncoder();
        using var session = new OfflineCaptureSession(clock, outputDirectory, _ => encoder);
        var stage = SongSelectionStageTestFactory.CreateStage();
        var stageManager = new Mock<IStageManager>();
        stageManager.SetupGet(manager => manager.CurrentStage).Returns(stage);
        stage.StageManager = stageManager.Object;
        var configManager = new Mock<IConfigManager>();
        configManager.SetupGet(manager => manager.Config).Returns(new ConfigData());
        var queued = new List<Action>();
        var context = new Mock<IGameContext>();
        context.SetupGet(game => game.OfflineCapture).Returns(session);
        context.SetupGet(game => game.ConfigManager).Returns(configManager.Object);
        context.SetupGet(game => game.StageManager).Returns(stageManager.Object);
        context
            .Setup(game => game.QueueMainThreadAction(It.IsAny<Action>()))
            .Callback<Action>(queued.Add);
        var api = new GameApiImplementation(context.Object);

        var startTask = api.StartCaptureAsync();
        var previewTask = api.StartPreparedPreviewAsync();
        var stopTask = api.StopCaptureAsync();
        Assert.Equal(3, queued.Count);

        queued[0]();
        var start = await startTask;
        queued[1]();
        var preview = await previewTask;
        queued[2]();
        var stop = await stopTask;

        Assert.True(start.Success, start.Error);
        // The preview command executed in order and reported the unprepared stage.
        Assert.False(preview.Success);
        Assert.Equal("No prepared chart preview is available.", preview.Error);
        // The zero-frame stop that follows in the same drain is rejected, leaving
        // the capture active rather than sealing an empty video.
        Assert.False(stop.Success);
        Assert.Contains("before the first frame", stop.Error!, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);

        Directory.Delete(outputDirectory, recursive: true);
    }

    [Fact]
    public async Task QueuedSiblings_StartSuccessfulPreviewStop_ShouldRunFifoAndRejectZeroFrameStop()
    {
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-fifo-playing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var previewInstance = new Mock<ISoundInstance>();
            previewInstance.SetupGet(instance => instance.State).Returns(SoundState.Playing);
            var stage = GameApiPreparedChartCommandTests.CreatePreparedStageForApi(
                tempRoot,
                out _,
                createPreviewInstance: _ => previewInstance.Object);
            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(manager => manager.CurrentStage).Returns(stage);
            stage.StageManager = stageManager.Object;

            var clock = new FixedFrameClock();
            var encoder = new NoOpEncoder();
            var outputDirectory = Path.Combine(tempRoot, "render");
            using var session = new OfflineCaptureSession(clock, outputDirectory, _ => encoder);
            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(manager => manager.Config).Returns(new ConfigData());
            var queued = new List<Action>();
            var context = new Mock<IGameContext>();
            context.SetupGet(game => game.OfflineCapture).Returns(session);
            context.SetupGet(game => game.ConfigManager).Returns(configManager.Object);
            context.SetupGet(game => game.StageManager).Returns(stageManager.Object);
            context
                .Setup(game => game.QueueMainThreadAction(It.IsAny<Action>()))
                .Callback<Action>(queued.Add);
            var api = new GameApiImplementation(context.Object);

            // start -> preview -> stop queued as FIFO siblings in one drain.
            var startTask = api.StartCaptureAsync();
            var previewTask = api.StartPreparedPreviewAsync();
            var stopTask = api.StopCaptureAsync();
            Assert.Equal(3, queued.Count);

            queued[0]();
            var start = await startTask;
            queued[1]();
            var preview = await previewTask;
            queued[2]();
            var stop = await stopTask;

            Assert.True(start.Success, start.Error);
            Assert.True(preview.Success, preview.Error);
            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);
            Assert.Equal("Playing", telemetry.PreparedPreviewState);
            // The preview inherited the still-active capture; the following
            // zero-frame stop is rejected instead of sealing an empty video.
            Assert.False(stop.Success);
            Assert.Contains("before the first frame", stop.Error!, StringComparison.Ordinal);
            Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task GetGameStateAsync_ShouldPublishCaptureStateIndependentOfStage()
    {
        var control = new FakeCaptureControl
        {
            Snapshot = new OfflineCaptureSnapshot(OfflineCaptureState.Capturing, 17)
        };
        var configManager = new Mock<IConfigManager>();
        configManager.SetupGet(manager => manager.Config).Returns(new ConfigData());
        var context = new Mock<IGameContext>();
        context.SetupGet(game => game.OfflineCapture).Returns(control);
        context.SetupGet(game => game.ConfigManager).Returns(configManager.Object);
        context.SetupGet(game => game.StageManager).Returns((IStageManager?)null);
        var api = new GameApiImplementation(context.Object);

        var state = await api.GetGameStateAsync();
        var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);

        Assert.Equal("Capturing", telemetry.CaptureState);
        Assert.Equal(17, telemetry.CapturedFrameCount);
    }

    [Fact]
    public async Task GetGameStateAsync_WhenRenderModeIsDisabled_ShouldPublishDisabledState()
    {
        var context = new Mock<IGameContext>();
        var api = new GameApiImplementation(context.Object);

        var state = await api.GetGameStateAsync();
        var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);

        Assert.Equal("Disabled", telemetry.CaptureState);
        Assert.Equal(0, telemetry.CapturedFrameCount);
    }

    private sealed class NoOpEncoder : IVideoFrameEncoder
    {
        public int FramesWritten { get; private set; }

        public void WriteFrame(Microsoft.Xna.Framework.Graphics.RenderTarget2D renderTarget) =>
            FramesWritten++;

        public Task FinalizeAsync(TimeSpan timeout, CancellationToken cancellationToken, IOfflineAudioTrack? audioTrack = null, long frameCount = 0) =>
            Task.CompletedTask;

        public void Abort()
        {
        }

        public void Dispose()
        {
        }
    }

    private static (Mock<IGameContext> Context, List<Action> Queued) CreateContext(
        FakeCaptureControl control,
        ConfigData config)
    {
        var configManager = new Mock<IConfigManager>();
        configManager.SetupGet(manager => manager.Config).Returns(config);
        var queued = new List<Action>();
        var context = new Mock<IGameContext>();
        context.SetupGet(game => game.OfflineCapture).Returns(control);
        context.SetupGet(game => game.ConfigManager).Returns(configManager.Object);
        context
            .Setup(game => game.QueueMainThreadAction(It.IsAny<Action>()))
            .Callback<Action>(queued.Add);
        return (context, queued);
    }

    private sealed class FakeCaptureControl : IOfflineCaptureControl
    {
        public bool Started { get; private set; }

        public int StopCalls { get; private set; }

        public OfflineCaptureSnapshot Snapshot { get; set; } =
            new(OfflineCaptureState.Ready, 0);

        public OfflineCaptureStartResult StartResult { get; init; } =
            new(true, null, "/render/capture.mp4", new OfflineCaptureSnapshot(OfflineCaptureState.Ready, 0));

        public OfflineCaptureSealResult StopResult { get; init; } =
            new(false, "not configured", null, new OfflineCaptureSnapshot(OfflineCaptureState.Ready, 0));

        public OfflineCaptureSnapshot GetSnapshot() => Snapshot;

        public OfflineCaptureStartResult StartCapture()
        {
            Started = true;
            Snapshot = StartResult.Snapshot;
            return StartResult;
        }

        public OfflineCaptureSealResult StopCapture()
        {
            StopCalls++;
            return StopResult;
        }
    }

    private sealed class FakeSeal : IOfflineCaptureSeal
    {
        public TaskCompletionSource<OfflineCaptureFinalizeResult> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls { get; private set; }

        public TimeSpan ReceivedTimeout { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public Task<OfflineCaptureFinalizeResult>? Gate { get; init; }

        public Task<OfflineCaptureFinalizeResult> FinalizeAsync(
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            Calls++;
            ReceivedTimeout = timeout;
            ReceivedToken = cancellationToken;
            Started.TrySetResult(new OfflineCaptureFinalizeResult(
                true,
                null,
                "/render/final.mp4",
                42));
            return Gate ?? Task.FromResult(
                new OfflineCaptureFinalizeResult(true, null, "/render/final.mp4", 42));
        }
    }
}
