using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;

namespace DTXMania.Test.Stage.Neon;

/// <summary>
/// Neon song select text rules (HPA-1107), checked on the real baked fonts
/// (glyph tables only, no graphics device).
/// </summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public class NeonTextTests
{
    private static readonly ConcurrentDictionary<string, SpriteFont> Baked = new();

    private static SpriteFont Load(string asset) => Baked.GetOrAdd(asset, name =>
        SpriteFontXnb.ReadSpriteFont(Path.Combine(AppContext.BaseDirectory, "Content", name + ".xnb")));

    private static ManagedFont Font(string asset, int pointSize) => new(Load(asset), asset, pointSize);

    private static IFont?[] Gothic() => new IFont?[]
    {
        Font("BIZUDPGothic", 14), Font("BIZUDPGothic-24", 24), Font("BIZUDPGothic-48", 48)
    };

    private static IFont RowTitle() => Font("Kanit-Bold-18", 18);

    [Fact]
    public void Fit_CoveredTitle_ShouldUseTheRoleFaceUnscaled()
    {
        var role = RowTitle();

        var run = NeonText.Fit("Tidal Lock", role, 18, Gothic())!.Value;

        Assert.Same(role, run.Font);
        Assert.Equal("Tidal Lock", run.Text);
        Assert.Equal(Vector2.One, run.Scale);
        Assert.Equal(role.MeasureString("Tidal Lock"), run.Size);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(200)]
    public void Fit_LetterSpacedText_ShouldFillItsRoomWhateverItsLength(int length)
    {
        const int room = 301;
        const float spacing = 1.5f;
        var font = Font("Kanit-Medium-13", 13);

        var run = NeonText.Fit(
            string.Concat(Enumerable.Repeat("ensemble ", 30))[..length], font, 13, Gothic(), room, spacing)!.Value;

        float drawn = run.Size.X + spacing * (run.Text.Length - 1);
        Assert.InRange(drawn, room - 15f, room + 0.5f);
    }

    [Fact]
    public void Fit_LetterSpacedTextThatFits_ShouldBeLeftAlone()
    {
        var run = NeonText.Fit("Tidal Lock", RowTitle(), 18, Gothic(), 301, 1.5f)!.Value;

        Assert.Equal("Tidal Lock", run.Text);
        Assert.Equal(Vector2.One, run.Scale);
    }

    [Theory]
    [InlineData("蒼穹への翔歌")]          // Japanese
    [InlineData("Tidal Lock 潮")]         // mixed
    [InlineData("Ponchi♪ ☆")]             // symbols
    [InlineData("新世界のα")]
    public void Fit_TitleTheRoleFaceCannotCover_ShouldDrawItWholeInTheGothic(string title)
    {
        var gothic = Gothic();

        var run = NeonText.Fit(title, RowTitle(), 18, gothic)!.Value;

        Assert.Same(gothic[1], run.Font);
        Assert.Equal(title, run.Text);
        Assert.Equal(new Vector2(18f / 24f), run.Scale);
    }

    [Theory]
    [InlineData(11, 14)]
    [InlineData(14, 14)]
    [InlineData(15, 24)]
    [InlineData(23, 24)]
    [InlineData(37, 48)]
    [InlineData(47, 48)]
    public void Fit_Fallback_ShouldScaleTheNextLargerGothicToTheRoleSize(int roleSize, int gothicSize)
    {
        var run = NeonText.Fit("星空", RowTitle(), roleSize, Gothic())!.Value;

        Assert.Equal(gothicSize, run.Font.Size);
        Assert.Equal(roleSize, run.Font.Size * run.Scale.Y, 3);
        Assert.Equal(run.Scale.Y, run.Scale.X);
    }

    [Fact]
    public void Fit_OnlySmallerGothicsLoaded_ShouldScaleUpTheLargestOne()
    {
        var gothic = new IFont?[] { Font("BIZUDPGothic", 14), Font("BIZUDPGothic-24", 24), null };

        var run = NeonText.Fit("星空", RowTitle(), 37, gothic)!.Value;

        Assert.Same(gothic[1], run.Font);
        Assert.Equal(new Vector2(37f / 24f), run.Scale);
    }

    [Fact]
    public void Fit_TextNoWiderThanTheLimit_ShouldNotBeNarrowed()
    {
        var width = RowTitle().MeasureString("Violet Hour").X;

        var run = NeonText.Fit("Violet Hour", RowTitle(), 18, Gothic(), (int)MathF.Ceiling(width))!.Value;

        Assert.Equal(Vector2.One, run.Scale);
        Assert.Equal("Violet Hour", run.Text);
    }

    [Fact]
    public void Fit_TextWiderThanTheLimit_ShouldNarrowItHorizontallyOnly()
    {
        var limit = (int)(RowTitle().MeasureString("Paper Lanterns").X * 0.8f);

        var run = NeonText.Fit("Paper Lanterns", RowTitle(), 18, Gothic(), limit)!.Value;

        Assert.Equal("Paper Lanterns", run.Text);
        Assert.Equal(1f, run.Scale.Y);
        Assert.InRange(run.Scale.X, 0.6f, 0.99f);
        Assert.Equal(limit, run.Size.X, 2);
    }

    [Fact]
    public void Fit_TextAtTheNarrowingLimit_ShouldStayWhole()
    {
        var limit = (int)MathF.Ceiling(RowTitle().MeasureString("Paper Lanterns").X * 0.6f);

        var run = NeonText.Fit("Paper Lanterns", RowTitle(), 18, Gothic(), limit)!.Value;

        Assert.Equal("Paper Lanterns", run.Text);
        Assert.True(run.Size.X <= limit + 0.01f);
    }

    [Theory]
    [InlineData("A very long song title that cannot possibly fit in the row")]
    [InlineData("とても長い曲名で一行には収まらないものをここに書く")]
    public void Fit_TextBeyondTheNarrowingLimit_ShouldCutItAtSixtyPercent(string title)
    {
        const int limit = 150;

        var run = NeonText.Fit(title, RowTitle(), 18, Gothic(), limit)!.Value;

        Assert.EndsWith("...", run.Text);
        Assert.StartsWith(run.Text[..^3], title);
        Assert.Equal(0.6f * run.Scale.Y, run.Scale.X, 4);
        Assert.InRange(run.Size.X, limit * 0.85f, limit);
    }

    [Theory]
    [InlineData(0, 1.5f)]  // Left
    [InlineData(2, 1.5f)]  // Right
    [InlineData(0, -1f)]
    [InlineData(2, -1f)]
    public void SlantedTopLeft_ShouldAlignLeftAndRightByTheSpacedWidth(int alignCase, float spacing)
    {
        var role = RowTitle();
        var label = new NeonLabel(
            new NeonRun(role, "Tidal Lock", Vector2.One), role.MeasureString("Tidal Lock"), 0f);
        var anchor = new Vector2(640f, 200f);
        var align = (NeonAlign)alignCase;
        float width = label.Width(spacing);
        float lean = MathF.Tan(MathHelper.ToRadians(NeonText.SlantDegrees));

        var position = NeonText.SlantedTopLeft(label, anchor, align, spacing);

        Assert.NotEqual(label.Size.X, width);
        // The slant pass pulls the draw position left by lean * y; SlantedTopLeft adds
        // the anchor row's shift back, so the middle row lands on the spaced text edge.
        Assert.Equal(
            anchor.X - width * (align == NeonAlign.Right ? 1f : 0f),
            position.X - lean * anchor.Y, 3);
        Assert.Equal(label.TopLeft(anchor, align, spacing).Y, position.Y, 3);
    }

    [Theory]
    [InlineData('A', 'a')]
    [InlineData('a', 'A')]
    public void InkBounds_DefaultCharacterResolvedThroughItsOppositeCase_ShouldIncludeThatGlyphsInk(
        char defaultCharacter, char bakedCharacter)
    {
        var spriteFont = new SpriteFont(
            null!,
            new List<Rectangle> { new(2, 3, 4, 5) },
            new List<Rectangle> { new(1, 2, 4, 5) },
            new List<char> { bakedCharacter },
            lineSpacing: 16,
            spacing: 0.5f,
            kerning: new List<Vector3> { new(1f, 6f, 2f) },
            defaultCharacter: defaultCharacter);
        Assert.Equal(defaultCharacter, spriteFont.DefaultCharacter);
        Assert.False(spriteFont.GetGlyphs().ContainsKey(defaultCharacter));
        var font = new Mock<IFont>();
        font.SetupGet(f => f.SpriteFont).Returns(spriteFont);
        const string text = "?"; // missing from the font: MonoGame draws the default glyph
        var label = new NeonLabel(
            new NeonRun(font.Object, text, Vector2.One), spriteFont.MeasureString(text), 0f);

        var ink = NeonText.InkBounds(label);

        Assert.Equal(new NeonInkBounds(2f, 2f, 6f, 7f), ink);
        Assert.NotEqual(new NeonInkBounds(0f, 0f, label.Size.X, label.Size.Y), ink);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(360f)]
    [InlineData(700f)]
    public void SlantedPosition_ShouldLeanTheTextAroundItsOwnMiddle(float y)
    {
        var target = new Vector2(640f, y);
        const float height = 30f;

        var position = NeonText.SlantedPosition(target, height);

        var middle = Vector2.Transform(position + new Vector2(0f, height / 2f), NeonText.SlantMatrix);
        Assert.Equal(target.X, middle.X, 2);
        Assert.Equal(target.Y + height / 2f, middle.Y, 2);

        var top = Vector2.Transform(position, NeonText.SlantMatrix);
        var bottom = Vector2.Transform(position + new Vector2(0f, height), NeonText.SlantMatrix);
        var lean = height / 2f * MathF.Tan(MathHelper.ToRadians(NeonText.SlantDegrees));
        Assert.Equal(target.X + lean, top.X, 2);
        Assert.Equal(target.X - lean, bottom.X, 2);
    }

    [Fact]
    public void Fit_RoleFontThatFailedToLoad_ShouldUseTheGothic()
    {
        var gothic = Gothic();

        var run = NeonText.Fit("Tidal Lock", null, 18, gothic)!.Value;

        Assert.Same(gothic[1], run.Font);
        Assert.Equal(new Vector2(18f / 24f), run.Scale);
    }

    [Fact]
    public void Fit_NoGothicLoaded_ShouldDrawWithTheRoleFaceIfThereIsOne()
    {
        var role = RowTitle();
        var none = new IFont?[] { null, null, null };

        Assert.Same(role, NeonText.Fit("星空", role, 18, none)!.Value.Font);
        Assert.Null(NeonText.Fit("星空", null, 18, none));
    }

    [Theory]
    [InlineData("Kanit-Bold-18", "Kanit-Bold-15")] // a smaller bake of the face takes over
    [InlineData("Kanit-Bold-", "BIZUDPGothic-24")] // the whole face is gone
    public void Fit_MissingFontAsset_ShouldFallBackInsteadOfThrowing(string missingPrefix, string drawnAsset)
    {
        var state = ManagedFont.CaptureFontFactoryStateForTesting();
        try
        {
            ManagedFont.ResetFontFactoryForTesting();
            ManagedFont.InitializeFontFactory(new MissingAssetContentManager(missingPrefix));
            using var role = ManagedFont.CreateFont((GraphicsDevice)null!, "Kanit-Bold", 18);
            var gothic = new IFont?[] { Font("BIZUDPGothic-24", 24) };

            var run = NeonText.Fit("Tidal Lock", role, 18, gothic)!.Value;

            Assert.Equal(drawnAsset, ((ManagedFont)run.Font).LoadedAssetName ?? run.Font.SourcePath);
            Assert.Equal(18f, run.Font.Size * run.Scale.Y, 3);
        }
        finally
        {
            ManagedFont.RestoreFontFactoryStateForTesting(
                state.ContentManager, state.DefaultFont, state.LoadedFonts);
        }
    }

    /// <summary>The built fonts, minus those whose asset name starts with a prefix.</summary>
    private sealed class MissingAssetContentManager(string missingPrefix)
        : ContentManager(new NoServices())
    {
        public override T Load<T>(string assetName) => assetName.StartsWith(missingPrefix, StringComparison.Ordinal)
            ? throw new ContentLoadException($"{assetName} is missing")
            : (T)(object)NeonTextTests.Load(assetName);
    }

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
