using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Offline;

/// <summary>
/// Render-mode failure loudness (HPA-1019): a required chart sound or current
/// preview failure reaches the sticky capture failure, while live skip/fallback
/// stays unchanged and optional skin silence is still allowed.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OfflineSoundFailureTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(
        Path.GetTempPath(),
        "hpa1019-failures-" + Guid.NewGuid().ToString("N"));

    public OfflineSoundFailureTests()
    {
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public async Task PreparedSet_WithMissingReferencedPath_WhenRender_ShouldBeFatal()
    {
        var reported = new List<string>();
        var missingPath = Path.Combine(_tempDirectory, "missing.wav");

        var exception = await Assert.ThrowsAsync<AudioPreparationException>(() =>
            PreparedGameplayAudioSet.PrepareAsync(
                mainBackgroundPath: missingPath,
                scheduledBgmSourcePaths: Array.Empty<string>(),
                chipSourcePathsByWavId: new Dictionary<string, string>(),
                modifiers: new PlaybackModifiers(100, 0),
                processor: null,
                cache: null,
                progress: null,
                cancellationToken: CancellationToken.None,
                reportSoundLoadFailure: (path, _) => reported.Add(path),
                failOnLoadError: true));

        Assert.Contains(missingPath, reported);
        Assert.Contains("missing", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PreparedSet_WithMissingReferencedPath_WhenLive_ShouldKeepSilentSkip()
    {
        var missingPath = Path.Combine(_tempDirectory, "missing.wav");
        var reported = new List<string>();

        var set = await PreparedGameplayAudioSet.PrepareAsync(
            mainBackgroundPath: missingPath,
            scheduledBgmSourcePaths: Array.Empty<string>(),
            chipSourcePathsByWavId: new Dictionary<string, string>(),
            modifiers: new PlaybackModifiers(100, 0),
            processor: null,
            cache: null,
            progress: null,
            cancellationToken: CancellationToken.None,
            defaultSoundLoader: _ => throw new InvalidOperationException("must not load"),
            preparedSoundFactory: (_, _) => throw new InvalidOperationException("must not create"),
            reportSoundLoadFailure: (path, _) => reported.Add(path),
            failOnLoadError: false);

        Assert.Null(set.MainBackground);
        Assert.Contains(missingPath, reported);
        set.Dispose();
    }

    [Fact]
    public async Task PreparedSet_WithDecodeFailure_WhenRender_ShouldPropagateOriginalCause()
    {
        var sourcePath = Path.Combine(_tempDirectory, "chip.wav");
        File.WriteAllBytes(sourcePath, new byte[] { 1, 2, 3 });

        var exception = await Assert.ThrowsAsync<AudioPreparationException>(() =>
            PreparedGameplayAudioSet.PrepareAsync(
                mainBackgroundPath: null,
                scheduledBgmSourcePaths: Array.Empty<string>(),
                chipSourcePathsByWavId: new Dictionary<string, string> { ["01"] = sourcePath },
                modifiers: new PlaybackModifiers(100, 0),
                processor: null,
                cache: null,
                progress: null,
                cancellationToken: CancellationToken.None,
                defaultSoundLoader: _ => throw new InvalidDataException("corrupt chip"),
                preparedSoundFactory: (_, _) => throw new InvalidOperationException("must not create"),
                failOnLoadError: true));

        Assert.IsType<InvalidDataException>(exception.InnerException);
        Assert.Contains("corrupt chip", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GameplayPrepare_WhenRenderDecodeFails_ShouldThrowWithoutReportingFromTheWorker()
    {
        var sourcePath = Path.Combine(_tempDirectory, "prepared.wav");
        File.WriteAllBytes(sourcePath, new byte[] { 1, 2, 3 });
        var factory = new FailingSoundFactory();
        var chart = new DTXMania.Game.Lib.Song.Components.ParsedChart("prepared.dtx")
        {
            Bpm = 120.0,
            BackgroundAudioPath = sourcePath
        };

        var exception = Assert.Throws<AudioPreparationException>(() =>
            GameplayAudioSession.Prepare(
                chart,
                fallbackChartPath: null,
                DTXMania.Game.Lib.Config.DrumsNoteDisplayStyle.Lanes,
                new PlaybackModifiers(100, 0),
                NullLogger.Instance,
                progress: null!,
                publishChart: (_, _) => { },
                audioVariantProcessorFactory: null,
                audioVariantCacheFactory: null,
                cancellationToken: CancellationToken.None,
                soundFactory: factory));

        // Reporting is stage-scope-owned: a retired activation must not poison an
        // unrelated capture from the preparation worker.
        Assert.Empty(factory.ReportedPaths);
        Assert.IsType<InvalidDataException>(exception.InnerException);
    }

    [Fact]
    public void ReportCaptureAudioFailure_WhenCalledWithASoundLoadError_ShouldForwardItsPath()
    {
        var factory = new FailingSoundFactory();

        PerformanceStage.ReportCaptureAudioFailure(
            factory,
            new AudioPreparationException(
                "chip failed",
                new SoundLoadException("chart/chip.wav", "decode failed")));

        Assert.Contains("chart/chip.wav", factory.ReportedPaths);
    }

    [Fact]
    public async Task CurrentScopePreparationFailure_ShouldReportToTheCapture()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new FailingSoundFactory();

        var run = scope.Run<object?>(
            _ => throw new InvalidDataException("decode failed"),
            _ => { },
            ex => PerformanceStage.ReportCaptureAudioFailure(factory, ex));
        await run;
        scope.Drain();

        Assert.Single(factory.ReportedPaths);
    }

    [Fact]
    public async Task RetiredPreparationFailure_ShouldNotReachTheCapture()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new FailingSoundFactory();
        using var release = new ManualResetEventSlim(false);

        var run = scope.Run<object?>(
            _ =>
            {
                release.Wait(TimeSpan.FromSeconds(5));
                throw new InvalidDataException("decode failed after retirement");
            },
            _ => { },
            ex => PerformanceStage.ReportCaptureAudioFailure(factory, ex));

        // The stage deactivates while the decode is still running; its failure
        // arrives afterwards and must be dropped with the retired scope.
        scope.Retire();
        release.Set();
        await run;
        scope.Drain();

        Assert.Empty(factory.ReportedPaths);
    }

    [Fact]
    public void ResourceManager_WhenRenderDecodeFails_ShouldReportAndThrowInsteadOfSilentPcm()
    {
        var sourcePath = Path.Combine(_tempDirectory, "broken.wav");
        File.WriteAllText(sourcePath, "broken");
        var factory = new FailingSoundFactory();
        using var manager = CreateManager(factory);

        var exception = Assert.Throws<InvalidDataException>(() => manager.LoadSound(sourcePath));

        Assert.Contains("decode failed", exception.Message, StringComparison.Ordinal);
        Assert.Contains(sourcePath, factory.ReportedPaths);
    }

    [Fact]
    public void ResourceManager_WhenLiveDecodeFails_ShouldKeepSilentFallback()
    {
        var sourcePath = Path.Combine(_tempDirectory, "broken-live.wav");
        File.WriteAllText(sourcePath, "broken");
        var factory = new FailingSoundFactory { AllowsSilentLoadFallback = true };
        using var manager = CreateManager(factory);

        var sound = manager.LoadSound(sourcePath);

        Assert.NotNull(sound);
        Assert.Contains(sourcePath, factory.ReportedPaths);
    }

    [Fact]
    public void ResourceManager_WhenOptionalSkinSoundIsMissing_ShouldKeepSilentFallbackInRenderMode()
    {
        var factory = new FailingSoundFactory { AllowsSilentLoadFallback = false };
        using var manager = CreateManager(factory);

        var sound = manager.LoadSound("Sounds/absent-optional.wav");

        Assert.NotNull(sound);
        Assert.Empty(factory.ReportedPaths);
    }

    [Fact]
    public void CaptureSession_WhenLoadFailedBeforeStart_ShouldIgnoreItAndStart()
    {
        var clock = new FixedFrameClock();
        var session = CreateSession(clock, new FakeEncoder());

        session.ReportFatalFailure("preview audio could not be decoded");
        session.ConsumeGameThreadFailures();

        Assert.Equal(OfflineCaptureState.Ready, session.GetSnapshot().State);
        var start = session.StartCapture();
        Assert.True(start.Success, start.Error);
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);
    }

    [Fact]
    public void CaptureSession_WhenRequiredLoadFailsDuringCapture_ShouldFailAndStopReportsCause()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());

        session.ReportFatalFailure("chip decode failed");
        session.ConsumeGameThreadFailures();

        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.True(encoder.Aborted);
        var stop = session.StopCapture();
        Assert.False(stop.Success);
        Assert.Contains("chip decode failed", stop.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void WorkerFailure_WhenCommittedAfterTheReport_ShouldNotPublishAStaleCapturingState()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);

        // Worker reports while the game thread's commit already observed Capturing.
        session.ReportFatalFailure("worker audio failure");
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);
        Assert.False(encoder.Aborted);

        session.CommitCapturedFrame();
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);
        Assert.Equal(1, session.GetSnapshot().CapturedFrameCount);
        Assert.True(clock.CompleteDraw());

        // The game-thread consumption owns the Failed publication and abort.
        session.ConsumeGameThreadFailures();
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.Equal(1, session.GetSnapshot().CapturedFrameCount);
        Assert.True(encoder.Aborted);

        // A commit already in flight can no longer append to the failed capture.
        session.CommitCapturedFrame();
        Assert.Equal(1, session.GetSnapshot().CapturedFrameCount);
    }

    [Fact]
    public async Task WorkerFailure_AttemptedBetweenConsumeAndSeal_ShouldNotInterruptSealing()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        using var postConsumeWindowEntered = new ManualResetEventSlim(false);
        using var reporterContended = new ManualResetEventSlim(false);
        OfflineCaptureSession? session = null;
        session = CreateSession(
            clock,
            encoder,
            sealingRaceGate: () =>
            {
                // Invoked by the consume helper after all consumption/state work
                // (empty queue included), on the stop thread while it still holds
                // the sealing critical section. Hold that window open until the
                // reporting worker has actually failed to acquire the sealing
                // lock. The hook is an argument of the consume call, so moving
                // that call outside the lock moves this gate too: the worker would
                // take the lock immediately, this signal would never arrive, and
                // the test fails instead of observing a merely delayed worker.
                postConsumeWindowEntered.Set();
                Assert.True(
                    reporterContended.Wait(TimeSpan.FromSeconds(5)),
                    "The reporting worker acquired the sealing lock inside the consume→seal window.");
            },
            sealingLockContentionReporter: reporterContended.Set);
        Assert.True(session.StartCapture().Success);
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());

        OfflineCaptureSealResult stop = default;
        Exception? stopError = null;
        var stopThread = new Thread(() =>
        {
            try
            {
                stop = session!.StopCapture();
            }
            catch (Exception ex)
            {
                stopError = ex;
            }
        })
        {
            IsBackground = true
        };
        stopThread.Start();

        Assert.True(postConsumeWindowEntered.Wait(TimeSpan.FromSeconds(5)));
        // Mutation-sensitive: if consumption (and this hook) left the sealing
        // critical section, another thread could acquire the lock here.
        Assert.True(
            session.IsSealingLockHeldByAnotherThreadForTest(),
            "StopCapture reached its consume point without holding the sealing lock.");

        // The worker reports inside the consume→seal window. Its reporting seam
        // signals only after a real failed non-blocking lock acquisition, then
        // blocks until the stop seals.
        using var workerReturned = new ManualResetEventSlim(false);
        var worker = new Thread(() =>
        {
            session!.ReportFatalFailure("late worker failure");
            workerReturned.Set();
        })
        {
            IsBackground = true
        };
        worker.Start();

        // The gate releases only on the reporter-side contention signal, so a
        // successful stop join here proves the failure attempt met the lock.
        Assert.True(stopThread.Join(TimeSpan.FromSeconds(5)), "StopCapture never completed.");
        Assert.Null(stopError);
        Assert.True(workerReturned.Wait(TimeSpan.FromSeconds(5)), "The gated worker never returned.");
        Assert.True(stop.Success, stop.Error);
        Assert.Null(stop.Error);
        Assert.Equal(OfflineCaptureState.Finalizing, session.GetSnapshot().State);

        Assert.NotNull(stop.Capture);
        var finalize = await stop.Capture!.FinalizeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.True(finalize.Success, finalize.Error);
        Assert.Equal(OfflineCaptureState.Done, session.GetSnapshot().State);
        Assert.False(encoder.Aborted);
    }

    [Fact]
    public void WorkerFailure_AfterAnEarlierGameThreadConsume_ShouldStillRejectTheSealingStop()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());

        // The render update already consumed the (empty) queue; the worker's
        // failure lands after that consume but before the stop. The sealing
        // critical section must consume it again; otherwise the stop seals and
        // later discards the failure.
        session.ConsumeGameThreadFailures();
        session.ReportFatalFailure("worker failure between consume and stop");

        var stop = session.StopCapture();

        Assert.False(stop.Success);
        Assert.Contains(
            "worker failure between consume and stop",
            stop.Error,
            StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.True(encoder.Aborted);
    }

    [Fact]
    public void WorkerFailure_WhenSealingBeforeConsumption_ShouldFailTheStopWithTheCause()
    {
        var clock = new FixedFrameClock();
        var encoder = new FakeEncoder();
        var session = CreateSession(clock, encoder);
        Assert.True(session.StartCapture().Success);
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());

        session.ReportFatalFailure("worker audio failure");
        Assert.Equal(OfflineCaptureState.Capturing, session.GetSnapshot().State);

        // Stop consumes the queued failure before it can seal a frame log.
        var stop = session.StopCapture();

        Assert.False(stop.Success);
        Assert.Contains("worker audio failure", stop.Error, StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
        Assert.True(encoder.Aborted);
    }

    [Fact]
    public void LoadSound_WhenTheScopeRetiresDuringTheDecode_ShouldCancelTheDecodeWithoutReporting()
    {
        var scope = new StageBackgroundWorkScope();
        var factory = new CancellingSoundFactory();
        var loader = new StageAssetLoader(
            () => scope,
            () => null,
            NullLogger.Instance,
            factory);
        var path = Path.Combine(_tempDirectory, "preview.ogg");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });

        loader.LoadSound(path, () => true, _ => { });
        Assert.True(factory.DecodeStarted.Wait(TimeSpan.FromSeconds(5)), "The decode never started.");

        // The stage retires the activation while the offline normalizer child is
        // still decoding: the existing scope token must reach the decode so the
        // child is killed, and the resulting cancellation must stay silent (a
        // retired request can never poison an unrelated capture).
        scope.Retire();

        Assert.True(
            factory.DecodeCancelled.Wait(TimeSpan.FromSeconds(5)),
            "The scope retirement did not cancel the offline decode.");
        Assert.Empty(factory.ReportedPaths);
    }

    [Fact]
    public void Fail_WhileCapturing_ShouldAbandonTheAudioLog()
    {
        var clock = new FixedFrameClock();
        var transport = new OfflineSoundTransport(clock, _ => { });
        using var session = CreateSession(clock, new FakeEncoder());
        session.AttachAudioTrack(transport);
        Assert.True(session.StartCapture().Success);
        transport.RecordDecision(
            1,
            OfflineVoiceEventKind.Start,
            ConstantSource(0.5f, 800),
            1f,
            0f,
            loop: false,
            sampleOffset: 0);
        Assert.NotEmpty(transport.SnapshotEvents());

        session.Fail("graphics device was lost");

        // A failed capture never renders its log: recorded events (and their
        // retained PCM) are dropped, and later decisions never append.
        Assert.Empty(transport.SnapshotEvents());
        transport.RecordDecision(
            2,
            OfflineVoiceEventKind.Start,
            ConstantSource(0.5f, 800),
            1f,
            0f,
            loop: false,
            sampleOffset: 0);
        Assert.Empty(transport.SnapshotEvents());
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);
    }

    [Fact]
    public void StopCapture_ShouldHandTheSealedLogToFinalizationWithoutDisposeAbandoningIt()
    {
        var clock = new FixedFrameClock();
        var transport = new OfflineSoundTransport(clock, _ => { });
        var session = CreateSession(clock, new FakeEncoder());
        session.AttachAudioTrack(transport);
        Assert.True(session.StartCapture().Success);
        transport.RecordDecision(
            1,
            OfflineVoiceEventKind.Start,
            ConstantSource(0.5f, 800),
            1f,
            0f,
            loop: false,
            sampleOffset: 0);
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());

        var stop = session.StopCapture();
        Assert.True(stop.Success, stop.Error);
        var sealedEventCount = transport.SnapshotEvents().Count;
        Assert.Equal(1, sealedEventCount);

        // Finalization owns the sealed log: disposing the session (e.g. process
        // teardown while the stop RPC is still muxing) must neither abandon it nor
        // clear the PCM it still needs.
        session.Dispose();

        Assert.Equal(sealedEventCount, transport.SnapshotEvents().Count);
        var mix = transport.RenderMix(1);
        Assert.Equal(0.5f, mix[0], 4);
    }

    [Fact]
    public void OfflineFactory_OptionalFallingBackToSilence_ShouldNotSignalAFailure()
    {
        var clock = new FixedFrameClock();
        var failures = new List<string>();
        var transport = new OfflineSoundTransport(clock, failures.Add);
        var factory = new OfflineGameSoundFactory("ffmpeg-unused", transport);

        var sound = factory.CreateSilent("optional-skin-sound");

        Assert.NotNull(sound);
        Assert.Empty(failures);
        Assert.All(transport.RenderMix(1), sample => Assert.Equal(0.0f, sample));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private static ResourceManager CreateManager(IGameSoundFactory factory)
    {
#pragma warning disable SYSLIB0050
        var graphicsDevice = (GraphicsDevice)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(GraphicsDevice));
#pragma warning restore SYSLIB0050
        return new ResourceManager(graphicsDevice, NullLogger<ResourceManager>.Instance, factory);
    }

    private OfflineCaptureSession CreateSession(
        FixedFrameClock clock,
        FakeEncoder encoder,
        Action? sealingRaceGate = null,
        Action? sealingLockContentionReporter = null) =>
        new(
            clock,
            _tempDirectory,
            _ => encoder,
            logger: null,
            sealingRaceGate,
            sealingLockContentionReporter);

    private static OfflineAudioSource ConstantSource(float value, int sampleFrames)
    {
        var pcm = new byte[sampleFrames * 4];
        var sample = (short)Math.Round(value * short.MaxValue);
        for (var i = 0; i < pcm.Length / 2; i++)
        {
            pcm[i * 2] = (byte)(sample & 0xFF);
            pcm[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return OfflineAudioSource.FromS16leStereo48k(pcm);
    }

    private sealed class CancellingSoundFactory : IGameSoundFactory
    {
        public ManualResetEventSlim DecodeStarted { get; } = new(false);

        public ManualResetEventSlim DecodeCancelled { get; } = new(false);

        public List<string> ReportedPaths { get; } = new();

        public bool AllowsSilentLoadFallback => false;

        public DecodedSound Decode(
            string filePath,
            string? sourcePath = null,
            CancellationToken cancellationToken = default)
        {
            DecodeStarted.Set();
            try
            {
                cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
                cancellationToken.ThrowIfCancellationRequested();
                throw new InvalidOperationException("unreachable");
            }
            catch (OperationCanceledException)
            {
                DecodeCancelled.Set();
                throw;
            }
        }

        public ISound Create(DecodedSound decoded, string sourcePath) =>
            throw new InvalidOperationException("unreachable");

        public ISound? CreateSilent(string sourcePath) => null;

        public void ReportLoadFailure(string sourcePath, Exception exception) =>
            ReportedPaths.Add(sourcePath);
    }

    private sealed class FailingSoundFactory : IGameSoundFactory
    {
        public bool AllowsSilentLoadFallback { get; init; }

        public List<string> ReportedPaths { get; } = new();

        public DecodedSound Decode(
            string filePath,
            string? sourcePath = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidDataException("decode failed");

        public ISound Create(DecodedSound decoded, string sourcePath) =>
            throw new InvalidOperationException("render did not reach create");

        public ISound? CreateSilent(string sourcePath) => Mock.Of<ISound>();

        public void ReportLoadFailure(string sourcePath, Exception exception) =>
            ReportedPaths.Add(sourcePath);
    }

    private sealed class FakeEncoder : IVideoFrameEncoder
    {
        public bool Aborted { get; private set; }

        public void WriteFrame(RenderTarget2D renderTarget)
        {
        }

        public Task FinalizeAsync(
            TimeSpan timeout,
            CancellationToken cancellationToken,
            IOfflineAudioTrack? audioTrack = null,
            long frameCount = 0) => Task.CompletedTask;

        public void Abort()
        {
            Aborted = true;
        }

        public void Dispose()
        {
        }
    }
}
