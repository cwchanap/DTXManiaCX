using System;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using TabHud = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.TabHud;

namespace DTXMania.Test.Stage.Performance
{
    /// <summary>
    /// GPU-free state tests for the Tab HUD feedback slots.
    /// </summary>
    [Trait("Category", "Unit")]
    public class TabHudFeedbackTests
    {
        private static TabHudDisplay CreateDisplay(SkinPalette? palette = null) =>
            new(null, "Test Song", "CI", null, palette, null, null, null, null, null);

        #region Key flash slots

        [Fact]
        public void TriggerKeyFlash_ShouldSetOnlyThatLanesSlot()
        {
            using var display = CreateDisplay();

            display.TriggerKeyFlash(3);

            Assert.Equal(1f, display.FlashTimersForTesting[3]);
            Assert.Equal(PerformanceUILayout.GetLaneColor(3), display.FlashColorsForTesting[3]);
            Assert.All(display.FlashTimersForTesting.Where((_, lane) => lane != 3), t => Assert.Equal(0f, t));
        }

        [Fact]
        public void TriggerKeyFlash_RapidSameLaneEvents_ShouldOverwriteSingleSlot()
        {
            using var display = CreateDisplay();

            display.TriggerKeyFlash(5);
            display.TriggerKeyFlash(5, isMiss: true);

            // Newest wins, same slot — never a queue or second flash.
            Assert.Equal(1, display.FlashTimersForTesting.Count(t => t > 0f));
            Assert.Equal(1f, display.FlashTimersForTesting[5]);
            Assert.Equal(display.Palette.Danger, display.FlashColorsForTesting[5]);
        }

        [Fact]
        public void TriggerKeyFlash_Chord_ShouldLightIndependentLaneSlots()
        {
            using var display = CreateDisplay();

            display.TriggerKeyFlash(2);
            display.TriggerKeyFlash(5);

            Assert.Equal(1f, display.FlashTimersForTesting[2]);
            Assert.Equal(1f, display.FlashTimersForTesting[5]);
            Assert.Equal(2, display.FlashTimersForTesting.Count(t => t > 0f));
        }

        [Fact]
        public void TriggerKeyFlash_Miss_ShouldUseThePaletteDangerColor()
        {
            var palette = SkinPalette.Resolve(SkinTheme.Parse(new[] { "UI.Danger=#FF0000" }));
            using var display = CreateDisplay(palette);

            display.TriggerKeyFlash(1, isMiss: true);

            Assert.Equal(new Color(0xFF, 0x00, 0x00), display.FlashColorsForTesting[1]);
        }

        [Fact]
        public void KeyCaps_ShouldGiveEveryLaneItsLabelsKeyCap()
        {
            using var display = CreateDisplay();

            // Flashes light the cap the strip label sits in; every lane has one.
            foreach (var label in NotationStripLayout.GetKeyColumnLabels())
                Assert.Equal(NotationStripLayout.GetKeyCapRect(label), display.KeyCapsByLaneForTesting[label.Lane]);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(10)]
        public void TriggerKeyFlash_InvalidLane_ShouldBeIgnored(int lane)
        {
            using var display = CreateDisplay();

            display.TriggerKeyFlash(lane);

            Assert.All(display.FlashTimersForTesting, t => Assert.Equal(0f, t));
        }

        [Fact]
        public void Update_ShouldDecayFlashTimersToZeroWithoutGoingNegative()
        {
            using var display = CreateDisplay();
            display.TriggerKeyFlash(0);
            display.TriggerKeyFlash(9);

            display.Update(0.05); // 0.05 * FlashDecayRate(8) = 0.4

            Assert.Equal(0.6f, display.FlashTimersForTesting[0], 3);

            display.Update(10.0); // far past full decay

            Assert.Equal(0f, display.FlashTimersForTesting[0]);
            Assert.Equal(0f, display.FlashTimersForTesting[9]);
        }

