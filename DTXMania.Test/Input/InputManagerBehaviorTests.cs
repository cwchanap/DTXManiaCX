using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework.Input;
using Xunit;

namespace DTXMania.Test.Input
{
    /// <summary>
    /// Unit tests for the InputManager
    /// Tests keyboard input, key bindings, and runtime reconfiguration
    /// </summary>
    [Trait("Category", "Unit")]
    public class InputManagerBehaviorTests : IDisposable
    {
        private readonly ConfigManager _configManager;
        private readonly TestMidiDeviceBackend _midiBackend;
        private readonly InputManager _inputManager;

        public InputManagerBehaviorTests()
        {
            _configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
            _midiBackend = new TestMidiDeviceBackend();
            _inputManager = InputManagerTestFactory.CreateRealInputManager(_configManager, _midiBackend);
        }

        [Fact]
        public void Constructor_ValidConfigManager_InitializesCorrectly()
        {
            // Assert
            Assert.NotNull(_inputManager.KeyBindings);
            Assert.Equal(10, _inputManager.KeyBindings.ButtonToLane.Count); // Default bindings (10-lane layout)
        }

        [Fact]
        public void Constructor_ShouldInitializeMidiInputSource()
        {
            // The MIDI source is created during construction and initialized through
            // InputRouter.Initialize(), which enumerates the backend's input devices once.
            Assert.Equal(1, _midiBackend.GetInputDevicesCallCount);
        }

        [Fact]
        public void Constructor_ShouldRegisterKeyboardAndMidiSourcesWithRouter()
        {
            // Test-only inspection of the owned router's private source list — no public
            // accessor exists. Both real sources must be registered so router.Update()
            // dispatches keyboard and MIDI ButtonStates.
            var router = ReflectionHelpers.GetPrivateField<InputRouter>(_inputManager, "_inputRouter");
            Assert.NotNull(router);
            var sources = ReflectionHelpers.GetPrivateField<List<IInputSource>>(router!, "_inputSources");
            Assert.NotNull(sources);

            Assert.Equal(2, sources!.Count);
            var keyboardSource = Assert.Single(sources, source => source is KeyboardInputSource);
            Assert.Single(sources, source => source is MidiInputSource);

            // The typed field the manager reads for the physical state pair must be the
            // registered instance so commands, repeats and IsKeyPressed share one sample.
            var typedKeyboardSource = ReflectionHelpers.GetPrivateField<KeyboardInputSource>(_inputManager, "_keyboardInputSource");
            Assert.Same(keyboardSource, typedKeyboardSource);
        }

        [Fact]
        public void ConnectedMidiDeviceCount_ShouldBeZeroBeforeDevicesAndRefreshToCurrentCount()
        {
            Assert.Equal(0, _inputManager.ConnectedMidiDeviceCount);

            _midiBackend.SetDevices(
                new TestMidiInputDevice("midi-a", "Secret Kit A"),
                new TestMidiInputDevice("midi-b", "Secret Kit B"));
            _inputManager.Update(GameConstants.Input.DeviceScanIntervalMs / 1000.0);

            Assert.Equal(2, _inputManager.ConnectedMidiDeviceCount);
        }

        [Fact]
        public void ConnectedMidiDeviceNames_WhenNoDevices_ShouldReturnEmpty()
        {
            Assert.Empty(_inputManager.ConnectedMidiDeviceNames);
        }

        [Fact]
        public void ConnectedMidiDeviceNames_WhenDevicesPresent_ShouldReturnSortedNames()
        {
            _midiBackend.SetDevices(
                new TestMidiInputDevice("midi-b", "Zeta Kit"),
                new TestMidiInputDevice("midi-a", "Alpha Kit"));

            _inputManager.Update(GameConstants.Input.DeviceScanIntervalMs / 1000.0);

            Assert.Equal(
                new[] { "Alpha Kit", "Zeta Kit" },
                _inputManager.ConnectedMidiDeviceNames);
        }

