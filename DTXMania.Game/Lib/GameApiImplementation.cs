using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System.Text.Json;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Game.Lib;

public interface IGameContext
{
    IStageManager? StageManager { get; }
    IConfigManager? ConfigManager { get; }
    IInputManager? InputManager { get; }
    IGraphicsManager? GraphicsManager { get; }
    IResourceManager? ResourceManager { get; }

    /// <summary>
    /// Queues an action to run on the game's main thread during the next Update() tick.
    /// </summary>
    void QueueMainThreadAction(Action action);

    /// <summary>
    /// Schedules a screenshot capture to occur on the next Draw() call.
    /// Returns PNG bytes when fulfilled on the main thread.
    /// </summary>
    Task<byte[]?> CaptureScreenshotAsync();

    /// <summary>
    /// Game-owned offline capture control (HPA-1019); null for live play
    /// (DTXMANIA_RENDER_DIR unset at launch).
    /// </summary>
    IOfflineCaptureControl? OfflineCapture { get; }

    /// <summary>
    /// Captured frame index of the first frame <paramref name="stage"/> drew, or
    /// null when that frame was not captured (live play, or the stage started
    /// before the capture) or the stage has not drawn yet. Lets a render trim
    /// around stage changes to the exact frame.
    /// </summary>
    long? GetStageFirstCapturedFrame(DTXMania.Game.Lib.Stage.IStage? stage) => null;
}

/// <summary>
/// Implementation of IGameApi for the DTXMania game
/// </summary>
public class GameApiImplementation : IGameApi, IDisposable
{
    private readonly IGameContext _game;
    private readonly object _lock = new object();
    private readonly ILogger<GameApiImplementation>? _logger;
    private readonly CancellationTokenSource _lifecycleCancellation = new();
    private readonly HashSet<PendingCommandBase> _pendingCommands = new();
    private readonly TimeSpan _captureFinalizeTimeout;
    private bool _disposed;

    private const string PreparedCommandCanceledError = "The prepared chart command was canceled.";
    private const string CaptureCommandCanceledError = "The capture command was canceled.";
    private const string CaptureCommandFailedError = "The capture command could not be completed.";
    private const string CaptureNotEnabledError =
        "Offline capture is not enabled in this process. Launch the game with DTXMANIA_RENDER_DIR set to an absolute output directory.";

    public GameApiImplementation(IGameContext game, ILogger<GameApiImplementation>? logger = null)
        : this(game, logger, captureFinalizeTimeout: null)
    {
    }

