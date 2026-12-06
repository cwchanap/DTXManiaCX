using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.UI
{
    /// <summary>
    /// Pure geometry tests for the shared aspect-fit helper (moved from the chart
    /// video player, which now consumes it).
    /// </summary>
    [Trait("Category", "Unit")]
    public class LayoutGeometryTests
    {
        [Fact]
        public void ComputeAspectFit_WidescreenBounds_ShouldLetterboxAndCenter()
        {
            var fit = LayoutGeometry.ComputeAspectFit(
                new Rectangle(0, 0, 1280, 720), 64, 48);

            Assert.Equal(new Rectangle(160, 0, 960, 720), fit);
        }

        [Fact]
        public void ComputeAspectFit_OffsetsToBoundsOrigin()
        {
            var fit = LayoutGeometry.ComputeAspectFit(
                new Rectangle(100, 50, 1280, 720), 64, 48);

            Assert.Equal(new Rectangle(260, 50, 960, 720), fit);
        }

        [Fact]
        public void ComputeAspectFit_TallerBounds_ShouldPillarboxAndCenter()
        {
            var fit = LayoutGeometry.ComputeAspectFit(
                new Rectangle(0, 0, 480, 720), 64, 48);

            Assert.Equal(new Rectangle(0, 180, 480, 360), fit);
        }

        [Theory]
        [InlineData(0, 48)]
        [InlineData(64, 0)]
        [InlineData(-1, 48)]
        public void ComputeAspectFit_EmptyContentOrBounds_ShouldReturnEmpty(int contentWidth, int contentHeight)
        {
            Assert.Equal(Rectangle.Empty, LayoutGeometry.ComputeAspectFit(
                new Rectangle(0, 0, 1280, 720), contentWidth, contentHeight));
            Assert.Equal(Rectangle.Empty, LayoutGeometry.ComputeAspectFit(
                new Rectangle(0, 0, 0, 0), 64, 48));
        }
    }
}
