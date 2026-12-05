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
using System.Linq;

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
    /// </summary>
    public class SongListDisplay : UIElement
    {
        #region Constants

        // Use centralized layout constants from SongSelectionUILayout
        private const int VISIBLE_ITEMS = SongSelectionUILayout.SongBars.VisibleItems;
        private const int CENTER_INDEX = SongSelectionUILayout.SongBars.CenterIndex;
        private const int SCROLL_UNIT = SongSelectionUILayout.SongBars.ScrollUnit;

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
        // Unselected bars: Fixed X:673 (vertical list formation)
        private const int SELECTED_BAR_X = SongSelectionUILayout.SongBars.SelectedBarX;
        private const int SELECTED_BAR_Y = SongSelectionUILayout.SongBars.SelectedBarY;
        private const int UNSELECTED_BAR_X = SongSelectionUILayout.SongBars.UnselectedBarX;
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
        private int _selectedIndex;
        private int _targetScrollCounter;
        private int _currentScrollCounter;
        private double _scrollStepElapsedMs;
        private int _currentDifficulty;
        private int _playSpeedPercent = PlaySpeedRange.Default;
        private SpriteFont? _font;
        private IFont? _managedFont;
        private Texture2D? _whitePixel;

        // Visual properties
        private Color _backgroundColor = Color.Black * 0.7f;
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
        // Jackets whose decode failed stay on the default preview until RefreshDisplay;
        // a missing or guard-rejected file is not listed, so it is tried again once
        // its bar leaves the cache window and comes back.
        private readonly HashSet<string> _failedPreviewImagePaths = new(AppPaths.SkinPathComparer);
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
        /// Whether an empty list draws the generic "No songs found" fallback. Flat song-select
        /// tabs disable it because the stage owns their pending/empty/error status copy.
        /// </summary>
        public bool ShowEmptyListMessage { get; set; } = true;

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

        /// <summary>
        /// Whether scrolling has completed (target matches current position)
        /// </summary>
        public bool IsScrollComplete => _targetScrollCounter == _currentScrollCounter;        /// <summary>
                                                                                              /// Current song list
                                                                                              /// </summary>
        public List<SongListNode> CurrentList
        {
            get => _currentList;
            set
            {
                _currentList = value ?? new List<SongListNode>();
                _selectedIndex = 0;
                _targetScrollCounter = 0;
                _currentScrollCounter = 0;
                UpdateSelection();
            }
        }

        /// <summary>
        /// Selected index in the current list
        /// </summary>
        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (_currentList == null || _currentList.Count == 0)
                    return;

                // Allow infinite navigation - don't clamp the index
                if (value != _selectedIndex)
                {
                    _selectedIndex = value;
                    UpdateScrollTarget();
                    UpdateSelection();
                }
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
        /// Move selection to next song (DTXManiaNX curved layout style)
        /// </summary>
        public void MoveNext()
        {
            if (_currentList == null || _currentList.Count == 0)
                return;

            // Move to next song without wrapping (infinite visual looping handled in display)
            _selectedIndex = _selectedIndex + 1;

            // Update scroll target immediately for responsive feel
            _targetScrollCounter = _selectedIndex * SCROLL_UNIT;

            UpdateSelection();
        }

        /// <summary>
        /// Move selection to previous song (DTXManiaNX curved layout style)
        /// </summary>
        public void MovePrevious()
        {
            if (_currentList == null || _currentList.Count == 0)
                return;

            // Move to previous song without wrapping (infinite visual looping handled in display)
            _selectedIndex = _selectedIndex - 1;

            // Update scroll target immediately for responsive feel
            _targetScrollCounter = _selectedIndex * SCROLL_UNIT;

            UpdateSelection();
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

            _selectedIndex = index;
            _currentDifficulty = Math.Clamp(difficulty, 0, 4);

            // The projection is already at its final row, so keep the current and
            // target counters aligned and report a scroll-complete selection event.
            _targetScrollCounter = index * SCROLL_UNIT;
            _currentScrollCounter = _targetScrollCounter;

            UpdateSelectionCore(forceSelectionEvent: true);
        }

        /// <summary>
        /// Cycle through available difficulties
        /// </summary>
        public void CycleDifficulty()
        {
            if (SelectedSong?.Scores == null)
                return;

            // Find next available difficulty
            int startDifficulty = _currentDifficulty;
            do
            {
                _currentDifficulty = (_currentDifficulty + 1) % 5;
            }
            while (_currentDifficulty != startDifficulty &&
                   (SelectedSong.Scores.Length <= _currentDifficulty || SelectedSong.Scores[_currentDifficulty] == null));

            DifficultyChanged?.Invoke(this, new DifficultyChangedEventArgs(SelectedSong, _currentDifficulty));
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
            _failedPreviewImagePaths.Clear();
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

            // Draw background
            if (_whitePixel != null)
            {
                spriteBatch.Draw(_whitePixel, bounds, _backgroundColor);
            }

            // Draw comment bar (behind song bars)
            DrawCommentBar(spriteBatch);

            // Draw song items
            DrawSongItems(spriteBatch, bounds);

            // Draw item counter (NX-authentic: "currentIndex/totalCount")
            DrawItemCounter(spriteBatch);

            // Draw scrollbar (NX-authentic: 12px wide at right edge)
            DrawScrollbar(spriteBatch);

            base.OnDraw(spriteBatch, deltaTime);
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Draw item counter "currentIndex/totalCount" at NX-authentic position (1260, 620)
        /// </summary>
        private void DrawItemCounter(SpriteBatch spriteBatch)
        {
            if (_currentList == null || _currentList.Count == 0 || _font == null)
                return;

            // Calculate actual display index (1-based, wrapping)
            int actualIndex = ((_selectedIndex % _currentList.Count) + _currentList.Count) % _currentList.Count;
            var counterText = $"{actualIndex + 1}/{_currentList.Count}";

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

        private void UpdateScrollTarget()
        {
            // In DTXManiaNX curved layout, the target scroll counter directly corresponds to the selected song
            // The center position (bar 5) always shows the selected song
            _targetScrollCounter = _selectedIndex * SCROLL_UNIT;
        }

        /// <summary>
        /// NX-style easing on a fixed 2 ms step, independent of frame rate.
        /// </summary>
        private void UpdateScrollAnimation(double deltaTime)
        {
            if (_targetScrollCounter == _currentScrollCounter)
            {
                _scrollStepElapsedMs = 0.0;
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
        /// Resolves the logical song shown in one of the fixed 13 bar slots.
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
            songIndex = -1;
            if (songCount <= 0 || barIndex < 0 || barIndex >= VISIBLE_ITEMS)
                return false;

            int offset = barIndex - CENTER_INDEX;
            if (songCount < VISIBLE_ITEMS)
            {
                int firstOffset = -Math.Min(CENTER_INDEX, (songCount - 1) / 2);
                int lastOffset = firstOffset + songCount - 1;
                if (offset < firstOffset || offset > lastOffset)
                    return false;
            }

            int rawIndex = centerSongIndex + offset;
            songIndex = ((rawIndex % songCount) + songCount) % songCount;
            return true;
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

            // Calculate center song index based on scroll position
            int centerSongIndex = _currentScrollCounter / SCROLL_UNIT;

            // Draw 13 visible bars using DTXManiaNX current implementation (vertical list layout)
            for (int barIndex = 0; barIndex < VISIBLE_ITEMS; barIndex++)
            {
                if (!TryResolveVisibleSongIndex(
                        centerSongIndex,
                        barIndex,
                        _currentList.Count,
                        out int songIndex))
                {
                    continue;
                }

                var node = _currentList[songIndex];

                // DTXManiaNX Current Implementation: Vertical List Layout
                // Selected bar (index 5): X:665, Y:269 (special position, curves out from list)
                // Unselected bars: Fixed X:673 (vertical list formation)
                int barX, barY;
                if (barIndex == CENTER_INDEX)
                {
                    // Selected bar uses special position
                    barX = SELECTED_BAR_X;
                    barY = SELECTED_BAR_Y;
                }
                else
                {
                    // Unselected bars use fixed X position with Y from original coordinates
                    barX = UNSELECTED_BAR_X;
                    barY = OriginalCurvedCoordinates[barIndex].Y;
                }

                // Apply minimal visual effects (current implementation uses simplified effects)
                var scaleFactor = BarScaleFactors[barIndex];
                var opacityFactor = BarOpacityFactors[barIndex];

                // Calculate dimensions (current implementation uses fixed width)
                var barWidth = BAR_WIDTH;
                var barHeight = (int)_itemHeight;                // Create item bounds using vertical list coordinates
                var itemBounds = new Rectangle(barX, barY, barWidth, barHeight);                // Bar 5 (CENTER_INDEX) is always the selected position in DTXManiaNX
                bool isSelected = (barIndex == CENTER_INDEX);
                bool isCenter = isSelected; // Center bar is the selected bar

                DrawSongItemWithPerspective(spriteBatch, node, itemBounds, isSelected, isCenter, barIndex, scaleFactor, opacityFactor);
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
            // Apply opacity to all colors
            var opacity = Color.White * opacityFactor;

            // Draw background: prefer NX-authentic skin bar textures, fall back to programmatic
            var skinBarTexture = GetSkinBarTexture(barInfo.BarType, isCenter);
            if (skinBarTexture != null)
            {
                // NX: draw skin at natural size (1:1 pixels, not scaled to BAR_WIDTH).
                // Selected skin (640x96) drawn at Y-30; unselected skin (620x48) at Y+0.
                var destRect = CalculateBarTextureBounds(itemBounds, isCenter, skinBarTexture.Width, skinBarTexture.Height);
                skinBarTexture.Draw(spriteBatch, destRect, null, Color.White * opacityFactor, 0f, Vector2.Zero, SpriteEffects.None, 0f);
            }
            else if (_graphicsGenerator != null)
            {
                var backgroundTexture = _graphicsGenerator.GenerateBarTypeBackground(itemBounds.Width, itemBounds.Height, barInfo.BarType, isSelected, isCenter);
                if (backgroundTexture != null)
                {
                    backgroundTexture.Draw(spriteBatch, new Vector2(itemBounds.X, itemBounds.Y), null);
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
                DrawBarPreviewImage(spriteBatch, previewImage, itemBounds, isCenter, opacityFactor);
            }

            // Draw title (NX-authentic X offset: selected=barX+55, unselected=barX+78)
            if (barInfo.TitleTexture != null)
            {
                int titleOffsetX = isCenter
                    ? SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX
                    : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX;
                int titleBaseY = isCenter ? 0 : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY;
                var textX = itemBounds.X + titleOffsetX;
                // Display at 0.5x scale (the texture is rendered at 2x)
                var displayScale = SongSelectionUILayout.SongBars.TitleDisplayScale;
                var displayHeight = barInfo.TitleTexture.Height * displayScale;
                var textY = itemBounds.Y + titleBaseY + (itemBounds.Height - titleBaseY - (int)displayHeight) / 2;
                var textPosition = new Vector2(textX, textY);
                var textScale = new Vector2(displayScale, displayScale);
                barInfo.TitleTexture.Draw(spriteBatch, textPosition, textScale, 0f, Vector2.Zero);
            }
            else if (_font != null)
            {
                // Fallback to direct text rendering with perspective
                int titleOffsetX = isCenter
                    ? SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX
                    : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX;
                int titleBaseY = isCenter ? 0 : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY;
                var textX = itemBounds.X + titleOffsetX;
                var textY = itemBounds.Y + titleBaseY + (itemBounds.Height - titleBaseY - _font.LineSpacing) / 2;
                var textPosition = new Vector2(textX, textY);
                var textScale = Vector2.One;

                // Draw shadow first with perspective
                var shadowPosition = textPosition + DTXManiaVisualTheme.FontEffects.SongTextShadowOffset;
                var shadowColor = DTXManiaVisualTheme.FontEffects.SongTextShadowColor * opacityFactor;
                spriteBatch.DrawString(_font, barInfo.TitleString, shadowPosition, shadowColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);

                // Draw main text with perspective
                var textColor = (isSelected ? _selectedTextColor : barInfo.TextColor) * opacityFactor;
                spriteBatch.DrawString(_font, barInfo.TitleString, textPosition, textColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
            }

            // Draw artist name for score nodes
            if (isCenter && barInfo.SongNode.Type == NodeType.Score && !string.IsNullOrEmpty(barInfo.SongNode.DatabaseSong?.Artist))
            {
                DrawArtistName(spriteBatch, barInfo.SongNode.DatabaseSong.Artist, itemBounds, new Vector2(scaleFactor, scaleFactor), opacityFactor);
            }

            // Bookmark star marker (drawn as an overlay so the cached title texture is not
            // invalidated when bookmark state changes).
            DrawBookmarkGlyph(spriteBatch, barInfo.SongNode, itemBounds, opacityFactor);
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
                basicSkinTexture.Draw(spriteBatch, destRect, null, Color.White * opacityFactor, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                if (previewTexture != null)
                {
                    DrawBarPreviewImage(spriteBatch, previewTexture, itemBounds, isCenter, opacityFactor);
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

            // Draw song title text with perspective scaling and opacity
            var text = SongBarRenderer.GetDisplayText(node);
            var baseTextColor = isCenter ? Color.White : (isSelected ? _selectedTextColor : _textColor);
            var textColor = baseTextColor * opacityFactor;
            var titleOffsetX = hasPreview
                ? (isCenter ? SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX : SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX)
                : (int)(10 * scaleFactor);
            var textPos = new Vector2(itemBounds.X + titleOffsetX, itemBounds.Y + (int)(5 * scaleFactor));
            var textScale = new Vector2(scaleFactor, scaleFactor);

            if (_font != null)
            {
                spriteBatch.DrawString(_font, text, textPos, textColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);

                // Draw artist name for center (selected) song
                if (isCenter && node.Type == NodeType.Score && !string.IsNullOrEmpty(node.DatabaseSong?.Artist))
                {
                    DrawArtistName(spriteBatch, node.DatabaseSong.Artist, itemBounds, textScale, opacityFactor);
                }
            }
            else if (_managedFont != null)
            {
                // Use managed font's drawing method with scaling (if supported)
                _managedFont.DrawString(spriteBatch, text, textPos, textColor);

                // Draw artist name for center (selected) song
                if (isCenter && node.Type == NodeType.Score && !string.IsNullOrEmpty(node.DatabaseSong?.Artist))
                {
                    DrawArtistNameWithManagedFont(spriteBatch, node.DatabaseSong.Artist, itemBounds, textScale, opacityFactor);
                }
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

            // Bookmark star marker (overlay so bookmark toggles don't require rebuilding any
            // cached text). Mirrors DrawBarInfoWithPerspective so the indicator appears in the
            // basic rendering path as well.
            DrawBookmarkGlyph(spriteBatch, node, itemBounds, opacityFactor);
        }

        /// <summary>
        /// Draw the 44x44 preview jacket inside a song bar at the NX-authentic
        /// offset (selected barX+7/barY-3, unselected barX+31/barY+2). Shared
        /// by the enhanced and basic draw paths.
        /// </summary>
        private static void DrawBarPreviewImage(SpriteBatch spriteBatch, ITexture previewImage, Rectangle itemBounds, bool isCenter, float opacityFactor)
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
            previewImage.Draw(spriteBatch, imageDestRect, null, Color.White * opacityFactor, 0f, Vector2.Zero, SpriteEffects.None, 0f);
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
        /// Draw artist name for the currently selected song using SpriteFont
        /// </summary>
        private void DrawArtistName(SpriteBatch spriteBatch, string artistName, Rectangle itemBounds, Vector2 textScale, float opacityFactor)
        {
            if (string.IsNullOrEmpty(artistName) || _font == null)
                return;

            var theme = CurrentTheme;
            textScale *= ResolveArtistNameScale(theme);
            float maxTextWidth = SongSelectionUILayout.SongBars.ArtistNameAbsoluteRightEdge / Math.Max(textScale.X, 0.001f);
            var displayArtistName = TextHelper.TruncateToWidth(artistName, maxTextWidth, _font);
            var artistTextSize = _font.MeasureString(displayArtistName);
            var artistPos = ResolveArtistNamePosition(artistTextSize.X * textScale.X, theme);
            var artistColor = Color.LightGray * 0.8f * opacityFactor;

            spriteBatch.DrawString(_font, displayArtistName, artistPos, artistColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
        }

        /// <summary>
        /// Draw artist name for the currently selected song using ManagedFont.
        /// Mirrors <see cref="DrawArtistName"/>'s theme handling: the themed
        /// artist Y applies, and "SongSelect.ArtistNameScale" shrinks the text
        /// to fit the area a skin's selected-bar art leaves for it.
        /// </summary>
        private void DrawArtistNameWithManagedFont(SpriteBatch spriteBatch, string artistName, Rectangle itemBounds, Vector2 textScale, float opacityFactor)
        {
            if (string.IsNullOrEmpty(artistName) || _managedFont == null)
                return;

            var theme = CurrentTheme;
            textScale *= ResolveArtistNameScale(theme);
            float maxTextWidth = SongSelectionUILayout.SongBars.ArtistNameAbsoluteRightEdge / Math.Max(textScale.X, 0.001f);
            var displayArtistName = TextHelper.TruncateToWidth(artistName, maxTextWidth, _managedFont);
            var artistTextSize = _managedFont.MeasureString(displayArtistName);
            var artistPos = ResolveArtistNamePosition(artistTextSize.X * textScale.X, theme);
            var artistColor = Color.LightGray * 0.8f * opacityFactor;

            _managedFont.DrawString(spriteBatch, displayArtistName, artistPos, artistColor,
                0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
        }

        /// <summary>
        /// Draw comment bar background and comment text for the currently selected song
        /// Renders behind song bars as per DTXManiaNX design
        /// Note: Artist names are handled by the existing song bar rendering system
        /// </summary>
        private void DrawCommentBar(SpriteBatch spriteBatch)
        {
            if (SelectedSong == null || SelectedSong.Type != NodeType.Score)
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
            if (!string.IsNullOrEmpty(SelectedSong.DatabaseSong?.Comment))
            {
                DrawCommentBarCommentText(spriteBatch, SelectedSong.DatabaseSong.Comment);
            }
        }



        /// <summary>
        /// Draw comment text for comment bar (using original DTXManiaNX coordinates)
        /// </summary>
        private void DrawCommentBarCommentText(SpriteBatch spriteBatch, string commentText)
        {
            if (string.IsNullOrEmpty(commentText) || _font == null)
                return;

            // Use font scaling and original DTXManiaNX position
            var textScale = new Vector2(SongSelectionUILayout.CommentBar.FontScale);
            var commentPosition = SongSelectionUILayout.CommentBar.CommentTextPosition;
            var maxWidth = SongSelectionUILayout.CommentBar.CommentTextMaxWidth;

            // Handle multi-line text wrapping
            var wrappedText = WrapTextToWidth(commentText, maxWidth, _font, textScale.X);

            // Draw each line of wrapped text
            var lineHeight = _font.LineSpacing * textScale.Y;
            var currentY = commentPosition.Y;

            foreach (var line in wrappedText)
            {
                var linePosition = new Vector2(commentPosition.X, currentY);
                var commentColor = Color.LightGray * 0.8f;
                spriteBatch.DrawString(_font, line, linePosition, commentColor, 0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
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

            if (SelectedSong != previousSong || forceSelectionEvent)
            {
                SelectionChanged?.Invoke(this, new SongSelectionChangedEventArgs(SelectedSong, _currentDifficulty, IsScrollComplete));
            }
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
            int centerSongIndex = _currentScrollCounter / SCROLL_UNIT;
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

            // 3. Fill: visible bars first, then the margin under a small budget.
            for (int barIndex = 0; barIndex < VISIBLE_ITEMS; barIndex++)
            {
                if (!TryResolveVisibleSongIndex(centerSongIndex, barIndex, count, out int songIndex))
                    continue;

                var barInfo = GetOrCreateBarInfo(_currentList[songIndex], renderTitle: true);
                if (barInfo != null)
                    RequestPreviewImage(barInfo);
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
                    bool canRender = marginRenders < MaxMarginTitleRendersPerFrame;
                    bool attemptedBefore = _barCache.TryGetValue(node, out var existing) && existing.TitleRenderAttempted;
                    var barInfo = GetOrCreateBarInfo(node, renderTitle: canRender);
                    if (barInfo == null)
                        continue;

                    // Failed renders count too, so the budget bounds the work.
                    if (canRender && !attemptedBefore && barInfo.TitleRenderAttempted)
                        marginRenders++;
                    RequestPreviewImage(barInfo);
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
            return ((rawIndex % count) + count) % count;
        }

        /// <summary>
        /// Returns the node's cache entry, creating it when missing. With
        /// <paramref name="renderTitle"/> the title is drawn into a pooled render
        /// target (Update phase only). The clear lamp follows the current
        /// difficulty and speed profile.
        /// </summary>
        private SongBarInfo? GetOrCreateBarInfo(SongListNode node, bool renderTitle)
        {
            if (node == null)
                return null;

            if (!_barCache.TryGetValue(node, out var barInfo))
            {
                barInfo = new SongBarInfo
                {
                    SongNode = node,
                    BarType = SongBarRenderer.GetBarType(node),
                    TitleString = SongBarRenderer.GetDisplayText(node),
                    TextColor = SongBarRenderer.GetNodeTypeColor(node)
                };
                _barCache[node] = barInfo;
            }

            if (renderTitle && !barInfo.TitleRenderAttempted && _barRenderer != null && _font != null)
            {
                barInfo.TitleRenderAttempted = true;
                var target = RentTitleTarget();
                if (target?.Texture is RenderTarget2D renderTarget && _barRenderer.RenderTitle(node, renderTarget))
                    barInfo.TitleTexture = target;
                else if (target != null)
                    _titleTargetPool.Push(target);
            }

            if (_barRenderer != null
                && node.Type == NodeType.Score
                && (barInfo.DifficultyLevel != _currentDifficulty || barInfo.PlaySpeedPercent != _playSpeedPercent))
            {
                barInfo.ClearLamp = _barRenderer.GetClearLamp(node, _currentDifficulty, _playSpeedPercent);
                barInfo.DifficultyLevel = _currentDifficulty;
                barInfo.PlaySpeedPercent = _playSpeedPercent;
            }

            return barInfo;
        }

        /// <summary>
        /// Starts the off-thread jacket decode for a score bar once, shrunk to
        /// the bar's 44 px thumbnail like NX. The result is dropped if the bar
        /// left the cache meanwhile.
        /// </summary>
        private void RequestPreviewImage(SongBarInfo barInfo)
        {
            if (barInfo.PreviewImageRequested)
                return;

            if (barInfo.BarType != BarType.Score || AssetLoader == null)
                return;

            barInfo.PreviewImageRequested = true;

            var path = SongBarRenderer.GetResolvedPreviewImagePath(barInfo.SongNode);
            if (path == null || _failedPreviewImagePaths.Contains(path))
                return;

            AssetLoader.LoadTexture(
                () => path,
                () => !barInfo.Released,
                result =>
                {
                    if (result.Texture != null)
                    {
                        barInfo.PreviewImage?.RemoveReference();
                        barInfo.PreviewImage = result.Texture;
                    }
                    else if (result.CacheableFailure)
                    {
                        _failedPreviewImagePaths.Add(path);
                    }
                },
                SongSelectionUILayout.SongBars.PreviewImageSize);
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
            barInfo.ClearLamp = null;
        }

        private void ReleaseBarCache()
        {
            foreach (var barInfo in _barCache.Values)
                ReleaseBarInfo(barInfo);
            _barCache.Clear();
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
