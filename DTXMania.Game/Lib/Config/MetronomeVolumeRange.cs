using System;
using System.Globalization;

namespace DTXMania.Game.Lib.Config
{
    /// <summary>
    /// Range and display of the metronome click volume, in percent of the click
    /// sounds' own level. There is no 0%: the Metronome setting turns clicks off.
    /// </summary>
    public static class MetronomeVolumeRange
    {
        public const int Min = 10;
        public const int Max = 100;
        public const int Step = 10;
        public const int Default = 70;

        public static int SnapAndClamp(int percent)
        {
            var clamped = Math.Clamp(percent, Min, Max);
            return (int)Math.Round(clamped / (double)Step, MidpointRounding.AwayFromZero) * Step;
        }

        public static string Format(int percent) =>
            percent.ToString(CultureInfo.InvariantCulture) + "%";

        /// <summary>The sound volume (0.0 to 1.0) for a percentage.</summary>
        public static float ToSoundVolume(int percent) => SnapAndClamp(percent) / 100.0f;
    }
}
