using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.Stage.KeyAssign;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using static DTXMania.Test.Stage.ConfigStageTestFactory;
using static DTXMania.Test.TestData.ReflectionHelpers;
namespace DTXMania.Test.Config;

[Trait("Category", "Unit")]
[Collection("AppPaths")]
public class ConfigStageLogicTests
{
    [Fact]
    public void Constructor_WithoutConfigManager_ShouldThrowInvalidOperationException()
    {
        var game = ReflectionHelpers.CreateGame();

        var exception = Assert.Throws<InvalidOperationException>(() => new ConfigStage(game));

        Assert.Equal("ConfigManager not found", exception.Message);
    }

    [Fact]
    public void SetupConfigItems_ShouldShowConfiguredSongFolderCount()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.SongRoots.Clear();
            configManager.Config.SongRoots.Add("/tmp/custom dtx");
            configManager.Config.SongRoots.Add("/tmp/community charts");
            InitializeStageMenu(stage, includePanels: false);

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var item = categories!.SelectMany(c => c.Items).Single(i => i.Name == "Song Folders");

            Assert.Equal("Song Folders: 2 folders", item.GetDisplayText());
            configManager.Config.SongRoots.RemoveAt(1);
            Assert.Equal("Song Folders: 1 folder", item.GetDisplayText());
        }
    }

    [Fact]
    public void SetupConfigItems_SongFoldersDescription_ShouldExplainApplyTriggersOneLiveReload()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var item = categories!.SelectMany(category => category.Items)
                .Single(item => item.Name == "Song Folders");

            Assert.Equal(
                "Edit the ordered song folders. Apply saves the list and triggers one live reload.",
                item.Description);
        }
    }

    [Fact]
    public void SetupConfigItems_RandomSelectFromSubBox_ShouldDescribeAndDisplayToggleState()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var item = categories!.Single(category => category.Name == "System")
                .Items.Single(item => item.Name == "Random Select Sub-BOXes");

            Assert.Equal(
                "Include songs inside descendant BOXes when using RANDOM SELECT.",
                item.Description);
            Assert.Equal("Random Select Sub-BOXes: OFF", item.GetDisplayText());

            configManager.Config.RandomSelectFromSubBox = true;

            Assert.Equal("Random Select Sub-BOXes: ON", item.GetDisplayText());
        }
    }

    [Fact]
    public void ActivatePressedOnRandomSelectFromSubBox_ShouldUseManagerSetterAndChangeOnlyThisValue()
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        var config = mockConfig.Object.Config;
        config.FullScreen = false;
        config.Metronome = false;
        mockConfig
            .Setup(manager => manager.Set(ConfigSettings.RandomSelectFromSubBox, It.IsAny<bool>()))
            .Callback<ConfigSetting<bool>, bool>((_, value) => config.RandomSelectFromSubBox = value);

        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Random Select Sub-BOXes");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        Assert.True(config.RandomSelectFromSubBox);
        Assert.False(config.FullScreen);
        Assert.False(config.Metronome);
        mockConfig.Verify(
            manager => manager.Set(ConfigSettings.RandomSelectFromSubBox, true),
            Moq.Times.Once);
    }

    [Fact]
    public void DrawItemList_WhenSongFoldersHasMultipleRoots_ShouldRenderCountInValueColumn()
    {
        var configManager = new ConfigManager();
        configManager.Config.SongRoots.Clear();
        configManager.Config.SongRoots.Add("/tmp/first");
        configManager.Config.SongRoots.Add("/tmp/second");
        configManager.Config.SongRoots.Add("/tmp/third");
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice(configManager);
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var font = new Mock<IFont>();
            font.Setup(itemFont => itemFont.MeasureString(It.IsAny<string>()))
                .Returns(new Vector2(40f, 14f));
            var draws = new List<(string Text, Vector2 Position)>();
            font.Setup(itemFont => itemFont.DrawString(
                    It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>((_, text, position, _) =>
                    draws.Add((text, position)));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            var expectedValueX = ConfigUILayout.ItemListX + ConfigUILayout.ItemValueOffsetX;
            Assert.Contains(draws, draw =>
                draw.Text == "3 folders" && Math.Abs(draw.Position.X - expectedValueX) < 0.01f);
        }
    }

    [Fact]
    public void SongFoldersItem_WhenActivated_ShouldOpenOverlayWithoutMutatingConfig()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.SongRoots.Clear();
            configManager.Config.SongRoots.Add("/tmp/custom dtx");
            InitializeStageMenu(stage, includePanels: true);
            SelectItemForEditing(stage, "Song Folders");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.IsType<SongFolderPanel>(
                ReflectionHelpers.GetPrivateField<IConfigOverlayPanel>(stage, "_activePanel"));
            Assert.Equal(["/tmp/custom dtx"], configManager.Config.SongRoots);
        }
    }

    [Fact]
    public void SongFoldersPanel_WhenApplyIsUnchanged_ShouldCloseWithoutStartingReload()
    {
        var configuredRoot = Path.GetTempPath();
        var configData = new ConfigData();
        configData.SongRoots.Clear();
        configData.SongRoots.Add(configuredRoot);
        var configManager = new Mock<IConfigManager>();
        configManager.SetupGet(manager => manager.Config).Returns(configData);

        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager.Object);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var availability = new FfmpegRuntimeAvailability(true, null, BinaryFolder: null);
        var picker = new Mock<IFolderPickerService>();
        var stage = new ConfigStage(game, () => availability, () => picker.Object);

        InitializeStageMenu(stage, includePanels: true);
        SelectItemForEditing(stage, "Song Folders");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        var panel = ReflectionHelpers.GetPrivateField<SongFolderPanel>(stage, "_songFolderPanel");
        Assert.NotNull(panel);
        for (var index = 0; index < 5; index++)
            panel!.Update(0, new KeyboardState(Keys.Down), new KeyboardState());
        panel!.Update(0, new KeyboardState(Keys.Enter), new KeyboardState());

        configManager.Verify(manager => manager.SetSongRoots(
            It.IsAny<IReadOnlyList<string>>()), Times.Never);
        Assert.Null(ReflectionHelpers.GetPrivateField<IConfigOverlayPanel>(stage, "_activePanel"));
        Assert.True(string.IsNullOrEmpty(
            ReflectionHelpers.GetPrivateField<string>(stage, "_songFolderStatus")));
    }

    [Fact]
    public void SongFoldersPanel_InjectedSubFrameTaps_ShouldMoveCursorThroughStageUpdate()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var panel = OpenSongFoldersPanel(stage, configManager);

            // Each tap's press and release drain in one input update, as on a slow frame.
            TapInjectedKey(stage, inputManager, Keys.Down);
            Assert.Equal(1, panel.SelectedRowIndex);

            // Down was already in the last frame's merged state; the new tap must still edge.
            TapInjectedKey(stage, inputManager, Keys.Down);
            Assert.Equal(2, panel.SelectedRowIndex);

            TapInjectedKey(stage, inputManager, Keys.Up);
            Assert.Equal(1, panel.SelectedRowIndex);
        }
    }

    [Fact]
    public void SongFoldersPanel_InjectedKeyHeldAcrossFrames_ShouldMoveCursorOnce()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var panel = OpenSongFoldersPanel(stage, configManager);

            Assert.True(inputManager.InjectButton("Key.Down", isPressed: true));
            for (var frame = 0; frame < 3; frame++)
                RunInputAndStageFrame(stage, inputManager);
            Assert.True(inputManager.InjectButton("Key.Down", isPressed: false));
            RunInputAndStageFrame(stage, inputManager);

            Assert.Equal(1, panel.SelectedRowIndex);
        }
    }

    [Fact]
    public void SongFoldersPanel_InjectedEnterOnCancelRow_ShouldCloseOverlay()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var panel = OpenSongFoldersPanel(stage, configManager);

            TapInjectedKey(stage, inputManager, Keys.Up);
            Assert.Equal(panel.TotalRowCount - 1, panel.SelectedRowIndex);

            TapInjectedKey(stage, inputManager, Keys.Enter);

            Assert.False(panel.IsActive);
            Assert.Null(ReflectionHelpers.GetPrivateField<IConfigOverlayPanel>(stage, "_activePanel"));
            Assert.Equal(["/tmp/custom dtx", "/tmp/community charts"], configManager.Config.SongRoots);
        }
    }

    [Fact]
    public void SongFoldersPanel_InjectedEscape_ShouldCloseOverlayWithoutLeavingConfig()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var panel = OpenSongFoldersPanel(stage, configManager);

            Assert.True(inputManager.InjectButton("Key.Escape", isPressed: true));
            RunInputAndStageFrame(stage, inputManager);

            Assert.False(panel.IsActive);
            Assert.Null(ReflectionHelpers.GetPrivateField<IConfigOverlayPanel>(stage, "_activePanel"));

            // Later frames run stage input again; the still-held Escape the panel consumed must not
            // also back the stage out of the item list.
            RunInputAndStageFrame(stage, inputManager);
            Assert.True(inputManager.InjectButton("Key.Escape", isPressed: false));
            RunInputAndStageFrame(stage, inputManager);
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
        }
    }

    [Fact]
    public void SystemKeyAssignPanel_InjectedSubFrameTaps_ShouldNavigateThroughStageUpdate()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var panel = OpenSystemKeyAssignPanel(stage);

            TapInjectedKey(stage, inputManager, Keys.Down);
            TapInjectedKey(stage, inputManager, Keys.Down);

            Assert.Equal(2, ReflectionHelpers.GetPrivateField<int>(panel, "_selectedIndex"));
        }
    }

    [Fact]
    public void SystemKeyAssignPanel_InjectedKeyWhileAwaitingCapture_ShouldBindIt()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var panel = OpenSystemKeyAssignPanel(stage);

            // Row 0 is MoveUp; Enter starts capture and the next fresh key is bound to it.
            TapInjectedKey(stage, inputManager, Keys.Enter);
            TapInjectedKey(stage, inputManager, Keys.W);

            var mapping = panel.GetWorkingMappingSnapshot();
            Assert.Equal(InputCommandType.MoveUp, mapping[Keys.W]);
            Assert.DoesNotContain(Keys.Enter, mapping.Where(kvp => kvp.Value == InputCommandType.MoveUp).Select(kvp => kvp.Key));
        }
    }

    [Fact]
    public void MoveRightPressedOnResolution_ShouldMutateConfigViaSetter()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.ScreenWidth = 1280;
            configManager.Config.ScreenHeight = 720;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Screen Resolution");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(1920, configManager.Config.ScreenWidth);
            Assert.Equal(1080, configManager.Config.ScreenHeight);
        }
    }

    [Fact]
    public void MoveRightPressedOnPlaySpeed_ShouldMutateOnlyGameplaySpeed()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.PlaySpeedPercent = PlaySpeedRange.Default;
            configManager.Config.ScrollSpeed = ScrollSpeedRange.Default;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Play Speed");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(105, configManager.Config.PlaySpeedPercent);
            Assert.Equal(ScrollSpeedRange.Default, configManager.Config.ScrollSpeed);
        }
    }

    [Fact]
    public void MoveRightPressedOnPitch_ShouldMutateOnlyPitch()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.PitchSemitones = PitchRange.Default;
            configManager.Config.PlaySpeedPercent = PlaySpeedRange.Default;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Pitch");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(1, configManager.Config.PitchSemitones);
            Assert.Equal(PlaySpeedRange.Default, configManager.Config.PlaySpeedPercent);
        }
    }

    [Fact]
    public void MoveRightPressedOnPlaySpeed_WhenFfmpegUnavailable_ShouldKeepDefault()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig(ffmpegAvailable: false);
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Play Speed");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(PlaySpeedRange.Default, configManager.Config.PlaySpeedPercent);
        }
    }

    [Fact]
    public void MoveRightPressedOnPitch_WhenFfmpegUnavailable_ShouldKeepDefault()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig(ffmpegAvailable: false);
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Pitch");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(PitchRange.Default, configManager.Config.PitchSemitones);
        }
    }

    [Fact]
    public void PlaybackModifiers_WhenFfmpegUnavailable_ShouldAllowResetToDefaults()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig(ffmpegAvailable: false);
        using (inputManager)
        {
            configManager.Config.PlaySpeedPercent = PlaySpeedRange.Max;
            configManager.Config.PitchSemitones = PitchRange.Min;
            InitializeStageMenu(stage, includePanels: false);

            SelectItemForEditing(stage, "Play Speed");
            SetKeyboardStates(stage, new KeyboardState(Keys.Left), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            SelectItemForEditing(stage, "Pitch");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(PlaySpeedRange.Default, configManager.Config.PlaySpeedPercent);
            Assert.Equal(PitchRange.Default, configManager.Config.PitchSemitones);
        }
    }

    [Fact]
    public void PlaybackModifierDescriptions_WhenUnavailableProfileIsNonDefault_ShouldWarnToReset()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig(ffmpegAvailable: false);
        using (inputManager)
        {
            configManager.Config.PlaySpeedPercent = 105;
            InitializeStageMenu(stage, includePanels: false);
            var categories =
                ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            var drums = categories.Single(category => category.Name == "Drums");

            var playSpeed = drums.Items.Single(item => item.Name == "Play Speed");
            var pitch = drums.Items.Single(item => item.Name == "Pitch");

            Assert.Contains("FFmpeg unavailable", playSpeed.Description);
            Assert.Contains("reset Play Speed to 1.00x and Pitch to 0 st", playSpeed.Description);
            Assert.Contains("FFmpeg unavailable", pitch.Description);
        }
    }

    [Fact]
    public void MoveLeftPressedOnResolution_ShouldMutateConfigViaSetter()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.ScreenWidth = 1920;
            configManager.Config.ScreenHeight = 1080;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Screen Resolution");
            SetKeyboardStates(stage, new KeyboardState(Keys.Left), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(1280, configManager.Config.ScreenWidth);
            Assert.Equal(720, configManager.Config.ScreenHeight);
        }
    }

    [Fact]
    public void ActivatePressedOnToggleItem_ShouldMutateConfigViaSetter()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.FullScreen = false;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Fullscreen");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(configManager.Config.FullScreen);
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        }
    }

    [Fact]
    public void ActivatePressedOnDrumKeyMapping_ShouldChangeToDrumConfigStage()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var stageManager = new Moq.Mock<IStageManager>();
            stage.StageManager = stageManager.Object;

            SelectItemForEditing(stage, "Drum Key Mapping");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            // Drum Key Mapping navigates to DrumConfigStage. Config is the single source of truth
            // now, so the navigation carries no pending system-key handoff.
            stageManager.Verify(
                manager => manager.ChangeStage(
                    StageType.DrumConfig,
                    Moq.It.Is<IStageTransition>(transition => transition is InstantTransition)),
                Moq.Times.Once);

            var activePanel = ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel");
            Assert.Null(activePanel);
        }
    }

    [Fact]
    public void InputManagerReportsPressed_ShouldReturnTrueForConfigNavigationCommand()
    {
        var configManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager();
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateRealInputManager(configManager, new TestMidiDeviceBackend());
        Assert.True(inputManager.InjectButton("Key.Up", isPressed: true));
        inputManager.Update(0.016);
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var stage = new ConfigStage(game);

        InitializeStageMenu(stage, includePanels: false);

        var result = (bool)ReflectionHelpers.InvokePrivateMethod(stage, "IsConfigNavigationCommandPressed", InputCommandType.MoveUp)!;

        Assert.True(result);
    }

    [Fact]
    public void BackCommandPressed_ShouldFlushAndReturnToTitleStage()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var stageManager = new Moq.Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                manager => manager.ChangeStage(
                    StageType.Title,
                    Moq.It.Is<IStageTransition>(transition => transition is CrossfadeTransition)),
                Moq.Times.Once);
        }
    }

    [Fact]
    public void BackCommandPressed_ShouldReturnToTitleStage()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var stageManager = new Moq.Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                manager => manager.ChangeStage(
                    StageType.Title,
                    Moq.It.Is<IStageTransition>(transition => transition is CrossfadeTransition)),
                Moq.Times.Once);
        }
    }

    [Fact]
    public void PanelIsActiveOnDeactivate_ShouldDeactivatePanelAndClearKeyboardState()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);

            var systemPanel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
            Assert.NotNull(systemPanel);
            ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", systemPanel!);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState(Keys.Down));

            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");

            Assert.False(systemPanel!.IsActive);
            Assert.Null(ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel"));
            Assert.False(ReflectionHelpers.GetPrivateField<KeyboardState>(stage, "_currentKeyboardState").IsKeyDown(Keys.Enter));
            Assert.False(ReflectionHelpers.GetPrivateField<KeyboardState>(stage, "_previousKeyboardState").IsKeyDown(Keys.Down));
        }
    }

    [Fact]
    public void OnUpdate_WithActivePanel_ShouldForwardKeyboardStatesToPanelAndSkipMenuHandling()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var activePanel = new TrackingKeyAssignPanel { IsActive = true };
            ReflectionHelpers.SetPrivateField(stage, "_activePanel", activePanel);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 1);

            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.25);

            Assert.Equal(1, activePanel.UpdateCallCount);
            Assert.Equal(0.25, activePanel.LastDeltaTime, 3);
            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));
        }
    }

    [Fact]
    public void OnUpdate_WithoutActivePanel_ShouldHandleMenuInput()
    {
        var configManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager();
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateRealInputManager(configManager, new TestMidiDeviceBackend());
        Assert.True(inputManager.InjectButton("Key.Down", isPressed: true));
        inputManager.Update(0.016);
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var stage = new ConfigStage(game);

        InitializeStageMenu(stage, includePanels: false);
        ReflectionHelpers.SetPrivateField(stage, "_activePanel", (IKeyAssignPanel?)null);
        ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
        ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);

        ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.25);

        Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));
    }

    [Fact]
    public void OnActivate_ShouldInitializeConfigItemsAndPanels()
    {
        var configManager = new ConfigManager();
        var (stage, inputManager) = CreateLifecycleStage(configManager);
        using (inputManager)
        {
            configManager.Config.ScreenWidth = 1920;
            configManager.Config.ScreenHeight = 1080;
            configManager.Config.FullScreen = true;
            configManager.Config.VSyncWait = false;

            // SongFolderPanel completes picks through the stage's background scope.
            stage.InstallTestBackgroundScope();
            ReflectionHelpers.InvokePrivateMethod(stage, "OnActivate");

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");

            // Config is the single source of truth; getters read it directly.
            Assert.NotNull(ReflectionHelpers.GetPrivateField<SpriteBatch>(stage, "_spriteBatch"));
            Assert.NotNull(ReflectionHelpers.GetPrivateField<Texture2D>(stage, "_whitePixel"));
            Assert.NotNull(categories);
            Assert.Equal(3, categories!.Count);
            Assert.NotNull(ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel"));

            // The resolution item reflects Config (truth).
            Assert.Equal("Screen Resolution: 1920x1080", categories[0].Items[0].GetDisplayText());
        }
    }

    [Fact]
    public void OnActivate_ShouldClearStaleImportStatus()
    {
        // StageManager reuses this instance, so an import status left by a previous visit must be
        // cleared on re-entry (otherwise a stale "Imported N scores" survives leaving/re-entering).
        var configManager = new ConfigManager();
        var (stage, inputManager) = CreateLifecycleStage(configManager);
        using (inputManager)
        {
            ReflectionHelpers.SetPrivateField(stage, "_importStatus", "Imported 5 scores");

            stage.InstallTestBackgroundScope();
            ReflectionHelpers.InvokePrivateMethod(stage, "OnActivate");

            Assert.Equal("", ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));
        }
    }

    [Fact]
    public void OnDraw_WhenSpriteBatchMissing_ShouldReturnWithoutThrowing()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", null);

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "OnDraw", 0.0));

            Assert.Null(exception);
        }
    }

    [Fact]
    public void OnDraw_WithActivePanel_ShouldDrawOverlayBeforeCompletingFrame()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            stage.InitializeDrawingState();
            var activePanel = new TrackingKeyAssignPanel { IsActive = true };
            ReflectionHelpers.SetPrivateField(stage, "_activePanel", activePanel);

            _ = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "OnDraw", 0.0));

            Assert.Equal(1, activePanel.DrawCallCount);
        }
    }

    [Fact]
    public void DrawBackground_ShouldFillFixedVirtualRectRegardlessOfViewport()
    {
        // The background is drawn at the fixed 1280x720 virtual rect; BaseGame letterboxes the
        // 1280x720 render target to the window once. Drawing at raw viewport size would stretch it
        // out of aspect, so the fill must always be the (0,0,1280,720) virtual rect.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();

            _ = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "DrawConfigBackground", spriteBatch));

            var drawCall = Assert.Single(stage.RectangleDrawCalls);
            Assert.Equal(ConfigUILayout.BackgroundRect, drawCall.Rectangle);
            // Must match ConfigStage.FallbackBackgroundColor: dark fill keeps LightText legible
            // when the background texture is unavailable (light-on-dark is the NX aesthetic).
            Assert.Equal(new Color(18, 20, 34), drawCall.Color);
        }
    }

    [Fact]
    public void DrawInnerBoard_ShouldFillBorderThenBoardRects()
    {
        // The inner board is a dark translucent frame over the background that contains the
        // config content so it stays readable against the busy GALAXY WAVE background.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawInnerBoard", spriteBatch);

            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.InnerBoardBorderRect && c.Color == new Color(74, 62, 150, 224));
            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.InnerBoardRect && c.Color == new Color(8, 10, 22, 196));
        }
    }

    [Fact]
    public void DrawItemList_ForNavigationItem_ShouldUseNormalItemBoxWidth()
    {
        // Navigation items (System Key Mapping / Import NX Scores / Drum Key Mapping) must use the
        // same normal itembox as value items so the list reads uniformly — never the narrower
        // "other" box, which made them look out of place.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0); // System (index 6 = System Key Mapping)

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            var navRowTopY = ConfigUILayout.RowTopY(6, 0.0);
            var normalRect = ConfigUILayout.ItemBoxRect(navRowTopY, ConfigUILayout.ItemBoxNormalWidth);
            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == normalRect && c.Color == new Color(34, 40, 68, 200));
        }
    }

    [Fact]
    public void HandleInput_WithNullActivePanel_ShouldHandleInputNormally()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.SetPrivateField(stage, "_activePanel", (IKeyAssignPanel?)null);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));
        }
    }

    [Fact]
    public void HandleInput_MoveLeftOnNavigationItem_ShouldNotMutateConfig()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            // Drum Key Mapping is a NavigationConfigItem; Left should not change config values.
            SelectItemForEditing(stage, "Drum Key Mapping");
            var metronomeBefore = configManager.Config.Metronome;
            SetKeyboardStates(stage, new KeyboardState(Keys.Left), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(metronomeBefore, configManager.Config.Metronome);
        }
    }

    [Fact]
    public void HandleInput_MoveRightOnNavigationItem_ShouldNotMutateConfig()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            // System Key Mapping is a NavigationConfigItem; Right should not change config values.
            SelectItemForEditing(stage, "System Key Mapping");
            var metronomeBefore = configManager.Config.Metronome;
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(metronomeBefore, configManager.Config.Metronome);
        }
    }

    [Fact]
    public void HandleInput_MoveLeftOnNavigationItem_ShouldNotChangeStage()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var stageManager = new Moq.Mock<IStageManager>();
            stage.StageManager = stageManager.Object;

            // Drum Key Mapping navigates to DrumConfig via an InstantTransition. Left is a
            // value-adjust key and must never trigger that stage change.
            SelectItemForEditing(stage, "Drum Key Mapping");
            SetKeyboardStates(stage, new KeyboardState(Keys.Left), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                manager => manager.ChangeStage(
                    Moq.It.IsAny<StageType>(),
                    Moq.It.IsAny<IStageTransition>()),
                Moq.Times.Never);
        }
    }

    [Fact]
    public void HandleInput_MoveRightOnNavigationItem_ShouldNotOpenPanel()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);

            // System Key Mapping opens the key-assign panel. Right is a value-adjust key and
            // must never pop that overlay open.
            SelectItemForEditing(stage, "System Key Mapping");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            var activePanel = ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel");
            Assert.Null(activePanel);
        }
    }

    [Fact]
    public void HandleInput_ActivateOnSystemKeyMapping_ShouldOpenPanel()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);

            // Activate is the supported path for navigation items; it must still open the panel.
            SelectItemForEditing(stage, "System Key Mapping");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            var activePanel = ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel");
            Assert.NotNull(activePanel);
        }
    }

    [Fact]
    public void IsConfigNavigationCommandPressed_RuntimeBindingPressed_ShouldReturnTrue()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            // SetSystemKeyBindings live-applies to the runtime map which the command reader queries.
            SetupRuntimeSystemBindings(inputManager, new Dictionary<Keys, InputCommandType>
            {
                [Keys.W] = InputCommandType.MoveUp,
                [Keys.Escape] = InputCommandType.Back
            });
            SetKeyboardStates(stage, new KeyboardState(Keys.W), new KeyboardState());

            var result = (bool)ReflectionHelpers.InvokePrivateMethod(
                stage, "IsConfigNavigationCommandPressed", InputCommandType.MoveUp)!;

            Assert.True(result);
        }
    }

    [Fact]
    public void IsConfigNavigationCommandPressed_NoPressedKeys_ShouldReturnFalse()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            SetKeyboardStates(stage, new KeyboardState(), new KeyboardState());

            var result = (bool)ReflectionHelpers.InvokePrivateMethod(
                stage, "IsConfigNavigationCommandPressed", InputCommandType.MoveUp)!;

            Assert.False(result);
        }
    }

    [Fact]
    public void OnPanelSaved_WithNullSender_ShouldNotMutateSystemBindings()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var before = inputManager.GetKeyMappingSnapshot().Count;

            ReflectionHelpers.InvokePrivateMethod(stage, "OnPanelSaved", null, EventArgs.Empty);

            // Null sender is not the system panel; SetSystemKeyBindings must not be called.
            Assert.Equal(before, inputManager.GetKeyMappingSnapshot().Count);
        }
    }

    [Fact]
    public void OnPanelSaved_WithUnmatchedSender_ShouldNotMutateSystemBindings()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var before = inputManager.GetKeyMappingSnapshot().Count;

            ReflectionHelpers.InvokePrivateMethod(stage, "OnPanelSaved", new object(), EventArgs.Empty);

            Assert.Equal(before, inputManager.GetKeyMappingSnapshot().Count);
        }
    }

    [Fact]
    public void OnPanelClosed_WithNullSender_ShouldClearActivePanel()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var systemPanel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
            ReflectionHelpers.SetPrivateField(stage, "_activePanel", systemPanel);

            ReflectionHelpers.InvokePrivateMethod(stage, "OnPanelClosed", null, EventArgs.Empty);

            Assert.Null(ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel"));
        }
    }

    [Fact]
    public void OnPanelClosed_WithSystemPanelSender_ShouldClearActivePanel()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var systemPanel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
            Assert.NotNull(systemPanel);
            ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", systemPanel!);
            systemPanel!.Deactivate();

            ReflectionHelpers.InvokePrivateMethod(stage, "OnPanelClosed", systemPanel, EventArgs.Empty);

            Assert.Null(ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel"));
            Assert.False(systemPanel.IsActive);
        }
    }

    [Fact]
    public void SystemPanelBackCommand_ShouldClosePanelWithoutMutatingSystemBindings()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var systemPanel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
            Assert.NotNull(systemPanel);
            SelectItemForEditing(stage, "System Key Mapping");
            ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", systemPanel!);
            var before = inputManager.GetKeyMappingSnapshot().Count;

            inputManager.InjectButton("Key.Escape", isPressed: true);
            inputManager.Update(0.016);
            systemPanel!.Update(0.016, new KeyboardState(Keys.Escape), new KeyboardState());

            Assert.False(systemPanel.IsActive);
            Assert.Null(ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel"));
            // Still in System category with System Key Mapping selected (index 6 in System items).
            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            Assert.Equal(6, categories![0].SelectedIndex);
            // Cancel (Back) does not persist; system bindings unchanged.
            Assert.Equal(before, inputManager.GetKeyMappingSnapshot().Count);
        }
    }

    [Fact]
    public void SystemPanelSaveCommand_ShouldPersistSystemBindingsAndClosePanel()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var systemPanel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
            Assert.NotNull(systemPanel);

            var newWorkingMapping = new Dictionary<Keys, InputCommandType>
            {
                [Keys.F1] = InputCommandType.MoveUp,
                [Keys.F2] = InputCommandType.MoveDown,
                [Keys.F3] = InputCommandType.MoveLeft,
                [Keys.F4] = InputCommandType.MoveRight,
                [Keys.F5] = InputCommandType.Activate,
                [Keys.F6] = InputCommandType.Back,
                [Keys.F7] = InputCommandType.IncreaseScrollSpeed,
                [Keys.F8] = InputCommandType.DecreaseScrollSpeed
            };

            ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", systemPanel!);
            ReflectionHelpers.SetPrivateField(systemPanel!, "_workingMapping", newWorkingMapping);
            ReflectionHelpers.SetPrivateField(systemPanel!, "_selectedIndex",
                ReflectionHelpers.GetStaticIntField(typeof(SystemKeyAssignPanel), "FooterSave"));

            inputManager.InjectButton("Key.Enter", isPressed: true);
            inputManager.Update(0.016);
            systemPanel.Update(0.016, new KeyboardState(Keys.Enter), new KeyboardState());

            // Saved -> OnPanelSaved persisted the snapshot to Config and live-applied it.
            Assert.False(systemPanel.IsActive);
            Assert.Null(ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel"));

            var snapshot = inputManager.GetKeyMappingSnapshot();
            Assert.Equal(newWorkingMapping.Count, snapshot.Count);
            foreach (var (key, command) in newWorkingMapping)
            {
                Assert.True(snapshot.ContainsKey(key));
                Assert.Equal(command, snapshot[key]);
            }
        }
    }

    [Fact]
    public void OnPanelSaved_WithSystemPanel_ShouldPersistSystemBindingsToConfig()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var systemPanel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
            Assert.NotNull(systemPanel);

            var newWorkingMapping = new Dictionary<Keys, InputCommandType>
            {
                [Keys.F1] = InputCommandType.MoveUp,
                [Keys.F2] = InputCommandType.Activate
            };
            ReflectionHelpers.SetPrivateField(systemPanel!, "_workingMapping", newWorkingMapping);

            ReflectionHelpers.InvokePrivateMethod(stage, "OnPanelSaved", systemPanel!, EventArgs.Empty);

            var snapshot = inputManager.GetKeyMappingSnapshot();
            Assert.Equal(InputCommandType.MoveUp, snapshot[Keys.F1]);
            Assert.Equal(InputCommandType.Activate, snapshot[Keys.F2]);
        }
    }

    [Fact]
    public void OpenPanel_WithNullPanel_ShouldNotCrash()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);

            ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", (IKeyAssignPanel?)null);

            Assert.Null(ReflectionHelpers.GetPrivateField<IKeyAssignPanel>(stage, "_activePanel"));
        }
    }

    [Theory]
    [InlineData("VSync Wait", nameof(ConfigData.VSyncWait))]
    [InlineData("No Fail", nameof(ConfigData.NoFail))]
    [InlineData("Metronome", nameof(ConfigData.Metronome))]
    [InlineData("Auto Add Gauge", nameof(ConfigData.AutoAddGauge))]
    public void ActivatePressedOnToggle_ShouldMutateConfigViaSetter(string itemName, string propertyName)
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var property = typeof(ConfigData).GetProperty(propertyName);
            Assert.NotNull(property);
            property!.SetValue(configManager.Config, false);
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, itemName);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True((bool)property.GetValue(configManager.Config)!);
        }
    }

    [Fact]
    public void ActivatePressedOnRisky_ShouldMutateConfigViaSetter()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.Risky = 3;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Risky");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(4, configManager.Config.Risky);
        }
    }

    [Fact]
    public void ActivatePressedOnDamageLevel_ShouldMutateConfigViaSetter()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.DamageLevel = GaugeDamageLevel.Low;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Damage Level");
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(GaugeDamageLevel.Normal, configManager.Config.DamageLevel);
        }
    }

    [Fact]
    public void InputAdjustConfigItem_ShouldStepBy1MsIntoNegatives()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = 0;
            InitializeStageMenu(stage, includePanels: false);

            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Left), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(-1, configManager.Config.InputAdjustMs);
        }
    }

    [Theory]
    [InlineData(-99, Keys.Left)]
    [InlineData(99, Keys.Right)]
    public void InputAdjustConfigItem_AtLimit_ShouldStayInNxRange(int limit, Keys key)
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = limit;
            InitializeStageMenu(stage, includePanels: false);

            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(key), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(limit, configManager.Config.InputAdjustMs);
        }
    }

    [Fact]
    public void OnDeactivate_ShouldFlushDirtyConfigToDisk()
    {
        // Persist-on-edit: OnDeactivate must actually WRITE the dirty edit to the store, not just
        // call a no-op flush. A real ConfigManager with LoadConfig establishes the store; a setter
        // marks it dirty; OnDeactivate flushes. The database must then reflect the edit (verified
        // by reloading), proving a real write — not a no-op flush.
        var tempDir = Path.Combine(
            AppContext.BaseDirectory, "TestResults", "config-flush-deactivate",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var configDbPath = Path.Combine(tempDir, "config.db");
        var legacyIniPath = Path.Combine(tempDir, "Config.ini");
        var previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
        Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", tempDir);
        try
        {
            var configManager = new ConfigManager(configDbPath);
            configManager.LoadConfig(); // creates the default database

            // Baseline: the loaded database has the default Metronome=false.
            Assert.False(ReadMetronomeFromStore(configDbPath, legacyIniPath));

            var (stage, inputManager) = CreateLifecycleStage(configManager);
            using (inputManager)
            {
                stage.InstallTestBackgroundScope();
                ReflectionHelpers.InvokePrivateMethod(stage, "OnActivate");

                // Dirty edit: live-applied to Config, deferred store write (still false).
                configManager.Set(ConfigSettings.Metronome, true);
                Assert.False(ReadMetronomeFromStore(configDbPath, legacyIniPath));

                // Graphics fields are uninitialized stand-ins (no real GraphicsDevice in headless
                // tests); null them so OnDeactivate's dispose path is a no-op, mirroring the
                // DrumConfigStage lifecycle test.
                ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", null);
                ReflectionHelpers.SetPrivateField(stage, "_whitePixel", null);

                // OnDeactivate must flush the dirty edit to the store.
                ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");
            }

            // The dirty edit is now persisted.
            Assert.True(ReadMetronomeFromStore(configDbPath, legacyIniPath));
        }
        finally
        {
            // Release pooled config.db handles before deleting the temp
            // directory (Windows keeps the file locked otherwise). LoadConfig
            // and ReadMetronomeFromStore above both opened pooled connections.
            SqliteTestPools.ClearForFile(configDbPath);
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", previousAppDataRoot);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static bool ReadMetronomeFromStore(string configDbPath, string legacyIniPath)
    {
        var reloaded = new ConfigManager(configDbPath);
        reloaded.LoadConfig();
        return reloaded.Config.Metronome;
    }

    [Fact]
    public void UiEdit_ExitAndReopenConfig_ShouldPersistValueToStoreAndReopenedItem()
    {
        // Full UI-flow persistence: the edit goes through the stage's own input
        // handling (SelectItemForEditing + Enter -> ToggleConfigItem -> manager.Set),
        // the exit goes through the Exit category's ExitToTitle flush, and Config is
        // then deactivated/reactivated against the same store — the reopened item
        // list must show the persisted value, not just the live Config object.
        var tempDir = Path.Combine(
            AppContext.BaseDirectory, "TestResults", "config-ui-reopen",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var configDbPath = Path.Combine(tempDir, "config.db");
        var legacyIniPath = Path.Combine(tempDir, "Config.ini");
        var previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
        Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", tempDir);
        try
        {
            var configManager = new ConfigManager(configDbPath);
            configManager.LoadConfig(); // creates the default database
            Assert.False(ReadMetronomeFromStore(configDbPath, legacyIniPath));

            var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
            var game = ReflectionHelpers.CreateGame();
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
            var stage = new LifecycleConfigStage(game);
            using (inputManager)
            using (var stageManager = new StageManager(game))
            {
                // Prepopulate the manager's lazy stage table with the Config stage
                // under test plus a no-op Title destination, then drive the whole
                // flow through real StageManager navigation — no protected hooks.
                var titleStage = new NoOpStage(StageType.Title);
                var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(
                    stageManager, "_stages");
                Assert.NotNull(stages);
                stages![StageType.Config] = stage;
                stages[StageType.Title] = titleStage;
                stage.StageManager = stageManager;
                titleStage.StageManager = stageManager;

                // Real entry: ChangeStage activates Config (OnActivate -> item build).
                stageManager.ChangeStage(StageType.Config, new InstantTransition());
                Assert.Same(stage, stageManager.CurrentStage);
                Assert.Equal(StagePhase.Normal, stage.CurrentPhase);

                SetupRuntimeSystemBindings(inputManager, new Dictionary<Keys, InputCommandType>
                {
                    [Keys.Down] = InputCommandType.MoveDown,
                    [Keys.Enter] = InputCommandType.Activate,
                    [Keys.Escape] = InputCommandType.Back
                });
                // The binding setup itself marks the store dirty; flush it so only the
                // Metronome edit can make Exit persist anything.
                configManager.FlushPendingSave();

                // UI edit: focus the Drums > Metronome row and press Enter.
                SelectItemForEditing(stage, "Metronome");
                Assert.False(configManager.Config.Metronome);
                SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
                ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
                Assert.True(configManager.Config.Metronome);
                // Deferred save: live Config changed but the store has not been written yet.
                Assert.False(ReadMetronomeFromStore(configDbPath, legacyIniPath));

                // UI exit: Back returns to the menu, Down selects Exit, Enter flushes + leaves.
                SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
                ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
                Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
                SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
                ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
                Assert.Equal(2, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));
                SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
                ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

                // ExitToTitle flushed synchronously, then requested a real crossfade —
                // the manager stays mid-transition until Update drives it home.
                Assert.True(ReadMetronomeFromStore(configDbPath, legacyIniPath));
                Assert.True(stageManager.IsTransitioning);
                Assert.Equal(StagePhase.FadeOut, stage.CurrentPhase);

                stageManager.Update(0.5); // CrossfadeTransition(0.3) completes here.
                Assert.False(stageManager.IsTransitioning);
                Assert.Same(titleStage, stageManager.CurrentStage);
                Assert.Equal(StagePhase.Inactive, stage.CurrentPhase);
                Assert.Equal(StagePhase.Normal, titleStage.CurrentPhase);
                Assert.Equal(1, titleStage.ActivateCount);

                // Reopen through the same real navigation: StageManager deactivates
                // Title and reactivates the SAME Config instance against the store.
                stageManager.ChangeStage(StageType.Config, new InstantTransition());
                Assert.Same(stage, stageManager.CurrentStage);
                Assert.Equal(StagePhase.Normal, stage.CurrentPhase);

                // The reopened item list is rebuilt from the persisted Config.
                var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
                var metronome = categories!
                    .SelectMany(c => c.Items)
                    .Single(i => i.Name == "Metronome");
                Assert.Equal("Metronome: ON", metronome.GetDisplayText());
                Assert.True(configManager.Config.Metronome);
            }
        }
        finally
        {
            SqliteTestPools.ClearForFile(configDbPath);
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", previousAppDataRoot);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ---- New NX master-detail behavior tests (Task 5) ----

    [Fact]
    public void SetupConfigItems_ShouldBuildSystemDrumsExitCategories()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");

            Assert.Collection(categories!,
                c => Assert.Equal("System", c.Name),
                c => Assert.Equal("Drums", c.Name),
                c => Assert.Equal("Exit", c.Name));

            Assert.Collection(categories![0].Items,
                i => Assert.Equal("Screen Resolution", i.Name),
                i => Assert.Equal("Fullscreen", i.Name),
                i => Assert.Equal("VSync Wait", i.Name),
                i => Assert.Equal("Input Adjust", i.Name),
                i => Assert.Equal("Song Folders", i.Name),
                i => Assert.Equal("Random Select Sub-BOXes", i.Name),
                i => Assert.Equal("System Key Mapping", i.Name),
                i => Assert.Equal("Import NX Scores", i.Name));

            Assert.Collection(categories[1].Items,
                i => Assert.Equal("Scroll Speed", i.Name),
                i => Assert.Equal("Lane Display", i.Name),
                i => Assert.Equal("Note Display", i.Name),
                i => Assert.Equal("Tab Pad Names", i.Name),
                i => Assert.Equal("Tab Note Colors", i.Name),
                i => Assert.Equal("Judge Line", i.Name),
                i => Assert.Equal("Lane Flush", i.Name),
                i => Assert.Equal("Combo", i.Name),
                i => Assert.Equal("Hit Timing Feedback", i.Name),
                i => Assert.Equal("Play Speed", i.Name),
                i => Assert.Equal("Pitch", i.Name),
                i => Assert.Equal("Metronome", i.Name),
                i => Assert.Equal("Metronome Volume", i.Name),
                i => Assert.Equal("Auto Play", i.Name),
                i => Assert.Equal("Left Cymbal", i.Name),
                i => Assert.Equal("Hi-Hat", i.Name),
                i => Assert.Equal("Left Pedal", i.Name),
                i => Assert.Equal("Snare", i.Name),
                i => Assert.Equal("High Tom", i.Name),
                i => Assert.Equal("Bass Drum", i.Name),
                i => Assert.Equal("Low Tom", i.Name),
                i => Assert.Equal("Floor Tom", i.Name),
                i => Assert.Equal("Cymbal", i.Name),
                i => Assert.Equal("Ride", i.Name),
                i => Assert.Equal("Auto Add Gauge", i.Name),
                i => Assert.Equal("No Fail", i.Name),
                i => Assert.Equal("Risky", i.Name),
                i => Assert.Equal("Damage Level", i.Name),
                i => Assert.Equal("Cymbal Group", i.Name),
                i => Assert.Equal("LBD Graphics", i.Name),
                i => Assert.Equal("Drum Key Mapping", i.Name));

            Assert.DoesNotContain(
                categories[1].Items,
                item => item is NavigationConfigItem && item.Name.Contains("Auto Play", StringComparison.Ordinal));
            Assert.False(categories[2].HasItems);
        }
    }

    [Fact]
    public void LaneDisplayItem_ShouldUseOptionTableLabelOrder()
    {
        var expectedLabels = new[] { "ALL ON", "LANE OFF", "LINE OFF", "ALL OFF" };
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            Assert.Equal(expectedLabels, DrumsLaneDisplayModeExtensions.Labels);
            Assert.Equal(expectedLabels, DrumsLaneDisplayModeExtensions.Options.Select(option => option.Label));

            configManager.Config.LaneDisplayMode = DrumsLaneDisplayMode.AllOn;
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var item = categories!.Single(category => category.Name == "Drums")
                .Items.Single(configItem => configItem.Name == "Lane Display");

            foreach (var label in expectedLabels)
            {
                Assert.Equal($"Lane Display: {label}", item.GetDisplayText());
                item.NextValue();
            }
        }
    }

    [Theory]
    [InlineData(DrumsLaneDisplayMode.AllOn, "ALL ON")]
    [InlineData(DrumsLaneDisplayMode.LaneOff, "LANE OFF")]
    [InlineData(DrumsLaneDisplayMode.LineOff, "LINE OFF")]
    [InlineData(DrumsLaneDisplayMode.AllOff, "ALL OFF")]
    public void LaneDisplayItem_ShouldDisplayMatchingLabel(
        DrumsLaneDisplayMode mode,
        string expectedLabel)
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.LaneDisplayMode = mode;
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var item = categories!.Single(category => category.Name == "Drums")
                .Items.Single(configItem => configItem.Name == "Lane Display");

            Assert.Equal($"Lane Display: {expectedLabel}", item.GetDisplayText());
        }
    }

    [Theory]
    [InlineData(DrumsLaneDisplayMode.AllOn, Keys.Left, DrumsLaneDisplayMode.AllOff)]
    [InlineData(DrumsLaneDisplayMode.AllOn, Keys.Right, DrumsLaneDisplayMode.LaneOff)]
    [InlineData(DrumsLaneDisplayMode.LaneOff, Keys.Left, DrumsLaneDisplayMode.AllOn)]
    [InlineData(DrumsLaneDisplayMode.LaneOff, Keys.Right, DrumsLaneDisplayMode.LineOff)]
    [InlineData(DrumsLaneDisplayMode.LineOff, Keys.Left, DrumsLaneDisplayMode.LaneOff)]
    [InlineData(DrumsLaneDisplayMode.LineOff, Keys.Right, DrumsLaneDisplayMode.AllOff)]
    [InlineData(DrumsLaneDisplayMode.AllOff, Keys.Left, DrumsLaneDisplayMode.LineOff)]
    [InlineData(DrumsLaneDisplayMode.AllOff, Keys.Right, DrumsLaneDisplayMode.AllOn)]
    public void LaneDisplayItem_WhenAdjusted_ShouldDispatchLabelToEnumSetter(
        DrumsLaneDisplayMode startingMode,
        Keys key,
        DrumsLaneDisplayMode expectedMode)
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        mockConfig.Object.Config.LaneDisplayMode = startingMode;
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Lane Display");
        SetKeyboardStates(stage, new KeyboardState(key), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(
            manager => manager.Set(ConfigSettings.LaneDisplayMode, expectedMode),
            Times.Once);
    }

    [Theory]
    [InlineData(DrumsLaneDisplayMode.AllOn, DrumsLaneDisplayMode.LaneOff)]
    [InlineData(DrumsLaneDisplayMode.LaneOff, DrumsLaneDisplayMode.LineOff)]
    [InlineData(DrumsLaneDisplayMode.LineOff, DrumsLaneDisplayMode.AllOff)]
    [InlineData(DrumsLaneDisplayMode.AllOff, DrumsLaneDisplayMode.AllOn)]
    public void LaneDisplayItem_EnterThenUp_ShouldEditToNextEntry(
        DrumsLaneDisplayMode startingMode,
        DrumsLaneDisplayMode expectedMode)
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        mockConfig.Object.Config.LaneDisplayMode = startingMode;
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Lane Display");

        // Enter enters value edit mode without dispatching a value change.
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
        Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        mockConfig.Verify(
            manager => manager.Set(ConfigSettings.LaneDisplayMode, Moq.It.IsAny<DrumsLaneDisplayMode>()),
            Moq.Times.Never);

        // Up selects the next entry while editing.
        SetKeyboardStates(stage, new KeyboardState(Keys.Up), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
        mockConfig.Verify(
            manager => manager.Set(ConfigSettings.LaneDisplayMode, expectedMode),
            Moq.Times.Once);

        // Enter commits and leaves edit mode.
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
        Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
    }

    [Theory]
    [InlineData(DrumsNoteDisplayStyle.Lanes, "LANES")]
    [InlineData(DrumsNoteDisplayStyle.Tab, "TAB")]
    public void NoteDisplayItem_ShouldDisplayMatchingLabel(
        DrumsNoteDisplayStyle style,
        string expectedLabel)
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.NoteDisplayStyle = style;
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var item = categories!.Single(category => category.Name == "Drums")
                .Items.Single(configItem => configItem.Name == "Note Display");

            Assert.Equal($"Note Display: {expectedLabel}", item.GetDisplayText());
        }
    }

    [Theory]
    [InlineData(DrumsNoteDisplayStyle.Lanes, Keys.Left, DrumsNoteDisplayStyle.Tab)]
    [InlineData(DrumsNoteDisplayStyle.Lanes, Keys.Right, DrumsNoteDisplayStyle.Tab)]
    [InlineData(DrumsNoteDisplayStyle.Tab, Keys.Left, DrumsNoteDisplayStyle.Lanes)]
    [InlineData(DrumsNoteDisplayStyle.Tab, Keys.Right, DrumsNoteDisplayStyle.Lanes)]
    public void NoteDisplayItem_WhenAdjusted_ShouldDispatchLabelToEnumSetter(
        DrumsNoteDisplayStyle startingStyle,
        Keys key,
        DrumsNoteDisplayStyle expectedStyle)
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        mockConfig.Object.Config.NoteDisplayStyle = startingStyle;
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Note Display");
        SetKeyboardStates(stage, new KeyboardState(key), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(
            manager => manager.Set(ConfigSettings.NoteDisplayStyle, expectedStyle),
            Times.Once);
    }

    [Theory]
    [InlineData(DrumsNoteDisplayStyle.Lanes, DrumsNoteDisplayStyle.Tab)]
    [InlineData(DrumsNoteDisplayStyle.Tab, DrumsNoteDisplayStyle.Lanes)]
    public void NoteDisplayItem_EnterThenUp_ShouldEditToNextEntry(
        DrumsNoteDisplayStyle startingStyle,
        DrumsNoteDisplayStyle expectedStyle)
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        mockConfig.Object.Config.NoteDisplayStyle = startingStyle;
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Note Display");

        // Enter enters value edit mode without dispatching a value change.
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
        Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        mockConfig.Verify(
            manager => manager.Set(ConfigSettings.NoteDisplayStyle, Moq.It.IsAny<DrumsNoteDisplayStyle>()),
            Moq.Times.Never);

        // Up selects the next entry while editing.
        SetKeyboardStates(stage, new KeyboardState(Keys.Up), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
        mockConfig.Verify(
            manager => manager.Set(ConfigSettings.NoteDisplayStyle, expectedStyle),
            Moq.Times.Once);

        // Enter commits and leaves edit mode.
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
        Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
    }

    [Fact]
    public void JudgeLineItem_WhenActivated_ShouldDispatchToSetter()
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Judge Line");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(manager => manager.Set(ConfigSettings.ShowJudgementLine, false), Times.Once);
    }

    [Fact]
    public void LaneFlushItem_WhenActivated_ShouldDispatchToSetter()
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Lane Flush");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(manager => manager.Set(ConfigSettings.EnableLaneFlush, true), Times.Once);
    }

    [Fact]
    public void ComboItem_WhenActivated_ShouldDispatchToSetter()
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Combo");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(manager => manager.Set(ConfigSettings.ShowCombo, false), Times.Once);
    }

    [Fact]
    public void HitTimingFeedbackItem_WhenActivated_ShouldDispatchToSetter()
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Hit Timing Feedback");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(manager => manager.Set(ConfigSettings.ShowHitTimingFeedback, true), Times.Once);
    }

    [Fact]
    public void CymbalGroupItem_WhenActivated_ShouldDispatchToSetterAndShowSeparate()
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        InitializeStageMenu(stage, includePanels: false);
        SelectItemForEditing(stage, "Cymbal Group");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
        var item = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!
            .SelectMany(category => category.Items)
            .Single(configItem => configItem.Name == "Cymbal Group");

        Assert.Equal("Cymbal Group: Separate", item.GetDisplayText());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(manager => manager.Set(ConfigSettings.ShareCymbalLanes, true), Times.Once);
    }

    [Fact]
    public void ScrollSpeedItem_ShouldKeepRangeFormatterAndBehavior()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var item = categories!.Single(category => category.Name == "Drums")
                .Items.Single(configItem => configItem.Name == "Scroll Speed");

            configManager.Config.ScrollSpeed = ScrollSpeedRange.Default;
            Assert.Equal("Scroll Speed: x1.0", item.GetDisplayText());

            item.NextValue();
            Assert.Equal(ScrollSpeedRange.Default + ScrollSpeedRange.Step, configManager.Config.ScrollSpeed);
            Assert.Equal("Scroll Speed: x1.5", item.GetDisplayText());

            configManager.Config.ScrollSpeed = ScrollSpeedRange.Max;
            item.NextValue();
            Assert.Equal(ScrollSpeedRange.Max, configManager.Config.ScrollSpeed);

            configManager.Config.ScrollSpeed = ScrollSpeedRange.Min;
            item.PreviousValue();
            Assert.Equal(ScrollSpeedRange.Min, configManager.Config.ScrollSpeed);
        }
    }

    [Theory]
    [InlineData(0, "None")]
    [InlineData(1, "Mixed")]
    [InlineData(9, "Mixed")]
    [InlineData(10, "All")]
    public void AutoPlayMaster_ShouldDisplayStateForEnabledLaneCount(int enabledLaneCount, string expectedState)
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            for (var lane = 0; lane < enabledLaneCount; lane++)
                configManager.SetAutoPlayLane(lane, true);

            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var master = categories!.Single(category => category.Name == "Drums")
                .Items.Single(item => item.Name == "Auto Play");

            Assert.Equal($"Auto Play: {expectedState}", master.GetDisplayText());
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    public void AutoPlayMaster_WhenActivated_ShouldEnableOrClearAllLanes(int initialEnabledLaneCount)
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            for (var lane = 0; lane < initialEnabledLaneCount; lane++)
                configManager.SetAutoPlayLane(lane, true);

            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Auto Play");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            var expected = initialEnabledLaneCount == 10
                ? Array.Empty<int>()
                : Enumerable.Range(0, 10).ToArray();
            Assert.Equal(expected, configManager.Config.AutoPlayLanes.OrderBy(lane => lane));
        }
    }

    [Fact]
    public void LaneAutoPlayItem_WhenActivated_ShouldMutateOnlyItsMatchingLane()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Left Pedal");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(new[] { 2 }, configManager.Config.AutoPlayLanes.OrderBy(lane => lane));
        }
    }

    [Fact]
    public void LeftPedalAutoPlayItem_ShouldDescribeSharedDtxChannels()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var leftPedal = categories!.Single(category => category.Name == "Drums")
                .Items.Single(item => item.Name == "Left Pedal");

            Assert.Contains("DTX 0x1B and 0x1C share lane 2", leftPedal.Description);
        }
    }

    [Fact]
    public void EveryConfigCategoryAndItem_ShouldHaveNonEmptyDescription()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");

            foreach (var category in categories!)
            {
                Assert.False(string.IsNullOrWhiteSpace(category.Description));
                foreach (var item in category.Items)
                    Assert.False(string.IsNullOrWhiteSpace(item.Description), $"{item.Name} needs a description");
            }
        }
    }

    [Fact]
    public void MenuActivateOnSettingsCategory_ShouldMoveFocusToItems()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0); // System
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
        }
    }

    [Fact]
    public void MenuActivateOnExitCategory_ShouldFlushAndTransitionToTitle()
    {
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var (stage, mockConfig) = CreateStageWithMockConfig(inputManager);
        InitializeStageMenu(stage, includePanels: false);
        var stageManager = new Moq.Mock<IStageManager>();
        stage.StageManager = stageManager.Object;
        ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 2); // Exit
        ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

        mockConfig.Verify(c => c.FlushPendingSave(), Moq.Times.Once);
        stageManager.Verify(
            m => m.ChangeStage(StageType.Title, Moq.It.Is<IStageTransition>(t => t is CrossfadeTransition)),
            Moq.Times.Once);
    }

    [Fact]
    public void ItemsBackCommand_ShouldReturnFocusToMenu_WithoutLeavingStage()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var stageManager = new Moq.Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            stageManager.Verify(
                m => m.ChangeStage(Moq.It.IsAny<StageType>(), Moq.It.IsAny<IStageTransition>()),
                Moq.Times.Never);
        }
    }

    [Fact]
    public void NotEditing_Escape_ShouldReturnFocusToMenu()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        }
    }

    [Fact]
    public void EnterOnInputAdjust_ShouldStartEditingWithoutChangingValue()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = 5;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
            Assert.Equal(5, configManager.Config.InputAdjustMs);
        }
    }

    [Fact]
    public void EditingInputAdjust_UpThenDown_ShouldRaiseAndLowerByOneStep()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = 0;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // enter edit mode

            SetKeyboardStates(stage, new KeyboardState(Keys.Up), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(1, configManager.Config.InputAdjustMs);
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue")); // edit stays active across steps

            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(0, configManager.Config.InputAdjustMs);
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));

            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(-1, configManager.Config.InputAdjustMs);
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        }
    }

    [Fact]
    public void EditingInputAdjust_Left_ShouldLowerByOneStep()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = 0;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // enter edit mode

            SetKeyboardStates(stage, new KeyboardState(Keys.Left), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(-1, configManager.Config.InputAdjustMs);
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        }
    }

    [Theory]
    [InlineData(-99, Keys.Down)]
    [InlineData(99, Keys.Up)]
    public void EditingInputAdjust_AtMinOrMax_ShouldClampNotWrap(int limit, Keys key)
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = limit;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // enter edit mode

            SetKeyboardStates(stage, new KeyboardState(key), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(limit, configManager.Config.InputAdjustMs);
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue")); // clamp keeps editing active
        }
    }

    [Fact]
    public void EditingValue_UpDown_ShouldNotMoveSelection()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = 0;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // enter edit mode

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            var selectionBefore = categories[0].SelectedIndex;

            SetKeyboardStates(stage, new KeyboardState(Keys.Up), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(selectionBefore, categories[0].SelectedIndex);
            Assert.Equal(0, configManager.Config.InputAdjustMs); // Up+Down cancel out: both presses stepped the value
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        }
    }

    [Fact]
    public void EditingValue_Enter_ShouldEndEditingAndKeepItemFocus()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = 3;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // enter edit mode

            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            Assert.Equal(3, configManager.Config.InputAdjustMs); // the commit press must not step the value
        }
    }

    [Fact]
    public void EditingValue_Escape_ShouldEndEditingAndStayInItemList()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.InputAdjustMs = 0;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // enter edit mode

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            var selectionBefore = categories[0].SelectedIndex;

            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            Assert.Equal(selectionBefore, categories[0].SelectedIndex);
        }
    }

    [Fact]
    public void EnterOnDropdown_ShouldStartEditingAndUpShouldSelectNextEntry()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.DamageLevel = GaugeDamageLevel.Low;
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Damage Level");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
            Assert.Equal(GaugeDamageLevel.Low, configManager.Config.DamageLevel);

            SetKeyboardStates(stage, new KeyboardState(Keys.Up), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(GaugeDamageLevel.Normal, configManager.Config.DamageLevel);
        }
    }

    [Fact]
    public void OnActivate_ShouldClearEditingState()
    {
        // StageManager reuses this instance, so a value edit left open by a previous visit
        // must not survive re-entry into Config.
        var configManager = new ConfigManager();
        var (stage, inputManager) = CreateLifecycleStage(configManager);
        using (inputManager)
        {
            ReflectionHelpers.SetPrivateField(stage, "_editingValue", true);

            stage.InstallTestBackgroundScope();
            ReflectionHelpers.InvokePrivateMethod(stage, "OnActivate");

            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
        }
    }

    [Fact]
    public void FadeOut_ShouldIgnoreInput()
    {
        // The exit crossfade keeps Config updating for 0.3s after ExitToTitle; a late press
        // must not exit again, move focus, enter edit mode, flip a value or change the
        // selection. Only the scroll ease keeps running. FadeOut is reached through the REAL
        // exit path (Back on the menu -> ExitToTitle -> StageManager.ChangeStage ->
        // OnTransitionOut), not by writing the phase directly, so a broken exit path fails
        // this test too. The exit leaves the System category (has items; the editable Input
        // Adjust integer selected) highlighted: Esc exits from ANY category, so an
        // UNGUARDED menu Enter would visibly move focus to the item list; the second Enter
        // is fed on the ITEM side (setup focuses Input Adjust directly), where unguarded it
        // would start an edit — both observable, so the guard assertions have teeth.
        var configManager = new ConfigManager();
        var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var stage = new LifecycleConfigStage(game);
        using (inputManager)
        using (var stageManager = new StageManager(game))
        {
            var titleStage = new NoOpStage(StageType.Title);
            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(
                stageManager, "_stages");
            Assert.NotNull(stages);
            stages![StageType.Config] = stage;
            stages[StageType.Title] = titleStage;
            stage.StageManager = stageManager;
            titleStage.StageManager = stageManager;

            configManager.Config.InputAdjustMs = 0;
            stageManager.ChangeStage(StageType.Config, new InstantTransition());
            Assert.Same(stage, stageManager.CurrentStage);
            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            categories[0].SelectedIndex = 3; // Input Adjust (editable integer)

            // Real exit: Back (Escape) on the menu -> ExitToTitle -> 0.3s crossfade; the
            // manager calls OnTransitionOut, putting Config into FadeOut. Esc exits from ANY
            // category, so the exit leaves the non-Exit System category (index 0) selected.
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(stageManager.IsTransitioning);
            Assert.Equal(StagePhase.FadeOut, stage.CurrentPhase);
            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));

            // Update 1: menu Enter over System — unguarded, Activate would move focus to the
            // item list (System has items). Assert nothing moved.
            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            Assert.Same(stage, stageManager.CurrentStage);
            Assert.Equal(3, categories[0].SelectedIndex);
            Assert.Equal(0, configManager.Config.InputAdjustMs);
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));

            // Between the updates the SETUP (not simulated input) puts focus directly on the
            // editable Input Adjust item: with the guard working, the first menu Enter is
            // ignored, so a second menu Enter would never reach the item side and a regression
            // that ignores menu input but still processes item input would pass unnoticed.
            SelectItemForEditing(stage, "Input Adjust");

            // Update 2: Enter on the ITEM — under the guard this press is dropped; unguarded,
            // it would start editing Input Adjust (_editingValue = true, see
            // EnterOnInputAdjust_ShouldStartEditingWithoutChangingValue). Assert the edit did
            // not start and nothing else moved; only the scroll ease still ran (delta > 1.5
            // snaps).
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 0.0);
            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
            Assert.Equal(3, categories[0].SelectedIndex);
            Assert.Equal(0, configManager.Config.InputAdjustMs);
            Assert.Same(stage, stageManager.CurrentStage);
            // Ease still ran: the scroll snapped to the selected row (delta > 1.5 snaps).
            Assert.Equal(3.0, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"));
        }
    }

    [Fact]
    public void ExitToTitle_WithFullscreenOn_ShouldApplyFullscreenKeepingOtherSettings()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.FullScreen = true;
            configManager.Config.VSyncWait = false; // matches the live window; must be kept
            InitializeStageMenu(stage, includePanels: false);
            var graphics = AttachGraphicsManager(stage, new GraphicsSettings
            {
                Width = 1280,
                Height = 720,
                IsFullscreen = false,
                VSync = false
            });
            graphics.Setup(g => g.ApplySettings(It.IsAny<GraphicsSettings>())).Returns(true);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 2); // Exit
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            graphics.Verify(
                g => g.ApplySettings(It.Is<GraphicsSettings>(s =>
                    s.Width == 1280 && s.Height == 720 && s.IsFullscreen && !s.VSync)),
                Times.Once);
            graphics.Verify(g => g.ApplySettings(It.IsAny<GraphicsSettings>()), Times.Once);
            stageManager.Verify(
                m => m.ChangeStage(StageType.Title, It.Is<IStageTransition>(t => t is CrossfadeTransition)),
                Times.Once);
        }
    }

    [Fact]
    public void ExitToTitle_WithChangedResolutionAndVSync_ShouldApplyBothInOneCall()
    {
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.ScreenWidth = 1920;
            configManager.Config.ScreenHeight = 1080;
            configManager.Config.VSyncWait = true; // opposite the live window's VSync=false
            InitializeStageMenu(stage, includePanels: false);
            var graphics = AttachGraphicsManager(stage, new GraphicsSettings
            {
                Width = 1280,
                Height = 720,
                IsFullscreen = false,
                VSync = false
            });
            graphics.Setup(g => g.ApplySettings(It.IsAny<GraphicsSettings>())).Returns(true);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 2); // Exit
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            // Both pending edits ride in exactly ONE ApplySettings call: the new
            // resolution AND the flipped VSync (pending true vs live false) in the
            // same settings object.
            graphics.Verify(
                g => g.ApplySettings(It.Is<GraphicsSettings>(s =>
                    s.Width == 1920 && s.Height == 1080 && !s.IsFullscreen && s.VSync)),
                Times.Once);
            graphics.Verify(g => g.ApplySettings(It.IsAny<GraphicsSettings>()), Times.Once);
            stageManager.Verify(
                m => m.ChangeStage(StageType.Title, It.IsAny<IStageTransition>()),
                Times.Once);
        }
    }

    [Fact]
    public void ExitToTitle_WhenApplyFails_ShouldStillTransitionToTitle()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var graphics = AttachGraphicsManager(stage, new GraphicsSettings
            {
                Width = 1280,
                Height = 720,
                IsFullscreen = false,
                VSync = false
            });
            graphics.Setup(g => g.ApplySettings(It.IsAny<GraphicsSettings>())).Returns(false);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 2); // Exit
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            // The failed apply must still have been ATTEMPTED exactly once — without
            // this the test passes even if ApplyScreenSettings is removed altogether.
            graphics.Verify(g => g.ApplySettings(It.IsAny<GraphicsSettings>()), Times.Once);

            stageManager.Verify(
                m => m.ChangeStage(StageType.Title, It.Is<IStageTransition>(t => t is CrossfadeTransition)),
                Times.Once);
        }
    }

    [Fact]
    public void ExitToTitle_WhenApplyThrowsUnexpectedException_ShouldStillTransitionToTitle()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var graphics = AttachGraphicsManager(stage, new GraphicsSettings
            {
                Width = 1280,
                Height = 720,
                IsFullscreen = false,
                VSync = false
            });
            graphics.Setup(g => g.ApplySettings(It.IsAny<GraphicsSettings>()))
                .Throws(new Exception("swap chain failure"));
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 2); // Exit
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            var exception = Record.Exception(() =>
                ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"));

            Assert.Null(exception);
            graphics.Verify(g => g.ApplySettings(It.IsAny<GraphicsSettings>()), Times.Once);
            stageManager.Verify(
                m => m.ChangeStage(StageType.Title, It.Is<IStageTransition>(t => t is CrossfadeTransition)),
                Times.Once);
        }
    }

    [Fact]
    public void ExitToTitle_WithoutGraphicsManager_ShouldNotThrow()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 2); // Exit
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                m => m.ChangeStage(StageType.Title, It.Is<IStageTransition>(t => t is CrossfadeTransition)),
                Times.Once);
        }
    }

    [Fact]
    public void OpeningDrumKeyMapping_ShouldNotApplyScreenSettings()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var graphics = AttachGraphicsManager(stage, new GraphicsSettings
            {
                Width = 1280,
                Height = 720,
                IsFullscreen = false,
                VSync = false
            });
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            SelectItemForEditing(stage, "Drum Key Mapping");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            stageManager.Verify(
                m => m.ChangeStage(StageType.DrumConfig, It.IsAny<IStageTransition>()),
                Times.Once);
            graphics.Verify(g => g.ApplySettings(It.IsAny<GraphicsSettings>()), Times.Never);
        }
    }

    [Fact]
    public void InputDuringExitFade_ShouldNotChangeAppliedOrSavedSettings()
    {
        // Exit applies the pending screen settings once during ExitToTitle; the 0.3s exit
        // crossfade keeps Config updating, and Enters fed during the fade must not flip a
        // value that OnDeactivate would then save (diverging the saved config from what was
        // applied). The exit leaves focus on the System menu with VSync Wait selected, so an
        // UNGUARDED menu Enter moves focus to the item list and a second Enter toggles
        // VSyncWait — both observable. Reached through the REAL exit path (Esc on the menu
        // -> ExitToTitle -> StageManager.ChangeStage -> OnTransitionOut), like
        // FadeOut_ShouldIgnoreInput.
        // Isolated SQLite store: the exit's FlushPendingSaveSafely writes config.db
        // HERE and the closing assertions reload the SAVED VSyncWait back out of it.
        // LoadConfig CLEARS SongRoots before normalizing, so presetting roots cannot
        // keep first-create inside the temp root: normalization would fall back to
        // the managed default under the REAL app-data root and create <appdata>/DTXFiles.
        // Scope the app-data override instead (same seam as
        // OnDeactivate_ShouldFlushDirtyConfigToDisk / ConfigManagerSqlitePersistenceTests)
        // so SystemSkinRoot and the managed songs root land in the tracked temp root.
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-config-stage-fade-" + Guid.NewGuid().ToString("N"));
        TestTempArtifactTracker.RegisterDirectory(root);
        Directory.CreateDirectory(root);
        var previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
        Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", root);
        ConfigManager configManager;
        try
        {
            configManager = new ConfigManager(Path.Combine(root, "config.db"));
            configManager.LoadConfig(); // first-create persists defaults (VSyncWait=true)
        }
        finally
        {
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", previousAppDataRoot);
        }
        configManager.Set(ConfigSettings.VSyncWait, false); // real edit path: marks the deferred save the exit must flush
        var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var stage = new LifecycleConfigStage(game);
        var graphics = new Mock<IGraphicsManager>();
        graphics.SetupGet(g => g.Settings).Returns(new GraphicsSettings
        {
            Width = 1280,
            Height = 720,
            IsFullscreen = false,
            VSync = false
        });
        var appliedSettings = new List<GraphicsSettings>();
        graphics.Setup(g => g.ApplySettings(It.IsAny<GraphicsSettings>()))
            .Returns(true)
            .Callback<GraphicsSettings>(s => appliedSettings.Add(s));
        ReflectionHelpers.SetPrivateField(game, "_graphicsManager", graphics.Object);
        using (inputManager)
        using (var stageManager = new StageManager(game))
        {
            var titleStage = new NoOpStage(StageType.Title);
            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(
                stageManager, "_stages");
            Assert.NotNull(stages);
            stages![StageType.Config] = stage;
            stages[StageType.Title] = titleStage;
            stage.StageManager = stageManager;
            titleStage.StageManager = stageManager;

            stageManager.ChangeStage(StageType.Config, new InstantTransition());
            Assert.Same(stage, stageManager.CurrentStage);
            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);

            // Select VSync Wait on the item side, go back to the menu, then exit. The exit
            // applies the screen settings ONCE and saves VSyncWait as-is.
            SelectItemForEditing(stage, "VSync Wait");
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));

            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(stageManager.IsTransitioning);
            Assert.Equal(StagePhase.FadeOut, stage.CurrentPhase);
            Assert.False(configManager.Config.VSyncWait);
            graphics.Verify(g => g.ApplySettings(It.IsAny<GraphicsSettings>()), Times.Once);

            // Two Enters during the exit fade: unguarded, the first moves focus to the item
            // list (System has items, VSync Wait selected) and the second toggles VSyncWait.
            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            // The guard drops both Enters: focus stayed on the menu, VSyncWait untouched.
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            Assert.False(configManager.Config.VSyncWait);

            // Headless lifecycle: null the fake graphics stand-ins so OnDeactivate's dispose
            // path is a no-op (mirrors the persisted-metronome test and DrumConfigStage).
            ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", null);
            ReflectionHelpers.SetPrivateField(stage, "_whitePixel", null);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");

            // Exactly one apply happened, and what was PERSISTED equals what was
            // applied: reload the saved setting from the isolated store instead of
            // trusting the in-memory config.
            graphics.Verify(g => g.ApplySettings(It.Is<GraphicsSettings>(s => !s.VSync)), Times.Once);
            var applied = Assert.Single(appliedSettings);
            var reloaded = new ConfigManager(Path.Combine(root, "config.db"));
            reloaded.LoadConfig();
            Assert.Equal(applied.VSync, reloaded.Config.VSyncWait);
        }
    }

    [Fact]
    public void AltEnter_WithPendingResolutionAndVSync_ShouldKeepEditsAndApplyAllOnExit()
    {
        // Config owns Alt+Enter while active: the chord flips FullScreen through the typed
        // setter (deferred like the Fullscreen item) and is consumed, so it must not start
        // editing the focused item. ExitToTitle then applies fullscreen together with any
        // pending resolution/VSync edits in one ApplySettings call.
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.VSyncWait = false; // flipped back on below
            InitializeStageMenu(stage, includePanels: false);
            var graphics = AttachGraphicsManager(stage, new GraphicsSettings
            {
                Width = 1280,
                Height = 720,
                IsFullscreen = false,
                VSync = false
            });
            graphics.Setup(g => g.ApplySettings(It.IsAny<GraphicsSettings>())).Returns(true);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;

            // Set Screen Resolution to 1920x1080 through the NX edit mode.
            SelectItemForEditing(stage, "Screen Resolution");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // enter edit mode
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // step to 1920x1080
            Assert.Equal(1920, configManager.Config.ScreenWidth);
            Assert.Equal(1080, configManager.Config.ScreenHeight);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput"); // commit

            // Flip VSync Wait (bool items toggle on Activate).
            SelectItemForEditing(stage, "VSync Wait");
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.True(configManager.Config.VSyncWait);

            // Focus the Input Adjust item, then feed Alt+Enter through OnUpdate (the chord
            // lives after the merge/FadeOut guard, before the panel branch).
            SelectItemForEditing(stage, "Input Adjust");
            Assert.True(inputManager.InjectButton("Key.LeftAlt", isPressed: true));
            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            // The chord is deferred like the Fullscreen item: nothing applies while Config
            // is active — the display pass happens once, on exit.
            graphics.Verify(
                g => g.ApplySettings(It.IsAny<GraphicsSettings>()),
                Times.Never);

            Assert.True(configManager.Config.FullScreen);
            Assert.Equal(1920, configManager.Config.ScreenWidth);
            Assert.Equal(1080, configManager.Config.ScreenHeight);
            Assert.True(configManager.Config.VSyncWait);
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue")); // Enter consumed

            // Exit: Esc to the menu, then Esc exits; all three edits apply in one call.
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            graphics.Verify(
                g => g.ApplySettings(It.Is<GraphicsSettings>(s =>
                    s.Width == 1920 && s.Height == 1080 && s.IsFullscreen && s.VSync)),
                Times.Once);
            graphics.Verify(
                g => g.ApplySettings(It.IsAny<GraphicsSettings>()),
                Times.Once);
            stageManager.Verify(
                m => m.ChangeStage(StageType.Title, It.IsAny<IStageTransition>()),
                Times.Once);
        }
    }

    [Fact]
    public void MenuMoveDown_ShouldWrapAcrossCategories()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 2); // Exit (last)
            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(0, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));
        }
    }

    [Fact]
    public void DrawCategoryMenu_ShouldHighlightCurrentCategory()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 1);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawCategoryMenu", spriteBatch);

            Assert.Contains(stage.RectangleDrawCalls, c => c.Rectangle == ConfigUILayout.MenuCursorRect(1));
        }
    }

    [Fact]
    public void DrawItemList_WhenFocusOnItems_ShouldDrawFixedItemCursor()
    {
        // The cursor is locked to the focus row (items scroll under it), so it always renders at
        // the fixed ItemCursorRect regardless of which item is selected.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            categories![0].SelectedIndex = 2;

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            Assert.Contains(stage.RectangleDrawCalls, c => c.Rectangle == ConfigUILayout.ItemCursorRect);
        }
    }

    [Fact]
    public void DrawItemList_ShouldWrapTheListInASingleClipRegion()
    {
        // Rows near the top/bottom of the scroll extend past the board edges (IsRowVisible only
        // requires the box to intersect the header→footer band), so the list must be drawn inside
        // one balanced clip region that confines the overflow to the inner board.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            Assert.Equal(1, stage.BeginItemClipCount);
            Assert.Equal(1, stage.EndItemClipCount);
        }
    }

    [Fact]
    public void DrawItemList_ShouldClipToTheItemColumnEnvelope()
    {
        // Regression guard for the "no spill past the item column" invariant: the scissor rect
        // applied during the item-list clip must be the item column envelope (item box plus the
        // selection cursor's left overhang) within the board's vertical band — wide enough for
        // every intended row/cursor pixel, narrow enough that item ink can never reach the
        // menu, divider or help columns. A future change to the clip rect (or to the envelope
        // it derives from) would otherwise pass silently with green tests.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            Assert.NotNull(stage.LastAppliedScissorRectangle);
            Assert.Equal(ConfigUILayout.ItemListClipRect, stage.LastAppliedScissorRectangle!.Value);
        }
    }

    [Fact]
    public void ItemClipRasterizer_ShouldEnableScissorTest()
    {
        // Regression guard for the scissor-test invariant: the rasterizer used for the clipped
        // item-list batch must have ScissorTestEnable = true, otherwise the clip rect has no
        // effect and rows spill past the board. CullMode.None keeps SpriteBatch quads visible
        // regardless of winding.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var rasterizer = stage.GetItemClipRasterizerForTest();

            Assert.True(rasterizer.ScissorTestEnable);
            Assert.Equal(CullMode.None, rasterizer.CullMode);
        }
    }

    [Fact]
    public void DrawItemList_WhenFocusOnMenu_ShouldNotDrawItemCursor()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            Assert.DoesNotContain(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.ItemCursorRect);
        }
    }

    // ---- End of new NX master-detail behavior tests ----

    // ---- Coverage gaps flagged in code review ----

    [Fact]
    public void SelectedIndex_ShouldBeRememberedAcrossCategorySwitches()
    {
        // Spec-required: the item selection within each category must persist when the player
        // navigates away and returns. Each ConfigCategory owns its own SelectedIndex which is
        // never reset on focus/category changes.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");

            // Enter System items, move selection down twice (index 0 -> 2).
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);
            categories![0].MoveSelectionDown();
            categories[0].MoveSelectionDown();
            Assert.Equal(2, categories[0].SelectedIndex);

            // Switch focus back to menu, move to Drums category.
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 1);

            // Navigate back to System category.
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);

            // The System category must still remember index 2.
            Assert.Equal(2, categories[0].SelectedIndex);
        }
    }

    [Fact]
    public void MenuMoveRightOnSettingsCategory_ShouldMoveFocusToItems()
    {
        // HandleMenuInput accepts both Activate and MoveRight to enter the item list.
        // Activate is covered above; this verifies the MoveRight path.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0); // System
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Right), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
        }
    }

    [Fact]
    public void MenuMoveUp_ShouldWrapAcrossCategories()
    {
        // MoveDown wrap is covered above; this verifies MoveUp wraps from first to last.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0); // System (first)
            SetKeyboardStates(stage, new KeyboardState(Keys.Up), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(2, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));
        }
    }

    [Fact]
    public void DrawItemBar_WhenTextureMissing_ShouldFallbackToPanelFill()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemBar", spriteBatch);

            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.ItemBarRect && c.Color == new Color(28, 32, 54, 220));
        }
    }

    // ---- TryLoadTexture regression: the 1×1 white-fallback must be treated as "missing" ----
    // ResourceManager.LoadTexture never throws for an absent file — it returns a 1×1 white
    // fallback (see ResourceManager.CreateFallbackTexture). The old TryLoadTexture only caught
    // exceptions, so it returned that 1×1 texture, every draw took its texture branch, and a
    // single white texel was stretched across every panel (white-box rendering). The fix rejects
    // Width/Height <= 1 and disposes the throwaway fallback so it isn't leaked, then returns
    // null so the documented fallback fills engage. Disposing (rather than RemoveReference) is
    // required because the 1×1 object is an UNCACHED ManagedTexture and ManagedTexture.
    // RemoveReference deliberately does not auto-dispose at zero refs — so RemoveReference would
    // leak one GPU texture per missing asset on every Config re-entry / skin switch.

    [Fact]
    public void TryLoadTexture_WhenResourceManagerReturns1x1Fallback_ShouldReturnNullAndDisposeFallback()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            stage.InitializeDrawingState();

            var fallbackTexture = new Mock<ITexture>();
            fallbackTexture.SetupGet(t => t.Width).Returns(1);
            fallbackTexture.SetupGet(t => t.Height).Returns(1);

            var mockResources = new Mock<IResourceManager>();
            var fallbackResult = fallbackTexture.Object;
            mockResources.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out fallbackResult)).Returns(false);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", mockResources.Object);

            var result = ReflectionHelpers.InvokePrivateMethod<ITexture>(stage, "TryLoadTexture", TexturePath.ConfigBackground);

            Assert.Null(result);
            // The uncached 1×1 fallback must be disposed so the GPU texture isn't
            // leaked (RemoveReference does not auto-dispose ManagedTextures).
            fallbackTexture.Verify(t => t.Dispose(), Times.Once);
        }
    }

    [Fact]
    public void TryLoadTexture_WhenAssetIsValid_ShouldReturnTextureWithoutReleasing()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            stage.InitializeDrawingState();

            var realTexture = new Mock<ITexture>();
            realTexture.SetupGet(t => t.Width).Returns(256);
            realTexture.SetupGet(t => t.Height).Returns(128);

            var mockResources = new Mock<IResourceManager>();
            var realResult = realTexture.Object;
            mockResources.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out realResult)).Returns(true);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", mockResources.Object);

            var result = ReflectionHelpers.InvokePrivateMethod<ITexture>(stage, "TryLoadTexture", TexturePath.ConfigBackground);

            Assert.Same(realTexture.Object, result);
            realTexture.Verify(t => t.RemoveReference(), Times.Never);
        }
    }

    [Fact]
    public void TryLoadTexture_WhenLoadTextureThrows_ShouldReturnNull()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            stage.InitializeDrawingState();

            var mockResources = new Mock<IResourceManager>();
            mockResources.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny))
                .Throws(new InvalidOperationException("boom"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", mockResources.Object);

            var result = ReflectionHelpers.InvokePrivateMethod<ITexture>(stage, "TryLoadTexture", TexturePath.ConfigBackground);

            Assert.Null(result);
        }
    }

    // ---- GetItemValueText: value-column extraction (private static, reached via reflection) ----

    [Fact]
    public void GetItemValueText_ForValueItem_ShouldStripNamePrefix()
    {
        var item = new DropdownConfigItem("Volume", () => "75", new[] { "75", "100" }, _ => { });

        Assert.Equal("75", InvokeGetItemValueText(item));
    }

    [Fact]
    public void GetItemValueText_ForReadOnlyItem_ShouldStripNamePrefix()
    {
        var item = new ReadOnlyConfigItem("DTX Folder", () => "/songs");

        Assert.Equal("/songs", InvokeGetItemValueText(item));
    }

    [Fact]
    public void GetItemValueText_ForNavigationItem_ShouldReturnArrowIndicator()
    {
        var item = new NavigationConfigItem("Drum Mapping", () => { });

        Assert.Equal(">", InvokeGetItemValueText(item));
    }

