using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Extensions.Logging;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace DTXMania.Test.GameApi
{
    /// <summary>
    /// Unit tests for general Game API-related types.
    /// This file creates real GameApiImplementation instances with mocked dependencies (e.g. IGameContext) via Moq,
    /// exercising the implementation behavior while avoiding the need to spin up a full game runtime.
    /// Input-routing coverage lives in GameApiImplementationInputRoutingTests.
    /// Full integration tests would still require a graphics-capable BaseGame/MonoGame fixture.
    /// </summary>
    [Trait("Category", "Unit")]
    public class GameApiImplementationTests
    {
        #region Constructor Tests

        [Fact]
        public void Constructor_WithNullGame_ShouldThrowArgumentNullException()
        {
            // Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new GameApiImplementation(null!));
            Assert.Equal("game", ex.ParamName);
        }

        #endregion

        #region GameApiImplementation Tests

        [Fact]
        public void IsRunning_ShouldReturnTrue()
        {
            var gameContext = new Mock<IGameContext>();
            var api = new GameApiImplementation(gameContext.Object);

            Assert.True(api.IsRunning);
        }

        [Fact]
        public async Task GetGameStateAsync_WithStageAndConfig_ShouldPopulateFields()
        {
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Title);
            stage.Setup(s => s.ToString()).Returns("Title");

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);

            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(cm => cm.Config).Returns(new ConfigData { ScreenWidth = 1234, ScreenHeight = 567 });

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);
            gameContext.SetupGet(g => g.ConfigManager).Returns(configManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.GetGameStateAsync();

            Assert.NotNull(result);
            Assert.Equal("Title", result.CurrentStage);
            Assert.Equal("DTXManiaCX", result.CustomData["game_name"]);
            Assert.Equal(1234, (int)result.CustomData["config_screen_width"]);
            Assert.Equal(567, (int)result.CustomData["config_screen_height"]);
        }

        [Fact]
        public async Task GetGameStateAsync_ShouldIncludeBaseTelemetrySnapshot()
        {
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Title);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);
            stageManager.SetupGet(sm => sm.IsTransitioning).Returns(false);

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.Equal("Title", telemetry.StageType);
            Assert.Equal("Normal", telemetry.StagePhase);
            Assert.False(telemetry.IsTransitioning);
        }

        [Fact]
        public async Task GetGameStateAsync_ShouldIncludeActiveSkinPath()
        {
            // box.def skin paths may be stored relative; the API exports the
            // absolute resolution so telemetry clients in other processes can
            // locate the skin from their own working directory.
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.Setup(rm => rm.GetCurrentEffectiveSkinPath()).Returns("System/");

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.ResourceManager).Returns(resourceManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.True(Path.IsPathFullyQualified(telemetry.SkinPath!));
            Assert.Equal(Path.GetFullPath("System/"), telemetry.SkinPath);
        }

        [Fact]
        public async Task GetGameStateAsync_WhenEffectiveSkinPathIsEmpty_ShouldReportNullSkinPath()
        {
            // GetCurrentEffectiveSkinPath reads skin fields lock-free while the
            // update thread may clear _boxDefSkinPath mid-read, so a torn read
            // can return "". Path.GetFullPath("") throws ArgumentException,
            // which would degrade the whole game-state response to "Error".
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.Setup(rm => rm.GetCurrentEffectiveSkinPath()).Returns(string.Empty);

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.ResourceManager).Returns(resourceManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            Assert.NotEqual("Error", state.CurrentStage);
            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.Null(telemetry.SkinPath);
        }

        [Fact]
        public async Task GetGameState_ShouldReportLiveDisplaySettings()
        {
            // HPA-1120: automation verifies Config's apply-on-exit against the LIVE window
            // facts (GraphicsManager.Settings), never the persisted config rows, and the
            // Settings read must happen once because each read clones the settings.
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Config);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);

            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(cm => cm.Config).Returns(new ConfigData
            {
                ScreenWidth = 640,
                ScreenHeight = 480,
                FullScreen = false,
                VSyncWait = true
            });

            var graphicsManager = new Mock<IGraphicsManager>();
            graphicsManager.SetupGet(g => g.Settings).Returns(new GraphicsSettings
            {
                Width = 1920,
                Height = 1080,
                IsFullscreen = true,
                VSync = false
            });

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);
            gameContext.SetupGet(g => g.ConfigManager).Returns(configManager.Object);
            gameContext.SetupGet(g => g.GraphicsManager).Returns(graphicsManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.Equal(1920, telemetry.DisplayWidth);
            Assert.Equal(1080, telemetry.DisplayHeight);
            Assert.True(telemetry.DisplayFullscreen);
            Assert.False(telemetry.DisplayVSync);
            graphicsManager.VerifyGet(g => g.Settings, Times.Once);
        }

        [Fact]
        public async Task GetGameStateAsync_WhenStageProvidesTelemetry_ShouldIncludeStageDetails()
        {
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Performance);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);
            stage.As<IStageTelemetryProvider>()
                .Setup(s => s.PopulateTelemetry(It.IsAny<GameTelemetrySnapshot>()))
                .Callback<GameTelemetrySnapshot>(telemetry =>
                {
                    telemetry.SelectedSongTitle = "E2E AutoPlay Smoke";
                    telemetry.SelectedDifficulty = 0;
                    telemetry.AutoPlayEnabled = true;
                    telemetry.PerformanceReady = true;
                    telemetry.PlaySpeedPercent = 75;
                    telemetry.PitchSemitones = -3;
                    telemetry.PlaybackProfileFrozen = true;
                    telemetry.AudioPreparationCompleted = 5;
                    telemetry.AudioPreparationTotal = 5;
                    telemetry.AudioPreparationCacheHits = 2;
                    telemetry.PreparedAudioBytes = 4096;
                    telemetry.Score = 12345;
                    telemetry.TotalNotes = 4;
                    telemetry.PerfectCount = 4;
                });

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.Equal("Performance", telemetry.StageType);
            Assert.Equal("E2E AutoPlay Smoke", telemetry.SelectedSongTitle);
            Assert.Equal(0, telemetry.SelectedDifficulty);
            Assert.True(telemetry.AutoPlayEnabled);
            Assert.True(telemetry.PerformanceReady);
            Assert.Equal(75, telemetry.PlaySpeedPercent);
            Assert.Equal(-3, telemetry.PitchSemitones);
            Assert.True(telemetry.PlaybackProfileFrozen);
            Assert.Equal(5, telemetry.AudioPreparationCompleted);
            Assert.Equal(5, telemetry.AudioPreparationTotal);
            Assert.Equal(2, telemetry.AudioPreparationCacheHits);
            Assert.Equal(4096L, telemetry.PreparedAudioBytes);
            Assert.Equal(12345, telemetry.Score);
            Assert.Equal(4, telemetry.TotalNotes);
            Assert.Equal(4, telemetry.PerfectCount);
            Assert.Equal(4, telemetry.TotalJudgements);
        }

        [Fact]
        public async Task GetGameStateAsync_WhenLaterStageOmitsPlaybackAnchor_ShouldNotReuseEarlierAnchor()
        {
            var includeAnchor = true;
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Performance);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);
            stage.As<IStageTelemetryProvider>()
                .Setup(s => s.PopulateTelemetry(It.IsAny<GameTelemetrySnapshot>()))
                .Callback<GameTelemetrySnapshot>(telemetry =>
                {
                    if (!includeAnchor)
                        return;

                    telemetry.PlaybackAnchorCapturedFrameCount = 123;
                    telemetry.PlaybackAnchorSongTimeMs = 45.6;
                });

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var firstState = await api.GetGameStateAsync();
            var firstTelemetry = Assert.IsType<GameTelemetrySnapshot>(firstState.CustomData["telemetry"]);
            Assert.Equal(123, firstTelemetry.PlaybackAnchorCapturedFrameCount);

            includeAnchor = false;
            var secondState = await api.GetGameStateAsync();

            var secondTelemetry = Assert.IsType<GameTelemetrySnapshot>(secondState.CustomData["telemetry"]);
            Assert.Null(secondTelemetry.PlaybackAnchorCapturedFrameCount);
            Assert.Null(secondTelemetry.PlaybackAnchorSongTimeMs);
        }

        [Fact]
        public async Task GetGameStateAsync_WithMidiDeviceAttached_ShouldReportMidiAvailableTrue()
        {
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Title);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);

            using var inputManager = new InputManager(
                new ConfigManager(),
                new TestMidiDeviceBackend(new TestMidiInputDevice("stable-1", "Test Device")));

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);
            gameContext.SetupGet(g => g.InputManager).Returns(inputManager);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.True(telemetry.MidiAvailable);
        }

        [Fact]
        public async Task GetGameStateAsync_WithoutInputManager_ShouldReportMidiAvailableNull()
        {
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Title);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.Null(telemetry.MidiAvailable);
        }

        [Fact]
        public async Task GetGameStateAsync_WhenStageTelemetryProviderThrows_ShouldReturnBaseTelemetry()
        {
            var telemetryException = new InvalidOperationException("provider failure");
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Performance);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);
            stage.Setup(s => s.ToString()).Returns("Performance");
            stage.As<IStageTelemetryProvider>()
                .Setup(s => s.PopulateTelemetry(It.IsAny<GameTelemetrySnapshot>()))
                .Throws(telemetryException);

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);
            stageManager.SetupGet(sm => sm.IsTransitioning).Returns(true);

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var logger = new Mock<ILogger<GameApiImplementation>>();
            var api = new GameApiImplementation(gameContext.Object, logger.Object);

            var state = await api.GetGameStateAsync();

            Assert.Equal("Performance", state.CurrentStage);
            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.Equal("Performance", telemetry.StageType);
            Assert.Equal("Normal", telemetry.StagePhase);
            Assert.True(telemetry.IsTransitioning);

            logger.Verify(l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Stage telemetry provider")),
                telemetryException,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        [Fact]
        public async Task GetGameStateAsync_WhenStageTelemetryProviderPartiallyMutatesThenThrows_ShouldDiscardProviderFields()
        {
            var telemetryException = new InvalidOperationException("provider failure");
            var stage = new Mock<IStage>();
            stage.SetupGet(s => s.Type).Returns(StageType.Performance);
            stage.SetupGet(s => s.CurrentPhase).Returns(StagePhase.Normal);
            stage.As<IStageTelemetryProvider>()
                .Setup(s => s.PopulateTelemetry(It.IsAny<GameTelemetrySnapshot>()))
                .Callback<GameTelemetrySnapshot>(telemetry =>
                {
                    telemetry.SelectedSongTitle = "Partial";
                    telemetry.Score = 999;
                    throw telemetryException;
                });

            var stageManager = new Mock<IStageManager>();
            stageManager.SetupGet(sm => sm.CurrentStage).Returns(stage.Object);
            stageManager.SetupGet(sm => sm.IsTransitioning).Returns(true);

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var state = await api.GetGameStateAsync();

            var telemetry = Assert.IsType<GameTelemetrySnapshot>(state.CustomData["telemetry"]);
            Assert.Equal("Performance", telemetry.StageType);
            Assert.Equal("Normal", telemetry.StagePhase);
            Assert.True(telemetry.IsTransitioning);
            Assert.Null(telemetry.SelectedSongTitle);
            Assert.Null(telemetry.Score);
        }

        [Fact]
        public async Task GetWindowInfoAsync_WithConfig_ShouldUseConfiguredSize()
        {
            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(cm => cm.Config).Returns(new ConfigData { ScreenWidth = 800, ScreenHeight = 600 });

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.ConfigManager).Returns(configManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.GetWindowInfoAsync();

            Assert.Equal(800, result.Width);
            Assert.Equal(600, result.Height);
            Assert.Equal("DTXManiaCX", result.Title);
            Assert.True(result.IsVisible);
        }

        [Fact]
        public async Task SendInputAsync_WhenInputManagerIsUnavailable_ShouldReturnFalse()
        {
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.InputManager).Returns((IInputManager)null!);
            var api = new GameApiImplementation(gameContext.Object);

            var input = new GameInput { Type = InputType.KeyPress, Data = JsonSerializer.SerializeToElement("test") };
            var result = await api.SendInputAsync(input);

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WithNullInput_ShouldReturnFalse()
        {
            var gameContext = new Mock<IGameContext>();
            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.SendInputAsync(null!);

            Assert.False(result);
        }

        [Fact]
        public async Task GetWindowInfoAsync_WhenContextThrows_ShouldReturnFallback()
        {
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.ConfigManager).Throws(new InvalidOperationException("crash"));

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.GetWindowInfoAsync();

            Assert.NotNull(result);
            Assert.Contains("Error", result.Title);
            Assert.False(result.IsVisible);
        }

        [Fact]
        public async Task GetGameStateAsync_WhenContextThrows_ShouldReturnSanitizedError_AndLog()
        {
            var logger = new Mock<ILogger<GameApiImplementation>>();

            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.StageManager).Throws(new InvalidOperationException("secret"));

            var api = new GameApiImplementation(gameContext.Object, logger.Object);

            var result = await api.GetGameStateAsync();

            Assert.Equal("Error", result.CurrentStage);
            Assert.True(result.CustomData.TryGetValue("error", out var errorValue));
            Assert.Equal("Internal error (InvalidOperationException)", errorValue);

            logger.Verify(l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString() == "Error getting game state"),
                It.IsAny<InvalidOperationException>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        #endregion

        #region GameState Model Tests

        [Fact]
        public void GameState_CustomData_CanStoreValues()
        {
            // Arrange
            var state = new GameState();

            // Act
            state.CustomData["key1"] = "value1";
            state.CustomData["key2"] = 42;

            // Assert
            Assert.Equal("value1", state.CustomData["key1"]);
            Assert.Equal(42, state.CustomData["key2"]);
        }

        #endregion

        #region Thread Safety Tests (using mock)

        [Fact]
        public async Task MultipleConcurrentCalls_ShouldNotThrow()
        {
            var gameContext = new Mock<IGameContext>();
            var api = new GameApiImplementation(gameContext.Object);

            var tasks = new List<Task>();

            // Act
            for (int i = 0; i < 10; i++)
            {
                tasks.Add(api.GetGameStateAsync());
                tasks.Add(api.GetWindowInfoAsync());
            }

            // Assert - should complete without throwing
            await Task.WhenAll(tasks);
        }

        #endregion

        #region TakeScreenshotAsync Tests

        [Fact]
        public async Task TakeScreenshotAsync_ShouldDelegateToGameContext()
        {
            var expectedBytes = new byte[] { 137, 80, 78, 71, 13, 10 }; // PNG header
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.CaptureScreenshotAsync()).ReturnsAsync(expectedBytes);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.TakeScreenshotAsync();

            Assert.Equal(expectedBytes, result);
            gameContext.Verify(g => g.CaptureScreenshotAsync(), Times.Once);
        }

        [Fact]
        public async Task TakeScreenshotAsync_WhenContextReturnsNull_ShouldReturnNull()
        {
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.CaptureScreenshotAsync()).ReturnsAsync((byte[]?)null);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.TakeScreenshotAsync();

            Assert.Null(result);
        }

        [Fact]
        public async Task TakeScreenshotAsync_ShouldReturnExactBytesFromContext()
        {
            var expectedBytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.CaptureScreenshotAsync()).ReturnsAsync(expectedBytes);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.TakeScreenshotAsync();

            Assert.NotNull(result);
            Assert.Equal(expectedBytes.Length, result.Length);
            Assert.Equal(expectedBytes, result);
        }

        #endregion

        #region ChangeStageAsync Tests

        [Fact]
        public async Task ChangeStageAsync_WithValidStageName_ShouldQueueActionAndReturnTrue()
        {
            var capturedActions = new List<Action>();
            var stageManager = new Mock<IStageManager>();
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.QueueMainThreadAction(It.IsAny<Action>()))
                       .Callback<Action>(a => capturedActions.Add(a));
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync("Title");

            Assert.True(result);
            Assert.Single(capturedActions);

            // Execute the queued action and verify the stage transition is triggered
            capturedActions[0]();
            stageManager.Verify(sm => sm.ChangeStage(StageType.Title, It.IsAny<IStageTransition>()), Times.Once);
        }

        [Fact]
        public async Task ChangeStageAsync_WithInvalidStageName_ShouldReturnFalse()
        {
            var gameContext = new Mock<IGameContext>();

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync("NonExistentStage");

            Assert.False(result);
            gameContext.Verify(g => g.QueueMainThreadAction(It.IsAny<Action>()), Times.Never);
        }

        [Fact]
        public async Task ChangeStageAsync_WithEmptyStageName_ShouldReturnFalse()
        {
            var gameContext = new Mock<IGameContext>();

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync(string.Empty);

            Assert.False(result);
            gameContext.Verify(g => g.QueueMainThreadAction(It.IsAny<Action>()), Times.Never);
        }

        [Fact]
        public async Task ChangeStageAsync_WithNullStageName_ShouldReturnFalse()
        {
            var gameContext = new Mock<IGameContext>();

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync(null!);

            Assert.False(result);
            gameContext.Verify(g => g.QueueMainThreadAction(It.IsAny<Action>()), Times.Never);
        }

        [Theory]
        [InlineData("99")]
        [InlineData("100")]
        [InlineData("-1")]
        [InlineData("8")]
        public async Task ChangeStageAsync_WithNumericString_ShouldReturnFalse(string numericStageName)
        {
            // Enum.TryParse accepts numeric strings even when the value is not a defined enum member.
            // A numeric like "99" would parse to (StageType)99, which is undefined and would throw
            // inside GetOrCreateStage on the main thread. Verify we reject such inputs up front.
            var gameContext = new Mock<IGameContext>();

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync(numericStageName);

            Assert.False(result);
            gameContext.Verify(g => g.QueueMainThreadAction(It.IsAny<Action>()), Times.Never);
        }

        [Theory]
        [InlineData("title")]
        [InlineData("TITLE")]
        [InlineData("Title")]
        [InlineData("SONGSELECT")]
        [InlineData("songselect")]
        [InlineData("SongSelect")]
        public async Task ChangeStageAsync_IsCaseInsensitive_ShouldReturnTrue(string stageName)
        {
            var capturedActions = new List<Action>();
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.QueueMainThreadAction(It.IsAny<Action>()))
                       .Callback<Action>(a => capturedActions.Add(a));
            gameContext.SetupGet(g => g.StageManager).Returns(new Mock<IStageManager>().Object);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync(stageName);

            Assert.True(result);
            Assert.Single(capturedActions);
        }

        [Theory]
        [InlineData("Startup", StageType.Startup)]
        [InlineData("Title", StageType.Title)]
        [InlineData("Config", StageType.Config)]
        [InlineData("SongSelect", StageType.SongSelect)]
        [InlineData("SongTransition", StageType.SongTransition)]
        [InlineData("Performance", StageType.Performance)]
        [InlineData("Result", StageType.Result)]
        public async Task ChangeStageAsync_WithEachValidStageType_ShouldQueueCorrectTransition(string stageName, StageType expectedStageType)
        {
            var capturedActions = new List<Action>();
            var stageManager = new Mock<IStageManager>();
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.QueueMainThreadAction(It.IsAny<Action>()))
                       .Callback<Action>(a => capturedActions.Add(a));
            gameContext.SetupGet(g => g.StageManager).Returns(stageManager.Object);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync(stageName);

            Assert.True(result);
            Assert.Single(capturedActions);

            capturedActions[0]();
            stageManager.Verify(sm => sm.ChangeStage(expectedStageType, It.IsAny<IStageTransition>()), Times.Once);
        }

        [Fact]
        public async Task ChangeStageAsync_WhenStageManagerIsNull_ShouldNotThrow()
        {
            var capturedActions = new List<Action>();
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.QueueMainThreadAction(It.IsAny<Action>()))
                       .Callback<Action>(a => capturedActions.Add(a));
            gameContext.SetupGet(g => g.StageManager).Returns((IStageManager?)null);

            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.ChangeStageAsync("Title");

            Assert.True(result);
            // Executing the queued action should not throw even with null StageManager
            var ex = Record.Exception(() => capturedActions[0]());
            Assert.Null(ex);
        }

        [Fact]
        public async Task ChangeStageAsync_WhenStageManagerIsNull_ShouldLogError_WhenActionExecutes()
        {
            var capturedActions = new List<Action>();
            var logger = new Mock<ILogger<GameApiImplementation>>();
            var gameContext = new Mock<IGameContext>();
            gameContext.Setup(g => g.QueueMainThreadAction(It.IsAny<Action>()))
                       .Callback<Action>(a => capturedActions.Add(a));
            gameContext.SetupGet(g => g.StageManager).Returns((IStageManager?)null);

            var api = new GameApiImplementation(gameContext.Object, logger.Object);
            await api.ChangeStageAsync("Title");

            // Execute the queued action — this is when the null StageManager is detected
            capturedActions[0]();

            logger.Verify(l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("StageManager")),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        #endregion

        #region Logging Tests

        [Fact]
        public async Task SendInputAsync_WhenInputManagerUnavailable_ShouldLogWarning()
        {
            var logger = new Mock<ILogger<GameApiImplementation>>();
            var gameContext = new Mock<IGameContext>();
            // InputManager returns null by default from Moq (not set up)

            var api = new GameApiImplementation(gameContext.Object, logger.Object);

            var input = new GameInput { Type = InputType.KeyPress, Data = JsonSerializer.SerializeToElement("Enter") };
            var result = await api.SendInputAsync(input);

            Assert.False(result);
            logger.Verify(l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("unavailable")),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        [Fact]
        public async Task GetWindowInfoAsync_WhenContextThrows_ShouldLogError()
        {
            var logger = new Mock<ILogger<GameApiImplementation>>();
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.ConfigManager).Throws(new InvalidOperationException("crash"));

            var api = new GameApiImplementation(gameContext.Object, logger.Object);

            await api.GetWindowInfoAsync();

            logger.Verify(l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<InvalidOperationException>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        #endregion
    }
}
