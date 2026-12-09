using DTXMania.VideoRecorder.Media;

namespace DTXMania.VideoRecorder.Tests.Media;

public sealed class FrameComparisonTests
{
    private const int Width = 16;
    private const int Height = 9;
    private const int FrameBytes = Width * Height * 3;

    [Fact]
    public void Compare_IdenticalFrames_ShouldReportNoDifference()
    {
        var frame = GradientFrame(seed: 0);

        var difference = FrameComparison.Compare(frame, frame, perSampleTolerance: 8);

        Assert.Equal(0.0, difference.MeanAbsoluteError);
        Assert.Equal(0, difference.MaxChannelDelta);
        Assert.Equal(0.0, difference.FractionAboveTolerance);
    }

    [Fact]
    public void Compare_SmallLossyNoise_ShouldStayWithinTolerance()
    {
        var reference = GradientFrame(seed: 0);
        var candidate = (byte[])reference.Clone();
        // Deterministic ±3 noise on every fourth sample, emulating codec rounding.
        for (var i = 0; i < candidate.Length; i += 4)
        {
            candidate[i] = (byte)Math.Clamp(candidate[i] + (i % 8 == 0 ? 3 : -3), 0, 255);
        }

        var difference = FrameComparison.Compare(reference, candidate, perSampleTolerance: 4);

        Assert.InRange(difference.MeanAbsoluteError, 0.0, 1.0);
        Assert.InRange(difference.MaxChannelDelta, 0, 3);
        Assert.Equal(0.0, difference.FractionAboveTolerance);
    }

    [Fact]
    public void Compare_VerticallyFlippedFrame_ShouldExceedTheTolerance()
    {
        var reference = GradientFrame(seed: 1);
        var candidate = new byte[FrameBytes];
        for (var y = 0; y < Height; y++)
        {
            var source = (Height - 1 - y) * Width * 3;
            reference.AsSpan(source, Width * 3).CopyTo(candidate.AsSpan(y * Width * 3, Width * 3));
        }

        var difference = FrameComparison.Compare(reference, candidate, perSampleTolerance: 12);

        Assert.True(
            difference.FractionAboveTolerance > 0.5,
            $"A vertical flip must not compare as a match ({difference.FractionAboveTolerance:P1} above tolerance).");
        Assert.True(difference.MeanAbsoluteError > 10.0);
    }

    [Fact]
    public void FindBestMatch_ShouldPickTheClosestFrameInTheBoundedRange()
    {
        var reference = GradientFrame(seed: 2);
        var close = (byte[])reference.Clone();
        for (var i = 1; i < close.Length; i += 5)
        {
            close[i] = (byte)Math.Clamp(close[i] + 2, 0, 255);
        }

        var frames = new byte[FrameBytes * 3];
        // Frame 0: unrelated, frame 1: close (small noise), frame 2: unrelated.
        FramesAt(frames, 0).Fill(0);
        close.CopyTo(frames, FrameBytes);
        FramesAt(frames, 2).Fill(255);

        var (index, difference) = FrameComparison.FindBestMatch(
            reference, frames, FrameBytes, perSampleTolerance: 12);

        Assert.Equal(1, index);
        Assert.InRange(difference.MeanAbsoluteError, 0.0, 1.0);
    }

    [Fact]
    public void FindBestMatch_WhenFramesAreNotWhole_ShouldThrow()
    {
        var reference = new byte[FrameBytes];
        var frames = new byte[FrameBytes + 1];

        Assert.Throws<ArgumentException>(() =>
            FrameComparison.FindBestMatch(reference, frames, FrameBytes, perSampleTolerance: 8));
    }

    [Fact]
    public void Compare_WhenReferenceAndCandidateDifferInLength_ShouldThrow()
    {
        Assert.Throws<ArgumentException>(() =>
            FrameComparison.Compare(new byte[FrameBytes], new byte[FrameBytes - 1], perSampleTolerance: 8));
    }

    private static byte[] GradientFrame(int seed)
    {
        var frame = new byte[FrameBytes];
        var random = new Random(1019 + seed);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var offset = (y * Width + x) * 3;
                frame[offset] = (byte)(x * 255 / (Width - 1));
                frame[offset + 1] = (byte)(y * 255 / (Height - 1));
                frame[offset + 2] = (byte)random.Next(64, 192);
            }
        }

        return frame;
    }

    private static Span<byte> FramesAt(byte[] frames, int frameIndex) =>
        frames.AsSpan(frameIndex * FrameBytes, FrameBytes);
}
