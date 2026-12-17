using System.Diagnostics;
using System.Text.Json;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Telemetry;
using DTXMania.VideoRecorder.Diagnostics;
using DTXMania.VideoRecorder.Workflow;

namespace DTXMania.VideoRecorder.Tests.Workflow;

[CollectionDefinition("Workflow Timing Tests", DisableParallelization = true)]
[Collection("Workflow Timing Tests")]
public sealed class RecordWorkflowTests
{
    [Fact]
    public async Task RunAsync_HappyJourney_ShouldFollowReadinessOrderAndOwnCleanup()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var capture = new FakeCapture(game.Events);
        var chartPath = Path.Combine(Path.GetTempPath(), "chart.dtx");
        var options = FastOptions(game.Events);
        var workflow = new RecordWorkflow(
            game,
            capture,
            chartPath,
            CreateStartOptions(),
            options);

        var outputPath = await workflow.RunAsync(CancellationToken.None);

        Assert.Equal("capture-output.mp4", outputPath);
        Assert.Equal(1, game.PrepareCount);
        Assert.Equal(
            new[]
            {
                "start",
                "wait-startup",
                "state:Title",
                "key:Enter:00:00:00.0500000",
                "state:SongSelect",
                "prepare",
                "screenshot",
                "capture:start",
                "start-preview",
                "state:SongSelect",
                "activate",
                "state:SongTransition",
                "state:Performance",
                "state:Result",
                "screenshot",
                "capture:hold",
                "capture:stop:True",
                "dispose",
                "capture:dispose"
            },
            game.Events);
        Assert.Equal(1, capture.DisposeCallCount);
    }

    [Fact]
    public async Task RunAsync_SongSelectLead_ShouldHoldStillThenPlayPreviewBeforeActivating()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Snapshot("SongSelect", "\"selectedSongTitle\":\"indexed chart\",\"capturedFrameCount\":12"),
            Snapshot("SongSelect", "\"selectedSongTitle\":\"indexed chart\",\"capturedFrameCount\":30"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var capture = new FakeCapture(game.Events);
        var options = FastOptions(game.Events) with { SongSelectLeadFrames = 30 };
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            options);

        await workflow.RunAsync(CancellationToken.None);

        var captureStart = game.Events.IndexOf("capture:start");
        var startPreview = game.Events.IndexOf("start-preview");
        var activate = game.Events.IndexOf("activate");
        Assert.True(captureStart >= 0 && startPreview > captureStart && activate > startPreview);
        // Two still lead polls before the preview starts.
        Assert.Equal(2, game.Events.Skip(captureStart).Take(startPreview - captureStart).Count(e => e == "state:SongSelect"));
    }

    [Fact]
    public async Task RunAsync_ReportedPreviewLength_ShouldWaitUntilHalfASecondBeforeItsEnd()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            PreviewAt(0),
            PreviewAt(11500),
            PreviewAt(11520),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var capture = new FakeCapture(game.Events);
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with { PlayWholePreview = true });

        await workflow.RunAsync(CancellationToken.None);

        // 11.5 s is past the ten-second floor but short of 0.5 s before the
        // end of the 12.016 s file; 11.52 s is past it.
        var startPreview = game.Events.IndexOf("start-preview");
        var activate = game.Events.IndexOf("activate");
        Assert.Equal(3, game.Events.Skip(startPreview).Take(activate - startPreview).Count(e => e == "state:SongSelect"));
        // One poll-interval pause before each progress wait (0 -> 11.5 s -> 11.52 s),
        // so a fast render cannot spin probes back to back.
        Assert.Equal(2, game.Events.Skip(startPreview).Take(activate - startPreview).Count(e => e.StartsWith("delay:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RunAsync_WholePreviewThatKeepsAdvancing_ShouldOutlastTheStageTimeout()
    {
        // A slow render: the preview keeps advancing, and the whole pass takes
        // longer than one stage timeout of wall time.
        var states = new List<GameStateSnapshot> { Title(), SongSelect("indexed chart") };
        for (var elapsed = 0; elapsed <= 12500; elapsed += 500)
            states.Add(PreviewAt(elapsed));
        states.AddRange(new[] { Transition(), Performance(), Result("indexed chart") });
        var game = new FakeGame(states.ToArray()) { PreviewProbeDelay = TimeSpan.FromMilliseconds(40) };
        var stageTimeout = TimeSpan.FromMilliseconds(250);
        var workflow = new RecordWorkflow(
            game,
            new FakeCapture(game.Events),
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                PlayWholePreview = true,
                StageTimeout = stageTimeout
            });

        var clock = Stopwatch.StartNew();
        await workflow.RunAsync(CancellationToken.None);

        // 26 delayed preview probes take about a second, four stage timeouts.
        Assert.True(clock.Elapsed > stageTimeout * 2, $"The preview phase took only {clock.Elapsed}.");
        Assert.Contains("activate", game.Events);
    }

    [Fact]
    public async Task RunAsync_WholePreviewThatStalls_ShouldTimeOutBeforeActivating()
    {
        // The preview keeps playing but its elapsed time stops at 4 s.
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            PreviewAt(0),
            PreviewAt(4000))
        { RepeatLastState = true };
        var workflow = new RecordWorkflow(
            game,
            new FakeCapture(game.Events),
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                PlayWholePreview = true,
                StageTimeout = TimeSpan.FromMilliseconds(250)
            });

        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(250), $"Timed out after only {clock.Elapsed}.");
        Assert.True(game.Events.Count(e => e == "state:SongSelect") > 4, "The stalled preview was not polled while playing.");
        Assert.DoesNotContain("activate", game.Events);
    }

    private static GameStateSnapshot PreviewAt(double elapsedMs) =>
        Snapshot("SongSelect", $"\"selectedSongTitle\":\"indexed chart\",\"preparedPreviewState\":\"Playing\",\"preparedPreviewElapsedMs\":{elapsedMs},\"preparedPreviewDurationMs\":12016");

    [Fact]
    public async Task RunAsync_WaitForPreparedPreviewImage_ShouldHoldTheScreenshotAndCaptureUntilItLoads()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Snapshot("SongSelect", "\"selectedSongTitle\":\"indexed chart\",\"selectedPreviewImageReady\":false"),
            Snapshot("SongSelect", "\"selectedSongTitle\":\"indexed chart\",\"selectedPreviewImageReady\":false"),
            Snapshot("SongSelect", "\"selectedSongTitle\":\"indexed chart\",\"selectedPreviewImageReady\":true"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var workflow = new RecordWorkflow(
            game,
            new FakeCapture(game.Events),
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with { WaitForPreparedPreviewImage = true });

        await workflow.RunAsync(CancellationToken.None);

        var prepare = game.Events.IndexOf("prepare");
        var screenshot = game.Events.IndexOf("screenshot");
        Assert.Equal(3, game.Events.Skip(prepare).Take(screenshot - prepare).Count(e => e == "state:SongSelect"));
        Assert.True(game.Events.IndexOf("capture:start") > screenshot);
    }

    [Fact]
    public async Task RunAsync_LivePreview_ShouldKeepTheTenSecondTarget()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Snapshot("SongSelect", "\"selectedSongTitle\":\"indexed chart\",\"preparedPreviewState\":\"Playing\",\"preparedPreviewElapsedMs\":10500,\"preparedPreviewDurationMs\":12016"),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var workflow = new RecordWorkflow(
            game,
            new FakeCapture(game.Events),
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        await workflow.RunAsync(CancellationToken.None);

        // OBS keeps its ten-second preview even when the file is longer.
        var startPreview = game.Events.IndexOf("start-preview");
        var activate = game.Events.IndexOf("activate");
        Assert.Equal(1, game.Events.Skip(startPreview).Take(activate - startPreview).Count(e => e == "state:SongSelect"));
    }

    [Theory]
    [InlineData(2000, 10000)]
    [InlineData(12016, 11516)]
    [InlineData(10300, 10000)]
    [InlineData(0, 10000)]
    public void PreviewTargetMs_WholePreview_ShouldStopHalfASecondBeforeTheEndAndCoverTenSeconds(double durationMs, double expectedMs)
    {
        var state = Snapshot("SongSelect", $"\"preparedPreviewDurationMs\":{durationMs}");

        Assert.Equal(expectedMs, RecordWorkflow.PreviewTargetMs(state, wholePreview: true));
        Assert.Equal(10000, RecordWorkflow.PreviewTargetMs(state, wholePreview: false));
    }

    [Fact]
    public async Task RunAsync_ShouldWaitForPopulatedSongSelectBeforePreparing()
    {
        var game = new FakeGame(
            Title(),
            SongSelect(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        await workflow.RunAsync(CancellationToken.None);

        Assert.Equal(
            new string?[] { null, "indexed chart" },
            game.ObservedSongSelectTitles.Take(2));
        Assert.Equal(1, game.PrepareCount);
        Assert.Equal("indexed chart", game.PrepareSelectedSongTitle);
    }

    [Fact]
    public async Task RunAsync_PrepareFailure_ShouldFailOnceBeforeCaptureAndDispose()
    {
        var failure = new InvalidOperationException("prepare failed");
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"))
        {
            PrepareException = failure
        };
        var capture = new FakeCapture(game.Events);
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Same(failure, exception);
        Assert.Equal(1, game.PrepareCount);
        Assert.DoesNotContain("capture:start", game.Events);
        Assert.DoesNotContain("capture:stop:False", game.Events);
        Assert.Contains("dispose", game.Events);
        Assert.Equal(1, capture.DisposeCallCount);
        Assert.Contains("capture:dispose", game.Events);
    }

    [Fact]
    public async Task RunAsync_PreviewTimeout_ShouldConsumeNearMissesAndStopOwnedCapture()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(state: "Playing", elapsedMs: 9_999),
            Preview(state: "Prepared", elapsedMs: 10_000));
        var capture = new FakeCapture(game.Events);
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                StageTimeout = TimeSpan.FromMilliseconds(250)
            });

        await Assert.ThrowsAsync<TimeoutException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Equal(3, game.Events.Count(e => e == "state:SongSelect"));
        Assert.Contains("capture:start", game.Events);
        Assert.Contains("start-preview", game.Events);
        Assert.DoesNotContain("activate", game.Events);
        Assert.Equal(1, capture.StopCallCount);
        Assert.Contains("capture:stop:False", game.Events);
        Assert.Contains("dispose", game.Events);
        Assert.Equal(1, capture.DisposeCallCount);
    }

    [Fact]
    public async Task RunAsync_MissedTransitionWithValidLaterStages_ShouldSucceedWithoutFabricatingTransition()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "missed-transition");
            var game = new FakeGame(
                Title(),
                SongSelect("indexed chart"),
                Preview(),
                Performance(),
                Result("indexed chart"));
            var capture = new FakeCapture(game.Events);
            var workflow = new RecordWorkflow(
                game,
                capture,
                "chart.dtx",
                CreateStartOptions(),
                FastOptions(game.Events),
                diagnostics);

            var outputPath = await workflow.RunAsync(CancellationToken.None);

            Assert.Equal("capture-output.mp4", outputPath);
            Assert.Contains("activate", game.Events);
            Assert.Contains("state:Result", game.Events);
            Assert.Equal(1, capture.StopCallCount);
            Assert.Contains("capture:stop:True", game.Events);
            Assert.Equal(1, capture.DisposeCallCount);

            await diagnostics.WriteAsync(game.StandardOutput, game.StandardError);
            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(
                    Path.Combine(diagnostics.DiagnosticsDirectory, "run.json")));
            var steps = document.RootElement
                .GetProperty("steps")
                .EnumerateArray()
                .Select(step => step.GetProperty("name").GetString())
                .ToArray();
            // The missed SongTransition is never fabricated; the observed
            // Performance and Result carry the journey instead.
            Assert.DoesNotContain("SongTransition", steps);
            Assert.Contains("PerformanceReady", steps);
            Assert.Contains("ResultCompleted", steps);
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task RunAsync_MissedTransitionAndPerformanceWithValidResult_ShouldSucceed()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Result("indexed chart"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        var outputPath = await workflow.RunAsync(CancellationToken.None);

        Assert.Equal("capture-output.mp4", outputPath);
        Assert.Equal(1, capture.StopCallCount);
    }

    [Fact]
    public async Task RunAsync_BackwardStageAfterActivation_ShouldFailAndStopOwnedCapture()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            SongSelect("indexed chart"),
            SongSelect("indexed chart"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                StageTimeout = TimeSpan.FromMilliseconds(25)
            });

        await Assert.ThrowsAsync<TimeoutException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("activate", game.Events);
        Assert.DoesNotContain("state:Result", game.Events);
        Assert.Equal(1, capture.StopCallCount);
        Assert.Contains("capture:stop:False", capture.Events);
        Assert.Equal(1, capture.DisposeCallCount);
    }

    [Fact]
    public async Task RunAsync_CompletedResultForWrongChart_ShouldFailFastWithoutAccepting()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("another chart"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                PerformanceTimeout = TimeSpan.FromMinutes(1)
            });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("another chart", exception.Message, StringComparison.Ordinal);
        Assert.Contains("indexed chart", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, capture.StopCallCount);
        Assert.Contains("capture:stop:False", capture.Events);
    }

    [Fact]
    public async Task RunAsync_PrepareRetitlesSelection_ShouldAcceptPreparedChartResult()
    {
        // Song Select shows song A while the requested chart B is prepared:
        // prepare projects B's selection (the prepared preview carries B's
        // title), the game correctly plays B, and the Result for B must be
        // accepted. The pre-prepare title must not reject B's Result.
        var game = new FakeGame(
            Title(),
            SongSelect("song A"),
            Preview("song B"),
            Transition(),
            Performance(),
            Result("song B"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart-b.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        var outputPath = await workflow.RunAsync(CancellationToken.None);

        Assert.Equal("capture-output.mp4", outputPath);
        Assert.Equal(1, capture.StopCallCount);
        Assert.Contains("capture:stop:True", capture.Events);
    }

    [Fact]
    public async Task RunAsync_PrepareRetitlesSelection_ShouldRejectUnrelatedChartResult()
    {
        // After preparing B, a cleared Result for a genuinely unrelated
        // chart C must still fail, naming both the observed and the
        // prepared chart.
        var game = new FakeGame(
            Title(),
            SongSelect("song A"),
            Preview("song B"),
            Transition(),
            Performance(),
            Result("song C"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart-b.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("song C", exception.Message, StringComparison.Ordinal);
        Assert.Contains("song B", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, capture.StopCallCount);
        Assert.Contains("capture:stop:False", capture.Events);
    }

    [Fact]
    public async Task RunAsync_BlankResultBeforePerformance_ShouldNotShortcutToResult()
    {
        // A blank display title proves nothing about chart identity: the
        // direct-to-Result shortcut must not accept it. The journey reaches
        // the valid Result through the owned Performance instead.
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "blank-result-shortcut");
            var game = new FakeGame(
                Title(),
                SongSelect("indexed chart"),
                Preview(),
                Result(null),
                Performance(),
                Result("indexed chart"));
            var capture = new FakeCapture(game.Events);
            var workflow = new RecordWorkflow(
                game,
                capture,
                "chart.dtx",
                CreateStartOptions(),
                FastOptions(game.Events),
                diagnostics);

            var outputPath = await workflow.RunAsync(CancellationToken.None);

            Assert.Equal("capture-output.mp4", outputPath);
            await diagnostics.WriteAsync(game.StandardOutput, game.StandardError);
            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(
                    Path.Combine(diagnostics.DiagnosticsDirectory, "run.json")));
            var steps = document.RootElement
                .GetProperty("steps")
                .EnumerateArray()
                .Select(step => step.GetProperty("name").GetString())
                .ToArray();
            Assert.Contains("PerformanceReady", steps);
            Assert.Contains("ResultCompleted", steps);
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task RunAsync_PreviewFailed_ShouldFailFastBeforeActivation()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(state: "Failed", elapsedMs: 0));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                StageTimeout = TimeSpan.FromMinutes(1)
            });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("preview", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("activate", game.Events);
        // The capture was already started before preview, so the owned
        // capture is still released on the failure path.
        Assert.Equal(1, capture.StopCallCount);
        Assert.Contains("capture:stop:False", capture.Events);
        Assert.Contains("dispose", game.Events);
    }

    [Fact]
    public async Task RunAsync_TransientProbeFailures_ShouldRetryUntilHealthyState()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"))
        {
            TransientProbeFailures = 2
        };
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        var outputPath = await workflow.RunAsync(CancellationToken.None);

        Assert.Equal("capture-output.mp4", outputPath);
        Assert.Equal(0, game.TransientProbeFailuresRemaining);
    }

    [Fact]
    public async Task RunAsync_CaptureFailed_ShouldFailFastDuringPreview()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(captureState: "Failed"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                StageTimeout = TimeSpan.FromMinutes(1)
            });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("capture", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("activate", game.Events);
        // The capture was already started before preview, so the owned
        // capture is still released on the failure path.
        Assert.Equal(1, capture.StopCallCount);
    }

    [Fact]
    public async Task AutomationGameRecordingControl_DisposeAsync_ShouldBeIdempotent()
    {
        var game = new AutomationGameRecordingControl(12345, "api-key");

        await game.DisposeAsync();
        await game.DisposeAsync();
    }

    [Fact]
    public async Task RunAsync_CaptureStartFailure_ShouldNotStopWithoutOwnership()
    {
        var game = new FakeGame(Title(), SongSelect("indexed chart"),
            new GameStateSnapshot());
        var capture = new FakeCapture { StartException = new InvalidOperationException("start failed") };
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("capture:start", capture.Events);
        Assert.Equal(0, capture.StopCallCount);
        Assert.Contains("dispose", game.Events);
    }

    [Fact]
    public async Task RunAsync_CancellationAfterStart_ShouldStopOwnedCaptureAndDisposeGame()
    {
        using var cancellation = new CancellationTokenSource();
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"))
        {
            CancelAt = "start-preview",
            Cancellation = cancellation
        };
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => workflow.RunAsync(cancellation.Token));

        Assert.Contains("capture:stop:False", capture.Events);
        Assert.Contains("dispose", game.Events);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 0)]
    public async Task RunAsync_InvalidPerformanceReadiness_ShouldFailFast(
        bool autoPlay,
        int totalNotes)
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(autoPlay, totalNotes));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                StageTimeout = TimeSpan.FromMilliseconds(25)
            });

        // A ready snapshot that violates the journey contract is rejected,
        // not waited through: it can never clear into the valid Result.
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("journey contract", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("capture:stop:False", capture.Events);
        Assert.Contains("dispose", game.Events);
    }

    [Fact]
    public async Task RunAsync_InvalidPerformanceFollowedByValidResult_ShouldFailFast()
    {
        // The invalid ready Performance must be rejected even when a
        // cleared Result follows it: without the rejection the workflow
        // would ignore the bad Performance and accept the later Result.
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(autoPlay: false),
            Result("indexed chart"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("journey contract", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("capture:stop:False", capture.Events);
        Assert.Contains("dispose", game.Events);
    }

    [Fact]
    public async Task RunAsync_IncompleteResult_ShouldStopOwnedCapture()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Snapshot(
                "Result",
                "\"stageCompleted\":true,\"clearFlag\":false,\"completionReason\":\"SongComplete\",\"totalNotes\":3,\"totalJudgements\":2"));
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                PerformanceTimeout = TimeSpan.FromMilliseconds(25)
            });

        await Assert.ThrowsAsync<TimeoutException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("capture:stop:False", capture.Events);
    }

    [Fact]
    public async Task RunAsync_EmptyResultScreenshot_ShouldFailButRetainStopEvidence()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "result-screenshot-failure");
            var game = new FakeGame(
                Title(),
                SongSelect("indexed chart"),
                Preview(),
                Transition(),
                Performance(),
                Result("indexed chart"))
            {
                ResultScreenshot = string.Empty
            };
            var capture = new FakeCapture(game.Events);
            var workflow = new RecordWorkflow(
                game,
                capture,
                "chart.dtx",
                CreateStartOptions(),
                FastOptions(game.Events),
                diagnostics);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => workflow.RunAsync(CancellationToken.None));

            Assert.Equal(2, game.ScreenshotCallCount);
            Assert.Contains("state:Result", game.Events);
            Assert.Equal(1, capture.StopCallCount);
            Assert.Contains("capture:stop:False", game.Events);
            Assert.Contains("dispose", game.Events);
            Assert.Equal(1, capture.DisposeCallCount);

            await diagnostics.WriteAsync(game.StandardOutput, game.StandardError);

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(
                    Path.Combine(diagnostics.DiagnosticsDirectory, "run.json")));
            var root = document.RootElement;
            Assert.Equal("Failed", root.GetProperty("status").GetString());
            // A failed journey never stops owned capture successfully, so no
            // raw path is recorded.
            Assert.False(root.TryGetProperty("rawOutputPath", out _));
            // The completed-Result screenshot never happened, but the prepared
            // Song Select evidence was still persisted.
            Assert.True(File.Exists(
                Path.Combine(diagnostics.DiagnosticsDirectory, "prepared-song-select.png")));
            Assert.False(File.Exists(
                Path.Combine(diagnostics.DiagnosticsDirectory, "completed-result.png")));
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task RunAsync_HoldAndSealEvidence_ShouldReachDiagnostics()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "hold-seal-evidence");
            var game = new FakeGame(
                Title(),
                SongSelect("indexed chart"),
                Preview(),
                Transition(),
                Performance(),
                Result("indexed chart"));
            var capture = new FakeCapture(game.Events)
            {
                BackendName = "offline",
                HoldEvidence = new CaptureHoldEvidence(100, 400, 412),
                StopEvidence = new CaptureStopEvidence("capture-output.mp4", 512)
            };
            var workflow = new RecordWorkflow(
                game,
                capture,
                "chart.dtx",
                CreateStartOptions(),
                FastOptions(game.Events),
                diagnostics);

            await workflow.RunAsync(CancellationToken.None);
            diagnostics.MarkCompleted();
            await diagnostics.WriteAsync(game.StandardOutput, game.StandardError);

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(
                    Path.Combine(diagnostics.DiagnosticsDirectory, "run.json")));
            var root = document.RootElement;
            Assert.Equal("Completed", root.GetProperty("status").GetString());
            Assert.Equal("offline", root.GetProperty("captureBackend").GetString());
            var hold = root.GetProperty("hold");
            Assert.Equal(100, hold.GetProperty("baselineFrameCount").GetInt64());
            Assert.Equal(400, hold.GetProperty("targetFrameCount").GetInt64());
            Assert.Equal(412, hold.GetProperty("observedFrameCount").GetInt64());
            Assert.Equal(12, hold.GetProperty("overshoot").GetInt64());
            Assert.Equal(512, root.GetProperty("sealedFrameCount").GetInt64());
            Assert.EndsWith(
                "capture-output.mp4",
                root.GetProperty("rawOutputPath").GetString(),
                StringComparison.Ordinal);
            foreach (var name in new[] { "prepared-song-select.png", "completed-result.png" })
            {
                var png = await File.ReadAllBytesAsync(
                    Path.Combine(diagnostics.DiagnosticsDirectory, name));
                Assert.Equal(
                    Convert.FromBase64String("c2NyZWVuc2hvdA=="),
                    png);
            }
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task RunAsync_StopFailureAfterSuccessfulJourney_ShouldDisposeSurfaceAndRecordStopFailure()
    {
        var output = CreateTemporaryDirectory();
        try
        {
            var diagnostics = new RecorderDiagnostics(output, "stop-failure");
            var stopFailure = new InvalidOperationException("stop failed");
            var game = new FakeGame(
                Title(),
                SongSelect("indexed chart"),
                Preview(),
                Transition(),
                Performance(),
                Result("indexed chart"));
            var capture = new FakeCapture(game.Events)
            {
                StopException = stopFailure
            };
            var workflow = new RecordWorkflow(
                game,
                capture,
                "chart.dtx",
                CreateStartOptions(),
                FastOptions(game.Events),
                diagnostics);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => workflow.RunAsync(CancellationToken.None));

            Assert.Same(stopFailure, exception);
            Assert.Equal(1, capture.StopCallCount);
            Assert.Contains("capture:stop:True", game.Events);
            Assert.Contains("dispose", game.Events);
            Assert.Equal(1, capture.DisposeCallCount);

            await diagnostics.WriteAsync(game.StandardOutput, game.StandardError);

            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(
                    Path.Combine(diagnostics.DiagnosticsDirectory, "run.json")));
            Assert.Equal("Failed", document.RootElement.GetProperty("status").GetString());
            // A throwing StopAsync(true) is a stop failure, not an abort:
            // the finally must not retry the (no-op) abort stop and record
            // CaptureStopAborted over it.
            var stepNames = document.RootElement.GetProperty("steps")
                .EnumerateArray()
                .Select(step => step.GetProperty("name").GetString())
                .ToArray();
            Assert.Contains("CaptureStopFailed", stepNames);
            Assert.DoesNotContain("CaptureStopAborted", stepNames);
        }
        finally
        {
            DeleteDirectory(output);
        }
    }

    [Fact]
    public async Task RunAsync_PrimaryFailureAndStopFailure_ShouldPreservePrimaryFailure()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Performance());
        var capture = new FakeCapture(game.Events)
        {
            StopException = new InvalidOperationException("stop failed")
        };
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events) with
            {
                StageTimeout = TimeSpan.FromMilliseconds(250)
            });

        await Assert.ThrowsAsync<TimeoutException>(
            () => workflow.RunAsync(CancellationToken.None));

        Assert.Contains("activate", game.Events);
        Assert.Equal(1, capture.StopCallCount);
        Assert.Contains("capture:stop:False", game.Events);
        Assert.Contains("dispose", game.Events);
        Assert.Equal(1, capture.DisposeCallCount);
    }

    [Fact]
    public async Task RunAsync_CancellationDuringPerformance_ShouldStopOwnedCapture()
    {
        using var cancellation = new CancellationTokenSource();
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"))
        {
            CancelAt = "Performance",
            Cancellation = cancellation
        };
        var capture = new FakeCapture();
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => workflow.RunAsync(cancellation.Token));

        Assert.Contains("capture:stop:False", capture.Events);
    }

    [Fact]
    public async Task RunAsync_CancellationDuringResultHold_ShouldStopOwnedCaptureWithoutInput()
    {
        using var cancellation = new CancellationTokenSource();
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var capture = new FakeCapture();
        var options = FastOptions(game.Events);
        capture.HoldBehavior = _ =>
        {
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
            return Task.FromResult<CaptureHoldEvidence?>(new CaptureHoldEvidence(0, 0, 0));
        };
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            options);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => workflow.RunAsync(cancellation.Token));

        // Enter is expected during Title (before Result); cancellation during the
        // Result hold must not emit any further key input.
        var resultIndex = game.Events.IndexOf("state:Result");
        Assert.True(resultIndex >= 0, "Expected to reach the Result stage before cancellation.");
        Assert.Contains(
            game.Events.Take(resultIndex),
            e => e.StartsWith("key:Enter", StringComparison.Ordinal));
        Assert.DoesNotContain(
            game.Events.Skip(resultIndex + 1),
            e => e.StartsWith("key:", StringComparison.Ordinal));
        Assert.Contains("capture:stop:False", capture.Events);
    }

    [Fact]
    public async Task RunAsync_NullHoldEvidence_ShouldSkipHoldRecordButStillStop()
    {
        var game = new FakeGame(
            Title(),
            SongSelect("indexed chart"),
            Preview(),
            Transition(),
            Performance(),
            Result("indexed chart"));
        var capture = new FakeCapture
        {
            HoldEvidence = null,
            StopEvidence = new CaptureStopEvidence("capture-output.mp4", null)
        };
        var workflow = new RecordWorkflow(
            game,
            capture,
            "chart.dtx",
            CreateStartOptions(),
            FastOptions(game.Events));

        var outputPath = await workflow.RunAsync(CancellationToken.None);

        Assert.Equal("capture-output.mp4", outputPath);
        Assert.Equal(1, capture.HoldCallCount);
    }

    private static RecordWorkflowOptions FastOptions(List<string> events) =>
        new()
        {
            SetupTimeout = TimeSpan.FromSeconds(1),
            StageTimeout = TimeSpan.FromSeconds(1),
            PerformanceTimeout = TimeSpan.FromSeconds(1),
            ExternalIoTimeout = TimeSpan.FromSeconds(1),
            CaptureHoldTimeout = TimeSpan.FromSeconds(1),
            PollInterval = TimeSpan.FromMilliseconds(1),
            DelayAsync = (delay, _) =>
            {
                events.Add($"delay:{delay}");
                return Task.CompletedTask;
            }
        };

    private static GameProcessStartOptions CreateStartOptions() =>
        new(
            Directory.GetCurrentDirectory(),
            GameLaunchTarget.Project("DTXMania.Game/DTXMania.Game.Windows.csproj"),
            Path.GetTempPath(),
            "launch-token");

    private static GameStateSnapshot Title() => Snapshot("Title");

    private static GameStateSnapshot SongSelect(string? title) =>
        Snapshot("SongSelect", $"\"selectedSongTitle\":{JsonSerializer.Serialize(title)}");

    private static GameStateSnapshot SongSelect() => Snapshot("SongSelect");

    // Real Song Select telemetry always carries the projected selection title,
    // so the fake preview does too: the workflow takes the expected selection
    // from this snapshot.
    private static GameStateSnapshot Preview(
        string? title = "indexed chart",
        string state = "Playing",
        double elapsedMs = 10_000,
        string? captureState = null) =>
        Snapshot(
            "SongSelect",
            $"\"selectedSongTitle\":{JsonSerializer.Serialize(title)},"
            + $"\"preparedPreviewState\":{JsonSerializer.Serialize(state)},"
            + $"\"preparedPreviewElapsedMs\":{elapsedMs}"
            + (captureState is null
                ? string.Empty
                : $",\"captureState\":{JsonSerializer.Serialize(captureState)}"));

    private static GameStateSnapshot Transition() => Snapshot("SongTransition");

    private static GameStateSnapshot Performance(bool autoPlay = true, int totalNotes = 3) =>
        Snapshot(
            "Performance",
            $"\"performanceReady\":true,\"autoPlayEnabled\":{autoPlay.ToString().ToLowerInvariant()},\"totalNotes\":{totalNotes}");

    private static GameStateSnapshot Result(string? title) =>
        Snapshot(
            "Result",
            $"\"selectedSongTitle\":{JsonSerializer.Serialize(title)},"
            + "\"stageCompleted\":true,\"clearFlag\":true,\"completionReason\":\"SongComplete\",\"totalNotes\":3,\"totalJudgements\":3");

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
            "dtx-video-recorder-workflow-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    private sealed class FakeGame : IGameRecordingControl
    {
        private readonly Queue<GameStateSnapshot> _states;
        public FakeGame(params GameStateSnapshot[] states) => _states = new(states);
        public List<string> Events { get; } = new();
        public List<string?> ObservedSongSelectTitles { get; } = new();
        public int PrepareCount { get; private set; }
        public string? PrepareSelectedSongTitle { get; private set; }
        public Exception? PrepareException { get; init; }
        public string? ResultScreenshot { get; init; } = "c2NyZWVuc2hvdA==";
        public int ScreenshotCallCount { get; private set; }
        private string? LastSelectedSongTitle { get; set; }
        public string? CancelAt { get; init; }
        public CancellationTokenSource? Cancellation { get; init; }
        public int TransientProbeFailures { get; init; }
        /// <summary>Wall-clock delay before answering a playing-preview probe (a slow render).</summary>
        public TimeSpan PreviewProbeDelay { get; init; }
        /// <summary>Keeps answering the last state once the queue runs out.</summary>
        public bool RepeatLastState { get; init; }
        private GameStateSnapshot? _lastState;
        public int TransientProbeFailuresRemaining { get; private set; } = -1;
        public string StandardOutput => "stdout";
        public string StandardError => "stderr";

        public void Start(GameProcessStartOptions options) => Events.Add("start");

        public Task WaitForStartupAsync(TimeSpan timeout, CancellationToken token)
        {
            Events.Add("wait-startup");
            return Task.CompletedTask;
        }

        public Task<GameStateSnapshot> GetGameStateAsync(CancellationToken token)
        {
            if (TransientProbeFailuresRemaining < 0)
                TransientProbeFailuresRemaining = TransientProbeFailures;
            if (TransientProbeFailuresRemaining > 0)
            {
                TransientProbeFailuresRemaining--;
                throw new InvalidOperationException("transient probe failure");
            }
            var state = _states.Count > 0
                ? _states.Dequeue()
                : RepeatLastState && _lastState != null ? _lastState : new GameStateSnapshot();
            _lastState = state;
            Events.Add($"state:{state.StageType}");
            LastSelectedSongTitle = state.SelectedSongTitle;
            if (string.Equals(state.StageType, "SongSelect", StringComparison.Ordinal))
                ObservedSongSelectTitles.Add(state.SelectedSongTitle);
            if (CancelAt == state.StageType)
                Cancellation?.Cancel();
            if (PreviewProbeDelay > TimeSpan.Zero
                && string.Equals(state.PreparedPreviewState, "Playing", StringComparison.Ordinal))
            {
                return Task.Delay(PreviewProbeDelay, token).ContinueWith(_ => state, token);
            }
            return Task.FromResult(state);
        }

        public Task SendKeyAsync(string key, TimeSpan hold, CancellationToken token)
        {
            Events.Add($"key:{key}:{hold}");
            return Task.CompletedTask;
        }

        public Task PrepareVideoChartAsync(string chartPath, CancellationToken token)
        {
            PrepareCount++;
            PrepareSelectedSongTitle = LastSelectedSongTitle;
            Events.Add("prepare");
            if (PrepareException is not null)
                throw PrepareException;
            return Task.CompletedTask;
        }

        public Task<string?> TakeScreenshotBase64Async(CancellationToken token)
        {
            Events.Add("screenshot");
            ScreenshotCallCount++;
            return Task.FromResult<string?>(
                ScreenshotCallCount == 1 ? "c2NyZWVuc2hvdA==" : ResultScreenshot);
        }

        public Task StartPreparedPreviewAsync(CancellationToken token)
        {
            Events.Add("start-preview");
            CancelIfRequested();
            return Task.CompletedTask;
        }

        public Task ActivatePreparedChartAsync(CancellationToken token)
        {
            Events.Add("activate");
            return Task.CompletedTask;
        }

        public Task<CaptureStartResult> StartCaptureAsync(CancellationToken token) =>
            throw new NotImplementedException("FakeGame never starts capture directly; use FakeCapture.");

        public Task<CaptureStopResult> StopCaptureAsync(CancellationToken token) =>
            throw new NotImplementedException("FakeGame never stops capture directly; use FakeCapture.");

        public ValueTask DisposeAsync()
        {
            Events.Add("dispose");
            return ValueTask.CompletedTask;
        }

        private void CancelIfRequested()
        {
            if (CancelAt == "start-preview")
                Cancellation?.Cancel();
        }
    }

    private sealed class FakeCapture : ICaptureSession
    {
        public FakeCapture(List<string>? events = null)
        {
            Events = events ?? new List<string>();
        }

        public List<string> Events { get; }
        public string BackendName { get; init; } = "fake";
        public Exception? StartException { get; init; }
        public CaptureHoldEvidence? HoldEvidence { get; init; } =
            new CaptureHoldEvidence(0, 0, 0);
        public Func<CancellationToken, Task<CaptureHoldEvidence?>>? HoldBehavior { get; set; }
        public CaptureStopEvidence? StopEvidence { get; init; } =
            new CaptureStopEvidence("capture-output.mp4", null);
        public Exception? StopException { get; init; }
        public int HoldCallCount { get; private set; }
        public int StopCallCount { get; private set; }
        public int DisposeCallCount { get; private set; }
        private bool _started;

        public Task StartAsync(CancellationToken token)
        {
            Events.Add("capture:start");
            if (StartException is not null)
                throw StartException;
            _started = true;
            return Task.CompletedTask;
        }

        public async Task<CaptureHoldEvidence?> HoldResultAsync(CancellationToken token)
        {
            Events.Add("capture:hold");
            HoldCallCount++;
            if (HoldBehavior is not null)
                return await HoldBehavior(token).ConfigureAwait(false);
            return HoldEvidence;
        }

        public Task<CaptureStopEvidence?> StopAsync(bool journeySucceeded)
        {
            if (!_started)
                return Task.FromResult<CaptureStopEvidence?>(null);

            _started = false;
            StopCallCount++;
            Events.Add($"capture:stop:{journeySucceeded}");
            if (StopException is not null)
                throw StopException;
            return Task.FromResult(journeySucceeded ? StopEvidence : null);
        }

        public void ThrowIfFailed(GameStateSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (string.Equals(snapshot.CaptureState, "Failed", StringComparison.Ordinal))
                throw new InvalidOperationException("Fake capture entered the Failed state.");
        }

        public ValueTask DisposeAsync()
        {
            DisposeCallCount++;
            Events.Add("capture:dispose");
            return ValueTask.CompletedTask;
        }
    }
}
