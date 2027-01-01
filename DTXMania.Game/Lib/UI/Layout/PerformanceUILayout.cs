using Microsoft.Xna.Framework;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// UI layout configuration for PerformanceStage based on DTXManiaNX specifications
    /// Contains all positioning, sizing, and color constants for the drum gameplay UI
    /// Resolution: 1280×720 fixed UI space with pixel-perfect rendering
    /// </summary>
    public static class PerformanceUILayout
    {
        #region Screen Configuration

        /// <summary>
        /// DTXManiaNX screen resolution - 1280×720 letterboxed 16:9
        /// </summary>
        public static readonly Vector2 ScreenResolution = new(GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight);

        /// <summary>
        /// Screen width in pixels
        /// </summary>
        public const int ScreenWidth = GameConstants.Display.VirtualWidth;

        /// <summary>
        /// Screen height in pixels
        /// </summary>
        public const int ScreenHeight = GameConstants.Display.VirtualHeight;

        public static Vector2 ScreenCenter => new Vector2(ScreenWidth / 2, ScreenHeight / 2);
        public static Vector2 ScreenSize => new Vector2(ScreenWidth, ScreenHeight);

        /// <summary>
        /// Judgeline Y position (non-reverse layout), matching NX default drums judge line.
        /// </summary>
        public const int JudgelineY = 561;

        /// <summary>
        /// Ready state pulse frequency for text animation
        /// </summary>
        public const double ReadyPulseFrequency = 2.0;

        public const double AudioPreparationProgressDelaySeconds = 0.25;

        #endregion

        #region Drum Lane System Configuration

        /// <summary>
        /// Number of drum lanes (classic DTXMania drum layout)
        /// </summary>
        public const int LaneCount = 10;

        /// <summary>
        /// Lane types in corrected DTXMania order: LC, HH, LP, SN, HT, DB, LT, FT, CY
        /// </summary>
        public enum LaneType
        {
            LC = 0,  // Left Cymbal
            HH = 1,  // Hi-Hat
            LP = 2,  // Left Pedal
            SN = 3,  // Snare Drum
            HT = 4,  // High Tom
            DB = 5,  // Bass Drum (Drum Bass)
            LT = 6,  // Low Tom
            FT = 7,  // Floor Tom
            CY = 8,  // Cymbal (Right Cymbal)
            RD = 9   // Right Pedal (Ride)
        }

        /// <summary>
        /// Lane names for display purposes - corrected order: LC, HH, LP, SN, HT, DB, LT, FT, CY
        /// </summary>
        public static readonly string[] LaneNames = new string[]
        {
            "LC", "HH", "LP", "SN", "HT", "DB", "LT", "FT", "CY", "RD"
        };

        /// <summary>
        /// Lane center X positions based on DTXManiaNX layout specifications
        /// Reordered for gameplay order: LC, HH, LP, SN, HT, DB, LT, FT, CY
        /// These positions are pixel-perfect from 7_Paret.png sprite sheet layout
        /// </summary>
        public static readonly int[] LaneCenterX = new int[]
        {
            295 + 36,  // Lane 0: LC - X=295, width=72, center=295+36=331
            367 + 24,  // Lane 1: HH - X=367, width=49, center=367+24.5≈391
            416 + 25,  // Lane 2: Missing - X=416, width=51, center=416+25.5≈441
            467 + 28,  // Lane 3: SD - X=467, width=57, center=467+28.5≈495
            524 + 24,  // Lane 4: HT - X=524, width=49, center=524+24.5≈548
            573 + 34,  // Lane 5: LP - X=573, width=69, center=573+34.5≈607
            642 + 24,  // Lane 6: LT - X=642, width=49, center=642+24.5≈666
            691 + 27,  // Lane 7: FT - X=691, width=54, center=691+27=718
            745 + 35,  // Lane 8: RC - X=745, width=70, center=745+35=780
            815 + 19   // Lane 9: RD - X=815, width=38, center=815+19=834
        };

        /// <summary>
        /// NX chip X per lane (CStagePerfDrumsScreen.nチャンネルtoX座標, lane type A with
        /// RC then RD): LC, HH, LP, SN, HT, BD, LT, FT, CY, RD. NX draws a chip 5px left of it.
        /// </summary>
        public static readonly int[] NxChipX = { 298, 370, 419, 470, 527, 582, 645, 694, 748, 815 };

        /// <summary>
        /// Lane widths based on 7_Paret.png sprite sheet
        /// Reordered for gameplay order: LC, HH, LP, SN, HT, DB, LT, FT, CY
        /// </summary>
        public static readonly int[] LaneWidths = new int[]
        {
            72, // Lane 0: LC - Width matches source rectangle (72)
            49, // Lane 1: HH - Width matches source rectangle (49)
            51, // Lane 2: Missing lane - Width calculated (121+51=172, so width=51)
            57, // Lane 3: SD - Width matches source rectangle (57)
            49, // Lane 4: HT - Width matches source rectangle (49)
            69, // Lane 5: LP - Width matches source rectangle (69)
            49, // Lane 6: LT - Width matches source rectangle (49)
            54, // Lane 7: FT - Width matches source rectangle (54)
            70, // Lane 8: RC - Width matches source rectangle (70)
            38  // Lane 9: RD - Width matches source rectangle (38)
        };

        /// <summary>
        /// Lane left X positions based on 7_Paret.png sprite sheet  
        /// Corrected order: LC, HH, SD, LP, HT, LT, FT, RC, RD
        /// </summary>
        public static readonly int[] LaneLeftX = new int[]
        {
            295, // Lane 0: LC - Left Cymbal  
            367, // Lane 1: HH - Hi-Hat
            416, // Lane 2: Missing lane between HH and SD (seamless after HH)
            467, // Lane 3: SD - Snare Drum
            524, // Lane 4: HT - High Tom
            573, // Lane 5: LP - Bass Drum (Low Pedal)  
            642, // Lane 6: LT - Low Tom  
            691, // Lane 7: FT - Floor Tom
            745, // Lane 8: RC - Ride Cymbal
            815  // Lane 9: RD - Ride (alternate position)
        };

        /// <summary>
        /// Default drum colors for visual feedback - all 10 lanes
        /// </summary>
        private static readonly Color[] LaneColors =
        {
            new Color(0xA0, 0x40, 0xFF), // Lane 0: LC - Purple
            new Color(0xFF, 0xC8, 0x00), // Lane 1: HH - Yellow
            new Color(0xFF, 0x60, 0xFF), // Lane 2: LP - Magenta
            new Color(0xFF, 0x40, 0x40), // Lane 3: SD - Red
            new Color(0x00, 0xC8, 0xFF), // Lane 4: HT - Light Blue
            new Color(0xFF, 0x80, 0x00), // Lane 5: BD - Orange
            new Color(0x00, 0x80, 0xFF), // Lane 6: LT - Blue
            new Color(0x00, 0xFF, 0x80), // Lane 7: FT - Green
            new Color(0xFF, 0x64, 0xC8), // Lane 8: RC - Pink
            new Color(0xFF, 0x64, 0xC8)  // Lane 9: RD - Pink
        };

        private static readonly Color[] ArcadeLaneColors =
        {
            Color.PaleVioletRed, // Left crash
            Color.DeepSkyBlue,   // Hi-hat
            Color.HotPink,       // Left pedal
            Color.Yellow,        // Snare
            Color.Green,         // High tom
            Color.MediumPurple,  // Bass drum
            Color.Red,           // Low tom
            Color.Orange,        // Floor tom
            Color.DeepSkyBlue,   // Right crash
            new Color(53, 245, 180) // Separate ride lane in CX
        };

        /// <summary>
        /// Lane height - NX draws the drum lane panel through the full virtual-height playfield.
        /// </summary>
        public const int LaneHeight = ScreenHeight;

        #endregion

        #region Lane Position Calculations

        /// <summary>
        /// Get the center X position of a lane by index
        /// </summary>
        /// <param name="laneIndex">Lane index (0-9)</param>
        /// <returns>X position of the lane center</returns>
        public static int GetLaneX(int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= LaneCount)
                throw new ArgumentOutOfRangeException(nameof(laneIndex),
                    $"Lane index must be between 0 and {LaneCount - 1}");

            return LaneCenterX[laneIndex];
        }

        /// <summary>
        /// Get the left edge X position of a lane by index
        /// </summary>
        /// <param name="laneIndex">Lane index (0-9)</param>
        /// <returns>X position of the lane's left edge</returns>
        public static int GetLaneLeftX(int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= LaneCount)
                throw new ArgumentOutOfRangeException(nameof(laneIndex),
                    $"Lane index must be between 0 and {LaneCount - 1}");

            return LaneLeftX[laneIndex];
        }

        /// <summary>
        /// Get the width of a lane by index
        /// </summary>
        /// <param name="laneIndex">Lane index (0-9)</param>
        /// <returns>Width of the lane in pixels</returns>
        public static int GetLaneWidth(int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= LaneCount)
                throw new ArgumentOutOfRangeException(nameof(laneIndex),
                    $"Lane index must be between 0 and {LaneCount - 1}");

            return LaneWidths[laneIndex];
        }

        /// <summary>
        /// Calculate the right edge X position of a lane by index
        /// </summary>
        /// <param name="laneIndex">Lane index (0-9)</param>
        /// <returns>X position of the lane's right edge</returns>
        public static int GetLaneRightX(int laneIndex)
        {
            return GetLaneLeftX(laneIndex) + GetLaneWidth(laneIndex);
        }

        /// <summary>
        /// Get the center X position of a specific lane (0-indexed)
        /// </summary>
        public static int GetLaneCenterX(int laneIndex)
        {
            return GetLaneX(laneIndex);
        }

        /// <summary>
        /// Get the rectangle bounds for a lane
        /// </summary>
        /// <param name="laneIndex">Lane index (0-9)</param>
        /// <returns>Rectangle representing the lane bounds</returns>
        public static Rectangle GetLaneRectangle(int laneIndex)
        {
            return new Rectangle(GetLaneLeftX(laneIndex), 0, GetLaneWidth(laneIndex), LaneHeight);
        }

        /// <summary>
        /// Get lane color for compatibility (using default drum colors)
        /// </summary>
        /// <param name="laneIndex">Lane index (0-9)</param>
        /// <param name="arcade">Use the opted-in CX Neon lane colors.</param>
        /// <returns>Color for the lane</returns>
        public static Color GetLaneColor(int laneIndex, bool arcade = false)
        {
            if (laneIndex < 0 || laneIndex >= LaneCount)
                throw new ArgumentOutOfRangeException(nameof(laneIndex),
                    $"Lane index must be between 0 and {LaneCount - 1}");

            return arcade ? ArcadeLaneColors[laneIndex] : LaneColors[laneIndex];
        }

        #endregion

        #region Score Display (7_score numbersGD.png)

        /// <summary>
        /// Score display configuration (top-left)
        /// </summary>
        public static class Score
        {
            public static readonly Vector2 LabelPosition = new Vector2(40, 13);
            public static readonly Vector2 LabelSize = new Vector2(86, 28);
            public static readonly Vector2 FirstDigitPosition = new Vector2(40, 41);
            public static readonly Vector2 DigitSize = new Vector2(36, 50);
            public const int DigitSpacing = 34; // with -2px overlap
            public const int MaxDigits = 7;
        }

        #endregion

        #region Combo Display (ScreenPlayDrums combo.png)

        /// <summary>
        /// Combo display slots inside the right-side skill meter frame.
        /// The number slot fits the widest three-digit normal run (3×120 − 2×6 = 348 px)
        /// at a fixed scale shared by one through three digits; the alt atlas is fitted
        /// with the same scale and shrinks only when a longer run overflows.
        /// </summary>
        public static class Combo
        {
            /// <summary>Normal atlas digit cell.</summary>
            public const int DigitWidth = 120;
            public const int DigitHeight = 160;

            /// <summary>Alt atlas digit cell used for 4+ digits.</summary>
            public const int AltDigitWidth = 96;
            public const int AltDigitHeight = 128;

            /// <summary>Native overlap between neighbouring digit cells.</summary>
            public const int DigitOverlap = 6;

            /// <summary>COMBO plate source cell.</summary>
            public const int LabelWidth = 250;
            public const int LabelHeight = 60;
            public const int LabelSourceY = 320;

            /// <summary>Largest digit count projected (an int has at most 10 decimal digits).</summary>
            public const int MaxDigits = 10;

            /// <summary>Number slot inside the meter frame (initial target 1020,66,121,94).</summary>
            public static readonly Rectangle NumberSlot = new Rectangle(
                (int)SkillMeter.BackgroundPosition.X + 120,
                (int)SkillMeter.BackgroundPosition.Y + 16,
                121,
                94);

            /// <summary>COMBO label slot under the number slot (initial target 1020,164,121,30).</summary>
            public static readonly Rectangle LabelSlot = new Rectangle(
                NumberSlot.X,
                NumberSlot.Bottom + 4,
                NumberSlot.Width,
                30);

            /// <summary>Native width of the complete three-digit normal run.</summary>
            private const int ReferenceRunWidth = 3 * DigitWidth - 2 * DigitOverlap;

            /// <summary>Reference run fitted to the number slot; its width pins the base scale.</summary>
            public static readonly Rectangle ReferenceRunDestination =
                LayoutGeometry.ComputeAspectFit(NumberSlot, ReferenceRunWidth, DigitHeight);

            /// <summary>Fixed scale shared by one through three digits (348 px → 121 px, ~0.348).</summary>
            public static readonly double DigitScale = ReferenceRunDestination.Width / (double)ReferenceRunWidth;

            /// <summary>COMBO plate fitted to the label slot.</summary>
            public static readonly Rectangle LabelDestination =
                LayoutGeometry.ComputeAspectFit(LabelSlot, LabelWidth, LabelHeight);

            /// <summary>
            /// NX full-size combo (CActPerfCommonCombo.tDrawCombo_Drums at (1245, 60)): digits
            /// run leftward from x=1245 at native size, 114px apart (120x160 cells) or 90px
            /// apart from the alt sheet (96x128, 20px lower) for 4+ digits. The COMBO plate
            /// sits at (1245 - 68 - 250/1.3, 60 + 162). NX's steady bob lowers both by 2px.
            /// </summary>
            public const int NxRightX = 1245;
            public const int NxTop = 60;
            public const int NxAltTopOffset = 20;
            public const int NxLabelX = NxRightX - 68 - 192;
            public const int NxLabelY = NxTop + 162;
            public const int NxBob = 2;
        }

        #endregion

        #region Gauge Display (7_Gauge.png, 7_gauge_bar.png)

        /// <summary>
        /// Life gauge configuration
        /// </summary>
        public static class Gauge
        {
            public static readonly Vector2 FramePosition = new Vector2(294, 626);
            public static readonly Vector2 FillOrigin = new Vector2(314, 635); // FramePos + (20,9)
            public const int FillWidth = 200;
            public const int FillHeight = 31;

            /// <summary>
            /// Hi-Speed badge configuration (position calculated dynamically based on actual gauge width)
            /// </summary>
            public static class HiSpeedBadge
            {
                public static readonly Vector2 BasePosition = new Vector2(294, 634); // Gauge frame origin
                public static readonly Vector2 Offset = new Vector2(-37, 0); // Offset from gauge right edge
                public static readonly Vector2 Size = new Vector2(42, 48);
                public const int CellHeight = 48;

                /// <summary>NX scales the 42x48 cell by (0.762, 0.667) to a 32x32 badge.</summary>
                public static readonly Point DrawSize = new Point(32, 32);

                /// <summary>NX 7_Gauge.png width, used when the frame texture is missing.</summary>
                public const int DefaultFrameWidth = 543;

                /// <summary>
                /// Calculates HiSpeed badge position based on actual gauge frame width
                /// </summary>
                /// <param name="gaugeFrameWidth">Actual width of the gauge frame texture</param>
                /// <returns>Calculated position for the HiSpeed badge</returns>
                public static Vector2 GetPosition(int gaugeFrameWidth)
                {
                    return new Vector2(BasePosition.X + gaugeFrameWidth + Offset.X, BasePosition.Y + Offset.Y);
                }
            }
        }

        #endregion

        #region Song Progress Bar (7_Drum_Progress_bg.png)

        /// <summary>
        /// Song progress bar configuration (right side)
        /// </summary>
        public static class Progress
        {
            public static readonly Rectangle FrameBounds = new Rectangle(853, 0, 60, 540);
            public static readonly Rectangle BarBounds = new Rectangle(855, 15, 20, 540);
            public static readonly Rectangle MarkerBounds = new Rectangle(877, 15, 8, 540);
        }

        #endregion

        #region Skill Panel (7_SkillPanel.png)

        /// <summary>
        /// Skill/Status panel configuration (left side)
        /// </summary>
        public static class SkillPanel
        {
            /// <summary>Panel art bounds (7_SkillPanel.png 257×439 at (22,250)).</summary>
            public static readonly Rectangle PanelBounds = new Rectangle(22, 250, 257, 439);

            public static readonly Vector2 PanelPosition = new Vector2(PanelBounds.X, PanelBounds.Y);

            /// <summary>
            /// Difficulty icon configuration
            /// </summary>
            public static class DifficultyIcon
            {
                public static readonly Rectangle Bounds = new Rectangle(36, 516, 60, 60);
                public static readonly Vector2 CellSize = new Vector2(60, 60);

                /// <summary>Height of the tier label band at the top of the badge cell.</summary>
                public const int TierLabelHeight = 22;

                /// <summary>
                /// Badge draws behind its level digits: explicit 0.1 depth in the
                /// BackToFront batch while the digits draw at 0 (equal-depth order is unstable).
                /// </summary>
                public const float BadgeDepth = 0.1f;
            }

            /// <summary>
            /// Difficulty level number configuration: the level slot lies inside the
            /// difficulty card's lower band, below the 22 px tier label.
            /// </summary>
            public static class LevelNumber
            {
                public static readonly Rectangle Slot = new Rectangle(36, 540, 60, 32);

                public const int DigitWidth = 16;
                public const int DigitHeight = 32;

                /// <summary>Period cell in the existing atlas (5 px) and its advance.</summary>
                public const int PeriodWidth = 5;

                /// <summary>X of the period cell in the level-number atlas.</summary>
                public const int PeriodSourceX = 160;

                /// <summary>Native width of the complete "5.00" run (16+5+16+16).</summary>
                public const int ReferenceWidth = 3 * DigitWidth + PeriodWidth;

                /// <summary>Fallback text origin ('--' or missing sprite) at the slot origin.</summary>
                public static readonly Vector2 FallbackPosition = new Vector2(Slot.X, Slot.Y);
            }

            /// <summary>
            /// Large skill percentage display (達成率 / achievement rate) and MAX badge.
            /// The achievement group is right-aligned in its slot at one constant scale
            /// pinned by the widest supported group, "100.00%".
            /// </summary>
            public static class SkillPercent
            {
                /// <summary>Achievement digits + percent slot.</summary>
                public static readonly Rectangle AchievementSlot = new Rectangle(104, 527, 165, 42);

                /// <summary>MAX badge slot (drawn only when IsMaxSkill).</summary>
                public static readonly Rectangle MaxBadgeSlot = new Rectangle(169, 579, 100, 28);

                public const int DigitWidth = 28;
                public const int DigitHeight = 42;

                /// <summary>Existing native advance per large-rate digit.</summary>
                public const int DigitAdvance = 29;

                /// <summary>Existing native advance for the large-rate period.</summary>
                public const int PeriodAdvance = 12;

                /// <summary>Period glyph cell in the large-rate atlas.</summary>
                public const int PeriodWidth = 10;

                /// <summary>X of the period cell in the large-rate atlas.</summary>
                public const int PeriodSourceX = 280;

                public const int PercentWidth = 28;
                public const int PercentHeight = 32;

                /// <summary>Widest supported group; it pins the one scale used by every value.</summary>
                public const string ReferenceGroup = "100.00%";

                /// <summary>Native group width from the actual advances (185 px), incl. the percent cell.</summary>
                public static readonly int ReferenceWidth = ComputeGroupWidth(ReferenceGroup);

                /// <summary>Reference group fitted to the slot by the shared helper; its width pins the scale.</summary>
                public static readonly Rectangle ReferenceDestination =
                    LayoutGeometry.ComputeAspectFit(AchievementSlot, ReferenceWidth, DigitHeight);

                /// <summary>Constant scale shared by 0.00–100.00% (no digit/percent size jump).</summary>
                public static readonly double Scale = ReferenceDestination.Width / (double)ReferenceWidth;

                /// <summary>Fallback text origin (missing sprites) at the slot origin.</summary>
                public static readonly Vector2 FallbackPosition = new Vector2(AchievementSlot.X, AchievementSlot.Y);

                /// <summary>Native advance consumed by <paramref name="ch"/> (digits, period, percent).</summary>
                public static int GetAdvance(char ch)
                {
                    if (ch == '.') return PeriodAdvance;
                    if (ch == '%') return PercentWidth;
                    return DigitAdvance;
                }

                /// <summary>
                /// Native width of the glyphs present in a formatted run (leading format spaces
                /// ignored). A trailing percent cell is included only when it is present in
                /// <paramref name="text"/>.
                /// </summary>
                public static int ComputeGroupWidth(string text)
                {
                    var width = 0;
                    foreach (var ch in text.TrimStart())
                        width += GetAdvance(ch);
                    return width;
                }

                /// <summary>
                /// Right-aligned destination of the complete run (digits + percent) at the single
                /// <see cref="Scale"/>. The formatted run is measured once here (leading format
                /// padding ignored); callers project glyphs from this rectangle. Inputs that
                /// already end in '%' are not charged for that cell twice.
                /// </summary>
                public static Rectangle GetRunDestination(string text)
                {
                    var nativeWidth = ComputeGroupWidth(text);
                    if (!text.TrimStart().EndsWith("%", StringComparison.Ordinal))
                        nativeWidth += PercentWidth;
                    var width = (int)Math.Round(nativeWidth * Scale);
                    var height = (int)Math.Round(DigitHeight * Scale);
                    return new Rectangle(AchievementSlot.Right - width, AchievementSlot.Bottom - height, width, height);
                }

                /// <summary>Right-aligned percent destination (last glyph of the group) at <see cref="Scale"/>.</summary>
                public static Rectangle GetPercentDestination()
                {
                    var width = (int)Math.Round(PercentWidth * Scale);
                    var height = (int)Math.Round(PercentHeight * Scale);
                    return new Rectangle(AchievementSlot.Right - width, AchievementSlot.Bottom - height, width, height);
                }
            }

            /// <summary>
            /// Game skill value (曲別SKILL) drawn near the bottom of the panel.
            /// NX CActPerfDrumsStatusPanel: t大文字表示(88 + n本体X, 363 + n本体Y) with n本体X=22, n本体Y=250.
            /// </summary>
            public static class GameSkill
            {
                public static readonly Vector2 NumbersPosition = new Vector2(110, 613);
            }

            /// <summary>
            /// Small judgement counts and percentages
            /// </summary>
            public static class JudgementCounts
            {
                public static readonly Vector2 PerfectCountPos = new Vector2(102, 322);
                public static readonly Vector2 GreatCountPos = new Vector2(102, 352);
                public static readonly Vector2 GoodCountPos = new Vector2(102, 382);
                public static readonly Vector2 PoorCountPos = new Vector2(102, 412);
                public static readonly Vector2 MissCountPos = new Vector2(102, 442);
                public static readonly Vector2 MaxComboCountPos = new Vector2(102, 472);

                public static readonly Vector2 PerfectPercentPos = new Vector2(189, 322);
                public static readonly Vector2 GreatPercentPos = new Vector2(189, 352);
                public static readonly Vector2 GoodPercentPos = new Vector2(189, 382);
                public static readonly Vector2 PoorPercentPos = new Vector2(189, 412);
                public static readonly Vector2 MissPercentPos = new Vector2(189, 442);
                public static readonly Vector2 MaxComboPercentPos = new Vector2(189, 472);

                public static readonly Vector2 DigitSize = new Vector2(20, 26);
                public const int MaxDigits = 4;
            }

            /// <summary>
            /// Timing offset displays (Early/Late)
            /// </summary>
            public static class TimingOffsets
            {
                public static readonly Vector2 EarlyPosition = new Vector2(192, 585);
                public static readonly Vector2 LatePosition = new Vector2(267, 585);
                public static readonly Vector2 DigitSize = new Vector2(15, 19);
                public const int MaxDigits = 4;
            }
        }

        #endregion

        #region Skill Meter (right-side vertical gauge — 7_Graph_main.png, 7_Graph_Gauge.png)

        /// <summary>
        /// Right-side vertical skill gauge meter.
        /// Geometry mirrors DTXManiaNX CActPerfSkillMeter drums layout (Code/Stage/07.Performance/CActPerfSkillMeter.cs).
        /// </summary>
        public static class SkillMeter
        {
            /// <summary>Top-left of the gauge frame on screen.</summary>
            public static readonly Vector2 BackgroundPosition = new Vector2(900, 50);

            /// <summary>Source rect in 7_Graph_main.png for the background frame.</summary>
            public static readonly Rectangle BackgroundSourceRect = new Rectangle(2, 2, 251, 584);

            /// <summary>On-screen destination of the background frame (native size at BackgroundPosition).</summary>
            public static readonly Rectangle BackgroundDestination = new Rectangle(
                (int)BackgroundPosition.X,
                (int)BackgroundPosition.Y,
                BackgroundSourceRect.Width,
                BackgroundSourceRect.Height);

            /// <summary>Background depth: behind the gauge fill and combo (0), in front of the 0.2 progress frame.</summary>
            public const float BackgroundDepth = 0.15f;

            /// <summary>
            /// Gauge fill depth: in front of the background, behind the 現在 label
            /// and value (0). Without it the BackToFront batch orders the equal-depth
            /// fill and label arbitrarily, so the label flickered behind the bar.
            /// </summary>
            public const float GaugeDepth = 0.05f;

            /// <summary>Offset of the filling bar relative to BackgroundPosition.</summary>
            public static readonly Vector2 GaugeOffset = new Vector2(45, 0);

            /// <summary>Width of the filling bar in pixels.</summary>
            public const int GaugeWidth = 30;

            /// <summary>Source X/Y of the filling bar in 7_Graph_Gauge.png (height is dynamic).</summary>
            public static readonly Vector2 GaugeSourceXY = new Vector2(2, 2);

            /// <summary>Bar height in pixels when Skill == 100.</summary>
            public const int GaugeMaxHeight = 434;

            /// <summary>Y of the bar bottom (= BackgroundPosition.Y + 477).</summary>
            public const int GaugeBaselineY = 527;

            /// <summary>Numeric label is drawn this many pixels above the bar top.</summary>
            public const int NumberOffsetFromTopOfBar = -10;

            /// <summary>"Current" label sprite source rect in 7_Graph_main.png.</summary>
            public static readonly Rectangle LabelSourceRect = new Rectangle(260, 2, 30, 120);

            /// <summary>Where the "current" label is drawn on screen.</summary>
            public static readonly Vector2 LabelPosition = new Vector2(945, 407);

            /// <summary>
            /// NX's small value numerals in 7_Graph_main.png: "0"-"9" then "." in 8px
            /// cells on the y=162 row, 10px tall (CActPerfSkillMeter.t比較文字表示).
            /// </summary>
            public static readonly Point ValueDigitOrigin = new Point(260, 162);
            public const int ValueDigitCell = 8;
            public const int ValueDigitHeight = 10;
            public const int ValueDotWidth = 2;

            /// <summary>Pen advance after a digit (or a blank) and after the decimal point.</summary>
            public const int ValueDigitAdvance = 7;
            public const int ValueDotAdvance = 2;
        }

        #endregion

        #region Background Configuration

        /// <summary>
        /// Fallback background color when image loading fails
        /// </summary>
        public static readonly Color FallbackBackgroundColor = new Color(0x10, 0x10, 0x10);

        #endregion

        #region Ready Display Constants

        /// <summary>
        /// Ready countdown display settings
        /// </summary>
        public const double ReadyCountdownSeconds = 1.0;

        // Fallback text rendering settings
        public const int ReadyFallbackCharacterWidth = 12;
        public const int ReadyFallbackTextHeight = 20;

        #endregion

        #region BGM Events Constants

        /// <summary>
        /// BGM event timing settings
        /// </summary>
        public const double BGMTimingToleranceMs = 50.0; // 50ms tolerance for BGM triggering

        #endregion

        #region Note Rendering Constants

        /// <summary>
        /// Base drum-note velocity at x1.0, matching NX CChip.ComputeDistanceFromBar.
        /// </summary>
        public const double NoteBaseScrollPixelsPerMs = 37.5 * 286.0 / 60000.0;

        /// <summary>
        /// Time for an x1.0 note to travel from the top of the screen to the judgement line.
        /// </summary>
        public const double NoteDefaultLookAheadMs = JudgelineY / NoteBaseScrollPixelsPerMs;
        public const int NoteDefaultScrollSpeed = 100; // Default scroll speed percentage

        // Scroll-speed indicator (in-game toast shown when player adjusts scroll speed)
        public const float ScrollSpeedIndicatorDurationSeconds = 1.5f;
        public const float ScrollSpeedIndicatorFadeSeconds = 0.3f;
        public const int ScrollSpeedIndicatorX = ScreenWidth / 2; // left edge at horizontal center of the virtual screen
        public const int ScrollSpeedIndicatorY = 40;

        #endregion

        #region Notation Strip (HPA-410)

        /// <summary>
        /// Scrolling notation strip: fixed virtual-space geometry, colors, layer depths and scroll rate.
        /// </summary>
        public static class NotationStrip
        {
            // Strip bounds in 1280x720 virtual space.
            public const int StripLeft = 0;
            public const int StripRight = ScreenWidth;
            public const int StripTop = 290;
            public const int StripBottom = 580;

            // Opaque instrument-key column on the left; it masks moving ink at draw time.
            public const int KeyColumnWidth = 195;
            public const int MovingInkStartX = KeyColumnWidth;

            // Key caps: labels alternate between two columns so the 10px diatonic rows
            // never crowd — space rows in the inner column beside the staff, line rows in
            // the outer column with a leader running to the staff edge.
            public const int KeyCapWidth = 36;
            public const int KeyCapHeight = 16;
            public const int KeyCapInnerRightX = 186;
            public const int KeyCapOuterRightX = 144;
            public const float KeyCapLabelScale = 0.85f;
            public const float KeyCapFillAlpha = 0.16f;
            public const float KeyCapBorderAlpha = 0.6f;

            // Neon frame: accent rules along the strip's top and bottom edges plus the
            // key-column divider, each with a soft wider glow behind the crisp line.
            public const int FrameLineThickness = 2;
            public const int FrameGlowThickness = 6;
            public const float FrameGlowAlpha = 0.18f;

            // Hit marker (fixed vertical line at "now") with a soft accent glow band.
            public const int HitMarkerX = 220;
            public const int HitMarkerWidth = 2;
            public const int HitMarkerGlowWidth = 14;
            public const float HitMarkerGlowAlpha = 0.16f;

            // Staff geometry: 20px per staff space, 10px per diatonic step (E4 = step 0).
            public const int StaffSpace = 20;
            public const int DiatonicStep = 10;
            public const int E4LineY = 510;
            public const int G4LineY = 490;
            public const int B4LineY = 470;
            public const int D5LineY = 450;
            public const int F5LineY = 430;
            public const int StaffTopY = F5LineY;
            public const int StaffBottomY = E4LineY;

            // Primitive thicknesses in px.
            public const float StaffLineThickness = 1f;
            public const float BarlineThickness = 1f;
            public const float StemThickness = 2f;
            public const float BeamThickness = 5f;
            public const float BeamLevelSpacing = 8f;

            /// <summary>
            /// Horizontal scroll rate at speed 100: px per chart ms.
            /// </summary>
            public const double ScrollPixelsPerMs = 0.38;

            // Native font sizes (Bravura bake pinned at 60pt ~ 20px/staff-space in Task 0).
            public const float BravuraFontSizePt = 60f;
            public const float LabelFontSize = 14f;

            // Colors come from SkinPalette (theme-resolved); only alphas live here.
            public const float StaffLineAlpha = 0.75f;

            // Layer depths (BackToFront, larger = farther). The strip background sits at
            // 0.90 so it occludes the HPA-11 chart video (0.95f, same BackToFront batch;
            // equal depths have unstable order) while staying behind the 0.80f staff.
            public const float DepthBackground = 0.90f;
            public const float DepthStaffAndBarlines = 0.80f;
            public const float DepthHitMarkerGlow = 0.73f;
            public const float DepthHitMarker = 0.72f;
            public const float DepthBeamsAndStems = 0.65f;
            public const float DepthGlyphs = 0.55f;
            public const float DepthKeyMask = 0.40f;
            // Frame rules, key caps and leaders sit on the mask; the Tab HUD key flash
            // (0.35) lands between the cap fill and its border so the label stays on top.
            public const float DepthFrame = 0.39f;
            public const float DepthKeyCap = 0.38f;
            public const float DepthKeyCapBorder = 0.33f;
            public const float DepthLabels = 0.30f;
        }

        #endregion

        #region Tab-mode HUD (HPA-509)

        /// <summary>
        /// Tab-mode HUD layout (HPA-509). All Tab-specific bounds, font sizes and depths
        /// live here; colors come from the theme-resolved SkinPalette. The look follows
        /// the CX Neon skin: chamfered translucent navy panels with accent rules, Orbitron
        /// display type, ShareTechMono telemetry, captions in small accent pills.
        /// Bounds are 1280×720 starting regions — legibility targets, not pixel-perfect
        /// assertions for dynamic font metrics.
        /// </summary>
        public static class TabHud
        {
            // Panels: chamfer size (px cut at each corner) and border/glow strength.
            public const int PanelChamfer = 8;
            public const float PanelBorderAlpha = 0.45f;
            public const int PanelPaddingX = 16;
            // On-screen corner size for skin panel art (TabModeArt.Panel nine-slice).
            public const int PanelArtCorner = 32;

            // Caption pills (SCORE / LIFE / COMBO): small accent-outlined tags.
            public const int CaptionPadX = 8;
            public const int CaptionHeight = 22;
            public const int CaptionChamfer = 4;

            // Header: title/artist panel on the left, SCORE panel on the right.
            public const int HeaderLeft = 16;
            public const int HeaderRight = 1264;
            public const int HeaderTop = 12;
            public const int HeaderBottom = 82;
            // The SCORE panel fits its caption pill, ScoreCaptionGap and seven of the
            // widest 32pt Orbitron digits (~251 px) inside its padding.
            public const int TitlePanelRight = 840;
            public const int ScorePanelLeft = 860;
            // Title/artist rows are placed by their line centers (not tops) so the
            // Orbitron and the taller-celled CJK serif both sit inside the panel.
            public const int HeaderTitleCenterY = HeaderTop + 26;
            public const int HeaderArtistCenterY = HeaderTop + 54;
            public const int ScoreCaptionGap = 12;
            public const int ScoreDigits = 7;

            // Chart position panel (HPA-773): compact effective-BPM/measure readout
            // in the unused upper-right band, aligned with the SCORE panel column.
            // BPM and MEASURE rows anchor to the panel top; the speed subline's slot
            // is reserved by anchoring it to the panel bottom, so rows never shift
            // between unity (absent subline) and non-unity (drawn) speeds.
            public const int PositionPanelLeft = ScorePanelLeft;
            public const int PositionPanelRight = HeaderRight;
            public const int PositionPanelTop = 96;
            public const int PositionPanelBottom = 196;
            public const int PositionPanelInsetY = 8;
            public const int PositionRowGap = 4;

            // Hit feedback: combo + COMBO caption above the fixed strip hit marker, then
            // the newest-wins judgement popup with its per-hit fast/slow line above it.
            // The rising word (and the line riding above it) never reaches the caption.
            public const int HitFeedbackCenterX = NotationStrip.HitMarkerX;
            public const int HitFeedbackTop = 90;
            public const int HitFeedbackBottom = 250;
            public const int ComboCaptionGap = 0;

            // Judgement popup slot: fixed word position that rises PopupRiseDistance
            // over its lifetime — shorter than the Lanes 30px so the word and the
            // fast/slow line riding above it can never reach the combo band. The
            // fast/slow line rides PopupTimingGap above the word's current position.
            public const int PopupWordTop = 218;
            public const int PopupTimingGap = 2;
            public const float PopupRiseDistance = 12f;

            // LIFE: caption pill right-aligned in the key column beside a segmented
            // gauge running from the key-column edge to the right playfield edge.
            public const int LifeLabelRight = NotationStrip.KeyCapInnerRightX;
            public const int LifeLeft = NotationStrip.KeyColumnWidth;
            public const int LifeRight = 1264;
            public const int LifeTop = 258;
            public const int LifeBottom = 282;
            public const int LifeSegmentCount = 48;
            public const int LifeSegmentGap = 3;
            public const int LifeInset = 4;
            public const float LifeUnlitAlpha = 0.14f;

            // Progress: elapsed/total on the left + thin horizontal fill, directly
            // below the strip. The fill starts at a fixed x so its left edge never
            // shifts with the proportional-width time text, which is right-aligned
            // just left of it (HPA-509 review).
            public const int ProgressLeft = NotationStrip.KeyColumnWidth;
            public const int ProgressBarLeft = 310;
            public const int ProgressRight = 1264;
            public const int ProgressTop = 588;
            public const int ProgressBottom = 614;
            public const int ProgressBarGap = 12;
            public const int ProgressBarHeight = 6;
            public const float ProgressTrackAlpha = 0.35f;

            // Stats row: one panel along the bottom split into judgement/skill tiles.
            public const int StatsLeft = 16;
            public const int StatsRight = 1264;
            public const int StatsTop = 624;
            public const int StatsBottom = 708;
            public const int StatsLabelInsetY = 14;
            public const int StatsValueGap = 4;
            public const int StatsTileGap = 8;
            public const int StatsTilePadX = 10;
            public const int StatsDividerInsetY = 14;
            public const float StatsDividerAlpha = 0.35f;

            // Font families/sizes. Latin text uses the skin's Orbitron display face and
            // ShareTechMono telemetry face (stat labels too: Orbitron's wide caps overflow
            // a 1/9-width tile); title/artist fall back to the CJK-capable NotoSerifJP
            // when they hold non-ASCII text. Sizes are baked SpriteFont point sizes.
            public const string DisplayFontFamily = "Orbitron";
            public const string MonoFontFamily = "ShareTechMono";
            public const string SerifFontFamily = "NotoSerifJP";
            public const int ComboFontSizePt = 40;
            public const int ScoreFontSizePt = 32;
            public const int TitleFontSizePt = 24;
            public const int ValueFontSizePt = 18;
            public const int CaptionFontSizePt = 14;
            public const int MonoFontSizePt = 14;
            public const int SerifTitleFontSizePt = 24;
            public const int SerifSmallFontSizePt = 14;

            // Big-number glow: accent copies offset by GlowOffset in four directions.
            public const float GlowOffset = 1.5f;
            public const float GlowAlpha = 0.35f;

            // Key flashes draw in the base BackToFront batch between the key-cap fill
            // (0.38) and its border (0.33), so a lit cap keeps its outline and label.
            public const float DepthKeyFlash = 0.35f;
            public const float KeyFlashAlpha = 0.85f;

            // UI-pass draw depths (BackToFront, larger = farther). The Tab HUD shares
            // that batch with the strip's hundreds of glyphs and MonoGame's sort is
            // unstable on equal depths, so every Tab draw names an explicit plane:
            // panel fill behind its border, bar back behind fill (same planes as the
            // legacy gauge 0.19/0.18), each text shadow just behind its text.
            public const float DepthPanel = 0.215f;
            public const float DepthPanelBorder = 0.205f;
            public const float DepthBarBack = 0.19f;
            public const float DepthBarFill = 0.18f;
            public const float DepthTextShadow = 0.17f;
            public const float DepthText = 0.16f;
        }

        #endregion

        #region Tab-mode hit effects (HPA-724)

        /// <summary>
        /// Tab-mode judgement hit-effect layout (HPA-724): nominal destinations,
        /// scale curves and timings for the burst/star/cap/puff layers, the
        /// 100-combo gold ring, and the per-judgement burst scale factors.
        /// ALL TIMES ARE SECONDS: the playfield Update passes seconds while the
        /// design table is ms, so this is the single ms→s conversion point —
        /// consumers interpolate directly, never converting per frame.
        /// Every value comes from the HPA-724 design animation table on the
        /// 1280×720 virtual canvas.
        /// Linear interpolation between the named
        /// points, progress clamped, drawing stops at elapsed >= duration.
        /// Strip effects start at alpha 1, hold through their scale-1 time, then
        /// project alpha linearly to 0 at expiry. The additive batch's
        /// tint-times-alpha plus SourceAlpha pipeline makes rendered strip
        /// brightness follow the Nx alpha² convention; the alpha-blended ring
        /// fades linearly from 1 at spawn to 0 at expiry. Destinations describe
        /// the whole PNG canvas at scale 1 including transparent margins (ink
        /// is never cropped or aspect-stretched). Cap centers derive from the existing strip
        /// constants (NotationStrip.HitMarkerX with StripTop/StripBottom).
        /// </summary>
        public static class TabHitEffects
        {
            // Nominal whole-PNG destination at scale 1 (px).
            public const float BurstSize = 100f;
            public const float StarSize = 144f;
            public const float CapWidth = 128f;
            public const float CapHeight = 32f;
            public const float PuffSize = 96f;
            public const float ComboRingSize = 150f;

            // Projected alpha ramp shared by every layer: the four strip layers
            // hold StartAlpha through their scale-1 time then lerp linearly to
            // EndAlpha at their duration (rendered additive brightness follows
            // the Nx alpha² convention); the combo ring lerps StartAlpha to
            // EndAlpha from spawn to expiry.
            public const float StartAlpha = 1f;
            public const float EndAlpha = 0f;

            // Strip-layer curves: start scale at spawn, scale 1 at the named
            // time, end scale / expiry (alpha holds StartAlpha through the
            // scale-1 time, then lerps linearly to EndAlpha at the duration).
            public const float BurstStartScale = 0.35f;
            public const float BurstScaleOneTimeSeconds = 0.06f;
            public const float BurstEndScale = 1.3f;
            public const float BurstDurationSeconds = 0.25f;

            public const float StarStartScale = 0.35f;
            public const float StarScaleOneTimeSeconds = 0.06f;
            public const float StarEndScale = 1.15f;
            public const float StarDurationSeconds = 0.28f;

            public const float CapStartScale = 0.7f;
            public const float CapScaleOneTimeSeconds = 0.04f;
            public const float CapEndScale = 1.15f;
            public const float CapDurationSeconds = 0.16f;

            public const float PuffStartScale = 0.6f;
            public const float PuffScaleOneTimeSeconds = 0.08f;
            public const float PuffEndScale = 1.2f;
            public const float PuffDurationSeconds = 0.32f;
            // Miss smoke drifts straight down this far over its lifetime.
            public const float PuffDriftDistance = 8f;

            // Combo ring: linear expansion from start to end scale over the
            // duration (no separate peak phase), alpha lerping StartAlpha to
            // EndAlpha from spawn to expiry.
            public const float ComboRingStartScale = 0.35f;
            public const float ComboRingEndScale = 1.3f;
            public const float ComboRingDurationSeconds = 0.5f;
            // Drawn behind the combo glow/text, in front of the panel/bar
            // planes, in the UI AlphaBlend batch (BackToFront, larger = farther;
            // between TabHud.DepthBarFill 0.18 and DepthTextShadow 0.17).
            public const float DepthComboRing = 0.175f;

            // Per-judgement burst scale multipliers applied to the burst curve
            // only (never the star/cap curves): Perfect/Great/Good/Poor.
            public const float PerfectBurstScaleFactor = 1.00f;
            public const float GreatBurstScaleFactor = 0.85f;
            public const float GoodBurstScaleFactor = 0.70f;
            public const float PoorBurstScaleFactor = 0.55f;
        }

        #endregion

        #region Performance Component Constants

        /// <summary>
        /// Animation timing constants
        /// </summary>
        public static class Animation
        {
            public const double StandardFrameDuration = 1.0 / 60.0; // 60 fps
            public const float FlashDecayRate = 8.0f;
            public const float SpringAnimationForce = 8.0f;
            public const float TargetScaleLerpRate = 5.0f;
            public const float ScaleDamping = 0.2f;
        }

        /// <summary>
        /// Visual effects constants
        /// </summary>
        public static class Effects
        {
            public const int FrameWidth = 8;
            public const int FrameHeight = 32;
            public const float DefaultAlpha = 0.3f;
            public const float ComboHitScale = 1.5f;
            public const float FlashCleanupThreshold = 0.01f;
        }

        /// <summary>
        /// Typography constants
        /// </summary>
        public static class Typography
        {
            public const int ComboFontSize = 48;
            public const int ComboLabelFontSize = 20;
            public const int ScoreFontSize = 32;
            public const int JudgementFontSize = 20;
        }

        /// <summary>
        /// Visual styling constants
        /// </summary>
        public static class Visual
        {
            public static readonly Color StandardShadowColor = new Color(0, 0, 0, 128);
            public static readonly Vector2 StandardShadowOffset = new Vector2(2, 2);
            public const int StandardFrameThickness = 2;
        }

        /// <summary>
        /// Timing constants
        /// </summary>
        public static class Timing
        {
            public const double BaseLookAheadMs = 1500.0;
            public const double BufferTimeMs = 200.0;
            public const float JudgementTextFadeDuration = 0.6f;
            public const float JudgementTextRiseDistance = 30f;
            public const int JudgementTextYOffset = 50;
        }

        /// <summary>
        /// Note constants
        /// </summary>
        public static class Notes
        {
            public static readonly Vector2 DefaultSize = new Vector2(32, 16);
            public const int DropGracePeriod = 20;
        }

        /// <summary>
        /// Combo display constants
        /// </summary>
        public static class ComboDisplay
        {
            public static readonly Color ShadowColor = new Color(0, 0, 0, 128);
            public static readonly Vector2 ShadowOffset = new Vector2(2, 2);
        }

        /// <summary>
        /// Gauge display constants
        /// </summary>
        public static class GaugeDisplay
        {
            public static readonly Color BackgroundColor = new Color(0, 0, 0, 128);
            public const float DefaultValue = 0.5f;
            public const float HighLifeThreshold = 0.8f;
            public const float MediumLifeThreshold = 0.5f;
            public const float LowLifeThreshold = 0.2f;
        }

        /// <summary>
        /// Gauge system constants
        /// </summary>
        public static class GaugeSettings
        {
            public const float FailureThreshold = 2.0f;
            public const float StartingLife = 50.0f;
            public const float DangerThreshold = 20.0f;

            public static class LifeAdjustment
            {
                public const float Perfect = 2.0f;
                public const float Great = 1.5f;
                public const float Good = 1.0f;
                public const float Poor = -1.5f;
                public const float Miss = -3.0f;
            }
        }

        /// <summary>
        /// Judgement line constants
        /// </summary>
        public static class JudgementLine
        {
            public const int DefaultThickness = HitBar.Height;
        }

        /// <summary>
        /// Score display constants
        /// </summary>
        public static class ScoreDisplay
        {
            public static readonly Vector2 ShadowOffset = new Vector2(2, 2);
            public const int MaxScore = 9999999;
        }

        /// <summary>
        /// Pooled effects constants
        /// </summary>
        public static class PooledEffects
        {
            public const int InitialPoolSize = 100;
            public const int MaxPoolSize = 500;
        }

        #endregion

        #region DTXManiaNX Performance Assets Layout

        /// <summary>
        /// Background configuration - fullscreen
        /// </summary>
        public static class Background
        {
            public static readonly Rectangle Bounds = new Rectangle(0, 0, ScreenWidth, ScreenHeight);
        }

        /// <summary>
        /// Stage Failed overlay
        /// </summary>
        public static class StageFailed
        {
            public static readonly Rectangle Bounds = new Rectangle(0, 0, ScreenWidth, ScreenHeight);
        }

        /// <summary>
        /// Full Combo overlay
        /// </summary>
        public static class FullCombo
        {
            // Centered on the virtual screen: (ScreenWidth-w)/2, (ScreenHeight-h)/2
            public static Vector2 GetCenteredPosition(int textureWidth, int textureHeight)
            {
                return new Vector2((ScreenWidth - textureWidth) / 2, (ScreenHeight - textureHeight) / 2);
            }
        }

        /// <summary>
        /// Danger tint overlay (tiling)
        /// </summary>
        public static class Danger
        {
            public static readonly Vector2 TileSize = new Vector2(32, 64); // estimated tile size
        }

        /// <summary>
        /// Lane strips configuration based on 7_Paret.png sprite sheet
        /// </summary>
        public static class LaneStrips
        {
            public static readonly Rectangle[] SourceRects = new Rectangle[]
            {
                // All 10 lanes from 7_Paret.png texture in sequential order:
                new Rectangle(0, 0, 72, 720),    // Lane 0: LC -> Src: (0,0,72,720)
                new Rectangle(72, 0, 49, 720),   // Lane 1: HH -> Src: (72,0,49,720)
                new Rectangle(121, 0, 51, 720),  // Lane 2: Missing lane -> Src: (121,0,51,720)
                new Rectangle(172, 0, 57, 720),  // Lane 3: SD -> Src: (172,0,57,720)  
                new Rectangle(229, 0, 49, 720),  // Lane 4: HT -> Src: (229,0,49,720)
                new Rectangle(278, 0, 69, 720),  // Lane 5: LP -> Src: (278,0,69,720)
                new Rectangle(347, 0, 49, 720),  // Lane 6: LT -> Src: (347,0,49,720)
                new Rectangle(396, 0, 54, 720),  // Lane 7: FT -> Src: (396,0,54,720)
                new Rectangle(450, 0, 70, 720),  // Lane 8: RC -> Src: (450,0,70,720) 
                new Rectangle(520, 0, 38, 720),  // Lane 9: RD -> Src: (520,0,38,720)
            };

            public static Rectangle GetDestinationRect(int laneIndex)
            {
                return new Rectangle(LaneLeftX[laneIndex], 0, LaneWidths[laneIndex], LaneHeight);
            }
        }

        /// <summary>
        /// Lane covers configuration based on 7_lanes_Cover_cls.png
        /// </summary>
        public static class LaneCovers
        {
            // Example cover source rectangles (adjust based on actual sprite sheet)
            public static readonly Rectangle[] CoverSourceRects = new Rectangle[]
            {
                new Rectangle(0, 0, 70, 720),    // LC cover
                new Rectangle(70, 0, 47, 720),   // HH cover
                new Rectangle(117, 0, 54, 720),  // SD cover
                new Rectangle(124, 0, 54, 720),  // BD cover - position varies by layout
                new Rectangle(71, 0, 47, 720),   // HT cover
                new Rectangle(71, 0, 47, 720),   // LT cover
                new Rectangle(71, 0, 52, 720),   // FT cover
                new Rectangle(178, 0, 68, 720),  // RC cover
                new Rectangle(178, 0, 38, 720)   // RD cover
            };
        }

        /// <summary>
        /// Shutter animation configuration
        /// </summary>
        public static class Shutter
        {
            public static readonly Vector2 StartPosition = new Vector2(295, 0); // aligned with lane area left
        }

        /// <summary>
        /// Hit-bar configuration
        /// </summary>
        public static class HitBar
        {
            // Width = Progress.FrameBounds.X - Position.X = 853 - 295 = 558 (matches bundled 7_Paret.png width).
            public const int Width = 558;
            public const int Height = 6;
            public const int SourceWidth = 8;
            public static readonly Vector2 Position = new Vector2(295, JudgelineY);
            public static readonly Rectangle Bounds = new Rectangle((int)Position.X, (int)Position.Y, Width, Height);

            public static Rectangle GetSourceRect(int textureWidth, int textureHeight)
            {
                return new Rectangle(
                    0,
                    0,
                    Math.Min(textureWidth, SourceWidth),
                    Math.Min(textureHeight, Height));
            }
        }

        /// <summary>
        /// Gameplay measure-line configuration.
        /// </summary>
        public static class MeasureLine
        {
            public const int Height = 2;
            public const float Depth = 0.78f;
            public static readonly Color Color = new Color(169, 169, 169);

            /// <summary>NX's beat line: one darker pixel between two measure lines.</summary>
            public static readonly Color BeatColor = new Color(96, 95, 98);

            public static Rectangle GetDestinationRect(double centerY)
            {
                var top = (int)Math.Floor(centerY - (Height / 2.0));
                return new Rectangle(
                    HitBar.Bounds.X,
                    top,
                    HitBar.Bounds.Width,
                    Height);
            }

            public static Rectangle GetBeatDestinationRect(double centerY) =>
                new(HitBar.Bounds.X, (int)Math.Floor(centerY), HitBar.Bounds.Width, 1);
        }

        /// <summary>
        /// NX drum pad row destinations for the 4x3 7_pads.png sprite sheet.
        /// </summary>
        public static class DrumPads
        {
            public const int CellSize = 96;
            public const int RowY = 570;

            public static readonly Rectangle[] DestinationRects = new Rectangle[]
            {
                new Rectangle(263, RowY, CellSize, CellSize), // LC
                new Rectangle(336, RowY, CellSize, CellSize), // HH
                new Rectangle(396, RowY, CellSize, CellSize), // LP
                new Rectangle(446, RowY, CellSize, CellSize), // SN
                new Rectangle(510, RowY, CellSize, CellSize), // HT
                new Rectangle(565, RowY, CellSize, CellSize), // BD
                new Rectangle(622, RowY, CellSize, CellSize), // LT
                new Rectangle(672, RowY, CellSize, CellSize), // FT
                new Rectangle(735, RowY, CellSize, CellSize), // CY
                new Rectangle(791, RowY, CellSize, CellSize), // RD
            };

            /// <summary>
            /// Maps a lane index to sprite sheet position (column, row)
            /// Based on 4×3 pad texture layout: 4 columns, 3 rows
            /// Sprite sheet layout (left to right, top to bottom):
            ///   Row 0: LC, HH, CY, RD
            ///   Row 1: SN, HT, LT, FT
            ///   Row 2: BD, LP, (unused), (unused)
            /// </summary>
            /// <param name="laneIndex">Lane index (0-based)</param>
            /// <returns>Tuple of (columnIndex, rowIndex), or (-1, -1) if no mapping</returns>
            internal static (int columnIndex, int rowIndex) GetSpritePositionForLane(int laneIndex)
            {
                // DTXManiaCX 10-lane mapping: LC, HH, LP, SN, HT, BD, LT, FT, CY, RD
                // Map to 4×3 sprite sheet based on actual texture layout
                return laneIndex switch
                {
                    0 => (0, 0), // LC (Left Crash) -> Row 0, Col 0
                    1 => (1, 0), // HH (Hi-Hat) -> Row 0, Col 1
                    2 => (1, 2), // LP (Left Pedal) -> Row 2, Col 1
                    3 => (0, 1), // SN (Snare) -> Row 1, Col 0
                    4 => (1, 1), // HT (High Tom) -> Row 1, Col 1
                    5 => (0, 2), // BD (Bass Drum) -> Row 2, Col 0
                    6 => (2, 1), // LT (Low Tom) -> Row 1, Col 2
                    7 => (3, 1), // FT (Floor Tom) -> Row 1, Col 3
                    8 => (2, 0), // CY (Right Cymbal) -> Row 0, Col 2
                    9 => (3, 0), // RD (Ride) -> Row 0, Col 3
                    _ => (-1, -1) // Invalid lane
                };
            }

            public static Rectangle GetDestinationRect(int laneIndex)
            {
                if (laneIndex < 0 || laneIndex >= DestinationRects.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(laneIndex),
                        $"Lane index must be between 0 and {DestinationRects.Length - 1}.");
                }

                return DestinationRects[laneIndex];
            }
        }

        /// <summary>
        /// Drum notes configuration based on 7_chips_drums.png
        /// </summary>
        public static class DrumNotes
        {
            // Sprite sheet with one cell per pad type
        }

        /// <summary>
        /// Hit spark effects - colored per pad
        /// </summary>
        public static class HitSparks
        {
            public static Vector2 GetSparkPosition(int laneIndex)
            {
                return new Vector2(LaneCenterX[laneIndex], JudgelineY);
            }
        }

        /// <summary>
        /// NX-style note collision effect constants for bundled System skin assets.
        /// </summary>
        public static class NxAttackEffectAssets
        {
            public const int PrimarySparkCounterEndValue = 70;
            public const int PrimarySparkFrameCount = PrimarySparkCounterEndValue + 1;
            public const double PrimarySparkFrameDurationSeconds = 0.003;
            public const float PrimarySparkTravelPixels = 0.8f;
            // Divisor for the scale curve counter, matching NX CActPerfDrumsChipFireD.cs:669
            // (nCurrentValue / 50.0). The counter end value (70) and this divisor (50) are
            // independent hardcoded constants in the original NX source.
            public const int PrimarySparkScaleDivisor = 50;
            public static readonly Vector2 PrimarySparkDrawSize = new Vector2(128, 128);
            public static readonly Vector2 StarDrawSize = new Vector2(32, 32);
            public static readonly Vector2 WaveDrawSize = new Vector2(64, 64);
            public const int StarParticleCount = 16;
            public const int ChipFragmentCount = 2;
            public const int WaveParticleCount = 2;
            /// <summary>
            /// Number of primary sparks spawned per lane per hit (NX spawns a perpendicular pair).
            /// </summary>
            public const int PrimarySparkPairCount = 2;
            /// <summary>
            /// Delay between successive wave particles, in seconds.
            /// </summary>
            public const double WaveStaggerSeconds = 0.04;
            public const double StarLifetimeSeconds = 0.34;
            public const double ChipFragmentLifetimeSeconds = 0.44;
            public const double WaveLifetimeSeconds = 0.42;

            /// <summary>
            /// Where NX centres each lane's effect (nレーンの中央X座標 + 320, lane type A with RC
            /// then RD), up to 6px beside <see cref="LaneCenterX"/>: LC, HH, LP, SN, HT, BD, LT,
            /// FT, CY, RD.
            /// </summary>
            public static readonly int[] NxSparkX = { 327, 391, 444, 496, 550, 613, 669, 718, 784, 834 };

            // NX centres the spark, the stars and the chip pieces at these heights from the
            // judgement line's top.
            public const int NxSparkOffsetY = 4;
            public const int NxStarOffsetY = -6;
            public const int NxChipPieceOffsetY = 3;

            /// <summary>Where NX starts the left and right chip piece of each lane, from the effect's centre.</summary>
            public static readonly (int Left, int Right)[] NxChipPieceOffsetX =
            {
                (6, 6), (8, -12), (0, -10), (6, -4), (-2, -12), (2, 2), (-2, -12), (-2, -12), (2, 2), (0, -10)
            };
        }

        /// <summary>
        /// Lane flush effects configuration
        /// </summary>
        public static class LaneFlush
        {
            // Frame size for animation
            public static readonly Vector2 FrameSize = new Vector2(42, 128);
            public const int FrameAdvance = 42; // pixels per frame
            public const string FlushReverseAssetPathSuffix = " reverse.png";
        }

        /// <summary>
        /// Wailing and bonus effects
        /// </summary>
        public static class WailingBonus
        {
            // Asset paths are handled by TexturePath constants
        }

        #endregion

        #region Legacy Asset Layouts (for backwards compatibility)

        public static class HitTimingFeedback
        {
            public const int GlyphWidth = 15;
            public const int GlyphHeight = 19;
            public const int ColumnsPerBank = 4;
            public const int SlotsPerBank = 12;
            public const int RowsPerBank = (SlotsPerBank + ColumnsPerBank - 1) / ColumnsPerBank;
            public const int DigitSlotStart = 0;
            public const int DigitSlotEnd = 9;
            public const int MinusSlot = 11;

            public static readonly Point FastBankOrigin = new Point(0, 0);
            public static readonly Point SlowBankOrigin = new Point(64, 64);
            public static readonly int RequiredTextureWidth =
                SlowBankOrigin.X + ColumnsPerBank * GlyphWidth;
            public static readonly int RequiredTextureHeight =
                SlowBankOrigin.Y + RowsPerBank * GlyphHeight;
            public static readonly double TotalDurationSeconds = SpriteJudgementTextAssets.TotalDurationSeconds;

            public readonly record struct DeltaProjection(
                int RoundedMilliseconds,
                string Text,
                bool IsSlow,
                IReadOnlyList<int> GlyphSlots);

            public static DeltaProjection ProjectDelta(double deltaMs)
            {
                var rounded = (int)Math.Round(deltaMs, MidpointRounding.AwayFromZero);
                var text = rounded.ToString(CultureInfo.InvariantCulture);
                var glyphSlots = new int[text.Length];

                for (var i = 0; i < text.Length; i++)
                {
                    glyphSlots[i] = text[i] == '-'
                        ? MinusSlot
                        : text[i] - '0';
                }

                return new DeltaProjection(rounded, text, rounded > 0, glyphSlots);
            }

            public static Rectangle GetSourceRectangle(int slot, bool slowBank)
            {
                if (slot < 0 || slot >= SlotsPerBank)
                    throw new ArgumentOutOfRangeException(nameof(slot));

                var bankOrigin = slowBank ? SlowBankOrigin : FastBankOrigin;
                var sourceX = bankOrigin.X + (slot % ColumnsPerBank) * GlyphWidth;
                var sourceY = bankOrigin.Y + (slot / ColumnsPerBank) * GlyphHeight;
                return new Rectangle(sourceX, sourceY, GlyphWidth, GlyphHeight);
            }
        }

        public static class SpriteJudgementTextAssets
        {
            public const double PopDurationSeconds = 0.12;
            public const double TotalDurationSeconds = 0.45;
            public const float InitialScale = 1.25f;
            public const float SettledScale = 1.0f;
            /// <summary>
            /// NX judge text center Y (CActPerfDrumsJudgementString, position A,
            /// non-reverse): 348 + row * 32, where each lane sits on its own row
            /// so neighbouring lanes' text does not overlap.
            /// </summary>
            public const int NxTextBaseCenterY = 348;
            public const int NxTextRowHeight = 32;

            /// <summary>Half of NX's 43px judge text cell, which the lag run hangs from.</summary>
            public const int NxTextHalfHeight = 21;

            /// <summary>
            /// NX n文字の縦表示位置 rows in CX lane order: LC, HH, LP, SN, HT, BD, LT, FT, CY, RD.
            /// </summary>
            public static readonly int[] NxTextRows = { -1, 1, 2, 1, 0, 2, 0, 1, -1, 1 };

            public static int GetLaneTextCenterY(int laneIndex)
            {
                if (laneIndex < 0 || laneIndex >= NxTextRows.Length)
                    throw new ArgumentOutOfRangeException(nameof(laneIndex));

                return NxTextBaseCenterY + NxTextRows[laneIndex] * NxTextRowHeight;
            }

            public static readonly Rectangle PerfectSource = new Rectangle(3, 6, 82, 22);
            public static readonly Rectangle GreatSource = new Rectangle(95, 6, 75, 22);
            public static readonly Rectangle GoodSource = new Rectangle(4, 44, 80, 22);
            public static readonly Rectangle PoorSource = new Rectangle(114, 44, 38, 22);
            public static readonly Rectangle MissSource = new Rectangle(17, 82, 52, 22);
            public static readonly Rectangle YellowAccentBar = new Rectangle(17, 111, 176, 18);
            public static readonly Rectangle GreenAccentBar = new Rectangle(17, 131, 176, 18);
            public static readonly Rectangle BlueAccentBar = new Rectangle(18, 151, 176, 18);
            public static readonly int RequiredTextureWidth = MaxRight(
                PerfectSource,
                GreatSource,
                GoodSource,
                PoorSource,
                MissSource,
                YellowAccentBar,
                GreenAccentBar,
                BlueAccentBar);

            public static readonly int RequiredTextureHeight = MaxBottom(
                PerfectSource,
                GreatSource,
                GoodSource,
                PoorSource,
                MissSource,
                YellowAccentBar,
                GreenAccentBar,
                BlueAccentBar);

            public static Rectangle GetJudgementSource(JudgementType judgementType)
            {
                return judgementType switch
                {
                    JudgementType.Perfect => PerfectSource,
                    JudgementType.Great => GreatSource,
                    JudgementType.Good => GoodSource,
                    JudgementType.Poor => PoorSource,
                    JudgementType.Miss => MissSource,
                    _ => throw new ArgumentOutOfRangeException(nameof(judgementType), judgementType, "Unknown judgement type.")
                };
            }

            public static Vector2 GetLaneTextPosition(int laneIndex, Rectangle source)
            {
                var x = GetLaneX(laneIndex) - source.Width / 2f;
                var y = GetLaneTextCenterY(laneIndex) - source.Height / 2f;
                return new Vector2(x, y);
            }

            // NX's frame sheet: one column per judgement, one row per animation frame
            // (CActPerfDrumsJudgementString with JudgeAnimeType 1 and its default sizes).
            public const int FrameWidth = 250;
            public const int FrameHeight = 170;
            public const int FrameCount = 24;
            public const double FrameSeconds = 0.014;
            public const int FrameSheetWidth = FrameWidth * 6;
            public const int FrameSheetHeight = FrameHeight * FrameCount;

            public static Rectangle GetFrameSource(JudgementType judgementType, int frame)
            {
                int column = judgementType switch
                {
                    JudgementType.Perfect => 0,
                    JudgementType.Great => 1,
                    JudgementType.Good => 2,
                    JudgementType.Poor => 3,
                    JudgementType.Miss => 4,
                    _ => throw new ArgumentOutOfRangeException(nameof(judgementType), judgementType, "Unknown judgement type.")
                };
                return new Rectangle(column * FrameWidth, frame * FrameHeight, FrameWidth, FrameHeight);
            }

            /// <summary>
            /// Where NX centers each lane's word (stレーンサイズ x + w / 2, lane type A), in CX lane order.
            /// A few pixels off the CX lane centers, and further right on the ride.
            /// </summary>
            private static readonly int[] NxTextCenterX = { 330, 390, 442, 497, 551, 612, 668, 717, 780, 855 };

            /// <summary>Top left of a frame, which NX hangs 122 px left of and 87 px above the word's spot.</summary>
            public static Vector2 GetFramePosition(int laneIndex)
            {
                int centerY = GetLaneTextCenterY(laneIndex);
                return new Vector2(NxTextCenterX[laneIndex] - 122, centerY - 87);
            }

            private static int MaxRight(params Rectangle[] rectangles)
            {
                return rectangles.Max(r => r.Right);
            }

            private static int MaxBottom(params Rectangle[] rectangles)
            {
                return rectangles.Max(r => r.Bottom);
            }
        }

        #endregion

        #region Utility Extensions

        /// <summary>
        /// Extension method to convert Vector2 to Rectangle with zero size
        /// </summary>
        public static Rectangle ToRectangle(this Vector2 position)
        {
            return new Rectangle((int)position.X, (int)position.Y, 0, 0);
        }

        /// <summary>
        /// Extension method to convert Vector2 to Rectangle with specified size
        /// </summary>
        public static Rectangle ToRectangle(this Vector2 position, Vector2 size)
        {
            return new Rectangle((int)position.X, (int)position.Y, (int)size.X, (int)size.Y);
        }

        #endregion
    }
}
