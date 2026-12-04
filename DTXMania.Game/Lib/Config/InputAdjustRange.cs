using System;
using System.Globalization;

namespace DTXMania.Game.Lib.Config
{
    /// <summary>
    /// Range and display of Input Adjust: DTXManiaNX InputAdjustTimeDrums, in ms.
    /// </summary>
    public static class InputAdjustRange
    {
        public const int Min = -99;
        public const int Max = 99;
        public const int Step = 1;
        public const int Default = 0;

        public static int Clamp(int value) => Math.Clamp(value, Min, Max);

        public static string Format(int value) =>
            value.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " ms";
    }
}