        [Fact]
        public void Update_WhenNoFlashActive_ShouldKeepAllSlotsEmpty()
        {
            using var display = CreateDisplay();

            display.Update(0.5);

            Assert.All(display.FlashTimersForTesting, t => Assert.Equal(0f, t));
        }

        #endregion

        #region Newest-wins judgement popup slot

        [Fact]
        public void NotifyJudgement_ShouldSpawnPopupCenteredOnHitMarker()
        {
            using var display = CreateDisplay();

            display.NotifyJudgement(JudgementType.Perfect, showTiming: false, deltaMs: 0);

            var popup = display.PopupForTesting;
            Assert.NotNull(popup);
            Assert.Equal("PERFECT", popup!.Text);
            Assert.Equal(display.Palette.Perfect, display.PopupColorForTesting);
            Assert.True(popup.IsActive);
            // Font-less fallback: the headless display has no _valueFont, so centering
            // falls back to the raw center x (halfWidth 0); measured half-width centering
            // only happens when fonts acquired.
            Assert.Equal(TabHud.HitFeedbackCenterX, popup.CurrentPosition.X);
            Assert.Equal(TabHud.PopupWordTop, popup.CurrentPosition.Y);
        }

        [Fact]
        public void NotifyJudgement_RapidEvents_ShouldReplacePopupNewestWins()
        {
            using var display = CreateDisplay();

            display.NotifyJudgement(JudgementType.Perfect, showTiming: false, deltaMs: 0);
            var first = display.PopupForTesting;
            display.NotifyJudgement(JudgementType.Great, showTiming: false, deltaMs: 0);

            Assert.NotSame(first, display.PopupForTesting);
            Assert.Equal("GREAT", display.PopupForTesting!.Text);
        }

        [Fact]
        public void NotifyJudgement_Miss_ShouldReplacePopupWithMissWord()
        {
            using var display = CreateDisplay();

            display.NotifyJudgement(JudgementType.Perfect, showTiming: false, deltaMs: 0);
            display.NotifyJudgement(JudgementType.Miss, showTiming: false, deltaMs: 0);

            Assert.Equal("MISS", display.PopupForTesting!.Text);
            Assert.Equal(display.Palette.Miss, display.PopupColorForTesting);
        }

        [Fact]
        public void NotifyJudgement_Poor_ShouldShowPoorWordWithPaletteColor()
        {
            using var display = CreateDisplay();

            display.NotifyJudgement(JudgementType.Poor, showTiming: false, deltaMs: 0);

            // HPA-736: the shared wording is Poor now (was OK); the Tab popup keeps
            // its palette judgement color, not a text-derived one.
            Assert.Equal("POOR", display.PopupForTesting!.Text);
            Assert.Equal(display.Palette.Poor, display.PopupColorForTesting);
        }

        [Fact]
        public void NotifyJudgement_WhenTimingShown_ShouldClassifyByRoundedDelta()
        {
            using var display = CreateDisplay();

            display.NotifyJudgement(JudgementType.Great, showTiming: true, deltaMs: -12.4);
            Assert.Equal("-12", display.PopupTimingForTesting.Text);
            Assert.False(display.PopupTimingForTesting.IsSlow);

            display.NotifyJudgement(JudgementType.Great, showTiming: true, deltaMs: 12.4);
            Assert.Equal("12", display.PopupTimingForTesting.Text);
            Assert.True(display.PopupTimingForTesting.IsSlow);

            // Rounded to 0 → neutral text, never labelled fast or slow (AutoPlay).
            display.NotifyJudgement(JudgementType.Great, showTiming: true, deltaMs: 0.4);
            Assert.Equal("0", display.PopupTimingForTesting.Text);
            Assert.False(display.PopupTimingForTesting.IsSlow);
        }

        [Fact]
        public void NotifyJudgement_WhenTimingHidden_ShouldClearPriorTimingLine()
        {
            using var display = CreateDisplay();

            display.NotifyJudgement(JudgementType.Great, showTiming: true, deltaMs: -5);
            display.NotifyJudgement(JudgementType.Miss, showTiming: false, deltaMs: 0);

            Assert.Null(display.PopupTimingForTesting.Text);
            Assert.False(display.PopupTimingForTesting.IsSlow);
        }

