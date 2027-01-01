#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Notation;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

/// <summary>
/// The performance stage with the CX Neon Lanes and Tab screens (DTXCX-93, DTXCX-102): which
/// playfield a real activation makes without a graphics device, and what the run shows on it.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PerformanceStageNeonTests
{
    private const string Unavailable = "CX Neon gameplay screen unavailable";
    private const string TabScreenUnavailable = "CX Neon Tab screen unavailable";
    private const string TabUnavailable = "Tab display unavailable";

    public static IEnumerable<object[]> ArtFiles() =>
        NeonSkinMock.PerformanceArtFiles().Select(path => new object[] { path });

    #region Choice of playfield

    [Theory]
    [InlineData("neon", DrumsNoteDisplayStyle.Lanes, typeof(NeonLanesPlayfield), 0, 0)]
    [InlineData("neon", DrumsNoteDisplayStyle.Tab, typeof(NeonTabPlayfield), 0, 0)]
    [InlineData("classic", DrumsNoteDisplayStyle.Lanes, null, 1, 0)]
    [InlineData("classic", DrumsNoteDisplayStyle.Tab, null, 1, 1)]
    public void Activate_ShouldMakeThePlayfieldOfThemeAndNoteDisplay(
        string layout, DrumsNoteDisplayStyle display, Type? neon, int classicMade, int tabMade)
    {
        using var screen = new Screen(layout, config: new ConfigData { NoteDisplayStyle = display });

        screen.Activate();

        Assert.Equal((classicMade, tabMade), (screen.ClassicMade, screen.TabMade));
        Assert.Equal(neon != null, screen.NeonFilesAsked.Any());
        Assert.Equal(
            neon == typeof(NeonTabPlayfield), screen.NeonFilesAsked.Contains(TexturePath.NeonPlayTabStrip));
        if (neon != null)
            Assert.IsType(neon, screen.Playfield);
        else
            screen.AssertNextUpdateGoesTo(display == DrumsNoteDisplayStyle.Tab ? screen.Tab : screen.Classic);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_WithTab_ShouldShowNeonLanesUntilTheChartIsIn()
    {
        using var screen = new Screen(config: TabConfig());

        screen.BeginActivate();
        Assert.IsType<NeonLanesPlayfield>(screen.Playfield);
        screen.FinishActivate();

        Assert.IsType<NeonTabPlayfield>(screen.Playfield);
        Assert.DoesNotContain(screen.Log, line => line.Contains("unavailable", StringComparison.Ordinal));
        screen.Skin.Loaded(TexturePath.NeonPlayLanes).Verify(t => t.RemoveReference(), Times.Once);
    }

    [Theory]
    [InlineData(TexturePath.NeonPlayTabStrip)]
    [InlineData(TexturePath.NeonPlayTabParts)]
    public void Activate_WithoutANeonTabFile_ShouldPlayTheFirstTabLayout(string missing)
    {
        using var screen = new Screen(skin: new NeonSkinMock { Missing = missing }, config: TabConfig());

        screen.Activate();

        Assert.Equal((0, 1), (screen.ClassicMade, screen.TabMade));
        Assert.Single(screen.Log, line => line.Contains(TabScreenUnavailable, StringComparison.Ordinal));
        Assert.DoesNotContain(screen.Log, line => line.Contains(TabUnavailable, StringComparison.Ordinal));
        // Neon Lanes is gone too, so nothing of either Neon screen is held.
        screen.Skin.AssertNothingHeld();
        screen.AssertNextUpdateGoesTo(screen.Tab);
    }

    [Fact]
    public void Activate_WhenNoTabLayoutStarts_ShouldStayOnNeonLanes()
    {
        using var screen = new Screen(
            skin: new NeonSkinMock { Missing = TexturePath.NeonPlayTabStrip }, config: TabConfig());
        screen.TabStarts = false;

        screen.Activate();

        Assert.Equal((0, 1), (screen.ClassicMade, screen.TabMade));
        Assert.IsType<NeonLanesPlayfield>(screen.Playfield);
        Assert.Single(screen.Log, line => line.Contains(TabScreenUnavailable, StringComparison.Ordinal));
        Assert.Single(screen.Log, line => line.Contains(TabUnavailable, StringComparison.Ordinal));
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_WhenNoNeonScreenStarts_ShouldStillPlayTheFirstTabLayout()
    {
        using var screen = new Screen(
            skin: new NeonSkinMock { Missing = TexturePath.NeonPlayIcons }, config: TabConfig());

        screen.Activate();

        Assert.Equal((1, 1), (screen.ClassicMade, screen.TabMade));
        screen.Skin.AssertNothingHeld();
        screen.AssertNextUpdateGoesTo(screen.Tab);
    }

    [Fact]
    public void Deactivate_WhileTheNeonTabScreenLoads_ShouldLeaveNothingBehind()
    {
        Screen? screen = null;
        bool left = false;
        var skin = new NeonSkinMock
        {
            FontSize = (family, size) =>
            {
                if (family == "Bravura-Notation" && !left)
                {
                    left = true;
                    screen!.Stage.Deactivate();
                }
                return size;
            }
        };
        using (screen = new Screen(skin: skin, config: TabConfig()))
        {
            screen.BeginActivate();
            Assert.True(SpinWait.SpinUntil(() =>
            {
                screen.Update(0);
                return left;
            }, TimeSpan.FromSeconds(5)));

            Assert.Null(screen.Playfield);
            Assert.Equal(0, screen.TabMade);
            Assert.DoesNotContain(screen.Log, line => line.Contains("unavailable", StringComparison.Ordinal));
            skin.AssertNothingHeld();
        }
    }

    private static ConfigData TabConfig() => new() { NoteDisplayStyle = DrumsNoteDisplayStyle.Tab };

    [Theory]
    [MemberData(nameof(ArtFiles))]
    public void Activate_WithAMissingFile_ShouldPlayClassicLanesWithOneLogLineAndNothingHeld(string missing) =>
        AssertFallsBack(new NeonSkinMock { Missing = missing });

    [Fact]
    public void Activate_WithAMissingFont_ShouldPlayClassicLanesWithOneLogLineAndNothingHeld() =>
        AssertFallsBack(new NeonSkinMock { MissingFont = ("Tomorrow", 17) });

    [Fact]
    public void Activate_WithAFontAtAnotherSize_ShouldPlayClassicLanesWithOneLogLineAndNothingHeld() =>
        AssertFallsBack(new NeonSkinMock
        {
            FontSize = (family, size) => family == "Oxanium" && size == 32 ? 30 : size
        });

    /// <summary>Sheets that hold all but their last cell.</summary>
    [Theory]
    [InlineData(TexturePath.NeonPlayLanes, 733, 720)]
    [InlineData(TexturePath.NeonPlayPadStrip, 632, 111)]
    [InlineData(TexturePath.NeonPlayChips, 800, 33)]
    [InlineData(TexturePath.NeonPlayHits, 1600, 160)]
    [InlineData(TexturePath.NeonPlayJudgements, 410, 23)]
    [InlineData(TexturePath.NeonPlayCombo, 1000, 240)]
    [InlineData(TexturePath.NeonPlayIcons, 56, 28)]
    [InlineData(TexturePath.NeonPlayBars, 205, 162)]
    [InlineData(TexturePath.NeonTransitionChip, 96, 106)]
    [InlineData(TexturePath.NeonTransitionChipShade, 96, 106)]
    public void Activate_WithASheetThatLacksACell_ShouldPlayClassicLanesWithOneLogLineAndNothingHeld(
        string sheet, int width, int height) =>
        AssertFallsBack(new NeonSkinMock { Sizes = { [sheet] = new Point(width, height) } });

    private static void AssertFallsBack(NeonSkinMock skin)
    {
        using var screen = new Screen(skin: skin);

        screen.Activate();

        Assert.Equal(1, screen.ClassicMade);
        Assert.Single(screen.Log, line => line.Contains(Unavailable, StringComparison.Ordinal));
        screen.Skin.AssertNothingHeld();
        screen.AssertNextUpdateGoesTo(screen.Classic);
    }

    [Fact]
    public void ActivateTwiceInARow_ShouldLeaveNoReferenceBehind()
    {
        using var screen = new Screen();
        var optional = screen.OfferOptionalArt();

        screen.Activate();
        var first = screen.Playfield;
        screen.Stage.Deactivate();
        screen.Activate();

        Assert.NotSame(first, screen.Playfield);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();

        // A load hands out a new mock, but the jacket is one mock taken by both runs.
        int jacketTaken = screen.Skin.Resources.Invocations.Count(call =>
            call.Method.Name == nameof(IResourceManager.TryLoadTexture)
            && (string)call.Arguments[0]! == TexturePath.ResultDefaultPreview);
        Assert.Equal(2, jacketTaken);
        Assert.Contains(optional, art => art.Path == TexturePath.NeonPlayHits);
        Assert.Contains(optional, art => art.Path == TexturePath.LagNumbers);
        Assert.All(optional, art => art.Texture.Verify(
            t => t.RemoveReference(),
            Times.Exactly(art.Path == TexturePath.ResultDefaultPreview ? jacketTaken : 1),
            art.Path));
    }

    #endregion

    #region Options the stage passes on

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_ShouldShowTimingNumbersByTheirOption(bool shown)
    {
        using var screen = new Screen(config: new ConfigData { ShowHitTimingFeedback = shown });
        screen.OfferOptionalArt();
        screen.Activate(Chart((3, 500)));
        screen.Start();

        screen.HitAt(500, 3);

        Assert.Equal(shown ? 1 : 0, screen.Neon.Timing.ActiveLaneCountForTesting);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Run_ShouldShowTheComboByItsOption(bool option, int shown)
    {
        using var screen = new Screen(config: new ConfigData { ShowCombo = option });
        screen.Activate(Chart((3, 500)));
        screen.Start();

        screen.HitAt(500, 3);

        screen.Columns();
        Assert.Equal(shown, screen.Neon.ShownCombo);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Run_ShouldDrawTheHitLineByItsOption(bool option, int drawn)
    {
        using var screen = new Screen(config: new ConfigData { ShowJudgementLine = option });
        screen.Activate();

        Assert.Equal(drawn, screen.Base(TexturePath.NeonPlayHitLine).Count);
    }

    [Fact]
    public void Run_ShouldShowTheScrollSpeedOfTheConfig()
    {
        using var screen = new Screen(config: new ConfigData { ScrollSpeed = 150 });
        screen.Activate();

        screen.Columns();

        Assert.Equal(ScrollSpeedRange.Format(150), screen.Neon.ShownTexts!.ScrollSpeed);
    }

    #endregion

    #region Shutter

    [Theory]
    [InlineData("neon", 285, 710)]
    [InlineData("classic", 295, 96)]
    public void Shutter_InAFade_ShouldCoverTheActiveLaneArea(string layout, int left, int width)
    {
        using var screen = new Screen(layout);
        screen.Classic.SetupGet(p => p.LaneArea).Returns((295, 853));

        AssertShutter(screen, left, width);
    }

    [Fact]
    public void Shutter_OverTheNeonTabScreen_ShouldCoverTheWholeWidth()
    {
        using var screen = new Screen(config: TabConfig());

        AssertShutter(screen, 0, 1280);
    }

    [Fact]
    public void Shutter_OverTheTabPlayfield_ShouldKeepItsPlace()
    {
        using var screen = new Screen("classic", config: TabConfig());
        screen.Tab.SetupGet(p => p.LaneArea).Returns((295, 853));

        AssertShutter(screen, 295, 96);
    }

    [Fact]
    public void Shutter_WithoutAPlayfield_ShouldKeepItsPlace()
    {
        using var screen = new Screen("classic") { NoClassic = true };

        AssertShutter(screen, 295, 96);
    }

    private static void AssertShutter(Screen screen, int left, int width)
    {
        var shutter = screen.OfferShutter(width: 96, height: 720);
        screen.Activate();
        screen.Stage.LoadPerformanceUIAssets();
        screen.Stage.OnTransitionOut(new InstantTransition());

        screen.Stage.DrawUiPass(null);

        shutter.Verify(
            t => t.Draw(
                null!, new Rectangle(left, 0, width, 720), null, Color.White, 0f, Vector2.Zero,
                SpriteEffects.None, 0.2f),
            Times.Once);
    }

    #endregion

    #region Pause

    [Fact]
    public void PausedSongTimer_ShouldStopCountsWordsTimingNumbersSparksAndSections()
    {
        using var screen = new Screen(config: new ConfigData { ShowHitTimingFeedback = true });
        screen.OfferOptionalArt();
        screen.Activate(Chart((3, 500), (4, 1500)));
        screen.Start();
        screen.HitAt(520, 3);
        screen.Columns();
        int sparks = screen.Neon.Effects.ActivePrimarySparkCountForTesting;
        Assert.True(sparks > 0);
        var word = screen.Neon.Word(3);
        var sections = screen.Sections();
        var counts = screen.Neon.ShownTexts!.Counts;

        screen.Pause();
        screen.Update(5.0);
        screen.Columns();

        Assert.Equal(counts, screen.Neon.ShownTexts!.Counts);
        Assert.Equal(word, screen.Neon.Word(3));
        Assert.Equal(1, screen.Neon.Timing.ActiveLaneCountForTesting);
        Assert.Equal(sparks, screen.Neon.Effects.ActivePrimarySparkCountForTesting);
        Assert.Equal(sections, screen.Sections());

        screen.Resume();
        screen.Update(2.0);
        screen.Columns();

        // The second note ran out after the resume.
        Assert.Equal(new[] { "1", "0", "0", "0", "1" }, screen.Neon.ShownTexts!.Counts);
        Assert.Null(screen.Neon.Word(3));
        Assert.NotNull(screen.Neon.Word(4));
        Assert.Equal(0, screen.Neon.Effects.ActivePrimarySparkCountForTesting);
        Assert.NotEqual(sections, screen.Sections());
    }

    #endregion

    #region Stopped song

    [Fact]
    public void BackDuringPlay_ShouldKeepTheSongPlaceThroughTheFade()
    {
        using var screen = new Screen();
        screen.Activate(TempoChart((3, 500), (3, 63_000)));
        screen.Start();
        screen.HitAt(500, 3);
        screen.AdvanceTo(5000);
        var playing = screen.DrawSongPlace();
        Assert.Equal(("0:05", "240"), (playing.Elapsed, playing.Tempo));

        screen.Back();
        screen.Update(0.1);

        Assert.False(screen.Stage.AudioSession!.IsPlaying);
        AssertSamePlace(playing, screen.DrawSongPlace());
    }

    [Fact]
    public void SongEnd_ShouldKeepTheSongPlaceThroughTheFade()
    {
        using var screen = new Screen();
        screen.Activate(TempoChart((3, 500)));
        screen.Start();
        screen.HitAt(500, 3);
        screen.AdvanceTo(64_000);
        var playing = screen.DrawSongPlace();
        Assert.Equal(("1:04", "240"), (playing.Elapsed, playing.Tempo));

        screen.Update(3.001);

        Assert.NotNull(screen.Result);
        AssertSamePlace(playing, screen.DrawSongPlace());
    }

    [Fact]
    public void RiskyFail_ShouldKeepTheSongPlaceAndCountTheLastMiss()
    {
        using var screen = new Screen(config: new ConfigData { Risky = 1 });
        screen.Activate(TempoChart((3, 5000), (3, 63_000)));
        screen.Start();
        screen.AdvanceTo(5100);
        var playing = screen.DrawSongPlace();
        Assert.Equal(("0:05", "240"), (playing.Elapsed, playing.Tempo));

        screen.AdvanceTo(5200);

        Assert.NotNull(screen.Result);
        AssertSamePlace(playing, screen.DrawSongPlace());
        Assert.Equal("1", screen.Neon.ShownTexts!.Counts[(int)Mi]);
    }

    /// <summary>A chart whose tempo goes from 120 to 240 after 2 s.</summary>
    private static ParsedChart TempoChart(params (int Lane, double Ms)[] notes)
    {
        var chart = Chart(notes);
        chart.TimingMap.SetTempoChange(1, 0, 240);
        chart.TimingMap.Rebuild(120, 100);
        return chart;
    }

    private static void AssertSamePlace(SongPlace expected, SongPlace actual)
    {
        Assert.Equal(expected.Sections, actual.Sections);
        Assert.Equal(expected.NowLine, actual.NowLine);
        Assert.Equal((expected.Elapsed, expected.Tempo), (actual.Elapsed, actual.Tempo));
    }

    private sealed record SongPlace(IReadOnlyList<Color> Sections, Rectangle NowLine, string Elapsed, string Tempo);

    #endregion

    #region Section strip

    [Fact]
    public void SectionStrip_AfterAPlayedRun_ShouldTellHitSectionsFromMissedOnes()
    {
        using var screen = new Screen();
        // 64 sections over 64 s: one per second.
        screen.Activate(Chart((3, 500), (3, 1500), (3, 2500), (3, 63_000)));
        screen.Start();
        screen.Sections();

        screen.HitAt(500, 3);
        screen.AdvanceTo(2000);
        screen.HitAt(2500, 3);
        screen.AdvanceTo(3500);

        Assert.Equal(
            new[] { Colour(ProgressSectionState.Cleared), Colour(ProgressSectionState.Missed), Colour(ProgressSectionState.Cleared) },
            screen.Sections().Take(3));
    }

    [Fact]
    public void SectionStrip_OnFullAutoPlay_ShouldStayGrey()
    {
        var config = new ConfigData();
        for (int lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
            config.AutoPlayLanes.Add(lane);
        using var screen = new Screen(config: config);
        screen.Activate(Chart((3, 500), (3, 63_000)));
        screen.Start();
        screen.Sections();

        screen.AdvanceTo(3000);

        screen.Columns();
        Assert.Equal("1", screen.Neon.ShownTexts!.Counts[0]);
        Assert.All(screen.Sections(), colour => Assert.Equal(Colour(ProgressSectionState.Upcoming), colour));
    }

    private static Color Colour(ProgressSectionState state) => PerformanceNeonLayout.SectionColor(state)!.Value;

    #endregion

    #region Scripted run

    private const int LC = 0, HH = 1, LP = 2, SN = 3, HT = 4, BD = 5, LT = 6, FT = 7, CY = 8, RD = 9;
    private const JudgementType P = JudgementType.Perfect, Gr = JudgementType.Great, Go = JudgementType.Good,
        Po = JudgementType.Poor, Mi = JudgementType.Miss;

    // The song time of each frame, the lanes hit in it and the judgments it gives. A frame
    // without hits lets the notes before it run out.
    private static readonly (double Ms, int[] Hits, JudgementType[] Judged)[] Script =
    {
        (1000, new[] { LC, BD }, new[] { P, P }),        // chord
        (1550, new[] { HH }, new[] { Gr }),
        (2100, new[] { LP }, new[] { Go }),              // pedal ranges
        (2600, new[] { SN }, new[] { Po }),
        (3200, Array.Empty<int>(), new[] { Mi }),        // HT at 3000
        (3500, new[] { SN }, new[] { P }),               // fast repeats
        (3620, new[] { SN }, new[] { Gr }),
        (3930, new[] { LT, FT, RD }, new[] { Go, Go, Go }),
        (4700, Array.Empty<int>(), new[] { Mi }),        // CY at 4500
        (5500, new[] { RD }, new[] { P }),
        (5900, new[] { LC }, new[] { Po }),
        (6300, Array.Empty<int>(), new[] { Mi })         // HH at 6100
    };

    private static ParsedChart ScriptChart() => Chart(
        (LC, 1000), (BD, 1000), (HH, 1500), (LP, 2000), (SN, 2500), (HT, 3000), (SN, 3500), (SN, 3570),
        (LT, 4000), (FT, 4000), (RD, 4000), (CY, 4500), (RD, 5500), (LC, 6000), (HH, 6100));

    [Fact]
    public void ScriptedTenLaneRun_ShouldCountEveryJudgmentUpToTheSummaryAndStartAgainAtZero()
    {
        using var screen = new Screen(config: new ConfigData { ShowHitTimingFeedback = true });
        screen.OfferOptionalArt();
        var chart = ScriptChart();
        screen.Activate(chart);
        screen.Start();
        screen.Sections();
        var expected = new int[5];
        bool paused = false;

        foreach (var (ms, hits, judged) in Script)
        {
            if (!paused && ms > 4700)
            {
                var before = screen.Stage.CurrentFrame;
                screen.Pause();
                screen.Update(3.0);
                Assert.Equal(before.ElapsedMs, screen.Stage.CurrentFrame.ElapsedMs);
                screen.Resume();
                paused = true;
            }
            screen.HitAt(ms, hits);
            foreach (var type in judged)
                expected[(int)type]++;

            screen.Columns();
            Assert.Equal(Rows(expected), screen.Neon.ShownTexts!.Counts);
        }

        screen.AdvanceTo(64_000);
        screen.Update(3.001);

        var summary = Assert.IsType<PerformanceResult>(screen.Result).Summary;
        Assert.Equal(CompletionReason.SongComplete, summary.CompletionReason);
        Assert.Equal(
            new[] { summary.PerfectCount, summary.GreatCount, summary.GoodCount, summary.PoorCount, summary.MissCount },
            expected);
        screen.Columns();
        Assert.Equal(Rows(expected), screen.Neon.ShownTexts!.Counts);

        // The second run of the same stage object.
        screen.Stage.Deactivate();
        screen.Activate(chart);
        screen.Start();
        screen.Columns();

        Assert.Equal(Rows(new int[5]), screen.Neon.ShownTexts!.Counts);
        Assert.Equal("0", screen.Neon.ShownTexts.Score);
        Assert.Equal(0, screen.Neon.ShownCombo);
        Assert.All(Enumerable.Range(0, PerformanceUILayout.LaneCount), lane => Assert.Null(screen.Neon.Word(lane)));
        Assert.Equal(0, screen.Neon.Timing.ActiveLaneCountForTesting);
        Assert.Equal(0, screen.Neon.Effects.ActivePrimarySparkCountForTesting);
        Assert.All(screen.Sections(), colour => Assert.Equal(Colour(ProgressSectionState.Upcoming), colour));
    }

    /// <summary>
    /// The same hits for the Tab screen. It engraves bars and channels, so the notes get those;
    /// at 120 BPM a tick is 10.4 ms, near enough to the script's times to keep every grade.
    /// </summary>
    private static ParsedChart TabScriptChart()
    {
        int[] channels = { 0x1A, 0x11, 0x1B, 0x12, 0x14, 0x13, 0x15, 0x17, 0x16, 0x19 };
        const double tickMs = 2000.0 / 192;
        var notes = ScriptChart().Notes.Select(note =>
        {
            int ticks = (int)Math.Round(note.TimeMs / tickMs);
            return (note.LaneIndex, ticks / 192, ticks % 192, channels[note.LaneIndex]);
        }).ToArray();
        return NeonPlayfieldRig.TabChart(notes);
    }

    [Fact]
    public void ScriptedRunOnTab_ShouldCountEveryJudgmentUpToTheSummaryAndStartAgainAtZero()
    {
        var config = TabConfig();
        config.ShowHitTimingFeedback = true;
        using var screen = new Screen(config: config);
        var chart = TabScriptChart();
        screen.Activate(chart);
        var playfield = screen.NeonTab;
        var chord = chart.Notes.Where(note => Math.Abs(note.TimeMs - 1000) < 1).ToList();
        Assert.Equal(new[] { LC, BD }, chord.Select(note => note.LaneIndex).Order());
        var engraved = NotationChartBuilder.Build(chart).Measures.SelectMany(measure => measure.Entries)
            .Select(entry => entry.Heads.SelectMany(head => head.Notes).Select(note => note.Id).ToHashSet());
        Assert.Contains(engraved, entry => chord.All(note => entry.Contains(note.Id)));
        screen.Start();
        var expected = new int[5];
        bool paused = false;

        foreach (var (ms, hits, judged) in Script)
        {
            if (!paused && ms > 4700)
            {
                var word = playfield.Word;
                var puff = playfield.Effects.PuffForTesting(CY);
                int wave = playfield.PlayedWaveWidth;
                Assert.NotNull(word);
                Assert.True(puff.Active);
                Assert.True(wave > 0);

                screen.Pause();
                screen.Update(3.0);
                screen.Columns();

                Assert.Equal(
                    (word, puff, wave),
                    (playfield.Word, playfield.Effects.PuffForTesting(CY), playfield.PlayedWaveWidth));
                Assert.Equal(Rows(expected), playfield.ShownTexts!.Counts);
                screen.Resume();
                paused = true;
            }
            screen.HitAt(ms, hits);
            foreach (var type in judged)
                expected[(int)type]++;

            screen.Columns();
            Assert.Equal(Rows(expected), playfield.ShownTexts!.Counts);
            Assert.Equal(judged[^1], playfield.Word?.Judgement);
        }

        screen.AdvanceTo(chart.DurationMs);
        screen.Update(3.001);

        var summary = Assert.IsType<PerformanceResult>(screen.Result).Summary;
        Assert.Equal(CompletionReason.SongComplete, summary.CompletionReason);
        Assert.Equal(
            new[] { summary.PerfectCount, summary.GreatCount, summary.GoodCount, summary.PoorCount, summary.MissCount },
            expected);
        screen.Columns();
        Assert.Equal(Rows(expected), playfield.ShownTexts!.Counts);

        // The second run of the same stage object.
        screen.Stage.Deactivate();
        screen.Activate(chart);
        screen.Start();
        screen.Columns();

        Assert.NotSame(playfield, screen.NeonTab);
        Assert.Equal(Rows(new int[5]), screen.NeonTab.ShownTexts!.Counts);
        Assert.Equal("0", screen.NeonTab.ShownTexts.Score);
        Assert.Equal((0, 0), (screen.NeonTab.ShownCombo, screen.NeonTab.PlayedWaveWidth));
        Assert.Null(screen.NeonTab.Word);
        Assert.All(
            Enumerable.Range(0, PerformanceUILayout.LaneCount),
            lane => Assert.False(screen.NeonTab.Effects.BurstForTesting(lane).Active));
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    private static string[] Rows(int[] counts) =>
        counts.Select(count => count.ToString(CultureInfo.InvariantCulture)).ToArray();

    #endregion

    /// <summary>A chart of 64 s with one note per (lane, ms).</summary>
    private static ParsedChart Chart(params (int Lane, double Ms)[] notes)
    {
        var chart = new ParsedChart("neon-stage.dtx") { Bpm = 120, DurationMs = 64_000 };
        for (int i = 0; i < notes.Length; i++)
            chart.Notes.Add(new Note { Id = i, LaneIndex = notes[i].Lane, TimeMs = notes[i].Ms });
        return chart;
    }

    /// <summary>One stage on a headless game, with recording classic and Tab playfields.</summary>
    private sealed class Screen : IDisposable
    {
        private readonly IInputManager _input;
        private readonly HeadlessStage _stage;
        private double _totalSeconds;
        private KeyboardState _keys;

        public Screen(string layout = "neon", NeonSkinMock? skin = null, ConfigData? config = null)
        {
            Skin = skin ?? new NeonSkinMock();
            Skin.Resources.SetupGet(r => r.CurrentTheme)
                .Returns(SkinTheme.Parse(new[] { $"Performance.Layout={layout}" }));
            _input = InputManagerTestFactory.CreateIsolatedRealInputManager(
                out _, keyboardStateProvider: () => _keys);

            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(c => c.Config).Returns(config ?? new ConfigData());
            var logger = new Mock<ILogger>();
            logger.Setup(l => l.Log(
                    It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
                .Callback(new InvocationAction(call => Log.Add(call.Arguments[2]!.ToString()!)));
            var loggers = new Mock<ILoggerFactory>();
            loggers.Setup(f => f.CreateLogger(It.IsAny<string>())).Returns(logger.Object);
            var game = new Mock<IStageGame>();
            game.SetupGet(g => g.ConfigManager).Returns(configManager.Object);
            game.SetupGet(g => g.ResourceManager).Returns(Skin.Resources.Object);
            game.SetupGet(g => g.GraphicsManager).Returns(Skin.Graphics.Object);
            game.SetupGet(g => g.InputManager).Returns(_input);
            game.SetupGet(g => g.LoggerFactory).Returns(loggers.Object);
            game.Setup(g => g.CanPerformStageTransition()).Returns(true);

            _stage = new HeadlessStage(game.Object, this);
            var stages = new Mock<IStageManager>();
            stages.Setup(m => m.ChangeStage(
                    StageType.Result, It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()))
                .Callback<StageType, IStageTransition, StageTransitionPayload>((_, _, payload) => Result = payload);
            _stage.StageManager = stages.Object;
        }

        public NeonSkinMock Skin { get; }
        public List<string> Log { get; } = new();
        public Mock<IPerformancePlayfield> Classic { get; } = new();
        public Mock<IPerformancePlayfield> Tab { get; } = new();
        public int ClassicMade { get; private set; }
        public int TabMade { get; private set; }
        public bool TabStarts { get; set; } = true;
        public bool NoClassic { get; init; }
        public StageTransitionPayload? Result { get; private set; }
        public PerformanceStage Stage => _stage;

        public IPerformancePlayfield? Playfield =>
            ReflectionHelpers.GetPrivateField<IPerformancePlayfield>(_stage, "_playfield");

        public NeonLanesPlayfield Neon => Assert.IsType<NeonLanesPlayfield>(Playfield);
        public NeonTabPlayfield NeonTab => Assert.IsType<NeonTabPlayfield>(Playfield);

        public IEnumerable<string> NeonFilesAsked => Skin.Resources.Invocations
            .Where(call => call.Method.Name == nameof(IResourceManager.TryLoadTexture))
            .Select(call => (string)call.Arguments[0]!)
            .Where(path => path.Contains("7_neon_", StringComparison.Ordinal));

        public IReadOnlyList<(string Path, Mock<ITexture> Texture)> OfferOptionalArt() =>
            new NeonPlayfieldRig { Skin = Skin }.OfferOptionalArt();

        public Mock<ITexture> OfferShutter(int width, int height)
        {
            var shutter = new Mock<ITexture>();
            shutter.SetupGet(t => t.Width).Returns(width);
            shutter.SetupGet(t => t.Height).Returns(height);
            var texture = shutter.Object;
            Skin.Resources.Setup(r => r.TryLoadTexture(TexturePath.Shutter, out texture)).Returns(true);
            return shutter;
        }

        /// <summary>Activates and waits until the chart and its audio are in.</summary>
        public void Activate(ParsedChart? chart = null)
        {
            BeginActivate(chart);
            FinishActivate();
        }

        public void BeginActivate(ParsedChart? chart = null)
        {
            _totalSeconds = 0;
            Result = null;
            _stage.Activate(new SongPlayRequest(
                new SongListNode { Title = "Neon" }, 0, chart ?? Chart((SN, 500))));
        }

        public void FinishActivate() =>
            Assert.True(SpinWait.SpinUntil(() =>
            {
                _stage.Update(0);
                return _stage.AudioSession != null;
            }, TimeSpan.FromSeconds(5)), "the stage did not load");

        public void Update(double seconds)
        {
            _totalSeconds += seconds;
            _stage.Update(seconds);
        }

        /// <summary>Ends the countdown: the song starts at 0.</summary>
        public void Start() => Update(1.1);

        public void AdvanceTo(double songMs) => Update((songMs - _stage.CurrentFrame.ElapsedMs) / 1000.0);

        /// <summary>One frame at this song time with these lanes hit in it.</summary>
        public void HitAt(double songMs, params int[] lanes)
        {
            foreach (var lane in lanes)
                _stage.Rules!.JudgementManager!.EnqueueLaneHit(lane, "Test");
            AdvanceTo(songMs);
        }

        public void Pause() => _stage.AudioSession!.Timer!.Pause(Now());

        public void Resume() => _stage.AudioSession!.Timer!.Resume(Now());

        private GameTime Now() => new(TimeSpan.FromSeconds(_totalSeconds), TimeSpan.Zero);

        public void Columns() => _stage.DrawPlayfieldColumns(null!);

        /// <summary>Presses Escape in one frame.</summary>
        public void Back()
        {
            _keys = new KeyboardState(Keys.Escape);
            _input.Update(0.016);
            Update(0.016);
        }

        /// <summary>One drawn frame, and where it says the song is.</summary>
        public SongPlace DrawSongPlace()
        {
            var white = Base("white");
            Columns();
            var strip = PerformanceNeonLayout.SectionStrip;
            var sections = white
                .Where(draw => draw.Destination.X == strip.X && draw.Color.A == 255 && draw.Destination.Height > 2)
                .Select(draw => draw.Color)
                .ToList();
            var now = Assert.Single(white, draw => draw.Color == Color.White && draw.Destination.Height == 2);
            return new SongPlace(sections, now.Destination, Neon.ShownTexts!.Elapsed, Neon.ShownTexts.Tempo);
        }

        public IReadOnlyList<Drawn> Base(string path)
        {
            var texture = path == "white" ? Skin.White! : Skin.Loaded(path);
            texture.Invocations.Clear();
            _stage.DrawPlayfieldBase(null!);
            return NeonPlayfieldRig.Draws(texture);
        }

        /// <summary>The colours of the 64 sections, as the base step draws them.</summary>
        public IReadOnlyList<Color> Sections() => Base("white")
            .Where(draw => draw.Destination.X == PerformanceNeonLayout.SectionStrip.X
                && draw.Color.A == 255 && draw.Destination.Height > 2)
            .Select(draw => draw.Color)
            .ToList();

        public void AssertNextUpdateGoesTo(Mock<IPerformancePlayfield> playfield)
        {
            Classic.Invocations.Clear();
            Tab.Invocations.Clear();
            Update(0);
            playfield.Verify(p => p.Update(0, It.IsAny<bool>()), Times.Once);
        }

        public void Dispose()
        {
            _stage.Dispose();
            _input.Dispose();
        }

        private sealed class HeadlessStage : PerformanceStage
        {
            private readonly Screen _screen;

            public HeadlessStage(IStageGame game, Screen screen) : base(game) => _screen = screen;

            protected override SpriteBatch? CreateSpriteBatch(GraphicsDevice graphicsDevice) => null;

            protected override IPerformancePlayfield? CreateLanesPlayfield(GraphicsDevice? device, Texture2D? whitePixel)
            {
                _screen.ClassicMade++;
                return _screen.NoClassic ? null : _screen.Classic.Object;
            }

            protected override IPerformancePlayfield? CreateTabPlayfield(Func<IPerformancePlayfield?> create)
            {
                _screen.TabMade++;
                return _screen.TabStarts ? _screen.Tab.Object : null;
            }
        }
    }
}
