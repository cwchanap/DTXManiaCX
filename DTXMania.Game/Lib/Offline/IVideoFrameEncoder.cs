using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Raw-frame sink for the offline capture. The implementation owns the encoder
/// process, the reused readback buffer and the temporary/permanent output paths.
/// <see cref="WriteFrame"/> belongs to the game thread while the capture render
/// target is bound; <see cref="FinalizeAsync"/> runs off it after the capture is
/// sealed. Implementations must make <see cref="Abort"/> safe against a
/// concurrent finalization.
/// </summary>
internal interface IVideoFrameEncoder : IDisposable
{
    void WriteFrame(RenderTarget2D renderTarget);

    Task FinalizeAsync(TimeSpan timeout, CancellationToken cancellationToken);

    void Abort();
}
