using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage.Neon;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>Taking the play speed off a Recent song's title.</summary>
[Trait("Category", "Unit")]
public sealed class NeonRecentTitleTests
{
    private static SongListNode Recent(int? playSpeedPercent) => new()
    {
        Type = NodeType.Score,
        Title = "Song",
        RecentPlaySpeedPercent = playSpeedPercent
    };

    [Fact]
    public void TakePlaySpeed_OwnPlaySpeed_ShouldComeOffTheTitle()
    {
        Assert.Equal(("Song", "[1.25x]"), NeonRecentTitle.TakePlaySpeed(Recent(125), "Song [1.25x]"));
    }

    [Theory]
    [InlineData("Song [1.50x]")]
    [InlineData("Song [1.25x] Extra")]
    [InlineData("Song[1.25x]")]
    [InlineData("Song")]
    public void TakePlaySpeed_AnotherSpeedOrNotTheSuffix_ShouldLeaveTheTitleAlone(string title)
    {
        Assert.Equal((title, (string?)null), NeonRecentTitle.TakePlaySpeed(Recent(125), title));
    }

    [Fact]
    public void TakePlaySpeed_NoRecentPlay_ShouldLeaveTheTitleAlone()
    {
        Assert.Equal(("Song [1.25x]", (string?)null), NeonRecentTitle.TakePlaySpeed(Recent(null), "Song [1.25x]"));
    }
}
