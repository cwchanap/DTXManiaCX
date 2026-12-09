using System;
using System.Diagnostics;
using System.Threading;
using DTXMania.Game.Lib.Config;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Integer 60-fps media clock for offline render mode (HPA-1019).
/// </summary>
/// <remarks>
/// Every completed Update/Draw pair advances the frame index by exactly one, and all
/// derived values (elapsed time, Stopwatch-compatible ticks) come from that integer
/// index through integer division, so wall-clock pacing can never accumulate drift.
/// The clock also records Update/Draw pairing: a frame is only considered complete
/// after both halves ran, which lets the capture path fail on skipped or duplicated
/// halves instead of silently dropping media time.
/// </remarks>
public sealed class FixedFrameClock
{
    private long _completedFrames;
    private bool _updatePending;

    /// <summary>Frame rate of the fixed media clock.</summary>
    public static int FramesPerSecond => GameConstants.OfflineCapture.FramesPerSecond;

    /// <summary>
    /// Number of completed Update/Draw pairs since process start. This is also the
    /// logical tick of the Update currently being prepared.
    /// </summary>
    public long CompletedFrameCount => Volatile.Read(ref _completedFrames);

    /// <summary>True while an Update has run without its matching Draw.</summary>
    public bool HasPendingUpdate => _updatePending;

    /// <summary>Elapsed media time derived from the completed frame index.</summary>
    public TimeSpan Elapsed => GetElapsedAt(_completedFrames);

    /// <summary>
    /// Media time at an arbitrary frame index, derived by rational integer
    /// division from that index so no per-frame rounding is accumulated.
    /// </summary>
    public TimeSpan GetElapsedAt(long frameIndex) =>
        TimeSpan.FromTicks(frameIndex * TimeSpan.TicksPerSecond / FramesPerSecond);

    /// <summary>
    /// Delta for the current logical frame, taken as the difference of adjacent
    /// rational frame timestamps. The per-frame values alternate between the two
    /// integer tick neighbours so their sum over any span telescopes back to the
    /// exact rational elapsed time (no rounding drift).
    /// </summary>
    public TimeSpan FrameDelta => GetElapsedAt(_completedFrames + 1) - GetElapsedAt(_completedFrames);

    /// <summary>
    /// Stopwatch-compatible ticks for the current frame index, used as the
    /// PerformanceStage real-time clock so its logical song time advances by
    /// exactly one frame per completed pair.
    /// </summary>
    public long GetTimestamp() =>
        (long)((Int128)Volatile.Read(ref _completedFrames) * Stopwatch.Frequency / FramesPerSecond);

    /// <summary>Game time for the current logical frame.</summary>
    public GameTime CreateGameTime() => new(Elapsed, FrameDelta);

    /// <summary>
    /// Marks the start of an Update. Returns false when the previous Update never
    /// received its Draw (a skipped draw); callers fail the capture in that case.
    /// </summary>
    public bool BeginUpdate()
    {
        var paired = !_updatePending;
        _updatePending = true;
        return paired;
    }

    /// <summary>
    /// Marks the end of a successful Draw for the pending Update and advances the
    /// media clock by exactly one frame. Returns false when no Update preceded this
    /// Draw (a duplicated draw); the index does not advance in that case.
    /// </summary>
    public bool CompleteDraw()
    {
        if (!_updatePending)
        {
            return false;
        }

        _updatePending = false;
        _completedFrames++;
        return true;
    }
}
