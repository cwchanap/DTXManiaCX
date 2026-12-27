using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using SongScoreEntity = DTXMania.Game.Lib.Song.Entities.SongScore;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Builds the warm-start song hierarchy from persisted charts and finalizes the
    /// cold scan's pending nodes (HPA-801 Decision C/D). Also owns the one BOX and
    /// root-node factory shared by the cold scan and this warm rebuild, so both
    /// paths agree on skin path, genre, text colour, breadcrumb, root header,
    /// bundled-root placement and root-title disambiguation. Uses the same
    /// library-owned <see cref="SongDefinitionReader"/> instance as the cold
    /// scanner; holds no publication state.
    /// </summary>
    internal sealed class SongHierarchyBuilder
    {
        private static readonly Comparer<SongListNode> SiblingOrder =
            Comparer<SongListNode>.Create(CompareSiblings);

        private readonly SongCatalogStore _catalog;
        private readonly SongDefinitionReader _definitions;
        private readonly SongRootPolicy _rootPolicy;
        private readonly string _bundledSongsRoot;
        private readonly ILogger _logger;

        public SongHierarchyBuilder(
            SongCatalogStore catalog,
            SongDefinitionReader definitions,
            SongRootPolicy rootPolicy,
            string bundledSongsRoot,
            ILogger? logger = null)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
            _rootPolicy = rootPolicy ?? throw new ArgumentNullException(nameof(rootPolicy));
            _bundledSongsRoot = bundledSongsRoot;
            _logger = logger ?? NullLogger.Instance;
        }

        /// <summary>
        /// Builds the database hierarchy without publishing it. Returns null when
        /// there is no database, no available root, or the build fails. The caller
        /// commits the result via <see cref="SongLibrary.PublishDatabaseHierarchy(SongDatabaseHierarchy)"/>,
        /// which lets activation-scoped stages defer publication to their update
        /// thread and drop it entirely if the activation retired first.
        /// </summary>
        internal async Task<SongDatabaseHierarchy?> PrepareHierarchyFromDatabaseOnceAsync(
            string[] searchPaths)
        {
            try
            {
                var newRootNodes = new List<SongListNode>();
                var allSongs = await _catalog.GetSongsAsync().ConfigureAwait(false);
                var configuredRoots = _rootPolicy.Validate(searchPaths)
                    .CanonicalRoots;
                var availableRoots = configuredRoots
                    .Where(root =>
                        _rootPolicy.Probe(root).Availability == SongRootAvailability.Available)
                    .ToArray();

                if (availableRoots.Length == 0)
                {
                    return null;
                }

                var activeChartCount = 0;
                var rootHeaders = await ResolveSongRootHeadersOrNullAsync(
                    availableRoots,
                    CancellationToken.None).ConfigureAwait(false);

                foreach (var normalizedRoot in availableRoots)
                {
                    // Get all charts that belong to this search path
                    var relevantCharts = allSongs
                        .SelectMany(song => song.Charts
                            .Where(chart =>
                                SongPathIdentity.TryNormalize(
                                    chart.FilePath,
                                    out var normalized) &&
                                SongPathIdentity.IsUnderNormalizedRoot(
                                    normalized,
                                    normalizedRoot))
                            .Select(chart => (song, chart)))
                        .ToList();

                    activeChartCount += relevantCharts.Count;

                    // Build the folder hierarchy structure from file paths
                    var pathNodes = await BuildHierarchyFromCharts(normalizedRoot, relevantCharts);
                    if (rootHeaders == null ||
                        !rootHeaders.TryGetValue(normalizedRoot, out var header))
                    {
                        newRootNodes.AddRange(pathNodes);
                        continue;
                    }

                    if (pathNodes.Count == 0)
                        continue;

                    var rootBox = CreateSongRootBoxNode(normalizedRoot, header);
                    foreach (var node in pathNodes)
                        AttachSubtree(rootBox, node);
                    newRootNodes.Add(rootBox);
                }

                SortLibraryTree(newRootNodes, availableRoots);
                return new SongDatabaseHierarchy(
                    newRootNodes,
                    availableRoots,
                    activeChartCount);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error building song list from database");
                return null;
            }
        }

        /// <summary>
        /// Builds hierarchical folder structure from chart file paths
        /// Recreates the original folder structure based on file paths
        /// </summary>
        internal async Task<List<SongListNode>> BuildHierarchyFromCharts(string searchPath, List<(SongEntity song, SongChart chart)> charts)
        {
            var rootNodes = new List<SongListNode>();
            // Match the cold scanner's path identity: ordinal on case-sensitive
            // filesystems so same-named directories differing only in case keep
            // their separate BOXes, insensitive on Windows/macOS.
            var folderNodeComparer = SongPathIdentity.IsCaseSensitive
                ? StringComparer.Ordinal
                : StringComparer.OrdinalIgnoreCase;
            var folderNodeCache = new Dictionary<string, SongListNode>(folderNodeComparer);
            // Non-BOX folder results (including a null parent) cached per
            // directory for the same rebuild: folders are memoized only when
            // they become BOX nodes, so root/Pack/Song_i/song.dtx otherwise
            // re-enumerates Pack for every song (N squared directory visits).
            // Method-local like the other rebuild caches.
            // Ordinal unconditionally, like setDefPresence below: a cached
            // non-BOX miss must never merge distinct directories (Pack vs
            // pack on case-sensitive APFS) and skip the second one's
            // box.def probe.
            var nonBoxFolderCache = new Dictionary<string, SongListNode?>(StringComparer.Ordinal);
            // SET.def presence (including misses) cached per directory for one
            // rebuild: warm roots with many folders and no SET.def would
            // otherwise re-enumerate the same ancestors once per song group.
            // The cache is method-local, so no stale results survive between
            // rebuilds. Keys stay ordinal unconditionally: IsCaseSensitive is
            // platform-derived and still false on case-sensitive APFS
            // volumes, where an insensitive cache would merge distinct
            // directories (A vs a) and skip the SET.def walk for one of them.
            var setDefPresence = new Dictionary<string, string?>(StringComparer.Ordinal);

            // Persisted Song.Id is the grouping authority. Title/artist are display
            // metadata and can legitimately collide across different directories.
            var songGroups = charts
                .GroupBy(item => item.song.Id)
                .ToList();

            foreach (var songGroup in songGroups)
            {
                var firstSong = songGroup.First().song;

                // Drop charts whose files disappeared since the freshness check,
                // per-chart: a missing first chart must not hide siblings that
                // still exist, and a missing later chart must not reach the
                // difficulty-slot builder. Skip the group only when nothing is left.
                var existingCharts = songGroup
                    .Select(item => item.chart)
                    .Where(chart =>
                        !string.IsNullOrEmpty(chart.FilePath) &&
                        File.Exists(chart.FilePath))
                    .ToArray();
                if (existingCharts.Length == 0)
                    continue;

                var firstChart = existingCharts[0];
                var allCharts = existingCharts;

                // Get the directory path relative to the search path
                var fullDirectoryPath = Path.GetDirectoryName(firstChart.FilePath);
                if (string.IsNullOrEmpty(fullDirectoryPath))
                    continue;

                // A set.def song lives where its set.def is, even when the charts sit in
                // a child folder, matching where the scan published it.
                var songDirectoryPath = FindOwningSetDefDirectory(searchPath, fullDirectoryPath, setDefPresence)
                    ?? fullDirectoryPath;

                // Create folder hierarchy for this song
                var parentNode = await EnsureFolderHierarchy(searchPath, songDirectoryPath, folderNodeCache, nonBoxFolderCache, rootNodes);

                // Create the song node
                var songNode = CreateSongNodeFromDatabaseEntities(firstSong, allCharts);
                if (songNode != null)
                {
                    if (parentNode != null)
                    {
                        parentNode.AddChild(songNode);
                        songNode.Parent = parentNode;
                    }
                    else
                    {
                        // Song is directly in the search path root
                        songNode.BreadcrumbPath = songNode.Title;
                        rootNodes.Add(songNode);
                    }
                }
            }

            return rootNodes;
        }

        /// <summary>
        /// The one folder order shared by the cold scan and the warm rebuild, so a
        /// cached launch lists a folder exactly like the scan did: sub-folders (BOX
        /// nodes) first, in folder-name order ignoring case (not by box.def title,
        /// so numbered folders such as "01 Arcade" keep their order as in NX), then
        /// songs A-Z by display title with the comparison search uses. Applied
        /// recursively through every BOX.
        /// </summary>
        internal static void SortFolderChildren(List<SongListNode> siblings)
        {
            // OrderBy is stable, so nodes that compare fully equal keep their build order.
            var sorted = siblings.OrderBy(node => node, SiblingOrder).ToList();
            siblings.Clear();
            siblings.AddRange(sorted);
            foreach (var box in sorted.Where(node => node.Type == NodeType.Box))
                SortFolderChildren(box.Children);
        }

        /// <summary>
        /// Sorts a finished library tree (run after the cold scan finalizes its
        /// songs and at the end of the warm rebuild). Top-level nodes stay grouped
        /// by the active root they live under, in root order, so a root header keeps
        /// its configured place and the bundled root stays last; each group is then
        /// ordered by <see cref="SortFolderChildren"/>.
        /// </summary>
        internal static void SortLibraryTree(
            List<SongListNode> rootNodes,
            IReadOnlyList<string> activeRoots)
        {
            var roots = activeRoots.Select(SongPathIdentity.Normalize).ToArray();
            int RootIndex(SongListNode node)
            {
                var path = node.Type == NodeType.Box
                    ? node.DirectoryPath
                    : node.DatabaseChart?.FilePath;
                if (SongPathIdentity.TryNormalize(path, out var normalized))
                {
                    for (var index = 0; index < roots.Length; index++)
                    {
                        if (SongPathIdentity.IsUnderNormalizedRoot(normalized, roots[index]))
                            return index;
                    }
                }

                return roots.Length;
            }

            var groups = rootNodes.GroupBy(RootIndex).OrderBy(group => group.Key).ToList();
            rootNodes.Clear();
            foreach (var group in groups)
            {
                var siblings = group.ToList();
                SortFolderChildren(siblings);
                rootNodes.AddRange(siblings);
            }
        }

        internal static int CompareSiblings(SongListNode left, SongListNode right)
        {
            var leftIsBox = left.Type == NodeType.Box;
            if (leftIsBox != (right.Type == NodeType.Box))
                return leftIsBox ? -1 : 1;

            if (leftIsBox)
            {
                // Plain folders are flattened into their nearest BOX, so sibling
                // BOXes can sit at different depths: compare each folder's own name,
                // then its full path to settle equal names.
                var byName = string.Compare(
                    GetFolderName(left),
                    GetFolderName(right),
                    StringComparison.OrdinalIgnoreCase);
                if (byName != 0)
                    return byName;

                var leftPath = SlashSeparated(left.DirectoryPath);
                var rightPath = SlashSeparated(right.DirectoryPath);
                var byPath = string.Compare(leftPath, rightPath, StringComparison.OrdinalIgnoreCase);
                return byPath != 0
                    ? byPath
                    : SongPathIdentity.CanonicalComparer.Compare(leftPath, rightPath);
            }

            var byTitle = string.Compare(
                left.DisplayTitle,
                right.DisplayTitle,
                StringComparison.OrdinalIgnoreCase);
            return byTitle != 0
                ? byTitle
                : SongPathIdentity.CanonicalComparer.Compare(
                    GetLowestChartPath(left),
                    GetLowestChartPath(right));
        }

        private static string GetFolderName(SongListNode box) =>
            Path.GetFileName(Path.TrimEndingDirectorySeparator(box.DirectoryPath ?? ""));

        // Path tie-breaks use '/' on every platform: '\' sorts after digits and
        // letters while '/' sorts before them, so equal names under "A/" and "A2/"
        // would otherwise order differently on Windows.
        private static string SlashSeparated(string? path) =>
            (path ?? "").Replace(Path.DirectorySeparatorChar, '/');

        /// <summary>
        /// The song's lowest chart path: the same on both paths however the song's
        /// charts were discovered or ordered in the database.
        /// </summary>
        private static string GetLowestChartPath(SongListNode song)
        {
            var chartPaths = song.ExistingCharts is { Length: > 0 } charts
                ? charts.Select(chart => chart.FilePath)
                : new[] { song.DatabaseChart?.FilePath ?? "" };
            return chartPaths
                .Select(SlashSeparated)
                .Min(SongPathIdentity.CanonicalComparer) ?? "";
        }

        /// <summary>
        /// Returns the folder above <paramref name="directory"/> (from
        /// <paramref name="root"/> down) whose set.def claims its charts, or null.
        /// The cold scan stops descending at the first folder holding a set.def and
        /// publishes everything it references there.
        /// <paramref name="presence"/> caches set.def presence (including misses)
        /// per directory for one rebuild; <paramref name="resolveSetDef"/>
        /// overrides the disk lookup for tests (null means the real lookup).
        /// </summary>
        internal static string? FindOwningSetDefDirectory(
            string root,
            string directory,
            Dictionary<string, string?> presence,
            Func<string, string?>? resolveSetDef = null)
        {
            var relative = Path.GetRelativePath(root, directory);
            if (relative == ".")
                return null;

            resolveSetDef ??= static current => SongFileLookup.Resolve(
                current,
                "set.def",
                File.Exists,
                Directory.EnumerateFileSystemEntries);
            var current = root;
            foreach (var segment in relative.Split(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                if (!presence.TryGetValue(current, out var setDefPath))
                {
                    setDefPath = resolveSetDef(current);
                    presence[current] = setDefPath;
                }
                if (setDefPath != null)
                    return current;
                current = Path.Combine(current, segment);
            }

            return null;
        }

        /// <summary>
        /// Ensures folder hierarchy exists for a given path
        /// Returns the deepest folder node for the path
        /// </summary>
        private async Task<SongListNode?> EnsureFolderHierarchy(string searchPath, string fullPath, Dictionary<string, SongListNode> folderCache, Dictionary<string, SongListNode?> nonBoxCache, List<SongListNode> rootNodes)
        {
            if (string.IsNullOrEmpty(fullPath) || fullPath.Equals(searchPath, StringComparison.OrdinalIgnoreCase))
                return null;

            // Check cache first
            if (folderCache.TryGetValue(fullPath, out var cachedNode))
                return cachedNode;

            if (nonBoxCache.TryGetValue(fullPath, out var cachedParentNode))
                return cachedParentNode;

            var parentPath = Path.GetDirectoryName(fullPath);
            var folderName = Path.GetFileName(fullPath);

            if (string.IsNullOrEmpty(folderName))
                return null;

            // Recursively ensure parent folder exists (only if parentPath is not null/empty)
            SongListNode? parentNode = null;
            if (!string.IsNullOrEmpty(parentPath))
            {
                parentNode = await EnsureFolderHierarchy(searchPath, parentPath, folderCache, nonBoxCache, rootNodes);
            }

            // Check if this is a DTXFiles.* prefixed folder or has box.def
            var isDTXFilesFolder = folderName.StartsWith("DTXFiles.", StringComparison.OrdinalIgnoreCase);
            var boxDefPath = SongFileLookup.Resolve(
                fullPath,
                "box.def",
                File.Exists,
                Directory.EnumerateFileSystemEntries);

            // Create folder node if it's a BOX folder
            if (isDTXFilesFolder || boxDefPath != null)
            {
                BoxDefinition? boxDef = null;
                if (boxDefPath != null)
                {
                    try
                    {
                        boxDef = await _definitions.ParseBoxDefinitionAsync(boxDefPath, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Error parsing box.def at {BoxDefPath}", boxDefPath);
                    }
                }

                // The shared BOX factory keeps this warm rebuild visually identical
                // to the cold scan (title, genre, skin, text colour, breadcrumb).
                var folderNode = CreateBoxNodeFromDirectory(
                    new DirectoryInfo(fullPath),
                    parentNode,
                    boxDef);

                // Add to parent or root
                if (parentNode != null)
                {
                    parentNode.AddChild(folderNode);
                }
                else
                {
                    // This is a top-level folder, add to root nodes
                    rootNodes.Add(folderNode);
                }

                folderCache[fullPath] = folderNode;
                return folderNode;
            }

            // If not a BOX folder, treat as part of the path but don't create a folder node.
            // Memoize the miss (including a null parent) for this rebuild so
            // sibling songs under the same folder do not re-probe box.def.
            nonBoxCache[fullPath] = parentNode;
            return parentNode;
        }

        /// <summary>
        /// Fills the cold scan's temporary song placeholders with their persisted
        /// charts after the database import commits. Placeholder identity, parent,
        /// breadcrumb and slot layout survive untouched, and the finished tree is
        /// sorted like a cached database reload, so the published tree equals what
        /// that reload would rebuild.
        /// </summary>
        internal void FinalizePendingNodes(
            SongEnumerationBatch batch,
            IReadOnlyDictionary<string, SongChart> chartsByPath)
        {
            foreach (var pending in batch.PendingSongs)
            {
                var placeholder = pending.Placeholder;
                var resolvedCharts = new List<SongChart>();
                // A set.def may list one file in several slots; songs.db keeps it once.
                foreach (var path in pending.OrderedChartPaths
                    .Distinct(SongPathIdentity.CanonicalComparer))
                {
                    if (chartsByPath.TryGetValue(path, out var chart))
                        resolvedCharts.Add(chart);
                }

                placeholder.Scores = new SongScoreEntity?[placeholder.Scores.Length];
                if (resolvedCharts.Count == 0)
                {
                    RemovePlaceholder(batch, placeholder);
                    continue;
                }

                // Slots take the difficulty order GetCurrentDifficultyChart plays them in,
                // not discovery order, exactly as CreateSongNodeFromDatabaseEntities
                // rebuilds them on a cached launch: sort every chart, then fill the slots.
                var slot = 0;
                foreach (var chart in resolvedCharts
                    .GetDifficultySlotCharts()
                    .Take(placeholder.Scores.Length))
                {
                    var (instrument, difficultyLevel) =
                        GetPrimaryInstrumentAndDifficulty(chart);
                    var label = SongChartHelper.GetDisplayName(chart);
                    placeholder.DifficultyLabels[slot] = label;
                    placeholder.SetScore(slot, new SongScoreEntity
                    {
                        ChartId = chart.Id,
                        Instrument = instrument,
                        DifficultyLevel = difficultyLevel,
                        DifficultyLabel = label
                    });
                    slot++;
                }

                placeholder.DatabaseSong = resolvedCharts[0].Song;
                placeholder.DatabaseChart = resolvedCharts[0];
                placeholder.DatabaseSongId = resolvedCharts[0].SongId;
                // The chart set the slots were built from, exactly as the warm
                // rebuild attaches it in CreateSongNodeFromDatabaseEntities:
                // GetCurrentDifficultyChart selects from this, not the
                // DatabaseSong.Charts navigation collection, so a persisted
                // row whose parse failed on this scan can never be picked for
                // gameplay while its slot shows a successful sibling.
                placeholder.ExistingCharts = resolvedCharts.ToArray();
                HydrateScoreVariants(placeholder, resolvedCharts);
            }

            // Last, once every song holds its final charts: the order must not
            // depend on which placeholders were dropped or reassigned above.
            SortLibraryTree(batch.RootNodes, batch.ActiveRoots);
        }

        private static void RemovePlaceholder(
            SongEnumerationBatch batch,
            SongListNode placeholder)
        {
            var node = placeholder;
            while (node.Parent != null)
            {
                var parent = node.Parent;
                parent.RemoveChild(node);
                // A BOX whose last chart was rejected would be published empty and
                // could not be entered, so drop it too and keep walking up.
                if (parent.Type != NodeType.Box || parent.Children.Count > 0)
                    return;

                node = parent;
            }

            batch.RootNodes.Remove(node);
        }

        /// <summary>
        /// The one BOX factory for the cold scan and the warm rebuild: applies a
        /// parsed box.def (title, genre, skin path, text colour) onto a BOX node,
        /// falling back to the folder name as the title.
        /// </summary>
        internal SongListNode CreateBoxNodeFromDirectory(DirectoryInfo directory, SongListNode? parent, BoxDefinition? boxDef)
        {
            // A box.def without #TITLE parses to an empty Title (not null), so
            // ?? alone would publish a BOX with no name — treat blank as absent,
            // matching the root-header fallback.
            var title = string.IsNullOrWhiteSpace(boxDef?.Title)
                ? directory.Name
                : boxDef!.Title;
            var boxNode = SongListNode.CreateBoxNode(title, directory.FullName, parent);

            if (boxDef != null)
            {
                boxNode.Genre = boxDef.Genre ?? "";
                boxNode.SkinPath = boxDef.SkinPath ?? "";
                boxNode.TextColor = new Microsoft.Xna.Framework.Color(
                    boxDef.TextColor.R,
                    boxDef.TextColor.G,
                    boxDef.TextColor.B,
                    boxDef.TextColor.A);
            }

            return boxNode;
        }

        /// <summary>
        /// Resolves the root BOX headers when more than one configured root is active,
        /// otherwise null so a lone root merges into the top level. The bundled songs
        /// root never gets a header: its own BOX folders sit beside the user's library
        /// rather than pushing a single configured root one level deeper.
        /// </summary>
        internal async Task<IReadOnlyDictionary<string, (BoxDefinition? Definition, string Title)>?>
            ResolveSongRootHeadersOrNullAsync(
                IReadOnlyList<string> activeRoots,
                CancellationToken cancellationToken)
        {
            var headerRoots = activeRoots
                .Where(root => !_rootPolicy.AreSameRoot(root, _bundledSongsRoot))
                .ToArray();
            return headerRoots.Length > 1
                ? await ResolveSongRootHeadersAsync(headerRoots, cancellationToken).ConfigureAwait(false)
                : null;
        }

        /// <summary>
        /// Reads each active root's box.def once and settles the title its top-level BOX
        /// shows: the box.def #TITLE when set, otherwise the folder name. Titles that would
        /// collide fall back to the root's full path so every root stays distinguishable.
        /// </summary>
        private async Task<IReadOnlyDictionary<string, (BoxDefinition? Definition, string Title)>>
            ResolveSongRootHeadersAsync(
                IReadOnlyList<string> activeRoots,
                CancellationToken cancellationToken)
        {
            var definitions = new BoxDefinition?[activeRoots.Count];
            var titles = new string[activeRoots.Count];
            for (var index = 0; index < activeRoots.Count; index++)
            {
                var boxDefPath = SongFileLookup.Resolve(
                    activeRoots[index],
                    "box.def",
                    File.Exists,
                    Directory.EnumerateFileSystemEntries);
                definitions[index] = boxDefPath != null
                    ? await _definitions.ParseBoxDefinitionAsync(boxDefPath, cancellationToken).ConfigureAwait(false)
                    : null;
                titles[index] = string.IsNullOrWhiteSpace(definitions[index]?.Title)
                    ? GetSongRootFolderName(activeRoots[index])
                    : definitions[index]!.Title!;
            }

            var displayTitles = DisambiguateSongRootTitles(activeRoots, titles);
            var headers = new Dictionary<string, (BoxDefinition?, string)>(StringComparer.Ordinal);
            for (var index = 0; index < activeRoots.Count; index++)
                headers[activeRoots[index]] = (definitions[index], displayTitles[index]);

            return headers;
        }

        /// <summary>
        /// Creates the top-level BOX that holds one configured song root when more than
        /// one root is active, so each folder browses as its own entry instead of every
        /// root's songs being merged into a single root page. A box.def in the root
        /// supplies colours like any other BOX; the title comes from
        /// <see cref="ResolveSongRootHeadersAsync"/>.
        /// </summary>
        internal SongListNode CreateSongRootBoxNode(
            string root,
            (BoxDefinition? Definition, string Title) header)
        {
            var boxNode = CreateBoxNodeFromDirectory(new DirectoryInfo(root), parent: null, header.Definition);
            boxNode.IsSongRoot = true;
            boxNode.Title = header.Title;
            boxNode.BreadcrumbPath = header.Title;
            return boxNode;
        }

        /// <summary>
        /// Returns <paramref name="titles"/> with every title that more than one root
        /// would show (case-insensitively) replaced by that root's full path. Repeats
        /// until the shown titles are unique, since a fallback path can itself match
        /// another root's box.def title; roots are distinct, so this always settles.
        /// </summary>
        internal static IReadOnlyList<string> DisambiguateSongRootTitles(
            IReadOnlyList<string> roots,
            IReadOnlyList<string> titles)
        {
            var result = titles.ToArray();
            bool changed;
            do
            {
                changed = false;
                var collisions = result
                    .GroupBy(title => title, StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Count() > 1)
                    .Select(group => group.Key)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                for (var index = 0; index < result.Length; index++)
                {
                    if (!collisions.Contains(result[index]) ||
                        string.Equals(result[index], roots[index], StringComparison.Ordinal))
                        continue;

                    result[index] = roots[index];
                    changed = true;
                }
            }
            while (changed);

            return result;
        }

        private static string GetSongRootFolderName(string root)
        {
            var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
            return string.IsNullOrEmpty(folderName) ? root : folderName;
        }

        /// <summary>
        /// Re-parents an already-built subtree and refreshes every descendant breadcrumb,
        /// since <see cref="SongListNode.AddChild"/> only updates the direct child.
        /// </summary>
        private static void AttachSubtree(SongListNode parent, SongListNode node)
        {
            parent.AddChild(node);
            RefreshDescendantBreadcrumbs(node);
        }

        private static void RefreshDescendantBreadcrumbs(SongListNode node)
        {
            foreach (var child in node.Children)
            {
                child.BreadcrumbPath = $"{node.BreadcrumbPath} > {child.Title}";
                RefreshDescendantBreadcrumbs(child);
            }
        }

        /// <summary>
        /// Creates a SongListNode from database entities (song + charts)
        /// </summary>
        internal SongListNode? CreateSongNodeFromDatabaseEntities(SongEntity song, SongChart[] charts)
        {
            try
            {
                if (charts.Length == 0) return null;

                // Use the first chart for the primary file path
                var primaryChart = charts[0];
                var orderedCharts = charts.GetDifficultySlotCharts();

                // Create the song node using the first chart
                var songNode = SongListNode.CreateSongNode(
                    song,
                    primaryChart,
                    hydratePersistedScores: false);

                songNode.DatabaseSongId = song.Id;
                // The chart set the slots are built from, minus rows whose files
                // no longer exist: GetCurrentDifficultyChart selects from this,
                // not DatabaseSong.Charts, so a missing chart can never be picked
                // for gameplay while its slot shows an existing sibling.
                songNode.ExistingCharts = charts;

                // The factory seeded slots from only the primary chart. Rebuild the
                // complete metadata layout from scratch, even for a single chart, so the
                // slots and labels match what enumeration publishes and unused
                // instrument slots from that chart cannot survive the ordered pass.
                songNode.Scores = new SongScore?[5];
                songNode.PublishScoreVariants(
                    Array.Empty<KeyValuePair<ScoreVariantKey, SongScore>>());

                int scoreIndex = 0;
                // Slots follow SongChartHelper.GetDifficultySlotCharts, the order
                // GetCurrentDifficultyChart maps a difficulty index into and the scan's
                // FinalizePendingNodes publishes, so DifficultyLabels[scoreIndex] belongs to the
                // chart that difficulty plays. Without this, an arbitrary database ordering could
                // place an EXTREME chart's label in slot 0 while difficulty 0 loads the BASIC chart,
                // making the performance-stage badge show the wrong difficulty cell.
                foreach (var chart in orderedCharts.Take(5)) // Limit to 5 difficulties
                {
                    if (scoreIndex >= songNode.Scores.Length) break;

                    var (primaryInstrument, difficultyLevel) =
                        GetPrimaryInstrumentAndDifficulty(chart);
                    string difficultyLabelText = SongChartHelper.GetDisplayName(chart);

                    songNode.SetScore(scoreIndex, new DTXMania.Game.Lib.Song.Entities.SongScore
                    {
                        ChartId = chart.Id,
                        Instrument = primaryInstrument,
                        DifficultyLevel = difficultyLevel,
                        DifficultyLabel = difficultyLabelText
                    });

                    songNode.DifficultyLabels[scoreIndex] = difficultyLabelText;
                    scoreIndex++;
                }

                // Metadata slots are now final. Publish every eagerly loaded persisted
                // speed as one complete immutable snapshot; only 1.00x replaces Scores.
                HydrateScoreVariants(songNode, charts);

                return songNode;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error creating song node from database entities");
                return null;
            }
        }

        private static void HydrateScoreVariants(
            SongListNode songNode,
            IEnumerable<SongChart> charts)
        {
            var chartArray = charts.ToArray();
            var variants = new Dictionary<ScoreVariantKey, SongScore>();

            for (int difficultyIndex = 0;
                difficultyIndex < songNode.Scores.Length;
                difficultyIndex++)
            {
                var metadata = songNode.Scores[difficultyIndex];
                if (metadata == null)
                    continue;

                metadata.PlaySpeedPercent = PlaySpeedRange.Default;
                variants[new ScoreVariantKey(
                    difficultyIndex,
                    PlaySpeedRange.Default)] = metadata.Clone();

                var persistedScores = chartArray
                    .Where(chart => metadata.ChartId != 0
                        ? chart.Id == metadata.ChartId
                        : chart.GetDifficultyLevel(
                            metadata.Instrument.ToString()) == metadata.DifficultyLevel)
                    .SelectMany(chart =>
                        chart.Scores ?? Enumerable.Empty<SongScore>())
                    .Where(score => score.Instrument == metadata.Instrument);

                foreach (var persisted in persistedScores)
                {
                    var snapshot = CreateScoreSnapshot(persisted);
                    snapshot.ChartId = metadata.ChartId;
                    snapshot.Instrument = metadata.Instrument;
                    snapshot.DifficultyLevel = metadata.DifficultyLevel;
                    snapshot.DifficultyLabel = metadata.DifficultyLabel;
                    variants[new ScoreVariantKey(
                        difficultyIndex,
                        persisted.PlaySpeedPercent)] = snapshot;
                }
            }

            songNode.PublishScoreVariants(variants);
        }

        internal static (
            EInstrumentPart instrument,
            int difficultyLevel) GetPrimaryInstrumentAndDifficulty(
                SongChart chart)
        {
            return (EInstrumentPart.DRUMS, SongChartHelper.GetDrumSlotLevel(chart).Level);
        }

        /// <summary>
        /// Creates a detached score snapshot with only its own pitch-bearing history
        /// rows and rebuilds the legacy display lines from that scoped collection.
        /// </summary>
        internal static SongScore CreateScoreSnapshot(SongScore source)
        {
            var snapshot = source.Clone();
            snapshot.PerformanceHistory = snapshot.PerformanceHistory
                .Where(h => h.SongScoreId == source.Id)
                .OrderBy(h => h.DisplayOrder)
                .ToList();
            snapshot.PlayHistoryLines = snapshot.PerformanceHistory
                .Select(history => history.HistoryLine)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Take(GameConstants.PlayHistory.MaxRecentPlays)
                .ToList();
            return snapshot;
        }
    }
}
