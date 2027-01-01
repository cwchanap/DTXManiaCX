using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;

// Type alias for SongScore to use the EF Core entity
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;
using SongChart = DTXMania.Game.Lib.Song.Entities.SongChart;
using EInstrumentPart = DTXMania.Game.Lib.Song.Entities.EInstrumentPart;

namespace DTXMania.Game.Lib.Song.Components
{
    /// <summary>
    /// DTXManiaNX-compatible status panel for displaying detailed song information
    /// Equivalent to CActSelectStatusPanel from DTXManiaNX
    /// </summary>
    /// <remarks>
    /// LIFETIME CONTRACT: This panel loads ~12 reference-counted ITexture handles
    /// in <see cref="InitializeAuthenticGraphics"/>, which must be called once after
    /// construction before the panel is drawn. The handles are released in
    /// <see cref="Dispose(bool)"/>. The panel is owned by SongSelectionStage's
    /// UIManager (added as a child of _mainPanel), and SongSelectionStage rebuilds
    /// the entire UIManager on every Activate/Deactivate cycle — so a fresh
    /// SongStatusPanel is constructed and re-loaded with fresh textures each time
    /// the stage activates. Do NOT cache a SongStatusPanel instance across
    /// activations: the previous UIManager's Dispose cascades to this panel and
    /// releases all 12 handles, leaving the fields pointing at disposed textures.
    /// If the UIManager-rebuild contract ever changes, InitializeAuthenticGraphics
    /// must be re-called before any Draw, or the panel will hit the
    /// ManagedTexture use-after-dispose Debug.Assert.
    /// </remarks>
    public class SongStatusPanel : UIElement
    {
        #region Constants

        private static readonly Vector2 StandaloneBpmOrigin = new(490, 385);

        #endregion

        #region Fields

        private readonly object _updateLock = new object();
        private SongListNode? _currentSong;
        private int _currentDifficulty;
        private int _playSpeedPercent = PlaySpeedRange.Default;
        private SpriteFont? _font;
        private SpriteFont? _smallFont;
        private IFont? _managedFont;
        private IFont? _managedSmallFont;
        private Texture2D? _whitePixel;

        // Visual properties using DTXManiaNX theme
        private DefaultGraphicsGenerator? _graphicsGenerator;
        private GraphicsDevice? _cachedGraphicsDevice;

        // DTXManiaNX authentic graphics (Phase 3). All ~12 ITexture handles below
        // are loaded by InitializeAuthenticGraphics and released by Dispose; see
        // the class-level LIFETIME CONTRACT remark for the rebuild-on-activate
        // invariant the stage relies on.
        private ITexture? _statusPanelTexture;
        private IResourceManager? _resourceManager;

        // BPM background texture for 5_BPM.png support
        private ITexture? _bpmBackgroundTexture;

        // Difficulty panel texture for 5_difficulty panel.png support
        private ITexture? _difficultyPanelTexture;

        // Difficulty frame texture for 5_difficulty frame.png support (selection highlight)
        private ITexture? _difficultyFrameTexture;

        // Graph panel textures for 5_graph panel drums.png and 5_graph panel guitar bass.png support
        private ITexture? _graphPanelDrumsTexture;
        private ITexture? _graphPanelGuitarBassTexture;

        // Skill point panel background texture (5_skill point panel.png)
        private ITexture? _skillPointPanelTexture;

        // DTXManiaNX bitmap number fonts for panel numbers (replace approximate system-font
        // rendering so numbers sit pixel-aligned inside the panel boxes — matches NX).
        private ITexture? _difficultyNumberTexture;   // 5_level number.png  (250x28): level + skill-point value
        private ITexture? _achievementNumberTexture;  // 5_skill number.png  (138x20): achievement rate per cell
        private ITexture? _achievementMaxTexture;      // 5_skill max.png     (53x20):  100% badge
        private ITexture? _bpmNumberTexture;           // 5_bpm font.png      (132x20): BPM / length / total notes
        private ITexture? _consoleFontTexture;         // Console font 8x16.png (256x256): difficulty label row

        // Skill/rank icon texture for 5_skill icon.png support (D8: performance history)
        private ITexture? _skillIconTexture;
        private const int RankIconWidth = 35; // NX: nRankW = 35; 10 icons x 35px = 350px total width
        private const int RankIconOffsetX = 7; // NX: rank icon anchor = nBoxX + 7
        private const int FCBadgeOffsetX = 42; // NX: FC badge anchor = nBoxX + 42
        private const int RankIconOffsetY = 15; // NX: GetCellContentPosition uses cellTop + 20; icon anchor is cellTop + 5

        // Performance optimization: Cache generated background texture
        private ITexture? _cachedBackgroundTexture;
        private Rectangle _cachedBackgroundSize;

        // Layout constants from DTXManiaNX theme
        private float LINE_HEIGHT => DTXManiaVisualTheme.Layout.StatusLineHeight;
        private float SECTION_SPACING => DTXManiaVisualTheme.Layout.StatusSectionSpacing;
        private float INDENT => DTXManiaVisualTheme.Layout.StatusPanelPadding;

        #endregion

        #region Properties

        /// <summary>
        /// Whether the BPM background should use standalone positioning
        /// </summary>
        public bool UseStandaloneBPMBackground { get; set; } = false;

        /// <summary>
        /// Font for main text. Null until injected.
        /// </summary>
        public SpriteFont? Font
        {
            get => _font;
            set => _font = value;
        }

        /// <summary>
        /// Font for smaller text. Null until injected.
        /// </summary>
        public SpriteFont? SmallFont
        {
            get => _smallFont;
            set => _smallFont = value;
        }

        /// <summary>
        /// Managed font for advanced text rendering. Null until injected.
        /// </summary>
        public IFont? ManagedFont
        {
            get => _managedFont;
            set
            {
                _managedFont = value;
                _font = value?.SpriteFont; // Update SpriteFont reference
            }
        }

        /// <summary>
        /// Managed font for smaller text. Null until injected.
        /// </summary>
        public IFont? ManagedSmallFont
        {
            get => _managedSmallFont;
            set
            {
                _managedSmallFont = value;
                _smallFont = value?.SpriteFont; // Update SpriteFont reference
            }
        }

        /// <summary>
        /// White pixel texture for backgrounds. Null until injected.
        /// </summary>
        public Texture2D? WhitePixel
        {
            get => _whitePixel;
            set => _whitePixel = value;
        }

        /// <summary>
        /// Optional folder breadcrumb to render at the top of the panel.
        /// Set when the song selection list is in filtered (flat) mode so the
        /// player can see where the selected song lives in the hierarchy.
        /// Empty = nothing rendered.
        /// </summary>
        public string FolderHint { get; set; } = "";

        /// <summary>
        /// Exact play-speed profile used by score, rank, skill, and graph displays.
        /// </summary>
        public int PlaySpeedPercent
        {
            get
            {
                lock (_updateLock)
                    return _playSpeedPercent;
            }
            set
            {
                lock (_updateLock)
                    _playSpeedPercent = value;
            }
        }

        /// <summary>
        /// Initialize graphics generator for enhanced rendering
        /// </summary>
        public void InitializeGraphicsGenerator(GraphicsDevice graphicsDevice, RenderTarget2D? renderTarget)
        {

            // Cache GraphicsDevice for later use
            _cachedGraphicsDevice = graphicsDevice;

            _graphicsGenerator?.Dispose();
            _graphicsGenerator = null;

            if (renderTarget != null)
            {
                // HPA-796: the generator borrows the stage-owned WhitePixel; it never owns it.
                // The generator's constructor throws on a null white pixel, preserving the
                // previous fail-fast when the skin system has not produced one.
                _graphicsGenerator = new DefaultGraphicsGenerator(graphicsDevice, renderTarget, WhitePixel!);
            }
            else
            {
                _graphicsGenerator = null;
            }

            // Pre-generate panel background and BPM fallback so draw-time never switches render targets
            if (_graphicsGenerator != null)
            {
                _graphicsGenerator.PreGenerateCommonTextures(
                    (int)Size.X, (int)Size.Y, 0, 0);

                // Pre-generate BPM fallback texture for skins that lack 5_BPM.png
                _graphicsGenerator.GenerateBPMBackground(
                    (int)SongSelectionUILayout.BPMSection.Size.X,
                    (int)SongSelectionUILayout.BPMSection.Size.Y, true);
            }
        }

        /// <summary>
        /// Initialize DTXManiaNX authentic graphics (Phase 3)
        /// </summary>
        public void InitializeAuthenticGraphics(IResourceManager resourceManager)
        {

            _resourceManager = resourceManager;

            LoadStatusPanelGraphics();
            LoadBPMBackgroundTexture();
            LoadDifficultyPanelTexture();
            LoadDifficultyFrameTexture();
            LoadGraphPanelTextures();
            LoadSkillPointPanelTexture();
            LoadSkillIconTexture();
            LoadNumberFontTextures();
            // Level number font will be loaded when graphics generator is initialized

        }

        private void LoadStatusPanelGraphics()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _statusPanelTexture);

