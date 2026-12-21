using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Input;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Game.Lib.Config
{
    public interface IConfigManager
    {
        ConfigData Config { get; }

        /// <summary>
        /// Loads the configuration from the SQLite config database (the sole
        /// live store). A legacy Config.ini is never read; an invalid database
        /// fails loudly.
        /// </summary>
        void LoadConfig();

        /// <summary>
        /// Raised when the scroll-speed setting changes through the typed Set
        /// mutation path or AdjustScrollSpeed. Not raised by direct mutation of
        /// Config.ScrollSpeed or by LoadConfig.
        /// </summary>
        event EventHandler<ScrollSpeedChangedEventArgs>? ScrollSpeedChanged;

        /// <summary>
        /// Raised when drum key bindings change via SetKeyBindings.
        /// Not raised by LoadConfig.
        /// </summary>
        event EventHandler<EventArgs>? KeyBindingsChanged;

        /// <summary>
        /// Raised when system key bindings change via SetSystemKeyBindings.
        /// Not raised by LoadConfig.
        /// </summary>
        event EventHandler<EventArgs>? SystemKeyBindingsChanged;

        /// <summary>
        /// Raised after a validated song-root edit has been persisted successfully.
        /// </summary>
        event EventHandler<SongRootsChangedEventArgs>? SongRootsChanged
        {
            add { }
            remove { }
        }

        /// <summary>
        /// Validates, persists, and publishes an ordered song-root update. Existing
        /// interface implementations that do not own persisted song roots can opt out.
        /// </summary>
        SongRootUpdateResult SetSongRoots(IReadOnlyList<string> roots) =>
            throw new NotSupportedException(
                "This configuration manager does not support song-root updates.");

        /// <summary>
        /// The single typed mutation path for ordinary scalar settings:
        /// normalizes, compares, assigns only a changed value and marks a
        /// deferred save dirty. A changed scroll-speed edit raises
        /// ScrollSpeedChanged with old/new values; every other scalar edit is
        /// eventless. Equal normalized edits are no-ops. The eight
        /// persistence-only descriptors (skin/resolution/API) are not
        /// <see cref="ConfigSetting{T}"/> instances and cannot be supplied here.
        /// </summary>
        void Set<T>(ConfigSetting<T> setting, T value);

        /// <summary>
        /// Adjusts scroll speed by stepDelta * Step through the same typed Set
        /// mutation path used for ConfigSettings.ScrollSpeed.
        /// </summary>
        void AdjustScrollSpeed(int stepDelta);

        /// <summary>
        /// Writes <paramref name="keyBindings"/> into <see cref="Config"/>, marks the edit
        /// dirty for a deferred save, and raises <see cref="KeyBindingsChanged"/>.
        /// </summary>
        void SetKeyBindings(KeyBindings keyBindings);

        /// <summary>
        /// Writes <paramref name="workingBindings"/> into <see cref="Config"/>, marks the
        /// edit dirty for a deferred save, and raises <see cref="SystemKeyBindingsChanged"/>.
        /// </summary>
        void SetSystemKeyBindings(IReadOnlyDictionary<Keys, InputCommandType> workingBindings);

        /// <summary>Gets the MIDI minimum velocity threshold for a note. Missing notes default to 0.</summary>
        int GetMidiVelocityThreshold(int noteNumber);

        /// <summary>Sets a MIDI minimum velocity threshold, clamped to 0..127, and marks config dirty.</summary>
        void SetMidiVelocityThreshold(int noteNumber, int threshold);

        void SetAutoPlayLane(int lane, bool enabled) =>
            throw new NotSupportedException(
                "This configuration manager does not support per-lane AutoPlay updates.");

        void SetAllAutoPlayLanes(bool enabled) =>
            throw new NotSupportedException(
                "This configuration manager does not support per-lane AutoPlay updates.");

        /// <summary>Sets resolution (width x height) and marks a deferred save pending. No event raised.</summary>
        void SetResolution(int width, int height);

        /// <summary>
        /// Sets the skin path (<see cref="ConfigData.SkinPath"/>, the directory the resource
        /// manager loads skin assets from) and marks a deferred save pending. No event raised.
        /// No-op when the value is null/whitespace or unchanged.
        /// </summary>
        void SetSkinPath(string skinPath);

        /// <summary>
        /// True while a deferred save has not yet landed in the store (edited but never
        /// flushed, or a flush that failed and will be retried). In-memory values remain
        /// the truth meanwhile.
        /// </summary>
        bool HasPendingSave { get; }

        /// <summary>
        /// Flushes any deferred config changes to disk. Call this on stage exit
        /// or game shutdown to ensure pending writes are persisted.
        /// </summary>
        void FlushPendingSave();
    }
}
