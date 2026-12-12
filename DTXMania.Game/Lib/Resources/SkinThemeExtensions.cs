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
    }
}
