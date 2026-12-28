using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Notation;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

/// <summary>
/// The notation in the measures of the CX Neon Tab strip (DTXCX-102), and what must hold in
/// the measures of both Tab screens.
/// </summary>
[Trait("Category", "Unit")]
public class NotationGeometryTests
{
    private const double Now = 5000;
    private const int LeftCrash = 0x1A, RightCrash = 0x16, HiHat = 0x11, OpenHiHat = 0x18, Snare = 0x12,
        Bass = 0x13, LowTom = 0x15, LeftBass = 0x1C, Pedal = 0x1B;

    /// <summary>Channel, lane and staff height of the ten pads and the open hi-hat in the mockup.</summary>
    public static TheoryData<int, int, float> MockupHeights() => new()
    {
        { LeftCrash, 0, 347f }, { HiHat, 1, 375f }, { OpenHiHat, 1, 375f }, { Pedal, 2, 515f },
        { Snare, 3, 431f }, { 0x14, 4, 403f }, { Bass, 5, 487f }, { 0x15, 6, 417f }, { 0x17, 7, 459f },
        { RightCrash, 8, 361f }, { 0x19, 9, 389f }
    };

    public static TheoryData<bool> BothGeometries() => new() { false, true };

    private static NotationGeometry Geometry(bool neon) => neon ? NotationGeometry.Neon : NotationGeometry.First;

    private static Note NoteOn(int channel, int id = 0) => new() { Id = id, Channel = channel };

    private static NotationHead Head(params Note[] notes) =>
        new(DrumStaffMapping.GetPosition(notes[0].Channel), notes);

    private static NotationEntry Entry(int tick, int ticks, double timeMs, params int[] channels) =>
        new(tick, ticks, timeMs, channels.Select(channel => Head(NoteOn(channel))).ToArray());

    private static NotationMeasure Measure(NotationEntry[] entries, params NotationTuplet[] tuplets) =>
        new(0, 192, entries, tuplets);

    /// <summary>Three triplet slots on one channel from <paramref name="startMs"/> on.</summary>
    private static NotationMeasure Triplet(int channel, int slotTicks, double startMs = Now, double slotMs = 60) =>
        Measure(
            Enumerable.Range(0, 3).Select(i => Entry(i * slotTicks, slotTicks, startMs + i * slotMs, channel)).ToArray(),
            new NotationTuplet(0, 3, slotTicks));

    /// <summary>The ink of a glyph on the screen at <see cref="Now"/>, in its real size.</summary>
    private static (float Left, float Top, float Right, float Bottom) Box(NotationStripGlyphAnchor glyph)
    {
        var metrics = NotationGlyphs.GetMetrics((NotationGlyph)glyph.Glyph);
        float x = (float)NotationStripLayout.ToScreenX(glyph.TimeMs, Now, 100) + glyph.DxPx;
        return (x + metrics.BBoxSW.X * 20, glyph.YPx - metrics.BBoxNE.Y * 20,
            x + metrics.BBoxNE.X * 20, glyph.YPx - metrics.BBoxSW.Y * 20);
    }

    private static (float Left, float Top, float Right, float Bottom) Box(NotationStripRectAnchor rect)
    {
        float left = (float)NotationStripLayout.ToScreenX(rect.TimeMs, Now, 100);
        float right = rect.EndTimeMs is { } end ? (float)NotationStripLayout.ToScreenX(end, Now, 100) : left;
        return (left + rect.StartDxPx, rect.TopPx, right + rect.EndDxPx, rect.TopPx + rect.HeightPx);
    }

    private static IEnumerable<(float Left, float Top, float Right, float Bottom)> Marks(NotationStripMeasureEngraving engraving) =>
        engraving.Glyphs.Select(Box).Concat(engraving.Rects.Select(Box));

    private static bool IsHead(NotationStripGlyphAnchor glyph) => glyph.Notes is { Count: > 0 };

