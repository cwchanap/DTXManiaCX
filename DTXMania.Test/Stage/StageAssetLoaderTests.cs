using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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

        var worker = loader.LoadTexture(
            () => { Interlocked.Increment(ref resolved); return null; },
            () => false,
            _ => loaded++,
            thumbnailSize: 44);

        WaitForWorker(worker);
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

        var worker = loader.LoadTexture(
            () => { Interlocked.Increment(ref resolved); return null; },
            () => true,
            r => result = r);

        WaitForWorker(worker);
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
        var workers = new List<Task>();

        try
        {
            for (int i = 0; i < requests; i++)
            {
                workers.Add(loader.LoadTexture(
                    () =>
                    {
                        lock (counterLock) { running++; peak = Math.Max(peak, running); }
                        release.Wait(TimeSpan.FromSeconds(5));
                        lock (counterLock) { running--; }
                        return null;
                    },
                    () => true,
                    _ => completed++));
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

        foreach (var worker in workers)
        {
            WaitForWorker(worker);
        }

        scope.Drain();

        Assert.Equal(requests, completed);
        Assert.Equal(StageAssetLoader.MaxConcurrentImageDecodes, peak);
    }

    [Fact]
    public void LoadSound_WhenCurrentWantedDecodeFails_ShouldReportTheFailure()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new FailingSoundFactory();
        var loader = new StageAssetLoader(
            () => scope,
            () => null,
            NullLogger.Instance,
            factory);
        var path = WriteTempAudioFile();
        try
        {
            var worker = loader.LoadSound(path, () => true, _ => { });

            WaitForWorker(worker);
            scope.Drain();

            Assert.Single(factory.ReportedPaths);
            Assert.Equal(path, factory.ReportedPaths[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadSound_WhenTheRequestWentStaleBeforeCompletion_ShouldNotReport()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new FailingSoundFactory();
        var loader = new StageAssetLoader(
            () => scope,
            () => null,
            NullLogger.Instance,
            factory);
        var path = WriteTempAudioFile();
        var wanted = true;
        try
        {
            var worker = loader.LoadSound(path, () => Volatile.Read(ref wanted), _ => { });

            // The worker task completes only after the terminal callback is
            // queued, so decode has provably run before the request goes stale.
            WaitForWorker(worker);
            Assert.Equal(1, Volatile.Read(ref factory.DecodeCount));
            Volatile.Write(ref wanted, false);
            scope.Drain();

            Assert.Empty(factory.ReportedPaths);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteTempAudioFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "hpa-1019-preview-" + Guid.NewGuid().ToString("N") + ".ogg");
        File.WriteAllText(path, "not audio");
        return path;
    }

    private sealed class FailingSoundFactory : IGameSoundFactory
    {
        public List<string> ReportedPaths { get; } = new();

        public bool AllowsSilentLoadFallback => false;

        public int DecodeCount;

        public DecodedSound Decode(
            string filePath,
            string? sourcePath = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref DecodeCount);
            throw new InvalidDataException("decode failed");
        }

        public ISound Create(DecodedSound decoded, string sourcePath) =>
            throw new InvalidOperationException("unreachable");

        public ISound? CreateSilent(string sourcePath) => null;

        public void ReportLoadFailure(string sourcePath, Exception exception) =>
            ReportedPaths.Add(sourcePath);
    }

    private static StageAssetLoader CreateLoader(StageBackgroundWorkScope scope) =>
        new(() => scope, () => null, NullLogger.Instance);

    /// <summary>
    /// The scope's worker task completes only after its terminal callback has
    /// been queued under the scope gate, so awaiting it is a synchronized
    /// enqueue barrier (no polling of the private queue).
    /// </summary>
    private static void WaitForWorker(Task worker) =>
        Assert.True(
            worker.Wait(TimeSpan.FromSeconds(5)),
            "The worker never queued its completion.");
}
