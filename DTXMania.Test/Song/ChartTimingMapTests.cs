using DTXMania.Game.Lib.Song.Components;
using Xunit;

namespace DTXMania.Test.Song
{
    [Trait("Category", "Song")]
    public class ChartTimingMapTests
    {
        [Fact]
        public void CalculateTimeMs_BaseBpmOnly_ShouldMatchOldClock()
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 2);

            Assert.Equal(0.0, map.CalculateTimeMs(0, 0), 3);
            Assert.Equal(500.0, map.CalculateTimeMs(0, 48), 3);
            Assert.Equal(1000.0, map.CalculateTimeMs(0, 96), 3);
            Assert.Equal(2000.0, map.CalculateTimeMs(1, 0), 3);
            Assert.Equal(5000.0, map.CalculateTimeMs(2, 96), 3);
        }

        [Fact]
        public void CalculateTimeMs_FractionalTick_ShouldResolveAtBaseBpm()
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 0);

            Assert.Equal(1005.2083333333, map.CalculateTimeMs(0, 96.5), 6);
        }

        [Fact]
        public void CalculateTimeMs_FractionalTickAroundTempoAnchor_ShouldChooseContainingAnchor()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 96, 240.0);
            map.Rebuild(120.0, throughBar: 0);

            Assert.Equal(994.7916666667, map.CalculateTimeMs(0, 95.5), 6);
            Assert.Equal(1000.0, map.CalculateTimeMs(0, 96.0), 6);
            Assert.Equal(1002.6041666667, map.CalculateTimeMs(0, 96.5), 6);
        }

        [Theory]
        [InlineData(-0.5)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void CalculateTimeMs_NegativeOrNonFiniteTick_ShouldThrow(double tick)
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 0);

            Assert.Throws<ArgumentOutOfRangeException>(
                () => map.CalculateTimeMs(0, tick));
        }

        [Fact]
        public void CalculateTimeMs_OversizedFractionalTick_ShouldCarryIntoLaterBar()
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 1);

            Assert.Equal(
                map.CalculateTimeMs(1, 0.5),
                map.CalculateTimeMs(0, 192.5),
                6);
        }

        [Fact]
        public void CalculateTimeMs_FractionalTickBeyondCompiledHorizon_ShouldThrow()
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 1);

            Assert.Throws<ArgumentOutOfRangeException>(
                () => map.CalculateTimeMs(1, 192.5));
        }

        [Fact]
        public void GetMeasureLengthMultiplier_ShouldReadCompiledBarStartAnchor()
        {
            var map = new ChartTimingMap();
            map.CarryMeasureLengthsForward = false;
            map.SetMeasureLength(0, 0.75);
            map.Rebuild(120.0, throughBar: 1);

            Assert.Equal(0.75, map.GetMeasureLengthMultiplier(0));
            Assert.Equal(1.0, map.GetMeasureLengthMultiplier(1));
        }

        [Fact]
        public void GetMeasureLengthMultiplier_CarryForwardEnabled_ShouldCarryMultiplierAcrossBars()
        {
            var map = new ChartTimingMap();
            map.CarryMeasureLengthsForward = true;
            map.SetMeasureLength(0, 0.75);
            map.Rebuild(120.0, throughBar: 2);

            Assert.Equal(0.75, map.GetMeasureLengthMultiplier(1));
            Assert.Equal(0.75, map.GetMeasureLengthMultiplier(2));
            Assert.Equal(1500.0, map.CalculateTimeMs(1, 0), 3);
            Assert.Equal(3000.0, map.CalculateTimeMs(2, 0), 3);
        }

        [Fact]
        public void GetMeasureLengthMultiplier_CarryForwardEnabled_ShouldStopAtLaterOverride()
        {
            var map = new ChartTimingMap();
            map.CarryMeasureLengthsForward = true;
            map.SetMeasureLength(0, 0.75);
            map.SetMeasureLength(2, 1.5);
            map.Rebuild(120.0, throughBar: 3);

            Assert.Equal(0.75, map.GetMeasureLengthMultiplier(1));
            Assert.Equal(1.5, map.GetMeasureLengthMultiplier(2));
            Assert.Equal(1.5, map.GetMeasureLengthMultiplier(3));
            Assert.Equal(3000.0, map.CalculateTimeMs(2, 0), 3);
            Assert.Equal(6000.0, map.CalculateTimeMs(3, 0), 3);
        }

        [Fact]
        public void CarryMeasureLengthsForward_ToggledAfterRebuild_ShouldInvalidateAnchors()
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(0, 0.75);
            map.Rebuild(120.0, throughBar: 1);

            map.CarryMeasureLengthsForward = false;

            Assert.Throws<ArgumentOutOfRangeException>(
                () => map.GetMeasureLengthMultiplier(1));
        }

        [Fact]
        public void CalculateTimeMs_ShortMeasure_ShouldShiftFollowingBar()
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(0, 0.5);
            map.Rebuild(120.0, 1);

            Assert.Equal(1000.0, map.CalculateTimeMs(1, 0), 3);
        }

        [Fact]
        public void CalculateTimeMs_ExtendedMeasure_ShouldShiftFollowingBar()
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(0, 1.5);
            map.Rebuild(120.0, 1);

            Assert.Equal(3000.0, map.CalculateTimeMs(1, 0), 3);
        }

        [Fact]
        public void CalculateTimeMs_MeasureLengthOnBarOne_ShouldNotAffectBarZero()
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(1, 0.5);
            map.Rebuild(120.0, 2);

            Assert.Equal(2000.0, map.CalculateTimeMs(1, 0), 3);
            Assert.Equal(3000.0, map.CalculateTimeMs(2, 0), 3);
        }

        [Fact]
        public void CalculateTimeMs_HalfwayTempoChange_ShouldIntegrateSegments()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 96, 240.0);
            map.Rebuild(120.0, 1);

            Assert.Equal(1000.0, map.CalculateTimeMs(0, 96), 3);
            Assert.Equal(1500.0, map.CalculateTimeMs(1, 0), 3);
            Assert.Equal(2000.0, map.CalculateTimeMs(1, 96), 3);
        }

        [Fact]
        public void CalculateTimeMs_TempoChangeAtTickZero_ShouldApplyImmediately()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 0, 240.0);
            map.Rebuild(120.0, 1);

            Assert.Equal(500.0, map.CalculateTimeMs(0, 96), 3);
            Assert.Equal(1000.0, map.CalculateTimeMs(1, 0), 3);
        }

        [Fact]
        public void SetTempoChange_SamePosition_ShouldUseLastValue()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 96, 180.0);
            map.SetTempoChange(0, 96, 240.0);
            map.Rebuild(120.0, 1);

            Assert.Equal(1500.0, map.CalculateTimeMs(1, 0), 3);
        }

        [Fact]
        public void CalculateTimeMs_MeasureLengthAndTempoChange_ShouldCompose()
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(0, 0.5);
            map.SetTempoChange(0, 96, 240.0);
            map.Rebuild(120.0, 1);

            Assert.Equal(500.0, map.CalculateTimeMs(0, 96), 3);
            Assert.Equal(750.0, map.CalculateTimeMs(1, 0), 3);
        }

        [Fact]
        public void NormalizePosition_OversizedTick_ShouldFoldIntoLaterBar()
        {
            Assert.Equal((1, 0), ChartTimingMap.NormalizePosition(0, 192));
            Assert.Equal((3, 48), ChartTimingMap.NormalizePosition(2, 240));
            Assert.Equal((5, 0), ChartTimingMap.NormalizePosition(0, 960));
        }

        [Fact]
        public void CalculateTimeMs_OversizedTick_ShouldUseEachCrossedMeasureLength()
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(0, 0.5); // 1000 ms
            map.SetMeasureLength(1, 1.5); // 3000 ms
            map.Rebuild(120.0, 2);

            // (0, 384) canonicalizes to (2, 0), so both measures contribute.
            Assert.Equal(4000.0, map.CalculateTimeMs(0, 384), 3);
            Assert.Equal(4000.0, map.CalculateTimeMs(2, 0), 3);
        }

        [Fact]
        public void Rebuild_Repeated_ShouldBeDeterministic()
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(0, 0.5);
            map.SetTempoChange(0, 96, 240.0);
            map.Rebuild(120.0, 1);
            var expected = map.CalculateTimeMs(1, 0);

            map.Rebuild(120.0, 1);

            Assert.Equal(expected, map.CalculateTimeMs(1, 0), 3);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-120.0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void Rebuild_InvalidBaseBpm_ShouldThrow(double bpm)
        {
            var map = new ChartTimingMap();
            Assert.Throws<ArgumentException>(() => map.Rebuild(bpm, 1));
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void SetMeasureLength_NonFiniteMultiplier_ShouldIgnore(double multiplier)
        {
            var map = new ChartTimingMap();
            map.SetMeasureLength(0, multiplier);
            map.Rebuild(120.0, 1);

            Assert.Equal(2000.0, map.CalculateTimeMs(1, 0), 3);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void SetTempoChange_NonFiniteBpm_ShouldIgnore(double bpm)
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 96, bpm);
            map.Rebuild(120.0, 1);

            Assert.Equal(2000.0, map.CalculateTimeMs(1, 0), 3);
        }

        [Fact]
        public void NormalizePosition_NegativeTick_ShouldThrow()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => ChartTimingMap.NormalizePosition(0, -1));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(2)]
        public void GetMeasureLengthMultiplier_BarOutsideCompiledRange_ShouldThrow(int bar)
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 1);

            Assert.Throws<ArgumentOutOfRangeException>(
                () => map.GetMeasureLengthMultiplier(bar));
        }

        [Fact]
        public void CalculateTimeMs_NegativeBar_ShouldThrow()
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 1);

            Assert.Throws<ArgumentOutOfRangeException>(
                () => map.CalculateTimeMs(-1, 0));
        }

        // Pure timing oracle: base 120 BPM; #BPM01: 240 via #00008: 0001 (bar 0,
        // tick 96); #00102: 0.75 at bar 1; #00202: 1.0 at bar 2; occupied through
        // bar 5, so FinalizeChart rebuilds through the terminal bar 6.
        private static ChartTimingMap CreateOracleMap()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 96, 240.0);
            map.SetMeasureLength(1, 0.75);
            map.SetMeasureLength(2, 1.0);
            map.Rebuild(120.0, 6);
            return map;
        }

        [Theory]
        [InlineData(0.0, 0, 120.0)]
        [InlineData(999.9999999999, 0, 120.0)]
        [InlineData(1000.0, 0, 240.0)]
        [InlineData(1000.0000000001, 0, 240.0)]
        [InlineData(1500.0, 1, 240.0)]
        [InlineData(2250.0, 2, 240.0)]
        [InlineData(3250.0, 3, 240.0)]
        public void TryGetPositionAtTimeMs_TimingOracleBoundaries_ShouldResolveExactRows(
            double timeMs,
            int expectedBar,
            double expectedBpm)
        {
            var map = CreateOracleMap();

            Assert.True(map.TryGetPositionAtTimeMs(
                timeMs, out var bar, out var bpm, out var totalBars));
            Assert.Equal(expectedBar, bar);
            Assert.Equal(expectedBpm, bpm, 6);
            Assert.Equal(6, totalBars);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_BackwardCrossBarSequence_ShouldResolveEachTimeIndependently()
        {
            var map = CreateOracleMap();

            Assert.True(map.TryGetPositionAtTimeMs(3250.0, out var bar, out var bpm, out _));
            Assert.Equal(3, bar);
            Assert.Equal(240.0, bpm, 6);
            Assert.True(map.TryGetPositionAtTimeMs(1500.0, out bar, out bpm, out _));
            Assert.Equal(1, bar);
            Assert.Equal(240.0, bpm, 6);
            Assert.True(map.TryGetPositionAtTimeMs(0.0, out bar, out bpm, out _));
            Assert.Equal(0, bar);
            Assert.Equal(120.0, bpm, 6);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_NegativeTime_ShouldClampToFirstPlayableAnchor()
        {
            var map = CreateOracleMap();

            Assert.True(map.TryGetPositionAtTimeMs(-500.0, out var bar, out var bpm, out _));
            Assert.Equal(0, bar);
            Assert.Equal(120.0, bpm, 6);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void TryGetPositionAtTimeMs_NonFiniteTime_ShouldReturnFalse(double timeMs)
        {
            var map = CreateOracleMap();

            Assert.False(map.TryGetPositionAtTimeMs(timeMs, out _, out _, out var totalBars));
            Assert.Equal(0, totalBars);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_UnbuiltMap_ShouldReturnFalse()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 96, 240.0);

            Assert.False(map.TryGetPositionAtTimeMs(1000.0, out _, out _, out var totalBars));
            Assert.Equal(0, totalBars);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_InvalidatedAfterRebuild_ShouldReturnFalse()
        {
            var map = CreateOracleMap();
            Assert.True(map.TryGetPositionAtTimeMs(1500.0, out _, out _, out _));

            map.SetMeasureLength(3, 1.5);

            Assert.False(map.TryGetPositionAtTimeMs(1500.0, out _, out _, out _));
        }

        [Fact]
        public void TryGetPositionAtTimeMs_RebuildThroughBarZero_ShouldReturnFalse()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(0, 96, 240.0);
            map.Rebuild(120.0, 0);

            Assert.False(map.TryGetPositionAtTimeMs(1000.0, out _, out _, out _));
        }

        [Fact]
        public void TryGetPositionAtTimeMs_LateFiniteTime_ShouldExcludeTerminalBar()
        {
            var map = CreateOracleMap();

            Assert.True(map.TryGetPositionAtTimeMs(1e12, out var bar, out var bpm, out _));
            Assert.Equal(5, bar);
            Assert.Equal(240.0, bpm, 6);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_TerminalBarTempoChange_ShouldStayOnLastPlayableBar()
        {
            var map = CreateOracleMap();
            map.SetTempoChange(6, 0, 480.0);
            map.SetTempoChange(6, 96, 60.0);
            map.Rebuild(120.0, 6);

            // Terminal bar 6 spans 6250–8500 ms (tick 0 → 480 BPM, tick 96 at
            // 6500 ms → 60 BPM); every boundary must stay on playable bar 5.
            Assert.True(map.TryGetPositionAtTimeMs(6249.9999999999, out var bar, out var bpm, out _));
            Assert.Equal(5, bar);
            Assert.Equal(240.0, bpm, 6);
            Assert.True(map.TryGetPositionAtTimeMs(6250.0, out bar, out bpm, out _));
            Assert.Equal(5, bar);
            Assert.Equal(240.0, bpm, 6);
            Assert.True(map.TryGetPositionAtTimeMs(6500.0, out bar, out bpm, out _));
            Assert.Equal(5, bar);
            Assert.Equal(240.0, bpm, 6);

            Assert.True(map.TryGetPositionAtTimeMs(1e12, out bar, out bpm, out _));
            Assert.Equal(5, bar);
            Assert.Equal(240.0, bpm, 6);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_ReverseOrderSetterCalls_ShouldResolveSortedAnchors()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(2, 96, 180.0);
            map.SetTempoChange(0, 96, 240.0);
            map.SetMeasureLength(1, 0.75);
            map.SetMeasureLength(2, 1.0);
            map.Rebuild(120.0, 6);

            // Bar 2 starts at 2250 ms carrying 240 BPM; its tick-96 change lands at 2750 ms.
            Assert.True(map.TryGetPositionAtTimeMs(2750.0, out var bar, out var bpm, out _));
            Assert.Equal(2, bar);
            Assert.Equal(180.0, bpm, 6);
            Assert.True(map.TryGetPositionAtTimeMs(2750.0000000001, out bar, out bpm, out _));
            Assert.Equal(2, bar);
            Assert.Equal(180.0, bpm, 6);
            Assert.True(map.TryGetPositionAtTimeMs(2749.9999999999, out bar, out bpm, out _));
            Assert.Equal(2, bar);
            Assert.Equal(240.0, bpm, 6);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_TickZeroTempoAtPlayableBar_ShouldOverrideIncomingTempo()
        {
            var map = new ChartTimingMap();
            map.SetTempoChange(1, 0, 180.0);
            map.Rebuild(120.0, 2);

            Assert.True(map.TryGetPositionAtTimeMs(1999.9999999999, out var beforeBar, out var beforeBpm, out _));
            Assert.Equal(0, beforeBar);
            Assert.Equal(120.0, beforeBpm, 6);

            // Bar 1 opens with its own tick-zero tempo; the incoming 120 must not win.
            Assert.True(map.TryGetPositionAtTimeMs(2000.0, out var bar, out var bpm, out _));
            Assert.Equal(1, bar);
            Assert.Equal(180.0, bpm, 6);

            Assert.True(map.TryGetPositionAtTimeMs(2000.0000000001, out bar, out bpm, out _));
            Assert.Equal(1, bar);
            Assert.Equal(180.0, bpm, 6);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_UnspecifiedBarAfterShortBar_ShouldCarryMultiplierForward()
        {
            // Bar 1 = 0.75 × 2000 = 1500 ms; bar 2 stays unspecified and must carry
            // the 0.75, so bar 3 starts at 5000 ms (3500 + 1500) — a 1.0 reset would
            // put that boundary at 5500 ms instead.
            var map = new ChartTimingMap();
            map.SetMeasureLength(1, 0.75);
            map.Rebuild(120.0, 4);

            Assert.True(map.TryGetPositionAtTimeMs(4999.9999999999, out var bar, out _, out var totalBars));
            Assert.Equal(2, bar);
            Assert.Equal(4, totalBars);

            Assert.True(map.TryGetPositionAtTimeMs(5000.0, out bar, out _, out _));
            Assert.Equal(3, bar);
        }

        [Fact]
        public void TryGetPositionAtTimeMs_UniformMapWithoutTempoChanges_ShouldResolveEmptyBars()
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, 3);

            Assert.True(map.TryGetPositionAtTimeMs(
                2500.0, out var bar, out var bpm, out var totalBars));
            Assert.Equal(1, bar);
            Assert.Equal(120.0, bpm, 6);
            Assert.Equal(3, totalBars);
        }

        [Fact]
        public void CalculateTimeMs_TickOverflowingIntRange_ShouldThrow()
        {
            var map = new ChartTimingMap();
            map.Rebuild(120.0, throughBar: 1);

            // measureOffset = floor(tick / 192) exceeds int.MaxValue, tripping the
            // overflow guard in NormalizeFractionalPosition before any anchor lookup.
            var overflowingTick = (double)int.MaxValue * ChartTimingMap.TicksPerMeasure + ChartTimingMap.TicksPerMeasure;

            Assert.Throws<ArgumentOutOfRangeException>(
                () => map.CalculateTimeMs(0, overflowingTick));
        }
    }
}
