using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public class SongTransitionStageLogicTests
    {
        [Theory]
        [InlineData("MASTER", 5)]
        [InlineData("  master  ", 5)]
        [InlineData("BASIC", 6)]
        [InlineData("EXTREME", 8)]
        [InlineData("REAL", 11)]
        [InlineData("Custom", 0)]
        [InlineData("", 0)]
        public void ResolveDifficultySpriteIndex_SingleChartInFirstSlot_UsesChartLabel(string label, int expected)
        {
            var song = CreateSongNode(new SongChart { DifficultyLabel = label, HasDrumChart = true, DrumLevel = 85 });

            Assert.Equal(expected, SongTransitionStage.ResolveDifficultySpriteIndex(song, 0));
        }

        [Fact]
        public void ResolveDifficultySpriteIndex_UsesSelectedChartInLevelOrder()
        {
            var song = CreateSongNode(new SongChart { DifficultyLabel = "MASTER", HasDrumChart = true, DrumLevel = 85 });
            song.DatabaseSong!.Charts.Add(new SongChart { DifficultyLabel = "EXTREME", HasDrumChart = true, DrumLevel = 65 });

            Assert.Equal(8, SongTransitionStage.ResolveDifficultySpriteIndex(song, 0));
            Assert.Equal(5, SongTransitionStage.ResolveDifficultySpriteIndex(song, 1));
        }

        [Fact]
        public void ResolveDifficultySpriteIndex_ClampedCursorOnSingleMasterChart_UsesMasterRow()
        {
            var song = CreateSongNode(new SongChart { DifficultyLabel = "MASTER", HasDrumChart = true, DrumLevel = 85 });

            Assert.Equal(5, SongTransitionStage.ResolveDifficultySpriteIndex(song, 3));
        }

        [Fact]
        public void ResolveDifficultySpriteIndex_WhenChartCannotResolve_ReturnsDtxRow()
        {
            Assert.Equal(0, SongTransitionStage.ResolveDifficultySpriteIndex(null, 0));

            var song = CreateSongNode(new SongChart { DifficultyLabel = "MASTER", HasDrumChart = true, DrumLevel = 85 });
            song.DatabaseSong!.Charts = new List<SongChart>();
            song.DatabaseChart = null;

            Assert.Equal(0, SongTransitionStage.ResolveDifficultySpriteIndex(song, 0));
        }

        [Fact]
        public void GetCurrentDifficultyLevel_WhenChartHasDrumLevel_ShouldReturnDrumLevel()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart { DrumLevel = 38, HasDrumChart = true }));
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 0);

            var result = InvokePrivateMethod<float>(stage, "GetCurrentDifficultyLevel");

            Assert.Equal(38f, result);
        }

        [Theory]
        [InlineData(55f, true, 55, false, 0)]
        [InlineData(25f, false, 0, true, 25)]
        public void GetCurrentDifficultyLevel_WhenDrumLevelMissing_ShouldFallbackToAvailableNonDrumLevel(
            float expectedLevel,
            bool hasGuitarChart,
            int guitarLevel,
            bool hasBassChart,
            int bassLevel)
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
            {
                DrumLevel = 0,
                HasDrumChart = false,
                GuitarLevel = guitarLevel,
                HasGuitarChart = hasGuitarChart,
                BassLevel = bassLevel,
                HasBassChart = hasBassChart,
            }));

            var result = InvokePrivateMethod<float>(stage, "GetCurrentDifficultyLevel");

            Assert.Equal(expectedLevel, result);
        }

        [Fact]
        public void GetCurrentDifficultyLevelDec_PreservesSelectedInstrumentDecimals()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
            {
                DrumLevel = 0,
                GuitarLevel = 78,
                GuitarLevelDec = 33,
                HasGuitarChart = true
            }));
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 0);

            var level = InvokePrivateMethod<float>(stage, "GetCurrentDifficultyLevel");
            var levelDec = InvokePrivateMethod<int>(stage, "GetCurrentDifficultyLevelDec");

            Assert.Equal("8.13", ChartLevelFormatter.Format((int)level, levelDec));
        }

        [Fact]
        public void UpdatePhase_WhenFadeInDurationElapsed_ShouldEnterNormalPhase()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.FadeIn);
            ReflectionHelpers.SetPrivateField(stage, "_elapsedTime", SongTransitionUILayout.Timing.FadeInDuration);

            InvokePrivateMethod(stage, "UpdatePhase");

            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);
        }

        [Fact]
        public void UpdatePhase_WhenFadeOutDurationElapsed_ShouldPerformTransition()
        {
            var stage = CreateStage();
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.FadeOut);
            ReflectionHelpers.SetPrivateField(stage, "_elapsedTime", SongTransitionUILayout.Timing.FadeOutDuration);
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart { DrumLevel = 65, HasDrumChart = true }));
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 2);

            InvokePrivateMethod(stage, "UpdatePhase");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.Is<IStageTransition>(transition => transition is InstantTransition),
                    It.Is<SongPlayRequest>(request =>
                        ReferenceEquals(request.Song, ReflectionHelpers.GetPrivateField<SongListNode>(stage, "_selectedSong")) &&
                        request.Difficulty == 2)),
                Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_WhenActivateAndTransitionAllowed_ShouldTransitionToPerformance()
        {
            var stageManager = new Mock<IStageManager>();
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart { DrumLevel = 50, HasDrumChart = true }));

            InvokePrivateMethod(stage, "ExecuteInputCommand", new DTXMania.Game.Lib.Input.InputCommand(DTXMania.Game.Lib.Input.InputCommandType.Activate, 0.0));

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
            Assert.Equal(2.0, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_WhenBackAndTransitionAllowed_ShouldReturnToSongSelect()
        {
            var stageManager = new Mock<IStageManager>();
            var game = ReflectionHelpers.CreateGame(totalGameTime: 1.5, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new DTXMania.Game.Lib.Input.InputCommand(DTXMania.Game.Lib.Input.InputCommandType.Back, 0.0));

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(transition => transition is InstantTransition),
                    It.Is<StageTransitionPayload>(payload => payload is SongSelectInputHandoff)),
                Times.Once);
            Assert.Equal(1.5, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_WhenDebounceBlocksTransition_ShouldDoNothing()
        {
            var stageManager = new Mock<IStageManager>();
            var game = ReflectionHelpers.CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new DTXMania.Game.Lib.Input.InputCommand(DTXMania.Game.Lib.Input.InputCommandType.Activate, 0.0));
            InvokePrivateMethod(stage, "ExecuteInputCommand", new DTXMania.Game.Lib.Input.InputCommand(DTXMania.Game.Lib.Input.InputCommandType.Back, 0.0));

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>()),
                Times.Never);
            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void PerformTransition_WithSelectedSong_ShouldForwardSongPlayRequestWithoutChart()
        {
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage();
            var selectedSong = CreateSongNode(new SongChart { DrumLevel = 40, HasDrumChart = true });

            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", selectedSong);
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 1);

            InvokePrivateMethod(stage, "PerformTransition");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.Is<IStageTransition>(transition => transition is InstantTransition),
                    It.Is<SongPlayRequest>(request =>
                        ReferenceEquals(request.Song, selectedSong) &&
                        request.Difficulty == 1 &&
                        request.Chart == null)),
                Times.Once);
        }

        [Fact]
        public void PerformTransition_WhenSelectedSongMissing_ShouldPassNullPayload()
        {
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage();
            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "PerformTransition");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.Is<IStageTransition>(transition => transition is InstantTransition),
                    It.Is<SongPlayRequest>(request => request == null)),
                Times.Once);
        }

        [Fact]
        public void TransitionToPerformance_WhenAlreadyInFadeOut_ShouldNotTransitionAgain()
        {
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.FadeOut);

            InvokePrivateMethod(stage, "TransitionToPerformance");

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void Deactivate_ShouldReleaseResourcesAndSuppressHeldRepeats()
        {
            var stage = CreateStage();
            var uiManager = new Mock<DTXMania.Game.Lib.UI.UIManager>();
            var backgroundTexture = new Mock<ITexture>();
            var previewTexture = new Mock<ITexture>();
            var titleFont = new Mock<IFont>();
            var artistFont = new Mock<IFont>();
            var nowLoadingSound = new Mock<ISound>();
            var midiDevice = new TestMidiInputDevice("transition-test", "Transition Test MIDI");
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _,
                new TestMidiDeviceBackend(midiDevice),
                keyboard.GetState);

            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            inputManager.Update(0.05);

            ReflectionHelpers.SetPrivateField(stage, "_uiManager", uiManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_backgroundTexture", backgroundTexture.Object);
            ReflectionHelpers.SetPrivateField(stage, "_previewTexture", previewTexture.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", artistFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_nowLoadingSound", nowLoadingSound.Object);
            ReflectionHelpers.SetPrivateField(stage, "_inputManager", inputManager);
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            stage.Deactivate();

            backgroundTexture.Verify(x => x.RemoveReference(), Times.Once);
            previewTexture.Verify(x => x.RemoveReference(), Times.Once);
            titleFont.Verify(x => x.RemoveReference(), Times.Once);
            artistFont.Verify(x => x.RemoveReference(), Times.Once);
            nowLoadingSound.Verify(x => x.RemoveReference(), Times.Once);
            // The shared game manager is borrowed, never disposed. StageManager
            // owns the departure queue boundary; this teardown only suppresses repeats.
            Assert.Equal(0, midiDevice.DisposeCount);
            Assert.Equal(InputCommandType.Activate, inputManager.GetNextCommand()?.Type);
            for (int i = 0; i < 3; i++)
                inputManager.Update(0.1);
            Assert.Null(inputManager.GetNextCommand());
            Assert.Equal(StagePhase.Inactive, stage.CurrentPhase);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(stage, "_uiManager"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(stage, "_backgroundTexture"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(stage, "_previewTexture"));
            Assert.Null(ReflectionHelpers.GetPrivateField<InputManager>(stage, "_inputManager"));
        }

        [Fact]
        public void Activate_WhenSongPlayRequestProvided_ShouldCaptureSelectionBeforeGraphicsInitialization()
        {
            var resourceManager = new Mock<IResourceManager>();
            var game = ReflectionHelpers.CreateGame();
            var selectedSong = CreateSongNode(new SongChart { DrumLevel = 42, HasDrumChart = true });
            ReflectionHelpers.SetPrivateField(game, "<ResourceManager>k__BackingField", resourceManager.Object);
            var stage = CreateStage(game);
            var payload = new SongPlayRequest(selectedSong, 3);

            Record.Exception(() => stage.Activate(payload));

            Assert.Same(selectedSong, ReflectionHelpers.GetPrivateField<SongListNode>(stage, "_selectedSong"));
            Assert.Equal(3, ReflectionHelpers.GetPrivateField<int>(stage, "_selectedDifficulty"));
        }

        [Fact]
        public void PerformTransition_WhenActivatedWithChart_ShouldForwardSameChartToPerformance()
        {
            // The typed play request may carry a pre-parsed chart; the transition
            // stage must forward it so PerformanceStage does not reparse the file.
            var resourceManager = new Mock<IResourceManager>();
            var game = ReflectionHelpers.CreateGame();
            ReflectionHelpers.SetPrivateField(game, "<ResourceManager>k__BackingField", resourceManager.Object);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            var selectedSong = CreateSongNode(new SongChart { DrumLevel = 40, HasDrumChart = true });
            var parsedChart = new ParsedChart("prepared.dtx");
            var payload = new SongPlayRequest(selectedSong, 2, parsedChart);

            Record.Exception(() => stage.Activate(payload));
            InvokePrivateMethod(stage, "PerformTransition");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.Is<IStageTransition>(t => t is InstantTransition),
                    It.Is<SongPlayRequest>(request =>
                        ReferenceEquals(request, payload) &&
                        ReferenceEquals(request.Chart, parsedChart))),
                Times.Once);
        }

        [Fact]
        public void LoadBackground_WhenReloadFails_ShouldReleaseExistingTextureAndFallbackToNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var existingBackground = new Mock<ITexture>();
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_backgroundTexture", existingBackground.Object);
            resourceManager
                .Setup(x => x.LoadTexture(SongTransitionUILayout.Background.DefaultBackgroundPath))
                .Throws(new InvalidOperationException("missing background"));

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadBackground");

            existingBackground.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_backgroundTexture"));
        }

        [Fact]
        public void LoadSound_WhenPrimarySoundFails_ShouldFallbackToDecideSound()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var fallbackSound = new Mock<ISound>();
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Now loading.ogg"))
                .Throws(new InvalidOperationException("missing now loading"));
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Decide.ogg"))
                .Returns(fallbackSound.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSound");

            Assert.Same(fallbackSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_nowLoadingSound"));
        }

        [Fact]
        public void OnUpdate_WhenAutoTransitionDelayElapsed_ShouldTransitionToPerformance()
        {
            var stageManager = new Mock<IStageManager>();
            var game = ReflectionHelpers.CreateGame(totalGameTime: 3.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);

            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart { DrumLevel = 55, HasDrumChart = true }));
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            ReflectionHelpers.SetPrivateField(stage, "_elapsedTime", SongTransitionUILayout.Timing.AutoTransitionDelay);

            InvokePrivateMethod(stage, "OnUpdate", 0.0);

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
            Assert.Equal(3.0, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void OnUpdate_WhenAutoTransitionDelayElapsedButDebounceBlocks_ShouldNotTransition()
        {
            // Covers the false branch of _game.CanPerformStageTransition() in the auto-transition
            // path: the auto-transition delay has elapsed, but the debounce window hasn't expired.
            var stageManager = new Mock<IStageManager>();
            var game = ReflectionHelpers.CreateGame(totalGameTime: 0.3, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);

            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart { DrumLevel = 55, HasDrumChart = true }));
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            ReflectionHelpers.SetPrivateField(stage, "_elapsedTime", SongTransitionUILayout.Timing.AutoTransitionDelay);

            InvokePrivateMethod(stage, "OnUpdate", 0.0);

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
            Assert.Equal(0.0, ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void LoadFonts_WhenReloadFails_ShouldReleaseExistingFontsAndLeaveFieldsNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var titleFont = new Mock<IFont>();
            var artistFont = new Mock<IFont>();

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", artistFont.Object);

            resourceManager
                .Setup(x => x.LoadFont("BIZUDPGothic", SongTransitionUILayout.SongTitle.FontSize))
                .Throws(new InvalidOperationException("missing title font"));
            resourceManager
                .Setup(x => x.LoadFont("BIZUDPGothic", SongTransitionUILayout.Artist.FontSize))
                .Throws(new InvalidOperationException("missing artist font"));

            InvokePrivateMethod(stage, "LoadFonts");

            titleFont.Verify(x => x.RemoveReference(), Times.Once);
            artistFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistFont"));
        }

        [Fact]
        public void LoadFonts_WhenReloadSucceeds_ShouldReplaceExistingFonts()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var oldTitleFont = new Mock<IFont>();
            var oldArtistFont = new Mock<IFont>();
            var newTitleFont = new Mock<IFont>();
            var newArtistFont = new Mock<IFont>();

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", oldTitleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", oldArtistFont.Object);

            // With no skin theme, titles and artists use the BIZ UDPGothic default.
            resourceManager
                .Setup(x => x.LoadFont("BIZUDPGothic", SongTransitionUILayout.SongTitle.FontSize))
                .Returns(newTitleFont.Object);
            resourceManager
                .Setup(x => x.LoadFont("BIZUDPGothic", SongTransitionUILayout.Artist.FontSize))
                .Returns(newArtistFont.Object);

            InvokePrivateMethod(stage, "LoadFonts");

            oldTitleFont.Verify(x => x.RemoveReference(), Times.Once);
            oldArtistFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Same(newTitleFont.Object, ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleFont"));
            Assert.Same(newArtistFont.Object, ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistFont"));
        }

        [Fact]
        public void InitializeUI_WhenSongSelectionExists_ShouldPopulatePanelAndActivateRootContainer()
        {
            var game = ReflectionHelpers.CreateGame();
            ReflectionHelpers.SetPrivateField(game, "_graphicsDeviceService", new StubGraphicsDeviceService());

            var stage = CreateStage(game);
            var resourceManager = new Mock<IResourceManager>();
            var titleFont = new Mock<IFont>();
            var artistFont = new Mock<IFont>();
            var selectedSong = CreateSongNode(new SongChart { DifficultyLabel = "MASTER", DrumLevel = 62, HasDrumChart = true });

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", selectedSong);
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 2);
            resourceManager
                .Setup(x => x.LoadFont("BIZUDPGothic", SongTransitionUILayout.SongTitle.FontSize))
                .Returns(titleFont.Object);
            resourceManager
                .Setup(x => x.LoadFont("BIZUDPGothic", SongTransitionUILayout.Artist.FontSize))
                .Returns(artistFont.Object);
            resourceManager
                .Setup(x => x.LoadTexture("Graphics/5_preimage default.png"))
                .Returns((ITexture?)null);
            resourceManager
                .Setup(x => x.LoadTexture(TexturePath.DifficultySprite))
                .Returns((ITexture?)null);

            InvokePrivateMethod(stage, "InitializeUI");

            var panel = ReflectionHelpers.GetPrivateField<DTXMania.Game.Lib.UI.Components.UIPanel>(stage, "_mainPanel");
            var uiManager = ReflectionHelpers.GetPrivateField<DTXMania.Game.Lib.UI.UIManager>(stage, "_uiManager");

            Assert.NotNull(panel);
            Assert.NotNull(uiManager);
            Assert.Equal("Test Song", ReflectionHelpers.GetPrivateField<string>(stage, "_songTitle"));
            Assert.Equal("Test Artist", ReflectionHelpers.GetPrivateField<string>(stage, "_artistName"));
            Assert.Equal(5, ReflectionHelpers.GetPrivateField<int>(stage, "_difficultySpriteIndex"));
            Assert.Equal(Vector2.Zero, panel!.Position);
            Assert.Equal(PanelLayoutMode.Manual, panel.LayoutMode);
            Assert.Equal(Color.DarkBlue * 0.8f, panel.BackgroundColor);
            Assert.True(panel.IsActive);
            Assert.Single(uiManager!.RootContainers);
            Assert.Same(panel, uiManager.RootContainers[0]);
            Assert.Same(panel, uiManager.FocusedContainer);
        }

        [Fact]
        public void LoadPreviewImage_WhenPrimaryPreviewExists_ShouldLoadAbsolutePreviewPath()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var previewTexture = new Mock<ITexture>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var chartPath = Path.Combine(tempDir, "sample.dtx");
                var previewFileName = "preview.png";
                var previewPath = Path.Combine(tempDir, previewFileName);
                File.WriteAllText(chartPath, "chart");
                File.WriteAllText(previewPath, "preview");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
                {
                    FilePath = chartPath,
                    PreviewImage = previewFileName
                }));
                var previewTextureResult = previewTexture.Object;
                resourceManager
                    .Setup(x => x.TryLoadTexture(Path.GetFullPath(previewPath), out previewTextureResult))
                    .Returns(true);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                resourceManager.Verify(x => x.TryLoadTexture(Path.GetFullPath(previewPath), out It.Ref<ITexture>.IsAny), Times.Once);
                Assert.Same(previewTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void LoadPreviewImage_WhenPrimaryDecodeFails_ShouldDisposeFallbackAndTryJacket()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var whiteFallback = new Mock<ITexture>();
            var jacketTexture = new Mock<ITexture>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var chartPath = Path.Combine(tempDir, "sample.dtx");
                var primaryPreviewPath = Path.Combine(tempDir, "custom-preview.png");
                var jacketPath = Path.Combine(tempDir, "jacket.png");
                File.WriteAllText(chartPath, "chart");
                File.WriteAllText(primaryPreviewPath, "corrupt");
                File.WriteAllText(jacketPath, "jacket");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
                {
                    FilePath = chartPath,
                    PreviewImage = "custom-preview.png"
                }));

                var absolutePrimaryPreviewPath = Path.GetFullPath(primaryPreviewPath);
                var whiteFallbackResult = whiteFallback.Object;
                resourceManager
                    .Setup(x => x.TryLoadTexture(absolutePrimaryPreviewPath, out whiteFallbackResult))
                    .Returns(false);
                var jacketResult = jacketTexture.Object;
                resourceManager
                    .Setup(x => x.TryLoadTexture(jacketPath, out jacketResult))
                    .Returns(true);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                Assert.Same(jacketTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
                whiteFallback.Verify(x => x.Dispose(), Times.Once);
                whiteFallback.Verify(x => x.RemoveReference(), Times.Never);
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void LoadPreviewImage_WhenSelectedSongMissing_ShouldLoadDefaultPreview()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var defaultPreview = new Mock<ITexture>();

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", null);
            resourceManager
                .Setup(x => x.LoadTexture("Graphics/5_preimage default.png"))
                .Returns(defaultPreview.Object);

            InvokePrivateMethod(stage, "LoadPreviewImage");

            Assert.Same(defaultPreview.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
        }

        [Fact]
        public void LoadPreviewImage_WhenPrimaryPreviewMissingButFallbackExists_ShouldReleaseOldAndLoadFallback()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var existingPreview = new Mock<ITexture>();
            var fallbackTexture = new Mock<ITexture>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var chartPath = Path.Combine(tempDir, "sample.dtx");
                var previewFileName = "missing-preview.png";
                var fallbackPreviewPath = Path.Combine(tempDir, "preview.jpg");
                File.WriteAllText(chartPath, "chart");
                File.WriteAllText(fallbackPreviewPath, "fallback");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_previewTexture", existingPreview.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
                {
                    FilePath = chartPath,
                    PreviewImage = previewFileName
                }));

                var fallbackTextureResult = fallbackTexture.Object;
                resourceManager
                    .Setup(x => x.TryLoadTexture(fallbackPreviewPath, out fallbackTextureResult))
                    .Returns(true);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                existingPreview.Verify(x => x.RemoveReference(), Times.Once);
                resourceManager.Verify(x => x.TryLoadTexture(fallbackPreviewPath, out It.Ref<ITexture>.IsAny), Times.Once);
                Assert.Same(fallbackTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        /// <summary>
        /// HPA-1020: with no #PREIMAGE, an uppercase JACKET.PNG must load
        /// through the transition fallback's exact-first resolution. The
        /// texture mock matches case-insensitively: on case-insensitive
        /// volumes the resolver returns the exact-hit authored spelling,
        /// on Linux the on-disk spelling.
        /// </summary>
        [Trait("Category", "LinuxCase")]
        [Fact]
        public void LoadPreviewImage_WhenOnlyUppercaseJacketExists_ShouldLoadJacketFallback()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var jacketTexture = new Mock<ITexture>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var chartPath = Path.Combine(tempDir, "sample.dtx");
                File.WriteAllText(chartPath, "chart");
                File.WriteAllText(Path.Combine(tempDir, "JACKET.PNG"), "jacket");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
                {
                    FilePath = chartPath,
                    PreviewImage = null
                }));

                var jacketTextureResult = jacketTexture.Object;
                resourceManager
                    .Setup(x => x.TryLoadTexture(
                        It.Is<string>(path => path.EndsWith("jacket.png", StringComparison.OrdinalIgnoreCase)),
                        out jacketTextureResult))
                    .Returns(true);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                Assert.Same(jacketTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void LoadPreviewImage_WhenPrimaryLoadThrows_ShouldReleaseOldAndLeavePreviewNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var existingPreview = new Mock<ITexture>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var chartPath = Path.Combine(tempDir, "sample.dtx");
                var previewFileName = "badpreview.png";
                var primaryPreviewPath = Path.Combine(tempDir, previewFileName);
                File.WriteAllText(chartPath, "chart");
                File.WriteAllText(primaryPreviewPath, "primary");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_previewTexture", existingPreview.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
                {
                    FilePath = chartPath,
                    PreviewImage = previewFileName
                }));

                resourceManager
                    .Setup(x => x.TryLoadTexture(Path.GetFullPath(primaryPreviewPath), out It.Ref<ITexture>.IsAny))
                    .Throws(new InvalidOperationException("primary failed"));

                InvokePrivateMethod(stage, "LoadPreviewImage");

                existingPreview.Verify(x => x.RemoveReference(), Times.Once);
                Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void LoadPreviewImage_WhenDirectoryPathContainsFallback_ShouldLoadFallbackTexture()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var fallbackTexture = new Mock<ITexture>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var fallbackPreviewPath = Path.Combine(tempDir, "jacket.png");
                File.WriteAllText(fallbackPreviewPath, "fallback");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", new SongListNode
                {
                    DirectoryPath = tempDir,
                    DatabaseChart = new SongChart { PreviewImage = null },
                    DatabaseSong = new SongEntity { Charts = new List<SongChart>() },
                });

                var fallbackTextureResult = fallbackTexture.Object;
                resourceManager
                    .Setup(x => x.TryLoadTexture(fallbackPreviewPath, out fallbackTextureResult))
                    .Returns(true);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                resourceManager.Verify(x => x.TryLoadTexture(fallbackPreviewPath, out It.Ref<ITexture>.IsAny), Times.Once);
                Assert.Same(fallbackTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void LoadPreviewImage_WhenAllFallbacksFail_ShouldAttemptDefaultPreview()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var defaultPreview = new Mock<ITexture>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var chartPath = Path.Combine(tempDir, "sample.dtx");
                File.WriteAllText(chartPath, "chart");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
                {
                    FilePath = chartPath,
                    PreviewImage = null
                }));

                resourceManager
                    .Setup(x => x.LoadTexture("Graphics/5_preimage default.png"))
                    .Returns(defaultPreview.Object);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                Assert.Same(defaultPreview.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void LoadPreviewImage_WhenDefaultPreviewFails_ShouldLeavePreviewNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var chartPath = Path.Combine(tempDir, "sample.dtx");
                File.WriteAllText(chartPath, "chart");

                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
                ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart
                {
                    FilePath = chartPath,
                    PreviewImage = null
                }));

                resourceManager
                    .Setup(x => x.LoadTexture("Graphics/5_preimage default.png"))
                    .Throws(new InvalidOperationException("default failed"));

                InvokePrivateMethod(stage, "LoadPreviewImage");

                Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void LoadSound_WhenReloadWithExistingSound_ShouldReleaseOldBeforeLoadingNew()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var existingSound = new Mock<ISound>();
            var newSound = new Mock<ISound>();

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_nowLoadingSound", existingSound.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Now loading.ogg"))
                .Returns(newSound.Object);

            InvokePrivateMethod(stage, "LoadSound");

            existingSound.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Same(newSound.Object, ReflectionHelpers.GetPrivateField<ISound>(stage, "_nowLoadingSound"));
        }

        [Fact]
        public void LoadSound_WhenBothPrimaryAndFallbackFail_ShouldLeaveNowLoadingSoundNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Now loading.ogg"))
                .Throws(new InvalidOperationException("primary failed"));
            resourceManager
                .Setup(x => x.LoadSound("Sounds/Decide.ogg"))
                .Throws(new InvalidOperationException("fallback failed"));

            InvokePrivateMethod(stage, "LoadSound");

            Assert.Null(ReflectionHelpers.GetPrivateField<ISound>(stage, "_nowLoadingSound"));
        }

        [Fact]
        public void PlayNowLoadingSound_WhenSoundIsNull_ShouldReturnEarly()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_nowLoadingSound", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "PlayNowLoadingSound"));

            Assert.Null(exception);
        }

        [Fact]
        public void PlayNowLoadingSound_WhenPlayThrows_ShouldSwallowException()
        {
            var stage = CreateStage();
            var sound = new Mock<ISound>();
            sound.Setup(x => x.Play(0.9f)).Throws(new InvalidOperationException("play failed"));
            ReflectionHelpers.SetPrivateField(stage, "_nowLoadingSound", sound.Object);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "PlayNowLoadingSound"));

            Assert.Null(exception);
        }

        [Fact]
        public void PlayNowLoadingSound_WhenSoundExists_ShouldPlayConfiguredVolume()
        {
            var stage = CreateStage();
            var sound = new Mock<ISound>();
            ReflectionHelpers.SetPrivateField(stage, "_nowLoadingSound", sound.Object);

            InvokePrivateMethod(stage, "PlayNowLoadingSound");

            sound.Verify(x => x.Play(0.9f), Times.Once);
        }

        [Fact]
        public void LoadBackground_WhenLoadSucceeds_ShouldReleaseExistingTextureAndStoreNewBackground()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var oldBackground = new Mock<ITexture>();
            var newBackground = new Mock<ITexture>();

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_backgroundTexture", oldBackground.Object);
            resourceManager
                .Setup(x => x.LoadTexture(SongTransitionUILayout.Background.DefaultBackgroundPath))
                .Returns(newBackground.Object);

            InvokePrivateMethod(stage, "LoadBackground");

            oldBackground.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Same(newBackground.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_backgroundTexture"));
        }

        [Fact]
        public void LoadDifficultySprite_WhenBaseTextureHasNoBackingTexture_ShouldLeaveDifficultySpriteNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var baseTexture = new Mock<ITexture>();
            baseTexture.SetupGet(x => x.Texture).Returns((Texture2D?)null);

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            resourceManager
                .Setup(x => x.LoadTexture(TexturePath.DifficultySprite))
                .Returns(baseTexture.Object);

            InvokePrivateMethod(stage, "LoadDifficultySprite");

            Assert.Null(ReflectionHelpers.GetPrivateField<ManagedSpriteTexture>(stage, "_difficultySprite"));
        }

        [Fact]
        public void LoadDifficultySprite_WhenExistingSpriteAndBaseTextureExist_ShouldReplaceSprite()
        {
            var game = ReflectionHelpers.CreateGame();
            ReflectionHelpers.SetPrivateField(game, "_graphicsDeviceService", new StubGraphicsDeviceService());

            var stage = CreateStage(game);
            var resourceManager = new Mock<IResourceManager>();
            var oldSprite = ReflectionHelpers.CreateUninitialized<ManagedSpriteTexture>();
            var baseTexture = new Mock<ITexture>();
            var backingTexture = ReflectionHelpers.CreateUninitialized<Texture2D>();

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_difficultySprite", oldSprite);
            ReflectionHelpers.SetPrivateField(oldSprite, "_referenceCount", 3);

            baseTexture.SetupGet(x => x.Texture).Returns(backingTexture);
            resourceManager
                .Setup(x => x.LoadTexture(TexturePath.DifficultySprite))
                .Returns(baseTexture.Object);

            InvokePrivateMethod(stage, "LoadDifficultySprite");

            var loadedSprite = ReflectionHelpers.GetPrivateField<ManagedSpriteTexture>(stage, "_difficultySprite");
            Assert.NotNull(loadedSprite);
            Assert.NotSame(oldSprite, loadedSprite);
            Assert.Equal(2, oldSprite.ReferenceCount);
            Assert.Same(backingTexture, loadedSprite!.Texture);
            Assert.Equal(TexturePath.DifficultySprite, loadedSprite.SourcePath);
        }

        [Fact]
        public void HandleInput_WhenInputManagerIsNull_ShouldReturnEarly()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "HandleInput"));

            Assert.Null(exception);
        }

        [Fact]
        public void HandleInput_WhenQueuedActivateCommandPresent_ShouldDrainQueueAndTransition()
        {
            var stageManager = new Mock<IStageManager>();
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var inputManager = new DTXMania.Test.Helpers.FakeInputManager();

            stage.StageManager = stageManager.Object;
            inputManager.QueueCommand(new InputCommand(InputCommandType.Activate, 0.0));
            ReflectionHelpers.SetPrivateField(stage, "_inputManager", inputManager);
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(new SongChart { DrumLevel = 50, HasDrumChart = true }));

            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
            Assert.Null(inputManager.GetNextCommand());
        }

        [Fact]
        public void GetCurrentDifficultyLevel_WhenSelectedSongIsNull_ShouldReturnZero()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", null);

            var result = InvokePrivateMethod<float>(stage, "GetCurrentDifficultyLevel");

            Assert.Equal(0f, result);
        }

        [Fact]
        public void GetCurrentDifficultyLevel_WhenSongHasNoDatabaseSong_ShouldReturnZero()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", new SongListNode
            {
                DatabaseSong = null,
                DatabaseChart = new SongChart(),
            });

            var result = InvokePrivateMethod<float>(stage, "GetCurrentDifficultyLevel");

            Assert.Equal(0f, result);
        }

        [Fact]
        public void LoadDifficultySprite_WhenBaseTextureMissing_ShouldLeaveDifficultySpriteNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            resourceManager
                .Setup(x => x.LoadTexture(TexturePath.DifficultySprite))
                .Returns((ITexture?)null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "LoadDifficultySprite"));

            Assert.Null(exception);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(stage, "_difficultySprite"));
        }

        [Fact]
        public void OnDraw_WhenSpriteBatchIsNull_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnDraw", 0.0));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawText_WhenFontsMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawText",
                ReflectionHelpers.CreateUninitializedSpriteBatch()));

            Assert.Null(exception);
        }

        [Theory]
        [InlineData(75, 3, "PLAY 0.75x · PITCH +3 st")]
        [InlineData(100, 0, "")] // NX says nothing at normal speed and pitch
        [InlineData(100, 2, "PLAY 1.00x · PITCH +2 st")]
        [InlineData(150, -12, "PLAY 1.50x · PITCH -12 st")]
        public void CreatePlaybackProfileText_WhenConfigured_ShouldUseCanonicalFormatting(
            int playSpeedPercent,
            int pitchSemitones,
            string expected)
        {
            var game = ReflectionHelpers.CreateGame();
            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(x => x.Config).Returns(new ConfigData
            {
                PlaySpeedPercent = playSpeedPercent,
                PitchSemitones = pitchSemitones,
            });
            ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", configManager.Object);
            var stage = CreateStage(game);

            var result = InvokePrivateMethod<string>(stage, "CreatePlaybackProfileText");

            Assert.Equal(expected, result);
        }

        [Fact]
        public void CreatePlaybackProfileText_WhenCultureUsesDecimalComma_ShouldRemainInvariant()
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                var game = ReflectionHelpers.CreateGame();
                var configManager = new Mock<IConfigManager>();
                configManager.SetupGet(x => x.Config).Returns(new ConfigData
                {
                    PlaySpeedPercent = 75,
                    PitchSemitones = 3,
                });
                ReflectionHelpers.SetPrivateField(game, "<ConfigManager>k__BackingField", configManager.Object);
                var stage = CreateStage(game);

                var result = InvokePrivateMethod<string>(stage, "CreatePlaybackProfileText");

                Assert.Equal("PLAY 0.75x · PITCH +3 st", result);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Fact]
        public void DrawText_WhenPlaybackProfileExists_ShouldDrawAtPlaybackProfilePosition()
        {
            var stage = CreateStage();
            var artistFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", artistFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistName", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", "PLAY 0.75x · PITCH +3 st");

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            artistFont.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                "PLAY 0.75x · PITCH +3 st",
                SongTransitionUILayout.PlaybackProfile.Position,
                SongTransitionUILayout.PlaybackProfile.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
        }

        // HPA-736 regression: the artist display face may be Orbitron, whose
        // baked cmap has no U+00B7 — while "PLAY 0.75x · PITCH +3 st" always
        // contains one. The profile caption must take the theme's mono face
        // (or the serif fallback), never the artist display face.

        private static Mock<IFont> FontCovering(Func<char, bool> supports)
        {
            var font = new Mock<IFont>();
            font.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
                .Returns((char c) => supports(c));
            return font;
        }

        // Orbitron-like: printable ASCII only — no U+00B7, no CJK.
        private static Mock<IFont> OrbitronLikeFont() => FontCovering(
            c => c >= ' ' && c <= '~');

        // ShareTechMono-like: ASCII + the middle dot the profile text needs.
        private static Mock<IFont> MonoLikeFont() => FontCovering(
            c => c == '·' || (c >= ' ' && c <= '~'));

        // NotoSerifJP-like: covers everything.
        private static Mock<IFont> SerifFont() => FontCovering(_ => true);

        [Fact]
        public void DrawText_WhenPlaybackProfileFontCovers_ShouldDrawProfileOnMonoFace()
        {
            var stage = CreateStage();
            // Pin the shadow title style: the artist verify below expects the
            // DrawStringWithShadow call that style makes (the NX edge style
            // draws through EdgeText instead).
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .SetupGet(x => x.CurrentTheme)
                .Returns(SkinTheme.Parse(new[] { "Transition.TitleStyle=shadow" }));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            var orbitronArtist = OrbitronLikeFont();
            var serifArtist = SerifFont();
            var monoProfile = MonoLikeFont();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", serifArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", orbitronArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", monoProfile.Object);
            ReflectionHelpers.SetPrivateField(stage, "_songTitle", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistName", "AC/DC");
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", "PLAY 0.75x · PITCH +3 st");

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            // The ASCII artist still takes the Orbitron display face...
            orbitronArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), "AC/DC",
                SongTransitionUILayout.Artist.Position,
                SongTransitionUILayout.Artist.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
            // ...but the middle-dot profile takes the mono caption face, never
            // the artist display face that cannot render '·'.
            monoProfile.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                "PLAY 0.75x · PITCH +3 st",
                SongTransitionUILayout.PlaybackProfile.Position,
                SongTransitionUILayout.PlaybackProfile.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
            orbitronArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(text => text.Contains("PLAY", StringComparison.Ordinal)),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
            serifArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(text => text.Contains("PLAY", StringComparison.Ordinal)),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
        }

        [Fact]
        public void DrawText_WhenPlaybackProfileFontCannotCover_ShouldFallBackToSerifArtistFont()
        {
            var stage = CreateStage();
            var orbitronArtist = OrbitronLikeFont();
            var serifArtist = SerifFont();
            // A themed profile face that still lacks U+00B7 must not win.
            var orbitronProfile = OrbitronLikeFont();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", serifArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", orbitronArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", orbitronProfile.Object);
            ReflectionHelpers.SetPrivateField(stage, "_songTitle", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistName", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", "PLAY 0.75x · PITCH +3 st");

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            serifArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                "PLAY 0.75x · PITCH +3 st",
                SongTransitionUILayout.PlaybackProfile.Position,
                SongTransitionUILayout.PlaybackProfile.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
            orbitronProfile.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
        }

        [Fact]
        public void DrawText_WhenNoPlaybackProfileFont_ShouldKeepLegacySerifArtistFont()
        {
            var stage = CreateStage();
            var serifArtist = SerifFont();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", serifArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_songTitle", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistName", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", "PLAY 1.00x · PITCH 0 st");

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            serifArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                "PLAY 1.00x · PITCH 0 st",
                SongTransitionUILayout.PlaybackProfile.Position,
                SongTransitionUILayout.PlaybackProfile.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
        }

        // HPA-736 merge review: the song-title family may resolve to BIZ
        // UDPGothic, so "the serif artist font" is not a coverage guarantee.
        // An explicit NotoSerifJP face sits between the themed roles and the
        // legacy song-title fonts for every drawn string.

        [Fact]
        public void DrawText_WhenPlaybackFacesCannotCover_ShouldDrawOnPlaybackSerif()
        {
            var stage = CreateStage();
            var orbitronProfile = OrbitronLikeFont();
            // The song-title family faces sit in the preferred chain now, so
            // they must genuinely lack U+00B7 for the serif to win.
            var orbitronArtist = OrbitronLikeFont();
            var orbitronTitle = OrbitronLikeFont();
            var playbackSerif = SerifFont();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", orbitronTitle.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", orbitronArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", orbitronProfile.Object);
            ReflectionHelpers.SetPrivateField(stage, "_playbackSerifFont", playbackSerif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_songTitle", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistName", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", "PLAY 0.75x · PITCH +3 st");

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            playbackSerif.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                "PLAY 0.75x · PITCH +3 st",
                SongTransitionUILayout.PlaybackProfile.Position,
                SongTransitionUILayout.PlaybackProfile.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
            // No preferred face covers the middle dot, so none of them draws
            // the profile while the explicit serif is loaded.
            orbitronArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(text => text.Contains("PLAY", StringComparison.Ordinal)),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
            orbitronTitle.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(text => text.Contains("PLAY", StringComparison.Ordinal)),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
            orbitronProfile.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
        }

        [Fact]
        public void DrawText_WhenSongTitleFamilyCovers_ShouldDrawProfileOnArtistSizeFace()
        {
            // HPA-736 merge review: the song-title family faces join the
            // preferred chain between the mono caption face and the explicit
            // Noto serif, so a covering family (e.g. BIZ UDPGothic) keeps its
            // playback captions in-family. Artist size is tried before title
            // size.
            var stage = CreateStage();
            var orbitronProfile = OrbitronLikeFont();
            var familyArtist = SerifFont();
            var familyTitle = SerifFont();
            var playbackSerif = SerifFont();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", familyTitle.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", familyArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", orbitronProfile.Object);
            ReflectionHelpers.SetPrivateField(stage, "_playbackSerifFont", playbackSerif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_songTitle", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistName", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", "PLAY 0.75x · PITCH +3 st");

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            familyArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                "PLAY 0.75x · PITCH +3 st",
                SongTransitionUILayout.PlaybackProfile.Position,
                SongTransitionUILayout.PlaybackProfile.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
            familyTitle.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(text => text.Contains("PLAY", StringComparison.Ordinal)),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
            playbackSerif.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(text => text.Contains("PLAY", StringComparison.Ordinal)),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
        }

        [Fact]
        public void DrawText_WhenTitleFacesCannotCover_ShouldDrawOnTitleSerif()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .SetupGet(x => x.CurrentTheme)
                .Returns(SkinTheme.Parse(new[] { "Transition.TitleStyle=shadow" }));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            // Both preferred faces lack U+00B7; only the explicit serif covers.
            var orbitronTitle = OrbitronLikeFont();
            var bizTitle = OrbitronLikeFont();
            var serifTitle = SerifFont();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", bizTitle.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", orbitronTitle.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_titleSerifFont", serifTitle.Object);
            ReflectionHelpers.SetPrivateField(stage, "_songTitle", "Song · Title");
            ReflectionHelpers.SetPrivateField(stage, "_artistName", null);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", string.Empty);

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            serifTitle.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), "Song · Title",
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Once);
            bizTitle.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), "Song · Title",
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
            orbitronTitle.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
        }

        [Fact]
        public void DrawText_WhenArtistFacesCannotCover_ShouldDrawOnArtistSerif()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .SetupGet(x => x.CurrentTheme)
                .Returns(SkinTheme.Parse(new[] { "Transition.TitleStyle=shadow" }));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            var orbitronArtist = OrbitronLikeFont();
            var bizArtist = OrbitronLikeFont();
            var serifArtist = SerifFont();
            ReflectionHelpers.SetPrivateField(stage, "_titleFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", bizArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", orbitronArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistSerifFont", serifArtist.Object);
            ReflectionHelpers.SetPrivateField(stage, "_songTitle", null);
            ReflectionHelpers.SetPrivateField(stage, "_artistName", "Artist · Name");
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileText", string.Empty);

            InvokePrivateMethod(stage, "DrawText", ReflectionHelpers.CreateUninitializedSpriteBatch());

            serifArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), "Artist · Name",
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Once);
            bizArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), "Artist · Name",
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
            orbitronArtist.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()),
                Times.Never);
        }

        [Fact]
        public void DrawDifficultyBackground_WhenWhitePixelMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_whitePixel", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawDifficultyBackground",
                ReflectionHelpers.CreateUninitializedSpriteBatch()));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawDifficultySprite_WhenDifficultySpriteMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_difficultySprite", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawDifficultySprite",
                ReflectionHelpers.CreateUninitializedSpriteBatch()));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawDifficultyLevelNumber_WhenLevelNumberFontMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_levelNumberFont", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawDifficultyLevelNumber",
                ReflectionHelpers.CreateUninitializedSpriteBatch()));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawPreviewImage_WhenPreviewTextureMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_previewTexture", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawPreviewImage",
                ReflectionHelpers.CreateUninitializedSpriteBatch()));

            Assert.Null(exception);
        }

        #region Shared InputManager Boundary Tests (HPA-804)

        [Fact]
        public void Activate_ShouldSuppressHeldKeyRepeats()
        {
            var game = ReflectionHelpers.CreateGame();
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard);
            var stage = CreateStage(game);

            // Commands queued by the previous stage are drained by StageManager's
            // ingress boundary; this direct activation unit test reproduces that
            // host ordering explicitly, then checks held-key repeat suppression.
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(
                Microsoft.Xna.Framework.Input.Keys.Enter,
                Microsoft.Xna.Framework.Input.Keys.Escape));
            inputManager.Update(0.05);
            inputManager.ClearPendingCommands();

            // Headless Activate fails at graphics init (the uninitialized game's
            // GraphicsDevice getter throws); repeat suppression runs first.
            Record.Exception(() => stage.Activate());

            Assert.Empty(inputManager.GetInputCommands());
            for (int i = 0; i < 3; i++)
                inputManager.Update(0.1);
            Assert.Empty(inputManager.GetInputCommands());
        }


        [Fact]
        public void Activate_ShouldNotOwnPendingCommandBoundary()
        {
            var game = ReflectionHelpers.CreateGame();
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard);
            var stage = CreateStage(game);
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            inputManager.Update(0.05);

            Record.Exception(() => stage.Activate());

            var command = Assert.Single(inputManager.GetInputCommands());
            Assert.Equal(InputCommandType.Activate, command.Type);
        }

        [Fact]
        public void HeldActivateKey_AfterActivation_ShouldNotSkipLoading_UntilReleasedAndPressed()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            inputManager.Update(0.05);
            inputManager.ClearPendingCommands(); // StageManager ingress boundary in production
            Record.Exception(() => stage.Activate());

            // Still held past the repeat delay: suppression means no command is queued.
            for (int i = 0; i < 3; i++)
                inputManager.Update(0.1);
            Assert.Empty(inputManager.GetInputCommands());
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);

            // Release clears suppression; a fresh press queues a new Activate command.
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState());
            inputManager.Update(0.05);
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            inputManager.Update(0.05);

            Assert.True(inputManager.IsCommandPressed(InputCommandType.Activate));

            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
        }

        [Fact]
        public void HandleInput_WhenTransitionAccepted_ShouldDiscardRestOfQueuedBatch()
        {
            var inputManager = new DTXMania.Test.Helpers.FakeInputManager();
            var mockGame = new Mock<IStageGame>();
            var marks = 0;
            mockGame.Setup(g => g.InputManager).Returns(inputManager);
            mockGame.Setup(g => g.CanPerformStageTransition()).Returns(true);
            mockGame.Setup(g => g.MarkStageTransition()).Callback(() => marks++);
            var stageManager = new Mock<IStageManager>();
            var stage = new SongTransitionStage(mockGame.Object);
            stage.StageManager = stageManager.Object;

            inputManager.QueueCommand(InputCommandType.Activate);
            inputManager.QueueCommand(InputCommandType.Back);

            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
            stageManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
                Times.Never);
            stageManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);
            Assert.Equal(1, marks);
        }


        [Fact]
        public void HandleInput_WhenStageManagerRefusesTransition_ShouldContinueQueuedBatch()
        {
            var inputManager = new DTXMania.Test.Helpers.FakeInputManager();
            var mockGame = new Mock<IStageGame>();
            mockGame.Setup(g => g.InputManager).Returns(inputManager);
            mockGame.Setup(g => g.CanPerformStageTransition()).Returns(true);
            var stageManager = new Mock<IStageManager>();
            var stage = new SongTransitionStage(mockGame.Object);
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            inputManager.QueueCommand(InputCommandType.Activate);
            inputManager.QueueCommand(InputCommandType.Back);

            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(StageType.Performance, It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Once);
            stageManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Once);
        }

        [Fact]
        public void Deactivate_ShouldSuppressHeldRepeatsWithoutClearingSharedQueue()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard, out var midiDevice);
            var stage = CreateStage(game);
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            // Stale transition input: enqueued before the stage's final drain, so
            // HandleInput owns and drops it — it must not leak to the destination.
            InjectKeyPresses(inputManager, Microsoft.Xna.Framework.Input.Keys.Up);
            InvokePrivateMethod(stage, "HandleInput");

            // A command enqueued after that final drain remains queued here;
            // StageManager applies the departure boundary outside Deactivate.
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Escape));
            inputManager.Update(0.05);

            stage.Deactivate();

            Assert.Equal(0, midiDevice.DisposeCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<InputManager>(stage, "_inputManager"));

            // Deactivate itself does not own the queue boundary; StageManager does.
            var command = Assert.Single(inputManager.GetInputCommands());
            Assert.Equal(InputCommandType.Back, command.Type);

            for (int i = 0; i < 3; i++)
                inputManager.Update(0.1);
            Assert.Empty(inputManager.GetInputCommands());
        }

        [Fact]
        public void BackCancellation_ShouldSuppressHeldInputAcrossDepartureAndReentry()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard, out var midiDevice);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            // Non-zero elapsed proves the timing reset only runs after a
            // successful activation — headless Activate fails at graphics init
            // (the uninitialized game's GraphicsDevice getter throws) after the
            // input boundary already ran, so the stale value must be retained.
            ReflectionHelpers.SetPrivateField(stage, "_elapsedTime", 7.0);
            var activateFailure = Record.Exception(() => stage.Activate());
            Assert.IsType<NullReferenceException>(activateFailure);
            Assert.Equal(7.0, ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime"));
            Assert.Equal(StagePhase.FadeIn, stage.CurrentPhase);

            // Back is queued first, then a physical Activate press. Back cancels
            // the transition and the rest of that drained batch is discarded.
            Assert.True(inputManager.InjectButton("Key.Escape", isPressed: true));
            inputManager.Update(0.016);
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            inputManager.Update(0.05);
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.IsAny<IStageTransition>(),
                    It.Is<StageTransitionPayload>(payload => payload is SongSelectInputHandoff)),
                Times.Once);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);

            // Departure suppresses the still-held physical Activate key. The
            // shared manager is not disposed and no repeat leaks afterward.
            stage.Deactivate();
            for (int i = 0; i < 3; i++)
                inputManager.Update(0.1);
            Assert.Equal(0, midiDevice.DisposeCount);
            Assert.Empty(inputManager.GetInputCommands());
            Assert.Equal(StagePhase.Inactive, stage.CurrentPhase);

            // Re-entry (StageManager caches stage instances): release/repress
            // creates fresh input, the StageManager boundary drains it, and
            // activation suppresses repeats again.
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState());
            inputManager.Update(0.05);
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            inputManager.Update(0.05);
            inputManager.ClearPendingCommands(); // StageManager ingress boundary in production
            var reentryFailure = Record.Exception(() => stage.Activate());
            Assert.IsType<NullReferenceException>(reentryFailure);
            Assert.Empty(inputManager.GetInputCommands());
            Assert.Equal(7.0, ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime"));
            Assert.Equal(StagePhase.FadeIn, stage.CurrentPhase);
        }

        [Fact]
        public void HandleInput_WithFreshInjectedActivate_ShouldTransitionToPerformance()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            // MCP/GameApi path: an injected key press becomes a queued command.
            inputManager.InjectButton("Key.Enter", isPressed: true);
            inputManager.Update(0.016);
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
        }

        [Fact]
        public void HandleInput_WithCymbalPadActivate_ShouldTransitionToPerformance()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            // Production resolver: on SongTransition the cymbal/ride lanes map to
            // Activate (DrumPadSystemKeys), not a forced per-lane stub.
            inputManager.PadCommandResolver = lane => DrumPadSystemKeys.GetCommand(StageType.SongTransition, lane);
            InvokeLaneHit(inputManager, 8, "MIDI.49"); // CY lane

            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
        }

        [Fact]
        public void HandleInput_WithLeftCymbalPadBack_ShouldTransitionToSongSelect()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            // Production resolver: the left-cymbal lane maps to Back everywhere
            // except Title.
            inputManager.PadCommandResolver = lane => DrumPadSystemKeys.GetCommand(StageType.SongTransition, lane);
            InvokeLaneHit(inputManager, 0, "MIDI.48"); // LC lane

            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.IsAny<IStageTransition>(),
                    It.Is<StageTransitionPayload>(payload => payload is SongSelectInputHandoff)),
                Times.Once);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void HandleInput_WithFreshMappedBackKeyPress_ShouldTransitionToSongSelect()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            // Escape is the default Back binding; a fresh physical press queues Back.
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Escape));
            inputManager.Update(0.016);
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.IsAny<IStageTransition>(),
                    It.Is<StageTransitionPayload>(payload => payload is SongSelectInputHandoff)),
                Times.Once);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void HeldBackKey_AfterActivation_ShouldNotCancelUntilReleasedAndPressed()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Escape));
            inputManager.Update(0.05);
            inputManager.ClearPendingCommands(); // StageManager ingress boundary in production
            Record.Exception(() => stage.Activate());

            // Held through activation: suppression means no Back command, no cancel.
            for (int i = 0; i < 3; i++)
                inputManager.Update(0.1);
            Assert.Empty(inputManager.GetInputCommands());
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);

            // Release clears suppression; a fresh press queues a new Back command.
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState());
            inputManager.Update(0.05);
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Escape));
            inputManager.Update(0.05);

            Assert.True(inputManager.IsCommandPressed(InputCommandType.Back));
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.IsAny<IStageTransition>(),
                    It.Is<StageTransitionPayload>(payload => payload is SongSelectInputHandoff)),
                Times.Once);
        }

        [Fact]
        public void HandleInputWithInjectedBack_ShouldRejectDuringDebounceThenAcceptAfterDebounce()
        {
            // Last stage transition was only 0.4s ago — inside the 0.5s debounce.
            var game = ReflectionHelpers.CreateGame(totalGameTime: 0.4, lastStageTransitionTime: 0.0);
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            // Injected Escape becomes a queued Back during the manager tick; the
            // debounce rejects it — the command is consumed without transitioning.
            inputManager.InjectButton("Key.Escape", isPressed: true);
            inputManager.Update(0.016);
            InvokePrivateMethod(stage, "HandleInput");
            Assert.Empty(stageManager.Invocations);

            // After the debounce window a fresh injected Back is accepted.
            ReflectionHelpers.SetPrivateField(game, "_totalGameTime", 1.0);
            inputManager.InjectButton("Key.Escape", isPressed: true);
            inputManager.Update(0.016);
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongSelect,
                    It.IsAny<IStageTransition>(),
                    It.Is<StageTransitionPayload>(payload => payload is SongSelectInputHandoff)),
                Times.Once);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void HandleInput_WithRemappedActivateKeyPress_ShouldTransitionToPerformance()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var keyboard = new ScriptedKeyboardStateProvider();
            var inputManager = CreateSharedInputManager(game, keyboard);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            inputManager.AddKeyMapping(Microsoft.Xna.Framework.Input.Keys.Q, InputCommandType.Activate);
            keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Q));
            inputManager.Update(0.016);
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
        }

        #endregion

        private static SongTransitionStage CreateStage(BaseGame? game = null)
        {
            game ??= ReflectionHelpers.CreateGame();
            return new SongTransitionStage(game);
        }

        private static InputManager CreateSharedInputManager(BaseGame game)
        {
            return CreateSharedInputManager(game, new ScriptedKeyboardStateProvider(), out _);
        }

        private static InputManager CreateSharedInputManager(BaseGame game, out TestMidiInputDevice midiDevice)
        {
            return CreateSharedInputManager(game, new ScriptedKeyboardStateProvider(), out midiDevice);
        }

        private static InputManager CreateSharedInputManager(BaseGame game, ScriptedKeyboardStateProvider keyboard)
        {
            return CreateSharedInputManager(game, keyboard, out _);
        }

        private static InputManager CreateSharedInputManager(
            BaseGame game,
            ScriptedKeyboardStateProvider keyboard,
            out TestMidiInputDevice midiDevice)
        {
            midiDevice = new TestMidiInputDevice("transition-test", "Transition Test MIDI");
            var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _,
                new TestMidiDeviceBackend(midiDevice),
                keyboard.GetState);
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
            return inputManager;
        }

        private static void InjectKeyPresses(InputManager manager, params Microsoft.Xna.Framework.Input.Keys[] keys)
        {
            foreach (var key in keys)
                Assert.True(manager.InjectButton($"Key.{key}", isPressed: true));
            manager.Update(0.016);
        }

        private static void InvokeLaneHit(InputManager manager, int lane, string buttonId)
        {
            manager.KeyBindings.BindButton(buttonId, lane);
            Assert.True(manager.InjectButton(buttonId, isPressed: true));
            manager.Update(0.016);
        }

        private static SongListNode CreateSongNode(SongChart chart)
        {
            var song = new SongEntity
            {
                Title = "Test Song",
                Artist = "Test Artist",
                Charts = new List<SongChart> { chart },
            };
            chart.Song = song;
            return new SongListNode
            {
                DatabaseSong = song,
                DatabaseChart = chart,
                Title = song.Title,
            };
        }

        private static object? InvokePrivateMethod(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            return method!.Invoke(target, args);
        }

        private static T? InvokePrivateMethod<T>(object target, string methodName, params object[] args)
        {
            var result = InvokePrivateMethod(target, methodName, args);
            if (result is null)
            {
                return default;
            }

            return (T)result;
        }

        private sealed class StubGraphicsDeviceService : IGraphicsDeviceService
        {
            public GraphicsDevice GraphicsDevice { get; } = ReflectionHelpers.CreateUninitialized<GraphicsDevice>();

            public event EventHandler<EventArgs>? DeviceCreated;
            public event EventHandler<EventArgs>? DeviceDisposing;
            public event EventHandler<EventArgs>? DeviceReset;
            public event EventHandler<EventArgs>? DeviceResetting;
        }

        #region PopulateTelemetry Tests

        [Fact]
        public void PopulateTelemetry_WhenSongSelected_ShouldExposeSongTitleAndDifficulty()
        {
            var game = ReflectionHelpers.CreateGame();
            var configManager = new ConfigManager();
            configManager.Config.PlaySpeedPercent = 125;
            configManager.Config.PitchSemitones = -4;
            ReflectionHelpers.SetProperty(game, "ConfigManager", configManager);
            var stage = CreateStage(game);
            var chart = new SongChart { DrumLevel = 50, HasDrumChart = true };
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(chart));
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 2);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Equal("Test Song", telemetry.SelectedSongTitle);
            Assert.Equal(2, telemetry.SelectedDifficulty);
            Assert.Equal(125, telemetry.PlaySpeedPercent);
            Assert.Equal(-4, telemetry.PitchSemitones);
            Assert.False(telemetry.PlaybackProfileFrozen);
        }

        [Fact]
        public void PopulateTelemetry_WhenSongHasChart_ShouldSetChartLoadedTrue()
        {
            var stage = CreateStage();
            var chart = new SongChart { DrumLevel = 50, HasDrumChart = true };
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", CreateSongNode(chart));
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 0);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.True(telemetry.ChartLoaded);
        }

        [Fact]
        public void PopulateTelemetry_WhenNoSongSelected_ShouldSetChartLoadedFalse()
        {
            var stage = CreateStage();
            // _selectedSong is left null (uninitialized)

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Null(telemetry.SelectedSongTitle);
            Assert.False(telemetry.ChartLoaded);
        }

        [Fact]
        public void PopulateTelemetry_WhenSongHasNoMatchingChart_ShouldSetChartLoadedFalse()
        {
            var stage = CreateStage();
            var chart = new SongChart { DrumLevel = 0, HasDrumChart = false };
            var node = CreateSongNode(chart);
            // Remove all chart references so GetCurrentDifficultyChart returns null
            node.DatabaseSong.Charts = new List<SongChart>();
            node.DatabaseChart = null;
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", node);
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 5);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.False(telemetry.ChartLoaded);
        }

        #endregion
    }
}
