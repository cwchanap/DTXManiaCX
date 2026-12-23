using Microsoft.Xna.Framework.Input;

namespace DTXMania.Test.Helpers;

/// <summary>
/// MouseState frames for the stage mouse-sampling seam (HPA-1165): tests feed
/// released/pressed frames through the stage's mouseStateProvider so no test
/// depends on the host cursor. Only the left button is ever modelled.
/// </summary>
public static class TestMouseStates
{
    public static MouseState At(int x, int y, bool pressed) => new(
        x, y, 0,
        pressed ? ButtonState.Pressed : ButtonState.Released,
        ButtonState.Released,
        ButtonState.Released,
        ButtonState.Released,
        ButtonState.Released);
}
