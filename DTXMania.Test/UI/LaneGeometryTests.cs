using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.UI;

/// <summary>Today's and the CX Neon lane positions, and the scroll rules they share (DTXCX-93).</summary>
[Trait("Category", "Unit")]
public class LaneGeometryTests
{
    private static readonly int[] NeonCentres = { 324, 394, 465, 535, 605, 675, 745, 816, 886, 956 };
    private static LaneGeometry Neon => PerformanceNeonLayout.Geometry;

    [Fact]
    public void Classic_ShouldBeTodaysNumbers()
    {
        var classic = LaneGeometry.Classic;

        for (var lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
        {
            Assert.Equal(PerformanceUILayout.GetLaneRectangle(lane), classic.LaneRectangle(lane));
            Assert.Equal(PerformanceUILayout.GetLaneX(lane), classic.CentreX(lane));
        }
        Assert.Equal(561, classic.HitLineY);
        Assert.Equal((295, 853), (classic.AreaLeft, classic.AreaRight));
        Assert.Equal(new Point(15, 19), classic.TimingGlyph);
    }

    [Fact]
    public void Neon_ShouldHaveTenEqualLanesAroundTheMockupCentres()
    {
        Assert.Equal(NeonCentres, Enumerable.Range(0, 10).Select(Neon.CentreX));
        Assert.Equal(581, Neon.HitLineY);
        Assert.Equal((285, 995), (Neon.AreaLeft, Neon.AreaRight));
        Assert.Equal(289, Neon.LaneRectangle(0).Left);
        Assert.Equal(991, Neon.LaneRectangle(9).Right);
        for (var lane = 0; lane < 10; lane++)
        {
            var box = Neon.LaneRectangle(lane);
            Assert.InRange(box.Width, 70, 71);
            Assert.InRange(Neon.CentreX(lane) - (box.X + box.Width / 2f), -0.5f, 0.5f);
            if (lane > 0)
                Assert.Equal(Neon.LaneRectangle(lane - 1).Right, box.Left);
        }
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(400)]
    public void Scroll_Neon_NoteShouldAppearAboveTheScreenAndReachTheHitLineOnTime(int scrollSpeed)
    {
        const double noteMs = 60_000;
        var speed = LaneScroll.PixelsPerMs(scrollSpeed);
        var chipHeight = PerformanceNeonLayout.ChipCell(0).Height;

        var lookAhead = LaneScroll.LookAheadMs(Neon.HitLineY, speed, chipHeight);
        var first = LaneScroll.NoteY(Neon.HitLineY, speed, noteMs, noteMs - lookAhead);

        Assert.Equal(Neon.HitLineY, LaneScroll.NoteY(Neon.HitLineY, speed, noteMs, noteMs), 6);
        Assert.True(first + chipHeight / 2.0 <= 1e-6, $"first appears at {first}");
    }

    [Fact]
    public void Scroll_PastTheLine_ShouldLastUntilTheChipLeavesTheScreen()
    {
        double speed = LaneScroll.PixelsPerMs(400);

        double y = LaneScroll.NoteY(581, speed, 0, LaneScroll.PastMs(581, speed, 64));

        Assert.Equal(752, y, 6);
        Assert.False(LaneScroll.IsBelowScreen(752, 64));
        Assert.True(LaneScroll.IsBelowScreen(752.001, 64));
    }

    [Fact]
    public void SparkX_ShouldBeNxsOnTheClassicScreenAndTheLaneCentreOnNeon()
    {
        Assert.Equal(
            new[] { 327, 391, 444, 496, 550, 613, 669, 718, 784, 834 },
            Enumerable.Range(0, 10).Select(LaneGeometry.Classic.SparkX));
        Assert.All(Enumerable.Range(0, 10), lane => Assert.Equal(Neon.CentreX(lane), Neon.SparkX(lane)));
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(400)]
    public void Chips_Neon_BodyShouldBeCentredOnTheLaneAndTheHitLineAtTheNotesTime(int scrollSpeed)
    {
        var speed = LaneScroll.PixelsPerMs(scrollSpeed);
        var noteY = LaneScroll.NoteY(Neon.HitLineY, speed, 5000, 5000);

        for (var lane = 0; lane < 10; lane++)
        {
            var cell = PerformanceNeonLayout.ChipBounds(lane, noteY);
            var body = new Rectangle(cell.Location + PerformanceNeonLayout.ChipBodyOffset, PerformanceNeonLayout.ChipBody);

            Assert.Equal(new Point(80, 33), cell.Size);
            Assert.Equal(NeonCentres[lane], body.Left + 31);
            Assert.Equal(NeonCentres[lane], body.Right - 31);
            // 15 rows: seven above the hit line's row and seven below.
            Assert.Equal((581 - 7, 581 + 8), (body.Top, body.Bottom));
        }
    }

    [Theory]
    [InlineData(100.49, 84)]
    [InlineData(100.5, 85)]
    [InlineData(-0.5, -16)]
    public void Chips_Neon_ShouldRoundTheNoteHeightHalfUp(double noteY, int top) =>
        Assert.Equal(top, PerformanceNeonLayout.ChipBounds(0, noteY).Top);

    [Fact]
    public void Sparks_WithNeonGeometry_ShouldStartOnEachLanesCentreAtTheHitLine()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns(() => new Mock<ITexture>().Object);
        using var manager = new NxAttackEffectManager(resources.Object, random: new Random(0), geometry: Neon);

        for (var lane = 0; lane < 10; lane++)
        {
            manager.ClearAll();
            manager.Spawn(lane, JudgementType.Perfect);

            var origin = new Vector2(Neon.CentreX(lane), 581);
            Assert.NotEmpty(manager.ActivePrimarySparksForTesting);
            Assert.All(manager.ActivePrimarySparksForTesting, spark => Assert.Equal(origin, spark.Position));
            Assert.All(manager.ActiveParticlesForTesting, particle => Assert.Equal(origin, particle.Position));
        }
    }

