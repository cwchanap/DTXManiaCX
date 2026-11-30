using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Test.Input;

[Trait("Category", "Unit")]
public sealed class InputManagerLiveApplyTests
{
    [Fact]
    public void KeyBindingsChanged_ShouldReloadRuntimeDrumBindingsFromConfig()
    {
        var cm = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager();
        var input = DTXMania.Test.Helpers.InputManagerTestFactory.CreateRealInputManager(cm);

        try
        {
            var kb = new KeyBindings();
            kb.BindButton("Key.Z", 5);
            cm.SetKeyBindings(kb);

            // Runtime should reflect it WITHOUT manual reload
            Assert.Equal(5, input.KeyBindings.ButtonToLane["Key.Z"]);

            // Unidirectional invariant: the reload must NOT write back to Config.
            // Config still holds EXACTLY what SetKeyBindings wrote -- no mutation and no
            // extra keys leaked from the runtime's LoadDefaultBindings() overlay. The
            // reverse auto-save was removed in Task 2.3; this test now directly guards
            // the unidirectional Config -> runtime invariant.
            Assert.Equal(5, cm.Config.KeyBindings["Key.Z"]);
            Assert.Equal(kb.ButtonToLane.Count, cm.Config.KeyBindings.Count);

            // The reload runs LoadDefaultBindings() before re-applying config; a default
            // binding unrelated to our edit should survive at its default lane (Key.A -> 0).
            Assert.True(input.KeyBindings.ButtonToLane.ContainsKey("Key.A"));
            Assert.Equal(0, input.KeyBindings.ButtonToLane["Key.A"]);
        }
        finally
        {
            input.Dispose();
        }
    }

    [Fact]
    public void SystemKeyBindingsChanged_ShouldRebuildSystemMapFromConfig()
    {
        var cm = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager();
        var input = DTXMania.Test.Helpers.InputManagerTestFactory.CreateRealInputManager(cm);

        try
        {
            cm.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType> { [Keys.Z] = InputCommandType.MoveUp });

            var snapshot = input.GetKeyMappingSnapshot();
            Assert.Equal(InputCommandType.MoveUp, snapshot[Keys.Z]);
        }
        finally
        {
            input.Dispose();
        }
    }

    [Fact]
    public void RuntimeBindingMutation_ShouldNotWriteBackToConfig()
    {
        // Unidirectional invariant: Config is the single source of truth. Mutating the
        // RUNTIME KeyBindings directly must NOT persist back into Config (the old reverse
        // auto-save in InputManager.OnKeyBindingsChanged is gone). Config is written
        // only through ConfigManager.SetKeyBindings / explicit SaveKeyBindings calls.
        var cm = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager();
        var input = DTXMania.Test.Helpers.InputManagerTestFactory.CreateRealInputManager(cm);

        try
        {
            // Capture Config state before a direct runtime mutation
            var configCountBefore = cm.Config.KeyBindings.Count;

            // Mutate the RUNTIME key bindings directly (not via ConfigManager.SetKeyBindings)
            input.KeyBindings.BindButton("Key.Z", 5);

            // Prove the runtime mutation actually happened (so "Config unchanged" is meaningful)
            Assert.Equal(5, input.KeyBindings.ButtonToLane["Key.Z"]);

            // The reverse auto-save must NOT have fired -- Config is unchanged
            Assert.Equal(configCountBefore, cm.Config.KeyBindings.Count);
            Assert.False(cm.Config.KeyBindings.ContainsKey("Key.Z"));
        }
        finally
        {
            input.Dispose();
        }
    }
}
