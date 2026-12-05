using System;
using System.Collections;
using System.Reflection;
using System.Threading;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DTXMania.Test.Stage;

[Trait("Category", "Unit")]
public class StageAssetLoaderTests
{
    [Fact]
    public void LoadTexture_WhenRequestWentStaleWhileQueued_ShouldSkipWithoutTouchingDisk()
    {
        // Holding a key queues a jacket per bar that scrolls in; one whose bar
        // already left must not open or decode its file on the worker.
        var scope = new StageBackgroundWorkScope();
        var loader = CreateLoader(scope);
        int resolved = 0;
        int loaded = 0;

        loader.LoadTexture(
            () => { Interlocked.Increment(ref resolved); return null; },
            () => false,
            _ => loaded++,
            thumbnailSize: 44);

        WaitForCompletionQueued(scope);
        scope.Drain();

        Assert.Equal(0, Volatile.Read(ref resolved));
        Assert.Equal(0, loaded);
    }

    [Fact]
    public void LoadTexture_WhenStillWanted_ShouldResolveOnWorkerAndCompleteOnDrain()
    {
        var scope = new StageBackgroundWorkScope();
        var loader = CreateLoader(scope);
        int resolved = 0;
        TextureLoadResult? result = null;

        loader.LoadTexture(
            () => { Interlocked.Increment(ref resolved); return null; },
            () => true,
            r => result = r);

        WaitForCompletionQueued(scope);
        Assert.Null(result);
        scope.Drain();

        Assert.Equal(1, Volatile.Read(ref resolved));
        Assert.NotNull(result);
        Assert.Null(result!.Value.Texture);
        Assert.False(result.Value.CacheableFailure);
    }

    [Fact]
    public void LoadTexture_WhenManyRequestsArriveAtOnce_ShouldDecodeAtMostTwoAtATime()
    {
        // Entering a box asks for a jacket per cached bar at once; each decode
        // holds a full-size buffer, so only a bounded number may run together.
        const int requests = 5;
        var scope = new StageBackgroundWorkScope();
        var loader = CreateLoader(scope);
        var release = new ManualResetEventSlim(false);
        var counterLock = new object();
        int running = 0;
        int peak = 0;
        int completed = 0;

        try
        {
            for (int i = 0; i < requests; i++)
            {
                loader.LoadTexture(
                    () =>
                    {
                        lock (counterLock) { running++; peak = Math.Max(peak, running); }
                        release.Wait(TimeSpan.FromSeconds(5));
                        lock (counterLock) { running--; }
                        return null;
                    },
                    () => true,
                    _ => completed++);
            }

            Assert.True(SpinWait.SpinUntil(
                () => { lock (counterLock) { return running == StageAssetLoader.MaxConcurrentImageDecodes; } },
                TimeSpan.FromSeconds(5)), "The first decodes never started.");
            Thread.Sleep(100); // let an unbounded worker show itself
            lock (counterLock) { Assert.Equal(StageAssetLoader.MaxConcurrentImageDecodes, peak); }
        }
        finally
        {
            release.Set();
        }

        WaitForCompletionQueued(scope, requests);
        scope.Drain();

        Assert.Equal(requests, completed);
        Assert.Equal(StageAssetLoader.MaxConcurrentImageDecodes, peak);
    }

    private static StageAssetLoader CreateLoader(StageBackgroundWorkScope scope) =>
        new(() => scope, () => null, NullLogger.Instance);

    /// <summary>
    /// The worker enqueues its completion under the scope's gate, so the
    /// pending item count shows deterministically that the work has ended.
    /// </summary>
    private static void WaitForCompletionQueued(StageBackgroundWorkScope scope, int count = 1)
    {
        var field = typeof(StageBackgroundWorkScope).GetField("_queue", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        var queue = Assert.IsAssignableFrom<ICollection>(field!.GetValue(scope));
        Assert.True(SpinWait.SpinUntil(() => queue.Count >= count, TimeSpan.FromSeconds(5)),
            "The worker never queued its completion.");
    }
}
