using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.UI;

[Trait("Category", "Unit")]
public class ConfigUILayoutTests
{
    private static Mock<IFont> FontWithLineSpacing(float lineSpacing)
    {
        var font = new Mock<IFont>();
        font.SetupGet(f => f.LineSpacing).Returns(lineSpacing);
        return font;
    }

    // Headless stubs built via GetUninitializedObject have null internal
    // glyph arrays; layout helpers must take their measured/stride fallback
    // instead of dereferencing Glyphs.
    private static Mock<IFont> FontWithUninitializedSpriteFont()
    {
        var spriteFont = (SpriteFont)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
        var font = new Mock<IFont>();
        font.SetupGet(f => f.SpriteFont).Returns(spriteFont);
        font.SetupGet(f => f.LineSpacing).Returns(14f);
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(100f, 20f));
        return font;
    }

    [Fact]
    public void Panels_ShouldMatchDerivedColumnGeometry()
    {
        Assert.Equal(new Rectangle(0, 0, 1280, 720), ConfigUILayout.BackgroundRect);
        Assert.Equal(new Rectangle(100, 105, 1080, 585), ConfigUILayout.InnerBoardBorderRect);
        Assert.Equal(new Rectangle(104, 109, 1072, 577), ConfigUILayout.InnerBoardRect);
        Assert.Equal(new Rectangle(0, 0, 1280, 105), ConfigUILayout.HeaderRect);
        Assert.Equal(new Rectangle(0, 690, 1280, 30), ConfigUILayout.FooterRect);
        Assert.Equal(new Rectangle(125, 140, 180, 172), ConfigUILayout.MenuPanelRect);
        Assert.Equal(new Rectangle(309, 109, 18, 577), ConfigUILayout.ItemBarRect);
        Assert.Equal(new Rectangle(885, 270, 280, 360), ConfigUILayout.DescriptionPanelRect);
    }

    [Fact]
    public void InnerBoard_ShouldSitBetweenHeaderAndFooterInsideBorder()
    {
        // The inner board fill is fully contained by its border, and the border spans exactly the
        // working band between the header (bottom=105) and footer (top=690) so it fully backs the
        // scrolling item list (which is visible across that whole band).
        Assert.True(ConfigUILayout.InnerBoardBorderRect.Contains(ConfigUILayout.InnerBoardRect));
        Assert.True(ConfigUILayout.InnerBoardBorderRect.Top >= ConfigUILayout.HeaderRect.Bottom);
        Assert.True(ConfigUILayout.InnerBoardBorderRect.Bottom <= ConfigUILayout.FooterRect.Top);
    }

    [Fact]
    public void Columns_ShouldBeDerivedFromBoardInsetWidthsAndGaps()
    {
        // The column origins chain off the board inset + column widths + gaps, so the four
        // columns tile the board's inner width with a 15px right remainder.
        Assert.Equal(100 + 25, ConfigUILayout.MenuColumnX);
        Assert.Equal(ConfigUILayout.MenuColumnX + ConfigUILayout.MenuColumnWidth + ConfigUILayout.MenuDividerGap,
            ConfigUILayout.DividerColumnX);
        Assert.Equal(ConfigUILayout.DividerColumnX + ConfigUILayout.DividerWidth + ConfigUILayout.DividerItemGap,
            ConfigUILayout.ItemListX);
        Assert.Equal(ConfigUILayout.ItemListX + ConfigUILayout.ItemColumnWidth + ConfigUILayout.ItemHelpGap,
            ConfigUILayout.HelpColumnX);
        Assert.Equal(125, ConfigUILayout.MenuColumnX);
        Assert.Equal(309, ConfigUILayout.DividerColumnX);
        Assert.Equal(335, ConfigUILayout.ItemListX);
        Assert.Equal(885, ConfigUILayout.HelpColumnX);
    }

    [Fact]
    public void Columns_ShouldBeDisjointAndContainedInTheBoard()
    {
        // Menu, divider, the full item column envelope (item box plus the cursor's left
        // overhang) and help must not overlap each other and must all sit inside the board.
        var board = ConfigUILayout.InnerBoardRect;
        var menu = ConfigUILayout.MenuPanelRect;
        var divider = ConfigUILayout.ItemBarRect;
        var itemEnvelope = ConfigUILayout.ItemListClipRect;
        var help = ConfigUILayout.DescriptionPanelRect;

        Assert.True(board.Contains(menu), "menu panel escapes the board");
        Assert.True(board.Contains(divider), "divider escapes the board");
        Assert.True(board.Contains(itemEnvelope), "item column envelope escapes the board");
        Assert.True(board.Contains(help), "help panel escapes the board");

        // Pairwise horizontal separation (all four share the board's vertical band).
        Assert.True(menu.Right <= divider.Left, "menu overlaps the divider");
        Assert.True(divider.Right <= itemEnvelope.Left, "divider overlaps the item envelope");
        Assert.True(itemEnvelope.Right <= help.Left, "item envelope overlaps help");
        Assert.True(menu.Right <= itemEnvelope.Left, "menu overlaps the item envelope");
        Assert.True(menu.Right <= help.Left, "menu overlaps help");
        Assert.True(divider.Right <= help.Left, "divider overlaps help");
        Assert.False(menu.Intersects(divider));
        Assert.False(menu.Intersects(itemEnvelope));
        Assert.False(menu.Intersects(help));
        Assert.False(divider.Intersects(itemEnvelope));
        Assert.False(divider.Intersects(help));
        Assert.False(itemEnvelope.Intersects(help));
    }

    [Fact]
    public void ItemBar_ShouldBeConfinedToTheBoardVerticalBand()
    {
        // The divider is 18px wide and spans only the board's vertical band — not the
        // full 720px screen it was authored for.
        var bar = ConfigUILayout.ItemBarRect;
        Assert.Equal(18, bar.Width);
        Assert.True(bar.Top >= ConfigUILayout.InnerBoardRect.Top);
        Assert.True(bar.Bottom <= ConfigUILayout.InnerBoardRect.Bottom);
        Assert.True(bar.Bottom - bar.Top < ConfigUILayout.ScreenHeight);
    }

    [Fact]
    public void MenuCursorRect_ShouldStepBy32AndStayInsideMenuPanel()
    {
        for (int i = 0; i < 3; i++)
        {
            var cursor = ConfigUILayout.MenuCursorRect(i);
            Assert.True(ConfigUILayout.MenuPanelRect.Contains(cursor),
                $"menu cursor {i} escapes the menu panel");
        }
        Assert.Equal(new Rectangle(130, 148, 170, 32), ConfigUILayout.MenuCursorRect(0));
        Assert.Equal(new Rectangle(130, 180, 170, 32), ConfigUILayout.MenuCursorRect(1));
        Assert.Equal(new Rectangle(130, 212, 170, 32), ConfigUILayout.MenuCursorRect(2));
    }

    [Fact]
    public void MenuLabelCenterX_ShouldBePanelCenter()
    {
        Assert.Equal(215, ConfigUILayout.MenuLabelCenterX);
        var panelCenterX = ConfigUILayout.MenuPanelRect.X + ConfigUILayout.MenuPanelRect.Width / 2;
        Assert.Equal(ConfigUILayout.MenuLabelCenterX, panelCenterX);
    }

    [Fact]
    public void ItemCursorRect_ShouldOverhangItemBoxAndStayInsideItemEnvelope()
    {
        // Intended intersection, not disjointness: the cursor is 7px narrower-offset — it
        // starts left of the item box and overlays the focused row.
        var cursor = ConfigUILayout.ItemCursorRect;
        var envelope = ConfigUILayout.ItemListClipRect;
        var focusedBox = ConfigUILayout.ItemBoxRect(ConfigUILayout.ItemFocusRowTopY,
            ConfigUILayout.ItemBoxNormalWidth);

        Assert.Equal(7, ConfigUILayout.ItemListX - cursor.X);   // left overhang
        Assert.True(cursor.Intersects(focusedBox), "cursor must overlay the focused row");
        Assert.True(cursor.Left < focusedBox.Left, "cursor should extend left of the item box");
        Assert.True(envelope.Contains(cursor), "item cursor escapes the item envelope");
        Assert.True(cursor.Top >= envelope.Top && cursor.Bottom <= envelope.Bottom,
            "item cursor escapes the board band");
    }

    [Fact]
    public void RowTopY_ShouldCenterSelectedItemWhenSettled()
    {
        // p == selected index -> that row sits at the focus row.
        Assert.Equal(189, ConfigUILayout.RowTopY(3, 3.0));
        Assert.Equal(189, ConfigUILayout.RowTopY(0, 0.0));
    }

    [Fact]
    public void RowTopY_ShouldStepByStride()
    {
        Assert.Equal(189 + 67, ConfigUILayout.RowTopY(4, 3.0));
        Assert.Equal(189 - 67, ConfigUILayout.RowTopY(2, 3.0));
    }

    [Theory]
    [InlineData(189, true)]    // focus row
    [InlineData(690, false)]   // top at footer edge -> below band
    [InlineData(-213, false)]  // far above -> hidden behind header
    [InlineData(60, true)]     // top above header bottom but box still intrudes band
    public void IsRowVisible_ShouldGateOnVisibleBand(int rowTopY, bool expected)
    {
        Assert.Equal(expected, ConfigUILayout.IsRowVisible(rowTopY));
    }

    [Fact]
    public void ItemListClipRect_ShouldContainVisiblePartialRows()
    {
        // Rows near the scroll extremes pass IsRowVisible with boxes that cross the board
        // band; the scissor must contain their *visible* (clipped) portion — assert the
        // intersection of each borderline row box with the clip rect, not the raw
        // offscreen rectangle.
        var clip = ConfigUILayout.ItemListClipRect;
        var board = ConfigUILayout.InnerBoardRect;

        // Top edge: a row whose box starts above the board band but still shows a sliver
        // inside the clip (box bottom 110 vs clip top 109 -> 1px of visible ink).
        int topRow = 30;
        Assert.True(ConfigUILayout.IsRowVisible(topRow));
        var topBox = ConfigUILayout.ItemBoxRect(topRow, ConfigUILayout.ItemBoxNormalWidth);
        Assert.True(topBox.Top < clip.Top, "top row box should cross the clip's top edge");
        var topVisible = Rectangle.Intersect(topBox, clip);
        Assert.False(topVisible.IsEmpty);
        Assert.True(clip.Contains(topVisible));
        Assert.True(board.Contains(topVisible));

        // Bottom edge: a row whose box ends below the board band (box top 685 vs clip
        // bottom 686 -> 1px of visible ink).
        int bottomRow = 685;
        Assert.True(ConfigUILayout.IsRowVisible(bottomRow));
        var bottomBox = ConfigUILayout.ItemBoxRect(bottomRow, ConfigUILayout.ItemBoxNormalWidth);
        Assert.True(bottomBox.Bottom > clip.Bottom, "bottom row box should cross the clip's bottom edge");
        var bottomVisible = Rectangle.Intersect(bottomBox, clip);
        Assert.False(bottomVisible.IsEmpty);
        Assert.True(clip.Contains(bottomVisible));
        Assert.True(board.Contains(bottomVisible));

        // A row passing IsRowVisible but poking only into the 4px frame ring above the
        // inner board clips to nothing — the scissor, not the row gate, owns that edge.
        int ringOnlyRow = ConfigUILayout.ItemVisibleTopY - ConfigUILayout.ItemBoxHeight + 1; // 26
        Assert.True(ConfigUILayout.IsRowVisible(ringOnlyRow));
        Assert.True(Rectangle.Intersect(
            ConfigUILayout.ItemBoxRect(ringOnlyRow, ConfigUILayout.ItemBoxNormalWidth), clip).IsEmpty);

        // Fully off-band rows contribute nothing.
        int hiddenRow = ConfigUILayout.ItemVisibleBottomY; // 690
        Assert.False(ConfigUILayout.IsRowVisible(hiddenRow));
    }

    [Fact]
    public void ItemBoxAndTextPositions_ShouldMatchItemColumnGeometry()
    {
        Assert.Equal(new Rectangle(335, 189, 538, 80), ConfigUILayout.ItemBoxRect(189, ConfigUILayout.ItemBoxNormalWidth));
        Assert.Equal(new Vector2(355, 213), ConfigUILayout.ItemNamePos(189));
        Assert.Equal(new Vector2(605, 213), ConfigUILayout.ItemValuePos(189));
        Assert.Equal(new Rectangle(328, 193, 497, 68), ConfigUILayout.ItemCursorRect);
        Assert.Equal(new Rectangle(328, 109, 545, 577), ConfigUILayout.ItemListClipRect);
    }

    [Fact]
    public void ItemTextBudgets_ShouldFitInsideNormalAndSelectedCells()
    {
        // Name text: starts at the name offset and must end before the value column
        // (the budget already carries the 8px name→value gap).
        var nameLeft = ConfigUILayout.ItemListX + ConfigUILayout.ItemNameOffsetX;
        var nameRight = nameLeft + ConfigUILayout.ItemNameMaxWidth;
        var valueLeft = ConfigUILayout.ItemListX + ConfigUILayout.ItemValueOffsetX;
        Assert.True(nameRight <= valueLeft - 8,
            "name budget should stay clear of the value column");

        // Value text: starts at the value offset and must end inside the value cell on
        // BOTH the normal box (right edge ItemListX+538) and the selected cursor
        // (right edge ItemListX+490) — the cursor is the tighter bound.
        var valueRight = valueLeft + ConfigUILayout.ItemValueMaxWidth;
        var cursorRight = ConfigUILayout.ItemCursorRect.Right;
        var boxRight = ConfigUILayout.ItemListX + ConfigUILayout.ItemBoxNormalWidth;
        Assert.True(valueRight <= cursorRight, "value budget escapes the selected cursor cell");
        Assert.True(valueRight <= boxRight, "value budget escapes the normal box cell");
        Assert.True(valueRight < ConfigUILayout.HelpColumnX,
            "value text must stay clear of the help column");
    }

    [Fact]
    public void DescriptionTitleAndBody_ShouldSitOnCorrectArtCells()
    {
        // Title on the white upper region; body on the black lower region.
        Assert.Equal(new Vector2(903, 300), ConfigUILayout.DescriptionTitlePos);
        Assert.Equal(new Vector2(903, 448), ConfigUILayout.DescriptionBodyPos);
        Assert.Equal(248, ConfigUILayout.DescriptionWrapWidth);
        // A face at the 22px floor keeps the legacy 8-line cap.
        var floorFont = FontWithLineSpacing(ConfigUILayout.DescriptionMinLineHeight);
        var floorOrigins = DescriptionOrigins(floorFont.Object, 16);
        Assert.Equal(8, floorOrigins.Count);
        // The last body line's ink must still end inside the panel.
        var panel = ConfigUILayout.DescriptionPanelRect;
        Assert.True(floorOrigins[^1] + ConfigUILayout.DescriptionBodyLineStride(floorFont.Object)
            <= panel.Bottom);
        Assert.True(ConfigUILayout.DescriptionBodyPos.Y > ConfigUILayout.DescriptionTitlePos.Y);
        // Both text runs share the panel's text column and stay inside the panel's right edge.
        Assert.True(ConfigUILayout.DescriptionTitlePos.X >= panel.X);
        Assert.True(ConfigUILayout.DescriptionTitlePos.X + ConfigUILayout.DescriptionWrapWidth <= panel.Right);
        Assert.True(ConfigUILayout.DescriptionBodyPos.X + ConfigUILayout.DescriptionWrapWidth <= panel.Right);
    }

    [Fact]
    public void DescriptionBodyMetrics_ShouldDeriveStrideAndLineCapFromTheFace()
    {
        // The selected face's real LineSpacing drives the minimum origin stride and
        // the fitted-line count: a taller themed font gets a wider stride and fewer
        // origins so its lines can never overlap or extend below the panel, while a
        // face at or below the 22px floor keeps the legacy rhythm. Mock faces carry
        // no glyph metrics, so each line occupies a full stride-tall cell.
        var shortFont = FontWithLineSpacing(14f);
        Assert.Equal((float)ConfigUILayout.DescriptionMinLineHeight,
            ConfigUILayout.DescriptionBodyLineStride(shortFont.Object));
        var shortOrigins = DescriptionOrigins(shortFont.Object, 16);
        Assert.Equal(8, shortOrigins.Count);

        var tallFont = FontWithLineSpacing(44f);
        Assert.Equal(44f, ConfigUILayout.DescriptionBodyLineStride(tallFont.Object));
        var tallOrigins = DescriptionOrigins(tallFont.Object, 16);
        Assert.Equal(4, tallOrigins.Count);
        Assert.True(tallOrigins.Count < shortOrigins.Count,
            "tall face must fit fewer lines than the floor stride");
        // Every fitted origin — including the last — must end its cell inside the panel bottom.
        Assert.True(tallOrigins[^1] + ConfigUILayout.DescriptionBodyLineStride(tallFont.Object)
            <= ConfigUILayout.DescriptionPanelRect.Bottom);
    }

    [Fact]
    public void DescriptionBodyLineOrigins_WithRealNotoSerifJPAndTallGlyph_ShouldWidenGapsByInkBounds()
    {
        // The baked 14px NotoSerifJP face gives 〱 a 36px ink span (-3..+33) on a 27px
        // LineSpacing — consecutive tall-glyph lines would overlap at the plain stride,
        // so origins must widen to the ink gap while ordinary pairs keep the stride.
        var spriteFont = LoadRealSpriteFont("NotoSerifJP");
        var font = new ManagedFont(spriteFont, "NotoSerifJP", 14);
        var tall = spriteFont.GetGlyphs()['〱'];
        var tallTop = tall.Cropping.Y;
        var tallBottom = tall.Cropping.Y + tall.BoundsInTexture.Height;
        Assert.True(tallBottom - tallTop > spriteFont.LineSpacing,
            "test premise: 〱 ink must exceed the face's LineSpacing");

        var lines = new[] { "〱", "〱", "abc" };
        var origins = ConfigUILayout.DescriptionBodyLineOrigins(font, lines);

        Assert.Equal(3, origins.Count);
        Assert.Equal(ConfigUILayout.DescriptionBodyPos.Y, origins[0], 3);
        // 〱 over 〱: the gap must cover bottom(〱) - top(〱) = the glyph's full ink
        // height, which exceeds LineSpacing.
        Assert.Equal(tallBottom - tallTop, origins[1] - origins[0], 3);
        Assert.True(origins[1] - origins[0] > spriteFont.LineSpacing);
        // 〱 over ordinary text: the ink gap is smaller than the stride, so the
        // minimum rhythm wins and the origins return to LineSpacing spacing.
        var abc = InkBounds(spriteFont, "abc");
        Assert.Equal(System.Math.Max((float)spriteFont.LineSpacing, tallBottom - abc.Top),
            origins[2] - origins[1], 3);
        // No pair of consecutive lines may overlap: previous ink bottom must not
        // cross the next line's ink top.
        var extents = lines.Select(l => InkBounds(spriteFont, l)).ToList();
        for (var i = 0; i + 1 < origins.Count; i++)
        {
            Assert.True(origins[i] + extents[i].Bottom <= origins[i + 1] + extents[i + 1].Top + 0.01f,
                $"body lines {i}/{i + 1} ink overlaps");
        }
        // Every fitted line's ink bottom stays inside the panel.
        var panelBottom = ConfigUILayout.DescriptionPanelRect.Bottom;
        for (var i = 0; i < origins.Count; i++)
            Assert.True(origins[i] + extents[i].Bottom <= panelBottom + 0.01f,
                $"body line {i} ink escapes the panel bottom");
    }

    [Fact]
    public void DescriptionBodyLineOrigins_WithRealNotoSerifJP48_ShouldFitSecondLineByInkBottom()
    {
        // The supported 48px Noto face has LineSpacing=92, so the old full-stride
        // slot rule allowed exactly one body line even though a second line's ink
        // ends well inside the panel. Fitting by actual ink bottom must admit it.
        var spriteFont = LoadRealSpriteFont("NotoSerifJP-48");
        var font = new ManagedFont(spriteFont, "NotoSerifJP-48", 48);
        var lines = ConfigStage.WrapText(font,
                "Selects how notes are presented during gameplay.",
                ConfigUILayout.DescriptionWrapWidth)
            .ToList();
        Assert.True(lines.Count >= 3, "test premise: description must wrap past two lines");

        var origins = ConfigUILayout.DescriptionBodyLineOrigins(font, lines);

        Assert.True(origins.Count >= 2,
            "the second line's ink fits inside the panel and must be drawn");
        var panelBottom = ConfigUILayout.DescriptionPanelRect.Bottom;
        for (var i = 0; i < origins.Count; i++)
        {
            var extent = InkBounds(spriteFont, lines[i]);
            Assert.True(origins[i] + extent.Bottom <= panelBottom + 0.01f,
                $"body line {i} ink escapes the panel bottom");
            if (i > 0)
            {
                var previous = InkBounds(spriteFont, lines[i - 1]);
                Assert.True(origins[i] - origins[i - 1]
                    >= ConfigUILayout.DescriptionBodyLineStride(font) - 0.01f,
                    $"body lines {i - 1}/{i} closer than the face stride");
                Assert.True(origins[i - 1] + previous.Bottom
                    <= origins[i] + extent.Top + 0.01f,
                    $"body lines {i - 1}/{i} ink overlaps");
            }
        }
    }

    [Fact]
    public void DescriptionBodyLineOrigins_WithRealNotoSerifJP_ShouldResolveOppositeCaseBeforeDefault()
    {
        // NotoSerifJP maps 'ß' (U+00DF) but not capital 'ẞ' (U+1E9E, outside the baked
        // ranges): SpriteFont resolves the missing capital through its opposite case and
        // draws ß — ink 6..23, bottom 23 — not the default '*' (ink 6..15, bottom 15).
        // Six 'a' lines land the probe at y=610 where ß's ink bottom (633) escapes the
        // panel but *'s (625) would not, so the fitted count proves which glyph bounded
        // the line.
        var spriteFont = LoadRealSpriteFont("NotoSerifJP");
        var font = new ManagedFont(spriteFont, "NotoSerifJP", 14);
        Assert.False(spriteFont.GetGlyphs().ContainsKey('ẞ'), "test premise: ẞ must be unmapped");
        Assert.True(spriteFont.GetGlyphs().ContainsKey('ß'), "test premise: ß must be mapped");

        var lines = Enumerable.Repeat("a", 6).Append("ẞ").Append("z").ToList();
        var origins = ConfigUILayout.DescriptionBodyLineOrigins(font, lines);

        Assert.Equal(6, origins.Count);
        // Control: the directly mapped ß resolves identically.
        var control = ConfigUILayout.DescriptionBodyLineOrigins(font,
            Enumerable.Repeat("a", 6).Append("ß").Append("z").ToList());
        Assert.Equal(origins.Count, control.Count);
    }

    [Fact]
    public void DescriptionBodyLineOrigins_WithRealNotoSerifJP_ShouldCountUnsupportedWhitespaceAsDefaultGlyph()
    {
        // '\t' is not in the face's character map, so the renderer resolves it to
        // the default '*' (ink 6..15) and draws an asterisk — its ink must bound the
        // line. Skipping it wholesale would give the line zero height and widen the
        // gap after 〱 to 33 instead of the 27 stride.
        var spriteFont = LoadRealSpriteFont("NotoSerifJP");
        var font = new ManagedFont(spriteFont, "NotoSerifJP", 14);
        Assert.False(spriteFont.GetGlyphs().ContainsKey('\t'), "test premise: tab must be unmapped");

        var lines = new[] { "〱", "\t", "x" };
        var origins = ConfigUILayout.DescriptionBodyLineOrigins(font, lines);

        Assert.Equal(3, origins.Count);
        var stride = ConfigUILayout.DescriptionBodyLineStride(font);
        Assert.Equal(stride, origins[1] - origins[0], 3);
        Assert.Equal(stride, origins[2] - origins[1], 3);
        // And every line's renderer-resolved ink stays inside the panel.
        var panelBottom = ConfigUILayout.DescriptionPanelRect.Bottom;
        for (var i = 0; i < origins.Count; i++)
        {
            var extent = InkBounds(spriteFont, lines[i]);
            Assert.True(origins[i] + extent.Bottom <= panelBottom + 0.01f,
                $"body line {i} ink escapes the panel bottom");
        }
    }

    [Fact]
    public void DescriptionBodyLineOrigins_WithRealNotoSerifJP_ShouldKeepSupportedSpaceNonInk()
    {
        // The face maps ' ' itself (with a stray atlas texel at inkY 48..49 far below
        // the baseline): it draws a blank cell, so it must not bound the line. If it
        // counted, "a b" would bottom out at 49 and push the next origin out to a
        // 37px gap instead of the 27px stride.
        var spriteFont = LoadRealSpriteFont("NotoSerifJP");
        var font = new ManagedFont(spriteFont, "NotoSerifJP", 14);
        Assert.True(spriteFont.GetGlyphs().ContainsKey(' '), "test premise: space must be mapped");

        var lines = new[] { "〱", "a b", "x" };
        var origins = ConfigUILayout.DescriptionBodyLineOrigins(font, lines);

        Assert.Equal(3, origins.Count);
        var stride = ConfigUILayout.DescriptionBodyLineStride(font);
        Assert.Equal(stride, origins[1] - origins[0], 3);
        Assert.Equal(stride, origins[2] - origins[1], 3);
        var spaceLine = InkBounds(spriteFont, "a b");
        Assert.True(spaceLine.Bottom < 30, "test premise: supported space must not bound the line");
    }

    [Fact]
    public void DescriptionBodyLineOrigins_WithUninitializedSpriteFont_ShouldFallBackToStrideCells()
    {
        var font = FontWithUninitializedSpriteFont();

        var origins = DescriptionOrigins(font.Object, 3);

        var stride = ConfigUILayout.DescriptionBodyLineStride(font.Object);
        Assert.Equal(3, origins.Count);
        Assert.Equal(ConfigUILayout.DescriptionBodyPos.Y, origins[0], 3);
        Assert.Equal(stride, origins[1] - origins[0], 3);
        Assert.Equal(stride, origins[2] - origins[1], 3);
    }

    [Fact]
    public void ResolveInstructionsDrawPosition_WithUninitializedSpriteFont_ShouldFallBackToMeasuredHeight()
    {
        var font = FontWithUninitializedSpriteFont();

        var position = ConfigUILayout.ResolveInstructionsDrawPosition(font.Object, "text");

        Assert.NotNull(position);
        Assert.Equal(ConfigUILayout.InstructionsPos.X, position.Value.X, 3);
        Assert.Equal(ConfigUILayout.InstructionsPos.Y, position.Value.Y, 3);
    }

    private static SpriteFont LoadRealSpriteFont(string assetName) =>
        SpriteFontXnb.ReadSpriteFont(
            Path.Combine(AppContext.BaseDirectory, "Content", assetName + ".xnb"));

    private static List<float> DescriptionOrigins(IFont font, int lineCount) =>
        ConfigUILayout.DescriptionBodyLineOrigins(font,
            Enumerable.Repeat("line", lineCount).ToList()).ToList();

    // Test-side oracle for a line's vertical ink extent, computed straight from the
    // SpriteFont's public glyph metrics the same way SpriteBatch.DrawString places
    // quads (position + Cropping.Y, sized BoundsInTexture.Height; '\n' advances
    // LineSpacing, '\r' is ignored). Glyph resolution mirrors
    // SpriteFont.GetGlyphIndexOrDefault — exact char, opposite case, then the
    // default glyph — and whitespace the face maps itself stays non-ink while
    // unsupported whitespace resolves to the default glyph and counts. Kept
    // independent of ConfigUILayout's cached table so the assertions verify the
    // layout against the renderer's own semantics.
    private static (float Top, float Bottom) InkBounds(SpriteFont font, string text)
    {
        var glyphs = font.GetGlyphs();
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
            if (char.IsWhiteSpace(c) && glyphs.ContainsKey(c))
                continue;
            if (!TryResolveGlyph(glyphs, font, c, out var glyph))
                continue;
            if (glyph.BoundsInTexture.Width <= 0 || glyph.BoundsInTexture.Height <= 0)
                continue;
            top = Math.Min(top, rowOffset + glyph.Cropping.Y);
            bottom = Math.Max(bottom, rowOffset + glyph.Cropping.Y + glyph.BoundsInTexture.Height);
        }
        return top <= bottom ? (top, bottom) : (0f, 0f);
    }

    private static bool TryResolveGlyph(
        IReadOnlyDictionary<char, SpriteFont.Glyph> glyphs, SpriteFont font, char c,
        out SpriteFont.Glyph glyph)
    {
        if (TryExactOrCase(glyphs, c, out glyph))
            return true;
        var fallback = font.DefaultCharacter;
        return fallback.HasValue && TryExactOrCase(glyphs, fallback.Value, out glyph);
    }

    private static bool TryExactOrCase(
        IReadOnlyDictionary<char, SpriteFont.Glyph> glyphs, char c, out SpriteFont.Glyph glyph)
    {
        if (glyphs.TryGetValue(c, out glyph))
            return true;
        var alternate = char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c);
        return glyphs.TryGetValue(alternate, out glyph);
    }

    [Fact]
    public void ImportStatusPos_ShouldSitInsideItemColumnOnBoardBand()
    {
        var pos = ConfigUILayout.ImportStatusPos;
        Assert.True(pos.X >= ConfigUILayout.ItemListClipRect.Left);
        Assert.True(pos.X < ConfigUILayout.HelpColumnX);
        Assert.True(pos.Y > ConfigUILayout.InnerBoardRect.Top && pos.Y < ConfigUILayout.InnerBoardRect.Bottom);
        Assert.Equal(ConfigUILayout.ItemListX + ConfigUILayout.ItemNameOffsetX, pos.X);
    }

    [Fact]
    public void InstructionsPosition_ShouldKeepDescendersInsideTheFrame()
    {
        Assert.Equal(new Vector2(16, 692), ConfigUILayout.InstructionsPos);
    }

    // ---- HPA-1120 value edit mode layout ----

    [Fact]
    public void ValueEditBoxRect_ShouldPadTextAndCapWidth()
    {
        var valuePos = new Vector2(605, 213);

        var box = ConfigUILayout.ValueEditBoxRect(valuePos, new Vector2(100, 15));

        Assert.Equal(
            new Rectangle(
                605 - ConfigUILayout.ValueEditPadX,
                213 - ConfigUILayout.ValueEditPadY,
                100 + 2 * ConfigUILayout.ValueEditPadX,
                15 + 2 * ConfigUILayout.ValueEditPadY),
            box);

        // A value wider than the cell budget is capped at ItemValueMaxWidth + both pads;
        // the box still grows rightward from the padded left edge.
        var capped = ConfigUILayout.ValueEditBoxRect(valuePos, new Vector2(10000, 15));
        Assert.Equal(ConfigUILayout.ItemValueMaxWidth + 2 * ConfigUILayout.ValueEditPadX, capped.Width);
        Assert.Equal(box.X, capped.X);
        Assert.Equal(box.Y, capped.Y);
    }

    [Fact]
    public void ValueEditBox_AndArrows_AtFocusRow_ShouldStayInsideCursorAndClearOfNameColumn()
    {
        // Widest possible value (the full ItemValueMaxWidth budget) at the focus row,
        // measured with the real NotoSerifJP line height: the box and both triangles
        // must stay inside the selection cursor and the item-list clip, and the box
        // must clear the name column.
        var spriteFont = LoadRealSpriteFont("NotoSerifJP");
        Assert.Equal(27f, spriteFont.LineSpacing); // test premise: the real NotoSerifJP line height
        var valuePos = ConfigUILayout.ItemValuePos(ConfigUILayout.ItemFocusRowTopY);
        var textSize = new Vector2(ConfigUILayout.ItemValueMaxWidth, spriteFont.LineSpacing);

        var box = ConfigUILayout.ValueEditBoxRect(valuePos, textSize);
        var up = ConfigUILayout.UpArrowRect(box);
        var down = ConfigUILayout.DownArrowRect(box);

        Assert.True(
            box.Left >= ConfigUILayout.ItemListX + ConfigUILayout.ItemNameOffsetX + ConfigUILayout.ItemNameMaxWidth,
            "edit box must clear the name column");
        Assert.True(ConfigUILayout.ItemCursorRect.Contains(box), "edit box escapes the selection cursor");
        Assert.True(ConfigUILayout.ItemCursorRect.Contains(up), "up triangle escapes the selection cursor");
        Assert.True(ConfigUILayout.ItemCursorRect.Contains(down), "down triangle escapes the selection cursor");
        Assert.True(ConfigUILayout.ItemListClipRect.Contains(box), "edit box escapes the item-list clip");
        Assert.True(ConfigUILayout.ItemListClipRect.Contains(up), "up triangle escapes the item-list clip");
        Assert.True(ConfigUILayout.ItemListClipRect.Contains(down), "down triangle escapes the item-list clip");
    }

    [Fact]
    public void ValueEditArrowsFit_ShouldAcceptBundledGeometryAndRejectLowerArrowOverflow()
    {
        // Ruling R4′: the shared draw/test decision — the bundled 27px line height leaves
        // room for both triangles inside the selection cursor; a tall value font's box
        // pushes the lower arrow past the cursor bottom and must report false.
        var valuePos = ConfigUILayout.ItemValuePos(ConfigUILayout.ItemFocusRowTopY);

        var bundled = ConfigUILayout.ValueEditBoxRect(valuePos, new Vector2(100, 27f));
        Assert.True(ConfigUILayout.ItemCursorRect.Contains(ConfigUILayout.DownArrowRect(bundled)));
        Assert.True(ConfigUILayout.ValueEditArrowsFit(bundled));

        var tall = ConfigUILayout.ValueEditBoxRect(valuePos, new Vector2(100, 48f));
        Assert.False(ConfigUILayout.ValueEditArrowsFit(tall));
        Assert.False(
            ConfigUILayout.ItemCursorRect.Contains(ConfigUILayout.DownArrowRect(tall)),
            "test premise: the tall box's lower arrow exceeds the cursor");
    }

    [Fact]
    public void ArrowRowRects_ShouldFillExactlyTheArrowBounds()
    {
        // The helper takes the EDIT box (ValueEditBoxRect output) and derives the
        // triangle bounds itself; the union of its rows must be exactly the
        // UpArrowRect/DownArrowRect of that same edit box.
        var box = new Rectangle(100, 200, 120, ConfigUILayout.ItemBoxHeight);

        var upRows = ConfigUILayout.ArrowRowRects(box, up: true).ToList();
        var downRows = ConfigUILayout.ArrowRowRects(box, up: false).ToList();
        var up = ConfigUILayout.UpArrowRect(box);
        var down = ConfigUILayout.DownArrowRect(box);

        Assert.Equal(up.Height, upRows.Count);
        Assert.Equal(down.Height, downRows.Count);
        // The base row is the full triangle base: 2 * height - 1 px wide.
        Assert.Equal(2 * ConfigUILayout.ValueEditArrowHeight - 1, upRows.Max(r => r.Width));
        Assert.Equal(2 * ConfigUILayout.ValueEditArrowHeight - 1, downRows.Max(r => r.Width));
        // The union of the 1px rows is exactly the triangle bounding box.
        Assert.Equal(up, UnionOfRows(upRows));
        Assert.Equal(down, UnionOfRows(downRows));
        // The apex points away from the edit box: the single 1px row sits at the far edge.
        Assert.Equal(up.Y, upRows.Single(r => r.Width == 1).Y);
        Assert.Equal(down.Bottom - 1, downRows.Single(r => r.Width == 1).Y);
    }

    private static Rectangle UnionOfRows(IReadOnlyList<Rectangle> rows) =>
        new(
            rows.Min(r => r.X),
            rows.Min(r => r.Y),
            rows.Max(r => r.Right) - rows.Min(r => r.X),
            rows.Max(r => r.Bottom) - rows.Min(r => r.Y));

    [Fact]
    public void EditInstructionsText_ShouldFitFooter_WithRealFonts()
    {
        // The edit hint replaces the footer instructions while editing, so it must
        // actually resolve on both real faces — three-space sentence gap included —
        // and its measured width must end inside FooterRect.
        var editHint = ConfigUILayout.EditInstructionsText;
        Assert.Contains("   ", editHint, StringComparison.Ordinal);

        foreach (var assetName in new[] { "NotoSerifJP", "ShareTechMono-14" })
        {
            var font = new ManagedFont(LoadRealSpriteFont(assetName), assetName, 14);

            var position = ConfigUILayout.ResolveInstructionsDrawPosition(font, editHint);

            Assert.True(position.HasValue, $"{assetName} cannot fit the edit hint inside the footer");
            var end = position.Value.X + font.MeasureString(editHint).X;
            Assert.True(end <= ConfigUILayout.FooterRect.Right,
                $"{assetName} edit hint ends outside the footer");
            Assert.True(
                position.Value.Y >= ConfigUILayout.FooterRect.Top
                    && position.Value.Y <= ConfigUILayout.FooterRect.Bottom,
                $"{assetName} edit hint origin sits outside the footer band");
        }
    }
}
