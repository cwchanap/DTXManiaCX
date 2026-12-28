using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input.Midi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Game.Lib.Input
{
    /// <summary>
    /// Input command types for game navigation
    /// </summary>
    public enum InputCommandType
    {
        MoveUp,
        MoveDown,
        MoveLeft,
        MoveRight,
        Activate,
        Back,
        IncreaseScrollSpeed,
        DecreaseScrollSpeed,
        OpenSearch
    }

    /// <summary>
    /// Input command with timestamp for processing
    /// </summary>
    public struct InputCommand
    {
        public InputCommandType Type { get; set; }
        public double Timestamp { get; set; }
        public bool IsRepeat { get; set; }

        public InputCommand(InputCommandType type, double timestamp, bool isRepeat = false)
        {
            Type = type;
            Timestamp = timestamp;
            IsRepeat = isRepeat;
        }
    }

    /// <summary>
    /// Tracks the repeat state of a key for continuous input
    /// </summary>
    public class KeyRepeatState
    {
        public bool IsPressed { get; set; }
        public double LastRepeatTime { get; set; }
        public double CurrentRepeatInterval { get; set; }
        public bool HasStartedRepeating { get; set; }

        /// <summary>
        /// When true, the key is physically held but should not produce repeat commands.
        /// Set by <see cref="Suppress"/> when a modal/filter closes while a mapped key is held.
        /// Cleared by <see cref="Reset"/> when the key is physically released.
        /// </summary>
        public bool Suppressed { get; set; }

        public KeyRepeatState()
        {
            Reset();
        }

        /// <summary>
        /// Full reset — used when the key is physically released.
        /// Clears all state including suppression.
        /// </summary>
        public void Reset()
        {
            IsPressed = false;
            LastRepeatTime = 0;
            CurrentRepeatInterval = 0;
            HasStartedRepeating = false;
            Suppressed = false;
        }

        /// <summary>
        /// Suppress a held key without waiting for release.
        /// Zeroes timers and marks the state as suppressed so <c>UpdateKeyRepeatStates</c>
        /// skips it until the key is physically released.
        /// </summary>
        public void Suppress()
        {
            IsPressed = false;
            LastRepeatTime = 0;
            CurrentRepeatInterval = 0;
            HasStartedRepeating = false;
            Suppressed = true;
        }
    }

    /// <summary>
    /// The one game-owned input manager. It owns the keyboard/MIDI source set through
    /// <see cref="InputRouter"/>, system-command mapping and repeat queue, and externally
    /// injected input state.
    /// </summary>
    public class InputManager : IInputManager
    {
        private readonly ConfigManager _configManager;
        private readonly KeyBindings _keyBindings;
        private readonly InputRouter _inputRouter;
        private KeyboardInputSource? _keyboardInputSource;
        private MidiInputSource? _midiInputSource;
        private readonly IMidiNoteInjector? _midiNoteInjector;
        private readonly Func<long> _clock;

        private readonly ConcurrentQueue<ButtonState> _injectedButtonQueue = new();
        private readonly ConcurrentQueue<(int X, int Y)> _injectedMouseClickQueue = new();
        private readonly object _injectedInputSync = new();
        private readonly Dictionary<int, bool> _injectedKeysDown = new();
        private readonly HashSet<int> _previousInjectedKeysDown = new();
        private readonly ConcurrentQueue<int> _injectedPressEvents = new();
        private readonly HashSet<int> _injectedKeysPressedThisFrame = new();
        private readonly List<ButtonState> _pressedThisFrame = new();
        private (int X, int Y)? _injectedMouseClick;

        // System command mapping, queue and repeat state.
        private readonly Dictionary<Keys, InputCommandType> _keyMapping = new();
        private readonly Dictionary<Keys, KeyRepeatState> _keyRepeatStates = new();
        private readonly Queue<InputCommand> _inputCommandQueue = new();
        private readonly HashSet<InputCommandType> _injectedCommandsThisFrame = new();
        private readonly HashSet<InputCommandType> _padCommandsThisFrame = new();
        private double _currentTime;

        private double _lastDeviceScanTime;
        private volatile bool _disposed;

        internal const int MaxQueuedMouseClicks = 16;

        // NX key repeat (CCounter.tRepeatKey): the first repeat after 200 ms,
        // then one every 30 ms while the key stays down.
        private const double INITIAL_REPEAT_DELAY = 0.2; // 200ms
        private const double REPEAT_INTERVAL = 0.03;     // 30ms

        /// <summary>
        /// Raised when a lane is hit by a routed source or an accepted injected input.
        /// Injected inputs intentionally raise both press and release events, preserving
        /// the existing judgement/pad-feedback contract.
        /// </summary>
        public event EventHandler<LaneHitEventArgs>? OnLaneHit;

        /// <summary>
        /// Maps a drum-pad lane hit to a system command, or null to ignore it.
        /// BaseGame points this at <c>DrumPadSystemKeys</c> for the current stage.
        /// </summary>
        public Func<int, InputCommandType?>? PadCommandResolver { get; set; }

        public InputManager(ConfigManager configManager)
            : this(configManager, MidiDeviceBackendFactory.CreateDefault())
        {
        }

        /// <param name="clock">
        /// Stamps every input (MIDI on arrival, keys when polled or injected); defaults to
        /// <see cref="InputClock.Now"/>. Tests pass a fake to control hit times.
        /// </param>
        internal InputManager(
            ConfigManager configManager,
            IMidiDeviceBackend midiDeviceBackend,
            Func<KeyboardState>? keyboardStateProvider = null,
            Func<long>? clock = null)
        {
            _configManager = configManager ?? throw new ArgumentNullException(nameof(configManager));
            if (midiDeviceBackend is null)
                throw new ArgumentNullException(nameof(midiDeviceBackend));

            _keyBindings = new KeyBindings();
            _inputRouter = new InputRouter(_keyBindings);
            _midiNoteInjector = midiDeviceBackend as IMidiNoteInjector;
            _clock = clock ?? InputClock.Now;

            InitializeDefaultKeyMapping();
            _configManager.LoadKeyBindings(_keyBindings);
            _configManager.LoadSystemKeyBindings(this);

            _inputRouter.OnLaneHit += OnInputRouterLaneHit;
            _inputRouter.OnButtonPressed += OnInputRouterButtonPressed;

            InitializeInputSources(midiDeviceBackend, keyboardStateProvider);

            _configManager.KeyBindingsChanged += OnConfigKeyBindingsChanged;
            _configManager.SystemKeyBindingsChanged += OnConfigSystemKeyBindingsChanged;
        }

        /// <summary>
        /// Creates an input manager whose timestamps use the supplied clock (render
        /// mode supplies the fixed frame clock so hits, judgement and stage time share
        /// one time domain). Live play keeps the default real-time clock.
        /// </summary>
        internal InputManager(ConfigManager configManager, Func<long> clock)
            : this(configManager, MidiDeviceBackendFactory.CreateDefault(), clock: RequireClock(clock))
        {
        }

        // Validated in the initializer so a null clock throws before the
        // delegated constructor creates the MIDI backend or subscribes to the
        // config events (which would retain an unreachable instance).
        private static Func<long> RequireClock(Func<long> clock) =>
            clock ?? throw new ArgumentNullException(nameof(clock));

        public KeyBindings KeyBindings => _keyBindings;

        /// <summary>
        /// Key codes currently held by injected (MCP/API) input. Read-only live view; not consumed.
        /// </summary>
        public IReadOnlyCollection<int> InjectedKeysDown => _injectedKeysDown.Keys;

        /// <summary>
        /// Key codes that received an injected press during the most recent Update(), including
        /// keys whose release was processed in the same frame. Read-only view; not consumed.
        /// </summary>
        public IReadOnlyCollection<int> InjectedKeysPressedThisFrame => _injectedKeysPressedThisFrame;

        /// <summary>
        /// The injected (MCP/API) mouse click delivered during the most recent Update(), or null.
        /// Read-only view; consumed by stages, not by the input pipeline.
        /// </summary>
        public (int X, int Y)? InjectedMouseClick => _injectedMouseClick;

        public bool MidiAvailable => _midiInputSource?.IsAvailable ?? false;

        public int ConnectedMidiDeviceCount => _midiInputSource?.DeviceCount ?? 0;

        public IReadOnlyList<string> ConnectedMidiDeviceNames =>
            _midiInputSource?.DeviceNames ?? Array.Empty<string>();

        private void InitializeDefaultKeyMapping()
        {
            _keyMapping[Keys.Up] = InputCommandType.MoveUp;
            _keyMapping[Keys.Down] = InputCommandType.MoveDown;
            _keyMapping[Keys.Left] = InputCommandType.MoveLeft;
            _keyMapping[Keys.Right] = InputCommandType.MoveRight;
            _keyMapping[Keys.Enter] = InputCommandType.Activate;
            _keyMapping[Keys.Escape] = InputCommandType.Back;
            _keyMapping[Keys.PageUp] = InputCommandType.IncreaseScrollSpeed;
            _keyMapping[Keys.PageDown] = InputCommandType.DecreaseScrollSpeed;
        }

        private void InitializeInputSources(
            IMidiDeviceBackend midiDeviceBackend,
            Func<KeyboardState>? keyboardStateProvider)
        {
            _keyboardInputSource = new KeyboardInputSource(keyboardStateProvider, _clock);
            _inputRouter.AddInputSource(_keyboardInputSource);

            _midiInputSource = new MidiInputSource(
                midiDeviceBackend,
                noteNumber => _configManager.GetMidiVelocityThreshold(noteNumber),
                clock: _clock);
            _inputRouter.AddInputSource(_midiInputSource);
            _inputRouter.Initialize();
        }

        public virtual void Update(double deltaTime = 0)
        {
            if (_disposed)
                return;

            _injectedCommandsThisFrame.Clear();
            _padCommandsThisFrame.Clear();
            _pressedThisFrame.Clear();

            // Accepted injected input is delivered before routed source events. The keyboard
            // source then advances its single physical sample for this frame, and every later
            // physical-edge decision uses that same pair.
            ProcessInjectedInputs();
            _inputRouter.Update();

            if (deltaTime > 0)
                CheckForDeviceChanges(deltaTime);

            _currentTime += deltaTime;
            var currentKeyboardState = _keyboardInputSource?.CurrentState ?? default;
            var previousKeyboardState = _keyboardInputSource?.PreviousState ?? default;
            UpdateKeyRepeatStates(currentKeyboardState, previousKeyboardState);
            DispatchInjectedCommands(currentKeyboardState);
        }

        private void CheckForDeviceChanges(double deltaTime)
        {
            _lastDeviceScanTime += deltaTime * 1000.0;

            if (_lastDeviceScanTime >= GameConstants.Input.DeviceScanIntervalMs)
            {
                _lastDeviceScanTime = 0.0;
                _midiInputSource?.RefreshDevices();
            }
        }

        private void ProcessInjectedInputs()
        {
            while (_injectedPressEvents.TryDequeue(out _)) { }
            _injectedKeysPressedThisFrame.Clear();

            // One injected click is delivered per update; the previous delivery dies
            // here so a click is visible for exactly one update.
            _injectedMouseClick = null;
            if (_injectedMouseClickQueue.TryDequeue(out var mouseClick))
                _injectedMouseClick = mouseClick;

            _previousInjectedKeysDown.Clear();
            foreach (var keyCode in _injectedKeysDown.Keys)
                _previousInjectedKeysDown.Add(keyCode);

            while (_injectedButtonQueue.TryDequeue(out var injected))
            {
                if (injected.IsPressed)
                    _pressedThisFrame.Add(injected);

                var lane = _keyBindings.GetLane(injected.Id);
                if (lane >= 0)
                    RaiseLaneHit(lane, injected);

                if (TryGetKeyCode(injected.Id, out var keyCode))
                {
                    if (injected.IsPressed)
                    {
                        _injectedKeysDown[keyCode] = true;
                        _injectedPressEvents.Enqueue(keyCode);
                        _injectedKeysPressedThisFrame.Add(keyCode);
                    }
                    else
                    {
                        _injectedKeysDown.Remove(keyCode);
                    }
                }
            }
        }

        private void DispatchInjectedCommands(KeyboardState hardwareKeyboardState)
        {
            while (_injectedPressEvents.TryDequeue(out var keyCode))
            {
                var key = (Keys)keyCode;
                if (!_keyMapping.TryGetValue(key, out var commandType))
                    continue;

                if (hardwareKeyboardState.IsKeyDown(key))
                    continue;

                _injectedCommandsThisFrame.Add(commandType);
                _inputCommandQueue.Enqueue(new InputCommand(commandType, _currentTime, false));
            }
        }

        private void RaiseLaneHit(int lane, ButtonState button)
        {
            RaiseLaneHit(new LaneHitEventArgs(lane, button));
        }

        private void RaiseLaneHit(LaneHitEventArgs args)
        {
            // Keyboard drum keys keep their letters; only real pads act as system keys.
            if (args.Button.IsPressed &&
                !KeyBindings.IsKeyboardButtonId(args.Button.Id) &&
                PadCommandResolver?.Invoke(args.Lane) is { } command)
            {
                _injectedCommandsThisFrame.Add(command);
                _padCommandsThisFrame.Add(command);
                _inputCommandQueue.Enqueue(new InputCommand(command, _currentTime, false));
            }

            OnLaneHit?.Invoke(this, args);
        }

        private void OnInputRouterLaneHit(object? sender, LaneHitEventArgs e)
        {
            RaiseLaneHit(e);
        }

        private void OnInputRouterButtonPressed(object? sender, ButtonState button)
        {
            _pressedThisFrame.Add(button);
        }

        private void OnConfigKeyBindingsChanged(object? sender, EventArgs e)
        {
            _configManager.LoadKeyBindings(_keyBindings);
        }

        private void OnConfigSystemKeyBindingsChanged(object? sender, EventArgs e)
        {
            _configManager.LoadSystemKeyBindings(this);
        }

        /// <summary>
        /// Check if a specific InputCommandType was just triggered
        /// </summary>
        public virtual bool IsCommandPressed(InputCommandType command)
        {
            if (_injectedCommandsThisFrame.Contains(command))
                return true;

            var currentKeyboardState = _keyboardInputSource?.CurrentState ?? default;
            var previousKeyboardState = _keyboardInputSource?.PreviousState ?? default;
            foreach (var kvp in _keyMapping)
            {
                if (kvp.Value == command)
                {
                    var key = kvp.Key;
                    if (currentKeyboardState.IsKeyDown(key) && !previousKeyboardState.IsKeyDown(key))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True when a drum pad (not a key) raised this command this frame. Pads never type
        /// text, so text fields can still accept them while ignoring remapped keys.
        /// </summary>
        public bool IsPadCommandPressed(InputCommandType command) => _padCommandsThisFrame.Contains(command);

        /// <summary>
        /// Gets all queued input commands and clears the queue.
        /// </summary>
        public Queue<InputCommand> GetInputCommands()
        {
            var commands = new Queue<InputCommand>(_inputCommandQueue);
            _inputCommandQueue.Clear();
            return commands;
        }

        /// <summary>
        /// Gets the next input command from the queue, if any.
        /// </summary>
        public InputCommand? GetNextCommand()
        {
            return _inputCommandQueue.Count > 0 ? _inputCommandQueue.Dequeue() : null;
        }

        /// <summary>
        /// Clears queued commands, transient command provenance and all pending injected input.
        /// </summary>
        public virtual void ClearPendingCommands()
        {
            _inputCommandQueue.Clear();
            _injectedCommandsThisFrame.Clear();
            _padCommandsThisFrame.Clear();
            ClearInjectedState();
        }

        /// <summary>
        /// Suppresses all held keys so they will not produce repeat commands on the next frame.
        /// </summary>
        public virtual void ResetKeyRepeatStates()
        {
            foreach (var state in _keyRepeatStates.Values)
                state.Suppress();
        }

        /// <summary>
        /// Checks the merged physical/injected-held rising edge used by raw-key shortcuts.
        /// </summary>
        public virtual bool IsKeyPressed(int keyCode)
        {
            var previousPressed = (_keyboardInputSource?.PreviousState.IsKeyDown((Keys)keyCode) ?? false) ||
                _previousInjectedKeysDown.Contains(keyCode);
            return IsKeyDown(keyCode) && !previousPressed;
        }

        public bool IsKeyDown(int keyCode) =>
            (_keyboardInputSource?.CurrentState.IsKeyDown((Keys)keyCode) ?? false) ||
            _injectedKeysDown.ContainsKey(keyCode);

        public virtual bool IsBackActionTriggered()
        {
            return IsCommandPressed(InputCommandType.Back);
        }

        internal void AddKeyMapping(Keys key, InputCommandType command)
        {
            _keyMapping[key] = command;
        }

        internal void RemoveKeyMapping(Keys key)
        {
            _keyMapping.Remove(key);
        }

        public IReadOnlyDictionary<Keys, InputCommandType> GetKeyMappingSnapshot()
        {
            return new Dictionary<Keys, InputCommandType>(_keyMapping);
        }

        /// <summary>
        /// Drains and returns the buttons that transitioned to pressed during the most recent
        /// Update(), from routed sources plus injected inputs. The buffer is cleared, so a
        /// second call in the same frame returns empty.
        /// </summary>
        public IReadOnlyList<ButtonState> ConsumePressedButtons()
        {
            var snapshot = _pressedThisFrame.ToArray();
            _pressedThisFrame.Clear();
            return snapshot;
        }

        public bool InjectButton(string buttonId, bool isPressed, float velocity = 1.0f)
        {
            lock (_injectedInputSync)
            {
                if (_disposed || string.IsNullOrWhiteSpace(buttonId))
                    return false;

                bool hasLaneMapping = _keyBindings.GetLane(buttonId) >= 0;
                bool isKeyCode = TryGetKeyCode(buttonId, out _);
                if (!hasLaneMapping && !isKeyCode)
                    return false;

                velocity = Math.Clamp(velocity, 0.0f, 1.0f);
                _injectedButtonQueue.Enqueue(new ButtonState(buttonId, isPressed, velocity, _clock()));
                return true;
            }
        }

        public bool InjectMouseClick(int x, int y)
        {
            lock (_injectedInputSync)
            {
                if (_disposed || _injectedMouseClickQueue.Count >= MaxQueuedMouseClicks)
                    return false;

                _injectedMouseClickQueue.Enqueue((x, y));
                return true;
            }
        }

        public bool InjectMidiNote(int noteNumber, int velocity, bool isPressed)
        {
            lock (_injectedInputSync)
            {
                if (_disposed)
                    return false;

                return _midiNoteInjector?.TryInjectNote(noteNumber, velocity, isPressed) == true;
            }
        }

        private void ClearInjectedState()
        {
            // One monitor covers both injection paths and the boundary reset, so input
            // racing a stage handoff lands either before the whole clear or after it.
            lock (_injectedInputSync)
            {
                while (_injectedButtonQueue.TryDequeue(out _)) { }
                while (_injectedMouseClickQueue.TryDequeue(out _)) { }
                _injectedMouseClick = null;
                _injectedKeysDown.Clear();
                // _previousInjectedKeysDown is retained: it is the last completed
                // frame's held snapshot and must survive until the next Update
                // rebuilds it, or IsKeyPressed would report a manufactured edge.
                while (_injectedPressEvents.TryDequeue(out _)) { }
                _injectedKeysPressedThisFrame.Clear();
                _pressedThisFrame.Clear();
                _midiInputSource?.ClearInjectedNotes();
            }
        }

        /// <summary>
        /// Like NX, only Up/Down repeat while held; every other command (Enter,
        /// Esc, Left/Right, scroll speed) acts once per press.
        /// </summary>
        private static bool RepeatsWhileHeld(InputCommandType commandType) =>
            commandType is InputCommandType.MoveUp or InputCommandType.MoveDown;

        private void UpdateKeyRepeatStates(KeyboardState currentKeyboardState, KeyboardState previousKeyboardState)
        {
            foreach (var kvp in _keyMapping)
            {
                var key = kvp.Key;
                var commandType = kvp.Value;

                if (!_keyRepeatStates.ContainsKey(key))
                    _keyRepeatStates[key] = new KeyRepeatState();

                var state = _keyRepeatStates[key];
                bool isCurrentlyPressed = currentKeyboardState.IsKeyDown(key);
                bool wasPressed = previousKeyboardState.IsKeyDown(key);

                if (isCurrentlyPressed && !wasPressed)
                {
                    state.IsPressed = true;
                    state.LastRepeatTime = _currentTime;
                    state.CurrentRepeatInterval = INITIAL_REPEAT_DELAY;
                    state.HasStartedRepeating = false;
                    state.Suppressed = false;

                    _inputCommandQueue.Enqueue(new InputCommand(commandType, _currentTime, false));
                }
                else if (isCurrentlyPressed && wasPressed)
                {
                    // Only a real rising edge arms repeats. This also prevents keys held
                    // since initialization from emitting a phantom repeat at interval zero.
                    if (!state.IsPressed || state.Suppressed || !RepeatsWhileHeld(commandType))
                        continue;

                    double timeSinceLastRepeat = _currentTime - state.LastRepeatTime;

                    if (timeSinceLastRepeat >= state.CurrentRepeatInterval)
                    {
                        state.LastRepeatTime = _currentTime;
                        state.HasStartedRepeating = true;
                        state.CurrentRepeatInterval = REPEAT_INTERVAL;

                        _inputCommandQueue.Enqueue(new InputCommand(commandType, _currentTime, true));
                    }
                }
                else if (!isCurrentlyPressed && wasPressed)
                {
                    state.Reset();
                }
            }
        }

        private static bool TryGetKeyCode(string buttonId, out int keyCode)
        {
            const string prefix = "Key.";
            if (buttonId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var keyName = buttonId.Substring(prefix.Length);
                if (Enum.TryParse<Keys>(keyName, true, out var key))
                {
                    keyCode = (int)key;
                    return true;
                }
            }

            keyCode = default;
            return false;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;

            // Reject injected input before device teardown starts; even if a
            // source throws during Dispose, later injection attempts stay rejected.
            _disposed = true;

            if (disposing)
            {
                ClearInjectedState();
                _pressedThisFrame.Clear();
                _inputCommandQueue.Clear();
                _keyRepeatStates.Clear();
                _injectedCommandsThisFrame.Clear();
                _padCommandsThisFrame.Clear();

                _configManager.KeyBindingsChanged -= OnConfigKeyBindingsChanged;
                _configManager.SystemKeyBindingsChanged -= OnConfigSystemKeyBindingsChanged;
                _inputRouter.OnLaneHit -= OnInputRouterLaneHit;
                _inputRouter.OnButtonPressed -= OnInputRouterButtonPressed;

                // InputRouter owns disposal of every registered input source.
                _inputRouter.Dispose();
                _keyboardInputSource = null;
                _previousInjectedKeysDown.Clear();
                _midiInputSource = null;
            }
        }
    }
}
