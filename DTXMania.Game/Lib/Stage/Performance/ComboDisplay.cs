using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Combo display component for PerformanceStage
    /// Displays the current combo count with DTXMania-style formatting
    /// Hidden when combo is 0
    /// </summary>
    public class ComboDisplay : IDisposable, ILanesComboDisplay
    {
        #region Private Fields

        private readonly IResourceManager _resourceManager;
        private readonly GraphicsDevice _graphicsDevice;
        private ManagedFont? _comboFont;
        private ManagedFont? _labelFont;
        private ITexture? _comboTexture;
        private ITexture? _comboTextureAlt;
        private int _currentCombo = 0;
        private string _comboText = "0";
        private string _labelText = "COMBO";
        private Color _textColor = Color.White;
        private Color _shadowColor = PerformanceUILayout.ComboDisplay.ShadowColor;
        private Vector2 _shadowOffset = new Vector2(2, 2); // From PerformanceUILayout.ComboDisplay.ShadowOffset
        private bool _disposed = false;
        private bool _visible = false;
        // NX draws the combo at full size right of the playfield; CX Neon squeezes it
        // into the slot inside its meter frame.
        private readonly bool _nxLayout;

        // Animation properties
        private float _scale = 1.0f;
        private float _targetScale = 1.0f;
        private float _scaleVelocity = 0.0f;
        private const float ScaleDamping = 0.2f; // From PerformanceUILayout.Animation.ScaleDamping
        private const float ComboHitScale = 1.5f; // From PerformanceUILayout.Effects.ComboHitScale

        #endregion

        #region Properties

        public readonly struct ComboGlyphDraw
        {
            public ComboGlyphDraw(string texturePath, Rectangle sourceRectangle, Rectangle destinationRectangle)
            {
                TexturePath = texturePath;
                SourceRectangle = sourceRectangle;
                DestinationRectangle = destinationRectangle;
            }

            public string TexturePath { get; }
            public Rectangle SourceRectangle { get; }
            public Rectangle DestinationRectangle { get; }
        }

        /// <summary>
        /// Current combo value
        /// </summary>
        public int Combo
        {
            get => _currentCombo;
            set
            {
                // Check if combo is increasing
                bool isIncreasing = value > _currentCombo;

                // Update combo value
                _currentCombo = Math.Max(0, value);

                // Update combo text
                _comboText = _currentCombo.ToString();

                // Update visibility
                _visible = _currentCombo > 0;

                // Trigger animation when combo increases
                if (isIncreasing && _visible)
                {
                    _targetScale = ComboHitScale;
                }
            }
        }

        /// <summary>
        /// Text color for the combo display
        /// </summary>
        public Color TextColor
        {
            get => _textColor;
            set => _textColor = value;
        }

        /// <summary>
        /// Shadow color for the combo display
        /// </summary>
        public Color ShadowColor
        {
            get => _shadowColor;
            set => _shadowColor = value;
        }

        /// <summary>
        /// Shadow offset for the combo display
        /// </summary>
        public Vector2 ShadowOffset
        {
            get => _shadowOffset;
            set => _shadowOffset = value;
        }

        #endregion

        #region Constructor

        public ComboDisplay(IResourceManager resourceManager, GraphicsDevice graphicsDevice)
        {
            _resourceManager = resourceManager ?? throw new ArgumentNullException(nameof(resourceManager));
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _nxLayout = UsesNxComboLayout(resourceManager.CurrentTheme ?? SkinTheme.Empty);

            // Initialize with default combo (hidden)
            Combo = 0;

            // Load fonts
            LoadFonts();

            // Load NX combo number sheets. Font rendering remains the fallback for
            // missing/custom skins, but the skin textures give the correct alignment.
            LoadTextures();
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Update the combo display animation
        /// </summary>
        /// <param name="deltaTime">Time elapsed since last update</param>
        public void Update(double deltaTime)
        {
            if (_disposed)
                return;

            // Animate scale with spring physics
            float dt = (float)deltaTime;

            // Spring animation toward target scale
            float scaleDiff = _targetScale - _scale;
            _scaleVelocity += scaleDiff * 8.0f * dt;
            // ScaleDamping is the loss per 1/60 s frame: scale it by elapsed time so the
            // fallback-text pop looks the same at any refresh rate (HPA-1112). Only the
            // fallback font path in Draw uses _scale; the atlas glyphs ignore it.
            _scaleVelocity *= MathF.Pow(1.0f - ScaleDamping, dt * 60.0f);

            _scale += _scaleVelocity * dt;

            // Reset target scale gradually
            // Exponential decay, same as the damping above: identical to the old
            // 5/60 per-frame step at 60 Hz, rate-independent, and the blend stays
            // in [0, 1) for any frame length, so a hitch cannot overshoot below 1.
            _targetScale = MathHelper.Lerp(
                _targetScale, 1.0f, 1.0f - MathF.Pow(1.0f - (5.0f / 60.0f), dt * 60.0f));
        }

        /// <summary>
        /// Draw the combo display
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        public void Draw(SpriteBatch spriteBatch)
        {
            if (_disposed || spriteBatch == null || !_visible)
                return;

            if (_comboTexture != null)
            {
                var glyphs = _nxLayout
                    ? CalculateNxDrumComboGlyphs(_currentCombo)
                    : CalculateDrumComboGlyphs(_currentCombo);

                // Pre-pass: validate all glyph textures are available before drawing any
                var allTexturesAvailable = true;
                foreach (var glyph in glyphs)
                {
                    var texture = glyph.TexturePath == TexturePath.ComboDisplayAlt ? _comboTextureAlt : _comboTexture;
                    if (texture == null)
                    {
                        allTexturesAvailable = false;
                        break;
                    }
                }

                if (allTexturesAvailable)
                {
                    foreach (var glyph in glyphs)
                    {
                        var texture = glyph.TexturePath == TexturePath.ComboDisplayAlt ? _comboTextureAlt : _comboTexture;
                        // The pre-pass above rejected any missing texture before drawing.
                        texture!.Draw(
                            spriteBatch,
                            glyph.DestinationRectangle,
                            glyph.SourceRectangle,
                            Color.White,
                            0f,
                            Vector2.Zero,
                            SpriteEffects.None,
                            0f);
                    }
                    return;
                }
            }

            if (_comboFont == null || _labelFont == null)
                return;

            // Fallback text is a degraded path: center it in the same slots as the
            // shipped atlas. Long combos can overflow the narrow slot; bounded fitting
            // stays in the atlas path rather than adding a second projection here.
            Vector2 comboSize = _comboFont.MeasureString(_comboText);
            Vector2 labelSize = _labelFont.MeasureString(_labelText);
            Vector2 comboCenter = PerformanceUILayout.Combo.NumberSlot.Center.ToVector2();
            Vector2 labelCenter = PerformanceUILayout.Combo.LabelSlot.Center.ToVector2();
            Vector2 origin = comboSize / 2;

            // Draw combo number with shadow and scaling
            spriteBatch.DrawString(
                _comboFont.SpriteFont,
                _comboText,
                comboCenter + _shadowOffset,
                _shadowColor,
                0f,
                origin,
                _scale,
                SpriteEffects.None,
                0.01f
            );

            // Draw main text
            spriteBatch.DrawString(
                _comboFont.SpriteFont,
                _comboText,
                comboCenter,
                _textColor,
                0f,
                origin,
                _scale,
                SpriteEffects.None,
                0f
            );

            // Draw "COMBO" label with shadow
            _labelFont.DrawStringWithShadow(
                spriteBatch,
                _labelText,
                new Vector2(labelCenter.X - labelSize.X / 2, labelCenter.Y - labelSize.Y / 2),
                _textColor,
                _shadowColor,
                _shadowOffset
            );
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// "Performance.ComboStyle": NX's full-size combo by default; "meter" keeps the
        /// combo inside the skill meter frame as CX Neon draws it.
        /// </summary>
        internal static bool UsesNxComboLayout(ISkinTheme theme) =>
            !string.Equals(theme.GetString("Performance.ComboStyle", "nx"), "meter",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>NX's full-size combo glyphs (see <see cref="PerformanceUILayout.Combo.NxRightX"/>).</summary>
        public static IReadOnlyList<ComboGlyphDraw> CalculateNxDrumComboGlyphs(int combo)
        {
            if (combo <= 0)
                return Array.Empty<ComboGlyphDraw>();

            var digits = new List<int>();
            var value = combo;
            while (value > 0 && digits.Count < PerformanceUILayout.Combo.MaxDigits)
            {
                digits.Add(value % 10);
                value /= 10;
            }

            const int bob = PerformanceUILayout.Combo.NxBob;
            var glyphs = new List<ComboGlyphDraw>(digits.Count + 1)
            {
                new ComboGlyphDraw(
                    TexturePath.ComboDisplay,
                    new Rectangle(0, PerformanceUILayout.Combo.LabelSourceY, PerformanceUILayout.Combo.LabelWidth, PerformanceUILayout.Combo.LabelHeight),
                    new Rectangle(PerformanceUILayout.Combo.NxLabelX, PerformanceUILayout.Combo.NxLabelY + bob,
                        PerformanceUILayout.Combo.LabelWidth, PerformanceUILayout.Combo.LabelHeight))
            };

            var useSmallDigits = digits.Count >= 4;
            var cellWidth = useSmallDigits ? PerformanceUILayout.Combo.AltDigitWidth : PerformanceUILayout.Combo.DigitWidth;
            var cellHeight = useSmallDigits ? PerformanceUILayout.Combo.AltDigitHeight : PerformanceUILayout.Combo.DigitHeight;
            var top = PerformanceUILayout.Combo.NxTop + (useSmallDigits ? PerformanceUILayout.Combo.NxAltTopOffset : 0) + bob;
            var texturePath = useSmallDigits ? TexturePath.ComboDisplayAlt : TexturePath.ComboDisplay;
            var x = PerformanceUILayout.Combo.NxRightX;
            foreach (var digit in digits)
            {
                x -= cellWidth - PerformanceUILayout.Combo.DigitOverlap;
                glyphs.Add(new ComboGlyphDraw(
                    texturePath,
                    new Rectangle((digit % 5) * cellWidth, (digit / 5) * cellHeight, cellWidth, cellHeight),
                    new Rectangle(x, top, cellWidth, cellHeight)));
            }

            return glyphs;
        }

        public static IReadOnlyList<ComboGlyphDraw> CalculateDrumComboGlyphs(int combo)
        {
            if (combo <= 0)
                return Array.Empty<ComboGlyphDraw>();

            var digits = new List<int>();
            var value = combo;
            while (value > 0 && digits.Count < PerformanceUILayout.Combo.MaxDigits)
            {
                digits.Add(value % 10);
                value /= 10;
            }

            var glyphs = new List<ComboGlyphDraw>(digits.Count + 1);
            glyphs.Add(new ComboGlyphDraw(
                TexturePath.ComboDisplay,
                new Rectangle(0, PerformanceUILayout.Combo.LabelSourceY, PerformanceUILayout.Combo.LabelWidth, PerformanceUILayout.Combo.LabelHeight),
                PerformanceUILayout.Combo.LabelDestination));

            var useSmallDigits = digits.Count >= 4;
            var cellWidth = useSmallDigits ? PerformanceUILayout.Combo.AltDigitWidth : PerformanceUILayout.Combo.DigitWidth;
            var cellHeight = useSmallDigits ? PerformanceUILayout.Combo.AltDigitHeight : PerformanceUILayout.Combo.DigitHeight;
            var stride = cellWidth - PerformanceUILayout.Combo.DigitOverlap;
            var runWidth = digits.Count * cellWidth - (digits.Count - 1) * PerformanceUILayout.Combo.DigitOverlap;

            Rectangle runDestination;
            double scale;
            if (runWidth * PerformanceUILayout.Combo.DigitScale > PerformanceUILayout.Combo.NumberSlot.Width)
            {
                // Longer alt-atlas runs only shrink; route the overflowing run
                // through the shared fit geometry instead of a bespoke scale.
                runDestination = LayoutGeometry.ComputeAspectFit(
                    PerformanceUILayout.Combo.NumberSlot, runWidth, cellHeight);
                scale = runDestination.Width / (double)runWidth;
            }
            else
            {
                scale = PerformanceUILayout.Combo.DigitScale;
                runDestination = new Rectangle(
                    0,
                    0,
                    (int)Math.Round(runWidth * scale),
                    (int)Math.Round(cellHeight * scale));
                runDestination.Offset(
                    PerformanceUILayout.Combo.NumberSlot.X
                        + (PerformanceUILayout.Combo.NumberSlot.Width - runDestination.Width) / 2,
                    PerformanceUILayout.Combo.NumberSlot.Y
                        + (PerformanceUILayout.Combo.NumberSlot.Height - runDestination.Height) / 2);
            }

            var width = runDestination.Width;
            var height = runDestination.Height;
            var left = runDestination.X;
            var top = runDestination.Y;
            var texturePath = useSmallDigits ? TexturePath.ComboDisplayAlt : TexturePath.ComboDisplay;

            // digits are least-significant first; edges are rounded from one shared
            // origin so neighbouring cells keep their overlap and the run stays inside.
            for (var i = 0; i < digits.Count; i++)
            {
                var digit = digits[i];
                var right = left + width - (int)Math.Round(i * stride * scale);
                var digitLeft = left + width - (int)Math.Round((i * stride + cellWidth) * scale);
                glyphs.Add(new ComboGlyphDraw(
                    texturePath,
                    new Rectangle((digit % 5) * cellWidth, (digit / 5) * cellHeight, cellWidth, cellHeight),
                    new Rectangle(digitLeft, top, right - digitLeft, height)));
            }

            return glyphs;
        }

        private void LoadFonts()
        {
            try
            {
                // Create fonts for combo display
                _comboFont = ManagedFont.CreateFont(
                    _graphicsDevice,
                    "NotoSerifJP",
                    48,
                    FontStyle.Bold
                );

                _labelFont = ManagedFont.CreateFont(
                    _graphicsDevice,
                    "NotoSerifJP",
                    20,
                    FontStyle.Regular
                );

            }
            catch (Exception)
            {
                _comboFont = null;
                _labelFont = null;
            }
        }

        private void LoadTextures()
        {
            try
            {
                _resourceManager.TryLoadTexture(TexturePath.ComboDisplay, out var comboTexture);
                _comboTexture = comboTexture;
            }
            catch (Exception)
            {
                _comboTexture = null;
            }

            try
            {
                _resourceManager.TryLoadTexture(TexturePath.ComboDisplayAlt, out var comboTextureAlt);
                _comboTextureAlt = comboTextureAlt;
            }
            catch (Exception)
            {
                _comboTextureAlt = null;
            }
        }

        #endregion

        #region IDisposable Implementation

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    // Dispose managed resources
                    _comboFont?.Dispose();
                    _comboFont = null;
                    _labelFont?.Dispose();
                    _labelFont = null;
                    _comboTexture?.RemoveReference();
                    _comboTexture = null;
                    _comboTextureAlt?.RemoveReference();
                    _comboTextureAlt = null;
                }

                _disposed = true;
            }
        }

        #endregion
    }
}
