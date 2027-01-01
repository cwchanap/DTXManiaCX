using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class LatestSongsDifficultyTests
{
    private static int _nextId;

    [Fact]
    public void StepDifficulty_SongWithoutScores_ShouldStepThroughItsChartsAndWrap()
    {
        var node = Song("Song", Chart(300), Chart(600), Chart(900));

        Assert.Equal(1, node.StepDifficulty(0, 1));
        Assert.Equal(2, node.StepDifficulty(1, 1));
        Assert.Equal(0, node.StepDifficulty(2, 1));
        Assert.Equal(2, node.StepDifficulty(0, -1));
    }

    [Fact]
    public void StepDifficulty_OneChart_ShouldNotStep()
    {
        var node = Song("Song", Chart(300));
        Assert.Null(node.StepDifficulty(0, 1));
        Assert.Null(node.StepDifficulty(0, -1));
    }

    [Fact]
    public void StepDifficulty_NoCharts_ShouldNotStep()
    {
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        Assert.Null(node.StepDifficulty(0, 1));
        Assert.Null(node.StepDifficulty(0, -1));
    }

    [Fact]
    public void StepDifficulty_ChartsOfTheSameLevel_ShouldKeepTheListsOrder()
    {
        var row = NotDownloadedRow(
            new OnlineChart("First", 735, 100, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }),
            new OnlineChart("Second", 735, 200, new[] { 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 }));

        Assert.Equal("First", SongChartHelper.GetDisplayName(row.GetCurrentDifficultyChart(0)));
        Assert.Equal("Second", SongChartHelper.GetDisplayName(row.GetCurrentDifficultyChart(1)));
        Assert.Equal(1, row.StepDifficulty(0, 1));
        Assert.Equal("Second", SongChartHelper.GetDisplayName(row.GetCurrentDifficultyChart(1)));
        Assert.Equal(0, row.StepDifficulty(1, 1));
        Assert.Equal(1, row.StepDifficulty(0, -1));
    }

    [Fact]
    public void StepDifficulty_LocalSong_ShouldStepAsBefore()
    {
        var charts = new[] { Chart(300), Chart(600), Chart(900) };
        var node = Song("Song", charts);
        for (int slot = 0; slot < charts.Length; slot++)
            node.SetScore(slot, new SongScore { ChartId = charts[slot].Id });

        Assert.Equal(1, node.StepDifficulty(0, 1));
        Assert.Equal(2, node.StepDifficulty(1, 1));
        Assert.Equal(0, node.StepDifficulty(2, 1));
        Assert.Equal(2, node.StepDifficulty(0, -1));
    }

    [Fact]
    public void StepDifficulty_LevelFolderEntry_ShouldStepAsBefore()
    {
        var charts = new[] { Chart(705), Chart(735), Chart(800) };
        var node = Song("Song", charts);
        for (int slot = 0; slot < charts.Length; slot++)
            node.SetScore(slot, new SongScore { ChartId = charts[slot].Id });
        var folder = SongGroupBuilder.BuildLevelFolders(new[] { node })
            .Single(candidate => candidate.Group!.Key == "level:700");
        var view = Assert.Single(folder.Children);
        SongGroupBuilder.RenewScores(view);

        Assert.Equal(2, view.AvailableDifficulties);
        Assert.Equal(1, view.StepDifficulty(0, 1));
        Assert.Equal(0, view.StepDifficulty(1, 1));
        Assert.Equal(1, view.StepDifficulty(0, -1));
    }

    private static SongListNode NotDownloadedRow(params OnlineChart[] charts)
    {
        var online = new OnlineSong(
            "approvedtx-1", "Song", "Artist", "approvedtx", new DateOnly(2026, 12, 16),
            150, 200, 0, false, false, charts);
        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(new[] { online }), Array.Empty<SongListNode>());
        return Assert.Single(LatestSongsBuilder.BuildRows(matching));
    }

    private static SongChart Chart(int level)
    {
        int id = System.Threading.Interlocked.Increment(ref _nextId);
        return new SongChart
        {
            Id = id,
            FilePath = SongPathIdentity.Normalize(Path.Combine(
                Path.GetTempPath(), "latest-difficulty", $"{id}.dtx")),
            HasDrumChart = true,
            DrumLevel = level
        };
    }

    private static SongListNode Song(string title, params SongChart[] charts)
    {
        int id = System.Threading.Interlocked.Increment(ref _nextId);
        var song = new SongEntity { Id = id, Title = title, Charts = charts.ToList() };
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
