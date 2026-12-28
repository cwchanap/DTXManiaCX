using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Moq;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The E key and the Chart author window in song select: when it opens, what it takes from
/// the screen behind it, saving, and where the cursor of By author goes. Real keys, pads,
/// clicks and typed characters go through the real input manager.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongSelectionStageAuthorWindowTests : IDisposable
{
    private const int HighTom = 4;
    private const int LowTom = 6;
    private const int FloorTom = 7;
    private const int LeftCymbal = 0;
    private const int RightCymbal = 8;

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "author-stage", "songs");

    private readonly List<Screen> _screens = new();

    public void Dispose() => _screens.ForEach(screen => screen.Dispose());

    #region Opening

    [Fact]
    public void E_ShouldOfferTheSameTargetsOnEveryTab()
    {
        var screen = Enter();
        var song = Song("Evergreen", 1, "Winter pack", 245, 735);
        screen.FlatRows.Add(Song("Evergreen", 1, "Winter pack", 245, 735));
        screen.Load(song, Song("Frost", 2, "Winter pack", 500), Song("Summer", 3, "Other", 500));

        foreach (var tab in Enum.GetValues<SongSelectionTab>())
        {
            screen.Go(tab);
            if (tab is SongSelectionTab.RecentPlays or SongSelectionTab.Bookmarks)
                screen.WaitFor(() => screen.Titles.Length == 1);
            else if (tab != SongSelectionTab.AllSongs)
                screen.OpenFolderWith("Evergreen");
            screen.Select("Evergreen");

            screen.Tap(Keys.E);

            Assert.NotNull(screen.Window);
            Assert.Same(song, screen.Window.Target.Song);
            screen.Tap(Keys.Right);
            Assert.Equal(Path.Combine(Root, "Winter pack"), screen.Window.Target.Folder);
            Assert.Equal(2, screen.Window.Target.Songs.Count);
            screen.Tap(Keys.Escape);
            Assert.Null(screen.Window);
        }
    }

    [Fact]
    public void E_OnABoxInAllSongs_ShouldOpenOnTheBox()
    {
        var screen = Enter();
        screen.Load(
            SongSelectionStageTestFactory.Box("Club", Path.Combine(Root, "Club"), Song("In the club", 1, "Club", 500)),
            Song("Outside", 2, "", 500));
        screen.Select("Club");

        screen.Tap(Keys.E);

        Assert.Equal(Path.Combine(Root, "Club"), screen.Window!.Target.Folder);
    }

    [Fact]
    public void E_WithAFilter_ShouldOpenOnTheFilteredSong()
    {
        var screen = Enter();
        screen.Load(Song("Paper", 1, "Pack", 500), Song("Solar", 2, "Pack", 500));
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            DTXMania.Game.Lib.Song.Filtering.SongFilterCriteria.Default with { SearchQuery = "Solar" });

        screen.Tap(Keys.E);

        Assert.Equal("Solar", screen.Window!.Target.Title);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void E_OnWhatIsNoSongAndNoFolderOnDisk_ShouldDoNothing(SongSelectionTab tab)
    {
        var screen = Enter();
        screen.Load(Song("Paper", 1, "Pack", 500));

        screen.Go(tab);
        screen.Tap(Keys.E);
        Assert.Null(screen.Window);

        screen.Tap(Keys.Enter);
        Assert.Equal(NodeType.BackBox, screen.Selected!.Type);
        screen.Tap(Keys.E);
        Assert.Null(screen.Window);

        screen.Select("Random Select");
        screen.Tap(Keys.E);
        Assert.Null(screen.Window);
    }

    [Fact]
    public void E_BeforeTheLibraryIsThere_ShouldDoNothing()
    {
        var screen = Enter();

        screen.Tap(Keys.E);

        Assert.Null(screen.Window);
    }

    [Fact]
    public void E_OnASongThatIsGone_ShouldDoNothing()
    {
        var screen = Enter();
        screen.FlatRows.Add(Song("Gone", 9, "Pack", 500));
        screen.Load(Song("Gone", 9, "Pack", 500), Song("Paper", 1, "Pack", 500));
        screen.Go(SongSelectionTab.RecentPlays);
        screen.WaitFor(() => screen.Titles.Length == 1);
        screen.Display.CurrentList[0].DatabaseSongId = 77;
        screen.Display.CurrentList[0].DatabaseSong = Song("Gone", 77, "Elsewhere", 500).DatabaseSong;
        screen.Display.CurrentList[0].ExistingCharts = null;

        screen.Tap(Keys.E);

        Assert.Null(screen.Window);
    }

    [Theory]
    [InlineData("_searchFilterModal")]
    [InlineData("_quickSettingsPopup")]
    [InlineData("_guideOpen")]
    public void E_UnderAnotherOverlay_ShouldDoNothing(string overlay)
    {
        var screen = Enter();
        screen.Load(Song("Paper", 1, "Pack", 500));
        if (overlay == "_searchFilterModal")
            screen.Search.Open(null);
        else if (overlay == "_guideOpen")
            SetPrivateField(screen.Stage, "_guideOpen", true);
        else
            screen.QuickSettings.Open(QuickSettingsPopup.CreateItems(screen.ConfigManager, () => false));

        screen.Tap(Keys.E);

        Assert.Null(screen.Window);
    }

    [Fact]
    public void E_ThatHasASystemCommand_ShouldOnlyDoThat()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));
        screen.Input.AddKeyMapping(Keys.E, InputCommandType.MoveDown);

        screen.Tap(Keys.E);
        screen.Settle();

        Assert.Null(screen.Window);
        Assert.Equal("Two", screen.Selected!.Title);
    }

    [Fact]
    public void AnInjectedE_ShouldOpenTheWindow()
    {
        var screen = Enter();
        screen.Load(Song("Paper", 1, "Pack", 500));

        screen.Input.InjectButton("Key.E", true);
        screen.Frame();

        Assert.NotNull(screen.Window);
    }

    [Fact]
    public void Pads_ShouldNotOpenTheWindow()
    {
        var screen = Enter();
        screen.Load(Song("Paper", 1, "Pack", 500));

        for (int lane = 0; lane < 10; lane++)
        {
            if (lane is LeftCymbal or RightCymbal or 9)
                continue;
            screen.Hit(lane);
            Assert.Null(screen.Window);
        }
    }

    [Theory]
    [InlineData(Keys.Down, 0)]
    [InlineData(Keys.Up, 0)]
    [InlineData(Keys.Down, 2)]
    [InlineData(Keys.Tab, 0)]
    public void E_WhileTheRowIsChanging_ShouldNotOpen(Keys move, int row)
    {
        foreach (bool sameUpdate in new[] { true, false })
        {
            var screen = Enter();
            screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500), Song("Three", 3, "Pack", 500));
            screen.Go(SongSelectionTab.ByArtist);
            screen.Tap(Keys.Enter);
            screen.Display.SelectedIndex = 1 + row;

            if (sameUpdate)
            {
                screen.Hold(move, Keys.E);
            }
            else if (move != Keys.Tab)
            {
                screen.Hold(move);
                screen.Hold(move, Keys.E);
            }

            Assert.Null(screen.Window);
            screen.Hold();
            screen.Settle();
            Assert.Null(screen.Window);
        }
    }

    [Fact]
    public void E_AfterTheRowSettled_ShouldOpenOnIt()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));

        screen.Tap(Keys.Down);
        screen.Settle();
        screen.Tap(Keys.E);

        Assert.Equal("Two", screen.Window!.Target.Title);
    }

    [Fact]
    public void TheOpeningE_ShouldNotBeTyped()
    {
        var screen = Enter();
        screen.Load(Song("Paper", 1, "Pack", 500));

        screen.Hold(Keys.E);
        screen.Text.Fire('e');
        for (int frame = 0; frame < 5; frame++)
        {
            screen.Frame();
            screen.Text.Fire('e');
        }
        Assert.Equal("", screen.Window!.Text);

        screen.Hold();
        screen.Text.Fire('e');
        Assert.Equal("e", screen.Window.Text);
    }

    #endregion

    #region Input goes to the window only

    [Fact]
    public void WhileItIsOpen_KeysAndPadsShouldChangeNothingBehindIt()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500), Song("Three", 3, "Pack", 500));
        screen.Select("Two");
        screen.Tap(Keys.E);
        var window = screen.Window;

        foreach (var key in new[]
        {
            Keys.A, Keys.B, Keys.S, Keys.Tab, Keys.F2, Keys.H, Keys.OemQuestion, Keys.Down, Keys.Up,
            Keys.PageUp, Keys.Back, Keys.E
        })
        {
            screen.Tap(key);
        }
        foreach (int lane in new[] { 1, 2, 3, HighTom, 5, 5, LowTom, FloorTom, FloorTom })
            screen.Hit(lane);

        Assert.Same(window, screen.Window);
        Assert.Equal("Two", screen.Selected!.Title);
        Assert.False(screen.Display.IsScrolling);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        Assert.False(screen.Selected.DatabaseSong!.IsBookmarked);
        Assert.False(screen.Search.IsOpen);
        Assert.False(screen.QuickSettings.IsOpen);
        Assert.False(GetPrivateField<bool>(screen.Stage, "_guideOpen"));

        screen.Tap(Keys.Escape);
        screen.Settle();
        Assert.Null(screen.Window);
        Assert.Equal("Two", screen.Selected!.Title);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        Assert.Empty(screen.Stages.Invocations);
    }

    [Fact]
    public void RemappedCommandKeys_ShouldOnlyType()
    {
        var screen = Enter();
        screen.Input.AddKeyMapping(Keys.W, InputCommandType.MoveUp);
        screen.Input.AddKeyMapping(Keys.Space, InputCommandType.Activate);
        screen.Input.AddKeyMapping(Keys.Q, InputCommandType.Back);
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));
        screen.SetAuthor("Two", "Alice");
        screen.Tap(Keys.E);
        int highlight = screen.Window!.HighlightedIndex;

        foreach (var key in new[] { Keys.W, Keys.Space, Keys.Q })
            screen.Tap(key);

        Assert.NotNull(screen.Window);
        Assert.Equal(highlight, screen.Window.HighlightedIndex);
    }

    [Fact]
    public void Pads_ShouldMovePickAndCancel()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500), Song("Three", 3, "Pack", 500));
        screen.SetAuthor("Two", "Alice");
        screen.SetAuthor("Three", "Bob");
        screen.Tap(Keys.E);
        Assert.Equal(ChartAuthorRowKind.NoAuthor, screen.Window!.Highlighted.Kind);

        screen.Hit(LowTom);
        Assert.Equal("Alice", screen.Window.Highlighted.Name);
        screen.Hit(HighTom);
        screen.Hit(HighTom);
        Assert.Equal("Bob", screen.Window.Highlighted.Name);
        screen.Hit(RightCymbal);

        Assert.Null(screen.Window);
        Assert.Equal("Bob", screen.AuthorOf("One"));

        screen.Tap(Keys.E);
        screen.Hit(LowTom);
        screen.Hit(LeftCymbal);
        Assert.Null(screen.Window);
        Assert.Equal("Bob", screen.AuthorOf("One"));
        Assert.Empty(screen.Stages.Invocations);
    }

    [Theory]
    [InlineData(Keys.LeftAlt)]
    [InlineData(Keys.RightAlt)]
    public void AltEnter_ShouldOnlySwitchTheScreenModeAndSaveNothing(Keys alt)
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));
        screen.SetAuthor("Two", "Alice");
        screen.Tap(Keys.E);
        screen.Tap(Keys.Down);

        screen.Hold(alt);
        screen.Hold(alt, Keys.Enter);
        screen.Hold();

        Assert.NotNull(screen.Window);
        Assert.Equal("", screen.AuthorOf("One"));
    }

    [Fact]
    public void WithoutATextSource_TheWindowShouldStillWork()
    {
        var screen = Enter(withText: false);
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));
        screen.SetAuthor("Two", "Alice");

        screen.Tap(Keys.E);
        screen.Tap(Keys.Down);
        screen.Tap(Keys.Enter);

        Assert.Equal("Alice", screen.AuthorOf("One"));
    }

    [Fact]
    public void Clicks_ShouldWorkTheArrowsAndTheRows()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500), Song("Three", 3, "Other", 500));
        screen.SetAuthor("Three", "Alice");
        screen.Tap(Keys.E);
        ChartAuthorWindowAreas Areas() => SongSelectionUILayout.AuthorWindow.GetAreas(
            screen.Window!.VisibleRowCount, screen.Window.HasSeveralTargets);

        screen.Click(Areas().NextTarget!.Value.Center);
        Assert.Equal("Pack", screen.Window!.Target.Title);
        screen.Click(Areas().PreviousTarget!.Value.Center);
        Assert.Equal("One", screen.Window.Target.Title);
        screen.Click(new Point(5, 5));
        Assert.NotNull(screen.Window);

        screen.Click(Areas().Rows[0].Center);

        Assert.Null(screen.Window);
        Assert.Equal("Alice", screen.AuthorOf("One"));
    }

    [Fact]
    public void AfterClosing_EarlierInputShouldHaveNoEffect()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500), Song("Three", 3, "Pack", 500));

        // The arrow is held through closing, and Escape itself is the Back command.
        screen.Tap(Keys.E);
        screen.Hold(Keys.Down);
        screen.Hold(Keys.Down, Keys.Escape);
        for (int frame = 0; frame < 60; frame++)
            screen.Frame();

        Assert.Null(screen.Window);
        Assert.Equal("One", screen.Selected!.Title);
        Assert.False(screen.Display.IsScrolling);
        Assert.Empty(screen.Stages.Invocations);
        screen.Hold();

        // A floor tom before the window and one after it are no double hit.
        SetPrivateField(screen.Stage, "_lastDoubleHitPadLane", FloorTom);
        SetPrivateField(screen.Stage, "_lastDoubleHitPadTime", GetPrivateField<double>(screen.Stage, "_elapsedTime"));
        screen.Tap(Keys.E);
        screen.Tap(Keys.Escape);
        screen.Hit(FloorTom);
        Assert.False(screen.Search.IsOpen);
        Assert.Equal(SongSelectionTab.RecentPlays, screen.Tabs.ActiveTab);
    }

    [Fact]
    public void ALateCharacter_ShouldNotFail()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500));
        screen.Tap(Keys.E);
        screen.Tap(Keys.Escape);

        screen.Text.Fire('x');
        screen.Tap(Keys.E);

        Assert.Equal("", screen.Window!.Text);
    }

    [Fact]
    public void ALibraryUpdate_ShouldNotCloseTheWindowOrChangeWhatItSaves()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));
        screen.Tap(Keys.E);
        screen.Type("Alice");

        screen.Load(Song("Zero", 5, "Pack", 500), Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));
        screen.Tap(Keys.Enter);

        Assert.Equal(new[] { "", "Alice", "" }, new[] { "Zero", "One", "Two" }.Select(screen.AuthorOf));
    }

    #endregion

    #region Saving

    [Fact]
    public void ANewAuthor_FromALevelFolder_ShouldBeSetOnAllFilesAndShowOnEveryTab()
    {
        var screen = Enter();
        var song = Song("Four", 1, "Pack", 245, 480, 735, 815);
        screen.FlatRows.Add(Song("Four", 1, "Pack", 245, 480, 735, 815));
        screen.Load(song, Song("Other", 2, "Pack", 500));
        screen.Go(SongSelectionTab.ByLevel);
        screen.OpenFolderWith("Four");
        screen.Select("Four");
        Assert.Single(screen.Selected!.ExistingCharts!);

        screen.Tap(Keys.E);
        screen.Type("drumcraft");
        screen.Tap(Keys.Enter);

        Assert.Equal(
            song.ExistingCharts!.Select(chart => chart.FilePath).Order(StringComparer.Ordinal),
            screen.Authors.Current.Songs.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Four", screen.Selected!.Title);
        Assert.Equal("drumcraft", screen.ReadAuthor());
        foreach (var tab in Enum.GetValues<SongSelectionTab>())
        {
            screen.Go(tab);
            if (tab is SongSelectionTab.RecentPlays or SongSelectionTab.Bookmarks)
                screen.WaitFor(() => screen.Titles.Length == 1);
            else if (tab is not (SongSelectionTab.AllSongs or SongSelectionTab.ByLevel))
                screen.OpenFolderWith("Four");
            screen.Select("Four");
            Assert.Equal("drumcraft", screen.ReadAuthor());
        }
    }

    [Theory]
    [InlineData(SongSelectionTab.RecentPlays)]
    [InlineData(SongSelectionTab.Bookmarks)]
    public void AStaleRow_ShouldUseTheFilesOfTheLibrary(SongSelectionTab tab)
    {
        // The song had the files 0 and 1. Now it has 1 and 2.
        var old = Song("Song", 1, "Pack", 500, 600);
        var now = Song("Song", 1, "Pack", 500, 600, 700);
        now.DatabaseSong!.Charts = now.DatabaseSong.Charts.Skip(1).ToList();
        now.ExistingCharts = now.DatabaseSong.Charts.ToArray();
        now.DatabaseChart = now.ExistingCharts[0];
        var files = Song("Song", 1, "Pack", 500, 600, 700).ExistingCharts!.Select(chart => chart.FilePath).ToArray();
        var screen = Enter();
        SongSelectionStageTestFactory.SaveAuthors(
            screen.Authors, _ => new SongAuthors([new(files[0], "of the old file")], []));
        screen.FlatRows.Add(old);
        screen.Load(old, Song("Other", 2, "Elsewhere", 500));
        screen.Go(tab);
        screen.WaitFor(() => screen.Titles.Length == 1);
        screen.HoldQueries();

        screen.Load(now, Song("Other", 2, "Elsewhere", 500));
        screen.Select("Song");
        Assert.Same(old, screen.Selected);
        Assert.Equal("", screen.ReadAuthor());

        screen.Tap(Keys.E);
        Assert.Same(now, screen.Window!.Target.Song);
        screen.Type("new");
        screen.Tap(Keys.Enter);

        Assert.Equal("new", screen.ReadAuthor());
        Assert.Equal(
            new[] { "of the old file", "new", "new" },
            files.Select(file => screen.Authors.Current.Songs[file]));
    }

    [Fact]
    public void AfterSaving_OtherTabsShouldKeepTheirPlace()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500), Song("Three", 3, "Pack", 500));
        screen.Select("Three");
        int events = 0;
        screen.Display.SelectionChanged += (_, _) => events++;
        var rows = screen.Display.CurrentList;

        screen.Tap(Keys.E);
        screen.Type("Alice");
        screen.Tap(Keys.Enter);
        screen.Settle();

        Assert.Same(rows, screen.Display.CurrentList);
        Assert.Equal("Three", screen.Selected!.Title);
        Assert.Equal(0, events);
        Assert.Equal("Alice", screen.ReadAuthor());
    }

    [Theory]
    [InlineData("B", "C")] // The next song.
    [InlineData("C", "B")] // It was the last one: the one before, not Random.
    [InlineData("A", "B")]
    public void InByAuthor_ASongThatLeaves_ShouldHandTheCursorToItsNeighbour(string song, string expected)
    {
        var screen = Enter();
        screen.LoadByAlice("A", "B", "C");
        screen.Go(SongSelectionTab.ByAuthor);
        screen.OpenFolderWith(song);
        screen.Select(song);

        screen.Tap(Keys.E);
        screen.Type("Bob");
        screen.Tap(Keys.Enter);

        Assert.Equal(
            new[] { "A", "B", "C" }.Where(title => title != song).Prepend("..").Append("Random Select"),
            screen.Titles);
        Assert.Equal(expected, screen.Selected!.Title);
        Assert.Equal("Alice", screen.ReadAuthor());
    }

    [Fact]
    public void InByAuthor_ASongThatStays_ShouldKeepTheCursor()
    {
        var screen = Enter();
        screen.LoadByAlice("A", "B", "C");
        screen.Go(SongSelectionTab.ByAuthor);
        screen.OpenFolderWith("B");
        screen.Select("B");

        screen.Tap(Keys.E);
        screen.Tap(Keys.Enter);

        Assert.Null(screen.Window);
        Assert.Equal("B", screen.Selected!.Title);
        Assert.Equal(new[] { "..", "A", "B", "C", "Random Select" }, screen.Titles);
    }

    [Fact]
    public void InByAuthor_TheOnlySongThatLeaves_ShouldOpenTheListOnItsNewFolder()
    {
        var screen = Enter();
        screen.LoadByAlice("A");
        screen.Go(SongSelectionTab.ByAuthor);
        screen.OpenFolderWith("A");
        screen.Select("A");

        screen.Tap(Keys.E);
        screen.Type("Bob");
        screen.Tap(Keys.Enter);

        Assert.Equal(new[] { "Bob", "No author", "Random Select" }, screen.Titles);
        Assert.Equal("Bob", screen.Selected!.Title);
        Assert.Null(screen.ReadFolder());
    }

    [Fact]
    public void InByAuthor_AWholeFolderThatLeaves_ShouldSkipAllItsSongs()
    {
        var screen = Enter();
        screen.Load(
            Song("A", 1, "Pack", 500), Song("B", 2, "Pack", 500), Song("C", 3, "Pack", 500),
            Song("D", 4, "Other", 500), Song("E", 5, "Pack", 500));
        SongSelectionStageTestFactory.SaveAuthors(screen.Authors, authors => authors.WithFolder(Root, "Alice"));
        screen.Go(SongSelectionTab.ByAuthor);
        screen.OpenFolderWith("B");
        screen.Select("B");

        screen.Tap(Keys.E);
        screen.Tap(Keys.Right);
        Assert.Equal("Pack", screen.Window!.Target.Title);
        screen.Type("Bob");
        screen.Tap(Keys.Enter);

        Assert.Equal(new[] { "..", "D", "Random Select" }, screen.Titles);
        Assert.Equal("D", screen.Selected!.Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FromAllSongs_ByAuthorShouldMoveItsRememberedCursor(bool libraryChanged)
    {
        var screen = Enter();
        screen.LoadByAlice("A", "B", "C");
        screen.Go(SongSelectionTab.ByAuthor);
        screen.OpenFolderWith("B");
        screen.Select("B");
        screen.Go(SongSelectionTab.AllSongs);
        if (libraryChanged)
            screen.LoadByAlice("A", "B", "C");
        screen.Select("B");

        screen.Tap(Keys.E);
        screen.Type("Zoe");
        screen.Tap(Keys.Enter);

        Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        Assert.Equal("B", screen.Selected!.Title);
        screen.Go(SongSelectionTab.ByAuthor);
        Assert.Equal(new[] { "..", "A", "C", "Random Select" }, screen.Titles);
        Assert.Equal("C", screen.Selected!.Title);
    }

    [Fact]
    public void FromAllSongs_ByAuthorShouldOpenOnTheNewFolderWhenItsOwnIsGone()
    {
        var screen = Enter();
        screen.LoadByAlice("B");
        screen.Go(SongSelectionTab.ByAuthor);
        screen.OpenFolderWith("B");
        screen.Select("B");
        screen.Go(SongSelectionTab.AllSongs);
        screen.SetAuthor("Outside", "Bob");
        screen.Select("B");

        screen.Tap(Keys.E);
        screen.Type("Zoe");
        screen.Tap(Keys.Enter);
        screen.Go(SongSelectionTab.ByAuthor);

        Assert.Equal(new[] { "Bob", "Zoe", "Random Select" }, screen.Titles);
        Assert.Equal("Zoe", screen.Selected!.Title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailedSave_ShouldKeepTheWindowOpenAndChangeNothing(bool fileIsBroken)
    {
        var screen = Enter(brokenAuthors: fileIsBroken);
        screen.Load(Song("One", 1, "Pack", 500), Song("Two", 2, "Pack", 500));
        screen.Go(SongSelectionTab.ByAuthor);
        screen.OpenFolderWith("One");
        screen.Select("One");
        if (!fileIsBroken)
        {
            // A folder where the new file should go makes the save fail.
            Directory.CreateDirectory(screen.AuthorsPath + ".tmp");
        }

        try
        {
            screen.Tap(Keys.E);
            Assert.Equal(fileIsBroken ? ChartAuthorWindow.CannotSaveMessage : null, screen.Window!.Message);
            screen.Type("Alice");
            screen.Tap(Keys.Enter);

            Assert.Equal(
                fileIsBroken ? ChartAuthorWindow.CannotSaveMessage : ChartAuthorWindow.SaveFailedMessage,
                screen.Window!.Message);
            Assert.Equal("Alice", screen.Window.Text);
            screen.Tap(Keys.Escape);
            Assert.Equal("", screen.ReadAuthor());
            Assert.Equal("One", screen.Selected!.Title);
            Assert.Equal(new[] { "..", "One", "Two", "Random Select" }, screen.Titles);
            Assert.Equal(fileIsBroken, File.Exists(screen.AuthorsPath));
        }
        finally
        {
            if (!fileIsBroken)
                Directory.Delete(screen.AuthorsPath + ".tmp");
        }
    }

    [Fact]
    public void LeavingSongSelect_ShouldRemoveTheWindow()
    {
        var screen = Enter();
        screen.Load(Song("One", 1, "Pack", 500));
        screen.Tap(Keys.E);

        Assert.NotNull(screen.Window);

        screen.Stage.Deactivate();

        Assert.Null(screen.Window);
    }

    #endregion

    private Screen Enter(bool withText = true, bool brokenAuthors = false)
    {
        var screen = new Screen(withText, brokenAuthors);
        _screens.Add(screen);
        return screen;
    }

    private static SongListNode Song(string title, int id, string folder, params int[] levels)
    {
        var song = new SongEntity { Id = id, Title = title, Artist = "Artist" };
        song.Charts = levels.Select((level, index) => new SongChart
        {
            Id = id * 10 + index,
            Song = song,
            SongId = id,
            FilePath = Path.Combine(Root, folder, $"{title}-{index}.dtx"),
            HasDrumChart = true,
            DrumLevel = level
        }).ToList();
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSongId = id,
            DatabaseSong = song,
            DatabaseChart = song.Charts.First(),
            ExistingCharts = song.Charts.ToArray()
        };
        for (int slot = 0; slot < levels.Length; slot++)
            node.SetScoreVariant(slot, 100, new SongScore { ChartId = id * 10 + slot });
        return node;
    }

    /// <summary>The stage with its real list and tabs on an NX skin, driven by real input.</summary>
    private sealed class Screen : IDisposable
    {
        private readonly ScriptedKeyboardStateProvider _keyboard = new();
        private long _version;
        private Task<List<SongListNode>>? _heldQuery;

        public Screen(bool withText, bool brokenAuthors)
        {
            AuthorsPath = Path.Combine(
                Path.GetTempPath(), "DTXManiaCX_Tests", "AuthorWindow", $"{Guid.NewGuid():N}-authors.json");
            TestTempArtifactTracker.RegisterFile(AuthorsPath);
            if (brokenAuthors)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AuthorsPath)!);
                File.WriteAllText(AuthorsPath, "{ broken");
            }
            Authors = SongAuthorStore.Load(AuthorsPath);

            Input = InputManagerTestFactory.CreateIsolatedRealInputManager(
                out var configManager, new SimulatedMidiDeviceBackend(), _keyboard.GetState);
            ConfigManager = configManager;
            Input.PadCommandResolver = lane => DrumPadSystemKeys.GetCommand(StageType.SongSelect, lane);
            for (int lane = 0; lane < 10; lane++)
                Input.KeyBindings.BindButton($"MIDI.{60 + lane}", lane);

            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            SetProperty(game, nameof(BaseGame.InputManager), Input);
            SetPrivateField(game, "<SongAuthorStore>k__BackingField", Authors);
            Task<List<SongListNode>> Query() => _heldQuery ?? Task.FromResult(FlatRows.ToList());
            (Stage, Tabs) = SongSelectionStageTestFactory.CreateStageWithTabs(
                game, Query, Query, (_, _, _) => Task.CompletedTask);
            Stage.StageManager = Stages.Object;
            SongSelectionStageTestFactory.AttachCoreUi(Stage, Display);
            SetPrivateField(Stage, "_inputManager", Input);
            SetPrivateField(Stage, "_configManager", ConfigManager);
            if (withText)
                SetPrivateField(Stage, "_textInputSource", Text);
            Search = new SongSearchFilterModal(Mock.Of<ITextInputSource>());
            SetPrivateField(Stage, "_searchFilterModal", Search);
            SetPrivateField(Stage, "_quickSettingsPopup", QuickSettings);
            Display.SelectionChanged += (sender, e) =>
                InvokePrivateMethod(Stage, "OnSongSelectionChanged", sender!, e);
            Display.DifficultyChanged += (sender, e) =>
                InvokePrivateMethod(Stage, "OnDifficultyChanged", sender!, e);
            Display.Activate();
            SetPrivateField(Stage, "_currentPhase", StagePhase.Normal);
            Stage.InstallTestBackgroundScope();
            InvokePrivateMethod(Stage, "SubscribePadLaneHits");
        }

        public SongSelectionStage Stage { get; }
        public SongSelectionTabs Tabs { get; }
        public string AuthorsPath { get; }
        public SongAuthorStore Authors { get; }
        public InputManager Input { get; }
        public IConfigManager ConfigManager { get; }
        public FakeTextInputSource Text { get; } = new();
        public Mock<IStageManager> Stages { get; } = new();
        public SongListDisplay Display { get; } = new();
        public SongSearchFilterModal Search { get; }
        public QuickSettingsPopup QuickSettings { get; } = new();
        /// <summary>What the Recent and Bookmarks queries return.</summary>
        public List<SongListNode> FlatRows { get; } = new();

        public ChartAuthorWindow? Window => GetPrivateField<ChartAuthorWindow>(Stage, "_authorWindow");
        public string?[] Titles => Display.CurrentList.Select(row => row.Title).ToArray();
        public SongListNode? Selected => Display.SelectedSong;

        public void Load(params SongListNode[] rootNodes)
        {
            InvokePrivateMethod(Stage, "ReconcileLibrarySnapshot", new SongLibrarySnapshot(
                ++_version, rootNodes, new[] { Root }, rootNodes.Length, rootNodes.Length));
            Frame();
        }

        /// <summary>Songs by Alice, and one by nobody.</summary>
        public void LoadByAlice(params string[] titles)
        {
            Load(titles.Select((title, index) => Song(title, index + 1, "Pack", 500))
                .Append(Song("Outside", 50, "Other", 500)).ToArray());
            foreach (var title in titles)
                SetAuthor(title, "Alice");
        }

        public void SetAuthor(string title, string author) => SongSelectionStageTestFactory.SaveAuthors(
            Authors, authors => authors.WithSong(LibrarySong(title), author));

        public string AuthorOf(string title) => Authors.Current.Of(LibrarySong(title));

        public string? ReadAuthor() => Read().SelectedChartAuthor;

        public string? ReadFolder() => Read().SongSelectFolder;

        public void Frame()
        {
            Input.Update(0.016);
            Stage.Update(0.016);
            Display.Update(0.016);
        }

        public void Settle()
        {
            for (int frame = 0; frame < 100; frame++)
                Frame();
            Assert.True(Display.IsScrollComplete);
        }

        /// <summary>The keys that are down from this frame on.</summary>
        public void Hold(params Keys[] keys)
        {
            _keyboard.SetState(new KeyboardState(keys));
            Frame();
        }

        public void Tap(Keys key)
        {
            Hold(key);
            Hold();
        }

        public void Type(string text)
        {
            foreach (char character in text)
                Text.Fire(character);
        }

        public void Hit(int lane)
        {
            Assert.True(Input.InjectMidiNote(60 + lane, 100, isPressed: true));
            Frame();
        }

        public void Click(Point point)
        {
            Assert.True(Input.InjectMouseClick(point.X, point.Y));
            Frame();
        }

        public void Go(SongSelectionTab tab)
        {
            InvokePrivateMethod(Stage, "SwitchToTab", tab);
            Frame();
        }

        public void Select(string title)
        {
            Display.SelectedIndex = Array.IndexOf(Titles, title);
            Assert.Equal(title, Selected!.Title);
        }

        /// <summary>Opens the first folder with the song in it, from the top of a folder tab.</summary>
        public void OpenFolderWith(string title)
        {
            if (Selected!.Type == NodeType.BackBox)
                Tap(Keys.Enter);
            Display.SelectedIndex = Display.CurrentList.FindIndex(
                folder => folder.Children.Any(song => song.Title == title));
            Tap(Keys.Enter);
        }

        public void HoldQueries() => _heldQuery = new TaskCompletionSource<List<SongListNode>>().Task;

        public void WaitFor(Func<bool> condition) => Assert.True(
            System.Threading.SpinWait.SpinUntil(() =>
            {
                Frame();
                return condition();
            }, TimeSpan.FromSeconds(5)));

        public void Dispose() => Input.Dispose();

        private SongListNode LibrarySong(string title) => SongGroupBuilder
            .CollectSongs(SongSelectionStageTestFactory.AllSongsBrowse(Stage).CurrentList!)
            .Single(song => song.Title == title);

        private GameTelemetrySnapshot Read()
        {
            var telemetry = new GameTelemetrySnapshot();
            Stage.PopulateTelemetry(telemetry);
            return telemetry;
        }
    }
}
