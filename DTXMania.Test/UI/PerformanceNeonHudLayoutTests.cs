#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using Layout = DTXMania.Game.Lib.UI.Layout.PerformanceNeonLayout;

namespace DTXMania.Test.UI;

/// <summary>The CX Neon gameplay columns and judgment words, on the real baked fonts.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class PerformanceNeonHudLayoutTests
{
    private const string LongLatin = "A very long song title that cannot possibly fit in the column at all";
    private const string AccentedRun = "ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ ";
    private const string LongAccented = AccentedRun + AccentedRun;
    private const string LongJapanese = "とても長い曲名で一行には収まらないものをここにたくさん書いておく";
    private const string SerifOnly = "她說她說她說她說她說她說她說她說她說她說她說她說";

    private static readonly ConcurrentDictionary<string, SpriteFont> Baked = new();

    private static NeonFontSet Fonts()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) => new ManagedFont(
                Baked.GetOrAdd(
                    ManagedFont.GetBestSpriteFontAssetName(family, size, FontStyle.Regular).assetName,
                    name => SpriteFontXnb.ReadSpriteFont(
                        Path.Combine(AppContext.BaseDirectory, "Content", name + ".xnb"))),
                family, size));
        return NeonFontSet.TryLoad(resources.Object, null, Layout.Faces, "gameplay")!;
    }

    private static IEnumerable<(string Name, Rectangle Box)> Boxes()
    {
        yield return ("player", Layout.PlayerBox);
        yield return ("score", Layout.ScoreBox);
        yield return ("combo", Layout.ComboBox);
        for (var i = 0; i < 5; i++)
            yield return ($"count {i}", Layout.CountRow(i));
        yield return ("life", Layout.LifeBox);
        yield return ("jacket", Layout.JacketBox);
        yield return ("title", Layout.TitleBox);
        yield return ("artist", Layout.ArtistBox);
        yield return ("chip", Layout.ChipBox);
        yield return ("tempo", Layout.TempoBox);
        yield return ("facts", Layout.FactsBox);
        yield return ("song time", Layout.SongTimeBox);
        yield return ("strip", Layout.SectionStrip);
    }

    [Fact]
    public void Boxes_ShouldStayOffTheLanesAndOffEachOther()
    {
        var area = new Rectangle(
            Layout.Geometry.AreaLeft, 0, Layout.Geometry.AreaRight - Layout.Geometry.AreaLeft, 720);
        var boxes = Boxes().ToList();

        foreach (var (name, box) in boxes)
        {
            Assert.True(new Rectangle(0, 0, 1280, 720).Contains(box), $"{name} leaves the screen: {box}");
            if (name != "strip")
                Assert.False(box.Intersects(area), $"{name} covers the lanes: {box}");
            foreach (var (other, second) in boxes.Where(b => b.Name != name))
                Assert.False(box.Intersects(second), $"{name} {box} overlaps {other} {second}");
        }
        // The strip sits between the lanes and the right column.
        Assert.False(Layout.SectionStrip.Intersects(area));
    }

    // --- judgment words -----------------------------------------------------

    private static readonly JudgementType[] Words = Enum.GetValues<JudgementType>();

    private static IEnumerable<(string Kind, Func<int, float, Rectangle> Bounds)> WordKinds()
    {
        var fonts = Fonts();
        yield return ("picture", Layout.WordBounds);
        foreach (var word in Words)
        {
            var label = Layout.WrittenWord(fonts, word)!.Value;
            yield return ($"written {word}", (lane, scale) => Layout.WrittenWordBounds(label, lane, scale));
        }
    }

    [Fact]
    public void WordBounds_Picture_ShouldBeTheSpecSizesOnTheLaneCentreAndNxHeight()
    {
        Assert.Equal(new Rectangle(284, 306, 80, 21), Layout.WordBounds(0, 1f));
        Assert.Equal(new Rectangle(274, 303, 100, 26), Layout.WordBounds(0, 1.25f));
        // The last lane is centred on 956: the popping word ends just before the strip at 1007.
        Assert.Equal((906, 1006), (Layout.WordBounds(9, 1.25f).Left, Layout.WordBounds(9, 1.25f).Right));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    public void Words_WithOutline_ShouldKeepToTheirBoxClearOfTheStripAndEachOtherAndTheCombo(float scale)
    {
        foreach (var (kind, bounds) in WordKinds())
        {
            Assert.True(bounds(9, scale).Right < Layout.SectionStrip.Left, $"{kind}: {bounds(9, scale)}");
            for (var lane = 0; lane < 10; lane++)
            {
                var word = bounds(lane, scale);
                Assert.True(Layout.WordBounds(lane, scale).Contains(word), $"{kind} lane {lane}: {word}");
                Assert.False(word.Intersects(Layout.SectionStrip), kind);
                Assert.False(word.Intersects(Layout.ComboNumberBox(9999)), $"{kind} on the combo: {word}");
                Assert.False(word.Intersects(Layout.ComboLabel), $"{kind} on COMBO: {word}");
                if (lane < 9)
                    Assert.False(word.Intersects(bounds(lane + 1, scale)), $"{kind} lanes {lane}, {lane + 1}");
            }
        }
    }

    private static Rectangle Number(int lane, int characters)
    {
        var position = Layout.Geometry.TimingNumberPosition(lane, characters);
        var glyph = Layout.Geometry.TimingGlyph;
        return new Rectangle(
            (int)MathF.Round(position.X), (int)MathF.Round(position.Y), characters * glyph.X, glyph.Y);
    }

    [Fact]
    public void TimingNumber_ShouldBeClearOfItsWordAndOfNeighbours()
    {
        foreach (var (kind, bounds) in WordKinds())
        {
            for (var lane = 0; lane < 10; lane++)
            {
                Assert.False(Number(lane, 4).Intersects(bounds(lane, 1f)), $"{kind} own {lane}");
                Assert.False(Number(lane, 4).Intersects(bounds(lane, 1.25f)), $"{kind} own {lane} popping");
                foreach (var other in new[] { lane - 1, lane + 1 }.Where(o => o is >= 0 and < 10))
                {
                    Assert.False(Number(lane, 4).Intersects(bounds(other, 1f)), $"{kind} {lane} by {other}");
                    Assert.False(Number(lane, 3).Intersects(bounds(other, 1.25f)), $"{kind} {lane} by {other}");
                }
            }
        }
    }

    [Fact]
    public void WordColour_ShouldBeWhiteForPerfectAndTheResultColoursOtherwise()
    {
        Assert.Equal(Color.White, Layout.WordColour(JudgementType.Perfect));
        Assert.All(Words.Skip(1), w => Assert.Equal(NeonPalette.ResultJudgement(w), Layout.WordColour(w)));
    }

    // --- numbers ------------------------------------------------------------

    [Theory]
    [InlineData("0")]
    [InlineData("9")]
    [InlineData("99")]
    [InlineData("9999")]
    public void Count_AnyWidth_ShouldKeepTheRightEdgeAndTheLabelPlace(string count)
    {
        var fonts = Fonts();
        for (var row = 0; row < 5; row++)
        {
            var number = Layout.CountNumber(row);
            var label = number.Fit(fonts, count)!.Value;
            var name = Layout.CountLabel(row);

            Assert.Equal(count, label.Run.Text);
            Assert.Equal(239f, label.TopLeft(number.Anchor, number.Align).X + label.Width(), 3);
            Assert.Equal(new Vector2(54f, Layout.CountRow(row).Center.Y), name.Anchor);
            Assert.True(
                label.TopLeft(number.Anchor, number.Align).X
                    > name.Anchor.X + name.Fit(fonts, Layout.CountLabels[row])!.Value.Width(),
                "the number reaches the label");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(403)]
    [InlineData(1111)]
    [InlineData(9999)]
    public void ComboNumber_ShouldBeCentredInTheComboBox(int combo)
    {
        var number = Layout.ComboNumberBox(combo);

        Assert.InRange((number.Left + number.Right) / 2f, Layout.ComboCentreX - 0.5f, Layout.ComboCentreX + 0.5f);
        Assert.True(Layout.ComboBox.Contains(number), $"{number}");
    }

    [Fact]
    public void ScoreAndFacts_WidestValues_ShouldFitTheirBoxes()
    {
        var fonts = Fonts();

        AssertInside(Layout.ScoreBox, Layout.Score, fonts, "9,999,999");
        AssertInside(Layout.FactsBox, Layout.MaxComboValue, fonts, "9999");
        AssertInside(Layout.FactsBox, Layout.RateValue, fonts, "100.00%");
        AssertInside(Layout.FactsBox, Layout.SkillValue, fonts, "199.80");
        AssertInside(Layout.SongTimeBox, Layout.ElapsedTime, fonts, "99:59:59");
        AssertInside(Layout.SongTimeBox, Layout.TotalTime, fonts, "99:59:59");
        AssertInside(Layout.LifeBox, Layout.LifeValue, fonts, "100");
        var life = Layout.LifeValue.Fit(fonts, "100")!.Value;
        AssertInside(Layout.LifeBox, Layout.LifePercent(life.Width()), fonts, "%");
        AssertInside(Layout.TempoBox, Layout.TempoValue, fonts, "9999");
        AssertInside(Layout.TempoBox, Layout.ScrollValue, fonts, "x4.0");
        Assert.Equal("100.00%", Layout.RateValue.Fit(fonts, "100.00%")!.Value.Run.Text);
        Assert.Equal("9999", Layout.MaxComboValue.Fit(fonts, "9999")!.Value.Run.Text);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("12", "9")]
    [InlineData("1000", "1234")]
    [InlineData("9999", "9999")]
    public void FastSlow_ShouldRunLeftToRightInsideTheFactsBox(string fast, string slow)
    {
        var parts = Layout.FastSlow(Fonts(), fast, slow);

        // Narrowed if need be, never cut.
        Assert.Equal(new[] { fast, "/", slow }, parts.Select(part => part.Label!.Value.Run.Text));

        float right = Layout.FastSlowIconBounds.Right;
        foreach (var (label, slot) in parts)
        {
            Assert.NotNull(label);
            var left = label!.Value.TopLeft(slot.Anchor, slot.Align).X;
            Assert.True(left >= right - 0.01f, $"{label.Value.Run.Text} overlaps at {left}");
            right = left + label.Value.Width();
        }
        Assert.True(right <= Layout.FactsBox.Right, $"reaches {right}");
    }

    private static void AssertInside(Rectangle box, NeonTextSlot slot, NeonFontSet fonts, string text)
    {
        var label = slot.Fit(fonts, text)!.Value;
        var left = label.TopLeft(slot.Anchor, slot.Align).X;
        Assert.True(left >= box.Left && left + label.Width() <= box.Right, $"{text}: {left} +{label.Width()} in {box}");
        Assert.InRange(slot.Anchor.Y, box.Top, box.Bottom);
    }

    // --- long texts ---------------------------------------------------------

    [Theory]
    [InlineData(LongLatin)]
    [InlineData(LongAccented)]
    [InlineData(LongJapanese)]
    [InlineData(SerifOnly)]
    public void LongNameTitleAndArtist_ShouldStayInTheirBoxes(string text)
    {
        var fonts = Fonts();

        var title = Layout.Title.Fit(fonts, text)!.Value;
        Assert.EndsWith("...", title.Run.Text);
        var width = title.Width();
        var anchor = NeonPlayTitle.LeftEnd(Layout.Title, width);
        var ink = NeonText.InkBounds(title);
        var topLeft = title.TopLeft(anchor);
        var turn = Matrix.CreateTranslation(-Layout.Title.Anchor.X, -anchor.Y, 0)
            * Matrix.CreateRotationZ(MathHelper.ToRadians(Layout.TitleDegrees))
            * Matrix.CreateTranslation(Layout.Title.Anchor.X, anchor.Y, 0);
        foreach (var corner in new[]
        {
            new Vector2(ink.Left, ink.Top), new Vector2(ink.Right, ink.Top),
            new Vector2(ink.Left, ink.Bottom), new Vector2(ink.Right, ink.Bottom)
        })
        {
            var turned = Vector2.Transform(topLeft + corner, turn);
            Assert.True(Layout.TitleBox.Contains(turned), $"title ink at {turned} leaves {Layout.TitleBox}");
        }

        var artist = Layout.Artist.Fit(fonts, text)!.Value;
        Assert.EndsWith("...", artist.Run.Text);
        AssertInside(Layout.ArtistBox, Layout.Artist, fonts, text);

        var name = Layout.PlayerName.Fit(fonts, text)!.Value;
        var row = Layout.PlayerRow(name.Width());
        Assert.True(Layout.PlayerBox.Contains(row.Icon), $"icon {row.Icon}");
        Assert.True(row.Name.X + name.Width() <= Layout.PlayerBox.Right, "name leaves the column");
    }

    [Theory]
    [InlineData("MASTER")]
    [InlineData("A difficulty name that is far too long for the chip")]
    public void Chip_LevelShouldShowInFullBesideTheName(string name)
    {
        var fonts = Fonts();

        var (nameLabel, levelLabel) = Layout.Chip(fonts, name, "3.60");

        Assert.Equal("3.60", levelLabel!.Value.Run.Text);
        var levelLeft = levelLabel.Value.TopLeft(Layout.ChipLevel.Anchor, Layout.ChipLevel.Align).X;
        Assert.True(Layout.ChipName.Anchor.X + nameLabel!.Value.Width() < levelLeft, "name reaches the level");
        Assert.True(Layout.ChipName.Anchor.X > Layout.ChipBox.Left);
        Assert.True(Layout.ChipLevel.Anchor.X < Layout.ChipBox.Right);
        if (name == "MASTER")
            Assert.Equal(name, nameLabel.Value.Run.Text);
        else
            Assert.EndsWith("...", nameLabel.Value.Run.Text);
    }
}
