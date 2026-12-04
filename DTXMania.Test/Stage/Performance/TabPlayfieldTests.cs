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

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class TabPlayfieldTests
{
    internal static TabHudDisplay CreateHud(Mock<IFont>? font = null)
    {
        font ??= new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns<string>(s => new Vector2(s.Length * 5, 10));
        font.SetupGet(f => f.LineSpacing).Returns(10);
        return new TabHudDisplay(null, "Title", "Artist", null, null, null, null,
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
        IReadOnlySet<int>? automated = null, bool hideCombo = false) =>
        TabPlayfield.Create(resources.Object, new NotationChart(Array.Empty<NotationMeasure>()),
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
}
