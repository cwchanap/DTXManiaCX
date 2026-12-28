#nullable enable

using DTXMania.Game.Lib.UI.Layout;
using Strip = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.NotationStrip;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The numbers that turn notes into marks on a Tab strip. The glyphs have the same size on
    /// both strips (<see cref="Strip.StaffSpace"/>, set by the baked font), while the height of
    /// a staff step is the strip's own.
    /// </summary>
    internal sealed record NotationGeometry
    {
        /// <summary>The first Tab layout.</summary>
        public static NotationGeometry First { get; } = new();

        /// <summary>The CX Neon Tab layout (DTXCX-102).</summary>
        public static NotationGeometry Neon { get; } = new()
        {
            StripTop = TabNeonLayout.Strip.Top,
            StripBottom = TabNeonLayout.Strip.Bottom,
            BottomLineY = 501,
            StaffStep = 14,
            StemLength = 82,
            TripletGap = 6,
            TripletNumberTop = 263,
            BeamThickness = 6,
            BeamLevelSpacing = 9,
            LedgerWidth = 38,
            CentersNotes = true
        };

        public int StripTop { get; private init; } = Strip.StripTop;
        public int StripBottom { get; private init; } = Strip.StripBottom;

        /// <summary>The E4 line, staff step 0.</summary>
        public int BottomLineY { get; private init; } = Strip.E4LineY;

        /// <summary>Height of one staff step, which is half the distance of two staff lines.</summary>
        public int StaffStep { get; private init; } = Strip.DiatonicStep;

        /// <summary>From the highest note of a chord to the top of its stem.</summary>
        public float StemLength { get; private init; } = 7 * Strip.DiatonicStep;

        /// <summary>Between a triplet number and the beam or stem below it.</summary>
        public float TripletGap { get; private init; } = Strip.StaffSpace;

        /// <summary>No triplet number starts higher. Its beam and stems come down with it.</summary>
        public float TripletNumberTop { get; private init; } = float.NegativeInfinity;

        public float LineThickness { get; private init; } = Strip.StaffLineThickness;
        public float StemThickness { get; private init; } = Strip.StemThickness;
        public float BeamThickness { get; private init; } = Strip.BeamThickness;

        /// <summary>From the top of one beam to the top of the next.</summary>
        public float BeamLevelSpacing { get; private init; } = Strip.BeamLevelSpacing;

        /// <summary>Wide enough for every notehead.</summary>
        public float LedgerWidth { get; private init; } = 34;

        /// <summary>A note stands centred on its time instead of starting there.</summary>
        public bool CentersNotes { get; private init; }

        public float StepToY(int staffStep) => BottomLineY - staffStep * StaffStep;
    }
}
