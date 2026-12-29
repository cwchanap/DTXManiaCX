using System.Globalization;
using System.IO;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.Startup
{
    /// <summary>Where the song step takes its songs from.</summary>
    internal enum StartupSongSource
    {
        /// <summary>The worker has not said yet.</summary>
        Undecided,
        Scan,
        SavedLibrary
    }

    /// <summary>What the reports of a song scan have said so far.</summary>
    internal readonly record struct StartupScanProgress(
        string? Operation = null, string? Folder = null, string? File = null, int? Charts = null)
    {
        /// <summary>
        /// This progress after one more report. Only a report that names a file counts charts:
        /// those of the storing part name an operation and carry other totals.
        /// </summary>
        public StartupScanProgress After(EnumerationProgress report)
        {
            if (string.IsNullOrEmpty(report.CurrentFile))
                return new StartupScanProgress(report.CurrentOperation, Charts: Charts);

            return new StartupScanProgress(
                Folder: Path.GetFileName(Path.TrimEndingDirectorySeparator(report.CurrentDirectory)),
                File: Path.GetFileName(report.CurrentFile),
                Charts: report.DiscoveredSongs);
        }
    }

    /// <summary>Plain data for the CX Neon startup screen (DTXCX-88).</summary>
    internal sealed record NeonStartupContent
    {
        public const int StepCount = 10;

        public string Status { get; init; } = string.Empty;

        /// <summary>The current step, 1 to <see cref="StepCount"/>.</summary>
        public int Step { get; init; }

        /// <summary>The folder of <see cref="File"/>; empty outside a scan.</summary>
        public string Folder { get; init; } = string.Empty;

        /// <summary>The file being read; empty outside a scan.</summary>
        public string File { get; init; } = string.Empty;

        /// <summary>The number of charts found so far; empty outside a scan.</summary>
        public string Charts { get; init; } = string.Empty;

        /// <summary>The bar follows the real step, never the clock.</summary>
        public float BarFraction => Step / (float)StepCount;

        public string StepText => Step.ToString("00", CultureInfo.InvariantCulture);

        public static NeonStartupContent Create(
            StartupPhase phase, StartupSongSource source, StartupScanProgress scan)
        {
            var content = new NeonStartupContent { Status = StatusText(phase, source, scan), Step = (int)phase + 1 };
            if (phase != StartupPhase.EnumerateSongs || source != StartupSongSource.Scan)
                return content;

            return content with
            {
                Folder = NeonText.SingleLine(scan.Folder) ?? string.Empty,
                File = NeonText.SingleLine(scan.File) ?? string.Empty,
                Charts = scan.Charts is { } charts
                    ? string.Create(CultureInfo.InvariantCulture, $"{charts:N0} {(charts == 1 ? "chart" : "charts")}")
                    : string.Empty
            };
        }

        private static string StatusText(
            StartupPhase phase, StartupSongSource source, StartupScanProgress scan) => phase switch
            {
                StartupPhase.SystemSounds => "Loading sounds",
                StartupPhase.ConfigValidation => "Checking settings",
                StartupPhase.SongListDB => "Opening library",
                StartupPhase.SongsDB => "Loading songs",
                StartupPhase.LoadScoreCache => "Loading scores",
                StartupPhase.LoadScoreFiles => "Checking files",
                StartupPhase.EnumerateSongs => source switch
                {
                    StartupSongSource.Scan when !string.IsNullOrEmpty(scan.Operation) => scan.Operation,
                    StartupSongSource.Scan => "Scanning songs",
                    StartupSongSource.SavedLibrary => "Loading saved songs",
                    _ => "Checking songs"
                },
                StartupPhase.BuildSongLists => "Building playlists",
                StartupPhase.SaveSongsDB => "Saving library",
                _ => "Ready"
            };
    }
}
