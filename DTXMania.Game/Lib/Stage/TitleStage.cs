using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Title;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Update;
using DTXMania.Game;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// Title stage implementation based on DTXManiaNX CStageTitle
    /// Shows DTXMania logo, version, and main menu options
    /// </summary>
    public class TitleStage : BaseStage
    {
        #region Fields

        private SpriteBatch? _spriteBatch;
        private ITexture? _menuTexture;

        // The CX Neon menu, footer and version, when the theme asks for them and they could be
        // made; null on the classic layout.
        private NeonTitleView? _neonView;
        private Texture2D? _whitePixel;

        // HPA-796: the stage's cached white pixel (ITexture); _whitePixel is its borrowed raw texture.
        private ITexture? _whitePixelResource;
        private IResourceManager? _resourceManager;
        private IFont? _versionFont;

        // Sound effects
        private ISound? _cursorMoveSound;
        private ISound? _selectSound;
        private ISound? _gameStartSound;

        // DTXMania pattern: timing and animation
        private double _elapsedTime;
        private TitlePhase _titlePhase = TitlePhase.FadeIn;



        // Menu system
        private int _currentMenuIndex = 0;
        private readonly string[] _menuItems = { "GAME START", "CONFIG", "EXIT" };
        private const int MenuItemHeight = 39; // 0x27 from original
        private const int MenuItemWidth = 227; // 0xe3 from original
        // Drawing and mouse hit testing share the skin's menu origin.
        private int MenuX => _resourceManager?.CurrentTheme?.GetInt("Title.MenuX", 506) ?? 506;
        private int MenuY => _resourceManager?.CurrentTheme?.GetInt("Title.MenuY", 513) ?? 513;

        // Input handling
        private KeyboardState _previousKeyboardState;
        private KeyboardState _currentKeyboardState;
        private MouseState _previousMouseState;
        private MouseState _currentMouseState;
        private int _hoveredMenuIndex = -1;

        // Where the pointer lay when the stage opened; null once it has moved or clicked. Until
        // then it chooses nothing, so a drummer finds the focus on GAME START.
        private Point? _restingMousePosition;

        // Animation timers
        private double _cursorFlashTimer = 0;
        private double _menuMoveTimer = 0;
        private bool _isMovingUp = false;
        private bool _isMovingDown = false;

        // Crash-report inbox notification. Stage-owned state (component); the inbox/runtime it
        // references is process-owned, so only this field reference is dropped on deactivation/
        // disposal. Created on activate after resources are available.
        private CrashReportNotification? _crashReportNotification;

        // Windows auto-update notification (same ownership convention as the crash notification:
        // the update service is process-owned, only the component state is stage-owned).
        private GameUpdateNotification? _updateNotification;

        // Guards the terminal InstallerCommitted exit observation below so the game requests exit
        // exactly once even if OnUpdate keeps running. Deliberately NOT reset on deactivation:
        // the committed-installer state is terminal for the process.
        private bool _installerExitRequested;

        // Quitting asks first, so a quick double Esc out of Config (or a stray cymbal on EXIT)
        // cannot close the game. Pads may answer: CANCEL has focus, so quitting takes a move
        // and a second hit.
        private readonly ConfirmPrompt _quitPrompt = new(
            "QUIT DTXMANIACX?",
            "Close the game and return to the desktop.",
            "QUIT",
            acceptPads: true);
        private IFont? _promptTitleFont;
        private IFont? _promptBodyFont;
        private IFont? _promptButtonFont;
        private SkinPalette _palette = SkinPalette.Default;

        #endregion

        #region Properties

        public override StageType Type => StageType.Title;

        #endregion

        #region Constructor

        public TitleStage(IStageGame game) : base(game)
        {
        }

        protected virtual SpriteBatch CreateTitleSpriteBatch(
            GraphicsDevice graphicsDevice)
        {
            return new SpriteBatch(graphicsDevice);
        }

        protected virtual MouseState ReadMouse() => Mouse.GetState();

        #endregion

        #region BaseStage Implementation

        // BaseStage loads the backdrop before OnActivate sets _resourceManager.
        protected override string? GetBackgroundTexturePath() =>
            _game.ResourceManager.CurrentTheme.UsesArcadeArtwork()
                ? TexturePath.ArcadeTitle : base.GetBackgroundTexturePath();

        protected override string? GetBackgroundTextureFallbackPath() =>
            base.GetBackgroundTexturePath();

        protected override void OnActivate()
        {

            // Initialize graphics resources
            var graphicsDevice = _game.GraphicsDevice;
            _spriteBatch = CreateTitleSpriteBatch(graphicsDevice);

            // Initialize ResourceManager using factory
            _resourceManager = _game.ResourceManager;

            // HPA-796: acquire the cached white pixel once per activation; no private 1×1 texture
            _whitePixelResource = _resourceManager.CreateTextureFromColor(Color.White);
            _whitePixel = _whitePixelResource?.Texture;

            _neonView = TitleNeonLayout.UsesNeonLayout(_resourceManager.CurrentTheme ?? SkinTheme.Empty)
                ? NeonTitleView.TryCreate(
                    _resourceManager, $"v{ApplicationVersion.DisplayWithPrerelease}", Logger)
                : null;

            // Load menu texture (DTXManiaNX uses 2_menu.png)
            if (_neonView == null)
                LoadMenuTexture();

            // Load the font used for the version info line
            LoadVersionFont();
            LoadPromptFonts();
            _palette = SkinPalette.Resolve(_resourceManager?.CurrentTheme);
            _quitPrompt.Close();

            // Load sound effects
            LoadSoundEffects();

            // Initialize state
            _elapsedTime = 0;
            _titlePhase = TitlePhase.FadeIn;
            _currentMenuIndex = 0;

            // Initialize input state
            _previousKeyboardState = Keyboard.GetState();
            _currentKeyboardState = Keyboard.GetState();
            var mouse = ReadMouse();
            _previousMouseState = mouse;
            _currentMouseState = mouse;
            _restingMousePosition = mouse.Position;

            // Create the crash-report notification after title resources are available. The inbox
            // itself is process-owned (forwarded by the game); the component holds only a snapshot
            // and stage-owned UI state.
            _crashReportNotification = new CrashReportNotification(_game.CrashReportInbox);

            _updateNotification = new GameUpdateNotification(_game.GameUpdateService);

        }

        protected override void OnFirstUpdate(double deltaTime)
        {
            _titlePhase = TitlePhase.Normal; // Go directly to normal menu
            _cursorFlashTimer = 0;
        }

        protected override void OnUpdate(double deltaTime)
        {
            // Terminal update state is observed OUTSIDE the Normal-phase input gate below: the exit
            // must fire even during FadeIn or while the crash panel owns input, and exactly once.
            // Deliberately not inside GameUpdateNotification.HandleInput.
            // The exit signal is InstallerCommitted — the observed bootstrapper exit 0 — NEVER
            // InstallerLaunched: a started process may still be parked on an unanswered internal
            // UAC prompt, so exiting on launch would kill the game even when elevation is then
            // cancelled. While the handoff is undecided Inno's /CLOSEAPPLICATIONS owns closing
            // the game once an install actually proceeds.
            if (!_installerExitRequested &&
                _game.GameUpdateService.GetSnapshot().State == GameUpdateState.InstallerCommitted)
            {
                _installerExitRequested = true;
                _game.RequestExit();
            }

            _elapsedTime += deltaTime;

            // Update input state
            _previousKeyboardState = _currentKeyboardState;
            _currentKeyboardState = Keyboard.GetState();
            _previousMouseState = _currentMouseState;
            _currentMouseState = ReadMouse();

            // Update animations
            UpdateAnimations(deltaTime);

            // Handle input
            if (_titlePhase == TitlePhase.Normal && _currentPhase == StagePhase.Normal)
            {
                // The quit confirmation is modal: it owns input until answered.
                if (_quitPrompt.IsOpen)
                {
                    HandleQuitPrompt();
                    return;
                }

                // The crash-report notification owns input for the frame when its panel is open or
                // it just opened (F8/banner click). This MUST run before the title's HandleInput(),
                // whose Back-action path calls RequestExit(): an open panel's Back/Escape must close
                // the panel and must never reach RequestExit() in the same frame.
                if (_crashReportNotification?.HandleInput(
                        _currentKeyboardState,
                        _previousKeyboardState,
                        _game.InputManager,
                        _game.MapMouseToVirtual(_currentMouseState.Position),
                        IsMouseButtonPressed(MouseButton.Left)) == true)
                {
                    return;
                }

                // The update notification sits between the crash panel (first priority) and the
                // title menu: when it consumes the frame (open panel, opening edge, or an in-flight
                // install operation) the title's Start/Config/exit input paths are skipped.
                if (_updateNotification?.HandleInput(
                        _currentKeyboardState,
                        _previousKeyboardState,
                        _game.InputManager,
                        _game.MapMouseToVirtual(_currentMouseState.Position),
                        IsMouseButtonPressed(MouseButton.Left)) == true)
                {
                    return;
                }

                HandleInput();
                // Back or EXIT may have just opened the quit prompt, which owns input from here.
                if (!_quitPrompt.IsOpen)
                    HandleMouseInput();
            }
        }

        [ExcludeFromCodeCoverage]
        protected override void OnDraw(double deltaTime)
        {
            var spriteBatch = _spriteBatch;
            if (spriteBatch == null)
                return;

            spriteBatch.Begin(samplerState: SamplerState.LinearClamp);

            // Draw background
            DrawStageBackground(spriteBatch);

            // Draw fallback if no background loaded
            if (!IsBackgroundReady && _whitePixel != null)
            {
                spriteBatch.Draw(_whitePixel,
                    new Rectangle(0, 0, GameConstants.Display.VirtualWidth, GameConstants.Display.VirtualHeight),
                    new Color(8, 8, 16));
            }

            if (_neonView != null)
            {
                // The view opens its own batches.
                spriteBatch.End();
                _neonView.Draw(spriteBatch, _currentMenuIndex);
                spriteBatch.Begin(samplerState: SamplerState.LinearClamp);
            }
            else
            {
                // Draw version information (DTXMania pattern)
                DrawVersionInfo(spriteBatch);

                // Draw menu
                DrawMenu(spriteBatch);
            }

            // Draw the update notification first so the crash-report notification (which stays
            // first priority) draws on top of it when both surface at once. Both reuse the title's
            // SpriteBatch/font/white-pixel; each component owns its own geometry.
            _updateNotification?.Draw(spriteBatch, _versionFont, _whitePixel);
            _crashReportNotification?.Draw(spriteBatch, _versionFont, _whitePixel);

            if (_whitePixel != null)
                _quitPrompt.Draw(spriteBatch, _whitePixel, _palette, _promptTitleFont, _promptBodyFont, _promptButtonFont);

            spriteBatch.End();
        }

        protected override void OnDeactivate()
        {

            // Reset stage state for potential reactivation
            _elapsedTime = 0;
            _titlePhase = TitlePhase.FadeIn;
            _currentMenuIndex = 0;

            // Reset input state
            _previousKeyboardState = default;
            _currentKeyboardState = default;
            _previousMouseState = default;
            _currentMouseState = default;
            _hoveredMenuIndex = -1;
            _quitPrompt.Close();
            ReleasePromptFonts();
            _neonView?.Release();
            _neonView = null;
            _menuTexture?.RemoveReference();
            _menuTexture = null;

            // Drop only the stage-owned notification references; the inbox/update service they
            // forward are process-owned and must survive title deactivation.
            _crashReportNotification = null;
            _updateNotification = null;

            // HPA-796: release the cached white pixel acquired on activation so a
            // Title → Config → Title round trip cannot overwrite an outstanding
            // reference. Dispose's null-safe release still guards disposal without
            // deactivation.
            _whitePixelResource?.RemoveReference();
            _whitePixelResource = null;
            _whitePixel = null;
        }

        protected override void OnTransitionInStarted(IStageTransition transition)
        {

            // Handle special transition from startup
            if (transition is StartupToTitleTransition)
            {
                _titlePhase = TitlePhase.FadeInFromStartup;
            }
            else
            {
                _titlePhase = TitlePhase.FadeIn;
            }
        }

        protected override void OnTransitionCompleted()
        {
            _titlePhase = TitlePhase.Normal;

            // One-shot update check fires exactly when the title becomes interactive (NOT in
            // OnFirstUpdate, which runs during FadeIn inside the instrumented first-update window).
            // The service owns process idempotence; CheckOnce never throws synchronously.
            _ = _game.GameUpdateService.CheckOnce();
        }

        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {

                // Cleanup MonoGame resources - using reference counting for managed textures
                _neonView?.Release();
                _neonView = null;
                _menuTexture?.RemoveReference();
                _versionFont?.RemoveReference();
                ReleasePromptFonts();
                _whitePixelResource?.RemoveReference();
                _spriteBatch?.Dispose();
                // NOTE: _resourceManager is the shared game-level instance
                // (_game.ResourceManager assigned in InitializeResources), not a
                // stage-owned one. Other stages reuse it after TitleStage
                // deactivates, so disposing it here would leave every subsequent
                // stage touching a disposed Object. Drop only the local
                // reference; the game owns the lifetime.
                _cursorMoveSound?.Dispose();
                _selectSound?.Dispose();
                _gameStartSound?.Dispose();

                _menuTexture = null;
                _versionFont = null;
                _whitePixel = null;
                _whitePixelResource = null;
                _spriteBatch = null;
                _resourceManager = null;
                _cursorMoveSound = null;
                _selectSound = null;
                _gameStartSound = null;

                // Drop only the stage-owned notification references; the inbox/update service
                // they forward are process-owned and must outlive this stage instance.
                _crashReportNotification = null;
                _updateNotification = null;
            }

            base.Dispose(disposing);
        }

        #region Private Methods - Resource Loading

        private void LoadBackgroundTexture()
        {
            try
            {
                // Use ResourceManager to load background texture with proper skin path resolution
                // Background loading is now handled by BaseStage
            }
            catch (Exception)
            {
                // ResourceManager will handle fallback automatically, so _backgroundTexture should still be valid
            }
        }

        private void LoadMenuTexture()
        {
            try
            {
                // Use ResourceManager to load menu texture with proper skin path resolution
                // A null manager (disposed stage) leaves the texture unset, same as the catch.
                _menuTexture =
                    _resourceManager?.LoadOptionalTexture(TexturePath.TitleMenu);
            }
            catch (Exception)
            {
                // Menu texture is optional - we'll draw text-based menu as fallback
            }
        }

        private void LoadVersionFont()
        {
            try
            {
                _versionFont?.RemoveReference();
                _versionFont = null;
                _versionFont =
                    _resourceManager?.LoadFont("NotoSerifJP", 14);
            }
            catch (Exception)
            {
                // Font is optional - version info simply isn't drawn without it
            }
        }

        private void LoadPromptFonts()
        {
            ReleasePromptFonts();
            _promptTitleFont = TryLoadFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.TitleFontSize);
            _promptBodyFont = TryLoadFont(ConfirmPrompt.BodyFontFamily, ConfirmPrompt.BodyFontSize);
            _promptButtonFont = TryLoadFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.ButtonFontSize);
        }

        private IFont? TryLoadFont(string family, int size)
        {
            try
            {
                return _resourceManager?.LoadFont(family, size);
            }
            catch (Exception)
            {
                // Optional: the prompt still works with its text missing.
                return null;
            }
        }

        private void ReleasePromptFonts()
        {
            _promptTitleFont?.RemoveReference();
            _promptBodyFont?.RemoveReference();
            _promptButtonFont?.RemoveReference();
            _promptTitleFont = null;
            _promptBodyFont = null;
            _promptButtonFont = null;
        }

        private void LoadSoundEffects()
        {
            try
            {
                // Load DTXMania-style sound effects (OGG format)
                _cursorMoveSound =
                    _resourceManager?.LoadSound(SoundPath.CursorMove);
            }
            catch (Exception)
            {
            }

            try
            {
                _selectSound =
                    _resourceManager?.LoadSound(SoundPath.Decide);
            }
            catch (Exception)
            {
            }

            try
            {
                // Load game start sound (note: file name has space)
                _gameStartSound =
                    _resourceManager?.LoadSound(SoundPath.GameStart);
            }
            catch (Exception)
            {
                try
                {
                    // Fallback to decide sound if Game start.ogg doesn't exist
                    _gameStartSound =
                        _resourceManager?.LoadSound(SoundPath.Decide);
                }
                catch (Exception)
                {
                }
            }
        }



        #endregion

        #region Private Methods - Animation and Input



        #endregion

        #region Private Methods - Update Logic

        private void UpdateAnimations(double deltaTime)
        {
            // Update cursor flash animation
            _cursorFlashTimer += deltaTime;
            if (_cursorFlashTimer > 0.7) // 700ms cycle like original
            {
                _cursorFlashTimer = 0;
            }

            // Update menu movement animations
            if (_isMovingUp || _isMovingDown)
            {
                _menuMoveTimer += deltaTime;
                if (_menuMoveTimer > 0.1) // 100ms animation like original
                {
                    _menuMoveTimer = 0;
                    _isMovingUp = false;
                    _isMovingDown = false;
                }
            }
        }

        private void HandleInput()
        {
            // Back (Esc) asks before quitting. No pad reaches it: LC is ignored on Title. Like
            // EXIT it waits out the transition debounce, so a double Esc out of Config or song
            // select doesn't flash the prompt.
            if (_game.InputManager?.IsBackActionTriggered() == true)
            {
                if (_game.CanPerformStageTransition())
                {
                    PlayCursorMoveSound();
                    OpenQuitPrompt();
                }
                return;
            }

            // Handle menu navigation
            if (_game.InputManager?.IsCommandPressed(InputCommandType.MoveUp) == true)
            {
                MoveCursorUp();
            }
            else if (_game.InputManager?.IsCommandPressed(InputCommandType.MoveDown) == true)
            {
                MoveCursorDown();
            }

            // Handle menu selection
            if (IsMenuSelectTriggered(_game.InputManager))
            {
                SelectCurrentMenuItem();
            }
        }

        internal static bool IsMenuSelectTriggered(IInputManager? inputManager)
        {
            return inputManager?.IsCommandPressed(InputCommandType.Activate) == true;
        }

        private void MoveCursorUp()
        {
            var previousIndex = _currentMenuIndex;

            if (_currentMenuIndex > 0)
            {
                _currentMenuIndex--;
            }
            else
            {
                // Menu wrapping: go to last item
                _currentMenuIndex = _menuItems.Length - 1;
            }

            if (_currentMenuIndex != previousIndex)
            {
                _isMovingUp = true;
                _menuMoveTimer = 0;
                PlayCursorMoveSound();
            }
        }

        private void MoveCursorDown()
        {
            var previousIndex = _currentMenuIndex;

            if (_currentMenuIndex < _menuItems.Length - 1)
            {
                _currentMenuIndex++;
            }
            else
            {
                // Menu wrapping: go to first item
                _currentMenuIndex = 0;
            }

            if (_currentMenuIndex != previousIndex)
            {
                _isMovingDown = true;
                _menuMoveTimer = 0;
                PlayCursorMoveSound();
            }
        }

        private void SelectCurrentMenuItem()
        {
            if (_currentMenuIndex < 0 || _currentMenuIndex >= _menuItems.Length)
                return;


            // Check global debounce for all menu selections
            if (!_game.CanPerformStageTransition())
                return;

            switch (_currentMenuIndex)
            {
                case 0: // GAME START
                    _game.MarkStageTransition();
                    PlayGameStartSound();
                    // Use DTXMania-style fade transition for game start
                    ChangeStage(StageType.SongSelect, new DTXManiaFadeTransition(0.7));
                    break;

                case 1: // CONFIG
                    _game.MarkStageTransition();
                    PlaySelectSound();
                    // Use crossfade transition for config
                    ChangeStage(StageType.Config, new CrossfadeTransition(0.5));
                    break;

                case 2: // EXIT
                    PlaySelectSound();
                    OpenQuitPrompt();
                    break;
            }
        }

        private void OpenQuitPrompt() => _quitPrompt.Open();

        private void HandleQuitPrompt()
        {
            var result = _quitPrompt.Update(
                _game.InputManager,
                _game.MapMouseToVirtual(_currentMouseState.Position),
                IsMouseButtonPressed(MouseButton.Left));
            if (result == ConfirmPromptResult.Confirmed)
            {
                _game.MarkStageTransition();
                _game.RequestExit();
            }
            else if (result == ConfirmPromptResult.Cancelled)
            {
                PlayCursorMoveSound();
            }
        }

        /// <summary>The area of a menu entry that reacts to the mouse, on the layout in use.</summary>
        private Rectangle MenuItemBounds(int index) => _neonView != null
            ? TitleNeonLayout.Menu.HitBounds(index)
            : new Rectangle(MenuX, MenuY + (index * MenuItemHeight), MenuItemWidth, MenuItemHeight);

        private void HandleMouseInput()
        {
            if (_currentMouseState.Position == _restingMousePosition && !IsMouseButtonPressed(MouseButton.Left))
                return;
            _restingMousePosition = null;

            // Menu rects are authored in the fixed 1280x720 virtual canvas and letterboxed to
            // the window, so map the raw window mouse position back into virtual space before
            // hit-testing. A point on the black bars maps to null = no menu item hovered.
            var mousePos = _game.MapMouseToVirtual(_currentMouseState.Position);
            var previousHoveredIndex = _hoveredMenuIndex;
            _hoveredMenuIndex = -1;

            if (mousePos is { } vm)
            {
                // Check if mouse is over any menu item
                for (int i = 0; i < _menuItems.Length; i++)
                {
                    if (MenuItemBounds(i).Contains(vm))
                    {
                        _hoveredMenuIndex = i;

                        // If hover changed, update cursor position and play sound
                        if (_hoveredMenuIndex != previousHoveredIndex && _hoveredMenuIndex != _currentMenuIndex)
                        {
                            _currentMenuIndex = _hoveredMenuIndex;
                            PlayCursorMoveSound();
                        }
                        break;
                    }
                }
            }

            // Handle mouse clicks
            if (IsMouseButtonPressed(MouseButton.Left) && _hoveredMenuIndex >= 0)
            {
                _currentMenuIndex = _hoveredMenuIndex;
                SelectCurrentMenuItem();
            }
        }

        private bool IsMouseButtonPressed(MouseButton button)
        {
            return button switch
            {
                MouseButton.Left => _currentMouseState.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed &&
                                   _previousMouseState.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Released,
                MouseButton.Right => _currentMouseState.RightButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed &&
                                    _previousMouseState.RightButton == Microsoft.Xna.Framework.Input.ButtonState.Released,
                MouseButton.Middle => _currentMouseState.MiddleButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed &&
                                     _previousMouseState.MiddleButton == Microsoft.Xna.Framework.Input.ButtonState.Released,
                _ => false
            };
        }

        private void PlayCursorMoveSound()
        {
            try
            {
                _cursorMoveSound?.Play(0.7f); // Play at 70% volume
            }
            catch (Exception)
            {
            }
        }

        private void PlaySelectSound()
        {
            try
            {
                _selectSound?.Play(0.8f); // Play at 80% volume
            }
            catch (Exception)
            {
            }
        }

        private void PlayGameStartSound()
        {
            try
            {
                _gameStartSound?.Play(0.9f); // Play at 90% volume
            }
            catch (Exception)
            {
            }
        }

        #endregion

        #region Private Methods - Drawing

        // Background drawing is now handled by BaseStage

        [ExcludeFromCodeCoverage]
        private void DrawVersionInfo(SpriteBatch spriteBatch)
        {
            // Draw version info in top-left corner (DTXMania pattern)
            string versionText = $"DTXManiaCX v{ApplicationVersion.DisplayWithPrerelease} - MonoGame Edition";

            // Optional: skipped entirely when the font isn't available. OnDraw passes the
            // checked sprite batch; a null font short-circuits before the argument is used.
            _versionFont?.DrawString(spriteBatch, versionText, new Vector2(4, 4), Color.White);
        }

        private void DrawMenu(SpriteBatch spriteBatch)
        {
            // Use texture-based menu rendering if available, otherwise fallback to rectangles
            if (_menuTexture != null)
            {
                DrawMenuWithTexture(spriteBatch);
            }
            else if (_whitePixel != null)
            {
                DrawMenuWithRectangles(spriteBatch);
            }
        }

        private void DrawMenuWithTexture(SpriteBatch spriteBatch)
        {
            if (_menuTexture == null)
                return;

            // Calculate menu position with animation offset
            int baseY = MenuY;
            int animationOffset = 0;

            if (_isMovingUp && _menuMoveTimer < 0.1)
            {
                float progress = (float)(_menuMoveTimer / 0.1);
                animationOffset = (int)(MenuItemHeight * 0.5 * (Math.Cos(Math.PI * progress) + 1.0));
            }
            else if (_isMovingDown && _menuMoveTimer < 0.1)
            {
                float progress = (float)(_menuMoveTimer / 0.1);
                animationOffset = -(int)(MenuItemHeight * 0.5 * (Math.Cos(Math.PI * progress) + 1.0));
            }

            // Draw menu items from texture (following DTXMania pattern)
            // Menu texture layout: GAME START (row 0), OPTION (row 1, skipped), CONFIG (row 2), EXIT (row 3)
            DrawMenuItemFromTexture(spriteBatch, 0, MenuX, baseY + animationOffset, 0); // GAME START
            DrawMenuItemFromTexture(spriteBatch, 1, MenuX, baseY + MenuItemHeight + animationOffset, 2); // CONFIG (skip OPTION row)
            DrawMenuItemFromTexture(spriteBatch, 2, MenuX, baseY + (2 * MenuItemHeight) + animationOffset, 3); // EXIT

            // Draw cursor with DTXMania-style effects
            DrawMenuCursor(spriteBatch, baseY, animationOffset);
        }

        [ExcludeFromCodeCoverage]
        private void DrawMenuItemFromTexture(SpriteBatch spriteBatch, int menuIndex, int x, int y, int textureRow)
        {
            if (_menuTexture == null)
                return;

            // Create source rectangle for the menu item from texture
            var sourceRect = new Rectangle(0, textureRow * MenuItemHeight, MenuItemWidth, MenuItemHeight);
            var destRect = new Rectangle(x, y, MenuItemWidth, MenuItemHeight);

            // Draw the menu item
            spriteBatch.Draw(_menuTexture.Texture, destRect, sourceRect, Color.White);
        }

        private void DrawMenuCursor(SpriteBatch spriteBatch, int baseY, int animationOffset)
        {
            if (_currentMenuIndex < 0 || _currentMenuIndex >= _menuItems.Length || _menuTexture == null)
                return;

            int cursorY = baseY + (_currentMenuIndex * MenuItemHeight) + animationOffset;

            // DTXMania cursor effect: scaling and transparency animation
            float flashProgress = (float)(_cursorFlashTimer / 0.7); // 0.7 second cycle
            float scaleMagnification = 1.0f + (flashProgress * 0.5f); // Scale up to 1.5x
            int transparency = (int)(255.0f * (1.0f - flashProgress)); // Fade out during flash

            // Calculate scaled position to center the scaled cursor
            int scaledWidth = (int)(MenuItemWidth * scaleMagnification);
            int scaledHeight = (int)(MenuItemHeight * scaleMagnification);
            int scaledX = MenuX + (int)((MenuItemWidth * (1.0f - scaleMagnification)) / 2.0f);
            int scaledY = cursorY + (int)((MenuItemHeight * (1.0f - scaleMagnification)) / 2.0f);

            // Draw cursor background (row 4 in texture) with scaling effect
            var cursorSourceRect = new Rectangle(0, 4 * MenuItemHeight, MenuItemWidth, MenuItemHeight);
            var cursorDestRect = new Rectangle(scaledX, scaledY, scaledWidth, scaledHeight);
            var cursorColor = Color.White * (transparency / 255.0f);

            spriteBatch.Draw(_menuTexture.Texture, cursorDestRect, cursorSourceRect, cursorColor);

            // Draw normal cursor (row 5 in texture) without scaling
            var normalCursorSourceRect = new Rectangle(0, 5 * MenuItemHeight, MenuItemWidth, MenuItemHeight);
            var normalCursorDestRect = new Rectangle(MenuX, cursorY, MenuItemWidth, MenuItemHeight);

            spriteBatch.Draw(_menuTexture.Texture, normalCursorDestRect, normalCursorSourceRect, Color.White);
        }

        private void DrawMenuWithRectangles(SpriteBatch spriteBatch)
        {
            // Fallback rectangle-based rendering (existing implementation)
            if (_whitePixel == null)
                return;

            // Calculate menu position with animation offset
            int baseY = MenuY;
            int animationOffset = 0;

            if (_isMovingUp && _menuMoveTimer < 0.1)
            {
                float progress = (float)(_menuMoveTimer / 0.1);
                animationOffset = (int)(MenuItemHeight * 0.5 * (Math.Cos(Math.PI * progress) + 1.0));
            }
            else if (_isMovingDown && _menuMoveTimer < 0.1)
            {
                float progress = (float)(_menuMoveTimer / 0.1);
                animationOffset = -(int)(MenuItemHeight * 0.5 * (Math.Cos(Math.PI * progress) + 1.0));
            }

            // Draw menu items
            for (int i = 0; i < _menuItems.Length; i++)
            {
                int y = baseY + (i * MenuItemHeight) + animationOffset;
                Color itemColor = (i == _currentMenuIndex) ? Color.Yellow : Color.Gray;

                // Draw menu item background
                DrawTextRect(spriteBatch, MenuX, y, MenuItemWidth, MenuItemHeight, itemColor * 0.3f);

                // Draw menu item text representation
                DrawTextRect(spriteBatch, MenuX + 10, y + 8, _menuItems[i].Length * 8, 16, itemColor);
            }

            // Draw cursor with flash animation
            if (_currentMenuIndex >= 0 && _currentMenuIndex < _menuItems.Length)
            {
                int cursorY = baseY + (_currentMenuIndex * MenuItemHeight) + animationOffset;

                // Flash effect based on timer
                float flashIntensity = (float)(0.5 + 0.5 * Math.Sin(_cursorFlashTimer * Math.PI * 2 / 0.7));
                Color cursorColor = Color.White * flashIntensity;

                // Draw cursor border
                DrawTextRect(spriteBatch, MenuX - 2, cursorY - 2, MenuItemWidth + 4, MenuItemHeight + 4, cursorColor);
            }
        }



        [ExcludeFromCodeCoverage]
        private void DrawTextRect(SpriteBatch spriteBatch, int x, int y, int width, int height, Color color)
        {
            if (_whitePixel != null)
            {
                spriteBatch.Draw(_whitePixel, new Rectangle(x, y, width, height), color);
            }
        }

        #endregion

        #region Enums

        private enum TitlePhase
        {
            FadeIn,
            Normal,
            FadeOut,
            FadeInFromStartup
        }

        private enum MouseButton
        {
            Left,
            Right,
            Middle
        }

        #endregion
    }
}
