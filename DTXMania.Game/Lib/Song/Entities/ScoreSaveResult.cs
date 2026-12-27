namespace DTXMania.Game.Lib.Song.Entities
{
    public enum ScoreSaveStatus
    {
        Saved,
        AlreadySaved,
        Failed
    }

    /// <summary>
    /// Observable outcome of one atomic gameplay-score save attempt.
    /// </summary>
    public sealed class ScoreSaveResult
    {
        private ScoreSaveResult(
            ScoreSaveStatus status,
            int? songScoreId,
            string? errorMessage,
            bool isStored)
        {
            Status = status;
            SongScoreId = songScoreId;
            ErrorMessage = errorMessage;
            IsStored = isStored;
        }

        public ScoreSaveStatus Status { get; }

        public int? SongScoreId { get; }

        public string? ErrorMessage { get; }

        /// <summary>The score is in the database, also when refreshing the song list failed afterwards.</summary>
        public bool IsStored { get; }

        public bool IsSuccess =>
            Status == ScoreSaveStatus.Saved
            || Status == ScoreSaveStatus.AlreadySaved;

        public static ScoreSaveResult Saved(int songScoreId) =>
            new(ScoreSaveStatus.Saved, songScoreId, null, true);

        public static ScoreSaveResult AlreadySaved(int? songScoreId) =>
            new(ScoreSaveStatus.AlreadySaved, songScoreId, null, true);

        public static ScoreSaveResult Failed(string errorMessage) =>
            new(ScoreSaveStatus.Failed, null, errorMessage, false);

        /// <summary>Failed after the database write; a retry only refreshes the song list.</summary>
        public static ScoreSaveResult RefreshFailed(string errorMessage) =>
            new(ScoreSaveStatus.Failed, null, errorMessage, true);
    }
}
