#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>The Neon font table (HPA-1107), checked on the baked fonts without a graphics device.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class NeonFontSetTests
{
    private static readonly ConcurrentDictionary<string, SpriteFont> Baked = new();

    private static SpriteFont Load(string asset) => Baked.GetOrAdd(asset, name =>
        SpriteFontXnb.ReadSpriteFont(Path.Combine(AppContext.BaseDirectory, "Content", name + ".xnb")));

    private static string Asset(string family, int size) =>
        ManagedFont.GetBestSpriteFontAssetName(family, size, FontStyle.Regular).assetName;

    private static NeonFontSet Fonts()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
                new ManagedFont(Load(Asset(family, size)), family, size));
        return NeonFontSet.TryLoad(resources.Object, null)!;
    }

    public static IEnumerable<object[]> EveryFace() =>
        Enum.GetValues<NeonFace>().Select(face => new object[] { (int)face });

    [Theory]
    [MemberData(nameof(EveryFace))]
    public void Spec_EveryFace_ShouldBeABakedSizeOfItsFamily(int face)
    {
        var spec = NeonFontSet.Spec((NeonFace)face);

        var (asset, _, size) = ManagedFont.GetBestSpriteFontAssetName(spec.Family, spec.Size, FontStyle.Regular);

        Assert.Equal($"{spec.Family}-{spec.Size}", asset);
        Assert.Equal(spec.Size, size);
    }

    [Theory]
    [MemberData(nameof(EveryFace))]
    public void Spec_Drop_ShouldPutCapitalsOrDigitsOnTheAnchor(int face)
    {
        var spec = NeonFontSet.Spec((NeonFace)face);
        var font = Load(Asset(spec.Family, spec.Size));
        var glyph = font.GetGlyphs()[spec.Family == "Oxanium" ? '0' : 'H'];
        float inkCentre = glyph.Cropping.Y + glyph.BoundsInTexture.Height / 2f;

        Assert.InRange(font.LineSpacing / 2f - inkCentre - spec.Drop, -0.5f, 0.5f);
    }

    [Theory]
    [InlineData(NeonAlignCase.Left, 0f)]
    [InlineData(NeonAlignCase.Center, 0.5f)]
    [InlineData(NeonAlignCase.Right, 1f)]
    public void TopLeft_ShouldAlignAcrossAndPutTheDigitsOnTheAnchor(int align, float share)
    {
        var label = Fonts().Label(NeonFace.Oxanium47, "7")!.Value;
        var glyph = label.Run.Font.SpriteFont!.GetGlyphs()['7'];

        var topLeft = label.TopLeft(new Vector2(400, 300), (NeonAlign)align);

        Assert.Equal(400 - label.Size.X * share, topLeft.X, 3);
        Assert.InRange(topLeft.Y + glyph.Cropping.Y + glyph.BoundsInTexture.Height / 2f, 299f, 301f);
    }

    [Fact]
    public void Label_TextTheFaceCannotCover_ShouldUseTheGothicWithoutTheFaceDrop()
    {
        var label = Fonts().Label(NeonFace.Oxanium18, "潮")!.Value;

        Assert.Equal(24, label.Run.Font.Size);
        Assert.Equal(0f, label.Drop);
    }

    [Theory]
    [InlineData((int)NeonFace.Marker37, "她說")]
    [InlineData((int)NeonFace.Medium13, "她說")]
    [InlineData((int)NeonFace.Bold18, "她說")]
    public void Label_KanjiOnlyTheSerifCovers_ShouldDrawThemCentredInTheSerif(int face, string text)
    {
        var label = Fonts().Label((NeonFace)face, text)!.Value;

        Assert.Equal("NotoSerifJP", label.Run.Font.SourcePath);
        Assert.Equal(NeonFontSet.Spec((NeonFace)face).Size / 24f, label.Run.Scale.Y, 3);
        var glyph = label.Run.Font.SpriteFont!.GetGlyphs()[text[1]];
        float inkCentre = (glyph.Cropping.Y + glyph.BoundsInTexture.Height / 2f) * label.Run.Scale.Y;
        Assert.InRange(label.TopLeft(new Vector2(400, 300)).Y + inkCentre, 299f, 301f);
    }

    [Fact]
    public void Label_FiveCardName_ShouldDrawTheThirteenPointBakeAtTwelve()
    {
        var label = Fonts().Label(NeonFace.Bold12, "ADVANCED")!.Value;

        Assert.Equal(13, label.Run.Font.Size);
        Assert.Equal(12f / 13f, label.Run.Scale.Y, 3);
    }

    [Fact]
    public void Write_WhenDrawingThrows_ShouldGiveTheSharedFaceItsSpacingBack()
    {
        // A face of its own: the test would otherwise change one the other tests measure with.
        var face = SpriteFontXnb.ReadSpriteFont(
            Path.Combine(AppContext.BaseDirectory, "Content", Asset("Kanit-Medium", 13) + ".xnb"));
        var own = face.Spacing;
        var font = new Mock<IFont>();
        font.SetupGet(f => f.SpriteFont).Returns(face);
        font.Setup(f => f.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Throws(new InvalidOperationException("bad glyph"));
        var label = new NeonLabel(new NeonRun(font.Object, "x", Vector2.One), Vector2.One, 0f);

        Assert.Throws<InvalidOperationException>(() => NeonCanvas.Write(
            null!, label, Vector2.Zero, Color.White, 0f, Vector2.Zero, 1.5f));

        Assert.Equal(own, face.Spacing);
    }

    [Fact]
    public void Label_WiderThanItsRoom_ShouldBeNarrowed()
    {
        var label = Fonts().Label(NeonFace.Bold18, "A rather long row title", maxWidth: 150)!.Value;

        Assert.InRange(label.Size.X, 1f, 150.5f);
    }

    /// <summary>Public stand-ins: xUnit theory data cannot name the internal enum.</summary>
    public static class NeonAlignCase
    {
        public const int Left = 0;
        public const int Center = 1;
        public const int Right = 2;
    }
}
