using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Online;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.UI;

[Trait("Category", "Unit")]
public sealed class LatestSongsPanelTests
{
    [Fact]
    public void StatusPanel_OnlineRowWithZeroAndPositiveLevelCharts_ShouldShowTwoCellsAndCycle()
    {
        var zeroLanes = new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        var highLanes = new[] { 0, 0, 0, 0, 0, 300, 0, 0, 0, 0 };
        var online = new OnlineSong(
            "approvedtx-1", "Orbit Lines", "蒼井ミラ", "approvedtx",
            new DateOnly(2026, 12, 16), 150, 200, 0, false, false,
            new[]
            {
                new OnlineChart("Zero", 0, 100, zeroLanes),
                new OnlineChart("High", 735, 200, highLanes)
            });
        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(new[] { online }), Array.Empty<SongListNode>());
        var row = Assert.Single(LatestSongsBuilder.BuildRows(matching));
        var display = new SongListDisplay { CurrentList = new List<SongListNode> { row } };
        var panel = new SongStatusPanel();

        for (int press = 0; press < 3; press++)
        {
            int step = press % 2;
            panel.UpdateSongInfo(row, display.CurrentDifficulty);
            var cells = InvokePrivateMethod<List<SongStatusPanel.ChartLevelInfo>>(
                    panel, "GetAvailableChartsWithLevels")
                .Where(cell => cell.InstrumentColumn == 0)
                .ToList();
            Assert.Equal(2, cells.Count);
            Assert.Equal(new[] { "Zero", "High" },
                cells.Select(cell => SongChartHelper.GetDisplayName(cell.Chart)));
            Assert.Equal((step, 0), panel.SelectedDifficultyCell());
            Assert.Equal(step == 0 ? "Zero" : "High",
                SongChartHelper.GetDisplayName(row.GetCurrentDifficultyChart(display.CurrentDifficulty)!));
            var bars = panel.ProjectNoteDistributionBars(
                row.GetCurrentDifficultyChart(display.CurrentDifficulty)!);
            if (step == 0)
                Assert.Empty(bars);
            else
                Assert.Equal(new[] { 5 }, bars.Select(bar => bar.Lane));
            Assert.True(display.CycleDifficulty());
        }
    }

    [Fact]
    public void StatusPanel_OnlineRowWithTwoChartsOfSameLevel_ShouldShowTwoCellsAndFollowEachStep()
    {
        var firstLanes = new[] { 300, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        var secondLanes = new[] { 0, 0, 0, 0, 0, 300, 0, 0, 0, 0 };
        var online = new OnlineSong(
            "approvedtx-1", "Orbit Lines", "蒼井ミラ", "approvedtx",
            new DateOnly(2026, 12, 16), 150, 200, 0, false, false,
            new[]
            {
                new OnlineChart("First", 735, 100, firstLanes),
                new OnlineChart("Second", 735, 200, secondLanes)
            });
        var matching = LatestSongsBuilder.Match(
            new OnlineSongList(new[] { online }), Array.Empty<SongListNode>());
        var row = Assert.Single(LatestSongsBuilder.BuildRows(matching));
        var display = new SongListDisplay { CurrentList = new List<SongListNode> { row } };
        var panel = new SongStatusPanel();

        var expectedNames = new[] { "First", "Second" };
        var expectedLanes = new[] { firstLanes, secondLanes };
        var seenBars = new List<int[]>();
        for (int press = 0; press < 4; press++)
        {
            int difficulty = display.CurrentDifficulty;
            int step = press % 2;
            panel.UpdateSongInfo(row, difficulty);

            var cells = InvokePrivateMethod<List<SongStatusPanel.ChartLevelInfo>>(
                panel, "GetAvailableChartsWithLevels")
                .Where(cell => cell.InstrumentColumn == 0)
                .ToList();
            Assert.Equal(2, cells.Count);
            Assert.Equal(new[] { 1, 2 }, cells.Select(cell => cell.Chart.DifficultyLevel));
            Assert.Equal(expectedNames, cells.Select(cell => SongChartHelper.GetDisplayName(cell.Chart)));
            Assert.True(InvokePrivateMethod<bool>(panel, "IsChartSelected", cells[step]));
            Assert.False(InvokePrivateMethod<bool>(panel, "IsChartSelected", cells[1 - step]));
            Assert.Equal((step, 0), panel.SelectedDifficultyCell());

            var shownChart = row.GetCurrentDifficultyChart(difficulty)!;
            Assert.Equal(expectedNames[step], SongChartHelper.GetDisplayName(shownChart));
            Assert.Equal(expectedLanes[step], shownChart.DrumLaneNoteCounts);
            seenBars.Add(panel.ProjectNoteDistributionBars(shownChart).Select(bar => bar.Lane).ToArray());

            display.CycleDifficulty();
        }

        Assert.Equal(new[] { 0 }, seenBars[0]);
        Assert.Equal(new[] { 5 }, seenBars[1]);
        Assert.Equal(seenBars[0], seenBars[2]);
        Assert.Equal(seenBars[1], seenBars[3]);
    }
}
