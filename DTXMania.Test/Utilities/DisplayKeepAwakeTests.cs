using System;
using DTXMania.Game.Lib.Utilities;
using Xunit;

namespace DTXMania.Test.Utilities;

public class DisplayKeepAwakeTests
{
    /// <summary>Runs only where SetThreadExecutionState exists (Windows).</summary>
    public sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "SetThreadExecutionState is a Windows API; SDL covers macOS display sleep.";
            }
        }
    }

    /// <summary>Runs only where the Windows API must not be called.</summary>
    public sealed class NonWindowsFactAttribute : FactAttribute
    {
        public NonWindowsFactAttribute()
        {
            if (OperatingSystem.IsWindows())
            {
                Skip = "The non-Windows no-op path only runs off Windows.";
            }
        }
    }

    [NonWindowsFact]
    [Trait("Category", "Unit")]
    public void Set_OnNonWindows_ShouldReturnZeroWithoutCallingWindowsApi()
    {
        Assert.Equal(0u, DisplayKeepAwake.Set(true));
        Assert.Equal(0u, DisplayKeepAwake.Set(false));
    }

    [WindowsFact]
    [Trait("Category", "Unit")]
    public void SetThenClear_OnWindows_ShouldReturnHeldDisplayAndSystemRequest()
    {
        try
        {
            DisplayKeepAwake.Set(true);
            var previous = DisplayKeepAwake.Set(false);

            Assert.Equal(
                DisplayKeepAwake.Continuous | DisplayKeepAwake.SystemRequired | DisplayKeepAwake.DisplayRequired,
                previous);
        }
        finally
        {
            DisplayKeepAwake.Set(false);
        }
    }
}
