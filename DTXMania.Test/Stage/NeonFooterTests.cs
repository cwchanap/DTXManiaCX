#nullable enable

using System.Collections.Generic;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Stage.SongSelection;
using Microsoft.Xna.Framework.Input;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>The key names of the Neon footer (HPA-1107).</summary>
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
