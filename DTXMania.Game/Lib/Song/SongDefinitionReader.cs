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
                    // would arrive pre-decoded and corrupt the per-line
                    // candidate decoding. Every other read keeps
                    // File.ReadAllLinesAsync's BOM-aware behavior (UTF-16
                    // box.def etc.).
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
        /// Reads a SET.def file for the synchronous chart-inventory and
        /// freshness passes, sharing <see cref="ReadSetDefLinesCoreAsync"/>'s
        /// decode verification with the async enumeration read so both see
        /// identical content — including Shift-JIS filenames that a first-read
        /// UTF-8 decode would corrupt (HPA-732). Synchronous by design: the
        /// only callers run on the synchronous database-load path.
        /// Returns null only when the file cannot be read at all (it does not
        /// exist or an I/O error occurs).
        /// </summary>
        /// <remarks>
        /// Every read goes through the same <see cref="ReadAllLines"/> seam
        /// (HPA-801 Decision E).
        /// </remarks>
        internal SetDefLines? ReadSetDefLines(string setDefPath)
        {
            try
            {
                var setDefLines = ReadSetDefLinesCoreAsync(setDefPath, CancellationToken.None)
                    .GetAwaiter().GetResult();
                // A recovered file re-arms its warning for any later regression.
                lock (_setDefReportGate)
                {
                    _reportedUnreadableSetDefs.Remove(setDefPath);
                }
                return setDefLines;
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
        internal Task<SetDefLines> ReadSetDefLinesAsync(string setDefPath, CancellationToken cancellationToken)
        {
            return ReadSetDefLinesCoreAsync(setDefPath, cancellationToken);
        }

        /// <summary>
        /// The one SET.def decode shared by the synchronous freshness read and
        /// the async enumeration read. Reads the file once through
        /// <see cref="ReadAllLines"/> with <see cref="Encoding.Latin1"/>, which
        /// maps every source byte to exactly one char, then decodes each line
        /// independently: the first strict-decoding candidate (UTF-8, then the
        /// system default, then Shift_JIS) wins and marks the line reliable;
        /// a line no strict candidate accepts falls back to the lenient
        /// Shift_JIS best-fit decode and is marked unreliable. Per-line
        /// isolation keeps one corrupt byte from forcing the whole file
        /// through a single wrong encoding — valid Japanese filenames on
        /// sibling lines still decode — while best-fit still maps noncanonical
        /// CP932 aliases such as 87 90 to their characters (HPA-732).
        /// </summary>
        /// <remarks>
        /// A read that already produced chars above U+00FF (StreamReader BOM
        /// detection decoding UTF-16 or a UTF-8 BOM) is returned as-is — those
        /// lines are the correctly decoded text, matching the previous
        /// first-read contract. UTF-16/UTF-32 byte streams detected by their
        /// BOM skip candidate decoding entirely (their byte patterns can
        /// coincidentally decode under Shift_JIS) and go straight to the
        /// lenient read, whose StreamReader BOM detection decodes them
        /// correctly. I/O failures propagate so each caller keeps its own
        /// handling.
        /// </remarks>
        private async Task<SetDefLines> ReadSetDefLinesCoreAsync(string setDefPath, CancellationToken cancellationToken)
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
                return SetDefLines.AllReliable(byteLines);

            // A UTF-16/UTF-32 byte stream must not reach candidate decoding:
            // its <0x80 byte pairs map to themselves under UTF-8/Shift_JIS, so
            // a wide-char file can decode as single-byte mojibake
            // (NUL-interleaved text). Route BOM-marked files to the lenient
            // UTF-8 read, whose StreamReader BOM detection decodes them
            // correctly — the same result the pre-verification first-read
            // contract produced. A UTF-8 BOM needs no special case: UTF-8 is
            // the first strict candidate and decodes it (the U+FEFF is
            // stripped below).
            if (byteLines.Length > 0 && StartsWithUtf16OrUtf32Bom(byteLines[0]))
            {
                var wideLines = await ReadAllLines(setDefPath, Encoding.UTF8, cancellationToken)
                    .ConfigureAwait(false);
                return SetDefLines.AllReliable(wideLines);
            }

            // Latin1 is a byte-faithful transport: chars U+0000-U+00FF encode
            // back to the exact source bytes, giving each line's raw input to
            // the strict candidates.
            var strictCandidates = BuildStrictSetDefEncodings();
            var lenientFallback = ResolveLenientSetDefFallback();
            var lines = new string[byteLines.Length];
            var reliable = new bool[byteLines.Length];
            for (var i = 0; i < byteLines.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rawLine = Encoding.Latin1.GetBytes(byteLines[i]);
                string? decoded = null;
                foreach (var candidate in strictCandidates)
                {
                    try
                    {
                        decoded = candidate.GetString(rawLine);
                        break;
                    }
                    catch (Exception ex) when (ex is DecoderFallbackException or EncoderFallbackException)
                    {
                        // Wrong encoding for this line; try the next candidate.
                    }
                }

                if (decoded != null)
                {
                    lines[i] = decoded;
                    reliable[i] = true;
                }
                else
                {
                    // No strict candidate accepted the line: keep the
                    // best-effort decode (Shift_JIS best-fit still maps
                    // noncanonical CP932 aliases) but mark it unreliable so
                    // callers never treat its values as verified text.
                    lines[i] = lenientFallback.GetString(rawLine);
                    reliable[i] = false;
                }
            }

            // StreamReader consumes a leading UTF-8 BOM; mirror that so the
            // returned lines match the previous read contract.
            if (lines.Length > 0 && lines[0].StartsWith('\uFEFF'))
                lines[0] = lines[0].Substring(1);

            return new SetDefLines(lines, reliable);
        }

        /// <summary>
        /// Strict-decoding candidates for SET.def lines, deduplicated by code
        /// page: UTF-8 first (well-formed UTF-8 never throws), then the system
        /// default, then Shift_JIS — the legacy encoding, whose strict table
        /// accepts every canonical CP932 sequence while rejecting invalid
        /// bytes. Shift_JIS needs a registered code-page provider on some
        /// runtimes and is skipped when unavailable.
        /// </summary>
        private static List<Encoding> BuildStrictSetDefEncodings()
        {
            var encodings = new List<Encoding>
            {
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            };
            try
            {
                encodings.Add(Encoding.GetEncoding(
                    Encoding.Default.CodePage,
                    EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback));
            }
            catch (ArgumentException)
            {
            }

            try
            {
                encodings.Add(Encoding.GetEncoding(
                    "Shift_JIS",
                    EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback));
            }
            catch (ArgumentException)
            {
            }

            var seenCodePages = new HashSet<int>();
            encodings.RemoveAll(candidate => !seenCodePages.Add(candidate.CodePage));
            return encodings;
        }

        /// <summary>
        /// The lenient decode applied to lines no strict candidate accepts.
        /// Prefers Shift_JIS's default best-fit fallback — the only decode
        /// that maps noncanonical CP932 aliases such as 87 90 to ≒ — and falls
        /// back to UTF-8 when the code page is unavailable. Output of this
        /// decode is best-effort text: callers must treat the line as
        /// unreliable (see <see cref="SetDefLines"/>).
        /// </summary>
        private static Encoding ResolveLenientSetDefFallback()
        {
            try
            {
                return Encoding.GetEncoding("Shift_JIS");
            }
            catch (ArgumentException)
            {
                return Encoding.UTF8;
            }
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

                if (!TryParseSetDefCommand(line, out var command, out var value))
                    continue;

                if (command == "TITLE")
                {
                    songTitle = value;
                }
                else if (TryParseSetDefLevel(command, out int level))
                {
                    if (!difficulties.ContainsKey(level))
                        difficulties[level] = ("", "");

                    if (command.EndsWith("LABEL"))
                        difficulties[level] = (value, difficulties[level].file);
                    else
                        difficulties[level] = (difficulties[level].label, value);
                }
            }

            return (songTitle, difficulties);
        }

        /// <summary>
        /// Extracts the uppercase command token (without '#') and trimmed value
        /// from one SET.def line, applying <see cref="NormalizeSetDefLine"/>'s
        /// corrupted/spaced-command repair. Returns false for blank lines,
        /// comments and lines carrying no command. Shared by
        /// <see cref="ParseSetDefContent"/> and the scan's unreliable-line
        /// check so both classify commands identically.
        /// </summary>
        internal bool TryParseSetDefCommand(string line, out string command, out string value)
        {
            command = "";
            value = "";

            var trimmedLine = line.Trim();
            if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith("//"))
                return false;

            // Parse SET.def commands with robust parsing for corrupted/spaced text
            if (!(trimmedLine.StartsWith("#") || trimmedLine.Contains("#")))
                return false;

            var normalizedLine = NormalizeSetDefLine(trimmedLine);
            if (string.IsNullOrEmpty(normalizedLine))
                return false;

            var parts = normalizedLine.Split(new char[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].Length < 2 || parts[0][0] != '#')
                return false;

            command = parts[0].Substring(1).ToUpperInvariant();
            value = parts[1].Trim();
            return true;
        }

        /// <summary>
        /// Parses the difficulty-slot number out of an L-command token
        /// (L1LABEL -&gt; 1, L3FILE -&gt; 3). Guards the slice length: a
        /// malformed command such as "#LABEL" (length 5, LABEL suffix 6)
        /// would otherwise pass a negative length to Substring and crash
        /// enumeration with ArgumentOutOfRangeException.
        /// </summary>
        internal static bool TryParseSetDefLevel(string command, out int level)
        {
            level = 0;
            if (!command.StartsWith("L", StringComparison.Ordinal) ||
                !(command.EndsWith("LABEL", StringComparison.Ordinal) ||
                  command.EndsWith("FILE", StringComparison.Ordinal)))
            {
                return false;
            }

            var suffixLength = command.EndsWith("LABEL", StringComparison.Ordinal) ? 6 : 5;
            var levelTokenLength = command.Length - suffixLength;
            return levelTokenLength > 0 &&
                int.TryParse(command.Substring(1, levelTokenLength), out level);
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
    /// Decoded SET.def content: the lines plus, for each line, whether it was
    /// decoded by a strict encoding candidate (<see cref="Reliable"/> true) or
    /// fell back to the lenient best-fit decode (<see cref="Reliable"/> false).
    /// Unreliable lines carry best-effort text — correct for well-formed
    /// content including noncanonical CP932 aliases, but possibly mojibake
    /// where the source bytes were genuinely corrupt — so callers must not
    /// persist their values as verified (HPA-732).
    /// </summary>
    internal sealed record SetDefLines(string[] Lines, bool[] Reliable)
    {
        /// <summary>Wraps already-decoded lines (BOM-aware reads) as fully reliable.</summary>
        public static SetDefLines AllReliable(string[] lines) =>
            new(lines, Enumerable.Repeat(true, lines.Length).ToArray());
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
