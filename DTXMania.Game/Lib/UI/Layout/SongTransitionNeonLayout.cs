using System;
using DTXMania.Game.Lib.Resources;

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
    }
}
