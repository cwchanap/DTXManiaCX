#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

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

    private static NeonFontSet Fonts() => Fonts(Enum.GetValues<NeonFace>());

    private static NeonFontSet Fonts(IReadOnlyList<NeonFace> faces)
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
                new ManagedFont(Load(Asset(family, size)), family, size));
        return NeonFontSet.TryLoad(resources.Object, null, faces, "song select")!;
    }

    [Fact]
    public void TryLoad_SubsetOfFaces_ShouldLoadOnlyThoseAndTheFallbacks()
    {
        var requested = new List<(string Family, int Size)>();
        var fonts = new List<Mock<IFont>>();
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
            {
                requested.Add((family, size));
                var font = new Mock<IFont>();
                font.SetupGet(f => f.Size).Returns(size);
                font.SetupGet(f => f.IsDefaultFontFallback).Returns(false);
                font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
                font.Setup(f => f.MeasureString(It.IsAny<string>()))
                    .Returns((string text) => new Vector2(10f * text.Length, size));
                fonts.Add(font);
                return font.Object;
            });

        var set = NeonFontSet.TryLoad(
            resources.Object, null, new[] { NeonFace.Marker37, NeonFace.Oxanium18 }, "loading screen");

        Assert.NotNull(set);
        Assert.Equal(
            new[]
            {
                ("PermanentMarker", 37), ("Oxanium", 18),
                ("BIZUDPGothic", 14), ("BIZUDPGothic", 24), ("BIZUDPGothic", 48), ("NotoSerifJP", 24)
            },
            requested);
        Assert.NotNull(set!.Label(NeonFace.Oxanium18, "176"));
        Assert.Null(set.Label(NeonFace.Marker23, "Unrequested"));
        set.Release();
        Assert.All(fonts, font => font.Verify(f => f.RemoveReference(), Times.Once));
    }

    [Fact]
    public void TryLoad_SubsetOfFaces_ShouldGiveTheirLoadedFontsForBakedSizeChecks()
    {
        var set = Fonts(new[] { NeonFace.Marker37, NeonFace.Medium13 });

        Assert.Equal(37, set.LoadedFont(NeonFace.Marker37)!.Size);
        Assert.Equal(13, set.LoadedFont(NeonFace.Medium13)!.Size);
        Assert.Null(set.LoadedFont(NeonFace.Oxanium47));
        set.Release();
    }

    [Fact]
    public void Spec_ResultRate_ShouldBeTheSixteenPointTomorrow()
    {
        var rate = NeonFontSet.Spec(NeonFace.Tomorrow16);

        Assert.Equal(("Tomorrow", 16), (rate.Family, rate.Size));
    }

    [Fact]
    public void Spec_ResultScore_ShouldBeTheSixtyThreePointOxanium()
    {
        var score = NeonFontSet.Spec(NeonFace.Oxanium63);

        Assert.Equal(("Oxanium", 63), (score.Family, score.Size));
    }

    [Fact]
    public void Spec_LoadingFaces_ShouldBeMarker62AndMedium19()
    {
        var title = NeonFontSet.Spec(NeonFace.Marker62);
        var artist = NeonFontSet.Spec(NeonFace.Medium19);

        Assert.Equal(("PermanentMarker", 62), (title.Family, title.Size));
        Assert.Equal(("Kanit-Medium", 19), (artist.Family, artist.Size));
    }

    [Fact]
    public void TryLoad_LoadingFaces_ShouldLoadOnlyThemAndTheirLoadedFontsForBakedSizeChecks()
    {
        var requested = new List<(string Family, int Size)>();
        var fonts = new List<Mock<IFont>>();
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
            {
                requested.Add((family, size));
                var font = new Mock<IFont>();
                font.SetupGet(f => f.Size).Returns(size);
                font.SetupGet(f => f.IsDefaultFontFallback).Returns(false);
                font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
                font.Setup(f => f.MeasureString(It.IsAny<string>()))
                    .Returns((string text) => new Vector2(10f * text.Length, size));
                fonts.Add(font);
                return font.Object;
            });

        var set = NeonFontSet.TryLoad(
            resources.Object, null, new[] { NeonFace.Marker62, NeonFace.Medium19 }, "loading screen");

        Assert.NotNull(set);
        Assert.Equal(
            new[]
            {
                ("PermanentMarker", 62), ("Kanit-Medium", 19),
                ("BIZUDPGothic", 14), ("BIZUDPGothic", 24), ("BIZUDPGothic", 48), ("NotoSerifJP", 24)
            },
            requested);
        Assert.Equal(62, set!.LoadedFont(NeonFace.Marker62)!.Size);
        Assert.Equal(19, set.LoadedFont(NeonFace.Medium19)!.Size);
        Assert.Null(set.LoadedFont(NeonFace.Marker37));
        set.Release();
        Assert.All(fonts, font => font.Verify(f => f.RemoveReference(), Times.Once));
    }

    [Fact]
    public void TryLoad_MissingFont_ShouldReleaseEverythingAndLogOneLineNamingTheScreen()
    {
        var fonts = new List<Mock<IFont>>();
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
            {
                if (family == "Oxanium" && size == 18)
                    return null!;
                var font = new Mock<IFont>();
                font.SetupGet(f => f.Size).Returns(size);
                font.SetupGet(f => f.IsDefaultFontFallback).Returns(false);
                fonts.Add(font);
                return font.Object;
            });
        var log = new List<string>();
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call =>
                log.Add(call.Arguments[2]?.ToString() ?? string.Empty)));

        var set = NeonFontSet.TryLoad(
            resources.Object, logger.Object, new[] { NeonFace.Marker37, NeonFace.Oxanium18 }, "loading screen");

        Assert.Null(set);
        Assert.All(fonts, font => font.Verify(f => f.RemoveReference(), Times.Once));
        var line = Assert.Single(log);
        Assert.Contains("loading screen", line);
        Assert.Contains("Oxanium-18", line);
    }

    [Fact]
    public void TryLoad_MissingFallbackFont_ShouldReleaseEverythingAndLogOneLineNamingTheScreen()
    {
        var fonts = new List<Mock<IFont>>();
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
            {
                if (family == "NotoSerifJP")
                    return null!;
                var font = new Mock<IFont>();
                font.SetupGet(f => f.Size).Returns(size);
                font.SetupGet(f => f.IsDefaultFontFallback).Returns(false);
                fonts.Add(font);
                return font.Object;
            });
        var log = new List<string>();
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call =>
                log.Add(call.Arguments[2]?.ToString() ?? string.Empty)));

        var set = NeonFontSet.TryLoad(
            resources.Object, logger.Object, new[] { NeonFace.Marker37 }, "loading screen");

        Assert.Null(set);
        Assert.Equal(4, fonts.Count);
        Assert.All(fonts, font => font.Verify(f => f.RemoveReference(), Times.Once));
        var line = Assert.Single(log);
        Assert.Contains("loading screen", line);
        Assert.Contains("NotoSerifJP-24", line);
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
        // Oxanium is for digits, and Tomorrow holds nothing else.
        var glyph = font.GetGlyphs()[spec.Family is "Oxanium" or "Tomorrow" ? '0' : 'H'];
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

    [Theory]
    [InlineData(NeonAlignCase.Left, 1.5f)]
    [InlineData(NeonAlignCase.Center, 1.5f)]
    [InlineData(NeonAlignCase.Right, 1.5f)]
    [InlineData(NeonAlignCase.Left, -1f)]
    [InlineData(NeonAlignCase.Center, -1f)]
    [InlineData(NeonAlignCase.Right, -1f)]
    public void TopLeft_SpacedLabel_ShouldAlignByTheSpacedWidth(int alignCase, float spacing)
    {
        var label = Fonts().Label(NeonFace.Black17, "EXTREME")!.Value;
        var anchor = new Vector2(400f, 300f);
        var align = (NeonAlign)alignCase;
        float width = label.Width(spacing);
        float share = align == NeonAlign.Center ? 0.5f : align == NeonAlign.Right ? 1f : 0f;

        Assert.NotEqual(label.Size.X, width);
        Assert.Equal(label.Size.X + spacing * ("EXTREME".Length - 1), width, 3);

        var topLeft = label.TopLeft(anchor, align, spacing);

        Assert.Equal(400f - width * share, topLeft.X, 3);
        Assert.Equal(label.TopLeft(anchor, align).Y, topLeft.Y, 3);
    }

    [Fact]
    public void Label_WithScale_ShouldScaleGlyphsTheLineBoxAndTheCapDrop()
    {
        var title = Fonts(new[] { NeonFace.Marker62 })
            .Label(NeonFace.Marker62, "Solar Veil", 0, 0f, 0.5f)!.Value;
        var name = Fonts(new[] { NeonFace.Black17 })
            .Label(NeonFace.Black17, "EXTREME", 0, 0f, 0.9f)!.Value;

        Assert.Equal(new Vector2(0.5f, 0.5f), title.Run.Scale);
        Assert.Equal(210.5f, title.Size.X, 3);
        Assert.Equal(59.5f, title.Size.Y, 3);
        Assert.Equal(-1.25f, title.Drop, 3);
        Assert.Equal(new Vector2(0.9f, 0.9f), name.Run.Scale);
        Assert.Equal(99f, name.Size.X, 3);
        Assert.Equal(31.5f, name.Size.Y, 3);
        Assert.Equal(0f, name.Drop, 3);
    }

    [Theory]
    [InlineData(1.5f, 1f)]
    [InlineData(-1f, 1f)]
    [InlineData(1.5f, 0.6f)]
    [InlineData(-1f, 0.6f)]
    public void Write_WithSuccessfulDraw_ShouldApplyTheScaledSpacingAndRestoreTheFaceAfterwards(
        float spacing, float horizontalScale)
    {
        var face = FreshFace();
        float own = face.Spacing;
        float? during = null;
        var font = new Mock<IFont>();
        font.SetupGet(f => f.SpriteFont).Returns(face);
        font.Setup(f => f.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Callback(() => during = face.Spacing);
        var label = new NeonLabel(
            new NeonRun(font.Object, "Narrow Title", new Vector2(horizontalScale, 1f)),
            new Vector2(120f * horizontalScale, 20f), 0f);

        NeonCanvas.Write(null!, label, Vector2.Zero, Color.White, 0f, Vector2.Zero, spacing);

        Assert.NotNull(during);
        Assert.Equal(own + spacing / horizontalScale, during!.Value, 4);
        Assert.Equal(own, face.Spacing);
    }

    [Theory]
    [InlineData(1.5f, 1f)]
    [InlineData(-1f, 1f)]
    [InlineData(1.5f, 0.6f)]
    [InlineData(-1f, 0.6f)]
    public void SlantedText_WithSuccessfulDraw_ShouldApplyTheScaledSpacingAndRestoreTheFaceAfterwards(
        float spacing, float horizontalScale)
    {
        var face = FreshFace();
        float own = face.Spacing;
        float? during = null;
        var font = new Mock<IFont>();
        font.SetupGet(f => f.SpriteFont).Returns(face);
        font.Setup(f => f.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Callback(() => during = face.Spacing);
        var label = new NeonLabel(
            new NeonRun(font.Object, "Narrow Title", new Vector2(horizontalScale, 1f)),
            new Vector2(120f * horizontalScale, 20f), 0f);
        var canvas = new NeonCanvas(null!);
        canvas.Start(null!);
        // The slanted pass is already open for this headless draw, so Pass(true) returns
        // the (unused) batch without asking a device to Begin.
        typeof(NeonCanvas).GetField("_open", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(canvas, true);
        typeof(NeonCanvas).GetField("_slanted", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(canvas, true);

        canvas.SlantedText(label, new Vector2(100f, 50f), Color.White, NeonAlign.Right, spacing);

        Assert.NotNull(during);
        Assert.Equal(own + spacing / horizontalScale, during!.Value, 4);
        Assert.Equal(own, face.Spacing);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void HasBakedSizes_ShouldRefuseAFaceTheSkinBakedAtAnotherSize(int extra, bool expected)
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
            {
                var font = new Mock<IFont>();
                font.SetupGet(f => f.Size).Returns(family == "Oxanium" ? size + extra : size);
                return font.Object;
            });
        var fonts = NeonFontSet.TryLoad(
            resources.Object, null, new[] { NeonFace.Marker37, NeonFace.Oxanium18 }, "results screen")!;
        var log = new List<string>();
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call => log.Add(call.Arguments[2]!.ToString()!)));

        Assert.Equal(expected, fonts.HasBakedSizes(logger.Object, "results screen"));

        Assert.Equal(
            expected ? Array.Empty<string>() : new[]
            {
                "CX Neon results screen unavailable: font Oxanium-18 loaded at 19"
            },
            log);
    }

    private static SpriteFont FreshFace() => SpriteFontXnb.ReadSpriteFont(
        Path.Combine(AppContext.BaseDirectory, "Content", Asset("Kanit-Medium", 13) + ".xnb"));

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
