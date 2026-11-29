using System;
using System.Collections.Generic;
using System.IO;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage
{
    /// <summary>
    /// HPA-804: drives the real <see cref="StageManager"/> lifecycle for
    /// <see cref="SongTransitionStage"/> — activation boundary, mid-delay Back
    /// cancellation into a real <see cref="SongSelectionStage"/> activation
    /// (whose own entry clear runs), and cached-stage re-entry restarting the
    /// automatic delay. Stage Activate creates a SpriteBatch and fonts, so
    /// every test is a <see cref="GraphicsFact"/>: Skipped unless
    /// DTXMANIACX_ENABLE_GRAPHICS_TESTS=1.
    /// </summary>
    [Collection("GraphicsTests")]
    public class SongTransitionStageLifecycleTests : IDisposable
    {
        private readonly TestGraphicsDeviceService _graphicsService = new();
        private readonly Mock<IStageGame> _game = new();
        private readonly Mock<IConfigManager> _configManager = new();
        private readonly Mock<IResourceManager> _resourceManager = new();
        private readonly Mock<IGraphicsManager> _graphicsManager = new();
        private readonly RenderTargetManager? _renderTargetManager;
        private readonly Texture2D? _fontTexture;
        private readonly SpriteFont? _spriteFont;
        private readonly SongLibrary _songLibrary;
        private readonly LifecycleInputManagerCompat _inputManager = new();
        private bool _debounceOpen = true;
        private int _stageTransitionMarks;

        public SongTransitionStageLifecycleTests()
        {
            _songLibrary = new SongLibrary(new SongDatabase(Path.Combine(
                Path.GetTempPath(), "DTXManiaCX_Tests", "SongTransitionStageLifecycleTests",
                    $"{Guid.NewGuid():N}.db")));
            try
            {
                _configManager.Setup(c => c.Config).Returns(new ConfigData());
                _game.Setup(g => g.ConfigManager).Returns(_configManager.Object);
                _game.Setup(g => g.ResourceManager).Returns(_resourceManager.Object);
                _game.Setup(g => g.InputManager).Returns(_inputManager);
                _game.Setup(g => g.SongLibrary).Returns(_songLibrary);
                _game.Setup(g => g.LoggerFactory).Returns(NullLoggerFactory.Instance);
                _game.Setup(g => g.GraphicsDevice).Returns(() => _graphicsService.RequiredDevice);
                _game.Setup(g => g.GraphicsManager).Returns(_graphicsManager.Object);
                _game.Setup(g => g.CanPerformStageTransition()).Returns(() => _debounceOpen);
                _game.Setup(g => g.MarkStageTransition())
                    .Callback(() =>
                    {
                        _stageTransitionMarks++;
                        _debounceOpen = false;
                    });

                // Device-required fixtures mirror SongSelectionStageTests: a real
                // render-target manager and real texture/font objects so activation
                // runs the production host path instead of null fallbacks.
                if (_graphicsService.GraphicsDevice is { } device)
                {
                    _renderTargetManager = new RenderTargetManager(device);
                    _graphicsManager.Setup(g => g.GraphicsDevice).Returns(device);
                    _graphicsManager.Setup(g => g.RenderTargetManager).Returns(_renderTargetManager);
                    _graphicsManager.Setup(g => g.IsDeviceAvailable).Returns(true);

                    _spriteFont = TestFontFactory.Create(device, out var fontTexture);
                    _fontTexture = fontTexture;
                    ConfigureResourceManager();
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            _renderTargetManager?.Dispose();
            _fontTexture?.Dispose();
            _songLibrary.Dispose();
            _graphicsService.Dispose();
            _inputManager.Dispose();
        }

        [GraphicsFact]
        public void StageManager_DrivesActivateCancelAndReentryThroughRealDestinationStages()
        {
            using var stageManager = new StageManager(_game.Object);

            // Stale previous-stage input and held transition keys must not reach
            // the loading-delay logic: activation clears the queue and suppresses
            // held-key repeats on the shared manager.
            _inputManager.ModularInputManager.InjectButton("Key.Enter", isPressed: true);
            _inputManager.ModularInputManager.InjectButton("Key.Escape", isPressed: true);
            _inputManager.Update(0.016); // host-style tick: queues Activate + Back
            SeedHeldKeys(_inputManager, Microsoft.Xna.Framework.Input.Keys.Enter, Microsoft.Xna.Framework.Input.Keys.Escape);

            stageManager.ChangeStage(StageType.SongTransition);

            var transitionStage = Assert.IsType<SongTransitionStage>(stageManager.CurrentStage);
            Assert.Equal(StagePhase.Normal, stageManager.CurrentPhase);
            Assert.Empty(CommandQueue(_inputManager));
            Assert.True(_inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Enter)!.Suppressed);
            Assert.True(_inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Escape)!.Suppressed);
            Assert.Equal(0.0, Elapsed(transitionStage));

            // Non-zero elapsed before cancellation. The debounce stays closed
            // (as after a recent transition) so the auto-transition cannot fire
            // while the stage is being inspected mid-delay.
            _debounceOpen = false;
            stageManager.Update(1.5);
            Assert.Equal(1.5, Elapsed(transitionStage), 3);
            Assert.Same(transitionStage, stageManager.CurrentStage);
            Assert.Equal(0, _stageTransitionMarks);

            // Back cancels mid-delay. The real StageManager deactivates
            // SongTransition and activates SongSelection synchronously
            // (InstantTransition), so SongSelect's own entry clear runs.
            _debounceOpen = true;
            _inputManager.QueueCommand(InputCommandType.Back);
            stageManager.Update(0.016);

            Assert.Equal(StageType.SongSelect, stageManager.CurrentStage.Type);
            Assert.Equal(StagePhase.Normal, stageManager.CurrentPhase);
            Assert.Equal(1, _stageTransitionMarks);
            Assert.Equal(StagePhase.Inactive, transitionStage.CurrentPhase);
            Assert.Null(ReflectionHelpers.GetPrivateField<InputManager>(transitionStage, "_inputManager"));
            Assert.False(_inputManager.WasDisposed);
            // The held Enter key's repeats stay suppressed across departure.
            Assert.True(_inputManager.TryGetKeyRepeatState(Microsoft.Xna.Framework.Input.Keys.Enter)!.Suppressed);

            // Re-entry: StageManager reuses the cached SongTransitionStage and
            // Activate resets the automatic delay to zero again.
            stageManager.ChangeStage(StageType.SongTransition);

            Assert.Same(transitionStage, stageManager.CurrentStage);
            Assert.Equal(StagePhase.Normal, stageManager.CurrentPhase);
            Assert.Equal(0.0, Elapsed(transitionStage));

            // The restarted delay must elapse again: with the debounce open,
            // AutoTransitionDelay - epsilon of updates must not transition even
            // though the pre-cancel stay already exceeded it once.
            _debounceOpen = true;
            stageManager.Update(SongTransitionUILayout.Timing.AutoTransitionDelay - 0.1);
            Assert.Same(transitionStage, stageManager.CurrentStage);
            Assert.Equal(1, _stageTransitionMarks);

            // Once the restarted delay elapses, auto-transition fires once and
            // the real StageManager activates Performance.
            stageManager.Update(0.2);
            Assert.Equal(2, _stageTransitionMarks);
            Assert.Equal(StageType.Performance, stageManager.CurrentStage.Type);
        }

        private void ConfigureResourceManager()
        {
            // ITexture.Texture is consumed by some components, so back the mock with the
            // real 1x1 white atlas the test font already samples.
            var mockTexture = new Mock<ITexture>();
            mockTexture.Setup(t => t.Texture).Returns(_fontTexture);
            mockTexture.Setup(t => t.Width).Returns(1);
            mockTexture.Setup(t => t.Height).Returns(1);

            var mockFont = new Mock<IFont>();
            mockFont.Setup(f => f.SpriteFont).Returns(_spriteFont);
            mockFont.Setup(f => f.Size).Returns(SongTransitionUILayout.SongTitle.FontSize);
            mockFont.Setup(f => f.LineSpacing).Returns(_spriteFont!.LineSpacing);
            mockFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            mockFont.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(text => _spriteFont.MeasureString(text));

            _resourceManager.Setup(rm => rm.LoadTexture(It.IsAny<string>())).Returns(mockTexture.Object);
            _resourceManager.Setup(rm => rm.LoadTexture(It.IsAny<string>(), It.IsAny<bool>())).Returns(mockTexture.Object);
            _resourceManager.Setup(rm => rm.CreateTextureFromColor(It.IsAny<Color>())).Returns(mockTexture.Object);
            _resourceManager.Setup(rm => rm.LoadFont(It.IsAny<string>(), It.IsAny<int>())).Returns(mockFont.Object);
            _resourceManager.Setup(rm => rm.LoadFont(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<FontStyle>())).Returns(mockFont.Object);
            _resourceManager.Setup(rm => rm.LoadSound(It.IsAny<string>())).Returns(new Mock<ISound>().Object);
            _resourceManager.Setup(rm => rm.CurrentTheme).Returns(SkinTheme.Empty);
        }

        private static void SeedHeldKeys(InputManagerCompat manager, params Microsoft.Xna.Framework.Input.Keys[] keys)
        {
            var held = new Microsoft.Xna.Framework.Input.KeyboardState(keys);
            ReflectionHelpers.SetPrivateField(manager, "_currentKeyboardState", held);
            ReflectionHelpers.SetPrivateField(manager, "_previousKeyboardState", held);
            foreach (var key in keys)
            {
                manager.SeedKeyRepeatState(key, new KeyRepeatState
                {
                    IsPressed = true,
                    InitialPressTime = 0.0,
                    LastRepeatTime = 0.0,
                    CurrentRepeatInterval = 0.2,
                });
            }
        }

        private static Queue<InputCommand> CommandQueue(InputManagerCompat manager)
        {
            return ReflectionHelpers.GetPrivateField<Queue<InputCommand>>(manager, "_inputCommandQueue")!;
        }

        private static double Elapsed(SongTransitionStage stage)
        {
            return ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime");
        }

        // Real shared-manager stand-in: exposes direct command enqueueing and
        // disposal tracking while exercising the production Compat paths.
        private sealed class LifecycleInputManagerCompat : InputManagerCompat
        {
            public bool WasDisposed { get; private set; }

            public LifecycleInputManagerCompat()
                : base(new ConfigManager(), new TestMidiDeviceBackend())
            {
            }

            public void QueueCommand(InputCommandType type)
            {
                EnqueueCommand(new InputCommand(type, 0.0));
            }

            protected override void Dispose(bool disposing)
            {
                WasDisposed = true;
                base.Dispose(disposing);
            }
        }
    }
}
