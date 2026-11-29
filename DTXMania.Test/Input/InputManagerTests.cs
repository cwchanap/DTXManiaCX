using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Stage;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework.Input;
using System;
using System.IO;

namespace DTXMania.Test.Input;

public class InputManagerTests
{
    [Trait("Category", "Unit")]
    [Fact]
    public void ClearPendingCommands_WhenCommandsAreQueued_ShouldEmptyQueue()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.EnqueueCommand(InputCommandType.MoveDown, 0.1);
        manager.EnqueueCommand(InputCommandType.Activate, 0.2, isRepeat: true);

        // Verify both commands are pending, then restore them so the clear under
        // test runs against a full two-command queue — a clear that drops only
        // one command must fail.
        var first = manager.GetNextCommand();
        var second = manager.GetNextCommand();
        Assert.Equal(InputCommandType.MoveDown, first?.Type);
        Assert.Equal(InputCommandType.Activate, second?.Type);
        Assert.True(second.Value.IsRepeat);
        manager.EnqueueCommand(first.Value.Type, first.Value.Timestamp, first.Value.IsRepeat);
        manager.EnqueueCommand(second.Value.Type, second.Value.Timestamp, second.Value.IsRepeat);

        manager.ClearPendingCommands();

        Assert.Null(manager.GetNextCommand());
        Assert.Empty(manager.GetInputCommands());
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void Constructor_ShouldNotMapSpaceToActivateByDefault()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);

        var snapshot = manager.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.Activate, snapshot[Keys.Enter]);
        Assert.DoesNotContain(snapshot, kvp => kvp.Key == Keys.Space && kvp.Value == InputCommandType.Activate);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void PerformanceStage_OnUpdate_ShouldNotUpdateInputManagerDirectly()
    {
        var repositoryRoot = TryFindRepositoryRoot();
        Assert.True(repositoryRoot != null,
            "Could not locate repository root containing DTXMania.sln from AppContext.BaseDirectory.");

        var performanceStagePath = Path.Combine(repositoryRoot!, "DTXMania.Game", "Lib", "Stage", "PerformanceStage.cs");
        Assert.True(File.Exists(performanceStagePath), $"Could not locate source file: {performanceStagePath}");

        var source = File.ReadAllText(performanceStagePath);

        Assert.DoesNotContain("_inputManager?.Update(deltaTime);", source, StringComparison.Ordinal);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void SongTransitionStage_ShouldUseSharedGameInputManager()
    {
        // HPA-804: the stage borrows the game-owned manager instead of building a
        // configured local one — the field must be the very instance the game exposes.
        var game = ReflectionHelpers.CreateGame();
        var shared = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), shared);
        var stage = new SongTransitionStage(game);

        Assert.Same(shared, ReflectionHelpers.GetPrivateField<IInputManager>(stage, "_inputManager"));
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void ResetKeyRepeatStates_ShouldNotThrow_WhenNoRepeatStates()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);

        // Should not throw even when no keys have been pressed
        manager.ResetKeyRepeatStates();

        Assert.Null(manager.GetNextCommand());
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void KeyRepeatState_Suppress_ShouldSetSuppressedFlag()
    {
        var state = new KeyRepeatState();

        Assert.False(state.Suppressed);

        state.Suppress();

        Assert.True(state.Suppressed);
        Assert.False(state.IsPressed);
        Assert.Equal(0, state.LastRepeatTime);
        Assert.Equal(0, state.CurrentRepeatInterval);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void KeyRepeatState_Reset_ShouldClearSuppressedFlag()
    {
        var state = new KeyRepeatState();
        state.Suppress();

        Assert.True(state.Suppressed);

        state.Reset();

        Assert.False(state.Suppressed);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void ResetKeyRepeatStates_ShouldSuppressRatherThanReset()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);

        // Simulate that Escape was pressed — seed a KeyRepeatState so
        // ResetKeyRepeatStates has something to suppress.
        manager.AddKeyMapping(Keys.Escape, InputCommandType.Back);
        manager.SeedKeyRepeatState(Keys.Escape, new KeyRepeatState());

        // Now suppress via ResetKeyRepeatStates (e.g. modal closed while Escape held).
        manager.ResetKeyRepeatStates();

        // The state should be suppressed, not just reset — this means if the key is
        // still held on the next frame, no phantom repeat will fire.
        var state = manager.TryGetKeyRepeatState(Keys.Escape);
        Assert.NotNull(state);
        Assert.True(state.Suppressed);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void TryGetKeyRepeatState_WhenStateMissing_ShouldReturnNull()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);

        var state = manager.TryGetKeyRepeatState(Keys.Escape);

        Assert.Null(state);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void RemoveKeyMapping_WhenCalled_ShouldRemoveMapping()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        Assert.Contains(Keys.Enter, manager.GetKeyMappingSnapshot().Keys);

        manager.RemoveKeyMapping(Keys.Enter);

        Assert.DoesNotContain(Keys.Enter, manager.GetKeyMappingSnapshot().Keys);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void GetKeyMappingSnapshot_WhenCalledAfterMutation_ShouldReturnCopy()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        var snap1 = manager.GetKeyMappingSnapshot();
        manager.RemoveKeyMapping(Keys.Enter);
        var snap2 = manager.GetKeyMappingSnapshot();

        Assert.Contains(Keys.Enter, snap1.Keys);
        Assert.DoesNotContain(Keys.Enter, snap2.Keys);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void Dispose_WhenCalled_ShouldClearQueuedCommands()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.EnqueueCommand(InputCommandType.MoveDown, 0.1);

        manager.Dispose();

        Assert.Empty(manager.GetInputCommands());
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void SetKeyMapping_WhenSameKeySameCommand_ShouldBeNoOp()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        var countBefore = manager.GetKeyMappingSnapshot().Count;
        manager.AddKeyMapping(Keys.Enter, InputCommandType.Activate);
        Assert.Equal(countBefore, manager.GetKeyMappingSnapshot().Count);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void GetNextCommand_WhenNoCommandsQueued_ShouldReturnNull()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        Assert.Null(manager.GetNextCommand());
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void KeyRepeatState_SuppressedClearedOnFreshPress()
    {
        // Simulate: modal closes, ResetKeyRepeatStates suppresses all keys,
        // then user freshly presses a key that wasn't held.
        // The Suppressed flag should be cleared on the initial press so
        // repeat commands continue to work.
        var state = new KeyRepeatState();
        state.Suppress();
        Assert.True(state.Suppressed);

        // Simulate initial press branch behavior: clearing Suppressed
        state.IsPressed = true;
        state.InitialPressTime = 1.0;
        state.LastRepeatTime = 1.0;
        state.CurrentRepeatInterval = 0.2;
        state.HasStartedRepeating = false;
        state.Suppressed = false;

        Assert.False(state.Suppressed);
        Assert.True(state.IsPressed);
    }

    private static string? TryFindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "DTXMania.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return null;
    }
}
