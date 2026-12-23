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
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>
/// Loading and releasing the Neon view (HPA-1107): all of its art or none of it, and no
/// reference left behind. No graphics device; textures and fonts are mocks.
/// </summary>
[Trait("Category", "Unit")]
public sealed class NeonSongSelectViewTests
{
    private delegate bool TryLoadTextureResult(string path, out ITexture texture);

    private static readonly string[] SharedArt = { TexturePath.UiIcons, TexturePath.PadCaps, TexturePath.DrumKitSet };

    /// <summary>Every new file and the shared files the view draws, not the view's own list.</summary>
    private static IEnumerable<string> ArtFiles() => typeof(TexturePath)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.Name.StartsWith("Neon", StringComparison.Ordinal))
        .Select(field => (string)field.GetRawConstantValue()!)
        .Concat(SharedArt);

    public static IEnumerable<object[]> EveryArtFile() => ArtFiles().Select(path => new object[] { path });

    [Theory]
    [MemberData(nameof(EveryArtFile))]
    public void TryCreate_OneTextureMissing_ShouldReturnNullKeepingNoReference(string missing)
    {
        var skin = new Skin { Missing = missing };

        Assert.Null(skin.CreateView());

        skin.AssertNothingHeld();
        Assert.Contains(missing, Assert.Single(skin.Log));
    }

    [Theory]
    [MemberData(nameof(EveryArtFile))]
    public void TryCreate_TextureReplacedByTheWhiteFallback_ShouldReturnNullAndDisposeIt(string missing)
    {
        var skin = new Skin { Missing = missing, OfferWhiteFallback = true };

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
        var skin = new Skin();
        skin.Sizes[path] = new Point(width, height);

        Assert.Null(skin.CreateView());

        skin.AssertNothingHeld();
        Assert.Contains(path, Assert.Single(skin.Log));
    }

    [Fact]
    public void TryCreate_MissingFont_ShouldReturnNullKeepingNoReference()
    {
        var skin = new Skin { MissingFontFamily = "Oxanium" };

        Assert.Null(skin.CreateView());

        skin.AssertNothingHeld();
        Assert.Contains("Oxanium", Assert.Single(skin.Log));
    }

    [Fact]
    public void TryCreate_AllArtPresent_ShouldAskTheListForNeonRows()
    {
        var skin = new Skin();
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
        var skin = new Skin { Missing = TexturePath.NeonHeader };
        var list = new SongListDisplay();

        skin.CreateView(list);

        Assert.Equal(SongSelectionUILayout.SongBars.PreviewImageSize, list.ThumbnailSize);
        Assert.True(list.RenderTitleTextures);
    }

    [Fact]
    public void Release_Twice_ShouldDropEveryReferenceOnceAndStopWatchingTheDevice()
    {
        var skin = new Skin();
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
        var skin = new Skin();
        var view = skin.CreateView()!;
        var recent = SongSelectionNeonLayout.Tabs.Slot(1, captions: false).Center;

        view.Update(0.016, State());
        var target = view.HitTest(recent);
        view.Update(0.016, State() with { OverlayOpen = true });
        var underOverlay = view.HitTest(recent);
        view.Update(0.016, State() with { GuideOpen = true });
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

    /// <summary>A resource manager that hands out counted mock textures and fonts.</summary>
    private sealed class Skin
    {
        private readonly List<Mock<ITexture>> _textures = new();
        private readonly List<Mock<IFont>> _fonts = new();

        public string? Missing { get; init; }
        public bool OfferWhiteFallback { get; init; }
        public string? MissingFontFamily { get; init; }
        public Dictionary<string, Point> Sizes { get; } = new()
        {
            [TexturePath.UiIcons] = new Point(384, 480),
            [TexturePath.PadCaps] = new Point(384, 288)
        };
        public Mock<ITexture> Fallback { get; } = new();
        public Mock<IGraphicsManager> Graphics { get; } = new();
        public List<string> Log { get; } = new();

        public NeonSongSelectView? CreateView(SongListDisplay? list = null)
        {
            var resources = new Mock<IResourceManager>();
            foreach (var path in ArtFiles())
            {
                bool missing = path == Missing;
                resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                    .Returns(new TryLoadTextureResult((string requested, out ITexture texture) =>
                    {
                        texture = missing
                            ? (OfferWhiteFallback ? Fallback.Object : null!)
                            : Texture(requested);
                        return !missing;
                    }));
            }
            resources.Setup(r => r.CreateTextureFromColor(It.IsAny<Color>())).Returns(() => Texture("white"));
            resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
                .Returns((string family, int size) => family == MissingFontFamily ? null! : Font(size));

            var logger = new Mock<ILogger>();
            logger.Setup(l => l.Log(
                    It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
                .Callback(new InvocationAction(call => Log.Add(call.Arguments[2].ToString()!)));

            return NeonSongSelectView.TryCreate(
                resources.Object, null!, Graphics.Object, list ?? new SongListDisplay(),
                new PreviewImagePanel(), logger.Object);
        }

        /// <summary>Every texture and font handed out was given back exactly once.</summary>
        public void AssertNothingHeld()
        {
            Assert.All(_textures, texture => texture.Verify(t => t.RemoveReference(), Times.Once));
            Assert.All(_fonts, font => font.Verify(f => f.RemoveReference(), Times.Once));
        }

        private ITexture Texture(string path)
        {
            var size = Sizes.TryGetValue(path, out var known) ? known : new Point(100, 100);
            var texture = new Mock<ITexture>();
            texture.SetupGet(t => t.Width).Returns(size.X);
            texture.SetupGet(t => t.Height).Returns(size.Y);
            _textures.Add(texture);
            return texture.Object;
        }

        private IFont Font(int size)
        {
            var font = new Mock<IFont>();
            font.SetupGet(f => f.Size).Returns(size);
            _fonts.Add(font);
            return font.Object;
        }
    }
}
