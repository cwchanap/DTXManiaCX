using System;
using System.Collections.Generic;
using System.Linq;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Immutable-at-publication view of the song library. The lists are copied at
    /// construction so a subsequent publication cannot mutate a reader's view.
    /// </summary>
    public sealed record SongLibrarySnapshot
    {
        public SongLibrarySnapshot(
            long version,
            IReadOnlyList<SongListNode> rootSongs,
            IReadOnlyList<string> activeRoots,
            int enumeratedFileCount,
            int discoveredScoreCount,
            long hierarchyVersion = 0)
        {
            ArgumentNullException.ThrowIfNull(rootSongs);
            ArgumentNullException.ThrowIfNull(activeRoots);

            Version = version;
            RootSongs = Array.AsReadOnly(rootSongs.ToArray());
            ActiveRoots = Array.AsReadOnly(activeRoots.ToArray());
            EnumeratedFileCount = enumeratedFileCount;
            DiscoveredScoreCount = discoveredScoreCount;
            HierarchyVersion = hierarchyVersion;
        }

        public long Version { get; }

        /// <summary>
        /// Publication generation of the hierarchy itself. Unlike <see cref="Version"/>,
        /// this does not advance for score-only in-place publications.
        /// </summary>
        public long HierarchyVersion { get; }
        public IReadOnlyList<SongListNode> RootSongs { get; }
        public IReadOnlyList<string> ActiveRoots { get; }
        public int EnumeratedFileCount { get; }
        public int DiscoveredScoreCount { get; }

        public void Deconstruct(
            out long version,
            out IReadOnlyList<SongListNode> rootSongs,
            out IReadOnlyList<string> activeRoots,
            out int enumeratedFileCount,
            out int discoveredScoreCount,
            out long hierarchyVersion)
        {
            version = Version;
            rootSongs = RootSongs;
            activeRoots = ActiveRoots;
            enumeratedFileCount = EnumeratedFileCount;
            discoveredScoreCount = DiscoveredScoreCount;
            hierarchyVersion = HierarchyVersion;
        }
    }

    public sealed class SongLibraryPublishedEventArgs : EventArgs
    {
        public SongLibraryPublishedEventArgs(SongLibrarySnapshot snapshot)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        }

        public SongLibrarySnapshot Snapshot { get; }
    }
}
