using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// What deleting one library song removes from disk, and the removal
    /// itself. No UI: the prompt reads the plan's counts, the stage decides
    /// when to confirm and execute (spec DTXCX-96 section 2).
    /// </summary>
    /// <remarks>
    /// A chart present at its scanned path must still match the scan's size
    /// and write-time fingerprint. Otherwise the row can be a moved-away
    /// song whose path another chart reused, so Delete is not offered until
    /// a rescan. The plan is a fixed list of files and folders, made when the
    /// prompt opens. <see cref="ExecuteAsync"/> makes it a second time before the
    /// first removal and compares; anything different — a new chart, a folder
    /// that is now a link — deletes nothing. The rules are the scanner's:
    /// containment comes from <see cref="SongLibraryScanner.FindContainingRoot"/>,
    /// the chart list from <see cref="SongAuthors.ChartFilesOf"/>, the owning
    /// set.def from <see cref="SongLibraryScanner.FindOwningSetDefDirectory"/>,
    /// supported extensions from <see cref="DTXChartParser.IsSupportedFile"/>,
    /// and the set.def references from the scanner's own reading
    /// (<see cref="SongLibraryScanner.ReadSetDefReferencedCharts"/>).
    /// </remarks>
    internal sealed class SongDeletion
    {
        private static readonly TimeSpan InUseRetryBudget = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan InUseRetryPoll = TimeSpan.FromMilliseconds(100);

        /// <summary>
        /// Hashing is for small text files — charts and set.def, the files a
        /// same-length rewrite threatens. Audio and video are never read for
        /// their content: prompt-open planning runs on the update thread and
        /// must not stream a whole song's media; those files compare by
        /// length and last write alone.
        /// </summary>
        private const long HashSizeCapBytes = 1024 * 1024;

        private readonly IReadOnlyList<string> _activeRoots;
        private readonly string? _bundledSongsRoot;
        private readonly Action<string> _deleteFile;
        private readonly Action<string> _deleteEmptyDirectory;

        /// <summary>
        /// Creates the deleter. <paramref name="activeRoots"/> and
        /// <paramref name="bundledSongsRoot"/> come from the library.
        /// The file operations are seams: tests inject failures around real
        /// temp folders, production uses <see cref="File.Delete"/> and
        /// <see cref="Directory.Delete(string, bool)"/>.
        /// </summary>
        public SongDeletion(
            IEnumerable<string> activeRoots,
            string? bundledSongsRoot,
            Action<string>? deleteFile = null,
            Action<string>? deleteEmptyDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(activeRoots);

            _activeRoots = activeRoots
                .Where(root => SongPathIdentity.TryNormalize(root, out _))
                .Select(SongPathIdentity.Normalize)
                .ToArray();
            _bundledSongsRoot = SongPathIdentity.TryNormalize(bundledSongsRoot, out var bundled)
                ? bundled
                : null;
            _deleteFile = deleteFile ?? File.Delete;
            _deleteEmptyDirectory = deleteEmptyDirectory ?? (path => Directory.Delete(path, recursive: false));
        }

        /// <summary>
        /// Works out what deleting the song removes. Null when Delete is not
        /// offered: the song is outside every active root, under the bundled
        /// songs folder (compared by real on-disk location, not only the
        /// path), reached through a linked folder below its root, or its
        /// folder's real location cannot be read.
        /// </summary>
        public SongDeletionPlan? CreatePlan(SongListNode song) =>
            CreatePlan(song, out _);

        /// <summary>
        /// <see cref="CreatePlan(SongListNode)"/>, plus whether the missing plan
        /// means the row no longer matches its scan and needs a rescan.
        /// </summary>
        internal SongDeletionPlan? CreatePlan(SongListNode song, out bool rescanNeeded)
        {
            ArgumentNullException.ThrowIfNull(song);
            rescanNeeded = false;

            var chartRecords = SongAuthors.ChartEntitiesOf(song);
            if (chartRecords.Count == 0)
                return null;
            var charts = chartRecords
                .Select(chart => SongPathIdentity.Normalize(chart.FilePath))
                .ToArray();

            // Every chart's folder must pass the same three gates — an
            // active root, not the bundled songs' real location, and no
            // link below that root on the way to the folder. A set.def
            // song whose charts span folders is not offered when any one
            // chart fails; the first chart's root anchors the plan.
            string? root = null;
            var chartFolder = "";
            foreach (var chart in charts)
            {
                if (!SongPathIdentity.TryNormalize(FolderOf(chart), out var chartDirectory))
                    return null;
                var containingRoot = SongLibraryScanner.FindContainingRoot(chartDirectory, _activeRoots);
                if (containingRoot == null ||
                    IsProtectedAsBundled(chartDirectory) ||
                    IsBehindALinkBelowTheRoot(containingRoot, chartDirectory))
                {
                    return null;
                }
                if (root == null)
                {
                    root = containingRoot;
                    chartFolder = chartDirectory;
                }
            }

            // The library row can be older than the file at its path: a song
            // moved away and another chart took the path. A present chart must
            // still carry the scanned fingerprint before any deletion is
            // offered; otherwise only a rescan can say what this song is now.
            if (!PresentChartsMatchScannedFingerprints(chartRecords))
            {
                rescanNeeded = true;
                return null;
            }

            // The song's folder is the one with its chart files. A folder
            // above with a set.def owns it only when the file really names
            // all of the song's charts — the scanner's own reading decides.
            var owningDirectory = SongHierarchyBuilder.FindOwningSetDefDirectory(
                root!, chartFolder, new Dictionary<string, string?>(StringComparer.Ordinal));
            string? owningSetDefPath = null;
            string folder;
            if (owningDirectory == null)
            {
                folder = chartFolder;
                // No folder above claims the song: a set.def beside the
                // charts belongs to the song and goes with the folder,
                // after the files that are not charts (spec section 2).
                var localSetDef = SongFileLookup.Resolve(
                    chartFolder,
                    "set.def",
                    File.Exists,
                    Directory.EnumerateFileSystemEntries);
                if (localSetDef != null)
                    owningSetDefPath = SongPathIdentity.Normalize(localSetDef);
            }
            else
            {
                var setDefPath = SongFileLookup.Resolve(
                    owningDirectory,
                    "set.def",
                    File.Exists,
                    Directory.EnumerateFileSystemEntries);
                var named = setDefPath != null
                    ? SongLibraryScanner.ReadSetDefReferencedCharts(setDefPath)
                    : null;
                if (setDefPath == null || !NamesEveryChart(named!, charts))
                {
                    // A stale set.def copied into the pack names other charts
                    // or none: only the song's chart files go, and the folder
                    // stays with no other charts left to name.
                    return ChartsOnlyPlan(charts, SongDeletionReason.FolderStays);
                }
                owningSetDefPath = SongPathIdentity.Normalize(setDefPath);
                folder = owningDirectory;
            }

            // The whole folder goes unless it is a song root, a box folder,
            // or holds a chart file, at any depth, that is not this song's —
            // the last rule looks at the disk, not only at the library.
            // Root equality follows the platform: on Windows and macOS the
            // library's casing of the root can differ from the disk's, and
            // the root itself must still never go as a whole folder.
            if (SongPathIdentity.LegacyAliasComparer.Equals(folder, root) || IsBoxFolder(folder))
                return ChartsOnlyPlan(charts, SongDeletionReason.FolderStays);

            // The walk identifies paths the way the platform does: the
            // library's chart paths and the set.def's literal casing can
            // differ from the disk on Windows and macOS.
            var chartSet = new HashSet<string>(charts, SongPathIdentity.LegacyAliasComparer);
            var exactOwnedSet = new HashSet<string>(charts, StringComparer.Ordinal);
            if (owningSetDefPath != null)
            {
                chartSet.Add(owningSetDefPath);
                exactOwnedSet.Add(owningSetDefPath);
            }
            var walk = new FolderWalk();
            WalkInto(folder, chartSet, exactOwnedSet, walk);
            if (walk.ForeignChartCount > 0)
                return ChartsOnlyPlan(charts, SongDeletionReason.FolderHasOtherCharts);

            // A stale row can name a folder whose song was moved away and
            // replaced by unrelated files. Without one of the song's charts on
            // disk there is nothing anchoring the folder to the row, so only
            // the stale chart paths may go — never the replacement folder.
            if (!charts.Any(File.Exists))
                return ChartsOnlyPlan(charts, SongDeletionReason.FolderStays);

            // A chart outside the selected folder makes this a charts-only removal:
            // removing that folder wholesale would strand the other folders'
            // media while the prompt and size described only that tree.
            if (!EveryChartIsInsideFolder(charts, folder))
                return ChartsOnlyPlan(charts, SongDeletionReason.FolderStays);

            return WholeFolderPlan(folder, owningSetDefPath, charts, walk);
        }

        /// <summary>
        /// Carries a confirmed plan out. Before the first removal the plan is
        /// made again and compared — including what every entry was on disk
        /// (<see cref="SongDeletionEntry"/>) — and any detected difference deletes
        /// nothing (<see cref="SongDeletionOutcome.FilesChanged"/>). Files go
        /// in the plan's order — other files first, then the set.def and the
        /// chart files, folders last — and the first failure ends it, naming
        /// the path. A file still in use is retried for up to two seconds,
        /// and every attempt, retries included, first re-checks that the
        /// path is still safely inside an active root, so a folder swapped
        /// for a link cannot redirect a deletion outside the root.
        /// </summary>
        public async Task<SongDeletionResult> ExecuteAsync(
            SongListNode song,
            SongDeletionPlan confirmedPlan)
        {
            ArgumentNullException.ThrowIfNull(song);
            ArgumentNullException.ThrowIfNull(confirmedPlan);

            var current = CreatePlan(song);
            if (current == null || !current.SameAs(confirmedPlan))
                return new SongDeletionResult(SongDeletionOutcome.FilesChanged, null);

            foreach (var file in confirmedPlan.Files)
            {
                if (!await DeleteWithRetryAsync(file, _deleteFile))
                    return new SongDeletionResult(SongDeletionOutcome.Failed, file);
            }
            foreach (var folder in confirmedPlan.Folders)
            {
                if (!await DeleteWithRetryAsync(folder, _deleteEmptyDirectory))
                    return new SongDeletionResult(SongDeletionOutcome.Failed, folder);
            }

            return new SongDeletionResult(SongDeletionOutcome.Deleted, null);
        }

        private async Task<bool> DeleteWithRetryAsync(string path, Action<string> delete)
        {
            var started = Stopwatch.StartNew();
            while (true)
            {
                if (IsConfirmedAbsent(path))
                    return true;
                // Containment is re-checked before every attempt, retries
                // included: a link swapped in after the second look must not
                // redirect a deletion outside the root.
                if (!MayStillRemove(path))
                    return false;
                try
                {
                    ClearReadOnlyAttribute(path);
                    delete(path);
                    return true;
                }
                catch (Exception exception)
                {
                    // Already gone is the goal, reached.
                    if (exception is FileNotFoundException or DirectoryNotFoundException)
                        return true;
                    // A file still being read (preview, jacket) or locked:
                    // try again for a short while, then give up on this path.
                    if (exception is not (IOException or UnauthorizedAccessException) ||
                        started.Elapsed >= InUseRetryBudget)
                        return false;
                    await Task.Delay(InUseRetryPoll);
                }
            }
        }

        private static bool IsConfirmedAbsent(string path)
        {
            try
            {
                File.GetAttributes(path);
                return false;
            }
            catch (Exception exception)
            {
                return exception is FileNotFoundException or DirectoryNotFoundException;
            }
        }

        /// <summary>
        /// Clears the read-only attribute the player already confirmed for removal.
        /// Links are skipped: their targets can be outside the active root.
        /// </summary>
        private static void ClearReadOnlyAttribute(string path)
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReadOnly) &&
                !attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }

        /// <summary>
        /// Whether the path is still safe to remove right now: its folder is
        /// in an active root, not the bundled songs' real location, and no
        /// link sits below that root on the way to it (a root that is a link
        /// itself is fine; the entry itself may be a link, which is removed
        /// as a link, never followed). Anything unreadable counts as unsafe.
        /// </summary>
        private bool MayStillRemove(string path)
        {
            if (!SongPathIdentity.TryNormalize(path, out var normalized))
                return false;
            if (!SongPathIdentity.TryNormalize(FolderOf(normalized), out var folder))
                return false;
            var root = SongLibraryScanner.FindContainingRoot(folder, _activeRoots);
            if (root == null || IsProtectedAsBundled(folder))
                return false;
            return !IsBehindALinkBelowTheRoot(root, folder);
        }

        private bool IsProtectedAsBundled(string chartFolder)
        {
            if (_bundledSongsRoot == null || !Directory.Exists(_bundledSongsRoot))
                return false;

            var bundledReal = SongLibraryScanner.TryGetRealPath(_bundledSongsRoot);
            if (bundledReal == null)
                return true;
            var folderReal = SongLibraryScanner.TryGetRealPath(chartFolder);
            if (folderReal == null)
                return true;
            return SongPathIdentity.IsUnderNormalizedRoot(folderReal, bundledReal);
        }

        private static bool IsBehindALinkBelowTheRoot(string root, string folder)
        {
            var relative = Path.GetRelativePath(root, folder);
            if (relative == "." || relative.Length == 0)
                return false;

            var current = root;
            foreach (var segment in relative.Split(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                current = Path.Combine(current, segment);
                if (IsLink(current))
                    return true;
            }
            return false;
        }

        private static bool IsLink(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception)
            {
                // A link that cannot be stat'ed is still a link: links are not followed.
                return true;
            }
        }

        /// <summary>
        /// Whether every chart that exists on disk is still the file the scan
        /// indexed. The persisted size and local write-time reading are the
        /// scanner's fingerprint; a chart without one is unverifiable and must
        /// be scanned again before destructive use. A genuinely missing chart
        /// has no replacement to protect, so it does not fail this check here —
        /// the stale-path rules below keep its folder.
        /// </summary>
        private static bool PresentChartsMatchScannedFingerprints(
            IReadOnlyList<Entities.SongChart> charts)
        {
            foreach (var chart in charts)
            {
                try
                {
                    var path = SongPathIdentity.Normalize(chart.FilePath);
                    if (!File.Exists(path))
                    {
                        // A directory at the chart's path is a replacement too;
                        // only a genuinely absent path has nothing to protect.
                        if (Directory.Exists(path))
                            return false;
                        continue;
                    }
                    var file = new FileInfo(path);
                    if (chart.FileSize <= 0 ||
                        file.Length != chart.FileSize ||
                        !SongLibraryScanner.IsFingerprintTimestamp(file, chart.LastModified))
                    {
                        return false;
                    }
                }
                catch (Exception)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool NamesEveryChart(IReadOnlyList<string> named, IReadOnlyList<string> charts)
        {
            var namedSet = new HashSet<string>(named, SongPathIdentity.LegacyAliasComparer);
            return charts.All(namedSet.Contains);
        }

        private static bool IsBoxFolder(string folder)
        {
            if (Path.GetFileName(folder).StartsWith("DTXFiles.", StringComparison.OrdinalIgnoreCase))
                return true;
            return SongFileLookup.Resolve(
                folder,
                "box.def",
                File.Exists,
                Directory.EnumerateFileSystemEntries) != null;
        }

        private static bool EveryChartIsInsideFolder(IReadOnlyList<string> charts, string folder) =>
            charts.All(chart =>
                SongPathIdentity.TryNormalize(FolderOf(chart), out var chartDirectory) &&
                SongPathIdentity.IsUnderNormalizedRoot(chartDirectory, folder));

        private static void WalkInto(
            string directory,
            HashSet<string> chartSet,
            HashSet<string> exactOwnedSet,
            FolderWalk walk)
        {
            FileSystemInfo[] entries;
            try
            {
                entries = new DirectoryInfo(directory).GetFileSystemInfos();
            }
            catch (Exception)
            {
                // An unreadable subtree may hold another song's charts: the
                // folder stays (conservative).
                walk.ForeignChartCount++;
                return;
            }

            // On a case-sensitive folder hosted by a nominally case-insensitive
            // platform, two distinct entries can both compare as the library's
            // chart path. One exact spelling is the song's own chart; every
            // other spelling is a foreign chart and keeps the folder.
            var filePaths = entries
                .Where(entry => entry is not DirectoryInfo)
                .Select(entry => SongPathIdentity.Normalize(entry.FullName))
                .ToArray();
            walk.ForeignChartCount += CountForeignCaseCollisions(
                filePaths,
                exactOwnedSet,
                SongPathIdentity.LegacyAliasComparer);

            foreach (var entry in entries)
            {
                var path = SongPathIdentity.Normalize(entry.FullName);
                var isLink = entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
                if (entry is DirectoryInfo directoryEntry)
                {
                    // Links are not followed and not descended: the link
                    // itself is removed as a link, by empty-folder delete.
                    walk.Folders.Add(path);
                    if (!isLink)
                        WalkInto(directoryEntry.FullName, chartSet, exactOwnedSet, walk);
                    continue;
                }

                if (!isLink)
                    walk.SizeBytes += TryFileLength(entry.FullName);
                if (chartSet.Contains(path))
                    continue;
                walk.OtherFiles.Add(path);
                // A supported chart file the library does not know — a new
                // one, an unreadable one, or a link to one — keeps the
                // folder safe from whole-folder deletion.
                if (DTXChartParser.IsSupportedFile(path))
                    walk.ForeignChartCount++;
            }
        }

        /// <summary>
        /// Supported chart entries and foreign set.def spellings in case-colliding
        /// groups, excluding spellings the song itself exactly owns. Separated from
        /// the directory walk so the collision rule is testable on hosts whose
        /// filesystems cannot create one.
        /// </summary>
        internal static int CountForeignCaseCollisions(
            IReadOnlyCollection<string> filePaths,
            ISet<string> exactOwnedSet,
            StringComparer aliasComparer) =>
            filePaths
                .GroupBy(path => path, aliasComparer)
                .Where(group => group.Count() > 1)
                .SelectMany(group => group)
                .Count(path => !exactOwnedSet.Contains(path) &&
                    (DTXChartParser.IsSupportedFile(path) || IsSetDefFileName(path)));

        private static bool IsSetDefFileName(string path) =>
            string.Equals(Path.GetFileName(path), "set.def", StringComparison.OrdinalIgnoreCase);

        private static SongDeletionPlan ChartsOnlyPlan(
            IReadOnlyList<string> charts,
            SongDeletionReason reason)
        {
            var files = charts
                .OrderBy(path => path, SongPathIdentity.CanonicalComparer)
                .ToArray();
            return new SongDeletionPlan
            {
                Folder = null,
                Files = files,
                Folders = Array.Empty<string>(),
                Entries = files.Select(DescribeEntry).ToArray(),
                ChartCount = charts.Count,
                FileCount = files.Length,
                SizeBytes = files.Sum(TryFileLength),
                Reason = reason,
            };
        }

        private static SongDeletionPlan WholeFolderPlan(
            string folder,
            string? owningSetDefPath,
            IReadOnlyList<string> charts,
            FolderWalk walk)
        {
            var files = walk.OtherFiles
                .OrderBy(path => path, SongPathIdentity.CanonicalComparer)
                .ToList();
            if (owningSetDefPath != null)
                files.Add(owningSetDefPath);
            foreach (var chart in charts.OrderBy(path => path, SongPathIdentity.CanonicalComparer))
                files.Add(chart);

            // A folder only once it is empty: children first (a child's path
            // is strictly longer; the ordinal tie-break keeps equal-length
            // siblings deterministic), the song's folder last.
            var folders = walk.Folders
                .OrderByDescending(path => path.Length)
                .ThenBy(path => path, StringComparer.Ordinal)
                .ToList();
            folders.Add(folder);

            return new SongDeletionPlan
            {
                Folder = folder,
                Files = files,
                Folders = folders,
                Entries = files.Select(DescribeEntry)
                    .Concat(folders.Select(DescribeEntry))
                    .ToArray(),
                ChartCount = charts.Count,
                FileCount = files.Count,
                SizeBytes = walk.SizeBytes,
                Reason = SongDeletionReason.WholeFolder,
            };
        }

        /// <summary>
        /// What a planned path is on disk right now: a plain file, with its
        /// length, last write and — for a small chart or set.def (see
        /// <see cref="HashSizeCapBytes"/>) — SHA-256 content hash; or a
        /// directory, or a link.
        /// </summary>
        private static SongDeletionEntry DescribeEntry(string path)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Exists)
                {
                    return file.Attributes.HasFlag(FileAttributes.ReparsePoint)
                        ? new SongDeletionEntry(path, SongDeletionEntryKind.Link, 0, 0)
                        : new SongDeletionEntry(
                            path,
                            SongDeletionEntryKind.File,
                            file.Length,
                            file.LastWriteTimeUtc.Ticks,
                            ShouldHashContent(path, file.Length) ? TryHashContent(path) : null);
                }
                var directory = new DirectoryInfo(path);
                if (directory.Exists)
                {
                    return directory.Attributes.HasFlag(FileAttributes.ReparsePoint)
                        ? new SongDeletionEntry(path, SongDeletionEntryKind.Link, 0, 0)
                        : new SongDeletionEntry(path, SongDeletionEntryKind.Directory, 0, 0);
                }
            }
            catch (Exception)
            {
                // A path that cannot be stat'ed at all is recorded as a bare
                // file, which cannot match a readable confirmed entry.
            }
            return new SongDeletionEntry(path, SongDeletionEntryKind.File, 0, 0);
        }

        private static long TryFileLength(string path)
        {
            try
            {
                return new FileInfo(path).Length;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static bool ShouldHashContent(string path, long length) =>
            length <= HashSizeCapBytes &&
            (DTXChartParser.IsSupportedFile(path) || IsSetDefFileName(path));

        /// <summary>
        /// The file's SHA-256 content, streamed. Null when the content cannot
        /// be read right now (locked, vanished): no hash is an unknown, not a
        /// difference — the comparison falls back to length and last write
        /// (<see cref="SongDeletionPlan.SameAs"/>), so a file locked between
        /// the two plans still matches and the in-use retry stays reachable.
        /// </summary>
        private static string? TryHashContent(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                return Convert.ToHexString(SHA256.HashData(stream));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string FolderOf(string path) =>
            Path.GetDirectoryName(path) ?? "";

        /// <summary>What one walk of the song's folder found on disk.</summary>
        private sealed class FolderWalk
        {
            /// <summary>Files and file links that are not the song's charts.</summary>
            public List<string> OtherFiles { get; } = new();

            /// <summary>Subfolders and directory links, real or not.</summary>
            public List<string> Folders { get; } = new();

            public int ForeignChartCount { get; set; }
            public long SizeBytes { get; set; }
        }
    }

    /// <summary>What kind of file-system entry a plan entry was at plan time.</summary>
    internal enum SongDeletionEntryKind
    {
        File,
        Directory,
        Link,
    }

    /// <summary>
    /// One planned path as it was on disk when the plan was made: what it
    /// is, and for a plain file its length, last write and — for a small
    /// chart or set.def — SHA-256 content hash. Two plans of the same removal must
    /// describe the same entries, so a chart rewritten with the same length
    /// — where NTFS may defer the timestamp update and leave the last write
    /// identical — or a folder swapped for a link counts as a change even
    /// when every path and count is unchanged. A file whose content cannot
    /// be read (locked, vanished) or is above the hashing cap records no
    /// hash; a missing hash is an unknown, not a difference — see
    /// <see cref="SongDeletionPlan.SameAs"/>.
    /// </summary>
    internal sealed record SongDeletionEntry(
        string Path,
        SongDeletionEntryKind Kind,
        long SizeBytes,
        long ModifiedTicks,
        string? ContentHash = null);

    /// <summary>
    /// The fixed deletion list made when the prompt opens, with the counts the
    /// prompt shows. Files are ordered: other files first, then the set.def
    /// and the chart files. Folders are ordered deepest-first, the song's
    /// folder last, and a folder goes only once it is empty.
    /// </summary>
    internal sealed class SongDeletionPlan
    {
        /// <summary>The song's folder, or null when only the chart files go.</summary>
        public string? Folder { get; init; }

        /// <summary>
        /// Why the plan is what it is: which of spec section 5's line 2 texts
        /// the prompt shows.
        /// </summary>
        public SongDeletionReason Reason { get; init; }

        public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();

        public IReadOnlyList<string> Folders { get; init; } = Array.Empty<string>();

        /// <summary>
        /// What every path was on disk at plan time, in the plan's order:
        /// the files first, then the folders.
        /// </summary>
        public IReadOnlyList<SongDeletionEntry> Entries { get; init; } =
            Array.Empty<SongDeletionEntry>();

        public int ChartCount { get; init; }

        public int FileCount { get; init; }

        public long SizeBytes { get; init; }

        public bool DeletesWholeFolder => Folder != null;

        /// <summary>
        /// Whether two plans describe exactly the same removal, down to what
        /// every entry was on disk. A content hash is compared only when both
        /// plans have one: a missing hash (the file was locked, vanished, or
        /// above the hashing cap at plan time) is an unknown, not a change, so
        /// those entries match on length and last write alone and a file an
        /// exclusive holder has locked does not abort the removal before the
        /// in-use retry can run.
        /// </summary>
        public bool SameAs(SongDeletionPlan? other) =>
            other != null &&
            Folder == other.Folder &&
            Reason == other.Reason &&
            ChartCount == other.ChartCount &&
            FileCount == other.FileCount &&
            SizeBytes == other.SizeBytes &&
            Files.SequenceEqual(other.Files, StringComparer.Ordinal) &&
            Folders.SequenceEqual(other.Folders, StringComparer.Ordinal) &&
            SameEntries(Entries, other.Entries);

        private static bool SameEntries(
            IReadOnlyList<SongDeletionEntry> left,
            IReadOnlyList<SongDeletionEntry> right)
        {
            if (left.Count != right.Count)
                return false;
            for (var i = 0; i < left.Count; i++)
            {
                if (!SameEntry(left[i], right[i]))
                    return false;
            }
            return true;
        }

        private static bool SameEntry(SongDeletionEntry left, SongDeletionEntry right) =>
            left.Path == right.Path &&
            left.Kind == right.Kind &&
            left.SizeBytes == right.SizeBytes &&
            left.ModifiedTicks == right.ModifiedTicks &&
            (left.ContentHash == null || right.ContentHash == null ||
             left.ContentHash == right.ContentHash);
    }

    /// <summary>
    /// Why the plan removes what it removes: which of spec section 5's line 2
    /// texts the prompt shows.
    /// </summary>
    internal enum SongDeletionReason
    {
        /// <summary>The whole folder goes.</summary>
        WholeFolder,

        /// <summary>Only the song's chart files go: the folder holds a chart that is not this song's.</summary>
        FolderHasOtherCharts,

        /// <summary>
        /// Only the song's chart files go and no other charts remain to name:
        /// a box folder or song root keeps the folder, as does an owning
        /// set.def above that does not name every chart of the song.
        /// </summary>
        FolderStays,
    }

    internal enum SongDeletionOutcome
    {
        /// <summary>Every file and folder on the plan went.</summary>
        Deleted,

        /// <summary>A path could not be deleted; everything after it stays.</summary>
        Failed,

        /// <summary>The song's files changed since the plan was confirmed; nothing was deleted.</summary>
        FilesChanged,
    }

    /// <param name="FileName">The path that could not be deleted, when Failed.</param>
    internal sealed record SongDeletionResult(SongDeletionOutcome Outcome, string? FileName);
}
