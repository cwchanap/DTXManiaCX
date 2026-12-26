#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Result;

[Trait("Category", "Unit")]
public sealed class NeonResultContentTests
{
    public static TheoryData<SongRank, double, bool> Ranks()
    {
        var rates = new[]
        {
            (SongRank.SS, 97.0), (SongRank.S, 88.0), (SongRank.A, 75.0), (SongRank.B, 66.0),
            (SongRank.C, 57.0), (SongRank.D, 48.0), (SongRank.E, 20.0)
        };
        var data = new TheoryData<SongRank, double, bool>();
        foreach (var (rank, rate) in rates)
        {
            data.Add(rank, rate, true);
            data.Add(rank, rate, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Ranks))]
    public void Create_EachRank_ShouldShowItsOwnBadge(SongRank rank, double playingSkill, bool cleared)
    {
        var content = Content(new PerformanceSummary { PlayingSkill = playingSkill, ClearFlag = cleared });

        var expected = rank switch
        {
            SongRank.SS => TexturePath.NeonResultRankSS,
            SongRank.S => TexturePath.NeonResultRankS,
            SongRank.A => TexturePath.NeonResultRankA,
            SongRank.B => TexturePath.NeonResultRankB,
            SongRank.C => TexturePath.NeonResultRankC,
            SongRank.D => TexturePath.NeonResultRankD,
            _ => TexturePath.NeonResultRankE
        };
        Assert.Equal(expected, content.RankTexture);
    }

    [Theory]
    [InlineData(10, 0, 0, 0, 0, true, TexturePath.NeonResultExcellent)]
    [InlineData(8, 1, 1, 0, 0, true, TexturePath.NeonResultFullCombo)]
    [InlineData(5, 2, 1, 1, 1, true, TexturePath.NeonResultClear)]
    [InlineData(10, 0, 0, 0, 0, false, TexturePath.NeonResultFailed)]
    [InlineData(8, 1, 1, 0, 0, false, TexturePath.NeonResultFailed)]
    public void Create_Outcome_ShouldFollowTheClearFlagAndCombo(
        int perfect, int great, int good, int poor, int miss, bool cleared, string expected)
    {
        var content = Content(new PerformanceSummary
        {
            TotalNotes = 10,
            PerfectCount = perfect,
            GreatCount = great,
            GoodCount = good,
            PoorCount = poor,
            MissCount = miss,
            ClearFlag = cleared,
            PlayingSkill = 90
        });

        Assert.Equal(expected, content.OutcomeTexture);
        Assert.Equal(!cleared, content.Failed);
    }

    [Fact]
    public void Create_OutcomeAndRank_ShouldNotFollowEachOther()
    {
        var failedWithHighRate = Content(new PerformanceSummary { PlayingSkill = 99, ClearFlag = false });
        var clearedWithRankE = Content(new PerformanceSummary { PlayingSkill = 12, ClearFlag = true });

        Assert.Equal(TexturePath.NeonResultFailed, failedWithHighRate.OutcomeTexture);
        Assert.Equal(TexturePath.NeonResultRankSS, failedWithHighRate.RankTexture);
        Assert.NotEqual(TexturePath.NeonResultFailed, clearedWithRankE.OutcomeTexture);
        Assert.Equal(TexturePath.NeonResultRankE, clearedWithRankE.RankTexture);
        Assert.False(clearedWithRankE.Failed);
    }

    [Fact]
    public void Create_Rays_ShouldBeGoldForSBlueForOtherClearsAndPinkForAFailedRun()
    {
        Color Tint(double rate, bool cleared) =>
            Content(new PerformanceSummary { PlayingSkill = rate, ClearFlag = cleared }).RaysTint;

        Assert.Equal(NeonPalette.ResultRaysGold, Tint(88, true));
        foreach (var rate in new[] { 97.0, 75.0, 66.0, 20.0 })
            Assert.Equal(NeonPalette.ResultRaysBlue, Tint(rate, true));
        foreach (var rate in new[] { 97.0, 88.0, 20.0 })
            Assert.Equal(NeonPalette.ResultRaysPink, Tint(rate, false));
    }

    public static TheoryData<ResultSaveState, bool, int> NoticeCases() => new()
    {
        // state, new record, expected NeonResultNotice
        { ResultSaveState.NotStarted, false, (int)NeonResultNotice.None },
        { ResultSaveState.NotStarted, true, (int)NeonResultNotice.None },
        { ResultSaveState.Saving, false, (int)NeonResultNotice.Saving },
        { ResultSaveState.Saving, true, (int)NeonResultNotice.Saving },
        { ResultSaveState.Saved, false, (int)NeonResultNotice.None },
        { ResultSaveState.Saved, true, (int)NeonResultNotice.NewRecord },
        { ResultSaveState.Failed, false, (int)NeonResultNotice.SaveError },
        { ResultSaveState.Failed, true, (int)NeonResultNotice.SaveError }
    };

