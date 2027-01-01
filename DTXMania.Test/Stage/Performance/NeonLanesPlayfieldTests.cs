#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class NeonLanesPlayfieldTests
{
    private const string Unavailable = "CX Neon gameplay screen unavailable";

    public static IEnumerable<object[]> ArtFiles() =>
        NeonSkinMock.PerformanceArtFiles().Select(path => new object[] { path });

    private static PerformanceFrameState Frame(int combo = 0, int score = 0, int perfect = 0) =>
        new() { Combo = combo, Score = score, StatusPerfectCount = perfect, TotalMs = 60_000 };

    private static JudgementEvent Judged(int lane, JudgementType type, int channel = 0, int note = 1) =>
        new(note, lane, type == JudgementType.Miss ? 200 : -12, type, channel);

    #region Creation

    [Fact]
    public void TryCreate_WithoutADevice_ShouldMakeALanesPlayfieldOverTheWiderLaneArea()
    {
        var rig = new NeonPlayfieldRig();

        using var playfield = rig.Create();

        Assert.NotNull(playfield);
        Assert.Equal(DrumsNoteDisplayStyle.Lanes, playfield.Mode);
        Assert.Equal((285, 995), ((IPerformancePlayfield)playfield).LaneArea);
        Assert.Empty(rig.Skin.Log);
    }

    [Theory]
    [MemberData(nameof(ArtFiles))]
    public void TryCreate_WithAMissingFile_ShouldReturnNullWithOneLogLineAndNothingHeld(string missing)
    {
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { Missing = missing } };

        Assert.Null(rig.Create());

        Assert.Contains(Unavailable, Assert.Single(rig.Skin.Log));
        rig.Skin.AssertNothingHeld();
    }

    [Fact]
    public void TryCreate_WithAMissingFont_ShouldReturnNullWithOneLogLineAndNothingHeld()
    {
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { MissingFont = ("Tomorrow", 17) } };

        Assert.Null(rig.Create());

        Assert.Contains(Unavailable, Assert.Single(rig.Skin.Log));
        rig.Skin.AssertNothingHeld();
    }

    [Fact]
    public void TryCreate_WithAFontAtAnotherSize_ShouldReturnNullWithOneLogLineAndNothingHeld()
    {
        var rig = new NeonPlayfieldRig
        {
            Skin = new NeonSkinMock { FontSize = (family, size) => family == "Oxanium" && size == 32 ? 30 : size }
        };

        Assert.Null(rig.Create());

        Assert.Contains(Unavailable, Assert.Single(rig.Skin.Log));
        rig.Skin.AssertNothingHeld();
    }

    [Fact]
    public void TryCreate_WhenBuildingFails_ShouldReturnNullWithOneLogLineAndNothingHeld()
    {
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { UnreadablePadPixels = true } };

        Assert.Null(rig.Create());

        Assert.Contains(Unavailable, Assert.Single(rig.Skin.Log));
        rig.Skin.AssertNothingHeld();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dispose_ShouldReleaseEverythingAndStopListeningForDeviceResets(bool followsNx)
    {
        var rig = new NeonPlayfieldRig();
        var optional = rig.OfferOptionalArt();
        var playfield = rig.Create(followsNx: followsNx)!;

        playfield.Dispose();
        playfield.Dispose();

        rig.Skin.AssertNothingHeld();
        Assert.Contains(optional, art => art.Path == TexturePath.ResultDefaultPreview);
        Assert.Contains(optional, art => art.Path == TexturePath.LagNumbers);
        Assert.All(optional, art => art.Texture.Verify(t => t.RemoveReference(), Times.Once, art.Path));
        rig.Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
    }

    #endregion

    #region Title

    [Fact]
    public void Title_WhenMakingItFailsAtTheStart_ShouldKeepThePlayfieldAndLogOnce()
    {
        var rig = new NeonPlayfieldRig();
        int attempts = 0;

        using var playfield = rig.Create(renderTitle: (_, _) =>
        {
            attempts++;
            throw new InvalidOperationException("no target");
        });
        playfield!.Update(0.016, true);
        rig.Skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        playfield.Update(0.016, true);

        Assert.Equal(2, attempts);
        Assert.Contains("title", Assert.Single(rig.Skin.Log));
    }

    [Fact]
    public void Title_WhenMakingItFailsAfterADeviceReset_ShouldNotThrowAndLogOnce()
    {
        var rig = new NeonPlayfieldRig();
        bool fail = false;
        using var playfield = rig.Create(renderTitle: (_, _) =>
            fail ? throw new InvalidOperationException("device") : null)!;
        fail = true;

        rig.Skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        playfield.Update(0.016, false);
        playfield.Update(0.016, false);

        Assert.Single(rig.Skin.Log);
    }

    [Fact]
    public void Title_ShouldBeMadeAgainByTheUpdateAfterADeviceReset_AlsoWhileNotPlaying()
    {
        var rig = new NeonPlayfieldRig();
        int attempts = 0;
        using var playfield = rig.Create(renderTitle: (_, _) =>
        {
            attempts++;
            return null;
        })!;

        playfield.Update(0.016, false);
        rig.Skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        int beforeUpdate = attempts;
        playfield.Update(0.016, false);

        Assert.Equal((1, 2), (beforeUpdate, attempts));
    }

    #endregion

    #region Base step

    [Fact]
    public void DrawBase_ShouldLayTheStillPicturesFromSkyToHitLine()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;

        var sky = Assert.Single(rig.Base(playfield, TexturePath.NeonBackground));
        var left = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayLeftPanel));
        var right = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayRightPanel));
        var lanes = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayLanes));
        var tint = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayLaneTint));
        var line = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayHitLine));

        // Behind and in front of the chart video (0.95); the panels lie under the frame's glow.
        Assert.InRange(sky.Depth, 0.951f, 0.999f);
        Assert.True(left.Depth < 0.95f && right.Depth < 0.95f);
        Assert.True(lanes.Depth < Math.Min(left.Depth, right.Depth));
        Assert.True(tint.Depth < lanes.Depth);
        Assert.True(line.Depth < tint.Depth);
        Assert.Equal(PerformanceNeonLayout.Lanes, lanes.Destination);
        Assert.Equal(PerformanceNeonLayout.HitLine, line.Destination);
    }

    [Theory]
    [InlineData(DrumsLaneDisplayMode.AllOn, true, true)]
    [InlineData(DrumsLaneDisplayMode.LaneOff, false, true)]
    [InlineData(DrumsLaneDisplayMode.LineOff, true, false)]
    [InlineData(DrumsLaneDisplayMode.AllOff, false, false)]
    public void DrawBase_ShouldFollowTheLaneDisplayOption(DrumsLaneDisplayMode mode, bool floor, bool measureLines)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { LaneDisplayMode = mode })!;
        var chart = NeonPlayfieldRig.Chart();

        var lanes = rig.Base(playfield, TexturePath.NeonPlayLanes);
        var tint = rig.Base(playfield, TexturePath.NeonPlayLaneTint);
        var white = rig.Base(playfield, "white", chart);

        // Without the floor the frame's two sides stay.
        Assert.Equal(floor ? 1 : 2, lanes.Count);
        Assert.Equal(floor ? 0 : 2, lanes.Count(draw => draw.Source is { Width: 31 }));
        Assert.Equal(floor, tint.Count == 1);
        Assert.Equal(measureLines, white.Any(draw => draw.Destination.Height == 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrawBase_ShouldFollowTheHitLineOption(bool shown)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ShowJudgementLine = shown })!;

        Assert.Equal(shown ? 1 : 0, rig.Base(playfield, TexturePath.NeonPlayHitLine).Count);
    }

    [Fact]
    public void DrawBase_ShouldDrawEachComingNoteOnItsLaneAtTheScrollSpeed()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = 100 })!;
        var chart = NeonPlayfieldRig.Chart((0, 1000, 0x1A), (9, 1500, 0x19));
        double pxPerMs = LaneScroll.PixelsPerMs(100);

        var chips = rig.Base(playfield, TexturePath.NeonPlayChips, chart, songMs: 1000);

        Assert.Equal(
            new[]
            {
                (PerformanceNeonLayout.ChipBounds(0, 581), PerformanceNeonLayout.ChipCell(0)),
                (PerformanceNeonLayout.ChipBounds(9, 581 - 500 * pxPerMs), PerformanceNeonLayout.ChipCell(9))
            },
            chips.Select(chip => (chip.Destination, chip.Source!.Value)));
    }

    [Fact]
    public void DrawBase_AfterAScrollSpeedChange_ShouldMoveTheNotesAtTheNewSpeed()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = 100 })!;
        var chart = NeonPlayfieldRig.Chart((0, 500, 0x1A));

        playfield.OnScrollSpeedChanged(200);

        Assert.Equal(
            PerformanceNeonLayout.ChipBounds(0, 581 - 500 * LaneScroll.PixelsPerMs(200)),
            Assert.Single(rig.Base(playfield, TexturePath.NeonPlayChips, chart)).Destination);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(400)]
    public void DrawBase_AfterAnUnjudgedNotePassesTheHitLine_ShouldLetItFallOnBehindLineAndPads(int scrollSpeed)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = scrollSpeed })!;
        var chart = NeonPlayfieldRig.Chart((0, 1000, 0x1A));
        double leftMs = (PerformanceUILayout.LaneHeight + PerformanceNeonLayout.ChipCell(0).Height / 2.0 - 581)
            / LaneScroll.PixelsPerMs(scrollSpeed);

        var falling = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayChips, chart, songMs: 999 + leftMs));
        Assert.Empty(rig.Base(playfield, TexturePath.NeonPlayChips, chart, songMs: 1001 + leftMs));
        // The batch draws larger depths first.
        Assert.True(falling.Depth > Assert.Single(rig.Base(playfield, TexturePath.NeonPlayHitLine)).Depth);
        Assert.All(
            rig.Base(playfield, TexturePath.NeonPlayPadStrip), pad => Assert.True(falling.Depth > pad.Depth));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrawBase_ShouldTreatNotesAndLinesAsNxInGameplayOnly(bool followsNx)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = 100 }, followsNx: followsNx)!;
        var parsed = new ParsedChart("lines.dtx") { Bpm = 120, DurationMs = 66_000 };
        // At song time 1000 ms these are 40 px past the hit line, and 50 px and 100 px before it.
        double pxPerMs = LaneScroll.PixelsPerMs(100);
        double past = 1000 - 40 / pxPerMs;
        parsed.Notes.Add(new Note { Id = 1, LaneIndex = 0, TimeMs = past, Channel = 0x1A });
        parsed.Notes.Add(new Note { Id = 2, LaneIndex = 1, TimeMs = 1000, Channel = 0x11 });
        parsed.MeasureLines.Add(new MeasureLine { Bar = 0, TimeMs = past });
        parsed.MeasureLines.Add(new MeasureLine { Bar = 1, TimeMs = 1000 + 50.5 / pxPerMs });
        parsed.BeatMarkers.Add(new BeatMarker { TimeMs = 1000 + 100.5 / pxPerMs });
        var chart = new ChartManager(parsed);

        var chips = rig.Base(playfield, TexturePath.NeonPlayChips, chart, songMs: 1000);
        var lines = rig.Base(playfield, "white", chart, songMs: 1000)
            .Where(draw => draw.Destination.Height == 1).Select(draw => draw.Destination.Y).Order().ToList();

        Assert.Equal(followsNx ? 2 : 1, chips.Count);
        Assert.Equal(followsNx ? new[] { 480, 530, 621 } : new[] { 530 }, lines);
        // The batch draws larger depths first: in gameplay chips pass behind the hit line and the pads.
        float hitLine = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayHitLine)).Depth;
        float pad = rig.Base(playfield, TexturePath.PadCaps).Min(draw => draw.Depth);
        Assert.All(chips, chip => Assert.True(followsNx ? chip.Depth > hitLine : chip.Depth < pad));
    }

    [Fact]
    public void DrawBase_InOfflineRender_ShouldShowEachNoteUntilItsTimeWhetherJudgedOrNot()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = 100 }, followsNx: false)!;
        var chart = NeonPlayfieldRig.Chart((0, 990, 0x1A), (0, 1000, 0x1A));

        playfield.OnJudgement(
            new JudgementEvent(chart.AllNotes[1].Id, 0, 0, JudgementType.Perfect), default, false);

        var chip = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayChips, chart, songMs: 1000));
        Assert.Equal(PerformanceNeonLayout.ChipBounds(0, 581), chip.Destination);
    }

    [Fact]
    public void DrawBase_ShouldDrawNoLineBelowTheScreen()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = 100 })!;
        // The chart's measure line is at 500 ms; notes stay a little longer, until they have left entirely.
        double bottomMs = 500 + (PerformanceUILayout.LaneHeight - 581) / LaneScroll.PixelsPerMs(100);
        int Lines(double songMs) => rig.Base(playfield, "white", NeonPlayfieldRig.Chart(), songMs)
            .Count(draw => draw.Destination.Height == 1);

        Assert.Equal(1, Lines(bottomMs - 1));
        Assert.Equal(0, Lines(bottomMs + 1));
    }

    [Theory]
    [InlineData(JudgementType.Perfect)]
    [InlineData(JudgementType.Poor)]
    [InlineData(JudgementType.Miss)]
    public void DrawBase_AfterAJudgement_ShouldDrawTheNoteNoMore(JudgementType judgement)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = 200 })!;
        var chart = NeonPlayfieldRig.Chart((0, 1000, 0x1A), (0, 1100, 0x1A));

        playfield.OnJudgement(new JudgementEvent(chart.AllNotes[0].Id, 0, -20, judgement), default, false);

        // 20 ms before the judged note's time only the second note is left.
        var chip = Assert.Single(rig.Base(playfield, TexturePath.NeonPlayChips, chart, songMs: 980));
        Assert.Equal(
            PerformanceNeonLayout.ChipBounds(0, 581 - 120 * LaneScroll.PixelsPerMs(200)),
            chip.Destination);
    }

    [Fact]
    public void DrawBase_WhileTheSongHasNotStarted_ShouldDrawNoNotes()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;

        Assert.Empty(rig.Base(
            playfield, TexturePath.NeonPlayChips, NeonPlayfieldRig.Chart((0, 500, 0x1A)), transport: false));
    }

    [Theory]
    [InlineData(0x1C, true, true)]
    [InlineData(0x1C, false, false)]
    [InlineData(0x1B, true, false)]
    public void DrawBase_ShouldColourTheLeftBassByTheOption(int channel, bool colourCoded, bool bassCell)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ColorCodeLeftBass = colourCoded })!;

        var chip = Assert.Single(rig.Base(
            playfield, TexturePath.NeonPlayChips, NeonPlayfieldRig.Chart((2, 500, channel))));

        Assert.Equal(
            bassCell ? PerformanceNeonLayout.ChipBassCell : PerformanceNeonLayout.ChipCell(2), chip.Source);
    }

    #endregion

    #region Pads and lane flash

    private static Rectangle PadBox(NeonPlayfieldRig rig, NeonLanesPlayfield playfield, int lane) =>
        rig.Base(playfield, TexturePath.NeonPlayPadStrip)
            .First(draw => draw.Source == PerformanceNeonLayout.PadCell(lane)).Destination;

    [Theory]
    [InlineData("input")]
    [InlineData("auto")]
    [InlineData("judgement")]
    public void Pad_WhenHit_ShouldLiftAndBrightenFor175Milliseconds_AlsoWhileNotPlaying(string hit)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;
        int rest = PadBox(rig, playfield, 3).Y;

        if (hit == "input") playfield.OnLaneInput(3);
        else if (hit == "auto") playfield.OnAutoHit(3);
        else playfield.OnJudgement(Judged(3, JudgementType.Perfect), Frame(), false);

        Assert.Equal(rest - 3, PadBox(rig, playfield, 3).Y);
        Assert.Equal(2, rig.Base(playfield, TexturePath.NeonPlayPadStrip)
            .Count(draw => draw.Source == PerformanceNeonLayout.PadCell(3)));
        Assert.Equal(rest, PadBox(rig, playfield, 4).Y);
        playfield.Update(0.174, false);
        Assert.Equal(rest - 3, PadBox(rig, playfield, 3).Y);
        playfield.Update(0.002, false);
        Assert.Equal(rest, PadBox(rig, playfield, 3).Y);
    }

    [Fact]
    public void Pad_ForAMiss_ShouldStayStill()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;
        int rest = PadBox(rig, playfield, 3).Y;

        playfield.OnJudgement(Judged(3, JudgementType.Miss), Frame(), false);

        Assert.Equal(rest, PadBox(rig, playfield, 3).Y);
    }

    private static IReadOnlyList<Drawn> Flashes(NeonPlayfieldRig rig, NeonLanesPlayfield playfield) =>
        rig.Base(playfield, "white").Where(draw => draw.Destination.Height == 720).ToList();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LaneFlash_ShouldFollowItsOption(bool enabled)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { EnableLaneFlush = enabled })!;

        playfield.OnJudgement(Judged(3, JudgementType.Perfect), Frame(), false);

        Assert.Equal(
            enabled ? new[] { PerformanceNeonLayout.Geometry.LaneRectangle(3) } : Array.Empty<Rectangle>(),
            Flashes(rig, playfield).Select(draw => draw.Destination));
    }

    [Fact]
    public void LaneFlash_ShouldFadeOnlyWhilePlaying()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { EnableLaneFlush = true })!;
        playfield.OnJudgement(Judged(3, JudgementType.Perfect), Frame(), false);
        var start = Assert.Single(Flashes(rig, playfield)).Color;

        playfield.Update(1.0, false);
        Assert.Equal(start, Assert.Single(Flashes(rig, playfield)).Color);
        playfield.Update(1.0, true);

        Assert.Empty(Flashes(rig, playfield));
    }

    #endregion

    #region Section strip

    private static IReadOnlyList<Color> Sections(
        NeonPlayfieldRig rig, NeonLanesPlayfield playfield, DTXMania.Game.Lib.Song.Components.ChartManager chart,
        double songMs) =>
        rig.Base(playfield, "white", chart, songMs)
            .Where(draw => draw.Destination.X == PerformanceNeonLayout.SectionStrip.X
                && draw.Color.A == 255 && draw.Destination.Height > 2)
            .Select(draw => draw.Color)
            .ToList();

    private static Color Colour(ProgressSectionState state) => PerformanceNeonLayout.SectionColor(state)!.Value;

    [Fact]
    public void SectionStrip_ShouldTurnPassedSectionsYellowWhenHitAndBlueWhenMissed()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;
        var chart = NeonPlayfieldRig.Chart((3, 500, 0x12), (3, 1500, 0x12), (3, 65_000, 0x12));
        rig.Base(playfield, "white", chart);

        playfield.OnJudgement(Judged(3, JudgementType.Good, note: chart.AllNotes[0].Id), Frame(), false);
        playfield.OnJudgement(Judged(3, JudgementType.Miss, note: chart.AllNotes[1].Id), Frame(), false);

        Assert.Equal(
            new[]
            {
                Colour(ProgressSectionState.Cleared), Colour(ProgressSectionState.Missed),
                Colour(ProgressSectionState.Upcoming)
            },
            Sections(rig, playfield, chart, songMs: 3000).Take(2)
                .Append(Sections(rig, playfield, chart, songMs: 3000)[^1]));
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(9, false)]
    public void SectionStrip_WithEveryLaneOnAutoPlay_ShouldStayGrey(int automated, bool grey)
    {
        var rig = new NeonPlayfieldRig();
        var config = new ConfigData();
        for (int lane = 0; lane < automated; lane++)
            config.AutoPlayLanes.Add(lane);
        using var playfield = rig.Create(config)!;
        var chart = NeonPlayfieldRig.Chart((3, 500, 0x12), (3, 65_000, 0x12));

        var passed = Sections(rig, playfield, chart, songMs: 3000)[0];

        Assert.Equal(Colour(grey ? ProgressSectionState.Upcoming : ProgressSectionState.Missed), passed);
    }

    [Fact]
    public void SectionStrip_ShouldMarkTheCurrentPlaceAndWashThePartBelowIt()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;
        var chart = NeonPlayfieldRig.Chart((3, 500, 0x12), (3, 64_000, 0x12));
        var strip = PerformanceNeonLayout.SectionStrip;

        var white = rig.Base(playfield, "white", chart, songMs: 32_000);

        var now = Assert.Single(white, draw => draw.Color == Color.White && draw.Destination.Height == 2);
        var bar = new ProgressSectionBar();
        bar.Bind(chart);
        Assert.Equal(PerformanceNeonLayout.NowLine(bar.GetFraction(32_000)), now.Destination);
        var wash = Assert.Single(white, draw => draw.Color == Color.White * (20 / 255f));
        Assert.Equal(
            new Rectangle(strip.X, now.Destination.Bottom, strip.Width, strip.Bottom - now.Destination.Bottom),
            wash.Destination);
    }

    #endregion

    #region Words, sparks and timing numbers

    [Fact]
    public void Judgement_ShouldShowItsWordOverTheLaneOfTheNote_ForHitMissAndSharedCymbal()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;

        playfield.OnJudgement(Judged(3, JudgementType.Great), Frame(), false);
        playfield.OnJudgement(Judged(5, JudgementType.Miss), Frame(), false);
        // CY hit judging an RD note: the event carries the note's lane.
        playfield.OnJudgement(Judged(9, JudgementType.Perfect, channel: 0x19), Frame(), false);

        Assert.Equal(JudgementType.Great, playfield.Word(3)!.Value.Judgement);
        Assert.Equal(JudgementType.Miss, playfield.Word(5)!.Value.Judgement);
        Assert.Equal(JudgementType.Perfect, playfield.Word(9)!.Value.Judgement);
        Assert.Null(playfield.Word(8));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HitEffect_ShouldUseTheSharpPicturesInGameplayOnly(bool followsNx)
    {
        var rig = new NeonPlayfieldRig();
        var optional = rig.OfferOptionalArt();
        using var playfield = rig.Create(followsNx: followsNx)!;

        // One reference to the shared sheet, and none of the older pictures with it.
        rig.Skin.Resources.Verify(
            r => r.TryLoadTexture(TexturePath.NeonPlayHits, out It.Ref<ITexture>.IsAny),
            followsNx ? Times.Once : Times.Never);
        Assert.DoesNotContain(optional, art => art.Path == TexturePath.NeonPlayHits);
        Assert.Equal(!followsNx, optional.Any(art => art.Path == TexturePath.GetDrumChipFireLanePath(0)));
    }

    [Fact]
    public void TryCreate_InOfflineRenderWithoutTheSharpPictures_ShouldStillMakeThePlayfield()
    {
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { Missing = TexturePath.NeonPlayHits } };

        using var playfield = rig.Create(followsNx: false);

        Assert.NotNull(playfield);
        Assert.Empty(rig.Skin.Log);
    }

    [Fact]
    public void HitEffect_ForAnOpenHiHat_ShouldUseTheHiHatCellsOfTheSharpSheet()
    {
        // This theme does not set ChipSheetLayout=cx, so the NX chip sheet with its grey open hi-hat counts.
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;

        playfield.OnJudgement(Judged(1, JudgementType.Perfect, channel: 0x18), Frame(), false);
        playfield.DrawAdditive((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)));

        var cells = NeonPlayfieldRig.Draws(rig.Skin.Loaded(TexturePath.NeonPlayHits))
            .Select(draw => draw.Source).Distinct();
        Assert.Equal(
            new Rectangle?[] { PerformanceNeonLayout.HitSparkCell(1), PerformanceNeonLayout.HitStarCell(1) }, cells);
    }

    [Theory]
    [InlineData(JudgementType.Perfect, true)]
    [InlineData(JudgementType.Poor, true)]
    [InlineData(JudgementType.Miss, false)]
    public void Judgement_ShouldBurstOnlyForAHit(JudgementType type, bool burst)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;
        playfield.Effects.SuppressSpawnForTesting = true;

        playfield.OnJudgement(Judged(3, type), Frame(), false);

        Assert.Equal(burst ? 1 : 0, playfield.Effects.SpawnCallCountForTesting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Judgement_ShouldShowTheTimingNumberWhenAsked(bool asked)
    {
        var rig = new NeonPlayfieldRig();
        rig.OfferTimingNumbers();
        using var playfield = rig.Create()!;

        playfield.OnJudgement(Judged(3, JudgementType.Great), Frame(), asked);

        Assert.Equal(asked ? 1 : 0, playfield.Timing.ActiveLaneCountForTesting);
    }

    [Fact]
    public void Update_ShouldAgeWordsAndTimingNumbersOnlyWhilePlaying()
    {
        var rig = new NeonPlayfieldRig();
        rig.OfferTimingNumbers();
        using var playfield = rig.Create()!;
        playfield.OnJudgement(Judged(3, JudgementType.Great), Frame(), true);

        playfield.Update(5.0, false);
        Assert.Equal(1.25f, playfield.Word(3)!.Value.Scale);
        Assert.Equal(1, playfield.Timing.ActiveLaneCountForTesting);
        playfield.Update(5.0, true);

        Assert.Null(playfield.Word(3));
        Assert.Equal(0, playfield.Timing.ActiveLaneCountForTesting);
    }

    [Fact]
    public void Update_ShouldAgeSparksOnlyWhilePlaying()
    {
        var rig = new NeonPlayfieldRig();
        rig.OfferOptionalArt();
        using var playfield = rig.Create()!;
        playfield.OnJudgement(Judged(3, JudgementType.Great), Frame(), false);
        int sparks = playfield.Effects.ActivePrimarySparkCountForTesting;
        Assert.True(sparks > 0);

        playfield.Update(5.0, false);
        Assert.Equal(sparks, playfield.Effects.ActivePrimarySparkCountForTesting);
        playfield.Update(5.0, true);

        Assert.Equal(0, playfield.Effects.ActivePrimarySparkCountForTesting);
    }

    #endregion

    #region Columns

    [Fact]
    public void DrawColumns_ShouldShowTheCountsOfTheNoteStates()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create()!;

        playfield.DrawColumns(null!, Frame(perfect: 7) with { StatusMissCount = 2, MissCount = 1 });

        Assert.Equal(new[] { "7", "0", "0", "0", "2" }, playfield.ShownTexts!.Counts);
    }

    [Fact]
    public void DrawColumns_WithTheSameFrame_ShouldMeasureNoText()
    {
        int measured = 0;
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { OnMeasureString = () => measured++ } };
        using var playfield = rig.Create()!;
        playfield.DrawColumns(null!, Frame(score: 100));
        Assert.True(measured > 0);
        measured = 0;

        playfield.DrawColumns(null!, Frame(score: 100));
        playfield.Update(0.016, true);

        Assert.Equal(0, measured);
    }

    [Fact]
    public void DrawColumns_WithOnlyANewCombo_ShouldMeasureNoText()
    {
        int measured = 0;
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { OnMeasureString = () => measured++ } };
        using var playfield = rig.Create()!;
        playfield.DrawColumns(null!, Frame(combo: 1));
        measured = 0;

        playfield.DrawColumns(null!, Frame(combo: 2));

        Assert.Equal(0, measured);
    }

    [Fact]
    public void DrawColumns_WithANewScore_ShouldMeasureOnlyTheNewScore()
    {
        var measured = new List<string>();
        var rig = new NeonPlayfieldRig { Skin = new NeonSkinMock { OnMeasureText = measured.Add } };
        using var playfield = rig.Create()!;
        playfield.DrawColumns(null!, Frame(score: 100));
        measured.Clear();

        playfield.DrawColumns(null!, Frame(score: 1234));

        Assert.NotEmpty(measured);
        Assert.All(measured, text => Assert.Equal("1,234", text));
    }

    [Theory]
    [InlineData(true, 403, 403)]
    [InlineData(true, 0, 0)]
    [InlineData(false, 403, 0)]
    public void DrawColumns_ShouldShowTheComboByItsOption(bool option, int combo, int shown)
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ShowCombo = option })!;

        playfield.DrawColumns(null!, Frame(combo: combo));

        Assert.Equal(shown, playfield.ShownCombo);
    }

    [Fact]
    public void Columns_ShouldShowTheScrollSpeedOfTheLatestChange()
    {
        var rig = new NeonPlayfieldRig();
        using var playfield = rig.Create(new ConfigData { ScrollSpeed = 100 })!;

        playfield.OnScrollSpeedChanged(150);
        playfield.DrawColumns(null!, Frame());

        Assert.Equal(ScrollSpeedRange.Format(150), playfield.ShownTexts!.ScrollSpeed);
    }

    #endregion
}
