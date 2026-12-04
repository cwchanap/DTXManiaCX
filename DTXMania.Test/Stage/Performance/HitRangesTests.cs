using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class HitRangesTests
{
    [Theory]
    [InlineData(0.0, JudgementType.Perfect)]
    [InlineData(30.0, JudgementType.Perfect)]
    [InlineData(-34.0, JudgementType.Perfect)]
    [InlineData(34.1, JudgementType.Great)]
    [InlineData(-67.0, JudgementType.Great)]
    [InlineData(67.1, JudgementType.Good)]
    [InlineData(84.0, JudgementType.Good)]
    [InlineData(84.1, JudgementType.Poor)]
    [InlineData(-117.0, JudgementType.Poor)]
    [InlineData(117.1, JudgementType.Miss)]
    [InlineData(140.0, JudgementType.Miss)]
    public void Hands_ShouldJudgeWithNxDefaultRanges(double deltaMs, JudgementType expected)
    {
        Assert.Equal(expected, HitRanges.Hands.Judge(deltaMs));
    }

    [Theory]
    [InlineData(40.0, JudgementType.Perfect)]
    [InlineData(-45.0, JudgementType.Perfect)]
    [InlineData(45.1, JudgementType.Great)]
    [InlineData(84.0, JudgementType.Great)]
    [InlineData(-117.0, JudgementType.Good)]
    [InlineData(140.0, JudgementType.Poor)]
    [InlineData(153.0, JudgementType.Poor)]
    [InlineData(-153.1, JudgementType.Miss)]
    public void Pedals_ShouldJudgeWithNxPedalRanges(double deltaMs, JudgementType expected)
    {
        Assert.Equal(expected, HitRanges.Pedals.Judge(deltaMs));
    }

    [Theory]
    [InlineData(PerformanceUILayout.LaneType.DB, true)]
    [InlineData(PerformanceUILayout.LaneType.LP, true)]
    [InlineData(PerformanceUILayout.LaneType.LC, false)]
    [InlineData(PerformanceUILayout.LaneType.HH, false)]
    [InlineData(PerformanceUILayout.LaneType.SN, false)]
    [InlineData(PerformanceUILayout.LaneType.HT, false)]
    [InlineData(PerformanceUILayout.LaneType.LT, false)]
    [InlineData(PerformanceUILayout.LaneType.FT, false)]
    [InlineData(PerformanceUILayout.LaneType.CY, false)]
    [InlineData(PerformanceUILayout.LaneType.RD, false)]
    public void ForLane_ShouldGivePedalRangesOnlyToBassDrumAndLeftPedal(
        PerformanceUILayout.LaneType lane, bool isPedal)
    {
        Assert.Equal(isPedal ? HitRanges.Pedals : HitRanges.Hands, HitRanges.ForLane((int)lane));
    }
}
