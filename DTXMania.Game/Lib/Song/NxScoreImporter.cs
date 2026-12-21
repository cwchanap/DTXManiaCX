using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song.Entities;
using Microsoft.EntityFrameworkCore;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Merges a parsed <see cref="NxScoreData"/> into the DRUMS SongScore for one chart,
    /// plus the per-score PerformanceHistory. Best fields use idempotent max; PlayCount /
    /// ClearCount use snapshot-delta; last-play uses newest-wins, so re-importing the same
    /// files changes nothing. The parser already put every score on CX's scale, so imported
    /// and CX-played scores compare directly.
    /// </summary>
    public sealed class NxScoreImporter
    {
        /// <summary>
        /// Applies the merge using the caller's tracked context. The chart's Id and
        /// SongId are read for score lookup and history merge. Persists all changes
        /// via SaveChangesAsync.
        /// </summary>
        public async Task MergeAsync(SongDbContext ctx, SongChart chart, NxScoreData data,
            CancellationToken cancellationToken = default)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (chart == null) throw new ArgumentNullException(nameof(chart));
            if (data == null) throw new ArgumentNullException(nameof(data));

            var transaction = ctx.Database.CurrentTransaction == null
                ? await ctx.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
                : null;

            try
            {
                var score = await ctx.SongScores
                    .FirstOrDefaultAsync(
                        s => s.ChartId == chart.Id
                            && s.Instrument == EInstrumentPart.DRUMS
                            && s.PlaySpeedPercent == PlaySpeedRange.Default,
                        cancellationToken);
                if (score == null)
                {
                    score = new SongScore
                    {
                        ChartId = chart.Id,
                        Instrument = EInstrumentPart.DRUMS,
                        PlaySpeedPercent = PlaySpeedRange.Default,
                    };
                    ctx.SongScores.Add(score);
                }

                // Note stats follow the best score. NX tracks the best achievement rate independently in HiSkill.
                if (data.BestScore > score.BestScore)
                {
                    score.BestScore = data.BestScore;
                    score.BestPerfect = data.BestPerfect;
                    score.BestGreat = data.BestGreat;
                    score.BestGood = data.BestGood;
                    score.BestPoor = data.BestPoor;
                    score.BestMiss = data.BestMiss;
                }
                else if (score.BestPerfect == data.BestPerfect
                    && score.BestGreat == data.BestGreat
                    && score.BestGood == data.BestGood
                    && score.BestPoor == data.BestPoor
                    && score.BestMiss == data.BestMiss)
                {
                    // The stored best is this same NX run. Rows imported before scores were
                    // re-derived hold NX's own number, which for near-perfect runs can sit
                    // above CX's; restate it on CX's scale.
                    score.BestScore = data.BestScore;
                }
                // HiSkill PlaySkill is a 0-100 percentage; only a finite in-domain
                // candidate may replace the stored best - malformed ini values are
                // ignored, never clamped into an unbeatable record.
                if (SongScore.ShouldReplaceBestAchievementRate(
                    data.BestAchievementRate,
                    score.BestAchievementRate))
                {
                    score.BestAchievementRate = data.BestAchievementRate;
                }
                score.TotalNotes = Math.Max(score.TotalNotes, data.TotalChips);
                score.MaxCombo = Math.Max(score.MaxCombo, data.BestMaxCombo);
                var nxSkillRecord = data.HighSkill > score.HighSkill;
                score.HighSkill = Math.Max(score.HighSkill, data.HighSkill);
                // NX's song select strip is the HiSkill record. An ini without one offers
                // its last play's record instead. Either way the stored best only moves
                // forward: keep the one that got further, or NX's HiSkill record when it
                // got as far with the higher skill. Malformed records are ignored.
                var hasBest = NxProgressRecord.IsValid(data.BestProgress);
                var candidate = hasBest ? data.BestProgress : data.LastProgress;
                if (NxProgressRecord.IsValid(candidate))
                {
                    var nxReached = NxProgressRecord.ReachedLength(candidate);
                    var storedReached = NxProgressRecord.ReachedLength(score.ProgressBar);
                    if (!NxProgressRecord.IsValid(score.ProgressBar)
                        || nxReached > storedReached
                        || (hasBest && nxSkillRecord && nxReached == storedReached))
                        score.ProgressBar = candidate;
                }

                // Full combo means the player hit every chip in the chart without missing.
                // Comparing BestMaxCombo against the sum of the judgment counts is wrong:
                // a partial play (e.g. 500/1000 chips with no misses) would satisfy
                // BestMaxCombo == (Perfect+Great+Good+Poor+Miss) even though TotalChips
                // is larger, incorrectly flagging the chart as full-comboed.
                bool nxFullCombo = data.BestMaxCombo > 0 && data.BestMaxCombo == data.TotalChips;
                score.FullCombo = score.FullCombo || nxFullCombo;

                score.UsedKeyboard |= data.UsedKeyboard;
                score.UsedMidi |= data.UsedMidi;
                score.UsedJoypad |= data.UsedJoypad;
                score.UsedMouse |= data.UsedMouse;

                // Counters (snapshot delta).  Watermarks are kept monotonic so that
                // importing an older/restored .score.ini whose counts are lower does
                // not reset the watermark; re-importing the newer file would then
                // add the same plays/clears a second time (idempotent counter merge).
                score.PlayCount += Math.Max(0, data.PlayCount - score.NxImportedPlayCount);
                score.NxImportedPlayCount = Math.Max(score.NxImportedPlayCount, data.PlayCount);
                score.ClearCount += Math.Max(0, data.ClearCount - score.NxImportedClearCount);
                score.NxImportedClearCount = Math.Max(score.NxImportedClearCount, data.ClearCount);

                // Last play (newest wins).  NX timestamps are local wall-clock (Unspecified);
                // CX timestamps are UTC.  Normalize both to UTC before comparing / storing so
                // that the comparison is not skewed by the local UTC offset.  An equal
                // timestamp is the same NX play imported again: rewriting it is a no-op that
                // also moves a LastScore stored on NX's old scale onto CX's.
                if (data.LastPlayedAt.HasValue)
                {
                    var nxUtc = ToUtc(data.LastPlayedAt.Value);
                    if (!score.LastPlayedAt.HasValue || nxUtc >= score.LastPlayedAt.Value)
                    {
                        score.LastScore = data.LastScore;
                        score.LastSkillPoint = data.LastSkill;
                        score.SongSkill = data.LastSkill;
                        score.LastPlayedAt = nxUtc;
                    }
                }

                if (score.Id == 0)
                {
                    await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                await PerformanceHistoryMerger.MergeAsync(
                    ctx,
                    chart.SongId,
                    score.Id,
                    data.History.Select(h => new PerformanceHistoryCandidate(
                        h.Text,
                        h.Date,
                        PitchSemitones: 0)),
                    cancellationToken).ConfigureAwait(false);

                await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                if (transaction != null)
                {
                    await transaction.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Converts an NX-sourced <see cref="DateTime"/> to UTC for comparison with CX
        /// timestamps (which are always UTC).  NX .score.ini files store local wall-clock
        /// times parsed as <see cref="DateTimeKind.Unspecified"/>; we treat those as local.
        /// </summary>
        private static DateTime ToUtc(DateTime dt)
        {
            return dt.Kind switch
            {
                DateTimeKind.Utc => dt,
                DateTimeKind.Local => dt.ToUniversalTime(),
                _ => DateTime.SpecifyKind(dt, DateTimeKind.Local).ToUniversalTime(),
            };
        }
    }
}
