using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>What a Neon screen shows of a chart, and of a song without one.</summary>
[Trait("Category", "Unit")]
public sealed class NeonChartFactsTests
{
    [Fact]
    public void For_WithoutAChart_ShouldHaveNoTierNameOrLevelAndTheEmptyFacts()
    {
        var facts = NeonChartFacts.For(null);

        Assert.False(facts.HasChart);
        Assert.Equal(0, facts.Tier);
        Assert.Equal(string.Empty, facts.Name);
        Assert.Equal(string.Empty, facts.Level);
        Assert.Equal("—", facts.Bpm);
        Assert.Equal("0:00", facts.Duration);
        Assert.Equal("0", facts.Notes);
    }

    [Fact]
    public void For_AChart_ShouldReadItsTierNameLevelBpmDurationAndDrumNotes()
    {
        var chart = new SongChart
        {
            FilePath = "drum.dtx",
            HasDrumChart = true,
            DrumLevel = 360,
            DifficultyLevel = 2,
            DifficultyLabel = "basic",
            Bpm = 175.6,
            Duration = 222,
            DrumNoteCount = 1186,
            GuitarNoteCount = 50
        };

        var facts = NeonChartFacts.For(chart);

        Assert.True(facts.HasChart);
        Assert.Equal(1, facts.Tier);
        Assert.Equal("BASIC", facts.Name);
        Assert.Equal("3.60", facts.Level);
        Assert.Equal("176", facts.Bpm);
        Assert.Equal("3:42", facts.Duration);
        Assert.Equal("1,186", facts.Notes);
    }

    [Fact]
    public void For_ChartWithoutBpm_ShouldShowTheDash()
    {
        var chart = new SongChart { FilePath = "drum.dtx", HasDrumChart = true, DrumLevel = 100 };

        Assert.Equal("—", NeonChartFacts.For(chart).Bpm);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(5, 4)]
    [InlineData(9, 4)]
    public void For_DifficultySlot_ShouldClampTheTierToTheFiveColours(int slot, int tier)
    {
        var chart = new SongChart
        {
            FilePath = "drum.dtx",
            HasDrumChart = true,
            DrumLevel = 100,
            DifficultyLevel = slot
        };

        Assert.Equal(tier, NeonChartFacts.For(chart).Tier);
    }
}