    [Theory]
    [MemberData(nameof(MockupHeights))]
    public void Neon_NoteLegendRowAndBurst_ShouldShareTheMockupHeight(int channel, int lane, float expectedY)
    {
        var measure = Measure(new[] { new NotationEntry(0, 48, Now, new[] { Head(NoteOn(channel, id: 7)) }) });
        var head = NotationStripLayout.EngraveMeasure(measure, NotationGeometry.Neon).Glyphs.Single(IsHead);
        var effects = new TabHitEffects(SkinPalette.Default, TabModeArt.None,
            new NotationChart(new[] { measure }), NotationGeometry.Neon);

        effects.OnJudgement(JudgementType.Perfect, lane, noteRef: 7, channel);

        Assert.Equal(expectedY, head.YPx);
        Assert.Equal(expectedY, TabNeonLayout.PadY(lane));
        Assert.Equal(expectedY, effects.BurstForTesting(lane).Destination.Center.Y, 1f);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(400)]
    public void Neon_Notehead_ShouldBeCentredOnTheMarkerAtItsTime(int speedPercent)
    {
        foreach (int channel in new[] { Snare, HiHat, OpenHiHat })
        {
            var head = NotationStripLayout
                .EngraveMeasure(Measure(new[] { Entry(0, 24, Now, channel) }), NotationGeometry.Neon)
                .Glyphs.Single(IsHead);
            float width = NotationGlyphs.GetMetrics((NotationGlyph)head.Glyph).Width * 20;

            double centre = NotationStripLayout.ToScreenX(head.TimeMs, Now, speedPercent) + head.DxPx + width / 2;

            Assert.Equal(TabNeonLayout.MarkerX, centre, 2);
        }
    }

    [Fact]
    public void Neon_ChordOfDifferentHeads_ShouldCentreTheLowestAndKeepTheOthersNear()
    {
        var heads = NotationStripLayout
            .EngraveMeasure(Measure(new[] { Entry(0, 24, Now, OpenHiHat, Snare, RightCrash) }), NotationGeometry.Neon)
            .Glyphs.Where(IsHead).Select(head => (head.YPx, Box: Box(head))).OrderByDescending(head => head.YPx).ToList();

        Assert.Equal(3, heads.Count);
        Assert.Equal(TabNeonLayout.MarkerX, (heads[0].Box.Left + heads[0].Box.Right) / 2, 2f);
        Assert.Equal(220f, (heads[0].Box.Left + heads[0].Box.Right) / 2, 0.01f);
        Assert.All(heads, head => Assert.Equal(heads[0].Box.Left, head.Box.Left, 0.01f));
        Assert.All(heads, head => Assert.InRange((head.Box.Left + head.Box.Right) / 2, 218f, 222f));
    }

    [Theory]
    [InlineData(192)]
    [InlineData(48)]
    [InlineData(12)]
    public void Neon_Rest_ShouldBeCentredByItsOwnWidth(int ticks)
    {
        var rest = Assert.Single(NotationStripLayout
            .EngraveMeasure(Measure(new[] { Entry(0, ticks, Now) }), NotationGeometry.Neon).Glyphs);

        var box = Box(rest);

        Assert.Equal(220f, (box.Left + box.Right) / 2, 0.01f);
    }