        [Fact]
        public void Update_WhenPopupExpires_ShouldClearSlotAndTimingLine()
        {
            using var display = CreateDisplay();
            display.NotifyJudgement(JudgementType.Great, showTiming: true, deltaMs: -5);

            display.Update(0.7); // JudgementTextPopup fades out over 0.6s

            Assert.Null(display.PopupForTesting);
            Assert.Null(display.PopupTimingForTesting.Text);
        }

        [Fact]
        public void Update_WhilePopupActive_ShouldRisePopupAndKeepSlot()
        {
            using var display = CreateDisplay();
            display.NotifyJudgement(JudgementType.Great, showTiming: false, deltaMs: 0);
            float initialY = display.PopupForTesting!.CurrentPosition.Y;

            display.Update(0.3);

            var popup = display.PopupForTesting;
            Assert.NotNull(popup);
            Assert.True(popup!.IsActive);
            Assert.True(popup.CurrentPosition.Y < initialY);
        }

        [Fact]
        public void NotifyJudgement_TabPopup_ShouldUseReducedRiseDistance()
        {
            using var display = CreateDisplay();
            display.NotifyJudgement(JudgementType.Perfect, showTiming: false, deltaMs: 0);
            var popup = display.PopupForTesting!;

            display.Update(1.0); // run the 0.6s fade to completion

            // The Tab popup rises only PopupRiseDistance — shorter than the shared
            // Lanes 30px — so the word and the fast/slow line riding above it can
            // never reach the combo digits (HPA-509 review).
            Assert.Equal(TabHud.PopupWordTop - TabHud.PopupRiseDistance, popup.CurrentPosition.Y);
        }

        #endregion

        #region Stat row judgement captions (HPA-736)

        [Fact]
        public void DrawStatsRow_JudgementCaptions_ShouldUseSharedWordsInExplicitOrder()
        {
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 5, 10));
            font.SetupGet(f => f.LineSpacing).Returns(10);
            font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            using var hud = TabPlayfieldTests.CreateHud(font);

            // Distinct nonzero counts: a label/value row swap or a mis-keyed
            // caption colour fails — zero counts could hide both defects.
            hud.Draw(null, new PerformanceFrameState
            {
                PerfectCount = 101,
                GreatCount = 202,
                GoodCount = 303,
                PoorCount = 404,
                MissCount = 505,
                MaxCombo = 606,
                FastCount = 7,
                SlowCount = 8,
                Achievement = 88.5,
            }, hideCombo: true);

            var drawn = font.Invocations
                .Where(i => i.Method.Name == nameof(IFont.DrawString))
                .Select(i => (
                    Text: (string)i.Arguments[1]!,
                    Position: (Vector2)i.Arguments[2]!,
                    Color: (Color)i.Arguments[3]!))
                .ToList();

            // The stats row is the last draw: its label/value pairs sit on the
            // caption and value rows inside the stats panel's vertical band.
            float tileWidth = (TabHud.StatsRight - TabHud.StatsLeft) / 9f;
            float labelY = TabHud.StatsTop + TabHud.StatsLabelInsetY;
            float valueY = labelY + font.Object.LineSpacing + TabHud.StatsValueGap;
            var palette = hud.Palette;

            // (caption, count text, caption colour, value colour) per tile, in
            // the explicit judgement-then-support order BuildStatLabels emits.
            var expected = new (string Caption, string Value, Color CaptionColor, Color ValueColor)[]
            {
                ("PERFECT", "101", palette.Perfect, palette.TextPrimary),
                ("GREAT", "202", palette.Great, palette.TextPrimary),
                ("GOOD", "303", palette.Good, palette.TextPrimary),
                ("POOR", "404", palette.Poor, palette.TextPrimary),
                ("MISS", "505", palette.Miss, palette.TextPrimary),
                ("MAX COMBO", "606", palette.TextSecondary, palette.TextPrimary),
                ("FAST/SLOW", "7/8", palette.TextSecondary, palette.TextPrimary),
                ("ACHIEVE", "88.50%", palette.TextSecondary, palette.TextPrimary),
                ("SKILL", "0.00", palette.TextSecondary, palette.Accent),
            };

