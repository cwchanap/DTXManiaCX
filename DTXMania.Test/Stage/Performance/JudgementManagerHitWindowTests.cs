using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    /// <summary>
    /// Unit tests for JudgementManager hit range boundaries: NX hand ranges
    /// (34/67/84/117 ms) and pedal ranges (45/84/117/153 ms).
    /// </summary>
    [Trait("Category", "Unit")]
    public class JudgementManagerHitWindowTests
    {
        [Theory]
        [InlineData(0.0, JudgementType.Perfect)]
        [InlineData(34.0, JudgementType.Perfect)]       // Hand Perfect boundary (±34ms, inclusive)
        [InlineData(-34.0, JudgementType.Perfect)]
        [InlineData(34.1, JudgementType.Great)]
        [InlineData(-34.1, JudgementType.Great)]
        [InlineData(67.0, JudgementType.Great)]         // Hand Great boundary (±67ms)
        [InlineData(-67.0, JudgementType.Great)]
        [InlineData(67.1, JudgementType.Good)]
        [InlineData(-67.1, JudgementType.Good)]
        [InlineData(84.0, JudgementType.Good)]          // Hand Good boundary (±84ms)
        [InlineData(-84.0, JudgementType.Good)]
        [InlineData(84.1, JudgementType.Poor)]
        [InlineData(-84.1, JudgementType.Poor)]
        [InlineData(117.0, JudgementType.Poor)]         // Hand Poor boundary (±117ms)
        [InlineData(-117.0, JudgementType.Poor)]
        public void HandLane_VariousTimings_ShouldJudgeWithNxHandRanges(double deltaMs, JudgementType expectedJudgement)
        {
            var judgementManager = CreateJudgementManager(CreateSingleNoteChartManager(1000.0));
            JudgementEvent? capturedEvent = null;
            judgementManager.JudgementMade += (sender, e) => capturedEvent = e;

            judgementManager.EnqueueLaneHit(0);
            judgementManager.Update(1000.0 + deltaMs);

            Assert.NotNull(capturedEvent);
            Assert.Equal(expectedJudgement, capturedEvent.Type);
            Assert.Equal(deltaMs, capturedEvent.DeltaMs, 0.1);
            Assert.Equal(0, capturedEvent.Lane);
        }

        [Theory]
        [InlineData(40.0, JudgementType.Perfect)]       // Pedal Perfect is ±45ms
        [InlineData(-45.0, JudgementType.Perfect)]
        [InlineData(84.0, JudgementType.Great)]         // Pedal Great is ±84ms
        [InlineData(117.0, JudgementType.Good)]         // Pedal Good is ±117ms
        [InlineData(-140.0, JudgementType.Poor)]        // Pedal Poor is ±153ms
        [InlineData(-153.0, JudgementType.Poor)]
        public void PedalLane_VariousTimings_ShouldJudgeWithNxPedalRanges(double deltaMs, JudgementType expectedJudgement)
        {
            const int bassLane = 5;
            var judgementManager = CreateJudgementManager(CreateSingleNoteChartManager(1000.0, bassLane, 0x13));
            JudgementEvent? capturedEvent = null;
            judgementManager.JudgementMade += (sender, e) => capturedEvent = e;

            judgementManager.EnqueueLaneHit(bassLane);
            judgementManager.Update(1000.0 + deltaMs);

            Assert.NotNull(capturedEvent);
            Assert.Equal(expectedJudgement, capturedEvent.Type);
            Assert.Equal(deltaMs, capturedEvent.DeltaMs, 0.1);
        }

        [Fact]
        public void HandNote_PastPoorRange_ShouldTimeOutAsMiss()
        {
            var judgementManager = CreateJudgementManager(CreateSingleNoteChartManager(1000.0));
            JudgementEvent? capturedEvent = null;
            judgementManager.JudgementMade += (sender, e) => capturedEvent = e;

            judgementManager.Update(1117.0);
            Assert.Null(capturedEvent);

            judgementManager.Update(1118.0);
            Assert.NotNull(capturedEvent);
            Assert.Equal(JudgementType.Miss, capturedEvent.Type);
        }

        [Fact]
        public void PedalNote_PastHandPoorRange_ShouldStayHittableUntilPedalPoorRange()
        {
            const int bassLane = 5;
            var judgementManager = CreateJudgementManager(CreateSingleNoteChartManager(1000.0, bassLane, 0x13));
            JudgementEvent? capturedEvent = null;
            judgementManager.JudgementMade += (sender, e) => capturedEvent = e;

            judgementManager.Update(1140.0);
            Assert.Null(capturedEvent);
            judgementManager.EnqueueLaneHit(bassLane);
            judgementManager.Update(1140.0);

            Assert.NotNull(capturedEvent);
            Assert.Equal(JudgementType.Poor, capturedEvent.Type);
        }

        [Fact]
        public void HitWindowBoundaries_MultipleNotesInWindow_HitsNearest()
        {
            var judgementManager = CreateJudgementManager(CreateMultipleNotesChartManager());
            JudgementEvent? capturedEvent = null;
            judgementManager.JudgementMade += (sender, e) => capturedEvent = e;

            // 25ms after the first note, ~27ms before the second: the nearer one wins.
            judgementManager.EnqueueLaneHit(0);
            judgementManager.Update(1025.0);

            Assert.NotNull(capturedEvent);
            Assert.Equal(25.0, capturedEvent.DeltaMs, 0.1);
            Assert.Equal(JudgementType.Perfect, capturedEvent.Type);
        }

        [Theory]
        [InlineData(117.1)]
        [InlineData(-117.1)]
        [InlineData(-140.0)]
        [InlineData(-200.0)]
        public void HandHitOutsidePoorRange_ShouldJudgeNothingAndKeepNotePending(double deltaMs)
        {
            // Like DTXManiaNX, a hit that would judge Miss is an empty hit, not a used-up note.
            var judgementManager = CreateJudgementManager(CreateSingleNoteChartManager(1000.0));
            JudgementEvent? capturedEvent = null;
            judgementManager.JudgementMade += (sender, e) => capturedEvent = e;

            judgementManager.EnqueueLaneHit(0);
            judgementManager.Update(1000.0 + deltaMs, 0.0);

            Assert.Null(capturedEvent);
            Assert.Equal(NoteStatus.Pending, judgementManager.GetNoteRuntimeData(0)!.Status);
        }

        [Fact]
        public void TimestampedHitsDrainedOutOfOrder_ShouldBeJudgedInHitTimeOrder()
        {
            // One frame drains keyboard before MIDI, so a later key strike can arrive first.
            var input = new FakeInputManager();
            var chart = new ParsedChart("out-of-order.dtx");
            chart.Notes.Add(new Note { LaneIndex = 0, TimeMs = 1000 });
            chart.Notes.Add(new Note { LaneIndex = 0, TimeMs = 1120 });
            var judgementManager = new JudgementManager(input, new ChartManager(chart))
            {
                IsActive = true,
                PlayerHitClock = ticks => ticks, // Stamps are milliseconds here.
            };
            var judged = new List<(double DeltaMs, JudgementType Type)>();
            judgementManager.JudgementMade += (_, e) => judged.Add((e.DeltaMs, e.Type));

            input.TriggerLaneHit(0, new DTXMania.Game.Lib.Input.ButtonState("Key.Snare", true, timestamp: 1050));
            input.TriggerLaneHit(0, new DTXMania.Game.Lib.Input.ButtonState("MIDI.38", true, timestamp: 1000));
            judgementManager.Update(1060.0, 0.0);

            // MIDI at 1000 hits the first note; the key at 1050 reaches the 1120 note.
            Assert.Equal(new[] { (0.0, JudgementType.Perfect), (-70.0, JudgementType.Good) }, judged);
            judgementManager.Dispose();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MixedHits_ShouldSampleOnceAndPreserveArrivalOrderForTies(bool outOfOrder)
        {
            var input = new FakeInputManager();
            using var manager = new JudgementManager(input, CreateSingleNoteChartManager(1000));
            var sampled = new List<long>();
            manager.PlayerHitClock = ticks =>
            {
                sampled.Add(ticks);
                return ticks;
            };
            var resolved = new List<(int Lane, double Time)>();
            manager.PlayerHitResolved += (_, hit) => resolved.Add((hit.Lane, hit.JudgementTimeMs));

            if (outOfOrder)
                input.TriggerLaneHit(3, new DTXMania.Game.Lib.Input.ButtonState("MIDI.38", true, timestamp: 1010));
            input.TriggerLaneHit(1, new DTXMania.Game.Lib.Input.ButtonState("Key.J", true, timestamp: 1000));
            manager.EnqueueLaneHit(2); // No device timestamp, uses the frame time.
            input.TriggerLaneHit(0, new DTXMania.Game.Lib.Input.ButtonState("Key.A", true, timestamp: 1000));
            if (!outOfOrder)
                input.TriggerLaneHit(3, new DTXMania.Game.Lib.Input.ButtonState("MIDI.38", true, timestamp: 1010));

            manager.Update(1000, 0);

            Assert.Equal(outOfOrder ? new long[] { 1010, 1000, 1000 } : new long[] { 1000, 1000, 1010 }, sampled);
            Assert.Equal(new[] { (1, 1000d), (2, 1000d), (0, 1000d), (3, 1010d) }, resolved);
        }

        [Fact]
        public void DeviceBacklog_ShouldKeepTiesStableAcrossTheWholeBatch()
        {
            var input = new FakeInputManager();
            using var manager = new JudgementManager(input, CreateSingleNoteChartManager(1000))
            {
                PlayerHitClock = ticks => ticks
            };
            var resolved = new List<int>();
            manager.PlayerHitResolved += (_, hit) => resolved.Add(hit.Lane);

            for (int lane = 0; lane < 10; lane++)
            {
                input.TriggerLaneHit(lane, new DTXMania.Game.Lib.Input.ButtonState("Key.J", true, timestamp: 1100));
                input.TriggerLaneHit(9 - lane, new DTXMania.Game.Lib.Input.ButtonState("Key.D", true, timestamp: 1000));
            }
            manager.Update(1110, 0);

            Assert.Equal(Enumerable.Range(0, 10).Reverse().Concat(Enumerable.Range(0, 10)), resolved);
        }

        #region Helper Methods

        private static JudgementManager CreateJudgementManager(ChartManager chartManager) =>
            new(new FakeInputManager(), chartManager);

        private static ChartManager CreateSingleNoteChartManager(double noteTimeMs, int lane = 0, int channel = 0x11)
        {
            var parsedChart = new ParsedChart("single-note-test.dtx")
            {
                Bpm = 120.0
            };

            var (bar, tick) = ToPositionAt120Bpm(noteTimeMs);

            parsedChart.AddNote(new Note(lane, bar, tick, channel, "01"));
            parsedChart.FinalizeChart();

            return new ChartManager(parsedChart);
        }

        private static ChartManager CreateMultipleNotesChartManager()
        {
            var parsedChart = new ParsedChart("multiple-notes-test.dtx")
            {
                Bpm = 120.0
            };

            // Add two notes 50ms apart in the same lane. The authored positions
            // round to ticks 96 and 101, resolving to 1000ms and ~1052ms.
            var (firstBar, firstTick) = ToPositionAt120Bpm(1000.0);
            var (secondBar, secondTick) = ToPositionAt120Bpm(1050.0);
            parsedChart.AddNote(new Note(0, firstBar, firstTick, 0x11, "01"));
            parsedChart.AddNote(new Note(0, secondBar, secondTick, 0x11, "01"));

            parsedChart.FinalizeChart();
            return new ChartManager(parsedChart);
        }

        private static (int Bar, int Tick) ToPositionAt120Bpm(double timeMs)
        {
            const double measureMs = 2000.0;
            var totalTicks = (int)Math.Round(
                timeMs * ChartTimingMap.TicksPerMeasure / measureMs,
                MidpointRounding.AwayFromZero);

            return (
                totalTicks / ChartTimingMap.TicksPerMeasure,
                totalTicks % ChartTimingMap.TicksPerMeasure);
        }

        #endregion
    }
}
