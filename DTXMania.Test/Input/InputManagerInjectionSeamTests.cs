using System;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework.Input;
using InputButtonState = DTXMania.Game.Lib.Input.ButtonState;
using Xunit;

namespace DTXMania.Test.Input;

[Trait("Category", "Unit")]
public class InputManagerInjectionSeamTests : IDisposable
{
    private readonly ConfigManager _configManager;
    private readonly InputManager _manager;

    public InputManagerInjectionSeamTests()
    {
        _configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
        _manager = InputManagerTestFactory.CreateRealInputManager(
            _configManager,
            new TestMidiDeviceBackend());
    }

    public void Dispose()
    {
        _manager.Dispose();
    }

    [Fact]
    public void InjectButton_WithKeyCodeButtonId_ShouldReturnTrue()
    {
        // "Key.Up" maps via TryGetKeyCode — no lane binding required
        var result = _manager.InjectButton("Key.Up", isPressed: true);
        Assert.True(result);
    }

    [Fact]
    public void InjectButton_WithUnknownButtonId_ShouldReturnFalse()
    {
        var result = _manager.InjectButton("Unknown.Button", isPressed: true);
        Assert.False(result);
    }

    [Fact]
    public void InjectedKeyPress_AfterUpdate_ShouldQueueExactlyOneCommand()
    {
        _manager.InjectButton("Key.Up", isPressed: true);
        _manager.Update(0.016);

        var command = _manager.GetNextCommand();

        Assert.Equal(InputCommandType.MoveUp, command?.Type);
        Assert.Null(_manager.GetNextCommand());
    }

    [Fact]
    public void GetNextCommand_CalledTwice_ShouldReturnEmptyOnSecondCall()
    {
        _manager.InjectButton("Key.Down", isPressed: true);
        _manager.Update(0.016);
        Assert.NotNull(_manager.GetNextCommand()); // first drain

        Assert.Null(_manager.GetNextCommand());
    }

    [Fact]
    public void ClearPendingCommands_BeforeUpdate_ShouldPreventInjectedCommandFromAppearing()
    {
        _manager.InjectButton("Key.Up", isPressed: true);
        // Do NOT call Update — the button is still in the queue

        _manager.ClearPendingCommands();
        _manager.Update(0.016);

        Assert.Null(_manager.GetNextCommand());
    }

    [Fact]
    public void ClearPendingCommands_AfterUpdate_ShouldClearInjectedState()
    {
        // Inject a press and process it so it populates the injected held-key set
        _manager.InjectButton("Key.Up", isPressed: true);
        _manager.Update(0.016);

        _manager.ClearPendingCommands();

        Assert.Null(_manager.GetNextCommand());
        Assert.Empty(_manager.InjectedKeysDown);
        Assert.Empty(_manager.InjectedKeysPressedThisFrame);
    }

    [Fact]
    public void InjectButton_WithEmptyOrWhitespaceButtonId_ShouldReturnFalse()
    {
        Assert.False(_manager.InjectButton("", isPressed: true));
        Assert.False(_manager.InjectButton("   ", isPressed: true));
    }

    [Fact]
    public void ConsumePressedButtons_AfterInjectedPress_ShouldReturnThatButton()
    {
        _manager.InjectButton("Key.Q", isPressed: true);
        _manager.Update(0.016);

        var pressed = _manager.ConsumePressedButtons();

        Assert.Contains(pressed, b => b.Id == "Key.Q");
    }

    [Fact]
    public void ConsumePressedButtons_FrameAfterPress_ReturnsEmpty()
    {
        _manager.InjectButton("Key.Q", isPressed: true);
        _manager.Update(0.016);
        _manager.ConsumePressedButtons();

        _manager.Update(0.016); // no new input this frame

        Assert.Empty(_manager.ConsumePressedButtons());
    }

