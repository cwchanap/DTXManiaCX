using System;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>Which song select screen a skin asks for.</summary>
    internal enum SongSelectLayoutKind
    {
        Classic,
        Neon
    }

    /// <summary>The CX Neon song select layout (HPA-1107).</summary>
    internal static class SongSelectionNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        public static SongSelectLayoutKind ResolveLayout(ISkinTheme theme) =>
            string.Equals(
                theme.GetString("SongSelect.Layout", "classic")?.Trim(),
                "neon",
                StringComparison.OrdinalIgnoreCase)
                ? SongSelectLayoutKind.Neon
                : SongSelectLayoutKind.Classic;
    }
}
