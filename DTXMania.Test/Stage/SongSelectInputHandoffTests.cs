using System;
using System.Collections.Generic;
using System.IO;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework.Input;
using Moq;

namespace DTXMania.Test.Stage
{
    /// <summary>
    /// HPA-804 review corrections: drives the REAL <see cref="StageManager"/>
    /// transition-completion path with a real <see cref="SongTransitionStage"/>
    /// (inserted as the current stage via reflection because its Activate needs a
    /// GPU) and a real <see cref="SongSelectionStage"/> subclass whose only
    /// overrides are the already-virtual graphics/render-target seams plus an
    /// Activate probe. Proves input accepted after the input tick but before the
    /// boundary is discarded, input injected inside the activation window
    /// survives to the next input tick, and the boundary clear runs while the
    /// outgoing stage is still the API-visible current stage — all without a
    /// GraphicsDevice.
    /// </summary>
    [Trait("Category", "Unit")]
    public class SongSelectInputHandoffTests : IDisposable
    {
        private const int StaleMidiNote = 60;
        private const int FreshMidiNote = 61;
        private const int StaleMidiLane = 9;   // Ride — no SongSelect pad action
        private const int FreshMidiLane = 0;   // Left Cymbal — no SongSelect pad action
        private const string StaleKeyButtonId = "Key.PageDown"; // DecreaseScrollSpeed
        private const string FreshKeyButtonId = "Key.PageUp";   // IncreaseScrollSpeed

        private readonly Mock<IStageGame> _game = new();
        private readonly Mock<IConfigManager> _configManager = new();
        private readonly Mock<IResourceManager> _resourceManager = new();
        private readonly SongLibrary _songLibrary;
        private readonly ScriptedKeyboardStateProvider _keyboard = new();
        private readonly TestMidiInputDevice _midiDevice = new("handoff-midi", "Handoff MIDI");
        private readonly BoundaryRecordingInputManager _inputManager;
        private readonly List<(int Lane, string ButtonId, bool Pressed)> _laneHits = new();
        private int _stageTransitionMarks;

        public SongSelectInputHandoffTests()
        {
            var databasePath = Path.Combine(
                Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectInputHandoffTests",
                $"{Guid.NewGuid():N}.db");
            TestTempArtifactTracker.RegisterFile(databasePath);
            _songLibrary = new SongLibrary(new SongDatabase(databasePath));
            var realInputManager = InputManagerTestFactory.CreateRealInputManager(
                InputManagerTestFactory.CreateIsolatedConfigManager(),
                new TestMidiDeviceBackend(_midiDevice),
                _keyboard.GetState);
            _inputManager = new BoundaryRecordingInputManager(realInputManager);
            _inputManager.OnLaneHit += (_, e) =>
                _laneHits.Add((e.Lane, e.Button.Id, e.Button.IsPressed));

            _configManager.Setup(c => c.Config).Returns(new ConfigData());
            _game.Setup(g => g.InputManager).Returns(_inputManager);
            _game.Setup(g => g.ConfigManager).Returns(_configManager.Object);
            _game.Setup(g => g.ResourceManager).Returns(_resourceManager.Object);
            _game.Setup(g => g.SongLibrary).Returns(_songLibrary);
            _game.Setup(g => g.LoggerFactory).Returns(NullLoggerFactory.Instance);
            _game.Setup(g => g.CanPerformStageTransition()).Returns(() => true);
            _game.Setup(g => g.MarkStageTransition())
                .Callback(() => _stageTransitionMarks++);
        }

        public void Dispose()
        {
            _songLibrary.Dispose();
            _inputManager.Dispose();
        }

