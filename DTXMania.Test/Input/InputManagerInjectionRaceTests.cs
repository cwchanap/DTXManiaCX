using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Xunit;

namespace DTXMania.Test.Input;

[Trait("Category", "Unit")]
public class InputManagerInjectionRaceTests
{
    private static readonly TimeSpan BoundaryObservationTimeout = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ConcurrencyTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ClearPendingCommands_WhenInputArrivesDuringBoundary_ShouldSerializeKeyboardAndMidiAtOneCutoff()
    {
        var configManager = InputManagerTestFactory.CreateIsolatedConfigManager();
        using var manager = InputManagerTestFactory.CreateRealInputManager(
            configManager,
            new SimulatedMidiDeviceBackend());
        manager.KeyBindings.BindButton("MIDI.36", 4);

        // The sentinel makes the boundary's progress observable: once the injected-button
        // queue is empty, ClearPendingCommands has started and is blocked later in the MIDI
        // reset by the midiSync lock held below.
        Assert.True(manager.InjectButton("Key.PageDown", isPressed: true));

        var midiInputSource = ReflectionHelpers.GetPrivateField<MidiInputSource>(manager, "_midiInputSource");
        Assert.NotNull(midiInputSource);
        var midiSync = ReflectionHelpers.GetPrivateField<object>(midiInputSource!, "_sync");
        Assert.NotNull(midiSync);
        var injectedButtonQueue = ReflectionHelpers.GetPrivateField<ConcurrentQueue<ButtonState>>(
            manager, "_injectedButtonQueue");
        Assert.NotNull(injectedButtonQueue);

        Task? clearTask;
        Task<bool>? keyInjectionTask;
        Task<bool>? midiInjectionTask;

        // Monitor ownership is thread-affine, so the test cannot hold it across an await.
        // A dedicated holder thread keeps the MIDI reset blocked until this scope exits.
        using (HoldLockOnDedicatedThread(midiSync!))
        {
            clearTask = Task.Run(manager.ClearPendingCommands);
            Assert.True(
                SpinWait.SpinUntil(() => injectedButtonQueue!.IsEmpty, ConcurrencyTimeout),
                "the boundary clear did not drain the sentinel injected key");

            keyInjectionTask = Task.Run(() => manager.InjectButton("Key.Enter", isPressed: true));
            midiInjectionTask = Task.Run(() => manager.InjectMidiNote(36, velocity: 100, isPressed: true));

            var keyCompletedBeforeBoundary = await Task.WhenAny(
                keyInjectionTask,
                Task.Delay(BoundaryObservationTimeout)) == keyInjectionTask;
            Assert.False(
                keyCompletedBeforeBoundary,
                "keyboard injection completed while the stage-input boundary was still clearing MIDI input");
        }

        await clearTask!.WaitAsync(ConcurrencyTimeout);
        Assert.True(await keyInjectionTask!.WaitAsync(ConcurrencyTimeout), "the keyboard injection was rejected");
        Assert.True(await midiInjectionTask!.WaitAsync(ConcurrencyTimeout), "the MIDI injection was rejected");

        manager.Update(0.016);

        Assert.Equal(InputCommandType.Activate, manager.GetNextCommand()?.Type);
        Assert.Contains(manager.ConsumePressedButtons(), button => button.Id == "MIDI.36");
    }

    private static IDisposable HoldLockOnDedicatedThread(object sync)
    {
        var acquired = new ManualResetEventSlim();
        var releaseRequested = new ManualResetEventSlim();
        var released = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            Monitor.Enter(sync);
            try
            {
                acquired.Set();
                releaseRequested.Wait();
            }
            finally
            {
                Monitor.Exit(sync);
                released.Set();
            }
        })
        {
            IsBackground = true,
            Name = "InputManagerInjectionRaceTests lock holder"
        };

        thread.Start();
        Assert.True(acquired.Wait(ConcurrencyTimeout), "the lock-holder thread did not acquire the MIDI lock");
        acquired.Dispose();
        return new DedicatedLockHold(releaseRequested, released);
    }

    private sealed class DedicatedLockHold : IDisposable
    {
        private readonly ManualResetEventSlim _releaseRequested;
        private readonly ManualResetEventSlim _released;

        public DedicatedLockHold(ManualResetEventSlim releaseRequested, ManualResetEventSlim released)
        {
            _releaseRequested = releaseRequested;
            _released = released;
        }

        public void Dispose()
        {
            _releaseRequested.Set();
            if (!_released.Wait(ConcurrencyTimeout))
                throw new TimeoutException("The lock-holder thread did not release the MIDI lock.");

            _releaseRequested.Dispose();
            _released.Dispose();
        }
    }
}
