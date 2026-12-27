using System;
using System.Globalization;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Formats the two DTX chart-level encodings for display.
    /// Levels 100 and above are hundredths-encoded (815 = 8.15).
    /// Smaller levels use tenths plus the separate decimal field (78 + 33 = 8.13).
    /// </summary>
    public static class ChartLevelFormatter
    {
        public static string Format(int level, int levelDec = 0)
        {
            if (level <= 0)
                return "--";

            return FormatHundredths(ToHundredths(level, levelDec));
        }

        /// <summary>The level in whole hundredths, for example 735 for 7.35.</summary>
        public static int ToHundredths(int level, int levelDec = 0) =>
            level >= 100 ? level : level * 10 + Math.Max(0, levelDec);

        public static string FormatHundredths(int hundredths) =>
            (hundredths / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
    }
}
