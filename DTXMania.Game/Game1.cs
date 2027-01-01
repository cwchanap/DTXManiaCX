using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Diagnostics.CrashReporting;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.JsonRpc;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Update;

namespace DTXMania.Game;

/// <summary>
/// Base game class for DTXManiaCX that manages core game systems.
/// </summary>
/// <remarks>
/// This class coordinates:
/// - Graphics management via IGraphicsManager
/// - Stage management via IStageManager with debounced transitions
/// - Input handling via one game-owned InputManager
/// - Resource management via IResourceManager
/// - Configuration via IConfigManager
/// - Optional JSON-RPC server for MCP communication
/// 
/// Uses structured logging via ILogger for diagnostics.
/// Stage transition debouncing is configured via GameConstants.StageTransition.DebounceDelaySeconds.
/// </remarks>
public class BaseGame : Microsoft.Xna.Framework.Game, IGameContext, IStageGame
{
    internal readonly record struct LoadContentServices(
        SpriteBatch SpriteBatch,
        IResourceManager ResourceManager,
        IStageManager StageManager,
        SongLibrary SongLibrary,
        SongAuthorStore SongAuthorStore,
        OnlineLibrary? OnlineLibrary = null);

    private GraphicsDeviceManager _graphicsDeviceManager;
    private IGraphicsManager _graphicsManager = null!;
    private SpriteBatch _spriteBatch = null!;
    // Reset to null on device-lost/reset failures; Draw recreates it on demand.
    private RenderTarget2D? _renderTarget;
    private readonly IGameCrashDiagnostics _gameCrashDiagnostics;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IGameUpdateService _gameUpdateService;
    private HttpClient? _updateHttpClient;

    public IStageManager StageManager { get; protected set; } = null!;
    public IConfigManager ConfigManager { get; protected set; } = null!;
    public InputManager InputManager { get; protected set; } = null!;
    IInputManager? IGameContext.InputManager => InputManager;
    IInputManager IStageGame.InputManager => InputManager;
    public IGraphicsManager GraphicsManager => _graphicsManager;
    IGraphicsManager? IGameContext.GraphicsManager => _graphicsManager;
    public IResourceManager ResourceManager { get; protected set; } = null!;

    /// <summary>
    /// Mode-aware sound factory (HPA-1019): live by default, swapped once during
    /// render-mode startup so capture sources never construct native effects.
    /// </summary>
    public IGameSoundFactory SoundFactory { get; private set; } = LiveGameSoundFactory.Default;

    /// <summary>
    /// The one game-owned song library (HPA-801). Constructed in
    /// <c>CreateLoadContentServices</c> before the StageManager — never in the
    /// constructor, so ordinary game construction cannot create host AppData
    /// database files. Null until <c>LoadContent</c> runs.
    /// </summary>
    public SongLibrary? SongLibrary => _songLibrary;
    private SongLibrary? _songLibrary;

    /// <summary>The chart authors the player has set. Null until <c>LoadContent</c> runs.</summary>
    public SongAuthorStore? SongAuthorStore { get; private set; }

    /// <summary>
    /// The game-owned online library connection (DTXCX-85). Null until <c>LoadContent</c>
    /// runs; not requested in offline render.
    /// </summary>
    public OnlineLibrary? OnlineLibrary { get; private set; }

    /// <summary>Logger factory shared with subsystems (graphics, API, ...). Exposed so stages can
    /// create typed loggers that survive Release builds, unlike <c>System.Diagnostics.Debug</c>,
    /// whose calls are compiled out via <c>[Conditional("DEBUG")]</c>.</summary>
    public ILoggerFactory LoggerFactory => _loggerFactory;


    // Global stage transition debouncing
    private double _totalGameTime = 0.0;
    private double _lastStageTransitionTime = 0.0;

    // Logger for debugging and diagnostics
    private readonly ILogger<BaseGame> _logger = null!;

    private int _lastKnownMidiDeviceCount = -1;

    // JSON-RPC server for MCP communication
    private JsonRpcServer? _jsonRpcServer;
    private GameApiImplementation? _gameApiImplementation;
    private CancellationTokenSource? _gameApiCancellation;
    private Task? _gameApiStartTask;

    // Main-thread action queue for thread-safe game API calls
    private readonly ConcurrentQueue<Action> _mainThreadActions = new();

    // Screenshot capture: set by a background thread, fulfilled during Draw()
    private TaskCompletionSource<byte[]?>? _pendingScreenshot;

    // HPA-1019 launch-only offline render capture. Both stay null in live play:
    // _fixedFrameClock is non-null exactly when DTXMANIA_RENDER_DIR enabled render mode.
    private FixedFrameClock? _fixedFrameClock;
    private OfflineCaptureSession? _offlineCapture;
    private OfflineSoundTransport? _offlineAudioTransport;

    // HPA-1118: true while the Windows display-keep-awake request is held.
    private bool _keepingDisplayAwake;

    /// <summary>
    /// Checks if enough time has passed since the last stage transition to allow a new one
    /// </summary>
    public bool CanPerformStageTransition()
    {
        return _totalGameTime - _lastStageTransitionTime >= GameConstants.StageTransition.DebounceDelaySeconds;
    }

    /// <summary>
    /// Marks that a stage transition is occurring, updating the debounce timer
    /// </summary>
    public void MarkStageTransition()
    {
        _lastStageTransitionTime = _totalGameTime;
    }

    /// <summary>
    /// Requests game process termination. Implements <see cref="IStageGame.RequestExit"/>
    /// so stages can exit through the interface without depending on the concrete type.
    /// </summary>
    public void RequestExit()
    {
        Exit();
    }

    public void ReportStartupActivated()
    {
        CrashContextPublisher.PublishStartupMilestone(
            _gameCrashDiagnostics,
            StartupMilestone.StartupActivation);
    }

    public void ReportStartupFrameRendered()
    {
        CrashContextPublisher.PublishStartupMilestone(
            _gameCrashDiagnostics,
            StartupMilestone.StartupFirstDrawEnd);
    }

    public void ReportStartupSummaryAndTitleRequested()
    {
        CrashContextPublisher.PublishStartupMilestone(
            _gameCrashDiagnostics,
            StartupMilestone.SummaryRequest);
    }

    /// <summary>
    /// Overrides the <see cref="IStageGame.CrashReportInbox"/> default facade to forward the
    /// real inbox wired into the injected <see cref="IGameCrashDiagnostics"/>. The title stage
    /// reaches the crash inbox through this single seam; no store/launcher/parser/path is exposed.
    /// </summary>
    public ICrashReportInbox CrashReportInbox => _gameCrashDiagnostics.CrashReportInbox;

    /// <summary>
    /// Overrides the <see cref="IStageGame.GameUpdateService"/> default facade with ONE
    /// process-owned service for BaseGame's lifetime: a real <see cref="Update.GameUpdateService"/>
    /// (GitHub client + temp storage + Windows launcher) when the updater is enabled
    /// (Windows, no automation launch token), the disabled singleton otherwise. The owned
    /// <see cref="HttpClient"/>, when created, is disposed with the game.
    /// </summary>
    public IGameUpdateService GameUpdateService => _gameUpdateService;

