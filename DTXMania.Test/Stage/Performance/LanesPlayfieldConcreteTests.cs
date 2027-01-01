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
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class LanesPlayfieldConcreteTests
{
    [Theory]
    [InlineData(true, 2, 0x1C, 5)]  // Type B left bass: purple chip, purple (BD) effect
    [InlineData(true, 2, 0x1B, 2)]  // left pedal keeps its own effect
    [InlineData(false, 2, 0x1C, 2)] // Type A left bass: LP chip, LP effect
    [InlineData(true, 1, 0x18, 10)] // open hi-hat: grey chip, grey effect
    [InlineData(true, 1, 0x11, 1)]  // closed hi-hat keeps the lane's effect
    public void OnJudgement_ShouldSpawnTheHitEffectInTheChipsColour(
        bool colorCodeLeftBass, int lane, int channel, int artLane)
    {
        var resources = CreateResources(out _);
        foreach (var path in new[] { 1, 2, 5 }.Select(TexturePath.GetDrumChipFireLanePath))
        {
            resources.Setup(r => r.ResourceExists(path)).Returns(true);
            resources.Setup(r => r.LoadTexture(path)).Returns(Mock.Of<ITexture>());
        }
        var visuals = new RecordingVisuals(resources.Object);
        using var field = new LanesPlayfield(resources.Object,
            new ConfigData { ColorCodeLeftBass = colorCodeLeftBass }, visuals);

        field.OnJudgement(new JudgementEvent(1, lane, 0, JudgementType.Perfect, channel), default, false);

        Assert.NotEmpty(visuals.Effects.ActivePrimarySparksForTesting);
        Assert.All(visuals.Effects.ActivePrimarySparksForTesting, spark =>
        {
            Assert.Equal(lane, spark.Lane);
            Assert.Equal(artLane, spark.ArtLane);
        });
    }

    [Theory]
    [InlineData(DrumsLaneDisplayMode.AllOn, DrumsLaneDisplayMode.AllOff, true, true, true, true)]
    [InlineData(DrumsLaneDisplayMode.AllOff, DrumsLaneDisplayMode.AllOn, false, false, false, false)]
    [InlineData(DrumsLaneDisplayMode.LaneOff, DrumsLaneDisplayMode.LineOff, false, true, true, false)]
    [InlineData(DrumsLaneDisplayMode.LineOff, DrumsLaneDisplayMode.LaneOff, true, false, false, true)]
    public void VisualGates_ShouldFollowConstructionConfigDespiteLaterMutation(
        DrumsLaneDisplayMode mode, DrumsLaneDisplayMode changedMode, bool showBackground,
        bool showMeasures, bool showJudgement, bool laneFlush)
    {
        var resources = CreateResources(out _);
        var laneTexture = new Mock<ITexture>();
        var texture = laneTexture.Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.LaneStrips, out texture)).Returns(true);
        var visuals = new RecordingVisuals(resources.Object);
        var config = new ConfigData
        {
            LaneDisplayMode = mode,
            ShowJudgementLine = showJudgement,
            EnableLaneFlush = laneFlush
        };
        using var field = new LanesPlayfield(resources.Object, config, visuals);
        config.LaneDisplayMode = changedMode;
        config.ShowJudgementLine = !showJudgement;
        config.EnableLaneFlush = !laneFlush;
        var chart = new ParsedChart("visual-gates.dtx");
        chart.Notes.Add(new Note { TimeMs = 1000, LaneIndex = 0 });
        chart.MeasureLines.Add(new MeasureLine { TimeMs = 1000 });

        field.DrawBase(null!, new ChartManager(chart), true, 1000);
        field.OnJudgement(new JudgementEvent(1, 2, 0, JudgementType.Great), default, false);
        field.OnJudgement(new JudgementEvent(2, 5, 0, JudgementType.Miss), default, false);

        laneTexture.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(),
            It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Exactly(showBackground ? PerformanceUILayout.LaneCount : 0));
        Assert.Equal(showMeasures ? 1 : 0, visuals.Notes.MeasureDraws.Count);
        Assert.Equal(showJudgement ? 1 : 0, visuals.Line.DrawCount);
        Assert.Equal(laneFlush ? new[] { 2 } : Array.Empty<int>(), visuals.Notes.Flashes);
        Assert.Single(visuals.Notes.NoteDraws);
        Assert.Equal(1, visuals.Pads.DrawCount);
        Assert.Equal(new[] { (2, true) }, visuals.Pads.Presses);
        Assert.Equal(2, visuals.FontPopups.ActivePopupCount);
    }

    [Fact]
    public void JudgementsAndInput_ShouldReachConcretePlayfieldLeavesInEveryFrame()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        using var field = new LanesPlayfield(resources.Object, new ConfigData { EnableLaneFlush = true }, visuals);

        field.OnChartPublished(150, 200);
        field.OnScrollSpeedChanged(125);
        field.OnLaneInput(3);
        field.OnAutoHit(4);
        field.OnJudgement(new JudgementEvent(1, 2, 12, JudgementType.Great),
            new PerformanceFrameState { Score = 100, Combo = 1, Achievement = 50 }, true);
        field.OnJudgement(new JudgementEvent(2, 2, 0, JudgementType.Perfect),
            new PerformanceFrameState { Score = 200, Combo = 2, Achievement = 75 }, false);
        field.OnJudgement(new JudgementEvent(3, 5, 0, JudgementType.Miss),
            new PerformanceFrameState { Score = 200, Combo = 0, Achievement = 60 }, false);

        Assert.Equal(new[] { 150.0 }, visuals.Notes.Bpms);
        Assert.Equal(new[] { 200, 125 }, visuals.Notes.Speeds);
        Assert.Equal(new[] { (3, false), (4, true), (2, true), (2, true) }, visuals.Pads.Presses);
        Assert.Equal(new[] { 2, 2 }, visuals.Notes.Flashes);
        Assert.Equal(new[] { 100, 200, 200 }, visuals.Score.Values);
        Assert.Equal(new[] { 1, 2, 0 }, visuals.Combo.Values);
        Assert.Equal(new[] { 50.0, 75.0, 60.0 }, visuals.Meter.Values);
