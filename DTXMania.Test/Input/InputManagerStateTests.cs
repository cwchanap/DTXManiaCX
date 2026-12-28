using System.Linq;
using DTXMania.Game.Lib.Input;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Test.Input;

[Trait("Category", "Unit")]
public class InputManagerStateTests
{
    [Fact]
    public void Update_ShouldSampleKeyboardProviderExactlyOncePerUpdate()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        Assert.Equal(1, keyboard.CallCount); // Initialize seeds the physical pair once.

        for (int i = 0; i < 3; i++)
        {
            manager.Update(0.016);
            Assert.Equal(i + 2, keyboard.CallCount);
            Assert.Empty(manager.GetInputCommands());
            Assert.Empty(manager.ConsumePressedButtons());
            Assert.False(manager.IsKeyPressed((int)Keys.Enter));
            Assert.False(manager.IsCommandPressed(InputCommandType.Activate));
        }
    }

    [Fact]
    public void IsKeyDown_ShouldLastAsLongAsARealOrInjectedKeyIsHeld()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);
        bool IsDownAfterUpdate()
        {
            manager.Update(0.016);
            return manager.IsKeyDown((int)Keys.E);
        }

        Assert.False(IsDownAfterUpdate());
        keyboard.SetState(new KeyboardState(Keys.E));
        Assert.True(IsDownAfterUpdate());
        Assert.True(IsDownAfterUpdate());
        keyboard.SetState(new KeyboardState());
        Assert.False(IsDownAfterUpdate());

        manager.InjectButton("Key.E", true);
        Assert.True(IsDownAfterUpdate());
        Assert.True(IsDownAfterUpdate());
        manager.InjectButton("Key.E", false);
        Assert.False(IsDownAfterUpdate());
    }

    [Fact]
    public void Update_WhenPhysicalKeyTransitionsDown_ShouldQueueCommandAndExposeRawEdge()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        keyboard.SetState(new KeyboardState(Keys.Enter));
        manager.Update(0.016);

        Assert.True(manager.IsKeyPressed((int)Keys.Enter));
        Assert.True(manager.IsCommandPressed(InputCommandType.Activate));
        var command = Assert.Single(manager.GetInputCommands());
        Assert.Equal(InputCommandType.Activate, command.Type);
        Assert.False(command.IsRepeat);
    }

    [Fact]
    public void Update_WhenMappedKeyIsHeldAtInitialization_ShouldSuppressEdgesUntilReleaseAndRepress()
    {
        var held = new KeyboardState(Keys.Enter, Keys.A);
        var keyboard = new ScriptedKeyboardStateProvider(held);
        using var manager = CreateManager(keyboard);
        var laneHits = new List<LaneHitEventArgs>();
        manager.OnLaneHit += (_, args) => laneHits.Add(args);

        // Enter is command-mapped and A is lane-bound. Both are held before the
        // source initializes, so neither may produce an edge even past repeat delay.
        for (int i = 0; i < 3; i++)
        {
            manager.Update(0.3);
            Assert.Equal(i + 2, keyboard.CallCount);
            Assert.Empty(manager.GetInputCommands());
            Assert.Empty(laneHits);
            Assert.Empty(manager.ConsumePressedButtons());
            Assert.False(manager.IsKeyPressed((int)Keys.Enter));
            Assert.False(manager.IsCommandPressed(InputCommandType.Activate));
        }

        keyboard.SetState(new KeyboardState());
        manager.Update(0.016);
        Assert.Empty(manager.GetInputCommands());
        Assert.Empty(laneHits);

        keyboard.SetState(held);
        manager.Update(0.05);

        Assert.True(manager.IsKeyPressed((int)Keys.Enter));
        var initial = Assert.Single(manager.GetInputCommands());
        Assert.Equal(InputCommandType.Activate, initial.Type);
        Assert.False(initial.IsRepeat);
        var laneHit = Assert.Single(laneHits);
        Assert.Equal("Key.A", laneHit.Button.Id);
        Assert.True(laneHit.Button.IsPressed);

        // Like NX, a held Enter acts once and never repeats.
        manager.Update(0.1);
        manager.Update(0.101);
        Assert.Empty(manager.GetInputCommands());
    }

    [Theory]
    [InlineData(Keys.Enter)]
    [InlineData(Keys.Escape)]
    [InlineData(Keys.Left)]
    [InlineData(Keys.Right)]
    [InlineData(Keys.PageUp)]
    [InlineData(Keys.PageDown)]
    public void Update_WhenNonNavigationKeyIsHeld_ShouldActOnceWithoutRepeatLikeNx(Keys key)
    {
        // A held Esc must not pop every folder level, nor a held Enter keep
        // activating rows: NX only repeats Up/Down.
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);
        keyboard.SetState(new KeyboardState(key));

        var commands = new List<InputCommand>();
        for (int i = 0; i < 100; i++)
        {
            manager.Update(0.01);
            commands.AddRange(manager.GetInputCommands());
        }

        var command = Assert.Single(commands);
        Assert.False(command.IsRepeat);
    }

    [Fact]
    public void Update_WhenPhysicalKeyIsTappedAcrossFrames_ShouldQueueEachPressWithoutRepeats()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        keyboard.SetState(new KeyboardState(Keys.Up));
        manager.Update(0.016);
        Assert.True(manager.IsKeyPressed((int)Keys.Up));
        var first = Assert.Single(manager.GetInputCommands());

        keyboard.SetState(new KeyboardState());
        manager.Update(0.016);
        Assert.False(manager.IsKeyPressed((int)Keys.Up));
        Assert.Empty(manager.GetInputCommands());

        keyboard.SetState(new KeyboardState(Keys.Up));
        manager.Update(0.016);
        Assert.True(manager.IsKeyPressed((int)Keys.Up));
        var second = Assert.Single(manager.GetInputCommands());

        Assert.Equal(InputCommandType.MoveUp, first.Type);
        Assert.Equal(InputCommandType.MoveUp, second.Type);
        Assert.False(first.IsRepeat);
        Assert.False(second.IsRepeat);
    }

    [Fact]
    public void Update_WhenPhysicalKeyIsHeld_ShouldRepeatAfter200msThenEvery30msLikeNx()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);
        keyboard.SetState(new KeyboardState(Keys.Up));

        var commands = new List<InputCommand>();
        for (int i = 0; i < 45 && commands.Count < 4; i++)
        {
            manager.Update(0.01);
            commands.AddRange(manager.GetInputCommands());
        }

        Assert.Equal(4, commands.Count);
        Assert.False(commands[0].IsRepeat);
        Assert.All(commands.Skip(1), command => Assert.True(command.IsRepeat));

        // The 10ms update grid quantizes repeat timing, so allow one tick of
        // slack around NX's 200ms first delay and 30ms interval.
        Assert.InRange(commands[1].Timestamp - commands[0].Timestamp, 0.19, 0.22);
        Assert.InRange(commands[2].Timestamp - commands[1].Timestamp, 0.029, 0.041);
        Assert.InRange(commands[3].Timestamp - commands[2].Timestamp, 0.029, 0.041);
    }

    [Fact]
    public void Update_AfterResetKeyRepeatStates_ShouldSuppressHeldKeyUntilReleaseAndRepress()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        keyboard.SetState(new KeyboardState(Keys.Up));
        manager.Update(0.05);
        var initial = Assert.Single(manager.GetInputCommands());
        Assert.False(initial.IsRepeat);

        manager.ResetKeyRepeatStates();
        for (int i = 0; i < 3; i++)
            manager.Update(0.1);
        Assert.Empty(manager.GetInputCommands());

        keyboard.SetState(new KeyboardState());
        manager.Update(0.05);
        keyboard.SetState(new KeyboardState(Keys.Up));
        manager.Update(0.05);

        var repress = Assert.Single(manager.GetInputCommands());
        Assert.Equal(InputCommandType.MoveUp, repress.Type);
        Assert.False(repress.IsRepeat);

        manager.Update(0.1);
        Assert.Empty(manager.GetInputCommands());
        manager.Update(0.101);
        var repeat = Assert.Single(manager.GetInputCommands());
        Assert.True(repeat.IsRepeat);
    }

    [Fact]
    public void Update_WhenInjectedPressAndReleaseDrainInSameUpdate_ShouldPreserveEventsWithoutHeldEdge()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);
        var laneHits = new List<LaneHitEventArgs>();
        manager.OnLaneHit += (_, args) => laneHits.Add(args);

        Assert.True(manager.InjectButton("Key.A", isPressed: true));
        Assert.True(manager.InjectButton("Key.A", isPressed: false));
        Assert.True(manager.InjectButton("Key.Up", isPressed: true));
        Assert.True(manager.InjectButton("Key.Up", isPressed: false));
        manager.Update(0.016);

        Assert.Equal(new[] { "Key.A", "Key.A" }, laneHits.Select(hit => hit.Button.Id).ToArray());
        Assert.Equal(new[] { true, false }, laneHits.Select(hit => hit.Button.IsPressed).ToArray());

        var pressed = manager.ConsumePressedButtons();
        Assert.Contains(pressed, button => button.Id == "Key.A");
        Assert.Contains(pressed, button => button.Id == "Key.Up");
        Assert.Contains((int)Keys.A, manager.InjectedKeysPressedThisFrame);
        Assert.Contains((int)Keys.Up, manager.InjectedKeysPressedThisFrame);
        Assert.Empty(manager.InjectedKeysDown);
        Assert.False(manager.IsKeyPressed((int)Keys.A));
        Assert.False(manager.IsKeyPressed((int)Keys.Up));

        var command = Assert.Single(manager.GetInputCommands());
        Assert.Equal(InputCommandType.MoveUp, command.Type);
        Assert.False(command.IsRepeat);
    }

    [Fact]
    public void Update_WhenInjectedKeyIsHeld_ShouldExposeMergedEdgeUntilRelease()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        // Keys.B is not command-mapped, so only the merged held edge applies.
        Assert.True(manager.InjectButton("Key.B", isPressed: true));
        manager.Update(0.016);

        Assert.True(manager.IsKeyPressed((int)Keys.B));
        Assert.Contains((int)Keys.B, manager.InjectedKeysDown);

        manager.Update(0.016);
        Assert.False(manager.IsKeyPressed((int)Keys.B));
        Assert.Contains((int)Keys.B, manager.InjectedKeysDown);

        Assert.True(manager.InjectButton("Key.B", isPressed: false));
        manager.Update(0.016);
        Assert.False(manager.IsKeyPressed((int)Keys.B));
        Assert.Empty(manager.InjectedKeysDown);
    }

    [Fact]
    public void Update_WhenInjectedReleaseAndRepressArriveInOneUpdate_ShouldGiveNoSecondIsKeyPressedEdge()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        Assert.True(manager.InjectButton("Key.B", isPressed: true));
        manager.Update(0.016);
        Assert.True(manager.IsKeyPressed((int)Keys.B));

        // An IsKeyPressed edge is "down now and not in the previous-frame held
        // snapshot". The release and re-press drain inside one update, so B is down
        // in both the previous and current snapshots: no second edge may fire.
        // The song-select smoke test presses, holds and releases within such windows.
        Assert.True(manager.InjectButton("Key.B", isPressed: false));
        Assert.True(manager.InjectButton("Key.B", isPressed: true));
        manager.Update(0.016);

        Assert.False(manager.IsKeyPressed((int)Keys.B));
        Assert.Contains((int)Keys.B, manager.InjectedKeysDown);
    }

    [Fact]
    public void Update_WithReleasedUpdateBetweenInjectedReleaseAndRepress_ShouldGiveSecondIsKeyPressedEdge()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        Assert.True(manager.InjectButton("Key.B", isPressed: true));
        manager.Update(0.016);
        Assert.True(manager.IsKeyPressed((int)Keys.B));

        Assert.True(manager.InjectButton("Key.B", isPressed: false));
        manager.Update(0.016);
        Assert.False(manager.IsKeyPressed((int)Keys.B));

        Assert.True(manager.InjectButton("Key.B", isPressed: true));
        manager.Update(0.016);
        Assert.True(manager.IsKeyPressed((int)Keys.B));
    }

    [Fact]
    public void Update_WhenInjectedKeyIsRepressedInSameUpdate_ShouldQueueOneCommandPerPress()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        Assert.True(manager.InjectButton("Key.Up", isPressed: true, velocity: 0.25f));
        Assert.True(manager.InjectButton("Key.Up", isPressed: false));
        Assert.True(manager.InjectButton("Key.Up", isPressed: true, velocity: 0.75f));
        manager.Update(0.016);

        var commands = manager.GetInputCommands().ToArray();
        Assert.Equal(2, commands.Length);
        Assert.All(commands, command =>
        {
            Assert.Equal(InputCommandType.MoveUp, command.Type);
            Assert.False(command.IsRepeat);
        });
        Assert.Contains((int)Keys.Up, manager.InjectedKeysDown);
        Assert.Contains((int)Keys.Up, manager.InjectedKeysPressedThisFrame);

        // Both press events reach the capture feed in order; distinct
        // velocities make the sequence observable.
        var pressed = manager.ConsumePressedButtons();
        Assert.Equal(
            new[] { "Key.Up", "Key.Up" },
            pressed.Select(button => button.Id).ToArray());
        Assert.Equal(
            new[] { 0.25f, 0.75f },
            pressed.Select(button => button.Velocity).ToArray());
        Assert.All(pressed, button => Assert.True(button.IsPressed));
    }

    [Fact]
    public void Update_WhenInjectedPressSharesFirstPhysicalDown_ShouldQueueOneCommand()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        // The injected press is recorded before routing, but the dedupe check
        // must read the CURRENT physical sample: Up goes down for the first
        // time in this same update, so the injected command is suppressed and
        // exactly one MoveUp command (the physical edge) is queued.
        keyboard.SetState(new KeyboardState(Keys.Up));
        Assert.True(manager.InjectButton("Key.Up", isPressed: true));
        manager.Update(0.016);

        var command = Assert.Single(manager.GetInputCommands());
        Assert.Equal(InputCommandType.MoveUp, command.Type);
        Assert.False(command.IsRepeat);
        Assert.True(manager.IsKeyPressed((int)Keys.Up));
        Assert.Contains((int)Keys.Up, manager.InjectedKeysPressedThisFrame);
    }

    [Fact]
    public void ClearPendingCommands_WhenInjectedKeyOverlapsPhysicalPress_ShouldNotManufactureRawEdge()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        // Injected Tab is held, then physical Tab goes down while it is still
        // held: the merged held edge stays suppressed because Tab was already
        // down (via injection) in the previous frame.
        Assert.True(manager.InjectButton("Key.Tab", isPressed: true));
        manager.Update(0.016);
        keyboard.SetState(new KeyboardState(Keys.Tab));
        manager.Update(0.016);
        Assert.False(manager.IsKeyPressed((int)Keys.Tab));

        // Clearing live injected state must retain the previous-frame held
        // snapshot; otherwise the still-held physical Tab reports a raw edge
        // without another sample.
        manager.ClearPendingCommands();
        Assert.Empty(manager.InjectedKeysDown);
        Assert.False(manager.IsKeyPressed((int)Keys.Tab));

        manager.Update(0.016);
        Assert.False(manager.IsKeyPressed((int)Keys.Tab));
    }

    [Fact]
    public void Update_WhenInjectedPressOverlapsPhysicallyHeldKey_ShouldNotDuplicateCommandOrRawEdge()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);

        keyboard.SetState(new KeyboardState(Keys.Up));
        manager.Update(0.016);
        var physical = Assert.Single(manager.GetInputCommands());
        Assert.Equal(InputCommandType.MoveUp, physical.Type);

        Assert.True(manager.InjectButton("Key.Up", isPressed: true));
        manager.Update(0.016);

        Assert.Empty(manager.GetInputCommands());
        Assert.Contains((int)Keys.Up, manager.InjectedKeysDown);
        Assert.False(manager.IsCommandPressed(InputCommandType.MoveUp));
        Assert.False(manager.IsKeyPressed((int)Keys.Up));

        keyboard.SetState(new KeyboardState());
        manager.Update(0.016);

        Assert.Empty(manager.GetInputCommands());
        Assert.False(manager.IsKeyPressed((int)Keys.Up));
    }

    [Fact]
    public void Update_ShouldDeliverInjectedLaneHitsBeforePhysicalSourceLanes()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);
        var laneHits = new List<LaneHitEventArgs>();
        manager.OnLaneHit += (_, args) => laneHits.Add(args);

        Assert.True(manager.InjectButton("Key.D", isPressed: true)); // lane 8
        keyboard.SetState(new KeyboardState(Keys.A));                // lane 0
        manager.Update(0.016);

        Assert.Equal(new[] { "Key.D", "Key.A" }, laneHits.Select(hit => hit.Button.Id).ToArray());
        Assert.Equal(new[] { 8, 0 }, laneHits.Select(hit => hit.Lane).ToArray());

        var pressed = manager.ConsumePressedButtons();
        Assert.Equal(new[] { "Key.D", "Key.A" }, pressed.Select(button => button.Id).ToArray());
    }

    [Fact]
    public void Update_WhenPhysicalKeyboardDrumKeyPressesLane_ShouldNotMasqueradeAsPadCommand()
    {
        var keyboard = new ScriptedKeyboardStateProvider();
        using var manager = CreateManager(keyboard);
        var laneHits = new List<LaneHitEventArgs>();
        manager.OnLaneHit += (_, args) => laneHits.Add(args);
        manager.PadCommandResolver = _ => InputCommandType.MoveUp;

        keyboard.SetState(new KeyboardState(Keys.K)); // default High Tom key
        manager.Update(0.016);

        var laneHit = Assert.Single(laneHits);
        Assert.Equal(4, laneHit.Lane);
        Assert.False(manager.IsPadCommandPressed(InputCommandType.MoveUp));
        Assert.False(manager.IsCommandPressed(InputCommandType.MoveUp));
        Assert.Empty(manager.GetInputCommands());
    }

    private static InputManager CreateManager(ScriptedKeyboardStateProvider keyboard)
    {
        return InputManagerTestFactory.CreateIsolatedRealInputManager(
            out _,
            keyboardStateProvider: keyboard.GetState);
    }
}
