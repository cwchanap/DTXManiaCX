using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Extensions.Logging;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Stage.SongTransition;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// Song transition stage that displays song information before transitioning to performance
    /// Shows song name, artist, difficulty level, and preview image
    /// </summary>
    public class SongTransitionStage : BaseStage, IStageTelemetryProvider
    {
        #region Fields

        private SpriteBatch? _spriteBatch;
        private IResourceManager? _resourceManager;
        private IInputManager? _inputManager;

        // Song information
        private SongListNode? _selectedSong;
        private int _selectedDifficulty;

        // UI Components
        private UIManager? _uiManager;
        private UIPanel _mainPanel = null!;

        // Font rendering
        private IFont? _titleFont;
        private IFont? _artistFont;
        // Latin-only display faces (theme-driven); null when the theme names none.
        private IFont? _titleDisplayFont;
        private IFont? _artistDisplayFont;
        // Mono caption face for the fixed PLAY/PITCH telemetry text — never
        // shares the artist font because that face may be Orbitron, which has
        // no middle dot.
        private IFont? _playbackProfileFont;
        // Explicit NotoSerifJP faces for strings no preferred face covers.
        // Loaded explicitly rather than reusing the theme-driven song-title
        // family, whose bake may be Latin-only (Orbitron has no U+00B7) or
        // carry .notdef gaps — coverage of the playback middle dot is a
        // property of the baked asset, not the family name.
        private IFont? _titleSerifFont;
        private IFont? _artistSerifFont;
        private IFont? _playbackSerifFont;
        // Per-(font, text) CanRender memoization: the drawn strings are stable
        // for the stage's lifetime, so rescanning them every frame is waste.
        private readonly DisplayText.CanRenderCache _coverageCache = new();

        // Text content
        private string? _songTitle;
        private string? _artistName;
        private int _difficultySpriteIndex;
        private string _playbackProfileText = string.Empty;

        // Preview image with rotation support
        private ITexture? _previewTexture;

        // Difficulty sprite
        private ManagedSpriteTexture? _difficultySprite;

        private IFont? _levelNumberFont;
        private ITexture? _levelDigitsTexture;
        private ITexture? _partTexture;
        private IFont? _nxArtistFont;

        // Background and styling
        private Texture2D? _whitePixel;

        // HPA-796: the stage's cached white pixel (ITexture) acquired once per activation;
        // _whitePixel above is its borrowed raw texture.
        private ITexture? _whitePixelResource;
        private ITexture? _backgroundTexture;

        // Sound
        private ISound? _nowLoadingSound;

        // DTXCX-97: the CX Neon loading view when the theme asks for it; null on the classic layout.
        private NeonSongTransitionView? _neonView;

        // Timing
        private double _elapsedTime;

        // Note: Using global stage transition debouncing from BaseGame

        public override StageType Type => StageType.SongTransition;

        #endregion

        #region Constructor

        public SongTransitionStage(IStageGame game) : base(game)
        {
            _inputManager = game.InputManager;
        }

        #endregion

        #region Stage Lifecycle

        public override void Activate(StageTransitionPayload? payload = null)
        {
            // Match BaseStage: an active stage ignores a repeated Activate, so the
            // view, SpriteBatch and resources of the first activation stay owned once.
            if (_currentPhase != StagePhase.Inactive)
                return;

            base.Activate(payload);

            // Get song information from the typed play request
            if (payload is SongPlayRequest request)
            {
                _selectedSong = request.Song;
                _selectedDifficulty = request.Difficulty;
            }

            // Borrow the shared game InputManager (updated by BaseGame). The
            // pending-command boundary already ran in StageManager before this
            // stage became API-visible; suppress held-key repeats here so a key
            // held through the transition cannot skip the loading delay.
            _inputManager = _game.InputManager;
            _inputManager?.ResetKeyRepeatStates();

            // Initialize graphics resources
            _spriteBatch = CreateSpriteBatch(_game.GraphicsDevice);
            _resourceManager = _game.ResourceManager;

            var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;
            if (SongTransitionNeonLayout.UsesNeonLayout(theme) && TryActivateNeonLayout())
            {
                PlayNowLoadingSound();
                _elapsedTime = 0;
                _currentPhase = StagePhase.Normal;
                return;
            }

            // HPA-796: acquire the cached white pixel once per activation from the
            // ResourceManager cache; no private 1×1 texture.
            _whitePixelResource = _resourceManager!.CreateTextureFromColor(Color.White);
            _whitePixel = _whitePixelResource?.Texture;

            // Load background
            LoadBackground();

            // Load sound
            LoadSound();

            // Initialize UI
            InitializeUI();

            // Play the now loading sound
            PlayNowLoadingSound();

            // Reset timing and start in normal phase (no fade)
            _elapsedTime = 0;
            _currentPhase = StagePhase.Normal;

        }

        /// <summary>
        /// With the Neon view active the stage loads only the sound and the jacket; the
        /// view owns the art, fonts, background and rendered textures. On any failure the
        /// view releases what it acquired and the classic path runs unchanged.
        /// </summary>
        private bool TryActivateNeonLayout()
        {
            try
            {
                LoadSound();
                LoadPreviewImageCore(optionalDefault: true);

                var config = _game.ConfigManager?.Config;
                var playSpeedPercent = PlaySpeedRange.SnapAndClamp(
                    config?.PlaySpeedPercent ?? PlaySpeedRange.Default);
                var pitchSemitones = PitchRange.SnapAndClamp(
                    config?.PitchSemitones ?? PitchRange.Default);
                var content = NeonSongTransitionContent.Create(
                    _selectedSong, _selectedDifficulty, playSpeedPercent, pitchSemitones);

                var view = NeonSongTransitionView.TryCreate(
                    _resourceManager!, _game.GraphicsDevice, _game.GraphicsManager, _previewTexture,
                    content, Logger);
                if (view == null)
                    return false;

                try
                {
                    // The stage is drawn before its first update, so the first frame is made here.
                    view.Update(0);
                }
                catch (Exception)
                {
                    view.Release();
                    throw;
                }

                _neonView = view;
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "CX Neon loading screen unavailable");
                return false;
            }
        }

        /// <summary>
        /// A failed Neon update or device-reset rebuild releases the view and switches this
        /// stage to the classic loading layout on the same elapsed time and already-playing
        /// sound, with one unavailable line and the classic resources loaded once.
        /// </summary>
        private void FallBackFromNeon(Exception exception)
        {
            _neonView?.Release();
            _neonView = null;
            Logger.LogWarning(exception, "CX Neon loading screen unavailable");

            _whitePixelResource = _resourceManager!.CreateTextureFromColor(Color.White);
            _whitePixel = _whitePixelResource?.Texture;
            LoadBackground();
            InitializeUI();
        }

        /// <summary>
        /// Creates the <see cref="SpriteBatch"/> used by this stage. Extracted as a seam so
        /// headless tests can activate the stage without a graphics device.
        /// </summary>
        protected virtual SpriteBatch? CreateSpriteBatch(GraphicsDevice graphicsDevice)
            => graphicsDevice != null ? new SpriteBatch(graphicsDevice) : null;

        /// <summary>This stage loads its own background (classic) or none (Neon); BaseStage loads none.</summary>
        protected override string? GetBackgroundTexturePath() => null;

        public override void Deactivate()
        {
            // Release the Neon view before the jacket it borrows is released.
            _neonView?.Release();
            _neonView = null;

            // Clean up UI
            if (_uiManager != null)
            {
                _uiManager?.Dispose();
                _uiManager = null;
            }

            // The shared game InputManager is never owned or disposed here.
            // StageManager runs the departure pending-command boundary after this
            // teardown and before the destination becomes visible; this stage only
            // suppresses held-key repeats so they cannot leak into the destination.
            _inputManager?.ResetKeyRepeatStates();
            _inputManager = null;

            // Clean up graphics resources — the raw pixel is borrowed; release the
            // cached reference instead of disposing the texture (HPA-796).
            _whitePixelResource?.RemoveReference();
            _whitePixelResource = null;
            _whitePixel = null;
            if (_spriteBatch != null)
            {
                _spriteBatch?.Dispose();
                _spriteBatch = null;
            }

            // Clean up background texture (using reference counting)
            if (_backgroundTexture != null)
            {
                _backgroundTexture?.RemoveReference();
                _backgroundTexture = null;
            }

            // Clean up preview texture (using reference counting)
            if (_previewTexture != null)
            {
                _previewTexture?.RemoveReference();
                _previewTexture = null;
            }

            // Clean up difficulty sprite (using reference counting)
            if (_difficultySprite != null)
            {
                _difficultySprite?.RemoveReference();
                _difficultySprite = null;
            }

            // Clean up level number font
            _levelNumberFont?.RemoveReference();
            _levelNumberFont = null;
            _levelDigitsTexture?.RemoveReference();
            _levelDigitsTexture = null;
            _partTexture?.RemoveReference();
            _partTexture = null;
            _nxArtistFont?.RemoveReference();
            _nxArtistFont = null;

            // Clean up fonts
            if (_titleFont != null)
            {
                _titleFont?.RemoveReference();
                _titleFont = null;
            }
            if (_artistFont != null)
            {
                _artistFont?.RemoveReference();
                _artistFont = null;
            }
            _titleDisplayFont?.RemoveReference();
            _titleDisplayFont = null;
            _artistDisplayFont?.RemoveReference();
            _artistDisplayFont = null;
            _playbackProfileFont?.RemoveReference();
            _playbackProfileFont = null;
            _titleSerifFont?.RemoveReference();
            _titleSerifFont = null;
            _artistSerifFont?.RemoveReference();
            _artistSerifFont = null;
            _playbackSerifFont?.RemoveReference();
            _playbackSerifFont = null;

            // Clean up sounds
            if (_nowLoadingSound != null)
            {
                _nowLoadingSound?.RemoveReference();
                _nowLoadingSound = null;
            }

            // base.Deactivate() sets _currentPhase = Inactive after running
            // CleanupStageBackground(). Setting it here first would short-circuit
            // the base guard and skip background cleanup, leaving a disposed
            // texture reference after a skin switch.
            base.Deactivate();
        }

        #endregion


        #region Initialization

        private void LoadBackground()
        {
            try
            {
                // Clean up existing background texture first
                if (_backgroundTexture != null)
                {
                    _backgroundTexture.RemoveReference();
                    _backgroundTexture = null;
                }

                // Try to load a background texture using layout constants
                _backgroundTexture = _resourceManager?.LoadTexture(SongTransitionUILayout.Background.DefaultBackgroundPath);
            }
            catch (Exception)
            {
            }
        }

        private void LoadSound()
        {
            try
            {
                // Clean up existing sound first
                if (_nowLoadingSound != null)
                {
                    _nowLoadingSound.RemoveReference();
                    _nowLoadingSound = null;
                }

                // Load now loading sound for song selection
                _nowLoadingSound = _resourceManager?.LoadSound(SoundPath.NowLoading);
            }
            catch (Exception)
            {
                try
                {
                    // Fallback to decide sound if Now loading.ogg doesn't work
                    _nowLoadingSound = _resourceManager?.LoadSound(SoundPath.Decide);
                }
                catch (Exception)
                {
                    _nowLoadingSound = null;
                }
            }
        }

        private void PlayNowLoadingSound()
        {
            try
            {
                if (_nowLoadingSound == null)
                    return;

                _nowLoadingSound.Play(0.9f); // Play at 90% volume
            }
            catch (Exception)
            {
                // Continue without sound
            }
        }


        private void InitializeUI()
        {
            _uiManager = new UIManager();

            // Create main panel sized to the fixed virtual resolution. InitializeUI runs during
            // OnActivate (not during draw), so GraphicsDevice.Viewport is the back buffer (window
            // size), NOT the 1280x720 render target.
            _mainPanel = new UIPanel
            {
                Position = Vector2.Zero,
                Size = new Vector2(GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight),
                BackgroundColor = Color.DarkBlue * 0.8f, // More visible background
                LayoutMode = PanelLayoutMode.Manual
            };

            // Get song information from the game-owned song library if available
            _songTitle = _selectedSong?.DisplayTitle ?? "Unknown Song";
            _artistName = _selectedSong?.DatabaseSong?.Artist ?? "Unknown Artist";
            _difficultySpriteIndex = ResolveDifficultySpriteIndex(_selectedSong, _selectedDifficulty);
            _playbackProfileText = CreatePlaybackProfileText();

            // Load fonts for text rendering
            LoadFonts();

            // Load preview image if available
            LoadPreviewImage();

            // Load difficulty sprite
            LoadDifficultySprite();

            // Load level number font
            LoadLevelNumberFont();

            // NX bitmap level digits and instrument plate (both optional skin art)
            LoadNxTransitionTextures();

            // Add panel to UI manager
            _uiManager.AddRootContainer(_mainPanel);

            // Activate the main panel
            _mainPanel.Activate();
        }

        private string SongTitleFontFamily =>
            (_resourceManager?.CurrentTheme ?? SkinTheme.Empty).GetSongTitleFontFamily();

        private void LoadFonts()
        {

            try
            {
                // Clean up existing title font first
                if (_titleFont != null)
                {
                    _titleFont.RemoveReference();
                    _titleFont = null;
                }

                // Load title font using layout configuration
                _titleFont = _resourceManager?.LoadFont(SongTitleFontFamily, SongTransitionUILayout.SongTitle.FontSize);
            }
            catch (Exception)
            {
                // Title font load failed, continue without it
            }

            try
            {
                // Clean up existing artist font first
                if (_artistFont != null)
                {
                    _artistFont.RemoveReference();
                    _artistFont = null;
                }

                // Load artist font using layout configuration
                _artistFont = _resourceManager?.LoadFont(SongTitleFontFamily, SongTransitionUILayout.Artist.FontSize);
            }
            catch (Exception)
            {
                // Artist font load failed, continue without it
            }

            try
            {
                _nxArtistFont?.RemoveReference();
                _nxArtistFont = null;
                // NX's 30pt artist is ~40px; the 30px request would snap to the 24px asset.
                if (UsesEdgeTitleStyle(_resourceManager?.CurrentTheme ?? SkinTheme.Empty))
                    _nxArtistFont = _resourceManager?.LoadFont(SongTitleFontFamily, SongTransitionUILayout.Artist.NxFontRequestSize);
            }
            catch (Exception)
            {
            }

            LoadSerifFallbackFonts();
            LoadDisplayFonts();
        }

        /// <summary>
        /// The CJK/middle-dot capable faces every uncovered string falls back
        /// to, at the same sizes the legacy song-title fonts use so EdgeText's
        /// NotoSerifJP-tuned offsets stay correct. Independent of
        /// <see cref="SongTitleFontFamily"/>: that family is theme-driven and
        /// may resolve to a face whose bake lacks the playback middle dot or
        /// needed CJK glyphs, while these explicit NotoSerifJP loads are not.
        /// </summary>
        private void LoadSerifFallbackFonts()
        {
            _titleSerifFont?.RemoveReference();
            _titleSerifFont = null;
            _artistSerifFont?.RemoveReference();
            _artistSerifFont = null;
            _playbackSerifFont?.RemoveReference();
            _playbackSerifFont = null;

            _titleSerifFont = TryLoadSerifFont(SongTransitionUILayout.SongTitle.FontSize);
            _artistSerifFont = TryLoadSerifFont(SongTransitionUILayout.Artist.FontSize);
            _playbackSerifFont = TryLoadSerifFont(SongTransitionUILayout.Artist.FontSize);
        }

        private IFont? TryLoadSerifFont(int size)
        {
            if (_resourceManager == null)
                return null;
            try
            {
                return _resourceManager.LoadFont("NotoSerifJP", size);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Loads the theme's Latin display faces for the title/artist. The serif
        /// fonts above stay loaded as the CJK fallback, so a failure here (or an
        /// unthemed skin) simply keeps NX rendering.
        /// </summary>
        private void LoadDisplayFonts()
        {
            _titleDisplayFont?.RemoveReference();
            _titleDisplayFont = null;
            _artistDisplayFont?.RemoveReference();
            _artistDisplayFont = null;
            _playbackProfileFont?.RemoveReference();
            _playbackProfileFont = null;
            _coverageCache.Clear();

            var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;

            _titleDisplayFont = TryLoadDisplayFont(
                ResolveTitleFontFamily(theme), ResolveTitleFontSize(theme));
            _artistDisplayFont = TryLoadDisplayFont(
                ResolveArtistFontFamily(theme), ResolveArtistFontSize(theme));
            _playbackProfileFont = TryLoadDisplayFont(
                ResolvePlaybackProfileFontFamily(theme), ResolvePlaybackProfileFontSize(theme));
        }

        /// <summary>
        /// Acquire one optional display face; an empty family, a failed load,
        /// or a font that is not the requested face (flagged default fallback
        /// or silent family substitution) yields null so the serif font keeps
        /// drawing that role. Rejected owned references are released
        /// immediately rather than retained until deactivation.
        /// </summary>
        private IFont? TryLoadDisplayFont(string family, int size)
        {
            if (family.Length == 0 || _resourceManager == null)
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

        private void LoadPreviewImage() => LoadPreviewImageCore(optionalDefault: false);

        /// <summary>
        /// The jacket lookup shared by both layouts: preview image, then the common file
        /// names, then the skin's default picture. With <paramref name="optionalDefault"/>
        /// (Neon) the default step reports a failed load instead of keeping the white 1×1
        /// fallback, so the view shows its placeholder and no backdrop.
        /// </summary>
        private void LoadPreviewImageCore(bool optionalDefault)
        {
            try
            {
                // Clean up existing preview texture first
                if (_previewTexture != null)
                {
                    _previewTexture.RemoveReference();
                    _previewTexture = null;
                }

                // Try to load preview image from song data - use PreviewImage field for images, not PreviewFile (which is for audio)
                if (_selectedSong?.DatabaseChart?.PreviewImage != null)
                {

                    // Get the chart directory and combine with relative preview image path
                    string chartPath = _selectedSong.DatabaseChart.FilePath;
                    string? chartDirectory = System.IO.Path.GetDirectoryName(chartPath);
                    // A null directory comes from a null chart path or a root path; Path.Combine
                    // then throws ArgumentNullException as before, and the outer catch skips all
                    // preview fallbacks.
                    string previewImagePath = System.IO.Path.Combine(chartDirectory!, _selectedSong.DatabaseChart.PreviewImage);

                    // Convert to absolute path to avoid ResourceManager's skin-based path resolution
                    string absolutePreviewImagePath = System.IO.Path.GetFullPath(previewImagePath);

                    if (System.IO.File.Exists(absolutePreviewImagePath))
                    {
                        _previewTexture = _resourceManager?.LoadOptionalTexture(absolutePreviewImagePath);
                        if (_previewTexture != null)
                        {
                            return; // Successfully loaded, exit early
                        }
                    }
                }

                // Try fallback preview image if primary not found
                if (_previewTexture == null && _selectedSong != null)
                {

                    // Look for common preview file names in song directory.
                    // Each literal candidate resolves exact-first (unique
                    // case-insensitive fallback included), keeping the
                    // existing candidate priorities and the resource-load
                    // retry/failure behavior below.
                    var songDir = _selectedSong.DirectoryPath ??
                                 (_selectedSong.DatabaseChart?.FilePath != null ?
                                  System.IO.Path.GetDirectoryName(_selectedSong.DatabaseChart.FilePath) : null);
                    if (!string.IsNullOrEmpty(songDir))
                    {
                        var fallbackFiles = new[] { "preview.jpg", "preview.png", "jacket.jpg", "jacket.png" };
                        foreach (var fallbackFile in fallbackFiles)
                        {
                            var fallbackPath = DTXMania.Game.Lib.Song.SongFileLookup.Resolve(
                                songDir,
                                fallbackFile,
                                System.IO.File.Exists,
                                System.IO.Directory.EnumerateFileSystemEntries);
                            if (fallbackPath != null)
                            {
                                _previewTexture = _resourceManager?.LoadOptionalTexture(fallbackPath);
                                if (_previewTexture != null)
                                {
                                    return; // Successfully loaded, exit early
                                }
                            }
                        }
                    }
                }

                // Use default preview image as final fallback
                if (_previewTexture == null)
                {
                    try
                    {
                        _previewTexture = optionalDefault
                            ? _resourceManager?.LoadOptionalTexture(TexturePath.ResultDefaultPreview)
                            : _resourceManager?.LoadTexture(TexturePath.ResultDefaultPreview);
                    }
                    catch (Exception)
                    {
                        // Default preview load failed, continue without preview
                    }
                }
            }
            catch (Exception)
            {
                // Preview image loading failed, continue without preview
            }
        }

        private void LoadDifficultySprite()
        {
            try
            {
                // Clean up existing difficulty sprite first
                if (_difficultySprite != null)
                {
                    _difficultySprite.RemoveReference();
                    _difficultySprite = null;
                }

                // Load the base texture through ResourceManager first
                var baseTexture = _resourceManager?.LoadTexture(TexturePath.DifficultySprite);
                if (baseTexture != null && baseTexture.Texture != null)
                {
                    // Create ManagedSpriteTexture from the loaded texture
                    _difficultySprite = new ManagedSpriteTexture(
                        _game.GraphicsDevice,
                        baseTexture.Texture,
                        TexturePath.DifficultySprite,
                        SongTransitionUILayout.DifficultySprite.SpriteWidth,
                        SongTransitionUILayout.DifficultySprite.SpriteHeight
                    );

                }
            }
            catch (Exception)
            {
                // Continue without difficulty sprite
            }
        }

        private void LoadNxTransitionTextures()
        {
            _levelDigitsTexture?.RemoveReference();
            _levelDigitsTexture = null;
            _partTexture?.RemoveReference();
            _partTexture = null;

            var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;
            try
            {
                if (UsesBitmapLevelDigits(theme))
                    _levelDigitsTexture = _resourceManager?.LoadOptionalTexture(TexturePath.LevelNumberFont);
            }
            catch (Exception)
            {
                _levelDigitsTexture = null;
            }

            try
            {
                _partTexture = _resourceManager?.LoadOptionalTexture(TexturePath.TransitionPartPanel);
            }
            catch (Exception)
            {
                _partTexture = null;
            }
        }

        private void LoadLevelNumberFont()
        {
            var oldFont = _levelNumberFont;
            _levelNumberFont = null;
            try
            {
                var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;
                _levelNumberFont = _resourceManager?.LoadFont(
                    ResolveLevelFontFamily(theme), ResolveLevelFontSize(theme));
            }
            catch (Exception)
            {
                // Restore old font on failure
                _levelNumberFont = oldFont;
                oldFont = null; // prevent double-release in finally
            }
            finally
            {
                oldFont?.RemoveReference();
            }
        }


        private float GetCurrentDifficultyLevel()
        {
            // Guard against null song - can happen if shared data was missing
            if (_selectedSong == null)
                return 0;

            // Get the chart for the current difficulty level
            var chart = _selectedSong.GetCurrentDifficultyChart(_selectedDifficulty);
            if (chart == null)
                return 0;

            // Get the appropriate level based on the current instrument
            // For now, assuming drums mode - this could be expanded later
            return chart.DrumLevel > 0 ? chart.DrumLevel :
                   chart.GuitarLevel > 0 ? chart.GuitarLevel :
                   chart.BassLevel > 0 ? chart.BassLevel : 0;
        }

        private int GetCurrentDifficultyLevelDec()
        {
            var chart = _selectedSong?.GetCurrentDifficultyChart(_selectedDifficulty);
            if (chart == null)
                return 0;

            return chart.DrumLevel > 0 ? chart.DrumLevelDec :
                   chart.GuitarLevel > 0 ? chart.GuitarLevelDec :
                   chart.BassLevel > 0 ? chart.BassLevelDec : 0;
        }

        #endregion

        #region Update and Draw

        protected override void OnUpdate(double deltaTime)
        {
            _elapsedTime += deltaTime;

            // Handle input
            HandleInput();

            // Update the Neon view (disk spin, progress bar, device-reset rebuilds). A failed
            // rebuild is an explicit unavailable state: release it and draw classic from the
            // same clock without replaying the sound.
            if (_neonView is { } neonView)
            {
                try
                {
                    neonView.Update(_elapsedTime);
                }
                catch (Exception ex)
                {
                    FallBackFromNeon(ex);
                }
            }

            // Update UI
            _uiManager?.Update(deltaTime);

            // Auto transition after delay (only if user hasn't pressed anything and debounce allows)
            if (_elapsedTime >= SongTransitionUILayout.Timing.AutoTransitionDelay && _currentPhase == StagePhase.Normal)
            {
                if (_game.CanPerformStageTransition())
                {
                    _game.MarkStageTransition();
                    TransitionToPerformance();
                }
            }

            // Update phase
            UpdatePhase();
        }

        [ExcludeFromCodeCoverage]
        protected override void OnDraw(double deltaTime)
        {
            var spriteBatch = _spriteBatch;
            if (spriteBatch == null)
                return;

            if (_neonView != null)
            {
                _neonView.Draw(spriteBatch);
                return;
            }

            spriteBatch.Begin();

            // Draw background
            DrawBackground(spriteBatch);

            // Draw UI without fade effects (simpler approach)
            _uiManager?.Draw(spriteBatch, deltaTime);

            // NX (CStageSongLoading) draws the jacket first, so a long title runs over
            // it; the shadow-style layout keeps the jacket on top of its capped title.
            bool jacketUnderText = UsesEdgeTitleStyle(_resourceManager?.CurrentTheme ?? SkinTheme.Empty);
            if (jacketUnderText)
                DrawPreviewImage(spriteBatch);

            // Draw text with ManagedFont
            DrawText(spriteBatch);

            // Draw difficulty background rectangle
            DrawDifficultyBackground(spriteBatch);

            // NX instrument plate (6_Part.png, drums row) above the difficulty plate
            DrawPartPanel(spriteBatch);

            // Draw difficulty sprite
            DrawDifficultySprite(spriteBatch);

            // Draw difficulty level number
            DrawDifficultyLevelNumber(spriteBatch);

            // Draw preview image with rotation separately
            if (!jacketUnderText)
                DrawPreviewImage(spriteBatch);

            spriteBatch.End();
        }

        private void DrawBackground(SpriteBatch spriteBatch)
        {
            var viewport = _game.GraphicsDevice.Viewport;

            if (_backgroundTexture != null)
            {
                _backgroundTexture.Draw(spriteBatch, Vector2.Zero);
            }
            else if (_whitePixel != null)
            {
                // Fallback to a simple gradient background using layout constants
                var topColor = SongTransitionUILayout.Background.GradientTopColor;
                var bottomColor = SongTransitionUILayout.Background.GradientBottomColor;

                // Simple vertical gradient using fewer draws for better performance
                for (int y = 0; y < viewport.Height; y += SongTransitionUILayout.Background.GradientLineSpacing)
                {
                    float ratio = (float)y / viewport.Height;
                    var color = Color.Lerp(topColor, bottomColor, ratio);
                    var lineRect = new Rectangle(0, y, viewport.Width, SongTransitionUILayout.Background.GradientLineSpacing);
                    spriteBatch.Draw(_whitePixel, lineRect, color);
                }
            }
            else
            {
                // Last resort - just clear with a color
                _game.GraphicsDevice.Clear(Color.DarkBlue);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawText(SpriteBatch spriteBatch)
        {
            try
            {
                var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;
                if (UsesEdgeTitleStyle(theme))
                    DrawEdgeTitleAndArtist(spriteBatch, theme);
                else
                    DrawShadowTitleAndArtist(spriteBatch, theme);

                // The PLAY/PITCH profile is fixed telemetry text (always contains
                // a middle dot), so the theme's mono caption face keeps priority,
                // then the song-title family faces at artist/title size — a
                // covering family (e.g. BIZ UDPGothic) keeps its captions
                // in-family instead of dropping to the serif. Strings no
                // preferred face covers (an Orbitron family lacks U+00B7) fall
                // to the explicit NotoSerifJP serif, then the legacy artist/title
                // fonts only when even that is unavailable.
                var profileFont = DisplayText.SelectFont(_playbackProfileText, _coverageCache,
                    _playbackSerifFont, _artistFont ?? _titleFont,
                    _playbackProfileFont, _artistFont, _titleFont);
                if (profileFont != null && !string.IsNullOrEmpty(_playbackProfileText))
                {
                    profileFont.DrawStringWithShadow(
                        spriteBatch,
                        _playbackProfileText,
                        SongTransitionUILayout.PlaybackProfile.Position,
                        SongTransitionUILayout.PlaybackProfile.TextColor,
                        Color.Black * 0.8f,
                        new Vector2(1, 1));
                }

                // Note: Difficulty is now drawn as sprite in DrawDifficultySprite method
            }
            catch (Exception)
            {
                // Text drawing failed, continue without text
            }
        }

        /// <summary>
        /// NX CStageSongLoading: one line each, black letters inside a light edge,
        /// squeezed horizontally once wider than 625px.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawEdgeTitleAndArtist(SpriteBatch spriteBatch, ISkinTheme theme)
        {
            var titleFont = DisplayText.SelectFont(_songTitle, _coverageCache,
                _titleSerifFont, _titleFont, _titleDisplayFont, _titleFont);
            if (titleFont != null && !string.IsNullOrEmpty(_songTitle))
            {
                float scale = EdgeText.ScaleForPointSize(titleFont, SongTransitionUILayout.SongTitle.NxPointSize);
                int maxWidth = ResolveTitleMaxWidth(theme);
                EdgeText.Draw(spriteBatch, titleFont, _songTitle,
                    EdgeText.NxPosition(titleFont, SongTransitionUILayout.SongTitle.Position,
                        SongTransitionUILayout.SongTitle.NxPointSize),
                    scale, maxWidth > 0 ? maxWidth : SongTransitionUILayout.SongTitle.NxMaxWidth,
                    Color.Black, Color.White, SongTransitionUILayout.SongTitle.NxOutlineThickness);
            }

            var artistFont = DisplayText.SelectFont(_artistName, _coverageCache,
                _artistSerifFont, _nxArtistFont ?? _artistFont,
                _artistDisplayFont, _nxArtistFont, _artistFont);
            if (artistFont != null && !string.IsNullOrEmpty(_artistName))
            {
                float scale = EdgeText.ScaleForPointSize(artistFont, SongTransitionUILayout.Artist.NxPointSize);
                EdgeText.Draw(spriteBatch, artistFont, _artistName,
                    EdgeText.NxPosition(artistFont, ResolveArtistPosition(theme),
                        SongTransitionUILayout.Artist.NxPointSize),
                    scale, SongTransitionUILayout.SongTitle.NxMaxWidth,
                    Color.Black, Color.White, SongTransitionUILayout.SongTitle.NxOutlineThickness);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawShadowTitleAndArtist(SpriteBatch spriteBatch, ISkinTheme theme)
        {
            // Draw song title using layout configuration. The theme's display
            // face only carries its baked cmap subset, so titles it cannot
            // cover keep the CJK/middle-dot capable faces.
            var titleFont = DisplayText.SelectFont(_songTitle, _coverageCache,
                _titleSerifFont, _titleFont, _titleDisplayFont, _titleFont);
            if (titleFont != null && !string.IsNullOrEmpty(_songTitle))
            {
                var titleColor = SongTransitionUILayout.SongTitle.TextColor;
                // The preview jacket draws after (over) the title; the themed
                // cap keeps long titles from running underneath it. Instead of
                // truncating, the full title shrinks and/or wraps to fit.
                var maxWidth = ResolveTitleMaxWidth(theme);
                var (lines, scale) = ComputeTitleLayout(
                    text => titleFont.MeasureString(text).X, _songTitle, maxWidth);

                var lineHeight = titleFont.LineSpacing * scale;
                var position = SongTransitionUILayout.SongTitle.Position;
                // Anchor multi-row titles around the single-row position so the
                // block stays visually centered between the header and artist.
                position.Y -= (lines.Length - 1) * lineHeight / 2f;
                foreach (var line in lines)
                {
                    DrawScaledTextWithShadow(spriteBatch, titleFont, line, position, titleColor,
                        scale, new Vector2(2, 2));
                    position.Y += lineHeight;
                }
            }

            // Draw artist name using layout configuration
            var artistFont = DisplayText.SelectFont(_artistName, _coverageCache,
                _artistSerifFont, _artistFont, _artistDisplayFont, _artistFont);
            if (artistFont != null && !string.IsNullOrEmpty(_artistName))
            {
                var artistColor = SongTransitionUILayout.Artist.TextColor;

                // Draw with shadow for better visibility
                artistFont.DrawStringWithShadow(spriteBatch, _artistName, ResolveArtistPosition(theme),
                    artistColor, Color.Black * 0.8f, new Vector2(1, 1));
            }
        }

        private string CreatePlaybackProfileText()
        {
            var config = _game.ConfigManager?.Config;
            var playSpeedPercent = PlaySpeedRange.SnapAndClamp(
                config?.PlaySpeedPercent ?? PlaySpeedRange.Default);
            var pitchSemitones = PitchRange.SnapAndClamp(
                config?.PitchSemitones ?? PitchRange.Default);

            var theme = _resourceManager?.CurrentTheme ?? SkinTheme.Empty;
            return ShouldShowPlaybackProfile(theme, playSpeedPercent, pitchSemitones)
                ? PlaybackProfileFormatter.Format(playSpeedPercent, pitchSemitones)
                : string.Empty;
        }

        /// <summary>
        /// NX shows no play-speed line on the loading screen; CX names a changed
        /// speed or pitch, and "Transition.ShowDefaultPlaybackProfile" keeps the
        /// 1.00x / 0 st line too.
        /// </summary>
        internal static bool ShouldShowPlaybackProfile(ISkinTheme theme, int playSpeedPercent, int pitchSemitones) =>
            !PlaybackProfileFormatter.IsDefault(playSpeedPercent, pitchSemitones)
            || theme.GetBool("Transition.ShowDefaultPlaybackProfile", false);

        [ExcludeFromCodeCoverage]
        private void DrawScaledTextWithShadow(SpriteBatch spriteBatch, IFont font, string text, Vector2 position,
            Color color, float scale, Vector2 shadowOffset)
        {
            if (scale >= 1f)
            {
                font.DrawStringWithShadow(spriteBatch, text, position, color,
                    Color.Black * 0.8f, shadowOffset);
                return;
            }

            var scaleVector = new Vector2(scale, scale);
            font.DrawString(spriteBatch, text, position + shadowOffset, Color.Black * 0.8f,
                rotation: 0f, origin: Vector2.Zero, scale: scaleVector,
                effects: SpriteEffects.None, layerDepth: 0f);
            font.DrawString(spriteBatch, text, position, color,
                rotation: 0f, origin: Vector2.Zero, scale: scaleVector,
                effects: SpriteEffects.None, layerDepth: 0f);
        }

        [ExcludeFromCodeCoverage]
        /// <summary>
        /// Difficulty plate backdrop color: "Transition.DifficultyPanel" → NX
        /// opaque gray. Skins with dark panel styling (CX Neon) substitute a
        /// translucent panel tone so the plate matches their other panels.
        /// </summary>
        internal static Color ResolveDifficultyPanelColor(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetColor("Transition.DifficultyPanel", Color.Transparent);

        /// <summary>
        /// Top of the difficulty plate: "Transition.DifficultySpriteY" → NX 102. The
        /// backdrop and the font-drawn level hang off the same row.
        /// </summary>
        internal static int ResolveDifficultySpriteY(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetInt("Transition.DifficultySpriteY", SongTransitionUILayout.DifficultySprite.Y);

        internal static Vector2 ResolveDifficultySpritePosition(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            new Vector2(SongTransitionUILayout.DifficultySprite.X, ResolveDifficultySpriteY(theme));

        /// <summary>
        /// Artist line: "Transition.ArtistY" → NX 360.
        /// </summary>
        internal static Vector2 ResolveArtistPosition(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            new Vector2(SongTransitionUILayout.Artist.X,
                theme.GetInt("Transition.ArtistY", SongTransitionUILayout.Artist.Y));

        /// <summary>
        /// "Transition.TitleStyle" → "edge": NX black letters in a light edge on one
        /// squeezed line. "shadow" keeps the white, wrapping title with a drop shadow.
        /// </summary>
        internal static bool UsesEdgeTitleStyle(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            !string.Equals(
                theme.GetString("Transition.TitleStyle", "edge")?.Trim(),
                "shadow",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The level draws with NX's 6_LevelNumber.png digits unless the skin names a
        /// font for it ("Transition.LevelFontFamily").
        /// </summary>
        internal static bool UsesBitmapLevelDigits(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            string.IsNullOrWhiteSpace(theme.GetString("Transition.LevelFontFamily", string.Empty));

        /// <summary>
        /// Centre of the rotated jacket: "Transition.JacketCenterX/Y" → NX (819.74, 239.64).
        /// </summary>
        internal static Vector2 ResolveJacketCenter(DTXMania.Game.Lib.Resources.ISkinTheme theme)
        {
            var nx = SongTransitionUILayout.PreviewImage.NxCenter;
            int x = theme.GetInt("Transition.JacketCenterX", int.MinValue);
            int y = theme.GetInt("Transition.JacketCenterY", int.MinValue);
            return new Vector2(x == int.MinValue ? nx.X : x, y == int.MinValue ? nx.Y : y);
        }

        /// <summary>
        /// Splits a formatted level ("9.60") into NX's integer and two-digit decimal
        /// parts; null for an unrated chart.
        /// </summary>
        internal static (string integer, string decimals)? SplitLevelText(string levelText)
        {
            if (string.IsNullOrEmpty(levelText) || levelText == "--")
                return null;

            int dot = levelText.IndexOf('.');
            return dot < 0
                ? (levelText, "00")
                : (levelText.Substring(0, dot), levelText.Substring(dot + 1));
        }

        /// <summary>
        /// Left edge of the integer run. NX starts it at x=187, which only fits one digit
        /// before the dot; longer runs (10.05) grow leftwards so their last digit keeps
        /// NX's place.
        /// </summary>
        internal static int ResolveIntegerRunX(string integer) =>
            SongTransitionUILayout.NxLevelDigits.IntegerX
            - Math.Max(0, (integer?.Length ?? 0) - 1) * SongTransitionUILayout.NxLevelDigits.Advance;

        /// <summary>
        /// "Transition.JacketAnchor=topleft" keeps CX's original jacket transform: the
        /// fitted image drawn from <see cref="SongTransitionUILayout.PreviewImage.Position"/>
        /// and rotated about that corner. The default ("center") rotates it about its own
        /// centre at <see cref="ResolveJacketCenter"/>, as NX does.
        /// </summary>
        internal static bool UsesTopLeftJacketAnchor(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            string.Equals(theme.GetString("Transition.JacketAnchor", "center")?.Trim(), "topleft",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Source cell of a large digit in 6_LevelNumber.png ('0'..'9' at x = 100 * n).
        /// </summary>
        internal static Rectangle? GetLargeDigitSource(char ch)
        {
            if (ch < '0' || ch > '9')
                return null;
            return new Rectangle((ch - '0') * SongTransitionUILayout.NxLevelDigits.CellWidth, 0,
                SongTransitionUILayout.NxLevelDigits.CellWidth,
                SongTransitionUILayout.NxLevelDigits.CellHeight);
        }

        /// <summary>
        /// Max pixel width for the song title (0 = unlimited, NX). The rotated
        /// jacket art starts at x~620 and draws over the title, so skins cap
        /// the title to keep long names from running underneath it.
        /// </summary>
        internal static int ResolveTitleMaxWidth(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetInt("Transition.TitleMaxWidth", 0);

        /// <summary>
        /// Optional display font family for the title/artist (e.g. "Orbitron").
        /// Only applied when the acquired face covers the whole string — the
        /// display faces bake a cmap subset without CJK, so uncovered strings
        /// keep the serif font. Empty = NX serif.
        /// </summary>
        internal static string ResolveTitleFontFamily(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetString("Transition.TitleFontFamily", string.Empty);

        internal static int ResolveTitleFontSize(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetInt("Transition.TitleFontSize", SongTransitionUILayout.SongTitle.FontSize);

        internal static string ResolveArtistFontFamily(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetString("Transition.ArtistFontFamily", string.Empty);

        internal static int ResolveArtistFontSize(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetInt("Transition.ArtistFontSize", SongTransitionUILayout.Artist.FontSize);

        /// <summary>
        /// Mono caption face for the fixed PLAY/PITCH telemetry line. The text
        /// always contains a middle dot, which the Orbitron display face lacks —
        /// so this role resolves independently of the artist face and falls
        /// back to the serif artist font only when the themed face cannot cover
        /// the string. Empty = keep the legacy artist-font rendering.
        /// </summary>
        internal static string ResolvePlaybackProfileFontFamily(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetString("Transition.PlaybackProfileFontFamily", string.Empty);

        internal static int ResolvePlaybackProfileFontSize(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetInt("Transition.PlaybackProfileFontSize", SongTransitionUILayout.Artist.FontSize);

        /// <summary>
        /// Font for the numeric level beside the difficulty plate (always ASCII
        /// digits): "Transition.LevelFontFamily"/"Transition.LevelFontSize" →
        /// NX NotoSerifJP 24. An empty themed value is treated as the default
        /// so a malformed `Transition.LevelFontFamily=` line cannot leave the
        /// level number undrawn (LoadFont rejects empty paths).
        /// </summary>
        internal static string ResolveLevelFontFamily(DTXMania.Game.Lib.Resources.ISkinTheme theme)
        {
            var family = theme.GetString("Transition.LevelFontFamily", "NotoSerifJP");
            return string.IsNullOrWhiteSpace(family) ? "NotoSerifJP" : family;
        }

        internal static int ResolveLevelFontSize(DTXMania.Game.Lib.Resources.ISkinTheme theme) =>
            theme.GetInt("Transition.LevelFontSize", 24);

        // Single-line shrink is preferred until the scale would drop below this;
        // beyond that the title wraps to extra rows instead of getting tiny.
        private const float TitleMinSingleLineScale = 0.75f;
        // Hard floor for the shared scale once wrapping is in play.
        private const float TitleMinScale = 0.6f;
        private const int TitleMaxLines = 2;

        /// <summary>
        /// Lays out the full song title inside <paramref name="maxWidth"/> without
        /// ever dropping characters: a fitting title stays one full-size line, a
        /// slightly-wide title shrinks in place, and anything wider wraps to up
        /// to two rows (shrinking the shared scale when even that is not enough).
        /// </summary>
        internal static (string[] lines, float scale) ComputeTitleLayout(
            Func<string, float> measure, string title, int maxWidth)
        {
            if (string.IsNullOrEmpty(title) || maxWidth <= 0)
                return (new[] { title ?? string.Empty }, 1f);

            float width = measure(title);
            if (width <= maxWidth)
                return (new[] { title }, 1f);

            float singleLineScale = maxWidth / width;
            if (singleLineScale >= TitleMinSingleLineScale)
                return (new[] { title }, singleLineScale);

            var lines = WrapToWidth(measure, title, maxWidth);
            if (lines.Length <= TitleMaxLines)
                return (lines, 1f);

            // Too many rows at full scale: shrink the shared scale (widening the
            // effective per-row budget) until the wrap fits the row cap.
            for (float scale = 0.95f; scale >= TitleMinScale - 0.001f; scale -= 0.05f)
            {
                lines = WrapToWidth(measure, title, maxWidth / scale);
                if (lines.Length <= TitleMaxLines)
                    return (lines, scale);
            }

            // Pathological title: keep every character at the floor scale even if
            // that needs more rows than the cap.
            return (WrapToWidth(measure, title, maxWidth / TitleMinScale), TitleMinScale);
        }

        /// <summary>
        /// Greedy word wrap; words wider than the limit (and spaceless CJK text)
        /// fall back to per-character breaking. Never drops characters: the
        /// original whitespace runs between words on a kept line are preserved
        /// exactly (repeated spaces are not collapsed), and the separator at a
        /// line break is consumed by the break itself.
        /// </summary>
        internal static string[] WrapToWidth(Func<string, float> measure, string text, float limit)
        {
            var lines = new List<string>();
            var current = new System.Text.StringBuilder();
            // Whitespace run saved from the previous word; appended before the
            // next word when it fits on the current line, dropped when the line
            // breaks (the break replaces the separator).
            var pendingSep = string.Empty;

            int i = 0;
            while (i < text.Length)
            {
                // Read the next non-space run (word).
                int wordStart = i;
                while (i < text.Length && text[i] != ' ') i++;
                var word = text.Substring(wordStart, i - wordStart);

                // Read the following whitespace run (separator), preserved so
                // repeated spaces between words are not collapsed.
                int sepStart = i;
                while (i < text.Length && text[i] == ' ') i++;
                var sep = text.Substring(sepStart, i - sepStart);

                // On a fresh line, leading whitespace is invisible and would
                // only force an immediate wrap, so drop it.
                var addition = current.Length == 0 ? word : pendingSep + word;
                if (measure(current.ToString() + addition) <= limit)
                {
                    current.Append(addition);
                    pendingSep = sep;
                    continue;
                }

                // Doesn't fit. Flush the current line.
                if (current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }

                // Start the new line with this word (dropping the leading
                // separator, which the line break replaces).
                if (measure(word) <= limit)
                {
                    current.Append(word);
                    pendingSep = sep;
                    continue;
                }

                // Word alone exceeds the limit — break it by characters.
                foreach (var ch in word)
                {
                    if (current.Length > 0 && measure(current.ToString() + ch) > limit)
                    {
                        lines.Add(current.ToString());
                        current.Clear();
                    }
                    current.Append(ch);
                }
                pendingSep = sep;
            }

            if (current.Length > 0)
                lines.Add(current.ToString());

            return lines.Count == 0 ? new[] { string.Empty } : lines.ToArray();
        }

        private void DrawDifficultyBackground(SpriteBatch spriteBatch)
        {
            if (_whitePixel == null)
                return;

            try
            {
                var theme = _resourceManager?.CurrentTheme ?? DTXMania.Game.Lib.Resources.SkinTheme.Empty;
                var panelColor = ResolveDifficultyPanelColor(theme);
                if (panelColor.A == 0)
                    return;

                // Backdrop rectangle behind the tier plate + level number.
                var position = ResolveDifficultySpritePosition(theme);
                var size = SongTransitionUILayout.DifficultySprite.BackgroundSize;
                var rectangle = new Rectangle((int)position.X, (int)position.Y, (int)size.X, (int)size.Y);

                spriteBatch.Draw(_whitePixel, rectangle, panelColor);
            }
            catch (Exception)
            {
                // Continue without difficulty background
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawPartPanel(SpriteBatch spriteBatch)
        {
            if (_partTexture == null)
                return;

            try
            {
                // NX draws the drums row (j = 0) of 6_Part.png at (191, 52).
                _partTexture.Draw(spriteBatch, new Vector2(SongTransitionUILayout.DifficultySprite.X, 52),
                    new Rectangle(0, 0, SongTransitionUILayout.DifficultySprite.SpriteWidth,
                        SongTransitionUILayout.DifficultySprite.SpriteHeight));
            }
            catch (Exception)
            {
            }
        }

        internal static int ResolveDifficultySpriteIndex(SongListNode? song, int difficulty)
        {
            // Slots are sorted by level, so even a MASTER chart can occupy slot zero.
            // The loading and gameplay badges share tier rows, including DTX at row zero.
            var chart = song.GetCurrentDifficultyChart(difficulty);
            return SongChartHelper.TryGetDifficultyTierRow(chart?.DifficultyLabel, out var row) ? row : 0;
        }

        [ExcludeFromCodeCoverage]
        private void DrawDifficultySprite(SpriteBatch spriteBatch)
        {
            if (_difficultySprite == null)
                return;

            try
            {
                var position = ResolveDifficultySpritePosition(
                    _resourceManager?.CurrentTheme ?? DTXMania.Game.Lib.Resources.SkinTheme.Empty);

                // Draw the difficulty sprite at the specified position
                _difficultySprite.DrawSprite(spriteBatch, _difficultySpriteIndex, position);
            }
            catch (Exception)
            {
                // Continue without difficulty sprite
            }
        }

        private void DrawDifficultyLevelNumber(SpriteBatch spriteBatch)
        {
            try
            {
                // Get the difficulty level from the current song chart
                var difficultyLevel = GetCurrentDifficultyLevel();
                if (difficultyLevel <= 0)
                    return;

                // Use the same DTX level encoding rules as Song Select and Results.
                var levelText = ChartLevelFormatter.Format((int)difficultyLevel, GetCurrentDifficultyLevelDec());

                if (_levelDigitsTexture != null)
                {
                    DrawLargeLevelDigits(spriteBatch, levelText);
                    return;
                }

                if (_levelNumberFont == null)
                    return;

                // The font-drawn level sits right under the difficulty plate.
                var position = ResolveDifficultySpritePosition(
                        _resourceManager?.CurrentTheme ?? DTXMania.Game.Lib.Resources.SkinTheme.Empty)
                    + new Vector2(0, SongTransitionUILayout.DifficultySprite.SpriteHeight);
                var textColor = SongTransitionUILayout.DifficultyLevelNumber.TextColor;

                _levelNumberFont.DrawString(spriteBatch, levelText, position, textColor);
            }
            catch (Exception)
            {
                // Continue without level number
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawLargeLevelDigits(SpriteBatch spriteBatch, string levelText)
        {
            var parts = SplitLevelText(levelText);
            if (parts == null || _levelDigitsTexture == null)
                return;

            _levelDigitsTexture.Draw(spriteBatch, SongTransitionUILayout.NxLevelDigits.DotPosition,
                SongTransitionUILayout.NxLevelDigits.DotSource);
            DrawLargeDigitRun(spriteBatch, parts.Value.integer, ResolveIntegerRunX(parts.Value.integer));
            DrawLargeDigitRun(spriteBatch, parts.Value.decimals, SongTransitionUILayout.NxLevelDigits.DecimalX);
        }

        [ExcludeFromCodeCoverage]
        private void DrawLargeDigitRun(SpriteBatch spriteBatch, string digits, int x)
        {
            foreach (var ch in digits)
            {
                var source = GetLargeDigitSource(ch);
                if (source.HasValue)
                    _levelDigitsTexture!.Draw(spriteBatch,
                        new Vector2(x, SongTransitionUILayout.NxLevelDigits.Y), source.Value);
                x += ch == '.' ? SongTransitionUILayout.NxLevelDigits.DotAdvance : SongTransitionUILayout.NxLevelDigits.Advance;
            }
        }

        private void DrawPreviewImage(SpriteBatch spriteBatch)
        {
            if (_previewTexture == null)
                return;

            try
            {
                var size = SongTransitionUILayout.PreviewImage.Size;
                var rotation = SongTransitionUILayout.PreviewImage.RotationRadians;

                // Fit inside 384x384 keeping the aspect ratio (NX: smaller factor wins).
                var uniformScale = Math.Min(size.X / _previewTexture.Width, size.Y / _previewTexture.Height);
                var finalScale = new Vector2(uniformScale, uniformScale);

                var theme = _resourceManager?.CurrentTheme ?? DTXMania.Game.Lib.Resources.SkinTheme.Empty;
                if (UsesTopLeftJacketAnchor(theme))
                {
                    _previewTexture.Draw(spriteBatch, SongTransitionUILayout.PreviewImage.Position,
                        finalScale, rotation, Vector2.Zero);
                    return;
                }

                // NX rotates the jacket about its own centre.
                var origin = new Vector2(_previewTexture.Width / 2f, _previewTexture.Height / 2f);
                _previewTexture.Draw(spriteBatch, ResolveJacketCenter(theme), finalScale, rotation, origin);
            }
            catch (Exception)
            {
                // Preview image drawing failed, continue without preview
            }
        }

        private void UpdatePhase()
        {
            switch (_currentPhase)
            {
                case StagePhase.FadeIn:
                    if (_elapsedTime >= SongTransitionUILayout.Timing.FadeInDuration)
                    {
                        _currentPhase = StagePhase.Normal;
                    }
                    break;

                case StagePhase.FadeOut:
                    if (_elapsedTime >= SongTransitionUILayout.Timing.FadeOutDuration)
                    {
                        // Transition complete
                        PerformTransition();
                    }
                    break;
            }
        }

        #endregion

        #region Input Handling

        private void HandleInput()
        {
            if (_inputManager == null)
                return;

            var commands = _inputManager.GetInputCommands();
            while (commands.Count > 0)
            {
                var command = commands.Dequeue();
                if (!ExecuteInputCommand(command))
                    break; // a transition was accepted; discard the rest of the batch
            }
        }

        // Returns false once a stage transition has been accepted — the stage is
        // departing, so remaining queued commands must not be executed. If the
        // manager refuses the transition the phase stays Normal and the batch
        // continues instead of being discarded.
        private bool ExecuteInputCommand(InputCommand command)
        {
            switch (command.Type)
            {
                case InputCommandType.Activate:
                    if (_game.CanPerformStageTransition())
                    {
                        _game.MarkStageTransition();
                        TransitionToPerformance();
                        return _currentPhase == StagePhase.Normal;
                    }
                    break;

                case InputCommandType.Back:
                    if (_game.CanPerformStageTransition())
                    {
                        _game.MarkStageTransition();
                        TransitionBackToSongSelect();
                        return _currentPhase == StagePhase.Normal;
                    }
                    break;
            }

            return true;
        }

        #endregion

        #region Telemetry

        public void PopulateTelemetry(GameTelemetrySnapshot telemetry)
        {
            ArgumentNullException.ThrowIfNull(telemetry);

            telemetry.SelectedSongTitle = _selectedSong?.DisplayTitle ?? _selectedSong?.Title;
            telemetry.SelectedDifficulty = _selectedDifficulty;
            telemetry.ChartLoaded = _selectedSong?.GetCurrentDifficultyChart(_selectedDifficulty) != null;
            var config = _game.ConfigManager?.Config;
            telemetry.PlaySpeedPercent = PlaySpeedRange.SnapAndClamp(
                config?.PlaySpeedPercent ?? PlaySpeedRange.Default);
            telemetry.PitchSemitones = PitchRange.SnapAndClamp(
                config?.PitchSemitones ?? PitchRange.Default);
            telemetry.PlaybackProfileFrozen = false;
        }

        #endregion

        #region Stage Transitions

        private void TransitionToPerformance()
        {
            if (_currentPhase == StagePhase.FadeOut)
                return; // Already transitioning

            // Transition immediately without fade
            PerformTransition();
        }

        private void TransitionBackToSongSelect()
        {
            // Go back to song selection immediately. The handoff marker tells
            // StageManager this is the accepted SongTransition→SongSelect route:
            // it runs the one input boundary clear in the completion path, and
            // SongSelect skips its duplicate entry clear (HPA-804).
            StageManager?.ChangeStage(
                StageType.SongSelect,
                new InstantTransition(),
                new SongSelectInputHandoff());
        }

        private void PerformTransition()
        {
            // Forward the selected song and difficulty to the performance stage
            SongPlayRequest? request = null;
            if (_selectedSong != null)
            {
                // Reuse the incoming play request so a pre-parsed chart carried
                // in SongPlayRequest.Chart reaches PerformanceStage instead of
                // being reparsed; rebuild only when the selection diverged.
                request = _transitionPayload is SongPlayRequest incoming && ReferenceEquals(incoming.Song, _selectedSong)
                    ? incoming
                    : new SongPlayRequest(_selectedSong, _selectedDifficulty);
            }

            // Transition to performance stage immediately
            StageManager?.ChangeStage(StageType.Performance, new InstantTransition(), request);
        }

        #endregion
    }
}
