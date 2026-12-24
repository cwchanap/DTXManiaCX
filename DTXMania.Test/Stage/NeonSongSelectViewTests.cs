#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>
/// Loading and releasing the Neon view (HPA-1107): all of its art or none of it, and no
/// reference left behind. No graphics device; textures and fonts are mocks.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonSongSelectViewTests
{
    public static IEnumerable<object[]> EveryArtFile() => NeonSkinMock.ArtFiles().Select(path => new object[] { path });

    [Theory]
    [MemberData(nameof(EveryArtFile))]
    public void TryCreate_OneTextureMissing_ShouldReturnNullKeepingNoReference(string missing)
    {
        var skin = new NeonSkinMock { Missing = missing };

        Assert.Null(skin.CreateView());

        skin.AssertNothingHeld();
        Assert.Contains(missing, Assert.Single(skin.Log));
    }

    [Theory]
    [MemberData(nameof(EveryArtFile))]
    public void TryCreate_TextureReplacedByTheWhiteFallback_ShouldReturnNullAndDisposeIt(string missing)
    {
        var skin = new NeonSkinMock { Missing = missing, OfferWhiteFallback = true };

        Assert.Null(skin.CreateView());

        skin.AssertNothingHeld();
        skin.Fallback.Verify(texture => texture.Dispose(), Times.Once);
        Assert.Contains(missing, Assert.Single(skin.Log));
    }

    [Theory]
    [InlineData(TexturePath.UiIcons, 384, 479)]
    [InlineData(TexturePath.PadCaps, 383, 288)]
    public void TryCreate_SharedSheetOfTheWrongSize_ShouldReturnNullKeepingNoReference(string path, int width, int height)
    {
        var skin = new NeonSkinMock();
        skin.Sizes[path] = new Point(width, height);

        Assert.Null(skin.CreateView());

        skin.AssertNothingHeld();
        Assert.Contains(path, Assert.Single(skin.Log));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryCreate_MissingFont_ShouldReturnNullKeepingNoReference(bool offerDefaultFont)
    {
        var skin = new NeonSkinMock { MissingFontFamily = "Oxanium", OfferDefaultFont = offerDefaultFont };

        Assert.Null(skin.CreateView());

        skin.AssertNothingHeld();
        Assert.Contains("Oxanium", Assert.Single(skin.Log));
    }

    [Theory]
    [InlineData("white pixel")]
    [InlineData("pad pixels")]
    [InlineData("device watch")]
    public void TryCreate_LateFailure_ShouldReturnNullKeepingNoReference(string failing)
    {
        var skin = new NeonSkinMock { UnreadablePadPixels = failing == "pad pixels" };
        if (failing == "white pixel")
        {
            skin.Resources.Setup(r => r.CreateTextureFromColor(It.IsAny<Color>()))
                .Throws(new InvalidOperationException("no device"));
        }
        if (failing == "device watch")
        {
            skin.Graphics.SetupAdd(g => g.DeviceReset += It.IsAny<EventHandler>())
                .Throws(new InvalidOperationException("no manager"));
        }
        var list = new SongListDisplay();

        Assert.Null(skin.CreateView(list));

        skin.AssertNothingHeld();
        Assert.Single(skin.Log);
        Assert.Equal(SongSelectionUILayout.SongBars.PreviewImageSize, list.ThumbnailSize);
        Assert.True(list.RenderTitleTextures);
    }

    [GraphicsFact]
    public void TitleTexture_ShouldRestoreTheTargetBeRebuiltAfterAResetAndGoWithTheView()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        var written = new List<RenderTarget2D>();
        var skin = new NeonSkinMock { Device = device };
        skin.OnDrawString = () => written.Add((RenderTarget2D)device.GetRenderTargets().Single().RenderTarget);
        var view = skin.CreateView()!;
        using var outer = new RenderTarget2D(device, 4, 4);
        view.SetContent(new NeonSongSelectContent { Kind = NeonContentKind.Folder, Title = "Box" });
        device.SetRenderTarget(outer);

        view.Update(0.016, State());
        var first = Assert.Single(written);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        view.Update(0.016, State());
        var second = written[^1];
        Assert.NotSame(first, second);
        Assert.True(first.IsDisposed);
        Assert.False(second.IsDisposed);
        view.Release();
        Assert.True(second.IsDisposed);

        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void GradientText_WhenWritingThrows_ShouldLeaveNoBatchTargetOrBinding()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        using var batch = new SpriteBatch(device);
        using var outer = new RenderTarget2D(device, 4, 4);
        RenderTarget2D? written = null;
        var font = new Mock<IFont>();
        font.Setup(f => f.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Callback(() => written = (RenderTarget2D)device.GetRenderTargets().Single().RenderTarget)
            .Throws(new InvalidOperationException("bad glyph"));
        var label = new NeonLabel(new NeonRun(font.Object, "A", Vector2.One), new Vector2(10, 10), 0f);
        device.SetRenderTarget(outer);

        Assert.Throws<InvalidOperationException>(() => NeonGradientText.Render(
            batch, new[] { (label, Vector2.Zero) }, 0f, 10f, NeonPalette.TitleStops,
            Array.Empty<(Vector2, Color)>()));

        Assert.True(written!.IsDisposed);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        // Begin throws when the batch was left begun.
        batch.Begin();
        batch.End();
        device.SetRenderTarget(null);
    }

    [Fact]
    public void TryCreate_AllArtPresent_ShouldAskTheListForNeonRows()
    {
        var skin = new NeonSkinMock();
        var list = new SongListDisplay();

        var view = skin.CreateView(list);

        Assert.NotNull(view);
        Assert.Equal(72, list.ThumbnailSize);
        Assert.False(list.RenderTitleTextures);
        Assert.Empty(skin.Log);
        view!.Release();
    }

    [Fact]
    public void TryCreate_Failing_ShouldLeaveTheListAsItWas()
    {
        var skin = new NeonSkinMock { Missing = TexturePath.NeonHeader };
        var list = new SongListDisplay();

        skin.CreateView(list);

        Assert.Equal(SongSelectionUILayout.SongBars.PreviewImageSize, list.ThumbnailSize);
        Assert.True(list.RenderTitleTextures);
    }

    [Fact]
    public void Release_Twice_ShouldDropEveryReferenceOnceAndStopWatchingTheDevice()
    {
        var skin = new NeonSkinMock();
        var view = skin.CreateView()!;

        view.Release();
        view.Release();

        skin.AssertNothingHeld();
        skin.Graphics.VerifyAdd(g => g.DeviceReset += It.IsAny<EventHandler>(), Times.Once);
        skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
    }

    [Fact]
    public void HitTest_AfterUpdate_ShouldFollowTheStateOnScreen()
    {
        var skin = new NeonSkinMock();
        var view = skin.CreateView()!;
        var recent = SongSelectionNeonLayout.Tabs.Slot(1, captions: false).Center;

        view.Update(0.016, State());
        var target = view.HitTest(recent);
        view.Update(0.016, State() with { OverlayOpen = true });
        var underOverlay = view.HitTest(recent);
        view.Update(0.016, State() with { GuideOpen = true, OverlayOpen = true });
        var underGuide = view.HitTest(recent);

        Assert.Equal(NeonTargetKind.Tab, target!.Value.Kind);
        Assert.Equal(SongSelectionTab.RecentPlays, target.Value.Tab);
        Assert.Null(underOverlay);
        Assert.Null(underGuide);
        view.Release();
    }

    private static NeonViewState State() => new(
        SongSelectionTab.AllSongs, KeyboardHints: false, Captions: false, GuideOpen: false,
        OverlayOpen: false, FilterSummary: "", Message: null, PlaySpeed: null);
}
