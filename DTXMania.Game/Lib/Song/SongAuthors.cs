using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Who made the charts, as set by the player: a name for a chart file or for a folder on
    /// disk, or an empty text for "no author". The nearest setting counts: the song's own
    /// files, then the folder they are in, then each folder above. Immutable.
    /// <para>
    /// Songs passed in must be the library's own nodes. An entry of a level folder, or a row
    /// that Recent or Bookmarks loaded earlier, may not know all files of its song.
    /// </para>
    /// </summary>
    public sealed class SongAuthors
    {
        internal const int MaxNameLength = 40;

        internal static readonly SongAuthors Empty = new(
            Enumerable.Empty<KeyValuePair<string, string>>(),
            Enumerable.Empty<KeyValuePair<string, string>>());

        private readonly Dictionary<string, string> _songs;
        private readonly Dictionary<string, string> _folders;

        /// <summary>Cleans the paths and names, and leaves out what is not a path.</summary>
        internal SongAuthors(
            IEnumerable<KeyValuePair<string, string>> songs,
            IEnumerable<KeyValuePair<string, string>> folders)
        {
            _songs = Clean(songs);
            _folders = Clean(folders);
        }

        /// <summary>The settings by chart file.</summary>
        internal IReadOnlyDictionary<string, string> Songs => _songs;

        /// <summary>The settings by folder.</summary>
        internal IReadOnlyDictionary<string, string> Folders => _folders;

        /// <summary>The author of a song, empty if it has none.</summary>
        internal string Of(SongListNode song)
        {
            var files = ChartFilesOf(song);
            foreach (var file in files)
            {
                if (_songs.TryGetValue(file, out var name))
                    return name;
            }

            return files.Count > 0 ? NearestFolderSetting(Path.GetDirectoryName(files[0])) : "";
        }

        /// <summary>The author a folder's songs have unless something nearer is set.</summary>
        internal string OfFolder(string folder) => NearestFolderSetting(SongPathIdentity.Normalize(folder));

        /// <summary>The setting of the folder itself, or null if it has none.</summary>
        internal string? OwnOfFolder(string folder) =>
            SongPathIdentity.TryNormalize(folder, out var path) ? _folders.GetValueOrDefault(path) : null;

        /// <summary>
        /// Sets a song's author on all its chart files. A name that the song would have
        /// anyway removes its own setting, so that it follows its folder again.
        /// </summary>
        internal SongAuthors WithSong(SongListNode song, string name)
        {
            var files = ChartFilesOf(song);
            if (files.Count == 0)
                return this;

            var changed = new SongAuthors(_songs, _folders);
            foreach (var file in files)
                changed._songs.Remove(file);
            if (!IsSameName(changed.Of(song), name))
            {
                foreach (var file in files)
                    changed._songs[file] = CleanName(name);
            }

            return changed;
        }

        /// <summary>Sets a folder's author, in the same way as <see cref="WithSong"/>.</summary>
        internal SongAuthors WithFolder(string folder, string name)
        {
            var path = SongPathIdentity.Normalize(folder);
            var changed = new SongAuthors(_songs, _folders);
            changed._folders.Remove(path);
            if (!IsSameName(changed.NearestFolderSetting(path), name))
                changed._folders[path] = CleanName(name);
            return changed;
        }

        /// <summary>
        /// The charts of a song with usable paths, in cleaned-path order. The song counts
        /// as being in the folder of the first one.
        /// </summary>
        internal static IReadOnlyList<Entities.SongChart> ChartEntitiesOf(SongListNode song)
        {
            var charts = song.ExistingCharts ?? song.DatabaseSong?.Charts?.ToArray();
            if (charts is not { Length: > 0 })
                charts = song.DatabaseChart is { } only ? new[] { only } : Array.Empty<Entities.SongChart>();

            return charts
                .Where(chart => SongPathIdentity.TryNormalize(chart.FilePath, out _))
                .OrderBy(chart => SongPathIdentity.Normalize(chart.FilePath), SongPathIdentity.CanonicalComparer)
                .ToArray();
        }

        /// <summary>
        /// The cleaned paths of a song's chart files, in path order.
        /// </summary>
        internal static IReadOnlyList<string> ChartFilesOf(SongListNode song) =>
            ChartEntitiesOf(song)
                .Select(chart => SongPathIdentity.Normalize(chart.FilePath))
                .ToArray();

        /// <summary>A name without outer spaces and not longer than the limit.</summary>
        internal static string CleanName(string? name)
        {
            var clean = name?.Trim() ?? "";
            if (clean.Length <= MaxNameLength)
                return clean;

            int length = char.IsHighSurrogate(clean[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
            return clean[..length].TrimEnd();
        }

        /// <summary>Whether two names are the same author: case and outer spaces do not count.</summary>
        internal static bool IsSameName(string first, string second) =>
            string.Equals(first.Trim(), second.Trim(), StringComparison.OrdinalIgnoreCase);

        private string NearestFolderSetting(string? folder)
        {
            if (_folders.Count == 0)
                return "";

            for (; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
            {
                if (_folders.TryGetValue(folder, out var name))
                    return name;
            }

            return "";
        }

        private static Dictionary<string, string> Clean(IEnumerable<KeyValuePair<string, string>> settings)
        {
            var clean = new Dictionary<string, string>(SongPathIdentity.LegacyAliasComparer);
            foreach (var (path, name) in settings)
            {
                if (SongPathIdentity.TryNormalize(path, out var normalized))
                    clean[normalized] = CleanName(name);
            }

            return clean;
        }
    }
}
