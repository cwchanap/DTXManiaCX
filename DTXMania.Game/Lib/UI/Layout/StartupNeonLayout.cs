using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The CX Neon startup screen layout (DTXCX-88), measured from the mockup at 1280x720.
    /// The Y of a text's anchor is the vertical centre of its capitals or digits.
    /// </summary>
    internal static class StartupNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("Startup.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>Art: 1_neon_dial.png, the two arcs that turn inside the ring.</summary>
        public static class Dial
        {
            public const int ArtSize = 434;
            public static readonly Vector2 Center = new(640f, 319f);

            /// <summary>One clockwise turn, as in the mockup.</summary>
            public const double SpinSeconds = 14.0;

            public static float Degrees(double elapsedSeconds) =>
                (float)(elapsedSeconds % SpinSeconds / SpinSeconds * 360.0);
        }

        /// <summary>The picture the screen cuts by constants, which need this exact size.</summary>
        public static readonly IReadOnlyDictionary<string, Point> CutArtSizes = new Dictionary<string, Point>
        {
            [TexturePath.NeonStartupDial] = new(Dial.ArtSize, Dial.ArtSize)
        };

        /// <summary>Art: 1_neon_wordmark.png.</summary>
        public static readonly Point WordmarkPosition = new(192, 248);

        /// <summary>The bar at the loading screen's height, 640 px wide.</summary>
        public static readonly NeonProgressBar Bar = new(new Rectangle(320, 636, 640, 16));

        private static readonly Color Bright = new(242, 247, 255);
        private static readonly Color Muted = new(147, 166, 227);

        // CSS adds the letter spacing after the last letter too, so right-aligned text ends
        // that much before the bar's end.
        private const float StatusY = 610f;
        private const float DetailY = 673f;

        public static readonly NeonTextSlot Status = new(
            NeonFace.Caps15, Bright, new Vector2(320f, StatusY), MaxWidth: 560, Spacing: 1f);

        /// <summary>The two-digit step number, left of <see cref="StepTotal"/>.</summary>
        public static readonly NeonTextSlot Step = new(
            NeonFace.Caps15, Bright, new Vector2(925f, StatusY), NeonAlign.Right, Spacing: 1f);

        public static readonly NeonTextSlot StepTotal = new(
            NeonFace.Caps15, Muted, new Vector2(959f, StatusY), NeonAlign.Right, Spacing: 1f);

        public static readonly NeonTextSlot Charts = new(
            NeonFace.Caps13, Muted, new Vector2(959.5f, DetailY), NeonAlign.Right, Spacing: 0.5f);

        public static readonly NeonTextSlot Version = new(
            NeonFace.Caps11, new Color(117, 135, 198), new Vector2(1239.5f, 686f), NeonAlign.Right, Spacing: 0.5f);

        private const int DetailGap = 24;

        /// <summary>The file being read: the room left of the chart count, less a gap.</summary>
        public static NeonTextSlot Detail(float chartsWidth) => new(
            NeonFace.Caps13, Muted, new Vector2(Bar.Track.X, DetailY),
            MaxWidth: Bar.Track.Width - (chartsWidth > 0f ? DetailGap + (int)MathF.Ceiling(chartsWidth) : 0),
            Spacing: 0.5f);

        /// <summary>
        /// "folder / file" for <see cref="Detail"/>. The files of a song often differ only in their
        /// own name, so a long folder is cut first, and left out when the file needs the whole room.
        /// </summary>
        public static NeonLabel? FitDetail(NeonFontSet fonts, string folder, string file, float chartsWidth)
        {
            var slot = Detail(chartsWidth);
            // Null when the line had to be cut to fit.
            NeonLabel? Whole(string name)
            {
                var line = $"{name} / {file}";
                return slot.Fit(fonts, line) is { } label && label.Run.Text == line ? label : null;
            }

            if (folder.Length == 0)
                return slot.Fit(fonts, file);
            if (Whole(folder) is { } whole)
                return whole;

            var cut = TextHelper.TruncateToWidthCore(
                folder, 0f, name => new Vector2(Whole(name) == null ? 1f : 0f, 0f), truncateStart: false);
            return cut.Length > "...".Length ? Whole(cut) : slot.Fit(fonts, file);
        }
    }
}
