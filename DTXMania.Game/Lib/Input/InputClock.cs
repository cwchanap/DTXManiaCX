using System.Diagnostics;

namespace DTXMania.Game.Lib.Input
{
    /// <summary>
    /// The monotonic high-resolution clock (<see cref="Stopwatch"/> ticks) that stamps every
    /// input. The gameplay song clock reads the same clock, so a hit is judged at the song
    /// time it happened rather than at the next frame (DTXManiaNX BufferedInput).
    /// </summary>
    public static class InputClock
    {
        /// <summary>Reads the clock now.</summary>
        public static long Now() => Stopwatch.GetTimestamp();
    }
}
