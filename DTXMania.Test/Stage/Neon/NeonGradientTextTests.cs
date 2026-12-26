#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>Gradient text render targets and their batch state.</summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonGradientTextTests
{
    [GraphicsFact]
    public void GradientText_WhenWritingThrows_ShouldLeaveNoBatchTargetOrBinding()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        using var batch = new SpriteBatch(device);
        using var outer = new RenderTarget2D(device, 4, 4);
        RenderTarget2D? written = null;
        var font = new Mock<IFont>();
        font.Setup(f => f.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Callback(() => written = (RenderTarget2D)device.GetRenderTargets().Single().RenderTarget)
            .Throws(new InvalidOperationException("bad glyph"));
        var label = new NeonLabel(new NeonRun(font.Object, "A", Vector2.One), new Vector2(10, 10), 0f);
        device.SetRenderTarget(outer);

        Assert.Throws<InvalidOperationException>(() => NeonGradientText.Render(
            batch, new[] { (label, Vector2.Zero) }, 0f, 10f, NeonPalette.TitleStops,
            Array.Empty<(Vector2, Color)>(), includeGlyphInk: false));

        Assert.True(written!.IsDisposed);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        // Begin throws when the batch was left begun.
        batch.Begin();
        batch.End();
        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void Render_BoxOnlyShouldUseTheOldSizingAndIncludeGlyphInkShouldAddInk()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        using var batch = new SpriteBatch(device);
        var sprite = SpriteFontXnb.ReadSpriteFont(
            Path.Combine(AppContext.BaseDirectory, "Content", "PermanentMarker-37.xnb"));
        const string text = "E2E Neon Box";
        var size = sprite.MeasureString(text);
        var font = new Mock<IFont>();
        font.SetupGet(f => f.SpriteFont).Returns(sprite);
        font.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns((string value) => sprite.MeasureString(value));
        RenderTarget2D? active = null;
        Vector2 drawn = default;
        font.Setup(f => f.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Callback<SpriteBatch, string, Vector2, Color, float, Vector2, Vector2, SpriteEffects, float>(
                (_, _, position, _, _, _, _, _, _) =>
                {
                    active = (RenderTarget2D)device.GetRenderTargets().Single().RenderTarget;
                    drawn = position;
                });
        var label = new NeonLabel(new NeonRun(font.Object, text, Vector2.One), size, -1.5f);
        var anchor = SongSelectionNeonLayout.Featured.TitleLeft;
        var topLeft = label.TopLeft(anchor);
        var parts = new[] { (label, topLeft) };
        var boxOnly = NeonGradientText.MeasureTarget(parts, includeGlyphInk: false);
        var inkAware = NeonGradientText.MeasureTarget(parts, includeGlyphInk: true);
        var oldPosition = new Vector2(MathF.Floor(topLeft.X) - 2f, MathF.Floor(topLeft.Y) - 2f);
        var oldSize = new Point(
            (int)MathF.Ceiling(topLeft.X + label.Size.X - oldPosition.X) + 2,
            (int)MathF.Ceiling(topLeft.Y + label.Size.Y - oldPosition.Y) + 2);

        Assert.Equal(oldPosition, boxOnly.Position);
        Assert.Equal(oldSize, boxOnly.Size);
        Assert.True(boxOnly != inkAware, $"ink-aware {inkAware} should differ from box-only {boxOnly}");

        active = null;
        drawn = default;
        using (var gradient = NeonGradientText.Render(
                   batch, parts, 0f, 10f, NeonPalette.TitleStops, Array.Empty<(Vector2, Color)>(),
                   includeGlyphInk: false))
        {
            Assert.Equal(oldPosition, gradient.Position);
            Assert.Equal(oldSize, new Point(active!.Width, active.Height));
            var at = topLeft - oldPosition;
            Assert.Equal(new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), drawn);
        }

        active = null;
        using (var title = NeonGoldTitle.Render(
                batch, NeonFace.Marker37, label, anchor, includeGlyphInk: false))
        {
            Assert.Equal(oldPosition, title.Position);
            Assert.Equal(oldSize, new Point(active!.Width, active.Height));
        }

        active = null;
        using (var title = NeonGoldTitle.Render(
                   batch, NeonFace.Marker37, label, anchor, includeGlyphInk: true))
        {
            Assert.Equal(inkAware.Position, title.Position);
            Assert.Equal(inkAware.Size, new Point(active!.Width, active.Height));
        }
    }
}
