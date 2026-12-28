using DTXMania.Game.Lib.Input;
using Microsoft.Xna.Framework.Input;
using InputButtonState = DTXMania.Game.Lib.Input.ButtonState;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Shared interface-level input fake for stage and panel tests. It exposes the
/// configurable state those tests need without subclassing the concrete runtime
/// owner or emulating its repeat/MIDI algorithms.
/// </summary>
public class FakeInputManager : IInputManager
{
    private readonly Dictionary<Keys, bool> _currentKeyStates = new();
    private readonly Dictionary<Keys, bool> _previousKeyStates = new();
    private readonly Dictionary<InputCommandType, bool> _commandStates = new();
    private readonly Dictionary<InputCommandType, bool> _padCommandStates = new();
    private readonly Queue<InputCommand> _commands = new();
    private readonly Queue<InputButtonState> _pendingInjectedButtons = new();
    private readonly List<InputButtonState> _pressedButtons = new();
    private readonly Dictionary<Keys, InputCommandType> _keyMapping = new();
    private readonly HashSet<int> _injectedKeysDown = new();
    private readonly HashSet<int> _injectedKeysPressedThisFrame = new();
    private readonly Queue<(int X, int Y)> _pendingInjectedMouseClicks = new();
    private (int X, int Y)? _injectedMouseClick;

    public FakeInputManager()
    {
        KeyBindings = new KeyBindings();
        ResetKeyMappingToDefaults();
    }

    public event EventHandler<LaneHitEventArgs>? OnLaneHit;

    public KeyBindings KeyBindings { get; }

    public int UpdateCallCount { get; private set; }
    public bool UpdateCalled => UpdateCallCount > 0;
    public double LastUpdateDeltaTime { get; private set; }
    public int ClearPendingCommandsCallCount { get; private set; }
    public int ResetKeyRepeatStatesCallCount { get; private set; }
    public int DisposeCount { get; private set; }
    public bool Disposed => DisposeCount > 0;

    public bool MidiAvailable { get; set; }
    public int ConnectedMidiDeviceCount { get; set; }
    public IReadOnlyList<string> ConnectedMidiDeviceNames { get; set; } = Array.Empty<string>();

    public List<(string ButtonId, bool IsPressed, float Velocity)> InjectedButtonCalls { get; } = new();
    public List<(int NoteNumber, int Velocity, bool IsPressed)> InjectedMidiNoteCalls { get; } = new();
    public List<(int X, int Y)> InjectedMouseClickCalls { get; } = new();
    public bool InjectButtonResult { get; set; } = true;
    public bool InjectMidiNoteResult { get; set; }
    public bool ActivatePressed { get; set; }
    private bool _backTriggered;

    public IReadOnlyCollection<int> InjectedKeysDown => _injectedKeysDown;
    public IReadOnlyCollection<int> InjectedKeysPressedThisFrame => _injectedKeysPressedThisFrame;
    public (int X, int Y)? InjectedMouseClick => _injectedMouseClick;

    public virtual void Update(double deltaTime = 0.016)
    {
        if (Disposed)
            return;

        UpdateCallCount++;
        LastUpdateDeltaTime = deltaTime;
        _injectedKeysPressedThisFrame.Clear();

        // One queued click is delivered per update; the previous delivery dies here.
        _injectedMouseClick = null;
        if (_pendingInjectedMouseClicks.Count > 0)
            _injectedMouseClick = _pendingInjectedMouseClicks.Dequeue();

        while (_pendingInjectedButtons.Count > 0)
        {
            var button = _pendingInjectedButtons.Dequeue();
            if (button.IsPressed)
                _pressedButtons.Add(button);

            if (TryParseKeyButton(button.Id, out var keyCode))
            {
                if (button.IsPressed)
                {
                    _injectedKeysDown.Add(keyCode);
                    _injectedKeysPressedThisFrame.Add(keyCode);
                }
                else
                {
                    _injectedKeysDown.Remove(keyCode);
                }
            }
        }
    }

