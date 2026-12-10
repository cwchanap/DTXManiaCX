namespace DTXMania.VideoRecorder.Media;

/// <summary>
/// Downscaled RGB frame comparison for the single HPA-1019 render visual check
/// (orientation, layout and colors of the captured video against the game's
/// screenshot). The caller decodes both images to the same small RGB24 grid
/// (area downscale), which averages out YUV420p chroma subsampling and lossy
/// H.264 ringing while keeping positional differences meaningful.
/// </summary>
public static class FrameComparison
{
    /// <summary>
    /// Difference metrics for one reference/candidate RGB24 pair, each channel
    /// sample in 0..255.
    /// </summary>
    public readonly record struct FrameDifference(
        double MeanAbsoluteError,
        int MaxChannelDelta,
        double FractionAboveTolerance);

    /// <summary>
    /// Measures <paramref name="candidateRgb"/> against
    /// <paramref name="referenceRgb"/> (identical lengths required).
    /// </summary>
    public static FrameDifference Compare(
        ReadOnlySpan<byte> referenceRgb,
        ReadOnlySpan<byte> candidateRgb,
        int perSampleTolerance)
    {
        if (referenceRgb.Length != candidateRgb.Length)
        {
            throw new ArgumentException(
                "The reference and candidate frames must have identical byte lengths.",
                nameof(candidateRgb));
        }

        if (referenceRgb.Length == 0)
        {
            throw new ArgumentException(
                "The frames to compare must not be empty.",
                nameof(referenceRgb));
        }

        if (perSampleTolerance is < 0 or > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(perSampleTolerance));
        }

        long sum = 0;
        var max = 0;
        var above = 0;
        for (var i = 0; i < referenceRgb.Length; i++)
        {
            var delta = Math.Abs(referenceRgb[i] - candidateRgb[i]);
            sum += delta;
            if (delta > max)
            {
                max = delta;
            }

            if (delta > perSampleTolerance)
            {
                above++;
            }
        }

        return new FrameDifference(
            sum / (double)referenceRgb.Length,
            max,
            above / (double)referenceRgb.Length);
    }

    /// <summary>
    /// Compares the reference frame against every fixed-size candidate frame and
    /// returns the closest one (lowest mean absolute error; the first wins ties)
    /// plus its metrics. The frame order follows the decoded candidate range.
    /// </summary>
    public static (int FrameIndex, FrameDifference Difference) FindBestMatch(
        ReadOnlySpan<byte> referenceRgb,
        ReadOnlySpan<byte> framesRgb,
        int frameByteCount,
        int perSampleTolerance,
        double maxMeanAbsoluteError = double.PositiveInfinity,
        double maxFractionAboveTolerance = double.PositiveInfinity,
        int maxChannelDelta = int.MaxValue)
    {
        if (frameByteCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameByteCount));
        }

        if (referenceRgb.Length != frameByteCount)
        {
            throw new ArgumentException(
                "The reference frame must expose exactly one frame of RGB bytes.",
                nameof(referenceRgb));
        }

        if (framesRgb.Length == 0 || framesRgb.Length % frameByteCount != 0)
        {
            throw new ArgumentException(
                "The candidate byte buffer must hold one or more complete frames.",
                nameof(framesRgb));
        }

        var bestIndex = -1;
        var best = default(FrameDifference);
        var qualifyingIndex = -1;
        var qualifying = default(FrameDifference);
        var frameCount = framesRgb.Length / frameByteCount;
        for (var index = 0; index < frameCount; index++)
        {
            var difference = Compare(
                referenceRgb,
                framesRgb.Slice(index * frameByteCount, frameByteCount),
                perSampleTolerance);
            if (bestIndex < 0 || difference.MeanAbsoluteError < best.MeanAbsoluteError)
            {
                bestIndex = index;
                best = difference;
            }

            // A frame that passes every tolerance wins over a lower-mean frame
            // that breaches one limit (e.g. a single large channel delta).
            var passesAll =
                difference.MeanAbsoluteError <= maxMeanAbsoluteError
                && difference.FractionAboveTolerance <= maxFractionAboveTolerance
                && difference.MaxChannelDelta <= maxChannelDelta;
            if (passesAll
                && (qualifyingIndex < 0 || difference.MeanAbsoluteError < qualifying.MeanAbsoluteError))
            {
                qualifyingIndex = index;
                qualifying = difference;
            }
        }

        // No frame passes every limit: keep the closest candidate for diagnostics.
        return qualifyingIndex >= 0 ? (qualifyingIndex, qualifying) : (bestIndex, best);
    }
}