    internal GameApiImplementation(
        IGameContext game,
        ILogger<GameApiImplementation>? logger,
        TimeSpan? captureFinalizeTimeout)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _logger = logger;
        _captureFinalizeTimeout = captureFinalizeTimeout
            ?? TimeSpan.FromSeconds(GameConstants.OfflineCapture.CaptureFinalizeTimeoutSeconds);
        if (_captureFinalizeTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(captureFinalizeTimeout),
                "The capture finalization timeout must be positive.");
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (_lock)
                return !_disposed;
        }
    }

    /// <summary>
    /// Number of main-thread commands still queued or executing. Test seam for the
    /// HTTP-abort-before-dispatch contract; not used by production callers.
    /// </summary>
    internal int PendingCommandCount
    {
        get
        {
            lock (_lock)
                return _pendingCommands.Count;
        }
    }

    public async Task<GameState> GetGameStateAsync()
    {
        return await Task.FromResult(GetGameStateSafe());
    }

    private GameState GetGameStateSafe()
    {
        lock (_lock)
        {
            try
            {
                // This is a simplified implementation
                // In a real game, you'd get actual game state from the game logic
                var gameState = new GameState
                {
                    PlayerPositionX = 0, // Would get from actual player position
                    PlayerPositionY = 0, // Would get from actual player position
                    Score = 0, // Would get from actual score
                    Level = 1, // Would get from actual level
                    CurrentStage = _game.StageManager?.CurrentStage?.ToString() ?? "Unknown",
                    CustomData = new Dictionary<string, object>
                    {
                        ["game_name"] = "DTXManiaCX",
                        ["platform"] = Environment.OSVersion.Platform.ToString(),
                        ["config_screen_width"] = _game.ConfigManager?.Config?.ScreenWidth ?? 0,
                        ["config_screen_height"] = _game.ConfigManager?.Config?.ScreenHeight ?? 0,
                        ["telemetry"] = BuildTelemetrySnapshot()
                    },
                    Timestamp = DateTime.UtcNow
                };

                return gameState;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error getting game state");
                // Return safe fallback state if game state access fails
                return new GameState
                {
                    PlayerPositionX = 0,
                    PlayerPositionY = 0,
                    Score = 0,
                    Level = 1,
                    CurrentStage = "Error",
                    CustomData = new Dictionary<string, object>
                    {
                        ["error"] = SanitizeExceptionMessage(ex),
                        ["game_name"] = "DTXManiaCX"
                    },
                    Timestamp = DateTime.UtcNow
                };
            }
        }
    }

    private GameTelemetrySnapshot BuildTelemetrySnapshot()
    {
        var stageManager = _game.StageManager;
        var currentStage = stageManager?.CurrentStage;

        var inputManager = _game.InputManager;

        var baseTelemetry = new GameTelemetrySnapshot
        {
            StageName = currentStage?.GetType().Name ?? "Unknown",
            StageType = currentStage?.Type.ToString() ?? "Unknown",
            StagePhase = currentStage?.CurrentPhase.ToString() ?? "Unknown",
            IsTransitioning = stageManager?.IsTransitioning ?? false,
            MidiAvailable = inputManager?.MidiAvailable
        };

        GameTelemetrySnapshot telemetry = baseTelemetry;
        if (currentStage is IStageTelemetryProvider provider)
        {
            try
            {
                var providerTelemetry = new GameTelemetrySnapshot
                {
                    StageName = baseTelemetry.StageName,
                    StageType = baseTelemetry.StageType,
                    StagePhase = baseTelemetry.StagePhase,
                    IsTransitioning = baseTelemetry.IsTransitioning,
                    MidiAvailable = baseTelemetry.MidiAvailable
                };

                provider.PopulateTelemetry(providerTelemetry);
                telemetry = providerTelemetry;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Game API: Stage telemetry provider failed for {StageType}", baseTelemetry.StageType);
            }
        }

        // The effective skin root is app-wide state, not stage state, so it is
        // applied after any provider snapshot. E2E uses it to prove a clean run
        // rendered the bundled Default skin rather than an app-data fallback.
        // box.def skins may be stored relative (resolved against this process's
        // CWD at lookup), so export an absolute path — telemetry clients resolve
        // paths against their own working directory.
        var effectiveSkinPath = _game.ResourceManager?.GetCurrentEffectiveSkinPath();
        telemetry.SkinPath = string.IsNullOrEmpty(effectiveSkinPath) ? null : Path.GetFullPath(effectiveSkinPath);

        // HPA-1120: automation verifies Config's apply-on-exit against the APPLIED graphics
        // settings, not config rows or native-window bounds. Settings clones on every read, so read it once and
        // take all four values from that one snapshot — separate reads could disagree
        // across a concurrent ApplySettings.
        var display = _game.GraphicsManager?.Settings;
        telemetry.DisplayWidth = display?.Width;
        telemetry.DisplayHeight = display?.Height;
        telemetry.DisplayFullscreen = display?.IsFullscreen;
        telemetry.DisplayVSync = display?.VSync;

        // HPA-1019: capture state and captured frame count are game-owned and
        // independent of the current stage. Disabled represents live play.
        var captureSnapshot = _game.OfflineCapture?.GetSnapshot()
            ?? new OfflineCaptureSnapshot(OfflineCaptureState.Disabled, 0);
        telemetry.CaptureState = captureSnapshot.State.ToString();
        telemetry.CapturedFrameCount = captureSnapshot.CapturedFrameCount;
        // Read for the same stage object the snapshot reports, so a stage that
        // has become current but not drawn yet reports null, not the previous
        // stage's first frame.
        telemetry.StageFirstCapturedFrameCount = _game.GetStageFirstCapturedFrame(currentStage);
        return telemetry;
    }

    private static string SanitizeExceptionMessage(Exception ex)
    {
        return $"Internal error ({ex.GetType().Name})";
    }

    private static string? ParseButtonId(JsonElement? data)
    {
        if (!data.HasValue)
        {
            return null;
        }

        var element = data.Value;
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var str = element.GetString();
                if (string.IsNullOrWhiteSpace(str))
                    return null;

                // Normalize casing via Keys enum so it matches KeyBindings (case-sensitive).
                var trimmed = str.StartsWith("Key.", StringComparison.OrdinalIgnoreCase) ? str["Key.".Length..] : str;
                if (Enum.TryParse<Keys>(trimmed, true, out var parsedKey))
                {
                    return $"Key.{parsedKey}";
                }
                return null;

            case JsonValueKind.Number:
                if (element.TryGetInt32(out var keyCode))
                {
                    var keyName = ((Keys)keyCode).ToString();
                    return $"Key.{keyName}";
                }
                return null;

            case JsonValueKind.Object:
                // Object format from MCP bridge: {"key":"Down","holdDurationMs":50,"clientId":"default"}
                if (element.TryGetProperty("key", out var keyProp))
                    return ParseButtonId(keyProp);
                return null;

            default:
                return null;
        }
    }

    private static MidiNoteInput? ParseMidiNoteInput(JsonElement? data)
    {
        // Delegate to GameInputValidator.TryParseMidiNoteData so this path and the
        // upstream ValidateGameInput check share one definition of a valid MIDI note.
        // Previously this inlined the parse with no ValueKind == Number guard, so a
        // JSON string like "36" would have thrown InvalidOperationException — masked
        // only because the validator runs first at both call sites.
        if (!data.HasValue ||
            !GameInputValidator.TryParseMidiNoteData(data.Value, out var noteNumber, out var velocity))
        {
            return null;
        }

        return new MidiNoteInput(noteNumber, velocity);
    }

    private static MouseClickInput? ParseMouseClickInput(JsonElement? data)
    {
        // Delegate to GameInputValidator.TryParseMouseClickData so this path and the
        // upstream ValidateGameInput check share one definition of a valid mouse click.
        if (!data.HasValue ||
            !GameInputValidator.TryParseMouseClickData(data.Value, out var x, out var y, out _))
        {
            return null;
        }

        return new MouseClickInput(x, y);
    }

    /// <summary>
    /// Sends input to the game.
    /// </summary>
    /// <param name="input">The input to send to the game.</param>
    public async Task<bool> SendInputAsync(GameInput input)
    {
        try
        {
            if (input == null)
            {
                return false;
            }

            var inputManager = _game.InputManager;

            if (inputManager == null)
            {
                _logger?.LogWarning("Game API: InputManager unavailable - cannot route MCP input");
                return false;
            }

            switch (input.Type)
            {
                case InputType.KeyPress:
                case InputType.KeyRelease:
                    {
                        var buttonId = ParseButtonId(input.Data);
                        if (string.IsNullOrWhiteSpace(buttonId))
                        {
                            _logger?.LogWarning("Game API: Missing or invalid key data for MCP input");
                            return false;
                        }

                        var pressed = input.Type == InputType.KeyPress;
                        return inputManager.InjectButton(buttonId, pressed);
                    }

                case InputType.MidiNoteOn:
                case InputType.MidiNoteOff:
                    {
                        var midi = ParseMidiNoteInput(input.Data);
                        if (midi == null)
                        {
                            _logger?.LogWarning("Game API: Missing or invalid MIDI note data for MCP input");
                            return false;
                        }

                        var pressed = input.Type == InputType.MidiNoteOn;
                        var injected = inputManager.InjectMidiNote(midi.Value.NoteNumber, midi.Value.Velocity, pressed);
                        if (!injected)
                        {
                            _logger?.LogWarning(
                                "Game API: MIDI note injection rejected for note {NoteNumber} velocity {Velocity} pressed {Pressed}. " +
                                "This usually means the active MIDI backend is not an IMidiNoteInjector " +
                                "(production DryWetMidi backend does not support injection; set {EnvVar}=1 to enable the simulated backend).",
                                midi.Value.NoteNumber, midi.Value.Velocity, pressed,
                                "DTXMANIA_ENABLE_SIMULATED_MIDI");
                        }
                        return injected;
                    }

                case InputType.MouseClick:
                    {
                        var click = ParseMouseClickInput(input.Data);
                        if (click == null)
                        {
                            _logger?.LogWarning("Game API: Missing or invalid mouse click data for MCP input");
                            return false;
                        }

                        return inputManager.InjectMouseClick(click.Value.X, click.Value.Y);
                    }

                case InputType.MouseMove:
                    // TODO: When mouse move routing is added, translate to UI input. For now, report unsupported.
                    _logger?.LogWarning("Game API: Mouse input not yet supported ({InputType})", input.Type);
                    return false;

                default:
                    _logger?.LogWarning("Game API: Unknown input type: {InputType}", input.Type);
                    return false;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Game API: Error processing input of type {InputType}", input.Type);
            return false;
        }
    }

    private readonly record struct MidiNoteInput(int NoteNumber, int Velocity);

    private readonly record struct MouseClickInput(int X, int Y);

    public async Task<GameWindowInfo> GetWindowInfoAsync()
    {
        return await Task.FromResult(GetWindowInfoSafe());
    }

    public Task<byte[]?> TakeScreenshotAsync()
    {
        return _game.CaptureScreenshotAsync();
    }

    public Task<bool> ChangeStageAsync(string stageName)
    {
        if (!Enum.TryParse<StageType>(stageName, ignoreCase: true, out var stageType)
            || !Enum.IsDefined(typeof(StageType), stageType))
        {
            _logger?.LogWarning("Game API: Unknown stage name '{StageName}'", stageName);
            return Task.FromResult(false);
        }

        _game.QueueMainThreadAction(() =>
        {
            if (_game.StageManager == null)
            {
                _logger?.LogError("Game API: StageManager is null - cannot execute queued stage transition to {StageType}", stageType);
                return;
            }
            _game.StageManager.ChangeStage(stageType, new DTXManiaFadeTransition());
        });

        return Task.FromResult(true);
    }

    public Task<PreparedChartCommandResult> PrepareVideoChartAsync(
        string chartPath,
        CancellationToken cancellationToken = default)
    {
        return QueuePreparedChartCommandAsync(
            stage => stage.PrepareVideoChart(chartPath),
            cancellationToken);
    }

    public Task<PreparedChartCommandResult> StartPreparedPreviewAsync(
        CancellationToken cancellationToken = default)
    {
        return QueuePreparedChartCommandAsync(
            stage => stage.StartPreparedPreview(),
            cancellationToken);
    }

    public Task<PreparedChartCommandResult> ActivatePreparedChartAsync(
        CancellationToken cancellationToken = default)
    {
        return QueuePreparedChartCommandAsync(
            stage => stage.ActivatePreparedChart(),
            cancellationToken);
    }

    public Task<PreparedChartCommandResult> CancelPreparedChartAsync(
        CancellationToken cancellationToken = default)
    {
        return QueuePreparedChartCommandAsync(
            stage => stage.CancelPreparedChart(),
            cancellationToken);
    }

    private Task<PreparedChartCommandResult> QueuePreparedChartCommandAsync(
        Func<SongSelectionStage, (bool Success, string? Error)> command,
        CancellationToken requestCancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return QueueMainThreadCommandAsync(
            () =>
            {
                if (_game.StageManager?.CurrentStage is not SongSelectionStage songSelectionStage)
                {
                    return new PreparedChartCommandResult(
                        false,
                        "Prepared chart commands require the Song Select stage.");
                }

                var commandResult = command(songSelectionStage);
                return new PreparedChartCommandResult(
                    commandResult.Success,
                    commandResult.Error);
            },
            new PreparedChartCommandResult(false, PreparedCommandCanceledError),
            new PreparedChartCommandResult(
                false,
                "The prepared chart command could not be completed."),
            requestCancellationToken,
            "Prepared chart");
    }

    public Task<CaptureStartCommandResult> StartCaptureAsync(
        CancellationToken cancellationToken = default)
    {
        var capture = _game.OfflineCapture;
        if (capture is null)
        {
            return Task.FromResult(NotEnabledStartResult());
        }

        return QueueMainThreadCommandAsync(
            () => StartCaptureOnGameThread(capture),
            new CaptureStartCommandResult(false, CaptureCommandCanceledError, null, 0, null),
            new CaptureStartCommandResult(false, CaptureCommandFailedError, null, 0, null),
            cancellationToken,
            "Capture start");
    }

    public async Task<CaptureStopCommandResult> StopCaptureAsync(
        CancellationToken cancellationToken = default)
    {
        var capture = _game.OfflineCapture;
        if (capture is null)
        {
            return new CaptureStopCommandResult(
                false,
                CaptureNotEnabledError,
                null,
                0,
                OfflineCaptureState.Disabled.ToString());
        }

        // Capture the lifecycle token while this API is alive: reading
        // _lifecycleCancellation.Token after Dispose would throw before
        // finalization starts and skip its terminal-state/cleanup handling.
        CancellationToken lifecycleToken;
        try
        {
            lifecycleToken = _lifecycleCancellation.Token;
        }
        catch (ObjectDisposedException)
        {
            var disposedSnapshot = capture.GetSnapshot();
            return new CaptureStopCommandResult(
                false,
                "Capture stop failed because the game API is shutting down.",
                null,
                disposedSnapshot.CapturedFrameCount,
                disposedSnapshot.State.ToString());
        }

        var sealedResult = await QueueMainThreadCommandAsync(
            capture.StopCapture,
            new OfflineCaptureSealResult(
                false,
                CaptureCommandCanceledError,
                null,
                capture.GetSnapshot()),
            new OfflineCaptureSealResult(
                false,
                CaptureCommandFailedError,
                null,
                capture.GetSnapshot()),
            cancellationToken,
            "Capture stop").ConfigureAwait(false);

        if (!sealedResult.Success || sealedResult.Capture is null)
        {
            return new CaptureStopCommandResult(
                false,
                sealedResult.Error,
                null,
                sealedResult.Snapshot.CapturedFrameCount,
                sealedResult.Snapshot.State.ToString());
        }

        // Stop was accepted on the game thread: finalization deliberately ignores
        // request cancellation so an HTTP disconnect cannot abandon the encoder.
        // It is bounded by the server-owned deadline and the process lifecycle token.
        OfflineCaptureFinalizeResult finalize;
        try
        {
            finalize = await sealedResult.Capture.FinalizeAsync(
                _captureFinalizeTimeout,
                lifecycleToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Game API: Capture finalization threw");
            finalize = new OfflineCaptureFinalizeResult(
                false,
                $"Capture finalization failed: {exception.Message}",
                null,
                sealedResult.Snapshot.CapturedFrameCount);
        }

        var snapshot = capture.GetSnapshot();
        return new CaptureStopCommandResult(
            finalize.Success,
            finalize.Error,
            finalize.OutputPath,
            finalize.FrameCount,
            snapshot.State.ToString());
    }

    private CaptureStartCommandResult StartCaptureOnGameThread(IOfflineCaptureControl capture)
    {
        var config = _game.ConfigManager?.Config;
        if (config is null)
        {
            return new CaptureStartCommandResult(
                false,
                "Offline capture requires the loaded game configuration.",
                null,
                0,
                null);
        }

        // v1 captures a fixed prepared run: unity speed, no pitch shift, no metronome.
        if (config.PlaySpeedPercent != PlaySpeedRange.Default
            || config.PitchSemitones != PitchRange.Default
            || config.Metronome)
        {
            var current = capture.GetSnapshot();
            return new CaptureStartCommandResult(
                false,
                "Offline capture requires PlaySpeedPercent=100, PitchSemitones=0 and Metronome=false.",
                current.State.ToString(),
                current.CapturedFrameCount,
                null);
        }

        var start = capture.StartCapture();
        return new CaptureStartCommandResult(
            start.Success,
            start.Error,
            start.Snapshot.State.ToString(),
            start.Snapshot.CapturedFrameCount,
            start.OutputPath);
    }

    private static CaptureStartCommandResult NotEnabledStartResult() =>
        new(
            false,
            CaptureNotEnabledError,
            OfflineCaptureState.Disabled.ToString(),
            0,
            null);

    private Task<TResult> QueueMainThreadCommandAsync<TResult>(
        Func<TResult> execute,
        TResult canceledResult,
        TResult failureResult,
        CancellationToken requestCancellationToken,
        string commandName)
        where TResult : struct
    {
        ArgumentNullException.ThrowIfNull(execute);

        PendingCommand<TResult> pending;
        lock (_lock)
        {
            if (_disposed)
            {
                return Task.FromResult(canceledResult);
            }

            var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                requestCancellationToken,
                _lifecycleCancellation.Token);
            pending = new PendingCommand<TResult>(linkedCancellation, canceledResult);
            _pendingCommands.Add(pending);
        }

        pending.SetCancellationRegistration(
            pending.CancellationToken.Register(() => CompleteCommandFromCancellation(pending)));

        if (pending.CancellationToken.IsCancellationRequested)
        {
            CompleteCommandFromCancellation(pending);
            return pending.Completion.Task;
        }

        try
        {
            _game.QueueMainThreadAction(() =>
            {
                if (!pending.TryBeginExecution())
                    return;

                TResult result;
                if (pending.CancellationToken.IsCancellationRequested)
                {
                    result = canceledResult;
                }
                else
                {
                    try
                    {
                        result = execute();
                    }
                    catch (Exception exception)
                    {
                        _logger?.LogError(
                            exception,
                            "Game API: {CommandName} command failed on the update thread",
                            commandName);
                        result = failureResult;
                    }
                }

                pending.TryComplete(result);
                RemoveCommand(pending);
            });
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Game API: Could not queue {CommandName} command", commandName);
            CompleteCommandFromCancellation(pending, failureResult);
        }

        return pending.Completion.Task;
    }

    private void CompleteCommandFromCancellation<TResult>(PendingCommand<TResult> pending)
        where TResult : struct
    {
        CompleteCommandFromCancellation(pending, pending.CanceledResult);
    }

    private void CompleteCommandFromCancellation<TResult>(PendingCommand<TResult> pending, TResult result)
        where TResult : struct
    {
        // Cancellation/lifecycle completion may only win while the command is
        // still Queued. If execution has already started, the main-thread
        // execution path owns completion and this is a no-op.
        if (pending.TryCompleteFromCancellation(result))
            RemoveCommand(pending);
    }

    private void RemoveCommand(PendingCommandBase pending)
    {
        lock (_lock)
            _pendingCommands.Remove(pending);

        pending.DisposeCancellation();
    }

    public void Dispose()
    {
        PendingCommandBase[] pendingCommands;
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            pendingCommands = _pendingCommands.ToArray();
        }

        try
        {
            _lifecycleCancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        foreach (var pending in pendingCommands)
        {
            if (pending.TryCompleteFromCancellation())
                RemoveCommand(pending);
        }

        _lifecycleCancellation.Dispose();
    }

    /// <summary>
    /// Non-generic pending-command handle so cancellation and disposal can walk
    /// queued commands of every result type.
    /// </summary>
    private abstract class PendingCommandBase
    {
        public abstract bool TryCompleteFromCancellation();

        public abstract void DisposeCancellation();
    }

    private sealed class PendingCommand<TResult> : PendingCommandBase
        where TResult : struct
    {
        // Single atomic lifecycle: Queued → Executing → Completed.
        // Cancellation may only complete the command while still Queued; once the
        // main thread claims Executing, that execution owns completion. This
        // prevents a cancellation callback from reporting failure after the
        // command has already begun mutating game state.
        private const int StateQueued = 0;
        private const int StateExecuting = 1;
        private const int StateCompleted = 2;

        private int _state = StateQueued;
        private int _registrationReady;
        private int _disposeRequested;
        private int _resourcesDisposed;
        private CancellationTokenRegistration _cancellationRegistration;

        public PendingCommand(
            CancellationTokenSource cancellationSource,
            TResult canceledResult)
        {
            CancellationSource = cancellationSource;
            CancellationToken = cancellationSource.Token;
            CanceledResult = canceledResult;
            Completion = new TaskCompletionSource<TResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<TResult> Completion { get; }
        public CancellationTokenSource CancellationSource { get; }
        public CancellationToken CancellationToken { get; }
        public TResult CanceledResult { get; }
        public bool IsCompleted => Volatile.Read(ref _state) == StateCompleted;

        /// <summary>
        /// Atomically transitions from Queued to Executing. Returns false if the
        /// command was already canceled (Queued → Completed) or already claimed.
        /// </summary>
        public bool TryBeginExecution()
        {
            return Interlocked.CompareExchange(ref _state, StateExecuting, StateQueued) == StateQueued;
        }

        /// <summary>
        /// Execution-path completion: transitions from Executing to Completed.
        /// The main thread owns completion once it has claimed Executing.
        /// </summary>
        public bool TryComplete(TResult result)
        {
            if (Interlocked.CompareExchange(ref _state, StateCompleted, StateExecuting) != StateExecuting)
                return false;

            Completion.TrySetResult(result);
            return true;
        }

        /// <summary>
        /// Cancellation/lifecycle completion: may only win while still Queued.
        /// Once execution has started (Executing), the execution path owns
        /// completion and this returns false.
        /// </summary>
        public bool TryCompleteFromCancellation(TResult result)
        {
            if (Interlocked.CompareExchange(ref _state, StateCompleted, StateQueued) != StateQueued)
                return false;

            Completion.TrySetResult(result);
            return true;
        }

        /// <inheritdoc />
        public override bool TryCompleteFromCancellation() =>
            TryCompleteFromCancellation(CanceledResult);

        public void SetCancellationRegistration(CancellationTokenRegistration registration)
        {
            _cancellationRegistration = registration;
            Volatile.Write(ref _registrationReady, 1);
            DisposeCancellationIfRequested();
        }

        public override void DisposeCancellation()
        {
            Volatile.Write(ref _disposeRequested, 1);
            DisposeCancellationIfRequested();
        }

        private void DisposeCancellationIfRequested()
        {
            if (Volatile.Read(ref _disposeRequested) == 0
                || Volatile.Read(ref _registrationReady) == 0
                || Interlocked.Exchange(ref _resourcesDisposed, 1) != 0)
            {
                return;
            }

            _cancellationRegistration.Dispose();
            CancellationSource.Dispose();
        }
    }

    private GameWindowInfo GetWindowInfoSafe()
    {
        lock (_lock)
        {
            try
            {
                // This is a simplified implementation
                // In a real game, you'd get actual window information
                var windowInfo = new GameWindowInfo
                {
                    Width = _game.ConfigManager?.Config?.ScreenWidth ?? 1920,
                    Height = _game.ConfigManager?.Config?.ScreenHeight ?? 1080,
                    X = 0, // Would get from actual window position
                    Y = 0, // Would get from actual window position
                    Title = "DTXManiaCX",
                    IsVisible = true
                };

                return windowInfo;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Game API: Error getting window info");
                // Return safe fallback window info if access fails
                return new GameWindowInfo
                {
                    Width = 1920,
                    Height = 1080,
                    X = 0,
                    Y = 0,
                    Title = "DTXManiaCX (Error)",
                    IsVisible = false
                };
            }
        }
    }
}
