using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Song.Components
{
    /// <summary>
    /// DTXManiaNX-compatible song list display with smooth scrolling and 13-item window
    /// Equivalent to CActSelectSongList from DTXManiaNX
    ///
    /// HPA-1224: one bounded bar cache, keyed by node, holds the visible bars plus
    /// a margin. All cache work (title rendering, evictions, jacket requests) runs
    /// in the Update phase; Draw only reads the cache. Titles render once into
    /// pooled render targets (no GPU readback), and jackets decode off the update
    /// thread as each bar scrolls in, as NX loads them. Scrolling uses NX's distance-based
    /// easing on a fixed 2 ms step, so its speed does not depend on frame rate.
    ///
    /// HPA-1222: bars slide between rows as the scroll counter moves, and the
    /// selection follows the centre bar: it moves once a row fully arrives, and
    /// the selection event reports the scroll as complete only when the list
    /// stops, so the stage refreshes its panels at rest like NX.
    /// </summary>
    public class SongListDisplay : UIElement
    {
        #region Constants

        // Use centralized layout constants from SongSelectionUILayout
        private const int VISIBLE_ITEMS = SongSelectionUILayout.SongBars.VisibleItems;
        private const int CENTER_INDEX = SongSelectionUILayout.SongBars.CenterIndex;
        private const int SCROLL_UNIT = SongSelectionUILayout.SongBars.ScrollUnit;

        // Bar slots relative to the row the scroll counter last passed. The last
        // slot is the bar sliding in below (or out at the bottom) while the list moves.
        private const int FirstBarSlot = -CENTER_INDEX;
        private const int LastBarSlot = VISIBLE_ITEMS - CENTER_INDEX;

        // NX CActSelectSongList easing: the counter advances every 2 ms by a step
        // that grows with the remaining distance (one row = SCROLL_UNIT counts).
        private const double ScrollStepIntervalMs = 2.0;

        // Rows cached above and below the visible bars so bars entering view
        // already have their titles. Margin titles render a few per frame.
        internal const int BarCacheMarginRows = 6;
        internal const int MaxBarCacheEntries = VISIBLE_ITEMS + BarCacheMarginRows * 2;
        private const int MaxMarginTitleRendersPerFrame = 2;

        // DTXManiaNX Current Implementation Coordinates - now centralized in SongSelectionUILayout
        // NOTE: Original curved X coordinates are present but DISABLED in current DTXManiaNX
        // Current implementation uses vertical list layout with fixed X positions
        private static readonly Point[] OriginalCurvedCoordinates = SongSelectionUILayout.SongBars.BarCoordinates;

        // DTXManiaNX Current Implementation: Vertical List Layout - now centralized
        // Selected bar (index 5): X:665, Y:269 (special position, curves out from list)
        // Unselected bars: Fixed X:673 (vertical list formation). Both X values are
        // theme-resolved (ResolveSelectedBarX / ResolveUnselectedBarX).
        private const int SELECTED_BAR_Y = SongSelectionUILayout.SongBars.SelectedBarY;
        private const int BAR_WIDTH = SongSelectionUILayout.SongBars.BarWidth;

        // DTXManiaNX Current Implementation: Simplified Visual Effects
        // Current implementation uses minimal perspective effects for vertical list
        private static readonly float[] BarScaleFactors = new float[]
        {
            1.0f,   // Bar 0 (top) - normal size
            1.0f,   // Bar 1
            1.0f,   // Bar 2
            1.0f,   // Bar 3
            1.0f,   // Bar 4
            1.0f,   // Bar 5 (CENTER/SELECTED) - normal size (no scaling in current impl)
            1.0f,   // Bar 6
            1.0f,   // Bar 7
            1.0f,   // Bar 8
            1.0f,   // Bar 9
            1.0f,   // Bar 10
            1.0f,   // Bar 11
            1.0f    // Bar 12 (bottom) - normal size
        };

        private static readonly float[] BarOpacityFactors = new float[]
        {
            1.0f,   // Bar 0 (top) - full opacity
            1.0f,   // Bar 1
            1.0f,   // Bar 2
            1.0f,   // Bar 3
            1.0f,   // Bar 4
            1.0f,   // Bar 5 (CENTER/SELECTED) - full opacity
            1.0f,   // Bar 6
            1.0f,   // Bar 7
            1.0f,   // Bar 8
            1.0f,   // Bar 9
            1.0f,   // Bar 10
            1.0f,   // Bar 11
            1.0f    // Bar 12 (bottom) - full opacity
        };

        #endregion

        #region Fields

        private List<SongListNode> _currentList;
        // Row at the centre (NX rSelectedSong). While scrolling it trails the
        // target and moves once the counter reaches the next row.
        private int _selectedIndex;
        private int _targetScrollCounter;
        private int _currentScrollCounter;
        // The song the list last stopped on: the comment bar shows it, and an
        // in-scroll selection event since then means the stop must report again.
        private SongListNode? _restSong;
        private bool _selectionMovedSinceRest;
        private double _scrollStepElapsedMs;
        private int _currentDifficulty;
        private int _playSpeedPercent = PlaySpeedRange.Default;
        private SpriteFont? _font;
        private IFont? _managedFont;
        // Optional themed role faces (borrowed from the stage; never owned or
        // released here). _font/_managedFont stay the CJK-capable fallback —
        // e.g. the bookmark glyph's U+2605 exists only in the Noto spritefonts.
        private IFont? _barTitleFont;
        private IFont? _artistFont;
        // The shared song-title family face (UI.SongTitleFontFamily): a
        // per-string preferred face between the themed roles and the shared
        // UI font, so titles keep the song-title look while the fallback
        // stays the CJK-capable UI font.
        private IFont? _songTitleFont;
        // Per-(font, text) CanRender memoization for the per-frame artist
        // coverage check; keys on font references so a face swap recomputes.
        private readonly DisplayText.CanRenderCache _coverageCache = new();
        private Texture2D? _whitePixel;

        // Visual properties
        private Color _selectedItemColor = Color.Blue * 0.8f;
        private Color _textColor = Color.White;
        private Color _selectedTextColor = Color.Yellow;
        private readonly float _itemHeight = SongSelectionUILayout.SongBars.BarHeight;

        // Enhanced Phase 4 components
        private SongBarRenderer? _barRenderer;
        private bool _useEnhancedRendering = true;
        private DefaultGraphicsGenerator? _graphicsGenerator;

        // Comment bar components for song comments
        private ITexture? _commentBarTexture;
        private IResourceManager? _resourceManager;

        // NX-authentic scrollbar
        private ITexture? _scrollbarTexture;
        private ITexture? _listHeaderTexture;
        private ITexture? _listFooterTexture;
        private ITexture? _itemNumbersTexture;

        // NX-authentic skin bar textures
        private ITexture? _barScoreTexture;
        private ITexture? _barScoreSelectedTexture;
        private ITexture? _barBoxTexture;
        private ITexture? _barBoxSelectedTexture;
        private ITexture? _barOtherTexture;
        private ITexture? _barOtherSelectedTexture;
        private ITexture? _defaultBarPreview;
        private bool _skinBarTexturesLoaded;

        // HPA-1224: the one bar cache. Entries live while their node is within the
        // visible bars plus BarCacheMarginRows, so the cache never exceeds
        // MaxBarCacheEntries. Title render targets return to the pool on eviction.
        private readonly Dictionary<SongListNode, SongBarInfo> _barCache =
            new(ReferenceEqualityComparer.Instance);
        private readonly Stack<ITexture> _titleTargetPool = new();
        // DTXCX-85: online row pictures belong to one rest of the list and are
        // asked only for rows on screen. The version is read from worker threads.
        private int _onlineRestVersion;
        private int _visibleRows = SongSelectionUILayout.SongBars.VisibleItems;
        private readonly HashSet<SongListNode> _onScreenNodes = new(ReferenceEqualityComparer.Instance);
        // Jackets whose decode failed stay on the default preview until RefreshDisplay;
        // a missing or guard-rejected file is not listed, so it is tried again once
        // its bar leaves the cache window and comes back.
        private readonly HashSet<string> _failedPreviewImageReferences = new(StringComparer.Ordinal);
        // Per-frame scratch, reused so the update pass allocates nothing.
        private readonly HashSet<SongListNode> _windowNodes = new(ReferenceEqualityComparer.Instance);
        private readonly List<SongListNode> _evictedNodes = new();

        #endregion

        #region Properties

        /// <summary>
        /// Currently selected song node. Null while the list is empty.
        /// </summary>
        public SongListNode? SelectedSong { get; private set; }

        /// <summary>
        /// The row a scroll is heading for; the selected song while the list rests. Null
        /// while the list is empty.
        /// </summary>
        internal SongListNode? DestinationSong => _currentList.Count == 0
            ? null
            : _currentList[WrapIndex(_targetScrollCounter / SCROLL_UNIT, _currentList.Count)];

        /// <summary>
        /// Whether an empty list draws the generic "No songs found" fallback. Flat song-select
        /// tabs disable it because the stage owns their pending/empty/error status copy.
        /// </summary>
        public bool ShowEmptyListMessage { get; set; } = true;

        /// <summary>
        /// Whether the skin's song list header texture really loaded (HPA-1165): the
        /// corner tab control only exists when the header art is on screen. A header
        /// file that exists but cannot be decoded counts as absent.
        /// </summary>
        internal bool HasListHeader => _listHeaderTexture != null;

        /// <summary>
        /// Current difficulty level (0-4)
        /// </summary>
        public int CurrentDifficulty
        {
            get => _currentDifficulty;
            set => _currentDifficulty = Math.Clamp(value, 0, 4);
        }

        /// <summary>
        /// Exact speed profile used by score-derived song-bar visuals.
        /// Difficulty availability still comes from the fixed metadata slots.
        /// </summary>
        public int PlaySpeedPercent
        {
            get => _playSpeedPercent;
            set
            {
                if (_playSpeedPercent == value)
                    return;

                // Cached clear lamps refresh on the next update pass.
                _playSpeedPercent = value;
            }
        }

        /// <summary>
        /// Whether the list is still moving toward the selected row
        /// </summary>
        public bool IsScrolling => _targetScrollCounter != _currentScrollCounter;

        /// <summary>The scroll position <see cref="TryResolveSlidingBar"/> takes (HPA-1107).</summary>
        internal int ScrollCounter => _currentScrollCounter;

        /// <summary>The loaded data of a bar near the visible window, or null.</summary>
        internal SongBarInfo? GetCachedBar(SongListNode node) => _barCache.GetValueOrDefault(node);

        /// <summary>Largest side a bar's jacket is decoded at; set before the list is filled.</summary>
        internal int ThumbnailSize { get; set; } = SongSelectionUILayout.SongBars.PreviewImageSize;

        /// <summary>
        /// Largest side the jackets of a folder built by <see cref="SongGroupBuilder"/> are
        /// decoded at, or 0 for a layout that shows none. Set before the list is filled.
        /// </summary>
        internal int FolderJacketSize { get; set; }

        /// <summary>How many of a built folder's songs show their jackets.</summary>
        internal const int FolderJacketCount = 4;

        /// <summary>False for a layout that draws its own titles (HPA-1107).</summary>
        internal bool RenderTitleTextures { get; set; } = true;

        /// <summary>
        /// Whether scrolling has completed (target matches current position)
        /// </summary>
        public bool IsScrollComplete => _targetScrollCounter == _currentScrollCounter;        /// <summary>
                                                                                              /// Current song list
                                                                                              /// </summary>
        public List<SongListNode> CurrentList
        {
            get => _currentList;
            set => ShowList(value, 0);
        }

        /// <summary>
        /// Replaces the list with the given row at the centre. Raises the selection event
        /// for that row only.
        /// </summary>
        internal void ShowList(List<SongListNode>? list, int selectedIndex)
        {
            _currentList = list ?? new List<SongListNode>();
            JumpToRow(selectedIndex, forceSelectionEvent: false);
        }

        /// <summary>
        /// Index of the row at the centre. Setting it jumps straight to that row
        /// (list rebuilds and restores); only MoveNext/MovePrevious scroll.
        /// </summary>
        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (_currentList == null || _currentList.Count == 0)
                    return;

                // Allow infinite navigation - don't clamp the index. A stop that
                // has not settled yet (a reversal just met the counter) jumps too.
                if (value != _selectedIndex || IsScrolling || _selectionMovedSinceRest)
                    JumpToRow(value, forceSelectionEvent: false);
            }
        }

        /// <summary>
        /// Font for text rendering. Null until a font is injected; text
        /// drawing falls back to the programmatic path without it.
        /// </summary>
        public SpriteFont? Font
        {
            get => _font;
            set
            {
                _font = value;
                _barRenderer?.SetFont(value);
                ReleaseBarCache();
            }
        }

        /// <summary>
        /// White pixel texture for backgrounds. Null until injected; drawing
        /// skips the programmatic fallback surfaces without it.
        /// </summary>
        public Texture2D? WhitePixel
        {
            get => _whitePixel;
            set => _whitePixel = value;
        }        /// <summary>
                 /// Managed font for advanced text rendering. Null until injected.
                 /// </summary>
        public IFont? ManagedFont
        {
            get => _managedFont;
            set
            {
                _managedFont = value;
                _font = value?.SpriteFont; // Update SpriteFont reference
                _barRenderer?.SetFont(_font);
                ReleaseBarCache();
            }
        }

        /// <summary>
        /// Optional themed face for song-bar titles (the skin's
        /// "SongSelect.TitleFont*" role). Each cache entry keeps it only when
        /// the acquired font covers that bar's title; uncovered titles keep
        /// the shared CJK font. Changing it invalidates the bar cache like a
        /// <see cref="Font"/> change, so pooled titles re-render in the new
        /// face. Null = the shared font for every bar (NX behavior).
        /// </summary>
        public IFont? BarTitleFont
        {
            get => _barTitleFont;
            set
            {
                _barTitleFont = value;
                ReleaseBarCache();
            }
        }

        /// <summary>
        /// Optional themed face for the selected bar's artist caption (the
        /// skin's "SongSelect.ArtistFont*" role). Coverage is checked per
        /// artist string at draw time; uncovered names keep the shared font.
        /// Null = the shared font (NX behavior).
        /// </summary>
        public IFont? ArtistFont
        {
            get => _artistFont;
            set
            {
                _artistFont = value;
                _coverageCache.Clear();
            }
        }

        /// <summary>
        /// The shared song-title family face ("UI.SongTitleFontFamily"),
        /// checked per string after <see cref="BarTitleFont"/>/<see cref="ArtistFont"/>
        /// and before the shared UI font. It participates in the same cached
        /// title-face choice, so changing it invalidates the bar cache.
        /// Null = the themed roles fall straight through to the shared font.
        /// </summary>
        public IFont? SongTitleFont
        {
            get => _songTitleFont;
            set
            {
                _songTitleFont = value;
                ReleaseBarCache();
            }
        }

        /// <summary>
        /// Set the resource manager for loading textures
        /// </summary>
        public void SetResourceManager(IResourceManager resourceManager)
        {
            _resourceManager = resourceManager;
            // Try to load comment bar texture if we don't have it yet
            if (_commentBarTexture == null && _resourceManager != null)
            {
                LoadCommentBarTexture();
            }
        }

        /// <summary>
        /// Decodes bar jackets off the update thread. Without one, bars keep the
        /// skin's default preview.
        /// </summary>
        internal IBackgroundAssetLoader? AssetLoader { get; set; }

        /// <summary>The skin's ui_icons.png, shared with the stage (borrowed); Latest rows draw its check and cloud.</summary>
        internal ITexture? Icons { get; set; }

        /// <summary>
        /// How many rows the active skin draws on screen (DTXCX-85): 7 on CX Neon,
        /// 13 on NX. Online row pictures are asked only for these rows.
        /// </summary>
        internal int VisibleRows
        {
            get => _visibleRows;
            set
            {
                value = Math.Max(1, value);
                if (_visibleRows == value)
                    return;
                _visibleRows = value;
                InvalidateOnlineRequests();
            }
        }

        /// <summary>Fetches pictures of not-downloaded Latest songs rows (DTXCX-85).</summary>
        internal OnlineLibrary? OnlineLibrary { get; set; }

        /// <summary>Test seams for chart-picture lookups; null uses the file system.</summary>
        internal Func<string, bool>? PreviewImageFileExists { get; set; }
        internal Func<string, IEnumerable<string>>? PreviewImageDirectoryEntries { get; set; }
        internal Func<string, bool>? PreviewImageDirectoryExists { get; set; }

        #endregion

        #region Events

        /// <summary>
        /// Fired when the selected song changes
        /// </summary>
        public event EventHandler<SongSelectionChangedEventArgs>? SelectionChanged;

        /// <summary>
        /// Fired when the difficulty changes
        /// </summary>
        public event EventHandler<DifficultyChangedEventArgs>? DifficultyChanged;

        /// <summary>
        /// Fired when a song is activated (Enter pressed)
        /// </summary>
        public event EventHandler<SongActivatedEventArgs>? SongActivated;

        #endregion

        #region Constructor

        public SongListDisplay()
        {
            _currentList = new List<SongListNode>();
            _selectedIndex = 0;
            _currentDifficulty = 0;

            Size = new Vector2(700, VISIBLE_ITEMS * _itemHeight);
        }

        #endregion

        #region Public Methods        /// <summary>
        /// Scrolls one row down (NX tMoveToNext). The bars start sliding on the
        /// next update; the selection follows once the row arrives.
        /// </summary>
        public void MoveNext()
        {
            if (_currentList == null || _currentList.Count == 0)
                return;

            // No wrapping: the display loops the list infinitely.
            _targetScrollCounter += SCROLL_UNIT;
            InvalidateOnlineRequests();
        }

        /// <summary>
        /// Scrolls one row up (NX tMoveToPrevious).
        /// </summary>
        public void MovePrevious()
        {
            if (_currentList == null || _currentList.Count == 0)
                return;

            _targetScrollCounter -= SCROLL_UNIT;
            InvalidateOnlineRequests();
        }

        /// <summary>
        /// Applies a validated row and difficulty selection as one UI operation.
        /// Prepared-chart projection uses this instead of setting the two values
        /// independently, which would briefly expose an intermediate selection.
        /// </summary>
        internal void SetSelection(int index, int difficulty)
        {
            if (_currentList == null
                || _currentList.Count == 0
                || index < 0
                || index >= _currentList.Count)
            {
                return;
            }

            _currentDifficulty = Math.Clamp(difficulty, 0, 4);

            // The projection is already at its final row: report a scroll-complete
            // selection event even when the row did not change.
            JumpToRow(index, forceSelectionEvent: true);
        }

        /// <summary>
        /// Puts <paramref name="index"/> at the centre with no scroll, stopping any
        /// scroll in progress.
        /// </summary>
        private void JumpToRow(int index, bool forceSelectionEvent)
        {
            _selectedIndex = index;
            _targetScrollCounter = index * SCROLL_UNIT;
            _currentScrollCounter = _targetScrollCounter;
            _scrollStepElapsedMs = 0.0;
            InvalidateOnlineRequests();

            UpdateSelectionCore(forceSelectionEvent);
        }

        private void InvalidateOnlineRequests() => Interlocked.Increment(ref _onlineRestVersion);

        /// <summary>
        /// Moves to the selected song's next difficulty in the given direction (1 or -1).
        /// Returns false, and changes nothing, when it has fewer than two.
        /// </summary>
        public bool CycleDifficulty(int direction = 1)
        {
            if (SelectedSong is not { } song || song.StepDifficulty(_currentDifficulty, direction) is not { } next)
                return false;

            _currentDifficulty = next;
            DifficultyChanged?.Invoke(this, new DifficultyChangedEventArgs(song, next));
            return true;
        }

        /// <summary>
        /// Activate the currently selected song
        /// </summary>
        public void ActivateSelected()
        {
            if (SelectedSong != null)
            {
                SongActivated?.Invoke(this, new SongActivatedEventArgs(SelectedSong, _currentDifficulty));
            }
        }

        /// <summary>
        /// Refresh the display (clear caches)
        /// </summary>
        public void RefreshDisplay()
        {
            ReleaseBarCache();
            _failedPreviewImageReferences.Clear();
            InvalidateOnlineRequests();
        }

        /// <summary>
        /// Initialize enhanced rendering with SongBarRenderer
        /// </summary>
        public void InitializeEnhancedRendering(GraphicsDevice graphicsDevice, IResourceManager resourceManager,
            RenderTarget2D? sharedRenderTarget)
        {
            ReleaseBarCache();
            DisposeTitleTargetPool();
            _barRenderer?.Dispose();
            _barRenderer = null;
            _resourceManager = resourceManager;

            // Release previous textures before loading new ones (reference counting)
            ReleaseManagedTexture(ref _commentBarTexture);
            ReleaseManagedTexture(ref _scrollbarTexture);
            ReleaseManagedTexture(ref _listHeaderTexture);
            ReleaseManagedTexture(ref _listFooterTexture);
            ReleaseManagedTexture(ref _itemNumbersTexture);
            ReleaseManagedTexture(ref _barScoreTexture);
            ReleaseManagedTexture(ref _barScoreSelectedTexture);
            ReleaseManagedTexture(ref _barBoxTexture);
            ReleaseManagedTexture(ref _barBoxSelectedTexture);
            ReleaseManagedTexture(ref _barOtherTexture);
            ReleaseManagedTexture(ref _barOtherSelectedTexture);
            ReleaseManagedTexture(ref _defaultBarPreview);

            // Comment bar, scrollbar, and skin bar textures feed the basic draw
            // path as well, so they must load even when no render target exists —
            // the early return below must not leave basic mode without the
            // default preview.
            LoadCommentBarTexture();
            LoadSkinBarTextures();
            try
            {
                _resourceManager.TryLoadTexture(TexturePath.Scrollbar, out var scrollbarTexture);
                _scrollbarTexture = scrollbarTexture;
            }
            catch (Exception)
            {
                _scrollbarTexture = null;
            }

            // NX-only list art; skins without these files draw nothing in their place.
            _listHeaderTexture = LoadOptionalListTexture(TexturePath.SongListHeaderPanel);
            _listFooterTexture = LoadOptionalListTexture(TexturePath.SongListFooterPanel);
            _itemNumbersTexture = LoadOptionalListTexture(TexturePath.SongListItemNumbers);

            if (sharedRenderTarget != null)
            {
                _barRenderer = new SongBarRenderer(graphicsDevice, resourceManager, sharedRenderTarget);
            }
            else
            {
                // Cannot create without RenderTarget - disable enhanced rendering
                _barRenderer = null;
                return;
            }

            if (_font != null)
            {
                _barRenderer.SetFont(_font);
            }

            // Clear lamps are generated once here, never while scrolling.
            _barRenderer.PreGenerateClearLamps();

            // Initialize graphics generator for default styling
            _graphicsGenerator?.Dispose();
            _graphicsGenerator = null;
            _graphicsGenerator = new DefaultGraphicsGenerator(graphicsDevice, sharedRenderTarget, WhitePixel!); // A null white pixel throws in the generator constructor, preserving the fail-fast.

            // Pre-generate common bar textures so draw-time never switches render targets
            _graphicsGenerator.PreGenerateCommonTextures(
                panelWidth: 0, panelHeight: 0,
                barWidth: SongSelectionUILayout.SongBars.BarWidth,
                barHeight: SongSelectionUILayout.SongBars.BarHeight);
        }

        /// <summary>
        /// Enable or disable enhanced rendering
        /// </summary>
        public void SetEnhancedRendering(bool enabled)
        {
            _useEnhancedRendering = enabled;
        }

        private ITexture? LoadOptionalListTexture(string path)
        {
            if (_resourceManager == null)
                return null;

            try
            {
                return _resourceManager.LoadOptionalTexture(path);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Load the comment bar background texture
        /// </summary>
        private void LoadCommentBarTexture()
        {
            if (_resourceManager == null)
                return;

            try
            {
                _resourceManager.TryLoadTexture(TexturePath.CommentBar, out var commentBarTexture);
                _commentBarTexture = commentBarTexture;
            }
            catch (Exception)
            {
                _commentBarTexture = null;
            }
        }

        /// <summary>
        /// Load NX-authentic skin bar textures for song list display
        /// Falls back to programmatic rendering if textures are missing
        /// </summary>
        private void LoadSkinBarTextures()
        {
            if (_resourceManager == null)
                return;

            // Check if textures actually exist before loading
            // ResourceManager.LoadTexture returns a fallback texture instead of throwing,
            // so we must use ResourceExists to detect missing skin textures
            bool barScoreExists = _resourceManager.ResourceExists(TexturePath.BarScore);
            bool barScoreSelectedExists = _resourceManager.ResourceExists(TexturePath.BarScoreSelected);
            bool barBoxExists = _resourceManager.ResourceExists(TexturePath.BarBox);
            bool barBoxSelectedExists = _resourceManager.ResourceExists(TexturePath.BarBoxSelected);
            bool barOtherExists = _resourceManager.ResourceExists(TexturePath.BarOther);
            bool barOtherSelectedExists = _resourceManager.ResourceExists(TexturePath.BarOtherSelected);

            // Only load textures that actually exist - null values trigger programmatic fallback
            if (barScoreExists)
                _barScoreTexture = _resourceManager.LoadTexture(TexturePath.BarScore);
            if (barScoreSelectedExists)
                _barScoreSelectedTexture = _resourceManager.LoadTexture(TexturePath.BarScoreSelected);
            if (barBoxExists)
                _barBoxTexture = _resourceManager.LoadTexture(TexturePath.BarBox);
            if (barBoxSelectedExists)
                _barBoxSelectedTexture = _resourceManager.LoadTexture(TexturePath.BarBoxSelected);
            if (barOtherExists)
                _barOtherTexture = _resourceManager.LoadTexture(TexturePath.BarOther);
            if (barOtherSelectedExists)
                _barOtherSelectedTexture = _resourceManager.LoadTexture(TexturePath.BarOtherSelected);
            if (_resourceManager.ResourceExists(TexturePath.ResultDefaultPreview))
                _defaultBarPreview = _resourceManager.LoadTexture(TexturePath.ResultDefaultPreview);

            // Require both selected and unselected textures to be loaded for consistent visuals
            // If only one exists, we'd have inconsistent rendering (skin texture vs programmatic fallback)
            _skinBarTexturesLoaded = barScoreExists && barScoreSelectedExists;
        }

        /// <summary>
        /// Get the appropriate skin bar texture for a bar type and selection state
        /// </summary>
        private ITexture? GetSkinBarTexture(BarType barType, bool isSelected)
        {
            if (!_skinBarTexturesLoaded)
                return null;

            return barType switch
            {
                BarType.Score => isSelected ? _barScoreSelectedTexture : _barScoreTexture,
                BarType.Box => isSelected ? (_barBoxSelectedTexture ?? _barScoreSelectedTexture) : (_barBoxTexture ?? _barScoreTexture),
                BarType.Other => isSelected ? (_barOtherSelectedTexture ?? _barScoreSelectedTexture) : (_barOtherTexture ?? _barScoreTexture),
                _ => isSelected ? _barScoreSelectedTexture : _barScoreTexture
            };
        }

        #endregion

        #region Protected Methods

        protected override void OnUpdate(double deltaTime)
        {
            base.OnUpdate(deltaTime);

            UpdateScrollAnimation(deltaTime);

            // All bar cache work happens here, never in Draw: render-target switches
            // mid-draw black out the screen, and a texture released in Update can no
            // longer be queued in a SpriteBatch.
            UpdateBarCache();
        }
        protected override void OnDraw(SpriteBatch spriteBatch, double deltaTime)
        {
            if (!Visible || _currentList == null)
                return;

            var bounds = Bounds;

            // Backdrop behind the list: NX draws none; skins may dim the stage art.
            var backdropColor = ResolveListBackdropColor(CurrentTheme);
            if (_whitePixel != null && backdropColor.A > 0)
            {
                spriteBatch.Draw(_whitePixel, bounds, backdropColor);
            }

            // Draw comment bar (behind song bars)
            DrawCommentBar(spriteBatch);

            // Draw song items
            DrawSongItems(spriteBatch, bounds);

            // NX CActSelectSongList ends its bar pass with the list header/footer art.
            _listHeaderTexture?.Draw(spriteBatch, Vector2.Zero);
            if (_listFooterTexture != null)
            {
                _listFooterTexture.Draw(
                    spriteBatch,
                    new Vector2(0, GameConstants.Display.VirtualHeight - _listFooterTexture.Height));
            }

            // Draw item counter (NX-authentic: "currentIndex/totalCount")
            DrawItemCounter(spriteBatch);

            // Draw scrollbar (NX-authentic: 12px wide at right edge)
            DrawScrollbar(spriteBatch);

            base.OnDraw(spriteBatch, deltaTime);
        }

        #endregion

        #region Private Methods

        private string CurrentItemCounterText()
        {
            if (_currentList == null || _currentList.Count == 0)
                return string.Empty;

            // Calculate actual display index (1-based, wrapping)
            int actualIndex = ((_selectedIndex % _currentList.Count) + _currentList.Count) % _currentList.Count;
            return $"{actualIndex + 1}/{_currentList.Count}";
        }

        /// <summary>
        /// The screen area the currently drawn item counter occupies: its bitmap cells
        /// when the skin supplies them, else the measured text it draws.
        /// </summary>
        private Rectangle? ResolveItemCounterBounds()
        {
            string counterText = CurrentItemCounterText();
            if (counterText.Length == 0)
                return null;

            if (_itemNumbersTexture != null)
                return SongSelectionUILayout.ItemCounter.DigitBounds(counterText.Length);

            if (_font == null)
                return null;

            try
            {
                var size = _font.MeasureString(counterText);
                return SongSelectionUILayout.ItemCounter.TextBounds(size.X, size.Y);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Draw item counter "currentIndex/totalCount" at NX-authentic position (1260, 620)
        /// </summary>
        private void DrawItemCounter(SpriteBatch spriteBatch)
        {
            if (_currentList == null || _currentList.Count == 0)
                return;

            var counterText = CurrentItemCounterText();

            // NX tアイテム数の描画: 16x16 digits drawn right to left from x = 1260.
            if (_itemNumbersTexture != null)
            {
                int x = SongSelectionUILayout.ItemCounter.BaseX;
                for (int i = counterText.Length - 1; i >= 0; i--)
                {
                    var source = GetItemNumberSource(counterText[i]);
                    if (source.HasValue)
                        _itemNumbersTexture.Draw(spriteBatch, new Vector2(x, SongSelectionUILayout.ItemCounter.BaseY), source.Value);
                    x -= SongSelectionUILayout.ItemCounter.DigitAdvance;
                }
                return;
            }

            if (_font == null)
                return;

            // Right-align at NX-authentic position from layout constants
            var textSize = _font.MeasureString(counterText);
            var position = new Vector2(SongSelectionUILayout.ItemCounter.BaseX - textSize.X, SongSelectionUILayout.ItemCounter.BaseY);

            // Draw shadow
            var shadowPos = position + new Vector2(1, 1);
            spriteBatch.DrawString(_font, counterText, shadowPos, Color.Black * 0.8f);

            // Draw text
            spriteBatch.DrawString(_font, counterText, position, Color.White);
        }

        /// <summary>
        /// Source cell of a counter character in 5_skill number on gauge etc.png (NX
        /// tアイテム数の描画_１桁描画): digit n at ((n % 6) * 16, (n / 6) * 16), '/' at (96, 0).
        /// </summary>
        internal static Rectangle? GetItemNumberSource(char ch)
        {
            const int cell = 16;
            if (ch == '/')
                return new Rectangle(96, 0, cell, cell);
            if (ch < '0' || ch > '9')
                return null;

            int digit = ch - '0';
            return new Rectangle((digit % 6) * cell, (digit / 6) * cell, cell, cell);
        }

        /// <summary>
        /// Draw NX-authentic scrollbar at the right edge of the song list
        /// Uses 5_scrollbar.png as the track, with a position indicator
        /// </summary>
        private void DrawScrollbar(SpriteBatch spriteBatch)
        {
            if (_currentList == null || _currentList.Count <= 1)
                return;

            // Scrollbar position: right edge of screen, matching bar list area
            // Using centralized layout constants for consistency
            int scrollbarX = SongSelectionUILayout.Scrollbar.X;
            int scrollbarY = SongSelectionUILayout.Scrollbar.Y;
            int scrollbarHeight = SongSelectionUILayout.Scrollbar.Height;
            int indicatorSize = SongSelectionUILayout.Scrollbar.IndicatorSize;

            if (_scrollbarTexture != null)
            {
                // Draw the scrollbar track texture
                _scrollbarTexture.Draw(spriteBatch, new Vector2(scrollbarX, scrollbarY));
            }

            // Calculate indicator position based on current selection
            int actualIndex = ((_selectedIndex % _currentList.Count) + _currentList.Count) % _currentList.Count;
            float progress = (float)actualIndex / Math.Max(1, _currentList.Count - 1);
            int indicatorY = scrollbarY + (int)(progress * (scrollbarHeight - indicatorSize));

            // Draw indicator (theme-resolved: NX stays white, CX Neon shows its accent)
            if (_whitePixel != null)
            {
                var indicatorRect = new Rectangle(scrollbarX, indicatorY, indicatorSize, indicatorSize);
                spriteBatch.Draw(_whitePixel, indicatorRect,
                    ResolveScrollbarIndicatorColor(_resourceManager?.CurrentTheme ?? SkinTheme.Empty));
            }
        }

        /// <summary>
        /// Resolves the scrollbar indicator color against the active skin theme: the
        /// specific SongSelect key wins, then the generic accent token, then white
        /// (the NX default whitePixel square) so themeless skins are unchanged.
        /// </summary>
        internal static Color ResolveScrollbarIndicatorColor(ISkinTheme theme) =>
            theme.GetColor("SongSelect.ScrollbarIndicator", theme.GetColor("UI.Accent", Color.White));

        /// <summary>
        /// NX-style easing on a fixed 2 ms step, independent of frame rate.
        /// </summary>
        private void UpdateScrollAnimation(double deltaTime)
        {
            if (_targetScrollCounter == _currentScrollCounter)
            {
                _scrollStepElapsedMs = 0.0;
                // A reversal can stop the list on a row it already passed (the key
                // moved the target onto the counter): settle that stop here.
                if (_selectionMovedSinceRest)
                    UpdateSelection();
                return;
            }

            _scrollStepElapsedMs += Math.Max(0.0, deltaTime) * 1000.0;
            while (_scrollStepElapsedMs >= ScrollStepIntervalMs && _targetScrollCounter != _currentScrollCounter)
            {
                _scrollStepElapsedMs -= ScrollStepIntervalMs;
                int step = GetScrollStep(Math.Abs(_targetScrollCounter - _currentScrollCounter));
                _currentScrollCounter = _targetScrollCounter > _currentScrollCounter
                    ? Math.Min(_targetScrollCounter, _currentScrollCounter + step)
                    : Math.Max(_targetScrollCounter, _currentScrollCounter - step);
            }

            // Time left over once the list arrives belongs to no animation; carried
            // over, it would jump the next move ahead.
            if (_targetScrollCounter == _currentScrollCounter)
                _scrollStepElapsedMs = 0.0;

            // NX moves the selection once the counter reaches the next row in the
            // direction of travel, and tells the panels when the scroll completes.
            int previousIndex = _selectedIndex;
            if (_currentScrollCounter >= (_selectedIndex + 1) * SCROLL_UNIT)
                _selectedIndex = FloorDiv(_currentScrollCounter, SCROLL_UNIT);
            else if (_currentScrollCounter <= (_selectedIndex - 1) * SCROLL_UNIT)
                _selectedIndex = -FloorDiv(-_currentScrollCounter, SCROLL_UNIT);

            if (_selectedIndex != previousIndex || IsScrollComplete)
                UpdateSelection();
        }

        private static int FloorDiv(int value, int divisor)
        {
            int quotient = value / divisor;
            return (value % divisor != 0 && (value < 0) != (divisor < 0)) ? quotient - 1 : quotient;
        }

        /// <summary>
        /// NX CActSelectSongList acceleration: counts per 2 ms step for the
        /// remaining distance (one row = 100 counts).
        /// </summary>
        internal static int GetScrollStep(int distance)
        {
            if (distance <= 100)
                return 2;
            if (distance <= 300)
                return 3;
            if (distance <= 500)
                return 4;
            return 8;
        }

        /// <summary>
        /// Resolves the logical song shown in one of the fixed 13 bar slots at rest.
        /// Small lists occupy only as many slots as they have nodes, keeping the
        /// selected node at the center and leaving the remaining slots empty instead
        /// of repeating the same songs/RANDOM row around the wheel. Navigation still
        /// wraps infinitely; lists that fill the viewport keep the legacy projection.
        /// </summary>
        internal static bool TryResolveVisibleSongIndex(
            int centerSongIndex,
            int barIndex,
            int songCount,
            out int songIndex)
        {
            return TryResolveSlidingBar(
                centerSongIndex * SCROLL_UNIT,
                barIndex - CENTER_INDEX,
                songCount,
                out songIndex,
                out _,
                out _);
        }

        /// <summary>
        /// Resolves one bar while the list slides (NX CActSelectSongList): the
        /// bar <paramref name="slot"/> rows below the row the counter last passed
        /// sits at fractional screen row <paramref name="row"/> (<paramref name="centerIndex"/> is the
        /// centre). Bars beyond the top and bottom rows slide off screen. Small
        /// lists fade a bar out as it leaves the rows around the centre and in as
        /// it enters them (<paramref name="alpha"/>). A layout with another row count
        /// passes <paramref name="visibleItems"/> and <paramref name="centerIndex"/>.
        /// </summary>
        internal static bool TryResolveSlidingBar(
            int scrollCounter,
            int slot,
            int songCount,
            out int songIndex,
            out float row,
            out float alpha,
            int visibleItems = VISIBLE_ITEMS,
            int centerIndex = CENTER_INDEX)
        {
            songIndex = -1;
            alpha = 0f;
            int baseRow = FloorDiv(scrollCounter, SCROLL_UNIT);
            float offset = slot - (scrollCounter - baseRow * SCROLL_UNIT) / (float)SCROLL_UNIT;
            row = centerIndex + offset;
            if (songCount <= 0 || row <= -1f || row >= visibleItems)
                return false;

            alpha = 1f;
            if (songCount < visibleItems)
            {
                int firstOffset = -Math.Min(centerIndex, (songCount - 1) / 2);
                int lastOffset = firstOffset + songCount - 1;
                alpha = 1f - Math.Max(0f, Math.Max(firstOffset - offset, offset - lastOffset));
                if (alpha <= 0f)
                    return false;
            }

            int rawIndex = baseRow + slot;
            songIndex = ((rawIndex % songCount) + songCount) % songCount;
            return true;
        }

        /// <summary>
        /// Bar Y for a fractional screen row: NX blends between the neighbouring
        /// rows, and the end rows' spacing carries on past the top and bottom.
        /// </summary>
        internal static int GetBarY(float row)
        {
            int lower = Math.Clamp((int)MathF.Floor(row), 0, OriginalCurvedCoordinates.Length - 2);
            float y0 = OriginalCurvedCoordinates[lower].Y;
            float y1 = OriginalCurvedCoordinates[lower + 1].Y;
            return (int)MathF.Round(y0 + (y1 - y0) * (row - lower));
        }

        private static float BlendRows(float[] values, float row)
        {
            float clamped = Math.Clamp(row, 0f, values.Length - 1);
            int lower = Math.Min((int)clamped, values.Length - 2);
            return MathHelper.Lerp(values[lower], values[lower + 1], clamped - lower);
        }

        private void DrawSongItems(SpriteBatch spriteBatch, Rectangle bounds)
        {
            if (_currentList.Count == 0)
            {
                if (!ShowEmptyListMessage)
                    return;

                // Draw "No songs" message
                var message = "No songs found";

                if (_font != null)
                {
                    var messageSize = _font.MeasureString(message);
                    var messagePos = new Vector2(
                        bounds.X + (bounds.Width - messageSize.X) / 2,
                        bounds.Y + (bounds.Height - messageSize.Y) / 2
                    );
                    spriteBatch.DrawString(_font, message, messagePos, _textColor);
                }
                else if (_managedFont != null)
                {
                    var messageSize = _managedFont.MeasureString(message);
                    var messagePos = new Vector2(
                        bounds.X + (bounds.Width - messageSize.X) / 2,
                        bounds.Y + (bounds.Height - messageSize.Y) / 2
                    );
                    _managedFont.DrawString(spriteBatch, message, messagePos, _textColor);
                }
                return;
            }

            // NX draws the selected bar only at rest; while the list slides every
            // bar, the one passing the centre included, is a plain bar between rows.
            bool atRest = IsScrollComplete;
            var barHeight = (int)_itemHeight;
            var theme = CurrentTheme;
            int selectedBarX = ResolveSelectedBarX(theme);
            int unselectedBarX = ResolveUnselectedBarX(theme);
            for (int slot = FirstBarSlot; slot <= LastBarSlot; slot++)
            {
                if (!TryResolveSlidingBar(
                        _currentScrollCounter,
                        slot,
                        _currentList.Count,
                        out int songIndex,
                        out float row,
                        out float alpha))
                {
                    continue;
                }

                var node = _currentList[songIndex];
                bool isCenter = atRest && slot == 0;

                // Selected bar (centre at rest): X:665, Y:269, curving out from the
                // list. Other bars: fixed X:673, Y blended between rows.
                var itemBounds = isCenter
                    ? new Rectangle(selectedBarX, SELECTED_BAR_Y, BAR_WIDTH, barHeight)
                    : new Rectangle(unselectedBarX, GetBarY(row), BAR_WIDTH, barHeight);
                var scaleFactor = BlendRows(BarScaleFactors, row);
                var opacityFactor = BlendRows(BarOpacityFactors, row) * alpha;

                // The bar sliding in below the last row has slot index VISIBLE_ITEMS; keep it in range.
                int barIndex = Math.Clamp(slot + CENTER_INDEX, 0, VISIBLE_ITEMS - 1);
                DrawSongItemWithPerspective(spriteBatch, node, itemBounds, isCenter, isCenter, barIndex, scaleFactor, opacityFactor);
            }
        }

        private void DrawSongItemWithPerspective(SpriteBatch spriteBatch, SongListNode node, Rectangle itemBounds, bool isSelected, bool isCenter, int barIndex, float scaleFactor, float opacityFactor)
        {
            // Use enhanced rendering with perspective effects
            if (_useEnhancedRendering && _barRenderer != null && _font != null)
            {
                DrawEnhancedSongItemWithPerspective(spriteBatch, node, itemBounds, isSelected, isCenter, barIndex, scaleFactor, opacityFactor);
            }
            else
            {
                DrawBasicSongItemWithPerspective(spriteBatch, node, itemBounds, isSelected, isCenter, barIndex, scaleFactor, opacityFactor);
            }
        }

        private void DrawEnhancedSongItemWithPerspective(SpriteBatch spriteBatch, SongListNode node, Rectangle itemBounds, bool isSelected, bool isCenter, int barIndex, float scaleFactor, float opacityFactor)
        {
            // Update fills the cache before Draw, and Draw never adds to it: a
            // miss (the list changed since) draws the basic bar for this frame.
            if (_barCache.TryGetValue(node, out var barInfo))
            {
                // Draw using cached bar information with perspective effects
                DrawBarInfoWithPerspective(spriteBatch, barInfo, itemBounds, isSelected, isCenter, scaleFactor, opacityFactor);
            }
            else
            {
                // Fallback to basic perspective rendering
                DrawBasicSongItemWithPerspective(spriteBatch, node, itemBounds, isSelected, isCenter, barIndex, scaleFactor, opacityFactor);
            }
        }

        /// <summary>
        /// Draw song bar using cached bar information with DTXManiaNX perspective effects
        /// </summary>
        private void DrawBarInfoWithPerspective(SpriteBatch spriteBatch, SongBarInfo barInfo, Rectangle itemBounds, bool isSelected, bool isCenter, float scaleFactor, float opacityFactor)
        {
            bool isLatest = barInfo.SongNode.OnlineSong != null;
            bool isAway = SongGroupBuilder.IsOnlineListRow(barInfo.SongNode);
            float barBrightness = isAway ? SongSelectionUILayout.SongBars.Latest.BarBrightness : 1f;
            float pictureBrightness = isAway ? SongSelectionUILayout.SongBars.Latest.PictureBrightness : 1f;
            float titleBrightness = isAway ? SongSelectionUILayout.SongBars.Latest.TitleBrightness : 1f;
            var barTint = SongBarRenderer.ScaleBrightness(Color.White, barBrightness) * opacityFactor;
            var titleTint = SongBarRenderer.ScaleBrightness(Color.White, titleBrightness) * opacityFactor;

            // Apply opacity to all colors
            var opacity = Color.White * opacityFactor;

            // Draw background: prefer NX-authentic skin bar textures, fall back to programmatic
            var skinBarTexture = GetSkinBarTexture(barInfo.BarType, isCenter);
            if (skinBarTexture != null)
            {
                // NX: draw skin at natural size (1:1 pixels, not scaled to BAR_WIDTH).
                // Selected skin (640x96) drawn at Y-30; unselected skin (620x48) at Y+0.
                var destRect = CalculateBarTextureBounds(itemBounds, isCenter, skinBarTexture.Width, skinBarTexture.Height);
                skinBarTexture.Draw(spriteBatch, destRect, null, barTint, 0f, Vector2.Zero, SpriteEffects.None, 0f);
            }
            else if (_graphicsGenerator != null)
            {
                var backgroundTexture = _graphicsGenerator.GenerateBarTypeBackground(itemBounds.Width, itemBounds.Height, barInfo.BarType, isSelected, isCenter);
                if (backgroundTexture != null)
                {
                    var backgroundRect = new Rectangle(itemBounds.X, itemBounds.Y, backgroundTexture.Width, backgroundTexture.Height);
                    backgroundTexture.Draw(spriteBatch, backgroundRect, null, barTint, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                }
            }

            // Draw clear lamp (NX-authentic position and size: 7x41)
            if (barInfo.ClearLamp != null)
            {
                int lampOffsetX = isCenter
                    ? SongSelectionUILayout.SongBars.SelectedBarClearLampOffsetX
                    : SongSelectionUILayout.SongBars.UnselectedBarClearLampOffsetX;
                int lampOffsetY = isCenter
                    ? SongSelectionUILayout.SongBars.SelectedBarClearLampOffsetY
                    : SongSelectionUILayout.SongBars.UnselectedBarClearLampOffsetY;
                var lampDestRect = new Rectangle(
                    itemBounds.X + lampOffsetX,
                    itemBounds.Y + lampOffsetY,
                    SongSelectionUILayout.SongBars.ClearLampWidth,
                    SongSelectionUILayout.SongBars.ClearLampHeight);
                barInfo.ClearLamp.Draw(spriteBatch, lampDestRect, null, opacity, 0f, Vector2.Zero, SpriteEffects.None, 0f);
            }

            // Draw preview image (NX-authentic position: selected barX+7/barY-3, unselected barX+31/barY+2)
            var previewImage = barInfo.PreviewImage ?? (barInfo.BarType == BarType.Score ? _defaultBarPreview : null);
            if (previewImage != null)
            {
                DrawBarPreviewImage(spriteBatch, previewImage, itemBounds, isCenter, opacityFactor, pictureBrightness);
            }

            if (isLatest)
                DrawLatestStateIcon(spriteBatch, barInfo.SongNode, itemBounds, isCenter, opacityFactor);

            // Draw title (NX-authentic X offset: selected=barX+55, unselected=barX+78)
            int titleOffsetX = isLatest
                ? SongSelectionUILayout.SongBars.Latest.TitleOffsetX(isCenter)
                : (isCenter
                    ? SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX
                    : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX);
            if (barInfo.TitleTexture != null)
            {
                int titleBaseY = isCenter ? 0 : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY;
                var textX = itemBounds.X + titleOffsetX;
                // Display at 0.5x scale (the texture is rendered at 2x)
                var displayScale = SongSelectionUILayout.SongBars.TitleDisplayScale;
                var displayHeight = barInfo.TitleTexture.Height * displayScale;
                var textY = itemBounds.Y + titleBaseY + (itemBounds.Height - titleBaseY - (int)displayHeight) / 2;
                // Rectangle overload so the title fades with the rest of a sliding bar.
                var titleRect = new Rectangle(textX, textY, (int)(barInfo.TitleTexture.Width * displayScale), (int)displayHeight);
                barInfo.TitleTexture.Draw(spriteBatch, titleRect, null, titleTint, 0f, Vector2.Zero, SpriteEffects.None, 0f);
            }
            else
            {
                // Fallback to direct text rendering with perspective. The face
                // is the same one the cache entry chose for the pooled title —
                // measure, shadow and ink all stay on it.
                var titleFace = barInfo.TitleFace?.SpriteFont ?? _font;
                if (titleFace != null)
                {
                    int titleBaseY = isCenter ? 0 : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY;
                    var textX = itemBounds.X + titleOffsetX;
                    var textY = itemBounds.Y + titleBaseY + (itemBounds.Height - titleBaseY - titleFace.LineSpacing) / 2;
                    var textPosition = new Vector2(textX, textY);
                    // Same title budget as the pooled path, including the item counter
                    // when this row's title band crosses it: shrink X only, never truncate.
                    var titleBand = new Rectangle(textX, textY, 0, titleFace.LineSpacing);
                    var textScale = new Vector2(
                        ResolveDirectTitleScaleX(
                            titleFace, barInfo.TitleString, textX, titleBand, ResolveItemCounterBounds()),
                        1f);

                    // Draw shadow first with perspective
                    var shadowPosition = textPosition + DTXManiaVisualTheme.FontEffects.SongTextShadowOffset;
                    var shadowColor = DTXManiaVisualTheme.FontEffects.SongTextShadowColor * opacityFactor;
                    spriteBatch.DrawString(titleFace, barInfo.TitleString, shadowPosition, shadowColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);

                    // Draw main text with perspective
                    var textColor = SongBarRenderer.ScaleBrightness(
                        isSelected ? _selectedTextColor : barInfo.TextColor, titleBrightness) * opacityFactor;
                    spriteBatch.DrawString(titleFace, barInfo.TitleString, textPosition, textColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
                }
            }

            // Draw artist name for score nodes
            if (isCenter && barInfo.SongNode.Type == NodeType.Score && !string.IsNullOrEmpty(barInfo.SongNode.DatabaseSong?.Artist))
            {
                DrawArtistName(spriteBatch, barInfo.SongNode.DatabaseSong.Artist, itemBounds, new Vector2(scaleFactor, scaleFactor), opacityFactor);
            }

            // Bookmark star marker (drawn as an overlay so the cached title texture is not
            // invalidated when bookmark state changes). A row that is not downloaded has none.
            if (!isAway)
                DrawBookmarkGlyph(spriteBatch, barInfo.SongNode, itemBounds, opacityFactor);
        }

        /// <summary>The 26 px check or cloud of a Latest row, between the picture and the title (DTXCX-85).</summary>
        private void DrawLatestStateIcon(
            SpriteBatch spriteBatch, SongListNode node, Rectangle itemBounds, bool isCenter, float opacityFactor)
        {
            if (Icons is not { } icons)
                return;

            var icon = SongGroupBuilder.IsOnlineListRow(node) ? NeonIcon.Cloud : NeonIcon.Confirm;
            var bounds = SongSelectionUILayout.SongBars.Latest.StateIcon(itemBounds, isCenter);
            icons.Draw(
                spriteBatch, bounds, NeonIconCells.IconSource(icon), Color.White * opacityFactor,
                0f, Vector2.Zero, SpriteEffects.None, 0f);
        }

        /// <summary>
        /// Draw the bookmark star glyph at the NX offset. Renders via the SpriteFont when
        /// available, otherwise via the managed font, so the indicator stays visible in both
        /// SpriteFont-only and managed-font-only rendering modes.
        /// </summary>
        private void DrawBookmarkGlyph(SpriteBatch spriteBatch, SongListNode node, Rectangle itemBounds, float opacityFactor)
        {
            if (!SongBookmarkIndicator.ShouldShow(node) || (_font == null && _managedFont == null))
                return;

            var starPos = new Vector2(
                itemBounds.X + SongSelectionUILayout.SongBars.BookmarkStarOffsetX,
                itemBounds.Y + SongSelectionUILayout.SongBars.BookmarkStarOffsetY);
            var starColor = Color.Gold * opacityFactor;

            if (_font != null)
                spriteBatch.DrawString(_font, SongBookmarkIndicator.Glyph, starPos, starColor);
            else
                _managedFont!.DrawString(spriteBatch, SongBookmarkIndicator.Glyph, starPos, starColor);
        }

        private void DrawBasicSongItemWithPerspective(SpriteBatch spriteBatch, SongListNode node, Rectangle itemBounds, bool isSelected, bool isCenter, int barIndex, float scaleFactor, float opacityFactor)
        {
            bool isLatest = node.OnlineSong != null;
            bool isAway = SongGroupBuilder.IsOnlineListRow(node);
            float barBrightness = isAway ? SongSelectionUILayout.SongBars.Latest.BarBrightness : 1f;
            float pictureBrightness = isAway ? SongSelectionUILayout.SongBars.Latest.PictureBrightness : 1f;
            float titleBrightness = isAway ? SongSelectionUILayout.SongBars.Latest.TitleBrightness : 1f;
            var barTint = SongBarRenderer.ScaleBrightness(Color.White, barBrightness) * opacityFactor;
            // Draw item background: prefer NX-authentic skin bar textures
            var basicBarType = node.Type switch
            {
                NodeType.Score => BarType.Score,
                NodeType.Box => BarType.Box,
                _ => BarType.Other
            };
            var basicSkinTexture = GetSkinBarTexture(basicBarType, isCenter);
            var previewTexture = basicSkinTexture != null && basicBarType == BarType.Score
                ? (ResolveBasicScorePreview(node) ?? _defaultBarPreview)
                : null;
            var hasPreview = previewTexture != null;
            if (basicSkinTexture != null)
            {
                var destRect = CalculateBarTextureBounds(itemBounds, isCenter, basicSkinTexture.Width, basicSkinTexture.Height);
                basicSkinTexture.Draw(spriteBatch, destRect, null, barTint, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                if (previewTexture != null)
                {
                    DrawBarPreviewImage(spriteBatch, previewTexture, itemBounds, isCenter, opacityFactor, pictureBrightness);
                }
            }
            else if (_whitePixel != null)
            {
                // Fallback to programmatic colors
                Color backgroundColor;
                if (isCenter)
                {
                    backgroundColor = Color.Gold * 0.8f * opacityFactor;
                }
                else if (isSelected)
                {
                    backgroundColor = _selectedItemColor * opacityFactor;
                }
                else
                {
                    backgroundColor = Color.DarkBlue * 0.3f * opacityFactor;
                }

                spriteBatch.Draw(_whitePixel, itemBounds, backgroundColor);

                // Draw border for center bar with perspective
                if (isCenter)
                {
                    var borderColor = Color.Yellow * opacityFactor;
                    var borderThickness = Math.Max(1, (int)(2 * scaleFactor));

                    ChamferedBox.Border(spriteBatch, _whitePixel, itemBounds, borderThickness, borderColor);
                }
            }

            if (isLatest)
                DrawLatestStateIcon(spriteBatch, node, itemBounds, isCenter, opacityFactor);

            // Draw song title text with perspective scaling and opacity
            var text = SongBarRenderer.GetDisplayText(node);
            // BOX/BACK/RANDOM titles keep their themed colour, as in the enhanced bars.
            var baseTextColor = node.Type != NodeType.Score
                ? SongBarRenderer.GetNodeTypeColor(node, CurrentTheme)
                : isCenter ? Color.White : (isSelected ? _selectedTextColor : _textColor);
            baseTextColor = SongBarRenderer.ScaleBrightness(baseTextColor, titleBrightness);
            var textColor = baseTextColor * opacityFactor;
            var titleOffsetX = isLatest
                ? SongSelectionUILayout.SongBars.Latest.TitleOffsetX(isCenter)
                : hasPreview
                    ? (isCenter ? SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX)
                    : (int)(10 * scaleFactor);
            var textPos = new Vector2(itemBounds.X + titleOffsetX, itemBounds.Y + (int)(5 * scaleFactor));
            var textScale = new Vector2(scaleFactor, scaleFactor);

            // The bar cache picks the title's display face once per entry; the
            // basic path reads the same choice so both render modes agree. A
            // cache miss (the list changed since Update) resolves the covering
            // face per string instead of dropping straight to the UI font.
            var titleFont = _barCache.TryGetValue(node, out var cachedBarInfo)
                ? cachedBarInfo.TitleFace
                : ResolveBarTitleFace(text);

            if (_font != null)
            {
                var titleFace = titleFont?.SpriteFont ?? _font;
                // Same title budget the pooled and enhanced paths compress against,
                // including the item counter when this row's band crosses it; X
                // squeezes only, Y keeps the perspective scale.
                var titleBand = new Rectangle(
                    (int)textPos.X, (int)textPos.Y, 0,
                    (int)MathF.Ceiling(titleFace.LineSpacing * textScale.Y));
                var compressX = ResolveBasicTitleCompressX(
                    titleFace.MeasureString(text).X, textScale.X, textPos.X,
                    titleBand, ResolveItemCounterBounds());
                spriteBatch.DrawString(titleFace, text, textPos, textColor, 0f, Vector2.Zero,
                    new Vector2(textScale.X * compressX, textScale.Y), SpriteEffects.None, 0f);
            }
            else if (_managedFont != null)
            {
                // Use managed font's drawing method with scaling (if supported)
                DrawBasicTitleManaged(spriteBatch, titleFont ?? _managedFont, text, textPos, textColor,
                    counterBounds: ResolveItemCounterBounds());
            }
            else if (titleFont != null)
            {
                // Both shared UI fonts failed to load but a covering title
                // face did: draw the title on it rather than the placeholder
                // rectangle.
                DrawBasicTitleManaged(spriteBatch, titleFont, text, textPos, textColor,
                    counterBounds: ResolveItemCounterBounds());
            }
            else
            {
                // Fallback: draw a simple rectangle to show the item exists with perspective
                if (_whitePixel != null)
                {
                    var fallbackColor = (isSelected ? Color.Yellow : Color.Gray) * 0.5f * opacityFactor;
                    var textBounds = new Rectangle(
                        (int)textPos.X,
                        (int)textPos.Y,
                        itemBounds.Width - titleOffsetX - (int)(10 * scaleFactor),
                        itemBounds.Height - (int)(10 * scaleFactor)
                    );
                    spriteBatch.Draw(_whitePixel, textBounds, fallbackColor);
                }
            }

            // Draw artist name for center (selected) song — exactly once,
            // whichever title branch ran (or the rectangle fallback): the raw
            // SpriteFont path when _font exists, the managed path otherwise,
            // which resolves its own covering face and self-guards when none
            // does. Artist visibility must not depend on title-face
            // resolvability.
            if (isCenter && node.Type == NodeType.Score && !string.IsNullOrEmpty(node.DatabaseSong?.Artist))
            {
                if (_font != null)
                {
                    DrawArtistName(spriteBatch, node.DatabaseSong.Artist, itemBounds, textScale, opacityFactor);
                }
                else
                {
                    DrawArtistNameWithManagedFont(spriteBatch, node.DatabaseSong.Artist, itemBounds, textScale, opacityFactor);
                }
            }

            // Bookmark star marker (overlay so bookmark toggles don't require rebuilding any
            // cached text). Mirrors DrawBarInfoWithPerspective so the indicator appears in the
            // basic rendering path as well. A row that is not downloaded has none.
            if (!isAway)
                DrawBookmarkGlyph(spriteBatch, node, itemBounds, opacityFactor);
        }

        /// <summary>
        /// Managed-face variant of the basic-path title draw: the same
        /// screen-edge budget as the pooled and enhanced paths, squeezed
        /// through the scaled overload only when the face's width overflows —
        /// an uncompressed title keeps the plain 4-argument draw. These faces
        /// draw unscaled today, so the squeeze lands on X at scale 1.
        /// </summary>
        private static void DrawBasicTitleManaged(
            SpriteBatch spriteBatch, IFont face, string text, Vector2 textPos, Color textColor,
            Rectangle? titleBand = null, Rectangle? counterBounds = null)
        {
            titleBand ??= new Rectangle(
                (int)textPos.X, (int)textPos.Y, 0, (int)MathF.Ceiling(face.LineSpacing));
            var compressX = ResolveBasicTitleCompressX(
                face.MeasureString(text).X, 1f, textPos.X, titleBand, counterBounds);
            if (compressX < 1f)
            {
                face.DrawString(spriteBatch, text, textPos, textColor, 0f, Vector2.Zero,
                    new Vector2(compressX, 1f), SpriteEffects.None, 0f);
            }
            else
            {
                face.DrawString(spriteBatch, text, textPos, textColor);
            }
        }

        /// <summary>
        /// Draw the 44x44 preview jacket inside a song bar at the NX-authentic
        /// offset (selected barX+7/barY-3, unselected barX+31/barY+2). Shared
        /// by the enhanced and basic draw paths.
        /// </summary>
        private static void DrawBarPreviewImage(SpriteBatch spriteBatch, ITexture previewImage, Rectangle itemBounds, bool isCenter, float opacityFactor, float brightness = 1f)
        {
            int previewOffsetX = isCenter
                ? SongSelectionUILayout.SongBars.SelectedBarPreviewImageOffsetX
                : SongSelectionUILayout.SongBars.UnselectedBarPreviewImageOffsetX;
            int previewOffsetY = isCenter
                ? SongSelectionUILayout.SongBars.SelectedBarPreviewImageOffsetY
                : SongSelectionUILayout.SongBars.UnselectedBarPreviewImageOffsetY;
            int imageSize = SongSelectionUILayout.SongBars.PreviewImageSize;
            var imageDestRect = new Rectangle(
                itemBounds.X + previewOffsetX,
                itemBounds.Y + previewOffsetY,
                imageSize,
                imageSize);
            previewImage.Draw(
                spriteBatch, imageDestRect, null,
                SongBarRenderer.ScaleBrightness(Color.White, brightness) * opacityFactor,
                0f, Vector2.Zero, SpriteEffects.None, 0f);
        }

        /// <summary>
        /// Resolve a score node's own preview jacket for the basic draw path, so
        /// real artwork is not replaced by the skin default. Pure cache read —
        /// jackets load in the Update phase, so Draw never performs file I/O or
        /// image decode. Returns null when no jacket is loaded; the caller falls
        /// back to _defaultBarPreview.
        /// </summary>
        private ITexture? ResolveBasicScorePreview(SongListNode node)
        {
            if (node == null)
                return null;

            return _barCache.TryGetValue(node, out var barInfo) ? barInfo.PreviewImage : null;
        }

        /// <summary>
        /// Calculate the destination rectangle for the skin bar texture.
        /// NX: selected bar texture draws 30px higher than the bar bounds; title/lamp/preview stay at itemBounds.Y.
        /// </summary>
        private Rectangle CalculateBarTextureBounds(Rectangle itemBounds, bool isSelected, int textureWidth = -1, int textureHeight = -1)
        {
            int yOffset = isSelected ? SongSelectionUILayout.SongBars.SelectedBarTextureYOffset : 0;
            int width = textureWidth > 0 ? textureWidth : itemBounds.Width;
            int height = textureHeight > 0 ? textureHeight : itemBounds.Height;
            return new Rectangle(itemBounds.X, itemBounds.Y + yOffset, width, height);
        }

        /// <summary>
        /// Calculate the absolute position for the artist name. NX-authentic default:
        /// x = 1260 - 25 - textWidth, y = 320 (right-aligned at absolute coordinate).
        /// Skins whose selected-bar art ends higher than NX's move it via the
        /// Theme.ini layout key "SongSelect.ArtistNameY"; themeless skins keep 320.
        /// </summary>
        internal static Vector2 ResolveArtistNamePosition(float textWidth, ISkinTheme theme)
        {
            return new Vector2(
                Math.Max(0f, SongSelectionUILayout.SongBars.ArtistNameAbsoluteRightEdge - textWidth),
                theme.GetInt("SongSelect.ArtistNameY", SongSelectionUILayout.SongBars.ArtistNameAbsoluteY));
        }

        /// <summary>
        /// Extra scale applied to the artist name ("SongSelect.ArtistNameScale",
        /// default 1.0 = NX behavior) so a skin can shrink the text to fit the
        /// area its selected-bar art leaves for it.
        /// </summary>
        internal static float ResolveArtistNameScale(ISkinTheme theme)
        {
            return theme.GetFloat("SongSelect.ArtistNameScale", 1f);
        }

        private ISkinTheme CurrentTheme => _resourceManager?.CurrentTheme ?? SkinTheme.Empty;

        /// <summary>
        /// Selected bar X: "SongSelect.SelectedBarX" → NX 665. Skins whose bar art has
        /// no transparent left margin move the list right to clear the difficulty panel.
        /// </summary>
        internal static int ResolveSelectedBarX(ISkinTheme theme) =>
            theme.GetInt("SongSelect.SelectedBarX", SongSelectionUILayout.SongBars.SelectedBarX);

        /// <summary>
        /// Unselected bar X: "SongSelect.UnselectedBarX" → NX 673.
        /// </summary>
        internal static int ResolveUnselectedBarX(ISkinTheme theme) =>
            theme.GetInt("SongSelect.UnselectedBarX", SongSelectionUILayout.SongBars.UnselectedBarX);

        /// <summary>
        /// Horizontal compression for the direct-text title fallback: 1 when
        /// the face's native width fits the screen-edge budget at this bar's
        /// title origin, else the factor that squeezes X (Y stays native) so
        /// ink stays on-screen — the pooled path applies the same budget at
        /// 2x render.
        /// </summary>
        internal static float ResolveDirectTitleScaleX(
            SpriteFont face, string text, float titleLeftX,
            Rectangle? titleBand = null, Rectangle? counterBounds = null)
        {
            float nativeWidth = face.MeasureString(text).X;
            float budget = ResolveTitleBudget(titleLeftX, titleBand, counterBounds);
            return budget > 0f && nativeWidth > budget ? budget / nativeWidth : 1f;
        }

        /// <summary>
        /// Horizontal squeeze for the basic-path title: 1 when the face's
        /// drawn width (native × <paramref name="drawScaleX"/>) fits the
        /// shared screen-edge budget at this bar's title origin, else the
        /// factor that shrinks X only — the same
        /// <see cref="SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge"/>
        /// budget the pooled texture and the enhanced-path fallback
        /// compress against. Y scale is the caller's to preserve.
        /// </summary>
        internal static float ResolveBasicTitleCompressX(
            float nativeWidth, float drawScaleX, float titleLeftX,
            Rectangle? titleBand = null, Rectangle? counterBounds = null)
        {
            float drawnWidth = nativeWidth * drawScaleX;
            float budget = ResolveTitleBudget(titleLeftX, titleBand, counterBounds);
            return budget > 0f && drawnWidth > budget ? budget / drawnWidth : 1f;
        }

        private static float ResolveTitleBudget(
            float titleLeftX, Rectangle? titleBand, Rectangle? counterBounds) =>
            titleBand is { } band && counterBounds is { } counter
                ? SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                    titleLeftX, band.Top, band.Height, counter)
                : SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(titleLeftX);

        /// <summary>
        /// Colour laid over the whole list area before the bars: "SongSelect.ListBackdrop"
        /// → transparent (NX draws the stage art undimmed).
        /// </summary>
        internal static Color ResolveListBackdropColor(ISkinTheme theme) =>
            theme.GetColor("SongSelect.ListBackdrop", Color.Transparent);

        /// <summary>
        /// "SongSelect.ShowNodeComments" → true: NX opens the comment bar on BOX, BACK
        /// and RANDOM rows too; false keeps it for songs only.
        /// </summary>
        internal static bool ResolveShowNodeComments(ISkinTheme theme) =>
            theme.GetBool("SongSelect.ShowNodeComments", true);

        /// <summary>
        /// The text NX shows in the comment bar: the song comment for a score, and the
        /// CSongManager default line for a BOX or BACK node. RANDOM says what CX does: NX
        /// limits it to the cursor's level, CX picks from every song in the list.
        /// </summary>
        internal static string? GetCommentBarText(SongListNode song, int currentDifficulty)
        {
            return song.Type switch
            {
                NodeType.Score => song.DatabaseSong?.Comment,
                NodeType.Box => "Enter into the BOX.",
                NodeType.BackBox => "Exit from the BOX.",
                NodeType.Random => "Random select from the songs in this list.",
                _ => null
            };
        }

        /// <summary>
        /// Draw artist name for the currently selected song using SpriteFont.
        /// The themed artist face is used only when the actual acquired font
        /// covers the whole name; measure, truncate and ink stay on one face.
        /// </summary>
        private void DrawArtistName(SpriteBatch spriteBatch, string artistName, Rectangle itemBounds, Vector2 textScale, float opacityFactor)
        {
            if (string.IsNullOrEmpty(artistName))
                return;

            var artistFace = DisplayText.SelectCoveringFont(
                artistName, _coverageCache, _artistFont, _songTitleFont);
            var font = artistFace?.SpriteFont ?? _font;
            if (font == null)
                return;

            var theme = CurrentTheme;
            textScale *= ResolveArtistNameScale(theme);
            float maxTextWidth = ResolveArtistMaxScreenWidth(theme) / Math.Max(textScale.X, 0.001f);
            var displayArtistName = TextHelper.TruncateToWidth(artistName, maxTextWidth, font);
            var artistTextSize = font.MeasureString(displayArtistName);
            var artistPos = ResolveArtistNamePosition(artistTextSize.X * textScale.X, theme);
            var artistColor = Color.LightGray * 0.8f * opacityFactor;

            spriteBatch.DrawString(font, displayArtistName, artistPos, artistColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
        }

        /// <summary>
        /// Draw artist name for the currently selected song using ManagedFont.
        /// Mirrors <see cref="DrawArtistName"/>'s theme handling: the themed
        /// artist Y applies, "SongSelect.ArtistNameScale" shrinks the text to
        /// fit the area a skin's selected-bar art leaves for it, and the themed
        /// artist face applies only when it covers the whole name.
        /// </summary>
        private void DrawArtistNameWithManagedFont(SpriteBatch spriteBatch, string artistName, Rectangle itemBounds, Vector2 textScale, float opacityFactor)
        {
            if (string.IsNullOrEmpty(artistName))
                return;

            var artistFace = DisplayText.SelectCoveringFont(
                artistName, _coverageCache, _artistFont, _songTitleFont);
            var font = artistFace ?? _managedFont;
            if (font == null)
                return;

            var theme = CurrentTheme;
            textScale *= ResolveArtistNameScale(theme);
            float maxTextWidth = ResolveArtistMaxScreenWidth(theme) / Math.Max(textScale.X, 0.001f);
            var displayArtistName = TextHelper.TruncateToWidth(artistName, maxTextWidth, font);
            var artistTextSize = font.MeasureString(displayArtistName);
            var artistPos = ResolveArtistNamePosition(artistTextSize.X * textScale.X, theme);
            var artistColor = Color.LightGray * 0.8f * opacityFactor;

            font.DrawString(spriteBatch, displayArtistName, artistPos, artistColor,
                0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
        }

        /// <summary>
        /// The Download line at the artist's Y for a not-downloaded Latest row: its face,
        /// fitted text, scale and rendered width. Null for any other row or without a face.
        /// </summary>
        private (SpriteFont Face, string Text, float Scale, float Width)? ResolveLatestDownloadLine(
            SongListNode? song, ISkinTheme theme)
        {
            if (song == null || !SongGroupBuilder.IsOnlineListRow(song) || song.OnlineSong is not { } online)
                return null;

            string download = LatestSongsText.DownloadLine(online.Bytes);
            var face = DisplayText.SelectCoveringFont(download, _coverageCache, _artistFont, _songTitleFont)?.SpriteFont
                ?? _font;
            if (face == null)
                return null;

            float scale = ResolveArtistNameScale(theme);
            float maxWidth = SongSelectionUILayout.CommentBar.CommentTextMaxWidth / Math.Max(scale, 0.001f);
            string shown = TextHelper.TruncateToWidth(download, maxWidth, face) ?? download;
            return (face, shown, scale, face.MeasureString(shown).X * scale);
        }

        /// <summary>
        /// Room for the selected row's artist name. On a not-downloaded Latest row the
        /// Download line shares its Y, so the artist keeps to the right of it (DTXCX-85).
        /// </summary>
        private float ResolveArtistMaxScreenWidth(ISkinTheme theme) =>
            ResolveLatestDownloadLine(_restSong, theme) is { } download
                ? SongSelectionUILayout.SongBars.Latest.ArtistMaxWidth(download.Width)
                : SongSelectionUILayout.SongBars.ArtistNameAbsoluteRightEdge;

        /// <summary>
        /// Draw comment bar background and comment text for the currently selected song
        /// Renders behind song bars as per DTXManiaNX design
        /// Note: Artist names are handled by the existing song bar rendering system
        /// </summary>
        private void DrawCommentBar(SpriteBatch spriteBatch)
        {
            // Like NX, the comment changes when the list stops, not as rows pass.
            var song = _restSong;
            if (song == null)
                return;

            // A Latest song that is not downloaded shows its download facts instead of a comment.
            bool isAway = SongGroupBuilder.IsOnlineListRow(song) && song.OnlineSong != null;
            if (!isAway && song.Type != NodeType.Score && !ResolveShowNodeComments(CurrentTheme))
                return;

            var commentText = isAway ? null : GetCommentBarText(song, _currentDifficulty);
            if (!isAway && song.Type != NodeType.Score && string.IsNullOrEmpty(commentText))
                return;

            // Try to load texture if we don't have it yet and resource manager is available
            if (_commentBarTexture == null && _resourceManager != null)
            {
                LoadCommentBarTexture();
            }

            // Draw comment bar background texture - using original DTXManiaNX coordinates
            // The texture has built-in padding to align with the selected song bar
            var commentBarPosition = SongSelectionUILayout.CommentBar.Position;

            if (_commentBarTexture != null)
            {
                _commentBarTexture.Draw(spriteBatch, commentBarPosition);
            }
            else
            {
                // Fallback: Draw a simple rectangle aligned with the selected song bar
                if (_whitePixel != null)
                {
                    var fallbackRect = new Rectangle(
                        (int)commentBarPosition.X,
                        (int)commentBarPosition.Y,
                        BAR_WIDTH,
                        SongSelectionUILayout.CommentBar.FallbackHeight);
                    var fallbackColor = SongSelectionUILayout.CommentBar.FallbackColor;
                    spriteBatch.Draw(_whitePixel, fallbackRect, fallbackColor);
                }
            }

            // Draw comment text (using original DTXManiaNX coordinates)
            if (isAway)
                DrawLatestComment(spriteBatch, song);
            else if (!string.IsNullOrEmpty(commentText))
            {
                DrawCommentBarCommentText(spriteBatch, commentText);
            }
        }

        /// <summary>
        /// The comment band of a Latest song that is not downloaded (DTXCX-85): "Download
        /// 11.2 MB" in the artist's size, then the list's author and date in small type.
        /// </summary>
        private void DrawLatestComment(SpriteBatch spriteBatch, SongListNode song)
        {
            if (song.OnlineSong is not { } online)
                return;

            var theme = CurrentTheme;
            if (ResolveLatestDownloadLine(song, theme) is { } download)
            {
                var bounds = SongSelectionUILayout.SongBars.Latest.DownloadLineBounds(download.Width);
                var position = new Vector2(bounds.Left, ResolveArtistNamePosition(0f, theme).Y);
                spriteBatch.DrawString(
                    download.Face, download.Text, position, Color.White, 0f, Vector2.Zero,
                    new Vector2(download.Scale), SpriteEffects.None, 0f);
            }

            DrawCommentBarCommentText(spriteBatch, LatestSongsText.AuthorDateLine(online.Author, online.Published));
        }

        /// <summary>
        /// Draw comment text for comment bar (using original DTXManiaNX coordinates)
        /// </summary>
        private void DrawCommentBarCommentText(SpriteBatch spriteBatch, string commentText)
        {
            if (string.IsNullOrEmpty(commentText))
                return;

            // The comment bar has no themed role face, but the shared
            // song-title face still gets its per-string coverage check
            // before the CJK-capable UI font; wrap, measure and ink all stay
            // on the chosen face.
            var commentFace = ResolveCommentFace(commentText)?.SpriteFont ?? _font;
            if (commentFace == null)
                return;

            // Use font scaling and original DTXManiaNX position
            var textScale = new Vector2(SongSelectionUILayout.CommentBar.FontScale);
            var commentPosition = SongSelectionUILayout.CommentBar.CommentTextPosition;
            var maxWidth = SongSelectionUILayout.CommentBar.CommentTextMaxWidth;

            // Handle multi-line text wrapping
            var wrappedText = WrapTextToWidth(commentText, maxWidth, commentFace, textScale.X);

            // Draw each line of wrapped text
            var lineHeight = commentFace.LineSpacing * textScale.Y;
            var currentY = commentPosition.Y;

            foreach (var line in wrappedText)
            {
                var linePosition = new Vector2(commentPosition.X, currentY);
                var commentColor = Color.LightGray * 0.8f;
                spriteBatch.DrawString(commentFace, line, linePosition, commentColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
                currentY += lineHeight;
            }
        }

        /// <summary>
        /// Wrap text to fit within specified width, returning array of lines
        /// </summary>
        private string[] WrapTextToWidth(string text, float maxWidth, SpriteFont font, float scale)
        {
            if (string.IsNullOrEmpty(text) || font == null)
                return new[] { text ?? "" };

            return WrapTextWithMeasurement(text, maxWidth, line => font.MeasureString(line).X * scale);
        }

        private string[] WrapTextWithMeasurement(string text, float maxWidth, System.Func<string, float> measureText)
        {
            var words = text.Split(' ');
            var lines = new System.Collections.Generic.List<string>();
            var currentLine = "";

            foreach (var word in words)
            {
                var testLine = string.IsNullOrEmpty(currentLine) ? word : currentLine + " " + word;
                var testWidth = measureText(testLine);

                if (testWidth <= maxWidth)
                {
                    currentLine = testLine;
                }
                else
                {
                    if (!string.IsNullOrEmpty(currentLine))
                    {
                        lines.Add(currentLine);
                        currentLine = word;
                    }
                    else
                    {
                        // Single word is too long, add it anyway
                        lines.Add(word);
                    }
                }
            }

            if (!string.IsNullOrEmpty(currentLine))
            {
                lines.Add(currentLine);
            }

            return lines.ToArray();
        }

        private void UpdateSelection()
        {
            UpdateSelectionCore(forceSelectionEvent: false);
        }

        private void UpdateSelectionCore(bool forceSelectionEvent)
        {
            var previousSong = SelectedSong;

            // Update logical selection with infinite looping support
            if (_currentList != null && _currentList.Count > 0)
            {
                // Use modulo arithmetic to find the actual song for infinite looping
                int actualIndex = ((_selectedIndex % _currentList.Count) + _currentList.Count) % _currentList.Count;
                SelectedSong = _currentList[actualIndex];
            }
            else
            {
                SelectedSong = null;
            }

            // While scrolling, an event goes out for each new song at the centre;
            // when the list stops, one with IsScrollComplete settles the panels.
            bool scrollComplete = IsScrollComplete;
            bool raise = SelectedSong != previousSong
                || forceSelectionEvent
                || (scrollComplete && _selectionMovedSinceRest);
            if (scrollComplete)
                _restSong = SelectedSong;
            if (!raise)
                return;

            _selectionMovedSinceRest = !scrollComplete;
            SelectionChanged?.Invoke(this, new SongSelectionChangedEventArgs(SelectedSong, _currentDifficulty, scrollComplete));
        }

        /// <summary>
        /// Brings the bar cache in line with the current scroll position. Entries
        /// for nodes that left the window (visible bars plus the margin) are
        /// released; visible bars always get their title, margin bars a few per
        /// frame. Every bar in the window requests its jacket once, scrolling or
        /// not, as NX loads them; the decode runs off the update thread.
        /// </summary>
        private void UpdateBarCache()
        {
            if (_currentList == null || _currentList.Count == 0)
            {
                ReleaseBarCache();
                return;
            }

            int count = _currentList.Count;
            // The row the counter last passed (floor). A bar sliding in or out
            // beyond the visible rows is the first margin row below.
            int centerSongIndex = FloorDiv(_currentScrollCounter, SCROLL_UNIT);
            bool hasMargin = count >= VISIBLE_ITEMS;

            // 1. Window membership.
            _windowNodes.Clear();
            for (int barIndex = 0; barIndex < VISIBLE_ITEMS; barIndex++)
            {
                if (TryResolveVisibleSongIndex(centerSongIndex, barIndex, count, out int songIndex))
                    _windowNodes.Add(_currentList[songIndex]);
            }
            if (hasMargin)
            {
                for (int row = 1; row <= BarCacheMarginRows; row++)
                {
                    _windowNodes.Add(_currentList[GetMarginSongIndex(centerSongIndex, row, above: true, count)]);
                    _windowNodes.Add(_currentList[GetMarginSongIndex(centerSongIndex, row, above: false, count)]);
                }
            }

            // 2. Evict entries that left the window.
            _evictedNodes.Clear();
            foreach (var node in _barCache.Keys)
            {
                if (!_windowNodes.Contains(node))
                    _evictedNodes.Add(node);
            }
            foreach (var node in _evictedNodes)
            {
                if (_barCache.Remove(node, out var evicted))
                    ReleaseBarInfo(evicted);
            }

            // Online rows ask only for rows on screen at rest; local rows keep asking
            // for every cached bar, also while the list moves (DTXCX-85, spec §6).
            UpdateOnScreenNodes(count);
            foreach (var cached in _barCache.Values)
            {
                if (!SongGroupBuilder.IsOnlineListRow(cached.SongNode)
                    || _onScreenNodes.Contains(cached.SongNode))
                    continue;

                // A failed row asks again only after it left the screen and came back.
                cached.OnlinePreviewFailed = false;
                cached.OnlinePreviewRest = -1;
            }

            bool atRest = IsScrollComplete;
            var barTheme = CurrentTheme;
            int barSelectedX = ResolveSelectedBarX(barTheme);
            int barUnselectedX = ResolveUnselectedBarX(barTheme);
            int barHeight = (int)_itemHeight;
            int baseRow = centerSongIndex;
            float scrollFraction = (_currentScrollCounter - baseRow * SCROLL_UNIT) / (float)SCROLL_UNIT;
            Rectangle? counterBounds = ResolveItemCounterBounds();

            // 3. Fill: visible bars first, then the margin under a small budget.
            for (int barIndex = 0; barIndex < VISIBLE_ITEMS; barIndex++)
            {
                if (!TryResolveVisibleSongIndex(centerSongIndex, barIndex, count, out int songIndex))
                    continue;

                bool isCenter = atRest && barIndex == CENTER_INDEX;
                float row = barIndex - scrollFraction;
                var itemBounds = new Rectangle(
                    isCenter ? barSelectedX : barUnselectedX,
                    isCenter ? SELECTED_BAR_Y : GetBarY(row),
                    BAR_WIDTH, barHeight);
                var barInfo = GetOrCreateBarInfoAtRow(
                    _currentList[songIndex], renderTitle: true, itemBounds, isCenter, counterBounds);
                if (barInfo != null)
                    RequestPreviewImage(barInfo, atRest);
            }

            if (!hasMargin)
                return;

            // Margin bars request their jackets too, so a bar already has one
            // when it scrolls into view.
            int marginRenders = 0;
            for (int row = 1; row <= BarCacheMarginRows; row++)
            {
                for (int side = 0; side < 2; side++)
                {
                    var node = _currentList[GetMarginSongIndex(centerSongIndex, row, above: side == 0, count)];
                    bool attemptedBefore = _barCache.TryGetValue(node, out var existing) && existing.TitleRenderAttempted;
                    // Visible rows own row-aware titles (the item counter reserves width);
                    // the margin only arms titles for nodes that have never been attempted.
                    bool canRender = !attemptedBefore && marginRenders < MaxMarginTitleRendersPerFrame;
                    var barInfo = GetOrCreateBarInfo(node, renderTitle: canRender);
                    if (barInfo == null)
                        continue;

                    // Failed renders count too, so the budget bounds the work.
                    if (canRender && barInfo.TitleRenderAttempted)
                        marginRenders++;
                    RequestPreviewImage(barInfo, atRest);
                }
            }
        }

        /// <summary>
        /// The rows the active skin draws at the current scroll position (DTXCX-85):
        /// <see cref="VisibleRows"/> rows centred on the selected row. A small list shows
        /// only its own rows, matching <see cref="TryResolveSlidingBar"/>.
        /// </summary>
        private void UpdateOnScreenNodes(int count)
        {
            _onScreenNodes.Clear();
            int visibleRows = Math.Max(1, _visibleRows);
            int centerRow = visibleRows / 2;
            for (int slot = -centerRow; slot < visibleRows - centerRow; slot++)
            {
                if (TryResolveSlidingBar(
                        _currentScrollCounter, slot, count, out int songIndex, out _, out float alpha,
                        visibleRows, centerRow))
                {
                    _onScreenNodes.Add(_currentList[songIndex]);
                }
            }
        }

        /// <summary>
        /// Song index <paramref name="row"/> rows beyond the first (above) or last
        /// (below) visible bar, wrapping like the visible bars do.
        /// </summary>
        private static int GetMarginSongIndex(int centerSongIndex, int row, bool above, int count)
        {
            int offset = above
                ? -CENTER_INDEX - row
                : (VISIBLE_ITEMS - 1 - CENTER_INDEX) + row;
            int rawIndex = centerSongIndex + offset;
            return WrapIndex(rawIndex, count);
        }

        private static int WrapIndex(int index, int count) => ((index % count) + count) % count;

        /// <summary>The vertical band a pooled title texture occupies for a row.</summary>
        private static Rectangle PooledTitleBand(Rectangle itemBounds, bool isCenter)
        {
            int titleBaseY = isCenter ? 0 : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY;
            int displayHeight = (int)(SongSelectionUILayout.SongBars.TitleTextureHeight
                * SongSelectionUILayout.SongBars.TitleDisplayScale);
            int textY = itemBounds.Y + titleBaseY
                + (itemBounds.Height - titleBaseY - displayHeight) / 2;
            return new Rectangle(itemBounds.X, textY, 0, displayHeight);
        }

        private SongBarInfo? GetOrCreateBarInfo(SongListNode node, bool renderTitle) =>
            GetOrCreateBarInfoAtRow(node, renderTitle, itemBounds: null, isCenter: false, counterBounds: null);

        /// <summary>
        /// Returns the node's cache entry, creating it when missing. With
        /// <paramref name="renderTitle"/> the title is drawn into a pooled render
        /// target (Update phase only) using the row placement when <paramref name="itemBounds"/>
        /// is given, so a title band crossing the item counter reserves its width and is
        /// re-rendered when its placement or budget changes. The clear lamp follows the
        /// current difficulty and speed profile.
        /// </summary>
        private SongBarInfo? GetOrCreateBarInfoAtRow(
            SongListNode node, bool renderTitle, Rectangle? itemBounds, bool isCenter, Rectangle? counterBounds)
        {
            if (node == null)
                return null;

            if (!_barCache.TryGetValue(node, out var barInfo))
            {
                var titleString = SongBarRenderer.GetDisplayText(node);
                barInfo = new SongBarInfo
                {
                    SongNode = node,
                    BarType = SongBarRenderer.GetBarType(node),
                    TitleString = titleString,
                    TextColor = SongBarRenderer.GetNodeTypeColor(node, CurrentTheme),
                    // The display face is chosen once here — pooled target
                    // rendering and every direct fallback read the same choice,
                    // so no per-frame coverage scan of a stable title runs.
                    TitleFace = ResolveBarTitleFace(titleString)
                };
                _barCache[node] = barInfo;
            }

            if (renderTitle && RenderTitleTextures && _barRenderer != null && _font != null)
            {
                bool latest = node.OnlineSong != null;
                float titleLeftX = 0f;
                Rectangle? titleBand = null;
                if (itemBounds is { } bounds)
                {
                    int titleOffsetX = latest
                        ? SongSelectionUILayout.SongBars.Latest.TitleOffsetX(isCenter)
                        : (isCenter
                            ? SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX
                            : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX);
                    titleLeftX = bounds.X + titleOffsetX;
                    titleBand = PooledTitleBand(bounds, isCenter);
                }

                float requiredRenderWidth = titleBand is { } band
                    ? SongBarRenderer.ResolveMaxTitleRenderWidth(
                        CurrentTheme, latest, titleLeftX, band, counterBounds)
                    : SongBarRenderer.ResolveMaxTitleRenderWidth(CurrentTheme, latest);
                bool needsRender = !barInfo.TitleRenderAttempted
                    || MathF.Abs(barInfo.TitleRenderWidth - requiredRenderWidth) > 0.01f;
                if (needsRender)
                {
                    barInfo.TitleRenderAttempted = true;
                    var renderTarget = barInfo.TitleTexture?.Texture as RenderTarget2D;
                    ITexture? rented = null;
                    if (renderTarget == null)
                    {
                        rented = RentTitleTarget();
                        renderTarget = rented?.Texture as RenderTarget2D;
                    }

                    if (renderTarget != null && _barRenderer.RenderTitle(
                            node, renderTarget, barInfo.TitleFace?.SpriteFont,
                            titleLeftX, titleBand, counterBounds))
                    {
                        if (rented != null)
                            barInfo.TitleTexture = rented;
                    }
                    else if (rented != null)
                    {
                        _titleTargetPool.Push(rented);
                    }
                    // Remember the budget even after a failed render so it is not
                    // retried every frame until the row or its budget changes.
                    barInfo.TitleRenderWidth = requiredRenderWidth;
                }
            }

            if (_barRenderer != null
                && node.Type == NodeType.Score
                && (barInfo.DifficultyLevel != _currentDifficulty || barInfo.PlaySpeedPercent != _playSpeedPercent))
            {
                SongGroupBuilder.RenewScores(node);
                barInfo.ClearLamp = _barRenderer.GetClearLamp(node, _currentDifficulty, _playSpeedPercent);
                barInfo.DifficultyLevel = _currentDifficulty;
                barInfo.PlaySpeedPercent = _playSpeedPercent;
            }

            return barInfo;
        }

        /// <summary>
        /// The bar-title display face for one title string: the first of the
        /// themed <see cref="_barTitleFont"/> and shared
        /// <see cref="_songTitleFont"/> candidates whose actual acquired font
        /// covers every character, else null so pooled and direct paths keep
        /// the shared CJK-capable font.
        /// </summary>
        private IFont? ResolveBarTitleFace(string titleText)
        {
            return DisplayText.SelectCoveringFont(
                titleText, _coverageCache, _barTitleFont, _songTitleFont);
        }

        /// <summary>
        /// The comment-bar face for one comment string: the shared
        /// <see cref="_songTitleFont"/> when its actual acquired font covers
        /// every character, else null so the comment keeps the shared
        /// CJK-capable font.
        /// </summary>
        private IFont? ResolveCommentFace(string commentText)
        {
            return DisplayText.SelectCoveringFont(
                commentText, _coverageCache, _songTitleFont);
        }

        /// <summary>
        /// Starts the off-thread jacket decode for a score bar once, shrunk to
        /// <see cref="ThumbnailSize"/> (NX's bar thumbnail by default). A built folder asks for
        /// the jackets of its first songs instead. The result is dropped if the bar left the
        /// cache meanwhile.
        /// </summary>
        private void RequestPreviewImage(SongBarInfo barInfo, bool atRest)
        {
            if (SongGroupBuilder.IsOnlineListRow(barInfo.SongNode))
            {
                RequestOnlinePreviewImage(barInfo, atRest);
                return;
            }

            if (barInfo.PreviewImageRequested)
                return;

            bool isFolder = FolderJacketSize > 0 && barInfo.SongNode.Group != null;
            if ((barInfo.BarType != BarType.Score && !isFolder) || AssetLoader == null)
                return;

            barInfo.PreviewImageRequested = true;

            if (isFolder)
            {
                var songs = barInfo.SongNode.Children;
                barInfo.FolderJackets = new ITexture?[Math.Min(songs.Count, FolderJacketCount)];
                for (int i = 0; i < barInfo.FolderJackets.Length; i++)
                {
                    int index = i;
                    LoadJacket(
                        barInfo, songs[i], FolderJacketSize, mipmaps: true,
                        jacket => barInfo.FolderJackets[index] = jacket);
                }
                return;
            }

            LoadJacket(barInfo, barInfo.SongNode, ThumbnailSize, mipmaps: false, jacket =>
            {
                barInfo.PreviewImage?.RemoveReference();
                barInfo.PreviewImage = jacket;
            });
        }

        /// <summary>
        /// Starts an online row's picture request when the list rests with the row on
        /// screen (DTXCX-85). A request belongs to one rest: a move invalidates it, the
        /// loader drops it without an answer, and the row asks anew at the next rest.
        /// </summary>
        private void RequestOnlinePreviewImage(SongBarInfo barInfo, bool atRest)
        {
            if (AssetLoader == null || OnlineLibrary is not { } library)
                return;

            var onlineSong = barInfo.SongNode.OnlineSong;
            if (onlineSong == null || barInfo.PreviewImage != null)
                return;
            if (!atRest || !_onScreenNodes.Contains(barInfo.SongNode))
                return;

            int rest = Volatile.Read(ref _onlineRestVersion);
            if (barInfo.OnlinePreviewRest == rest)
                return;

            // The list says whether a picture exists; without one nothing is asked.
            if (!onlineSong.HasImage)
            {
                barInfo.OnlinePreviewRest = rest;
                return;
            }

            if (barInfo.OnlinePreviewFailed)
                return;

            barInfo.OnlinePreviewRest = rest;
            var wanted = new Func<bool>(() =>
                !barInfo.Released && Volatile.Read(ref _onlineRestVersion) == rest);
            AssetLoader.LoadTexture(
                async token => await library
                    .FetchFileAsync(onlineSong, OnlineFileKind.Image, wanted, token)
                    .ConfigureAwait(false),
                wanted,
                result =>
                {
                    if (barInfo.PreviewImage != null)
                    {
                        // A late duplicate is dropped and its texture released.
                        result.Texture?.RemoveReference();
                        return;
                    }

                    if (result.Texture != null)
                    {
                        barInfo.PreviewImage = result.Texture;
                        return;
                    }

                    barInfo.OnlinePreviewFailed = true;
                },
                ThumbnailSize,
                mipmaps: false);
        }

        private void LoadJacket(SongBarInfo barInfo, SongListNode song, int size, bool mipmaps, Action<ITexture> onLoaded)
        {
            var reference = SongBarRenderer.GetPreviewImageReference(song);
            if (reference == null || _failedPreviewImageReferences.Contains(reference))
                return;

            // Resolving #PREIMAGE touches the disk (File.Exists / directory listing),
            // so it runs in the loader's async path step, never on the update thread.
            var fileExists = PreviewImageFileExists;
            var listEntries = PreviewImageDirectoryEntries;
            var directoryExists = PreviewImageDirectoryExists;
            AssetLoader!.LoadTexture(
                _ => Task.FromResult(SongBarRenderer.GetResolvedPreviewImagePath(
                    song, fileExists, listEntries, directoryExists)),
                () => !barInfo.Released,
                result =>
                {
                    if (result.Texture != null)
                    {
                        onLoaded(result.Texture);
                    }
                    else if (result.CacheableFailure)
                    {
                        _failedPreviewImageReferences.Add(reference);
                    }
                },
                size,
                mipmaps);
        }

        private ITexture? RentTitleTarget()
        {
            if (_titleTargetPool.Count > 0)
                return _titleTargetPool.Pop();

            var renderTarget = _barRenderer?.CreateTitleTarget();
            return renderTarget == null
                ? null
                : new ManagedTexture(renderTarget.GraphicsDevice, renderTarget, "SongBarTitle");
        }

        /// <summary>
        /// Releases one bar: the title target returns to the pool and the jacket
        /// reference is dropped. Runs in the Update phase, so no SpriteBatch still
        /// holds these textures.
        /// </summary>
        private void ReleaseBarInfo(SongBarInfo barInfo)
        {
            barInfo.Released = true;
            if (barInfo.TitleTexture != null)
            {
                _titleTargetPool.Push(barInfo.TitleTexture);
                barInfo.TitleTexture = null;
            }

            barInfo.PreviewImage?.RemoveReference();
            barInfo.PreviewImage = null;
            foreach (var jacket in barInfo.FolderJackets)
                jacket?.RemoveReference();
            barInfo.FolderJackets = Array.Empty<ITexture?>();
            barInfo.ClearLamp = null;
        }

        private void ReleaseBarCache()
        {
            foreach (var barInfo in _barCache.Values)
                ReleaseBarInfo(barInfo);
            _barCache.Clear();
            _coverageCache.Clear();
        }

        private void DisposeTitleTargetPool()
        {
            while (_titleTargetPool.Count > 0)
                _titleTargetPool.Pop().Dispose();
        }

        private static void ReleaseManagedTexture(ref ITexture? texture)
        {
            texture?.RemoveReference();
            texture = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleaseBarCache();
                DisposeTitleTargetPool();
                _barRenderer?.Dispose();
                _barRenderer = null;
                _graphicsGenerator?.Dispose();
                _graphicsGenerator = null;

                // Release reference-counted textures
                ReleaseManagedTexture(ref _scrollbarTexture);
                ReleaseManagedTexture(ref _listHeaderTexture);
                ReleaseManagedTexture(ref _listFooterTexture);
                ReleaseManagedTexture(ref _itemNumbersTexture);
                ReleaseManagedTexture(ref _barScoreTexture);
                ReleaseManagedTexture(ref _barScoreSelectedTexture);
                ReleaseManagedTexture(ref _barBoxTexture);
                ReleaseManagedTexture(ref _barBoxSelectedTexture);
                ReleaseManagedTexture(ref _barOtherTexture);
                ReleaseManagedTexture(ref _barOtherSelectedTexture);
                ReleaseManagedTexture(ref _defaultBarPreview);
                ReleaseManagedTexture(ref _commentBarTexture);
                _skinBarTexturesLoaded = false;
            }

            base.Dispose(disposing);
        }

        #endregion
    }

    #region Event Args

    public class SongSelectionChangedEventArgs : EventArgs
    {
        public SongListNode? SelectedSong { get; }
        public int CurrentDifficulty { get; }
        public bool IsScrollComplete { get; }

        public SongSelectionChangedEventArgs(SongListNode? selectedSong, int currentDifficulty, bool isScrollComplete)
        {
            SelectedSong = selectedSong;
            CurrentDifficulty = currentDifficulty;
            IsScrollComplete = isScrollComplete;
        }
    }

    public class DifficultyChangedEventArgs : EventArgs
    {
        public SongListNode Song { get; }
        public int NewDifficulty { get; }

        public DifficultyChangedEventArgs(SongListNode song, int newDifficulty)
        {
            Song = song;
            NewDifficulty = newDifficulty;
        }
    }

    public class SongActivatedEventArgs : EventArgs
    {
        public SongListNode Song { get; }
        public int Difficulty { get; }

        public SongActivatedEventArgs(SongListNode song, int difficulty)
        {
            Song = song;
            Difficulty = difficulty;
        }
    }

    #endregion
}
