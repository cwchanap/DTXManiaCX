using System;
using System.Threading;
using System.Threading.Tasks;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Lifecycle of the one-shot offline capture. <see cref="Disabled"/> represents
/// ordinary live play (no render directory configured).
/// </summary>
public enum OfflineCaptureState
{
    Disabled,
    Ready,
    Capturing,
    Finalizing,
    Done,
    Failed
}

/// <summary>
/// Thread-safe immutable capture telemetry: state and captured frame count only.
/// Failure details belong to the failing RPC response and logs.
/// </summary>
public sealed record OfflineCaptureSnapshot(
    OfflineCaptureState State,
    long CapturedFrameCount);

/// <summary>
/// Result of starting the one-shot capture on the update thread.
/// </summary>
public readonly record struct OfflineCaptureStartResult(
    bool Success,
    string? Error,
    string? OutputPath,
    OfflineCaptureSnapshot Snapshot);

/// <summary>
/// A sealed capture: an immutable frame count plus the encoder that must finish
/// off the game thread. Finalization is bounded by the caller's deadline and the
/// process lifecycle token, not by the requesting HTTP connection.
/// </summary>
public interface IOfflineCaptureSeal
{
    Task<OfflineCaptureFinalizeResult> FinalizeAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

/// <summary>
/// Result of sealing a capture on the update thread.
/// </summary>
public readonly record struct OfflineCaptureSealResult(
    bool Success,
    string? Error,
    IOfflineCaptureSeal? Capture,
    OfflineCaptureSnapshot Snapshot);

/// <summary>
/// Result of finalizing a sealed capture (encoder drain, publication or failure).
/// </summary>
public readonly record struct OfflineCaptureFinalizeResult(
    bool Success,
    string? Error,
    string? OutputPath,
    long FrameCount);

/// <summary>
/// Game-owned capture control consumed by the API layer. All members except
/// <see cref="GetSnapshot"/> are game-thread-only because they mutate render
/// session state.
/// </summary>
public interface IOfflineCaptureControl
{
    OfflineCaptureSnapshot GetSnapshot();

    OfflineCaptureStartResult StartCapture();

    OfflineCaptureSealResult StopCapture();
}
