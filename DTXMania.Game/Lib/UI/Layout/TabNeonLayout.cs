#nullable enable

using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The CX Neon Tab gameplay layout (DTXCX-102) at 1280x720: where each 7_neon_tab_* picture
    /// is drawn and the cells inside the sheets. The pictures come from tools/skingen/neon_tab.py,
    /// which has the same numbers.
    /// </summary>
    internal static partial class TabNeonLayout
    {
        /// <summary>The strip between its two edge lines.</summary>
        public static readonly Rectangle Strip = new(0, 232, 1280, 337);

        /// <summary>The hit marker, where a note stands at its time.</summary>
        public const int MarkerX = PerformanceUILayout.NotationStrip.HitMarkerX;

        #region Pads

        /// <summary>Notes, legend and bursts, in lane order (LC HH LP SN HT BD LT FT CY RD).</summary>
        public static readonly IReadOnlyList<Color> PadColors = new[]
        {
            new Color(255, 133, 184), new Color(82, 207, 255), new Color(255, 119, 192), new Color(255, 243, 113),
            new Color(97, 237, 129), new Color(199, 165, 255), new Color(255, 112, 108), new Color(255, 180, 79),
            new Color(94, 218, 255), new Color(53, 245, 180)
        };

        private const int LeftBassChannel = 0x1C;
        private const int BassLane = 5;
        private const int LeftPedalLane = 2;

        /// <summary>Staff step of each pad, in lane order.</summary>
        private static readonly int[] PadSteps =
            NotationStripLayout.GetKeyColumnLabels().OrderBy(pad => pad.Lane).Select(pad => pad.StaffStep).ToArray();

        /// <summary>The height at which a pad's notes, legend row and bursts stand.</summary>
        public static float PadY(int lane) => NotationGeometry.Neon.StepToY(PadSteps[lane]);

        /// <summary>
        /// The colour of a note by its channel. Left bass is played on the left pedal but written
        /// on the bass drum's line, so the LBD Graphics option decides, as for the Lanes chips.
        /// </summary>
        public static Color NoteColor(int channel, bool colorCodeLeftBass)
        {
            if (channel == LeftBassChannel)
                return PadColors[colorCodeLeftBass ? BassLane : LeftPedalLane];
            return DTXChartParser.TryGetLane(channel, out int lane) ? PadColors[lane] : Color.White;
        }

        /// <summary>The colour of a hit: its note's, or the pad's when the note's channel is unknown.</summary>
        public static Color BurstColor(int lane, int channel, bool colorCodeLeftBass) =>
            channel == 0 ? PadColors[lane] : NoteColor(channel, colorCodeLeftBass);

        /// <summary>A bass drum note and a left bass note share one notehead, the bass drum's.</summary>
        public static Color HeadColor(IReadOnlyList<Note> notes, bool colorCodeLeftBass)
        {
            int channel = notes[0].Channel;
            for (int i = 1; i < notes.Count && channel == LeftBassChannel; i++)
                channel = notes[i].Channel;
            return NoteColor(channel, colorCodeLeftBass);
        }

        #endregion

        #region Judgment word

        public static readonly Point WordCellSize = new(197, 51);
        public static readonly Vector2 WordCenter = new(MarkerX, 231);

        /// <summary>The word's cell on screen at a scale.</summary>
        public static (float Left, float Top, float Right, float Bottom) WordBounds(float scale)
        {
            float halfWidth = WordCellSize.X * scale / 2, halfHeight = WordCellSize.Y * scale / 2;
            return (WordCenter.X - halfWidth, WordCenter.Y - halfHeight,
                WordCenter.X + halfWidth, WordCenter.Y + halfHeight);
        }

        #endregion
    }
}
