using System;
using System.Globalization;
using System.IO;
using DTXMania.Game.Lib.Song;
using Xunit;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class SongAuthorStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "author-store-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "authors.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void SavedAuthors_ShouldComeBack()
    {
        var folder = Path.Combine(_directory, "くだむの譜面");
        var store = SongAuthorStore.Load(FilePath);
        Assert.True(store.CanSave);

        Assert.True(store.TrySave(store.Current.WithFolder(folder, "くだむ").WithFolder(Path.Combine(folder, "Demo"), "")));

        var again = SongAuthorStore.Load(FilePath).Current;
        Assert.Equal("くだむ", again.OfFolder(folder));
        Assert.Equal("", again.OwnOfFolder(Path.Combine(folder, "Demo")));
        Assert.Contains("くだむの譜面", File.ReadAllText(FilePath));
        Assert.Equal(new[] { FilePath }, Directory.GetFiles(_directory));
    }

    [Fact]
    public void SavedAuthors_ShouldReplaceTheOldFile()
    {
        var store = SongAuthorStore.Load(FilePath);
        store.TrySave(store.Current.WithFolder(_directory, "First"));
        store.TrySave(store.Current.WithFolder(_directory, "Second"));

        Assert.Equal("Second", store.Current.OfFolder(_directory));
        Assert.Equal("Second", SongAuthorStore.Load(FilePath).Current.OfFolder(_directory));
    }

    [Fact]
    public void FoldersThatSortAlikeInTheCurrentCulture_ShouldKeepTheirOwnAuthors()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("ja-JP");
        try
        {
            var store = SongAuthorStore.Load(FilePath);
            store.TrySave(store.Current
                .WithFolder(Path.Combine(_directory, "ハッピー"), "One")
                .WithFolder(Path.Combine(_directory, "はっぴー"), "Two"));

            var again = SongAuthorStore.Load(FilePath).Current;

            Assert.Equal("One", again.OfFolder(Path.Combine(_directory, "ハッピー")));
            Assert.Equal("Two", again.OfFolder(Path.Combine(_directory, "はっぴー")));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void AMissingFile_ShouldBeAnEmptyList()
    {
        var store = SongAuthorStore.Load(FilePath);

        Assert.True(store.CanSave);
        Assert.Empty(store.Current.Songs);
        Assert.Empty(store.Current.Folders);
        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"songs\": {\"/a.dtx\": 5}}")]
    public void ABrokenFile_ShouldStayAsItIs(string text)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, text);

        var store = SongAuthorStore.Load(FilePath);

        Assert.False(store.CanSave);
        Assert.Empty(store.Current.Folders);
        Assert.False(store.TrySave(store.Current.WithFolder(_directory, "Name")));
        Assert.Equal("", store.Current.OfFolder(_directory));
        Assert.Equal(text, File.ReadAllText(FilePath));
    }

    [Fact]
    public void APathThatCannotBeRead_ShouldNotCountAsAMissingFile()
    {
        // File.Exists says no to a directory, as it does to a file the player may not reach.
        Directory.CreateDirectory(FilePath);

        var store = SongAuthorStore.Load(FilePath);

        Assert.False(store.CanSave);
        Assert.Empty(store.Current.Folders);
    }

    [Fact]
    public void AHandEditedFile_ShouldBeCleaned()
    {
        Directory.CreateDirectory(_directory);
        var folder = Path.Combine(_directory, "Pack").Replace('\\', '/');
        File.WriteAllText(FilePath, $$"""{ "folders": { "{{folder}}/": "  Name ", "": "x" } }""");

        var authors = SongAuthorStore.Load(FilePath).Current;

        Assert.Equal("Name", authors.OfFolder(folder));
        Assert.Single(authors.Folders);
        Assert.Equal(
            SongPathIdentity.IsCaseSensitive ? "" : "Name",
            authors.OfFolder(folder.Replace("Pack", "PACK")));
    }

    [Fact]
    public void AFailedSave_ShouldKeepFileAndState()
    {
        var store = SongAuthorStore.Load(FilePath);
        store.TrySave(store.Current.WithFolder(_directory, "First"));
        var saved = File.ReadAllText(FilePath);
        // A directory in the place of the temporary file makes the write fail on every platform.
        Directory.CreateDirectory(FilePath + ".tmp");

        Assert.False(store.TrySave(store.Current.WithFolder(_directory, "Second")));

        Assert.True(store.CanSave);
        Assert.Equal("First", store.Current.OfFolder(_directory));
        Assert.Equal(saved, File.ReadAllText(FilePath));
    }
}
