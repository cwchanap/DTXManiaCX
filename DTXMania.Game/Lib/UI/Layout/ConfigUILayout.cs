using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// Coordinate/size constants and index→position helpers for the NX-style master-detail
    /// Config stage, in the 1280x720 virtual space ported from DTXManiaNX CStageConfig /
    /// CActConfigList. Pure (no GraphicsDevice) so it is fully unit-testable.
    ///
    /// HPA-736: the layout is derived from column origins, widths, gaps and board insets —
    /// the board is a centered panel and four columns sit inside it left→right (category
    /// menu, divider strip, scrolling item list, description/help panel) — so the columns
    /// stay coherent instead of drifting as independent constants. Column widths come from
    /// the shipped art's pixel sizes (4_menu panel 180x172, 4_item bar 18x720,
    /// 4_itembox 538x80, 4_itembox cursor 497x68, 4_Description Panel 280x360).
    /// </summary>
    public static class ConfigUILayout
    {
        public const int ScreenWidth = GameConstants.Display.VirtualWidth;
        public const int ScreenHeight = GameConstants.Display.VirtualHeight;

        // Background.
        public static Rectangle BackgroundRect => new(0, 0, ScreenWidth, ScreenHeight);

        // ---- Board & column geometry ----
        //
        // The board is a dark, translucent framed panel drawn over the busy GALAXY WAVE
        // background (4_background.png) but behind the menu/item/description panels, so the
        // config content stays legible and reads as a contained window. NX has no dedicated
        // asset for this — it is drawn with fills. The border rect is the outer frame; the
        // board rect is the 4px-inset fill. The border spans the full band between the header
        // (bottom=105) and footer (top=690) so it fully backs the scrolling item list: item
        // rows are visible anywhere in that band, so a shorter board would leave partial rows
        // sitting on the bare background at the top/bottom edges.
        public const int BoardLeftX = 100;
        public const int BoardTopY = 105;      // header bottom
        public const int BoardRightX = 1180;   // symmetric 100px side margins
        public const int BoardBottomY = 690;   // footer top
        public const int BoardInset = 4;       // frame ring thickness

        public static Rectangle InnerBoardBorderRect =>
            new(BoardLeftX, BoardTopY, BoardRightX - BoardLeftX, BoardBottomY - BoardTopY);
        public static Rectangle InnerBoardRect =>
            new(BoardLeftX + BoardInset, BoardTopY + BoardInset,
                (BoardRightX - BoardLeftX) - BoardInset * 2,
                (BoardBottomY - BoardTopY) - BoardInset * 2);

        // Column origins/widths/gaps, laid out left→right inside the board. The trailing
        // 15px after the help column is the board's right inset.
        public const int MenuColumnX = BoardLeftX + 25;
        public const int MenuColumnWidth = 180;
        public const int MenuDividerGap = 4;
        public const int DividerWidth = 18;         // 4_item bar.png
        public const int DividerItemGap = 8;
        public const int ItemColumnWidth = 538;     // 4_itembox.png
        public const int ItemHelpGap = 12;
        public const int HelpColumnWidth = 280;     // 4_Description Panel.png

        public const int DividerColumnX = MenuColumnX + MenuColumnWidth + MenuDividerGap;   // 309
        public const int ItemListX = DividerColumnX + DividerWidth + DividerItemGap;        // 335
        public const int HelpColumnX = ItemListX + ItemColumnWidth + ItemHelpGap;           // 885

        // Vertical separator strip between the menu and item columns (4_item bar.png),
        // confined to the board's vertical band — the inner board fill between the frame
        // ring — instead of the full screen height it was authored for. "Config.ItemBarX"
        // may still override the X for custom skins (e.g. park the strip off-screen); the
        // band always comes from the board.
        public static Rectangle ItemBarRect =>
            new(DividerColumnX, InnerBoardRect.Top, DividerWidth, InnerBoardRect.Height);

        // Header / footer / title / instructions / import status.
        public static Rectangle HeaderRect => new(0, 0, ScreenWidth, 105);
        public static Rectangle FooterRect => new(0, 690, ScreenWidth, 30);
        public const int TitleY = 40;
        public const string InstructionsText =
            "UP/DOWN select   LEFT/RIGHT change   ENTER choose   ESC back (saves automatically)";
        // 692 (not the centered 696): the serif descenders reach ~24px below the
        // draw point, and at 696 they clip on the 720px frame edge.
        public static Vector2 InstructionsPos => new(16, 692);

        /// <summary>
        /// Draw origin for the footer instructions on a themed face, or null when
        /// the full string cannot fit inside <see cref="FooterRect"/> on that face.
        /// The legacy origin wins whenever it already fits; otherwise the Y origin
        /// shifts only as much as the face's glyph crop extents require. Faces
        /// without glyph metrics fall back to their measured line height.
        /// </summary>
        internal static Vector2? ResolveInstructionsDrawPosition(IFont font, string text)
        {
            var origin = InstructionsPos;
            if (origin.X + font.MeasureString(text).X > FooterRect.Right)
                return null;

            float top, bottom;
            var spriteFont = font.SpriteFont;
            if (spriteFont?.Glyphs == null)
            {
                top = 0f;
                bottom = font.MeasureString(text).Y;
            }
            else
            {
                (top, bottom) = LineInkBounds(GlyphCells(spriteFont), spriteFont, text);
            }

            var minY = FooterRect.Top - top;
            var maxY = FooterRect.Bottom - bottom;
            if (minY > maxY)
                return null;

            return new Vector2(origin.X, System.Math.Clamp(origin.Y, minY, maxY));
        }

        // Import/song-operation status left-aligns with the item name text column inside
        // the board band (was NX x=430 under the old item column).
        public static Vector2 ImportStatusPos => new(ItemListX + ItemNameOffsetX, 600);
        public const int ImportStatusMaxWidth = ItemColumnWidth - ItemNameOffsetX - 8;

        // Left category menu.
        public static Rectangle MenuPanelRect => new(MenuColumnX, 140, MenuColumnWidth, 172);
        public const int MenuLabelCenterX = MenuColumnX + MenuColumnWidth / 2;   // panel center: 125 + 180/2
        public const int MenuCursorX = MenuColumnX + 5;    // 5px inset inside the panel
        public const int MenuCursorWidth = MenuColumnWidth - 10;
        public const int MenuCursorHeight = 32;
        public const int MenuFirstCursorY = 148;
        public const int MenuRowStride = 32;
        public static Rectangle MenuCursorRect(int index) =>
            new(MenuCursorX, MenuFirstCursorY + index * MenuRowStride, MenuCursorWidth, MenuCursorHeight);

        // Right item list — scrolling viewport (selected item locked to the focus row).
        public const int ItemBoxHeight = 80;
        public const int ItemBoxNormalWidth = ItemColumnWidth;   // 4_itembox.png: name cell + value cell
        public const int ItemRowStride = 67;         // NX stride; boxes overlap 13px as the art tiles
        public const int ItemFocusRowTopY = 189;     // panel-top Y of the centered/selected row
        public const int ItemVisibleTopY = 105;      // header bottom
        public const int ItemVisibleBottomY = 690;   // footer top
        public const int ItemNameOffsetX = 20;
        public const int ItemValueOffsetX = 270;
        public const int ItemTextOffsetY = 24;
        // Name text left-aligns at ItemListX+ItemNameOffsetX (355) and must stay left of the
        // value column (ItemListX+ItemValueOffsetX = 605): (270 - 20) - 8 gap = 242.
        public const int ItemNameMaxWidth = ItemValueOffsetX - ItemNameOffsetX - 8;
        // Selection cursor is fixed at the focus row; items scroll under it. The cursor art
        // (4_itembox cursor.png 497x68) is narrower than the item box and overhangs it 7px to
        // the left, so its right edge — not the box's — is the tightest cell bound for value
        // text on the selected row; every row uses the same budget for consistency.
        public const int ItemCursorWidth = 497;
        public const int ItemCursorLeftOverhang = 7;
        public const int ItemCursorHeight = 68;
        public const int ItemCursorTopOffset = 4;   // cursor top sits 4px below the row top
        // Cursor right edge relative to ItemListX: 497 - 7 = 490.
        public const int ItemCursorRightOffset = ItemCursorWidth - ItemCursorLeftOverhang;
        // Value text left-aligns at ItemListX+ItemValueOffsetX (605) and must stay inside the
        // value cell on both the normal box and the narrower selected cursor: 490 - 270 - 8
        // gap = 212.
        public const int ItemValueMaxWidth = ItemCursorRightOffset - ItemValueOffsetX - 8;
        public static Rectangle ItemCursorRect =>
            new(ItemListX - ItemCursorLeftOverhang,
                ItemFocusRowTopY + ItemCursorTopOffset,
                ItemCursorWidth, ItemCursorHeight);

        // The item-list scissor rectangle: the full item column envelope — the item box
        // column plus the cursor's left overhang — intersected with the board's vertical
        // band (the inner board fill). Row ink can never cross into the menu, divider or
        // help columns, while partial rows still clip vertically at the board band.
        public static Rectangle ItemListClipRect =>
            new(ItemCursorRect.Left, InnerBoardRect.Top,
                ItemListX + ItemBoxNormalWidth - ItemCursorRect.Left,
                InnerBoardRect.Height);

        // Panel-top Y of item `index` given the eased scroll position `scroll` (fractional index at focus).
        public static int RowTopY(int index, double scroll) =>
            ItemFocusRowTopY + (int)System.Math.Round((index - scroll) * ItemRowStride);

        // True when the row's box intersects the visible band between header and footer.
        public static bool IsRowVisible(int rowTopY) =>
            (rowTopY + ItemBoxHeight) > ItemVisibleTopY && rowTopY < ItemVisibleBottomY;

        public static Rectangle ItemBoxRect(int rowTopY, int width) =>
            new(ItemListX, rowTopY, width, ItemBoxHeight);
        public static Vector2 ItemNamePos(int rowTopY) =>
            new(ItemListX + ItemNameOffsetX, rowTopY + ItemTextOffsetY);
        public static Vector2 ItemValuePos(int rowTopY) =>
            new(ItemListX + ItemValueOffsetX, rowTopY + ItemTextOffsetY);

        // ---- HPA-1120 value edit mode ----
        // While the player edits an integer/list value with HT/LT, the selected value is
        // framed by a dark box with up/down triangles instead of the plain value cell,
        // and the footer hint switches to EditInstructionsText.
        public const string EditInstructionsText = "UP/DOWN or HT/LT change value   ENTER/CY or ESC/LC done";
        internal const int ValueEditPadX = 8;
        internal const int ValueEditPadY = 6;
        internal const int ValueEditBorder = 2;
        internal const int ValueEditArrowHeight = 8;
        internal const int ValueEditArrowGap = 2;

        /// <summary>
        /// Frame box around the value being edited: the text bounds grown by the pads,
        /// with the width capped at the value-cell budget (<see cref="ItemValueMaxWidth"/>)
        /// plus both pads so a wide value never paints over the name column or past the
        /// selection cursor.
        /// </summary>
        public static Rectangle ValueEditBoxRect(Vector2 valuePos, Vector2 textSize) =>
            new(
                (int)valuePos.X - ValueEditPadX,
                (int)valuePos.Y - ValueEditPadY,
                System.Math.Min(
                    (int)System.Math.Ceiling(textSize.X) + 2 * ValueEditPadX,
                    ItemValueMaxWidth + 2 * ValueEditPadX),
                (int)System.Math.Ceiling(textSize.Y) + 2 * ValueEditPadY);

        internal static Rectangle UpArrowRect(Rectangle box) =>
            new(
                box.X + (box.Width - (2 * ValueEditArrowHeight - 1)) / 2,
                box.Y - ValueEditArrowGap - ValueEditArrowHeight,
                2 * ValueEditArrowHeight - 1,
                ValueEditArrowHeight);

        internal static Rectangle DownArrowRect(Rectangle box) =>
            new(
                box.X + (box.Width - (2 * ValueEditArrowHeight - 1)) / 2,
                box.Bottom + ValueEditArrowGap,
                2 * ValueEditArrowHeight - 1,
                ValueEditArrowHeight);

        /// <summary>
        /// True when both edit triangles of <paramref name="box"/> fit inside
        /// <see cref="ItemCursorRect"/> (ruling R4′: a tall custom theme font grows the
        /// measured box until the lower arrow would cross the cursor bottom). Drawing
        /// skips the triangles when this is false; tests share the decision so the
        /// drawn set and the expected set can never disagree.
        /// </summary>
        internal static bool ValueEditArrowsFit(Rectangle box) =>
            ItemCursorRect.Contains(UpArrowRect(box)) && ItemCursorRect.Contains(DownArrowRect(box));

        /// <summary>
        /// The 1px rows of the triangle for the edit box <paramref name="box"/>: the
        /// bounds are derived internally (<see cref="UpArrowRect"/> above it when
        /// <paramref name="up"/>, <see cref="DownArrowRect"/> below otherwise) and row
        /// <c>i</c> is <c>2*i+1</c> px wide and centred, with the apex pointing away
        /// from the edit box. The union of the rows is exactly the derived arrow
        /// bounds; drawing and tests share this one formula.
        /// </summary>
        internal static IEnumerable<Rectangle> ArrowRowRects(Rectangle box, bool up)
        {
            var bounds = up ? UpArrowRect(box) : DownArrowRect(box);
            for (int i = 0; i < bounds.Height; i++)
            {
                int width = up ? 2 * i + 1 : 2 * (bounds.Height - 1 - i) + 1;
                yield return new Rectangle(bounds.X + (bounds.Width - width) / 2, bounds.Y + i, width, 1);
            }
        }

        // Description (help) panel — art is white (top) over black (bottom); use both cells.
        public static Rectangle DescriptionPanelRect => new(HelpColumnX, 270, HelpColumnWidth, 360);
        public const int DescriptionTextInsetX = 18;
        public static Vector2 DescriptionTitlePos =>
            new(DescriptionPanelRect.X + DescriptionTextInsetX, 300);   // NX upper region was white (dark default text); themed skins override to light text
        public static Vector2 DescriptionBodyPos =>
            new(DescriptionPanelRect.X + DescriptionTextInsetX, 448);    // black lower region -> light text
        // Text column inside the 280px panel: 18px left inset + 14px right margin = 32.
        public static int DescriptionWrapWidth => DescriptionPanelRect.Width - 32;
        // Minimum origin-to-origin stride between help body lines. The selected face's own
        // LineSpacing wins when it is taller (see DescriptionBodyLineStride), so a larger
        // themed font never overlaps lines or runs below the panel; smaller faces keep
        // this legacy rhythm. This is a floor, not the whole story: glyph ink can be
        // taller than LineSpacing (NotoSerifJP's 〱 spans 36px on a 27px stride), so
        // DescriptionBodyLineOrigins widens individual gaps where consecutive lines'
        // ink would collide and fits the last line by its actual ink bottom.
        public const int DescriptionMinLineHeight = 22;
        // Body line stride on the selected face: its real LineSpacing floored at
        // DescriptionMinLineHeight.
        public static float DescriptionBodyLineStride(IFont font) =>
            System.Math.Max(font.LineSpacing, DescriptionMinLineHeight);

        /// <summary>
        /// Lays out help-body lines inside the description panel's lower region
        /// and returns the draw-origin Y of each line whose ink still fits above the
        /// panel bottom — always a prefix of <paramref name="lines"/>. The caller
        /// passes the FINAL drawable strings (post-wrap, post-clip, post-marker) so
        /// ink that will never be drawn cannot affect the fit. Consecutive
        /// origins are spaced by at least <see cref="DescriptionBodyLineStride"/>,
        /// widened where the previous line's ink bottom and the next line's ink top
        /// would overlap, so glyphs taller than LineSpacing never collide. Faces
        /// without glyph metrics (headless mocks, failed loads) fall back to a
        /// LineSpacing-tall cell per line — the same slot rule the panel always used.
        /// </summary>
        public static IReadOnlyList<float> DescriptionBodyLineOrigins(IFont font, IReadOnlyList<string> lines)
        {
            var origins = new List<float>(lines.Count);
            if (lines.Count == 0)
                return origins;

            var stride = DescriptionBodyLineStride(font);
            var spriteFont = font.SpriteFont;
            var glyphCells = spriteFont?.Glyphs == null ? null : GlyphCells(spriteFont);
            var panelBottom = DescriptionPanelRect.Bottom;

            var y = DescriptionBodyPos.Y;
            var previousInkBottom = 0f;
            for (var i = 0; i < lines.Count; i++)
            {
                var (top, bottom) = glyphCells == null || spriteFont == null
                    ? (0f, stride)
                    : LineInkBounds(glyphCells, spriteFont, lines[i]);
                if (i > 0)
                    y += System.Math.Max(stride, previousInkBottom - top);
                if (y + bottom > panelBottom)
                    break;
                origins.Add(y);
                previousInkBottom = bottom;
            }
            return origins;
        }

        // Per-glyph vertical ink bounds relative to the line's draw origin — SpriteBatch
        // emits each glyph quad at position + Cropping.Y sized BoundsInTexture.Height,
        // so a glyph's ink is Cropping.Y .. Cropping.Y + BoundsInTexture.Height. Every
        // character-map entry is a key (HasInk=false for zero-area atlas cells, which
        // draw nothing but still count as "supported" for whitespace resolution).
        // Cached per SpriteFont: the baked NotoSerifJP face alone carries ~22k glyphs,
        // far too heavy to rescan every frame.
        private static readonly ConditionalWeakTable<SpriteFont, Dictionary<char, GlyphCell>> s_glyphCells = new();

        private readonly record struct GlyphCell(float Top, float Bottom, bool HasInk);

        private static Dictionary<char, GlyphCell> GlyphCells(SpriteFont font) =>
            s_glyphCells.GetValue(font, static f =>
            {
                var cells = new Dictionary<char, GlyphCell>(f.Glyphs.Length);
                foreach (var glyph in f.Glyphs)
                {
                    var hasInk = glyph.BoundsInTexture.Width > 0 && glyph.BoundsInTexture.Height > 0;
                    cells[glyph.Character] = hasInk
                        ? new GlyphCell(glyph.Cropping.Y, glyph.Cropping.Y + glyph.BoundsInTexture.Height, true)
                        : new GlyphCell(0f, 0f, false);
                }
                return cells;
            });

        private static (float Top, float Bottom) LineInkBounds(
            IReadOnlyDictionary<char, GlyphCell> cells,
            SpriteFont font, string text)
        {
            // Mirror SpriteBatch.DrawString's pen advance and glyph resolution:
            // '\n' drops a row by LineSpacing, '\r' is ignored entirely, and every
            // other character resolves through SpriteFont.GetGlyphIndexOrDefault —
            // exact char, then opposite case, then the default glyph.
            float top = float.MaxValue, bottom = float.MinValue, rowOffset = 0f;
            foreach (var c in text)
            {
                if (c == '\n')
                {
                    rowOffset += font.LineSpacing;
                    continue;
                }
                if (c == '\r')
                    continue;
                // A whitespace char the face maps itself (e.g. NotoSerifJP's space,
                // which parks a stray atlas texel far below the baseline) draws a
                // blank cell — no ink. Unsupported whitespace resolves to the
                // default glyph and draws it, so its ink must count.
                if (char.IsWhiteSpace(c) && cells.ContainsKey(c))
                    continue;
                if (!TryResolveInk(cells, font, c, out var ink))
                    continue;
                var glyphTop = rowOffset + ink.Top;
                var glyphBottom = rowOffset + ink.Bottom;
                top = System.Math.Min(top, glyphTop);
                bottom = System.Math.Max(bottom, glyphBottom);
            }
            // A line with no resolvable ink (empty or all-blank) is treated as
            // zero-height: it can neither collide nor push siblings apart.
            return top <= bottom ? (top, bottom) : (0f, 0f);
        }

        private static bool TryResolveInk(
            IReadOnlyDictionary<char, GlyphCell> cells,
            SpriteFont font, char c, out (float Top, float Bottom) ink)
        {
            ink = default;
            if (!TryResolveCell(cells, font, c, out var cell) || !cell.HasInk)
                return false;
            ink = (cell.Top, cell.Bottom);
            return true;
        }

        // SpriteFont.GetGlyphIndexOrDefault: exact character, then the opposite
        // case (Char.IsUpper ? ToLower : ToUpper — same culture-sensitive calls the
        // renderer makes), then the font's default glyph resolved the same way.
        private static bool TryResolveCell(
            IReadOnlyDictionary<char, GlyphCell> cells,
            SpriteFont font, char c, out GlyphCell cell)
        {
            if (TryExactOrCase(cells, c, out cell))
                return true;
            var fallback = font.DefaultCharacter;
            return fallback.HasValue && TryExactOrCase(cells, fallback.Value, out cell);
        }

        private static bool TryExactOrCase(
            IReadOnlyDictionary<char, GlyphCell> cells, char c, out GlyphCell cell)
        {
            if (cells.TryGetValue(c, out cell))
                return true;
            var alternate = char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c);
            return cells.TryGetValue(alternate, out cell);
        }
    }
}