    [Theory]
    [MemberData(nameof(NoticeCases))]
    public void Notice_EverySaveState_ShouldShowTheFirstThatApplies(
        ResultSaveState state, bool newRecord, int expected)
    {
        var content = Content(
            SavedRun(score: 500_000), previous: newRecord ? new SongScore() : null);

        Assert.Equal(newRecord, content.NewRecord);
        Assert.Equal((NeonResultNotice)expected, content.Notice(state));
    }

    [Fact]
    public void Notice_FailedRunOrAutoPlay_ShouldNotClaimANewRecord()
    {
        var failed = Content(SavedRun(score: 900_000, cleared: false), previous: new SongScore());
        var autoPlay = Content(SavedRun(score: 900_000, autoPlay: true), previous: new SongScore());

        foreach (var content in new[] { failed, autoPlay })
        {
            Assert.False(content.NewRecord);
            Assert.Equal(NeonResultNotice.None, content.Notice(ResultSaveState.Saved));
            Assert.Equal(NeonResultNotice.None, content.Notice(ResultSaveState.NotStarted));
        }
        // A failed run is still saved, so it can still report a save problem.
        Assert.Equal(NeonResultNotice.SaveError, failed.Notice(ResultSaveState.Failed));
    }

    [Fact]
    public void Notice_SaveErrorThenSuccessfulRetry_ShouldShowTheNewRecordWithoutRebuilding()
    {
        var content = Content(SavedRun(score: 500_000), previous: new SongScore());

        var seen = new[]
        {
            ResultSaveState.Saving, ResultSaveState.Failed, ResultSaveState.Saving, ResultSaveState.Saved
        }.Select(content.Notice);

        Assert.Equal(
            new[]
            {
                NeonResultNotice.Saving, NeonResultNotice.SaveError,
                NeonResultNotice.Saving, NeonResultNotice.NewRecord
            },
            seen);
    }

    [Fact]
    public void RetryHint_ShouldBeTheModelsOwnGuidance()
    {
        Assert.Equal(
            ResultScreenModel.FormatSaveGuidance(new ResultSavePresentation(ResultSaveState.Failed)),
            NeonResultContent.RetryHint);
        Assert.NotEmpty(NeonResultContent.RetryHint);
    }

    [Fact]
    public void Create_FullRun_ShouldShareAllNotesWithOneDecimal()
    {
        var content = Content(new PerformanceSummary
        {
            TotalNotes = 1186,
            PerfectCount = 1086,
            GreatCount = 66,
            GoodCount = 24,
            PoorCount = 6,
            MissCount = 4
        });

        Assert.Equal(
            new[] { "PERFECT", "GREAT", "GOOD", "POOR", "MISS" }, content.Judgments.Select(row => row.Label));
        Assert.Equal(new[] { "1,086", "66", "24", "6", "4" }, content.Judgments.Select(row => row.Count));
        Assert.Equal(
            new[] { "91.6%", "5.6%", "2.0%", "0.5%", "0.3%" }, content.Judgments.Select(row => row.Percent));
        Assert.Equal(1086d / 1186, content.Judgments[0].Share, 12);
        Assert.Equal(1.0, content.Judgments.Sum(row => row.Share), 12);
    }

    [Fact]
    public void Create_FailedRun_ShouldShareAllNotesNotOnlyTheJudgedOnes()
    {
        var content = Content(new PerformanceSummary
        {
            ClearFlag = false,
            TotalNotes = 1186,
            PerfectCount = 355,
            GreatCount = 90,
            GoodCount = 63,
            PoorCount = 54,
            MissCount = 92
        });

        Assert.Equal("29.9%", content.Judgments[0].Percent);
        Assert.True(content.Judgments.Sum(row => row.Share) < 1.0);
        Assert.Equal("1,186", content.Notes);
    }

    [Fact]
    public void Create_NoNotes_ShouldShowZeroSharesWithoutDividingByZero()
    {
        var content = Content(new PerformanceSummary());

        Assert.All(content.Judgments, row =>
        {
            Assert.Equal("0.0%", row.Percent);
            Assert.Equal(0, row.Share);
            Assert.Equal("0", row.Count);
        });
        Assert.Equal("0", content.Notes);
    }

