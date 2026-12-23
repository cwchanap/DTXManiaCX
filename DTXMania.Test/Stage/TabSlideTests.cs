using DTXMania.Game.Lib.Stage.SongSelection;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>The tab highlight motion both song select tab controls use (HPA-1165, HPA-1107).</summary>
[Trait("Category", "Unit")]
public sealed class TabSlideTests
{
    [Fact]
    public void Update_FirstTarget_ShouldPlaceTheHighlightAtOnce()
    {
        var slide = new TabSlide();
        Assert.False(slide.IsPlaced);

        slide.Update(1.0 / 60.0, 2f);

        Assert.True(slide.IsPlaced);
        Assert.Equal(2f, slide.Position);
    }

    [Fact]
    public void Update_NewTarget_ShouldEaseOutToItIn150Milliseconds()
    {
        var slide = new TabSlide();
        slide.Update(0, 0f);

        slide.Update(0.075, 2f);
        Assert.Equal(1.5f, slide.Position, 4); // EaseOutQuad(0.5) = 0.75

        slide.Update(0.075, 2f);
        Assert.Equal(2f, slide.Position);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(165)]
    public void Update_AtAnyRefreshRate_ShouldBeAtTheSamePlaceAfterTheSameTime(int hertz)
    {
        var slide = new TabSlide();
        slide.Update(0, 0f);

        const int milliseconds = 100;
        int frames = hertz * milliseconds / 1000;
        for (int i = 0; i < frames; i++)
            slide.Update(milliseconds / 1000.0 / frames, 1f);

        float t = milliseconds / 150f;
        Assert.Equal(1f - (1f - t) * (1f - t), slide.Position, 3);
    }

    [Fact]
    public void Update_TargetChangedMidSlide_ShouldStartOverFromWhereItIs()
    {
        var slide = new TabSlide();
        slide.Update(0, 0f);
        slide.Update(0.075, 2f); // at 1.5

        slide.Update(0.075, 0f);

        Assert.Equal(1.5f * 0.25f, slide.Position, 4);
    }

    [Fact]
    public void Reset_ShouldPlaceTheNextTargetAtOnce()
    {
        var slide = new TabSlide();
        slide.Update(0, 0f);
        slide.Update(0.075, 2f);

        slide.Reset();
        Assert.False(slide.IsPlaced);
        slide.Update(0.001, 1f);

        Assert.Equal(1f, slide.Position);
    }
}