#if DEBUG
    [Fact]
    public void GetItemValueText_WhenDisplayTextDoesNotStartWithPrefix_ShouldFailDebugAssertion()
    {
        // A future item type whose GetDisplayText omits the "{Name}: " prefix is a bug.
        // GetItemValueText fires a Debug.Assert so the mismatch is caught at development
        // time. The throwing trace listener converts the assertion into an exception so it
        // surfaces as a test failure instead of a modal dialog that hangs the run.
        // InvokeGetItemValueText uses reflection, so the assertion exception is wrapped in a
        // TargetInvocationException — unwrap and assert the inner exception type.
        var item = new Mock<IConfigItem>();
        item.SetupGet(i => i.Name).Returns("X");
        item.Setup(i => i.GetDisplayText()).Returns("no prefix here");

        using (ThrowingTraceListener.Install())
        {
            var wrapped = Assert.Throws<TargetInvocationException>(
                () => InvokeGetItemValueText(item.Object));
            Assert.IsType<DebugAssertFailedException>(wrapped.InnerException);
        }
    }
#else
    [Fact]
    public void GetItemValueText_WhenDisplayTextDoesNotStartWithPrefix_ShouldReturnEmpty()
    {
        // In release builds the Debug.Assert is compiled out, so the defensive empty-string
        // fallback is the only behavior.
        var item = new Mock<IConfigItem>();
        item.SetupGet(i => i.Name).Returns("X");
        item.Setup(i => i.GetDisplayText()).Returns("no prefix here");

        Assert.Equal(string.Empty, InvokeGetItemValueText(item.Object));
    }
