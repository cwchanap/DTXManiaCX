using DTXMania.Game.Lib.Song.Components;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Pure projection of a logical playback time onto the compiled chart timing map
    /// for the live Tab BPM/measure HUD. Measure numbering is one-based; EffectiveBpm
    /// scales ChartBpm by the stage's already SnapAndClamp'ed play speed, which stays
    /// in the value for the HUD's existing formatter. Unavailable data resolves to
    /// null, as does a non-finite effective BPM product (finite inputs can overflow),
    /// so JSON telemetry stays serializable.
    /// </summary>
    internal readonly record struct ChartPosition(
        double ChartBpm,
        double EffectiveBpm,
        int Measure,
        int TotalMeasures,
        int PlaySpeedPercent)
    {
        internal static ChartPosition? Resolve(
            ParsedChart? chart,
            double logicalTimeMs,
            int playSpeedPercent)
        {
            if (chart is null ||
                !chart.TimingMap.TryGetPositionAtTimeMs(
                    logicalTimeMs, out var bar, out var bpm, out var totalBars))
                return null;

            var effectiveBpm = bpm * (playSpeedPercent / 100.0);
            if (!double.IsFinite(effectiveBpm))
                return null;

            return new ChartPosition(
                bpm,
                effectiveBpm,
                bar + 1,
                totalBars,
                playSpeedPercent);
        }
    }
}