    private static bool TryParseKeyButton(string buttonId, out int keyCode)
    {
        keyCode = 0;
        if (!buttonId.StartsWith("Key.", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Enum.TryParse<Keys>(buttonId[4..], ignoreCase: true, out var key))
            return false;
        keyCode = (int)key;
        return true;
    }

    public void SetKeyState(Keys key, bool isPressed)
    {
        _previousKeyStates[key] = _currentKeyStates.TryGetValue(key, out var previous) && previous;
        _currentKeyStates[key] = isPressed;
    }

    public void SetKeyPressed(Keys key, bool isPressed)
    {
        if (isPressed)
        {
            _previousKeyStates[key] = false;
            _currentKeyStates[key] = true;
        }
        else
        {
            SetKeyState(key, false);
        }
    }

    public void UpdateKeyStates()
    {
        _previousKeyStates.Clear();
        foreach (var kvp in _currentKeyStates)
            _previousKeyStates[kvp.Key] = kvp.Value;
    }

    public void SimulateKeyPressSequence(Keys key)
    {
        SetKeyPressed(key, true);
        UpdateKeyStates();
        SetKeyPressed(key, false);
    }

    public virtual bool IsKeyPressed(int keyCode)
    {
        var key = (Keys)keyCode;
        var currentPressed = _currentKeyStates.TryGetValue(key, out var current) && current;
        var previousPressed = _previousKeyStates.TryGetValue(key, out var previous) && previous;
        return currentPressed && !previousPressed;
    }

    public bool IsKeyDown(int keyCode) =>
        _injectedKeysDown.Contains(keyCode)
        || (_currentKeyStates.TryGetValue((Keys)keyCode, out var isDown) && isDown);

    public void SetCommandPressed(InputCommandType command, bool isPressed)
    {
        _commandStates[command] = isPressed;
    }

    public virtual bool IsCommandPressed(InputCommandType commandType)
    {
        return (commandType == InputCommandType.Activate && ActivatePressed)
            || (_commandStates.TryGetValue(commandType, out var pressed) && pressed);
    }


    public void SetPressedCommand(InputCommandType command)
    {
        SetCommandPressed(command, true);
    }

    public void SetPressedKey(Keys key)
    {
        SetKeyPressed(key, true);
    }

    public void SetBackTriggered(bool value)
    {
        _backTriggered = value;
    }

    public void SetPadCommandPressed(InputCommandType command, bool isPressed)
    {
        _padCommandStates[command] = isPressed;
    }

    public virtual bool IsPadCommandPressed(InputCommandType commandType)
    {
        return _padCommandStates.TryGetValue(commandType, out var pressed) && pressed;
    }

    public virtual bool IsBackActionTriggered()
    {
        return _backTriggered || IsCommandPressed(InputCommandType.Back);
    }

    public void QueueCommand(InputCommand command)
    {
        _commands.Enqueue(command);
    }

    public void QueueCommand(InputCommandType commandType, bool isRepeat = false)
    {
        QueueCommand(new InputCommand(commandType, 0, isRepeat));
    }

    protected void EnqueueCommand(InputCommandType commandType, bool isRepeat = false)
    {
        QueueCommand(commandType, isRepeat);
    }

    protected void EnqueueCommand(InputCommand command)
    {
        QueueCommand(command);
    }

    public InputCommand? GetNextCommand()
    {
        return _commands.Count > 0 ? _commands.Dequeue() : null;
    }

    public Queue<InputCommand> GetInputCommands()
    {
        var snapshot = new Queue<InputCommand>(_commands);
        _commands.Clear();
        return snapshot;
    }

    public virtual void ClearPendingCommands()
    {
        ClearPendingCommandsCallCount++;
        _commands.Clear();
        _padCommandStates.Clear();
        while (_pendingInjectedButtons.Count > 0)
            _pendingInjectedButtons.Dequeue();
        while (_pendingInjectedMouseClicks.Count > 0)
            _pendingInjectedMouseClicks.Dequeue();
        _injectedMouseClick = null;
        _pressedButtons.Clear();
        _injectedKeysDown.Clear();
        _injectedKeysPressedThisFrame.Clear();
    }

    public virtual void ResetKeyRepeatStates()
    {
        ResetKeyRepeatStatesCallCount++;
    }

    public IReadOnlyDictionary<Keys, InputCommandType> GetKeyMappingSnapshot()
    {
        return new Dictionary<Keys, InputCommandType>(_keyMapping);
    }

    public void ResetKeyMappingToDefaults()
    {
        _keyMapping.Clear();
        _keyMapping[Keys.Up] = InputCommandType.MoveUp;
        _keyMapping[Keys.Down] = InputCommandType.MoveDown;
        _keyMapping[Keys.Left] = InputCommandType.MoveLeft;
        _keyMapping[Keys.Right] = InputCommandType.MoveRight;
        _keyMapping[Keys.Enter] = InputCommandType.Activate;
        _keyMapping[Keys.Escape] = InputCommandType.Back;
        _keyMapping[Keys.PageUp] = InputCommandType.IncreaseScrollSpeed;
        _keyMapping[Keys.PageDown] = InputCommandType.DecreaseScrollSpeed;
    }

    public void SetKeyMapping(Keys key, InputCommandType command)
    {
        _keyMapping[key] = command;
    }

    public void RemoveKeyMapping(Keys key)
    {
        _keyMapping.Remove(key);
    }

    public void QueuePressedButton(InputButtonState button)
    {
        _pressedButtons.Add(button);
    }

    public IReadOnlyList<InputButtonState> ConsumePressedButtons()
    {
        var snapshot = _pressedButtons.ToArray();
        _pressedButtons.Clear();
        return snapshot;
    }

    public void SetInjectedKeyDown(int keyCode, bool isDown)
    {
        if (isDown)
            _injectedKeysDown.Add(keyCode);
        else
            _injectedKeysDown.Remove(keyCode);
    }

    public void SetInjectedKeyPressedThisFrame(int keyCode, bool pressed = true)
    {
        if (pressed)
            _injectedKeysPressedThisFrame.Add(keyCode);
        else
            _injectedKeysPressedThisFrame.Remove(keyCode);
    }

    public bool InjectButton(string buttonId, bool isPressed, float velocity = 1.0f)
    {
        if (Disposed)
            return false;

        InjectedButtonCalls.Add((buttonId, isPressed, velocity));
        if (InjectButtonResult)
            _pendingInjectedButtons.Enqueue(new InputButtonState(buttonId, isPressed, velocity));
        return InjectButtonResult;
    }

    public bool InjectMidiNote(int noteNumber, int velocity, bool isPressed)
    {
        if (Disposed)
            return false;

        InjectedMidiNoteCalls.Add((noteNumber, velocity, isPressed));
        return InjectMidiNoteResult;
    }

    public bool InjectMouseClick(int x, int y)
    {
        if (Disposed)
            return false;

        InjectedMouseClickCalls.Add((x, y));
        _pendingInjectedMouseClicks.Enqueue((x, y));
        return true;
    }

    public void TriggerLaneHit(int lane)
    {
        TriggerLaneHit(lane, true);
    }

    public void TriggerLaneHit(int lane, bool isPressed)
    {
        var button = new InputButtonState($"Fake.{lane}", isPressed, isPressed ? 1.0f : 0.0f);
        OnLaneHit?.Invoke(this, new LaneHitEventArgs(lane, button));
    }

    public void TriggerLaneHit(int lane, InputButtonState button)
    {
        OnLaneHit?.Invoke(this, new LaneHitEventArgs(lane, button));
    }

    public void TriggerLaneHitFromKey(Keys key)
    {
        var buttonId = KeyBindings.CreateKeyButtonId(key);
        var lane = KeyBindings.GetLane(buttonId);
        if (lane >= 0)
            TriggerLaneHit(lane, new InputButtonState(buttonId, true, 1.0f));
    }

    public void Dispose()
    {
        Dispose(true);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            DisposeCount++;
    }
}
