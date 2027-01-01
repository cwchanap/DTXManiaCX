using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>One list level with the rows it holds. <see cref="FolderKey"/> is the key
    /// of the folder this list sits in, or null at the top level.</summary>
    internal sealed class CursorListLevel
    {
        public string? FolderKey { get; init; }

        public IReadOnlyList<SongListNode> Rows { get; init; } = Array.Empty<SongListNode>();
    }

    /// <summary>
    /// Which row a refresh selects (DTXCX-96 spec section 4), as one pure function over
    /// the lists of the open folder and of every list outside it, from before and after
    /// the refresh: the selected row if it is still there, otherwise the next row that is
    /// or the one before (the Back and Random rows never count — their identity is null),
    /// and when the open folder is gone, the same rule in the list outside it, starting
    /// from that folder. It starts at the innermost list that still exists, so two nested
    /// boxes that both end up empty lead to the neighbour of the outer one. The stage
    /// stores the answer as the tab's remembered row; a null answer falls back to the
    /// first row.
    /// </summary>
    internal static class SongSelectionCursorRule
    {
        /// <summary>
        /// The row to select after the refresh. <paramref name="oldLists"/> and
        /// <paramref name="newLists"/> run outermost first, one level per open folder plus
        /// the top level. <paramref name="selectedIdentity"/> is the row selected before
        /// the refresh; null selects nothing and answers null. The special "random"
        /// identity (the Random row is put back on every list) passes through unchanged.
        /// </summary>
        public static string? SelectAfterRefresh(
            IReadOnlyList<CursorListLevel> oldLists,
            IReadOnlyList<CursorListLevel> newLists,
            string? selectedIdentity)
        {
            ArgumentNullException.ThrowIfNull(oldLists);
            ArgumentNullException.ThrowIfNull(newLists);
            if (selectedIdentity == null || oldLists.Count == 0 || newLists.Count == 0)
                return selectedIdentity;

            // The deepest depth both sides share: the top level (0) always does. Levels
            // beyond the first missing folder were closed by the rebuild.
            int depth = 0;
            int shared = Math.Min(oldLists.Count, newLists.Count) - 1;
            for (int level = 1; level <= shared; level++)
            {
                if (!StringComparer.Ordinal.Equals(oldLists[level].FolderKey, newLists[level].FolderKey))
                    break;
                depth = level;
            }

            // The search starts at the selected row in its own list, or — one or more
            // open folders are gone — at the first missing folder, in the list outside it.
            bool ownListSurvives = depth == oldLists.Count - 1;
            string start = selectedIdentity;
            if (!ownListSurvives && oldLists[depth + 1].FolderKey is { } goneFolder)
                start = $"box:{goneFolder}";

            var newRows = newLists[depth].Rows;
            if (newRows.Any(row => StringComparer.Ordinal.Equals(StableIdentity(row), start)))
                return start;

            return RemainingRow(start, oldLists[depth].Rows, newRows);
        }

        /// <summary>
        /// The row itself if it is still there, else the next one that is, else the one
        /// before (the Chart author window's rule). The Back and Random rows are always
        /// there on screen and have a null identity, so they never count.
        /// </summary>
        public static string? RemainingRow(
            string? row, IReadOnlyList<SongListNode> oldRows, IReadOnlyList<SongListNode> newRows)
        {
            int index = oldRows.ToList().FindIndex(node => StringComparer.Ordinal.Equals(StableIdentity(node), row));
            if (row == null || index < 0)
                return row;

            var remaining = newRows.Select(StableIdentity).OfType<string>().ToHashSet(StringComparer.Ordinal);
            return oldRows.Skip(index).Concat(oldRows.Take(index).Reverse())
                .Select(StableIdentity)
                .OfType<string>()
                .FirstOrDefault(remaining.Contains);
        }

        /// <summary>
        /// The stable identity of a row: on the Latest songs tab the list song's id, otherwise
        /// the song's id or its first chart path, or a folder's key — null for the Back and
        /// Random rows and for rows without one. Two list songs for one local song therefore
        /// stay two rows.
        /// </summary>
        public static string? StableIdentity(SongListNode? node)
        {
            if (node?.Type == NodeType.Box)
            {
                return SongBrowseState.GetFolderKey(node) is { } folderKey
                    ? $"box:{folderKey}"
                    : null;
            }

            if (node?.Type != NodeType.Score)
                return null;

            if (node.OnlineSong is { } online)
                return $"online:{online.Id}";

            return LocalScoreIdentity(node);
        }

        /// <summary>
        /// The identity of the local song a row stands for, ignoring the list song it shows:
        /// the song's id or its first chart path, or a folder's key. Deleting goes by this so
        /// every row of one local song (also a second Latest songs row) is blocked together.
        /// </summary>
        public static string? LocalSongIdentity(SongListNode? node)
        {
            if (node?.Type == NodeType.Box)
            {
                return SongBrowseState.GetFolderKey(node) is { } folderKey
                    ? $"box:{folderKey}"
                    : null;
            }

            if (node?.Type != NodeType.Score)
                return null;

            return LocalScoreIdentity(node);
        }

        private static string? LocalScoreIdentity(SongListNode node)
        {
            int songId = node.DatabaseSongId ?? node.DatabaseSong?.Id ?? 0;
            if (songId > 0)
                return $"song:{songId}";

            foreach (var path in SongSelectionLibraryIntake.GetNodeChartPaths(node))
            {
                if (SongPathIdentity.TryNormalize(path, out var normalized))
                    return $"chart:{normalized}";
            }

            return null;
        }
    }
}
