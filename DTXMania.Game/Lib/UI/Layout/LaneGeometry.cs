#nullable enable

using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// Where the ten drum lanes and the hit line are, and how the timing number sits under
    /// a judgment word. <see cref="Classic"/> is the classic and NX layout; the CX Neon
    /// one is <see cref="PerformanceNeonLayout.Geometry"/>.
    /// </summary>
    public sealed class LaneGeometry
    {
        private readonly Rectangle[] _lanes;
        private readonly int[] _centres;
        private readonly int[] _sparks;

        internal LaneGeometry(
            IEnumerable<(int Left, int Width, int CentreX)> lanes, int hitLineY, int areaLeft, int areaRight,
            int timingOffsetY, Point timingGlyph, int[]? sparkX = null)
        {
            var all = lanes.ToArray();
            _lanes = all.Select(lane => new Rectangle(lane.Left, 0, lane.Width, PerformanceUILayout.LaneHeight)).ToArray();
            _centres = all.Select(lane => lane.CentreX).ToArray();
            _sparks = sparkX ?? _centres;
            HitLineY = hitLineY;
            AreaLeft = areaLeft;
            AreaRight = areaRight;
            TimingOffsetY = timingOffsetY;
            TimingGlyph = timingGlyph;
        }

        public static LaneGeometry Classic { get; } = new(
            Enumerable.Range(0, PerformanceUILayout.LaneCount).Select(lane => (
                PerformanceUILayout.GetLaneLeftX(lane),
                PerformanceUILayout.GetLaneWidth(lane),
                PerformanceUILayout.GetLaneX(lane))),
            PerformanceUILayout.JudgelineY,
            PerformanceUILayout.GetLaneLeftX(0),
            PerformanceUILayout.GetLaneRightX(PerformanceUILayout.LaneCount - 1),
            // NX draws the lag run at its 43px judge text top + 34.
            34 - PerformanceUILayout.SpriteJudgementTextAssets.NxTextHalfHeight,
            new Point(
                PerformanceUILayout.HitTimingFeedback.GlyphWidth,
                PerformanceUILayout.HitTimingFeedback.GlyphHeight),
            PerformanceUILayout.NxAttackEffectAssets.NxSparkX);

        public int HitLineY { get; }

        /// <summary>The left edge of the whole lane area, frame included.</summary>
        public int AreaLeft { get; }

        /// <summary>The right edge of the whole lane area, frame included.</summary>
        public int AreaRight { get; }

        /// <summary>The timing number's top, below the judgment word's centre.</summary>
        public int TimingOffsetY { get; }

        /// <summary>The drawn size of one character of the timing number.</summary>
        public Point TimingGlyph { get; }

        /// <summary>One lane over the full screen height.</summary>
        public Rectangle LaneRectangle(int lane) => _lanes[lane];

        /// <summary>Where chips, sparks, words and timing numbers of a lane are centred.</summary>
        public int CentreX(int lane) => _centres[lane];

        /// <summary>Where the hit effect of a lane is centred in gameplay.</summary>
        public int SparkX(int lane) => _sparks[lane];

        /// <summary>Top-left of a timing number of <paramref name="glyphCount"/> characters.</summary>
        public Vector2 TimingNumberPosition(int lane, int glyphCount) => new(
            CentreX(lane) - glyphCount * TimingGlyph.X / 2f,
            PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextCenterY(lane) + TimingOffsetY);
    }

    /// <summary>How a note scrolls down to the hit line.</summary>
    internal static class LaneScroll
    {
        /// <summary>The NX drum velocity at a scroll speed in percent.</summary>
        public static double PixelsPerMs(int scrollSpeedPercent) =>
            PerformanceUILayout.NoteBaseScrollPixelsPerMs * (scrollSpeedPercent / 100.0);

        /// <summary>The height of a note's centre at a song time.</summary>
        public static double NoteY(int hitLineY, double pixelsPerMs, double noteTimeMs, double songTimeMs) =>
            hitLineY - pixelsPerMs * (noteTimeMs - songTimeMs);

        /// <summary>
        /// How long before its time a note enters the screen. Chips are centred on their
        /// position, so one shows until its centre is half a chip above the top edge.
        /// </summary>
        public static double LookAheadMs(int hitLineY, double pixelsPerMs, double chipHeight) =>
            (hitLineY + chipHeight / 2.0) / pixelsPerMs;

        /// <summary>
        /// How long after its time a missed note is still on the screen. As in NX it falls on
        /// behind the hit line and the pads until it has left at the bottom.
        /// </summary>
        public static double PastMs(int hitLineY, double pixelsPerMs, double chipHeight) =>
            (PerformanceUILayout.LaneHeight - hitLineY + chipHeight / 2.0) / pixelsPerMs;

        /// <summary>The same for measure lines in offline render, which end 20 px below the hit line.</summary>
        public static double OfflinePastMs(double pixelsPerMs) => 20 / pixelsPerMs;

        public static bool IsBelowScreen(double noteY, double chipHeight) =>
            noteY > PerformanceUILayout.LaneHeight + chipHeight / 2.0;
    }
}
