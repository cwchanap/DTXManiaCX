using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Test.Helpers;
using Xunit;

namespace DTXMania.Test.Input;

[Trait("Category", "Unit")]
public class InputManagerMouseClickTests : IDisposable
{
    private readonly ConfigManager _configManager;
    private readonly InputManager _manager;

    public InputManagerMouseClickTests()
    {
        _configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
        _manager = InputManagerTestFactory.CreateRealInputManager(
            _configManager,
            new TestMidiDeviceBackend());
    }

    public void Dispose()
    {
        _manager.Dispose();
    }

    [Fact]
    public void InjectMouseClick_ThenUpdate_ShouldBeVisibleForExactlyOneUpdate()
    {
        Assert.Null(_manager.InjectedMouseClick);

        Assert.True(_manager.InjectMouseClick(100, 200));
        Assert.Null(_manager.InjectedMouseClick); // queued, not yet delivered

        _manager.Update(0.016);
        Assert.Equal((100, 200), _manager.InjectedMouseClick);

        _manager.Update(0.016);
        Assert.Null(_manager.InjectedMouseClick);
    }

    [Fact]
    public void InjectMouseClick_TwoClicks_ShouldBeDeliveredInOrderOverTwoUpdates()
    {
        Assert.True(_manager.InjectMouseClick(10, 20));
        Assert.True(_manager.InjectMouseClick(30, 40));

        _manager.Update(0.016);
        Assert.Equal((10, 20), _manager.InjectedMouseClick);

        _manager.Update(0.016);
        Assert.Equal((30, 40), _manager.InjectedMouseClick);

        _manager.Update(0.016);
        Assert.Null(_manager.InjectedMouseClick);
    }

    [Fact]
    public void ClearPendingCommands_ShouldDropQueuedAndDeliveredClick()
    {
        Assert.True(_manager.InjectMouseClick(1, 2));
        _manager.Update(0.016);
        Assert.Equal((1, 2), _manager.InjectedMouseClick);

        Assert.True(_manager.InjectMouseClick(3, 4)); // still queued
        _manager.ClearPendingCommands();

        Assert.Null(_manager.InjectedMouseClick);
        _manager.Update(0.016);
        Assert.Null(_manager.InjectedMouseClick);
    }

    [Fact]
    public void InjectMouseClick_WhenQueueIsFull_ShouldRejectUntilOneDrains()
    {
        for (var i = 0; i < InputManager.MaxQueuedMouseClicks; i++)
            Assert.True(_manager.InjectMouseClick(i, i));

        Assert.False(_manager.InjectMouseClick(999, 999));

        _manager.Update(0.016);
        Assert.Equal((0, 0), _manager.InjectedMouseClick);
        Assert.True(_manager.InjectMouseClick(999, 999));
    }

    [Fact]
    public void InjectMouseClick_AfterDispose_ShouldReturnFalse()
    {
        _manager.Dispose();

        Assert.False(_manager.InjectMouseClick(0, 0));
    }
}
