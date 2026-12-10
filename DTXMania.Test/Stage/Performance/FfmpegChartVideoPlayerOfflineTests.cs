#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    /// <summary>
    /// HPA-1019 offline chart-video selection: the opt-in bounded wait, the
    /// per-generation startup signal, channel completion and active-generation
    /// failure routing. A fake decoder drives every timing/EOF/failure path, so
    /// no generated video fixture is needed (the real-chart BGA journey belongs
    /// to HPA-1020).
    /// </summary>
    [Trait("Category", "Unit")]
    public sealed class FfmpegChartVideoPlayerOfflineTests
    {
        private const int Width = 64;
        private const int Height = 48;
        private static readonly ChartVideoStream Stream = new(Width, Height, 100.0);

        [Fact]
        public async Task Update_WhenStartupFailsBeforePublication_ShouldReportOnceAndReturnNoFrame()
        {
            var reports = new List<string>();
            using var player = CreatePlayer(
                new FakeChartVideoDecoder
                {
                    Probe = (_, _) => throw new InvalidOperationException("probe exploded"),
                },
                reports.Add);

            player.Start("broken.avi");
            player.Update(0);

            var report = Assert.Single(reports);
            Assert.Contains("probe exploded", report, StringComparison.Ordinal);
            Assert.False(player.HasCurrentFrame);

            // The startup signal completes on the pre-publication failure path.
            Assert.True(player.GenerationStartupTask!.IsCompleted);
            Assert.False(await player.GenerationStartupTask);
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));

            // A later update must neither block nor duplicate the failure.
            var elapsed = Stopwatch.StartNew();
            player.Update(0);
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(2));
            Assert.Single(reports);
        }

        [Fact]
        public async Task Update_WhenStartupIsSlow_ShouldWaitAndPresentTheFirstFrame()
        {
            var reports = new List<string>();
            var probeGate = new TaskCompletionSource<ChartVideoStream?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var decoder = new FakeChartVideoDecoder
            {
                // Explicit gate instead of a producer delay: startup cannot
                // complete before the test releases it, so Update provably waits.
                Probe = async (_, cancellationToken) =>
                    await probeGate.Task.WaitAsync(cancellationToken),
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = CreatePlayer(decoder, reports.Add);

            player.Start("slow-start.avi");
            var update = Task.Run(() => player.Update(0));
            Assert.True(
                SpinWait.SpinUntil(() => update.Status == TaskStatus.Running, TimeSpan.FromSeconds(5)),
                "Update never started.");
            Assert.False(update.IsCompleted, "Update returned before startup completed.");
            probeGate.TrySetResult(Stream);
            await update.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(player.HasCurrentFrame);
            Assert.Equal(0, player.CurrentFrameTimestampMs);
            Assert.Empty(reports);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Empty(reports);
        }

        [Fact]
        public async Task Update_WhenDeliveryIsSlow_ShouldWaitForLookaheadInsteadOfSkipping()
        {
            var reports = new List<string>();
            var firstFrameWritten = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var lookaheadGate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    firstFrameWritten.TrySetResult(true);
                    // Explicit gate instead of a delivery delay: lookahead
                    // cannot arrive before the test releases it.
                    await lookaheadGate.Task.WaitAsync(cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = CreatePlayer(decoder, reports.Add);

            player.Start("slow-delivery.avi");
            await firstFrameWritten.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Frame 0 is due but the selector cannot know it is the newest
            // without lookahead. Offline mode waits for frame 100 instead of
            // presenting a catch-up NoFrame and skipping the generation.
            var update = Task.Run(() => player.Update(0));
            Assert.True(
                SpinWait.SpinUntil(() => update.Status == TaskStatus.Running, TimeSpan.FromSeconds(5)),
                "Update never started.");
            Assert.False(update.IsCompleted, "Update returned before lookahead arrived.");
            lookaheadGate.TrySetResult(true);
            await update.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(player.HasCurrentFrame);
            Assert.Equal(0, player.CurrentFrameTimestampMs);
            Assert.Empty(reports);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task Update_WhenQueueHasATimestampGap_ShouldShowStaticBackgroundThenRecover()
        {
            var reports = new List<string>();
            var writeLookahead = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    await writer.WriteAsync(Frame(300), cancellationToken);
                    await writeLookahead.Task.WaitAsync(cancellationToken);
                    await writer.WriteAsync(Frame(400), cancellationToken);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = CreatePlayer(decoder, reports.Add);

            player.Start("gap.avi");
            player.Update(100);
            Assert.True(player.HasCurrentFrame);
            Assert.Equal(100, player.CurrentFrameTimestampMs);

            // The next frame is 300 ms away: the existing selector holds only
            // within one interval, so the static background shows instead of an
            // indefinite hold of the stale frame.
            player.Update(250);
            Assert.False(player.HasCurrentFrame);

            // Once the next frame is due it recovers.
            writeLookahead.TrySetResult(true);
            player.Update(350);
            Assert.True(player.HasCurrentFrame);
            Assert.Equal(300, player.CurrentFrameTimestampMs);
            Assert.Empty(reports);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task Update_WhenChannelCompletesAtCleanEof_ShouldHoldOneIntervalThenShowNoFrame()
        {
            var reports = new List<string>();
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    // Clean EOF: the generation task completes the writer.
                },
            };
            using var player = CreatePlayer(decoder, reports.Add);

            player.Start("short-eof.avi");
            player.Update(0);
            Assert.True(player.HasCurrentFrame);

            // Within one frame interval the current frame is held.
            player.Update(50);
            Assert.True(player.HasCurrentFrame);
            Assert.Equal(0, player.CurrentFrameTimestampMs);

            // Short EOF: no more frames arrive, so past the tolerance the
            // selector falls back to NoFrame/static background instead of an
            // indefinite hold or a hang.
            player.Update(250);
            Assert.False(player.HasCurrentFrame);
            Assert.Empty(reports);

            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(await player.GenerationStartupTask!);
        }

        [Fact]
        public async Task Update_WhenDecoderFailsAfterPublication_ShouldReportOnceWithoutHanging()
        {
            var reports = new List<string>();
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await Task.Delay(50, cancellationToken);
                    throw new InvalidOperationException("decoder exploded");
                },
            };
            using var player = CreatePlayer(decoder, reports.Add);

            player.Start("failing-decoder.avi");
            player.Update(0);

            var report = Assert.Single(reports);
            Assert.Contains("decode failed", report, StringComparison.Ordinal);
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));

            // The channel completed with the decoder's error; a later update
            // neither hangs nor reports a second time.
            var elapsed = Stopwatch.StartNew();
            player.Update(200);
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(2));
            Assert.Single(reports);
        }

        [Fact]
        public async Task Start_WhenRetriggeredDuringStartup_ShouldNotReportTheRetiredGeneration()
        {
            var reports = new List<string>();
            var probeCalls = 0;
            var firstProbeEntered = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var decoder = new FakeChartVideoDecoder
            {
                Probe = async (_, cancellationToken) =>
                {
                    if (Interlocked.Increment(ref probeCalls) == 1)
                    {
                        // Retired before publication: only cancellation ends it.
                        firstProbeEntered.TrySetResult(true);
                        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    }

                    return Stream;
                },
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = CreatePlayer(decoder, reports.Add);

            player.Start("first.avi");
            var retiredTask = player.GenerationTask!;
            // Gate on the first worker actually entering the retired probe before
            // creating the replacement: whichever scheduled worker runs first,
            // the infinite probe branch is then guaranteed to belong to the
            // generation that Start("second.avi") retires.
            await firstProbeEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            player.Start("second.avi");

            await retiredTask.WaitAsync(TimeSpan.FromSeconds(10));

            player.Update(0);
            Assert.True(player.HasCurrentFrame);
            Assert.Equal(0, player.CurrentFrameTimestampMs);
            Assert.Empty(reports);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Empty(reports);
        }

        [Fact]
        public async Task ReportActiveFailure_WhenRetriggerRacesTheHandoff_ShouldSerializeBehindTheActiveCheck()
        {
            var reports = new List<string>();
            var decodeEntered = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var failFirstGeneration = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var decodeCalls = 0;
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, writer, cancellationToken) =>
                {
                    if (Interlocked.Increment(ref decodeCalls) == 1)
                    {
                        await writer.WriteAsync(Frame(0), cancellationToken);
                        decodeEntered.TrySetResult(true);
                        await failFirstGeneration.Task.WaitAsync(cancellationToken);
                        throw new InvalidOperationException("first generation exploded");
                    }

                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };

            var handoffEntered = new ManualResetEventSlim();
            var releaseHandoff = new ManualResetEventSlim();
            var handoffOwnedLock = false;
            var reporterOwnedLock = false;
            var gateCalls = 0;
            Action? gatedHandoff = null;
            Action<string>? captureReporter = null;
            using var player = new FfmpegChartVideoPlayer(
                work => Task.Run(work),
                surface: null,
                log: null,
                captureFailureReporter: message => captureReporter?.Invoke(message),
                decoder: decoder,
                failureHandoffGate: () => gatedHandoff?.Invoke());
            gatedHandoff = () =>
            {
                if (Interlocked.Exchange(ref gateCalls, 1) == 1)
                {
                    return;
                }

                // Recorded on the gated handoff thread itself: the critical
                // section must own the lock, not merely be observed as held by
                // some other thread.
                handoffOwnedLock = player.IsStateLockEnteredByCurrentThreadForTest();
                handoffEntered.Set();
                releaseHandoff.Wait(TimeSpan.FromSeconds(10));
            };
            captureReporter = message =>
            {
                // Recorded inside the actual reporter callback: the handoff
                // itself, not just the gate before it, must run under the lock.
                reporterOwnedLock = player.IsStateLockEnteredByCurrentThreadForTest();
                reports.Add(message);
            };

            player.Start("first.avi");
            await decodeEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Fail the active first generation: the player validates ownership
            // and then pauses inside the handoff critical section.
            failFirstGeneration.TrySetResult(true);
            Assert.True(
                handoffEntered.Wait(TimeSpan.FromSeconds(10)),
                "The failure handoff did not reach its critical section.");

            // The retrigger must not be able to retire the generation between
            // validation and handoff: the handoff owns the state lock and the
            // retrigger path's genuine non-blocking acquisition must fail.
            var retriggerAttempted = new ManualResetEventSlim();
            var retriggerContended = false;
            var retrigger = Task.Run(() =>
            {
                retriggerContended = player.IsStateLockHeldByAnotherThreadForTest();
                retriggerAttempted.Set();
                player.Start("second.avi");
            });
            Assert.True(retriggerAttempted.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(
                handoffOwnedLock,
                "The gated handoff thread must own the state lock so retirement cannot interleave.");
            Assert.True(
                retriggerContended,
                "The retrigger path's lock-acquisition attempt must fail while the handoff holds the lock.");
            Assert.False(
                retrigger.IsCompleted,
                "Start must not retire the generation while the handoff critical section is in progress.");

            releaseHandoff.Set();
            await retrigger.WaitAsync(TimeSpan.FromSeconds(10));

            // The validated active-generation failure was handed off before
            // retirement could replace the generation, and the reporter callback
            // itself ran under the ownership lock.
            Assert.True(
                reporterOwnedLock,
                "The capture-owner handoff must run under the ownership lock, not after it is released.");
            var report = Assert.Single(reports);
            Assert.Contains("decode failed", report, StringComparison.Ordinal);

            // The replacement generation is unaffected and decodes normally.
            player.Update(0);
            Assert.True(player.HasCurrentFrame);
            Assert.Equal(0, player.CurrentFrameTimestampMs);
            Assert.Single(reports);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task Stop_WhenGenerationIsDecoding_ShouldCancelWithoutReportingCaptureFailure()
        {
            var reports = new List<string>();
            var published = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, _, cancellationToken) =>
                {
                    published.TrySetResult(true);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = CreatePlayer(decoder, reports.Add);

            player.Start("cancel-me.avi");
            await published.Task.WaitAsync(TimeSpan.FromSeconds(10));

            player.Stop();

            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Empty(reports);
            Assert.Null(player.GenerationCts);
            Assert.Null(player.ActiveGeneration);
            Assert.False(player.HasCurrentFrame);
        }

        [Fact]
        public async Task Stop_BeforeStartupWorkRuns_ShouldCompleteStartupSignalWithoutReporting()
        {
            var reports = new List<string>();
            var scheduledWork = new List<Func<Task>>();
            using var player = new FfmpegChartVideoPlayer(
                work =>
                {
                    scheduledWork.Add(work);
                    return Task.CompletedTask;
                },
                surface: null,
                log: null,
                captureFailureReporter: reports.Add);

            player.Start("deferred.avi");
            var startup = player.GenerationStartupTask!;
            Assert.False(startup.IsCompleted);

            player.Stop();
            Assert.True(startup.IsCompleted);
            Assert.False(await startup);
            Assert.Empty(reports);

            var work = Assert.Single(scheduledWork);
            await work().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Empty(reports);
        }

        [Fact]
        public async Task Update_WhenTextureUploadFails_ShouldReportToCaptureOwnerOncePerGeneration()
        {
            var reports = new List<string>();
            var logs = new List<string>();
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    await writer.WriteAsync(Frame(200), cancellationToken);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = CreatePlayer(
                decoder,
                reports.Add,
                surface: new ThrowingVideoFrameSurface(),
                log: logs.Add);

            player.Start("texture-failure.avi");
            player.Update(0);
            Assert.False(player.HasCurrentFrame);

            player.Update(100);
            Assert.False(player.HasCurrentFrame);

            var report = Assert.Single(reports);
            Assert.Contains("texture upload failed", report, StringComparison.Ordinal);
            var log = Assert.Single(logs);
            Assert.Contains("texture upload failed", log, StringComparison.Ordinal);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task Update_WhenFrameWaitTimesOut_ShouldReportOnceAndStopBlocking()
        {
            var reports = new List<string>();
            var decoder = new FakeChartVideoDecoder
            {
                Decode = async (_, _, cancellationToken) =>
                {
                    // Published but never delivers a frame: the wait timeout is
                    // the only exit.
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = CreatePlayer(
                decoder,
                reports.Add,
                frameWaitTimeout: TimeSpan.FromMilliseconds(200));

            player.Start("stalled.avi");
            var elapsed = Stopwatch.StartNew();
            player.Update(0);
            elapsed.Stop();

            Assert.True(
                elapsed.Elapsed >= TimeSpan.FromMilliseconds(100),
                $"Update should have waited for the frame budget, took {elapsed.Elapsed}.");
            var report = Assert.Single(reports);
            Assert.Contains("timed out", report, StringComparison.Ordinal);

            // The failed generation is never waited on again.
            elapsed.Restart();
            player.Update(0);
            elapsed.Stop();
            Assert.True(
                elapsed.Elapsed < TimeSpan.FromSeconds(2),
                $"A failed wait should not block again, took {elapsed.Elapsed}.");
            Assert.Single(reports);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task Update_WhenStartupTimesOut_ShouldReportOnceAndAbandonTheWait()
        {
            var reports = new List<string>();
            var decoder = new FakeChartVideoDecoder
            {
                Probe = async (_, cancellationToken) =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return Stream;
                },
            };
            using var player = CreatePlayer(
                decoder,
                reports.Add,
                frameWaitTimeout: TimeSpan.FromMilliseconds(200));

            player.Start("stalled-startup.avi");
            var elapsed = Stopwatch.StartNew();
            player.Update(0);
            elapsed.Stop();

            Assert.True(
                elapsed.Elapsed >= TimeSpan.FromMilliseconds(100),
                $"Update should have waited for startup, took {elapsed.Elapsed}.");
            var report = Assert.Single(reports);
            Assert.Contains("startup wait timed out", report, StringComparison.Ordinal);
            Assert.False(player.HasCurrentFrame);

            elapsed.Restart();
            player.Update(0);
            elapsed.Stop();
            Assert.True(
                elapsed.Elapsed < TimeSpan.FromSeconds(2),
                $"The abandoned startup wait must not block again, took {elapsed.Elapsed}.");
            Assert.Single(reports);

            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task Update_InLiveMode_ShouldStayNonBlockingDuringSlowStartup()
        {
            // Startup stays gated until after the live assertions, so a slow
            // test thread can never let it finish before Update(0) runs.
            var probeGate = new TaskCompletionSource<ChartVideoStream?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var decoder = new FakeChartVideoDecoder
            {
                Probe = async (_, cancellationToken) =>
                    await probeGate.Task.WaitAsync(cancellationToken),
                Decode = async (_, writer, cancellationToken) =>
                {
                    await writer.WriteAsync(Frame(0), cancellationToken);
                    await writer.WriteAsync(Frame(100), cancellationToken);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                },
            };
            using var player = new FfmpegChartVideoPlayer(
                work => Task.Run(work),
                surface: null,
                log: null,
                decoder: decoder);

            player.Start("live.avi");
            var elapsed = Stopwatch.StartNew();
            player.Update(0);
            elapsed.Stop();

            // Live play keeps the original non-blocking fallback: no frame is
            // presented while startup is pending, and Update returns at once.
            Assert.True(
                elapsed.Elapsed < TimeSpan.FromMilliseconds(250),
                $"Live Update must not wait for startup, took {elapsed.Elapsed}.");
            Assert.False(player.HasCurrentFrame);

            probeGate.TrySetResult(Stream);
            player.Stop();
            await player.GenerationTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }

        private static FfmpegChartVideoPlayer CreatePlayer(
            FakeChartVideoDecoder decoder,
            Action<string> reportCaptureFailure,
            IVideoFrameSurface? surface = null,
            Action<string>? log = null,
            TimeSpan? frameWaitTimeout = null)
        {
            return new FfmpegChartVideoPlayer(
                work => Task.Run(work),
                surface,
                log,
                reportCaptureFailure,
                frameWaitTimeout,
                decoder);
        }

        private static VideoFrame Frame(double timestampMs) =>
            new(timestampMs, new byte[Width * Height * 4]);

        private sealed class FakeChartVideoDecoder : IChartVideoDecoder
        {
            public Func<string, CancellationToken, Task<ChartVideoStream?>> Probe { get; init; } =
                (_, _) => Task.FromResult<ChartVideoStream?>(Stream);

            public Func<ChartVideoStream, ChannelWriter<VideoFrame>, CancellationToken, Task> Decode
            {
                get;
                init;
            } = (_, _, _) => Task.CompletedTask;

            public Task<ChartVideoStream?> ProbeAsync(
                string videoFilePath,
                CancellationToken cancellationToken) =>
                Probe(videoFilePath, cancellationToken);

            public Task DecodeAsync(
                string videoFilePath,
                ChartVideoStream stream,
                ChannelWriter<VideoFrame> frames,
                CancellationToken cancellationToken) =>
                Decode(stream, frames, cancellationToken);
        }

        private sealed class ThrowingVideoFrameSurface : IVideoFrameSurface
        {
            public Texture2D? Texture => null;

            public void Present(byte[] rgba, int width, int height) =>
                throw new InvalidOperationException("Simulated texture upload failure");

            public void Reset()
            {
            }

            public void Dispose()
            {
            }
        }
    }
}
