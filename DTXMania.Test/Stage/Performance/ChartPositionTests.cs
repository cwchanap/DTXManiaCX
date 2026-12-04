using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.Performance;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    [Trait("Category", "Unit")]
    public sealed class ChartPositionTests
    {
        // Pure timing oracle as a finalized chart: base 120 BPM; #BPM01: 240 via
        // #00008: 0001 (bar 0, tick 96); #00102: 0.75 at bar 1; #00202: 1.0 at bar 2;
        // occupied through bar 5, so FinalizeChart builds the terminal bar 6.
        private static ParsedChart CreateOracleChart()
        {
            var chart = new ParsedChart { Bpm = 120.0 };
            chart.AddNote(new Note(0, 0, 0, 0, "01"));
            chart.AddNote(new Note(0, 5, 0, 0, "01"));
            chart.TimingMap.SetTempoChange(0, 96, 240.0);
            chart.TimingMap.SetMeasureLength(1, 0.75);
            chart.TimingMap.SetMeasureLength(2, 1.0);
            chart.FinalizeChart();
            return chart;
        }

        [Fact]
        public void Resolve_NullChart_ShouldReturnNull()
        {
            Assert.Null(ChartPosition.Resolve(null, 1500.0, 100));
        }

        [Fact]
        public void Resolve_UnbuiltTimingMap_ShouldReturnNull()
        {
            var chart = new ParsedChart { Bpm = 120.0 };
            chart.AddNote(new Note(0, 0, 0, 0, "01"));

            Assert.Null(ChartPosition.Resolve(chart, 1500.0, 100));
        }

        [Theory]
        [InlineData(0.0, 1, 90.0)]
        [InlineData(999.9999999999, 1, 90.0)]
        [InlineData(1000.0, 1, 180.0)]
        [InlineData(1500.0, 2, 180.0)]
        [InlineData(2250.0, 3, 180.0)]
        [InlineData(3250.0, 4, 180.0)]
        [InlineData(1e12, 6, 180.0)]
        public void Resolve_TimingOracleRows_ShouldProjectOneBasedMeasures(
            double timeMs,
            int expectedMeasure,
            double expectedEffectiveBpmAt75Percent)
        {
            var chart = CreateOracleChart();

            var position = ChartPosition.Resolve(chart, timeMs, 100);
            var atSlowSpeed = ChartPosition.Resolve(chart, timeMs, 75);

            Assert.NotNull(position);
            Assert.Equal(expectedMeasure, position.Value.Measure);
            Assert.Equal(6, position.Value.TotalMeasures);
            Assert.NotNull(atSlowSpeed);
            Assert.Equal(expectedEffectiveBpmAt75Percent, atSlowSpeed.Value.EffectiveBpm, 6);
        }

        [Fact]
        public void Resolve_EmptyCountInBar_ShouldReportMeasureOne()
        {
            // Notes only from bar 1 on: bar 0 is an empty count-in measure, but the
            // compiled map still covers it, so playback there is measure 1 of 2.
            var chart = new ParsedChart { Bpm = 120.0 };
            chart.AddNote(new Note(0, 1, 0, 0, "01"));
            chart.FinalizeChart();

            var position = ChartPosition.Resolve(chart, 500.0, 100);

            Assert.NotNull(position);
            Assert.Equal(1, position.Value.Measure);
            Assert.Equal(2, position.Value.TotalMeasures);
        }

        [Fact]
        public void Resolve_FractionalChartBpm_ShouldProjectFractionalEffectiveBpm()
        {
            var chart = new ParsedChart { Bpm = 137.5 };
            chart.AddNote(new Note(0, 0, 0, 0, "01"));
            chart.FinalizeChart();

            var position = ChartPosition.Resolve(chart, 0.0, 100);

            Assert.NotNull(position);
            Assert.Equal(137.5, position.Value.ChartBpm, 6);
            Assert.Equal(137.5, position.Value.EffectiveBpm, 6);
        }

        [Theory]
        [InlineData(75, 90.0, 180.0)]
        [InlineData(100, 120.0, 240.0)]
        [InlineData(150, 180.0, 360.0)]
        public void Resolve_PlaySpeedProjection_ShouldScaleEffectiveBpm(
            int speed,
            double expectedBaseEffectiveBpm,
            double expectedMidEffectiveBpm)
        {
            var chart = CreateOracleChart();

            var atBaseTempo = ChartPosition.Resolve(chart, 0.0, speed);
            var atMidTempo = ChartPosition.Resolve(chart, 1500.0, speed);

            Assert.NotNull(atBaseTempo);
            Assert.NotNull(atMidTempo);
            Assert.Equal(120.0, atBaseTempo.Value.ChartBpm, 6);
            Assert.Equal(expectedBaseEffectiveBpm, atBaseTempo.Value.EffectiveBpm, 6);
            Assert.Equal(240.0, atMidTempo.Value.ChartBpm, 6);
            Assert.Equal(expectedMidEffectiveBpm, atMidTempo.Value.EffectiveBpm, 6);
            Assert.Equal(speed, atBaseTempo.Value.PlaySpeedPercent);
        }

        [Fact]
        public void Resolve_FiniteBpmOverflowAtSupportedSpeed_ShouldResolveAt100PercentAndNullAt150Percent()
        {
            // double.MaxValue is a finite BPM that Rebuild accepts; 100% keeps the
            // effective product finite while 150% overflows to Infinity, isolating
            // the product guard on a speed the stage actually supplies.
            var chart = new ParsedChart { Bpm = double.MaxValue };
            chart.AddNote(new Note(0, 0, 0, 0, "01"));
            chart.FinalizeChart();

            var at100 = ChartPosition.Resolve(chart, 0.0, 100);

            Assert.NotNull(at100);
            Assert.Equal(double.MaxValue, at100.Value.ChartBpm);
            Assert.Equal(double.MaxValue, at100.Value.EffectiveBpm);

            Assert.Null(ChartPosition.Resolve(chart, 0.0, 150));
        }
    }
}
