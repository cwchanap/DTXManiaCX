using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    [Trait("Category", "Unit")]
    public sealed class PreparedGameplayAudioSetTests
    {
        [Fact]
        public async Task PrepareAsyncDefaultProfile_ShouldDeduplicateRolesAndDisposeOwnedSoundOnce()
        {
            var directory = CreateTempDirectory();
            try
            {
                var sourcePath = CreatePlaceholderSource(directory, "shared.wav");
                var sound = new Mock<ISound>();
                var loadCount = 0;
                var factoryCount = 0;

                var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    sourcePath,
                    new[] { sourcePath },
                    new Dictionary<string, string> { ["01"] = sourcePath },
                    new PlaybackModifiers(100, 0),
                    processor: null,
                    cache: null,
                    progress: null,
                    CancellationToken.None,
                    path =>
                    {
                        loadCount++;
                        return sound.Object;
                    },
                    (value, path) =>
                    {
                        factoryCount++;
                        return sound.Object;
                    });

                Assert.Equal(1, loadCount);
                Assert.Equal(0, factoryCount);
                Assert.Equal(0, prepared.DecodedPcmBytes);
                Assert.Same(prepared.MainBackground, prepared.ScheduledBgmBySourcePath[sourcePath]);
                Assert.Same(prepared.MainBackground, prepared.ChipSoundsByWavId["01"]);

                prepared.Dispose();
                prepared.Dispose();
                sound.Verify(value => value.Dispose(), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncDefaultProfileFailingMainBgm_ShouldFallBackSilentlyInsteadOfAborting()
        {
            var directory = CreateTempDirectory();
            try
            {
                var mainPath = CreatePlaceholderSource(directory, "main.wav");
                var chipPath = CreatePlaceholderSource(directory, "chip.wav");
                var chipSound = new Mock<ISound>();

                var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    mainPath,
                    Array.Empty<string>(),
                    new Dictionary<string, string> { ["01"] = chipPath },
                    new PlaybackModifiers(100, 0),
                    processor: null,
                    cache: null,
                    progress: null,
                    CancellationToken.None,
                    path =>
                    {
                        if (path == mainPath)
                            throw new InvalidOperationException("Simulated corrupt main BGM");
                        return chipSound.Object;
                    },
                    (artifact, path) => throw new InvalidOperationException(
                        "Prepared factory should not run for default profile."));

                // Invariant #2: a corrupt main BGM yields null (silent-clock fallback)
                // rather than aborting the run. The chip sound still loads.
                Assert.Null(prepared.MainBackground);
                Assert.Single(prepared.ChipSoundsByWavId);
                Assert.Same(chipSound.Object, prepared.ChipSoundsByWavId["01"]);

                prepared.Dispose();
                chipSound.Verify(value => value.Dispose(), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncOverBudget_ShouldRejectBeforeConstructingAnySounds()
        {
            var directory = CreateTempDirectory();
            try
            {
                var firstPath = CreatePlaceholderSource(directory, "first.wav");
                var secondPath = CreatePlaceholderSource(directory, "second.wav");
                var cache = new PlaybackAudioVariantCache(
                    Path.Combine(directory, "cache"),
                    maxCacheBytes: 1024 * 1024);
                var processor = new Mock<IAudioVariantProcessor>();
                processor
                    .Setup(value => value.PrepareAsync(
                        It.IsAny<string>(),
                        It.IsAny<PlaybackModifiers>(),
                        It.IsAny<CancellationToken>()))
                    .ReturnsAsync(CreateArtifact(8));
                var factoryCount = 0;

                var exception = await Assert.ThrowsAsync<AudioPreparationBudgetExceededException>(
                    () => PreparedGameplayAudioSet.PrepareAsync(
                        firstPath,
                        new[] { secondPath },
                        new Dictionary<string, string>(),
                        new PlaybackModifiers(50, 12),
                        processor.Object,
                        cache,
                        progress: null,
                        CancellationToken.None,
                        path => throw new InvalidOperationException("Default loader should not run for non-default profile."),
                        (artifact, path) =>
                        {
                            factoryCount++;
                            return Mock.Of<ISound>();
                        },
                        decodedPcmBudgetBytes: 12));

                Assert.Equal(16, exception.DecodedBytes);
                Assert.Equal(0, factoryCount);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncWarmCache_ShouldReportCompletedTransformAndCacheHit()
        {
            var directory = CreateTempDirectory();
            try
            {
                var sourcePath = CreatePlaceholderSource(directory, "chip.wav");
                var cache = new PlaybackAudioVariantCache(
                    Path.Combine(directory, "cache"),
                    maxCacheBytes: 1024 * 1024);
                var processor = new Mock<IAudioVariantProcessor>();
                processor
                    .Setup(value => value.PrepareAsync(
                        sourcePath,
                        new PlaybackModifiers(50, 12),
                        It.IsAny<CancellationToken>()))
                    .ReturnsAsync(CreateArtifact(16));

                using (await PrepareNonDefaultAsync(
                    sourcePath,
                    processor.Object,
                    cache,
                    progress: null))
                {
                }

                var reports = new List<AudioPreparationProgress>();
                using (await PrepareNonDefaultAsync(
                    sourcePath,
                    processor.Object,
                    cache,
                    new InlineProgress<AudioPreparationProgress>(reports.Add)))
                {
                }

                Assert.Equal(2, reports.Count);
                var final = reports.Last();
                Assert.Equal(1, final.CompletedCount);
                Assert.Equal(1, final.TotalCount);
                Assert.Equal(1, final.CacheHitCount);
                Assert.Equal(16, final.DecodedByteEstimate);
                processor.VerifyAll();
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncCancelledDuringVariantProcessing_ShouldNotPublishSound()
        {
            var directory = CreateTempDirectory();
            try
            {
                var sourcePath = CreatePlaceholderSource(directory, "late.wav");
                var decodeStarted = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseDecode = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var factoryCount = 0;
                using var cancellation = new CancellationTokenSource();

                var cacheRoot = Path.Combine(directory, "cache");
                var cache = new PlaybackAudioVariantCache(
                    cacheRoot,
                    maxCacheBytes: 1024 * 1024);
                var processor = new Mock<IAudioVariantProcessor>();
                processor
                    .Setup(value => value.PrepareAsync(
                        It.IsAny<string>(),
                        It.IsAny<PlaybackModifiers>(),
                        It.IsAny<CancellationToken>()))
                    .Returns(async (string path, PlaybackModifiers mods, CancellationToken token) =>
                    {
                        decodeStarted.SetResult();
                        await releaseDecode.Task;
                        return CreateArtifact(8);
                    });

                var preparation = PreparedGameplayAudioSet.PrepareAsync(
                    sourcePath,
                    Array.Empty<string>(),
                    new Dictionary<string, string>(),
                    new PlaybackModifiers(50, 12),
                    processor.Object,
                    cache,
                    progress: null,
                    cancellation.Token,
                    path => throw new InvalidOperationException("Default loader should not run for non-default profile."),
                    (artifact, path) =>
                    {
                        factoryCount++;
                        return Mock.Of<ISound>();
                    });

                await decodeStarted.Task;
                cancellation.Cancel();
                releaseDecode.SetResult();

                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    async () => await preparation);
                Assert.Equal(0, factoryCount);

                // The cancelled waiter returns promptly, while the shared cache
                // operation completes its asynchronous temp-file cleanup. A valid
                // final artifact may still win the cancellation race, so only
                // temporary files indicate leaked state.
                await WaitForTemporaryFilesToBeDeletedAsync(
                    cacheRoot,
                    TimeSpan.FromSeconds(2));
                Assert.Empty(Directory.GetFiles(cacheRoot, "*.tmp-*"));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncBlockingProcessor_ShouldReportInProgressBeforeCompletion()
        {
            var directory = CreateTempDirectory();
            try
            {
                var sourcePath = CreatePlaceholderSource(directory, "blocking.wav");
                var processorStarted = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseProcessor = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var reports = new List<AudioPreparationProgress>();

                var cache = new PlaybackAudioVariantCache(
                    Path.Combine(directory, "cache"),
                    maxCacheBytes: 1024 * 1024);
                var processor = new Mock<IAudioVariantProcessor>();
                processor
                    .Setup(value => value.PrepareAsync(
                        It.IsAny<string>(),
                        It.IsAny<PlaybackModifiers>(),
                        It.IsAny<CancellationToken>()))
                    .Returns(async (string path, PlaybackModifiers mods, CancellationToken token) =>
                    {
                        processorStarted.SetResult();
                        await releaseProcessor.Task;
                        return CreateArtifact(8);
                    });

                var preparation = PreparedGameplayAudioSet.PrepareAsync(
                    sourcePath,
                    Array.Empty<string>(),
                    new Dictionary<string, string>(),
                    new PlaybackModifiers(50, 12),
                    processor.Object,
                    cache,
                    new InlineProgress<AudioPreparationProgress>(reports.Add),
                    CancellationToken.None,
                    path => throw new InvalidOperationException("Default loader should not run for non-default profile."),
                    (artifact, path) => Mock.Of<ISound>());

                await processorStarted.Task;

                var inProgress = Assert.Single(reports);
                Assert.Equal(0, inProgress.CompletedCount);
                Assert.Equal(1, inProgress.TotalCount);
                Assert.Equal("background", inProgress.CurrentRole);
                Assert.False(preparation.IsCompleted);

                releaseProcessor.SetResult();
                using var prepared = await preparation;

                Assert.Equal(2, reports.Count);
                Assert.Equal(1, reports[^1].CompletedCount);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private static Task<PreparedGameplayAudioSet> PrepareNonDefaultAsync(
            string sourcePath,
            IAudioVariantProcessor processor,
            PlaybackAudioVariantCache cache,
            IProgress<AudioPreparationProgress>? progress)
        {
            return PreparedGameplayAudioSet.PrepareAsync(
                mainBackgroundPath: null,
                scheduledBgmSourcePaths: Array.Empty<string>(),
                chipSourcePathsByWavId: new Dictionary<string, string> { ["01"] = sourcePath },
                modifiers: new PlaybackModifiers(50, 12),
                processor,
                cache,
                progress,
                CancellationToken.None,
                path => throw new InvalidOperationException("Default loader should not run for non-default profile."),
                (artifact, path) => Mock.Of<ISound>());
        }

        private static PreparedAudioArtifact CreateArtifact(int byteCount) =>
            new(44100, 1, new byte[byteCount]);

        private static async Task WaitForTemporaryFilesToBeDeletedAsync(
            string directory,
            TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (!Directory.Exists(directory) ||
                    Directory.GetFiles(directory, "*.tmp-*").Length == 0)
                {
                    return;
                }

                await Task.Delay(10);
            }
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "DTXMania_PreparedAudio_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static string CreatePlaceholderSource(string directory, string name)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllBytes(path, new byte[] { 1 });
            return Path.GetFullPath(path);
        }

        private sealed class InlineProgress<T> : IProgress<T>
        {
            private readonly Action<T> _callback;

            public InlineProgress(Action<T> callback) => _callback = callback;

            public void Report(T value) => _callback(value);
        }

        [Fact]
        public async Task PrepareAsyncInvalidArguments_ShouldThrow()
        {
            var defaultModifiers = new PlaybackModifiers(100, 0);
            var nonDefaultModifiers = new PlaybackModifiers(50, 0);
            var emptyChips = new Dictionary<string, string>();
            Func<string, ISound> loader = _ => Mock.Of<ISound>();
            Func<PreparedAudioArtifact, string, ISound> factory =
                (_, _) => Mock.Of<ISound>();

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    null!,
                    emptyChips,
                    defaultModifiers,
                    null,
                    null,
                    null,
                    CancellationToken.None,
                    loader,
                    factory));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    Array.Empty<string>(),
                    null!,
                    defaultModifiers,
                    null,
                    null,
                    null,
                    CancellationToken.None,
                    loader,
                    factory));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    Array.Empty<string>(),
                    emptyChips,
                    defaultModifiers,
                    null,
                    null,
                    null,
                    CancellationToken.None,
                    null!,
                    factory));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    Array.Empty<string>(),
                    emptyChips,
                    defaultModifiers,
                    null,
                    null,
                    null,
                    CancellationToken.None,
                    loader,
                    null!));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    Array.Empty<string>(),
                    emptyChips,
                    defaultModifiers,
                    null,
                    null,
                    null,
                    CancellationToken.None,
                    loader,
                    factory,
                    decodedPcmBudgetBytes: 0));
            var cacheDirectory = CreateTempDirectory();
            try
            {
                await Assert.ThrowsAsync<ArgumentNullException>(() =>
                    PreparedGameplayAudioSet.PrepareAsync(
                        null,
                        Array.Empty<string>(),
                        emptyChips,
                        nonDefaultModifiers,
                        null,
                        new PlaybackAudioVariantCache(
                            Path.Combine(cacheDirectory, "cache")),
                        null,
                        CancellationToken.None,
                        loader,
                        factory));
                await Assert.ThrowsAsync<ArgumentNullException>(() =>
                    PreparedGameplayAudioSet.PrepareAsync(
                        null,
                        Array.Empty<string>(),
                        emptyChips,
                        nonDefaultModifiers,
                        Mock.Of<IAudioVariantProcessor>(),
                        null,
                        null,
                        CancellationToken.None,
                        loader,
                        factory));
            }
            finally
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncMissingAndBlankPaths_ShouldBeIgnored()
        {
            var directory = CreateTempDirectory();
            try
            {
                var loaderCalls = 0;

                using var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    Path.Combine(directory, "missing-main.wav"),
                    new[] { " ", Path.Combine(directory, "missing-scheduled.wav") },
                    new Dictionary<string, string>
                    {
                        [" "] = Path.Combine(directory, "ignored-key.wav"),
                        ["01"] = Path.Combine(directory, "missing-chip.wav"),
                    },
                    new PlaybackModifiers(100, 0),
                    null,
                    null,
                    null,
                    CancellationToken.None,
                    _ =>
                    {
                        loaderCalls++;
                        return Mock.Of<ISound>();
                    },
                    (_, _) => Mock.Of<ISound>());

                Assert.Equal(0, loaderCalls);
                Assert.Null(prepared.MainBackground);
                Assert.Empty(prepared.ScheduledBgmBySourcePath);
                Assert.Empty(prepared.ChipSoundsByWavId);
                Assert.Equal(0, prepared.DecodedPcmBytes);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncDefaultProfile_ShouldReportScheduledAndChipRoles()
        {
            var directory = CreateTempDirectory();
            try
            {
                var scheduled = CreateSource(directory, "scheduled.wav");
                var chip = CreateSource(directory, "chip.wav");
                var reports = new List<AudioPreparationProgress>();
                var sounds = new List<Mock<ISound>>();

                ISound Load(string _)
                {
                    var sound = new Mock<ISound>();
                    sounds.Add(sound);
                    return sound.Object;
                }

                using var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    new[] { scheduled },
                    new Dictionary<string, string> { ["01"] = chip },
                    new PlaybackModifiers(100, 0),
                    null,
                    null,
                    new InlineProgress<AudioPreparationProgress>(reports.Add),
                    CancellationToken.None,
                    Load,
                    (_, _) => Mock.Of<ISound>());

                var roles = reports.Select(report => report.CurrentRole).ToArray();
                Assert.Contains("scheduled BGM", roles);
                Assert.Contains("chip", roles);
                Assert.Equal(4, reports.Count);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncDefaultLoaderCancellation_ShouldPropagate()
        {
            var directory = CreateTempDirectory();
            try
            {
                var source = CreateSource(directory, "cancel.wav");

                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    PreparedGameplayAudioSet.PrepareAsync(
                        source,
                        Array.Empty<string>(),
                        new Dictionary<string, string>(),
                        new PlaybackModifiers(100, 0),
                        null,
                        null,
                        null,
                        CancellationToken.None,
                        _ => throw new OperationCanceledException(),
                        (_, _) => Mock.Of<ISound>()));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncPreparedFactoryFailure_ShouldDisposeCreatedSounds()
        {
            var directory = CreateTempDirectory();
            try
            {
                var first = CreateSource(directory, "first.wav");
                var second = CreateSource(directory, "second.wav");
                var cache = new PlaybackAudioVariantCache(Path.Combine(directory, "cache"));
                var processor = new Mock<IAudioVariantProcessor>();
                processor
                    .Setup(value => value.PrepareAsync(
                        It.IsAny<string>(),
                        It.IsAny<PlaybackModifiers>(),
                        It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new PreparedAudioArtifact(44100, 1, new byte[] { 1, 0 }));
                var created = new Mock<ISound>();
                var factoryCalls = 0;

                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    PreparedGameplayAudioSet.PrepareAsync(
                        first,
                        new[] { second },
                        new Dictionary<string, string>(),
                        new PlaybackModifiers(50, 0),
                        processor.Object,
                        cache,
                        null,
                        CancellationToken.None,
                        _ => Mock.Of<ISound>(),
                        (_, _) =>
                        {
                            factoryCalls++;
                            if (factoryCalls == 1)
                                return created.Object;
                            throw new InvalidOperationException("sound construction failed");
                        }));

                created.Verify(sound => sound.Dispose(), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task DisposeWhenOneSoundThrows_ShouldContinueAndRemainIdempotent()
        {
            var directory = CreateTempDirectory();
            try
            {
                var first = CreateSource(directory, "first.wav");
                var second = CreateSource(directory, "second.wav");
                var throwing = new Mock<ISound>();
                throwing
                    .Setup(sound => sound.Dispose())
                    .Throws(new InvalidOperationException("dispose failed"));
                var healthy = new Mock<ISound>();
                var loadCalls = 0;

                var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    first,
                    new[] { second },
                    new Dictionary<string, string>(),
                    new PlaybackModifiers(100, 0),
                    null,
                    null,
                    null,
                    CancellationToken.None,
                    _ => ++loadCalls == 1 ? throwing.Object : healthy.Object,
                    (_, _) => Mock.Of<ISound>());

                var exception = Record.Exception(prepared.Dispose);
                prepared.Dispose();

                Assert.Null(exception);
                throwing.Verify(sound => sound.Dispose(), Times.Once);
                healthy.Verify(sound => sound.Dispose(), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }


        [Fact]
        public async Task PrepareAsyncDefaultProfileCorruptChip_ShouldReportEachFailedSourceOnceWithOriginalException()
        {
            var directory = CreateTempDirectory();
            try
            {
                var corruptChipA = CreateSource(directory, "corrupt-a.wav");
                var corruptChipB = CreateSource(directory, "corrupt-b.wav");
                var healthyChip = CreateSource(directory, "healthy.wav");
                var healthySound = new Mock<ISound>();
                var failureA = new InvalidOperationException("Simulated corrupt chip A");
                var failureB = new InvalidOperationException("Simulated corrupt chip B");
                var reported = new List<(string Path, Exception Exception)>();

                var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    Array.Empty<string>(),
                    new Dictionary<string, string>
                    {
                        ["01"] = corruptChipA,
                        ["02"] = corruptChipB,
                        ["03"] = healthyChip,
                    },
                    new PlaybackModifiers(100, 0),
                    processor: null,
                    cache: null,
                    progress: null,
                    CancellationToken.None,
                    path => path switch
                    {
                        var p when p == corruptChipA => throw failureA,
                        var p when p == corruptChipB => throw failureB,
                        _ => healthySound.Object,
                    },
                    (artifact, path) => throw new InvalidOperationException(
                        "Prepared factory should not run for default profile."),
                    reportSoundLoadFailure: (path, exception) =>
                        reported.Add((path, exception)));

                // Each distinct failed source is reported exactly once, with the
                // original exception instance preserved for the owner's logger.
                Assert.Equal(2, reported.Count);
                Assert.Contains((corruptChipA, (Exception)failureA), reported);
                Assert.Contains((corruptChipB, (Exception)failureB), reported);

                // Nonfatal fallback still holds: healthy loads survive the corrupt ones.
                Assert.Null(prepared.MainBackground);
                Assert.Single(prepared.ChipSoundsByWavId);
                Assert.Same(healthySound.Object, prepared.ChipSoundsByWavId["03"]);

                prepared.Dispose();
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncDefaultProfileCorruptMainBgm_ShouldReportFailureOnceAndKeepSilentFallback()
        {
            var directory = CreateTempDirectory();
            try
            {
                var mainPath = CreateSource(directory, "main.wav");
                var chipPath = CreateSource(directory, "chip.wav");
                var chipSound = new Mock<ISound>();
                var failure = new InvalidOperationException("Simulated corrupt main BGM");
                var reported = new List<(string Path, Exception Exception)>();

                var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    mainPath,
                    Array.Empty<string>(),
                    new Dictionary<string, string> { ["01"] = chipPath },
                    new PlaybackModifiers(100, 0),
                    processor: null,
                    cache: null,
                    progress: null,
                    CancellationToken.None,
                    path =>
                    {
                        if (path == mainPath)
                            throw failure;
                        return chipSound.Object;
                    },
                    (artifact, path) => throw new InvalidOperationException(
                        "Prepared factory should not run for default profile."),
                    reportSoundLoadFailure: (path, exception) =>
                        reported.Add((path, exception)));

                var report = Assert.Single(reported);
                Assert.Equal(mainPath, report.Path);
                Assert.Same(failure, report.Exception);

                // Invariant #2: silent-clock fallback survives the report.
                Assert.Null(prepared.MainBackground);
                Assert.Single(prepared.ChipSoundsByWavId);
                Assert.Same(chipSound.Object, prepared.ChipSoundsByWavId["01"]);

                prepared.Dispose();
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncDefaultProfileThrowingFailureReporter_ShouldNotFailPreparation()
        {
            var directory = CreateTempDirectory();
            try
            {
                var corruptChip = CreateSource(directory, "corrupt.wav");
                var healthyChip = CreateSource(directory, "healthy.wav");
                var healthySound = new Mock<ISound>();

                // Logging providers can throw (M.E.L rethrows them as AggregateException);
                // a failing report must not turn a skipped sound into a failed preparation.
                var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    null,
                    Array.Empty<string>(),
                    new Dictionary<string, string>
                    {
                        ["01"] = corruptChip,
                        ["02"] = healthyChip,
                    },
                    new PlaybackModifiers(100, 0),
                    processor: null,
                    cache: null,
                    progress: null,
                    CancellationToken.None,
                    path => path == corruptChip
                        ? throw new InvalidOperationException("Simulated corrupt chip")
                        : healthySound.Object,
                    (artifact, path) => throw new InvalidOperationException(
                        "Prepared factory should not run for default profile."),
                    reportSoundLoadFailure: (path, exception) =>
                        throw new AggregateException("logger provider failed"));

                Assert.Single(prepared.ChipSoundsByWavId);
                Assert.Same(healthySound.Object, prepared.ChipSoundsByWavId["02"]);

                prepared.Dispose();
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public async Task PrepareAsyncDefaultProfileMissingReferencedAudio_ShouldReportEachDistinctMissingPathOnce()
        {
            var directory = CreateTempDirectory();
            try
            {
                var missingShared = Path.GetFullPath(Path.Combine(directory, "missing-shared.wav"));
                var missingChip = Path.GetFullPath(Path.Combine(directory, "missing-chip.wav"));
                var healthyChip = CreateSource(directory, "healthy.wav");
                var healthySound = new Mock<ISound>();
                var reported = new List<(string Path, Exception Exception)>();

                var prepared = await PreparedGameplayAudioSet.PrepareAsync(
                    missingShared,
                    new[] { missingShared },
                    new Dictionary<string, string>
                    {
                        ["01"] = missingShared,
                        ["02"] = missingChip,
                        ["03"] = healthyChip,
                        ["04"] = " ",
                    },
                    new PlaybackModifiers(100, 0),
                    processor: null,
                    cache: null,
                    progress: null,
                    CancellationToken.None,
                    path => healthySound.Object,
                    (artifact, path) => throw new InvalidOperationException(
                        "Prepared factory should not run for default profile."),
                    reportSoundLoadFailure: (path, exception) =>
                        reported.Add((path, exception)));

                // Absent referenced files never reach the loader, so each
                // distinct missing path is reported once up front; the same
                // missing file referenced by main BGM, scheduled BGM, and a
                // chip yields a single report, and blank paths stay quiet.
                Assert.Equal(2, reported.Count);
                Assert.All(reported, r => Assert.IsType<FileNotFoundException>(r.Exception));
                Assert.Contains(reported, r => r.Path == missingShared);
                Assert.Contains(reported, r => r.Path == missingChip);

                // Nonfatal fallback holds: only the healthy chip is published.
                Assert.Null(prepared.MainBackground);
                Assert.Empty(prepared.ScheduledBgmBySourcePath);
                var chip = Assert.Single(prepared.ChipSoundsByWavId);
                Assert.Equal("03", chip.Key);
                Assert.Same(healthySound.Object, chip.Value);

                prepared.Dispose();
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private static string CreateSource(string directory, string name)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllBytes(path, new byte[] { 1 });
            return Path.GetFullPath(path);
        }

    }
}
