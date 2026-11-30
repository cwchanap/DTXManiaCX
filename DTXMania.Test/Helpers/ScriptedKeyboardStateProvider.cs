using Microsoft.Xna.Framework.Input;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Deterministic keyboard-state source for real-input-manager tests. Tests mutate
/// the state between Update calls; each provider call returns one frame sample.
/// </summary>
internal sealed class ScriptedKeyboardStateProvider
{
    private KeyboardState _currentState;

    public ScriptedKeyboardStateProvider()
        : this(new KeyboardState())
    {
    }

    public ScriptedKeyboardStateProvider(KeyboardState initialState)
    {
        _currentState = initialState;
    }

    public int CallCount { get; private set; }

    public void SetState(KeyboardState state)
    {
        _currentState = state;
    }

    public KeyboardState GetState()
    {
        CallCount++;
        return _currentState;
    }
}