        [Fact]
        public void ConnectedMidiDeviceNames_AfterRefresh_ShouldReturnUpdatedSnapshot()
        {
            _midiBackend.SetDevices(
                new TestMidiInputDevice("midi-a", "First Kit"));
            _inputManager.Update(GameConstants.Input.DeviceScanIntervalMs / 1000.0);

            Assert.Equal(
                new[] { "First Kit" },
                _inputManager.ConnectedMidiDeviceNames);

            _midiBackend.SetDevices(
                new TestMidiInputDevice("midi-b", "Replacement Kit"));
            _inputManager.Update(GameConstants.Input.DeviceScanIntervalMs / 1000.0);

            Assert.Equal(
                new[] { "Replacement Kit" },
                _inputManager.ConnectedMidiDeviceNames);
        }

        [Fact]
        public void Constructor_NullConfigManager_ThrowsArgumentNullException()
        {
            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => new InputManager(null, new TestMidiDeviceBackend()));
        }

        [Fact]
        public void KeyBindings_DefaultBindings_AreLoadedCorrectly()
        {
            // Assert default keyboard bindings for 10-lane drum layout
            Assert.Equal(0, _inputManager.KeyBindings.GetLane("Key.A"));     // A -> Left Cymbal (lane 0)
            Assert.Equal(1, _inputManager.KeyBindings.GetLane("Key.J"));     // J -> Hi-Hat (lane 1)
            Assert.Equal(2, _inputManager.KeyBindings.GetLane("Key.G"));     // G -> Left Pedal (lane 2)
            Assert.Equal(3, _inputManager.KeyBindings.GetLane("Key.S"));     // S -> Snare (lane 3)
            Assert.Equal(4, _inputManager.KeyBindings.GetLane("Key.K"));     // K -> High Tom (lane 4)
            Assert.Equal(5, _inputManager.KeyBindings.GetLane("Key.Space")); // Space -> Bass Drum (lane 5)
            Assert.Equal(6, _inputManager.KeyBindings.GetLane("Key.L"));     // L -> Low Tom (lane 6)
            Assert.Equal(7, _inputManager.KeyBindings.GetLane("Key.F"));     // F -> Floor Tom (lane 7)
            Assert.Equal(8, _inputManager.KeyBindings.GetLane("Key.D"));     // D -> Cymbal (lane 8)
            Assert.Equal(9, _inputManager.KeyBindings.GetLane("Key.OemSemicolon")); // ; -> Ride (lane 9)
        }

        [Fact]
        public void Constructor_LegacyOverrideOnlyConfig_ShouldPreserveDefaultsAndApplyOverride()
        {
            // Arrange
            using var legacyInputManager = CreateInputManagerWithConfig(config =>
            {
                config.KeyBindings["Key.Q"] = 5;
            });

            // Assert
            Assert.Equal(5, legacyInputManager.KeyBindings.GetLane("Key.Q"));
            Assert.Equal(0, legacyInputManager.KeyBindings.GetLane("Key.A"));
            Assert.Equal(5, legacyInputManager.KeyBindings.GetLane("Key.Space"));
        }

        [Fact]
        public void Constructor_UnboundLaneInSavedConfig_ShouldKeepLaneUnboundAndPreserveOtherDefaults()
        {
            // Arrange
            var configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
            var keyBindings = new KeyBindings();
            keyBindings.UnbindLane(3);
            configManager.SaveKeyBindings(keyBindings);

            using var configuredInputManager = new InputManager(configManager, new TestMidiDeviceBackend());

            // Assert
            Assert.Equal(-1, configuredInputManager.KeyBindings.GetLane("Key.S"));
            Assert.Equal(0, configuredInputManager.KeyBindings.GetLane("Key.A"));
            Assert.Equal(5, configuredInputManager.KeyBindings.GetLane("Key.Space"));
        }

