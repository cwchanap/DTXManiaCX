#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongTransition;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Neon;

/// <summary>The loading screen's text rules, checked on the real baked fonts without a device.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class NeonSongTransitionTextTests
{
    private const string LongLatinTitle = "A very long song title that cannot possibly fit in the panel";
    private const string LongJapaneseTitle = "とても長い曲名で一行には収まらないものをここに書く";

    // Mockup measurements at 1280x720 (Loading.css/Loading.png, DOM/canvas at 1x):
    // badge box 214x42, badge name "EXTREME" ~100 px, level "7.35" ~52.6 px,
    // facts "176"/"3:42"/"1,186" 46.82/54.57/70.17 px, status "LOADING"/"78%" 106.75/47.62 px.
    private const float MockupBadgeBox = 214f;
    private const float MockupBadgeNameWidth = 100.8f;
    private const float MockupBadgeLevelWidth = 52.6f;
    private static readonly float[] MockupFactWidths = { 46.82f, 54.57f, 70.17f };
    private const float MockupLoadingWidth = 106.75f;
    private const float MockupPercentWidth = 47.62f;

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
                NeonFace.Black17, NeonFace.Oxanium23
            },
            "loading screen")!;
    }

    private static (NeonFace Face, NeonLabel Label) FitTitle(NeonFontSet fonts, string title)
    {
        var (face, label) = SongTransitionNeonLayout.Title.Fit(fonts, title);
        Assert.NotNull(label);
        return (face, label!.Value);
    }

    [Theory]
    [InlineData("Ion")]
    [InlineData("Solar Veil")]
    [InlineData("Éclair")]
    [InlineData("Über")]
    [InlineData("Ångel")]
    [InlineData("Ñandu")]
    [InlineData("À la vie")]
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

    [Fact]
    public void Title_SampleMockup_RealBakedWidthShouldMatchTheMockup()
    {
        const string title = "Solar Veil";
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker62, face);
        Assert.Equal(title, label.Run.Text);
        Assert.Equal(421f * SongTransitionNeonLayout.Title.LargeFaceHorizontalScale, label.Size.X, 2);
        Assert.InRange(label.Size.X, 418.76f - 3f, 418.76f + 3f);
        Assert.Equal(423f, SongTransitionNeonLayout.Title.LayoutWidth(face, label), 2);
    }

    [Fact]
    public void Title_SolarVeil_MockupInkAndSwooshShouldStayWithinThreePixelsAndClear()
    {
        var (face, label) = FitTitle(Fonts(), "Solar Veil");
        var ink = SongTransitionNeonLayout.Title.RotatedInkExtent(label);
        var placement = SongTransitionNeonLayout.Title.Swoosh(label);

        Assert.Equal(NeonFace.Marker62, face);
        // Mockup/HTML title glyph ink [626,253,1043,331] at 1280x720.
        Assert.InRange(ink.Left, 626f - 3f, 626f + 3f);
        Assert.InRange(ink.Top, 253f - 3f, 253f + 3f);
        Assert.InRange(ink.Right, 1043f - 3f, 1043f + 3f);
        Assert.InRange(ink.Bottom, 331f - 3f, 331f + 3f);
        // Mockup/HTML swoosh placement at 1280x720: base Y, right end near 1049 and bottom 345.
        Assert.Equal(new Rectangle(632, 318, 441, 26), placement.Bounds);
        Assert.Equal(-1.4f, placement.RotationDegrees);
        Assert.False(SongTransitionNeonLayout.Title.SwooshOverlapsInk(label, placement));
        Assert.InRange(placement.Bounds.Bottom, 345 - 3, 345 + 3);
    }

    [Theory]
    [InlineData("[Live]")]
    [InlineData("夜空")]
    [InlineData("星空")]
    public void Title_ShortJapaneseAndBracketed_ShouldKeepSwooshClearOfRealGlyphInk(string title)
    {
        var (_, label) = FitTitle(Fonts(), title);
        var ink = SongTransitionNeonLayout.Title.RotatedInkExtent(label);
        var placement = SongTransitionNeonLayout.Title.Swoosh(label);

        AssertInsideTitlePanel(label);
        Assert.InRange(ink.Left, SongTransitionNeonLayout.Content.PanelLeft - 0.01f, 1180f);
        Assert.False(
            SongTransitionNeonLayout.Title.SwooshOverlapsInk(label, placement),
            $"{title}: swoosh {placement.Bounds} must not overlap rotated glyph ink {ink}");
        Assert.True(placement.Bounds.Y >= (int)SongTransitionNeonLayout.Title.SwooshY);
        Assert.InRange(placement.Bounds.Left, 625, 1180);
        Assert.True(placement.Bounds.Right <= 1180);
    }

    [Theory]
    [InlineData("Solar Veil")]
    [InlineData("Very Long Song Title That Steps Down To Marker37 ]")]
    [InlineData("Violet Hour ]")]
    [InlineData("Violet Hour}")]
    public void Title_FittedTitles_ShouldKeepRotatedInkInsidePanelAndSwooshClear(string title)
    {
        var (_, label) = FitTitle(Fonts(), title);
        var ink = SongTransitionNeonLayout.Title.RotatedInkExtent(label);
        var extent = SongTransitionNeonLayout.Title.RotatedExtent(label);
        var placement = SongTransitionNeonLayout.Title.Swoosh(label);

        Assert.InRange(ink.Left, SongTransitionNeonLayout.Content.PanelLeft - 0.01f, 1180f);
        Assert.True(extent.Right <= 1180.01f, $"{title}: rotated extent right {extent.Right}");
        Assert.True(extent.Top >= -0.01f);
        Assert.True(extent.Bottom <= SongTransitionNeonLayout.Screen.Height + 0.01f);
        Assert.True(SongTransitionNeonLayout.Title.FitsPanel(label));
        Assert.False(
            SongTransitionNeonLayout.Title.SwooshOverlapsInk(label, placement),
            $"{title}: swoosh {placement.Bounds} overlaps glyph ink {ink}");
        Assert.True(placement.Bounds.Right <= 1180);
    }

    [Theory]
    [InlineData("Violet Hour ]")]
    [InlineData("Violet Hour }")]
    public void Title_NaturalWidthBelowMaxWithOverhangingGlyph_ShouldStepDownToMarker37InsidePanel(string title)
    {
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker37, face);
        Assert.Equal(title, label.Run.Text);
        AssertRotatedInkInsidePanel(label);
        AssertInsideTitlePanel(label);
    }

    [Fact]
    public void Title_Marker37AdvanceAtMaxWithOverhangingGlyph_ShouldNarrowToKeepRotatedInkInsidePanel()
    {
        const string title = "A very long song title]";
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker37, face);
        Assert.Equal(title, label.Run.Text);
        Assert.True(label.Run.Scale.X < label.Run.Scale.Y);
        Assert.True(label.Size.X < SongTransitionNeonLayout.Title.MaxWidth);
        AssertRotatedInkInsidePanel(label);
        AssertInsideTitlePanel(label);
    }

    [Theory]
    [InlineData("Violet Hour]")]
    [InlineData("Violet Hour}")]
    [InlineData("Violet Hour ]")]
    [InlineData("Violet Hour }")]
    public void Title_OverhangingGlyph_ShouldSizeTheGradientTargetAndKeepRotatedInkInsidePanel(string title)
    {
        var (face, label) = FitTitle(Fonts(), title);
        var expectedInk = GlyphInk(label);
        var ink = NeonText.InkBounds(label);

        Assert.Equal(expectedInk.Left, ink.Left, 3);
        Assert.Equal(expectedInk.Top, ink.Top, 3);
        Assert.Equal(expectedInk.Right, ink.Right, 3);
        Assert.Equal(expectedInk.Bottom, ink.Bottom, 3);
        Assert.True(ink.Right > label.Size.X);

        var topLeft = label.TopLeft(SongTransitionNeonLayout.Title.Left);
        var target = NeonGradientText.MeasureTarget(new[] { (label, topLeft) }, includeGlyphInk: true);
        float targetRight = target.Position.X + target.Size.X;
        float targetBottom = target.Position.Y + target.Size.Y;
        float boxOnlyRight = MathF.Ceiling(topLeft.X + label.Size.X) + 2f;

        Assert.True(target.Position.X <= topLeft.X + ink.Left);
        Assert.True(target.Position.Y <= topLeft.Y + ink.Top);
        Assert.True(targetRight >= MathF.Ceiling(topLeft.X + ink.Right) + 2f);
        Assert.True(targetBottom >= MathF.Ceiling(topLeft.Y + MathF.Max(label.Size.Y, ink.Bottom)) + 2f);
        Assert.True(targetRight > boxOnlyRight);
        Assert.True(face == NeonFace.Marker62 || face == NeonFace.Marker37);
        AssertRotatedInkInsidePanel(label);
        AssertInsideTitlePanel(label);
    }

    [Fact]
    public void Title_VeryLongTitleEndingInOverhangingGlyph_ShouldCutAndKeepInkInsidePanel()
    {
        const string title = "A very long song title that still ends in ]";
        var (face, label) = FitTitle(Fonts(), title);

        Assert.Equal(NeonFace.Marker37, face);
        Assert.EndsWith("...", label.Run.Text);
        AssertRotatedInkInsidePanel(label);
        AssertInsideTitlePanel(label);
    }

    [Fact]
    public void Title_MultilineDirectoryName_ShouldFitAsOneLineInsideThePanel()
    {
        // A DTX with no #TITLE inherits its directory name (SongLibraryScanner), which can
        // contain line breaks and tabs; every form must collapse to one line inside the panel.
        const string shortName = "Neon\nFolder\r\nMusic\tStage";
        const string longName =
            "A\nfolder\r\nwhose\tname\nhas many\r\nlines and a very long directory name " +
            "that cannot fit on one line in the title panel";
        foreach (var (directoryName, expected, cut) in new[]
                 {
                     (shortName, "Neon Folder Music Stage", false),
                     (longName,
                         "A folder whose name has many lines and a very long directory name " +
                         "that cannot fit on one line in the title panel",
                         true)
                 })
        {
            var chart = new SongChart
            {
                FilePath = "untitled.dtx",
                HasDrumChart = true,
                DrumLevel = 100,
                DifficultyLevel = 1,
                DifficultyLabel = "basic"
            };
            var song = new SongEntity
            {
                Title = directoryName,
                Artist = "Artist",
                Charts = new List<SongChart> { chart }
            };
            var node = SongListNode.CreateSongNode(song, chart, hydratePersistedScores: false);
            node.ExistingCharts = new[] { chart };

            var content = NeonSongTransitionContent.Create(node, 0, 100, 0);
            Assert.Equal(directoryName, content.Title);

            var (_, label) = FitTitle(Fonts(), content.Title);
            string shown = label.Run.Text;
            Assert.DoesNotContain('\n', shown);
            Assert.DoesNotContain('\r', shown);
            Assert.DoesNotContain('\t', shown);
            Assert.DoesNotContain("  ", shown);
            if (cut)
            {
                Assert.EndsWith("...", shown);
                Assert.StartsWith(shown[..^3], expected);
            }
            else
            {
                Assert.Equal(expected, shown);
            }
            Assert.True(SongTransitionNeonLayout.Title.FitsPanel(label));
            AssertInsideTitlePanel(label);
        }
    }

    [Theory]
    [InlineData(2, "Solar Veil")]      // NeonFace.Marker62
    [InlineData(1, "Solar Veil")]      // NeonFace.Marker37
    [InlineData(1, "Paper Lanterns")]  // NeonFace.Marker37
    public void GradientText_MeasureTarget_NormalTitleShouldKeepTheBoxSize(int faceValue, string title)
    {
        var label = Fonts().Label(
            (NeonFace)faceValue, title, SongTransitionNeonLayout.Title.MaxWidth)!.Value;
        var topLeft = label.TopLeft(SongTransitionNeonLayout.Title.Left);
        var target = NeonGradientText.MeasureTarget(new[] { (label, topLeft) }, includeGlyphInk: true);
        var expectedPosition = new Vector2(MathF.Floor(topLeft.X) - 2f, MathF.Floor(topLeft.Y) - 2f);
        var expectedSize = new Point(
            (int)MathF.Ceiling(topLeft.X + label.Size.X - expectedPosition.X) + 2,
            (int)MathF.Ceiling(topLeft.Y + label.Size.Y - expectedPosition.Y) + 2);

        Assert.Equal(expectedPosition, target.Position);
        Assert.Equal(expectedSize, target.Size);
    }

    [Theory]
    [InlineData("E2E Neon Box")]
    [InlineData("Violet Hour]")]
    public void GradientText_BoxOnlyMeasureTarget_ShouldRestoreTheOldBoxSizingAndDifferFromInkAware(string title)
    {
        var label = Fonts().Label(
            NeonFace.Marker37, title, SongSelectionNeonLayout.Featured.PlainTitleMaxWidth)!.Value;
        var topLeft = label.TopLeft(SongSelectionNeonLayout.Featured.TitleLeft);
        var parts = new[] { (label, topLeft) };
        var boxOnly = NeonGradientText.MeasureTarget(parts, includeGlyphInk: false);
        var inkAware = NeonGradientText.MeasureTarget(parts, includeGlyphInk: true);
        var expectedPosition = new Vector2(MathF.Floor(topLeft.X) - 2f, MathF.Floor(topLeft.Y) - 2f);
        var expectedSize = new Point(
            (int)MathF.Ceiling(topLeft.X + label.Size.X - expectedPosition.X) + 2,
            (int)MathF.Ceiling(topLeft.Y + label.Size.Y - expectedPosition.Y) + 2);

        Assert.Equal(expectedPosition, boxOnly.Position);
        Assert.Equal(expectedSize, boxOnly.Size);
        Assert.True(
            boxOnly != inkAware,
            $"{title}: box-only {boxOnly.Position}/{boxOnly.Size} should differ from ink-aware " +
            $"{inkAware.Position}/{inkAware.Size}");
    }

    [Theory]
    [InlineData("Signal Coast")]
    [InlineData(LongLatinTitle)]
    [InlineData(LongJapaneseTitle)]
    public void Artist_ShouldFitThePanelWithItsLetterSpacing(string artist)
    {
        var fonts = Fonts();
        var label = fonts.Label(
            SongTransitionNeonLayout.Artist.Face, artist, SongTransitionNeonLayout.Artist.MaxWidth,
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
            SongTransitionNeonLayout.Artist.Face, artist, SongTransitionNeonLayout.Artist.MaxWidth,
            SongTransitionNeonLayout.Artist.Spacing)!.Value;

        float width = SongTransitionNeonLayout.Content.LabelWidth(
            label, SongTransitionNeonLayout.Artist.Spacing);
        Assert.EndsWith("...", label.Run.Text);
        Assert.True(width <= SongTransitionNeonLayout.Artist.MaxWidth + 0.01f);
    }

    [Fact]
    public void Artist_SampleMockup_RealBakedWidthShouldMatchTheMockup()
    {
        var label = Fonts().Label(
            SongTransitionNeonLayout.Artist.Face, "Signal Coast", SongTransitionNeonLayout.Artist.MaxWidth,
            SongTransitionNeonLayout.Artist.Spacing)!.Value;
        float width = SongTransitionNeonLayout.Content.LabelWidth(
            label, SongTransitionNeonLayout.Artist.Spacing);

        Assert.Equal("Signal Coast", label.Run.Text);
        Assert.Equal(156.3f, width, 2);
        // Mockup: Kanit Medium 25 px, letter-spacing 1.3 px -> 154.78 px.
        Assert.InRange(width, 154.78f - 2f, 154.78f + 2f);
    }

    [Fact]
    public void Badge_SampleMockup_RealBakedFacesShouldMatchTheMockupBoxSizing()
    {
        var fonts = Fonts();
        var level = fonts.Label(
            SongTransitionNeonLayout.Badge.LevelFace, "7.35", 0,
            SongTransitionNeonLayout.Badge.LevelSpacing,
            SongTransitionNeonLayout.Badge.LevelScale)!.Value;
        float levelWidth = SongTransitionNeonLayout.Content.LabelWidth(
            level, SongTransitionNeonLayout.Badge.LevelSpacing);
        var name = fonts.Label(
            SongTransitionNeonLayout.Badge.NameFace, "EXTREME", 0,
            SongTransitionNeonLayout.Badge.NameSpacing,
            SongTransitionNeonLayout.Badge.NameScale)!.Value;
        float nameWidth = SongTransitionNeonLayout.Content.LabelWidth(
            name, SongTransitionNeonLayout.Badge.NameSpacing);
        var box = SongTransitionNeonLayout.Badge.Bounds(nameWidth, levelWidth);

        Assert.Equal("EXTREME", name.Run.Text);
        Assert.Equal("7.35", level.Run.Text);
        Assert.InRange(nameWidth, MockupBadgeNameWidth - 2.5f, MockupBadgeNameWidth + 1.5f);
        Assert.InRange(levelWidth, MockupBadgeLevelWidth - 1.5f, MockupBadgeLevelWidth + 1.5f);
        Assert.Equal(MockupBadgeBox, box.Width);
        Assert.Equal(new Rectangle(625, 162, 214, 42), box);

        // The name is left-aligned and the level right-aligned at their anchors using the
        // spaced widths measured above.
        var nameLeft = SongTransitionNeonLayout.Badge.NameLeft(box);
        var levelRight = SongTransitionNeonLayout.Badge.LevelRight(box);
        var nameTopLeft = name.TopLeft(nameLeft, NeonAlign.Left, SongTransitionNeonLayout.Badge.NameSpacing);
        var levelTopLeft = level.TopLeft(levelRight, NeonAlign.Right, SongTransitionNeonLayout.Badge.LevelSpacing);
        Assert.Equal(nameLeft.X, nameTopLeft.X, 3);
        Assert.Equal(nameLeft.X + nameWidth, nameTopLeft.X + name.Width(SongTransitionNeonLayout.Badge.NameSpacing), 3);
        Assert.Equal(levelRight.X, levelTopLeft.X + level.Width(SongTransitionNeonLayout.Badge.LevelSpacing), 3);
        Assert.Equal(levelRight.X - levelWidth, levelTopLeft.X, 3);
        Assert.True(nameTopLeft.X + nameWidth < levelTopLeft.X);
        Assert.InRange(levelTopLeft.X - (nameTopLeft.X + nameWidth), 21f, 23f);

        // The slanted pass places the same spaced edges on the badge anchors.
        float lean = MathF.Tan(MathHelper.ToRadians(NeonText.SlantDegrees));
        var nameSlanted = NeonText.SlantedTopLeft(
            name, nameLeft, NeonAlign.Left, SongTransitionNeonLayout.Badge.NameSpacing);
        var levelSlanted = NeonText.SlantedTopLeft(
            level, levelRight, NeonAlign.Right, SongTransitionNeonLayout.Badge.LevelSpacing);
        Assert.Equal(nameLeft.X, nameSlanted.X - lean * nameLeft.Y, 3);
        Assert.Equal(
            levelRight.X,
            levelSlanted.X - lean * levelRight.Y + level.Width(SongTransitionNeonLayout.Badge.LevelSpacing),
            3);
    }

    [Fact]
    public void Badge_LongNameNextToLevel360_ShouldCutTheNameAndKeepTheWholeLevelInsideThePanel()
    {
        var fonts = Fonts();
        var level = fonts.Label(
            SongTransitionNeonLayout.Badge.LevelFace, "3.60", 0,
            SongTransitionNeonLayout.Badge.LevelSpacing,
            SongTransitionNeonLayout.Badge.LevelScale)!.Value;
        Assert.Equal("3.60", level.Run.Text);
        float levelWidth = SongTransitionNeonLayout.Content.LabelWidth(
            level, SongTransitionNeonLayout.Badge.LevelSpacing);
        Assert.True(levelWidth > 0f);

        var longName = "EXTREMELY LONG DIFFICULTY NAME " + new string('X', 60);
        int maxName = SongTransitionNeonLayout.Badge.NameMaxWidth(levelWidth);
        var name = fonts.Label(
            SongTransitionNeonLayout.Badge.NameFace, longName, maxName,
            SongTransitionNeonLayout.Badge.NameSpacing,
            SongTransitionNeonLayout.Badge.NameScale)!.Value;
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

    [Fact]
    public void Facts_SampleMockup_RealBakedFacesShouldMatchTheMockupWidthsAndRow()
    {
        var fonts = Fonts();
        var values = SongTransitionNeonLayout.Facts.FitValues(fonts, "176", "3:42", "1,186");
        Assert.Equal(3, values.Count);
        Assert.Equal("176", values[0]!.Value.Run.Text);
        Assert.Equal("3:42", values[1]!.Value.Run.Text);
        Assert.Equal("1,186", values[2]!.Value.Run.Text);
        var widths = values.Select(value => SongTransitionNeonLayout.Content.LabelWidth(value!.Value)).ToArray();

        for (int i = 0; i < widths.Length; i++)
        {
            Assert.InRange(widths[i], MockupFactWidths[i] - 1f, MockupFactWidths[i] + 1f);
        }
        Assert.Equal(46.98f, widths[0], 2);
        Assert.Equal(54.81f, widths[1], 2);
        Assert.Equal(70.47f, widths[2], 2);

        var (titleFace, title) = FitTitle(fonts, "Solar Veil");
        float titleWidth = SongTransitionNeonLayout.Title.LayoutWidth(titleFace, title);
        Assert.Equal(423f, titleWidth, 2);
        float rowMin = SongTransitionNeonLayout.Facts.MinWidth(widths[0], widths[1], widths[2]);
        float contentWidth = SongTransitionNeonLayout.Content.Width(
            titleWidth, badgeWidth: 214f, factsMinWidth: rowMin);
        Assert.Equal(423f, contentWidth, 3);
        var cells = SongTransitionNeonLayout.Facts.Cells(contentWidth, widths[0], widths[1], widths[2]);
        Assert.Equal(new Rectangle(625, 428, 36, 36), cells[0].IconBounds);
        Assert.Equal(new Rectangle(935, 428, 36, 36), cells[2].IconBounds);
        Assert.Equal(977.53f, cells[2].ValueLeft.X, 2);
        Assert.Equal(445f, cells[2].ValueLeft.Y, 2);
        AssertInsidePanel(cells, widths, contentWidth);
    }

    [Fact]
    public void Facts_OversizedValues_ShouldNarrowOrCutEachLabelAndKeepAllThreeCellsInsideThePanel()
    {
        var fonts = Fonts();
        var values = SongTransitionNeonLayout.Facts.FitValues(
            fonts, new string('9', 40), new string('1', 40) + ":59", new string('8', 60));
        var widths = values.Select(value => SongTransitionNeonLayout.Content.LabelWidth(value!.Value)).ToArray();

        Assert.All(widths, width => Assert.InRange(width, 0f, SongTransitionNeonLayout.Facts.ValueMaxWidth + 0.01f));
        Assert.All(values, value => Assert.EndsWith("...", value!.Value.Run.Text));
        Assert.All(values, value => Assert.Equal(0.6f * value!.Value.Run.Scale.Y, value.Value.Run.Scale.X, 4));

        // The same shared narrow rule keeps a value that is over the cap but within 60% whole.
        var narrowed = fonts.Label(
            SongTransitionNeonLayout.Facts.ValueFace, "12,345,678",
            SongTransitionNeonLayout.Facts.ValueMaxWidth, 0f,
            SongTransitionNeonLayout.Facts.ValueScale)!.Value;
        Assert.Equal("12,345,678", narrowed.Run.Text);
        Assert.True(narrowed.Run.Scale.X < narrowed.Run.Scale.Y);
        Assert.Equal(124f, SongTransitionNeonLayout.Content.LabelWidth(narrowed), 2);

        float rowMin = SongTransitionNeonLayout.Facts.MinWidth(widths[0], widths[1], widths[2]);
        Assert.True(rowMin <= SongTransitionNeonLayout.Content.PanelWidth + 0.01f);
        float contentWidth = SongTransitionNeonLayout.Content.Width(
            SongTransitionNeonLayout.Content.PanelWidth, SongTransitionNeonLayout.Content.PanelWidth, rowMin);
        Assert.Equal((float)SongTransitionNeonLayout.Content.PanelWidth, contentWidth, 3);
        var cells = SongTransitionNeonLayout.Facts.Cells(contentWidth, widths[0], widths[1], widths[2]);
        AssertInsidePanel(cells, widths, contentWidth);
    }

    [Fact]
    public void Facts_AcceptedChartExtremes_ShouldFitValuesAndKeepEveryCellInsideThePanel()
    {
        var chart = new SongChart
        {
            FilePath = "maximum.dtx",
            HasDrumChart = true,
            DrumLevel = 100,
            DifficultyLevel = 3,
            DifficultyLabel = "extreme",
            Bpm = double.MaxValue,
            Duration = SongChartHelper.MaxRepresentableDurationSeconds,
            DrumNoteCount = int.MaxValue
        };
        var song = new SongEntity
        {
            Title = "Maximum",
            Artist = "Signal Coast",
            Charts = new List<SongChart> { chart }
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = song.Title,
            DatabaseSong = song,
            DatabaseChart = chart,
            ExistingCharts = new[] { chart }
        };

        var content = NeonSongTransitionContent.Create(node, 0, 100, 0);
        var fonts = Fonts();
        var values = SongTransitionNeonLayout.Facts.FitValues(fonts, content.Bpm, content.Duration, content.Notes);
        var widths = values.Select(value => SongTransitionNeonLayout.Content.LabelWidth(value!.Value)).ToArray();

        Assert.Equal(double.MaxValue.ToString("F0", CultureInfo.InvariantCulture), content.Bpm);
        Assert.Equal(
            SongStatusPanel.FormatDuration(SongChartHelper.MaxRepresentableDurationSeconds),
            content.Duration);
        Assert.StartsWith("256204778:", content.Duration);
        Assert.Equal("2,147,483,647", content.Notes);
        Assert.All(values, value => Assert.NotNull(value));
        Assert.All(widths, width => Assert.InRange(width, 0f, SongTransitionNeonLayout.Facts.ValueMaxWidth + 0.01f));
        Assert.All(values, value => Assert.True(value!.Value.Run.Scale.X < value.Value.Run.Scale.Y));

        float factsMin = SongTransitionNeonLayout.Facts.MinWidth(widths[0], widths[1], widths[2]);
        Assert.True(factsMin <= SongTransitionNeonLayout.Content.PanelWidth + 0.01f);

        // Production title/badge sizing gives the same row width Task 4 hands to Cells.
        var (_, title) = SongTransitionNeonLayout.Title.Fit(fonts, content.Title);
        var level = fonts.Label(
            SongTransitionNeonLayout.Badge.LevelFace, content.Level, 0,
            SongTransitionNeonLayout.Badge.LevelSpacing,
            SongTransitionNeonLayout.Badge.LevelScale)!.Value;
        float levelWidth = SongTransitionNeonLayout.Content.LabelWidth(
            level, SongTransitionNeonLayout.Badge.LevelSpacing);
        var name = fonts.Label(
            SongTransitionNeonLayout.Badge.NameFace, content.DifficultyName,
            SongTransitionNeonLayout.Badge.NameMaxWidth(levelWidth),
            SongTransitionNeonLayout.Badge.NameSpacing,
            SongTransitionNeonLayout.Badge.NameScale)!.Value;
        float nameWidth = SongTransitionNeonLayout.Content.LabelWidth(
            name, SongTransitionNeonLayout.Badge.NameSpacing);
        var box = SongTransitionNeonLayout.Badge.Bounds(nameWidth, levelWidth);
        float contentWidth = SongTransitionNeonLayout.Content.Width(
            title is { } fittedTitle
                ? SongTransitionNeonLayout.Title.LayoutWidth(
                    SongTransitionNeonLayout.Title.Fit(fonts, content.Title).Face, fittedTitle)
                : 0f,
            box.Width, factsMin);
        var cells = SongTransitionNeonLayout.Facts.Cells(contentWidth, widths[0], widths[1], widths[2]);

        Assert.True(contentWidth <= SongTransitionNeonLayout.Content.PanelWidth + 0.01f);
        Assert.Equal(3, cells.Count);
        for (int i = 0; i < widths.Length; i++)
        {
            Assert.InRange(cells[i].IconBounds.Left, 625, 1180);
            Assert.InRange(cells[i].IconBounds.Right, 625, 1180);
            Assert.InRange(cells[i].ValueLeft.X, 625f, 1180f);
            Assert.InRange(cells[i].ValueLeft.X + widths[i], 625f, 1180f + 0.01f);
            if (i > 0)
            {
                float previousRight = cells[i - 1].ValueLeft.X + widths[i - 1];
                Assert.True(cells[i].IconBounds.Left - previousRight >= SongTransitionNeonLayout.Facts.MinGap - 0.5f);
            }
        }
        Assert.Equal(625f + contentWidth, cells[2].ValueLeft.X + widths[2], 3);
    }

    [Fact]
    public void Status_SampleMockup_RealBakedFacesShouldMatchTheMockupText()
    {
        var fonts = Fonts();
        var loading = fonts.Label(
            SongTransitionNeonLayout.Status.Face, "LOADING", 0,
            SongTransitionNeonLayout.Status.Spacing)!.Value;
        var percent = fonts.Label(
            SongTransitionNeonLayout.Status.Face, "78%", 0,
            SongTransitionNeonLayout.Status.Spacing)!.Value;
        float loadingWidth = SongTransitionNeonLayout.Content.LabelWidth(
            loading, SongTransitionNeonLayout.Status.Spacing);
        float percentWidth = SongTransitionNeonLayout.Content.LabelWidth(
            percent, SongTransitionNeonLayout.Status.Spacing);

        Assert.Equal("LOADING", loading.Run.Text);
        Assert.Equal("78%", percent.Run.Text);
        Assert.InRange(loadingWidth, MockupLoadingWidth - 1.5f, MockupLoadingWidth + 1.5f);
        Assert.InRange(percentWidth, MockupPercentWidth - 1.5f, MockupPercentWidth + 1.5f);
        Assert.Equal(107f, loadingWidth, 2);
        Assert.Equal(47f, percentWidth, 2);

        // Black17 bakes 1 px tracking (the mockup's letter-spacing: 1px) and 15 px caps
        // (mockup ink height 15.33 px).
        var glyph = loading.Run.Font.SpriteFont!.GetGlyphs()['L'];
        Assert.InRange(glyph.BoundsInTexture.Height * loading.Run.Scale.Y, 14.5f, 16f);
    }

    private static void AssertInsidePanel(
        IReadOnlyList<NeonFactCell> cells, IReadOnlyList<float> widths, float contentWidth)
    {
        float left = SongTransitionNeonLayout.Content.PanelLeft;
        float right = left + SongTransitionNeonLayout.Content.PanelWidth;
        Assert.Equal(3, cells.Count);
        for (int i = 0; i < cells.Count; i++)
        {
            var icon = cells[i].IconBounds;
            var value = cells[i].ValueLeft;
            Assert.InRange(icon.Left, (int)left, (int)right);
            Assert.InRange(icon.Right, (int)left, (int)right);
            Assert.True(value.X >= left);
            Assert.True(value.X + widths[i] <= right + 0.01f);
            if (i > 0)
            {
                float previousRight = cells[i - 1].ValueLeft.X + widths[i - 1];
                Assert.True(
                    icon.Left - previousRight >= SongTransitionNeonLayout.Facts.MinGap - 0.01f,
                    $"cell {i} starts {icon.Left - previousRight} px after the previous value");
            }
        }
        Assert.Equal(left + contentWidth, cells[2].ValueLeft.X + widths[2], 3);
    }

    private static void AssertInsideTitlePanel(NeonLabel label)
    {
        var topLeft = label.TopLeft(SongTransitionNeonLayout.Title.Left);
        Assert.Equal(SongTransitionNeonLayout.Title.Left.X, topLeft.X, 3);
        Assert.Equal(0.5f, SongTransitionNeonLayout.Title.Pivot);

        var pivot = SongTransitionNeonLayout.Title.PivotPoint(label);
        Assert.Equal(SongTransitionNeonLayout.Title.Left.Y + label.Drop, pivot.Y, 3);

        var extent = SongTransitionNeonLayout.Title.RotatedExtent(label);
        Assert.True(
            extent.Right <=
            SongTransitionNeonLayout.Content.PanelLeft + SongTransitionNeonLayout.Content.PanelWidth + 0.01f);
        Assert.InRange(extent.Top, -0.01f, SongTransitionNeonLayout.Screen.Height);
        Assert.InRange(extent.Bottom, -0.01f, SongTransitionNeonLayout.Screen.Height);
        Assert.True(SongTransitionNeonLayout.Title.FitsPanel(label));
        AssertRotatedInkInsidePanel(label);
    }

    private static void AssertRotatedInkInsidePanel(NeonLabel label)
    {
        var ink = SongTransitionNeonLayout.Title.RotatedInkExtent(label);
        Assert.InRange(
            ink.Left,
            SongTransitionNeonLayout.Content.PanelLeft - 0.01f,
            SongTransitionNeonLayout.Content.PanelLeft + SongTransitionNeonLayout.Content.PanelWidth + 0.01f);
        Assert.True(
            ink.Right <=
            SongTransitionNeonLayout.Content.PanelLeft + SongTransitionNeonLayout.Content.PanelWidth + 0.01f);
        Assert.InRange(ink.Top, 0f, SongTransitionNeonLayout.Screen.Height);
        Assert.InRange(ink.Bottom, 0f, SongTransitionNeonLayout.Screen.Height);
    }

    /// <summary>Glyph ink measured straight from the baked font, independently of the game helper.</summary>
    private static (float Left, float Top, float Right, float Bottom) GlyphInk(NeonLabel label)
    {
        var font = label.Run.Font.SpriteFont!;
        var glyphs = font.GetGlyphs();
        var scale = label.Run.Scale;
        float offsetX = 0f, offsetY = 0f;
        float left = float.MaxValue, top = float.MaxValue;
        float right = float.MinValue, bottom = float.MinValue;
        bool first = true, any = false;
        foreach (char c in label.Run.Text)
        {
            if (c == '\r')
                continue;
            if (c == '\n')
            {
                offsetX = 0f;
                offsetY += font.LineSpacing;
                first = true;
                continue;
            }
            if (!TryGlyph(font, glyphs, c, out var glyph))
                continue;
            if (first)
            {
                offsetX = MathF.Max(glyph.LeftSideBearing, 0f);
                first = false;
            }
            else
            {
                offsetX += font.Spacing + glyph.LeftSideBearing;
            }
            if (!(char.IsWhiteSpace(c) && glyphs.ContainsKey(c))
                && glyph.BoundsInTexture.Width > 0 && glyph.BoundsInTexture.Height > 0)
            {
                float inkLeft = offsetX + glyph.Cropping.X;
                float inkTop = offsetY + glyph.Cropping.Y;
                left = MathF.Min(left, inkLeft);
                top = MathF.Min(top, inkTop);
                right = MathF.Max(right, inkLeft + glyph.BoundsInTexture.Width);
                bottom = MathF.Max(bottom, inkTop + glyph.BoundsInTexture.Height);
                any = true;
            }
            offsetX += glyph.Width + glyph.RightSideBearing;
        }

        return any
            ? (left * scale.X, top * scale.Y, right * scale.X, bottom * scale.Y)
            : (0f, 0f, label.Size.X, label.Size.Y);
    }

    private static bool TryGlyph(
        SpriteFont font, IReadOnlyDictionary<char, SpriteFont.Glyph> glyphs, char c,
        out SpriteFont.Glyph glyph)
    {
        if (glyphs.TryGetValue(c, out glyph))
            return true;
        if (glyphs.TryGetValue(char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c), out glyph))
            return true;
        return font.DefaultCharacter is { } fallback && glyphs.TryGetValue(fallback, out glyph);
    }
}
