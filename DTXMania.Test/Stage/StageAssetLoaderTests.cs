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
        var dummyPath = Path.Combine(Path.GetTempPath(), "hpa1224-slot-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(dummyPath, Array.Empty<byte>());

        try
        {
            for (int i = 0; i < requests; i++)
            {
                // The third isStillWanted call is the check inside the decode slot;
                // holding there measures decode-slot concurrency without a real decode.
                int calls = 0;
                workers.Add(loader.LoadTexture(
                    _ => Task.FromResult<string?>(dummyPath),
                    () =>
                    {
                        if (Interlocked.Increment(ref calls) != 3)
                            return true;
                        lock (counterLock) { running++; peak = Math.Max(peak, running); }
                        release.Wait(TimeSpan.FromSeconds(5));
                        lock (counterLock) { running--; }
                        return true;
                    },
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
        File.Delete(dummyPath);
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


    [Fact]
    public async Task LoadTexture_WhileFourPathsHang_ShouldStillLoadALocalPicture()
    {
        var scope = new StageBackgroundWorkScope();
        var loader = CreateLoader(scope);
        var imagePath = WriteTempPng();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hanging = 0;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                _ = loader.LoadTexture(
                    async token =>
                    {
                        if (Interlocked.Increment(ref hanging) == 4)
                            started.TrySetResult();
                        await Task.Delay(Timeout.InfiniteTimeSpan, token);
                        return null;
                    },
                    () => true,
                    _ => { });
            }

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            TextureLoadResult? local = null;
            var worker = loader.LoadTexture(
                _ => Task.FromResult<string?>(imagePath),
                () => true,
                result => local = result);

            // The local picture decodes while the four network paths still hang: a
            // hanging path must not hold one of the decode slots.
            await worker.WaitAsync(TimeSpan.FromSeconds(5));
            scope.Drain();

            Assert.NotNull(local);
            Assert.Equal(imagePath, local!.Value.Path);
            Assert.Equal(4, Volatile.Read(ref hanging));
        }
        finally
        {
            scope.Retire();
            File.Delete(imagePath);
        }
    }

    [Fact]
    public async Task LoadSound_WhileFourPathsHang_ShouldStillLoadALocalSound()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new DecodingSoundFactory();
        var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance, factory);
        var audioPath = WriteTempAudioFile();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hanging = 0;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                _ = loader.LoadSound(
                    async token =>
                    {
                        if (Interlocked.Increment(ref hanging) == 4)
                            started.TrySetResult();
                        await Task.Delay(Timeout.InfiniteTimeSpan, token);
                        return null;
                    },
                    () => true,
                    _ => { });
            }

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            ISound? local = null;
            var worker = loader.LoadSound(
                _ => Task.FromResult<string?>(audioPath),
                () => true,
                sound => local = sound);

            await worker.WaitAsync(TimeSpan.FromSeconds(5));
            scope.Drain();

            Assert.NotNull(local);
            Assert.Equal(1, factory.DecodeCount);
            Assert.Equal(1, factory.CreatedCount);
        }
        finally
        {
            scope.Retire();
            File.Delete(audioPath);
        }
    }

    [Fact]
    public async Task LoadTexture_WhenScopeRetiresWhilePathHangs_ShouldDropWithoutAnswer()
    {
        var scope = new StageBackgroundWorkScope();
        var loader = CreateLoader(scope);
        var resolverStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolverCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int loaded = 0;

        _ = loader.LoadTexture(
            async token =>
            {
                resolverStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException)
                {
                    resolverCanceled.TrySetResult();
                    throw;
                }
                return null;
            },
            () => true,
            _ => Interlocked.Increment(ref loaded));

        await resolverStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scope.Retire();
        await resolverCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scope.Drain();

        Assert.Equal(0, Volatile.Read(ref loaded));
    }

    [Fact]
    public void LoadTexture_WhenPathArrivesAfterTheRequestWentStale_ShouldDropWithoutAnswer()
    {
        var scope = new StageBackgroundWorkScope();
        var loader = CreateLoader(scope);
        var pathGate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wanted = true;
        int loaded = 0;
        var imagePath = WriteTempPng();
        try
        {
            var worker = loader.LoadTexture(
                _ => pathGate.Task,
                () => Volatile.Read(ref wanted),
                _ => Interlocked.Increment(ref loaded));

            Volatile.Write(ref wanted, false);
            pathGate.SetResult(imagePath);
            WaitForWorker(worker);
            scope.Drain();

            Assert.Equal(0, Volatile.Read(ref loaded));
        }
        finally
        {
            File.Delete(imagePath);
        }
    }


    [Fact]
    public async Task LoadSound_WhenPathIsPending_ShouldNotDecodeBeforeItArrives()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new DecodingSoundFactory();
        var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance, factory);
        var audioPath = WriteTempAudioFile();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int callbacks = 0;
        try
        {
            var worker = loader.LoadSound(
                _ =>
                {
                    started.TrySetResult();
                    return gate.Task;
                },
                () => true,
                _ => Interlocked.Increment(ref callbacks));

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, Volatile.Read(ref factory.DecodeCount));

            gate.SetResult(audioPath);
            WaitForWorker(worker);
            Assert.Equal(1, Volatile.Read(ref factory.DecodeCount));
            scope.Drain();
            Assert.Equal(1, Volatile.Read(ref callbacks));
        }
        finally
        {
            scope.Retire();
            File.Delete(audioPath);
        }
    }

    [Fact]
    public async Task LoadSound_WhenScopeRetiresWhilePathHangs_ShouldDropWithoutAnswer()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new DecodingSoundFactory();
        var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance, factory);
        var resolverStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolverCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int callbacks = 0;

        _ = loader.LoadSound(
            async token =>
            {
                resolverStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException)
                {
                    resolverCanceled.TrySetResult();
                    throw;
                }
                return null;
            },
            () => true,
            _ => Interlocked.Increment(ref callbacks));

        await resolverStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scope.Retire();
        await resolverCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scope.Drain();

        Assert.Equal(0, Volatile.Read(ref callbacks));
        Assert.Equal(0, Volatile.Read(ref factory.DecodeCount));
    }

    private static string WriteTempPng()
    {
        var path = Path.Combine(Path.GetTempPath(), "hpa1224-local-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(
            path,
            Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="));
        return path;
    }

    private sealed class DecodingSoundFactory : IGameSoundFactory
    {
        public int DecodeCount;
        public int CreatedCount;

        public bool AllowsSilentLoadFallback => true;

        public DecodedSound Decode(string filePath, string? sourcePath = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref DecodeCount);
            return new DecodedSound(new byte[4], 44100, Microsoft.Xna.Framework.Audio.AudioChannels.Mono);
        }

        public ISound Create(DecodedSound decoded, string sourcePath)
        {
            Interlocked.Increment(ref CreatedCount);
            return new Moq.Mock<ISound>().Object;
        }

        public ISound? CreateSilent(string sourcePath) => null;

        public void ReportLoadFailure(string sourcePath, Exception exception) =>
            throw new InvalidOperationException("unexpected failure");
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
