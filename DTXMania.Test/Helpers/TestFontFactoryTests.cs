using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Headless checks for <see cref="TestFontFactory"/>'s SpriteFont construction.
/// SpriteFont samples atlas texels through glyphBounds (Glyph.BoundsInTexture);
/// cropping only offsets the draw position, so an accent rect placed in
/// cropping would silently leave every glyph on texel 0.
/// </summary>
[Trait("Category", "Unit")]
public class TestFontFactoryTests
{
    [Fact]
    public void CreateOverTexture_WithAccentGlyph_ShouldBindAccentRectToGlyphBounds()
    {
        var font = TestFontFactory.CreateOverTexture(CreateAtlasTexture(), '★');

        var star = font.Glyphs.Single(glyph => glyph.Character == '★');
        Assert.Equal(new Rectangle(1, 0, 1, 1), star.BoundsInTexture);
        Assert.Equal(new Rectangle(0, 0, 1, 1), star.Cropping);

        var plain = font.Glyphs.Single(glyph => glyph.Character == 'A');
        Assert.Equal(new Rectangle(0, 0, 1, 1), plain.BoundsInTexture);
        Assert.Equal(new Rectangle(0, 0, 1, 1), plain.Cropping);
    }

    [Fact]
    public void CreateOverTexture_WithoutAccent_ShouldKeepEveryGlyphOnTexelZero()
    {
        var font = TestFontFactory.CreateOverTexture(CreateAtlasTexture());

        Assert.DoesNotContain(font.Glyphs, glyph => glyph.Character == '★');
        Assert.All(font.Glyphs, glyph => Assert.Equal(new Rectangle(0, 0, 1, 1), glyph.BoundsInTexture));
    }

    private static Texture2D CreateAtlasTexture()
    {
        // SpriteFont's constructor stores the texture without sampling it, so
        // an uninitialized stand-in is enough for glyph-table inspection.
        var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        GC.SuppressFinalize(texture);
        return texture;
    }
}
