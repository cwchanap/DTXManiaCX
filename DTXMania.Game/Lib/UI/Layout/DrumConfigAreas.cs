using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Stage.DrumConfig;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// What the drum mapping stage has to know about the layout on screen: what can be
    /// clicked and where, the pads' names and the idle text. One instance per layout. The
    /// places a layout does not have are empty and so never hit.
    /// </summary>
    internal sealed class DrumConfigAreas
    {
        private readonly Func<Point, int> _rowAt;
        private readonly Func<Point, int> _pieceAt;

        private DrumConfigAreas(Func<Point, int> rowAt, Func<Point, int> pieceAt)
        {
            _rowAt = rowAt;
            _pieceAt = pieceAt;
        }

        /// <summary>Asks to reset every binding.</summary>
        public Rectangle Reset { get; private init; }

        /// <summary>Leaves the page, as Esc does.</summary>
        public Rectangle Exit { get; private init; }

        /// <summary>On the selected pad's plate: starts listening, and stops it again.</summary>
        public Rectangle PlateButton { get; private init; }

        public IReadOnlyList<string> PadNames { get; private init; } = Array.Empty<string>();

        public string IdleStatus { get; private init; } = string.Empty;

        /// <param name="usesPadIcons">The skin draws pad pictures on the kit, which are larger than the lane codes.</param>
        public static DrumConfigAreas Classic(bool usesPadIcons) => new(
            p => DrumBindingList.HitTestRow(p.X, p.Y),
            p => DrumKitLayout.HitTest(p.X, p.Y, usesPadIcons))
        {
            Reset = DrumConfigUILayout.ResetButton,
            PadNames = Enumerable.Range(0, DrumConfigUILayout.LaneCount).Select(KeyBindings.GetLaneName).ToArray(),
            IdleStatus = "Test any pad or key. Pads: HT/LT lane, CY/RD add, LC exit."
        };

        public static DrumConfigAreas Neon { get; } = new(
            DrumConfigNeonLayout.Rows.HitTest, DrumConfigNeonLayout.Kit.HitTest)
        {
            Reset = DrumConfigNeonLayout.Footer.Reset,
            Exit = DrumConfigNeonLayout.Header.Gear,
            PlateButton = DrumConfigNeonLayout.Plate.Button,
            PadNames = DrumConfigNeonLayout.PadNames,
            IdleStatus = DrumConfigNeonLayout.Status.Idle
        };

        /// <summary>Lane of the row under the point, or -1.</summary>
        public int HitTestRow(Point point) => _rowAt(point);

        /// <summary>Lane of the row or kit piece under the point, or -1.</summary>
        public int HitTestLane(Point point)
        {
            int lane = _rowAt(point);
            return lane >= 0 ? lane : _pieceAt(point);
        }
    }
}
