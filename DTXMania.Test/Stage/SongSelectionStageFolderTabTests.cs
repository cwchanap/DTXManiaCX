using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Components;
using Moq;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The By level, By artist and By author tabs: folders made from the loaded library, browsed like the
/// folders of All Songs.
/// </summary>
[Trait("Category", "Unit")]
public class SongSelectionStageFolderTabTests
{
    private const int Snare = 3;
    private const int FloorTom = 7;
    private const int HiHat = 1;

    #region Browsing

    [Theory]
    [InlineData(SongSelectionTab.ByLevel, "Level 0.00 – 2.99|Level 7.00 – 7.49|Level 8.00 – 8.19|Random Select")]
    [InlineData(SongSelectionTab.ByArtist, "Crane Unit|Signal Coast|Random Select")]
    [InlineData(SongSelectionTab.ByAuthor, "approvedtx|No author|Random Select")]
    public void SwitchToTab_ShouldShowTheFoldersOfTheLibrary(SongSelectionTab tab, string expected)
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());

        screen.Go(tab);

        Assert.Equal(expected.Split('|'), screen.Titles);
        Assert.Equal("", screen.Breadcrumb);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void Activate_OnAFolder_ShouldOpenItAndBackShouldSelectItAgain(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(tab);
        screen.Select(1);
        var folder = screen.Selected!;

        screen.Send(InputCommandType.Activate);

        Assert.Equal(NodeType.BackBox, screen.Selected!.Type);
        Assert.Equal(
            new[] { ".." }.Concat(folder.Children.Select(song => song.DisplayTitle)).Append("Random Select"),
            screen.Titles);

        screen.Send(InputCommandType.Back);

        Assert.Same(folder, screen.Selected);
        screen.VerifyNoTransition();
    }

    [Fact]
    public void Activate_OnTheBackRow_ShouldLeaveTheFolder()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(SongSelectionTab.ByLevel);
        screen.Select(2);
        screen.Send(InputCommandType.Activate);

        screen.Wait(0.6);
        screen.Send(InputCommandType.Activate);

        Assert.Equal("Level 8.00 – 8.19", screen.Selected!.Title);

        // The second hit of a double hit does not open the folder again.
        screen.Wait(0.2);
        screen.Send(InputCommandType.Activate);
        Assert.Null(screen.ReadPlace().Folder);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void Activate_TwiceQuicklyOnAFolder_ShouldStayInIt(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(tab);
        screen.Select(1);
        var folder = screen.Selected!;

        screen.Send(InputCommandType.Activate);
        screen.Wait(0.2);
        screen.Send(InputCommandType.Activate);

        Assert.Equal(folder.Title, screen.ReadPlace().Folder);
        // The Back command still leaves at once.
        screen.Send(InputCommandType.Back);
        Assert.Same(folder, screen.Selected);
    }

    [Fact]
    public void Activate_RightAfterAnotherCommand_ShouldOpenOrLeaveAtOnce()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(SongSelectionTab.ByArtist);
        screen.Select(1);
        var folder = screen.Selected!;

        screen.Send(InputCommandType.Activate);
        screen.Send(InputCommandType.Back);
        screen.Send(InputCommandType.Activate);
        Assert.Equal(folder.Title, screen.ReadPlace().Folder);

        screen.Send(InputCommandType.MoveDown);
        screen.Send(InputCommandType.MoveUp);
        screen.Send(InputCommandType.Activate);
        Assert.Null(screen.ReadPlace().Folder);
    }

    [Fact]
    public void Activate_RightAfterATabSwitch_ShouldOpenTheFolder()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(SongSelectionTab.ByLevel);
        screen.Select(1);
        screen.Send(InputCommandType.Activate);

        screen.Go(SongSelectionTab.ByArtist);
        screen.Select(1);
        var folder = screen.Selected!;
        screen.Send(InputCommandType.Activate);

        Assert.Equal(folder.Title, screen.ReadPlace().Folder);
    }

    [Theory]
    [InlineData("CloseDrumGuide")]
    [InlineData("OnFilterCancelled", null, null)]
    [InlineData("OnQuickSettingsClosed", null, null)]
    public void Activate_RightAfterAnOverlayCloses_ShouldLeaveTheFolder(string close, params object?[] arguments)
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(SongSelectionTab.ByArtist);
        screen.Select(1);
        screen.Send(InputCommandType.Activate);

        InvokePrivateMethod(screen.Stage, close, arguments);
        screen.Send(InputCommandType.Activate);

        Assert.Null(screen.ReadPlace().Folder);
    }

    [Fact]
    public void Activate_RightAfterAnEmptyFolder_ShouldOpenTheNextOne()
    {
        var screen = new Screen();
        var folder = new SongListNode { Type = NodeType.Box, Title = "Full" };
        folder.AddChild(SolarVeil());
        screen.Load(new SongListNode { Type = NodeType.Box, Title = "Empty" }, folder);
        screen.Select(Array.IndexOf(screen.Titles, "Empty"));
        screen.Send(InputCommandType.Activate);
        Assert.Null(screen.ReadPlace().Folder);

        screen.Select(Array.IndexOf(screen.Titles, "Full"));
        screen.Send(InputCommandType.Activate);

        Assert.Equal("Full", screen.ReadPlace().Folder);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void Back_AtTheTopOfANewTab_ShouldGoToTheTitle(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load(SolarVeil());
        screen.Go(tab);

        screen.Send(InputCommandType.Back);

        screen.Stages.Verify(
            stages => stages.ChangeStage(StageType.Title, It.IsAny<IStageTransition>()), Times.Once);
    }

    [Fact]
    public void EachFolderTab_ShouldKeepItsOwnPlace()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(SongSelectionTab.ByLevel);
        screen.Select(1);
        screen.Send(InputCommandType.Activate);

        screen.Go(SongSelectionTab.ByArtist);
        Assert.Contains("Crane Unit", screen.Titles);

        screen.Go(SongSelectionTab.ByLevel);
        Assert.Equal(new[] { "..", "Paper", "Solar Veil", "Random Select" }, screen.Titles);
    }

    [Fact]
    public void ReconcileLibrarySnapshot_ShouldRebuildTheOpenFolder()
    {
        var screen = new Screen();
        screen.Load(SolarVeil());
        screen.Go(SongSelectionTab.ByLevel);
        screen.Select(1);
        screen.Send(InputCommandType.Activate);

        screen.Load(SolarVeil(), Paper());

        Assert.Equal(new[] { "..", "Paper", "Solar Veil", "Random Select" }, screen.Titles);
    }

    [Fact]
    public void ReconcileLibrarySnapshot_WhileAnotherTabShows_ShouldKeepTheOpenFolder()
    {
        var screen = new Screen();
        screen.Load(SolarVeil());
        screen.Go(SongSelectionTab.ByArtist);
        screen.Select(0);
        screen.Send(InputCommandType.Activate);
        screen.Go(SongSelectionTab.AllSongs);

        screen.Load(SolarVeil(), Paper());
        screen.Load(SolarVeil(), Paper(), Song("Second", 9, "Signal Coast", 300));
        screen.Go(SongSelectionTab.ByArtist);

        Assert.Equal(new[] { "..", "Second", "Solar Veil", "Random Select" }, screen.Titles);
    }

    [Fact]
    public void ReconcileLibrarySnapshot_WhenTheOpenFolderIsGone_ShouldShowTheTopLevel()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(SongSelectionTab.ByArtist);
        screen.Select(1);
        screen.Send(InputCommandType.Activate);

        screen.Load(Paper());

        Assert.Equal(new[] { "Crane Unit", "Random Select" }, screen.Titles);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void AnEmptyLibrary_ShouldShowTheMessageOfAllSongs(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load();
        var allSongs = screen.StatusMessage;
        Assert.NotNull(allSongs);

        screen.Go(tab);

        Assert.Equal(allSongs, screen.StatusMessage);
        Assert.True(screen.Display.ShowEmptyListMessage);
        Assert.True(screen.Preview.Visible);
    }

    #endregion

    #region Search & Filter

    [Fact]
    public void AnAllSongsFilter_ShouldNotTouchTheNewTabs()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "Paper" });
        Assert.Equal(new[] { "Paper" }, screen.Titles);

        screen.Go(SongSelectionTab.ByArtist);
        Assert.Equal(new[] { "Crane Unit", "Signal Coast", "Random Select" }, screen.Titles);
        screen.Select(1);
        screen.Send(InputCommandType.Activate);
        Assert.Equal(new[] { "..", "Solar Veil", "Random Select" }, screen.Titles);
        Assert.Equal("", screen.StatusPanel.FolderHint);

        screen.Send(InputCommandType.Back);
        Assert.Equal("Signal Coast", screen.Selected!.Title);

        screen.Go(SongSelectionTab.AllSongs);
        Assert.Equal(new[] { "Paper" }, screen.Titles);
    }

    [Fact]
    public void AFilterWithoutResults_ShouldKeepItsMessageOnAllSongs()
    {
        var screen = new Screen();
        screen.Load(SolarVeil());
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "nothing like it" });

        screen.Go(SongSelectionTab.ByLevel);

        Assert.Null(screen.StatusMessage);
    }

    [Theory]
    [InlineData(SongSelectionTab.AllSongs)]
    [InlineData(SongSelectionTab.RecentPlays)]
    [InlineData(SongSelectionTab.Bookmarks)]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void SnareTwice_ShouldOpenSearchOnAllSongsFromEveryTab(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load(SolarVeil());
        screen.Go(tab);

        screen.Hit(Snare, at: 1.0);
        Assert.Equal(tab, screen.Tabs.ActiveTab);
        Assert.False(screen.Search.IsOpen);
        screen.Hit(Snare, at: 1.2);

        Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        Assert.True(screen.Search.IsOpen);
    }

    [Theory]
    [InlineData(HiHat)]
    [InlineData(4)] // high tom
    [InlineData(FloorTom)]
    public void SnareTwice_WithAnotherPadInBetween_ShouldNotOpenSearch(int pad)
    {
        var screen = new Screen();
        screen.Load(SolarVeil());

        screen.Hit(Snare, at: 1.0);
        screen.Hit(pad, at: 1.1);
        screen.Hit(Snare, at: 1.2);

        Assert.False(screen.Search.IsOpen);
    }

    [Fact]
    public void FloorTom_HitQuickly_ShouldReachEveryTabWithoutOpeningSearch()
    {
        var screen = new Screen();
        screen.Load(SolarVeil());

        var reached = new List<SongSelectionTab>();
        for (int hit = 0; hit < 6; hit++)
        {
            screen.Hit(FloorTom, at: 1.0 + hit * 0.1);
            reached.Add(screen.Tabs.ActiveTab);
        }

        Assert.Equal(
            new[]
            {
                SongSelectionTab.RecentPlays, SongSelectionTab.Bookmarks, SongSelectionTab.ByLevel,
                SongSelectionTab.ByArtist, SongSelectionTab.ByAuthor, SongSelectionTab.AllSongs
            },
            reached);
        Assert.False(screen.Search.IsOpen);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void OpenSearch_OnANewTab_ShouldDoNothing(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load(SolarVeil());
        screen.Go(tab);

        screen.Send(InputCommandType.OpenSearch);

        Assert.False(screen.Search.IsOpen);
        Assert.Equal(tab, screen.Tabs.ActiveTab);
    }

    #endregion

    #region Random

    [Theory]
    [InlineData(SongSelectionTab.ByLevel, "Paper|Paper|Solar Veil|Solar Veil|Solar Veil")]
    [InlineData(SongSelectionTab.ByArtist, "Paper|Solar Veil")]
    [InlineData(SongSelectionTab.ByAuthor, "Paper|Solar Veil")]
    public void Random_AtTheTopOfANewTab_ShouldPickFromAllFolders(SongSelectionTab tab, string expected)
    {
        var screen = new Screen();
        screen.Config.RandomSelectFromSubBox = false;
        screen.Load(SolarVeil(), Paper());
        screen.Go(tab);

        var candidates = InvokePrivateMethod<List<SongListNode>>(screen.Stage, "GetRandomCandidates")!;

        Assert.Equal(expected.Split('|'), candidates.Select(song => song.Title).OrderBy(title => title));
    }

    [Fact]
    public void Random_InsideAFolder_ShouldPickFromThatFolder()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(SongSelectionTab.ByLevel);
        screen.Select(2);
        var folder = screen.Selected!;
        screen.Send(InputCommandType.Activate);

        Assert.Equal(
            folder.Children,
            InvokePrivateMethod<List<SongListNode>>(screen.Stage, "GetRandomCandidates")!);

        screen.Select(screen.Titles.Length - 1);
        screen.Send(InputCommandType.Activate);

        Assert.InRange(screen.StartedChart!.DrumLevel, 800, 819);
    }

    [Fact]
    public void Random_AtTheTopOfByLevel_ShouldStartWithTheScoresOfTheSong()
    {
        // Results compares the new score with these, and no folder has been opened yet.
        var song = Song("Song", 5, "Artist", 710);
        song.SetScoreVariant(0, 100, new SongScore { PlayCount = 1, ClearCount = 1, BestScore = 777 });
        var screen = new Screen();
        screen.Load(song);
        screen.Go(SongSelectionTab.ByLevel);
        Assert.Equal("Random Select", screen.Titles[^1]);

        screen.Select(screen.Titles.Length - 1);
        screen.Send(InputCommandType.Activate);

        Assert.Equal(777, screen.StartedRequest!.Song.GetScore(0)!.BestScore);
    }

    [Fact]
    public void Random_OnAllSongs_ShouldStillFollowTheSubBoxSetting()
    {
        var screen = new Screen();
        screen.Load(SongSelectionStageTestFactory.Box("Box", "/library/box", SolarVeil()), Paper());

        screen.Config.RandomSelectFromSubBox = false;
        Assert.Single(InvokePrivateMethod<List<SongListNode>>(screen.Stage, "GetRandomCandidates")!);

        screen.Config.RandomSelectFromSubBox = true;
        Assert.Equal(2, InvokePrivateMethod<List<SongListNode>>(screen.Stage, "GetRandomCandidates")!.Count);
    }

    #endregion

    #region Difficulty

    [Theory]
    [InlineData(InputCommandType.MoveLeft)]
    [InlineData(InputCommandType.MoveRight)]
    public void DifficultySteps_InALevelFolder_ShouldStayInRange(InputCommandType step)
    {
        var screen = new Screen();
        screen.Load(Song("Three", 5, "Artist", 200, 705, 740));
        screen.PreferDifficulty(4);
        screen.OpenLevelFolderWith("Three", folderRow: 1);
        Assert.Equal(740, screen.ShownChart!.DrumLevel);

        screen.Send(step);
        Assert.Equal(705, screen.ShownChart!.DrumLevel);

        screen.Send(step);
        Assert.Equal(740, screen.ShownChart!.DrumLevel);

        screen.Send(InputCommandType.Activate);
        Assert.Equal(740, screen.StartedChart!.DrumLevel);
    }

    [Fact]
    public void HiHatTwice_InALevelFolder_ShouldStayInRange()
    {
        var screen = new Screen();
        screen.Load(Song("Three", 5, "Artist", 200, 705, 740));
        screen.PreferDifficulty(4);
        screen.OpenLevelFolderWith("Three", folderRow: 1);

        screen.Hit(HiHat, at: 1.0);
        screen.Hit(HiHat, at: 1.2);

        Assert.Equal(705, screen.ShownChart!.DrumLevel);
    }

    [Theory]
    [InlineData(InputCommandType.MoveLeft)]
    [InlineData(InputCommandType.MoveRight)]
    public void DifficultySteps_WithOneChart_ShouldChangeNothing(InputCommandType step)
    {
        var screen = new Screen();
        screen.Load(SolarVeil());
        screen.PreferDifficulty(4);
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);
        int events = 0;
        screen.Display.DifficultyChanged += (_, _) => events++;
        int sounds = screen.CursorSounds;

        screen.Send(step);

        Assert.Equal(4, screen.Difficulty);
        Assert.Equal(4, screen.Display.CurrentDifficulty);
        Assert.Equal(0, events);
        Assert.Equal(sounds, screen.CursorSounds);
    }

    [Theory]
    [InlineData(InputCommandType.MoveLeft, 1)]
    [InlineData(InputCommandType.MoveRight, 0)]
    public void DifficultySteps_WithTheCursorPastTheLastChart_ShouldStartFromTheShownChart(
        InputCommandType step, int expected)
    {
        var screen = new Screen();
        screen.Load(Song("Three", 5, "Artist", 200, 705, 740));
        screen.PreferDifficulty(4);
        screen.Select(0);
        int sounds = screen.CursorSounds;

        screen.Send(step);

        Assert.Equal(expected, screen.Difficulty);
        Assert.Equal(expected, screen.Display.CurrentDifficulty);
        Assert.Equal(sounds + 1, screen.CursorSounds);
    }

    [Theory]
    [InlineData(InputCommandType.MoveLeft)]
    [InlineData(InputCommandType.MoveRight)]
    public void DifficultySteps_WithoutDrumLevels_ShouldPlayTheHighlightedCard(InputCommandType step)
    {
        // Both have drum notes but no #DLEVEL, and the list has them in reverse file order.
        var node = Song("Unrated", 6, "Artist", 0, 0);
        node.DatabaseSong!.Charts = node.DatabaseSong.Charts.Reverse().ToList();
        node.ExistingCharts = node.DatabaseSong.Charts.ToArray();
        var slots = node.ExistingCharts.GetDifficultySlotCharts();
        for (int slot = 0; slot < slots.Count; slot++)
            node.SetScoreVariant(slot, 100, new SongScore { ChartId = slots[slot].Id });

        var screen = new Screen();
        screen.Load(node);
        screen.Select(0);

        for (int press = 1; press <= 2; press++)
        {
            screen.Send(step);

            var shown = slots[press % 2];
            Assert.Same(shown, screen.ShownChart);
            Assert.Equal(press % 2, node.ResolveEffectiveDifficultyIndex(screen.Difficulty));
            Assert.Equal(shown.Id, node.Scores[press % 2]!.ChartId);
        }

        screen.Send(step);
        screen.Send(InputCommandType.Activate);
        Assert.Same(slots[1], screen.StartedChart);
    }

    [Fact]
    public void PassingASongWithFewerCharts_ShouldKeepThePreferredDifficulty()
    {
        var screen = new Screen();
        screen.Load(Song("Three", 5, "Artist", 200, 705, 740), Paper());
        screen.PreferDifficulty(2);

        for (int row = 0; row < screen.Titles.Length; row++)
            screen.Select(row);
        screen.Go(SongSelectionTab.ByLevel);
        screen.Select(1);

        Assert.Equal(2, screen.Difficulty);
    }

    #endregion

    #region Scores and bookmarks

    [Theory]
    [InlineData(100)]
    [InlineData(80)]
    public void ALateScore_ShouldReachTheEntryWhenItIsSelected(int playSpeed)
    {
        var song = SolarVeil();
        var screen = new Screen();
        screen.Load(song, Paper());
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);
        var entry = screen.Selected!;

        screen.Select(0);
        song.SetScoreVariant(1, playSpeed, new SongScore { PlayCount = 1, ClearCount = 1, BestScore = 777 });
        screen.Select(2);

        Assert.Same(entry, screen.Selected);
        Assert.Equal(777, entry.ScoreVariants[new ScoreVariantKey(0, playSpeed)].BestScore);
    }

    [Fact]
    public void ALateScore_ShouldReachTheSelectedEntryWithTheNextUpdate()
    {
        var song = SolarVeil();
        var screen = new Screen();
        screen.Load(song);
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);

        song.SetScoreVariant(1, 100, new SongScore { PlayCount = 1, BestScore = 777 });
        screen.Frame();

        Assert.Equal(777, screen.Selected!.Scores[0]!.BestScore);
    }

    [Fact]
    public void ALateScore_ShouldReachTheHistoryOfTheSelectedEntry()
    {
        var song = SolarVeil();
        var screen = new Screen();
        screen.Load(song);
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);
        Assert.Empty(GetPrivateField<string[]>(screen.History, "_historyLines")!);

        song.SetScoreVariant(1, 100, new SongScore { PlayCount = 1, PlayHistoryLines = ["late run"] });
        screen.Frame();
        screen.History.Update(0.016);

        Assert.Equal(new[] { "late run" }, GetPrivateField<string[]>(screen.History, "_historyLines"));
    }

    [Fact]
    public async Task ABookmark_InALevelFolder_ShouldShowEverywhereAndUndoAFailedWrite()
    {
        var write = new TaskCompletionSource();
        var song = SolarVeil();
        var screen = new Screen((_, _, _) => write.Task);
        screen.Load(song);
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 0);

        InvokePrivateMethod(screen.Stage, "ToggleBookmarkForSelectedSong");

        Assert.True(screen.Selected!.DatabaseSong!.IsBookmarked);
        Assert.True(song.DatabaseSong!.IsBookmarked);

        write.SetException(new IOException("disk full"));
        await screen.WaitFor(() => !song.DatabaseSong.IsBookmarked);

        Assert.False(screen.Selected!.DatabaseSong!.IsBookmarked);
    }

    #endregion

    #region Game state

    [Fact]
    public void GameState_ShouldNameTheOpenFolderAndTheLevelThatWouldStart()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());

        Assert.Equal((null, 2.45), screen.ReadPlace());

        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);
        Assert.Equal(("Level 7.00 – 7.49", 7.35), screen.ReadPlace());

        screen.Select(0);
        Assert.Equal(("Level 7.00 – 7.49", null), screen.ReadPlace());

        screen.Send(InputCommandType.Back);
        Assert.Equal((null, null), screen.ReadPlace());

        screen.Go(SongSelectionTab.RecentPlays);
        Assert.Null(screen.ReadPlace().Folder);
    }

    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(78, 3, 7.83)]
    public void GameState_ShouldShowTheAuthoredLevel(int level, int levelDec, double? expected)
    {
        var song = Song("Old", 1, "Artist", level);
        song.DatabaseSong!.Charts.First().DrumLevelDec = levelDec;
        var screen = new Screen();
        screen.Load(song);

        Assert.Equal(expected, screen.ReadPlace().Level);
    }

    [Fact]
    public void GameState_ShouldNameTheAuthorOfTheSelectedSongOnly()
    {
        var screen = new Screen();
        Assert.Null(screen.ReadAuthor());
        screen.Load(SolarVeil(), Paper());

        screen.Select(0);
        Assert.Equal("", screen.ReadAuthor());
        screen.Select(1);
        Assert.Equal("approvedtx", screen.ReadAuthor());
        screen.Select(2);
        Assert.Equal(NodeType.Random, screen.Selected!.Type);
        Assert.Null(screen.ReadAuthor());

        foreach (var tab in new[] { SongSelectionTab.ByLevel, SongSelectionTab.ByArtist, SongSelectionTab.ByAuthor })
        {
            screen.Go(tab);
            Assert.Null(screen.ReadAuthor());
            screen.Select(Array.FindIndex(
                screen.Display.CurrentList.ToArray(), folder => folder.Children.Any(song => song.Title == "Paper")));
            screen.Send(InputCommandType.Activate);
            Assert.Null(screen.ReadAuthor());
            screen.Select(Array.IndexOf(screen.Titles, "Paper"));
            Assert.Equal("approvedtx", screen.ReadAuthor());
        }
    }

    [Fact]
    public void GameState_InALevelFolder_ShouldFindAnAuthorSetOnAFileThatIsNotInRange()
    {
        var paper = Paper();
        var file = paper.ExistingCharts![0].FilePath;
        var screen = new Screen();
        SongSelectionStageTestFactory.SaveAuthors(
            screen.Authors, _ => new SongAuthors([new(file, "first chart only")], []));
        screen.Load(paper);
        screen.OpenLevelFolderWith("Paper", folderRow: 1);
        Assert.DoesNotContain(screen.Selected!.ExistingCharts!, chart => chart.FilePath == file);

        Assert.Equal("first chart only", screen.ReadAuthor());
    }

    [Theory]
    [InlineData(SongSelectionTab.RecentPlays)]
    [InlineData(SongSelectionTab.Bookmarks)]
    public async Task GameState_OnAStaleRow_ShouldNameTheAuthorOfTheLibrarysSong(SongSelectionTab tab)
    {
        var screen = new Screen();
        await screen.ShowFlatTab(tab, "A", "B");
        var row = Song("A", 100 + 'A', "Artist", 500);
        var moved = Song("Elsewhere", 100 + 'A', "Artist", 500);
        screen.SetAuthor(row, "old file");
        screen.SetAuthor(moved, "new file");
        screen.HoldQuery();
        screen.Load(moved, Song("B", 100 + 'B', "Artist", 500));
        screen.Select(0);
        Assert.Equal("A", screen.Selected!.Title);

        Assert.Equal("new file", screen.ReadAuthor());
    }

    #endregion

    #region Remembering the place

    [Theory]
    [InlineData(SongSelectionTab.AllSongs)]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void EachFolderTab_ShouldRememberItsRow(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(tab);
        screen.Select(1);
        var row = screen.Selected;

        screen.Go(tab == SongSelectionTab.ByLevel ? SongSelectionTab.ByArtist : SongSelectionTab.ByLevel);
        screen.Select(0);
        screen.Go(tab);

        Assert.Same(row, screen.Selected);
    }

    [Theory]
    [InlineData(SongSelectionTab.AllSongs)]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    public void EachFolderTab_ShouldRememberItsRandomRow(SongSelectionTab tab)
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.Go(tab);
        screen.Select(screen.Titles.Length - 1);

        screen.Go(SongSelectionTab.RecentPlays);
        screen.Go(tab);

        Assert.Equal(NodeType.Random, screen.Selected!.Type);
        Assert.Single(screen.Titles, "Random Select");

        // Opening a folder still starts on its Back row.
        if (tab == SongSelectionTab.AllSongs)
            return;
        screen.Select(0);
        screen.Send(InputCommandType.Activate);
        Assert.Equal(NodeType.BackBox, screen.Selected!.Type);
    }

    [Fact]
    public void ATab_ShouldRememberTheRowTheListIsScrollingTo()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper(), Song("Third", 3, "Artist", 500));
        screen.Select(0);
        screen.Send(InputCommandType.MoveDown);
        screen.Send(InputCommandType.MoveDown);

        screen.Go(SongSelectionTab.ByArtist);
        screen.Go(SongSelectionTab.AllSongs);

        Assert.Equal("Third", screen.Selected!.Title);
    }

    [Theory]
    [InlineData(SongSelectionTab.AllSongs)]
    [InlineData(SongSelectionTab.ByLevel)]
    public void AReloadedLibrary_ShouldKeepTheRowTheListIsScrollingTo(SongSelectionTab tab)
    {
        var screen = new Screen();
        var songs = new[] { Song("First", 1, "Artist", 510), Song("Second", 2, "Artist", 520) };
        screen.Load(songs);
        if (tab == SongSelectionTab.ByLevel)
            screen.OpenLevelFolderWith("First", folderRow: 0);
        else
            screen.Select(0);
        screen.Send(InputCommandType.MoveDown);
        Assert.Equal("First", screen.Selected!.Title);

        screen.Load(songs);

        Assert.Equal("Second", screen.Selected!.Title);
    }

    [Fact]
    public void AFilteredSong_ShouldNameItsFolderOnAllSongsOnly()
    {
        // The artist folder holds the library's own row, so the same row stays selected.
        var paper = Paper();
        var screen = new Screen();
        screen.Load(SongSelectionStageTestFactory.Box("Pop", "/library/pop", paper));
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "Paper" });
        Assert.Equal("Pop", screen.StatusPanel.FolderHint);

        screen.Go(SongSelectionTab.ByArtist);
        screen.Send(InputCommandType.Activate);
        screen.Select(1);
        Assert.Same(paper, screen.Selected);
        Assert.Equal("", screen.StatusPanel.FolderHint);

        screen.Go(SongSelectionTab.AllSongs);
        Assert.Same(paper, screen.Selected);
        Assert.Equal("Pop", screen.StatusPanel.FolderHint);

        screen.Go(SongSelectionTab.ByArtist);
        Assert.Same(paper, screen.Selected);
        Assert.Equal("", screen.StatusPanel.FolderHint);
    }

    [Fact]
    public void AFilter_ShouldRememberItsRow()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper(), Song("Solar Wind", 3, "Artist", 500));
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "Solar" });
        screen.Select(1);
        var row = screen.Selected;

        screen.Go(SongSelectionTab.ByArtist);
        screen.Go(SongSelectionTab.AllSongs);

        Assert.Same(row, screen.Selected);
    }

    [Fact]
    public void AFilterWithoutItsRememberedRow_ShouldNotTakeTheRowOfTheOtherTab()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Song("Solar Wind", 3, "Artist", 500), Song("Solar Zone", 4, "Artist", 600));
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "Solar" });
        screen.Select(2);
        screen.Go(SongSelectionTab.ByArtist);

        // The remembered song goes away, and the other tab ends on a song the filter shows too.
        screen.Load(SolarVeil(), Song("Solar Wind", 3, "Artist", 500));
        screen.Select(0);
        screen.Send(InputCommandType.Activate);
        screen.Select(1);
        Assert.Equal("Solar Wind", screen.Selected!.Title);
        screen.Go(SongSelectionTab.AllSongs);

        Assert.Equal(new[] { "Solar Veil", "Solar Wind" }, screen.Titles);
        Assert.Equal("Solar Veil", screen.Selected!.Title);
    }

    [Fact]
    public void ANewFilter_ShouldKeepTheSelectedSong()
    {
        var screen = new Screen();
        screen.Load(Paper(), SolarVeil(), Song("Solar Wind", 3, "Artist", 500));
        screen.Select(2);
        var song = screen.Selected;

        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "Solar" });

        Assert.Same(song, screen.Selected);
    }

    [Theory]
    [InlineData(SongSelectionTab.RecentPlays)]
    [InlineData(SongSelectionTab.Bookmarks)]
    public async Task NewRows_ShouldKeepTheSongThePlayerMovedTo(SongSelectionTab tab)
    {
        var screen = new Screen();
        await screen.ShowFlatTab(tab, "A", "B", "C");
        screen.Select(1);

        // Entering again shows the old rows while the query runs.
        screen.Go(SongSelectionTab.AllSongs);
        var query = screen.HoldQuery();
        screen.Go(tab);
        Assert.Equal("B", screen.Selected!.Title);

        screen.Select(2);
        query.SetResult(Rows("B", "D", "A", "C"));
        await screen.WaitFor(() => screen.Titles.Length == 4);

        Assert.Equal("C", screen.Selected!.Title);
        Assert.Same(screen.Selected, GetPrivateField<SongListNode>(screen.Stage, "_selectedSong"));
    }

    [Theory]
    [InlineData(SongSelectionTab.RecentPlays)]
    [InlineData(SongSelectionTab.Bookmarks)]
    public async Task AFailedQuery_ShouldKeepTheSongThePlayerMovedTo(SongSelectionTab tab)
    {
        var screen = new Screen();
        await screen.ShowFlatTab(tab, "A", "B", "C");
        screen.Select(1);
        screen.Go(SongSelectionTab.AllSongs);
        var query = screen.HoldQuery();
        screen.Go(tab);

        screen.Select(2);
        query.SetException(new IOException("locked"));
        await screen.WaitFor(() => screen.StatusMessage != null);

        Assert.Equal(new[] { "A", "B", "C" }, screen.Titles);
        Assert.Equal("C", screen.Selected!.Title);
    }

    [Theory]
    [InlineData(SongSelectionTab.RecentPlays)]
    [InlineData(SongSelectionTab.Bookmarks)]
    public async Task NewRowsWithoutTheSong_ShouldSelectAndRememberTheFirst(SongSelectionTab tab)
    {
        var screen = new Screen();
        await screen.ShowFlatTab(tab, "A", "B", "C");
        screen.Select(2);
        screen.Go(SongSelectionTab.AllSongs);
        var query = screen.HoldQuery();
        screen.Go(tab);

        query.SetResult(Rows("B", "D"));
        await screen.WaitFor(() => screen.Titles.Length == 2);
        Assert.Equal("B", screen.Selected!.Title);

        screen.Go(SongSelectionTab.AllSongs);
        query = screen.HoldQuery();
        screen.Go(tab);
        query.SetResult(Rows("C", "D", "B"));
        await screen.WaitFor(() => screen.Titles.Length == 3);
        Assert.Equal("B", screen.Selected!.Title);
    }

    [Fact]
    public async Task AQueryThatEndsOnAnotherTab_ShouldNotMoveThatTab()
    {
        var screen = new Screen();
        await screen.ShowFlatTab(SongSelectionTab.RecentPlays, "A", "B", "C");
        screen.Select(2);
        var query = screen.HoldQuery();
        screen.Go(SongSelectionTab.RecentPlays);
        screen.Go(SongSelectionTab.ByArtist);
        screen.Select(1);
        var row = screen.Selected;

        query.SetResult(Rows("C", "D", "B", "E"));
        await screen.WaitFor(() => screen.Tabs.RecentPlayNodes!.Count == 4);

        Assert.Same(row, screen.Selected);
        screen.HoldQuery();
        screen.Go(SongSelectionTab.RecentPlays);
        Assert.Equal("C", screen.Selected!.Title);
    }

    [Fact]
    public void ALibraryChange_ShouldKeepTheRowInTheOpenFolder()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);

        screen.Load(Song("Another", 7, "Artist", 705), SolarVeil(), Paper());

        Assert.Equal(new[] { "..", "Another", "Paper", "Solar Veil", "Random Select" }, screen.Titles);
        Assert.Equal("Solar Veil", screen.Selected!.Title);
    }

    [Fact]
    public void ALibraryChange_ThatRemovesTheSong_ShouldHandTheCursorToItsNeighbour()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);

        // A rescan with another level moves the song to another folder.
        screen.Load(Song("Solar Veil", 1, "Signal Coast", 245, 755, 815), Paper());

        Assert.Equal(new[] { "..", "Paper", "Random Select" }, screen.Titles);
        // DTXCX-96 section 4: the next row that is still there, not the first one.
        Assert.Equal("Paper", screen.Selected!.Title);

        screen.Send(InputCommandType.Back);
        Assert.Contains("Level 7.50 – 7.99", screen.Titles);
    }

    [Fact]
    public void ALibraryChange_ThatRemovesTheFolder_ShouldShowTheFolderList()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);

        // Solar Veil stays in the library, in other folders.
        screen.Load(Song("Solar Veil", 1, "Signal Coast", 245, 815));

        Assert.Equal(
            new[] { "Level 0.00 – 2.99", "Level 8.00 – 8.19", "Random Select" }, screen.Titles);
        // The open folder is gone; the cursor sits on its neighbour, not on the first row.
        Assert.Equal("Level 8.00 – 8.19", screen.Selected!.Title);
    }

    [Fact]
    public void AFailedLibraryUpdate_ShouldRestoreThePlaceOnANewTab()
    {
        var screen = new Screen();
        screen.Load(SolarVeil(), Paper());
        screen.OpenLevelFolderWith("Solar Veil", folderRow: 1);
        int events = 0;
        screen.Display.SelectionChanged += (_, _) =>
        {
            if (events++ == 0)
                throw new InvalidOperationException("a panel failed");
        };

        Assert.ThrowsAny<Exception>(() => screen.Load(Song("Only", 7, "Artist", 300)));

        Assert.Equal(new[] { "..", "Paper", "Solar Veil", "Random Select" }, screen.Titles);
        Assert.Equal("Solar Veil", screen.Selected!.Title);
    }

    #endregion

    private static List<SongListNode> Rows(params string[] titles) =>
        titles.Select(title => Song(title, 100 + title[0], "Artist", 500)).ToList();

    /// <summary>Charts at 2.45, 7.35 and 8.15.</summary>
    private static SongListNode SolarVeil() => Song("Solar Veil", 1, "Signal Coast", 245, 735, 815);

    /// <summary>Charts at 7.10 and 8.10.</summary>
    private static SongListNode Paper() => Song("Paper", 2, "Crane Unit", 710, 810);

    private static SongListNode Song(string title, int id, string artist, params int[] levels)
    {
        var song = new SongEntity { Id = id, Title = title, Artist = artist };
        song.Charts = levels.Select((level, index) => new SongChart
        {
            Id = id * 10 + index,
            Song = song,
            SongId = id,
            FilePath = Path.Combine(Path.GetTempPath(), "folder-tab-tests", $"{title}-{index}.dtx"),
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

    /// <summary>The stage with a real list and panels, driven by commands and pad hits.</summary>
    private sealed class Screen
    {
        private readonly UILabel _breadcrumb = new();
        private long _version;
        private Task<List<SongListNode>> _query = Task.FromResult(new List<SongListNode>());

        public Screen(Func<SongLibrary, int, bool, Task>? setBookmarkAsync = null)
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            (Stage, Tabs) = SongSelectionStageTestFactory.CreateStageWithTabs(
                game,
                () => _query,
                () => _query,
                setBookmarkAsync ?? ((_, _, _) => Task.CompletedTask));
            Stage.StageManager = Stages.Object;
            SongSelectionStageTestFactory.AttachCoreUi(Stage, Display, StatusPanel, Preview, _breadcrumb);

            var config = new Mock<IConfigManager>();
            config.SetupGet(manager => manager.Config).Returns(Config);
            SetPrivateField(Stage, "_configManager", config.Object);
            History.Activate();
            SetPrivateField(Stage, "_playHistoryPanel", History);
            SetPrivateField(Stage, "_font", Mock.Of<IFont>());
            var cursor = new Mock<ISound>();
            cursor.Setup(sound => sound.Play(It.IsAny<float>())).Callback(() => CursorSounds++);
            SetPrivateField(Stage, "_cursorMoveSound", cursor.Object);
            Search = new SongSearchFilterModal(Mock.Of<ITextInputSource>());
            SetPrivateField(Stage, "_searchFilterModal", Search);

            Display.SelectionChanged += (sender, e) =>
                InvokePrivateMethod(Stage, "OnSongSelectionChanged", sender!, e);
            Display.DifficultyChanged += (sender, e) =>
                InvokePrivateMethod(Stage, "OnDifficultyChanged", sender!, e);
            SetPrivateField(Stage, "_currentPhase", StagePhase.Normal);
            Stage.InstallTestBackgroundScope();

            SetPrivateField(game, "<SongAuthorStore>k__BackingField", Authors);
            SetAuthor(Paper(), "approvedtx");
        }

        public SongSelectionStage Stage { get; }
        public SongSelectionTabs Tabs { get; }
        public SongAuthorStore Authors { get; } = SongSelectionStageTestFactory.CreateAuthorStore();
        public Mock<IStageManager> Stages { get; } = new();
        public SongListDisplay Display { get; } = new();
        public SongStatusPanel StatusPanel { get; } = new();
        public PreviewImagePanel Preview { get; } = new();
        public PlayHistoryPanel History { get; } = new();
        public SongSearchFilterModal Search { get; }
        public ConfigData Config { get; } = new();
        public int CursorSounds { get; private set; }

        public string Breadcrumb => _breadcrumb.Text;
        public string?[] Titles => Display.CurrentList.Select(row => row.Title).ToArray();
        public SongListNode? Selected => Display.SelectedSong;
        public int Difficulty => GetPrivateField<int>(Stage, "_currentDifficulty");
        public SongChart? ShownChart => Selected.GetCurrentDifficultyChart(Difficulty);
        public string? StatusMessage => Stage.ResolveCurrentStatusMessage().Message;

        public SongPlayRequest? StartedRequest => Stages.Invocations
            .SelectMany(call => call.Arguments)
            .OfType<SongPlayRequest>()
            .LastOrDefault();

        public SongChart? StartedChart =>
            StartedRequest?.Song.GetCurrentDifficultyChart(StartedRequest.Difficulty);

        public void SetAuthor(SongListNode song, string author) =>
            SongSelectionStageTestFactory.SaveAuthors(Authors, authors => authors.WithSong(song, author));

        public void Load(params SongListNode[] rootNodes)
        {
            InvokePrivateMethod(Stage, "ReconcileLibrarySnapshot", new SongLibrarySnapshot(
                ++_version, rootNodes, new[] { Path.GetTempPath() }, rootNodes.Length, rootNodes.Length));
            Frame();
        }

        public void Frame() => InvokePrivateMethod(Stage, "OnUpdate", 0.016);

        public void Go(SongSelectionTab tab)
        {
            InvokePrivateMethod(Stage, "SwitchToTab", tab);
            Frame();
        }

        public (string? Folder, double? Level) ReadPlace()
        {
            var telemetry = new GameTelemetrySnapshot();
            Stage.PopulateTelemetry(telemetry);
            return (telemetry.SongSelectFolder, telemetry.SelectedChartLevel);
        }

        public string? ReadAuthor()
        {
            var telemetry = new GameTelemetrySnapshot();
            Stage.PopulateTelemetry(telemetry);
            return telemetry.SelectedChartAuthor;
        }

        public void Select(int row) => Display.SelectedIndex = row;

        public void Send(InputCommandType command) =>
            InvokePrivateMethod(Stage, "ExecuteInputCommand", new InputCommand(command, 0));

        public void Wait(double seconds) =>
            SetPrivateField(Stage, "_elapsedTime", GetPrivateField<double>(Stage, "_elapsedTime") + seconds);

        public void Hit(int lane, double at)
        {
            SetPrivateField(Stage, "_elapsedTime", at);
            InvokePrivateMethod(Stage, "HandlePadLaneHit", lane);
        }

        public void PreferDifficulty(int difficulty)
        {
            Display.CurrentDifficulty = difficulty;
            SetPrivateField(Stage, "_currentDifficulty", difficulty);
        }

        public void OpenLevelFolderWith(string title, int folderRow)
        {
            Go(SongSelectionTab.ByLevel);
            Select(folderRow);
            Send(InputCommandType.Activate);
            Select(Array.IndexOf(Titles, title));
        }

        /// <summary>The next Recent or Bookmarks query ends when the test says so.</summary>
        public TaskCompletionSource<List<SongListNode>> HoldQuery()
        {
            var query = new TaskCompletionSource<List<SongListNode>>();
            _query = query.Task;
            return query;
        }

        public async Task ShowFlatTab(SongSelectionTab tab, params string[] titles)
        {
            Load(Rows("A", "B", "C", "D", "E").ToArray());
            HoldQuery().SetResult(Rows(titles));
            Go(tab);
            await WaitFor(() => Titles.Length == titles.Length);
        }

        public async Task WaitFor(Func<bool> condition)
        {
            for (int i = 0; i < 400 && !condition(); i++)
            {
                await Task.Delay(5);
                Stage.Update(0.016);
            }
            Assert.True(condition());
        }

        public void VerifyNoTransition() => Assert.Empty(Stages.Invocations);
    }
}
