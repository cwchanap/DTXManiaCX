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
using Layout = DTXMania.Game.Lib.UI.Layout.ResultNeonLayout;

namespace DTXMania.Test.UI;

/// <summary>The results screen's places and text rules, checked on the real baked fonts.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class ResultNeonLayoutTests
{
    private const string LongLatin = "A very long song title that cannot possibly fit beside the jacket at all";
    private const string LongAccented = "ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ ÀÉÎÕÜ";
    private const string LongJapanese = "とても長い曲名で一行には収まらないものをここにたくさん書いておく";
    private static readonly string LongName = new('W', 60);

    private const int RightColumnLeft = 555;
    private const int RightColumnRight = 1224;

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
        return NeonFontSet.TryLoad(resources.Object, null, Enum.GetValues<NeonFace>(), "results screen")!;
    }

    // --- long texts ---------------------------------------------------------

    [Theory]
    [InlineData(LongLatin)]
    [InlineData(LongAccented)]
    [InlineData(LongJapanese)]
    [InlineData("Solar Veil")]
    public void Title_AnyText_ShouldStayBesideTheJacketAboveTheArtist(string title)
    {
        var fonts = Fonts();
        var label = Fit(fonts, Layout.Title.Text, title);

        var box = TitleBox(label);

        Assert.InRange(box.Left, Layout.Jacket.Box.Right, RightColumnRight);
        Assert.InRange(box.Right, box.Left, RightColumnRight);
        Assert.True(box.Top >= Layout.Header.Box.Bottom, $"title reaches into the header: {box}");
        Assert.True(box.Bottom <= Ink(Layout.Artist.Text, Fit(fonts, Layout.Artist.Text, "Signal Coast")).Top,
            $"title reaches the artist: {box}");
    }

    [Fact]
    public void Title_Long_ShouldBeNarrowedAndThenCut()
    {
        var label = Fit(Fonts(), Layout.Title.Text, LongLatin);

        Assert.EndsWith("...", label.Run.Text);
        Assert.InRange(label.Width(), 1f, Layout.Title.Text.MaxWidth);
    }

    [Fact]
    public void Title_GradientRows_ShouldFitTheCapitalsAsDrawnNotAsBaked()
    {
        var ink = NeonText.InkBounds(Fit(Fonts(), Layout.Title.Text, "HIH"));

        float half = (ink.Bottom - ink.Top) / 2f;

        Assert.InRange(Layout.Title.InkHalf, half - 4f, half + 4f);
    }

    [Theory]
    [InlineData(LongLatin)]
    [InlineData(LongJapanese)]
    public void ArtistAndPlayer_Long_ShouldStayInTheRightColumn(string text)
    {
        var fonts = Fonts();
        foreach (var slot in new[] { Layout.Artist.Text, Layout.PlayerRow.Name })
        {
            // Twice over, so that even the wider artist line has to cut it.
            var label = Fit(fonts, slot, text + text);
            var ink = Ink(slot, label);

            Assert.EndsWith("...", label.Run.Text);
            Assert.InRange(ink.Left, RightColumnLeft, RightColumnRight);
            Assert.InRange(ink.Right, ink.Left, RightColumnRight);
        }
    }

    [Fact]
    public void PlayerName_ShouldStandAsTallAsTheMockupsInLineWithTheRate()
    {
        var fonts = Fonts();

        var name = Ink(Layout.PlayerRow.Name, Fit(fonts, Layout.PlayerRow.Name, "HAPADONA"));
        var rate = Ink(Layout.PlayerRow.Rate, Fit(fonts, Layout.PlayerRow.Rate, "90.53%"));

        // The mockup's capitals are about 12 px high; the glyph boxes add a soft pixel at each side.
        Assert.InRange(name.Height, 13, 15);
        Assert.InRange(name.Center.Y, rate.Center.Y - 1, rate.Center.Y + 1);
        Assert.Equal(Layout.PlayerRow.Name.Face, Layout.PlayerRow.Profile.Face);
    }

    // --- the badge ----------------------------------------------------------

    [Fact]
    public void Chip_LongDifficultyName_ShouldCutTheNameAndKeepTheWholeLevel()
    {
        var chip = Layout.Chip.Fit(Fonts(), 1, new string('L', 80), "3.60");

        Assert.Equal("3.60", chip.Level!.Value.Run.Text);
        Assert.Equal(Vector2.One * chip.Level.Value.Run.Scale.Y, chip.Level.Value.Run.Scale);
        Assert.EndsWith("...", chip.Name!.Value.Run.Text);
        Assert.Equal(Layout.Chip.Right, chip.Box.Right);
        Assert.InRange(chip.Box.Left, Layout.Chip.MinLeft, Layout.Chip.Right);
        var name = Ink(chip.NameSlot, chip.Name.Value);
        var level = Ink(chip.LevelSlot, chip.Level.Value);
        Assert.InRange(name.Left, chip.Box.Left, chip.Box.Right);
        Assert.True(name.Right < level.Left, $"name {name} runs into level {level}");
        Assert.True(level.Right <= chip.Box.Right);
    }

    [Fact]
    public void Chip_ShorterName_ShouldMakeANarrowerBoxAtTheSameRightEdge()
    {
        var fonts = Fonts();

        var basic = Layout.Chip.Fit(fonts, 0, "BASIC", "2.45");
        var extreme = Layout.Chip.Fit(fonts, 2, "EXTREME", "7.35");

        Assert.Equal(extreme.Box.Right, basic.Box.Right);
        Assert.True(basic.Box.Width < extreme.Box.Width);
        Assert.Equal("BASIC", basic.Name!.Value.Run.Text);
        Assert.True(Layout.Header.Box.Contains(extreme.Box));
    }

    [Fact]
    public void Chip_ShouldTakeItsTiersColourAndSurroundTheBoxWithItsArt()
    {
        var chip = Layout.Chip.Fit(Fonts(), 3, "MASTER", "9.10");

        Assert.Equal(NeonPalette.Tier(3), chip.Tint);
        Assert.True(chip.ArtBounds.Contains(chip.Box));
        Assert.Equal(chip.Box.Center.X, chip.ArtBounds.Center.X);
    }

    // --- nothing overlaps ----------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Screen_WorstCaseTexts_ShouldHaveNoOverlappingParts(bool cleared)
    {
        var fonts = Fonts();
        var chip = Layout.Chip.Fit(fonts, 2, new string('L', 80), "99.99");
        var title = Fit(fonts, Layout.Title.Text, LongAccented);
        var score = Fit(fonts, Layout.Score.Text, "9,999,999");
        var place = Layout.Score.Place(score.Width(), trophy: cleared);
        var scoreBox = Around(NeonText.InkBounds(score), score.TopLeft(place.TextLeft));
        if (place.Trophy is { } trophy)
            scoreBox = Rectangle.Union(scoreBox, trophy);
        var timing = Timing(fonts, "99,999", "99,999");
        var hint = Fit(fonts, Layout.Notice.Hint, "PRESS ENTER TO RETRY · BACK TO LEAVE WITHOUT SAVING");

        // The badge is part of the header; everything else stays below it.
        Assert.True(Layout.Header.Box.Contains(chip.Box));
        var parts = new List<(string Name, Rectangle Box)>
        {
            ("footer", Layout.Footer.Box),
            ("rank", Layout.Rank.Box),
            ("score", scoreBox),
            ("banner", Layout.Notice.SaveErrorBox),
            ("hint", Ink(Layout.Notice.Hint, hint)),
            ("jacket", Layout.Jacket.Box),
            ("title", TitleBox(title)),
            ("artist", Ink(Layout.Artist.Text, Fit(fonts, Layout.Artist.Text, LongJapanese))),
            ("player", Ink(Layout.PlayerRow.Name, Fit(fonts, Layout.PlayerRow.Name, LongName))),
            ("profile", Ink(Layout.PlayerRow.Profile,
                Fit(fonts, Layout.PlayerRow.Profile, "PLAY 0.75x · PITCH -12 st"))),
            ("rate", Ink(Layout.PlayerRow.Rate, Fit(fonts, Layout.PlayerRow.Rate, "100.00%"))),
            ("facts", Layout.Facts.Box),
            ("fast label", Ink(timing.FastLabel, Fit(fonts, timing.FastLabel, "FAST"))),
            ("fast", Ink(timing.Fast, Fit(fonts, timing.Fast, "99,999"))),
            ("timing bar", timing.Bar),
            ("average plate", Layout.Timing.Plate(
                timing.Average.Anchor, Fit(fonts, timing.Average, "AVG -999 ms").Width())),
            ("slow label", Ink(timing.SlowLabel, Fit(fonts, timing.SlowLabel, "SLOW"))),
            ("slow", Ink(timing.Slow, Fit(fonts, timing.Slow, "99,999")))
        };
        parts.AddRange(Enumerable.Range(0, Layout.Rows.RowCount).Select(i => ($"row {i}", Layout.Rows.Box(i))));

        for (int i = 0; i < parts.Count; i++)
        {
            Assert.True(Layout.Screen.Contains(parts[i].Box), $"{parts[i].Name} leaves the screen: {parts[i].Box}");
            Assert.True(parts[i].Box.Top >= Layout.Header.Box.Bottom,
                $"{parts[i].Name} reaches into the header: {parts[i].Box}");
            for (int j = i + 1; j < parts.Count; j++)
            {
                Assert.False(parts[i].Box.Intersects(parts[j].Box),
                    $"{parts[i].Name} {parts[i].Box} overlaps {parts[j].Name} {parts[j].Box}");
            }
        }
    }

    [Fact]
    public void LeftColumn_BadgeOutcomeScoreAndNotice_ShouldStandInOrderInsideIt()
    {
        // The lettering overlaps the badge's bottom edge by a few pixels, as in the mockup.
        Assert.InRange(Layout.Outcome.Box.Top, Layout.Rank.Box.Center.Y, Layout.Rank.Box.Bottom);
        Assert.True(Layout.Outcome.Box.Bottom <= Layout.Score.Box.Top);
        Assert.True(Layout.Score.Box.Bottom <= Layout.Notice.SaveErrorBox.Top);
        Assert.True(Layout.Score.Box.Bottom <= Layout.Notice.NewRecordBox.Top);
        foreach (var box in new[]
                 {
                     Layout.Rank.Box, Layout.Outcome.Box, Layout.Notice.NewRecordBox, Layout.Notice.SaveErrorBox
                 })
        {
            Assert.InRange(box.Left, 0, RightColumnLeft);
            Assert.InRange(box.Right, box.Left, RightColumnLeft);
        }
    }

    [Fact]
    public void Notice_SavingAndHint_ShouldSitInTheSlotBelowTheScore()
    {
        var fonts = Fonts();
        var saving = Ink(Layout.Notice.Saving, Fit(fonts, Layout.Notice.Saving, "Saving score…"));
        var refreshError = Ink(Layout.Notice.Saving, Fit(
            fonts, Layout.Notice.Saving, "Score saved. The song list could not be refreshed."));
        var hint = Ink(Layout.Notice.Hint,
            Fit(fonts, Layout.Notice.Hint, "PRESS ENTER TO RETRY · BACK TO LEAVE WITHOUT SAVING"));

        Assert.True(saving.Top >= Layout.Score.Box.Bottom);
        Assert.True(refreshError.Top >= Layout.Score.Box.Bottom);
        Assert.True(refreshError.Bottom <= hint.Top);
        Assert.InRange(refreshError.Left, 0, RightColumnLeft);
        Assert.InRange(refreshError.Right, 0, RightColumnLeft);
        Assert.True(hint.Top >= Layout.Notice.SaveErrorBox.Bottom);
        Assert.True(hint.Bottom <= Layout.Footer.Box.Top);
        Assert.InRange(hint.Left, 0, RightColumnLeft);
        Assert.InRange(hint.Right, 0, RightColumnLeft);
    }

    // --- score ----------------------------------------------------------------

    [Theory]
    [InlineData(40f)]
    [InlineData(294f)]
    [InlineData(359f)]
    public void Score_WithTrophy_ShouldCentreBothAsOneGroup(float width)
    {
        var place = Layout.Score.Place(width, trophy: true);

        var trophy = place.Trophy!.Value;
        float left = trophy.Left;
        float right = place.TextLeft.X + width;
        Assert.InRange((left + right) / 2f, Layout.Score.Text.Anchor.X - 1f, Layout.Score.Text.Anchor.X + 1f);
        Assert.True(trophy.Right < place.TextLeft.X);
        Assert.Equal(Layout.Score.Text.Anchor.Y, place.TextLeft.Y);
    }

    [Fact]
    public void Score_WithoutTrophy_ShouldCentreTheNumberAlone()
    {
        var place = Layout.Score.Place(294f, trophy: false);

        Assert.Null(place.Trophy);
        Assert.Equal(Layout.Score.Text.Anchor.X, place.TextLeft.X + 147f, 3);
    }

    [Fact]
    public void Score_HighestValue_ShouldFitWithoutBeingNarrowed()
    {
        var label = Fit(Fonts(), Layout.Score.Text, "9,999,999");

        Assert.Equal("9,999,999", label.Run.Text);
        Assert.Equal(label.Run.Scale.Y, label.Run.Scale.X);
    }

    [Fact]
    public void Score_Style_ShouldBeGoldForAClearAndPinkForAFailedRun()
    {
        var gold = Layout.Score.Stops(failed: false);
        var pink = Layout.Score.Stops(failed: true);

        Assert.Equal(Color.White, gold[0].Color);
        Assert.Equal(Color.White, pink[0].Color);
        Assert.True(gold[^1].Color.G > gold[^1].Color.B, "a clear's score ends in gold");
        Assert.True(pink[^1].Color.B > pink[^1].Color.G, "a failed run's score ends in pink");
        foreach (var stops in new[] { gold, pink })
            Assert.Equal(stops.Select(stop => stop.At).OrderBy(at => at), stops.Select(stop => stop.At));
        Assert.NotEqual(Layout.Score.Copies(failed: false), Layout.Score.Copies(failed: true));
    }

    // --- judgment rows --------------------------------------------------------

    [Fact]
    public void Rows_ShouldStandBelowThePlayerAboveTheFactsWithoutTouching()
    {
        var fonts = Fonts();
        var player = Ink(Layout.PlayerRow.Name, Fit(fonts, Layout.PlayerRow.Name, "GUEST"));
        var boxes = Enumerable.Range(0, Layout.Rows.RowCount).Select(Layout.Rows.Box).ToList();

        Assert.Equal(5, boxes.Count);
        Assert.True(player.Bottom <= boxes[0].Top);
        for (int i = 1; i < boxes.Count; i++)
            Assert.True(boxes[i].Top > boxes[i - 1].Bottom);
        Assert.True(boxes[^1].Bottom < Layout.Facts.Box.Top);
    }

    [Fact]
    public void Rows_Texts_ShouldStayInTheirColumnsOfTheRow()
    {
        var fonts = Fonts();
        for (int i = 0; i < Layout.Rows.RowCount; i++)
        {
            var row = Layout.Rows.Box(i);
            var label = Ink(Layout.Rows.Label(i), Fit(fonts, Layout.Rows.Label(i), "PERFECT"));
            var count = Ink(Layout.Rows.Count(i), Fit(fonts, Layout.Rows.Count(i), "99,999"));
            var percent = Ink(Layout.Rows.Percent(i), Fit(fonts, Layout.Rows.Percent(i), "100.0%"));
            var track = Layout.Rows.BarFill(i, 1.0);

            Assert.True(label.Right < track.Left, $"label {label} runs into the bar {track}");
            Assert.True(track.Right < count.Left, $"bar {track} runs into the count {count}");
            Assert.True(count.Right < percent.Left, $"count {count} runs into the percentage {percent}");
            foreach (var part in new[] { label, count, percent, track })
                Assert.True(row.Contains(part), $"{part} leaves row {row}");
        }
    }

    [Theory]
    [InlineData(JudgementType.Perfect, 170f, 200f)] // cyan
    [InlineData(JudgementType.Great, 290f, 335f)]   // pink
    [InlineData(JudgementType.Good, 120f, 160f)]    // green
    [InlineData(JudgementType.Poor, 30f, 55f)]      // gold
    [InlineData(JudgementType.Miss, 340f, 360f)]    // red
    public void Rows_EachJudgment_ShouldHaveItsOwnColour(JudgementType judgement, float fromHue, float toHue)
    {
        int row = (int)judgement;

        Assert.InRange(Hue(Layout.Rows.Tint(row)), fromHue, toHue);
        Assert.Equal(Layout.Rows.Tint(row), Layout.Rows.Label(row).Color);
    }

    [Fact]
    public void BarWidth_ShouldFollowTheShare()
    {
        int full = Layout.Rows.BarWidth(1.0);

        Assert.Equal(0, Layout.Rows.BarWidth(0));
        Assert.Equal(full / 2, Layout.Rows.BarWidth(0.5));
        Assert.Equal(full / 5, Layout.Rows.BarWidth(0.2));
        Assert.Equal(full, Layout.Rows.BarWidth(1.5));
        Assert.Equal(0, Layout.Rows.BarWidth(-1));
        Assert.Equal(Layout.Rows.BarWidth(0.25), Layout.Rows.BarFill(2, 0.25).Width);
        // The shortest bar stays as short as its share, whatever its glow needs.
        Assert.Equal(1, Layout.Rows.BarFill(0, 1.0 / full).Width);
    }

    [Fact]
    public void Glow_NoBar_ShouldDrawNothing()
    {
        Assert.Empty(Layout.Rows.Glow(new Rectangle(737, 270, 0, 9)));
    }

    // Each end of the glow art is 24 px wide, 12 of them beyond the bar.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(250)]
    public void Glow_AnyBarLength_ShouldReachTheSameDistanceBeyondBothEnds(int length)
    {
        var bar = new Rectangle(737, 270, length, 9);

        var slices = Layout.Rows.Glow(bar);

        var glow = slices.Select(slice => slice.Destination).Aggregate(Rectangle.Union);
        Assert.Equal(new Rectangle(bar.X - 12, bar.Y - 12, length + 24, 33), glow);
        Assert.Equal(glow.Width, slices.Sum(slice => slice.Destination.Width));
        foreach (var slice in slices)
        {
            Assert.True(slice.Destination.Width > 0, $"empty or negative slice {slice}");
            Assert.True(slice.Source.Width > 0);
            Assert.InRange(slice.Source.Left, 0, 52);
            Assert.InRange(slice.Source.Right, 0, 52);
        }
        // The soft outer edges of the art are kept, however short the bar is.
        Assert.Equal(0, slices[0].Source.Left);
        Assert.Equal(52, slices[^1].Source.Right);
        Assert.Equal(slices[0].Destination.Width, slices[0].Source.Width);
        Assert.Equal(slices[^1].Destination.Width, slices[^1].Source.Width);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(23)]
    public void Glow_OddShortBar_ShouldGiveTheSparePixelToAnEndAndDrawNoMiddle(int length)
    {
        var slices = Layout.Rows.Glow(new Rectangle(737, 270, length, 9));

        // The middle of the art is at full strength: between two cut ends it stands out.
        Assert.Equal(2, slices.Count);
        Assert.Equal(1, slices[0].Destination.Width - slices[1].Destination.Width);
    }

    [Fact]
    public void Glow_LongerThanBothEnds_ShouldStretchTheMiddleBetweenWholeEnds()
    {
        var slices = Layout.Rows.Glow(new Rectangle(737, 270, 25, 9));

        Assert.Equal(new[] { 24, 1, 24 }, slices.Select(slice => slice.Destination.Width));
    }

    [Fact]
    public void Glow_ShorterThanBothEnds_ShouldCutEachEndToHalf()
    {
        var slices = Layout.Rows.Glow(new Rectangle(737, 270, 10, 9));

        Assert.Equal(17, slices[0].Destination.Width);
        Assert.Equal(17, slices[^1].Destination.Width);
    }

    // --- facts ----------------------------------------------------------------

    [Theory]
    [InlineData(10f, 10f, 10f)]
    [InlineData(51f, 94f, 77f)]
    [InlineData(148f, 148f, 148f)]
    public void Facts_Cells_ShouldHoldComboSkillAndNotesFromEdgeToEdge(float combo, float skill, float notes)
    {
        var cells = Layout.Facts.Cells(combo, skill, notes);

        Assert.Equal(new[] { NeonIcon.Combo, NeonIcon.Skill, NeonIcon.Notes }, cells.Select(cell => cell.Icon));
        var rights = new[] { combo, skill, notes }.Select((width, i) => cells[i].ValueLeft.X + width).ToList();
        Assert.True(cells[0].IconBounds.Left > Layout.Facts.Box.Left);
        Assert.True(rights[^1] < Layout.Facts.Box.Right);
        for (int i = 0; i < cells.Count; i++)
        {
            Assert.True(cells[i].IconBounds.Right < cells[i].ValueLeft.X);
            Assert.True(Layout.Facts.Box.Contains(cells[i].IconBounds));
            if (i > 0)
                Assert.True(cells[i].IconBounds.Left > rights[i - 1], $"cell {i} overlaps the one before");
        }
        // The space to spare is shared equally.
        Assert.Equal(cells[1].IconBounds.Left - rights[0], cells[2].IconBounds.Left - rights[1], 0);
    }

    [Fact]
    public void Facts_Values_LargeCounts_ShouldStandWholeInThePanel()
    {
        var fonts = Fonts();
        var labels = new[] { "99,999", "999.99", "99,999" }
            .Select(text => Fit(fonts, Layout.Facts.Value, text))
            .ToList();
        var widths = labels.Select(label => label.Width(Layout.Facts.Value.Spacing)).ToList();

        var cells = Layout.Facts.Cells(widths[0], widths[1], widths[2]);

        for (int i = 0; i < cells.Count; i++)
        {
            // Neither narrowed nor cut.
            Assert.Equal(labels[i].Run.Scale.Y, labels[i].Run.Scale.X);
            var ink = Ink(Layout.Facts.Value with { Anchor = cells[i].ValueLeft }, labels[i]);
            Assert.True(Layout.Facts.Box.Contains(ink), $"value {ink} leaves the panel");
        }
    }

    // --- timing strip ----------------------------------------------------------

    [Fact]
    public void Timing_FastAndSlow_ShouldBeBlueAndPink()
    {
        foreach (var color in new[] { Layout.Timing.FastLabel.Color, Layout.Timing.FastColor })
            Assert.InRange(Hue(color), 170f, 220f);
        foreach (var color in new[] { Layout.Timing.SlowLabel.Color, Layout.Timing.SlowColor })
            Assert.InRange(Hue(color), 320f, 360f);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("5", "1,000")]
    [InlineData("99,999", "3")]
    public void Timing_Arrange_ShouldKeepLabelCountBarCountLabelInOrder(string fast, string slow)
    {
        var fonts = Fonts();

        var timing = Timing(fonts, fast, slow);

        var fastLabel = Ink(timing.FastLabel, Fit(fonts, timing.FastLabel, "FAST"));
        var fastCount = Ink(timing.Fast, Fit(fonts, timing.Fast, fast));
        var slowLabel = Ink(timing.SlowLabel, Fit(fonts, timing.SlowLabel, "SLOW"));
        var slowCount = Ink(timing.Slow, Fit(fonts, timing.Slow, slow));
        Assert.True(fastLabel.Right < fastCount.Left);
        Assert.True(fastCount.Right < timing.Bar.Left);
        Assert.True(timing.Bar.Right < slowLabel.Left);
        Assert.True(slowLabel.Right < slowCount.Left);
        Assert.InRange(slowCount.Right, RightColumnRight - 3, RightColumnRight);
        Assert.True(timing.Bar.Width > 0);
        Assert.InRange(timing.Average.Anchor.X, timing.Bar.Center.X - 1f, timing.Bar.Center.X + 1f);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(0.57)]
    [InlineData(1.0)]
    public void Timing_Split_ShouldCoverTheBarWithFastMarkAndSlow(double fastShare)
    {
        var bar = new Rectangle(646, 626, 486, 6);

        var (fast, mark, slow) = Layout.Timing.Split(bar, fastShare);

        Assert.Equal(bar.Left, fast.Left);
        Assert.Equal(fast.Right, mark.Left);
        Assert.Equal(mark.Right, slow.Left);
        Assert.Equal(bar.Right, slow.Right);
        Assert.InRange(fast.Width, bar.Width * fastShare - 0.5, bar.Width * fastShare + 0.5);
        // The mark shows where the two sides meet, so one side alone has none. Hits
        // that were all at 0 ms arrive as an even split.
        if (fastShare is > 0.0 and < 1.0)
            Assert.InRange(mark.Width, 1, (int)Math.Ceiling(bar.Width * 0.01));
        else
            Assert.Equal(0, mark.Width);
        Assert.InRange(slow.Width, 0, bar.Width);
        if (fastShare == 0.5)
            Assert.Equal(bar.Center.X, mark.Left);
    }

    [Theory]
    [InlineData(1, 1280)]
    [InlineData(1280, 1)]
    public void Timing_Split_WithASingleHitOnOneSide_ShouldStillShowBothSidesAndTheMark(int fastHits, int slowHits)
    {
        var bar = new Rectangle(646, 626, 486, 6);

        var (fast, mark, slow) = Layout.Timing.Split(bar, (double)fastHits / (fastHits + slowHits));

        Assert.True(fast.Width > 0 && mark.Width > 0 && slow.Width > 0, $"{fast} {mark} {slow}");
        Assert.Equal(bar.Width, fast.Width + mark.Width + slow.Width);
    }

    [Fact]
    public void Timing_Plate_ShouldHoldTheAverageAboveTheBarsMiddleAndCoverNothing()
    {
        var fonts = Fonts();
        var timing = Timing(fonts, "99,999", "99,999");
        var label = Fit(fonts, timing.Average, "AVG -999 ms");

        var plate = Layout.Timing.Plate(timing.Average.Anchor, label.Width());

        Assert.True(plate.Contains(Ink(timing.Average, label)));
        Assert.InRange(plate.Center.X, timing.Bar.Center.X - 1, timing.Bar.Center.X + 1);
        Assert.False(plate.Intersects(Layout.Facts.Box), $"plate {plate} covers the facts");
        Assert.False(plate.Intersects(timing.Bar), $"plate {plate} hides the split");
        Assert.True(plate.Bottom <= timing.Bar.Top, $"plate {plate} is not above the bar");
        foreach (var (slot, text) in new[] { (timing.FastLabel, "FAST"), (timing.SlowLabel, "SLOW") })
        {
            var words = Ink(slot, Fit(fonts, slot, text));
            Assert.False(plate.Intersects(words), $"plate {plate} covers {text} {words}");
        }
    }

    // --- badge, rays and footer -------------------------------------------------

    [Fact]
    public void Rank_Art_ShouldSurroundTheBadgeSquareEvenly()
    {
        var art = new Rectangle(Layout.Rank.ArtPosition, new Point(355, 355));

        Assert.Equal(Layout.Rank.Box.Center, art.Center);
    }

    [Fact]
    public void Rays_ShouldBeClippedToTheLeftColumnBetweenHeaderAndFooter()
    {
        var clip = Layout.Rays.Clip;

        Assert.Equal(0, clip.Left);
        Assert.Equal(RightColumnLeft, clip.Right);
        Assert.Equal(Layout.Header.Box.Bottom, clip.Top);
        Assert.Equal(Layout.Footer.Box.Top, clip.Bottom);
    }

    [Fact]
    public void Rays_ShouldTurnSlowlyWithTheElapsedTime()
    {
        Assert.Equal(0f, Layout.Rays.RotationDegrees(0f));
        float oneSecond = Layout.Rays.RotationDegrees(1f);
        Assert.InRange(oneSecond, 0.5f, 15f);
        Assert.Equal(oneSecond * 3f, Layout.Rays.RotationDegrees(3f), 3);
    }

    [Fact]
    public void Jacket_Source_ShouldCoverTheSquarePictureCentred()
    {
        Assert.Equal(new Rectangle(400, 0, 800, 800), Layout.Jacket.Source(1600, 800));
        Assert.Equal(new Rectangle(0, 0, 1, 1), Layout.Jacket.Source(1, 1));
        Assert.Equal(Layout.Jacket.Box.Center, Layout.Jacket.Center.ToPoint());
    }

    [Fact]
    public void Footer_PadsAndIcons_ShouldStandInTheFooterFromLeftToRight()
    {
        var parts = Layout.Footer.Pads.Select(pad => pad.Bounds)
            .Concat(Layout.Footer.Icons.Select(icon => icon.Bounds))
            .OrderBy(bounds => bounds.X)
            .ToList();

        Assert.Equal(new[] { 0, 8, 9 }, Layout.Footer.Pads.Select(pad => pad.Lane));
        Assert.Equal(new[] { NeonIcon.Back, NeonIcon.AllSongs }, Layout.Footer.Icons.Select(icon => icon.Icon));
        foreach (var bounds in parts)
            Assert.True(Layout.Footer.Box.Contains(bounds), $"{bounds} leaves the footer");
        for (int i = 1; i < parts.Count; i++)
            Assert.False(parts[i - 1].Intersects(parts[i]));
    }

    // --- helpers ------------------------------------------------------------------

    private static float Hue(Color color) =>
        System.Drawing.Color.FromArgb(color.R, color.G, color.B).GetHue();

    private static NeonLabel Fit(NeonFontSet fonts, ResultTextSlot slot, string text)
    {
        var label = slot.Fit(fonts, text);
        Assert.NotNull(label);
        return label!.Value;
    }

    private static Rectangle Ink(ResultTextSlot slot, NeonLabel label) => Around(
        NeonText.InkBounds(label, slot.Spacing), label.TopLeft(slot.Anchor, slot.Align, slot.Spacing));

    private static Rectangle Around(NeonInkBounds ink, Vector2 topLeft)
    {
        int left = (int)MathF.Floor(topLeft.X + ink.Left);
        int top = (int)MathF.Floor(topLeft.Y + ink.Top);
        return new Rectangle(
            left, top,
            (int)MathF.Ceiling(topLeft.X + ink.Right) - left,
            (int)MathF.Ceiling(topLeft.Y + ink.Bottom) - top);
    }

    /// <summary>The turned title's ink together with its swoosh.</summary>
    private static Rectangle TitleBox(NeonLabel label)
    {
        var topLeft = label.TopLeft(Layout.Title.Text.Anchor);
        var pivot = Layout.Title.Pivot(label.Width());
        var turn = Matrix.CreateRotationZ(MathHelper.ToRadians(Layout.Title.RotationDegrees));
        var corners = NeonText.GlyphInkBounds(label)
            .SelectMany(glyph => new[]
            {
                new Vector2(glyph.Left, glyph.Top), new Vector2(glyph.Right, glyph.Top),
                new Vector2(glyph.Left, glyph.Bottom), new Vector2(glyph.Right, glyph.Bottom)
            })
            .Select(corner => pivot + Vector2.Transform(topLeft + corner - pivot, turn))
            .ToList();
        var min = corners.Aggregate(Vector2.Min);
        var max = corners.Aggregate(Vector2.Max);
        var ink = Around(new NeonInkBounds(min.X, min.Y, max.X, max.Y), Vector2.Zero);
        return Rectangle.Union(ink, Layout.Title.Swoosh(label.Width()));
    }

    private static ResultTimingPlacement Timing(NeonFontSet fonts, string fast, string slow)
    {
        float Width(ResultTextSlot slot, string text) => Fit(fonts, slot, text).Width(slot.Spacing);

        return Layout.Timing.Arrange(
            Width(Layout.Timing.FastLabel, "FAST"), Width(Layout.Timing.Count, fast),
            Width(Layout.Timing.SlowLabel, "SLOW"), Width(Layout.Timing.Count, slow));
    }
}
