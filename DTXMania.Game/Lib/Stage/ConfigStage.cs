#nullable enable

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
    public class ConfigStage : BaseStage
    {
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
        private List<ConfigCategory> _categories = new();
        private int _currentCategoryIndex = 0;
        private bool _focusOnMenu = true;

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

        private SpriteBatch _spriteBatch;
        private Texture2D? _whitePixel;

        // HPA-796: the stage's cached white pixel (ITexture) acquired once per activation;
        // _whitePixel above is its borrowed raw texture.
        private ITexture? _whitePixelResource;
        private IFont _font;
        private IFont _boldFont;
        private IResourceManager _resourceManager;

        private ITexture? _backgroundTexture;
        private ITexture? _itemBarTexture;
        private ITexture? _menuPanelTexture;
        private ITexture? _menuCursorTexture;
        private ITexture? _headerPanelTexture;
        private ITexture? _footerPanelTexture;
        private ITexture? _itemBoxTexture;
        private ITexture? _itemBoxCursorTexture;
        private ITexture? _descriptionPanelTexture;

        // Scissor state for clipping the scrolling item list to the inner board. A row stays
        // visible while its box merely intersects the header→footer band, so rows near the top or
        // bottom of the scroll extend past the board edges; without clipping that overflow draws on
        // the bare background above the header / below the footer. Reopening the item-list batch with
        // this rasterizer (ScissorTestEnable) confines the rows to the board so they slide under its
        // frame instead of spilling. Created in InitializeGraphics; null in headless tests where the
        // clip hooks are overridden to no-ops.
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
        /// X of the NX vertical separator strip (4_item bar.png): "Config.ItemBarX"
        /// → NX 400. At NX x=400 the strip crosses the CX Neon menu panel's right
        /// border, so that skin parks it off-screen.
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
            _itemScroll = 0;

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
                Keyboard.GetState(), default, _game.InputManager?.ModularInputManager).Current;
            _previousKeyboardState = _currentKeyboardState;
        }

        protected override void OnUpdate(double deltaTime)
        {
            // Queued operation progress/terminal results are applied by the
            // BaseStage scope drain before this method runs (HPA-799).

            // Overlay panels edge-detect on these raw states, and GameApi/MCP keys are injected
            // into ModularInputManager rather than the hardware keyboard, so fold them in here.
            (_currentKeyboardState, _previousKeyboardState) = InjectedKeyboardState.Merge(
                Keyboard.GetState(), _currentKeyboardState, _game.InputManager?.ModularInputManager);

            if (_activePanel?.IsActive == true)
            {
                _activePanel.Update(deltaTime, _currentKeyboardState, _previousKeyboardState);
                return;
            }

            HandleInput();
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
            if (_spriteBatch == null)
                return;

            BeginDrawFrame();

            DrawConfigBackground();
            DrawInnerBoard();
            DrawItemBar();
            DrawCategoryMenu();
            DrawItemList();
            DrawDescriptionPanel();
            DrawHeaderFooter();
            DrawImportStatus();

            if (_activePanel?.IsActive == true)
            {
                // Panel draws in the same scaled 1280x720 space as the rest of the stage, so it
                // receives the virtual dimensions (not the raw viewport) and centers within them.
                _activePanel.Draw(_spriteBatch, _font, _boldFont, _whitePixel,
                    ConfigUILayout.ScreenWidth, ConfigUILayout.ScreenHeight);
            }

            EndDrawFrame();
        }

        protected override void OnDeactivate()
        {
            Logger.LogDebug("Deactivating Config Stage");

            CancelSongOperationForDeactivation();
            FlushPendingSaveSafely();

            _activePanel?.Deactivate();
            _activePanel = null;

            _skinManager?.Dispose();
            _skinManager = null;

            _font?.RemoveReference();
            _font = null;
            _boldFont?.RemoveReference();
            _boldFont = null;
            ReleaseTextures();

            // OnActivate allocates a fresh SpriteBatch/white-pixel each entry. Dispose them here
            // (symmetric with InitializeGraphics and the DrumConfigStage sibling) so a
            // Title→Config→Title round-trip doesn't leak one of each on every visit, since
            // StageManager reuses this instance.
            _spriteBatch?.Dispose();
            _spriteBatch = null!;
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
                _whitePixel = null!;
                _spriteBatch?.Dispose();
                _itemClipRasterizer?.Dispose();

                _font?.RemoveReference();
                _boldFont?.RemoveReference();
                ReleaseTextures();

                _whitePixel = null!;
                _spriteBatch = null;
                _itemClipRasterizer = null;
                _font = null;
                _boldFont = null;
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
            _whitePixel = _whitePixelResource?.Texture!;

            try
            {
                _font = _resourceManager.LoadFont("NotoSerifJP", 14);
                _boldFont = _resourceManager.LoadFont("NotoSerifJP", 14, FontStyle.Bold);
            }
            catch
            {
                _font?.RemoveReference();
                _font = null;
                _boldFont?.RemoveReference();
                _boldFont = null;
                _whitePixelResource?.RemoveReference();
                _whitePixelResource = null;
                _whitePixel = null!;
                _spriteBatch?.Dispose();
                _spriteBatch = null;
                _itemClipRasterizer?.Dispose();
                _itemClipRasterizer = null;
                throw;
            }

            LoadSkinTextures();
        }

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
            try { _resourceManager.TryLoadTexture(path, out texture); }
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

            var fullscreenItem = new ToggleConfigItem(
                "Fullscreen",
                () => _configManager.Config.FullScreen,
                value => _configManager.Set(ConfigSettings.FullScreen, value))
            { Description = "Toggles fullscreen display mode." };

            var vsyncItem = new ToggleConfigItem(
                "VSync Wait",
                () => _configManager.Config.VSyncWait,
                value => _configManager.Set(ConfigSettings.VSyncWait, value))
            { Description = "Syncs drawing to the monitor refresh rate to reduce tearing." };

            var audioLatencyItem = new IntegerConfigItem(
                "Audio Latency Offset",
                () => _configManager.Config.AudioLatencyOffsetMs,
                value => _configManager.Set(ConfigSettings.AudioLatencyOffsetMs, value),
                minValue: 0,
                maxValue: 500,
                step: 10,
                valueFormatter: v => $"{v} ms")
            { Description = "Judges hits this many ms later, for music you hear late. Keep 0 unless hits read slow." };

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

            var randomSelectFromSubBoxItem = new ToggleConfigItem(
                "Random Select Sub-BOXes",
                () => _configManager.Config.RandomSelectFromSubBox,
                value => _configManager.Set(ConfigSettings.RandomSelectFromSubBox, value))
            { Description = "Include songs inside descendant BOXes when using RANDOM SELECT." };

            var systemKeyItem = new NavigationConfigItem("System Key Mapping",
                () => OpenPanel(_systemPanel))
            { Description = "Assign keys for menu and system commands." };

            var importItem = new NavigationConfigItem("Import NX Scores",
                () => StartNxScoreImport())
            {
                Description = "Import DTXManiaNX scores into the legacy 1.00x score bucket."
            };

            var scrollSpeedItem = new IntegerConfigItem(
                "Scroll Speed",
                () => _configManager.Config.ScrollSpeed,
                value => _configManager.Set(ConfigSettings.ScrollSpeed, value),
                minValue: ScrollSpeedRange.Min,
                maxValue: ScrollSpeedRange.Max,
                step: ScrollSpeedRange.Step,
                valueFormatter: ScrollSpeedRange.Format)
            { Description = "Sets how fast notes scroll down the lanes." };

            var laneDisplayItem = new DropdownConfigItem(
                "Lane Display",
                () => _configManager.Config.LaneDisplayMode.ToLabel(),
                DrumsLaneDisplayModeExtensions.Labels.ToArray(),
                value => _configManager.Set(ConfigSettings.LaneDisplayMode, DrumsLaneDisplayModeExtensions.FromLabel(value)))
            { Description = "Controls drum lane background and measure line visibility. No effect when Note Display is TAB." };

            var noteDisplayStyleItem = new DropdownConfigItem(
                "Note Display",
                () => _configManager.Config.NoteDisplayStyle.ToLabel(),
                DrumsNoteDisplayStyleExtensions.Labels.ToArray(),
                value => _configManager.Set(ConfigSettings.NoteDisplayStyle, DrumsNoteDisplayStyleExtensions.FromLabel(value)))
            { Description = "Selects how notes are presented during gameplay." };

            var judgeLineItem = new ToggleConfigItem(
                "Judge Line",
                () => _configManager.Config.ShowJudgementLine,
                value => _configManager.Set(ConfigSettings.ShowJudgementLine, value))
            { Description = "Toggles the judgement line during gameplay. No effect when Note Display is TAB." };

            var laneFlushItem = new ToggleConfigItem(
                "Lane Flush",
                () => _configManager.Config.EnableLaneFlush,
                value => _configManager.Set(ConfigSettings.EnableLaneFlush, value))
            { Description = "Toggles the lane flash effect when a drum is hit. No effect when Note Display is TAB." };

            var comboItem = new ToggleConfigItem(
                "Combo",
                () => _configManager.Config.ShowCombo,
                value => _configManager.Set(ConfigSettings.ShowCombo, value))
            { Description = "Toggles the combo counter during gameplay." };

            var hitTimingFeedbackItem = new ToggleConfigItem(
                "Hit Timing Feedback",
                () => _configManager.Config.ShowHitTimingFeedback,
                value => _configManager.Set(ConfigSettings.ShowHitTimingFeedback, value))
            { Description = "Toggles hit timing feedback during gameplay." };

            var ffmpegAvailability = _ffmpegAvailabilityProvider();
            var playbackModifierWarning = GetPlaybackModifierWarning(ffmpegAvailability);

            var playSpeedItem = new IntegerConfigItem(
                "Play Speed",
                () => _configManager.Config.PlaySpeedPercent,
                SetPlaySpeedFromUi,
                minValue: PlaySpeedRange.Min,
                maxValue: PlaySpeedRange.Max,
                step: PlaySpeedRange.Step,
                valueFormatter: PlaySpeedRange.Format)
            {
                Description = "Sets gameplay tempo independently from visual scroll speed."
                    + playbackModifierWarning
            };

            var pitchItem = new IntegerConfigItem(
                "Pitch",
                () => _configManager.Config.PitchSemitones,
                SetPitchFromUi,
                minValue: PitchRange.Min,
                maxValue: PitchRange.Max,
                step: PitchRange.Step,
                valueFormatter: PitchRange.Format)
            {
                Description = "Shifts audio pitch without changing the selected gameplay speed."
                    + playbackModifierWarning
            };

            var metronomeItem = new ToggleConfigItem(
                "Metronome",
                () => _configManager.Config.Metronome,
                value => _configManager.Set(ConfigSettings.Metronome, value))
            { Description = "Accents each measure start and clicks later quarter-note beats during gameplay." };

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

            var autoAddGaugeItem = new ToggleConfigItem(
                "Auto Add Gauge",
                () => _configManager.Config.AutoAddGauge,
                value => _configManager.Set(ConfigSettings.AutoAddGauge, value))
            { Description = "Allow Auto Play judgements to change the life gauge." };

            var riskyItem = new IntegerConfigItem(
                "Risky",
                () => _configManager.Config.Risky,
                value => _configManager.Set(ConfigSettings.Risky, value),
                minValue: RiskyRange.Min,
                maxValue: RiskyRange.Max,
                step: RiskyRange.Step,
                valueFormatter: RiskyRange.Format)
            {
                Description = "Fail after this many Poor/Miss judgements. Off uses the life gauge."
            };

            var damageLevelItem = new DropdownConfigItem(
                "Damage Level",
                () => _configManager.Config.DamageLevel.ToString(),
                Enum.GetNames<GaugeDamageLevel>(),
                value =>
                {
                    if (Enum.TryParse<GaugeDamageLevel>(value, true, out var level))
                        _configManager.Set(ConfigSettings.DamageLevel, level);
                })
            {
                Description = "Controls Miss damage to the life gauge."
            };

            var noFailItem = new ToggleConfigItem(
                "No Fail",
                () => _configManager.Config.NoFail,
                value => _configManager.Set(ConfigSettings.NoFail, value))
            { Description = "Continue playing without entering a failed gauge state." };

            var cymbalGroupItem = new ToggleConfigItem(
                "Cymbal Group",
                () => _configManager.Config.ShareCymbalLanes,
                value => _configManager.Set(ConfigSettings.ShareCymbalLanes, value),
                shared => shared ? "Shared" : "Separate")
            { Description = "Shared lets CY and RD pads hit each other's notes, like NX's CY Group." };

            var drumKeyItem = new NavigationConfigItem("Drum Key Mapping",
                () => NavigateToDrumConfig())
            { Description = "Assign keys for each drum lane." };

            var systemItems = new List<IConfigItem>
            {
                resolutionItem, fullscreenItem, vsyncItem, audioLatencyItem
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
                scrollSpeedItem, laneDisplayItem, noteDisplayStyleItem, judgeLineItem, laneFlushItem, comboItem,
                hitTimingFeedbackItem,
                playSpeedItem, pitchItem, metronomeItem, autoPlayItem
            };
            drumItems.AddRange(autoPlayLaneItems);
            drumItems.Add(autoAddGaugeItem);
            drumItems.Add(noFailItem);
            drumItems.Add(riskyItem);
            drumItems.Add(damageLevelItem);
            drumItems.Add(cymbalGroupItem);
            drumItems.Add(drumKeyItem);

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
                LoadSkinTextures();
            }
        }

        private void InitializePanels()
        {
            var inputManagerCompat = _game.InputManager
                ?? throw new InvalidOperationException("InputManager not available");

            _systemPanel = new SystemKeyAssignPanel(inputManagerCompat);
            _systemPanel._workingMappingProvider =
                () => new Dictionary<Keys, InputCommandType>(inputManagerCompat.GetKeyMappingSnapshot());
            _systemPanel._liveDrumBindingsProvider =
                () => new Dictionary<string, int>(inputManagerCompat.ModularInputManager.KeyBindings.ButtonToLane);
            _systemPanel._navigationMappingProvider =
                () => new Dictionary<Keys, InputCommandType>(inputManagerCompat.GetKeyMappingSnapshot());
            _systemPanel._commandPressedProvider = IsPanelCommandPressed;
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
            if (sender == _systemPanel)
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

            if (_focusOnMenu)
                HandleMenuInput();
            else
                HandleItemInput();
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

            if (IsConfigNavigationCommandPressed(InputCommandType.Back))
            {
                _focusOnMenu = true;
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
                item.ToggleValue();
            }
        }

        private void ExitToTitle()
        {
            Logger.LogDebug("Config: Returning to Title stage");
            FlushPendingSaveSafely();
            ChangeStage(StageType.Title, new CrossfadeTransition(0.3));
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

        private bool IsPanelCommandPressed(InputCommandType command)
        {
            var systemMap = _game.InputManager?.GetKeyMappingSnapshot();
            return systemMap != null && systemMap.Any(kvp =>
                kvp.Value == command &&
                ((_game.InputManager?.IsKeyPressed((int)kvp.Key) == true)
                 || (_currentKeyboardState.IsKeyDown(kvp.Key) && !_previousKeyboardState.IsKeyDown(kvp.Key))));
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

        protected virtual void DrawConfigBackground()
        {
            // Draw the GALAXY WAVE background at the fixed 1280x720 virtual rect. The stage draws
            // 1:1 into the 1280x720 render target (letterboxed to the window by BaseGame), so
            // drawing at the raw viewport size here would stretch it out of proportion.
            var full = ConfigUILayout.BackgroundRect;

            if (_backgroundTexture?.Texture != null)
                _spriteBatch.Draw(_backgroundTexture.Texture, full, Color.White);
            else
                DrawFilledRectangle(full, FallbackBackgroundColor);
        }

        // Dark translucent framed board over the background, behind the menu/item/description
        // panels, so the config content stays readable against the busy background.
        protected virtual void DrawInnerBoard()
        {
            DrawFilledRectangle(ConfigUILayout.InnerBoardBorderRect, InnerBoardBorderColor);
            DrawFilledRectangle(ConfigUILayout.InnerBoardRect, InnerBoardColor);
        }

        protected virtual void DrawItemBar()
        {
            var rect = ConfigUILayout.ItemBarRect;
            rect.X = ResolveItemBarX(_resourceManager?.CurrentTheme ?? SkinTheme.Empty);
            if (rect.Right <= 0)
                return;

            if (_itemBarTexture?.Texture != null)
                _spriteBatch.Draw(_itemBarTexture.Texture, rect, Color.White);
            else
                DrawFilledRectangle(rect, PanelFallbackColor);
        }

        protected virtual void DrawCategoryMenu()
        {
            if (_categories.Count == 0)
                return;

            if (_menuPanelTexture?.Texture != null)
                _spriteBatch.Draw(_menuPanelTexture.Texture, ConfigUILayout.MenuPanelRect, Color.White);
            else
                DrawFilledRectangle(ConfigUILayout.MenuPanelRect, PanelFallbackColor);

            var cursorRect = ConfigUILayout.MenuCursorRect(_currentCategoryIndex);
            if (_menuCursorTexture?.Texture != null)
            {
                var tint = _focusOnMenu ? Color.White : new Color(255, 255, 255, 128);
                _spriteBatch.Draw(_menuCursorTexture.Texture, cursorRect, tint);
            }
            else
            {
                DrawFilledRectangle(cursorRect, MenuCursorFallback);
            }

            if (_font == null || _boldFont == null)
                return;

            for (int i = 0; i < _categories.Count; i++)
            {
                bool selected = i == _currentCategoryIndex;
                var font = selected ? _boldFont : _font;
                var color = selected
                    ? ResolveSelectedMenuTextColor(_resourceManager?.CurrentTheme ?? SkinTheme.Empty)
                    : LightText;
                var label = _categories[i].Name;
                var size = font.MeasureString(label);
                var cursor = ConfigUILayout.MenuCursorRect(i);
                // Center the label horizontally on the panel and vertically within the cursor band.
                var pos = new Vector2(
                    ConfigUILayout.MenuLabelCenterX - size.X / 2f,
                    cursor.Y + (ConfigUILayout.MenuCursorHeight - size.Y) / 2f);
                font.DrawString(_spriteBatch, label, pos, color);
            }
        }

        protected virtual void DrawItemList()
        {
            if (_categories.Count == 0)
                return;

            var category = _categories[_currentCategoryIndex];
            var items = category.Items;

            // Clip the scrolling list to the inner board so rows near the top/bottom of the scroll
            // slide under the board frame instead of spilling onto the bare background above the
            // header / below the footer. try/finally keeps the SpriteBatch balanced even on the
            // early return in the text pass (so the description/header panels keep drawing).
            BeginItemClip();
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
                        _spriteBatch.Draw(_itemBoxTexture.Texture, boxRect, Color.White);
                    else
                        DrawFilledRectangle(boxRect, ItemBoxFallbackColor);
                }

                // Fixed cursor at the focus row; items scroll under it.
                if (!_focusOnMenu && category.HasItems)
                {
                    if (_itemBoxCursorTexture?.Texture != null)
                        _spriteBatch.Draw(_itemBoxCursorTexture.Texture, ConfigUILayout.ItemCursorRect, Color.White);
                    else
                        DrawFilledRectangle(ConfigUILayout.ItemCursorRect, ItemCursorFallback);
                }

                if (_font == null || _boldFont == null)
                    return;

                // Text pass.
                for (int i = 0; i < items.Count; i++)
                {
                    int rowTopY = ConfigUILayout.RowTopY(i, _itemScroll);
                    if (!ConfigUILayout.IsRowVisible(rowTopY))
                        continue;
                    var item = items[i];
                    bool selected = !_focusOnMenu && i == category.SelectedIndex;
                    var font = selected ? _boldFont : _font;

                    var displayName = TextHelper.TruncateToWidth(item.Name, ConfigUILayout.ItemNameMaxWidth, font);
                    font.DrawString(_spriteBatch, displayName, ConfigUILayout.ItemNamePos(rowTopY),
                        selected ? SelectedNameText : LightText);

                    var value = GetItemValueText(item);
                    if (!string.IsNullOrEmpty(value))
                    {
                        var displayValue = TextHelper.TruncateToWidth(value, ConfigUILayout.ItemValueMaxWidth, font);
                        var valuePos = ConfigUILayout.ItemValuePos(rowTopY);
                        // Every value (including the nav ">" marker) sits on the itembox value cell;
                        // the color is theme-resolved (NX: dark on the white cell, CX Neon: light on dark).
                        Color valueColor = ResolveValueColor(selected, _resourceManager?.CurrentTheme ?? SkinTheme.Empty);
                        font.DrawString(_spriteBatch, displayValue, valuePos, valueColor);
                    }
                }
            }
            finally
            {
                EndItemClip();
            }
        }

        // ---- Item-list scissor clip seam contract ----
        //
        // The following ten protected virtual methods form the scissor-clip lifecycle used to
        // confine the scrolling item list to the inner board. They are extracted as seams so a
        // headless test spy (ConfigStageRenderSpy) can override the SpriteBatch/GraphicsDevice
        // touches as no-ops while still exercising the scissor-rectangle wiring — the invariant
        // that actually confines the rows.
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

        // Flush the current batch, narrow the scissor rectangle to the inner board, and reopen the
        // batch with scissor-test enabled so the item list is clipped to the board. The scissor
        // rectangle is in render-target pixels; the fixed 1280x720 render target is the draw
        // surface, so no viewport transform is needed (coords are already 1:1 in virtual space).
        // Paired with EndItemClip.
        //
        // The SpriteBatch.End/Begin calls are delegated to FlushCurrentBatch/BeginClippedBatch so
        // a headless test spy can no-op those (they need a real GraphicsDevice) while still
        // exercising this method's ApplyScissorRectangle(GetItemClipRectangle()) wiring — the
        // invariant that actually confines the rows to the board.
        [ExcludeFromCodeCoverage]
        protected virtual void BeginItemClip()
        {
            FlushCurrentBatch();
            ApplyScissorRectangle(GetItemClipRectangle());
            BeginClippedBatch(_itemClipRasterizer);
        }

        // Close the clipped batch, restore the previous scissor rectangle, and reopen the default
        // (unclipped) batch so the description and header/footer panels draw normally. Paired with
        // BeginItemClip.
        [ExcludeFromCodeCoverage]
        protected virtual void EndItemClip()
        {
            FlushClippedBatch();
            RestoreScissorRectangle();
            BeginDefaultBatch();
        }

        // SpriteBatch flush/reopen seams extracted from BeginItemClip/EndItemClip so a headless
        // test spy can override them as no-ops (SpriteBatch.End/Begin need a real GraphicsDevice)
        // while still exercising the scissor-rectangle wiring in the calling methods.
        [ExcludeFromCodeCoverage]
        protected virtual void FlushCurrentBatch() => _spriteBatch.End();

        [ExcludeFromCodeCoverage]
        protected virtual void BeginClippedBatch(RasterizerState rasterizer) =>
            _spriteBatch.Begin(rasterizerState: rasterizer);

        [ExcludeFromCodeCoverage]
        protected virtual void FlushClippedBatch() => _spriteBatch.End();

        [ExcludeFromCodeCoverage]
        protected virtual void BeginDefaultBatch() => _spriteBatch.Begin();

        // The rectangle the item list is clipped to. Defaults to the inner board so the scrolling
        // rows slide under the board frame; extracted as a seam so a headless test can assert the
        // clip rect matches the drawn board without a GraphicsDevice.
        protected virtual Rectangle GetItemClipRectangle()
            => ConfigUILayout.InnerBoardRect;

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
        private static string GetItemValueText(IConfigItem item)
        {
            // Most navigation rows deliberately show a fixed arrow. Song Folders is a
            // navigation row with meaningful value-column content, so handle it before
            // the generic marker and preserve activation behavior through its base type.
            if (item is NavigationConfigItem && item is not SongFoldersNavigationConfigItem)
                return ">";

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

        protected virtual void DrawDescriptionPanel()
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
                _spriteBatch.Draw(_descriptionPanelTexture.Texture, ConfigUILayout.DescriptionPanelRect, Color.White);
            else
                DrawFilledRectangle(ConfigUILayout.DescriptionPanelRect, PanelFallbackColor);

            // Title: the selected item's name; legacy NX used a white upper cell, themed skins resolve via ResolveDescriptionTitleTextColor.
            string title = category.SelectedItem?.Name ?? category.Name;
            if (!string.IsNullOrEmpty(title) && _boldFont != null)
                _boldFont.DrawString(_spriteBatch, title, ConfigUILayout.DescriptionTitlePos,
                    ResolveDescriptionTitleTextColor(_resourceManager?.CurrentTheme ?? SkinTheme.Empty));

            // Body: the selected item's description, wrapped, on the black lower cell.
            string text = category.SelectedItem?.Description ?? string.Empty;

            if (string.IsNullOrEmpty(text) || _font == null)
                return;

            var pos = ConfigUILayout.DescriptionBodyPos;
            foreach (var line in WrapText(_font, text, ConfigUILayout.DescriptionWrapWidth))
            {
                _font.DrawString(_spriteBatch, line, pos, LightText);
                pos.Y += ConfigUILayout.DescriptionLineHeight;
            }
        }

        private static IEnumerable<string> WrapText(IFont font, string text, int maxWidth)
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

        protected virtual void DrawHeaderFooter()
        {
            if (_headerPanelTexture?.Texture != null)
                _spriteBatch.Draw(_headerPanelTexture.Texture, ConfigUILayout.HeaderRect, Color.White);
            else
                DrawFilledRectangle(ConfigUILayout.HeaderRect, PanelFallbackColor);

            if (_font != null)
            {
                const string title = "CONFIGURATION";
                var size = _font.MeasureString(title);
                var pos = new Vector2((ConfigUILayout.ScreenWidth - size.X) / 2f, ConfigUILayout.TitleY);
                _font.DrawString(_spriteBatch, title, pos, LightText);
            }

            if (_footerPanelTexture?.Texture != null)
                _spriteBatch.Draw(_footerPanelTexture.Texture, ConfigUILayout.FooterRect, Color.White);
            else
                DrawFilledRectangle(ConfigUILayout.FooterRect, PanelFallbackColor);

            if (_font != null)
                _font.DrawString(_spriteBatch, ConfigUILayout.InstructionsText, ConfigUILayout.InstructionsPos, LightText);
        }

        private void DrawImportStatus()
        {
            var status = string.IsNullOrEmpty(_songFolderStatus)
                ? _importStatus
                : _songFolderStatus;
            if (string.IsNullOrEmpty(status) || _font == null)
                return;

            _font.DrawString(_spriteBatch, status, ConfigUILayout.ImportStatusPos, ImportStatusColor);
        }

        // The stage draws into the fixed 1280x720 render target (letterboxed to the window once
        // by BaseGame), so the SpriteBatch needs no viewport transform — layout coords are already
        // 1:1 in virtual space. The previous per-stage letterbox transform was always identity
        // under this scheme and has been removed.
        [ExcludeFromCodeCoverage]
        protected virtual void BeginDrawFrame()
        {
            _spriteBatch.Begin();
        }

        [ExcludeFromCodeCoverage]
        protected virtual void EndDrawFrame()
        {
            _spriteBatch.End();
        }

        [ExcludeFromCodeCoverage]
        protected virtual void DrawFilledRectangle(Rectangle destinationRectangle, Color color)
        {
            if (_whitePixel == null)
                return;

            _spriteBatch.Draw(_whitePixel, destinationRectangle, color);
        }

        #endregion
    }
}
