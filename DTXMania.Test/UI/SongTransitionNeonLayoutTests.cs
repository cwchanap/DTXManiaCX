using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using Layout = DTXMania.Game.Lib.UI.Layout.SongTransitionNeonLayout;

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

        [Fact]
        public void Screen_ShouldBe1280By720WithTheSplitOverlayCoveringIt()
        {
            Assert.Equal(new Rectangle(0, 0, 1280, 720), SongTransitionNeonLayout.Screen);
            Assert.Equal(SongTransitionNeonLayout.Screen, SongTransitionNeonLayout.Split.Bounds);
        }

        [Fact]
        public void Jacket_ShouldPutThe366PictureCentredInsideThe380FrameAtMinusSixDegrees()
        {
            var frame = SongTransitionNeonLayout.Jacket.FrameBounds;
            var picture = SongTransitionNeonLayout.Jacket.PictureBounds;

            Assert.Equal(new Rectangle(110, 130, 380, 380), frame);
            Assert.Equal(new Rectangle(117, 137, 366, 366), picture);
            Assert.Equal(new Point(300, 320), frame.Center);
            Assert.Equal(frame.Center, picture.Center);
            Assert.Equal(380 - 2 * (3 + 4), picture.Width);
            Assert.Equal(380 - 2 * (3 + 4), picture.Height);
            Assert.Equal(new Vector2(300f, 320f), SongTransitionNeonLayout.Jacket.Center);
            Assert.Equal(-6f, SongTransitionNeonLayout.Jacket.RotationDegrees);
            Assert.Equal(380, SongTransitionNeonLayout.Jacket.FrameSize);
            Assert.Equal(366, SongTransitionNeonLayout.Jacket.PictureSize);
        }

        [Fact]
        public void Jacket_FrameArt_ShouldBe580SquareCentredOnTheJacketCentre()
        {
            var position = SongTransitionNeonLayout.Jacket.FrameArtPosition;

            Assert.Equal(new Point(10, 30), position);
            Assert.Equal(580, SongTransitionNeonLayout.Jacket.FrameArtSize);
            Assert.Equal(
                SongTransitionNeonLayout.Jacket.Center,
                new Vector2(position.X + 290, position.Y + 290));
        }

        [Theory]
        [InlineData(500, 500, 0, 0, 500, 500)]
        [InlineData(1600, 800, 400, 0, 800, 800)]
        [InlineData(800, 1600, 0, 400, 800, 800)]
        public void Jacket_PictureSource_ShouldCoverTheInnerSquareCentredForWideAndTallJackets(
            int width, int height, int x, int y, int cropWidth, int cropHeight)
        {
            var source = SongTransitionNeonLayout.Jacket.PictureSource(width, height);

            Assert.Equal(new Rectangle(x, y, cropWidth, cropHeight), source);
            Assert.Equal(source.Width, source.Height);
            Assert.InRange(source.Left, 0, width - source.Width);
            Assert.InRange(source.Top, 0, height - source.Height);
        }

        [Fact]
        public void Jacket_Placeholder_ShouldBeTheSongSelectPlaceholderColour()
        {
            Assert.Equal(NeonPalette.Placeholder, SongTransitionNeonLayout.Jacket.PlaceholderColor);
            Assert.Equal(new Color(16, 24, 69), SongTransitionNeonLayout.Jacket.PlaceholderColor);
        }

        [Fact]
        public void Disk_ShouldSitCentredBehindTheJacketAndSpinOnceIn22Seconds()
        {
            var position = Layout.Disk.Position;

            Assert.Equal(new Point(32, 52), position);
            Assert.Equal(536, Layout.Disk.ArtSize);
            Assert.Equal(
                SongTransitionNeonLayout.Jacket.Center,
                new Vector2(position.X + Layout.Disk.ArtSize / 2f, position.Y + Layout.Disk.ArtSize / 2f));
            Assert.Equal(new Vector2(300f, 320f), Layout.Disk.Center);
            Assert.Equal(22f, Layout.Disk.SpinSeconds);
            Assert.Equal(0f, Layout.Disk.Rotation(0f), 4);
            Assert.Equal(MathF.PI / 2f, Layout.Disk.Rotation(5.5f), 4);
            Assert.Equal(MathF.PI, Layout.Disk.Rotation(11f), 4);
            Assert.Equal(MathHelper.TwoPi, Layout.Disk.Rotation(22f), 4);
        }

        [Fact]
        public void Backdrop_ShouldBeTheLargeDimmedBlurredCopyOfTheJacket()
        {
            Assert.Equal(new Rectangle(-28, -320, 1350, 1350), Layout.Backdrop.Bounds);
            Assert.Equal(1350, Layout.Backdrop.Size);
            Assert.Equal(0.44f, Layout.Backdrop.Opacity);
            Assert.Equal(8f, Layout.Backdrop.BlurRadius);
            Assert.Equal(169, Layout.Backdrop.BlurTargetSide);
            Assert.Equal(new Rectangle(400, 0, 800, 800), Layout.Backdrop.Source(1600, 800));
            Assert.Equal(new Rectangle(0, 400, 800, 800), Layout.Backdrop.Source(800, 1600));
            Assert.Equal(new Rectangle(0, 0, 900, 900), Layout.Backdrop.Source(900, 900));
        }

        [Theory]
        [InlineData(1350, 1350, new[] { 1350, 675, 337, 168 })]
        [InlineData(1600, 800, new[] { 800, 400, 200, 100 })]
        [InlineData(800, 1600, new[] { 800, 400, 200, 100 })]
        [InlineData(64, 64, new[] { 64 })]
        [InlineData(8, 8, new[] { 8 })]
        [InlineData(1, 1, new[] { 1 })]
        public void Backdrop_Steps_ShouldShrinkToPositiveSquareStepsAndTerminate(
            int width, int height, int[] expectedSides)
        {
            var steps = SongTransitionNeonLayout.Backdrop.Steps(width, height);

            Assert.Equal(expectedSides, steps.Select(step => step.X));
            Assert.All(steps, step => Assert.Equal(step.X, step.Y));
            Assert.All(steps, step => Assert.True(step.X > 0));
            Assert.True(steps.Count > 0);
            for (int i = 1; i < steps.Count; i++)
                Assert.True(steps[i].X <= steps[i - 1].X);
            Assert.True(
                steps[^1].X <= SongTransitionNeonLayout.Backdrop.BlurTargetSide || steps[^1].X == 1);
        }

        [Theory]
        [InlineData(0f, 0, 0, "0%")]
        [InlineData(0.5f, 569, 50, "50%")]
        [InlineData(0.78f, 888, 78, "78%")]
        [InlineData(1f, 1138, 100, "100%")]
        [InlineData(1.5f, 1138, 100, "100%")]
        [InlineData(-0.25f, 0, 0, "0%")]
        public void Progress_WidthAndPercent_ShouldClampToTheBarContract(
            float progress, int width, int percent, string text)
        {
            Assert.Equal(width, SongTransitionNeonLayout.Progress.Width(progress));
            Assert.Equal(percent, SongTransitionNeonLayout.Progress.Percent(progress));
            Assert.Equal(text, SongTransitionNeonLayout.Progress.PercentText(progress));
        }

        [Theory]
        [InlineData(0.0, 3.0, 0f)]
        [InlineData(1.5, 3.0, 0.5f)]
        [InlineData(3.0, 3.0, 1f)]
        [InlineData(4.5, 3.0, 1f)]
        [InlineData(-1.0, 3.0, 0f)]
        [InlineData(1.0, 0.0, 1f)]
        public void Progress_Fraction_ShouldBeElapsedOverTheDelayHeldAtOne(
            double elapsed, double duration, float expected)
        {
            Assert.Equal(expected, SongTransitionNeonLayout.Progress.Fraction(elapsed, duration), 4);
        }

        [Fact]
        public void Progress_Geometry_ShouldKeepTheTask2PreSkewCoordinates()
        {
            var halfWidth = Layout.Progress.Width(0.5f);
            var fullWidth = Layout.Progress.Width(1f);

            Assert.Equal(new Rectangle(68, 652, 1144, 16), Layout.Progress.Track);
            Assert.Equal(new Rectangle(71, 655, 1138, 10), Layout.Progress.FillContent);
            Assert.Equal(new Point(1200, 60), Layout.Progress.FillTextureSize);
            Assert.Equal(new Rectangle(31, 25, 1138, 10), Layout.Progress.FillTextureContent);
            Assert.Equal(630f, Layout.Progress.FillDrawY);
            Assert.Equal(new Point(71, 655), Layout.Progress.StripesPosition);
            Assert.Equal(1138, Layout.Progress.FillWidth);
            Assert.Equal(10, Layout.Progress.FillHeight);
            Assert.Equal(new Vector2(40f, 630f), Layout.Progress.FillPosition(fullWidth));
            Assert.Equal(1f, Layout.Progress.FillScale(fullWidth), 4);
            Assert.Equal(new Vector2(71f - 31f * 0.5f, 630f), Layout.Progress.FillPosition(halfWidth));
            Assert.Equal(0.5f, Layout.Progress.FillScale(halfWidth), 4);
            Assert.Equal(new Rectangle(0, 0, 569, 10), Layout.Progress.StripesSource(halfWidth));
            Assert.Equal(new Rectangle(0, 0, 1138, 10), Layout.Progress.StripesSource(2000));
            Assert.Equal(new Rectangle(0, 0, 0, 10), Layout.Progress.StripesSource(-5));
        }

        [Fact]
        public void ContentPanel_ShouldStartAt625AndLetTheWidestChildWidthUpTo555()
        {
            Assert.Equal(625f, Layout.Content.PanelLeft);
            Assert.Equal(555, Layout.Content.PanelWidth);
            Assert.Equal(358f, Layout.Content.Width(300f, 214f, 358f), 3);
            Assert.Equal(400f, Layout.Content.Width(400f, 214f, 358f), 3);
            Assert.Equal(555f, Layout.Content.Width(600f, 214f, 358f), 3);
            Assert.Equal(555f, Layout.Content.Width(300f, 600f, 358f), 3);
            Assert.Equal(100f, Layout.Content.Width(80f, 90f, 100f), 3);
        }

        [Fact]
        public void Content_LabelWidth_ShouldAddLetterSpacingBetweenTheLetters()
        {
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString("123")).Returns(new Vector2(45f, 20f));
            var label = new NeonLabel(
                new NeonRun(font.Object, "123", Vector2.One), new Vector2(45f, 20f), 0f);

            Assert.Equal(45f, SongTransitionNeonLayout.Content.LabelWidth(label), 3);
            Assert.Equal(47f, SongTransitionNeonLayout.Content.LabelWidth(label, 1f), 3);
            Assert.Equal(44f, SongTransitionNeonLayout.Content.LabelWidth(label, -0.5f), 3);
            Assert.Equal(45f, label.Width(), 3);
            Assert.Equal(47f, label.Width(1f), 3);
            Assert.Equal(44f, label.Width(-0.5f), 3);
        }

        [Theory]
        [InlineData(0f, 2)]      // NeonFace.Marker62
        [InlineData(500f, 2)]    // NeonFace.Marker62
        [InlineData(548f, 2)]    // NeonFace.Marker62
        [InlineData(548.01f, 1)] // NeonFace.Marker37
        [InlineData(1200f, 1)]   // NeonFace.Marker37
        public void Title_Face_ShouldUseMarker62WhenItFitsThePanelOtherwiseMarker37(
            float widthAt62, int expected)
        {
            Assert.Equal((NeonFace)expected, SongTransitionNeonLayout.Title.Face(widthAt62));
        }

        [Fact]
        public void Title_ShouldMatchTheMockupRotationCentreInkAnchorAndSwoosh()
        {
            // X is panel left + 2 (mockup ink starts at 626; 627 keeps rotated glyph ink
            // inside the panel after draw-origin rounding); Y is the mockup title's actual
            // ink centre (Brush 81 px: 289.5), not its line-box centre (285.5).
            Assert.Equal(new Vector2(627f, 289.5f), Layout.Title.Left);
            Assert.Equal(2f, Layout.Title.LeftInset);
            Assert.Equal(548, Layout.Title.MaxWidth);
            Assert.Equal(NeonFace.Marker62, Layout.Title.LargeFace);
            Assert.Equal(NeonFace.Marker37, Layout.Title.SmallFace);
            Assert.Equal(-3f, Layout.Title.RotationDegrees);
            Assert.Equal(0.5f, Layout.Title.Pivot);
            Assert.Equal(0.99f, Layout.Title.LargeFaceHorizontalScale);
            Assert.Equal(2f, Layout.Title.LayoutPadding);
            Assert.Equal(632f, Layout.Title.SwooshX);
            Assert.Equal(318f, Layout.Title.SwooshY);
            Assert.Equal(26, Layout.Title.SwooshHeight);
            Assert.Equal(-1.4f, Layout.Title.SwooshRotationDegrees);
            Assert.Equal(9f, Layout.Title.SwooshPadding);
            Assert.Equal(256f / 247f, Layout.Title.SwooshWidthScale, 4);
            var font = new Mock<IFont>();
            var label = new NeonLabel(
                new NeonRun(font.Object, "Title", Vector2.One), new Vector2(400f, 10f), 0f);
            var swoosh = Layout.Title.Swoosh(label);
            Assert.Equal(new Rectangle(632, 318, 424, 26), swoosh.Bounds);
            Assert.Equal(-1.4f, swoosh.RotationDegrees);
        }

        [Fact]
        public void Title_LayoutWidth_ShouldAddTheMockupPaddingIndependentlyOfTheInkScale()
        {
            var font = new Mock<IFont>();
            var large = new NeonLabel(
                new NeonRun(font.Object, "Solar Veil", new Vector2(0.99f, 1f)),
                new Vector2(421f * 0.99f, 119f), -2.5f);
            var small = new NeonLabel(
                new NeonRun(font.Object, "Paper Lanterns", Vector2.One), new Vector2(364f, 71f), -1.5f);

            Assert.Equal(423f, Layout.Title.LayoutWidth(NeonFace.Marker62, large), 3);
            Assert.Equal(366f, Layout.Title.LayoutWidth(NeonFace.Marker37, small), 3);
        }

        [Fact]
        public void Title_PivotPoint_ShouldBeTheLabelBoxCentreIncludingItsCapDrop()
        {
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString("Hi")).Returns(new Vector2(300f, 100f));
            var label = new NeonLabel(
                new NeonRun(font.Object, "Hi", Vector2.One), new Vector2(300f, 100f), -2.5f);

            var pivot = Layout.Title.PivotPoint(label);

            Assert.Equal(Layout.Title.Left.X + 150f, pivot.X, 3);
            Assert.Equal(Layout.Title.Left.Y + label.Drop, pivot.Y, 3);
            Assert.Equal(287f, pivot.Y, 3);
        }

        [Theory]
        [InlineData(119f, -2.5f)] // Marker62 line box and cap drop
        [InlineData(71f, -1.5f)]  // Marker37 line box and cap drop
        public void Title_RotatedBounds_ShouldStayInsideThePanelForTheWidestFittedTitle(
            float height, float drop)
        {
            var label = MarkerTitleLabel(height, drop, Layout.Title.MaxWidth);
            var bounds = Layout.Title.RotatedExtent(label);
            var ink = Layout.Title.RotatedInkExtent(label);

            Assert.InRange(
                ink.Left,
                Layout.Content.PanelLeft - 0.01f,
                Layout.Content.PanelLeft + Layout.Content.PanelWidth + 0.01f);
            Assert.InRange(
                bounds.Right,
                Layout.Content.PanelLeft - 0.01f,
                Layout.Content.PanelLeft + Layout.Content.PanelWidth + 0.01f);
            Assert.InRange(bounds.Top, -0.01f, Layout.Screen.Height);
            Assert.InRange(bounds.Bottom, -0.01f, Layout.Screen.Height);
            Assert.True(Layout.Title.FitsPanel(label));
        }

        [Fact]
        public void Title_RotatedExtent_ShouldUseTheSameRoundedOriginAsGradientTextRender()
        {
            var font = new Mock<IFont>();
            var label = new NeonLabel(
                new NeonRun(font.Object, "Title", Vector2.One), new Vector2(100f, 120f), 0f);
            var topLeft = label.TopLeft(Layout.Title.Left);
            var drawn = Layout.Title.DrawnTopLeft(label);

            Assert.NotEqual(topLeft, drawn);
            var expected = RotatedBounds(label, drawn);
            var actual = Layout.Title.RotatedExtent(label);
            Assert.Equal(expected.Left, actual.Left, 3);
            Assert.Equal(expected.Top, actual.Top, 3);
            Assert.Equal(expected.Right, actual.Right, 3);
            Assert.Equal(expected.Bottom, actual.Bottom, 3);
            Assert.NotEqual(RotatedBounds(label, topLeft).Right, actual.Right, 3);
        }

        [Fact]
        public void Title_FitsPanel_WhenTheRoundedDrawOriginPushesTheRotatedRightEdgePastThePanel_ShouldBeFalse()
        {
            var font = Marker62Font();
            NeonLabel Make(float width) => new(
                new NeonRun(font.Object, "Title", Vector2.One), new Vector2(width, 120f), 0.05f);
            float panelRight = Layout.Content.PanelLeft + Layout.Content.PanelWidth;
            float low = 0f, high = 2000f;
            for (int i = 0; i < 40; i++)
            {
                float middle = (low + high) / 2f;
                var candidate = Make(middle);
                if (RotatedBounds(candidate, candidate.TopLeft(Layout.Title.Left)).Right <= panelRight)
                    low = middle;
                else
                    high = middle;
            }
            var label = Make(low);
            var unrounded = RotatedBounds(label, label.TopLeft(Layout.Title.Left));
            var rounded = RotatedBounds(label, Layout.Title.DrawnTopLeft(label));

            Assert.InRange(unrounded.Right, panelRight - 0.05f, panelRight);
            Assert.True(rounded.Right > panelRight + 0.01f);
            Assert.Equal(rounded.Right, Layout.Title.RotatedExtent(label).Right, 3);
            Assert.False(Layout.Title.FitsPanel(label));
        }

        private static Vector2 DrawnTopLeft(NeonLabel label) => Layout.Title.DrawnTopLeft(label);

        private static NeonInkBounds RotatedBounds(NeonLabel label, Vector2 origin)
        {
            var pivot = Layout.Title.PivotPoint(label);
            var rotation = Matrix.CreateRotationZ(
                MathHelper.ToRadians(Layout.Title.RotationDegrees));
            float left = float.MaxValue, top = float.MaxValue;
            float right = float.MinValue, bottom = float.MinValue;
            foreach (var corner in new[]
                     {
                         origin,
                         origin + new Vector2(label.Size.X, 0f),
                         origin + label.Size,
                         origin + new Vector2(0f, label.Size.Y)
                     })
            {
                var rotated = pivot + Vector2.Transform(corner - pivot, rotation);
                left = MathF.Min(left, rotated.X);
                top = MathF.Min(top, rotated.Y);
                right = MathF.Max(right, rotated.X);
                bottom = MathF.Max(bottom, rotated.Y);
            }
            return new NeonInkBounds(left, top, right, bottom);
        }

        private static Mock<IFont> Marker62Font()
        {
            var sprite = SpriteFontXnb.ReadSpriteFont(
                Path.Combine(AppContext.BaseDirectory, "Content", "PermanentMarker-62.xnb"));
            var font = new Mock<IFont>();
            font.SetupGet(f => f.SpriteFont).Returns(sprite);
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns((string text) => sprite.MeasureString(text));
            return font;
        }

        private static NeonLabel MarkerTitleLabel(float height, float drop, float width)
        {
            var font = Marker62Font();
            var size = new Vector2(width, height);
            return new NeonLabel(new NeonRun(font.Object, "Title", Vector2.One), size, drop);
        }

        [Fact]
        public void Artist_ShouldSitUnderTheTitleInsideThePanel()
        {
            Assert.Equal(new Vector2(625f, 368f), Layout.Artist.Left);
            Assert.Equal(555, Layout.Artist.MaxWidth);
            Assert.Equal(1.3f, Layout.Artist.Spacing);
            Assert.Equal(NeonFace.Medium19, Layout.Artist.Face);
        }

        [Fact]
        public void Badge_ShouldPutTheMockupBoxAndThreeSliceArtWhereTheArtContractSays()
        {
            var box = Layout.Badge.Bounds(100f, 52f);

            Assert.Equal(625f, Layout.Badge.BoxLeft);
            Assert.Equal(162f, Layout.Badge.BoxTop);
            Assert.Equal(42f, Layout.Badge.Height);
            Assert.Equal(19f, Layout.Badge.PaddingX);
            Assert.Equal(1f, Layout.Badge.Border);
            Assert.Equal(22f, Layout.Badge.Gap);
            Assert.Equal(-10f, Layout.Badge.SkewDegrees);
            Assert.Equal(183f, Layout.Badge.TextCenterY);
            Assert.Equal(NeonFace.Black17, Layout.Badge.NameFace);
            Assert.Equal(0.9f, Layout.Badge.NameScale);
            Assert.Equal(0f, Layout.Badge.NameSpacing);
            Assert.Equal(NeonFace.Oxanium23, Layout.Badge.LevelFace);
            Assert.Equal(0.89f, Layout.Badge.LevelScale);
            Assert.Equal(-1f, Layout.Badge.LevelSpacing);
            Assert.Equal(214f, Layout.Badge.BoxWidth(100f, 52f), 3);
            Assert.Equal(new Rectangle(625, 162, 214, 42), box);
            Assert.Equal(new Vector2(645f, 183f), Layout.Badge.NameLeft(box));
            Assert.Equal(new Vector2(819f, 183f), Layout.Badge.LevelRight(box));
            Assert.Equal(278, Layout.Badge.ArtWidth);
            Assert.Equal(106, Layout.Badge.ArtHeight);
            Assert.Equal(32, Layout.Badge.ArtInset);
            Assert.Equal(48, Layout.Badge.ArtSlice);
            Assert.Equal(new Rectangle(593, 130, 278, 106), Layout.Badge.ArtBounds(box));
        }

        [Fact]
        public void Badge_NameMaxWidth_ShouldLeaveRoomForTheWholeLevelInsideThePanel()
        {
            const float levelWidth = 52f;

            var maxName = Layout.Badge.NameMaxWidth(levelWidth);
            var box = Layout.Badge.Bounds(maxName, levelWidth);

            Assert.Equal(441, maxName);
            Assert.Equal(555, box.Width);
            Assert.Equal(SongTransitionNeonLayout.Content.PanelLeft + SongTransitionNeonLayout.Content.PanelWidth,
                box.Right);
            Assert.Equal(0, Layout.Badge.NameMaxWidth(1000f));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(9)]
        public void Badge_TierColor_ShouldUseTheTierColourClampedToTheFiveColours(int tier)
        {
            Assert.Equal(
                NeonPalette.Tier(tier),
                SongTransitionNeonLayout.Badge.TierColor(tier));
        }

        [Fact]
        public void Facts_Cells_ShouldSpaceIconsAndValuesAcrossTheContentWidth()
        {
            var cells = Layout.Facts.Cells(424f, 45f, 55f, 75f);
            Assert.Equal(
                new[] { NeonIcon.Tempo, NeonIcon.Duration, NeonIcon.Notes },
                cells.Select(cell => cell.Icon));
            Assert.Equal(new Rectangle(625, 428, 36, 36), cells[0].IconBounds);
            Assert.Equal(new Rectangle(773, 428, 36, 36), cells[1].IconBounds);
            Assert.Equal(new Rectangle(931, 428, 36, 36), cells[2].IconBounds);
            Assert.Equal(new Vector2(668f, 445f), cells[0].ValueLeft);
            Assert.Equal(new Vector2(816f, 445f), cells[1].ValueLeft);
            Assert.Equal(new Vector2(974f, 445f), cells[2].ValueLeft);
            Assert.Equal(36, Layout.Facts.IconSize);
            Assert.Equal(7, Layout.Facts.IconTextGap);
            Assert.Equal(27, Layout.Facts.MinGap);
            Assert.Equal(13, Layout.Facts.PaddingY);
            Assert.Equal(428, Layout.Facts.IconTop);
            Assert.Equal(446f, Layout.Facts.IconCenterY);
            Assert.Equal(445f, Layout.Facts.ValueCenterY);
            Assert.Equal(358f, Layout.Facts.MinWidth(45f, 55f, 75f), 3);
            Assert.Equal(NeonFace.Oxanium23, Layout.Facts.ValueFace);
            Assert.Equal(0.87f, Layout.Facts.ValueScale);
            Assert.Equal(124, Layout.Facts.ValueMaxWidth);
            Assert.Equal(555f, Layout.Facts.MinWidth(
                Layout.Facts.ValueMaxWidth, Layout.Facts.ValueMaxWidth, Layout.Facts.ValueMaxWidth), 3);
        }

        [Fact]
        public void Facts_Cells_AtTheValueMaxWidth_ShouldFillThePanelWithMinimumGaps()
        {
            var cells = Layout.Facts.Cells(555f, 124f, 124f, 124f);

            Assert.Equal(new Rectangle(625, 428, 36, 36), cells[0].IconBounds);
            Assert.Equal(new Rectangle(819, 428, 36, 36), cells[1].IconBounds);
            Assert.Equal(new Rectangle(1013, 428, 36, 36), cells[2].IconBounds);
            Assert.Equal(new Vector2(668f, 445f), cells[0].ValueLeft);
            Assert.Equal(new Vector2(862f, 445f), cells[1].ValueLeft);
            Assert.Equal(new Vector2(1056f, 445f), cells[2].ValueLeft);
            Assert.Equal(1180f, cells[2].ValueLeft.X + 124f, 3);
        }

        [Fact]
        public void Facts_RulesAndCells_ShouldUseTheRuleYsAndFillTheWidth()
        {
            var cells = Layout.Facts.Cells(424f, 45f, 55f, 75f);

            Assert.Equal(new Rectangle(625, 414, 424, 1), Layout.Facts.TopRule(424f));
            Assert.Equal(new Rectangle(625, 477, 424, 1), Layout.Facts.BottomRule(424f));
            Assert.Equal(414f, Layout.Facts.RuleTopY);
            Assert.Equal(477f, Layout.Facts.RuleBottomY);
            Assert.Equal(
                SongTransitionNeonLayout.Content.PanelLeft + 424f,
                cells[2].ValueLeft.X + 75f,
                3);

            var tight = Layout.Facts.Cells(Layout.Facts.MinWidth(45f, 55f, 75f), 45f, 55f, 75f);
            Assert.Equal(new Rectangle(625, 428, 36, 36), tight[0].IconBounds);
            Assert.Equal(new Rectangle(740, 428, 36, 36), tight[1].IconBounds);
            Assert.Equal(new Rectangle(865, 428, 36, 36), tight[2].IconBounds);
        }

        [Fact]
        public void Status_ShouldPlaceLoadingPercentAndPlaybackOnTheMockupRow()
        {
            Assert.Equal(68f, Layout.Status.Left);
            Assert.Equal(1144f, Layout.Status.Width);
            Assert.Equal(52f, Layout.Status.Bottom);
            Assert.Equal(-9f, Layout.Status.SkewDegrees);
            Assert.Equal(new Vector2(68f, 626f), Layout.Status.LoadingLeft);
            Assert.Equal(new Vector2(1212f, 626f), Layout.Status.PercentRight);
            Assert.Equal(new Vector2(640f, 626f), Layout.Status.PlaybackCenter);
            Assert.Equal(NeonFace.Black17, Layout.Status.Face);
            Assert.Equal(0f, Layout.Status.Spacing);
            Assert.Equal(626f, Layout.Status.TextCenterY);
            Assert.Equal(900, Layout.Status.PlaybackMaxWidth);
            Assert.Equal(Layout.Status.TextCenterY, Layout.Status.LoadingLeft.Y);
            Assert.Equal(Layout.Status.TextCenterY, Layout.Status.PercentRight.Y);
            Assert.Equal(Layout.Status.TextCenterY, Layout.Status.PlaybackCenter.Y);
            Assert.True(Layout.Status.PlaybackCenter.X - Layout.Status.PlaybackMaxWidth / 2f > Layout.Status.LoadingLeft.X);
            Assert.True(Layout.Status.PlaybackCenter.X + Layout.Status.PlaybackMaxWidth / 2f < Layout.Status.PercentRight.X);
        }
    }
}
