using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// HPA-1020 mixed-case library coverage: uppercase SET.def discovery,
    /// nested case-drifted chart references through both SET.def joins
    /// (enumeration and inventory), escape/ambiguous rejection, and cold/warm
    /// identity. Exact-first resolution preserves behavior on
    /// case-insensitive volumes; the fallback branches prove out on Linux.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    public sealed class MixedCaseScanTests : IDisposable
    {
        private readonly string _testRoot = Path.Combine(
            Path.GetTempPath(),
            "DTXManiaCX_Tests",
            "MixedCaseScanTests",
            Guid.NewGuid().ToString("N"));

        public MixedCaseScanTests()
        {
            Directory.CreateDirectory(_testRoot);
        }

        public void Dispose()
        {
            if (Directory.Exists(_testRoot))
            {
                try
                {
                    Directory.Delete(_testRoot, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }

        [Fact]
        public async Task UppercaseSetDef_WithNestedMixedCaseReference_ShouldImportSingleSong()
        {
            // Uppercase literal discovery (SET.DEF) plus a nested reference
            // with authored backslashes and case drift
            // (Charts\SONG.DTX vs Charts/Song.DTX on disk).
            var root = NewRoot();
            var band = Path.Combine(root, "Band");
            var charts = Path.Combine(band, "Charts");
            Directory.CreateDirectory(charts);
            var chartPath = Path.Combine(charts, "Song.DTX");
            await WriteChartAsync(chartPath, "Mixed Band Song");
            await File.WriteAllTextAsync(
                Path.Combine(band, "SET.DEF"),
                "#TITLE Mixed Band\n#L1LABEL Basic\n#L1FILE Charts\\SONG.DTX\n",
                Encoding.UTF8);
            BackdateTree(root);

            using var library = await ScanAsync(root);

            var scores = FlattenScores(library.RootSongs).ToArray();
            var score = Assert.Single(scores);
            Assert.NotNull(score.DatabaseSong);
            var chart = Assert.Single(score.DatabaseSong!.Charts);
            // The persisted path must name the on-disk file: exact-hit
            // authored spelling on case-insensitive volumes, resolved
            // on-disk spelling where the fallback ran.
            Assert.True(
                string.Equals(chart.FilePath, chartPath, StringComparison.OrdinalIgnoreCase),
                $"Expected '{chart.FilePath}' to name '{chartPath}' ignoring case.");
            if (IsCaseSensitiveDirectory(root))
            {
                Assert.Equal(chartPath, chart.FilePath);
            }
        }

        [Fact]
        public async Task UppercaseSetDef_WithNestedMixedCaseReference_ShouldMatchInventoryWithoutRescan()
        {
            // The inventory's second SET.def join must resolve the same chart
            // as enumeration, or the freshness check would see phantom changes
            // and rescan forever on case-sensitive volumes.
            var root = NewRoot();
            var band = Path.Combine(root, "Band");
            var charts = Path.Combine(band, "Charts");
            Directory.CreateDirectory(charts);
            await WriteChartAsync(Path.Combine(charts, "Song.DTX"), "Mixed Band Song");
            await File.WriteAllTextAsync(
                Path.Combine(band, "SET.DEF"),
                "#TITLE Mixed Band\n#L1FILE Charts\\SONG.DTX\n",
                Encoding.UTF8);
            BackdateTree(root);

            using var library = await ScanAsync(root);

            Assert.NotEmpty(FlattenScores(library.RootSongs));
            Assert.False(await library.NeedsEnumerationAsync(new[] { root }));
        }

        [Fact]
        public async Task SetDef_WithEscapingReference_ShouldSkipEscape()
        {
            var root = NewRoot();
            var band = Path.Combine(root, "Band");
            Directory.CreateDirectory(band);
            var escapeChart = Path.Combine(root, "escape.dtx");
            await WriteChartAsync(escapeChart, "Escape");
            await File.WriteAllTextAsync(
                Path.Combine(band, "set.def"),
                "#TITLE Band\n#L1FILE ../escape.dtx\n",
                Encoding.UTF8);
            BackdateTree(root);

            using var library = await ScanAsync(root);

            // The escaping reference is rejected: no set.def song is created.
            // The referenced file is still discovered as its own loose chart,
            // which is the pre-existing behavior for unclaimed files.
            var scores = FlattenScores(library.RootSongs).ToArray();
            Assert.DoesNotContain(scores, score => string.Equals(score.Title, "Band", StringComparison.Ordinal));
            Assert.Contains(
                scores,
                score => score.DatabaseSong?.Charts.Any(chart =>
                    string.Equals(chart.FilePath, escapeChart, StringComparison.OrdinalIgnoreCase)) == true);
        }

        [Fact]
        public async Task SetDef_WithAmbiguousReference_ShouldSkipChart()
        {
            var root = NewRoot();
            if (!IsCaseSensitiveDirectory(root))
            {
                // The host filesystem cannot stage an actual collision; the
                // ambiguous branch is still proven on every runner by the
                // injected-fake resolver tests.
                return;
            }

            var band = Path.Combine(root, "Band");
            Directory.CreateDirectory(band);
            await WriteChartAsync(Path.Combine(band, "song.dtx"), "Lower");
            await WriteChartAsync(Path.Combine(band, "SONG.DTX"), "Upper");
            await File.WriteAllTextAsync(
                Path.Combine(band, "set.def"),
                "#TITLE Band\n#L1FILE SoNg.dtx\n",
                Encoding.UTF8);
            BackdateTree(root);

            using var library = await ScanAsync(root);

            // Ambiguous keeps missing-asset handling: nothing is imported
            // from this set.def directory.
            Assert.Empty(FlattenScores(library.RootSongs));
        }

        [Fact]
        public async Task ColdScan_ThenWarmReload_ShouldKeepSameChartPath()
        {
            var root = NewRoot();
            var band = Path.Combine(root, "Band");
            var charts = Path.Combine(band, "Charts");
            Directory.CreateDirectory(charts);
            var chartPath = Path.Combine(charts, "Song.DTX");
            await WriteChartAsync(chartPath, "Mixed Band Song");
            await File.WriteAllTextAsync(
                Path.Combine(band, "SET.DEF"),
                "#TITLE Mixed Band\n#L1LABEL Basic\n#L1FILE Charts\\SONG.DTX\n",
                Encoding.UTF8);
            BackdateTree(root);
            var dbPath = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"), "songs.db");

            string coldPath;
            using (var cold = new SongLibrary(new SongDatabase(dbPath)))
            {
                Assert.True(await cold.InitializeAsync());
                await cold.EnumerateAndImportSongsAsync(new[] { root });
                var coldScore = Assert.Single(FlattenScores(cold.RootSongs));
                coldPath = Assert.Single(coldScore.DatabaseSong!.Charts).FilePath;
            }

            using (var warm = new SongLibrary(new SongDatabase(dbPath)))
            {
                Assert.True(await warm.InitializeAsync());
                await warm.BuildHierarchyFromDatabaseOnceAsync(new[] { root });
                var warmScore = Assert.Single(FlattenScores(warm.RootSongs));
                var warmChart = Assert.Single(warmScore.DatabaseSong!.Charts);
                Assert.Equal(coldPath, warmChart.FilePath);
                Assert.Equal("Mixed Band", warmScore.DatabaseSong!.Title);
            }
        }

        private string NewRoot()
        {
            var root = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return root;
        }

        private async Task<SongLibrary> ScanAsync(string root)
        {
            // The database lives beside the scanned root, never inside it,
            // so publishing cannot perturb the root's own freshness watermark.
            var library = new SongLibrary(
                new SongDatabase(Path.Combine(_testRoot, Guid.NewGuid().ToString("N"), "songs.db")));
            Assert.True(await library.InitializeAsync());
            var result = await library.EnumerateAndImportSongsAsync(new[] { root });
            Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, result.Outcome);
            return library;
        }

        private static async Task WriteChartAsync(string path, string title)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, $"""
                #TITLE: {title}
                #ARTIST: CI
                #BPM: 120
                #DLEVEL: 10
                #00011:01010101
                """, Encoding.UTF8);
        }

        /// <summary>
        /// Pins the whole fixture tree safely before the scan watermark so the
        /// freshness check reaches steady state deterministically. Both
        /// creation and write times are pinned: the inventory compares both
        /// for charts and set.defs.
        /// </summary>
        private static void BackdateTree(string root)
        {
            var stamp = DateTime.UtcNow.AddMinutes(-10);
            foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).Prepend(root))
            {
                Directory.SetLastWriteTimeUtc(dir, stamp);
                Directory.SetCreationTimeUtc(dir, stamp);
            }

            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                File.SetLastWriteTimeUtc(file, stamp);
                File.SetCreationTimeUtc(file, stamp);
            }
        }

        private static IEnumerable<SongListNode> FlattenScores(IEnumerable<SongListNode> roots)
        {
            foreach (var node in roots)
            {
                if (node.Type == NodeType.Score)
                {
                    yield return node;
                }

                foreach (var child in FlattenScores(node.Children))
                {
                    yield return child;
                }
            }
        }

        private static bool IsCaseSensitiveDirectory(string dir)
        {
            var lower = Path.Combine(dir, "caseprobe.tmp");
            var upper = Path.Combine(dir, "CASEPROBE.TMP");
            try
            {
                File.WriteAllText(lower, "a");
                File.WriteAllText(upper, "b");
                return File.ReadAllText(lower) == "a"
                    && File.ReadAllText(upper) == "b";
            }
            catch (IOException)
            {
                return false;
            }
            finally
            {
                TryDelete(lower);
                TryDelete(upper);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}
