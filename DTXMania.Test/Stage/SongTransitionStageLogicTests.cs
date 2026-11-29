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
                    It.Is<IStageTransition>(transition => transition is InstantTransition)),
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
        public void Deactivate_ShouldReleaseResourcesAndClearSharedInputBoundary()
        {
            var stage = CreateStage();
            var uiManager = new Mock<DTXMania.Game.Lib.UI.UIManager>();
            var backgroundTexture = new Mock<ITexture>();
            var previewTexture = new Mock<ITexture>();
            var titleFont = new Mock<IFont>();
            var artistFont = new Mock<IFont>();
            var nowLoadingSound = new Mock<ISound>();
            var inputManager = new ProbeInputManager();

            inputManager.QueueCommand(new InputCommand(InputCommandType.Activate, 0.0));
            inputManager.SeedKeyRepeatState(
                Microsoft.Xna.Framework.Input.Keys.Enter,
                new KeyRepeatState
                {
                    IsPressed = true,
                    InitialPressTime = 0.0,
                    LastRepeatTime = 0.0,
                    CurrentRepeatInterval = 0.2,
                });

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
            // The shared game manager is borrowed, never disposed; departure only
            // suppresses held-key repeats. The queued command was enqueued after
            // the stage's final drain, so it is destination-frame input and must
            // survive — departure must not erase the shared queue wholesale.
            Assert.False(inputManager.WasDisposed);
            Assert.Equal(InputCommandType.Activate, inputManager.GetNextCommand()?.Type);
            Assert.True(inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Enter)!.Suppressed);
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
                .Setup(x => x.LoadFont("NotoSerifJP", SongTransitionUILayout.SongTitle.FontSize))
                .Throws(new InvalidOperationException("missing title font"));
            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", SongTransitionUILayout.Artist.FontSize))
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

            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", SongTransitionUILayout.SongTitle.FontSize))
                .Returns(newTitleFont.Object);
            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", SongTransitionUILayout.Artist.FontSize))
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
            var selectedSong = CreateSongNode(new SongChart { DrumLevel = 62, HasDrumChart = true });

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_selectedSong", selectedSong);
            ReflectionHelpers.SetPrivateField(stage, "_selectedDifficulty", 2);
            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", SongTransitionUILayout.SongTitle.FontSize))
                .Returns(titleFont.Object);
            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", SongTransitionUILayout.Artist.FontSize))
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
            Assert.Equal("Extreme", ReflectionHelpers.GetPrivateField<string>(stage, "_difficultyName"));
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
                resourceManager
                    .Setup(x => x.LoadTexture(Path.GetFullPath(previewPath)))
                    .Returns(previewTexture.Object);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                resourceManager.Verify(x => x.LoadTexture(Path.GetFullPath(previewPath)), Times.Once);
                Assert.Same(previewTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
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
        public void GetDifficultyName_WhenDifficultyOutsideKnownRange_ShouldReturnUnknown()
        {
            var stage = CreateStage();

            var result = InvokePrivateMethod<string>(stage, "GetDifficultyName", 9);

            Assert.Equal("Unknown", result);
        }

        [Theory]
        [InlineData(0, "Basic")]
        [InlineData(1, "Advanced")]
        [InlineData(2, "Extreme")]
        [InlineData(3, "Master")]
        [InlineData(4, "Ultimate")]
        public void GetDifficultyName_WhenDifficultyInKnownRange_ShouldReturnExpectedLabel(int difficulty, string expected)
        {
            var stage = CreateStage();

            var result = InvokePrivateMethod<string>(stage, "GetDifficultyName", difficulty);

            Assert.Equal(expected, result);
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

                resourceManager
                    .Setup(x => x.LoadTexture(fallbackPreviewPath))
                    .Returns(fallbackTexture.Object);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                existingPreview.Verify(x => x.RemoveReference(), Times.Once);
                resourceManager.Verify(x => x.LoadTexture(fallbackPreviewPath), Times.Once);
                Assert.Same(fallbackTexture.Object, ReflectionHelpers.GetPrivateField<ITexture>(stage, "_previewTexture"));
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
                    .Setup(x => x.LoadTexture(Path.GetFullPath(primaryPreviewPath)))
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

                resourceManager
                    .Setup(x => x.LoadTexture(fallbackPreviewPath))
                    .Returns(fallbackTexture.Object);

                InvokePrivateMethod(stage, "LoadPreviewImage");

                resourceManager.Verify(x => x.LoadTexture(fallbackPreviewPath), Times.Once);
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
            var inputManager = new ProbeInputManager();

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

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawText"));

            Assert.Null(exception);
        }

        [Theory]
        [InlineData(75, 3, "PLAY 0.75x · PITCH +3 st")]
        [InlineData(100, 0, "PLAY 1.00x · PITCH 0 st")]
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

            InvokePrivateMethod(stage, "DrawText");

            artistFont.Verify(x => x.DrawStringWithShadow(
                It.IsAny<SpriteBatch>(),
                "PLAY 0.75x · PITCH +3 st",
                SongTransitionUILayout.PlaybackProfile.Position,
                SongTransitionUILayout.PlaybackProfile.TextColor,
                Color.Black * 0.8f,
                new Vector2(1, 1)),
                Times.Once);
        }

        [Fact]
        public void DrawDifficultyBackground_WhenWhitePixelMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_whitePixel", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawDifficultyBackground"));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawDifficultySprite_WhenDifficultySpriteMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_difficultySprite", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawDifficultySprite"));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawDifficultyLevelNumber_WhenLevelNumberFontMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_levelNumberFont", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawDifficultyLevelNumber"));

            Assert.Null(exception);
        }

        [Fact]
        public void DrawPreviewImage_WhenPreviewTextureMissing_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            ReflectionHelpers.SetPrivateField(stage, "_previewTexture", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DrawPreviewImage"));

            Assert.Null(exception);
        }

        #region Shared InputManager Boundary Tests (HPA-804)

        [Fact]
        public void Activate_ShouldClearStaleCommandsAndSuppressHeldKeyRepeats()
        {
            var game = ReflectionHelpers.CreateGame();
            var inputManager = CreateSharedInputManager(game);
            var stage = CreateStage(game);

            // Commands queued by the previous stage and Activate/Back keys held
            // across the transition must not reach the loading-delay logic.
            inputManager.QueueCommand(InputCommandType.Activate);
            inputManager.QueueCommand(InputCommandType.Back);
            SeedHeldKeys(inputManager, Microsoft.Xna.Framework.Input.Keys.Enter, Microsoft.Xna.Framework.Input.Keys.Escape);

            // Headless Activate stops at SpriteBatch creation; the input boundary runs first.
            Record.Exception(() => stage.Activate());

            Assert.Empty(inputManager.GetInputCommands());
            Assert.True(inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Enter)!.Suppressed);
            Assert.True(inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Escape)!.Suppressed);
        }

        [Fact]
        public void HeldActivateKey_AfterActivation_ShouldNotSkipLoading_UntilReleasedAndPressed()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            SeedHeldKeys(inputManager, Microsoft.Xna.Framework.Input.Keys.Enter);
            ReflectionHelpers.SetPrivateField(inputManager, "_currentTime", 5.0);
            Record.Exception(() => stage.Activate());

            // Still held past the repeat delay: suppression means no command is queued.
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");
            Assert.Empty(inputManager.GetInputCommands());
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);

            // Release clears suppression; a fresh press queues a new Activate command.
            SetKeyboardStates(
                inputManager,
                new Microsoft.Xna.Framework.Input.KeyboardState(),
                new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");
            SetKeyboardStates(
                inputManager,
                new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter),
                new Microsoft.Xna.Framework.Input.KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");

            var queued = ReflectionHelpers.GetPrivateField<Queue<InputCommand>>(inputManager, "_inputCommandQueue")!;
            var command = Assert.Single(queued);
            Assert.Equal(InputCommandType.Activate, command.Type);
            Assert.False(command.IsRepeat);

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
            var inputManager = new QueueableInputManagerCompat();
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
            Assert.Equal(1, marks);
        }

        [Fact]
        public void Deactivate_ShouldPreservePostDrainCommands_AndSuppressHeldRepeats()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var inputManager = CreateSharedInputManager(game);
            var stage = CreateStage(game);
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            // Stale transition input: enqueued before the stage's final drain, so
            // HandleInput owns and drops it — it must not leak to the destination.
            inputManager.QueueCommand(InputCommandType.MoveUp);
            InvokePrivateMethod(stage, "HandleInput");

            // A command enqueued after that final drain is destination-frame input.
            inputManager.QueueCommand(InputCommandType.Back);
            SeedHeldKeys(inputManager, Microsoft.Xna.Framework.Input.Keys.Escape);

            stage.Deactivate();

            Assert.False(inputManager.WasDisposed);
            Assert.True(inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Escape)!.Suppressed);
            Assert.Null(ReflectionHelpers.GetPrivateField<InputManager>(stage, "_inputManager"));

            // Exactly the post-drain command survives; the drained MoveUp is gone.
            // Inspect the queue without consuming it — the destination drains it next.
            var queued = ReflectionHelpers.GetPrivateField<Queue<InputCommand>>(inputManager, "_inputCommandQueue")!;
            var command = Assert.Single(queued);
            Assert.Equal(InputCommandType.Back, command.Type);

            // The destination stage consumes the surviving command on its first
            // update — the shared queue was not erased at departure.
            ReflectionHelpers.SetPrivateField(game, "_totalGameTime", 3.0);
            var destinationManager = new Mock<IStageManager>();
            var destination = CreateStage(game);
            destination.StageManager = destinationManager.Object;

            InvokePrivateMethod(destination, "HandleInput");

            destinationManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
                Times.Once);
            destinationManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
            Assert.Empty(inputManager.GetInputCommands());
        }

        [Fact]
        public void BackCancellation_FullLifecycle_RejectsStaleInput_AndRestartsAutoDelayOnReentry()
        {
            var game = ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            // Activation applies the input boundary, then fails at headless
            // graphics init (the uninitialized game's GraphicsDevice getter
            // throws) — pin the failure point instead of swallowing it.
            var activateFailure = Record.Exception(() => stage.Activate());
            Assert.IsType<NullReferenceException>(activateFailure);
            Assert.Equal(0.0, ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime"));
            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);

            // Back cancels the transition; the Activate queued in the same batch
            // is deliberately discarded and must not reach the destination.
            SeedHeldKeys(inputManager, Microsoft.Xna.Framework.Input.Keys.Enter);
            inputManager.QueueCommand(InputCommandType.Back);
            inputManager.QueueCommand(InputCommandType.Activate);
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
                Times.Once);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);

            // Departure suppresses the held Activate key's repeats but leaves the
            // shared queue alone — it is already empty because HandleInput drained it.
            stage.Deactivate();
            Assert.True(inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Enter)!.Suppressed);
            Assert.False(inputManager.WasDisposed);
            Assert.Empty(inputManager.GetInputCommands());

            // Next frame the shared manager produces a fresh Back for the
            // destination; the destination consumes it (debounce allows after the
            // marked transition plus elapsed game time).
            ReflectionHelpers.SetPrivateField(game, "_totalGameTime", 3.0);
            inputManager.QueueCommand(InputCommandType.Back);
            var destinationManager = new Mock<IStageManager>();
            var destination = CreateStage(game);
            destination.StageManager = destinationManager.Object;
            InvokePrivateMethod(destination, "HandleInput");

            destinationManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
                Times.Once);
            destinationManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
            Assert.Empty(inputManager.GetInputCommands());

            // Re-entry (StageManager caches stage instances): the same stage
            // activates again and the automatic delay restarts from zero.
            var reentryFailure = Record.Exception(() => stage.Activate());
            Assert.IsType<NullReferenceException>(reentryFailure);
            Assert.Equal(0.0, ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime"));
            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);

            // Before AutoTransitionDelay elapses from this activation, the stage
            // must not auto-transition even though the debounce window has passed.
            ReflectionHelpers.SetPrivateField(game, "_totalGameTime", 4.0);
            InvokePrivateMethod(stage, "OnUpdate", SongTransitionUILayout.Timing.AutoTransitionDelay - 0.5);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);

            // Once the restarted delay elapses, auto-transition fires once.
            InvokePrivateMethod(stage, "OnUpdate", 0.6);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Performance,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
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
            inputManager.ModularInputManager.InjectButton("Key.Enter", isPressed: true);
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
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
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
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            // Escape is the default Back binding; a fresh physical press queues Back.
            SetKeyboardStates(
                inputManager,
                new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Escape),
                new Microsoft.Xna.Framework.Input.KeyboardState());
            ReflectionHelpers.SetPrivateField(inputManager, "_currentTime", 3.0);
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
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
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;

            SeedHeldKeys(inputManager, Microsoft.Xna.Framework.Input.Keys.Escape);
            ReflectionHelpers.SetPrivateField(inputManager, "_currentTime", 5.0);
            Record.Exception(() => stage.Activate());

            // Held through activation: suppression means no Back command, no cancel.
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");
            Assert.Empty(inputManager.GetInputCommands());
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);
            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);

            // Release clears suppression; a fresh press queues a new Back command.
            SetKeyboardStates(
                inputManager,
                new Microsoft.Xna.Framework.Input.KeyboardState(),
                new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Escape));
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");
            SetKeyboardStates(
                inputManager,
                new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Escape),
                new Microsoft.Xna.Framework.Input.KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");

            var queued = ReflectionHelpers.GetPrivateField<Queue<InputCommand>>(inputManager, "_inputCommandQueue")!;
            var command = Assert.Single(queued);
            Assert.Equal(InputCommandType.Back, command.Type);
            Assert.False(command.IsRepeat);

            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
                Times.Once);
        }

        [Fact]
        public void HandleInput_WithInjectedBack_RejectedDuringDebounce_ThenAcceptedAfterDebounce()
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
            inputManager.ModularInputManager.InjectButton("Key.Escape", isPressed: true);
            inputManager.Update(0.016);
            InvokePrivateMethod(stage, "HandleInput");
            Assert.Empty(stageManager.Invocations);

            // After the debounce window a fresh injected Back is accepted.
            ReflectionHelpers.SetPrivateField(game, "_totalGameTime", 1.0);
            inputManager.ModularInputManager.InjectButton("Key.Escape", isPressed: true);
            inputManager.Update(0.016);
            InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                x => x.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()),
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
            var inputManager = CreateSharedInputManager(game);
            var stageManager = new Mock<IStageManager>();
            var stage = CreateStage(game);
            stage.StageManager = stageManager.Object;
            Record.Exception(() => stage.Activate());

            inputManager.SetKeyMapping(Microsoft.Xna.Framework.Input.Keys.Q, InputCommandType.Activate);
            SetKeyboardStates(
                inputManager,
                new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Q),
                new Microsoft.Xna.Framework.Input.KeyboardState());
            ReflectionHelpers.SetPrivateField(inputManager, "_currentTime", 3.0);
            ReflectionHelpers.InvokePrivateMethod(inputManager, "UpdateKeyRepeatStates");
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

        private static QueueableInputManagerCompat CreateSharedInputManager(BaseGame game)
        {
            var inputManager = new QueueableInputManagerCompat();
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
            return inputManager;
        }

        private static void SeedHeldKeys(InputManager manager, params Microsoft.Xna.Framework.Input.Keys[] keys)
        {
            var held = new Microsoft.Xna.Framework.Input.KeyboardState(keys);
            ReflectionHelpers.SetPrivateField(manager, "_currentKeyboardState", held);
            ReflectionHelpers.SetPrivateField(manager, "_previousKeyboardState", held);
            foreach (var key in keys)
            {
                manager.SeedKeyRepeatState(key, new KeyRepeatState
                {
                    IsPressed = true,
                    InitialPressTime = 0.0,
                    LastRepeatTime = 0.0,
                    CurrentRepeatInterval = 0.2,
                });
            }
        }

        private static void SetKeyboardStates(InputManager manager, Microsoft.Xna.Framework.Input.KeyboardState current, Microsoft.Xna.Framework.Input.KeyboardState previous)
        {
            ReflectionHelpers.SetPrivateField(manager, "_currentKeyboardState", current);
            ReflectionHelpers.SetPrivateField(manager, "_previousKeyboardState", previous);
        }

        private static void InvokeLaneHit(InputManagerCompat manager, int lane, string buttonId)
        {
            typeof(InputManagerCompat)
                .GetMethod("OnModularLaneHit", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(manager, new object?[] { null, new LaneHitEventArgs(lane, new ButtonState(buttonId, true)) });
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

        private sealed class ProbeInputManager : DTXMania.Game.Lib.Input.InputManager
        {
            public bool WasDisposed { get; private set; }

            public void QueueCommand(InputCommand command)
            {
                EnqueueCommand(command);
            }

            protected override void Dispose(bool disposing)
            {
                WasDisposed = true;
                base.Dispose(disposing);
            }
        }

        // A real shared-manager stand-in: exercises the Compat queue, pad resolver,
        // injected-command and repeat-suppression paths while allowing tests to
        // enqueue commands directly.
        private sealed class QueueableInputManagerCompat : InputManagerCompat
        {
            public bool WasDisposed { get; private set; }

            public QueueableInputManagerCompat()
                : base(new ConfigManager(), new TestMidiDeviceBackend())
            {
            }

            public void QueueCommand(InputCommandType type)
            {
                EnqueueCommand(new InputCommand(type, 0.0));
            }

            protected override void Dispose(bool disposing)
            {
                WasDisposed = true;
                base.Dispose(disposing);
            }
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
