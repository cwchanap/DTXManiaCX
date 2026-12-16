using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Renders the right-side vertical skill gauge meter. Uses 7_Graph_main.png as
    /// background, 7_Graph_Gauge.png as the filling bar, and a small text overlay
    /// for the numeric value. Mirrors DTXManiaNX CActPerfSkillMeter (drums layout).
    /// </summary>
    public class SkillMeterDisplay : IDisposable, ILanesSkillMeter
    {
        #region Private Fields

        private readonly GraphicsDevice _graphicsDevice;
        private ITexture? _backgroundTexture;
        private ITexture? _gaugeTexture;
        private ManagedFont? _font;
        // Optional themed face for the numeric overlay ("Performance.SkillValue*");
        // refcounted via IResourceManager.LoadFont, null keeps the serif _font.
        private IFont? _skillValueFont;
        private readonly bool _bitmapValue;
        private bool _disposed;

        /// <summary>
        /// 1px shadow offset — intentionally tighter than the (2,2) StandardShadowOffset
        /// because the meter renders a small 12pt font where a 2px drop looks blurry.
        /// </summary>
        private static readonly Vector2 MeterShadowOffset = new Vector2(1, 1);

        #endregion

        #region Properties

        /// <summary>
        /// Current skill percentage (0.0 - 100.0) drawn by the filling bar and overlay number.
        /// </summary>
        public double Skill { get; set; }

        #endregion

        #region Constructor

        public SkillMeterDisplay(IResourceManager resourceManager, GraphicsDevice graphicsDevice)
        {
            if (resourceManager == null) throw new ArgumentNullException(nameof(resourceManager));
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _bitmapValue = UsesBitmapValue(resourceManager.CurrentTheme ?? SkinTheme.Empty);

            // A sheet that fails to load is released, not drawn as its 1x1 fallback, so a
            // missing graph sheet falls back to the font-drawn value.
            _backgroundTexture = LanesPlayfield.LoadOptional(resourceManager, TexturePath.PerfGraphMain, out _);
            _gaugeTexture = LanesPlayfield.LoadOptional(resourceManager, TexturePath.PerfGraphGauge, out _);

            try
            {
                _font = ManagedFont.CreateFont(_graphicsDevice, "NotoSerifJP", 12, FontStyle.Bold);
            }
            catch (Exception)
            {
                _font = null;
            }

            // Optional themed display face for the numeric overlay. The value
            // is fixed ASCII telemetry, so a display family applies whenever
            // the acquired face covers the formatted string; the serif
            // ManagedFont stays the fallback (and the only face when the role
            // is unset or the load fails). A flagged default fallback or a
            // silent family substitution is not the requested face, so it is
            // released immediately rather than retained for the stage's life.
            try
            {
                var theme = resourceManager.CurrentTheme ?? SkinTheme.Empty;
                var family = ResolveSkillValueFontFamily(theme);
                if (family.Length > 0)
                {
                    var font = resourceManager.LoadFont(
                        family, ResolveSkillValueFontSize(theme));
                    if (font != null
                        && (font.IsDefaultFontFallback || DisplayText.IsSubstitutedFontFamily(font, family)))
                    {
                        font.RemoveReference();
                    }
                    else
                    {
                        _skillValueFont = font;
                    }
                }
            }
            catch (Exception)
            {
                _skillValueFont = null;
            }
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Update the meter state. No animation yet.
        /// </summary>
        /// <param name="deltaTime">Time elapsed since last update</param>
        public void Update(double deltaTime) { /* no animation yet */ }

        /// <summary>
        /// Draw the skill meter: background frame, filling bar, "current" label, and numeric overlay.
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        [ExcludeFromCodeCoverage]
        public void Draw(SpriteBatch spriteBatch)
        {
            if (_disposed || spriteBatch == null) return;

            // Clamp once so bar height, draw decision, and numeric overlay are consistent.
            double clampedSkill = Math.Clamp(Skill, 0.0, 100.0);

            var bgPos = PerformanceUILayout.SkillMeter.BackgroundPosition;

            // 1. Background frame. BackgroundDepth (BackToFront: larger = farther)
            // keeps it behind the gauge, labels, value and combo drawn at 0.
            if (_backgroundTexture != null)
            {
                _backgroundTexture.Draw(
                    spriteBatch,
                    PerformanceUILayout.SkillMeter.BackgroundDestination,
                    PerformanceUILayout.SkillMeter.BackgroundSourceRect,
                    Color.White,
                    0f,
                    Vector2.Zero,
                    SpriteEffects.None,
                    PerformanceUILayout.SkillMeter.BackgroundDepth);
            }

            // 2-4. Filling bar
            int gaugeHeight = ComputeGaugeHeight(clampedSkill);
            int barTopY = ComputeBarTopY(clampedSkill);
            if (ShouldDrawBar(clampedSkill) && _gaugeTexture != null)
            {
                var barPos = new Vector2(
                    bgPos.X + PerformanceUILayout.SkillMeter.GaugeOffset.X,
                    barTopY);
                var barSrc = new Rectangle(
                    (int)PerformanceUILayout.SkillMeter.GaugeSourceXY.X,
                    (int)PerformanceUILayout.SkillMeter.GaugeSourceXY.Y,
                    PerformanceUILayout.SkillMeter.GaugeWidth,
                    gaugeHeight);
                _gaugeTexture.Draw(
                    spriteBatch,
                    new Rectangle((int)barPos.X, (int)barPos.Y, barSrc.Width, barSrc.Height),
                    barSrc,
                    Color.White,
                    0f,
                    Vector2.Zero,
                    SpriteEffects.None,
                    PerformanceUILayout.SkillMeter.GaugeDepth);
            }

            // 5. "Current" label
            if (_backgroundTexture != null)
            {
                _backgroundTexture.Draw(spriteBatch,
                    PerformanceUILayout.SkillMeter.LabelPosition,
                    PerformanceUILayout.SkillMeter.LabelSourceRect);
            }

            // 6. Numeric overlay
            string valueText = FormatValue(clampedSkill);
            var valuePos = new Vector2(
                bgPos.X + PerformanceUILayout.SkillMeter.GaugeOffset.X - 1,
                barTopY + PerformanceUILayout.SkillMeter.NumberOffsetFromTopOfBar);
            if (DrawsBitmapValue(_bitmapValue, _backgroundTexture))
            {
                // NX writes the value with the skin's own small numerals.
                float x = valuePos.X;
                foreach (char ch in valueText)
                {
                    var source = GetValueGlyphSource(ch);
                    if (source.HasValue)
                        _backgroundTexture.Draw(spriteBatch, new Vector2(x, valuePos.Y), source.Value);
                    x += GetValueGlyphAdvance(ch);
                }
            }
            else
            {
                // The themed skill-value face when it covers the formatted
                // number, else the serif ManagedFont.
                var valueFont = DisplayText.SelectFont(valueText, _skillValueFont, _font);
                if (valueFont != null)
                {
                    valueFont.DrawStringWithShadow(spriteBatch, valueText, valuePos,
                        Color.White, PerformanceUILayout.Visual.StandardShadowColor, MeterShadowOffset);
                }
            }
        }

        /// <summary>
        /// Compute the filling bar height in pixels for a given skill value (0–100).
        /// Clamps the input so out-of-range skills do not overflow or invert the bar.
        /// </summary>
        public static int ComputeGaugeHeight(double skill)
        {
            double clamped = Math.Clamp(skill, 0.0, 100.0);
            return (int)(PerformanceUILayout.SkillMeter.GaugeMaxHeight * clamped / 100.0);
        }

        /// <summary>
        /// Compute the Y coordinate of the top of the filling bar.
        /// </summary>
        public static int ComputeBarTopY(double skill)
        {
            return PerformanceUILayout.SkillMeter.GaugeBaselineY - ComputeGaugeHeight(skill);
        }

        /// <summary>
        /// Whether the filling bar should be drawn at all for the given skill value.
        /// </summary>
        public static bool ShouldDrawBar(double skill) => skill > 0.0;

        /// <summary>The meter value as NX writes it: "{0,5:##0.00}", e.g. " 7.35" or "37.35".</summary>
        public static string FormatValue(double skill) =>
            string.Format(CultureInfo.InvariantCulture, "{0,5:##0.00}", Math.Clamp(skill, 0.0, 100.0));

        /// <summary>
        /// "Performance.SkillMeterValueStyle": the skin's 7_Graph_main.png numerals by
        /// default (NX); "font" draws the value with the UI font for skins whose graph
        /// sheet carries no numerals (CX Neon).
        /// </summary>
        internal static bool UsesBitmapValue(ISkinTheme theme) =>
            !string.Equals(theme.GetString("Performance.SkillMeterValueStyle", "bitmap"), "font",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>Bitmap numerals need the skin style and a graph sheet that actually loaded.</summary>
        internal static bool DrawsBitmapValue(bool bitmapStyle, [NotNullWhen(true)] ITexture? graphTexture) =>
            bitmapStyle && graphTexture != null;

        /// <summary>Source cell of a value character in 7_Graph_main.png; null for a blank.</summary>
        internal static Rectangle? GetValueGlyphSource(char ch)
        {
            int index = ch == '.' ? 10 : ch - '0';
            if (index < 0 || index > 10)
                return null;
            var origin = PerformanceUILayout.SkillMeter.ValueDigitOrigin;
            return new Rectangle(
                origin.X + index * PerformanceUILayout.SkillMeter.ValueDigitCell,
                origin.Y,
                ch == '.' ? PerformanceUILayout.SkillMeter.ValueDotWidth : PerformanceUILayout.SkillMeter.ValueDigitCell,
                PerformanceUILayout.SkillMeter.ValueDigitHeight);
        }

        /// <summary>Pen advance after a value character (blanks advance like digits, as in NX).</summary>
        internal static int GetValueGlyphAdvance(char ch) => ch == '.'
            ? PerformanceUILayout.SkillMeter.ValueDotAdvance
            : PerformanceUILayout.SkillMeter.ValueDigitAdvance;

        /// <summary>
        /// Optional display family for the numeric overlay:
        /// "Performance.SkillValueFontFamily", empty = the serif ManagedFont
        /// for every value (NX behavior).
        /// </summary>
        internal static string ResolveSkillValueFontFamily(ISkinTheme theme) =>
            theme.GetString("Performance.SkillValueFontFamily", string.Empty);

        /// <summary>
        /// Point size for the skill-value face: "Performance.SkillValueFontSize"
        /// → 12, matching the legacy 12pt serif overlay it replaces.
        /// </summary>
        internal static int ResolveSkillValueFontSize(ISkinTheme theme) =>
            theme.GetInt("Performance.SkillValueFontSize", 12);

        #endregion

        #region IDisposable Implementation

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            if (disposing)
            {
                // _skillValueFont is a LoadFont reference (RemoveReference);
                // _font is an owned ManagedFont (Dispose).
                _skillValueFont?.RemoveReference();
                _skillValueFont = null;
                _font?.Dispose();
                _font = null;
                _backgroundTexture?.RemoveReference();
                _backgroundTexture = null;
                _gaugeTexture?.RemoveReference();
                _gaugeTexture = null;
            }
            _disposed = true;
        }

        #endregion
    }
}
