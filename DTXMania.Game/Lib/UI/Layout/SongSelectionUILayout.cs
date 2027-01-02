using System;
using System.Linq;
using DTXMania.Game.Lib.Config;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// Centralized layout configuration for Song Selection UI components
    /// Contains all positioning and sizing constants for DTXManiaNX-authentic layout
    /// </summary>
    public static class SongSelectionUILayout
    {
        #region Status Panel Layout

        /// <summary>
        /// Status Panel main position and size (DTXManiaNX authentic: X:130, Y:350, W:561, H:342)
        /// </summary>
        public static class StatusPanel
        {
            public const int X = 130; // Restored original DTXManiaNX authentic position
            public const int Y = 350; // Restored original DTXManiaNX authentic position
            public const int Width = 561;
            public const int Height = 342;

            public static Vector2 Position => new Vector2(X, Y);
            public static Vector2 Size => new Vector2(Width, Height);
            public static Rectangle Bounds => new Rectangle(X, Y, Width, Height);
        }

        #endregion

        #region Folder Hint Overlay Layout

        /// <summary>
        /// Folder-hint overlay position offsets (drawn at top of status panel)
        /// </summary>
        public static class FolderHintOverlay
        {
            public const int OffsetX = 12;
            public const int OffsetY = 6;
        }

        #endregion

        #region BPM and Song Length Section

        /// <summary>
        /// BPM and Song Length badge positioning and sizing
        /// </summary>
        public static class BPMSection
        {
            public const int X = 32;  // Left-aligned with SkillPointSection (NX: 90, CX: 32)
            // NX draws 5_BPM.png at (32, 258); its text anchor nBPM位置 = (90, 275) puts the
            // duration at (132, 268) and the BPM at (135, 298). Skins override the plate Y
            // with "SongSelect.BpmPlateY" (CX Neon keeps 275).
            public const int Y = 258;
            public const int Width = 200;
            public const int Height = 50;
            // 5_BPM.png is drawn at natural size, independent of the logical section bounds.
            public const int SkinTextureHeight = 67;

            public static Vector2 Position => new Vector2(X, Y);
            public static Vector2 Size => new Vector2(Width, Height);
            public static Rectangle Bounds => new Rectangle(X, Y, Width, Height);

            // Dark box pixel offsets within 5_BPM.png texture (measured from pixel analysis)
            // Dark box X: texture x=63..175 (113px wide); use 8px left padding → textX = X+71
            // Dark box 1 (length): texture y=8..31 (24px tall)
            // Dark box 2 (BPM):    texture y=38..61 (24px tall)
            // NX text X: duration at nBPM位置X + 42 = X + 100, BPM at nBPM位置X + 45 = X + 103.
            // Skins override them with "SongSelect.BpmLengthTextX" / "SongSelect.BpmValueTextX"
            // (CX Neon keeps 71 = dark box left + 8px padding for both).
            public const int LengthTextX = 100;
            public const int BPMTextX = 103;
            public const int LengthBoxTop = 8;      // texture y where length box starts
            public const int BPMBoxTop = 38;        // texture y where BPM box starts
            public const int DarkBoxHeight = 24;    // height of each dark box

            // Static fallback positions (centered for 16px font — use DrawBPMSection for dynamic centering)
            public static Vector2 LengthTextPosition => new Vector2(X + LengthTextX, Y + LengthBoxTop + (DarkBoxHeight - 16) / 2);
            public static Vector2 BPMTextPosition => new Vector2(X + BPMTextX, Y + BPMBoxTop + (DarkBoxHeight - 16) / 2);
        }

        #endregion

        #region Difficulty Grid Layout

        /// <summary>
        /// 3×5 Difficulty grid layout (DTXManiaNX authentic)
        /// </summary>
        public static class DifficultyGrid
        {
            public const int BaseX = 130;  // NX authentic: nBaseX = 130
            public const int BaseY = 391;  // NX authentic: nBoxY = 391 + (4-i)*60 - 2
            public const int GridX = 140;  // Grid base X position (relative to main panel)
            public const int GridY = 52;   // Grid base Y position (relative to main panel)
            public const int CellWidth = 187;  // Panel width per difficulty cell
            public const int CellHeight = 60;  // Panel height per difficulty cell
            public const int PanelBodyWidth = 561; // Estimated panel body width

            // Cell content positioning
            public const int CellTextOffsetX = 10;   // Text offset from cell left edge
            public const int CellTextOffsetY = 5;    // Level text offset from cell top edge
            public const int CellRankOffsetY = 25;   // Rank text offset from cell top edge
            public const int CellScoreOffsetY = 40;  // Score text offset from cell top edge
            public const int CellEmptyOffsetY = 10;  // Empty cell text offset from top edge

            // NX-authentic pixel offsets for bitmap content within a difficulty cell.
            // NX positions content as nBoxX + nPanelW - offset (from the right edge) and
            // nBoxY + nPanelH - offset (from the bottom edge). These mirror the original
            // tDrawDifficulty / tDrawAchievementRate coordinates in CActSelectStatus.
            public const int LevelTextOffsetFromRight = 77;  // tDrawDifficulty X offset
            public const int LevelTextOffsetFromBottom = 35; // tDrawDifficulty Y offset
            public const int AchievementRateOffsetFromRight = 157; // tDrawAchievementRate X offset
            public const int AchievementRateOffsetFromBottom = 27; // tDrawAchievementRate Y offset
            public const int AchievementMaxOffsetFromRight = 142;  // tx達成率MAX X offset

            /// <summary>
            /// Cell-relative rectangle for the difficulty display-name label (HPA-732).
            /// Sits to the right of the rank/FC atlas (x=7..77), inside the dark interior
            /// below the y=3 top rule, with its exclusive bottom at y=24 — one pixel clear
            /// of the level digits that begin at y=25 and the achievement row at y=33.
            /// </summary>
            public static Rectangle LabelBounds => new Rectangle(82, 5, 100, 19);

            public static Vector2 BasePosition => new Vector2(BaseX, BaseY);
            public static Vector2 GridPosition => new Vector2(GridX, GridY);
            public static Vector2 CellSize => new Vector2(CellWidth, CellHeight);

            // NX difficulty label row: each slot's label is printed with the 8x16 console
            // font at (nBaseX + 10 + i * 110, nBaseY + 2), red for the selected slot.
            public const int LabelRowX = 140;
            public const int LabelRowY = 352;
            public const int LabelRowSpacing = 110;
            public const int ConsoleGlyphWidth = 8;
            public const int ConsoleGlyphHeight = 16;
            // Labels are cut to the 110px slot so a long name cannot run into the next one.
            public const int LabelRowMaxChars = LabelRowSpacing / ConsoleGlyphWidth - 1;

            public static Vector2 DifficultyLabelPosition => new Vector2(LabelRowX, LabelRowY);

            /// <summary>
            /// Calculate difficulty cell position using DTXManiaNX formula (for panel background)
            /// </summary>
            public static Vector2 GetCellPosition(int difficultyLevel, int instrument)
            {
                var nBoxX = BaseX + PanelBodyWidth + (CellWidth * (instrument - 3));
                var nBoxY = BaseY + ((4 - difficultyLevel) * CellHeight) - 2; // Higher difficulties at top
                return new Vector2(nBoxX, nBoxY);
            }

            /// <summary>
            /// Calculate difficulty cell content position (text and frame) - 20px down from panel position
            /// </summary>
            public static Vector2 GetCellContentPosition(int difficultyLevel, int instrument)
            {
                var nBoxX = BaseX + PanelBodyWidth + (CellWidth * (instrument - 3));
                var nBoxY = BaseY + ((4 - difficultyLevel) * CellHeight) - 2 + 20; // Higher difficulties at top, +20px offset
                return new Vector2(nBoxX, nBoxY);
            }
        }

        #endregion

        #region Skill Point Section

        /// <summary>
        /// Skill Point section layout
        /// </summary>
        public static class SkillPointSection
        {
            public const int X = 32;   // NX: txSkillPointPanel at (32, 180)
            public const int Y = 180;
            public const int Width = 187;  // Natural texture size (5_skill point panel.png 187x64)
            public const int Height = 64;

            // Dark box pixel offsets within 5_skill point panel.png (measured from pixel analysis)
            // Dark box X: texture x=60..176; use 8px left padding → textX = X+68
            // Dark box Y: texture y=11..56 (46px tall)
            public const int DarkBoxLeft = 60;   // texture x where dark box starts
            public const int DarkBoxTop = 11;    // texture y where dark box starts
            public const int DarkBoxHeight = 46; // height of dark box
            public const int DarkBoxWidth = 116; // texture x 60..176
            public const int ValueX = 100;       // X + DarkBoxLeft + 8px padding
            public const int ValueY = 206;       // fallback for 16px font; use dynamic centering in draw code

            public static Vector2 Position => new Vector2(X, Y);
            public static Vector2 Size => new Vector2(Width, Height);
            public static Rectangle Bounds => new Rectangle(X, Y, Width, Height);
            public static Vector2 ValuePosition => new Vector2(ValueX, ValueY);
        }

        #endregion

        #region Play History Panel

        /// <summary>
        /// DTXManiaNX play history panel layout.
        /// </summary>
        public static class PlayHistoryPanel
        {
            public const int X = 700;
            public const int Y = 570;
            public const int Width = 458;
            public const int Height = 151;
            public const int TextOffsetX = 18;
            public const int TextOffsetY = 32;
            public const int RowSpacing = 18;
            // Delegates to the domain constant so the panel, the DB merge, and the
            // projection in SongListNode all share one source of truth.
            public const int MaxRows = GameConstants.PlayHistory.MaxRecentPlays;
            public const float FontScale = 0.8f;

            public static Vector2 Position => new Vector2(X, Y);
            public static Vector2 Size => new Vector2(Width, Height);
            public static Rectangle Bounds => new Rectangle(X, Y, Width, Height);
        }

        #endregion

        #region Graph Panel Section

        /// <summary>
        /// Graph Panel section layout
        /// </summary>
        public static class GraphPanel
        {
            public const int BaseX = 15;   // Panel base X position
            public const int BaseY = 368;  // Panel base Y position
            public const int Width = 110;  // Natural texture width (5_graph panel drums.png)
            public const int Height = 321; // Natural texture height (5_graph panel drums.png)

            // Total notes counter position
            public const int NotesCounterX = 81;  // X position (15 + 66)
            public const int NotesCounterY = 666; // Y position (368 + 298)

            // Progress bar position
            public const int ProgressBarX = 33;  // X position (15 + 18)
            public const int ProgressBarY = 389; // Y position (368 + 21)
            public const int ProgressBarWidth = 5; // Progress bar width (reasonable size)
            public const int ProgressBarHeight = 120; // Progress bar height (increased to be more visible)

            public static Vector2 BasePosition => new Vector2(BaseX, BaseY);
            public static Vector2 Size => new Vector2(Width, Height);
            public static Rectangle Bounds => new Rectangle(BaseX, BaseY, Width, Height);
            public static Vector2 NotesCounterPosition => new Vector2(NotesCounterX, NotesCounterY);
            public static Vector2 ProgressBarPosition => new Vector2(ProgressBarX, ProgressBarY);
            public static Vector2 ProgressBarSize => new Vector2(ProgressBarWidth, ProgressBarHeight);
        }

        #endregion

        #region Note Distribution Bars

        /// <summary>
        /// Note distribution bar graph layout
        /// </summary>
        public static class NoteDistributionBars
        {
            // Drums configuration (10 lanes)
            public static class Drums
            {
                public const int StartX = 46;  // NX authentic: nGraphBaseX(15) + 31 = 46
                public const int StartY = 389; // Start position Y (368 + 21) - aligns with dark area top in texture
                public const int BarSpacing = 4;  // Space between bars
                public const int BarWidth = 4;    // Width of each bar
                public const int MaxBarHeight = 252; // Maximum bar height
                public const int LaneCount = 10;   // Number of drum lanes

                public static Vector2 StartPosition => new Vector2(StartX, StartY);

                public static Vector2 GetBarPosition(int lane)
                {
                    var barX = StartX + (lane * (BarWidth + BarSpacing));
                    return new Vector2(barX, StartY);
                }
            }

            // Guitar/Bass configuration (6 lanes)
            public static class GuitarBass
            {
                public const int StartX = 53;  // Start position X (15 + 38)
                public const int StartY = 389; // Start position Y (368 + 21)
                public const int BarSpacing = 6;  // NX authentic: interval=10, BarWidth=4, so spacing=6
                public const int BarWidth = 4;    // Width of each bar
                public const int MaxBarHeight = 252; // Maximum bar height
                public const int LaneCount = 6;   // Number of guitar/bass lanes

                public static Vector2 StartPosition => new Vector2(StartX, StartY);

                public static Vector2 GetBarPosition(int lane)
                {
                    var barX = StartX + (lane * (BarWidth + BarSpacing));
                    return new Vector2(barX, StartY);
                }
            }
        }

        #endregion

        #region Song Bars Layout

        /// <summary>
        /// Song Bars positioning and layout constants (DTXManiaNX authentic)
        /// Controls the 13-item song list display with selected/unselected bar positioning
        /// </summary>
        public static class SongBars
        {
            // DTXManiaNX Current Implementation: Vertical List Layout
            // Selected bar (index 5): X:665, Y:269 (special position, curves out from list)
            // Unselected bars: Fixed X:673 (vertical list formation)
            // NX positions. Skins whose bar art has no transparent left margin (CX Neon)
            // move the list right with "SongSelect.SelectedBarX" / "SongSelect.UnselectedBarX"
            // so it clears the difficulty panel (BASS right edge ~691).
            public const int SelectedBarX = 665;       // X position for selected song bar
            public const int SelectedBarY = 269;       // Y position for selected song bar (center position)
            public const int UnselectedBarX = 673;     // Fixed X position for all unselected bars
            public const int BarWidth = 510;           // Maximum width for song bars

            // Bookmark star marker offsets, relative to the bar's top-left (itemBounds).
            public const int BookmarkStarOffsetX = 20;
            public const int BookmarkStarOffsetY = 6;

            // Horizontal inset for empty-state status text, relative to UnselectedBarX.
            public const int EmptyMessageOffsetX = 100;
            // Remaining width inside the authored song-bar region after the text inset.
            public const int EmptyMessageMaxWidth = BarWidth - EmptyMessageOffsetX;

            // Visual constants
            public const int VisibleItems = 13;        // Number of visible song bars
            public const int CenterIndex = 5;          // Center bar index (0-based, DTXManiaNX uses 5)
            public const int ScrollUnit = 100;         // Scroll increment unit

            // DTXManiaNX Current Implementation Coordinates (ptバーの基本座標)
            // NOTE: Original curved X coordinates are present but DISABLED in current DTXManiaNX
            // Current implementation uses vertical list layout with fixed X positions
            public static readonly Point[] BarCoordinates = new Point[]
            {
                new Point(708, 5),      // Bar 0 (original curved, X ignored)
                new Point(626, 56),     // Bar 1 (original curved, X ignored)
                new Point(578, 107),    // Bar 2 (original curved, X ignored)
                new Point(546, 158),    // Bar 3 (original curved, X ignored)
                new Point(528, 209),    // Bar 4 (original curved, X ignored)
                new Point(464, 270),    // Bar 5 (original curved, special position)
                new Point(548, 362),    // Bar 6 (original curved, X ignored)
                new Point(578, 413),    // Bar 7 (original curved, X ignored)
                new Point(624, 464),    // Bar 8 (original curved, X ignored)
                new Point(686, 515),    // Bar 9 (original curved, X ignored)
                new Point(788, 566),    // Bar 10 (original curved, X ignored)
                new Point(996, 617),    // Bar 11 (original curved, X ignored)
                new Point(1280, 668)    // Bar 12 (original curved, X ignored)
            };

            // Helper properties for easy access
            public static Vector2 SelectedBarPosition => new Vector2(SelectedBarX, SelectedBarY);
            public static Vector2 UnselectedBarPosition => new Vector2(UnselectedBarX, 0); // Y varies per bar
            public static Vector2 BarSize => new Vector2(BarWidth, BarHeight);

            // Individual Song Bar Component Layout
            public const int BarHeight = 48;           // Height of each song bar (NX authentic: skin texture height)
            public const int PreviewImageSize = 44;    // Size of preview image square (NX authentic: 44x44)
            public const int ClearLampWidth = 7;       // Width of clear lamp indicator (NX authentic: 7px)
            public const int ClearLampHeight = 41;     // Height of clear lamp indicator (NX authentic: 41px)
            public const int TextPadding = 10;         // General text padding
            public const int NodeTypeIndicatorWidth = 4; // Width of node type indicator

            // Artist name display layout (absolute NX-authentic coordinates)
            public const int ArtistNameAbsoluteRightEdge = 1235; // NX: 1260 - 25 (right-aligned)
            public const int ArtistNameAbsoluteY = 320;           // NX: y = 320 (absolute)

            // Selected bar skin texture vertical offset (NX authentic: skin drawn at Y-30, natural size)
            public const int SelectedBarTextureYOffset = -30;

            // NX-authentic content offsets within bars (skin drawn at natural 1:1 size)
            // Selected bar (640x96 skin): preview at (barX+7, barY-3), lamp at (barX, barY+1), title at (barX+55, barY+centered)
            public const int SelectedBarPreviewImageOffsetX = 7;
            public const int SelectedBarPreviewImageOffsetY = -3;
            public const int SelectedBarClearLampOffsetX = 0;
            public const int SelectedBarClearLampOffsetY = 1;
            public const int SelectedBarTitleOffsetX = 55;
            // Unselected bar (620x48 skin): preview at (barX+31, barY+2), lamp at (barX+24, barY+6), title at (barX+78, barY+5+centered)
            public const int UnselectedBarPreviewImageOffsetX = 31;
            public const int UnselectedBarPreviewImageOffsetY = 2;
            public const int UnselectedBarClearLampOffsetX = 24;
            public const int UnselectedBarClearLampOffsetY = 6;
            public const int UnselectedBarTitleOffsetX = 78;
            public const int UnselectedBarTitleOffsetY = 5;

            /// <summary>A title's X on its bar; a Latest row's is shifted for the state icon.</summary>
            public static int TitleOffsetX(bool selected, bool latest) => latest
                ? Latest.TitleOffsetX(selected)
                : selected ? SelectedBarTitleOffsetX : UnselectedBarTitleOffsetX;

            // Spacing and positioning within bars
            public const int PreviewImageMargin = 5;   // Margin around preview image
            public const int TextMarginWithImage = 10; // Text margin when preview image present
            public const int TextMarginNoImage = 5;    // Text margin when no preview image

            // Selection visual effects
            public const int SelectedBorderThickness = 2; // Border thickness for center/selected bar
            public const int UnselectedBorderThickness = 1; // Border thickness for normal selected bar

            // Texture generation constants (NX-authentic 2x render / 0.5x display)
            public const int TitleTextureWidth = 1020;  // Width for generated title textures (510 * 2 for 2x render)
            public const int TitleTextureHeight = 76;   // Height for generated title textures (38 * 2 for 2x render)
            public const int TitleDisplayWidth = 510;    // Max display width (texture drawn at 0.5x)
            public const int TitleDisplayHeight = 38;    // Max display height (texture drawn at 0.5x)
            public const float TitleRenderScale = 2.0f;  // Render at 2x for anti-aliasing
            public const float TitleDisplayScale = 0.5f;  // Display at 0.5x (1/RenderScale)
            public const int TextPositionX = 5;          // X position for text within textures

            /// <summary>
            /// Get the Y coordinate for a specific bar index
            /// </summary>
            public static int GetBarY(int barIndex)
            {
                if (barIndex < 0 || barIndex >= BarCoordinates.Length)
                    return 0;
                return BarCoordinates[barIndex].Y;
            }

            /// <summary>
            /// Get the full position for a specific bar index
            /// </summary>
            public static Vector2 GetBarPosition(int barIndex)
            {
                if (barIndex == CenterIndex)
                {
                    return SelectedBarPosition;
                }
                else
                {
                    return new Vector2(UnselectedBarX, GetBarY(barIndex));
                }
            }

            /// <summary>
            /// Display-pixel width a song-bar title's ink may occupy when the
            /// title block's left edge sits at <paramref name="titleLeftX"/> on
            /// screen: ink starts at the text inset inside the block and must
            /// stay a matching inset off the virtual screen's right edge, so a
            /// wider baked face cannot push the title past the screen edge.
            /// Shared by the pooled title texture (which converts the budget
            /// back to render pixels) and the direct-text fallback.
            /// </summary>
            public static float TitleWidthBudgetToScreenEdge(float titleLeftX)
            {
                float inkStart = titleLeftX + TextPositionX * TitleDisplayScale;
                float inkLimit = GameConstants.Display.VirtualWidth - TextPositionX * TitleDisplayScale;
                return Math.Max(0f, inkLimit - inkStart);
            }

            /// <summary>
            /// The same budget, also keeping clear of the item counter when the title's
            /// vertical band crosses it: the title then stops its gap before the counter's
            /// actual occupied left edge. Rows whose band is clear of the counter keep the
            /// full screen-edge budget.
            /// </summary>
            public static float TitleWidthBudgetToScreenEdge(
                float titleLeftX, float titleTop, float titleHeight, Rectangle counterBounds)
            {
                float budget = TitleWidthBudgetToScreenEdge(titleLeftX);
                if (titleHeight <= 0f || counterBounds.Width <= 0 || counterBounds.Height <= 0)
                    return budget;
                if (titleTop + titleHeight <= counterBounds.Top || titleTop >= counterBounds.Bottom)
                    return budget;

                float inkStart = titleLeftX + TextPositionX * TitleDisplayScale;
                float counterLimit = counterBounds.Left - SongSelectionUILayout.ItemCounter.TitleGap - inkStart;
                return Math.Max(0f, Math.Min(budget, counterLimit));
            }

            /// <summary>
            /// The Latest songs row's extra parts on NX skins (DTXCX-85): a check or cloud
            /// icon between the picture and the title, which moves right by its shift, and
            /// the brightness of a row that is not downloaded.
            /// </summary>
            public static class Latest
            {
                public const int StateIconSize = 26;
                public const int TitleShift = 29;
                public const float BarBrightness = 0.42f;
                public const float PictureBrightness = 0.42f;
                public const float TitleBrightness = 0.84f;

                /// <summary>The download state icon, centred on the row's title line.</summary>
                public static Rectangle StateIcon(Rectangle itemBounds, bool selected) => selected
                    ? new Rectangle(
                        itemBounds.X + SelectedBarPreviewImageOffsetX + PreviewImageSize + 2,
                        itemBounds.Y + 11, StateIconSize, StateIconSize)
                    : new Rectangle(
                        itemBounds.X + UnselectedBarPreviewImageOffsetX + PreviewImageSize + 2,
                        itemBounds.Y + 13, StateIconSize, StateIconSize);

                public static int TitleOffsetX(bool selected) =>
                    (selected ? SelectedBarTitleOffsetX : UnselectedBarTitleOffsetX) + TitleShift;

                public static int TitleLeft(Rectangle itemBounds, bool selected) =>
                    itemBounds.X + TitleOffsetX(selected);

                /// <summary>Gap kept between the Download line and the artist on the same Y (DTXCX-85).</summary>
                public const int CommentBandGap = 16;

                /// <summary>The Download line's horizontal range, from the comment band's left edge.</summary>
                public static (float Left, float Right) DownloadLineBounds(float width) =>
                    (SongSelectionUILayout.CommentBar.CommentTextPosition.X,
                     SongSelectionUILayout.CommentBar.CommentTextPosition.X + Math.Max(0f, width));

                /// <summary>Room left for the artist name beside the Download line.</summary>
                public static float ArtistMaxWidth(float downloadWidth) =>
                    Math.Max(0f, ArtistNameAbsoluteRightEdge - CommentBandGap
                        - DownloadLineBounds(downloadWidth).Right);

                /// <summary>The right-aligned artist name's horizontal range.</summary>
                public static (float Left, float Right) ArtistBounds(float width)
                {
                    float right = ArtistNameAbsoluteRightEdge;
                    return (Math.Max(0f, right - Math.Max(0f, width)), right);
                }
            }
        }

        #endregion

        #region Song List Display Layout

        /// <summary>
        /// Song List Display layout (full screen for curved layout)
        /// </summary>
        public static class SongListDisplay
        {
            public const int X = 0;
            public const int Y = 0;
            public const int Width = GameConstants.Display.VirtualWidth;  // Full screen width
            public const int Height = GameConstants.Display.VirtualHeight;  // Full screen height

            public static Vector2 Position => new Vector2(X, Y);
            public static Vector2 Size => new Vector2(Width, Height);
            public static Rectangle Bounds => new Rectangle(X, Y, Width, Height);
        }

        #endregion

        #region Item Counter Layout

        /// <summary>
        /// Item counter "currentIndex/totalCount" layout (NX-authentic: right-aligned at 1260, 620)
        /// </summary>
        public static class ItemCounter
        {
            public const int BaseX = 1260;      // Right edge position (screen width - 20)
            public const int BaseY = 620;       // Y position
            public const int ShadowOffsetX = 1; // Text shadow X offset
            public const int ShadowOffsetY = 1; // Text shadow Y offset
            public const int DigitAdvance = 16; // NX bitmap digits step left 16px from BaseX
            public const int CellSize = 16;     // Bitmap counter cell width and height
            public const int TitleGap = 12;     // Ink gap kept between a title that crosses it and the counter

            public static Vector2 BasePosition => new Vector2(BaseX, BaseY);

            /// <summary>The cells the bitmap counter occupies for <paramref name="characters"/> symbols.</summary>
            public static Rectangle DigitBounds(int characters)
            {
                int count = Math.Max(0, characters);
                return new Rectangle(
                    BaseX - Math.Max(0, count - 1) * DigitAdvance, BaseY,
                    count * DigitAdvance, CellSize);
            }

            /// <summary>The font-drawn counter's occupied bounds, right-aligned at BaseX.</summary>
            public static Rectangle TextBounds(float width, float height) => new(
                (int)MathF.Floor(BaseX - Math.Max(0f, width)),
                BaseY,
                (int)MathF.Ceiling(Math.Max(0f, width)),
                (int)MathF.Ceiling(Math.Max(0f, height)));
        }

        #endregion

        #region Scrollbar Layout

        /// <summary>
        /// NX-authentic scrollbar layout (12px wide at right edge)
        /// </summary>
        public static class Scrollbar
        {
            public const int X = 1268;              // Right edge (1280 - 12)
            public const int Y = 5;                 // Top of bar list area
            public const int Height = 492;          // Track height
            public const int IndicatorSize = 12;    // 12x12 indicator

            public static Vector2 Position => new Vector2(X, Y);
            public static Vector2 IndicatorSizeVector => new Vector2(IndicatorSize, IndicatorSize);
        }

        #endregion

        #region Comment Bar Layout

        /// <summary>
        /// Comment Bar layout for song comments (DTXManiaNX authentic)
        /// Note: Artist names are handled by the existing song bar rendering system
        /// </summary>
        public static class CommentBar
        {
            public const int X = 560;
            public const int Y = 257;
            public const int FallbackHeight = 80;
            public static readonly Color FallbackColor = Color.Blue * 0.3f;

            // Font scaling for long text
            public const float FontScale = 0.5f;       // Font scale factor for comment text
            public static readonly Vector2 CommentTextPosition = new Vector2(683, 339);
            public const int CommentTextMaxWidth = 510;

            public static Vector2 Position => new Vector2(X, Y);
        }

        #endregion

        #region Preview Image Panel Layout

        /// <summary>
        /// Preview Image Panel layout (position depends on status panel presence)
        /// </summary>
        public static class PreviewImagePanel
        {
            // Without status panel positioning
            public static class WithoutStatusPanel
            {
                public const int X = 18;
                public const int Y = 88;
                public const int Size = 368;

                public static Vector2 Position => new Vector2(X, Y);
                public static Vector2 SizeVector => new Vector2(Size, Size);
                public static Rectangle Bounds => new Rectangle(X, Y, Size, Size);
            }

            // With status panel positioning
            public static class WithStatusPanel
            {
                public const int X = 250;
                public const int Y = 34;
                public const int Size = 292;

                public static Vector2 Position => new Vector2(X, Y);
                public static Vector2 SizeVector => new Vector2(Size, Size);
                public static Rectangle Bounds => new Rectangle(X, Y, Size, Size);
            }

            // Content offsets
            public const int ContentOffsetWithoutStatus = 37;     // X+37, Y+24
            public const int ContentOffsetYWithoutStatus = 24;
            public const int ContentOffsetWithStatus = 8;         // X+8, Y+8
        }

        #endregion

        #region UI Labels Layout

        /// <summary>
        /// UI Labels layout (title, breadcrumb, etc.)
        /// </summary>
        public static class UILabels
        {
            // Title label (positioned below header panel)
            public static class Title
            {
                public const int X = 50;
                public const int Y = 100;
                public const int Width = 400;
                public const int Height = 40;

                public static Vector2 Position => new Vector2(X, Y);
                public static Vector2 Size => new Vector2(Width, Height);
            }

            // Breadcrumb label
            public static class Breadcrumb
            {
                public const int X = 50;
                public const int Y = 150;
                public const int Width = 600;
                public const int Height = 30;

                // UILabel auto-sizes and never clips, so Width is not a render bound. The
                // caption must stay inside the clear strip left of the preview panel
                // (drawn later at this Y from x=250), which would cover any overflow.
                public const int MaxTextWidth = PreviewImagePanel.WithStatusPanel.X - X - 10;

                public static Vector2 Position => new Vector2(X, Y);
                public static Vector2 Size => new Vector2(Width, Height);
            }

            // Caption band on the free strip below the status panel's left
            // edge (panel ends at y=692, graph panel ends at x=125). The
            // previous spot under the BPM plate overlapped the status
            // panel's "From:" folder hint in search/filter views.
            public static class PlaybackProfile
            {
                public const int X = 130;
                public const int Y = 694;
                public const int Width = 224;
                public const int Height = 24;
                public const float TextScale = 0.9f;

                public static Vector2 Position => new Vector2(X, Y);
                public static Vector2 Size => new Vector2(Width, Height);
            }
        }

        #endregion

        #region Background and Visual Settings

        /// <summary>
        /// Background and visual effect settings
        /// </summary>
        public static class Background
        {
            // Gradient drawing settings
            public const int GradientLineSpacing = 4;  // Draw every 4th line for performance

            // Font settings
            public const int DefaultFontSize = 16;     // Default UI font size
            public const string DefaultFontName = "Arial"; // Default font name

            // UI transparency settings
            public const float MainPanelAlpha = 0.8f;  // Main panel background transparency
        }

        #endregion

        #region Timing and Animation Settings

        /// <summary>
        /// Timing and animation constants
        /// </summary>
        public static class Timing
        {
            // Stage transition timings
            public const double FadeInDuration = 0.5;   // 0.5 second fade in
            public const double FadeOutDuration = 0.5;  // 0.5 second fade out
            public const double TransitionDuration = 0.5; // Stage transition duration

            // Input debouncing
            public const double NavigationDebounceSeconds = 0.01; // 10ms debounce for smooth navigation

            // Task timeout settings
            public const int TaskTimeoutMilliseconds = 500; // 500ms timeout for task completion

            // NX PreviewSoundWait default: the cursor must rest this long on a
            // song before its preview sound is loaded and played (HPA-1224).
            public const double PreviewSoundWaitSeconds = 1.0;

            // NX PreviewImageWait default: the cursor must rest this long on a
            // song before the preview image panel loads its image (HPA-1224).
            public const double PreviewImageWaitSeconds = 0.1;
        }

        #endregion

        #region Audio Settings

        /// <summary>
        /// Audio volume and sound settings
        /// </summary>
        public static class Audio
        {
            // Volume levels
            public const float PreviewSoundVolume = 0.8f;  // 80% volume for preview sounds
            public const float NavigationSoundVolume = 0.7f; // 70% volume for navigation sounds
            public const float GameStartSoundVolume = 0.9f;  // 90% volume for game start sound
        }

        #endregion

        #region Spacing and Offsets

        /// <summary>
        /// Common spacing and offset values
        /// </summary>
        public static class Spacing
        {
            public const int CellPadding = 10;      // General cell padding
            public const int SectionSpacing = 15;   // Space between sections
            public const int BorderThickness = 2;   // Border thickness for panels
            public const int LabelValueSpacing = 5; // Space between label and value text
        }

        #endregion

        // Scroll-speed display (e.g., "Scroll x1.5") on song-select panel
        public const int ScrollSpeedLabelX = 20;
        public const int ScrollSpeedLabelY = 680; // bottom-left

        #region Tab Bar Layout

        /// <summary>
        /// Layout for the song-select tab bar.
        /// Coordinates are in the stage's 1280x720 design space.
        /// </summary>
        public static class Tabs
        {
            // Top-left origin of the tab strip. NX skins put their logo in the top-left
            // corner of 5_header panel.png, so the strip sits in the empty black band at
            // the bottom of 5_footer panel.png; "SongSelect.TabsY" moves it (CX Neon: 8).
            public const int X = 40;
            public const int Y = 690;
            public const int IconCell = 96;
            public const int IconSize = 34;
            public const int UnderlineHeight = 3;
            public const int IconY = GameConstants.Display.VirtualHeight - IconSize - UnderlineHeight;
            public const int IconPitch = IconSize + Spacing;
            // Horizontal gap between tab labels.
            public const int Spacing = 24;
            // Active vs. inactive label tint.
            public static readonly Color ActiveColor = Color.White;
            public static readonly Color InactiveColor = new Color(150, 150, 150);
            // Dark band behind the labels: the footer art of NX's own skin starts at x 190,
            // and without it "All Songs" is white on a light background.
            public static readonly Color BackingColor = Color.Black * 0.8f;

            /// <summary>The rows of ui_icons.png song select draws: the last one has the By artist and By author icons.</summary>
            public const int IconRows = 6;

            /// <summary>Whether a loaded ui_icons.png has four columns and at least this many complete rows.</summary>
            public static bool IsIconSheet(int width, int height, int rows) =>
                width == 4 * IconCell && height >= rows * IconCell && height % IconCell == 0;
        }

        #endregion

        #region Corner Tab Layout

        /// <summary>
        /// Optional song-select corner tab icons and sliding ring, drawn over
        /// the song list header at the top-right of song select. Coordinates are in the
        /// stage's 1280x720 design space. The control exists only when the skin ships
        /// the header plus all four tab files (SongSelectionCornerTabs.TryLoad);
        /// these constants describe that geometry.
        /// </summary>
        public static class CornerTabs
        {
            // Slot centres: the icons (and their hit areas) are centred on these x
            // positions; the last hit area ends at x 1078, clear of FREE STAGE (~1138).
            public const float AllSongsCentreX = 841f;
            public const float RecentCentreX = 936f;
            public const float BookmarksCentreX = 1031f;

            // Icons are centred on their slot at this y.
            public const float IconCentreY = 51.5f;

            // Active icon draws at 1.0, inactive at 0.9.
            public const float ActiveIconScale = 1.0f;
            public const float InactiveIconScale = 0.9f;

            // Ring top-left offset relative to the slot centre (120x93 ring).
            public const float RingOffsetX = -60f;
            public const float RingOffsetY = 0f;

            // Half-open hit rectangle [centre - HitWidth/2, centre + HitWidth/2) x [0, HitHeight).
            public const float HitWidth = 94f;
            public const int HitHeight = 93;

            // Opaque backing drawn behind the song-select status text on skins
            // with the corner tabs.
            public static readonly Color StripColor = new Color(18, 24, 52);
            public const int StripPaddingX = 12;
            public const int StripPaddingY = 6;
        }

        #endregion

        #region Search Filter Modal Layout

        /// <summary>
        /// The Chart author window on NX skins (DTXCX-87), in the place and measures of
        /// Search &amp; Filter. Like that one it has no button to close it.
        /// </summary>
        internal static class AuthorWindow
        {
            public const int LabelLeft = SearchFilterModal.X + SearchFilterModal.LabelX;
            public const int TextLeft = FieldLeft + 6;
            /// <summary>End of the target's text, before the right arrow.</summary>
            public const int TargetTextRight = 870;
            public const int NameMaxWidth = SearchFilterModal.SearchBoxWidth - 12;
            public const int MessageMaxWidth = SearchFilterModal.Width - 2 * SearchFilterModal.LabelX;

            private const int FieldLeft = SearchFilterModal.X + SearchFilterModal.FieldX;
            private const int RowPitch = 36;

            /// <summary>Top centre of the title.</summary>
            public static readonly Vector2 Heading = new(
                SearchFilterModal.X + SearchFilterModal.Width / 2, SearchFilterModal.Y + SearchFilterModal.TitleY);

            /// <summary>The line of the song or folder the author is for.</summary>
            public static readonly Rectangle TargetLine = new(FieldLeft, 234, SearchFilterModal.SearchBoxWidth, 30);

            public static readonly Rectangle Field = new(
                FieldLeft, 278, SearchFilterModal.SearchBoxWidth, SearchFilterModal.SearchBoxHeight);

            /// <summary>Under the last of five rows.</summary>
            public static readonly Rectangle MessageLine = new(LabelLeft, 502, MessageMaxWidth, 30);

            /// <summary>The check mark's place, left of its row.</summary>
            public static Rectangle CheckMark(Rectangle row) => new(row.X - 33, row.Center.Y - 13, 26, 26);

            public static ChartAuthorWindowAreas GetAreas(int rows, bool hasArrows) =>
                new ChartAuthorWindowAreas(
                    SearchFilterModal.Bounds,
                    Close: null,
                    hasArrows ? new Rectangle(446, 234, 24, 30) : null,
                    hasArrows ? new Rectangle(876, 234, 24, 30) : null,
                    Enumerable.Range(0, rows)
                        .Select(row => new Rectangle(
                            FieldLeft, 324 + row * RowPitch, SearchFilterModal.SearchBoxWidth, 30))
                        .ToArray());
        }

        /// <summary>
        /// Layout constants for the search/filter/sort modal overlay.
        /// </summary>
        public static class SearchFilterModal
        {
            // Centered in 1280x720
            public const int X = 340;
            public const int Y = 180;
            public const int Width = 600;
            public const int Height = 360;

            public static Vector2 Position => new Vector2(X, Y);
            public static Vector2 Size => new Vector2(Width, Height);
            public static Rectangle Bounds => new Rectangle(X, Y, Width, Height);

            // Title bar
            public const int TitleY = 12;             // relative to modal top
            public const int TitleHeight = 28;

            // Field rows (relative to modal top-left)
            public const int RowSpacing = 44;
            public const int FirstRowY = 56;
            public const int LabelX = 24;
            public const int FieldX = 130;

            // Search box
            public const int SearchBoxY = FirstRowY;
            public const int SearchBoxWidth = 430;
            public const int SearchBoxHeight = 30;

            // Level row
            public const int LevelRowY = FirstRowY + RowSpacing;
            public const int LevelMinX = FieldX;
            public const int LevelMaxX = FieldX + 180;
            public const int LevelInputWidth = 80;
            public const int LevelInputHeight = 30;

            // Played-status row
            public const int PlayedRowY = FirstRowY + RowSpacing * 2;

            // Sort row
            public const int SortRowY = FirstRowY + RowSpacing * 3;

            // Buttons
            public const int ButtonRowY = FirstRowY + RowSpacing * 4 + 8;
            public const int ResetButtonX = 200;
            public const int ApplyButtonX = 360;
            public const int ButtonWidth = 120;
            public const int ButtonHeight = 36;
        }

        /// <summary>
        /// Layout constants for the Quick Settings popup (bass drum x2). Positions follow
        /// DTXManiaNX's CActSelectPopupMenu on its 360x460 popup background art.
        /// </summary>
        public static class QuickSettingsPopup
        {
            // NX body origin; the background art is 360x460.
            public const int X = 460;
            public const int Y = 150;
            public const int Width = 360;
            public const int Height = 460;

            public static Rectangle Bounds => new Rectangle(X, Y, Width, Height);

            // Relative to the popup's top-left (NX: title y+4, rows from y+38, 32px apart,
            // cursor at x+12 and 336px wide, names at x+18, values at x+200).
            public const int TitleY = 6;
            public const int FirstRowY = 38;
            public const int RowHeight = 32;
            public const int CursorX = 12;
            public const int CursorWidth = 336;
            public const int NameX = 24;
            public const int ValueX = 200;
            public const int ValueGap = 12;
            public const int HintY = 350;
            public const float HintScale = 0.8f;

            // Dim behind the popup, and stand-ins when the skin has no popup art.
            public const float BackdropOpacity = 0.45f;
            public static Rectangle PanelFallbackBounds => new Rectangle(X, Y, Width, 392);
            public static readonly Color PanelFallbackColor = new Color(46, 18, 138);
            public static readonly Color CursorFallbackColor = new Color(255, 140, 40);
        }

        #endregion
    }
}
