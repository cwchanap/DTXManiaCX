#nullable enable

using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Neon;

/// <summary>Loading a screen's Neon art: the requested files only, or none of them.</summary>
[Trait("Category", "Unit")]
public sealed class NeonViewArtTests
{
    private delegate bool TryLoadTextureResult(string path, out ITexture texture);

    private static Mock<ILogger> Capture(List<string> lines)
    {
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call =>
                lines.Add(call.Arguments[2]?.ToString() ?? string.Empty)));
        return logger;
    }

    [Fact]
    public void TryLoad_WithoutThePadSheet_ShouldLoadAndPrepareWithoutLookingForPads()
    {
        var files = new[] { TexturePath.NeonBackground, TexturePath.NeonHeader };
        var requested = new List<string>();
        var textures = new List<Mock<ITexture>>();
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny))
            .Returns(new TryLoadTextureResult((string path, out ITexture texture) =>
            {
                requested.Add(path);
                var mock = new Mock<ITexture>();
                mock.SetupGet(t => t.Width).Returns(100);
                mock.SetupGet(t => t.Height).Returns(100);
                textures.Add(mock);
                texture = mock.Object;
                return true;
            }));
        var white = new Mock<ITexture>();
        resources.Setup(r => r.CreateTextureFromColor(It.IsAny<Color>())).Returns(white.Object);
        var log = new List<string>();

        var art = NeonViewArt.TryLoad(resources.Object, Capture(log).Object, files, "loading screen");
        Assert.NotNull(art);
        art!.Prepare(resources.Object);

        Assert.Equal(files, requested);
        Assert.Empty(log);
        Assert.NotNull(art.White);
        Assert.NotNull(art[TexturePath.NeonHeader]);
        art.Release();
        Assert.All(textures, texture => texture.Verify(t => t.RemoveReference(), Times.Once));
        white.Verify(t => t.RemoveReference(), Times.Once);
    }

    [Fact]
    public void Prepare_WithThePadSheet_ShouldFindEachLanesPictureInItsCell()
    {
        var sheet = new Mock<ITexture>();
        sheet.SetupGet(t => t.Width).Returns(384);
        sheet.SetupGet(t => t.Height).Returns(288);
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.TryLoadTexture(TexturePath.PadCaps, out It.Ref<ITexture>.IsAny))
            .Returns(new TryLoadTextureResult((string _, out ITexture texture) =>
            {
                texture = sheet.Object;
                return true;
            }));
        var white = new Mock<ITexture>();
        resources.Setup(r => r.CreateTextureFromColor(It.IsAny<Color>())).Returns(white.Object);

        var art = NeonViewArt.TryLoad(
            resources.Object, null, new[] { TexturePath.PadCaps }, "loading screen")!;
        art.Prepare(resources.Object);

        Assert.Equal(new Rectangle(0, 0, 96, 96), art.PadSource(0));
        art.Release();
        sheet.Verify(t => t.RemoveReference(), Times.Once);
        white.Verify(t => t.RemoveReference(), Times.Once);
    }

    [Fact]
    public void TryLoad_MissingFile_ShouldReleaseEverythingAndLogOneLineNamingTheScreen()
    {
        var files = new[] { TexturePath.NeonBackground, TexturePath.NeonFacts };
        var textures = new List<Mock<ITexture>>();
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny))
            .Returns(new TryLoadTextureResult((string path, out ITexture texture) =>
            {
                if (path == TexturePath.NeonFacts)
                {
                    texture = null!;
                    return false;
                }
                var mock = new Mock<ITexture>();
                textures.Add(mock);
                texture = mock.Object;
                return true;
            }));
        var log = new List<string>();

        var art = NeonViewArt.TryLoad(resources.Object, Capture(log).Object, files, "loading screen");

        Assert.Null(art);
        Assert.All(textures, texture => texture.Verify(t => t.RemoveReference(), Times.Once));
        var line = Assert.Single(log);
        Assert.Contains("loading screen", line);
        Assert.Contains(TexturePath.NeonFacts, line);
    }
}
