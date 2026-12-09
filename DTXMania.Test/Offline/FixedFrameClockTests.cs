using System;
using System.Diagnostics;
using DTXMania.Game.Lib.Offline;

namespace DTXMania.Test.Offline;

[Trait("Category", "Unit")]
public sealed class FixedFrameClockTests
{
    [Fact]
    public void Elapsed_ShouldDeriveFromFrameIndexWithoutAccumulatedDrift()
    {
        var clock = new FixedFrameClock();
        long[] checkpoints = { 0, 1, 59, 60, 61, 599, 600, 3_599, 3_600, 86_399, 86_400 };

        var completed = 0L;
        foreach (var checkpoint in checkpoints)
        {
            while (completed < checkpoint)
            {
                Assert.True(clock.BeginUpdate());
                Assert.True(clock.CompleteDraw());
                completed++;
            }

            var expected = TimeSpan.FromTicks(
                checkpoint * TimeSpan.TicksPerSecond / FixedFrameClock.FramesPerSecond);
            Assert.Equal(expected, clock.Elapsed);
            Assert.Equal(checkpoint, clock.CompletedFrameCount);
        }
    }

    [Fact]
    public void FixedDelta_ShouldBeOneSixtiethOfASecondWithinOneTick()
    {
        var clock = new FixedFrameClock();

        var exactTicks = TimeSpan.TicksPerSecond / (double)FixedFrameClock.FramesPerSecond;
        Assert.InRange(
            (double)clock.FixedDelta.Ticks,
            Math.Floor(exactTicks),
            Math.Ceiling(exactTicks));
    }

    [Fact]
    public void CreateGameTime_ShouldCarryCumulativeElapsedAndFixedDelta()
    {
        var clock = new FixedFrameClock();
        for (var i = 0; i < 120; i++)
        {
            Assert.True(clock.BeginUpdate());
            Assert.True(clock.CompleteDraw());
        }

        var gameTime = clock.CreateGameTime();

        Assert.Equal(clock.Elapsed, gameTime.TotalGameTime);
        Assert.Equal(TimeSpan.FromSeconds(2), gameTime.TotalGameTime);
        Assert.Equal(clock.FixedDelta, gameTime.ElapsedGameTime);
    }

    [Fact]
    public void GetTimestamp_ShouldBeMonotonicAndFollowFrameIndex()
    {
        var clock = new FixedFrameClock();
        var previous = clock.GetTimestamp();

        for (var i = 0; i < 600; i++)
        {
            Assert.True(clock.BeginUpdate());
            Assert.True(clock.CompleteDraw());
            var current = clock.GetTimestamp();
            Assert.True(current > previous, $"Timestamp did not advance at frame {i}.");
            previous = current;
        }

        var expected = (long)((Int128)clock.CompletedFrameCount * Stopwatch.Frequency
            / FixedFrameClock.FramesPerSecond);
        Assert.Equal(expected, clock.GetTimestamp());
    }

    [Fact]
    public void BeginUpdate_WhenPreviousUpdateHasNoDraw_ShouldReportMissingPair()
    {
        var clock = new FixedFrameClock();

        Assert.True(clock.BeginUpdate());
        Assert.True(clock.HasPendingUpdate);
        Assert.False(clock.BeginUpdate());
        Assert.Equal(0, clock.CompletedFrameCount);
    }

    [Fact]
    public void CompleteDraw_WithoutUpdate_ShouldNotAdvanceMediaTime()
    {
        var clock = new FixedFrameClock();

        Assert.False(clock.CompleteDraw());
        Assert.Equal(0, clock.CompletedFrameCount);
        Assert.Equal(TimeSpan.Zero, clock.Elapsed);
    }

    [Fact]
    public void PairedUpdateAndDraw_ShouldAdvanceExactlyOneFramePerPair()
    {
        var clock = new FixedFrameClock();

        // Simulate arbitrary wall pacing: the clock must only depend on pairs.
        for (var i = 0; i < 1_000; i++)
        {
            if (i % 7 == 0)
            {
                Thread.Sleep(1);
            }

            Assert.True(clock.BeginUpdate());
            Assert.True(clock.CompleteDraw());
            Assert.Equal(i + 1, clock.CompletedFrameCount);
        }

        Assert.Equal(
            TimeSpan.FromTicks(1_000 * TimeSpan.TicksPerSecond / FixedFrameClock.FramesPerSecond),
            clock.Elapsed);
    }
}
