using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// What the Chart author window can set the author of: one song, or a folder on disk with
    /// all songs in it. Holds paths, so a library reload does not make it point elsewhere.
    /// </summary>
    /// <param name="Song">The library's node of the song, or null for a folder.</param>
    /// <param name="Folder">The path of the folder, or null for a song.</param>
    /// <param name="Songs">The songs it is about, in title order.</param>
    internal sealed record ChartAuthorTarget(
        string Title, SongListNode? Song, string? Folder, IReadOnlyList<SongListNode> Songs)
    {
        /// <summary>"1 song", "1,234 songs".</summary>
        internal string SongCountText =>
            $"{Songs.Count.ToString("N0", CultureInfo.InvariantCulture)} song{(Songs.Count == 1 ? "" : "s")}";

        /// <summary>The author that counts for it, its own or one from a folder above.</summary>
        internal string AuthorIn(SongAuthors authors) =>
            Song != null ? authors.Of(Song) : authors.OfFolder(Folder!);

        /// <summary>
        /// The targets for a library song or a folder of All Songs: first itself, then the
        /// folders above it up to its song root. A folder that holds no more songs than the
        /// target before it is left out. Empty for a row that is neither.
        /// </summary>
        internal static IReadOnlyList<ChartAuthorTarget> ListFor(SongListNode row, SongLibrarySnapshot library)
        {
            var targets = new List<ChartAuthorTarget>();
            string? folder;
            if (row.Type == NodeType.Score)
            {
                targets.Add(new ChartAuthorTarget(row.DisplayTitle, row, null, new[] { row }));
                folder = FolderOf(row);
            }
            else
            {
                folder = row.Type == NodeType.Box ? PathOf(row) : null;
            }

            if (folder == null)
                return targets;

            var roots = library.ActiveRoots.Select(SongPathIdentity.Normalize).ToList();
            var root = SongLibraryScanner.FindContainingRoot(folder, roots) ?? folder;
            var songs = SongGroupBuilder.CollectSongs(library.RootSongs)
                .Select(song => (Song: song, Folder: FolderOf(song)))
                .Where(song => song.Folder != null && SongPathIdentity.IsUnderNormalizedRoot(song.Folder, root))
                .ToList();

            for (var path = folder;
                path != null && SongPathIdentity.IsUnderNormalizedRoot(path, root);
                path = Path.GetDirectoryName(path))
            {
                var inside = songs
                    .Where(song => SongPathIdentity.IsUnderNormalizedRoot(song.Folder!, path))
                    .Select(song => song.Song)
                    .ToList();
                if (targets.Count == 0 || inside.Count > targets[^1].Songs.Count)
                    targets.Add(new ChartAuthorTarget(TitleOf(path, library.RootSongs), null, path, inside));
            }

            return targets;
        }

        /// <summary>The folder a song counts as being in: that of its first chart file.</summary>
        private static string? FolderOf(SongListNode song) =>
            SongAuthors.ChartFilesOf(song) is { Count: > 0 } files ? Path.GetDirectoryName(files[0]) : null;

        /// <summary>The path of a folder on disk; the folders the game built have none.</summary>
        private static string? PathOf(SongListNode box) =>
            SongPathIdentity.TryNormalize(box.DirectoryPath, out var path) ? path : null;

        // All Songs shows a box by the title of its box.def.
        private static string TitleOf(string folder, IEnumerable<SongListNode> nodes)
        {
            SongListNode? FindBox(IEnumerable<SongListNode> candidates)
            {
                foreach (var node in candidates.Where(node => node.Type == NodeType.Box))
                {
                    if (SongPathIdentity.LegacyAliasComparer.Equals(PathOf(node), folder))
                        return node;
                    if (FindBox(node.Children) is { } box)
                        return box;
                }

                return null;
            }

            if (FindBox(nodes) is { } match)
                return match.DisplayTitle;
            var name = Path.GetFileName(folder);
            return name.Length > 0 ? name : folder;
        }
    }
}
