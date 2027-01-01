using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Exact-first resolution of authored song-file references (SET.def chart
    /// entries, #WAV/#AVI/#PREVIEW/#PREIMAGE values, conventional preview and
    /// jacket names, literal set.def/box.def discovery). The existing exact
    /// path wins whenever it opens, so behavior on case-insensitive volumes is
    /// unchanged; otherwise the immediate directory is enumerated (no search
    /// pattern) and literal <see cref="Path.GetFileName"/> entries are matched
    /// with <see cref="StringComparer.OrdinalIgnoreCase"/>. Only missing path
    /// segments are resolved, the correct file kind is required, and an
    /// ambiguous (non-unique) match keeps the existing missing-asset handling
    /// by returning null. There is no recursive basename search and no glob,
    /// and no OS flag: exact-first preserves case-insensitive-volume behavior
    /// and the fallback (paid only on an exact miss, immediate directory
    /// only) supports case-sensitive volumes on every OS.
    /// </summary>
    /// <remarks>
    /// Existence and directory-listing arrive as injectable seams so the
    /// exact/fallback/ambiguous branches unit-test on every runner; actual
    /// collisions are covered on Linux. Rejected references (rooted
    /// — including Windows drive-letter/UNC forms on Unix — or escaping the
    /// base directory) return null BEFORE any enumeration, so the listing seam
    /// is never invoked for them.
    /// </remarks>
    internal static class SongFileLookup
    {
        /// <summary>
        /// Resolves <paramref name="relativePath"/> under
        /// <paramref name="directory"/>, requiring the result to name a file.
        /// Returns the resolved on-disk path, or null when the reference is
        /// rejected, missing, or ambiguous (callers keep their existing
        /// missing-asset handling). Never throws for bad input; null delegates
        /// throw <see cref="ArgumentNullException"/>.
        /// </summary>
        internal static string? Resolve(
            string directory,
            string relativePath,
            Func<string, bool> fileExists,
            Func<string, IEnumerable<string>> listEntries)
        {
            ArgumentNullException.ThrowIfNull(fileExists);
            ArgumentNullException.ThrowIfNull(listEntries);
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(relativePath))
            {
                return null;
            }

            // Authored separators first: DTX-family files use backslashes,
            // which Path.Combine on non-Windows would treat literally.
            var normalized = relativePath.Replace('\\', '/');
            if (IsRootedReference(relativePath, normalized))
            {
                return null;
            }

            // Collapse empty segments from repeated (or trailing) separators
            // instead of rejecting the reference: `Charts//song.dtx` named an
            // existing chart the previous scanner normalized and imported, so
            // rejecting it here would drop the chart on rescan. Rooted
            // references were already rejected above, and containment below
            // still runs before any lookup. `.` segments are dropped the
            // same way (`./preview.wav` is a valid authored reference that
            // must still reach the case-insensitive fallback); `..` segments
            // are kept so containment and the fallback gate below see them.
            var segments = normalized
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Where(segment => !string.Equals(segment, ".", StringComparison.Ordinal))
                .ToArray();
            if (segments.Length == 0)
            {
                return null;
            }

            string baseDirectory;
            string combined;
            try
            {
                baseDirectory = Path.GetFullPath(directory);
                combined = Path.GetFullPath(Path.Combine(
                    new[] { directory }.Concat(segments).ToArray()));
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException
                    or PathTooLongException or IOException)
            {
                return null;
            }

            // Lexical containment BEFORE any enumeration: an escaping
            // reference (e.g. ../outside.dtx) never reaches the listing seam.
            if (!IsUnder(combined, baseDirectory))
            {
                return null;
            }

            if (IsUsableFile(combined, fileExists))
            {
                return combined;
            }

            // `..` segments never enumerate: only the exact path above may
            // resolve them, so fallback traversal cannot leave the base
            // directory and then land back inside it. (`.` segments were
            // already filtered out above, so they reach this walk.)
            if (segments.Any(segment =>
                    string.Equals(segment, "..", StringComparison.Ordinal)))
            {
                return null;
            }

            return WalkSegments(
                baseDirectory, segments, baseDirectory, directoryExists: null, fileExists, listEntries);
        }

        /// <summary>
        /// Resolves an absolute file path exact-first, then walks its segments
        /// from the volume root, matching each missing directory — and the leaf
        /// file — uniquely and case-insensitively. Rooted #PREIMAGE references
        /// and parent-relative references after lexical <c>..</c> collapse use
        /// this; contained relative references keep <see cref="Resolve"/>.
        /// Exact directories are accepted by existence (no listing), so a
        /// traverse-only ancestor does not block resolution; directories are
        /// only listed when a segment actually needs a case-insensitive match.
        /// Returns the resolved on-disk path, or null when the path is rejected,
        /// missing, or ambiguous. Never throws for bad input; null delegates
        /// throw <see cref="ArgumentNullException"/>.
        /// </summary>
        internal static string? ResolveAbsolute(
            string path,
            Func<string, bool> fileExists,
            Func<string, IEnumerable<string>> listEntries,
            Func<string, bool>? directoryExists = null)
        {
            ArgumentNullException.ThrowIfNull(fileExists);
            ArgumentNullException.ThrowIfNull(listEntries);
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException
                    or PathTooLongException or IOException)
            {
                return null;
            }

            if (IsUsableFile(fullPath, fileExists))
            {
                return fullPath;
            }

            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            var segments = fullPath[root.Length..]
                .Split(
                    new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                    StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                return null;
            }

            try
            {
                return WalkSegments(
                    root, segments, containmentBase: null, directoryExists ?? Directory.Exists,
                    fileExists, listEntries);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException
                    or PathTooLongException or IOException)
            {
                return null;
            }
        }

        private static string? WalkSegments(
            string startDirectory,
            IReadOnlyList<string> segments,
            string? containmentBase,
            Func<string, bool>? directoryExists,
            Func<string, bool> fileExists,
            Func<string, IEnumerable<string>> listEntries)
        {
            var current = startDirectory;
            for (var index = 0; index < segments.Count; index++)
            {
                var last = index == segments.Count - 1;
                var exact = Path.Combine(current, segments[index]);
                if (last)
                {
                    // The exact leaf wins even when a differently-cased
                    // sibling exists: Audio/song.dtx must not turn ambiguous
                    // when Audio/SONG.DTX sits next to it on disk. Only a
                    // missing exact leaf falls back to the unique
                    // case-insensitive match. Containment holds: `..`
                    // segments return above and the parent chain is checked.
                    if (IsUsableFile(exact, fileExists))
                    {
                        return exact;
                    }

                    var fallback = MatchUniqueEntry(current, segments[index], listEntries);
                    if (fallback is null || !IsUsableFile(fallback, fileExists))
                    {
                        return null;
                    }

                    // Recheck after fallback: the match came from the listed
                    // directory by construction, but the seam is untrusted.
                    return containmentBase is null || IsUnder(fallback, containmentBase)
                        ? fallback
                        : null;
                }

                if (IsUsableDirectory(exact, directoryExists, listEntries))
                {
                    current = Path.GetFullPath(exact);
                    continue;
                }

                var intermediate = MatchUniqueEntry(current, segments[index], listEntries);
                if (intermediate is null
                    || !IsUsableDirectory(intermediate, directoryExists, listEntries))
                {
                    return null;
                }

                current = Path.GetFullPath(intermediate);
                if (containmentBase != null && !IsUnder(current, containmentBase))
                {
                    return null;
                }
            }

            return null;
        }

        /// <summary>
        /// Rejects rooted references, including Windows drive-letter
        /// (<c>C:/x</c>, <c>C:x</c>) and UNC (<c>//server/x</c>) forms that
        /// <see cref="Path.IsPathRooted(string?)"/> does not flag on Unix.
        /// </summary>
        private static bool IsRootedReference(string original, string normalized)
        {
            if (Path.IsPathRooted(original) || Path.IsPathRooted(normalized))
            {
                return true;
            }

            return normalized.Length >= 2
                && normalized[1] == ':'
                && char.IsAsciiLetter(normalized[0]);
        }

        private static bool IsUsableFile(string path, Func<string, bool> fileExists)
        {
            try
            {
                return fileExists(path);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException
                    or PathTooLongException or IOException
                    or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// The unique immediate child whose file name matches
        /// <paramref name="segment"/> case-insensitively, or null when there
        /// is none or more than one (ambiguous keeps missing-asset handling).
        /// A unique directory-name match is returned for intermediate segments;
        /// the caller kind-checks it with <see cref="IsUsableDirectory"/>.
        /// Listing failures mean missing, never an exception.
        /// </summary>
        private static string? MatchUniqueEntry(
            string current,
            string segment,
            Func<string, IEnumerable<string>> listEntries)
        {
            List<string> entries;
            try
            {
                entries = listEntries(current).ToList();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            string? match = null;
            foreach (var entry in entries)
            {
                string fileName;
                try
                {
                    fileName = Path.GetFileName(entry);
                }
                catch (Exception exception) when (
                    exception is ArgumentException or NotSupportedException
                        or PathTooLongException)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(fileName) ||
                    !fileName.Equals(segment, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (match != null)
                {
                    return null;
                }

                match = Path.Combine(current, fileName);
            }

            return match;
        }

        /// <summary>
        /// A path names a directory when the existence seam accepts it without
        /// listing (the real <see cref="Directory.Exists(string)"/> for absolute
        /// lookups) or, for contained lookups and seam-less inputs, when it
        /// lists. Traverse-only exact ancestors therefore resolve without being
        /// enumerated.
        /// </summary>
        private static bool IsUsableDirectory(
            string path,
            Func<string, bool>? directoryExists,
            Func<string, IEnumerable<string>> listEntries)
        {
            if (directoryExists != null)
            {
                try
                {
                    if (directoryExists(path))
                    {
                        return true;
                    }
                }
                catch (Exception exception) when (
                    exception is ArgumentException or NotSupportedException
                        or PathTooLongException or IOException
                        or UnauthorizedAccessException)
                {
                }
            }

            return IsListableDirectory(path, listEntries);
        }

        /// <summary>
        /// A path counts as a directory when it lists: this is the
        /// intermediate-segment kind check, needing no extra seam.
        /// </summary>
        private static bool IsListableDirectory(
            string path,
            Func<string, IEnumerable<string>> listEntries)
        {
            try
            {
                foreach (var _ in listEntries(path))
                {
                    break;
                }

                return true;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool IsUnder(string path, string baseDirectory)
        {
            var relative = Path.GetRelativePath(baseDirectory, path);
            return relative != "."
                && relative != ".."
                && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !Path.IsPathRooted(relative);
        }
    }
}
