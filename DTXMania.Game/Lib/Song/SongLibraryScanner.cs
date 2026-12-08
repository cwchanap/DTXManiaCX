using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Import;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using SongScoreEntity = DTXMania.Game.Lib.Song.Entities.SongScore;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Stateless filesystem traversal, chart inventory and cache-freshness
    /// checking for the song library (HPA-801 Decision B/D). Builds one
    /// <see cref="SongEnumerationBatch"/> per scan and answers
    /// <see cref="NeedsEnumerationAsync"/>; it owns no locks, no cancellation
    /// sources, no publication and no score state — those stay with
    /// <see cref="SongLibrary"/>, the sole scan-transaction owner. All mutable
    /// file I/O (chart parsing, file and directory enumeration) arrives through
    /// constructor delegates, and SET.def/box.def reading uses the same
    /// library-owned <see cref="SongDefinitionReader"/> instance as the
    /// hierarchy builder.
    /// </summary>
    internal sealed class SongLibraryScanner
    {
        private readonly SongDatabase _database;
        private readonly SongCatalogStore _catalog;
        private readonly SongHierarchyBuilder _hierarchy;
        private readonly SongRootPolicy _rootPolicy;
        private readonly SongDefinitionReader _definitions;
        private readonly ILogger _logger;

        // Constructor seams (HPA-801 Decision E): immutable per instance so
        // tests inject collaborators exactly once, at construction.
        private readonly Func<string, Task<(SongEntity song, SongChart chart)>>
            _parseSongEntitiesAsync;

        private readonly Func<string, IEnumerable<string>> _enumerateFiles;

        private readonly Func<string, IEnumerable<string>> _enumerateDirectories;

        /// <summary>
        /// Creates the scanner. <paramref name="definitions"/> is the library's
        /// one shared definition reader (HPA-801 Decision C), so the cold scan
        /// and the warm hierarchy builder follow the same ReadAllLines seam and
        /// encoding-fallback rules.
        /// </summary>
        public SongLibraryScanner(
            SongDatabase database,
            SongCatalogStore catalog,
            SongHierarchyBuilder hierarchy,
            SongRootPolicy rootPolicy,
            SongDefinitionReader definitions,
            ILogger? logger = null,
            Func<string, Task<(SongEntity song, SongChart chart)>>? parseSongEntitiesAsync = null,
            Func<string, IEnumerable<string>>? enumerateFiles = null,
            Func<string, IEnumerable<string>>? enumerateDirectories = null)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _hierarchy = hierarchy ?? throw new ArgumentNullException(nameof(hierarchy));
            _rootPolicy = rootPolicy ?? throw new ArgumentNullException(nameof(rootPolicy));
            _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
            _logger = logger ?? NullLogger<SongLibraryScanner>.Instance;
            _parseSongEntitiesAsync = parseSongEntitiesAsync
                ?? DTXChartParser.ParseSongEntitiesAsync;
            _enumerateFiles = enumerateFiles ?? Directory.EnumerateFiles;
            _enumerateDirectories = enumerateDirectories ?? Directory.EnumerateDirectories;
        }

        #region Batch Building

        internal async Task<SongEnumerationBatch> BuildEnumerationBatchAsync(
            string[] searchPaths,
            IProgress<EnumerationProgress>? progress,
            CancellationToken cancellationToken)
        {
            var builder = CreateBatchBuilder(searchPaths);
            var rootHeaders = await _hierarchy.ResolveSongRootHeadersOrNullAsync(
                builder.ActiveRoots,
                cancellationToken).ConfigureAwait(false);

            foreach (var root in builder.ActiveRoots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rootBox = rootHeaders != null &&
                    rootHeaders.TryGetValue(root, out var header)
                    ? _hierarchy.CreateSongRootBoxNode(root, header)
                    : null;
                await EnumerateDirectoryIntoBatchAsync(
                    root,
                    rootBox,
                    builder,
                    progress,
                    cancellationToken).ConfigureAwait(false);
                if (rootBox != null && rootBox.Children.Count > 0)
                    AddNodeToBatch(builder, parent: null, rootBox);
            }

            return builder.Complete();
        }

        private sealed class SongEnumerationBatchBuilder
        {
            public SongEnumerationBatchBuilder(
                IReadOnlyList<string> activeRoots,
                List<SongEnumerationError>? errors = null)
            {
                ActiveRoots = activeRoots;
                if (errors != null)
                    Errors.AddRange(errors);
            }

            public IReadOnlyList<string> ActiveRoots { get; }
            public HashSet<string> DiscoveredChartPaths { get; } =
                new(SongPathIdentity.CanonicalComparer);
            public List<SongImportCandidate> Candidates { get; } = new();
            public List<SongListNode> RootNodes { get; } = new();
            public List<PendingSongNode> PendingSongs { get; } = new();
            public List<SongEnumerationError> Errors { get; } = new();
            public HashSet<string> RejectedChartPaths { get; } =
                new(SongPathIdentity.CanonicalComparer);

            public SongEnumerationBatch Complete()
            {
                return new SongEnumerationBatch
                {
                    ActiveRoots = ActiveRoots,
                    DiscoveredChartPaths = DiscoveredChartPaths,
                    Candidates = Candidates,
                    RootNodes = RootNodes,
                    PendingSongs = PendingSongs,
                    Errors = Errors,
                    RejectedChartPaths = RejectedChartPaths,
                    IsComplete = true
                };
            }
        }

        private sealed class TemporaryPendingGroup
        {
            public TemporaryPendingGroup(
                string groupKey,
                SongListNode placeholder)
            {
                GroupKey = groupKey;
                Placeholder = placeholder;
            }

            public string GroupKey { get; }
            public SongListNode Placeholder { get; }
            public List<string> OrderedChartPaths { get; } = new();
        }

        private SongEnumerationBatchBuilder CreateBatchBuilder(
            IEnumerable<string> searchPaths)
        {
            ArgumentNullException.ThrowIfNull(searchPaths);
            var configuredRoots = searchPaths.ToArray();
            var validation = _rootPolicy.Validate(configuredRoots);
            var errors = new List<SongEnumerationError>();
            foreach (var diagnostic in validation.Diagnostics)
            {
                if (diagnostic.IsWarning)
                    continue;

                var error = new SongEnumerationError(
                    diagnostic.Path,
                    diagnostic.Message,
                    IsRootFailure: true);
                errors.Add(error);
            }

            var activeRoots = new List<string>();
            foreach (var normalizedRoot in validation.CanonicalRoots)
            {
                var probe = _rootPolicy.Probe(normalizedRoot);
                if (probe.Availability == SongRootAvailability.Available)
                {
                    activeRoots.Add(normalizedRoot);
                    continue;
                }

                var message = probe.Availability == SongRootAvailability.Missing
                    ? $"Configured song root does not exist: {normalizedRoot}"
                    : $"Cannot read configured song root ({probe.Reason}): {normalizedRoot}";
                var error = new SongEnumerationError(
                    normalizedRoot,
                    message,
                    IsRootFailure: true);
                errors.Add(error);
            }

            return new SongEnumerationBatchBuilder(activeRoots, errors);
        }

        private async Task EnumerateDirectoryIntoBatchAsync(
            string directoryPath,
            SongListNode? parent,
            SongEnumerationBatchBuilder builder,
            IProgress<EnumerationProgress>? progress,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var setDefPath = Path.Combine(directoryPath, "set.def");
            if (File.Exists(setDefPath))
            {
                await ParseSetDefinitionIntoBatchAsync(
                    setDefPath,
                    parent,
                    builder,
                    progress,
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            var subdirectories = _enumerateDirectories(directoryPath)
                .Select(SongPathIdentity.Normalize)
                .OrderBy(path => path, SongPathIdentity.CanonicalComparer)
                .ToArray();
            foreach (var subdirectoryPath in subdirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var directory = new DirectoryInfo(subdirectoryPath);
                var boxDefPath = Path.Combine(subdirectoryPath, "box.def");
                var isBox = directory.Name.StartsWith(
                    "DTXFiles.",
                    StringComparison.OrdinalIgnoreCase) ||
                    File.Exists(boxDefPath);
                if (!isBox)
                {
                    await EnumerateDirectoryIntoBatchAsync(
                        subdirectoryPath,
                        parent,
                        builder,
                        progress,
                        cancellationToken).ConfigureAwait(false);
                    continue;
                }

                BoxDefinition? boxDefinition = null;
                if (File.Exists(boxDefPath))
                {
                    try
                    {
                        boxDefinition = await _definitions.ParseBoxDefinitionAsync(
                            boxDefPath,
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        builder.Errors.Add(new SongEnumerationError(
                            SongPathIdentity.Normalize(boxDefPath),
                            exception.Message,
                            IsRootFailure: false));
                    }
                }

                var boxNode = _hierarchy.CreateBoxNodeFromDirectory(
                    directory,
                    parent,
                    boxDefinition);
                await EnumerateDirectoryIntoBatchAsync(
                    subdirectoryPath,
                    boxNode,
                    builder,
                    progress,
                    cancellationToken).ConfigureAwait(false);
                if (boxNode.Children.Count > 0)
                    AddNodeToBatch(builder, parent, boxNode);
            }

            var groups = new Dictionary<string, TemporaryPendingGroup>(
                StringComparer.Ordinal);
            var files = _enumerateFiles(directoryPath)
                .Where(DTXChartParser.IsSupportedFile)
                .Select(SongPathIdentity.Normalize)
                .OrderBy(path => path, SongPathIdentity.CanonicalComparer)
                .ToArray();
            foreach (var normalizedPath in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                builder.DiscoveredChartPaths.Add(normalizedPath);
                var fileName = Path.GetFileName(normalizedPath);
                try
                {
                    var (song, chart) = await _parseSongEntitiesAsync(
                        normalizedPath).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    chart.FilePath = normalizedPath;
                    var groupKey = SongPathIdentity.ForOrdinaryChart(
                        normalizedPath,
                        song.Title,
                        song.Artist);
                    if (!groups.TryGetValue(groupKey, out var group))
                    {
                        var placeholder = CreateTemporarySongNode(
                            song,
                            chart,
                            parent);
                        group = new TemporaryPendingGroup(
                            groupKey,
                            placeholder);
                        groups.Add(groupKey, group);
                        AddNodeToBatch(builder, parent, placeholder);
                    }

                    var groupOrder = group.OrderedChartPaths.Count;
                    group.OrderedChartPaths.Add(normalizedPath);
                    AddTemporaryScore(
                        group.Placeholder,
                        chart,
                        groupOrder);
                    builder.Candidates.Add(new SongImportCandidate(
                        song,
                        chart,
                        normalizedPath,
                        groupKey,
                        groupOrder));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (UnplayableTabException exception)
                {
                    RejectUnplayableTab(builder, normalizedPath, exception);
                }
                catch (Exception exception)
                {
                    builder.Errors.Add(new SongEnumerationError(
                        normalizedPath,
                        exception.Message,
                        IsRootFailure: false));
                }

                progress?.Report(new EnumerationProgress
                {
                    CurrentFile = fileName,
                    CurrentDirectory = directoryPath,
                    ProcessedCount = builder.DiscoveredChartPaths.Count,
                    DiscoveredSongs = builder.Candidates.Count
                });
            }

            foreach (var group in groups.Values)
            {
                builder.PendingSongs.Add(new PendingSongNode(
                    group.GroupKey,
                    group.Placeholder,
                    group.OrderedChartPaths));
            }
        }

        private async Task ParseSetDefinitionIntoBatchAsync(
            string setDefPath,
            SongListNode? parent,
            SongEnumerationBatchBuilder builder,
            IProgress<EnumerationProgress>? progress,
            CancellationToken cancellationToken)
        {
            SetDefLines setDefLines;
            try
            {
                // SongDefinitionReader owns SET.def decoding: each line is
                // strict-decoded independently (UTF-8, then Shift_JIS) so one
                // corrupt byte cannot force the whole file through a wrong
                // encoding, and best-effort lines are flagged unreliable
                // (HPA-732).
                setDefLines = await _definitions.ReadSetDefLinesAsync(
                    setDefPath,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                ProtectSupportedChartPathsInSubtree(
                    Path.GetDirectoryName(setDefPath) ?? "",
                    builder,
                    cancellationToken);
                builder.Errors.Add(new SongEnumerationError(
                    SongPathIdentity.Normalize(setDefPath),
                    exception.Message,
                    IsRootFailure: false));
                return;
            }

            var directory = Path.GetDirectoryName(setDefPath) ?? "";
            var normalizedSetDefDirectory = SongPathIdentity.Normalize(directory);
            var groupKey = SongPathIdentity.ForSetDefinition(setDefPath);

            string setTitle;
            Dictionary<int, (string label, string file)> difficulties;
            try
            {
                // Only strictly-decoded lines contribute authored values: a
                // best-effort line's TITLE/LABEL text may be mojibake and
                // must not override the chart's own header values (HPA-732).
                (setTitle, difficulties) = _definitions.ParseSetDefContent(
                    ReliableSetDefLines(setDefLines),
                    cancellationToken);

                // A best-effort line can still carry a correct #LnFILE — a
                // noncanonical CP932 alias decodes to the right filename —
                // so each is verified against the filesystem rather than
                // trusted or dropped: a resolvable reference is adopted like
                // a reliable one, while anything unverifiable protects the
                // subtree like an unreadable set.def instead of letting a
                // guessed filename remove charts and scores on rescan.
                if (!TryAdoptVerifiableSetDefFiles(
                        setDefLines,
                        directory,
                        normalizedSetDefDirectory,
                        difficulties,
                        cancellationToken))
                {
                    ProtectSupportedChartPathsInSubtree(
                        directory,
                        builder,
                        cancellationToken);
                    builder.Errors.Add(new SongEnumerationError(
                        SongPathIdentity.Normalize(setDefPath),
                        "SET.def contains text that could not be decoded reliably; its charts were preserved without re-import.",
                        IsRootFailure: false));
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                ProtectSupportedChartPathsInSubtree(
                    directory,
                    builder,
                    cancellationToken);
                builder.Errors.Add(new SongEnumerationError(
                    SongPathIdentity.Normalize(setDefPath),
                    exception.Message,
                    IsRootFailure: false));
                return;
            }

            SongListNode? placeholder = null;
            var orderedPaths = new List<string>();
            var orderedDifficulties = difficulties
                .OrderBy(difficulty => difficulty.Key)
                .ToArray();
            foreach (var difficulty in orderedDifficulties)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var level = difficulty.Key;
                var (label, fileName) = difficulty.Value;
                if (string.IsNullOrWhiteSpace(fileName))
                    continue;

                // Reject absolute set.def chart references outright.
                // Path.Combine silently overrides the set.def directory when
                // the second argument is rooted, which would let an absolute
                // path point anywhere on disk.
                if (Path.IsPathRooted(fileName))
                {
                    continue;
                }

                var path = SongPathIdentity.Normalize(
                    Path.Combine(directory, fileName));
                if (!DTXChartParser.IsSupportedFile(path) ||
                    !File.Exists(path))
                {
                    continue;
                }

                // Reject set.def chart references that escape the directory
                // containing the set.def. A reference like
                // ../Sibling/chart.dtx (still inside the active root) creates a
                // duplicate placeholder: one under the set.def's directory, one
                // under the chart's own directory. Both resolve to the single
                // persisted chart in the freshly published hierarchy, but on a
                // cached restart the chart is placed only by its physical
                // path, so the duplicate/misplaced node disappears — an
                // inconsistency between fresh publish and cached
                // reconstruction. Valid child paths (e.g. charts/basic.dtx)
                // are permitted.
                if (!SongPathIdentity.IsUnderNormalizedRoot(
                        path,
                        normalizedSetDefDirectory))
                {
                    continue;
                }

                builder.DiscoveredChartPaths.Add(path);
                var groupOrder = orderedPaths.Count;
                orderedPaths.Add(path);
                try
                {
                    var (song, chart) = await _parseSongEntitiesAsync(path)
                        .ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    chart.FilePath = path;
                    chart.DifficultyLevel = level;
                    // A nonblank SET.def #LnLABEL is the authored difficulty
                    // name and overrides any #DLABEL the chart declares; a
                    // missing or blank label leaves the header value in place.
                    var setDefLabel = label.Trim();
                    // Labels arrive only from strictly-decoded lines, but a
                    // BOM-detected UTF-16/UTF-8 read is trusted wholesale and
                    // can still carry a literal U+FFFD; keep the chart's own
                    // #DLABEL rather than persisting replacement characters
                    // (HPA-732).
                    if (setDefLabel.Length > 0 && !setDefLabel.Contains('\uFFFD'))
                    {
                        chart.DifficultyLabel = SongChartHelper.CapDifficultyLabel(setDefLabel);
                    }

                    if (!string.IsNullOrWhiteSpace(setTitle))
                        song.Title = setTitle;
                    else if (string.IsNullOrWhiteSpace(song.Title))
                        song.Title = new DirectoryInfo(directory).Name;

                    placeholder ??= CreateTemporarySongNode(
                        song,
                        chart,
                        parent);
                    AddTemporaryScore(
                        placeholder,
                        chart,
                        groupOrder);
                    builder.Candidates.Add(new SongImportCandidate(
                        song,
                        chart,
                        path,
                        groupKey,
                        groupOrder));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (UnplayableTabException exception)
                {
                    RejectUnplayableTab(builder, path, exception);
                }
                catch (Exception exception)
                {
                    builder.Errors.Add(new SongEnumerationError(
                        path,
                        exception.Message,
                        IsRootFailure: false));
                }

                progress?.Report(new EnumerationProgress
                {
                    CurrentFile = Path.GetFileName(path),
                    CurrentDirectory = directory,
                    ProcessedCount = builder.DiscoveredChartPaths.Count,
                    DiscoveredSongs = builder.Candidates.Count
                });
            }

            if (placeholder == null)
                return;

            AddNodeToBatch(builder, parent, placeholder);
            builder.PendingSongs.Add(new PendingSongNode(
                groupKey,
                placeholder,
                orderedPaths));
        }

        /// <summary>
        /// Projects a <see cref="SetDefLines"/> read down to the lines a strict
        /// encoding candidate accepted, so best-effort lines cannot contribute
        /// TITLE/LABEL/FILE values to <see cref="SongDefinitionReader.ParseSetDefContent"/>.
        /// </summary>
        private static string[] ReliableSetDefLines(SetDefLines setDefLines)
        {
            var reliable = new List<string>(setDefLines.Lines.Length);
            for (var i = 0; i < setDefLines.Lines.Length; i++)
            {
                if (setDefLines.Reliable[i])
                    reliable.Add(setDefLines.Lines[i]);
            }

            return reliable.ToArray();
        }

        /// <summary>
        /// Verifies the chart references carried by best-effort (unreliable)
        /// SET.def lines against the filesystem, adopting the ones that
        /// resolve into <paramref name="difficulties"/> so
        /// <see cref="ParseSetDefinitionIntoBatchAsync"/> imports them like
        /// reliable references. The decoded filename is only a guess — the
        /// best-fit decoder can even swallow characters (82 2E decodes to a
        /// single '・', eating the '.') — so a reference is adopted only when
        /// it passes every check the reliable path applies AND resolves to a
        /// file that exists. Any other outcome means the line's true target
        /// is unknowable and the set.def's chart list cannot be trusted:
        /// returns false so the caller protects the subtree like an
        /// unreadable set.def instead of letting a guessed filename remove
        /// charts and scores on rescan (HPA-732).
        /// </summary>
        private bool TryAdoptVerifiableSetDefFiles(
            SetDefLines setDefLines,
            string directory,
            string normalizedSetDefDirectory,
            Dictionary<int, (string label, string file)> difficulties,
            CancellationToken cancellationToken)
        {
            for (var i = 0; i < setDefLines.Lines.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (setDefLines.Reliable[i])
                    continue;

                var line = setDefLines.Lines[i];
                var trimmedLine = line.Trim();
                // Comments and plain text cannot reference a chart.
                if (trimmedLine.Length == 0 ||
                    trimmedLine.StartsWith("//", StringComparison.Ordinal) ||
                    !(trimmedLine.StartsWith("#", StringComparison.Ordinal) ||
                      trimmedLine.Contains('#')))
                {
                    continue;
                }

                if (!_definitions.TryParseSetDefCommand(line, out var command, out var fileName))
                {
                    // A '#' line with no parseable command might be a corrupt
                    // FILE reference; its chart list cannot be trusted.
                    return false;
                }

                // TITLE and LABEL values never reference chart files; their
                // best-effort text is simply not used.
                if (command == "TITLE" || command.EndsWith("LABEL", StringComparison.Ordinal))
                    continue;

                if (!command.EndsWith("FILE", StringComparison.Ordinal) ||
                    !SongDefinitionReader.TryParseSetDefLevel(command, out var level))
                {
                    // An unrecognized command on an unreliable line cannot be
                    // told apart from a corrupt FILE reference.
                    return false;
                }

                // Mirror the main loop's reference validation, but every
                // failure protects instead of skipping: absolute paths,
                // unsupported files, escapes outside the set.def directory
                // and missing files are all unverifiable guesses here.
                if (string.IsNullOrWhiteSpace(fileName) || Path.IsPathRooted(fileName))
                    return false;
                var path = SongPathIdentity.Normalize(Path.Combine(directory, fileName));
                if (!DTXChartParser.IsSupportedFile(path) ||
                    !SongPathIdentity.IsUnderNormalizedRoot(path, normalizedSetDefDirectory) ||
                    !File.Exists(path))
                {
                    return false;
                }

                // The filesystem verified the decoded filename, so the
                // reference is as trustworthy as a reliable one. Reliable
                // entries already parsed keep precedence.
                if (!difficulties.TryGetValue(level, out var existing) ||
                    string.IsNullOrEmpty(existing.file))
                {
                    var label = difficulties.TryGetValue(level, out var current) &&
                        current.label != null
                        ? current.label
                        : "";
                    difficulties[level] = (label, fileName);
                }
            }

            return true;
        }

        private void ProtectSupportedChartPathsInSubtree(
            string directoryPath,
            SongEnumerationBatchBuilder builder,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var path in _enumerateFiles(directoryPath)
                .Where(DTXChartParser.IsSupportedFile)
                .Select(SongPathIdentity.Normalize)
                .OrderBy(path => path, SongPathIdentity.CanonicalComparer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                builder.DiscoveredChartPaths.Add(path);
            }

            foreach (var subdirectory in _enumerateDirectories(directoryPath)
                .Select(SongPathIdentity.Normalize)
                .OrderBy(path => path, SongPathIdentity.CanonicalComparer))
            {
                ProtectSupportedChartPathsInSubtree(
                    subdirectory,
                    builder,
                    cancellationToken);
            }
        }

        private static SongListNode CreateTemporarySongNode(
            SongEntity song,
            SongChart chart,
            SongListNode? parent)
        {
            var node = SongListNode.CreateSongNode(
                song,
                chart,
                hydratePersistedScores: false);
            node.Scores = new SongScoreEntity?[5];
            node.PublishScoreVariants(
                Array.Empty<KeyValuePair<ScoreVariantKey, SongScoreEntity>>());
            node.Parent = parent;
            node.DatabaseSongId = null;
            return node;
        }

        private static void AddTemporaryScore(
            SongListNode node,
            SongChart chart,
            int scoreIndex)
        {
            if (scoreIndex < 0 || scoreIndex >= node.Scores.Length)
                return;

            var (instrument, difficultyLevel) =
                SongHierarchyBuilder.GetPrimaryInstrumentAndDifficulty(chart);
            var label = SongChartHelper.GetDisplayName(chart);
            node.DifficultyLabels[scoreIndex] = label;
            node.SetScore(scoreIndex, new SongScoreEntity
            {
                Instrument = instrument,
                DifficultyLevel = difficultyLevel,
                DifficultyLabel = label
            });
        }

        /// <summary>
        /// A tab with no playable drum part is a stable result, not a
        /// recoverable error (HPA-693): it does not hold back its root's
        /// watermark, and dropping it from the discovered paths removes any
        /// row left from when the tab had drums. The freshness check adds the
        /// persisted per-root rejected count to the database chart count,
        /// because the inventory still counts the file.
        /// </summary>
        private static void RejectUnplayableTab(
            SongEnumerationBatchBuilder builder,
            string path,
            UnplayableTabException exception)
        {
            builder.DiscoveredChartPaths.Remove(path);
            builder.RejectedChartPaths.Add(path);
        }

        private static void AddNodeToBatch(
            SongEnumerationBatchBuilder builder,
            SongListNode? parent,
            SongListNode node)
        {
            if (parent != null)
            {
                if (!parent.Children.Contains(node))
                    parent.AddChild(node);
                return;
            }

            if (!builder.RootNodes.Contains(node))
            {
                node.Parent = null;
                node.BreadcrumbPath = node.Title;
                builder.RootNodes.Add(node);
            }
        }

        #endregion

        #region Cache Freshness

        /// <summary>
        /// Checks if enumeration is needed based on database accessibility,
        /// song presence and filesystem changes since the last scan.
        /// </summary>
        public async Task<bool> NeedsEnumerationAsync(string[] searchPaths, bool forceEnumeration = false)
        {
            try
            {
                if (forceEnumeration)
                {
                    return true;
                }

                // Check if database service exists and is accessible
                if (!await _database.CanConnectAsync())
                {
                    return true;
                }

                // Cache freshness must evaluate the same canonical root set as database
                // hierarchy rebuilds and filesystem enumeration. Otherwise duplicate or
                // overlapping configured roots can double-count charts here while the
                // published library only contains one root identity.
                var canonicalRoots = _rootPolicy.Validate(searchPaths)
                    .CanonicalRoots
                    .ToArray();

                // An accessible but empty catalog cannot back a warm start even
                // when roots carry watermarks (every song pruned): enumerate
                // instead of publishing an empty hierarchy. Persisted
                // rejected-tab counts are the exception: a catalog the last
                // scan itself emptied by rejecting every tab is a stable result
                // the freshness check below can reuse, so startup does not
                // re-enumerate unchanged files just to rediscover them.
                if (!await _catalog.HasAnySongsAsync()
                    && await _catalog.GetRejectedChartCountAsync(canonicalRoots)
                        .ConfigureAwait(false) == 0)
                {
                    return true;
                }

                // Check for filesystem changes by comparing directory modification times
                var changeDetected = await DetectFilesystemChangesAsync(canonicalRoots);
                if (changeDetected)
                {
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error checking enumeration need");
                return true; // Default to enumeration if we can't determine
            }
        }

        /// <summary>
        /// Checks if files in the database still exist at their recorded paths
        /// This detects when files have been moved or deleted.
        /// <para>
        /// Only charts whose <see cref="SongChart.FilePath"/> resides under one of
        /// <paramref name="activeRoots"/> are checked. Charts belonging to removed
        /// (retained) roots are intentionally skipped: their files are expected to be
        /// absent from the active root set, and flagging them as missing would force a
        /// full rescan on every startup. This mirrors the active-root scoping already
        /// applied to the filesystem and database chart counts in
        /// <see cref="DetectFilesystemChangesAsync"/>.
        /// </summary>
        private async Task<bool> CheckDatabaseFilesStillExist(
            IReadOnlyList<string> activeRoots,
            IReadOnlyList<ChartInventoryEntry> inventoryCharts)
        {
            try
            {
                var charts = await _catalog.GetActiveChartsAsync(activeRoots);

                // Paths already assigned to a catalog row belong to that row:
                // an identical untouched copy of a moved chart must not count
                // as a move candidate or break the unique-match tie-break,
                // which would leave the moved chart unrepaired and lose its
                // scores to the rescan.
                var ownedPaths = new HashSet<string>(SongPathIdentity.CanonicalComparer);
                foreach (var ownedChart in charts)
                {
                    if (SongPathIdentity.TryNormalize(ownedChart.FilePath, out var ownedPath))
                    {
                        ownedPaths.Add(ownedPath);
                    }
                }

                // Built once for the whole freshness pass: a set.def's authored
                // spelling can alias an owned chart's file where the volume folds
                // case or Unicode form, across both the filename and parent
                // directory. Grouping full owned paths by Unicode-normalized,
                // case-folded directory lets the ownership check skip folder/file
                // resolution entirely when no owned path in that folder bucket can
                // alias the candidate. Rebuilding per missing chart would re-run
                // one normalization per owned path per missing chart.
                var ownedPathsByFoldedDirectory =
                    BuildOwnedPathsByFoldedDirectory(ownedPaths);

                int missingFiles = 0;
                int updatedFiles = 0;
                int totalFiles = 0;
                var repairs = new List<(SongChart Chart, string NewPath, string ClaimKey)>();
                var claimsByPath = new Dictionary<string, int>(
                    SongPathIdentity.CanonicalComparer);

                foreach (var chart in charts)
                {
                    totalFiles++;
                    if (!string.IsNullOrEmpty(chart.FilePath) && !File.Exists(chart.FilePath))
                    {
                        // File is missing from recorded path - collect ALL verified
                        // destination matches for this row so contention counting sees
                        // every file the row could claim, even when the row itself
                        // has multiple matches (or an unresolved competing candidate)
                        // and cannot be repaired.
                        var matchResult = FindMovedFileMatches(
                            chart, inventoryCharts, ownedPaths, ownedPathsByFoldedDirectory);

                        foreach (var claimKey in matchResult.BestByIdentity.Keys)
                        {
                            claimsByPath[claimKey] =
                                claimsByPath.GetValueOrDefault(claimKey) + 1;
                        }

                        if (!matchResult.HasUnresolvedCompetingCandidate &&
                            matchResult.BestByIdentity.Count == 1)
                        {
                            var only = matchResult.BestByIdentity.First();
                            repairs.Add((chart, only.Value.Path, only.Key));
                        }
                        else
                        {
                            missingFiles++;
                        }
                    }
                }

                // Two missing rows can verify against the same file (identical
                // copies of a chart under two deleted directories, one
                // reappearing elsewhere, or one row matching X and Y while
                // another row matches only X). Persisting in row order would
                // let a row steal a contested file and lose the other row's
                // scores to the rescan. A contested file has no provable owner,
                // so every claim on it is left missing for the rescan to resolve.
                var uncontestedRepairs =
                    new List<(SongChart Chart, string NewPath, string ClaimKey)>(repairs.Count);
                foreach (var repair in repairs)
                {
                    if (claimsByPath[repair.ClaimKey] > 1)
                    {
                        missingFiles++;
                    }
                    else
                    {
                        uncontestedRepairs.Add(repair);
                    }
                }

                // Found the file in a new location - update database in a single
                // transactional batch so catalog ownership is loaded and indexed
                // once per pass. Only repairs that persist count: failed saves
                // stay missing so the rescan still runs.
                var (repairedCount, failedRepairCount) =
                    await RepairMovedChartsBatchAsync(uncontestedRepairs);
                updatedFiles += repairedCount;
                missingFiles += failedRepairCount;


                // Return true if we had missing files OR updated file paths (both require re-enumeration)
                return missingFiles > 0 || updatedFiles > 0;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error checking database file existence");
                // If we can't check, assume no changes to avoid unnecessary re-enumeration
                return false;
            }
        }

        private readonly record struct MovedFileMatchResult(
            Dictionary<string, (string Path, int Score)> BestByIdentity,
            bool HasUnresolvedCompetingCandidate);

        /// <summary>
        /// Attempts to find a moved file inside the chart inventory the
        /// freshness check already walked — exactly the files a rescan would
        /// import. Returns the new path only when exactly one candidate
        /// verifies against the persisted chart fingerprint; null otherwise,
        /// leaving the missing row for the normal rescan to recreate rather
        /// than redirecting it to an unrelated same-named chart.
        /// <para>
        /// Restricting candidates to <paramref name="inventoryCharts"/> matters
        /// beyond precision: a same-named file the importer would ignore
        /// (unreferenced in a set.def directory, inside an unreadable subtree)
        /// can neither be the repair target nor break the unique-match
        /// tie-break, because the rescan would never attach the row to it.
        /// </para>
        /// </summary>
        private string? FindMovedFile(
            SongChart missingChart,
            IReadOnlyList<ChartInventoryEntry> inventoryCharts,
            ISet<string> ownedPaths,
            IReadOnlyDictionary<string, List<string>> ownedPathsByFoldedDirectory)
        {
            var matchResult = FindMovedFileMatches(
                missingChart, inventoryCharts, ownedPaths, ownedPathsByFoldedDirectory);
            return !matchResult.HasUnresolvedCompetingCandidate &&
                matchResult.BestByIdentity.Count == 1
                ? matchResult.BestByIdentity.Values.First().Path
                : null;
        }

        private MovedFileMatchResult FindMovedFileMatches(
            SongChart missingChart,
            IReadOnlyList<ChartInventoryEntry> inventoryCharts,
            ISet<string> ownedPaths,
            IReadOnlyDictionary<string, List<string>> ownedPathsByFoldedDirectory)
        {
            var originalPath = missingChart.FilePath;
            try
            {
                var empty = new Dictionary<string, (string Path, int Score)>(
                    SongPathIdentity.CanonicalComparer);
                var fileName = Path.GetFileName(originalPath);
                if (string.IsNullOrEmpty(fileName))
                    return new MovedFileMatchResult(empty, false);

                var normalizedFileName = TryNormalizeUnicode(fileName);

                var verified = new List<string>();
                var hasUnresolvedCompetingCandidate = false;

                foreach (var entry in inventoryCharts)
                {
                    // Filename prefilter: it admits every spelling the
                    // verifier can prove — case aliases where the volume
                    // folds case, and normalization aliases where it folds
                    // Unicode form (a recorded NFC path matching a file
                    // stored NFD on APFS) — so the verifier below decides
                    // identity, then skips the FileInfo probe for every
                    // non-matching entry.
                    var entryName = Path.GetFileName(entry.Path);
                    if (!SongPathIdentity.LegacyAliasComparer.Equals(
                            fileName,
                            entryName) &&
                        (entryName == null ||
                            !FoldedNameEquals(entryName, normalizedFileName)))
                    {
                        continue;
                    }

                    // A path owned by another chart row is that row's file:
                    // it can neither be the repair target nor break the
                    // unique-match tie-break. When ownership cannot be settled
                    // (e.g., an un-listable folder beside a potentially
                    // aliasing owned chart), the candidate cannot become the
                    // repair target, yet if it still matches the missing
                    // chart's fingerprint it must veto any repair elsewhere.
                    var ownership = GetCandidateOwnership(
                        entry.Path, ownedPaths, ownedPathsByFoldedDirectory);
                    if (ownership == CandidateOwnership.Owned)
                    {
                        continue;
                    }
                    if (ownership == CandidateOwnership.Unresolved)
                    {
                        if (IsPotentiallyMatchingUnresolvedCandidate(missingChart, entry.Path))
                        {
                            hasUnresolvedCompetingCandidate = true;
                        }
                        continue;
                    }

                    if (IsVerifiedMoveCandidate(missingChart, entry.Path))
                    {
                        verified.Add(entry.Path);
                    }
                }

                // Where the volume folds spellings, several authored
                // inventory paths can verify against one filesystem entry —
                // a set.def listing 'charts/basic.dtx' and 'Charts/BASIC.DTX'
                // emits both. Counting authored paths would veto a repair they
                // all agree on, so candidates collapse by their resolved
                // on-disk path identity; genuinely distinct files keep
                // distinct identities and still veto, since identical copies
                // have no provable owner. The persisted path prefers the
                // spelling matching the most trailing on-disk path segments
                // (filename and parent directories), keeping the first match
                // on ties.
                var bestByIdentity = new Dictionary<string, (string Path, int Score)>(
                    SongPathIdentity.CanonicalComparer);
                foreach (var path in verified)
                {
                    var identity = ResolvedPathIdentity(path);
                    var matchScore = CountMatchingTrailingPathSegments(path, identity);
                    if (!bestByIdentity.TryGetValue(identity, out var existing) ||
                        matchScore > existing.Score)
                    {
                        bestByIdentity[identity] = (path, matchScore);
                    }
                }

                return new MovedFileMatchResult(
                    bestByIdentity,
                    hasUnresolvedCompetingCandidate);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error finding moved file {OriginalPath}", originalPath);
                return new MovedFileMatchResult(
                    new Dictionary<string, (string Path, int Score)>(
                        SongPathIdentity.CanonicalComparer),
                    false);
            }
        }

        /// <summary>
        /// Groups owned chart paths by their Unicode-normalized, case-folded
        /// parent directory so <see cref="GetCandidateOwnership"/> can skip
        /// folder/file resolution whenever no owned path in a candidate's
        /// directory bucket can alias it. Built once per freshness pass and
        /// shared by every missing chart's move search.
        /// </summary>
        private Dictionary<string, List<string>> BuildOwnedPathsByFoldedDirectory(
            ISet<string> ownedPaths)
        {
            var ownedPathsByFoldedDirectory =
                new Dictionary<string, List<string>>(
                    StringComparer.OrdinalIgnoreCase);
            foreach (var ownedPath in ownedPaths)
            {
                var ownedDirectory = Path.GetDirectoryName(ownedPath);
                var ownedName = Path.GetFileName(ownedPath);
                if (string.IsNullOrEmpty(ownedDirectory) ||
                    string.IsNullOrEmpty(ownedName))
                {
                    continue;
                }
                var directoryKey = GetDirectoryAliasBucketKey(ownedDirectory);
                if (!ownedPathsByFoldedDirectory.TryGetValue(
                        directoryKey, out var dirOwnedPaths))
                {
                    dirOwnedPaths = new List<string>();
                    ownedPathsByFoldedDirectory[directoryKey] = dirOwnedPaths;
                }
                dirOwnedPaths.Add(ownedPath);
            }

            return ownedPathsByFoldedDirectory;
        }

        private enum CandidateOwnership
        {
            Unowned,
            Owned,
            Unresolved
        }

        /// <summary>
        /// Determines whether <paramref name="candidatePath"/> resolves to a
        /// file already owned by a chart row. Compares the resolved on-disk
        /// path identity of both the candidate and any potentially aliasing
        /// owned paths — catching filename and directory aliases in both case
        /// and Unicode normalization without folding distinct paths on
        /// case-sensitive or normalization-sensitive volumes.
        /// </summary>
        private static CandidateOwnership GetCandidateOwnership(
            string candidatePath,
            ISet<string> ownedPaths,
            IReadOnlyDictionary<string, List<string>> ownedPathsByFoldedDirectory)
        {
            if (ownedPaths.Contains(candidatePath))
            {
                return CandidateOwnership.Owned;
            }

            var directory = Path.GetDirectoryName(candidatePath);
            var spelling = Path.GetFileName(candidatePath);
            if (string.IsNullOrEmpty(directory) ||
                string.IsNullOrEmpty(spelling) ||
                !Directory.Exists(directory))
            {
                return CandidateOwnership.Unowned;
            }

            // The candidate can only alias an owned file whose directory and
            // filename fold to the same spelling. When no owned path can,
            // resolution is skipped: a set.def-referenced chart is readable
            // inside folders that deny enumeration, and an unreached failure
            // here would abandon the whole move search.
            var directoryKey = GetDirectoryAliasBucketKey(directory);
            if (!ownedPathsByFoldedDirectory.TryGetValue(
                    directoryKey, out var dirOwnedPaths))
            {
                return CandidateOwnership.Unowned;
            }

            var normalizedSpelling = TryNormalizeUnicode(spelling);
            var potentiallyAliasingOwners = dirOwnedPaths
                .Where(ownerPath =>
                {
                    var ownerName = Path.GetFileName(ownerPath);
                    return !string.IsNullOrEmpty(ownerName) &&
                        (string.Equals(
                            ownerName, spelling, StringComparison.OrdinalIgnoreCase) ||
                         FoldedNameEquals(ownerName, normalizedSpelling));
                })
                .ToList();
            if (potentiallyAliasingOwners.Count == 0)
            {
                return CandidateOwnership.Unowned;
            }

            var candidateRealPath = TryGetCanonicalOnDiskPath(candidatePath);
            var hasUnresolvedOwner = false;

            foreach (var ownerPath in potentiallyAliasingOwners)
            {
                if (!File.Exists(ownerPath))
                {
                    continue;
                }

                if (candidateRealPath != null)
                {
                    var ownerRealPath = TryGetCanonicalOnDiskPath(ownerPath);
                    if (ownerRealPath != null)
                    {
                        if (string.Equals(
                                candidateRealPath,
                                ownerRealPath,
                                StringComparison.Ordinal))
                        {
                            return CandidateOwnership.Owned;
                        }
                        continue;
                    }
                }

                // Fallback when OS canonical path resolution is unavailable:
                // if both paths share the exact same parent directory, settle
                // them against a single listing of that folder without walking
                // restricted ancestors (e.g., SMB shares). Otherwise resolve
                // every path component from root.
                var ownerDirectory = Path.GetDirectoryName(ownerPath);
                if (string.Equals(directory, ownerDirectory, StringComparison.Ordinal))
                {
                    var ownerName = Path.GetFileName(ownerPath);
                    if (!string.IsNullOrEmpty(ownerName) &&
                        TryResolveSharedDirectoryPair(
                            directory, spelling, ownerName, out var sameEntry))
                    {
                        if (sameEntry)
                        {
                            return CandidateOwnership.Owned;
                        }
                        continue;
                    }
                }

                var resolvedCandidate = TryResolvePathByDirectoryListing(candidatePath);
                var resolvedOwner = resolvedCandidate == null
                    ? null
                    : TryResolvePathByDirectoryListing(ownerPath);
                if (resolvedCandidate == null || resolvedOwner == null)
                {
                    hasUnresolvedOwner = true;
                    continue;
                }

                if (string.Equals(
                        resolvedCandidate,
                        resolvedOwner,
                        StringComparison.Ordinal))
                {
                    return CandidateOwnership.Owned;
                }
            }

            return hasUnresolvedOwner
                ? CandidateOwnership.Unresolved
                : CandidateOwnership.Unowned;
        }

        private static bool TryResolveSharedDirectoryPair(
            string directory,
            string candidateName,
            string ownerName,
            out bool sameEntry)
        {
            sameEntry = false;
            try
            {
                var entryNames = Directory
                    .EnumerateFiles(directory)
                    .Select(Path.GetFileName)
                    .ToList();
                var resolvedCandidate = ResolveDirectoryEntryName(
                    directory, candidateName, entryNames);
                var resolvedOwner = ResolveDirectoryEntryName(
                    directory, ownerName, entryNames);
                if (resolvedCandidate == null || resolvedOwner == null)
                {
                    return false;
                }

                sameEntry = string.Equals(
                    resolvedCandidate,
                    resolvedOwner,
                    StringComparison.Ordinal);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static int CountMatchingTrailingPathSegments(
            string authoredPath,
            string resolvedIdentity)
        {
            var separators = new[]
            {
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar
            };
            var authoredSegments = authoredPath.Split(
                separators, StringSplitOptions.RemoveEmptyEntries);
            var identitySegments = resolvedIdentity.Split(
                separators, StringSplitOptions.RemoveEmptyEntries);
            var maxCount = Math.Min(authoredSegments.Length, identitySegments.Length);
            var matches = 0;
            for (var i = 1; i <= maxCount; i++)
            {
                if (!string.Equals(
                        authoredSegments[^i],
                        identitySegments[^i],
                        StringComparison.Ordinal))
                {
                    break;
                }
                matches++;
            }
            return matches;
        }

        private bool IsPotentiallyMatchingUnresolvedCandidate(
            SongChart chart,
            string candidatePath)
        {
            try
            {
                var recordedName = Path.GetFileName(chart.FilePath);
                var candidateInfo = new FileInfo(candidatePath);
                if (string.IsNullOrEmpty(recordedName) ||
                    string.IsNullOrEmpty(candidateInfo.Name) ||
                    chart.FileSize <= 0 ||
                    candidateInfo.Length != chart.FileSize ||
                    !IsFingerprintTimestamp(candidateInfo, chart.LastModified))
                {
                    return false;
                }

                if (string.Equals(
                        recordedName,
                        candidateInfo.Name,
                        StringComparison.Ordinal))
                {
                    return true;
                }

                var directory = candidateInfo.Directory?.FullName;
                return !string.IsNullOrEmpty(directory) &&
                    File.Exists(Path.Combine(directory, recordedName));
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// The on-disk identity an inventory path names: its full canonical
        /// on-disk path (resolving both directory segments and filename), so
        /// authored aliases of one file collapse to a single identity while
        /// distinct files stay distinct. A path whose entry cannot be resolved
        /// keeps its own spelling, which can only collide with itself.
        /// </summary>
        private static string ResolvedPathIdentity(string path)
        {
            var realPath = TryGetCanonicalOnDiskPath(path);
            if (realPath != null)
            {
                return realPath;
            }

            return TryResolvePathByDirectoryListing(path) ?? path;
        }

        /// <summary>
        /// Checks whether <paramref name="candidatePath"/> is the same file as
        /// the missing <paramref name="chart"/> using the persisted fingerprint.
        /// A filename match alone never suffices: this check only runs when the
        /// recorded path no longer exists, so there is no original file left to
        /// compare against — the persisted <see cref="SongChart.FileSize"/> and
        /// <see cref="SongChart.LastModified"/> are the fingerprint. A move
        /// preserves mtime, so a same-named same-sized file with a different
        /// mtime is a different chart and stays unverified. Charts without a
        /// persisted fingerprint (legacy or seeded rows) are treated as
        /// unverifiable and left for the rescan.
        /// The candidate's name must also equal the recorded name literally —
        /// without it a differently named same-size file could inherit the
        /// missing chart's scores. A case-only or Unicode-form difference names
        /// the same file only where the filesystem resolves both spellings to
        /// the same entry — proven per file by
        /// <see cref="FileNameMatchesRecordedFile"/>, not assumed from the OS.
        /// </summary>
        private bool IsVerifiedMoveCandidate(SongChart chart, string candidatePath)
        {
            try
            {
                var candidateInfo = new FileInfo(candidatePath);
                return chart.FileSize > 0 &&
                    FileNameMatchesRecordedFile(
                        Path.GetFileName(chart.FilePath),
                        candidateInfo) &&
                    candidateInfo.Length == chart.FileSize &&
                    IsFingerprintTimestamp(candidateInfo, chart.LastModified);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The candidate's filename must equal the recorded one, or be a
        /// spelling that resolves to the same directory entry. On a
        /// case-sensitive volume (including case-sensitive, normalization-
        /// insensitive APFS) 'CAFÉ.DTX' is a different file than 'café.dtx'
        /// even when 'café.dtx' (NFD) also exists in the same folder: OS
        /// path resolution proves which entry the recorded spelling opens.
        /// </summary>
        private bool FileNameMatchesRecordedFile(
            string? recordedName,
            FileInfo candidateInfo)
        {
            if (string.IsNullOrEmpty(recordedName) ||
                string.IsNullOrEmpty(candidateInfo.Name))
            {
                return false;
            }
            if (string.Equals(
                    recordedName,
                    candidateInfo.Name,
                    StringComparison.Ordinal))
            {
                return true;
            }

            var directory = candidateInfo.Directory?.FullName;
            if (string.IsNullOrEmpty(directory))
            {
                return false;
            }

            var recordedPath = Path.Combine(directory, recordedName);
            if (!File.Exists(recordedPath))
            {
                return false;
            }

            var candidateRealPath = TryGetCanonicalOnDiskPath(candidateInfo.FullName);
            var recordedRealPath = TryGetCanonicalOnDiskPath(recordedPath);
            if (candidateRealPath != null && recordedRealPath != null)
            {
                return string.Equals(
                    candidateRealPath, recordedRealPath, StringComparison.Ordinal);
            }

            var entryNames = Directory
                .EnumerateFiles(directory)
                .Select(Path.GetFileName)
                .ToList();
            var candidateEntry = ResolveDirectoryEntryName(
                directory, candidateInfo.Name, entryNames);
            var recordedEntry = ResolveDirectoryEntryName(
                directory, recordedName, entryNames);
            return candidateEntry != null &&
                string.Equals(
                    candidateEntry, recordedEntry, StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns the on-disk entry name <paramref name="spelling"/> resolves
        /// to inside <paramref name="directory"/>, or null when it resolves to
        /// nothing or cannot be tied to a single entry. An exact directory
        /// entry wins on any volume. When both a case-folded match and a
        /// case-exact Unicode-normalization match exist and disagree, this
        /// fallback declines rather than guessing between NTFS case-folding
        /// and case-sensitive APFS Unicode-normalization.
        /// </summary>
        private static string? ResolveDirectoryEntryName(
            string directory,
            string spelling,
            IReadOnlyList<string?> directoryEntryNames)
        {
            return ResolveEntryName(
                Path.Combine(directory, spelling),
                spelling,
                directoryEntryNames,
                File.Exists);
        }

        private static string? ResolveEntryName(
            string fullEntryPath,
            string spelling,
            IReadOnlyList<string?> entryNames,
            Func<string, bool> exists)
        {
            if (!exists(fullEntryPath))
            {
                return null;
            }

            var normalizedSpelling = TryNormalizeUnicode(spelling);
            string? folded = null;
            var foldedCount = 0;
            var normExactCaseCount = 0;
            foreach (var entryName in entryNames)
            {
                if (string.Equals(entryName, spelling, StringComparison.Ordinal))
                {
                    return entryName;
                }
                if (entryName != null &&
                    string.Equals(
                        entryName,
                        spelling,
                        StringComparison.OrdinalIgnoreCase))
                {
                    folded = entryName;
                    foldedCount++;
                }
                if (entryName != null &&
                    normalizedSpelling != null &&
                    string.Equals(
                        TryNormalizeUnicode(entryName),
                        normalizedSpelling,
                        StringComparison.Ordinal))
                {
                    normExactCaseCount++;
                }
            }

            // If both a case-folded match and a case-exact Unicode
            // normalization match exist (and disagree), directory listing
            // alone cannot prove which one the OS opens (e.g. NTFS vs
            // case-sensitive APFS).
            if (foldedCount != 0 && normExactCaseCount != 0)
            {
                return null;
            }

            if (foldedCount != 0)
            {
                return foldedCount == 1 ? folded : null;
            }

            string? normalizedFolded = null;
            var normalizedCount = 0;
            foreach (var entryName in entryNames)
            {
                if (entryName != null &&
                    FoldedNameEquals(entryName, normalizedSpelling))
                {
                    normalizedFolded = entryName;
                    normalizedCount++;
                }
            }

            return normalizedCount == 1 ? normalizedFolded : null;
        }

        private static string? TryResolvePathByDirectoryListing(string path)
        {
            try
            {
                if (!SongPathIdentity.TryNormalize(path, out var normalized))
                {
                    return null;
                }

                var root = Path.GetPathRoot(normalized);
                if (string.IsNullOrEmpty(root))
                {
                    return null;
                }

                var remainder = normalized[root.Length..]
                    .Split(
                        new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                        StringSplitOptions.RemoveEmptyEntries);
                if (remainder.Length == 0)
                {
                    return normalized;
                }

                var current = root;
                for (var i = 0; i < remainder.Length; i++)
                {
                    var isFile = i == remainder.Length - 1;
                    var segment = remainder[i];
                    var entries = (isFile
                            ? Directory.EnumerateFiles(current)
                            : Directory.EnumerateDirectories(current))
                        .Select(Path.GetFileName)
                        .ToList();
                    var resolved = ResolveEntryName(
                        Path.Combine(current, segment),
                        segment,
                        entries,
                        isFile ? File.Exists : Directory.Exists);
                    if (resolved == null)
                    {
                        return null;
                    }
                    current = Path.Combine(current, resolved);
                }

                return current;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string? TryGetCanonicalOnDiskPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return null;
                }

                // Preserve file-level symlinks as distinct from their targets
                // so a symlinked chart does not collapse into an unrelated
                // owned chart's path.
                if (new FileInfo(path).LinkTarget != null)
                {
                    return null;
                }

                if (OperatingSystem.IsWindows())
                {
                    return TryGetWindowsFinalPath(path);
                }

                if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
                {
                    return TryGetPosixRealPath(path);
                }

                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string? TryGetPosixRealPath(string path)
        {
            var buffer = new byte[4096];
            if (PosixRealPath(path, buffer) == IntPtr.Zero)
            {
                return null;
            }

            var length = Array.IndexOf(buffer, (byte)0);
            if (length <= 0)
            {
                return null;
            }

            var resolved = Encoding.UTF8.GetString(buffer, 0, length);
            return SongPathIdentity.TryNormalize(resolved, out var normalized)
                ? normalized
                : resolved;
        }

        private static string? TryGetWindowsFinalPath(string path)
        {
            using var handle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var buffer = new char[512];
            var length = GetFinalPathNameByHandleW(
                handle, buffer, (uint)buffer.Length, 0);
            if (length >= buffer.Length)
            {
                buffer = new char[length + 1];
                length = GetFinalPathNameByHandleW(
                    handle, buffer, (uint)buffer.Length, 0);
            }

            if (length == 0 || length >= buffer.Length)
            {
                return null;
            }

            var resolved = new string(buffer, 0, (int)length);
            if (resolved.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            {
                resolved = @"\\" + resolved[8..];
            }
            else if (resolved.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                resolved = resolved[4..];
            }

            return SongPathIdentity.TryNormalize(resolved, out var normalized)
                ? normalized
                : resolved;
        }

        [DllImport("libc", EntryPoint = "realpath", SetLastError = true)]
        private static extern IntPtr PosixRealPath(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
            byte[] resolvedPath);

        [DllImport(
            "kernel32.dll",
            EntryPoint = "GetFinalPathNameByHandleW",
            CharSet = CharSet.Unicode,
            SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            SafeFileHandle hFile,
            [Out] char[] lpszFilePath,
            uint cchFilePath,
            uint dwFlags);

        private static string GetDirectoryAliasBucketKey(string directory)
        {
            return TryNormalizeUnicode(directory) ?? directory;
        }

        private static string? TryNormalizeUnicode(string value)
        {
            try
            {
                return value.Normalize();
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static bool FoldedNameEquals(string entryName, string? normalizedSpelling)
        {
            if (normalizedSpelling == null)
            {
                return false;
            }
            try
            {
                return string.Equals(
                    entryName.Normalize(),
                    normalizedSpelling,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static readonly IReadOnlyList<TimeZoneInfo> _fingerprintZones =
            TimeZoneInfo.GetSystemTimeZones();

        /// <summary>
        /// The persisted <see cref="SongChart.LastModified"/> is the file's
        /// local-time reading under the timezone in effect when it was
        /// indexed, stored without an offset the schema could reinterpret.
        /// Comparing it to the current local reading strands a move whenever
        /// the timezone (or its rules) changed between launches — the same
        /// instant reads differently — so the fingerprint accepts any reading
        /// a real zone could have produced of the same instant: an exact
        /// local match, or a stored value whose difference from the
        /// candidate's UTC mtime equals some installed zone's offset at that
        /// instant (e.g. a chart indexed at UTC+13:45 and read at UTC−8).
        /// A difference no real zone explains is a different file's mtime.
        /// </summary>
        private bool IsFingerprintTimestamp(
            FileInfo candidateInfo,
            DateTime storedReading)
        {
            if (candidateInfo.LastWriteTime == storedReading)
            {
                return true;
            }

            var candidateUtc = candidateInfo.LastWriteTimeUtc;
            var offset = storedReading - candidateUtc;
            return _fingerprintZones.Any(zone =>
                zone.GetUtcOffset(candidateUtc) == offset);
        }

        /// <summary>
        /// Repairs all uncontested moved-chart paths in a single database
        /// transaction, loading and indexing catalog ownership once for the
        /// whole batch while keeping competing concurrent writes visible via
        /// the transaction snapshot.
        /// </summary>
        private async Task<(int UpdatedCount, int MissedCount)> RepairMovedChartsBatchAsync(
            IReadOnlyList<(SongChart Chart, string NewPath, string ClaimKey)> repairs)
        {
            if (repairs.Count == 0)
            {
                return (0, 0);
            }

            try
            {
                using var context = _database.CreateContext();
                await using var transaction = await context.Database.BeginTransactionAsync();

                var allRows = await context.SongCharts
                    .AsNoTracking()
                    .Select(c => new { c.Id, c.FilePath })
                    .ToListAsync();
                var ownershipIndex = new CatalogOwnershipIndex(
                    allRows.Select(r => (r.Id, r.FilePath)));

                var targetRowsById = new Dictionary<int, SongChart>(repairs.Count);
                const int chunkSize = 500;
                var distinctIds = repairs.Select(r => r.Chart.Id).Distinct().ToArray();
                for (int offset = 0; offset < distinctIds.Length; offset += chunkSize)
                {
                    var chunkIds = distinctIds.Skip(offset).Take(chunkSize).ToArray();
                    var chunkRows = await context.SongCharts
                        .Where(c => chunkIds.Contains(c.Id))
                        .ToListAsync();
                    foreach (var row in chunkRows)
                    {
                        targetRowsById[row.Id] = row;
                    }
                }

                int stagedCount = 0;
                int missedCount = 0;

                foreach (var (chart, newPath, claimKey) in repairs)
                {
                    targetRowsById.TryGetValue(chart.Id, out var row);
                    if (TryStageVerifiedMove(
                            row,
                            chart.FilePath,
                            newPath,
                            claimKey,
                            ownershipIndex))
                    {
                        stagedCount++;
                    }
                    else
                    {
                        missedCount++;
                    }
                }

                if (stagedCount > 0)
                {
                    await context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }

                return (stagedCount, missedCount);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error repairing moved chart file paths");
                return (0, repairs.Count);
            }
        }

        /// <summary>
        /// Updates the file path for a chart in the database. The row is
        /// re-read and re-verified before saving: it must still point at the
        /// (still missing) original path, the staged destination must still
        /// satisfy the fingerprint and resolve to <paramref name="expectedClaimKey"/>
        /// when staged, and no other row may already name that file. This
        /// narrows, but cannot eliminate, the window between the existence
        /// check and the write; a contested or stale claim is left missing
        /// for the rescan to resolve.
        /// </summary>
        internal async Task<bool> UpdateChartFilePathAsync(
            SongChart chart,
            string newPath,
            string? expectedClaimKey = null)
        {
            try
            {
                using var context = _database.CreateContext();
                await using var transaction = await context.Database.BeginTransactionAsync();
                var row = await context.SongCharts.FindAsync(chart.Id);
                if (row == null ||
                    !string.Equals(
                        row.FilePath,
                        chart.FilePath,
                        StringComparison.Ordinal) ||
                    File.Exists(row.FilePath))
                {
                    return false;
                }

                var otherPaths = await context.SongCharts
                    .AsNoTracking()
                    .Where(other => other.Id != row.Id)
                    .Select(other => other.FilePath)
                    .ToListAsync();
                var ownershipIndex = CatalogOwnershipIndex.FromUnkeyedPaths(otherPaths);

                // Re-verify fingerprint and recompute candidate identity AFTER the
                // owner query so a filesystem change during the query cannot leave
                // currentIdentity stale relative to the ownership check.
                if (!TryStageVerifiedMove(
                        row,
                        chart.FilePath,
                        newPath,
                        expectedClaimKey,
                        ownershipIndex))
                {
                    return false;
                }

                await context.SaveChangesAsync();
                await transaction.CommitAsync();
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error updating chart file path for ID {ChartId}", chart.Id);
                return false;
            }
        }

        private bool TryStageVerifiedMove(
            SongChart? row,
            string expectedOriginalPath,
            string newPath,
            string? expectedClaimKey,
            CatalogOwnershipIndex ownershipIndex)
        {
            if (row == null ||
                !string.Equals(
                    row.FilePath,
                    expectedOriginalPath,
                    StringComparison.Ordinal) ||
                File.Exists(row.FilePath) ||
                !IsVerifiedMoveCandidate(row, newPath))
            {
                return false;
            }

            var currentIdentity = ResolvedPathIdentity(newPath);
            if (expectedClaimKey != null &&
                !SongPathIdentity.CanonicalComparer.Equals(
                    currentIdentity,
                    expectedClaimKey))
            {
                return false;
            }

            var hadEntry = ownershipIndex.TryDetachRow(row.Id, out var detachedEntry);
            try
            {
                if (ownershipIndex.AnyRowNamesFile(newPath, currentIdentity))
                {
                    if (hadEntry)
                    {
                        ownershipIndex.RestoreRow(row.Id, detachedEntry);
                    }
                    return false;
                }

                row.FilePath = newPath;
                ownershipIndex.SetRowPath(row.Id, newPath);
                return true;
            }
            catch
            {
                if (hadEntry)
                {
                    ownershipIndex.RestoreRow(row.Id, detachedEntry);
                }
                throw;
            }
        }

        private sealed class CatalogOwnershipIndex
        {
            internal readonly record struct IndexedEntry(
                string RawPath,
                string? NormalizedPath,
                string? DirectoryKey,
                string? FoldedFileNameKey);

            private readonly Dictionary<int, IndexedEntry> _entriesByRowId = new();
            private readonly Dictionary<string, int> _rawPathCounts =
                new(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _normalizedPathCounts =
                new(SongPathIdentity.CanonicalComparer);
            private readonly HashSet<string> _ownedNormalizedPaths =
                new(SongPathIdentity.CanonicalComparer);
            private readonly Dictionary<string, List<string>> _ownedByFoldedDirectory =
                new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, List<string>> _rawPathsByFoldedFileName =
                new(StringComparer.OrdinalIgnoreCase);

            private CatalogOwnershipIndex()
            {
            }

            public CatalogOwnershipIndex(IEnumerable<(int Id, string FilePath)> rows)
            {
                foreach (var (id, filePath) in rows)
                {
                    SetRowPath(id, filePath);
                }
            }

            public static CatalogOwnershipIndex FromUnkeyedPaths(IEnumerable<string> paths)
            {
                var index = new CatalogOwnershipIndex();
                foreach (var path in paths)
                {
                    index.AddEntry(CreateEntry(path));
                }
                return index;
            }

            public void SetRowPath(int rowId, string rawPath)
            {
                if (_entriesByRowId.TryGetValue(rowId, out var existing))
                {
                    RemoveEntry(existing);
                }

                var entry = CreateEntry(rawPath);
                _entriesByRowId[rowId] = entry;
                AddEntry(entry);
            }

            public bool TryDetachRow(int rowId, out IndexedEntry detached)
            {
                if (_entriesByRowId.Remove(rowId, out detached))
                {
                    RemoveEntry(detached);
                    return true;
                }

                return false;
            }

            public void RestoreRow(int rowId, IndexedEntry entry)
            {
                _entriesByRowId[rowId] = entry;
                AddEntry(entry);
            }

            public bool AnyRowNamesFile(string newPath, string currentIdentity)
            {
                if (_rawPathCounts.Count == 0)
                {
                    return false;
                }

                if (_rawPathCounts.ContainsKey(newPath))
                {
                    return true;
                }

                var hasNormalizedNew = SongPathIdentity.TryNormalize(newPath, out var normalizedNew);
                if (hasNormalizedNew && _ownedNormalizedPaths.Contains(normalizedNew))
                {
                    return true;
                }

                var lookupPath = hasNormalizedNew ? normalizedNew : newPath;
                if (GetCandidateOwnership(
                        lookupPath,
                        _ownedNormalizedPaths,
                        _ownedByFoldedDirectory) != CandidateOwnership.Unowned)
                {
                    return true;
                }

                var candidateName = Path.GetFileName(newPath);
                if (string.IsNullOrEmpty(candidateName))
                {
                    return false;
                }

                var foldedKey = GetDirectoryAliasBucketKey(candidateName);
                if (!_rawPathsByFoldedFileName.TryGetValue(foldedKey, out var candidateOwners))
                {
                    return false;
                }

                var normalizedCandidateName = TryNormalizeUnicode(candidateName);
                foreach (var otherPath in candidateOwners)
                {
                    var otherName = Path.GetFileName(otherPath);
                    if (string.IsNullOrEmpty(otherName))
                    {
                        continue;
                    }

                    if (!SongPathIdentity.LegacyAliasComparer.Equals(candidateName, otherName) &&
                        !FoldedNameEquals(otherName, normalizedCandidateName))
                    {
                        continue;
                    }

                    if (File.Exists(otherPath) &&
                        SongPathIdentity.CanonicalComparer.Equals(
                            ResolvedPathIdentity(otherPath),
                            currentIdentity))
                    {
                        return true;
                    }
                }

                return false;
            }

            private static IndexedEntry CreateEntry(string rawPath)
            {
                string? normalizedPath = SongPathIdentity.TryNormalize(rawPath, out var normalized)
                    ? normalized
                    : null;

                string? directoryKey = null;
                if (normalizedPath != null)
                {
                    var dir = Path.GetDirectoryName(normalizedPath);
                    var name = Path.GetFileName(normalizedPath);
                    if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(name))
                    {
                        directoryKey = GetDirectoryAliasBucketKey(dir);
                    }
                }

                var rawFileName = Path.GetFileName(rawPath);
                var foldedFileNameKey = string.IsNullOrEmpty(rawFileName)
                    ? null
                    : GetDirectoryAliasBucketKey(rawFileName);

                return new IndexedEntry(rawPath, normalizedPath, directoryKey, foldedFileNameKey);
            }

            private void AddEntry(IndexedEntry entry)
            {
                if (_rawPathCounts.TryGetValue(entry.RawPath, out var rawCount))
                {
                    _rawPathCounts[entry.RawPath] = rawCount + 1;
                }
                else
                {
                    _rawPathCounts[entry.RawPath] = 1;
                    if (entry.FoldedFileNameKey != null)
                    {
                        if (!_rawPathsByFoldedFileName.TryGetValue(
                                entry.FoldedFileNameKey, out var nameList))
                        {
                            nameList = new List<string>();
                            _rawPathsByFoldedFileName[entry.FoldedFileNameKey] = nameList;
                        }
                        nameList.Add(entry.RawPath);
                    }
                }

                if (entry.NormalizedPath != null)
                {
                    if (_normalizedPathCounts.TryGetValue(
                            entry.NormalizedPath, out var normCount))
                    {
                        _normalizedPathCounts[entry.NormalizedPath] = normCount + 1;
                    }
                    else
                    {
                        _normalizedPathCounts[entry.NormalizedPath] = 1;
                        _ownedNormalizedPaths.Add(entry.NormalizedPath);
                        if (entry.DirectoryKey != null)
                        {
                            if (!_ownedByFoldedDirectory.TryGetValue(
                                    entry.DirectoryKey, out var dirList))
                            {
                                dirList = new List<string>();
                                _ownedByFoldedDirectory[entry.DirectoryKey] = dirList;
                            }
                            dirList.Add(entry.NormalizedPath);
                        }
                    }
                }
            }

            private void RemoveEntry(IndexedEntry entry)
            {
                if (_rawPathCounts.TryGetValue(entry.RawPath, out var rawCount))
                {
                    if (rawCount <= 1)
                    {
                        _rawPathCounts.Remove(entry.RawPath);
                        if (entry.FoldedFileNameKey != null &&
                            _rawPathsByFoldedFileName.TryGetValue(
                                entry.FoldedFileNameKey, out var nameList))
                        {
                            nameList.RemoveAll(p =>
                                string.Equals(p, entry.RawPath, StringComparison.Ordinal));
                            if (nameList.Count == 0)
                            {
                                _rawPathsByFoldedFileName.Remove(entry.FoldedFileNameKey);
                            }
                        }
                    }
                    else
                    {
                        _rawPathCounts[entry.RawPath] = rawCount - 1;
                    }
                }

                if (entry.NormalizedPath != null &&
                    _normalizedPathCounts.TryGetValue(entry.NormalizedPath, out var normCount))
                {
                    if (normCount <= 1)
                    {
                        _normalizedPathCounts.Remove(entry.NormalizedPath);
                        _ownedNormalizedPaths.Remove(entry.NormalizedPath);
                        if (entry.DirectoryKey != null &&
                            _ownedByFoldedDirectory.TryGetValue(
                                entry.DirectoryKey, out var dirList))
                        {
                            dirList.RemoveAll(p =>
                                SongPathIdentity.CanonicalComparer.Equals(p, entry.NormalizedPath));
                            if (dirList.Count == 0)
                            {
                                _ownedByFoldedDirectory.Remove(entry.DirectoryKey);
                            }
                        }
                    }
                    else
                    {
                        _normalizedPathCounts[entry.NormalizedPath] = normCount - 1;
                    }
                }
            }
        }

        /// <summary>
        /// Detects filesystem changes in song directories by walking the
        /// available roots once via the shared chart-inventory scanner.
        /// </summary>
        private async Task<bool> DetectFilesystemChangesAsync(string[] searchPaths)
        {
            try
            {
                // Get the last enumeration timestamp from database
                var lastEnumerationTime = await GetLastEnumerationTimestampAsync();
                if (lastEnumerationTime == null)
                {
                    return true; // First time enumeration
                }


                // Probe canonical roots once and carry only currently available
                // roots through every downstream check. A missing or inaccessible
                // configured root is a diagnostic condition, NOT a filesystem
                // change: a full scan cannot make the root available, and
                // treating its absence as a change whenever another root has
                // charts forces a perpetual rescan on every startup. When the
                // root returns (external drive reattached, network share
                // mounted), its retained watermark is used to detect edits even
                // when the chart count still matches the retained database rows.
                var availableRoots = new List<string>(searchPaths.Length);
                foreach (var searchPath in searchPaths)
                {
                    if (string.IsNullOrEmpty(searchPath))
                        continue;
                    if (_rootPolicy.Probe(searchPath).Availability == SongRootAvailability.Available)
                        availableRoots.Add(searchPath);
                }

                // Walk the available roots once, mirroring full enumeration's
                // directory and set.def discovery rules. The inventory yields
                // exactly the chart files enumeration would import (set.def-
                // referenced charts only in a set.def directory; case-insensitive
                // extension matching) plus the set.def and directory mtimes used
                // by the change check below.
                var inventory = await ScanChartInventoryAsync(
                    availableRoots.ToArray(), CancellationToken.None).ConfigureAwait(false);

                // File count mismatch is a reliable indicator of added/removed
                // charts. Both counts are scoped to the same available root set:
                // the inventory is restricted to these roots, so the database
                // count must be too. The global chart count would include
                // retained rows belonging to a removed or unavailable root,
                // which can never match the scoped filesystem count and would
                // force a full rescan on every startup. The database side counts
                // charts (one row per chart file), not score rows, so it matches
                // the one-file-per-chart filesystem contract even when a chart
                // has many score variants.
                // Tabs the last scan rejected (HPA-693) are in the inventory
                // but have no database row, so their persisted count is added.
                var currentFileCount = inventory.Charts.Count;
                var databaseChartCount = await GetActiveDatabaseChartCountAsync(availableRoots)
                    + await _catalog.GetRejectedChartCountAsync(availableRoots).ConfigureAwait(false);


                // Check if files in database still exist at their recorded paths
                // (detects moves) BEFORE the count comparison: a verified move
                // must repair the persisted path while the row is still matched
                // to it. When a move coincides with an add/remove, the early
                // count return would skip this repair, and the rescan — which
                // matches charts by path only — would import the moved file as
                // a new chart and delete the old row along with its scores.
                // Scoped to the same available roots as the file/DB counts so
                // retained charts belonging to a removed or unavailable root
                // are not flagged as missing. Move candidates come from the
                // inventory above so a file the import would ignore cannot
                // claim — or veto — a repair.
                var filesMovedOrDeleted = await CheckDatabaseFilesStillExist(
                    availableRoots,
                    inventory.Charts);
                if (filesMovedOrDeleted)
                {
                    return true;
                }

                if (currentFileCount != databaseChartCount)
                {
                    return true;
                }

                // Check each available root against its own last successful
                // watermark. A root omitted from a partial scan has no new
                // watermark, so its return is conservatively treated as a change.
                var rootWatermarks = await GetRootEnumerationWatermarksAsync(
                    availableRoots).ConfigureAwait(false);
                if (InventoryHasChangesSince(
                        inventory,
                        availableRoots,
                        rootWatermarks))
                {
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error detecting filesystem changes");
                return true; // Default to enumeration on error
            }
        }

        private async Task<int> GetActiveDatabaseChartCountAsync(
            IReadOnlyList<string> activeRoots)
        {
            try
            {
                return await _catalog.GetActiveChartCountAsync(activeRoots);
            }
            catch
            {
                return 0;
            }
        }

        private async Task<IReadOnlyDictionary<string, DateTime>>
            GetRootEnumerationWatermarksAsync(
                IReadOnlyList<string> availableRoots)
        {
            var watermarks = new Dictionary<string, DateTime>(
                SongPathIdentity.CanonicalComparer);

            foreach (var root in availableRoots)
            {
                var watermark = await _catalog
                    .GetLastSuccessfulEnumerationUtcAsync(root)
                    .ConfigureAwait(false);
                if (watermark.HasValue)
                    watermarks[root] = watermark.Value;
            }

            // A missing per-root watermark must remain missing. Assigning the
            // legacy global timestamp to a root that was never successfully
            // enumerated (or that returned after a partial scan where another
            // root advanced the global value) would hide stale content: the
            // root's retained rows and file mtimes would compare clean against
            // a watermark it never earned, so NeedsEnumerationAsync would
            // return false and never retry the failed parse. The conservative
            // behavior — treat a missing watermark as "needs enumeration" —
            // costs one full scan to initialize per-root metadata on a legacy
            // database, then never triggers again.
            return watermarks;
        }

        /// <summary>
        /// Walks the active song roots once, mirroring full enumeration's
        /// directory and set.def discovery rules, and returns the chart inventory
        /// that would be imported plus the set.def and directory mtimes used by
        /// the change check. Replaces the previous per-extension recursive globs
        /// (six walks for counting plus seven for timestamp checking per root)
        /// with a single walk per root.
        /// <para>
        /// Traversal matches <see cref="EnumerateDirectoryIntoBatchAsync"/>: a
        /// directory containing <c>set.def</c> contributes only the set.def's
        /// referenced charts (and is not recursed); a directory without one
        /// contributes its loose supported charts and recurses into all
        /// subdirectories. Chart paths are deduplicated by normalized path so
        /// overlapping roots or a set.def referencing one file from two
        /// difficulties cannot double-count.
        /// </para>
        /// </summary>
        private Task<ChartInventory> ScanChartInventoryAsync(
            string[] searchPaths, CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                var inventory = new ChartInventory();
                var seenCharts = new HashSet<string>(SongPathIdentity.CanonicalComparer);
                foreach (var root in searchPaths
                    .Where(path => !string.IsNullOrEmpty(path) && Directory.Exists(path)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ScanChartInventoryDirectory(
                        root, inventory, seenCharts, cancellationToken);
                }
                return inventory;
            }, cancellationToken);
        }

        private void ScanChartInventoryDirectory(
            string directoryPath,
            ChartInventory inventory,
            HashSet<string> seenCharts,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Wrap this directory's access (DirectoryInfo construction and
            // file/directory enumeration) so an inaccessible or unreadable
            // directory skips itself while its siblings continue scanning.
            // OperationCanceledException is NOT caught here, so cancellation
            // from ThrowIfCancellationRequested (above and in the loops below)
            // propagates unchanged.
            try
            {
                var dirInfo = new DirectoryInfo(directoryPath);
                inventory.Directories.Add(new ChartInventoryEntry(
                    SongPathIdentity.Normalize(directoryPath),
                    dirInfo.LastWriteTimeUtc,
                    dirInfo.CreationTimeUtc));

                var setDefPath = Path.Combine(directoryPath, "set.def");
                if (File.Exists(setDefPath))
                {
                    // set.def directory: only referenced charts are imported; loose
                    // charts and subdirectories are NOT scanned (enumeration returns
                    // early after ParseSetDefinitionIntoBatchAsync).
                    var setDefInfo = new FileInfo(setDefPath);
                    inventory.SetDefinitions.Add(new ChartInventoryEntry(
                        SongPathIdentity.Normalize(setDefPath),
                        setDefInfo.LastWriteTimeUtc,
                        setDefInfo.CreationTimeUtc));
                    foreach (var chartPath in EnumerateSetDefReferencedCharts(
                        setDefPath, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!seenCharts.Add(chartPath))
                            continue;
                        var chartInfo = new FileInfo(chartPath);
                        inventory.Charts.Add(new ChartInventoryEntry(
                            chartPath,
                            chartInfo.LastWriteTimeUtc,
                            chartInfo.CreationTimeUtc));
                    }
                    return;
                }

                // No set.def: collect loose supported charts (case-insensitive via
                // IsSupportedFile, matching full enumeration) and recurse into all
                // subdirectories. Boxes are organizational only and do not filter
                // charts, so they are recursed like any other directory.
                foreach (var file in _enumerateFiles(directoryPath)
                    .Where(DTXChartParser.IsSupportedFile)
                    .Select(SongPathIdentity.Normalize)
                    .OrderBy(path => path, SongPathIdentity.CanonicalComparer))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!File.Exists(file))
                        continue;
                    if (!seenCharts.Add(file))
                        continue;
                    var fileInfo = new FileInfo(file);
                    inventory.Charts.Add(new ChartInventoryEntry(
                        file,
                        fileInfo.LastWriteTimeUtc,
                        fileInfo.CreationTimeUtc));
                }

                foreach (var subdirectory in _enumerateDirectories(directoryPath)
                    .Select(SongPathIdentity.Normalize)
                    .OrderBy(path => path, SongPathIdentity.CanonicalComparer))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ScanChartInventoryDirectory(
                        subdirectory, inventory, seenCharts, cancellationToken);
                }
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (IOException)
            {
            }
        }

        /// <summary>
        /// Resolves the chart file paths a <c>set.def</c> references (and that
        /// exist on disk, are supported, and remain within the directory
        /// containing the set.def), mirroring
        /// <see cref="ParseSetDefinitionIntoBatchAsync"/>. Reuses the shared
        /// <see cref="SongDefinitionReader.ReadSetDefLines"/> encoding chain and
        /// <see cref="SongDefinitionReader.ParseSetDefContent"/> so the inventory never drifts from
        /// what full enumeration imports. References that escape the set.def's
        /// directory via <c>../</c> traversal or absolute paths are rejected so
        /// the inventory count matches the database freshness count and no
        /// duplicate placeholders are created.
        /// </summary>
        private IEnumerable<string> EnumerateSetDefReferencedCharts(
            string setDefPath,
            CancellationToken cancellationToken)
        {
            var directory = Path.GetDirectoryName(setDefPath) ?? "";
            var normalizedSetDefDirectory = SongPathIdentity.Normalize(directory);
            var setDefLines = _definitions.ReadSetDefLines(setDefPath);
            if (setDefLines == null)
                yield break;

            // All lines feed the parse — including best-effort ones — because
            // File.Exists below is the verification oracle: a noncanonical
            // CP932 alias decodes to the real filename and resolves, while a
            // genuinely corrupt filename resolves to nothing and is skipped,
            // matching the scan's adopt-verified/protect contract (HPA-732).
            var (_, difficulties) = _definitions.ParseSetDefContent(setDefLines.Lines, cancellationToken);
            var emitted = new HashSet<string>(SongPathIdentity.CanonicalComparer);
            foreach (var (_, fileName) in difficulties.Values)
            {
                if (string.IsNullOrWhiteSpace(fileName))
                    continue;
                if (Path.IsPathRooted(fileName))
                    continue;
                var path = SongPathIdentity.Normalize(Path.Combine(directory, fileName));
                if (DTXChartParser.IsSupportedFile(path) &&
                    File.Exists(path) &&
                    SongPathIdentity.IsUnderNormalizedRoot(
                        path, normalizedSetDefDirectory) &&
                    emitted.Add(path))
                {
                    yield return path;
                }
            }
        }

        /// <summary>
        /// Returns true if any directory, set.def, or chart in
        /// <paramref name="inventory"/> was created or modified after the
        /// watermark for its containing root. Mirrors the per-entry checks
        /// previously spread across multiple recursive checks, but evaluated over
        /// a single inventory walk instead of one recursive walk per extension.
        /// </summary>
        private static bool InventoryHasChangesSince(
            ChartInventory inventory,
            IReadOnlyList<string> activeRoots,
            IReadOnlyDictionary<string, DateTime> rootWatermarks)
        {
            foreach (var root in activeRoots)
            {
                if (!rootWatermarks.ContainsKey(root))
                {
                    return true;
                }
            }

            foreach (var dir in inventory.Directories)
            {
                if (TryGetRootWatermark(
                        dir.Path,
                        activeRoots,
                        rootWatermarks,
                        out var watermark) &&
                    dir.LastWriteTimeUtc > watermark)
                {
                    return true;
                }
            }

            foreach (var setDef in inventory.SetDefinitions)
            {
                if (TryGetRootWatermark(
                        setDef.Path,
                        activeRoots,
                        rootWatermarks,
                        out var watermark) &&
                    (setDef.CreationTimeUtc > watermark ||
                     setDef.LastWriteTimeUtc > watermark))
                {
                    return true;
                }
            }

            foreach (var chart in inventory.Charts)
            {
                if (TryGetRootWatermark(
                        chart.Path,
                        activeRoots,
                        rootWatermarks,
                        out var watermark) &&
                    (chart.CreationTimeUtc > watermark ||
                     chart.LastWriteTimeUtc > watermark))
                {
                    var reason = chart.CreationTimeUtc > watermark ? "new" : "modified";
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetRootWatermark(
            string path,
            IReadOnlyList<string> activeRoots,
            IReadOnlyDictionary<string, DateTime> rootWatermarks,
            out DateTime watermark)
        {
            watermark = default;
            var containingRoot = FindContainingRoot(path, activeRoots);
            return containingRoot != null &&
                rootWatermarks.TryGetValue(containingRoot, out watermark);
        }

        /// <summary>
        /// Finds the most specific (longest) normalized active root that
        /// contains the supplied normalized path, or <c>null</c> if the path is
        /// not beneath any root. Used to map a recoverable enumeration error
        /// (file parse failure, set.def read failure) to the root whose
        /// watermark must NOT advance so the next freshness check retries it,
        /// and to attribute rejected tabs and inventory entries to their root.
        /// Shared with <see cref="SongLibrary"/>'s post-scan metadata writes.
        /// </summary>
        internal static string? FindContainingRoot(
            string normalizedPath,
            IReadOnlyList<string> normalizedRoots)
        {
            string? containingRoot = null;
            foreach (var root in normalizedRoots)
            {
                if (!SongPathIdentity.IsUnderNormalizedRoot(normalizedPath, root) ||
                    (containingRoot != null && root.Length <= containingRoot.Length))
                {
                    continue;
                }
                containingRoot = root;
            }
            return containingRoot;
        }

        /// <summary>
        /// Gets the timestamp of the last successful enumeration from the database.
        /// <para>
        /// The timestamp is an explicitly persisted
        /// <c>LastSuccessfulEnumerationUtc</c> metadata value, NOT the database
        /// file's last-write time. The file mtime advances on every
        /// <c>SaveChangesAsync</c> (bookmark toggle, score save), so deriving the
        /// enumeration time from it would let an unrelated write mask later chart
        /// edits when the file count is unchanged. A null result means no
        /// enumeration has been recorded yet and forces a first-time scan.
        /// </para>
        /// <para>
        /// Returns UTC directly. The inventory walker uses
        /// <c>LastWriteTimeUtc</c>/<c>CreationTimeUtc</c>, so the comparison is
        /// UTC-vs-UTC — no local-time conversion that would break under DST or
        /// timezone shifts.
        /// </para>
        /// </summary>
        private async Task<DateTime?> GetLastEnumerationTimestampAsync()
        {
            try
            {
                var timestamp = await _catalog.GetLastSuccessfulEnumerationUtcAsync();
                if (timestamp == null)
                {
                    return null;
                }

                return timestamp;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error getting last enumeration timestamp");
                return null;
            }
        }

        #endregion
    }
}
