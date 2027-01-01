using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage.SongSelection;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage;

/// <summary>
/// The pure neighbour rule for the cursor across a refresh (DTXCX-96 spec section 4),
/// without a stage: lists from before and after, and which row answers.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongSelectionCursorRuleTests
{
    private static readonly string Root = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "cursor-rule", "songs");

    private static SongListNode Song(string title, int id) =>
        SongSelectionStageTestFactory.Score(title, id, System.IO.Path.Combine(Root, $"{title}.dtx"));

    private static SongListNode Folder(string key, params SongListNode[] children) =>
        SongSelectionStageTestFactory.Box(key, System.IO.Path.Combine(Root, key), children);

    private static string BoxIdentity(string key) =>
        $"box:{SongPathIdentity.Normalize(System.IO.Path.Combine(Root, key))}";

    /// <summary>The folder key the way the stage's browse state builds it.</summary>
    private static string Key(string name) =>
        SongPathIdentity.Normalize(System.IO.Path.Combine(Root, name));

    private static CursorListLevel Level(string? key, params SongListNode[] rows) => new()
    {
        FolderKey = key,
        Rows = rows,
    };

    private static CursorListLevel Flat(params SongListNode[] rows) => Level(null, rows);

    private static string? Select(CursorListLevel[] oldLists, CursorListLevel[] newLists, string? selected) =>
        SongSelectionCursorRule.SelectAfterRefresh(oldLists, newLists, selected);

    // ---------- the selected row survives ----------

    [Fact]
    public void ARowThatIsStillThere_StaysSelected()
    {
        var oldLists = new[] { Flat(Song("A", 1), Song("B", 2), Song("C", 3)) };
        var newLists = new[] { Flat(Song("A", 1), Song("B", 2), Song("C", 3)) };

        Assert.Equal(
            "song:2",
            Select(oldLists, newLists, "song:2"));
    }

    [Fact]
    public void NothingSelected_AnswersNothing()
    {
        var oldLists = new[] { Flat(Song("A", 1)) };
        var newLists = new[] { Flat(Song("C", 3)) };

        Assert.Null(Select(oldLists, newLists, null));
    }

    [Fact]
    public void TheRandomRow_PassesThroughUnchanged()
    {
        var oldLists = new[] { Flat(Song("A", 1)) };
        var newLists = new[] { Flat(Song("C", 3)) };

        Assert.Equal("random", Select(oldLists, newLists, "random"));
    }

    // ---------- the neighbour rules ----------

    [Fact]
    public void AMiddleSong_HandsTheCursorToTheNextOne()
    {
        var oldLists = new[] { Flat(Song("A", 1), Song("B", 2), Song("C", 3)) };
        var newLists = new[] { Flat(Song("A", 1), Song("C", 3)) };

        Assert.Equal("song:3", Select(oldLists, newLists, "song:2"));
    }

    [Fact]
    public void TheLastRow_HandsTheCursorToTheOneBefore()
    {
        var oldLists = new[] { Flat(Song("A", 1), Song("B", 2)) };
        var newLists = new[] { Flat(Song("A", 1)) };

        Assert.Equal("song:1", Select(oldLists, newLists, "song:2"));
    }

    [Fact]
    public void ARandomRowThatIsStillThere_DoesNotCountAsANeighbour()
    {
        var oldLists = new[] { Flat(Song("A", 1), Song("B", 2), SongListNode.CreateRandomNode()) };
        var newLists = new[] { Flat(Song("A", 1), SongListNode.CreateRandomNode()) };

        Assert.Equal("song:1", Select(oldLists, newLists, "song:2"));
    }

    [Fact]
    public void TheOnlyRowLeft_HandsTheCursorToIt()
    {
        var oldLists = new[] { Flat(Song("A", 1), Song("B", 2), Song("C", 3)) };
        var newLists = new[] { Flat(Song("B", 2)) };

        Assert.Equal("song:2", Select(oldLists, newLists, "song:2"));
    }

    // ---------- a whole folder gone: the rule runs in the list outside it ----------

    [Fact]
    public void AnOpenFolderThatIsGone_StartsFromItInTheListOutside()
    {
        var inner = Folder("inner", Song("Only", 1));
        var oldLists = new[]
        {
            Level(null, inner, Song("Other", 2), Song("Third", 3)),
            Level(Key("inner"), Song("Only", 1)),
        };
        // "inner" is gone: the list shows the top level again, one level deep.
        var newLists = new[]
        {
            Level(null, Song("Other", 2), Song("Third", 3)),
        };

        Assert.Equal(
            "song:2",
            Select(oldLists, newLists, "song:1"));
    }

    [Fact]
    public void AnOpenFolderThatSurvives_SearchesInsideIt()
    {
        var oldLists = new[]
        {
            Level(null, Folder("pack", Song("A", 1), Song("B", 2))),
            Level(Key("pack"), Song("A", 1), Song("B", 2)),
        };
        var newLists = new[]
        {
            Level(null, Folder("pack", Song("A", 1))),
            Level(Key("pack"), Song("A", 1)),
        };

        Assert.Equal("song:1", Select(oldLists, newLists, "song:2"));
    }

    [Fact]
    public void TwoNestedBoxesThatBothEndUpEmpty_LeadToTheNeighbourOfTheOuterOne()
    {
        var deepest = Folder("deepest", Song("Only", 1));
        var middle = Folder("middle", deepest);
        var oldLists = new[]
        {
            Level(null, Folder("left", Song("L", 4)), middle, Folder("right", Song("R", 5))),
            Level(Key("middle"), deepest),
            Level(Key("deepest"), Song("Only", 1)),
        };
        // Both "middle" and "deepest" are gone: the list shows the top level again.
        var newLists = new[]
        {
            Level(null, Folder("left", Song("L", 4)), Folder("right", Song("R", 5))),
        };

        Assert.Equal(BoxIdentity("right"), Select(oldLists, newLists, "song:1"));
    }

    [Fact]
    public void TheOuterNeighbourCanAlsoBeTheRowBefore()
    {
        var inner = Folder("inner", Song("Only", 1));
        var oldLists = new[]
        {
            Level(null, Folder("left", Song("L", 4)), inner),
            Level(Key("inner"), Song("Only", 1)),
        };
        var newLists = new[] { Level(null, Folder("left", Song("L", 4))) };

        Assert.Equal(BoxIdentity("left"), Select(oldLists, newLists, "song:1"));
    }

    // ---------- a folder row that is deleted ----------

    [Fact]
    public void ADeletedFolderRow_HandsTheCursorToItsNeighbour()
    {
        var oldLists = new[] { Flat(Folder("gone", Song("A", 1)), Folder("kept", Song("B", 2))) };
        var newLists = new[] { Flat(Folder("kept", Song("B", 2))) };

        Assert.Equal(BoxIdentity("kept"), Select(oldLists, newLists, BoxIdentity("gone")));
    }

    // ---------- the last song of the library ----------

    [Fact]
    public void AnEmptyNewList_AnswersTheOldRowForTheCallerToFallback()
    {
        var oldLists = new[] { Flat(Song("A", 1), Song("B", 2)) };
        var newLists = new[] { Flat() };

        // FindRemainingRow answers null when nothing remains, so the refresh falls
        // back to the first row.
        Assert.Null(Select(oldLists, newLists, "song:1"));
    }

    // ---------- a filtered list ----------

    [Fact]
    public void AFilteredList_UsesTheFlatRule()
    {
        var oldLists = new[] { Flat(Song("A", 1), Song("B", 2), Song("C", 3)) };
        var newLists = new[] { Flat(Song("A", 1), Song("C", 3)) };

        Assert.Equal("song:3", Select(oldLists, newLists, "song:2"));
    }

    // ---------- latest songs rows ----------

    [Fact]
    public void OnlineRow_ShouldCarryItsListSongIdentityWhileDeletingStaysWithTheLocalSong()
    {
        var local = Song("Local", 42);
        var first = Online("approvedtx-1");
        var second = Online("approvedtx-2");
        var downloaded = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Local",
            DatabaseSongId = local.DatabaseSongId,
            DatabaseSong = local.DatabaseSong,
            DatabaseChart = local.DatabaseChart,
            OnlineSong = first
        };
        var secondRow = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Local",
            DatabaseSongId = local.DatabaseSongId,
            DatabaseSong = local.DatabaseSong,
            DatabaseChart = local.DatabaseChart,
            OnlineSong = second
        };

        Assert.Equal("online:approvedtx-1", SongSelectionCursorRule.StableIdentity(downloaded));
        Assert.NotEqual(
            SongSelectionCursorRule.StableIdentity(downloaded),
            SongSelectionCursorRule.StableIdentity(secondRow));
        Assert.Equal("song:42", SongSelectionCursorRule.LocalSongIdentity(downloaded));
        Assert.Equal("song:42", SongSelectionCursorRule.LocalSongIdentity(secondRow));
        Assert.Equal("song:42", SongSelectionCursorRule.StableIdentity(local));
        Assert.Equal("song:42", SongSelectionCursorRule.LocalSongIdentity(local));
    }

    [Fact]
    public void ADownloadedListSongThatTurnsNotDownloaded_ShouldStaySelected()
    {
        var local = Song("Local", 42);
        var online = Online("approvedtx-1");
        var downloaded = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Local",
            DatabaseSongId = local.DatabaseSongId,
            DatabaseSong = local.DatabaseSong,
            DatabaseChart = local.DatabaseChart,
            OnlineSong = online
        };
        var notDownloaded = new SongListNode { Type = NodeType.Score, Title = "List Title", OnlineSong = online };
        var oldLists = new[] { Flat(downloaded) };
        var newLists = new[] { Flat(notDownloaded) };

        Assert.Equal(
            "online:approvedtx-1",
            Select(oldLists, newLists, SongSelectionCursorRule.StableIdentity(downloaded)));
        Assert.Null(SongSelectionCursorRule.LocalSongIdentity(notDownloaded));
    }

    private static OnlineSong Online(string id) => new(
        id, "Title", "Artist", "approvedtx", new DateOnly(2026, 12, 16), 150, 200, 0, false, false,
        new[] { new OnlineChart("MASTER", 735, 2000) });
}
