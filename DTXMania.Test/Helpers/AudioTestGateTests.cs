namespace DTXMania.Test.Helpers;

[Trait("Category", "Unit")]
public class AudioTestGateTests
{
    [Theory]
    [InlineData("null")]
    [InlineData(" null ")]
    [InlineData("null,")]
    [InlineData("pulse, null")]
    public void IsNullDriverConfigured_WhenNullTokenIsPresent_ShouldReturnTrue(string drivers)
    {
        Assert.True(AudioTestGate.IsNullDriverConfigured(drivers));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NULL")]
    [InlineData("pulse")]
    [InlineData("-null")]
    public void IsNullDriverConfigured_WhenNoPositiveNullTokenIsPresent_ShouldReturnFalse(string? drivers)
    {
        Assert.False(AudioTestGate.IsNullDriverConfigured(drivers));
    }
}
