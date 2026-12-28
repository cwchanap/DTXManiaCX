#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using Layout = DTXMania.Game.Lib.UI.Layout.TabNeonLayout;

namespace DTXMania.Test.UI;

/// <summary>Header, status line, waveform and bottom row of the CX Neon Tab screen, on the real baked fonts.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class TabNeonHudLayoutTests
{
    private const string LongLatin = "A very long song title that cannot possibly fit in the header at all";
    private const string LongJapanese = "とても長い曲名で一行には収まらないものをここにたくさん書いておく";
    private const string SerifOnly = "她說她說她說她說她說她說她說她說她說她說她說她說";

    [Theory]
    [InlineData(100)]
    [InlineData(9900)]
    public void ComboRing_ShouldBeCentredOnTheDigits(int combo)
    {
        var digits = Layout.ComboDigits(combo);
        var centre = Layout.ComboRingCentre(combo);

        // A digit's cell has 14 px of room on its left.
        float left = digits[0].X + 14;
        float right = digits[^1].X + 14 + Layout.ComboAdvances[digits[^1].Digit];
        Assert.InRange(centre.X, (left + right) / 2 - 1.5f, (left + right) / 2 + 1.5f);
        Assert.InRange(centre.Y, 170, 182);
        Assert.True(right < Layout.ComboLabel(combo).Right);
    }

    [Fact]
    public void CountNumbers_ShouldBeWhiteWithTheMissesInCyan() => Assert.Equal(
        new[] { Color.White, Color.White, Color.White, Color.White, new Color(105, 252, 255) },
        Enumerable.Range(0, 5).Select(count => Layout.CountNumber(count).Color));

    private static readonly ConcurrentDictionary<string, SpriteFont> Baked = new();
    private static readonly Rectangle Screen = new(0, 0, 1280, 720);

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
        return NeonFontSet.TryLoad(resources.Object, null, Layout.Faces, "Tab screen")!;
    }

    // --- pictures -------------------------------------------------------------

    private static readonly Lazy<Dictionary<string, Point>> Sizes = new(() =>
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(RepoPaths.FindRepoRoot(), "tools", "skingen", "manifest.json")));
        return doc.RootElement.GetProperty("assets").EnumerateObject()
            .Where(asset => asset.Name.StartsWith("Graphics/7_neon_tab_", StringComparison.Ordinal))
            .ToDictionary(
                asset => asset.Name,
                asset => new Point(
                    asset.Value.GetProperty("width").GetInt32(), asset.Value.GetProperty("height").GetInt32()));
    });

    public static IEnumerable<object[]> WholePictures() => new[]
    {
        new object[] { TexturePath.NeonPlayTabBackground, Layout.Screen },
        new object[] { TexturePath.NeonPlayTabShade, Layout.Screen },
        new object[] { TexturePath.NeonPlayTabCoverFade, Layout.CoverFade },
        new object[] { TexturePath.NeonPlayTabRecord, Layout.Record },
        new object[] { TexturePath.NeonPlayTabStrip, Layout.StripPicture },
        new object[] { TexturePath.NeonPlayTabMarker, Layout.Marker }
    };

    [Theory]
    [MemberData(nameof(WholePictures))]
    public void WholePictures_ShouldBeDrawnAtTheirOwnSize(string path, Rectangle destination) =>
        Assert.Equal(Sizes.Value[path], destination.Size);

    [Theory]
    [InlineData(TexturePath.NeonPlayTabLegend, 22)]
    [InlineData(TexturePath.NeonPlayTabJudgements, 10)]
    [InlineData(TexturePath.NeonPlayTabCombo, 21)]
    [InlineData(TexturePath.NeonPlayTabParts, 8)]
    public void SheetCells_ShouldFillTheirSheetAndNeverOverlap(string path, int count)
    {
        var cells = Layout.SheetCells(path).ToArray();
        var sheet = new Rectangle(Point.Zero, Sizes.Value[path]);

        Assert.Equal(count, cells.Length);
        Assert.All(cells, cell => Assert.True(sheet.Contains(cell), $"{cell} in {sheet}"));
        for (var i = 0; i < cells.Length; i++)
            Assert.All(cells.Skip(i + 1), other => Assert.False(cells[i].Intersects(other), $"{cells[i]} {other}"));
    }

    [Fact]
    public void SheetCells_ShouldLeaveTheLanesSheetsToTheLanesLayout() =>
        Assert.Empty(Layout.SheetCells(TexturePath.NeonPlayIcons));

    [Theory]
    [InlineData(1254, 1254, 0, 124, 1254, 643)]
    [InlineData(1920, 1080, 420, 107, 1080, 554)]
    public void Cover_ShouldTakeTheMiddleSquareAndCutWhatLeavesTheHeader(
        int width, int height, int left, int top, int cutWidth, int cutHeight)
    {
        var source = Layout.CoverSource(width, height);

        Assert.Equal(new Rectangle(left, top, cutWidth, cutHeight), source);
        Assert.Equal((0, 233), (Layout.Cover.Top, Layout.Cover.Bottom));
        // Not stretched.
        Assert.Equal(Layout.Cover.Width / (float)Layout.Cover.Height, source.Width / (float)source.Height, 0.01f);
    }

    // --- legend ---------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legend_ShouldPutEachPadAtItsHeightAndOffTheOthers(bool names)
    {
        var plates = Enumerable.Range(0, 10).Select(lane => Layout.LitPlateBounds(lane, names)).ToArray();
        var pads = Enumerable.Range(0, 10).Select(lane => Layout.PadBox(lane, names)).ToArray();

        for (var lane = 0; lane < 10; lane++)
        {
            Assert.InRange(plates[lane].Center.Y, Layout.PadY(lane) - 1, Layout.PadY(lane) + 1);
            Assert.InRange(pads[lane].Center.Y, Layout.PadY(lane) - 1, Layout.PadY(lane) + 1);
            Assert.True(plates[lane].Contains(pads[lane].Center), $"pad {lane} beside its plate");
            // RD, LT and CY stand between the lines' pads, so they have the outer column.
            Assert.Equal(lane is 6 or 8 or 9, plates[lane].Center.X < 80);
        }
    }

    // --- boxes ----------------------------------------------------------------

    private static IEnumerable<(string Name, Rectangle Box)> Boxes()
    {
        yield return ("record", Layout.RecordBox);
        yield return ("title", Layout.TitleBox);
        yield return ("artist", Layout.ArtistBox);
        yield return ("score", Layout.ScoreBox);
        yield return ("chip", Layout.ChipRoom);
        yield return ("tempo", Layout.TempoBox);
        yield return ("scroll speed", Layout.ScrollBox);
        yield return ("combo", Layout.ComboBox(9999));
        yield return ("heart", Layout.HeartBox);
        yield return ("life", Layout.LifeBox);
        yield return ("life value", Layout.LifeValueBox);
        yield return ("measure", Layout.MeasureBox);
        yield return ("strip", Layout.Strip);
        yield return ("elapsed", Layout.ElapsedBox);
        yield return ("wave", Layout.Wave);
        yield return ("total", Layout.TotalBox);
        for (var i = 0; i < 5; i++)
            yield return ($"count {i}", Layout.CountBox(i));
        for (var i = 0; i < 4; i++)
            yield return ($"fact {i}", Layout.FactBox(i));
    }

    [Fact]
    public void Boxes_ShouldStayOnScreenAndOffTheStripAndEachOther()
    {
        var boxes = Boxes().ToList();
        foreach (var (name, box) in boxes)
        {
            Assert.True(Screen.Contains(box), $"{name} leaves the screen: {box}");
            foreach (var (other, second) in boxes.Where(b => b.Name != name))
                Assert.False(box.Intersects(second), $"{name} {box} overlaps {other} {second}");
        }
    }

    [Fact]
    public void Texts_WidestValues_ShouldShowWholeInsideTheirBoxes()
    {
        var fonts = Fonts();

        AssertWhole(Layout.ScoreBox, Layout.Score, fonts, "1,000,000");
        AssertWhole(Layout.TempoBox, Layout.TempoValue, fonts, "999");
        AssertWhole(Layout.TempoBox, Layout.TempoValue, fonts, "—");
        AssertWhole(Layout.ScrollBox, Layout.ScrollValue, fonts, Layout.ScrollText("x4.0"));
        AssertWhole(Layout.LifeValueBox, Layout.LifeValue, fonts, "100");
        AssertWhole(
            Layout.LifeValueBox, Layout.LifePercent(Layout.LifeValue.Fit(fonts, "100")!.Value.Width()), fonts, "%");
        AssertWhole(Layout.MeasureBox, Layout.MeasureNow, fonts, "999");
        AssertWhole(
            Layout.MeasureBox, Layout.MeasureTotal(Layout.MeasureNow.Fit(fonts, "999")!.Value.Width()), fonts, "/ 999");
        AssertWhole(Layout.ElapsedBox, Layout.ElapsedTime, fonts, "10:00:00");
        AssertWhole(Layout.TotalBox, Layout.TotalTime, fonts, "10:00:00");
        AssertWhole(Layout.FactBox(0), Layout.FactValue(0), fonts, "9999");
        AssertWhole(Layout.FactBox(2), Layout.FactValue(2), fonts, "100.00%");
        AssertWhole(Layout.FactBox(3), Layout.FactValue(3), fonts, "199.80");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("9")]
    [InlineData("99")]
    [InlineData("9999")]
    public void Count_AnyWidth_ShouldKeepItsCentreUnderItsName(string count)
    {
        var fonts = Fonts();
        for (var i = 0; i < 5; i++)
        {
            var number = Layout.CountNumber(i);
            var name = Layout.CountName(i);

            AssertWhole(Layout.CountBox(i), number, fonts, count);
            AssertWhole(Layout.CountBox(i), name, fonts, PerformanceNeonLayout.CountLabels[i]);
            Assert.Equal(88 + 118 * i, Middle(number, fonts, count), 1f);
            Assert.Equal(88 + 118 * i, Middle(name, fonts, PerformanceNeonLayout.CountLabels[i]), 1f);
            Assert.Equal(NeonPalette.ResultJudgement((JudgementType)i), name.Color);
            Assert.Equal(Layout.CountBox(i).Center.X, Layout.Accent(i).Center.X, 1f);
        }
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("12", "9")]
    [InlineData("1234", "1000")]
    [InlineData("9999", "9999")]
    public void FastSlow_ShouldBeCentredAsOneGroupInItsBox(string fast, string slow)
    {
        var parts = Layout.FastSlow(Fonts(), fast, slow);

        Assert.Equal(new[] { fast, "/", slow }, parts.Select(part => part.Label!.Value.Run.Text));
        float right = Layout.FactBox(1).Left;
        foreach (var (label, slot) in parts)
        {
            var left = label!.Value.TopLeft(slot.Anchor, slot.Align).X;
            Assert.True(left >= right, $"{label.Value.Run.Text} at {left} before {right}");
            right = left + label.Value.Width();
        }
        Assert.True(right <= Layout.FactBox(1).Right, $"reaches {right}");
        Assert.Equal(858.4f, (parts[0].Slot.Anchor.X + right) / 2f, 1f);
    }

    [Theory]
    [InlineData(-21.7, "FAST −22 ms", "#73e8ff")]
    [InlineData(22.2, "SLOW +22 ms", "#ff91c5")]
    [InlineData(0.4, "0 ms", "#ffffff")]
    [InlineData(-0.4, "0 ms", "#ffffff")]
    public void TimingText_ShouldNameTheSideUnlessItRoundsToZero(double deltaMs, string text, string color)
    {
        var (written, ink) = Layout.Timing(deltaMs);

        Assert.Equal(text, written);
        Assert.Equal(color, $"#{ink.R:x2}{ink.G:x2}{ink.B:x2}");
        // Written in the face of the slot, not a stand-in.
        var fonts = Fonts();
        Assert.Same(fonts.LoadedFont(Layout.TimingLine.Face), Layout.TimingLine.Fit(fonts, written)!.Value.Run.Font);
    }

    [Fact]
    public void TimingText_ShouldStandClearOfTheWordAtItsLargest() =>
        Assert.True(Layout.TimingLine.Anchor.X > Layout.WordBounds(1.15f).Right);

    // --- title, artist, chip --------------------------------------------------

    [Theory]
    [InlineData("Solar Veil")]
    [InlineData(LongLatin)]
    [InlineData(LongJapanese)]
    [InlineData(SerifOnly)]
    public void TitleAndArtist_ShouldStayInTheirBoxes(string text)
    {
        var fonts = Fonts();

        var title = Layout.Title.Fit(fonts, text)!.Value;
        Assert.Equal(text.Length > 20, title.Run.Text.EndsWith("...", StringComparison.Ordinal));
        var anchor = NeonPlayTitle.LeftEnd(Layout.Title, title.Width());
        var middle = anchor + new Vector2(title.Width() / 2f, 0f);
        var ink = NeonText.InkBounds(title);
        var topLeft = title.TopLeft(anchor);
        var turn = Matrix.CreateTranslation(-middle.X, -middle.Y, 0)
            * Matrix.CreateRotationZ(MathHelper.ToRadians(Layout.TitleDegrees))
            * Matrix.CreateTranslation(middle.X, middle.Y, 0);
        var roomy = Layout.TitleBox;
        roomy.Inflate(0, 3);
        foreach (var corner in new[]
        {
            new Vector2(ink.Left, ink.Top), new Vector2(ink.Right, ink.Top),
            new Vector2(ink.Left, ink.Bottom), new Vector2(ink.Right, ink.Bottom)
        })
        {
            var turned = Vector2.Transform(topLeft + corner, turn);
            // The corners of the ink's box are empty, so a little over the edge is no overlap.
            Assert.True(roomy.Contains(turned), $"title ink at {turned} leaves {Layout.TitleBox}");
        }

        var artist = Layout.Artist.Fit(fonts, text.ToUpperInvariant())!.Value;
        Assert.True(Layout.Artist.Anchor.X + artist.Width(Layout.Artist.Spacing) <= Layout.ArtistBox.Right);
    }

    [Theory]
    [InlineData("EXTREME", 142)]
    [InlineData("MASTER", 0)]
    [InlineData("SOMEWHAT LONG", 0)]
    [InlineData("A difficulty name that is far too long for the chip", 222)]
    public void Chip_ShouldGrowToTheLeftWithTheLevelAlwaysWhole(string name, int width)
    {
        var fonts = Fonts();

        var chip = Layout.Chip(fonts, name, "7.35");

        Assert.Equal("7.35", chip.Level!.Value.Run.Text);
        Assert.Equal(922, chip.Box.Right);
        Assert.True(Layout.ChipRoom.Contains(chip.Box), $"{chip.Box}");
        if (width > 0)
            Assert.InRange(chip.Box.Width, width - 3, width + 3);
        Assert.Equal(name.Length < 20, chip.Name!.Value.Run.Text == name);
        var levelLeft = chip.Level.Value.TopLeft(chip.LevelSlot.Anchor, chip.LevelSlot.Align).X;
        var nameRight = chip.NameSlot.Anchor.X + chip.Name.Value.Width(chip.NameSlot.Spacing);
        Assert.True(chip.NameSlot.Anchor.X > chip.Box.Left && levelLeft - nameRight >= 9f, $"{nameRight} {levelLeft}");
        // The art has its glow around the box.
        Assert.True(chip.Art.Contains(chip.Box));
    }

    // --- combo ----------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(388)]
    [InlineData(9999)]
    public void Combo_ShouldCentreDigitsAndLabelOverTheMarkerAboveTheWord(int combo)
    {
        var box = Layout.ComboBox(combo);
        var digits = Layout.ComboDigits(combo);
        var label = Layout.ComboLabel(combo);

        Assert.Equal(Layout.MarkerX, (box.Left + box.Right) / 2f, 1.5f);
        Assert.Equal(combo.ToString(), string.Concat(digits.Select(d => d.Digit)));
        Assert.All(digits.Zip(digits.Skip(1)), pair =>
            Assert.Equal(Layout.ComboAdvances[pair.First.Digit], pair.Second.X - pair.First.X, 1.01f));
        Assert.True(label.X > digits[^1].X);
        Assert.True(box.Bottom <= Layout.WordBounds(1.15f).Top + 1, $"{box} reaches the word");
        Assert.True(box.Bottom < Layout.Strip.Top);
    }

    // --- life and waveform ----------------------------------------------------

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.004f, 1)]
    [InlineData(0.92f, 45)]
    [InlineData(0.5f, 24)]
    [InlineData(1f, 48)]
    public void LifeLit_ShouldEndBetweenTwoSegments(float share, int segments)
    {
        int width = Layout.LifeLitWidth(share);

        Assert.Equal(
            segments == 0 ? 0 : segments == 48 ? Layout.LifeLitPart.Width
                : (int)MathF.Round(10 + segments * 11.076f - 1.5f),
            width);
        Assert.Equal(Layout.LifeLitPart.Size, Layout.LifeUnlitPart.Size);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.37f)]
    [InlineData(1f)]
    public void Wave_ShouldBeCoveredOnceAndPlayedUpToTheShare(float share)
    {
        var parts = Layout.WaveSlices(share);
        int played = (int)MathF.Round(share * Layout.Wave.Width);

        int left = Layout.Wave.Left;
        foreach (var (source, bounds, color) in parts)
        {
            Assert.Equal(left, bounds.Left);
            Assert.Equal(bounds.Size, source.Size);
            Assert.Equal(bounds.Left - Layout.Wave.Left, source.Left - Layout.WavePart.Left);
            Assert.Equal(bounds.Left - Layout.Wave.Left >= played, color == Layout.WaveRest);
            left = bounds.Right;
        }
        Assert.Equal(Layout.Wave.Right, left);
        Assert.Equal(Layout.Wave.Left + played, Layout.Playhead(share).Center.X, 1f);
        if (share > 0)
        {
            // Violet at the start and white at the played end, however far that is.
            var first = parts[0].Color;
            var last = parts.Last(part => part.Color != Layout.WaveRest).Color;
            Assert.True(first.R is > 135 and < 160 && first.B == 255, $"{first}");
            Assert.True(last.R > 180 && last.G > 240, $"{last}");
        }
    }

    // --- helpers --------------------------------------------------------------

    private static float Middle(NeonTextSlot slot, NeonFontSet fonts, string text)
    {
        var label = slot.Fit(fonts, text)!.Value;
        return label.TopLeft(slot.Anchor, slot.Align, slot.Spacing).X + label.Width(slot.Spacing) / 2f;
    }

    /// <summary>Neither cut nor narrowed, and drawn by the slot's own face.</summary>
    private static void AssertWhole(Rectangle box, NeonTextSlot slot, NeonFontSet fonts, string text)
    {
        var label = slot.Fit(fonts, text)!.Value;
        var left = label.TopLeft(slot.Anchor, slot.Align, slot.Spacing).X;
        var right = left + label.Width(slot.Spacing);
        Assert.Equal(text, label.Run.Text);
        Assert.Same(fonts.LoadedFont(slot.Face), label.Run.Font);
        Assert.Equal(1f, label.Run.Scale.X, 0.001f);
        Assert.True(left >= box.Left && right <= box.Right, $"{text}: {left} to {right} in {box}");
        Assert.InRange(slot.Anchor.Y, box.Top, box.Bottom);
    }
}
