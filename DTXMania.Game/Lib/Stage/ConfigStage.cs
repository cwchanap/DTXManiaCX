using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.Stage.KeyAssign;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Utilities;
using DTXMania.Game.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// NX-style master-detail configuration stage: a left category menu (System / Drums / Exit),
    /// a right per-category item list, a description panel, and header/footer panels. Reads
    /// <see cref="IConfigManager.Config"/> as the single source of truth; every edit applies
    /// immediately through the typed setters and marks a deferred save dirty. Back/Exit flushes
    /// the pending save and leaves — there is no working copy. Two focus states mirror the NX
    /// bFocusIsOnMenu pattern.
    /// </summary>
    public class ConfigStage : BaseStage, IStageTelemetryProvider
    {
        /// <summary>The setting that opens the Drum Mapping screen.</summary>
        internal const string DrumKeyMappingName = "Drum Key Mapping";

        /// <summary>Stands in the value column of a setting that opens or starts something.</summary>
        internal const string OpensMarker = ">";

        #region Private Fields

        // NullLogger until OnActivate swaps in the game's factory. Lets reflection-based tests
        // (which skip OnActivate) exercise the helpers without NullReferenceException, while real
        // runtime gets structured logging that survives Release builds (Debug.WriteLine is
        // [Conditional("DEBUG")] and compiles out in Release).

        private IConfigManager _configManager;
        private readonly Func<FfmpegRuntimeAvailability> _ffmpegAvailabilityProvider;
        private SkinManager? _skinManager;
        // Disambiguated skin options (path + label) captured during
        // SetupConfigItems. Used to build the dropdown and to resolve the
        // current skin's displayed label, so a custom skin whose leaf name
        // collides with "Default" still shows its disambiguated label (e.g.
        // "Default (System)") rather than the bare colliding label.
        private IReadOnlyList<SkinManager.SkinOption> _skinOptions = Array.Empty<SkinManager.SkinOption>();
        // Full path of the active skin when it lives outside the discovered system
        // skins (e.g. a dev-preview checkout). Captured during SetupConfigItems so
        // SwitchSkin can re-select it by path after the player switches away —
        // SwitchToSystemSkin only resolves names from the discovered system set.
        private string? _externalSkinPath;
        // Dropdown label for the external skin (may be disambiguated when a system
        // skin shares the same leaf name).
        private string? _externalSkinLabel;
        // The Skin dropdown item, captured so SwitchSkin can resync its private
        // index to the still-effective skin when a switch is rejected. Without
        // this, DropdownConfigItem.NextValue advances the index before the
        // switch attempt and a failure leaves the index on the rejected option
        // while GetCurrentSkinName still reports the old skin, so the next
        // left/right action starts from the wrong entry.
        private DropdownConfigItem? _skinDropdown;
        private const int SystemCategory = 0;
        private const int DrumsCategory = 1;
        private List<ConfigCategory> _categories = new();
        private int _currentCategoryIndex = 0;
        private bool _focusOnMenu = true;

        // Whether the player has had a Drums setting focused since the screen opened.
        private bool _drumsVisited;

        // HPA-1120 value edit mode: while true, Up/Right step the selected value forward and
        // Down/Left step it back (drum pads have no Left/Right arrows); Enter/Escape commit.
        private bool _editingValue;

        // Ruling R5′: the HTTP-thread telemetry provider must never touch live getters or
        // collections (item getters read AutoPlayLanes, a HashSet the game thread mutates).
        // The update thread publishes one immutable snapshot per normal update and
        // PopulateTelemetry is a pure copy of it.
        private sealed record ConfigTelemetryState(string? ItemName, string? ValueText, bool Editing);
        private volatile ConfigTelemetryState? _telemetryState;

        // Eased scroll position (fractional item index currently at the focus row). Tracks the
        // selected item; snaps on a wrap/jump so last<->first never scrolls the whole list.
        private double _itemScroll;

        private KeyboardState _previousKeyboardState;
        private KeyboardState _currentKeyboardState;

        private SystemKeyAssignPanel? _systemPanel;
        private SongFolderPanel? _songFolderPanel;
        private IConfigOverlayPanel? _activePanel;
        private readonly Func<IFolderPickerService> _folderPickerServiceFactory;
        private IFolderPickerService? _songFolderPicker;

        private SpriteBatch? _spriteBatch;
        private Texture2D? _whitePixel;

        // HPA-796: the stage's cached white pixel (ITexture) acquired once per activation;
        // _whitePixel above is its borrowed raw texture.
        private ITexture? _whitePixelResource;
        private IFont? _font;
        private IFont? _boldFont;
        // Optional themed body faces ("Config.Font*"/"Config.BoldFont*"); null
        // keeps _font/_boldFont — the NotoSerifJP CJK fallback — for every
        // string, and per-string coverage falls back to it as well. All four
        // roles share the LoadThemedFonts/ReleaseThemedFonts lifecycle pair so
        // a live skin switch reselects the serif fallback too.
        private IFont? _bodyFont;
        private IFont? _bodyBoldFont;
        private IResourceManager? _resourceManager;

        // Serif fallback pair spec, shared by activation and skin-switch reloads.
        private const string FallbackFontFamily = "NotoSerifJP";
        private const int FallbackFontSize = 14;

        // The CX Neon screen (DTXCX-91) while the skin's theme asks for it and all its files
        // loaded; null means the classic layout below draws. Released with the skin textures.
        private NeonConfigView? _neonView;

        private ITexture? _backgroundTexture;
        private ITexture? _itemBarTexture;
        private ITexture? _menuPanelTexture;
        private ITexture? _menuCursorTexture;
        private ITexture? _headerPanelTexture;
        private ITexture? _footerPanelTexture;
        private ITexture? _itemBoxTexture;
        private ITexture? _itemBoxCursorTexture;
        private ITexture? _descriptionPanelTexture;

        // Scissor state for clipping the scrolling item list to the item column envelope
        // (item box plus the selection cursor's left overhang) within the board's vertical
        // band. A row stays visible while its box merely intersects the header→footer band,
        // so rows near the top or bottom of the scroll extend past the board edges; without
        // clipping that overflow draws on the bare background above the header / below the
        // footer, and an unbounded horizontal clip would let item ink bleed into the menu,
        // divider and help columns. Reopening the item-list batch with this rasterizer
        // (ScissorTestEnable) confines the rows to the envelope so they slide under the
        // board frame instead of spilling. Created in InitializeGraphics; null in headless
        // tests where the clip hooks are overridden to no-ops.
        private RasterizerState? _itemClipRasterizer;
        private Rectangle _savedScissorRectangle;
        // True between ApplyScissorRectangle and RestoreScissorRectangle. Guards against an
        // unpaired Restore (subclass misuse) restoring the default {0,0,0,0} rectangle.
        private bool _scissorSaved;

        // Light text reads on the dark NX config background.
        private static readonly Color LightText = new(235, 238, 248);
        // Value text sits on the itembox's white right cell, so it must be dark.
        private static readonly Color ValueDarkText = new(24, 24, 32);
        // Selected name / nav marker sit on a dark cell -> bright warm highlight.
        private static readonly Color SelectedNameText = new(255, 238, 120);
        // Value edit box fill (HPA-1120): near-black backing behind the framed value.
        private static readonly Color ValueEditBoxFill = new(8, 10, 22, 230);
        // Selected value sits on the white cell -> dark warm highlight (readable on white).
        private static readonly Color SelectedValueText = new(168, 52, 0);
        // Selected menu label fallback for unthemed NX skins whose cursor bar is light.
        // Themed skins resolve via Config.SelectedMenuText or UI.Accent.
        private static readonly Color SelectedMenuText = new(36, 24, 72);

        private static Color ResolveThemedColor(ISkinTheme theme, string specificKey, string paletteKey, Color fallback) =>
            theme.GetColor(specificKey, theme.GetColor(paletteKey, fallback));

        /// <summary>
        /// Resolves the item value text color against the active skin theme. The NX defaults
        /// assume the itembox art's white value cell; skins with dark value cells (CX Neon)
        /// override via Theme.ini — the specific Config.* key wins, then the generic palette
        /// token, then the NX default so themeless skins stay byte-identical.
        /// </summary>
        internal static Color ResolveValueColor(bool selected, ISkinTheme theme) => selected
            ? ResolveThemedColor(theme, "Config.SelectedValueText", "UI.Accent", SelectedValueText)
            : ResolveThemedColor(theme, "Config.ValueText", "UI.TextPrimary", ValueDarkText);

        /// <summary>
        /// X of the vertical separator strip (4_item bar.png) between the menu and item
        /// columns: "Config.ItemBarX" → the derived in-board divider column. Custom skins
        /// may still park it off-screen (negative X) or nudge it; the board band always
        /// comes from <see cref="ConfigUILayout.ItemBarRect"/>.
        /// </summary>
        internal static int ResolveItemBarX(ISkinTheme theme) =>
            theme.GetInt("Config.ItemBarX", ConfigUILayout.ItemBarRect.X);

        /// <summary>Resolves selected category text from the skin, palette, or NX fallback.</summary>
        internal static Color ResolveSelectedMenuTextColor(ISkinTheme theme) =>
            ResolveThemedColor(theme, "Config.SelectedMenuText", "UI.Accent", SelectedMenuText);

        // Description title sits on the panel's white upper region in NX -> dark fallback text.
        // Themed skins can supply a specific color or a light primary palette color.
        private static readonly Color DescriptionTitleText = new(24, 24, 32);
        /// <summary>Resolves description title text from the skin, palette, or NX fallback.</summary>
        internal static Color ResolveDescriptionTitleTextColor(ISkinTheme theme) =>
            ResolveThemedColor(theme, "Config.DescriptionTitleText", "UI.TextPrimary", DescriptionTitleText);

        /// <summary>
        /// Optional body-text family: "Config.FontFamily", empty = the NotoSerifJP
        /// pair for every string (NX behavior). Strings the face cannot cover —
        /// arbitrary folder/skin names — fall back per string to that pair.
        /// </summary>
        internal static string ResolveBodyFontFamily(ISkinTheme theme) =>
            theme.GetString("Config.FontFamily", string.Empty);

        /// <summary>Point size for the body face: "Config.FontSize" → NX 14.</summary>
        internal static int ResolveBodyFontSize(ISkinTheme theme) =>
            theme.GetInt("Config.FontSize", 14);

        /// <summary>
        /// Optional bold body family: "Config.BoldFontFamily", empty = the
        /// regular body face when set, else the NotoSerifJP bold.
        /// </summary>
        internal static string ResolveBodyBoldFontFamily(ISkinTheme theme) =>
            theme.GetString("Config.BoldFontFamily", string.Empty);

        /// <summary>Point size for the bold body face: "Config.BoldFontSize" → NX 14.</summary>
        internal static int ResolveBodyBoldFontSize(ISkinTheme theme) =>
            theme.GetInt("Config.BoldFontSize", 14);
        private static readonly Color MenuCursorFallback = new(64, 96, 160, 180);
        private static readonly Color ItemCursorFallback = new(96, 96, 160, 180);
        private static readonly Color ImportStatusColor = new(180, 220, 255);

        // Dark fill behind the UI when the background art is unavailable, so the light text stays
        // legible (light-on-light was the failure mode to avoid).
        private static readonly Color FallbackBackgroundColor = new(18, 20, 34);

        // Semi-transparent panel stand-ins drawn when the NX skin art is missing, so each panel
        // region stays visually delimited and text remains legible without the texture.
        private static readonly Color PanelFallbackColor = new(28, 32, 54, 220);
        private static readonly Color ItemBoxFallbackColor = new(34, 40, 68, 200);

        // Inner board: dark translucent fill with a purple frame (matching the itembox border),
        // drawn over the background to contain the config content and keep it readable.
        private static readonly Color InnerBoardColor = new(8, 10, 22, 196);
        private static readonly Color InnerBoardBorderColor = new(74, 62, 150, 224);

        private string _importStatus = "";
        private string _songFolderStatus = "";
        private readonly ConfigSongOperationCoordinator _songOperationCoordinator = new();
        private readonly ISongLibraryReloadService _songLibraryReloadService;
        private readonly Func<IProgress<NxImportProgress>?, CancellationToken, Task<NxImportResult>> _nxImportAsync;
        private readonly Func<Task> _refreshSongListAsync;
        private readonly Func<CancellationTokenSource> _songOperationCtsFactory;
        private readonly Func<
            Func<Task<ConfigSongOperationCompletion>>,
            Task<ConfigSongOperationCompletion>> _backgroundSongOperationRunner;
        private readonly Func<Task, Action<Task>, Task>? _songOperationContinuationRegistrar;
        private CancellationTokenSource? _songOperationCts;
        private ActiveSongOperation? _activeSongOperation;

        #endregion

        #region Constructor

        public override StageType Type => StageType.Config;

        public ConfigStage(IStageGame game)
            : this(game, FfmpegRuntime.EnsureConfigured, FolderPickerServiceFactory.Create)
        {
        }

        internal ConfigStage(
            IStageGame game,
            Func<FfmpegRuntimeAvailability> ffmpegAvailabilityProvider)
            : this(game, ffmpegAvailabilityProvider, FolderPickerServiceFactory.Create)
        {
        }

        internal ConfigStage(
            IStageGame game,
            Func<FfmpegRuntimeAvailability> ffmpegAvailabilityProvider,
            Func<IFolderPickerService> folderPickerServiceFactory)
            : this(
                game,
                ffmpegAvailabilityProvider,
                folderPickerServiceFactory,
                new SongLibraryReloadService(game),
                // Lazy library resolution (HPA-801): the delegates capture the game
                // and resolve game.SongLibrary on execution, so constructors and
                // uninitialized test games never dereference the library.
                (progress, token) => NxImportAsync(game, progress, token),
                () => RefreshSongListFromDatabaseAsync(game),
                work => Task.Run(work),
                continuationRegistrar: null)
        {
        }

        internal ConfigStage(
            IStageGame game,
            Func<FfmpegRuntimeAvailability> ffmpegAvailabilityProvider,
            Func<IFolderPickerService> folderPickerServiceFactory,
            ISongLibraryReloadService songLibraryReloadService,
            Func<IProgress<NxImportProgress>?, CancellationToken, Task<NxImportResult>> nxImportAsync,
            Func<Task> refreshSongListAsync,
            Func<
                Func<Task<ConfigSongOperationCompletion>>,
                Task<ConfigSongOperationCompletion>> backgroundSongOperationRunner,
            Func<Task, Action<Task>, Task>? continuationRegistrar,
            Func<CancellationTokenSource>? songOperationCtsFactory = null)
            : base(game)
        {
            _configManager = game.ConfigManager ?? throw new InvalidOperationException("ConfigManager not found");
            _ffmpegAvailabilityProvider = ffmpegAvailabilityProvider
                ?? throw new ArgumentNullException(nameof(ffmpegAvailabilityProvider));
            _folderPickerServiceFactory = folderPickerServiceFactory
                ?? throw new ArgumentNullException(nameof(folderPickerServiceFactory));
            _songLibraryReloadService = songLibraryReloadService
                ?? throw new ArgumentNullException(nameof(songLibraryReloadService));
            _nxImportAsync = nxImportAsync
                ?? throw new ArgumentNullException(nameof(nxImportAsync));
            _refreshSongListAsync = refreshSongListAsync
                ?? throw new ArgumentNullException(nameof(refreshSongListAsync));
            _songOperationCtsFactory = songOperationCtsFactory ??
                (() => new CancellationTokenSource());
            _backgroundSongOperationRunner = backgroundSongOperationRunner
                ?? throw new ArgumentNullException(nameof(backgroundSongOperationRunner));
            _songOperationContinuationRegistrar = continuationRegistrar;
        }

        #endregion

        #region Library Operations

        /// <summary>
        /// Resolves the game-owned song library for NX import execution.
        /// Genuine library operations require a non-null instance (HPA-801): a
        /// game without a library fails the import clearly instead of falling
        /// back to a shared instance or reporting misleading success.
        /// </summary>
        private static async Task<NxImportResult> NxImportAsync(
            IStageGame game,
            IProgress<NxImportProgress>? progress,
            CancellationToken cancellationToken)
        {
            var library = ResolveLibrary(game);
            return await library.Scores.ImportNxScoresAsync(progress, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Resolves the game-owned song library for the post-import cache
        /// refresh (HPA-801 keeps <see cref="SongLibrary.RefreshSongListFromDatabaseAsync"/>).
        /// </summary>
        private static async Task RefreshSongListFromDatabaseAsync(IStageGame game)
        {
            var library = ResolveLibrary(game);
            await library.RefreshSongListFromDatabaseAsync().ConfigureAwait(false);
        }

        private static SongLibrary ResolveLibrary(IStageGame game) =>
            game.SongLibrary ?? throw new InvalidOperationException(
                "Config operations require the game-owned song library, but the game exposes none " +
                "(BaseGame.CreateLoadContentServices must construct it before the StageManager).");

        #endregion

        #region Stage Lifecycle

        protected override void OnActivate()
        {
            Logger.LogDebug("Activating Config Stage");

            InitializeGraphics();
            SetupConfigItems();
            InitializePanels();

            _currentCategoryIndex = 0;
            _focusOnMenu = true;
            _editingValue = false;
            _itemScroll = 0;

            // No snapshot from a previous activation survives: a reactivated stage reports
            // nulls until its first update publishes again.
            _telemetryState = null;

            // Clear any status left over from a previous visit. Any queued updates of
            // the previous activation's scope were dropped synchronously on deactivation,
            // so they can never resurface here.
            _importStatus = "";
            _songFolderStatus = "";

            // Drop stale operation state from a prior activation. Queued terminal
            // posts from its retired scope were dropped on deactivation, so without
            // this the fields would retain references to a superseded lease/CTS until
            // the next operation overwrites them. The prior operation's task
            // continuation still owns lease/CTS disposal, so clearing the handles
            // here does not leak.
            _activeSongOperation = null;
            _songOperationCts = null;

            // Baseline includes keys still held by injected input, so a key held across the
            // transition into Config doesn't read as a fresh press on the first update.
            _currentKeyboardState = InjectedKeyboardState.Merge(
                Keyboard.GetState(), default, _game.InputManager).Current;
            _previousKeyboardState = _currentKeyboardState;
        }

        protected override void OnUpdate(double deltaTime)
        {
            // Queued operation progress/terminal results are applied by the
            // BaseStage scope drain before this method runs (HPA-799).

            // Overlay panels edge-detect on these raw states, and GameApi/MCP keys are injected
            // into the shared input manager rather than the hardware keyboard, so fold them in here.
            (_currentKeyboardState, _previousKeyboardState) = InjectedKeyboardState.Merge(
                Keyboard.GetState(), _currentKeyboardState, _game.InputManager);

            // StageManager keeps updating Config through the 0.3s exit crossfade; drop all input
            // (panel update and HandleInput) so a late press can't flip a value after the display
            // apply that OnDeactivate would save. Scroll easing still runs so the list never
            // freezes mid-move.
            if (CurrentPhase == StagePhase.FadeOut)
            {
                UpdateItemScroll(deltaTime);
                return;
            }

            // Config owns Alt+Enter while active (HPA-1120): flip FullScreen through the typed
            // setter, deferred like the Fullscreen item, and consume the press so it never also
            // reaches Activate or the panel. ExitToTitle applies it with the other pending
            // screen edits in one display pass, so the live window never overwrites them.
            // The chord and panel branches fall through instead of returning early (ruling
            // R8), so every non-FadeOut update publishes the telemetry snapshot exactly once.
            var activeAtEntry = CurrentPhase != StagePhase.Inactive;
            if ((_currentKeyboardState.IsKeyDown(Keys.LeftAlt) || _currentKeyboardState.IsKeyDown(Keys.RightAlt)) &&
                _currentKeyboardState.IsKeyDown(Keys.Enter) &&
                !_previousKeyboardState.IsKeyDown(Keys.Enter))
            {
                _configManager.Set(ConfigSettings.FullScreen, !_configManager.Config.FullScreen);
            }
            else if (_activePanel?.IsActive == true)
            {
                _activePanel.Update(deltaTime, _currentKeyboardState, _previousKeyboardState);
            }
            else
            {
                HandleInput();
            }

            // A navigation item (Drum Key Mapping) completes its InstantTransition
            // synchronously inside the input branch: OnDeactivate — which clears the
            // telemetry snapshot — has already run when execution resumes here, and
            // republishing would resurrect the previous selection underneath it.
            if (activeAtEntry && CurrentPhase == StagePhase.Inactive)
                return;

            PublishTelemetryState();
            UpdateItemScroll(deltaTime);
        }

        // Ease the scroll position toward the selected item so it settles at the focus row.
        // A wrap or multi-row jump snaps instead of scrolling the whole list backward.
        private void UpdateItemScroll(double deltaTime)
        {
            if (_categories.Count == 0)
                return;

            var category = _categories[_currentCategoryIndex];
            double target = category.HasItems ? category.SelectedIndex : 0;
            double delta = target - _itemScroll;
            if (Math.Abs(delta) > 1.5)
            {
                _itemScroll = target;
                return;
            }

            double factor = Math.Min(1.0, deltaTime * 15.0);
            _itemScroll += delta * factor;
            if (Math.Abs(target - _itemScroll) < 0.01)
                _itemScroll = target;
        }

        protected override void OnDraw(double deltaTime)
        {
            var spriteBatch = _spriteBatch;
            if (spriteBatch == null)
                return;

            // The Neon view runs its own batches, so an open panel gets one after it.
            if (_neonView != null)
                DrawNeonScreen(_neonView, spriteBatch);

            BeginDrawFrame(spriteBatch);

            if (_neonView == null)
            {
                DrawConfigBackground(spriteBatch);
                DrawInnerBoard(spriteBatch);
                DrawItemBar(spriteBatch);
                DrawCategoryMenu(spriteBatch);
                DrawItemList(spriteBatch);
                DrawDescriptionPanel(spriteBatch);
                DrawHeaderFooter(spriteBatch);
                DrawImportStatus(spriteBatch);
            }

            if (_activePanel?.IsActive == true)
            {
                // Panel draws in the same scaled 1280x720 space as the rest of the stage, so it
                // receives the virtual dimensions (not the raw viewport) and centers within them.
                // Preferred role faces first (null keeps the panel on its
                // fallback params); the NotoSerifJP pair rides along so
                // arbitrary strings the body face cannot cover — folder and
                // skin names — still render readable glyphs.
                _activePanel.Draw(spriteBatch, _bodyFont, _bodyBoldFont, _whitePixel,
                    ConfigUILayout.ScreenWidth, ConfigUILayout.ScreenHeight,
                    _font, _boldFont);
            }

            EndDrawFrame(spriteBatch);
        }

        // A failure while drawing falls back to the classic layout in the same frame.
        private void DrawNeonScreen(NeonConfigView view, SpriteBatch spriteBatch)
        {
            if (_categories.Count == 0)
                return;

            try
            {
                DrawNeonViewCore(view, spriteBatch, NeonConfigContent.Create(
                    _categories, _currentCategoryIndex, _focusOnMenu, _editingValue, SongOperationStatus));
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "CX Neon config screen unavailable");
                ReleaseTextures();
                LoadSkinTextures();
                ArrangeDrumItems();
            }
        }

        [ExcludeFromCodeCoverage]
        internal virtual void DrawNeonViewCore(
            NeonConfigView view, SpriteBatch spriteBatch, NeonConfigContent content) =>
            view.Draw(spriteBatch, content);

        protected override void OnDeactivate()
        {
            Logger.LogDebug("Deactivating Config Stage");

            // StageManager reuses this instance and exposes it before OnActivate on re-entry;
            // an old snapshot must not survive the transition out.
            _editingValue = false;
            _telemetryState = null;

            CancelSongOperationForDeactivation();
            FlushPendingSaveSafely();

            _activePanel?.Deactivate();
            _activePanel = null;

            _skinManager?.Dispose();
            _skinManager = null;

            ReleaseThemedFonts();
            ReleaseTextures();

            // OnActivate allocates a fresh SpriteBatch/white-pixel each entry. Dispose them here
            // (symmetric with InitializeGraphics and the DrumConfigStage sibling) so a
            // Title→Config→Title round-trip doesn't leak one of each on every visit, since
            // StageManager reuses this instance.
            _spriteBatch?.Dispose();
            _spriteBatch = null;
            _whitePixelResource?.RemoveReference();
            _whitePixelResource = null;
            _whitePixel = null;
            _itemClipRasterizer?.Dispose();
            _itemClipRasterizer = null;

            _previousKeyboardState = default;
            _currentKeyboardState = default;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Logger.LogDebug("Disposing Config Stage resources");

                CancelSongOperationForDeactivation();

                if (_songFolderPicker is IDisposable disposableFolderPicker)
                    disposableFolderPicker.Dispose();
                _songFolderPicker = null;

                _whitePixelResource?.RemoveReference();
                _whitePixelResource = null;
                _whitePixel = null;
                _spriteBatch?.Dispose();
                _itemClipRasterizer?.Dispose();

                ReleaseThemedFonts();
                ReleaseTextures();

                _whitePixel = null;
                _spriteBatch = null;
                _itemClipRasterizer = null;
                _resourceManager = null; // shared game-wide instance; do NOT dispose
            }

            base.Dispose(disposing);
        }

        #endregion

        #region Initialization

        [ExcludeFromCodeCoverage]
        protected virtual void InitializeGraphics()
        {
            var graphicsDevice = _game.GraphicsDevice;
            _spriteBatch = new SpriteBatch(graphicsDevice);

            // CullMode.None so SpriteBatch quads are never winding-culled; ScissorTestEnable so the
            // item-list batch is clipped to the inner board (see _itemClipRasterizer). Built via the
            // CreateItemClipRasterizer seam so headless tests can assert ScissorTestEnable is set.
            _itemClipRasterizer = CreateItemClipRasterizer();

            _resourceManager = _game.ResourceManager;

            // HPA-796: acquire the cached white pixel once per activation; no private 1×1 texture.
            _whitePixelResource = _resourceManager.CreateTextureFromColor(Color.White);
            _whitePixel = _whitePixelResource?.Texture;

            LoadSkinVisuals();
        }

        /// <summary>
        /// Loads the look of the current skin: the CX Neon screen when the theme asks for it,
        /// else the classic textures. The themed fonts are for the pop-up panels too, which
        /// draw on top of either.
        /// </summary>
        private void LoadSkinVisuals()
        {
            // All four roles are (re)selected from the current theme in one
            // best-effort pass; draw paths skip text when no face is available.
            LoadThemedFonts();

            if (ConfigNeonLayout.UsesNeonLayout(_resourceManager!.CurrentTheme ?? SkinTheme.Empty))
                _neonView = NeonConfigView.TryCreate(_resourceManager, Logger);
            if (_neonView == null)
                LoadSkinTextures();
        }

        /// <summary>
        /// (Re)selects every Config font role from the CURRENT theme — the
        /// serif fallback pair plus the themed body faces. Called on
        /// activation and again after a successful live skin switch — the
        /// font cache is global (assets are not skin-evicted), so each role
        /// is a fresh LoadFont reference balanced by
        /// <see cref="ReleaseThemedFonts"/>. An empty family or a failed load
        /// leaves the role null; the body roles then keep the serif pair for
        /// every string.
        /// </summary>
        private void LoadThemedFonts()
        {
            ReleaseThemedFonts();
            var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;
            _font = TryLoadFont(FallbackFontFamily, FallbackFontSize, FontStyle.Regular);
            _boldFont = TryLoadFont(FallbackFontFamily, FallbackFontSize, FontStyle.Bold);
            _bodyFont = TryLoadFont(
                ResolveBodyFontFamily(theme), ResolveBodyFontSize(theme), FontStyle.Regular);
            _bodyBoldFont = TryLoadFont(
                ResolveBodyBoldFontFamily(theme), ResolveBodyBoldFontSize(theme), FontStyle.Bold);
        }

        private void ReleaseThemedFonts()
        {
            _font?.RemoveReference();
            _font = null;
            _boldFont?.RemoveReference();
            _boldFont = null;
            _bodyFont?.RemoveReference();
            _bodyFont = null;
            _bodyBoldFont?.RemoveReference();
            _bodyBoldFont = null;
        }

        /// <summary>
        /// Acquire one Config font role; an empty family, a failed load, or a
        /// font that is not the requested face (flagged default fallback or
        /// silent family substitution) yields null. Rejected owned references
        /// are released immediately rather than retained until deactivation.
        /// </summary>
        private IFont? TryLoadFont(string family, int size, FontStyle style)
        {
            if (family.Length == 0 || _resourceManager == null)
                return null;
            try
            {
                var font = _resourceManager.LoadFont(family, size, style);
                if (font != null
                    && (font.IsDefaultFontFallback || DisplayText.IsSubstitutedFontFamily(font, family)))
                {
                    font.RemoveReference();
                    return null;
                }
                return font;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Config font '{Family}' failed to load; keeping the serif face", family);
                return null;
            }
        }

        /// <summary>
        /// Whole-string face for one Config text run: the themed body face when
        /// the actual acquired font covers <paramref name="text"/>, else the
        /// NotoSerifJP role face. The bold slot prefers the bold body face, then
        /// the regular body face (one deliberate body face; emphasis stays on
        /// cursor/color), then the serif bold. Measure, truncate and ink all
        /// use the returned face.
        /// </summary>
        private IFont? SelectTextFont(string? text, bool bold) =>
            DisplayText.SelectFont(
                text,
                bold ? _bodyBoldFont ?? _bodyFont : _bodyFont,
                // The serif pair is a fallback CHAIN, not two isolated roles:
                // when one member was rejected (flagged default fallback or
                // silent substitution), the surviving serif member still
                // serves so Config labels never lose their floor to a single
                // missing Noto asset.
                bold ? _boldFont ?? _font : _font ?? _boldFont);

        /// <summary>
        /// Loads the stage's skin textures. Called from InitializeGraphics on activation and
        /// again after an in-stage skin switch (after ReleaseTextures) so the newly selected
        /// skin shows immediately. All skin art is best-effort; every draw is null-guarded
        /// with a fill/text fallback.
        /// </summary>
        private void LoadSkinTextures()
        {
            _backgroundTexture = TryLoadTexture(TexturePath.ConfigBackground);
            _itemBarTexture = TryLoadTexture(TexturePath.ConfigItemBar);
            _menuPanelTexture = TryLoadTexture(TexturePath.ConfigMenuPanel);
            _menuCursorTexture = TryLoadTexture(TexturePath.ConfigMenuCursor);
            _headerPanelTexture = TryLoadTexture(TexturePath.ConfigHeaderPanel);
            _footerPanelTexture = TryLoadTexture(TexturePath.ConfigFooterPanel);
            _itemBoxTexture = TryLoadTexture(TexturePath.ConfigItemBox);
            _itemBoxCursorTexture = TryLoadTexture(TexturePath.ConfigItemBoxCursor);
            _descriptionPanelTexture = TryLoadTexture(TexturePath.ConfigDescriptionPanel);
        }

        /// <summary>
        /// Load an optional skin texture, returning null when the asset is absent. ResourceManager
        /// never throws for a missing/invalid texture — it returns a 1x1 white fallback (see
        /// <see cref="ResourceManager.CreateFallbackTexture"/>), which would stretch a single texel
        /// over the panel and wash the screen white. A real asset is always larger than 1x1, so a
        /// 1x1 result is treated as "not present": the fallback is disposed and null is returned so
        /// each draw method takes its documented fallback-fill branch.
        /// </summary>
        /// <remarks>
        /// The 1x1 object returned for a missing asset is an <em>uncached</em> ManagedTexture created
        /// fresh by <see cref="ResourceManager.CreateFallbackTexture"/> (it is never added to the
        /// texture cache). <see cref="ManagedTexture.RemoveReference"/> deliberately does NOT
        /// auto-dispose at zero refs (unlike ManagedSound), so calling RemoveReference here would
        /// leak one GPU texture per missing asset on every Config re-entry / skin switch. Dispose it
        /// explicitly instead — the object is uncached and freshly created, so nobody else holds it.
        /// </remarks>
        private ITexture? TryLoadTexture(string path)
        {
            ITexture? texture = null;
            // InitializeGraphics assigns the manager before any skin texture load reaches this path.
            try { _resourceManager!.TryLoadTexture(path, out texture); }
            catch (Exception ex) { Logger.LogDebug(ex, "optional texture unavailable: {Path}", path); return null; }

            if (texture == null || texture.Width <= 1 || texture.Height <= 1)
            {
                Logger.LogDebug("optional texture unavailable (asset missing or 1x1 fallback): {Path}", path);
                texture?.Dispose();
                return null;
            }

            return texture;
        }

        private void ReleaseTextures()
        {
            _neonView?.Release();
            _neonView = null;
            _backgroundTexture?.RemoveReference();
            _backgroundTexture = null;
            _itemBarTexture?.RemoveReference();
            _itemBarTexture = null;
            _menuPanelTexture?.RemoveReference();
            _menuPanelTexture = null;
            _menuCursorTexture?.RemoveReference();
            _menuCursorTexture = null;
            _headerPanelTexture?.RemoveReference();
            _headerPanelTexture = null;
            _footerPanelTexture?.RemoveReference();
            _footerPanelTexture = null;
            _itemBoxTexture?.RemoveReference();
            _itemBoxTexture = null;
            _itemBoxCursorTexture?.RemoveReference();
            _itemBoxCursorTexture = null;
            _descriptionPanelTexture?.RemoveReference();
            _descriptionPanelTexture = null;
        }

        private void SetupConfigItems()
        {
            var resolutionItem = new DropdownConfigItem(
                "Screen Resolution",
                () => $"{_configManager.Config.ScreenWidth}x{_configManager.Config.ScreenHeight}",
                new[] { "1280x720", "1920x1080", "2560x1440", "3840x2160" },
                value =>
                {
                    var parts = value.Split('x');
                    if (parts.Length == 2 && int.TryParse(parts[0], out var width) && int.TryParse(parts[1], out var height))
                    {
                        _configManager.SetResolution(width, height);
                    }
                })
            { Description = "Sets the game window resolution." };

            var fullscreenItem = ConfigItemFactory.Create(
                ConfigSettings.FullScreen,
                _configManager);

            var vsyncItem = ConfigItemFactory.Create(
                ConfigSettings.VSyncWait,
                _configManager);

            var inputAdjustItem = ConfigItemFactory.Create(
                ConfigSettings.InputAdjustMs,
                _configManager);

            // BaseGame guarantees ResourceManager after LoadContent, before any stage activates,
            // so at runtime this branch always runs. Headless reflection tests may build the
            // items without a resource manager; they get the base menu without the Skin item.
            DropdownConfigItem? skinItem = null;
            if (_game.ResourceManager != null)
            {
                _skinManager?.Dispose();
                _skinManager = new SkinManager(_game.ResourceManager, _configManager.Config.SystemSkinRoot);
                // Build the dropdown from the disambiguated options so a custom
                // skin whose leaf collides with "Default" gets a distinct label
                // (e.g. "Default (System)") and remains selectable. Switching
                // back is resolved by the same labels via SwitchToSystemSkin.
                _skinOptions = _skinManager.GetAvailableSkinOptions();
                var availableSkinPaths = _skinOptions.Select(o => o.Path).ToList();
                var skinNames = _skinOptions
                    .Select(o => o.Name)
                    .Where(name => !string.IsNullOrEmpty(name))
                    .ToList();

                // Include the current skin when it lives outside the discovered system
                // skins (e.g. a dev-preview skin directory outside app-data). Detect
                // by comparing normalized full paths — not leaf names — so an external
                // skin whose leaf matches a system skin is still captured. Without
                // this, DropdownConfigItem defaults to index 0 while displaying the
                // external skin, so the first left/right action silently switches away
                // and the external skin cannot be re-selected from the dropdown.
                _externalSkinPath = null;
                _externalSkinLabel = null;
                var currentSkinPath = _game.ResourceManager.GetCurrentEffectiveSkinPath();
                var currentSkinName = GetCurrentSkinName();
                // A current path that doesn't validate on disk is only "current"
                // because ResourceManager falls back to the bundled root for asset
                // resolution — it isn't a real selectable skin. Treat it as known
                // so the dropdown doesn't offer a broken external entry that
                // SwitchToSkinPath would reject (e.g. an app-data System directory
                // that exists but lacks validation files while the bundled System
                // root is the discovered Default).
                var currentValidates = SkinManager.ValidateSkinPath(currentSkinPath);
                // Absolute paths: compare full paths so an external checkout that
                // shares a leaf name with a system skin is still treated as external.
                // Relative placeholders (e.g. mock "System/") fall back to leaf-name
                // membership so they do not spuriously look external.
                var isKnownSkin = !currentValidates
                    || IsSameSkinPath(currentSkinPath, availableSkinPaths)
                    || (!Path.IsPathRooted(currentSkinPath ?? string.Empty)
                        && !string.IsNullOrEmpty(currentSkinName)
                        && skinNames.Contains(currentSkinName, StringComparer.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(currentSkinName) && !isKnownSkin)
                {
                    var label = currentSkinName;
                    if (skinNames.Contains(currentSkinName, StringComparer.OrdinalIgnoreCase))
                    {
                        // Generate a label unique across ALL existing entries — not
                        // just the colliding bare name. A system skin literally named
                        // "Foo (external)" would otherwise duplicate the suffix we
                        // pick for an external "Foo", and SwitchSkin routes every
                        // label matching _externalSkinLabel to the external path,
                        // making the colliding system skin unreachable.
                        var baseLabel = currentSkinName + " (external)";
                        label = baseLabel;
                        var suffix = 2;
                        while (skinNames.Contains(label, StringComparer.OrdinalIgnoreCase))
                        {
                            label = $"{baseLabel} {suffix}";
                            suffix++;
                        }
                    }
                    skinNames.Insert(0, label);
                    // Remember the full path so SwitchSkin can re-select this skin by
                    // path — SwitchToSystemSkin only resolves discovered system skins.
                    _externalSkinPath = currentSkinPath;
                    _externalSkinLabel = label;
                }

                var skinNamesArray = skinNames.ToArray();
                skinItem = new DropdownConfigItem(
                    "Skin",
                    GetCurrentSkinName,
                    // DropdownConfigItem rejects an empty options array; with nothing discovered,
                    // fall back to the current name so the item is a harmless no-op.
                    skinNamesArray.Length > 0 ? skinNamesArray : new[] { GetCurrentSkinName() },
                    value => SwitchSkin(value))
                { Description = "Switches the UI skin. Applies immediately; other screens update on entry." };
                _skinDropdown = skinItem;
            }

            var songFoldersItem = new SongFoldersNavigationConfigItem(
                () => FormatSongFolderCount(_configManager.Config.SongRoots.Count),
                () => OpenPanel(_songFolderPanel))
            {
                Description = "Edit the ordered song folders. Apply saves the list and triggers one live reload."
            };

            var randomSelectFromSubBoxItem = ConfigItemFactory.Create(
                ConfigSettings.RandomSelectFromSubBox,
                _configManager);

            var systemKeyItem = new NavigationConfigItem("System Key Mapping",
                () => OpenPanel(_systemPanel))
            { Description = "Assign keys for menu and system commands." };

            var importItem = new NavigationConfigItem("Import NX Scores",
                () => StartNxScoreImport())
            {
                Description = "Import DTXManiaNX scores into the legacy 1.00x score bucket."
            };

            var scrollSpeedItem = ConfigItemFactory.Create(
                ConfigSettings.ScrollSpeed,
                _configManager);

            var laneDisplayItem = ConfigItemFactory.Create(
                ConfigSettings.LaneDisplayMode,
                _configManager);

            var noteDisplayStyleItem = ConfigItemFactory.Create(
                ConfigSettings.NoteDisplayStyle,
                _configManager);

            var tabPadNamesItem = ConfigItemFactory.Create(
                ConfigSettings.ShowTabPadNames,
                _configManager);

            var tabNoteColorsItem = ConfigItemFactory.Create(
                ConfigSettings.ColorTabNotes,
                _configManager);

            var judgeLineItem = ConfigItemFactory.Create(
                ConfigSettings.ShowJudgementLine,
                _configManager);

            var laneFlushItem = ConfigItemFactory.Create(
                ConfigSettings.EnableLaneFlush,
                _configManager);

            var comboItem = ConfigItemFactory.Create(
                ConfigSettings.ShowCombo,
                _configManager);

            var hitTimingFeedbackItem = ConfigItemFactory.Create(
                ConfigSettings.ShowHitTimingFeedback,
                _configManager);

            var ffmpegAvailability = _ffmpegAvailabilityProvider();
            var playbackModifierWarning = GetPlaybackModifierWarning(ffmpegAvailability);

            var playSpeedItem = ConfigItemFactory.Create(
                ConfigSettings.PlaySpeedPercent,
                _configManager,
                setValueOverride: SetPlaySpeedFromUi,
                descriptionOverride: ConfigSettings.PlaySpeedPercent.BaseDescription
                    + playbackModifierWarning);

            var pitchItem = ConfigItemFactory.Create(
                ConfigSettings.PitchSemitones,
                _configManager,
                setValueOverride: SetPitchFromUi,
                descriptionOverride: ConfigSettings.PitchSemitones.BaseDescription
                    + playbackModifierWarning);

            var metronomeItem = ConfigItemFactory.Create(
                ConfigSettings.Metronome,
                _configManager);

            var metronomeVolumeItem = ConfigItemFactory.Create(
                ConfigSettings.MetronomeVolume,
                _configManager);

            var autoPlayLaneLabels = Enumerable.Range(0, 10)
                .Select(KeyBindings.GetLaneName)
                .ToArray();
            var enabledAutoPlayLaneCount = () => Enumerable.Range(0, autoPlayLaneLabels.Length)
                .Count(lane => _configManager.Config.AutoPlayLanes.Contains(lane));

            var autoPlayItem = new ToggleConfigItem(
                "Auto Play",
                () => enabledAutoPlayLaneCount() == autoPlayLaneLabels.Length,
                value => _configManager.SetAllAutoPlayLanes(value),
                _ => enabledAutoPlayLaneCount() switch
                {
                    0 => "None",
                    10 => "All",
                    _ => "Mixed"
                })
            { Description = "Enables or disables Auto Play for all drum lanes." };

            var autoPlayLaneItems = autoPlayLaneLabels
                .Select((label, lane) => (IConfigItem)new ToggleConfigItem(
                    label,
                    () => _configManager.Config.AutoPlayLanes.Contains(lane),
                    value => _configManager.SetAutoPlayLane(lane, value))
                {
                    Description = lane == 2
                        ? "DTX 0x1B and 0x1C share lane 2 (Left Pedal)."
                        : $"Toggles Auto Play for the {label} lane."
                })
                .ToList();

            var autoAddGaugeItem = ConfigItemFactory.Create(
                ConfigSettings.AutoAddGauge,
                _configManager);

            var riskyItem = ConfigItemFactory.Create(
                ConfigSettings.Risky,
                _configManager);

            var damageLevelItem = ConfigItemFactory.Create(
                ConfigSettings.DamageLevel,
                _configManager);

            var noFailItem = ConfigItemFactory.Create(
                ConfigSettings.NoFail,
                _configManager);

            var cymbalGroupItem = ConfigItemFactory.Create(
                ConfigSettings.ShareCymbalLanes,
                _configManager);

            var leftBassGraphicsItem = ConfigItemFactory.Create(
                ConfigSettings.ColorCodeLeftBass,
                _configManager);

            var drumKeyItem = new NavigationConfigItem(DrumKeyMappingName,
                () => NavigateToDrumConfig())
            { Description = "Assign keys for each drum lane." };

            var systemItems = new List<IConfigItem>
            {
                resolutionItem, fullscreenItem, vsyncItem, inputAdjustItem
            };
            if (skinItem != null)
            {
                systemItems.Add(skinItem);
            }
            systemItems.Add(songFoldersItem);
            systemItems.Add(randomSelectFromSubBoxItem);
            systemItems.Add(systemKeyItem);
            systemItems.Add(importItem);

            var drumItems = new List<IConfigItem>
            {
                scrollSpeedItem, laneDisplayItem, noteDisplayStyleItem, tabPadNamesItem, tabNoteColorsItem,
                judgeLineItem, laneFlushItem, comboItem, hitTimingFeedbackItem,
                playSpeedItem, pitchItem, metronomeItem, metronomeVolumeItem, autoPlayItem
            };
            drumItems.AddRange(autoPlayLaneItems);
            drumItems.Add(autoAddGaugeItem);
            drumItems.Add(noFailItem);
            drumItems.Add(riskyItem);
            drumItems.Add(damageLevelItem);
            drumItems.Add(cymbalGroupItem);
            drumItems.Add(leftBassGraphicsItem);
            drumItems.Insert(_neonView != null ? 0 : drumItems.Count, drumKeyItem);

            _categories = new List<ConfigCategory>
            {
                new ConfigCategory("System",
                    "System settings: display, audio, skin, file paths, and system key bindings.",
                    systemItems),
                new ConfigCategory("Drums",
                    "Drum gameplay settings and drum pad key bindings.",
                    drumItems),
                new ConfigCategory("Exit",
                    "Save changes and return to the title screen.",
                    new List<IConfigItem>())
            };

            _currentCategoryIndex = 0;
            _focusOnMenu = true;
            _drumsVisited = false;
            _editingValue = false;
        }

        /// <summary>
        /// After a change of layout: Drum Key Mapping comes first on the Neon one and stays last
        /// on the classic one, where NX has it. A Drums setting that the player had focused stays
        /// focused. Before the first visit the list starts at its top, as on a fresh screen.
        /// </summary>
        private void ArrangeDrumItems()
        {
            var drums = _categories[DrumsCategory];
            var items = drums.Items.Where(item => item.Name != DrumKeyMappingName).ToList();
            items.Insert(
                _neonView != null ? 0 : items.Count, drums.Items.Single(item => item.Name == DrumKeyMappingName));
            _categories[DrumsCategory] = new ConfigCategory(drums.Name, drums.Description, items)
            {
                SelectedIndex = _drumsVisited ? items.IndexOf(drums.SelectedItem!) : 0
            };
            _itemScroll = _categories[_currentCategoryIndex].SelectedIndex;
        }

        private string GetPlaybackModifierWarning(FfmpegRuntimeAvailability availability)
        {
            if (availability.IsAvailable)
            {
                return string.Empty;
            }

            var hasNonDefaultProfile =
                _configManager.Config.PlaySpeedPercent != PlaySpeedRange.Default ||
                _configManager.Config.PitchSemitones != PitchRange.Default;
            return hasNonDefaultProfile
                ? " FFmpeg unavailable; reset Play Speed to 1.00x and Pitch to 0 st before playing."
                : " FFmpeg unavailable; non-default playback values are disabled.";
        }

        private void SetPlaySpeedFromUi(int value)
        {
            if (!_ffmpegAvailabilityProvider().IsAvailable)
            {
                if (_configManager.Config.PlaySpeedPercent != PlaySpeedRange.Default)
                {
                    _configManager.Set(ConfigSettings.PlaySpeedPercent, PlaySpeedRange.Default);
                }
                return;
            }

            _configManager.Set(ConfigSettings.PlaySpeedPercent, value);
        }

        private void SetPitchFromUi(int value)
        {
            if (!_ffmpegAvailabilityProvider().IsAvailable)
            {
                if (_configManager.Config.PitchSemitones != PitchRange.Default)
                {
                    _configManager.Set(ConfigSettings.PitchSemitones, PitchRange.Default);
                }
                return;
            }

            _configManager.Set(ConfigSettings.PitchSemitones, value);
        }

        private string GetCurrentSkinName()
        {
            var path = _game.ResourceManager.GetCurrentEffectiveSkinPath();
            if (_externalSkinPath != null
                && _externalSkinLabel != null
                && IsSameSkinPath(path, new[] { _externalSkinPath }))
            {
                return _externalSkinLabel;
            }

            // When the current path doesn't validate on disk, ResourceManager is
            // resolving assets from the bundled fallback — display "Default" rather
            // than the invalid path's leaf name, which would mislead the player.
            if (!SkinManager.ValidateSkinPath(path))
                return "Default";

            // Prefer the disambiguated label from the captured options so a
            // current skin whose leaf collides with "Default" shows its
            // disambiguated label (e.g. "Default (System)") and matches the
            // dropdown entry instead of falling back to the bare colliding
            // label, which would leave the dropdown highlighting nothing.
            if (TryGetDisambiguatedSkinName(path, out var disambiguated))
                return disambiguated;

            var name = SkinManager.GetSkinName(path, _skinManager?.DefaultSkinPath);
            return string.IsNullOrEmpty(name) ? "Default" : name;
        }

        private bool TryGetDisambiguatedSkinName(string path, out string name)
        {
            name = string.Empty;
            if (_skinOptions.Count == 0 || string.IsNullOrEmpty(path))
                return false;

            string Normalize(string p)
            {
                try
                {
                    return Path.GetFullPath(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                }
                catch
                {
                    return p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
            }

            var normalized = Normalize(path);
            foreach (var option in _skinOptions)
            {
                if (string.Equals(normalized, Normalize(option.Path), AppPaths.SkinPathComparison))
                {
                    name = option.Name;
                    return !string.IsNullOrEmpty(name);
                }
            }
            return false;
        }

        private static bool IsSameSkinPath(string candidate, IEnumerable<string> knownPaths)
        {
            if (string.IsNullOrEmpty(candidate))
                return false;

            string Normalize(string path)
            {
                try
                {
                    return Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                }
                catch
                {
                    return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
            }

            var normalizedCandidate = Normalize(candidate);
            foreach (var known in knownPaths)
            {
                if (string.IsNullOrEmpty(known))
                    continue;
                if (string.Equals(normalizedCandidate, Normalize(known), AppPaths.SkinPathComparison))
                    return true;
            }

            return false;
        }

        private void SwitchSkin(string skinName)
        {
            if (_skinManager == null)
                return;

            // SwitchToSystemSkin resolves names only from the discovered system skins.
            // When the dropdown includes an external skin (one living outside the
            // system skin root), fall back to switching by its captured full path.
            bool switched;
            try
            {
                if (_externalSkinPath != null
                    && _externalSkinLabel != null
                    && string.Equals(_externalSkinLabel, skinName, StringComparison.OrdinalIgnoreCase))
                {
                    switched = _skinManager.SwitchToSkinPath(_externalSkinPath);
                }
                else
                {
                    switched = _skinManager.SwitchToSystemSkin(skinName);
                }
            }
            catch (Exception ex)
            {
                // A skin that disappeared between discovery and switch, or any
                // I/O failure inside the switch, throws after the dropdown has
                // already advanced its private index. Re-pin the index to the
                // still-effective skin so the next left/right action starts
                // from the right entry, then keep the current skin.
                Logger.LogWarning(ex, "Skin switch to '{SkinName}' threw; keeping the current skin", skinName);
                _skinDropdown?.ResyncFromCurrent();
                return;
            }

            if (!switched)
            {
                Logger.LogWarning("Skin switch to '{SkinName}' failed; keeping the current skin", skinName);
                // DropdownConfigItem.NextValue/PreviousValue advanced the
                // item's private index to the rejected option before invoking
                // SwitchSkin. Re-pin it to the still-effective skin so the
                // next left/right action starts from the right entry instead
                // of skipping or retrying the rejected one.
                _skinDropdown?.ResyncFromCurrent();
                return;
            }

            // SwitchToSystemSkin -> ResourceManager.SetSkinPath raises SkinChanged and
            // calls EvictSkinDependentCache, which disposes every cached texture/sound.
            // Invariant (documented on EvictSkinDependentCache): no stage may draw a
            // skin-dependent texture between SkinChanged and its own OnActivate reload.
            // This holds because skin switching only happens from ConfigStage — the
            // only active stage — and we reload our own textures immediately below.
            // Other stages reload on their next OnActivate when the player navigates
            // to them, and their draw paths null-guard cached references.

            // Persist the skin selection. When the player selected "Default"
            // (the bundled default root), persist the logical "Default" token
            // rather than the absolute bundled path — the token resolves to
            // the current install location at runtime, surviving app
            // relocations. For custom/external skins, persist the absolute
            // effective path as before.
            var effectivePath = _game.ResourceManager.GetCurrentEffectiveSkinPath();
            var persistedPath = string.Equals(skinName, "Default", StringComparison.OrdinalIgnoreCase)
                ? ConfigManager.DefaultSkinPathToken
                : effectivePath;
            _configManager.SetSkinPath(persistedPath);

            Logger.LogInformation("Switched skin to '{SkinName}'", skinName);

            // Live reload of this stage's own art. Guarded: headless tests invoke
            // SetupConfigItems without InitializeGraphics, so _resourceManager is null there.
            if (_resourceManager != null)
            {
                // ReleaseTextures() calls RemoveReference() on textures that
                // EvictSkinDependentCache already disposed. RemoveReference() only
                // decrements an int (no auto-dispose, no disposed check), so this is
                // harmless — it just balances the ref count for bookkeeping.
                ReleaseTextures();

                // Fonts are NOT skin-evicted (the baked-font cache is global),
                // but the theme CHOICES are skin-specific: the layout and the body
                // font roles come from the new CurrentTheme, so the new skin's look
                // applies immediately.
                LoadSkinVisuals();
                ArrangeDrumItems();
            }
        }

        private void InitializePanels()
        {
            var inputManager = _game.InputManager
                ?? throw new InvalidOperationException("InputManager not available");

            _systemPanel = new SystemKeyAssignPanel(inputManager);
            _systemPanel._workingMappingProvider =
                () => new Dictionary<Keys, InputCommandType>(inputManager.GetKeyMappingSnapshot());
            _systemPanel._liveDrumBindingsProvider =
                () => new Dictionary<string, int>(inputManager.KeyBindings.ButtonToLane);
            _systemPanel.Saved += OnPanelSaved;
            _systemPanel.Closed += OnPanelClosed;

            _songFolderPicker ??= _folderPickerServiceFactory();
            _songFolderPanel = new SongFolderPanel(
                _configManager.Config.SongRoots.ToArray(),
                _songFolderPicker,
                SongRootPolicy.ForCurrentPlatform(),
                ApplySongRoots,
                BackgroundWork!);
            _songFolderPanel.Saved += OnPanelSaved;
            _songFolderPanel.Closed += OnPanelClosed;
        }

        private void OpenPanel(IConfigOverlayPanel? panel)
        {
            if (panel == null) return;
            _activePanel = panel;
            _activePanel.Activate();
        }

        private void NavigateToDrumConfig()
        {
            ChangeStage(StageType.DrumConfig, new InstantTransition());
        }

        private void OnPanelSaved(object? sender, EventArgs e)
        {
            if (sender == _systemPanel && _systemPanel != null)
            {
                _configManager.SetSystemKeyBindings(_systemPanel.GetWorkingMappingSnapshot());
            }
        }

        private void OnPanelClosed(object? sender, EventArgs e)
        {
            _activePanel = null;
        }

        private SongFolderApplyResult ApplySongRoots(IReadOnlyList<string> roots)
        {
            var rootPolicy = SongRootPolicy.ForCurrentPlatform();
            var validation = rootPolicy.Validate(roots);
            if (!validation.IsValid)
            {
                return new SongFolderApplyResult(
                    SongFolderApplyStatus.ValidationFailed,
                    validation.CanonicalRoots,
                    validation.Diagnostics);
            }

            // Avoid acquiring a long-operation lease, persisting, or scanning when
            // this exact ordered root set is already configured. The ordering is
            // intentional: a reordering is a real library rebuild request.
            var configuredRoots = rootPolicy.Validate(_configManager.Config.SongRoots);
            if (configuredRoots.CanonicalRoots.SequenceEqual(
                    validation.CanonicalRoots,
                    rootPolicy.Comparer))
            {
                return new SongFolderApplyResult(
                    SongFolderApplyStatus.Unchanged,
                    validation.CanonicalRoots,
                    validation.Diagnostics);
            }

            var lease = _songOperationCoordinator.TryAcquire(
                ConfigSongOperationKind.SongFolderReload);
            if (lease == null)
            {
                return new SongFolderApplyResult(
                    SongFolderApplyStatus.Busy,
                    validation.CanonicalRoots,
                    new[]
                    {
                        new SongRootDiagnostic(
                            string.Empty,
                            "Another song operation is already running.",
                            IsWarning: false)
                    });
            }

            CancellationTokenSource? cancellation = null;
            var releaseTransferred = false;
            try
            {
                var updateResult = _configManager.SetSongRoots(
                    validation.CanonicalRoots);
                if (updateResult.Status != SongRootUpdateStatus.Updated)
                {
                    return new SongFolderApplyResult(
                        MapSongFolderApplyStatus(updateResult.Status),
                        updateResult.CanonicalRoots,
                        updateResult.Diagnostics);
                }

                _importStatus = "";
                _songFolderStatus = "Reloading configured song folders...";
                cancellation = _songOperationCtsFactory()
                    ?? throw new InvalidOperationException(
                        "Song operation CTS factory returned null.");
                releaseTransferred = StartSongOperation(
                    lease,
                    cancellation,
                    ConfigSongOperationKind.SongFolderReload,
                    (token, progress) => RunSongFolderReloadAsync(
                        updateResult.CanonicalRoots,
                        token,
                        progress));
                if (releaseTransferred)
                {
                    return new SongFolderApplyResult(
                        SongFolderApplyStatus.Started,
                        updateResult.CanonicalRoots,
                        updateResult.Diagnostics);
                }

                return new SongFolderApplyResult(
                    SongFolderApplyStatus.PersistenceFailed,
                    updateResult.CanonicalRoots,
                    new[]
                    {
                        new SongRootDiagnostic(
                            string.Empty,
                            "Song folders were saved, but the reload could not be started. Restart required.",
                            IsWarning: false)
                    });
            }
            catch (Exception exception)
            {
                Logger.LogWarning(exception, "ConfigStage: failed to save song folders");
                return new SongFolderApplyResult(
                    SongFolderApplyStatus.PersistenceFailed,
                    roots,
                    new[]
                    {
                        new SongRootDiagnostic(
                            string.Empty,
                            "Unable to save song folders: " + exception.Message,
                        IsWarning: false)
                    });
            }
            finally
            {
                if (!releaseTransferred)
                {
                    cancellation?.Dispose();
                    lease.Dispose();
                }
            }
        }

        private static SongFolderApplyStatus MapSongFolderApplyStatus(SongRootUpdateStatus status) => status switch
        {
            SongRootUpdateStatus.Updated => SongFolderApplyStatus.Updated,
            SongRootUpdateStatus.Unchanged => SongFolderApplyStatus.Unchanged,
            SongRootUpdateStatus.ValidationFailed => SongFolderApplyStatus.ValidationFailed,
            SongRootUpdateStatus.PersistenceFailed => SongFolderApplyStatus.PersistenceFailed,
            _ => SongFolderApplyStatus.PersistenceFailed,
        };

        private static string FormatSongFolderCount(int count) => count == 1
            ? "1 folder"
            : $"{count} folders";

        private sealed class SongFoldersNavigationConfigItem : NavigationConfigItem
        {
            private readonly Func<string> _summaryProvider;

            public SongFoldersNavigationConfigItem(
                Func<string> summaryProvider,
                Action onActivate)
                : base("Song Folders", onActivate)
            {
                _summaryProvider = summaryProvider
                    ?? throw new ArgumentNullException(nameof(summaryProvider));
            }

            public override string GetDisplayText() => $"{Name}: {_summaryProvider()}";
        }

        private void StartNxScoreImport()
        {
            ConfigSongOperationLease? lease = null;
            CancellationTokenSource? cancellation = null;
            var releaseTransferred = false;
            try
            {
                lease = _songOperationCoordinator.TryAcquire(
                    ConfigSongOperationKind.NxScoreImport);
                if (lease == null)
                {
                    _importStatus = "Another song operation is already running.";
                    return;
                }

                _songFolderStatus = "";
                _importStatus = "Importing NX scores...";
                cancellation = _songOperationCtsFactory()
                    ?? throw new InvalidOperationException(
                        "Song operation CTS factory returned null.");
                releaseTransferred = StartSongOperation(
                    lease,
                    cancellation,
                    ConfigSongOperationKind.NxScoreImport,
                    RunNxScoreImportAsync);
                if (!releaseTransferred)
                    _importStatus = "NX import could not be started.";
            }
            catch (Exception exception)
            {
                Logger.LogWarning(exception, "ConfigStage: NX import could not be started");
                _importStatus = "NX import could not be started.";
            }
            finally
            {
                if (!releaseTransferred)
                {
                    cancellation?.Dispose();
                    lease?.Dispose();
                }
            }
        }

        /// <summary>
        /// Starts one already-leased Config operation. All synchronous lifecycle
        /// work is contained here: construct the task, attach its terminal
        /// observer, then hand lease/CTS disposal to that terminal path. Progress
        /// streams through the stage scope's Latest reporter; the terminal status
        /// is FIFO-posted so it always lands after (and wins over) progress.
        /// </summary>
        private bool StartSongOperation(
            ConfigSongOperationLease lease,
            CancellationTokenSource cancellation,
            ConfigSongOperationKind kind,
            Func<CancellationToken, IProgress<string>, Task<ConfigSongOperationCompletion>> operation)
        {
            try
            {
                var scope = BackgroundWork;
                if (scope == null)
                {
                    // Only reachable in headless tests that never activated the stage.
                    Logger.LogWarning(
                        "ConfigStage: no active background scope; {Operation} not started",
                        kind);
                    return false;
                }

                var progressReporter = scope.Latest<string>(status =>
                {
                    // Only the current operation may apply progress: a late report
                    // from a completed/superseded operation must never overwrite a
                    // terminal status.
                    if (!ReferenceEquals(_activeSongOperation?.Lease, lease))
                    {
                        return;
                    }

                    ApplySongOperationStatus(kind, status);
                });
                IProgress<string> progress = new InlineProgress<string>(progressReporter);
                var task = _backgroundSongOperationRunner(
                    () => operation(cancellation.Token, progress));
                if (task == null)
                    throw new InvalidOperationException("Song operation runner returned no task.");

                // These fields are only mutated on the Config update thread;
                // workers enqueue progress through the scope and terminal callbacks
                // FIFO-post the final status instead.
                _songOperationCts = cancellation;
                _activeSongOperation = new ActiveSongOperation(lease, cancellation);

                try
                {
                    _songOperationCoordinator.RegisterTerminalContinuation(
                        lease,
                        task,
                        completed => CompleteSongOperation(
                            completed,
                            scope,
                            lease,
                            cancellation,
                            kind),
                        _songOperationContinuationRegistrar);
                }
                catch (Exception exception)
                {
                    // The coordinator installs a fallback terminal continuation
                    // before rethrowing, so ownership remains with the running
                    // task rather than being released early here.
                    Logger.LogWarning(
                        exception,
                        "ConfigStage: terminal observer registration failed for {Operation}",
                        kind);
                }

                return true;
            }
            catch (Exception exception)
            {
                Logger.LogWarning(
                    exception,
                    "ConfigStage: failed to start {Operation}",
                    kind);
                return false;
            }
        }

        private async Task<ConfigSongOperationCompletion> RunSongFolderReloadAsync(
            IReadOnlyList<string> roots,
            CancellationToken cancellationToken,
            IProgress<string> status)
        {
            var progress = new InlineProgress<SongLibraryReloadProgress>(update =>
                status.Report(FormatSongLibraryReloadProgress(update)));
            var result = await _songLibraryReloadService.ReloadAsync(
                roots,
                progress,
                cancellationToken).ConfigureAwait(false);
            return new ConfigSongOperationCompletion(
                FormatSongLibraryReloadResult(result));
        }

        private async Task<ConfigSongOperationCompletion> RunNxScoreImportAsync(
            CancellationToken cancellationToken,
            IProgress<string> status)
        {
            var progress = new InlineProgress<NxImportProgress>(update =>
                status.Report($"Importing... {update.Imported} imported / {update.Scanned} scanned"));
            var result = await _nxImportAsync(progress, cancellationToken)
                .ConfigureAwait(false);
            if (result.DbUnavailable)
                return new ConfigSongOperationCompletion("NX import unavailable (no database)");

            if (result.Imported > 0)
            {
                try
                {
                    // The import has committed before it returns. Deliberately do
                    // not check cancellation here: this final refresh is the
                    // commit-through-publication terminal section.
                    await _refreshSongListAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Logger.LogWarning(
                        exception,
                        "ConfigStage: NX import committed but song-list refresh failed");
                    return new ConfigSongOperationCompletion(
                        $"Imported {result.Imported} scores, but the song list didn't " +
                        $"refresh (restart to see them). {exception.GetBaseException().Message}");
                }
            }

            return new ConfigSongOperationCompletion(
                $"Imported {result.Imported} scores ({result.Scanned} charts scanned" +
                (result.Errors > 0 ? $", {result.Errors} errors)" : ")"));
        }

        private void CompleteSongOperation(
            Task completed,
            StageBackgroundWorkScope scope,
            ConfigSongOperationLease lease,
            CancellationTokenSource cancellation,
            ConfigSongOperationKind kind)
        {
            string status = string.Empty;
            try
            {
                if (completed.IsCanceled)
                {
                    status = kind == ConfigSongOperationKind.NxScoreImport
                        ? "NX import cancelled"
                        : "Song folder reload cancelled; keeping the current song list.";
                }
                else if (completed.IsFaulted)
                {
                    var exception = completed.Exception?.GetBaseException();
                    Logger.LogError(
                        exception,
                        "ConfigStage: {Operation} failed",
                        kind);
                    var prefix = kind == ConfigSongOperationKind.NxScoreImport
                        ? "NX import failed"
                        : "Song folder reload failed; keeping the current song list";
                    status = exception == null
                        ? prefix
                        : $"{prefix}: {exception.Message}";
                }
                else
                {
                    status = ((Task<ConfigSongOperationCompletion>)completed)
                        .GetAwaiter()
                        .GetResult()
                        .Status;
                }
            }
            catch (Exception exception)
            {
                Logger.LogError(
                    exception,
                    "ConfigStage: {Operation} terminal observation failed",
                    kind);
                status = kind == ConfigSongOperationKind.NxScoreImport
                    ? $"NX import failed: {exception.GetBaseException().Message}"
                    : $"Song folder reload failed; keeping the current song list: {exception.GetBaseException().Message}";
            }
            finally
            {
                // FIFO terminal post: lands after any queued progress of the same
                // operation, and after retirement the scope drops it (the fields it
                // would clear are reset by OnActivate on the next visit). The status
                // applies only while this operation is still current: the lease is
                // released worker-side before this post drains, so a newer operation
                // (e.g. an NX import that just cleared _songFolderStatus) may already
                // own the slot — a superseded terminal must not repaint its field.
                scope.Post(() =>
                {
                    if (ReferenceEquals(_activeSongOperation?.Lease, lease))
                    {
                        ApplySongOperationStatus(kind, status ?? string.Empty);
                        _activeSongOperation = null;
                        _songOperationCts = null;
                    }
                });
                cancellation.Dispose();
            }
        }

        private void ApplySongOperationStatus(
            ConfigSongOperationKind kind,
            string status)
        {
            if (kind == ConfigSongOperationKind.NxScoreImport)
                _importStatus = status;
            else
                _songFolderStatus = status;
        }

        private void CancelSongOperationForDeactivation()
        {
            // The activation scope is retired (queued results dropped) by
            // BaseStage.Deactivate before this runs; only the per-operation CTS
            // — owned by this stage — still needs cancelling here.
            try
            {
                _songOperationCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // A terminal continuation may have released it just before
                // deactivation. Its terminal post was dropped with the scope.
            }
        }

        private static string FormatSongLibraryReloadProgress(
            SongLibraryReloadProgress progress)
        {
            if (!string.IsNullOrWhiteSpace(progress.CurrentOperation))
            {
                return $"Reloading songs: {progress.CurrentOperation} " +
                    $"({progress.ProcessedCount} processed / {progress.DiscoveredSongs} discovered)";
            }

            return $"Reloading songs: {progress.ProcessedCount} processed / " +
                $"{progress.DiscoveredSongs} discovered";
        }

        private static string FormatSongLibraryReloadResult(
            SongLibraryReloadResult result)
        {
            var warning = result.UnavailableRootCount == 0
                ? string.Empty
                : $" ({result.UnavailableRootCount} configured root" +
                  (result.UnavailableRootCount == 1 ? " unavailable)" : "s unavailable)");
            return result.Outcome switch
            {
                SongLibraryReloadOutcome.Published =>
                    $"Reloaded {result.DiscoveredScoreCount} song charts.{warning}",
                SongLibraryReloadOutcome.NoActiveRoots =>
                    "No configured song folders are available; keeping the current song list.",
                SongLibraryReloadOutcome.Busy =>
                    "Song library reload is busy; keeping the current song list.",
                SongLibraryReloadOutcome.Cancelled =>
                    "Song folder reload cancelled; keeping the current song list.",
                SongLibraryReloadOutcome.PartialSuccessRestartRequired =>
                    "Song folders were saved, but publication needs a restart.",
                SongLibraryReloadOutcome.Failed =>
                    "Song folder reload failed; keeping the current song list" +
                    (string.IsNullOrWhiteSpace(result.FailureMessage)
                        ? "."
                        : $": {result.FailureMessage}"),
                _ => "Song folder reload failed; keeping the current song list."
            };
        }

        private sealed record ActiveSongOperation(
            ConfigSongOperationLease Lease,
            CancellationTokenSource Cancellation);

        #endregion

        #region Input Handling

        private void HandleInput()
        {
            // Defensive: SetupConfigItems (called from OnActivate) always populates _categories,
            // so this is never empty during normal play. Guard mirrors the draw methods and keeps
            // the modular-arithmetic / index access below safe if the invariant ever breaks.
            if (_categories.Count == 0)
                return;

            if (!_editingValue && IsOtherCategoryKeyPressed())
                SwitchToOtherCategory();
            else if (_focusOnMenu)
                HandleMenuInput();
            else
                HandleItemInput();

            _drumsVisited |= !_focusOnMenu && _currentCategoryIndex == DrumsCategory;
        }

        // Only the Neon layout has this shortcut, NX skins keep their keys. Tab is not a system
        // action by default. A player who bound it to one gets that action. With Alt it belongs to
        // the system's window switch.
        private bool IsOtherCategoryKeyPressed() =>
            _neonView != null &&
            _currentKeyboardState.IsKeyDown(Keys.Tab) &&
            !_previousKeyboardState.IsKeyDown(Keys.Tab) &&
            !_currentKeyboardState.IsKeyDown(Keys.LeftAlt) &&
            !_currentKeyboardState.IsKeyDown(Keys.RightAlt) &&
            _game.InputManager?.GetKeyMappingSnapshot().ContainsKey(Keys.Tab) != true;

        // System and Drums, whether the focus is on the categories or on their settings.
        private void SwitchToOtherCategory()
        {
            _currentCategoryIndex = _currentCategoryIndex == SystemCategory ? DrumsCategory : SystemCategory;
            _itemScroll = _categories[_currentCategoryIndex].SelectedIndex;
        }

        private void HandleMenuInput()
        {
            if (IsConfigNavigationCommandPressed(InputCommandType.Back))
            {
                ExitToTitle();
                return;
            }

            if (IsConfigNavigationCommandPressed(InputCommandType.MoveUp))
            {
                _currentCategoryIndex = (_currentCategoryIndex - 1 + _categories.Count) % _categories.Count;
            }
            else if (IsConfigNavigationCommandPressed(InputCommandType.MoveDown))
            {
                _currentCategoryIndex = (_currentCategoryIndex + 1) % _categories.Count;
            }

            if (IsConfigNavigationCommandPressed(InputCommandType.Activate) ||
                IsConfigNavigationCommandPressed(InputCommandType.MoveRight))
            {
                var category = _categories[_currentCategoryIndex];
                if (category.HasItems)
                    _focusOnMenu = false;
                else
                    ExitToTitle();
            }
        }

        private void HandleItemInput()
        {
            var category = _categories[_currentCategoryIndex];

            // HPA-1120 value edit mode: one press does exactly one thing, so this branch always
            // returns. NX-style pads lower a value with Down/Left and raise it with Up/Right.
            // Placed before the Back handling so Escape while editing only commits/cancels the
            // edit instead of also returning focus to the category menu.
            if (_editingValue)
            {
                var editingItem = category.SelectedItem;
                if (editingItem == null || !IsEditableValue(editingItem))
                {
                    // Defensive: the edit target vanished (list rebuilt under the flag).
                    _editingValue = false;
                    return;
                }

                if (IsConfigNavigationCommandPressed(InputCommandType.Activate) ||
                    IsConfigNavigationCommandPressed(InputCommandType.Back))
                {
                    _editingValue = false;
                }
                else if (IsConfigNavigationCommandPressed(InputCommandType.MoveUp))
                {
                    editingItem.NextValue();
                }
                else if (IsConfigNavigationCommandPressed(InputCommandType.MoveDown))
                {
                    editingItem.PreviousValue();
                }
                else if (IsConfigNavigationCommandPressed(InputCommandType.MoveLeft))
                {
                    editingItem.PreviousValue();
                }
                else if (IsConfigNavigationCommandPressed(InputCommandType.MoveRight))
                {
                    editingItem.NextValue();
                }
                return;
            }

            if (IsConfigNavigationCommandPressed(InputCommandType.Back))
            {
                _focusOnMenu = true;
                _editingValue = false;
                return;
            }

            if (IsConfigNavigationCommandPressed(InputCommandType.MoveUp))
            {
                category.MoveSelectionUp();
            }
            else if (IsConfigNavigationCommandPressed(InputCommandType.MoveDown))
            {
                category.MoveSelectionDown();
            }

            var item = category.SelectedItem;
            if (item == null)
                return;

            // Navigation items (sub-panel openers, stage transitions, async imports) have no
            // cyclic value to adjust. Left/Right are the value-adjust keys, so letting them
            // trigger navigation would surprise the player — e.g. an instant ChangeStage to
            // DrumConfig or kicking off a long NX import from a stray keypress. Restrict them
            // to the Activate path only (mirrors HandleMenuInput, where Left never activates).
            if (item is NavigationConfigItem)
            {
                if (IsConfigNavigationCommandPressed(InputCommandType.Activate))
                    item.ToggleValue();
                return;
            }

            if (IsConfigNavigationCommandPressed(InputCommandType.MoveLeft))
            {
                item.PreviousValue();
            }
            else if (IsConfigNavigationCommandPressed(InputCommandType.MoveRight))
            {
                item.NextValue();
            }
            else if (IsConfigNavigationCommandPressed(InputCommandType.Activate))
            {
                if (IsEditableValue(item))
                {
                    _editingValue = true;
                    // Snap the eased scroll to the cursor row: without this, entering edit mode
                    // one update after a move draws the edit UI ~38px off the cursor while the
                    // list is still easing.
                    _itemScroll = category.SelectedIndex;
                }
                else
                {
                    item.ToggleValue();
                }
            }
        }

        private static bool IsEditableValue(IConfigItem item) =>
            item is IntegerConfigItem or DropdownConfigItem;

        private void ExitToTitle()
        {
            Logger.LogDebug("Config: Returning to Title stage");
            FlushPendingSaveSafely();
            try
            {
                ApplyScreenSettings();
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Config: failed to apply screen settings; continuing to Title");
            }
            // Unsaved values are not durable yet (every later flush still retries the write).
            // Do not claim the live display state here: ApplyScreenSettings may have failed.
            if (_configManager.HasPendingSave)
                Logger.LogWarning("Config: leaving with unsaved changes; screen settings revert to the last saved mode on restart unless a later flush succeeds");
            ChangeStage(StageType.Title, new CrossfadeTransition(0.3));
        }

        private void ApplyScreenSettings()
        {
            var graphics = _game.GraphicsManager;
            if (graphics == null)
                return; // headless tests

            var config = _configManager.Config;
            var target = graphics.Settings.Clone();
            target.Width = config.ScreenWidth;
            target.Height = config.ScreenHeight;
            target.IsFullscreen = config.FullScreen;
            target.VSync = config.VSyncWait;

            if (!graphics.ApplySettings(target))
                Logger.LogWarning("Config: could not apply screen settings {W}x{H} fullscreen={F} vsync={V}",
                    target.Width, target.Height, target.IsFullscreen, target.VSync);
        }

        private bool IsConfigNavigationCommandPressed(InputCommandType command)
        {
            if (_game.InputManager?.IsCommandPressed(command) == true)
                return true;

            var systemMap = _game.InputManager?.GetKeyMappingSnapshot();
            return systemMap != null && systemMap.Any(kvp =>
                kvp.Value == command &&
                _currentKeyboardState.IsKeyDown(kvp.Key) &&
                !_previousKeyboardState.IsKeyDown(kvp.Key));
        }

        #endregion

        #region Event Handlers

        private void FlushPendingSaveSafely()
        {
            try
            {
                _configManager.FlushPendingSave();
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "ConfigStage: failed to flush pending save");
            }
        }

        #endregion

        #region Drawing (NX master-detail)

        protected virtual void DrawConfigBackground(SpriteBatch spriteBatch)
        {
            // Draw the GALAXY WAVE background at the fixed 1280x720 virtual rect. The stage draws
            // 1:1 into the 1280x720 render target (letterboxed to the window by BaseGame), so
            // drawing at the raw viewport size here would stretch it out of proportion.
            var full = ConfigUILayout.BackgroundRect;

            if (_backgroundTexture?.Texture != null)
                spriteBatch.Draw(_backgroundTexture.Texture, full, Color.White);
            else
                DrawFilledRectangle(spriteBatch, full, FallbackBackgroundColor);
        }

        // Dark translucent framed board over the background, behind the menu/item/description
        // panels, so the config content stays readable against the busy background.
        protected virtual void DrawInnerBoard(SpriteBatch spriteBatch)
        {
            DrawFilledRectangle(spriteBatch, ConfigUILayout.InnerBoardBorderRect, InnerBoardBorderColor);
            DrawFilledRectangle(spriteBatch, ConfigUILayout.InnerBoardRect, InnerBoardColor);
        }

        protected virtual void DrawItemBar(SpriteBatch spriteBatch)
        {
            var rect = ConfigUILayout.ItemBarRect;
            rect.X = ResolveItemBarX(_resourceManager?.CurrentTheme ?? SkinTheme.Empty);
            if (rect.Right <= 0)
                return;

            if (_itemBarTexture?.Texture != null)
                spriteBatch.Draw(_itemBarTexture.Texture, rect, Color.White);
            else
                DrawFilledRectangle(spriteBatch, rect, PanelFallbackColor);
        }

        protected virtual void DrawCategoryMenu(SpriteBatch spriteBatch)
        {
            if (_categories.Count == 0)
                return;

            if (_menuPanelTexture?.Texture != null)
                spriteBatch.Draw(_menuPanelTexture.Texture, ConfigUILayout.MenuPanelRect, Color.White);
            else
                DrawFilledRectangle(spriteBatch, ConfigUILayout.MenuPanelRect, PanelFallbackColor);

            var cursorRect = ConfigUILayout.MenuCursorRect(_currentCategoryIndex);
            if (_menuCursorTexture?.Texture != null)
            {
                var tint = _focusOnMenu ? Color.White : new Color(255, 255, 255, 128);
                spriteBatch.Draw(_menuCursorTexture.Texture, cursorRect, tint);
            }
            else
            {
                DrawFilledRectangle(spriteBatch, cursorRect, MenuCursorFallback);
            }

            for (int i = 0; i < _categories.Count; i++)
            {
                bool selected = i == _currentCategoryIndex;
                var label = _categories[i].Name;
                var font = SelectTextFont(label, selected);
                if (font == null)
                    continue;
                var color = selected
                    ? ResolveSelectedMenuTextColor(_resourceManager?.CurrentTheme ?? SkinTheme.Empty)
                    : LightText;
                var size = font.MeasureString(label);
                var cursor = ConfigUILayout.MenuCursorRect(i);
                // Center the label horizontally on the panel and vertically within the cursor band.
                var pos = new Vector2(
                    ConfigUILayout.MenuLabelCenterX - size.X / 2f,
                    cursor.Y + (ConfigUILayout.MenuCursorHeight - size.Y) / 2f);
                font.DrawString(spriteBatch, label, pos, color);
            }
        }

        protected virtual void DrawItemList(SpriteBatch spriteBatch)
        {
            if (_categories.Count == 0)
                return;

            var category = _categories[_currentCategoryIndex];
            var items = category.Items;

            // Clip the scrolling list to the item column envelope (box plus cursor overhang)
            // within the board's vertical band, so rows near the top/bottom of the scroll slide
            // under the board frame and item ink never crosses into the menu, divider or help
            // columns. try/finally keeps the SpriteBatch balanced even on the early return in
            // the text pass (so the description/header panels keep drawing).
            BeginItemClip(spriteBatch);
            try
            {
                // Box pass. Every item — value and navigation alike — uses the same normal itembox
                // (dark name cell + white value cell) so the list reads uniformly. Only real items
                // are drawn (non-cyclic), each at its scrolled Y.
                for (int i = 0; i < items.Count; i++)
                {
                    int rowTopY = ConfigUILayout.RowTopY(i, _itemScroll);
                    if (!ConfigUILayout.IsRowVisible(rowTopY))
                        continue;
                    var boxRect = ConfigUILayout.ItemBoxRect(rowTopY, ConfigUILayout.ItemBoxNormalWidth);
                    if (_itemBoxTexture?.Texture != null)
                        spriteBatch.Draw(_itemBoxTexture.Texture, boxRect, Color.White);
                    else
                        DrawFilledRectangle(spriteBatch, boxRect, ItemBoxFallbackColor);
                }

                // Fixed cursor at the focus row; items scroll under it.
                if (!_focusOnMenu && category.HasItems)
                {
                    if (_itemBoxCursorTexture?.Texture != null)
                        spriteBatch.Draw(_itemBoxCursorTexture.Texture, ConfigUILayout.ItemCursorRect, Color.White);
                    else
                        DrawFilledRectangle(spriteBatch, ConfigUILayout.ItemCursorRect, ItemCursorFallback);
                }

                // Text pass. Name and value each pick their own whole-string
                // face — values are arbitrary (paths, key names, folder
                // pickers) so a display face that cannot cover them falls
                // back to the serif role face.
                for (int i = 0; i < items.Count; i++)
                {
                    int rowTopY = ConfigUILayout.RowTopY(i, _itemScroll);
                    if (!ConfigUILayout.IsRowVisible(rowTopY))
                        continue;
                    var item = items[i];
                    bool selected = !_focusOnMenu && i == category.SelectedIndex;

                    var nameFont = SelectTextFont(item.Name, selected);
                    if (nameFont != null)
                    {
                        var displayName = TextHelper.TruncateToWidth(item.Name, ConfigUILayout.ItemNameMaxWidth, nameFont);
                        nameFont.DrawString(spriteBatch, displayName, ConfigUILayout.ItemNamePos(rowTopY),
                            selected ? SelectedNameText : LightText);
                    }

                    var value = GetItemValueText(item);
                    if (!string.IsNullOrEmpty(value))
                    {
                        var valueFont = SelectTextFont(value, selected);
                        if (valueFont != null)
                        {
                            var displayValue = TextHelper.TruncateToWidth(value, ConfigUILayout.ItemValueMaxWidth, valueFont);
                            var valuePos = ConfigUILayout.ItemValuePos(rowTopY);
                            // Every value (including the nav ">" marker) sits on the itembox value cell;
                            // the color is theme-resolved (NX: dark on the white cell, CX Neon: light on dark).
                            Color valueColor = ResolveValueColor(selected, _resourceManager?.CurrentTheme ?? SkinTheme.Empty);
                            if (selected && _editingValue)
                            {
                                // HPA-1120: while the player edits this value, frame it with the
                                // NX-style edit box — dark fill, yellow frame and HT/LT triangles —
                                // measured with the same font/truncated text that is drawn, anchored
                                // at this row's value position.
                                var box = ConfigUILayout.ValueEditBoxRect(
                                    valuePos, valueFont.MeasureString(displayValue));
                                // Ruling R4′: a tall custom theme font grows the measured box past the
                                // cursor bottom — clamp the box (fill and frame derive from it) and drop
                                // the triangles when they would not fit inside the cursor.
                                box = Rectangle.Intersect(box, ConfigUILayout.ItemCursorRect);
                                DrawFilledRectangle(spriteBatch, box, ValueEditBoxFill);
                                var (frameTop, frameBottom, frameLeft, frameRight) =
                                    ChamferedBox.BorderRects(box, ConfigUILayout.ValueEditBorder);
                                DrawFilledRectangle(spriteBatch, frameTop, SelectedNameText);
                                DrawFilledRectangle(spriteBatch, frameBottom, SelectedNameText);
                                DrawFilledRectangle(spriteBatch, frameLeft, SelectedNameText);
                                DrawFilledRectangle(spriteBatch, frameRight, SelectedNameText);
                                if (ConfigUILayout.ValueEditArrowsFit(box))
                                {
                                    foreach (var row in ConfigUILayout.ArrowRowRects(box, up: true))
                                        DrawFilledRectangle(spriteBatch, row, SelectedNameText);
                                    foreach (var row in ConfigUILayout.ArrowRowRects(box, up: false))
                                        DrawFilledRectangle(spriteBatch, row, SelectedNameText);
                                }
                                valueColor = SelectedNameText;
                            }
                            valueFont.DrawString(spriteBatch, displayValue, valuePos, valueColor);
                        }
                    }
                }
            }
            finally
            {
                EndItemClip(spriteBatch);
            }
        }

        // ---- Item-list scissor clip seam contract ----
        //
        // The following ten protected virtual methods form the scissor-clip lifecycle used to
        // confine the scrolling item list to the item column envelope within the board's
        // vertical band. They are extracted as seams so a headless test spy
        // (ConfigStageRenderSpy) can override the SpriteBatch/GraphicsDevice touches as
        // no-ops while still exercising the scissor-rectangle wiring — the invariant that
        // actually confines the rows.
        //
        // Entry points: BeginItemClip / EndItemClip (called in matched pairs around the item-list
        // draw). These are the only methods production code calls directly.
        //
        // Sub-seams invoked by the entry points:
        //   - FlushCurrentBatch / BeginClippedBatch / FlushClippedBatch / BeginDefaultBatch
        //     SpriteBatch.End/Begin wrappers (need a real GraphicsDevice).
        //   - GetItemClipRectangle / CreateItemClipRasterizer
        //     Pure value seams — return the clip rect / rasterizer state.
        //   - ApplyScissorRectangle / RestoreScissorRectangle
        //     Save/restore GraphicsDevice.ScissorRectangle around the clipped batch.
        //
        // Override contract for headless test spies:
        //   1. Override the four SpriteBatch sub-seams as no-ops (no GraphicsDevice available).
        //   2. Override ApplyScissorRectangle / RestoreScissorRectangle to record the rect without
        //      touching GraphicsDevice (the spy records the applied rect for assertion).
        //   3. Leave GetItemClipRectangle / CreateItemClipRasterizer at their defaults (pure
        //      values, no device needed) so the spy can assert the real clip rect / rasterizer.
        //   4. Do NOT override BeginItemClip / EndItemClip themselves — the entry points must run
        //      so the wiring (Apply + Begin / Flush + Restore) is exercised by the test.
        //
        // Pairing invariant: every BeginItemClip must be matched by an EndItemClip before the next
        // BeginItemClip or the end of OnDraw. RestoreScissorRectangle without a prior
        // ApplyScissorRectangle restores the default {0,0,0,0} rectangle — only reachable by
        // subclass misuse; the entry points enforce the pairing.

        // Flush the current batch, narrow the scissor rectangle to the item column envelope,
        // and reopen the batch with scissor-test enabled so the item list is clipped to it.
        // The scissor rectangle is in render-target pixels; the fixed 1280x720 render target
        // is the draw surface, so no viewport transform is needed (coords are already 1:1 in
        // virtual space). Paired with EndItemClip.
        //
        // The SpriteBatch.End/Begin calls are delegated to FlushCurrentBatch/BeginClippedBatch so
        // a headless test spy can no-op those (they need a real GraphicsDevice) while still
        // exercising this method's ApplyScissorRectangle(GetItemClipRectangle()) wiring — the
        // invariant that actually confines the rows to the item column.
        [ExcludeFromCodeCoverage]
        protected virtual void BeginItemClip(SpriteBatch spriteBatch)
        {
            FlushCurrentBatch(spriteBatch);
            ApplyScissorRectangle(GetItemClipRectangle());
            BeginClippedBatch(spriteBatch, _itemClipRasterizer);
        }

        // Close the clipped batch, restore the previous scissor rectangle, and reopen the default
        // (unclipped) batch so the description and header/footer panels draw normally. Paired with
        // BeginItemClip.
        [ExcludeFromCodeCoverage]
        protected virtual void EndItemClip(SpriteBatch spriteBatch)
        {
            FlushClippedBatch(spriteBatch);
            RestoreScissorRectangle();
            BeginDefaultBatch(spriteBatch);
        }

        // SpriteBatch flush/reopen seams extracted from BeginItemClip/EndItemClip so a headless
        // test spy can override them as no-ops (SpriteBatch.End/Begin need a real GraphicsDevice)
        // while still exercising the scissor-rectangle wiring in the calling methods.
        [ExcludeFromCodeCoverage]
        protected virtual void FlushCurrentBatch(SpriteBatch spriteBatch) => spriteBatch.End();

        [ExcludeFromCodeCoverage]
        protected virtual void BeginClippedBatch(SpriteBatch spriteBatch, RasterizerState? rasterizer) =>
            spriteBatch.Begin(rasterizerState: rasterizer);

        [ExcludeFromCodeCoverage]
        protected virtual void FlushClippedBatch(SpriteBatch spriteBatch) => spriteBatch.End();

        [ExcludeFromCodeCoverage]
        protected virtual void BeginDefaultBatch(SpriteBatch spriteBatch) => spriteBatch.Begin();

        // The rectangle the item list is clipped to: the item column envelope (box plus cursor
        // overhang) within the board's vertical band, so scrolling rows slide under the board
        // frame and item ink stays out of the neighboring columns. Extracted as a seam so a
        // headless test can assert the clip rect without a GraphicsDevice.
        protected virtual Rectangle GetItemClipRectangle()
            => ConfigUILayout.ItemListClipRect;

        // The rasterizer used for the clipped item-list batch. Extracted as a seam so a headless
        // test can assert ScissorTestEnable is set (the invariant that actually confines the rows).
        protected virtual RasterizerState CreateItemClipRasterizer()
            => new RasterizerState
            {
                CullMode = CullMode.None,
                ScissorTestEnable = true
            };

        // Apply the item-list scissor rectangle, saving the previously active one so EndItemClip can
        // restore it. Extracted as a seam so a headless spy can record the rect without touching a
        // real GraphicsDevice.
        [ExcludeFromCodeCoverage]
        protected virtual void ApplyScissorRectangle(Rectangle rect)
        {
            var graphicsDevice = _game.GraphicsDevice;
            _savedScissorRectangle = graphicsDevice.ScissorRectangle;
            _scissorSaved = true;
            graphicsDevice.ScissorRectangle = rect;
        }

        // Restore the scissor rectangle saved by ApplyScissorRectangle. If called without a prior
        // Apply (subclass misuse — the entry points BeginItemClip/EndItemClip enforce pairing),
        // a Debug.Assert flags it and the restore is skipped so the default {0,0,0,0} rectangle
        // is not written back into GraphicsDevice.
        [ExcludeFromCodeCoverage]
        protected virtual void RestoreScissorRectangle()
        {
            if (!_scissorSaved)
            {
                Debug.Assert(false,
                    "RestoreScissorRectangle called without a prior ApplyScissorRectangle. " +
                    "BeginItemClip/EndItemClip must be paired; this indicates subclass misuse.");
                return;
            }
            _game.GraphicsDevice.ScissorRectangle = _savedScissorRectangle;
            _scissorSaved = false;
        }

        // Extracts the value portion for the two-column item list by stripping the
        // "{Name}: " prefix that GetDisplayText() prepends. This is coupled to every
        // concrete item type's GetDisplayText() format (Dropdown/Toggle/Integer/
        // ReadOnly all use "$"{Name}: {value}""). A future item type that omits the
        // prefix would silently render an empty value here, so a Debug.Assert flags the
        // mismatch at development time; the empty fallback is retained for release
        // builds. Adding a GetValueText() to IConfigItem would decouple this, but that
        // value-semantics change is an explicit non-goal of the NX layout revamp — so
        // the coupling is documented here instead.
        internal static string GetItemValueText(IConfigItem item)
        {
            // Most navigation rows deliberately show a fixed arrow. Song Folders is a
            // navigation row with meaningful value-column content, so handle it before
            // the generic marker and preserve activation behavior through its base type.
            if (item is NavigationConfigItem && item is not SongFoldersNavigationConfigItem)
                return OpensMarker;

            var text = item.GetDisplayText();
            var prefix = item.Name + ": ";
            if (!text.StartsWith(prefix, StringComparison.Ordinal))
            {
                Debug.Assert(false,
                    $"GetItemValueText: display text for '{item.Name}' does not start with " +
                    $"expected prefix '{prefix}'. Got: '{text}'. A new IConfigItem type must " +
                    $"either follow the \"{{Name}}: {{value}}\" convention or be handled here.");
                return string.Empty;
            }
            return text.Substring(prefix.Length);
        }

        protected virtual void DrawDescriptionPanel(SpriteBatch spriteBatch)
        {
            if (_categories.Count == 0)
                return;

            // NX draws the description panel only while focus is on the item list
            // (CStageConfig.cs:260, !bFocusIsOnMenu) — not while browsing the category menu. This
            // keeps the busy GALAXY WAVE background clear on entry and stops the panel from
            // overlapping the item boxes until the player is actually editing an item. The selected
            // item sits at the focus row (y=189), above the panel top (y=270), so it stays readable.
            if (_focusOnMenu)
                return;

            var category = _categories[_currentCategoryIndex];

            if (_descriptionPanelTexture?.Texture != null)
                spriteBatch.Draw(_descriptionPanelTexture.Texture, ConfigUILayout.DescriptionPanelRect, Color.White);
            else
                DrawFilledRectangle(spriteBatch, ConfigUILayout.DescriptionPanelRect, PanelFallbackColor);

            // Title: the selected item's name; legacy NX used a white upper cell, themed skins resolve via ResolveDescriptionTitleTextColor.
            // Long names ellipsize to the panel's text column so the title stays inside the help panel.
            string title = category.SelectedItem?.Name ?? category.Name;
            var titleFont = SelectTextFont(title, bold: true);
            if (!string.IsNullOrEmpty(title) && titleFont != null)
            {
                var displayTitle = TextHelper.TruncateToWidth(title, ConfigUILayout.DescriptionWrapWidth, titleFont);
                titleFont.DrawString(spriteBatch, displayTitle, ConfigUILayout.DescriptionTitlePos,
                    ResolveDescriptionTitleTextColor(_resourceManager?.CurrentTheme ?? SkinTheme.Empty));
            }

            // Body: the selected item's description, wrapped, on the black lower cell.
            // The face is chosen from the whole text before wrapping so every
            // measured line and its ink stay on one face.
            string text = category.SelectedItem?.Description ?? string.Empty;

            if (string.IsNullOrEmpty(text))
                return;

            var bodyFont = SelectTextFont(text, bold: false);
            if (bodyFont == null)
                return;

            // Body lines are built so layout always sees the exact strings that get
            // drawn, in three passes:
            //  1. Explicit newlines split first — WrapText only breaks on spaces, so a
            //     '\n' left inside a wrapped line would draw extra rows at the
            //     renderer's fixed LineSpacing with no ink-gap adjustment (〱\n〱
            //     would still overlap). Blank segments keep their row.
            //  2. Each segment word-wraps on the selected face, then every line is
            //     clipped to the text column — clipping can drop a tall glyph (〱)
            //     whose ink would otherwise poison the vertical fit for ink that is
            //     never drawn.
            //  3. Vertical fitting runs in two phases so the overflow marker is
            //     only drawn when the unmarked form cannot fit:
            //     a. ALL candidates unmarked — the only no-truncation case.
            //     b. Otherwise the first rejected line u failed unmarked after
            //        the same preceding lines, and any prefix longer than u + 1
            //        keeps it unmarked and non-final — impossible. Prefixes
            //        k = u+1 downward are tried with candidates[0..k-2] unmarked
            //        plus the markerized last line; origins come from
            //        ConfigUILayout.DescriptionBodyLineOrigins on those FINAL
            //        drawable strings (marker dots have ink too, and markerizing
            //        can shrink ink — a trailing descender like 'y' is dropped
            //        for "..."). Prefix length strictly decreases, so this
            //        terminates.
            var bodyX = ConfigUILayout.DescriptionBodyPos.X;
            var wrapWidth = ConfigUILayout.DescriptionWrapWidth;
            var candidates = WrapDescriptionBodyLines(bodyFont, text, wrapWidth);

            // Phase 1 — every candidate unmarked: the only case that draws no
            // overflow marker at all.
            var unmarkedOrigins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont, candidates);
            if (unmarkedOrigins.Count == candidates.Count)
            {
                for (var i = 0; i < candidates.Count; i++)
                    bodyFont.DrawString(spriteBatch, candidates[i],
                        new Vector2(bodyX, unmarkedOrigins[i]), LightText);
                return;
            }

            // Phase 2 — u + 1 is the maximum possible visible prefix (it also
            // covers u + 1 == candidates.Count, where the rejected line was the
            // final candidate itself and only its MARKED form can fit — the
            // unmarked last line was never markerized, so it must be retried).
            // The first k whose final strings all fit wins; nothing fitting
            // draws nothing.
            for (var prefix = unmarkedOrigins.Count + 1; prefix > 0; prefix--)
            {
                var drawables = MarkerizedBodyPrefix(candidates, prefix, wrapWidth, bodyFont);
                var origins = ConfigUILayout.DescriptionBodyLineOrigins(bodyFont, drawables);
                if (origins.Count != prefix)
                    continue;
                for (var i = 0; i < prefix; i++)
                    bodyFont.DrawString(spriteBatch, drawables[i],
                        new Vector2(bodyX, origins[i]), LightText);
                return;
            }
        }

        // Candidate body lines in draw order: explicit newlines split first (blank
        // segments keep a row), each segment word-wraps, and every line is clipped
        // to the text column — the same TruncateToWidth every non-final line always got.
        private static List<string> WrapDescriptionBodyLines(IFont font, string text, int wrapWidth)
        {
            var lines = new List<string>();
            foreach (var segment in text.Split('\n'))
            {
                var wrapped = WrapText(font, segment, wrapWidth).ToList();
                if (wrapped.Count == 0)
                    wrapped.Add(string.Empty);
                foreach (var line in wrapped)
                    lines.Add(TextHelper.TruncateToWidth(line, wrapWidth, font) ?? line);
            }
            return lines;
        }

        // The drawable form of a visible prefix once unmarked fitting has
        // failed: candidates[0..prefix-2] stay unmarked and the last line ALWAYS
        // carries the overflow marker — even when the prefix covers every
        // candidate, because reaching this path means the unmarked last line
        // already failed to fit and markerization is what shrinks its ink (a
        // trailing descender dropped for "...").
        private static List<string> MarkerizedBodyPrefix(
            IReadOnlyList<string> candidates, int prefix, float wrapWidth, IFont font)
        {
            var drawables = new List<string>(prefix);
            for (var i = 0; i < prefix - 1; i++)
                drawables.Add(candidates[i]);
            drawables.Add(TruncateBodyLineWithMarker(candidates[prefix - 1], wrapWidth, font));
            return drawables;
        }

        // Final visible body line when the wrap overflows: always ends in exactly
        // one "...". TruncateToWidthCore runs the same longest-prefix search as
        // TruncateToWidth but without the fits-whole early return, so the marker
        // is budgeted inside the FULL text-column width — never subtracted twice —
        // and a line that fits whole still gives up characters until its marker
        // fits (29 chars @8px cannot take "..." in 248px, but 28 can). The
        // trailing dot run then collapses to a single marker — a retained prefix
        // (or the source line) already ending in "..." would otherwise stack into
        // "......".
        private static string TruncateBodyLineWithMarker(string line, float maxWidth, IFont font)
        {
            const string marker = "...";
            var clipped = TextHelper.TruncateToWidthCore(
                line, maxWidth, font.MeasureString, truncateStart: false);
            if (clipped.Length == 0)
                return clipped;

            var end = clipped.Length;
            while (end > 0 && clipped[end - 1] == '.')
                end--;
            return clipped.Substring(0, end) + marker;
        }

        internal static IEnumerable<string> WrapText(IFont font, string text, int maxWidth)
        {
            var line = new StringBuilder();
            foreach (var word in text.Split(' '))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && font.MeasureString(candidate).X > maxWidth)
                {
                    yield return line.ToString();
                    line.Clear();
                    line.Append(word);
                }
                else
                {
                    if (line.Length > 0)
                        line.Append(' ');
                    line.Append(word);
                }
            }
            if (line.Length > 0)
                yield return line.ToString();
        }

        protected virtual void DrawHeaderFooter(SpriteBatch spriteBatch)
        {
            if (_headerPanelTexture?.Texture != null)
                spriteBatch.Draw(_headerPanelTexture.Texture, ConfigUILayout.HeaderRect, Color.White);
            else
                DrawFilledRectangle(spriteBatch, ConfigUILayout.HeaderRect, PanelFallbackColor);

            const string title = "CONFIGURATION";
            var titleFont = SelectTextFont(title, bold: false);
            if (titleFont != null)
            {
                var size = titleFont.MeasureString(title);
                var pos = new Vector2((ConfigUILayout.ScreenWidth - size.X) / 2f, ConfigUILayout.TitleY);
                titleFont.DrawString(spriteBatch, title, pos, LightText);
            }

            if (_footerPanelTexture?.Texture != null)
                spriteBatch.Draw(_footerPanelTexture.Texture, ConfigUILayout.FooterRect, Color.White);
            else
                DrawFilledRectangle(spriteBatch, ConfigUILayout.FooterRect, PanelFallbackColor);

            var hint = _editingValue ? ConfigUILayout.EditInstructionsText : ConfigUILayout.InstructionsText;
            var instructionsFont = SelectTextFont(hint, bold: false);
            if (instructionsFont != null)
            {
                var compactFont = _font ?? _boldFont;
                var instructionsPos = ConfigUILayout.InstructionsPos;
                if (!ReferenceEquals(instructionsFont, compactFont))
                {
                    var fittedPos = ConfigUILayout.ResolveInstructionsDrawPosition(
                        instructionsFont, hint);
                    if (fittedPos.HasValue)
                    {
                        instructionsPos = fittedPos.Value;
                    }
                    else if (compactFont != null)
                    {
                        instructionsFont = compactFont;
                    }
                    else
                    {
                        instructionsFont = null;
                    }
                }

                instructionsFont?.DrawString(spriteBatch, hint,
                    instructionsPos, LightText);
            }
        }

        private string SongOperationStatus =>
            string.IsNullOrEmpty(_songFolderStatus) ? _importStatus : _songFolderStatus;

        private void DrawImportStatus(SpriteBatch spriteBatch)
        {
            var status = SongOperationStatus;
            if (string.IsNullOrEmpty(status))
                return;

            // Status text can carry arbitrary folder paths — pick the face
            // from the whole status string.
            var font = SelectTextFont(status, bold: false);
            if (font == null)
                return;

            var displayStatus = TextHelper.TruncateToWidth(status, ConfigUILayout.ImportStatusMaxWidth, font);
            font.DrawString(spriteBatch, displayStatus, ConfigUILayout.ImportStatusPos, ImportStatusColor);
        }

        // The stage draws into the fixed 1280x720 render target (letterboxed to the window once
        // by BaseGame), so the SpriteBatch needs no viewport transform — layout coords are already
        // 1:1 in virtual space. The previous per-stage letterbox transform was always identity
        // under this scheme and has been removed.
        [ExcludeFromCodeCoverage]
        protected virtual void BeginDrawFrame(SpriteBatch spriteBatch)
        {
            spriteBatch.Begin();
        }

        [ExcludeFromCodeCoverage]
        protected virtual void EndDrawFrame(SpriteBatch spriteBatch)
        {
            spriteBatch.End();
        }

        [ExcludeFromCodeCoverage]
        protected virtual void DrawFilledRectangle(SpriteBatch spriteBatch, Rectangle destinationRectangle, Color color)
        {
            if (_whitePixel == null)
                return;

            spriteBatch.Draw(_whitePixel, destinationRectangle, color);
        }

        #endregion

        #region Telemetry

        /// <summary>
        /// The selected config item for telemetry, or null on menu focus or an out-of-range
        /// category index. State is copied into locals and every access is bounds-checked.
        /// It runs on the UPDATE thread (called from <see cref="PublishTelemetryState"/>),
        /// the same thread that already calls <c>GetItemValueText</c> for drawing every
        /// frame — never on the HTTP thread.
        /// </summary>
        private IConfigItem? TryGetSelectedItemForTelemetry()
        {
            var categories = _categories;
            var currentCategoryIndex = _currentCategoryIndex;
            var focusOnMenu = _focusOnMenu;

            if (focusOnMenu || currentCategoryIndex < 0 || currentCategoryIndex >= categories.Count)
                return null;

            return categories[currentCategoryIndex].SelectedItem;
        }

        /// <summary>
        /// Publishes one immutable telemetry snapshot from the update thread (called on the
        /// normal <c>OnUpdate</c> path right after input handling), so name, value and
        /// editing flag always come from the SAME update.
        /// </summary>
        private void PublishTelemetryState()
        {
            var item = TryGetSelectedItemForTelemetry();
            _telemetryState = new ConfigTelemetryState(
                item?.Name,
                item == null ? null : GetItemValueText(item),
                _editingValue);
        }

        /// <summary>
        /// Pure copy of the update thread's last published snapshot. The HTTP thread must
        /// never touch live getters/collections (item getters read AutoPlayLanes, a HashSet
        /// the game thread mutates), so this reads only the immutable
        /// <see cref="_telemetryState"/> reference — never <c>_categories</c>,
        /// <c>_editingValue</c> or an item getter.
        /// </summary>
        public void PopulateTelemetry(GameTelemetrySnapshot telemetry)
        {
            ArgumentNullException.ThrowIfNull(telemetry);

            var state = _telemetryState;
            telemetry.ConfigSelectedItem = state?.ItemName;
            telemetry.ConfigSelectedValue = state?.ValueText;
            telemetry.ConfigValueEditing = state?.Editing ?? false;
        }

        #endregion
    }
}
