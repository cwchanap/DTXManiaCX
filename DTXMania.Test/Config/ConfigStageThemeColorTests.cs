using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Config
{
    /// <summary>
    /// Config item value text colors are themeable: a skin's Theme.ini can override
    /// them via the specific Config.* keys or the generic UI palette tokens, while a
    /// skin without a theme file keeps the NX-tuned defaults (dark text on the NX
    /// itembox's white value cell).
    /// </summary>
    [Trait("Category", "Unit")]
    public class ConfigStageThemeColorTests
    {
        [Fact]
        public void ResolveValueColor_WithEmptyTheme_ShouldKeepNxDefaults()
        {
            Assert.Equal(new Color(24, 24, 32), ConfigStage.ResolveValueColor(selected: false, SkinTheme.Empty));
            Assert.Equal(new Color(168, 52, 0), ConfigStage.ResolveValueColor(selected: true, SkinTheme.Empty));
        }

        [Fact]
        public void ResolveValueColor_WithGenericPaletteTokens_ShouldUseThem()
        {
            // A generic theme can supply palette tokens without Config-specific keys.
            var theme = SkinTheme.Parse(new[]
            {
                "UI.TextPrimary=#F1F5F9",
                "UI.Accent=#22D3EE"
            });

            Assert.Equal(new Color(0xF1, 0xF5, 0xF9), ConfigStage.ResolveValueColor(selected: false, theme));
            Assert.Equal(new Color(0x22, 0xD3, 0xEE), ConfigStage.ResolveValueColor(selected: true, theme));
        }

        [Fact]
        public void ResolveValueColor_WithSpecificConfigKeys_ShouldWinOverPaletteTokens()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "UI.TextPrimary=#F1F5F9",
                "UI.Accent=#22D3EE",
                "Config.ValueText=#AABBCC",
                "Config.SelectedValueText=#DDEEFF"
            });

            Assert.Equal(new Color(0xAA, 0xBB, 0xCC), ConfigStage.ResolveValueColor(selected: false, theme));
            Assert.Equal(new Color(0xDD, 0xEE, 0xFF), ConfigStage.ResolveValueColor(selected: true, theme));
        }

        [Fact]
        public void ResolveItemBarX_WithEmptyTheme_ShouldUseDerivedDividerColumn()
        {
            // No theme override: the divider strip sits in its derived column between the
            // menu and item columns inside the board band.
            Assert.Equal(DTXMania.Game.Lib.UI.Layout.ConfigUILayout.ItemBarRect.X,
                ConfigStage.ResolveItemBarX(SkinTheme.Empty));
            Assert.Equal(309, ConfigStage.ResolveItemBarX(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveItemBarX_WithThemedX_ShouldUseThemedValue()
        {
            // Custom skins may still park the separator strip off-screen (negative X makes
            // DrawItemBar's Right<=0 guard skip it) or nudge it; the override wins over the
            // derived column.
            var theme = SkinTheme.Parse(new[] { "Config.ItemBarX=-100" });

            Assert.Equal(-100, ConfigStage.ResolveItemBarX(theme));
        }

        [Fact]
        public void ResolveSelectedMenuTextColor_WithEmptyTheme_ShouldKeepNxDefault()
        {
            Assert.Equal(new Color(36, 24, 72), ConfigStage.ResolveSelectedMenuTextColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveSelectedMenuTextColor_WithTextPrimaryOnly_ShouldKeepNxDefault()
        {
            var theme = SkinTheme.Parse(new[] { "UI.TextPrimary=#DBEBF0" });

            Assert.Equal(new Color(36, 24, 72), ConfigStage.ResolveSelectedMenuTextColor(theme));
        }

        [Fact]
        public void ResolveSelectedMenuTextColor_WithGenericPalette_ShouldUseAccent()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "UI.TextPrimary=#DBEBF0",
                "UI.Accent=#22D3EE"
            });

            Assert.Equal(new Color(0x22, 0xD3, 0xEE), ConfigStage.ResolveSelectedMenuTextColor(theme));
        }

        [Fact]
        public void ResolveSelectedMenuTextColor_WithSpecificConfigKey_ShouldWinOverAccent()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "UI.Accent=#22D3EE",
                "Config.SelectedMenuText=#AABBCC"
            });

            Assert.Equal(new Color(0xAA, 0xBB, 0xCC), ConfigStage.ResolveSelectedMenuTextColor(theme));
        }

        [Fact]
        public void ResolveDescriptionTitleTextColor_WithEmptyTheme_ShouldKeepNxDefault()
        {
            Assert.Equal(new Color(24, 24, 32), ConfigStage.ResolveDescriptionTitleTextColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveDescriptionTitleTextColor_WithAccentOnly_ShouldKeepNxDefault()
        {
            var theme = SkinTheme.Parse(new[] { "UI.Accent=#22D3EE" });

            Assert.Equal(new Color(24, 24, 32), ConfigStage.ResolveDescriptionTitleTextColor(theme));
        }

        [Fact]
        public void ResolveDescriptionTitleTextColor_WithCxNeonPalette_ShouldUseTextPrimary()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "UI.TextPrimary=#DBEBF0",
                "UI.Accent=#22D3EE"
            });

            Assert.Equal(new Color(0xDB, 0xEB, 0xF0), ConfigStage.ResolveDescriptionTitleTextColor(theme));
        }

        [Fact]
        public void ResolveDescriptionTitleTextColor_WithSpecificConfigKey_ShouldWinOverTextPrimary()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "UI.TextPrimary=#DBEBF0",
                "Config.DescriptionTitleText=#DDEEFF"
            });

            Assert.Equal(new Color(0xDD, 0xEE, 0xFF), ConfigStage.ResolveDescriptionTitleTextColor(theme));
        }
    }
}
