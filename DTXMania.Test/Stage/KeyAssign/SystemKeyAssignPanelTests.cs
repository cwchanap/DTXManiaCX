using System.Collections.Generic;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.KeyAssign;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage.KeyAssign;

/// <summary>
/// HPA-736 merge review: the panel's per-string face selection shares the
/// stage's serif-pair policy — each weight's fallback is itself a chain, so
/// a partially acquired serif pair still floors panel text instead of
/// dropping to the unchecked preferred face.
/// </summary>
[Trait("Category", "Unit")]
public class SystemKeyAssignPanelTests
{
    private static Mock<IFont> PanelFontCovering(bool covers)
    {
        var font = new Mock<IFont>();
        font.Setup(value => value.SupportsCharacter(It.IsAny<char>())).Returns(covers);
        font.Setup(value => value.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        font.SetupGet(value => value.LineSpacing).Returns(27f);
        return font;
    }

    private static SystemKeyAssignPanel CreateActivePanel()
    {
        var input = new Mock<IInputManager>();
        input.Setup(m => m.GetKeyMappingSnapshot())
            .Returns(new Dictionary<Keys, InputCommandType>());
        var panel = new SystemKeyAssignPanel(input.Object);
        panel.Activate();
        return panel;
    }

    [Fact]
    public void Draw_WhenOnlyBoldFallbackSurvives_ShouldFloorPanelTextOnIt()
    {
        var panel = CreateActivePanel();
        var preferred = PanelFontCovering(covers: false);
        var fallbackBold = PanelFontCovering(covers: true);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, preferred.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720,
                fallbackBoldFont: fallbackBold.Object);

            fallbackBold.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeastOnce);
            preferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenOnlyRegularFallbackSurvives_ShouldFloorBoldTextOnIt()
    {
        var panel = CreateActivePanel();
        var preferred = PanelFontCovering(covers: false);
        var boldPreferred = PanelFontCovering(covers: false);
        var fallback = PanelFontCovering(covers: true);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, preferred.Object, boldFont: boldPreferred.Object,
                whitePixel: null, virtualWidth: 1280, virtualHeight: 720,
                fallbackFont: fallback.Object);

            fallback.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeastOnce);
            preferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
            boldPreferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }
}
