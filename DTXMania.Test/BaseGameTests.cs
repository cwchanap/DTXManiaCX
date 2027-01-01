using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Diagnostics.CrashReporting;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.JsonRpc;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;

namespace DTXMania.Test
{
    [Trait("Category", "Unit")]
    [Collection("AppPaths")]
    public class BaseGameTests
    {
        [Fact]
        public void ContentRootDirectory_ShouldBeRootedContentFolderBesideExecutable()
        {
            var root = BaseGame.ContentRootDirectory;

            Assert.True(Path.IsPathRooted(root));
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Content"), root);
            Assert.True(File.Exists(Path.Combine(root, "NotoSerifJP.xnb")));
        }

        [Fact]
        public void ConfigureContentRoot_ShouldRootContentManagerAtContentRootDirectory()
        {
            using var content = new ContentManager(new GameServiceContainer());

            BaseGame.ConfigureContentRoot(content);

            Assert.True(Path.IsPathRooted(content.RootDirectory));
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Content"), content.RootDirectory);
        }

        [Fact]
        public void ConfigureContentRoot_ShouldLetContentManagerOpenFontAssetFromRootedPath()
        {
            using var content = new StreamOpeningContentManager();
            BaseGame.ConfigureContentRoot(content);

            using var stream = content.Open("NotoSerifJP");

            Assert.NotNull(stream);
            Assert.True(stream.CanRead);
            Assert.True(stream.Length > 0);
        }

        private sealed class StreamOpeningContentManager : ContentManager
        {
            public StreamOpeningContentManager()
                : base(new GameServiceContainer())
            {
            }

            public Stream Open(string assetName) => OpenStream(assetName);
        }

        [Fact]
        public void CreateOfflineGraphicsRetrySettings_WhenRejectedSizeIsLarge_ShouldFallBackToVirtualSize()
        {
            var settings = new GraphicsSettings
            {
                Width = 7680,
                Height = 4320,
                IsFullscreen = true,
                VSync = false,
                MultiSampleCount = 4
            };

            var retry = BaseGame.CreateOfflineGraphicsRetrySettings(settings);

            Assert.NotNull(retry);
            Assert.Equal(GameConstants.Display.VirtualWidth, retry.Width);
            Assert.Equal(GameConstants.Display.VirtualHeight, retry.Height);
            Assert.True(retry.IsFullscreen);
            Assert.False(retry.VSync);
            Assert.Equal(4, retry.MultiSampleCount);
        }

        [Fact]
        public void CreateOfflineGraphicsRetrySettings_WhenSettingsAlreadyMatchFallback_ShouldReturnNull()
        {
            var settings = new GraphicsSettings
            {
                Width = GameConstants.Display.VirtualWidth,
                Height = GameConstants.Display.VirtualHeight,
                IsFullscreen = false,
                VSync = false,
                MultiSampleCount = 0
            };

            Assert.Null(BaseGame.CreateOfflineGraphicsRetrySettings(settings));
        }

        [Theory]
        [InlineData(false, true, false)]
        [InlineData(false, false, true)]
        [InlineData(true, true, false)]
        [InlineData(true, false, false)]
        public void ShouldUseFixedTimeStep_ShouldDrawPerRefreshOnlyForLivePlayWithVSync(
            bool offlineRenderMode,
            bool vsync,
            bool expected)
        {
            Assert.Equal(expected, BaseGame.ShouldUseFixedTimeStep(offlineRenderMode, vsync));
        }

        [Fact]
        public void PublishConfigurationContext_ShouldUseOnlyApprovedConcreteFields()
        {
            var diagnostics = new RecordingGameCrashDiagnostics();
            var config = new ConfigData
            {
                ScreenWidth = 1920,
                ScreenHeight = 1080,
                FullScreen = true,
                VSyncWait = false,
                NoFail = true,
                EnableGameApi = true,
                GameApiKey = "must-not-appear",
                SkinPath = @"C:\Secret\Skin"
            };
            config.SongRoots[0] = @"C:\Secret\Songs";
            config.KeyBindings["Snare"] = 1;
            config.AutoPlayLanes.Add(4);
            config.AutoPlayLanes.Add(9);

            CrashContextPublisher.PublishConfiguration(diagnostics, config);
            CrashContextPublisher.RegisterSensitivePrefixes(diagnostics, config);

            var snapshot = diagnostics.Contexts.Snapshots.Single(
                item => item.Kind == CrashContextKind.Configuration);
            Assert.Equal(1920, snapshot.Fields["ScreenWidth"]);
            Assert.Equal(1, snapshot.Fields["KeyBindingCount"]);
            Assert.Equal(2, snapshot.Fields["AutoPlayLaneCount"]);
            // Per-lane detail stays unpublished.
            for (var lane = 0; lane < 10; lane++)
            {
                Assert.False(snapshot.Fields.ContainsKey($"AutoPlay.{lane}"));
            }
            Assert.DoesNotContain(
                snapshot.Fields.Values,
                value => value?.ToString()?.Contains("must-not-appear", StringComparison.Ordinal) == true);
            Assert.DoesNotContain(
                snapshot.Fields.Values,
                value => value?.ToString()?.Contains("Secret", StringComparison.Ordinal) == true);
            Assert.Contains(diagnostics.SensitiveData.Paths, path => path == config.SongRoots[0]);
            Assert.Contains(diagnostics.SensitiveData.Paths, path => path == config.SkinPath);
        }

        [Fact]
        public void ReportStartupActivated_ShouldPublishTheCachedStartupMilestone()
        {
            var game = ReflectionHelpers.CreateGame();
            var diagnostics = new RecordingGameCrashDiagnostics();
            SetCrashDiagnostics(game, diagnostics);

            game.ReportStartupActivated();

            var snapshot = Assert.Single(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Startup);
            Assert.Equal(
                StartupMilestone.StartupActivation,
                snapshot.Fields["Milestone"]);
        }

        [Theory]
        [InlineData(0.1, 0.0, false)]
        [InlineData(GameConstants.StageTransition.DebounceDelaySeconds, 0.0, true)]
        [InlineData(2.0, 1.0, true)]
        public void CanPerformStageTransition_ShouldRespectDebounceThreshold(
            double totalGameTime,
            double lastStageTransitionTime,
            bool expected)
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime, lastStageTransitionTime);

