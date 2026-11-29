#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Game.Lib.Input
{
    /// <summary>
    /// Live input management surface exposed to stages, gameplay and the external Game API.
    /// </summary>
    public interface IInputManager : IDisposable
    {
        void Update(double deltaTime);

        bool IsKeyPressed(int keyCode);

        bool IsCommandPressed(InputCommandType commandType);

        bool IsPadCommandPressed(InputCommandType commandType);

        bool IsBackActionTriggered();

        InputCommand? GetNextCommand();

        Queue<InputCommand> GetInputCommands();

        void ClearPendingCommands();

        void ResetKeyRepeatStates();

        IReadOnlyDictionary<Keys, InputCommandType> GetKeyMappingSnapshot();

        event EventHandler<LaneHitEventArgs>? OnLaneHit;

        KeyBindings KeyBindings { get; }

        IReadOnlyList<ButtonState> ConsumePressedButtons();

        IReadOnlyCollection<int> InjectedKeysDown { get; }

        IReadOnlyCollection<int> InjectedKeysPressedThisFrame { get; }

        bool InjectButton(string buttonId, bool isPressed, float velocity = 1.0f);

        bool InjectMidiNote(int noteNumber, int velocity, bool isPressed);

        bool MidiAvailable { get; }

        int ConnectedMidiDeviceCount { get; }

        IReadOnlyList<string> ConnectedMidiDeviceNames { get; }
    }
}
