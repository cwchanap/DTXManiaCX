using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// Songs inside a folder are ordered by title, not by on-disk path: sub-folders
    /// (BOX nodes) first, in folder-name order (not box.def title), then songs,
    /// A-Z ignoring case (the comparison search uses), and a cached launch lists
    /// them exactly like the scan that enumerated them.
    /// Each test runs a real cold scan, then a fresh library over the same database
    /// for the warm rebuild, and compares both against the expected order.
    /// </summary>
    [Trait("Category", "Unit")]
    public sealed class SongFolderOrderTests : IDisposable
    {
        private readonly string _testRoot = Path.Combine(
            Path.GetTempPath(),
            "DTXManiaCX_Tests",
            "SongFolderOrderTests",
            Guid.NewGuid().ToString("N"));

        public SongFolderOrderTests()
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
        public async Task Folder_ShouldListSubFoldersFirstThenSongsByTitleIgnoringCase()
        {
            var root = NewRoot("Songs");
            // Mixed case, a digit-first and a bracketed name, a song in a plain
            // (non-box) sub-folder, a chart file sitting directly in the box, and
            // two sub-boxes with songs of their own. The boxes follow their folder
            // names (Nested, other), not their titles (Nested, "apple box").
            WriteBoxDef(root, "Pack");
            WriteChart(root, "Pack/zebra/song.dtx", "zebra");
            WriteChart(root, "Pack/Apple/song.dtx", "Apple");
            WriteChart(root, "Pack/banana/song.dtx", "banana");
            WriteChart(root, "Pack/[X] Remix/song.dtx", "[X] Remix");
            WriteChart(root, "Pack/3rd Strike/song.dtx", "3rd Strike");
            WriteChart(root, "Pack/Loose/Cherry/song.dtx", "Cherry");
            WriteChart(root, "Pack/mango.dtx", "mango");
            WriteBoxDef(root, "Pack/Nested", "Nested");
            WriteChart(root, "Pack/Nested/yak/song.dtx", "yak");
            WriteChart(root, "Pack/Nested/Aardvark/song.dtx", "Aardvark");
            WriteBoxDef(root, "Pack/other", "apple box");
            WriteChart(root, "Pack/other/Song/song.dtx", "Inside Apple Box");

            var (cold, warm) = await ScanColdAndWarmAsync(new[] { root });

            var expected = new[]
            {
                "[box] Pack",
                "  [box] Nested",
                "    Aardvark",
                "    yak",
                "  [box] apple box",
                "    Inside Apple Box",
                "  3rd Strike",
                "  Apple",
                "  banana",
                "  Cherry",
                "  mango",
                "  zebra",
                "  [X] Remix",
            };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task SubFolders_ShouldFollowFolderNamesIgnoringCaseNotBoxTitles()
        {
            // Numbered/mixed-case folders whose box.def titles drop the prefix and
            // would sort the other way round by title (Alpha < beta < Zeta): NX
            // orders boxes by folder path, so only the folder names decide.
            var root = NewRoot("Songs");
            WriteBoxDef(root, "03 beta", "Alpha");
            WriteChart(root, "03 beta/song/song.dtx", "Beta Song");
            WriteBoxDef(root, "01 Zeta", "beta");
            WriteChart(root, "01 Zeta/song/song.dtx", "Zeta Song");
            WriteBoxDef(root, "02 alpha", "Zeta");
            WriteChart(root, "02 alpha/song/song.dtx", "Alpha Song");
            WriteBoxDef(root, "Pack", "Pack");
            WriteBoxDef(root, "Pack/C-folder", "Aaa");
            WriteChart(root, "Pack/C-folder/song/song.dtx", "C Song");
            WriteBoxDef(root, "Pack/b-folder", "Zzz");
            WriteChart(root, "Pack/b-folder/song/song.dtx", "B Song");
            WriteChart(root, "Pack/aaa-loose/song.dtx", "Aaa Loose");

            var (cold, warm) = await ScanColdAndWarmAsync(new[] { root });

            var expected = new[]
            {
                "[box] beta",
                "  Zeta Song",
                "[box] Zeta",
                "  Alpha Song",
                "[box] Alpha",
                "  Beta Song",
                "[box] Pack",
                "  [box] Zzz",
                "    B Song",
                "  [box] Aaa",
                "    C Song",
                "  Aaa Loose",
            };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task Songs_ShouldSortByTitleNotFolderName()
        {
            var root = NewRoot("Songs");
            WriteChart(root, "a-folder/song.dtx", "Zulu");
            WriteChart(root, "z-folder/song.dtx", "alpha");
            WriteChart(root, "m-folder/song.dtx", "Mike");

            var (cold, warm) = await ScanColdAndWarmAsync(new[] { root });

            var expected = new[] { "alpha", "Mike", "Zulu" };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task Roots_WithHeaders_ShouldKeepConfiguredRootOrderAndBundledRootLast()
        {
            // Root order is Zeta, Alpha (not alphabetical): the headers must not
            // be reordered, but everything inside each header is sorted by title.
            // Inside each root the folder (path) order is the opposite of the title
            // order, so only a real title sort puts the songs right.
            var zeta = NewRoot("Zeta");
            WriteChart(zeta, "a/song.dtx", "Zebra Song");
            WriteChart(zeta, "b/song.dtx", "apple song");
            var alpha = NewRoot("Alpha");
            WriteChart(alpha, "a/song.dtx", "yak song");
            WriteChart(alpha, "b/song.dtx", "Aardvark Song");
            var bundled = NewRoot("Bundled");
            WriteBoxDef(bundled, "Practice", "Practice");
            WriteChart(bundled, "Practice/pop/song.dtx", "Practice Song");
            WriteChart(bundled, "Aaa/song.dtx", "Aaa Bundled Song");

            var (cold, warm) = await ScanColdAndWarmAsync(
                new[] { zeta, alpha, bundled },
                bundledRoot: bundled);

            var expected = new[]
            {
                "[box] Zeta",
                "  apple song",
                "  Zebra Song",
                "[box] Alpha",
                "  Aardvark Song",
                "  yak song",
                "[box] Practice",
                "  Practice Song",
                "Aaa Bundled Song",
            };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task Roots_WithoutHeaders_ShouldSortEachRootAndKeepBundledRootLast()
        {
            // One configured root plus the bundled root: no headers, so each
            // root's own nodes are sorted and the bundled nodes stay after them
            // even though "Aardvark" would sort first overall.
            var songs = NewRoot("Songs");
            WriteChart(songs, "a/song.dtx", "Zulu");
            WriteChart(songs, "z/song.dtx", "Mike");
            var bundled = NewRoot("Bundled");
            WriteChart(bundled, "a/song.dtx", "Zed Practice");
            WriteChart(bundled, "z/song.dtx", "Aardvark Practice");

            var (cold, warm) = await ScanColdAndWarmAsync(
                new[] { songs, bundled },
                bundledRoot: bundled);

            var expected = new[] { "Mike", "Zulu", "Aardvark Practice", "Zed Practice" };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task Songs_WithEqualTitles_ShouldKeepAStableOrderByPath()
        {
            // Titles equal ignoring case: the path decides, never the exact
            // spelling, so the order is the same on every launch.
            var root = NewRoot("Songs");
            WriteChart(root, "c-dir/song.dtx", "Same");
            WriteChart(root, "a-dir/song.dtx", "same");
            WriteChart(root, "b-dir/song.dtx", "SAME");

            var (cold, warm) = await ScanColdAndWarmAsync(
                new[] { root },
                describe: node => node.Type == NodeType.Box
                    ? $"[box] {node.DisplayTitle}"
                    : $"{node.DisplayTitle}@{Path.GetFileName(Path.GetDirectoryName(node.DatabaseChart!.FilePath))}");

            var expected = new[] { "same@a-dir", "SAME@b-dir", "Same@c-dir" };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task Boxes_ShouldSortByOwnFolderNameWhateverTheirDepth()
        {
            // Plain folders (no box.def) flatten into the nearest box, so
            // "Extra/01 Arcade" and "Pack/SubBox" sit beside "02 Console" and "Pack2".
            // Each box sorts by its own folder name, never by the path leading to it;
            // equal names fall back to the full path with '/' separators. "A/Same"
            // comes before "A2/Same" because '/' sorts before '2'; a raw Windows
            // path would flip them, since '\' sorts after '2'. Titles run the
            // opposite way round to the folder names.
            var root = NewRoot("Songs");
            WriteBoxDef(root, "Extra/01 Arcade", "F Arcade");
            WriteChart(root, "Extra/01 Arcade/song/song.dtx", "Arcade Song");
            WriteBoxDef(root, "02 Console", "E Console");
            WriteChart(root, "02 Console/song/song.dtx", "Console Song");
            WriteBoxDef(root, "Pack2", "D Pack Two");
            WriteChart(root, "Pack2/song/song.dtx", "Pack Two Song");
            WriteBoxDef(root, "Pack/SubBox", "C Sub Box");
            WriteChart(root, "Pack/SubBox/song/song.dtx", "Sub Box Song");
            WriteBoxDef(root, "A/Same", "B Same A");
            WriteChart(root, "A/Same/song/song.dtx", "Same A Song");
            WriteBoxDef(root, "A2/Same", "A Same A2");
            WriteChart(root, "A2/Same/song/song.dtx", "Same A2 Song");

            var (cold, warm) = await ScanColdAndWarmAsync(new[] { root });

            var expected = new[]
            {
                "[box] F Arcade",
                "  Arcade Song",
                "[box] E Console",
                "  Console Song",
                "[box] D Pack Two",
                "  Pack Two Song",
                "[box] B Same A",
                "  Same A Song",
                "[box] A Same A2",
                "  Same A2 Song",
                "[box] C Sub Box",
                "  Sub Box Song",
            };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task DtxFilesFolders_ShouldMixWithBoxDefFoldersByFolderName()
        {
            // A DTXFiles.* folder is a box without a box.def and shows its folder
            // name as the title. The box.def folders' titles would sort first.
            var root = NewRoot("Songs");
            WriteChart(root, "DTXFiles.Zed/song/song.dtx", "Zed Song");
            WriteChart(root, "DTXFiles.alpha/song/song.dtx", "Alpha Song");
            WriteBoxDef(root, "Middle", "Aaa Middle");
            WriteChart(root, "Middle/song/song.dtx", "Middle Song");
            WriteBoxDef(root, "Extra/Cover", "Zzz Cover");
            WriteChart(root, "Extra/Cover/song/song.dtx", "Cover Song");

            var (cold, warm) = await ScanColdAndWarmAsync(new[] { root });

            var expected = new[]
            {
                "[box] Zzz Cover",
                "  Cover Song",
                "[box] DTXFiles.alpha",
                "  Alpha Song",
                "[box] DTXFiles.Zed",
                "  Zed Song",
                "[box] Aaa Middle",
                "  Middle Song",
            };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task SetDefSongs_ShouldSortBySetTitleAlongsideLooseSongs()
        {
            var root = NewRoot("Songs");
            WriteChart(root, "m-loose/song.dtx", "Mike");
            WriteChart(root, "a-loose/song.dtx", "Zulu");
            WriteChart(root, "Zed Set/basic.dtx", "Ignored Basic");
            WriteChart(root, "Zed Set/extreme.dtx", "Ignored Extreme");
            File.WriteAllText(
                Path.Combine(root, "Zed Set", "set.def"),
                "#TITLE Alpha Set\n#L1LABEL BASIC\n#L1FILE basic.dtx\n#L2LABEL EXTREME\n#L2FILE extreme.dtx\n",
                Encoding.UTF8);

            var (cold, warm) = await ScanColdAndWarmAsync(
                new[] { root },
                describe: node => $"{node.DisplayTitle} ({node.ExistingCharts!.Length} charts)");

            var expected = new[] { "Alpha Set (2 charts)", "Mike (1 charts)", "Zulu (1 charts)" };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        [Fact]
        public async Task EqualTitleSongs_ShouldOrderByLowestChartPathWhateverTheDatabaseRowOrder()
        {
            // Songs X and Y share a title and a folder. X's second chart is added by a
            // rescan: it sorts before X's first one but its database row is newer.
            // The cold scan and the warm rebuild see X's charts in different orders,
            // yet both must rank X by its lowest path (a-new.dtx), ahead of Y.
            var root = NewRoot("Songs");
            WriteChart(root, "Twin/m-old.dtx", "Twin", artist: "X");
            WriteChart(root, "Twin/f.dtx", "Twin", artist: "Y");
            var dbPath = Path.Combine(_testRoot, "db", "twins", "songs.db");
            using (var library = new SongLibrary(new SongDatabase(dbPath)))
            {
                Assert.True(await library.InitializeAsync());
                var first = await library.EnumerateAndImportSongsAsync(new[] { root });
                Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, first.Outcome);
            }

            WriteChart(root, "Twin/a-new.dtx", "Twin", artist: "X");

            var (cold, warm) = await ScanColdAndWarmAsync(
                new[] { root },
                describe: node => $"{node.DisplayTitle} by {node.DatabaseSong!.Artist} " +
                    $"({node.ExistingCharts!.Length} charts)",
                dbPath: dbPath);

            var expected = new[] { "Twin by X (2 charts)", "Twin by Y (1 charts)" };
            Assert.Equal(expected, cold);
            Assert.Equal(expected, warm);
        }

        private string NewRoot(string name)
        {
            var root = Path.Combine(_testRoot, name);
            Directory.CreateDirectory(root);
            return root;
        }

        private static void WriteBoxDef(string root, string relativeFolder, string? title = null)
        {
            var folder = Path.Combine(root, relativeFolder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(
                Path.Combine(folder, "box.def"),
                $"#TITLE: {title ?? relativeFolder}\n",
                Encoding.UTF8);
        }

        private static void WriteChart(
            string root,
            string relativePath,
            string title,
            string artist = "CI")
        {
            var path = Path.Combine(root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"""
                #TITLE: {title}
                #ARTIST: {artist}
                #BPM: 120
                #DLEVEL: 10
                #00011:01010101
                """, Encoding.UTF8);
        }

        /// <summary>
        /// Publishes the roots with a cold scan, then rebuilds them from the same
        /// database in a fresh library (a cached launch), returning each tree
        /// flattened to indented lines.
        /// </summary>
        private async Task<(List<string> Cold, List<string> Warm)> ScanColdAndWarmAsync(
            string[] roots,
            string? bundledRoot = null,
            Func<SongListNode, string>? describe = null,
            string? dbPath = null)
        {
            describe ??= node => node.Type == NodeType.Box
                ? $"[box] {node.DisplayTitle}"
                : node.DisplayTitle;
            dbPath ??= Path.Combine(_testRoot, "db", Guid.NewGuid().ToString("N"), "songs.db");

            List<string> cold;
            using (var library = new SongLibrary(new SongDatabase(dbPath), bundledSongsRoot: bundledRoot))
            {
                Assert.True(await library.InitializeAsync());
                var result = await library.EnumerateAndImportSongsAsync(roots);
                Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, result.Outcome);
                cold = Describe(library.RootSongs, describe);
            }

            List<string> warm;
            using (var library = new SongLibrary(new SongDatabase(dbPath), bundledSongsRoot: bundledRoot))
            {
                Assert.True(await library.InitializeAsync());
                await library.BuildHierarchyFromDatabaseOnceAsync(roots);
                warm = Describe(library.RootSongs, describe);
            }

            return (cold, warm);
        }

        private static List<string> Describe(
            IEnumerable<SongListNode> nodes,
            Func<SongListNode, string> describe,
            string indent = "")
        {
            var lines = new List<string>();
            foreach (var node in nodes)
            {
                lines.Add(indent + describe(node));
                lines.AddRange(Describe(node.Children, describe, indent + "  "));
            }

            return lines;
        }
    }
}
