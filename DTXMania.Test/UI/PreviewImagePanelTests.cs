using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using DTXMania.Test.Helpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.UI;

[Trait("Category", "UI")]
public class PreviewImagePanelTests
{
    [Fact]
    public void Initialize_ShouldLoadDefaultAndPanelTextures()
    {
        var panel = new PreviewImagePanel();
        var mockDefault = new Mock<ITexture>();
        var mockPanel = new Mock<ITexture>();
        var rm = new Mock<IResourceManager>();
        rm.Setup(x => x.ResourceExists(TexturePath.DefaultPreview)).Returns(true);
        rm.Setup(x => x.LoadTexture(TexturePath.DefaultPreview)).Returns(mockDefault.Object);
        rm.Setup(x => x.ResourceExists(TexturePath.PreimagePanel)).Returns(true);
        rm.Setup(x => x.LoadTexture(TexturePath.PreimagePanel)).Returns(mockPanel.Object);

        panel.Initialize(rm.Object);

        rm.Verify(x => x.LoadTexture(TexturePath.DefaultPreview), Times.Once);
        rm.Verify(x => x.LoadTexture(TexturePath.PreimagePanel), Times.Once);
    }

    [Fact]
    public void UpdateSelectedSong_WithNonScoreNode_ShouldReleaseCurrentPreview()
    {
        var panel = new PreviewImagePanel();
        var preview = new Mock<ITexture>();
        SetField(panel, "_currentPreviewTexture", preview.Object);

        panel.UpdateSelectedSong(new SongListNode { Type = NodeType.Box, Title = "Folder" });

        preview.Verify(x => x.RemoveReference(), Times.Once);
        Assert.Null(GetField<ITexture>(panel, "_currentPreviewTexture"));
    }

