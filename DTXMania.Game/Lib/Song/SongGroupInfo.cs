using System.Collections.Generic;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Game.Lib.Song
{
    public enum SongGroupKind
    {
        Level,
        Artist,
        /// <summary>The maker of the chart, as set by the player.</summary>
        Author
    }

    /// <summary>
    /// Marks a folder that <see cref="SongGroupBuilder"/> made from the library, rather than
    /// a folder on disk. The key finds the same folder again after a rebuild.
    /// </summary>
    /// <param name="Kind">What the folder groups by.</param>
    /// <param name="Key">Stable name, for example "level:700" or "artist:SIGNAL COAST".</param>
    /// <param name="MinLevel">Level folders: the lowest level in hundredths, included.</param>
    /// <param name="MaxLevel">Level folders: the highest level in the folder's name, in hundredths.</param>
    public sealed record SongGroupInfo(SongGroupKind Kind, string Key, int MinLevel = 0, int MaxLevel = 0);

    /// <summary>
    /// Ties an entry of a level folder to the library's own node: which of that node's
    /// difficulty slots it shows, and the score map its copies were made from.
    /// </summary>
    internal sealed class SongViewSource
    {
        internal SongViewSource(SongListNode node, IReadOnlyList<int> slots)
        {
            Node = node;
            Slots = slots;
        }

        internal SongListNode Node { get; }

        /// <summary>The library node's slot for each slot of the view.</summary>
        internal IReadOnlyList<int> Slots { get; }

        internal IReadOnlyDictionary<ScoreVariantKey, SongScore>? CopiedScores { get; set; }
    }
}
