using System.Linq;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>The shared Neon shapes and colours: no textures, no graphics device.</summary>
[Trait("Category", "Unit")]
public sealed class NeonShapesTests
{
    [Fact]
    public void SplitLevel_ShouldKeepTheDotWithTheSmallerDecimals()
    {
        Assert.Equal(("7", ".35"), NeonShapes.SplitLevel("7.35"));
        Assert.Equal(("12", ""), NeonShapes.SplitLevel("12"));
    }

    [Fact]
    public void Slices_ShouldKeepBothEndsAndStretchTheMiddle()
    {
        var (left, middle, right) = NeonShapes.Slices(505, 65, new Rectangle(10, 20, 600, 65), 70, 160);

        Assert.Equal(new NeonSlice(new(0, 0, 70, 65), new(10, 20, 70, 65)), left);
        Assert.Equal(new NeonSlice(new(70, 0, 275, 65), new(80, 20, 370, 65)), middle);
        Assert.Equal(new NeonSlice(new(345, 0, 160, 65), new(450, 20, 160, 65)), right);
    }

    [Theory]
    [InlineData(400, 200, 100, 0, 200, 200)]
    [InlineData(200, 400, 0, 100, 200, 200)]
    [InlineData(64, 64, 0, 0, 64, 64)]
    public void CoverSource_ShouldCutTheMiddleInTheShapeOfTheTarget(
        int width, int height, int x, int y, int sourceWidth, int sourceHeight)
    {
        Assert.Equal(new Rectangle(x, y, sourceWidth, sourceHeight), NeonShapes.CoverSource(width, height, 53, 53));
    }

    [Fact]
    public void Ribbon_ShouldFillTheBoxAndCutAVeeIntoTheBottom()
    {
        var box = new Rectangle(10, 20, 13, 17);

        var columns = Enumerable.Range(0, box.Width).Select(i => NeonShapes.RibbonColumn(box, i)).ToList();

        Assert.Equal(Enumerable.Range(10, 13), columns.Select(column => column.X));
        Assert.All(columns, column => Assert.Equal((20, 1), (column.Y, column.Width)));
        Assert.InRange(columns[0].Height, 16, 17);
        Assert.Equal(13, columns[6].Height);
        Assert.Equal(columns[0].Height, columns[12].Height);
    }

    [Fact]
    public void Gradient_ShouldHoldTheEndColoursAndBlendBetweenStops()
    {
        var stops = new[] { (0.25f, Color.White), (0.75f, Color.Black) };

        Assert.Equal(Color.White, NeonShapes.ColorAt(stops, 0f));
        Assert.Equal(new Color(127, 127, 127), NeonShapes.ColorAt(stops, 0.5f));
        Assert.Equal(Color.Black, NeonShapes.ColorAt(stops, 1f));
    }

    [Fact]
    public void GradientBands_ShouldTileTheTextureAndShadeOverTheInkOnly()
    {
        var stops = new[] { (0f, Color.White), (1f, Color.Black) };

        var bands = NeonShapes.GradientBands(new Point(40, 21), inkTop: 5, inkBottom: 15, stops);

        Assert.Equal(21, bands.Sum(b => b.Source.Height));
        Assert.All(bands, b => Assert.Equal((0, 40), (b.Source.X, b.Source.Width)));
        Assert.Equal(Color.White, bands[0].Color);
        Assert.Equal(Color.Black, bands[^1].Color);
    }

    [Theory]
    [InlineData(0, 56, 180, 255)]
    [InlineData(2, 255, 63, 85)]
    [InlineData(4, 78, 255, 195)]
    [InlineData(-1, 56, 180, 255)]
    public void Tier_ShouldBeTheMockupColourOfTheSlot(int tier, int r, int g, int b)
    {
        Assert.Equal(new Color(r, g, b), NeonPalette.Tier(tier));
    }

    [Fact]
    public void Mix_ShouldTakeTheShareOfTheFirstColour()
    {
        Assert.Equal(new Color(255, 191, 191), NeonPalette.Mix(Color.Red, Color.White, 0.25f));
    }

    [Fact]
    public void OpaqueBounds_ShouldFindTheArtInsideItsCell()
    {
        // A 4x4 cell of an 8x4 sheet, with faint pixels that do not count.
        var pixels = new Color[8 * 4];
        pixels[(1 * 8) + 5] = Color.White;
        pixels[(2 * 8) + 6] = Color.White;
        pixels[0] = Color.White;
        pixels[(3 * 8) + 4] = new Color(1, 1, 1, 8);

        Assert.Equal(new Rectangle(5, 1, 2, 2), NeonShapes.OpaqueBounds(pixels, 8, new Rectangle(4, 0, 4, 4)));
    }

    [Fact]
    public void OpaqueBounds_EmptyCell_ShouldKeepTheCell()
    {
        var cell = new Rectangle(4, 0, 4, 4);

        Assert.Equal(cell, NeonShapes.OpaqueBounds(new Color[8 * 4], 8, cell));
    }

    [Theory]
    [InlineData(51, 39, 36, 30, 23)] // wide art: 82% of the box's width
    [InlineData(38, 47, 30, 22, 27)] // tall art: 90% of its height
    public void FitPad_ShouldFillTheBoxWithTheArtAboutItsCentre(
        int artWidth, int artHeight, int box, int width, int height)
    {
        var fitted = NeonShapes.FitPad(new Point(artWidth, artHeight), new Rectangle(100, 200, box, box));

        Assert.Equal((width, height), (fitted.Width, fitted.Height));
        Assert.Equal((100 + box / 2 - width / 2, 200 + box / 2 - height / 2), (fitted.X, fitted.Y));
    }

    [Fact]
    public void Disc_ShouldCoverACircleWithSoftEdges()
    {
        var center = new Vector2(50f, 60f);

        var disc = NeonShapes.Disc(center, 20f);

        Assert.InRange(disc.Sum(strip => strip.Bounds.Width * strip.Coverage), 1240f, 1273f); // pi r squared
        Assert.All(disc, strip => Assert.True(new Rectangle(30, 40, 40, 40).Contains(strip.Bounds)));
        Assert.All(disc, strip => Assert.InRange(strip.Coverage, 0f, 1f));
        Assert.Contains(disc, strip => strip.Bounds.Width == 1 && strip.Coverage < 1f);
    }

    [Fact]
    public void GradientSteps_ShouldTileTheBarFromTheFirstColourToTheLast()
    {
        var stops = new (float, Color)[] { (0f, Color.Black), (1f, Color.White) };

        var steps = NeonShapes.GradientSteps(new Rectangle(10, 5, 95, 8), 25, stops);

        Assert.Equal(new[] { 10, 35, 60, 85 }, steps.Select(step => step.Bounds.X));
        Assert.Equal(new[] { 25, 25, 25, 20 }, steps.Select(step => step.Bounds.Width));
        Assert.All(steps, step => Assert.Equal((5, 8), (step.Bounds.Y, step.Bounds.Height)));
        Assert.True(steps[0].Color.R < 50 && steps[^1].Color.R > 200);
    }
}
