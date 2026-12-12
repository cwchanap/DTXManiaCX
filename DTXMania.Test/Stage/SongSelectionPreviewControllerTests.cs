#nullable enable

using System;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework.Audio;
using Moq;
using Xunit;
using DTXMania.Test.Helpers;
using static DTXMania.Test.Stage.SongSelectionStageTestFactory;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage;

// HPA-802: constructor-built tests for the extracted preview controller. The
// controller owns only audio facts (managed sound/instance references, the
// ordinary rest-gated start, stopped prepared playback, playback state and elapsed
// time); no songs, browse nodes or UI. The stage keeps selection facts and
// recorder-facing APIs.
//
// HPA-802 review round 1: no test reaches into the controller's private fields.
// MonoGame's SoundEffectInstance cannot be constructed headlessly, so tests use
// the internal instance-creation delegate seam (production keeps the
// three-argument constructor) to drive the real load/rest/start/stop paths with
// fake ISound/ISoundInstance mocks. HPA-1224: ordinary previews load through a
// FakeBackgroundAssetLoader that each test completes by hand.
[Trait("Category", "Unit")]
public sealed class SongSelectionPreviewControllerTests
{
    private static SongSelectionPreviewController CreateController(
        Mock<IResourceManager>? resourceManager = null,
        Mock<ILogger>? logger = null,
        Func<ISound?, ISoundInstance?>? createInstance = null,
        FakeBackgroundAssetLoader? loader = null)
    {
        var rm = resourceManager;
        return new SongSelectionPreviewController(
            rm == null ? (Func<IResourceManager?>)(() => null) : () => rm.Object,
            loader,
            logger?.Object ?? NullLogger.Instance,
            createInstance ?? (_ => null));
    }

    private const double PreviewWait = SongSelectionUILayout.Timing.PreviewSoundWaitSeconds;

    /// <summary>Requests a preview, rests for the full wait and returns the issued load.</summary>
    private static FakeBackgroundAssetLoader.SoundRequest RestUntilLoadRequested(
        SongSelectionPreviewController controller, FakeBackgroundAssetLoader loader, string path)
    {
        controller.RequestPreview(path);
        controller.Update(PreviewWait);
        return Assert.Single(loader.SoundRequests, r => r.Path == path);
    }

    private static Mock<ISound> SetupSuccessfulLoad(Mock<IResourceManager> resourceManager, string path)
    {
        var sound = new Mock<ISound>();
        var soundObj = sound.Object;
        resourceManager.Setup(x => x.TryLoadSound(path, out soundObj)).Returns(true);
        return sound;
    }

    /// <summary>
    /// Drives the real preparation flow: LoadStopped publishes Prepared, then the
    /// explicit start runs the full production start path against the fake
    /// instance supplied by the seam. A non-null <paramref name="startFailure"/>
    /// makes the seam throw, exercising the real failed-start path. The loaded
    /// sound mock is returned so release behavior can be verified directly.
    /// </summary>
    private static (SongSelectionPreviewController Controller, Mock<ISoundInstance> Instance, Mock<ISound> Sound)
        CreatePlayingPreparation(
            Mock<IResourceManager>? resourceManager = null,
            Mock<ILogger>? logger = null,
            string path = "/songs/prepared.ogg",
            SoundState initialState = SoundState.Playing,
            Exception? startFailure = null)
    {
        var rm = resourceManager ?? new Mock<IResourceManager>();
        var sound = SetupSuccessfulLoad(rm, path);
        var instance = new Mock<ISoundInstance>();
        instance.SetupGet(x => x.State).Returns(initialState);
        var controller = CreateController(
            rm,
            logger,
            loadedSound =>
            {
                if (startFailure != null)
                    throw startFailure;
                return ReferenceEquals(loadedSound, sound.Object) ? instance.Object : null;
            });

        Assert.True(controller.LoadStopped(path));
        var start = controller.StartPrepared();
        if (startFailure == null)
        {
            Assert.True(start.Success);
            Assert.Equal(SongSelectionPreviewState.Playing, controller.PreparedState);
        }
        return (controller, instance, sound);
    }

