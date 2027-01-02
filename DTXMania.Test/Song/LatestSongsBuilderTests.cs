using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class LatestSongsBuilderTests
{
    private static int _nextId;

    [Fact]
    public void Match_ByAnyOneOfSeveralCharts_ShouldFindTheLocalSong()
    {
        var easy = LocalChart(300, 120, 1000);
        var hard = LocalChart(735, 145, 2000);
        var local = LocalSong("Solar Veil", "Signal Coast", easy, hard);
        var online = OnlineSong("approvedtx-1", "List Title", "List Artist", "approvedtx",
            2026, 12, 16, 145, new OnlineChart("MASTER", 735, 2000));

        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), new[] { local });

        Assert.Same(local, matching.LocalSongOf(online));
    }

    [Fact]
    public void Match_ChartWhoseFileIsGone_ShouldNotMatch()
    {
        var existing = LocalChart(300, 120, 1000);
        var gone = LocalChart(735, 145, 2000);
        var local = LocalSong("Solar Veil", "Signal Coast", existing, gone);
        local.ExistingCharts = new[] { existing };
        var matchesGone = OnlineSong("approvedtx-1", "Title", "Artist", "approvedtx",
            2026, 12, 16, 145, new OnlineChart("MASTER", 735, 2000));
        var matchesExisting = OnlineSong("approvedtx-2", "Title", "Artist", "approvedtx",
            2026, 12, 16, 120, new OnlineChart("MASTER", 300, 1000));

        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(new[] { matchesGone, matchesExisting }), new[] { local });

        Assert.Null(matching.LocalSongOf(matchesGone));
        Assert.Same(local, matching.LocalSongOf(matchesExisting));
    }

    [Theory]
    [InlineData(1001, 735, 145.0)]
    [InlineData(2000, 736, 145.0)]
    [InlineData(2000, 735, 145.02)]
    public void Match_WhenASharedFactDiffers_ShouldNotMatch(long bytes, int level, double bpm)
    {
        var local = LocalSong("Song", "Artist", LocalChart(735, 145, 2000));
        var online = OnlineSong("approvedtx-1", "Title", "Artist", "approvedtx",
            2026, 12, 16, bpm, new OnlineChart("MASTER", level, bytes));

        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), new[] { local });

        Assert.Null(matching.LocalSongOf(online));
    }

    [Fact]
    public void Match_BpmWithinOneHundredth_ShouldMatch()
    {
        var local = LocalSong("Song", "Artist", LocalChart(735, 134, 2000));
        var online = OnlineSong("approvedtx-1", "Title", "Artist", "approvedtx",
            2026, 12, 16, 134.004, new OnlineChart("MASTER", 735, 2000));

        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), new[] { local });

        Assert.Same(local, matching.LocalSongOf(online));
    }

    [Fact]
    public void Match_BpmAtTheEdgeOfOneHundredth_ShouldMatch()
    {
        var local = LocalSong("Song", "Artist", LocalChart(735, 134, 2000));
        var online = OnlineSong("approvedtx-1", "Title", "Artist", "approvedtx",
            2026, 12, 16, 134.01, new OnlineChart("MASTER", 735, 2000));

        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), new[] { local });

        Assert.Same(local, matching.LocalSongOf(online));
    }

    [Fact]
    public void Match_TwoListSongsForOneLocalSong_ShouldMarkBothAndUseNewerAuthor()
    {
        var local = LocalSong("Song", "Artist", LocalChart(735, 145, 2000));
        var newer = OnlineSong("approvedtx-2", "New", "Artist", "Newer",
            2026, 12, 17, 145, new OnlineChart("MASTER", 735, 2000));
        var older = OnlineSong("approvedtx-1", "Old", "Artist", "Older",
            2026, 12, 16, 145, new OnlineChart("MASTER", 735, 2000));

        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(new[] { older, newer }), new[] { local });

        Assert.Same(local, matching.LocalSongOf(newer));
        Assert.Same(local, matching.LocalSongOf(older));
        Assert.Equal("Newer", matching.OnlineAuthors[Key(local.ExistingCharts![0])]);

        var rows = LatestSongsBuilder.BuildRows(matching);
        Assert.Equal(new[] { "approvedtx-2", "approvedtx-1" }, rows.Select(row => row.OnlineSong!.Id));
        Assert.All(rows, row => Assert.Same(local.DatabaseSong, row.DatabaseSong));
    }

    [Fact]
    public void Match_OnlineAuthors_ShouldCoverEveryChartFileOfTheMatchedLocalSong()
    {
        var first = LocalChart(300, 120, 1000);
        var second = LocalChart(735, 145, 2000);
        var local = LocalSong("Song", "Artist", first, second);
        var online = OnlineSong("approvedtx-1", "Title", "Artist", "approvedtx",
            2026, 12, 16, 145, new OnlineChart("MASTER", 735, 2000));

        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), new[] { local });

        Assert.Equal("approvedtx", matching.OnlineAuthors[Key(first)]);
        Assert.Equal("approvedtx", matching.OnlineAuthors[Key(second)]);
    }

    [Fact]
    public void BuildRows_DownloadedRow_ShouldBeAViewOfTheLibrarySongWithAllItsChartsAndScores()
    {
        var local = LocalSong("Local Title", "Local Artist",
            LocalChart(300, 120, 1000), LocalChart(735, 145, 2000));
        local.DatabaseSong!.IsBookmarked = true;
        local.SetScore(0, new SongScore { PlayCount = 3, BestScore = 1234, BestAchievementRate = 88.5 });
        local.SetScore(1, new SongScore { PlayCount = 5, BestScore = 4321, BestAchievementRate = 91.0 });
        var beforeVariants = local.ScoreVariants;
        var beforeCharts = local.ExistingCharts!.ToArray();
        var online = OnlineSong("approvedtx-1", "List Title", "List Artist", "approvedtx",
            2026, 12, 16, 145, new OnlineChart("MASTER", 735, 2000));

        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), new[] { local });
        var row = Assert.Single(LatestSongsBuilder.BuildRows(matching));

        Assert.NotSame(local, row);
        Assert.Same(online, row.OnlineSong);
        Assert.Same(local.DatabaseSong, row.DatabaseSong);
        Assert.Same(local.DatabaseChart, row.DatabaseChart);
        Assert.Equal(local.DatabaseSongId, row.DatabaseSongId);
        Assert.Equal("Local Title", row.Title);
        Assert.Equal("Local Artist", row.DatabaseSong.Artist);
        Assert.Equal(local.ExistingCharts.Select(chart => chart.Id),
            row.ExistingCharts!.Select(chart => chart.Id));
        Assert.True(SongBookmarkIndicator.ShouldShow(row));

        SongGroupBuilder.RenewScores(row);

        Assert.Equal(3, row.GetScore(0)!.PlayCount);
        Assert.Equal(1234, row.GetScore(0)!.BestScore);
        Assert.Equal(5, row.GetScore(1)!.PlayCount);
        Assert.Equal(4321, row.GetScore(1)!.BestScore);

        // The library's own node is untouched.
        Assert.Null(local.OnlineSong);
        Assert.Same(beforeVariants, local.ScoreVariants);
        Assert.Equal(beforeCharts, local.ExistingCharts);
        Assert.Equal(3, local.GetScore(0)!.PlayCount);
    }

    [Fact]
    public void BuildRows_NotDownloadedRow_ShouldCarryFactsAndNoPath()
    {
        var firstNotes = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var secondNotes = new[] { 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 };
        var online = OnlineSong("approvedtx-1", "Orbit Lines", "蒼井ミラ", "approvedtx",
            2026, 12, 16, 142.5, 210,
            new OnlineChart("EASY", 325, 111, firstNotes),
            new OnlineChart("HARD", 735, 222, secondNotes));
        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), Array.Empty<SongListNode>());

        var row = Assert.Single(LatestSongsBuilder.BuildRows(matching));

        Assert.Equal(NodeType.Score, row.Type);
        Assert.Same(online, row.OnlineSong);
        Assert.Equal("Orbit Lines", row.Title);
        Assert.NotNull(row.DatabaseSong);
        Assert.Equal("Orbit Lines", row.DatabaseSong!.Title);
        Assert.Equal("蒼井ミラ", row.DatabaseSong.Artist);
        Assert.False(row.DatabaseSong.IsBookmarked);
        Assert.Null(row.DatabaseSongId);
        Assert.Equal(2, row.ExistingCharts!.Length);
        Assert.All(row.Scores, score => Assert.Null(score));

        for (int i = 0; i < 2; i++)
        {
            var chart = row.ExistingCharts[i];
            var source = online.Charts[i];
            Assert.Equal("", chart.FilePath);
            Assert.Equal(142.5, chart.Bpm);
            Assert.Equal(210, chart.Duration);
            Assert.Equal(source.Level, chart.DrumLevel);
            Assert.Equal(source.Notes.Sum(), chart.DrumNoteCount);
            Assert.Equal(source.Notes, chart.DrumLaneNoteCounts);
            Assert.Equal(i + 1, chart.DifficultyLevel);
            Assert.Equal(source.Label, chart.DifficultyLabel);
            Assert.True(chart.HasDrumChart);
        }

        Assert.Equal("approvedtx", SongAuthors.Empty.Of(row));
        Assert.Empty(SongAuthors.Empty.Songs);
    }

    [Fact]
    public void BuildRows_NotDownloadedRow_ShouldShowAtMostFiveChartsInListOrder()
    {
        var online = OnlineSong("approvedtx-1", "Six", "Artist", "approvedtx",
            2026, 12, 16, 150,
            new OnlineChart("One", 100, 1),
            new OnlineChart("Two", 200, 2),
            new OnlineChart("Three", 300, 3),
            new OnlineChart("Four", 400, 4),
            new OnlineChart("Five", 500, 5),
            new OnlineChart("Six", 600, 6));
        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { online }), Array.Empty<SongListNode>());

        var row = Assert.Single(LatestSongsBuilder.BuildRows(matching));

        Assert.Equal(new[] { "One", "Two", "Three", "Four", "Five" },
            row.ExistingCharts!.Select(chart => chart.DifficultyLabel));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 },
            row.ExistingCharts!.Select(chart => chart.DifficultyLevel));
    }

    [Fact]
    public void Match_WithManySharedFileSizes_ShouldFindOnlyTrueMatchesWithoutScanningUnrelatedCharts()
    {
        const int localCount = 2000;
        const int onlineCount = 400;
        const int trueMatchCount = 100;
        var locals = new SongListNode[localCount];
        for (int i = 0; i < localCount; i++)
        {
            var first = LocalChart(100 + i % 10, 100 + i, 5000);
            var second = LocalChart(700 + i % 5, 1000 + i, 5000);
            locals[i] = LocalSong("Local " + i, "Artist", first, second);
        }

        var onlineSongs = new OnlineSong[onlineCount];
        for (int i = 0; i < onlineCount; i++)
        {
            OnlineChart first;
            OnlineChart second;
            if (i < trueMatchCount)
            {
                first = new OnlineChart("A", 100 + i % 10, 5000, new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
                second = new OnlineChart("B", 700 + i % 5, 5000, new[] { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0 });
            }
            else if (i < 250)
            {
                // Same file size and level, but no local BPM within 0.01.
                first = new OnlineChart("A", 100 + i % 10, 5000, new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
                second = new OnlineChart("B", 700 + i % 5, 5000, new[] { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0 });
            }
            else
            {
                // Same file size, but a level no local chart has.
                first = new OnlineChart("A", 9000 + i % 10, 5000, new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
                second = new OnlineChart("B", 8000 + i % 5, 5000, new[] { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0 });
            }
            double bpm = i < trueMatchCount
                ? 100 + i
                : i < 250 ? 100.5 + i % 2000 : 100 + i % 2000;
            onlineSongs[i] = OnlineSong("approvedtx-" + i, "Online " + i, "Artist", "approvedtx",
                2026, 12, 16, bpm, first, second);
        }

        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(onlineSongs), locals, out int candidatesChecked);

        Assert.Equal(trueMatchCount, matching.LocalSongs.Count);
        for (int i = 0; i < onlineCount; i++)
        {
            Assert.Equal(i < trueMatchCount ? locals[i] : null, matching.LocalSongOf(onlineSongs[i]));
        }
        Assert.True(candidatesChecked <= onlineCount * 32,
            $"Inspecting {candidatesChecked} candidates for {onlineCount} lookups should stay logarithmic per lookup, not scan the same-size buckets.");
    }

    [Fact]
    public void Match_WithManyMatchingChartsInOneBpmRange_ShouldPickEarliestWithoutScanningTheWholeRange()
    {
        const int localCount = 5000;
        const int onlineCount = 2000;
        var locals = new SongListNode[localCount];
        for (int i = 0; i < localCount; i++)
            locals[i] = LocalSong("Local " + i, "Artist", LocalChart(735, 150, 5000));

        var onlineSongs = new OnlineSong[onlineCount];
        for (int i = 0; i < onlineCount; i++)
        {
            onlineSongs[i] = OnlineSong("approvedtx-" + i, "Online " + i, "Artist", "approvedtx",
                2026, 12, 16, 150, new OnlineChart("MASTER", 735, 5000));
        }

        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(onlineSongs), locals, out int candidatesChecked);

        Assert.Equal(onlineCount, matching.LocalSongs.Count);
        foreach (var online in onlineSongs)
            Assert.Same(locals[0], matching.LocalSongOf(online));
        Assert.True(candidatesChecked <= onlineCount * 64,
            $"Inspecting {candidatesChecked} candidates for {onlineCount} identical-fact lookups should stay logarithmic per lookup, not scan the {localCount} local charts in the BPM range.");
    }

    [Fact]
    public void BuildRows_ShouldOrderRowsLikeTheList()
    {
        var newer = OnlineSong("approvedtx-2", "Newer", "Artist", "approvedtx",
            2026, 12, 17, 150, new OnlineChart("MASTER", 735, 2000));
        var older = OnlineSong("approvedtx-1", "Older", "Artist", "approvedtx",
            2026, 12, 16, 150, new OnlineChart("MASTER", 735, 2000));
        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(new[] { older, newer }), Array.Empty<SongListNode>());

        var rows = LatestSongsBuilder.BuildRows(matching);

        Assert.Equal(new[] { "approvedtx-2", "approvedtx-1" }, rows.Select(row => row.OnlineSong!.Id));
    }

    private static OnlineSong OnlineSong(
        string id, string title, string artist, string author, int year, int month, int day,
        double bpm, params OnlineChart[] charts) =>
        OnlineSong(id, title, artist, author, year, month, day, bpm, 0, charts);

    private static OnlineSong OnlineSong(
        string id, string title, string artist, string author, int year, int month, int day,
        double bpm, int seconds, params OnlineChart[] charts) =>
        new(id, title, artist, author, new DateOnly(year, month, day), bpm, seconds, 0, true, true, charts);

    private static string Key(SongChart chart) => SongPathIdentity.Normalize(chart.FilePath);

    private static SongChart LocalChart(int level, double bpm, long size)
    {
        int id = System.Threading.Interlocked.Increment(ref _nextId);
        return new SongChart
        {
            Id = id,
            FilePath = SongPathIdentity.Normalize(Path.Combine(
                Path.GetTempPath(), "latest-builder", $"{id}.dtx")),
            HasDrumChart = true,
            DrumLevel = level,
            Bpm = bpm,
            FileSize = size
        };
    }

    private static SongListNode LocalSong(string title, string artist, params SongChart[] charts)
    {
        int id = System.Threading.Interlocked.Increment(ref _nextId);
        var song = new SongEntity { Id = id, Title = title, Artist = artist, Charts = charts.ToList() };
        foreach (var chart in charts)
        {
            chart.Song = song;
            chart.SongId = id;
        }

        return new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSongId = id,
            DatabaseSong = song,
            DatabaseChart = charts.FirstOrDefault(),
            ExistingCharts = charts
        };
    }
}
