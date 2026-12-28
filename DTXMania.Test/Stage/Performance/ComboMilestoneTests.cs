#nullable enable

using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

/// <summary>The hundred-combo ring and the word rule both Tab layouts share.</summary>
[Trait("Category", "Unit")]
public class ComboMilestoneTests
{
    private static ComboMilestone After(params int[] combos)
    {
        var milestone = new ComboMilestone();
        foreach (int combo in combos)
            milestone.Notify(combo);
        return milestone;
    }

    [Theory]
    [InlineData(false, 1, 99)]
    [InlineData(true, 99, 100)]
    [InlineData(true, 99, 101)]
    [InlineData(false, 99, 100, 0)]
    [InlineData(true, 99, 100, 101)]
    [InlineData(true, 199, 200)]
    public void Notify_ShouldStartAtEveryHundredAndStopWithTheCombo(bool expected, params int[] combos)
    {
        Assert.Equal(expected, After(combos).Active);
    }

    [Fact]
    public void Update_ShouldEndTheRingAfterHalfASecond()
    {
        var milestone = After(99, 100);

        milestone.Update(0.49);
        Assert.True(milestone.Active);
        milestone.Update(0.01);
        Assert.False(milestone.Active);
    }

    [Fact]
    public void Ring_ShouldGrowAndFadeAboutItsCentre()
    {
        var milestone = After(99, 100);
        var centre = new Vector2(220, 190);
        var (first, firstAlpha) = milestone.Ring(centre, (300, 300));

        milestone.Update(0.25);
        var (later, laterAlpha) = milestone.Ring(centre, (300, 300));

        Assert.True(later.Width > first.Width);
        Assert.Equal((1f, 0.5f), (firstAlpha, laterAlpha));
        Assert.Equal(220, later.Center.X, 1f);
        Assert.Equal(190, later.Center.Y, 1f);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(3, false)]
    [InlineData(10, true)]
    public void ShowsWord_ShouldLeaveOutAutomaticPadsUnlessAllAre(int automatic, bool expected)
    {
        IReadOnlySet<int> lanes = Enumerable.Range(0, automatic).ToHashSet();

        Assert.Equal(expected, TabPlayfield.ShowsWord(lanes, 0));
        Assert.True(TabPlayfield.ShowsWord(lanes, 9));
    }
}
