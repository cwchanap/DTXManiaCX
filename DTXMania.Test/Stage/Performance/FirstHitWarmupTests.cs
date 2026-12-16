using System;
using System.Reflection;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Extensions.Logging;
using Moq;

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

    [Fact]
    public void RunOnce_WhenAlreadyAttempted_ShouldNotRunPrepareAgain()
    {
        var attempted = false;
        var prepareCalls = 0;

        var first = FirstHitWarmup.RunOnce(ref attempted, () => prepareCalls++, null);
        var second = FirstHitWarmup.RunOnce(ref attempted, () => prepareCalls++, null);

        Assert.True(first);
        Assert.False(second);
        Assert.Equal(1, prepareCalls);
    }

    [Fact]
    public void RunOnce_WhenPrepareThrows_ShouldLogWarningAndNotThrow()
    {
        var attempted = false;
        var failure = new InvalidOperationException("missing method");
        var logger = new Mock<ILogger>();

        var ran = FirstHitWarmup.RunOnce(ref attempted, () => throw failure, logger.Object);

        Assert.True(ran);
        Assert.True(attempted);
        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("Could not prepare first-hit methods", StringComparison.Ordinal)),
                failure,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public void RunOnce_WhenPrepareThrowsAndLoggerIsNull_ShouldNotThrow()
    {
        var attempted = false;

        var ran = FirstHitWarmup.RunOnce(ref attempted, () => throw new InvalidOperationException(), null);

        Assert.True(ran);
        Assert.True(attempted);
    }

    [Fact]
    public void Compile_WhenMethodIsMissing_ShouldThrowMissingMethodException()
    {
        var exception = Assert.Throws<MissingMethodException>(
            () => FirstHitWarmup.Compile<FirstHitWarmupTests>(nameof(Compile_WhenMethodIsMissing_ShouldThrowMissingMethodException) + "Missing"));

        Assert.Contains(typeof(FirstHitWarmupTests).FullName!, exception.Message, StringComparison.Ordinal);
    }
}
