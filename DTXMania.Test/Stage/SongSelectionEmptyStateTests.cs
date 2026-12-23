using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public sealed class SongSelectionEmptyStateTests
    {
        [Theory]
        [InlineData(
            (int)SongSelectionLibraryEmptyState.NoActiveRoots,
            "No usable song folder - see CONFIG > Song Folders")]
        [InlineData(
            (int)SongSelectionLibraryEmptyState.NoSupportedCharts,
            "No supported charts - see CONFIG > Song Folders")]
        public void ResolveLibraryEmptyMessage_EmptyState_ShouldExplainCorrectRecovery(
            int stateValue,
            string expected)
        {
            var state = (SongSelectionLibraryEmptyState)stateValue;
            Assert.Equal(expected, SongSelectionLibraryIntake.ResolveLibraryEmptyMessage(state));
        }

        [Fact]
        public void ResolveLibraryEmptyMessage_HasSongs_ShouldReturnEmpty()
        {
            Assert.Equal(string.Empty, SongSelectionLibraryIntake.ResolveLibraryEmptyMessage(
                SongSelectionLibraryEmptyState.HasSongs));
        }

        [Theory]
        [InlineData((int)SongSelectionLibraryEmptyState.NoActiveRoots)]
        [InlineData((int)SongSelectionLibraryEmptyState.NoSupportedCharts)]
        public void ResolveLibraryEmptyMessage_RecoveryCopy_ShouldUseSpriteFontSafeAscii(
            int stateValue)
        {
            var state = (SongSelectionLibraryEmptyState)stateValue;
            var message = SongSelectionLibraryIntake.ResolveLibraryEmptyMessage(state);

            Assert.NotEmpty(message);
            Assert.All(message, character => Assert.InRange((int)character, 0x20, 0x7e));
        }

        [Theory]
        [InlineData((int)SongSelectionLibraryEmptyState.NoActiveRoots)]
        [InlineData((int)SongSelectionLibraryEmptyState.NoSupportedCharts)]
        public void ResolveLibraryEmptyMessage_RenderedCopy_ShouldFitSongBarWidth(int stateValue)
        {
            var font = new Mock<IFont>();
            font.Setup(value => value.MeasureString(It.IsAny<string>()))
                .Returns<string>(text => new Vector2(text.Length * 8f, 14f));
            var state = (SongSelectionLibraryEmptyState)stateValue;
            var message = SongSelectionLibraryIntake.ResolveLibraryEmptyMessage(state);

            var rendered = TextHelper.TruncateToWidth(
                message,
                SongSelectionUILayout.SongBars.EmptyMessageMaxWidth,
                font.Object);

            Assert.NotEmpty(rendered);
            Assert.Equal(message, rendered);
            Assert.Contains("CONFIG > Song Folders", rendered);
            Assert.True(
                font.Object.MeasureString(rendered).X <= SongSelectionUILayout.SongBars.EmptyMessageMaxWidth,
                $"rendered recovery copy \"{rendered}\" must fit the song-bar width budget");
        }

        [Fact]
        public void LibraryEmptyMessageLayout_ShouldUseRemainingSongBarWidth()
        {
            Assert.Equal(
                SongSelectionUILayout.SongBars.BarWidth - SongSelectionUILayout.SongBars.EmptyMessageOffsetX,
                SongSelectionUILayout.SongBars.EmptyMessageMaxWidth);
            Assert.True(SongSelectionUILayout.SongBars.EmptyMessageMaxWidth > 0);
        }

        // HPA-1165: with the corner-tab control (light GALAXY WAVE background) an
        // opaque dark strip is drawn behind the status text so it stays readable.

        [Fact]
        public void ResolveStatusStripRectangle_WithoutCornerTabs_ShouldReturnNull()
        {
            Assert.Null(SongSelectionStage.ResolveStatusStripRectangle(
                new Vector2(773f, 269f),
                new Vector2(200f, 16f),
                hasCornerTabs: false));
        }

        [Theory]
        [InlineData(773f, 269f, 200f, 16f)]
        [InlineData(690f, 300f, 320f, 20f)]
        public void ResolveStatusStripRectangle_WithCornerTabs_ShouldPadPositionAndSize(
            float textX,
            float textY,
            float textWidth,
            float textHeight)
        {
            var rectangle = SongSelectionStage.ResolveStatusStripRectangle(
                new Vector2(textX, textY),
                new Vector2(textWidth, textHeight),
                hasCornerTabs: true);

            Assert.NotNull(rectangle);
            Assert.Equal(textX - SongSelectionUILayout.CornerTabs.StripPaddingX, rectangle.Value.X);
            Assert.Equal(textY - SongSelectionUILayout.CornerTabs.StripPaddingY, rectangle.Value.Y);
            Assert.Equal(textWidth + 2 * SongSelectionUILayout.CornerTabs.StripPaddingX, rectangle.Value.Width);
            Assert.Equal(textHeight + 2 * SongSelectionUILayout.CornerTabs.StripPaddingY, rectangle.Value.Height);
        }
    }
}
