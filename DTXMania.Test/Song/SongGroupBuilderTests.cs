using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public class SongGroupBuilderTests
{
    private static int _nextId;

    #region Level folders

    [Fact]
    public void LevelRanges_ShouldBe24WithoutGapOrOverlap()
    {
        var ranges = SongGroupBuilder.LevelRanges;

        Assert.Equal(24, ranges.Count);
        Assert.Equal(0, ranges[0].Min);
        Assert.Equal(999, ranges[^1].Max);
        for (int i = 1; i < ranges.Count; i++)
            Assert.Equal(ranges[i - 1].Max + 1, ranges[i].Min);
    }

    [Theory]
    [InlineData(29, 9, "Level 0.00 – 2.99")]
    [InlineData(30, 0, "Level 3.00 – 3.99")]
    [InlineData(300, 0, "Level 3.00 – 3.99")]
    [InlineData(499, 0, "Level 4.00 – 4.99")]
    [InlineData(50, 0, "Level 5.00 – 5.49")]
    [InlineData(73, 5, "Level 7.00 – 7.49")]
    [InlineData(735, 0, "Level 7.00 – 7.49")]
    [InlineData(799, 0, "Level 7.50 – 7.99")]
    [InlineData(80, 0, "Level 8.00 – 8.19")]
    [InlineData(899, 0, "Level 8.80 – 8.99")]
    [InlineData(90, 0, "Level 9.00 – 9.09")]
    [InlineData(989, 0, "Level 9.80 – 9.89")]
    [InlineData(99, 0, "Level 9.90 – 9.99")]
    [InlineData(995, 0, "Level 9.90 – 9.99")]
    [InlineData(1050, 0, "Level 9.90 – 9.99")]
    public void BuildLevelFolders_ShouldPutAChartInItsRange(int level, int levelDec, string expected)
    {
        var song = CreateSong("Song", "Artist", Drums(level, levelDec));

        var folder = Assert.Single(SongGroupBuilder.BuildLevelFolders(new[] { song }));

        Assert.Equal(expected, folder.Title);
        Assert.Equal(NodeType.Box, folder.Type);
        Assert.Equal(SongGroupKind.Level, folder.Group!.Kind);
    }

    [Fact]
    public void BuildLevelFolders_ShouldShowASongOnlyWithTheChartsInRange()
    {
        var solarVeil = CreateSong("Solar Veil", "Signal Coast", Drums(245), Drums(480), Drums(735), Drums(910));
        var twoInRange = CreateSong("Twice", "Artist", Drums(705), Drums(740), Drums(800));

        var folders = SongGroupBuilder.BuildLevelFolders(new[] { solarVeil, twoInRange });

        Assert.Equal(
            new[] { "level:0", "level:400", "level:700", "level:800", "level:910" },
            folders.Select(folder => folder.Group!.Key));
        Assert.Equal(new[] { 245 }, LevelsOf(folders[0], "Solar Veil"));
        Assert.Equal(new[] { 480 }, LevelsOf(folders[1], "Solar Veil"));
        Assert.Equal(new[] { 735 }, LevelsOf(folders[2], "Solar Veil"));
        Assert.Equal(new[] { 705, 740 }, LevelsOf(folders[2], "Twice"));
        Assert.Equal(new[] { 910 }, LevelsOf(folders[4], "Solar Veil"));
    }

    [Fact]
    public void BuildLevelFolders_ShouldSortByLowestLevelInRangeThenTitle()
    {
        var folders = SongGroupBuilder.BuildLevelFolders(new[]
        {
            CreateSong("zeta", "A", Drums(710)),
            CreateSong("Late", "A", Drums(200), Drums(740)),
            CreateSong("Alpha", "A", Drums(710)),
            CreateSong("First", "A", Drums(701), Drums(749))
        });

        Assert.Equal(new[] { "Level 0.00 – 2.99", "Level 7.00 – 7.49" }, folders.Select(f => f.Title));
        Assert.Equal(new[] { "First", "Alpha", "zeta", "Late" }, folders[1].Children.Select(c => c.Title));
    }

    [Fact]
    public void BuildLevelFolders_ViewShouldKeepChartScoresAndNameTogether()
    {
        var song = CreateSong("Song", "Artist", Drums(200), Drums(735), Drums(745));
        song.DifficultyLabels = new[] { "EASY", "HARD", "HARDEST", "", "" };
        SetScore(song, 1, 100, playCount: 11);
        SetScore(song, 1, 80, playCount: 12);
        SetScore(song, 2, 100, playCount: 21);
        var before = song.ScoreVariants;

        var view = SongGroupBuilder.BuildLevelFolders(new[] { song })[1].Children[0];
        SongGroupBuilder.RenewScores(view);

        Assert.Equal(735, SongGroupBuilder.LevelOf(view.GetCurrentDifficultyChart(0)!));
        Assert.Equal(745, SongGroupBuilder.LevelOf(view.GetCurrentDifficultyChart(4)!));
        Assert.Equal("HARD", view.DifficultyLabels[0]);
        Assert.Equal("HARDEST", view.DifficultyLabels[1]);
        Assert.Equal(11, view.GetScore(0)!.PlayCount);
        Assert.Equal(12, view.GetScore(0, 80)!.PlayCount);
        Assert.Equal(21, view.GetScore(1)!.PlayCount);
        Assert.Equal(2, view.AvailableDifficulties);
        Assert.Same(before, song.ScoreVariants);
        Assert.Equal(3, song.AvailableDifficulties);
    }

    [Fact]
    public void BuildLevelFolders_ViewShouldKeepTheLibrarysPrimaryChartForJacketAndPreview()
    {
        var song = CreateSong("Song", "Artist", Drums(200), Drums(735));
        var easy = song.ExistingCharts![0];
        easy.PreviewImage = "jacket.png";
        song.DatabaseChart = easy;

        var view = SongGroupBuilder.BuildLevelFolders(new[] { song })[1].Children[0];

        Assert.Same(easy, view.DatabaseChart);
        Assert.Same(song.DatabaseSong, view.DatabaseSong);
        Assert.Equal(song.DatabaseSongId, view.DatabaseSongId);
    }

    [Fact]
    public void BuildLevelFolders_ShouldOfferTheFiveSlotsOfAllSongs()
    {
        var song = CreateSong(
            "Song", "Artist", Drums(701), Drums(702), Drums(703), Drums(704), Drums(705), Drums(706));

        var view = Assert.Single(SongGroupBuilder.BuildLevelFolders(new[] { song })).Children[0];

        Assert.Equal(new[] { 701, 702, 703, 704, 705 }, view.ExistingCharts!.Select(SongGroupBuilder.LevelOf));
    }

    [Fact]
    public void BuildLevelFolders_SongWithoutDrumLevel_ShouldStandAtTheShownLevel()
    {
        var unrated = CreateSong("Unrated", "Artist", new SongChart { HasDrumChart = true });
        var guitar = CreateSong("Guitar", "Artist", new SongChart { HasGuitarChart = true, GuitarLevel = 62 });
        var empty = CreateSong("Empty", "Artist");

        var folders = SongGroupBuilder.BuildLevelFolders(new[] { unrated, guitar, empty });

        Assert.Equal(new[] { "Level 5.00 – 5.49", "Level 6.00 – 6.49" }, folders.Select(f => f.Title));
        Assert.Equal("Unrated", Assert.Single(folders[0].Children).Title);
        Assert.Equal("Guitar", Assert.Single(folders[1].Children).Title);
    }

    [Fact]
    public void BuildFolders_ShouldReachSongsInNestedBoxesOnce()
    {
        var song = CreateSong("Song", "Artist", Drums(735));
        var again = CreateSong("Song", "Artist", Drums(735));
        again.DatabaseSongId = song.DatabaseSongId;
        var inner = SongListNode.CreateBoxNode("Inner", "/songs/inner");
        var outer = SongListNode.CreateBoxNode("Outer", "/songs");
        outer.AddChild(inner);
        inner.AddChild(song);
        var breadcrumb = song.BreadcrumbPath;
        var roots = new[] { outer, again, SongListNode.CreateRandomNode() };

        Assert.Single(Assert.Single(SongGroupBuilder.BuildLevelFolders(roots)).Children);
        Assert.Same(song, Assert.Single(Assert.Single(SongGroupBuilder.BuildArtistFolders(roots)).Children));
        Assert.Same(inner, song.Parent);
        Assert.Equal(breadcrumb, song.BreadcrumbPath);
    }

    [Fact]
    public void RenewScores_ShouldFollowAScorePublishedLater()
    {
        var song = CreateSong("Song", "Artist", Drums(200), Drums(735));
        var view = SongGroupBuilder.BuildLevelFolders(new[] { song })[1].Children[0];
        SongGroupBuilder.RenewScores(view);
        var copied = view.ScoreVariants;

        SongGroupBuilder.RenewScores(view);
        Assert.Same(copied, view.ScoreVariants);

        SetScore(song, 1, 120, playCount: 7);
        SongGroupBuilder.RenewScores(view);
        Assert.Equal(7, view.GetScore(0, 120)!.PlayCount);
        Assert.NotNull(view.GetScore(0));

        SongGroupBuilder.RenewScores(song);
        SongGroupBuilder.RenewScores(null);
    }

    #endregion

    #region Artist folders

    [Fact]
    public void BuildArtistFolders_ShouldMergeSpellingsAndPutUnknownLast()
    {
        var folders = SongGroupBuilder.BuildArtistFolders(new[]
        {
            CreateSong("Solar Veil", " signal coast ", Drums(245), Drums(735)),
            CreateSong("Nameless", null, Drums(300)),
            CreateSong("Blank", "  ", Drums(300)),
            CreateSong("新世界のα", "蒼井ミラ", Drums(300)),
            CreateSong("Last Light", "Signal Coast", Drums(230)),
            CreateSong("Zed", "Zither", Drums(300)),
            CreateSong("Echo", "echo theory", Drums(300))
        });

        Assert.Equal(
            new[] { "echo theory", "Signal Coast", "Zither", "蒼井ミラ", "Unknown Artist" },
            folders.Select(folder => folder.Title));
        Assert.Equal("artist:SIGNAL COAST", folders[1].Group!.Key);
        Assert.Equal(new[] { "Last Light", "Solar Veil" }, folders[1].Children.Select(c => c.Title));
        Assert.Equal(2, folders[1].Children[1].AvailableDifficulties);
        Assert.Equal(new[] { "Blank", "Nameless" }, folders[4].Children.Select(c => c.Title));
    }

    #endregion

    #region Author folders

    [Fact]
    public void BuildAuthorFolders_ShouldMergeSpellingsAndPutNoAuthorLast()
    {
        var songs = new[] { "Solar Veil", "Echo", "Zed", "Last Light", "Nameless", "新世界のα", "Trick" }
            .Select(title => CreateSong(title, "Artist", Drums(245), Drums(735)))
            .ToArray();
        var authors = SongAuthors.Empty
            .WithSong(songs[0], "ApproveDTX")
            .WithSong(songs[1], "zither")
            .WithSong(songs[3], "approvedtx")
            .WithSong(songs[5], "くだむ")
            .WithSong(songs[6], "No author");

        var folders = SongGroupBuilder.BuildAuthorFolders(songs, authors);

        Assert.Equal(
            new[] { "approvedtx", "No author", "zither", "くだむ", "No author" },
            folders.Select(folder => folder.Title));
        Assert.All(folders, folder => Assert.Equal(SongGroupKind.Author, folder.Group!.Kind));
        Assert.Equal(folders.Count, folders.Select(folder => folder.Group!.Key).Distinct().Count());
        Assert.Equal("author:APPROVEDTX", folders[0].Group!.Key);
        Assert.Equal(new[] { "Last Light", "Solar Veil" }, folders[0].Children.Select(song => song.Title));
        Assert.Equal("Trick", Assert.Single(folders[1].Children).Title);
        Assert.Equal(new[] { "Nameless", "Zed" }, folders[4].Children.Select(song => song.Title));
    }

    [Fact]
    public void BuildAuthorFolders_ShouldShowTheLibrarysOwnSongs()
    {
        var song = CreateSong("Song", "Artist", Drums(245), Drums(735));
        var box = SongListNode.CreateBoxNode("Box", "/songs");
        box.AddChild(song);

        var folder = Assert.Single(SongGroupBuilder.BuildAuthorFolders(new[] { box }, SongAuthors.Empty));

        Assert.Same(song, Assert.Single(folder.Children));
        Assert.Same(box, song.Parent);
    }

    #endregion

    private static SongChart Drums(int level, int levelDec = 0) =>
        new() { HasDrumChart = true, DrumLevel = level, DrumLevelDec = levelDec };

    private static IEnumerable<int> LevelsOf(SongListNode folder, string title) =>
        folder.Children.Single(child => child.Title == title).ExistingCharts!.Select(SongGroupBuilder.LevelOf);

    private static void SetScore(SongListNode node, int slot, int speed, int playCount) =>
        node.SetScoreVariant(slot, speed, new SongScore { PlayCount = playCount });

    private static SongListNode CreateSong(string title, string? artist, params SongChart[] charts)
    {
        int id = System.Threading.Interlocked.Increment(ref _nextId);
        for (int i = 0; i < charts.Length; i++)
        {
            charts[i].Id = id * 10 + i;
            charts[i].FilePath = $"/songs/{id}/{i}.dtx";
        }

        var node = new SongListNode
        {
            Title = title,
            DatabaseSongId = id,
            DatabaseSong = new SongEntity { Id = id, Title = title, Artist = artist, Charts = charts.ToList() },
            DatabaseChart = charts.FirstOrDefault(),
            ExistingCharts = charts
        };
        for (int slot = 0; slot < Math.Min(charts.Length, node.Scores.Length); slot++)
            node.SetScoreVariant(slot, 100, new SongScore { ChartId = charts[slot].Id });
        return node;
    }
}
