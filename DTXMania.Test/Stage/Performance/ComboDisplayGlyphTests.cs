using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    public class ComboDisplayGlyphTests
    {
        public static IEnumerable<object[]> ComboValues()
        {
            yield return new object[] { 7 };
            yield return new object[] { 42 };
            yield return new object[] { 106 };
            yield return new object[] { 999 };
            yield return new object[] { 1000 };
            yield return new object[] { 9999 };
            yield return new object[] { int.MaxValue };
        }

        [Fact]
        public void CalculateDrumComboGlyphs_ZeroCombo_ShouldReturnEmptyList()
        {
            Assert.Empty(ComboDisplay.CalculateDrumComboGlyphs(0));
        }

        [Fact]
        public void CalculateDrumComboGlyphs_NegativeCombo_ShouldReturnEmptyList()
        {
            Assert.Empty(ComboDisplay.CalculateDrumComboGlyphs(-1));
        }

        [Fact]
        public void CalculateDrumComboGlyphs_SingleDigit_ShouldReturnTwoGlyphs()
        {
            Assert.Equal(2, ComboDisplay.CalculateDrumComboGlyphs(5).Count);
        }

        [Fact]
        public void CalculateDrumComboGlyphs_TwoDigits_ShouldReturnThreeGlyphs()
        {
            Assert.Equal(3, ComboDisplay.CalculateDrumComboGlyphs(42).Count);
        }

        [Theory]
        [MemberData(nameof(ComboValues))]
        public void CalculateDrumComboGlyphs_ShouldProjectCenteredRunInsideSlots(int combo)
        {
            var glyphs = ComboDisplay.CalculateDrumComboGlyphs(combo);
            var text = combo.ToString(CultureInfo.InvariantCulture);
            var numberSlot = PerformanceUILayout.Combo.NumberSlot;
            var labelSlot = PerformanceUILayout.Combo.LabelSlot;

            Assert.Equal(text.Length + 1, glyphs.Count);

            var label = glyphs[0];
            Assert.Equal(TexturePath.ComboDisplay, label.TexturePath);
            Assert.Equal(
                new Rectangle(0, 320, PerformanceUILayout.Combo.LabelWidth, PerformanceUILayout.Combo.LabelHeight),
                label.SourceRectangle);
            Assert.Equal(PerformanceUILayout.Combo.LabelDestination, label.DestinationRectangle);
            Assert.True(labelSlot.Contains(label.DestinationRectangle));
            Assert.Equal(labelSlot.Width, label.DestinationRectangle.Width);

            var useAlt = text.Length >= 4;
            var cellWidth = useAlt ? PerformanceUILayout.Combo.AltDigitWidth : PerformanceUILayout.Combo.DigitWidth;
            var cellHeight = useAlt ? PerformanceUILayout.Combo.AltDigitHeight : PerformanceUILayout.Combo.DigitHeight;
            var expectedPath = useAlt ? TexturePath.ComboDisplayAlt : TexturePath.ComboDisplay;
            var digitRects = new List<Rectangle>();

            for (var i = 0; i < text.Length; i++)
            {
                // Glyphs are submitted least-significant digit first, right to left.
                var digit = text[text.Length - 1 - i] - '0';
                var glyph = glyphs[i + 1];
                Assert.Equal(expectedPath, glyph.TexturePath);
                Assert.Equal(
                    new Rectangle((digit % 5) * cellWidth, (digit / 5) * cellHeight, cellWidth, cellHeight),
                    glyph.SourceRectangle);
                Assert.True(numberSlot.Contains(glyph.DestinationRectangle),
                    $"combo {combo} digit {digit} at {glyph.DestinationRectangle} is outside {numberSlot}");
                digitRects.Add(glyph.DestinationRectangle);
            }

            var runLeft = digitRects.Min(r => r.Left);
            var runRight = digitRects.Max(r => r.Right);
            var runTop = digitRects.Min(r => r.Top);
            var runBottom = digitRects.Max(r => r.Bottom);

            Assert.Equal(runRight, glyphs[1].DestinationRectangle.Right);
            Assert.Equal(runLeft, glyphs[text.Length].DestinationRectangle.Left);
            Assert.InRange(Math.Abs((runLeft - numberSlot.Left) - (numberSlot.Right - runRight)), 0, 1);
            Assert.InRange(Math.Abs((runTop - numberSlot.Top) - (numberSlot.Bottom - runBottom)), 0, 1);
            Assert.All(digitRects, r => Assert.Equal(runTop, r.Top));
            Assert.All(digitRects, r => Assert.Equal(runBottom - runTop, r.Height));
            Assert.True(runBottom < label.DestinationRectangle.Top,
                "digit run must not collide with the COMBO label");

            if (text.Length <= 3)
            {
                Assert.Equal(PerformanceUILayout.Combo.ReferenceRunDestination.Height, runBottom - runTop);
            }
            else
            {
                Assert.Equal(numberSlot.Width, runRight - runLeft);
                Assert.True(runBottom - runTop <= PerformanceUILayout.Combo.ReferenceRunDestination.Height);
            }
        }

        [Fact]
        public void CalculateDrumComboGlyphs_ValueWithZero_ShouldKeepZeroCell()
        {
            var glyphs = ComboDisplay.CalculateDrumComboGlyphs(106);

            Assert.Equal(new Rectangle(0, 0, 120, 160), glyphs[2].SourceRectangle);   // 0
            Assert.Equal(new Rectangle(120, 0, 120, 160), glyphs[3].SourceRectangle); // 1
        }

        [Fact]
        public void CalculateDrumComboGlyphs_OneToThreeDigits_ShouldKeepDigitHeightStable()
        {
            var heights = new[] { 7, 42, 999 }
                .Select(combo => ComboDisplay.CalculateDrumComboGlyphs(combo)
                    .Skip(1)
                    .Select(g => g.DestinationRectangle.Height)
                    .Distinct()
                    .Single())
                .Distinct()
                .ToArray();

            Assert.Single(heights);
            Assert.Equal(PerformanceUILayout.Combo.ReferenceRunDestination.Height, heights[0]);
        }

        [Fact]
        public void CalculateDrumComboGlyphs_FourDigits_ShouldShrinkOnlyToFitTheOverflowingRun()
        {
            const int nativeRun = 4 * PerformanceUILayout.Combo.AltDigitWidth
                - 3 * PerformanceUILayout.Combo.DigitOverlap;
            Assert.True(nativeRun * PerformanceUILayout.Combo.DigitScale > PerformanceUILayout.Combo.NumberSlot.Width);

            var glyphs = ComboDisplay.CalculateDrumComboGlyphs(1000);
            var digitRects = glyphs.Skip(1).Select(g => g.DestinationRectangle).ToArray();
            Assert.Equal(PerformanceUILayout.Combo.NumberSlot.Width,
                digitRects.Max(r => r.Right) - digitRects.Min(r => r.Left));

            var expectedHeight = (int)Math.Round(
                PerformanceUILayout.Combo.AltDigitHeight
                * PerformanceUILayout.Combo.NumberSlot.Width / (double)nativeRun);
            Assert.All(digitRects, r => Assert.Equal(expectedHeight, r.Height));
        }

        [Fact]
        public void CalculateDrumComboGlyphs_LabelGlyph_ShouldUseComboDisplayTexture()
        {
            Assert.Equal(TexturePath.ComboDisplay, ComboDisplay.CalculateDrumComboGlyphs(5)[0].TexturePath);
        }

        [Fact]
        public void CalculateDrumComboGlyphs_LargeCombo_ShouldLimitToTenDigits()
        {
            Assert.Equal(11, ComboDisplay.CalculateDrumComboGlyphs(int.MaxValue).Count);
        }

        [Fact]
        public void ComboSlots_ShouldSitInsideMeterFrameClearOfGaugeAndValue()
        {
            var frame = new Rectangle(
                (int)PerformanceUILayout.SkillMeter.BackgroundPosition.X,
                (int)PerformanceUILayout.SkillMeter.BackgroundPosition.Y,
                PerformanceUILayout.SkillMeter.BackgroundSourceRect.Width,
                PerformanceUILayout.SkillMeter.BackgroundSourceRect.Height);
            Assert.True(frame.Contains(PerformanceUILayout.Combo.NumberSlot));
            Assert.True(frame.Contains(PerformanceUILayout.Combo.LabelSlot));

            var bar = new Rectangle(
                (int)(PerformanceUILayout.SkillMeter.BackgroundPosition.X + PerformanceUILayout.SkillMeter.GaugeOffset.X),
                (int)PerformanceUILayout.SkillMeter.BackgroundPosition.Y,
                PerformanceUILayout.SkillMeter.GaugeWidth,
                PerformanceUILayout.SkillMeter.GaugeMaxHeight);
            Assert.False(PerformanceUILayout.Combo.NumberSlot.Intersects(bar));
            Assert.False(PerformanceUILayout.Combo.LabelSlot.Intersects(bar));

            // The metric value moves vertically over 0–100 but keeps a fixed left
            // edge. Bound its widest formatted text ("100.00") with the baked
            // production font asset's advances plus the standard shadow offset, so
            // 100.00 reaching either combo slot fails this test.
            var fontAsset = ManagedFont.GetBestSpriteFontAssetName(
                "NotoSerifJP", 12, FontStyle.Bold).assetName;
            var fontPath = Path.Combine(AppContext.BaseDirectory, "Content", fontAsset + ".xnb");
            var metrics = SpriteFontXnb.ReadMetrics(fontPath);
            var widestValue = string.Format(CultureInfo.InvariantCulture, "{0,5:##0.00}", 100.0);
            Assert.Equal("100.00", widestValue);
            var textWidth = SpriteFontXnb.ReadTextWidth(fontPath, widestValue);
            // Guards the asset parse: six narrow glyphs cannot be shorter than one
            // line nor wider than a full line per character.
            Assert.InRange(textWidth, metrics.LineSpacing, 6f * metrics.LineSpacing);

            var textLeft = (int)(PerformanceUILayout.SkillMeter.BackgroundPosition.X
                + PerformanceUILayout.SkillMeter.GaugeOffset.X) - 1;
            var textRight = textLeft
                + (int)Math.Ceiling(textWidth)
                + (int)PerformanceUILayout.Visual.StandardShadowOffset.X;
            var textTop = SkillMeterDisplay.ComputeBarTopY(100.0)
                + PerformanceUILayout.SkillMeter.NumberOffsetFromTopOfBar;
            var textBottom = SkillMeterDisplay.ComputeBarTopY(0.0)
                + PerformanceUILayout.SkillMeter.NumberOffsetFromTopOfBar
                + metrics.LineSpacing
                + (int)PerformanceUILayout.Visual.StandardShadowOffset.Y;
            var widestTextBounds = new Rectangle(textLeft, textTop, textRight - textLeft, textBottom - textTop);

            Assert.False(widestTextBounds.Intersects(PerformanceUILayout.Combo.NumberSlot),
                $"widest meter value {widestTextBounds} reaches the combo number slot {PerformanceUILayout.Combo.NumberSlot}");
            Assert.False(widestTextBounds.Intersects(PerformanceUILayout.Combo.LabelSlot),
                $"widest meter value {widestTextBounds} reaches the COMBO label slot {PerformanceUILayout.Combo.LabelSlot}");

            var currentLabel = new Rectangle(
                (int)PerformanceUILayout.SkillMeter.LabelPosition.X,
                (int)PerformanceUILayout.SkillMeter.LabelPosition.Y,
                PerformanceUILayout.SkillMeter.LabelSourceRect.Width,
                PerformanceUILayout.SkillMeter.LabelSourceRect.Height);
            Assert.False(PerformanceUILayout.Combo.NumberSlot.Intersects(currentLabel));
            Assert.False(PerformanceUILayout.Combo.LabelSlot.Intersects(currentLabel));
        }
    }
}
