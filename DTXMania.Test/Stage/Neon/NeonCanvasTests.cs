#nullable enable

using System;
using System.Reflection;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>Where the slanted pass of the Neon canvas puts a plain rectangle (DTXCX-92).</summary>
[Trait("Category", "Unit")]
public sealed class NeonCanvasTests
{
    [Theory]
    [InlineData(737, 249, 250, 9)]
    [InlineData(820, 640, 181, 14)]
    [InlineData(0, 0, 100, 40)]
    public void SlantedFill_ShouldKeepItsPlaceAtTheMiddleRowAndLeanLikeTheText(
        int x, int y, int width, int height)
    {
        var white = new Mock<ITexture>();
        var drawn = Rectangle.Empty;
        white.Setup(t => t.Draw(
                It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback<SpriteBatch, Rectangle, Rectangle?, Color, float, Vector2, SpriteEffects, float>(
                (_, destination, _, _, _, _, _, _) => drawn = destination);
        var canvas = CanvasWithOpenSlantedPass(white.Object);
        var bounds = new Rectangle(x, y, width, height);

        canvas.SlantedFill(bounds, Color.White);

        var matrix = NeonText.SlantMatrix;
        var topLeft = Vector2.Transform(new Vector2(drawn.Left, drawn.Top), matrix);
        var bottomLeft = Vector2.Transform(new Vector2(drawn.Left, drawn.Bottom), matrix);
        var topRight = Vector2.Transform(new Vector2(drawn.Right, drawn.Top), matrix);
        Assert.Equal((y, height, width), (drawn.Y, drawn.Height, drawn.Width));
        Assert.InRange((topLeft.X + bottomLeft.X) / 2f, x - 0.5f, x + 0.5f);
        Assert.Equal(MathF.Tan(MathHelper.ToRadians(NeonText.SlantDegrees)) * height, topLeft.X - bottomLeft.X, 2);
        Assert.Equal(width, topRight.X - topLeft.X, 2);
    }

    // The slanted pass is already open, so no device has to begin it; an upright draw
    // would end the (absent) batch and fail the test.
    private static NeonCanvas CanvasWithOpenSlantedPass(ITexture white)
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CreateTextureFromColor(It.IsAny<Color>())).Returns(white);
        var art = NeonViewArt.TryLoad(resources.Object, null, Array.Empty<string>(), "results screen")!;
        art.Prepare(resources.Object);
        var canvas = new NeonCanvas(art);
        canvas.Start(null!);
        Set(canvas, "_open", true);
        Set(canvas, "_slanted", true);
        return canvas;
    }

    private static void Set(NeonCanvas canvas, string field, bool value) =>
        typeof(NeonCanvas).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(canvas, value);
}
