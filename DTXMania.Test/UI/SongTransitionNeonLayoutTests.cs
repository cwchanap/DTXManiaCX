using System;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.UI
{
    [Trait("Category", "Unit")]
    public class SongTransitionNeonLayoutTests
    {
        private static readonly float Tan16 = MathF.Tan(MathHelper.ToRadians(16f));

        [Theory]
        [InlineData(569)]  // 50%
        [InlineData(888)]  // 78%
        [InlineData(1138)] // 100%
        public void ProgressSkewMatrix_ShouldSkewTrackAndFillEdgesByTheSame16DegreesAtEveryWidth(
            int width)
        {
            var matrix = SongTransitionNeonLayout.ProgressSkewMatrix;
            var trackLeft = Vector2.Transform(new Vector2(68, 660), matrix);
            var trackTopLeft = Vector2.Transform(new Vector2(68, 652), matrix);
            var trackBottomLeft = Vector2.Transform(new Vector2(68, 668), matrix);
            var fillTopLeft = Vector2.Transform(new Vector2(71, 655), matrix);
            var fillBottomLeft = Vector2.Transform(new Vector2(71, 665), matrix);
            var fillTopRight = Vector2.Transform(new Vector2(71 + width, 655), matrix);
            var fillBottomRight = Vector2.Transform(new Vector2(71 + width, 665), matrix);

            Assert.Equal(68f, trackLeft.X, 3);
            Assert.Equal(660f, trackLeft.Y, 3);
            Assert.Equal(Tan16 * 8f, trackTopLeft.X - 68f, 3);
            Assert.Equal(-Tan16 * 8f, trackBottomLeft.X - 68f, 3);

            // Both edges keep the -16 degree shear, independent of the fill width.
            Assert.Equal(-Tan16, (trackBottomLeft.X - trackTopLeft.X) / 16f, 4);
            Assert.Equal(-Tan16, (fillBottomLeft.X - fillTopLeft.X) / 10f, 4);
            Assert.Equal(-Tan16, (fillBottomRight.X - fillTopRight.X) / 10f, 4);
            // The fill stays 3 px inside the track and its width is preserved along a row.
            Assert.Equal(3f, fillTopLeft.X - Vector2.Transform(new Vector2(68, 655), matrix).X, 3);
            Assert.Equal(3f, fillBottomLeft.X - Vector2.Transform(new Vector2(68, 665), matrix).X, 3);
            Assert.Equal(width, fillTopRight.X - fillTopLeft.X, 3);
            Assert.Equal(width, fillBottomRight.X - fillBottomLeft.X, 3);
        }

        [Theory]
        [InlineData(655)]
        [InlineData(660)]
        [InlineData(665)]
        public void ProgressSkewMatrix_ShouldKeepFixedStripeSpacingOnEveryRow(int y)
        {
            var matrix = SongTransitionNeonLayout.ProgressSkewMatrix;
            var first = Vector2.Transform(new Vector2(71 + 10, y), matrix);
            var second = Vector2.Transform(new Vector2(71 + 22, y), matrix);

            Assert.Equal(10f, first.X - Vector2.Transform(new Vector2(71, y), matrix).X, 3);
            Assert.Equal(12f, second.X - first.X, 3);
            Assert.Equal(y, first.Y, 3);
        }
    }
}
