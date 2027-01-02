using System;
using System.Globalization;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>The words a Latest songs row or the left panel shows (DTXCX-85).</summary>
    internal static class LatestSongsText
    {
        public const string OnPc = "ON PC";
        public const string Online = "ONLINE";

        /// <summary>File size in MB, one decimal below 100 and whole from 100 (0.9, 11.2, 120 MB).</summary>
        public static string FormatSize(long bytes)
        {
            double mb = bytes / 1048576.0;
            double rounded = Math.Round(mb, 1, MidpointRounding.AwayFromZero);
            string value = rounded >= 100
                ? rounded.ToString("0", CultureInfo.InvariantCulture)
                : rounded.ToString("0.0", CultureInfo.InvariantCulture);
            return value + " MB";
        }

        /// <summary>Split "11.2 MB" into its number and unit for the record strip's two faces.</summary>
        public static (string Value, string Unit) SplitSize(string formatted)
        {
            int space = formatted.LastIndexOf(' ');
            return space < 0 ? (formatted, "") : (formatted[..space], formatted[(space + 1)..]);
        }

        public static string FormatPublished(DateOnly published) =>
            published.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>"2026-12-20 · Lumen Row", or just the date when the artist is empty.</summary>
        public static string RowSecondLine(DateOnly published, string? artist)
        {
            string date = FormatPublished(published);
            return string.IsNullOrWhiteSpace(artist) ? date : date + " · " + artist;
        }

        /// <summary>"Download 11.2 MB" for the NX comment band.</summary>
        public static string DownloadLine(long bytes) => "Download " + FormatSize(bytes);

        /// <summary>"approvedtx, 2026-12-16", or just the date when the author is empty.</summary>
        public static string AuthorDateLine(string? author, DateOnly published)
        {
            string date = FormatPublished(published);
            return string.IsNullOrWhiteSpace(author) ? date : author + ", " + date;
        }

        public static string StateLabel(bool downloaded) => downloaded ? OnPc : Online;
    }
}