            Assert.Equal(expected, game.CanPerformStageTransition());
        }

        [Fact]
        public void LoggerFactory_Getter_ReturnsTheBackingField()
        {
            // Exposed so stages can create typed loggers that survive Release builds. The getter
            // is a thin pass-through to the private _loggerFactory field set in the constructor
            // (which can't run headlessly — it boots MonoGame/SDL — so the field is injected here).
            var game = ReflectionHelpers.CreateGame();
            var factory = new Mock<ILoggerFactory>().Object;
            ReflectionHelpers.SetPrivateField(game, "_loggerFactory", factory);

            Assert.Same(factory, game.LoggerFactory);
        }

        [Fact]
        public void LoggerFactory_ConstructorContract_ShouldRequireInjectedDiagnosticsAndRemoveSelfOwnedFallbacks()
        {
            const BindingFlags constructorFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            Assert.NotNull(typeof(BaseGame).GetConstructor(
                constructorFlags,
                binder: null,
                types: [typeof(IGameCrashDiagnostics)],
                modifiers: null));
            Assert.Null(typeof(BaseGame).GetConstructor(
                constructorFlags,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null));
            Assert.NotNull(typeof(Game1).GetConstructor(
                constructorFlags,
                binder: null,
                types: [typeof(IGameCrashDiagnostics)],
                modifiers: null));
            Assert.Null(typeof(Game1).GetConstructor(
                constructorFlags,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null));
        }

        [Fact]
        public void MarkStageTransition_ShouldCaptureCurrentGameTime()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 3.25, lastStageTransitionTime: 0.0);

            game.MarkStageTransition();

            Assert.Equal(3.25, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void QueueMainThreadAction_ShouldEnqueueAction()
        {
            var game = ReflectionHelpers.CreateGame();
            var context = (IGameContext)game;
            var queue = ReflectionHelpers.GetPrivateField<ConcurrentQueue<Action>>(game, "_mainThreadActions");
            var executed = false;

            context.QueueMainThreadAction(() => executed = true);

            Assert.True(queue.TryDequeue(out var action));
            action();
            Assert.True(executed);
        }

        [Fact]
        public void QueueMainThreadAction_WithNullAction_ShouldThrowArgumentNullException()
        {
            var game = ReflectionHelpers.CreateGame();
            var context = (IGameContext)game;

            Assert.Throws<ArgumentNullException>(() => context.QueueMainThreadAction(null!));
        }

        [Fact]
        public void GameContextAccessors_ShouldExposeAssignedManagers()
        {
            var configManager = CreateConfigManager(new ConfigData());
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = ReflectionHelpers.CreateGame();
            var context = (IGameContext)game;

            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", configManager);
            ReflectionHelpers.SetPrivateField(game, "<InputManager>k__BackingField", inputManager);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager);

            Assert.Same(configManager, game.ConfigManager);
            Assert.Same(inputManager, context.InputManager);
            Assert.Same(graphicsManager, game.GraphicsManager);
            Assert.Same(graphicsManager, context.GraphicsManager);
        }

        [Fact]
        public void CaptureScreenshotAsync_WhenNoPendingRequest_ShouldStorePendingTask()
        {
            var game = ReflectionHelpers.CreateGame();
            var context = (IGameContext)game;

            var task = context.CaptureScreenshotAsync();

            Assert.False(task.IsCompleted);
            var pendingScreenshot = ReflectionHelpers.GetPrivateField<TaskCompletionSource<byte[]?>>(game, "_pendingScreenshot");
            Assert.NotNull(pendingScreenshot);
            Assert.Same(pendingScreenshot!.Task, task);
        }

        [Fact]
        public async Task CaptureScreenshotAsync_WhenRequestAlreadyPending_ShouldReturnCompletedNullTask()
        {
            var game = ReflectionHelpers.CreateGame();
            var context = (IGameContext)game;

            _ = context.CaptureScreenshotAsync();
            var secondRequest = context.CaptureScreenshotAsync();

            Assert.True(secondRequest.IsCompletedSuccessfully);
            Assert.Null(await secondRequest);
        }

        [Fact]
        public async Task IStageGame_CaptureScreenshotAsync_ShouldForwardToSharedPendingSlotAndRejectConcurrentRequest()
        {
            // The explicit IStageGame forward must reach the same _pendingScreenshot slot as the
            // IGameContext path. If BaseGame forgot the forward, the interface default would
            // return a completed null task and the slot would stay empty.
            var game = ReflectionHelpers.CreateGame();
            var stageGame = (IStageGame)game;

            var task = stageGame.CaptureScreenshotAsync();

            Assert.False(task.IsCompleted);
            var pendingScreenshot = ReflectionHelpers.GetPrivateField<TaskCompletionSource<byte[]>>(game, "_pendingScreenshot");
            Assert.NotNull(pendingScreenshot);
            Assert.Same(pendingScreenshot!.Task, task);

            // While the stage-side request is still pending, an API-side request through the
            // other interface must hit the same busy slot and complete synchronously with null.
            var secondRequest = ((IGameContext)game).CaptureScreenshotAsync();

            Assert.True(secondRequest.IsCompletedSuccessfully);
            Assert.Null(await secondRequest);
        }

        [Fact]
        public void CaptureRenderTargetAsPng_WhenRenderTargetIsNull_ShouldReturnNull()
        {
            var method = typeof(BaseGame).GetMethod(
                "CaptureRenderTargetAsPng",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(method);
            var result = (byte[]?)method!.Invoke(null, new object?[] { null });

            Assert.Null(result);
        }

        [Fact]
        public void DisposeManagedResources_WhenGameApiStartupAlreadyCompleted_ShouldClearStartupTaskAndStopServer()
        {
            var game = CreateGameForLifecycle();
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);
            ReflectionHelpers.SetPrivateField(game, "_gameApiStartTask", Task.CompletedTask);

            ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");

            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiStartTask"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiCancellation"));
        }

        [Fact]
        public async Task StartGameApiServerAsync_WhenServerOrCancellationAreMissing_ShouldCompleteWithoutThrowing()
        {
            var game = CreateGameForLifecycle();

            var task = (Task)ReflectionHelpers.InvokePrivateMethod(game, "StartGameApiServerAsync")!;
            await task;

            Assert.True(task.IsCompletedSuccessfully);
        }

        [Fact]
        public async Task StartGameApiServerAsync_WhenCancellationAlreadyRequested_ShouldSwallowOperationCanceledException()
        {
            var game = CreateGameForLifecycle(new ConfigData { GameApiPort = 12345 });
            var gameApi = new Mock<IGameApi>();
            gameApi.SetupGet(api => api.IsRunning).Returns(true);
            using var server = new JsonRpcServer(gameApi.Object, port: 12345);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            var task = (Task)ReflectionHelpers.InvokePrivateMethod(game, "StartGameApiServerAsync")!;
            await task;

            Assert.True(task.IsCompletedSuccessfully);
            Assert.False(server.IsRunning);
        }

        [Fact]
        public async Task StartGameApiServerAsync_WhenServerStartThrows_ShouldSwallowException()
        {
            var game = CreateGameForLifecycle(new ConfigData { GameApiPort = 12346 });
            var gameApi = new Mock<IGameApi>();
            gameApi.SetupGet(api => api.IsRunning).Returns(true);
            var server = new JsonRpcServer(gameApi.Object, port: 12346);
            server.Dispose();
            using var cancellation = new CancellationTokenSource();

            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            var task = (Task)ReflectionHelpers.InvokePrivateMethod(game, "StartGameApiServerAsync")!;
            await task;

            Assert.True(task.IsCompletedSuccessfully);
            Assert.False(server.IsRunning);
        }

        [Fact]
        public async Task StartGameApiServerAsync_WhenServerStartsSuccessfully_ShouldRunServer()
        {
            var game = CreateGameForStartup(new ConfigData { GameApiPort = 12345 });
            var gameApi = new Mock<IGameApi>();
            gameApi.SetupGet(api => api.IsRunning).Returns(true);
            using var server = new JsonRpcServer(gameApi.Object, port: 12345);
            using var cancellation = new CancellationTokenSource();

            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            var task = (Task)ReflectionHelpers.InvokePrivateMethod(game, "StartGameApiServerAsync")!;
            await task;

            Assert.True(task.IsCompletedSuccessfully);
            Assert.True(server.IsRunning);
            Assert.Equal(1, game.StartJsonRpcServerCallCount);
            Assert.Equal(cancellation.Token, game.LastStartJsonRpcServerToken);
        }

        [Fact]
        public async Task StartJsonRpcServerAsync_WhenServerIsDisposed_ShouldSurfaceTheFailure()
        {
            var game = CreateGameForLifecycle(new ConfigData { GameApiPort = 12347 });
            var gameApi = new Mock<IGameApi>();
            gameApi.SetupGet(api => api.IsRunning).Returns(true);
            var server = new JsonRpcServer(gameApi.Object, port: 12347);
            server.Dispose();

            await Assert.ThrowsAnyAsync<Exception>(() => game.StartJsonRpcServerAsync(server, CancellationToken.None));
        }

        [Fact]
        public void CapturePendingScreenshot_WhenRenderTargetIsNull_ShouldReturnNullViaWrapper()
        {
            var game = CreateGameForLifecycle();

            var result = game.CapturePendingScreenshot(null);

            Assert.Null(result);
        }

        [Fact]
        public async Task Draw_WhenGraphicsDeviceIsUnavailable_ShouldCompletePendingScreenshotWithNull()
        {
            var game = CreateGameForLifecycle();
            var pendingScreenshot = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: false, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_pendingScreenshot", pendingScreenshot);

            ReflectionHelpers.InvokePrivateMethod(game, "Draw", new GameTime());

            Assert.True(pendingScreenshot.Task.IsCompletedSuccessfully);
            Assert.Null(await pendingScreenshot.Task);
            Assert.Null(ReflectionHelpers.GetPrivateField<TaskCompletionSource<byte[]?>>(game, "_pendingScreenshot"));
        }

        [Fact]
        public void OnGraphicsSettingsChanged_WhenRenderTargetRecreationFails_ShouldUpdateConfigAndClearRenderTarget()
        {
            var config = new ConfigData { ScreenWidth = 640, ScreenHeight = 480, FullScreen = false, VSyncWait = true };
            var game = CreateGameForLifecycle(config);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);

            var newSettings = new GraphicsSettings
            {
                Width = 1920,
                Height = 1080,
                IsFullscreen = true,
                VSync = false
            };

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "OnGraphicsSettingsChanged",
                null!,
                new GraphicsSettingsChangedEventArgs(new GraphicsSettings { Width = 640, Height = 480 }, newSettings));

            Assert.Equal(1920, config.ScreenWidth);
            Assert.Equal(1080, config.ScreenHeight);
            Assert.True(config.FullScreen);
            Assert.False(config.VSyncWait);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_renderTarget"));
        }

        [Fact]
        public void OnGraphicsDeviceReset_WhenRenderTargetRecreationFails_ShouldClearRenderTarget()
        {
            var config = new ConfigData { ScreenWidth = 1280, ScreenHeight = 720 };
            var game = CreateGameForLifecycle(config);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);

            var ex = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "OnGraphicsDeviceReset", null!, EventArgs.Empty));

            Assert.Null(ex);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_renderTarget"));
        }

        [Fact]
        public void OnGraphicsDeviceLost_ShouldReturnWithoutThrowing()
        {
            var game = CreateGameForLifecycle();

            var ex = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "OnGraphicsDeviceLost", null!, EventArgs.Empty));

            Assert.Null(ex);
        }

        [Fact]
        public void OnGraphicsDeviceLost_WithGraphicsManager_ShouldPublishGraphicsContextAndBreadcrumb()
        {
            var game = CreateGameForLifecycle();
            var diagnostics = new RecordingGameCrashDiagnostics();
            SetCrashDiagnostics(game, diagnostics);
            ReflectionHelpers.SetPrivateField(
                game,
                "_graphicsManager",
                new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));

            var ex = Record.Exception(() =>
                ReflectionHelpers.InvokePrivateMethod(game, "OnGraphicsDeviceLost", null!, EventArgs.Empty));

            Assert.Null(ex);
            Assert.Contains(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Graphics
                    && Equals(item.Fields["DeviceAvailable"], false));
            Assert.Contains(
                diagnostics.Breadcrumbs.Events,
                item => item.EventName == "graphics_device_lost");
        }

        [Fact]
        public void OnGraphicsDeviceLost_DuringOfflineCapture_ShouldFailTheCaptureWithTheCause()
        {
            // HPA-1019: a lost device cannot produce valid capture frames. The
            // draw-time check only sees null/disposed devices, so the session's
            // game-thread failure path must be told about the loss.
            var game = CreateGameForLifecycle();
            var outputDirectory = Path.Combine(
                Path.GetTempPath(),
                "hpa1019-device-loss-" + Guid.NewGuid().ToString("N"));
            using var capture = new OfflineCaptureSession(
                new FixedFrameClock(),
                outputDirectory,
                _ => new CaptureTestEncoder());
            Assert.True(capture.StartCapture().Success, "The capture test session did not start.");
            ReflectionHelpers.SetPrivateField(game, "_offlineCapture", capture);

            ReflectionHelpers.InvokePrivateMethod(game, "OnGraphicsDeviceLost", null!, EventArgs.Empty);

            Assert.Equal(OfflineCaptureState.Failed, capture.GetSnapshot().State);
            var stop = capture.StopCapture();
            Assert.False(stop.Success);
            Assert.Contains("graphics device was lost", stop.Error, StringComparison.Ordinal);
            Directory.Delete(outputDirectory, recursive: true);
        }

        [Fact]
        public void OnGraphicsDeviceReset_WithGraphicsManager_ShouldPublishGraphicsContextAndBreadcrumb()
        {
            var game = CreateGameForLifecycle();
            var diagnostics = new RecordingGameCrashDiagnostics();
            SetCrashDiagnostics(game, diagnostics);
            ReflectionHelpers.SetPrivateField(
                game,
                "_graphicsManager",
                new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);

            var ex = Record.Exception(() =>
                ReflectionHelpers.InvokePrivateMethod(game, "OnGraphicsDeviceReset", null!, EventArgs.Empty));

            Assert.Null(ex);
            Assert.Contains(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Graphics);
            Assert.Contains(
                diagnostics.Breadcrumbs.Events,
                item => item.EventName == "graphics_device_reset");
        }

        [Fact]
        public void ReportStartupFrameRendered_ShouldPublishStartupFirstDrawEndMilestone()
        {
            var game = ReflectionHelpers.CreateGame();
            var diagnostics = new RecordingGameCrashDiagnostics();
            SetCrashDiagnostics(game, diagnostics);

            game.ReportStartupFrameRendered();

            var startup = Assert.Single(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Startup);
            Assert.Equal(
                StartupMilestone.StartupFirstDrawEnd,
                startup.Fields["Milestone"]);
        }

        [Fact]
        public void ReportStartupSummaryAndTitleRequested_ShouldPublishSummaryRequestMilestone()
        {
            var game = ReflectionHelpers.CreateGame();
            var diagnostics = new RecordingGameCrashDiagnostics();
            SetCrashDiagnostics(game, diagnostics);

            game.ReportStartupSummaryAndTitleRequested();

            var startup = Assert.Single(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Startup);
            Assert.Equal(
                StartupMilestone.SummaryRequest,
                startup.Fields["Milestone"]);
        }

        [Fact]
        public void CrashReportInbox_ShouldForwardTheDiagnosticsInboxThroughTheIStageGameSeam()
        {
            // BaseGame overrides the IStageGame.CrashReportInbox default facade so the title
            // stage reaches the inbox wired into its injected IGameCrashDiagnostics through the
            // single IStageGame seam — never the store/launcher/parser/path. The forwarded value
            // must be exactly the diagnostics' inbox instance (production or facade).
            var game = ReflectionHelpers.CreateGame();
            var inboxSentinel = new Mock<ICrashReportInbox>().Object;
            var diagnostics = new Mock<IGameCrashDiagnostics>();
            diagnostics.SetupGet(d => d.CrashReportInbox).Returns(inboxSentinel);
            ReflectionHelpers.SetPrivateField(game, "_gameCrashDiagnostics", diagnostics.Object);

            var forwarded = ((IStageGame)game).CrashReportInbox;

            Assert.Same(inboxSentinel, forwarded);
        }

        [Fact]
        public void OnGraphicsSettingsChanged_ShouldPublishConfigurationGraphicsAndBreadcrumb()
        {
            var config = new ConfigData { ScreenWidth = 640, ScreenHeight = 480, FullScreen = false, VSyncWait = true };
            var game = CreateGameForLifecycle(config);
            var diagnostics = new RecordingGameCrashDiagnostics();
            SetCrashDiagnostics(game, diagnostics);
            ReflectionHelpers.SetPrivateField(
                game,
                "_graphicsManager",
                new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);

            var newSettings = new GraphicsSettings
            {
                Width = 1920,
                Height = 1080,
                IsFullscreen = true,
                VSync = false
            };

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "OnGraphicsSettingsChanged",
                null!,
                new GraphicsSettingsChangedEventArgs(new GraphicsSettings { Width = 640, Height = 480 }, newSettings));

            Assert.Contains(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Configuration);
            Assert.Contains(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Graphics);
            Assert.Contains(
                diagnostics.Breadcrumbs.Events,
                item => item.EventName == "graphics_settings_changed");
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void OnGraphicsSettingsChanged_ShouldApplyFramePacingFromVSync(bool vsync, bool expectedFixedTimeStep)
        {
            var config = new ConfigData { ScreenWidth = 640, ScreenHeight = 480, FullScreen = false, VSyncWait = true };
            var game = CreateGameForLifecycle(config);
            ReflectionHelpers.SetPrivateField(
                game,
                "_graphicsManager",
                new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);
            game.IsFixedTimeStep = !expectedFixedTimeStep;

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "OnGraphicsSettingsChanged",
                null!,
                new GraphicsSettingsChangedEventArgs(
                    new GraphicsSettings { Width = 640, Height = 480 },
                    new GraphicsSettings { Width = 640, Height = 480, VSync = vsync }));

            Assert.Equal(expectedFixedTimeStep, game.IsFixedTimeStep);
        }

        [Fact]
        public void OnGraphicsSettingsChanged_InOfflineRenderModeWithVSyncOff_ShouldKeepVariableTimeStep()
        {
            var config = new ConfigData { ScreenWidth = 640, ScreenHeight = 480, FullScreen = false, VSyncWait = true };
            var game = CreateGameForLifecycle(config);
            ReflectionHelpers.SetPrivateField(
                game,
                "_graphicsManager",
                new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);
            ReflectionHelpers.SetPrivateField(game, "_fixedFrameClock", new FixedFrameClock());
            game.IsFixedTimeStep = true;

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "OnGraphicsSettingsChanged",
                null!,
                new GraphicsSettingsChangedEventArgs(
                    new GraphicsSettings { Width = 640, Height = 480 },
                    new GraphicsSettings { Width = 640, Height = 480, VSync = false }));

            Assert.False(game.IsFixedTimeStep);
        }

        [Fact]
        public void OnGameExiting_WithConcreteConfigManager_ShouldFlushPendingSave()
        {
            // OnGameExiting is a belt-and-suspenders handler that flushes any deferred config
            // write (e.g. scroll-speed) even if the normal stage-deactivation path is skipped.
            var tempDir = Path.Combine(
                AppContext.BaseDirectory, "TestResults", "ongame-exiting-flush",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var configDbPath = Path.Combine(tempDir, "config.db");
            var previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", tempDir);
            try
            {
                var configManager = new ConfigManager(configDbPath);
                configManager.LoadConfig();
                configManager.Set(ConfigSettings.Metronome, true); // mark dirty
                Assert.False(ReadMetronomeFromStore());

                var game = CreateGameForLifecycle();
                ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", configManager);

                ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty);

                Assert.True(ReadMetronomeFromStore());
            }
            finally
            {
                // Release pooled config.db handles before deleting the temp
                // directory (Windows keeps the file locked otherwise).
                SqliteTestPools.ClearForFile(configDbPath);
                Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", previousAppDataRoot);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }

            bool ReadMetronomeFromStore()
            {
                var reloaded = new ConfigManager(configDbPath);
                reloaded.LoadConfig();
                return reloaded.Config.Metronome;
            }
        }

        [Fact]
        public void OnGameExiting_WithMockConfigManager_ShouldNotThrow()
        {
            // When ConfigManager is not the concrete ConfigManager (e.g. a mock), the cast fails
            // and FlushPendingSave is skipped — no crash.
            var game = ReflectionHelpers.CreateGame();
            var mockConfig = new Mock<IConfigManager>();
            mockConfig.SetupGet(c => c.Config).Returns(new ConfigData());
            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", mockConfig.Object);

            var ex = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty));

            Assert.Null(ex);
            mockConfig.Verify(c => c.FlushPendingSave(), Times.Never);
        }

        [Theory]
        [InlineData(false, "ignored", "API disabled")]
        [InlineData(true, null, "API key null")]
        [InlineData(true, "", "API key empty")]
        [InlineData(true, "   ", "API key whitespace")]
        public void TryInitializeGameApi_WhenConfigurationIsInvalid_ShouldLeaveServerStateUnset(
            bool enableGameApi, string? gameApiKey, string testCase)
        {
            var config = new ConfigData { EnableGameApi = enableGameApi, GameApiKey = gameApiKey!, GameApiPort = 12345 };
            var game = CreateGameForLifecycle(config);

            var initialized = Assert.IsType<bool>(ReflectionHelpers.InvokePrivateMethod(game, "TryInitializeGameApi", config));

            Assert.False(initialized, testCase);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiImplementation"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiCancellation"));
        }

        [Fact]
        public void TryInitializeGameApi_WhenConfigurationIsValid_ShouldInitializeServerState()
        {
            var config = new ConfigData { EnableGameApi = true, GameApiKey = "secret-key", GameApiPort = 12345 };
            var game = CreateGameForLifecycle(config);

            var initialized = Assert.IsType<bool>(ReflectionHelpers.InvokePrivateMethod(game, "TryInitializeGameApi", config));

            Assert.True(initialized);
            Assert.IsType<GameApiImplementation>(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiImplementation"));
            Assert.IsType<JsonRpcServer>(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));
            Assert.NotNull(ReflectionHelpers.GetPrivateField<CancellationTokenSource>(game, "_gameApiCancellation"));

            ReflectionHelpers.GetPrivateField<CancellationTokenSource>(game, "_gameApiCancellation")?.Dispose();
            (ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer") as IDisposable)?.Dispose();
        }

        [Fact]
        public void LoadContent_WhenGameApiIsEnabledWithApiKey_ShouldInitializeLifecycleServicesAndQueueApiStartup()
        {
            var config = new ConfigData
            {
                EnableGameApi = true,
                GameApiKey = "secret-key",
                GameApiPort = 12345,
                UseBoxDefSkin = true,
                SkinPath = "Skins/Test"
            };
            var resourceManager = new Mock<IResourceManager>();
            var stageManager = new Mock<IStageManager>();
            var spriteBatch = ReflectionHelpers.CreateUninitialized<SpriteBatch>();
            var startupTask = Task.CompletedTask;
            var game = CreateGameForLoadContent(config, resourceManager.Object, stageManager.Object, spriteBatch);
            game.StartGameApiServerTask = startupTask;

            game.InvokeLoadContent();

            Assert.Same(spriteBatch, ReflectionHelpers.GetPrivateField<object>(game, "_spriteBatch"));
            Assert.Same(resourceManager.Object, game.ResourceManager);
            resourceManager.Verify(value => value.SetUseBoxDefSkin(true), Times.Once);
            resourceManager.Verify(value => value.SetSkinPath("Skins/Test"), Times.Once);
            Assert.Same(stageManager.Object, game.StageManager);
            stageManager.Verify(value => value.ChangeStage(StageType.Startup), Times.Once);
            Assert.Equal(1, game.CreateLoadContentServicesCallCount);
            Assert.Equal(1, game.QueueGameApiStartupCallCount);
            Assert.Same(startupTask, ReflectionHelpers.GetPrivateField<Task>(game, "_gameApiStartTask"));
            Assert.IsType<GameApiImplementation>(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiImplementation"));
            Assert.IsType<JsonRpcServer>(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));

            var cancellation = ReflectionHelpers.GetPrivateField<CancellationTokenSource>(game, "_gameApiCancellation");
            Assert.NotNull(cancellation);
            Assert.False(cancellation!.IsCancellationRequested);

            cancellation.Dispose();
            (ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer") as IDisposable)?.Dispose();
        }

        [Fact]
        public void LoadContent_WhenGameApiDisabled_ShouldNotQueueApiStartup()
        {
            var game = CreateGameForLoadContent(
                new ConfigData { EnableGameApi = false },
                new Mock<IResourceManager>().Object,
                new Mock<IStageManager>().Object,
                ReflectionHelpers.CreateUninitialized<SpriteBatch>());

            game.InvokeLoadContent();

            Assert.Equal(0, game.QueueGameApiStartupCallCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<Task>(game, "_gameApiStartTask"));
        }

        [Fact]
        public async Task LoadContent_WhenLive_ShouldExposeOnlineLibraryAndStartFirstRequest()
        {
            var folder = Path.Combine(
                Path.GetTempPath(), "DTXManiaCX_Tests", "BaseGameTests", "previews_" + Guid.NewGuid().ToString("N"));
            var handler = new FakeHttpHandler();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            handler.Respond = async (_, _, _) =>
            {
                started.TrySetResult();
                return await release.Task;
            };
            var library = new OnlineLibrary(
                new OnlineLibraryClient(new HttpClient(handler)),
                () => "http://library.test",
                folder);
            try
            {
                var game = CreateGameForLoadContent(
                    new ConfigData { EnableGameApi = false },
                    new Mock<IResourceManager>().Object,
                    new Mock<IStageManager>().Object,
                    ReflectionHelpers.CreateUninitialized<SpriteBatch>(),
                    library);

                game.InvokeLoadContent();
                await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

                Assert.Same(library, game.OnlineLibrary);
                Assert.Same(library, ((IStageGame)game).OnlineLibrary);
                Assert.Equal(1, handler.RequestCount);
                Assert.Equal("http://library.test/library/songs", handler.Requests[0].Url);
                release.SetResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"songs\":[]}")
                });
            }
            finally
            {
                library.Dispose();
                if (Directory.Exists(folder))
                    Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
            }
        }

        [Fact]
        public async Task LoadContent_WhenOfflineRender_ShouldMakeNoOnlineLibraryRequest()
        {
            var folder = Path.Combine(
                Path.GetTempPath(), "DTXManiaCX_Tests", "BaseGameTests", "previews_" + Guid.NewGuid().ToString("N"));
            var handler = new FakeHttpHandler();
            handler.Respond = (_, _, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
            var library = new OnlineLibrary(
                new OnlineLibraryClient(new HttpClient(handler)),
                () => "http://library.test",
                folder);
            try
            {
                var game = CreateGameForLoadContent(
                    new ConfigData { EnableGameApi = false },
                    new Mock<IResourceManager>().Object,
                    new Mock<IStageManager>().Object,
                    ReflectionHelpers.CreateUninitialized<SpriteBatch>(),
                    library);
                ReflectionHelpers.SetPrivateField(game, "_fixedFrameClock", new FixedFrameClock());

                game.InvokeLoadContent();
                await Task.Delay(100);

                Assert.Equal(0, handler.RequestCount);
                Assert.Null(library.Current);
            }
            finally
            {
                library.Dispose();
                if (Directory.Exists(folder))
                    Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
            }
        }

        [Fact]
        public void Update_WhenFullscreenToggleRequested_ShouldToggleFullscreenUpdateStageAndDrainQueuedActions()
        {
            var stageManager = new Mock<IStageManager>();
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = CreateGameForUpdate(inputManager, stageManager.Object, graphicsManager);
            var context = (IGameContext)game;
            var callOrder = new List<string>();

            game.ShouldToggleFullscreenResult = true;
            inputManager.KeyBindings.BindButton("MIDI.99", 0);
            inputManager.PadCommandResolver = _ =>
            {
                callOrder.Add("input");
                return null;
            };
            Assert.True(inputManager.InjectButton("MIDI.99", isPressed: true));
            graphicsManager.OnToggleFullscreen = () => callOrder.Add("toggle");
            stageManager.Setup(value => value.Update(It.IsAny<double>()))
                .Callback<double>(_ => callOrder.Add("stage"));
            context.QueueMainThreadAction(() => callOrder.Add("action"));

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)));

            Assert.True(game.ShouldToggleFullscreenCalled);
            Assert.Equal(1, game.CompleteBaseUpdateCallCount);
            Assert.Equal(1, graphicsManager.ToggleFullscreenCallCount);
            stageManager.Verify(value => value.Update(0.016), Times.Once);
            Assert.Equal(new[] { "input", "toggle", "stage", "action" }, callOrder);
            Assert.Equal(0.016, ReflectionHelpers.GetPrivateField<double>(game, "_totalGameTime"));
            Assert.True(ReflectionHelpers.GetPrivateField<ConcurrentQueue<Action>>(game, "_mainThreadActions")!.IsEmpty);
        }

        [Fact]
        public void Update_WhenConfigIsCurrentStage_ShouldNotToggleFullscreen()
        {
            // Config owns Alt+Enter while active (HPA-1120): with Config as the current stage
            // the toggle request is suppressed so the live window cannot overwrite pending
            // Config screen edits. ConfigStage applies them itself on exit.
            var configStage = new Mock<IStage>();
            configStage.SetupGet(value => value.Type).Returns(StageType.Config);
            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(value => value.CurrentStage).Returns(configStage.Object);
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = CreateGameForUpdate(inputManager, stageManager.Object, graphicsManager);
            game.ShouldToggleFullscreenResult = true;

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)));

            Assert.True(game.ShouldToggleFullscreenCalled);
            Assert.Equal(0, graphicsManager.ToggleFullscreenCallCount);
            // The rest of the update still ran: the stage manager was updated.
            stageManager.Verify(value => value.Update(0.016), Times.Once);
        }

        [Fact]
        public void Update_WhenMidiDeviceCountChanges_ShouldPublishOnlyTheCount()
        {
            var stageManager = new Mock<IStageManager>();
            var midiBackend = new TestMidiDeviceBackend();
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, midiBackend);
            midiBackend.SetDevices(new TestMidiInputDevice("midi-1", "Secret MIDI Device"));
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = CreateGameForUpdate(inputManager, stageManager.Object, graphicsManager);
            var diagnostics = new RecordingGameCrashDiagnostics();
            SetCrashDiagnostics(game, diagnostics);

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(GameConstants.Input.DeviceScanIntervalMs / 1000.0)));

            var input = Assert.Single(
                diagnostics.Contexts.Snapshots,
                item => item.Kind == CrashContextKind.Input);
            Assert.Equal(1, input.Fields["MidiDeviceCount"]);
            Assert.DoesNotContain(
                input.Fields.Values,
                value => value?.ToString()?.Contains("Secret MIDI Device", StringComparison.Ordinal) == true);
            Assert.Contains(
                diagnostics.Breadcrumbs.Events,
                item => item.EventName == "midi_device_count_changed"
                    && Equals(item.Properties["MidiDeviceCount"], 1));
            Assert.DoesNotContain(
                diagnostics.Breadcrumbs.Events.SelectMany(item => item.Properties.Values),
                value => value?.ToString()?.Contains("Secret MIDI Device", StringComparison.Ordinal) == true);
        }

        [Fact]
        public void Update_ShouldRequestKeepAwakeOnlyWhenWindowActivationChanges()
        {
            var stageManager = new Mock<IStageManager>();
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = CreateGameForUpdate(inputManager, stageManager.Object, graphicsManager);

            foreach (var windowActive in new[] { false, true, true, false, false, true })
            {
                game.WindowActive = windowActive;
                ReflectionHelpers.InvokePrivateMethod(
                    game,
                    "Update",
                    new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)));
            }

            Assert.Equal(new[] { true, false, true }, game.DisplayKeepAwakeCalls);
        }

        [Fact]
        public void OnGameExiting_WhileKeepingDisplayAwake_ShouldReleaseRequestOnce()
        {
            var stageManager = new Mock<IStageManager>();
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = CreateGameForUpdate(inputManager, stageManager.Object, graphicsManager);
            game.WindowActive = true;

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)));

            ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty);
            ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty);

            Assert.Equal(new[] { true, false }, game.DisplayKeepAwakeCalls);
        }

        [Fact]
        public void Update_WhenKeepAwakeAcquisitionFails_ShouldRetryWhileWindowStaysActive()
        {
            var stageManager = new Mock<IStageManager>();
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = CreateGameForUpdate(inputManager, stageManager.Object, graphicsManager);
            game.DisplayKeepAwakeResults = new Queue<bool>(new[] { false, true });
            game.WindowActive = true;

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)));
            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(32)));

            Assert.Equal(new[] { true, true }, game.DisplayKeepAwakeCalls);
        }

        [Fact]
        public void OnGameExiting_AfterKeepAwakeReleaseFails_ShouldRetryRelease()
        {
            var stageManager = new Mock<IStageManager>();
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var game = CreateGameForUpdate(inputManager, stageManager.Object, graphicsManager);
            game.DisplayKeepAwakeResults = new Queue<bool>(new[] { true, false, true });
            game.WindowActive = true;

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)));
            game.WindowActive = false;
            ReflectionHelpers.InvokePrivateMethod(
                game,
                "Update",
                new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(32)));
            ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty);

            Assert.Equal(new[] { true, false, false }, game.DisplayKeepAwakeCalls);
        }

        [Fact]
        public void DrainMainThreadActions_WhenActionsAreQueued_ShouldExecuteThemInOrder()
        {
            var game = CreateGameForLifecycle();
            var context = (IGameContext)game;
            var executionOrder = new List<int>();

            context.QueueMainThreadAction(() => executionOrder.Add(1));
            context.QueueMainThreadAction(() => executionOrder.Add(2));
            context.QueueMainThreadAction(() => executionOrder.Add(3));

            ReflectionHelpers.InvokePrivateMethod(game, "DrainMainThreadActions");

            Assert.Equal(new[] { 1, 2, 3 }, executionOrder);
            Assert.True(ReflectionHelpers.GetPrivateField<ConcurrentQueue<Action>>(game, "_mainThreadActions")!.IsEmpty);
        }

        [Fact]
        public void DrainMainThreadActions_WhenActionThrows_ShouldContinueProcessingRemainingActions()
        {
            var game = CreateGameForLifecycle();
            var context = (IGameContext)game;
            var executionOrder = new List<int>();

            context.QueueMainThreadAction(() => executionOrder.Add(1));
            context.QueueMainThreadAction(() => throw new InvalidOperationException("boom"));
            context.QueueMainThreadAction(() => executionOrder.Add(3));

            ReflectionHelpers.InvokePrivateMethod(game, "DrainMainThreadActions");

            Assert.Equal(new[] { 1, 3 }, executionOrder);
            Assert.True(ReflectionHelpers.GetPrivateField<ConcurrentQueue<Action>>(game, "_mainThreadActions")!.IsEmpty);
        }

        [Fact]
        public void DrainMainThreadActions_WhenMoreThanSixtyFourActionsAreQueued_ShouldLeaveTheRemainderForNextFrame()
        {
            var game = CreateGameForLifecycle();
            var context = (IGameContext)game;
            var executed = 0;

            for (var i = 0; i < 70; i++)
            {
                context.QueueMainThreadAction(() => executed++);
            }

            ReflectionHelpers.InvokePrivateMethod(game, "DrainMainThreadActions");

            Assert.Equal(64, executed);
            Assert.Equal(6, ReflectionHelpers.GetPrivateField<ConcurrentQueue<Action>>(game, "_mainThreadActions")!.Count);
        }

        [Fact]
        public void OnGraphicsSettingsChanged_WhenRenderTargetRecreationSucceeds_ShouldReplaceRenderTarget()
        {
            var config = new ConfigData { ScreenWidth = 640, ScreenHeight = 480, FullScreen = false, VSyncWait = true };
            var fakeRenderTarget = ReflectionHelpers.CreateUninitialized<RenderTarget2D>();
            var renderTargetManager = new RecordingRenderTargetManager(fakeRenderTarget);
            var game = CreateGameForLifecycle(config);

            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, renderTargetManager));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);

            var newSettings = new GraphicsSettings
            {
                Width = 1920,
                Height = 1080,
                IsFullscreen = true,
                VSync = false
            };

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "OnGraphicsSettingsChanged",
                null!,
                new GraphicsSettingsChangedEventArgs(new GraphicsSettings { Width = 640, Height = 480 }, newSettings));

            Assert.Equal(1920, config.ScreenWidth);
            Assert.Equal(1080, config.ScreenHeight);
            Assert.True(config.FullScreen);
            Assert.False(config.VSyncWait);
            Assert.Same(fakeRenderTarget, ReflectionHelpers.GetPrivateField<object>(game, "_renderTarget"));
            // The render target is decoupled from the display resolution: even though the new
            // settings request 1920x1080, the target is recreated at the fixed virtual size and
            // letterbox-scaled to the physical window in Draw().
            Assert.Equal(
                ("MainRenderTarget", GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight),
                renderTargetManager.LastRequest);
        }

        [Fact]
        public void OnGraphicsSettingsChanged_WhenPreviousRenderTargetExists_ShouldDisposeItBeforeReplacingTarget()
        {
            var config = new ConfigData { ScreenWidth = 640, ScreenHeight = 480, FullScreen = false, VSyncWait = true };
            var previousRenderTarget = ReflectionHelpers.CreateUninitialized<TrackableRenderTarget>();
            var replacementRenderTarget = ReflectionHelpers.CreateUninitialized<RenderTarget2D>();
            var renderTargetManager = new RecordingRenderTargetManager(replacementRenderTarget);
            var game = CreateGameForLifecycle(config);

            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, renderTargetManager));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", previousRenderTarget);

            ReflectionHelpers.InvokePrivateMethod(
                game,
                "OnGraphicsSettingsChanged",
                null!,
                new GraphicsSettingsChangedEventArgs(
                    new GraphicsSettings { Width = 640, Height = 480 },
                    new GraphicsSettings { Width = 1024, Height = 768 }));

            Assert.True(previousRenderTarget.DisposeCalled);
            Assert.Same(replacementRenderTarget, ReflectionHelpers.GetPrivateField<object>(game, "_renderTarget"));
        }

        [Fact]
        public void OnGraphicsDeviceReset_WhenRenderTargetRecreationSucceeds_ShouldReplaceRenderTarget()
        {
            var config = new ConfigData { ScreenWidth = 640, ScreenHeight = 480 };
            var fakeRenderTarget = ReflectionHelpers.CreateUninitialized<RenderTarget2D>();
            var renderTargetManager = new RecordingRenderTargetManager(fakeRenderTarget);
            var game = CreateGameForLifecycle(config);

            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, renderTargetManager));
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);

            ReflectionHelpers.InvokePrivateMethod(game, "OnGraphicsDeviceReset", null!, EventArgs.Empty);

            Assert.Same(fakeRenderTarget, ReflectionHelpers.GetPrivateField<object>(game, "_renderTarget"));
            // Recreated at the fixed virtual size, not the 640x480 configured resolution.
            Assert.Equal(
                ("MainRenderTarget", GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight),
                renderTargetManager.LastRequest);
        }

        [Fact]
        public async Task Draw_WhenRenderTargetMustBeRecreated_ShouldCreateTargetAndCompletePendingScreenshot()
        {
            var config = new ConfigData { ScreenWidth = 16, ScreenHeight = 16 };
            var game = ReflectionHelpers.CreateUninitialized<DrawHarnessBaseGame>();
            var renderTarget = ReflectionHelpers.CreateUninitialized<RenderTarget2D>();
            var renderTargetManager = new RecordingRenderTargetManager(renderTarget);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, renderTargetManager);
            var stageManager = new Mock<IStageManager>();
            var pendingScreenshot = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            game.CapturedScreenshotToReturn = [1, 2, 3];

            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", CreateConfigManager(config));
            ReflectionHelpers.SetPrivateField(game, "<StageManager>k__BackingField", stageManager.Object);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager);
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", null);
            ReflectionHelpers.SetPrivateField(game, "_pendingScreenshot", pendingScreenshot);

            game.InvokeBaseDraw(new GameTime());

            stageManager.Verify(value => value.Draw(0.0), Times.Once);
            // Recreated at the fixed virtual size, independent of the tiny 16x16 configured resolution.
            Assert.Equal(
                ("MainRenderTarget", GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight),
                renderTargetManager.LastRequest);
            Assert.Same(renderTarget, ReflectionHelpers.GetPrivateField<object>(game, "_renderTarget"));
            Assert.True(pendingScreenshot.Task.IsCompletedSuccessfully);
            Assert.Equal(game.CapturedScreenshotToReturn, await pendingScreenshot.Task);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_pendingScreenshot"));
            Assert.Equal(2, game.SetRenderTargetCalls.Count);
            Assert.Same(renderTarget, game.SetRenderTargetCalls[0]);
            Assert.Null(game.SetRenderTargetCalls[1]);
            Assert.Equal([Color.Black, Color.Black], game.ClearCalls);
            Assert.Same(renderTarget, game.DrawnRenderTarget);
        }

        [Fact]
        public void Draw_WhenCapturePendingScreenshotThrows_ShouldCompleteTaskWithExceptionAndDrawToBackBuffer()
        {
            var config = new ConfigData { ScreenWidth = 16, ScreenHeight = 16 };
            var game = ReflectionHelpers.CreateUninitialized<DrawHarnessBaseGame>();
            var renderTarget = ReflectionHelpers.CreateUninitialized<RenderTarget2D>();
            var renderTargetManager = new RecordingRenderTargetManager(renderTarget);
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, renderTargetManager);
            var stageManager = new Mock<IStageManager>();
            var pendingScreenshot = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            game.CapturePendingScreenshotException = new InvalidOperationException("capture failed");

            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", CreateConfigManager(config));
            ReflectionHelpers.SetPrivateField(game, "<StageManager>k__BackingField", stageManager.Object);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager);
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", renderTarget);
            ReflectionHelpers.SetPrivateField(game, "_pendingScreenshot", pendingScreenshot);

            game.InvokeBaseDraw(new GameTime());

            Assert.True(pendingScreenshot.Task.IsFaulted);
            Assert.IsType<InvalidOperationException>(pendingScreenshot.Task.Exception?.InnerException);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_pendingScreenshot"));
            Assert.Same(renderTarget, game.DrawnRenderTarget);
        }

        [Fact]
        public void DisposeManagedResources_WhenCallerHasSynchronizationContext_ShouldStartJsonRpcShutdownWithoutCallerContext()
        {
            var game = CreateGameForShutdownContext();
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            var callerContext = new SynchronizationContext();
            var originalContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(callerContext);
            try
            {
                ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(originalContext);
            }

            Assert.Equal(1, game.StopJsonRpcServerCallCount);
            Assert.Null(game.ObservedShutdownContext);
            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public void DisposeManagedResources_WhenServerStopsSuccessfully_ShouldDisposeCollaboratorsAndCancelPendingScreenshot()
        {
            var loggerFactory = new Mock<ILoggerFactory>();
            var game = CreateGameForLifecycle(loggerFactory: loggerFactory.Object);
            var stageManager = new Mock<IStageManager>();
            var resourceManager = new Mock<IResourceManager>();
            var graphicsManager = new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager());
            var pendingScreenshot = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "<StageManager>k__BackingField", stageManager.Object);
            ReflectionHelpers.SetPrivateField(game, "<ResourceManager>k__BackingField", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager);
            ReflectionHelpers.SetPrivateField(game, "_pendingScreenshot", pendingScreenshot);
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");

            stageManager.Verify(value => value.Dispose(), Times.Once);
            resourceManager.Verify(value => value.Dispose(), Times.Once);
            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
            Assert.True(graphicsManager.DisposeCalled);
            Assert.Equal(1, graphicsManager.SettingsChangedRemoveCount);
            Assert.Equal(1, graphicsManager.DeviceLostRemoveCount);
            Assert.Equal(1, graphicsManager.DeviceResetRemoveCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "<StageManager>k__BackingField"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiCancellation"));
            Assert.True(pendingScreenshot.Task.IsCanceled);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_pendingScreenshot"));
            loggerFactory.Verify(factory => factory.Dispose(), Times.Never);
        }

        [Fact]
        public void DisposeManagedResources_WhenServerStopThrows_ShouldStillDisposeServerAndClearState()
        {
            var game = CreateGameForLifecycle();
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("stop failed"));
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources"));

            Assert.Null(exception);
            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiCancellation"));
        }

        [Fact]
        public async Task DisposeManagedResources_WhenServerStartupIsStillRunning_ShouldWaitBeforeStoppingServer()
        {
            var game = CreateGameForLifecycle();
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);
            var startTaskSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);
            ReflectionHelpers.SetPrivateField(game, "_gameApiStartTask", startTaskSource.Task);

            var disposeTask = Task.Run(() => ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources"));

            // Give the dispose thread time to reach the blocking GetAwaiter().GetResult() call,
            // then use WhenAny with a timeout to verify it hasn't completed (still waiting on startTaskSource)
            var raceResult = await Task.WhenAny(disposeTask, Task.Delay(500));
            Assert.NotSame(disposeTask, raceResult);
            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Never);

            startTaskSource.SetResult();
            await disposeTask;

            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
        }

        [Fact]
        public async Task DisposeManagedResources_WhenJsonRpcStopIsPending_ShouldKeepInputAliveUntilStopCompletes()
        {
            // The ordered shutdown parks DisposeManagedResources on the JSON-RPC
            // stop before reaching the shared input disposal. While that stop is
            // still in flight the input manager and its MIDI devices must stay
            // alive with the pad resolver attached; once the stop completes,
            // disposal runs exactly once with the resolver already cleared.
            var game = CreateGameForLifecycle();
            var stopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var allowStopToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    stopEntered.TrySetResult();
                    return allowStopToFinish.Task;
                });
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            var midiDevice = new TestMidiInputDevice("pending-stop-midi", "Pending Stop MIDI");
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _,
                new TestMidiDeviceBackend(midiDevice));
            inputManager.PadCommandResolver = _ => InputCommandType.Back;
            var resolverWasNullAtDeviceDispose = false;
            midiDevice.OnDispose = () =>
                resolverWasNullAtDeviceDispose = inputManager.PadCommandResolver == null;

            ReflectionHelpers.SetPrivateField(game, "<InputManager>k__BackingField", inputManager);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            var disposeTask = Task.Run(() => ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources"));

            // Wait until the JSON-RPC stop is genuinely in flight, then prove the
            // blocking wait keeps the shared input stack untouched.
            await stopEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            try
            {
                Assert.False(disposeTask.IsCompleted);
                Assert.Equal(0, midiDevice.DisposeCount);
                Assert.NotNull(inputManager.PadCommandResolver);
            }
            finally
            {
                // Release the gate even on assertion failure so the parked
                // teardown worker is not stranded.
                allowStopToFinish.SetResult();
            }

            await disposeTask.WaitAsync(TimeSpan.FromSeconds(10));

            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
            Assert.Equal(1, midiDevice.DisposeCount);
            Assert.True(resolverWasNullAtDeviceDispose);
            Assert.Null(inputManager.PadCommandResolver);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "<InputManager>k__BackingField"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));

            // A repeated teardown stays a no-op for the already-disposed input.
            ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");
            Assert.Equal(1, midiDevice.DisposeCount);
        }

        [Fact]
        public void DisposeManagedResources_WhenGameApiStartupFaults_ShouldStillStopServerAndClearState()
        {
            var game = CreateGameForLifecycle();
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);
            ReflectionHelpers.SetPrivateField(game, "_gameApiStartTask", Task.FromException(new InvalidOperationException("startup failed")));

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources"));

            Assert.Null(exception);
            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiStartTask"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiCancellation"));
        }

        [Fact]
        public void Update_WhenStageIsTitleAndNotTransitioning_ShouldInvokeBaseUpdateOnce()
        {
            var game = CreateDrawHarness(CreateTitleStageManager().Object);

            game.InvokeBaseUpdate(new GameTime());

            Assert.Equal(1, game.CompleteBaseUpdateCallCount);
        }


        [Fact]
        public void DisposeManagedResourcesAfterJsonRpcShutdown_ShouldDisposeInputSourcesExactlyOnce()
        {
            var game = CreateGameForLifecycle();
            var host = new Mock<IHost>();
            var midiDevice = new TestMidiInputDevice("shutdown-midi", "Shutdown MIDI");
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _,
                new TestMidiDeviceBackend(midiDevice));
            var deviceDisposedBeforeServerStop = false;
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>()))
                .Callback(() => deviceDisposedBeforeServerStop = midiDevice.DisposeCount > 0)
                .Returns(Task.CompletedTask);
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "<InputManager>k__BackingField", inputManager);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");
            ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");

            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            Assert.False(deviceDisposedBeforeServerStop);
            Assert.Equal(1, midiDevice.DisposeCount);
            Assert.Null(inputManager.PadCommandResolver);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "<InputManager>k__BackingField"));
        }

        [Fact]
        public void DisposeManagedResourcesWhenGameApiDisabled_ShouldStillDisposeInputManagerOnce()
        {
            var game = CreateGameForLifecycle(new ConfigData { EnableGameApi = false });
            var midiDevice = new TestMidiInputDevice("shutdown-midi", "Shutdown MIDI");
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _,
                new TestMidiDeviceBackend(midiDevice));
            ReflectionHelpers.SetPrivateField(game, "<InputManager>k__BackingField", inputManager);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));

            ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");
            ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources");

            Assert.Equal(1, midiDevice.DisposeCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "<InputManager>k__BackingField"));
        }

        [Fact]
        public void DisposeManagedResourcesWhenInputManagerMissing_ShouldBeNullSafe()
        {
            var game = CreateGameForLifecycle(new ConfigData { EnableGameApi = false });
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources"));

            Assert.Null(exception);
        }

        [Fact]
        public void DisposeManagedResources_WhenSiblingTeardownThrows_ShouldStillStopApiAndDisposeInputInOrder()
        {
            var logger = new Mock<ILogger>();
            var loggerFactory = new Mock<ILoggerFactory>();
            loggerFactory.Setup(factory => factory.CreateLogger(It.IsAny<string>())).Returns(logger.Object);
            var game = CreateGameForLifecycle(loggerFactory: loggerFactory.Object);

            var teardownOrder = new List<string>();
            var stageManager = new Mock<IStageManager>();
            stageManager.Setup(value => value.Dispose())
                .Callback(() => teardownOrder.Add("stage"))
                .Throws(new InvalidOperationException("stage dispose failed"));
            var graphicsManager = new Mock<IGraphicsManager>();
            graphicsManager.Setup(value => value.Dispose())
                .Callback(() => teardownOrder.Add("graphics"))
                .Throws(new InvalidOperationException("graphics dispose failed"));
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.Setup(value => value.Dispose())
                .Callback(() => teardownOrder.Add("resource"))
                .Throws(new InvalidOperationException("resource dispose failed"));

            var midiDevice = new TestMidiInputDevice("shutdown-midi", "Shutdown MIDI");
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _,
                new TestMidiDeviceBackend(midiDevice));
            inputManager.PadCommandResolver = _ => null;
            var deviceDisposedBeforeServerStop = false;
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>()))
                .Callback(() =>
                {
                    teardownOrder.Add("api-stop");
                    deviceDisposedBeforeServerStop = midiDevice.DisposeCount > 0;
                })
                .Returns(Task.CompletedTask);
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "<StageManager>k__BackingField", stageManager.Object);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager.Object);
            ReflectionHelpers.SetPrivateField(game, "<ResourceManager>k__BackingField", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(game, "<InputManager>k__BackingField", inputManager);
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources"));

            Assert.Null(exception);
            // Sibling teardown kept going past each failure and still reached the
            // ordered API shutdown before the shared input disposal.
            Assert.Equal(new[] { "stage", "graphics", "resource", "api-stop" }, teardownOrder);
            Assert.False(deviceDisposedBeforeServerStop);
            Assert.Equal(1, midiDevice.DisposeCount);
            Assert.Null(inputManager.PadCommandResolver);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "<InputManager>k__BackingField"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "<StageManager>k__BackingField"));
            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
            logger.Verify(
                value => value.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Exactly(3));
            logger.Verify(
                value => value.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("stage manager", StringComparison.Ordinal)),
                    It.IsAny<Exception>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        [Fact]
        public void DisposeManagedResources_WhenTeardownLoggingThrows_ShouldStillStopApiAndDisposeInput()
        {
            // A misbehaving logging provider must not abort shutdown: teardown
            // failures are logged best-effort, so the API stop and the shared
            // input disposal still run after every failing step.
            var logger = new Mock<ILogger>();
            logger.Setup(value => value.Log(
                    It.IsAny<LogLevel>(),
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
                .Throws(new InvalidOperationException("logging provider exploded"));
            var loggerFactory = new Mock<ILoggerFactory>();
            loggerFactory.Setup(factory => factory.CreateLogger(It.IsAny<string>())).Returns(logger.Object);
            var game = CreateGameForLifecycle(loggerFactory: loggerFactory.Object);

            var teardownOrder = new List<string>();
            var stageManager = new Mock<IStageManager>();
            stageManager.Setup(value => value.Dispose())
                .Callback(() => teardownOrder.Add("stage"))
                .Throws(new InvalidOperationException("stage dispose failed"));
            var graphicsManager = new Mock<IGraphicsManager>();
            graphicsManager.Setup(value => value.Dispose())
                .Callback(() => teardownOrder.Add("graphics"))
                .Throws(new InvalidOperationException("graphics dispose failed"));
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.Setup(value => value.Dispose())
                .Callback(() => teardownOrder.Add("resource"))
                .Throws(new InvalidOperationException("resource dispose failed"));

            var midiDevice = new TestMidiInputDevice("shutdown-midi", "Shutdown MIDI");
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _,
                new TestMidiDeviceBackend(midiDevice));
            inputManager.PadCommandResolver = _ => null;
            var deviceDisposedBeforeServerStop = false;
            var host = new Mock<IHost>();
            host.Setup(value => value.StopAsync(It.IsAny<CancellationToken>()))
                .Callback(() =>
                {
                    teardownOrder.Add("api-stop");
                    deviceDisposedBeforeServerStop = midiDevice.DisposeCount > 0;
                })
                .Throws(new InvalidOperationException("api stop failed"));
            var cancellation = new CancellationTokenSource();
            var server = CreateRunningJsonRpcServer(host, cancellation);

            ReflectionHelpers.SetPrivateField(game, "<StageManager>k__BackingField", stageManager.Object);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager.Object);
            ReflectionHelpers.SetPrivateField(game, "<ResourceManager>k__BackingField", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(game, "<InputManager>k__BackingField", inputManager);
            ReflectionHelpers.SetPrivateField(game, "_jsonRpcServer", server);
            ReflectionHelpers.SetPrivateField(game, "_gameApiCancellation", cancellation);
            // A faulted startup wait hits the same best-effort logging path.
            ReflectionHelpers.SetPrivateField(
                game,
                "_gameApiStartTask",
                Task.FromException(new InvalidOperationException("api start failed")));

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(game, "DisposeManagedResources"));

            Assert.Null(exception);
            // Every failing step was attempted, the throwing logger was consulted
            // and swallowed each time, and the ordered API shutdown still ran
            // before the shared input disposal.
            Assert.Equal(new[] { "stage", "graphics", "resource", "api-stop" }, teardownOrder);
            Assert.False(deviceDisposedBeforeServerStop);
            Assert.Equal(1, midiDevice.DisposeCount);
            Assert.Null(inputManager.PadCommandResolver);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "<InputManager>k__BackingField"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_jsonRpcServer"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(game, "_gameApiStartTask"));
            host.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
            host.Verify(value => value.Dispose(), Times.Once);
            logger.Verify(
                value => value.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.AtLeastOnce());
        }

        private static BaseGame CreateGameForLifecycle(
            ConfigData? config = null,
            ILoggerFactory? loggerFactory = null)
        {
            var game = ReflectionHelpers.CreateGame();
            var diagnostics = new TestGameCrashDiagnostics(loggerFactory);

            SetCrashDiagnostics(game, diagnostics);
            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", CreateConfigManager(config ?? new ConfigData()));

            return game;
        }

        private static ShutdownContextTestableBaseGame CreateGameForShutdownContext()
        {
            var game = ReflectionHelpers.CreateUninitialized<ShutdownContextTestableBaseGame>();
            var diagnostics = new TestGameCrashDiagnostics();

            SetCrashDiagnostics(game, diagnostics);
            ReflectionHelpers.SetPrivateField(
                game,
                "<ConfigManager>k__BackingField",
                CreateConfigManager(new ConfigData()));

            return game;
        }

        private static void SetCrashDiagnostics(
            BaseGame game,
            IGameCrashDiagnostics diagnostics)
        {
            ReflectionHelpers.SetPrivateField(game, "_gameCrashDiagnostics", diagnostics);
            ReflectionHelpers.SetPrivateField(game, "_loggerFactory", diagnostics.LoggerFactory);
            ReflectionHelpers.SetPrivateField(
                game,
                "_logger",
                diagnostics.LoggerFactory.CreateLogger<BaseGame>());
        }

        private sealed class CaptureTestEncoder : IVideoFrameEncoder
        {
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
            }

            public void Dispose()
            {
            }
        }

        private static TestableBaseGame CreateGameForUpdate(
            InputManager inputManager,
            IStageManager stageManager,
            StubGraphicsManager graphicsManager)
        {
            var game = ReflectionHelpers.CreateUninitialized<TestableBaseGame>();

            ReflectionHelpers.SetPrivateField(game, "_mainThreadActions", new ConcurrentQueue<Action>());
            ReflectionHelpers.SetPrivateField(game, "_pendingScreenshot", null);
            ReflectionHelpers.SetPrivateField(game, "_totalGameTime", 0.0);
            ReflectionHelpers.SetPrivateField(game, "_lastStageTransitionTime", 0.0);
            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", CreateConfigManager(new ConfigData()));
            ReflectionHelpers.SetPrivateField(game, "<InputManager>k__BackingField", inputManager);
            ReflectionHelpers.SetPrivateField(game, "<StageManager>k__BackingField", stageManager);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager);

            SetCrashDiagnostics(game, new TestGameCrashDiagnostics());

            return game;
        }

        private static LoadContentTestableBaseGame CreateGameForLoadContent(
            ConfigData config,
            IResourceManager resourceManager,
            IStageManager stageManager,
            SpriteBatch spriteBatch,
            OnlineLibrary? onlineLibrary = null)
        {
            var game = ReflectionHelpers.CreateUninitialized<LoadContentTestableBaseGame>();

            SetCrashDiagnostics(game, new TestGameCrashDiagnostics());
            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", CreateConfigManager(config));
            game.LoadContentServicesToReturn = new BaseGame.LoadContentServices(
                spriteBatch, resourceManager, stageManager, NullSongLibrary(), NullSongAuthorStore(), onlineLibrary);

            return game;
        }

        /// <summary>
        /// A game-style library for LoadContentServices wiring; these tests never
        /// touch song data, so a never-initialized temp database suffices (HPA-801).
        /// The path stays under the DTXManiaCX_Tests convention folder.
        /// </summary>
        private static SongLibrary NullSongLibrary() => new(new SongDatabase(Path.Combine(
            Path.GetTempPath(), "DTXManiaCX_Tests", "BaseGameTests", $"basegame_tests_{Guid.NewGuid():N}.db")));

        private static SongAuthorStore NullSongAuthorStore() => SongAuthorStore.Load(Path.Combine(
            Path.GetTempPath(), "DTXManiaCX_Tests", "BaseGameTests", $"authors_{Guid.NewGuid():N}.json"));

        internal static LoadContentTestableBaseGame CreateGameForInitialization(
            IResourceManager resourceManager,
            IStageManager stageManager,
            StubGraphicsManager graphicsManager)
        {
            var game = ReflectionHelpers.CreateUninitialized<LoadContentTestableBaseGame>();
            var configManager = new ConfigManager();

            SetCrashDiagnostics(game, new TestGameCrashDiagnostics());
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager);
            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", configManager);
            game.LoadContentServicesToReturn = new BaseGame.LoadContentServices(
                ReflectionHelpers.CreateUninitialized<SpriteBatch>(),
                resourceManager,
                stageManager,
                NullSongLibrary(),
                NullSongAuthorStore());

            return game;
        }

        private static Mock<IStageManager> CreateTitleStageManager()
        {
            var titleStage = new Mock<IStage>();
            titleStage.SetupGet(value => value.Type).Returns(StageType.Title);
            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(value => value.CurrentStage).Returns(titleStage.Object);
            stageManager.SetupGet(value => value.IsTransitioning).Returns(false);
            return stageManager;
        }

        private static DrawHarnessBaseGame CreateDrawHarness(
            IStageManager stageManager,
            RenderTarget2D? renderTarget = null,
            RenderTargetManager? renderTargetManager = null)
        {
            var game = ReflectionHelpers.CreateUninitialized<DrawHarnessBaseGame>();
            renderTarget ??= ReflectionHelpers.CreateUninitialized<RenderTarget2D>();
            renderTargetManager ??= new RecordingRenderTargetManager(renderTarget);
            var graphicsManager = new StubGraphicsManager(
                isDeviceAvailable: true,
                renderTargetManager);

            ReflectionHelpers.SetPrivateField(game, "_mainThreadActions", new ConcurrentQueue<Action>());
            ReflectionHelpers.SetPrivateField(game, "_pendingScreenshot", null);
            ReflectionHelpers.SetPrivateField(game, "_totalGameTime", 0.0);
            ReflectionHelpers.SetPrivateField(game, "_lastStageTransitionTime", 0.0);
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphicsManager);
            ReflectionHelpers.SetPrivateField(game, "_renderTarget", renderTarget);
            ReflectionHelpers.SetPrivateField(game, "<StageManager>k__BackingField", stageManager);
            ReflectionHelpers.SetPrivateField(
                game,
                "<ConfigManager>k__BackingField",
                CreateConfigManager(new ConfigData()));
            return game;
        }

        private static StartupTestableBaseGame CreateGameForStartup(ConfigData config)
        {
            var game = ReflectionHelpers.CreateUninitialized<StartupTestableBaseGame>();

            SetCrashDiagnostics(game, new TestGameCrashDiagnostics());
            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", CreateConfigManager(config));

            return game;
        }

        private static JsonRpcServer CreateRunningJsonRpcServer(Mock<IHost> host, CancellationTokenSource cancellation)
        {
            var gameApi = new Mock<IGameApi>();
            gameApi.SetupGet(api => api.IsRunning).Returns(true);

            var server = new JsonRpcServer(gameApi.Object, port: 12345);
            ReflectionHelpers.SetPrivateField(server, "_host", host.Object);
            ReflectionHelpers.SetPrivateField(server, "_cancellationTokenSource", cancellation);
            ReflectionHelpers.SetPrivateField(server, "_isRunning", true);
            return server;
        }

        [Fact]
        public void CalculateLetterboxDestination_ExactSixteenByNine_FillsViewportWithNoBars()
        {
            // A 16:9 viewport that is an exact multiple of the 1280x720 virtual target
            // scales up to fill it completely (no black bars).
            var dest = BaseGame.CalculateLetterboxDestination(new Rectangle(0, 0, 3840, 2160), 1280, 720);

            Assert.Equal(new Rectangle(0, 0, 3840, 2160), dest);
        }

        [Fact]
        public void CalculateLetterboxDestination_SameSize_IsIdentity()
        {
            var dest = BaseGame.CalculateLetterboxDestination(new Rectangle(0, 0, 1280, 720), 1280, 720);

            Assert.Equal(new Rectangle(0, 0, 1280, 720), dest);
        }

        [Fact]
        public void CalculateLetterboxDestination_TallerViewport_LetterboxesVertically()
        {
            // 1280x800 (16:10) is the drawable macOS hands back for a 1280x720 fullscreen
            // request. The image must keep 16:9 aspect and be centered with top/bottom bars,
            // not stretched vertically to 800px.
            var dest = BaseGame.CalculateLetterboxDestination(new Rectangle(0, 0, 1280, 800), 1280, 720);

            Assert.Equal(new Rectangle(0, 40, 1280, 720), dest);
        }

        [Fact]
        public void CalculateLetterboxDestination_WiderViewport_PillarboxesHorizontally()
        {
            var dest = BaseGame.CalculateLetterboxDestination(new Rectangle(0, 0, 1920, 720), 1280, 720);

            Assert.Equal(new Rectangle(320, 0, 1280, 720), dest);
        }

        [Theory]
        [InlineData(0, 720, 1280, 720)]   // zero-width viewport
        [InlineData(1280, 0, 1280, 720)]  // zero-height viewport
        [InlineData(1280, 720, 0, 720)]   // zero virtual width
        [InlineData(1280, 720, 1280, 0)]  // zero virtual height
        public void CalculateLetterboxDestination_DegenerateDims_ReturnsEmpty(
            int viewportW, int viewportH, int virtualW, int virtualH)
        {
            // Guard prevents division by zero / negative destination sizes for degenerate inputs
            // (e.g. a minimized window reporting a zero-sized viewport on some platforms).
            var dest = BaseGame.CalculateLetterboxDestination(
                new Rectangle(0, 0, viewportW, viewportH), virtualW, virtualH);

            Assert.Equal(Rectangle.Empty, dest);
        }

        [Fact]
        public void WindowToVirtualCoordinates_SameSize_IsIdentity()
        {
            var mapped = BaseGame.WindowToVirtualCoordinates(new Point(640, 360), new Rectangle(0, 0, 1280, 720), 1280, 720);

            Assert.Equal(new Point(640, 360), mapped);
        }

        [Fact]
        public void WindowToVirtualCoordinates_ScaledUp_MapsIntoVirtualSpace()
        {
            // 1920x1080 window, 16:9, scale 1.5, no bars. A click at window (960,540) (center)
            // maps to virtual (640,360) (center of 1280x720).
            var mapped = BaseGame.WindowToVirtualCoordinates(new Point(960, 540), new Rectangle(0, 0, 1920, 1080), 1280, 720);

            Assert.Equal(new Point(640, 360), mapped);
        }

        [Fact]
        public void WindowToVirtualCoordinates_Pillarboxed_OffsetsX()
        {
            // 1920x720 window -> pillarboxed: dest = (320,0,1280,720). Window x=960 -> dest x=640 -> virtual x=640.
            var mapped = BaseGame.WindowToVirtualCoordinates(new Point(960, 360), new Rectangle(0, 0, 1920, 720), 1280, 720);

            Assert.Equal(new Point(640, 360), mapped);
        }

        [Fact]
        public void WindowToVirtualCoordinates_OnBlackBars_ReturnsNull()
        {
            // 1920x720 pillarboxed: left bar is x in [0,320). A click at x=100 is on the bar.
            var mapped = BaseGame.WindowToVirtualCoordinates(new Point(100, 360), new Rectangle(0, 0, 1920, 720), 1280, 720);

            Assert.Null(mapped);
        }

        [Fact]
        public void WindowToVirtualCoordinates_RightEdgeClampsToVirtualBounds()
        {
            // 1920x1080, scale 1.5. The right edge of the dest (x=1919) maps just under 1280.
            var mapped = BaseGame.WindowToVirtualCoordinates(new Point(1919, 1079), new Rectangle(0, 0, 1920, 1080), 1280, 720);

            Assert.NotNull(mapped);
            Assert.True(mapped!.Value.X < 1280 && mapped.Value.X >= 0);
            Assert.True(mapped.Value.Y < 720 && mapped.Value.Y >= 0);
        }

        [Fact]
        public void ClientToBackBufferCoordinates_SameSize_ShouldBeIdentity()
        {
            var mapped = BaseGame.ClientToBackBufferCoordinates(
                new Point(640, 360),
                new Point(1280, 720),
                new Rectangle(0, 0, 1280, 720));

            Assert.Equal(new Point(640, 360), mapped);
        }

        [Fact]
        public void ClientToBackBufferCoordinates_ShouldScaleClientIntoViewport()
        {
            var mapped = BaseGame.ClientToBackBufferCoordinates(
                new Point(960, 540),
                new Point(1920, 1080),
                new Rectangle(100, 40, 1280, 720));

            Assert.Equal(new Point(740, 400), mapped);
        }

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(0, -1)]
        [InlineData(1920, 0)]
        [InlineData(0, 1080)]
        public void ClientToBackBufferCoordinates_PointOutsideClient_ShouldReturnNull(int x, int y)
        {
            var mapped = BaseGame.ClientToBackBufferCoordinates(
                new Point(x, y),
                new Point(1920, 1080),
                new Rectangle(0, 0, 1280, 720));

            Assert.Null(mapped);
        }

        [Theory]
        [InlineData(0, 1080, 1280, 720)]
        [InlineData(1920, 0, 1280, 720)]
        [InlineData(1920, 1080, 0, 720)]
        [InlineData(1920, 1080, 1280, 0)]
        [InlineData(-1, 1080, 1280, 720)]
        [InlineData(1920, -1, 1280, 720)]
        [InlineData(1920, 1080, -1, 720)]
        [InlineData(1920, 1080, 1280, -1)]
        public void ClientToBackBufferCoordinates_NonPositiveClientOrViewport_ShouldReturnNull(
            int clientWidth,
            int clientHeight,
            int viewportWidth,
            int viewportHeight)
        {
            var mapped = BaseGame.ClientToBackBufferCoordinates(
                new Point(0, 0),
                new Point(clientWidth, clientHeight),
                new Rectangle(0, 0, viewportWidth, viewportHeight));

            Assert.Null(mapped);
        }

        [Fact]
        public void ClientToBackBufferCoordinates_Rounding_ShouldClampToViewportEdge()
        {
            // When the client-to-viewport scale rounds a near-edge client coordinate up to the
            // viewport's Right/Bottom, the clamp branches must pull it back inside the viewport
            // (backBufferX = Right - 1, backBufferY = Bottom - 1) so the downstream letterbox
            // math never receives an out-of-bounds back-buffer point.
            // clientSize=(3,3), viewport=(0,0,1,1), point=(2,2): 2*1/3 = 0.667 rounds to 1 = Right.
            var mapped = BaseGame.ClientToBackBufferCoordinates(
                new Point(2, 2),
                new Point(3, 3),
                new Rectangle(0, 0, 1, 1));

            Assert.Equal(new Point(0, 0), mapped);
        }

        [Fact]
        public void MapMouseToVirtual_WhenClientPointOutsideClient_ShouldReturnNull()
        {
            // With a client size set, a point outside the client bounds is rejected by
            // ClientToBackBufferCoordinates (returns null) and MapMouseToVirtual propagates the
            // null so callers treat the click as "no hit" rather than mapping it to a stale
            // back-buffer coordinate.
            var game = CreateViewportSpyGame();
            game.SetViewportBounds(new Rectangle(0, 0, 1920, 1080));
            game.SetClientSize(new Point(100, 100));

            Assert.Null(game.MapMouseToVirtual(new Point(200, 50)));
        }

        [Fact]
        public void MapMouseToVirtual_WithoutGraphicsManager_ShouldReturnPointAsIs()
        {
            // Headless / pre-Initialize: no GraphicsManager means a 1:1 identity mapping so
            // hit-testing against design-space rects still works instead of crashing.
            var game = ReflectionHelpers.CreateGame();
            // _graphicsManager is null by default in CreateGame (not set).
            Assert.Null(ReflectionHelpers.GetPrivateField<IGraphicsManager>(game, "_graphicsManager"));

            var result = game.MapMouseToVirtual(new Point(300, 200));

            Assert.Equal(new Point(300, 200), result);
        }

        [Fact]
        public void MapMouseToVirtual_WithGraphicsManagerButNoViewport_ShouldReturnPointAsIs()
        {
            // GraphicsManager is set but TryGetViewportBounds returns null (no GraphicsDevice in
            // headless tests): the 1:1 fallback must still apply so hit-testing doesn't crash.
            var game = CreateViewportSpyGame();
            // Set _graphicsManager but leave viewport bounds unset (null) — simulates a game
            // with a graphics manager but no live GraphicsDevice.
            ReflectionHelpers.SetPrivateField(game, "_graphicsManager",
                new StubGraphicsManager(isDeviceAvailable: false, CreateFailingRenderTargetManager()));

            var result = game.MapMouseToVirtual(new Point(300, 200));

            Assert.Equal(new Point(300, 200), result);
        }

        [Fact]
        public void MapMouseToVirtual_WithViewport_ShouldDelegateToWindowToVirtualCoordinates()
        {
            // With a live viewport, MapMouseToVirtual delegates to WindowToVirtualCoordinates.
            // A test-only subclass overrides the viewport seam with a known 1920x1080 rect so the
            // 1.5x scale mapping can be asserted without a real GraphicsDevice.
            var game = CreateViewportSpyGame();
            game.SetViewportBounds(new Rectangle(0, 0, 1920, 1080));

            var result = game.MapMouseToVirtual(new Point(960, 540));

            // Center of 1920x1080 -> center of 1280x720.
            Assert.Equal(new Point(640, 360), result);
        }

        [Fact]
        public void MapMouseToVirtual_WithViewportButNoClientSize_ShouldPreserveExistingViewportMapping()
        {
            var game = CreateViewportSpyGame();
            game.SetViewportBounds(new Rectangle(0, 0, 1920, 1080));
            game.SetClientSize(null);

            var result = game.MapMouseToVirtual(new Point(960, 540));

            Assert.Equal(new Point(640, 360), result);
        }

        [Fact]
        public void MapMouseToVirtual_Non16By9Client_ShouldNormalizeBeforeBlackBarRejection()
        {
            var game = CreateViewportSpyGame();
            game.SetViewportBounds(new Rectangle(50, 20, 1920, 720));
            game.SetClientSize(new Point(1280, 800));

            // The raw client x=213 would be in the viewport's left pillarbox, but normalizing
            // the 16:10 client into the back buffer puts it on the drawable destination edge.
            var result = game.MapMouseToVirtual(new Point(213, 400));

            Assert.Equal(new Point(0, 360), result);
        }

        [Fact]
        public void MapMouseToVirtual_WhenClientAndBackBufferSizesDiffer_ShouldNormalizeBeforeLetterboxMapping()
        {
            var game = CreateViewportSpyGame();
            game.SetViewportBounds(new Rectangle(0, 0, 1280, 720));
            game.SetClientSize(new Point(1920, 1080));

            var center = game.MapMouseToVirtual(new Point(960, 540));

            Assert.Equal(new Point(640, 360), center);

            game.SetClientSize(new Point(0, 1080));

            Assert.Null(game.MapMouseToVirtual(new Point(0, 0)));
        }

        [Fact]
        public void MapMouseToVirtual_WithViewport_OnBlackBars_ShouldReturnNull()
        {
            // A click on the letterbox/pillarbox bars (outside the scaled destination) returns
            // null so callers can treat it as "no hit".
            var game = CreateViewportSpyGame();
            game.SetViewportBounds(new Rectangle(0, 0, 1920, 720)); // pillarboxed: left bar [0,320)

            var result = game.MapMouseToVirtual(new Point(100, 360));

            Assert.Null(result);
        }

        [Fact]
        public void BaseGame_ShouldNotDeclareProfilerExitSeam()
        {
            Assert.Null(typeof(BaseGame).GetMethod(
                "RequestGameExit",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public));
        }

        private static IConfigManager CreateConfigManager(ConfigData config)
        {
            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(manager => manager.Config).Returns(config);
            return configManager.Object;
        }

        private static ViewportSpyGame CreateViewportSpyGame()
        {
            var game = ReflectionHelpers.CreateUninitialized<ViewportSpyGame>();
            ReflectionHelpers.SetPrivateField(game, "_mainThreadActions", new ConcurrentQueue<Action>());
            return game;
        }

        private static RenderTargetManager CreateFailingRenderTargetManager()
        {
#pragma warning disable SYSLIB0050
            var graphicsDevice = (GraphicsDevice)FormatterServices.GetUninitializedObject(typeof(GraphicsDevice));
#pragma warning restore SYSLIB0050
            return new RenderTargetManager(graphicsDevice);
        }

        internal sealed class RecordingRenderTargetManager : RenderTargetManager
        {
            private readonly RenderTarget2D _renderTarget;

            public RecordingRenderTargetManager(RenderTarget2D renderTarget)
                : base(ReflectionHelpers.CreateUninitialized<GraphicsDevice>())
            {
                _renderTarget = renderTarget;
            }

            public (string Name, int Width, int Height)? LastRequest { get; private set; }

            protected override RenderTarget2D CreateRenderTarget(int width, int height, SurfaceFormat format, DepthFormat depthFormat, int multiSampleCount)
            {
                LastRequest = ("MainRenderTarget", width, height);
                return _renderTarget;
            }
        }

        private sealed class NullableRenderTargetManager : RenderTargetManager
        {
            private readonly RenderTarget2D? _renderTarget;

            public NullableRenderTargetManager(RenderTarget2D? renderTarget)
                : base(ReflectionHelpers.CreateUninitialized<GraphicsDevice>())
            {
                _renderTarget = renderTarget;
            }

            protected override RenderTarget2D CreateRenderTarget(
                int width,
                int height,
                SurfaceFormat format,
                DepthFormat depthFormat,
                int multiSampleCount) =>
                // Intentionally returns the nullable backing field as null to
                // simulate the missing-render-target scenario. The null-forgiving
                // operator suppresses the compiler warning; do not replace this
                // with a throw, as tests rely on the null return value.
                _renderTarget!;
        }

        internal sealed class StubGraphicsManager : IGraphicsManager
        {
            public StubGraphicsManager(bool isDeviceAvailable, RenderTargetManager renderTargetManager)
            {
                IsDeviceAvailable = isDeviceAvailable;
                RenderTargetManager = renderTargetManager;
            }

            public GraphicsDevice GraphicsDevice => null!;
            public GraphicsSettings Settings => new();
            public bool IsDeviceAvailable { get; }
            public RenderTargetManager RenderTargetManager { get; }
            public bool DisposeCalled { get; private set; }
            public int ToggleFullscreenCallCount { get; private set; }
            public int InitializeCallCount { get; private set; }
            public int SettingsChangedRemoveCount { get; private set; }
            public int DeviceLostRemoveCount { get; private set; }
            public int DeviceResetRemoveCount { get; private set; }
            public Action? OnToggleFullscreen { get; set; }

            private event EventHandler<GraphicsSettingsChangedEventArgs>? _settingsChanged;
            private event EventHandler? _deviceLost;
            private event EventHandler? _deviceReset;

            public event EventHandler<GraphicsSettingsChangedEventArgs>? SettingsChanged
            {
                add => _settingsChanged += value;
                remove
                {
                    SettingsChangedRemoveCount++;
                    _settingsChanged -= value;
                }
            }

            public event EventHandler? DeviceLost
            {
                add => _deviceLost += value;
                remove
                {
                    DeviceLostRemoveCount++;
                    _deviceLost -= value;
                }
            }

            public event EventHandler? DeviceReset
            {
                add => _deviceReset += value;
                remove
                {
                    DeviceResetRemoveCount++;
                    _deviceReset -= value;
                }
            }

            public void Initialize()
            {
                InitializeCallCount++;
            }

            public bool ApplySettings(GraphicsSettings settings) => false;
            public bool ChangeResolution(int width, int height) => false;
            public bool ToggleFullscreen()
            {
                ToggleFullscreenCallCount++;
                OnToggleFullscreen?.Invoke();
                return true;
            }
            public bool SetFullscreen(bool fullscreen) => false;
            public bool SetVSync(bool vsync) => false;
            public DisplayMode[] GetAvailableDisplayModes() => Array.Empty<DisplayMode>();
            public bool IsResolutionSupported(int width, int height) => false;
            public bool ResetDevice() => false;

            public void Dispose()
            {
                DisposeCalled = true;
            }
        }

        private sealed class TrackableRenderTarget : RenderTarget2D
        {
            private TrackableRenderTarget()
                : base(null!, 1, 1)
            {
            }

            public bool DisposeCalled { get; private set; }

            protected override void Dispose(bool disposing)
            {
                DisposeCalled = true;
            }
        }

        private sealed class TestableBaseGame : BaseGame
        {
            private TestableBaseGame(
                IGameCrashDiagnostics crashDiagnostics)
                : base(crashDiagnostics)
            {
            }

            public int CompleteBaseUpdateCallCount { get; private set; }

            public bool ShouldToggleFullscreenResult { get; set; }

            public bool ShouldToggleFullscreenCalled { get; private set; }

            public bool WindowActive { get; set; }

            // Lazy: ReflectionHelpers.CreateUninitialized skips field initializers.
            private List<bool>? _displayKeepAwakeCalls;

            public List<bool> DisplayKeepAwakeCalls => _displayKeepAwakeCalls ??= new();

            internal override bool IsWindowActive => WindowActive;

            public Queue<bool>? DisplayKeepAwakeResults { get; set; }

            internal override bool ApplyDisplayKeepAwake(bool keepAwake)
            {
                DisplayKeepAwakeCalls.Add(keepAwake);
                return DisplayKeepAwakeResults?.Count > 0
                    ? DisplayKeepAwakeResults.Dequeue()
                    : true;
            }

            internal override bool ShouldToggleFullscreen(KeyboardState keyboardState)
            {
                ShouldToggleFullscreenCalled = true;
                return ShouldToggleFullscreenResult;
            }

            internal override void CompleteBaseUpdate(GameTime gameTime)
            {
                CompleteBaseUpdateCallCount++;
            }
        }

        internal sealed class LoadContentTestableBaseGame : BaseGame
        {
            private LoadContentTestableBaseGame(
                IGameCrashDiagnostics crashDiagnostics)
                : base(crashDiagnostics)
            {
            }

            public BaseGame.LoadContentServices LoadContentServicesToReturn { get; set; }

            public Task StartGameApiServerTask { get; set; } = Task.CompletedTask;

            public int CreateLoadContentServicesCallCount { get; private set; }

            public int QueueGameApiStartupCallCount { get; private set; }

            public void InvokeLoadContent()
            {
                base.LoadContent();
            }

            internal override BaseGame.LoadContentServices CreateLoadContentServices()
            {
                CreateLoadContentServicesCallCount++;
                return LoadContentServicesToReturn;
            }

            internal override Task QueueGameApiStartup()
            {
                QueueGameApiStartupCallCount++;
                return StartGameApiServerTask;
            }
        }

        private sealed class StartupTestableBaseGame : BaseGame
        {
            private StartupTestableBaseGame(
                IGameCrashDiagnostics crashDiagnostics)
                : base(crashDiagnostics)
            {
            }

            public int StartJsonRpcServerCallCount { get; private set; }

            public CancellationToken LastStartJsonRpcServerToken { get; private set; }

            internal override Task StartJsonRpcServerAsync(JsonRpcServer server, CancellationToken cancellationToken)
            {
                StartJsonRpcServerCallCount++;
                LastStartJsonRpcServerToken = cancellationToken;
                ReflectionHelpers.SetPrivateField(server, "_isRunning", true);
                return Task.CompletedTask;
            }
        }

        private sealed class ShutdownContextTestableBaseGame : BaseGame
        {
            private ShutdownContextTestableBaseGame(
                IGameCrashDiagnostics crashDiagnostics)
                : base(crashDiagnostics)
            {
            }

            public int StopJsonRpcServerCallCount { get; private set; }

            public SynchronizationContext? ObservedShutdownContext { get; private set; }

            internal override Task StopJsonRpcServerAsync(JsonRpcServer server)
            {
                StopJsonRpcServerCallCount++;
                ObservedShutdownContext = SynchronizationContext.Current;
                return base.StopJsonRpcServerAsync(server);
            }
        }

        private sealed class DrawHarnessBaseGame : BaseGame
        {
            private DrawHarnessBaseGame(
                IGameCrashDiagnostics crashDiagnostics)
                : base(crashDiagnostics)
            {
            }

            private List<RenderTarget2D?>? _setRenderTargetCalls;

            private List<Color>? _clearCalls;

            private List<string>? _callOrder;

            public List<RenderTarget2D?> SetRenderTargetCalls => _setRenderTargetCalls ??= new List<RenderTarget2D?>();

            public List<Color> ClearCalls => _clearCalls ??= new List<Color>();

            public byte[]? CapturedScreenshotToReturn { get; set; }

            public Exception? CapturePendingScreenshotException { get; set; }

            public RenderTarget2D? DrawnRenderTarget { get; private set; }

            public List<string> CallOrder => _callOrder ??= new List<string>();

            public int CompleteBaseUpdateCallCount { get; private set; }

            internal override void SetDrawRenderTarget(RenderTarget2D? renderTarget)
            {
                SetRenderTargetCalls.Add(renderTarget);
            }

            internal override void ClearDrawSurface(Color color)
            {
                ClearCalls.Add(color);
            }

            internal override byte[]? CapturePendingScreenshot(RenderTarget2D? renderTarget)
            {
                if (CapturePendingScreenshotException != null)
                {
                    throw CapturePendingScreenshotException;
                }

                return CapturedScreenshotToReturn;
            }

            internal override void DrawRenderTargetToBackBuffer(RenderTarget2D renderTarget)
            {
                DrawnRenderTarget = renderTarget;
                CallOrder.Add("blit");
            }

            internal override void CompleteBaseDraw(GameTime gameTime)
            {
                CallOrder.Add("complete");
            }

            internal override bool ShouldToggleFullscreen(KeyboardState keyboardState) => false;

            internal override bool IsWindowActive => false;

            internal override void CompleteBaseUpdate(GameTime gameTime)
            {
                CompleteBaseUpdateCallCount++;
            }

            public void InvokeBaseDraw(GameTime gameTime)
            {
                base.Draw(gameTime);
            }

            public void InvokeBaseUpdate(GameTime gameTime)
            {
                base.Update(gameTime);
            }
        }

        /// <summary>
        /// Test-only <see cref="BaseGame"/> that overrides the <see cref="BaseGame.TryGetViewportBounds"/>
        /// seam with a controllable rectangle, so <see cref="BaseGame.MapMouseToVirtual"/> can be
        /// exercised without a live <see cref="GraphicsDevice"/>.
        /// </summary>
        private sealed class ViewportSpyGame : BaseGame
        {
            private ViewportSpyGame(
                IGameCrashDiagnostics crashDiagnostics)
                : base(crashDiagnostics)
            {
            }

            private Rectangle? _viewportBounds;

            public void SetViewportBounds(Rectangle bounds)
            {
                _viewportBounds = bounds;
                // MapMouseToVirtual's first guard checks _graphicsManager; set a non-null stub so
                // the method proceeds to TryGetViewportBounds instead of short-circuiting.
                ReflectionHelpers.SetPrivateField(this, "_graphicsManager",
                new StubGraphicsManager(isDeviceAvailable: true, CreateFailingRenderTargetManager()));
            }

            public void SetClientSize(Point? size)
            {
                _clientSize = size;
            }

            private Point? _clientSize;

            protected override Rectangle? TryGetViewportBounds() => _viewportBounds;

            protected override Point? TryGetClientSize() => _clientSize;
        }

        private sealed class TestGameCrashDiagnostics : IGameCrashDiagnostics
        {
            internal TestGameCrashDiagnostics(ILoggerFactory? loggerFactory = null)
            {
                LoggerFactory = loggerFactory ?? Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
            }

            public ILoggerFactory LoggerFactory { get; }

            public ICrashBreadcrumbSink Breadcrumbs => EmptyCrashBreadcrumbSink.Instance;

            public ICrashContextSink Contexts => EmptyCrashContextSink.Instance;

            public ICrashSensitiveDataSink SensitiveData => EmptyCrashSensitiveDataSink.Instance;
        }
    }

    [Collection("SimulatedMidiEnv")]
    [Trait("Category", "Unit")]
    public class BaseGameSimulatedMidiInitializationTests
    {
        [Fact]
        public void Initialize_ShouldInitializeGraphicsRenderTargetAndInputManager()
        {
            var previousSimulatedMidi = Environment.GetEnvironmentVariable(
                MidiDeviceBackendFactory.EnableSimulatedMidiEnvironmentVariable);
            Environment.SetEnvironmentVariable(
                MidiDeviceBackendFactory.EnableSimulatedMidiEnvironmentVariable,
                "1");
            BaseGameTests.LoadContentTestableBaseGame? game = null;
            try
            {
                var resourceManager = new Mock<IResourceManager>();
                var stageManager = new Mock<IStageManager>();
                var renderTarget = ReflectionHelpers.CreateUninitialized<RenderTarget2D>();
                var renderTargetManager = new BaseGameTests.RecordingRenderTargetManager(renderTarget);
                var graphicsManager = new BaseGameTests.StubGraphicsManager(
                    isDeviceAvailable: true,
                    renderTargetManager);
                game = BaseGameTests.CreateGameForInitialization(
                    resourceManager.Object,
                    stageManager.Object,
                    graphicsManager);

                game.InvokeLoadContent();
                ReflectionHelpers.InvokePrivateMethod(game, "InitializeAfterBase");

                Assert.Equal(1, game.CreateLoadContentServicesCallCount);
                stageManager.Verify(value => value.ChangeStage(StageType.Startup), Times.Once);
                Assert.Equal(1, graphicsManager.InitializeCallCount);
                Assert.Equal(
                    ("MainRenderTarget", GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight),
                    renderTargetManager.LastRequest);
                Assert.Same(renderTarget, ReflectionHelpers.GetPrivateField<RenderTarget2D>(game, "_renderTarget"));
                Assert.IsType<InputManager>(game.InputManager);
            }
            finally
            {
                // Dispose via the game: InitializeAfterBase may have assigned the
                // manager before throwing, so a local captured afterwards would leak it.
                game?.InputManager?.Dispose();
                Environment.SetEnvironmentVariable(
                    MidiDeviceBackendFactory.EnableSimulatedMidiEnvironmentVariable,
                    previousSimulatedMidi);
            }
        }
    }

}