    /// <summary>
    /// Builds a <see cref="WindowTextInputSource"/> from the OS window for text input,
    /// or returns null when no window is available (headless/test environments).
    /// Implements <see cref="IStageGame.GetTextInputSource"/>.
    /// </summary>
    public ITextInputSource? GetTextInputSource()
    {
        // If no graphics manager is available (e.g. headless tests with an uninitialized game,
        // or before Initialize completes), there is no OS window to source text input from.
        // Mirrors the headless guard in <see cref="MapMouseToVirtual"/>; also avoids touching
        // <see cref="Microsoft.Xna.Framework.Game.Window"/> on an uninitialized instance, whose
        // MonoGame getter dereferences a platform field and would otherwise throw.
        if (_graphicsManager == null)
            return null;
        var window = GetGameWindow();
        return window != null ? new WindowTextInputSource(window) : null;
    }

    /// <summary>
    /// Returns the OS <see cref="GameWindow"/> used to build a <see cref="WindowTextInputSource"/>,
    /// or null when no window is available. Extracted as a seam (mirroring
    /// <see cref="TryGetViewportBounds"/>) so headless tests can override it without touching the
    /// MonoGame <see cref="Microsoft.Xna.Framework.Game.Window"/> getter, which dereferences a
    /// platform field and throws on an uninitialized instance.
    /// </summary>
    [ExcludeFromCodeCoverage]
    protected virtual GameWindow? GetGameWindow() => Window;