        [Fact]
        public void BindButton_NewBinding_UpdatesKeyBindings()
        {
            // Arrange
            var buttonId = "Key.Q";
            var lane = 2;

            // Act
            _inputManager.KeyBindings.BindButton(buttonId, lane);

            // Assert
            Assert.Equal(lane, _inputManager.KeyBindings.GetLane(buttonId));
        }

        [Fact]
        public void SetKeyBindings_AfterModification_LiveAppliesToRuntimeBindings()
        {
            var persistedBindings = new KeyBindings();
            persistedBindings.BindButton("Key.Q", 5);
            persistedBindings.BindButton("Key.W", 3);

            _configManager.SetKeyBindings(persistedBindings);

            Assert.Equal(5, _inputManager.KeyBindings.GetLane("Key.Q"));
            Assert.Equal(3, _inputManager.KeyBindings.GetLane("Key.W"));
            Assert.Equal(5, _configManager.Config.KeyBindings["Key.Q"]);
            Assert.Equal(3, _configManager.Config.KeyBindings["Key.W"]);
        }

        [Fact]
        public void SetKeyBindings_RemappedDefaultDrumKey_LiveAppliesRemovedDefaultButton()
        {
            var persistedBindings = new KeyBindings();
            persistedBindings.UnbindButton("Key.Space");
            persistedBindings.BindButton("Key.B", 5);

            _configManager.SetKeyBindings(persistedBindings);

            Assert.Contains("Key.Space", _configManager.Config.UnboundDrumButtons);
            Assert.Equal(5, _configManager.Config.KeyBindings["Key.B"]);
            Assert.Equal(-1, _inputManager.KeyBindings.GetLane("Key.Space"));
            Assert.Equal(5, _inputManager.KeyBindings.GetLane("Key.B"));
        }

        [Fact]
        public void Update_CallsSuccessfully_NoExceptions()
        {
            // Act & Assert (should not throw)
            _inputManager.Update(16.67); // ~60 FPS
        }

        [Fact]
        public void Update_WhenMidiDevicesChangePastScanInterval_ShouldRefreshConnectedDeviceNames()
        {
            // Arrange
            var midiBackend = new TestMidiDeviceBackend(new TestMidiInputDevice("legacy", "Legacy Module"));
            using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, midiBackend);

            midiBackend.SetDevices(
                new TestMidiInputDevice("nitro", "Alesis Nitro"),
                new TestMidiInputDevice("dtx", "Yamaha DTX"));

            // Act
            inputManager.Update(GameConstants.Input.DeviceScanIntervalMs / 1000.0);

