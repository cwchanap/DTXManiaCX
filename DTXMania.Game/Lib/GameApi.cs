using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DTXMania.Game.Lib;

/// <summary>
/// Interface for game API that MCP server can connect to
/// </summary>
public interface IGameApi
{
    /// <summary>
    /// Get the current game state
    /// </summary>
    Task<GameState> GetGameStateAsync();

    /// <summary>
    /// Send input to the game
    /// </summary>
    Task<bool> SendInputAsync(GameInput input);

    /// <summary>
    /// Get game window information
    /// </summary>
    Task<GameWindowInfo> GetWindowInfoAsync();

    /// <summary>
    /// Capture a screenshot of the current frame as a PNG byte array.
    /// This is fulfilled on the game's main thread during the next Draw() call.
    /// </summary>
    Task<byte[]?> TakeScreenshotAsync();

    /// <summary>
    /// Request a stage transition to the named stage.
    /// The actual transition is queued and executed on the game's main Update() thread.
    /// </summary>
    /// <param name="stageName">The stage name (e.g. "Title", "SongSelect"). Case-insensitive.</param>
    Task<bool> ChangeStageAsync(string stageName);

    /// <summary>
    /// Prepares a chart preview on the Song Select update thread.
    /// </summary>
    /// <param name="chartPath">Fully qualified path to the chart file.</param>
    /// <param name="cancellationToken">Optional token to cancel the queued command.</param>
    Task<PreparedChartCommandResult> PrepareVideoChartAsync(
        string chartPath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts the prepared chart preview on the Song Select update thread.
    /// </summary>
    /// <param name="cancellationToken">Optional token to cancel the queued command.</param>
    Task<PreparedChartCommandResult> StartPreparedPreviewAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Activates the prepared chart on the Song Select update thread.
    /// </summary>
    /// <param name="cancellationToken">Optional token to cancel the queued command.</param>
    Task<PreparedChartCommandResult> ActivatePreparedChartAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels the prepared chart preview on the Song Select update thread.
    /// </summary>
    /// <param name="cancellationToken">Optional token to cancel the queued command.</param>
    Task<PreparedChartCommandResult> CancelPreparedChartAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts the one-shot offline capture on the game's update thread (HPA-1019).
    /// Requires a render-mode process (DTXMANIA_RENDER_DIR set at launch), the
    /// Ready state, and the v1 capture settings (100% speed, 0 semitones, metronome
    /// off). Returns the session's output path and current telemetry snapshot.
    /// </summary>
    Task<CaptureStartCommandResult> StartCaptureAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Seals the completed capture frames on the game's update thread and returns
    /// after the encoder finalized the video. Once the game thread accepted the
    /// stop, finalization ignores request cancellation and runs to its bounded
    /// server deadline or process-exit cancellation.
    /// </summary>
    Task<CaptureStopCommandResult> StopCaptureAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Check if game is running
    /// </summary>
    bool IsRunning { get; }
}

/// <summary>
/// Result returned by an explicit prepared-chart command.
/// </summary>
public readonly record struct PreparedChartCommandResult(bool Success, string? Error);

/// <summary>
/// Result returned by startCapture: session metadata only (never a caller-chosen path).
/// </summary>
public readonly record struct CaptureStartCommandResult(
    bool Success,
    string? Error,
    string? State,
    long CapturedFrameCount,
    string? OutputPath);

/// <summary>
/// Result returned by stopCapture: published output path and sealed frame count.
/// </summary>
public readonly record struct CaptureStopCommandResult(
    bool Success,
    string? Error,
    string? OutputPath,
    long FrameCount,
    string? State);

/// <summary>
/// Represents the current state of the game
/// </summary>
public class GameState
{
    public float PlayerPositionX { get; set; }
    public float PlayerPositionY { get; set; }
    public int Score { get; set; }
    public int Level { get; set; }
    public string CurrentStage { get; set; } = string.Empty;
    public Dictionary<string, object> CustomData { get; set; } = new();
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Represents input to send to the game
/// </summary>
public class GameInput
{
    public InputType Type { get; set; }
    public JsonElement? Data { get; set; }
}

/// <summary>
/// Types of input that can be sent to the game. Explicit numeric values are assigned so the
/// JSON-RPC integer wire values stay stable even if new members are inserted or reordered later.
/// </summary>
public enum InputType
{
    MouseClick = 0,
    MouseMove = 1,
    KeyPress = 2,
    KeyRelease = 3,
    /// <summary>
    /// Inject a MIDI note-on event. Only honored when the active MIDI device backend
    /// implements <c>IMidiNoteInjector</c>; the production <c>DryWetMidiDeviceBackend</c>
    /// does not, so injection is a no-op (returns <c>false</c>) unless the simulated
    /// backend is enabled via <c>DTXMANIA_ENABLE_SIMULATED_MIDI=1</c>.
    /// </summary>
    MidiNoteOn = 4,
    /// <summary>
    /// Inject a MIDI note-off event. Subject to the same backend requirement as
    /// <see cref="MidiNoteOn"/>; a no-op (returns <c>false</c>) on the production
    /// <c>DryWetMidiDeviceBackend</c>.
    /// </summary>
    MidiNoteOff = 5
}

/// <summary>
/// Game window information
/// </summary>
public class GameWindowInfo
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool IsVisible { get; set; }
}