    [Theory]
    [InlineData(-117)]
    [InlineData(-5)]
    [InlineData(48)]
    public void TimingNumber_WithNeonGeometry_ShouldBeCentredOnTheLaneBelowTheWord(int delta)
    {
        for (var lane = 0; lane < 10; lane++)
        {
            var draws = DrawTimingNumber(Neon, lane, delta);

            var run = draws.Aggregate(Rectangle.Union);
            Assert.All(draws, d => Assert.Equal(new Point(11, 14), d.Size));
            Assert.Equal(delta.ToString().Length * 11, run.Width);
            Assert.InRange((run.Left + run.Right) / 2f - Neon.CentreX(lane), -0.5f, 0.5f);
            Assert.Equal(PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextCenterY(lane) + 14, run.Top);
        }
    }

    [Fact]
    public void TimingNumber_WithDefaultGeometry_ShouldStayWhereItIsToday()
    {
        for (var lane = 0; lane < 10; lane++)
        {
            var draws = DrawTimingNumber(null, lane, -117);

            var position = LaneGeometry.Classic.TimingNumberPosition(lane, 4);
            Assert.Equal(
                Enumerable.Range(0, 4).Select(i => new Rectangle(
                    (int)MathF.Round(position.X + i * 15), (int)MathF.Round(position.Y), 15, 19)),
                draws);
            Assert.Equal(PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextCenterY(lane) + 13, draws[0].Top);
        }
    }

    private static List<Rectangle> DrawTimingNumber(LaneGeometry? geometry, int lane, int delta)
    {
        var draws = new List<Rectangle>();
        var texture = new Mock<ITexture>();
        texture.Setup(t => t.Draw(
                It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback<SpriteBatch, Rectangle, Rectangle?, Color, float, Vector2, SpriteEffects, float>(
                (_, destination, _, _, _, _, _, _) => draws.Add(destination));
        using var display = HitTimingFeedbackDisplay.CreateForTesting(
            texture.Object, isInvalidTexture: _ => false, geometry: geometry);

        display.Spawn(new JudgementEvent(1, lane, delta, JudgementType.Great));
        display.Draw((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)));
        return draws;
    }
}
