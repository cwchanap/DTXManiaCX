#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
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
            Array.Empty<(Vector2, Color)>()));

        Assert.True(written!.IsDisposed);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        // Begin throws when the batch was left begun.
        batch.Begin();
        batch.End();
        device.SetRenderTarget(null);
    }
}