        [Fact]
        public void HandoffTransition_ShouldDiscardStaleInputAndPreserveFreshInput()
        {
            using var stageManager = new StageManager(_game.Object);

            // Real SongTransitionStage as the current stage. Its Activate needs a
            // GPU, so the activation boundary is bypassed: phase, shared input
            // manager and StageManager are set directly — everything
            // StageManager.Update needs to run the real HandleInput and real
            // Deactivate path.
            var transitionStage = new SongTransitionStage(_game.Object);
            transitionStage.StageManager = stageManager;
            ReflectionHelpers.SetPrivateField(
                transitionStage, "_currentPhase", StagePhase.Normal);
            ReflectionHelpers.SetPrivateField(
                transitionStage, "_inputManager", _inputManager);
            var stages = GetStages(stageManager);
            stages[StageType.SongTransition] = transitionStage;
            ReflectionHelpers.SetPrivateField(stageManager, "_currentStage", transitionStage);
            _inputManager.CurrentStageProbe = () => stageManager.CurrentStage;

            // Real SongSelectionStage subclass: only the virtual graphics seams
            // are no-ops for headless execution; Activate and its input-entry
            // logic run unmodified except for the probe injection below.
            var songSelect = new ProbeSongSelectionStage(
                _game.Object, _inputManager, _midiDevice);
            ReflectionHelpers.SetPrivateField(
                songSelect, "_resourceManager", _resourceManager.Object);
            stages[StageType.SongSelect] = songSelect;

            // Distinct MIDI notes bound to lanes that carry no SongSelect pad
            // action, so a surviving lane hit is observable without side effects.
            _inputManager.KeyBindings.BindButton($"MIDI.{StaleMidiNote}", StaleMidiLane);
            _inputManager.KeyBindings.BindButton($"MIDI.{FreshMidiNote}", FreshMidiLane);

            // Input tick: the scripted Escape press queues the real Back command
            // that drives the departure inside the next StageManager.Update.
            _keyboard.SetState(new KeyboardState(Keys.Escape));
            _inputManager.Update(0.016);

            // After the input tick but before departure: stale API and MIDI
            // ingress lands in the pending injected state, ahead of the boundary.
            Assert.True(_inputManager.InjectButton(StaleKeyButtonId, isPressed: true));
            _midiDevice.EmitNote(StaleMidiNote, velocity: 127, isPressed: true);

            // Departure frame: real StageManager.Update runs the outgoing stage's
            // HandleInput, the accepted Back route, CompleteTransition's
            // Deactivate, the boundary clear, and the probe Activate — all
            // synchronously inside this one call.
            stageManager.Update(0.016);

            Assert.Equal(StageType.SongSelect, stageManager.CurrentStage?.Type);
            Assert.Same(songSelect, stageManager.CurrentStage);
            Assert.Equal(1, _stageTransitionMarks);
            Assert.Equal(StagePhase.Inactive, transitionStage.CurrentPhase);
            Assert.IsType<SongSelectInputHandoff>(songSelect.ObservedPayload);

            // Exactly one boundary clear ran, and it ran while the outgoing
            // stage was still the API-visible current stage — the destination
            // must not be observable before the input boundary.
            Assert.Equal(1, _inputManager.ClearCount);
            Assert.Same(transitionStage, _inputManager.StageAtClear);

            // Next real input tick in host order: the fresh API key and MIDI
            // note injected inside the activation window become a queued
            // command and a lane hit; the stale ingress was drained by the
            // boundary clear and produces nothing.
            _keyboard.SetState(new KeyboardState());
            _inputManager.Update(0.016);
            stageManager.Update(0.016);

            // Fresh key command executed by the real SongSelect HandleInput;
            // the stale PageDown command never existed.
            _configManager.Verify(c => c.AdjustScrollSpeed(1), Times.Once);
            _configManager.Verify(c => c.AdjustScrollSpeed(-1), Times.Never);

            // Fresh MIDI lane input surfaced on the lane-hit event; the stale
            // note was discarded before it could become a ButtonState.
            Assert.Contains(_laneHits, hit =>
                hit.ButtonId == $"MIDI.{FreshMidiNote}"
                && hit.Lane == FreshMidiLane
                && hit.Pressed);
            Assert.DoesNotContain(_laneHits, hit => hit.ButtonId == $"MIDI.{StaleMidiNote}");
        }

        private static Dictionary<StageType, IStage> GetStages(StageManager manager)
        {
            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(
                manager, "_stages");
            Assert.NotNull(stages);
            return stages!;
        }

        /// <summary>
        /// Interface-level decorator that records each clear and the stage
        /// StageManager reported as current at that moment, while delegating the
        /// real input pipeline to the wrapped manager.
        /// </summary>
        private sealed class BoundaryRecordingInputManager : DelegatingInputManager
        {
            public BoundaryRecordingInputManager(IInputManager inner)
                : base(inner)
            {
            }

            public int ClearCount { get; private set; }
            public IStage? StageAtClear { get; private set; }
            public Func<IStage?>? CurrentStageProbe { get; set; }

            public override void ClearPendingCommands()
            {
                ClearCount++;
                StageAtClear = CurrentStageProbe?.Invoke();
                base.ClearPendingCommands();
            }
        }

        /// <summary>
        /// Real <see cref="SongSelectionStage"/> for headless execution. Only the
        /// already-virtual graphics/render-target initialization is a no-op;
        /// Activate and its input-entry logic run unmodified. The Activate
        /// override is a probe only: it injects fresh API/MIDI ingress after
        /// StageManager's boundary clear but before base.Activate reaches the
        /// entry-clear point — the same window asynchronous ingress lands in.
        /// </summary>
        private sealed class ProbeSongSelectionStage : SongSelectionStage
        {
            private readonly IInputManager _inputManager;
            private readonly TestMidiInputDevice _midiDevice;

            public ProbeSongSelectionStage(
                IStageGame game,
                IInputManager inputManager,
                TestMidiInputDevice midiDevice)
                : base(game)
            {
                _inputManager = inputManager;
                _midiDevice = midiDevice;
            }

            public StageTransitionPayload? ObservedPayload { get; private set; }

            public override void Activate(StageTransitionPayload? payload = null)
            {
                ObservedPayload = payload;
                Assert.True(_inputManager.InjectButton(FreshKeyButtonId, isPressed: true));
                _midiDevice.EmitNote(FreshMidiNote, velocity: 127, isPressed: true);
                base.Activate(payload);
            }

            protected override void InitializeGraphicsResources()
            {
                // Headless: skip SpriteBatch/texture creation. _resourceManager
                // is installed by reflection so production Activate paths that
                // read it still resolve the configured mock.
            }

            protected override void InitializeStageRenderTargets()
            {
                // Headless: no GraphicsDevice/RenderTargetManager.
            }
        }
    }
}
