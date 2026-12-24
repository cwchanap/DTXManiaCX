using System;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The CX Neon loading screen layout (DTXCX-97), measured from the mockup at 1280x720.
    /// </summary>
    internal static class SongTransitionNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("Transition.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        private static readonly float ProgressSkewTangent = MathF.Tan(MathHelper.ToRadians(16f));

        /// <summary>
        /// SpriteBatch transform for the unskewed progress pieces: CSS skewX(-16deg) about
        /// the bar's middle row, screen point (640, 660). A point maps to
        /// (x - tan(16) * (y - 660), y), so track, fill and stripes shear together.
        /// </summary>
        internal static Matrix ProgressSkewMatrix => Matrix.Identity with
        {
            M21 = -ProgressSkewTangent,
            M41 = 660f * ProgressSkewTangent
        };
    }
}
