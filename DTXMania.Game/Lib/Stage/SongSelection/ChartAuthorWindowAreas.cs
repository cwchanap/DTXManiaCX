using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// Where one look has the parts of the Chart author window that take clicks. The drawing
    /// uses the same areas. The arrows are null when there is only one target.
    /// </summary>
    internal readonly record struct ChartAuthorWindowAreas(
        Rectangle Panel,
        Rectangle? Close,
        Rectangle? PreviousTarget,
        Rectangle? NextTarget,
        IReadOnlyList<Rectangle> Rows);
}
