#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongTransition;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage;

/// <summary>
/// Loading and releasing the Neon loading view (DTXCX-97): all of its art and faces or
/// none, baked-size validation, no reference left behind, and the device render targets.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonSongTransitionViewTests
{
    public static IEnumerable<object[]> EveryLoadingFile() =>
        NeonSkinMock.LoadingArtFiles().Select(path => new object[] { path });

    public static IEnumerable<object[]> EveryRequiredFont() => new[]
    {
        new object[] { "PermanentMarker", 62 },
        new object[] { "PermanentMarker", 37 },
        new object[] { "Kanit-Medium", 19 },
        new object[] { "Kanit-Black", 17 },
        new object[] { "Oxanium", 23 }
    };

    [Fact]
    public void Lists_ShouldBeTheLoadingScreensRequiredArtAndFaces()
    {
        var files = (string[])typeof(NeonSongTransitionView)
            .GetField("ArtFiles", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;
        var faces = (NeonFace[])typeof(NeonSongTransitionView)
            .GetField("Faces", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;

        Assert.Equal(
            NeonSkinMock.LoadingArtFiles().OrderBy(path => path, StringComparer.Ordinal),
            files.OrderBy(path => path, StringComparer.Ordinal));
        Assert.Equal(
            new[]
            {
                NeonFace.Marker62, NeonFace.Marker37, NeonFace.Medium19,
                NeonFace.Black17, NeonFace.Oxanium23
            },
            faces);
    }

    [Fact]
    public void TryCreate_AllArtAndFonts_ShouldPopulateContentAndReleaseEverything()
    {
        var skin = new NeonSkinMock();

        var view = skin.CreateTransitionView(null, SampleContent());

        Assert.NotNull(view);
        Assert.Empty(skin.Log);
        var content = GetPrivateField<NeonSongTransitionContent>(view!, "_content")!;
        Assert.Equal("Solar Veil", content.Title);
        Assert.Equal("Signal Coast", content.Artist);
        Assert.Equal(NeonFace.Marker62, GetPrivateField<NeonFace>(view!, "_titleFace"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view!, "_title"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view!, "_artist"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view!, "_badgeName"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view!, "_badgeLevel"));
        Assert.Equal(3, GetPrivateField<IReadOnlyList<NeonFactCell>>(view!, "_factCells")!.Count);
        Assert.NotNull(GetPrivateField<NeonLabel?>(view!, "_loading"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view!, "_percent"));
        Assert.Null(GetPrivateField<RenderTarget2D?>(view!, "_backdrop"));

        view!.Update(0);
        Assert.Null(GetPrivateField<NeonGradientText?>(view!, "_titleText"));
        Assert.Null(GetPrivateField<RenderTarget2D?>(view!, "_backdrop"));

        view.Release();
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Update_WithoutDevice_ShouldAdvanceThePercentAndHoldAt100()
    {
        var skin = new NeonSkinMock();
        var view = skin.CreateTransitionView(null, SampleContent())!;

        view.Update(1.5);
        Assert.Equal(1.5, GetPrivateField<double>(view, "_elapsed"));
        Assert.Equal(50, GetPrivateField<int>(view, "_percentValue"));
        Assert.Equal("50%", GetPrivateField<NeonLabel?>(view, "_percent")!.Value.Run.Text);

        view.Update(SongTransitionUILayout.Timing.AutoTransitionDelay + 1);
        Assert.Equal(100, GetPrivateField<int>(view, "_percentValue"));
        Assert.Equal("100%", GetPrivateField<NeonLabel?>(view, "_percent")!.Value.Run.Text);
        Assert.Null(GetPrivateField<NeonGradientText?>(view, "_titleText"));
        Assert.Null(GetPrivateField<RenderTarget2D?>(view, "_backdrop"));

        view.Release();
        skin.AssertNothingHeld();
    }

    [Theory]
    [MemberData(nameof(EveryLoadingFile))]
    public void TryCreate_OneTextureMissing_ShouldReturnNullKeepingNoReference(string missing)
    {
        var skin = new NeonSkinMock { Missing = missing };

        Assert.Null(skin.CreateTransitionView(null, SampleContent()));

        skin.AssertNothingHeld();
        var line = Assert.Single(skin.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains(missing, line);
    }

    [Theory]
    [MemberData(nameof(EveryRequiredFont))]
    public void TryCreate_MissingFont_ShouldReturnNullKeepingNoReference(string family, int size)
    {
        var skin = new NeonSkinMock { MissingFont = (family, size) };

        Assert.Null(skin.CreateTransitionView(null, SampleContent()));

        skin.AssertNothingHeld();
        var line = Assert.Single(skin.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains($"{family}-{size}", line);
    }

    [Fact]
    public void TryCreate_TitleFaceAtTheWrongBakedSize_ShouldReturnNullKeepingNoReference()
    {
        var skin = new NeonSkinMock
        {
            FontSize = (family, size) => family == "PermanentMarker" && size == 62 ? 37 : size
        };

        Assert.Null(skin.CreateTransitionView(null, SampleContent()));

        skin.AssertNothingHeld();
        var line = Assert.Single(skin.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains("PermanentMarker-62", line);
    }

    [Theory]
    [InlineData("white pixel")]
    [InlineData("device watch")]
    public void TryCreate_LateFailure_ShouldReturnNullKeepingNoReference(string failing)
    {
        var skin = new NeonSkinMock();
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

        Assert.Null(skin.CreateTransitionView(null, SampleContent()));

        skin.AssertNothingHeld();
        var line = Assert.Single(skin.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
    }

    [Fact]
    public void CreateTransitionView_WithoutJacket_ShouldKeepNoJacketOrBackdrop()
    {
        var skin = new NeonSkinMock();

        var view = skin.CreateTransitionView(null, SampleContent())!;

        Assert.Null(GetPrivateField<ITexture?>(view, "_jacket"));
        Assert.Null(GetPrivateField<RenderTarget2D?>(view, "_backdrop"));
        Assert.Equal(NeonPalette.Placeholder, SongTransitionNeonLayout.Jacket.PlaceholderColor);
        view.Release();
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Release_Twice_ShouldDropEveryReferenceOnceAndStopWatchingTheDevice()
    {
        var skin = new NeonSkinMock();
        var view = skin.CreateTransitionView(null, SampleContent())!;

        view.Release();
        view.Release();

        skin.AssertNothingHeld();
        skin.Graphics.VerifyAdd(g => g.DeviceReset += It.IsAny<EventHandler>(), Times.Once);
        skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
    }

    [GraphicsFact]
    public void RenderBackdrop_ShouldRestoreThePreviousTargetAndDisposeInBetweenTargets()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        using var batch = new SpriteBatch(device);
        using var jacketTexture = new Texture2D(device, 400, 400);
        var jacket = Jacket(jacketTexture);
        using var outer = new RenderTarget2D(device, 4, 4);
        var created = new List<RenderTarget2D>();
        device.SetRenderTarget(outer);

        var backdrop = NeonSongTransitionView.RenderBackdrop(
            device, batch, jacket, (width, height) =>
            {
                var target = new RenderTarget2D(
                    device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0,
                    RenderTargetUsage.PreserveContents);
                created.Add(target);
                return target;
            });

        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        Assert.Equal(new[] { 400, 200, 100 }, created.Select(target => target.Width));
        Assert.Same(created[^1], backdrop);
        Assert.True(created[0].IsDisposed);
        Assert.True(created[1].IsDisposed);
        Assert.False(created[2].IsDisposed);
        backdrop.Dispose();
        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void RenderBackdrop_WhenDrawingThrows_ShouldLeaveNoTargetOpenBatchOrDanglingTarget()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        using var batch = new SpriteBatch(device);
        var jacket = new Mock<ITexture>();
        jacket.SetupGet(t => t.Width).Returns(400);
        jacket.SetupGet(t => t.Height).Returns(400);
        jacket.SetupGet(t => t.Texture).Returns((Texture2D?)null);
        using var outer = new RenderTarget2D(device, 4, 4);
        var created = new List<RenderTarget2D>();
        device.SetRenderTarget(outer);

        Assert.Throws<ArgumentNullException>(() => NeonSongTransitionView.RenderBackdrop(
            device, batch, jacket.Object, (width, height) =>
            {
                var target = new RenderTarget2D(device, width, height);
                created.Add(target);
                return target;
            }));

        Assert.Single(created);
        Assert.True(created[0].IsDisposed);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        // A begun batch would throw here.
        batch.Begin();
        batch.End();
        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void Update_DeviceReset_ShouldReplaceTheTitleAndBackdropAndReleaseDisposeThem()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        var written = new List<RenderTarget2D>();
        var skin = new NeonSkinMock { Device = device };
        skin.OnDrawString = () => written.Add((RenderTarget2D)device.GetRenderTargets().Single().RenderTarget);
        using var jacketTexture = new Texture2D(device, 400, 400);
        var jacket = Jacket(jacketTexture);
        var view = skin.CreateTransitionView(jacket, SampleContent())!;
        using var outer = new RenderTarget2D(device, 4, 4);
        device.SetRenderTarget(outer);

        view.Update(0);
        var firstTitle = Assert.Single(written);
        var firstBackdrop = GetPrivateField<RenderTarget2D>(view, "_backdrop")!;
        Assert.Equal(new Point(100, 100), new Point(firstBackdrop.Width, firstBackdrop.Height));
        Assert.False(firstTitle.IsDisposed);
        Assert.False(firstBackdrop.IsDisposed);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);

        skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        view.Update(0.1);
        var secondTitle = written[^1];
        var secondBackdrop = GetPrivateField<RenderTarget2D>(view, "_backdrop")!;
        Assert.NotSame(firstTitle, secondTitle);
        Assert.NotSame(firstBackdrop, secondBackdrop);
        Assert.True(firstTitle.IsDisposed);
        Assert.True(firstBackdrop.IsDisposed);
        Assert.False(secondTitle.IsDisposed);
        Assert.False(secondBackdrop.IsDisposed);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);

        view.Release();
        Assert.True(secondTitle.IsDisposed);
        Assert.True(secondBackdrop.IsDisposed);
        skin.AssertNothingHeld();
        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void Update_WhenTitleDrawingThrows_ShouldLeaveNoRenderedTextureTargetOrOpenBatch()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        RenderTarget2D? written = null;
        var skin = new NeonSkinMock { Device = device };
        skin.OnDrawString = () =>
        {
            written = (RenderTarget2D)device.GetRenderTargets().Single().RenderTarget;
            throw new InvalidOperationException("bad glyph");
        };
        using var jacketTexture = new Texture2D(device, 400, 400);
        var jacket = Jacket(jacketTexture);
        var view = skin.CreateTransitionView(jacket, SampleContent())!;
        using var outer = new RenderTarget2D(device, 4, 4);
        device.SetRenderTarget(outer);

        Assert.Throws<InvalidOperationException>(() => view.Update(0));

        Assert.True(written!.IsDisposed);
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        Assert.Null(GetPrivateField<NeonGradientText?>(view, "_titleText"));
        Assert.Null(GetPrivateField<RenderTarget2D?>(view, "_backdrop"));
        var batch = GetPrivateField<SpriteBatch>(view, "_textBatch")!;
        batch.Begin();
        batch.End();
        view.Release();
        skin.AssertNothingHeld();
        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void Draw_WhenTextDrawingThrows_ShouldCloseTheSpriteBatch()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        var skin = new NeonSkinMock { Device = device };
        using var jacketTexture = new Texture2D(device, 400, 400);
        var jacket = Jacket(jacketTexture);
        var view = skin.CreateTransitionView(jacket, SampleContent())!;
        using var batch = new SpriteBatch(device);
        using var outer = new RenderTarget2D(device, 4, 4);
        device.SetRenderTarget(outer);
        view.Update(0);
        skin.OnDrawString = () => throw new InvalidOperationException("bad glyph");

        Assert.Throws<InvalidOperationException>(() => view.Draw(batch));

        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        // A batch left begun by the failed draw would throw here.
        batch.Begin();
        batch.End();
        view.Release();
        skin.AssertNothingHeld();
        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void Update_WithoutJacket_ShouldBuildNoBackdropAndStillDrawThePlaceholder()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        var skin = new NeonSkinMock { Device = device };
        var view = skin.CreateTransitionView(null, SampleContent())!;
        using var batch = new SpriteBatch(device);
        using var outer = new RenderTarget2D(device, 4, 4);
        device.SetRenderTarget(outer);

        view.Update(0);
        view.Draw(batch);

        Assert.Null(GetPrivateField<RenderTarget2D?>(view, "_backdrop"));
        Assert.NotNull(GetPrivateField<NeonGradientText?>(view, "_titleText"));
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        view.Release();
        skin.AssertNothingHeld();
        device.SetRenderTarget(null);
    }

    [GraphicsFact]
    public void Update_WithOneByOneJacket_ShouldMakeAOnePixelBackdrop()
    {
        using var service = new TestGraphicsDeviceService();
        var device = service.RequiredDevice;
        var skin = new NeonSkinMock { Device = device };
        using var one = new Texture2D(device, 1, 1);
        var jacket = Jacket(one);
        var view = skin.CreateTransitionView(jacket, SampleContent())!;
        using var outer = new RenderTarget2D(device, 4, 4);
        device.SetRenderTarget(outer);

        view.Update(0);

        var backdrop = GetPrivateField<RenderTarget2D>(view, "_backdrop")!;
        Assert.Equal(new Point(1, 1), new Point(backdrop.Width, backdrop.Height));
        Assert.Same(outer, Assert.Single(device.GetRenderTargets()).RenderTarget);
        view.Release();
        Assert.True(backdrop.IsDisposed);
        skin.AssertNothingHeld();
        device.SetRenderTarget(null);
    }

    private static ITexture Jacket(Texture2D texture)
    {
        var jacket = new Mock<ITexture>();
        jacket.SetupGet(t => t.Width).Returns(texture.Width);
        jacket.SetupGet(t => t.Height).Returns(texture.Height);
        jacket.SetupGet(t => t.Texture).Returns(texture);
        return jacket.Object;
    }

    private static NeonSongTransitionContent SampleContent() => new()
    {
        Title = "Solar Veil",
        Artist = "Signal Coast",
        HasChart = true,
        Tier = 2,
        DifficultyName = "EXTREME",
        Level = "7.35",
        Bpm = "176",
        Duration = "3:42",
        Notes = "1,186"
    };
}