    #region Ordinary rest-gated start (RequestPreview + Update, HPA-1224)

    [Fact]
    public void RequestPreview_ShouldNotLoadUntilCursorRestsForPreviewWait()
    {
        var loader = new FakeBackgroundAssetLoader();
        var controller = CreateController(loader: loader);

        controller.RequestPreview("/songs/preview.ogg");
        controller.Update(PreviewWait - 0.01);

        Assert.True(controller.IsWaitingForRest);
        Assert.Empty(loader.SoundRequests);

        controller.Update(0.01);

        Assert.False(controller.IsWaitingForRest);
        Assert.Equal("/songs/preview.ogg", Assert.Single(loader.SoundRequests).Path);

        // The wait fires once; later updates do not load again.
        controller.Update(PreviewWait);
        Assert.Single(loader.SoundRequests);
    }

    [Fact]
    public void RequestPreview_WhenListMovesDuringWait_ShouldRestartWait()
    {
        var loader = new FakeBackgroundAssetLoader();
        var controller = CreateController(loader: loader);

        controller.RequestPreview("/songs/preview.ogg");
        controller.Update(PreviewWait - 0.1);
        controller.Update(0.05, isListMoving: true);
        controller.Update(PreviewWait - 0.1);
        Assert.Empty(loader.SoundRequests);

        controller.Update(0.1);
        Assert.Single(loader.SoundRequests);
    }

    [Fact]
    public void RequestPreview_WhenLoadCompletes_ShouldPlayLoopedAtPreviewVolume()
    {
        var loader = new FakeBackgroundAssetLoader();
        var sound = new Mock<ISound>();
        var instance = new Mock<ISoundInstance>();
        var controller = CreateController(loader: loader,
            createInstance: loaded => ReferenceEquals(loaded, sound.Object) ? instance.Object : null);

        var request = RestUntilLoadRequested(controller, loader, "/songs/preview.ogg");
        Assert.True(request.Complete(sound.Object));

        Assert.True(controller.HasLoadedSound);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        instance.VerifySet(x => x.Volume = SongSelectionUILayout.Audio.PreviewSoundVolume);
        instance.VerifySet(x => x.IsLooped = true);
        instance.Verify(x => x.Play(), Times.Once);
    }

    [Fact]
    public void RequestPreview_WhenListStartsMovingDuringDecode_ShouldDropSoundAndReloadAtRest()
    {
        var loader = new FakeBackgroundAssetLoader();
        var sound = new Mock<ISound>();
        var instance = new Mock<ISoundInstance>();
        var controller = CreateController(loader: loader,
            createInstance: loaded => ReferenceEquals(loaded, sound.Object) ? instance.Object : null);
        var inFlight = RestUntilLoadRequested(controller, loader, "/songs/preview.ogg");

        // The list starts moving before the decode lands; it completes mid-scroll.
        controller.Update(0.016, isListMoving: true);
        Assert.False(inFlight.Complete(sound.Object));
        Assert.False(controller.HasLoadedSound);
        instance.Verify(x => x.Play(), Times.Never);
        Assert.True(controller.IsWaitingForRest);

        // A reversal stops on the same song: once rested, it loads again and plays.
        controller.Update(PreviewWait);
        Assert.Equal(2, loader.SoundRequests.Count);
        Assert.Equal("/songs/preview.ogg", loader.SoundRequests[1].Path);
        Assert.True(loader.SoundRequests[1].Complete(sound.Object));
        instance.Verify(x => x.Play(), Times.Once);
    }

