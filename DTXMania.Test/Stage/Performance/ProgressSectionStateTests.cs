using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

/// <summary>What the progress bar gives each screen per section (DTXCX-93).</summary>
[Trait("Category", "Unit")]
public class ProgressSectionStateTests
{
    // 64 s of chart, so one section a second: two notes in section 0, 25 in section 2.
    private static ProgressSectionBar Bound()
    {
        var notes = new System.Collections.Generic.List<Note>
        {
            new() { Id = 1, TimeMs = 100 }, new() { Id = 2, TimeMs = 200 }
        };
        for (var i = 0; i < 25; i++)
            notes.Add(new Note { Id = 10 + i, TimeMs = 2000 + i });
        notes.Add(new Note { Id = 99, TimeMs = 64_000 });
        var bar = new ProgressSectionBar();
        bar.Bind(notes, 0);
        return bar;
    }

    [Fact]
    public void GetSection_ShouldGiveStateAndDensityWidth()
    {
        var bar = Bound();
        bar.Record(1, JudgementType.Perfect);
        bar.Record(2, JudgementType.Good);

        Assert.Equal(new(ProgressSectionState.Cleared, 2), bar.GetSection(0, 4000, false));
        Assert.Equal(new(ProgressSectionState.Empty, 2), bar.GetSection(1, 4000, false));
        Assert.Equal(new(ProgressSectionState.Missed, 20), bar.GetSection(2, 4000, false));
        Assert.Equal(new(ProgressSectionState.Upcoming, 2), bar.GetSection(10, 4000, false));
    }

    [Fact]
    public void GetSection_FullAutoPlay_ShouldStayUpcomingOrEmpty()
    {
        var bar = Bound();

        Assert.Equal(ProgressSectionState.Upcoming, bar.GetSection(0, 4000, true).State);
        Assert.Equal(ProgressSectionState.Empty, bar.GetSection(1, 4000, true).State);
    }

    [Fact]
    public void GetSection_Unbound_ShouldBeEmpty()
    {
        var bar = new ProgressSectionBar();

        Assert.Equal(default, bar.GetSection(0, 4000, false));
        Assert.Equal(0f, bar.GetFraction(4000));
    }

    [Theory]
    [InlineData(-500, 0f)]
    [InlineData(16_000, 0.25f)]
    [InlineData(200_000, 1f)]
    public void GetFraction_ShouldBeTheSongPlaceInTheSpan(double songMs, float expected) =>
        Assert.Equal(expected, Bound().GetFraction(songMs));

    [Fact]
    public void NeonStrip_SectionsShouldStackBottomUpWithTwoPixelGaps()
    {
        Assert.Equal(576, PerformanceNeonLayout.SectionRect(0, 20).Bottom);
        Assert.Equal(28, PerformanceNeonLayout.SectionRect(63, 20).Top);
        for (var section = 0; section < 64; section++)
        {
            var rect = PerformanceNeonLayout.SectionRect(section, 8);
            Assert.Equal((1007, 8), (rect.X, rect.Width));
            Assert.InRange(rect.Height, 6, 7);
            if (section > 0)
                Assert.InRange(PerformanceNeonLayout.SectionRect(section - 1, 8).Top - rect.Bottom, 1, 2);
        }
        Assert.Equal(20, PerformanceNeonLayout.SectionRect(0, 99).Width);
    }

    [Theory]
    [InlineData(0f, 574)]
    [InlineData(0.5f, 301)]
    [InlineData(1f, 28)]
    public void NeonStrip_NowLine_ShouldRiseWithinTheStrip(float fraction, int top) =>
        Assert.Equal(new Rectangle(1007, top, 20, 2), PerformanceNeonLayout.NowLine(fraction));

    [Fact]
    public void NeonStrip_Colours_ShouldFollowTheState()
    {
        Assert.Null(PerformanceNeonLayout.SectionColor(ProgressSectionState.Empty));
        Assert.Equal(new Color(0x64, 0x72, 0x9a), PerformanceNeonLayout.SectionColor(ProgressSectionState.Upcoming));
        Assert.Equal(new Color(0xff, 0xdc, 0x65), PerformanceNeonLayout.SectionColor(ProgressSectionState.Cleared));
        Assert.Equal(new Color(0x36, 0xcf, 0xff), PerformanceNeonLayout.SectionColor(ProgressSectionState.Missed));
    }
}
