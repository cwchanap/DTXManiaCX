using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using System.Reflection;
using System.Runtime.Serialization;
using XnaButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public class TitleStageLogicTests
    {
        private const int MenuX = 506;
        private const int MenuY = 513;
        private const int ItemHeight = 39;

        [Theory]
        [InlineData(false, TexturePath.TitleBackground)]
        [InlineData(true, TexturePath.ArcadeTitle)]
        public void BackgroundBeforeActivation_UsesActiveSkin(bool arcade, string expected)
        {
            var game = new Mock<IStageGame>();
            game.SetupGet(g => g.ResourceManager.CurrentTheme)
                .Returns(SkinTheme.Parse(new[] { $"Arcade.Artwork={arcade}" }));
            var stage = CreateStage(game.Object);
            Assert.Equal(expected, ReflectionHelpers.InvokePrivateMethod<string>(stage, "GetBackgroundTexturePath"));
        }

        [Fact]
        public void Activate_WhenArcadeBackgroundProbeFails_ShouldFallBackToLegacyBackdrop()
        {
            var resources = new Mock<IResourceManager>();
            resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { "Arcade.Artwork=true" }));
            resources.Setup(r => r.CreateTextureFromColor(Color.White)).Returns(new Mock<ITexture>().Object);
            var arcadeFailureTexture = new Mock<ITexture>();
            var arcadeFailure = arcadeFailureTexture.Object;
            var legacyTexture = new Mock<ITexture>();
            var legacyResult = legacyTexture.Object;
            resources.Setup(r => r.TryLoadTexture(TexturePath.ArcadeTitle, out arcadeFailure)).Returns(false);
            resources.Setup(r => r.TryLoadTexture(TexturePath.TitleBackground, out legacyResult)).Returns(true);
            var game = new NullGraphicsStageGame { WhitePixelResourceManager = resources.Object };
            var stage = new ControlledTitleStage(game);

            stage.Activate();

            Assert.Same(legacyTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_stageBackgroundTexture"));
            resources.Verify(r => r.TryLoadTexture(TexturePath.TitleBackground, out legacyResult), Times.Once);
            arcadeFailureTexture.Verify(t => t.Dispose(), Times.Once);
        }

        [Fact]
        public void MoveCursorUp_FromFirstItem_ShouldWrapToLastAndPlaySound()
        {
            var stage = CreateStage();
            var cursorSound = CreateSoundReturningInstance();
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "MoveCursorUp");

            Assert.Equal(2, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_isMovingUp"));
            Assert.Equal(0d, ReflectionHelpers.GetPrivateField<double>(stage, "_menuMoveTimer"));
            cursorSound.Verify(x => x.Play(0.7f), Times.Once);
        }

        [Fact]
        public void MoveCursorDown_FromLastItem_ShouldWrapToFirstAndPlaySound()
        {
            var stage = CreateStage();
            var cursorSound = CreateSoundReturningInstance();
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 2);
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "MoveCursorDown");

            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_isMovingDown"));
            Assert.Equal(0d, ReflectionHelpers.GetPrivateField<double>(stage, "_menuMoveTimer"));
            cursorSound.Verify(x => x.Play(0.7f), Times.Once);
        }

        [Fact]
        public void UpdateAnimations_ShouldResetFlashAndMovementFlagsWhenThresholdExceeded()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_cursorFlashTimer", 0.6d);
            ReflectionHelpers.SetPrivateField(stage, "_menuMoveTimer", 0.05d);
            ReflectionHelpers.SetPrivateField(stage, "_isMovingUp", true);
            ReflectionHelpers.SetPrivateField(stage, "_isMovingDown", true);

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateAnimations", 0.2d);

            Assert.Equal(0d, ReflectionHelpers.GetPrivateField<double>(stage, "_cursorFlashTimer"));
            Assert.Equal(0d, ReflectionHelpers.GetPrivateField<double>(stage, "_menuMoveTimer"));
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_isMovingUp"));
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_isMovingDown"));
        }

        [Fact]
        public void OnTransitionInStarted_WithStartupTransition_ShouldUseStartupFadePhase()
        {
            var stage = CreateStage();

            stage.OnTransitionIn(new StartupToTitleTransition());

            Assert.Equal("FadeInFromStartup", ReflectionHelpers.GetPrivateField<object>(stage, "_titlePhase")!.ToString());
        }

        [Fact]
        public void OnTransitionInStarted_WithNormalTransition_ShouldUseFadeInPhase()
        {
            var stage = CreateStage();

            stage.OnTransitionIn(new CrossfadeTransition());

            Assert.Equal("FadeIn", ReflectionHelpers.GetPrivateField<object>(stage, "_titlePhase")!.ToString());
        }

        [Fact]
        public void OnTransitionComplete_ShouldSetNormalPhase()
        {
            var stage = CreateStage();

            stage.OnTransitionComplete();

            Assert.Equal("Normal", ReflectionHelpers.GetPrivateField<object>(stage, "_titlePhase")!.ToString());
            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);
        }

        [Fact]
        public void SelectCurrentMenuItem_WhenGameStartAndTransitionAllowed_ShouldGoToSongSelect()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 1.0, lastStageTransitionTime: 0.0);
            var stageManager = new Mock<IStageManager>();
            var gameStartSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_gameStartSound", gameStartSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "SelectCurrentMenuItem");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(transition => transition is DTXManiaFadeTransition)),
                Times.Once);
            gameStartSound.Verify(x => x.Play(0.9f), Times.Once);
            Assert.Equal(1.0, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void SelectCurrentMenuItem_WhenConfigAndTransitionAllowed_ShouldGoToConfig()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 1.2, lastStageTransitionTime: 0.0);
            var stageManager = new Mock<IStageManager>();
            var selectSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 1);
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", selectSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "SelectCurrentMenuItem");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Config,
                    It.Is<IStageTransition>(transition => transition is CrossfadeTransition)),
                Times.Once);
            selectSound.Verify(x => x.Play(0.8f), Times.Once);
            Assert.Equal(1.2, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void SelectCurrentMenuItem_OnExit_ShouldAskBeforeQuitting()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 1.4, lastStageTransitionTime: 0.0);
            var selectSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 2);
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", selectSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "SelectCurrentMenuItem");

            selectSound.Verify(x => x.Play(0.8f), Times.Once);
            Assert.True(QuitPrompt(stage).IsOpen);
            Assert.Equal(0.0, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void SelectCurrentMenuItem_WhenDebounceBlocksTransition_ShouldDoNothing()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            var stageManager = new Mock<IStageManager>();
            var gameStartSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_gameStartSound", gameStartSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "SelectCurrentMenuItem");

            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);
            gameStartSound.Verify(x => x.Play(It.IsAny<float>()), Times.Never);
        }

        [Theory]
        [InlineData(99)]
        [InlineData(-1)]
        public void SelectCurrentMenuItem_WhenIndexIsOutOfBounds_ShouldDoNothing(int menuIndex)
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 1.0, lastStageTransitionTime: 0.25);
            var stageManager = new Mock<IStageManager>();
            var gameStartSound = CreateSoundReturningInstance();
            var selectSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", menuIndex);
            ReflectionHelpers.SetPrivateField(stage, "_gameStartSound", gameStartSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", selectSound.Object);

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "SelectCurrentMenuItem"));

            Assert.Null(exception);
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);
            gameStartSound.Verify(x => x.Play(It.IsAny<float>()), Times.Never);
            selectSound.Verify(x => x.Play(It.IsAny<float>()), Times.Never);
            Assert.Equal(0.25, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void IsMenuSelectTriggered_ShouldOnlyRespondToActivateCommand()
        {
            var inputManager = new TestInputManager();
            inputManager.SetPressedCommand(InputCommandType.Activate);
            Assert.True(TitleStage.IsMenuSelectTriggered(inputManager));

            var nonActivateInputManager = new TestInputManager();
            nonActivateInputManager.SetPressedCommand(InputCommandType.MoveDown);
            nonActivateInputManager.SetPressedKey(Keys.Enter);
            Assert.False(TitleStage.IsMenuSelectTriggered(nonActivateInputManager));
        }

        [Fact]
        public void OnActivate_ShouldRunGpuSetupOperationsInOrder()
        {
            var gpuOperations = new List<string>();
            var game = new NullGraphicsStageGame
            {
                WhitePixelResourceManager = CreateGpuTrackingResourceManager(gpuOperations, throwOnWhitePixelAcquisition: false).Object
            };
            var stage = new ControlledTitleStage(game, gpuOperations);

            stage.InvokeOnActivate();

            Assert.Equal(
                new[] { "sprite_batch", "white_pixel" },
                gpuOperations);
        }

        [Fact]
        public void OnActivate_WhenGpuSetupThrows_ShouldPropagate()
        {
            var gpuOperations = new List<string>();
            var game = new NullGraphicsStageGame
            {
                WhitePixelResourceManager = CreateGpuTrackingResourceManager(gpuOperations, throwOnWhitePixelAcquisition: true).Object
            };
            var stage = new ControlledTitleStage(game, gpuOperations);

            var exception = Assert.Throws<InvalidOperationException>(
                stage.InvokeOnActivate);

            Assert.Equal("gpu setup failed", exception.Message);
        }

        [Fact]
        public void LoadVersionFont_WhenLoadSucceeds_ShouldAssignFont()
        {
            var resourceManager = new Mock<IResourceManager>();
            var stage = CreateStage();
            var existingFont = new Mock<IFont>();
            var loadedFont = new Mock<IFont>();
            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", 14))
                .Returns(loadedFont.Object);
            ReflectionHelpers.SetPrivateField(
                stage,
                "_resourceManager",
                resourceManager.Object);
            ReflectionHelpers.SetPrivateField(
                stage,
                "_versionFont",
                existingFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadVersionFont");

            Assert.Same(
                loadedFont.Object,
                ReflectionHelpers.GetPrivateField<IFont>(
                    stage,
                    "_versionFont"));
        }

        [Fact]
        public void LoadVersionFont_WhenLoadThrows_ShouldLeaveVersionFontUnset()
        {
            var resourceManager = new Mock<IResourceManager>();
            var stage = CreateStage();
            var existingFont = new Mock<IFont>();
            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", 14))
                .Throws(new InvalidOperationException("missing font"));
            ReflectionHelpers.SetPrivateField(
                stage,
                "_resourceManager",
                resourceManager.Object);
            ReflectionHelpers.SetPrivateField(
                stage,
                "_versionFont",
                existingFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadVersionFont");

            Assert.Null(
                ReflectionHelpers.GetPrivateField<IFont>(
                    stage,
                    "_versionFont"));
        }

        [Fact]
        public void LoadMenuTexture_WhenResourceLoadFails_ShouldLeaveMenuTextureUnset()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .Setup(x => x.TryLoadTexture(TexturePath.TitleMenu, out It.Ref<ITexture>.IsAny))
                .Throws(new InvalidOperationException("missing texture"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadMenuTexture");

            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_menuTexture"));
        }

        [Fact]
        public void LoadMenuTexture_WhenResourceLoadFails_ShouldPreserveExistingMenuTextureFallback()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var existingMenuTexture = new Mock<ITexture>();
            resourceManager
                .Setup(x => x.TryLoadTexture(TexturePath.TitleMenu, out It.Ref<ITexture>.IsAny))
                .Throws(new InvalidOperationException("missing texture"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_menuTexture", existingMenuTexture.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadMenuTexture");

            Assert.Same(existingMenuTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_menuTexture"));
        }

        [Fact]
        public void LoadMenuTexture_WhenProbeReturnsFallback_ShouldDisposeItAndLeaveMenuTextureUnset()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var fallbackTexture = new Mock<ITexture>();
            var fallbackResult = fallbackTexture.Object;
            resourceManager
                .Setup(x => x.TryLoadTexture(TexturePath.TitleMenu, out fallbackResult))
                .Returns(false);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadMenuTexture");

            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_menuTexture"));
            fallbackTexture.Verify(x => x.Dispose(), Times.Once);
            fallbackTexture.Verify(x => x.RemoveReference(), Times.Never);
        }

        [Fact]
        public void LoadBackgroundTexture_ShouldNotThrow()
        {
            var stage = CreateStage();

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "LoadBackgroundTexture"));

            Assert.Null(exception);
        }

        [Fact]
        public void LoadMenuTexture_WhenResourceLoadSucceeds_ShouldAssignMenuTexture()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var menuTexture = new Mock<ITexture>();
            var menuTextureResult = menuTexture.Object;
            resourceManager
                .Setup(x => x.TryLoadTexture(TexturePath.TitleMenu, out menuTextureResult))
                .Returns(true);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadMenuTexture");

            Assert.Same(menuTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_menuTexture"));
        }

        [Fact]
        public void LoadSoundEffects_WhenGameStartSoundMissing_ShouldFallbackToDecideSound()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var cursorSound = CreateSoundReturningInstance();
            var selectSound = CreateSoundReturningInstance();

            resourceManager
                .Setup(x => x.LoadSound("Sounds/Move.ogg"))
                .Returns(cursorSound.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Decide.ogg"))
                .Returns(selectSound.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Game start.ogg"))
                .Throws(new InvalidOperationException("missing game start"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSoundEffects");

            Assert.Same(selectSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_gameStartSound"));
            resourceManager.Verify(x => x.LoadSound("Sounds/Decide.ogg"), Times.AtLeastOnce());
        }

        [Fact]
        public void LoadSoundEffects_WhenAllPrimarySoundsLoad_ShouldAssignAllSoundEffects()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var cursorSound = CreateSoundReturningInstance();
            var selectSound = CreateSoundReturningInstance();
            var gameStartSound = CreateSoundReturningInstance();

            resourceManager
                .Setup(x => x.LoadSound("Sounds/Move.ogg"))
                .Returns(cursorSound.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Decide.ogg"))
                .Returns(selectSound.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Game start.ogg"))
                .Returns(gameStartSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSoundEffects");

            Assert.Same(cursorSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_cursorMoveSound"));
            Assert.Same(selectSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_selectSound"));
            Assert.Same(gameStartSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_gameStartSound"));
            resourceManager.Verify(x => x.LoadSound("Sounds/Decide.ogg"), Times.Once);
        }

        [Fact]
        public void LoadSoundEffects_WhenGameStartLoadReturnsNull_ShouldLeaveGameStartSoundUnset()
        {
            var resourceManager = new Mock<IResourceManager>();
            var stage = CreateStage();
            resourceManager
                .Setup(x => x.LoadSound(SoundPath.CursorMove))
                .Returns(CreateSoundReturningInstance().Object);
            resourceManager
                .Setup(x => x.LoadSound(SoundPath.Decide))
                .Returns(CreateSoundReturningInstance().Object);
            resourceManager
                .Setup(x => x.LoadSound(SoundPath.GameStart))
                .Returns((ISound)null!);
            ReflectionHelpers.SetPrivateField(
                stage,
                "_resourceManager",
                resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSoundEffects");

            Assert.Null(
                ReflectionHelpers.GetPrivateField<ISound>(
                    stage,
                    "_gameStartSound"));
        }

        [Fact]
        public void LoadSoundEffects_WhenCursorMoveSoundMissing_ShouldContinueLoadingOtherSounds()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var selectSound = CreateSoundReturningInstance();
            var gameStartSound = CreateSoundReturningInstance();

            resourceManager
                .Setup(x => x.LoadSound("Sounds/Move.ogg"))
                .Throws(new InvalidOperationException("missing move"));
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Decide.ogg"))
                .Returns(selectSound.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Game start.ogg"))
                .Returns(gameStartSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSoundEffects");

            Assert.Null(ReflectionHelpers.GetPrivateField<ISound>(stage, "_cursorMoveSound"));
            Assert.Same(selectSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_selectSound"));
            Assert.Same(gameStartSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_gameStartSound"));
        }

        [Fact]
        public void LoadSoundEffects_WhenSelectSoundMissing_ShouldLeaveSelectSoundUnset()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var cursorSound = CreateSoundReturningInstance();
            var gameStartSound = CreateSoundReturningInstance();

            resourceManager
                .Setup(x => x.LoadSound("Sounds/Move.ogg"))
                .Returns(cursorSound.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Decide.ogg"))
                .Throws(new InvalidOperationException("missing decide"));
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Game start.ogg"))
                .Returns(gameStartSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSoundEffects");

            Assert.Same(cursorSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_cursorMoveSound"));
            Assert.Null(ReflectionHelpers.GetPrivateField<ISound>(stage, "_selectSound"));
            Assert.Same(gameStartSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_gameStartSound"));
        }

        [Fact]
        public void LoadSoundEffects_WhenGameStartAndFallbackMissing_ShouldLeaveGameStartSoundUnset()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var cursorSound = CreateSoundReturningInstance();
            var selectSound = CreateSoundReturningInstance();

            resourceManager
                .Setup(x => x.LoadSound("Sounds/Move.ogg"))
                .Returns(cursorSound.Object);
            resourceManager
                .SetupSequence(x => x.LoadSound("Sounds/Decide.ogg"))
                .Returns(selectSound.Object)
                .Throws(new InvalidOperationException("missing fallback decide"));
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Game start.ogg"))
                .Throws(new InvalidOperationException("missing game start"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSoundEffects");

            Assert.Same(selectSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_selectSound"));
            Assert.Null(ReflectionHelpers.GetPrivateField<ISound>(stage, "_gameStartSound"));
        }

        [Fact]
        public void HandleInput_WhenMoveDownPressed_ShouldAdvanceCursor()
        {
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var cursorSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);

            inputManager.SetPressedCommand(InputCommandType.MoveDown);
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            cursorSound.Verify(x => x.Play(0.7f), Times.Once);
        }

        [Fact]
        public void HandleInput_WhenBackTriggered_ShouldAskBeforeQuittingAndIgnoreOtherInput()
        {
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var stage = CreateStage(game);

            inputManager.SetBackTriggered(true);
            inputManager.SetPressedCommand(InputCommandType.MoveDown);

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.True(QuitPrompt(stage).IsOpen);
            Assert.Equal(0, game.ExitRequests);
            Assert.Equal(0, game.MarkStageTransitionCount);
        }

        [Fact]
        public void HandleInput_WhenBackTriggeredButTransitionBlocked_ShouldReturnWithoutMovingOrAsking()
        {
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: false);
            var stage = CreateStage(game);

            inputManager.SetBackTriggered(true);
            inputManager.SetPressedCommand(InputCommandType.MoveDown);

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.Equal(0, game.MarkStageTransitionCount);
            Assert.False(QuitPrompt(stage).IsOpen);
        }

        [Fact]
        public void HandleInput_WhenBackTriggered_ShouldPreventActivateSelectionFlow()
        {
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var stageManager = new Mock<IStageManager>();
            var selectSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);

            inputManager.SetBackTriggered(true);
            inputManager.SetPressedCommand(InputCommandType.Activate);
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 1);
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", selectSound.Object);
            stage.StageManager = stageManager.Object;

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.Equal(0, game.MarkStageTransitionCount);
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);
            selectSound.Verify(x => x.Play(It.IsAny<float>()), Times.Never);
        }

        [Fact]
        public void QuitPrompt_ActivateOnCancel_ShouldCloseWithoutQuitting()
        {
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var stage = CreateStage(game);
            QuitPrompt(stage).Open();

            inputManager.SetPressedCommand(InputCommandType.Activate);
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleQuitPrompt");

            Assert.False(QuitPrompt(stage).IsOpen);
            Assert.Equal(0, game.ExitRequests);
        }

        [Fact]
        public void QuitPrompt_BackAgain_ShouldCancelInsteadOfQuitting()
        {
            // The double Esc out of Config: the second Esc lands on the prompt.
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var stage = CreateStage(game);
            QuitPrompt(stage).Open();

            inputManager.SetBackTriggered(true);
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleQuitPrompt");

            Assert.False(QuitPrompt(stage).IsOpen);
            Assert.Equal(0, game.ExitRequests);
        }

        [Fact]
        public void QuitPrompt_PadsCanMoveToQuitAndConfirm()
        {
            // A drum-only player: LT (MoveDown) moves focus to QUIT, CY (Activate) confirms.
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var stage = CreateStage(game);
            QuitPrompt(stage).Open();

            inputManager.SetCommandPressed(InputCommandType.MoveDown, true);
            inputManager.SetPadCommandPressed(InputCommandType.MoveDown, true);
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleQuitPrompt");
            inputManager.SetCommandPressed(InputCommandType.MoveDown, false);
            inputManager.SetPadCommandPressed(InputCommandType.MoveDown, false);
            Assert.True(QuitPrompt(stage).ConfirmFocused);

            inputManager.SetCommandPressed(InputCommandType.Activate, true);
            inputManager.SetPadCommandPressed(InputCommandType.Activate, true);
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleQuitPrompt");

            Assert.Equal(1, game.ExitRequests);
        }

        [Fact]
        public void HandleInput_WhenActivatePressed_ShouldSelectCurrentMenuItem()
        {
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var stageManager = new Mock<IStageManager>();
            var selectSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);

            inputManager.SetPressedCommand(InputCommandType.Activate);
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 1);
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", selectSound.Object);
            stage.StageManager = stageManager.Object;

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Config,
                    It.Is<IStageTransition>(transition => transition is CrossfadeTransition)),
                Times.Once);
            selectSound.Verify(x => x.Play(0.8f), Times.Once);
        }

        [Fact]
        public void HandleInput_WhenActivatePressedOnGameStart_ShouldSelectSongSelectFlow()
        {
            var inputManager = new StubInputManager();
            var game = new InputOnlyStageGame(inputManager, canTransition: true);
            var stageManager = new Mock<IStageManager>();
            var gameStartSound = CreateSoundReturningInstance();
            var stage = CreateStage(game);

            inputManager.SetPressedCommand(InputCommandType.Activate);
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_gameStartSound", gameStartSound.Object);
            stage.StageManager = stageManager.Object;

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(transition => transition is DTXManiaFadeTransition)),
                Times.Once);
            gameStartSound.Verify(x => x.Play(0.9f), Times.Once);
        }

        [Fact]
        public void HandleMouseInput_WhenHoverChanges_ShouldUpdateCursorAndPlaySound()
        {
            var stage = CreateStage();
            var cursorSound = CreateSoundReturningInstance();

            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_hoveredMenuIndex", -1);
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(MenuX + 10, MenuY + 10, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(MenuX + 10, MenuY + ItemHeight + 10, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleMouseInput");

            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_hoveredMenuIndex"));
            cursorSound.Verify(x => x.Play(0.7f), Times.Once);
        }

        [Fact]
        public void HandleMouseInput_WhenMouseIsOutsideMenu_ShouldClearHoverWithoutPlayingSound()
        {
            var stage = CreateStage();
            var cursorSound = CreateSoundReturningInstance();

            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 1);
            ReflectionHelpers.SetPrivateField(stage, "_hoveredMenuIndex", 2);
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(0, 0, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(0, 0, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleMouseInput");

            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.Equal(-1, ReflectionHelpers.GetPrivateField<int>(stage, "_hoveredMenuIndex"));
            cursorSound.Verify(x => x.Play(It.IsAny<float>()), Times.Never);
        }

        [Fact]
        public void HandleMouseInput_WhenLeftClickPressedOnHoveredItem_ShouldSelectHoveredEntry()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var selectSound = CreateSoundReturningInstance();

            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", selectSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(MenuX + 10, MenuY + ItemHeight + 10, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(MenuX + 10, MenuY + ItemHeight + 10, 0, XnaButtonState.Pressed, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleMouseInput");

            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Config,
                    It.Is<IStageTransition>(transition => transition is CrossfadeTransition)),
                Times.Once);
            selectSound.Verify(x => x.Play(0.8f), Times.Once);
        }

        [Fact]
        public void HandleMouseInput_WhenClickOccursOutsideMenu_ShouldNotChangeSelection()
        {
            var stage = CreateStage();
            var cursorSound = CreateSoundReturningInstance();

            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 1);
            ReflectionHelpers.SetPrivateField(stage, "_hoveredMenuIndex", -1);
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(0, 0, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(0, 0, 0, XnaButtonState.Pressed, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleMouseInput");

            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.Equal(-1, ReflectionHelpers.GetPrivateField<int>(stage, "_hoveredMenuIndex"));
            cursorSound.Verify(x => x.Play(It.IsAny<float>()), Times.Never);
        }

        [Fact]
        public void IsMouseButtonPressed_WhenLeftEdgeTransitionOccurs_ShouldReturnTrue()
        {
            var stage = CreateStage();
            var mouseButtonType = typeof(TitleStage).GetNestedType("MouseButton", System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(mouseButtonType);

            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(0, 0, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(0, 0, 0, XnaButtonState.Pressed, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));

            var pressed = ReflectionHelpers.InvokePrivateMethod<bool>(
                stage,
                "IsMouseButtonPressed",
                Enum.Parse(mouseButtonType!, "Left"));

            Assert.True(pressed);
        }

        [Theory]
        [InlineData("Right")]
        [InlineData("Middle")]
        public void IsMouseButtonPressed_WhenEdgeTransitionOccurs_ShouldReturnTrue(string mouseButtonName)
        {
            var stage = CreateStage();
            var mouseButtonType = typeof(TitleStage).GetNestedType("MouseButton", System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(mouseButtonType);

            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(0, 0, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(0, 0, 0, XnaButtonState.Released, XnaButtonState.Pressed, XnaButtonState.Pressed, XnaButtonState.Released, XnaButtonState.Released));

            var pressed = ReflectionHelpers.InvokePrivateMethod<bool>(
                stage,
                "IsMouseButtonPressed",
                Enum.Parse(mouseButtonType!, mouseButtonName));

            Assert.True(pressed);
        }

        [Fact]
        public void IsMouseButtonPressed_WhenUnknownButton_ShouldReturnFalse()
        {
            var stage = CreateStage();
            var mouseButtonType = typeof(TitleStage).GetNestedType("MouseButton", System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(mouseButtonType);

            var pressed = ReflectionHelpers.InvokePrivateMethod<bool>(
                stage,
                "IsMouseButtonPressed",
                Enum.ToObject(mouseButtonType!, 99));

            Assert.False(pressed);
        }

        [Theory]
        [InlineData("Left")]
        [InlineData("Right")]
        [InlineData("Middle")]
        public void IsMouseButtonPressed_WhenButtonIsHeld_ShouldReturnFalse(string mouseButtonName)
        {
            var stage = CreateStage();
            var mouseButtonType = typeof(TitleStage).GetNestedType("MouseButton", System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(mouseButtonType);

            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(0, 0, 0, XnaButtonState.Pressed, XnaButtonState.Pressed, XnaButtonState.Pressed, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(0, 0, 0, XnaButtonState.Pressed, XnaButtonState.Pressed, XnaButtonState.Pressed, XnaButtonState.Released, XnaButtonState.Released));

            var pressed = ReflectionHelpers.InvokePrivateMethod<bool>(
                stage,
                "IsMouseButtonPressed",
                Enum.Parse(mouseButtonType!, mouseButtonName));

            Assert.False(pressed);
        }

        [Fact]
        public void OnDeactivate_ShouldResetTransientMenuState()
        {
            var stage = CreateStage();
            var titlePhaseType = ReflectionHelpers.GetPrivateField<object>(stage, "_titlePhase")!.GetType();

            ReflectionHelpers.SetPrivateField(stage, "_elapsedTime", 4.2d);
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 2);
            ReflectionHelpers.SetPrivateField(stage, "_hoveredMenuIndex", 1);
            ReflectionHelpers.SetPrivateField(stage, "_titlePhase", Enum.Parse(titlePhaseType, "Normal"));
            ReflectionHelpers.SetPrivateField(stage, "_previousKeyboardState", new KeyboardState(Keys.Down));
            ReflectionHelpers.SetPrivateField(stage, "_currentKeyboardState", new KeyboardState(Keys.Enter));
            ReflectionHelpers.SetPrivateField(stage, "_previousMouseState", new MouseState(10, 10, 0, XnaButtonState.Pressed, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));
            ReflectionHelpers.SetPrivateField(stage, "_currentMouseState", new MouseState(20, 20, 0, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released));

            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");

            Assert.Equal(0d, ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime"));
            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.Equal(-1, ReflectionHelpers.GetPrivateField<int>(stage, "_hoveredMenuIndex"));
            Assert.Equal("FadeIn", ReflectionHelpers.GetPrivateField<object>(stage, "_titlePhase")!.ToString());
            Assert.False(ReflectionHelpers.GetPrivateField<KeyboardState>(stage, "_currentKeyboardState").IsKeyDown(Keys.Enter));
            Assert.False(ReflectionHelpers.GetPrivateField<KeyboardState>(stage, "_previousKeyboardState").IsKeyDown(Keys.Down));
        }

        [Fact]
        public void PlayCursorMoveSound_WhenSoundThrows_ShouldNotPropagate()
        {
            var stage = CreateStage();
            var sound = new Mock<ISound>();
            sound.Setup(x => x.Play(0.7f)).Throws(new InvalidOperationException("audio failed"));
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", sound.Object);

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "PlayCursorMoveSound"));

            Assert.Null(exception);
        }

        [Fact]
        public void PlaySelectSound_WhenSoundThrows_ShouldNotPropagate()
        {
            var stage = CreateStage();
            var sound = new Mock<ISound>();
            sound.Setup(x => x.Play(0.8f)).Throws(new InvalidOperationException("audio failed"));
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", sound.Object);

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "PlaySelectSound"));

            Assert.Null(exception);
        }

        [Fact]
        public void PlayGameStartSound_WhenSoundThrows_ShouldNotPropagate()
        {
            var stage = CreateStage();
            var sound = new Mock<ISound>();
            sound.Setup(x => x.Play(0.9f)).Throws(new InvalidOperationException("audio failed"));
            ReflectionHelpers.SetPrivateField(stage, "_gameStartSound", sound.Object);

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "PlayGameStartSound"));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawHelpers_WhenRequiredTexturesAreMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", -1);

            var exception = Record.Exception(() =>
            {
                var spriteBatch = ReflectionHelpers.CreateUninitializedSpriteBatch();
                ReflectionHelpers.InvokePrivateMethod(stage, "DrawVersionInfo", spriteBatch);
                ReflectionHelpers.InvokePrivateMethod(stage, "DrawMenu", spriteBatch);
                ReflectionHelpers.InvokePrivateMethod(stage, "DrawMenuWithTexture", spriteBatch);
                ReflectionHelpers.InvokePrivateMethod(stage, "DrawMenuCursor", spriteBatch, MenuY, 0);
                ReflectionHelpers.InvokePrivateMethod(stage, "DrawMenuWithRectangles", spriteBatch);
            });

            Assert.Null(exception);
        }

        [Fact]
        public void Deactivate_ShouldResetMenuAndInputTrackingState()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            ReflectionHelpers.SetPrivateField(stage, "_elapsedTime", 12.3d);
            ReflectionHelpers.SetPrivateField(stage, "_currentMenuIndex", 2);
            ReflectionHelpers.SetPrivateField(stage, "_hoveredMenuIndex", 1);
            ReflectionHelpers.SetPrivateField(stage, "_titlePhase", Enum.Parse(ReflectionHelpers.GetPrivateField<object>(stage, "_titlePhase")!.GetType(), "Normal"));

            stage.Deactivate();

            Assert.Equal(0d, ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime"));
            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentMenuIndex"));
            Assert.Equal(-1, ReflectionHelpers.GetPrivateField<int>(stage, "_hoveredMenuIndex"));
            Assert.Equal("FadeIn", ReflectionHelpers.GetPrivateField<object>(stage, "_titlePhase")!.ToString());
            Assert.Equal(StagePhase.Inactive, stage.CurrentPhase);
        }

        [Fact]
        public void Dispose_ShouldReleaseTitleResourcesAndClearFields()
        {
            var stage = CreateStage();
            var menuTexture = new Mock<ITexture>();
            var resourceManager = new Mock<IResourceManager>();
            var cursorSound = CreateSoundReturningInstance();
            var selectSound = CreateSoundReturningInstance();
            var gameStartSound = CreateSoundReturningInstance();
#pragma warning disable SYSLIB0050
            var spriteBatch = (TrackingSpriteBatch)FormatterServices.GetUninitializedObject(typeof(TrackingSpriteBatch));
#pragma warning restore SYSLIB0050
            var whitePixelResource = new Mock<ITexture>();

            ReflectionHelpers.SetPrivateField(stage, "_menuTexture", menuTexture.Object);
            ReflectionHelpers.SetPrivateField(stage, "_whitePixelResource", whitePixelResource.Object);
            ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", spriteBatch);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_selectSound", selectSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_gameStartSound", gameStartSound.Object);

            stage.Dispose();

            menuTexture.Verify(x => x.RemoveReference(), Times.Once);
            // _resourceManager is the shared game-level instance
            // (_game.ResourceManager), not a stage-owned one. Other stages
            // reuse it after TitleStage deactivates, so Dispose must NOT be
            // called here — only the local field reference is dropped.
            resourceManager.Verify(x => x.Dispose(), Times.Never);
            cursorSound.Verify(x => x.Dispose(), Times.Once);
            selectSound.Verify(x => x.Dispose(), Times.Once);
            gameStartSound.Verify(x => x.Dispose(), Times.Once);
            // HPA-796: the raw pixel is borrowed — the cached ITexture reference is
            // released instead of disposing the texture.
            whitePixelResource.Verify(x => x.RemoveReference(), Times.Once);
            whitePixelResource.Verify(x => x.Dispose(), Times.Never);
            Assert.True(spriteBatch.WasDisposed);
            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_menuTexture"));
            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_whitePixelResource"));
            Assert.Null(ReflectionHelpers.GetPrivateField<Texture2D>(stage, "_whitePixel"));
            Assert.Null(ReflectionHelpers.GetPrivateField<SpriteBatch>(stage, "_spriteBatch"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IResourceManager>(stage, "_resourceManager"));
            Assert.Null(ReflectionHelpers.GetPrivateField<ISound>(stage, "_cursorMoveSound"));
            Assert.Null(ReflectionHelpers.GetPrivateField<ISound>(stage, "_selectSound"));
            Assert.Null(ReflectionHelpers.GetPrivateField<ISound>(stage, "_gameStartSound"));
        }

        [Fact]
        public void OnDeactivate_ShouldReleaseCachedWhitePixel_AndBalancedReactivateAcquiresFreshReference()
        {
            // HPA-796 round trip: Title → Config → Title previously overwrote the outstanding
            // cached-pixel reference (release happened only in Dispose). Each deactivation
            // must release its activation's reference so re-activation starts balanced.
            var rawPixel = CreateUninitializedTexture2DStub();
            var firstPixelResource = new Mock<ITexture>();
            firstPixelResource.SetupGet(t => t.Texture).Returns(rawPixel);
            var secondPixelResource = new Mock<ITexture>();
            secondPixelResource.SetupGet(t => t.Texture).Returns(rawPixel);
            var pendingPixels = new Queue<ITexture>(new[] { firstPixelResource.Object, secondPixelResource.Object });
            var game = new NullGraphicsStageGame
            {
                WhitePixelResourceManager = CreateQueuedWhitePixelResourceManager(pendingPixels).Object
            };
            var stage = new ControlledTitleStage(game);

            stage.InvokeOnActivate();
            Assert.Same(firstPixelResource.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_whitePixelResource"));
            Assert.Same(rawPixel, ReflectionHelpers.GetPrivateField<Texture2D>(stage, "_whitePixel"));
            firstPixelResource.Verify(t => t.RemoveReference(), Times.Never);

            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");
            firstPixelResource.Verify(t => t.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_whitePixelResource"));
            Assert.Null(ReflectionHelpers.GetPrivateField<Texture2D>(stage, "_whitePixel"));

            stage.InvokeOnActivate();
            Assert.Same(secondPixelResource.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_whitePixelResource"));
            Assert.Same(rawPixel, ReflectionHelpers.GetPrivateField<Texture2D>(stage, "_whitePixel"));
            secondPixelResource.Verify(t => t.RemoveReference(), Times.Never);

            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");
            secondPixelResource.Verify(t => t.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_whitePixelResource"));
            Assert.Null(ReflectionHelpers.GetPrivateField<Texture2D>(stage, "_whitePixel"));
        }

        /// <summary>
        /// Round-trip fixture: the manager hands out one distinct cached-pixel reference per
        /// acquisition, mirroring the real per-activation <c>CreateTextureFromColor</c> contract.
        /// </summary>
        private static Mock<IResourceManager> CreateQueuedWhitePixelResourceManager(Queue<ITexture> pixels)
        {
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.Setup(manager => manager.CreateTextureFromColor(Color.White))
                .Returns(() => pixels.Dequeue());
            return resourceManager;
        }

        // Uninitialized MonoGame GPU stubs must never reach their finalizers: the finalizer
        // calls GraphicsDevice.RemoveResourceReference(null) and aborts the test host.
        private static Texture2D CreateUninitializedTexture2DStub()
        {
#pragma warning disable SYSLIB0050
            var stub = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
#pragma warning restore SYSLIB0050
            GC.SuppressFinalize(stub);
            return stub;
        }

        private static TitleStage CreateStage(IStageGame? game = null)
        {
            return new TitleStage(game ?? ReflectionHelpers.CreateGame());
        }

        private static Mock<ISound> CreateSoundReturningInstance()
        {
            var sound = new Mock<ISound>();
            return sound;
        }


        private sealed class InputOnlyStageGame : IStageGame
        {
            private readonly bool _canTransition;
            public InputOnlyStageGame(IInputManager inputManager, bool canTransition) { InputManager = inputManager; _canTransition = canTransition; }
            public int MarkStageTransitionCount { get; private set; }
            public IInputManager InputManager { get; }
            public GraphicsDevice GraphicsDevice => null!; public IStageManager StageManager => null!;
            public IConfigManager ConfigManager { get; } = new ConfigManager();
            public IGraphicsManager GraphicsManager => null!; public IResourceManager ResourceManager => null!;
            public Microsoft.Extensions.Logging.ILoggerFactory LoggerFactory => Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
            public bool CanPerformStageTransition() => _canTransition;
            public void MarkStageTransition() => MarkStageTransitionCount++;
            public Point? MapMouseToVirtual(Point windowPoint) => windowPoint;
            public ITextInputSource? GetTextInputSource() => null;
            public int ExitRequests { get; private set; }
            public void RequestExit() => ExitRequests++;
        }

        private static DTXMania.Game.Lib.UI.ConfirmPrompt QuitPrompt(TitleStage stage) =>
            ReflectionHelpers.GetPrivateField<DTXMania.Game.Lib.UI.ConfirmPrompt>(stage, "_quitPrompt")!;

        private sealed class NullGraphicsStageGame : IStageGame
        {
            public GraphicsDevice GraphicsDevice => null!;
            public IStageManager StageManager => null!;
            public IConfigManager ConfigManager { get; } = new ConfigManager();
            public IInputManager InputManager => null!;
            public IGraphicsManager GraphicsManager => null!;

            /// <summary>Test-injected manager; the stage acquires the cached white pixel from it.</summary>
            public IResourceManager? WhitePixelResourceManager { get; init; }

            public IResourceManager ResourceManager => WhitePixelResourceManager!;

            public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
            public bool CanPerformStageTransition() => false;
            public void MarkStageTransition() { }
            public Point? MapMouseToVirtual(Point windowPoint) => null;
            public ITextInputSource? GetTextInputSource() => null;
            public void RequestExit() { }
        }

        private sealed class ControlledTitleStage : TitleStage
        {
            private readonly List<string> _gpuOperations;

            /// <param name="gpuOperations">
            /// Shared op log; the white-pixel acquisition recorded by the injected
            /// <c>IResourceManager</c> mock must land in the same list so the test can
            /// assert the sprite-batch-before-pixel ordering (HPA-796).
            /// </param>
            public ControlledTitleStage(IStageGame game, List<string>? gpuOperations = null)
                : base(game)
            {
                _gpuOperations = gpuOperations ?? new List<string>();
            }

            public List<string> GpuOperations => _gpuOperations;

            public void InvokeOnActivate() => OnActivate();

            protected override SpriteBatch CreateTitleSpriteBatch(
                GraphicsDevice graphicsDevice)
            {
                _gpuOperations.Add("sprite_batch");
#pragma warning disable SYSLIB0050
                var spriteBatch = (SpriteBatch)FormatterServices.GetUninitializedObject(
                    typeof(SpriteBatch));
#pragma warning restore SYSLIB0050
                // The uninitialized MonoGame stub must never reach its finalizer: it would
                // call GraphicsDevice.RemoveResourceReference(null) and crash the test host.
                GC.SuppressFinalize(spriteBatch);
                return spriteBatch;
            }
        }

        /// <summary>
        /// HPA-796: the deleted white-pixel factory seams are replaced by an
        /// IResourceManager mock that records (or throws on) the cached-pixel acquisition.
        /// </summary>
        private static Mock<IResourceManager> CreateGpuTrackingResourceManager(
            List<string> gpuOperations,
            bool throwOnWhitePixelAcquisition)
        {
            var resourceManager = new Mock<IResourceManager>();
            var setup = resourceManager
                .Setup(manager => manager.CreateTextureFromColor(Color.White))
                .Callback(() => gpuOperations.Add("white_pixel"));

            if (throwOnWhitePixelAcquisition)
                setup.Throws(new InvalidOperationException("gpu setup failed"));
            else
                setup.Returns(new Mock<ITexture>().Object);

            return resourceManager;
        }

        private sealed class TestInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
        }

        private sealed class StubInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
        }

        private sealed class TrackingSpriteBatch : SpriteBatch
        {
            public TrackingSpriteBatch() : base(null!)
            {
            }

            public bool WasDisposed { get; private set; }

            protected override void Dispose(bool disposing)
            {
                WasDisposed = true;
            }
        }
    }
}