    [Fact]
    public void ConsumePressedButtons_SecondCallSameFrame_ReturnsEmpty()
    {
        // ConsumePressedButtons must drain its buffer: a second read in the same frame
        // must not re-yield presses that were already consumed. Without draining, two
        // consumers (or a re-check) would double-count a single press.
        _manager.InjectButton("Key.Q", isPressed: true);
        _manager.Update(0.016);

        var first = _manager.ConsumePressedButtons();
        var second = _manager.ConsumePressedButtons();

        Assert.Contains(first, b => b.Id == "Key.Q");
        Assert.Empty(second);
    }



    [Fact]
    public void Dispose_WhenInputSourceDisposeThrows_ShouldRejectInjectedInput()
    {
        var configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
        var manager = InputManagerTestFactory.CreateRealInputManager(
            configManager,
            new TestMidiDeviceBackend());
        var router = DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<InputRouter>(
            manager, "_inputRouter");
        router.AddInputSource(new ThrowingDisposeInputSource());

        Assert.Throws<InvalidOperationException>(() => manager.Dispose());

        Assert.False(manager.InjectButton("Key.Enter", isPressed: true));
        Assert.False(manager.InjectMidiNote(36, 100, isPressed: true));
    }

    private sealed class ThrowingDisposeInputSource : IInputSource
    {
        public event EventHandler<LaneHitEventArgs>? OnLaneHit;
        public event EventHandler<InputButtonState>? OnButtonPressed;
        public void Initialize() { }
        public IEnumerable<InputButtonState> Update() => Array.Empty<InputButtonState>();
        public IEnumerable<InputButtonState> GetPressedButtons() => Array.Empty<InputButtonState>();
        public string Name => "throwing-dispose";
        public bool IsAvailable => true;
        public void Dispose() => throw new InvalidOperationException("source teardown");
    }

    [Fact]
    public void InjectButtonAfterDispose_ShouldReturnFalse()
    {
        _manager.Dispose();

        Assert.False(_manager.InjectButton("Key.Up", isPressed: true));
    }

    [Fact]
    public void DisposeThenConfigKeyBindingsChanged_ShouldNotReloadRuntimeBindings()
    {
        var originalLane = _manager.KeyBindings.GetLane("Key.S");
        var replacement = new KeyBindings();
        replacement.BindButton("Key.Q", 0);
        _manager.Dispose();

        _configManager.SetKeyBindings(replacement);

        Assert.Equal(originalLane, _manager.KeyBindings.GetLane("Key.S"));
        Assert.Equal(-1, _manager.KeyBindings.GetLane("Key.Q"));
    }

    [Fact]
    public void InjectMidiNote_WithNonInjectorBackend_ReturnsFalse()
    {
        // The default TestMidiDeviceBackend does not implement IMidiNoteInjector.
        Assert.False(_manager.InjectMidiNote(36, 100, isPressed: true));
    }

    [Fact]
    public void InjectMidiNote_WithSimulatedBackend_ReturnsTrue()
    {
        // Recreate the manager with a SimulatedMidiDeviceBackend (which implements IMidiNoteInjector).
        _manager.Dispose();
        var simulatedBackend = new SimulatedMidiDeviceBackend();
        var manager = InputManagerTestFactory.CreateRealInputManager(_configManager, simulatedBackend);

        var result = manager.InjectMidiNote(36, 100, isPressed: true);

        Assert.True(result);
        manager.Dispose();
    }

    [Fact]
    public void InjectMidiNote_AfterDispose_ReturnsFalseWithoutCallingBackend()
    {
        var backend = new RecordingMidiNoteInjectorBackend();
        using var manager = InputManagerTestFactory.CreateRealInputManager(_configManager, backend);

        Assert.True(manager.InjectMidiNote(36, 100, isPressed: true));
        Assert.Equal(1, backend.InjectCallCount);
        manager.Dispose();

        Assert.False(manager.InjectMidiNote(36, 100, isPressed: true));
        Assert.Equal(1, backend.InjectCallCount);
    }

    [Fact]
    public void InjectButton_WithVelocityAboveOne_ClampsToOne()
    {
        _manager.InjectButton("Key.Up", isPressed: true, velocity: 5.0f);
        _manager.Update(0.016);

        var pressed = _manager.ConsumePressedButtons();
        var button = Assert.Single(pressed);
        Assert.Equal(1.0f, button.Velocity);
    }

