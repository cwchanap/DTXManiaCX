#nullable enable

using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework.Input;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>The key names and hints of the Neon footer (HPA-1107).</summary>
[Trait("Category", "Unit")]
public sealed class NeonFooterTests
{
    [Theory]
    [InlineData(Keys.W, "W")]
    [InlineData(Keys.Left, "←")]
    [InlineData(Keys.D7, "7")]
    [InlineData(Keys.NumPad7, "NUM7")]
    [InlineData(Keys.OemQuestion, "/")]
    [InlineData(Keys.LeftShift, "LSHIFT")]
    [InlineData(Keys.Space, "SPACE")]
    public void ReboundKey_AnotherKey_ShouldBeNamedShortly(Keys key, string name)
    {
        var keys = new Dictionary<Keys, InputCommandType> { [key] = InputCommandType.MoveUp };

        Assert.Equal(name, NeonFooter.ReboundKey(keys, InputCommandType.MoveUp, Keys.Up));
    }

    [Theory]
    [InlineData(Keys.Divide, "NUM/", Keys.OemQuestion, "/")]
    [InlineData(Keys.Decimal, "NUM.", Keys.OemPeriod, ".")]
    [InlineData(Keys.Subtract, "NUM-", Keys.OemMinus, "-")]
    public void ReboundKey_KeypadAndMainKeyOfOneSymbol_ShouldDiffer(
        Keys keypad, string keypadName, Keys main, string mainName)
    {
        var keys = new Dictionary<Keys, InputCommandType>
        {
            [keypad] = InputCommandType.Activate,
            [main] = InputCommandType.MoveDown
        };

        Assert.Equal(keypadName, NeonFooter.ReboundKey(keys, InputCommandType.Activate, Keys.Enter));
        Assert.Equal(mainName, NeonFooter.ReboundKey(keys, InputCommandType.MoveDown, Keys.Down));
    }

    [Theory]
    [InlineData(Keys.W, true)]
    [InlineData(Keys.E, false)]
    public void AuthorHint_ShouldOnlyShowWhileEHasNoSystemCommand(Keys moveDown, bool isShown)
    {
        var written = new List<string>();
        var skin = new NeonSkinMock { OnMeasureText = written.Add };
        var fonts = NeonFontSet.TryLoad(skin.Resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!;

        _ = new NeonFooter(
            fonts, new Dictionary<Keys, InputCommandType> { [moveDown] = InputCommandType.MoveDown });

        Assert.Equal(isShown, written.Contains("Author"));
        Assert.Contains("Bookmark", written);
    }

    [Theory]
    [InlineData(Keys.W, true)]
    [InlineData(Keys.Delete, false)]
    public void DeleteHint_ShouldOnlyShowWhileDeleteHasNoSystemCommand(Keys moveDown, bool isShown)
    {
        var written = new List<string>();
        var skin = new NeonSkinMock { OnMeasureText = written.Add };
        var fonts = NeonFontSet.TryLoad(skin.Resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!;

        _ = new NeonFooter(
            fonts, new Dictionary<Keys, InputCommandType> { [moveDown] = InputCommandType.MoveDown });

        Assert.Equal(isShown, written.Contains("Delete"));
        Assert.Contains("Author", written);
    }

    [Fact]
    public void ReboundKey_DefaultStillBound_ShouldBeNull()
    {
        var keys = new Dictionary<Keys, InputCommandType>
        {
            [Keys.W] = InputCommandType.MoveUp,
            [Keys.Up] = InputCommandType.MoveUp
        };

        Assert.Null(NeonFooter.ReboundKey(keys, InputCommandType.MoveUp, Keys.Up));
    }

    [Fact]
    public void ReboundKey_DefaultTakenByAnotherCommandAndNothingBound_ShouldBeADash()
    {
        var keys = new Dictionary<Keys, InputCommandType> { [Keys.Up] = InputCommandType.Activate };

        Assert.Equal("-", NeonFooter.ReboundKey(keys, InputCommandType.MoveUp, Keys.Up));
    }
}
