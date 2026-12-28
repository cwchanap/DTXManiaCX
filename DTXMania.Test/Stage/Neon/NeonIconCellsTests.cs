using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>The icon sheet's cells and how an icon lines up with its text.</summary>
[Trait("Category", "Unit")]
public sealed class NeonIconCellsTests
{
    [Fact]
    public void IconSource_ShouldFollowTheSheetFourToARow()
    {
        Assert.Equal(new Rectangle(288, 96, 96, 96), NeonIconCells.IconSource(NeonIcon.Drums));
        Assert.Equal(new Rectangle(192, 288, 96, 96), NeonIconCells.IconSource(NeonIcon.Difficulty));
        Assert.Equal(new Rectangle(0, 480, 96, 96), NeonIconCells.IconSource(NeonIcon.ByArtist));
        Assert.Equal(new Rectangle(288, 480, 96, 96), NeonIconCells.IconSource(NeonIcon.ByAuthor));
    }

    [Fact]
    public void CenterIconText_ShouldCentreTheIconAndTextAsOneGroup()
    {
        var (icon, textLeft) = NeonIconCells.CenterIconText(new Vector2(400, 210), iconSize: 30, textWidth: 65f);

        Assert.Equal(new Rectangle(350, 195, 30, 30), icon);
        Assert.Equal(new Vector2(385, 210), textLeft);
        Assert.Equal(new Rectangle(385, 195, 30, 30), NeonIconCells.CenterIconText(new Vector2(400, 210), 30, 0f).Icon);
    }
}
