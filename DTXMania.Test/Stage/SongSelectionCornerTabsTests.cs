#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.SongSelection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage;

// HPA-1165: constructor-built tests for the corner tab control. The control owns
// only the four skin textures, the sliding ring state and the hit areas; it never
// owns the active tab (the stage passes it in). All drawing goes through
// ITexture so these tests observe Draw calls on mocks — no graphics device, no
// private field access.
[Trait("Category", "Unit")]
public sealed class SongSelectionCornerTabsTests
{
    // Spec geometry, pinned as literals so a layout-constant change cannot
    // silently move the control. 1280x720 design space.
    private const float AllCentreX = 841f;
    private const float RecentCentreX = 936f;
    private const float BookmarksCentreX = 1031f;
    private const float IconCentreY = 51.5f;
    private const float RingOffsetX = -60f;
    private const int HitHeight = 93;

    // Moq requires a void delegate with parameter types matching the set-up method
    // (the out slot is assigned inside the callback; the return comes from Returns).
    private delegate void TryLoadTextureOut(string path, out ITexture texture);

    private static readonly string[] TabPaths =
    {
        TexturePath.SongListTabAll,
        TexturePath.SongListTabRecent,
        TexturePath.SongListTabBookmarks,
        TexturePath.SongListTabCursor,
    };

    #region Helpers

    private static Mock<ITexture> CreateTextureMock(string path, int width, int height)
    {
        var mock = new Mock<ITexture>();
        mock.SetupGet(t => t.SourcePath).Returns(path);
        mock.SetupGet(t => t.Width).Returns(width);
        mock.SetupGet(t => t.Height).Returns(height);
        return mock;
    }

    private static Dictionary<string, Mock<ITexture>> CreateTabArt()
    {
        return new Dictionary<string, Mock<ITexture>>
        {
            [TexturePath.SongListTabAll] = CreateTextureMock(TexturePath.SongListTabAll, 67, 63),
            [TexturePath.SongListTabRecent] = CreateTextureMock(TexturePath.SongListTabRecent, 72, 63),
            [TexturePath.SongListTabBookmarks] = CreateTextureMock(TexturePath.SongListTabBookmarks, 72, 63),
            [TexturePath.SongListTabCursor] = CreateTextureMock(TexturePath.SongListTabCursor, 120, 93),
        };
    }