    [Theory]
    [MemberData(nameof(BothGeometries))]
    public void StemFlagAndLedgerLines_ShouldTouchTheirNotehead(bool neon)
    {
        var geometry = Geometry(neon);
        foreach (int channel in new[] { Snare, LeftCrash, OpenHiHat, RightCrash, Pedal })
        {
            foreach (int ticks in new[] { 96, 48, 24, 12, 6, 3 })
            {
                var engraving = NotationStripLayout.EngraveMeasure(
                    Measure(new[] { Entry(0, ticks, Now, channel) }), geometry);
                var head = engraving.Glyphs.Single(IsHead);
                var metrics = NotationGlyphs.GetMetrics((NotationGlyph)head.Glyph);
                var stem = Box(engraving.Rects.Single(rect => rect.HeightPx > 20));

                // The stem starts at the head's own joint, on its right edge.
                Assert.Equal(Box(head).Left + metrics.StemUpSE!.Value.X * 20, stem.Left, 0.01f);
                Assert.Equal(head.YPx - metrics.StemUpSE.Value.Y * 20, stem.Bottom, 0.01f);

                foreach (var flag in engraving.Glyphs.Where(glyph => !IsHead(glyph)))
                {
                    var joint = NotationGlyphs.GetMetrics((NotationGlyph)flag.Glyph).StemUpNW!.Value;
                    Assert.Equal(stem.Left, Box(flag).Left, 0.01f);
                    Assert.Equal(stem.Top, flag.YPx - joint.Y * 20, 0.01f);
                }

                foreach (var ledger in engraving.Rects.Where(rect => rect.HeightPx < 3).Select(Box))
                {
                    Assert.True(ledger.Left < Box(head).Left && ledger.Right > Box(head).Right);
                    Assert.InRange(ledger.Top, head.YPx, head.YPx + geometry.StaffStep);
                }
            }
        }
    }

    [Fact]
    public void Neon_EveryPad_ShouldKeepItsMarksInsideTheStrip()
    {
        foreach (int channel in Enumerable.Range(0x11, 12))
        {
            var measures = new[] { 48, 24, 12, 6, 3 }
                .Select(ticks => Measure(Enumerable.Range(0, 2)
                    .Select(i => Entry(i * ticks, ticks, Now + i * 60, channel)).ToArray()))
                .Concat(new[] { 32, 16, 8, 4, 2 }.Select(slot => Triplet(channel, slot)));
            foreach (var measure in measures)
            {
                Assert.All(Marks(NotationStripLayout.EngraveMeasure(measure, NotationGeometry.Neon)), mark =>
                {
                    Assert.True(mark.Top >= TabNeonLayout.Strip.Top, $"channel {channel:X} top {mark.Top}");
                    Assert.True(mark.Bottom <= TabNeonLayout.Strip.Bottom, $"channel {channel:X} bottom {mark.Bottom}");
                });
            }
        }
    }

    [Theory]
    [InlineData(LeftCrash)]
    [InlineData(RightCrash)]
    [InlineData(HiHat)]
    public void Neon_HighTriplets_ShouldKeepTheNumberBelowTheWordAndClearOfTheBeams(int channel)
    {
        // Quarter, eighth, sixteenth, 32nd and 64th triplets: no beam to four beams.
        foreach (int slot in new[] { 32, 16, 8, 4, 2 })
        {
            var engraving = NotationStripLayout.EngraveMeasure(Triplet(channel, slot), NotationGeometry.Neon);
            var number = Box(engraving.Glyphs.Single(glyph => glyph.Glyph == (char)NotationGlyph.Tuplet3));
            var above = engraving.Rects.Where(rect => rect.HeightPx > 2).Select(Box).ToList();
            float headTop = engraving.Glyphs.Where(IsHead).Select(Box).Min(head => head.Top);

            Assert.True(number.Top >= 262.99f, $"slot {slot}: number at {number.Top}");
            Assert.True(number.Bottom < above.Min(mark => mark.Top), $"slot {slot}: number down to {number.Bottom}");
            Assert.All(
                engraving.Rects.Where(rect => rect.EndTimeMs != null).Select(Box),
                beam => Assert.True(beam.Bottom < headTop, $"slot {slot}: beam {beam.Bottom} over head {headTop}"));
        }
    }

