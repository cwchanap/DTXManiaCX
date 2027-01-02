using System;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>
    /// Draws the Neon view in painter order with one SpriteBatch, restarting it where
    /// upright art gives way to slanted text and back (HPA-1107).
    /// </summary>
    internal sealed class NeonCanvas
    {
        // Three passes at this share leave a pixel that only one of them covers half visible.
        private const float SoftShare = 0.45f;
        private static readonly float[] SoftShifts = { -1f / 3f, 0f, 1f / 3f };

        private readonly NeonViewArt _art;
        private SpriteBatch? _batch;
        private bool _open;
        private bool _slanted;
        private RasterizerState? _scissor;

        public NeonCanvas(NeonViewArt art) => _art = art;

        public void Start(SpriteBatch batch) => _batch = batch;

        public void Finish()
        {
            EndPass();
            _batch = null;
        }

        public void Image(string path, Point position) =>
            _art[path].Draw(Pass(false), position.ToVector2());

        public void Image(string path, Rectangle destination, float alpha = 1f) =>
            Image(_art[path], destination, null, Color.White * alpha);

        public void Image(string path, Rectangle destination, Color color) =>
            Image(_art[path], destination, null, color);

        public void Image(ITexture texture, Rectangle destination, Rectangle? source, Color color) =>
            texture.Draw(Pass(false), destination, source, color, 0f, Vector2.Zero, SpriteEffects.None, 0f);

        /// <summary>A picture stretched into <paramref name="destination"/> and turned about its centre.</summary>
        public void TurnedImage(string path, Rectangle destination, float degrees)
        {
            var texture = _art[path];
            var center = new Vector2(
                destination.X + destination.Width / 2f, destination.Y + destination.Height / 2f);
            var scale = new Vector2(
                destination.Width / (float)texture.Width, destination.Height / (float)texture.Height);
            texture.Draw(
                Pass(false), center, scale, MathHelper.ToRadians(degrees),
                new Vector2(texture.Width / 2f, texture.Height / 2f));
        }

        /// <summary>A rendered picture (e.g. the loading screen's blurred backdrop).</summary>
        public void Image(Texture2D? texture, Rectangle destination, Color color)
        {
            if (texture != null)
                Pass(false).Draw(texture, destination, color);
        }

        /// <summary>A picture turned about the middle of its place.</summary>
        public void Turned(
            ITexture texture, Vector2 center, Point size, Rectangle source, float degrees, Color color) =>
            texture.Draw(
                Pass(false), new Rectangle(center.ToPoint(), size), source, color,
                MathHelper.ToRadians(degrees), source.Size.ToVector2() / 2f, SpriteEffects.None, 0f);

        public void Sliced(
            string path, Rectangle destination, int left, int right, float alpha = 1f, Color? tint = null)
        {
            var texture = _art[path];
            var (start, middle, end) = NeonShapes.Slices(texture.Width, texture.Height, destination, left, right);
            var color = (tint ?? Color.White) * alpha;
            Image(texture, start.Destination, start.Source, color);
            Image(texture, middle.Destination, middle.Source, color);
            Image(texture, end.Destination, end.Source, color);
        }

        public void Icon(NeonIcon icon, Rectangle destination, Color color) => Image(
            _art[TexturePath.UiIcons], destination, NeonIconCells.IconSource(icon), color);

        public void Pad(int lane, Rectangle box, float alpha = 1f)
        {
            var source = _art.PadSource(lane);
            Image(_art[TexturePath.PadCaps], NeonShapes.FitPad(source.Size, box), source, Color.White * alpha);
        }

        public void Fill(Rectangle bounds, Color color) => Image(_art.White, bounds, null, color);

        /// <summary>A plain rectangle that leans like the slanted text.</summary>
        public void SlantedFill(Rectangle bounds, Color color) => SlantedImage(_art.White, bounds, null, color);

        /// <summary>
        /// As <see cref="SlantedFill"/> with soft left and right edges: three passes a third of
        /// a pixel apart blur the steps of the lean. For opaque colours.
        /// </summary>
        public void SoftSlantedFill(Rectangle bounds, Color color)
        {
            foreach (float shift in SoftShifts)
            {
                var place = NeonText.SlantedPosition(bounds.Location.ToVector2(), bounds.Height);
                _art.White.Draw(
                    Pass(true), bounds with { X = (int)MathF.Round(place.X) }, null, color * SoftShare, 0f,
                    new Vector2(shift / bounds.Width, 0f), SpriteEffects.None, 0f);
            }
            SlantedFill(new Rectangle(bounds.X + 1, bounds.Y, bounds.Width - 2, bounds.Height), color);
        }

        /// <summary>As <see cref="Line"/> with soft long edges, for a line that is neither level nor upright.</summary>
        public void SoftLine(Vector2 from, Vector2 to, int width, Color color)
        {
            var step = to - from;
            foreach (float shift in SoftShifts)
            {
                _art.White.Draw(
                    Pass(false), new Rectangle(from.ToPoint(), new Point((int)MathF.Round(step.Length()), width)),
                    null, color * SoftShare, MathF.Atan2(step.Y, step.X), new Vector2(0f, 0.5f + shift / width),
                    SpriteEffects.None, 0f);
            }
        }

        /// <summary>
        /// A picture that leans like the slanted text, about its own middle row: its middle
        /// stays at <paramref name="destination"/>.
        /// </summary>
        public void SlantedImage(ITexture texture, Rectangle destination, Rectangle? source, Color color)
        {
            var shifted = NeonText.SlantedPosition(destination.Location.ToVector2(), destination.Height);
            texture.Draw(
                Pass(true), destination with { X = (int)MathF.Round(shifted.X) }, source, color, 0f, Vector2.Zero,
                SpriteEffects.None, 0f);
        }

        /// <summary>A straight stroke of the given width.</summary>
        public void Line(Vector2 from, Vector2 to, int width, Color color)
        {
            var step = to - from;
            _art.White.Draw(
                Pass(false), new Rectangle(from.ToPoint(), new Point((int)MathF.Round(step.Length()), width)), null,
                color, MathF.Atan2(step.Y, step.X), new Vector2(0f, 0.5f), SpriteEffects.None, 0f);
        }

        /// <summary>A bookmark ribbon.</summary>
        public void Ribbon(Rectangle box, Color color)
        {
            for (int column = 0; column < box.Width; column++)
                Fill(NeonShapes.RibbonColumn(box, column), color);
        }

        /// <param name="spacing">Pixels added between letters, as the mockup's letter-spacing does.</param>
        public void Text(
            NeonLabel? label, Vector2 anchor, Color color, NeonAlign align = NeonAlign.Left, float spacing = 0f)
        {
            if (label is { } text)
                Write(Pass(false), text, Round(text.TopLeft(anchor, align, spacing)), color, 0f, Vector2.Zero, spacing);
        }

        /// <param name="spacing">Pixels added between letters, the same the layout measured.</param>
        public void SlantedText(
            NeonLabel? label, Vector2 anchor, Color color, NeonAlign align = NeonAlign.Left, float spacing = 0f)
        {
            if (label is not { } text)
                return;

            var position = NeonText.SlantedTopLeft(text, anchor, align, spacing);
            Write(Pass(true), text, Round(position), color, 0f, Vector2.Zero, spacing);
        }

        /// <summary>A label in its slot, upright or slanted as the slot says.</summary>
        public void Text(NeonLabel? label, NeonTextSlot slot)
        {
            if (slot.Slanted)
                SlantedText(label, slot.Anchor, slot.Color, slot.Align, slot.Spacing);
            else
                Text(label, slot.Anchor, slot.Color, slot.Align, slot.Spacing);
        }

        /// <summary>Text turned about the left end of its middle line.</summary>
        public void TurnedText(NeonLabel? label, Vector2 anchor, float degrees, Color color, float spacing = 0f)
        {
            if (label is not { } text)
                return;

            var origin = new Vector2(0f, (anchor.Y - text.TopLeft(anchor).Y) / text.Run.Scale.Y);
            Write(Pass(false), text, anchor, color, MathHelper.ToRadians(degrees), origin, spacing);
        }

        public void Gradient(NeonGradientText? text, Vector2 pivot, float degrees, float alpha = 1f) =>
            text?.Draw(Pass(false), pivot, MathHelper.ToRadians(degrees), 0f, alpha);

        /// <summary>Gradient text in the slanted pass, leaning about <paramref name="middleY"/>.</summary>
        public void SlantedGradient(NeonGradientText? text, float middleY, float alpha = 1f)
        {
            if (text == null)
                return;

            // At height 0 the slant shift is exactly what the matrix takes from this row.
            float shift = NeonText.SlantedPosition(new Vector2(0f, middleY), 0f).X;
            text.Draw(Pass(true), text.Position, 0f, shift, alpha);
        }

        /// <summary>
        /// Runs one SpriteBatch pass cut off at <paramref name="clip"/>, and gives the device
        /// back the scissor rectangle it had, even when drawing fails. The next pass sets its
        /// own rasterizer state.
        /// </summary>
        public void Clipped(Rectangle clip, Action<SpriteBatch> draw)
        {
            var batch = _batch!;
            EndPass();

            var device = batch.GraphicsDevice;
            var previousClip = device.ScissorRectangle;
            // One per canvas: a state object stays with the device that first used it.
            _scissor ??= new RasterizerState { ScissorTestEnable = true };
            try
            {
                device.ScissorRectangle = clip;
                batch.Begin(rasterizerState: _scissor);
                try
                {
                    draw(batch);
                }
                finally
                {
                    batch.End();
                }
            }
            finally
            {
                device.ScissorRectangle = previousClip;
            }
        }

        /// <summary>Drops the state object <see cref="Clipped"/> made.</summary>
        public void Release()
        {
            _scissor?.Dispose();
            _scissor = null;
        }

        /// <summary>
        /// Runs one SpriteBatch pass under <paramref name="transform"/> (e.g. the loading
        /// screen's skewed progress strip) and ends it again, even when drawing fails.
        /// </summary>
        public void Transformed(Matrix transform, Action<SpriteBatch> draw)
        {
            var batch = _batch!;
            EndPass();
            batch.Begin(transformMatrix: transform);
            try
            {
                draw(batch);
            }
            finally
            {
                batch.End();
            }
        }

        internal static void Write(
            SpriteBatch batch, NeonLabel text, Vector2 position, Color color, float rotation, Vector2 origin,
            float spacing = 0f)
        {
            // The face is shared, so it gets its own spacing back at once: the batch has
            // placed the glyphs by the time DrawString returns.
            var face = spacing == 0f ? null : text.Run.Font.SpriteFont;
            float own = face?.Spacing ?? 0f;
            if (face != null)
                face.Spacing = own + (spacing / text.Run.Scale.X);
            try
            {
                text.Run.Font.DrawString(
                    batch, text.Run.Text, position, color, rotation, origin, text.Run.Scale, SpriteEffects.None, 0f);
            }
            finally
            {
                if (face != null)
                    face.Spacing = own;
            }
        }

        // Whole pixels keep the baked glyphs sharp.
        private static Vector2 Round(Vector2 position) =>
            new(MathF.Round(position.X), MathF.Round(position.Y));

        private void EndPass()
        {
            if (_open)
                _batch!.End();
            _open = false;
        }

        private SpriteBatch Pass(bool slanted)
        {
            var batch = _batch!;
            if (_open && _slanted == slanted)
                return batch;

            EndPass();
            batch.Begin(transformMatrix: slanted ? NeonText.SlantMatrix : null);
            _open = true;
            _slanted = slanted;
            return batch;
        }
    }
}