    void IGameContext.QueueMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _mainThreadActions.Enqueue(action);
    }

    /// <summary>
    /// Game-owned offline capture control (HPA-1019); null when
    /// <c>DTXMANIA_RENDER_DIR</c> was unset at launch (live play).
    /// </summary>
    IOfflineCaptureControl? IGameContext.OfflineCapture => _offlineCapture;

    IOfflineCaptureControl? IStageGame.OfflineCapture => _offlineCapture;

    // Created on first draw: test harnesses build BaseGame without running
    // field initializers.
    private StageFirstFrameTracker? _stageFirstFrames;

    long? IGameContext.GetStageFirstCapturedFrame(IStage? stage) =>
        Volatile.Read(ref _stageFirstFrames)?.GetFirstCapturedFrame(stage);

    /// <summary>
    /// Records the captured index of the frame about to be drawn when the stage
    /// changed since the last drawn frame. The frame being drawn is the next one
    /// the capture commits, so its index is the current captured count.
    /// </summary>
    private void TrackStageFirstCapturedFrame()
    {
        var capture = _offlineCapture?.GetSnapshot();
        var tracker = Volatile.Read(ref _stageFirstFrames);
        if (tracker is null)
        {
            tracker = new StageFirstFrameTracker();
            Volatile.Write(ref _stageFirstFrames, tracker);
        }
        tracker.ObserveDraw(
            StageManager?.CurrentStage,
            capture is { State: OfflineCaptureState.Capturing } ? capture.CapturedFrameCount : null);
    }

    /// <summary>
    /// Render-mode capture failure sink (HPA-1019). The capture session queues the
    /// failure for game-thread consumption, so background video decode workers may
    /// report through it safely.
    /// </summary>
    Action<string>? IStageGame.OfflineCaptureFailureReporter =>
        _offlineCapture is null ? null : _offlineCapture.ReportFatalFailure;

    Task<byte[]?> IGameContext.CaptureScreenshotAsync()
    {
        return QueueScreenshotCapture();
    }

    Task<byte[]?> IStageGame.CaptureScreenshotAsync()
    {
        return QueueScreenshotCapture();
    }

    /// <summary>
    /// Shared screenshot request queue behind both the game-API and stage-facing interfaces.
    /// </summary>
    private Task<byte[]?> QueueScreenshotCapture()
    {
        var tcs = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Use Interlocked.CompareExchange to allow only one pending screenshot at a time
        var previous = Interlocked.CompareExchange(ref _pendingScreenshot, tcs, null);
        if (previous != null)
        {
            // Another screenshot is already pending; return a failure immediately
            return Task.FromResult<byte[]?>(null);
        }
        return tcs.Task;
    }

    internal BaseGame(
        IGameCrashDiagnostics crashDiagnostics)
    {
        _gameCrashDiagnostics = crashDiagnostics ?? throw new ArgumentNullException(nameof(crashDiagnostics));

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _graphicsDeviceManager = new GraphicsDeviceManager(this);
        ApplyPlatformGraphicsDefaults(_graphicsDeviceManager);
        ConfigureContentRoot(Content);
        IsMouseVisible = true;

        _loggerFactory = _gameCrashDiagnostics.LoggerFactory;
        _logger = _loggerFactory.CreateLogger<BaseGame>();
        (_gameUpdateService, _updateHttpClient) = CreateGameUpdateService(_loggerFactory);
    }

    /// <summary>
    /// Absolute path of the font <c>Content</c> folder next to the executable. MonoGame's macOS
    /// TitleContainer resolves a relative root against <c>../Resources</c> whenever that folder
    /// exists (as in the .app bundle), but a rooted path makes ContentManager open the file directly.
    /// </summary>
    internal static string ContentRootDirectory => Path.Combine(AppContext.BaseDirectory, "Content");

    /// <summary>Roots <paramref name="content"/> at <see cref="ContentRootDirectory"/>.</summary>
    internal static void ConfigureContentRoot(ContentManager content)
    {
        content.RootDirectory = ContentRootDirectory;
    }

    private static (IGameUpdateService Service, HttpClient? OwnedHttpClient) CreateGameUpdateService(
        ILoggerFactory loggerFactory)
    {
        var launchToken = Environment.GetEnvironmentVariable(GameConstants.JsonRpc.LaunchTokenEnvironmentVariable);
        if (!GameUpdateComposition.ShouldEnable(OperatingSystem.IsWindows(), launchToken))
        {
            return (DisabledGameUpdateService.Instance, null);
        }

        var httpClient = new HttpClient();
        return (new GameUpdateService(httpClient, loggerFactory.CreateLogger<GameUpdateService>()), httpClient);
    }

    [ExcludeFromCodeCoverage]
    protected override void Initialize()
    {
        // Capture the main game thread as the update thread for the debug-only
        // skin-switch assertion in ResourceManager.SetSkinPath. Initialize runs once
        // on the game loop thread, before any Update/Draw. No-op in Release builds.
        // Fully qualified because this class also exposes an IResourceManager property
        // named ResourceManager; the static method belongs to the concrete type.
        global::DTXMania.Game.Lib.Resources.ResourceManager.RegisterUpdateThread();

        // Initialize managers
        ConfigManager = new ConfigManager();
        ConfigManager.LoadConfig();
        var config = ConfigManager.Config;
        CrashContextPublisher.PublishConfiguration(_gameCrashDiagnostics, config);
        CrashContextPublisher.RegisterSensitivePrefixes(_gameCrashDiagnostics, config);
        CrashContextPublisher.PublishAudioUnavailable(_gameCrashDiagnostics);

        // HPA-1019: resolve and validate the launch-only offline render mode before
        // any graphics settings are applied. Invalid configuration fails startup with
        // an actionable diagnostic instead of silently running without capture.
        InitializeOfflineRenderMode();

        // Ensure deferred config writes (e.g. scroll-speed changes) are flushed
        // even if the normal deactivate path is skipped during abrupt exit.
        Exiting += OnGameExiting;

        // Initialize graphics manager
        _graphicsManager = new GraphicsManager(this, _graphicsDeviceManager, _loggerFactory.CreateLogger<GraphicsManager>(), _loggerFactory);

        // Apply graphics settings from config
        var graphicsSettings = config.ToGraphicsSettings();
        ApplyOfflineGraphicsOverrides(graphicsSettings);

        if (!_graphicsManager.ApplySettings(graphicsSettings) && _fixedFrameClock != null)
        {
            // Render mode must not continue with VSync still enabled (e.g. the
            // configured resolution was rejected wholesale before VSync=false
            // could apply). Retry with valid device settings; fail startup
            // with a diagnostic if even those cannot be applied. Live play
            // keeps the existing ignore-the-result fallback above.
            var retry = CreateOfflineGraphicsRetrySettings(graphicsSettings);
            if (retry == null || !_graphicsManager.ApplySettings(retry))
            {
                throw new InvalidOperationException(
                    "Offline render mode requires graphics settings with VSync disabled, "
                    + "but the settings could not be applied. Check the ScreenWidth/"
                    + "ScreenHeight/VSync values in config.db and retry.");
            }
        }

        // The SettingsChanged handler is subscribed below, so set the initial
        // pacing from the applied settings here.
        ApplyFramePacing(_graphicsManager.Settings.VSync);

        // Subscribe to graphics events
        _graphicsManager.SettingsChanged += OnGraphicsSettingsChanged;
        _graphicsManager.DeviceLost += OnGraphicsDeviceLost;
        _graphicsManager.DeviceReset += OnGraphicsDeviceReset;

        base.Initialize();

        InitializeAfterBase();
    }

    /// <summary>
    /// Resolves the launch-only offline render mode (HPA-1019). When
    /// <c>DTXMANIA_RENDER_DIR</c> is unset nothing changes. When set, the output
    /// directory is validated and the encoder pair is probed once; render mode
    /// then owns a fixed 60-fps frame clock and disables fixed-timestep pacing.
    /// </summary>
    private void InitializeOfflineRenderMode()
    {
        var outputDirectory = OfflineRenderMode.ResolveOutputDirectory();
        if (outputDirectory == null)
        {
            return;
        }

        var encoder = OfflineEncoderDiscovery.Resolve();
        _fixedFrameClock = new FixedFrameClock();
        _offlineCapture = new OfflineCaptureSession(
            _fixedFrameClock,
            outputDirectory,
            encoder,
            _loggerFactory.CreateLogger<OfflineCaptureSession>());

        // One game-owned simulated-voice transport per render process: it records
        // only capture-relative decisions, keeps normalized sources alive for the
        // mix, and forwards required-load failures to the sticky capture failure.
        _offlineAudioTransport = new OfflineSoundTransport(
            _fixedFrameClock,
            message => _offlineCapture!.ReportFatalFailure(message),
            _loggerFactory.CreateLogger<OfflineSoundTransport>())
        {
            // A render opens on dead silence: the Title voice still playing
            // when the capture starts must not leak into the video.
            SeedPlayingVoicesAtCaptureStart = false
        };
        _offlineCapture.AttachAudioTrack(_offlineAudioTransport);
        SoundFactory = new OfflineGameSoundFactory(
            encoder.FfmpegPath,
            _offlineAudioTransport,
            _loggerFactory.CreateLogger<OfflineGameSoundFactory>());

        // Every completed Update/Draw pair advances media time by exactly 1/60 s,
        // independently of wall time, and the loop never idles between frames
        // (ApplyFramePacing turns MonoGame's fixed step off for render mode).
        InactiveSleepTime = TimeSpan.Zero;

        _logger.LogInformation(
            "Offline render mode active: output={OutputDirectory}, ffmpeg={FfmpegPath}, ffprobe={FfprobePath}",
            outputDirectory,
            encoder.FfmpegPath,
            encoder.FfprobePath);
    }

    /// <summary>
    /// Forces the transient VSync=false for offline render mode before
    /// <see cref="GraphicsManager.ApplySettings"/>. The override is never written
    /// to the config store; live play keeps the configured value.
    /// </summary>
    private void ApplyOfflineGraphicsOverrides(GraphicsSettings settings)
    {
        if (_fixedFrameClock != null)
        {
            settings.VSync = false;
        }
    }

    /// <summary>
    /// HPA-1112 frame pacing. Live play with VSync draws once per monitor refresh,
    /// so the loop runs without MonoGame's fixed 1/60 s step: on Windows that step
    /// waits with a ~15.6 ms sleep, which lands frames on a coarse grid and holds
    /// about one frame in ten for ~30 ms. Without VSync (also the E2E fixture and the
    /// dtx-video render sandbox) the 60 Hz step keeps the loop capped. Live OBS
    /// recordings inherit the source config's VSync. Offline render mode owns
    /// its fixed clock and never uses the step.
    /// </summary>
    internal static bool ShouldUseFixedTimeStep(bool offlineRenderMode, bool vsync) =>
        !offlineRenderMode && !vsync;

    private void ApplyFramePacing(bool vsync) =>
        IsFixedTimeStep = ShouldUseFixedTimeStep(_fixedFrameClock != null, vsync);

    /// <summary>
    /// Render-mode capture reads the fixed virtual render target, so the fallback
    /// back buffer can use the virtual size even when the configured size was rejected.
    /// Returns null when the fallback would repeat the rejected settings unchanged.
    /// </summary>
    internal static GraphicsSettings? CreateOfflineGraphicsRetrySettings(GraphicsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var retry = settings.Clone();
        retry.Width = GameConstants.Display.VirtualWidth;
        retry.Height = GameConstants.Display.VirtualHeight;
        if (retry.MultiSampleCount < 0)
        {
            retry.MultiSampleCount = 0;
        }

        retry.VSync = false;
        return retry.Equals(settings) ? null : retry;
    }

    private void InitializeAfterBase()
    {
        // Initialize managers that are needed after base.Initialize() calls LoadContent()
        // InputManager must be created before StageManager since stages need InputManager in their constructors
        if (ConfigManager is not ConfigManager concreteConfig)
            throw new InvalidOperationException("InputManager requires the concrete ConfigManager created during initialization.");

        var fixedFrameClock = _fixedFrameClock;
        InputManager = fixedFrameClock is null
            ? new InputManager(concreteConfig)
            : new InputManager(concreteConfig, fixedFrameClock.GetTimestamp);
        InputManager.PadCommandResolver = lane =>
            DrumPadSystemKeys.GetCommand(StageManager?.CurrentStage?.Type, lane);
        _lastKnownMidiDeviceCount = InputManager.ConnectedMidiDeviceCount;
        CrashContextPublisher.PublishInput(
            _gameCrashDiagnostics,
            _lastKnownMidiDeviceCount);

        // Initialize graphics manager after base initialization
        _graphicsManager.Initialize();
        CrashContextPublisher.PublishGraphics(
            _gameCrashDiagnostics,
            _graphicsManager.Settings,
            _graphicsManager.IsDeviceAvailable);

        var initializedGraphicsSettings = _graphicsManager.Settings;
        _logger.LogCrashEvent(
            LogLevel.Information,
            CrashLogEvents.GraphicsInitialized,
            initializedGraphicsSettings.Width,
            initializedGraphicsSettings.Height,
            initializedGraphicsSettings.IsFullscreen,
            initializedGraphicsSettings.VSync);

        // Create the main render target at the fixed virtual resolution (NOT the configured
        // screen resolution). Every stage draws its 1280x720-authored layout 1:1 into this
        // target; Draw() then letterbox-scales it once to fill the physical window. Sizing the
        // target to the configured resolution instead would leave stages that draw 1:1 stranded
        // in the top-left corner of a larger target.
        _renderTarget = _graphicsManager.RenderTargetManager.GetOrCreateRenderTarget(
            "MainRenderTarget",
            GameConstants.Display.VirtualWidth,
            GameConstants.Display.VirtualHeight);

        _logger.LogInformation("Main render target created: {Width}x{Height}",
            GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight);
    }

    protected override void LoadContent()
    {
        var services = CreateLoadContentServices();
        _spriteBatch = services.SpriteBatch;
        ResourceManager = services.ResourceManager;
        StageManager = services.StageManager;
        _songLibrary = services.SongLibrary;
        SongAuthorStore = services.SongAuthorStore;
        OnlineLibrary = services.OnlineLibrary;

        var config = ConfigManager.Config;
        // First list request at game start; offline render makes no requests.
        if (_fixedFrameClock == null)
        {
            _ = OnlineLibrary?.RequestListAsync();
        }
        ResourceManager.SetUseBoxDefSkin(config.UseBoxDefSkin);
        // Resolve the "Default" token (if present) to the current bundled
        // System skin root so ResourceManager receives an absolute path. The
        // token survives app relocations; resolving here picks up the current
        // install location on every launch.
        ResourceManager.SetSkinPath(
            Lib.Config.ConfigManager.ResolveSkinPath(config.SkinPath));

        StageManager?.ChangeStage(StageType.Startup);

        // Initialize Game API server for MCP communication if enabled
        if (TryInitializeGameApi(config))
        {
            _gameApiStartTask = QueueGameApiStartup();
        }
    }

    internal virtual LoadContentServices CreateLoadContentServices()
    {
        var resourceManager = ResourceManagerFactory.CreateResourceManager(
            GraphicsDevice,
            _loggerFactory.CreateLogger<ResourceManager>(),
            SoundFactory);
        ManagedFont.InitializeFontFactory(Content);
        // The font factory is static (like the retired SongManager singleton was): wire its
        // logger here (null logger default keeps independent tests silent).
        ManagedFont.ConfigureLogger(_loggerFactory.CreateLogger<ManagedFont>());

        // The game owns one song library for its whole lifetime (HPA-801). It is
        // created BEFORE the StageManager so Startup and the stages can resolve it
        // through IStageGame.SongLibrary. Construction has no filesystem side
        // effects; the database directory/schema materialize in Startup's
        // InitializeAsync phase.
        var songDatabase = new SongDatabase(AppPaths.GetSongsDatabasePath());
        var songLibrary = new SongLibrary(
            songDatabase,
            _loggerFactory.CreateLogger<SongLibrary>());

        var onlineLibrary = new OnlineLibrary(
            new OnlineLibraryClient(),
            () => _fixedFrameClock == null ? ConfigManager.Config.LibraryUrl : null,
            AppPaths.GetLibraryPreviewsPath(),
            _loggerFactory.CreateLogger<OnlineLibrary>());

        return new LoadContentServices(
            new SpriteBatch(GraphicsDevice),
            resourceManager,
            new StageManager(
                this,
                _loggerFactory.CreateLogger<StageManager>(),
                _gameCrashDiagnostics.Breadcrumbs,
                _gameCrashDiagnostics.Contexts,
                _fixedFrameClock is null ? null : () => _fixedFrameClock.GetTimestamp()),
            songLibrary,
            SongAuthorStore.Load(
                AppPaths.GetSongAuthorsPath(),
                _loggerFactory.CreateLogger<SongAuthorStore>()),
            onlineLibrary);
    }

    internal virtual Task QueueGameApiStartup()
    {
        return StartGameApiServerAsync();
    }

    internal virtual Task StartJsonRpcServerAsync(JsonRpcServer server, CancellationToken cancellationToken)
    {
        return server.StartAsync(cancellationToken);
    }

    internal virtual Task StopJsonRpcServerAsync(JsonRpcServer server)
    {
        return server.StopAsync();
    }

    private bool TryInitializeGameApi(ConfigData config)
    {
        if (!config.EnableGameApi)
            return false;

        // Security: Validate API key is present when API is enabled
        if (string.IsNullOrWhiteSpace(config.GameApiKey))
        {
            _logger.LogWarning("Game API is enabled but no API key is configured. " +
                              "API server will not start. A secure key is auto-generated when EnableGameApi is enabled with an empty " +
                              "GameApiKey row, so a missing key here means that save likely failed. Repair write access to the config " +
                              "database (config.db) and restart, or set the GameApiKey row in the config database to a nonblank value.");
            return false;
        }

        _gameApiImplementation = new GameApiImplementation(this, _loggerFactory.CreateLogger<GameApiImplementation>());
        _jsonRpcServer = new JsonRpcServer(_gameApiImplementation, config.GameApiPort, config.GameApiKey, _loggerFactory.CreateLogger<JsonRpcServer>());
        _gameApiCancellation = new CancellationTokenSource();
        return true;
    }

    private async Task StartGameApiServerAsync()
    {
        if (_jsonRpcServer == null || _gameApiCancellation == null)
            return;

        var config = ConfigManager.Config;
        var cancellationToken = _gameApiCancellation.Token;

        try
        {
            // Pass cancellation token to allow graceful shutdown
            await StartJsonRpcServerAsync(_jsonRpcServer, cancellationToken);
            _logger.LogInformation("JSON-RPC server started successfully on port {Port}", config.GameApiPort);
        }
        catch (OperationCanceledException)
        {
            // Expected when cancellation is requested during startup
            _logger.LogInformation("JSON-RPC server startup was cancelled");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start JSON-RPC server on port {Port}. Ensure the port is not in use by another application. You can change the port via the GameApiPort row in the config database (config.db).", config.GameApiPort);
            // Continue without JSON-RPC server if it fails to start
        }
    }

    protected override void Update(GameTime gameTime)
    {
#if DEBUG
        DebugCrashInjection.ThrowIfRequested(DebugCrashInjectionPoint.Update);
#endif

        var renderMode = _fixedFrameClock != null;
        var effectiveGameTime = gameTime;
        if (renderMode)
        {
            // Establish the current logical tick and verify the preceding pair
            // completed before any RPC action can observe or mutate capture state.
            if (!_fixedFrameClock!.BeginUpdate())
            {
                _offlineCapture?.Fail(
                    "The render loop started a new Update before the previous Update/Draw pair completed.");
            }

            effectiveGameTime = _fixedFrameClock!.CreateGameTime();

            // Sticky audio/load failures are reported by decode workers and consumed
            // here, on the game thread, before any capture command or gameplay
            // update can observe or mutate capture state (HPA-1019).
            _offlineCapture?.ConsumeGameThreadFailures();

            // Render mode drains main-thread actions before StageManager.Update so
            // capture commands and gameplay updates share the current frame index.
            DrainMainThreadActions();
        }

        // Update total game time for global debouncing
        _totalGameTime += effectiveGameTime.ElapsedGameTime.TotalSeconds;

        // Handle gamepad back button (but let stages handle ESC key)
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == Microsoft.Xna.Framework.Input.ButtonState.Pressed)
            Exit();

        // Update input manager before stage manager updates
        if (InputManager != null)
        {
            InputManager.Update(effectiveGameTime.ElapsedGameTime.TotalSeconds);
            PublishMidiDeviceCountIfChanged();
        }

        // Handle Alt+Enter for fullscreen toggle; Config owns the chord while it is the active
        // stage (HPA-1120) so the live window cannot overwrite pending Config screen edits.
        var keyboardState = Keyboard.GetState();
        if (ShouldToggleFullscreen(keyboardState) && StageManager?.CurrentStage?.Type != StageType.Config)
        {
            _graphicsManager?.ToggleFullscreen();
        }

        // Update stage manager after config is loaded
        StageManager?.Update(effectiveGameTime.ElapsedGameTime.TotalSeconds);

        if (!renderMode)
        {
            DrainMainThreadActions();
        }

        UpdateDisplayKeepAwake(IsWindowActive);

        CompleteBaseUpdate(effectiveGameTime);
    }

    internal virtual bool ShouldToggleFullscreen(KeyboardState keyboardState)
    {
        return (keyboardState.IsKeyDown(Keys.LeftAlt) || keyboardState.IsKeyDown(Keys.RightAlt)) &&
               InputManager?.IsKeyPressed((int)Keys.Enter) == true;
    }

    /// <summary>Holds the Windows keep-awake request only while the window is active (HPA-1118);
    /// calls the OS on transitions only.</summary>
    internal void UpdateDisplayKeepAwake(bool windowActive)
    {
        if (windowActive == _keepingDisplayAwake)
            return;
        if (ApplyDisplayKeepAwake(windowActive))
            _keepingDisplayAwake = windowActive;
    }

    [ExcludeFromCodeCoverage]
    internal virtual bool IsWindowActive => IsActive;

    [ExcludeFromCodeCoverage]
    internal virtual bool ApplyDisplayKeepAwake(bool keepAwake) =>
        !OperatingSystem.IsWindows() || DisplayKeepAwake.Set(keepAwake) != 0;

    internal virtual void CompleteBaseUpdate(GameTime gameTime)
    {
        base.Update(gameTime);
    }

    private void DrainMainThreadActions()
    {
        // Cap at 64 actions per frame to prevent frame starvation
        const int MaxMainThreadActionsPerFrame = 64;
        int actionsProcessed = 0;
        while (actionsProcessed < MaxMainThreadActionsPerFrame && _mainThreadActions.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception ex) { _logger.LogError(ex, "Main-thread action from Game API threw an exception"); }
            actionsProcessed++;
        }
    }

    protected override void Draw(GameTime gameTime)
    {
#if DEBUG
        DebugCrashInjection.ThrowIfRequested(DebugCrashInjectionPoint.Draw);
#endif

        var renderMode = _fixedFrameClock != null;
        var effectiveGameTime = renderMode ? _fixedFrameClock!.CreateGameTime() : gameTime;

        if (!_graphicsManager.IsDeviceAvailable)
        {
            // A captured frame cannot be produced without a device: fail the capture
            // rather than silently skipping media time. The clock stays unadvanced so
            // the next Update reports the unpaired Draw.
            if (renderMode)
            {
                _offlineCapture?.Fail(
                    "The graphics device was unavailable while offline capture was active.");
            }

            // Fulfill any pending screenshot with null so callers are not blocked indefinitely
            var skippedScreenshot = Interlocked.Exchange(ref _pendingScreenshot, null);
            skippedScreenshot?.TrySetResult(null);
            return;
        }

        if (renderMode && !_fixedFrameClock!.HasPendingUpdate)
        {
            // A Draw without its Update would duplicate or skip media time; fail the
            // capture before writing the mismatched frame.
            _offlineCapture?.Fail(
                "The render loop completed a Draw without a matching Update.");
        }

        // Ensure render target is valid before using it
        if (_renderTarget == null || _renderTarget.IsDisposed)
        {
            _renderTarget = _graphicsManager.RenderTargetManager.GetOrCreateRenderTarget(
                "MainRenderTarget",
                GameConstants.Display.VirtualWidth,
                GameConstants.Display.VirtualHeight);
        }

        // Draw to render target first
        SetDrawRenderTarget(_renderTarget);
        ClearDrawSurface(Color.Black);

        TrackStageFirstCapturedFrame();
        StageManager?.Draw(effectiveGameTime.ElapsedGameTime.TotalSeconds);

        // Capture the already-rendered virtual target once per completed pair while
        // it is still bound (DiscardContents makes pixels unavailable after unbind).
        _offlineCapture?.CaptureFrame(_renderTarget);

        // Fulfill any pending screenshot request while the render target is still bound
        // so its contents are guaranteed valid (DiscardContents permits the driver to
        // invalidate pixels once the target is unbound).
        var pendingScreenshot = Interlocked.Exchange(ref _pendingScreenshot, null);

        if (pendingScreenshot != null)
        {
            try
            {
                pendingScreenshot.SetResult(CapturePendingScreenshot(_renderTarget));
            }
            catch (Exception ex)
            {
                pendingScreenshot.SetException(ex);
            }
        }

        // Draw render target to screen
        SetDrawRenderTarget(null);
        ClearDrawSurface(Color.Black);

        if (_renderTarget != null && !_renderTarget.IsDisposed)
        {
            DrawRenderTargetToBackBuffer(_renderTarget);
        }

        CompleteBaseDraw(effectiveGameTime);

        // Publish the captured count only after the whole Draw completed, so a
        // failed Draw cannot report a frame whose Update/Draw pair is incomplete.
        _offlineCapture?.CommitCapturedFrame();

        if (renderMode)
        {
            // Advance media time only after the complete Update/Draw pair succeeded.
            _fixedFrameClock!.CompleteDraw();
        }
    }

    [ExcludeFromCodeCoverage]
    internal virtual void SetDrawRenderTarget(RenderTarget2D? renderTarget)
    {
        GraphicsDevice.SetRenderTarget(renderTarget);
    }

    [ExcludeFromCodeCoverage]
    internal virtual void ClearDrawSurface(Color color)
    {
        GraphicsDevice.Clear(color);
    }

    internal virtual byte[]? CapturePendingScreenshot(RenderTarget2D? renderTarget)
    {
        return CaptureRenderTargetAsPng(renderTarget);
    }

    [ExcludeFromCodeCoverage]
    internal virtual void DrawRenderTargetToBackBuffer(RenderTarget2D renderTarget)
    {
        // Scale the virtual-resolution render target up to fill the physical window while
        // preserving 16:9 aspect (adds black bars if the window is a different aspect ratio),
        // rather than stretching to the raw viewport bounds.
        var destination = CalculateLetterboxDestination(
            GraphicsDevice.Viewport.Bounds, renderTarget.Width, renderTarget.Height);

        _spriteBatch.Begin(samplerState: SamplerState.LinearClamp);
        _spriteBatch.Draw(renderTarget, destination, Color.White);
        _spriteBatch.End();
    }

    /// <summary>
    /// Computes the aspect-preserving, centered destination rectangle for blitting a
    /// <paramref name="virtualWidth"/>x<paramref name="virtualHeight"/> render target into
    /// <paramref name="viewport"/>. The result fills the viewport on the fitting axis and is
    /// centered (letterboxed/pillarboxed) on the other.
    /// </summary>
    internal static Rectangle CalculateLetterboxDestination(Rectangle viewport, int virtualWidth, int virtualHeight)
    {
        // Guard against degenerate inputs (zero/negative viewport or virtual dims) that would
        // produce division by zero or negative destination sizes. Not reachable in normal
        // operation (the render target and back buffer always have positive dims), but the
        // guard makes the contract explicit and prevents NaN/negative rects if a future caller
        // passes a zero-sized viewport (e.g. a minimized window on some platforms).
        if (virtualWidth <= 0 || virtualHeight <= 0 || viewport.Width <= 0 || viewport.Height <= 0)
            return Rectangle.Empty;

        float scale = Math.Min(viewport.Width / (float)virtualWidth, viewport.Height / (float)virtualHeight);
        int destWidth = (int)Math.Round(virtualWidth * scale);
        int destHeight = (int)Math.Round(virtualHeight * scale);
        int destX = viewport.X + (viewport.Width - destWidth) / 2;
        int destY = viewport.Y + (viewport.Height - destHeight) / 2;
        return new Rectangle(destX, destY, destWidth, destHeight);
    }

    /// <summary>
    /// Inverse of <see cref="CalculateLetterboxDestination"/>: maps a mouse position given in
    /// physical window/client pixels into the fixed <paramref name="virtualWidth"/>x
    /// <paramref name="virtualHeight"/> design space the stages author against. Returns null when
    /// the point falls outside the letterboxed destination (i.e. on the black bars), so callers
    /// can treat it as "no hit". Stages draw into the 1280x720 render target and read
    /// <see cref="GraphicsDevice.Viewport"/> during Update (which is the back buffer = window
    /// size, NOT the 1280x720 target), so raw mouse coords must be routed through this before
    /// hit-testing against design-space rectangles.
    /// </summary>
    internal static Point? WindowToVirtualCoordinates(Point windowPoint, Rectangle viewport, int virtualWidth, int virtualHeight)
    {
        var dest = CalculateLetterboxDestination(viewport, virtualWidth, virtualHeight);
        if (windowPoint.X < dest.X || windowPoint.X >= dest.Right ||
            windowPoint.Y < dest.Y || windowPoint.Y >= dest.Bottom)
            return null;

        int vx = (int)Math.Round((windowPoint.X - dest.X) * virtualWidth / (float)dest.Width);
        int vy = (int)Math.Round((windowPoint.Y - dest.Y) * virtualHeight / (float)dest.Height);
        // Clamp to virtual bounds to guard against rounding at the right/bottom edge.
        if (vx < 0) vx = 0;
        if (vy < 0) vy = 0;
        if (vx >= virtualWidth) vx = virtualWidth - 1;
        if (vy >= virtualHeight) vy = virtualHeight - 1;
        return new Point(vx, vy);
    }

    internal static Point? ClientToBackBufferCoordinates(
        Point clientPoint,
        Point clientSize,
        Rectangle backBufferViewport)
    {
        if (clientSize.X <= 0 || clientSize.Y <= 0 ||
            backBufferViewport.Width <= 0 || backBufferViewport.Height <= 0)
            return null;

        if (clientPoint.X < 0 || clientPoint.Y < 0 ||
            clientPoint.X >= clientSize.X || clientPoint.Y >= clientSize.Y)
            return null;

        int backBufferX = backBufferViewport.X +
            (int)Math.Round(clientPoint.X * backBufferViewport.Width / (double)clientSize.X);
        int backBufferY = backBufferViewport.Y +
            (int)Math.Round(clientPoint.Y * backBufferViewport.Height / (double)clientSize.Y);

        if (backBufferX >= backBufferViewport.Right)
            backBufferX = backBufferViewport.Right - 1;
        if (backBufferY >= backBufferViewport.Bottom)
            backBufferY = backBufferViewport.Bottom - 1;

        return new Point(backBufferX, backBufferY);
    }

    /// <summary>
    /// Instance wrapper around <see cref="WindowToVirtualCoordinates"/> using the current
    /// <see cref="GraphicsDevice.Viewport"/> (the back buffer during Update) and the fixed
    /// virtual resolution from <see cref="GameConstants.Display"/>. Stages call this during
    /// hit-testing to convert raw window mouse coords into the 1280x720 design space their
    /// rectangles are authored in.
    /// </summary>
    internal Point? MapMouseToVirtual(Point windowPoint)
    {
        // If no graphics device is available (e.g. headless tests with an uninitialized game, or
        // before Initialize completes), assume a 1:1 window->virtual mapping so hit-testing
        // against design-space rects still works instead of crashing.
        if (_graphicsManager == null)
            return windowPoint;
        var viewport = TryGetViewportBounds();
        if (viewport == null)
            return windowPoint;

        var clientSize = TryGetClientSize();
        var backBufferPoint = windowPoint;
        if (clientSize is Point actualClientSize)
        {
            if (actualClientSize.X <= 0 || actualClientSize.Y <= 0)
                return null;

            var normalizedPoint = ClientToBackBufferCoordinates(
                windowPoint,
                actualClientSize,
                viewport.Value);
            if (normalizedPoint == null)
                return null;

            backBufferPoint = normalizedPoint.Value;
        }

        return WindowToVirtualCoordinates(backBufferPoint, viewport.Value,
            GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight);
    }

    /// <summary>
    /// Explicit <see cref="IStageGame.MapMouseToVirtual"/> implementation. The implicit
    /// implementer above stays <c>internal</c> so existing in-game callers keep their current
    /// access level; this thin forwarding member lets <see cref="BaseGame"/> satisfy the
    /// public <see cref="IStageGame"/> contract without widening the original method.
    /// </summary>
    Point? IStageGame.MapMouseToVirtual(Point windowPoint) => MapMouseToVirtual(windowPoint);

    /// <summary>
    /// Returns the current back-buffer viewport bounds (used by <see cref="MapMouseToVirtual"/>),
    /// or null when no <see cref="GraphicsDevice"/> is available (headless tests / pre-Initialize).
    /// Extracted as a seam so headless tests can override it with a known rectangle instead of
    /// requiring a live GraphicsDevice.
    /// </summary>
    [ExcludeFromCodeCoverage]
    protected virtual Rectangle? TryGetViewportBounds()
    {
        var graphicsDevice = GraphicsDevice;
        return graphicsDevice == null ? null : graphicsDevice.Viewport.Bounds;
    }

    [ExcludeFromCodeCoverage]
    protected virtual Point? TryGetClientSize()
    {
        var window = GetGameWindow();
        if (window == null)
            return null;

        return new Point(window.ClientBounds.Width, window.ClientBounds.Height);
    }

    /// <summary>
    /// Applies platform-specific defaults to the graphics device manager. On Windows the
    /// hardware fullscreen mode switch is disabled (borderless windowed fullscreen) to avoid
    /// the exclusive-mode display takeover that broke drum-config mouse mapping.
    /// </summary>
    [ExcludeFromCodeCoverage]
    private static void ApplyPlatformGraphicsDefaults(GraphicsDeviceManager manager)
    {
        if (OperatingSystem.IsWindows())
            manager.HardwareModeSwitch = false;
    }

    [ExcludeFromCodeCoverage]
    internal virtual void CompleteBaseDraw(GameTime gameTime)
    {
        base.Draw(gameTime);
    }

    private static byte[]? CaptureRenderTargetAsPng(RenderTarget2D? renderTarget)
    {
        if (renderTarget == null || renderTarget.IsDisposed)
            return null;

        using var stream = new MemoryStream();
        renderTarget.SaveAsPng(stream, renderTarget.Width, renderTarget.Height);
        return stream.ToArray();
    }

    private void OnGraphicsSettingsChanged(object? sender, GraphicsSettingsChangedEventArgs e)
    {
        if (_fixedFrameClock != null && e.NewSettings.VSync)
        {
            // Offline render mode keeps the transient VSync=false on every reapply.
            // Reasserting fires a nested event with the corrected settings, which
            // publishes config/telemetry and recreates the render target once.
            _graphicsManager.SetVSync(false);
            return;
        }

        ApplyFramePacing(e.NewSettings.VSync);

        // Update configuration when graphics settings change. In render mode the
        // forced VSync=false is transient: keep the configured value so the override
        // is never written back to config.db.
        var configSettings = e.NewSettings;
        if (_fixedFrameClock != null && e.NewSettings.VSync != ConfigManager.Config.VSyncWait)
        {
            configSettings = e.NewSettings.Clone();
            configSettings.VSync = ConfigManager.Config.VSyncWait;
        }

        ConfigManager.Config.UpdateFromGraphicsSettings(configSettings);
        CrashContextPublisher.PublishConfiguration(_gameCrashDiagnostics, ConfigManager.Config);
        CrashContextPublisher.PublishGraphics(
            _gameCrashDiagnostics,
            e.NewSettings,
            _graphicsManager.IsDeviceAvailable);

        var safeSettingsFields = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Width"] = e.NewSettings.Width,
            ["Height"] = e.NewSettings.Height,
            ["Fullscreen"] = e.NewSettings.IsFullscreen,
            ["VSync"] = e.NewSettings.VSync
        };
        _gameCrashDiagnostics.Breadcrumbs.Record(CrashBreadcrumbEvents.GraphicsSettingsChanged, safeSettingsFields);

        // Log the change
        _logger.LogCrashEvent(
            LogLevel.Information,
            CrashLogEvents.GraphicsSettingsChanged,
            e.NewSettings.Width,
            e.NewSettings.Height,
            e.NewSettings.IsFullscreen,
            e.NewSettings.VSync);

        // Always recreate render target when graphics settings change
        // This handles resolution changes, fullscreen toggle, and other graphics changes
        try
        {
            // Dispose old render target if it exists
            if (_renderTarget != null && !_renderTarget.IsDisposed)
            {
                _renderTarget.Dispose();
            }

            // Recreate at the fixed virtual resolution. The render target is decoupled from the
            // display resolution; the new physical size only affects the letterbox blit in Draw().
            _renderTarget = _graphicsManager.RenderTargetManager.GetOrCreateRenderTarget(
                "MainRenderTarget",
                GameConstants.Display.VirtualWidth,
                GameConstants.Display.VirtualHeight);

            _logger.LogInformation("Render target recreated: {Width}x{Height}",
                GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error recreating render target");
            _renderTarget = null; // Will be recreated in Draw() method
        }
    }

    private void OnGraphicsDeviceLost(object? sender, EventArgs e)
    {
        // Handle device lost scenario
        var settings = _graphicsManager?.Settings;
        if (settings != null)
        {
            CrashContextPublisher.PublishGraphics(_gameCrashDiagnostics, settings, isDeviceAvailable: false);
        }

        _gameCrashDiagnostics.Breadcrumbs.Record(CrashBreadcrumbEvents.GraphicsDeviceLost);
        _logger.LogCrashEvent(LogLevel.Warning, CrashLogEvents.GraphicsDeviceLost);

        // HPA-1019: a lost device can no longer produce valid captured frames. The
        // event is raised on the game thread, so fail the active capture with this
        // cause instead of letting the render loop silently continue; live play is
        // unchanged (the session is null outside render mode).
        _offlineCapture?.Fail("The graphics device was lost during the offline capture.");
    }

    private void OnGameExiting(object? sender, EventArgs e)
    {
        // Release the Windows keep-awake request before the config flush; it is a
        // no-op unless a frame already held it (HPA-1118).
        UpdateDisplayKeepAwake(false);

        // Belt-and-suspenders: ensure any deferred config write (e.g. scroll-speed)
        // is flushed even if the normal stage-deactivation path is skipped.
        try
        {
            if (ConfigManager is ConfigManager concrete)
                concrete.FlushPendingSave();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to flush pending config save on exit");
        }
    }

    private void OnGraphicsDeviceReset(object? sender, EventArgs e)
    {
        // Handle device reset scenario
        // Render targets are automatically recreated by the graphics manager
        var settings = _graphicsManager.Settings;
        if (settings != null)
        {
            CrashContextPublisher.PublishGraphics(
                _gameCrashDiagnostics,
                settings,
                _graphicsManager.IsDeviceAvailable);
        }

        _gameCrashDiagnostics.Breadcrumbs.Record(CrashBreadcrumbEvents.GraphicsDeviceReset);
        _logger.LogCrashEvent(LogLevel.Information, CrashLogEvents.GraphicsDeviceReset);

        // Ensure our main render target is recreated after device reset
        try
        {
            _renderTarget = _graphicsManager.RenderTargetManager.GetOrCreateRenderTarget(
                "MainRenderTarget",
                GameConstants.Display.VirtualWidth,
                GameConstants.Display.VirtualHeight);

            _logger.LogInformation("Main render target recreated after device reset");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error recreating render target after device reset");
            _renderTarget = null; // Will be recreated in Draw() method
        }
    }

    private void PublishMidiDeviceCountIfChanged()
    {
        var midiDeviceCount = InputManager.ConnectedMidiDeviceCount;
        if (midiDeviceCount == _lastKnownMidiDeviceCount)
        {
            return;
        }

        _lastKnownMidiDeviceCount = midiDeviceCount;
        CrashContextPublisher.PublishInput(_gameCrashDiagnostics, midiDeviceCount);
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["MidiDeviceCount"] = midiDeviceCount
        };
        _gameCrashDiagnostics.Breadcrumbs.Record(CrashBreadcrumbEvents.MidiDeviceCountChanged, fields);
        _logger.LogCrashEvent(
            LogLevel.Debug,
            CrashLogEvents.MidiDeviceCountChanged,
            midiDeviceCount);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeManagedResources();
        }
        base.Dispose(disposing);
    }

    private void DisposeManagedResources()
    {
        // Unsubscribe from Game.Exiting to avoid double-flush during normal shutdown
        Exiting -= OnGameExiting;

        // Every teardown step below is best-effort: a sibling failure is logged
        // and must not skip the remaining cleanup or the ordered JSON-RPC
        // shutdown and shared input disposal at the end of this method.

        // Cancel and complete any prepared-chart commands before stage resources begin
        // disposing. Queued update delegates observe the same lifecycle token and become
        // no-ops if they are drained after shutdown starts.
        TryRunTeardownStep("game API implementation", () => _gameApiImplementation?.Dispose());

        // Abort any in-flight encoder after the API lifecycle cancellation so a
        // stopCapture finalization cannot keep the process (or a child FFmpeg) alive.
        TryRunTeardownStep("offline capture", () => _offlineCapture?.Dispose());
        _offlineCapture = null;
        _offlineAudioTransport = null;
        _fixedFrameClock = null;

        // Dispose StageManager first to properly cleanup all stages
        if (StageManager != null)
        {
            var stageManager = StageManager;
            TryRunTeardownStep("stage manager", stageManager.Dispose);
            StageManager = null!;
        }

        // Dispose the game-owned song library and its database after the stages
        // (HPA-801): stages may still read the library during their own disposal.
        TryRunTeardownStep("song library", () => _songLibrary?.Dispose());
        _songLibrary = null;

        // Dispose the online library connection once stages have let go of its list.
        TryRunTeardownStep("online library", () => OnlineLibrary?.Dispose());
        OnlineLibrary = null;

        // Dispose other managers
        var graphicsManager = _graphicsManager;
        if (graphicsManager != null)
        {
            TryRunTeardownStep("graphics manager", () =>
            {
                graphicsManager.SettingsChanged -= OnGraphicsSettingsChanged;
                graphicsManager.DeviceLost -= OnGraphicsDeviceLost;
                graphicsManager.DeviceReset -= OnGraphicsDeviceReset;
                graphicsManager.Dispose();
            });
        }

        // Dispose resource manager
        TryRunTeardownStep("resource manager", () => ResourceManager?.Dispose());

        // Dispose the updater's owned HttpClient (only created when the updater is enabled)
        TryRunTeardownStep("update HTTP client", () => _updateHttpClient?.Dispose());
        _updateHttpClient = null;

        // Stop and dispose game API server
        var gameApiCancellation = _gameApiCancellation;
        if (gameApiCancellation is not null)
        {
            TryRunTeardownStep("game API cancellation", () => gameApiCancellation.Cancel());
        }

        if (_gameApiStartTask is not null)
        {
            try
            {
                _gameApiStartTask.GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                LogTeardownFailure(ex, "Error waiting for JSON-RPC server startup to complete");
            }
            finally
            {
                _gameApiStartTask = null;
            }
        }

        if (gameApiCancellation is not null)
        {
            try
            {
                gameApiCancellation.Dispose();
            }
            catch (Exception ex)
            {
                LogTeardownFailure(ex, "Error disposing game API cancellation");
            }
            finally
            {
                _gameApiCancellation = null;
            }
        }

        if (_jsonRpcServer != null)
        {
            var jsonRpcServer = _jsonRpcServer;
            try
            {
                // The first Windows Update runs before MonoGame establishes its WinForms loop.
                // Start shutdown on a thread-pool context before synchronously waiting for it.
                Task.Run(() => StopJsonRpcServerAsync(jsonRpcServer)).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                LogTeardownFailure(ex, "Error stopping JSON-RPC server");
            }
            finally
            {
                TryRunTeardownStep("JSON-RPC server", jsonRpcServer.Dispose);
                _jsonRpcServer = null;
            }
        }

        // The API server is stopped now, so SendInputAsync/GetGameStateSafe can no longer
        // legitimately reach the shared input manager. Dispose it exactly once here rather
        // than during stage teardown, and make the shutdown safe for API-disabled or
        // partially initialized games.
        if (InputManager != null)
        {
            var inputManager = InputManager;
            try
            {
                inputManager.PadCommandResolver = null;
                inputManager.Dispose();
            }
            catch (Exception ex)
            {
                LogTeardownFailure(ex, "Error disposing input manager");
            }
            finally
            {
                InputManager = null!;
            }
        }

        // Complete any pending screenshot task to prevent callers from blocking indefinitely
        var pendingScreenshot = Interlocked.Exchange(ref _pendingScreenshot, null);
        if (pendingScreenshot != null)
        {
            try { pendingScreenshot.TrySetCanceled(); }
            catch { /* Best effort - task may already be completed */ }
        }

        // Dispose other resources
        TryRunTeardownStep("sprite batch", () => _spriteBatch?.Dispose());
        TryRunTeardownStep("main render target", () => _renderTarget?.Dispose());
    }

    /// <summary>
    /// Runs one teardown step during <see cref="DisposeManagedResources"/>. Sibling
    /// teardown is best-effort: a failure is logged and never skips the remaining
    /// cleanup or the ordered JSON-RPC shutdown / shared input disposal.
    /// </summary>
    private void TryRunTeardownStep(string stepName, Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            LogTeardownFailure(ex, "Error during game shutdown: {TeardownStep}", stepName);
        }
    }

    /// <summary>
    /// Logs a teardown failure without ever throwing: a misbehaving logging
    /// provider must not skip the remaining shutdown steps (API stop, input
    /// disposal) that run after the failing step.
    /// </summary>
    private void LogTeardownFailure(Exception exception, string message, params object?[] args)
    {
        try
        {
            _logger.LogError(exception, message, args);
        }
        catch
        {
            // Teardown logging is best-effort; never let it abort shutdown.
        }
    }
}

public class Game1 : BaseGame, IGameApplication
{
    internal Game1(
        IGameCrashDiagnostics crashDiagnostics)
        : base(crashDiagnostics)
    {
    }
}