    [Fact]
    public void RequestPreview_WhenSelectionMovesBeforeDecodeCompletes_ShouldDropLateSound()
    {
        var loader = new FakeBackgroundAssetLoader();
        var createCalls = 0;
        var controller = CreateController(loader: loader, createInstance: _ =>
        {
            createCalls++;
            return null;
        });

        var stale = RestUntilLoadRequested(controller, loader, "/songs/a.ogg");
        controller.RequestPreview("/songs/b.ogg");

        Assert.False(stale.Complete(new Mock<ISound>().Object));
        Assert.False(controller.HasLoadedSound);
        Assert.Equal(0, createCalls);
    }

    [Fact]
    public void RequestPreview_WhenReplacingPlayingPreview_ShouldStopAndReleaseItOnce()
    {
        var loader = new FakeBackgroundAssetLoader();
        var sound = new Mock<ISound>();
        var instance = new Mock<ISoundInstance>();
        instance.SetupGet(x => x.State).Returns(SoundState.Playing);
        var controller = CreateController(loader: loader, createInstance: _ => instance.Object);
        RestUntilLoadRequested(controller, loader, "/songs/a.ogg").Complete(sound.Object);

        controller.RequestPreview("/songs/b.ogg");
        controller.RequestPreview("/songs/c.ogg");

        instance.Verify(x => x.Stop(), Times.Once);
        instance.Verify(x => x.Dispose(), Times.Once);
        sound.Verify(x => x.RemoveReference(), Times.Once);
        Assert.False(controller.HasLoadedSound);
    }

    [Fact]
    public void RequestPreview_WhenDecodeFails_ShouldStaySilent()
    {
        var loader = new FakeBackgroundAssetLoader();
        var createCalls = 0;
        var controller = CreateController(loader: loader, createInstance: _ =>
        {
            createCalls++;
            return null;
        });

        Assert.True(RestUntilLoadRequested(controller, loader, "/songs/bad.ogg").Complete(null));

        Assert.False(controller.HasLoadedSound);
        Assert.Equal(0, createCalls);
    }

    [Fact]
    public void RequestPreview_WithoutLoader_ShouldNeverLoad()
    {
        var resourceManager = new Mock<IResourceManager>(MockBehavior.Strict);
        var controller = CreateController(resourceManager);

        controller.RequestPreview("/songs/preview.ogg");
        controller.Update(PreviewWait * 2);

        Assert.False(controller.HasLoadedSound);
        resourceManager.VerifyNoOtherCalls();
    }

