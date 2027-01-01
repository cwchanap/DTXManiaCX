#nullable enable

using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Xna.Framework;

namespace DTXMania.Test.Stage.Performance;

/// <summary>The positions come from running CActPerfDrumsChipFireD.cs's own formulas.</summary>
[Trait("Category", "Unit")]
public class NxHitPieceTests
{
    private static readonly Rectangle ChipSource = new(70, 640, 28, 64);

    [Theory]
    [InlineData(0, 1, 0.9, 0.1)]
    [InlineData(0, 39, 35.1, 21.902)]
    [InlineData(90, 1, 0, -0.8)]
    [InlineData(90, 39, 0, -20.769)]
    [InlineData(225, 39, -24.819, 52.075)]
    public void Star_ShouldFlyAsInNx(int degrees, int ticks, double x, double y)
    {
        var star = NxHitPiece.Star(3, Vector2.Zero, degrees, 0.5f);

        star.Update((ticks + 0.5) * 0.007);

        Assert.Equal(x, star.Position.X, 2);
        Assert.Equal(y, star.Position.Y, 2);
    }

    [Theory]
    [InlineData(-1, 1, -3.025, -6.699)]
    [InlineData(-1, 20, -57.704, -82.973)]
    [InlineData(1, 43, 117.292, -45.635)]
    public void Chip_ShouldHopAsideAsInNx(int side, int ticks, double x, double y)
    {
        var chip = NxHitPiece.Chip(side, Vector2.Zero, ChipSource);

        chip.Update((ticks + 0.5) * 0.010);

        Assert.Equal(x, chip.Position.X, 2);
        Assert.Equal(y, chip.Position.Y, 2);
        Assert.Equal(side * 0.09f * ticks, chip.Rotation, 4);
        Assert.Equal(1f, chip.Scale);
    }

    [Fact]
    public void Star_ShouldShrinkByNxsCurve()
    {
        var star = NxHitPiece.Star(3, Vector2.Zero, 0, 0.5f);
        Assert.Equal(0.5f, star.Scale);

        star.Update(20.5 * 0.007);

        Assert.Equal(0.5 * Math.Cos(Math.PI / 2 * 0.2), star.Scale, 4);
    }

    [Fact]
    public void Update_ShouldMoveTheSameAtEveryFrameRate()
    {
        var slow = NxHitPiece.Star(3, Vector2.Zero, 30, 0.5f);
        var fast = NxHitPiece.Star(3, Vector2.Zero, 30, 0.5f);

        slow.Update(0.2);
        for (int i = 0; i < 100; i++)
            fast.Update(0.002);

        Assert.Equal(slow.Position.X, fast.Position.X, 1);
        Assert.Equal(slow.Position.Y, fast.Position.Y, 1);
    }

    [Fact]
    public void Pieces_ShouldEndAfterNxsCounters()
    {
        var star = NxHitPiece.Star(3, Vector2.Zero, 0, 0.5f);
        var chip = NxHitPiece.Chip(1, Vector2.Zero, ChipSource);

        star.Update(0.275);
        chip.Update(0.435);
        Assert.False(star.IsExpired);
        Assert.False(chip.IsExpired);

        star.Update(0.01);
        chip.Update(0.01);
        Assert.True(star.IsExpired);
        Assert.True(chip.IsExpired);
    }
}