    [Theory]
    [InlineData(LeftCrash)]
    [InlineData(RightCrash)]
    public void Neon_WordAtItsLargest_ShouldTouchNoMarkOfThreeTriplets(int channel)
    {
        // Three eighth-note triplets at 120 BPM; the first note is due now.
        var word = TabNeonLayout.WordBounds(1.15f);
        foreach (int group in new[] { 0, 1, 2 })
        {
            var engraving = NotationStripLayout.EngraveMeasure(
                Triplet(channel, 16, Now + group * 500, 500 / 3.0), NotationGeometry.Neon);

            Assert.All(Marks(engraving), mark => Assert.False(
                mark.Left < word.Right && mark.Right > word.Left && mark.Top < word.Bottom && mark.Bottom > word.Top,
                $"mark at {mark}"));
        }
        Assert.InRange(word.Bottom, 260f, 263f);
    }

    [Theory]
    [MemberData(nameof(MockupHeights))]
    public void Neon_NoteheadAndBurst_ShouldHaveTheColourOfTheirPad(int channel, int lane, float _)
    {
        Color expected = TabNeonLayout.PadColors[lane];

        Assert.Equal(expected, TabNeonLayout.NoteColor(channel, colorCodeLeftBass: false));
        Assert.Equal(expected, TabNeonLayout.NoteColor(channel, colorCodeLeftBass: true));
        Assert.Equal(expected, Burst(lane, channel, colorCodeLeftBass: false));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 5)]
    public void Neon_LeftBass_ShouldFollowTheLbdGraphicsOption(bool colorCodeLeftBass, int colorLane)
    {
        Color expected = TabNeonLayout.PadColors[colorLane];

        Assert.Equal(expected, TabNeonLayout.HeadColor(new[] { NoteOn(LeftBass) }, colorCodeLeftBass));
        Assert.Equal(expected, Burst(2, LeftBass, colorCodeLeftBass));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Neon_LeftBassWithBassDrum_ShouldShareTheBassHeadButBurstInItsOwnColour(bool bassFirst)
    {
        var notes = bassFirst
            ? new[] { NoteOn(Bass, 1), NoteOn(LeftBass, 2) }
            : new[] { NoteOn(LeftBass, 2), NoteOn(Bass, 1) };

        Assert.Equal(TabNeonLayout.PadColors[5], TabNeonLayout.HeadColor(notes, colorCodeLeftBass: false));
        Assert.Equal(TabNeonLayout.PadColors[5], Burst(5, Bass, colorCodeLeftBass: false));
        Assert.Equal(TabNeonLayout.PadColors[2], Burst(2, LeftBass, colorCodeLeftBass: false));
    }

    [Fact]
    public void Neon_BurstOfAnUnknownNote_ShouldHaveTheColourOfItsPad() =>
        Assert.Equal(TabNeonLayout.PadColors[8], Burst(8, channel: 0, colorCodeLeftBass: false));

    [Fact]
    public void Neon_NewerBurstOnAPad_ShouldTakeItsOwnColour()
    {
        var effects = Effects(colorCodeLeftBass: true);

        effects.OnJudgement(JudgementType.Perfect, 2, channel: Pedal);
        effects.OnJudgement(JudgementType.Perfect, 2, channel: LeftBass);

        Assert.Equal(TabNeonLayout.PadColors[5], effects.BurstForTesting(2).Tint);
    }

    [Fact]
    public void First_Burst_ShouldKeepTheColourOfThePalettesPad()
    {
        var effects = new TabHitEffects(SkinPalette.Default, TabModeArt.None, new NotationChart(Array.Empty<NotationMeasure>()));

        effects.OnJudgement(JudgementType.Perfect, 2, channel: LeftBass);

        Assert.Equal(SkinPalette.Default.LaneColor(2), effects.BurstForTesting(2).Tint);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ink_ShouldAskForTheColourOfNoteheadsOnly(bool coloured)
    {
        var chart = new NotationChart(new[] { Measure(new[] { Entry(0, 192, Now, Snare) }), Measure(new[] { Entry(0, 192, Now + 2000) }) });

        var drawn = DrawnGlyphs(chart, coloured ? _ => Color.Red : null);

        Assert.Equal(new[]
        {
            (((char)NotationGlyph.NoteheadWhole).ToString(), coloured ? Color.Red : Color.White),
            (((char)NotationGlyph.RestWhole).ToString(), Color.White)
        }, drawn.Select(glyph => (glyph.Text, glyph.Color)));
    }

    /// <summary>
    /// Heads one staff step apart overlap, and the stage's batch sorts equal depths by chance.
    /// </summary>
    [Fact]
    public void Ink_ColouredHeads_ShouldEachHaveTheirOwnDepth()
    {
        var chart = new NotationChart(new[]
        {
            Measure(new[] { Entry(0, 192, Now, Snare, LowTom) }), Measure(new[] { Entry(0, 192, Now + 2000, Snare, LowTom) })
        });

        var depths = DrawnGlyphs(chart, _ => Color.Red).Select(glyph => glyph.Depth).ToList();

        Assert.Equal(4, depths.Count);
        Assert.Equal(depths.OrderByDescending(depth => depth), depths);
        Assert.Equal(depths.Distinct(), depths);
        Assert.All(DrawnGlyphs(chart, null), glyph => Assert.Equal(
            PerformanceUILayout.NotationStrip.DepthGlyphs, glyph.Depth));
    }

    [Theory]
    [InlineData(1290, true)]
    [InlineData(1310, false)]
    public void Ink_FirstNoteOfAMeasure_ShouldShowAsSoonAsItsHeadReachesTheStrip(int centreX, bool shown)
    {
        double timeMs = Now + (centreX - TabNeonLayout.MarkerX) / 0.38;
        var chart = new NotationChart(new[] { Measure(new[] { Entry(0, 192, Now) }), Measure(new[] { Entry(0, 192, timeMs, Snare) }) });

        var drawn = DrawnGlyphs(chart, null, secondMeasureMs: timeMs);

        Assert.Equal(shown, drawn.Any(glyph => glyph.Text == ((char)NotationGlyph.NoteheadWhole).ToString()));
    }

    /// <summary>What the ink writes of two whole measures; a whole note needs no white pixel or device.</summary>
    private static List<(string Text, Color Color, float Depth)> DrawnGlyphs(
        NotationChart chart, Func<IReadOnlyList<Note>, Color>? headColor, double secondMeasureMs = Now + 2000)
    {
        var font = new Mock<IFont>();
        font.SetupGet(f => f.LineSpacing).Returns(322f);
        var drawn = new List<(string, Color, float)>();
        font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback((SpriteBatch _, string text, Vector2 _, Color color, float _, Vector2 _, Vector2 _, SpriteEffects _, float depth) =>
                drawn.Add((text, color, depth)));
        var lines = new[] { Now, secondMeasureMs, secondMeasureMs + 2000 }.Select((ms, i) => new MeasureLine { Bar = i, TimeMs = ms }).ToArray();
        var ink = new NotationInk(font.Object, chart, lines, NotationGeometry.Neon);
#pragma warning disable SYSLIB0050
        var batch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));
#pragma warning restore SYSLIB0050

        ink.DrawNotes(batch, null!, Now, 100, Color.White, headColor);
        return drawn;
    }

    private static TabHitEffects Effects(bool colorCodeLeftBass) => new(
        SkinPalette.Default, TabModeArt.None, new NotationChart(Array.Empty<NotationMeasure>()), NotationGeometry.Neon,
        (lane, channel) => TabNeonLayout.BurstColor(lane, channel, colorCodeLeftBass));

    private static Color Burst(int lane, int channel, bool colorCodeLeftBass)
    {
        var effects = Effects(colorCodeLeftBass);
        effects.OnJudgement(JudgementType.Perfect, lane, channel: channel);
        return effects.BurstForTesting(lane).Tint;
    }
}