    [Fact]
    public void Update_WhenNotArmed_ShouldNotStartOrChangeState()
    {
        var resourceManager = new Mock<IResourceManager>();
        var sound = SetupSuccessfulLoad(resourceManager, "/songs/prepared.ogg");
        var createCalls = 0;
        var controller = CreateController(resourceManager, createInstance: _ =>
        {
            createCalls++;
            return null;
        });
        Assert.True(controller.LoadStopped("/songs/prepared.ogg"));

        controller.Update(PreviewWait);

        Assert.Equal(0, createCalls);
        sound.Verify(x => x.CreateInstance(), Times.Never);
        Assert.Equal(SongSelectionPreviewState.Prepared, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
    }

    [Fact]
    public void RequestPreview_WhenCreateInstanceThrows_ShouldLogWarningOnceAndNotRetry()
    {
        var logger = new Mock<ILogger>();
        var failure = new InvalidOperationException("audio device lost");
        var loader = new FakeBackgroundAssetLoader();
        var sound = new Mock<ISound>();
        var createCalls = 0;
        var controller = CreateController(
            logger: logger,
            loader: loader,
            createInstance: _ =>
            {
                createCalls++;
                throw failure;
            });

        RestUntilLoadRequested(controller, loader, "/songs/preview.ogg").Complete(sound.Object);
        controller.Update(PreviewWait);

        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) =>
                    state.ToString()!.Contains("Song preview playback failed", StringComparison.Ordinal)),
                It.Is<Exception?>(e => ReferenceEquals(e, failure)),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
        Assert.Equal(1, createCalls);
        Assert.Single(loader.SoundRequests);
    }

    #endregion

    #region Replacement and mode enforcement (HPA-802 review round 1)

    // The controller is single-voice: LoadStopped while a previous preview is still
    // playing must stop/dispose that instance before publishing the new preparation.
    [Fact]
    public void LoadStopped_WhenReplacingPlayingPreview_ShouldStopAndDisposePreviousInstance()
    {
        var resourceManager = new Mock<IResourceManager>();
        var soundA = SetupSuccessfulLoad(resourceManager, "/songs/a.ogg");
        SetupSuccessfulLoad(resourceManager, "/songs/b.ogg");
        var instanceA = new Mock<ISoundInstance>();
        instanceA.SetupGet(x => x.State).Returns(SoundState.Playing);
        var controller = CreateController(
            resourceManager,
            createInstance: loadedSound => ReferenceEquals(loadedSound, soundA.Object) ? instanceA.Object : null);

        Assert.True(controller.LoadStopped("/songs/a.ogg"));
        var start = controller.StartPrepared();
        Assert.True(start.Success);

        Assert.True(controller.LoadStopped("/songs/b.ogg"));

        instanceA.Verify(x => x.Stop(), Times.Once);
        instanceA.Verify(x => x.Dispose(), Times.Once);
        soundA.Verify(x => x.RemoveReference(), Times.Once);
        Assert.Equal(SongSelectionPreviewState.Prepared, controller.PreparedState);
    }

    [Fact]
    public void RequestPreview_WhenReplacingStoppedPreparation_ShouldResumeOrdinaryModeInsteadOfReportingPrepared()
    {
        var resourceManager = new Mock<IResourceManager>();
        var soundA = SetupSuccessfulLoad(resourceManager, "/songs/a.ogg");
        var soundB = new Mock<ISound>();
        var instanceB = new Mock<ISoundInstance>();
        var loader = new FakeBackgroundAssetLoader();
        var controller = CreateController(
            resourceManager,
            loader: loader,
            createInstance: loadedSound => ReferenceEquals(loadedSound, soundB.Object) ? instanceB.Object : null);

        Assert.True(controller.LoadStopped("/songs/a.ogg"));

        RestUntilLoadRequested(controller, loader, "/songs/b.ogg").Complete(soundB.Object);

        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
        instanceB.Verify(x => x.Play(), Times.Once);
        soundA.Verify(x => x.RemoveReference(), Times.Once);
    }

    #endregion

    #region Stopped preparation (LoadStopped)

    [Fact]
    public void LoadStopped_WhenLoadSucceeds_ShouldPublishPreparedStateAndKeepSilent()
    {
        var resourceManager = new Mock<IResourceManager>();
        SetupSuccessfulLoad(resourceManager, "/songs/prepared.ogg");
        var createCalls = 0;
        var controller = CreateController(resourceManager, createInstance: _ =>
        {
            createCalls++;
            return null;
        });

        var result = controller.LoadStopped("/songs/prepared.ogg");

        Assert.True(result);
        Assert.True(controller.HasLoadedSound);
        Assert.Equal(SongSelectionPreviewState.Prepared, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
        Assert.Equal(0, createCalls);

        // Prepared mode never auto-starts after the ordinary delay.
        controller.Update(PreviewWait * 2);
        Assert.Equal(0, createCalls);
        Assert.Equal(SongSelectionPreviewState.Prepared, controller.PreparedState);
    }

    [Fact]
    public void LoadStopped_WhenLoadFails_ShouldStayInNoneState()
    {
        var resourceManager = new Mock<IResourceManager>();
        resourceManager
            .Setup(x => x.TryLoadSound("/songs/bad.ogg", out It.Ref<ISound?>.IsAny))
            .Returns(false);
        var controller = CreateController(resourceManager);

        var result = controller.LoadStopped("/songs/bad.ogg");

        Assert.False(result);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
        Assert.False(controller.HasLoadedSound);
    }

    #endregion

    #region Explicit start (StartPrepared)

    [Fact]
    public void StartPrepared_WhenPrepared_ShouldAssignPreviewVolumeAndLoopAndCountPlaybackFromZero()
    {
        var (controller, instance, _) = CreatePlayingPreparation();

        // The real start path assigned preview volume/looping and played the fake
        // instance; the prepared elapsed time counts actual playback from zero.
        instance.VerifySet(x => x.Volume = SongSelectionUILayout.Audio.PreviewSoundVolume);
        instance.VerifySet(x => x.IsLooped = true);
        instance.Verify(x => x.Play(), Times.Once);
        Assert.Equal(0d, controller.PlayedMs);

        controller.Update(0.5d);
        Assert.Equal(500d, controller.PlayedMs);
    }

    [Fact]
    public void StartPrepared_WhenAlreadyPlaying_ShouldBeIdempotent()
    {
        var (controller, instance, _) = CreatePlayingPreparation();

        var result = controller.StartPrepared();

        Assert.True(result.Success);
        Assert.Null(result.Error);
        instance.Verify(x => x.Play(), Times.Once);
    }

    [Fact]
    public void StartPrepared_WhenPlayingButInstanceStopped_ShouldMarkFailed()
    {
        var (controller, instance, _) = CreatePlayingPreparation();

        instance.SetupGet(x => x.State).Returns(SoundState.Stopped);
        var result = controller.StartPrepared();

        Assert.False(result.Success);
        Assert.Equal("The prepared preview stopped unexpectedly.", result.Error);
        Assert.Equal(SongSelectionPreviewState.Failed, controller.PreparedState);
    }

    [Fact]
    public void StartPrepared_WhenIdle_ShouldReturnNotReadyMessage()
    {
        var controller = CreateController();

        var result = controller.StartPrepared();

        Assert.False(result.Success);
        Assert.Equal("The prepared chart preview is not ready to play.", result.Error);
    }

    [Fact]
    public void StartPrepared_WhenFailed_ShouldReturnNotReadyMessage()
    {
        var (controller, _, _) = CreatePlayingPreparation(startFailure: new InvalidOperationException("device lost"));
        Assert.Equal(SongSelectionPreviewState.Failed, controller.PreparedState);

        var result = controller.StartPrepared();

        Assert.False(result.Success);
        Assert.Equal("The prepared chart preview is not ready to play.", result.Error);
    }

    [Fact]
    public void StartPrepared_WhenInstanceCannotBeCreated_ShouldMarkFailed()
    {
        var resourceManager = new Mock<IResourceManager>();
        var sound = SetupSuccessfulLoad(resourceManager, "/songs/prepared.ogg");
        // The default test seam returns null: the instance cannot be created.
        var controller = CreateController(resourceManager);
        Assert.True(controller.LoadStopped("/songs/prepared.ogg"));

        var result = controller.StartPrepared();

        Assert.False(result.Success);
        Assert.Equal("The prepared chart preview instance could not be created.", result.Error);
        Assert.Equal(SongSelectionPreviewState.Failed, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);

        // Elapsed time never accumulates outside actual playback.
        controller.Update(1d);
        Assert.Equal(0d, controller.PlayedMs);
    }

    [Fact]
    public void StartPrepared_WhenCreateInstanceThrows_ShouldLogWarningOnceAndMarkFailed()
    {
        var logger = new Mock<ILogger>();
        var failure = new InvalidOperationException("device lost");
        var (controller, instance, _) = CreatePlayingPreparation(logger: logger, startFailure: failure);

        // The start attempt above ran the real failed-start path exactly once.
        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) =>
                    state.ToString()!.Contains("Prepared chart preview could not be started", StringComparison.Ordinal)),
                It.Is<Exception?>(e => ReferenceEquals(e, failure)),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
        Assert.Equal(SongSelectionPreviewState.Failed, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
        instance.Verify(x => x.Dispose(), Times.Never);
    }

    #endregion

    #region Playback state and elapsed time (Update)

    [Fact]
    public void Update_WhenPlaying_ShouldAccumulateOnlyActualPlaybackAndFailOnStop()
    {
        var (controller, instance, _) = CreatePlayingPreparation();

        controller.Update(0.5);

        Assert.Equal(500d, controller.PlayedMs);
        Assert.Equal(SongSelectionPreviewState.Playing, controller.PreparedState);

        instance.SetupGet(x => x.State).Returns(SoundState.Stopped);
        controller.Update(1d);

        Assert.Equal(500d, controller.PlayedMs);
        Assert.Equal(SongSelectionPreviewState.Failed, controller.PreparedState);
    }

    [Fact]
    public void Update_WhenPlayingWithNegativeDelta_ShouldClampToZero()
    {
        var (controller, _, _) = CreatePlayingPreparation();

        controller.Update(-0.5);

        Assert.Equal(0d, controller.PlayedMs);
        Assert.Equal(SongSelectionPreviewState.Playing, controller.PreparedState);
    }

    [Fact]
    public void Update_WhenUnexpectedStop_ShouldNotAutoRestartOrFallBack()
    {
        var (controller, instance, _) = CreatePlayingPreparation();

        instance.SetupGet(x => x.State).Returns(SoundState.Stopped);
        controller.Update(1d);
        controller.Update(PreviewWait * 2);

        // Failed previews never restart themselves or fall back to the ordinary
        // delayed start.
        instance.Verify(x => x.Play(), Times.Once);
        Assert.Equal(SongSelectionPreviewState.Failed, controller.PreparedState);
    }

    #endregion

    #region Explicit Stop contract

    [Fact]
    public void Stop_WhenPlaying_ShouldStopDisposeReleaseAndReset()
    {
        var (controller, instance, _) = CreatePlayingPreparation();

        controller.Stop();

        instance.Verify(x => x.Stop(), Times.Once);
        instance.Verify(x => x.Dispose(), Times.Once);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
        Assert.False(controller.HasLoadedSound);
    }

    [Fact]
    public void Stop_WhenInstanceNotPlaying_ShouldNotCallStopButStillDispose()
    {
        var (controller, instance, _) = CreatePlayingPreparation();
        instance.SetupGet(x => x.State).Returns(SoundState.Stopped);
        controller.Update(1d);
        Assert.Equal(SongSelectionPreviewState.Failed, controller.PreparedState);

        controller.Stop();

        instance.Verify(x => x.Stop(), Times.Never);
        instance.Verify(x => x.Dispose(), Times.Once);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
    }

    [Fact]
    public void Stop_WhenInstanceStopThrows_ShouldStillDisposeAndRelease()
    {
        var (controller, instance, sound) = CreatePlayingPreparation();
        instance.Setup(x => x.Stop()).Throws(new Exception("stop error"));

        controller.Stop();

        instance.Verify(x => x.Dispose(), Times.Once);
        sound.Verify(x => x.RemoveReference(), Times.Once);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
        Assert.False(controller.HasLoadedSound);
    }

    [Fact]
    public void Stop_WhenInstanceDisposeThrows_ShouldSwallowAndClearInstance()
    {
        var (controller, instance, _) = CreatePlayingPreparation();
        instance.Setup(x => x.Dispose()).Throws(new InvalidOperationException("disposed twice"));

        controller.Stop();
        controller.Stop();

        instance.Verify(x => x.Dispose(), Times.Once);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
    }

    [Fact]
    public void Stop_RepeatedCalls_ShouldReleaseExactlyOnce()
    {
        var (controller, instance, sound) = CreatePlayingPreparation();

        controller.Stop();
        controller.Stop();
        controller.Stop();

        instance.Verify(x => x.Stop(), Times.Once);
        instance.Verify(x => x.Dispose(), Times.Once);
        sound.Verify(x => x.RemoveReference(), Times.Once);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        Assert.Equal(0d, controller.PlayedMs);
    }

    [Fact]
    public void Stop_WhileWaitingForRest_ShouldCancelPendingPreview()
    {
        var loader = new FakeBackgroundAssetLoader();
        var controller = CreateController(loader: loader);
        controller.RequestPreview("/songs/preview.ogg");

        controller.Stop();
        controller.Update(PreviewWait * 2);

        Assert.False(controller.IsWaitingForRest);
        Assert.Empty(loader.SoundRequests);
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
    }

    [Fact]
    public void Stop_WhileDecodeInFlight_ShouldDropLateSound()
    {
        var loader = new FakeBackgroundAssetLoader();
        var controller = CreateController(loader: loader);
        var request = RestUntilLoadRequested(controller, loader, "/songs/preview.ogg");

        controller.Stop();

        Assert.False(request.Complete(new Mock<ISound>().Object));
        Assert.False(controller.HasLoadedSound);
    }

    #endregion

    #region Lazy resource access

    [Fact]
    public void LoadStopped_ShouldResolveResourceManagerLazilyOnlyWhenLoading()
    {
        var calls = 0;
        var resourceManager = new Mock<IResourceManager>();
        var loaded = new Mock<ISound>().Object;
        resourceManager.Setup(x => x.TryLoadSound("/songs/preview.ogg", out loaded)).Returns(true);
        var controller = new SongSelectionPreviewController(
            () => { calls++; return resourceManager.Object; },
            loader: null,
            NullLogger.Instance);

        // Constructor, ordinary requests and Update never resolve the accessor.
        controller.RequestPreview("/songs/preview.ogg");
        controller.Update(PreviewWait * 2);
        Assert.Equal(0, calls);

        Assert.True(controller.LoadStopped("/songs/preview.ogg"));
        Assert.Equal(1, calls);
    }

    // Headless stage: the ordinary preview goes through the stage's asset loader
    // only after the cursor rests, and the stage's real update loop drives it.
    [Fact]
    public void Stage_OrdinaryPreview_ShouldLoadThroughAssetLoaderAfterRest()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hpa1224-headless-stage-{Guid.NewGuid():N}");
        var chartPath = Path.Combine(root, "chart.dtx");
        var previewPath = Path.Combine(root, "preview.wav");

        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(chartPath, "chart");
            File.WriteAllText(previewPath, "preview");
            var loader = new FakeBackgroundAssetLoader();
            var stage = CreateStage(null, createPreviewInstance: null, assetLoader: loader);
            var resourceManager = new Mock<IResourceManager>(MockBehavior.Strict);
            // Skin settings (breadcrumb, playback label) are read from the theme.
            resourceManager.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Empty);
            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            var statusPanel = new SongStatusPanel();
            AttachCoreUi(stage, statusPanel: statusPanel);

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                GetPrivateField<SongListDisplay>(stage, "_songListDisplay")!,
                new SongSelectionChangedEventArgs(
                    CreateNode("song", chartPath, previewFile: "preview.wav"), 0, true));

            Assert.Empty(loader.SoundRequests);

            SetPrivateField(stage, "_currentPhase", DTXMania.Game.Lib.Stage.StagePhase.Normal);
            stage.Update(PreviewWait + 0.1);
            var request = Assert.Single(loader.SoundRequests);
            Assert.Equal(Path.GetFullPath(previewPath), request.Path);

            var sound = new Mock<ISound>();
            Assert.True(request.Complete(sound.Object));
            sound.Verify(x => x.CreateInstance(), Times.Once);
            // The ordinary preview never loads through the resource manager.
            resourceManager.VerifyGet(x => x.CurrentTheme, Times.AtLeastOnce());
            resourceManager.VerifyNoOtherCalls();
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static SongListNode CreateNode(string title, string chartPath, string previewFile)
    {
        var chart = new SongChart
        {
            FilePath = chartPath,
            PreviewFile = previewFile,
            HasDrumChart = true,
            DrumLevel = 5
        };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseChart = chart
        };
    }

    #endregion
}
