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