#if DEBUG
        Assert.Equal(2, visuals.Effects.SpawnCallCountForTesting);
#endif
        Assert.Equal(3, visuals.FontPopups.ActivePopupCount);
    }

    [Fact]
    public void ConstructorFailure_ShouldRollBackCompletedLeavesAndPreserveOriginalException()
    {
        var resources = CreateResources(out var pixel);
        var visuals = new RecordingVisuals(resources.Object) { FailOnCombo = true, ThrowOnScoreDispose = true };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new LanesPlayfield(resources.Object, new ConfigData(), visuals));

        Assert.Same(visuals.Failure, exception);
        Assert.Equal(new[] { "line", "score" }, visuals.Disposals);
        pixel.Verify(p => p.RemoveReference(), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoadOptional_ShouldKeepLoadedArtAndRejectTheFallback(bool loaded)
    {
        var resources = new Mock<IResourceManager>();
        var texture = new Mock<ITexture>();
        var value = texture.Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.PanelIcons, out value)).Returns(loaded);

        var result = LanesPlayfield.LoadOptional(resources.Object, TexturePath.PanelIcons, out var cached);

        Assert.Equal(loaded, cached);
        if (loaded)
        {
            Assert.Same(texture.Object, result);
            texture.Verify(t => t.Dispose(), Times.Never);
        }
        else
        {
            // The 1x1 fallback is caller-owned: dispose it instead of drawing a white badge.
            Assert.Null(result);
            texture.Verify(t => t.Dispose(), Times.Once);
            texture.Verify(t => t.RemoveReference(), Times.Never);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConstructorFailureWhenSkillTextureValidationThrows_ShouldReleaseTextureAndPrefix(bool cached)
    {
        var resources = CreateResources(out var pixel);
        var visuals = new RecordingVisuals(resources.Object);
        var texture = new Mock<ITexture>();
        var failure = new InvalidOperationException("texture dimensions unavailable");
        texture.SetupGet(t => t.Width).Throws(failure);
        var value = texture.Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.SkillPanel, out value)).Returns(cached);

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            new LanesPlayfield(resources.Object, new ConfigData(), visuals)));

        if (cached)
        {
            texture.Verify(t => t.RemoveReference(), Times.Once);
            texture.Verify(t => t.Dispose(), Times.Never);
        }
        else
        {
            texture.Verify(t => t.Dispose(), Times.Once);
            texture.Verify(t => t.RemoveReference(), Times.Never);
        }
        Assert.Equal(new[] { "line", "score", "combo", "panel", "meter", "notes", "pads" }, visuals.Disposals);
        pixel.Verify(t => t.RemoveReference(), Times.Once);
    }

    [Fact]
    public void JudgementWithoutLaneFlush_ShouldKeepFlashOffAndStillShowMissPopup()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        using var field = new LanesPlayfield(resources.Object, new ConfigData { EnableLaneFlush = false }, visuals);

        field.OnJudgement(new JudgementEvent(1, 2, 12, JudgementType.Great), default, false);
        field.OnJudgement(new JudgementEvent(2, 5, 0, JudgementType.Miss), default, false);

        Assert.Empty(visuals.Notes.Flashes);
        Assert.Equal(new[] { (2, true) }, visuals.Pads.Presses);
        Assert.Equal(2, visuals.FontPopups.ActivePopupCount);
#if DEBUG
        Assert.Equal(1, visuals.Effects.SpawnCallCountForTesting);
