#nullable enable

using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Xunit;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class NeonJudgementTextTests
{
    private static NeonJudgementText Words()
    {
        var skin = new NeonSkinMock();
        var fonts = NeonFontSet.TryLoad(skin.Resources.Object, null, PerformanceNeonLayout.Faces, "test")!;
        return new NeonJudgementText(skin.Resources.Object.LoadOptionalTexture(TexturePath.NeonPlayJudgements)!, fonts);
    }

    private static JudgementEvent Judged(int lane, JudgementType type) => new(1, lane, 0, type);

    [Fact]
    public void Spawn_ShouldShowTheWordOverTheLaneAtTheStartOfItsMotion()
    {
        var words = Words();

        words.Spawn(Judged(3, JudgementType.Great));

        Assert.Equal(new NeonWord(JudgementType.Great, 1.25f, 1f, 1f), words.Word(3));
        Assert.All(Enumerable.Range(0, 10).Where(lane => lane != 3), lane => Assert.Null(words.Word(lane)));
    }

    [Fact]
    public void Spawn_AChord_ShouldShowOneWordPerLane()
    {
        var words = Words();

        words.Spawn(Judged(0, JudgementType.Perfect));
        words.Spawn(Judged(5, JudgementType.Good));

        Assert.Equal(JudgementType.Perfect, words.Word(0)!.Value.Judgement);
        Assert.Equal(JudgementType.Good, words.Word(5)!.Value.Judgement);
    }

    [Fact]
    public void Spawn_OnALaneWithAWord_ShouldReplaceItAndStartItsMotionAgain()
    {
        var words = Words();
        words.Spawn(Judged(3, JudgementType.Perfect));
        words.Update(0.4);

        words.Spawn(Judged(3, JudgementType.Poor));

        Assert.Equal(new NeonWord(JudgementType.Poor, 1.25f, 1f, 1f), words.Word(3));
        words.Update(0.4);
        Assert.NotNull(words.Word(3));
    }

    [Fact]
    public void Update_ShouldShrinkTheWordAndFadeItsGlowOut()
    {
        var words = Words();
        words.Spawn(Judged(3, JudgementType.Perfect));

        words.Update(0.06);
        var half = words.Word(3)!.Value;
        words.Update(0.06);
        var rest = words.Word(3)!.Value;

        Assert.Equal(1.125f, half.Scale, 3);
        Assert.Equal(0.5f, half.Glow, 3);
        Assert.Equal(1f, rest.Scale, 3);
        Assert.Equal(0f, rest.Glow, 3);
        Assert.Equal(1f, rest.Alpha, 3);
    }

    [Theory]
    [InlineData(0.449, true)]
    [InlineData(0.45, false)]
    public void Update_ShouldEndAWordAfter450Milliseconds(double seconds, bool shown)
    {
        var words = Words();
        words.Spawn(Judged(3, JudgementType.Miss));

        words.Update(seconds);

        Assert.Equal(shown, words.Word(3) != null);
    }

    [Fact]
    public void Clear_ShouldDropEveryWord()
    {
        var words = Words();
        words.Spawn(Judged(3, JudgementType.Miss));

        words.Clear();

        Assert.Null(words.Word(3));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10)]
    public void Spawn_OutsideTheTenLanes_ShouldShowNothing(int lane)
    {
        var words = Words();

        words.Spawn(Judged(lane, JudgementType.Perfect));

        Assert.All(Enumerable.Range(0, 10), each => Assert.Null(words.Word(each)));
    }
}
