using System;
using System.Collections.Generic;
using System.IO;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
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
        private readonly TestMidiInputDevice _midiDevice = new("test-midi", "Test MIDI");
        private readonly ScriptedKeyboardStateProvider _keyboard = new();
        private readonly BoundaryInjectingInputManager _inputManager;
        private bool _debounceOpen = true;
        private int _stageTransitionMarks;

        public SongTransitionStageLifecycleTests()
        {
            _inputManager = new BoundaryInjectingInputManager(
                InputManagerTestFactory.CreateIsolatedConfigManager(),
                new TestMidiDeviceBackend(_midiDevice),
                _keyboard.GetState);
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
            _keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(
                Microsoft.Xna.Framework.Input.Keys.Enter,
                Microsoft.Xna.Framework.Input.Keys.Escape));
            _inputManager.Update(0.016); // host-style tick: queues Activate + Back

            stageManager.ChangeStage(StageType.SongTransition);

            var transitionStage = Assert.IsType<SongTransitionStage>(stageManager.CurrentStage);
            Assert.Equal(StagePhase.Normal, stageManager.CurrentPhase);
            Assert.Empty(_inputManager.GetInputCommands());
            for (int i = 0; i < 3; i++)
                _inputManager.Update(0.1);
            Assert.Empty(_inputManager.GetInputCommands());
            Assert.Equal(0.0, Elapsed(transitionStage));

            // Non-zero elapsed before cancellation. The debounce stays closed
            // (as after a recent transition) so the auto-transition cannot fire
            // while the stage is being inspected mid-delay.
            _debounceOpen = false;
            stageManager.Update(1.5);
            Assert.Equal(1.5, Elapsed(transitionStage), 3);
            Assert.Same(transitionStage, stageManager.CurrentStage);
            Assert.Equal(0, _stageTransitionMarks);

            // Back cancels mid-delay. Escape is released physically so the
            // injected Back is accepted, while Enter remains physically held
            // through departure. The real StageManager deactivates SongTransition
            // and activates SongSelection synchronously (InstantTransition), so
            // SongSelect's own entry clear runs.
            _debounceOpen = true;
            _keyboard.SetState(new Microsoft.Xna.Framework.Input.KeyboardState(Microsoft.Xna.Framework.Input.Keys.Enter));
            _inputManager.Update(0.016);
            Assert.True(_inputManager.InjectButton("Key.Escape", isPressed: true));
            _inputManager.Update(0.016);
            stageManager.Update(0.016);

            Assert.Equal(StageType.SongSelect, stageManager.CurrentStage.Type);
            Assert.Equal(StagePhase.Normal, stageManager.CurrentPhase);
            Assert.Equal(1, _stageTransitionMarks);
            Assert.Equal(StagePhase.Inactive, transitionStage.CurrentPhase);
            Assert.Null(ReflectionHelpers.GetPrivateField<InputManager>(transitionStage, "_inputManager"));
            Assert.Equal(0, _midiDevice.DisposeCount);

            // The held Enter key's repeats stay suppressed across departure.
            for (int i = 0; i < 3; i++)
                _inputManager.Update(0.1);
            Assert.Empty(_inputManager.GetInputCommands());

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

        [GraphicsFact]
        public void HandoffInputAcceptedAfterBoundaryClear_SurvivesSongSelectActivation()
        {
            using var stageManager = new StageManager(_game.Object);

            stageManager.ChangeStage(StageType.SongTransition);
            var transitionStage = Assert.IsType<SongTransitionStage>(stageManager.CurrentStage);

            // Queue an injected Back; the keyboard sample stays empty so the
            // injected press is not suppressed as a physical hold.
            Assert.True(_inputManager.InjectButton("Key.Escape", isPressed: true));
            _inputManager.Update(0.016);

            // Arm the ingress race: the boundary clear inside StageManager's
            // transition completion injects a fresh Escape right after draining —
            // the same window async API/MIDI input can land in before the
            // destination stage's activation runs.
            _inputManager.ArmPostClearInjection("Key.Escape");

            stageManager.Update(0.016);

            Assert.Equal(StageType.SongSelect, stageManager.CurrentStage.Type);
            Assert.Equal(1, _stageTransitionMarks);
            Assert.Equal(StagePhase.Inactive, transitionStage.CurrentPhase);

            // The post-boundary Escape survived SongSelect's skipped entry
            // clear and becomes a queued Back command on the next input tick.
            _inputManager.Update(0.016);
            Assert.Contains(
                _inputManager.GetInputCommands(),
                command => command.Type == InputCommandType.Back);
        }

        [GraphicsFact]
        public void HandoffInputAcceptedBeforeBoundaryClear_IsDiscarded()
        {
            using var stageManager = new StageManager(_game.Object);

            stageManager.ChangeStage(StageType.SongTransition);
            Assert.IsType<SongTransitionStage>(stageManager.CurrentStage);

            Assert.True(_inputManager.InjectButton("Key.Escape", isPressed: true));
            _inputManager.Update(0.016);

            // Arm the pre-boundary race: the outgoing stage's departure
            // repeat-suppression injects an Activate right before StageManager's
            // boundary clear — input accepted before the boundary must be
            // discarded, never reach SongSelect.
            _inputManager.ArmPreBoundaryInjection("Key.Enter");

            stageManager.Update(0.016);

            Assert.Equal(StageType.SongSelect, stageManager.CurrentStage.Type);
            Assert.Equal(1, _stageTransitionMarks);

            _inputManager.Update(0.016);
            Assert.Empty(_inputManager.GetInputCommands());
        }

        [GraphicsFact]
        public void OrdinarySongSelectEntry_StillClearsPendingInput()
        {
            using var stageManager = new StageManager(_game.Object);

            stageManager.ChangeStage(StageType.SongSelect);
            Assert.IsType<SongSelectionStage>(stageManager.CurrentStage);

            // Queue a command, then re-enter through the ordinary (non-handoff)
            // route: the entry clear must still drain it.
            Assert.True(_inputManager.InjectButton("Key.PageUp", isPressed: true));
            _inputManager.Update(0.016);
            Assert.True(_inputManager.IsCommandPressed(InputCommandType.IncreaseScrollSpeed));

            stageManager.ChangeStage(StageType.SongSelect);

            Assert.Empty(_inputManager.GetInputCommands());
            Assert.False(_inputManager.IsCommandPressed(InputCommandType.IncreaseScrollSpeed));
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

        private static double Elapsed(SongTransitionStage stage)
        {
            return ReflectionHelpers.GetPrivateField<double>(stage, "_elapsedTime");
        }

        /// <summary>
        /// Real <see cref="InputManager"/> that can inject a button press at an
        /// exact point inside the stage-transition completion window, simulating
        /// asynchronous API/MIDI ingress:
        /// <see cref="ArmPostClearInjection"/> lands input right after a
        /// <see cref="InputManager.ClearPendingCommands"/> drain (post-boundary),
        /// <see cref="ArmPreBoundaryInjection"/> lands it during the outgoing
        /// stage's <see cref="InputManager.ResetKeyRepeatStates"/> departure
        /// suppression (pre-boundary). Each arm fires once.
        /// </summary>
        private sealed class BoundaryInjectingInputManager : InputManager
        {
            private string? _postClearInjectionId;
            private string? _preBoundaryInjectionId;

            public BoundaryInjectingInputManager(
                ConfigManager configManager,
                IMidiDeviceBackend midiDeviceBackend,
                Func<Microsoft.Xna.Framework.Input.KeyboardState> keyboardStateProvider)
                : base(configManager, midiDeviceBackend, keyboardStateProvider)
            {
            }

            public void ArmPostClearInjection(string buttonId)
            {
                _postClearInjectionId = buttonId;
            }

            public void ArmPreBoundaryInjection(string buttonId)
            {
                _preBoundaryInjectionId = buttonId;
            }

            public override void ClearPendingCommands()
            {
                base.ClearPendingCommands();
                if (_postClearInjectionId is { } postClearId)
                {
                    _postClearInjectionId = null;
                    InjectButton(postClearId, isPressed: true);
                }
            }

            public override void ResetKeyRepeatStates()
            {
                base.ResetKeyRepeatStates();
                if (_preBoundaryInjectionId is { } preBoundaryId)
                {
                    _preBoundaryInjectionId = null;
                    InjectButton(preBoundaryId, isPressed: true);
                }
            }
        }

    }
}
