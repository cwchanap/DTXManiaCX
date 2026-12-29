using System;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>
    /// The slanted, striped progress bar of the startup and loading screens, drawn from the
    /// unskewed 6_neon_progress_* pictures. All places are pre-skew; one transform then
    /// leans track, fill and stripes together.
    /// </summary>
    /// <param name="Track">
    /// The whole bar with its border, before the slant. At most as wide as the art (1144 px):
    /// the stripes are cut to the filled width, never stretched or repeated.
    /// </param>
    internal readonly record struct NeonProgressBar(Rectangle Track)
    {
        /// <summary>The border (1 px) and padding (2 px) around the fill.</summary>
        private const int Inset = 3;

        /// <summary>Art kept unstretched at each end of the track, so its border stays 1 px wide.</summary>
        private const int TrackSlice = 2;

        /// <summary>The fill inside the glow margin of 6_neon_progress_fill.png.</summary>
        internal static readonly Rectangle FillArtContent = new(31, 25, 1138, 10);

        private static readonly float SkewTangent = MathF.Tan(MathHelper.ToRadians(16f));

        /// <summary>Where a full bar's fill goes.</summary>
        internal Rectangle Fill => new(
            Track.X + Inset, Track.Y + Inset, Track.Width - 2 * Inset, Track.Height - 2 * Inset);

        /// <summary>CSS skewX(-16deg) about the bar's own middle row.</summary>
        internal Matrix SkewMatrix => Matrix.Identity with
        {
            M21 = -SkewTangent,
            M41 = (Track.Y + Track.Height / 2f) * SkewTangent
        };

        /// <summary>Filled pixels for a share, held between an empty and a full bar.</summary>
        internal int FillWidth(float fraction) => (int)Math.Round(
            Fill.Width * Math.Clamp((double)fraction, 0.0, 1.0), MidpointRounding.AwayFromZero);

        /// <summary>
        /// Horizontal scale and top-left of the fill picture: its gradient always spans the
        /// filled width, and its glow margin lies outside.
        /// </summary>
        internal (Vector2 Position, float Scale) FillPlacement(int width)
        {
            float scale = width / (float)FillArtContent.Width;
            return (new Vector2(Fill.X - FillArtContent.X * scale, Fill.Y - FillArtContent.Y), scale);
        }

        public void Draw(NeonCanvas canvas, NeonViewArt art, float fraction)
        {
            var bar = this;
            int width = FillWidth(fraction);
            canvas.Transformed(SkewMatrix, batch =>
            {
                var track = art[TexturePath.NeonTransitionProgressTrack];
                var (left, middle, right) = NeonShapes.Slices(
                    track.Width, track.Height, bar.Track, TrackSlice, TrackSlice);
                foreach (var slice in new[] { left, middle, right })
                    Put(batch, track, slice.Destination, slice.Source);
                if (width <= 0)
                    return;

                var (position, scale) = bar.FillPlacement(width);
                art[TexturePath.NeonTransitionProgressFill].Draw(
                    batch, position, new Vector2(scale, 1f), 0f, Vector2.Zero);
                Put(
                    batch, art[TexturePath.NeonTransitionProgressStripes], bar.Fill with { Width = width },
                    new Rectangle(0, 0, width, bar.Fill.Height));
            });
        }

        private static void Put(SpriteBatch batch, ITexture texture, Rectangle destination, Rectangle source) =>
            texture.Draw(batch, destination, source, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
    }
}
