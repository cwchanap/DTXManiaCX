#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Notation;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;
using Layout = DTXMania.Game.Lib.UI.Layout.TabNeonLayout;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class NeonTabPlayfieldTests
{
    private const string Unavailable = "CX Neon Tab screen unavailable";

    public static IEnumerable<object[]> ArtFiles() =>
        NeonSkinMock.TabArtFiles().Select(path => new object[] { path });

    private static PerformanceFrameState Frame(int combo = 0, int perfect = 0, float progress = 0, double elapsedMs = 0) =>
        new()
        {
            Combo = combo,
            StatusPerfectCount = perfect,
            TotalMs = 60_000,
            Progress = progress,
            ElapsedMs = elapsedMs
        };

    private static JudgementEvent Judged(
        int lane, JudgementType type, int channel = 0, int note = 0, double deltaMs = -21.6) =>
        new(note, lane, type == JudgementType.Miss ? 200 : deltaMs, type, channel);

    #region Creation

    [Fact]
    public void TryCreate_WithoutADeviceOrEffectPictures_ShouldMakeATabPlayfieldOverTheWholeWidth()
    {
        var rig = new NeonPlayfieldRig();

        using var playfield = rig.CreateTab();

        Assert.NotNull(playfield);
        Assert.Equal(DrumsNoteDisplayStyle.Tab, playfield.Mode);
        Assert.Equal((0, 1280), ((IPerformancePlayfield)playfield).LaneArea);
        Assert.True(((IPerformancePlayfield)playfield).ShowsScrollSpeed);
        Assert.Empty(rig.Skin.Log);
    }

    [Theory]
    [MemberData(nameof(ArtFiles))]
    public void TryCreate_WithAMissingFile_ShouldReturnNullWithOneLogLineAndNothingHeld(string missing) =>
        AssertRefused(new NeonSkinMock { Missing = missing });

    [Theory]
    [InlineData(TexturePath.NeonPlayIcons, 80, 28)]
    [InlineData(TexturePath.NeonPlayTabLegend, 1000, 400)]
    [InlineData(TexturePath.NeonPlayTabJudgements, 900, 106)]
    [InlineData(TexturePath.NeonPlayTabCombo, 720, 168)]
    [InlineData(TexturePath.NeonPlayTabParts, 1000, 151)]
    public void TryCreate_WithASheetThatIsTooSmall_ShouldReturnNullWithOneLogLineAndNothingHeld(
        string path, int width, int height)
    {
        var skin = new NeonSkinMock();
        skin.Sizes[path] = new Point(width, height);

        AssertRefused(skin);
    }

    [Fact]
    public void TryCreate_WithAMissingFont_ShouldReturnNullWithOneLogLineAndNothingHeld() =>
        AssertRefused(new NeonSkinMock { MissingFont = ("KaushanScript", 42) });

    [Fact]
    public void TryCreate_WithAnIncompleteNotationFont_ShouldReturnNullWithOneLogLineAndNothingHeld() =>
        AssertRefused(new NeonSkinMock { IncompleteNotationFont = true });

    [Fact]
    public void TryCreate_WhenBuildingFails_ShouldReturnNullWithOneLogLineAndNothingHeld() =>
        AssertRefused(new NeonSkinMock { UnreadablePadPixels = true });

    private static void AssertRefused(NeonSkinMock skin)
    {
        Assert.Null(new NeonPlayfieldRig { Skin = skin }.CreateTab());

        Assert.Contains(Unavailable, Assert.Single(skin.Log));
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Dispose_ShouldReleaseEverythingAndStopListeningForDeviceResets()
    {
        var rig = new NeonPlayfieldRig();
        rig.Skin.Resources.SetupGet(r => r.CurrentTheme)
            .Returns(SkinTheme.Parse(new[] { $"{TabModeArt.HitBurstKey}=Graphics/burst.png" }));
        var optional = rig.OfferOptionalArt();
        var burst = OfferPicture(rig, "Graphics/burst.png");
        var playfield = rig.CreateTab()!;

        playfield.Dispose();
        playfield.Dispose();

        rig.Skin.AssertNothingHeld();
        burst.Verify(t => t.RemoveReference(), Times.Once);
        optional.Single(art => art.Path == TexturePath.ResultDefaultPreview).Texture
            .Verify(t => t.RemoveReference(), Times.Once);
        rig.Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
    }

    [Fact]
    public void DeviceReset_ShouldMakeTheTitleAgain()
    {
        var rig = new NeonPlayfieldRig();
        int made = 0;
        using var playfield = rig.CreateTab(renderTitle: (_, _) =>
        {
            made++;
            return null;
        })!;
        playfield.Update(0.016, true);
        Assert.Equal(1, made);

        rig.Skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        playfield.Update(0.016, false);

        Assert.Equal(2, made);
    }

    #endregion

    #region Jacket

    [Fact]
    public void Header_ShouldShowTheCoverOnlyForTheChartsOwnJacket()
    {
        var named = Path.Combine(Path.GetTempPath(), "jacket.png");

        Assert.True(CoverDrawn(NeonPlayfieldRig.Node("jacket.png"), readable: named));
        Assert.False(CoverDrawn(NeonPlayfieldRig.Node(), readable: named));
        Assert.False(CoverDrawn(NeonPlayfieldRig.Node("jacket.png"), readable: null));
    }

    private static bool CoverDrawn(SongListNode song, string? readable)
    {
        var rig = new NeonPlayfieldRig();
        var standard = OfferPicture(rig, TexturePath.ResultDefaultPreview);
        var own = readable == null ? null : OfferPicture(rig, readable);
        using var playfield = rig.CreateTab(song: song)!;

        var fade = rig.Base(playfield, TexturePath.NeonPlayTabCoverFade);
        var covers = own == null ? Array.Empty<Drawn>() : NeonPlayfieldRig.Draws(own);

        Assert.Empty(NeonPlayfieldRig.Draws(standard));
        Assert.Equal(fade.Count, covers.Count);
        Assert.All(covers, cover => Assert.Equal(Layout.Cover, cover.Destination));
        Assert.All(fade, part => Assert.Equal(Layout.CoverFade, part.Destination));
        // The default jacket was loaded for the record when the chart has none of its own.
        Assert.Same(fade.Count > 0 ? own!.Object : standard.Object, playfield.JacketForTesting);
        return fade.Count > 0;
    }

    private static Mock<ITexture> OfferPicture(NeonPlayfieldRig rig, string path)
    {
        var picture = new Mock<ITexture>();
        picture.SetupGet(t => t.Width).Returns(100);
        picture.SetupGet(t => t.Height).Returns(100);
        var texture = picture.Object;
        rig.Skin.Resources.Setup(r => r.TryLoadTexture(path, out texture)).Returns(true);
        return picture;
    }

    #endregion

    #region Strip

    [Fact]
    public void DrawBase_ShouldLayTheStripUnderTheNotesAndTheLegendOverThem()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.CreateTab()!;
        float DepthOf(string path) => rig.Base(playfield, path).Max(draw => draw.Depth);

        float background = DepthOf(TexturePath.NeonPlayTabBackground);
        float shade = DepthOf(TexturePath.NeonPlayTabShade);
        float strip = DepthOf(TexturePath.NeonPlayTabStrip);
        float legend = DepthOf(TexturePath.NeonPlayTabLegend);

        // The chart video is drawn at 0.95: over the background, under shade and strip.
        Assert.True(background > 0.95f && shade < 0.95f);
        Assert.True(shade > strip && strip > PerformanceUILayoutDepths.Staff);
        Assert.True(PerformanceUILayoutDepths.Glyphs > legend);
        Assert.True(legend > rig.Base(playfield, TexturePath.PadCaps).Max(pad => pad.Depth));
        Assert.Equal(Layout.StripPicture, Assert.Single(rig.Base(playfield, TexturePath.NeonPlayTabStrip)).Destination);
        Assert.Equal(Layout.Marker, Assert.Single(rig.Base(playfield, TexturePath.NeonPlayTabMarker)).Destination);
    }

    private static class PerformanceUILayoutDepths
    {
        public const float Staff = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.NotationStrip.DepthStaffAndBarlines;
        public const float Glyphs = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.NotationStrip.DepthGlyphs;
    }

    [Fact]
    public void BeatLines_ShouldFollowTheBeatMarkersWithoutTheMeasureStart()
    {
        var chart = new ParsedChart("tempo.dtx") { Bpm = 120 };
        chart.AddNote(new Note(3, 0, 0, 0x12, "01"));
        chart.AddNote(new Note(3, 0, 24, 0x12, "01"));
        chart.TimingMap.SetTempoChange(0, 96, 240.0);
        chart.FinalizeChart();
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.CreateTab(chart: chart)!;

        var white = rig.Base(playfield, "white");

        Assert.Equal(
            new[] { 500.0, 1000.0, 1250.0 }.Select(LineX),
            white.Where(draw => draw.Color == Layout.BeatLineColor).Select(draw => draw.Destination.X).Distinct().Order());
        var barlines = white.Where(draw => draw.Color == Layout.BarlineColor).ToList();
        Assert.Equal(new[] { LineX(0), LineX(1500) }, barlines.Select(line => line.Destination.X).Order());
        Assert.All(barlines, line => Assert.Equal(
            (Layout.BarlineTop, Layout.BarlineBottom), (line.Destination.Top, line.Destination.Bottom)));
    }

    [Theory]
    [InlineData(0x12, 24, 202)] // black head, 23.6 px wide
    [InlineData(0x12, 192, 197)] // whole note, 33.8 px
    [InlineData(0x11, 192, 198)] // whole X, 30.2 px
    public void Barline_ShouldKeepClearOfTheNoteOnTheFirstBeat(int channel, int nextTick, int expectedX)
    {
        var rig = new NeonPlayfieldRig();
        var chart = NeonPlayfieldRig.TabChart((3, 0, 0, channel), (3, 0, nextTick, 0x12));
        using var playfield = rig.CreateTab(chart: chart)!;

        var barline = rig.Base(playfield, "white").Where(draw => draw.Color == Layout.BarlineColor)
            .MinBy(draw => draw.Destination.X).Destination;

        Assert.Equal(expectedX, barline.X);
        var first = NotationStripLayout.EngraveMeasure(
            NotationChartBuilder.Build(chart).Measures[0], NotationGeometry.Neon).Glyphs[0];
        Assert.InRange(Layout.MarkerX + first.DxPx - barline.Right, 3f, 4f);
    }

    [Fact]
    public void MeasureNumbers_ShouldCountTheMeasuresOfTheStatusLineButNotTheClosingBarline()
    {
        var texts = new List<string>();
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { OnMeasureText = texts.Add } };
        var chart = NeonPlayfieldRig.TabChart((3, 0, 0, 0x12), (3, 2, 0, 0x12));

        using var playfield = rig.CreateTab(chart: chart)!;

        Assert.Equal(4, chart.MeasureLines.Count);
        Assert.Equal(
            new[] { "001", "002", "003" },
            texts.Where(text => text.Length == 3 && text.All(char.IsAsciiDigit)).Distinct());
    }

    // 0.38 px per ms at 100%, a little before the marker at its time.
    private static int LineX(double ms) => (int)MathF.Round((float)(220 + 0.38 * ms - Layout.LineLead));

    [Fact]
    public void Strip_ShouldScrollBySpeedAndKeepItsPlaceWhenTheSongStops()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.CreateTab(chart: NeonPlayfieldRig.TabChart((3, 0, 0, 0x12), (3, 0, 24, 0x12)))!;
        int Barline(double ms, bool transport) => rig.Base(playfield, "white", songMs: ms, transport: transport)
            .First(draw => draw.Color == Layout.BarlineColor).Destination.X;
        playfield.OnChartPublished(120, 200);
        Assert.Equal(202, Barline(0, transport: false));

        Assert.Equal(202 - 76, Barline(100, transport: true));
        playfield.DrawColumns(null!, Frame(elapsedMs: 100));

        // Leaving the song sets its clock to 0 while the screen fades.
        Assert.Equal(202 - 76, Barline(0, transport: false));
    }

    #endregion

    #region Legend

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legend_ShouldLightThePlateOfAPlayedPad(bool names)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.CreateTab(new ConfigData { ShowTabPadNames = names })!;
        IEnumerable<Drawn> Lit() => rig.Base(playfield, TexturePath.NeonPlayTabLegend).Skip(1);
        var column = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayTabLegend));
        Assert.Equal((Layout.Legend, (Rectangle?)Layout.LegendSource(names)), (column.Destination, column.Source));

        playfield.OnLaneInput(1);
        playfield.OnAutoHit(5);
        playfield.OnJudgement(Judged(3, JudgementType.Poor), Frame(), false);
        playfield.OnJudgement(Judged(8, JudgementType.Miss), Frame(), false);

        Assert.Equal(
            new[] { 1, 3, 5 }.Select(lane => (Layout.LitPlateBounds(lane, names), (Rectangle?)Layout.LitPlateSource(lane, names))),
            Lit().Select(plate => (plate.Destination, plate.Source)));
        // Their glows overlap, and the stage's batch sorts equal depths by chance.
        Assert.Equal(3, Lit().Select(plate => plate.Depth).Distinct().Count());
        playfield.Update(0.2, false);
        Assert.Empty(Lit());
    }

    [Fact]
    public void Legend_ShouldShowEveryPadPicture()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.CreateTab()!;

        var pads = rig.Base(playfield, TexturePath.PadCaps);

        Assert.Equal(10, pads.Count);
        // They overlap, and a batch sorts equal depths by chance.
        Assert.All(pads.Zip(pads.Skip(1)), pair => Assert.True(pair.First.Depth > pair.Second.Depth));
    }

    #endregion

    #region Word, timing and effects

    [Fact]
    public void Chord_ShouldBurstAtEveryHeightUnderOneWord()
    {
        var chart = NeonPlayfieldRig.TabChart((0, 0, 0, 0x1A), (5, 0, 0, 0x13));
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.CreateTab(chart: chart)!;

        foreach (var note in chart.Notes)
            playfield.OnJudgement(
                Judged(note.LaneIndex, JudgementType.Great, note.Channel, note.Id), Frame(), false);

        foreach (int lane in new[] { 0, 5 })
        {
            var burst = playfield.Effects.BurstForTesting(lane);
            Assert.True(burst.Active);
            Assert.Equal(Layout.PadY(lane), burst.Destination.Center.Y, 1f);
            Assert.Equal(Layout.PadColors[lane], burst.Tint);
        }
        Assert.Equal(JudgementType.Great, playfield.Word!.Value.Judgement);
    }

    [Fact]
    public void Miss_ShouldShowTheWordAndThePuffOnly()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.CreateTab()!;

        playfield.OnJudgement(Judged(3, JudgementType.Miss), Frame(), showHitTiming: true);

        Assert.Equal(JudgementType.Miss, playfield.Word!.Value.Judgement);
        Assert.Null(playfield.TimingText);
        Assert.True(playfield.Effects.PuffForTesting(3).Active);
        Assert.False(playfield.Effects.BurstForTesting(3).Active);
        Assert.Single(rig.Base(playfield, TexturePath.NeonPlayTabLegend));
    }

    [Theory]
    [InlineData(-21.6, "FAST −22 ms")]
    [InlineData(21.6, "SLOW +22 ms")]
    [InlineData(0.3, "0 ms")]
    public void Timing_ShouldBeWrittenBesideTheWordWhenAsked(double deltaMs, string text)
    {
        using var playfield = new NeonPlayfieldRig().CreateTab()!;

        playfield.OnJudgement(Judged(3, JudgementType.Great, deltaMs: deltaMs), Frame(), showHitTiming: true);
        Assert.Equal(text, playfield.TimingText);
        playfield.OnJudgement(Judged(3, JudgementType.Great, deltaMs: deltaMs), Frame(), showHitTiming: false);
        Assert.Null(playfield.TimingText);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(10, true)]
    public void Word_OnAutomaticPads_ShouldShowOnlyWhenAllPlayThemselves(int automated, bool shown)
    {
        var config = new ConfigData();
        for (int lane = 0; lane < automated; lane++)
            config.AutoPlayLanes.Add(lane);
        using var playfield = new NeonPlayfieldRig().CreateTab(config)!;

        playfield.OnJudgement(Judged(0, JudgementType.Perfect), Frame(), true);

        Assert.Equal(shown, playfield.Word != null);
        Assert.Equal(shown, playfield.TimingText != null);
        Assert.True(playfield.Effects.BurstForTesting(0).Active);
        playfield.OnJudgement(Judged(9, JudgementType.Good), Frame(), false);
        Assert.Equal(JudgementType.Good, playfield.Word!.Value.Judgement);
    }

    [Fact]
    public void Word_ShouldPopSettleRiseAndFadeWithinItsTime()
    {
        using var playfield = new NeonPlayfieldRig().CreateTab()!;
        playfield.OnJudgement(Judged(3, JudgementType.Great), Frame(), true);

        var first = playfield.Word!.Value;
        playfield.Update(0.12, true);
        var settled = playfield.Word!.Value;
        playfield.Update(0.2, true);
        var fading = playfield.Word!.Value;
        playfield.Update(0.121, true);

        Assert.Equal((1.15f, 1f, 1f), (first.Scale, first.Alpha, first.Glow));
        Assert.Equal(1f, settled.Scale, 0.001f);
        Assert.Equal((1f, 0f), (settled.Alpha, settled.Glow), new Near());
        Assert.InRange(fading.Alpha, 0.4f, 0.5f);
        Assert.Null(playfield.Word);
        Assert.Null(playfield.TimingText);
    }

    private sealed class Near : IEqualityComparer<(float, float)>
    {
        public bool Equals((float, float) a, (float, float) b) =>
            MathF.Abs(a.Item1 - b.Item1) < 0.001f && MathF.Abs(a.Item2 - b.Item2) < 0.001f;

        public int GetHashCode((float, float) value) => 0;
    }

    [Fact]
    public void Update_ShouldHoldWordEffectsAndRingWhileTheSongStandsStill()
    {
        using var playfield = new NeonPlayfieldRig().CreateTab()!;
        playfield.OnJudgement(Judged(3, JudgementType.Perfect), Frame(combo: 100), true);
        Assert.True(playfield.Milestone.Active);
        var burst = playfield.Effects.BurstForTesting(3);

        playfield.Update(5.0, false);

        Assert.Equal(1.15f, playfield.Word!.Value.Scale);
        Assert.Equal(burst, playfield.Effects.BurstForTesting(3));
        Assert.Equal(0, playfield.Milestone.Elapsed);

        playfield.Update(5.0, true);

        Assert.Null(playfield.Word);
        Assert.False(playfield.Effects.BurstForTesting(3).Active);
        Assert.False(playfield.Milestone.Active);
    }

    #endregion

    #region Head-up display

    [Fact]
    public void Counts_ShouldFollowTheNoteStatesWithEveryOption()
    {
        for (int options = 0; options < 16; options++)
        {
            var config = new ConfigData
            {
                ShowTabPadNames = (options & 1) != 0,
                ColorTabNotes = (options & 2) != 0,
                ShowCombo = (options & 4) != 0,
                ShowHitTimingFeedback = (options & 8) != 0
            };
            using var playfield = new NeonPlayfieldRig().CreateTab(config)!;

            playfield.DrawColumns(null!, Frame(perfect: 7, combo: 7) with { StatusMissCount = 2, MissCount = 1 });

            Assert.Equal(new[] { "7", "0", "0", "0", "2" }, playfield.ShownTexts!.Counts);
            Assert.Equal(config.ShowCombo ? 7 : 0, playfield.ShownCombo);
        }
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.5f, 527)]
    [InlineData(1f, 1053)]
    [InlineData(float.NaN, 0)]
    [InlineData(3f, 1053)]
    public void Waveform_ShouldBePlayedAsFarAsTheSong(float progress, int width)
    {
        using var playfield = new NeonPlayfieldRig().CreateTab()!;

        playfield.DrawColumns(null!, Frame(progress: progress));

        Assert.Equal(width, playfield.PlayedWaveWidth, 1f);
    }

    [Fact]
    public void DrawColumns_WithTheSameFrame_ShouldMeasureNoText()
    {
        int measured = 0;
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { OnMeasureString = () => measured++ } };
        using var playfield = rig.CreateTab()!;
        playfield.DrawColumns(null!, Frame(perfect: 1, progress: 0.2f));
        Assert.True(measured > 0);
        measured = 0;

        playfield.DrawColumns(null!, Frame(perfect: 1, progress: 0.2f));
        playfield.Update(0.016, true);
        rig.Base(playfield, "white");

        Assert.Equal(0, measured);
    }

    #endregion
}
