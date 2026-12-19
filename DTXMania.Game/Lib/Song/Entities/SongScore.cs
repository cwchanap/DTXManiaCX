using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Game.Lib.Song.Entities
{
    /// <summary>
    /// Song Score Entity - Performance records for a specific chart
    /// Merged from legacy SongScore and EF Core entity for comprehensive functionality
    /// Based on DTXManiaNX CScore patterns
    /// </summary>
    public class SongScore
    {
        #region EF Core Properties

        public int Id { get; set; }

        public int ChartId { get; set; }
        public virtual SongChart Chart { get; set; } = null!;

        public EInstrumentPart Instrument { get; set; }

        public int PlaySpeedPercent { get; set; } = 100;

        public virtual ICollection<PerformanceHistory> PerformanceHistory { get; set; } = new List<PerformanceHistory>();

        #endregion

        #region Legacy Compatibility Properties

        // Legacy Metadata property removed - use Chart relationship instead

        /// <summary>
        /// Difficulty level (0-100) - derived from chart or metadata
        /// </summary>
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public int DifficultyLevel
        {
            get
            {
                if (Chart != null)
                {
                    return Instrument switch
                    {
                        EInstrumentPart.DRUMS => Chart.DrumLevel > 0 ? Chart.DrumLevel : _difficultyLevel,
                        EInstrumentPart.GUITAR => Chart.GuitarLevel > 0 ? Chart.GuitarLevel : _difficultyLevel,
                        EInstrumentPart.BASS => Chart.BassLevel > 0 ? Chart.BassLevel : _difficultyLevel,
                        _ => 0
                    };
                }
                return _difficultyLevel;
            }
            set => _difficultyLevel = value;
        }
        private int _difficultyLevel;

        /// <summary>
        /// Difficulty label (e.g., "BASIC", "ADVANCED", "EXTREME")
        /// </summary>
        [MaxLength(50)]
        public string? DifficultyLabel { get; set; } = "";

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public List<string> PlayHistoryLines { get; set; } = new();

        #endregion

        #region Performance Data

        public int BestScore { get; set; }
        public int BestRank { get; set; } // Unused since HPA-1121; drop at the next songs.db schema bump.
        public double BestSkillPoint { get; set; }
        public double BestAchievementRate { get; set; }

        #endregion

        #region Statistics

        public bool FullCombo { get; set; }
        public bool Excellent { get; set; }
        public int PlayCount { get; set; }
        public int ClearCount { get; set; }
        public int MaxCombo { get; set; }

        /// <summary>
        /// Cumulative NX PlayCount already imported into PlayCount (snapshot for delta merge).
        /// </summary>
        public int NxImportedPlayCount { get; set; }

        /// <summary>
        /// Cumulative NX ClearCount already imported into ClearCount (snapshot for delta merge).
        /// </summary>
        public int NxImportedClearCount { get; set; }

        #endregion

        #region Skill Calculation (Legacy)

        /// <summary>
        /// Highest skill value achieved
        /// </summary>
        public double HighSkill { get; set; }

        /// <summary>
        /// Current song skill value
        /// </summary>
        public double SongSkill { get; set; }

        #endregion

        #region Note Statistics (Legacy)

        /// <summary>
        /// Total number of notes in the song
        /// </summary>
        public int TotalNotes { get; set; }

        /// <summary>
        /// Best perfect hit count
        /// </summary>
        public int BestPerfect { get; set; }

        /// <summary>
        /// Best great hit count
        /// </summary>
        public int BestGreat { get; set; }

        /// <summary>
        /// Best good hit count
        /// </summary>
        public int BestGood { get; set; }

        /// <summary>
        /// Best poor hit count
        /// </summary>
        public int BestPoor { get; set; }

        /// <summary>
        /// Best miss count
        /// </summary>
        public int BestMiss { get; set; }

        #endregion

        #region Progress Tracking

        [MaxLength(50)]
        public string? ProgressBar { get; set; } = ""; // Visual progress representation

        #endregion

        #region Last Play Information

        public DateTime? LastPlayedAt { get; set; }

        public int LastScore { get; set; }
        public double LastSkillPoint { get; set; }

        #endregion

        #region Input Method Tracking

        public bool UsedDrumPad { get; set; }
        public bool UsedKeyboard { get; set; }
        public bool UsedMidi { get; set; }
        public bool UsedJoypad { get; set; }
        public bool UsedMouse { get; set; }

        #endregion

        #region Calculated Properties (Legacy Compatibility)

        /// <summary>
        /// Gets whether this score has been played
        /// </summary>
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public bool HasBeenPlayed => PlayCount > 0;

        /// <summary>
        /// Gets whether this is a new record
        /// </summary>
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public bool IsNewRecord { get; set; }

        #endregion

        #region Methods (Legacy Functionality)

        /// <summary>
        /// Recomputes SongSkill using the DTXManiaNX Game Skill formula.
        /// Note: this only knows DifficultyLevel (whole part), so it is a coarser
        /// approximation than the persistence path, which receives the precise
        /// chart level + levelDec via PerformanceSummary. Kept for legacy/manual triggers.
        /// </summary>
        public void CalculateSkill()
        {
            if (BestScore == 0 || DifficultyLevel == 0)
            {
                SongSkill = 0;
                return;
            }

            double playing = CalculatePlayingSkill(TotalNotes, BestPerfect, BestGreat, MaxCombo);
            // levelDec is unknown here; passing 0 loses sub-tenths granularity.
            // The persistence path uses the precise value via PerformanceSummary.
            SongSkill = CalculateGameSkill(playing, DifficultyLevel, levelDec: 0);

            if (SongSkill > HighSkill)
                HighSkill = SongSkill;
        }

        /// <summary>
        /// The persistent best-achievement-rate domain: a finite percentage,
        /// inclusive 0 through 100. Score writers ignore candidates outside it
        /// (NaN, ±∞, negative, &gt;100) instead of clamping them into the stored
        /// best, where an Infinity or 150 would become an unbeatable record.
        /// </summary>
        public static bool IsValidAchievementRate(double achievementRate)
            => double.IsFinite(achievementRate)
                && achievementRate >= 0.0
                && achievementRate <= 100.0;

        /// <summary>
        /// Whether a candidate may replace the stored best achievement rate.
        /// An invalid stored rate never blocks recovery: rows written before
        /// input validation can hold values such as Infinity or 150.
        /// </summary>
        public static bool ShouldReplaceBestAchievementRate(double candidateRate, double storedRate)
            => IsValidAchievementRate(candidateRate)
                && (!IsValidAchievementRate(storedRate) || candidateRate > storedRate);

        /// DTXManiaNX's rank table (CScoreIni.tCalculateRank). Grades the two-decimal
        /// value players see, so a rate shown as 73.00 is never a B.
        public static SongRank ComputeRank(double achievementRate)
        {
            if (!double.IsFinite(achievementRate))
                return SongRank.E;
            // Song select grades every visible bar and cell each frame; format into
            // a stack buffer instead of allocating a string per call.
            Span<char> buffer = stackalloc char[16];
            Math.Clamp(achievementRate, 0.0, 100.0).TryFormat(
                buffer, out int written, "0.00", CultureInfo.InvariantCulture);
            var shown = decimal.Parse(buffer[..written], CultureInfo.InvariantCulture);
            return shown switch
            {
                >= 95 => SongRank.SS,
                >= 80 => SongRank.S,
                >= 73 => SongRank.A,
                >= 63 => SongRank.B,
                >= 53 => SongRank.C,
                >= 45 => SongRank.D,
                _ => SongRank.E
            };
        }

        public static string RankString(SongRank rank) => rank switch
        {
            SongRank.SS => "SS",
            SongRank.S => "S",
            SongRank.A => "A",
            SongRank.B => "B",
            SongRank.C => "C",
            SongRank.D => "D",
            SongRank.E => "E",
            _ => "---"
        };

        [NotMapped]
        public SongRank BestRankGrade => ComputeRank(BestAchievementRate);

        /// <summary>
        /// DTXManiaNX-faithful Playing Skill: Perfect%·0.85 + Great%·0.35 + Combo%·0.15.
        /// Returns 0 when totalNotes is zero or negative.
        /// Drums-only scope: omits the auto-lane revision multiplier that the full
        /// NX formula applies for mixed-instrument autoplay configurations.
        /// Reference: DTXManiaNX CScoreIni.tCalculatePlayingSkill (Score,Song/CScoreIni.cs:1641).
        /// </summary>
        public static double CalculatePlayingSkill(int totalNotes, int perfect, int great, int maxCombo)
        {
            if (totalNotes <= 0) return 0.0;
            double perfectRate = 100.0 * perfect / totalNotes;
            double greatRate = 100.0 * great / totalNotes;
            double comboRate = 100.0 * maxCombo / totalNotes;
            return perfectRate * 0.85 + greatRate * 0.35 + comboRate * 0.15;
        }

        /// <summary>
        /// DTXManiaNX-faithful Game Skill: PlayingSkill · actualLevel · 0.2.
        /// actualLevel encodes the chart's difficulty value with its decimal:
        ///   level &gt;= 100  → actualLevel = level / 100        (e.g. 850 → 8.50)
        ///   level &lt;  100  → actualLevel = level / 10 + levelDec / 100  (e.g. 78 + 33 → 7.8 + 0.33 = 8.13)
        /// Reference: DTXManiaNX CScoreIni.tCalculateGameSkillFromPlayingSkill (Score,Song/CScoreIni.cs:1623).
        /// </summary>
        public static double CalculateGameSkill(double playingSkill, int level, int levelDec)
        {
            double actualLevel = level >= 100
                ? level / 100.0
                : (level / 10.0) + (levelDec / 100.0);
            return playingSkill * actualLevel * 0.2;
        }

        /// <summary>
        /// Creates a copy of this score (legacy compatibility)
        /// </summary>
        /// <remarks>
        /// The clone is a publication snapshot: history scalar values are copied
        /// into fresh, untracked <see cref="PerformanceHistory"/> instances whose
        /// primary key (<c>Id</c>) is zeroed so the snapshot can never collide
        /// with a tracked entity if it is inadvertently attached to a DbContext.
        /// The <c>SongScoreId</c> foreign key is retained so callers can still
        /// scope history rows to their owning score (see
        /// <see cref="SongHierarchyBuilder.CreateScoreSnapshot"/>). The chart reference
        /// remains for legacy computed metadata. History navigation references
        /// are not copied, which keeps speed-scoped cache entries from sharing
        /// tracked history objects.
        /// </remarks>
        public SongScore Clone()
        {
            return new SongScore
            {
                Id = Id,
                ChartId = ChartId,
                Chart = Chart,
                Instrument = Instrument,
                PlaySpeedPercent = PlaySpeedPercent,
                DifficultyLevel = DifficultyLevel,
                DifficultyLabel = DifficultyLabel,
                BestScore = BestScore,
                FullCombo = FullCombo,
                PlayCount = PlayCount,
                LastPlayedAt = LastPlayedAt,
                HighSkill = HighSkill,
                SongSkill = SongSkill,
                TotalNotes = TotalNotes,
                BestPerfect = BestPerfect,
                BestGreat = BestGreat,
                BestGood = BestGood,
                BestPoor = BestPoor,
                BestMiss = BestMiss,
                IsNewRecord = IsNewRecord,
                BestSkillPoint = BestSkillPoint,
                BestAchievementRate = BestAchievementRate,
                Excellent = Excellent,
                ClearCount = ClearCount,
                MaxCombo = MaxCombo,
                ProgressBar = ProgressBar,
                LastScore = LastScore,
                LastSkillPoint = LastSkillPoint,
                UsedDrumPad = UsedDrumPad,
                UsedKeyboard = UsedKeyboard,
                UsedMidi = UsedMidi,
                UsedJoypad = UsedJoypad,
                UsedMouse = UsedMouse,
                NxImportedPlayCount = NxImportedPlayCount,
                NxImportedClearCount = NxImportedClearCount,
                PlayHistoryLines = new List<string>(
                    PlayHistoryLines ?? Enumerable.Empty<string>()),
                PerformanceHistory = (PerformanceHistory ??
                    Enumerable.Empty<PerformanceHistory>())
                    .Select(history => new PerformanceHistory
                    {
                        Id = 0,
                        SongId = history.SongId,
                        SongScoreId = history.SongScoreId,
                        PerformedAt = history.PerformedAt,
                        PitchSemitones = history.PitchSemitones,
                        HistoryLine = history.HistoryLine,
                        DisplayOrder = history.DisplayOrder,
                    })
                    .ToList(),
            };
        }

        #endregion
    }
}