#endif

    private static string InvokeGetItemValueText(IConfigItem item)
    {
        var method = typeof(ConfigStage).GetMethod("GetItemValueText",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return (string)method!.Invoke(null, new object[] { item })!;
    }

    [Fact]
    public void DrawItemList_ShouldDrawValuesAtTheValueColumn()
    {
        // Values left-align at the fixed value column (ItemListX + ItemValueOffsetX), which
        // sits on the itembox's value cell. A fixed-width mock font keeps the value short so
        // no truncation occurs and we can assert the exact left-aligned x.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(40f, 14f));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            var expectedValueX = ConfigUILayout.ItemListX + ConfigUILayout.ItemValueOffsetX;
            font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.Is<Vector2>(p => Math.Abs(p.X - expectedValueX) < 0.01f), It.IsAny<Color>()),
                Times.AtLeastOnce,
                "value text should be left-aligned at the value column on the value cell");
        }
    }

    [Fact]
    public void DrawItemList_WhenValueExceedsAvailableWidth_ShouldEllipsizeToFitTheValueColumn()
    {
        // A value wider than the value column's budget (ItemValueMaxWidth) must be ellipsized so it
        // stays inside the value cell on both the normal box and the narrower selected cursor.
        // The per-character mock font makes the overflow deterministic: 8px/char.
        var longPath = "/Users/testuser/Library/Application Support/DTXManiaCX/DTXFiles";
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.SetPrivateField(stage, "_categories", new List<ConfigCategory>
            {
                new("System", "Test category", new List<IConfigItem>
                {
                    new ReadOnlyConfigItem("Long Value", () => longPath)
                    {
                        Description = "Long value rendering test."
                    }
                })
            });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            const float charWidth = 8f;
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * charWidth, 14f));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            var draws = new List<(string Text, Vector2 Position)>();
            font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>((_, text, pos, _) => draws.Add((text, pos)));

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            // The long DTX path value must be ellipsized (ends with "...") and fit the value column.
            var pathDraw = draws.Single(d => d.Text.StartsWith("/Users/", StringComparison.Ordinal));
            Assert.EndsWith("...", pathDraw.Text);
            Assert.True(font.Object.MeasureString(pathDraw.Text).X <= ConfigUILayout.ItemValueMaxWidth + 0.01f,
                $"ellipsized value width must fit ItemValueMaxWidth ({ConfigUILayout.ItemValueMaxWidth})");

            // The value is left-aligned at the value column, well clear of the name column.
            var expectedValueX = ConfigUILayout.ItemListX + ConfigUILayout.ItemValueOffsetX;
            Assert.True(Math.Abs(pathDraw.Position.X - expectedValueX) < 0.01f,
                $"value drawn at x={pathDraw.Position.X}; expected the value column at x={expectedValueX}");
        }
    }

    [Fact]
    public void DrawItemList_WhenNameExceedsAvailableWidth_ShouldEllipsizeToFitTheNameColumn()
    {
        // A name wider than the name column's budget (ItemNameMaxWidth) must be ellipsized so it
        // stays left of the value column instead of colliding with the value text. The
        // per-character mock font makes the overflow deterministic: 8px/char.
        const string longName = "Random Select Sub-BOXes With An Extremely Long Label That Overflows";
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.SetPrivateField(stage, "_categories", new List<ConfigCategory>
            {
                new("System", "Test category", new List<IConfigItem>
                {
                    new ReadOnlyConfigItem(longName, () => "On")
                    {
                        Description = "Long name rendering test."
                    }
                })
            });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            const float charWidth = 8f;
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * charWidth, 14f));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            var draws = new List<(string Text, Vector2 Position)>();
            font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>((_, text, pos, _) => draws.Add((text, pos)));

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            // The long name must be ellipsized (ends with "...") and fit the name column.
            var nameDraw = draws.Single(d => d.Text.StartsWith("Random", StringComparison.Ordinal));
            Assert.EndsWith("...", nameDraw.Text);
            Assert.True(font.Object.MeasureString(nameDraw.Text).X <= ConfigUILayout.ItemNameMaxWidth + 0.01f,
                $"ellipsized name width must fit ItemNameMaxWidth ({ConfigUILayout.ItemNameMaxWidth})");

            // The name is left-aligned at the name column, clear of the value column.
            var expectedNameX = ConfigUILayout.ItemListX + ConfigUILayout.ItemNameOffsetX;
            Assert.True(Math.Abs(nameDraw.Position.X - expectedNameX) < 0.01f,
                $"name drawn at x={nameDraw.Position.X}; expected the name column at x={expectedNameX}");
        }
    }

    [Fact]
    public void DrawHeaderFooter_WhenTexturesMissing_ShouldFallbackToPanelFills()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawHeaderFooter", spriteBatch);

            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.HeaderRect && c.Color == new Color(28, 32, 54, 220));
            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.FooterRect && c.Color == new Color(28, 32, 54, 220));
        }
    }

    [Fact]
    public void DrawHeaderFooter_WhenThemedInstructionsFontCannotFitFooter_ShouldUseCompactSerifAtLegacyPosition()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var (themedFont, _) = RealMetricsBodyFont("NotoSerifJP-48");
            var (compactFont, _) = RealMetricsBodyFont("NotoSerifJP");
            var themedDraws = new List<(string Text, Vector2 Position)>();
            var compactDraws = new List<(string Text, Vector2 Position)>();
            themedFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => themedDraws.Add((text, pos)));
            compactFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => compactDraws.Add((text, pos)));
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", themedFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", compactFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawHeaderFooter", spriteBatch);

            Assert.DoesNotContain(themedDraws,
                d => d.Text == ConfigUILayout.InstructionsText);
            Assert.Contains(compactDraws,
                d => d.Text == ConfigUILayout.InstructionsText
                    && d.Position == ConfigUILayout.InstructionsPos);
        }
    }

    [Fact]
    public void DrawHeaderFooter_WhenThemedInstructionsFontCanFitFooter_ShouldKeepItInsideTheFooter()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var (themedFont, spriteFont) = RealMetricsBodyFont("Orbitron-18");
            var (compactFont, _) = RealMetricsBodyFont("NotoSerifJP");
            var themedDraws = new List<(string Text, Vector2 Position)>();
            var compactDraws = new List<(string Text, Vector2 Position)>();
            themedFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => themedDraws.Add((text, pos)));
            compactFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => compactDraws.Add((text, pos)));
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", themedFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", compactFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawHeaderFooter", spriteBatch);

            var instructionDraw = Assert.Single(themedDraws,
                d => d.Text == ConfigUILayout.InstructionsText);
            Assert.DoesNotContain(compactDraws,
                d => d.Text == ConfigUILayout.InstructionsText);
            Assert.True(instructionDraw.Position.Y < ConfigUILayout.InstructionsPos.Y,
                "Orbitron-18 must shift up from the legacy baseline instead of clipping its descenders");

            var glyphs = spriteFont.GetGlyphs();
            var instructionGlyphs = ConfigUILayout.InstructionsText
                .Where(c => !char.IsWhiteSpace(c))
                .Select(c => glyphs[c])
                .ToList();
            var inkTop = instructionGlyphs.Min(g => g.Cropping.Y);
            var inkBottom = instructionGlyphs.Max(g => g.Cropping.Y + g.BoundsInTexture.Height);
            Assert.True(instructionDraw.Position.Y + inkTop >= ConfigUILayout.FooterRect.Top,
                "themed instruction ink escapes the footer top");
            Assert.True(instructionDraw.Position.Y + inkBottom <= ConfigUILayout.FooterRect.Bottom,
                "themed instruction ink escapes the footer bottom");
            Assert.True(instructionDraw.Position.X
                    + themedFont.Object.MeasureString(ConfigUILayout.InstructionsText).X
                    <= ConfigUILayout.FooterRect.Right,
                "themed instruction width escapes the footer");
        }
    }

    [Fact]
    public void DrawHeaderFooter_ShouldSwitchHintWhileEditing()
    {
        // HPA-1120: while a value is being edited the footer instructions switch to the
        // edit hint (same draw path, same fit logic); otherwise the standard hint draws.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var (themedFont, _) = RealMetricsBodyFont("NotoSerifJP-48");
            var (compactFont, _) = RealMetricsBodyFont("NotoSerifJP");
            var themedDraws = new List<(string Text, Vector2 Position)>();
            var compactDraws = new List<(string Text, Vector2 Position)>();
            themedFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => themedDraws.Add((text, pos)));
            compactFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => compactDraws.Add((text, pos)));
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", themedFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", compactFont.Object);

            ReflectionHelpers.SetPrivateField(stage, "_editingValue", true);
            ReflectionHelpers.InvokePrivateMethod(stage, "DrawHeaderFooter", spriteBatch);

            Assert.Single(compactDraws, d => d.Text == ConfigUILayout.EditInstructionsText);
            Assert.DoesNotContain(compactDraws, d => d.Text == ConfigUILayout.InstructionsText);
            Assert.DoesNotContain(themedDraws, d => d.Text == ConfigUILayout.EditInstructionsText);

            compactDraws.Clear();
            themedDraws.Clear();
            ReflectionHelpers.SetPrivateField(stage, "_editingValue", false);
            ReflectionHelpers.InvokePrivateMethod(stage, "DrawHeaderFooter", spriteBatch);

            Assert.Single(compactDraws, d => d.Text == ConfigUILayout.InstructionsText);
            Assert.DoesNotContain(compactDraws, d => d.Text == ConfigUILayout.EditInstructionsText);
        }
    }

    [Fact]
    public void DrawItemList_WhenItemBoxTexturesMissing_ShouldFallbackToItemBoxFill()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0); // System has 7 items

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            // Every item row should get a fallback fill when its box texture is unavailable.
            // Item 0 (Screen Resolution) uses the normal box at the settled focus row.
            var row0Rect = ConfigUILayout.ItemBoxRect(
                ConfigUILayout.RowTopY(0, 0.0), ConfigUILayout.ItemBoxNormalWidth);
            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == row0Rect && c.Color == new Color(34, 40, 68, 200));
        }
    }

    [Fact]
    public void DrawItemList_WhileEditing_ShouldDrawEditFrameAndArrowsInHighlightColour()
    {
        // HPA-1120: while the selected row is in value edit mode, the only SelectedNameText
        // (255,238,120) FILLED rects are the edit frame (the four BorderRects of the box
        // around the value) plus both triangle row sets — and the value text itself is
        // drawn in that highlight colour at the value position.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            SelectItemForEditing(stage, "Lane Display"); // Drums category, SelectedIndex = 1
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 1.0);
            ReflectionHelpers.SetPrivateField(stage, "_editingValue", true);
            var (font, _) = RealMetricsBodyFont("NotoSerifJP");
            var drawnTexts = new List<(string Text, Vector2 Pos, Color Color)>();
            font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, color) => drawnTexts.Add((text, pos, color)));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            var yellow = new Color(255, 238, 120);
            var fill = Assert.Single(stage.RectangleDrawCalls,
                c => c.Color == new Color(8, 10, 22, 230));
            var box = fill.Rectangle;
            var (frameTop, frameBottom, frameLeft, frameRight) =
                DTXMania.Game.Lib.UI.ChamferedBox.BorderRects(box, ConfigUILayout.ValueEditBorder);
            var expected = new List<Rectangle> { frameTop, frameBottom, frameLeft, frameRight };
            expected.AddRange(ConfigUILayout.ArrowRowRects(box, up: true));
            expected.AddRange(ConfigUILayout.ArrowRowRects(box, up: false));
            var actual = stage.RectangleDrawCalls
                .Where(c => c.Color == yellow)
                .Select(c => c.Rectangle)
                .OrderBy(r => r.Y).ThenBy(r => r.X).ThenBy(r => r.Width)
                .ToList();
            Assert.Equal(
                expected.OrderBy(r => r.Y).ThenBy(r => r.X).ThenBy(r => r.Width).ToList(),
                actual);

            var valuePos = ConfigUILayout.ItemValuePos(ConfigUILayout.RowTopY(1, 1.0));
            Assert.Contains(drawnTexts, d => d.Pos == valuePos && d.Color == yellow);
        }
    }

    [Theory]
    [InlineData(27f)]   // bundled NotoSerifJP line height: arrows still fit
    [InlineData(40f)]
    [InlineData(48f)]
    public void DrawItemList_WhileEditing_WithTallValueFont_ShouldKeepDecorationsInsideCursor(float textHeight)
    {
        // Ruling R4′: Config supports custom body/bold fonts; a tall value font grows the
        // measured edit box (and its lower arrow) past the selection cursor. Every yellow
        // decoration rectangle and the dark fill must stay inside ItemCursorRect, and the
        // triangles must be drawn only while both fit (the footer hint still names HT/LT).
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            SelectItemForEditing(stage, "Lane Display"); // Drums category, SelectedIndex = 1
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 1.0);
            ReflectionHelpers.SetPrivateField(stage, "_editingValue", true);
            var font = new Mock<IFont>();
            font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns(new Vector2(100f, textHeight));
            var drawnTexts = new List<(string Text, Vector2 Pos, Color Color)>();
            font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, color) => drawnTexts.Add((text, pos, color)));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            var yellow = new Color(255, 238, 120);
            var fill = Assert.Single(stage.RectangleDrawCalls,
                c => c.Color == new Color(8, 10, 22, 230));
            Assert.True(ConfigUILayout.ItemCursorRect.Contains(fill.Rectangle),
                $"edit box fill {fill.Rectangle} escapes the selection cursor {ConfigUILayout.ItemCursorRect}");

            // The exact drawn set: the four clamped-box border rects, plus both triangle
            // row sets only when the shared fit decision says they fit.
            var box = fill.Rectangle;
            var (frameTop, frameBottom, frameLeft, frameRight) =
                DTXMania.Game.Lib.UI.ChamferedBox.BorderRects(box, ConfigUILayout.ValueEditBorder);
            var expected = new List<Rectangle> { frameTop, frameBottom, frameLeft, frameRight };
            if (ConfigUILayout.ValueEditArrowsFit(box))
            {
                expected.AddRange(ConfigUILayout.ArrowRowRects(box, up: true));
                expected.AddRange(ConfigUILayout.ArrowRowRects(box, up: false));
            }

            var actual = stage.RectangleDrawCalls
                .Where(c => c.Color == yellow)
                .Select(c => c.Rectangle)
                .OrderBy(r => r.Y).ThenBy(r => r.X).ThenBy(r => r.Width)
                .ToList();
            Assert.Equal(
                expected.OrderBy(r => r.Y).ThenBy(r => r.X).ThenBy(r => r.Width).ToList(),
                actual);
            Assert.All(actual, r => Assert.True(
                ConfigUILayout.ItemCursorRect.Contains(r),
                $"SelectedNameText rectangle {r} escapes the selection cursor {ConfigUILayout.ItemCursorRect}"));
            Assert.Equal(ConfigUILayout.ValueEditArrowsFit(box),
                actual.Intersect(ConfigUILayout.ArrowRowRects(box, up: true)).Any());

            var valuePos = ConfigUILayout.ItemValuePos(ConfigUILayout.RowTopY(1, 1.0));
            Assert.Contains(drawnTexts, d => d.Pos == valuePos && d.Color == yellow);
        }
    }

    [Fact]
    public void DrawItemList_WhenNotEditing_ShouldNotDrawEditFrame()
    {
        // Outside value edit mode no edit box is drawn: no dark fill and no
        // SelectedNameText (255,238,120) filled rectangles at all.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            SelectItemForEditing(stage, "Lane Display");
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 1.0);
            ReflectionHelpers.SetPrivateField(stage, "_editingValue", false);
            var (font, _) = RealMetricsBodyFont("NotoSerifJP");
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            Assert.DoesNotContain(stage.RectangleDrawCalls,
                c => c.Color == new Color(255, 238, 120));
            Assert.DoesNotContain(stage.RectangleDrawCalls,
                c => c.Color == new Color(8, 10, 22, 230));
        }
    }

    [Fact]
    public void DrawCategoryMenu_WhenPanelTextureMissing_ShouldFallbackToPanelFill()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 1);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawCategoryMenu", spriteBatch);

            // Menu panel fallback fill plus the cursor fallback fill.
            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.MenuPanelRect && c.Color == new Color(28, 32, 54, 220));
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenTextureMissing_ShouldFallbackToPanelFill()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            // Panel only renders on item focus (matches NX); menu focus draws nothing.
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.DescriptionPanelRect && c.Color == new Color(28, 32, 54, 220));
        }
    }

    // ---- Integration flow + defensive-guard tests (code review follow-up) ----

    [Fact]
    public void HandleInput_FullMenuItemsEditBackExitFlow_ShouldTransitionThroughAllFocusStates()
    {
        // Integration-style: drives the complete focus-state machine end-to-end through HandleInput
        // (Menu -> enter Items -> edit a toggle -> Back to Menu -> navigate to Exit -> activate Exit).
        // Each step asserts the state carried over from the previous one, catching interaction
        // bugs that the per-transition unit tests above can miss in isolation.
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: true);
            var stageManager = new Moq.Mock<IStageManager>();
            stage.StageManager = stageManager.Object;

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var fullscreenBefore = configManager.Config.FullScreen;

            // Start: System category, focus on menu.
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);

            // 1. Menu: Activate -> enter System items (SelectedIndex starts at 0).
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.False(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));

            // 2. Items: MoveDown -> select Fullscreen (index 1).
            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(1, categories![0].SelectedIndex);

            // 3. Items: Activate -> toggle Fullscreen via the typed setter.
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.NotEqual(fullscreenBefore, configManager.Config.FullScreen);

            // 4. Items: Back -> return focus to menu WITHOUT leaving the stage.
            SetKeyboardStates(stage, new KeyboardState(Keys.Escape), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_focusOnMenu"));
            stageManager.Verify(m => m.ChangeStage(
                Moq.It.IsAny<StageType>(), Moq.It.IsAny<IStageTransition>()), Moq.Times.Never);

            // 5. Menu: MoveDown -> Drums.
            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(1, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));

            // 6. Menu: MoveDown -> Exit.
            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(2, ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex"));

            // 7. Menu: Activate on Exit (no items) -> flush + transition to Title.
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
            stageManager.Verify(m => m.ChangeStage(
                StageType.Title, Moq.It.Is<IStageTransition>(t => t is CrossfadeTransition)), Moq.Times.Once);
        }
    }

    [Fact]
    public void HandleInput_WithEmptyCategories_ShouldNotThrowInEitherFocusState()
    {
        // Defensive guard: SetupConfigItems always populates _categories, but if that invariant
        // ever breaks the modular-arithmetic (% Count) and index access in the handlers would
        // throw DivideByZero/ArgumentOutOfRange. The HandleInput guard must swallow both.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            SetupRuntimeSystemBindings(inputManager, new Dictionary<Keys, InputCommandType>
            {
                [Keys.Down] = InputCommandType.MoveDown,
                [Keys.Enter] = InputCommandType.Activate,
                [Keys.Escape] = InputCommandType.Back
            });
            ReflectionHelpers.SetPrivateField(stage, "_categories", new List<ConfigCategory>());

            // Menu focus: would hit % _categories.Count == 0 (DivideByZero) without the guard.
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);
            SetKeyboardStates(stage, new KeyboardState(Keys.Down), new KeyboardState());
            Assert.Null(Record.Exception(() =>
                ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput")));

            // Item focus: would hit _categories[_currentCategoryIndex] (ArgumentOutOfRange).
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);
            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
            Assert.Null(Record.Exception(() =>
                ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput")));
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WithEmptyDescription_ShouldStillRenderPanelBackground()
    {
        // The description panel is a fixed UI region; its background must render even when the
        // selected item's description is empty, so the layout never shows a surprise blank gap.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var emptyDescItem = new ReadOnlyConfigItem("X", () => "v") { Description = "" };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { emptyDescItem });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false); // item desc path (empty)

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Contains(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.DescriptionPanelRect && c.Color == new Color(28, 32, 54, 220));
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenFocusOnMenu_ShouldNotDrawPanel()
    {
        // NX only shows the description panel while focus is on the item list, not while browsing
        // the category menu (CStageConfig.cs:260). On menu focus nothing is drawn — no panel
        // background and no text — so the entry view stays clear and the panel never overlaps the
        // item boxes.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            var mockFont = new Moq.Mock<IFont>();
            mockFont.Setup(f => f.MeasureString(Moq.It.IsAny<string>())).Returns(new Vector2(1, 1));
            ReflectionHelpers.SetPrivateField(stage, "_font", mockFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", mockFont.Object);

            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0); // System
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.DoesNotContain(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.DescriptionPanelRect);
            mockFont.Verify(
                f => f.DrawString(Moq.It.IsAny<SpriteBatch>(), Moq.It.IsAny<string>(),
                    Moq.It.IsAny<Vector2>(), Moq.It.IsAny<Color>()),
                Moq.Times.Never);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenFocusOnItems_ShouldDrawSelectedItemDescription()
    {
        // Spec requirement: while focus = Items, the description panel shows the focused
        // item's Description (not the category's). Paired with the Menu-focus test above
        // to prove the focus-driven text switch.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            categories![0].SelectedIndex = 0; // Screen Resolution
            var mockFont = new Moq.Mock<IFont>();
            mockFont.Setup(f => f.MeasureString(Moq.It.IsAny<string>())).Returns(new Vector2(1, 1));
            ReflectionHelpers.SetPrivateField(stage, "_font", mockFont.Object);

            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0); // System
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var expected = categories[0].SelectedItem!.Description;
            mockFont.Verify(
                f => f.DrawString(Moq.It.IsAny<SpriteBatch>(), expected,
                    Moq.It.IsAny<Vector2>(), Moq.It.IsAny<Color>()),
                Moq.Times.Once);
        }
    }

    [Fact]
    public void UpdateItemScroll_EmptyCategories_ShouldEarlyReturnAndLeaveScrollUnchanged()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            // No SetupConfigItems: leave _categories empty so the guard returns immediately.
            ReflectionHelpers.SetPrivateField(stage, "_categories", new List<ConfigCategory>());
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 5.0);

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateItemScroll", 0.016);

            Assert.Equal(5.0, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"));
        }
    }

    [Fact]
    public void UpdateItemScroll_LargeDelta_ShouldSnapToTarget()
    {
        // A wrap/multi-row jump (|delta| > 1.5) snaps instead of scrolling the whole list.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            categories[0].SelectedIndex = categories[0].Items.Count - 1; // a far row
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 0.0);

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateItemScroll", 0.016);

            Assert.Equal((double)categories[0].SelectedIndex,
                ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"));
        }
    }

    [Fact]
    public void UpdateItemScroll_SmallDelta_SmallDeltaTime_ShouldEasePartially()
    {
        // |delta| <= 1.5 eases: factor = min(1, dt*15). dt=0.04 -> factor=0.6, delta=1.0 ->
        // scroll advances by 0.6 and does NOT yet reach the target.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            categories[0].SelectedIndex = 1;
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 0.0);

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateItemScroll", 0.04);

            Assert.Equal(0.6, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"), precision: 6);
        }
    }

    [Fact]
    public void EnterEdit_WhileListStillEasing_ShouldSnapScrollToSelection()
    {
        // HPA-1120 ruling R1: with the list still easing toward the cursor row, Enter starts
        // value edit mode and snaps the scroll to the selection before any further
        // UpdateItemScroll, so the edit UI draws on the cursor instead of one ease-step off.
        // The draw half renders one frame through RenderSpyConfigStage and asserts the
        // edit box and its triangles sit inside ItemCursorRect on the snapped focus row.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 0.0);
            SelectItemForEditing(stage, "Lane Display"); // Drums category, SelectedIndex = 1 (editable dropdown)

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateItemScroll", 0.04);

            Assert.Equal(0.6, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"), precision: 6);

            SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");

            Assert.True(ReflectionHelpers.GetPrivateField<bool>(stage, "_editingValue"));
            Assert.Equal(1.0, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"));

            var spriteBatch = stage.InitializeDrawingState();
            var (font, _) = RealMetricsBodyFont("NotoSerifJP");
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            var fill = Assert.Single(stage.RectangleDrawCalls,
                c => c.Color == new Color(8, 10, 22, 230));
            var cursor = ConfigUILayout.ItemCursorRect;
            Assert.True(cursor.Contains(fill.Rectangle),
                "edit box must sit inside the selection cursor");
            Assert.True(cursor.Contains(ConfigUILayout.UpArrowRect(fill.Rectangle)),
                "up triangle must sit inside the selection cursor");
            Assert.True(cursor.Contains(ConfigUILayout.DownArrowRect(fill.Rectangle)),
                "down triangle must sit inside the selection cursor");
        }
    }

    [Fact]
    public void UpdateItemScroll_SmallDelta_LargeDeltaTime_ShouldReachAndSnapToTarget()
    {
        // dt=1.0 -> factor=min(1,15)=1.0, so the full delta is applied in one step, then the
        // sub-0.01 residual snaps to the exact target.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            categories[0].SelectedIndex = 1;
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 0.0);

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateItemScroll", 1.0);

            Assert.Equal(1.0, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"));
        }
    }

    [Fact]
    public void UpdateItemScroll_WithinSnapThreshold_ShouldClampToTarget()
    {
        // After the ease step the residual is < 0.01, so the value clamps to the exact target
        // rather than leaving a tiny fractional drift.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            categories[0].SelectedIndex = 1;
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 0.999);

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateItemScroll", 0.001);

            Assert.Equal(1.0, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"));
        }
    }

    [Fact]
    public void UpdateItemScroll_EmptyCategory_ShouldTargetZero()
    {
        // A category with no items (e.g. Exit) targets 0 regardless of SelectedIndex.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            var emptyCategory = categories.FirstOrDefault(c => !c.HasItems);
            Assert.NotNull(emptyCategory);
            var emptyIndex = categories.IndexOf(emptyCategory!);
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", emptyIndex);
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", 3.0);

            ReflectionHelpers.InvokePrivateMethod(stage, "UpdateItemScroll", 1.0);

            Assert.Equal(0.0, ReflectionHelpers.GetPrivateField<double>(stage, "_itemScroll"));
        }
    }

    // ---- Patch coverage: DrawCategoryMenu text loop, DrawItemList texture/scroll paths ----

    [Fact]
    public void DrawCategoryMenu_WithFonts_ShouldDrawSelectedCategoryLabelInSelectedColor()
    {
        // The text loop (lines after the null-font guard) centers each category label on the
        // menu panel and vertically within the cursor band. The selected category uses
        // SelectedMenuText; unselected uses LightText. This covers the font.MeasureString /
        // font.DrawString path that the null-font RenderSpy tests skip.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 1); // Drums (selected)

            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(60f, 16f));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawCategoryMenu", spriteBatch);

            // The selected category (Drums, index 1) is drawn with SelectedMenuText.
            var cursor = ConfigUILayout.MenuCursorRect(1);
            var expectedPos = new Vector2(
                ConfigUILayout.MenuLabelCenterX - 60f / 2f,
                cursor.Y + (ConfigUILayout.MenuCursorHeight - 16f) / 2f);
            font.Verify(
                f => f.DrawString(It.IsAny<SpriteBatch>(), "Drums",
                    It.Is<Vector2>(p => Math.Abs(p.X - expectedPos.X) < 0.01f && Math.Abs(p.Y - expectedPos.Y) < 0.01f),
                    It.Is<Color>(c => c == new Color(36, 24, 72))),
                Times.Once,
                "selected category label should be centered in the cursor band with SelectedMenuText");
        }
    }

    [Fact]
    public void DrawItemList_WithItemBoxTexture_ShouldDrawTextureInsteadOfFallback()
    {
        // When _itemBoxTexture has a valid Texture, the box pass draws it via spriteBatch.Draw
        // instead of the fallback fill. The RenderSpy's SpriteBatch is uninitialized so
        // spriteBatch.Draw throws; we catch that and verify the fallback fill was NOT called,
        // proving the texture-present branch was taken.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);

            var mockTexture = new Mock<ITexture>();
            mockTexture.SetupGet(t => t.Width).Returns(256);
            mockTexture.SetupGet(t => t.Height).Returns(32);
            mockTexture.SetupGet(t => t.Texture).Returns(CreateFakeTexture2D());
            ReflectionHelpers.SetPrivateField(stage, "_itemBoxTexture", mockTexture.Object);

            _ = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch));

            // The fallback fill must NOT be used for row 0 when the texture is present.
            var row0Rect = ConfigUILayout.ItemBoxRect(
                ConfigUILayout.RowTopY(0, 0.0), ConfigUILayout.ItemBoxNormalWidth);
            Assert.DoesNotContain(stage.RectangleDrawCalls,
                c => c.Rectangle == row0Rect && c.Color == new Color(34, 40, 68, 200));
        }
    }

    [Fact]
    public void DrawItemList_WithItemBoxCursorTexture_ShouldDrawTextureInsteadOfFallback()
    {
        // When _itemBoxCursorTexture has a valid Texture and focus is on items, the fixed cursor
        // draws the texture instead of the fallback fill. Same uninitialized-SpriteBatch approach
        // as the box-texture test above.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var mockTexture = new Mock<ITexture>();
            mockTexture.SetupGet(t => t.Width).Returns(256);
            mockTexture.SetupGet(t => t.Height).Returns(32);
            mockTexture.SetupGet(t => t.Texture).Returns(CreateFakeTexture2D());
            ReflectionHelpers.SetPrivateField(stage, "_itemBoxCursorTexture", mockTexture.Object);

            _ = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch));

            // The cursor fallback fill must NOT appear when the texture is present.
            Assert.DoesNotContain(stage.RectangleDrawCalls,
                c => c.Rectangle == ConfigUILayout.ItemCursorRect && c.Color == new Color(96, 96, 160, 180));
        }
    }

    [Fact]
    public void DrawItemList_WithScrolledList_ShouldSkipOffscreenRows()
    {
        // When _itemScroll is large (e.g. scrolled to the last item), early rows fall outside the
        // visible band and IsRowVisible returns false -> continue. This covers the skip branch in
        // both the box pass and the text pass. Mock fonts are set so the text pass is reached
        // (it early-returns when _font/_boldFont are null).
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            // Scroll to the last item so row 0 is well above the visible band.
            var lastIndex = categories[0].Items.Count - 1;
            categories[0].SelectedIndex = lastIndex;
            ReflectionHelpers.SetPrivateField(stage, "_itemScroll", (double)lastIndex);

            // Set mock fonts so the text pass is reached (not short-circuited by the null guard).
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(40f, 14f));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawItemList", spriteBatch);

            // Row 0's box rect (at the scrolled position) must not be drawn — it's offscreen.
            var row0TopY = ConfigUILayout.RowTopY(0, (double)lastIndex);
            var row0Rect = ConfigUILayout.ItemBoxRect(row0TopY, ConfigUILayout.ItemBoxNormalWidth);
            Assert.DoesNotContain(stage.RectangleDrawCalls, c => c.Rectangle == row0Rect);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WithBoldFont_ShouldDrawSelectedItemTitle()
    {
        // The title (selected item's name) is drawn on the white upper cell of the description
        // panel with DescriptionTitleText via _boldFont. This covers the boldFont.DrawString title
        // path that the null-boldFont tests skip.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!;
            categories![0].SelectedIndex = 0; // Screen Resolution
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var boldFont = new Mock<IFont>();
            boldFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(100f, 16f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", boldFont.Object);
            // _font must be non-null too so the body text path doesn't NRE.
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var expectedTitle = categories[0].SelectedItem!.Name;
            boldFont.Verify(
                f => f.DrawString(It.IsAny<SpriteBatch>(), expectedTitle,
                    ConfigUILayout.DescriptionTitlePos,
                    It.Is<Color>(c => c == new Color(24, 24, 32))),
                Times.Once,
                "title should be drawn with DescriptionTitleText via boldFont");
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenTitleExceedsWrapWidth_ShouldEllipsizeToFitPanel()
    {
        // A selected-item name wider than the help panel's text column must be ellipsized on
        // the title face so the title stays inside the panel instead of bleeding into the
        // item column. Per-character mock metrics (8px/char) make the overflow deterministic.
        const string longName =
            "Random Select Sub-BOXes With An Extremely Long Label That Overflows The Help Panel";
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem(longName, () => "v") { Description = "" };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 16f));
            var titleDraws = new List<(string Text, Vector2 Position)>();
            titleFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => titleDraws.Add((text, pos)));
            // Body fonts stay null so the serif bold face serves the title; empty
            // Description keeps the body path from drawing anything.
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            var bodyFont = new Mock<IFont>();
            bodyFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var titleDraw = Assert.Single(titleDraws);
            Assert.EndsWith("...", titleDraw.Text);
            Assert.True(titleFont.Object.MeasureString(titleDraw.Text).X
                <= ConfigUILayout.DescriptionWrapWidth + 0.01f,
                $"ellipsized title width must fit DescriptionWrapWidth ({ConfigUILayout.DescriptionWrapWidth})");
            Assert.Equal(ConfigUILayout.DescriptionTitlePos, titleDraw.Position);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenBodyWrapsPastPanel_ShouldCapLinesInsidePanel()
    {
        // A description that wraps past the panel's lower region must stop at
        // DescriptionMaxBodyLines; the final visible line carries an ellipsis and every drawn
        // line stays within the wrap width and the panel's vertical bounds.
        // Enough words to wrap well past any plausible line cap on the floor stride.
        var longDescription = string.Join(" ", Enumerable.Repeat("abcdefghij", 64));
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = longDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = new Mock<IFont>();
            bodyFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            // Serif pair only (body faces null): title lands on _boldFont, body on _font.
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var stride = ConfigUILayout.DescriptionBodyLineStride(bodyFont.Object);
            var lines = ConfigStage.WrapText(bodyFont.Object, longDescription,
                ConfigUILayout.DescriptionWrapWidth).ToList();
            var origins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, lines);
            Assert.Equal(origins.Count, bodyDraws.Count);
            for (int i = 0; i < bodyDraws.Count; i++)
            {
                var draw = bodyDraws[i];
                Assert.Equal(origins[i], draw.Position.Y, 3);
                Assert.True(draw.Position.Y + stride
                    <= ConfigUILayout.DescriptionPanelRect.Bottom,
                    $"body line {i} slot escapes the panel bottom");
                Assert.True(bodyFont.Object.MeasureString(draw.Text).X
                    <= ConfigUILayout.DescriptionWrapWidth + 0.01f,
                    $"body line {i} width escapes DescriptionWrapWidth");
            }
            Assert.EndsWith("...", bodyDraws[^1].Text);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenBodyFaceCannotCover_ShouldWrapAndDrawOnSerifFallback()
    {
        // A description holding characters the body face lacks must be measured, wrapped and
        // drawn entirely on the serif fallback — the same face for all three, per the
        // whole-string coverage contract.
        const string cjkDescription = "Adjust 設定 value here for the panel.";
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = cjkDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            // Body face covers ASCII only; the serif pair covers everything. The
            // ASCII face is deliberately narrower: measuring with it would fit the
            // whole 35-character description on one line (245px), while the serif
            // face wraps it (280px > 248px), so the test proves which face wrapped.
            var bodyFont = new Mock<IFont>();
            bodyFont.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
                .Returns<char>(c => c < 0x80);
            bodyFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 7f, 14f));
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", bodyFont.Object);
            var serifFont = new Mock<IFont>();
            serifFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            serifFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
            var serifDraws = new List<(string Text, Vector2 Position)>();
            serifFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => serifDraws.Add((text, pos)));
            ReflectionHelpers.SetPrivateField(stage, "_font", serifFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", serifFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            // The CJK-bearing description must never reach the body face below the title row.
            bodyFont.Verify(
                f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.Is<Vector2>(p => p.Y >= ConfigUILayout.DescriptionBodyPos.Y),
                    It.IsAny<Color>()),
                Times.Never,
                "body face must not draw text it cannot cover");
            // The serif fallback measures, wraps and draws both body lines.
            var serifBodyLines = serifDraws
                .Where(d => d.Position.Y >= ConfigUILayout.DescriptionBodyPos.Y)
                .Select(d => d.Text)
                .ToList();
            Assert.Equal(new[]
            {
                "Adjust 設定 value here for the",
                "panel."
            }, serifBodyLines);
            Assert.Contains(serifDraws,
                d => Math.Abs(d.Position.Y - ConfigUILayout.DescriptionBodyPos.Y) < 0.01f
                    && Math.Abs(d.Position.X - ConfigUILayout.DescriptionBodyPos.X) < 0.01f);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenBodyHasUnbrokenWord_ShouldClipLineToPanelWidth()
    {
        // A single token longer than the wrap width cannot be word-wrapped; the drawn
        // line must still be ellipsized to the panel's text column instead of bleeding
        // into the item column. Per-character mock metrics (8px/char) make the
        // overflow deterministic.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v")
            {
                Description = new string('x', 120) // 960px >> 248px wrap width
            };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = new Mock<IFont>();
            bodyFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var bodyDraw = Assert.Single(bodyDraws);
            Assert.Equal(ConfigUILayout.DescriptionBodyPos, bodyDraw.Position);
            Assert.EndsWith("...", bodyDraw.Text);
            Assert.True(bodyFont.Object.MeasureString(bodyDraw.Text).X
                <= ConfigUILayout.DescriptionWrapWidth + 0.01f,
                "unbroken word must be clipped to the help panel's text column");
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenBodyHasUnbrokenCjkRun_ShouldClipOnSerifFallback()
    {
        // A no-space CJK run bypasses the ASCII-only body face entirely: the serif
        // fallback measures, wraps and draws it, and the unbroken run is still
        // clipped to the panel's text column.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v")
            {
                Description = new string('界', 80) // no spaces, CJK-only
            };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            // Body face covers ASCII only; the serif pair covers everything.
            var bodyFont = new Mock<IFont>();
            bodyFont.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
                .Returns<char>(c => c < 0x80);
            bodyFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", bodyFont.Object);
            var serifFont = new Mock<IFont>();
            serifFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            serifFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
            var serifDraws = new List<(string Text, Vector2 Position)>();
            serifFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => serifDraws.Add((text, pos)));
            ReflectionHelpers.SetPrivateField(stage, "_font", serifFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", serifFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var bodyDraw = Assert.Single(serifDraws,
                d => d.Position.Y >= ConfigUILayout.DescriptionBodyPos.Y);
            Assert.Equal(ConfigUILayout.DescriptionBodyPos, bodyDraw.Position);
            Assert.EndsWith("...", bodyDraw.Text);
            Assert.True(serifFont.Object.MeasureString(bodyDraw.Text).X
                <= ConfigUILayout.DescriptionWrapWidth + 0.01f,
                "unbroken CJK run must be clipped to the help panel's text column");
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenLastVisibleLineOverflowsWidth_ShouldDrawSingleEllipsis()
    {
        // When the final visible line itself needs width truncation, the marker must
        // appear exactly once — TruncateToWidth's own "..." plus a caller-appended
        // marker would draw "......".
        // Layout under 8px/char metrics and the 248px wrap: 14 ten-char words fill
        // exactly 7 two-word lines; the 200-char token becomes visible line 8 alone,
        // and two trailing words force a 9th wrapped line (overflow).
        var words = Enumerable.Repeat("aaaaaaaaaa", 14)
            .Concat(new[] { new string('y', 200), "bbbbbbbbbb", "cccccccccc" });
        var longDescription = string.Join(" ", words);
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = longDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = new Mock<IFont>();
            bodyFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var lines = ConfigStage.WrapText(bodyFont.Object, longDescription,
                ConfigUILayout.DescriptionWrapWidth).ToList();
            var origins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, lines);
            Assert.Equal(origins.Count, bodyDraws.Count);
            var last = bodyDraws[^1].Text;
            Assert.EndsWith("...", last);
            Assert.DoesNotContain("....", last);
            Assert.True(bodyFont.Object.MeasureString(last).X
                <= ConfigUILayout.DescriptionWrapWidth + 0.01f);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenBodyFontIsTall_ShouldStrideByFaceMetricsAndCapLines()
    {
        // A themed body face with a large LineSpacing must space lines by its own
        // metrics and cap visible lines to the slots that fit the panel's lower
        // region — never overlapping lines or extending below the panel.
        var longDescription = string.Join(" ", Enumerable.Repeat("abcdefghij", 64));
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = longDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = new Mock<IFont>();
            bodyFont.SetupGet(f => f.LineSpacing).Returns(44f);
            bodyFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var stride = ConfigUILayout.DescriptionBodyLineStride(bodyFont.Object);
            var lines = ConfigStage.WrapText(bodyFont.Object, longDescription,
                ConfigUILayout.DescriptionWrapWidth).ToList();
            var origins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, lines);
            Assert.Equal(44f, stride);
            var probeLines = Enumerable.Repeat("x", 16).ToList();
            var floorCount = ConfigUILayout.DescriptionBodyLineOrigins(
                FontWithLineSpacing(ConfigUILayout.DescriptionMinLineHeight).Object, probeLines).Count;
            Assert.True(origins.Count < floorCount,
                "tall face must fit fewer lines than the floor stride");
            Assert.Equal(origins.Count, bodyDraws.Count);
            for (int i = 0; i < bodyDraws.Count; i++)
            {
                var draw = bodyDraws[i];
                Assert.Equal(origins[i], draw.Position.Y, 3);
                Assert.True(draw.Position.Y + stride
                    <= ConfigUILayout.DescriptionPanelRect.Bottom,
                    $"body line {i} slot escapes the panel bottom");
                Assert.True(bodyFont.Object.MeasureString(draw.Text).X
                    <= ConfigUILayout.DescriptionWrapWidth + 0.01f);
            }
            Assert.EndsWith("...", bodyDraws[^1].Text);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenRetainedPrefixEndsInEllipsis_ShouldDrawSingleMarker()
    {
        // The final visible line's truncation boundary can land right after a "..."
        // already present in the source text: TruncateToWidth's own marker would
        // then stack into "......". The boundary must be normalized to exactly one.
        // Under 8px/char metrics the 38-char token is one unbreakable word; its
        // first 28 chars end in the embedded "...", so the helper's marker appends
        // a second run — the drawn line must collapse back to a single "...".
        var token = new string('x', 25) + "..." + new string('y', 10);
        var words = Enumerable.Repeat("aaaaaaaaaa", 14)
            .Concat(new[] { token, "bbbbbbbbbb", "cccccccccc" });
        var longDescription = string.Join(" ", words);
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = longDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = DescriptionBodyFontMock();
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var lines = ConfigStage.WrapText(bodyFont.Object, longDescription,
                ConfigUILayout.DescriptionWrapWidth).ToList();
            var origins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, lines);
            Assert.Equal(origins.Count, bodyDraws.Count);
            Assert.True(lines.Count > origins.Count, "test premise: description must overflow");
            Assert.Equal(token, lines[origins.Count - 1]);

            var last = bodyDraws[^1].Text;
            Assert.Equal(new string('x', 25) + "...", last);
            Assert.EndsWith("...", last);
            Assert.DoesNotContain("....", last);
            Assert.True(bodyFont.Object.MeasureString(last).X
                <= ConfigUILayout.DescriptionWrapWidth + 0.01f);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenLastLineNeedsTruncation_ShouldNotDoubleCountMarkerWidth()
    {
        // TruncateToWidth already budgets its own "..." inside maxWidth, so the
        // caller must hand it the full text-column width. Subtracting the marker's
        // width first would discard an extra marker's worth of text: under 8px/char
        // metrics the 40-char unbreakable token keeps 28 chars + "..." (248px), not
        // the 25 chars + "..." (224px) the double-counted budget allowed.
        var longDescription = string.Join(" ",
            Enumerable.Repeat("aaaaaaaaaa", 14)
                .Concat(new[] { new string('x', 40), "bbbbbbbbbb", "cccccccccc" }));
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = longDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = DescriptionBodyFontMock();
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var lines = ConfigStage.WrapText(bodyFont.Object, longDescription,
                ConfigUILayout.DescriptionWrapWidth).ToList();
            var origins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, lines);
            Assert.Equal(origins.Count, bodyDraws.Count);
            Assert.True(lines.Count > origins.Count, "test premise: description must overflow");
            Assert.Equal(new string('x', 40), lines[origins.Count - 1]);

            var last = bodyDraws[^1].Text;
            Assert.Equal(new string('x', 28) + "...", last);
            Assert.True(bodyFont.Object.MeasureString(last).X
                <= ConfigUILayout.DescriptionWrapWidth + 0.01f);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenLinePlusMarkerExactlyFits_ShouldAppendMarker()
    {
        // Boundary case: the last visible line fits whole and line+"..." lands
        // exactly on the wrap width — the marker must still be appended (exactly
        // one), using the full budget rather than giving up early.
        var longDescription = string.Join(" ",
            Enumerable.Repeat("aaaaaaaaaa", 14)
                .Concat(new[] { new string('x', 28), "bbbbbbbbbb" }));
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = longDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = DescriptionBodyFontMock();
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var lines = ConfigStage.WrapText(bodyFont.Object, longDescription,
                ConfigUILayout.DescriptionWrapWidth).ToList();
            var origins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, lines);
            Assert.Equal(origins.Count, bodyDraws.Count);
            Assert.True(lines.Count > origins.Count, "test premise: description must overflow");
            Assert.Equal(new string('x', 28), lines[origins.Count - 1]);

            var last = bodyDraws[^1].Text;
            Assert.Equal(new string('x', 28) + "...", last);
            Assert.Equal(ConfigUILayout.DescriptionWrapWidth,
                bodyFont.Object.MeasureString(last).X, 3);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenWholeLineFitsButMarkerDoesNot_ShouldShortenToReserveMarker()
    {
        // Boundary: the last visible line fits whole (29 chars = 232px) but
        // line+"..." (256px) exceeds the 248px column — the line must give up
        // characters until the marker fits: 28 chars + "..." = exactly 248px.
        // Returning the line unmarked would silently drop the overflow signal.
        var longDescription = string.Join(" ",
            Enumerable.Repeat("aaaaaaaaaa", 14)
                .Concat(new[] { new string('x', 29), "bbbbbbbbbb" }));
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = longDescription };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyFont = DescriptionBodyFontMock();
            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            var lines = ConfigStage.WrapText(bodyFont.Object, longDescription,
                ConfigUILayout.DescriptionWrapWidth).ToList();
            Assert.Equal(new string('x', 29), lines[7]);
            Assert.True(lines.Count > 8, "test premise: description must overflow");

            var last = bodyDraws[^1].Text;
            Assert.Equal(new string('x', 28) + "...", last);
            Assert.Equal(ConfigUILayout.DescriptionWrapWidth,
                bodyFont.Object.MeasureString(last).X, 3);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenExplicitNewlineSeparatesTallGlyphs_ShouldSpaceRowsByInk()
    {
        // WrapText only breaks on spaces, so "〱\n〱" used to reach the panel as ONE
        // string whose embedded newline the renderer advances by LineSpacing (27)
        // while the glyph's ink spans 36px — the two rows overlapped. Explicit
        // newlines must split into independently positioned lines so the ink-aware
        // origins widen the gap between them.
        var (bodyFont, spriteFont) = RealMetricsBodyFont("NotoSerifJP");
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = "〱\n〱" };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Equal(2, bodyDraws.Count);
            Assert.All(bodyDraws, d => Assert.Equal("〱", d.Text));
            var tall = spriteFont.GetGlyphs()['〱'];
            var inkHeight = tall.BoundsInTexture.Height;   // 36 > LineSpacing 27
            Assert.True(inkHeight > spriteFont.LineSpacing, "test premise: 〱 ink must exceed stride");
            var gap = bodyDraws[1].Position.Y - bodyDraws[0].Position.Y;
            Assert.Equal(inkHeight, gap, 3);
            // The two rows' ink just touches — no overlap, none wasted.
            var firstBottom = bodyDraws[0].Position.Y + tall.Cropping.Y + tall.BoundsInTexture.Height;
            var secondTop = bodyDraws[1].Position.Y + tall.Cropping.Y;
            Assert.True(firstBottom <= secondTop + 0.01f, "tall glyph rows overlap");
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenDescriptionHasBlankLine_ShouldKeepItsRow()
    {
        // An empty segment between explicit newlines is a real row: it draws nothing
        // but still advances the origin by the face stride, so "bbb" lands one
        // stride below "aaa" — not immediately under it.
        var (bodyFont, _) = RealMetricsBodyFont("NotoSerifJP");
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = "aaa\n\nbbb" };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Equal(3, bodyDraws.Count);
            Assert.Equal(new[] { "aaa", "", "bbb" }, bodyDraws.Select(d => d.Text).ToArray());
            var stride = ConfigUILayout.DescriptionBodyLineStride(bodyFont.Object);
            var firstY = ConfigUILayout.DescriptionBodyPos.Y;
            Assert.Equal(firstY, bodyDraws[0].Position.Y, 3);
            Assert.Equal(firstY + stride, bodyDraws[1].Position.Y, 3);
            Assert.Equal(firstY + 2 * stride, bodyDraws[2].Position.Y, 3);
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenMarkerInkOverflowsPanel_ShouldDropLastCandidate()
    {
        // Layout must see the FINAL drawable strings: the "…" candidate's plain ink
        // (bottom 16) fits at y=610, but once it is the last visible line the "..."
        // marker joins the ink (bottom 23) and 633 escapes the panel bottom (630).
        // Fitting the marked string rejects it, so the marker moves up to the
        // previous line — six draws, never seven, and nothing escapes the panel.
        var description = string.Join("\n",
            Enumerable.Repeat("aaaaaaaaaa", 6)
                .Append("…")
                .Append("bbbbbbbbbb")
                .Append("cccccccccc"));
        var (bodyFont, spriteFont) = RealMetricsBodyFont("NotoSerifJP");
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = description };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Equal(6, bodyDraws.Count);
            Assert.Equal("aaaaaaaaaa", bodyDraws[4].Text);
            Assert.Equal("aaaaaaaaaa...", bodyDraws[5].Text);
            Assert.DoesNotContain(bodyDraws, d => d.Text.Contains('…'));
            var panelBottom = ConfigUILayout.DescriptionPanelRect.Bottom;
            var glyphs = spriteFont.GetGlyphs();
            foreach (var draw in bodyDraws)
            {
                // Every drawn line's resolved ink bottom must stay inside the panel.
                var bottom = draw.Text
                    .Where(c => !char.IsWhiteSpace(c))
                    .Select(c => glyphs.TryGetValue(c, out var g) ? g : glyphs['*'])
                    .Max(g => g.Cropping.Y + g.BoundsInTexture.Height);
                Assert.True(draw.Position.Y + bottom <= panelBottom + 0.01f,
                    $"drawn line '{draw.Text}' ink escapes the panel bottom");
            }
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenClippedGlyphWouldOverflowFit_ShouldFitOnDrawableInk()
    {
        // Layout must also see horizontally FINAL strings: this 48px line ends in
        // 〱 (ink bottom 109) but is too wide, so TruncateToWidth drops the glyph —
        // the drawable ink bottoms at 75 and the second line fits at y=540. Laying
        // out the unclipped string would reject it (649 > 630) and draw one line.
        var seg1 = new string('a', 12) + "〱";
        var description = string.Join("\n",
            new[] { "aaaaaa", seg1, "cccccc" });
        var (bodyFont, spriteFont) = RealMetricsBodyFont("NotoSerifJP-48");
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = description };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            // Premise: the segment is one unbreakable token wider than the column,
            // so the 〱 at its end is clipped away before layout.
            Assert.True(bodyFont.Object.MeasureString(seg1).X
                > ConfigUILayout.DescriptionWrapWidth,
                "test premise: segment must exceed the wrap width");

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Equal(2, bodyDraws.Count);
            Assert.Equal("aaaaaa", bodyDraws[0].Text);
            Assert.DoesNotContain("〱", bodyDraws[1].Text);
            Assert.EndsWith("...", bodyDraws[1].Text);
            var panelBottom = ConfigUILayout.DescriptionPanelRect.Bottom;
            var glyphs = spriteFont.GetGlyphs();
            foreach (var draw in bodyDraws)
            {
                var bottom = draw.Text
                    .Where(c => !char.IsWhiteSpace(c))
                    .Select(c => glyphs.TryGetValue(c, out var g) ? g : glyphs['*'])
                    .Max(g => g.Cropping.Y + g.BoundsInTexture.Height);
                Assert.True(draw.Position.Y + bottom <= panelBottom + 0.01f,
                    $"drawn line '{draw.Text}' ink escapes the panel bottom");
            }
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenRejectedLineFitsOnlyMarked_ShouldRetryItAsFinal()
    {
        // A line can fail vertical fitting UNMARKED yet fit once it becomes the
        // final visible line: "aaaaay" wraps to its own candidate and rejects at
        // y=540 because the 'y' descender bottoms at ink 92 (540+92=632 > 630),
        // but markerization drops the 'y' and appends "..." — "aaaaa..." bottoms
        // at 75 (615) and fits. Shrinking straight to the fitted count would
        // discard the line without ever trying its marked form, collapsing the
        // panel to a single draw.
        var description = "aaaaaa aaaaay cccccc";
        var (bodyFont, spriteFont) = RealMetricsBodyFont("NotoSerifJP-48");
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = description };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            // Premise: the words wrap to three candidates, the unmarked middle
            // line's 'y' descender overflows (only "aaaaaa" fits), and the
            // markerized "aaaaa..." second line fits at the 92px-stride origin.
            var candidates = ConfigStage.WrapText(bodyFont.Object, description,
                    ConfigUILayout.DescriptionWrapWidth)
                .Select(line => TextHelper.TruncateToWidth(
                    line, ConfigUILayout.DescriptionWrapWidth, bodyFont.Object) ?? line)
                .ToList();
            Assert.Equal(new[] { "aaaaaa", "aaaaay", "cccccc" }, candidates);
            Assert.Single(ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, candidates));
            var markedOrigins = ConfigUILayout.DescriptionBodyLineOrigins(
                bodyFont.Object, new[] { "aaaaaa", "aaaaa..." });
            Assert.Equal(2, markedOrigins.Count);
            Assert.Equal(540f, markedOrigins[1], 3);   // 448 + 92px NotoSerifJP-48 stride

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Equal(2, bodyDraws.Count);
            Assert.Equal("aaaaaa", bodyDraws[0].Text);
            Assert.Equal("aaaaa...", bodyDraws[1].Text);
            Assert.Equal(markedOrigins[0], bodyDraws[0].Position.Y, 3);
            Assert.Equal(markedOrigins[1], bodyDraws[1].Position.Y, 3);

            var panelBottom = ConfigUILayout.DescriptionPanelRect.Bottom;
            var glyphs = spriteFont.GetGlyphs();
            foreach (var draw in bodyDraws)
            {
                var bottom = draw.Text
                    .Where(c => !char.IsWhiteSpace(c))
                    .Select(c => glyphs.TryGetValue(c, out var g) ? g : glyphs['*'])
                    .Max(g => g.Cropping.Y + g.BoundsInTexture.Height);
                Assert.True(draw.Position.Y + bottom <= panelBottom + 0.01f,
                    $"drawn line '{draw.Text}' ink escapes the panel bottom");
            }
        }
    }

    [Fact]
    public void DrawDescriptionPanel_WhenLastCandidateRejectsUnmarked_ShouldRetryItMarked()
    {
        // Two-word edge of the same rule: with only two candidates the initial
        // all-unmarked layout IS prefix == count, so the last line was never
        // markerized — yet it still rejects at y=540 ('y' descender ink bottom
        // 92 -> 632 > 630). Treating that rejection as a markerized failure
        // drops straight to one draw; the final line must be retried in marked
        // form, where "aaaaa..." bottoms at 75 (615) and fits.
        var description = "aaaaaa aaaaay";
        var (bodyFont, spriteFont) = RealMetricsBodyFont("NotoSerifJP-48");
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            var item = new ReadOnlyConfigItem("Item", () => "v") { Description = description };
            var category = new ConfigCategory("Cat", "category desc",
                new List<IConfigItem> { item });
            category.SelectedIndex = 0;
            ReflectionHelpers.SetPrivateField(stage, "_categories",
                new List<ConfigCategory> { category });
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);

            var bodyDraws = new List<(string Text, Vector2 Position)>();
            bodyFont.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                    It.IsAny<Vector2>(), It.IsAny<Color>()))
                .Callback<SpriteBatch, string, Vector2, Color>(
                    (_, text, pos, _) => bodyDraws.Add((text, pos)));
            var titleFont = new Mock<IFont>();
            titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(1f, 1f));
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", bodyFont.Object);

            // Premise: two candidates; unmarked only "aaaaaa" fits, and the
            // markerized pair fits at the 92px-stride origins.
            var candidates = ConfigStage.WrapText(bodyFont.Object, description,
                    ConfigUILayout.DescriptionWrapWidth)
                .Select(line => TextHelper.TruncateToWidth(
                    line, ConfigUILayout.DescriptionWrapWidth, bodyFont.Object) ?? line)
                .ToList();
            Assert.Equal(new[] { "aaaaaa", "aaaaay" }, candidates);
            Assert.Single(ConfigUILayout.DescriptionBodyLineOrigins(bodyFont.Object, candidates));
            var markedOrigins = ConfigUILayout.DescriptionBodyLineOrigins(
                bodyFont.Object, new[] { "aaaaaa", "aaaaa..." });
            Assert.Equal(2, markedOrigins.Count);
            Assert.Equal(540f, markedOrigins[1], 3);   // 448 + 92px NotoSerifJP-48 stride

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawDescriptionPanel", spriteBatch);

            Assert.Equal(2, bodyDraws.Count);
            Assert.Equal("aaaaaa", bodyDraws[0].Text);
            Assert.Equal("aaaaa...", bodyDraws[1].Text);
            Assert.Equal(markedOrigins[0], bodyDraws[0].Position.Y, 3);
            Assert.Equal(markedOrigins[1], bodyDraws[1].Position.Y, 3);

            var panelBottom = ConfigUILayout.DescriptionPanelRect.Bottom;
            var glyphs = spriteFont.GetGlyphs();
            foreach (var draw in bodyDraws)
            {
                var bottom = draw.Text
                    .Where(c => !char.IsWhiteSpace(c))
                    .Select(c => glyphs.TryGetValue(c, out var g) ? g : glyphs['*'])
                    .Max(g => g.Cropping.Y + g.BoundsInTexture.Height);
                Assert.True(draw.Position.Y + bottom <= panelBottom + 0.01f,
                    $"drawn line '{draw.Text}' ink escapes the panel bottom");
            }
        }
    }

    private static (Mock<IFont> Font, SpriteFont SpriteFont) RealMetricsBodyFont(string assetName)
    {
        var spriteFont = SpriteFontXnb.ReadSpriteFont(
            Path.Combine(AppContext.BaseDirectory, "Content", assetName + ".xnb"));
        var font = new Mock<IFont>();
        font.SetupGet(f => f.SpriteFont).Returns(spriteFont);
        font.SetupGet(f => f.LineSpacing).Returns(spriteFont.LineSpacing);
        font.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns<string>(s => spriteFont.MeasureString(s));
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
        return (font, spriteFont);
    }

    private static Mock<IFont> DescriptionBodyFontMock()
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns<string>(s => new Vector2(s.Length * 8f, 14f));
        return font;
    }

    [Fact]
    public void PopulateTelemetry_ShouldReportSelectedItemValueAndEditingState()
    {
        // HPA-1120: automation reads which Config item is selected, its value text and
        // whether it is being edited, so the pad smoke test can verify edit mode without
        // reading pixels. Menu focus reports no item at all. PopulateTelemetry copies the
        // update thread's published snapshot (ruling R5′), so the test drives OnUpdate,
        // which runs input handling and the publish in one update.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var telemetry = new GameTelemetrySnapshot();

            InitializeStageMenu(stage, includePanels: false);
            stage.PopulateTelemetry(telemetry);
            Assert.Null(telemetry.ConfigSelectedItem);
            Assert.Null(telemetry.ConfigSelectedValue);
            Assert.False(telemetry.ConfigValueEditing);

            SelectItemForEditing(stage, "Input Adjust");
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
            stage.PopulateTelemetry(telemetry);
            Assert.Equal("Input Adjust", telemetry.ConfigSelectedItem);
            Assert.Equal("0 ms", telemetry.ConfigSelectedValue);
            Assert.False(telemetry.ConfigValueEditing);

            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
            stage.PopulateTelemetry(telemetry);
            Assert.Equal("Input Adjust", telemetry.ConfigSelectedItem);
            Assert.Equal("0 ms", telemetry.ConfigSelectedValue);
            Assert.True(telemetry.ConfigValueEditing);

            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: false));
            inputManager.Update(0.016);
            Assert.True(inputManager.InjectButton("Key.Up", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
            stage.PopulateTelemetry(telemetry);
            Assert.Equal("+1 ms", telemetry.ConfigSelectedValue);
        }
    }

    [Fact]
    public void PopulateTelemetry_BeforeSetup_ShouldReportNullsWithoutThrowing()
    {
        // PopulateTelemetry runs on the HTTP thread, so it must tolerate a stage that
        // has not built its category list yet instead of throwing and degrading the
        // whole game-state response. Before the first OnUpdate no snapshot has been
        // published, so the copy reports the same nulls/false as before setup.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var telemetry = new GameTelemetrySnapshot();

            stage.PopulateTelemetry(telemetry);

            Assert.Null(telemetry.ConfigSelectedItem);
            Assert.Null(telemetry.ConfigSelectedValue);
            Assert.False(telemetry.ConfigValueEditing);
        }
    }

    [Fact]
    public void PopulateTelemetry_AfterDeactivate_ShouldClearPublishedSnapshot()
    {
        // StageManager exposes the reused instance before OnActivate on re-entry. Clearing
        // the snapshot on deactivation means that window cannot republish the prior visit.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
            var beforeDeactivate = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(beforeDeactivate);
            Assert.Equal("Input Adjust", beforeDeactivate.ConfigSelectedItem);

            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);
            Assert.Null(telemetry.ConfigSelectedItem);
            Assert.Null(telemetry.ConfigSelectedValue);
            Assert.False(telemetry.ConfigValueEditing);
        }
    }

    [Fact]
    public void PopulateTelemetry_AfterInstantNavigationAway_ShouldNotRepublishSnapshot()
    {
        // Drum Key Mapping navigates on an InstantTransition, so the real StageManager
        // deactivates Config synchronously INSIDE the same OnUpdate whose input handling
        // triggered the navigation. Execution then resumes in that OnUpdate — the publish
        // must not resurrect the snapshot OnDeactivate just cleared, because StageManager
        // exposes this reused instance before OnActivate finishes on re-entry, and a poll
        // in that window would read the previous visit's selection.
        var configManager = new ConfigManager();
        var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var stage = new LifecycleConfigStage(game);
        using (inputManager)
        using (var stageManager = new StageManager(game))
        {
            var drumConfigStage = new NoOpStage(StageType.DrumConfig);
            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(
                stageManager, "_stages");
            Assert.NotNull(stages);
            stages![StageType.Config] = stage;
            stages[StageType.DrumConfig] = drumConfigStage;
            stage.StageManager = stageManager;
            drumConfigStage.StageManager = stageManager;

            // Real entry: activation builds the item list; one keyless update publishes
            // the Drum Key Mapping selection so a snapshot exists to resurrect.
            stageManager.ChangeStage(StageType.Config, new InstantTransition());
            Assert.Same(stage, stageManager.CurrentStage);
            SelectItemForEditing(stage, "Drum Key Mapping");
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
            var beforeNavigation = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(beforeNavigation);
            Assert.Equal("Drum Key Mapping", beforeNavigation.ConfigSelectedItem);

            // One Enter update: HandleInput activates the navigation item, the instant
            // transition completes synchronously (Config deactivated mid-OnUpdate), and
            // execution resumes in the same OnUpdate.
            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            Assert.Same(drumConfigStage, stageManager.CurrentStage);
            Assert.Equal(StagePhase.Inactive, stage.CurrentPhase);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);
            Assert.Null(telemetry.ConfigSelectedItem);
            Assert.Null(telemetry.ConfigSelectedValue);
            Assert.False(telemetry.ConfigValueEditing);
        }
    }

    [Fact]
    public void PopulateTelemetry_ShouldNotTouchLiveItemsOnTheHttpThread()
    {
        // Ruling R5′: PopulateTelemetry runs on the HTTP thread and item getters touch
        // collections (e.g. AutoPlayLanes, a HashSet the game thread mutates) — so it
        // must be a pure copy of the update thread's published snapshot. With the live
        // state made hostile after the publish, it still returns the published values
        // without touching (or throwing on) the live items.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var telemetry = new GameTelemetrySnapshot();
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
            stage.PopulateTelemetry(telemetry);
            Assert.Equal("Input Adjust", telemetry.ConfigSelectedItem);
            Assert.Equal("0 ms", telemetry.ConfigSelectedValue);

            // Hostile live state: the selected category's item list is replaced with a
            // spy whose value getter throws (the AutoPlayLanes-style hazard: a value
            // getter the game thread mutates while the HTTP thread reads it). A live
            // read in PopulateTelemetry throws instead of reporting the snapshot.
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            var currentIndex = ReflectionHelpers.GetPrivateField<int>(stage, "_currentCategoryIndex");
            var spy = new Mock<IConfigItem>();
            spy.SetupGet(i => i.Name).Returns("Input Adjust");
            spy.SetupGet(i => i.Description).Returns("");
            spy.Setup(i => i.GetDisplayText()).Throws(new InvalidOperationException("hostile live read"));
            categories![currentIndex] = new ConfigCategory(
                categories[currentIndex].Name,
                categories[currentIndex].Description,
                new List<IConfigItem> { spy.Object });

            stage.PopulateTelemetry(telemetry);

            Assert.Equal("Input Adjust", telemetry.ConfigSelectedItem);
            Assert.Equal("0 ms", telemetry.ConfigSelectedValue);
            Assert.False(telemetry.ConfigValueEditing);
        }
    }

    [Fact]
    public void PopulateTelemetry_AfterUpdate_ShouldReportOneCoherentUpdate()
    {
        // Ruling R5′: name, value and editing flag must come from the SAME update — a
        // single OnUpdate that starts editing publishes all three consistent with that
        // update (never a selection from one update next to a flag from another).
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var telemetry = new GameTelemetrySnapshot();
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Input Adjust");

            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            stage.PopulateTelemetry(telemetry);
            Assert.Equal("Input Adjust", telemetry.ConfigSelectedItem);
            Assert.Equal("0 ms", telemetry.ConfigSelectedValue); // Activate starts editing; value unchanged
            Assert.True(telemetry.ConfigValueEditing);
        }
    }

    [Fact]
    public void PopulateTelemetry_AfterAltEnterChord_ShouldPublishFlippedFullscreenValue()
    {
        // Ruling R8: the Alt+Enter chord path consumes the press but still reaches the
        // telemetry publish — after ONE chord update the snapshot must already report the
        // flipped value, not the pre-chord one (and Enter must not read as editing).
        var (stage, configManager, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            configManager.Config.FullScreen = false;
            var telemetry = new GameTelemetrySnapshot();
            InitializeStageMenu(stage, includePanels: false);
            SelectItemForEditing(stage, "Fullscreen");

            // Premise: before the chord the published snapshot reports OFF.
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
            stage.PopulateTelemetry(telemetry);
            Assert.Equal("Fullscreen", telemetry.ConfigSelectedItem);
            Assert.Equal("OFF", telemetry.ConfigSelectedValue);
            Assert.False(telemetry.ConfigValueEditing);

            // Alt+Enter in ONE OnUpdate: the chord flips FullScreen and must publish
            // the flipped value in that same update.
            Assert.True(inputManager.InjectButton("Key.LeftAlt", isPressed: true));
            Assert.True(inputManager.InjectButton("Key.Enter", isPressed: true));
            inputManager.Update(0.016);
            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            Assert.True(configManager.Config.FullScreen); // the flip happened
            stage.PopulateTelemetry(telemetry);
            Assert.Equal("Fullscreen", telemetry.ConfigSelectedItem);
            Assert.Equal("ON", telemetry.ConfigSelectedValue); // chord publishes in the same update
            Assert.False(telemetry.ConfigValueEditing);        // Enter consumed, not an edit
        }
    }

    [Fact]
    public void PopulateTelemetry_WhilePanelActive_ShouldStillPublish()
    {
        // Ruling R8: the active-panel path also reaches the telemetry publish, so one
        // panel-active update still publishes the selection held before the panel opened.
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var telemetry = new GameTelemetrySnapshot();
            InitializeStageMenu(stage, includePanels: true);
            SelectItemForEditing(stage, "VSync Wait"); // selection held before the panel opens

            var panel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
            Assert.NotNull(panel);
            ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", panel!);
            SetKeyboardStates(stage, new KeyboardState(), new KeyboardState());

            ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);

            stage.PopulateTelemetry(telemetry);
            Assert.Same(panel, ReflectionHelpers.GetPrivateField<IConfigOverlayPanel>(stage, "_activePanel"));
            Assert.Equal("VSync Wait", telemetry.ConfigSelectedItem); // panel updates still publish
            Assert.Equal("ON", telemetry.ConfigSelectedValue);        // VSyncWait defaults to true
            Assert.False(telemetry.ConfigValueEditing);
        }
    }

    private static Mock<IFont> FontWithLineSpacing(float lineSpacing)
    {
        var font = new Mock<IFont>();
        font.SetupGet(f => f.LineSpacing).Returns(lineSpacing);
        return font;
    }

    private static Texture2D CreateFakeTexture2D()
    {
#pragma warning disable SYSLIB0050
        var tex = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
#pragma warning restore SYSLIB0050
        GC.SuppressFinalize(tex);
        return tex;
    }

    private static (ConfigStage Stage, ConfigManager ConfigManager, InputManager InputManager) CreateStageWithConfig(
        ConfigManager? configManager = null,
        bool ffmpegAvailable = true)
    {
        configManager ??= new ConfigManager();
        var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var availability = new FfmpegRuntimeAvailability(
            ffmpegAvailable,
            ffmpegAvailable ? null : "test runtime unavailable",
            BinaryFolder: null);
        return (new ConfigStage(game, () => availability), configManager, inputManager);
    }

    private static (RenderSpyConfigStage Stage, InputManager InputManager) CreateRenderSpyStageWithGraphicsDevice(ConfigManager? configManager = null)
    {
        configManager ??= new ConfigManager();
        var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        return (new RenderSpyConfigStage(game), inputManager);
    }

    private static (ConfigStage Stage, InputManager InputManager) CreateLifecycleStage(ConfigManager? configManager = null)
    {
        configManager ??= new ConfigManager();
        var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        return (new LifecycleConfigStage(game), inputManager);
    }

    /// <summary>
    /// Wires a <see cref="Moq.Mock{IConfigManager}"/> spy onto the game's ConfigManager (so
    /// <see cref="ConfigStage"/> flush/exit calls can be verified) while keeping a real
    /// InputManager for navigation. The two are intentionally independent: ConfigStage's
    /// _configManager is the spy; the InputManager owns its own ConfigManager for the
    /// runtime input map.
    /// </summary>
    private static (ConfigStage Stage, Moq.Mock<IConfigManager> MockConfig) CreateStageWithMockConfig(InputManager inputManager)
    {
        var mockConfig = new Moq.Mock<IConfigManager>();
        mockConfig.SetupGet(c => c.Config).Returns(new ConfigData());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), mockConfig.Object);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        return (new ConfigStage(game), mockConfig);
    }

    private static void InitializeStageMenu(ConfigStage stage, bool includePanels)
    {
        // Config is truth; config items read it directly. Only the item list (and optionally the
        // system panel) need initialization — there is no working copy to load. SongFolderPanel
        // needs the stage's background-work scope for picker completions (HPA-799).
        if (includePanels)
        {
            stage.InstallTestBackgroundScope();
        }
        ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

        if (includePanels)
        {
            ReflectionHelpers.InvokePrivateMethod(stage, "InitializePanels");
        }
    }

    /// <summary>
    /// Writes the given system bindings into Config via the typed setter, which live-applies them
    /// to the runtime InputManager map (the source that the command readers query). Mirrors
    /// how a real edit propagates in the Phase 2 event architecture.
    /// </summary>
    private static void SetupRuntimeSystemBindings(InputManager inputManager, Dictionary<Keys, InputCommandType> bindings)
    {
        // InputManager is wired to its ConfigManager via the Phase 2 events; reach the
        // ConfigManager through the binding's owner via reflection of the private field.
        var cmField = typeof(InputManager).GetField("_configManager",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var cm = (ConfigManager)cmField!.GetValue(inputManager)!;
        cm.SetSystemKeyBindings(bindings);
    }

    /// <summary>
    /// Finds (categoryIndex, itemIndex) for a named item across all categories, sets the stage's
    /// current category + that category's SelectedIndex, and switches focus to the item list so a
    /// subsequent HandleInput acts on the item. Mirrors the new master-detail navigation.
    /// </summary>
    private static void SelectItemForEditing(ConfigStage stage, string itemName)
    {
        var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
        Assert.NotNull(categories);
        for (int c = 0; c < categories!.Count; c++)
        {
            for (int i = 0; i < categories[c].Items.Count; i++)
            {
                if (categories[c].Items[i].Name == itemName)
                {
                    ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", c);
                    categories[c].SelectedIndex = i;
                    ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", false);
                    return;
                }
            }
        }
        Assert.Fail($"Config item '{itemName}' should exist.");
    }

    private static void SetKeyboardStates(ConfigStage stage, KeyboardState current, KeyboardState previous)
    {
        ReflectionHelpers.SetPrivateField(stage, "_currentKeyboardState", current);
        ReflectionHelpers.SetPrivateField(stage, "_previousKeyboardState", previous);
    }

    /// <summary>
    /// Attaches a mocked IGraphicsManager reporting the given live-window settings to the
    /// stage's game, so ApplyScreenSettings (HPA-1120) has a graphics manager to clone from
    /// and a mock to verify against.
    /// </summary>
    private static Mock<IGraphicsManager> AttachGraphicsManager(ConfigStage stage, GraphicsSettings settings)
    {
        var graphics = new Mock<IGraphicsManager>();
        graphics.SetupGet(g => g.Settings).Returns(settings);
        var game = ReflectionHelpers.GetPrivateField<BaseGame>(stage, "_game");
        Assert.NotNull(game);
        ReflectionHelpers.SetPrivateField(game!, "_graphicsManager", graphics.Object);
        return graphics;
    }

    // HPA-736: Config body text prefers the theme's body face per string;
    // the NotoSerifJP pair stays the fallback so arbitrary values (paths,
    // folder/skin names) never render missing glyphs.

    private static Mock<IFont> ConfigFontCovering(bool covers)
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(covers);
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(40f, 14f));
        return font;
    }

    private static ConfigStage CreateFontRoleStage(
        out Mock<IFont> bodyFont, out Mock<IFont> bodyBoldFont,
        out Mock<IFont> font, out Mock<IFont> boldFont)
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        inputManager.Dispose();
        bodyFont = ConfigFontCovering(covers: true);
        bodyBoldFont = ConfigFontCovering(covers: true);
        font = ConfigFontCovering(covers: true);
        boldFont = ConfigFontCovering(covers: true);
        ReflectionHelpers.SetPrivateField(stage, "_bodyFont", bodyFont.Object);
        ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", bodyBoldFont.Object);
        ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
        ReflectionHelpers.SetPrivateField(stage, "_boldFont", boldFont.Object);
        return stage;
    }

    [Fact]
    public void SelectTextFont_WhenBodyFontCovers_ShouldReturnBodyFont()
    {
        var stage = CreateFontRoleStage(out var bodyFont, out _, out var font, out _);

        var result = ReflectionHelpers.InvokePrivateMethod<IFont?>(
            stage, "SelectTextFont", "Display", false);

        Assert.Same(bodyFont.Object, result);
        font.Verify(x => x.SupportsCharacter(It.IsAny<char>()), Times.Never);
    }

    [Fact]
    public void SelectTextFont_WhenBodyFontCannotCover_ShouldReturnSerifFont()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var bodyFont = ConfigFontCovering(covers: false);
            var serif = ConfigFontCovering(covers: true);
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", bodyFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", serif.Object);

            var result = ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "SelectTextFont", "CJK 值", false);

            Assert.Same(serif.Object, result);
        }
    }

    [Fact]
    public void SelectTextFont_WhenBold_ShouldPreferBoldBodyThenBodyThenSerifBold()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var bodyFont = ConfigFontCovering(covers: true);
            var bodyBoldFont = ConfigFontCovering(covers: true);
            var serif = ConfigFontCovering(covers: true);
            var serifBold = ConfigFontCovering(covers: true);
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", bodyFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", bodyBoldFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", serif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", serifBold.Object);

            // Bold prefers the dedicated bold body face.
            Assert.Same(bodyBoldFont.Object,
                ReflectionHelpers.InvokePrivateMethod<IFont?>(stage, "SelectTextFont", "Title", true));

            // Without a bold body face the regular body face carries bold runs.
            ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", null);
            Assert.Same(bodyFont.Object,
                ReflectionHelpers.InvokePrivateMethod<IFont?>(stage, "SelectTextFont", "Title", true));

            // With no body faces at all the serif bold keeps drawing.
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", null);
            Assert.Same(serifBold.Object,
                ReflectionHelpers.InvokePrivateMethod<IFont?>(stage, "SelectTextFont", "Title", true));
        }
    }

    [Fact]
    public void SelectTextFont_WhenNoFontsAcquired_ShouldReturnNull()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            Assert.Null(ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "SelectTextFont", "anything", false));
            Assert.Null(ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "SelectTextFont", "anything", true));
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenThemeConfiguresRoles_ShouldAcquireAllFourFaces()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            var serif = new Mock<IFont>();
            var serifBold = new Mock<IFont>();
            var bodyFont = new Mock<IFont>();
            var boldFont = new Mock<IFont>();
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Config.FontFamily=ShareTechMono",
                "Config.FontSize=14",
                "Config.BoldFontFamily=ShareTechMono",
                "Config.BoldFontSize=15"
            }));
            resourceManager.Setup(r => r.LoadFont("NotoSerifJP", 14, FontStyle.Regular))
                .Returns(serif.Object);
            resourceManager.Setup(r => r.LoadFont("NotoSerifJP", 14, FontStyle.Bold))
                .Returns(serifBold.Object);
            resourceManager.Setup(r => r.LoadFont("ShareTechMono", 14, FontStyle.Regular))
                .Returns(bodyFont.Object);
            resourceManager.Setup(r => r.LoadFont("ShareTechMono", 15, FontStyle.Bold))
                .Returns(boldFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            Assert.Same(serif.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            Assert.Same(serifBold.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_boldFont"));
            Assert.Same(bodyFont.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
            Assert.Same(boldFont.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyBoldFont"));
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenSerifMissing_ShouldLeaveRolesNull()
    {
        // Config degrades to a textless but navigable screen when even the
        // serif pair is unavailable; a missing font asset must not abort activation.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Empty);
            // Loose mock: LoadFont returns null for every role.
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            var exception = Record.Exception(() =>
                ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts"));

            Assert.Null(exception);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_boldFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyBoldFont"));
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenFamilyEmptyOrLoadFails_ShouldLeaveRoleNull()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                // Body regular role unset; bold role configured but the load throws.
                "Config.BoldFontFamily=BrokenFace",
                "Config.BoldFontSize=15"
            }));
            resourceManager.Setup(r => r.LoadFont("BrokenFace", 15, FontStyle.Bold))
                .Throws(new InvalidOperationException("font unavailable"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            // The serif pair still loads through the same lifecycle; the
            // failed/empty body roles stay null.
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_boldFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyBoldFont"));
            resourceManager.Verify(
                r => r.LoadFont("NotoSerifJP", 14, FontStyle.Regular), Times.Once);
            resourceManager.Verify(
                r => r.LoadFont("NotoSerifJP", 14, FontStyle.Bold), Times.Once);
            resourceManager.Verify(
                r => r.LoadFont("BrokenFace", 15, FontStyle.Bold), Times.Once);
            // The empty body regular family never reaches LoadFont.
            resourceManager.Verify(
                r => r.LoadFont(It.Is<string>(family => family != "NotoSerifJP" && family != "BrokenFace"),
                    It.IsAny<int>(), It.IsAny<FontStyle>()),
                Times.Never);
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenBodyFaceIsFlaggedDefaultFallback_ShouldReleaseAndLeaveNull()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            var fallbackFont = new Mock<IFont>();
            fallbackFont.SetupGet(font => font.IsDefaultFontFallback).Returns(true);
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Config.FontFamily=Orbitron",
                "Config.FontSize=14"
            }));
            resourceManager.Setup(r => r.LoadFont("Orbitron", 14, FontStyle.Regular))
                .Returns(fallbackFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            fallbackFont.Verify(font => font.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenBodyFamilySubstitutes_ShouldReleaseAndLeaveNull()
    {
        // ManagedFont substitutes NotoSerifJP for unrecognized families and
        // records the real family in ResolvedFamily; the requested
        // "MissingFamily" face must be rejected, not adopted.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            var substituted = CreateManagedFontWithFamily("NotoSerifJP");
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Config.FontFamily=MissingFamily",
                "Config.FontSize=14"
            }));
            resourceManager.Setup(r => r.LoadFont("MissingFamily", 14, FontStyle.Regular))
                .Returns(substituted);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
            Assert.True(substituted.IsDisposed);
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenResolvedFamilyMatches_ShouldKeepBodyFace()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            var bodyFont = CreateManagedFontWithFamily("ShareTechMono");
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Config.FontFamily=ShareTechMono",
                "Config.FontSize=14"
            }));
            resourceManager.Setup(r => r.LoadFont("ShareTechMono", 14, FontStyle.Regular))
                .Returns(bodyFont);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            Assert.Same(bodyFont,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
        }
    }

    private static ManagedFont CreateManagedFontWithFamily(string? resolvedFamily)
    {
        var spriteFont = (SpriteFont)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
        return new ManagedFont(spriteFont, "TestFont", 14, FontStyle.Regular,
            isDefaultFontFallback: false, resolvedFamily: resolvedFamily);
    }

    [Fact]
    public void LoadThemedFonts_WhenReloading_ShouldReleaseAllFourFaces()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var oldSerif = new Mock<IFont>();
            var oldSerifBold = new Mock<IFont>();
            var oldBody = new Mock<IFont>();
            var oldBold = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Empty);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", oldSerif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", oldSerifBold.Object);
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", oldBody.Object);
            ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", oldBold.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            oldSerif.Verify(f => f.RemoveReference(), Times.Once);
            oldSerifBold.Verify(f => f.RemoveReference(), Times.Once);
            oldBody.Verify(f => f.RemoveReference(), Times.Once);
            oldBold.Verify(f => f.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_boldFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyBoldFont"));
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenBoldSerifFaceIsFlagged_ShouldServeSurvivingRegularSerif()
    {
        // The serif pair is a fallback chain, not two isolated roles: when the
        // bold Noto asset is missing (flagged default fallback → rejected),
        // the regular serif still floors every Config label, bold runs
        // included, instead of disappearing with the rejected slot.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            var serif = ConfigFontCovering(covers: true);
            var flaggedSerifBold = new Mock<IFont>();
            flaggedSerifBold.SetupGet(font => font.IsDefaultFontFallback).Returns(true);
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Empty);
            resourceManager.Setup(r => r.LoadFont("NotoSerifJP", 14, FontStyle.Regular))
                .Returns(serif.Object);
            resourceManager.Setup(r => r.LoadFont("NotoSerifJP", 14, FontStyle.Bold))
                .Returns(flaggedSerifBold.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            flaggedSerifBold.Verify(font => font.RemoveReference(), Times.Once);
            Assert.Same(serif.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_boldFont"));

            Assert.Same(serif.Object,
                ReflectionHelpers.InvokePrivateMethod<IFont?>(stage, "SelectTextFont", "Title", false));
            Assert.Same(serif.Object,
                ReflectionHelpers.InvokePrivateMethod<IFont?>(stage, "SelectTextFont", "Title", true));
        }
    }

    [Fact]
    public void LoadThemedFonts_WhenRegularSerifFaceIsFlagged_ShouldServeSurvivingSerifBold()
    {
        // Mirror of the bold case: the regular Noto asset flagged → the bold
        // serif serves both slots through the same chain.
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var resourceManager = new Mock<IResourceManager>();
            var flaggedSerif = new Mock<IFont>();
            flaggedSerif.SetupGet(font => font.IsDefaultFontFallback).Returns(true);
            var serifBold = ConfigFontCovering(covers: true);
            resourceManager.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Empty);
            resourceManager.Setup(r => r.LoadFont("NotoSerifJP", 14, FontStyle.Regular))
                .Returns(flaggedSerif.Object);
            resourceManager.Setup(r => r.LoadFont("NotoSerifJP", 14, FontStyle.Bold))
                .Returns(serifBold.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadThemedFonts");

            flaggedSerif.Verify(font => font.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            Assert.Same(serifBold.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_boldFont"));

            Assert.Same(serifBold.Object,
                ReflectionHelpers.InvokePrivateMethod<IFont?>(stage, "SelectTextFont", "Title", false));
            Assert.Same(serifBold.Object,
                ReflectionHelpers.InvokePrivateMethod<IFont?>(stage, "SelectTextFont", "Title", true));
        }
    }

    [Fact]
    public void DrawCategoryMenu_WhenBodyFontsCover_ShouldDrawLabelsOnRoleFaces()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);

            var bodyFont = ConfigFontCovering(covers: true);
            var bodyBoldFont = ConfigFontCovering(covers: true);
            var serif = ConfigFontCovering(covers: true);
            var serifBold = ConfigFontCovering(covers: true);
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", bodyFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", bodyBoldFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", serif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", serifBold.Object);

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            Assert.NotNull(categories);
            Assert.True(categories!.Count >= 2);
            var selectedName = categories[0].Name;
            var otherName = categories[1].Name;

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawCategoryMenu", spriteBatch);

            // Selected row takes the bold body face; the rest take the body face.
            bodyBoldFont.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), selectedName,
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
            bodyFont.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), otherName,
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
            serif.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
            serifBold.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
    }

    [Fact]
    public void DrawCategoryMenu_WhenBodyFontCannotCover_ShouldKeepSerifFaces()
    {
        var (stage, inputManager) = CreateRenderSpyStageWithGraphicsDevice();
        using (inputManager)
        {
            var spriteBatch = stage.InitializeDrawingState();
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            ReflectionHelpers.SetPrivateField(stage, "_currentCategoryIndex", 0);
            ReflectionHelpers.SetPrivateField(stage, "_focusOnMenu", true);

            var bodyFont = ConfigFontCovering(covers: false);
            var serif = ConfigFontCovering(covers: true);
            var serifBold = ConfigFontCovering(covers: true);
            ReflectionHelpers.SetPrivateField(stage, "_bodyFont", bodyFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", bodyFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_font", serif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", serifBold.Object);

            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            Assert.NotNull(categories);
            var selectedName = categories![0].Name;
            var otherName = categories[1].Name;

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawCategoryMenu", spriteBatch);

            serifBold.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), selectedName,
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
            serif.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), otherName,
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
            bodyFont.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
    }

    [Fact]
    public void BodyFontResolvers_WithTheme_ShouldReturnConfiguredValues()
    {
        var theme = SkinTheme.Parse(new[]
        {
            "Config.FontFamily=ShareTechMono",
            "Config.FontSize=14",
            "Config.BoldFontFamily=ShareTechMono",
            "Config.BoldFontSize=15"
        });

        Assert.Equal("ShareTechMono", ConfigStage.ResolveBodyFontFamily(theme));
        Assert.Equal(14, ConfigStage.ResolveBodyFontSize(theme));
        Assert.Equal("ShareTechMono", ConfigStage.ResolveBodyBoldFontFamily(theme));
        Assert.Equal(15, ConfigStage.ResolveBodyBoldFontSize(theme));
    }

    [Fact]
    public void BodyFontResolvers_WithEmptyTheme_ShouldDisableRolesAndKeepNxDefaults()
    {
        Assert.Equal(string.Empty, ConfigStage.ResolveBodyFontFamily(SkinTheme.Empty));
        Assert.Equal(14, ConfigStage.ResolveBodyFontSize(SkinTheme.Empty));
        Assert.Equal(string.Empty, ConfigStage.ResolveBodyBoldFontFamily(SkinTheme.Empty));
        Assert.Equal(14, ConfigStage.ResolveBodyBoldFontSize(SkinTheme.Empty));
    }

    private static SongFolderPanel OpenSongFoldersPanel(ConfigStage stage, ConfigManager configManager)
    {
        configManager.Config.SongRoots.Clear();
        configManager.Config.SongRoots.Add("/tmp/custom dtx");
        configManager.Config.SongRoots.Add("/tmp/community charts");
        InitializeStageMenu(stage, includePanels: true);
        SelectItemForEditing(stage, "Song Folders");
        SetKeyboardStates(stage, new KeyboardState(Keys.Enter), new KeyboardState());
        ReflectionHelpers.InvokePrivateMethod(stage, "HandleInput");
        SetKeyboardStates(stage, new KeyboardState(), new KeyboardState());

        var panel = ReflectionHelpers.GetPrivateField<SongFolderPanel>(stage, "_songFolderPanel");
        Assert.NotNull(panel);
        Assert.Same(panel, ReflectionHelpers.GetPrivateField<IConfigOverlayPanel>(stage, "_activePanel"));
        Assert.Equal(0, panel!.SelectedRowIndex);
        return panel;
    }

    private static SystemKeyAssignPanel OpenSystemKeyAssignPanel(ConfigStage stage)
    {
        InitializeStageMenu(stage, includePanels: true);
        var panel = ReflectionHelpers.GetPrivateField<SystemKeyAssignPanel>(stage, "_systemPanel");
        Assert.NotNull(panel);
        ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", panel);
        SetKeyboardStates(stage, new KeyboardState(), new KeyboardState());
        return panel!;
    }

    /// <summary>
    /// Injects a press and release through the GameApi path (InputManager.InjectButton),
    /// then runs one input update and one stage update, so both edges drain in the same frame.
    /// </summary>
    private static void TapInjectedKey(ConfigStage stage, InputManager inputManager, Keys key)
    {
        Assert.True(inputManager.InjectButton($"Key.{key}", isPressed: true));
        Assert.True(inputManager.InjectButton($"Key.{key}", isPressed: false));
        RunInputAndStageFrame(stage, inputManager);
    }

    private static void RunInputAndStageFrame(ConfigStage stage, InputManager inputManager)
    {
        inputManager.Update(0.016);
        ReflectionHelpers.InvokePrivateMethod(stage, "OnUpdate", 0.016);
    }

    private sealed class TrackingKeyAssignPanel : IKeyAssignPanel
    {
        public bool IsActive { get; set; }

        public event EventHandler? Closed;
        public event EventHandler? Saved;

        public int UpdateCallCount { get; private set; }
        public int DrawCallCount { get; private set; }
        public double LastDeltaTime { get; private set; }

        public void Activate() => IsActive = true;

        public void Deactivate() => IsActive = false;

        public void Update(double deltaTime, KeyboardState current, KeyboardState previous)
        {
            UpdateCallCount++;
            LastDeltaTime = deltaTime;
        }

        public void Draw(SpriteBatch spriteBatch, IFont? font, IFont? boldFont, Texture2D? whitePixel, int virtualWidth, int virtualHeight,
            IFont? fallbackFont = null, IFont? fallbackBoldFont = null)
        {
            DrawCallCount++;
        }
    }

    private sealed class LifecycleConfigStage : ConfigStage
    {
        public LifecycleConfigStage(BaseGame game)
            : base(game)
        {
        }

        protected override void InitializeGraphics()
        {
            var spriteBatch = ReflectionHelpers.CreateUninitialized<SpriteBatch>();
            var whitePixel = ReflectionHelpers.CreateUninitialized<Texture2D>();
            GC.SuppressFinalize(spriteBatch);
            GC.SuppressFinalize(whitePixel);
            ReflectionHelpers.SetPrivateField(this, "_spriteBatch", spriteBatch);
            ReflectionHelpers.SetPrivateField(this, "_whitePixel", whitePixel);
            ReflectionHelpers.SetPrivateField(this, "_resourceManager", _game.ResourceManager);
            ReflectionHelpers.SetPrivateField(this, "_font", null);
            ReflectionHelpers.SetPrivateField(this, "_boldFont", null);
        }
    }

    /// <summary>
    /// Minimal <see cref="IStage"/> destination for real <see cref="StageManager"/>
    /// navigation tests: tracks activation so a test can assert the manager actually
    /// switched stages without standing up a second real stage.
    /// </summary>
    private sealed class NoOpStage : IStage
    {
        public NoOpStage(StageType type)
        {
            Type = type;
        }

        public StageType Type { get; }
        public StagePhase CurrentPhase { get; private set; } = StagePhase.Inactive;
        public IStageManager? StageManager { get; set; }
        public int ActivateCount { get; private set; }
        public int DeactivateCount { get; private set; }

        public void Activate() => Activate(null);

        public void Activate(StageTransitionPayload? payload)
        {
            ActivateCount++;
            CurrentPhase = StagePhase.Normal;
        }

        public void Deactivate()
        {
            DeactivateCount++;
            CurrentPhase = StagePhase.Inactive;
        }

        public void Update(double deltaTime)
        {
        }

        public void Draw(double deltaTime)
        {
        }

        public void OnTransitionIn(IStageTransition transition) =>
            CurrentPhase = StagePhase.FadeIn;

        public void OnTransitionOut(IStageTransition transition) =>
            CurrentPhase = StagePhase.FadeOut;

        public void OnTransitionComplete() =>
            CurrentPhase = StagePhase.Normal;

        public void Dispose()
        {
        }
    }

    private sealed class RenderSpyConfigStage : ConfigStage
    {
        public RenderSpyConfigStage(BaseGame game)
            : base(game)
        {
        }

        public List<(Rectangle Rectangle, Color Color)> RectangleDrawCalls { get; } = [];

        public int BeginItemClipCount { get; private set; }
        public int EndItemClipCount { get; private set; }

        // The scissor rect applied by BeginItemClip, recorded via the ApplyScissorRectangle seam
        // so a test can assert it matches the item column envelope (the "no spill past the item
        // column" invariant) without a real GraphicsDevice.
        public Rectangle? LastAppliedScissorRectangle { get; private set; }

        // Exposes the pure rasterizer seam so a test can assert ScissorTestEnable is set.
        public RasterizerState GetItemClipRasterizerForTest() => CreateItemClipRasterizer();

        public SpriteBatch InitializeDrawingState()
        {
            var spriteBatch = ReflectionHelpers.CreateUninitialized<SpriteBatch>();
            var whitePixel = ReflectionHelpers.CreateUninitialized<Texture2D>();
            GC.SuppressFinalize(spriteBatch);
            GC.SuppressFinalize(whitePixel);
            ReflectionHelpers.SetPrivateField(this, "_spriteBatch", spriteBatch);
            ReflectionHelpers.SetPrivateField(this, "_whitePixel", whitePixel);
            ReflectionHelpers.SetPrivateField(this, "_font", null);
            ReflectionHelpers.SetPrivateField(this, "_boldFont", null);
            return spriteBatch;
        }

        protected override void BeginDrawFrame(SpriteBatch spriteBatch)
        {
        }

        protected override void EndDrawFrame(SpriteBatch spriteBatch)
        {
        }

        // The item-list clip flushes and reopens the real SpriteBatch and touches the
        // GraphicsDevice scissor state; the spy uses an uninitialized SpriteBatch and has no
        // GraphicsDevice, so no-op the SpriteBatch.End/Begin seams but still let production's
        // BeginItemClip/EndItemClip run for real — exercising the ApplyScissorRectangle(
        // GetItemClipRectangle()) wiring that confines rows to the board. Count the flush calls so
        // a test can assert the list is wrapped in a single balanced clip region.
        protected override void FlushCurrentBatch(SpriteBatch spriteBatch)
        {
            BeginItemClipCount++;
        }

        protected override void BeginClippedBatch(SpriteBatch spriteBatch, RasterizerState? rasterizer)
        {
        }

        protected override void FlushClippedBatch(SpriteBatch spriteBatch)
        {
            EndItemClipCount++;
        }

        protected override void BeginDefaultBatch(SpriteBatch spriteBatch)
        {
        }

        // Record the rect instead of touching a (null) GraphicsDevice.
        protected override void ApplyScissorRectangle(Rectangle rect)
        {
            LastAppliedScissorRectangle = rect;
        }

        // No GraphicsDevice to restore in the spy.
        protected override void RestoreScissorRectangle()
        {
        }

        protected override void DrawFilledRectangle(SpriteBatch spriteBatch, Rectangle destinationRectangle, Color color)
        {
            RectangleDrawCalls.Add((destinationRectangle, color));
        }
    }

    [Theory]
    [InlineData(1, "1 folder")]
    [InlineData(0, "0 folders")]
    [InlineData(3, "3 folders")]
    public void FormatSongFolderCount_ShouldSingularizeOneAndPluralizeOthers(
        int count, string expected)
    {
        Assert.Equal(expected, InvokeStatic<string>("FormatSongFolderCount", count));
    }

    [Fact]
    public void ApplySongRoots_WhenCoordinatorIsBusy_ShouldReturnBusyWithoutPersisting()
    {
        var configData = new ConfigData();
        configData.SongRoots.Clear();
        configData.SongRoots.Add("/old");
        var config = new Mock<IConfigManager>();
        config.SetupGet(m => m.Config).Returns(configData);
        config.Setup(m => m.SetSongRoots(It.IsAny<IReadOnlyList<string>>()))
            .Returns(new SongRootUpdateResult(
                SongRootUpdateStatus.Updated,
                new[] { "/new" },
                Array.Empty<SongRootDiagnostic>()));
        var (stage, inputManager) = CreateStage(config.Object);
        using (inputManager)
        {
            // Pre-acquire the coordinator lease so ApplySongRoots sees a busy state.
            var coordinator = GetCoordinator(stage);
            var lease = coordinator.TryAcquire(ConfigSongOperationKind.NxScoreImport);
            Assert.NotNull(lease);
            using (lease)
            {
                var result = ApplySongRoots(stage, new[] { "/new" });

                Assert.Equal(SongFolderApplyStatus.Busy, result.Status);
                Assert.Contains(result.Diagnostics, d =>
                    d.Message.Contains("Another song operation", StringComparison.Ordinal));
            }

            // SetSongRoots must not have been called while busy.
            config.Verify(m => m.SetSongRoots(
                It.IsAny<IReadOnlyList<string>>()), Times.Never);
        }
    }

    [Fact]
    public async Task ApplySongRoots_WhenSetSongRootsReturnsUpdated_ShouldStartReloadAndReturnStarted()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"dtx-config-started-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var configData = new ConfigData();
            configData.SongRoots.Clear();
            configData.SongRoots.Add("/old");
            var config = new Mock<IConfigManager>();
            config.SetupGet(m => m.Config).Returns(configData);
            config.Setup(m => m.SetSongRoots(It.IsAny<IReadOnlyList<string>>()))
                .Callback<IReadOnlyList<string>>(roots =>
                {
                    configData.SongRoots.Clear();
                    configData.SongRoots.AddRange(roots);
                })
                .Returns(new SongRootUpdateResult(
                    SongRootUpdateStatus.Updated,
                    new[] { tempRoot },
                    Array.Empty<SongRootDiagnostic>()));
            var reloadService = new DelegateReloadService(
                SongLibraryReloadOutcome.Published,
                unavailableRootCount: 0,
                discoveredScoreCount: 5);
            var (stage, inputManager) = CreateStage(
                config.Object,
                reloadService);
            using (inputManager)
            {
                stage.InstallTestBackgroundScope();
                var result = ApplySongRoots(stage, new[] { tempRoot });

                Assert.Equal(SongFolderApplyStatus.Started, result.Status);

                // Wait for the background operation to complete and drain its update.
                await WaitForTerminalUpdateAsync(stage);
                DrainSongOperationUpdates(stage);

                var folderStatus = GetPrivateField<string>(stage, "_songFolderStatus");
                Assert.Contains("Reloaded", folderStatus, StringComparison.Ordinal);
                Assert.False(GetCoordinator(stage).IsBusy);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ApplySongRoots_WhenBackgroundRunnerReturnsNullTask_ShouldReturnPersistenceFailed()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"dtx-config-null-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var configData = new ConfigData();
            configData.SongRoots.Clear();
            configData.SongRoots.Add("/old");
            var config = new Mock<IConfigManager>();
            config.SetupGet(m => m.Config).Returns(configData);
            config.Setup(m => m.SetSongRoots(It.IsAny<IReadOnlyList<string>>()))
                .Returns(new SongRootUpdateResult(
                    SongRootUpdateStatus.Updated,
                    new[] { tempRoot },
                    Array.Empty<SongRootDiagnostic>()));
            // A runner that returns null causes StartSongOperation to return false.
            var (stage, inputManager) = CreateStage(
                config.Object,
                new DelegateReloadService(SongLibraryReloadOutcome.Published, 0, 0),
                backgroundRunner: _ => null!);
            using (inputManager)
            {
                stage.InstallTestBackgroundScope();
                var result = ApplySongRoots(stage, new[] { tempRoot });

                Assert.Equal(SongFolderApplyStatus.PersistenceFailed, result.Status);
                Assert.Contains(result.Diagnostics, d =>
                    d.Message.Contains("reload could not be started", StringComparison.Ordinal));
                Assert.False(GetCoordinator(stage).IsBusy);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void CompleteSongOperation_WhenTaskIsCanceled_ShouldPostCancelledStatus()
    {
        var (stage, inputManager) = CreateStage();
        using (inputManager)
        {
            var scope = stage.InstallTestBackgroundScope();
            var coordinator = GetCoordinator(stage);
            var lease = coordinator.TryAcquire(ConfigSongOperationKind.SongFolderReload)!;
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var canceledTask = Task.FromCanceled<ConfigSongOperationCompletion>(cts.Token);
            SetActiveSongOperation(stage, lease, cts);

            InvokePrivate(
                stage,
                "CompleteSongOperation",
                canceledTask,
                scope,
                lease,
                cts,
                ConfigSongOperationKind.SongFolderReload);

            scope.Drain();
            var status = GetPrivateField<string>(stage, "_songFolderStatus");
            Assert.Contains("cancelled", status, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void CompleteSongOperation_WhenTaskIsFaulted_ShouldEnqueueFailureStatus()
    {
        var (stage, inputManager) = CreateStage();
        using (inputManager)
        {
            var scope = stage.InstallTestBackgroundScope();
            var coordinator = GetCoordinator(stage);
            var lease = coordinator.TryAcquire(ConfigSongOperationKind.SongFolderReload)!;
            using var cts = new CancellationTokenSource();
            var faultedTask = Task.FromException<ConfigSongOperationCompletion>(
                new InvalidOperationException("reload exploded"));
            SetActiveSongOperation(stage, lease, cts);

            InvokePrivate(
                stage,
                "CompleteSongOperation",
                faultedTask,
                scope,
                lease,
                cts,
                ConfigSongOperationKind.SongFolderReload);

            scope.Drain();
            var status = GetPrivateField<string>(stage, "_songFolderStatus");
            Assert.Contains("reload exploded", status, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CompleteSongOperation_WhenTaskSucceeds_ShouldEnqueueCompletionStatus()
    {
        var (stage, inputManager) = CreateStage();
        using (inputManager)
        {
            var scope = stage.InstallTestBackgroundScope();
            var coordinator = GetCoordinator(stage);
            var lease = coordinator.TryAcquire(ConfigSongOperationKind.SongFolderReload)!;
            using var cts = new CancellationTokenSource();
            var successTask = Task.FromResult(
                new ConfigSongOperationCompletion("Reloaded 3 song charts."));
            SetActiveSongOperation(stage, lease, cts);

            InvokePrivate(
                stage,
                "CompleteSongOperation",
                successTask,
                scope,
                lease,
                cts,
                ConfigSongOperationKind.SongFolderReload);

            scope.Drain();
            var status = GetPrivateField<string>(stage, "_songFolderStatus");
            Assert.Equal("Reloaded 3 song charts.", status);
        }
    }

    [Fact]
    public void CompleteSongOperation_WhenTaskIsCanceledForNxImport_ShouldEnqueueNxCancelledStatus()
    {
        var (stage, inputManager) = CreateStage();
        using (inputManager)
        {
            var scope = stage.InstallTestBackgroundScope();
            var coordinator = GetCoordinator(stage);
            var lease = coordinator.TryAcquire(ConfigSongOperationKind.NxScoreImport)!;
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var canceledTask = Task.FromCanceled<ConfigSongOperationCompletion>(cts.Token);
            SetActiveSongOperation(stage, lease, cts);

            InvokePrivate(
                stage,
                "CompleteSongOperation",
                canceledTask,
                scope,
                lease,
                cts,
                ConfigSongOperationKind.NxScoreImport);

            scope.Drain();
            var importStatus = GetPrivateField<string>(stage, "_importStatus");
            Assert.Contains("NX import cancelled", importStatus, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CompleteSongOperation_WhenLeaseSuperseded_ShouldNotApplyTerminalStatus()
    {
        var (stage, inputManager) = CreateStage();
        using (inputManager)
        {
            var scope = stage.InstallTestBackgroundScope();
            var coordinator = GetCoordinator(stage);
            var staleLease = coordinator.TryAcquire(ConfigSongOperationKind.SongFolderReload)!;
            using var staleCts = new CancellationTokenSource();
            var staleTask = Task.FromResult(
                new ConfigSongOperationCompletion("Reloaded 9 song charts."));

            // The lease is released worker-side before the queued terminal post
            // drains; a newer operation then acquires the slot and clears the
            // folder status field.
            staleLease.Dispose();
            var freshLease = coordinator.TryAcquire(ConfigSongOperationKind.NxScoreImport)!;
            using var freshCts = new CancellationTokenSource();
            SetPrivateField(stage, "_songFolderStatus", "");
            SetPrivateField(stage, "_importStatus", "Importing NX scores...");
            SetActiveSongOperation(stage, freshLease, freshCts);

            InvokePrivate(
                stage,
                "CompleteSongOperation",
                staleTask,
                scope,
                staleLease,
                staleCts,
                ConfigSongOperationKind.SongFolderReload);

            scope.Drain();

            // The superseded terminal must not repaint the cleared field or
            // evict the current operation's handles.
            Assert.Equal("", GetPrivateField<string>(stage, "_songFolderStatus"));
            Assert.Equal("Importing NX scores...", GetPrivateField<string>(stage, "_importStatus"));
            Assert.Same(freshCts, GetPrivateField<CancellationTokenSource>(stage, "_songOperationCts"));
            freshLease.Dispose();
        }
    }

    [Fact]
    public void CancelSongOperationForDeactivation_WhenOperationIsActive_ShouldCancelItsToken()
    {
        var (stage, inputManager) = CreateStage();
        using (inputManager)
        {
            using var cts = new CancellationTokenSource();
            SetPrivateField(stage, "_songOperationCts", cts);

            InvokePrivate(stage, "CancelSongOperationForDeactivation");

            Assert.True(cts.IsCancellationRequested);
        }
    }

    [Fact]
    public void CancelSongOperationForDeactivation_WhenCtsIsAlreadyDisposed_ShouldNotThrow()
    {
        var (stage, inputManager) = CreateStage();
        using (inputManager)
        {
            using var cts = new CancellationTokenSource();
            cts.Dispose();
            SetPrivateField(stage, "_songOperationCts", cts);

            // The ObjectDisposedException catch must suppress the error.
            var exception = Record.Exception(() =>
                InvokePrivate(stage, "CancelSongOperationForDeactivation"));
            Assert.Null(exception);
        }
    }

    #region Helpers

    private static void DrainSongOperationUpdates(ConfigStage stage) =>
        stage.BackgroundWork?.Drain();

    private static async Task WaitForTerminalUpdateAsync(ConfigStage stage, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (GetCoordinator(stage).IsBusy)
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("The song operation did not complete in time.");
            await Task.Yield();
        }
    }

    private static void InvokePrivate(ConfigStage stage, string name, params object?[] args)
    {
        var method = typeof(ConfigStage).GetMethod(
            name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(stage, args);
    }

    // Terminal posts apply only while their lease still owns the operation
    // handle, so direct CompleteSongOperation tests must install one first.
    private static void SetActiveSongOperation(
        ConfigStage stage,
        ConfigSongOperationLease lease,
        CancellationTokenSource cts)
    {
        var handleType = typeof(ConfigStage).GetNestedType(
            "ActiveSongOperation", BindingFlags.NonPublic)!;
        SetPrivateField(
            stage,
            "_activeSongOperation",
            Activator.CreateInstance(handleType, lease, cts));
        SetPrivateField(stage, "_songOperationCts", cts);
    }

    private static T GetPrivateField<T>(object target, string name) =>
        ReflectionHelpers.GetPrivateField<T>(target, name);

    private static void SetPrivateField(object target, string name, object? value) =>
        ReflectionHelpers.SetPrivateField(target, name, value);

    #endregion

    // ---- FlushPendingSaveSafely catch branch (a throwing IConfigManager must not trap the user) ----

    [Fact]
    public void FlushPendingSaveSafely_WhenConfigManagerThrows_SwallowsAndDoesNotPropagate()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            // Swap in an IConfigManager whose FlushPendingSave propagates; the safety wrapper
            // must swallow so a save error can never trap the user on the config screen.
            var throwing = new Mock<IConfigManager>();
            throwing.Setup(c => c.FlushPendingSave()).Throws(new IOException("disk full"));
            SetPrivateField(stage, "_configManager", throwing.Object);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "FlushPendingSaveSafely"));

            Assert.Null(ex);
            throwing.Verify(c => c.FlushPendingSave(), Times.Once);
        }
    }

    [Fact]
    public void OnDeactivate_ShouldReleaseFontReferences()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var font = new Mock<IFont>();
            var boldFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", boldFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");

            font.Verify(f => f.RemoveReference(), Times.Once);
            boldFont.Verify(f => f.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_boldFont"));
        }
    }

    [Fact]
    public void Dispose_WhenDisposing_ShouldReleaseFontReferences()
    {
        var (stage, _, inputManager) = CreateStageWithConfig();
        using (inputManager)
        {
            var font = new Mock<IFont>();
            var boldFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_boldFont", boldFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_disposed", false);

            var method = typeof(ConfigStage).GetMethod(
                "Dispose",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(bool) },
                modifiers: null);
            Assert.NotNull(method);
            method!.Invoke(stage, new object[] { true });

            font.Verify(f => f.RemoveReference(), Times.Once);
            boldFont.Verify(f => f.RemoveReference(), Times.Once);
        }
    }
}
