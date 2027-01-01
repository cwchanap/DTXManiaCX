using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Keeps the player's chart authors in a small JSON file. Read once at the start; a save
    /// writes a new file and moves it over the old one. A file that cannot be read is never
    /// written to, so nothing in it is lost.
    /// </summary>
    public sealed class SongAuthorStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            // Keeps Japanese names readable in the file, which no web page reads.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly string _path;
        private readonly ILogger _logger;
        private volatile SongAuthors _current;

        private SongAuthorStore(string path, SongAuthors current, bool canSave, ILogger logger)
        {
            _path = path;
            _current = current;
            CanSave = canSave;
            _logger = logger;
        }

        /// <summary>The authors as last saved. Can be read from any thread.</summary>
        internal SongAuthors Current => _current;

        /// <summary>False if the file exists but could not be read.</summary>
        internal bool CanSave { get; }

        internal static SongAuthorStore Load(string path, ILogger? logger = null)
        {
            logger ??= NullLogger.Instance;
            try
            {
                var file = JsonSerializer.Deserialize<AuthorsFile>(File.ReadAllText(path), JsonOptions)
                    ?? throw new JsonException("The file holds no authors.");
                return new SongAuthorStore(
                    path,
                    new SongAuthors(file.Songs ?? new(), file.Folders ?? new(), file.Online ?? new()),
                    canSave: true,
                    logger);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                // Not File.Exists: that is false too for a file that is there but out of reach.
                return new SongAuthorStore(path, SongAuthors.Empty, canSave: true, logger);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or JsonException)
            {
                logger.LogWarning(exception, "Could not read the chart authors in {Path}; the file is left as it is", path);
                return new SongAuthorStore(path, SongAuthors.Empty, canSave: false, logger);
            }
        }

        /// <summary>
        /// Writes the authors to the file and makes them the current ones. If that fails,
        /// file and current authors stay as they were.
        /// </summary>
        internal bool TrySave(SongAuthors authors)
        {
            if (!CanSave)
                return false;

            var temporaryPath = _path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var file = new AuthorsFile(
                    Sorted(authors.Songs), Sorted(authors.Folders), Sorted(authors.Online));
                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(file, JsonOptions));
                File.Move(temporaryPath, _path, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception, "Could not save the chart authors to {Path}", _path);
                return false;
            }

            _current = authors;
            return true;
        }

        /// <summary>
        /// Replaces the list's authors by chart file when <paramref name="online"/> is given and
        /// differs from what is saved. Without a list (null) the file and the saved list's
        /// authors stay as they are. Returns false only when a change was needed and could not
        /// be written; the file and current authors then stay as they were.
        /// </summary>
        internal bool TryReplaceOnlineAuthors(IEnumerable<KeyValuePair<string, string>>? online)
        {
            if (online is null)
                return true;
            if (!CanSave)
                return false;

            var current = _current;
            var updated = current.WithOnline(online);
            if (updated.HasSameOnline(current))
                return true;
            return TrySave(updated);
        }

        // Written in the order the entries are added in.
        private static Dictionary<string, string> Sorted(IReadOnlyDictionary<string, string> settings) =>
            new(settings.OrderBy(setting => setting.Key, StringComparer.Ordinal));

        // Not sorted dictionaries: read back, those compare paths by the current culture, and
        // in Japanese ハッピー and はっぴー would be one folder.
        private sealed record AuthorsFile(
            Dictionary<string, string>? Songs,
            Dictionary<string, string>? Folders,
            Dictionary<string, string>? Online);
    }
}