    private static Mock<IResourceManager> CreateLoadingResourceManager(
        IDictionary<string, Mock<ITexture>> art,
        string? missingPath = null,
        string? throwingPath = null)
    {
        var resources = new Mock<IResourceManager>();
        foreach (var path in TabPaths)
        {
            if (path == missingPath)
            {
                // A missing file probes as a failed load (out slot stays empty).
                resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                    .Returns(false);
                continue;
            }
            if (path == throwingPath)
            {
                // A decode failure throws out of the probe.
                resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                    .Throws(new InvalidOperationException("decode failed"));
                continue;
            }
            var texture = art[path].Object;
            resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
                {
                    outTexture = texture;
                }))
                .Returns(true);
        }
        return resources;
    }

    private static (SongSelectionCornerTabs Control, Dictionary<string, Mock<ITexture>> Art) CreateLoadedControl()
    {
        var art = CreateTabArt();
        var resources = CreateLoadingResourceManager(art);
        var control = SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: true, NullLogger.Instance);
        Assert.NotNull(control);
        return (control!, art);
    }

    private sealed class DrawRecorder
    {
        public readonly List<string> DrawOrder = new();
        public readonly List<Vector2> RingPositions = new();
        public readonly List<(Vector2 Position, Vector2 Scale, Vector2 Origin)> AllIcons = new();
        public readonly List<(Vector2 Position, Vector2 Scale, Vector2 Origin)> RecentIcons = new();
        public readonly List<(Vector2 Position, Vector2 Scale, Vector2 Origin)> BookmarksIcons = new();

        public void Attach(Dictionary<string, Mock<ITexture>> art)
        {
            art[TexturePath.SongListTabCursor].Setup(c => c.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Vector2>()))
                .Callback((SpriteBatch _, Vector2 position) =>
                {
                    DrawOrder.Add("ring");
                    RingPositions.Add(position);
                });
            AttachIcon(art[TexturePath.SongListTabAll], "all", AllIcons);
            AttachIcon(art[TexturePath.SongListTabRecent], "recent", RecentIcons);
            AttachIcon(art[TexturePath.SongListTabBookmarks], "bookmarks", BookmarksIcons);
        }

        private void AttachIcon(
            Mock<ITexture> icon,
            string name,
            List<(Vector2 Position, Vector2 Scale, Vector2 Origin)> sink)
        {
            icon.Setup(c => c.Draw(
                    It.IsAny<SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
                    It.IsAny<float>(), It.IsAny<Vector2>()))
                .Callback((SpriteBatch _, Vector2 position, Vector2 scale, float _, Vector2 origin) =>
                {
                    DrawOrder.Add(name);
                    sink.Add((position, scale, origin));
                });
        }
    }

    private static GraphicsDevice UninitializedGraphicsDevice()
    {
#pragma warning disable SYSLIB0050
        return (GraphicsDevice)FormatterServices.GetUninitializedObject(typeof(GraphicsDevice));
#pragma warning restore SYSLIB0050
    }

    #endregion

    #region TryLoad

    [Fact]
    public void TryLoad_WithoutListHeader_ShouldReturnNullWithoutLoadingTabTextures()
    {
        var resources = new Mock<IResourceManager>();

        var control = SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: false, NullLogger.Instance);

        Assert.Null(control);
        resources.Verify(r => r.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny), Times.Never);
    }

    [Fact]
    public void TryLoad_WithoutListHeader_ShouldLogOneLineNamingTheHeader()
    {
        var resources = new Mock<IResourceManager>();
        var logger = new Mock<ILogger>();

        SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: false, logger.Object);

        logger.Verify(
            l => l.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains(TexturePath.SongListHeaderPanel)),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public void TryLoad_WhenAllFourTexturesLoad_ShouldReturnControlWithoutReleasing()
    {
        var art = CreateTabArt();
        var resources = CreateLoadingResourceManager(art);

        var control = SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: true, NullLogger.Instance);

        Assert.NotNull(control);
        foreach (var texture in art.Values)
            texture.Verify(t => t.RemoveReference(), Times.Never);
    }

    [Theory]
    [InlineData(0)] // 5_tab all.png
    [InlineData(1)] // 5_tab recent.png
    [InlineData(2)] // 5_tab bookmarks.png
    [InlineData(3)] // 5_tab cursor.png
    public void TryLoad_WhenOneTabTextureIsMissing_ShouldReturnNullAndReleaseEveryAcquiredReference(int missingIndex)
    {
        var art = CreateTabArt();
        var missingPath = TabPaths[missingIndex];
        var resources = CreateLoadingResourceManager(art, missingPath: missingPath);

        var control = SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: true, NullLogger.Instance);

        Assert.Null(control);
        foreach (var path in TabPaths)
            art[path].Verify(t => t.RemoveReference(), path == missingPath ? Times.Never() : Times.Once());
    }

    [Fact]
    public void TryLoad_WhenOneTabTextureFailsToLoad_ShouldReturnNullAndReleaseEveryAcquiredReference()
    {
        var art = CreateTabArt();
        var throwingPath = TexturePath.SongListTabCursor;
        var resources = CreateLoadingResourceManager(art, throwingPath: throwingPath);

        var control = SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: true, NullLogger.Instance);

        Assert.Null(control);
        foreach (var path in TabPaths)
            art[path].Verify(t => t.RemoveReference(), path == throwingPath ? Times.Never() : Times.Once());
    }

    [Fact]
    public void TryLoad_WhenTabTextureMissing_ShouldLogOneLineNamingTheFile()
    {
        var art = CreateTabArt();
        var resources = CreateLoadingResourceManager(art, missingPath: TexturePath.SongListTabRecent);
        var logger = new Mock<ILogger>();

        SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: true, logger.Object);

        logger.Verify(
            l => l.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains(TexturePath.SongListTabRecent)),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    #endregion

    #region HitTest

    [Theory]
    [InlineData(841, SongSelectionTab.AllSongs)]
    [InlineData(936, SongSelectionTab.RecentPlays)]
    [InlineData(1031, SongSelectionTab.Bookmarks)]
    public void HitTest_AtSlotCentre_ShouldReturnThatTab(int x, SongSelectionTab expected)
    {
        var (control, _) = CreateLoadedControl();

        Assert.Equal(expected, control.HitTest(new Point(x, 40)));
    }

    [Theory]
    [InlineData(794, SongSelectionTab.AllSongs)]   // first included pixel
    [InlineData(793, null)]                        // just before the slot
    [InlineData(887, SongSelectionTab.AllSongs)]   // last included pixel
    [InlineData(888, null)]                        // gap pixel between All and Recent
    [InlineData(889, SongSelectionTab.RecentPlays)]
    [InlineData(982, SongSelectionTab.RecentPlays)]
    [InlineData(983, null)]                        // gap pixel between Recent and Bookmarks
    [InlineData(984, SongSelectionTab.Bookmarks)]
    [InlineData(1077, SongSelectionTab.Bookmarks)]
    [InlineData(1078, null)]                       // half-open end: last hit area ends at x 1078
    public void HitTest_AtHorizontalEdges_ShouldRespectHalfOpenSlots(int x, SongSelectionTab? expected)
    {
        var (control, _) = CreateLoadedControl();

        Assert.Equal(expected, control.HitTest(new Point(x, 40)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(HitHeight)]
    [InlineData(200)]
    public void HitTest_OutsideVerticalBand_ShouldReturnNull(int y)
    {
        var (control, _) = CreateLoadedControl();

        Assert.Null(control.HitTest(new Point(841, y)));
    }

    [Fact]
    public void HitTest_OnFreeStage_ShouldReturnNull()
    {
        var (control, _) = CreateLoadedControl();

        Assert.Null(control.HitTest(new Point(1138, 40)));
    }

    #endregion

    #region Slide and draw

    [Fact]
    public void Update_FirstUpdate_ShouldPlaceRingOnActiveSlotWithoutSliding()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Update(1.0 / 60.0, SongSelectionTab.RecentPlays);
        control.Draw(null!, SongSelectionTab.RecentPlays);

        Assert.Equal(new Vector2(RecentCentreX + RingOffsetX, 0f), Assert.Single(recorder.RingPositions));
    }

    [Fact]
    public void Draw_BeforeFirstUpdate_ShouldPlaceRingOnActiveSlot()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Draw(null!, SongSelectionTab.RecentPlays);

        Assert.Equal(new Vector2(RecentCentreX + RingOffsetX, 0f), Assert.Single(recorder.RingPositions));
    }

    [Fact]
    public void Update_At75Ms_ShouldBeOnItsWayBetweenTheSlots()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs); // place on All
        control.Update(0.075, SongSelectionTab.RecentPlays);   // half of the 150 ms slide
        control.Draw(null!, SongSelectionTab.RecentPlays);

        var ring = Assert.Single(recorder.RingPositions);
        Assert.True(ring.X > AllCentreX + RingOffsetX, $"ring should have left All Songs: {ring.X}");
        Assert.True(ring.X < RecentCentreX + RingOffsetX, $"ring should not have arrived yet: {ring.X}");
    }

    [Fact]
    public void Update_WithNegativeDeltaTime_ShouldNotMoveRingBackwards()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs); // place on All
        control.Update(0.075, SongSelectionTab.RecentPlays);   // half of the 150 ms slide
        control.Update(-1.0, SongSelectionTab.RecentPlays);    // clamped: no backwards ease
        control.Draw(null!, SongSelectionTab.RecentPlays);

        var ring = Assert.Single(recorder.RingPositions);
        Assert.Equal(912.25f + RingOffsetX, ring.X, precision: 2);
    }

    [Fact]
    public void Update_By150Ms_ShouldArriveAtExactSlot()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs); // place on All
        control.Update(0.15, SongSelectionTab.RecentPlays);    // full slide time
        control.Draw(null!, SongSelectionTab.RecentPlays);

        Assert.Equal(new Vector2(RecentCentreX + RingOffsetX, 0f), Assert.Single(recorder.RingPositions));
    }

    [Fact]
    public void Update_At60And165UpdatesPerSecond_ShouldEndAtTheSameExactSlot()
    {
        var ringAt60 = RunSlideAt(1.0 / 60.0, frames: 10);   // 166.7 ms total
        var ringAt165 = RunSlideAt(1.0 / 165.0, frames: 33); // 200 ms total

        Assert.Equal(new Vector2(RecentCentreX + RingOffsetX, 0f), ringAt60);
        Assert.Equal(ringAt60, ringAt165);
    }

    private Vector2 RunSlideAt(double deltaTime, int frames)
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Update(deltaTime, SongSelectionTab.AllSongs); // place on All
        for (int i = 0; i < frames; i++)
            control.Update(deltaTime, SongSelectionTab.RecentPlays);
        control.Draw(null!, SongSelectionTab.RecentPlays);

        return Assert.Single(recorder.RingPositions);
    }

    [Fact]
    public void Update_WhenTargetChangesMidSlide_ShouldRestartFromCurrentRingPosition()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs); // place on All (841)
        control.Update(0.075, SongSelectionTab.RecentPlays);   // 75 ms: ring at 912.25
        control.Update(0.075, SongSelectionTab.Bookmarks);     // turn around from 912.25 toward 1031
        control.Draw(null!, SongSelectionTab.Bookmarks);

        // 912.25 + (1031 - 912.25) * EaseOutQuad(0.5) = 1001.3125 → drawn at -60.
        var ring = Assert.Single(recorder.RingPositions);
        Assert.Equal(1001.3125f + RingOffsetX, ring.X, precision: 2);
        // Not a fresh slide from All Songs (that would be 841 + 190 * 0.75 - 60).
        Assert.NotEqual(923.5f, ring.X, precision: 2);
    }

    [Fact]
    public void Update_WhenTargetReversesMidSlide_ShouldContinueLeftFromCurrentRingPosition()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);

        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs); // place on All (841)
        control.Update(0.075, SongSelectionTab.Bookmarks);     // 75 ms toward Bookmarks: ring at 983.5
        control.Update(0.075, SongSelectionTab.AllSongs);      // turn around from 983.5 back toward All
        control.Draw(null!, SongSelectionTab.AllSongs);

        // 983.5 + (841 - 983.5) * EaseOutQuad(0.5) = 876.625: between the mid-slide
        // position and All Songs, moving left — it started from the current position,
        // not from the Bookmarks slot (a fresh slide would sit at 888.5) and not a
        // snap straight to the All Songs slot (841).
        var ring = Assert.Single(recorder.RingPositions);
        Assert.InRange(ring.X, AllCentreX + RingOffsetX + 0.1f, 983.5f + RingOffsetX - 0.1f);
        Assert.Equal(876.625f + RingOffsetX, ring.X, precision: 2);
        Assert.NotEqual(888.5f + RingOffsetX, ring.X, precision: 2);
    }

    [Theory]
    [InlineData(SongSelectionTab.ByLevel)]
    [InlineData(SongSelectionTab.ByArtist)]
    [InlineData(SongSelectionTab.ByAuthor)]
    [InlineData(SongSelectionTab.LatestSongs)]
    public void Update_SlotlessActiveTab_ShouldDrawIconsButHideRing(SongSelectionTab slotless)
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);
        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs); // place on All

        control.Update(1.0 / 60.0, slotless);
        control.Draw(null!, slotless);

        Assert.Empty(recorder.RingPositions);
        Assert.Single(recorder.AllIcons);
        Assert.Single(recorder.RecentIcons);
        Assert.Single(recorder.BookmarksIcons);
    }

    [Fact]
    public void Update_FromSlotlessBackToSlottedTab_ShouldPlaceRingDirectlyOnTheSlot()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);
        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs); // place on All
        control.Update(0.075, SongSelectionTab.RecentPlays);   // mid-slide

        control.Update(1.0 / 60.0, SongSelectionTab.ByLevel);  // ring hidden
        control.Update(1.0 / 60.0, SongSelectionTab.Bookmarks);
        control.Draw(null!, SongSelectionTab.Bookmarks);

        Assert.Equal(new Vector2(BookmarksCentreX + RingOffsetX, 0f), Assert.Single(recorder.RingPositions));
    }

    [Fact]
    public void Draw_ShouldDrawRingFirstThenThreeCentredIconsWithActiveScale()
    {
        var (control, art) = CreateLoadedControl();
        var recorder = new DrawRecorder();
        recorder.Attach(art);
        control.Update(1.0 / 60.0, SongSelectionTab.AllSongs);

        control.Draw(null!, SongSelectionTab.AllSongs);

        Assert.Equal(new[] { "ring", "all", "recent", "bookmarks" }, recorder.DrawOrder);
        var allIcon = Assert.Single(recorder.AllIcons);
        Assert.Equal(new Vector2(AllCentreX, IconCentreY), allIcon.Position);
        Assert.Equal(Vector2.One, allIcon.Scale);
        Assert.Equal(new Vector2(33.5f, 31.5f), allIcon.Origin); // 67x63 icon centre
        var recentIcon = Assert.Single(recorder.RecentIcons);
        Assert.Equal(new Vector2(RecentCentreX, IconCentreY), recentIcon.Position);
        Assert.Equal(new Vector2(0.9f, 0.9f), recentIcon.Scale);
        Assert.Equal(new Vector2(36f, 31.5f), recentIcon.Origin); // 72x63 icon centre
        var bookmarksIcon = Assert.Single(recorder.BookmarksIcons);
        Assert.Equal(new Vector2(BookmarksCentreX, IconCentreY), bookmarksIcon.Position);
        Assert.Equal(new Vector2(0.9f, 0.9f), bookmarksIcon.Scale);
    }

    #endregion

    #region Release

    [Fact]
    public void Release_ShouldReleaseAllFourTexturesOnce()
    {
        var (control, art) = CreateLoadedControl();

        control.Release();
        control.Release(); // idempotent: a second release must not over-decrement

        foreach (var texture in art.Values)
            texture.Verify(t => t.RemoveReference(), Times.Once);
    }

    #endregion

    #region SongListDisplay.HasListHeader

    [Fact]
    public void SongListDisplayHasListHeader_WhenHeaderFileMissing_ShouldBeFalse()
    {
        var display = new SongListDisplay();
        var resources = new Mock<IResourceManager>(); // probes report failure

        display.InitializeEnhancedRendering(UninitializedGraphicsDevice(), resources.Object, null);

        Assert.False(display.HasListHeader);
    }

    [Fact]
    public void SongListDisplayHasListHeader_WhenHeaderExistsButCannotBeDecoded_ShouldBeFalse()
    {
        var display = new SongListDisplay();
        var resources = new Mock<IResourceManager>();
        // The real manager reports an undecodable file as a failed probe with the
        // 1x1 fallback in the out slot; the optional load must treat it as null.
        var fallback = new Mock<ITexture>();
        ITexture fallbackTexture = fallback.Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.SongListHeaderPanel, out It.Ref<ITexture>.IsAny))
            .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
            {
                outTexture = fallbackTexture;
            }))
            .Returns(false);

        display.InitializeEnhancedRendering(UninitializedGraphicsDevice(), resources.Object, null);

        Assert.False(display.HasListHeader);
    }

    [Fact]
    public void SongListDisplayHasListHeader_WhenHeaderLoads_ShouldBeTrue()
    {
        var display = new SongListDisplay();
        var resources = new Mock<IResourceManager>();
        var header = CreateTextureMock(TexturePath.SongListHeaderPanel, 1280, 500);
        ITexture headerTexture = header.Object;
        resources.Setup(r => r.TryLoadTexture(TexturePath.SongListHeaderPanel, out It.Ref<ITexture>.IsAny))
            .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
            {
                outTexture = headerTexture;
            }))
            .Returns(true);

        display.InitializeEnhancedRendering(UninitializedGraphicsDevice(), resources.Object, null);

        Assert.True(display.HasListHeader);
    }

    #endregion
}
