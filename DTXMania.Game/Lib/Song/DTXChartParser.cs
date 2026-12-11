using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Diagnostics;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Import;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// DTX chart parser for gameplay note data and metadata
    /// Parses DTX files to extract notes for the 10 NX lanes (channels 11-1C) and song metadata
    /// Consolidates functionality from DTXMetadataParser
    /// Based on DTXManiaNX parsing patterns
    /// </summary>
    public class DTXChartParser
    {
        #region Private Fields

        // Guitar Pro / MusicXML tabs are converted to DTX text in memory (HPA-693).
        private static readonly string[] _supportedExtensions =
            new[] { ".dtx", ".gda", ".g2d", ".bms", ".bme", ".bml" }.Concat(TabChartConverter.Extensions).ToArray();
        private static bool _encodingProviderRegistered;

        /// <summary>
        /// The set of chart file extensions this parser accepts, without the
        /// leading dot (e.g. ".dtx", ".gda"). Exposed so filesystem-scan helpers
        /// (cache-freshness counts, change detection) enumerate exactly the same
        /// formats as full enumeration, which filters via
        /// <see cref="IsSupportedFile"/>. Without this, counting only "*.dtx"
        /// permanently mismatches libraries containing .gda/.g2d/.bms/.bme/.bml
        /// charts and forces a full rescan on every startup.
        /// </summary>
        public static IReadOnlyCollection<string> SupportedExtensions => _supportedExtensions;

        #endregion

        #region Constants

        /// <summary>
        /// DTX channel to lane index mapping
        /// Maps DTX channels to visual lane positions based on PerformanceUILayout.LaneType:
        ///   Lane 0: LC (Left Cymbal/Crash)
        ///   Lane 1: HH (Hi-Hat)
        ///   Lane 2: LP (Left Pedal)
        ///   Lane 3: SN (Snare)
        ///   Lane 4: HT (High Tom)
        ///   Lane 5: DB (Bass Drum)
        ///   Lane 6: LT (Low Tom)
        ///   Lane 7: FT (Floor Tom)
        ///   Lane 8: CY (Cymbal/Right Crash)
        ///   Lane 9: RD (Ride)
        /// </summary>
        private static readonly Dictionary<int, int> ChannelToLaneMap = new Dictionary<int, int>
        {
            // Standard DTX drum channels mapped to visual lanes
            { 0x11, 1 }, // HiHat Close -> Lane 1 (HH)
            { 0x12, 3 }, // Snare -> Lane 3 (SN)
            { 0x13, 5 }, // Bass Drum -> Lane 5 (DB)
            { 0x14, 4 }, // High Tom -> Lane 4 (HT)
            { 0x15, 6 }, // Low Tom -> Lane 6 (LT)
            { 0x16, 8 }, // Crash/Cymbal -> Lane 8 (CY)
            { 0x17, 7 }, // Floor Tom -> Lane 7 (FT)
            { 0x18, 1 }, // HiHat Open -> Lane 1 (HH) - same lane as HiHat Close
            { 0x19, 9 }, // Ride -> Lane 9 (RD)
            { 0x1A, 0 }, // Left Crash -> Lane 0 (LC)
            { 0x1B, 2 }, // Left Pedal -> Lane 2 (LP)
            { 0x1C, 2 }, // Left Bass Drum -> Lane 2 (LP) - left pedal lane
        };

        /// <summary>
        /// Narrow read-only channel→lane lookup (HPA-509): backs the notation
        /// strip's label anchors without exposing or copying the mapping table.
        /// </summary>
        internal static bool TryGetLane(int channel, out int lane)
        {
            return ChannelToLaneMap.TryGetValue(channel, out lane);
        }

        /// <summary>
        /// Ticks per measure in DTX format
        /// </summary>
        private const int TicksPerMeasure = 192;

        private enum PendingTempoKind
        {
            DirectBpm,
            ReferencedBpm
        }

        private sealed class PendingTempoDirective
        {
            public int Bar { get; init; }
            public int Tick { get; init; }
            public PendingTempoKind Kind { get; init; }
            public double DirectBpm { get; init; }
            public string ReferenceId { get; init; } = "";
        }


        #endregion

        #region Constructor

        /// <summary>
        /// Static constructor to initialize encoding provider
        /// </summary>
        static DTXChartParser()
        {
            // Register encoding provider for Shift_JIS support (only once)
            if (!_encodingProviderRegistered)
            {
                try
                {
                    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                    _encodingProviderRegistered = true;
                }
                catch (Exception)
                {
                }
            }
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Parses a DTX file and returns a ParsedChart with notes and metadata
        /// </summary>
        /// <param name="filePath">Path to the DTX file</param>
        /// <returns>ParsedChart containing notes and metadata</returns>
        public static async Task<ParsedChart> ParseAsync(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException($"DTX file not found: {filePath}");

            var convertedDtx = ConvertTabFile(filePath);
            var timeline = await ParseTimelineCoreAsync(filePath, convertedDtx);
            var chart = timeline.Chart;

            // Find background audio file
            FindBackgroundAudio(chart, timeline.WavDefinitions, filePath);

            // Resolve whole-file video event paths against the final #AVI/#VIDEO map
            ResolveVideoEventPaths(chart, timeline.VideoDefinitions, filePath);

            // Attach per-WAV volume/pan so playback honors #VOLUME/#PAN definitions
            chart.SetWavVolumes(timeline.WavVolumes);
            chart.SetWavPans(timeline.WavPans);

            return chart;
        }

        /// <summary>
        /// The finalized gameplay chart plus the media definition tables collected
        /// during the timeline parse. <see cref="ParseAsync"/> resolves media paths
        /// from these; the catalog metadata path only projects duration and lane
        /// counts and never probes the filesystem for media (HPA-732).
        /// </summary>
        private sealed class TimelineParseResult
        {
            public required ParsedChart Chart { get; init; }
            public required Dictionary<string, string> WavDefinitions { get; init; }
            public required Dictionary<string, int> WavVolumes { get; init; }
            public required Dictionary<string, int> WavPans { get; init; }
            public required Dictionary<string, string> VideoDefinitions { get; init; }
        }

        /// <summary>
        /// Encoding candidates for chart text: UTF-8 first, then the system
        /// default and Shift_JIS when the code page is available.
        /// </summary>
        private static List<Encoding> CreateChartEncodings()
        {
            var encodings = new List<Encoding>
            {
                Encoding.UTF8,
                Encoding.Default
            };

            try
            {
                encodings.Add(Encoding.GetEncoding("Shift_JIS"));
            }
            catch (ArgumentException)
            {
                // Shift_JIS not available, continue with available encodings
            }

            return encodings;
        }

        /// <summary>
        /// Runs the gameplay timeline parse: encoding attempts, pending-tempo
        /// resolution and <see cref="ParsedChart.FinalizeChart"/>. Shared by
        /// <see cref="ParseAsync"/> (which then resolves media paths) and the
        /// catalog metadata path (which only reads duration and lane counts).
        /// </summary>
        private static async Task<TimelineParseResult> ParseTimelineCoreAsync(
            string filePath,
            byte[]? convertedDtx)
        {
            var encodings = CreateChartEncodings();

            // BMS-family charts reset #xxx02 measure lengths each bar; every
            // other suffix (DTX/GDA/G2D and unlisted direct-parse paths)
            // carries the active length forward, matching DTXManiaNX.
            var carryMeasureLengthsForward = !ResetsMeasureLengthsPerBar(filePath);

            ParsedChart chart = null!;
            Dictionary<string, string> wavDefinitions = null!; // WAV ID -> file path
            Dictionary<string, int> wavVolumes = null!;        // WAV ID -> volume (0-100)
            Dictionary<string, int> wavPans = null!;           // WAV ID -> pan (-100..100)
            Dictionary<string, string> videoDefinitions = null!; // Video ID -> file path (#AVIxx/#VIDEOxx)

            // Each encoding attempt gets fresh chart/dict state. If an attempt throws
            // mid-parse, its partial Notes (a List, not a dict) and NotesPerLane counters
            // are discarded rather than carried into the next attempt where they would
            // duplicate. The three WAV dicts use key assignment so they would self-heal,
            // but the list-based state does not — hence per-attempt instantiation.
            //
            // Note: the retry path is currently unreachable through this method because
            // the parser is fully defensive (no throw on malformed input) and Encoding.UTF8
            // uses replacement fallback (invalid bytes become U+FFFD, no throw). The
            // per-attempt instantiation is defensive hardening for a future strict-encoding
            // or test-seam scenario. See DTXChartParserTests for the mechanical
            // proof of why shared state would duplicate notes.
            //
            // Failure detection uses a `parsed` flag (set true only after a full,
            // exception-free parse) rather than checking Notes.Count. The old Notes.Count
            // check was inconsistent: success was "no throw" but failure was "zero notes,"
            // so a file that added notes on a failed attempt before throwing would skip
            // the failure throw and return a truncated chart. The flag makes success and
            // failure symmetric on "did any attempt complete without throwing."
            //
            // The catch is narrowed to IOException (I/O errors during file reading) and
            // DecoderFallbackException (strict-encoding decode failures, forward-looking).
            // Programmer errors (NullReferenceException, IndexOutOfRangeException, etc.)
            // propagate immediately rather than being swallowed as "encoding failures."
            Exception? lastException = null;
            var parsed = false;

            foreach (var encoding in encodings)
            {
                chart = new ParsedChart(filePath);
                chart.TimingMap.CarryMeasureLengthsForward = carryMeasureLengthsForward;
                wavDefinitions = new Dictionary<string, string>();
                wavVolumes = new Dictionary<string, int>();
                wavPans = new Dictionary<string, int>();
                videoDefinitions = new Dictionary<string, string>();

                try
                {
                    var bpmDefinitions = new Dictionary<string, double>();
                    var pendingTempoDirectives = new List<PendingTempoDirective>();

                    using var stream = OpenChartStream(filePath, convertedDtx);
                    using var reader = new StreamReader(stream, encoding);

                    await ParseFileContentWithTimingAsync(
                        reader,
                        chart,
                        wavDefinitions,
                        wavVolumes,
                        wavPans,
                        bpmDefinitions,
                        pendingTempoDirectives,
                        videoDefinitions);

                    ResolvePendingTempoDirectives(chart, bpmDefinitions, pendingTempoDirectives);

                    // Full parse completed without exception — this attempt succeeded.
                    parsed = true;
                    break;
                }
                catch (Exception ex) when (ex is IOException or DecoderFallbackException)
                {
                    lastException = ex;
                    // Try next encoding
                    continue;
                }
            }

            // If no encoding fully succeeded, throw the last exception
            if (!parsed && lastException != null)
            {
                throw new InvalidOperationException($"Failed to parse DTX file with any encoding: {filePath}", lastException);
            }

            chart.FinalizeChart();

            return new TimelineParseResult
            {
                Chart = chart,
                WavDefinitions = wavDefinitions,
                WavVolumes = wavVolumes,
                WavPans = wavPans,
                VideoDefinitions = videoDefinitions
            };
        }

        /// <summary>
        /// Parses a DTX file and returns Song and SongChart entities (metadata parsing)
        /// Consolidates functionality from DTXMetadataParser
        /// </summary>
        /// <param name="filePath">Path to the DTX file</param>
        /// <returns>Tuple containing Song and SongChart entities</returns>
        public static async Task<(DTXMania.Game.Lib.Song.Entities.Song song, SongChart chart)> ParseSongEntitiesAsync(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException($"DTX file not found: {filePath}");

            var fileInfo = new FileInfo(filePath);

            // Create Song entity (shared metadata)
            var song = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "",
                Artist = "",
                Genre = "",
                Comment = "",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            // Create SongChart entity (file-specific data)
            var chart = new SongChart
            {
                FilePath = filePath,
                FileSize = fileInfo.Length,
                LastModified = fileInfo.LastWriteTime,
                FileFormat = fileInfo.Extension.ToLowerInvariant(),
                Duration = 0.0,
                BGMAdjust = 0
            };

            // Validate file extension
            if (!IsSupported(chart.FileFormat))
            {
                // Set fallback title for unsupported files
                song.Title = Path.GetFileNameWithoutExtension(filePath);
                return (song, chart);
            }

            try
            {
                // Tab inputs convert once; the same bytes feed the header reader
                // and the single timeline parse below (HPA-732).
                var convertedDtx = ConvertTabFile(filePath);
                await ParseFileHeaderToEntitiesAsync(filePath, song, chart, convertedDtx);

                // Exact catalog metadata comes from the same finalized timeline
                // the gameplay parser produces; media paths stay gameplay-only.
                var timeline = await ParseTimelineCoreAsync(filePath, convertedDtx);
                ApplyTimelineMetadata(chart, timeline.Chart);
            }
            // A tab that cannot be converted (e.g. no drum track) has no playable
            // chart, so it propagates and the song scan skips the file (HPA-693).
            catch (Exception) when (!TabChartConverter.IsTabFile(filePath))
            {
                // Return entities with basic file info even if parsing fails
                if (string.IsNullOrEmpty(song.Title))
                {
                    song.Title = Path.GetFileNameWithoutExtension(filePath);
                }
            }

            return (song, chart);
        }

        /// <summary>
        /// Projects the finalized gameplay timeline into catalog fields: exact
        /// duration in seconds and the ten per-lane drum note counts (HPA-732).
        /// Guitar/bass stay zero — the parser is drum-only.
        /// </summary>
        private static void ApplyTimelineMetadata(SongChart chart, ParsedChart parsed)
        {
            var durationSeconds = parsed.DurationMs / 1000.0;
            // Malformed timing directives can inflate the timeline far beyond
            // what TimeSpan.FromSeconds accepts; the catalog stores only
            // representable durations so song-select formatting never throws.
            chart.Duration = SongChartHelper.IsRepresentableDurationSeconds(durationSeconds)
                ? durationSeconds
                : 0.0;

            var laneCounts = new int[10];
            var drumNoteCount = 0;
            for (var lane = 0; lane < laneCounts.Length; lane++)
            {
                var count = parsed.NotesPerLane.TryGetValue(lane, out var laneCount)
                    ? laneCount
                    : 0;
                laneCounts[lane] = count;
                drumNoteCount += count;
            }

            chart.DrumLaneNoteCounts = laneCounts;
            chart.DrumNoteCount = drumNoteCount;
            chart.GuitarNoteCount = 0;
            chart.BassNoteCount = 0;
        }

        /// <summary>
        /// Checks if the file format is supported
        /// </summary>
        public static bool IsSupported(string extension)
        {
            return Array.Exists(_supportedExtensions, ext =>
                ext.Equals(extension, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Quick check if a file is a supported DTX format
        /// </summary>
        public static bool IsSupportedFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return false;

            var extension = Path.GetExtension(filePath).ToLowerInvariant();
            return Array.Exists(_supportedExtensions, ext => ext == extension);
        }

        /// <summary>
        /// Whether the file at <paramref name="filePath"/> belongs to the
        /// BMS family whose channel 02 measure lengths reset each bar.
        /// All other suffixes carry the active length forward (NX default).
        /// </summary>
        private static bool ResetsMeasureLengthsPerBar(string filePath) =>
            Path.GetExtension(filePath).ToLowerInvariant() is ".bms" or ".bme" or ".bml";

        /// <summary>
        /// Converts a Guitar Pro / MusicXML tab to UTF-8 DTX bytes once per parse
        /// (HPA-693); null for DTX-family files, which are read from disk.
        /// </summary>
        private static byte[]? ConvertTabFile(string filePath) =>
            TabChartConverter.IsTabFile(filePath)
                ? Encoding.UTF8.GetBytes(TabChartConverter.ConvertFileToDtx(filePath))
                : null;

        private static Stream OpenChartStream(string filePath, byte[]? convertedDtx) =>
            convertedDtx != null
                ? new MemoryStream(convertedDtx, writable: false)
                : new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

        #endregion

        #region Private Methods

        /// <summary>
        /// Parses the content of a DTX file
        /// </summary>
        // Kept as a narrow compatibility seam for existing parser diagnostics/tests that
        // invoke this private method reflectively. Public parsing uses the stateful overload
        // below so each encoding attempt owns fresh timing syntax state.
        private static async Task ParseFileContentAsync(
            StreamReader reader,
            ParsedChart chart,
            Dictionary<string, string> wavDefinitions,
            Dictionary<string, int> wavVolumes,
            Dictionary<string, int> wavPans)
        {
            var bpmDefinitions = new Dictionary<string, double>();
            var pendingTempoDirectives = new List<PendingTempoDirective>();
            var videoDefinitions = new Dictionary<string, string>();

            await ParseFileContentWithTimingAsync(
                reader,
                chart,
                wavDefinitions,
                wavVolumes,
                wavPans,
                bpmDefinitions,
                pendingTempoDirectives,
                videoDefinitions);

            ResolvePendingTempoDirectives(chart, bpmDefinitions, pendingTempoDirectives);
        }

        private static async Task ParseFileContentWithTimingAsync(
            StreamReader reader,
            ParsedChart chart,
            Dictionary<string, string> wavDefinitions,
            Dictionary<string, int> wavVolumes,
            Dictionary<string, int> wavPans,
            IDictionary<string, double> bpmDefinitions,
            IList<PendingTempoDirective> pendingTempoDirectives,
            IDictionary<string, string> videoDefinitions)
        {
            string? line;

            while ((line = await reader.ReadLineAsync()) != null)
            {
                line = line.Trim();

                // Skip empty lines and comments
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("//"))
                    continue;

                if (TryHandleExtendedBpmDefinition(line, bpmDefinitions))
                    continue;

                if (TryHandleVideoDefinition(line, videoDefinitions))
                    continue;

                // DTX headers and timeline rows can be interleaved. In particular,
                // DTXCreator may place #xxxC2 rows before its #WAVxx definitions.
                // Dispatch each line by its own shape rather than permanently
                // switching to timeline-only parsing after the first measure row.
                if (IsTimelineData(line))
                {
                    ParseMeasureData(line, chart, pendingTempoDirectives);
                }
                else
                {
                    ParseHeaderCommand(line, chart, wavDefinitions, wavVolumes, wavPans);
                }
            }
        }

        private static bool TryHandleExtendedBpmDefinition(
            string line,
            IDictionary<string, double> bpmDefinitions)
        {
            line = line.Trim();
            if (!line.StartsWith("#BPM", StringComparison.OrdinalIgnoreCase))
                return false;

            var colonIndex = line.IndexOf(':');
            var command = colonIndex >= 0
                ? line.Substring(0, colonIndex).Trim()
                : line;

            if (command.Equals("#BPM", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!command.StartsWith("#BPM", StringComparison.OrdinalIgnoreCase) ||
                command.Length != 6)
            {
                return true;
            }

            var referenceId = command.Substring(4).ToUpperInvariant();
            var value = colonIndex >= 0
                ? line.Substring(colonIndex + 1).Trim()
                : "";

            if (TryParseDouble(value, out var bpm) &&
                double.IsFinite(bpm) && bpm > 0)
            {
                bpmDefinitions[referenceId] = bpm;
            }

            return true;
        }

        /// <summary>
        /// Recognizes whole-file background video definitions (#AVIxx, with #VIDEOxx as
        /// an alias sharing the same id namespace). Runs before the data-section split
        /// so definitions placed after timeline rows still register; later definitions
        /// overwrite earlier ones. Malformed shapes (including #AVIPANxx) are consumed
        /// with a diagnostic and ignored.
        /// </summary>
        private static bool TryHandleVideoDefinition(
            string line,
            IDictionary<string, string> videoDefinitions)
        {
            if (!line.StartsWith("#AVI", StringComparison.OrdinalIgnoreCase) &&
                !line.StartsWith("#VIDEO", StringComparison.OrdinalIgnoreCase))
                return false;

            var colonIndex = line.IndexOf(':');
            if (colonIndex == -1)
            {
                return true;
            }

            var command = line.Substring(0, colonIndex).Trim();
            var expectedLength = command.StartsWith("#VIDEO", StringComparison.OrdinalIgnoreCase)
                ? 8   // #VIDEOxx
                : 6;  // #AVIxx
            if (command.Length != expectedLength)
            {
                return true;
            }

            var videoId = command.Substring(expectedLength - 2).ToUpperInvariant();
            var value = line.Substring(colonIndex + 1).Trim();

            // Remove quotes if present (consistent with header parsing)
            if (value.StartsWith('"') && value.EndsWith('"') && value.Length > 1)
            {
                value = value.Substring(1, value.Length - 2);
            }

            // An empty/whitespace target (e.g. "#AVI01:") must not register.
            // ResolveBGMPath("") resolves to the chart directory, which would make
            // ResolveVideoEventPaths treat the event as resolved and start a decode
            // against a directory. Leaving the definition unregistered keeps the
            // event unresolved so the stage retains the static background.
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            videoDefinitions[videoId] = value;
            return true;
        }

        /// <summary>
        /// Parses header commands like #BPM and #WAV definitions
        /// </summary>
        private static void ParseHeaderCommand(string line, ParsedChart chart, Dictionary<string, string> wavDefinitions, Dictionary<string, int> wavVolumes, Dictionary<string, int> wavPans)
        {
            if (!line.StartsWith('#'))
                return;

            var colonIndex = line.IndexOf(':');
            if (colonIndex == -1)
                return;

            var command = line.Substring(0, colonIndex).Trim().ToUpperInvariant();
            var value = line.Substring(colonIndex + 1).Trim();

            // Remove quotes if present
            if (value.StartsWith('"') && value.EndsWith('"') && value.Length > 1)
            {
                value = value.Substring(1, value.Length - 2);
            }

            switch (command)
            {
                case "#BPM":
                    if (TryParseDouble(value, out var bpm) &&
                        double.IsFinite(bpm) && bpm > 0)
                        chart.Bpm = bpm;
                    break;

                default:
                    // Per-WAV volume: #WAVVOL01 / #VOLUME01 (0-100, default 100).
                    // Per-WAV pan: #WAVPAN01 / #PAN01 (-100 left .. +100 right, default 0).
                    // Checked before the generic #WAV branch since #WAVVOL/#WAVPAN
                    // also start with "#WAV".
                    if (command.StartsWith("#WAVVOL") && command.Length > 7)
                    {
                        TryStoreVolume(command.Substring(7), value, wavVolumes);
                    }
                    else if (command.StartsWith("#WAVPAN") && command.Length > 7)
                    {
                        TryStorePan(command.Substring(7), value, wavPans);
                    }
                    // Check for WAV definitions: #WAV01, #WAV02, etc.
                    else if (command.StartsWith("#WAV") && command.Length > 4)
                    {
                        var wavId = command.Substring(4);
                        wavDefinitions[wavId] = value;
                        // Found WAV definition
                    }
                    else if (command.StartsWith("#VOLUME") && command.Length > 7)
                    {
                        TryStoreVolume(command.Substring(7), value, wavVolumes);
                    }
                    else if (command.StartsWith("#PAN") && !command.StartsWith("#PANEL") && command.Length > 4)
                    {
                        TryStorePan(command.Substring(4), value, wavPans);
                    }
                    break;
            }
        }

        /// <summary>
        /// Stores a per-WAV volume (clamped to DTXMania's 0-100 range) keyed by WAV id.
        /// Silently ignores non-numeric parameters (e.g. the #PANEL metadata header).
        /// </summary>
        private static void TryStoreVolume(string wavId, string value, Dictionary<string, int> wavVolumes)
        {
            if (string.IsNullOrEmpty(wavId))
                return;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var volume))
                wavVolumes[wavId] = Math.Clamp(volume, 0, 100);
        }

        /// <summary>
        /// Stores a per-WAV pan (clamped to DTXMania's -100..+100 range) keyed by WAV id.
        /// Silently ignores non-numeric parameters (e.g. the #PANEL metadata header).
        /// </summary>
        private static void TryStorePan(string wavId, string value, Dictionary<string, int> wavPans)
        {
            if (string.IsNullOrEmpty(wavId))
                return;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pan))
                wavPans[wavId] = Math.Clamp(pan, -100, 100);
        }

        /// <summary>
        /// Parses measure data lines for note information
        /// </summary>
        private static void ParseMeasureData(
            string line,
            ParsedChart chart,
            IList<PendingTempoDirective> pendingTempoDirectives)
        {
            if (!IsTimelineData(line))
                return;

            if (!line.Contains(':'))
            {
                return;
            }

            var colonIndex = line.IndexOf(':');
            var measureChannelPart = line.Substring(1, colonIndex - 1); // Remove # or *
            var noteData = line.Substring(colonIndex + 1).Trim();

            // Parse measure and channel
            if (!TryParseMeasureAndChannel(measureChannelPart, out int measure, out int channel))
                return;

            if (channel == 0x02)
            {
                if (TryParseDouble(noteData, out var multiplier) &&
                    double.IsFinite(multiplier) && multiplier > 0)
                {
                    chart.TimingMap.SetMeasureLength(measure, multiplier);
                }

                return;
            }

            if (channel == 0x03 || channel == 0x08)
            {
                ParseTempoDirectives(noteData, measure, channel, pendingTempoDirectives);
                return;
            }

            // Check if this is BGM channel (01)
            if (channel == 0x01)
            {
                // Parse BGM events from channel 01
                ParseBGMEvents(noteData, measure, chart);
                return;
            }

            // Whole-file background video channels: 54 and 5A deliberately normalize
            // to the same event behavior (HPA-11)
            if (channel == 0x54 || channel == 0x5A)
            {
                ParseVideoEvents(noteData, measure, chart);
                return;
            }

            // Check if this is a drum lane channel (11-1C)
            if (!ChannelToLaneMap.TryGetValue(channel, out var laneIndex))
            {
                // Skipping unmapped channel
                return;
            }


            // Parse notes from the data
            var notesBefore = chart.Notes.Count;
            ParseNotesFromData(noteData, measure, channel, laneIndex, chart);
            var notesAdded = chart.Notes.Count - notesBefore;

        }

        private static int CalculatePairTick(int pairIndex, int pairCount)
        {
            return (int)((double)pairIndex / pairCount * TicksPerMeasure);
        }

        /// <summary>
        /// Enumerates the non-zero two-character event cells in measure data, yielding
        /// the uppercase cell value and its tick position within the measure. Shared by
        /// BGM (channel 01) and video (channels 54/5A) event parsing.
        /// </summary>
        private static IEnumerable<(string Pair, int Tick)> EnumerateNonZeroEventPairs(string noteData)
        {
            var pairCount = noteData.Length / 2;
            for (var i = 0; i < pairCount; i++)
            {
                var pair = noteData.Substring(i * 2, 2).ToUpperInvariant();

                // Skip empty events (00)
                if (pair == "00" || string.IsNullOrWhiteSpace(pair))
                    continue;

                yield return (pair, CalculatePairTick(i, pairCount));
            }
        }

        private static void ParseTempoDirectives(
            string noteData,
            int measure,
            int channel,
            IList<PendingTempoDirective> pendingTempoDirectives)
        {
            var pairCount = noteData.Length / 2;
            if (pairCount == 0)
            {
                return;
            }

            for (var i = 0; i < pairCount; i++)
            {
                var pair = noteData.Substring(i * 2, 2).ToUpperInvariant();
                if (pair == "00")
                    continue;

                var tick = CalculatePairTick(i, pairCount);
                if (channel == 0x03)
                {
                    if (int.TryParse(pair, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var directBpm) &&
                        directBpm > 0)
                    {
                        pendingTempoDirectives.Add(new PendingTempoDirective
                        {
                            Bar = measure,
                            Tick = tick,
                            Kind = PendingTempoKind.DirectBpm,
                            DirectBpm = directBpm
                        });
                    }
                }
                else
                {
                    pendingTempoDirectives.Add(new PendingTempoDirective
                    {
                        Bar = measure,
                        Tick = tick,
                        Kind = PendingTempoKind.ReferencedBpm,
                        ReferenceId = pair
                    });
                }
            }
        }

        private static void ResolvePendingTempoDirectives(
            ParsedChart chart,
            IReadOnlyDictionary<string, double> bpmDefinitions,
            IReadOnlyList<PendingTempoDirective> directives)
        {
            foreach (var directive in directives)
            {
                double bpm;
                if (directive.Kind == PendingTempoKind.DirectBpm)
                {
                    bpm = directive.DirectBpm;
                }
                else if (!bpmDefinitions.TryGetValue(directive.ReferenceId, out bpm))
                {
                    continue;
                }

                if (double.IsFinite(bpm) && bpm > 0)
                    chart.TimingMap.SetTempoChange(directive.Bar, directive.Tick, bpm);
            }
        }

        /// <summary>
        /// Parses BGM events from channel 01 measure data
        /// </summary>
        private static void ParseBGMEvents(string noteData, int measure, ParsedChart chart)
        {
            if (string.IsNullOrWhiteSpace(noteData))
                return;

            foreach (var (pair, tick) in EnumerateNonZeroEventPairs(noteData))
            {
                chart.AddBGMEvent(new BGMEvent(measure, tick, pair));
            }
        }

        /// <summary>
        /// Parses whole-file background video events from channels 54/5A measure data
        /// </summary>
        private static void ParseVideoEvents(string noteData, int measure, ParsedChart chart)
        {
            if (string.IsNullOrWhiteSpace(noteData))
                return;

            foreach (var (pair, tick) in EnumerateNonZeroEventPairs(noteData))
            {
                chart.AddVideoEvent(new ChartVideoEvent(measure, tick, pair));
            }
        }

        /// <summary>
        /// Parses individual notes from measure data
        /// </summary>
        private static void ParseNotesFromData(string noteData, int measure, int channel, int laneIndex, ParsedChart chart)
        {
            if (string.IsNullOrWhiteSpace(noteData))
                return;

            // DTX uses pairs of characters to represent notes
            // Each pair represents one note position within the measure
            var pairCount = noteData.Length / 2;
            if (pairCount == 0)
                return;

            for (int i = 0; i < pairCount; i++)
            {
                if (i * 2 + 1 >= noteData.Length)
                    break;

                // Normalize to uppercase so note values always match #WAV header keys
                // which are stored as uppercase by ParseHeaderCommand (.ToUpperInvariant).
                var pair = noteData.Substring(i * 2, 2).ToUpperInvariant();

                // Skip empty notes (00)
                if (pair == "00" || string.IsNullOrWhiteSpace(pair))
                    continue;

                // Calculate tick position within the measure
                // Fixed: Use i (pair index) and pairCount for proper positioning
                var tick = CalculatePairTick(i, pairCount);

                // Create note, recording its authored slot: Tick above is truncated, so notation needs the exact position
                var note = new Note(laneIndex, measure, tick, channel, pair)
                {
                    PairIndex = i,
                    PairCount = pairCount
                };
                chart.AddNote(note);
            }
        }

        /// <summary>
        /// Checks if a line contains timeline data (measure data)
        /// </summary>
        private static bool IsTimelineData(string line)
        {
            if (line.StartsWith('#') && line.Length >= 6)
            {
                var measurePart = line.Substring(1, 5);
                return measurePart.All(c => char.IsDigit(c) || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'));
            }
            return false;
        }

        /// <summary>
        /// Tries to parse measure and channel from measure data line
        /// </summary>
        private static bool TryParseMeasureAndChannel(string measureChannelPart, out int measure, out int channel)
        {
            measure = 0;
            channel = 0;

            if (measureChannelPart.Length != 5) // MMMCC format
                return false;

            var measureStr = measureChannelPart.Substring(0, 3); // First 3 chars = measure
            var channelStr = measureChannelPart.Substring(3, 2); // Last 2 chars = channel

            return int.TryParse(measureStr, out measure) &&
                   int.TryParse(channelStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out channel);
        }

        /// <summary>
        /// Finds the background audio file from WAV definitions and resolves BGM event file paths
        /// </summary>
        private static void FindBackgroundAudio(ParsedChart chart, Dictionary<string, string> wavDefinitions, string dtxFilePath)
        {
            // Build resolved (id -> absolute path) map for all WAV definitions and hand to chart
            var resolved = new Dictionary<string, string>(wavDefinitions.Count);
            foreach (var kvp in wavDefinitions)
            {
                resolved[kvp.Key] = ResolveBGMPath(kvp.Value, dtxFilePath);
            }
            chart.SetWavDefinitions(resolved);

            // Resolve BGM event file paths first
            foreach (var bgmEvent in chart.BGMEvents)
            {
                if (wavDefinitions.TryGetValue(bgmEvent.WavId, out string? wavPath)
                    && wavPath != null)
                {
                    bgmEvent.AudioFilePath = ResolveBGMPath(wavPath, dtxFilePath);
                }
            }

            // Find the background music WAV file for legacy compatibility
            // Look for common background music filenames first. Track the WAV id too
            // so the master background track can honor that WAV's #VOLUME/#PAN.
            string? backgroundWav = null;
            string? backgroundWavId = null;

            // Strategy 1: Look for common background music filenames
            var commonBgmNames = new[] { "bgm.ogg", "bgm.wav", "bgm.mp3", "background.ogg", "background.wav", "background.mp3" };
            foreach (var bgmName in commonBgmNames)
            {
                var matching = wavDefinitions.FirstOrDefault(kvp =>
                    string.Equals(Path.GetFileName(kvp.Value.Replace('\\', '/')), bgmName, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(matching.Value))
                {
                    backgroundWav = matching.Value;
                    backgroundWavId = matching.Key;
                    // Found background music by filename
                    break;
                }
            }

            // Strategy 2: If no common BGM name found and no BGM events, use the first WAV as fallback
            if (string.IsNullOrEmpty(backgroundWav) && chart.BGMEvents.Count == 0)
            {
                var first = wavDefinitions.FirstOrDefault();
                backgroundWav = first.Value;
                backgroundWavId = first.Key;
                // Using first WAV as background music fallback
            }

            if (!string.IsNullOrEmpty(backgroundWav))
            {
                chart.BackgroundAudioPath = ResolveBGMPath(backgroundWav, dtxFilePath);
                // backgroundWavId is guaranteed non-null here: it is set from a
                // Dictionary<string,string> key (which cannot be null) in the same
                // branches that set backgroundWav to a non-empty value. The guard
                // above ensures we only reach this assignment when that is the case.
                chart.BackgroundWavId = backgroundWavId!;
                // Background audio path resolved
            }
        }

        /// <summary>
        /// Resolves whole-file video event file paths against the final #AVI/#VIDEO
        /// definition map (collected across the full scan, including late definitions).
        /// Missing definitions leave the event path empty; parse still succeeds.
        /// </summary>
        private static void ResolveVideoEventPaths(
            ParsedChart chart,
            IReadOnlyDictionary<string, string> videoDefinitions,
            string dtxFilePath)
        {
            foreach (var videoEvent in chart.VideoEvents)
            {
                if (videoDefinitions.TryGetValue(videoEvent.VideoId, out var videoPath))
                    videoEvent.VideoFilePath = ResolveBGMPath(videoPath, dtxFilePath);
            }
        }

        /// <summary>
        /// Resolves a BGM file path relative to the DTX file location
        /// </summary>
        private static string ResolveBGMPath(string wavPath, string dtxFilePath)
        {
            // Normalize path separators for cross-platform compatibility
            // DTX files use backslashes; Path.Combine on non-Windows won't resolve them
            var normalizedWavPath = wavPath.Replace('\\', Path.DirectorySeparatorChar)
                                           .Replace('/', Path.DirectorySeparatorChar);

            // Check if the WAV path is already absolute
            if (Path.IsPathRooted(normalizedWavPath))
            {
                return normalizedWavPath;
            }

            // Try different resolution strategies

            // Strategy 1: Relative to DTX file directory (correct semantics: #WAV paths are
            // relative to the chart, not to the process working directory)
            var dtxDirectory = Path.GetDirectoryName(dtxFilePath) ?? "";
            var dtxRelativePath = Path.Combine(dtxDirectory, normalizedWavPath);

            if (File.Exists(dtxRelativePath))
            {
                return dtxRelativePath;
            }

            // Strategy 1b: Unique chart-relative fallback for authored
            // case/spelling drift (exact-first lookup preserves existing
            // exact behavior on case-insensitive volumes and resolves
            // case-drifted references on case-sensitive ones). This runs
            // BEFORE the working-directory fallback so a same-named file in
            // the process directory cannot shadow the chart's own media.
            if (!string.IsNullOrEmpty(dtxDirectory))
            {
                var fallback = SongFileLookup.Resolve(
                    dtxDirectory,
                    wavPath,
                    File.Exists,
                    Directory.EnumerateFileSystemEntries);
                if (fallback != null)
                {
                    return fallback;
                }
            }

            // Strategy 2: Path as-is (relative to working directory) — fallback for edge cases
            if (File.Exists(normalizedWavPath))
            {
                return normalizedWavPath;
            }

            // Strategy 3: Use the DTX-relative path even if file doesn't exist (let AudioLoader handle the error)
            return dtxRelativePath;
        }

        /// <summary>
        /// Canonicalizes a successfully resolved #PREVIEW/#PREIMAGE value to
        /// its chart-relative on-disk spelling once, after the selected
        /// decoded header is copied. Rooted references are kept rooted
        /// (separators normalized); exact hits and missing/ambiguous values
        /// keep their existing spelling except for necessary separator
        /// normalization. No re-resolution happens per consumer or per
        /// encoding attempt.
        /// </summary>
        private static string CanonicalizeChartRelativeMediaPath(string chartPath, string authored)
        {
            if (string.IsNullOrWhiteSpace(authored))
            {
                return authored;
            }

            var normalized = authored.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalized) || IsDriveLetterRooted(normalized))
            {
                return normalized;
            }

            var chartDirectory = Path.GetDirectoryName(chartPath);
            if (string.IsNullOrEmpty(chartDirectory))
            {
                return normalized;
            }

            var resolved = SongFileLookup.Resolve(
                chartDirectory,
                authored,
                File.Exists,
                Directory.EnumerateFileSystemEntries);
            if (resolved is null)
            {
                return normalized;
            }

            try
            {
                return Path.GetRelativePath(chartDirectory, resolved);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException
                    or PathTooLongException)
            {
                return normalized;
            }
        }

        private static bool IsDriveLetterRooted(string normalized)
            => normalized.Length >= 2
                && normalized[1] == ':'
                && char.IsAsciiLetter(normalized[0]);

        /// <summary>
        /// Safely parses a double value
        /// </summary>
        private static bool TryParseDouble(string value, out double result)
        {
            result = 0.0;
            if (string.IsNullOrEmpty(value))
                return false;

            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
        }

        /// <summary>
        /// Parses the header section of a DTX file to Song and SongChart entities.
        /// Duration and note counts are NOT set here — the caller projects them
        /// from the finalized gameplay timeline (HPA-732).
        /// </summary>
        /// <param name="convertedDtx">
        /// UTF-8 DTX bytes when <paramref name="filePath"/> is a tab file;
        /// null for DTX-family files read from disk.
        /// </param>
        private static async Task ParseFileHeaderToEntitiesAsync(
            string filePath,
            DTXMania.Game.Lib.Song.Entities.Song song,
            SongChart chart,
            byte[]? convertedDtx)
        {
            var encodings = CreateChartEncodings();

            DTXMania.Game.Lib.Song.Entities.Song? bestSong = null;
            SongChart? bestChart = null;
            string? bestDifficultyLabel = null;

            foreach (var encoding in encodings)
            {
                try
                {
                    var tempSong = new DTXMania.Game.Lib.Song.Entities.Song();
                    var tempChart = new SongChart();

                    using var stream = OpenChartStream(filePath, convertedDtx);
                    using var reader = new StreamReader(stream, encoding);

                    await ParseHeaderLinesToEntitiesAsync(reader, tempSong, tempChart);

                    // Check if we successfully parsed some metadata
                    if (!string.IsNullOrEmpty(tempSong.Title) || !string.IsNullOrEmpty(tempSong.Artist) ||
                        !string.IsNullOrWhiteSpace(tempChart.DifficultyLabel) || tempChart.Bpm > 0 ||
                        tempChart.DrumLevel > 0 || tempChart.GuitarLevel > 0 || tempChart.BassLevel > 0)
                    {
                        // The label chooses its clean decoding independently of
                        // title/artist: a legitimate '?' run there must not force
                        // the label onto the corrupted first-encoding fallback.
                        // Only capture a non-empty label so an earlier attempt
                        // that stopped before #DLABEL (leaving it empty) cannot
                        // shadow a later encoding's cleanly decoded label.
                        if (bestDifficultyLabel == null &&
                            !string.IsNullOrEmpty(tempChart.DifficultyLabel) &&
                            IsAuthoredLabelDecoded(tempChart.DifficultyLabel))
                        {
                            bestDifficultyLabel = tempChart.DifficultyLabel;
                        }

                        // Validate that the text is properly decoded — including the
                        // persisted difficulty label, which an ASCII title/artist
                        // pair would otherwise let a wrong encoding corrupt (HPA-732).
                        // The label uses IsAuthoredLabelDecoded: authored names may
                        // legitimately contain '?' runs, so only real decode-corruption
                        // markers (U+FFFD / stray control chars) reject an encoding.
                        if (IsTextProperlyDecoded(tempSong.Title) && IsTextProperlyDecoded(tempSong.Artist) &&
                            IsAuthoredLabelDecoded(tempChart.DifficultyLabel))
                        {
                            bestSong = tempSong;
                            bestChart = tempChart;
                            bestDifficultyLabel = tempChart.DifficultyLabel;
                            break;
                        }
                        else if (bestSong == null)
                        {
                            bestSong = tempSong;
                            bestChart = tempChart;
                        }
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }

            // Use the best result found
            if (bestSong != null && bestChart != null)
            {
                song.Title = bestSong.Title;
                song.Artist = bestSong.Artist;
                song.Genre = bestSong.Genre;
                song.Comment = bestSong.Comment;

                // Copy chart properties
                chart.Bpm = bestChart.Bpm;
                chart.DifficultyLabel = bestDifficultyLabel ?? bestChart.DifficultyLabel;
                chart.BGMAdjust = bestChart.BGMAdjust;
                chart.DrumLevel = bestChart.DrumLevel;
                chart.DrumLevelDec = bestChart.DrumLevelDec;
                chart.GuitarLevel = bestChart.GuitarLevel;
                chart.GuitarLevelDec = bestChart.GuitarLevelDec;
                chart.BassLevel = bestChart.BassLevel;
                chart.BassLevelDec = bestChart.BassLevelDec;
                chart.HasDrumChart = bestChart.HasDrumChart;
                chart.HasGuitarChart = bestChart.HasGuitarChart;
                chart.HasBassChart = bestChart.HasBassChart;
                chart.PreviewFile = CanonicalizeChartRelativeMediaPath(filePath, bestChart.PreviewFile);
                chart.PreviewImage = CanonicalizeChartRelativeMediaPath(filePath, bestChart.PreviewImage);
                chart.BackgroundFile = bestChart.BackgroundFile;
                chart.StageFile = bestChart.StageFile;
                // FileFormat is not copied: it is file identity derived from the
                // input path's extension above, never header data — the temporary
                // header chart always carries an empty value (HPA-732).
            }

            // Set fallback title if none was found
            if (string.IsNullOrEmpty(song.Title))
            {
                song.Title = Path.GetFileNameWithoutExtension(filePath);
            }
        }

        /// <summary>
        /// Validates that text is properly decoded and not corrupted
        /// </summary>
        private static bool IsTextProperlyDecoded(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return true; // Empty text is considered valid

            // Check for common encoding corruption indicators
            if (text.Contains("�") || // Unicode replacement character
                text.Contains("??") || // Multiple question marks
                text.Contains("???")) // Multiple question marks
            {
                return false;
            }

            // Check for invalid character sequences that indicate encoding issues
            int consecutiveInvalidChars = 0;
            foreach (char c in text)
            {
                // Check for characters that often appear in encoding corruption
                if (c == '�' || c == '\uFFFD' || // Unicode replacement characters
                    (c >= 0x80 && c <= 0x9F) || // Control characters in ISO-8859-1 range
                    c == '?' && consecutiveInvalidChars > 0) // Multiple question marks
                {
                    consecutiveInvalidChars++;
                    if (consecutiveInvalidChars >= 2)
                        return false;
                }
                else if (char.IsControl(c) && c != '\r' && c != '\n' && c != '\t')
                {
                    // Invalid control characters
                    return false;
                }
                else
                {
                    consecutiveInvalidChars = 0;
                }
            }

            return true;
        }

        /// <summary>
        /// Validates that an authored difficulty label decoded cleanly. Unlike
        /// <see cref="IsTextProperlyDecoded"/> it does not reject '?' runs —
        /// labels may legitimately contain question marks — and treats only
        /// actual decode-corruption markers (U+FFFD replacement characters or
        /// stray control characters) as invalid (HPA-732).
        /// </summary>
        private static bool IsAuthoredLabelDecoded(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return true;

            if (text.Contains('\uFFFD'))
                return false;

            foreach (char c in text)
            {
                if (char.IsControl(c) && c != '\r' && c != '\n' && c != '\t')
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Parses header lines from the DTX file to Song and SongChart entities
        /// </summary>
        private static async Task ParseHeaderLinesToEntitiesAsync(StreamReader reader, DTXMania.Game.Lib.Song.Entities.Song song, SongChart chart)
        {
            string? line;
            const int maxHeaderLines = 200; // Limit header parsing to first 200 lines
            var processedHeaderLines = 0;

            while ((line = await reader.ReadLineAsync()) != null && processedHeaderLines < maxHeaderLines)
            {
                processedHeaderLines++;

                // Skip empty lines and comments
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("//"))
                    continue;

                // Parse header commands before the data-section guard: '#' lines
                // that are not measure data (#MMMCC:) are commands, and their
                // values may legitimately contain '|' (e.g. a custom #DLABEL)
                // (HPA-732).
                if (line.StartsWith('#') && !IsTimelineData(line))
                {
                    ParseHeaderCommandToEntities(line, song, chart);
                    continue;
                }

                // Stop parsing when we reach the data section. Pipe-less
                // measure-data lines (#MMMCC without '|') do NOT terminate the
                // header scan — headers may be interleaved with them and
                // metadata after them must still parse (HPA-732).
                if (line.StartsWith('*') || line.Contains('|') || line.StartsWith('['))
                    break;
            }
        }

        /// <summary>
        /// Parses a single header command line to Song and SongChart entities
        /// </summary>
        private static void ParseHeaderCommandToEntities(string line, DTXMania.Game.Lib.Song.Entities.Song song, SongChart chart)
        {
            var colonIndex = line.IndexOf(':');
            if (colonIndex == -1) return;

            var command = line.Substring(0, colonIndex).Trim().ToUpperInvariant();
            var value = line.Substring(colonIndex + 1).Trim();

            // Remove quotes if present
            if (value.StartsWith('"') && value.EndsWith('"') && value.Length > 1)
            {
                value = value.Substring(1, value.Length - 2);
            }

            switch (command)
            {
                // Song-level metadata (shared across charts)
                case "#TITLE":
                    song.Title = value;
                    break;

                case "#ARTIST":
                    song.Artist = value;
                    break;

                case "#GENRE":
                    song.Genre = value;
                    break;

                case "#COMMENT":
                    song.Comment = value;
                    break;

                // Chart-level metadata (file-specific)
                case "#BPM":
                    if (TryParseDouble(value, out var bpm) &&
                        double.IsFinite(bpm) && bpm > 0)
                        chart.Bpm = bpm;
                    break;

                case "#LEVEL":
                    ParseLevelDataToChart(value, chart);
                    break;

                case "#DLEVEL":
                    if (TryParseInt(value, out var drumLevel))
                    {
                        chart.DrumLevel = drumLevel;
                        chart.HasDrumChart = drumLevel > 0;
                    }
                    break;

                case "#GLEVEL":
                    if (TryParseInt(value, out var guitarLevel))
                    {
                        chart.GuitarLevel = guitarLevel;
                        chart.HasGuitarChart = guitarLevel > 0;
                    }
                    break;

                case "#BLEVEL":
                    if (TryParseInt(value, out var bassLevel))
                    {
                        chart.BassLevel = bassLevel;
                        chart.HasBassChart = bassLevel > 0;
                    }
                    break;

                case "#PREVIEW":
                    chart.PreviewFile = value;
                    break;

                case "#PREIMAGE":
                    chart.PreviewImage = value;
                    break;

                case "#BACKGROUND":
                case "#WALL":
                    chart.BackgroundFile = value;
                    break;

                case "#STAGEFILE":
                    chart.StageFile = value;
                    break;

                // Difficulty labels stored in chart
                case "#DLABEL":
                    chart.DifficultyLabels["DRUMS"] = value;
                    // Quoted values keep inner whitespace after unquoting; trim
                    // before the 50-char cap so `"  BASIC  "` persists "BASIC".
                    // The instrument dictionary keeps the raw unquoted value.
                    var difficultyLabel = value.Trim();
                    chart.DifficultyLabel = SongChartHelper.CapDifficultyLabel(difficultyLabel);
                    break;

                case "#GLABEL":
                    chart.DifficultyLabels["GUITAR"] = value;
                    break;

                case "#BLABEL":
                    chart.DifficultyLabels["BASS"] = value;
                    break;
            }
        }

        /// <summary>
        /// Parses level data in format "DRUMS:85,GUITAR:78,BASS:65" to SongChart
        /// </summary>
        private static void ParseLevelDataToChart(string levelData, SongChart chart)
        {
            if (string.IsNullOrEmpty(levelData)) return;

            var parts = levelData.Split(',');
            foreach (var part in parts)
            {
                var instrumentLevel = part.Split(':');
                if (instrumentLevel.Length == 2)
                {
                    var instrument = instrumentLevel[0].Trim().ToUpperInvariant();
                    if (TryParseInt(instrumentLevel[1].Trim(), out var level))
                    {
                        switch (instrument)
                        {
                            case "DRUMS":
                            case "DRUM":
                                chart.DrumLevel = level;
                                chart.HasDrumChart = level > 0;
                                break;
                            case "GUITAR":
                                chart.GuitarLevel = level;
                                chart.HasGuitarChart = level > 0;
                                break;
                            case "BASS":
                                chart.BassLevel = level;
                                chart.HasBassChart = level > 0;
                                break;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Safely parses an integer value
        /// </summary>
        private static bool TryParseInt(string value, out int result)
        {
            result = 0;
            if (string.IsNullOrEmpty(value)) return false;

            // Handle decimal values by truncating
            if (value.Contains('.'))
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue))
                {
                    result = (int)Math.Round(doubleValue);
                    return true;
                }
            }

            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }

        #endregion
    }
}
