using System;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Typed reads that <see cref="ISkinTheme"/> does not expose directly.
    /// </summary>
    public static class SkinThemeExtensions
    {
        /// <summary>
        /// Reads a <c>true</c>/<c>false</c> layout key (case-insensitive); a missing or
        /// malformed value returns <paramref name="fallback"/>.
        /// </summary>
        public static bool GetBool(this ISkinTheme theme, string key, bool fallback)
        {
            if (theme == null)
                return fallback;

            var raw = theme.GetString(key, string.Empty);
            return bool.TryParse(raw?.Trim(), out var value) ? value : fallback;
        }

        /// <summary>Choose the CX Neon illustrations and lane colors only for skins that request them.</summary>
        public static bool UsesArcadeArtwork(this ISkinTheme? theme) =>
            theme?.GetBool("Arcade.Artwork", false) == true;

        /// <summary>Default font family for song titles and artists.</summary>
        public const string DefaultSongTitleFontFamily = "BIZUDPGothic";

        /// <summary>
        /// Font family for song titles and artists on song select, loading and result
        /// ("UI.SongTitleFontFamily"). NX draws them in MS PGothic, which only Windows
        /// ships, so the default is the open BIZ UDPGothic; CX Neon pins NotoSerifJP.
        /// </summary>
        public static string GetSongTitleFontFamily(this ISkinTheme theme)
        {
            var family = theme?.GetString("UI.SongTitleFontFamily", DefaultSongTitleFontFamily)?.Trim();
            return string.IsNullOrEmpty(family) ? DefaultSongTitleFontFamily : family;
        }
    }
}
