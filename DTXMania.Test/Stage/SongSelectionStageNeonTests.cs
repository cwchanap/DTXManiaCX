#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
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
    private const int Snare = 3;
    private const int Ride = 9;
    private const int LeftCymbal = 0;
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

    [Theory]
    [InlineData(SongSelectionTab.ByLevel, 192, 288)]
    [InlineData(SongSelectionTab.ByArtist, 0, 480)]
    [InlineData(SongSelectionTab.ByAuthor, 288, 480)]
    public void TheClassicIconStrip_ShouldDrawTheIconOfTheTab(SongSelectionTab tab, int x, int y)
    {
        var screen = Enter(new NeonSkinMock { Missing = TexturePath.NeonHeader });
        var icons = new Mock<ITexture>();
        SetPrivateField(screen.Stage, "_tabIcons", icons.Object);
        SetPrivateField(screen.Stage, "_whitePixel", null);

        InvokePrivateMethod(screen.Stage, "DrawTabBar", (SpriteBatch)null!);

        icons.Verify(texture => texture.Draw(
            It.IsAny<SpriteBatch>(),
            It.Is<Rectangle>(target => target.X == SongSelectionUILayout.Tabs.X
                + (int)tab * SongSelectionUILayout.Tabs.IconPitch),
            new Rectangle(x, y, 96, 96),
            It.IsAny<Color>(), 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
        SetPrivateField(screen.Stage, "_tabIcons", null);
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

    [Theory]
    [InlineData(SongSelectionTab.AllSongs, "Gamma")]
    [InlineData(SongSelectionTab.ByLevel, "Level 5.50 – 5.99")]
    [InlineData(SongSelectionTab.ByArtist, "Artist")]
    [InlineData(SongSelectionTab.ByAuthor, "ApproveDTX")]
    public void EnteringAgain_ShouldReturnToTheTabAndItsRow(SongSelectionTab tab, string row)
    {
        var screen = EnterWithLibrary();
        screen.Click(TabCentre(tab));
        screen.Select(row);

        screen.Reenter();

        Assert.Equal(tab, screen.Read().Tab);
        Assert.Equal(row, screen.Selected!.Title);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel, "Level 5.50 – 5.99")]
    [InlineData(SongSelectionTab.ByArtist, "Artist")]
    [InlineData(SongSelectionTab.ByAuthor, "ApproveDTX")]
    public void EnteringAgain_ShouldReturnToTheOpenFolderAndItsSong(SongSelectionTab tab, string folder)
    {
        var screen = EnterWithLibrary();
        screen.Click(TabCentre(tab));
        screen.Select(folder);
        screen.Settle();
        screen.Press("Key.Enter");
        screen.Select("Beta");

        screen.Reenter();

        Assert.Equal(tab, screen.Read().Tab);
        Assert.Equal(new[] { "..", "Alpha", "Beta", "Gamma", "Random Select" }, screen.Titles);
        Assert.Equal("Beta", screen.Selected!.Title);
    }

    [Theory]
    [InlineData(SongSelectionTab.RecentPlays)]
    [InlineData(SongSelectionTab.Bookmarks)]
    public void EnteringAgain_ShouldReturnToTheSongOnAFlatTab(SongSelectionTab tab)
    {
        var screen = EnterWithLibrary();
        screen.Click(TabCentre(tab));
        screen.WaitForRows(3);
        screen.Select("Beta");

        // Newer plays move the song down. Neither its old place nor the first row is right now.
        var beta = screen.FlatRows.Single(song => song.Title == "Beta");
        screen.FlatRows.Remove(beta);
        screen.FlatRows.Add(beta);
        screen.Reenter();
        screen.WaitForRows(3);

        Assert.Equal(tab, screen.Read().Tab);
        Assert.Equal("Beta", screen.Selected!.Title);
    }

    [Fact]
    public void EnteringAgain_ShouldKeepTheFilterAndItsRow()
    {
        var screen = EnterWithLibrary();
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "a" });
        screen.Select("Gamma");

        screen.Reenter();

        Assert.DoesNotContain("Random Select", screen.Titles);
        Assert.Equal("Gamma", screen.Selected!.Title);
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
    [InlineData("Key.A")]
    [InlineData("Key.J")]
    [InlineData("Key.G")]
    [InlineData("Key.S")]
    [InlineData("Key.K")]
    [InlineData("Key.Space")]
    [InlineData("Key.L")]
    [InlineData("Key.F")]
    [InlineData("Key.D")]
    [InlineData("Key.OemSemicolon")]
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

    [Fact]
    public void DrumGuide_PadAndKeyInOneUpdate_ShouldOnlyCloseIt()
    {
        var screen = Enter();
        screen.Press("Key.OemQuestion");
        var before = screen.Read();

        screen.Keyboard.SetState(new KeyboardState(Keys.Enter));
        screen.HitPad(HiHat);
        screen.Frame();
        screen.Keyboard.SetState(new KeyboardState());
        screen.Frame();

        Assert.False(screen.GuideOpen);
        Assert.Equal(before, screen.Read());
    }

    [Theory]
    [InlineData(Keys.Up)]
    [InlineData(Keys.Down)]
    public void DrumGuide_OpenedWhileAnArrowIsHeld_ShouldStayOpen(Keys arrow)
    {
        var screen = Enter();
        // A real key: only those repeat.
        screen.Keyboard.SetState(new KeyboardState(arrow));
        screen.Frame();
        screen.Press("Key.OemQuestion");

        // Well past the 200 ms repeat delay.
        screen.Settle();

        Assert.True(screen.GuideOpen);
    }

    [Theory]
    [InlineData(HiHat)]
    [InlineData(BassDrum)]
    [InlineData(Snare)]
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
    public void DrumGuide_ClosedByAKey_ShouldNotPairTheHitsAroundIt()
    {
        var screen = Enter();

        screen.Press(Screen.Pad(Snare));
        screen.Press("Key.OemQuestion");
        screen.Press("Key.Escape");
        screen.Press(Screen.Pad(Snare));

        Assert.False(screen.Read().Search);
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Click_ThroughTheView_OnTheQuestionMark_ShouldHitItWhereverItMoves(bool boundE, bool boundDelete)
    {
        var screen = Enter();
        if (boundE)
            screen.Rebind(InputCommandType.Activate, Keys.E);
        if (boundDelete)
            screen.Rebind(InputCommandType.MoveUp, Keys.Delete);
        if (boundE || boundDelete)
            screen.Reenter();

        bool author = !boundE;
        bool delete = !boundDelete;

        // On the key hints "?" toggles the captions, at the place after the last hint.
        screen.Press("Key.F2");
        screen.Click(SongSelectionNeonLayout.Help.Ring(
            keyboardHints: true, captions: false, allSongs: true, author, delete).Center);
        Assert.True(screen.Captions);
        screen.Click(SongSelectionNeonLayout.Help.Ring(
            keyboardHints: true, captions: true, allSongs: true, author, delete).Center);
        Assert.False(screen.Captions);

        // On the pads it opens the drum guide.
        screen.Click(SongSelectionNeonLayout.Header.DrumHints.Center);
        screen.Click(SongSelectionNeonLayout.Help.Ring(keyboardHints: false, captions: false, allSongs: true).Center);
        Assert.True(screen.GuideOpen);
        screen.Click(new Point(640, 360));

        // Outside All Songs the row is shorter; "?" sits after its last hint just the
        // same, captions off or on.
        screen.Click(TabCentre(SongSelectionTab.RecentPlays));
        screen.Press("Key.F2");
        screen.Click(SongSelectionNeonLayout.Help.Ring(
            keyboardHints: true, captions: false, allSongs: false, author, delete).Center);
        Assert.True(screen.Captions);
        screen.Click(SongSelectionNeonLayout.Help.Ring(
            keyboardHints: true, captions: true, allSongs: false, author, delete).Center);
        Assert.False(screen.Captions);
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

    [Theory]
    [InlineData(Keys.OemQuestion)]
    [InlineData(Keys.F2)]
    [InlineData(Keys.H)]
    public void NewKeys_BoundToSelect_ShouldOnlySelect(Keys key)
    {
        var screen = Enter();
        screen.Rebind(InputCommandType.Activate, key);

        screen.Press($"Key.{key}");

        Assert.Equal(1, screen.Read().StageChanges);
        Assert.False(screen.KeyboardHints);
        Assert.False(screen.Captions);
        Assert.False(screen.GuideOpen);
    }

    [Fact]
    public void KeyFooter_WithDefaultKeys_ShouldKeepTheArrowsInTheArt()
    {
        var screen = Enter();

        Assert.Equal("ENTER", screen.SelectKeyHint);
        Assert.Empty(screen.ReboundArrowHints);
    }

    [Fact]
    public void KeyFooter_AfterRebinding_ShouldShowTheNewKeys()
    {
        var screen = Enter();
        screen.Stage.Deactivate();
        screen.Rebind(InputCommandType.Activate, Keys.OemQuestion);
        screen.Rebind(InputCommandType.MoveDown, Keys.PageDown);

        screen.Activate();

        Assert.Equal("/", screen.SelectKeyHint);
        var (keycap, name) = Assert.Single(screen.ReboundArrowHints);
        Assert.Equal((new Rectangle(68, 678, 30, 28), "PGDN"), (keycap, name!.Value.Run.Text));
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

    // Leaving Result after a save timed out: the save can still finish while its song is shown.
    [Fact]
    public void Content_WhenASaveFinishesLate_ShouldShowItsScore()
    {
        var screen = Enter();
        Assert.Equal("—", screen.Content.Record!.BestScore);

        screen.Selected!.SetScore(0, new SongScore { BestScore = 725_000, PlayCount = 1 });
        screen.Frame();

        Assert.Equal("725,000", screen.Content.Record!.BestScore);
    }

    [Fact]
    public void Content_WhenASaveOfAnotherDifficultyFinishesLate_ShouldShowItsRate()
    {
        var screen = Enter();
        var score = new SongScore { BestAchievementRate = 52.5, PlayCount = 1, ClearCount = 1 };

        // As the library does: the chart first, then the song's row.
        screen.Selected!.DatabaseSong!.Charts.Last().Scores = new List<SongScore> { score };
        screen.Selected.SetScore(1, score);
        screen.Frame();

        Assert.Equal(0, screen.Content.SelectedCard);
        Assert.Equal("52.50%", screen.Content.Cards[1].Rate);
    }

    [Fact]
    public void Content_OnAnEmptyTab_ShouldBeCleared()
    {
        var screen = Enter();

        screen.Press("Key.Tab");
        screen.Settle();

        Assert.Equal(NeonContentKind.None, screen.Content.Kind);
    }

    // Backing out of a song draws song select once before its first update.
    [Fact]
    public void Activate_ShouldFillTheViewBeforeTheFirstFrame()
    {
        var screen = Enter();
        screen.Press("Key.F2");
        screen.Stage.Deactivate();
        screen.AddToLibrary(Screen.Song("Delta", 4));

        screen.Stage.Activate();

        Assert.Equal("Delta", screen.Content.Title);
        Assert.True(screen.ViewState.KeyboardHints);
        Assert.NotEqual(0, screen.VisibleRows);
    }

    [Fact]
    public void Content_ShouldFollowAPlaySpeedChangedInQuickSettings()
    {
        var screen = Enter();
        foreach (var (speed, rate) in new[] { (100, 80.0), (105, 90.0) })
        {
            screen.Selected!.DatabaseSong!.Charts.First().Scores.Add(new SongScore
            {
                Instrument = EInstrumentPart.DRUMS,
                PlaySpeedPercent = speed,
                BestAchievementRate = rate
            });
        }
        Assert.Null(screen.ViewState.PlaySpeed);
        screen.Press(Screen.Pad(BassDrum));
        screen.Press(Screen.Pad(BassDrum));
        Assert.True(screen.Read().QuickSettings);

        // Stands in for the popup's own edit, which needs FFmpeg.
        screen.Config.PlaySpeedPercent = 105;
        screen.Press(Screen.Pad(LeftCymbal));

        Assert.False(screen.Read().QuickSettings);
        Assert.Equal("90.00%", screen.Content.Cards[0].Rate);
        Assert.Equal(SongSelectionStage.CreatePlaybackProfileText(105, 0), screen.ViewState.PlaySpeed);
    }

    [Fact]
    public void ViewState_ShouldCarryTheFilterSummaryAndTheListMessage()
    {
        var screen = Enter();

        InvokePrivateMethod(screen.Stage, "OnFilterApplied",
            screen.Stage, SongFilterCriteria.Default with { SearchQuery = "zzz" });
        screen.Frame();

        Assert.Equal("Filtered: \"zzz\"", screen.ViewState.FilterSummary);
        Assert.Equal("No songs match this filter", screen.ViewState.Message);

        screen.Press("Key.Tab");
        // The empty message waits for the Recent query on a worker.
        Assert.True(SpinWait.SpinUntil(() =>
        {
            screen.Frame();
            return screen.ViewState.Message == "No recent plays yet";
        }, TimeSpan.FromSeconds(10)), screen.ViewState.Message);
    }

    [Fact]
    public void Content_ShouldShowTheAuthorOfTheRowAndFollowEveryChange()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        var inside = Screen.Song("Beta", 2);
        screen.AddToLibrary(
            Screen.Song("Alpha", 1), SongSelectionStageTestFactory.Box("Pack", Screen.SongFolder, inside));
        SongSelectionStageTestFactory.SaveAuthors(
            screen.Authors, authors => authors.WithFolder(Path.GetDirectoryName(Screen.SongFolder)!, "Above"));
        screen.Activate(withSongs: false);

        string ShownFor(string title)
        {
            screen.Select(title);
            screen.Settle();
            return screen.Content.Author;
        }

        // A song has the nearest author. A folder shows only one set on itself.
        Assert.Equal("Above", ShownFor("Alpha"));
        Assert.Equal("", ShownFor("Pack"));

        SongSelectionStageTestFactory.SaveAuthors(
            screen.Authors, authors => authors.WithFolder(Screen.SongFolder, "ApproveDTX"));
        screen.Frame();

        Assert.Equal("ApproveDTX", screen.Content.Author);
        Assert.Equal("ApproveDTX", ShownFor("Alpha"));

        SongSelectionStageTestFactory.SaveAuthors(
            screen.Authors, authors => authors.WithSong(screen.Selected!, "くだむ"));
        screen.Frame();

        Assert.Equal("くだむ", screen.Content.Author);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AuthorWindow_ShouldBeOnTheScreenOfItsLookOnlyWhileItIsOpen(bool neon)
    {
        var skin = new NeonSkinMock();
        var screen = new Screen(skin, neon);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.Activate(withSongs: false);
        screen.Settle();
        ChartAuthorWindow? Shown() => neon
            ? screen.ViewState.AuthorWindow
            : screen.Field<NxAuthorWindow>("_nxAuthorWindow")!.Window;

        Assert.Null(Shown());
        screen.Press("Key.E");
        Assert.Equal("Alpha", Shown()!.Target.Title);
        Assert.Equal(neon, screen.Field<NxAuthorWindow>("_nxAuthorWindow") == null);

        screen.Press("Key.Escape");
        screen.Frame();
        Assert.Null(Shown());
        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Theory]
    [InlineData(384, 576, true)]
    [InlineData(100, 100, false)]
    public void AuthorWindow_OnNxSkins_ShouldTakeItsCheckMarkOnlyFromAnIconSheet(int width, int height, bool taken)
    {
        var skin = new NeonSkinMock();
        skin.Sizes[TexturePath.UiIcons] = new Point(width, height);
        var screen = new Screen(skin, neon: false);
        _screens.Add(screen);
        screen.Activate();

        var icons = GetPrivateField<ITexture>(screen.Field<NxAuthorWindow>("_nxAuthorWindow")!, "_icons");

        Assert.Equal(taken, icons != null);
        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UiIcons_OnNxSkins_ShouldLoadOnceAndShareBetweenRowsWindowAndIconStrip(bool arcadeIcons)
    {
        var skin = new NeonSkinMock();
        var screen = new Screen(skin, neon: false);
        _screens.Add(screen);
        if (!arcadeIcons)
            skin.Resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Empty);

        screen.Activate();

        skin.Resources.Verify(
            r => r.TryLoadTexture(TexturePath.UiIcons, out It.Ref<ITexture>.IsAny), Times.Once);
        var sheet = screen.Field<ITexture>("_iconSheet");
        Assert.NotNull(sheet);
        Assert.Same(sheet, screen.List.Icons);
        Assert.Same(sheet, GetPrivateField<ITexture>(
            screen.Field<NxAuthorWindow>("_nxAuthorWindow")!, "_icons"));
        if (arcadeIcons)
            Assert.Same(sheet, screen.Field<ITexture>("_tabIcons"));
        else
            Assert.Null(screen.Field<ITexture>("_tabIcons"));

        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Fact]
    public void AuthorWindow_OnNxSkins_ShouldOpenWithoutAReadableIconSheet()
    {
        var screen = new Screen(new NeonSkinMock { ThrowingTexture = TexturePath.UiIcons }, neon: false);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.Activate(withSongs: false);
        screen.Settle();

        screen.Press("Key.E");

        Assert.Equal("Alpha", screen.Field<NxAuthorWindow>("_nxAuthorWindow")!.Window!.Target.Title);
    }

    [Fact]
    public void ViewState_OnAnEmptyLibrary_ShouldCarryTheWholeRecoveryMessage()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.Activate(withSongs: false);
        // 10 px a letter makes the text wider than the NX song bar that classic cuts it to.
        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns<string>(text => new Vector2(text.Length * 10f, 16f));
        SetPrivateField(screen.Stage, "_font", font.Object);

        screen.Frame();

        Assert.Equal(0, screen.VisibleRows);
        Assert.Equal("No usable song folder - see CONFIG > Song Folders", screen.ViewState.Message);
    }

    /// <summary>On the root of a library with three songs, which the flat tabs list too.</summary>
    private Screen EnterWithLibrary()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        var songs = new[] { Screen.Song("Alpha", 1), Screen.Song("Beta", 2), Screen.Song("Gamma", 3) };
        screen.AddToLibrary(songs);
        screen.FlatRows.AddRange(songs);
        SongSelectionStageTestFactory.SaveAuthors(
            screen.Authors, authors => authors.WithFolder(Screen.SongFolder, "ApproveDTX"));
        screen.Activate(withSongs: false);
        return screen;
    }

    private Screen Enter(NeonSkinMock? skin = null, bool neon = true)
    {
        var screen = new Screen(skin ?? new NeonSkinMock(), neon);
        _screens.Add(screen);
        screen.Activate();
        return screen;
    }

    #region Latest songs tab

    private static OnlineSong OnlineSongAt(
        string id, string title, long bytes = 99, int level = 99, double bpm = 0,
        string author = "approvedtx", int day = 1, int chartCount = 1)
    {
        var charts = Enumerable.Range(0, chartCount)
            .Select(index => new OnlineChart("CHART", level + index, bytes, new int[10]))
            .ToArray();
        return new OnlineSong(
            id, title, "List Artist", author, new DateOnly(2026, 12, day), bpm, 120, bytes,
            hasImage: false, hasPreview: false, charts);
    }

    private static OnlineSongList OnlineListOf(params OnlineSong[] songs) => new(songs);

    [Fact]
    public void SevenTabs_ShouldCycleByKeyPadAndClickInOrder()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.OnlineList = OnlineListOf(OnlineSongAt("alpha", "List Alpha"));
        screen.Activate();
        var tabs = screen.AvailableTabs;
        Assert.Equal(SongSelectionTabs.AllTabs, tabs);

        // Key
        foreach (var expected in new[]
                 {
                     SongSelectionTab.RecentPlays, SongSelectionTab.Bookmarks, SongSelectionTab.ByLevel,
                     SongSelectionTab.ByArtist, SongSelectionTab.ByAuthor, SongSelectionTab.LatestSongs,
                     SongSelectionTab.AllSongs
                 })
        {
            screen.Press("Key.Tab");
            Assert.Equal(expected, screen.Read().Tab);
        }

        // Pad (floor tom)
        foreach (var expected in new[]
                 {
                     SongSelectionTab.RecentPlays, SongSelectionTab.Bookmarks, SongSelectionTab.ByLevel,
                     SongSelectionTab.ByArtist, SongSelectionTab.ByAuthor, SongSelectionTab.LatestSongs
                 })
        {
            screen.Press(Screen.Pad(7));
            Assert.Equal(expected, screen.Read().Tab);
        }

        // Click each header slot, including the shifted ones.
        foreach (var expected in new[]
                 {
                     SongSelectionTab.ByAuthor, SongSelectionTab.ByLevel, SongSelectionTab.Bookmarks,
                     SongSelectionTab.RecentPlays, SongSelectionTab.AllSongs
                 })
        {
            screen.Click(TabCentre(expected, tabs));
            Assert.Equal(expected, screen.Read().Tab);
        }
        screen.Click(TabCentre(SongSelectionTab.LatestSongs, tabs));
        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
    }

    [Fact]
    public void SixTabs_WithoutAList_ShouldCycleWithoutTheLatestTab()
    {
        var screen = Enter();
        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);

        foreach (var expected in new[]
                 {
                     SongSelectionTab.RecentPlays, SongSelectionTab.Bookmarks, SongSelectionTab.ByLevel,
                     SongSelectionTab.ByArtist, SongSelectionTab.ByAuthor, SongSelectionTab.AllSongs
                 })
        {
            screen.Press("Key.Tab");
            Assert.Equal(expected, screen.Read().Tab);
        }

        for (int index = 0; index < 6; index++)
        {
            screen.Press(Screen.Pad(7));
            Assert.NotEqual(SongSelectionTab.LatestSongs, screen.Read().Tab);
        }

        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
    }

    [Fact]
    public void OnlineList_AppearingWhileOpen_ShouldNotChangeTheActiveTab()
    {
        var screen = Enter();
        screen.OnlineList = OnlineListOf(OnlineSongAt("alpha", "List Alpha"));

        screen.Frame();

        Assert.Equal(SongSelectionTabs.AllTabs, screen.AvailableTabs);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
        Assert.Equal(1, screen.LatestSongCount);
        Assert.Null(screen.SelectedSongDownloaded);
    }

    [Fact]
    public void OnlineList_DisappearingWhileTheLatestTabIsOpen_ShouldOpenAllSongsAtItsRememberedRowWithoutSound()
    {
        var screen = EnterWithLibrary();
        screen.Select("Beta");
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("alpha", "List Alpha", day: 1), OnlineSongAt("beta", "List Beta", day: 2));
        screen.Frame();
        var tabs = screen.AvailableTabs;
        screen.Click(TabCentre(SongSelectionTab.LatestSongs, tabs));
        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        var sounds = screen.Read().CursorSounds;

        screen.OnlineList = null;
        screen.Frame();

        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
        Assert.Equal("Beta", screen.Selected!.Title);
        Assert.Equal(sounds, screen.Read().CursorSounds);
        Assert.Null(screen.LatestSongCount);
    }

    [Fact]
    public void OnlineList_GoneWhileAway_ShouldOpenAllSongsAtItsRememberedRowAfterReenter()
    {
        var screen = EnterWithLibrary();
        screen.Select("Beta");
        screen.OnlineList = OnlineListOf(OnlineSongAt("alpha", "List Alpha"));
        screen.Frame();
        screen.Click(TabCentre(SongSelectionTab.LatestSongs, screen.AvailableTabs));
        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        var sounds = screen.Read().CursorSounds;

        screen.OnlineList = null;
        screen.Reenter();

        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
        Assert.Equal("Beta", screen.Selected!.Title);
        Assert.Equal(sounds, screen.Read().CursorSounds);
    }

    [Fact]
    public void OnlineList_ChangeShouldWaitWhileAnOverlayIsOpen()
    {
        var screen = Enter();
        screen.Press(Screen.Pad(BassDrum));
        screen.Press(Screen.Pad(BassDrum));
        Assert.True(screen.Read().QuickSettings);

        screen.OnlineList = OnlineListOf(OnlineSongAt("alpha", "List Alpha"));
        screen.Frame();
        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);

        screen.Field<QuickSettingsPopup>("_quickSettingsPopup")!.Close();
        screen.Frame();
        Assert.Equal(SongSelectionTabs.AllTabs, screen.AvailableTabs);
    }

    [Fact]
    public void OnlineList_ChangeShouldWaitWhileAStageChangeIsRunning()
    {
        var screen = Enter();
        screen.Stages.Setup(s => s.IsTransitioning).Returns(true);

        screen.OnlineList = OnlineListOf(OnlineSongAt("alpha", "List Alpha"));
        screen.Frame();
        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);

        screen.Stages.Setup(s => s.IsTransitioning).Returns(false);
        screen.Frame();
        Assert.Equal(SongSelectionTabs.AllTabs, screen.AvailableTabs);
    }

    [Fact]
    public void OnlineList_ChangeShouldWaitWhileTheListMoves()
    {
        var screen = EnterWithLibrary();
        screen.OnlineList = OnlineListOf(OnlineSongAt("alpha", "List Alpha"));
        screen.Frame();
        Assert.Equal(SongSelectionTabs.AllTabs, screen.AvailableTabs);

        screen.List.MoveNext();
        screen.Frame();
        Assert.True(screen.List.IsScrolling);

        screen.OnlineList = null;
        screen.Frame();
        Assert.Equal(SongSelectionTabs.AllTabs, screen.AvailableTabs);

        screen.Settle();
        screen.Frame();
        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);
    }

    [Fact]
    public void NeonHighlight_WhenTheTabCountChanges_ShouldStandOnTheActiveTabAtOnce()
    {
        var screen = Enter();
        screen.Click(TabCentre(SongSelectionTab.RecentPlays));
        Assert.Equal(SongSelectionTab.RecentPlays, screen.Read().Tab);

        screen.OnlineList = OnlineListOf(OnlineSongAt("alpha", "List Alpha"));
        screen.Frame();

        var view = screen.Field<NeonSongSelectView>("_neonView")!;
        var slide = GetPrivateField<TabSlide>(view, "_tabSlide")!;
        Assert.True(slide.IsPlaced);
        Assert.Equal(1f, slide.Position);
        var highlight = SongSelectionNeonLayout.Tabs.Highlight(slide.Position, screen.AvailableTabs.Count);
        Assert.Equal(
            SongSelectionNeonLayout.Tabs.Slot(1, screen.AvailableTabs.Count),
            highlight);
    }

    [Fact]
    public void EmptyOnlineList_ShouldShowNoSongsYet_NoRandomAndNoSearch()
    {
        var screen = Enter();
        screen.OnlineList = OnlineListOf();
        screen.Frame();
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();

        Assert.Empty(screen.Titles);
        Assert.Equal("No songs yet", screen.ViewState.Message);
        Assert.DoesNotContain(screen.Titles, title => title.Contains("Random", StringComparison.Ordinal));

        screen.Press("Key.Back");
        screen.Frame();
        Assert.False(screen.Field<SongSearchFilterModal>("_searchFilterModal")!.IsOpen);
    }

    [Fact]
    public void NotDownloadedRow_ShouldIgnoreConfirmBookmarkEAndDeleteAndMakeNoSound()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(
            Screen.Song("Alpha", 1), Screen.Song("Beta", 2), Screen.Song("Gamma", 3));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("fresh", "Fresh Song", bytes: 99, level: 99, day: 2),
            OnlineSongAt("down", "Down Song", bytes: 0, level: 30, day: 1, author: "down-author"));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        Assert.Equal("Fresh Song", screen.Selected!.Title);
        Assert.False(screen.SelectedSongDownloaded);
        Assert.Equal(2, screen.LatestSongCount);
        Assert.Equal("approvedtx", screen.SelectedChartAuthor);
        var before = screen.Read();

        screen.Press("Key.Enter");
        screen.Press(Screen.Pad(Ride));
        screen.Click(SongSelectionNeonLayout.ConfirmBounds(keyboardHints: false).Center);
        screen.Press("Key.B");
        screen.Press("Key.E");
        screen.Press("Key.Delete");

        var after = screen.Read();
        Assert.Equal(before, after);
        Assert.Null(screen.ViewState.AuthorWindow);
        Assert.Null(screen.Field<ConfirmPrompt>("_deletePrompt"));
        Assert.False(screen.Selected!.DatabaseSong!.IsBookmarked);
    }

    [Fact]
    public void DownloadedRow_ShouldBookmarkOpenAuthorAndStart()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(
            Screen.Song("Alpha", 1), Screen.Song("Beta", 2), Screen.Song("Gamma", 3));
        screen.OnlineList = OnlineListOf(OnlineSongAt("down", "Down Song", bytes: 0, level: 30, author: "down-author"));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        Assert.Equal("Alpha", screen.Selected!.Title);
        Assert.True(screen.SelectedSongDownloaded);
        Assert.Equal("down-author", screen.SelectedChartAuthor);

        screen.Press("Key.B");
        Assert.True(screen.Read().Bookmarked);

        screen.Press("Key.E");
        Assert.NotNull(screen.ViewState.AuthorWindow);
        screen.Press("Key.Escape");
        Assert.Null(screen.ViewState.AuthorWindow);

        var changes = screen.Read().StageChanges;
        screen.Press("Key.Enter");
        Assert.Equal(changes + 1, screen.Read().StageChanges);
        screen.Press(Screen.Pad(Ride));
        Assert.Equal(changes + 2, screen.Read().StageChanges);
        screen.Click(SongSelectionNeonLayout.ConfirmBounds(keyboardHints: false).Center);
        Assert.Equal(changes + 3, screen.Read().StageChanges);
    }

    [Fact]
    public void OnlineListAuthors_ShouldAppearInByAuthor_WithoutOpeningTheLatestTab()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(
            Screen.Song("Alpha", 1), Screen.Song("Beta", 2), Screen.Song("Gamma", 3));
        screen.OnlineList = OnlineListOf(OnlineSongAt("down", "Down Song", bytes: 0, level: 30, author: "approvedtx"));
        screen.Activate(withSongs: false);
        screen.Frame();
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);

        screen.Go(SongSelectionTab.ByAuthor);
        Assert.Contains("approvedtx", screen.Titles);
        var folderIndex = Array.IndexOf(screen.Titles, "approvedtx");
        screen.List.SelectedIndex = folderIndex;
        screen.Press("Key.Enter");
        Assert.Equal(new[] { "..", "Alpha", "Random Select" }, screen.Titles);
        screen.Select("Alpha");
        Assert.Equal("approvedtx", screen.SelectedChartAuthor);
    }

    [Fact]
    public void OnlineList_AuthorsChangedWhileByAuthorIsInAFolder_ShouldKeepItsPlaceInTheNeighbourFolder()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(OnlineSongAt("down", "Down Song", bytes: 0, level: 30, author: "Alice"));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.ByAuthor);
        screen.Select("Alice");
        screen.Press("Key.Enter");
        Assert.Equal(new[] { "..", "Alpha", "Random Select" }, screen.Titles);
        screen.Select("Alpha");

        screen.OnlineList = OnlineListOf(OnlineSongAt("down", "Down Song", bytes: 0, level: 30, author: "Bob"));
        screen.Frame();

        Assert.Equal(SongSelectionTab.ByAuthor, screen.Read().Tab);
        Assert.Equal(new[] { "Bob", "Random Select" }, screen.Titles);
        Assert.Equal("Bob", screen.Selected!.Title);
    }

    [Fact]
    public void OnlineList_AuthorsChangedWhileAnotherTabShows_ByAuthorShouldKeepItsPlaceOnNextUse()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(OnlineSongAt("down", "Down Song", bytes: 0, level: 30, author: "Alice"));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.ByAuthor);
        screen.Select("Alice");
        screen.Press("Key.Enter");
        screen.Select("Alpha");
        screen.Go(SongSelectionTab.AllSongs);

        screen.OnlineList = OnlineListOf(OnlineSongAt("down", "Down Song", bytes: 0, level: 30, author: "Bob"));
        screen.Frame();
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);
        Assert.DoesNotContain("Bob", screen.Titles);

        screen.Go(SongSelectionTab.ByAuthor);
        Assert.Equal(new[] { "Bob", "Random Select" }, screen.Titles);
        Assert.Equal("Bob", screen.Selected!.Title);
    }

    [Fact]
    public void OnlineList_Disappearing_ShouldKeepTheStoredAuthorsForByAuthor()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(OnlineSongAt("down", "Down Song", bytes: 0, level: 30, author: "approvedtx"));
        screen.Activate(withSongs: false);
        Assert.NotEmpty(screen.Authors.Current.Online);

        screen.OnlineList = null;
        screen.Frame();
        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);
        Assert.NotEmpty(screen.Authors.Current.Online);

        screen.Reenter();
        Assert.Equal(SongSelectionTabs.TabsWithoutLatestSongs, screen.AvailableTabs);
        Assert.NotEmpty(screen.Authors.Current.Online);
        screen.Go(SongSelectionTab.ByAuthor);
        Assert.Contains("approvedtx", screen.Titles);
    }

    [Fact]
    public void LocalSongAddedAndRemoved_ShouldChangeTheRowStateInPlaceAndKeepTheSelection()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(OnlineSongAt("fresh", "Fresh Song", bytes: 99, level: 99));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        Assert.Equal("Fresh Song", screen.Selected!.Title);
        Assert.False(screen.SelectedSongDownloaded);
        Assert.Equal(1, screen.LatestSongCount);

        var local = Screen.Song("Local Fresh", 4);
        foreach (var chart in local.DatabaseSong!.Charts)
        {
            chart.FileSize = 99;
            chart.DrumLevel = 99;
        }
        local.ExistingCharts = local.DatabaseSong.Charts.ToArray();
        screen.AddToLibrary(local);
        screen.RefreshLibrary();
        screen.Frame();

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("fresh", screen.Selected!.OnlineSong!.Id);
        Assert.Equal("Local Fresh", screen.Selected.Title);
        Assert.True(screen.SelectedSongDownloaded);
        Assert.Equal(1, screen.LatestSongCount);

        screen.RemoveFromLibrary("Local Fresh");
        screen.RefreshLibrary();
        screen.Frame();

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("fresh", screen.Selected!.OnlineSong!.Id);
        Assert.Equal("Fresh Song", screen.Selected.Title);
        Assert.False(screen.SelectedSongDownloaded);
    }

    [Fact]
    public void LatestSongs_RememberedRow_ShouldSurviveLeavingAndReentering()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("two", "Two", day: 2),
            OnlineSongAt("three", "Three", day: 1));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        screen.Select("Two");

        screen.Reenter();
        screen.Settle();

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("Two", screen.Selected!.Title);
    }

    [Fact]
    public void LatestSongs_NewListWithSongsAbove_ShouldKeepTheSelectedSong()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("two", "Two", day: 2),
            OnlineSongAt("three", "Three", day: 1));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        screen.Select("Two");

        screen.OnlineList = OnlineListOf(
            OnlineSongAt("zero", "Zero", day: 4), OnlineSongAt("one", "One", day: 3),
            OnlineSongAt("two", "Two", day: 2), OnlineSongAt("three", "Three", day: 1));
        screen.Frame();

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("two", screen.Selected!.OnlineSong!.Id);
        Assert.Equal(2, screen.List.SelectedIndex);
    }

    [Fact]
    public void LatestSongs_SelectedSongRemovedFromTheList_ShouldSelectItsNeighbour()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("two", "Two", day: 2),
            OnlineSongAt("three", "Three", day: 1));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        screen.Select("Two");

        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("three", "Three", day: 1));
        screen.Frame();

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("three", screen.Selected!.OnlineSong!.Id);
        Assert.Equal(1, screen.List.SelectedIndex);
    }

    [Fact]
    public void LatestSongs_SelectedSongRemovedWhileAnotherTabShows_ShouldSelectItsNeighbourOnReturn()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("two", "Two", day: 2),
            OnlineSongAt("three", "Three", day: 1));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        screen.Select("Two");
        screen.Go(SongSelectionTab.AllSongs);

        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("three", "Three", day: 1));
        screen.Frame();
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);

        screen.Go(SongSelectionTab.LatestSongs);

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("three", screen.Selected!.OnlineSong!.Id);
        Assert.Equal(1, screen.List.SelectedIndex);
    }

    [Fact]
    public void LatestSongs_SelectedSongRemovedAfterLocalLibraryRefreshOnAnotherTab_ShouldSelectItsNeighbourOnReturn()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("two", "Two", day: 2),
            OnlineSongAt("three", "Three", day: 1));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        screen.Select("Two");
        screen.Go(SongSelectionTab.AllSongs);

        screen.RefreshLibrary();
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("three", "Three", day: 1));
        screen.Frame();
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);

        screen.Go(SongSelectionTab.LatestSongs);

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("three", screen.Selected!.OnlineSong!.Id);
        Assert.Equal(1, screen.List.SelectedIndex);
    }

    [Fact]
    public void LatestSongs_SelectedSongRemovedWhileAwayOnAnotherTab_ShouldSelectItsNeighbourOnReturn()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("two", "Two", day: 2),
            OnlineSongAt("three", "Three", day: 1));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        screen.Select("Two");
        screen.Go(SongSelectionTab.AllSongs);

        screen.Reenter();
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("three", "Three", day: 1));
        screen.Frame();
        Assert.Equal(SongSelectionTab.AllSongs, screen.Read().Tab);

        screen.Go(SongSelectionTab.LatestSongs);

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("three", screen.Selected!.OnlineSong!.Id);
        Assert.Equal(1, screen.List.SelectedIndex);
    }

    [Fact]
    public void LatestSongs_SwitchFromAnotherTabInTheSameFrameAsTakeover_ShouldSelectItsNeighbour()
    {
        var screen = new Screen(new NeonSkinMock(), neon: true);
        _screens.Add(screen);
        screen.AddToLibrary(Screen.Song("Alpha", 1));
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("two", "Two", day: 2),
            OnlineSongAt("three", "Three", day: 1));
        screen.Activate(withSongs: false);
        screen.Go(SongSelectionTab.LatestSongs);
        screen.Settle();
        screen.Select("Two");
        screen.Go(SongSelectionTab.AllSongs);

        InvokePrivateMethod(screen.Stage, "SwitchToTab", SongSelectionTab.LatestSongs);
        screen.OnlineList = OnlineListOf(
            OnlineSongAt("one", "One", day: 3), OnlineSongAt("three", "Three", day: 1));
        screen.Frame();

        Assert.Equal(SongSelectionTab.LatestSongs, screen.Read().Tab);
        Assert.Equal("three", screen.Selected!.OnlineSong!.Id);
        Assert.Equal(1, screen.List.SelectedIndex);
    }

    #endregion

    private static Point TabCentre(SongSelectionTab tab) => TabCentre(tab, SongSelectionTabs.TabsWithoutLatestSongs);

    private static Point TabCentre(SongSelectionTab tab, IReadOnlyList<SongSelectionTab> tabs) =>
        SongSelectionNeonLayout.Tabs.Slot(tabs.ToList().IndexOf(tab), tabs.Count).Center;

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
        private OnlineSongList? _onlineList;
        private long _libraryVersion;

        public Screen(NeonSkinMock skin, bool neon)
        {
            _skin = skin;
            var theme = new List<string> { "Arcade.Icons=true" };
            if (neon)
                theme.Add("SongSelect.Layout=neon");
            skin.Resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(theme));
            // The shared UI font; the status messages need it.
            skin.Resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<FontStyle>()))
                .Returns(Mock.Of<IFont>());

            _input = InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _, new SimulatedMidiDeviceBackend(), Keyboard.GetState);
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
            config.SetupGet(c => c.Config).Returns(Config);
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(_input);
            game.Setup(g => g.ConfigManager).Returns(config.Object);
            game.Setup(g => g.ResourceManager).Returns(skin.Resources.Object);
            game.Setup(g => g.GraphicsManager).Returns(skin.Graphics.Object);
            game.Setup(g => g.SongLibrary).Returns(_library);
            game.Setup(g => g.SongAuthorStore).Returns(Authors);
            game.Setup(g => g.LoggerFactory).Returns(NullLoggerFactory.Instance);
            game.Setup(g => g.GetTextInputSource()).Returns(Mock.Of<ITextInputSource>());
            game.Setup(g => g.CanPerformStageTransition()).Returns(true);

            Stage = new HeadlessStage(
                game.Object, () => Task.FromResult(FlatRows), () => _onlineList)
            { StageManager = _stages.Object };
            SetPrivateField(Stage, "_resourceManager", skin.Resources.Object);
        }

        /// <summary>The online library list the stage sees as Current; set it to switch answers.</summary>
        public OnlineSongList? OnlineList
        {
            get => _onlineList;
            set => _onlineList = value;
        }

        /// <summary>The tabs that are there now.</summary>
        public IReadOnlyList<SongSelectionTab> AvailableTabs => ViewState.AvailableTabs;
        public Mock<IStageManager> Stages => _stages;
        public SongListDisplay List => Display;
        public int? LatestSongCount => ReadTelemetry().LatestSongCount;
        public bool? SelectedSongDownloaded => ReadTelemetry().SelectedSongDownloaded;
        public string? SelectedChartAuthor => ReadTelemetry().SelectedChartAuthor;

        public DTXMania.Game.Lib.GameTelemetrySnapshot ReadTelemetry()
        {
            var telemetry = new DTXMania.Game.Lib.GameTelemetrySnapshot();
            Stage.PopulateTelemetry(telemetry);
            return telemetry;
        }

        public void RefreshLibrary()
        {
            var roots = GetPrivateField<List<SongListNode>>(_library, "_rootSongs")!;
            InvokePrivateMethod(Stage, "ReconcileLibrarySnapshot", new SongLibrarySnapshot(
                ++_libraryVersion, roots.ToList(), new[] { SongFolder }, roots.Count, roots.Count,
                hierarchyVersion: _libraryVersion));
        }

        public void RemoveFromLibrary(string title)
        {
            var roots = GetPrivateField<List<SongListNode>>(_library, "_rootSongs")!;
            roots.RemoveAll(node => node.Title == title);
        }

        /// <summary>The folder of every song.</summary>
        public static readonly string SongFolder =
            Path.Combine(AppContext.BaseDirectory, "TestResults", "neon");

        public SongSelectionStage Stage { get; }
        public SongAuthorStore Authors { get; } = SongSelectionStageTestFactory.CreateAuthorStore();
        /// <summary>The physical keyboard; injected keys never repeat.</summary>
        public ScriptedKeyboardStateProvider Keyboard { get; } = new();
        public ConfigData Config { get; } = new();
        /// <summary>What the Recent and Bookmarks queries return.</summary>
        public List<SongListNode> FlatRows { get; } = new();
        public string?[] Titles => Display.CurrentList.Select(row => row.Title).ToArray();
        public int CursorSounds { get; private set; }
        public bool GuideOpen => Field<bool>("_guideOpen");
        public bool KeyboardHints => Field<bool>("_keyboardHints");
        public bool Captions => Field<bool>("_captions");
        public SongListNode? Selected => Display.SelectedSong;
        public NeonSongSelectContent Content => GetPrivateField<NeonSongSelectContent>(
            GetPrivateField<NeonLeftPanel>(View, "_left")!, "_content")!;

        public NeonViewState ViewState => GetPrivateField<NeonViewState>(View, "_state");
        public int VisibleRows => GetPrivateField<System.Collections.ICollection>(
            GetPrivateField<NeonListPanel>(View, "_list")!, "_visible")!.Count;

        public string SelectKeyHint => GetPrivateField<NeonLabel?>(Footer, "_enter")!.Value.Run.Text;
        public List<(Rectangle Keycap, NeonLabel? Name)> ReboundArrowHints =>
            GetPrivateField<List<(Rectangle, NeonLabel?)>>(Footer, "_reboundArrows")!;

        private NeonFooter Footer => GetPrivateField<NeonFooter>(View, "_footer")!;
        private NeonSongSelectView View => Field<NeonSongSelectView>("_neonView")!;
        private SongListDisplay Display => Field<SongListDisplay>("_songListDisplay")!;

        public static string Pad(int lane) => $"MIDI.{60 + lane}";

        public T? Field<T>(string name) => GetPrivateField<T>(Stage, name);

        public void Activate(bool withSongs = true)
        {
            Stage.Activate();
            var cursor = new Mock<ISound>();
            cursor.Setup(s => s.Play(It.IsAny<float>())).Callback(() => CursorSounds++);
            SetPrivateField(Stage, "_cursorMoveSound", cursor.Object);
            if (withSongs)
                EnterSongFolder();
            Frame();
        }

        private void EnterSongFolder()
        {
            var box = new SongListNode
            {
                Type = NodeType.Box,
                Title = "Box",
                Children = new List<SongListNode> { Song("Alpha", 1), Song("Beta", 2), Song("Gamma", 3) }
            };
            SongSelectionStageTestFactory.AllSongsBrowse(Stage).CurrentList = new List<SongListNode> { box };
            InvokePrivateMethod(Stage, "NavigateIntoBox", box);
            Display.SelectedIndex = 1;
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

        /// <summary>Gives a command one new key, as System Key Assign does.</summary>
        public void Rebind(InputCommandType command, Keys key)
        {
            foreach (var (old, _) in _input.GetKeyMappingSnapshot().Where(pair => pair.Value == command))
                _input.RemoveKeyMapping(old);
            _input.AddKeyMapping(key, command);
        }

        /// <summary>A real MIDI note, which arrives with the next update.</summary>
        public void HitPad(int lane) => Assert.True(_input.InjectMidiNote(60 + lane, 100, isPressed: true));

        public void AddToLibrary(params SongListNode[] songs)
        {
            GetPrivateField<List<SongListNode>>(_library, "_rootSongs")!.AddRange(songs);
            SetPrivateField(_library, "_currentSearchPaths", new[] { AppContext.BaseDirectory });
        }

        public void Select(string title) => Display.SelectedIndex = Array.IndexOf(Titles, title);

        /// <summary>Leaves song select, as starting a song does, and comes back.</summary>
        public void Reenter()
        {
            Stage.Deactivate();
            SetPrivateField(Stage, "_resourceManager", _skin.Resources.Object);
            Stage.Activate();
            Frame();
        }

        public void WaitForRows(int count)
        {
            Assert.True(SpinWait.SpinUntil(() =>
            {
                Frame();
                return Titles.Length == count;
            }, TimeSpan.FromSeconds(5)));
        }

        public void Click(Point point)
        {
            Assert.True(_input.InjectMouseClick(point.X, point.Y));
            Frame();
        }

        public void Go(SongSelectionTab tab)
        {
            InvokePrivateMethod(Stage, "SwitchToTab", tab);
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

        public static SongListNode Song(string title, int songId)
        {
            var song = new SongEntity { Id = songId, Title = title, Artist = "Artist" };
            var charts = new[] { 30, 55 }.Select(level => new SongChart
            {
                Song = song,
                FilePath = Path.Combine(SongFolder, $"{title}-{level}.dtx"),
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
            public HeadlessStage(
                IStageGame game,
                Func<Task<List<SongListNode>>> loadFlatRows,
                Func<OnlineSongList?>? onlineListProvider = null)
                : base(game, createPreviewInstance: null,
                    loadRecentPlaysAsync: loadFlatRows,
                    loadBookmarkedNodesAsync: loadFlatRows,
                    setBookmarkAsync: (_, _, _) => Task.CompletedTask,
                    mouseStateProvider: () => TestMouseStates.At(0, 0, pressed: false),
                    onlineListProvider: onlineListProvider)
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