            try
            {
                // Load DTXManiaNX status panel background
                _statusPanelTexture = _resourceManager.LoadTexture(TexturePath.SongStatusPanel);
            }
            catch (Exception)
            {
                _statusPanelTexture = null;
            }
        }

        /// <summary>
        /// Load the authentic 5_BPM.png background texture
        /// </summary>
        private void LoadBPMBackgroundTexture()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _bpmBackgroundTexture);

            try
            {
                _bpmBackgroundTexture = _resourceManager.LoadTexture(TexturePath.BpmBackground);
            }
            catch (Exception)
            {
                _bpmBackgroundTexture = null;
            }
        }

        /// <summary>
        /// Load the authentic 5_difficulty panel.png texture
        /// </summary>
        private void LoadDifficultyPanelTexture()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _difficultyPanelTexture);

            try
            {
                _difficultyPanelTexture = _resourceManager.LoadTexture(TexturePath.DifficultyPanel);
            }
            catch (Exception)
            {
                _difficultyPanelTexture = null;
            }
        }

        private void LoadDifficultyFrameTexture()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _difficultyFrameTexture);

            try
            {
                _difficultyFrameTexture = _resourceManager.LoadTexture(TexturePath.DifficultyFrame);
            }
            catch (Exception)
            {
                _difficultyFrameTexture = null;
            }
        }

        /// <summary>
        /// Load the authentic graph panel textures for drums and guitar/bass modes
        /// </summary>
        private void LoadGraphPanelTextures()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _graphPanelDrumsTexture);
            ReleaseManagedTexture(ref _graphPanelGuitarBassTexture);

            try
            {
                _graphPanelDrumsTexture = _resourceManager.LoadTexture(TexturePath.GraphPanelDrums);
            }
            catch (Exception)
            {
                _graphPanelDrumsTexture = null;
            }

            try
            {
                _graphPanelGuitarBassTexture = _resourceManager.LoadTexture(TexturePath.GraphPanelGuitarBass);
            }
            catch (Exception)
            {
                _graphPanelGuitarBassTexture = null;
            }
        }

        /// <summary>
        /// Load skill point panel background texture (5_skill point panel.png 187x64)
        /// </summary>
        private void LoadSkillPointPanelTexture()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _skillPointPanelTexture);

            try
            {
                _skillPointPanelTexture = _resourceManager.LoadTexture(TexturePath.SkillPointPanel);
            }
            catch (Exception)
            {
                _skillPointPanelTexture = null;
            }
        }

        /// <summary>
        /// Load skill/rank icon texture for performance history display in difficulty grid (D8)
        /// </summary>
        private void LoadSkillIconTexture()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _skillIconTexture);

            try
            {
                _skillIconTexture = _resourceManager.LoadTexture(TexturePath.SkillIcon);
            }
            catch (Exception)
            {
                _skillIconTexture = null;
            }
        }

        /// <summary>
        /// Load DTXManiaNX bitmap number fonts used for the panel numbers. Each is optional;
        /// when a texture is missing the draw code falls back to the system font.
        /// </summary>
        private void LoadNumberFontTextures()
        {
            if (_resourceManager == null)
                return;

            ReleaseManagedTexture(ref _difficultyNumberTexture);
            ReleaseManagedTexture(ref _achievementNumberTexture);
            ReleaseManagedTexture(ref _achievementMaxTexture);
            ReleaseManagedTexture(ref _bpmNumberTexture);
            ReleaseManagedTexture(ref _consoleFontTexture);

            _difficultyNumberTexture = TryLoadNumberFont(TexturePath.SongSelectDifficultyNumber, "difficulty number font");
            _achievementNumberTexture = TryLoadNumberFont(TexturePath.SongSelectAchievementNumber, "achievement number font");
            _achievementMaxTexture = TryLoadNumberFont(TexturePath.SongSelectAchievementMax, "achievement MAX badge");
            _bpmNumberTexture = TryLoadNumberFont(TexturePath.SongSelectBpmNumber, "BPM number font");
            _consoleFontTexture = TryLoadNumberFont(TexturePath.ConsoleFont, "console font");
        }

        private ITexture? TryLoadNumberFont(string path, string displayName)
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

        #endregion

        #region Constructor

        public SongStatusPanel()
        {
            Size = SongSelectionUILayout.StatusPanel.Size;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Update the displayed song information
        /// Thread-safe method to prevent state corruption during rapid updates
        /// </summary>
        /// <param name="song">Song to display</param>
        /// <param name="difficulty">Current difficulty level</param>
        public void UpdateSongInfo(SongListNode? song, int difficulty)
        {
            UpdateSongInfo(song, difficulty, PlaySpeedPercent);
        }

        /// <summary>
        /// Updates the displayed song and selects one exact score-speed profile.
        /// </summary>
        public void UpdateSongInfo(
            SongListNode? song,
            int difficulty,
            int playSpeedPercent)
        {
            // Force immediate state update - no lazy updates
            lock (_updateLock)
            {
                _currentSong = song;
                _currentDifficulty = difficulty;
                _playSpeedPercent = playSpeedPercent;
            }
        }

        /// <summary>
        /// Dispose of resources
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cachedBackgroundTexture?.Dispose();
                _cachedBackgroundTexture = null;
                _graphicsGenerator?.Dispose();
                _graphicsGenerator = null;
                // Release reference-counted textures managed by ResourceManager.
                ReleaseManagedTexture(ref _statusPanelTexture);
                ReleaseManagedTexture(ref _bpmBackgroundTexture);
                ReleaseManagedTexture(ref _difficultyPanelTexture);
                ReleaseManagedTexture(ref _difficultyFrameTexture);
                ReleaseManagedTexture(ref _graphPanelDrumsTexture);
                ReleaseManagedTexture(ref _graphPanelGuitarBassTexture);
                ReleaseManagedTexture(ref _skillPointPanelTexture);
                ReleaseManagedTexture(ref _skillIconTexture);
                ReleaseManagedTexture(ref _difficultyNumberTexture);
                ReleaseManagedTexture(ref _achievementNumberTexture);
                ReleaseManagedTexture(ref _achievementMaxTexture);
                ReleaseManagedTexture(ref _bpmNumberTexture);
                ReleaseManagedTexture(ref _consoleFontTexture);
            }
            base.Dispose(disposing);
        }

        #endregion

        #region Protected Methods

        [ExcludeFromCodeCoverage]
        protected override void OnDraw(SpriteBatch spriteBatch, double deltaTime)
        {
            if (!Visible)
            {
                return;
            }

            var bounds = Bounds;            // Debug logging removed for cleaner code

            // Draw background using DTXManiaNX styling
            DrawBackground(spriteBatch, bounds);

            // Draw content - try fonts in order of preference
            if (_currentSong != null && (_font != null || _managedFont != null))
            {
                DrawSongInfo(spriteBatch, bounds);
            }
            else
            {
                DrawNoSongMessage(spriteBatch, bounds);
            }

            // Folder-hint overlay (top of panel) — drawn last so it sits on top of the background.
            if (!string.IsNullOrEmpty(FolderHint) && _font != null)
            {
                var pos = new Microsoft.Xna.Framework.Vector2(
                    AbsolutePosition.X + SongSelectionUILayout.FolderHintOverlay.OffsetX,
                    AbsolutePosition.Y + SongSelectionUILayout.FolderHintOverlay.OffsetY);
                spriteBatch.DrawString(_font, "From: " + FolderHint, pos, Microsoft.Xna.Framework.Color.LightGray);
            }

            base.OnDraw(spriteBatch, deltaTime);
        }

        #endregion

        #region Private Methods

        private static void ReleaseManagedTexture(ref ITexture? texture)
        {
            texture?.RemoveReference();
            texture = null;
        }

        private void DrawBackground(SpriteBatch spriteBatch, Rectangle bounds)
        {
            // When the skin supplies a status-panel texture, draw it alone. NX's
            // 5_status panel.png is intentionally (near-)transparent — the difficulty
            // and graph panels provide their own backgrounds. Painting a generated
            // opaque fill behind a transparent skin produced a visible black square
            // behind the drum panel, so the fallback fills are only used when the
            // skin provides no texture at all.
            if (_statusPanelTexture != null)
            {
                var sourceRect = new Rectangle(0, 0, _statusPanelTexture.Width, _statusPanelTexture.Height);
                spriteBatch.Draw(_statusPanelTexture.Texture, bounds, sourceRect, Color.White);
                return;
            }

            if (_graphicsGenerator != null)
            {
                if (_cachedBackgroundTexture == null || _cachedBackgroundSize != bounds)
                {
                    _cachedBackgroundTexture?.Dispose();
                    _cachedBackgroundTexture = _graphicsGenerator.GeneratePanelBackground(bounds.Width, bounds.Height, true);
                    _cachedBackgroundSize = bounds;
                }
                _cachedBackgroundTexture?.Draw(spriteBatch, new Vector2(bounds.X, bounds.Y));
            }
            else if (_whitePixel != null)
            {
                spriteBatch.Draw(_whitePixel, bounds, DTXManiaVisualTheme.SongSelection.StatusBackground);

                var borderColor = DTXManiaVisualTheme.SongSelection.StatusBorder;
                var borderThickness = SongSelectionUILayout.Spacing.BorderThickness;
                ChamferedBox.Border(spriteBatch, _whitePixel, bounds, borderThickness, borderColor);
            }
        }

        private void DrawSongInfo(SpriteBatch spriteBatch, Rectangle bounds)
        {
            // Thread-safe capture of current state
            SongListNode? currentSong;
            int currentDifficulty;
            int playSpeedPercent;

            lock (_updateLock)
            {
                currentSong = _currentSong;
                currentDifficulty = _currentDifficulty;
                playSpeedPercent = _playSpeedPercent;
            }

            // Check for songs (including those with database metadata) 
            var scoresLength = currentSong?.Scores?.Length ?? 0;
            var hasDatabase = currentSong?.DatabaseSong != null;

            if (currentSong != null && currentSong.Type == NodeType.Score && (scoresLength > 0 || hasDatabase))
            {
                // Draw DTXManiaNX authentic layout
                DrawDTXManiaNXLayout(
                    spriteBatch,
                    bounds,
                    currentSong,
                    currentDifficulty,
                    playSpeedPercent);
            }
            else
            {
                // Draw simplified info for non-score items
                DrawSimplifiedInfo(spriteBatch, bounds, currentSong, currentDifficulty);
            }
        }

        private void DrawDTXManiaNXLayout(
            SpriteBatch spriteBatch,
            Rectangle bounds,
            SongListNode currentSong,
            int currentDifficulty,
            int playSpeedPercent)
        {
            // Draw BPM and song duration section (top area)
            DrawBPMSection(spriteBatch, bounds, currentSong, currentDifficulty);

            // Draw skill point section (above BPM)
            DrawSkillPointSection(
                spriteBatch,
                bounds,
                currentSong,
                currentDifficulty,
                playSpeedPercent);

            // Draw 3×5 difficulty grid (main area)
            DrawDifficultyGrid(
                spriteBatch,
                bounds,
                currentSong,
                currentDifficulty,
                playSpeedPercent);

            // Draw graph panel area (bottom area)
            DrawGraphPanel(
                spriteBatch,
                bounds,
                currentSong,
                currentDifficulty,
                playSpeedPercent);
        }

        private void DrawSimplifiedInfo(SpriteBatch spriteBatch, Rectangle bounds, SongListNode? currentSong, int currentDifficulty)
        {
            var padding = SongSelectionUILayout.Spacing.CellPadding;
            float y = bounds.Y + padding;
            float x = bounds.X + padding;

            // Draw song type indicator
            DrawSongTypeInfo(spriteBatch, ref x, ref y, bounds.Width - (padding * 2), currentSong, currentDifficulty);
        }

        private void DrawSongTypeInfo(SpriteBatch spriteBatch, ref float x, ref float y, float maxWidth, SongListNode? currentSong, int currentDifficulty)
        {
            string typeText = currentSong?.Type switch
            {
                NodeType.Score => "♪ SONG",
                NodeType.Box => "📁 FOLDER",
                NodeType.BackBox => "⬅ BACK",
                NodeType.Random => "🎲 RANDOM",
                _ => "UNKNOWN"
            };

            DrawTextWithShadow(spriteBatch, _font, typeText, new Vector2(x, y), DTXManiaVisualTheme.SongSelection.StatusValueText);
            y += LINE_HEIGHT + SECTION_SPACING;

            // Draw title
            var title = currentSong?.DisplayTitle ?? "Unknown";
            if (title.Length > 30)
                title = title.Substring(0, 27) + "...";

            DrawTextWithShadow(spriteBatch, _font, title, new Vector2(x, y), DTXManiaVisualTheme.SongSelection.StatusValueText);
            y += LINE_HEIGHT + SECTION_SPACING;
        }

        #region DTXManiaNX Authentic Layout Methods

        private void DrawBPMSection(SpriteBatch spriteBatch, Rectangle bounds, SongListNode currentSong, int currentDifficulty)
        {
            // Get the chart for the current difficulty, not just the primary chart
            var chart = currentSong.GetCurrentDifficultyChart(currentDifficulty);
            if (chart == null)
                return;

            // Draw BMP background texture first (5_BPM.png or fallback)
            DrawBPMBackground(spriteBatch);

            var bpmOrigin = GetBpmBackgroundOrigin();
            var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;
            float lengthTextX = bpmOrigin.X + ResolveBpmLengthTextX(theme);
            float bpmTextX = bpmOrigin.X + ResolveBpmValueTextX(theme);

            var formattedDuration = FormatDuration(chart.Duration);

            // Preferred path: NX bitmap font (5_bpm font.png, 20px tall) centered in the dark boxes.
            if (_bpmNumberTexture != null)
            {
                float numberHeight = 20f * StatusNumberScale;
                float lengthBitmapY = bpmOrigin.Y + SongSelectionUILayout.BPMSection.LengthBoxTop
                                      + (SongSelectionUILayout.BPMSection.DarkBoxHeight - numberHeight) / 2f;
                float bpmBitmapY = bpmOrigin.Y + SongSelectionUILayout.BPMSection.BPMBoxTop
                                   + (SongSelectionUILayout.BPMSection.DarkBoxHeight - numberHeight) / 2f;

                DrawBpmNumberBitmap(spriteBatch, lengthTextX, lengthBitmapY, formattedDuration);

                if (chart.Bpm > 0)
                {
                    // NX: string.Format("{0,3:###}", bpm) — right-aligned in a 3-char field.
                    var bpmText = string.Format(CultureInfo.InvariantCulture, "{0,3:###}", Math.Round(chart.Bpm));
                    DrawBpmNumberBitmap(spriteBatch, bpmTextX, bpmBitmapY, bpmText);
                }
                return;
            }

            // System-font fallback. Compute positions using actual font metrics for centering.
            var font = _smallFont ?? _font;
            float lineH = font?.LineSpacing ?? 16f;
            float lengthY = bpmOrigin.Y + SongSelectionUILayout.BPMSection.LengthBoxTop
                            + (SongSelectionUILayout.BPMSection.DarkBoxHeight - lineH) / 2f;
            float bpmY = bpmOrigin.Y + SongSelectionUILayout.BPMSection.BPMBoxTop
                            + (SongSelectionUILayout.BPMSection.DarkBoxHeight - lineH) / 2f;

            // When using authentic 5_BPM.png, don't draw redundant labels
            bool useAuthenticTexture = _bpmBackgroundTexture != null;

            var durationText = useAuthenticTexture ? formattedDuration : $"Length: {formattedDuration}";
            DrawTextWithShadow(spriteBatch, font, durationText, new Vector2(lengthTextX, lengthY), DTXManiaVisualTheme.SongSelection.StatusValueText);

            if (chart.Bpm > 0)
            {
                var bpmText = useAuthenticTexture ? $"{chart.Bpm:F0}" : $"BPM: {chart.Bpm:F0}";
                DrawTextWithShadow(spriteBatch, font, bpmText, new Vector2(bpmTextX, bpmY), DTXManiaVisualTheme.SongSelection.StatusValueText);
            }
        }

        /// <summary>
        /// Draw BPM background using authentic texture or fallback generation
        /// </summary>
        private void DrawBPMBackground(SpriteBatch spriteBatch)
        {
            // Determine position and size based on standalone mode
            Vector2 position = GetBpmBackgroundOrigin();
            Vector2 size = SongSelectionUILayout.BPMSection.Size;

            // Draw 5_BPM.png at natural size (187x67) so the text positions align with icon areas.
            // NX draws at (nBPM位置X, nBPM位置Y) without scaling.
            if (_bpmBackgroundTexture != null)
            {
                try
                {
                    _bpmBackgroundTexture.Draw(spriteBatch, position);
                }
                catch (ObjectDisposedException)
                {
                    _bpmBackgroundTexture = null;
                }
            }
            else if (_graphicsGenerator != null)
            {
                // Generate fallback background texture when 5_BPM.png is unavailable
                try
                {
                    var fallbackTexture = _graphicsGenerator.GenerateBPMBackground((int)size.X, (int)size.Y, true);
                    if (fallbackTexture != null)
                    {
                        fallbackTexture.Draw(spriteBatch, position);
                        // Note: Don't dispose here - texture is cached and managed by DefaultGraphicsGenerator
                    }
                }
                catch (Exception)
                {
                    DrawSimpleBPMBackground(spriteBatch, position, size);
                }
            }
            else
            {
                // Draw simple background when no graphics generator is available
                DrawSimpleBPMBackground(spriteBatch, position, size);
            }
        }

        private Vector2 GetBpmBackgroundOrigin()
        {
            return UseStandaloneBPMBackground
                ? StandaloneBpmOrigin
                : ResolveBpmPlatePosition(_resourceManager?.CurrentTheme ?? SkinTheme.Empty);
        }

        /// <summary>
        /// Where 5_BPM.png is drawn: "SongSelect.BpmPlateY" → NX (32, 258).
        /// </summary>
        internal static Vector2 ResolveBpmPlatePosition(ISkinTheme theme) => new(
            SongSelectionUILayout.BPMSection.X,
            theme.GetInt("SongSelect.BpmPlateY", SongSelectionUILayout.BPMSection.Y));

        /// <summary>
        /// Duration text X relative to the plate: "SongSelect.BpmLengthTextX" → NX 100.
        /// </summary>
        internal static int ResolveBpmLengthTextX(ISkinTheme theme) =>
            theme.GetInt("SongSelect.BpmLengthTextX", SongSelectionUILayout.BPMSection.LengthTextX);

        /// <summary>
        /// BPM text X relative to the plate: "SongSelect.BpmValueTextX" → NX 103.
        /// </summary>
        internal static int ResolveBpmValueTextX(ISkinTheme theme) =>
            theme.GetInt("SongSelect.BpmValueTextX", SongSelectionUILayout.BPMSection.BPMTextX);

        /// <summary>
        /// Draw simple BPM background fallback
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawSimpleBPMBackground(SpriteBatch spriteBatch, Vector2 position, Vector2 size)
        {
            if (_whitePixel != null)
            {
                var rect = new Rectangle((int)position.X, (int)position.Y, (int)size.X, (int)size.Y);
                spriteBatch.Draw(_whitePixel, rect, Color.DarkBlue * 0.7f);

                // Draw border
                var borderThickness = SongSelectionUILayout.Spacing.BorderThickness;
                var borderColor = Color.Blue;
                ChamferedBox.Border(spriteBatch, _whitePixel, rect, borderThickness, borderColor);
            }
        }

        /// <summary>
        /// Draw graph panel background using authentic DTXManiaNX texture
        /// </summary>
        private void DrawGraphPanelBackground(SpriteBatch spriteBatch, Vector2 position, Vector2 size)
        {
            // Determine which texture to use based on instrument mode
            var isDrumsMode = GetInstrumentFromDifficulty(_currentDifficulty) == "DRUMS";
            var graphPanelTexture = isDrumsMode ? _graphPanelDrumsTexture : _graphPanelGuitarBassTexture;

            // Try to use the authentic graph panel texture first
            if (graphPanelTexture != null)
            {
                try
                {
                    // Scale the texture to fit the panel bounds
                    var sourceRect = new Rectangle(0, 0, graphPanelTexture.Width, graphPanelTexture.Height);
                    var destinationRect = new Rectangle((int)position.X, (int)position.Y, (int)size.X, (int)size.Y);
                    graphPanelTexture.Draw(spriteBatch, destinationRect, sourceRect, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                }
                catch (ObjectDisposedException)
                {
                    // Texture was disposed, clear reference and draw fallback
                    if (isDrumsMode)
                        _graphPanelDrumsTexture = null;
                    else
                        _graphPanelGuitarBassTexture = null;

                    DrawFallbackGraphPanelBackground(spriteBatch, position, size);
                }
            }
            else
            {
                // Draw fallback background when authentic texture is unavailable
                DrawFallbackGraphPanelBackground(spriteBatch, position, size);
            }
        }

        /// <summary>
        /// Draw fallback graph panel background when authentic texture is unavailable
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawFallbackGraphPanelBackground(SpriteBatch spriteBatch, Vector2 position, Vector2 size)
        {
            if (_whitePixel != null)
            {
                var rect = new Rectangle((int)position.X, (int)position.Y, (int)size.X, (int)size.Y);
                // Use a more subtle background instead of black
                spriteBatch.Draw(_whitePixel, rect, Color.DarkGray * 0.3f);

                // Draw border
                var borderThickness = SongSelectionUILayout.Spacing.BorderThickness;
                var borderColor = Color.Gray;
                ChamferedBox.Border(spriteBatch, _whitePixel, rect, borderThickness, borderColor);
            }
        }

        private const string UnplayedSkillText = "---";

        /// <summary>Formats a played score's best skill, or a placeholder when unplayed.</summary>
        internal static string ResolveHighSkillText(SongScore score)
        {
            return score?.HasBeenPlayed == true
                ? SkillValueFormatter.Format(score.HighSkill)
                : UnplayedSkillText;
        }

        /// <summary>Width of NX's skill field: "{0,6:##0.00}" is five 20px columns and a 10px point.</summary>
        private const int SkillFieldWidth = 5 * 20 + 10;

        /// <summary>
        /// Left x of the skill value in the panel's dark box. NX draws a played skill as
        /// "{0,6:##0.00}" from the box's left edge, so values right-align in a 6-column
        /// field. The unplayed placeholder is centred in the box.
        /// </summary>
        internal static float ResolveSkillValueX(string text)
        {
            float boxLeft = SongSelectionUILayout.SkillPointSection.X + SongSelectionUILayout.SkillPointSection.DarkBoxLeft;
            int width = MeasureDifficultyNumberWidth(text);
            return text == UnplayedSkillText
                ? boxLeft + (SongSelectionUILayout.SkillPointSection.DarkBoxWidth - width) / 2f
                : boxLeft + Math.Max(0, SkillFieldWidth - width);
        }

        internal static int MeasureDifficultyNumberWidth(string text)
        {
            int width = 0;
            foreach (var c in text)
                width += DifficultyNumberAdvance(c);
            return width;
        }

        [ExcludeFromCodeCoverage]
        private void DrawSkillPointSection(
            SpriteBatch spriteBatch,
            Rectangle bounds,
            SongListNode currentSong,
            int currentDifficulty,
            int playSpeedPercent)
        {
            var score = ResolveScore(
                currentSong,
                currentDifficulty,
                playSpeedPercent);
            if (score == null)
                return;

            // NX: txSkillPointPanel.tDraw2D(device, 32, 180) — natural size 187x64
            var skillPanelPosition = SongSelectionUILayout.SkillPointSection.Position;

            if (_skillPointPanelTexture != null)
            {
                _skillPointPanelTexture.Draw(spriteBatch, skillPanelPosition);
            }
            else if (_whitePixel != null)
            {
                var skillPanelSize = SongSelectionUILayout.SkillPointSection.Size;
                var skillPanelRect = new Rectangle((int)skillPanelPosition.X, (int)skillPanelPosition.Y, (int)skillPanelSize.X, (int)skillPanelSize.Y);
                spriteBatch.Draw(_whitePixel, skillPanelRect, Color.DarkBlue * 0.7f);
            }

            var skillValue = ResolveHighSkillText(score);

            // Preferred path: NX difficulty bitmap font (5_level number.png, 28px tall).
            // NX: tDrawSkillPoints(32 + 60, 200, strSP), right-aligned in a 6-column field.
            if (_difficultyNumberTexture != null)
            {
                float skillBitmapX = ResolveSkillValueX(skillValue);
                float skillBitmapY = SongSelectionUILayout.SkillPointSection.Y + SongSelectionUILayout.SkillPointSection.DarkBoxTop
                                     + (SongSelectionUILayout.SkillPointSection.DarkBoxHeight - 28) / 2f;
                DrawDifficultyNumberBitmap(spriteBatch, skillBitmapX, skillBitmapY, skillValue);
                return;
            }

            // System-font fallback positioned dynamically using actual font metrics.
            var skillFont = _smallFont ?? _font;
            float skillLineH = skillFont?.LineSpacing ?? 16f;
            float skillTextX = SongSelectionUILayout.SkillPointSection.X + SongSelectionUILayout.SkillPointSection.DarkBoxLeft + 8f;
            if (skillValue == UnplayedSkillText && skillFont != null)
                skillTextX = SongSelectionUILayout.SkillPointSection.X + SongSelectionUILayout.SkillPointSection.DarkBoxLeft
                             + (SongSelectionUILayout.SkillPointSection.DarkBoxWidth - skillFont.MeasureString(skillValue).X) / 2f;
            float skillTextY = SongSelectionUILayout.SkillPointSection.Y + SongSelectionUILayout.SkillPointSection.DarkBoxTop
                               + (SongSelectionUILayout.SkillPointSection.DarkBoxHeight - skillLineH) / 2f;
            DrawTextWithShadow(spriteBatch, skillFont, skillValue, new Vector2(skillTextX, skillTextY), Color.Yellow);
        }

        private void DrawDifficultyGrid(
            SpriteBatch spriteBatch,
            Rectangle bounds,
            SongListNode currentSong,
            int currentDifficulty,
            int playSpeedPercent)
        {
            // Draw difficulty panel background texture if available
            if (_difficultyPanelTexture != null)
            {
                // In DTXManiaNX, the difficulty panel texture includes a header row (DRUMS/GUITAR/BASS labels)
                // above the 5 cell rows. The texture must be drawn with the header ABOVE the first cell row.
                // Header height = texture height - (5 rows × cellHeight) = 321 - 300 = 21px
                var topLeftCellPosition = SongSelectionUILayout.DifficultyGrid.GetCellPosition(4, 0);
                int cellRows = 5;
                int cellHeight = SongSelectionUILayout.DifficultyGrid.CellHeight;
                int headerHeight = _difficultyPanelTexture.Height - (cellRows * cellHeight);
                var texturePosition = new Vector2(topLeftCellPosition.X, topLeftCellPosition.Y - headerHeight);
                _difficultyPanelTexture.Draw(spriteBatch, texturePosition);
            }

            // Get all available charts for this song
            var availableCharts = GetAvailableChartsWithLevels();

            // Create a 2D array to store which chart belongs at each grid position
            ChartLevelInfo?[,] gridCharts = new ChartLevelInfo?[5, 3]; // [row, column]

            // The chart GetCurrentDifficultyChart resolves wins any cell collision
            // so the cell shows the chart that actually plays; among the rest the
            // higher level still wins (HPA-732).
            var resolvedChart = currentSong.GetCurrentDifficultyChart(currentDifficulty);

            // Map charts to their actual level positions based on SET.def chart level
            foreach (var chart in availableCharts)
            {
                // Calculate grid row from SET.def chart level: L1 → row 0, L2 → row 1, L3 → row 2, L5 → row 4, etc.
                int gridRow = chart.Chart.DifficultyLevel - 1;

                // Clamp to valid grid range (0-4) 
                int clampedGridRow = Math.Clamp(gridRow, 0, 4);

                // Column is determined by instrument: 0=Drums, 1=Bass, 2=Guitar (NX order)
                int gridColumn = chart.InstrumentColumn;

                // Place chart at this grid position (if valid)
                if (clampedGridRow >= 0 && clampedGridRow < 5 && gridColumn >= 0 && gridColumn < 3)
                {
                    // If there's already a chart at this position, keep the higher level one
                    var existingChart = gridCharts[clampedGridRow, gridColumn];
                    if (existingChart == null
                        || ReferenceEquals(chart.Chart, resolvedChart)
                        || (!ReferenceEquals(existingChart.Chart, resolvedChart)
                            && chart.Level > existingChart.Level))
                    {
                        gridCharts[clampedGridRow, gridColumn] = chart;
                    }
                }
            }

            // Draw only cells that have chart data (optimization: skip empty cells)
            for (int i = 0; i < 5; i++) // 5 difficulty levels (rows)
            {
                for (int j = 0; j < 3; j++) // 3 instruments (columns)
                {
                    // Get the chart that belongs at this grid position (or null if none)
                    var chartForThisPosition = gridCharts[i, j];

                    // Only draw cells that have chart data (skip empty "--" cells for performance)
                    if (chartForThisPosition != null)
                    {
                        // Use SongSelectionUILayout method to get cell content position (moved down 20px from panel)
                        var cellContentPosition = SongSelectionUILayout.DifficultyGrid.GetCellContentPosition(i, j);
                        DrawDifficultyCell(
                            spriteBatch,
                            (int)cellContentPosition.X,
                            (int)cellContentPosition.Y,
                            i,
                            j,
                            chartForThisPosition,
                            playSpeedPercent);
                    }
                }
            }

            // Draw difficulty frame texture over the currently selected cell
            DrawDifficultyFrame(spriteBatch);

            if (!UsesCellDifficultyLabels(_resourceManager?.CurrentTheme ?? SkinTheme.Empty))
                DrawDifficultyLabelRow(spriteBatch, gridCharts, resolvedChart);
        }

        /// <summary>
        /// Where the difficulty names go: "SongSelect.DifficultyLabelStyle" → "row" (NX:
        /// one console-font row above the grid); "cell" draws each name inside its cell.
        /// </summary>
        internal static bool UsesCellDifficultyLabels(ISkinTheme theme) =>
            string.Equals(
                theme.GetString("SongSelect.DifficultyLabelStyle", "row")?.Trim(),
                "cell",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The NX label for each difficulty slot (row): the authored SET.def label of
        /// the chart in that row, drums column first. Slots without a label are empty.
        /// </summary>
        internal static string[] GetDifficultyRowLabels(ChartLevelInfo?[,] gridCharts)
        {
            var labels = new string[5];
            for (int row = 0; row < 5; row++)
            {
                labels[row] = string.Empty;
                for (int column = 0; column < 3; column++)
                {
                    var label = gridCharts[row, column]?.Chart?.DifficultyLabel?.Trim();
                    if (!string.IsNullOrEmpty(label))
                    {
                        labels[row] = label;
                        break;
                    }
                }
            }

            return labels;
        }

        /// <summary>
        /// Source cell of <paramref name="ch"/> in Console font 8x16.png (NX CCharacterConsole):
        /// printable ASCII in 16-glyph rows, the white set at (0,0) and the red set at (0,128).
        /// Null for characters the console font cannot print (they still advance one cell).
        /// </summary>
        internal static Rectangle? GetConsoleGlyphSource(char ch, bool red)
        {
            if (ch < ' ' || ch > '~')
                return null;

            const int regionSize = 128;
            int index = ch - ' ';
            int glyphWidth = SongSelectionUILayout.DifficultyGrid.ConsoleGlyphWidth;
            int glyphHeight = SongSelectionUILayout.DifficultyGrid.ConsoleGlyphHeight;
            return new Rectangle(
                (index % 16) * glyphWidth,
                (red ? regionSize : 0) + (index / 16) * glyphHeight,
                glyphWidth,
                glyphHeight);
        }

        /// <summary>
        /// NX label row: slot i's label at (140 + i * 110, 352) in the console font, red
        /// for the selected slot. Without the console font the small font stands in.
        /// </summary>
        private void DrawDifficultyLabelRow(SpriteBatch spriteBatch, ChartLevelInfo?[,] gridCharts, SongChart? resolvedChart)
        {
            var labels = GetDifficultyRowLabels(gridCharts);
            int selectedRow = resolvedChart != null ? Math.Clamp(resolvedChart.DifficultyLevel - 1, 0, 4) : -1;
            int maxChars = SongSelectionUILayout.DifficultyGrid.LabelRowMaxChars;

            for (int row = 0; row < labels.Length; row++)
            {
                var label = labels[row];
                if (label.Length == 0)
                    continue;
                if (label.Length > maxChars)
                    label = label.Substring(0, maxChars);

                bool selected = row == selectedRow;
                var position = new Vector2(
                    SongSelectionUILayout.DifficultyGrid.LabelRowX + row * SongSelectionUILayout.DifficultyGrid.LabelRowSpacing,
                    SongSelectionUILayout.DifficultyGrid.LabelRowY);

                if (_consoleFontTexture != null && IsConsolePrintable(label))
                {
                    float x = position.X;
                    foreach (var ch in label)
                    {
                        var source = GetConsoleGlyphSource(ch, selected);
                        if (source.HasValue)
                            _consoleFontTexture.Draw(spriteBatch, new Vector2(x, position.Y), source.Value);
                        x += SongSelectionUILayout.DifficultyGrid.ConsoleGlyphWidth;
                    }
                }
                else
                {
                    DrawFittedLabel(spriteBatch, label, position, selected ? Color.Red : Color.White);
                }
            }
        }

        /// <summary>True when the console font has a glyph for every character of <paramref name="text"/>.</summary>
        internal static bool IsConsolePrintable(string text)
        {
            foreach (var ch in text)
            {
                if (ch < ' ' || ch > '~')
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Horizontal scale that fits a font-drawn label into its slot (one slot spacing
        /// less a console cell); 1 when it already fits.
        /// </summary>
        internal static float ComputeLabelFitScale(float width)
        {
            float slot = SongSelectionUILayout.DifficultyGrid.LabelRowSpacing - SongSelectionUILayout.DifficultyGrid.ConsoleGlyphWidth;
            return width > slot ? slot / width : 1f;
        }

        /// <summary>
        /// A label the console font cannot print (e.g. #DLABEL in kana) in the small
        /// CJK-capable font, squeezed to its slot.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawFittedLabel(SpriteBatch spriteBatch, string label, Vector2 position, Color color)
        {
            var font = _smallFont ?? _font;
            if (font == null)
            {
                DrawTextWithShadow(spriteBatch, null, label, position, color);
                return;
            }

            var scale = new Vector2(ComputeLabelFitScale(font.MeasureString(label).X), 1f);
            spriteBatch.DrawString(font, label, position + DTXManiaVisualTheme.FontEffects.DefaultShadowOffset,
                DTXManiaVisualTheme.FontEffects.DefaultShadowColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            spriteBatch.DrawString(font, label, position, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private void DrawDifficultyCell(
            SpriteBatch spriteBatch,
            int x,
            int y,
            int gridRow,
            int instrument,
            ChartLevelInfo chartInfo,
            int playSpeedPercent)
        {
            // Use DTXManiaNX authentic cell dimensions from SongSelectionUILayout
            var cellSize = SongSelectionUILayout.DifficultyGrid.CellSize;
            var cellWidth = (int)cellSize.X;
            var cellHeight = (int)cellSize.Y;

            // Only draw cell content (no background or borders) - the panel texture provides the background
            DrawDifficultyCellContent(
                spriteBatch,
                x,
                y,
                cellWidth,
                cellHeight,
                gridRow,
                instrument,
                chartInfo,
                playSpeedPercent);
        }

        /// <summary>
        /// The grid cell (row, instrument column) of the chart the difficulty cursor selects,
        /// or null when no chart does. Used by the NX selection frame.
        /// </summary>
        internal (int Row, int Column)? SelectedDifficultyCell()
        {
            var currentChart = _currentSong?.GetCurrentDifficultyChart(_currentDifficulty);
            if (currentChart == null)
                return null;

            // Prefer the active instrument entry (matching IsChartSelected) when the
            // resolved chart appears in multiple columns.
            var availableCharts = GetAvailableChartsWithLevels();
            var currentChartInfo = availableCharts.FirstOrDefault(IsChartSelected)
                ?? availableCharts.FirstOrDefault(chart => ReferenceEquals(chart.Chart, currentChart));
            if (currentChartInfo == null)
                return null;

            int selectedColumn = currentChartInfo.InstrumentColumn;
            int selectedRow = Math.Clamp(currentChartInfo.Chart.DifficultyLevel - 1, 0, 4);
            return (selectedRow, selectedColumn);
        }

        private void DrawDifficultyFrame(SpriteBatch spriteBatch)
        {
            // Only draw frame if texture is available
            if (_difficultyFrameTexture == null)
                return;

            if (SelectedDifficultyCell() is not { } cell)
                return;

            // Frame must align with the panel cell background, not content (which is +20px offset)
            var selectedCellPosition = SongSelectionUILayout.DifficultyGrid.GetCellPosition(cell.Row, cell.Column);

            // Draw the frame texture aligned exactly with the selected cell
            _difficultyFrameTexture.Draw(spriteBatch, selectedCellPosition);
        }

        private void DrawDifficultyCellContent(
            SpriteBatch spriteBatch,
            int x,
            int y,
            int cellWidth,
            int cellHeight,
            int gridRow,
            int instrument,
            ChartLevelInfo chartInfo,
            int playSpeedPercent)
        {
            // Numbers are positioned relative to the panel cell origin (not the +20px content
            // offset) so they sit pixel-aligned inside the cell's dark box, matching NX.
            var cellPos = SongSelectionUILayout.DifficultyGrid.GetCellPosition(gridRow, instrument);
            int nBoxX = (int)cellPos.X;
            int nBoxY = (int)cellPos.Y;
            int nPanelW = SongSelectionUILayout.DifficultyGrid.CellWidth;
            int nPanelH = SongSelectionUILayout.DifficultyGrid.CellHeight;

            // Difficulty level (e.g. "3.80"). NX: tDrawDifficulty(nBoxX + nPanelW - 77, nBoxY + nPanelH - 35).
            var levelText = ChartLevelFormatter.Format((int)chartInfo.Level, chartInfo.LevelDec);
            if (_difficultyNumberTexture != null)
            {
                DrawDifficultyNumberBitmap(spriteBatch,
                    nBoxX + nPanelW - SongSelectionUILayout.DifficultyGrid.LevelTextOffsetFromRight,
                    nBoxY + nPanelH - SongSelectionUILayout.DifficultyGrid.LevelTextOffsetFromBottom,
                    levelText);
            }
            else
            {
                var isSelected = IsChartSelected(chartInfo);
                DrawDifficultyText(spriteBatch, levelText, x, y, cellWidth, cellHeight, isSelected ? Color.Yellow : Color.White);
            }

            // D8: draw rank and FC badge if player has history for this cell (NX nBoxY+5).
            DrawRankSymbol(
                spriteBatch,
                x,
                y,
                chartInfo,
                instrument,
                playSpeedPercent);

            // Achievement rate per cell. NX: tDrawAchievementRate(nBoxX + nPanelW - 157, nBoxY + nPanelH - 27).
            DrawAchievementRate(
                spriteBatch,
                nBoxX,
                nBoxY,
                nPanelW,
                nPanelH,
                chartInfo,
                instrument,
                playSpeedPercent);

            // Difficulty display name (HPA-732) in the fixed band right of the rank/FC icons,
            // for skins that opt out of the NX label row.
            if (UsesCellDifficultyLabels(_resourceManager?.CurrentTheme ?? SkinTheme.Empty))
                DrawDifficultyLabel(spriteBatch, nBoxX, nBoxY, chartInfo);
        }

        /// <summary>
        /// Draws the chart's difficulty display name (authored tier, custom label,
        /// Level N or DTX per <see cref="SongChartHelper.GetDisplayName"/>) inside the
        /// fixed <see cref="SongSelectionUILayout.DifficultyGrid.LabelBounds"/> band.
        /// Uses the small font (falling back to the regular font, then the managed
        /// equivalents) with the same scaled-shadow pattern as PlayHistoryPanel.DrawText;
        /// measurement, truncation and drawing all use the same selected font.
        /// </summary>
        private void DrawDifficultyLabel(
            SpriteBatch spriteBatch,
            int nBoxX,
            int nBoxY,
            ChartLevelInfo chartInfo)
        {
            var displayName = SongChartHelper.GetDisplayName(chartInfo.Chart);
            var isKnownTier = SongChartHelper.TryGetDifficultyTierRow(displayName, out _);
            var labelBounds = SongSelectionUILayout.DifficultyGrid.LabelBounds;
            var origin = new Vector2(nBoxX + labelBounds.X, nBoxY + labelBounds.Y);
            var color = IsChartSelected(chartInfo) ? Color.Yellow : Color.White;

            var spriteFont = _smallFont ?? _font;
            if (spriteFont != null)
            {
                var fit = FitDifficultyLabel(
                    displayName,
                    isKnownTier,
                    text => spriteFont.MeasureString(text),
                    (text, budget) => TextHelper.TruncateToWidth(text, budget, spriteFont) ?? text);
                if (fit is { } spriteFit)
                {
                    EmitFittedDifficultyLabel(spriteFit.Text, origin, spriteFit.Scale, color,
                        (text, position, glyphColor, scaleVector) => spriteBatch.DrawString(
                            spriteFont, text, position, glyphColor,
                            0f, Vector2.Zero, scaleVector, SpriteEffects.None, 0f));
                }
                return;
            }

            var managedFont = _managedSmallFont ?? _managedFont;
            if (managedFont == null)
                return;

            var managedFit = FitDifficultyLabel(
                displayName,
                isKnownTier,
                text => managedFont.MeasureString(text),
                (text, budget) => TextHelper.TruncateToWidth(text, budget, managedFont) ?? text);
            if (managedFit is not { } fitResult)
                return;

            EmitFittedDifficultyLabel(fitResult.Text, origin, fitResult.Scale, color,
                (text, position, glyphColor, scaleVector) => managedFont.DrawString(
                    spriteBatch, text, position, glyphColor,
                    0f, Vector2.Zero, scaleVector, SpriteEffects.None, 0f));
        }

        /// <summary>
        /// Emits fitted label text through <paramref name="drawGlyphs"/> twice — shadow first,
        /// then the main glyphs — mirroring <see cref="PlayHistoryPanel"/>'s DrawText pattern.
        /// The shadow offset stays unscaled; only the glyphs scale. Both the SpriteFont and
        /// managed-font paths funnel through this seam so the unscaled-shadow contract is
        /// identical for either font.
        /// </summary>
        internal static void EmitFittedDifficultyLabel(
            string text,
            Vector2 origin,
            float scale,
            Color color,
            Action<string, Vector2, Color, Vector2> drawGlyphs)
        {
            var scaleVector = new Vector2(scale);
            var shadowPosition = origin + DTXManiaVisualTheme.FontEffects.DefaultShadowOffset;
            drawGlyphs(text, shadowPosition, DTXManiaVisualTheme.FontEffects.DefaultShadowColor, scaleVector);
            drawGlyphs(text, origin, color, scaleVector);
        }

        /// <summary>
        /// Fits a difficulty label into the fixed <see cref="SongSelectionUILayout.DifficultyGrid.LabelBounds"/>
        /// band for one font's measurements. Normalizes the label to a single line, reserves the
        /// unscaled shadow offset (glyph budget 98×17), scales recognized tier names down to fit
        /// both dimensions, and truncates custom names via <paramref name="truncateToWidth"/> at
        /// the unscaled 98/scale budget (with the same rounding bias as the scale) — never
        /// shrinking them horizontally. Returns null when
        /// nothing should be drawn (empty text, degenerate measurement, or text that still does
        /// not fit).
        /// </summary>
        internal static (string Text, float Scale)? FitDifficultyLabel(
            string? label,
            bool isKnownTier,
            Func<string, Vector2> measure,
            Func<string, float, string> truncateToWidth)
        {
            var text = NormalizeDifficultyLabel(label);
            if (text.Length == 0)
                return null;

            var bounds = SongSelectionUILayout.DifficultyGrid.LabelBounds;
            var budgetWidth = bounds.Width - DTXManiaVisualTheme.FontEffects.DefaultShadowOffset.X;
            var budgetHeight = bounds.Height - DTXManiaVisualTheme.FontEffects.DefaultShadowOffset.Y;

            var measured = measure(text);
            if (measured.X <= 0f || measured.Y <= 0f)
                return null;

            // x * (budget / x) can round a hair over budget in single precision
            // (143 * (98/143) == 98.0000076), which would reject a correctly
            // fitted label at the bounds check below. Bias derived scales down
            // by a tiny epsilon — far below one pixel — so a label that fits by
            // construction is never rejected by rounding alone.
            const float fitEpsilon = 0.9999f;
            var scale = Math.Min(1f, budgetHeight / measured.Y * fitEpsilon);
            if (isKnownTier)
            {
                scale = Math.Min(scale, budgetWidth / measured.X * fitEpsilon);
            }
            else
            {
                // The budget gets the same rounding bias as the scale: an
                // un-biased budgetWidth / scale can round up and admit text
                // whose scaled width lands a hair over the band, discarding an
                // otherwise valid fit at the bounds check below.
                text = truncateToWidth(text, budgetWidth / scale * fitEpsilon);
                measured = measure(text);
                if (measured.X <= 0f || measured.Y <= 0f)
                    return null;
            }

            if (scale <= 0f)
                return null;

            // The scaled glyphs plus the unscaled shadow must stay inside the label band.
            if (measured.X * scale > budgetWidth || measured.Y * scale > budgetHeight)
                return null;

            return (text, scale);
        }

        /// <summary>
        /// Collapses a difficulty label to a single line for the fixed-height band:
        /// line breaks become spaces and surrounding whitespace is trimmed.
        /// </summary>
        private static string NormalizeDifficultyLabel(string? label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return string.Empty;
            return label.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        /// <summary>
        /// How to render a per-cell achievement rate. Extracted from <see cref="DrawAchievementRate"/>
        /// so the boundary/source-field logic is unit-testable without a graphics device.
        /// </summary>
        internal enum AchievementRateMode { Skip, Max, Digits }

        /// <summary>
        /// Classifies how to render a per-cell achievement rate: <see cref="Skip"/> (no history or
        /// zero), <see cref="Max"/> (perfect 100% rate), or <see cref="Digits"/> (a numeric rate).
        /// Reads <see cref="SongScore.BestAchievementRate"/> — NOT <c>HighSkill</c>, which holds the
        /// level-weighted game skill and routinely exceeds 100, wrongly triggering the MAX badge for
        /// non-perfect plays. The input is clamped to [0,100] before classification.
        /// </summary>
        internal static AchievementRateMode ClassifyAchievementRate(SongScore? score)
        {
            if (score == null)
                return AchievementRateMode.Skip;

            double rate = Math.Clamp(score.BestAchievementRate, 0.0, 100.0);
            if (rate <= 0.0)
                return AchievementRateMode.Skip; // NX draws the rate only when the value is non-zero
            if (rate >= 100.0)
                return AchievementRateMode.Max;
            return AchievementRateMode.Digits;
        }

        /// <summary>
        /// Draws the per-cell achievement rate (best skill) using the 5_skill number.png bitmap font,
        /// or a 100% MAX badge. Mirrors DTXManiaNX (only drawn when the value is non-zero).
        /// </summary>
        private void DrawAchievementRate(
            SpriteBatch spriteBatch,
            int nBoxX,
            int nBoxY,
            int nPanelW,
            int nPanelH,
            ChartLevelInfo chartInfo,
            int instrumentColumn,
            int playSpeedPercent)
        {
            var instrumentPart = instrumentColumn switch
            {
                0 => EInstrumentPart.DRUMS,
                1 => EInstrumentPart.GUITAR,
                2 => EInstrumentPart.BASS,
                _ => EInstrumentPart.DRUMS
            };

            var score = ResolveChartScore(
                chartInfo.Chart,
                instrumentPart,
                playSpeedPercent);
            var mode = ClassifyAchievementRate(score);
            if (mode == AchievementRateMode.Skip)
                return;

            // 100% shows the MAX badge instead of digits (NX: tx達成率MAX at nBoxX + nPanelW - 142).
            if (mode == AchievementRateMode.Max && _achievementMaxTexture != null)
            {
                _achievementMaxTexture.Draw(spriteBatch, new Vector2(
                    nBoxX + nPanelW - SongSelectionUILayout.DifficultyGrid.AchievementMaxOffsetFromRight,
                    nBoxY + nPanelH - SongSelectionUILayout.DifficultyGrid.AchievementRateOffsetFromBottom));
                return;
            }

            // Digits, or the MAX-mode fallback when the MAX texture is unavailable.
            double rate = Math.Clamp(score!.BestAchievementRate, 0.0, 100.0);
            var text = string.Format(CultureInfo.InvariantCulture, "{0,6:##0.00}%", rate);
            float rateX = nBoxX + nPanelW - SongSelectionUILayout.DifficultyGrid.AchievementRateOffsetFromRight;
            float rateY = nBoxY + nPanelH - SongSelectionUILayout.DifficultyGrid.AchievementRateOffsetFromBottom;
            if (_achievementNumberTexture != null)
            {
                DrawAchievementNumberBitmap(spriteBatch, rateX, rateY, text);
            }
            else
            {
                DrawTextWithShadow(spriteBatch, _smallFont ?? _font, text, new Vector2(rateX, rateY), Color.Yellow);
            }
        }

        /// <summary>
        /// True when a score carries a rank worth drawing: any clear, or any rated
        /// best. A failed-only best (PlayCount > 0, no clear, no rate) has none —
        /// ComputeRank(0) would otherwise draw an E placeholder sprite (HPA-734).
        /// </summary>
        internal static bool HasRankToShow(SongScore score) => score.ClearCount > 0 || score.BestAchievementRate > 0;

        /// <summary>
        /// Draws the rank/FC badge icons for a difficulty cell (D8: performance history).
        /// Matches NX: rank at nBoxX+7,nBoxY+5; FC badge at nBoxX+42,nBoxY+5.
        /// </summary>
        private void DrawRankSymbol(
            SpriteBatch spriteBatch,
            int x,
            int y,
            ChartLevelInfo chartInfo,
            int instrumentColumn,
            int playSpeedPercent)
        {
            if (_skillIconTexture == null) return;

            var instrumentPart = instrumentColumn switch
            {
                0 => EInstrumentPart.DRUMS,
                1 => EInstrumentPart.GUITAR,
                2 => EInstrumentPart.BASS,
                _ => EInstrumentPart.DRUMS
            };

            var score = ResolveChartScore(
                chartInfo.Chart,
                instrumentPart,
                playSpeedPercent);
            if (score == null || score.PlayCount == 0) return;

            // x,y = GetCellContentPosition = (cellLeft, cellTop+20); NX draws at cellTop+5 → y-15
            int rankY = y - RankIconOffsetY;
            int iconH = _skillIconTexture.Height;

            // Rank symbol (sprite-sheet column 0–6: SS through E (NX ERANK)) —
            // hidden on a never-cleared, never-rated chart (HPA-734): PlayCount > 0
            // with no clear and no rate would otherwise draw an E placeholder.
            if (HasRankToShow(score))
            {
                int rankIndex = (int)score.BestRankGrade;
                _skillIconTexture.Draw(spriteBatch, new Vector2(x + RankIconOffsetX, rankY),
                    new Rectangle(RankIconWidth * rankIndex, 0, RankIconWidth, iconH));
            }

            // FC badge (index 8) if full combo achieved
            if (score.FullCombo)
            {
                _skillIconTexture.Draw(spriteBatch, new Vector2(x + FCBadgeOffsetX, rankY),
                    new Rectangle(RankIconWidth * 8, 0, RankIconWidth, iconH));
            }
        }

        /// <summary>
        /// Content-relative top offset for the level-text fallback drawn when the
        /// level-number bitmap is unavailable. The content origin sits 20px below
        /// the cell, so 5 lands the text top at cell-relative y=25 — the same band
        /// the bitmap uses — clear of the difficulty-label band above (HPA-732).
        /// </summary>
        internal const int LevelTextFallbackTopOffset = 5;

        /// <summary>
        /// Helper method to draw difficulty text using the SpriteFont path.
        /// </summary>
        private void DrawDifficultyText(SpriteBatch spriteBatch, string text, int x, int y, int cellWidth, int cellHeight, Color color)
        {
            const int rightPadding = 10;

            var font = _smallFont ?? _font;
            if (font == null) return;

            var textWidth = font.MeasureString(text).X;
            DrawTextWithShadow(spriteBatch, font, text, new Vector2(x + cellWidth - textWidth - rightPadding, y + LevelTextFallbackTopOffset), color);
        }

        private void DrawGraphPanel(
            SpriteBatch spriteBatch,
            Rectangle bounds,
            SongListNode currentSong,
            int currentDifficulty,
            int playSpeedPercent)
        {
            // Get the chart for the current difficulty level
            var chart = currentSong.GetCurrentDifficultyChart(currentDifficulty);
            var score = ResolveScore(
                currentSong,
                currentDifficulty,
                playSpeedPercent);
            if (chart == null)
                return;

            // Use positioning from SongSelectionUILayout
            var graphPanelPosition = SongSelectionUILayout.GraphPanel.BasePosition;
            var graphPanelSize = SongSelectionUILayout.GraphPanel.Size;
            var notesCounterPosition = SongSelectionUILayout.GraphPanel.NotesCounterPosition;
            var progressBarPosition = SongSelectionUILayout.GraphPanel.ProgressBarPosition;

            // Use DTXManiaNX authentic Y position (BaseY=368) and match height to difficulty panel texture
            // including its header row, so the graph panel aligns with the full difficulty panel.
            int cellRows = 5;
            int cellHeight = SongSelectionUILayout.DifficultyGrid.CellHeight;
            // Use texture's natural dimensions (NX: tDraw2D at 1:1 scale, no stretching)
            var graphTexture = GetInstrumentFromDifficulty(_currentDifficulty) == "DRUMS"
                ? _graphPanelDrumsTexture : _graphPanelGuitarBassTexture;
            int difficultyTextureWidth = graphTexture?.Width ?? (int)graphPanelSize.X;
            int difficultyTextureHeight = graphTexture?.Height ?? (cellRows * cellHeight + 21);
            var alignedGraphPanelPosition = new Vector2(graphPanelPosition.X, graphPanelPosition.Y);
            var alignedGraphPanelSize = new Vector2(difficultyTextureWidth, difficultyTextureHeight);

            // Draw graph panel background using authentic DTXManiaNX texture with matching height
            DrawGraphPanelBackground(spriteBatch, alignedGraphPanelPosition, alignedGraphPanelSize);

            // Draw total notes counter using centralized SongChart methods
            DrawNotesCounter(spriteBatch, chart, notesCounterPosition);

            // Draw note distribution bar graph from the persisted lane counts;
            // it needs the chart only, never a score.
            DrawNoteDistributionBars(spriteBatch, chart);

            // Draw progress bar
            DrawProgressBar(spriteBatch, (int)progressBarPosition.X, (int)progressBarPosition.Y, score);
        }

        private void DrawNoteDistributionBars(SpriteBatch spriteBatch, SongChart chart)
        {
            if (chart == null)
                return;

            // HPA-732: bars come from the persisted per-lane drum note counts in
            // canonical gameplay lane order (LC, HH, LP, SN, HT, BD, LT, FT, CY,
            // RD). The catalog parser is drum-only, so this is the whole graph —
            // no simulated guitar/bass branch and no score prerequisite.
            DrawNoteDistributionBarSprites(spriteBatch, ProjectNoteDistributionBars(chart));
        }

        /// <summary>
        /// Draw sink for the note distribution bars: submits each projected bar
        /// rectangle with its lane color. Internal virtual so tests can record
        /// the emitted rectangles/colors through the real DrawGraphPanel path
        /// without a GraphicsDevice; the <see cref="_whitePixel"/> guard lives
        /// here (not in the caller) so an override observes every bar the panel
        /// would draw.
        /// </summary>
        internal virtual void DrawNoteDistributionBarSprites(
            SpriteBatch spriteBatch,
            IReadOnlyList<(int Lane, Rectangle Bounds, Color Color)> bars)
        {
            if (_whitePixel == null)
                return;

            foreach (var (_, bounds, color) in bars)
                spriteBatch.Draw(_whitePixel, bounds, color);
        }

        /// <summary>
        /// Pure count-to-height projection for the note distribution graph
        /// (HPA-732): each lane count maps to round(count / maxCount ×
        /// maxBarHeight), clamped to 1..maxBarHeight for a positive count and 0
        /// for a zero count, so a tiny nonzero lane still shows a pixel while an
        /// all-zero snapshot yields all-zero heights (no bars drawn). The input
        /// is a read-only value snapshot and is never mutated.
        /// </summary>
        internal static int[] ProjectNoteDistributionBarHeights(
            IReadOnlyList<int> laneCounts,
            int maxBarHeight)
        {
            var heights = new int[laneCounts.Count];

            var maxCount = 0;
            for (var i = 0; i < laneCounts.Count; i++)
                maxCount = Math.Max(maxCount, Math.Max(0, laneCounts[i]));

            if (maxCount <= 0 || maxBarHeight <= 0)
                return heights;

            for (var i = 0; i < laneCounts.Count; i++)
            {
                var count = Math.Max(0, laneCounts[i]);
                if (count <= 0)
                    continue;

                heights[i] = Math.Clamp(
                    (int)Math.Round(
                        count / (double)maxCount * maxBarHeight,
                        MidpointRounding.AwayFromZero),
                    1,
                    maxBarHeight);
            }

            return heights;
        }

        /// <summary>
        /// Pure bar-list projection for the note distribution graph (HPA-732):
        /// produces exactly the lane rectangles and colors
        /// <see cref="DrawNoteDistributionBars"/> submits to the SpriteBatch,
        /// without needing a graphics device, so tests can verify that played
        /// and unplayed charts render identical bars. Heights come from
        /// <see cref="ProjectNoteDistributionBarHeights"/>; each emitted bar is
        /// bottom-anchored in its canonical gameplay lane column and colored by
        /// <see cref="GetDrumLaneColor"/>. A null chart or an all-zero count
        /// snapshot yields an empty list (no bars drawn).
        /// </summary>
        internal List<(int Lane, Rectangle Bounds, Color Color)> ProjectNoteDistributionBars(SongChart? chart)
        {
            var bars = new List<(int Lane, Rectangle Bounds, Color Color)>();
            if (chart == null)
                return bars;
            if (UsesNxNoteGraph(_resourceManager?.CurrentTheme ?? SkinTheme.Empty))
                return ProjectNxNoteGraphBars(chart.DrumLaneNoteCounts ?? Array.Empty<int>());

            var heights = ProjectNoteDistributionBarHeights(
                chart.DrumLaneNoteCounts ?? Array.Empty<int>(),
                SongSelectionUILayout.NoteDistributionBars.Drums.MaxBarHeight);
            var laneCount = Math.Min(
                heights.Length,
                SongSelectionUILayout.NoteDistributionBars.Drums.LaneCount);

            for (var lane = 0; lane < laneCount; lane++)
            {
                var barHeight = heights[lane];
                if (barHeight <= 0)
                    continue;

                var barPosition = SongSelectionUILayout.NoteDistributionBars.Drums.GetBarPosition(lane);
                bars.Add((
                    lane,
                    new Rectangle(
                        (int)barPosition.X,
                        (int)barPosition.Y + SongSelectionUILayout.NoteDistributionBars.Drums.MaxBarHeight - barHeight,
                        SongSelectionUILayout.NoteDistributionBars.Drums.BarWidth,
                        barHeight),
                    GetDrumLaneColor(lane)));
            }

            return bars;
        }

        /// <summary>
        /// "SongSelect.NoteGraphStyle": NX's 9-bar graph and last-play progress strip by
        /// default; "cx" keeps CX Neon's 10 lane-coloured bars scaled to the busiest lane.
        /// </summary>
        internal static bool UsesNxNoteGraph(ISkinTheme theme) =>
            !string.Equals(theme.GetString("SongSelect.NoteGraphStyle", "nx"), "cx",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>NX bar colours (CActSelectStatusPanel.clDrumChipsBarColors): LC, HH, LP, SD, HT, BD, LT, FT, CY.</summary>
        internal static readonly Color[] NxDrumGraphColors =
        {
            Color.PaleVioletRed, Color.DeepSkyBlue, Color.HotPink, Color.Yellow, Color.Green,
            Color.MediumPurple, Color.Red, Color.Orange, Color.DeepSkyBlue,
        };

        /// <summary>NX scales every bar against 300 notes (nCalculateChipsBarPxHeight), not the busiest lane.</summary>
        internal const int NxGraphFullScaleNotes = 300;

        /// <summary>
        /// NX's note graph: nine 4px bars, 8px apart, with RD counted in the CY bar (NX
        /// chipCountInLane(CY) = CY + RD). Each bar is count * 252 / 300 px, capped at 252.
        /// </summary>
        internal static List<(int Lane, Rectangle Bounds, Color Color)> ProjectNxNoteGraphBars(IReadOnlyList<int> laneCounts)
        {
            var bars = new List<(int Lane, Rectangle Bounds, Color Color)>();
            const int maxHeight = SongSelectionUILayout.NoteDistributionBars.Drums.MaxBarHeight;
            for (var bar = 0; bar < NxDrumGraphColors.Length; bar++)
            {
                long count = bar < laneCounts.Count ? Math.Max(0, laneCounts[bar]) : 0;
                if (bar == NxDrumGraphColors.Length - 1 && laneCounts.Count > bar + 1)
                    count += Math.Max(0, laneCounts[bar + 1]);

                var height = (int)Math.Min(maxHeight, count * maxHeight / NxGraphFullScaleNotes);
                if (height <= 0)
                    continue;

                var position = SongSelectionUILayout.NoteDistributionBars.Drums.GetBarPosition(bar);
                bars.Add((bar,
                    new Rectangle((int)position.X, (int)position.Y + maxHeight - height,
                        SongSelectionUILayout.NoteDistributionBars.Drums.BarWidth, height),
                    NxDrumGraphColors[bar]));
            }

            return bars;
        }

        /// <summary>NX progress strip (txGenerateProgressBarHelper): 4x294 at (33, 389), 64 sections.</summary>
        private const int NxProgressStripWidth = 4;
        private const int NxProgressStripHeight = 294;
        private const int NxProgressSections = 64;

        /// <summary>
        /// NX's best progress strip beside the graph (the HiSkill record, see
        /// <see cref="Entities.NxProgressRecord"/>): 64 sections stacked bottom-up,
        /// '1' blue (played with misses), '2' and '3' yellow (cleared), anything else black.
        /// A string that is not 64 long draws one black strip; an empty one draws nothing.
        /// </summary>
        internal static List<(Rectangle Bounds, Color Color)> ProjectNxProgressStrip(string? progress)
        {
            var strip = new List<(Rectangle Bounds, Color Color)>();
            if (string.IsNullOrEmpty(progress))
                return strip;

            var x = SongSelectionUILayout.GraphPanel.ProgressBarX;
            var y = SongSelectionUILayout.GraphPanel.ProgressBarY;
            if (progress.Length != NxProgressSections)
            {
                strip.Add((new Rectangle(x, y, NxProgressStripWidth, NxProgressStripHeight), Color.Black));
                return strip;
            }

            var bottom = NxProgressStripHeight;
            for (var i = 0; i < NxProgressSections; i++)
            {
                var top = (int)Math.Round(NxProgressStripHeight - (i + 1.0) * NxProgressStripHeight / NxProgressSections);
                var color = progress[i] switch
                {
                    '1' => Color.DeepSkyBlue,
                    '2' or '3' => Color.Yellow,
                    _ => Color.Black,
                };
                strip.Add((new Rectangle(x, y + top, NxProgressStripWidth, bottom - top), color));
                bottom = top;
            }

            return strip;
        }

        private void DrawProgressBar(SpriteBatch spriteBatch, int x, int y, SongScore? score)
        {
            if (_whitePixel == null || score == null)
                return;

            if (UsesNxNoteGraph(_resourceManager?.CurrentTheme ?? SkinTheme.Empty))
            {
                foreach (var (bounds, color) in ProjectNxProgressStrip(score.ProgressBar))
                    spriteBatch.Draw(_whitePixel, bounds, color);
                return;
            }

            // Use progress bar dimensions from SongSelectionUILayout
            var progressBarSize = SongSelectionUILayout.GraphPanel.ProgressBarSize;
            var progressWidth = (int)progressBarSize.X;
            var progressHeight = (int)progressBarSize.Y;
            var progress = Math.Min(1.0f, score.PlayCount / 10.0f); // Simple progress calculation

            // Background
            spriteBatch.Draw(_whitePixel, new Rectangle(x, y, progressWidth, progressHeight), Color.Gray * 0.5f);

            // Progress fill
            var fillWidth = (int)(progressWidth * progress);
            if (fillWidth > 0)
            {
                spriteBatch.Draw(_whitePixel, new Rectangle(x, y, fillWidth, progressHeight), Color.Green);
            }
        }

        /// <summary>
        /// Draw the notes counter using centralized SongChart methods
        /// </summary>
        private void DrawNotesCounter(SpriteBatch spriteBatch, DTXMania.Game.Lib.Song.Entities.SongChart chart, Vector2 position)
        {
            if (chart == null)
            {
                return;
            }

            // Use the new centralized note count methods
            if (!chart.HasAnyNotes())
            {
                // Draw "No notes" indicator if chart has no notes
                DrawTextWithShadow(spriteBatch, _smallFont ?? _font, "No notes", position, Color.Gray);
                return;
            }

            // HPA-732: the counter shows the persisted drum total. The catalog
            // parser is drum-only, so guitar/bass counts are always zero and
            // there is no cross-instrument fallback.
            int displayCount = chart.DrumNoteCount;

            // NX renders the total-notes count with the BPM bitmap font (5_bpm font.png), centered
            // on the counter point. position.X is the NX-authentic center anchor.
            if (_bpmNumberTexture != null)
            {
                var digits = displayCount.ToString(CultureInfo.InvariantCulture);
                // NX: nGraphBaseX + 66 - (len-1)*(charWidth/2); position.X already equals nGraphBaseX + 66.
                // Source the per-character advance from the shared table so a width change can't drift
                // away from the unit-tested MeasureBpmNumberWidth helper.
                float halfAdvance = BpmNumberAdvance('0') * StatusNumberScale / 2f;
                float startX = position.X - (digits.Length - 1) * halfAdvance;
                DrawBpmNumberBitmap(spriteBatch, startX, position.Y, digits);
                return;
            }

            // System-font fallback (keeps thousands separator when the bitmap font is unavailable).
            Color textColor = displayCount > 0 ? Color.Yellow : Color.Cyan;
            var notesText = $"{displayCount:N0}";
            var font = _smallFont ?? _font ?? _managedFont?.SpriteFont;
            var textSize = font != null
                ? font.MeasureString(notesText)
                : _managedFont?.MeasureString(notesText) ?? Vector2.Zero;

            if (font != null || _managedFont != null)
            {
                var centeredPos = new Vector2(position.X - textSize.X / 2, position.Y);
                DrawTextWithShadow(spriteBatch, font, notesText, centeredPos, textColor);
            }
        }

        #endregion

        #region DTXManiaNX Bitmap Number Rendering

        // Source-rect lookups mirror the sprite tables in DTXManiaNX CActSelectStatusPanel.

        /// <summary>5_level number.png (250x28): digits 20px, '.' 10px, '-'/'?' 20px.</summary>
        private static Rectangle? GetDifficultyNumberRect(char c)
        {
            if (c >= '0' && c <= '9') return new Rectangle((c - '0') * 20, 0, 20, 28);
            if (c == '.') return new Rectangle(200, 0, 10, 28);
            if (c == '-') return new Rectangle(210, 0, 20, 28);
            if (c == '?') return new Rectangle(230, 0, 20, 28);
            return null;
        }

        /// <summary>5_skill number.png (138x20): digits 12px, '.' 6px, '%' 12px.</summary>
        private static Rectangle? GetAchievementNumberRect(char c)
        {
            if (c >= '0' && c <= '9') return new Rectangle((c - '0') * 12, 0, 12, 20);
            if (c == '.') return new Rectangle(120, 0, 6, 20);
            if (c == '%') return new Rectangle(126, 0, 12, 20);
            return null;
        }

        /// <summary>5_bpm font.png (132x20): digits 12px, ':' 6px.</summary>
        private static Rectangle? GetBpmNumberRect(char c)
        {
            if (c >= '0' && c <= '9') return new Rectangle((c - '0') * 12, 0, 12, 20);
            if (c == ':') return new Rectangle(123, 0, 6, 20);
            return null;
        }

        /// <summary>
        /// Advance width per character for each bitmap font. The BPM advance is also the source of
        /// the production centering offset (see <see cref="DrawNotesCounter"/>); the others are used
        /// by the corresponding Draw*Bitmap renderers.
        /// </summary>
        private static int DifficultyNumberAdvance(char c) => c == '.' ? 10 : 20;
        private static int AchievementNumberAdvance(char c) => c == '.' ? 6 : 12;
        private static int BpmNumberAdvance(char c) => c == ':' ? 6 : 12;

        /// <summary>
        /// Total pixel width of a BPM-font string. Unit-tested directly; production centering derives
        /// from the same <see cref="BpmNumberAdvance"/> source so the two cannot drift apart.
        /// </summary>
        internal static int MeasureBpmNumberWidth(string text)
        {
            int width = 0;
            foreach (var c in text)
                width += BpmNumberAdvance(c);
            return width;
        }

        private void DrawDifficultyNumberBitmap(SpriteBatch spriteBatch, float x, float y, string text)
        {
            if (_difficultyNumberTexture == null)
                return;

            foreach (var c in text)
            {
                var rect = GetDifficultyNumberRect(c);
                if (rect.HasValue)
                    _difficultyNumberTexture.Draw(spriteBatch, new Vector2(x, y), rect.Value);
                x += DifficultyNumberAdvance(c);
            }
        }

        private void DrawAchievementNumberBitmap(SpriteBatch spriteBatch, float x, float y, string text)
        {
            if (_achievementNumberTexture == null)
                return;

            foreach (var c in text)
            {
                var rect = GetAchievementNumberRect(c);
                if (rect.HasValue)
                    _achievementNumberTexture.Draw(spriteBatch, new Vector2(x, y), rect.Value);
                x += AchievementNumberAdvance(c);
            }
        }

        /// <summary>
        /// Themed scale for the panel's bitmap numbers (BPM, song length, total
        /// notes): "SongSelect.StatusNumberScale" → 1.0 (NX pixel-identical).
        /// </summary>
        internal static float ResolveStatusNumberScale(ISkinTheme theme) =>
            theme.GetFloat("SongSelect.StatusNumberScale", 1f);

        private float StatusNumberScale =>
            ResolveStatusNumberScale(_resourceManager?.CurrentTheme ?? SkinTheme.Empty);

        private void DrawBpmNumberBitmap(SpriteBatch spriteBatch, float x, float y, string text)
        {
            if (_bpmNumberTexture == null)
                return;

            // The skin may author the digit sheet at an integer multiple of the
            // NX 20px cell height (e.g. 2x) so scaled-up numbers stay crisp;
            // source rects grow by that factor while layout advances stay in
            // NX units times the themed draw scale. CX Neon ships a 2x sheet
            // (264x40) so sourceFactor = 40/20 = 2. A future skin authoring at
            // non-NX cell metrics would need a [Fonts] BpmNumber.CellSize
            // override key.
            float sourceFactor = _bpmNumberTexture.Height / 20f;
            float scale = StatusNumberScale;
            foreach (var c in text)
            {
                var rect = GetBpmNumberRect(c);
                if (rect.HasValue)
                {
                    var source = new Rectangle(
                        (int)Math.Round(rect.Value.X * sourceFactor),
                        (int)Math.Round(rect.Value.Y * sourceFactor),
                        (int)Math.Round(rect.Value.Width * sourceFactor),
                        (int)Math.Round(rect.Value.Height * sourceFactor));
                    var destination = new Rectangle(
                        (int)Math.Round(x), (int)Math.Round(y),
                        (int)Math.Round(rect.Value.Width * scale),
                        (int)Math.Round(rect.Value.Height * scale));
                    _bpmNumberTexture.Draw(spriteBatch, destination, source,
                        Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                }
                x += BpmNumberAdvance(c) * scale;
            }
        }

        #endregion

        private void DrawNoSongMessage(SpriteBatch spriteBatch, Rectangle bounds)
        {
            var message = "No song selected";

            // Calculate message size and position
            Vector2 messageSize;
            if (_font != null)
            {
                messageSize = _font.MeasureString(message);
            }
            else if (_managedFont != null)
            {
                messageSize = _managedFont.MeasureString(message);
            }
            else
            {
                messageSize = new Vector2(message.Length * 8, 16); // Rough estimate
            }

            var messagePos = new Vector2(
                bounds.X + (bounds.Width - messageSize.X) / 2,
                bounds.Y + (bounds.Height - messageSize.Y) / 2
            );
            DrawTextWithShadow(spriteBatch, _font, message, messagePos, DTXManiaVisualTheme.SongSelection.StatusValueText);
        }

        private void DrawTextWithShadow(SpriteBatch spriteBatch, SpriteFont? font, string text, Vector2 position, Color color)
        {
            if (string.IsNullOrEmpty(text))
                return;

            // Try SpriteFont first
            if (font != null)
            {
                // Draw shadow first
                var shadowPosition = position + DTXManiaVisualTheme.FontEffects.DefaultShadowOffset;
                spriteBatch.DrawString(font, text, shadowPosition, DTXManiaVisualTheme.FontEffects.DefaultShadowColor);

                // Draw main text
                spriteBatch.DrawString(font, text, position, color);
            }
            // Fallback to managed font
            else if (_managedFont != null)
            {
                // Draw shadow first
                var shadowPosition = position + DTXManiaVisualTheme.FontEffects.DefaultShadowOffset;
                _managedFont.DrawString(spriteBatch, text, shadowPosition, DTXManiaVisualTheme.FontEffects.DefaultShadowColor);

                // Draw main text
                _managedFont.DrawString(spriteBatch, text, position, color);
            }
        }

        internal static SongScore? ResolveScore(
            SongListNode currentSong,
            int currentDifficulty,
            int playSpeedPercent)
        {
            if (currentSong?.Scores == null || currentDifficulty < 0 || currentDifficulty >= currentSong.Scores.Length)
                return null;

            // The cursor is not always the score slot: score progress and skill
            // must describe the chart GetCurrentDifficultyChart plays, whose
            // slot can differ (single-chart songs, clamped cursors) — HPA-732.
            var scoreIndex = currentSong.ResolveEffectiveDifficultyIndex(currentDifficulty);
            return playSpeedPercent == PlaySpeedRange.Default
                ? currentSong.GetScore(scoreIndex)
                : currentSong.GetScore(scoreIndex, playSpeedPercent);
        }

        // Retained for reflection-based legacy tests and compatibility helpers.
        private SongScore? GetCurrentScore(
            SongListNode currentSong,
            int currentDifficulty)
        {
            return ResolveScore(
                currentSong,
                currentDifficulty,
                PlaySpeedRange.Default);
        }

        internal static SongScore? ResolveChartScore(
            SongChart chart,
            EInstrumentPart instrument,
            int playSpeedPercent)
        {
            return chart?.Scores?.FirstOrDefault(score =>
                score.Instrument == instrument
                && score.PlaySpeedPercent == playSpeedPercent);
        }

        private string GetInstrumentFromDifficulty(int difficulty)
        {
            // For DTXMania, all difficulties (0-4) typically represent different difficulty levels for the same instrument
            // Default to DRUMS as the primary instrument, but this could be made configurable
            return "DRUMS";
        }

        private Color GetDrumLaneColor(int lane)
        {
            // Color each distribution bar by its drum lane, reusing the authentic gameplay lane
            // palette (LC, HH, LP, SN, HT, BD, LT, FT, CY, RD) so the song-select bars match the
            // colors a player sees in the performance stage. The previous ad-hoc 9-entry table used
            // the wrong hues and left lane 9 (RD) white.
            if (lane >= 0 && lane < PerformanceUILayout.LaneCount)
                return PerformanceUILayout.GetLaneColor(lane, _resourceManager?.CurrentTheme.UsesArcadeArtwork() == true);
            return Color.White;
        }

        /// <summary>
        /// Formats a duration in seconds to a human-readable string format.
        /// Returns format "M:SS" for durations under 1 hour, "H:MM:SS" for durations 1 hour or longer.
        /// Internal static so other screens (e.g. the HPA-509 Tab HUD) reuse the same
        /// formatter instead of forking a second one.
        /// </summary>
        /// <param name="durationInSeconds">Duration in seconds to format</param>
        /// <returns>Formatted duration string</returns>
        internal static string FormatDuration(double durationInSeconds)
        {
            // Rows persisted before the parser duration guard (or hand-edited
            // DBs) can still hold non-finite or unrepresentable values and
            // TimeSpan.FromSeconds throws on them; show them as 0:00, matching
            // what the catalog boundary now persists for such charts.
            if (!SongChartHelper.IsRepresentableDurationSeconds(durationInSeconds))
                durationInSeconds = 0;
            var duration = TimeSpan.FromSeconds(durationInSeconds);
            return duration.TotalHours >= 1
                ? $"{(int)duration.TotalHours}:{duration.Minutes:D2}:{duration.Seconds:D2}"
                : $"{duration.Minutes}:{duration.Seconds:D2}";
        }

        /// <summary>
        /// Represents chart level information for grid positioning
        /// </summary>
        public class ChartLevelInfo
        {
            public float Level { get; set; }
            public int LevelDec { get; set; }
            public int InstrumentColumn { get; set; }  // 0=Drums, 1=Guitar, 2=Bass (NX column order: DM/GF/BA)
            public string InstrumentName { get; set; } = null!;
            public DTXMania.Game.Lib.Song.Entities.SongChart Chart { get; set; } = null!;
        }

        /// <summary>
        /// Get available charts with their levels for grid positioning
        /// </summary>
        private List<ChartLevelInfo> GetAvailableChartsWithLevels()
        {
            var chartLevels = new List<ChartLevelInfo>();

            // Same filtered set as GetCurrentDifficultyChart: the grid must not
            // list charts the warm rebuild dropped with their missing files.
            var allCharts = _currentSong?.ExistingCharts?.ToList()
                ?? _currentSong?.DatabaseSong?.Charts?.ToList();
            if (allCharts == null)
                return chartLevels;

            var drumSlotCharts = SongGroupBuilder.IsOnlineListRow(_currentSong)
                ? allCharts
                : allCharts.GetDifficultySlotCharts();

            foreach (var chart in allCharts)
            {
                // Each chart should be represented only once per instrument that it actually supports
                // Use the chart's DifficultyLevel (from SET.def) as the grid level

                // Add drum chart if available. A chart with drum notes but no
                // #DLEVEL is still drum-played, and a string-only chart that
                // takes a fallback drum slot must read its DRUMS score here.
                if (chart.DrumNoteCount > 0 || drumSlotCharts.Contains(chart))
                {
                    var drumSlotLevel = SongChartHelper.GetDrumSlotLevel(chart);
                    chartLevels.Add(new ChartLevelInfo
                    {
                        Level = drumSlotLevel.Level,
                        LevelDec = drumSlotLevel.LevelDec,
                        InstrumentColumn = 0, // Drums column
                        InstrumentName = "DRUMS",
                        Chart = chart
                    });
                }

                // Add guitar chart if available (NX column order: DRUMS, GUITAR, BASS)
                if (chart.HasGuitarChart && chart.GuitarLevel > 0)
                {
                    chartLevels.Add(new ChartLevelInfo
                    {
                        Level = chart.GuitarLevel,
                        LevelDec = chart.GuitarLevelDec,
                        InstrumentColumn = 1, // Guitar column (NX: middle / GF)
                        InstrumentName = "GUITAR",
                        Chart = chart
                    });
                }

                // Add bass chart if available (NX column order: DRUMS, GUITAR, BASS)
                if (chart.HasBassChart && chart.BassLevel > 0)
                {
                    chartLevels.Add(new ChartLevelInfo
                    {
                        Level = chart.BassLevel,
                        LevelDec = chart.BassLevelDec,
                        InstrumentColumn = 2, // Bass column (NX: right / BA)
                        InstrumentName = "BASS",
                        Chart = chart
                    });
                }
            }

            // Remove duplicate entries: if multiple charts have the same SET.def level and instrument, keep only one.
            // When the resolved chart is among them it wins the cell so the grid
            // shows the chart that actually plays, not an arbitrary first match
            // (HPA-732); row coordinates and chart order are unchanged.
            var resolvedChart = _currentSong.GetCurrentDifficultyChart(_currentDifficulty);
            var uniqueChartLevels = chartLevels
                .GroupBy(c => new { c.Chart.DifficultyLevel, c.InstrumentColumn })
                .Select(g => g.FirstOrDefault(c => ReferenceEquals(c.Chart, resolvedChart))
                    ?? g.First())
                .ToList();

            return uniqueChartLevels;
        }

        /// <summary>
        /// Check if a chart is currently selected
        /// </summary>
        private bool IsChartSelected(ChartLevelInfo chartInfo)
        {
            if (chartInfo == null)
                return false;

            // Get current instrument and chart
            var currentInstrument = GetInstrumentFromDifficulty(_currentDifficulty);
            var currentChart = _currentSong.GetCurrentDifficultyChart(_currentDifficulty);

            // Check if this is the current instrument and chart
            return currentInstrument.Equals(chartInfo.InstrumentName, StringComparison.OrdinalIgnoreCase) &&
                   currentChart != null && currentChart == chartInfo.Chart;
        }

        #endregion
    }
}
