using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// HPA-1020 authored chart-media resolution: mixed-case #WAV/#AVI
    /// references resolve through the shared chart-relative fallback, and
    /// #PREVIEW/#PREIMAGE canonicalize to the chart-relative on-disk
    /// spelling once at parse time. Exact-first keeps case-insensitive
    /// volumes on the authored spelling; the fallback branches prove out on
    /// Linux.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    public sealed class MixedCaseChartMediaTests : IDisposable
    {
        private readonly string _testRoot = Path.Combine(
            Path.GetTempPath(),
            "DTXManiaCX_Tests",
            "MixedCaseChartMediaTests",
            Guid.NewGuid().ToString("N"));

        public MixedCaseChartMediaTests()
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
        public async Task ParseAsync_WhenWavCaseDrifts_ShouldResolveOnDiskFile()
        {
            var dir = NewDirectory();
            var wavPath = Path.Combine(dir, "KICK.WAV");
            await File.WriteAllBytesAsync(wavPath, Array.Empty<byte>());
            var chartPath = Path.Combine(dir, "song.dtx");
            await File.WriteAllTextAsync(
                chartPath,
                "#TITLE: Media\n#BPM: 120\n#WAV01: kick.wav\n#00112: 01\n");

            var chart = await DTXChartParser.ParseAsync(chartPath);

            var resolved = Assert.Contains("01", chart.WavDefinitions);
            Assert.True(File.Exists(resolved), $"Expected '{resolved}' to exist on disk.");
            Assert.True(
                string.Equals(resolved, wavPath, StringComparison.OrdinalIgnoreCase),
                $"Expected '{resolved}' to name '{wavPath}' ignoring case.");
            if (IsCaseSensitiveDirectory(dir))
            {
                Assert.Equal(wavPath, resolved);
            }
        }

        [Fact]
        public async Task ParseAsync_WhenWavReferenceIsNestedWithBackslashes_ShouldResolveFallback()
        {
            // Backslash separators never hit exact on non-Windows hosts, so
            // this exercises the segment fallback on every runner.
            var dir = NewDirectory();
            var audio = Path.Combine(dir, "Audio");
            Directory.CreateDirectory(audio);
            var wavPath = Path.Combine(audio, "Kick.WAV");
            await File.WriteAllBytesAsync(wavPath, Array.Empty<byte>());
            var chartPath = Path.Combine(dir, "song.dtx");
            await File.WriteAllTextAsync(
                chartPath,
                "#TITLE: Media\n#BPM: 120\n#WAV01: Audio\\KICK.wav\n#00112: 01\n");

            var chart = await DTXChartParser.ParseAsync(chartPath);

            var resolved = Assert.Contains("01", chart.WavDefinitions);
            Assert.True(File.Exists(resolved), $"Expected '{resolved}' to exist on disk.");
            Assert.True(
                string.Equals(resolved, wavPath, StringComparison.OrdinalIgnoreCase),
                $"Expected '{resolved}' to name '{wavPath}' ignoring case.");
        }

        [Fact]
        public async Task ParseAsync_WhenAviCaseDrifts_ShouldResolveVideoEventFile()
        {
            var dir = NewDirectory();
            var aviPath = Path.Combine(dir, "Tiny-Raw-Bgr24.AVI");
            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "TestData", "Video", "tiny-raw-bgr24.avi"),
                aviPath);
            Assert.True(File.Exists(aviPath), "The committed AVI fixture must stage for this test.");
            var chartPath = Path.Combine(dir, "song.dtx");
            await File.WriteAllTextAsync(
                chartPath,
                "#TITLE: Media\n#BPM: 120\n#AVI01: tiny-raw-bgr24.avi\n#00054: 01\n#00112: 01\n");

            var chart = await DTXChartParser.ParseAsync(chartPath);

            var video = Assert.Single(chart.VideoEvents);
            Assert.True(File.Exists(video.VideoFilePath), $"Expected '{video.VideoFilePath}' to exist on disk.");
            Assert.True(
                string.Equals(video.VideoFilePath, aviPath, StringComparison.OrdinalIgnoreCase),
                $"Expected '{video.VideoFilePath}' to name '{aviPath}' ignoring case.");
            if (IsCaseSensitiveDirectory(dir))
            {
                Assert.Equal(aviPath, video.VideoFilePath);
            }
        }

        [Fact]
        public async Task ParseAsync_WhenWavIsMissing_ShouldKeepChartRelativePath()
        {
            var dir = NewDirectory();
            var chartPath = Path.Combine(dir, "song.dtx");
            const string missing = "absent.wav";
            await File.WriteAllTextAsync(
                chartPath,
                $"#TITLE: Media\n#BPM: 120\n#WAV01: {missing}\n#00112: 01\n");

            var chart = await DTXChartParser.ParseAsync(chartPath);

            // Missing/ambiguous references keep the existing missing-asset
            // handling: the chart-relative path is returned untouched.
            var resolved = Assert.Contains("01", chart.WavDefinitions);
            Assert.EndsWith(missing, resolved, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ParseSongEntitiesAsync_WhenPreviewCaseDrifts_ShouldCanonicalizeOnDiskSpelling()
        {
            var dir = NewDirectory();
            await File.WriteAllBytesAsync(Path.Combine(dir, "Preview.WAV"), Array.Empty<byte>());
            await File.WriteAllBytesAsync(Path.Combine(dir, "JACKET.PNG"), Array.Empty<byte>());
            var chartPath = Path.Combine(dir, "song.dtx");
            await File.WriteAllTextAsync(
                chartPath,
                "#TITLE: Media\n#BPM: 120\n#PREVIEW: preview.wav\n#PREIMAGE: jacket.png\n");

            var (_, chart) = await DTXChartParser.ParseSongEntitiesAsync(chartPath);

            // Canonicalized values stay chart-relative (same directory here)
            // and name the on-disk files.
            Assert.Equal("Preview.WAV", chart.PreviewFile, StringComparer.OrdinalIgnoreCase);
            Assert.Equal("JACKET.PNG", chart.PreviewImage, StringComparer.OrdinalIgnoreCase);
            Assert.True(
                File.Exists(Path.Combine(dir, chart.PreviewFile)),
                $"Expected '{chart.PreviewFile}' to exist beside the chart.");
            Assert.True(
                File.Exists(Path.Combine(dir, chart.PreviewImage)),
                $"Expected '{chart.PreviewImage}' to exist beside the chart.");
            Assert.False(Path.IsPathRooted(chart.PreviewFile));
            Assert.False(Path.IsPathRooted(chart.PreviewImage));
            if (IsCaseSensitiveDirectory(dir))
            {
                Assert.Equal("Preview.WAV", chart.PreviewFile);
                Assert.Equal("JACKET.PNG", chart.PreviewImage);
            }
        }

        [Fact]
        public async Task ParseSongEntitiesAsync_WhenPreviewIsMissing_ShouldKeepAuthoredValue()
        {
            var dir = NewDirectory();
            var chartPath = Path.Combine(dir, "song.dtx");
            await File.WriteAllTextAsync(
                chartPath,
                "#TITLE: Media\n#BPM: 120\n#PREVIEW: absent.wav\n#PREIMAGE: absent.png\n");

            var (_, chart) = await DTXChartParser.ParseSongEntitiesAsync(chartPath);

            Assert.Equal("absent.wav", chart.PreviewFile);
            Assert.Equal("absent.png", chart.PreviewImage);
        }

        private string NewDirectory()
        {
            var dir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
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
