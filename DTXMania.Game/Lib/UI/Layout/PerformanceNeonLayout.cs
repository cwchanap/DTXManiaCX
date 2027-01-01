#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The CX Neon Lanes gameplay layout (DTXCX-93) at 1280x720: where each 7_neon_* picture
    /// is drawn and the cells inside the sheets. Rectangles named after a picture or a bar are
    /// on screen; cells and pieces are source rectangles in their sheet.
    /// </summary>
    internal static partial class PerformanceNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("Performance.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Every part the screen takes from a sheet, or none for a picture drawn whole. A
        /// sheet without one of them would leave that part of the screen empty.
        /// </summary>
        public static IEnumerable<Rectangle> SheetCells(string path) => path switch
        {
            TexturePath.NeonPlayLanes => new[] { LanesLeftFrame, LanesRightFrame },
            TexturePath.NeonPlayPadStrip => Enumerable.Range(0, PerformanceUILayout.LaneCount).Select(PadCell),
            TexturePath.NeonPlayChips => Enumerable.Range(0, PerformanceUILayout.LaneCount).Select(ChipCell).Append(ChipBassCell),
            TexturePath.NeonPlayHits => Enumerable.Range(0, PerformanceUILayout.LaneCount)
                .SelectMany(lane => new[] { HitSparkCell(lane), HitStarCell(lane) }),
            TexturePath.NeonPlayJudgements => Enum.GetValues<JudgementType>()
                .SelectMany(word => new[] { JudgementCell(word, glow: false), JudgementCell(word, glow: true) }),
            TexturePath.NeonPlayCombo => Enumerable.Range(0, 10)
                .SelectMany(digit => new[] { ComboGlowCell(digit), ComboDigitCell(digit) }).Append(ComboLabelSource),
            TexturePath.NeonPlayIcons => new[] { PlayerIcon, FastSlowIcon, AchievementIcon },
            TexturePath.NeonPlayBars => new[]
            {
                LifeTrack, LifeFill, LifeStripes, LifeEdge, SongTrack, SongFill, SongStripes, SongEdge
            },
            // The difficulty badge: two fixed ends and a middle to stretch.
            TexturePath.NeonTransitionChip or TexturePath.NeonTransitionChipShade =>
                new[] { new Rectangle(0, 0, 2 * SongTransitionNeonLayout.Badge.ArtSlice + 1, 1) },
            _ => Array.Empty<Rectangle>()
        };

        #region Playfield

        /// <summary>lanes.png: frame, floor and separators.</summary>
        public static readonly Rectangle Lanes = new(258, 0, 764, 720);

        // Sources in lanes.png, each drawn at Lanes.Location plus its own. Without the lane
        // background only the two frame slices are drawn.
        public static readonly Rectangle LanesLeftFrame = new(0, 0, 31, 720);
        public static readonly Rectangle LanesRightFrame = new(733, 0, 31, 720);

        public static readonly Rectangle LaneTint = new(289, 439, 702, 281);
        public static readonly Rectangle PadStrip = new(289, 609, 702, 111);

        /// <summary>hit_line.png; the line itself is on its middle row and the rows beside it.</summary>
        public static readonly Rectangle HitLine = new(289, 561, 702, 41);

        /// <summary>The source of one lane's pad box in pad_strip.png.</summary>
        public static Rectangle PadCell(int lane)
        {
            int left = (int)Math.Round(PadStrip.Width / 10.0 * lane);
            int right = (int)Math.Round(PadStrip.Width / 10.0 * (lane + 1));
            return new Rectangle(left, 0, right - left, PadStrip.Height);
        }

        /// <summary>The section strip; its faint fill is part of the right panel.</summary>
        public static readonly Rectangle SectionStrip = new(1007, 28, 20, 548);

        public const int HitLineY = 581;

        /// <summary>
        /// Ten lanes of 70.2 px from x 289, cut where the pad boxes are, in the frame from
        /// x 285 to 995. The timing number starts 14 px below the word's centre at three
        /// quarters of NX's 15x19.
        /// </summary>
        public static readonly LaneGeometry Geometry = new(
            Enumerable.Range(0, PerformanceUILayout.LaneCount).Select(lane => (
                PadStrip.X + PadCell(lane).X,
                PadCell(lane).Width,
                // The mockup's centres; decimal keeps the halfway one exact.
                (int)Math.Round(PadStrip.X + 70.2m * lane + 35.1m, MidpointRounding.AwayFromZero))),
            HitLineY, areaLeft: 285, areaRight: 995, timingOffsetY: 14, timingGlyph: new Point(11, 14));

        private const float SectionGap = 2f;

        /// <summary>
        /// A section's bar in the strip: 64 of them bottom-up with 2 px gaps, each
        /// <paramref name="width"/> pixels from the left, up to the strip's width.
        /// </summary>
        public static Rectangle SectionRect(int section, int width)
        {
            float pitch = (SectionStrip.Height + SectionGap) / NxProgressRecord.SectionCount;
            float bottom = SectionStrip.Bottom - section * pitch;
            int top = (int)Math.Round(bottom - pitch + SectionGap);
            return new Rectangle(
                SectionStrip.X, top, Math.Clamp(width, 0, SectionStrip.Width), (int)Math.Round(bottom) - top);
        }

        /// <summary>The bar colour of a section's state, or null when it draws nothing.</summary>
        public static Color? SectionColor(ProgressSectionState state) => state switch
        {
            ProgressSectionState.Upcoming => new Color(0x64, 0x72, 0x9a),
            ProgressSectionState.Cleared => new Color(0xff, 0xdc, 0x65),
            ProgressSectionState.Missed => new Color(0x36, 0xcf, 0xff),
            _ => null
        };

        /// <summary>The 2 px white line at the current place, 0 at the bottom to 1 at the top.</summary>
        public static Rectangle NowLine(float fraction)
        {
            int y = SectionStrip.Bottom - (int)Math.Round(Math.Clamp(fraction, 0f, 1f) * SectionStrip.Height) - 1;
            return new Rectangle(
                SectionStrip.X, Math.Clamp(y, SectionStrip.Top, SectionStrip.Bottom - 2), SectionStrip.Width, 2);
        }

        #endregion

        #region Chips and judgment words

        public static readonly Point ChipBody = new(62, 15);

        /// <summary>Where the body starts inside its cell; the rest is glow.</summary>
        public static readonly Point ChipBodyOffset = new(9, 9);

        /// <summary>A lane's chip in chips.png, lanes 0 to 9 in pad order.</summary>
        public static Rectangle ChipCell(int lane) => new(lane * 80, 0, 80, 33);

        /// <summary>
        /// Where a chip's cell is drawn for a note centred at <paramref name="noteY"/>: the
        /// body is centred on the lane, and its middle row is <paramref name="noteY"/> rounded
        /// half up, so at the note's own time it is the hit line's middle row.
        /// </summary>
        public static Rectangle ChipBounds(int lane, double noteY)
        {
            var cell = ChipCell(lane);
            return new Rectangle(
                Geometry.CentreX(lane) - ChipBodyOffset.X - ChipBody.X / 2,
                (int)Math.Floor(noteY + 0.5) - ChipBodyOffset.Y - ChipBody.Y / 2,
                cell.Width, cell.Height);
        }

        /// <summary>The left pedal in the bass drum's colour.</summary>
        public static Rectangle ChipBassCell => ChipCell(10);

        /// <summary>A lane's hit spark in hits.png.</summary>
        public static Rectangle HitSparkCell(int lane) => new(lane * 160, 0, 160, 160);

        /// <summary>A lane's hit star in hits.png.</summary>
        public static Rectangle HitStarCell(int lane) => new(lane * 24 + 2, 162, 20, 20);

        /// <summary>The left half of a chip's body, without its glow: the piece a hit throws off.</summary>
        public static Rectangle ChipPiece(int lane, bool bassColour)
        {
            var cell = bassColour ? ChipBassCell : ChipCell(lane);
            return new Rectangle(cell.Location + ChipBodyOffset, new Point(ChipBody.X / 2, ChipBody.Y));
        }

        /// <summary>
        /// A word in judgements.png, centred in an 80x21 cell and drawn 1:1 at rest.
        /// </summary>
        public static Rectangle JudgementCell(JudgementType judgement, bool glow) =>
            new((int)judgement * 82, glow ? 23 : 0, 80, 21);

        #endregion

        #region Combo

        /// <summary>Screen y of a digit cell's top.</summary>
        public const int ComboDigitTop = 202;

        /// <summary>A digit cell is drawn this far left of its pen position.</summary>
        public const int ComboDigitPenX = 20;

        /// <summary>The number is centred here: it starts half the sum of its advances to the left.</summary>
        public const float ComboCentreX = 139.5f;

        /// <summary>Pen step after each digit 0 to 9.</summary>
        public static readonly IReadOnlyList<int> ComboAdvances = new[] { 58, 33, 45, 46, 47, 45, 51, 42, 53, 51 };

        /// <summary>A digit's soft glow in combo.png. Draw every glow before any digit.</summary>
        public static Rectangle ComboGlowCell(int digit) => new(digit * 100, 0, 100, 120);

        /// <summary>A digit in combo.png.</summary>
        public static Rectangle ComboDigitCell(int digit) => new(digit * 100, 120, 100, 120);

        public static readonly Rectangle ComboLabelSource = new(0, 240, 122, 32);
        public static readonly Rectangle ComboLabel = new(74, 304, 122, 32);

        #endregion

        #region Columns

        public static readonly Rectangle LeftPanel = new(0, 0, 285, 720);
        public static readonly Rectangle RightPanel = new(995, 0, 285, 720);

        // Cells of icons.png.
        public static readonly Rectangle PlayerIcon = new(0, 0, 28, 28);
        public static readonly Rectangle FastSlowIcon = new(28, 0, 28, 28);
        public static readonly Rectangle AchievementIcon = new(56, 0, 28, 28);

        /// <summary>jacket_frame.png, open for the picture, which turns with it.</summary>
        public static readonly Rectangle JacketFrame = new(1039, 42, 220, 220);
        public static readonly Vector2 JacketCentre = new(1148.5f, 151.5f);
        public const int JacketSize = 137;
        public const float JacketDegrees = 4f;

        #endregion

        #region Bars

        // Upright places on screen; the game leans each bar by its CSS skewX about its
        // middle row. For a share of a bar, the fill is stretched to that width, the stripes
        // are cut to it by source width, and the edge goes round it in three slices.
        public static readonly Rectangle LifeBar = new(35, 658, 198, 22);
        public const float LifeSkewDegrees = -12f;
        public static readonly Rectangle SongBar = new(1046, 529, 205, 16);
        public static readonly Rectangle SongBarFill = new(1049, 532, 199, 10);
        public const float SongSkewDegrees = -16f;

        // Sources in bars.png.
        public static readonly Rectangle LifeTrack = new(0, 0, 198, 22);
        public static readonly Rectangle LifeFill = new(0, 24, 198, 22);
        public static readonly Rectangle LifeStripes = new(0, 48, 198, 22);
        public static readonly Rectangle LifeEdge = new(0, 72, 36, 46);
        public static readonly Rectangle SongTrack = new(0, 120, 205, 16);
        public static readonly Rectangle SongFill = new(0, 138, 199, 10);
        public static readonly Rectangle SongStripes = new(0, 150, 199, 10);
        public static readonly Rectangle SongEdge = new(0, 162, 40, 38);

        // An edge is drawn this far outside the filled part on every side; its two ends are
        // that plus 4 px wide, and the 4 px between them stretch.
        public const int LifeEdgePad = 12;
        public const int SongEdgePad = 14;
        public const int BarEdgeInset = 4;

        #endregion
    }
}
