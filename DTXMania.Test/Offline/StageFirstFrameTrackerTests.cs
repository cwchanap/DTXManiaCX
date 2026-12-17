using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Stage;
using Moq;

namespace DTXMania.Test.Offline;

[Trait("Category", "Unit")]
public sealed class StageFirstFrameTrackerTests
{
    [Fact]
    public void ObserveDraw_SameStageAgain_ShouldKeepItsFirstFrame()
    {
        var performance = Mock.Of<IStage>();
        var tracker = new StageFirstFrameTracker();

        tracker.ObserveDraw(performance, 800);
        tracker.ObserveDraw(performance, 801);
        tracker.ObserveDraw(performance, 8000);

        Assert.Equal(800, tracker.GetFirstCapturedFrame(performance));
    }

    [Fact]
    public void GetFirstCapturedFrame_StageCurrentButNotDrawnYet_ShouldBeNull()
    {
        // StageManager switches to Result in Update; Result's first frame is
        // only recorded by the next Draw. Until then Result must not report
        // Performance's first frame.
        var performance = Mock.Of<IStage>();
        var result = Mock.Of<IStage>();
        var tracker = new StageFirstFrameTracker();
        tracker.ObserveDraw(performance, 800);

        Assert.Null(tracker.GetFirstCapturedFrame(result));

        tracker.ObserveDraw(result, 8000);

        Assert.Equal(8000, tracker.GetFirstCapturedFrame(result));
        Assert.Null(tracker.GetFirstCapturedFrame(performance));
    }

    [Fact]
    public void ObserveDraw_StageReenteredAfterAnother_ShouldRecordTheNewFirstFrame()
    {
        var songSelect = Mock.Of<IStage>();
        var result = Mock.Of<IStage>();
        var tracker = new StageFirstFrameTracker();

        tracker.ObserveDraw(result, 100);
        tracker.ObserveDraw(songSelect, 200);
        tracker.ObserveDraw(result, 300);

        Assert.Equal(300, tracker.GetFirstCapturedFrame(result));
    }

    [Fact]
    public void GetFirstCapturedFrame_UncapturedOrNoStage_ShouldBeNull()
    {
        var title = Mock.Of<IStage>();
        var tracker = new StageFirstFrameTracker();

        Assert.Null(tracker.GetFirstCapturedFrame(null));
        Assert.Null(tracker.GetFirstCapturedFrame(title));

        tracker.ObserveDraw(title, null);
        Assert.Null(tracker.GetFirstCapturedFrame(title));

        tracker.ObserveDraw(null, 5);
        Assert.Null(tracker.GetFirstCapturedFrame(null));
    }
}
