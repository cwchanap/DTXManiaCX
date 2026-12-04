using System;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The ± millisecond judgement ranges for one kind of drum lane (DTXManiaNX STHitRanges).
    /// A hit judges a note only within its Poor range, and a pending note is Miss once the
    /// judgement clock is past it by more than its Poor range.
    /// </summary>
    public readonly record struct HitRanges(double PerfectMs, double GreatMs, double GoodMs, double PoorMs)
    {
        /// <summary>Hand lanes (every non-pedal lane): the NX defaults.</summary>
        public static HitRanges Hands { get; } = new(34, 67, 84, 117);

        /// <summary>Pedal lanes (BD, and LP which also carries LBD): NX's DrumPedal ranges.</summary>
        public static HitRanges Pedals { get; } = new(45, 84, 117, 153);

        /// <summary>The narrowest Poor range of any lane.</summary>
        public static double ShortestPoorMs => Math.Min(Hands.PoorMs, Pedals.PoorMs);

        /// <summary>The ranges a note on <paramref name="lane"/> is judged with.</summary>
        public static HitRanges ForLane(int lane) => IsPedalLane(lane) ? Pedals : Hands;

        public static bool IsPedalLane(int lane) =>
            lane == (int)PerformanceUILayout.LaneType.DB || lane == (int)PerformanceUILayout.LaneType.LP;

        /// <summary>
        /// Judges a signed hit delta (positive is late). Like NX, each bound is inclusive;
        /// beyond the Poor range the result is <see cref="JudgementType.Miss"/>.
        /// </summary>
        public JudgementType Judge(double deltaMs)
        {
            var absDelta = Math.Abs(deltaMs);
            if (absDelta <= PerfectMs) return JudgementType.Perfect;
            if (absDelta <= GreatMs) return JudgementType.Great;
            if (absDelta <= GoodMs) return JudgementType.Good;
            if (absDelta <= PoorMs) return JudgementType.Poor;
            return JudgementType.Miss;
        }
    }
}
