using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>
    /// SpriteBatch cannot shade inside letters, so gradient text is written white into a
    /// small texture and put on screen as tinted bands, over flat copies of itself for its
    /// shadows and glow (HPA-1107). Made in update, never in draw.
    /// </summary>
    internal sealed class NeonGradientText : IDisposable
    {
        private const int Padding = 2;

        private readonly RenderTarget2D _target;
        private readonly IReadOnlyList<(Rectangle Source, Color Color)> _bands;
        private readonly IReadOnlyList<(Vector2 Offset, Color Color)> _copies;

        private NeonGradientText(
            RenderTarget2D target, Vector2 position,
            IReadOnlyList<(Rectangle, Color)> bands, IReadOnlyList<(Vector2, Color)> copies)
        {
            _target = target;
            Position = position;
            _bands = bands;
            _copies = copies;
        }

        /// <summary>
        /// Top left of the texture on screen, before any slant or turn.
        /// </summary>
        public Vector2 Position { get; }

        /// <summary>
        /// Position and pixel size of the texture <see cref="Render"/> makes for
        /// <paramref name="parts"/>: the labels' boxes, plus any glyph ink overhang when
        /// <paramref name="includeGlyphInk"/> is true, and <see cref="Padding"/> pixels on
        /// every side.
        /// </summary>
        internal static (Vector2 Position, Point Size) MeasureTarget(
            IReadOnlyList<(NeonLabel Label, Vector2 TopLeft)> parts, bool includeGlyphInk)
        {
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (var (label, topLeft) in parts)
            {
                min = Vector2.Min(min, topLeft);
                max = Vector2.Max(max, topLeft + label.Size);
                if (!includeGlyphInk)
                    continue;
                var ink = NeonText.InkBounds(label);
                min = Vector2.Min(min, topLeft + new Vector2(ink.Left, ink.Top));
                max = Vector2.Max(max, topLeft + new Vector2(ink.Right, ink.Bottom));
            }
            var position = new Vector2(MathF.Floor(min.X) - Padding, MathF.Floor(min.Y) - Padding);
            var size = new Point(
                (int)MathF.Ceiling(max.X - position.X) + Padding,
                (int)MathF.Ceiling(max.Y - position.Y) + Padding);
            return (position, size);
        }

        /// <summary>
        /// Screen top-left where a label at <paramref name="topLeft"/> is written into a
        /// target whose top-left sits at <paramref name="targetPosition"/>: <see cref="Render"/>
        /// rounds the in-target draw position to whole pixels.
        /// </summary>
        internal static Vector2 DrawnOrigin(Vector2 topLeft, Vector2 targetPosition)
        {
            var at = topLeft - targetPosition;
            return new Vector2(
                targetPosition.X + MathF.Round(at.X),
                targetPosition.Y + MathF.Round(at.Y));
        }

        /// <summary>
        /// Writes <paramref name="parts"/>, each at its screen position, into one texture.
        /// The gradient runs from screen row <paramref name="inkTop"/> to
        /// <paramref name="inkBottom"/>. The target follows the labels' boxes unless
        /// <paramref name="includeGlyphInk"/> is true, which also keeps glyph ink overhang
        /// (used by the loading title). Restores the render targets it found.
        /// </summary>
        public static NeonGradientText Render(
            SpriteBatch batch,
            IReadOnlyList<(NeonLabel Label, Vector2 TopLeft)> parts,
            float inkTop,
            float inkBottom,
            IReadOnlyList<(float At, Color Color)> stops,
            IReadOnlyList<(Vector2 Offset, Color Color)> copies,
            bool includeGlyphInk)
        {
            var (position, size) = MeasureTarget(parts, includeGlyphInk);

            var device = batch.GraphicsDevice;
            var target = new RenderTarget2D(
                device, size.X, size.Y, false, SurfaceFormat.Color, DepthFormat.None, 0,
                RenderTargetUsage.PreserveContents);
            var previous = device.GetRenderTargets();
            bool written = false;
            try
            {
                device.SetRenderTarget(target);
                device.Clear(Color.Transparent);
                batch.Begin();
                try
                {
                    foreach (var (label, topLeft) in parts)
                    {
                        var at = DrawnOrigin(topLeft, position) - position;
                        label.Run.Font.DrawString(
                            batch, label.Run.Text, at, Color.White,
                            0f, Vector2.Zero, label.Run.Scale, SpriteEffects.None, 0f);
                    }
                }
                finally
                {
                    batch.End();
                }
                written = true;
            }
            finally
            {
                device.SetRenderTargets(previous);
                if (!written)
                    target.Dispose();
            }

            var bands = NeonShapes.GradientBands(size, inkTop - position.Y, inkBottom - position.Y, stops);
            return new NeonGradientText(target, position, bands, copies);
        }

        /// <summary>
        /// Draws into a begun batch, turned by <paramref name="rotation"/> about the screen
        /// point <paramref name="pivot"/> and moved right by <paramref name="shift"/>.
        /// </summary>
        public void Draw(SpriteBatch batch, Vector2 pivot, float rotation, float shift, float alpha = 1f)
        {
            var origin = pivot - Position;
            var at = new Vector2(pivot.X + shift, pivot.Y);
            foreach (var (offset, color) in _copies)
                batch.Draw(_target, at, null, color * alpha, rotation, origin - offset, 1f, SpriteEffects.None, 0f);
            foreach (var (source, color) in _bands)
            {
                batch.Draw(
                    _target, at, source, color * alpha, rotation, origin - new Vector2(0f, source.Y), 1f,
                    SpriteEffects.None, 0f);
            }
        }

        public void Dispose() => _target.Dispose();
    }
}
