using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Offline;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Test.Offline;

[Trait("Category", "Unit")]
public sealed class OfflineCaptureSessionTests : IDisposable
{
    private readonly string _outputDirectory = Path.Combine(
        Path.GetTempPath(),
        "hpa1019-session-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void StartCapture_WhenReady_ShouldCreateEncoderAndPublishCapturing()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);

        var start = session.StartCapture();

        Assert.True(start.Success, start.Error);
        Assert.NotNull(start.OutputPath);
        Assert.Equal(encoder.CreatedPath, start.OutputPath);
        Assert.EndsWith(".mp4", start.OutputPath, StringComparison.Ordinal);
        Assert.StartsWith(Path.GetFullPath(_outputDirectory), start.OutputPath, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);
        Assert.Equal(0, session.GetSnapshot().CapturedFrameCount);
    }

    [Fact]
    public void StartCapture_WhenAlreadyCapturing_ShouldRejectSecondCapture()
    {
        var clock = new FixedFrameClock();
        var session = CreateSession(clock, new FakeEncoder());
        Assert.True(session.StartCapture().Success);

        var second = session.StartCapture();

        Assert.False(second.Success);
        Assert.Contains("already in progress", second.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);
    }

    [Fact]
    public void StartCapture_WhenMultipleFailuresArePending_ShouldKeepTheFirstCause()
    {
        var encoder = new FakeEncoder();
        using var session = CreateSession(new FixedFrameClock(), encoder);
        Assert.True(session.StartCapture().Success);
        session.ReportFatalFailure("first failure");
        session.ReportFatalFailure("later failure");

        var retry = session.StartCapture();

        Assert.False(retry.Success);
        Assert.Equal(OfflineCaptureState.Failed, retry.Snapshot.State);
        Assert.Contains("first failure", retry.Error, StringComparison.Ordinal);
        Assert.Equal("first failure", session.StopCapture().Error);
        Assert.True(encoder.Aborted);
        Assert.True(encoder.Disposed);
    }

