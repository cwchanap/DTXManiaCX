using System;
using System.Linq;
using DTXMania.Game.Lib.Song.Components;
using Xunit;

namespace DTXMania.Test.Song
{
    /// <summary>
    /// Unit tests for ChartManager
    /// Tests runtime note management functionality for Phase 2 implementation
    /// </summary>
    [Trait("Category", "Unit")]
    public class ChartManagerTests
    {
        [Fact]
        public void Constructor_ValidParsedChart_InitializesCorrectly()
        {
            // Arrange
            var parsedChart = CreateTestChart();

            // Act
            var chartManager = new ChartManager(parsedChart);

            // Assert
            Assert.Equal(parsedChart.Bpm, chartManager.Bpm);
            Assert.Equal(parsedChart.TotalNotes, chartManager.TotalNotes);
            Assert.Equal(parsedChart.DurationMs, chartManager.DurationMs);
        }

        [Fact]
        public void Constructor_NullParsedChart_ThrowsArgumentNullException()
        {
            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => new ChartManager(null));
        }

        [Fact]
        public void Constructor_FinalizedChart_ShouldCopyMeasureLines()
        {
            var parsedChart = CreateTestChart();
            var manager = new ChartManager(parsedChart);
            var expectedBars = parsedChart.MeasureLines.Select(line => line.Bar).ToArray();

            parsedChart.MeasureLines.Clear();

            Assert.Equal(expectedBars, manager.AllMeasureLines.Select(line => line.Bar));
        }

        [Fact]
        public void Constructor_UnfinalizedChart_ShouldNotRecalculateNoteTiming()
        {
            var parsedChart = new ParsedChart { Bpm = 120.0 };
            parsedChart.AddNote(new Note(0, 1, 0, 0x11, "01"));

            var manager = new ChartManager(parsedChart);

            Assert.Equal(0.0, manager.AllNotes[0].TimeMs);
            Assert.Equal(0.0, manager.DurationMs);
        }

        [Fact]
        public void GetActiveMeasureLines_ShouldIncludeLookAheadAndPastGrace()
        {
            var manager = new ChartManager(CreateTestChart());

            var active = manager
                .GetActiveMeasureLines(2100.0, 2000.0, 100.0)
                .Select(line => line.Bar)
                .ToArray();

            Assert.Equal(new[] { 1, 2 }, active);
        }

        [Fact]
        public void GetActiveMeasureLines_NegativeGrace_ShouldClampToZero()
        {
            var manager = new ChartManager(CreateTestChart());

            var active = manager
                .GetActiveMeasureLines(2000.0, 0.0, -500.0)
                .Select(line => line.Bar)
                .ToArray();

            Assert.Equal(new[] { 1 }, active);
        }

        [Fact]
        public void GetActiveMeasureLines_ShouldExcludeLinesOutsideWindow()
        {
            var manager = new ChartManager(CreateTestChart());

            var active = manager
                .GetActiveMeasureLines(2100.0, 1000.0, 50.0)
                .ToArray();

            Assert.Empty(active);
        }

