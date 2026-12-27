using System.Globalization;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Result;

[Trait("Category", "Unit")]
public class ResultScreenModelTests
{
    [Fact]
    public void Create_ShouldExposeFrozenPlaybackProfileAndSpeedScopedBucket()
    {
        var summary = new PerformanceSummary
        {
            PlaySpeedPercent = 75,
            PitchSemitones = 3
        };

        var model = ResultScreenModel.Create(summary, null, 0, null, null);

        Assert.Equal("PLAY 0.75x · PITCH +3 st", model.PlaybackProfileText);
        Assert.Equal("SCORE BUCKET: 0.75x · ALL PITCHES", model.ScoreBucketText);
    }

    [Theory]
    [InlineData(11.6, 3, 9, "TIMING: AVG +12 ms (FAST 3 / SLOW 9)")]
    [InlineData(-12.5, 20, 2, "TIMING: AVG -13 ms (FAST 20 / SLOW 2)")]
    [InlineData(-0.4, 5, 5, "TIMING: AVG 0 ms (FAST 5 / SLOW 5)")]
    public void Create_ShouldShowRoundedAverageHitTimingWithFastSlowCounts(
        double averageMs, int fast, int slow, string expected)
    {
        var summary = new PerformanceSummary { AverageHitTimingMs = averageMs, FastCount = fast, SlowCount = slow };

        Assert.Equal(expected, ResultScreenModel.Create(summary, null, 0, null, null).HitTimingText);
    }

    [Fact]
    public void Create_WithoutPlayerHits_ShouldLeaveHitTimingEmpty()
    {
        Assert.Equal(string.Empty, ResultScreenModel.Create(new PerformanceSummary(), null, 0, null, null).HitTimingText);
    }

    [Fact]
    public void Create_PlaybackLabels_ShouldRemainInvariantUnderDecimalCommaCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var model = ResultScreenModel.Create(
                new PerformanceSummary
                {
                    PlaySpeedPercent = 75,
                    PitchSemitones = 3
                },
                null,
                0,
                null,
                null);