    [Fact]
    public void CaptureFrame_WhenStartupFramesPrecededStart_ShouldUseCaptureRelativeIndex()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);

        // Render 321 normal (non-captured) frames before the capture starts.
        for (var i = 0; i < 321; i++)
        {
            Assert.True(clock.BeginUpdate());
            Assert.True(clock.CompleteDraw());
        }

        Assert.True(session.StartCapture().Success);
        for (var i = 0; i < 5; i++)
        {
            CompletePair(clock, session);
        }

        Assert.Equal(5, encoder.FramesWritten);
        Assert.Equal(5, session.GetSnapshot().CapturedFrameCount);
        var stop = session.StopCapture();
        Assert.True(stop.Success, stop.Error);
        Assert.Equal(5, stop.Snapshot.CapturedFrameCount);
    }

    [Fact]
    public void StopCapture_BeforeFirstFrame_ShouldRejectAndKeepCaptureActive()
    {
        var clock = new FixedFrameClock();
        var session = CreateSession(clock, new FakeEncoder());
        Assert.True(session.StartCapture().Success);

        var stop = session.StopCapture();

        Assert.False(stop.Success);
        Assert.Contains("before the first frame", stop.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);

        // The rejected zero-frame stop must not poison the still-active capture.
        CompletePair(clock, session);
        Assert.Equal(1, session.GetSnapshot().CapturedFrameCount);
    }

    [Fact]
    public async Task StopCapture_WhenFramesCaptured_ShouldSealExactCountAndFinalizeToDone()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);

        for (var i = 0; i < 3; i++)
        {
            CompletePair(clock, session);
        }

        var stop = session.StopCapture();

        Assert.True(stop.Success, stop.Error);
        Assert.Equal(3, stop.Snapshot.CapturedFrameCount);
        Assert.Equal(OfflineCaptureState.Finalizing, session.GetSnapshot().State);
        Assert.NotNull(stop.Capture);

        // A draw sneaking in while Finalizing must not reach the encoder.
        CompletePair(clock, session);
        Assert.Equal(3, encoder.FramesWritten);

        var finalize = await stop.Capture!.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.True(finalize.Success, finalize.Error);
        Assert.Equal(encoder.CreatedPath, finalize.OutputPath);
        Assert.Equal(3, finalize.FrameCount);
        Assert.Equal(3, encoder.FinalizeFrameCount);
        Assert.Equal(OfflineCaptureState.Done, session.GetSnapshot().State);
        Assert.Equal(3, session.GetSnapshot().CapturedFrameCount);

        // Captured frames are not appended after sealing, even if a draw sneaks in.
        CompletePair(clock, session);
        Assert.Equal(3, encoder.FramesWritten);
        Assert.Equal(3, session.GetSnapshot().CapturedFrameCount);
    }

    [Fact]
    public async Task StopCapture_WhenSealLoggerThrows_ShouldStillReturnTheSeal()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder, new ThrowingSealLogger());
        Assert.True(session.StartCapture().Success);
        CompletePair(clock, session);

        var stop = session.StopCapture();

        Assert.True(stop.Success, stop.Error);
        Assert.NotNull(stop.Capture);
        Assert.Equal(OfflineCaptureState.Finalizing, session.GetSnapshot().State);

        var finalize = await stop.Capture!.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.True(finalize.Success, finalize.Error);
    }

    [Fact]
    public void CaptureFrame_WhenDrawFailsAfterReadback_ShouldNotPublishOrSealTheFrame()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);

        // The frame reached the encoder (readback/write succeeded) but the rest of
        // the Draw failed, so the commit never runs.
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);
        Assert.Equal(0, session.GetSnapshot().CapturedFrameCount);
        Assert.Equal(1, encoder.FramesWritten);

        // Stop must refuse to seal a frame whose Update/Draw pair never completed.
        var stop = session.StopCapture();

        Assert.False(stop.Success);
        Assert.Contains("never completed its Draw", stop.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.Equal(0, session.GetSnapshot().CapturedFrameCount);
        Assert.True(encoder.Aborted);
    }

    [Fact]
    public void CaptureFrame_WhenPreviousFrameIsUncommitted_ShouldFailBeforeWritingAgain()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        using var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        Assert.True(clock.BeginUpdate());

        session.CaptureFrame(null!);
        session.CaptureFrame(null!);

        Assert.Equal(1, encoder.FramesWritten);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.True(encoder.Aborted);
        session.CommitCapturedFrame();
        Assert.Equal(0, session.GetSnapshot().CapturedFrameCount);
        Assert.False(session.StopCapture().Success);
    }

    [Fact]
    public void CaptureFrame_WhenFrameIndexIsSkipped_ShouldFailCapture()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);

        // Frame 0 completed without being captured (simulated skipped capture).
        Assert.True(clock.BeginUpdate());
        Assert.True(clock.CompleteDraw());

        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);

        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.True(encoder.Aborted);
        Assert.Equal(0, session.GetSnapshot().CapturedFrameCount);

        var stop = session.StopCapture();
        Assert.False(stop.Success);
        Assert.Contains("expected captured frame 0", stop.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptureFrame_WhenEncoderThrows_ShouldFailCaptureAndPreserveCount()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder { WriteException = new InvalidOperationException("pipe closed") };
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);

        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);

        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.True(encoder.Aborted);
        Assert.Equal(0, session.GetSnapshot().CapturedFrameCount);

        var stop = session.StopCapture();
        Assert.False(stop.Success);
        Assert.Contains("pipe closed", stop.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void StartCapture_WhenEncoderCannotStart_ShouldConsumeSingleAttempt()
    {
        var clock = new FixedFrameClock();
        var session = new OfflineCaptureSession(
            clock,
            _outputDirectory,
            _ => throw new InvalidOperationException("ffmpeg missing"));

        var start = session.StartCapture();

        Assert.False(start.Success);
        Assert.Contains("ffmpeg missing", start.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);

        var retry = session.StartCapture();
        Assert.False(retry.Success);
        Assert.Contains("single capture attempt", retry.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void StopCapture_WhenNotStarted_ShouldRejectWithLifecycleError()
    {
        var session = CreateSession(new FixedFrameClock(), new FakeEncoder());

        var stop = session.StopCapture();

        Assert.False(stop.Success);
        Assert.Contains("startCapture", stop.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Ready, session.GetSnapshot().State);
    }

    [Fact]
    public async Task StopCapture_AfterSeal_ShouldRejectDuplicateStops()
    {
        var clock = new FixedFrameClock();
        var session = CreateSession(clock, new FakeEncoder());
        Assert.True(session.StartCapture().Success);
        CompletePair(clock, session);

        var first = session.StopCapture();
        Assert.True(first.Success, first.Error);

        var duplicate = session.StopCapture();
        Assert.False(duplicate.Success);
        Assert.Contains("already finalizing", duplicate.Error, StringComparison.Ordinal);

        Assert.NotNull(first.Capture);
        await first.Capture!.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);

        var afterDone = session.StopCapture();
        Assert.False(afterDone.Success);
        Assert.Contains("already completed", afterDone.Error, StringComparison.Ordinal);

        var restart = session.StartCapture();
        Assert.False(restart.Success);
        Assert.Contains("single capture", restart.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FinalizeFailure_ShouldReportRootCauseAndFailSession()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder { FinalizeException = new InvalidOperationException("encoder died") };
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        CompletePair(clock, session);
        var stop = session.StopCapture();
        Assert.True(stop.Success, stop.Error);
        Assert.NotNull(stop.Capture);

        var finalize = await stop.Capture!.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.False(finalize.Success);
        Assert.Contains("encoder died", finalize.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);

        var stopAgain = session.StopCapture();
        Assert.False(stopAgain.Success);
        Assert.Contains("encoder died", stopAgain.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FinalizeAsync_SecondCall_ShouldRejectDuplicateFinalization()
    {
        var clock = new FixedFrameClock();
        var session = CreateSession(clock, new FakeEncoder());
        Assert.True(session.StartCapture().Success);
        CompletePair(clock, session);
        var seal = session.StopCapture();
        Assert.NotNull(seal.Capture);

        var first = await seal.Capture!.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        var second = await seal.Capture.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.True(first.Success, first.Error);
        Assert.False(second.Success);
        Assert.Contains("already finalizing", second.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void StartCapture_WhenFailureIsReportedBeforeTheLockIsAcquired_ShouldIgnoreItAndStart()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        OfflineCaptureSession? session = null;
        session = new OfflineCaptureSession(
            clock,
            _outputDirectory,
            outputPath =>
            {
                encoder.CreatedPath = outputPath;
                return encoder;
            },
            startupRaceGate: () => session!.ReportFatalFailure("preview decoder failed"));

        // The render update already drained an empty queue and a worker reported a
        // pre-capture failure in the window before start acquired the lock. No
        // capture exists yet, so the failure must not consume the single attempt.
        var start = session.StartCapture();

        Assert.True(start.Success, start.Error);
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);
        Assert.NotEqual(string.Empty, encoder.CreatedPath);
        session.Dispose();
    }

    [Fact]
    public void StopCapture_WhenQueuedFailureFailsIt_ShouldNotHoldTheSealingLockDuringAbort()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        CompletePair(clock, session);
        session.ReportFatalFailure("chip decode failed");

        var reporterReturnedDuringAbort = false;
        encoder.AbortHook = () =>
        {
            // The encoder abort runs on the stop thread after the Failed
            // transition. A reporter must be able to take the sealing lock
            // immediately; if cleanup ran under the lock it would block here
            // until the join times out.
            var reporter = new Thread(() => session.ReportFatalFailure("late failure"))
            {
                IsBackground = true
            };
            reporter.Start();
            reporterReturnedDuringAbort = reporter.Join(TimeSpan.FromSeconds(5));
        };

        var stop = session.StopCapture();

        Assert.False(stop.Success);
        Assert.Contains("chip decode failed", stop.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.True(encoder.Aborted);
        Assert.True(
            reporterReturnedDuringAbort,
            "The encoder abort ran while the sealing lock was held.");
    }

    [Fact]
    public void Dispose_WhenCapturing_ShouldAbortAndDisposeTheEncoder()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);

        session.Dispose();

        Assert.True(encoder.Aborted);
        Assert.True(encoder.Disposed);
    }

    [Fact]
    public async Task Dispose_WhenFinalizing_ShouldLeaveEncoderDisposalToTheSeal()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        CompletePair(clock, session);
        var stop = session.StopCapture();
        Assert.True(stop.Success, stop.Error);
        Assert.NotNull(stop.Capture);

        session.Dispose();

        // The sealed capture still owns the encoder; only its finalization
        // may dispose it.
        Assert.False(encoder.Disposed);
        var finalize = await stop.Capture!.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.True(finalize.Success, finalize.Error);
        Assert.True(encoder.Disposed);
    }

    public void Dispose()
    {
        if (Directory.Exists(_outputDirectory))
        {
            Directory.Delete(_outputDirectory, recursive: true);
        }
    }

    private OfflineCaptureSession CreateSession(
        FixedFrameClock clock,
        FakeEncoder encoder,
        ILogger? logger = null)
    {
        return new OfflineCaptureSession(
            clock,
            _outputDirectory,
            outputPath =>
            {
                encoder.CreatedPath = outputPath;
                return encoder;
            },
            logger);
    }

    private sealed class ThrowingSealLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).Contains(
                    "Offline capture sealed",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("seal log failed");
            }
        }
    }

    private static void CompletePair(FixedFrameClock clock, OfflineCaptureSession session)
    {
        if (!clock.BeginUpdate())
        {
            // Recover pairing after an intentional missing-draw test.
            throw new InvalidOperationException("Clock pairing was already broken.");
        }

        session.CaptureFrame(null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());
    }

    private sealed class FakeEncoder : IVideoFrameEncoder
    {
        public string CreatedPath { get; set; } = string.Empty;

        public int FramesWritten { get; private set; }

        public long FinalizeFrameCount { get; private set; }

        public bool Aborted { get; private set; }

        public bool Disposed { get; private set; }

        public Exception? WriteException { get; init; }

        public Exception? FinalizeException { get; init; }

        public Action? AbortHook { get; set; }

        public void WriteFrame(RenderTarget2D renderTarget)
        {
            if (WriteException != null)
            {
                throw WriteException;
            }

            FramesWritten++;
        }

        public Task FinalizeAsync(TimeSpan timeout, CancellationToken cancellationToken, IOfflineAudioTrack? audioTrack = null, long frameCount = 0)
        {
            FinalizeFrameCount = frameCount;
            return FinalizeException is null
                ? Task.CompletedTask
                : Task.FromException(FinalizeException);
        }

        public void Abort()
        {
            Aborted = true;
            AbortHook?.Invoke();
        }

        public void Dispose() => Disposed = true;
    }
}
