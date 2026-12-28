#nullable enable

using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Moq;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class NeonPlayContentTests
{
    private static NeonPlayContent Content(SongChart? chart = null, string playerName = "", string title = "Solar Veil",
        string artist = "Signal Coast")
    {
        chart ??= Chart();
        var song = new SongEntity { Title = title, Artist = artist, Charts = new List<SongChart> { chart } };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSong = song,
            DatabaseChart = chart,
            ExistingCharts = new[] { chart }
        };
        var theme = new Mock<ISkinTheme>();
        theme.Setup(t => t.GetString("Result.PlayerName", string.Empty)).Returns(playerName);
        return new NeonPlayContent(node, 0, theme.Object);
    }

    private static SongChart Chart(int level = 735, string label = "extreme") => new()
    {
        FilePath = "drum.dtx",
        HasDrumChart = true,
        DrumLevel = level,
        DifficultyLevel = 4,
        DifficultyLabel = label
    };

    private static NeonPlayFrameTexts Texts(PerformanceFrameState frame, int scrollSpeed = 100, SongChart? chart = null) =>
        Content(chart).Texts(frame, scrollSpeed);

    [Fact]
    public void Song_ShouldGiveNameTitleArtistAndTheChartsBadge()
    {
        var song = Content(Chart(360, "a very long difficulty name"), title: "Solar\nVeil").Song;

        Assert.Equal(("GUEST", "Solar Veil", "Signal Coast"), (song.PlayerName, song.Title, song.Artist));
        Assert.Equal((true, 3, "a very long difficulty name", "3.60"),
            (song.HasChart, song.Tier, song.DifficultyName, song.Level));
        Assert.Equal("Hapa", Content(playerName: " Hapa ").Song.PlayerName);
    }

    [Fact]
    public void Song_WithoutSong_ShouldBeEmpty()
    {
        var content = new NeonPlayContent(null, 0, new Mock<ISkinTheme>().Object);

        Assert.Equal((string.Empty, string.Empty, false), (content.Song.Title, content.Song.Artist, content.Song.HasChart));
        Assert.Equal("0.00", content.Texts(new PerformanceFrameState { Achievement = 80 }, 100).Skill);
    }

    [Fact]
    public void Texts_Counts_ShouldComeFromTheNoteStatesAfterARiskyFailure()
    {
        using var input = new FakeInputManager();
        var chart = new ParsedChart("risky.dtx") { DurationMs = 3000 };
        chart.Notes.Add(new Note { LaneIndex = 0, TimeMs = 1000 });
        var rules = new GameplayRules(new ConfigData { Risky = 1 });
        rules.BindChart(chart);
        rules.InitializeJudgement(input);
        rules.InitializeScoreAndCombo();
        rules.InitializeGaugeAndSkill();
        rules.JudgementManager!.IsActive = true;
        PerformanceFrameState atFailure = default;
        rules.GaugeManager!.Failed += (_, _) => atFailure = rules.BuildFrameState(2500);

        rules.JudgementManager.Update(2500);

        Assert.True(atFailure.HasFailed);
        Assert.Equal(0, atFailure.MissCount); // the event count is one short
        Assert.Equal(new[] { "0", "0", "0", "0", "1" }, Texts(atFailure).Counts);
    }

    [Fact]
    public void Texts_ShouldFormatWidestAndSmallestValues()
    {
        var least = Texts(new PerformanceFrameState());
        var most = Texts(new PerformanceFrameState
        {
            Score = int.MaxValue,
            MaxCombo = 1234,
            FastCount = 1000,
            SlowCount = 4321,
            StatusPerfectCount = 9999,
            Achievement = 100.0,
            Life = 1f
        }, 400);

        Assert.Equal(("0", "0", "0", "0", "0.00%", "0.00", "0"),
            (least.Score, least.MaxCombo, least.Fast, least.Slow, least.Rate, least.Skill, least.Life));
        Assert.Equal(("9,999,999", "1234", "1000", "4321", "100.00%", "147.00", "100"),
            (most.Score, most.MaxCombo, most.Fast, most.Slow, most.Rate, most.Skill, most.Life));
        Assert.Equal("9999", most.Counts[0]);
        Assert.Equal(("x1.0", "x4.0"), (least.ScrollSpeed, most.ScrollSpeed));
    }

    [Theory]
    [InlineData(132_000, 222_000, "2:12", "3:42")]
    [InlineData(-2_000, 605_000, "0:00", "10:05")]
    [InlineData(700_000, 605_000, "10:05", "10:05")]
    [InlineData(double.NaN, double.NaN, "0:00", "0:00")]
    [InlineData(1e300, 1e300, "99:59:59", "99:59:59")]
    [InlineData(double.PositiveInfinity, 60_000, "0:00", "1:00")]
    public void Texts_Times_ShouldFollowTheTabHudLimits(double elapsed, double total, string shown, string of)
    {
        var texts = Texts(new PerformanceFrameState { ElapsedMs = elapsed, TotalMs = total });

        Assert.Equal((shown, of), (texts.Elapsed, texts.Total));
    }

    [Fact]
    public void Texts_Tempo_ShouldFollowTempoChangesAndPlaySpeed()
    {
        var chart = new ParsedChart { Bpm = 120.0 };
        chart.AddNote(new Note(0, 0, 0, 0, "01"));
        chart.AddNote(new Note(0, 5, 0, 0, "01"));
        chart.TimingMap.SetTempoChange(0, 96, 240.0);
        chart.FinalizeChart();
        var content = Content();

        string Tempo(double ms, int speed) => content.Texts(
            new PerformanceFrameState { Position = ChartPosition.Resolve(chart, ms, speed) }, 100).Tempo;

        Assert.Equal("120", Tempo(0, 100));
        Assert.Equal("240", Tempo(1500, 100));
        Assert.Equal("180", Tempo(1500, 75));
        Assert.Equal("—", content.Texts(new PerformanceFrameState(), 100).Tempo);
    }

    [Fact]
    public void Texts_Measure_ShouldBePlainNumbersThatFollowTheSong()
    {
        var chart = new ParsedChart { Bpm = 120.0 };
        chart.AddNote(new Note(0, 0, 0, 0, "01"));
        chart.AddNote(new Note(0, 5, 0, 0, "01"));
        chart.FinalizeChart();
        var content = Content();

        (string, string) Measure(double ms)
        {
            var texts = content.Texts(
                new PerformanceFrameState { Position = ChartPosition.Resolve(chart, ms, 100) }, 100);
            return (texts.Measure, texts.TotalMeasures);
        }

        Assert.Equal(("1", "6"), Measure(0));
        Assert.Equal(("3", "6"), Measure(4100));
        Assert.Equal(("6", "6"), Measure(999_000));
        var without = content.Texts(new PerformanceFrameState(), 100);
        Assert.Equal((string.Empty, string.Empty), (without.Measure, without.TotalMeasures));
    }

    [Fact]
    public void Texts_UnchangedFrame_ShouldNotBeBuiltAgain()
    {
        var content = Content();
        var frame = new PerformanceFrameState
        {
            Score = 100,
            Life = 0.5f,
            Achievement = 12.5,
            ElapsedMs = 1000,
            TotalMs = 9000,
            Position = new ChartPosition(120, 120, 1, 4, 100)
        };
        var first = content.Texts(frame, 100);

        // The clock moves within the same second, and values the columns do not write change.
        var later = content.Texts(new PerformanceFrameState
        {
            Score = 100,
            Life = 0.5001f,
            Achievement = 12.5,
            ElapsedMs = 1999,
            TotalMs = 9000,
            Position = new ChartPosition(120, 120, 1, 4, 100),
            Combo = 3,
            Progress = 0.5f,
            MissCount = 4
        }, 100);

        Assert.Same(first, later);
        Assert.NotSame(first, content.Texts(frame, 150));
        Assert.Equal("101", content.Texts(new PerformanceFrameState { Score = 101 }, 100).Score);
    }

    [Theory]
    [InlineData(float.NaN, 0f)]
    [InlineData(-1f, 0f)]
    [InlineData(0.4f, 0.4f)]
    [InlineData(2f, 1f)]
    public void Shares_ShouldStayInsideTheBars(float value, float expected)
    {
        Assert.Equal(expected, NeonPlayContent.Share(value));
    }
}
