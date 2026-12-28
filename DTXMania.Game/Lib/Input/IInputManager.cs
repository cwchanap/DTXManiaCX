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

        /// <summary>Whether a real or injected key is held now, however long it has been.</summary>
        bool IsKeyDown(int keyCode);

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

        /// <summary>
        /// Queues one left click at the given position in the 1280x720 virtual screen
        /// space. One queued click is delivered per <see cref="Update"/>; rejected
        /// after disposal or when the bounded backlog is full.
        /// </summary>
        bool InjectMouseClick(int x, int y);

        /// <summary>
        /// The injected (MCP/API) mouse click delivered during the most recent
        /// <see cref="Update"/>, or null. Coordinates are in the 1280x720 virtual
        /// screen space.
        /// </summary>
        (int X, int Y)? InjectedMouseClick { get; }

        bool MidiAvailable { get; }

        int ConnectedMidiDeviceCount { get; }

        IReadOnlyList<string> ConnectedMidiDeviceNames { get; }
    }
}
