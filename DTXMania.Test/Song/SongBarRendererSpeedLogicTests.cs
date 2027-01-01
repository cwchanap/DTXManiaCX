using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using System.Collections.Generic;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class SongBarRendererSpeedLogicTests
{
    [Fact]
    public void ResolveClearStatus_UsesExactSpeedVariant()
    {
        var node = new SongListNode { Type = NodeType.Score };
        node.SetScore(0, new SongScore
        {
            PlaySpeedPercent = 100,
            PlayCount = 1,
            BestAchievementRate = 73.00,
        });
        node.SetScoreVariant(0, 75, new SongScore
        {
            PlaySpeedPercent = 75,
            PlayCount = 1,
            BestAchievementRate = 72.99,
        });

        Assert.Equal(
            ClearStatus.Clear,
            SongBarRenderer.ResolveClearStatus(node, 0, 100));
        Assert.Equal(
            ClearStatus.Failed,
            SongBarRenderer.ResolveClearStatus(node, 0, 75));
    }

    [Fact]
    public void ResolveClearStatus_UnplayedSpeedDoesNotBorrowDefault()
    {
        var node = new SongListNode { Type = NodeType.Score };
        node.SetScore(0, new SongScore
        {
            PlaySpeedPercent = 100,
            PlayCount = 1,
            FullCombo = true,
        });

        Assert.Equal(
            ClearStatus.NotPlayed,
            SongBarRenderer.ResolveClearStatus(node, 0, 95));
    }

    [Fact]
    public void SongListDisplay_DifficultyNavigationCountsTheCharts()
    {
        var charts = new[]
        {
            new SongChart { FilePath = "/a.dtx", HasDrumChart = true, DrumLevel = 30 },
            new SongChart { FilePath = "/b.dtx", HasDrumChart = true, DrumLevel = 80 }
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = new SongEntity { Charts = charts.ToList() },
            ExistingCharts = charts
        };
        node.Scores[0] = new SongScore { DifficultyLevel = 30 };
        node.Scores[2] = new SongScore { DifficultyLevel = 80 };
        var display = new SongListDisplay
        {
            CurrentList = new List<SongListNode> { node },
            CurrentDifficulty = 0,
            PlaySpeedPercent = 75,
        };

        display.CycleDifficulty();

        Assert.Equal(1, display.CurrentDifficulty);
    }
}
