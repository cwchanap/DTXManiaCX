using System;
using System.Globalization;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.Utilities;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// The delete prompt's texts (DTXCX-96 spec section 5), pure: no screen and no
    /// stage. Line 1 joins the song's title and artist; it takes the prompt's own
    /// face when that face can draw the whole line and the CJK serif otherwise
    /// (<see cref="DisplayText.SelectFont"/>, as the loading screen does), and when
    /// the line overflows the artist keeps at least half the box and whatever room
    /// the title does not need, so the artist always shows.
    /// <see cref="ConfirmPrompt.Draw"/> picks the same face per line, so
    /// measuring and drawing stay on one face.
    /// </summary>
    internal static class SongDeletePrompt
    {
        public const string Title = "DELETE THIS SONG?";
        public const string ConfirmLabel = "DELETE";
        public const string NameSeparator = "  /  ";
        public const string CutMark = "...";
        public const string UndoLine = "This can't be undone.";

        // The error box (spec section 5, Error): the same box and one OK button. Cases
        // whose list still matches the disk say what it shows; the refresh failure after
        // deletion does not, because the old list is still on screen.
        public const string ErrorTitle = "COULD NOT DELETE THE SONG";
        public const string RefreshErrorTitle = "COULD NOT REFRESH THE LIST";
        public const string ErrorButtonLabel = "OK";
        public const string ListShowsWhatIsLeft = "The list shows what is left.";
        public const string FilesChangedText = "The song's files changed and nothing was deleted.\n" + ListShowsWhatIsLeft;
        public const string RescanRequiredText = "This song no longer matches the scanned files.\nRestart the game to rescan before deleting it.";
        public const string ListNotRefreshedText = "The song was deleted, but the list could not be refreshed.";

        /// <summary>The body for a delete whose list could not be refreshed while
        /// whether the song's files went is not known (a delete that failed, files
        /// that changed, or a refresh that threw): it claims no removal.</summary>
        public const string RefreshFailedText = "The delete did not finish; the list could not be refreshed.";

        /// <summary>The body for a delete that failed: the name of the file that could
        /// not be deleted (spec section 5), not its path.</summary>
        public static string FileErrorText(string failedPath) =>
            $"{Path.GetFileName(failedPath)}\n{ListShowsWhatIsLeft}";

        private const long BytesPerMb = 1024 * 1024;

        /// <summary>
        /// The message's three body lines, in order: the name line, the line about what
        /// goes (by the plan's reason), and the line that it cannot be undone.
        /// </summary>
        public static string Message(
            string songTitle,
            string songArtist,
            SongDeletionPlan plan,
            IFont? bodyFont,
            IFont? serifFont)
        {
            ArgumentNullException.ThrowIfNull(plan);
            return string.Join(
                '\n',
                NameLine(songTitle, songArtist, ConfirmPrompt.TextWidth, bodyFont, serifFont),
                DetailLine(plan),
                UndoLine);
        }

        /// <summary>
        /// The face for the name line: the prompt's own when it covers the whole
        /// joined line, else the serif. Null faces answer the preferred one; the
        /// draw site still skips text while no font was acquired.
        /// </summary>
        public static IFont? NameLineFont(string songTitle, string songArtist, IFont? preferred, IFont? serif) =>
            DisplayText.SelectFont($"{songTitle}{NameSeparator}{songArtist}", preferred, serif);

        /// <summary>
        /// Line 1: "title  /  artist", cut to <paramref name="maxWidth"/> so it fits:
        /// when the joined line overflows, the artist is cut with the game's "..." mark
        /// to the room beside the title, guaranteed at least half the box beside the
        /// separator, and the title takes the rest of the row, so a short artist never
        /// shrinks the title and the artist always shows.
        /// </summary>
        public static string NameLine(
            string songTitle,
            string songArtist,
            float maxWidth,
            IFont? preferred,
            IFont? serif)
        {
            var line = $"{songTitle}{NameSeparator}{songArtist}";
            var font = NameLineFont(songTitle, songArtist, preferred, serif);
            if (font == null || font.MeasureString(line).X <= maxWidth)
                return line;

            // The artist keeps at least half, plus whatever room the title does
            // not need; the title takes whatever room is left (at least half).
            var sep = font.MeasureString(NameSeparator).X;
            var half = MathF.Max((maxWidth - sep) / 2f, font.MeasureString(CutMark).X);
            var artistBudget = MathF.Max(half, maxWidth - sep - font.MeasureString(songTitle).X);
            var artist = TextHelper.TruncateToWidth(songArtist, artistBudget, font) ?? songArtist;
            var title = TextHelper.TruncateToWidth(songTitle, maxWidth - sep - font.MeasureString(artist).X, font) ?? songTitle;
            return $"{title}{NameSeparator}{artist}";
        }

        /// <summary>Line 2: what goes, by the plan's reason, counts singular and plural.</summary>
        public static string DetailLine(SongDeletionPlan plan)
        {
            ArgumentNullException.ThrowIfNull(plan);
            return plan.Reason switch
            {
                SongDeletionReason.WholeFolder => Invariant(
                    $"Deletes its folder: {Count(plan.ChartCount, "chart")}, {Count(plan.FileCount, "file")}, {plan.SizeBytes / (double)BytesPerMb:F1} MB."),
                SongDeletionReason.FolderHasOtherCharts =>
                    $"Deletes {Count(plan.ChartCount, "chart file")}. The folder stays: it has other charts.",
                _ => $"Deletes {Count(plan.ChartCount, "chart file")}. The folder stays.",
            };
        }

        private static string Count(int count, string noun) =>
            $"{count.ToString("N0", CultureInfo.InvariantCulture)} {noun}{(count == 1 ? "" : "s")}";

        private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
