using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>One piece of a texture and where it goes.</summary>
    internal readonly record struct NeonSlice(Rectangle Source, Rectangle Destination);

    /// <summary>
    /// The shapes the Neon view builds from rectangles (HPA-1107): sliced art, cropped
    /// jackets, ribbons, graph bars and gradient bands. No textures, no graphics device.
    /// </summary>
    internal static class NeonShapes
    {
        private const float RibbonNotch = 0.24f;

        /// <summary>"7.35" as "7" and ".35", which are drawn at two sizes.</summary>
        public static (string Whole, string Decimals) SplitLevel(string level)
        {
            int dot = level.IndexOf('.');
            return dot < 0 ? (level, string.Empty) : (level[..dot], level[dot..]);
        }

        /// <summary>Art with fixed ends and a middle stretched to the width of <paramref name="destination"/>.</summary>
        public static (NeonSlice Left, NeonSlice Middle, NeonSlice Right) Slices(
            int width, int height, Rectangle destination, int left, int right)
        {
            int middle = destination.Width - left - right;
            return (
                new(new(0, 0, left, height), new(destination.X, destination.Y, left, destination.Height)),
                new(new(left, 0, width - left - right, height),
                    new(destination.X + left, destination.Y, middle, destination.Height)),
                new(new(width - right, 0, right, height),
                    new(destination.Right - right, destination.Y, right, destination.Height)));
        }

        /// <summary>The middle of a picture in the shape of its target (CSS object-fit: cover).</summary>
        public static Rectangle CoverSource(int width, int height, int targetWidth, int targetHeight)
        {
            if (width * targetHeight > height * targetWidth)
            {
                int cropped = height * targetWidth / targetHeight;
                return new Rectangle((width - cropped) / 2, 0, cropped, height);
            }

            int shortened = width * targetHeight / targetWidth;
            return new Rectangle(0, (height - shortened) / 2, width, shortened);
        }

        /// <summary>One 1 px column of a bookmark ribbon: full at the edges, notched in the middle.</summary>
        public static Rectangle RibbonColumn(Rectangle box, int column)
        {
            float half = box.Width / 2f;
            float towardsMiddle = 1f - MathF.Abs(column + 0.5f - half) / half;
            int notch = (int)MathF.Round(MathF.Round(box.Height * RibbonNotch) * towardsMiddle);
            return new Rectangle(box.X + column, box.Y, 1, box.Height - notch);
        }

        /// <summary>
        /// A filled circle as one strip per pixel row, with a part-covered pixel at each end
        /// so that its edge is soft.
        /// </summary>
        public static IReadOnlyList<(Rectangle Bounds, float Coverage)> Disc(Vector2 center, float radius)
        {
            var strips = new List<(Rectangle, float)>();
            int bottom = (int)MathF.Ceiling(center.Y + radius);
            for (int y = (int)MathF.Floor(center.Y - radius); y < bottom; y++)
            {
                float away = y + 0.5f - center.Y;
                float half = MathF.Sqrt(MathF.Max(0f, radius * radius - away * away));
                int left = (int)MathF.Ceiling(center.X - half);
                int right = (int)MathF.Floor(center.X + half);
                if (right <= left)
                    continue;

                strips.Add((new Rectangle(left, y, right - left, 1), 1f));
                if (left - (center.X - half) is > 0f and var leftEdge)
                    strips.Add((new Rectangle(left - 1, y, 1, 1), leftEdge));
                if (center.X + half - right is > 0f and var rightEdge)
                    strips.Add((new Rectangle(right, y, 1, 1), rightEdge));
            }
            return strips;
        }

        /// <summary>A left to right gradient as plain pieces of <paramref name="step"/> pixels.</summary>
        public static IReadOnlyList<(Rectangle Bounds, Color Color)> GradientSteps(
            Rectangle bounds, int step, IReadOnlyList<(float At, Color Color)> stops)
        {
            var steps = new List<(Rectangle, Color)>();
            for (int x = 0; x < bounds.Width; x += step)
            {
                int width = Math.Min(step, bounds.Width - x);
                steps.Add((
                    new Rectangle(bounds.X + x, bounds.Y, width, bounds.Height),
                    ColorAt(stops, (x + width / 2f) / bounds.Width)));
            }
            return steps;
        }

        /// <summary>The smallest part of a cell that holds what shows in it; the cell when nothing does.</summary>
        public static Rectangle OpaqueBounds(Color[] pixels, int sheetWidth, Rectangle cell)
        {
            int left = cell.Right, top = cell.Bottom, right = cell.Left, bottom = cell.Top;
            for (int y = cell.Top; y < cell.Bottom; y++)
            {
                for (int x = cell.Left; x < cell.Right; x++)
                {
                    // Faint pixels are the soft edge of a glow, not part of the picture.
                    if (pixels[(y * sheetWidth) + x].A <= 16)
                        continue;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x + 1);
                    bottom = Math.Max(bottom, y + 1);
                }
            }
            return right > left ? new Rectangle(left, top, right - left, bottom - top) : cell;
        }

        /// <summary>
        /// Where a pad picture goes: its art as large as fits in 82% by 90% of the box, as in
        /// the mockup, whatever margin the skin's cells leave around it.
        /// </summary>
        public static Rectangle FitPad(Point art, Rectangle box)
        {
            float scale = Math.Min(box.Width * 0.82f / art.X, box.Height * 0.9f / art.Y);
            int width = (int)MathF.Round(art.X * scale);
            int height = (int)MathF.Round(art.Y * scale);
            return new Rectangle(box.Center.X - (width / 2), box.Center.Y - (height / 2), width, height);
        }

        /// <summary>The colour at <paramref name="t"/> of a gradient; the end stops carry on outwards.</summary>
        public static Color ColorAt(IReadOnlyList<(float At, Color Color)> stops, float t)
        {
            for (int i = 1; i < stops.Count; i++)
            {
                if (t >= stops[i].At)
                    continue;
                var (at, color) = stops[i - 1];
                return t <= at ? color : Color.Lerp(color, stops[i].Color, (t - at) / (stops[i].At - at));
            }
            return stops[^1].Color;
        }

        /// <summary>
        /// Horizontal bands that tile a text texture, each with the gradient's colour there.
        /// The gradient runs over the ink, from <paramref name="inkTop"/> to <paramref name="inkBottom"/>.
        /// </summary>
        public static IReadOnlyList<(Rectangle Source, Color Color)> GradientBands(
            Point size, float inkTop, float inkBottom, IReadOnlyList<(float At, Color Color)> stops)
        {
            var bands = new List<(Rectangle Source, Color Color)>();
            for (int y = 0; y < size.Y; y++)
            {
                var color = ColorAt(stops, (y + 0.5f - inkTop) / (inkBottom - inkTop));
                if (bands.Count > 0 && bands[^1].Color == color)
                {
                    var last = bands[^1].Source;
                    bands[^1] = (new Rectangle(0, last.Y, size.X, last.Height + 1), color);
                }
                else
                {
                    bands.Add((new Rectangle(0, y, size.X, 1), color));
                }
            }
            return bands;
        }
    }
}
