using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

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

    [Fact]
    public void OldFileWithoutOnline_ShouldBeRead()
    {
        Directory.CreateDirectory(_directory);
        var chart = ChartPath("song.dtx");
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["songs"] = new Dictionary<string, string> { [chart] = "Own" },
            ["folders"] = new Dictionary<string, string> { [_directory] = "Folder" }
        }));

        var store = SongAuthorStore.Load(FilePath);

        Assert.True(store.CanSave);
        Assert.Equal("Own", store.Current.Songs[chart]);
        Assert.Equal("Folder", store.Current.OfFolder(_directory));
        Assert.Empty(store.Current.Online);
    }

    [Fact]
    public void OnlineMap_ShouldBeReplacedOnlyWhenItDiffers()
    {
        Directory.CreateDirectory(_directory);
        var chart = ChartPath("song.dtx");
        var map = new Dictionary<string, string> { [chart] = "List" };
        var text = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["songs"] = new Dictionary<string, string>(),
            ["folders"] = new Dictionary<string, string>(),
            ["online"] = map
        }) + "\n";
        File.WriteAllText(FilePath, text);
        var store = SongAuthorStore.Load(FilePath);

        Assert.True(store.TryReplaceOnlineAuthors(new Dictionary<string, string>(map)));
        Assert.Equal(text, File.ReadAllText(FilePath));

        Assert.True(store.TryReplaceOnlineAuthors(new Dictionary<string, string>
        {
            [chart] = "Changed"
        }));
        Assert.NotEqual(text, File.ReadAllText(FilePath));
        Assert.Equal("Changed", store.Current.Online[chart]);
        Assert.Equal("Changed", SongAuthorStore.Load(FilePath).Current.Online[chart]);
    }

    [Fact]
    public void OnlineMap_ShouldBeReplacedAsAWhole()
    {
        var first = ChartPath("first.dtx");
        var second = ChartPath("second.dtx");
        var store = SongAuthorStore.Load(FilePath);

        Assert.True(store.TryReplaceOnlineAuthors(new Dictionary<string, string> { [first] = "First" }));
        Assert.True(store.TryReplaceOnlineAuthors(new Dictionary<string, string> { [second] = "Second" }));

        var reloaded = SongAuthorStore.Load(FilePath).Current;
        Assert.False(reloaded.Online.ContainsKey(first));
        Assert.Equal("Second", reloaded.Online[second]);
    }

    [Fact]
    public void OnlineMap_ShouldStayWhenThereIsNoList()
    {
        var chart = ChartPath("song.dtx");
        var store = SongAuthorStore.Load(FilePath);
        Assert.True(store.TryReplaceOnlineAuthors(new Dictionary<string, string> { [chart] = "List" }));
        var saved = File.ReadAllText(FilePath);

        Assert.True(store.TryReplaceOnlineAuthors(null));

        Assert.Equal(saved, File.ReadAllText(FilePath));
        Assert.Equal("List", store.Current.Online[chart]);
    }

    [Fact]
    public void UnreadableFile_ShouldStayAndNotUseTheListAuthors()
    {
        Directory.CreateDirectory(_directory);
        const string text = "not json";
        File.WriteAllText(FilePath, text);
        var store = SongAuthorStore.Load(FilePath);
        var chart = ChartPath("song.dtx");

        Assert.False(store.TryReplaceOnlineAuthors(new Dictionary<string, string> { [chart] = "List" }));

        Assert.False(store.CanSave);
        Assert.Equal(text, File.ReadAllText(FilePath));
        Assert.Empty(store.Current.Online);
        Assert.Equal("", store.Current.Of(SongWithChart(chart)));
    }

    [Fact]
    public void SavingAPlayerSetting_ShouldKeepTheOnlineMap()
    {
        var chart = ChartPath("song.dtx");
        var store = SongAuthorStore.Load(FilePath);
        Assert.True(store.TryReplaceOnlineAuthors(new Dictionary<string, string> { [chart] = "List" }));

        Assert.True(store.TrySave(store.Current.WithFolder(_directory, "Folder")));

        var reloaded = SongAuthorStore.Load(FilePath).Current;
        Assert.Equal("Folder", reloaded.OfFolder(_directory));
        Assert.Equal("List", reloaded.Online[chart]);
    }

    private string ChartPath(string fileName) =>
        SongPathIdentity.Normalize(Path.Combine(_directory, fileName));

    private static SongListNode SongWithChart(string chartPath)
    {
        var song = new SongEntity { Title = "Song" };
        var chart = new SongChart { FilePath = chartPath, Song = song };
        song.Charts.Add(chart);
        return new SongListNode { Type = NodeType.Score, DatabaseSong = song };
    }
}