#endif
    }

    [Fact]
    public void TimingFeedback_ShouldOnlyBeRequestedForEligibleJudgements()
    {
        var resources = CreateResources(out _);
        var texture = new Mock<ITexture>();
        int validationCalls = 0;
        texture.SetupGet(t => t.IsDisposed).Callback(() => validationCalls++).Returns(true);
        var visuals = new RecordingVisuals(resources.Object, texture.Object);
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);

        field.OnJudgement(new JudgementEvent(1, 0, 0, JudgementType.Perfect), default, false);
        field.OnJudgement(new JudgementEvent(2, 1, 0, JudgementType.Miss), default, false);
        Assert.Equal(0, validationCalls);

        field.OnJudgement(new JudgementEvent(3, 2, -12, JudgementType.Great), default, true);

        Assert.Equal(1, validationCalls);
        texture.Verify(t => t.RemoveReference(), Times.Once);
        Assert.Equal(0, visuals.Timing.ActiveLaneCountForTesting);
        Assert.Equal(3, visuals.FontPopups.ActivePopupCount);
    }

    [Fact]
    public void Judgements_ShouldDriveRealSpriteAndTimingFeedbackAndGateTheirUpdates()
    {
        var resources = CreateResources(out _);
        var spriteTexture = new Mock<ITexture>();
        var timingTexture = new Mock<ITexture>();
        var visuals = new RecordingVisuals(resources.Object, timingTexture.Object, spriteTexture.Object);
        using var field = new LanesPlayfield(resources.Object, new ConfigData { EnableLaneFlush = true }, visuals);

        field.OnJudgement(new JudgementEvent(1, 2, -12, JudgementType.Great), default, true);
        field.OnJudgement(new JudgementEvent(2, 5, 0, JudgementType.Miss), default, false);

        Assert.Equal(new[] { JudgementType.Great, JudgementType.Miss },
            visuals.SpritePopups!.ActivePopupsForTesting.Select(p => p.JudgementType));
        Assert.Equal(0, visuals.FontPopups.ActivePopupCount);
        Assert.Equal("-12", visuals.Timing.ActiveStatesForTesting[2]!.Projection.Text);
        Assert.Null(visuals.Timing.ActiveStatesForTesting[5]);
        Assert.Equal(new[] { 2 }, visuals.Notes.Flashes);
        Assert.Equal(new[] { (2, true) }, visuals.Pads.Presses);
#if DEBUG
        Assert.Equal(1, visuals.Effects.SpawnCallCountForTesting);
#endif
        field.Update(0.1, false);
        Assert.Equal(0, visuals.Timing.ActiveStatesForTesting[2]!.ElapsedSeconds);
        Assert.Equal(2, visuals.SpritePopups.ActivePopupCount);
        field.Update(0.1, true);
        Assert.Equal(0.1, visuals.Timing.ActiveStatesForTesting[2]!.ElapsedSeconds, 3);
        field.Update(1, true);
        Assert.Null(visuals.Timing.ActiveStatesForTesting[2]);
        Assert.Equal(0, visuals.SpritePopups.ActivePopupCount);
    }

    [Fact]
    public void Base_ShouldQueryVisibleChartWindowsOnlyWhenTransportIsActive()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        visuals.Notes.EffectiveLookAheadMs = 1000;
        visuals.Notes.PastMs = 100;
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);
        var chart = new ParsedChart("draw-windows.dtx") { Bpm = 120 };
        chart.Notes.Add(new Note { TimeMs = 1200, LaneIndex = 1 });
        chart.Notes.Add(new Note { TimeMs = 2201, LaneIndex = 2 });
        chart.MeasureLines.Add(new MeasureLine { TimeMs = 1100 });
        chart.MeasureLines.Add(new MeasureLine { TimeMs = 2201 });
        chart.BeatMarkers.Add(new BeatMarker { TimeMs = 1100, IsMeasureStart = true });
        chart.BeatMarkers.Add(new BeatMarker { TimeMs = 1600 });
        var manager = new ChartManager(chart);

        field.DrawBase(null!, manager, false, 1200);
        field.DrawBase(null!, null, true, 1200);

        Assert.Empty(visuals.Notes.NoteDraws);
        Assert.Empty(visuals.Notes.OverlayDraws);
        Assert.Empty(visuals.Notes.MeasureDraws);
        Assert.Equal(2, visuals.Pads.DrawCount);
        Assert.Equal(2, visuals.Line.DrawCount);

        field.DrawBase(null!, manager, true, 1200);

        var noteDraw = Assert.Single(visuals.Notes.NoteDraws);
        Assert.Equal(1200, noteDraw.Time);
        Assert.Equal(new[] { 1200.0 }, noteDraw.Times);
        var overlayDraw = Assert.Single(visuals.Notes.OverlayDraws);
        Assert.Equal(1200, overlayDraw.Time);
        Assert.Equal(new[] { 1200.0 }, overlayDraw.Times);
        var measureDraw = Assert.Single(visuals.Notes.MeasureDraws);
        Assert.Equal(1200, measureDraw.Time);
        Assert.Equal(new[] { 1100.0 }, measureDraw.Times);
        var beatDraw = Assert.Single(visuals.Notes.BeatDraws);
        Assert.Equal(1200, beatDraw.Time);
        Assert.Equal(new[] { 1600.0 }, beatDraw.Times);
    }

    [Fact]
    public void Base_ShouldDropNotesOnceJudgedAndLetUnjudgedOnesFallOn()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        visuals.Notes.EffectiveLookAheadMs = 1000;
        visuals.Notes.PastMs = 100;
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);
        var chart = new ParsedChart("hit-notes.dtx") { Bpm = 120 };
        foreach (var ms in new[] { 1000.0, 1010, 1020, 1100, 1110 })
            chart.Notes.Add(new Note { TimeMs = ms, LaneIndex = 1 });
        var manager = new ChartManager(chart);
        var ids = manager.AllNotes.Select(note => note.Id).ToArray();

        field.OnJudgement(new JudgementEvent(ids[0], 1, 50, JudgementType.Good), default, false);
        field.OnJudgement(new JudgementEvent(ids[1], 1, 50, JudgementType.Miss), default, false);
        field.OnJudgement(new JudgementEvent(ids[3], 1, -40, JudgementType.Perfect), default, false);
        field.DrawBase(null!, manager, true, 1060);

        Assert.Equal(new[] { 1020.0, 1110 }, Assert.Single(visuals.Notes.NoteDraws).Times);
        Assert.Equal(new[] { 1020.0, 1110 }, Assert.Single(visuals.Notes.OverlayDraws).Times);
    }

    [Fact]
    public void Base_InOfflineRender_ShouldShowEachNoteUntilItsTimeWhetherJudgedOrNot()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        visuals.Notes.EffectiveLookAheadMs = 1000;
        visuals.Notes.PastMs = 100;
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals, followsNx: false);
        var chart = new ParsedChart("offline-notes.dtx") { Bpm = 120 };
        foreach (var ms in new[] { 990.0, 1000, 1010 })
            chart.Notes.Add(new Note { TimeMs = ms, LaneIndex = 1 });
        var manager = new ChartManager(chart);

        field.OnJudgement(new JudgementEvent(manager.AllNotes[1].Id, 1, 0, JudgementType.Perfect), default, false);
        field.DrawBase(null!, manager, true, 1000);

        Assert.Equal(new[] { 1000.0, 1010 }, Assert.Single(visuals.Notes.NoteDraws).Times);
        Assert.Equal(new[] { 1000.0, 1010 }, Assert.Single(visuals.Notes.OverlayDraws).Times);
    }

    [Fact]
    public void HiddenMeasureAndJudgementLine_ShouldSkipThoseLeavesWithoutHidingNotesOrPads()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        using var field = new LanesPlayfield(resources.Object,
            new ConfigData { LaneDisplayMode = DrumsLaneDisplayMode.LineOff, ShowJudgementLine = false }, visuals);
        var chart = new ParsedChart("hidden-line.dtx");
        chart.Notes.Add(new Note { TimeMs = 1000, LaneIndex = 0 });
        chart.MeasureLines.Add(new MeasureLine { TimeMs = 1000 });
        chart.BeatMarkers.Add(new BeatMarker { TimeMs = 1000 });

        field.DrawBase(null!, new ChartManager(chart), true, 1000);

        Assert.Empty(visuals.Notes.MeasureDraws);
        Assert.Empty(visuals.Notes.BeatDraws);
        Assert.Single(visuals.Notes.NoteDraws);
        Assert.Equal(1, visuals.Pads.DrawCount);
        Assert.Equal(0, visuals.Line.DrawCount);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Hud_ShouldDrawFrameAndRespectComboGateWhileKeepingComboUpdates(bool showCombo, int comboDraws)
    {
        var resources = CreateResources(out _);
        // The plain fill is the CX Neon style; NX skins get the section bar (tested below).
        resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { "Performance.ProgressBarStyle=fill" }));
        var visuals = new RecordingVisuals(resources.Object);
        var fills = new List<(Rectangle Bounds, Color Color, float Depth)>();
        using var field = new LanesPlayfield(resources.Object, new ConfigData { ShowCombo = showCombo }, visuals,
            (_, bounds, color, depth) => fills.Add((bounds, color, depth)));
        field.OnJudgement(new JudgementEvent(1, 0, 0, JudgementType.Perfect),
            new PerformanceFrameState { Combo = 87 }, false);

        field.DrawHud(null!, new PerformanceFrameState { Progress = 0.4f, Life = 0.5f });

        Assert.Equal(new[] { 87 }, visuals.Combo.Values);
        Assert.Equal(comboDraws, visuals.Combo.DrawCount);
        Assert.Equal(1, visuals.Score.DrawCount);
        Assert.Equal(1, visuals.Panel.DrawCount);
        Assert.Equal(1, visuals.Meter.DrawCount);
        var fill = Assert.Single(fills);
        var bar = PerformanceUILayout.Progress.BarBounds;
        var height = (int)(bar.Height * 0.4f);
        Assert.Equal(new Rectangle(bar.X, bar.Bottom - height, bar.Width, height), fill.Bounds);
        Assert.Equal(Color.LightBlue, fill.Color);
        Assert.Equal(0.2f, fill.Depth);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void JudgementFeedback_ShouldDrawOnlyFromHudPassAndIgnoreComboGate(bool showCombo)
    {
        var resources = CreateResources(out _);
        UseLaneTexture(resources);
        var spriteTexture = new Mock<ITexture>();
        var timingTexture = new Mock<ITexture>();
        var visuals = new RecordingVisuals(resources.Object, timingTexture.Object, spriteTexture.Object);
        using var field = new LanesPlayfield(resources.Object, new ConfigData { ShowCombo = showCombo }, visuals);
        var chart = new ParsedChart("feedback-pass.dtx");
        chart.Notes.Add(new Note { TimeMs = 1000, LaneIndex = 2 });
        var manager = new ChartManager(chart);
        var batch = CreateBatch();
        field.OnJudgement(new JudgementEvent(1, 2, -12, JudgementType.Great), default, true);

        field.DrawBase(batch, manager, true, 1000);

        Assert.Equal(0, DrawCallCount(spriteTexture));
        Assert.Equal(0, DrawCallCount(timingTexture));
        Assert.Equal(1, visuals.SpritePopups!.ActivePopupCount);
        Assert.Equal(1, visuals.Timing.ActiveLaneCountForTesting);

        field.DrawHud(batch, default);

        var glyphCount = visuals.Timing.ActiveStatesForTesting[2]!.GlyphCount;
        Assert.Equal(1, DrawCallCount(spriteTexture));
        Assert.Equal(glyphCount, DrawCallCount(timingTexture));
        VerifyFeedbackDraw(spriteTexture, Times.Once());
        VerifyFeedbackDraw(timingTexture, Times.Exactly(glyphCount));
        Assert.Equal(showCombo ? 1 : 0, visuals.Combo.DrawCount);
        Assert.Equal(1, visuals.SpritePopups.ActivePopupCount);
    }

    [Fact]
    public void FontFallbackFeedback_ShouldDrawOnlyFromHudPassAtFeedbackDepth()
    {
        var resources = CreateResources(out _);
        UseLaneTexture(resources);
        var font = new Mock<IFont>();
        resources.Setup(r => r.LoadFont("NotoSerifJP", PerformanceUILayout.Typography.JudgementFontSize))
            .Returns(font.Object);
        var visuals = new RecordingVisuals(resources.Object);
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);
        var batch = CreateBatch();
        field.OnJudgement(new JudgementEvent(1, 2, 0, JudgementType.Perfect), default, false);
        Assert.Equal(1, visuals.FontPopups.ActivePopupCount);

        field.DrawBase(batch, null, true, 0);

        Assert.Equal(0, DrawStringCallCount(font));

        field.DrawHud(batch, default);

        Assert.Equal(1, DrawStringCallCount(font));
        VerifyFontFallback(font, "Perfect", Times.Once());
    }

    [Fact]
    public void Hud_WhenSpriteDrawFailsMidPass_ShouldMigrateToFontFallbackBeforeTiming()
    {
        var resources = CreateResources(out _);
        var font = new Mock<IFont>();
        resources.Setup(r => r.LoadFont("NotoSerifJP", PerformanceUILayout.Typography.JudgementFontSize))
            .Returns(font.Object);
        var order = new List<string>();
        bool spriteDisposed = false;
        var spriteTexture = new Mock<ITexture>();
        spriteTexture.SetupGet(t => t.IsDisposed).Returns(() => spriteDisposed);
        spriteTexture.Setup(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), 0.5f))
            .Callback(() =>
            {
                order.Add("sprite");
                spriteDisposed = true;
                throw new InvalidOperationException("sprite draw failed");
            });
        var timingTexture = new Mock<ITexture>();
        timingTexture.Setup(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), 0.5f))
            .Callback(() => order.Add("timing"));
        font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), "Great", It.IsAny<Vector2>(), It.IsAny<Color>(),
                0f, Vector2.Zero, Vector2.One, SpriteEffects.None, 0.49f))
            .Callback(() => order.Add("font"));
        var visuals = new RecordingVisuals(resources.Object, timingTexture.Object, spriteTexture.Object,
            texture => texture.IsDisposed);
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);
        field.OnJudgement(new JudgementEvent(1, 2, -12, JudgementType.Great), default, true);
        Assert.Equal(1, visuals.SpritePopups!.ActivePopupCount);

        field.DrawHud(CreateBatch(), default);

        var expectedOrder = new List<string> { "sprite", "font" };
        expectedOrder.AddRange(Enumerable.Repeat("timing", visuals.Timing.ActiveStatesForTesting[2]!.GlyphCount));
        Assert.Equal(expectedOrder, order);
        Assert.Equal(0, visuals.SpritePopups.ActivePopupCount);
        Assert.Equal(1, visuals.FontPopups.ActivePopupCount);
        Assert.Equal(1, visuals.Timing.ActiveLaneCountForTesting);
    }

    private static SpriteBatch CreateBatch() =>
        (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

    private static void UseLaneTexture(Mock<IResourceManager> resources)
    {
        var value = new Mock<ITexture>().Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.LaneStrips, out value)).Returns(true);
    }

    private static int DrawCallCount(Mock<ITexture> texture) =>
        texture.Invocations.Count(i => i.Method.Name == "Draw");

    private static int DrawStringCallCount(Mock<IFont> font) =>
        font.Invocations.Count(i => i.Method.Name == "DrawString");

    private static void VerifyFeedbackDraw(Mock<ITexture> texture, Times times) =>
        texture.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
            It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), 0.5f), times);

    private static void VerifyFontFallback(Mock<IFont> font, string text, Times times) =>
        font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), text, It.IsAny<Vector2>(), It.IsAny<Color>(),
            0f, Vector2.Zero, Vector2.One, SpriteEffects.None, 0.49f), times);

    [Fact]
    public void Update_ShouldAdvanceHudAndPadsThroughoutLoadingAndGameplayLeavesOnlyWhenActive()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);
        field.OnJudgement(new JudgementEvent(1, 0, 0, JudgementType.Perfect), default, false);

        field.Update(0.1, false);
        Assert.Equal(0, visuals.Notes.UpdateCount);
        Assert.Equal(1, visuals.Pads.UpdateCount);
        Assert.Equal(1, visuals.Combo.UpdateCount);
        Assert.Equal(1, visuals.FontPopups.ActivePopupCount);
        field.Update(1, true);

        Assert.Equal(1, visuals.Notes.UpdateCount);
        Assert.Equal(2, visuals.Pads.UpdateCount);
        Assert.Equal(2, visuals.Combo.UpdateCount);
        Assert.Equal(0, visuals.FontPopups.ActivePopupCount);
    }

    [Fact]
    public void Dispose_ShouldReleaseAllOwnedLeavesAndTexturesExactlyOnce()
    {
        var resources = CreateResources(out var pixel);
        var assets = new List<Mock<ITexture>>();
        var releasedPaths = new List<string>();
        var paths = new[]
        {
            TexturePath.LaneStrips, TexturePath.HitBar, TexturePath.GaugeFrame, TexturePath.GaugeFill,
            TexturePath.ProgressFrame, TexturePath.SkillPanel
        };
        foreach (var path in paths)
        {
            var texture = new Mock<ITexture>();
            texture.SetupGet(t => t.Width).Returns(100);
            texture.SetupGet(t => t.Height).Returns(100);
            texture.Setup(t => t.RemoveReference()).Callback(() => releasedPaths.Add(path));
            var value = texture.Object;
            resources.Setup(r => r.TryLoadTexture(path, out value)).Returns(true);
            assets.Add(texture);
        }
        var timingTexture = new Mock<ITexture>();
        var spriteTexture = new Mock<ITexture>();
        var visuals = new RecordingVisuals(resources.Object, timingTexture.Object, spriteTexture.Object);
        var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);

        field.Dispose();
        field.Dispose();

        Assert.Equal(new[] { "line", "score", "combo", "panel", "meter", "notes", "pads" }, visuals.Disposals);
        pixel.Verify(t => t.RemoveReference(), Times.Once);
        foreach (var texture in assets)
            texture.Verify(t => t.RemoveReference(), Times.Once);
        timingTexture.Verify(t => t.RemoveReference(), Times.Once);
        spriteTexture.Verify(t => t.RemoveReference(), Times.Once);
        Assert.Equal(paths, releasedPaths);
    }

    [Fact]
    public void LoadSkillPanelTextureWhenInvalidTextureIsCached_ShouldRemoveReferenceInsteadOfDisposing()
    {
        var resources = new Mock<IResourceManager>();
        var thinCached = new Mock<ITexture>();
        thinCached.SetupGet(t => t.Width).Returns(1);
        thinCached.SetupGet(t => t.Height).Returns(10);
        var value = thinCached.Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.SkillPanel, out value)).Returns(true);

        var result = LanesPlayfield.LoadSkillPanelTexture(resources.Object, SkinTheme.Empty);

        Assert.Null(result);
        thinCached.Verify(t => t.RemoveReference(), Times.Once);
        thinCached.Verify(t => t.Dispose(), Times.Never);
    }

    [Fact]
    public void DisposeWhenOwnedTextureIsUncachedFallback_ShouldDisposeInsteadOfRemovingReference()
    {
        var resources = CreateResources(out var pixel);
        var fallback = new Mock<ITexture>();
        var value = fallback.Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.LaneStrips, out value)).Returns(false);
        var visuals = new RecordingVisuals(resources.Object);
        var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals);

        field.Dispose();

        fallback.Verify(t => t.Dispose(), Times.Once);
        fallback.Verify(t => t.RemoveReference(), Times.Never);
        pixel.Verify(t => t.RemoveReference(), Times.Once);
    }

    [Fact]
    public void LanesVisualFactoryWhenWhitePixelIsNull_ShouldReturnNoOpJudgementLine()
    {
        var device = (GraphicsDevice)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GraphicsDevice));
        var factory = new LanesVisualFactory(device, new Mock<IResourceManager>().Object, null, null, followsNx: true);

        using var line = factory.CreateLine();

        Assert.Same(NullJudgementLine.Instance, line);
        line.Update(0.016);
        line.Draw(null!);
    }

    [Fact]
    public void Hud_WithNxSkin_ShouldDrawSectionBarStripesFillAndPlayedSections()
    {
        var resources = CreateResources(out _);
        var visuals = new RecordingVisuals(resources.Object);
        var fills = new List<(Rectangle Bounds, Color Color, float Depth)>();
        using var field = new LanesPlayfield(resources.Object, new ConfigData(), visuals,
            (_, bounds, color, depth) => fills.Add((bounds, color, depth)));
        var chart = new ChartManager(new ParsedChart("test.dtx")
        {
            Notes =
            {
                new Note { LaneIndex = 3, TimeMs = 0 },
                new Note { LaneIndex = 3, TimeMs = 9000 },
            },
            DurationMs = 10_000
        });

        field.DrawBase(null!, chart, false, 0);
        field.OnJudgement(new JudgementEvent(chart.AllNotes[0].Id, 3, 0, JudgementType.Perfect),
            new PerformanceFrameState(), false);
        field.DrawHud(null!, new PerformanceFrameState { Progress = 0.5f, TotalMs = 10_000 });

        Assert.Equal(108, fills.Count(f => f.Depth == LanesPlayfield.SectionBarStripeDepth));
        var fillLayer = fills.Where(f => f.Depth == LanesPlayfield.SectionBarFillDepth).ToList();
        Assert.Contains(fillLayer, f => f.Color == ProgressSectionBar.FillEdgeColor && f.Bounds.Y == 15 + 540 - 284);
        var blocks = fills.Where(f => f.Depth == LanesPlayfield.SectionBarBlockDepth).ToList();
        // The span is 9500 ms (duration less the 500 ms tail). At 5000 ms section 0 (the
        // hit note) is cleared, sections 33-63 lie ahead and 1-32 hold no notes.
        Assert.Contains(blocks, b => b.Color == ProgressSectionBar.ClearedColor && b.Bounds.Bottom == 15 + 540);
        Assert.Equal(31, blocks.Count(b => b.Color == ProgressSectionBar.UpcomingColor));
        Assert.Equal(32, blocks.Count);
    }

    private static Mock<IResourceManager> CreateResources(out Mock<ITexture> pixel)
    {
        pixel = new Mock<ITexture>();
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CreateTextureFromColor(Color.White)).Returns(pixel.Object);
        return resources;
    }

    internal sealed class RecordingVisuals : ILanesVisualFactory
    {
        private readonly IResourceManager _resources;
        private readonly ITexture? _spriteTexture;
        private readonly Func<ITexture, bool>? _invalidSpriteTexture;
        public readonly List<string> Disposals = new();
        public readonly NotesLeaf Notes;
        public readonly PadsLeaf Pads;
        public readonly LineLeaf Line;
        public readonly ScoreLeaf Score;
        public readonly ComboLeaf Combo;
        public readonly PanelLeaf Panel;
        public readonly MeterLeaf Meter;
        public readonly NxAttackEffectManager Effects;
        public readonly JudgementTextPopupManager FontPopups;
        public readonly HitTimingFeedbackDisplay Timing;
        public SpriteJudgementTextPopupManager? SpritePopups;
        public readonly InvalidOperationException Failure = new("combo construction failed");
        public bool FailOnCombo;
        public bool ThrowOnScoreDispose;

        public RecordingVisuals(IResourceManager resources, ITexture? timingTexture = null, ITexture? spriteTexture = null,
            Func<ITexture, bool>? invalidSpriteTexture = null)
        {
            _resources = resources;
            _spriteTexture = spriteTexture;
            _invalidSpriteTexture = invalidSpriteTexture;
            Notes = new NotesLeaf(Disposals);
            Pads = new PadsLeaf(Disposals);
            Line = new LineLeaf(Disposals);
            Score = new ScoreLeaf(Disposals, () => ThrowOnScoreDispose);
            Combo = new ComboLeaf(Disposals);
            Panel = new PanelLeaf(Disposals);
            Meter = new MeterLeaf(Disposals);
            Effects = new NxAttackEffectManager(resources);
            FontPopups = new JudgementTextPopupManager(resources);
            Timing = timingTexture == null
                ? new HitTimingFeedbackDisplay(resources)
                : HitTimingFeedbackDisplay.CreateForTesting(timingTexture,
                    isInvalidTexture: spriteTexture == null ? null : _ => false);
        }

        public LaneBackgroundRenderer CreateBackground() => new(_resources);
        public ILanesJudgementLine CreateLine() => Line;
        public ILanesScoreDisplay CreateScore() => Score;
        public ILanesComboDisplay CreateCombo() => FailOnCombo ? throw Failure : Combo;
        public ILanesSkillPanel CreateSkillPanel() => Panel;
        public ILanesSkillMeter CreateSkillMeter() => Meter;
        public ILanesNoteRenderer CreateNotes() => Notes;
        public NxAttackEffectManager CreateEffects() => Effects;
        public JudgementTextPopupManager CreateFontPopups() => FontPopups;
        public SpriteJudgementTextPopupManager CreateSpritePopups(Action<JudgementEvent> fallback) =>
            SpritePopups = _spriteTexture == null
                ? new SpriteJudgementTextPopupManager(_resources, fallback)
                : SpriteJudgementTextPopupManager.CreateForTesting(_spriteTexture, fallback,
                    isInvalidTexture: _invalidSpriteTexture ?? (_ => false));
        public HitTimingFeedbackDisplay CreateTiming() => Timing;
        public ILanesPadRenderer CreatePads() => Pads;
    }

    internal sealed class NotesLeaf(List<string> disposals) : ILanesNoteRenderer
    {
        public readonly List<double> Bpms = new();
        public readonly List<int> Speeds = new();
        public readonly List<int> Flashes = new();
        public readonly List<(double Time, double[] Times)> NoteDraws = new();
        public readonly List<(double Time, double[] Times)> OverlayDraws = new();
        public readonly List<(double Time, double[] Times)> MeasureDraws = new();
        public readonly List<(double Time, double[] Times)> BeatDraws = new();
        public int UpdateCount;
        public double EffectiveLookAheadMs { get; set; } = 1200;
        public double PastMs { get; set; } = 100;
        public void SetBpm(double bpm) => Bpms.Add(bpm);
        public void SetScrollSpeed(int speed) => Speeds.Add(speed);
        public void TriggerLaneFlash(int lane) => Flashes.Add(lane);
        public void Update(double deltaTime) => UpdateCount++;
        public void DrawNotes(SpriteBatch batch, IEnumerable<Note> notes, double time) =>
            NoteDraws.Add((time, notes.Select(n => n.TimeMs).ToArray()));
        public void DrawMeasureLines(SpriteBatch batch, IEnumerable<MeasureLine> lines, double time) =>
            MeasureDraws.Add((time, lines.Select(l => l.TimeMs).ToArray()));
        public void DrawBeatLines(SpriteBatch batch, IEnumerable<BeatMarker> beats, double time) =>
            BeatDraws.Add((time, beats.Select(b => b.TimeMs).ToArray()));
        public void DrawNoteOverlays(SpriteBatch batch, IEnumerable<Note> notes, double time) =>
            OverlayDraws.Add((time, notes.Select(n => n.TimeMs).ToArray()));
        public void Dispose() => disposals.Add("notes");
    }

    internal sealed class PadsLeaf(List<string> disposals) : ILanesPadRenderer
    {
        public readonly List<(int, bool)> Presses = new();
        public int UpdateCount;
        public int DrawCount;
        public void TriggerPadPress(int lane, bool judged) => Presses.Add((lane, judged));
        public void Update(double deltaTime) => UpdateCount++;
        public void Draw(SpriteBatch batch) => DrawCount++;
        public void Dispose() => disposals.Add("pads");
    }

    internal sealed class LineLeaf(List<string> disposals) : ILanesJudgementLine
    {
        public int DrawCount;
        public void Update(double deltaTime) { }
        public void Draw(SpriteBatch batch) => DrawCount++;
        public void Dispose() => disposals.Add("line");
    }

    internal sealed class ScoreLeaf(List<string> disposals, Func<bool> shouldThrow) : ILanesScoreDisplay
    {
        public readonly List<int> Values = new();
        public int DrawCount;
        public Action<int>? OnSet;
        public int Score { set { Values.Add(value); OnSet?.Invoke(value); } }
        public void Update(double deltaTime) { }
        public void Draw(SpriteBatch batch) => DrawCount++;
        public void Dispose()
        {
            disposals.Add("score");
            if (shouldThrow()) throw new InvalidOperationException("score dispose failed");
        }
    }

    internal sealed class ComboLeaf(List<string> disposals) : ILanesComboDisplay
    {
        public readonly List<int> Values = new();
        public int UpdateCount;
        public int DrawCount;
        public int Combo { set => Values.Add(value); }
        public void Update(double deltaTime) => UpdateCount++;
        public void Draw(SpriteBatch batch) => DrawCount++;
        public void Dispose() => disposals.Add("combo");
    }

    internal sealed class PanelLeaf(List<string> disposals) : ILanesSkillPanel
    {
        public int DrawCount;
        public void Update(double deltaTime) { }
        public void Draw(SpriteBatch batch, in PerformanceFrameState frame) => DrawCount++;
        public void Dispose() => disposals.Add("panel");
    }

    internal sealed class MeterLeaf(List<string> disposals) : ILanesSkillMeter
    {
        public readonly List<double> Values = new();
        public int DrawCount;
        public double Skill { set => Values.Add(value); }
        public void Update(double deltaTime) { }
        public void Draw(SpriteBatch batch) => DrawCount++;
        public void Dispose() => disposals.Add("meter");
    }
}
