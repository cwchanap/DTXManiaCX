using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public class SongAuthorsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "authors-songs");

    [Fact]
    public void Of_ShouldFindTheNearestSetting()
    {
        var song = CreateSong("Pack/Sub/Song/a.dtx");
        var authors = SongAuthors.Empty;
        Assert.Equal("", authors.Of(song));

        authors = authors.WithFolder(At("Pack"), "Outer");
        Assert.Equal("Outer", authors.Of(song));

        authors = authors.WithFolder(At("Pack/Sub"), "Inner");
        Assert.Equal("Inner", authors.Of(song));

        authors = authors.WithSong(song, "Own");
        Assert.Equal("Own", authors.Of(song));
        Assert.Equal("Outer", authors.OfFolder(At("Pack")));
        Assert.Equal("Inner", authors.OfFolder(At("Pack/Sub/Song")));
    }

    [Fact]
    public void NoAuthor_ShouldStopTheSearch()
    {
        var single = CreateSong("Pack/One/a.dtx");
        var inSubfolder = CreateSong("Pack/Demo/Two/a.dtx");
        var other = CreateSong("Pack/Three/a.dtx");
        var authors = SongAuthors.Empty
            .WithFolder(At("Pack"), "Outer")
            .WithSong(single, "")
            .WithFolder(At("Pack/Demo"), "");

        Assert.Equal("", authors.Of(single));
        Assert.Equal("", authors.Of(inSubfolder));
        Assert.Equal("Outer", authors.Of(other));
    }

    [Fact]
    public void WithSong_ShouldSetEveryChartFileAndNoOtherSongOfTheFolder()
    {
        var song = CreateSong("Pack/bas.dtx", "Pack/adv.dtx");
        var neighbour = CreateSong("Pack/other.dtx");

        var authors = SongAuthors.Empty.WithSong(song, "Own");

        Assert.Equal(new[] { At("Pack/adv.dtx"), At("Pack/bas.dtx") }, authors.Songs.Keys.OrderBy(path => path));
        Assert.Equal("", authors.Of(neighbour));
        // A chart that joins the song later: the files already set still count.
        Assert.Equal("Own", authors.Of(CreateSong("Pack/aaa.dtx", "Pack/bas.dtx")));
    }

    [Fact]
    public void Of_ShouldCoverASongAddedToTheFolderLater()
    {
        var authors = SongAuthors.Empty.WithFolder(At("Pack"), "Outer");

        Assert.Equal("Outer", authors.Of(CreateSong("Pack/New/a.dtx")));
    }

    [Fact]
    public void PickingWhatAppliesFromAbove_ShouldRemoveTheOwnSetting()
    {
        var song = CreateSong("Pack/Sub/a.dtx", "Pack/Sub/b.dtx");
        var authors = SongAuthors.Empty
            .WithFolder(At("Pack"), "Outer")
            .WithFolder(At("Pack/Sub"), "Inner")
            .WithSong(song, "");

        authors = authors.WithSong(song, "inner");
        Assert.Empty(authors.Songs);

        authors = authors.WithFolder(At("Pack/Sub"), "Outer");
        Assert.Equal(new[] { At("Pack") }, authors.Folders.Keys);
        Assert.Equal("Outer", authors.Of(song));

        authors = authors.WithFolder(At("Pack"), "Changed");
        Assert.Equal("Changed", authors.Of(song));

        authors = authors.WithFolder(At("Pack"), "");
        Assert.Empty(authors.Folders);
    }

    [Fact]
    public void With_ShouldLeaveTheOldStateAsItWas()
    {
        var before = SongAuthors.Empty.WithFolder(At("Pack"), "Outer");

        _ = before.WithFolder(At("Pack"), "Other").WithSong(CreateSong("Pack/a.dtx"), "Own");

        Assert.Equal("Outer", before.OfFolder(At("Pack")));
        Assert.Empty(before.Songs);
    }

    [Fact]
    public void Folders_ShouldMatchWholeNamesOnly()
    {
        var authors = SongAuthors.Empty.WithFolder(At("Pack"), "Outer");

        Assert.Equal("", authors.Of(CreateSong("Pack 2/a.dtx")));
        Assert.Equal("", authors.OfFolder(At("Pack 2")));
        Assert.Equal("Outer", authors.OfFolder(At("Pack") + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Paths_ShouldFollowThePlatformInUpperAndLowerCase()
    {
        var authors = SongAuthors.Empty.WithFolder(At("Pack"), "Outer").WithSong(CreateSong("Other/A.dtx"), "Own");

        bool sameFile = !SongPathIdentity.IsCaseSensitive;
        Assert.Equal(sameFile ? "Outer" : "", authors.Of(CreateSong("PACK/a.dtx")));
        Assert.Equal(sameFile ? "Own" : "", authors.Of(CreateSong("Other/a.dtx")));
    }

    [Fact]
    public void OwnOfFolder_ShouldNotLookAbove()
    {
        var authors = SongAuthors.Empty.WithFolder(At("Pack"), "Outer").WithFolder(At("Pack/Demo"), "");

        Assert.Equal("Outer", authors.OwnOfFolder(At("Pack")));
        Assert.Equal("", authors.OwnOfFolder(At("Pack/Demo")));
        Assert.Null(authors.OwnOfFolder(At("Pack/Sub")));
    }

    [Fact]
    public void Names_ShouldBeTrimmedAndCut()
    {
        Assert.Equal("ab", SongAuthors.CleanName("  ab "));
        Assert.Equal("", SongAuthors.CleanName(null));
        Assert.Equal(new string('x', 40), SongAuthors.CleanName(new string('x', 41)));
        // The cut never splits a character that takes two code units.
        Assert.Equal(new string('x', 39), SongAuthors.CleanName(new string('x', 39) + "😀"));
    }

    [Fact]
    public void ASongWithoutFiles_ShouldHaveNoAuthorAndNoSetting()
    {
        var empty = new SongListNode { Type = NodeType.Score, DatabaseSong = new SongEntity() };

        Assert.Equal("", SongAuthors.Empty.Of(empty));
        Assert.Empty(SongAuthors.Empty.WithSong(empty, "Own").Songs);
    }

    [Fact]
    public void Of_ShouldFallBackToTheListAuthor()
    {
        var song = CreateSong("Pack/Sub/a.dtx");
        var authors = SongAuthors.Empty.WithOnline(new Dictionary<string, string>
        {
            [At("Pack/Sub/a.dtx")] = "List"
        });

        Assert.Equal("List", authors.Of(song));
    }

    [Fact]
    public void SongAndFolderSettings_ShouldWinOverTheListAuthor()
    {
        var song = CreateSong("Pack/Sub/a.dtx");
        var authors = SongAuthors.Empty.WithOnline(new Dictionary<string, string>
        {
            [At("Pack/Sub/a.dtx")] = "List"
        });

        var withFolder = authors.WithFolder(At("Pack"), "Outer");
        Assert.Equal("Outer", withFolder.Of(song));

        var withOwn = withFolder.WithSong(song, "Own");
        Assert.Equal("Own", withOwn.Of(song));
    }

    [Fact]
    public void NoAuthor_ShouldBeatTheListOnASongAndInASubfolder()
    {
        var song = CreateSong("Pack/Demo/Song/a.dtx");
        var authors = SongAuthors.Empty.WithOnline(new Dictionary<string, string>
        {
            [At("Pack/Demo/Song/a.dtx")] = "List"
        });

        Assert.Equal("", authors.WithSong(song, "").Of(song));

        var withFolder = authors.WithFolder(At("Pack"), "Outer");
        Assert.Equal("Outer", withFolder.Of(song));
        var withNoAuthorFolder = withFolder.WithFolder(At("Pack/Demo"), "");
        Assert.Equal("", withNoAuthorFolder.Of(song));
    }

    [Fact]
    public void FolderWithNothingSetAbove_ShouldLeaveNothingBehind()
    {
        var song = CreateSong("Pack/Sub/a.dtx");
        var authors = SongAuthors.Empty.WithOnline(new Dictionary<string, string>
        {
            [At("Pack/Sub/a.dtx")] = "List"
        });

        var changed = authors.WithFolder(At("Pack"), "");

        Assert.Empty(changed.Folders);
        Assert.Null(changed.OwnOfFolder(At("Pack")));
        Assert.Equal("List", changed.Of(song));
    }

    [Fact]
    public void FolderSetLater_ShouldWinAndRemovingItShouldBringTheListAuthorBack()
    {
        var song = CreateSong("Pack/Sub/a.dtx");
        var authors = SongAuthors.Empty.WithOnline(new Dictionary<string, string>
        {
            [At("Pack/Sub/a.dtx")] = "List"
        });

        var withFolder = authors.WithFolder(At("Pack"), "Later");
        Assert.Equal("Later", withFolder.Of(song));

        var removed = withFolder.WithFolder(At("Pack"), "");
        Assert.Empty(removed.Folders);
        Assert.Equal("List", removed.Of(song));
    }

    [Fact]
    public void PickingTheListAuthorOnASong_ShouldRemoveItsOwnSetting()
    {
        var song = CreateSong("Pack/a.dtx");
        var authors = SongAuthors.Empty
            .WithOnline(new Dictionary<string, string> { [At("Pack/a.dtx")] = "List" })
            .WithSong(song, "Own");

        var picked = authors.WithSong(song, "list");

        Assert.Empty(picked.Songs);
        Assert.Equal("List", picked.Of(song));
    }

    [Fact]
    public void PlacingASetting_ShouldKeepTheListAuthors()
    {
        var song = CreateSong("Pack/a.dtx");
        var authors = SongAuthors.Empty.WithOnline(new Dictionary<string, string>
        {
            [At("Pack/a.dtx")] = "List"
        });

        var changed = authors.WithSong(song, "Own").WithFolder(At("Pack"), "Folder");

        Assert.Equal("List", changed.Online[At("Pack/a.dtx")]);
    }

    private static string At(string path) => SongPathIdentity.Normalize(Path.Combine(Root, path));

    private static SongListNode CreateSong(params string[] files)
    {
        var song = new SongEntity { Title = files[0] };
        song.Charts = files.Select(file => new SongChart { FilePath = At(file), Song = song }).ToList();
        return new SongListNode { Type = NodeType.Score, Title = song.Title, DatabaseSong = song };
    }
}
