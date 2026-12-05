using DTXMania.Game.Lib.Song.Components;

namespace DTXMania.Test.TestData
{
    /// <summary>
    /// MoveNext/MovePrevious only start a scroll; the selection follows once the
    /// rows arrive (HPA-1222). Tests that check where a move lands settle it first.
    /// </summary>
    internal static class SongListDisplayTestExtensions
    {
        /// <summary>Runs the scroll animation until the list rests.</summary>
        public static void FinishScroll(this SongListDisplay display)
        {
            if (!display.IsActive)
                display.Activate();

            for (int frame = 0; frame < 600 && display.IsScrolling; frame++)
                display.Update(1.0 / 60.0);

            Xunit.Assert.False(display.IsScrolling, "The song list did not come to rest within 600 frames.");
        }
    }
}