    [Theory]
    [InlineData(1, 16, "6.3%")] // 6.25 rounds away from zero
    [InlineData(23, 80, "28.8%")] // a tie that dividing before multiplying would lose
    [InlineData(41, 80, "51.3%")]
    [InlineData(2, 3, "66.7%")]
    [InlineData(1, 3, "33.3%")]
    [InlineData(16, 16, "100.0%")]
    public void Create_Percentage_ShouldRoundToOneDecimal(int perfect, int total, string expected)
    {
        var content = Content(new PerformanceSummary { TotalNotes = total, PerfectCount = perfect });

        Assert.Equal(expected, content.Judgments[0].Percent);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(965_820, "965,820")]
    [InlineData(1_000_000, "1,000,000")]
    [InlineData(9_999_999, "9,999,999")]
    [InlineData(int.MaxValue, "9,999,999")]
    [InlineData(-5, "0")]
    public void Create_Score_ShouldHaveSeparatorsAndNoLeadingZeros(int score, string expected)
    {
        Assert.Equal(expected, Content(new PerformanceSummary { Score = score }).Score);
    }

    [Fact]
    public void Create_Facts_ShouldHaveSeparatorsAboveOneThousandAndTheRunsSkill()
    {
        var content = Content(new PerformanceSummary
        {
            MaxCombo = 1186,
            TotalNotes = 1200,
            PlayingSkill = 90.53,
            GameSkill = 133.084
        });

        Assert.Equal("1,186", content.MaxCombo);
        Assert.Equal("1,200", content.Notes);
        Assert.Equal("133.08", content.Skill);
        Assert.Equal("90.53%", content.Rate);
    }

    [Fact]
    public void Create_Numbers_ShouldNotFollowTheCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var content = Content(new PerformanceSummary
            {
                Score = 965_820,
                TotalNotes = 1000,
                PerfectCount = 995,
                AverageHitTimingMs = 1200
            });

