using DTXMania.Game.Lib.Song.Components;
using Xunit;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;

namespace DTXMania.Test.UI;

[Trait("Category", "Unit")]
public class SongStatusPanelSkillTextTests
{
    private static SongScore PlayedScore(double highSkill) =>
        new SongScore { HighSkill = highSkill, PlayCount = 1 };

    [Fact]
    public void ResolveHighSkillText_WhenScoreIsNull_ShouldReturnPlaceholder()
    {
        Assert.Equal("---", SongStatusPanel.ResolveHighSkillText(null));
    }

    [Fact]
    public void ResolveSkillValueX_ForPlaceholder_ShouldCentreInDarkBox()
    {
        // Dark box spans x 92..208; "---" is three 20px glyphs.
        Assert.Equal(120f, SongStatusPanel.ResolveSkillValueX("---"));
    }

    [Theory]
    [InlineData("135.09", 92f)]   // NX "{0,6:##0.00}" fills the field
    [InlineData("5.00", 132f)]    // two blank columns before it
    [InlineData("42.50", 112f)]
    public void ResolveSkillValueX_ForValue_ShouldRightAlignLikeNx(string text, float x)
    {
        Assert.Equal(x, SongStatusPanel.ResolveSkillValueX(text));
    }

    [Fact]
    public void ResolveHighSkillText_WhenScoreUnplayed_ShouldReturnPlaceholder()
    {
        var score = new SongScore { HighSkill = 88.5, PlayCount = 0 };

        Assert.Equal("---", SongStatusPanel.ResolveHighSkillText(score));
    }

    [Theory]
    [InlineData(0.345, "0.35")]
    [InlineData(1.005, "1.01")]
    [InlineData(2.675, "2.68")]
    [InlineData(0.0, "0.00")]
    [InlineData(91.25, "91.25")]
    [InlineData(-5.0, "0.00")]
    public void ResolveHighSkillText_WhenScorePlayed_ShouldUseSharedSkillFormatting(double highSkill, string expected)
    {
        Assert.Equal(expected, SongStatusPanel.ResolveHighSkillText(PlayedScore(highSkill)));
    }

}
