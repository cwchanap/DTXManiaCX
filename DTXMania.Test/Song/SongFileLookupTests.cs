using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// HPA-1020 authored file resolution: exact-first lookup with a unique
    /// case-insensitive fallback. Existence and directory listing arrive as
    /// injected fakes so the exact/ambiguous branches run on every host and
    /// the fallback branch runs on Linux (production enumerates only there);
    /// real-disk tests prove nested and on-disk behavior, and actual
    /// collisions are covered where the filesystem is case-sensitive (Linux).
    /// </summary>
    [Trait("Category", "LinuxCase")]
    public sealed class SongFileLookupTests : IDisposable
    {
        private readonly string _testRoot = Path.Combine(
            Path.GetTempPath(),
            "DTXManiaCX_Tests",
            "SongFileLookupTests",
            Guid.NewGuid().ToString("N"));

        public SongFileLookupTests()
        {
            Directory.CreateDirectory(_testRoot);
        }

        public void Dispose()
        {
            if (Directory.Exists(_testRoot))
            {
                Directory.Delete(_testRoot, recursive: true);
            }
        }

        [Fact]
        public void Resolve_WhenExactPathExists_ShouldReturnItWithoutListing()
        {
            var listings = 0;
            var result = SongFileLookup.Resolve(
                "/songs/band",
                "song.dtx",
                _ => true,
                _ =>
                {
                    listings++;
                    return Array.Empty<string>();
                });

            Assert.Equal(Path.GetFullPath(Path.Combine("/songs/band", "song.dtx")), result);
            Assert.Equal(0, listings);
        }

        [Fact]
        public void Resolve_WhenCaseDrifts_ShouldReturnUniqueOnDiskSpelling()
        {
            // Fallback enumeration is Linux-only in production (Windows/macOS
            // exact checks already match case-insensitively); on those hosts
            // the fake ordinal existence seam cannot exercise this branch, so
            // it proves out on the Linux runner instead.
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            {
                return;
            }

            // Resolve normalizes the base directory with GetFullPath before
            // listing (on Windows "/songs/band" gains the current drive), so
            // the fake must be keyed on the normalized spelling, as in
            // Resolve_WhenExactLeafExistsBesideCaseSibling below.
            var baseDirectory = Path.GetFullPath("/songs/band");
            var expected = Path.Combine(baseDirectory, "SONG.DTX");
            var files = new HashSet<string>(StringComparer.Ordinal) { expected };
            var result = SongFileLookup.Resolve(
                baseDirectory,
                "song.dtx",
                path => files.Contains(path),
                dir => files.Where(path =>
                    string.Equals(Path.GetDirectoryName(path), dir, StringComparison.Ordinal)));

            Assert.Equal(expected, result);
        }

        [Fact]
        public void Resolve_WhenDotSegmentPrecedesCaseDriftedLeaf_ShouldReturnUniqueOnDiskSpelling()
        {
            // Linux-only fallback branch (see
            // Resolve_WhenCaseDrifts_ShouldReturnUniqueOnDiskSpelling). A
            // leading `./` is a valid authored reference and must not be
            // rejected before the case-insensitive fallback runs.
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            {
                return;
            }

            var baseDirectory = Path.GetFullPath("/songs/band");
            var expected = Path.Combine(baseDirectory, "SONG.DTX");
            var files = new HashSet<string>(StringComparer.Ordinal) { expected };
            var result = SongFileLookup.Resolve(
                baseDirectory,
                "./song.dtx",
                path => files.Contains(path),
                dir => files.Where(path =>
                    string.Equals(Path.GetDirectoryName(path), dir, StringComparison.Ordinal)));

            Assert.Equal(expected, result);
        }

        [Fact]
        public void Resolve_WhenMatchIsAmbiguous_ShouldReturnNull()
        {
            var dir = NewRealDirectory();
            File.WriteAllText(Path.Combine(dir, "song.dtx"), "a");
            if (!IsCaseSensitiveDirectory(dir))
            {
                // The host filesystem cannot host a real collision; the fake
                // below still proves the ambiguous branch on every runner.
                Assert.Null(SongFileLookup.Resolve(
                    dir,
                    "SONG.DTX",
                    path => false,
                    _ => new[] { "song.dtx", "SONG.DTX" }));
                return;
            }

            File.WriteAllText(Path.Combine(dir, "SONG.DTX"), "b");

            Assert.Null(SongFileLookup.Resolve(
                dir,
                "SoNg.dtx",
                File.Exists,
                Directory.EnumerateFileSystemEntries));
        }

        [Fact]
        public void Resolve_WhenMissing_ShouldReturnNull()
        {
            Assert.Null(SongFileLookup.Resolve(
                "/songs/band",
                "missing.dtx",
                _ => false,
                _ => Array.Empty<string>()));
        }

        [Theory]
        [InlineData("/abs/song.dtx")]
        [InlineData("C:\\songs\\song.dtx")]
        [InlineData("C:/songs/song.dtx")]
        [InlineData("C:song.dtx")]
        [InlineData("\\\\server\\share\\song.dtx")]
        [InlineData("//server/share/song.dtx")]
        public void Resolve_WhenReferenceIsRooted_ShouldReturnNullWithoutListing(string reference)
        {
            var result = SongFileLookup.Resolve(
                "/songs/band",
                reference,
                _ => true,
                _ => throw new InvalidOperationException("Listing must not run for rejected paths."));

            Assert.Null(result);
        }

        [Theory]
        [InlineData("../outside.dtx")]
        [InlineData("sub/../../outside.dtx")]
        public void Resolve_WhenReferenceEscapesDirectory_ShouldReturnNullWithoutListing(string reference)
        {
            var result = SongFileLookup.Resolve(
                "/songs/band",
                reference,
                _ => true,
                _ => throw new InvalidOperationException("Listing must not run for rejected paths."));

            Assert.Null(result);
        }

        [Fact]
        public void Resolve_WhenReferenceHasRepeatedSeparators_ShouldResolveExactLeaf()
        {
            // `Charts//song.dtx` is an existing chart the previous scanner
            // normalized and imported; the lookup must collapse the empty
            // segment (after the rooted check) rather than reject the
            // reference and drop the chart on rescan.
            var baseDirectory = Path.GetFullPath("/songs/band");
            var expected = Path.Combine(baseDirectory, "Charts", "song.dtx");
            var result = SongFileLookup.Resolve(
                "/songs/band",
                "Charts//song.dtx",
                path => string.Equals(path, expected, StringComparison.Ordinal),
                _ => Array.Empty<string>());

            Assert.Equal(expected, result);
        }

        [Fact]
        public void Resolve_WhenExactLeafExistsBesideCaseSibling_ShouldPreferExactLeaf()
        {
            // Fallback enumeration is Linux-only in production (see
            // Resolve_WhenCaseDrifts_ShouldReturnUniqueOnDiskSpelling).
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            {
                return;
            }

            // Case-sensitive regression (runs on every host via seams): the exact
            // leaf wins even when a differently-cased sibling would make the
            // case-insensitive fallback ambiguous.
            var baseDirectory = Path.GetFullPath("/songs");
            var expected = Path.Combine(baseDirectory, "AUDIO", "song.dtx");
            var result = SongFileLookup.Resolve(
                "/songs",
                "Audio/song.dtx",
                // Only the drifted on-disk spelling exists; the authored
                // exact path must miss so the walk takes the fallback branch.
                path => string.Equals(path, expected, StringComparison.Ordinal),
                dir =>
                {
                    if (string.Equals(dir, baseDirectory, StringComparison.Ordinal))
                        return new[] { "AUDIO" };
                    if (string.Equals(
                            dir,
                            Path.Combine(baseDirectory, "AUDIO"),
                            StringComparison.Ordinal))
                        return new[] { "song.dtx", "SONG.DTX" };
                    throw new DirectoryNotFoundException(dir);
                });

            Assert.Equal(expected, result);
        }

        [Fact]
        public void Resolve_WhenExactLeafExistsBesideCaseSiblingOnDisk_ShouldPreferExactLeaf()
        {
            var dir = NewRealDirectory();
            var nested = Path.Combine(dir, "AUDIO");
            Directory.CreateDirectory(nested);
            if (!IsCaseSensitiveDirectory(nested))
            {
                // Only a case-sensitive volume can host the real collision; the
                // seam test above proves the branch on every runner.
                return;
            }

            File.WriteAllText(Path.Combine(nested, "song.dtx"), "exact");
            File.WriteAllText(Path.Combine(nested, "SONG.DTX"), "sibling");

            // The intermediate segment drifts (audio -> AUDIO) so the leaf
            // takes the new exact-first branch; the old fallback-only leaf
            // would see two case-insensitive matches and return null.
            var result = SongFileLookup.Resolve(
                dir,
                "audio/song.dtx",
                File.Exists,
                Directory.EnumerateFileSystemEntries);

            Assert.Equal(Path.Combine(nested, "song.dtx"), result);
        }

        [Fact]
        public void Resolve_WhenNestedCaseDrifts_ShouldResolveEachMissingSegment()
        {
            var dir = NewRealDirectory();
            var nested = Path.Combine(dir, "Charts");
            Directory.CreateDirectory(nested);
            var chart = Path.Combine(nested, "Song.DTX");
            File.WriteAllText(chart, "chart");

            var result = SongFileLookup.Resolve(
                dir,
                "charts\\song.dtx",
                File.Exists,
                Directory.EnumerateFileSystemEntries);

            Assert.NotNull(result);
            Assert.True(File.Exists(result));
            Assert.True(
                string.Equals(chart, result, StringComparison.OrdinalIgnoreCase),
                $"Expected '{result}' to name '{chart}' ignoring case.");
            if (IsCaseSensitiveDirectory(dir))
            {
                // Only a case-sensitive volume can distinguish the fallback's
                // on-disk spelling from the exact hit's authored spelling.
                Assert.Equal(chart, result);
            }
        }

        [Fact]
        public void Resolve_WhenIntermediateDirectoryIsMissing_ShouldReturnNull()
        {
            Assert.Null(SongFileLookup.Resolve(
                NewRealDirectory(),
                "Nope/song.dtx",
                File.Exists,
                Directory.EnumerateFileSystemEntries));
        }

        [Fact]
        public void Resolve_WhenUniqueMatchIsADirectory_ShouldReturnNullForFileLookup()
        {
            var dir = NewRealDirectory();
            Directory.CreateDirectory(Path.Combine(dir, "data"));

            Assert.Null(SongFileLookup.Resolve(
                dir,
                "DATA",
                File.Exists,
                Directory.EnumerateFileSystemEntries));
        }

        [Fact]
        public void Resolve_WhenInputsAreBlank_ShouldReturnNullWithoutListing()
        {
            Assert.Null(SongFileLookup.Resolve(
                "",
                "song.dtx",
                _ => true,
                _ => throw new InvalidOperationException("Listing must not run.")));
            Assert.Null(SongFileLookup.Resolve(
                "/songs/band",
                "  ",
                _ => true,
                _ => throw new InvalidOperationException("Listing must not run.")));
        }

        [Fact]
        public void Resolve_WhenBaseDirectoryIsMissing_ShouldReturnNull()
        {
            Assert.Null(SongFileLookup.Resolve(
                Path.Combine(_testRoot, "absent"),
                "song.dtx",
                File.Exists,
                Directory.EnumerateFileSystemEntries));
        }

        private string NewRealDirectory()
        {
            var dir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>
        /// Probes whether a directory lives on a case-sensitive filesystem by
        /// attempting to host an actual collision: two names differing only
        /// in case hold distinct contents only on a case-sensitive volume.
        /// </summary>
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
