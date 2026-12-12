using System;
using System.Collections.Generic;
using System.Linq;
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
using MeasureLine = DTXMania.Game.Lib.Song.Components.MeasureLine;
using TabHud = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.TabHud;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class TabPlayfieldTests
{
    internal static TabHudDisplay CreateHud(Mock<IFont>? font = null, TabModeArt? art = null)
    {
        font ??= new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns<string>(s => new Vector2(s.Length * 5, 10));
        font.SetupGet(f => f.LineSpacing).Returns(10);
        // Full baked coverage: the title/artist display candidates are kept, so
        // the HUD acquires exactly the seven role fonts it always has.
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
        return new TabHudDisplay(null, "Title", "Artist", null, null, art, null,
            (_, _) => font.Object, (_, _, _, _) => { }, (_, _, _, _, _) => { });
    }

    internal static TabHudDisplay CreateUnreadyHud() =>
        new(null, "Title", "Artist", null, null, null, null,
            (_, _) => throw new InvalidOperationException("font unavailable"),
            (_, _, _, _) => { }, (_, _, _, _, _) => { });

    internal static Mock<IResourceManager> Resources(bool complete = true)
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(complete);
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>())).Returns(font.Object);
        return resources;
    }

    internal static TabPlayfield? Create(Mock<IResourceManager> resources, TabHudDisplay? hud,
        IReadOnlySet<int>? automated = null, bool hideCombo = false, NotationChart? chart = null) =>
        TabPlayfield.Create(resources.Object, chart ?? new NotationChart(Array.Empty<NotationMeasure>()),
            new[] { new MeasureLine { Bar = 0, TimeMs = 0 } }, null,
            automated ?? new HashSet<int>(), hideCombo, (_, _) => hud);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrawHud_ShouldRespectFrozenHideComboWithPositiveCombo(bool hideCombo)
    {
        var font = new Mock<IFont>();
        var hud = CreateHud(font);
        using var field = Create(Resources(), hud, hideCombo: hideCombo)!;

        field.DrawHud(null!, new PerformanceFrameState { Combo = 17, FastCount = 3, SlowCount = 4 });

        font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), "17", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Exactly(hideCombo ? 0 : 5));
        font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), "COMBO", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Exactly(hideCombo ? 0 : 2));
        font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), "3/4", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Once);
    }

    [Fact]
    public void Feedback_ShouldKeepManualPopupForPartialAutoplayAndFlashHitAndMiss()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud, new HashSet<int> { 3 })!;

        field.OnLaneInput(5);
        Assert.Equal(1f, hud.FlashTimersForTesting[5]);
        Assert.Equal(PerformanceUILayout.GetLaneColor(5), hud.FlashColorsForTesting[5]);
        field.OnJudgement(new JudgementEvent(1, 5, -12, JudgementType.Perfect), default, true);
        var playerPopup = hud.PopupForTesting;
        Assert.Equal("PERFECT", playerPopup!.Text);
        Assert.Equal("-12", hud.PopupTimingForTesting.Text);
        Assert.False(hud.PopupTimingForTesting.IsSlow);
        field.OnJudgement(new JudgementEvent(2, 3, 0, JudgementType.Perfect), default, false);
        Assert.Same(playerPopup, hud.PopupForTesting);
        Assert.Equal(1f, hud.FlashTimersForTesting[3]);
        field.OnJudgement(new JudgementEvent(3, 5, 0, JudgementType.Miss), default, false);
        Assert.Equal("MISS", hud.PopupForTesting!.Text);
        Assert.Null(hud.PopupTimingForTesting.Text);
        Assert.Equal(hud.Palette.Danger, hud.FlashColorsForTesting[5]);
        field.Update(1, gameplayActive: false);
        Assert.Equal(0f, hud.FlashTimersForTesting[5]);
    }

    [Fact]
    public void FeedbackFullAutoplay_ShouldReplacePopupWithoutTiming()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud, Enumerable.Range(0, PerformanceUILayout.LaneCount).ToHashSet())!;

        field.OnJudgement(new JudgementEvent(1, 3, 0, JudgementType.Perfect), default, false);

        Assert.Equal("PERFECT", hud.PopupForTesting!.Text);
        Assert.Null(hud.PopupTimingForTesting.Text);
        Assert.Equal(1f, hud.FlashTimersForTesting[3]);
    }

    [Fact]
    public void FeedbackManualHitWithTimingHidden_ShouldStillShowPopup()
    {
        var hud = CreateHud();
        using var field = Create(Resources(), hud)!;
        field.OnJudgement(new JudgementEvent(1, 3, -12, JudgementType.Perfect), default, false);
        Assert.Equal("PERFECT", hud.PopupForTesting!.Text);
        Assert.Null(hud.PopupTimingForTesting.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructionWhenStripOrHudUnready_ShouldReleasePartialResources(bool completeStrip)
    {
        var resources = Resources(completeStrip);
        var font = resources.Object.LoadFont("Bravura-Notation", 60);
        Assert.NotNull(font);
        using var hud = CreateHud();
        var candidate = TabPlayfield.Create(resources.Object, new NotationChart(Array.Empty<NotationMeasure>()),
            Array.Empty<MeasureLine>(), null, new HashSet<int>(), false,
            (_, _) => { hud.Dispose(); return hud; });

        Assert.Null(candidate);
        Mock.Get(font).Verify(f => f.RemoveReference(), Times.Exactly(2));
        Assert.Equal(!completeStrip, hud.IsReady);
    }

    [Fact]
    public void ConstructionWhenHudFactoryThrows_ShouldReleaseStripAndPreserveFailure()
    {
        var resources = Resources();
        var font = resources.Object.LoadFont("Bravura-Notation", 60);
        Assert.NotNull(font);
        var failure = new InvalidOperationException("HUD failure");
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            TabPlayfield.Create(resources.Object, new NotationChart(Array.Empty<NotationMeasure>()),
                Array.Empty<MeasureLine>(), null, new HashSet<int>(), false, (_, _) => throw failure)));
        Mock.Get(font).Verify(f => f.RemoveReference(), Times.Exactly(2));
    }

    [Fact]
    public void DisposeWhenStripReleaseThrows_ShouldStillDisposeHudAndReleaseArt()
    {
        var resources = new Mock<IResourceManager>();
        var theme = SkinTheme.Parse(new[] { "Tab.StripTexture=Graphics/tab.png" });
        resources.SetupGet(r => r.CurrentTheme).Returns(theme);
        var art = new Mock<ITexture>();
        art.SetupGet(t => t.Width).Returns(100);
        art.SetupGet(t => t.Height).Returns(100);
        var artValue = art.Object;
        resources.Setup(r => r.TryLoadTexture("Graphics/tab.png", out artValue)).Returns(true);
        var bravura = new Mock<IFont>();
        var labels = new Mock<IFont>();
        bravura.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
        var failure = new InvalidOperationException("font release");
        bravura.Setup(f => f.RemoveReference()).Throws(failure);
        resources.Setup(r => r.LoadFont("Bravura-Notation", It.IsAny<int>())).Returns(bravura.Object);
        resources.Setup(r => r.LoadFont("ShareTechMono", It.IsAny<int>())).Returns(labels.Object);
        var hudFont = new Mock<IFont>();
        var hud = CreateHud(hudFont);
        var field = Create(resources, hud)!;

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(field.Dispose));
        field.Dispose();

        bravura.Verify(f => f.RemoveReference(), Times.Once);
        labels.Verify(f => f.RemoveReference(), Times.Once);
        hudFont.Verify(f => f.Dispose(), Times.Exactly(7));
        art.Verify(t => t.RemoveReference(), Times.Once);
        Assert.False(hud.IsReady);
    }

    [Fact]
    public void HudFontFailureWhenEarlierFontDisposeThrows_ShouldStillDisposeRemainingFonts()
    {
        var first = new Mock<IFont>();
        var second = new Mock<IFont>();
        var cleanupFailure = new InvalidOperationException("font cleanup");
        first.Setup(f => f.Dispose()).Throws(cleanupFailure);
        int index = 0;
        Assert.Same(cleanupFailure, Assert.Throws<InvalidOperationException>(() =>
            new TabHudDisplay(null, "Title", "Artist", null, null, null, null,
                (_, _) => ++index switch
                {
                    1 => first.Object,
                    2 => second.Object,
                    _ => throw new InvalidOperationException("font load")
                },
                (_, _, _, _) => { }, (_, _, _, _, _) => { })));
        first.Verify(f => f.Dispose(), Times.Once);
        second.Verify(f => f.Dispose(), Times.Once);
    }

    #region Position panel drawing (HPA-773)

    private static PerformanceFrameState Frame(ChartPosition? position) => new() { Position = position };

    private static bool IsPanelLine(string text) =>
        text.StartsWith("BPM ", StringComparison.Ordinal)
        || text.StartsWith("MEASURE ", StringComparison.Ordinal)
        || text.StartsWith("Chart ", StringComparison.Ordinal);

    private static List<string> PanelTexts(IEnumerable<string> drawn) => drawn.Where(IsPanelLine).ToList();

    private static int CountMeasurements(Mock<IFont> font, string prefix) =>
        font.Invocations.Count(i =>
            i.Method.Name == nameof(IFont.MeasureString)
            && i.Arguments[0] is string s
            && s.StartsWith(prefix, StringComparison.Ordinal));

    [Fact]
    public void DrawHud_FirstFrameWithNullPosition_ShouldRenderPanelPlaceholders()
    {
        var font = new Mock<IFont>();
        using var hud = CreateHud(font);

        hud.Draw(null, Frame(null), hideCombo: true);

        font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), "BPM --", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Once);
        font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), "MEASURE --", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Once);
        font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.Is<string>(s => s.StartsWith("Chart ", StringComparison.Ordinal)),
            It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawHud_PositionTransitions_ShouldUpdatePanelTextEachChange()
    {
        var drawn = new List<string>();
        var font = new Mock<IFont>();
        font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback<SpriteBatch, string, Vector2, Color, float, Vector2, Vector2, SpriteEffects, float>(
                (_, text, _, _, _, _, _, _, _) => drawn.Add(text));
        using var hud = CreateHud(font);

        // Each frame's panel text is asserted exactly — the return to null must
        // draw BOTH placeholders again, not only BPM --.
        hud.Draw(null, Frame(null), false);
        Assert.Equal(new[] { "BPM --", "MEASURE --" }, PanelTexts(drawn));

        // Non-unity speed so the Chart subline row exists: exactly three value rows.
        drawn.Clear();
        hud.Draw(null, Frame(new ChartPosition(120, 90, 3, 24, 75)), false);
        Assert.Equal(new[] { "BPM 90", "MEASURE 3 / 24", "Chart 120 | 0.75x" }, PanelTexts(drawn));

        drawn.Clear();
        hud.Draw(null, Frame(null), false);
        Assert.Equal(new[] { "BPM --", "MEASURE --" }, PanelTexts(drawn));
    }

    [Fact]
    public void DrawHud_RepeatedIdenticalFrames_ShouldMeasureEachPanelLineOnce()
    {
        var font = new Mock<IFont>();
        using var hud = CreateHud(font);
        var frame = Frame(new ChartPosition(120, 90, 3, 24, 75));

        hud.Draw(null, frame, false);
        hud.Draw(null, frame, false);

        // The repeated draw must not re-fit any panel line: exactly one
        // measurement per line across both draws (unrelated HUD strings are
        // excluded by the prefixes).
        font.Verify(f => f.MeasureString(It.Is<string>(s => s.StartsWith("BPM ", StringComparison.Ordinal))), Times.Once);
        font.Verify(f => f.MeasureString(It.Is<string>(s => s.StartsWith("MEASURE ", StringComparison.Ordinal))), Times.Once);
        font.Verify(f => f.MeasureString(It.Is<string>(s => s.StartsWith("Chart ", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public void DrawHud_OverlongPosition_ShouldTruncateLinesAndSteadyStateReuseCache()
    {
        var font = new Mock<IFont>();
        using var hud = CreateHud(font);
        var frame = Frame(new ChartPosition(1e70, 1e70, 3, 24, 75));

        hud.Draw(null, frame, false);
        int bpmMeasurements = CountMeasurements(font, "BPM ");
        int chartMeasurements = CountMeasurements(font, "Chart ");

        // The overlong lines need the truncation helper's candidate search.
        Assert.True(bpmMeasurements > 1, "expected several candidate measurements while truncating BPM");
        Assert.True(chartMeasurements > 1, "expected several candidate measurements while truncating Chart");

        hud.Draw(null, frame, false);

        // A steady-state redraw of the identical frame reuses the cached fitted
        // strings — per-line measurement counts stay unchanged.
        Assert.Equal(bpmMeasurements, CountMeasurements(font, "BPM "));
        Assert.Equal(chartMeasurements, CountMeasurements(font, "Chart "));
    }

    [Fact]
    public void DrawHud_PanelLines_ShouldStayInsideThePositionPanel()
    {
        var drawn = new List<(string Text, Vector2 Position, Vector2 Scale)>();
        var font = new Mock<IFont>();
        using var hud = CreateHud(font);
        // Capture each row through the same IFont seam the production DrawText
        // calls (the 9-arg DrawString overload, 7th arg = scale).
        font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback<SpriteBatch, string, Vector2, Color, float, Vector2, Vector2, SpriteEffects, float>(
                (_, text, position, _, _, _, scale, _, _) => drawn.Add((text, position, scale)));

        // Huge values with a non-unity speed: all three rows exist and the BPM /
        // Chart rows are overlong, so every drawn row must be truncated inside.
        var position = new ChartPosition(1e70, 1e70, 2147483647, 2147483647, 75);
        hud.Draw(null, Frame(position), false);

        var fitted = TabHudDisplay.FormatPositionPanel(position);
        var panel = new Rectangle(PerformanceUILayout.TabHud.PositionPanelLeft, PerformanceUILayout.TabHud.PositionPanelTop,
            PerformanceUILayout.TabHud.PositionPanelRight - PerformanceUILayout.TabHud.PositionPanelLeft,
            PerformanceUILayout.TabHud.PositionPanelBottom - PerformanceUILayout.TabHud.PositionPanelTop);
        // The exact text width budget DrawPositionPanel truncates against.
        int budget = panel.Width - 2 * PerformanceUILayout.TabHud.PanelPaddingX;
        var panelLines = drawn.Where(d => IsPanelLine(d.Text)).ToList();

        // Exactly the three expected rows were drawn — none may spill or vanish.
        Assert.Equal(3, panelLines.Count);
        var bpmRow = Assert.Single(panelLines.Where(d => d.Text.StartsWith("BPM ", StringComparison.Ordinal)).ToList());
        var measureRow = Assert.Single(panelLines.Where(d => d.Text.StartsWith("MEASURE ", StringComparison.Ordinal)).ToList());
        var chartRow = Assert.Single(panelLines.Where(d => d.Text.StartsWith("Chart ", StringComparison.Ordinal)).ToList());

        // Rows must be vertically separated in draw order, not merely inside the
        // panel independently: the speed row is bottom-anchored, so insufficient
        // inset/gap constants can overlap it with MEASURE at real font heights.
        Assert.True(bpmRow.Position.Y + font.Object.LineSpacing * bpmRow.Scale.Y < measureRow.Position.Y,
            $"BPM row at {bpmRow.Position} overlaps MEASURE row at {measureRow.Position}");
        Assert.True(measureRow.Position.Y + font.Object.LineSpacing * measureRow.Scale.Y < chartRow.Position.Y,
            $"MEASURE row at {measureRow.Position} overlaps speed row at {chartRow.Position}");

        // The overlong BPM and Chart rows really were truncated — and to the
        // LONGEST fitting prefix, not an arbitrary fallback like "BPM --"; the
        // MEASURE row fits even at int.MaxValue, so it keeps its full text.
        AssertTruncatedToLongestFittingPrefix(bpmRow.Text, fitted.BpmLine, budget);
        AssertTruncatedToLongestFittingPrefix(chartRow.Text, fitted.SpeedLine!, budget);
        Assert.Equal(fitted.MeasureLine, measureRow.Text);

        foreach (var (text, pos, scale) in panelLines)
        {
            Vector2 size = font.Object.MeasureString(text) * scale;
            Assert.True(pos.X >= panel.Left && pos.X + size.X <= panel.Right
                && pos.Y >= panel.Top && pos.Y + size.Y <= panel.Bottom,
                $"'{text}' at {pos} scale {scale} (measured {size.X}x{size.Y}) escapes the panel {panel}");
        }
    }

    // At the CreateHud mock metrics (width = s.Length * 5) the drawn row must
    // be the longest prefix of the original that fits the budget, ellipsized.
    private static void AssertTruncatedToLongestFittingPrefix(string drawn, string original, int budget)
    {
        Assert.EndsWith("...", drawn);
        Assert.True(drawn.Length < original.Length, $"'{drawn}' is not shorter than the untruncated '{original}'");
        Assert.StartsWith(drawn[..^3], original);
        Assert.True(drawn.Length * 5 <= budget, $"'{drawn}' measures {drawn.Length * 5}px, over the {budget}px budget");
        Assert.True((drawn.Length + 1) * 5 > budget,
            $"one more character before the ellipsis ({(drawn.Length + 1) * 5}px) still fits the {budget}px budget — not the longest fitting prefix");
    }

    #endregion

    #region Combo milestone ring + TabHitEffects wiring (HPA-724)

    private static Mock<ITexture> Texture(int width, int height)
    {
        var texture = new Mock<ITexture>();
        texture.SetupGet(t => t.Width).Returns(width);
        texture.SetupGet(t => t.Height).Returns(height);
        return texture;
    }

    // Ring-only art: the optional combo-ring slot pointing at a mock texture
    // (square 150×150 by default; the aspect test passes a non-square size).
    internal static (TabModeArt Art, Mock<ITexture> Ring) ArtWithRing(int width = 150, int height = 150)
    {
        var ring = Texture(width, height);
        var resources = new Mock<IResourceManager>();
        ITexture value = ring.Object;
        resources.Setup(r => r.TryLoadTexture("Graphics/7_Tab_comboring.png", out value)).Returns(true);
        var art = TabModeArt.Load(resources.Object,
            SkinTheme.Parse(new[] { "Tab.ComboRingTexture=Graphics/7_Tab_comboring.png" }));
        return (art, ring);
    }

    // The optional sequence list records every DrawString text in call order so
    // a texture draw can be ordered against the font draws (ring behind digits).
    private static List<(string Text, Color Color, float Depth, Vector2 Position)> CaptureFontDraws(
        Mock<IFont> font, List<string>? sequence = null)
    {
        var draws = new List<(string, Color, float, Vector2)>();
        font.Setup(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback<SpriteBatch, string, Vector2, Color, float, Vector2, Vector2, SpriteEffects, float>(
                (_, text, position, color, _, _, _, _, depth) =>
                {
                    draws.Add((text, color, depth, position));
                    sequence?.Add(text);
                });
        return draws;
    }

    // A draw sits in the combo-digit block when it is on the digit row (top 90)
    // or its ±1.5 px glow plane, centered on the hit-feedback axis (220) for its
    // mock-metrics width (len × 5 px): catches a gold "0"/stale digits AND their
    // glow copies regardless of text, while stat-row zeros (other rows) stay allowed.
    private static bool IsComboDigitDraw((string Text, Color Color, float Depth, Vector2 Position) d) =>
        MathF.Abs(d.Position.Y - 90f) <= 1.5f
        && MathF.Abs(d.Position.X - (220f - d.Text.Length * 2.5f)) <= 1.5f;

    [Fact]
    public void DrawHud_ComboMilestoneActive_ShouldDrawRingBehindGoldNumberWithGoldGlow()
    {
        var font = new Mock<IFont>();
        var (art, ring) = ArtWithRing();
        using var hud = CreateHud(font, art);
        var sequence = new List<string>();
        var draws = CaptureFontDraws(font, sequence);
        ring.Setup(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback(() => sequence.Add("ring"));
        hud.NotifyCombo(100);

        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, hideCombo: false);

        // Spawn point, pinned independently of the production constants: at the
        // mock metrics "100" measures 15×10 px and sits at (220 − 7.5, 90), so
        // its center is (220, 95); scale 0.35 gives 150 × 0.35 = 52.5 → 52 px
        // rounded (MathF.Round halves to even), alpha 1 keeps the CX Neon gold
        // 0xF7CA41 = (247, 202, 65, 255), and the ring plane is exactly depth
        // 0.175 between the bar fill and the text shadow.
        ring.Verify(t => t.Draw(null!, new Rectangle(194, 69, 52, 52), null,
            new Color(247, 202, 65, 255), 0f, Vector2.Zero, SpriteEffects.None, 0.175f), Times.Once);
        // The ring must render BEFORE the digits so it sits behind them.
        Assert.True(sequence.IndexOf("ring") < sequence.IndexOf("100"),
            "expected the ring draw before the first '100' digit draw");

        // Gold number: four gold glow copies on the shadow plane, then the gold text.
        var comboDraws = draws.Where(d => d.Text == "100").ToList();
        Assert.Equal(5, comboDraws.Count);
        Assert.All(comboDraws.Take(4), d =>
        {
            Assert.Equal(hud.Palette.Perfect * TabHud.GlowAlpha, d.Color);
            Assert.Equal(TabHud.DepthTextShadow, d.Depth);
        });
        Assert.Equal(hud.Palette.Perfect, comboDraws[4].Color);
        Assert.Equal(TabHud.DepthText, comboDraws[4].Depth);

        // Score glow stays Accent in the same frame; caption word unchanged.
        var scoreDraws = draws.Where(d => d.Text == "0000000").ToList(); // D7-formatted zero score
        Assert.Equal(5, scoreDraws.Count);
        Assert.All(scoreDraws.Take(4), d => Assert.Equal(hud.Palette.Accent * TabHud.GlowAlpha, d.Color));
        Assert.Equal(hud.Palette.TextPrimary, scoreDraws[4].Color);
        Assert.Equal(2, draws.Count(d => d.Text == "COMBO"));
    }

    [Fact]
    public void DrawHud_ComboMilestoneMidway_ShouldExpandRingAndFadeItsTint()
    {
        var font = new Mock<IFont>();
        var (art, ring) = ArtWithRing();
        using var hud = CreateHud(font, art);
        hud.NotifyCombo(100);

        // Halfway through the 0.5 s ring: linear expansion and fade, no peak phase.
        hud.Update(0.25);
        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, hideCombo: false);

        // Midway (elapsed 0.25 s of the 0.5 s window), pinned independently:
        // scale 0.35 + 0.95 × 0.5 = 0.825 → 150 × 0.825 = 123.75 → 124 px
        // rounded, centered on (220, 95); alpha 0.5 gives CX Neon gold 0xF7CA41
        // × 0.5 = ARGB 0x7F7B6520 — MonoGame's Color * float truncates, so the
        // alpha lands on 127 (0x7F), not 128; depth still exactly 0.175.
        ring.Verify(t => t.Draw(null!, new Rectangle(158, 33, 124, 124), null,
            new Color(123, 101, 32, 127), 0f, Vector2.Zero, SpriteEffects.None, 0.175f), Times.Once);
    }

    [Fact]
    public void DrawHud_ComboMilestoneMidway_NonSquareRing_ShouldKeepItsOwnAspectRatio()
    {
        var font = new Mock<IFont>();
        var (art, ring) = ArtWithRing(200, 100);
        using var hud = CreateHud(font, art);
        hud.NotifyCombo(100);

        // Same midpoint as the square-ring case: 0.25 s of the 0.5 s window.
        hud.Update(0.25);
        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, hideCombo: false);

        // A 2:1 custom ring is aspect-fit into the 123.75 px box, never
        // stretched square: uniform factor min(123.75/200, 123.75/100) =
        // 0.61875 → 200 × 0.61875 = 123.75 → 124 px wide, 100 × 0.61875 =
        // 61.875 → 62 px tall, centered on the number center (220, 95):
        // (158, 64); alpha 0.5 → ARGB 0x7F7B6520, depth 0.175.
        ring.Verify(t => t.Draw(null!, new Rectangle(158, 64, 124, 62), null,
            new Color(123, 101, 32, 127), 0f, Vector2.Zero, SpriteEffects.None, 0.175f), Times.Once);
    }

    [Fact]
    public void DrawHud_ComboMilestoneExpired_ShouldRestoreNormalNumberAndAccentGlow()
    {
        var font = new Mock<IFont>();
        var (art, ring) = ArtWithRing();
        using var hud = CreateHud(font, art);
        var draws = CaptureFontDraws(font);
        hud.NotifyCombo(100);
        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, false);
        ring.Invocations.Clear();
        font.Invocations.Clear();
        draws.Clear();

        hud.Update(0.5); // the ring duration exactly — retired
        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, false);

        ring.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
            It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Never);
        var comboDraws = draws.Where(d => d.Text == "100").ToList();
        Assert.Equal(5, comboDraws.Count);
        Assert.All(comboDraws.Take(4), d => Assert.Equal(hud.Palette.Accent * TabHud.GlowAlpha, d.Color));
        Assert.Equal(hud.Palette.TextPrimary, comboDraws[4].Color);
    }

    [Fact]
    public void DrawHud_WithoutMilestone_ShouldDrawNormalNumberAndNeverTheRing()
    {
        var font = new Mock<IFont>();
        var (art, ring) = ArtWithRing();
        using var hud = CreateHud(font, art);
        var draws = CaptureFontDraws(font);

        hud.Draw(null, new PerformanceFrameState { Combo = 17 }, false);

        ring.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
            It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Never);
        var comboDraws = draws.Where(d => d.Text == "17").ToList();
        Assert.Equal(5, comboDraws.Count);
        Assert.All(comboDraws.Take(4), d => Assert.Equal(hud.Palette.Accent * TabHud.GlowAlpha, d.Color));
        Assert.Equal(hud.Palette.TextPrimary, comboDraws[4].Color);
    }

    [Fact]
    public void DrawHud_MilestoneWithoutRingTexture_ShouldStillDrawGoldDigitsAndGlow()
    {
        var font = new Mock<IFont>();
        using var hud = CreateHud(font); // art defaults to TabModeArt.None: no ring slot
        var draws = CaptureFontDraws(font);
        hud.NotifyCombo(100);

        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, false);

        var comboDraws = draws.Where(d => d.Text == "100").ToList();
        Assert.Equal(5, comboDraws.Count);
        Assert.All(comboDraws.Take(4), d => Assert.Equal(hud.Palette.Perfect * TabHud.GlowAlpha, d.Color));
        Assert.Equal(hud.Palette.Perfect, comboDraws[4].Color);
    }

    [Fact]
    public void DrawHud_ComboMilestoneWithDisposedRing_ShouldSkipRingButKeepGoldDigits()
    {
        var font = new Mock<IFont>();
        var (art, ring) = ArtWithRing();
        ring.SetupGet(t => t.IsDisposed).Returns(true);
        using var hud = CreateHud(font, art);
        var draws = CaptureFontDraws(font);
        hud.NotifyCombo(100);

        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, false);

        ring.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
            It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Never);
        var comboDraws = draws.Where(d => d.Text == "100").ToList();
        Assert.Equal(5, comboDraws.Count);
        Assert.All(comboDraws.Take(4), d => Assert.Equal(hud.Palette.Perfect * TabHud.GlowAlpha, d.Color));
        Assert.Equal(hud.Palette.Perfect, comboDraws[4].Color);
    }

    [Fact]
    public void DrawHud_Milestone_ShouldBeSuppressedByHideComboAndZeroCombo()
    {
        var font = new Mock<IFont>();
        var (art, ring) = ArtWithRing();
        using var hud = CreateHud(font, art);
        var draws = CaptureFontDraws(font);
        hud.NotifyCombo(100);

        hud.Draw(null, new PerformanceFrameState { Combo = 100 }, hideCombo: true);
        hud.Draw(null, new PerformanceFrameState { Combo = 0 }, hideCombo: false);

        ring.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
            It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Never);
        Assert.DoesNotContain(draws, d => d.Text == "100");
        // Neither gate draws the combo block at all (caption included); stat-row
        // "0" values are unrelated and still drawn.
        Assert.Equal(0, draws.Count(d => d.Text == "COMBO"));
        // Positional guard: no digit may land in the combo block either — a gold
        // "0" (5 px wide → x = 217.5) or stale digits with their glow copies
        // would sit there while matching no expected text.
        Assert.DoesNotContain(draws, IsComboDigitDraw);
    }

    [Fact]
    public void OnLaneInput_ShouldOnlyFlashTheKey()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud)!;

        field.OnLaneInput(5);

        Assert.Equal(1f, hud.FlashTimersForTesting[5]);
        Assert.False(hud.MilestoneActiveForTesting);
        Assert.Equal(0, hud.MilestonePreviousComboForTesting);
        var effects = field.EffectsForTesting!;
        Assert.False(effects.BurstForTesting(5).Active);
        Assert.False(effects.StarForTesting(5).Active);
        Assert.False(effects.PuffForTesting(5).Active);
    }

    [Fact]
    public void OnJudgement_LeftBassNote_ShouldCenterEffectsOnTheEngravedBassRow()
    {
        var note = new Note(2, 0, 0, 0x1C, "01") { Id = 42 };
        var head = new NotationHead(DrumStaffMapping.GetPosition(0x1C), new[] { note });
        var entry = new NotationEntry(0, 48, 0.0, new[] { head });
        var chart = new NotationChart(new[]
        {
            new NotationMeasure(0, 192, new[] { entry }, Array.Empty<NotationTuplet>())
        });
        using var hud = CreateHud();
        using var field = Create(Resources(), hud, chart: chart)!;

        field.OnJudgement(new JudgementEvent(42, 2, 0, JudgementType.Perfect), default, false);

        var effects = field.EffectsForTesting!;
        Assert.Equal(new Rectangle(202, 482, 35, 35), effects.BurstForTesting(2).Destination);
        Assert.Equal(new Rectangle(195, 475, 50, 50), effects.StarForTesting(2).Destination);

        field.OnJudgement(new JudgementEvent(42, 2, 0, JudgementType.Miss), default, false);

        Assert.Equal(new Rectangle(191, 471, 58, 58), effects.PuffForTesting(2).Destination);
    }

    [Fact]
    public void OnJudgement_Manual_ShouldSpawnEffectsAndFeedTheMilestone()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud)!;

        field.OnJudgement(new JudgementEvent(1, 3, -12, JudgementType.Perfect), new PerformanceFrameState { Combo = 100 }, true);

        var effects = field.EffectsForTesting!;
        Assert.True(effects.BurstForTesting(3).Active);
        Assert.True(effects.StarForTesting(3).Active);
        Assert.True(hud.MilestoneActiveForTesting);
        Assert.Equal(100, hud.MilestonePreviousComboForTesting);
        Assert.Equal("PERFECT", hud.PopupForTesting!.Text); // popup predicate untouched
        // Timing enabled with a non-zero delta: the fast/slow line rides the popup.
        Assert.Equal("-12", hud.PopupTimingForTesting.Text);
        Assert.False(hud.PopupTimingForTesting.IsSlow);
    }

    [Fact]
    public void OnJudgement_PartialAutoplay_ShouldSpawnEffectsAndFeedMilestoneForEveryJudgement()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud, new HashSet<int> { 3 })!;

        // Automated lane: the popup gate suppresses the word AND the fast/slow
        // line even with timing enabled (showHitTiming: true, non-zero delta) —
        // a gate leak would surface here as "GREAT" or "-12".
        field.OnJudgement(new JudgementEvent(1, 3, -12, JudgementType.Great), new PerformanceFrameState { Combo = 100 }, true);
        Assert.Null(hud.PopupForTesting);
        Assert.Null(hud.PopupTimingForTesting.Text);
        Assert.True(field.EffectsForTesting!.BurstForTesting(3).Active);
        Assert.True(hud.MilestoneActiveForTesting);
        double elapsed = hud.MilestoneElapsedForTesting;

        // Manual lane: popup shown, and the milestone consumes the combo too.
        field.OnJudgement(new JudgementEvent(2, 5, -12, JudgementType.Good), new PerformanceFrameState { Combo = 101 }, true);
        Assert.Equal("GOOD", hud.PopupForTesting!.Text);
        Assert.Equal("-12", hud.PopupTimingForTesting.Text);
        Assert.False(hud.PopupTimingForTesting.IsSlow);
        Assert.True(field.EffectsForTesting!.BurstForTesting(5).Active);
        Assert.True(hud.MilestoneActiveForTesting);
        Assert.Equal(101, hud.MilestonePreviousComboForTesting);
        Assert.Equal(elapsed, hud.MilestoneElapsedForTesting, 6); // 101 does not restart
    }

    [Fact]
    public void OnJudgement_FullAutoplay_ShouldSpawnEffectsAndFeedTheMilestone()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud, Enumerable.Range(0, PerformanceUILayout.LaneCount).ToHashSet())!;

        // Non-zero delta so a null timing line is meaningful: every lane is
        // automated, and the stage gates per-hit timing off for automated lanes
        // (PerformanceStage.showPerHitTiming), so the playfield never receives
        // showHitTiming: true here — the popup word rides alone.
        field.OnJudgement(new JudgementEvent(1, 3, -12, JudgementType.Perfect), new PerformanceFrameState { Combo = 100 }, false);

        var effects = field.EffectsForTesting!;
        Assert.True(effects.BurstForTesting(3).Active);
        Assert.True(effects.StarForTesting(3).Active);
        Assert.True(hud.MilestoneActiveForTesting);      // combo milestone ignores judgement type
        Assert.Equal("PERFECT", hud.PopupForTesting!.Text);
        Assert.Null(hud.PopupTimingForTesting.Text);
    }

    [Theory]
    [InlineData(JudgementType.Poor)]
    [InlineData(JudgementType.Miss)]
    public void OnJudgement_ComboResetToZero_ShouldCancelTheMilestoneButStillSpawnEffects(JudgementType type)
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud)!;

        // The milestone lights on a Perfect crossing the 100 threshold...
        field.OnJudgement(new JudgementEvent(1, 3, 0, JudgementType.Perfect), new PerformanceFrameState { Combo = 100 }, false);
        Assert.True(hud.MilestoneActiveForTesting);

        // ...then a Poor/Miss leaves the post-rules combo at 0: the decrease
        // cancels the milestone, while the judged note still spawns its own
        // effect (burst for Poor, smoke for Miss, never a star).
        field.OnJudgement(new JudgementEvent(2, 5, 0, type), new PerformanceFrameState { Combo = 0 }, false);

        Assert.False(hud.MilestoneActiveForTesting);
        Assert.Equal(0, hud.MilestonePreviousComboForTesting);
        var effects = field.EffectsForTesting!;
        Assert.Equal(type == JudgementType.Miss, effects.PuffForTesting(5).Active);
        Assert.Equal(type != JudgementType.Miss, effects.BurstForTesting(5).Active);
        Assert.False(effects.StarForTesting(5).Active);
    }

    [Fact]
    public void Create_ShouldStartWithNoEffectsAndNoMilestone()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud)!;

        var effects = field.EffectsForTesting!;
        for (int lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
            Assert.False(effects.BurstForTesting(lane).Active);
        Assert.False(effects.CapTopForTesting().Active);
        Assert.False(hud.MilestoneActiveForTesting);
        Assert.Equal(0, hud.MilestonePreviousComboForTesting);
    }

    [Fact]
    public void Update_ShouldDriveBothHudMilestoneAndEffects()
    {
        using var hud = CreateHud();
        using var field = Create(Resources(), hud)!;
        field.OnJudgement(new JudgementEvent(1, 3, 0, JudgementType.Perfect), new PerformanceFrameState { Combo = 100 }, false);

        // One playfield Update reaches both the HUD milestone and the effects:
        // after 0.28 s the Perfect star retired but the 0.5 s ring still runs.
        field.Update(0.28, gameplayActive: true);
        Assert.False(field.EffectsForTesting!.StarForTesting(3).Active);
        Assert.True(hud.MilestoneActiveForTesting);

        field.Update(0.22, gameplayActive: true); // 0.5 s total — ring retired
        Assert.False(hud.MilestoneActiveForTesting);
    }

    [Fact]
    public void DrawAdditive_ShouldForwardToTheEffects()
    {
        var burst = Texture(256, 256);
        var resources = Resources();
        ITexture burstValue = burst.Object;
        resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { "Tab.HitBurstTexture=Graphics/7_Tab_hitburst.png" }));
        resources.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitburst.png", out burstValue)).Returns(true);
        using var hud = CreateHud();
        using var field = Create(resources, hud)!;

        field.OnJudgement(new JudgementEvent(1, 3, 0, JudgementType.Great), default, false);
        field.DrawAdditive(null!);

        burst.Verify(t => t.Draw(null!, It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
    }

    #endregion
}