            // Assert
            Assert.Equal(
                new[] { "Alesis Nitro", "Yamaha DTX" },
                inputManager.ConnectedMidiDeviceNames);
            Assert.Equal(2, midiBackend.GetInputDevicesCallCount);
        }

        [Fact]
        public void Dispose_WithConnectedMidiDevice_ShouldDisposeDeviceExactlyOnce()
        {
            // Arrange — the backend reports the device during construction-time
            // Initialize(), so MidiInputSource tracks it before any Update().
            var device = new TestMidiInputDevice("midi-1", "Test Kit");
            var backend = new TestMidiDeviceBackend(device);
            using var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, backend);
            Assert.Equal(1, manager.ConnectedMidiDeviceCount);

            // Act — disposing twice proves the manager → router → source → device
            // chain runs exactly once (later calls are no-ops).
            manager.Dispose();
            manager.Dispose();

            // Assert
            Assert.Equal(1, device.StopCount);
            Assert.Equal(1, device.DisposeCount);
        }

        [Fact]
        public void OnLaneHit_WhenLaneBoundButtonPressed_ShouldRaiseEvent()
        {
            // Arrange
            LaneHitEventArgs? capturedEvent = null;
            _inputManager.OnLaneHit += (sender, e) => capturedEvent = e;

            // Act — "Key.A" is bound to lane 0 by the default bindings.
            _inputManager.InjectButton("Key.A", isPressed: true);
            _inputManager.Update();

            // Assert
            Assert.NotNull(capturedEvent);
            Assert.Equal(0, capturedEvent!.Lane);
            Assert.Equal("Key.A", capturedEvent.Button.Id);
        }

        [Theory]
        [InlineData("Key.A", 0)]  // Left Cymbal
        [InlineData("Key.J", 1)]  // Hi-Hat
        [InlineData("Key.G", 2)]  // Left Pedal
        [InlineData("Key.S", 3)]  // Snare
        [InlineData("Key.K", 4)]  // High Tom
        [InlineData("Key.Space", 5)] // Bass Drum
        [InlineData("Key.L", 6)]  // Low Tom
        [InlineData("Key.F", 7)]  // Floor Tom
        [InlineData("Key.D", 8)]  // Cymbal
        [InlineData("Key.OemSemicolon", 9)] // Ride
        public void GetLane_DefaultBindings_ReturnsCorrectLane(string buttonId, int expectedLane)
        {
            // Act
            var actualLane = _inputManager.KeyBindings.GetLane(buttonId);

            // Assert
            Assert.Equal(expectedLane, actualLane);
        }

        [Fact]
        public void MultipleButtonsToSameLane_AllWork()
        {
            // Arrange
            var lane = 5; // Bass Drum (Key.Space's default lane)

            // Act
            _inputManager.KeyBindings.BindButton("Key.B", lane);
            _inputManager.KeyBindings.BindButton("Key.N", lane);

            // Assert
            Assert.Equal(lane, _inputManager.KeyBindings.GetLane("Key.Space")); // Original
            Assert.Equal(lane, _inputManager.KeyBindings.GetLane("Key.B"));     // New
            Assert.Equal(lane, _inputManager.KeyBindings.GetLane("Key.N"));     // New

            var buttonsForLane = _inputManager.KeyBindings.GetButtonsForLane(lane);
            Assert.Contains("Key.Space", buttonsForLane);
            Assert.Contains("Key.B", buttonsForLane);
            Assert.Contains("Key.N", buttonsForLane);
        }

        [Fact]
        public void UnbindButton_RemovesBinding()
        {
            // Arrange
            var buttonId = "Key.A";
            var originalLane = _inputManager.KeyBindings.GetLane(buttonId);

            // Act
            _inputManager.KeyBindings.UnbindButton(buttonId);

            // Assert
            Assert.Equal(-1, _inputManager.KeyBindings.GetLane(buttonId));
            Assert.NotEqual(-1, originalLane); // Verify it was originally bound
        }

        [Fact]
        public void GetLaneDescription_MultipleButtons_ReturnsFormattedString()
        {
            // Arrange
            var lane = 0;
            _inputManager.KeyBindings.BindButton("Key.Q", lane);

            // Act
            var description = _inputManager.KeyBindings.GetLaneDescription(lane);

            // Assert
            Assert.Contains("A", description);
            Assert.Contains("Q", description);
        }

        [Fact]
        public void FormatButtonId_VariousInputs_ReturnsCorrectFormat()
        {
            // Act & Assert
            Assert.Equal("A", KeyBindings.FormatButtonId("Key.A"));
            Assert.Equal("Space", KeyBindings.FormatButtonId("Key.Space"));
            Assert.Equal(";", KeyBindings.FormatButtonId("Key.OemSemicolon"));
            Assert.Equal("MIDI 36", KeyBindings.FormatButtonId("MIDI.36"));
            Assert.Equal("Pad X", KeyBindings.FormatButtonId("Pad.X"));
        }

        [Fact]
        public void ButtonStateCreation_ValidParameters_CreatesCorrectly()
        {
            // Arrange
            var id = "Key.A";
            var isPressed = true;
            var velocity = 0.8f;

            // Act
            var before = InputClock.Now();
            var buttonState = new DTXMania.Game.Lib.Input.ButtonState(id, isPressed, velocity);

            // Assert
            Assert.Equal(id, buttonState.Id);
            Assert.Equal(isPressed, buttonState.IsPressed);
            Assert.Equal(velocity, buttonState.Velocity);
            Assert.InRange(buttonState.Timestamp, before, InputClock.Now());
        }

        [Fact]
        public void LaneHitEventArgs_ValidParameters_CreatesCorrectly()
        {
            // Arrange
            var lane = 4; // lane value is arbitrary event data here; Key.F is just a sample button
            var buttonState = new DTXMania.Game.Lib.Input.ButtonState("Key.F", true, 1.0f);

            // Act
            var eventArgs = new LaneHitEventArgs(lane, buttonState);

            // Assert
            Assert.Equal(lane, eventArgs.Lane);
            Assert.Equal(buttonState, eventArgs.Button);
            Assert.Equal(buttonState.Timestamp, eventArgs.Timestamp);
        }

        [Fact]
        public void InjectButton_WithLaneMapping_ShouldAddToPressedThisFrame()
        {
            // Arrange
            var buttonId = "Key.A"; // Maps to lane 0 by default

            // Act
            _inputManager.InjectButton(buttonId, true, 1.0f);
            _inputManager.Update();

            // Assert
            var pressedButtons = _inputManager.ConsumePressedButtons();
            Assert.Contains(pressedButtons, b => b.Id == buttonId && b.IsPressed);
        }

        [Fact]
        public void InjectButton_WithKeyCode_ShouldUpdateInjectedKeyViews()
        {
            // Arrange
            var buttonId = "Key.Q";

            // Act
            _inputManager.InjectButton(buttonId, true, 1.0f);
            _inputManager.Update();

            Assert.Contains((int)Keys.Q, _inputManager.InjectedKeysPressedThisFrame);
            Assert.Contains((int)Keys.Q, _inputManager.InjectedKeysDown);
        }

        [Fact]
        public void InjectButton_WithRelease_ShouldRemoveFromInjectedKeyStates()
        {
            // Arrange
            var buttonId = "Key.Q";
            _inputManager.InjectButton(buttonId, true, 1.0f);
            _inputManager.Update();

            // Act - Release the button
            _inputManager.InjectButton(buttonId, false, 0.0f);
            _inputManager.Update();

            Assert.DoesNotContain((int)Keys.Q, _inputManager.InjectedKeysDown);
            Assert.DoesNotContain((int)Keys.Q, _inputManager.InjectedKeysPressedThisFrame);
        }


        [Fact]
        public void ClearPendingCommandsWithUndrainedInjectedPress_ShouldRemoveItFromPressedFeed()
        {
            _inputManager.InjectButton("Key.A", isPressed: true);
            _inputManager.Update(0.016);

            _inputManager.ClearPendingCommands();

            Assert.Empty(_inputManager.ConsumePressedButtons());
            Assert.Empty(_inputManager.InjectedKeysDown);
            Assert.Empty(_inputManager.InjectedKeysPressedThisFrame);
        }

        public void Dispose()
        {
            _inputManager?.Dispose();
        }

        private static InputManager CreateInputManagerWithConfig(Action<ConfigData> configure)
        {
            var configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
            configure(configManager.Config);
            return InputManagerTestFactory.CreateRealInputManager(configManager, new TestMidiDeviceBackend());
        }

        // The shared TestMidiDeviceBackend / TestMidiInputDevice helpers (TestMidiDeviceBackend.cs)
        // are used instead of per-class duplicates so backend fake behavior stays in one place.
    }

    /// <summary>
    /// Integration tests for the complete input system
    /// </summary>
    [Trait("Category", "Integration")]
    public class InputSystemIntegrationTests : IDisposable
    {
        private readonly ConfigManager _configManager;
        private readonly TestMidiDeviceBackend _midiBackend;
        private readonly InputManager _inputManager;

        public InputSystemIntegrationTests()
        {
            _configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
            _midiBackend = new TestMidiDeviceBackend();
            _inputManager = InputManagerTestFactory.CreateRealInputManager(_configManager, _midiBackend);
        }

        [Fact]
        public void EndToEndScenario_ModifyBindingsAndSave_PersistsCorrectly()
        {
            // Arrange
            var customButtonId = "Key.Q";
            var targetLane = 0;

            // Act - Modify bindings
            _inputManager.KeyBindings.BindButton(customButtonId, targetLane);
            _configManager.SaveKeyBindings(_inputManager.KeyBindings);

            // Create new manager to test persistence
            using var newManager = InputManagerTestFactory.CreateRealInputManager(_configManager, new TestMidiDeviceBackend());

            // Assert
            Assert.Equal(targetLane, newManager.KeyBindings.GetLane(customButtonId));
        }

        [Fact]
        public void PerformanceTest_UpdateLoop_MeetsLatencyTarget()
        {
            // Arrange - Run multiple update cycles
            var iterations = 1000;

            // Act
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++)
            {
                _inputManager.Update(16.67); // ~60 FPS
            }
            stopwatch.Stop();

            var averageTime = stopwatch.Elapsed.TotalMilliseconds / iterations;

            // Assert - Should average well under 1ms
            Assert.True(averageTime < 1.0, $"Average update time {averageTime:F2}ms exceeds 1ms target");
        }

        [Fact]
        public void StressTest_ManyBindings_HandlesEfficiently()
        {
            // Arrange - Add many bindings
            for (int i = 0; i < 100; i++)
            {
                _inputManager.KeyBindings.BindButton($"TestButton{i}", i % 10); // 10-lane layout
            }

            // Warm up first: the cold first Update pays JIT and first-frame setup, which
            // can exceed the budget on a loaded CI runner and says nothing about bindings.
            _inputManager.Update();

            // Act
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            _inputManager.Update();
            stopwatch.Stop();

            // Assert - Should handle many bindings without issues
            Assert.True(_inputManager.KeyBindings.ButtonToLane.Count >= 100);
            Assert.True(stopwatch.Elapsed.TotalMilliseconds < 10.0, "Update should still be reasonably fast");
        }

        [Fact]
        public void OnInputRouterButtonPressed_RecordsButtonForConsumePressedButtons()
        {
            // The router raises OnButtonPressed synchronously during Update for each press; the
            // manager's handler records it so ConsumePressedButtons can drain it once per frame.
            var button = new DTXMania.Game.Lib.Input.ButtonState("Key.Z", true, 0.8f);

            var method = typeof(InputManager).GetMethod("OnInputRouterButtonPressed",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(method);
            method!.Invoke(_inputManager, new object[] { _inputManager, button });

            var pressed = _inputManager.ConsumePressedButtons();
            Assert.Contains(pressed, b => b.Id == "Key.Z");

            // A second drain in the same frame returns empty (the buffer was consumed).
            Assert.Empty(_inputManager.ConsumePressedButtons());
        }


        [Fact]
        public void InjectMidiNoteThroughRealMidiSourceAndRouter_ShouldProducePressedButtonAndLaneHit()
        {
            using var manager = InputManagerTestFactory.CreateRealInputManager(
                _configManager,
                new SimulatedMidiDeviceBackend());
            manager.KeyBindings.BindButton("MIDI.36", 4);
            LaneHitEventArgs? laneHit = null;
            manager.OnLaneHit += (_, args) => laneHit = args;

            Assert.True(manager.InjectMidiNote(36, 100, isPressed: true));
            manager.Update(0.016);

            var pressed = manager.ConsumePressedButtons();
            var button = Assert.Single(pressed, state => state.Id == "MIDI.36");
            Assert.Equal(100f / 127f, button.Velocity, precision: 4);
            Assert.NotNull(laneHit);
            Assert.Equal(4, laneHit!.Lane);
        }

        public void Dispose()
        {
            _inputManager?.Dispose();
        }
    }
}
