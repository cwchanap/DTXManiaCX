using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Process;
using DTXMania.Automation.Telemetry;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// The narrow game-control surface owned by the recorder workflow. The
/// Automation process and JSON-RPC primitives stay behind this seam so the
/// journey can be tested without launching CX.
/// </summary>
internal interface IGameRecordingControl : IAsyncDisposable
{
    string StandardOutput { get; }

    string StandardError { get; }

    void Start(GameProcessStartOptions options);

    Task WaitForStartupAsync(TimeSpan timeout, CancellationToken token);

    Task<GameStateSnapshot> GetGameStateAsync(CancellationToken token);

    Task SendKeyAsync(string key, TimeSpan hold, CancellationToken token);

    Task PrepareVideoChartAsync(string chartPath, CancellationToken token);

    Task<string?> TakeScreenshotBase64Async(CancellationToken token);

    Task StartPreparedPreviewAsync(CancellationToken token);

    Task ActivatePreparedChartAsync(CancellationToken token);

    /// <summary>
    /// Starts the one-shot offline capture (HPA-1019 typed RPC). Only valid
    /// in a render-mode game; live games reject it.
    /// </summary>
    Task<CaptureStartResult> StartCaptureAsync(CancellationToken token);

    /// <summary>
    /// Seals the completed capture and waits for the finalized video. The
    /// caller gives this call a deadline that budgets encoding and probing.
    /// </summary>
    Task<CaptureStopResult> StopCaptureAsync(CancellationToken token);
}
