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

        /// <summary>
        /// Sections reached from the start, up to the first '0'
        /// (CScoreIni.tProgressBarLength); 0 for a record that is not 64 long.
        /// </summary>
        public static int ReachedLength(string? record)
        {
            if (record == null || record.Length != SectionCount)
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
            if (current == null || current.Length != SectionCount)
                return false;
            if (cleared)
                return newSkillRecord || ReachedLength(best) == 0;
            if (best == null || best.Length != SectionCount)
                return true;
            var bestLength = ReachedLength(best);
            return bestLength != SectionCount && ReachedLength(current) >= bestLength;
        }
    }
}
