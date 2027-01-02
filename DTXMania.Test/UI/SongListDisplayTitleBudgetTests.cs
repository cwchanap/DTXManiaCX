using System;
using System.IO;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace DTXMania.Test.UI
{
    /// <summary>
    /// Bar titles compress against a shared screen-edge budget: CX Neon's bar
    /// X pins (701/709) push the title origins right, so both the pooled title
    /// texture and the direct-text fallback derive their width ceiling from
    /// the resolved bar geometry, not the texture capacity alone. Themeless
    /// (NX) geometry leaves enough room that the 505px texture ink window
    /// still binds.
    /// </summary>
    [Trait("Category", "Unit")]
    public class SongListDisplayTitleBudgetTests
    {
        // The review's clipping example: 502px of Orbitron-18 ink at the
        // unselected bar's title origin ran ~10px past the 1280px edge.
        private const string WideTitle = "Somewhere Over the Rainbow 2026";

        private static readonly ISkinTheme CxNeonTheme = SkinTheme.Parse(new[]
        {
            "SongSelect.SelectedBarX=701",
            "SongSelect.UnselectedBarX=709"
        });

        private static SpriteFont LoadSpriteFont(string assetName)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Content", assetName + ".xnb");
            Assert.True(File.Exists(path), $"Built spritefont asset missing: {path}");
            return SpriteFontXnb.ReadSpriteFont(path);
        }

        [Fact]
        public void TitleWidthBudgetToScreenEdge_ShouldReserveMatchingInsetOnBothEdges()
        {
            const float inset = SongSelectionUILayout.SongBars.TextPositionX
                * SongSelectionUILayout.SongBars.TitleDisplayScale; // 2.5 display px

            // CX Neon unselected title origin: 709 + 78 = 787.
            Assert.Equal(488f, SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(787f), 3);
            // CX Neon selected title origin: 701 + 55 = 756.
            Assert.Equal(519f, SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(756f), 3);
            // Ink must start and end the same inset inside the virtual screen.
            Assert.Equal(
                GameConstants.Display.VirtualWidth - 2 * inset,
                SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(0f), 3);
        }

        [Fact]
        public void ResolveMaxTitleRenderWidth_WithEmptyTheme_ShouldKeepTextureCapacity()
        {
            // NX bar geometry leaves ~524 display px to the edge — wider than
            // the 505px texture ink window — so the texture still binds.
            Assert.Equal(1010f, SongBarRenderer.ResolveMaxTitleRenderWidth(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveMaxTitleRenderWidth_WithCxBarOffsets_ShouldBindToScreenEdge()
        {
            // CX Neon: the rightmost title origin is the unselected bar
            // (709 + 78 = 787) → 488 display px → 976 render px, below the
            // 1010 render px texture capacity.
            Assert.Equal(976f, SongBarRenderer.ResolveMaxTitleRenderWidth(CxNeonTheme));
        }

        [Fact]
        public void ResolveMaxTitleRenderWidth_WithBarNearScreenEdge_ShouldShrinkBudget()
        {
            var theme = SkinTheme.Parse(new[] { "SongSelect.UnselectedBarX=900" });

            // 900 + 78 = 978 origin → 297 display px → 594 render px.
            Assert.Equal(594f, SongBarRenderer.ResolveMaxTitleRenderWidth(theme));
        }

        [Fact]
        public void ResolveMaxTitleRenderWidth_WhenRightmostBarIsOffscreen_ShouldUseVisibleBarBudget()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "SongSelect.SelectedBarX=1220",
                "SongSelect.UnselectedBarX=700"
            });

            // The selected title origin (1220 + 55 = 1275) has no screen budget,
            // but the visible unselected origin (700 + 78 = 778) leaves 497
            // display px → 994 render px. A zero selected budget must not zero
            // the shared pooled texture.
            Assert.Equal(994f, SongBarRenderer.ResolveMaxTitleRenderWidth(theme));
        }

        [Fact]
        public void ResolveMaxTitleRenderWidth_WhenEveryBarIsOffscreen_ShouldKeepTextureCapacity()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "SongSelect.SelectedBarX=1300",
                "SongSelect.UnselectedBarX=1300"
            });

            Assert.Equal(1010f, SongBarRenderer.ResolveMaxTitleRenderWidth(theme));
        }

        [Fact]
        public void PooledTitle_OnOrbitron18WideTitle_ShouldCompressToScreenBudget()
        {
            var font = LoadSpriteFont("Orbitron-18");
            float nativeWidth = font.MeasureString(WideTitle).X;
            float renderedWidth = nativeWidth * SongSelectionUILayout.SongBars.TitleRenderScale;
            float maxRenderWidth = SongBarRenderer.ResolveMaxTitleRenderWidth(CxNeonTheme);

            // The renderer compresses only when the 2x render width exceeds the
            // budget; displayed ink is render width × TitleDisplayScale.
            Assert.True(renderedWidth > maxRenderWidth,
                "test premise: the wide face must exceed the CX Neon budget");
            float displayedWidth = Math.Min(renderedWidth, maxRenderWidth)
                * SongSelectionUILayout.SongBars.TitleDisplayScale;
            float budget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(787f);

            Assert.Equal(budget, displayedWidth, 3);
        }

        [Fact]
        public void ResolveDirectTitleScaleX_OnOrbitron18WideTitle_ShouldCompressOnlyAtUnselectedOrigin()
        {
            var font = LoadSpriteFont("Orbitron-18");
            float nativeWidth = font.MeasureString(WideTitle).X;
            float budgetAtUnselected = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(787f);
            float budgetAtSelected = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(756f);

            Assert.True(nativeWidth > budgetAtUnselected, "test premise: title must exceed the unselected budget");
            Assert.True(nativeWidth <= budgetAtSelected, "test premise: title must fit the selected budget");

            // The pooled texture shares one compression across both positions
            // (rightmost wins); the direct fallback compresses per position.
            float unselectedScale = SongListDisplay.ResolveDirectTitleScaleX(font, WideTitle, 787f);
            Assert.True(unselectedScale < 1f);
            Assert.Equal(budgetAtUnselected, nativeWidth * unselectedScale, 3);

            Assert.Equal(1f, SongListDisplay.ResolveDirectTitleScaleX(font, WideTitle, 756f));
        }

        [Fact]
        public void ResolveDirectTitleScaleX_WithShortTitle_ShouldStayUncompressed()
        {
            var font = LoadSpriteFont("Orbitron-18");

            Assert.Equal(1f, SongListDisplay.ResolveDirectTitleScaleX(font, "ABC", 787f));
        }

        [Theory]
        [InlineData(1275f)]
        [InlineData(1300f)]
        public void ResolveDirectTitleScaleX_WhenBudgetIsZero_ShouldStayUncompressed(float titleLeftX)
        {
            // A custom skin can park the title origin at/past the screen
            // edge (budget 0); like the pooled/Result paths, degrade to
            // uncompressed rather than collapsing the title to scale 0.
            var font = LoadSpriteFont("Orbitron-18");
            Assert.Equal(0f, SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(titleLeftX), 3);

            Assert.Equal(1f, SongListDisplay.ResolveDirectTitleScaleX(font, WideTitle, titleLeftX));
        }

        [Fact]
        public void ResolveDirectTitleScaleX_OnSerifFallback_ShouldCompressToSameBudget()
        {
            // A title outside Orbitron's baked cmap keeps the shared serif
            // face; the same budget applies to whatever face draws.
            var font = LoadSpriteFont("NotoSerifJP-24");
            const string title = "Somewhere Over the Rainbow 2026";
            float nativeWidth = font.MeasureString(title).X;
            float budget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(787f);

            Assert.True(nativeWidth > budget, "test premise: serif width must exceed the budget");
            float scale = SongListDisplay.ResolveDirectTitleScaleX(font, title, 787f);
            Assert.True(scale < 1f);
            Assert.Equal(budget, nativeWidth * scale, 3);
        }

        // The basic draw path applies the same budget to whatever scale the
        // bar already draws at: the squeeze is budget ÷ drawn width, so a
        // perspective-shrunk title can fit even when its native width alone
        // would overflow.

        [Fact]
        public void ResolveBasicTitleCompressX_WhenDrawnWidthFits_ShouldStayUncompressed()
        {
            Assert.Equal(1f,
                SongListDisplay.ResolveBasicTitleCompressX(400f, 1f, 787f));
        }

        [Fact]
        public void ResolveBasicTitleCompressX_WhenDrawnWidthOverflows_ShouldReturnBudgetShare()
        {
            float budget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(787f);

            Assert.Equal(budget / 700f,
                SongListDisplay.ResolveBasicTitleCompressX(700f, 1f, 787f), 5);
        }

        [Fact]
        public void ResolveBasicTitleCompressX_WhenPerspectiveScaleShrinksFit_ShouldNotCompress()
        {
            // Native 900px overflows the 488px budget, but at drawScaleX 0.5
            // the drawn width is 450px — inside the budget, no squeeze.
            Assert.Equal(1f,
                SongListDisplay.ResolveBasicTitleCompressX(900f, 0.5f, 787f));
        }

        [Fact]
        public void ResolveBasicTitleCompressX_WhenPerspectiveScaleStillOverflows_ShouldCompressDrawnWidth()
        {
            float budget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(787f);

            // 900 × 0.75 = 675 drawn > 488 budget → squeeze to exactly budget.
            float compressX = SongListDisplay.ResolveBasicTitleCompressX(900f, 0.75f, 787f);
            Assert.True(compressX < 1f);
            Assert.Equal(budget, 900f * 0.75f * compressX, 3);
        }

        [Theory]
        [InlineData(1275f)]
        [InlineData(1300f)]
        public void ResolveBasicTitleCompressX_WhenBudgetIsZero_ShouldStayUncompressed(float titleLeftX)
        {
            Assert.Equal(0f, SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(titleLeftX), 3);

            Assert.Equal(1f,
                SongListDisplay.ResolveBasicTitleCompressX(700f, 1f, titleLeftX));
        }

        private static float UnselectedLatestTitleX =>
            SongSelectionUILayout.SongBars.UnselectedBarX
            + SongSelectionUILayout.SongBars.Latest.TitleOffsetX(selected: false);

        private static Rectangle PooledTitleBandForRow(int row)
        {
            int titleHeight = (int)(SongSelectionUILayout.SongBars.TitleTextureHeight
                * SongSelectionUILayout.SongBars.TitleDisplayScale);
            int top = SongListDisplay.GetBarY(row)
                + SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY
                + (SongSelectionUILayout.SongBars.BarHeight
                    - SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY - titleHeight) / 2;
            return new Rectangle(0, top, 0, titleHeight);
        }

        [Fact]
        public void ItemCounterBounds_ShouldCoverTheTextAndBitmapCounters()
        {
            Assert.Equal(new Rectangle(1204, 620, 56, 23),
                SongSelectionUILayout.ItemCounter.TextBounds(56f, 23f));
            Assert.Equal(new Rectangle(1180, 620, 96, 16),
                SongSelectionUILayout.ItemCounter.DigitBounds(6));
        }

        [Fact]
        public void TitleBudget_ShouldReserveTheItemCounterOnlyForARowWhoseBandCrossesIt()
        {
            var counter = SongSelectionUILayout.ItemCounter.TextBounds(56f, 23f);
            var row10 = PooledTitleBandForRow(10);
            var row11 = PooledTitleBandForRow(11);
            float edgeBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(UnselectedLatestTitleX);
            float counterBudget = counter.Left - SongSelectionUILayout.ItemCounter.TitleGap
                - (UnselectedLatestTitleX
                    + SongSelectionUILayout.SongBars.TextPositionX * SongSelectionUILayout.SongBars.TitleDisplayScale);

            // Premise: the row above leaves the counter below its band; the next row's band crosses it.
            Assert.True(row10.Bottom <= counter.Top, $"row10 band {row10} should clear counter {counter}");
            Assert.True(row11.Bottom > counter.Top && row11.Top < counter.Bottom,
                $"row11 band {row11} should cross counter {counter}");

            Assert.Equal(edgeBudget, SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                UnselectedLatestTitleX, row10.Top, row10.Height, counter), 3);
            Assert.Equal(counterBudget, SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                UnselectedLatestTitleX, row11.Top, row11.Height, counter), 3);
            Assert.True(counterBudget < edgeBudget);

            // Plain rows intersecting the counter reserve it too.
            float plainTitleX = SongSelectionUILayout.SongBars.UnselectedBarX
                + SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX;
            float plainCounterBudget = counter.Left - SongSelectionUILayout.ItemCounter.TitleGap
                - (plainTitleX
                    + SongSelectionUILayout.SongBars.TextPositionX * SongSelectionUILayout.SongBars.TitleDisplayScale);
            Assert.Equal(plainCounterBudget, SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                plainTitleX, row11.Top, row11.Height, counter), 3);
        }


        [Fact]
        public void PooledTitleSqueeze_RowCrossingCounter_ShouldUseTheCounterBudget()
        {
            var counter = SongSelectionUILayout.ItemCounter.TextBounds(56f, 23f);
            var row11 = PooledTitleBandForRow(11);
            var clearBand = PooledTitleBandForRow(10);
            float counterBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                UnselectedLatestTitleX, row11.Top, row11.Height, counter);
            float clearBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                UnselectedLatestTitleX, clearBand.Top, clearBand.Height, counter);
            float inkRenderWidth = clearBudget * SongSelectionUILayout.SongBars.TitleRenderScale;

            Assert.Equal(counterBudget / clearBudget, SongListDisplay.ResolvePooledTitleSqueezeX(
                inkRenderWidth, UnselectedLatestTitleX, row11, counter), 5);
            Assert.Equal(1f, SongListDisplay.ResolvePooledTitleSqueezeX(
                inkRenderWidth, UnselectedLatestTitleX, clearBand, counter));
        }

        [Fact]
        public void DirectAndBasicTitleCompression_RowCrossingCounter_ShouldUseTheCounterBudget()
        {
            var font = LoadSpriteFont("Orbitron-18");
            var counter = SongSelectionUILayout.ItemCounter.TextBounds(56f, 23f);
            var row11 = PooledTitleBandForRow(11);
            var clearBand = PooledTitleBandForRow(10);
            float nativeWidth = font.MeasureString(WideTitle).X;
            float clearBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                UnselectedLatestTitleX, clearBand.Top, clearBand.Height, counter);
            float counterBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                UnselectedLatestTitleX, row11.Top, row11.Height, counter);

            Assert.Equal(clearBudget, SongListDisplay.ResolveDirectTitleScaleX(
                font, WideTitle, UnselectedLatestTitleX, clearBand, counter) * nativeWidth, 3);
            Assert.Equal(counterBudget, SongListDisplay.ResolveDirectTitleScaleX(
                font, WideTitle, UnselectedLatestTitleX, row11, counter) * nativeWidth, 3);
            Assert.Equal(clearBudget, SongListDisplay.ResolveBasicTitleCompressX(
                nativeWidth, 1f, UnselectedLatestTitleX, clearBand, counter) * nativeWidth, 3);
            Assert.Equal(counterBudget, SongListDisplay.ResolveBasicTitleCompressX(
                nativeWidth, 1f, UnselectedLatestTitleX, row11, counter) * nativeWidth, 3);
        }
    }
}
