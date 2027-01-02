using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Who made the charts: a name for a chart file or for a folder on disk, or an empty
    /// text for "no author", set by the player; then the online list's author by chart file,
    /// the weakest source. The nearest setting counts: the song's own files, then the
    /// folder they are in, then each folder above, then the list. Immutable.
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
            Enumerable.Empty<KeyValuePair<string, string>>(),
            Enumerable.Empty<KeyValuePair<string, string>>());

        private readonly Dictionary<string, string> _songs;
        private readonly Dictionary<string, string> _folders;
        private readonly Dictionary<string, string> _online;

        /// <summary>Cleans the paths and names, and leaves out what is not a path.</summary>
        internal SongAuthors(
            IEnumerable<KeyValuePair<string, string>> songs,
            IEnumerable<KeyValuePair<string, string>> folders,
            IEnumerable<KeyValuePair<string, string>>? online = null)
        {
            _songs = Clean(songs);
            _folders = Clean(folders);
            _online = Clean(online ?? Enumerable.Empty<KeyValuePair<string, string>>());
        }

        // Takes the clean maps as they are: one that is changed afterwards must be a copy.
        private SongAuthors(
            Dictionary<string, string> songs,
            Dictionary<string, string> folders,
            Dictionary<string, string> online)
        {
            _songs = songs;
            _folders = folders;
            _online = online;
        }

        /// <summary>The settings by chart file.</summary>
        internal IReadOnlyDictionary<string, string> Songs => _songs;

        /// <summary>The settings by folder.</summary>
        internal IReadOnlyDictionary<string, string> Folders => _folders;

        /// <summary>The online list's authors by local chart file, the weakest source.</summary>
        internal IReadOnlyDictionary<string, string> Online => _online;

        /// <summary>The author of a song, empty if it has none.</summary>
        internal string Of(SongListNode song)
        {
            var files = ChartFilesOf(song);
            foreach (var file in files)
            {
                if (_songs.TryGetValue(file, out var name))
                    return name;
            }

            if (files.Count == 0)
                return CleanName(song.OnlineSong?.Author);

            var folder = NearestFolderSetting(Path.GetDirectoryName(files[0]));
            if (folder != null)
                return folder;

            foreach (var file in files)
            {
                if (_online.TryGetValue(file, out var name))
                    return name;
            }

            return "";
        }

        /// <summary>The author a folder's songs have unless something nearer is set.</summary>
        internal string OfFolder(string folder) =>
            NearestFolderSetting(SongPathIdentity.Normalize(folder)) ?? "";

        /// <summary>The setting of the folder itself, or null if it has none.</summary>
        internal string? OwnOfFolder(string folder) =>
            SongPathIdentity.TryNormalize(folder, out var path) ? _folders.GetValueOrDefault(path) : null;

        /// <summary>
        /// Sets a song's author on all its chart files. A name that the song would have
        /// anyway removes its own setting, so that it follows its folder or the list again.
        /// </summary>
        internal SongAuthors WithSong(SongListNode song, string name)
        {
            var files = ChartFilesOf(song);
            if (files.Count == 0)
                return this;

            var changed = new SongAuthors(Copy(_songs), _folders, _online);
            foreach (var file in files)
                changed._songs.Remove(file);
            if (!IsSameName(changed.Of(song), name))
            {
                foreach (var file in files)
                    changed._songs[file] = CleanName(name);
            }

            return changed;
        }

        /// <summary>
        /// Sets a folder's author, in the same way as <see cref="WithSong"/>. The list's
        /// authors do not count here: a folder set on nothing above leaves nothing behind.
        /// </summary>
        internal SongAuthors WithFolder(string folder, string name)
        {
            var path = SongPathIdentity.Normalize(folder);
            var changed = new SongAuthors(_songs, Copy(_folders), _online);
            changed._folders.Remove(path);
            if (!IsSameName(changed.NearestFolderSetting(path) ?? "", name))
                changed._folders[path] = CleanName(name);
            return changed;
        }

        /// <summary>Replaces the online list's authors by chart file as a whole.</summary>
        internal SongAuthors WithOnline(IEnumerable<KeyValuePair<string, string>> online) =>
            new(_songs, _folders, Clean(online));

        /// <summary>Whether this is the online map held now; its paths and names must be clean.</summary>
        internal bool HasSameOnline(IReadOnlyDictionary<string, string> online) => SameSettings(_online, online);

        /// <summary>
        /// The charts of a song with usable paths, in cleaned-path order. The song counts
        /// as being in the folder of the first one.
        /// </summary>
        internal static IReadOnlyList<Entities.SongChart> ChartEntitiesOf(SongListNode song) =>
            NormalizedChartsOf(song).Select(entry => entry.Chart).ToArray();

        /// <summary>
        /// The cleaned paths of a song's chart files, in path order.
        /// </summary>
        internal static IReadOnlyList<string> ChartFilesOf(SongListNode song) =>
            NormalizedChartsOf(song).Select(entry => entry.Path).ToArray();

        /// <summary>
        /// The chart entities a song offers, before path cleaning and sorting: the warm
        /// rebuild's existing charts, else the song's charts, else its primary chart.
        /// </summary>
        internal static IEnumerable<Entities.SongChart> RawChartsOf(SongListNode song)
        {
            IEnumerable<Entities.SongChart>? charts = song.ExistingCharts ?? song.DatabaseSong?.Charts;
            if (charts?.Any() == true)
                return charts;
            return song.DatabaseChart is { } only ? [only] : [];
        }

        private static IEnumerable<(Entities.SongChart Chart, string Path)> NormalizedChartsOf(SongListNode song)
        {
            var valid = new List<(Entities.SongChart Chart, string Path)>();
            foreach (var chart in RawChartsOf(song))
            {
                if (SongPathIdentity.TryNormalize(chart.FilePath, out var path))
                    valid.Add((chart, path));
            }

            return valid.OrderBy(entry => entry.Path, SongPathIdentity.CanonicalComparer);
        }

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

        private string? NearestFolderSetting(string? folder)
        {
            if (_folders.Count == 0)
                return null;

            for (; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
            {
                if (_folders.TryGetValue(folder, out var name))
                    return name;
            }

            return null;
        }

        private static bool SameSettings(
            IReadOnlyDictionary<string, string> first,
            IReadOnlyDictionary<string, string> second)
        {
            if (first.Count != second.Count)
                return false;
            foreach (var (path, name) in first)
            {
                if (!second.TryGetValue(path, out var other)
                    || !string.Equals(name, other, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static Dictionary<string, string> Copy(Dictionary<string, string> settings) =>
            new(settings, settings.Comparer);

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
