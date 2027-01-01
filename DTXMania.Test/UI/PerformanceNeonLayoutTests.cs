#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.UI;

/// <summary>The places and sheet cells of the CX Neon gameplay art (DTXCX-93).</summary>
[Trait("Category", "Unit")]
public class PerformanceNeonLayoutTests
{
    private static readonly Lazy<Dictionary<string, Point>> Sizes = new(() =>
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(RepoPaths.FindRepoRoot(), "tools", "skingen", "manifest.json")));
        return doc.RootElement.GetProperty("assets").EnumerateObject()
            // Some other assets have no fixed size.
            .Where(asset => asset.Name.StartsWith("Graphics/7_neon_", StringComparison.Ordinal)
                            && !asset.Name.StartsWith("Graphics/7_neon_tab_", StringComparison.Ordinal))
            .ToDictionary(
                asset => asset.Name,
                asset => new Point(
                    asset.Value.GetProperty("width").GetInt32(), asset.Value.GetProperty("height").GetInt32()));
    });

    private static Rectangle Sheet(string path) => new(Point.Zero, Sizes.Value[path]);

    public static IEnumerable<object[]> WholePictures() => new[]
    {
        new object[] { TexturePath.NeonPlayLanes, PerformanceNeonLayout.Lanes },
        new object[] { TexturePath.NeonPlayLaneTint, PerformanceNeonLayout.LaneTint },
        new object[] { TexturePath.NeonPlayPadStrip, PerformanceNeonLayout.PadStrip },
        new object[] { TexturePath.NeonPlayHitLine, PerformanceNeonLayout.HitLine },
        new object[] { TexturePath.NeonPlayLeftPanel, PerformanceNeonLayout.LeftPanel },
        new object[] { TexturePath.NeonPlayRightPanel, PerformanceNeonLayout.RightPanel },
        new object[] { TexturePath.NeonPlayJacketFrame, PerformanceNeonLayout.JacketFrame }
    };

    [Theory]
    [MemberData(nameof(WholePictures))]
    public void WholePictures_ShouldBeDrawnAtTheirOwnSize(string path, Rectangle destination)
    {
        Assert.Equal(Sizes.Value[path], destination.Size);
    }

    [Fact]
    public void Pictures_ShouldSitWhereTheSpecPutsThem()
    {
        Assert.Equal(581, PerformanceNeonLayout.HitLine.Center.Y);
        Assert.Equal((289, 991), (PerformanceNeonLayout.HitLine.Left, PerformanceNeonLayout.HitLine.Right));
        Assert.Equal((609, 720), (PerformanceNeonLayout.PadStrip.Top, PerformanceNeonLayout.PadStrip.Bottom));
        Assert.Equal((1007, 28, 1027, 576), (PerformanceNeonLayout.SectionStrip.Left,
            PerformanceNeonLayout.SectionStrip.Top, PerformanceNeonLayout.SectionStrip.Right,
            PerformanceNeonLayout.SectionStrip.Bottom));
        Assert.Equal(new Rectangle(0, 0, 285, 720), PerformanceNeonLayout.LeftPanel);
        Assert.Equal(new Rectangle(995, 0, 285, 720), PerformanceNeonLayout.RightPanel);
        Assert.Equal(PerformanceNeonLayout.JacketCentre,
            PerformanceNeonLayout.JacketFrame.Location.ToVector2() +
            PerformanceNeonLayout.JacketFrame.Size.ToVector2() / 2f - new Vector2(0.5f));
    }

    [Fact]
    public void LaneSheetSlices_ShouldCutTheFrameFromTheFloor()
    {
        var left = PerformanceNeonLayout.LanesLeftFrame;
        var right = PerformanceNeonLayout.LanesRightFrame;

        Assert.Equal(0, left.Left);
        Assert.Equal(Sheet(TexturePath.NeonPlayLanes).Right, right.Right);
        // The floor lies between the two frame slices.
        Assert.Equal(289, PerformanceNeonLayout.Lanes.X + left.Right);
        Assert.Equal(991, PerformanceNeonLayout.Lanes.X + right.Left);
    }

    [Fact]
    public void PadCells_ShouldTileTheStripLaneByLane()
    {
        var cells = Enumerable.Range(0, 10).Select(PerformanceNeonLayout.PadCell).ToArray();

        Assert.Equal(0, cells[0].Left);
        Assert.Equal(PerformanceNeonLayout.PadStrip.Width, cells[9].Right);
        Assert.All(cells.Zip(cells.Skip(1)), pair => Assert.Equal(pair.First.Right, pair.Second.Left));
        Assert.All(cells, cell => Assert.InRange(cell.Width, 70, 71));
    }

    [Fact]
    public void ChipCells_ShouldHoldElevenChipsWithA62By15Body()
    {
        var cells = Enumerable.Range(0, 11).Select(PerformanceNeonLayout.ChipCell).ToArray();

        AssertSeparateCellsInside(TexturePath.NeonPlayChips, cells);
        Assert.Equal(cells[10], PerformanceNeonLayout.ChipBassCell);
        Assert.Equal(Sheet(TexturePath.NeonPlayChips).Right, cells[10].Right);
        Assert.Equal(new Point(62, 15), PerformanceNeonLayout.ChipBody);
        Assert.Equal(cells[0].Size.ToVector2(),
            (PerformanceNeonLayout.ChipBody + PerformanceNeonLayout.ChipBodyOffset +
             PerformanceNeonLayout.ChipBodyOffset).ToVector2());
    }

    [Fact]
    public void HitCells_ShouldHoldEveryLanesSparkAndStar()
    {
        var cells = PerformanceNeonLayout.SheetCells(TexturePath.NeonPlayHits).ToArray();

        Assert.Equal(20, cells.Length);
        AssertSeparateCellsInside(TexturePath.NeonPlayHits, cells);
        Assert.All(cells, cell => Assert.Equal(cell.Width, cell.Height));
    }

    [Theory]
    [InlineData(2, false, 2)]
    [InlineData(2, true, 10)]
    public void ChipPiece_ShouldBeTheLeftHalfOfTheChipsBody(int lane, bool bassColour, int cell)
    {
        var chip = PerformanceNeonLayout.ChipCell(cell);

        Assert.Equal(new Rectangle(chip.X + 9, 9, 31, 15), PerformanceNeonLayout.ChipPiece(lane, bassColour));
    }

    [Fact]
    public void JudgementCells_ShouldHoldEveryWordPlainAndGlowingWithinTheWordBox()
    {
        var cells = Enum.GetValues<JudgementType>()
            .SelectMany(type => new[]
            {
                PerformanceNeonLayout.JudgementCell(type, glow: false),
                PerformanceNeonLayout.JudgementCell(type, glow: true)
            })
            .ToArray();

        AssertSeparateCellsInside(TexturePath.NeonPlayJudgements, cells);
        Assert.All(cells, cell => Assert.Equal(new Point(80, 21), cell.Size));
    }

    [Fact]
    public void ComboCells_ShouldStayInsideTheSheetAndNeverOverlap()
    {
        var cells = Enumerable.Range(0, 10)
            .SelectMany(digit => new[]
            {
                PerformanceNeonLayout.ComboGlowCell(digit), PerformanceNeonLayout.ComboDigitCell(digit)
            })
            .Append(PerformanceNeonLayout.ComboLabelSource)
            .ToArray();

        AssertSeparateCellsInside(TexturePath.NeonPlayCombo, cells);
        Assert.Equal(PerformanceNeonLayout.ComboLabelSource.Size, PerformanceNeonLayout.ComboLabel.Size);
        Assert.Equal(10, PerformanceNeonLayout.ComboAdvances.Count);
    }

    [Fact]
    public void IconCells_ShouldStayInsideTheSheet()
    {
        AssertSeparateCellsInside(TexturePath.NeonPlayIcons,
            PerformanceNeonLayout.PlayerIcon, PerformanceNeonLayout.FastSlowIcon,
            PerformanceNeonLayout.AchievementIcon);
    }

    [Fact]
    public void BarPieces_ShouldStayInsideTheSheetAndMatchTheirBars()
    {
        AssertSeparateCellsInside(TexturePath.NeonPlayBars,
            PerformanceNeonLayout.LifeTrack, PerformanceNeonLayout.LifeFill,
            PerformanceNeonLayout.LifeStripes, PerformanceNeonLayout.LifeEdge,
            PerformanceNeonLayout.SongTrack, PerformanceNeonLayout.SongFill,
            PerformanceNeonLayout.SongStripes, PerformanceNeonLayout.SongEdge);
        Assert.Equal(PerformanceNeonLayout.LifeBar.Size, PerformanceNeonLayout.LifeTrack.Size);
        Assert.Equal(PerformanceNeonLayout.LifeBar.Size, PerformanceNeonLayout.LifeStripes.Size);
        Assert.Equal(PerformanceNeonLayout.SongBar.Size, PerformanceNeonLayout.SongTrack.Size);
        Assert.Equal(PerformanceNeonLayout.SongBarFill.Size, PerformanceNeonLayout.SongStripes.Size);
        Assert.True(PerformanceNeonLayout.SongBar.Contains(PerformanceNeonLayout.SongBarFill));
    }

    private static void AssertSeparateCellsInside(string path, params Rectangle[] cells)
    {
        Assert.All(cells, cell => Assert.True(Sheet(path).Contains(cell), $"{cell} leaves {path}"));
        for (int i = 0; i < cells.Length; i++)
            for (int j = i + 1; j < cells.Length; j++)
                Assert.False(cells[i].Intersects(cells[j]), $"{cells[i]} overlaps {cells[j]}");
    }
}