    [Fact]
    public void ClearSelectedSong_ShouldReleasePreviewAndCancelPendingLoad()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var preview = new Mock<ITexture>();
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));
        SetField(panel, "_currentPreviewTexture", preview.Object);

        panel.ClearSelectedSong();
        panel.Update(PreviewImageWait * 2);

        Assert.Null(GetField<SongListNode>(panel, "_currentSong"));
        Assert.Null(GetField<ITexture>(panel, "_currentPreviewTexture"));
        Assert.Empty(loader.TextureRequests);
        preview.Verify(texture => texture.RemoveReference(), Times.Once);
    }

    [Fact]
    public void IsPreviewImageSettled_ShouldStayFalseUntilTheSelectedImageLoads()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        Assert.True(panel.IsPreviewImageSettled);

        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));
        Assert.False(panel.IsPreviewImageSettled);

        // Resting starts the load; the placeholder still shows while it decodes.
        panel.Update(PreviewImageWait);
        var request = Assert.Single(loader.TextureRequests);
        Assert.False(panel.IsPreviewImageSettled);

        Assert.True(request.Complete(new Mock<ITexture>().Object));
        Assert.True(panel.IsPreviewImageSettled);

        // A different selection starts over.
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));
        Assert.False(panel.IsPreviewImageSettled);
    }

    [Fact]
    public void Update_ShouldLoadImageOnlyAfterCursorRestsForPreviewImageWait()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var image = new Mock<ITexture>();
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));

        panel.Update(PreviewImageWait - 0.01);
        Assert.Empty(loader.TextureRequests);
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));

        panel.Update(0.01);
        var request = Assert.Single(loader.TextureRequests);
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
        // Decoded at the panel's content size, not the image's full size.
        Assert.InRange(request.ThumbnailSize, 1, 368);

        Assert.True(request.Complete(image.Object));
        Assert.Same(image.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
        Assert.True(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));

        // The load fires once per selection.
        panel.Update(PreviewImageWait);
        Assert.Single(loader.TextureRequests);
    }

    [Fact]
    public void Update_WhileListMoving_ShouldRestartRestWait()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));

        panel.Update(PreviewImageWait - 0.02);
        panel.IsListMoving = true;
        panel.Update(0.05);
        panel.IsListMoving = false;
        panel.Update(PreviewImageWait - 0.02);
        Assert.Empty(loader.TextureRequests);

        panel.Update(0.02);
        Assert.Single(loader.TextureRequests);
    }

    [Fact]
    public void Update_WhenListStartsMovingDuringLoad_ShouldDropImageAndReloadAtRest()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var image = new Mock<ITexture>();
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));
        panel.Update(PreviewImageWait);
        var inFlight = Assert.Single(loader.TextureRequests);

        // The list starts moving before the decode lands; it completes mid-scroll.
        panel.IsListMoving = true;
        panel.Update(0.016);
        Assert.False(inFlight.Complete(image.Object));
        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));

        // A reversal stops on the same song: once rested, the image loads again.
        panel.IsListMoving = false;
        panel.Update(PreviewImageWait);
        Assert.Equal(2, loader.TextureRequests.Count);
        Assert.True(loader.TextureRequests[1].Complete(image.Object));
        Assert.Same(image.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
    }

    [Fact]
    public void UpdateSelectedSong_WhenSelectionMovesDuringLoad_ShouldDropLateImage()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var lateImage = new Mock<ITexture>();
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));
        panel.Update(PreviewImageWait);
        var stale = Assert.Single(loader.TextureRequests);

        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));

        Assert.False(stale.Complete(lateImage.Object));
        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Update_WhenLoadFindsNoImage_ShouldShowDefaultOrPlaceholder(bool hasDefault)
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var defaultTexture = new Mock<ITexture>();
        if (hasDefault)
            SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));
        panel.Update(PreviewImageWait);

        Assert.True(Assert.Single(loader.TextureRequests).Complete(null));

        Assert.Same(hasDefault ? defaultTexture.Object : null, GetFieldValue(panel, "_currentPreviewTexture"));
        defaultTexture.Verify(x => x.AddReference(), hasDefault ? Times.Once() : Times.Never());
        Assert.Equal(hasDefault, InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
    }

    [Fact]
    public void UpdateSelectedSong_NullThenSameSong_ShouldRequireFreshRestWait()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var image = new Mock<ITexture>();
        var song = CreateScoreNodeInDirectory(Path.GetTempPath());
        panel.UpdateSelectedSong(song);
        panel.Update(PreviewImageWait);
        Assert.True(Assert.Single(loader.TextureRequests).Complete(image.Object));
        Assert.True(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));

        // The empty flat tab cleared the selection: content state resets with it.
        panel.UpdateSelectedSong(null);
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));

        // Re-selecting the same song (e.g. returning to the populated tab) waits
        // the full rest delay again — the completed load is never reused stale.
        panel.UpdateSelectedSong(song);
        panel.Update(0.01);
        Assert.Single(loader.TextureRequests);

        panel.Update(PreviewImageWait);
        Assert.Equal(2, loader.TextureRequests.Count);
    }

    [Fact]
    public void Update_WhenSongDirectoryHasNoJacket_ShouldKeepPlaceholderFallback()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-preview-no-jacket", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader };
            panel.UpdateSelectedSong(CreateScoreNodeInDirectory(dir));
            panel.Update(PreviewImageWait);

            var request = Assert.Single(loader.TextureRequests);
            // The real directory lookup finds no preview/jacket/banner candidate.
            Assert.Null(request.ResolvePath());
            Assert.True(request.Complete(null));

            // No default texture → the panel keeps its placeholder branch instead of
            // a stale image; the row itself still owns visibility upstream.
            Assert.True(GetField<bool>(panel, "_loadComplete"));
            Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
            Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void GetPanelBounds_WhenFrameTextureLoaded_ShouldUseTextureMetrics()
    {
        var panel = new PreviewImagePanel();
        var frameTexture = new Mock<ITexture>();
        frameTexture.SetupGet(x => x.Width).Returns(308);
        frameTexture.SetupGet(x => x.Height).Returns(308);

        SetField(panel, "_preimagePanelTexture", frameTexture.Object);
        InvokePrivateVoid(panel, "UpdatePositionAndSize");

        var panelBounds = InvokePrivate<Rectangle>(panel, "GetPanelBounds");
        var contentBounds = InvokePrivate<Rectangle>(panel, "GetContentBounds", panelBounds);

        Assert.Equal(new Rectangle(250, 34, 308, 308), panelBounds);
        Assert.Equal(new Rectangle(258, 42, 292, 292), contentBounds);
    }

    [Fact]
    public void HasStatusPanel_WhenDisabled_ShouldUseFallbackPositionAndMetrics()
    {
        var panel = new PreviewImagePanel
        {
            HasStatusPanel = false
        };

        var panelBounds = InvokePrivate<Rectangle>(panel, "GetPanelBounds");
        var contentBounds = InvokePrivate<Rectangle>(panel, "GetContentBounds", panelBounds);

        Assert.Equal(new Vector2(18, 88), panel.Position);
        Assert.Equal(new Vector2(368, 368), panel.Size);
        Assert.Equal(new Rectangle(18, 88, 368, 368), panelBounds);
        Assert.Equal(new Rectangle(55, 112, 294, 294), contentBounds);
    }

    [Fact]
    public void ShouldDisplayPreview_ShouldRequireScoreNodeFinishedLoadAndTexture()
    {
        var panel = new PreviewImagePanel();
        var texture = new Mock<ITexture>().Object;

        SetField(panel, "_currentSong", new SongListNode { Type = NodeType.Score, Title = "Song" });
        SetField(panel, "_currentPreviewTexture", texture);

        SetField(panel, "_loadComplete", false);
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));

        SetField(panel, "_loadComplete", true);
        Assert.True(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));

        SetField(panel, "_currentSong", new SongListNode { Type = NodeType.Box, Title = "Folder" });
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
    }

    [Fact]
    public void Update_WhenSongHasNoDirectory_ShouldUseDefaultTextureWithoutLoading()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var defaultTexture = new Mock<ITexture>();
        SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);

        panel.UpdateSelectedSong(new SongListNode { Type = NodeType.Score, Title = "NoPathSong" });
        panel.Update(PreviewImageWait);

        Assert.Empty(loader.TextureRequests);
        defaultTexture.Verify(x => x.AddReference(), Times.Once);
        Assert.Same(defaultTexture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
    }

    [Fact]
    public void FindPreviewImagePath_ShouldFindExistingPreviewAndSkipMissingDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-preview-load", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            var previewPath = Path.Combine(dir, "preview.jpg");
            File.WriteAllText(previewPath, "x");

            Assert.Equal(previewPath, PreviewImagePanel.FindPreviewImagePath(dir, Array.Empty<string>()));
            Assert.Null(PreviewImagePanel.FindPreviewImagePath(Path.Combine(dir, "missing"), Array.Empty<string>()));
            Assert.Null(PreviewImagePanel.FindPreviewImagePath(null, Array.Empty<string>()));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }



    [Fact]
    public void UpdateSelectedSong_WhenNodeIsNotScore_ShouldReleaseCurrentPreviewAndSkipLoading()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var existingPreview = new Mock<ITexture>();
        SetField(panel, "_currentPreviewTexture", existingPreview.Object);

        panel.UpdateSelectedSong(new SongListNode { Type = NodeType.Box, Title = "Folder" });
        panel.Update(PreviewImageWait * 2);

        existingPreview.Verify(x => x.RemoveReference(), Times.Once);
        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
        Assert.Empty(loader.TextureRequests);
    }

    [Fact]
    public void UpdateSelectedSong_WhenSongUnchanged_ShouldNotResetWaitOrReloadPreview()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var song = CreateScoreNodeInDirectory(Path.GetTempPath());

        panel.UpdateSelectedSong(song);
        panel.Update(PreviewImageWait - 0.02);
        panel.UpdateSelectedSong(song);
        panel.Update(0.02);

        Assert.Single(loader.TextureRequests);
    }

    [Fact]
    public void Initialize_WhenDefaultAndPanelTexturesUnavailable_ShouldLeaveTextureReferencesNull()
    {
        var panel = new PreviewImagePanel();
        var resourceManager = new Mock<IResourceManager>();

        resourceManager.Setup(x => x.LoadTexture(TexturePath.DefaultPreview)).Throws(new FileNotFoundException("missing default"));
        resourceManager.Setup(x => x.ResourceExists(TexturePath.PreimagePanel)).Returns(false);

        panel.Initialize(resourceManager.Object);

        Assert.Null(GetFieldValue(panel, "_defaultPreviewTexture"));
        Assert.Null(GetFieldValue(panel, "_preimagePanelTexture"));
        Assert.Equal(new Vector2(250, 34), panel.Position);
        Assert.Equal(new Vector2(292, 292), panel.Size);
    }

    [Fact]
    public void AssignDefaultPreviewTexture_WhenDefaultTextureMissing_ShouldClearCurrentPreview()
    {
        var panel = new PreviewImagePanel();
        var existingPreview = new Mock<ITexture>();

        SetField(panel, "_currentPreviewTexture", existingPreview.Object);
        SetField(panel, "_defaultPreviewTexture", null);

        InvokePrivateVoid(panel, "AssignDefaultPreviewTexture");

        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
        // Production expects callers to release the old preview before AssignDefaultPreviewTexture() runs.
        existingPreview.Verify(x => x.RemoveReference(), Times.Never);
    }

    [Fact]
    public void DrawPreviewContent_WhenDefaultTextureIsDisposed_ShouldClearDefaultReference()
    {
        var panel = new PreviewImagePanel();
        var disposedTexture = new Mock<ITexture>();
        disposedTexture
            .Setup(x => x.Draw(
                It.IsAny<SpriteBatch>(),
                It.IsAny<Rectangle>(),
                It.IsAny<Rectangle?>(),
                It.IsAny<Color>(),
                It.IsAny<float>(),
                It.IsAny<Vector2>(),
                It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Throws(new ObjectDisposedException("preview"));

        SetField(panel, "_currentSong", new SongListNode { Type = NodeType.Score, Title = "Song" });
        SetField(panel, "_loadComplete", true);
        SetField(panel, "_defaultPreviewTexture", disposedTexture.Object);

        InvokePrivateVoid(panel, "DrawPreviewContent", null!, new Rectangle(250, 34, 308, 308));

        Assert.Null(GetFieldValue(panel, "_defaultPreviewTexture"));
        Assert.False(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
    }

    [Fact]
    public void DrawPreviewContent_WhenCurrentPreviewIsDisposed_ShouldClearOnlyCurrentPreviewReference()
    {
        var panel = new PreviewImagePanel();
        var disposedPreview = new Mock<ITexture>();
        var defaultTexture = new Mock<ITexture>();

        disposedPreview
            .Setup(x => x.Draw(
                It.IsAny<SpriteBatch>(),
                It.IsAny<Rectangle>(),
                It.IsAny<Rectangle?>(),
                It.IsAny<Color>(),
                It.IsAny<float>(),
                It.IsAny<Vector2>(),
                It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Throws(new ObjectDisposedException("preview"));

        SetField(panel, "_currentSong", new SongListNode { Type = NodeType.Score, Title = "Song" });
        SetField(panel, "_loadComplete", true);
        SetField(panel, "_currentPreviewTexture", disposedPreview.Object);
        SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);

        InvokePrivateVoid(panel, "DrawPreviewContent", null!, new Rectangle(250, 34, 308, 308));

        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
        Assert.Same(defaultTexture.Object, GetField<ITexture>(panel, "_defaultPreviewTexture"));
    }

    [Fact]
    public void GetSongDirectoryFromNode_ShouldPreferChartPath_ThenFallbackToDirectoryPath()
    {
        var panel = new PreviewImagePanel();
        var chartDir = Path.Combine(Path.GetTempPath(), "dtx-preview-chart");
        var chartFile = Path.Combine(chartDir, "song.dtx");

        var withChart = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = new SongEntity { Charts = new List<SongChart> { new SongChart { FilePath = chartFile } } },
            DirectoryPath = "fallback-dir"
        };

        var fromChart = InvokePrivate<string>(panel, "GetSongDirectoryFromNode", withChart);
        Assert.Equal(chartDir, fromChart);

        var withFallback = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = new SongEntity { Charts = new List<SongChart>() },
            DirectoryPath = "fallback-dir"
        };

        var fromFallback = InvokePrivate<string>(panel, "GetSongDirectoryFromNode", withFallback);
        Assert.Equal("fallback-dir", fromFallback);
    }

    [Fact]
    public void ResolveSongDirectoryPath_WhenRelativeAndActiveRootConfigured_ShouldResolveToExistingDirectory()
    {
        var panel = new PreviewImagePanel();
        var root = Path.Combine(Path.GetTempPath(), "dtx-preview-root", Guid.NewGuid().ToString("N"));
        var relative = Path.Combine("genre", "song");
        var expected = Path.Combine(root, relative);
        Directory.CreateDirectory(expected);

        try
        {
            panel.ActiveSongRootPaths = [root];

            var resolved = ResolveDirectory(panel, relative);

            Assert.Equal(Path.GetFullPath(expected), resolved);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void ResolveSongDirectoryPath_WhenRelativePathExistsUnderMultipleRoots_ShouldUsePublishedRootOrder()
    {
        var panel = new PreviewImagePanel();
        var parent = Path.Combine(
            Path.GetTempPath(),
            "dtx-preview-root-order",
            Guid.NewGuid().ToString("N"));
        var firstRoot = Path.Combine(parent, "first");
        var secondRoot = Path.Combine(parent, "second");
        var relative = Path.Combine("genre", "song");
        var firstExpected = Path.Combine(firstRoot, relative);
        Directory.CreateDirectory(firstExpected);
        Directory.CreateDirectory(Path.Combine(secondRoot, relative));

        try
        {
            panel.ActiveSongRootPaths = [firstRoot, secondRoot];

            var resolved = ResolveDirectory(panel, relative);

            Assert.Equal(Path.GetFullPath(firstExpected), resolved);
        }
        finally
        {
            if (Directory.Exists(parent))
                Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void ResolveSongDirectoryPath_WhenAllFallbacksReceiveInvalidPath_ShouldReturnOriginalValue()
    {
        var panel = new PreviewImagePanel();
        var invalidPath = "invalid\0preview";

        panel.ActiveSongRootPaths = [Path.GetTempPath()];

        var resolved = ResolveDirectory(panel, invalidPath);

        Assert.Equal(invalidPath, resolved);
    }

    [Fact]
    public void FindPreviewImageFile_ShouldFindPreviewByKnownNamesAndExtensions()
    {
        var panel = new PreviewImagePanel();
        var dir = Path.Combine(Path.GetTempPath(), "dtx-preview-find", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "jacket.jpg"), "x");
            File.WriteAllText(Path.Combine(dir, "preview.bmp"), "x");

            var found = PreviewImagePanel.FindPreviewImagePath(dir, Array.Empty<string>());

            Assert.EndsWith(Path.Combine("preview.bmp"), found);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void FindPreviewImageFile_WhenNoKnownPreviewExists_ShouldReturnNull()
    {
        var panel = new PreviewImagePanel();
        var dir = Path.Combine(Path.GetTempPath(), "dtx-preview-none", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");

            var found = PreviewImagePanel.FindPreviewImagePath(dir, Array.Empty<string>());

            Assert.Null(found);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void DrawBackground_WhenFrameTextureIsLoaded_ShouldUseNaturalTextureBounds()
    {
        var panel = new PreviewImagePanel();
        var frameTexture = new Mock<ITexture>();
        Rectangle? drawnBounds = null;

        frameTexture.SetupGet(x => x.Width).Returns(308);
        frameTexture.SetupGet(x => x.Height).Returns(308);
        frameTexture
            .Setup(x => x.Draw(
                It.IsAny<SpriteBatch>(),
                It.IsAny<Rectangle>(),
                It.IsAny<Rectangle?>(),
                It.IsAny<Color>(),
                It.IsAny<float>(),
                It.IsAny<Vector2>(),
                It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Callback<SpriteBatch, Rectangle, Rectangle?, Color, float, Vector2, SpriteEffects, float>(
                (_, destination, _, _, _, _, _, _) => drawnBounds = destination);

        SetField(panel, "_preimagePanelTexture", frameTexture.Object);

        InvokePrivateVoid(panel, "DrawBackground", null!, new Rectangle(10, 20, 400, 400));

        Assert.Equal(new Rectangle(10, 20, 308, 308), drawnBounds);
    }

    [Fact]
    public void DrawPreviewContent_WhenPreviewDrawThrowsUnexpectedException_ShouldKeepTextureReference()
    {
        var panel = new PreviewImagePanel();
        var previewTexture = new Mock<ITexture>();

        previewTexture
            .Setup(x => x.Draw(
                It.IsAny<SpriteBatch>(),
                It.IsAny<Rectangle>(),
                It.IsAny<Rectangle?>(),
                It.IsAny<Color>(),
                It.IsAny<float>(),
                It.IsAny<Vector2>(),
                It.IsAny<SpriteEffects>(),
                It.IsAny<float>()))
            .Throws(new InvalidOperationException("boom"));

        SetField(panel, "_currentSong", new SongListNode { Type = NodeType.Score, Title = "Song" });
        SetField(panel, "_loadComplete", true);
        SetField(panel, "_currentPreviewTexture", previewTexture.Object);

        var exception = Record.Exception(() => InvokePrivateVoid(panel, "DrawPreviewContent", null!, new Rectangle(250, 34, 308, 308)));

        Assert.Null(exception);
        Assert.Same(previewTexture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
    }

    [Fact]
    public void Dispose_ShouldReleaseCurrentDefaultAndFrameTextures()
    {
        var panel = new PreviewImagePanel();
        var currentPreview = new Mock<ITexture>();
        var defaultPreview = new Mock<ITexture>();
        var frameTexture = new Mock<ITexture>();

        SetField(panel, "_currentPreviewTexture", currentPreview.Object);
        SetField(panel, "_defaultPreviewTexture", defaultPreview.Object);
        SetField(panel, "_preimagePanelTexture", frameTexture.Object);

        panel.Dispose();

        currentPreview.Verify(x => x.RemoveReference(), Times.Once);
        defaultPreview.Verify(x => x.RemoveReference(), Times.Once);
        frameTexture.Verify(x => x.RemoveReference(), Times.Once);
        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
        Assert.Null(GetFieldValue(panel, "_defaultPreviewTexture"));
        Assert.Null(GetFieldValue(panel, "_preimagePanelTexture"));
    }

    [Fact]
    public void LoadDefaultPreviewTexture_WhenResourceManagerIsNull_ShouldLeaveDefaultPreviewNull()
    {
        var panel = new PreviewImagePanel();
        SetField(panel, "_resourceManager", null);

        InvokePrivateVoid(panel, "LoadDefaultPreviewTexture");

        Assert.Null(GetFieldValue(panel, "_defaultPreviewTexture"));
    }

    [Fact]
    public void LoadDefaultPreviewTexture_WhenLoadTextureThrows_ShouldLeaveDefaultPreviewNull()
    {
        var panel = new PreviewImagePanel();
        var rm = new Mock<IResourceManager>();
        rm.Setup(x => x.ResourceExists(TexturePath.DefaultPreview)).Returns(true);
        rm.Setup(x => x.LoadTexture(TexturePath.DefaultPreview))
            .Throws(new FileNotFoundException("default preview missing"));

        SetField(panel, "_resourceManager", rm.Object);

        InvokePrivateVoid(panel, "LoadDefaultPreviewTexture");

        Assert.Null(GetFieldValue(panel, "_defaultPreviewTexture"));
    }

    [Fact]
    public void LoadDefaultPreviewTexture_WhenSkinLacksCxDefault_ShouldFallBackToNxPreimageDefault()
    {
        // The default System skin ships only NX's "5_preimage default.png" (issue #215).
        var panel = new PreviewImagePanel();
        var nxDefault = new Mock<ITexture>();
        var rm = new Mock<IResourceManager>();
        rm.Setup(x => x.ResourceExists(TexturePath.ResultDefaultPreview)).Returns(true);
        rm.Setup(x => x.LoadTexture(TexturePath.ResultDefaultPreview)).Returns(nxDefault.Object);

        SetField(panel, "_resourceManager", rm.Object);

        InvokePrivateVoid(panel, "LoadDefaultPreviewTexture");

        Assert.Same(nxDefault.Object, GetFieldValue(panel, "_defaultPreviewTexture"));
        rm.Verify(x => x.LoadTexture(TexturePath.DefaultPreview), Times.Never);
    }

    [Fact]
    public void LoadDefaultPreviewTexture_WhenSkinHasNoDefault_ShouldNotLoadWhiteFallback()
    {
        var panel = new PreviewImagePanel();
        var rm = new Mock<IResourceManager>();

        SetField(panel, "_resourceManager", rm.Object);

        InvokePrivateVoid(panel, "LoadDefaultPreviewTexture");

        Assert.Null(GetFieldValue(panel, "_defaultPreviewTexture"));
        rm.Verify(x => x.LoadTexture(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void LoadPreimagePanelTexture_WhenResourceExistsReturnsFalse_ShouldLeavePanelTextureNull()
    {
        var panel = new PreviewImagePanel();
        var rm = new Mock<IResourceManager>();
        rm.Setup(x => x.ResourceExists(TexturePath.PreimagePanel)).Returns(false);

        SetField(panel, "_resourceManager", rm.Object);

        InvokePrivateVoid(panel, "LoadPreimagePanelTexture");

        Assert.Null(GetFieldValue(panel, "_preimagePanelTexture"));
        rm.Verify(x => x.LoadTexture(TexturePath.PreimagePanel), Times.Never);
    }

    [Fact]
    public void LoadPreimagePanelTexture_WhenLoadTextureThrows_ShouldLeavePanelTextureNull()
    {
        var panel = new PreviewImagePanel();
        var rm = new Mock<IResourceManager>();
        rm.Setup(x => x.ResourceExists(TexturePath.PreimagePanel)).Returns(true);
        rm.Setup(x => x.LoadTexture(TexturePath.PreimagePanel))
            .Throws(new InvalidOperationException("panel texture corrupted"));

        SetField(panel, "_resourceManager", rm.Object);

        InvokePrivateVoid(panel, "LoadPreimagePanelTexture");

        Assert.Null(GetFieldValue(panel, "_preimagePanelTexture"));
    }

    [Fact]
    public void AssignDefaultPreviewTexture_WhenDefaultPreviewPresent_ShouldAddReferenceAndAssign()
    {
        var panel = new PreviewImagePanel();
        var defaultTexture = new Mock<ITexture>();

        SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);

        InvokePrivateVoid(panel, "AssignDefaultPreviewTexture");

        defaultTexture.Verify(x => x.AddReference(), Times.Once);
        Assert.Same(defaultTexture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
    }

    [Fact]
    public void GetSongDirectoryFromNode_WhenDatabaseSongHasChartPath_ShouldReturnChartDirectory()
    {
        var panel = new PreviewImagePanel();
        var chartFile = Path.Combine("DTXFiles", "genre", "song", "chart.dtx");
        var node = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = new SongEntity
            {
                Charts = new List<SongChart> { new SongChart { FilePath = chartFile } }
            },
            DirectoryPath = "should-not-use-this"
        };

        var result = InvokePrivate<string>(panel, "GetSongDirectoryFromNode", node);

        Assert.Equal(Path.GetDirectoryName(chartFile), result);
    }

    [Fact]
    public void GetSongDirectoryFromNode_WhenChartPathMissing_ShouldFallbackToDirectoryPath()
    {
        var panel = new PreviewImagePanel();
        var node = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = new SongEntity { Charts = new List<SongChart>() },
            DirectoryPath = "fallback-directory"
        };

        var result = InvokePrivate<string>(panel, "GetSongDirectoryFromNode", node);

        Assert.Equal("fallback-directory", result);
    }

    [Fact]
    public void ResolveSongDirectoryPath_WhenRelativePathExistsUnderActiveRoot_ShouldResolveToThatPath()
    {
        var panel = new PreviewImagePanel();
        var root = Path.Combine(Path.GetTempPath(), "dtx-resolve-root", Guid.NewGuid().ToString("N"));
        var relative = Path.Combine("category", "songname");
        var expected = Path.Combine(root, relative);
        Directory.CreateDirectory(expected);

        try
        {
            panel.ActiveSongRootPaths = [root];

            var result = ResolveDirectory(panel, relative);

            Assert.Equal(Path.GetFullPath(expected), result);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void FindPreviewImageFile_ShouldSearchInOrderPreviewJacketBanner()
    {
        var panel = new PreviewImagePanel();
        var dir = Path.Combine(Path.GetTempPath(), "dtx-search-order", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "jacket.png"), "jacket");
            File.WriteAllText(Path.Combine(dir, "banner.jpg"), "banner");

            var found = PreviewImagePanel.FindPreviewImagePath(dir, Array.Empty<string>());

            Assert.EndsWith(Path.Combine(dir, "jacket.png"), found);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void FindPreviewImageFile_ShouldPrioritizePreviewOverJacket()
    {
        var panel = new PreviewImagePanel();
        var dir = Path.Combine(Path.GetTempPath(), "dtx-priority", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "preview.png"), "preview");
            File.WriteAllText(Path.Combine(dir, "jacket.jpg"), "jacket");

            var found = PreviewImagePanel.FindPreviewImagePath(dir, Array.Empty<string>());

            Assert.EndsWith(Path.Combine(dir, "preview.png"), found);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// HPA-1020: a lone uppercase JACKET.PNG with no #PREIMAGE must resolve
    /// through the conventional-image fallback (exact-first lookup with a
    /// unique case-insensitive match), preserving the missing-asset null when
    /// nothing matches.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    [Fact]
    public void FindPreviewImageFile_WhenOnlyUppercaseJacketExists_ShouldResolveFallback()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-uppercase-jacket", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "JACKET.PNG"), "jacket");

            var found = PreviewImagePanel.FindPreviewImagePath(dir, Array.Empty<string>());

            Assert.NotNull(found);
            Assert.True(File.Exists(found));
            Assert.Equal("JACKET.PNG", Path.GetFileName(found!), StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// HPA-1020: the existing candidate priority survives resolution — an
    /// exact preview.jpg beats an uppercase JACKET.PNG fallback.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    [Fact]
    public void FindPreviewImageFile_WhenExactPreviewAndUppercaseJacketExist_ShouldPreferExactPreview()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-exact-priority", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "preview.jpg"), "preview");
            File.WriteAllText(Path.Combine(dir, "JACKET.PNG"), "jacket");

            var found = PreviewImagePanel.FindPreviewImagePath(dir, Array.Empty<string>());

            Assert.NotNull(found);
            Assert.EndsWith(Path.Combine(dir, "preview.jpg"), found!);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void ClearDisposedTextureReference_WhenMatchesCurrentPreview_ShouldClearCurrentPreviewOnly()
    {
        var panel = new PreviewImagePanel();
        var currentTexture = new Mock<ITexture>();
        var defaultTexture = new Mock<ITexture>();

        SetField(panel, "_currentPreviewTexture", currentTexture.Object);
        SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);

        InvokePrivateVoid(panel, "ClearDisposedTextureReference", currentTexture.Object);

        Assert.Null(GetFieldValue(panel, "_currentPreviewTexture"));
        Assert.Same(defaultTexture.Object, GetField<ITexture>(panel, "_defaultPreviewTexture"));
    }

    [Fact]
    public void ClearDisposedTextureReference_WhenMatchesDefaultPreview_ShouldClearDefaultPreviewOnly()
    {
        var panel = new PreviewImagePanel();
        var currentTexture = new Mock<ITexture>();
        var defaultTexture = new Mock<ITexture>();

        SetField(panel, "_currentPreviewTexture", currentTexture.Object);
        SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);

        InvokePrivateVoid(panel, "ClearDisposedTextureReference", defaultTexture.Object);

        Assert.Same(currentTexture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
        Assert.Null(GetFieldValue(panel, "_defaultPreviewTexture"));
    }

    [Fact]
    public void OnDraw_WhenNotVisible_ShouldReturnEarly()
    {
        var panel = new PreviewImagePanel { Visible = false };
        var frameTexture = new Mock<ITexture>();

        SetField(panel, "_preimagePanelTexture", frameTexture.Object);

        InvokePrivateVoid(panel, "OnDraw", null!, 0.016);

        frameTexture.Verify(x => x.Draw(
            It.IsAny<SpriteBatch>(),
            It.IsAny<Rectangle>(),
            It.IsAny<Rectangle?>(),
            It.IsAny<Color>(),
            It.IsAny<float>(),
            It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(),
            It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawPlaceholder_WhenWhitePixelIsNull_ShouldReturnEarly()
    {
        var panel = new PreviewImagePanel();
        SetField(panel, "_whitePixel", null);

        var exception = Record.Exception(() =>
            InvokePrivateVoid(panel, "DrawPlaceholder", null!, new Rectangle(0, 0, 100, 100)));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawBackground_WhenPanelTextureIsNullAndWhitePixelIsNull_ShouldReturnEarly()
    {
        var panel = new PreviewImagePanel();
        SetField(panel, "_preimagePanelTexture", null);
        SetField(panel, "_whitePixel", null);

        var exception = Record.Exception(() =>
            InvokePrivateVoid(panel, "DrawBackground", null!, new Rectangle(0, 0, 100, 100)));

        Assert.Null(exception);
    }

    [Fact]
    public void WhitePixel_ShouldGetAndSetValue()
    {
        var panel = new PreviewImagePanel();

        panel.WhitePixel = null;
        Assert.Null(panel.WhitePixel);

        // We can't easily create a real Texture2D in a unit test,
        // so we just verify the property getter/setter logic works with null
    }

    [Fact]
    public void ActiveSongRootPaths_ShouldCopyCallerCollection()
    {
        var panel = new PreviewImagePanel();
        var rootPaths = new List<string> { "/test/songs", "/test/more-songs" };

        panel.ActiveSongRootPaths = rootPaths;
        rootPaths.Clear();

        Assert.Equal(["/test/songs", "/test/more-songs"], panel.ActiveSongRootPaths);
    }


    private static string? ResolveWithChartPicture(string dir, string previewImage) =>
        PreviewImagePanel.ResolveLocalPreviewImage(
            new SongChart { FilePath = Path.Combine(dir, "song.dtx"), PreviewImage = previewImage },
            dir,
            Array.Empty<string>());

    [Fact]
    public void ResolveLocalPreviewImage_ShouldPreferChartPictureOverConventionalPreview()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-chart-picture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var chartPicture = Path.Combine(dir, "cover.png");
            File.WriteAllBytes(chartPicture, Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(dir, "preview.jpg"), Array.Empty<byte>());

            var found = ResolveWithChartPicture(dir, "cover.png");

            Assert.Equal(chartPicture, found);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ResolveLocalPreviewImage_WhenNamedChartPictureIsMissing_ShouldFallThroughToPreview()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-chart-picture-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var preview = Path.Combine(dir, "preview.jpg");
            File.WriteAllBytes(preview, Array.Empty<byte>());

            var found = ResolveWithChartPicture(dir, "absent.png");

            Assert.Equal(preview, found);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void ResolveLocalPreviewImage_WhenChartPictureDiffersInCase_ShouldFindIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-chart-picture-case-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var onDisk = Path.Combine(dir, "COVER.PNG");
            File.WriteAllBytes(onDisk, Array.Empty<byte>());

            var found = ResolveWithChartPicture(dir, "cover.png");

            Assert.NotNull(found);
            Assert.True(File.Exists(found));
            Assert.Equal("COVER.PNG", Path.GetFileName(found!), StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void UpdateSelectedSong_OnLocalSong_ShouldLoadChartPreimageBeforeConventionalPreview()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-chart-panel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var chartPicture = Path.Combine(dir, "cover.png");
            File.WriteAllBytes(chartPicture, Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(dir, "preview.jpg"), Array.Empty<byte>());
            var chart = new SongChart
            {
                FilePath = Path.Combine(dir, "song.dtx"),
                PreviewImage = "cover.png"
            };
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                ExistingCharts = new[] { chart },
                DatabaseChart = chart,
                DirectoryPath = dir
            };
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader };

            panel.UpdateSelectedSong(node);
            panel.Update(PreviewImageWait);

            var request = Assert.Single(loader.TextureRequests);
            Assert.Equal(chartPicture, request.ResolvePath());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void UpdateSelectedSong_WhenNamedChartPictureIsMissing_ShouldFallThroughToConventionalPreview()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dtx-chart-panel-fallthrough-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var preview = Path.Combine(dir, "preview.jpg");
            File.WriteAllBytes(preview, Array.Empty<byte>());
            var chart = new SongChart
            {
                FilePath = Path.Combine(dir, "song.dtx"),
                PreviewImage = "absent.png"
            };
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                ExistingCharts = new[] { chart },
                DatabaseChart = chart,
                DirectoryPath = dir
            };
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader };

            panel.UpdateSelectedSong(node);
            panel.Update(PreviewImageWait);

            var request = Assert.Single(loader.TextureRequests);
            Assert.Equal(preview, request.ResolvePath());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }


    [Fact]
    public void UpdateSelectedSong_WhenChartPictureIsParentRelative_ShouldResolveAboveTheChartDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-panel-parent-" + Guid.NewGuid().ToString("N"));
        var charts = Path.Combine(root, "song", "charts");
        Directory.CreateDirectory(charts);
        try
        {
            var cover = Path.Combine(root, "song", "cover.png");
            File.WriteAllBytes(cover, Array.Empty<byte>());
            var chart = new SongChart
            {
                FilePath = Path.Combine(charts, "1.dtx"),
                PreviewImage = "../cover.png"
            };
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                ExistingCharts = new[] { chart },
                DatabaseChart = chart,
                DirectoryPath = Path.Combine(root, "song")
            };
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader };

            panel.UpdateSelectedSong(node);
            panel.Update(PreviewImageWait);

            var request = Assert.Single(loader.TextureRequests);
            Assert.Equal(Path.GetFullPath(cover), request.ResolvePath());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void UpdateSelectedSong_OnAViewExcludingThePrimaryChart_ShouldResolveTheSameChartAsTheRow()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-panel-view-" + Guid.NewGuid().ToString("N"));
        var dirA = Path.Combine(root, "folderA");
        var dirB = Path.Combine(root, "folderB");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        try
        {
            var pictureA = Path.Combine(dirA, "a.png");
            var pictureB = Path.Combine(dirB, "b.png");
            File.WriteAllBytes(pictureA, Array.Empty<byte>());
            File.WriteAllBytes(pictureB, Array.Empty<byte>());
            var chartA = new SongChart
            {
                FilePath = Path.Combine(dirA, "1.dtx"),
                PreviewImage = "a.png",
                DrumLevel = 300
            };
            var chartB = new SongChart
            {
                FilePath = Path.Combine(dirB, "2.dtx"),
                PreviewImage = "b.png",
                DrumLevel = 500
            };
            var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chartA, chartB } };
            chartA.Song = song;
            chartB.Song = song;
            var libraryNode = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                DatabaseSong = song,
                DatabaseChart = chartA,
                ExistingCharts = new[] { chartA, chartB },
                DirectoryPath = root
            };
            var view = SongGroupBuilder.CreateView(
                libraryNode, new[] { chartA, chartB }, new[] { 1 });

            var rowLoader = new FakeBackgroundAssetLoader();
            var display = new SongListDisplay { AssetLoader = rowLoader };
            display.CurrentList = new List<SongListNode> { view };
            InvokePrivate<object?>(display, "UpdateBarCache");
            var rowPath = Assert.Single(rowLoader.TextureRequests).ResolvePath();

            var panelLoader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = panelLoader };
            panel.UpdateSelectedSong(view);
            panel.Update(PreviewImageWait);
            var panelPath = Assert.Single(panelLoader.TextureRequests).ResolvePath();

            Assert.Equal(Path.GetFullPath(pictureA), rowPath);
            Assert.Equal(rowPath, panelPath);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }


    [Fact]
    public void UpdateSelectedSong_WhenRootedChartPictureCaseDiffers_ShouldUseLookupFallback()
    {
        var directory = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-panel-rooted-case-" + Guid.NewGuid().ToString("N")));
        var pictureDirectory = Path.Combine(directory, "art");
        var authored = Path.Combine(pictureDirectory, "cover.png");
        var actual = Path.Combine(pictureDirectory, "Cover.PNG");
        var files = new HashSet<string>(StringComparer.Ordinal) { actual };
        var chart = new SongChart
        {
            FilePath = Path.Combine(directory, "song.dtx"),
            PreviewImage = authored
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseChart = chart,
            ExistingCharts = new[] { chart },
            DirectoryPath = directory
        };
        try
        {
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel
            {
                AssetLoader = loader,
                PreviewImageFileExists = path => files.Contains(path),
                PreviewImageDirectoryEntries = dir => files.Where(file =>
                    string.Equals(Path.GetDirectoryName(file), dir, StringComparison.Ordinal))
            };

            panel.UpdateSelectedSong(node);
            panel.Update(PreviewImageWait);

            var request = Assert.Single(loader.TextureRequests);
            Assert.Equal(actual, request.ResolvePath());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateSelectedSong_WhenCaseDriftedDirectoryAndName_ShouldResolveTheSameFileAsTheRow(bool rooted)
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-panel-case-dir-" + Guid.NewGuid().ToString("N")));
        var charts = Path.Combine(root, "song", "charts");
        var actual = Path.Combine(root, "song", "art", "Cover.PNG");
        var authored = rooted
            ? Path.Combine(root, "song", "ART", "cover.png")
            : "../ART/cover.png";
        var tree = new VirtualFileTree().AddFile(actual);
        var chart = new SongChart
        {
            FilePath = Path.Combine(charts, "1.dtx"),
            PreviewImage = authored
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseChart = chart,
            ExistingCharts = new[] { chart },
            DirectoryPath = Path.Combine(root, "song")
        };

        var shared = SongBarRenderer.GetResolvedPreviewImagePath(
            node, tree.Exists, tree.ListEntries, tree.DirectoryExists);

        var rowLoader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay
        {
            AssetLoader = rowLoader,
            PreviewImageFileExists = tree.Exists,
            PreviewImageDirectoryEntries = tree.ListEntries,
            PreviewImageDirectoryExists = tree.DirectoryExists
        };
        display.CurrentList = new List<SongListNode> { node };
        InvokePrivate<object?>(display, "UpdateBarCache");
        var rowPath = Assert.Single(rowLoader.TextureRequests).ResolvePath();

        var panelLoader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel
        {
            AssetLoader = panelLoader,
            PreviewImageFileExists = tree.Exists,
            PreviewImageDirectoryEntries = tree.ListEntries,
            PreviewImageDirectoryExists = tree.DirectoryExists
        };
        panel.UpdateSelectedSong(node);
        panel.Update(PreviewImageWait);
        var panelPath = Assert.Single(panelLoader.TextureRequests).ResolvePath();

        Assert.Equal(actual, shared);
        Assert.Equal(shared, rowPath);
        Assert.Equal(shared, panelPath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateSelectedSong_WhenAnExactAncestorCannotBeListed_ShouldResolveTheSameFileAsTheRow(bool rooted)
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-panel-traverse-only-" + Guid.NewGuid().ToString("N")));
        var blocked = Path.Combine(root, "songs");
        var charts = Path.Combine(blocked, "song", "charts");
        var actual = Path.Combine(blocked, "song", "art", "Cover.PNG");
        var authored = rooted
            ? Path.Combine(blocked, "song", "ART", "cover.png")
            : "../ART/cover.png";
        var tree = new VirtualFileTree()
            .AddFile(actual)
            .WithoutListing(blocked);
        var chart = new SongChart
        {
            FilePath = Path.Combine(charts, "1.dtx"),
            PreviewImage = authored
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseChart = chart,
            ExistingCharts = new[] { chart },
            DirectoryPath = Path.Combine(blocked, "song")
        };

        var shared = SongBarRenderer.GetResolvedPreviewImagePath(
            node, tree.Exists, tree.ListEntries, tree.DirectoryExists);

        var rowLoader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay
        {
            AssetLoader = rowLoader,
            PreviewImageFileExists = tree.Exists,
            PreviewImageDirectoryEntries = tree.ListEntries,
            PreviewImageDirectoryExists = tree.DirectoryExists
        };
        display.CurrentList = new List<SongListNode> { node };
        InvokePrivate<object?>(display, "UpdateBarCache");
        var rowPath = Assert.Single(rowLoader.TextureRequests).ResolvePath();

        var panelLoader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel
        {
            AssetLoader = panelLoader,
            PreviewImageFileExists = tree.Exists,
            PreviewImageDirectoryEntries = tree.ListEntries,
            PreviewImageDirectoryExists = tree.DirectoryExists
        };
        panel.UpdateSelectedSong(node);
        panel.Update(PreviewImageWait);
        var panelPath = Assert.Single(panelLoader.TextureRequests).ResolvePath();

        Assert.Equal(actual, shared);
        Assert.Equal(shared, rowPath);
        Assert.Equal(shared, panelPath);
    }

    [Fact]
    public async Task UpdateSelectedSong_OnOnlineRow_ShouldFetchPictureAfterTheRestWait()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-online-panel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (library, handler, _) = await OnlinePreviewFixture.AdoptAsync(
            root, OnlinePreviewFixture.ListJson(OnlinePreviewFixture.SongJson("song-1")));
        try
        {
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader, OnlineLibrary = library };
            var row = Assert.Single(OnlinePreviewFixture.OnlineRows(library));

            panel.UpdateSelectedSong(row);
            panel.Update(PreviewImageWait - 0.01);
            Assert.Empty(loader.TextureRequests);

            panel.Update(0.02);
            var request = Assert.Single(loader.TextureRequests);
            var path = await request.ResolvePathAsync(CancellationToken.None);
            Assert.NotNull(path);
            Assert.EndsWith("-song-1-image.png", path);
            var picture = new Mock<ITexture>();
            Assert.True(request.IsStillWanted());
            request.OnLoaded(new TextureLoadResult(picture.Object, path, false));

            Assert.Same(picture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
            Assert.True(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
            Assert.Single(handler.RequestsTo("/song-1/image"));
        }
        finally
        {
            library.Dispose();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task UpdateSelectedSong_OnOnlineRowWithoutImage_ShouldShowDefaultWithoutAsking()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-online-panel-noimage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (library, handler, _) = await OnlinePreviewFixture.AdoptAsync(
            root, OnlinePreviewFixture.ListJson(OnlinePreviewFixture.SongJson("song-1", image: false)));
        try
        {
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader, OnlineLibrary = library };
            var defaultTexture = new Mock<ITexture>();
            SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);
            var row = Assert.Single(OnlinePreviewFixture.OnlineRows(library));

            panel.UpdateSelectedSong(row);
            panel.Update(PreviewImageWait * 2);

            Assert.Empty(loader.TextureRequests);
            Assert.Empty(handler.RequestsTo("/song-1/image"));
            defaultTexture.Verify(texture => texture.AddReference(), Times.Once);
            Assert.Same(defaultTexture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
            Assert.True(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
        }
        finally
        {
            library.Dispose();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task UpdateSelectedSong_OnOnlineRowWhenPictureFetchFails_ShouldShowDefault()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-online-panel-fail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var songJson = OnlinePreviewFixture.SongJson("song-1");
        var (library, handler, _) = await OnlinePreviewFixture.AdoptAsync(
            root, OnlinePreviewFixture.ListJson(songJson),
            respond: (request, _, _) =>
            {
                if (OnlinePreviewFixture.IsListRequest(request))
                    return Task.FromResult(OnlinePreviewFixture.JsonResponse(OnlinePreviewFixture.ListJson(songJson)));
                return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            });
        try
        {
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader, OnlineLibrary = library };
            var defaultTexture = new Mock<ITexture>();
            SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);
            var row = Assert.Single(OnlinePreviewFixture.OnlineRows(library));

            panel.UpdateSelectedSong(row);
            panel.Update(PreviewImageWait);
            var request = Assert.Single(loader.TextureRequests);
            var path = await request.ResolvePathAsync(CancellationToken.None);
            Assert.Null(path);
            Assert.True(request.IsStillWanted());
            request.OnLoaded(new TextureLoadResult(null, path, false));

            Assert.Single(handler.RequestsTo("/song-1/image"));
            defaultTexture.Verify(texture => texture.AddReference(), Times.Once);
            Assert.Same(defaultTexture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
            Assert.True(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
        }
        finally
        {
            library.Dispose();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task UpdateSelectedSong_OnOnlineRowWithBrokenPicture_ShouldShowDefault()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-online-panel-broken-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (library, handler, _) = await OnlinePreviewFixture.AdoptAsync(
            root,
            OnlinePreviewFixture.ListJson(OnlinePreviewFixture.SongJson("song-1")),
            respond: OnlinePreviewFixture.RespondWith(
                OnlinePreviewFixture.ListJson(OnlinePreviewFixture.SongJson("song-1")),
                imageBytes: new byte[] { 0x00, 0x01, 0x02 }));
        try
        {
            var loader = new FakeBackgroundAssetLoader();
            var panel = new PreviewImagePanel { AssetLoader = loader, OnlineLibrary = library };
            var defaultTexture = new Mock<ITexture>();
            SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);
            var row = Assert.Single(OnlinePreviewFixture.OnlineRows(library));

            panel.UpdateSelectedSong(row);
            panel.Update(PreviewImageWait);
            var request = Assert.Single(loader.TextureRequests);
            var path = await request.ResolvePathAsync(CancellationToken.None);
            Assert.NotNull(path);
            Assert.True(request.IsStillWanted());
            request.OnLoaded(new TextureLoadResult(null, path, true));

            Assert.Single(handler.RequestsTo("/song-1/image"));
            defaultTexture.Verify(texture => texture.AddReference(), Times.Once);
            Assert.Same(defaultTexture.Object, GetField<ITexture>(panel, "_currentPreviewTexture"));
            Assert.True(InvokePrivate<bool>(panel, "ShouldDisplayPreview"));
        }
        finally
        {
            library.Dispose();
            Directory.Delete(root, true);
        }
    }

    private static T InvokePrivate<T>(object target, string methodName, params object[] args)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return (T)method!.Invoke(target, args)!;
    }

    private static T InvokeStatic<T>(string methodName, params object[] args)
    {
        var method = typeof(PreviewImagePanel).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return (T)method!.Invoke(null, args)!;
    }

    private static string ResolveDirectory(PreviewImagePanel panel, string songDirectory)
        => InvokeStatic<string>("ResolveSongDirectoryPath", songDirectory, panel.ActiveSongRootPaths);

    [Fact]
    public void ShownPreview_ShouldAppearOnceTheSelectedJacketLoads()
    {
        var loader = new FakeBackgroundAssetLoader();
        var panel = new PreviewImagePanel { AssetLoader = loader };
        var image = new Mock<ITexture>();
        panel.UpdateSelectedSong(CreateScoreNodeInDirectory(Path.GetTempPath()));
        panel.Update(PreviewImageWait);
        Assert.Null(panel.ShownPreview);

        Assert.True(Assert.Single(loader.TextureRequests).Complete(image.Object));

        Assert.Same(image.Object, panel.ShownPreview);
    }

    [Fact]
    public void ShownPreview_ForAFolder_ShouldBeNullWhileTheDefaultStaysReadable()
    {
        var panel = new PreviewImagePanel();
        var defaultTexture = new Mock<ITexture>();
        SetField(panel, "_defaultPreviewTexture", defaultTexture.Object);

        panel.UpdateSelectedSong(new SongListNode { Type = NodeType.Box, Title = "Folder" });

        Assert.Null(panel.ShownPreview);
        Assert.Same(defaultTexture.Object, panel.DefaultPreview);
    }

    private const double PreviewImageWait = DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Timing.PreviewImageWaitSeconds;

    private static SongListNode CreateScoreNodeInDirectory(string directory)
        => new() { Type = NodeType.Score, Title = "Song", DirectoryPath = directory };

    private static void InvokePrivateVoid(object target, string methodName, params object?[] args)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(target, args);
    }

    private static void SetField(object target, string fieldName, object? value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field!.SetValue(target, value);
    }

    private static T GetField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T)field!.GetValue(target)!;
    }

    private static object? GetFieldValue(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return field!.GetValue(target);
    }

    [Fact]
    public void ActiveSongRootPaths_WhenSetToNull_ShouldDefaultToEmptyArray()
    {
        var panel = new PreviewImagePanel();

        panel.ActiveSongRootPaths = null;

        Assert.Empty(panel.ActiveSongRootPaths);
    }

    [Fact]
    public void ResolveSongDirectoryPath_WhenPathIsAbsolute_ShouldReturnItWithoutRemapping()
    {
        var panel = new PreviewImagePanel();
        var absoluteDir = Path.Combine(Path.GetTempPath(), "dtx-preview-absolute", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(absoluteDir);

        try
        {
            // An absolute path must be returned as-is, ignoring ActiveSongRootPaths.
            panel.ActiveSongRootPaths = new[] { "/some/other/root" };

            var resolved = ResolveDirectory(panel, absoluteDir);

            Assert.Equal(absoluteDir, resolved);
        }
        finally
        {
            if (Directory.Exists(absoluteDir))
                Directory.Delete(absoluteDir, recursive: true);
        }
    }

    [Fact]
    public void ResolveSongDirectoryPath_WhenPathCannotBeNormalized_ShouldReturnOriginalValue()
    {
        var panel = new PreviewImagePanel();
        panel.ActiveSongRootPaths = new[] { "/some/active/root" };

        // A NUL character in the relative path makes Path.GetFullPath throw,
        // and the catch block's active-root fallback also cannot resolve it,
        // so the original value is returned unchanged.
        var invalidRelative = "genre/song\0";
        var resolved = ResolveDirectory(panel, invalidRelative);

        Assert.Equal(invalidRelative, resolved);
    }

    [Fact]
    public void ResolveSongDirectoryPath_WhenRelativePathResolvesUnderActiveRoot_ShouldReturnFullPath()
    {
        var panel = new PreviewImagePanel();
        var root = Path.Combine(Path.GetTempPath(), "dtx-preview-active-root", Guid.NewGuid().ToString("N"));
        var relative = "genre/song";
        var expected = Path.Combine(root, relative);
        Directory.CreateDirectory(expected);

        try
        {
            panel.ActiveSongRootPaths = new[] { root };

            var resolved = ResolveDirectory(panel, relative);

            Assert.Equal(Path.GetFullPath(expected), resolved);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ActiveSongRootPaths_WhenSetToNewCollection_ShouldReplacePreviousValue()
    {
        var panel = new PreviewImagePanel();
        panel.ActiveSongRootPaths = new[] { "/old/root" };

        panel.ActiveSongRootPaths = new[] { "/new/root", "/another/root" };

        Assert.Equal(new[] { "/new/root", "/another/root" }, panel.ActiveSongRootPaths);
    }
}
