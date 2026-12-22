using System.Threading;
using Microsoft.Xna.Framework.Audio;
using Xunit;

namespace DTXMania.Test.Helpers
{
    [Trait("Category", "Unit")]
    public class PlayingSoundInstanceTests
    {
        [AudioFact]
        public void Create_WhenTestStallsPastBufferLength_ShouldStillBePlaying()
        {
            using var playing = PlayingSoundInstance.Create();
            Assert.True(playing.Instance.IsLooped);

            // Longer than the buffer; extra delay cannot fail this.
            Thread.Sleep(PlayingSoundInstance.BufferDurationMs + 150);

            Assert.Equal(SoundState.Playing, playing.Instance.State);
        }
    }
}