            Assert.Equal("PLAY 0.75x · PITCH +3 st", model.PlaybackProfileText);
            Assert.Equal("SCORE BUCKET: 0.75x · ALL PITCHES", model.ScoreBucketText);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Theory]
    [InlineData(ResultSaveState.NotStarted, "SCORE SAVE: NOT STARTED")]
    [InlineData(ResultSaveState.Saving, "SCORE SAVE: SAVING…")]
    [InlineData(ResultSaveState.Saved, "SCORE SAVE: SAVED")]
    [InlineData(ResultSaveState.Failed, "SCORE SAVE: FAILED")]
    public void SetSavePresentation_ShouldExposeStableStatusText(
        ResultSaveState state,
        string expectedStatus)
    {
        var model = ResultScreenModel.Create(Summary(), null, 0, null, null);

        model.SetSavePresentation(new ResultSavePresentation(state));

        Assert.Equal(state, model.SavePresentation.State);
        Assert.Equal(expectedStatus, model.SaveStatusText);
    }

    [Fact]
    public void SetSavePresentation_FailedWithError_ShouldExposeRetryGuidanceAndErrorText()
    {
        var model = ResultScreenModel.Create(Summary(), null, 0, null, null);

        model.SetSavePresentation(new ResultSavePresentation(
            ResultSaveState.Failed,
            "database busy"));

        Assert.Equal(
            "PRESS ENTER TO RETRY · BACK TO LEAVE WITHOUT SAVING",
            model.SaveGuidanceText);
        Assert.Equal("database busy", model.SaveErrorText);
    }

    [Fact]
    public void SetSavePresentation_FailedAfterTheScoreWasStored_ShouldNotSayItGetsLost()
    {
        var model = ResultScreenModel.Create(Summary(), null, 0, null, null);

        model.SetSavePresentation(new ResultSavePresentation(
            ResultSaveState.Failed, "song list not refreshed", Stored: true));

        Assert.Equal("PRESS ENTER TO RETRY · BACK TO LEAVE", model.SaveGuidanceText);
    }

    [Fact]
    public void SetSavePresentation_FailedWithLongError_ShouldTruncateWithMarker()
    {
        var model = ResultScreenModel.Create(Summary(), null, 0, null, null);
        var longError = new string('x', 200);

        model.SetSavePresentation(new ResultSavePresentation(
            ResultSaveState.Failed,
            longError));

        // Plain "..." — the shipped NotoSerifJP fonts have no U+2026 glyph.
        Assert.Equal(new string('x', 64) + "...", model.SaveErrorText);
    }

    [Fact]
    public void SetSavePresentation_FailedWithMultilineError_ShouldCollapseWhitespace()
    {
        var model = ResultScreenModel.Create(Summary(), null, 0, null, null);

        model.SetSavePresentation(new ResultSavePresentation(
            ResultSaveState.Failed,
            "disk full\r\nsee log\tfor details"));

        Assert.Equal("disk full  see log for details", model.SaveErrorText);
    }

    [Fact]
    public void SetSavePresentation_FailedWithSurrogateAtCut_ShouldNotSplitPair()
    {
        var model = ResultScreenModel.Create(Summary(), null, 0, null, null);
        // 63 chars + astral char (surrogate pair) + tail: the cap must not
        // slice the pair in half.
        var error = new string('x', 63) + "😀" + new string('y', 100);

        model.SetSavePresentation(new ResultSavePresentation(
            ResultSaveState.Failed,
            error));

        Assert.Equal(new string('x', 63) + "...", model.SaveErrorText);
    }

    [Fact]
    public void SetSavePresentation_NonFailure_ShouldClearPreviousGuidance()
    {
        var model = ResultScreenModel.Create(
            Summary(),
            null,
            0,
            null,
            null,
            new ResultSavePresentation(ResultSaveState.Failed, "database busy"));

        model.SetSavePresentation(new ResultSavePresentation(ResultSaveState.Saving));

        Assert.Equal(string.Empty, model.SaveGuidanceText);
        Assert.Equal(string.Empty, model.SaveErrorText);
    }

    [Theory]
    [InlineData(100.00, SongRank.SS, "SS")]
    [InlineData(95.00, SongRank.SS, "SS")]
    [InlineData(94.995, SongRank.SS, "SS")]
    [InlineData(94.99, SongRank.S, "S")]
    [InlineData(80.00, SongRank.S, "S")]
    [InlineData(79.995, SongRank.S, "S")]
    [InlineData(79.99, SongRank.A, "A")]
    [InlineData(77.00, SongRank.A, "A")]
    [InlineData(73.00, SongRank.A, "A")]
    [InlineData(72.995, SongRank.A, "A")]
    [InlineData(72.99, SongRank.B, "B")]
    [InlineData(63.00, SongRank.B, "B")]
    [InlineData(62.99, SongRank.C, "C")]
    [InlineData(53.00, SongRank.C, "C")]
    [InlineData(52.99, SongRank.D, "D")]
    [InlineData(45.00, SongRank.D, "D")]
    [InlineData(44.99, SongRank.E, "E")]
    [InlineData(0.00, SongRank.E, "E")]
    public void Create_ShouldComputeNXRankFromPlayingSkill(double skill, SongRank expectedRank, string expectedLabel)
    {
        var model = ResultScreenModel.Create(
            Summary(playingSkill: skill, totalNotes: 100),
            selectedSong: null,
            selectedDifficulty: 0,
            chart: null,
            previousScore: null);

        Assert.Equal(expectedRank, model.Rank);
        Assert.Equal(expectedLabel, model.RankLabel);
        Assert.Equal(SongScore.RankString(SongScore.ComputeRank(skill)), model.RankLabel);
    }

    [Fact]
    public void Create_CalculatedSkillJustBelowFortyFive_ShouldShowE()
    {
        var skill = SongScore.CalculatePlayingSkill(1000, 0, 997, 673);
        Assert.Equal(44.99, skill, 2);
        var model = ResultScreenModel.Create(Summary(playingSkill: skill), null, 0, null, null);

        Assert.Equal(SongRank.E, model.Rank);
        Assert.Equal("E", model.RankLabel);
    }

    [Fact]
    public void Create_MidpointGameSkill_ShouldMatchSongSelectText()
    {
        var model = ResultScreenModel.Create(Summary(gameSkill: 0.345), null, 0, null, null);
        var score = new SongScore { HighSkill = 0.345, PlayCount = 1 };

        Assert.Equal("0.35", model.GameSkillText);
        Assert.Equal(model.GameSkillText, SongStatusPanel.ResolveHighSkillText(score));
    }

    [Fact]
    public void Create_AllPerfect_ShouldSelectExcellentPlate()
    {
        var model = ResultScreenModel.Create(
            Summary(perfect: 100, totalNotes: 100, clear: true),
            null,
            0,
            null,
            null);

        Assert.Equal(ResultPlateKind.Excellent, model.PlateKind);
    }

    [Fact]
    public void Create_ClearNoPoorNoMiss_ShouldSelectFullComboPlate()
    {
        var model = ResultScreenModel.Create(
            Summary(perfect: 90, great: 10, totalNotes: 100, poor: 0, miss: 0, clear: true),
            null,
            0,
            null,
            null);

        Assert.Equal(ResultPlateKind.FullCombo, model.PlateKind);
    }

    [Fact]
    public void Create_PerfectCountAboveTotal_ShouldNotSelectExcellentPlate()
    {
        var model = ResultScreenModel.Create(
            Summary(perfect: 101, totalNotes: 100, clear: true),
            null,
            0,
            null,
            null);

        Assert.Equal(ResultPlateKind.FullCombo, model.PlateKind);
    }

    [Fact]
    public void Create_ClearWithMiss_ShouldSelectStageClearedPlate()
    {
        var model = ResultScreenModel.Create(
            Summary(perfect: 90, great: 9, miss: 1, totalNotes: 100, clear: true),
            null,
            0,
            null,
            null);

        Assert.Equal(ResultPlateKind.StageCleared, model.PlateKind);
    }

    [Fact]
    public void Create_NotClear_ShouldSelectFailedPlate()
    {
        var model = ResultScreenModel.Create(
            Summary(perfect: 20, miss: 80, totalNotes: 100, clear: false),
            null,
            0,
            null,
            null);

        Assert.Equal(ResultPlateKind.Failed, model.PlateKind);
    }

    // HPA-734 fix round 1: a failed run always gets the Failed plate — even an
    // all-perfect one — so the failed audio rule holds by construction.
    [Fact]
    public void Create_FailedAllPerfectRun_ShouldSelectFailedPlate()
    {
        var model = ResultScreenModel.Create(
            Summary(perfect: 100, totalNotes: 100, clear: false, completionReason: CompletionReason.PlayerFailed),
            null,
            0,
            null,
            null);

        Assert.Equal(ResultPlateKind.Failed, model.PlateKind);
    }

    [Fact]
    public void Create_ShouldFormatCoreValues()
    {
        var model = ResultScreenModel.Create(
            Summary(
                score: 123456,
                maxCombo: 87,
                perfect: 70,
                great: 20,
                good: 5,
                poor: 3,
                miss: 2,
                totalNotes: 100,
                playingSkill: 76.543,
                gameSkill: 133.456,
                level: 78,
                levelDec: 33),
            null,
            0,
            null,
            null);

        Assert.Equal("0123456", model.ScoreText);
        Assert.Equal("87", model.MaxComboText);
        Assert.Equal("70", model.PerfectCountText);
        Assert.Equal("70%", model.PerfectPercentText);
        Assert.Equal("20", model.GreatCountText);
        Assert.Equal("20%", model.GreatPercentText);
        Assert.Equal("5", model.GoodCountText);
        Assert.Equal("5%", model.GoodPercentText);
        Assert.Equal("3", model.PoorCountText);
        Assert.Equal("3%", model.PoorPercentText);
        Assert.Equal("2", model.MissCountText);
        Assert.Equal("2%", model.MissPercentText);
        Assert.Equal("87%", model.MaxComboPercentText);
        Assert.Equal("76.54", model.PlayingSkillText);
        Assert.Equal("133.46", model.GameSkillText);
        Assert.Equal("8.13", model.ChartLevelText);
    }

    [Fact]
    public void Create_NegativeValues_ShouldFormatAsZero()
    {
        var model = ResultScreenModel.Create(
            Summary(
                score: -1,
                maxCombo: -1,
                perfect: -1,
                great: -1,
                good: -1,
                poor: -1,
                miss: -1,
                totalNotes: 100,
                playingSkill: -1.0,
                gameSkill: -1.0),
            null,
            0,
            null,
            null);

        Assert.Equal("0000000", model.ScoreText);
        Assert.Equal("0", model.MaxComboText);
        Assert.Equal("0", model.PerfectCountText);
        Assert.Equal("0%", model.PerfectPercentText);
        Assert.Equal("0.00", model.PlayingSkillText);
        Assert.Equal("0.00", model.GameSkillText);
    }

    [Fact]
    public void Create_NoTotalNotes_ShouldFormatZeroPercents()
    {
        var model = ResultScreenModel.Create(
            Summary(perfect: 1, great: 1, totalNotes: 0),
            null,
            0,
            null,
            null);

        Assert.Equal("0%", model.PerfectPercentText);
        Assert.Equal("0%", model.GreatPercentText);
        Assert.Equal("0%", model.MaxComboPercentText);
    }

    [Fact]
    public void Create_WithSongAndChart_ShouldUseMetadataAndPreviewPath()
    {
        var chartDirectory = Path.Combine(Path.GetTempPath(), "dtx-result-test");
        var chart = new SongChart
        {
            FilePath = Path.Combine(chartDirectory, "chart.dtx"),
            PreviewImage = "jacket.png",
            DrumLevel = 80,
            DrumLevelDec = 50
        };
        var song = new SongListNode
        {
            Title = "Fallback Title",
            DatabaseSong = new SongEntity { Title = "Song Title", Artist = "Song Artist" },
            DatabaseChart = chart
        };

        var model = ResultScreenModel.Create(Summary(), song, 0, chart, null);

        Assert.Equal("Song Title", model.Title);
        Assert.Equal("Song Artist", model.Artist);
        Assert.Equal(Path.Combine(chartDirectory, "jacket.png"), model.PreviewImagePath);
        Assert.Equal("8.50", model.ChartLevelText);
    }

    [Fact]
    public void Create_WithBackslashPreviewImage_ShouldNormalizeRelativePreviewPath()
    {
        var chartDirectory = Path.Combine(Path.GetTempPath(), "dtx-result-test");
        var chart = new SongChart
        {
            FilePath = Path.Combine(chartDirectory, "chart.dtx"),
            PreviewImage = @"Graphics\jacket.png"
        };

        var model = ResultScreenModel.Create(Summary(), null, 0, chart, null);

        Assert.Equal(Path.Combine(chartDirectory, "Graphics", "jacket.png"), model.PreviewImagePath);
    }

    [Fact]
    public void Create_WithoutPreviewImage_ShouldUseDefaultPreview()
    {
        var model = ResultScreenModel.Create(Summary(), null, 0, null, null);

        Assert.Equal(TexturePath.ResultDefaultPreview, model.PreviewImagePath);
    }

    [Fact]
    public void Create_WithRootedPreviewImage_ShouldKeepPreviewPath()
    {
        var rootedPath = Path.Combine(Path.GetTempPath(), "rooted-jacket.png");
        var chart = new SongChart
        {
            FilePath = Path.Combine(Path.GetTempPath(), "chart.dtx"),
            PreviewImage = rootedPath
        };

        var model = ResultScreenModel.Create(Summary(), null, 0, chart, null);

        Assert.Equal(rootedPath, model.PreviewImagePath);
    }

    [Fact]
    public void Create_WithoutSongMetadata_ShouldUseStableFallbacks()
    {
        var model = ResultScreenModel.Create(Summary(), new SongListNode(), 0, null, null);

        Assert.Equal("Unknown Song", model.Title);
        Assert.Equal("Unknown Artist", model.Artist);
        Assert.Equal("--", model.ChartLevelText);
    }

    [Fact]
    public void Create_WithNodeTitleOnly_ShouldUseNodeTitleAndArtistFallback()
    {
        var model = ResultScreenModel.Create(
            Summary(),
            new SongListNode { Title = "Node Title" },
            0,
            null,
            null);

        Assert.Equal("Node Title", model.Title);
        Assert.Equal("Unknown Artist", model.Artist);
    }

    [Fact]
    public void Create_WithNoPreviousScore_ShouldNotDetectNewRecord()
    {
        var model = ResultScreenModel.Create(
            Summary(score: 1, gameSkill: 1.0),
            null,
            0,
            null,
            previousScore: null);

        Assert.False(model.NewRecord);
    }

    [Fact]
    public void Create_WithUnplayedPreviousScoreAndZeroResult_ShouldNotDetectNewRecord()
    {
        var previous = new SongScore
        {
            PlayCount = 0,
            BestScore = 9999999,
            HighSkill = 999.0
        };

        var model = ResultScreenModel.Create(
            Summary(score: 0, gameSkill: 0.0),
            null,
            0,
            null,
            previous);

        Assert.False(model.NewRecord);
    }

    [Theory]
    [InlineData(1, 0.0)]
    [InlineData(0, 1.0)]
    public void Create_WithUnplayedPreviousScoreAndPositiveResult_ShouldDetectNewRecord(int score, double gameSkill)
    {
        var previous = new SongScore
        {
            PlayCount = 0,
            BestScore = 9999999,
            HighSkill = 999.0
        };

        var model = ResultScreenModel.Create(
            Summary(score: score, gameSkill: gameSkill),
            null,
            0,
            null,
            previous);

        Assert.True(model.NewRecord);
    }

    [Fact]
    public void Create_WithPreviousScore_ShouldDetectNewRecord()
    {
        var previous = new SongScore
        {
            PlayCount = 4,
            BestScore = 500000,
            HighSkill = 90.0
        };

        var model = ResultScreenModel.Create(
            Summary(score: 500001, gameSkill: 89.0),
            null,
            0,
            null,
            previous);

        Assert.True(model.NewRecord);
    }

    [Fact]
    public void Create_WithPreviousHighSkill_ShouldDetectNewRecord()
    {
        var previous = new SongScore
        {
            PlayCount = 4,
            BestScore = 500000,
            HighSkill = 90.0
        };

        var model = ResultScreenModel.Create(
            Summary(score: 500000, gameSkill: 90.01),
            null,
            0,
            null,
            previous);

        Assert.True(model.NewRecord);
    }

    [Fact]
    public void Create_WithPreviousBetterScoreAndSkill_ShouldNotMarkNewRecord()
    {
        var previous = new SongScore
        {
            PlayCount = 4,
            BestScore = 900000,
            HighSkill = 200.0
        };

        var model = ResultScreenModel.Create(
            Summary(score: 800000, gameSkill: 199.0),
            null,
            0,
            null,
            previous);

        Assert.False(model.NewRecord);
    }

    [Fact]
    public void Create_RunLessAccurateThanImportedNxBest_ShouldNotMarkNewRecord()
    {
        // NX scored its best run 958247 with its own formula. Stored on that scale, any
        // fair CX run outscored it and showed NEW RECORD. The import now stores CX's score.
        var nx = NxScoreIniParser.Parse(
            Path.Combine(AppContext.BaseDirectory, "TestData", "NxScores", "mas.dtx.score.ini"))!;
        var previous = new SongScore
        {
            PlayCount = nx.PlayCount,
            BestScore = nx.BestScore,
            HighSkill = nx.HighSkill
        };
        var worseRun = ScoreManager.CalculateScore(2575, perfect: 2250, great: 300, good: 20);
        Assert.True(worseRun > 958247);

        var model = ResultScreenModel.Create(
            Summary(score: worseRun, gameSkill: nx.HighSkill - 1.0),
            null,
            0,
            null,
            previous);

        Assert.False(model.NewRecord);
    }

    [Fact]
    public void Create_WithAutoPlayRunBeatingPreviousScore_ShouldNotMarkNewRecord()
    {
        var previous = new SongScore
        {
            PlayCount = 4,
            BestScore = 500000,
            HighSkill = 90.0
        };

        var model = ResultScreenModel.Create(
            Summary(score: 900000, gameSkill: 100.0, usedAutoPlay: true),
            null,
            0,
            null,
            previous);

        Assert.False(model.NewRecord);
    }

    // HPA-734: a failed run is never a NEW RECORD, even when it beats every
    // stored best — the badge follows the save rule, which ignores failures.
    [Fact]
    public void Create_FailedRunBeatingStoredBest_ShouldNotDetectNewRecord()
    {
        var previous = new SongScore
        {
            PlayCount = 4,
            BestScore = 500000,
            HighSkill = 90.0
        };

        var model = ResultScreenModel.Create(
            Summary(
                score: 900000,
                gameSkill: 100.0,
                clear: false,
                completionReason: CompletionReason.PlayerFailed),
            null,
            0,
            null,
            previous);

        Assert.False(model.NewRecord);
    }

    [Fact]
    public void Create_FailedFirstPlay_ShouldNotDetectNewRecord()
    {
        var previous = new SongScore { PlayCount = 0 };

        var model = ResultScreenModel.Create(
            Summary(
                score: 1000,
                gameSkill: 5.0,
                clear: false,
                completionReason: CompletionReason.PlayerFailed),
            null,
            0,
            null,
            previous);

        Assert.False(model.NewRecord);
    }

    [Theory]
    [InlineData(0, 0, "--")]
    [InlineData(-1, 0, "--")]
    [InlineData(120, 0, "1.20")]
    [InlineData(100, 0, "1.00")]
    [InlineData(78, 33, "8.13")]
    [InlineData(50, 0, "5.00")]
    [InlineData(55, 50, "6.00")]
    [InlineData(10, 99, "1.99")]
    [InlineData(99, 99, "10.89")]
    [InlineData(1, 0, "0.10")]
    [InlineData(50, -1, "5.00")]
    public void FormatLevel_ShouldHandleBothEncodingSchemes(int level, int levelDec, string expected)
    {
        Assert.Equal(expected, ResultScreenModel.FormatLevel(level, levelDec));
    }

    [Fact]
    public void Create_WithWindowsAbsolutePathPreview_ShouldKeepPreviewPath()
    {
        var chart = new SongChart
        {
            FilePath = "/some/chart.dtx",
            PreviewImage = @"C:\Jackets\art.png"
        };

        var model = ResultScreenModel.Create(Summary(), null, 0, chart, null);

        // On any OS, a Windows-style absolute path (C:\...) should be detected as rooted
        Assert.Equal(@"C:\Jackets\art.png".Replace('\\', Path.DirectorySeparatorChar), model.PreviewImagePath);
    }

    [Fact]
    public void FormatPercent_MidpointValue_ShouldRoundAwayFromZero()
    {
        // 1/8 = 12.5% → MidpointRounding.AwayFromZero → 13%
        Assert.Equal("13%", ResultScreenModel.FormatPercent(1, 8));
    }

    [Fact]
    public void FormatPercent_ValueExceeds100Percent_ShouldClampTo100()
    {
        // 150 out of 100 notes = 150%, clamped to 100%
        Assert.Equal("100%", ResultScreenModel.FormatPercent(150, 100));
    }

    [Fact]
    public void FormatScore_AboveUpperClamp_ShouldClampTo9999999()
    {
        Assert.Equal("9999999", ResultScreenModel.FormatScore(10_000_000));
    }

    private static PerformanceSummary Summary(
        int score = 0,
        int maxCombo = 0,
        bool clear = true,
        int perfect = 0,
        int great = 0,
        int good = 0,
        int poor = 0,
        int miss = 0,
        int totalNotes = 0,
        double playingSkill = 0.0,
        double gameSkill = 0.0,
        int level = 0,
        int levelDec = 0,
        bool usedAutoPlay = false,
        CompletionReason completionReason = CompletionReason.SongComplete)
    {
        return new PerformanceSummary
        {
            // Genuine completed run identity so IsSavable holds unless the
            // test opts into an assisted run via usedAutoPlay.
            RunId = Guid.NewGuid(),
            CompletionReason = completionReason,
            UsedAutoPlay = usedAutoPlay,
            Score = score,
            MaxCombo = maxCombo,
            ClearFlag = clear,
            PerfectCount = perfect,
            GreatCount = great,
            GoodCount = good,
            PoorCount = poor,
            MissCount = miss,
            TotalNotes = totalNotes,
            PlayingSkill = playingSkill,
            GameSkill = gameSkill,
            ChartLevel = level,
            ChartLevelDec = levelDec
        };
    }

    // HPA-732: the result screen shows the same badge tier as the performance
    // stage — SongChartHelper.GetBadgeTier on the actual resolved chart, never a
    // cursor-derived slot label.

    [Theory]
    [InlineData("MASTER", "MASTER")]
    [InlineData("basic", "BASIC")]
    [InlineData("advanced", "ADVANCED")]
    public void Create_WithResolvedChartTierLabel_ShouldShowNormalizedTier(
        string chartLabel, string expected)
    {
        var chart = new SongChart { DifficultyLabel = chartLabel };

        var model = ResultScreenModel.Create(Summary(), null, 0, chart, null);

        Assert.Equal(expected, model.DifficultyLabelText);
    }

    [Theory]
    [InlineData("My Special Chart")] // custom authored name is not a badge tier
    [InlineData("")]                  // real unnamed chart -> DTX
    [InlineData("   ")]
    [InlineData("Level 3")]          // synthetic display name is not a tier
    public void Create_WithResolvedChartNonTierLabel_ShouldShowDtx(string chartLabel)
    {
        var chart = new SongChart { DifficultyLabel = chartLabel };

        var model = ResultScreenModel.Create(Summary(), null, 0, chart, null);

        Assert.Equal("DTX", model.DifficultyLabelText);
    }

    [Fact]
    public void Create_WithoutSong_ShouldLeaveDifficultyLabelEmpty()
    {
        var model = ResultScreenModel.Create(null, null, 0, null, null);

        Assert.Equal(string.Empty, model.DifficultyLabelText);
    }
}
