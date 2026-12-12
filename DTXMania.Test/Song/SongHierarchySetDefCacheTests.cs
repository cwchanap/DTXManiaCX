using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// P2-4: SET.def presence (including misses) is cached per directory for one
    /// warm rebuild, and never reused between rebuilds.
    /// </summary>
    [Trait("Category", "Unit")]
    public sealed class SongHierarchySetDefCacheTests : IDisposable
    {
        private readonly string _testRoot = Path.Combine(
            Path.GetTempPath(),
            "DTXManiaCX_Tests",
            "SongHierarchySetDefCacheTests",
            Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_testRoot))
                    Directory.Delete(_testRoot, recursive: true);
            }
            catch
            {
                // Best-effort cleanup for temp test assets.
            }
        }

        [Fact]
        public void FindOwningSetDefDirectory_WithSharedAncestorsAndNoSetDef_ShouldProbeEachDirectoryOnce()
        {
            var root = Path.Combine(_testRoot, "songs");
            var calls = 0;
            string? Resolve(string directory)
            {
                calls++;
                return null;
            }

            var presence = new Dictionary<string, string?>(StringComparer.Ordinal);
            Assert.Null(SongHierarchyBuilder.FindOwningSetDefDirectory(
                root, Path.Combine(root, "a", "b"), presence, Resolve));
            Assert.Null(SongHierarchyBuilder.FindOwningSetDefDirectory(
                root, Path.Combine(root, "a", "c"), presence, Resolve));
            Assert.Null(SongHierarchyBuilder.FindOwningSetDefDirectory(
                root, Path.Combine(root, "a", "b"), presence, Resolve));

            // Only ancestors are probed (the song's own directory is never a
            // candidate): distinct probes are root and a. Without the miss
            // cache the three walks would probe 2 + 2 + 2 = 6 times.
            Assert.Equal(2, calls);
        }

        [Fact]
        public void FindOwningSetDefDirectory_WhenAncestorHasSetDef_ShouldReturnItWithoutReprobing()
        {
            var root = Path.Combine(_testRoot, "songs");
            var calls = 0;
            string? Resolve(string directory)
            {
                calls++;
                return directory.EndsWith("a", StringComparison.Ordinal)
                    ? Path.Combine(directory, "set.def")
                    : null;
            }

            var presence = new Dictionary<string, string?>(StringComparer.Ordinal);
            var first = SongHierarchyBuilder.FindOwningSetDefDirectory(
                root, Path.Combine(root, "a", "b"), presence, Resolve);
            Assert.Equal(Path.Combine(root, "a"), first);
            Assert.Equal(2, calls);

            var second = SongHierarchyBuilder.FindOwningSetDefDirectory(
                root, Path.Combine(root, "a", "c"), presence, Resolve);
            Assert.Equal(Path.Combine(root, "a"), second);
            Assert.Equal(2, calls);
        }

        [Fact]
        public async Task BuildHierarchyFromCharts_WhenSetDefAppearsBetweenRebuilds_ShouldRegroup()
        {
            var root = Path.Combine(_testRoot, "roots");
            var bandDirectory = Path.Combine(root, "DTXFiles.Band");
            var songDirectory = Path.Combine(bandDirectory, "sub");
            Directory.CreateDirectory(songDirectory);
            var chartPath = Path.Combine(songDirectory, "song.dtx");
            await File.WriteAllTextAsync(chartPath, "#TITLE: Cache Probe\n");
            var dbPath = Path.Combine(_testRoot, "songs.db");
            using var library = new SongLibrary(new SongDatabase(dbPath));
            List<(SongEntity song, SongChart chart)> Charts() =>
                new()
                {
                    (new SongEntity { Id = 1, Title = "Cache Probe", Artist = "Tester" },
                        new SongChart { FilePath = chartPath, HasDrumChart = true, DrumLevel = 50 })
                };

            var first = await library.Hierarchy.BuildHierarchyFromCharts(root, Charts());
            var box = Assert.Single(first, node => node.Type == NodeType.Box);
            Assert.Equal("DTXFiles.Band", box.Title);
            Assert.Single(box.Children);

            // A root-level set.def claims the chart between rebuilds: the
            // second rebuild must see it (no stale miss cache) and group the
            // song at the root instead of under the band BOX.
            await File.WriteAllTextAsync(Path.Combine(root, "set.def"), "#TITLE Root;\n");
            var second = await library.Hierarchy.BuildHierarchyFromCharts(root, Charts());

            Assert.DoesNotContain(second, node => node.Type == NodeType.Box);
            var song = Assert.Single(second);
            Assert.Equal(NodeType.Score, song.Type);
        }

        // Assertions only execute on a case-sensitive filesystem (the probe
        // below early-returns otherwise); tagging LinuxCase is what makes
        // the render-linux-ubuntu runner — the only case-sensitive CI
        // runner — execute them instead of skipping on every job.
        [Fact]
        [Trait("Category", "LinuxCase")]
        public async Task BuildHierarchyFromCharts_WhenDifferentlyCasedSiblingsExist_ShouldNotMergeNonBoxCache()
        {
            var root = Path.Combine(_testRoot, "roots-case");
            var upperDirectory = Path.Combine(root, "Pack");
            var lowerDirectory = Path.Combine(root, "pack");
            Directory.CreateDirectory(upperDirectory);
            Directory.CreateDirectory(lowerDirectory);
            var probePath = Path.Combine(upperDirectory, "probe.txt");
            await File.WriteAllTextAsync(probePath, "probe");
            if (File.Exists(Path.Combine(lowerDirectory, "probe.txt")))
                return;

            var upperChartPath = Path.Combine(upperDirectory, "song1.dtx");
            var lowerChartPath = Path.Combine(lowerDirectory, "song2.dtx");
            await File.WriteAllTextAsync(upperChartPath, "#TITLE: First\n");
            await File.WriteAllTextAsync(lowerChartPath, "#TITLE: Second\n");
            await File.WriteAllTextAsync(
                Path.Combine(lowerDirectory, "box.def"), "#TITLE: LowerPack\n");
            var dbPath = Path.Combine(_testRoot, "songs-case.db");
            using var library = new SongLibrary(new SongDatabase(dbPath));
            List<(SongEntity song, SongChart chart)> Charts() =>
                new()
                {
                    (new SongEntity { Id = 1, Title = "Cache Probe One", Artist = "Tester" },
                        new SongChart { FilePath = upperChartPath, HasDrumChart = true, DrumLevel = 50 }),
                    (new SongEntity { Id = 2, Title = "Cache Probe Two", Artist = "Tester" },
                        new SongChart { FilePath = lowerChartPath, HasDrumChart = true, DrumLevel = 50 })
                };

            var result = await library.Hierarchy.BuildHierarchyFromCharts(root, Charts());

            var box = Assert.Single(result, node => node.Type == NodeType.Box);
            Assert.Contains(box.Children, node => node.Type == NodeType.Score);
        }
    }
}