            var statDraws = drawn
                .Where(d => d.Position.Y == labelY || d.Position.Y == valueY)
                .ToList();

            // Caption then value per tile, in tile order — the five judgement
            // captions come from the shared uppercase JudgementWords (Poor reads
            // POOR, not the retired OK label) and each count sits under its own
            // caption at the tile's text x.
            var expectedSequence = expected
                .SelectMany(tile => new[] { tile.Caption, tile.Value })
                .ToList();
            Assert.Equal(expectedSequence, statDraws.Select(d => d.Text).ToList());
            Assert.DoesNotContain(drawn, d => d.Text == "OK");

            for (int i = 0; i < expected.Length; i++)
            {
                float textX = TabHud.StatsLeft + i * tileWidth + TabHud.StatsTilePadX;
                var caption = Assert.Single(statDraws, d => d.Text == expected[i].Caption);
                var value = Assert.Single(statDraws, d => d.Text == expected[i].Value);
                Assert.Equal(new Vector2(textX, labelY), caption.Position);
                Assert.Equal(expected[i].CaptionColor, caption.Color);
                Assert.Equal(new Vector2(textX, valueY), value.Position);
                Assert.Equal(expected[i].ValueColor, value.Color);
            }
        }

        #endregion

        #region Readiness

        [Fact]
        public void IsReady_WhenDrawResourcesFailToAcquire_ShouldBeFalse()
        {
            // The stage keys its Tab-HUD/Lanes decision on this flag — a display
            // whose fonts could not load must report unready so the Lanes HUD
            // draws as the fallback (HPA-509 review).
            using var display = CreateDisplay();

            Assert.False(display.IsReady);
        }

        [Fact]
        public void SuccessfulFontAndPrimitiveAcquisition_ShouldSetIsReady()
        {
            using var display = TabPlayfieldTests.CreateHud();
            Assert.True(display.IsReady);
        }

        [Fact]
        public void Dispose_ShouldClearIsReady()
        {
            var display = TabPlayfieldTests.CreateHud();

            display.Dispose();

            Assert.False(display.IsReady);
        }

        #endregion

        [Fact]
        public void Clamp01_ShouldClampToUnitRangeAndRejectNonFiniteValues()
        {
            Assert.Equal(0f, TabHudDisplay.Clamp01(-0.5f));
            Assert.Equal(0f, TabHudDisplay.Clamp01(0f));
            Assert.Equal(0.5f, TabHudDisplay.Clamp01(0.5f));
            Assert.Equal(1f, TabHudDisplay.Clamp01(1f));
            Assert.Equal(1f, TabHudDisplay.Clamp01(2f));
            Assert.Equal(0f, TabHudDisplay.Clamp01(float.NaN));
            Assert.Equal(0f, TabHudDisplay.Clamp01(float.PositiveInfinity));
            Assert.Equal(0f, TabHudDisplay.Clamp01(float.NegativeInfinity));
        }

        [Fact]
        public void ToSafeSeconds_ShouldRejectNonFiniteAndClampExtremes()
        {
            // FormatDuration throws on NaN/overflow; the HUD collapses degenerate
            // chart timings to bounded seconds before formatting (HPA-509 review).
            Assert.Equal(0.0, TabHudDisplay.ToSafeSeconds(double.NaN));
            Assert.Equal(0.0, TabHudDisplay.ToSafeSeconds(double.PositiveInfinity));
            Assert.Equal(0.0, TabHudDisplay.ToSafeSeconds(double.NegativeInfinity));
            Assert.Equal(0.0, TabHudDisplay.ToSafeSeconds(-5000));
            Assert.Equal(1.5, TabHudDisplay.ToSafeSeconds(1500));
            Assert.Equal(359999.0, TabHudDisplay.ToSafeSeconds(1e15));
        }

        #region Position panel formatter (HPA-773)

        [Fact]
        public void FormatPositionPanel_UnitySpeed_ShouldShowBpmAndMeasureWithoutSubline()
        {
            var text = TabHudDisplay.FormatPositionPanel(new ChartPosition(120, 120, 3, 24, 100));

            Assert.Equal("BPM 120", text.BpmLine);
            Assert.Equal("MEASURE 3 / 24", text.MeasureLine);
            Assert.Null(text.SpeedLine);
        }

        [Fact]
        public void FormatPositionPanel_NonUnitySpeed_ShouldShowEffectiveBpmAndSpeedSubline()
        {
            var text = TabHudDisplay.FormatPositionPanel(new ChartPosition(120, 90, 3, 24, 75));

            Assert.Equal("BPM 90", text.BpmLine);
            Assert.Equal("MEASURE 3 / 24", text.MeasureLine);
            Assert.Equal("Chart 120 | 0.75x", text.SpeedLine);
        }

        [Theory]
        [InlineData(120.5, "BPM 120.5")]
        [InlineData(120.1234, "BPM 120.123")]
        [InlineData(120.1236, "BPM 120.124")]
        public void FormatPositionPanel_DecimalBpm_ShouldKeepAtMostThreeFractionalDigits(
            double bpm,
            string expectedBpmLine)
        {
            var text = TabHudDisplay.FormatPositionPanel(new ChartPosition(bpm, bpm, 1, 10, 100));

            Assert.Equal(expectedBpmLine, text.BpmLine);
            Assert.Null(text.SpeedLine);
        }

        [Fact]
        public void FormatPositionPanel_CommaDecimalCulture_ShouldStillUseInvariantDot()
        {
            var original = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                var text = TabHudDisplay.FormatPositionPanel(new ChartPosition(120.5, 90.375, 2, 16, 75));

                Assert.Equal("BPM 90.375", text.BpmLine);
                Assert.Equal("MEASURE 2 / 16", text.MeasureLine);
                Assert.Equal("Chart 120.5 | 0.75x", text.SpeedLine);
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
            }
        }

        [Fact]
        public void FormatPositionPanel_NullPosition_ShouldShowPlaceholdersWithoutSubline()
        {
            var text = TabHudDisplay.FormatPositionPanel(null);

            Assert.Equal("BPM --", text.BpmLine);
            Assert.Equal("MEASURE --", text.MeasureLine);
            Assert.Null(text.SpeedLine);
        }

        #endregion

        #region Combo milestone ring timer (HPA-724)

        [Fact]
        public void NotifyCombo_99To100_ShouldTriggerTheMilestone()
        {
            using var display = CreateDisplay();

            display.NotifyCombo(99);
            Assert.False(display.MilestoneActiveForTesting);

            display.NotifyCombo(100);

            Assert.True(display.MilestoneActiveForTesting);
            Assert.Equal(0.0, display.MilestoneElapsedForTesting, 6);
            Assert.Equal(100, display.MilestonePreviousComboForTesting);
        }

        [Fact]
        public void NotifyCombo_100To101_ShouldNotRestartTheTimer()
        {
            using var display = CreateDisplay();
            display.NotifyCombo(100);
            display.Update(0.2);

            display.NotifyCombo(101);

            Assert.True(display.MilestoneActiveForTesting);
            Assert.Equal(0.2, display.MilestoneElapsedForTesting, 6);
        }

        [Fact]
        public void NotifyCombo_Duplicate100_ShouldNotRetrigger()
        {
            using var display = CreateDisplay();
            display.NotifyCombo(100);
            display.Update(0.2);

            display.NotifyCombo(100);

            Assert.True(display.MilestoneActiveForTesting);
            Assert.Equal(0.2, display.MilestoneElapsedForTesting, 6);
        }

        [Fact]
        public void NotifyCombo_199To200_ShouldTriggerTheNextMilestone()
        {
            using var display = CreateDisplay();
            display.NotifyCombo(99);
            display.NotifyCombo(100);
            display.Update(0.6); // first ring long expired
            Assert.False(display.MilestoneActiveForTesting);

            // 199 stays inside the first threshold's bucket: no restart.
            display.NotifyCombo(199);
            Assert.False(display.MilestoneActiveForTesting);

            display.NotifyCombo(200);
            Assert.True(display.MilestoneActiveForTesting);
            Assert.Equal(0.0, display.MilestoneElapsedForTesting, 6);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(7)]
        public void NotifyCombo_ComboDrop_ShouldCancelAndANewStreakCanReach100Again(int dropped)
        {
            using var display = CreateDisplay();
            display.NotifyCombo(150);
            display.Update(0.1);
            Assert.True(display.MilestoneActiveForTesting);

            display.NotifyCombo(dropped);
            Assert.False(display.MilestoneActiveForTesting);
            Assert.Equal(dropped, display.MilestonePreviousComboForTesting);

            // A later new streak reaching 100 triggers again from zero.
            display.NotifyCombo(99);
            Assert.False(display.MilestoneActiveForTesting);
            display.NotifyCombo(100);
            Assert.True(display.MilestoneActiveForTesting);
            Assert.Equal(0.0, display.MilestoneElapsedForTesting, 6);
        }

        [Fact]
        public void NotifyCombo_NegativeInput_ShouldClampToZeroAndNeverTriggerAtZero()
        {
            using var display = CreateDisplay();

            display.NotifyCombo(-100);
            Assert.False(display.MilestoneActiveForTesting);
            Assert.Equal(0, display.MilestonePreviousComboForTesting);

            display.NotifyCombo(0);
            Assert.False(display.MilestoneActiveForTesting);
            Assert.Equal(0, display.MilestonePreviousComboForTesting);
        }

        [Fact]
        public void Update_ShouldExpireTheMilestoneExactlyAtTheHalfSecondDuration()
        {
            using var display = CreateDisplay();
            display.NotifyCombo(100);

            // 9 × 0.05 s = 0.45 s: one step short of the 0.5 s ring duration.
            for (int i = 0; i < 9; i++)
                display.Update(0.05);
            Assert.True(display.MilestoneActiveForTesting);
            Assert.Equal(0.45, display.MilestoneElapsedForTesting, 6);

            // The 10th step reaches the duration exactly: retired, stays retired.
            display.Update(0.05);
            Assert.False(display.MilestoneActiveForTesting);
            display.Update(0.05);
            Assert.False(display.MilestoneActiveForTesting);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-0.05)]
        [InlineData(double.NaN)]
        public void Update_WithNonPositiveOrNaNDeltaTime_ShouldLeaveHudTimersUnchanged(double deltaTime)
        {
            using var display = CreateDisplay();
            display.NotifyCombo(100);
            display.NotifyJudgement(JudgementType.Perfect, showTiming: false, deltaMs: 0);
            display.TriggerKeyFlash(3);
            display.Update(0.10);
            var popup = display.PopupForTesting;
            Assert.NotNull(popup);
            var popupAlpha = popup!.Alpha;
            var popupYOffset = popup.YOffset;
            var flashTimer = display.FlashTimersForTesting[3];

            display.Update(deltaTime);

            Assert.True(display.MilestoneActiveForTesting);
            Assert.Equal(0.10, display.MilestoneElapsedForTesting, 6);
            Assert.Same(popup, display.PopupForTesting);
            Assert.Equal(popupAlpha, display.PopupForTesting!.Alpha);
            Assert.Equal(popupYOffset, display.PopupForTesting.YOffset);
            Assert.Equal(flashTimer, display.FlashTimersForTesting[3]);

            // Subsequent positive time still expires the milestone cleanly.
            display.Update(0.40);
            Assert.False(display.MilestoneActiveForTesting);
        }

        #endregion
    }
}