            Assert.Equal("965,820", content.Score);
            Assert.Equal("99.5%", content.Judgments[0].Percent);
            Assert.Equal("AVG +1200 ms", content.Timing!.Average);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(5, 0, -20.0, 1.0, "AVG -20 ms")]
    [InlineData(0, 7, 14.0, 0.0, "AVG +14 ms")]
    [InlineData(95, 71, -3.6, 95.0 / 166, "AVG -4 ms")]
    [InlineData(1, 1, 0.4, 0.5, "AVG 0 ms")]
    [InlineData(0, 0, 0.0, 0.5, "AVG 0 ms")] // every hit exactly on time
    public void Create_Timing_ShouldSplitByFastAndSlowAndSignTheAverage(
        int fast, int slow, double average, double fastShare, string text)
    {
        var strip = Content(new PerformanceSummary
        {
            FastCount = fast,
            SlowCount = slow,
            AverageHitTimingMs = average
        }).Timing;

        Assert.NotNull(strip);
        Assert.Equal(fast.ToString(CultureInfo.InvariantCulture), strip!.Fast);
        Assert.Equal(slow.ToString(CultureInfo.InvariantCulture), strip.Slow);
        Assert.Equal(fastShare, strip.FastShare, 12);
        Assert.Equal(text, strip.Average);
    }

    [Fact]
    public void Create_TimingCountsAboveOneThousand_ShouldHaveSeparators()
    {
        var strip = Content(new PerformanceSummary
        {
            FastCount = 1200,
            SlowCount = 3400,
            AverageHitTimingMs = 5
        }).Timing!;

        Assert.Equal("1,200", strip.Fast);
        Assert.Equal("3,400", strip.Slow);
    }

    [Fact]
    public void Create_NoPlayerHits_ShouldHideTheTimingStrip()
    {
        Assert.Null(Content(new PerformanceSummary { TotalNotes = 10, MissCount = 10 }).Timing);
    }

    [Theory]
    [InlineData(12.0, "AVG +12 ms", 0.0)]
    [InlineData(-15.0, "AVG -15 ms", 1.0)]
    public void Create_SimulatedRunWithAKnownOffset_ShouldShowIt(double offsetMs, string average, double fastShare)
    {
        var chart = new ParsedChart("offset.dtx") { DurationMs = 8000 };
        for (int i = 0; i < 6; i++)
            chart.Notes.Add(new Note { LaneIndex = 3, Channel = 0x12, TimeMs = 1000 * (i + 1) });
        using var drummer = new MidiDrummer(chart);
        drummer.PlayChart(offsetMs).Run();
        var summary = drummer.Rules.BuildSummary(
            CompletionReason.SongComplete, new PlaybackModifiers(100, 0), 78, 33);

        var content = Content(summary);

        Assert.Equal(average, content.Timing!.Average);
        Assert.Equal(fastShare, content.Timing.FastShare);
        Assert.Equal(fastShare > 0 ? "6" : "0", content.Timing.Fast);
        Assert.Equal(fastShare > 0 ? "0" : "6", content.Timing.Slow);
        Assert.Equal("100.0%", content.Judgments[0].Percent);
    }

    [Theory]
    [InlineData(100, 0, "")]
    [InlineData(125, 0, "PLAY 1.25x · PITCH 0 st")]
    [InlineData(100, 2, "PLAY 1.00x · PITCH +2 st")]
    [InlineData(75, -3, "PLAY 0.75x · PITCH -3 st")]
    public void Create_PlaybackProfile_ShouldShowOnlyOffTheDefault(int speed, int pitch, string expected)
    {
        var content = Content(new PerformanceSummary { PlaySpeedPercent = speed, PitchSemitones = pitch });

        Assert.Equal(expected, content.PlaybackProfile);
    }

    [Theory]
    [InlineData("basic", 0, "BASIC")]
    [InlineData("extreme", 3, "EXTREME")]
    [InlineData("Ghost Notes ++", 4, "Ghost Notes ++")]
    public void Create_Badge_ShouldKeepTheChartsOwnNameAndTier(string label, int difficultyLevel, string name)
    {
        var chart = new SongChart
        {
            FilePath = "drum.dtx",
            HasDrumChart = true,
            DrumLevel = 735,
            DifficultyLevel = difficultyLevel + 1,
            DifficultyLabel = label
        };

        var content = Content(new PerformanceSummary(), chart: chart);

        Assert.True(content.HasChart);
        Assert.Equal(name, content.DifficultyName);
        Assert.Equal(difficultyLevel, content.Tier);
        Assert.Equal("7.35", content.Level);
    }

    [Fact]
    public void Create_LongDifficultyName_ShouldKeepTheWholeLevel()
    {
        var name = new string('L', 80);
        var chart = new SongChart
        {
            FilePath = "drum.dtx",
            HasDrumChart = true,
            DrumLevel = 360,
            DifficultyLevel = 2,
            DifficultyLabel = name
        };

        var content = Content(new PerformanceSummary(), chart: chart);

        Assert.Equal(name, content.DifficultyName);
        Assert.Equal("3.60", content.Level);
    }

    [Fact]
    public void Create_NoChart_ShouldHaveNoBadge()
    {
        var content = Content(new PerformanceSummary());

        Assert.False(content.HasChart);
        Assert.Equal(string.Empty, content.DifficultyName);
        Assert.Equal(string.Empty, content.Level);
    }

    [Fact]
    public void Create_SongAndPlayer_ShouldEachBeOneLine()
    {
        var node = Node("A title\r\nover\ttwo  lines", " The\nArtist ");

        var content = Content(new PerformanceSummary(), node: node, playerName: "  Mr\nDrum ");

        Assert.Equal("A title over two lines", content.Title);
        Assert.Equal("The Artist", content.Artist);
        Assert.Equal("Mr Drum", content.PlayerName);
    }

    [Fact]
    public void Create_Jacket_ShouldTryTheSongsPictureThenTheDefaultOnce()
    {
        var withPicture = new SongChart { FilePath = "/songs/a/drum.dtx", PreviewImage = "jacket.png" };
        var without = new SongChart { FilePath = "/songs/a/drum.dtx" };

        var first = Content(new PerformanceSummary(), chart: withPicture);
        var second = Content(new PerformanceSummary(), chart: without);

        Assert.Equal(2, first.JacketPaths.Count);
        Assert.EndsWith("jacket.png", first.JacketPaths[0]);
        Assert.Equal(TexturePath.ResultDefaultPreview, first.JacketPaths[1]);
        Assert.Equal(new[] { TexturePath.ResultDefaultPreview }, second.JacketPaths);
    }

    private static PerformanceSummary SavedRun(int score, bool cleared = true, bool autoPlay = false) => new()
    {
        RunId = Guid.NewGuid(),
        Score = score,
        ClearFlag = cleared,
        UsedAutoPlay = autoPlay,
        CompletionReason = cleared ? CompletionReason.SongComplete : CompletionReason.PlayerFailed
    };

    private static NeonResultContent Content(
        PerformanceSummary summary, SongScore? previous = null, SongChart? chart = null,
        SongListNode? node = null, string playerName = "GUEST")
    {
        var model = ResultScreenModel.Create(summary, node, 0, chart, previous);
        return NeonResultContent.Create(model, chart, playerName);
    }

    private static SongListNode Node(string title, string artist)
    {
        var song = new SongEntity { Title = title, Artist = artist, Charts = new List<SongChart>() };
        return new SongListNode { Type = NodeType.Score, Title = title, DatabaseSong = song };
    }
}
