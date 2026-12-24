#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>The loading screen's text rules, checked on the real baked fonts without a device.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class NeonSongTransitionTextTests
{
    private const string LongLatinTitle = "A very long song title that cannot possibly fit in the panel";
    private const string LongJapaneseTitle = "とても長い曲名で一行には収まらないものをここに書く";

    private static readonly ConcurrentDictionary<string, SpriteFont> Baked = new();

    private static SpriteFont Load(string asset) => Baked.GetOrAdd(asset, name =>
        SpriteFontXnb.ReadSpriteFont(Path.Combine(AppContext.BaseDirectory, "Content", name + ".xnb")));

    private static string Asset(string family, int size) =>
        ManagedFont.GetBestSpriteFontAssetName(family, size, FontStyle.Regular).assetName;

    private static NeonFontSet Fonts(IReadOnlyList<NeonFace>? faces = null)
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
                new ManagedFont(Load(Asset(family, size)), family, size));
        return NeonFontSet.TryLoad(
            resources.Object, null,
            faces ?? new[]
            {
                NeonFace.Marker62, NeonFace.Marker37, NeonFace.Medium19,
                NeonFace.Black19, NeonFace.Oxanium26
            },
            "loading screen")!;
    }

    private static (NeonFace Face, NeonLabel Label) FitTitle(NeonFontSet fonts, string title)
    {
        var natural = fonts.Label(NeonFace.Marker62, title)!.Value;
        var face = SongTransitionNeonLayout.Title.Face(natural.Size.X);
        var label = fonts.Label(face, title, SongTransitionNeonLayout.Title.MaxWidth)!.Value;
        return (face, label);
    }

    [Theory]
    [InlineData("Ion")]
    [InlineData("Solar Veil")]
    public void Title_ShortLatin_ShouldUseMarker62InsideThePanel(string title)
    {
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker62, face);
        Assert.Equal(title, label.Run.Text);
        AssertInsideTitlePanel(label);
    }

    [Theory]
    [InlineData("Paper Lanterns")]
    [InlineData("A very long song title")]
    public void Title_MediumLatinThatDoesNotFit62_ShouldStepDownToMarker37Whole(string title)
    {
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker37, face);
        Assert.Equal(title, label.Run.Text);
        AssertInsideTitlePanel(label);
    }

    [Fact]
    public void Title_VeryLongLatin_ShouldUseMarker37AndCutItInsideThePanel()
    {
        var (face, label) = FitTitle(Fonts(), LongLatinTitle);

        Assert.Equal(NeonFace.Marker37, face);
        Assert.EndsWith("...", label.Run.Text);
        Assert.StartsWith(label.Run.Text[..^3], LongLatinTitle);
        AssertInsideTitlePanel(label);
    }

    [Fact]
    public void Title_ShortJapanese_ShouldUseMarker62InsideThePanel()
    {
        const string title = "星空";
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker62, face);
        Assert.Equal(title, label.Run.Text);
        AssertInsideTitlePanel(label);
    }

    [Theory]
    [InlineData("Tidal Lock 潮")]
    [InlineData("とても長い曲名で一行")]
    public void Title_MediumJapaneseThatDoesNotFit62_ShouldStepDownToMarker37Whole(string title)
    {
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker37, face);
        Assert.Equal(title, label.Run.Text);
        AssertInsideTitlePanel(label);
    }

    [Fact]
    public void Title_VeryLongJapanese_ShouldUseMarker37AndCutItInsideThePanel()
    {
        var (face, label) = FitTitle(Fonts(), LongJapaneseTitle);

        Assert.Equal(NeonFace.Marker37, face);
        Assert.EndsWith("...", label.Run.Text);
        Assert.StartsWith(label.Run.Text[..^3], LongJapaneseTitle);
        AssertInsideTitlePanel(label);
    }

    [Theory]
    [InlineData("Signal Coast")]
    [InlineData(LongLatinTitle)]
    [InlineData(LongJapaneseTitle)]
    public void Artist_ShouldFitThePanelWithItsLetterSpacing(string artist)
    {
        var fonts = Fonts();
        var label = fonts.Label(
            NeonFace.Medium19, artist, SongTransitionNeonLayout.Artist.MaxWidth,
            SongTransitionNeonLayout.Artist.Spacing)!.Value;

        float width = SongTransitionNeonLayout.Content.LabelWidth(
            label, SongTransitionNeonLayout.Artist.Spacing);
        Assert.True(width <= SongTransitionNeonLayout.Artist.MaxWidth + 0.01f);
        var topLeft = label.TopLeft(SongTransitionNeonLayout.Artist.Left);
        Assert.Equal(SongTransitionNeonLayout.Artist.Left.X, topLeft.X, 3);
        Assert.True(
            topLeft.X + width <=
            SongTransitionNeonLayout.Artist.Left.X + SongTransitionNeonLayout.Artist.MaxWidth + 0.01f);
        if (label.Run.Text != artist)
            Assert.EndsWith("...", label.Run.Text);
        else
            Assert.Equal(artist, label.Run.Text);
    }

    [Theory]
    [InlineData(LongLatinTitle + " " + LongLatinTitle)]
    [InlineData(LongJapaneseTitle + LongJapaneseTitle)]
    public void Artist_VeryLong_ShouldCutInsideThePanel(string artist)
    {
        var fonts = Fonts();
        var label = fonts.Label(
            NeonFace.Medium19, artist, SongTransitionNeonLayout.Artist.MaxWidth,
            SongTransitionNeonLayout.Artist.Spacing)!.Value;

        float width = SongTransitionNeonLayout.Content.LabelWidth(
            label, SongTransitionNeonLayout.Artist.Spacing);
        Assert.EndsWith("...", label.Run.Text);
        Assert.True(width <= SongTransitionNeonLayout.Artist.MaxWidth + 0.01f);
    }

    [Fact]
    public void Badge_LongNameNextToLevel360_ShouldCutTheNameAndKeepTheWholeLevelInsideThePanel()
    {
        var fonts = Fonts();
        var level = fonts.Label(NeonFace.Oxanium26, "3.60")!.Value;
        Assert.Equal("3.60", level.Run.Text);
        float levelWidth = SongTransitionNeonLayout.Content.LabelWidth(
            level, SongTransitionNeonLayout.Badge.LevelSpacing);
        Assert.True(levelWidth > 0f);

        var longName = "EXTREMELY LONG DIFFICULTY NAME " + new string('X', 60);
        int maxName = SongTransitionNeonLayout.Badge.NameMaxWidth(levelWidth);
        var name = fonts.Label(
            NeonFace.Black19, longName, maxName, SongTransitionNeonLayout.Badge.NameSpacing)!.Value;
        float nameWidth = SongTransitionNeonLayout.Content.LabelWidth(
            name, SongTransitionNeonLayout.Badge.NameSpacing);

        Assert.EndsWith("...", name.Run.Text);
        Assert.True(nameWidth <= maxName + 0.01f);
        var box = SongTransitionNeonLayout.Badge.Bounds(nameWidth, levelWidth);
        Assert.Equal(new Point(625, 162), box.Location);
        Assert.Equal(42, box.Height);
        Assert.True(
            box.Right <=
            SongTransitionNeonLayout.Content.PanelLeft + SongTransitionNeonLayout.Content.PanelWidth);

        var nameLeft = SongTransitionNeonLayout.Badge.NameLeft(box);
        var levelRight = SongTransitionNeonLayout.Badge.LevelRight(box);
        Assert.Equal(625f + 1f + 19f, nameLeft.X, 3);
        Assert.Equal(box.Right - 1f - 19f, levelRight.X, 3);
        Assert.True(levelRight.X - levelWidth >= nameLeft.X + nameWidth);
        Assert.InRange((levelRight.X - levelWidth) - (nameLeft.X + nameWidth), 21f, 23f);
    }

    private static void AssertInsideTitlePanel(NeonLabel label)
    {
        var topLeft = label.TopLeft(SongTransitionNeonLayout.Title.Left);
        Assert.Equal(SongTransitionNeonLayout.Title.Left.X, topLeft.X, 3);
        Assert.True(
            topLeft.X + label.Size.X <=
            SongTransitionNeonLayout.Title.Left.X + SongTransitionNeonLayout.Title.MaxWidth + 0.01f);
    }
}
