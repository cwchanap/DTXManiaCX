using System.Threading;
using DTXMania.Game.Lib.Stage;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Remembers the captured index of the first frame each stage drew, paired with
/// that stage, so telemetry never reports one stage's first frame for another.
/// The game thread records draws; API threads read the pair as one value.
/// </summary>
internal sealed class StageFirstFrameTracker
{
    private sealed record Entry(IStage? Stage, long? FirstCapturedFrame);

    private Entry? _entry;

    /// <summary>
    /// Call before drawing a frame. When the stage differs from the last drawn
    /// one, records <paramref name="capturedFrameCount"/> (the index the frame
    /// about to be drawn will get, or null when it will not be captured).
    /// </summary>
    public void ObserveDraw(IStage? stage, long? capturedFrameCount)
    {
        var current = Volatile.Read(ref _entry);
        if (current is not null && ReferenceEquals(current.Stage, stage))
            return;

        Volatile.Write(ref _entry, new Entry(stage, capturedFrameCount));
    }

    /// <summary>
    /// The first captured frame of <paramref name="stage"/>, or null when that
    /// stage has not drawn yet (it only just became current), was not captured,
    /// or is not the stage the last recorded draw belonged to.
    /// </summary>
    public long? GetFirstCapturedFrame(IStage? stage)
    {
        var entry = Volatile.Read(ref _entry);
        return stage is not null && entry is not null && ReferenceEquals(entry.Stage, stage)
            ? entry.FirstCapturedFrame
            : null;
    }
}
