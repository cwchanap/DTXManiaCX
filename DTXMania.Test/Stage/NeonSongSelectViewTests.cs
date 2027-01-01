#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.Stage.SongTransition;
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
    public static IEnumerable<object[]> EveryArtFile() => NeonSkinMock.SongSelectArtFiles().Select(path => new object[] { path });

    [Fact]
    public void ArtFiles_ShouldKeepSongSelectLoadingAndResultGroupsApart()
    {
        var songSelect = NeonSkinMock.SongSelectArtFiles().ToList();
        var loading = NeonSkinMock.LoadingArtFiles().ToList();
        var results = NeonSkinMock.ResultArtFiles().ToList();

        Assert.DoesNotContain(songSelect, path => path.StartsWith("Graphics/8_neon_", StringComparison.Ordinal));
        Assert.DoesNotContain(loading, path => path.StartsWith("Graphics/8_neon_", StringComparison.Ordinal));
        Assert.DoesNotContain(results, path => path.StartsWith("Graphics/5_neon_", StringComparison.Ordinal)
            && path != TexturePath.NeonBackground && path != TexturePath.NeonTitleSwoosh);

        Assert.Equal(40, songSelect.Count(path => path.StartsWith("Graphics/5_neon_", StringComparison.Ordinal)));
        Assert.DoesNotContain(songSelect, path => path.StartsWith("Graphics/6_neon_", StringComparison.Ordinal));
        Assert.Equal(8, loading.Count(path => path.StartsWith("Graphics/6_neon_", StringComparison.Ordinal)));
        Assert.DoesNotContain(loading, path => path.StartsWith("Graphics/5_neon_", StringComparison.Ordinal)
            && path != TexturePath.NeonBackground && path != TexturePath.NeonTitleSwoosh);
        Assert.Contains(TexturePath.UiIcons, songSelect);
        Assert.Contains(TexturePath.NeonTransitionSplit, loading);
        Assert.DoesNotContain(TexturePath.NeonTransitionSplit, songSelect);
    }

    [Fact]
    public void LoadingArtFiles_ShouldBeTheLoadingScreensRequiredArt()
    {
        var expected = new[]
        {
            TexturePath.NeonBackground,
            TexturePath.NeonTitleSwoosh,
            TexturePath.UiIcons,
            TexturePath.NeonTransitionSplit,
            TexturePath.NeonTransitionDisk,
            TexturePath.NeonTransitionJacketFrame,
            TexturePath.NeonTransitionChip,
            TexturePath.NeonTransitionChipShade,
            TexturePath.NeonTransitionProgressTrack,
            TexturePath.NeonTransitionProgressFill,
            TexturePath.NeonTransitionProgressStripes
        }.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var loading = NeonSkinMock.LoadingArtFiles().OrderBy(path => path, StringComparer.Ordinal).ToArray();

        Assert.Equal(expected.Length, loading.Length);
        Assert.Equal(expected, loading);
    }

    [Theory]
    [InlineData(TexturePath.NeonBackground)]
    [InlineData(TexturePath.NeonTitleSwoosh)]
    [InlineData(TexturePath.UiIcons)]
    public void LoadingArtFiles_ShouldIncludeEveryRequiredSharedFile(string path)
    {
        Assert.Contains(path, NeonSkinMock.LoadingArtFiles());
    }

    [Theory]
    [InlineData(TexturePath.PadCaps)]
    [InlineData(TexturePath.DrumKitSet)]
    [InlineData(TexturePath.NeonHeader)]
    [InlineData(TexturePath.NeonSongPlate)]
    [InlineData(TexturePath.NeonFooterPads)]
    [InlineData(TexturePath.NeonJacketFrame)]
    [InlineData(TexturePath.NeonRankSS)]
    public void LoadingArtFiles_ShouldExcludeUnrelatedSongSelectAndSharedArt(string path)
    {
        Assert.DoesNotContain(path, NeonSkinMock.LoadingArtFiles());
        Assert.Contains(path, NeonSkinMock.SongSelectArtFiles());
    }

    [Fact]
    public void LoadingArtFiles_ShouldAllBeServedByTheMock()
    {
        var skin = new NeonSkinMock();

        foreach (var path in NeonSkinMock.LoadingArtFiles())
        {
            Assert.True(skin.Resources.Object.TryLoadTexture(path, out var texture), path);
            texture.RemoveReference();
        }

        skin.AssertNothingHeld();
    }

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

    [Fact]
    public void AFiveRowIconSheet_ShouldKeepTheLoadingAndResultsScreensButNotSongSelect()
    {
        // The sixth row holds the By artist and By author tabs' icons.
        var skin = new NeonSkinMock();
        skin.Sizes[TexturePath.UiIcons] = new Point(384, 480);

        var loading = skin.CreateTransitionView(null, new NeonSongTransitionContent());
        var results = NeonResultView.TryCreate(
            skin.Resources.Object, null, skin.Graphics.Object, new NeonResultContent
            {
                RankTexture = TexturePath.NeonResultRankS,
                OutcomeTexture = TexturePath.NeonResultClear,
                Judgments = Enumerable.Repeat(new NeonJudgmentRow("PERFECT", "1", "20%", 0.2), 5).ToArray()
            });
        var songSelect = skin.CreateView();

        Assert.NotNull(loading);
        Assert.NotNull(results);
        Assert.Null(songSelect);
        Assert.Contains(TexturePath.UiIcons, Assert.Single(skin.Log));
        loading.Release();
        results.Release();
        skin.AssertNothingHeld();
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
        Assert.Equal(0, list.FolderJacketSize);
        Assert.True(list.RenderTitleTextures);
        Assert.Equal(SongSelectionUILayout.SongBars.VisibleItems, list.VisibleRows);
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

    [Fact]
    public void TryCreate_AllArtPresent_ShouldAskTheListForNeonRows()
    {
        var skin = new NeonSkinMock();
        var list = new SongListDisplay();

        var view = skin.CreateView(list);

        Assert.NotNull(view);
        Assert.Equal(72, list.ThumbnailSize);
        Assert.Equal(128, list.FolderJacketSize);
        Assert.False(list.RenderTitleTextures);
        Assert.Equal(SongSelectionNeonLayout.Rows.Count, list.VisibleRows);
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
        Assert.Equal(0, list.FolderJacketSize);
        Assert.True(list.RenderTitleTextures);
        Assert.Equal(SongSelectionUILayout.SongBars.VisibleItems, list.VisibleRows);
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
        var recent = SongSelectionNeonLayout.Tabs.Slot(1, count: 6).Center;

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
