#nullable enable

using System;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>
    /// The song title of a CX Neon gameplay screen: gold, turned about its middle, from a
    /// texture this class owns. Without that texture the title is written in plain colour.
    /// </summary>
    internal sealed class NeonPlayTitle : IDisposable
    {
        private static readonly Color Plain = NeonPalette.Gold;

        private readonly NeonLabel? _label;
        private readonly NeonFace _face;
        private readonly Vector2 _left, _middle;
        private readonly float _degrees;
        private readonly NeonTitleLook _look;
        private readonly GraphicsDevice? _device;
        private readonly Func<NeonLabel, Vector2, NeonGradientText?> _render;
        private readonly ILogger? _logger;

        private NeonGradientText? _texture;
        private SpriteBatch? _textBatch;
        private bool _stale = true;
        private bool _failed;

        /// <param name="slot">Its anchor is the title's middle, or its left end when aligned left.</param>
        /// <param name="render">Makes the texture from the left end; null makes the gold title.</param>
        public NeonPlayTitle(
            NeonFontSet fonts, NeonTextSlot slot, string text, float degrees, NeonTitleLook look,
            GraphicsDevice? device, Func<NeonLabel, Vector2, NeonGradientText?>? render, ILogger? logger)
        {
            _label = slot.Fit(fonts, text);
            _face = slot.Face;
            Width = _label?.Width() ?? 0f;
            _left = LeftEnd(slot, Width);
            _middle = _left + new Vector2(Width / 2f, 0f);
            _degrees = degrees;
            _look = look;
            _device = device;
            _render = render ?? RenderGold;
            _logger = logger;
        }

        /// <summary>0 without a title.</summary>
        public float Width { get; }

        /// <summary>Where a title of this width starts before it is turned.</summary>
        internal static Vector2 LeftEnd(NeonTextSlot slot, float width) =>
            slot.Align == NeonAlign.Left ? slot.Anchor : slot.Anchor - new Vector2(width / 2f, 0f);

        /// <summary>The texture is made again by the next <see cref="Update"/>.</summary>
        public void Invalidate() => _stale = true;

        /// <summary>
        /// Makes the texture when it is still to be made; call outside draw. A failure is
        /// logged once.
        /// </summary>
        public void Update()
        {
            if (!_stale)
                return;
            _stale = false;
            _texture?.Dispose();
            _texture = null;
            if (_label is not { } label)
                return;

            try
            {
                _texture = _render(label, _left);
            }
            catch (Exception ex)
            {
                if (!_failed)
                    _logger?.LogWarning(ex, "CX Neon gameplay title drawn plain: its texture could not be made");
                _failed = true;
            }
        }

        public void Draw(NeonCanvas canvas)
        {
            if (_label is not { } label)
                return;

            if (_texture != null)
            {
                canvas.Gradient(_texture, _middle, _degrees);
                return;
            }

            // TurnedText turns about the middle of the text's left end; put that where the
            // turn about the title's middle would.
            float radians = MathHelper.ToRadians(_degrees);
            var left = _middle - new Vector2(MathF.Cos(radians), MathF.Sin(radians)) * (Width / 2f);
            canvas.TurnedText(label, left, _degrees, Plain);
        }

        public void Dispose()
        {
            _texture?.Dispose();
            _texture = null;
            _textBatch?.Dispose();
            _textBatch = null;
        }

        private NeonGradientText? RenderGold(NeonLabel title, Vector2 left)
        {
            if (_device == null || title.Size.X <= 0f)
                return null;

            _textBatch ??= new SpriteBatch(_device);
            return NeonGoldTitle.Render(_textBatch, _face, title, left, includeGlyphInk: true, _look);
        }
    }
}
