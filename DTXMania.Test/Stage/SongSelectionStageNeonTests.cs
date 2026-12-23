#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;

namespace DTXMania.Test.Stage;

/// <summary>
/// Song select on a CX Neon skin (HPA-1107), through a real activation and the real input
/// manager: which layout it takes, the tabs, the hints, the drum guide and the new keys.
/// No graphics device; skin art and fonts are mocks.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongSelectionStageNeonTests : IDisposable
{
    private const int HiHat = 1;
    private const int BassDrum = 5;
    private const int FloorTom = 7;
    private const int Ride = 9;
    private const string ClickATab = "click a tab";

    private readonly List<Screen> _screens = new();

    public void Dispose() => _screens.ForEach(screen => screen.Dispose());

    [Fact]
    public void Activate_OnANeonSkin_ShouldHideTheNxComponentsBehindTheView()
    {
        var screen = Enter();

        Assert.NotNull(screen.Field<NeonSongSelectView>("_neonView"));
        var main = screen.Field<UIPanel>("_mainPanel")!;
        Assert.Collection(main.Children,
            child => Assert.False(Assert.IsType<UIPanel>(child).Visible),
            child => Assert.IsType<SongSearchFilterModal>(child),
            child => Assert.IsType<QuickSettingsPopup>(child));
        Assert.Equal(Color.Transparent, main.BackgroundColor);
    }

    [Fact]
    public void Activate_WithMissingNeonArt_ShouldKeepTheClassicLayoutWithItsIconStrip()
    {
        var screen = Enter(new NeonSkinMock { Missing = TexturePath.NeonHeader });

        Assert.Null(screen.Field<NeonSongSelectView>("_neonView"));
        Assert.NotNull(screen.Field<ITexture>("_tabIcons"));
        var main = screen.Field<UIPanel>("_mainPanel")!;
        Assert.True(Assert.IsType<UIPanel>(main.Children[0]).Visible);
        Assert.NotEqual(Color.Transparent, main.BackgroundColor);
        screen.Click(TabCentre(SongSelectionTab.RecentPlays));
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
    }

    [Fact]
    public void Activate_WithAWrongSizeIconSheet_ShouldKeepTheClassicLayoutWithItsTextStrip()
    {
        var skin = new NeonSkinMock();
        skin.Sizes[TexturePath.UiIcons] = new Point(100, 100);

        var screen = Enter(skin);

        Assert.Null(screen.Field<NeonSongSelectView>("_neonView"));
        Assert.Null(screen.Field<ITexture>("_tabIcons"));
        Assert.Null(screen.Field<SongSelectionCornerTabs>("_cornerTabs"));
        screen.Click(TabCentre(SongSelectionTab.RecentPlays));
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
    }

    [Fact]
    public void Deactivate_ShouldReleaseTheViewsArtAndFonts()
    {
        var skin = new NeonSkinMock();
        var screen = Enter(skin);

        screen.Stage.Deactivate();

        skin.AssertNothingHeld();
        skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
    }

    [Fact]
    public void Click_OnAnInactiveTab_ShouldSwitchOnceWithTheCursorSound()
    {
        var screen = Enter();

        screen.Click(TabCentre(SongSelectionTab.AllSongs));
        Assert.Equal(0, screen.CursorSounds);

        screen.Click(TabCentre(SongSelectionTab.RecentPlays));
        Assert.Equal(SongSelectionTab.RecentPlays, screen.Read().Tab);
        Assert.Equal(1, screen.CursorSounds);
    }

    [Theory]
    [InlineData("Key.Back")]
    [InlineData("quick settings")]
    public void Click_UnderAnOverlay_ShouldNotReachATab(string overlay)
    {
        var screen = Enter();
        if (overlay == "quick settings")
        {
            screen.Press(Screen.Pad(BassDrum));
            screen.Press(Screen.Pad(BassDrum));
            Assert.True(screen.Read().QuickSettings);
        }
        else
        {
            screen.Press(overlay);
            Assert.True(screen.Read().Search);
        }

        screen.Click(TabCentre(SongSelectionTab.Bookmarks));

        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
    }

    [Fact]
    public void Pad_WithoutTheGuide_ShouldActAsUsual()
    {
        var screen = Enter();

        screen.Press(Screen.Pad(Ride));

        Assert.Equal(1, screen.Read().StageChanges);
    }

    [Theory]
    [InlineData("MIDI.60")]
    [InlineData("MIDI.61")]
    [InlineData("MIDI.62")]
    [InlineData("MIDI.63")]
    [InlineData("MIDI.64")]
    [InlineData("MIDI.65")]
    [InlineData("MIDI.66")]
    [InlineData("MIDI.67")]
    [InlineData("MIDI.68")]
    [InlineData("MIDI.69")]
    [InlineData("Key.Enter")]
    [InlineData("Key.Escape")]
    [InlineData("Key.Tab")]
    [InlineData("Key.Back")]
    [InlineData("Key.B")]
    [InlineData("Key.F2")]
    [InlineData("Key.H")]
    [InlineData("Key.OemQuestion")]
    [InlineData("Key.Down")]
    [InlineData("Key.Space")]
    [InlineData(ClickATab)]
    public void DrumGuide_AnyInput_ShouldOnlyCloseIt(string input)
    {
        var screen = Enter();
        screen.Press("Key.OemQuestion");
        Assert.True(screen.GuideOpen);
        var before = screen.Read();

        if (input == ClickATab)
            screen.Click(TabCentre(SongSelectionTab.RecentPlays));
        else
            screen.Press(input);
        screen.Frame();

        Assert.False(screen.GuideOpen);
        Assert.Equal(before, screen.Read());
    }

    [Theory]
    [InlineData(HiHat)]
    [InlineData(BassDrum)]
    [InlineData(FloorTom)]
    public void DrumGuide_ClosingHit_ShouldNotCountTowardsADoubleHit(int lane)
    {
        var screen = Enter();
        bool DoubleHitActed() => lane switch
        {
            HiHat => screen.Read().Difficulty != 0,
            BassDrum => screen.Read().QuickSettings,
            _ => screen.Read().Search
        };
        // Neither the hit before the guide opened nor the one that closes it is half a pair.
        screen.Press(Screen.Pad(lane));
        screen.Press("Key.OemQuestion");
        screen.Press(Screen.Pad(lane));
        screen.Press(Screen.Pad(lane));
        Assert.False(DoubleHitActed());

        screen.Press(Screen.Pad(lane));
        Assert.True(DoubleHitActed());
    }

    [Fact]
    public void DrumGuide_ShiftQuestionMark_ShouldCloseItAndLeaveItClosed()
    {
        var screen = Enter();
        screen.Press("Key.OemQuestion");

        screen.Hold("Key.LeftShift");
        Assert.True(screen.GuideOpen);
        screen.Press("Key.OemQuestion");
        screen.Release("Key.LeftShift");

        Assert.False(screen.GuideOpen);
    }

    [Fact]
    public void QuestionMark_ShouldOpenTheGuideOnPadHintsAndSwitchCaptionsOnKeyHints()
    {
        var screen = Enter();

        screen.Press("Key.F2");
        screen.Press("Key.OemQuestion");
        Assert.False(screen.GuideOpen);
        Assert.True(screen.Captions);

        screen.Press("Key.F2");
        screen.Press("Key.OemQuestion");
        Assert.True(screen.GuideOpen);
        Assert.True(screen.Captions);
    }

    [Fact]
    public void Click_OnHeaderAndFooterTargets_ShouldSwitchHintsAndOpenTheGuideAndSearch()
    {
        var screen = Enter();

        screen.Click(SongSelectionNeonLayout.Header.KeyboardHints.Center);
        Assert.True(screen.KeyboardHints);
        screen.Click(SongSelectionNeonLayout.Help.Ring(keyboardHints: true, captions: false, allSongs: true).Center);
        Assert.True(screen.Captions);
        screen.Click(SongSelectionNeonLayout.Header.DrumHints.Center);
        Assert.False(screen.KeyboardHints);
        screen.Click(SongSelectionNeonLayout.Help.Ring(keyboardHints: false, captions: true, allSongs: true).Center);
        Assert.True(screen.GuideOpen);

        screen.Click(new Point(640, 360));
        screen.Click(SongSelectionNeonLayout.ListHeader.SearchIcon.Center);

        Assert.True(screen.Read().Search);
    }

    [Fact]
    public void NewKeys_OnAClassicSkin_ShouldDoNothing()
    {
        var screen = Enter(neon: false);

        screen.Press("Key.F2");
        screen.Press("Key.H");
        screen.Press("Key.OemQuestion");

        Assert.False(screen.KeyboardHints);
        Assert.False(screen.Captions);
        Assert.False(screen.GuideOpen);
    }

    [Fact]
    public void NewKeys_WhileTypingInSearch_ShouldDoNothing()
    {
        var screen = Enter();
        screen.Press("Key.Back");

        screen.Press("Key.F2");
        screen.Press("Key.H");
        screen.Press("Key.OemQuestion");

        Assert.True(screen.Read().Search);
        Assert.False(screen.KeyboardHints);
        Assert.False(screen.Captions);
        Assert.False(screen.GuideOpen);
    }

    [Fact]
    public void HintChoice_ShouldSurviveLeavingAndReentering()
    {
        var screen = Enter();
        screen.Press("Key.F2");
        screen.Press("Key.H");

        screen.Stage.Deactivate();
        screen.Activate();

        Assert.True(screen.KeyboardHints);
        Assert.True(screen.Captions);
    }

    [Fact]
    public void Reentering_AfterLeavingWithTheGuideOpen_ShouldStartWithoutIt()
    {
        var screen = Enter();
        screen.Press("Key.OemQuestion");

        screen.Stage.Deactivate();
        screen.Activate();

        Assert.False(screen.GuideOpen);
    }

    [Fact]
    public void Content_ShouldFollowTheRowAtRestItsDifficultyAndItsBookmark()
    {
        var screen = Enter();
        Assert.Equal("Alpha", screen.Content.Title);
        Assert.Equal(0, screen.Content.SelectedCard);

        screen.Press("Key.Right");
        Assert.Equal(1, screen.Content.SelectedCard);
        screen.Press("Key.Left");
        Assert.Equal(0, screen.Content.SelectedCard);

        screen.Press("Key.B");
        Assert.True(screen.Content.IsBookmarked);
        // A failed write puts the flag back without raising anything.
        screen.Selected!.DatabaseSong!.IsBookmarked = false;
        screen.Frame();
        Assert.False(screen.Content.IsBookmarked);

        screen.Press("Key.Down");
        Assert.Equal("Alpha", screen.Content.Title);
        screen.Settle();
        Assert.Equal("Beta", screen.Content.Title);
    }

    [Fact]
    public void Content_OnAnEmptyTab_ShouldBeCleared()
    {
        var screen = Enter();

        screen.Press("Key.Tab");
        screen.Settle();

        Assert.Equal(NeonContentKind.None, screen.Content.Kind);
    }

    private Screen Enter(NeonSkinMock? skin = null, bool neon = true)
    {
        var screen = new Screen(skin ?? new NeonSkinMock(), neon);
        _screens.Add(screen);
        screen.Activate();
        return screen;
    }

    private static Point TabCentre(SongSelectionTab tab) => SongSelectionNeonLayout.Tabs
        .Slot(SongSelectionNeonLayout.Tabs.Order.ToList().IndexOf(tab), captions: false).Center;

    private record struct ScreenState(
        SongSelectionTab Tab, string? Selected, int Difficulty, int Rows, bool Bookmarked,
        bool QuickSettings, bool Search, bool KeyboardHints, bool Captions, int StageChanges, int CursorSounds);

    /// <summary>A song select inside a folder of three two-chart songs, the first one selected.</summary>
    private sealed class Screen : IDisposable
    {
        private readonly NeonSkinMock _skin;
        private readonly InputManager _input;
        private readonly SongLibrary _library;
        private readonly Mock<IStageManager> _stages = new();

        public Screen(NeonSkinMock skin, bool neon)
        {
            _skin = skin;
            var theme = new List<string> { "Arcade.Icons=true", "SongSelect.ShowTabs=true" };
            if (neon)
                theme.Add("SongSelect.Layout=neon");
            skin.Resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(theme));

            _input = InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
            _input.PadCommandResolver = lane => DrumPadSystemKeys.GetCommand(StageType.SongSelect, lane);
            for (int lane = 0; lane < 10; lane++)
                _input.KeyBindings.BindButton(Pad(lane), lane);

            var databasePath = Path.Combine(Path.GetTempPath(), $"songselect_neon_{Guid.NewGuid():N}.db");
            TestTempArtifactTracker.RegisterFile(databasePath);
            _library = new SongLibrary(new SongDatabase(databasePath));
            _library.InitializeAsync().GetAwaiter().GetResult();
            // An initialized library is taken during activation, not by a later frame that
            // would replace the folder set up below.
            _library.SetInitialized();

            var config = new Mock<IConfigManager>();
            config.SetupGet(c => c.Config).Returns(new ConfigData());
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(_input);
            game.Setup(g => g.ConfigManager).Returns(config.Object);
            game.Setup(g => g.ResourceManager).Returns(skin.Resources.Object);
            game.Setup(g => g.GraphicsManager).Returns(skin.Graphics.Object);
            game.Setup(g => g.SongLibrary).Returns(_library);
            game.Setup(g => g.LoggerFactory).Returns(NullLoggerFactory.Instance);
            game.Setup(g => g.GetTextInputSource()).Returns(Mock.Of<ITextInputSource>());
            game.Setup(g => g.CanPerformStageTransition()).Returns(true);

            Stage = new HeadlessStage(game.Object) { StageManager = _stages.Object };
            SetPrivateField(Stage, "_resourceManager", skin.Resources.Object);
        }

        public SongSelectionStage Stage { get; }
        public int CursorSounds { get; private set; }
        public bool GuideOpen => Field<bool>("_guideOpen");
        public bool KeyboardHints => Field<bool>("_keyboardHints");
        public bool Captions => Field<bool>("_captions");
        public SongListNode? Selected => Display.SelectedSong;
        public NeonSongSelectContent Content => GetPrivateField<NeonSongSelectContent>(
            GetPrivateField<NeonLeftPanel>(Field<NeonSongSelectView>("_neonView")!, "_left")!, "_content")!;

        private SongListDisplay Display => Field<SongListDisplay>("_songListDisplay")!;

        public static string Pad(int lane) => $"MIDI.{60 + lane}";

        public T? Field<T>(string name) => GetPrivateField<T>(Stage, name);

        public void Activate()
        {
            Stage.Activate();
            var cursor = new Mock<ISound>();
            cursor.Setup(s => s.Play(It.IsAny<float>())).Callback(() => CursorSounds++);
            SetPrivateField(Stage, "_cursorMoveSound", cursor.Object);

            var box = new SongListNode
            {
                Type = NodeType.Box,
                Title = "Box",
                Children = new List<SongListNode> { Song("Alpha", 1), Song("Beta", 2), Song("Gamma", 3) }
            };
            SetPrivateField(Stage, "_currentSongList", new List<SongListNode> { box });
            InvokePrivateMethod(Stage, "NavigateIntoBox", box);
            Display.SelectedIndex = 1;
            Frame();
        }

        public void Frame()
        {
            _input.Update(0.016);
            Stage.Update(0.016);
        }

        /// <summary>Runs frames until the list is at rest.</summary>
        public void Settle()
        {
            for (int frame = 0; frame < 100; frame++)
                Frame();
            Assert.True(Display.IsScrollComplete);
        }

        public void Hold(string buttonId)
        {
            Assert.True(_input.InjectButton(buttonId, true));
            Frame();
        }

        public void Release(string buttonId)
        {
            Assert.True(_input.InjectButton(buttonId, false));
            Frame();
        }

        public void Press(string buttonId)
        {
            Hold(buttonId);
            Release(buttonId);
        }

        public void Click(Point point)
        {
            Assert.True(_input.InjectMouseClick(point.X, point.Y));
            Frame();
        }

        public ScreenState Read()
        {
            var telemetry = new GameTelemetrySnapshot();
            Stage.PopulateTelemetry(telemetry);
            return new ScreenState(
                Enum.Parse<SongSelectionTab>(telemetry.SongSelectTab!),
                Selected?.Title,
                Field<int>("_currentDifficulty"),
                Display.CurrentList.Count,
                Selected?.DatabaseSong?.IsBookmarked == true,
                Field<QuickSettingsPopup>("_quickSettingsPopup")!.IsOpen,
                Field<SongSearchFilterModal>("_searchFilterModal")!.IsOpen,
                KeyboardHints,
                Captions,
                _stages.Invocations.Count(call => call.Method.Name == nameof(IStageManager.ChangeStage)),
                CursorSounds);
        }

        public void Dispose()
        {
            Stage.Deactivate();
            _input.Dispose();
            _library.Dispose();
        }

        private static SongListNode Song(string title, int songId)
        {
            var song = new SongEntity { Id = songId, Title = title, Artist = "Artist" };
            var charts = new[] { 30, 55 }.Select(level => new SongChart
            {
                Song = song,
                FilePath = Path.Combine(AppContext.BaseDirectory, "TestResults", "neon", $"{title}-{level}.dtx"),
                HasDrumChart = true,
                DrumLevel = level
            }).ToList();
            song.Charts = charts;
            var scores = new SongScore[5];
            scores[0] = new SongScore();
            scores[1] = new SongScore();
            return new SongListNode
            {
                Type = NodeType.Score,
                Title = title,
                DatabaseSongId = songId,
                DatabaseSong = song,
                DatabaseChart = charts[0],
                Scores = scores
            };
        }

        private sealed class HeadlessStage : SongSelectionStage
        {
            public HeadlessStage(IStageGame game)
                : base(game, createPreviewInstance: null,
                    setBookmarkAsync: (_, _, _) => Task.CompletedTask,
                    mouseStateProvider: () => TestMouseStates.At(0, 0, pressed: false))
            {
            }

            protected override void InitializeGraphicsResources()
            {
            }

            protected override void InitializeStageRenderTargets()
            {
            }
        }
    }
}
