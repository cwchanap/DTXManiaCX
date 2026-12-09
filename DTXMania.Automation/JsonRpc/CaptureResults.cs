namespace DTXMania.Automation.JsonRpc;

/// <summary>
/// Session metadata returned by the game's startCapture command (HPA-1019).
/// The output path is chosen by the game; callers never supply one.
/// </summary>
public sealed record CaptureStartResult(
    string? State,
    long CapturedFrameCount,
    string OutputPath);

/// <summary>
/// Finalized video path and sealed frame count returned by stopCapture (HPA-1019).
/// </summary>
public sealed record CaptureStopResult(
    string OutputPath,
    long FrameCount,
    string? State);
