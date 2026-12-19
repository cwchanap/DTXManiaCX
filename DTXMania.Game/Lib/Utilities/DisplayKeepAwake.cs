using System;
using System.Runtime.InteropServices;

namespace DTXMania.Game.Lib.Utilities;

/// <summary>
/// Keeps the Windows display and system awake while the game window is active (HPA-1118),
/// like NX CPowerManagement. MIDI hits do not reset the Windows idle timer. No-op off Windows:
/// SDL already holds a PreventUserIdleDisplaySleep assertion on macOS.
/// </summary>
internal static class DisplayKeepAwake
{
    internal const uint Continuous = 0x80000000;      // ES_CONTINUOUS
    internal const uint SystemRequired = 0x00000001;  // ES_SYSTEM_REQUIRED
    internal const uint DisplayRequired = 0x00000002; // ES_DISPLAY_REQUIRED

    /// <summary>Holds (true) or clears (false) this thread's request. Returns the previous
    /// state, or 0 on failure and off Windows.</summary>
    internal static uint Set(bool keepAwake)
    {
        if (!OperatingSystem.IsWindows())
            return 0;
        return SetThreadExecutionState(keepAwake ? Continuous | SystemRequired | DisplayRequired : Continuous);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);
}
