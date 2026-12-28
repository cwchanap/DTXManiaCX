using DTXMania.Game.Lib.Input;
using Microsoft.Xna.Framework.Input;
using InputButtonState = DTXMania.Game.Lib.Input.ButtonState;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Interface-level input decorator for tests that need to observe or gate calls
/// while preserving real InputManager behavior. This never subclasses the
/// concrete runtime owner.
/// </summary>
internal class DelegatingInputManager : IInputManager
{
    protected IInputManager Inner { get; }

    protected DelegatingInputManager(IInputManager inner)
    {
        Inner = inner;
    }

    public event EventHandler<LaneHitEventArgs>? OnLaneHit
    {
        add => Inner.OnLaneHit += value;
        remove => Inner.OnLaneHit -= value;
    }

    public KeyBindings KeyBindings => Inner.KeyBindings;
    public IReadOnlyCollection<int> InjectedKeysDown => Inner.InjectedKeysDown;
    public IReadOnlyCollection<int> InjectedKeysPressedThisFrame => Inner.InjectedKeysPressedThisFrame;
    public (int X, int Y)? InjectedMouseClick => Inner.InjectedMouseClick;
    public bool MidiAvailable => Inner.MidiAvailable;
    public int ConnectedMidiDeviceCount => Inner.ConnectedMidiDeviceCount;
    public IReadOnlyList<string> ConnectedMidiDeviceNames => Inner.ConnectedMidiDeviceNames;

    public virtual void Update(double deltaTime) => Inner.Update(deltaTime);
    public virtual bool IsKeyPressed(int keyCode) => Inner.IsKeyPressed(keyCode);
    public virtual bool IsKeyDown(int keyCode) => Inner.IsKeyDown(keyCode);
    public virtual bool IsCommandPressed(InputCommandType commandType) => Inner.IsCommandPressed(commandType);
    public virtual bool IsPadCommandPressed(InputCommandType commandType) => Inner.IsPadCommandPressed(commandType);
    public virtual bool IsBackActionTriggered() => Inner.IsBackActionTriggered();
    public virtual InputCommand? GetNextCommand() => Inner.GetNextCommand();
    public virtual Queue<InputCommand> GetInputCommands() => Inner.GetInputCommands();
    public virtual void ClearPendingCommands() => Inner.ClearPendingCommands();
    public virtual void ResetKeyRepeatStates() => Inner.ResetKeyRepeatStates();
    public virtual IReadOnlyDictionary<Keys, InputCommandType> GetKeyMappingSnapshot() => Inner.GetKeyMappingSnapshot();
    public virtual IReadOnlyList<InputButtonState> ConsumePressedButtons() => Inner.ConsumePressedButtons();
    public virtual bool InjectButton(string buttonId, bool isPressed, float velocity = 1.0f) =>
        Inner.InjectButton(buttonId, isPressed, velocity);
    public virtual bool InjectMidiNote(int noteNumber, int velocity, bool isPressed) =>
        Inner.InjectMidiNote(noteNumber, velocity, isPressed);
    public virtual bool InjectMouseClick(int x, int y) => Inner.InjectMouseClick(x, y);
    public virtual void Dispose() => Inner.Dispose();
}
