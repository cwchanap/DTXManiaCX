#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.SongSelection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;

namespace DTXMania.Test.Helpers;

/// <summary>A resource manager that hands out counted mock textures and fonts (HPA-1107).</summary>
internal sealed class NeonSkinMock
{
    private delegate bool TryLoadTextureResult(string path, out ITexture texture);

    private static readonly string[] SharedArt = { TexturePath.UiIcons, TexturePath.PadCaps, TexturePath.DrumKitSet };

    private readonly List<Mock<ITexture>> _textures = new();
    private readonly List<Mock<IFont>> _fonts = new();
    private Mock<IResourceManager>? _resources;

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

    /// <summary>Set the mock up as configured above, on first use.</summary>
    public Mock<IResourceManager> Resources => _resources ??= CreateResources();

    /// <summary>Every new file and the shared files the view draws, not the view's own list.</summary>
    public static IEnumerable<string> ArtFiles() => typeof(TexturePath)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.Name.StartsWith("Neon", StringComparison.Ordinal))
        .Select(field => (string)field.GetRawConstantValue()!)
        .Concat(SharedArt);

    public NeonSongSelectView? CreateView(SongListDisplay? list = null)
    {
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call => Log.Add(call.Arguments[2].ToString()!)));

        return NeonSongSelectView.TryCreate(
            Resources.Object, null!, Graphics.Object, list ?? new SongListDisplay(),
            new PreviewImagePanel(), logger.Object);
    }

    /// <summary>Every texture and font handed out was given back exactly once.</summary>
    public void AssertNothingHeld()
    {
        Assert.All(_textures, texture => texture.Verify(t => t.RemoveReference(), Times.Once));
        Assert.All(_fonts, font => font.Verify(f => f.RemoveReference(), Times.Once));
    }

    private Mock<IResourceManager> CreateResources()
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
        return resources;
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