        [Fact]
        public void GetActiveMeasureLines_LaterQuery_ShouldNotAffectEarlierNoteQuery()
        {
            var parsedChart = CreateTestChart();
            var manager = new ChartManager(parsedChart);
            var freshManager = new ChartManager(parsedChart);

            manager.GetActiveMeasureLines(4000.0, 2000.0, 0.0).ToArray();
            var actual = manager.GetActiveNotes(500.0, 1000.0)
                .Select(note => note.TimeMs)
                .ToArray();
            var expected = freshManager.GetActiveNotes(500.0, 1000.0)
                .Select(note => note.TimeMs)
                .ToArray();

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void GetActiveNotes_ReturnsNotesInTimeRange()
        {
            // Arrange
            var parsedChart = CreateTestChart();
            var chartManager = new ChartManager(parsedChart);

            // Act - Get notes around 1000ms with 500ms look-ahead
            var activeNotes = chartManager.GetActiveNotes(1000.0, 500.0).ToList();

            // Assert
            Assert.NotEmpty(activeNotes);

            // All returned notes should be within the time range [1000, 1500]
            foreach (var note in activeNotes)
            {
                Assert.True(note.TimeMs >= 1000.0, $"Note at {note.TimeMs}ms should be >= 1000ms");
                Assert.True(note.TimeMs <= 1500.0, $"Note at {note.TimeMs}ms should be <= 1500ms");
            }
        }

        [Fact]
        public void GetActiveNotesForLane_ReturnsOnlySpecifiedLane()
        {
            // Arrange
            var parsedChart = CreateTestChart();
            var chartManager = new ChartManager(parsedChart);

            // Act - Get notes for lane 2 (Hi-hat)
            var laneNotes = chartManager.GetActiveNotesForLane(2, 0.0, 5000.0).ToList();

            // Assert
            Assert.NotEmpty(laneNotes);

            // All returned notes should be in lane 2
            foreach (var note in laneNotes)
            {
                Assert.Equal(2, note.LaneIndex);
            }
        }

        [Fact]
        public void GetNextNote_ReturnsCorrectNote()
        {
            // Arrange
            var parsedChart = CreateTestChart();
            var chartManager = new ChartManager(parsedChart);

            // Act
            var nextNote = chartManager.GetNextNote(500.0);

            // Assert
            Assert.NotNull(nextNote);
            Assert.True(nextNote.TimeMs > 500.0, $"Next note at {nextNote.TimeMs}ms should be after 500ms");
        }

        [Fact]
        public void GetNextNoteInLane_ReturnsCorrectNote()
        {
            // Arrange
            var parsedChart = CreateTestChart();
            var chartManager = new ChartManager(parsedChart);

            // Act
            var nextNote = chartManager.GetNextNoteInLane(2, 500.0);

            // Assert
            if (nextNote != null) // May be null if no more notes in lane
            {
                Assert.Equal(2, nextNote.LaneIndex);
                Assert.True(nextNote.TimeMs > 500.0);
            }
        }

        [Theory]
        [InlineData(0.0, 1000.0)]
        [InlineData(1499.0, 1000.0)]
        [InlineData(1500.0, 1000.0)]
        [InlineData(1501.0, 2000.0)]
        [InlineData(9000.0, 2000.0)]
        public void FindNearestNoteInLane_ShouldPickClosestLaneNoteAndPreferEarlierOnTie(
            double timeMs, double expectedNoteMs)
        {
            var parsedChart = new ParsedChart();
            parsedChart.Notes.AddRange(new[]
            {
                new Note { LaneIndex = 3, TimeMs = 1000.0 },
                new Note { LaneIndex = 4, TimeMs = 1500.0 },
                new Note { LaneIndex = 3, TimeMs = 2000.0 },
            });
            var chartManager = new ChartManager(parsedChart);

            var note = chartManager.FindNearestNoteInLane(3, timeMs);

            Assert.NotNull(note);
            Assert.Equal(3, note.LaneIndex);
            Assert.Equal(expectedNoteMs, note.TimeMs);
            Assert.Null(chartManager.FindNearestNoteInLane(5, timeMs));
        }

        [Fact]
        public void GetStatistics_ReturnsCorrectStatistics()
        {
            // Arrange
            var parsedChart = CreateTestChart();
            var chartManager = new ChartManager(parsedChart);

            // Act
            var stats = chartManager.GetStatistics();

            // Assert
            Assert.Equal(parsedChart.TotalNotes, stats.TotalNotes);
            Assert.Equal(parsedChart.Bpm, stats.Bpm);
            Assert.Equal(parsedChart.DurationMs, stats.DurationMs);
            Assert.True(stats.NoteDensity > 0, "Note density should be positive");

            // Check that lane statistics add up to total
            var totalLaneNotes = stats.NotesPerLane.Sum();
            Assert.Equal(stats.TotalNotes, totalLaneNotes);
        }

        [Fact]
        public void GetPassedNotes_ReturnsNotesBeforeTime()
        {
            // Arrange
            var parsedChart = CreateTestChart();
            var chartManager = new ChartManager(parsedChart);

            // Act - Get notes that have passed 2000ms mark
            var passedNotes = chartManager.GetPassedNotes(2000.0, 100.0).ToList();

            // Assert
            // All returned notes should be before 1900ms (2000 - 100 grace period)
            foreach (var note in passedNotes)
            {
                Assert.True(note.TimeMs < 1900.0, $"Passed note at {note.TimeMs}ms should be before 1900ms");
            }
        }

        [Fact]
        public void GetActiveBeatLines_ShouldReturnTheBeatsBetweenMeasureLinesInTheWindow()
        {
            var chartManager = new ChartManager(CreateTestChart());

            var beats = chartManager.GetActiveBeatLines(1000.0, lookAheadMs: 2000.0, pastMs: 600.0);

            // 120 BPM: a beat every 500 ms, without the measure line at 2000 ms.
            Assert.Equal(new[] { 500.0, 1000, 1500, 2500, 3000 }, beats.Select(beat => beat.TimeMs));
        }

        [Fact]
        public void ActiveLines_WhenTheChartListsThemOutOfOrder_ShouldComeInTimeOrder()
        {
            var chart = new ParsedChart("unsorted.dtx");
            foreach (var timeMs in new[] { 9000.0, 1500, 500 })
            {
                chart.BeatMarkers.Add(new BeatMarker { TimeMs = timeMs });
                chart.MeasureLines.Add(new MeasureLine { TimeMs = timeMs });
            }
            var chartManager = new ChartManager(chart);

            Assert.Equal(new[] { 500.0, 1500 }, chartManager.GetActiveBeatLines(0, 2000, 0).Select(beat => beat.TimeMs));
            Assert.Equal(new[] { 500.0, 1500 }, chartManager.GetActiveMeasureLines(0, 2000, 0).Select(line => line.TimeMs));
        }

        /// <summary>
        /// Creates a test chart with known notes for testing
        /// </summary>
        private ParsedChart CreateTestChart()
        {
            var chart = new ParsedChart("test.dtx")
            {
                Bpm = 120.0
            };

            // Add test notes at various times and lanes
            // Measure 0 (0-2000ms at 120 BPM)
            chart.AddNote(new Note(2, 0, 0, 0x13, "01"));    // Hi-hat at 0ms
            chart.AddNote(new Note(3, 0, 48, 0x14, "01"));   // Snare at 500ms
            chart.AddNote(new Note(2, 0, 96, 0x13, "01"));   // Hi-hat at 1000ms
            chart.AddNote(new Note(4, 0, 144, 0x15, "01"));  // Bass at 1500ms

            // Measure 1 (2000-4000ms at 120 BPM)
            chart.AddNote(new Note(2, 1, 0, 0x13, "01"));    // Hi-hat at 2000ms
            chart.AddNote(new Note(3, 1, 96, 0x14, "01"));   // Snare at 3000ms

            // Measure 2 (4000-6000ms at 120 BPM)
            chart.AddNote(new Note(0, 2, 0, 0x11, "01"));    // Left Cymbal at 4000ms
            chart.AddNote(new Note(8, 2, 96, 0x16, "01"));   // Crash/CY at 5000ms

            chart.FinalizeChart();
            return chart;
        }
    }
}
