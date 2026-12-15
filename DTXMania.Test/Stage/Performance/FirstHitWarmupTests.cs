using DTXMania.Game.Lib.Stage.Performance;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class FirstHitWarmupTests
{
    [Fact]
    public void Prepare_ShouldResolveAllTargetsWithoutAStageOrDevice()
    {
        // Bypass the production once-only guard and warning fallback so a
        // missing or unsupported target fails here even after another test ran.
        FirstHitWarmup.Prepare();
    }
}
