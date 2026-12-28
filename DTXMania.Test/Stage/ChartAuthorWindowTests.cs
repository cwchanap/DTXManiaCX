using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage.SongSelection;

namespace DTXMania.Test.Stage;

/// <summary>What the Chart author window offers, and what typing and moving do to it.</summary>
[Trait("Category", "Unit")]
public class ChartAuthorWindowTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "author-window", "songs");
    private static readonly string OtherRoot = Path.Combine(Path.GetTempPath(), "author-window", "more songs");

    private int _nextId = 1;

    #region Targets

    [Fact]
    public void Targets_ForASongInAPlainFolder_ShouldBeTheSongTheFolderAndTheRoot()
    {
        var song = Song("Evergreen", "Winter pack");
        var library = Library(song, Song("Frost", "Winter pack"), Song("Summer", "Other"));

        var targets = ChartAuthorTarget.ListFor(song, library);

        Assert.Equal(new[] { "Evergreen 1", "Winter pack 2", "songs 3" }, Describe(targets));
        Assert.Same(song, targets[0].Song);
        Assert.Equal(Folder("Winter pack"), targets[1].Folder);
        Assert.Null(targets[1].Song);
        Assert.Equal(new[] { "Evergreen", "Frost" }, targets[1].Songs.Select(node => node.Title));
    }

    [Fact]
    public void Targets_ShouldSkipAFolderWithNoMoreSongs()
    {
        // Each song has a folder of its own, and the pack is all there is.
        var song = Song("Evergreen", "Winter pack", "Evergreen");
        var library = Library(song, Song("Frost", "Winter pack", "Frost"));

        Assert.Equal(new[] { "Evergreen 1", "Winter pack 2" }, Describe(ChartAuthorTarget.ListFor(song, library)));
    }

    [Fact]
    public void Targets_InNestedFolders_ShouldGoUpToTheRootThatContainsTheSong()
    {
        var song = Song("Deep", "Outer", "Inner");
        var library = Library(
            song, Song("Deep 2", "Outer", "Inner"), Song("Outer song", "Outer"), Song("Top"),
            SongAt("Elsewhere", OtherRoot));

        Assert.Equal(
            new[] { "Deep 1", "Inner 2", "Outer 3", "songs 4" },
            Describe(ChartAuthorTarget.ListFor(song, library)));
    }

    [Fact]
    public void Targets_ForASongDirectlyInTheRoot_ShouldBeTheSongAndTheRoot()
    {
        var song = Song("Top");

        Assert.Equal(
            new[] { "Top 1", "songs 2" },
            Describe(ChartAuthorTarget.ListFor(song, Library(song, Song("Pack song", "Pack")))));
    }

    [Fact]
    public void Targets_ForABox_ShouldStartWithTheBoxAndUseItsTitle()
    {
        var inside = Song("Inside", "DTXFiles.club");
        var below = Song("Below", "DTXFiles.club", "More");
        var box = SongSelectionStageTestFactory.Box("Club Night Pack", Folder("DTXFiles.club"), inside, below);
        var library = Library(box, Song("Top"));

        Assert.Equal(new[] { "Club Night Pack 2", "songs 3" }, Describe(ChartAuthorTarget.ListFor(box, library)));
        Assert.Equal(
            new[] { "Inside 1", "Club Night Pack 2", "songs 3" },
            Describe(ChartAuthorTarget.ListFor(inside, library)));
    }

    [Fact]
    public void Targets_ShouldNotCountAFolderWithALongerName()
    {
        var song = Song("One", "Pack");

        Assert.Equal(
            new[] { "One 1", "Pack 2", "songs 3" },
            Describe(ChartAuthorTarget.ListFor(
                song, Library(song, Song("Two", "Pack"), Song("Three", "Pack 2")))));
    }

    [Fact]
    public void Targets_ForAFolderTheGameBuilt_ShouldBeNone()
    {
        var song = Song("One", "Pack");
        var library = Library(song);

        Assert.Empty(ChartAuthorTarget.ListFor(
            SongGroupBuilder.BuildArtistFolders(library.RootSongs).Single(), library));
        Assert.Empty(ChartAuthorTarget.ListFor(new SongListNode { Type = NodeType.BackBox }, library));
        Assert.Empty(ChartAuthorTarget.ListFor(SongListNode.CreateRandomNode(), library));
    }

    #endregion

    #region Rows

    [Fact]
    public void Rows_ShouldListTheAuthorsOfTheLibraryWithTheCurrentOneMarked()
    {
        var songs = Songs(4);
        var window = Open(songs[0], songs, authors => authors
            .WithSong(songs[0], "beta").WithSong(songs[1], "Alpha").WithSong(songs[2], "beta"));

        Assert.Equal(new[] { "Alpha 1", "beta 2 current", "none 1" }, Describe(window));
        Assert.Equal(1, window.HighlightedIndex);
    }

    [Fact]
    public void Rows_ShouldMarkTheAuthorOfTheFolder()
    {
        var songs = Songs(2);
        var window = Open(songs[0], songs, authors => authors.WithFolder(Folder("Pack"), "Alice"));

        Assert.Equal(new[] { "Alice 2 current", "none 0" }, Describe(window));
    }

    [Fact]
    public void Rows_WithoutAnAuthor_ShouldMarkNoAuthor()
    {
        var songs = Songs(2);
        var window = Open(songs[0], songs, authors => authors.WithSong(songs[1], "Alice"));

        Assert.Equal(new[] { "Alice 1", "none 1 current" }, Describe(window));
        Assert.Equal(1, window.HighlightedIndex);
    }

    [Fact]
    public void Rows_ForAFolderWhoseAuthorHasNoSongsLeft_ShouldListItWithZero()
    {
        var songs = Songs(2);
        songs.Add(Song("Outside"));
        var window = Open(songs[0], songs, authors => authors
            .WithFolder(Folder("Pack"), "Alice").WithSong(songs[0], "Bob").WithSong(songs[1], "Bob"));

        window.ChangeTarget(+1);

        Assert.Equal("Pack", window.Target.Title);
        Assert.Equal(new[] { "Alice 0 current", "Bob 2", "none 1" }, Describe(window));
        Assert.Equal(0, window.HighlightedIndex);
    }

    [Fact]
    public void Rows_ShouldShowFiveAtATimeAroundTheHighlight()
    {
        var songs = Songs(7);
        var window = Open(songs[0], songs, authors =>
        {
            for (int index = 0; index < 7; index++)
                authors = authors.WithSong(songs[index], $"author {index}");
            return authors;
        });
        Assert.Equal(8, window.Rows.Count);
        Assert.Equal((0, 5), (window.FirstVisibleRow, window.VisibleRowCount));

        var first = new List<int>();
        for (int step = 0; step < 8; step++)
        {
            window.MoveHighlight(+1);
            first.Add(window.FirstVisibleRow);
        }

        Assert.Equal(new[] { 0, 0, 1, 2, 3, 3, 3, 0 }, first);
        Assert.Equal(0, window.HighlightedIndex);

        window.MoveHighlight(-1);
        Assert.Equal((7, 3), (window.HighlightedIndex, window.FirstVisibleRow));
    }

    [Fact]
    public void ChangeTarget_ShouldStopAtBothEnds()
    {
        var songs = Songs(2);
        songs.Add(Song("Outside"));
        var window = Open(songs[0], songs);
        Assert.Equal((false, true), (window.HasPreviousTarget, window.HasNextTarget));

        window.ChangeTarget(-1);
        Assert.Same(songs[0], window.Target.Song);

        window.ChangeTarget(+1);
        Assert.Equal((true, true), (window.HasPreviousTarget, window.HasNextTarget));
        window.ChangeTarget(+1);
        window.ChangeTarget(+1);
        Assert.Equal("songs", window.Target.Title);
        Assert.Equal((true, false), (window.HasPreviousTarget, window.HasNextTarget));
    }

    #endregion

    #region Typing

    [Fact]
    public void Typing_ShouldNarrowTheRowsAndOfferTheNewName()
    {
        var window = OpenWithAuthors("approvedtx", "jumprocks1", "くだむ");

        Type(window, "APP");
        Assert.Equal(new[] { "approvedtx 1 current", "add APP" }, Describe(window));
        Assert.Equal(0, window.HighlightedIndex);

        Type(window, "x");
        Assert.Equal(new[] { "add APPx" }, Describe(window));

        for (int key = 0; key < 4; key++)
            window.Backspace();
        Type(window, "だ");
        Assert.Equal(new[] { "くだむ 1", "add だ" }, Describe(window));
    }

    [Theory]
    [InlineData("ApproveDTX")]
    [InlineData("  approvedtx  ")]
    public void Typing_AnExistingName_ShouldSelectItAndNotOfferToAddIt(string typed)
    {
        var window = OpenWithAuthors("an approvedtx fan", "approvedtx");

        Type(window, typed);

        Assert.Equal(new[] { "an approvedtx fan 1 current", "approvedtx 1" }, Describe(window));
        Assert.Equal("approvedtx", window.Highlighted.Name);
    }

    [Fact]
    public void Typing_OnlySpaces_ShouldShowAllRows()
    {
        var window = OpenWithAuthors("Alice", "Bob");
        window.MoveHighlight(+1);

        Type(window, "  ");

        Assert.Equal(new[] { "Alice 1 current", "Bob 1", "none 0" }, Describe(window));
        Assert.Equal(0, window.HighlightedIndex);
    }

    [Fact]
    public void Typing_ShouldStopAtFortyCharactersAndIgnoreControlCharacters()
    {
        var window = OpenWithAuthors("Alice");

        Type(window, "\b\r\n\t\u001b" + new string('x', 50));

        Assert.Equal(new string('x', 40), window.Text);
        Assert.Equal(new string('x', 40), window.Highlighted.Name);
    }

    [Theory]
    [InlineData(38, "🥁", 40)]
    [InlineData(39, "🥁", 39)]
    [InlineData(39, "🥁y", 40)]
    public void Typing_AnEmojiAtTheLimit_ShouldTakeAllOfItOrNothing(int before, string typed, int length)
    {
        var window = OpenWithAuthors("Alice");

        Type(window, new string('x', before) + typed);

        Assert.Equal(length, window.Text.Length);
        Assert.Equal(length == 40 && before == 38, window.Text.EndsWith("🥁", StringComparison.Ordinal));
        Assert.DoesNotContain(window.Text.EnumerateRunes(), rune => rune == System.Text.Rune.ReplacementChar);
    }

    [Fact]
    public void Typing_TheNameOfTheFoldersAuthorWithoutSongs_ShouldNotOfferToAddIt()
    {
        var songs = Songs(2);
        songs.Add(Song("Outside"));
        var window = Open(songs[0], songs, authors => authors
            .WithFolder(Folder("Pack"), "Alice").WithSong(songs[0], "Bob").WithSong(songs[1], "Bob"));
        window.ChangeTarget(+1);

        Type(window, "alice");

        Assert.Equal(new[] { "Alice 0 current" }, Describe(window));
    }

    [Theory]
    [InlineData("dana", "Dana")]
    [InlineData("da", "da")]
    public void ChangeTarget_WithTypedText_ShouldKeepTheHighlightedName(string typed, string expected)
    {
        var songs = Songs(2);
        songs.Add(Song("Outside"));
        var window = Open(songs[0], songs, authors => authors
            .WithFolder(Folder("Pack"), "Ada Dana").WithSong(songs[0], "Dana").WithSong(songs[1], "Dana"));
        Type(window, typed);
        while (window.Highlighted.Name != expected)
            window.MoveHighlight(+1);

        // Only the folder lists its own author, who has no songs left, above the others.
        window.ChangeTarget(+1);

        Assert.Equal("Ada Dana", window.Rows[0].Name);
        Assert.Equal(expected, window.Highlighted.Name);
    }

    [Fact]
    public void Backspace_ShouldDeleteAWholeCharacter()
    {
        var window = OpenWithAuthors("Alice");
        window.Backspace();
        Assert.Equal("", window.Text);

        Type(window, "a🥁");
        window.Backspace();

        Assert.Equal("a", window.Text);
    }

    [Fact]
    public void ChangeTarget_ShouldKeepTheTypedTextAndTheHighlight()
    {
        var songs = Songs(3);
        songs.Add(Song("Outside"));
        var window = Open(songs[0], songs, authors => authors
            .WithSong(songs[0], "drum one").WithSong(songs[1], "drum two").WithSong(songs[2], "other"));
        Type(window, "drum");
        window.MoveHighlight(+1);

        window.ChangeTarget(+1);

        Assert.Equal("drum", window.Text);
        Assert.Equal(new[] { "drum one 1", "drum two 1", "add drum" }, Describe(window));
        Assert.Equal(1, window.HighlightedIndex);
    }

    [Theory]
    [InlineData('e')]
    [InlineData('E')]
    public void TheOpeningKey_ShouldNotTypeUntilItWasUpOnce(char typed)
    {
        var songs = Songs(1);
        var window = Open(songs[0], songs, releaseKey: false);

        window.Type(typed);
        window.UpdateOpeningKey(isDown: true);
        window.Type(typed);
        Assert.Equal("", window.Text);

        // Another key typed while E is still down is meant for the field.
        window.Type('a');
        window.UpdateOpeningKey(isDown: false);
        window.Type(typed);
        Assert.Equal("a" + typed, window.Text);
    }

    #endregion

    #region Changes

    [Fact]
    public void Apply_ShouldSetTheHighlightedAuthorOnTheTarget()
    {
        var songs = Songs(3);
        songs.Add(Song("Outside"));
        var before = SongAuthors.Empty.WithSong(songs[1], "Alice");
        var window = Open(songs[0], songs, _ => before);

        window.MoveHighlight(-1);
        var after = window.Apply(before);
        Assert.Equal(new[] { "Alice", "Alice", "", "" }, songs.Select(after.Of));

        Type(window, " drumcraft ");
        window.ChangeTarget(+1);
        after = window.Apply(before);
        Assert.Equal(new[] { "drumcraft", "Alice", "drumcraft", "" }, songs.Select(after.Of));
        Assert.Equal("drumcraft", after.OwnOfFolder(Folder("Pack")));
    }

    [Fact]
    public void Apply_WithoutMoving_ShouldChangeNoAuthor()
    {
        var songs = Songs(2);
        songs.Add(Song("Outside"));
        var before = SongAuthors.Empty
            .WithFolder(Folder("Pack"), "Alice").WithSong(songs[0], "Bob").WithSong(songs[1], "Bob");
        var window = Open(songs[0], songs, _ => before);

        window.ChangeTarget(+1);
        var after = window.Apply(before);

        Assert.Equal(songs.Select(before.Of), songs.Select(after.Of));
        Assert.Equal("Alice", after.Of(Song("Added later", "Pack")));
    }

    #endregion

    private static string[] Describe(IEnumerable<ChartAuthorTarget> targets) =>
        targets.Select(target => $"{target.Title} {target.Songs.Count}").ToArray();

    private static string[] Describe(ChartAuthorWindow window) => window.Rows.Select(row => row.Kind switch
    {
        ChartAuthorRowKind.Add => $"add {row.Name}",
        ChartAuthorRowKind.NoAuthor => $"none {row.SongCount}{(row.IsCurrent ? " current" : "")}",
        _ => $"{row.Name} {row.SongCount}{(row.IsCurrent ? " current" : "")}"
    }).ToArray();

    private static void Type(ChartAuthorWindow window, string text)
    {
        foreach (char character in text)
            window.Type(character);
    }

    /// <summary>A window on the first of a few songs, each by another author.</summary>
    private ChartAuthorWindow OpenWithAuthors(params string[] names)
    {
        var songs = Songs(names.Length);
        return Open(songs[0], songs, authors =>
        {
            for (int index = 0; index < names.Length; index++)
                authors = authors.WithSong(songs[index], names[index]);
            return authors;
        });
    }

    private static ChartAuthorWindow Open(
        SongListNode row,
        IEnumerable<SongListNode> songs,
        Func<SongAuthors, SongAuthors>? set = null,
        bool releaseKey = true)
    {
        var library = Library(songs.ToArray());
        var window = new ChartAuthorWindow(
            ChartAuthorTarget.ListFor(row, library),
            library.RootSongs,
            set?.Invoke(SongAuthors.Empty) ?? SongAuthors.Empty);
        if (releaseKey)
            window.UpdateOpeningKey(isDown: false);
        return window;
    }

    private List<SongListNode> Songs(int count) =>
        Enumerable.Range(1, count).Select(number => Song($"Song {number}", "Pack")).ToList();

    private SongListNode Song(string title, params string[] folders) => SongAt(title, Folder(folders));

    private SongListNode SongAt(string title, string folder)
    {
        var song = SongSelectionStageTestFactory.Score(title, _nextId++, Path.Combine(folder, $"{title}.dtx"));
        song.DatabaseChart!.HasDrumChart = true;
        song.DatabaseChart.DrumLevel = 500;
        return song;
    }

    private static string Folder(params string[] folders) => Path.Combine(folders.Prepend(Root).ToArray());

    private static SongLibrarySnapshot Library(params SongListNode[] rootNodes) =>
        new(1, rootNodes, new[] { Root, OtherRoot }, rootNodes.Length, rootNodes.Length);
}
