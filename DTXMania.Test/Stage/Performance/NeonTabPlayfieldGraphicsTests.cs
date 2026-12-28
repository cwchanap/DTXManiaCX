#nullable enable

using System;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Notation;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;
using static DTXMania.Test.Stage.Performance.NeonGraphicsRig;
using Layout = DTXMania.Game.Lib.UI.Layout.TabNeonLayout;

namespace DTXMania.Test.Stage.Performance;

/// <summary>
/// The CX Neon Tab screen (DTXCX-102) drawn on a real device with the bundled skin, in the
/// stage's draw order. <see cref="NeonGraphicsRig"/> can save the frames.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonTabPlayfieldGraphicsTests
{
    // The mockup's moment: measure 97 of 163 at 176 BPM, on the first note.
    private const double EighthMs = 30_000.0 / 176;
    private const double SongMs = 96 * 8 * EighthMs;
    private const double TotalMs = 222_000;

    private static readonly int[] Channels = { 0x1A, 0x11, 0x1B, 0x12, 0x14, 0x13, 0x15, 0x17, 0x16, 0x19 };

    [GraphicsFact]
    public void MockupMoment_ShouldDrawWithoutLeavingABatchOrAChangedRenderTarget()
    {
        using var rig = new Rig();
        using var playfield = rig.MockupMoment();
        rig.Device.SetRenderTarget(rig.Frame);

        playfield.DrawColumns(rig.Batch, MockupFrame());

        Assert.Same(rig.Frame, Assert.Single(rig.Device.GetRenderTargets()).RenderTarget);
        // Begin throws when the step left a batch open.
        rig.Batch.Begin();
        rig.Batch.End();
        rig.Device.SetRenderTarget(null);

        var pixels = rig.Render(playfield, MockupFrame(), null);
        rig.Save("Tab-mockup-720.png");
        // A beam, the ink of a snare head and an unlit life segment are there.
        Assert.True(At(pixels, 370, 293).R > 180);
        Assert.True(Near(At(pixels, 350, 431), Layout.HeadColor(new[] { new Note { LaneIndex = 3, Channel = 0x12 } }, false)));
        Assert.True(At(pixels, 1024, 181).B < 130);
        Assert.Empty(rig.Log);
    }

    [GraphicsFact]
    public void PadNamesAndWhiteNotes_ShouldChangeTheLegendAndTheHeads()
    {
        using var rig = new Rig();
        using var plain = rig.MockupMoment();
        var icons = rig.Render(plain, MockupFrame(), null);
        using var named = rig.MockupMoment(new ConfigData { ShowTabPadNames = true });
        var names = rig.Render(named, MockupFrame(), null);
        rig.Save("Tab-mockup-names-720.png");
        using var white = rig.MockupMoment(new ConfigData { ColorTabNotes = false });
        var ink = rig.Render(white, MockupFrame(), null);
        rig.Save("Tab-mockup-white-notes-720.png");

        Assert.NotEqual(Crop(icons, Layout.Legend), Crop(names, Layout.Legend));
        var head = new Rectangle(343, 424, 14, 14);
        Assert.Equal(Crop(icons, head), Crop(names, head));
        Assert.True(Near(At(ink, 350, 431), Layout.Ink));
    }

    [GraphicsFact]
    public void ChartVideo_ShouldShowInHeaderAndFooterAndNotInTheStrip()
    {
        using var rig = new Rig();
        using var playfield = rig.MockupMoment();

        var still = rig.Render(playfield, MockupFrame(), null);
        var video = rig.Render(playfield, MockupFrame(), null, videoColour: Color.Lime);
        rig.Save("Tab-video-720.png");

        Assert.True(At(video, 620, 60).G > At(still, 620, 60).G + 40);
        Assert.True(At(video, 640, 700).G > At(still, 640, 700).G + 10);
        var strip = new Rectangle(0, Layout.Strip.Top + 6, 1280, Layout.Strip.Height - 12);
        Assert.Equal(Crop(still, strip), Crop(video, strip));
    }

    [GraphicsFact]
    public void DeviceReset_ShouldReplaceTheTitleTexture()
    {
        using var rig = new Rig();
        var playfield = rig.MockupMoment();
        var first = TitleTarget<NeonTabHud>(playfield);

        rig.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        playfield.Update(0.016, false);
        var second = TitleTarget<NeonTabHud>(playfield);

        Assert.True(first.IsDisposed);
        Assert.False(second.IsDisposed);
        playfield.Dispose();
        Assert.True(second.IsDisposed);
        Assert.Empty(rig.Log);
    }

    [GraphicsFact]
    public void MeasureNumber_ShouldPassBelowTheLegend()
    {
        // The barline of measure 97 has gone by: half of its number is behind the legend column.
        using var rig = new Rig { SongMs = SongMs + 80 };
        using var with = rig.MockupMoment(play: false);
        using var without = rig.Create(chart: Empty());
        var column = Layout.Legend;
        var number = new Rectangle(column.Right, 532, 16, 14);

        var numbered = rig.Render(with, MockupFrame(), null);
        rig.Save("Tab-number-at-legend-720.png");
        var bare = rig.Render(without, MockupFrame(), null);

        Assert.NotEqual(Crop(bare, number), Crop(numbered, number));
        Assert.Equal(Crop(bare, column), Crop(numbered, column));
    }

    [GraphicsFact]
    public void EveryPad_ShouldDrawItsNoteLegendRowAndBurstAtOneHeight()
    {
        using var rig = new Rig { SongMs = 0 };
        for (int lane = 0; lane < 10; lane++)
        {
            var chart = NeonPlayfieldRig.TabChart((lane, 0, 0, Channels[lane]), (lane, 0, 48, Channels[lane]));
            using var playfield = rig.Create(new ConfigData { ShowTabPadNames = true }, chart);
            var none = rig.Render(playfield, MockupFrame(), null);
            playfield.OnJudgement(new JudgementEvent(1, lane, 12, JudgementType.Great, Channels[lane]), MockupFrame(), true);
            playfield.Update(0.05, true);
            var pixels = rig.Render(playfield, MockupFrame(), null);
            rig.Save($"Tab-lane-{lane}-720.png");

            var plate = Layout.LitPlateBounds(lane, true);
            Assert.NotEqual(Crop(none, plate), Crop(pixels, plate));
            int y = plate.Center.Y;
            // The burst is centred on the marker at the row's height.
            var burst = playfield.Effects.BurstForTesting(lane).Destination;
            Assert.InRange(burst.Center.Y, y - 3, y + 3);
            Assert.InRange(burst.Center.X, 218, 222);
            // The second note, half a measure later, stands at that height too.
            var head = new Rectangle(220 + (int)(1000 / 2 * 0.38 * 1) - 12, y - 11, 24, 22);
            var bare = new Rectangle(head.X + 60, head.Y, head.Width, head.Height);
            Assert.NotEqual(Crop(none, bare), Crop(none, head));
        }
    }

    [GraphicsFact]
    public void OverlappingHeads_ShouldLookTheSameInEveryChord()
    {
        // Snare and low tom stand one step apart, so their heads overlap. At 120 BPM two
        // eighths are exactly 95 px apart.
        using var rig = new Rig { SongMs = 2000 };
        var chart = NeonPlayfieldRig.TabChart(
            Enumerable.Range(0, 40).SelectMany(eighth => new[]
            {
                (3, eighth / 8, eighth % 8 * 24, 0x12), (6, eighth / 8, eighth % 8 * 24, 0x15)
            }).ToArray());
        using var playfield = rig.Create(chart: chart);

        var pixels = rig.Render(playfield, new PerformanceFrameState { TotalMs = TotalMs }, new ChartManager(chart));
        rig.Save("tab-overlapping-heads.png");

        int top = (int)Layout.PadY(6) - 12;
        var chords = Enumerable.Range(1, 10)
            .Select(i => Crop(pixels, new Rectangle(Layout.MarkerX + 95 * i - 16, top, 32, 38)))
            .Select(chord => (
                Snare: chord.Count(pixel => pixel == Layout.PadColors[3]),
                LowTom: chord.Count(pixel => pixel == Layout.PadColors[6])))
            .ToList();
        Assert.True(chords[0].Snare > 0 && chords[0].LowTom > 0);
        Assert.All(chords, chord => Assert.Equal(chords[0], chord));
    }

    [GraphicsTheory]
    [InlineData(JudgementType.Perfect)]
    [InlineData(JudgementType.Great)]
    [InlineData(JudgementType.Good)]
    [InlineData(JudgementType.Poor)]
    [InlineData(JudgementType.Miss)]
    public void Word_ShouldDrawLargeAndSettled(JudgementType type)
    {
        using var rig = new Rig();
        using var playfield = rig.MockupMoment(play: false);
        var none = rig.Render(playfield, MockupFrame(), null);
        playfield.OnJudgement(new JudgementEvent(1, 3, -22, type, 0x12), MockupFrame(), true);

        var fresh = rig.Render(playfield, MockupFrame(), null);
        rig.Save($"Tab-word-{type}-fresh-720.png");
        playfield.Update(0.13, true);
        var settled = rig.Render(playfield, MockupFrame(), null);
        rig.Save($"Tab-word-{type}-720.png");

        var (left, top, right, bottom) = Layout.WordBounds(1f);
        var box = new Rectangle((int)left, (int)top, (int)(right - left), (int)(bottom - top));
        Assert.NotEqual(Crop(none, box), Crop(fresh, box));
        Assert.NotEqual(Crop(fresh, box), Crop(settled, box));
    }

    [GraphicsFact]
    public void ExtremeValues_ShouldDrawAtTheirWidest()
    {
        using var rig = new Rig();
        using var playfield = rig.MockupMoment(
            new ConfigData { ScrollSpeed = 200 }, play: true,
            title: "とても長い曲名のテスト：銀河を駆ける流星群のアンセム (Extended Celestial Mix)",
            artist: "Signal Coast featuring The Very Long Named Orchestra of the Northern Sky",
            difficulty: "ULTIMATE EXTENDED MASTER PLUS", level: 999);
        var frame = new PerformanceFrameState
        {
            Score = 1_000_000,
            Combo = 9999,
            MaxCombo = 9999,
            Life = 1f,
            Achievement = 100,
            StatusPerfectCount = 9999,
            StatusGreatCount = 9999,
            StatusGoodCount = 9999,
            StatusPoorCount = 9999,
            StatusMissCount = 9999,
            FastCount = 9999,
            SlowCount = 9999,
            Progress = 1f,
            ElapsedMs = 5_999_000,
            TotalMs = 5_999_000,
            Position = new ChartPosition(999, 999, 999, 999, 100)
        };

        rig.Render(playfield, frame, null);
        rig.Save("Tab-extremes-720.png");

        Assert.Equal(9999, playfield.ShownCombo);
        Assert.Empty(rig.Log);
    }

    private static ParsedChart Empty() => new("empty.dtx") { Bpm = 176 };

    private static PerformanceFrameState MockupFrame() => new()
    {
        Score = 597_650,
        Combo = 388,
        MaxCombo = 388,
        Life = 0.92f,
        Achievement = 58.87,
        StatusPerfectCount = 634,
        StatusGreatCount = 29,
        StatusGoodCount = 6,
        StatusPoorCount = 2,
        StatusMissCount = 1,
        FastCount = 12,
        SlowCount = 9,
        Progress = (float)(SongMs / TotalMs),
        ElapsedMs = SongMs,
        TotalMs = TotalMs,
        Position = new ChartPosition(176, 176, 97, 163, 100)
    };

    private sealed class Rig : NeonGraphicsRig
    {
        public Rig() => SongMs = NeonTabPlayfieldGraphicsTests.SongMs;

        public NeonTabPlayfield Create(
            ConfigData? config = null, ParsedChart? chart = null, string title = "Solar Veil",
            string artist = "Signal Coast", string difficulty = "extreme", int level = 735)
        {
            config ??= new ConfigData();
            chart ??= MockupChart();
            return NeonTabPlayfield.TryCreate(
                    Resources, Device, Graphics.Object, Song(title, artist, difficulty, level), 0, config,
                    config.ShowCombo, config.AutoPlayLanes, chart, NotationChartBuilder.Build(chart), Logger)
                ?? throw new InvalidOperationException("The bundled skin gave no Tab screen.");
        }

        /// <param name="play">Whether the chord on the marker was just hit.</param>
        public NeonTabPlayfield MockupMoment(
            ConfigData? config = null, bool play = true, string title = "Solar Veil",
            string artist = "Signal Coast", string difficulty = "extreme", int level = 735)
        {
            var chart = MockupChart();
            var playfield = Create(config, chart, title, artist, difficulty, level);
            if (!play)
                return playfield;
            foreach (var note in chart.Notes.Where(note => Math.Abs(note.TimeMs - SongMs) < 1))
            {
                playfield.OnJudgement(
                    new JudgementEvent(note.Id, note.LaneIndex, 0, JudgementType.Perfect, note.Channel),
                    MockupFrame(), false);
            }
            playfield.Update(0.06, true);
            playfield.Update(0.06, true);
            return playfield;
        }

        /// <summary>The four measures that the mockup repeats; pad 10 is the open hi-hat.</summary>
        private static ParsedChart MockupChart()
        {
            int[][][] measures =
            {
                new[] { new[] { 8, 5 }, new[] { 1 }, new[] { 1, 3 }, new[] { 1 }, new[] { 1, 5 }, new[] { 1, 5 }, new[] { 1, 3 }, new[] { 10 } },
                new[] { new[] { 9, 5 }, new[] { 9 }, new[] { 3, 9 }, new[] { 9 }, new[] { 4 }, new[] { 6 }, new[] { 7 }, new[] { 3, 5 } },
                new[] { new[] { 0, 5 }, new[] { 1 }, new[] { 3, 1 }, new[] { 1, 2 }, new[] { 1, 5 }, new[] { 10 }, new[] { 3 }, new[] { 7 } },
                new[] { new[] { 1, 5 }, new[] { 1 }, new[] { 3, 1 }, new[] { 1 }, new[] { 4 }, new[] { 3 }, new[] { 6 }, new[] { 7, 5 } }
            };
            var chart = new ParsedChart("solar.dtx") { Bpm = 176 };
            for (int bar = 92; bar < 104; bar++)
            {
                for (int eighth = 0; eighth < 8; eighth++)
                {
                    foreach (int pad in measures[bar % 4][eighth])
                    {
                        chart.AddNote(pad == 10
                            ? new Note(1, bar, eighth * 24, 0x18, "01")
                            : new Note(pad, bar, eighth * 24, Channels[pad], "01"));
                    }
                }
            }
            chart.FinalizeChart();
            for (int i = 0; i < chart.Notes.Count; i++)
                chart.Notes[i].Id = i + 1;
            return chart;
        }
    }
}
