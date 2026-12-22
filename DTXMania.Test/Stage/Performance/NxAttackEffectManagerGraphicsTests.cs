using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

/// <summary>The grey open hi-hat art, which is created on a real GraphicsDevice.</summary>
[Collection("GraphicsTests")]
[Trait("Category", "Unit")]
public sealed class NxAttackEffectManagerGraphicsTests : IDisposable
{
    private readonly TestGraphicsDeviceService _graphicsService = new();

    public void Dispose() => _graphicsService.Dispose();

    [GraphicsFact]
    public void OpenHiHatArt_ShouldBeAGreyCopyThatTheManagerOwns()
    {
        var device = _graphicsService.RequiredDevice;
        var source = new Texture2D(device, 2, 1);
        var blue = new[] { new Color(59, 76, 140, 255), new Color(10, 20, 40, 128) };
        source.SetData(blue);
        using var hiHat = new ManagedTexture(device, source, "hihat.png");
        ITexture grey;

        using (var manager = new NxAttackEffectManager(
            NxAttackEffectManagerTests.CreateHiHatSparkResources(hiHat).Object))
        {
            var sparks = ReflectionHelpers.GetPrivateField<ITexture?[]>(manager, "_laneSparkTextures")!;
            grey = Assert.IsType<ManagedTexture>(sparks[10]);

            Assert.NotSame(hiHat, grey);
            Assert.Equal("hihat.png_grey", grey.SourcePath);
            Assert.Equal(new[] { new Color(140, 140, 140, 255), new Color(40, 40, 40, 128) }, grey.GetColorData());
            Assert.Equal(1, grey.ReferenceCount);

            // The closed hi-hat keeps its own colour and is the only holder of the original.
            Assert.Same(hiHat, sparks[1]);
            Assert.Equal(blue, hiHat.GetColorData());
            Assert.Equal(1, hiHat.ReferenceCount);
        }

        Assert.True(grey.IsDisposed);
        Assert.False(hiHat.IsDisposed);
        Assert.Equal(0, hiHat.ReferenceCount);
    }
}
