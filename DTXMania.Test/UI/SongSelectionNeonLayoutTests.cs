using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using Xunit;

namespace DTXMania.Test.UI
{
    [Trait("Category", "Unit")]
    public class SongSelectionNeonLayoutTests
    {
        [Theory]
        [InlineData("neon")]
        [InlineData(" Neon ")]
        public void ResolveLayout_NeonValue_ShouldSelectNeon(string value)
        {
            var theme = SkinTheme.Parse(new[] { "[Layout]", "SongSelect.Layout=" + value });

            Assert.Equal(SongSelectLayoutKind.Neon, SongSelectionNeonLayout.ResolveLayout(theme));
        }

        [Theory]
        [InlineData("")]
        [InlineData("classic")]
        [InlineData("neon2")]
        public void ResolveLayout_AnyOtherValue_ShouldSelectClassic(string value)
        {
            var theme = SkinTheme.Parse(new[] { "[Layout]", "SongSelect.Layout=" + value });

            Assert.Equal(SongSelectLayoutKind.Classic, SongSelectionNeonLayout.ResolveLayout(theme));
        }

        [Fact]
        public void ResolveLayout_EmptyTheme_ShouldSelectClassic()
        {
            Assert.Equal(SongSelectLayoutKind.Classic, SongSelectionNeonLayout.ResolveLayout(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveLayout_ThemeWithoutTheKey_ShouldSelectClassic()
        {
            var theme = SkinTheme.Parse(new[] { "[Layout]", "SongSelect.ShowTabs=true" });

            Assert.Equal(SongSelectLayoutKind.Classic, SongSelectionNeonLayout.ResolveLayout(theme));
        }
    }
}
