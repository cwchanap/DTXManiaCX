using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Owns SET.def and box.def line reading, encoding fallback, normalization,
    /// parsing and metadata (HPA-801 Decision C). Holds no publication state and
    /// no DbContext: <see cref="SongLibrary"/> constructs exactly one reader and
    /// shares it with every cold-scan and warm-rebuild consumer, so one
    /// <see cref="ReadAllLines"/> seam and one set of fallback rules govern both
    /// paths.
    /// </summary>
    public sealed class SongDefinitionReader
    {
        public SongDefinitionReader(
            ILogger? logger = null,
            Func<string, Encoding, CancellationToken, Task<string[]>>? readAllLines = null)
        {
            _logger = logger ?? NullLogger.Instance;
            ReadAllLines = readAllLines
                ?? ((path, encoding, token) =>
                    // Latin1 reads are the SET.def byte transport and must not
                    // trigger StreamReader BOM detection, or a UTF-16 file
                    // would arrive pre-decoded and corrupt the round-trip
                    // check. Every other read keeps File.ReadAllLinesAsync's
                    // BOM-aware behavior (UTF-16 box.def etc.).
                    encoding.CodePage == Encoding.Latin1.CodePage
                        ? ReadAllLinesWithoutBomDetectionAsync(path, encoding, token)
                        : File.ReadAllLinesAsync(path, encoding, token));
        }

        private readonly ILogger _logger;

        /// <summary>
        /// <see cref="File.ReadAllLinesAsync"/> equivalent minus BOM detection:
        /// decodes the whole file with <paramref name="encoding"/> and splits on
        /// the same \r\n / \r / \n line terminators StreamReader.ReadLine uses.
        /// Used for the Latin1 byte-transport read so the raw source bytes —
        /// not a BOM-sniffed decode — reach the candidate verification.
        /// </summary>
        private static async Task<string[]> ReadAllLinesWithoutBomDetectionAsync(
            string path, Encoding encoding, CancellationToken cancellationToken)
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken)
                .ConfigureAwait(false);
            var text = encoding.GetString(bytes);
            var lines = new List<string>();
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '\r' || c == '\n')
                {
                    lines.Add(text.Substring(start, i - start));
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    start = i + 1;
                }
            }
            if (start < text.Length)
                lines.Add(text.Substring(start));
            return lines.ToArray();
        }

        /// <summary>
        /// The one definition file-read seam (HPA-801 Decision E, migrated from
        /// SongLibrary.ReadAllLinesCoreAsync). The production default reads with
        /// <see cref="File.ReadAllLinesAsync"/>; tests inject read failures and
        /// cancellations here. Both the enumeration (scan) read and the
        /// synchronous database-load fallback chain go through this delegate.
        /// </summary>
        /// <remarks>
        /// SET.def reads request <see cref="Encoding.Latin1"/> so every source
        /// byte maps to exactly one char and the reader can verify candidate
        /// decodes in memory (see <see cref="ReadSetDefLinesCoreAsync"/>).
        /// Injected delegates must honor the requested encoding; text already
        /// decoded above U+00FF (e.g. a BOM-marked stream) is returned as-is.
        /// </remarks>
        internal Func<string, Encoding, CancellationToken, Task<string[]>> ReadAllLines { get; }

        // Unreadable SET.def paths already reported; keeps the warning to one per file.
        private readonly object _setDefReportGate = new();
        private readonly HashSet<string> _reportedUnreadableSetDefs = new(StringComparer.Ordinal);

        // Compiled regex patterns for SET.def normalization (performance optimization)
        private static readonly Regex NullBytePattern = new Regex(@"\u0000", RegexOptions.Compiled);
        private static readonly Regex BomPattern = new Regex(@"[\uFEFF\u200B]+", RegexOptions.Compiled);
        private static readonly Regex HashSpacePattern = new Regex(@"#\s+([A-Z]+)\s+(.*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex SpacedCommandPattern = new Regex(@"#\s*([A-Z\s]+?)\s+(.*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ExcessiveSpacesPattern = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>
        /// Normalizes a SET.def line to handle corrupted/spaced formatting and UTF-16 encoding issues
        /// Optimized version using compiled regex patterns and StringBuilder for better performance
        /// </summary>
        internal string NormalizeSetDefLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return "";

            try
            {
                // Step 1: Remove BOMs and null bytes using compiled regex (faster than multiple Replace calls)
                string processedLine = BomPattern.Replace(line, "");
                processedLine = NullBytePattern.Replace(processedLine, "");
                processedLine = processedLine.Trim();

                // Quick check: if it's already a proper command line, return it.
                // A space right after '#' means the command itself is spaced out
                // ("# L 5 F I L E x.dtx"), which is NOT intact and must go
                // through reconstruction below.
                if (processedLine.StartsWith("#") && !processedLine.Contains("  ") &&
                    processedLine.Length > 1 && !char.IsWhiteSpace(processedLine[1]))
                {
                    return processedLine;
                }

                // Step 2: Handle spaced-out commands using compiled regex
                if (processedLine.Contains("#"))
                {
                    // Spaced command: '#' separated from the command letters
                    // ("# TITLE x", "# L 5 F I L E x.dtx") or a one-letter token
                    // with a spaced continuation ("#T I T L E x"). The
                    // single-token regexes below can only capture one fragment
                    // ("L"), so rebuild the command token-by-token.
                    var firstSpace = processedLine.IndexOf(' ');
                    if (processedLine.StartsWith("#") &&
                        processedLine.Length > 1 &&
                        (char.IsWhiteSpace(processedLine[1]) || firstSpace == 2))
                    {
                        return ReconstructCorruptedLine(processedLine);
                    }

                    // Try simple spaced pattern first: "# TITLE My Song" -> "#TITLE My Song"
                    var simpleMatch = HashSpacePattern.Match(processedLine);
                    if (simpleMatch.Success)
                    {
                        var command = simpleMatch.Groups[1].Value.Replace(" ", "");
                        var value = simpleMatch.Groups[2].Value;
                        return $"#{command} {value}";
                    }

                    // Handle complex spaced patterns: "# T I T L E My Song" 
                    var complexMatch = SpacedCommandPattern.Match(processedLine);
                    if (complexMatch.Success)
                    {
                        var spacedCommand = complexMatch.Groups[1].Value;
                        var value = complexMatch.Groups[2].Value;

                        // Remove spaces from command part using compiled regex
                        var command = ExcessiveSpacesPattern.Replace(spacedCommand, "");

                        // Handle special patterns efficiently
                        var upperCommand = command.ToUpperInvariant();
                        if (IsKnownCommand(upperCommand))
                        {
                            return $"#{upperCommand} {value}";
                        }

                        // Handle L#LABEL and L#FILE patterns
                        if (upperCommand.Length > 1 && char.IsDigit(upperCommand[1]) &&
                            (upperCommand.EndsWith("LABEL") || upperCommand.EndsWith("FILE")))
                        {
                            return $"#{upperCommand} {value}";
                        }

                        return $"#{command} {value}";
                    }

                    // Fallback: try to reconstruct manually for very corrupted lines
                    return ReconstructCorruptedLine(processedLine);
                }

                return processedLine;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error normalizing SET.def line '{Line}'", line);
                return "";
            }
        }

        /// <summary>
        /// Fast lookup for known SET.def commands to avoid string processing
        /// </summary>
        private static bool IsKnownCommand(string command)
        {
            // Use switch expression for optimal performance (faster than HashSet for small sets)
            return command switch
            {
                "TITLE" or "L1LABEL" or "L2LABEL" or "L3LABEL" or "L4LABEL" or "L5LABEL" or
                "L1FILE" or "L2FILE" or "L3FILE" or "L4FILE" or "L5FILE" => true,
                _ => false
            };
        }

        /// <summary>
        /// Fallback method for heavily corrupted lines using StringBuilder
        /// </summary>
        internal string ReconstructCorruptedLine(string line)
        {
            var hashIndex = line.IndexOf('#');
            if (hashIndex < 0) return line;

            var afterHash = line.Substring(hashIndex + 1).Trim();
            if (string.IsNullOrEmpty(afterHash)) return line;

            var parts = afterHash.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length < 2) return line;

            // Build command efficiently
            var commandBuilder = new StringBuilder(parts.Length * 2);
            var valueBuilder = new StringBuilder(afterHash.Length);
            var commandComplete = false;

            foreach (var part in parts)
            {
                if (!commandComplete)
                {
                    commandBuilder.Append(part);
                    var accumulated = commandBuilder.ToString().ToUpperInvariant();

                    // Check if we've completed a known command
                    if (IsKnownCommand(accumulated) ||
                        (accumulated.Length > 2 && accumulated.EndsWith("LABEL")) ||
                        (accumulated.Length > 2 && accumulated.EndsWith("FILE")))
                    {
                        commandComplete = true;
                        continue;
                    }
                }
                else
                {
                    if (valueBuilder.Length > 0) valueBuilder.Append(' ');
                    valueBuilder.Append(part);
                }
            }

            if (commandComplete && valueBuilder.Length > 0)
            {
                return $"#{commandBuilder} {valueBuilder}";
            }

            // Final fallback
            return $"#{parts[0]} {string.Join(" ", parts.Skip(1))}";
        }

        /// <summary>
        /// Builds the list of encodings used to read SET.def files. Shared by
        /// <see cref="ReadSetDefLines"/> (synchronous database-load path) and the
        /// async enumeration read (via <see cref="ReadSetDefLinesCoreAsync"/>) so
        /// the two never drift.
        /// </summary>
        /// <remarks>
        /// Candidates are tried in order by <see cref="ReadSetDefLinesCoreAsync"/>,
        /// which accepts one only when its decode re-encodes to the exact source
        /// bytes — so UTF-8's U+FFFD replacement fallback and Shift_JIS's best-fit
        /// '?' substitutions are both rejected as wrong-encoding evidence instead
        /// of persisting mojibake that could override a chart's own #DLABEL
        /// (HPA-732). Shift_JIS is added defensively because it needs a registered
        /// code-page provider on some runtimes. When no candidate round-trips,
        /// the reader falls back to a single lenient UTF-8 read whose artifacts
        /// <see cref="NormalizeSetDefLine"/> repairs — including the StreamReader
        /// BOM detection that still decodes UTF-16 SET.def files.
        /// </remarks>
        private static List<Encoding> BuildSetDefEncodings()
        {
            var encodings = new List<Encoding> { Encoding.UTF8, Encoding.Default };
            try
            {
                encodings.Add(Encoding.GetEncoding("Shift_JIS"));
            }
            catch (ArgumentException)
            {
            }
            return encodings;
        }

        /// <summary>
        /// Reads a SET.def file for the synchronous chart-inventory and
        /// freshness passes, sharing <see cref="ReadSetDefLinesCoreAsync"/>'s
        /// decode verification with the async enumeration read so both see
        /// identical content — including Shift-JIS filenames that a first-read
        /// UTF-8 decode would corrupt (HPA-732). Synchronous by design: the
        /// only callers run on the synchronous database-load path.
        /// Returns null only when the file cannot be read at all (it does not
        /// exist or an I/O error occurs); bytes no candidate decodes cleanly
        /// fall back to the lenient UTF-8 artifacts
        /// <see cref="NormalizeSetDefLine"/> repairs.
        /// </summary>
        /// <remarks>
        /// Every read goes through the same <see cref="ReadAllLines"/> seam
        /// (HPA-801 Decision E).
        /// </remarks>
        internal string[]? ReadSetDefLines(string setDefPath)
        {
            try
            {
                var lines = ReadSetDefLinesCoreAsync(setDefPath, CancellationToken.None)
                    .GetAwaiter().GetResult();
                // A recovered file re-arms its warning for any later regression.
                lock (_setDefReportGate)
                {
                    _reportedUnreadableSetDefs.Remove(setDefPath);
                }
                return lines;
            }
            // Only realistic failures here are I/O (the path is pre-validated
            // and candidate decoding happens in memory, so encoding mismatches
            // never throw). Let genuinely unexpected exceptions (OOM, contract
            // changes) propagate instead of being masked.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // One record per unreadable SET.def file (not per call: the DB
                // hierarchy build and the freshness inventory both read it).
                bool firstReport;
                lock (_setDefReportGate)
                {
                    firstReport = _reportedUnreadableSetDefs.Add(setDefPath);
                }

                if (firstReport)
                {
                    _logger.LogWarning(ex, "Failed to read SET.def: {Path}", setDefPath);
                }
                return null;
            }
        }

        /// <summary>
        /// Async twin of <see cref="ReadSetDefLines"/> for the enumeration path.
        /// Shares <see cref="ReadSetDefLinesCoreAsync"/> so scan and freshness
        /// inventory decode identically (HPA-732). I/O failures propagate so
        /// callers keep their existing error handling.
        /// </summary>
        internal Task<string[]> ReadSetDefLinesAsync(string setDefPath, CancellationToken cancellationToken)
        {
            return ReadSetDefLinesCoreAsync(setDefPath, cancellationToken);
        }

        /// <summary>
        /// The one SET.def decode shared by the synchronous freshness read and
        /// the async enumeration read. Reads the file once through
        /// <see cref="ReadAllLines"/> with <see cref="Encoding.Latin1"/>, which
        /// maps every source byte to exactly one char, then lets each
        /// <see cref="BuildSetDefEncodings"/> candidate decode those bytes in
        /// memory. A candidate is accepted only when re-encoding its decode
        /// reproduces the input bytes exactly: U+FFFD replacements and
        /// best-fit '?' substitutions never round-trip, so a wrong encoding is
        /// rejected instead of persisting mojibake that could override a
        /// chart's own #DLABEL — while a legitimate '?' label round-trips and
        /// is kept (HPA-732).
        /// </summary>
        /// <remarks>
        /// A read that already produced chars above U+00FF (StreamReader BOM
        /// detection decoding UTF-16 or a UTF-8 BOM) is returned as-is — those
        /// lines are the correctly decoded text, matching the previous
        /// first-read contract. UTF-16/UTF-32 byte streams detected by their
        /// BOM skip candidate verification entirely (their byte patterns can
        /// coincidentally round-trip under Shift_JIS) and go straight to the
        /// lenient read. When no candidate round-trips the raw bytes, a single
        /// lenient UTF-8 <see cref="ReadAllLines"/> read is returned — the same
        /// artifact set <see cref="NormalizeSetDefLine"/> repairs today. I/O
        /// failures propagate so each caller keeps its own handling.
        /// </remarks>
        private async Task<string[]> ReadSetDefLinesCoreAsync(string setDefPath, CancellationToken cancellationToken)
        {
            var byteLines = await ReadAllLines(setDefPath, Encoding.Latin1, cancellationToken)
                .ConfigureAwait(false);

            // StreamReader's BOM detection overrides the requested Latin1 read
            // for BOM-marked files (UTF-16, UTF-8 BOM), decoding them to real
            // Unicode — chars above U+00FF that Latin1.GetBytes would corrupt
            // to '?'. Those lines are already the correctly decoded text, the
            // same result the previous first-read contract produced, so return
            // them directly.
            if (byteLines.Any(static line => line.Any(static c => c > 0xFF)))
                return byteLines;

            // A UTF-16/UTF-32 byte stream must not reach candidate
            // verification: its <0x80 byte pairs map to themselves under
            // UTF-8/Shift_JIS and CP932 even round-trips the BOM bytes through
            // PUA mappings, so a wide-char file can "verify" as single-byte
            // mojibake (NUL-interleaved text). Route BOM-marked files to the
            // lenient UTF-8 read, whose StreamReader BOM detection decodes
            // them correctly — the same result the pre-verification first-read
            // contract produced. A UTF-8 BOM needs no special case: UTF-8 is
            // the first candidate and round-trips it (the U+FEFF is stripped
            // below).
            if (byteLines.Length > 0 && StartsWithUtf16OrUtf32Bom(byteLines[0]))
            {
                return await ReadAllLines(setDefPath, Encoding.UTF8, cancellationToken)
                    .ConfigureAwait(false);
            }

            // Latin1 is a byte-faithful transport: chars U+0000-U+00FF encode
            // back to the exact source bytes, giving each candidate the raw
            // input to prove itself against.
            var rawLines = new byte[byteLines.Length][];
            for (var i = 0; i < byteLines.Length; i++)
            {
                rawLines[i] = Encoding.Latin1.GetBytes(byteLines[i]);
            }

            var seenCodePages = new HashSet<int>();
            foreach (var candidate in BuildSetDefEncodings())
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Encoding.Default duplicates UTF-8 on modern runtimes; skip
                // the redundant second decode.
                if (!seenCodePages.Add(candidate.CodePage))
                    continue;

                if (TryDecodeSetDefLines(rawLines, candidate, out var decoded))
                {
                    // StreamReader consumes a leading UTF-8 BOM; mirror that so
                    // the returned lines match the previous read contract.
                    if (decoded.Length > 0 && decoded[0].StartsWith('\uFEFF'))
                        decoded[0] = decoded[0].Substring(1);
                    return decoded;
                }
            }

            // No candidate reproduced the bytes: the file is not cleanly
            // decodable by any known encoding. Deliberately fall back to the
            // lenient UTF-8 read — the same artifacts NormalizeSetDefLine
            // repairs today.
            return await ReadAllLines(setDefPath, Encoding.UTF8, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Detects a UTF-16/UTF-32 byte-order mark at the start of a
        /// Latin1-transported line, where each char U+0000-U+00FF is one raw
        /// source byte: FF FE (UTF-16LE, also the UTF-32LE prefix), FE FF
        /// (UTF-16BE), or 00 00 FE FF (UTF-32BE).
        /// </summary>
        private static bool StartsWithUtf16OrUtf32Bom(string firstLine)
        {
            return firstLine.StartsWith("\u00FF\u00FE", StringComparison.Ordinal)
                || firstLine.StartsWith("\u00FE\u00FF", StringComparison.Ordinal)
                || firstLine.StartsWith("\u0000\u0000\u00FE\u00FF", StringComparison.Ordinal);
        }

        /// <summary>
        /// Decodes raw SET.def lines with one candidate encoding and accepts the
        /// result only when re-encoding reproduces the input bytes exactly.
        /// Best-fit substitutions (U+FFFD, '?', mapped characters) encode back
        /// to different bytes and fail the round-trip, so a wrong encoding is
        /// rejected instead of persisting mojibake (HPA-732).
        /// </summary>
        private static bool TryDecodeSetDefLines(
            byte[][] rawLines,
            Encoding candidate,
            out string[] decodedLines)
        {
            decodedLines = Array.Empty<string>();
            var decoded = new string[rawLines.Length];
            for (var i = 0; i < rawLines.Length; i++)
            {
                string line;
                byte[] roundTrip;
                try
                {
                    line = candidate.GetString(rawLines[i]);
                    roundTrip = candidate.GetBytes(line);
                }
                catch (Exception ex) when (ex is DecoderFallbackException or EncoderFallbackException)
                {
                    return false;
                }

                if (!roundTrip.AsSpan().SequenceEqual(rawLines[i]))
                    return false;

                decoded[i] = line;
            }

            decodedLines = decoded;
            return true;
        }

        /// <summary>
        /// Parses the #TITLE and #Ln(LABEL|FILE) commands out of SET.def lines into the
        /// title plus a per-difficulty (label, file) map keyed by the L-slot number. Shared by
        /// the scan's chart inventory and freshness pass so both see the same authored
        /// difficulty names.
        /// </summary>
        internal (string title, Dictionary<int, (string label, string file)> difficulties) ParseSetDefContent(
            string[] lines, CancellationToken cancellationToken)
        {
            string songTitle = "";
            var difficulties = new Dictionary<int, (string label, string file)>();

            foreach (var line in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var trimmedLine = line.Trim();
                if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith("//"))
                    continue;

                // Parse SET.def commands with robust parsing for corrupted/spaced text
                if (trimmedLine.StartsWith("#") || trimmedLine.Contains("#"))
                {
                    // Handle both normal and spaced-out command formats
                    string normalizedLine = NormalizeSetDefLine(trimmedLine);

                    if (string.IsNullOrEmpty(normalizedLine)) continue;

                    var parts = normalizedLine.Split(new char[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                    {
                        var command = parts[0].Substring(1).ToUpperInvariant(); // Remove # and convert to uppercase
                        var value = parts[1].Trim();

                        if (command == "TITLE")
                        {
                            songTitle = value;
                        }
                        else if (command.StartsWith("L") &&
                                 (command.EndsWith("LABEL") || command.EndsWith("FILE")))
                        {
                            // Extract level number (L1LABEL -> 1, L1FILE -> 1).
                            // Guard the slice length: a malformed command such as "#LABEL"
                            // (length 5, LABEL suffix 6) would otherwise pass a negative length to
                            // Substring and crash enumeration with ArgumentOutOfRangeException.
                            int suffixLength = command.EndsWith("LABEL") ? 6 : 5;
                            int levelTokenLength = command.Length - suffixLength;
                            if (levelTokenLength > 0 &&
                                int.TryParse(command.Substring(1, levelTokenLength), out int level))
                            {
                                if (!difficulties.ContainsKey(level))
                                    difficulties[level] = ("", "");

                                if (command.EndsWith("LABEL"))
                                    difficulties[level] = (value, difficulties[level].file);
                                else
                                    difficulties[level] = (difficulties[level].label, value);
                            }
                        }
                    }
                }
            }

            return (songTitle, difficulties);
        }

        internal async Task<BoxDefinition?> ParseBoxDefinitionAsync(string boxDefPath, CancellationToken cancellationToken)
        {
            try
            {
                var lines = await ReadAllLines(boxDefPath, Encoding.UTF8, cancellationToken);
                var boxDef = new BoxDefinition();

                foreach (var trimmedLine in lines.Select(line => line.Trim()))
                {
                    if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith("//"))
                        continue;

                    var parts = trimmedLine.Split(':', 2);
                    if (parts.Length == 2)
                    {
                        var command = parts[0].Trim().ToUpperInvariant();
                        var value = parts[1].Trim();

                        switch (command)
                        {
                            case "#TITLE":
                                boxDef.Title = value;
                                break;
                            case "#GENRE":
                                boxDef.Genre = value;
                                break;
                            case "#SKINPATH":
                                boxDef.SkinPath = value;
                                break;
                            case "#BGCOLOR":
                                if (TryParseColor(value, out var bgColor))
                                    boxDef.BackgroundColor = bgColor;
                                break;
                            case "#TEXTCOLOR":
                                if (TryParseColor(value, out var textColor))
                                    boxDef.TextColor = textColor;
                                break;
                        }
                    }
                }

                return boxDef;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error parsing box.def {BoxDefPath}", boxDefPath);
                return null;
            }
        }

        internal bool TryParseColor(string? colorValue, out System.Drawing.Color color)
        {
            color = System.Drawing.Color.White;

            try
            {
                if (colorValue != null && colorValue.StartsWith("#"))
                {
                    // Hex color format
                    var hex = colorValue.Substring(1);
                    if (hex.Length == 6)
                    {
                        var r = Convert.ToByte(hex.Substring(0, 2), 16);
                        var g = Convert.ToByte(hex.Substring(2, 2), 16);
                        var b = Convert.ToByte(hex.Substring(4, 2), 16);
                        color = System.Drawing.Color.FromArgb(r, g, b);
                        return true;
                    }
                }
                else if (colorValue != null)
                {
                    // Named color
                    color = System.Drawing.Color.FromName(colorValue);
                    return color.IsKnownColor;
                }
            }
            catch
            {
                // Ignore parsing errors
            }

            return false;
        }
    }

    /// <summary>
    /// Box definition metadata from box.def files
    /// </summary>
    public class BoxDefinition
    {
        public string Title { get; set; } = "";
        public string Genre { get; set; } = "";
        public string SkinPath { get; set; } = "";
        public System.Drawing.Color BackgroundColor { get; set; } = System.Drawing.Color.Black;
        public System.Drawing.Color TextColor { get; set; } = System.Drawing.Color.White;
    }
}
