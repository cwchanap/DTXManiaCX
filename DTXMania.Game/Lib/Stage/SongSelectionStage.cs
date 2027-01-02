using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Utilities;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// Song selection stage implementation based on DTXManiaNX CStage選曲
    /// Handles song list display, navigation, and selection with BOX folder support
    /// </summary>
    public class SongSelectionStage : BaseStage, IStageTelemetryProvider
    {
        #region Fields

        private SpriteBatch? _spriteBatch;
        private IResourceManager _resourceManager = null!;
        private IFont? _font;
        // Themed display font for the tab bar; null = draw tabs with _font (NX).
        private IFont? _tabFont;
        private IFont? _historyFont;
        // Optional themed role faces; null keeps the shared UI font (NX) and
        // per-string coverage falls back to it as well.
        private IFont? _barTitleFont;
        private IFont? _artistFont;
        private IFont? _playbackProfileFont;
        // Song titles and artists in the list (UI.SongTitleFontFamily); null = _font.
        private IFont? _songTitleFont;
        // The shared confirmation prompt's own faces (DTXCX-96): the look Title uses,
        // loaded and released with the stage, and the CJK serif beside them for the
        // name line. Null keeps the prompt's text undrawn, as on Title.
        private IFont? _promptTitleFont;
        private IFont? _promptBodyFont;
        private IFont? _promptButtonFont;
        private IFont? _promptBodyFallbackFont;
        private Texture2D? _whitePixel;

        // HPA-796: the stage owns one cached white pixel for this activation (RemoveReference
        // on teardown); _whitePixel above is the borrowed raw texture lent to the UI components.
        private ITexture? _whitePixelResource;

        // DTXManiaNX Background Graphics (Phase 3) - Main background now handled by BaseStage
        private ITexture? _headerPanelTexture;
        private ITexture? _footerPanelTexture;
        private ITexture? _iconSheet;
        private ITexture? _tabIcons;
        private SongListNode? _selectedSong;
        private int _currentDifficulty = 0;

        // Instance-scoped search/filter/sort state.
        // StageManager caches one SongSelectionStage per game instance in its
        // _stages dictionary, so this field survives Title→SongSelect re-entry
        // without leaking across separate game/test instances.
        private SongFilterCriteria _filterCriteria = SongFilterCriteria.Default;

        private System.Collections.Generic.IReadOnlyList<FilteredSongResult>? _filteredView;
        private readonly ISongListFilterService _filterService = new SongListFilterService();
        private bool _showEmptyFilterMessage;

        // True once the activation's initializer terminal has been applied on the update
        // thread (success or fallback), so the search modal stops waiting on the library.
        private bool _libraryInitializationCompleted;

        // UI Components - Enhanced DTXManiaNX style. Required stage components built by
        // InitializeUI during Activate; declaration-site assertions preserve the previous
        // fail-fast if anything touches them before activation.
        private UIManager _uiManager = null!;
        private SongListDisplay _songListDisplay = null!;
        private SongStatusPanel _statusPanel = null!;
        private PlayHistoryPanel _playHistoryPanel = null!;
        private PreviewImagePanel _previewImagePanel = null!;
        private UILabel _titleLabel = null!;
        private UILabel _breadcrumbLabel = null!;
        private PlaybackProfileLabel _playbackProfileLabel = null!;
        private UIPanel _mainPanel = null!;

        // Input tracking using the shared game InputManager (updated by BaseGame)
        private IInputManager? _inputManager;
        private IConfigManager? _configManager;

        // HPA-1165: mouse sampling seam — production reads Mouse.GetState, tests feed frames.
        private readonly Func<Microsoft.Xna.Framework.Input.MouseState> _mouseStateProvider;

        // Random-select seam: given the candidate count, the candidate index to pick;
        // null picks uniformly at random (tests pin the pick so gate tests are exact).
        private readonly Func<int, int>? _randomCandidateIndex;

        // Delete-runner seam: production delegates to the game-owned library; tests
        // control when one confirmed delete completes without writing stage state.
        private readonly Func<SongListNode, SongDeletionPlan, Task<SongLibraryDeleteResult>>? _deleteSongAsync;
        private readonly Action<ConfirmPrompt>? _deleteOverlayOpened;

        // Navigation state
        private SongBrowseState _allSongsBrowse = new();

        // The tabs whose folders the game builds from the library, in memory.
        private readonly IReadOnlyDictionary<SongSelectionTab, BuiltTab> _builtTabs;

        // The folder whose songs the list shows. The game API thread reads it.
        private SongListNode? _openFolder;

        /// <summary>Stands for the Random row in <see cref="_rememberedRows"/>: every list makes its own.</summary>
        private const string RandomRow = "random";

        // The row to select when a tab's rows are put into the list, by stable identity, and
        // the tab whose rows the list holds now.
        private readonly Dictionary<SongSelectionTab, string?> _rememberedRows = new();
        private SongSelectionTab _listedTab = SongSelectionTab.AllSongs;
        private bool _isProjectingPreparedSelection;
        private PreparedChartSelection? _preparedChartSelection;

        // Search/filter modal
        private SongSearchFilterModal? _searchFilterModal = null;
        private ITextInputSource? _textInputSource = null;
        private Microsoft.Xna.Framework.Input.MouseState? _previousMouseState = null;
        // HPA-1165: the click offered to the stage this update (1280x720 space), sampled
        // once at the start of HandleInput; and the corner-tab icon control (null when
        // the skin art is incomplete).
        private Microsoft.Xna.Framework.Point? _sampledMouseClick;
        private SongSelectionCornerTabs? _cornerTabs;

        // CX Neon (HPA-1107): the view that draws the screen in place of the NX components,
        // null on the classic layout, and what its left side was last built from.
        private NeonSongSelectView? _neonView;
        private (SongListNode? Node, int Difficulty, int PlaySpeed, bool Bookmarked, object? Scores,
            SongAuthors Authors, SongLibrarySnapshot? Library) _neonContentKey;
        private bool _guideOpen;
        // The stage is cached and nothing resets these two, so they last until the game closes.
        private bool _keyboardHints;
        private bool _captions;

        // The Chart author window (E key), null while it is closed.
        private ChartAuthorWindow? _authorWindow;
        private NxAuthorWindow? _nxAuthorWindow;

        // The delete confirmation (DTXCX-96) and the song and plan it was opened on:
        // a visit's overlay, closed when the player leaves.
        private ConfirmPrompt? _deletePrompt;
        private SongListNode? _deletePromptSong;
        private SongDeletionPlan? _deletePromptPlan;

        // The delete's error box and the one waiting to be shown: stage-owned, so they
        // survive leaving song select and show on the next visit (spec section 5).
        private ConfirmPrompt? _deleteErrorBox;
        private bool _deleteErrorBoxPadDismissalPending;
        private (string Title, string Message)? _pendingDeleteError;

        // The running delete, owned by the stage object and not by one visit (spec
        // section 3), with the identity and id of the song it deletes. The hierarchy
        // generation is captured at the start so a worker exception can use it too.
        private Task<SongLibraryDeleteResult>? _runningDelete;
        private string? _deletingSongIdentity;
        private int? _deletingSongId;
        private long _deleteStartedHierarchyVersion = -1;

        // Executed deletes whose post-delete hierarchy this stage has not applied yet
        // (or whose worker failed outright): until a newer hierarchy is shown, the song
        // cannot start and its preview does not start (spec section 3). Keyed by the
        // song's stable identity; the value is the hierarchy generation before the
        // post-delete rebuild. Only a later hierarchy replacement resolves it — a
        // score-only publication bumping the publication version does not.
        private readonly Dictionary<string, long> _deleteLimits = new(StringComparer.Ordinal);

        // The active tab's rows from before a refresh that may remove the selected row
        // (the open folder's list and every list outside it), captured at reconciliation;
        // null when the next refresh captures from the list on screen instead.
        private sealed record CursorListsBeforeRefresh(SongSelectionTab Tab, CursorListLevel[] Levels);
        private CursorListsBeforeRefresh? _cursorListsBeforeRefresh;
        // By author's open-folder rows from just before the list's authors changed while
        // another tab showed; used once when By author is next opened, so a folder or song
        // that left hands the cursor to its neighbour and the folders rebuild only on use.
        private CursorListLevel[]? _pendingByAuthorCursorLists;
        // Latest songs' rows kept when they are discarded before Latest is listed again;
        // used once when Latest is next opened, so a removed remembered song hands the
        // cursor to its neighbour per the cursor rule.
        private CursorListLevel[]? _pendingLatestCursorLists;

        // Quick Settings popup (bass drum x2, NX quick config)
        private QuickSettingsPopup? _quickSettingsPopup = null;
        private int _quickSettingsPlaySpeedAtOpen;

        // NX CCommandHistory: two hits of the same pad within 500 ms make a double hit.
        private const double PadDoubleHitWindowSeconds = 0.5;
        private int _lastDoubleHitPadLane = -1;
        private double _lastDoubleHitPadTime;

        // When Activate last opened or left a folder; null once another command or tab came after it.
        private double? _folderActivatedTime;

        // DTXMania pattern: timing and animation
        private double _elapsedTime;
        private SongSelectionPhase _selectionPhase = SongSelectionPhase.FadeIn;
        private double _phaseStartTime;        // Performance optimization: Input debouncing
        private double _lastNavigationTime = 0;

        // Note: Using global stage transition debouncing from BaseGame

        // Constants for DTXMania-style display - using values from SongSelectionUILayout
        private const int CENTER_INDEX = SongSelectionUILayout.SongBars.CenterIndex;

        private const int FloorTomLaneIndex = (int)PerformanceUILayout.LaneType.FT;
        private const int SnareLaneIndex = (int)PerformanceUILayout.LaneType.SN;
        private const int HiHatLaneIndex = (int)PerformanceUILayout.LaneType.HH;
        private const int BassDrumLaneIndex = (int)PerformanceUILayout.LaneType.DB;

        // RenderTarget management for stage-level resource pooling
        private RenderTarget2D? _stageRenderTarget;

        // Preview sound functionality (HPA-802): the controller owns the audio
        // facts (managed sound/instance refs, delayed start, prepared playback
        // state and elapsed time); the stage selects paths and owns the prepared
        // selection record.
        private readonly SongSelectionPreviewController _previewController;

        // HPA-1224: decodes preview sounds, the preview image and bar jackets on a
        // worker through this activation's background scope; textures and sounds
        // are created when the scope drains on the update thread.
        private readonly IBackgroundAssetLoader _assetLoader;

        // Library publication intake (HPA-802): owns the publication subscription, the
        // applied snapshot/score-identity index/version marker, active roots, flat-row
        // eligibility and the library-empty classification. The library is resolved
        // lazily and the stage drives reconciliation linearly.
        private readonly SongSelectionLibraryIntake _intake;
        private bool _libraryPublicationReconcileFailed;

        // Tabs and bookmark writes (HPA-802): owns the active tab, the Recent/Bookmarks
        // caches with their distinct empty/error states, the refresh request/consumption
        // protocol, flat-tab loads, and the durable bookmark write path. Resolves the
        // library lazily; the stage keeps input/overlay policy, navigation and the
        // visible-list projection.
        private readonly SongSelectionTabs _tabs;

        // Online library list state (DTXCX-85): the list taken over from OnlineLibrary.Current
        // on rest, its matching against the applied library, and the Latest songs rows made
        // from that matching when the tab is opened. Update-thread owned.
        private readonly Func<OnlineSongList?> _onlineListProvider;
        private OnlineSongList? _onlineList;
        private LatestSongsMatching? _onlineMatching;
        private List<SongListNode>? _latestRows;

        // Navigation sound functionality (same as TitleStage)
        private ISound? _cursorMoveSound;
        private ISound? _gameStartSound;

        private sealed record BuiltTab(
            SongBrowseState Browse, Func<IEnumerable<SongListNode>, List<SongListNode>> BuildFolders);

        private sealed record PreparedChartSelection(
            SongListNode Node,
            SongChart Chart,
            int DifficultyIndex,
            string TelemetryIdentity);

        private sealed record PreparedChartResolution(
            SongListNode Node,
            SongChart Chart,
            int DifficultyIndex,
            IReadOnlyList<string> AncestorBoxPaths);

        #endregion

        #region Properties

        public override StageType Type => StageType.SongSelect;

        /// <summary>
        /// The game-owned song library, resolved on use (HPA-801). Operations that
        /// need it fail clearly when the game exposes none — no silent fallback to
        /// a shared instance.
        /// </summary>
        private SongLibrary Library =>
            _game.SongLibrary ?? throw new InvalidOperationException(
                "Song selection requires the game-owned song library, but the game exposes none " +
                "(BaseGame.CreateLoadContentServices must construct it before the StageManager).");

        #endregion

        #region Constructor

        public SongSelectionStage(IStageGame game) : this(game, createPreviewInstance: null)
        {
        }

        // HPA-802 review: narrow test seams — forwards the instance-creation delegate
        // to the preview controller so headless tests can drive the real
        // successful-play path (MonoGame's SoundEffectInstance cannot be constructed
        // in tests), the tabs-owner factory so stage-level tests can own the owner
        // instance (constructor seam, not owner-field reflection), and the tabs
        // loader/writer seams so stage-level tests can gate bookmark loads/writes
        // without touching owner state, the asset loader so tests decide when a
        // background decode completes, and the delete runner plus overlay observer so
        // tests control a confirmed delete's completion and observe the modal it opens.
        // Production uses the single-argument constructor.
        internal SongSelectionStage(
            IStageGame game,
            Func<ISound?, ISoundInstance?>? createPreviewInstance,
            Func<SongSelectionLibraryIntake, Func<StageBackgroundWorkScope?>, ILogger, SongSelectionTabs>? createTabs = null,
            Func<Task<List<SongListNode>>>? loadRecentPlaysAsync = null,
            Func<Task<List<SongListNode>>>? loadBookmarkedNodesAsync = null,
            Func<SongLibrary, int, bool, Task>? setBookmarkAsync = null,
            IBackgroundAssetLoader? assetLoader = null,
            Func<Microsoft.Xna.Framework.Input.MouseState>? mouseStateProvider = null,
            Func<int, int>? randomCandidateIndex = null,
            Func<SongListNode, SongDeletionPlan, Task<SongLibraryDeleteResult>>? deleteSongAsync = null,
            Action<ConfirmPrompt>? deleteOverlayOpened = null,
            Func<OnlineSongList?>? onlineListProvider = null) : base(game)
        {
            if (createTabs != null
                && (loadRecentPlaysAsync != null || loadBookmarkedNodesAsync != null || setBookmarkAsync != null))
            {
                throw new ArgumentException(
                    "createTabs cannot be combined with the tab load/write seams; pass those seams to the factory instead.",
                    nameof(createTabs));
            }

            // HPA-1224: preview sound, preview image and bar jackets decode on the
            // stage's background scope; tests may pass a loader they complete by hand.
            _assetLoader = assetLoader ?? new StageAssetLoader(
                () => BackgroundWork,
                () => _game.GraphicsDevice,
                Logger,
                _game.SoundFactory ?? LiveGameSoundFactory.Default);
            // HPA-802: the preview controller resolves the resource manager lazily,
            // only when a preview loads — construction does no filesystem work.
            _previewController = createPreviewInstance == null
                ? new SongSelectionPreviewController(
                    () => _resourceManager, _assetLoader, Logger, () => _game.OnlineLibrary)
                : new SongSelectionPreviewController(
                    () => _resourceManager, _assetLoader, Logger, createPreviewInstance,
                    () => _game.OnlineLibrary);
            // HPA-802: the intake resolves the game-owned library lazily —
            // construction does no database or filesystem work.
            _intake = new SongSelectionLibraryIntake(() => Library);
            // The tabs owner wires the real query functions; the optional seams exist
            // only for tests (deterministic TCS gates over loads/writes).
            _tabs = createTabs != null
                ? createTabs(_intake, () => BackgroundWork, Logger)
                : new SongSelectionTabs(
                    () => Library,
                    _intake,
                    () => BackgroundWork,
                    Logger,
                    loadRecentPlaysAsync,
                    loadBookmarkedNodesAsync,
                    setBookmarkAsync);
            _builtTabs = new Dictionary<SongSelectionTab, BuiltTab>
            {
                [SongSelectionTab.ByLevel] = new(new SongBrowseState(), SongGroupBuilder.BuildLevelFolders),
                [SongSelectionTab.ByArtist] = new(new SongBrowseState(), SongGroupBuilder.BuildArtistFolders),
                [SongSelectionTab.ByAuthor] = new(
                    new SongBrowseState(), songs => SongGroupBuilder.BuildAuthorFolders(songs, Authors))
            };
            _inputManager = game.InputManager;
            _mouseStateProvider = mouseStateProvider
                ?? (() => Microsoft.Xna.Framework.Input.Mouse.GetState());
            // Test seam: a deterministic candidate pick, so gate tests need no 50/50 luck.
            _randomCandidateIndex = randomCandidateIndex;
            _deleteSongAsync = deleteSongAsync;
            _deleteOverlayOpened = deleteOverlayOpened;
            // Test seam: production reads the game-owned OnlineLibrary.Current on every update.
            _onlineListProvider = onlineListProvider ?? (() => _game.OnlineLibrary?.Current);
        }

        #endregion

        #region Stage Lifecycle

        public override void Activate(StageTransitionPayload? payload = null)
        {
            base.Activate(payload);

            // Use game's shared InputManager (supports MCP key injection).
            // HPA-804: the accepted SongTransition→SongSelect handoff already ran
            // the input boundary clear inside StageManager's completion path;
            // skipping the duplicate entry clear keeps input accepted after that
            // boundary alive until the next input tick.
            _inputManager = _game.InputManager;
            if (_inputManager == null)
                Logger.LogWarning("SongSelect input is disabled because the game did not provide an InputManager.");
            if (payload is not SongSelectInputHandoff)
                _inputManager?.ClearPendingCommands();
            // base.Activate already retired the prior activation's scope, so no queued
            // initializer/publication/tab callback can write into this activation.
            _intake.Reset();
            _libraryInitializationCompleted = false;
            _libraryPublicationReconcileFailed = false;

            // The handler is bound to this activation's fresh scope, so a retained delegate
            // from an earlier activation can never write into this one.
            _intake.Subscribe(BackgroundWork, ApplyPendingLibraryPublication);

            // Get config manager from game
            _configManager = _game.ConfigManager;

            if (_configManager != null)
            {
                _configManager.ScrollSpeedChanged += OnScrollSpeedChanged;
            }

            // Initialize graphics resources
            InitializeGraphicsResources();

            // Try to load a SpriteFont for UI components
            IFont? uiFont = null;
            try
            {
                uiFont = _resourceManager.LoadFont(SongSelectionUILayout.Background.DefaultFontName,
                    SongSelectionUILayout.Background.DefaultFontSize, FontStyle.Regular);
            }
            catch (Exception)
            {
                // Only log critical errors

                // Create a simple fallback font for testing
                try
                {
                    uiFont = CreateFallbackFont();
                }
                catch (Exception)
                {
                }
            }            // Load DTXManiaNX background graphics (Phase 3)
            LoadUIGraphics();

            // Load navigation sound (same as TitleStage)
            LoadNavigationSound();

            // Initialize stage RenderTargets for shared use
            try
            {
                InitializeStageRenderTargets();
            }
            catch (Exception)
            {
                // RT init failed (device-lost, OOM) — release all acquired resources
                uiFont?.RemoveReference();
                uiFont = null;
                _headerPanelTexture?.RemoveReference();
                _headerPanelTexture = null;
                _footerPanelTexture?.RemoveReference();
                _footerPanelTexture = null;
                _iconSheet?.RemoveReference();
                _iconSheet = null;
                _tabIcons = null;
                _whitePixelResource?.RemoveReference();
                _whitePixelResource = null;
                _whitePixel = null;
                _spriteBatch?.Dispose();
                _spriteBatch = null;
                ReleaseManagedSound(ref _cursorMoveSound);
                ReleaseManagedSound(ref _gameStartSound);
                throw;
            }

            // Retain the loaded font for direct draw paths (scroll-speed label, empty-filter message)
            _font = uiFont;

            // Optional themed display font for the tab bar; null keeps the shared UI font.
            try
            {
                var theme = CurrentTheme;
                var tabFamily = ResolveTabFontFamily(theme);
                if (tabFamily.Length > 0)
                    _tabFont = _resourceManager.LoadFont(tabFamily, ResolveTabFontSize(theme));
            }
            catch (Exception)
            {
                _tabFont = null;
            }

            try
            {
                _songTitleFont = _resourceManager.LoadFont(CurrentTheme.GetSongTitleFontFamily(),
                    SongSelectionUILayout.Background.DefaultFontSize, FontStyle.Regular);
            }
            catch (Exception)
            {
                _songTitleFont = null;
            }

            // Optional themed role faces for the song bars and the playback
            // caption; each is independently nullable so one failed role never
            // costs the others. Strings a face cannot cover keep the shared UI
            // font at their call sites.
            var roleTheme = CurrentTheme;
            _barTitleFont = TryLoadThemedFont(
                ResolveBarTitleFontFamily(roleTheme), ResolveBarTitleFontSize(roleTheme));
            _artistFont = TryLoadThemedFont(
                ResolveArtistFontFamily(roleTheme), ResolveArtistFontSize(roleTheme));
            _playbackProfileFont = TryLoadThemedFont(
                ResolvePlaybackProfileFontFamily(roleTheme), ResolvePlaybackProfileFontSize(roleTheme));

            // The delete prompt's faces (DTXCX-96), the same Title loads for its quit
            // prompt; each is optional, and the prompt still works without its text.
            // A family that only substituted (e.g. the serif for ShareTechMono) is
            // refused, so a face is either right or absent.
            _promptTitleFont = TryLoadThemedFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.TitleFontSize);
            _promptBodyFont = TryLoadThemedFont(ConfirmPrompt.BodyFontFamily, ConfirmPrompt.BodyFontSize);
            _promptButtonFont = TryLoadThemedFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.ButtonFontSize);
            _promptBodyFallbackFont = TryLoadThemedFont(ConfirmPrompt.SerifFontFamily, ConfirmPrompt.SerifFontSize);

            // Initialize UI
            InitializeUI(uiFont);

            // A visit starts on the tab the last one ended on. Reset the tab caches before
            // projecting the activation snapshot so reconciliation never renders rows of the
            // previous activation.
            _tabs.ResetForActivation();
            DiscardLatestRows();
            // Each visit asks the library again; while a request runs, the last answer stays.
            _ = _game.OnlineLibrary?.RequestListAsync();

            // Start song loading after the tab state is reset. An initialized manager is
            // reconciled instead of raw-applied, which restores only paths still present in
            // the current snapshot and clears a removed hierarchy before it is displayed.
            InitializeSongList();
            // Warm the recent-plays cache so the Recent tab is filled as soon as it shows.
            _tabs.BeginRecentPlaysLoad();
            // Warm Bookmarks refresh enters the same deferred wait path as the tab switch
            // and rollback reloads: a write still pending from a previous activation
            // (durable across resets) settles before the warm query reads the DB.
            _tabs.RequestBookmarksRefresh();

            SubscribePadLaneHits();

            _currentPhase = StagePhase.FadeIn;
            _selectionPhase = SongSelectionPhase.FadeIn;
            _phaseStartTime = 0;
            _elapsedTime = 0;
            // The stage is cached and its clock restarts, so a hit left over from the
            // last visit must not pair with the first hit of this one.
            _lastDoubleHitPadLane = -1;
            _folderActivatedTime = null;
            _guideOpen = false;
            // HPA-1165: seed the previous mouse state so a button still held from the
            // previous stage produces no click edge on the first update.
            SeedMouseState();
            // Backing out of a song draws this stage once before its first update.
            UpdateNeonView(0);
        }

        public override void Deactivate()
        {
            // HPA-799: retire the activation's background work FIRST, before any UI, input,
            // font, audio or render-target teardown — queued initializer, publication, tab-load
            // and bookmark-rollback callbacks drop here and can never reach disposed
            // resources. Idempotent; the pending UI rollback of an already-committed bookmark
            // write is dropped, never the write itself.
            RetireBackgroundWork();

            // Stop accepting publications before resources and UI collections begin tearing
            // down. A publisher already in flight carries a reporter bound to the retired
            // scope, so its signal drops instead of reaching torn-down UI state.
            _intake.Unsubscribe();

            if (_configManager != null)
            {
                _configManager.ScrollSpeedChanged -= OnScrollSpeedChanged;
                _configManager.FlushPendingSave();
            }

            _intake.Reset();

            RememberRow();

            // Clean up UI
            _uiManager?.Dispose();
            _neonView?.Release();
            _neonView = null;

            RemoveAuthorWindow();
            // The delete prompt belongs to the visit; the error box and a running delete
            // stay with the stage object and show on the next visit (spec sections 3 and 5).
            if (_deletePrompt != null)
                CloseDeletePrompt();

            // Unsubscribe from GameWindow.TextInput so the modal's adapter doesn't
            // keep firing into a deactivated stage.
            _textInputSource?.Dispose();
            _textInputSource = null;
            _searchFilterModal = null;
            if (_quickSettingsPopup != null)
                _quickSettingsPopup.Closed -= OnQuickSettingsClosed;
            _quickSettingsPopup = null;

            UnsubscribePadLaneHits();

            // The shared game InputManager is never owned or disposed here;
            // just drop this stage's reference to it.
            _inputManager = null;

            // Release font reference loaded in Activate for direct-draw paths
            _font?.RemoveReference();
            _font = null;
            _tabFont?.RemoveReference();
            _tabFont = null;
            _historyFont?.RemoveReference();
            _historyFont = null;
            _barTitleFont?.RemoveReference();
            _barTitleFont = null;
            _artistFont?.RemoveReference();
            _artistFont = null;
            _playbackProfileFont?.RemoveReference();
            _playbackProfileFont = null;
            _songTitleFont?.RemoveReference();
            _songTitleFont = null;
            _promptTitleFont?.RemoveReference();
            _promptTitleFont = null;
            _promptBodyFont?.RemoveReference();
            _promptBodyFont = null;
            _promptButtonFont?.RemoveReference();
            _promptButtonFont = null;
            _promptBodyFallbackFont?.RemoveReference();
            _promptBodyFallbackFont = null;

            // Clean up DTXManiaNX background graphics (Phase 3) - using reference counting
            _headerPanelTexture?.RemoveReference();
            _footerPanelTexture?.RemoveReference();

            _iconSheet?.RemoveReference();
            _iconSheet = null;
            _tabIcons = null;

            // HPA-1165: drop the corner-tab control loaded by this activation.
            _cornerTabs?.Release();
            _cornerTabs = null;

            // Clean up preview sound resources
            ClearPreparedPreviewState();

            // Clean up navigation sound (same as TitleStage)
            ReleaseManagedSound(ref _cursorMoveSound);

            // Clean up game start sound
            ReleaseManagedSound(ref _gameStartSound);

            // Clean up graphics resources
            _whitePixelResource?.RemoveReference();
            _whitePixelResource = null;
            _whitePixel = null;
            _spriteBatch?.Dispose();

            // Clean up stage RenderTargets
            CleanupStageRenderTargets();

            _selectionPhase = SongSelectionPhase.Inactive;

            // base.Deactivate() sets _currentPhase = Inactive after running
            // CleanupStageBackground(). Setting it here first would short-circuit
            // the base guard (if (_currentPhase == Inactive) return) and skip
            // background cleanup, leaving a disposed texture reference that breaks
            // SongSelect after a skin switch from Config.
            base.Deactivate();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                // Bounded five-second wait before the game disposes the library: pending
                // durable bookmark writes must never race database disposal.
                _tabs.WaitForPendingWritesAtDisposal();
                WaitForRunningDeleteAtDisposal();
            }
        }

        /// <summary>
        /// The bounded pre-disposal drain for a confirmed delete. The library is
        /// disposed immediately after the stages, while its disposal cancellation does
        /// not stop file removal; give an in-flight delete the same five-second bound
        /// as durable bookmark writes. Never cancels it; faults are contained and logged.
        /// </summary>
        private void WaitForRunningDeleteAtDisposal()
        {
            var delete = _runningDelete;
            if (delete == null)
                return;

            try
            {
                if (!delete.Wait(TimeSpan.FromSeconds(5)))
                {
                    Logger.LogWarning("Timed out waiting for the running song delete during stage disposal");
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "The running song delete failed during stage disposal");
            }
        }

        #endregion

        #region Font Management

        /// <summary>
        /// Create a fallback font when the font factory is not available
        /// </summary>
        private IFont? CreateFallbackFont()
        {
            try
            {
                // Try to create a simple fallback using the resource manager's fallback mechanism
                return _resourceManager.LoadFont(SongSelectionUILayout.Background.DefaultFontName,
                    SongSelectionUILayout.Background.DefaultFontSize, FontStyle.Regular);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Acquire one optional themed role face; an empty family, a failed
        /// load, or a font that is not the requested face (flagged default
        /// fallback or silent family substitution) yields null so the shared
        /// UI font keeps drawing that role. Rejected owned references are
        /// released immediately rather than retained until deactivation.
        /// </summary>
        private IFont? TryLoadThemedFont(string family, int size)
        {
            if (family.Length == 0)
                return null;
            try
            {
                var font = _resourceManager.LoadFont(family, size);
                if (font != null
                    && (font.IsDefaultFontFallback || DisplayText.IsSubstitutedFontFamily(font, family)))
                {
                    font.RemoveReference();
                    return null;
                }
                return font;
            }
            catch (Exception)
            {
                return null;
            }
        }

        #endregion

        #region Background Graphics Loading (Phase 3)

        /// <summary>ui_icons.png, or null if the skin's file is missing, broken or not such a sheet.</summary>
        private ITexture? LoadIconSheet()
        {
            try
            {
                var sheet = _resourceManager.LoadOptionalTexture(TexturePath.UiIcons);
                if (sheet == null || SongSelectionUILayout.Tabs.IsIconSheet(
                        sheet.Width, sheet.Height, SongSelectionUILayout.Tabs.IconRows))
                {
                    return sheet;
                }

                sheet.RemoveReference();
            }
            catch (Exception)
            {
            }

            return null;
        }

        private void LoadUIGraphics()
        {
            // One ui_icons.png load per activation, shared by the Chart author window, the
            // Latest rows and (with Arcade.Icons) the tab icon strip (DTXCX-85).
            _iconSheet = LoadIconSheet();
            if (CurrentTheme.GetBool("Arcade.Icons", false))
                _tabIcons = _iconSheet;

            try
            {
                _headerPanelTexture = _resourceManager.LoadTexture(TexturePath.SongSelectionHeaderPanel);
            }
            catch (Exception)
            {
            }

            try
            {
                _footerPanelTexture = _resourceManager.LoadTexture(TexturePath.SongSelectionFooterPanel);
            }
            catch (Exception)
            {
            }
        }

        #endregion

        #region Initialization

        private void InitializeUI(IFont? uiFont)
        {
            _uiManager = new UIManager();

            // Create main panel sized to the fixed virtual resolution. InitializeUI runs during
            // OnActivate (not during draw), so GraphicsDevice.Viewport is the back buffer (window
            // size), NOT the 1280x720 render target. Sizing from the viewport would make the panel
            // window-dependent and break the fixed-virtual-resolution model.
            _mainPanel = new UIPanel
            {
                Position = Vector2.Zero,
                Size = SongSelectionUILayout.SongListDisplay.Size,
                BackgroundColor = Color.Black * SongSelectionUILayout.Background.MainPanelAlpha,
                LayoutMode = PanelLayoutMode.Manual
            };

            // Create title label (positioned below header panel)
            _titleLabel = new UILabel("Song Selection")
            {
                Position = SongSelectionUILayout.UILabels.Title.Position,
                Size = SongSelectionUILayout.UILabels.Title.Size,
                TextColor = Color.White,
                HasShadow = true,
                HorizontalAlignment = DTXMania.Game.Lib.UI.Components.TextAlignment.Left
            };

            // Create breadcrumb label. Without the UI font UILabel.OnDraw skips the label,
            // leaving the breadcrumb invisible.
            _breadcrumbLabel = new UILabel("")
            {
                Position = SongSelectionUILayout.UILabels.Breadcrumb.Position,
                Size = SongSelectionUILayout.UILabels.Breadcrumb.Size,
                Font = uiFont?.SpriteFont,
                TextColor = Color.Yellow,
                HasShadow = true,
                HorizontalAlignment = DTXMania.Game.Lib.UI.Components.TextAlignment.Left
            };

            // Active speed/pitch profile. Text is populated by SynchronizeActivePlaySpeed
            // from the same config snapshot used by speed-scoped score consumers.
            _playbackProfileLabel = new PlaybackProfileLabel()
            {
                Position = SongSelectionUILayout.UILabels.PlaybackProfile.Position,
                Size = SongSelectionUILayout.UILabels.PlaybackProfile.Size,
                Font = uiFont?.SpriteFont,
                TextColor = Color.LightGreen,
                HasShadow = true,
                HorizontalAlignment = DTXMania.Game.Lib.UI.Components.TextAlignment.Left
            };

            // Create DTXManiaNX-style song list display
            // Use full screen width to accommodate curved layout coordinates.
            // _font/_managedFont stay the shared CJK-capable UI font; the
            // song-title family face is passed separately and chosen per
            // string by coverage, so bars keep their title look without
            // narrowing the fallback's glyph coverage.
            _songListDisplay = new SongListDisplay
            {
                Position = SongSelectionUILayout.SongListDisplay.Position,
                Size = SongSelectionUILayout.SongListDisplay.Size,
                Font = uiFont?.SpriteFont,
                ManagedFont = uiFont,
                BarTitleFont = _barTitleFont,
                ArtistFont = _artistFont,
                SongTitleFont = _songTitleFont,
                WhitePixel = _whitePixel,
                AssetLoader = _assetLoader,
                OnlineLibrary = _game.OnlineLibrary,
                Icons = _iconSheet
            };            // Initialize Phase 2 enhanced rendering
            try
            {
                _songListDisplay.InitializeEnhancedRendering(_game.GraphicsDevice, _resourceManager,
                    _stageRenderTarget);
                _songListDisplay.SetEnhancedRendering(true); // Explicitly enable enhanced rendering
            }
            catch (Exception)
            {
                _songListDisplay.SetEnhancedRendering(false);
            }

            // Create DTXManiaNX-style status panel
            // Position using centralized layout constants
            _statusPanel = new SongStatusPanel
            {
                Position = SongSelectionUILayout.StatusPanel.Position, // Use centralized layout constants
                Size = SongSelectionUILayout.StatusPanel.Size, // Use centralized layout constants
                Font = uiFont?.SpriteFont,
                SmallFont = uiFont?.SpriteFont, // Use same font for now
                ManagedFont = uiFont,
                ManagedSmallFont = uiFont, // Use same font for now
                WhitePixel = _whitePixel
            };

            // Create DTXManiaNX-style preview image panel
            // Position at authentic DTXManiaNX coordinates (X:250, Y:34 with status panel)
            _previewImagePanel = new PreviewImagePanel
            {
                HasStatusPanel = true, // We have a status panel, so use right-side positioning
                WhitePixel = _whitePixel,
                ActiveSongRootPaths = Array.Empty<string>(),
                AssetLoader = _assetLoader,
                OnlineLibrary = _game.OnlineLibrary
            };

            // The Neon view sets the list's jacket size, so it is made before the list is filled.
            _neonView?.Release();
            _neonView = SongSelectionNeonLayout.UsesNeonLayout(CurrentTheme)
                ? NeonSongSelectView.TryCreate(_resourceManager, _game.GraphicsDevice, _game.GraphicsManager,
                    _songListDisplay, _previewImagePanel, _inputManager!.GetKeyMappingSnapshot(), Logger, _assetLoader)
                : null;
            _neonContentKey = default;

            // HPA-1165: corner tab icons load only when the song list header really
            // loaded; the stage instance is cached, so a control from a previous
            // activation is released before this skin's load replaces it.
            _cornerTabs?.Release();
            _cornerTabs = _neonView == null
                ? SongSelectionCornerTabs.TryLoad(_resourceManager, _songListDisplay.HasListHeader, Logger)
                : null;

            // Initialize graphics generator for status panel
            _statusPanel.InitializeGraphicsGenerator(_game.GraphicsDevice, _stageRenderTarget);

            // Initialize DTXManiaNX authentic graphics for status panel (Phase 3)
            _statusPanel.InitializeAuthenticGraphics(_resourceManager);

            // Status panel starts hidden and will be shown when a song is selected
            _statusPanel.Visible = false;

            // Optional themed face for the recent-plays rows; null keeps the shared UI font.
            var historyTheme = CurrentTheme;
            try
            {
                var historyFamily = ResolveHistoryFontFamily(historyTheme);
                if (historyFamily.Length > 0)
                    _historyFont = _resourceManager.LoadFont(historyFamily, ResolveHistoryFontSize(historyTheme));
            }
            catch (Exception)
            {
                _historyFont = null;
            }

            _playHistoryPanel = new PlayHistoryPanel
            {
                ManagedFont = _historyFont ?? uiFont,
                TextScale = ResolveHistoryTextScale(historyTheme)
            };
            _playHistoryPanel.Initialize(_resourceManager);

            // The selected config profile is the source of truth for every score-derived
            // song-select surface. Set it before CurrentList is populated and begins raising
            // selection events.
            SynchronizeActivePlaySpeed();

            // Initialize preview image panel
            try
            {
                _previewImagePanel.Initialize(_resourceManager);
                _previewImagePanel.Visible = true;
            }
            catch (Exception)
            {
            }

            // Wire up events
            _songListDisplay.SelectionChanged += OnSongSelectionChanged;
            _songListDisplay.SongActivated += OnSongActivated;
            _songListDisplay.DifficultyChanged += OnDifficultyChanged;

            // The NX components share one container. The Neon view hides it; hidden, it
            // still updates them, so list motion and jacket loading go on.
            var nxPanel = new UIPanel
            {
                Size = _mainPanel.Size,
                LayoutMode = PanelLayoutMode.Manual,
                Visible = _neonView == null
            };
            if (_neonView != null)
                _mainPanel.BackgroundColor = Color.Transparent;

            // The breadcrumb goes after the full-screen song-list display so its text is
            // not covered by the list's 70%-black background wash.
            nxPanel.AddChild(_titleLabel);
            nxPanel.AddChild(_songListDisplay);
            nxPanel.AddChild(_breadcrumbLabel);
            nxPanel.AddChild(_statusPanel);
            nxPanel.AddChild(_playHistoryPanel);
            nxPanel.AddChild(_previewImagePanel);
            nxPanel.AddChild(_playbackProfileLabel);
            _mainPanel.AddChild(nxPanel);

            // Search/filter modal (guarded: text input is unavailable in headless/test environments)
            try
            {
                var textInputSource = _game.GetTextInputSource();
                if (textInputSource != null)
                {
                    _textInputSource = textInputSource;
                    _searchFilterModal = new SongSearchFilterModal(_textInputSource);
                    // Inject graphics resources
                    _searchFilterModal.WhitePixel = _whitePixel;
                    _searchFilterModal.Font = _statusPanel?.Font;
                    _searchFilterModal.FilterApplied += OnFilterApplied;
                    _searchFilterModal.FilterReset += OnFilterReset;
                    _searchFilterModal.Cancelled += OnFilterCancelled;
                    _mainPanel.AddChild(_searchFilterModal);
                }
            }
            catch (Exception)
            {
                // Window unavailable in headless/test environments; modal will be skipped
            }

            // Clean up if modal construction left _textInputSource orphaned
            if (_searchFilterModal == null && _textInputSource != null)
            {
                _textInputSource.Dispose();
                _textInputSource = null;
            }

            _quickSettingsPopup = new QuickSettingsPopup
            {
                WhitePixel = _whitePixel,
                // Same face as the tab strip: the skin's display font (CX Neon: Orbitron),
                // else the shared UI font as NX does.
                Font = _tabFont?.SpriteFont ?? _statusPanel?.Font
            };
            _quickSettingsPopup.Initialize(_resourceManager);
            _quickSettingsPopup.Closed += OnQuickSettingsClosed;
            _mainPanel.AddChild(_quickSettingsPopup);

            _nxAuthorWindow = null;
            if (_neonView == null)
            {
                _nxAuthorWindow = new NxAuthorWindow(
                    _whitePixel, uiFont, _songTitleFont, _iconSheet, ownsIcons: false);
                _mainPanel.AddChild(_nxAuthorWindow);
            }

            // Add panel to UI manager
            _uiManager.AddRootContainer(_mainPanel);

            // Activate the main panel and all its children
            _mainPanel.Activate();
        }

        private void InitializeSongList()
        {
            try
            {
                var library = Library;

                // Check if the game-owned library is properly initialized
                if (!library.IsInitialized)
                {
                    // While no coherent snapshot is available, do not leave a BackBox from
                    // the previous activation visible over the empty placeholder list.
                    ClearNavigationForPendingLibrary();
                    RebuildFilteredView();
                    RefreshSongListForActiveTab();

                    // Apply the newest coherent snapshot on the update thread at the next
                    // drain (HPA-799), fetched when the callback runs so an old initializer
                    // read can never overwrite a newer library publication. No worker is
                    // needed: the fetch is a cheap in-memory read.
                    BackgroundWork?.Post(ApplyInitializedLibrarySnapshot);
                }
                else
                {
                    // Re-entry can retain an old navigation stack. Project the activation
                    // snapshot through the same path as a live publication so retained boxes
                    // are restored and removed boxes cannot expose stale children.
                    ReconcileLibrarySnapshot(library.GetLibrarySnapshot());
                    _libraryInitializationCompleted = true;
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Song library initialization failed; showing an empty song list");
                ApplyLibraryInitializationFailure();
            }
        }

        private void ClearNavigationForPendingLibrary()
        {
            _allSongsBrowse.RebuildLater(_allSongsBrowse.CapturePath());
            foreach (var tab in _builtTabs.Values)
                tab.Browse.RebuildLater(tab.Browse.CapturePath());
            ClearRemovedSelectionPresentation();
        }

        #endregion

        #region Song List Management

        /// <summary>
        /// The place in the active folder tab, or null on Recent and Bookmarks. Builds the
        /// folders of a built tab on first use and after a library or author change.
        /// </summary>
        private SongBrowseState? GetActiveBrowse() => _tabs.ActiveTab == SongSelectionTab.AllSongs
            ? _allSongsBrowse
            : _builtTabs.TryGetValue(_tabs.ActiveTab, out var tab) ? GetBrowse(tab) : null;

        private SongBrowseState GetBrowse(BuiltTab tab)
        {
            if (tab.Browse.NeedsRebuild && _intake.AppliedSnapshot is { } snapshot)
                tab.Browse.Rebuild(tab.BuildFolders(snapshot.RootSongs));
            return tab.Browse;
        }

        private SongAuthors Authors => _game.SongAuthorStore?.Current ?? SongAuthors.Empty;

        /// <summary>
        /// The chart author of a row's song, empty if it has none, or null for a row that is
        /// no song. Goes by the library's node, as the row may not know all of its files.
        /// </summary>
        private string? GetSongAuthor(SongListNode? row)
        {
            if (row?.Type != NodeType.Score)
                return null;

            // A Latest songs row that is not downloaded has no local files; its author is
            // the list's (SongAuthors falls back to it for a fileless row).
            if (SongGroupBuilder.IsOnlineListRow(row))
                return Authors.Of(row);

            return _intake.FindLibrarySong(row) is { } song ? Authors.Of(song) : "";
        }

        /// <summary>
        /// The Latest songs rows for the current matching, made when the tab first needs them.
        /// The list, the applied library and the authors invalidate them.
        /// </summary>
        private List<SongListNode> EnsureLatestRows()
        {
            if (_latestRows == null)
            {
                _latestRows = _onlineMatching != null
                    ? LatestSongsBuilder.BuildRows(_onlineMatching)
                    : new List<SongListNode>();
            }
            return _latestRows;
        }

        /// <summary>
        /// Discards the Latest songs rows so they are rebuilt from the next answer, keeping
        /// the first discarded set while none is pending: Latest's next listing uses it for
        /// the cursor rule, so a removed remembered song hands the cursor to its neighbour.
        /// </summary>
        private void DiscardLatestRows()
        {
            if (_latestRows is not { } oldRows)
                return;

            _pendingLatestCursorLists ??= new[] { new CursorListLevel { Rows = oldRows } };
            _latestRows = null;
        }

        private void InvalidateLatestRows()
        {
            if (_latestRows == null)
                return;

            DiscardLatestRows();
            if (_tabs.ActiveTab == SongSelectionTab.LatestSongs)
                _tabs.RequestAsyncTabListRefresh();
        }

        /// <summary>
        /// Takes over OnlineLibrary.Current when it changed, once the list rests and no
        /// overlay or stage change covers it (spec section 5). Matching runs at once and
        /// saves the list's authors when they changed; rows are made when the tab needs them.
        /// </summary>
        private void UpdateOnlineListTakeover(bool isListMoving)
        {
            var current = _onlineListProvider();
            if (ReferenceEquals(current, _onlineList))
                return;
            if (isListMoving || IsOverlayOpen
                || _game.StageManager?.IsTransitioning == true || StageManager?.IsTransitioning == true)
                return;

            _onlineList = current;
            _tabs.SetLatestSongsAvailable(current != null);
            if (current == null)
            {
                _onlineMatching = null;
                DiscardLatestRows();
                // The stored list authors stay as they are while the tab is hidden (spec §7).
                return;
            }

            _onlineMatching = LatestSongsBuilder.Match(
                current, _intake.AppliedSnapshot?.RootSongs ?? Array.Empty<SongListNode>());
            DiscardLatestRows();
            CursorListsBeforeRefresh? byAuthorStash = null;
            if (_tabs.ActiveTab == SongSelectionTab.ByAuthor)
            {
                byAuthorStash = CaptureCursorLists() is { } lists
                    ? new CursorListsBeforeRefresh(SongSelectionTab.ByAuthor, lists)
                    : null;
            }
            bool authorsChanged = SaveOnlineListAuthors(_onlineMatching);
            if (_tabs.ActiveTab == SongSelectionTab.LatestSongs)
            {
                _tabs.RequestAsyncTabListRefresh();
            }
            else if (authorsChanged && _tabs.ActiveTab == SongSelectionTab.ByAuthor)
            {
                _cursorListsBeforeRefresh = byAuthorStash;
                _tabs.RequestAsyncTabListRefresh();
            }
        }

        /// <summary>
        /// Rematches the taken-over list against a newly applied library and saves the list's
        /// authors when the matching's authors changed. Called inside reconciliation before
        /// the active tab is rebuilt, so rows and By author pick up the new answers.
        /// </summary>
        private void RematchOnlineList(SongLibrarySnapshot snapshot)
        {
            if (_onlineList == null)
            {
                _onlineMatching = null;
                DiscardLatestRows();
                return;
            }

            _onlineMatching = LatestSongsBuilder.Match(_onlineList, snapshot.RootSongs);
            DiscardLatestRows();
            SaveOnlineListAuthors(_onlineMatching);
        }

        /// <summary>
        /// Saves the list's authors on the update thread only when they differ, and marks
        /// By author for a rebuild on its next use. Returns true when they changed.
        /// </summary>
        private bool SaveOnlineListAuthors(LatestSongsMatching? matching)
        {
            var store = _game.SongAuthorStore;
            // Before any library snapshot is applied there are no local files to name; the
            // matching after the library arrives saves the list's authors then.
            if (store == null || matching == null || _intake.AppliedSnapshot == null)
                return false;

            var before = store.Current;
            if (!store.TryReplaceOnlineAuthors(matching.OnlineAuthors)
                || before.HasSameOnline(store.Current))
            {
                return false;
            }

            var byAuthor = _builtTabs[SongSelectionTab.ByAuthor];
            var browse = byAuthor.Browse;
            bool activeByAuthor = _tabs.ActiveTab == SongSelectionTab.ByAuthor;
            if (!activeByAuthor && !browse.NeedsRebuild && browse.CurrentList != null)
                _pendingByAuthorCursorLists = BrowseCursorLists(browse);
            browse.RebuildLater(browse.CapturePath());
            return true;
        }

        /// <summary>
        /// What the Neon view shows as a row's author: a folder on disk only has the one set on
        /// itself, so that the player sees where a setting was made.
        /// </summary>
        private string? GetShownAuthor(SongListNode? row) => row is { Type: NodeType.Box, DirectoryPath: { } folder }
            ? Authors.OwnOfFolder(folder)
            : GetSongAuthor(row);

        /// <summary>The Search &amp; Filter result while it is on screen; it belongs to All Songs only.</summary>
        private IReadOnlyList<FilteredSongResult>? VisibleFilteredView =>
            _tabs.ActiveTab == SongSelectionTab.AllSongs ? _filteredView : null;

        /// <summary>
        /// Shows the current folder's rows with the given node selected, or the first row
        /// when it is not among them.
        /// </summary>
        private void PopulateSongList(SongListNode? selected = null)
        {
            _songListDisplay.ShowEmptyListMessage = true;
            var displayList = new List<SongListNode>();
            var browse = GetActiveBrowse();
            _openFolder = browse?.OpenFolder;

            if (browse?.CurrentList is not { Count: > 0 } nodes)
            {
                _songListDisplay.CurrentList = displayList;
                return;
            }

            // Add back navigation if we're in a subfolder
            if (browse.IsInFolder)
            {
                displayList.Add(new SongListNode { Type = NodeType.BackBox, Title = ".." });
            }

            // Add all songs and folders
            displayList.AddRange(nodes);
            displayList.Add(selected?.Type == NodeType.Random ? selected : SongListNode.CreateRandomNode());
            ShowRows(displayList, selected);
        }

        /// <summary>
        /// Initializer terminal applied on the update thread: fetches the newest coherent
        /// library snapshot HERE (never a copy taken on the worker) and reconciles it unless a
        /// newer publication has already been applied, so an old initializer can never
        /// overwrite restored navigation, a newer publication, or a newer manager snapshot.
        /// </summary>
        private void ApplyInitializedLibrarySnapshot()
        {
            try
            {
                // Signal 0 = initializer poll: accepts the first snapshot even at version
                // zero; once a snapshot is installed only a strictly newer one is accepted,
                // so an old initializer read can never overwrite a newer publication.
                var snapshot = _intake.TryGetNewer(0);
                if (snapshot != null)
                {
                    // Even the initializer may replace a hierarchy that was already being
                    // displayed. Reconcile instead of raw-applying so a retained box path
                    // and selection are restored against this exact snapshot, while a
                    // removed path is cleared before projection.
                    ReconcileLibrarySnapshot(snapshot);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Applying the song library initialization result failed");
                ApplyLibraryInitializationFailure();
                return;
            }

            _libraryInitializationCompleted = true;
            if (_searchFilterModal != null && _searchFilterModal.IsOpen)
                _searchFilterModal.IsLibraryReady = true;
        }

        /// <summary>
        /// Initializer failure fallback applied on the update thread: with no snapshot applied
        /// yet it shows an empty placeholder list, and it always unblocks an open search modal.
        /// </summary>
        private void ApplyLibraryInitializationFailure()
        {
            if (_intake.AppliedSnapshot == null)
            {
                RestorePendingLibraryProjection(GetStableSelectionIdentity(
                    _selectedSong ?? _songListDisplay?.SelectedSong));
            }

            _libraryInitializationCompleted = true;
            if (_searchFilterModal != null && _searchFilterModal.IsOpen)
                _searchFilterModal.IsLibraryReady = true;
        }

        /// <summary>
        /// The no-library placeholder shared by the initializer failure fallback and the
        /// no-prior-snapshot rollback: clears browse state and — so a failed snapshot's
        /// rows can never resurface through a stale filtered view or preview root — also
        /// the active filter view and the preview root paths (HPA-802).
        /// </summary>
        private void ShowPendingLibraryPlaceholder()
        {
            ClearPendingLibraryState();
            PopulateSongList();
        }

        private void ClearPendingLibraryState()
        {
            ClearNavigationForPendingLibrary();
            _filteredView = null;
            _showEmptyFilterMessage = false;
            if (_previewImagePanel != null)
                _previewImagePanel.ActiveSongRootPaths = Array.Empty<string>();
        }

        /// <summary>
        /// Projects the no-library state for the active tab. All Songs keeps the empty
        /// placeholder list; the other tabs never receive that placeholder because
        /// assigning it can fault selection callbacks before their intact rows are
        /// projected. The rows are restored first and the pre-failure selection is then
        /// re-applied as a separate contained step, so restore faults never mask the
        /// original reconciliation failure.
        /// </summary>
        private void RestorePendingLibraryProjection(string? previousSelectionIdentity)
        {
            if (_tabs.ActiveTab == SongSelectionTab.AllSongs)
            {
                ShowPendingLibraryPlaceholder();
                UpdateBreadcrumb();
                return;
            }

            ClearPendingLibraryState();
            var restoredSelection = FindVisibleSongByIdentity(previousSelectionIdentity);
            if (restoredSelection != null)
                _selectedSong = restoredSelection;

            if (_songListDisplay == null)
                return;

            try
            {
                RefreshSongListForActiveTab();
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Restoring the song list projection failed");
            }

            try
            {
                if (restoredSelection != null)
                {
                    RestoreSelectedSong(restoredSelection);
                    // The fallback cleared the whole selection presentation before
                    // projecting. When the restored row was already the display's
                    // selection the refresh above raises no selection event, so drive
                    // the stage's normal presentation path explicitly: status and
                    // play-history panels, preview image and preview sound.
                    OnSongSelectionChanged(
                        _songListDisplay,
                        new SongSelectionChangedEventArgs(
                            restoredSelection,
                            _currentDifficulty,
                            isScrollComplete: true));
                }
                else
                {
                    _selectedSong = _songListDisplay.SelectedSong;
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Restoring the selected song failed");
            }
        }

        /// <summary>
        /// Applies one coalesced publication signal on the update thread. The newest coherent
        /// snapshot is fetched HERE; the acknowledgment tracks the newer of the signal and the
        /// fetched snapshot so an older fetch can never reapply over a newer publication.
        /// </summary>
        private void ApplyPendingLibraryPublication(long publishedVersion) =>
            ApplyPendingLibraryPublicationCore(publishedVersion, queueRetryOnFailure: true);

        private void ApplyPendingLibraryPublicationRetry(long publishedVersion) =>
            ApplyPendingLibraryPublicationCore(publishedVersion, queueRetryOnFailure: false);

        private void ApplyPendingLibraryPublicationCore(long publishedVersion, bool queueRetryOnFailure)
        {
            var snapshot = _intake.TryGetNewer(publishedVersion);
            if (snapshot == null)
                return;

            try
            {
                ReconcileLibrarySnapshot(snapshot);
            }
            catch
            {
                if (queueRetryOnFailure)
                    BackgroundWork?.Post(() => ApplyPendingLibraryPublicationRetry(publishedVersion));
                throw;
            }

            _intake.Commit(publishedVersion);
        }

        private void ReconcileLibrarySnapshot(SongLibrarySnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);

            // Captured BEFORE the attempt: a failed attempt may already have truncated
            // the navigation stack or cleared the selection, so a restore must re-drive
            // the reconciliation from the pre-attempt browse state, not from whatever
            // the failed attempt left behind (HPA-802).
            var priorSnapshot = _intake.AppliedSnapshot;
            var navigationPaths = new NavigationPaths(
                _allSongsBrowse.CapturePath(),
                _builtTabs.ToDictionary(tab => tab.Key, tab => tab.Value.Browse.CapturePath()));
            // The active tab's rows before the refresh, for the cursor's neighbour rule
            // (spec section 4): the open folder's list and every list outside it.
            _cursorListsBeforeRefresh = CaptureCursorLists() is { } lists
                ? new CursorListsBeforeRefresh(_tabs.ActiveTab, lists)
                : null;
            // Like RememberRow, the row a moving list is going to, not the one it is passing.
            bool isListMoving = _songListDisplay?.IsScrolling == true && _listedTab == _tabs.ActiveTab;
            var previousSelection = isListMoving
                ? _songListDisplay!.DestinationSong
                : _selectedSong ?? _songListDisplay?.SelectedSong;
            var previousSelectionIdentity = GetStableSelectionIdentity(previousSelection);
            try
            {
                ReconcileLibrarySnapshotCore(snapshot, navigationPaths, previousSelectionIdentity);
                _libraryPublicationReconcileFailed = false;
                // A delete restriction is dead once the required newer hierarchy is
                // shown. A failed reconciliation prunes nothing.
                PruneResolvedDeleteLimits();
            }
            catch (Exception reconciliationFailure)
            {
                _libraryPublicationReconcileFailed = true;
                // A failed reconciliation must not leave the failed snapshot installed:
                // restore the last valid snapshot — or, when none was ever applied, the
                // pending-library placeholder — so readiness falls back and the one
                // immediate retry starts from intact state (HPA-802). The triggering exception
                // is never masked.
                try
                {
                    _intake.Rollback(priorSnapshot);
                    if (priorSnapshot != null)
                    {
                        // Re-drive the same linear reconciliation against the last
                        // valid snapshot using the PRE-ATTEMPT navigation/selection.
                        // Selection notifications raised during this restore are
                        // contained per step (isFailureRestore), so a persistently
                        // faulting subscriber cannot abort the rollback midway and
                        // leave the stage on the list's row zero; any other fault is
                        // logged and the original exception below is still the one
                        // that propagates.
                        ReconcileLibrarySnapshotCore(priorSnapshot, navigationPaths, previousSelectionIdentity, isFailureRestore: true);
                    }
                    else
                    {
                        RestorePendingLibraryProjection(previousSelectionIdentity);
                    }
                }
                catch (Exception restoreFailure)
                {
                    Logger.LogWarning(restoreFailure, "Restoring the previous song library projection failed");
                }

                throw;
            }
        }

        /// <summary>The open folders of each folder tab.</summary>
        private readonly record struct NavigationPaths(
            IReadOnlyList<string> AllSongs,
            IReadOnlyDictionary<SongSelectionTab, IReadOnlyList<string>> BuiltTabs);

        /// <summary>
        /// The linear reconciliation body shared by the initializer, publication
        /// handler and failure restore: install the snapshot, project it into the
        /// stage UI, and only then acknowledge its version. The stable navigation and
        /// selection to restore are captured by the caller so an attempt and its
        /// failure restore always work from the same pre-attempt browse state.
        /// In a failure restore the selection-raising projection steps are contained
        /// individually, so the restored row, breadcrumb and status still complete
        /// when a subscriber faults on every selection notification; the primary
        /// attempt keeps propagating so a faulting reconcile is never acknowledged.
        /// </summary>
        private void ReconcileLibrarySnapshotCore(
            SongLibrarySnapshot snapshot,
            NavigationPaths navigationPaths,
            string? previousSelectionIdentity,
            bool isFailureRestore = false)
        {
            int tabListRefreshVersion = _tabs.BeginTabListRefreshConsumption();

            // Apply roots and root paths from this single snapshot before rebuilding any
            // projection. Navigation rebuild then selects child lists owned by that same tree.
            _intake.Install(snapshot);
            RematchOnlineList(snapshot);
            if (_previewImagePanel != null)
                _previewImagePanel.ActiveSongRootPaths = snapshot.ActiveRoots;
            _allSongsBrowse.RestorePath(navigationPaths.AllSongs, snapshot.RootSongs.ToList());
            foreach (var (tab, path) in navigationPaths.BuiltTabs)
                _builtTabs[tab].Browse.RebuildLater(path);
            RebuildFilteredViewForSnapshot(snapshot);

            var restoredSelection = FindVisibleSongByIdentity(previousSelectionIdentity);
            if (previousSelectionIdentity != null && restoredSelection == null)
            {
                ClearRemovedSelectionPresentation();
            }
            else if (restoredSelection != null)
            {
                // Set the logical selection BEFORE the display refresh: the refresh runs
                // selection callbacks that may throw, and a restored selection must
                // survive that fault. RestoreSelectedSong still syncs the display row.
                _selectedSong = restoredSelection;
            }

            if (_songListDisplay != null)
            {
                void SyncRestoredSelection()
                {
                    if (restoredSelection != null)
                        RestoreSelectedSong(restoredSelection);
                    else
                        _selectedSong = _songListDisplay.SelectedSong;
                }

                if (isFailureRestore)
                {
                    // Each selection-raising step is contained separately: the list
                    // refresh fires the row-zero ('..') notification BEFORE the final
                    // row can be re-selected, and a persistently faulting subscriber
                    // must not leave the stage and display stranded there (HPA-802).
                    try
                    {
                        RefreshSongListForActiveTab();
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWarning(ex, "Restoring the song list projection failed");
                    }

                    try
                    {
                        SyncRestoredSelection();
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWarning(ex, "Restoring the selected song failed");
                    }
                }
                else
                {
                    RefreshSongListForActiveTab();
                    SyncRestoredSelection();
                }
            }

            UpdateBreadcrumb();
            UpdateStatusPanelFolderHint();
            _tabs.CompleteTabListRefreshConsumption(tabListRefreshVersion);
            _intake.Commit(snapshot.Version);
        }

        private PreparedChartResolution? ResolvePreparedChart(string requestedChartPath)
        {
            var snapshot = _intake.AppliedSnapshot;
            if (string.IsNullOrWhiteSpace(requestedChartPath)
                || !Path.IsPathFullyQualified(requestedChartPath)
                || snapshot == null
                || !SongPathIdentity.TryNormalize(requestedChartPath, out var normalizedRequestedPath))
            {
                return null;
            }

            var normalizedActiveRoots = new List<string>();
            foreach (var activeRoot in snapshot.ActiveRoots)
            {
                if (SongPathIdentity.TryNormalize(activeRoot, out var normalizedRoot))
                    normalizedActiveRoots.Add(normalizedRoot);
            }

            if (!normalizedActiveRoots.Any(root =>
                    SongPathIdentity.IsUnderNormalizedRoot(normalizedRequestedPath, root)))
            {
                return null;
            }

            var matches = new List<(SongListNode Node, SongChart Chart, IReadOnlyList<string> AncestorBoxPaths)>();
            VisitPreparedChartNodes(
                snapshot.RootSongs,
                Array.Empty<string>(),
                normalizedRequestedPath,
                matches);

            if (matches.Count != 1)
                return null;

            var match = matches[0];
            if (!TryResolvePreparedDifficulty(
                    match.Node,
                    match.Chart,
                    normalizedRequestedPath,
                    out var difficultyIndex))
            {
                return null;
            }

            return new PreparedChartResolution(
                match.Node,
                match.Chart,
                difficultyIndex,
                match.AncestorBoxPaths);
        }

        private static void VisitPreparedChartNodes(
            IEnumerable<SongListNode> nodes,
            IReadOnlyList<string> ancestorBoxPaths,
            string normalizedRequestedPath,
            List<(SongListNode Node, SongChart Chart, IReadOnlyList<string> AncestorBoxPaths)> matches)
        {
            foreach (var node in nodes ?? Enumerable.Empty<SongListNode>())
            {
                if (node == null)
                    continue;

                if (node.Type == NodeType.Score)
                {
                    foreach (var chart in EnumerateNodeCharts(node))
                    {
                        if (!SongPathIdentity.TryNormalize(chart.FilePath, out var normalizedChartPath)
                            || !StringComparer.Ordinal.Equals(normalizedChartPath, normalizedRequestedPath))
                        {
                            continue;
                        }

                        matches.Add((node, chart, ancestorBoxPaths));
                    }
                }

                if (node.Type != NodeType.Box || node.Children == null)
                    continue;

                var boxPath = SongBrowseState.GetFolderKey(node);
                if (boxPath == null)
                    continue;

                VisitPreparedChartNodes(
                    node.Children,
                    ancestorBoxPaths.Concat(new[] { boxPath }).ToArray(),
                    normalizedRequestedPath,
                    matches);
            }
        }

        private static IEnumerable<SongChart> EnumerateNodeCharts(SongListNode node)
        {
            var seen = new HashSet<SongChart>();
            if (node.DatabaseChart != null && seen.Add(node.DatabaseChart))
                yield return node.DatabaseChart;

            // Prefer the filtered chart set the node's slots were built from:
            // DatabaseSong.Charts still carries rows whose files were dropped
            // as missing, so it could match a chart that cannot be played.
            var nodeCharts = node.ExistingCharts
                ?? (IEnumerable<SongChart>?)node.DatabaseSong?.Charts;
            foreach (var chart in nodeCharts ?? Enumerable.Empty<SongChart>())
            {
                if (chart != null && seen.Add(chart))
                    yield return chart;
            }
        }

        private static bool TryResolvePreparedDifficulty(
            SongListNode node,
            SongChart chart,
            string normalizedChartPath,
            out int difficultyIndex)
        {
            difficultyIndex = -1;
            var scores = node.Scores ?? Array.Empty<SongScore?>();
            var matchingChartIdSlots = new List<(SongScore score, int index)>();
            if (chart.Id != 0)
            {
                for (int index = 0; index < scores.Length; index++)
                {
                    var score = scores[index];
                    if (score != null && score.ChartId != 0 && score.ChartId == chart.Id)
                        matchingChartIdSlots.Add((score, index));
                }
            }

            if (matchingChartIdSlots.Count == 1)
            {
                difficultyIndex = matchingChartIdSlots[0].index;
                return true;
            }

            if (matchingChartIdSlots.Count > 1)
            {
                var drumSlots = matchingChartIdSlots
                    .Where(value => value.score.Instrument == EInstrumentPart.DRUMS)
                    .ToList();
                if (drumSlots.Count == 1)
                {
                    difficultyIndex = drumSlots[0].index;
                    return true;
                }
            }

            var exactFallbackSlots = scores
                .Select((score, index) => (score, index))
                .Where(value => value.score != null)
                .Where(value =>
                {
                    var fallbackChart = node.GetCurrentDifficultyChart(value.index);
                    return fallbackChart != null
                        && SongPathIdentity.TryNormalize(fallbackChart.FilePath, out var fallbackPath)
                        && StringComparer.Ordinal.Equals(fallbackPath, normalizedChartPath);
                })
                .Select(value => value.index)
                .ToList();

            if (exactFallbackSlots.Count == 1)
            {
                difficultyIndex = exactFallbackSlots[0];
                return true;
            }

            return false;
        }

        private bool ProjectPreparedChartSelection(PreparedChartResolution resolution)
        {
            var snapshot = _intake.AppliedSnapshot;
            if (resolution == null || snapshot == null || _songListDisplay == null)
                return false;

            var previousTab = _tabs.ActiveTab;
            var previousFilterCriteria = _filterCriteria;
            var previousFilteredView = _filteredView;
            var previousShowEmptyFilterMessage = _showEmptyFilterMessage;
            var previousBrowse = _allSongsBrowse;

            _isProjectingPreparedSelection = true;
            try
            {
                _tabs.SetActiveTabQuiet(SongSelectionTab.AllSongs);
                _filterCriteria = SongFilterCriteria.Default;
                _filteredView = null;
                _showEmptyFilterMessage = false;

                _allSongsBrowse = new SongBrowseState();
                _allSongsBrowse.RestorePath(resolution.AncestorBoxPaths, snapshot.RootSongs.ToList());
                RefreshSongListForActiveTab();

                var targetIndex = _songListDisplay.CurrentList.FindIndex(node =>
                    ReferenceEquals(node, resolution.Node));
                if (targetIndex < 0)
                {
                    RestoreBrowseState(
                        previousTab,
                        previousFilterCriteria,
                        previousFilteredView,
                        previousShowEmptyFilterMessage,
                        previousBrowse);
                    return false;
                }

                _songListDisplay.SetSelection(targetIndex, resolution.DifficultyIndex);
                UpdateBreadcrumb();
                UpdateStatusPanelFolderHint();
                return true;
            }
            finally
            {
                _isProjectingPreparedSelection = false;
            }
        }

        private void RestoreBrowseState(
            SongSelectionTab tab,
            SongFilterCriteria filterCriteria,
            System.Collections.Generic.IReadOnlyList<FilteredSongResult>? filteredView,
            bool showEmptyFilterMessage,
            SongBrowseState allSongsBrowse)
        {
            _tabs.SetActiveTabQuiet(tab);
            _filterCriteria = filterCriteria;
            _filteredView = filteredView;
            _showEmptyFilterMessage = showEmptyFilterMessage;
            _allSongsBrowse = allSongsBrowse;

            RefreshSongListForActiveTab();
        }

        internal (bool Success, string? Error) PrepareVideoChart(string chartPath)
        {
            // Stable exits only: when the body throws, its exception must surface
            // unmasked; every normal return is a stable boundary.
            var result = PrepareVideoChartCore(chartPath);
            RepairPreparedSelectionStatePairing();
            return result;
        }

        private (bool Success, string? Error) PrepareVideoChartCore(string chartPath)
        {
            if (string.IsNullOrWhiteSpace(chartPath))
                return PreparedFailure("A chart path is required.");

            var resolution = ResolvePreparedChart(chartPath);
            if (resolution == null)
                return PreparedFailure("The requested chart is not available in the active song library.");

            // A song whose delete is owed an update look — or that an unresolved failed
            // refresh restricts — cannot be prepared either (spec section 3: the same
            // limits as starting it).
            if (BlocksDeletedSong(resolution.Node))
                return PreparedFailure("That song is being deleted.");

            if (!TryGetChartPreviewPath(resolution.Chart, out var previewPath))
                return PreparedFailure("The requested chart does not declare a preview file.");

            if (!File.Exists(previewPath))
                return PreparedFailure("The requested chart preview file was not found.");

            // Tear down any existing prepared state and the ordinary interactive preview only
            // after all validation succeeds, so a rejected request preserves the current
            // prepared selection and loaded preview.
            ClearPreparedPreviewStateIfOwned();
            _previewController.Stop();

            // Project through the normal Song Select hierarchy before publishing prepared
            // state. The projection itself suppresses the intermediate selection events so
            // they cannot stop or replace this exact-chart preview.
            if (!ProjectPreparedChartSelection(resolution))
            {
                ResumeOrdinaryPreviewAfterPrepareFailure(resolution.Node);
                return PreparedFailure("The requested chart could not be selected.");
            }

            // LoadStopped keeps the loaded preview silent: prepared playback remains
            // stopped until StartPreparedPreview is called, and only a successful
            // stopped load publishes the preparation below.
            //
            // The identity record is built BEFORE the controller is armed: if it
            // throws, no Prepared state exists yet, so the pairing invariant still
            // holds and cannot mask the original exception.
            var preparedSelection = new PreparedChartSelection(
                resolution.Node,
                resolution.Chart,
                resolution.DifficultyIndex,
                BuildPreparedChartTelemetryIdentity(resolution.Chart));

            if (!_previewController.LoadStopped(previewPath))
            {
                ResumeOrdinaryPreviewAfterPrepareFailure(resolution.Node);
                return PreparedFailure("The requested chart preview could not be loaded.");
            }

            _preparedChartSelection = preparedSelection;
            return PreparedSuccess();
        }

        internal (bool Success, string? Error) StartPreparedPreview()
        {
            var result = _preparedChartSelection != null && _previewController.HasLoadedSound
                ? StartPreparedPreviewCore()
                : PreparedFailure("No prepared chart preview is available.");

            RepairPreparedSelectionStatePairing();
            return result;
        }

        private (bool Success, string? Error) StartPreparedPreviewCore()
        {
            // The same delete limits as starting the song (spec section 3): a prepared
            // preview of a restricted song does not start either.
            if (BlocksDeletedSong(_preparedChartSelection!.Node))
                return PreparedFailure("That song is being deleted.");

            return _previewController.StartPrepared();
        }

        internal (bool Success, string? Error) CancelPreparedChart()
        {
            ClearPreparedPreviewStateIfOwned();

            RepairPreparedSelectionStatePairing();
            return PreparedSuccess();
        }

        internal (bool Success, string? Error) ActivatePreparedChart()
        {
            var result = ActivatePreparedChartCore();

            RepairPreparedSelectionStatePairing();
            return result;
        }

        private (bool Success, string? Error) ActivatePreparedChartCore()
        {
            var prepared = _preparedChartSelection;
            if (prepared == null)
                return PreparedFailure("No prepared chart is available.");

            var selectedSong = _selectedSong ?? _songListDisplay?.SelectedSong;
            if (!ReferenceEquals(selectedSong, prepared.Node)
                || _currentDifficulty != prepared.DifficultyIndex)
            {
                return PreparedFailure("The prepared chart is no longer selected.");
            }

            if (!CanStartSongSelection(prepared.Node, out var eligibilityError))
                return PreparedFailure(eligibilityError);

            // Eligibility is checked before cleanup so a debounce-blocked activation can be
            // retried without losing the stopped/playing prepared preview.
            ClearPreparedPreviewState();
            StartSongSelection(prepared.Node);
            return PreparedSuccess();
        }

        private static (bool Success, string? Error) PreparedSuccess() => (true, null);

        private static (bool Success, string? Error) PreparedFailure(string? error) =>
            (false, error);

        private void ClearPreparedPreviewState()
        {
            // One synchronous stage operation: the controller's playback reset and
            // the stage record clear together, so a non-null record is never paired
            // with a stale prepared state (HPA-802).
            _previewController.Stop();
            _preparedChartSelection = null;
            RepairPreparedSelectionStatePairing();
        }

        // HPA-802 review: two-way invariant between the stage-owned prepared record
        // and the controller's playback state — a record exists exactly when the
        // controller state is not None (an unexpected stop keeps the pair as
        // record + Failed, explicit cleanup keeps null + None). Checked at stable
        // stage operation boundaries; a mismatch is logged and both sides are cleared
        // instead of crashing every frame from OnUpdate.
        private void RepairPreparedSelectionStatePairing()
        {
            bool hasRecord = _preparedChartSelection != null;
            bool hasPlaybackState = _previewController.PreparedState != SongSelectionPreviewState.None;
            if (hasRecord == hasPlaybackState)
                return;

            Logger.LogWarning(
                "Prepared chart identity and preview playback state are inconsistent: " +
                "record={RecordState}, playback={PlaybackState}; clearing the prepared preview state",
                hasRecord ? "set" : "null",
                _previewController.PreparedState);
            _preparedChartSelection = null;
            _previewController.Stop();
        }

        private void ClearPreparedPreviewStateIfOwned()
        {
            if (_preparedChartSelection == null)
                return;

            ClearPreparedPreviewState();
        }

        private void ResumeOrdinaryPreviewAfterPrepareFailure(SongListNode fallbackNode)
        {
            var selectedNode = _selectedSong ?? _songListDisplay?.SelectedSong ?? fallbackNode;
            if (selectedNode?.Type == NodeType.Score)
                LoadPreviewSound(selectedNode);
        }

        private static bool TryGetChartPreviewPath(SongChart chart, out string? previewPath)
        {
            previewPath = null;
            if (chart == null
                || string.IsNullOrWhiteSpace(chart.FilePath)
                || string.IsNullOrWhiteSpace(chart.PreviewFile))
            {
                return false;
            }

            try
            {
                var chartDirectory = Path.GetDirectoryName(chart.FilePath);
                if (string.IsNullOrWhiteSpace(chartDirectory))
                    return false;

                previewPath = Path.GetFullPath(Path.Combine(chartDirectory, chart.PreviewFile));
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                previewPath = null;
                return false;
            }
        }

        private string BuildPreparedChartTelemetryIdentity(SongChart chart)
        {
            var snapshot = _intake.AppliedSnapshot;
            if (chart.Id != 0)
                return $"chart:{chart.Id}";

            if (!SongPathIdentity.TryNormalize(chart.FilePath, out var normalizedChartPath)
                || snapshot == null)
            {
                return "";
            }

            foreach (var activeRoot in snapshot.ActiveRoots)
            {
                if (!SongPathIdentity.TryNormalize(activeRoot, out var normalizedRoot)
                    || !SongPathIdentity.IsUnderNormalizedRoot(normalizedChartPath, normalizedRoot))
                {
                    continue;
                }

                var relativePath = Path.GetRelativePath(normalizedRoot, normalizedChartPath);
                return relativePath.Replace(Path.DirectorySeparatorChar, '/');
            }

            return "";
        }

        private SongListNode? FindVisibleSongByIdentity(string? identity)
        {
            if (string.IsNullOrEmpty(identity))
                return null;

            IEnumerable<SongListNode> candidates;
            if (_tabs.ActiveTab == SongSelectionTab.RecentPlays)
            {
                candidates = _intake.Filter(_tabs.RecentPlayNodes);
            }
            else if (_tabs.ActiveTab == SongSelectionTab.Bookmarks)
            {
                candidates = _intake.Filter(_tabs.BookmarkNodes);
            }
            else if (_tabs.ActiveTab == SongSelectionTab.LatestSongs)
            {
                candidates = EnsureLatestRows();
            }
            else if (VisibleFilteredView is { } filteredView)
            {
                candidates = filteredView.Select(result => result.Node);
            }
            else
            {
                // Same runtime as before: a null list keeps the lookup's LINQ
                // ArgumentNullException for a random-select attempted before initialization.
                candidates = GetActiveBrowse()!.CurrentList!;
            }

            return candidates.FirstOrDefault(node =>
                StringComparer.Ordinal.Equals(GetStableSelectionIdentity(node), identity));
        }

        private void RestoreSelectedSong(SongListNode restoredSelection)
        {
            if (_songListDisplay == null)
                return;

            for (int index = 0; index < _songListDisplay.CurrentList.Count; index++)
            {
                if (!ReferenceEquals(_songListDisplay.CurrentList[index], restoredSelection))
                    continue;

                _songListDisplay.SelectedIndex = index;
                _selectedSong = restoredSelection;
                return;
            }
        }

        private void ClearRemovedSelectionPresentation()
        {
            _selectedSong = null;
            // HPA-802: removal routes through the prepared cleanup path so the
            // identity is cleared together with playback, even without a record
            // (the ordinary preview must still stop).
            ClearPreparedPreviewState();
            _previewImagePanel?.ClearSelectedSong();
            if (_statusPanel != null)
            {
                _statusPanel.Visible = false;
                _statusPanel.UpdateSongInfo(null, _currentDifficulty);
            }
            _playHistoryPanel?.UpdateSongInfo(null, _currentDifficulty);
        }

        // One identity (spec section 4): the pure cursor rule owns it, so the two can
        // never drift.
        private static string? GetStableSelectionIdentity(SongListNode? node) =>
            SongSelectionCursorRule.StableIdentity(node);

        #endregion

        #region Event Handlers

        private void OnSongSelectionChanged(object? sender, SongSelectionChangedEventArgs e)
        {
            int playSpeedPercent = SynchronizeActivePlaySpeed();
            SongGroupBuilder.RenewScores(e.SelectedSong);
            var preparedSelection = _preparedChartSelection;
            var leavingPreparedRow = preparedSelection != null
                && !ReferenceEquals(preparedSelection.Node, e.SelectedSong);
            _selectedSong = e.SelectedSong;
            _currentDifficulty = e.CurrentDifficulty;

            // Prepared projection raises the normal selection event while the row is
            // being rebuilt. Keep presentation updates, but suppress preview teardown
            // and automatic loading until the entire projection has completed.
            var clearedPreparedPreview = false;
            if (!_isProjectingPreparedSelection && leavingPreparedRow)
            {
                ClearPreparedPreviewState();
                clearedPreparedPreview = true;
            }

            if (!_isProjectingPreparedSelection
                && !clearedPreparedPreview
                && (preparedSelection == null || leavingPreparedRow))
                _previewController.Stop();

            // The preview image and sound load only once the cursor rests
            // (HPA-1224), so they follow every row the list passes.
            _previewImagePanel?.UpdateSelectedSong(e.SelectedSong);

            // The prepared projection owns its preview resource and must not be
            // replaced by the normal primary-chart preview path.
            if (e.SelectedSong?.Type == NodeType.Score
                && !_isProjectingPreparedSelection
                && (preparedSelection == null || leavingPreparedRow))
                LoadPreviewSound(e.SelectedSong);

            UpdateBreadcrumb();

            // Like NX, the status and history panels and the folder hint change once
            // the scroll completes, not as each row passes the centre (HPA-1222).
            if (e.IsScrollComplete)
            {
                if (_statusPanel != null)
                    _statusPanel.Visible = e.SelectedSong?.Type == NodeType.Score;
                _statusPanel?.UpdateSongInfo(
                    e.SelectedSong,
                    e.CurrentDifficulty,
                    playSpeedPercent);
                _playHistoryPanel?.UpdateSongInfo(
                    e.SelectedSong,
                    e.CurrentDifficulty,
                    playSpeedPercent);
                UpdateStatusPanelFolderHint();
            }

            // Every exit of this handler is a stable boundary.
            RepairPreparedSelectionStatePairing();
        }

        private void OnSongActivated(object? sender, SongActivatedEventArgs e)
        {
            if (e.Song != null)
            {
                HandleSongActivation(e.Song);
            }
        }

        private void OnDifficultyChanged(object? sender, DifficultyChangedEventArgs e)
        {
            _currentDifficulty = e.NewDifficulty;
            int playSpeedPercent = SynchronizeActivePlaySpeed();

            ClearPreparedSelectionIfDifficultyLeftIt(e.Song, e.NewDifficulty);

            // Update status panel
            _statusPanel.UpdateSongInfo(e.Song, e.NewDifficulty, playSpeedPercent);
            _playHistoryPanel?.UpdateSongInfo(e.Song, e.NewDifficulty, playSpeedPercent);
            RepairPreparedSelectionStatePairing();
        }

        // HPA-802 review: shared cleanup for every difficulty-change entry point —
        // leaving the prepared difficulty clears the prepared identity and playback
        // together and restores the ordinary delayed preview (never during projection).
        private void ClearPreparedSelectionIfDifficultyLeftIt(SongListNode? song, int newDifficulty)
        {
            var preparedSelection = _preparedChartSelection;
            var leavingPreparedDifficulty = preparedSelection != null
                && (!ReferenceEquals(preparedSelection.Node, song)
                    || preparedSelection.DifficultyIndex != newDifficulty);
            if (_isProjectingPreparedSelection || !leavingPreparedDifficulty)
                return;

            ClearPreparedPreviewState();
            if (song?.Type == NodeType.Score)
                LoadPreviewSound(song);
        }

        /// <summary>Starts the song, or opens or leaves the folder. True when a folder opened or closed.</summary>
        private bool HandleSongActivation(SongListNode node)
        {
            switch (node.Type)
            {
                case NodeType.BackBox:
                    return NavigateBack();

                case NodeType.Box:
                    return NavigateIntoBox(node);

                case NodeType.Score:
                    SelectSong(node);
                    return false;

                case NodeType.Random:
                    SelectRandomSong();
                    return false;

                default:
                    return false;
            }
        }

        private bool NavigateIntoBox(SongListNode boxNode)
        {
            if (boxNode.Children is not { Count: > 0 } || GetActiveBrowse() is not { } browse)
                return false;

            browse.Open(boxNode);
            PopulateSongList();
            return true;
        }

        private bool NavigateBack()
        {
            if (GetActiveBrowse() is not { IsInFolder: true } browse)
                return false;

            PopulateSongList(selected: browse.Leave());
            return true;
        }

        private void SelectSong(SongListNode songNode)
        {
            if (!CanStartSongSelection(songNode, out _))
                return;

            StartSongSelection(songNode);
        }

        private bool CanStartSongSelection(SongListNode songNode, out string? error)
        {
            if (songNode == null || songNode.Type != NodeType.Score)
            {
                error = "The selected item is not a playable song.";
                return false;
            }

            // A Latest songs row that is not downloaded cannot start (spec section 4).
            if (SongGroupBuilder.IsOnlineListRow(songNode))
            {
                error = "That song is not downloaded.";
                return false;
            }

            if (StageManager == null)
            {
                error = "The song transition manager is unavailable.";
                return false;
            }

            if (StageManager.IsTransitioning)
            {
                error = "The song transition is currently blocked.";
                return false;
            }

            // While its delete is owed an update look — and, when the list could not be
            // refreshed, until a new library arrives — the song cannot start (spec §3).
            if (BlocksDeletedSong(songNode))
            {
                error = "That song is being deleted.";
                return false;
            }

            // Debounce stage transitions to prevent accidental double selections.
            if (!_game.CanPerformStageTransition())
            {
                error = "The song transition is currently blocked.";
                return false;
            }

            error = null;
            return true;
        }

        private void StartSongSelection(SongListNode songNode)
        {
            _game.MarkStageTransition();

            // Random starts a level folder's entry that was never shown, and Results
            // compares the new score with the scores on the node.
            SongGroupBuilder.RenewScores(songNode);

            // Hand the typed play request to the transition stage
            var request = new SongPlayRequest(songNode, _currentDifficulty);

            // Transition immediately to SongTransitionStage. The manager is wired by
            // StageManager before any activation; a missing manager is a wiring bug and
            // fails fast as before.
            StageManager!.ChangeStage(StageType.SongTransition, new InstantTransition(), request);
        }

        internal static List<SongListNode> CollectRandomCandidates(
            IEnumerable<SongListNode> nodes,
            bool includeSubBoxes)
        {
            var candidates = new List<SongListNode>();
            foreach (var node in nodes)
            {
                if (node.Type == NodeType.Score)
                    candidates.Add(node);
                else if (node.Type == NodeType.Box && (includeSubBoxes || node.IsSongRoot))
                    candidates.AddRange(CollectRandomCandidates(node.Children, includeSubBoxes));
            }

            return candidates;
        }

        private List<SongListNode> GetRandomCandidates()
        {
            if (GetActiveBrowse()?.CurrentList is not { } nodes)
                return new List<SongListNode>();

            // The setting is about folders on disk. The top of By level, By artist and
            // By author has nothing but folders.
            bool includeSubBoxes = _tabs.ActiveTab != SongSelectionTab.AllSongs
                || (_configManager?.Config?.RandomSelectFromSubBox ?? false);
            return CollectRandomCandidates(nodes, includeSubBoxes);
        }

        private void SelectRandomSong()
        {
            var songNodes = GetRandomCandidates();
            if (songNodes.Count > 0)
                SelectSong(songNodes[_randomCandidateIndex?.Invoke(songNodes.Count)
                    ?? new Random().Next(songNodes.Count)]);
        }

        private void OnFilterApplied(object? sender, SongFilterCriteria criteria)
        {
            // Normalize level range so breadcrumb always shows the effective range.
            // SongListFilterService previously swapped silently, leaving _filterCriteria
            // inconsistent with the actual filter result.
            if (criteria.MinLevel.HasValue && criteria.MaxLevel.HasValue
                && criteria.MinLevel > criteria.MaxLevel)
            {
                criteria = criteria with { MinLevel = criteria.MaxLevel, MaxLevel = criteria.MinLevel };
            }
            _filterCriteria = criteria;
            RebuildFilteredView();
            PopulateSongListForCurrentMode(_songListDisplay.SelectedSong);
            UpdateBreadcrumb();
            UpdateStatusPanelFolderHint();
            ForgetEarlierInput();
        }

        private void OnFilterReset(object? sender, System.EventArgs e)
        {
            _filterCriteria = SongFilterCriteria.Default;
            _filteredView = null;
            _showEmptyFilterMessage = false;
            PopulateSongListForCurrentMode();
            UpdateBreadcrumb();
            UpdateStatusPanelFolderHint();
            ForgetEarlierInput();
        }

        private void OnFilterCancelled(object? sender, System.EventArgs e)
        {
            // Discard draft; no state change
            ForgetEarlierInput();
        }

        private void RebuildFilteredView()
        {
            var snapshot = _intake.AppliedSnapshot
                ?? (_libraryPublicationReconcileFailed ? null : Library.GetLibrarySnapshot());
            if (snapshot == null)
            {
                _filteredView = null;
                _showEmptyFilterMessage = false;
                return;
            }

            RebuildFilteredViewForSnapshot(snapshot);
        }

        private void RebuildFilteredViewForSnapshot(SongLibrarySnapshot snapshot)
        {
            if (_filterCriteria.IsEmpty)
            {
                _filteredView = null;
                _showEmptyFilterMessage = false;
                return;
            }

            try
            {
                _filteredView = _filterService.Apply(
                    snapshot.RootSongs,
                    _filterCriteria,
                    SynchronizeActivePlaySpeed());
                _showEmptyFilterMessage = _filteredView.Count == 0;
            }
            catch (System.Exception)
            {
                // Reset filter state entirely so breadcrumb and list stay consistent.
                _filterCriteria = SongFilterCriteria.Default;
                _filteredView = null;
                _showEmptyFilterMessage = false;
            }
        }

        private void PopulateSongListForCurrentMode(SongListNode? selected = null)
        {
            if (VisibleFilteredView != null)
                PopulateFilteredSongList(selected);
            else
                PopulateSongList(selected);
        }

        /// <summary>
        /// Repopulates the visible song list according to the active tab.
        /// AllSongs uses the existing hierarchical/filtered view, By level, By artist and
        /// By author their folders; RecentPlays/Bookmarks show the tab owner's projected flat rows
        /// (row building and empty/error flags are the tabs owner's; assigning them to the
        /// display is the stage's).
        /// When the refresh removes the selected row, the cursor moves to its neighbour by
        /// the pure rule of spec section 4, and the answer becomes the tab's remembered row.
        /// </summary>
        private void RefreshSongListForActiveTab()
        {
            RememberRow();
            // The rows from before the refresh: a reconciliation stashed them for this tab;
            // otherwise the rows on screen — but only when they are this tab's rows, and
            // not what a tab switch in this update is still showing of the outgoing tab.
            var oldLists = ConsumeStashedCursorLists()
                ?? ConsumePendingByAuthorCursorLists()
                ?? ConsumePendingLatestCursorLists()
                ?? (_listedTab == _tabs.ActiveTab ? CaptureDisplayCursorLists() : null);
            ListActiveTab();
            ApplyCursorRuleAfterRefresh(oldLists);
        }

        /// <summary>
        /// By author's rows captured when the list's authors changed while another tab
        /// showed; consumed once when By author is next listed.
        /// </summary>
        private CursorListLevel[]? ConsumePendingByAuthorCursorLists()
        {
            if (_tabs.ActiveTab != SongSelectionTab.ByAuthor)
                return null;

            var pending = _pendingByAuthorCursorLists;
            _pendingByAuthorCursorLists = null;
            return pending;
        }

        /// <summary>
        /// Latest songs' rows discarded before Latest was listed again; consumed once
        /// when Latest is next listed.
        /// </summary>
        private CursorListLevel[]? ConsumePendingLatestCursorLists()
        {
            if (_tabs.ActiveTab != SongSelectionTab.LatestSongs)
                return null;

            var pending = _pendingLatestCursorLists;
            _pendingLatestCursorLists = null;
            return pending;
        }

        /// <summary>The stashed pre-refresh rows, when the refresh is for their tab.</summary>
        private CursorListLevel[]? ConsumeStashedCursorLists()
        {
            var stash = _cursorListsBeforeRefresh;
            _cursorListsBeforeRefresh = null;
            return stash is { } captured && captured.Tab == _tabs.ActiveTab ? captured.Levels : null;
        }

        /// <summary>
        /// Compares the rows from before the refresh with the rows the player sees now,
        /// and when the remembered row is gone selects its neighbour instead, remembering
        /// it (spec section 4). A null answer leaves the first-row fallback the list
        /// already applied. The rows are projected once: the comparison reads the rows
        /// just listed, and an answer that differs reselects in place instead of
        /// projecting the tab again.
        /// </summary>
        private void ApplyCursorRuleAfterRefresh(CursorListLevel[]? oldLists)
        {
            if (oldLists == null)
                return;

            var remembered = _rememberedRows.GetValueOrDefault(_listedTab);
            if (remembered == null)
                return;

            var newLists = CaptureCursorListsAfterRefresh();
            if (newLists == null)
                return;

            var selected = SongSelectionCursorRule.SelectAfterRefresh(oldLists, newLists, remembered);
            if (selected == remembered)
                return;

            _rememberedRows[_listedTab] = selected;
            // The rows are on screen; only the highlighted row moves. An identity the
            // display cannot find (a null answer) leaves the first-row fallback applied.
            if (FindVisibleSongByIdentity(selected) is { } row)
                RestoreSelectedSong(row);
        }

        /// <summary>
        /// The rows to compare against after the refresh: on Recent and Bookmarks the
        /// displayed projection — the eligibility filter can already have dropped a row
        /// the tab owner's raw cache still holds — and on the folder tabs the rebuilt
        /// state, whose outer lists the screen does not show.
        /// </summary>
        private CursorListLevel[]? CaptureCursorListsAfterRefresh() =>
            _tabs.ActiveTab.HasFolders() || _songListDisplay == null
                ? CaptureCursorLists()
                : CaptureDisplayCursorLists();

        /// <summary>
        /// The active tab's rows for the cursor rule (spec section 4) when the refresh
        /// cannot take them from the screen: the filtered view while it is on screen,
        /// and on the folder tabs the open folder's list and every list outside it.
        /// Recent and Bookmarks are one flat list, so their rows are the display's —
        /// the refresh captures them from the screen it is about to replace, never
        /// from the tab owner's raw cache, which a drained publication can leave with
        /// rows the displayed projection already drops.
        /// </summary>
        private CursorListLevel[]? CaptureCursorLists()
        {
            if (VisibleFilteredView is { } filtered)
                return new[] { new CursorListLevel { Rows = filtered.Select(result => result.Node).ToList() } };

            return BrowseCursorLists();
        }

        /// <summary>
        /// The active folder tab's lists, outermost first, without rebuilding: the keys
        /// come from the browse state's capture of the open folders, so a level's key is
        /// the identity its folder row carries on screen.
        /// </summary>
        private CursorListLevel[]? BrowseCursorLists()
        {
            var browse = _tabs.ActiveTab == SongSelectionTab.AllSongs
                ? _allSongsBrowse
                : _builtTabs.TryGetValue(_tabs.ActiveTab, out var tab) ? tab.Browse : null;
            return BrowseCursorLists(browse);
        }

        private static CursorListLevel[]? BrowseCursorLists(SongBrowseState? browse)
        {
            if (browse?.CurrentList == null)
                return null;

            var keys = browse.CapturePath();
            var outerLists = browse.OuterLists.Reverse().ToList();
            var levels = new CursorListLevel[outerLists.Count + 1];
            for (int level = 0; level < levels.Length; level++)
            {
                levels[level] = new CursorListLevel
                {
                    // Level 0 is the top list; the list at level sits in the folder
                    // opened from the level above it (CapturePath, outermost first).
                    // A path that could not be captured to the end leaves the deeper
                    // keys null, so the rule treats those folders as untracked.
                    FolderKey = level > 0 && level - 1 < keys.Count ? keys[level - 1] : null,
                    Rows = level < outerLists.Count
                        ? outerLists[level].Children ?? new List<SongListNode>()
                        : browse.CurrentList,
                };
            }
            return levels;
        }

        /// <summary>The rows on screen, for a refresh that had no reconciliation before it.</summary>
        private CursorListLevel[]? CaptureDisplayCursorLists() =>
            _songListDisplay == null
                ? null
                : new[] { new CursorListLevel { Rows = _songListDisplay.CurrentList.ToList() } };

        /// <summary>Lists the rows of the active tab with its remembered one selected.</summary>
        private void ListActiveTab()
        {
            _listedTab = _tabs.ActiveTab;
            _openFolder = null;
            var remembered = _rememberedRows.GetValueOrDefault(_listedTab);
            var row = remembered == RandomRow
                ? SongListNode.CreateRandomNode()
                : FindVisibleSongByIdentity(remembered);

            _songListDisplay.ShowEmptyListMessage = _tabs.ActiveTab.HasFolders();
            if (_tabs.ActiveTab == SongSelectionTab.RecentPlays)
            {
                ShowRows(_tabs.BuildRecentPlaysRows(), row);
            }
            else if (_tabs.ActiveTab == SongSelectionTab.Bookmarks)
            {
                ShowRows(_tabs.BuildBookmarksRows(), row);
            }
            else if (_tabs.ActiveTab == SongSelectionTab.LatestSongs)
            {
                ShowRows(EnsureLatestRows(), row);
            }
            else
            {
                PopulateSongListForCurrentMode(row);
            }

            // Same repopulate path as tab switches and load completions: the caption must
            // follow the active tab (cleared on Recent/Bookmarks, restored on All Songs)
            // even when those lists are empty and no selection callback fires. So must the
            // folder hint: By artist and All Songs can have the same row selected.
            UpdateBreadcrumb();
            UpdateStatusPanelFolderHint();
        }

        /// <summary>
        /// Keeps the listed tab's highlighted row before other rows replace it. An empty list,
        /// as at the start of a visit, changes nothing.
        /// </summary>
        private void RememberRow()
        {
            if (_songListDisplay?.DestinationSong is { } row)
                _rememberedRows[_listedTab] =
                    row.Type == NodeType.Random ? RandomRow : GetStableSelectionIdentity(row);
        }

        /// <summary>Puts the rows on screen with the given one selected, else the first.</summary>
        private void ShowRows(List<SongListNode> rows, SongListNode? selected) =>
            _songListDisplay.ShowList(rows, ClampSelectionIndex(selected, rows));

        private void PopulateFilteredSongList(SongListNode? selected)
        {
            _openFolder = null;
            var displayList = new System.Collections.Generic.List<SongListNode>(_filteredView!.Count);
            foreach (var r in _filteredView)
                displayList.Add(r.Node);
            ShowRows(displayList, selected);
        }

        private void UpdateBreadcrumb()
        {
            // Recent and Bookmarks have no folders and no filter, so the caption is cleared
            // there (even when their empty lists fire no selection callback) and restored
            // from retained state when a folder tab becomes active again.
            if (GetActiveBrowse() is not { } browse)
            {
                _breadcrumbLabel.Text = "";
                return;
            }

            bool isAllSongs = _tabs.ActiveTab == SongSelectionTab.AllSongs;
            string filterSummary = isAllSongs ? SummarizeFilter(_filterCriteria) : "";
            // NX shows no folder path; an active filter still names itself.
            if (string.IsNullOrEmpty(filterSummary) && !ResolveShowBreadcrumb(CurrentTheme))
            {
                _breadcrumbLabel.Text = "";
                return;
            }

            string caption = !string.IsNullOrEmpty(filterSummary)
                ? filterSummary
                : !string.IsNullOrEmpty(browse.Breadcrumb) ? browse.Breadcrumb
                : isAllSongs ? "Root" : _tabs.ActiveTab.DisplayLabel();
            // UILabel auto-sizes and never clips; keep the visible caption inside the clear
            // band left of the preview panel, which draws later at this Y and would cover
            // overflow. A null font keeps the unmeasured failure path (label not drawn).
            _breadcrumbLabel.Text = TextHelper.TruncateToWidth(
                caption,
                SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth,
                _breadcrumbLabel.Font,
                truncateStart: string.IsNullOrEmpty(filterSummary));
        }

        private void UpdateStatusPanelFolderHint()
        {
            if (_statusPanel == null) return;
            if (VisibleFilteredView is not { } filteredView)
            {
                _statusPanel.FolderHint = "";
                return;
            }
            var selectedNode = _songListDisplay?.SelectedSong;
            if (selectedNode == null) { _statusPanel.FolderHint = ""; return; }

            foreach (var r in filteredView)
            {
                if (ReferenceEquals(r.Node, selectedNode))
                {
                    _statusPanel.FolderHint = r.FolderPath;
                    return;
                }
            }
            _statusPanel.FolderHint = "";
        }

        #endregion

        #region Update and Draw

        protected override void OnUpdate(double deltaTime)
        {
            _elapsedTime += deltaTime;

            // Initializer, publication, tab-load and bookmark-rollback completions are
            // applied by BaseStage.Update's scope drain before this method runs (HPA-799).

            // Update phase
            UpdatePhase(deltaTime);

            // Handle input. Activate can complete an InstantTransition and tear
            // down this stage synchronously; do not touch its UI afterward.
            HandleInput();
            if (_currentPhase == StagePhase.Inactive)
                return;

            // HPA-1165: advance the corner-tab ring toward the active tab every frame
            // (after input, so a click switch this frame starts its slide now).
            _cornerTabs?.Update(deltaTime, _tabs.ActiveTab);

            // Preview sound and image waits only count while the list is at rest (HPA-1224).
            // Sampled after input so a key that starts a scroll this frame already stops them.
            bool isListMoving = _songListDisplay?.IsScrolling == true;
            // The library list answer is taken over only while the list rests, no overlay
            // is open and no stage change is running (spec section 5).
            UpdateOnlineListTakeover(isListMoving);
            _previewController.Update(deltaTime, isListMoving);
            if (_previewImagePanel != null)
                _previewImagePanel.IsListMoving = isListMoving;

            // Apply any pending tab list repopulate on the update thread.
            if (_tabs.TabListNeedsRefresh)
            {
                int tabListRefreshVersion = _tabs.BeginTabListRefreshConsumption();
                RefreshSongListForActiveTab();
                _tabs.CompleteTabListRefreshConsumption(tabListRefreshVersion);
            }

            // HPA-736: derive the preview panel's visibility once per update from
            // the projected selection — a folder tab always shows it, a flat tab only
            // while its list has a selected row. The refresh above already applied
            // the pending projection, so this sees the final list and the same
            // update that empties a flat tab hides the panel before the next draw.
            // No visibility state or event handlers: the list's own SelectedSong
            // and the active tab are the whole contract.
            if (_previewImagePanel != null)
            {
                _previewImagePanel.Visible = _tabs.ActiveTab.HasFolders()
                    || _songListDisplay?.SelectedSong != null;
            }

            // A save that ends late publishes its score on the library's node only.
            SongGroupBuilder.RenewScores(_selectedSong);

            // Update UI (PreviewImagePanel will handle its own timing)
            _uiManager?.Update(deltaTime);
            UpdateNeonView(deltaTime);

            RepairPreparedSelectionStatePairing();

            // A finished delete is taken in at the END of the update, so its limits also
            // hold in the update in which it ends, and the error waits for a quiet screen
            // (spec sections 3 and 5).
            HarvestFinishedDelete();
            ShowPendingDeleteError();
        }

        /// <summary>
        /// True while Search &amp; Filter, Quick Settings, the drum guide, the Chart author
        /// window, the delete prompt or the delete error box covers the stage.
        /// </summary>
        private bool IsOverlayOpen =>
            _searchFilterModal?.IsOpen == true || _quickSettingsPopup?.IsOpen == true || _guideOpen
            || _authorWindow != null
            || _deletePrompt is { IsOpen: true } || _deleteErrorBox is { IsOpen: true };

        /// <summary>True while a delete is owed an update look: from confirming the
        /// prompt until the harvest at the end of the update it ends in (spec section 3:
        /// its limits also hold in that update).</summary>
        private bool IsDeleteOwed => _runningDelete != null;

        protected override void OnDraw(double deltaTime)
        {
            var spriteBatch = _spriteBatch;
            if (spriteBatch == null)
                return;

            if (_neonView != null)
            {
                // The view covers the screen; only the overlays show from the UI tree.
                _neonView.Draw(spriteBatch);
                spriteBatch.Begin();
                _uiManager?.Draw(spriteBatch, deltaTime);
                // The delete prompt and its error box draw over everything (DTXCX-96).
                DrawDeletePrompts(spriteBatch);
                spriteBatch.End();
                return;
            }

            spriteBatch.Begin();

            // Draw background
            DrawBackground(spriteBatch);

            // HPA-1165: the four status texts (filter-empty, library recovery, Recent,
            // Bookmarks) resolve through one testable helper, which also reports each
            // message's original draw layer relative to the tab bar so skins without
            // the corner-tab control keep today's drawing exactly.
            var (statusMessage, statusDrawsBeforeTabBar) = ResolveCurrentStatusMessage();

            bool showLibraryRecoveryMessage =
                _tabs.ActiveTab.HasFolders()
                && VisibleFilteredView == null
                && _intake.EmptyState != SongSelectionLibraryEmptyState.HasSongs
                && _font != null
                && !IsOverlayOpen;

            // SongListDisplay has a generic centered "No songs found" fallback. Without the
            // corner-tab control, hide only that component while the stage owns the more
            // useful library-recovery message (today's path). With the control the list
            // header must stay visible — the corner icons sit on it — so the generic
            // fallback is muted for the frame instead.
            bool songListWasVisible = _songListDisplay?.Visible ?? false;
            if (showLibraryRecoveryMessage && _cornerTabs == null && _songListDisplay != null)
                _songListDisplay.Visible = false;

            bool showEmptyListMessageWas = _songListDisplay?.ShowEmptyListMessage ?? false;
            bool muteListEmptyMessage = statusMessage != null && _cornerTabs != null && _songListDisplay != null;
            if (muteListEmptyMessage && _songListDisplay != null)
                _songListDisplay.ShowEmptyListMessage = false;

            // The playback caption shares the footer band, which NX layers over the UI
            // tree; hold it back and draw it over the panels below.
            bool liftPlaybackCaption = HeaderPanelsDrawnInFront && _playbackProfileLabel is { Visible: true };
            if (liftPlaybackCaption)
                _playbackProfileLabel.Visible = false;

            try
            {
                // Draw UI (PreviewImagePanel will handle its own drawing including delay)
                _uiManager?.Draw(spriteBatch, deltaTime);
            }
            finally
            {
                if (showLibraryRecoveryMessage && _cornerTabs == null && _songListDisplay != null)
                    _songListDisplay.Visible = songListWasVisible;
                if (muteListEmptyMessage && _songListDisplay != null)
                    _songListDisplay.ShowEmptyListMessage = showEmptyListMessageWas;
                if (liftPlaybackCaption)
                    _playbackProfileLabel.Visible = true;
            }

            // NX layers the header/footer panels over the list and status panel. Overlays
            // (Search & Filter, Quick Settings) live in the UI tree, so while one is open
            // the panels were already drawn behind it by DrawBackground.
            if (HeaderPanelsDrawnInFront)
            {
                DrawHeaderFooterPanels(spriteBatch, _game.GraphicsDevice.Viewport);
                if (liftPlaybackCaption)
                    _playbackProfileLabel.Draw(spriteBatch, deltaTime);
            }

            // HPA-1165: the corner tab icons sit on the song list header — drawn after
            // the header and footer panels in both layering orders so they stay on top
            // of the header, and never while an overlay covers the stage.
            if (_cornerTabs != null && !IsOverlayOpen)
                _cornerTabs.Draw(spriteBatch, _tabs.ActiveTab);

            // HPA-1165: filter-empty and library-recovery status draw BEFORE the tab
            // bar, where their old blocks drew — an overlapping tab strip still covers
            // them, exactly as before the consolidation.
            if (statusMessage != null && statusDrawsBeforeTabBar)
                DrawStatusMessage(spriteBatch, statusMessage);

            // NX art has no sign of the active tab, so show all six tabs even when the three
            // corner icons are present.
            // Draw the tab bar (skip while the search modal is open to avoid overlap).
            // Prefer the shared body font, but still draw when only the tab face loaded.
            if ((_tabIcons != null || _font != null || _tabFont != null) && !IsOverlayOpen)
                DrawTabBar(spriteBatch);

            // HPA-1165: Recent and Bookmarks status draw AFTER the tab bar, where
            // their old blocks drew — the text still draws over an overlapping tab
            // strip (SongSelect.TabsX/TabsY), exactly as before the consolidation.
            if (statusMessage != null && !statusDrawsBeforeTabBar)
                DrawStatusMessage(spriteBatch, statusMessage);

            // The delete prompt and its error box draw last, over everything (DTXCX-96).
            DrawDeletePrompts(spriteBatch);

            spriteBatch.End();
        }

        /// <summary>
        /// The delete confirmation and its error box, in the shared prompt look Title
        /// uses (DTXCX-96 spec section 5), with the stage's own faces for it.
        /// </summary>
        private void DrawDeletePrompts(SpriteBatch spriteBatch) =>
            SongDeletePromptRenderer.Draw(
                spriteBatch, _whitePixel, _resourceManager?.CurrentTheme,
                _deletePrompt, _deleteErrorBox,
                _promptTitleFont, _promptBodyFont, _promptButtonFont, _promptBodyFallbackFont);

        private void UpdatePhase(double deltaTime)
        {
            double phaseElapsed = _elapsedTime - _phaseStartTime;

            switch (_selectionPhase)
            {
                case SongSelectionPhase.FadeIn:
                    if (phaseElapsed >= SongSelectionUILayout.Timing.FadeInDuration)
                    {
                        _selectionPhase = SongSelectionPhase.Normal;
                        _currentPhase = StagePhase.Normal;
                        _phaseStartTime = _elapsedTime;
                    }
                    break;

                case SongSelectionPhase.FadeOut:
                    if (phaseElapsed >= SongSelectionUILayout.Timing.FadeOutDuration)
                    {
                        // Transition complete
                    }
                    break;
            }
        }

        private void HandleInput()
        {
            if (_inputManager == null)
                return;

            // HPA-1165: sample the mouse ONCE per update, before anything consumes it.
            SampleMouseClick();

            // Any key, pad, command or click closes the drum guide and does nothing else.
            if (_guideOpen)
            {
                // Shift only modifies "?": counting it would close the guide for "/" to reopen it.
                bool keyPressed = _inputManager.ConsumePressedButtons()
                    .Any(button => button.Id is not ("Key.LeftShift" or "Key.RightShift"));
                if (keyPressed || _sampledMouseClick != null || _inputManager.GetInputCommands().Count > 0)
                    CloseDrumGuide();
                return;
            }

            if (_quickSettingsPopup != null && _quickSettingsPopup.IsOpen)
            {
                var commands = _inputManager.GetInputCommands();
                while (commands.Count > 0 && _quickSettingsPopup.IsOpen)
                    _quickSettingsPopup.HandleCommand(commands.Dequeue().Type);
                return;
            }

            if (_searchFilterModal != null && _searchFilterModal.IsOpen)
            {
                ProcessModalKeys(_searchFilterModal);
                return;
            }

            if (_authorWindow is { } authorWindow)
            {
                HandleAuthorWindowInput(authorWindow);
                return;
            }

            // The delete prompt and the error box take everything: keys, pads and the
            // sampled click are answered by their own update and reach nothing behind them.
            if (_deletePrompt is { IsOpen: true } deletePrompt)
            {
                HandleDeletePromptInput(deletePrompt);
                return;
            }

            if (_deleteErrorBox is { IsOpen: true } errorBox)
            {
                // The raw lane callback only records the hit: input edges that the same
                // update has not generated yet must still be consumed with the box.
                if (_deleteErrorBoxPadDismissalPending)
                {
                    _deleteErrorBoxPadDismissalPending = false;
                    errorBox.Close();
                    _deleteErrorBox = null;
                    ForgetEarlierInput();
                    return;
                }

                HandleDeleteErrorBoxInput(errorBox);
                return;
            }

            // Detect Backspace edge-press to open the search/filter modal.
            // Backspace is not a default InputCommand binding because the KeyAssign
            // UI uses it as a meta cancel-capture key, so we poll raw keyboard state here.
            DetectOpenSearchKey();
            DetectTabSwitchKey();
            DetectBookmarkKey();
            DetectNeonKeys();

            // An open overlay takes the click instead (a Backspace that opened the modal
            // this frame suppresses it).
            if (_sampledMouseClick is { } click && !IsOverlayOpen)
                HandleClick(click);

            // If an overlay was just opened this frame, skip processing normal
            // input commands so queued navigation/Back inputs don't leak through
            // underneath it on the same frame.
            if (IsOverlayOpen)
                return;

            ProcessInputCommands();
            // Last, so that a move or a tab switch in the same update counts.
            DetectAuthorKey();
            DetectDeleteKey();
        }

        /// <summary>The visible layout's click targets.</summary>
        private void HandleClick(Microsoft.Xna.Framework.Point point)
        {
            SongSelectionTab? tab = null;
            if (_neonView == null)
            {
                tab = _cornerTabs?.HitTest(point);
            }
            else if (_neonView.HitTest(point) is { } target)
            {
                switch (target.Kind)
                {
                    case NeonTargetKind.Tab: tab = target.Tab; break;
                    case NeonTargetKind.DrumHints: _keyboardHints = false; break;
                    case NeonTargetKind.KeyboardHints: _keyboardHints = true; break;
                    case NeonTargetKind.Search: OpenSearchFilterModal(); break;
                    case NeonTargetKind.Confirm: HandleActivateInput(); break;
                    case NeonTargetKind.Help: PressHelp(); break;
                }
            }

            // The active tab does nothing; another one switches once, with the cursor sound.
            if (tab is { } clicked && clicked != _tabs.ActiveTab)
                SwitchToTab(clicked);
        }

        // F2, H and ? belong to the Neon layout. Polled raw like Tab, so injected keys count.
        // A key the player gave a system command in Config only does that.
        private void DetectNeonKeys()
        {
            if (_neonView == null || _inputManager == null || IsOverlayOpen)
                return;

            bool Pressed(Keys key) => _inputManager.IsKeyPressed((int)key)
                && !_inputManager.GetKeyMappingSnapshot().ContainsKey(key);

            if (Pressed(Keys.F2))
                _keyboardHints = !_keyboardHints;
            if (Pressed(Keys.H))
                _captions = !_captions;
            if (Pressed(Keys.OemQuestion))
                PressHelp();
        }

        // The "?" button and key: the drum guide with the pad hints, captions with the key hints.
        private void PressHelp()
        {
            if (_keyboardHints)
            {
                _captions = !_captions;
                return;
            }

            _guideOpen = true;
            // Anything queued, or an arrow still repeating, would close it again.
            _inputManager?.ClearPendingCommands();
            _inputManager?.ResetKeyRepeatStates();
        }

        private void CloseDrumGuide()
        {
            _guideOpen = false;
            ForgetEarlierInput();
        }

        // What was pressed while an overlay was open must not act on the list behind it.
        private void ForgetEarlierInput()
        {
            // A hit before the overlay is not the first half of a double hit after it.
            _lastDoubleHitPadLane = -1;
            _folderActivatedTime = null;
            _inputManager?.ClearPendingCommands();
            _inputManager?.ResetKeyRepeatStates();
        }

        /// <summary>
        /// Feeds the Neon view once an update. Its left side follows the row the list rests
        /// on, as the status panel does, and is rebuilt when that row, its difficulty, the
        /// play speed, its bookmark flag, its scores or the authors change. The flag and the
        /// scores are compared because a rolled-back write and a save that finishes late raise
        /// no event; every published score replaces the row's score map. A song's author goes
        /// by its files in the library, so a new library counts too.
        /// </summary>
        private void UpdateNeonView(double deltaTime)
        {
            if (_neonView == null)
                return;

            if (_songListDisplay.IsScrollComplete)
            {
                var key = (Node: _selectedSong, Difficulty: _currentDifficulty,
                    PlaySpeed: _statusPanel.PlaySpeedPercent,
                    Bookmarked: SongBookmarkIndicator.ShouldShow(_selectedSong),
                    Scores: (object?)_selectedSong?.ScoreVariants,
                    Authors, Library: _intake.AppliedSnapshot);
                if (key != _neonContentKey)
                {
                    _neonContentKey = key;
                    _neonView.SetContent(
                        NeonSongSelectContent.Create(
                            key.Node, key.Difficulty, key.PlaySpeed, _openFolder?.Group,
                            GetShownAuthor(key.Node)));
                }
            }

            string playSpeed = _playbackProfileLabel.Text;
            _neonView.Update(deltaTime, new NeonViewState(
                _tabs.ActiveTab, _keyboardHints, _captions, _guideOpen, IsOverlayOpen,
                SummarizeFilter(_filterCriteria), ResolveCurrentStatusMessage().Message,
                string.IsNullOrEmpty(playSpeed) ? null : playSpeed, AvailableTabs,
                _openFolder, _authorWindow, SongGroupBuilder.IsOnlineListRow(_selectedSong)));
        }

        /// <summary>
        /// HPA-1165: sample the mouse once per update at the start of input handling.
        /// One click reaches the stage per update: a real left-button press edge
        /// (mapped into the 1280x720 virtual canvas) wins over an injected click
        /// (already in virtual space, never mapped). Storing the current state here
        /// keeps every consumer — the Search &amp; Filter modal and the corner tabs —
        /// on the same sampled click.
        /// </summary>
        private void SampleMouseClick()
        {
            var mouseState = _mouseStateProvider();
            bool isPressEdge =
                (_previousMouseState == null
                    || _previousMouseState.Value.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Released)
                && mouseState.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed;
            _sampledMouseClick = isPressEdge
                ? _game.MapMouseToVirtual(new Microsoft.Xna.Framework.Point(mouseState.X, mouseState.Y))
                : _inputManager?.InjectedMouseClick is { } injected
                    ? new Microsoft.Xna.Framework.Point(injected.X, injected.Y)
                    : null;
            _previousMouseState = mouseState;
        }

        /// <summary>
        /// HPA-1165: seed the previous mouse state from the provider on activation so
        /// a button still held from the previous stage produces no click edge.
        /// </summary>
        private void SeedMouseState() => _previousMouseState = _mouseStateProvider();

        private void DetectOpenSearchKey()
        {
            // Route through InputManager so MCP/API key injection is picked up
            // alongside hardware presses. (Raw Keyboard.GetState() misses injected keys.)
            if (_inputManager != null && _inputManager.IsKeyPressed((int)Microsoft.Xna.Framework.Input.Keys.Back))
                OpenSearchFilterModal();
        }

        private void DetectTabSwitchKey()
        {
            // Tab is not in the InputCommandType key-map on purpose: queued commands are
            // not drained while the search modal is open, so a mapped Tab would accumulate
            // and fire stale tab-switches on modal close. Raw-poll here (non-modal path
            // only), matching DetectOpenSearchKey's handling of Backspace. IsKeyPressed
            // also surfaces MCP/E2E injected keys.
            if (_inputManager != null &&
                _inputManager.IsKeyPressed((int)Microsoft.Xna.Framework.Input.Keys.Tab))
            {
                SwitchToNextTab();
            }
        }

        private void DetectBookmarkKey()
        {
            // 'B' toggles a bookmark on the highlighted song. Routed through InputManager so
            // MCP/E2E injected keys are honored. Suppressed implicitly while the search modal
            // is open because HandleInput early-returns before calling this.
            if (_inputManager != null &&
                _inputManager.IsKeyPressed((int)Microsoft.Xna.Framework.Input.Keys.B))
            {
                ToggleBookmarkForSelectedSong();
            }
        }

        // Keys polled as raw input alongside the command-based navigation.
        // Tab and Back are text-editing keys not in the InputCommandType system.
        // Enter and Escape are polled here so they work even when Activate/Back
        // commands are suppressed (e.g. when SearchBox is focused and the bound
        // key produces text characters that would conflict with text entry).
        private static readonly Microsoft.Xna.Framework.Input.Keys[] ModalRawKeys = new[]
        {
            Microsoft.Xna.Framework.Input.Keys.Tab,
            Microsoft.Xna.Framework.Input.Keys.Back,
            Microsoft.Xna.Framework.Input.Keys.Enter,
            Microsoft.Xna.Framework.Input.Keys.Escape
        };

        private void ProcessModalKeys(SongSearchFilterModal modal)
        {
            if (_inputManager == null) return;

            // 1. Command-based navigation (respects remapped key bindings).
            //    ALL commands are suppressed when the SearchBox is focused to
            //    prevent a remapped text-producing key (e.g. W → MoveUp, S → MoveDown,
            //    Space → Activate) from stealing focus or closing the modal while the
            //    TextInput event simultaneously inserts a character.
            //    Enter and Escape still reach HandleKey via ModalRawKeys.
            bool searchBoxFocused = modal.FocusedField == SongSearchFilterModal.Field.SearchBox;
            var commandTypes = new[]
            {
                InputCommandType.MoveUp,
                InputCommandType.MoveDown,
                InputCommandType.MoveLeft,
                InputCommandType.MoveRight,
                InputCommandType.Activate,
                InputCommandType.Back
            };
            foreach (var cmd in commandTypes)
            {
                // Drum pads never type text, so they still drive the modal from the SearchBox.
                bool padPressed = _inputManager.IsPadCommandPressed(cmd);
                bool pressed = searchBoxFocused ? padPressed : _inputManager.IsCommandPressed(cmd);
                if (!pressed)
                    continue;

                // Pads have no left/right, so a pad Enter on a value field steps the value
                // instead of applying (NX menus work the same way).
                if (padPressed && cmd == InputCommandType.Activate
                    && modal.FocusedField is SongSearchFilterModal.Field.MinLevel
                        or SongSearchFilterModal.Field.MaxLevel
                        or SongSearchFilterModal.Field.PlayedStatus
                        or SongSearchFilterModal.Field.SortBy
                        or SongSearchFilterModal.Field.SortDirection)
                    modal.StepFocusedValue();
                else
                    modal.HandleCommand(cmd);
            }

            if (searchBoxFocused)
            {
                // When SearchBox is focused, command-based navigation is suppressed to
                // prevent text-producing remapped keys (e.g. W→MoveUp) from stealing
                // focus during text entry.  However, physical arrow keys do not produce
                // text, so we poll them as raw input so keyboard users can navigate
                // away from the search box without needing Tab.
                var arrowKeys = new[]
                {
                    Microsoft.Xna.Framework.Input.Keys.Up,
                    Microsoft.Xna.Framework.Input.Keys.Down,
                    Microsoft.Xna.Framework.Input.Keys.Left,
                    Microsoft.Xna.Framework.Input.Keys.Right
                };
                foreach (var key in arrowKeys)
                {
                    if (_inputManager.IsKeyPressed((int)key))
                        modal.HandleKey(key);
                }
            }

            // 2. Raw keys for text editing (Tab = cycle focus, Back = backspace)
            //    These are not in the InputCommandType system.
            foreach (var key in ModalRawKeys)
            {
                if (_inputManager.IsKeyPressed((int)key))
                    modal.HandleKey(key);
            }

            // 3. Mouse click routing for modal buttons
            //    The click was sampled once at the start of HandleInput (edge-detected
            //    and mapped into the fixed 1280x720 virtual canvas) and is offered to
            //    the modal here; the corner tabs never see it because HandleInput
            //    returns right after this.
            if (_sampledMouseClick is { } virtualClick)
                modal.HandleClick(virtualClick);
        }

        /// <summary>
        /// Process queued input commands from InputManager
        /// </summary>
        private void ProcessInputCommands()
        {
            if (_inputManager == null)
                return;

            var commands = _inputManager.GetInputCommands();
            while (commands.Count > 0)
            {
                var command = commands.Dequeue();
                if (!ExecuteInputCommand(command))
                    break;
            }
        }

        /// <summary>
        /// Execute a specific input command.
        /// Returns false when remaining queued commands should be discarded
        /// (e.g. after a state-changing action like filter reset).
        /// </summary>
        private bool ExecuteInputCommand(InputCommand command)
        {
            if (command.Type != InputCommandType.Activate)
                _folderActivatedTime = null;

            switch (command.Type)
            {
                case InputCommandType.MoveUp:
                    _songListDisplay.MovePrevious();
                    _lastNavigationTime = _elapsedTime;
                    PlayCursorMoveSound();
                    break;

                case InputCommandType.MoveDown:
                    _songListDisplay.MoveNext();
                    _lastNavigationTime = _elapsedTime;
                    PlayCursorMoveSound();
                    break;

                // Left/Right step the difficulty of the selected song (no-op on boxes).
                case InputCommandType.MoveLeft:
                    if (_selectedSong?.Type == NodeType.Score)
                        CycleDifficulty(-1);
                    break;
                case InputCommandType.MoveRight:
                    if (_selectedSong?.Type == NodeType.Score)
                        CycleDifficulty(1);
                    break;

                case InputCommandType.Activate:
                    HandleActivateInput();
                    return _currentPhase != StagePhase.Inactive;

                case InputCommandType.Back:
                    if (VisibleFilteredView != null)
                    {
                        // Clear active filter so subsequent Back presses navigate normally.
                        // Drain remaining queued commands to prevent a stale second Back
                        // from navigating away or exiting the stage in the same frame.
                        // The filter belongs to All Songs and must not be touched while
                        // another tab shows.
                        OnFilterReset(this, System.EventArgs.Empty);
                        return false;
                    }
                    else if (GetActiveBrowse() is { IsInFolder: true })
                    {
                        // Navigate back in folder structure - no debounce needed for navigation.
                        NavigateBack();
                    }
                    else
                    {
                        // Return to title stage - debounce only for stage transitions.
                        // Also reached from the Recent tab: Back on Recent exits the stage
                        // rather than triggering All-Songs browse actions.
                        if (_game.CanPerformStageTransition())
                        {
                            _game.MarkStageTransition();
                            StageManager?.ChangeStage(StageType.Title, new DTXManiaFadeTransition(SongSelectionUILayout.Timing.TransitionDuration));
                        }
                    }
                    break;

                case InputCommandType.IncreaseScrollSpeed:
                    _configManager?.AdjustScrollSpeed(+1);
                    break;

                case InputCommandType.DecreaseScrollSpeed:
                    _configManager?.AdjustScrollSpeed(-1);
                    break;

                case InputCommandType.OpenSearch:
                    OpenSearchFilterModal();
                    // Modal opened -> stop draining remaining queued commands so a queued
                    // Activate/Back does not fire against the song list behind the modal on
                    // the same frame (matches the raw-Backspace guard at lines 1094-1095).
                    // Search unavailable/null (e.g. off All Songs) -> keep processing
                    // later commands normally.
                    return _searchFilterModal?.IsOpen != true;

            }

            return true;
        }

        private void OpenSearchFilterModal()
        {
            if (_tabs.ActiveTab != SongSelectionTab.AllSongs) return;
            if (_searchFilterModal == null) return;
            // HPA-1165: no mouse state reset here. The click state is seeded on
            // activation and advanced once per update in SampleMouseClick, so the
            // click that closes this overlay can never also switch a tab.
            // The library is ready once this activation's initializer terminal applied
            // (HPA-799) and a projection exists.
            _searchFilterModal.IsLibraryReady =
                _allSongsBrowse.CurrentList != null
                && _libraryInitializationCompleted;
            _searchFilterModal.Open(_filterCriteria);
        }

        private void CycleDifficulty(int direction)
        {
            // OnDifficultyChanged takes the new difficulty over.
            if (_songListDisplay.CycleDifficulty(direction))
                PlayCursorMoveSound();

            RepairPreparedSelectionStatePairing();
        }

        /// <summary>
        /// Tab-bar label color: active resolves "SongSelect.TabActive" → "UI.Accent"
        /// → NX white; inactive resolves "SongSelect.TabInactive" → NX gray.
        /// </summary>
        internal static Color ResolveTabColor(bool active, ISkinTheme theme) => active
            ? theme.GetColor("SongSelect.TabActive",
                theme.GetColor("UI.Accent", SongSelectionUILayout.Tabs.ActiveColor))
            : theme.GetColor("SongSelect.TabInactive", SongSelectionUILayout.Tabs.InactiveColor);

        // The shared baked 16px UI font cannot be resized by LoadFont; scale only this label's ink.
        // Internal (not private) so tests can inject the concrete label type the
        // _playbackProfileLabel field requires; unsealed so tests can subclass
        // it to record draw calls without a GraphicsDevice.
        internal class PlaybackProfileLabel : UILabel
        {
            /// <summary>
            /// Ink scale for the caption. 1.0 for a face acquired at the role's
            /// own size (the themed mono); the legacy shared UI font keeps the
            /// authored 0.9 shrink. Shadow, layout measurement and ink share
            /// this one scale.
            /// </summary>
            public float CaptionScale { get; set; } =
                SongSelectionUILayout.UILabels.PlaybackProfile.TextScale;

            /// <summary>
            /// Layout measurement must match the scaled ink DrawText emits, so
            /// centered/right alignment and auto-size see the same box the
            /// glyphs occupy.
            /// </summary>
            protected override Vector2 MeasureText(string text) =>
                base.MeasureText(text) * CaptionScale;

            protected override void DrawText(SpriteBatch spriteBatch, SpriteFont font, string text, Vector2 position, Color color)
            {
                spriteBatch.DrawString(font, text, position, color, 0f, Vector2.Zero,
                    CaptionScale, SpriteEffects.None, 0f);
            }
        }

        /// <summary>
        /// Creates the invariant user-facing playback-profile label.
        /// </summary>
        internal static string CreatePlaybackProfileText(
            int playSpeedPercent,
            int pitchSemitones)
            => PlaybackProfileFormatter.Format(playSpeedPercent, pitchSemitones);

        /// <summary>
        /// NX names the play speed only once it is changed; a skin can keep the
        /// 1.00x / 0 st caption on screen with "SongSelect.ShowDefaultPlaybackProfile".
        /// </summary>
        internal static bool ShouldShowPlaybackProfile(ISkinTheme theme, int playSpeedPercent, int pitchSemitones) =>
            !PlaybackProfileFormatter.IsDefault(playSpeedPercent, pitchSemitones)
            || theme.GetBool("SongSelect.ShowDefaultPlaybackProfile", false);

        /// <summary>
        /// Folder path caption under the header: "SongSelect.ShowBreadcrumb" → false (NX
        /// shows none). An active Search &amp; Filter summary is shown either way.
        /// </summary>
        internal static bool ResolveShowBreadcrumb(ISkinTheme theme) =>
            theme.GetBool("SongSelect.ShowBreadcrumb", false);

        /// <summary>
        /// "SongSelect.HeaderPanelLayer" → "front": NX draws 5_header panel.png and
        /// 5_footer panel.png over the song list and status panel; "back" keeps them
        /// behind everything (skins whose header art is an opaque band).
        /// </summary>
        internal static bool DrawsHeaderPanelsInFront(ISkinTheme theme) =>
            !string.Equals(
                theme.GetString("SongSelect.HeaderPanelLayer", "front")?.Trim(),
                "back",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Copies the current config profile to every score-aware song-selection component
        /// and the profile label, then returns the canonical speed for explicit score lookups.
        /// </summary>
        private int SynchronizeActivePlaySpeed()
        {
            var config = _configManager?.Config;
            int playSpeedPercent = PlaySpeedRange.SnapAndClamp(
                config?.PlaySpeedPercent ?? PlaySpeedRange.Default);
            int pitchSemitones = PitchRange.SnapAndClamp(
                config?.PitchSemitones ?? PitchRange.Default);

            if (_songListDisplay != null)
                _songListDisplay.PlaySpeedPercent = playSpeedPercent;
            if (_statusPanel != null)
                _statusPanel.PlaySpeedPercent = playSpeedPercent;
            if (_playHistoryPanel != null)
                _playHistoryPanel.PlaySpeedPercent = playSpeedPercent;
            if (_playbackProfileLabel != null)
            {
                var profileText = ShouldShowPlaybackProfile(CurrentTheme, playSpeedPercent, pitchSemitones)
                    ? CreatePlaybackProfileText(playSpeedPercent, pitchSemitones)
                    : string.Empty;
                _playbackProfileLabel.Text = profileText;

                // The caption is fixed telemetry text (always contains a middle
                // dot), so it takes the theme's mono face at native 1.0 scale
                // when that acquired face covers the string. The shared UI
                // serif — used when no mono role exists, the face failed to
                // load, or it cannot cover the text — keeps the authored 0.9
                // ink shrink. Font and scale are decided from the same face so
                // layout, shadow and ink agree.
                var monoFace = _playbackProfileFont?.SpriteFont;
                if (monoFace != null && DisplayText.CanRender(_playbackProfileFont, profileText))
                {
                    _playbackProfileLabel.Font = monoFace;
                    _playbackProfileLabel.CaptionScale = 1f;
                }
                else
                {
                    _playbackProfileLabel.Font = _font?.SpriteFont;
                    _playbackProfileLabel.CaptionScale =
                        SongSelectionUILayout.UILabels.PlaybackProfile.TextScale;
                }

                // UILabel auto-sizes when text changes and a SpriteFont is present.
                // Reassert the authored bounds so runtime refreshes retain the
                // centralized SongSelectionUILayout contract.
                _playbackProfileLabel.Size =
                    SongSelectionUILayout.UILabels.PlaybackProfile.Size;
                var tabStrip = ResolveTabStripPosition(CurrentTheme);
                _playbackProfileLabel.Position =
                    ResolvePlaybackProfilePosition(tabStrip, MeasureTabStripEndX(tabStrip.X));
            }

            return playSpeedPercent;
        }

        /// <summary>
        /// Optional display font family for the tab-bar labels
        /// ("All Songs" / "Recent" / "Bookmarks"): "SongSelect.TabFontFamily",
        /// empty = the shared UI font (NX behavior).
        /// </summary>
        internal static string ResolveTabFontFamily(ISkinTheme theme) =>
            theme.GetString("SongSelect.TabFontFamily", string.Empty);

        /// <summary>
        /// Point size for the tab font: "SongSelect.TabFontSize" → shared UI size.
        /// </summary>
        internal static int ResolveTabFontSize(ISkinTheme theme) =>
            theme.GetInt("SongSelect.TabFontSize", SongSelectionUILayout.Background.DefaultFontSize);

        /// <summary>
        /// Face for the recent-plays rows: "SongSelect.HistoryFontFamily" → empty,
        /// i.e. the shared UI font, as NX does. Those rows are date/result/score
        /// columns, so a monospace face keeps them aligned.
        /// </summary>
        internal static string ResolveHistoryFontFamily(ISkinTheme theme) =>
            theme.GetString("SongSelect.HistoryFontFamily", string.Empty);

        internal static int ResolveHistoryFontSize(ISkinTheme theme) =>
            theme.GetInt("SongSelect.HistoryFontSize", SongSelectionUILayout.Background.DefaultFontSize);

        /// <summary>
        /// Draw scale for the rows. NX shrinks the shared UI font to 0.8; a skin
        /// supplying a font baked at the right size draws it at 1.0.
        /// </summary>
        internal static float ResolveHistoryTextScale(ISkinTheme theme) =>
            theme.GetFloat("SongSelect.HistoryTextScale", SongSelectionUILayout.PlayHistoryPanel.FontScale);

        /// <summary>
        /// Optional display face for song-bar titles: "SongSelect.TitleFontFamily",
        /// empty = the shared CJK-capable font for every bar (NX behavior).
        /// </summary>
        internal static string ResolveBarTitleFontFamily(ISkinTheme theme) =>
            theme.GetString("SongSelect.TitleFontFamily", string.Empty);

        internal static int ResolveBarTitleFontSize(ISkinTheme theme) =>
            theme.GetInt("SongSelect.TitleFontSize", SongSelectionUILayout.Background.DefaultFontSize);

        /// <summary>
        /// Optional face for the selected bar's artist caption:
        /// "SongSelect.ArtistFontFamily", empty = the shared font.
        /// </summary>
        internal static string ResolveArtistFontFamily(ISkinTheme theme) =>
            theme.GetString("SongSelect.ArtistFontFamily", string.Empty);

        internal static int ResolveArtistFontSize(ISkinTheme theme) =>
            theme.GetInt("SongSelect.ArtistFontSize", SongSelectionUILayout.Background.DefaultFontSize);

        /// <summary>
        /// Mono caption face for the fixed PLAY/PITCH profile:
        /// "SongSelect.PlaybackProfileFontFamily", empty = the shared UI font
        /// at the legacy 0.9 scale.
        /// </summary>
        internal static string ResolvePlaybackProfileFontFamily(ISkinTheme theme) =>
            theme.GetString("SongSelect.PlaybackProfileFontFamily", string.Empty);

        internal static int ResolvePlaybackProfileFontSize(ISkinTheme theme) =>
            theme.GetInt("SongSelect.PlaybackProfileFontSize", SongSelectionUILayout.Background.DefaultFontSize);

        /// <summary>
        /// Color for transient status/empty-state messages ("No bookmarks yet",
        /// "No songs match this filter", ...): "SongSelect.StatusText" → NX LightGray.
        /// On the corner-tab strip it is always LightGray: the strip's dark color is
        /// ours, so a dark theme color meant for a light background would vanish on it.
        /// </summary>
        internal static Color ResolveStatusTextColor(ISkinTheme theme, bool onStrip = false) =>
            onStrip ? Color.LightGray : theme.GetColor("SongSelect.StatusText", Color.LightGray);

        /// <summary>
        /// HPA-1165: the status text drawn at the song-bar empty-message spot
        /// (filter-empty, library recovery, Recent, Bookmarks), or null when nothing
        /// should be drawn, plus the message's original draw layer relative to the
        /// tab bar — filter-empty and library recovery drew BEFORE it, Recent and
        /// Bookmarks AFTER, and OnDraw must keep both positions. Pure stage-state
        /// read — no GraphicsDevice/SpriteBatch use — so OnDraw's decisions stay
        /// testable without a device. Precedence matches the former draw order:
        /// filter-empty first, then library recovery, then the flat tabs. The text is
        /// whole; each layout fits it to its own room.
        /// </summary>
        internal (string? Message, bool DrawsBeforeTabBar) ResolveCurrentStatusMessage()
        {
            if (_font == null || IsOverlayOpen)
                return (null, false);

            if (_tabs.ActiveTab.HasFolders())
            {
                if (_showEmptyFilterMessage && VisibleFilteredView != null)
                    return ("No songs match this filter", true);

                if (VisibleFilteredView == null
                    && _intake.EmptyState != SongSelectionLibraryEmptyState.HasSongs)
                {
                    return (SongSelectionLibraryIntake.ResolveLibraryEmptyMessage(_intake.EmptyState), true);
                }

                return (null, false);
            }

            if (_tabs.ActiveTab == SongSelectionTab.RecentPlays)
            {
                return _tabs.RecentPlaysLoadFailed ? ("Could not load recent plays", false)
                    : _tabs.ShowEmptyRecentMessage ? ("No recent plays yet", false)
                    : (null, false);
            }

            if (_tabs.ActiveTab == SongSelectionTab.Bookmarks)
            {
                return _tabs.BookmarksLoadFailed ? ("Could not load bookmarks", false)
                    : _tabs.ShowEmptyBookmarksMessage ? ("No bookmarks yet", false)
                    : (null, false);
            }

            if (_tabs.ActiveTab == SongSelectionTab.LatestSongs)
            {
                return _onlineList != null && EnsureLatestRows().Count == 0
                    ? ("No songs yet", false)
                    : (null, false);
            }

            return (null, false);
        }

        /// <summary>
        /// HPA-1165: the ONE status draw call — opaque strip behind the text with the
        /// corner-tab control (skipped without the control or without _whitePixel),
        /// then the text at the song-bar empty-message spot; other skins keep today's
        /// drawing exactly. OnDraw invokes it before DrawTabBar for messages whose old
        /// blocks drew there (filter-empty, library recovery) and after it for the
        /// rest (Recent, Bookmarks) — never both in one frame, so nothing duplicates.
        /// </summary>
        private void DrawStatusMessage(SpriteBatch spriteBatch, string message)
        {
            if (_font == null)
                return;

            message = TextHelper.TruncateToWidth(
                message, SongSelectionUILayout.SongBars.EmptyMessageMaxWidth, _font);
            var textPosition = new Vector2(
                SongListDisplay.ResolveUnselectedBarX(CurrentTheme)
                    + SongSelectionUILayout.SongBars.EmptyMessageOffsetX,
                SongSelectionUILayout.SongBars.SelectedBarY);
            Vector2 textSize = _font.MeasureString(message);
            bool onStrip = false;
            if (ResolveStatusStripRectangle(textPosition, textSize, _cornerTabs != null) is { } strip
                && _whitePixel != null)
            {
                onStrip = true;
                spriteBatch.Draw(_whitePixel, strip, SongSelectionUILayout.CornerTabs.StripColor);
            }

            _font.DrawString(spriteBatch, message, textPosition,
                ResolveStatusTextColor(CurrentTheme, onStrip));
        }

        /// <summary>
        /// HPA-1165: opaque backdrop rectangle behind the status text while the corner
        /// tab control is loaded (the light GALAXY WAVE background makes the grey text
        /// unreadable). Pure geometry — null when the control is absent, so skins
        /// without it keep today's drawing exactly.
        /// </summary>
        internal static Rectangle? ResolveStatusStripRectangle(
            Vector2 textPosition,
            Vector2 textSize,
            bool hasCornerTabs)
        {
            if (!hasCornerTabs)
                return null;

            return new Rectangle(
                (int)textPosition.X - SongSelectionUILayout.CornerTabs.StripPaddingX,
                (int)textPosition.Y - SongSelectionUILayout.CornerTabs.StripPaddingY,
                (int)textSize.X + 2 * SongSelectionUILayout.CornerTabs.StripPaddingX,
                (int)textSize.Y + 2 * SongSelectionUILayout.CornerTabs.StripPaddingY);
        }

        private ISkinTheme CurrentTheme => _resourceManager?.CurrentTheme ?? SkinTheme.Empty;

        /// <summary>
        /// Where the playback caption goes. On NX skins the tab strip sits in the same
        /// footer band, so the caption starts one tab gap after the strip's last label.
        /// </summary>
        internal static Vector2 ResolvePlaybackProfilePosition(Vector2 tabStrip, float tabStripEndX)
        {
            var position = SongSelectionUILayout.UILabels.PlaybackProfile.Position;
            bool sharesBand = Math.Abs(tabStrip.Y - position.Y) < SongSelectionUILayout.UILabels.PlaybackProfile.Height;
            float afterTabs = tabStripEndX + SongSelectionUILayout.Tabs.Spacing;
            return sharesBand && afterTabs > position.X ? new Vector2(afterTabs, position.Y) : position;
        }

        /// <summary>The tabs that are there now; six before an owner exists (headless font setup).</summary>
        private IReadOnlyList<SongSelectionTab> AvailableTabs =>
            _tabs?.AvailableTabs ?? SongSelectionTabs.TabsWithoutLatestSongs;

        /// <summary>Right edge of the tab strip's last label, measured in the tab font.</summary>
        private float MeasureTabStripEndX(float startX)
        {
            if (_tabIcons != null)
                return MeasureTabStripEndX(AvailableTabs, startX, _ => 0f, iconStrip: true);
            var font = _tabFont ?? _font;
            if (font == null)
                return startX;
            return MeasureTabStripEndX(
                AvailableTabs, startX, label => font.MeasureString(label).X, iconStrip: false);
        }

        /// <summary>
        /// Right edge of the tab strip's last label: the icon strip's fixed pitch, or the
        /// text strip's labels with one tab gap between them (DTXCX-85: seven names fit
        /// in the footer band with the playback caption).
        /// </summary>
        internal static float MeasureTabStripEndX(
            IReadOnlyList<SongSelectionTab> tabs, float startX, Func<string, float> measure, bool iconStrip)
        {
            if (iconStrip)
                return startX + tabs.Count * SongSelectionUILayout.Tabs.IconPitch - SongSelectionUILayout.Tabs.Spacing;

            float x = startX;
            bool first = true;
            foreach (SongSelectionTab tab in tabs)
            {
                if (!first)
                    x += SongSelectionUILayout.Tabs.Spacing;
                x += measure(tab.DisplayLabel());
                first = false;
            }
            return x;
        }

        /// <summary>
        /// Tab strip origin: "SongSelect.TabsX" / "SongSelect.TabsY" → (40, 690), the
        /// footer band under NX's song select.
        /// </summary>
        internal static Vector2 ResolveTabStripPosition(ISkinTheme theme) => new(
            theme.GetInt("SongSelect.TabsX", SongSelectionUILayout.Tabs.X),
            theme.GetInt("SongSelect.TabsY", theme.GetBool("Arcade.Icons", false)
                ? SongSelectionUILayout.Tabs.IconY : SongSelectionUILayout.Tabs.Y));

        /// <summary>
        /// The dark band behind the tab labels: half a tab gap wider than the labels on each
        /// side, and as high as the text. At the default height it fills the footer band.
        /// </summary>
        internal static Rectangle ResolveTabBackingBounds(Vector2 tabStrip, float tabStripEndX, float textHeight)
        {
            const float padding = SongSelectionUILayout.Tabs.Spacing / 2f;
            int left = Math.Max(0, (int)(tabStrip.X - padding));
            int top = (int)tabStrip.Y;
            int height = top == SongSelectionUILayout.Tabs.Y
                ? GameConstants.Display.VirtualHeight - top
                : (int)Math.Ceiling(textHeight);
            return new Rectangle(left, top, (int)Math.Ceiling(tabStripEndX + padding) - left, height);
        }

        private void DrawTabBar(SpriteBatch spriteBatch)
        {
            DrawTabBar(
                spriteBatch, CurrentTheme, AvailableTabs, _tabs.ActiveTab, _tabIcons, _tabFont ?? _font,
                _whitePixel);
        }

        /// <summary>
        /// Draws the tab strip: the skin's icon sheet when present, else the tab names
        /// with their backing in the footer band. Also used by the graphics fixture.
        /// </summary>
        internal static void DrawTabBar(
            SpriteBatch spriteBatch, ISkinTheme theme, IReadOnlyList<SongSelectionTab> tabs,
            SongSelectionTab activeTab, ITexture? tabIcons, IFont? font, Texture2D? whitePixel)
        {
            var origin = ResolveTabStripPosition(theme);
            float x = origin.X;
            float y = origin.Y;
            if (tabIcons != null)
            {
                for (int index = 0; index < tabs.Count; index++)
                {
                    var tab = tabs[index];
                    bool active = tab == activeTab;
                    const int size = SongSelectionUILayout.Tabs.IconSize;
                    var target = new Rectangle((int)x, (int)y, size, size);
                    var source = NeonIconCells.IconSource(SongSelectionNeonLayout.Tabs.For(tab).Icon);
                    tabIcons.Draw(spriteBatch, target, source, active ? Color.White : Color.White * 0.6f,
                        0f, Vector2.Zero, SpriteEffects.None, 0f);
                    if (active && whitePixel != null)
                        spriteBatch.Draw(whitePixel, new Rectangle(target.X, target.Bottom, size, SongSelectionUILayout.Tabs.UnderlineHeight),
                            ResolveTabColor(true, theme));
                    x += SongSelectionUILayout.Tabs.IconPitch;
                }
                return;
            }

            if (font == null)
                return;

            if (whitePixel != null)
            {
                float textHeight = font.MeasureString(SongSelectionTab.AllSongs.DisplayLabel()).Y;
                float endX = MeasureTabStripEndX(
                    tabs, x, label => font.MeasureString(label).X, iconStrip: false);
                spriteBatch.Draw(whitePixel, ResolveTabBackingBounds(origin, endX, textHeight),
                    SongSelectionUILayout.Tabs.BackingColor);
            }

            foreach (SongSelectionTab tab in tabs)
            {
                string label = tab.DisplayLabel();
                var color = ResolveTabColor(tab == activeTab, theme);

                font.DrawString(spriteBatch, label, new Vector2(x, y), color);

                var size = font.MeasureString(label);
                x += size.X + SongSelectionUILayout.Tabs.Spacing;
            }
        }

        private void DrawBackground(SpriteBatch spriteBatch)
        {
            var viewport = _game.GraphicsDevice.Viewport;

            // Draw DTXManiaNX authentic background graphics (Phase 3)
            DrawStageBackground(spriteBatch);
            DrawDTXManiaNXUIGraphics(spriteBatch, viewport);
        }

        private void DrawDTXManiaNXUIGraphics(SpriteBatch spriteBatch, Viewport viewport)
        {
            // Main background is now drawn by BaseStage
            // Draw fallback gradient if no background texture loaded
            if (!IsBackgroundReady)
            {
                DrawGradientBackground(spriteBatch, viewport);
            }

            if (!HeaderPanelsDrawnInFront)
                DrawHeaderFooterPanels(spriteBatch, viewport);
        }

        private bool HeaderPanelsDrawnInFront =>
            DrawsHeaderPanelsInFront(CurrentTheme) && !IsOverlayOpen;

        private void DrawHeaderFooterPanels(SpriteBatch spriteBatch, Viewport viewport)
        {
            // Draw header panel (5_header panel.png) at top
            if (_headerPanelTexture != null)
            {
                _headerPanelTexture.Draw(spriteBatch, Vector2.Zero);
            }

            // Draw footer panel (5_footer panel.png) at bottom
            if (_footerPanelTexture != null)
            {
                // Position footer panel at bottom of screen
                var footerY = viewport.Height - _footerPanelTexture.Height;
                _footerPanelTexture.Draw(spriteBatch, new Vector2(0, footerY));
            }
        }

        private void DrawGradientBackground(SpriteBatch spriteBatch, Viewport viewport)
        {
            var topColor = DTXManiaVisualTheme.SongSelection.BackgroundGradientTop;
            var bottomColor = DTXManiaVisualTheme.SongSelection.BackgroundGradientBottom;

            // Simple vertical gradient using multiple horizontal lines
            int height = viewport.Height;
            for (int y = 0; y < height; y += SongSelectionUILayout.Background.GradientLineSpacing)
            {
                float ratio = (float)y / height;
                var color = Color.Lerp(topColor, bottomColor, ratio);
                var lineRect = new Rectangle(0, y, viewport.Width, SongSelectionUILayout.Background.GradientLineSpacing);
                // Null white pixel throws in SpriteBatch.Draw as before.
                spriteBatch.Draw(_whitePixel, lineRect, color);
            }
        }

        #endregion

        #region RenderTarget Management

        /// <summary>
        /// Initialize graphics resources needed by the stage.
        /// Overridable for unit testing.
        /// </summary>
        protected virtual void InitializeGraphicsResources()
        {
            InitializeSpriteBatch();
            _resourceManager = _game.ResourceManager;

            // HPA-796: acquire the cached white pixel once per activation from the
            // ResourceManager cache (survives skin switches) instead of allocating a
            // private 1×1 texture.
            _whitePixelResource = _resourceManager.CreateTextureFromColor(Color.White);
            _whitePixel = _whitePixelResource?.Texture;
        }

        /// <summary>Creates the stage sprite batch; headless stage tests skip only this device object.</summary>
        protected virtual void InitializeSpriteBatch()
        {
            _spriteBatch = new SpriteBatch(_game.GraphicsDevice);
        }

        /// <summary>
        /// Initialize stage-level RenderTarget for shared use by UI components
        /// </summary>
        protected virtual void InitializeStageRenderTargets()
        {
            // Create a single RenderTarget for all stage operations using RenderTargetManager.
            // Size should be large enough to accommodate all UI components.
            _stageRenderTarget = _game.GraphicsManager.RenderTargetManager
                .GetOrCreateRenderTarget("SongSelectionStage_Main", 1024, 1024);
        }

        /// <summary>
        /// Cleanup stage RenderTarget
        /// </summary>
        private void CleanupStageRenderTargets()
        {
            if (_stageRenderTarget == null)
            {
                return;
            }

            // Use RenderTargetManager to properly dispose RenderTarget
            _game.GraphicsManager.RenderTargetManager.RemoveRenderTarget("SongSelectionStage_Main");
            _stageRenderTarget = null;
        }

        /// <summary>
        /// Load navigation sound for song list movement (same as TitleStage)
        /// </summary>
        private void LoadNavigationSound()
        {
            try
            {
                // Load DTXMania-style cursor move sound (same as TitleStage)
                _cursorMoveSound = _resourceManager.LoadSound(SoundPath.CursorMove);
            }
            catch (Exception)
            {
                _cursorMoveSound = null;
            }

            try
            {
                // Load now loading sound for song selection
                _gameStartSound = _resourceManager.LoadSound(SoundPath.NowLoading);
            }
            catch (Exception)
            {
                try
                {
                    // Fallback to decide sound if Now loading.ogg doesn't work
                    _gameStartSound = _resourceManager.LoadSound(SoundPath.Decide);
                }
                catch (Exception)
                {
                    _gameStartSound = null;
                }
            }
        }

        #endregion

        #region Preview Sound Management

        /// <summary>
        /// Request the preview sound for the selected song. Only the path is built
        /// here; the file is read and decoded off the update thread once the cursor
        /// rests (HPA-1224). MP3 previews decode through the bundled FFmpeg runtime.
        /// </summary>
        private void LoadPreviewSound(SongListNode selectedNode)
        {
            // While its delete runs the song's preview does not start (spec §3).
            if (BlocksDeletedSong(selectedNode))
                return;

            // A not-downloaded Latest songs row asks the online library after the rest
            // wait; a song without a preview stops any previous one and stays silent.
            if (selectedNode != null && SongGroupBuilder.IsOnlineListRow(selectedNode))
            {
                if (selectedNode.OnlineSong is { } onlineSong)
                    _previewController.RequestOnlinePreview(onlineSong);
                else
                    _previewController.Stop();
                return;
            }

            if (selectedNode?.DatabaseChart?.PreviewFile == null || string.IsNullOrEmpty(selectedNode.DatabaseChart.PreviewFile))
            {
                return;
            }

            try
            {
                string chartPath = selectedNode.DatabaseChart.FilePath;
                string? chartDirectory = Path.GetDirectoryName(chartPath);
                // A null directory comes from a null chart path or a root path; Path.Combine
                // then throws ArgumentNullException as before and the surrounding catch resets
                // the preview state.
                string previewPath = Path.Combine(chartDirectory!, selectedNode.DatabaseChart.PreviewFile);

                // Absolute path, so the load bypasses the skin-based path resolution.
                _previewController.RequestPreview(Path.GetFullPath(previewPath));
            }
            catch (Exception)
            {
                // Clear any previous preview and pending request.
                _previewController.Stop();
            }
        }

        /// <summary>
        /// Play cursor move sound for navigation (same as TitleStage)
        /// </summary>
        private void PlayCursorMoveSound()
        {
            try
            {
                _cursorMoveSound?.Play(SongSelectionUILayout.Audio.NavigationSoundVolume);
            }
            catch (Exception)
            {
                // Cursor sound failed, continue
            }
        }

        /// <summary>
        /// Play game start sound when selecting a song (same as TitleStage)
        /// </summary>
        private void PlayGameStartSound()
        {
            try
            {
                _gameStartSound?.Play(SongSelectionUILayout.Audio.GameStartSoundVolume);
            }
            catch (Exception)
            {
                // Cursor sound failed, continue
            }
        }

        private static void ReleaseManagedSound(ref ISound? sound)
        {
            sound?.RemoveReference();
            sound = null;
        }

        #endregion

        #region Scroll Speed

        private void OnScrollSpeedChanged(object? sender, ScrollSpeedChangedEventArgs e)
        {
            // Label re-renders each frame from current config; nothing to do here today.
            // Hook kept for symmetry with PerformanceStage and to make future caching trivial.
        }

        #endregion

        #region Tab Switching

        /// <summary>
        /// Cycles to the next tab. Invoked by the Tab key and the Floor Tom pad (wired
        /// in the input-handling path); tab state, loads and refresh requests are the
        /// tabs owner's, sounds stay here.
        /// </summary>
        private void SwitchToNextTab() => SwitchToTab(_tabs.NextTab());

        private void SwitchToTab(SongSelectionTab tab)
        {
            _tabs.SwitchToTab(tab);
            _folderActivatedTime = null;
            PlayCursorMoveSound();
        }

        #endregion

        #region Bookmark Toggle

        /// <summary>
        /// Toggles the bookmark on the highlighted song (stage input policy: only a
        /// selected song node qualifies; the flag flip, persistence, reconciliation and
        /// row removal are the tabs owner's). No-op for non-song nodes.
        /// </summary>
        private void ToggleBookmarkForSelectedSong()
        {
            var node = _songListDisplay?.SelectedSong;
            if (node == null || node.Type != NodeType.Score)
                return;

            if (_tabs.ToggleBookmark(node))
                PlayCursorMoveSound();
        }

        #endregion

        #region Chart Author Window

        // 'E' opens the window. Polled raw like B, so injected keys count. A key the player gave
        // a system command in Config only does that.
        private void DetectAuthorKey()
        {
            if (_inputManager == null || IsOverlayOpen
                || !_inputManager.IsKeyPressed((int)Keys.E)
                || _inputManager.GetKeyMappingSnapshot().ContainsKey(Keys.E))
            {
                return;
            }

            // Never on a row the player is leaving, or on a song that is not downloaded.
            if (_songListDisplay.IsScrolling || _tabs.TabListNeedsRefresh)
                return;

            var row = _songListDisplay.SelectedSong;
            if (row == null || SongGroupBuilder.IsOnlineListRow(row))
                return;

            var target = row.Type == NodeType.Score ? _intake.FindLibrarySong(row) : row;
            if (target != null && _intake.AppliedSnapshot is { } library
                && ChartAuthorTarget.ListFor(target, library) is { Count: > 0 } targets)
            {
                OpenAuthorWindow(new ChartAuthorWindow(targets, library.RootSongs, Authors));
            }
        }

        private void OpenAuthorWindow(ChartAuthorWindow window)
        {
            if (_game.SongAuthorStore?.CanSave != true)
                window.Message = ChartAuthorWindow.CannotSaveMessage;
            _authorWindow = window;
            if (_nxAuthorWindow != null)
                _nxAuthorWindow.Window = window;
            if (_textInputSource != null)
                _textInputSource.TextInput += OnAuthorTextInput;
            PlayCursorMoveSound();
        }

        private void CloseAuthorWindow()
        {
            RemoveAuthorWindow();
            ForgetEarlierInput();
        }

        private void RemoveAuthorWindow()
        {
            _authorWindow = null;
            if (_nxAuthorWindow != null)
                _nxAuthorWindow.Window = null;
            if (_textInputSource != null)
                _textInputSource.TextInput -= OnAuthorTextInput;
        }

        private void OnAuthorTextInput(object? sender, TextInputEventArgs e) => _authorWindow?.Type(e.Character);

        // The text field always has the focus, so a key with a remapped command only types.
        // Arrows, Tab, Enter, Escape and pads type nothing and work the window.
        private void HandleAuthorWindowInput(ChartAuthorWindow window)
        {
            bool Pressed(Keys key) => _inputManager!.IsKeyPressed((int)key);
            bool Hit(InputCommandType command) => _inputManager!.IsPadCommandPressed(command);

            window.UpdateOpeningKey(_inputManager!.IsKeyDown((int)Keys.E));
            if (Pressed(Keys.Back))
                window.Backspace();
            if (Pressed(Keys.Left))
                window.ChangeTarget(-1);
            if (Pressed(Keys.Right))
                window.ChangeTarget(+1);
            if (Pressed(Keys.Up) || Hit(InputCommandType.MoveUp))
                window.MoveHighlight(-1);
            if (Pressed(Keys.Down) || Pressed(Keys.Tab) || Hit(InputCommandType.MoveDown))
                window.MoveHighlight(+1);

            bool close = Pressed(Keys.Escape) || Hit(InputCommandType.Back);
            // Alt+Enter switches between window and fullscreen.
            bool altDown = _inputManager.IsKeyDown((int)Keys.LeftAlt) || _inputManager.IsKeyDown((int)Keys.RightAlt);
            bool pick = (Pressed(Keys.Enter) && !altDown) || Hit(InputCommandType.Activate);
            if (_sampledMouseClick is { } click)
            {
                var areas = _neonView != null
                    ? SongSelectionNeonLayout.AuthorWindow.GetAreas(
                        window.VisibleRowCount, window.Message != null, window.HasSeveralTargets)
                    : SongSelectionUILayout.AuthorWindow.GetAreas(window.VisibleRowCount, window.HasSeveralTargets);
                if (areas.Close?.Contains(click) == true)
                    close = true;
                else if (areas.PreviousTarget?.Contains(click) == true)
                    window.ChangeTarget(-1);
                else if (areas.NextTarget?.Contains(click) == true)
                    window.ChangeTarget(+1);
                else if (areas.Rows.ToList().FindIndex(row => row.Contains(click)) is >= 0 and var row)
                {
                    window.Highlight(window.FirstVisibleRow + row);
                    pick = true;
                }
            }

            if (close)
                CloseAuthorWindow();
            else if (pick)
                SaveAuthor(window);
        }

        private void SaveAuthor(ChartAuthorWindow window)
        {
            // By author keeps its place, also while another tab shows. The rows of its open
            // folder are needed as they were, so a library change is taken over first.
            var byAuthor = _builtTabs[SongSelectionTab.ByAuthor];
            var oldRows = byAuthor.Browse.CapturePath().Count > 0 && GetBrowse(byAuthor).IsInFolder
                ? byAuthor.Browse.CurrentList
                : null;

            var store = _game.SongAuthorStore;
            if (store == null || !store.TrySave(window.Apply(store.Current)))
            {
                window.Message = store?.CanSave == true
                    ? ChartAuthorWindow.SaveFailedMessage
                    : ChartAuthorWindow.CannotSaveMessage;
                return;
            }

            CloseAuthorWindow();
            if (_listedTab == SongSelectionTab.ByAuthor)
                RememberRow();
            byAuthor.Browse.RebuildLater(byAuthor.Browse.CapturePath());
            if (oldRows != null)
            {
                _rememberedRows[SongSelectionTab.ByAuthor] = GetBrowse(byAuthor).IsInFolder
                    ? FindRemainingRow(
                        _rememberedRows.GetValueOrDefault(SongSelectionTab.ByAuthor),
                        oldRows,
                        byAuthor.Browse.CurrentList!)
                    // The folder is gone. Its last songs went to this author.
                    : GetStableSelectionIdentity(byAuthor.Browse.CurrentList!.FirstOrDefault(folder =>
                        folder.Group?.Key == SongGroupBuilder.AuthorKey(window.Highlighted.Name)));
            }

            if (_tabs.ActiveTab == SongSelectionTab.ByAuthor)
                ListActiveTab();
            InvalidateLatestRows();
        }

        /// <summary>
        /// The row itself if it is still there, else the next one that is, else the one before.
        /// The Back and Random rows are always there.
        /// </summary>
        private static string? FindRemainingRow(
            string? row, List<SongListNode> oldRows, List<SongListNode> newRows) =>
            SongSelectionCursorRule.RemainingRow(row, oldRows, newRows);

        #endregion

        #region Delete Prompt and Delete

        // 'Delete' opens the confirmation. Polled raw like E, so injected keys count. A key
        // the player gave a system command in Config only does that; Backspace stays Search
        // & Filter, so a Mac keyboard needs fn + Delete.
        private void DetectDeleteKey()
        {
            if (_inputManager == null || IsOverlayOpen || IsDeleteOwed
                || !_inputManager.IsKeyPressed((int)Keys.Delete)
                || _inputManager.GetKeyMappingSnapshot().ContainsKey(Keys.Delete))
            {
                return;
            }

            // Nothing opens while the library is loading (spec section 5): a scan or
            // another enumeration holds the slot. The execution-time busy check stays
            // in the library's DeleteSongAsync for a scan that starts after this.
            if (Library.IsEnumerationBusy)
                return;

            // Fail closed: without a usable face for the body, the shared prompt cannot
            // present the essential explanation, so no destructive confirmation is
            // offered (the serif fallback covers the face a skin is missing).
            if (_promptBodyFont == null && _promptBodyFallbackFont == null)
                return;

            // Never on a row the player is leaving, or while rows are waiting — a tab
            // switch earlier in this update included — and never on a song that is not
            // downloaded.
            if (_songListDisplay.IsScrolling || _tabs.TabListNeedsRefresh)
                return;

            var row = _songListDisplay.SelectedSong;
            if (row == null || row.Type != NodeType.Score || SongGroupBuilder.IsOnlineListRow(row))
                return;

            // The library's own song for the row, as the E key finds it: a level folder's
            // row knows only some of the charts, and a Recent or Bookmarks row can be old.
            var song = _intake.FindLibrarySong(row);
            if (song == null || _intake.AppliedSnapshot is not { } library)
                return;

            // Nothing opens on folders, Back, Random or a protected song: the plan is null
            // for songs outside the active roots and for the bundled songs folder, compared
            // by real on-disk location, and when the folder's real location cannot be read.
            var plan = new SongDeletion(library.ActiveRoots, Library.BundledSongsRoot)
                .CreatePlan(song, out bool rescanNeeded);
            if (plan == null)
            {
                if (rescanNeeded)
                    _pendingDeleteError = (SongDeletePrompt.ErrorTitle, SongDeletePrompt.RescanRequiredText);
                return;
            }

            OpenDeletePrompt(song, plan);
        }

        private void OpenDeletePrompt(SongListNode song, SongDeletionPlan plan)
        {
            var databaseSong = song.DatabaseSong;
            var songTitle = databaseSong?.Title ?? song.Title ?? "";
            var songArtist = databaseSong?.Artist ?? "";
            _deletePromptSong = song;
            _deletePromptPlan = plan;
            _deletePrompt = new ConfirmPrompt(
                SongDeletePrompt.Title,
                SongDeletePrompt.Message(
                    songTitle,
                    songArtist,
                    plan,
                    _promptBodyFont,
                    _promptBodyFallbackFont),
                SongDeletePrompt.ConfirmLabel,
                acceptPads: false,
                firstBodyLineFont: SongDeletePrompt.NameLineFont(
                    songTitle,
                    songArtist,
                    _promptBodyFont,
                    _promptBodyFallbackFont));
            _deletePrompt.Open();
            _deleteOverlayOpened?.Invoke(_deletePrompt);
            PlayCursorMoveSound();
        }

        private void CloseDeletePrompt()
        {
            _deletePrompt = null;
            _deletePromptSong = null;
            _deletePromptPlan = null;
            // What was pressed while it was open must not act on the list behind it.
            ForgetEarlierInput();
        }

        private void HandleDeletePromptInput(ConfirmPrompt prompt)
        {
            var result = prompt.Update(_inputManager, _sampledMouseClick, _sampledMouseClick != null);
            if (result == ConfirmPromptResult.None)
                return;

            var (song, plan) = (_deletePromptSong, _deletePromptPlan);
            CloseDeletePrompt();
            if (result == ConfirmPromptResult.Confirmed && song != null && plan != null)
                StartDelete(song, plan);
        }

        private void HandleDeleteErrorBoxInput(ConfirmPrompt box)
        {
            var result = box.Update(_inputManager, _sampledMouseClick, _sampledMouseClick != null);
            if (result == ConfirmPromptResult.None)
                return;

            _deleteErrorBox = null;
            ForgetEarlierInput();
        }

        /// <summary>
        /// Starts the confirmed delete: the preview stops — a playing one and one still
        /// loading — the prepared chart is cleared, and the library runs the delete off
        /// the update thread. The task belongs to the stage object, so leaving song select
        /// neither stops it nor skips the refresh (spec section 3).
        /// </summary>
        private void StartDelete(SongListNode song, SongDeletionPlan plan)
        {
            ClearPreparedPreviewState();
            _deletingSongIdentity = SongSelectionCursorRule.LocalSongIdentity(song);
            _deletingSongId = song.DatabaseSongId ?? song.DatabaseSong?.Id;
            _deleteStartedHierarchyVersion = Library.CurrentHierarchyVersion;
            _runningDelete = Task.Run(() => _deleteSongAsync == null
                ? Library.DeleteSongAsync(song, plan)
                : _deleteSongAsync(song, plan));
        }

        /// <summary>
        /// Takes a finished delete in. Harvested at the END of OnUpdate, so the delete's
        /// limits also hold in the update in which it ends (spec section 3). The identity
        /// stays until every outcome below has recorded its error and restriction from
        /// the same facts — no path clears the running delete and drops the facts.
        /// </summary>
        private void HarvestFinishedDelete()
        {
            var delete = _runningDelete;
            if (delete == null || !delete.IsCompleted)
                return;

            var songIdentity = _deletingSongIdentity;
            int? songId = _deletingSongId;
            var hierarchyVersionAtStart = _deleteStartedHierarchyVersion;

            SongLibraryDeleteResult? result = null;
            Exception? failure = null;
            try
            {
                result = delete.GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            _runningDelete = null;
            _deletingSongIdentity = null;
            _deletingSongId = null;
            _deleteStartedHierarchyVersion = -1;

            if (failure != null)
            {
                // Unexpected worker exception: nothing is known about the files or the
                // list. Surface it through the error box and restrict the song until a
                // newer hierarchy is shown (conservative); the tabs load again, whose
                // file checks drop rows whose files are gone.
                Logger.LogWarning(failure, "The song delete failed unexpectedly");
                RestrictSongUntilRebuilt(songIdentity, hierarchyVersionAtStart);
                ReloadTabsAfterDelete(songId);
                _pendingDeleteError = (SongDeletePrompt.ErrorTitle, SongDeletePrompt.RefreshFailedText);
                return;
            }

            // Status FIRST: the busy sentinel reports FilesChanged without having run.
            if (result!.Status == SongLibraryDeleteStatus.LibraryBusy)
            {
                // A scan held the slot: nothing was deleted and the list still shows
                // the song (spec section 3: the library reports that it is busy).
                Logger.LogWarning(
                    "The confirmed song delete could not run: the library is busy with a scan; nothing was deleted.");
                RearmOrdinaryPreviewAfterDelete(songIdentity);
                return;
            }

            // Every executed outcome reloads the tabs — FilesChanged too: the song's
            // files changed under the prompt, so the charts the tabs still offer can be
            // stale even though nothing was deleted by this delete.
            ReloadTabsAfterDelete(songId);

            // A completed delete is safe only once THIS stage has applied a newer
            // hierarchy. Until then the visible rows can still be the rolled-back
            // pre-delete hierarchy; that matters for partial failures too, because the
            // surviving charts may remain playable after the refresh. When a Config
            // reload already reached this stage, the prune inside the restriction
            // resolves it immediately.
            RestrictSongUntilRebuilt(
                songIdentity,
                result.HierarchyVersionBeforeRebuild ?? hierarchyVersionAtStart);

            if (!result.ListRefreshed)
            {
                // Preserve the known removal facts: only a Deleted outcome says the song
                // went; a failed delete or changed files say nothing about what is on
                // disk now, so they get the neutral refresh-failure text.
                _pendingDeleteError = (
                    result.Outcome == SongDeletionOutcome.Deleted
                        ? SongDeletePrompt.RefreshErrorTitle
                        : SongDeletePrompt.ErrorTitle,
                    result.Outcome == SongDeletionOutcome.Deleted
                        ? SongDeletePrompt.ListNotRefreshedText
                        : SongDeletePrompt.RefreshFailedText);
                return;
            }

            _pendingDeleteError = result.Outcome switch
            {
                SongDeletionOutcome.Failed => (SongDeletePrompt.ErrorTitle, SongDeletePrompt.FileErrorText(result.FileName ?? "")),
                SongDeletionOutcome.FilesChanged => (SongDeletePrompt.ErrorTitle, SongDeletePrompt.FilesChangedText),
                _ => null,
            };
            RearmOrdinaryPreviewAfterDelete(songIdentity);
        }

        /// <summary>
        /// Re-arms the selected song's ordinary rest-gated preview after the delete
        /// block ends. The harvest only does this for the song the delete ran on: a
        /// selection that moved to another song already owns the preview pipeline and
        /// must not be restarted. When the song is removed or still restricted,
        /// <see cref="LoadPreviewSound"/> keeps its own no-op answer.
        /// </summary>
        private void RearmOrdinaryPreviewAfterDelete(string? songIdentity)
        {
            if (songIdentity == null)
                return;

            var selected = _selectedSong ?? _songListDisplay?.SelectedSong;
            if (selected?.Type == NodeType.Score
                && StringComparer.Ordinal.Equals(SongSelectionCursorRule.LocalSongIdentity(selected), songIdentity))
            {
                LoadPreviewSound(selected);
            }
        }

        /// <summary>
        /// Drops one song's old rows from the Recent and Bookmarks tabs and starts their
        /// reloads: the song's old rows leave before the new rows arrive, because loading
        /// can be slow or fail (spec section 3).
        /// </summary>
        private void ReloadTabsAfterDelete(int? songId)
        {
            if (songId is > 0)
                _tabs.DropSongRows(songId.Value);
            _tabs.BeginRecentPlaysLoad();
            _tabs.RequestBookmarksRefresh();
        }

        /// <summary>
        /// The delete's error waits until no other overlay is open; if the player has left
        /// song select, it shows on the next visit. Pads can close it, because it decides
        /// nothing, and the button sits where CANCEL is with the focus.
        /// </summary>
        private void ShowPendingDeleteError()
        {
            if (_pendingDeleteError is not { } error || IsOverlayOpen)
                return;

            _pendingDeleteError = null;
            _deleteErrorBox = new ConfirmPrompt(
                error.Title,
                error.Message,
                SongDeletePrompt.ErrorButtonLabel,
                acceptPads: true,
                singleButton: true);
            _deleteErrorBox.Open();
            _deleteOverlayOpened?.Invoke(_deleteErrorBox);
            // What was pressed while it waited must not act on the list behind it.
            ForgetEarlierInput();
        }

        /// <summary>
        /// The delete limits for one song (spec section 3): while its delete is owed an
        /// update look, and until this stage applies a hierarchy newer than the one it
        /// had before the post-delete rebuild, the song cannot be started (also not by
        /// Random) and its preview does not start.
        /// </summary>
        private bool BlocksDeletedSong(SongListNode? row)
        {
            if (row == null || row.Type != NodeType.Score)
                return false;

            var identity = SongSelectionCursorRule.LocalSongIdentity(row);
            if (identity == null)
                return false;

            if (IsDeleteOwed && StringComparer.Ordinal.Equals(identity, _deletingSongIdentity))
                return true;

            if (!_deleteLimits.TryGetValue(identity, out long limitedHierarchyVersion))
                return false;

            if (_intake.AppliedSnapshot is not { } snapshot)
                return true;

            return snapshot.HierarchyVersion <= limitedHierarchyVersion;
        }

        /// <summary>
        /// Restricts one song until a newer hierarchy is shown: before that, what the
        /// list still offers is not known to match the post-delete disk. No-op without
        /// an identity.
        /// </summary>
        private void RestrictSongUntilRebuilt(string? songIdentity, long hierarchyVersionBeforeRebuild)
        {
            if (songIdentity == null)
                return;

            var hierarchyVersion = hierarchyVersionBeforeRebuild >= 0
                ? hierarchyVersionBeforeRebuild
                : Library.CurrentHierarchyVersion;
            if (_deleteLimits.TryGetValue(songIdentity, out long existingVersion))
                hierarchyVersion = Math.Max(hierarchyVersion, existingVersion);
            _deleteLimits[songIdentity] = hierarchyVersion;
            // A Config reload can already have been applied before a returning stage
            // harvests the delete: resolve against that snapshot immediately.
            PruneResolvedDeleteLimits();
        }

        /// <summary>
        /// Drops the delete restrictions superseded by the applied snapshot's newer
        /// hierarchy. Called after a successful reconciliation only; with no snapshot
        /// applied there is nothing to resolve against.
        /// </summary>
        private void PruneResolvedDeleteLimits()
        {
            if (_intake.AppliedSnapshot is not { } snapshot)
                return;

            foreach (var identity in _deleteLimits
                .Where(pair => snapshot.HierarchyVersion > pair.Value)
                .Select(pair => pair.Key)
                .ToArray())
            {
                _deleteLimits.Remove(identity);
            }
        }

        #endregion

        #region Pad Lane Hits and Quick Settings

        private void OnPadLaneHit(object? sender, DTXMania.Game.Lib.Input.LaneHitEventArgs e)
        {
            // Only real pads (not keyboard drum keys), and never under the search modal,
            // matching the Tab-key path (suppressed by HandleInput's modal early-return).
            if (!e.Button.IsPressed || DTXMania.Game.Lib.Input.KeyBindings.IsKeyboardButtonId(e.Button.Id))
                return;
            // HandleInput closes the guide later in this update. The Chart author window gets
            // its pads there too, as does the delete prompt (which pads never answer).
            if (_guideOpen || _authorWindow != null)
                return;
            if (_searchFilterModal != null && _searchFilterModal.IsOpen)
                return;
            if (_deletePrompt is { IsOpen: true })
                return;
            if (_deleteErrorBox is { IsOpen: true })
            {
                // Raw lanes with no menu command (snare, hi-hat, bass, floor tom,
                // left pedal) never reach ConfirmPrompt.Update. Only record the hit here:
                // HandleInput closes the box after the rest of this update's input exists,
                // so one pad hit cannot expose a same-frame Enter to the list behind it.
                _deleteErrorBoxPadDismissalPending = true;
                return;
            }

            HandlePadLaneHit(e.Lane);
        }

        /// <summary>
        /// Song-select pad actions on top of <see cref="DrumPadSystemKeys"/> (which covers
        /// up/down/enter/back), close to NX: every floor tom hit goes to the next tab like
        /// Tab, snare x2 opens Search &amp; Filter (NX's sort menu is on floor tom x2, which
        /// would catch quick tab switching), hi-hat x2 steps the difficulty up (it
        /// wraps, so there is no down), bass drum x2 opens or closes Quick Settings. While
        /// Quick Settings is open only bass drum x2 does anything here.
        /// </summary>
        private void HandlePadLaneHit(int lane)
        {
            bool quickSettingsOpen = _quickSettingsPopup?.IsOpen == true;
            // Every pad counts, so a hit on another pad in between breaks the pair.
            bool isDoubleHit = IsPadDoubleHit(lane);
            if (lane == FloorTomLaneIndex && !quickSettingsOpen)
            {
                SwitchToNextTab();
            }
            else if (lane == SnareLaneIndex && !quickSettingsOpen)
            {
                if (isDoubleHit)
                {
                    // Search lives on All Songs.
                    if (_tabs.ActiveTab != SongSelectionTab.AllSongs)
                        SwitchToTab(SongSelectionTab.AllSongs);
                    OpenSearchFilterModal();
                }
            }
            else if (lane == HiHatLaneIndex && !quickSettingsOpen)
            {
                if (isDoubleHit)
                    CycleDifficulty(1);
            }
            else if (lane == BassDrumLaneIndex && isDoubleHit)
            {
                if (quickSettingsOpen)
                    _quickSettingsPopup!.Close();
                else
                    OpenQuickSettings();
            }
        }

        /// <summary>
        /// True when this hit and the previous pad hit are the same pad within
        /// <see cref="PadDoubleHitWindowSeconds"/>. A completed double hit starts over, so a
        /// third hit does not fire again.
        /// </summary>
        private bool IsPadDoubleHit(int lane)
        {
            bool isDoubleHit = _lastDoubleHitPadLane == lane && IsWithinDoubleHitWindow(_lastDoubleHitPadTime);
            _lastDoubleHitPadLane = isDoubleHit ? -1 : lane;
            _lastDoubleHitPadTime = _elapsedTime;
            return isDoubleHit;
        }

        private bool IsWithinDoubleHitWindow(double? earlier) =>
            _elapsedTime - earlier is >= 0 and <= PadDoubleHitWindowSeconds;

        private void OpenQuickSettings()
        {
            if (_quickSettingsPopup == null || _configManager == null)
                return;

            _quickSettingsPlaySpeedAtOpen = _configManager.Config.PlaySpeedPercent;
            _quickSettingsPopup.Open(QuickSettingsPopup.CreateItems(
                _configManager,
                () => FfmpegRuntime.EnsureConfigured().IsAvailable));
            _inputManager?.ClearPendingCommands();
            PlayCursorMoveSound();
        }

        private void OnQuickSettingsClosed(object? sender, EventArgs e)
        {
            try
            {
                _configManager?.FlushPendingSave();
            }
            catch (Exception)
            {
            }

            int playSpeedPercent = SynchronizeActivePlaySpeed();
            if (playSpeedPercent != _quickSettingsPlaySpeedAtOpen && !_filterCriteria.IsEmpty)
            {
                // Played/unplayed filters read the scores for the active speed.
                RebuildFilteredView();
                if (_tabs.ActiveTab == SongSelectionTab.AllSongs)
                    PopulateSongListForCurrentMode(_songListDisplay.SelectedSong);
            }
            _statusPanel?.UpdateSongInfo(_selectedSong, _currentDifficulty, playSpeedPercent);
            _playHistoryPanel?.UpdateSongInfo(_selectedSong, _currentDifficulty, playSpeedPercent);
            ForgetEarlierInput();
        }

        private void SubscribePadLaneHits()
        {
            if (_inputManager != null)
            {
                // Defensive: remove before adding so re-Activate never double-subscribes.
                _inputManager.OnLaneHit -= OnPadLaneHit;
                _inputManager.OnLaneHit += OnPadLaneHit;
            }
        }

        private void UnsubscribePadLaneHits()
        {
            if (_inputManager != null)
            {
                _inputManager.OnLaneHit -= OnPadLaneHit;
            }
        }

        #endregion

        #region Handle Activate Input

        /// <summary>
        /// Handle the Activate input (Enter, CY or RD). Like NX, one Activate on a song starts
        /// it at the selected difficulty; on a box or back box it navigates.
        /// </summary>
        private void HandleActivateInput()
        {
            // The list is waiting to be repopulated (a tab switch earlier in this frame, a
            // Recent/Bookmarks load landing, or an un-bookmark on the Bookmarks tab), so the
            // selection may be stale; one Activate must not start that song.
            if (_tabs.TabListNeedsRefresh)
                return;

            if (VisibleFilteredView != null && _songListDisplay?.SelectedSong?.Type != NodeType.Score)
            {
                // Filter is active; only Score nodes are valid targets in flat mode.
                return;
            }

            // A folder opens on its Back row and leaving selects the folder, so a double hit
            // (or a pad that triggers twice) would undo itself.
            if (_selectedSong?.Type is NodeType.BackBox or NodeType.Box
                && IsWithinDoubleHitWindow(_folderActivatedTime))
            {
                return;
            }

            if (_selectedSong != null && HandleSongActivation(_selectedSong))
                _folderActivatedTime = _elapsedTime;
        }

        #endregion

        #region Telemetry

        public void PopulateTelemetry(GameTelemetrySnapshot telemetry)
        {
            ArgumentNullException.ThrowIfNull(telemetry);

            // Read once: the game API asks from its own thread while the selection can move.
            var selected = _selectedSong;
            telemetry.SelectedSongTitle = selected?.DisplayTitle ?? selected?.Title;
            telemetry.SelectedDifficulty = _currentDifficulty;
            telemetry.SongSelectTab = _tabs.ActiveTab.ToString();
            telemetry.SongSelectFolder = _openFolder?.Title;
            var chart = selected.GetCurrentDifficultyChart(_currentDifficulty);
            telemetry.SelectedChartLevel = chart?.DrumLevel > 0
                ? ChartLevelFormatter.ToHundredths(chart.DrumLevel, chart.DrumLevelDec) / 100.0
                : null;
            telemetry.SelectedChartAuthor = GetSongAuthor(selected);
            var config = _configManager?.Config ?? _game?.ConfigManager?.Config;
            telemetry.PlaySpeedPercent = PlaySpeedRange.SnapAndClamp(
                config?.PlaySpeedPercent ?? PlaySpeedRange.Default);
            telemetry.PitchSemitones = PitchRange.SnapAndClamp(
                config?.PitchSemitones ?? PitchRange.Default);
            telemetry.PlaybackProfileFrozen = false;
            telemetry.PreparedChartIdentity = _preparedChartSelection?.TelemetryIdentity;
            telemetry.PreparedPreviewState = _previewController.PreparedState.ToString();
            telemetry.PreparedPreviewElapsedMs = _previewController.PlayedMs;
            telemetry.PreparedPreviewDurationMs = _previewController.PreparedDurationMs;
            telemetry.SelectedPreviewImageReady = _previewImagePanel?.IsPreviewImageSettled ?? true;
            telemetry.LatestSongCount = _onlineList?.Songs.Count;
            telemetry.SelectedSongDownloaded = _tabs.ActiveTab == SongSelectionTab.LatestSongs
                && selected?.OnlineSong != null
                    ? !SongGroupBuilder.IsOnlineListRow(selected)
                    : null;
        }

        #endregion

        // Internal helper for tests (InternalsVisibleTo)
        internal static bool DefaultFilterCriteriaIsEmpty() =>
            SongFilterCriteria.Default.IsEmpty;

        public static int ClampSelectionIndex(SongListNode? previousSelected, System.Collections.Generic.IReadOnlyList<SongListNode>? newList)
        {
            if (newList == null || newList.Count == 0) return 0;
            if (previousSelected == null) return 0;
            for (int i = 0; i < newList.Count; i++)
            {
                if (ReferenceEquals(newList[i], previousSelected))
                    return i;
            }
            return 0;
        }

        // Breadcrumb filter summary helpers
        public static string SummarizeFilter(SongFilterCriteria c)
        {
            if (c.IsEmpty) return "";

            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(c.SearchQuery))
                parts.Add($"\"{c.SearchQuery}\"");

            string? levelPart = FormatLevel(c.MinLevel, c.MaxLevel);
            if (levelPart != null) parts.Add(levelPart);

            if (c.PlayedStatus != PlayedStatus.All)
                parts.Add(c.PlayedStatus.ToString());

            string? sortPart = FormatSort(c.SortBy, c.SortDescending);
            if (sortPart != null) parts.Add(sortPart);

            return "Filtered: " + string.Join(" | ", parts);
        }

        private static string? FormatLevel(int? min, int? max)
        {
            if (min is null && max is null) return null;
            if (min is not null && max is not null)
            {
                // Normalize inverted ranges to match the filter service behavior
                int lo = min.Value, hi = max.Value;
                if (lo > hi) (lo, hi) = (hi, lo);
                return $"Lv {lo}-{hi}";
            }
            if (min is not null) return $"Lv {min}+";
            return $"Lv <={max}";
        }

        private static string? FormatSort(SongSortCriteria by, bool desc)
        {
            // Default sort (Title ascending) is omitted from the summary
            if (by == SongSortCriteria.Title && !desc) return null;
            char arrow = desc ? 'v' : '^';
            return $"{by}{arrow}";
        }

    }

    #region Enums

    /// <summary>
    /// Song selection stage phases
    /// </summary>
    public enum SongSelectionPhase
    {
        Inactive,
        FadeIn,
        Normal,
        FadeOut
    }

    #endregion

}
