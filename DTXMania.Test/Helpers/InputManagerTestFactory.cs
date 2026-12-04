using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Construction helpers for tests that need the real unified input manager with
/// isolated persistence, a fake/simulated MIDI backend and deterministic keyboard
/// samples instead of real hardware state.
/// </summary>
internal static class InputManagerTestFactory
{
    internal static ConfigManager CreateIsolatedConfigManager(
        string? databasePath = null,
        bool loadConfig = false)
    {
        databasePath ??= Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-input-tests",
            Guid.NewGuid().ToString("N"),
            "config.db");
        TestTempArtifactTracker.RegisterDirectory(Path.GetDirectoryName(databasePath)!);

        // Do not load by default: loading normalizes and creates the app-data System/song
        // directories. Input tests only need the in-memory defaults plus an isolated store
        // path; persistence tests opt into loading inside their own app-data sandbox.
        var configManager = new ConfigManager(databasePath);
        if (loadConfig)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
            configManager.LoadConfig();
        }
        return configManager;
    }

    internal static InputManager CreateRealInputManager(
        ConfigManager configManager,
        IMidiDeviceBackend? midiDeviceBackend = null,
        Func<KeyboardState>? keyboardStateProvider = null,
        Func<long>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(configManager);
        keyboardStateProvider ??= new ScriptedKeyboardStateProvider().GetState;
        return new InputManager(
            configManager,
            midiDeviceBackend ?? new TestMidiDeviceBackend(),
            keyboardStateProvider,
            clock);
    }

    internal static InputManager CreateIsolatedRealInputManager(
        out ConfigManager configManager,
        IMidiDeviceBackend? midiDeviceBackend = null,
        Func<KeyboardState>? keyboardStateProvider = null,
        Func<long>? clock = null)
    {
        configManager = CreateIsolatedConfigManager();
        return CreateRealInputManager(configManager, midiDeviceBackend, keyboardStateProvider, clock);
    }
}
