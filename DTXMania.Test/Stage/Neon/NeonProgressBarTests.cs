#nullable enable

using System;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>The bar the startup and loading screens share, at both of its widths (DTXCX-88).</summary>
[Trait("Category", "Unit")]
public sealed class NeonProgressBarTests
{
    private static readonly NeonProgressBar Loading = new(new Rectangle(68, 652, 1144, 16));
    private static readonly NeonProgressBar Startup = new(new Rectangle(320, 636, 640, 16));

    [Fact]
    public void Fill_ShouldLieInsideTheBorderAndPadding()
    {
        Assert.Equal(new Rectangle(71, 655, 1138, 10), Loading.Fill);
        Assert.Equal(new Rectangle(323, 639, 634, 10), Startup.Fill);
    }

    [Theory]
    [InlineData(-0.25f, 0, 0)]
    [InlineData(0f, 0, 0)]
    [InlineData(0.5f, 569, 317)]
    [InlineData(0.7f, 797, 444)]
    [InlineData(1f, 1138, 634)]
    [InlineData(1.5f, 1138, 634)]
    public void FillWidth_ShouldBeTheShareHeldInsideTheBar(float fraction, int loading, int startup)
    {
        Assert.Equal(loading, Loading.FillWidth(fraction));
        Assert.Equal(startup, Startup.FillWidth(fraction));
    }

    [Theory]
    [InlineData(1138)]
    [InlineData(569)]
    [InlineData(444)]
    public void FillPlacement_ShouldPutTheGradientExactlyOverTheFilledPart(int width)
    {
        foreach (var bar in new[] { Loading, Startup })
        {
            var (position, scale) = bar.FillPlacement(width);
            var art = NeonProgressBar.FillArtContent;

            Assert.Equal(bar.Fill.X, position.X + art.X * scale, 2);
            Assert.Equal(bar.Fill.X + width, position.X + art.Right * scale, 2);
            Assert.Equal(bar.Fill.Y, position.Y + art.Y, 3);
        }
    }

    [Fact]
    public void SkewMatrix_ShouldLean16DegreesAboutTheBarsOwnMiddleRow()
    {
        float tangent = MathF.Tan(MathHelper.ToRadians(16f));
        foreach (var bar in new[] { Loading, Startup })
        {
            var track = bar.Track;
            var top = Vector2.Transform(new Vector2(track.X, track.Top), bar.SkewMatrix);
            var middle = Vector2.Transform(new Vector2(track.X, track.Center.Y), bar.SkewMatrix);
            var bottom = Vector2.Transform(new Vector2(track.X, track.Bottom), bar.SkewMatrix);

            Assert.Equal(track.X + tangent * 8f, top.X, 2);
            Assert.Equal(track.X, middle.X, 2);
            Assert.Equal(track.X - tangent * 8f, bottom.X, 2);
            Assert.Equal((track.Top, track.Center.Y, track.Bottom), (top.Y, middle.Y, bottom.Y));
        }
    }
}