    [Fact]
    public void InjectButton_WithNegativeVelocity_ClampsToZero()
    {
        _manager.InjectButton("Key.Up", isPressed: true, velocity: -1.0f);
        _manager.Update(0.016);

        var pressed = _manager.ConsumePressedButtons();
        var button = Assert.Single(pressed);
        Assert.Equal(0.0f, button.Velocity);
    }

    [Fact]
    public void InjectButton_Release_DoesNotAddToPressedThisFrame()
    {
        _manager.InjectButton("Key.Up", isPressed: false);
        _manager.Update(0.016);

        // A release event should not appear in ConsumePressedButtons (only presses).
        Assert.Empty(_manager.ConsumePressedButtons());
    }

    [Fact]
    public void ClearPendingCommands_AfterMidiInjection_DropsPendingNote()
    {
        // Injected MIDI notes flow through MidiInputSource's pending/accepted-press state, which is
        // separate from the injected-button queue. ClearInjectedState must reset it too so injected
        // notes cannot leak across stage transitions.
        _manager.Dispose();
        var simulatedBackend = new SimulatedMidiDeviceBackend();
        var manager = InputManagerTestFactory.CreateRealInputManager(_configManager, simulatedBackend);
        try
        {
            Assert.True(manager.InjectMidiNote(36, 100, isPressed: true));
            // Note is now queued in the MIDI source; do NOT Update yet.

            manager.ClearPendingCommands();
            manager.Update(0.016);

            Assert.Empty(manager.ConsumePressedButtons());
        }
        finally
        {
            manager.Dispose();
        }
    }

    [Fact]
    public void InjectedKeysPressedThisFrame_WhenPressAndReleaseDrainInSameUpdate_ShouldKeepThePress()
    {
        Assert.True(_manager.InjectButton("Key.Down", isPressed: true));
        Assert.True(_manager.InjectButton("Key.Down", isPressed: false));

        _manager.Update(0.016);

        Assert.Contains((int)Keys.Down, _manager.InjectedKeysPressedThisFrame);
        Assert.DoesNotContain((int)Keys.Down, _manager.InjectedKeysDown);
    }

    [Fact]
    public void InjectedKeysPressedThisFrame_WhenKeyStaysHeld_ShouldClearOnNextUpdateWhileKeyStaysDown()
    {
        Assert.True(_manager.InjectButton("Key.Enter", isPressed: true));
        _manager.Update(0.016);

        Assert.Contains((int)Keys.Enter, _manager.InjectedKeysPressedThisFrame);
        Assert.Contains((int)Keys.Enter, _manager.InjectedKeysDown);

        _manager.Update(0.016);

        Assert.Empty(_manager.InjectedKeysPressedThisFrame);
        Assert.Contains((int)Keys.Enter, _manager.InjectedKeysDown);
    }

    [Fact]
    public void InjectedKeysPressedThisFrame_ShouldRemainVisibleAfterCommandDispatch()
    {
        Assert.True(_manager.InjectButton("Key.Up", isPressed: true));
        _manager.Update(0.016);

        Assert.Equal(InputCommandType.MoveUp, _manager.GetNextCommand()?.Type);

        Assert.Contains((int)Keys.Up, _manager.InjectedKeysPressedThisFrame);
    }

    [Fact]
    public void ClearPendingCommands_ShouldClearInjectedKeyViews()
    {
        Assert.True(_manager.InjectButton("Key.Escape", isPressed: true));
        _manager.Update(0.016);

        _manager.ClearPendingCommands();

        Assert.Empty(_manager.InjectedKeysPressedThisFrame);
        Assert.Empty(_manager.InjectedKeysDown);
    }

    private sealed class RecordingMidiNoteInjectorBackend : IMidiDeviceBackend, IMidiNoteInjector
    {
        public int InjectCallCount { get; private set; }

        public IReadOnlyList<IMidiInputDevice> GetInputDevices() => Array.Empty<IMidiInputDevice>();

        public bool TryInjectNote(int noteNumber, int velocity, bool isPressed)
        {
            InjectCallCount++;
            return true;
        }
    }
}
