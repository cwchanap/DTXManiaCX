using System.Diagnostics.CodeAnalysis;

namespace DTXMania.Game.Lib.Song.Entities
{
    /// <summary>
    /// NX's section progress record (score.ini "Progress="), kept as the score's
    /// <see cref="SongScore.ProgressBar"/>: one character per section, '0' not reached,
    /// '1' reached with a note not hit Good or better, '2' every note hit, '3' reached
    /// with no notes. NX's song select draws the best record (the HiSkill one).
    /// </summary>
    public static class NxProgressRecord
    {
        public const int SectionCount = 64;

        /// <summary>A well-formed record: 64 characters, each '0' to '3'.</summary>
        public static bool IsValid([NotNullWhen(true)] string? record)
        {
            if (record == null || record.Length != SectionCount)
                return false;
            foreach (var ch in record)
            {
                if (ch < '0' || ch > '3')
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Sections reached from the start, up to the first '0'
        /// (CScoreIni.tProgressBarLength); 0 for a malformed record.
        /// </summary>
        public static int ReachedLength(string? record)
        {
            if (!IsValid(record))
                return 0;
            var firstUnreached = record.IndexOf('0');
            return firstUnreached < 0 ? SectionCount : firstUnreached;
        }

        /// <summary>
        /// Whether a run's record replaces the stored best, as NX decides it: a cleared
        /// run takes it on a new skill record or when no record was reached yet
        /// (CStageResult); a failed run takes it when it got at least as far as the
        /// stored record, unless that one is complete
        /// (CScoreIni.tCheckIfUpdateProgressBarRecordOrNot).
        /// </summary>
        public static bool ShouldReplace(string? best, string? current, bool cleared, bool newSkillRecord)
        {
            if (!IsValid(current))
                return false;
            if (cleared)
                return newSkillRecord || ReachedLength(best) == 0;
            if (!IsValid(best))
                return true;
            var bestLength = ReachedLength(best);
            return bestLength != SectionCount && ReachedLength(current) >= bestLength;
        }
    }
}
