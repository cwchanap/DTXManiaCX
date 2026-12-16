using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Stage;
using Xunit;

namespace DTXMania.Test.Stage
{
    /// <summary>
    /// Isolated tests for the stage-local background work scope (HPA-799 Task 1).
    /// These drive the scope directly via Drain, without a BaseStage lifecycle.
    /// </summary>
    [Trait("Category", "Unit")]
    public class StageBackgroundWorkScopeTests
    {
        #region Helpers

        private static void SpinUntilTrue(Func<bool> condition, string message)
        {
            Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)), message);
        }

        /// <summary>
        /// Run completion enqueues behind the same lock that guards the queue, so
        /// tests await a deterministic enqueue by observing the pending item count.
        /// Read-only probe; never mutates the queue.
        /// </summary>
        private static int PendingQueueCount(StageBackgroundWorkScope scope)
        {
            var field = typeof(StageBackgroundWorkScope).GetField("_queue", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            var queue = Assert.IsAssignableFrom<ICollection>(field!.GetValue(scope));
            return queue.Count;
        }

        #endregion

        #region Token and Retire lifecycle

        [Fact]
        public void Retire_ShouldCancelToken()
        {
            var scope = new StageBackgroundWorkScope();

            Assert.False(scope.Token.IsCancellationRequested);

            scope.Retire();

            Assert.True(scope.Token.IsCancellationRequested);
        }

        [Fact]
        public void Retire_ShouldBeIdempotentAndDropQueuedResultExactlyOnce()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var dropped = new List<int>();
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            scope.Run<int>(
                _ => { gate.Task.Wait(TimeSpan.FromSeconds(5)); return 5; },
                applied.Add,
                onDropped: dropped.Add);
            gate.SetResult(true);
            SpinUntilTrue(() => PendingQueueCount(scope) == 1, "result was not enqueued");

            scope.Retire();
            scope.Retire();

            Assert.Equal(new[] { 5 }, dropped);
            Assert.Empty(applied);
        }

        [Fact]
        public void Retire_ShouldContinueDroppingWhenOneCleanupCallbackThrows()
        {
            var scope = new StageBackgroundWorkScope();
            var dropped = new List<string>();
            var gateA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var gateB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            scope.Run<string>(
                _ => { gateA.Task.Wait(TimeSpan.FromSeconds(5)); return "a"; },
                _ => { },
                onDropped: _ => throw new InvalidOperationException("cleanup a failed"));
            scope.Run<string>(
                _ => { gateB.Task.Wait(TimeSpan.FromSeconds(5)); return "b"; },
                _ => { },
                onDropped: dropped.Add);
            gateA.SetResult(true);
            gateB.SetResult(true);
            SpinUntilTrue(() => PendingQueueCount(scope) == 2, "results were not enqueued");

            var ex = Record.Exception(() => scope.Retire());

            Assert.Null(ex);
            Assert.Equal(new[] { "b" }, dropped);
        }

        [Fact]
        public void Drain_AfterRetire_ShouldNotApplyAnything()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var report = scope.Latest<int>(applied.Add);
            report(1);
            scope.Retire();

            scope.Drain();

            Assert.Empty(applied);
        }

        #endregion

        #region Post — FIFO terminal callbacks

        [Fact]
        public void Post_ShouldApplyInFifoOrderOnDrain()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            scope.Post(() => applied.Add(1));
            scope.Post(() => applied.Add(2));
            scope.Post(() => applied.Add(3));

            scope.Drain();

            Assert.Equal(new[] { 1, 2, 3 }, applied);
            Assert.Equal(0, PendingQueueCount(scope));
        }

        [Fact]
        public void Drain_ShouldApplyAtMost64ActionsPerCall()
        {
            // The 64-callback frame budget is a design contract, so the test pins the
            // literal rather than deriving it from the implementation constant: a
            // budget change must consciously update this test.
            const int budget = 64;
            var scope = new StageBackgroundWorkScope();
            var applied = 0;
            for (var i = 0; i < budget + 6; i++)
            {
                scope.Post(() => applied++);
            }

            scope.Drain();

            Assert.Equal(budget, applied);
            Assert.Equal(6, PendingQueueCount(scope));

            scope.Drain();

            Assert.Equal(budget + 6, applied);
            Assert.Equal(0, PendingQueueCount(scope));
        }

        [Fact]
        public void Post_AfterRetire_ShouldNotApply()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            scope.Retire();

            scope.Post(() => applied.Add(1));
            scope.Drain();

            Assert.Empty(applied);
        }

        #endregion

        #region Latest — coalesced progress

        [Fact]
        public void Latest_TenThousandReports_ShouldCoalesceToOneQueuedApplyOfNewest()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var report = scope.Latest<int>(applied.Add);

            for (var i = 0; i < 10000; i++)
            {
                report(i);
            }

            Assert.Equal(1, PendingQueueCount(scope));

            scope.Drain();

            Assert.Single(applied);
            Assert.Equal(9999, applied[0]);
        }

        [Fact]
        public void Latest_ShouldQueueFreshApplyAfterEachDrain()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var report = scope.Latest<int>(applied.Add);

            report(1);
            scope.Drain();
            report(2);
            scope.Drain();

            Assert.Equal(new[] { 1, 2 }, applied);
        }

        [Fact]
        public void Latest_SupersededPendingValue_ShouldDropExactlyOnce()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var dropped = new List<int>();
            var report = scope.Latest<int>(applied.Add, dropped.Add);

            report(1);
            report(2);

            Assert.Equal(new[] { 1 }, dropped);
            Assert.Empty(applied);

            scope.Drain();

            Assert.Equal(new[] { 2 }, applied);
            Assert.Equal(new[] { 1 }, dropped);
        }

        [Fact]
        public void Latest_QueuedPendingValue_ShouldDropSynchronouslyOnRetire()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var dropped = new List<int>();
            var report = scope.Latest<int>(applied.Add, dropped.Add);

            report(7);

            scope.Retire();

            Assert.Equal(new[] { 7 }, dropped);

            scope.Drain();

            Assert.Empty(applied);
        }

        [Fact]
        public void Latest_AfterRetire_ShouldDropReportsDirectly()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var dropped = new List<int>();
            var report = scope.Latest<int>(applied.Add, dropped.Add);
            scope.Retire();

            report(3);

            Assert.Equal(new[] { 3 }, dropped);
            scope.Drain();
            Assert.Empty(applied);
        }

        #endregion

        #region Run — worker results

        [Fact]
        public void Run_Success_ShouldApplyResultOnDrainThreadOnly()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            var applyThreads = new List<int>();
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            scope.Run<int>(
                _ => { gate.Task.Wait(TimeSpan.FromSeconds(5)); return 42; },
                v =>
                {
                    applied.Add(v);
                    applyThreads.Add(Thread.CurrentThread.ManagedThreadId);
                });

            Assert.Empty(applied);
            gate.SetResult(true);
            SpinUntilTrue(() => PendingQueueCount(scope) == 1, "result was not enqueued");
            Assert.Empty(applied);

            scope.Drain();

            Assert.Equal(new[] { 42 }, applied);
            Assert.Equal(Thread.CurrentThread.ManagedThreadId, applyThreads[0]);
        }

        [Fact]
        public void Run_Fault_ShouldQueueErrorFifoAfterEarlierSuccess()
        {
            var scope = new StageBackgroundWorkScope();
            var events = new List<string>();
            var gate1 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate2 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            scope.Run<int>(
                _ => { gate1.Task.Wait(TimeSpan.FromSeconds(5)); return 1; },
                v => events.Add($"ok:{v}"));
            scope.Run<int>(
                _ => { gate2.Task.Wait(TimeSpan.FromSeconds(5)); throw new InvalidOperationException("boom"); },
                v => events.Add($"ok:{v}"),
                ex => events.Add($"err:{ex.Message}"));

            gate1.SetResult(true);
            SpinUntilTrue(() => PendingQueueCount(scope) == 1, "success result was not enqueued");
            gate2.SetResult(true);
            SpinUntilTrue(() => PendingQueueCount(scope) == 2, "error result was not enqueued");

            scope.Drain();

            Assert.Equal(new[] { "ok:1", "err:boom" }, events);
        }

        [Fact]
        public async Task Run_Canceled_ShouldObserveCancellationWithoutQueueingErrorOrSuccess()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<int>();
            Exception? error = null;
            var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);

            var task = scope.Run<int>(
                token =>
                {
                    started.SetResult(token);
                    SpinWait.SpinUntil(() => token.IsCancellationRequested, TimeSpan.FromSeconds(5));
                    throw new OperationCanceledException(token);
                },
                applied.Add,
                ex => error = ex);

            var workerToken = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scope.Retire();
            Assert.True(workerToken.IsCancellationRequested);
            // The returned task completes only after Run observes the cancellation,
            // so awaiting it (not a worker-side signal) orders Drain deterministically.
            await task.WaitAsync(TimeSpan.FromSeconds(5));

            scope.Drain();

            Assert.Null(error);
            Assert.Empty(applied);
            Assert.Equal(0, PendingQueueCount(scope));
        }

        [Fact]
        public void Run_QueuedResultBeforeRetire_ShouldDropSynchronouslyWithoutSubsequentDrain()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            var dropped = new List<string>();
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            scope.Run<string>(
                _ => { gate.Task.Wait(TimeSpan.FromSeconds(5)); return "payload"; },
                applied.Add,
                onDropped: dropped.Add);
            gate.SetResult(true);
            SpinUntilTrue(() => PendingQueueCount(scope) == 1, "result was not enqueued");

            scope.Retire();

            Assert.Equal(new[] { "payload" }, dropped);
            scope.Drain();
            Assert.Empty(applied);
        }

        [Fact]
        public async Task Run_ResultCompletingAfterRetire_ShouldDropExactlyOnce()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            // The direct drop runs on the worker thread: use a thread-safe
            // collection — seeing an unsynchronized List<T>.Count would not prove
            // the callback finished or safely publish its contents.
            var dropped = new ConcurrentQueue<string>();
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var task = scope.Run<string>(
                    _ => { gate.Task.Wait(TimeSpan.FromSeconds(5)); return "late"; },
                    applied.Add,
                    onDropped: dropped.Enqueue);

                scope.Retire();
                gate.SetResult(true);
                // The worker task completes only after the post-retire drop ran, so
                // awaiting it observes the dropped payload without a separate signal.
                Assert.Equal("late", await task.WaitAsync(TimeSpan.FromSeconds(5)));

                Assert.Equal(new[] { "late" }, dropped);
                Assert.Empty(applied);
                scope.Drain();
                Assert.Empty(applied);
                Assert.Single(dropped);
            }
            finally
            {
                gate.TrySetResult(true);
            }
        }

        [Fact]
        public async Task Run_ShouldCompleteTheReturnedTaskWithTheResult()
        {
            // The worker task returned by Run completes when the work completes,
            // carrying the produced result, so an owner can observe completion
            // deterministically instead of polling the queue.
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();

            var task = scope.Run<string>(_ => "payload", applied.Add);

            Assert.Equal("payload", await task.WaitAsync(TimeSpan.FromSeconds(5)));
            scope.Drain();
            Assert.Equal(new[] { "payload" }, applied);
        }

        [Fact]
        public async Task Run_ResultCompletingAfterRetire_ShouldCompleteTheReturnedTaskWithTheResult()
        {
            // A result landing after retirement takes the drop-direct path: the
            // returned task still completes with the result (the observable
            // terminal of the stale operation), and the drop callback still runs
            // exactly once.
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            var dropped = new ConcurrentQueue<string>();
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var task = scope.Run<string>(
                    _ => { gate.Task.Wait(TimeSpan.FromSeconds(5)); return "late"; },
                    applied.Add,
                    onDropped: dropped.Enqueue);

                scope.Retire();
                gate.SetResult(true);
                Assert.Equal("late", await task.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(new[] { "late" }, dropped);
                scope.Drain();
                Assert.Empty(applied);
            }
            finally
            {
                gate.TrySetResult(true);
            }
        }

        [Fact]
        public async Task Run_Canceled_ShouldCompleteTheReturnedTaskWithDefault()
        {
            // Cancellation queues nothing and completes the returned task with the
            // default result — the task is the silent cancellation's only observable
            // terminal.
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);

            var task = scope.Run<string>(
                token =>
                {
                    started.SetResult(token);
                    SpinWait.SpinUntil(() => token.IsCancellationRequested, TimeSpan.FromSeconds(5));
                    throw new OperationCanceledException(token);
                },
                applied.Add);

            var workerToken = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scope.Retire();
            Assert.True(workerToken.IsCancellationRequested);
            Assert.Null(await task.WaitAsync(TimeSpan.FromSeconds(5)));
            scope.Drain();
            Assert.Empty(applied);
        }

        [Fact]
        public async Task Run_Fault_ShouldCompleteTheReturnedTaskWithDefault()
        {
            // A faulted work queues the error callback and completes the returned
            // task with the default result; the task itself never faults.
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            Exception? error = null;

            var task = scope.Run<string>(
                _ => throw new InvalidOperationException("boom"),
                applied.Add,
                ex => error = ex);

            Assert.Null(await task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Null(task.Exception);
            scope.Drain();
            Assert.NotNull(error);
            Assert.Contains("boom", error!.Message);
            Assert.Empty(applied);
        }

        [Fact]
        public void Run_LateResultCleanupThrows_ShouldIsolateDirectDropFailure()
        {
            // Regression (HPA-799 review): a result completing after retirement is
            // dropped directly inside EnqueueSuccess on the worker thread, outside
            // the worker's try/catch, on a discarded Task.Run task. A throwing
            // cleanup must be isolated per-item exactly like Retire's drops —
            // otherwise the exception faults the discarded task, which is then
            // never observed. EnqueueSuccess is the sole escape path for that
            // exception, so the isolation contract is pinned by invoking it on a
            // retired scope directly.
            var scope = new StageBackgroundWorkScope();
            scope.Retire();

            var method = typeof(StageBackgroundWorkScope).GetMethod(
                "EnqueueSuccess", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(method);
            var enqueueSuccess = method!.MakeGenericMethod(typeof(string));

            var ex = Record.Exception(() => enqueueSuccess.Invoke(
                scope,
                new object?[]
                {
                    "late",
                    (Action<string>)(_ => throw new InvalidOperationException("success must not run")),
                    (Action<string>)(_ => throw new InvalidOperationException("cleanup failure"))
                }));

            Assert.Null(ex);
        }

        [Fact]
        public void Run_AfterRetire_ShouldNotStartWork()
        {
            var scope = new StageBackgroundWorkScope();
            var ran = false;
            scope.Retire();

            scope.Run<int>(
                _ => { ran = true; return 1; },
                _ => { });

            Assert.False(ran);
            Assert.Equal(0, PendingQueueCount(scope));
        }

        [Fact]
        public async Task ConcurrentEnqueueAndRetire_ShouldDropEachResultExactlyOnce()
        {
            var scope = new StageBackgroundWorkScope();
            const int count = 512;
            var applied = new int[count];
            var dropped = new int[count];
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var workers = new Task[count];
                for (var i = 0; i < count; i++)
                {
                    var index = i;
                    workers[i] = scope.Run<int>(
                        _ => { release.Task.Wait(TimeSpan.FromSeconds(5)); return index; },
                        v => Interlocked.Increment(ref applied[v]),
                        onDropped: v => Interlocked.Increment(ref dropped[v]));
                }

                var retire = Task.Run(scope.Retire);
                release.SetResult(true);
                await retire.WaitAsync(TimeSpan.FromSeconds(5));
                // Each worker task completes only after its enqueue/drop-direct ran, so
                // WhenAll observes every terminal accounting — and any worker fault —
                // instead of polling callback counts.
                await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(5));
                // All drops must already be accounted for before Drain runs; the
                // per-index loop below only observes the post-drain state.
                Assert.Equal(count, dropped.Sum());

                scope.Drain();

                for (var i = 0; i < count; i++)
                {
                    Assert.Equal(0, applied[i]);
                    Assert.Equal(1, dropped[i]);
                }
            }
            finally
            {
                release.TrySetResult(true);
            }
        }

        #endregion

        #region Mid-drain retirement

        [Fact]
        public async Task Drain_WhenCallbackRetiresScope_ShouldDropRemainingWorkAndStop()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            var dropped = new ConcurrentQueue<string>();

            scope.Post(() =>
            {
                applied.Add("first");
                scope.Retire();
            });
            var task = scope.Run<string>(
                _ => "owned",
                _ => applied.Add("owned-applied"),
                onDropped: dropped.Enqueue);
            scope.Post(() => applied.Add("third"));

            // Wait for the owned result to be enqueued so this test exercises the
            // synchronous removal of an already-queued owned item, not the
            // completion-after-retirement direct-drop path. The worker task
            // completes only after its result is enqueued, so awaiting it is the
            // barrier — Drain then runs with no suspension before the asserts.
            Assert.Equal("owned", await task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(3, PendingQueueCount(scope));

            scope.Drain();

            Assert.Equal(new[] { "first" }, applied);
            Assert.Equal(new[] { "owned" }, dropped);
            Assert.Equal(0, PendingQueueCount(scope));
        }

        [Fact]
        public async Task Run_WhenWorkThrowsOperationCanceledWithoutScopeRetirement_ShouldRouteToOnError()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            Exception? captured = null;

            var task = scope.Run<string>(
                _ => throw new OperationCanceledException("external cancellation"),
                applied.Add,
                ex => captured = ex);

            var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(result);
            scope.Drain();

            Assert.Empty(applied);
            Assert.IsType<OperationCanceledException>(captured);
        }

        [Fact]
        public async Task RunAsync_WhenWorkThrowsOperationCanceledWithoutScopeRetirement_ShouldRouteToOnError()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            Exception? captured = null;

            var task = scope.RunAsync<string>(
                async _ =>
                {
                    await Task.Yield();
                    throw new OperationCanceledException("external async cancellation");
                },
                applied.Add,
                ex => captured = ex);

            var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(result);
            scope.Drain();

            Assert.Empty(applied);
            Assert.IsType<OperationCanceledException>(captured);
        }

        [Fact]
        public async Task RunAsync_WhenScopeRetiresDuringAwait_ShouldObserveSilently()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = new List<string>();
            var errored = false;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var task = scope.RunAsync<string>(
                async token =>
                {
                    await gate.Task.WaitAsync(token);
                    return "done";
                },
                applied.Add,
                _ => errored = true);

            scope.Retire();
            var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(result);
            scope.Drain();

            Assert.Empty(applied);
            Assert.False(errored);
        }

        [Fact]
        public void Drain_WhenCallbackThrows_ShouldReportFaultAndContinueRemainingCallbacks()
        {
            var faults = new List<Exception>();
            var scope = new StageBackgroundWorkScope(faults.Add);
            var applied = new List<string>();
            var failure = new InvalidOperationException("callback boom");

            scope.Post(() => applied.Add("first"));
            scope.Post(() => throw failure);
            scope.Post(() => applied.Add("third"));

            var drainEx = Record.Exception(scope.Drain);

            Assert.Null(drainEx);
            Assert.Equal(new[] { "first", "third" }, applied);
            Assert.Equal(new Exception[] { failure }, faults);
        }

        [Fact]
        public void Post_WithOnDropped_ShouldDropOnRetireOrWhenAlreadyRetired()
        {
            var scope = new StageBackgroundWorkScope();
            var applied = 0;
            var dropped = 0;

            scope.Post(() => applied++, () => dropped++);
            scope.Retire();
            scope.Drain();
            Assert.Equal(0, applied);
            Assert.Equal(1, dropped);

            scope.Post(() => applied++, () => dropped++);
            Assert.Equal(0, applied);
            Assert.Equal(2, dropped);
        }

        #endregion
    }
}
