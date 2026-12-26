using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.SongTransition
{
    /// <summary>
    /// Plain data for the CX Neon loading screen (DTXCX-97): the title and artist of
    /// the selected song, the facts of the chart that will start, and the playback
    /// profile label when speed or pitch is off its default.
    /// </summary>
    internal sealed record NeonSongTransitionContent
    {
        public string Title { get; init; } = string.Empty;
        public string Artist { get; init; } = string.Empty;
        public bool HasChart { get; init; }
        public int Tier { get; init; }
        public string DifficultyName { get; init; } = string.Empty;
        public string Level { get; init; } = string.Empty;
        public string Bpm { get; init; } = string.Empty;
        public string Duration { get; init; } = string.Empty;
        public string Notes { get; init; } = string.Empty;
        public string PlaybackProfile { get; init; } = string.Empty;

        /// <summary>
        /// Reads <paramref name="node"/> and its <paramref name="difficulty"/> chart.
        /// The Recent play-speed suffix comes off the title only when it is the song's
        /// own; the artist is left unchanged. Without a song, chart or artist the
        /// missing values are empty, and a song without a chart keeps the empty facts
        /// song select shows.
        /// </summary>
        public static NeonSongTransitionContent Create(
            SongListNode? node, int difficulty, int playSpeedPercent, int pitchSemitones)
        {
            var profile = PlaybackProfileFormatter.IsDefault(playSpeedPercent, pitchSemitones)
                ? string.Empty
                : PlaybackProfileFormatter.Format(playSpeedPercent, pitchSemitones);
            if (node == null)
                return new NeonSongTransitionContent { PlaybackProfile = profile };

            var (title, _) = NeonRecentTitle.TakePlaySpeed(node, node.DisplayTitle);
            var facts = NeonChartFacts.For(node.GetCurrentDifficultyChart(difficulty));
            return new NeonSongTransitionContent
            {
                Title = title,
                Artist = node.DatabaseSong?.Artist ?? string.Empty,
                HasChart = facts.HasChart,
                Tier = facts.Tier,
                DifficultyName = facts.Name,
                Level = facts.Level,
                Bpm = facts.Bpm,
                Duration = facts.Duration,
                Notes = facts.Notes,
                PlaybackProfile = profile
            };
        }
    }
}
