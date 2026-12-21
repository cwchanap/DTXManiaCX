using System;
using System.Collections.Generic;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// One recent-play history line parsed from an NX score.ini [File] section.
    /// </summary>
    public sealed class NxHistoryLine
    {
        public string Text { get; init; } = "";
        public DateTime Date { get; init; }
    }

    /// <summary>
    /// Drum-only projection of a DTXManiaNX &lt;chart&gt;.score.ini file. Holds only the
    /// fields the importer consumes.
    /// </summary>
    public sealed class NxScoreData
    {
        // Best record on CX's score scale: [HiScore.Drums] or [HiSkill.Drums], whichever
        // re-derives higher. Scores are CX-scale, never NX's own Score values.
        public int BestScore { get; set; }
        public int BestPerfect { get; set; }
        public int BestGreat { get; set; }
        public int BestGood { get; set; }
        public int BestPoor { get; set; }
        public int BestMiss { get; set; }
        public int BestMaxCombo { get; set; }
        public int TotalChips { get; set; }

        /// <summary>
        /// NX's full-combo rule: [HiScore.Drums] or [HiSkill.Drums] kept a combo across its
        /// own whole chart. Judged per record, since the two can come from different chart
        /// versions with different chip totals.
        /// </summary>
        public bool FullCombo { get; set; }

        // Best-by-skill ([HiSkill.Drums])
        public double BestAchievementRate { get; set; } // [HiSkill.Drums] PlaySkill
        public double HighSkill { get; set; } // [HiSkill.Drums] Skill
        public string BestProgress { get; set; } = ""; // [HiSkill.Drums] Progress, NX's song select strip

        // [File]
        public int PlayCount { get; set; }
        public int ClearCount { get; set; }

        // [LastPlay.Drums]
        public int LastScore { get; set; } // CX scale
        public double LastSkill { get; set; }
        public DateTime? LastPlayedAt { get; set; }
        public string LastProgress { get; set; } = "";

        // Input flags (from [HiScore.Drums])
        public bool UsedKeyboard { get; set; }
        public bool UsedMidi { get; set; }
        public bool UsedJoypad { get; set; }
        public bool UsedMouse { get; set; }

        public IReadOnlyList<NxHistoryLine> History { get; set; } = Array.Empty<NxHistoryLine>();

        /// <summary>True when there is meaningful drum data worth importing.</summary>
        public bool HasDrumData => PlayCount > 0 || BestScore > 0;
    }
}
