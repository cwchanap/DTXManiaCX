using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;

namespace DTXMania.Test.UI;

[Trait("Category", "Unit")]
public class SongBarRendererLogicTests
{
    [Fact]
    public void RenderTitle_WhenFontOrSpriteBatchMissing_ShouldReturnFalseWithoutDrawing()
    {
        var renderer = (SongBarRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer));
        var target = (RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D));
        GC.SuppressFinalize(target);

        Assert.False(renderer.RenderTitle(CreateScoreNode(), target));
        Assert.False(renderer.RenderTitle(null!, target));
    }

    [Fact]
    public void GetClearLamp_WhenNodeIsNotScoreOrGeneratorMissing_ShouldReturnNull()
    {
        var renderer = (SongBarRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer));

        Assert.Null(renderer.GetClearLamp(null, 0, PlaySpeedRange.Default));
        Assert.Null(renderer.GetClearLamp(new SongListNode { Type = NodeType.Box }, 0, PlaySpeedRange.Default));
        Assert.Null(renderer.GetClearLamp(CreateScoreNode(), 0, PlaySpeedRange.Default));
    }

    [Theory]
    [InlineData(NodeType.BackBox, "<< BACK")]
    [InlineData(NodeType.Box, "Folder")]
    [InlineData(NodeType.Random, "< RANDOM SELECT >")]
    [InlineData(NodeType.Score, "Song")]
    public void GetDisplayText_ShouldReturnNxLabel(NodeType nodeType, string expected)
    {
        var songNode = new SongListNode { Type = nodeType, Title = nodeType == NodeType.Box ? "Folder" : "Song" };

        Assert.Equal(expected, SongBarRenderer.GetDisplayText(songNode));
    }

    [Fact]
    public void GetDisplayText_ArtistFolder_ShouldKeepTheWholeName()
    {
        // Only a folder on disk has a DTXFiles. prefix to hide.
        var folder = new SongListNode
        {
            Type = NodeType.Box,
            Title = "DTXFiles.Band",
            Group = new SongGroupInfo(SongGroupKind.Artist, "artist:DTXFILES.BAND")
        };

        Assert.Equal("DTXFiles.Band", SongBarRenderer.GetDisplayText(folder));
    }

    [Theory]
    [InlineData("DTXFiles.In progress", "In progress")]
    [InlineData("dtxfiles.Rock", "Rock")]
    [InlineData("DTXFiles.", "DTXFiles.")]
    [InlineData("Anime", "Anime")]
    [InlineData(null, "Unknown")]
    public void GetBoxDisplayTitle_ShouldDropNxDtxFilesPrefix(string? title, string expected)
    {
        Assert.Equal(expected, SongBarRenderer.GetBoxDisplayTitle(title));
    }

    [Theory]
    [InlineData(NodeType.BackBox, 255, 255, 255, 255)]
    [InlineData(NodeType.Random, 255, 255, 255, 255)]
    [InlineData(NodeType.Score, 255, 255, 255, 255)]
    public void GetNodeTypeColor_WithoutTheme_ShouldBeNxWhite(NodeType nodeType, byte r, byte g, byte b, byte a)
    {
        Assert.Equal(new Color(r, g, b, a), SongBarRenderer.GetNodeTypeColor(new SongListNode { Type = nodeType }));
    }

    [Fact]
    public void GetNodeTypeColor_Box_ShouldUseBoxDefColorUnlessThemed()
    {
        var box = new SongListNode { Type = NodeType.Box, TextColor = Color.LightGreen };
        var theme = SkinTheme.Parse(new[] { "SongSelect.BoxTitleColor=#00FFFF" });

        Assert.Equal(Color.LightGreen, SongBarRenderer.GetNodeTypeColor(box));
        Assert.Equal(new Color(0, 255, 255, 255), SongBarRenderer.GetNodeTypeColor(box, theme));
    }

    [Fact]
    public void GetNodeTypeColor_WithCxNeonKeys_ShouldKeepNeonColorCoding()
    {
        var theme = SkinTheme.Parse(new[]
        {
            "SongSelect.BackTitleColor=#FFA500",
            "SongSelect.RandomTitleColor=#FF00FF"
        });

        Assert.Equal(new Color(255, 165, 0, 255),
            SongBarRenderer.GetNodeTypeColor(new SongListNode { Type = NodeType.BackBox }, theme));
        Assert.Equal(new Color(255, 0, 255, 255),
            SongBarRenderer.GetNodeTypeColor(new SongListNode { Type = NodeType.Random }, theme));
    }

    [Fact]
    public void ResolveClearStatus_ShouldMapScoreHistoryToExpectedStatus()
    {
        // Score slots align with charts only when the node carries one chart
        // per slot; build four drum charts so cursor i resolves slot i.
        var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = "Song" };
        var charts = new List<SongChart>
        {
            new() { FilePath = "/songs/c0.dtx", Song = song, HasDrumChart = true, DrumLevel = 10 },
            new() { FilePath = "/songs/c1.dtx", Song = song, HasDrumChart = true, DrumLevel = 20 },
            new() { FilePath = "/songs/c2.dtx", Song = song, HasDrumChart = true, DrumLevel = 30 },
            new() { FilePath = "/songs/c3.dtx", Song = song, HasDrumChart = true, DrumLevel = 40 },
        };
        song.Charts = charts;
        var songNode = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = song,
            DatabaseChart = charts[0],
            Scores =
            [
                new SongScore { PlayCount = 0, BestAchievementRate = 99, FullCombo = false },
                // FC wins over the rate check, even below the A-or-better threshold.
                new SongScore { PlayCount = 3, BestAchievementRate = 50, FullCombo = true },
                new SongScore { PlayCount = 2, BestAchievementRate = 73.00, FullCombo = false },
                new SongScore { PlayCount = 1, BestAchievementRate = 72.99, FullCombo = false }
            ]
        };

        Assert.Equal(ClearStatus.NotPlayed, SongBarRenderer.ResolveClearStatus(songNode, 0, PlaySpeedRange.Default));
        Assert.Equal(ClearStatus.FullCombo, SongBarRenderer.ResolveClearStatus(songNode, 1, PlaySpeedRange.Default));
        Assert.Equal(ClearStatus.Clear, SongBarRenderer.ResolveClearStatus(songNode, 2, PlaySpeedRange.Default));
        Assert.Equal(ClearStatus.Failed, SongBarRenderer.ResolveClearStatus(songNode, 3, PlaySpeedRange.Default));
    }

    [Fact]
    public void ResolveClearStatus_SingleChartSong_PastLastCursor_ResolvesPlayedChartStatus()
    {
        // HPA-732: the clear lamp describes the chart GetCurrentDifficultyChart
        // plays — slot 0 for a single-chart song — not the raw cursor index.
        var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = "Song" };
        var chart = new SongChart
        {
            FilePath = "/songs/only.dtx",
            Song = song,
            HasDrumChart = true,
            DrumLevel = 40
        };
        song.Charts = new List<SongChart> { chart };
        var songNode = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = song,
            DatabaseChart = chart,
            Scores =
            [
                new SongScore { PlayCount = 2, BestRank = 92, FullCombo = true },
                null,
                null,
                null,
                null
            ]
        };

        Assert.Equal(ClearStatus.FullCombo, SongBarRenderer.ResolveClearStatus(songNode, 3, PlaySpeedRange.Default));
    }

    [Theory]
    [InlineData(NodeType.Score, BarType.Score)]
    [InlineData(NodeType.Box, BarType.Box)]
    [InlineData(NodeType.BackBox, BarType.Other)]
    [InlineData(NodeType.Random, BarType.Other)]
    public void GetBarType_ShouldMapNodeTypeToExpectedBarType(NodeType nodeType, BarType expected)
    {
        Assert.Equal(expected, SongBarRenderer.GetBarType(new SongListNode { Type = nodeType }));
    }

    [Fact]
    public void GetResolvedPreviewImagePath_WhenChartPathOrPreviewMissing_ShouldReturnNull()
    {
        Assert.Null(SongBarRenderer.GetResolvedPreviewImagePath(new SongListNode
        {
            DatabaseChart = new SongChart { FilePath = null, PreviewImage = "preview.png" }
        }));

        Assert.Null(SongBarRenderer.GetResolvedPreviewImagePath(new SongListNode
        {
            DatabaseChart = new SongChart { FilePath = "/songs/chart.dtx", PreviewImage = null }
        }));
    }

    [Fact]
    public void GetResolvedPreviewImagePath_ShouldResolveExistingFileAgainstChartDirectory()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dtx-bar-preview-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            var chartPath = System.IO.Path.Combine(dir, "chart.dtx");
            var jacketPath = System.IO.Path.Combine(dir, "jacket.png");
            System.IO.File.WriteAllBytes(jacketPath, Array.Empty<byte>());
            var node = new SongListNode
            {
                DatabaseChart = new SongChart { FilePath = chartPath, PreviewImage = "jacket.png" }
            };

            Assert.Equal(jacketPath, SongBarRenderer.GetResolvedPreviewImagePath(node));
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void GetResolvedPreviewImagePath_WhenNameCaseDiffers_ShouldFindTheOnDiskFile()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dtx-bar-preview-case-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            var jacketPath = System.IO.Path.Combine(dir, "JACKET.PNG");
            System.IO.File.WriteAllBytes(jacketPath, Array.Empty<byte>());
            var node = new SongListNode
            {
                DatabaseChart = new SongChart
                {
                    FilePath = System.IO.Path.Combine(dir, "chart.dtx"),
                    PreviewImage = "jacket.png"
                }
            };

            var resolved = SongBarRenderer.GetResolvedPreviewImagePath(node);

            Assert.NotNull(resolved);
            Assert.True(System.IO.File.Exists(resolved));
            Assert.Equal("JACKET.PNG", System.IO.Path.GetFileName(resolved), StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    }



    [Fact]
    public void ResolvePreviewImagePath_WhenRootedNameCaseDiffers_ShouldFindUniqueCaseInsensitiveFile()
    {
        var directory = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-rooted-case-" + Guid.NewGuid().ToString("N")));
        var authored = Path.Combine(directory, "cover.png");
        var actual = Path.Combine(directory, "Cover.PNG");
        var files = new HashSet<string>(StringComparer.Ordinal) { actual };
        Func<string, bool> fileExists = path => files.Contains(path);
        Func<string, IEnumerable<string>> listEntries = dir => files.Where(file =>
            string.Equals(Path.GetDirectoryName(file), dir, StringComparison.Ordinal));

        var resolved = SongBarRenderer.ResolvePreviewImagePath(
            "/unused", authored, fileExists, listEntries);

        Assert.Equal(actual, resolved);
    }

    [Fact]
    public void ResolvePreviewImagePath_WhenRootedNameMatchIsAmbiguous_ShouldReturnNull()
    {
        var directory = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-rooted-ambiguous-" + Guid.NewGuid().ToString("N")));
        var authored = Path.Combine(directory, "cover.png");
        var files = new HashSet<string>(StringComparer.Ordinal)
        {
            Path.Combine(directory, "Cover.PNG"),
            Path.Combine(directory, "COVER.png")
        };
        Func<string, bool> fileExists = path => files.Contains(path);
        Func<string, IEnumerable<string>> listEntries = dir => files.Where(file =>
            string.Equals(Path.GetDirectoryName(file), dir, StringComparison.Ordinal));

        Assert.Null(SongBarRenderer.ResolvePreviewImagePath("/unused", authored, fileExists, listEntries));
    }

    [Fact]
    public void ResolvePreviewImagePath_WhenRootedDirectoryAndNameCaseDiffer_ShouldResolveEachSegment()
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-rooted-nested-" + Guid.NewGuid().ToString("N")));
        var actual = Path.Combine(root, "art", "Cover.PNG");
        var authored = Path.Combine(root, "ART", "cover.png");
        var tree = new VirtualFileTree().AddFile(actual);

        var resolved = SongBarRenderer.ResolvePreviewImagePath(
            "/unused", authored, tree.Exists, tree.ListEntries, tree.DirectoryExists);

        Assert.Equal(actual, resolved);
    }

    [Fact]
    public void ResolvePreviewImagePath_WhenRootedDirectoryMatchIsAmbiguous_ShouldReturnNull()
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-rooted-dir-ambiguous-" + Guid.NewGuid().ToString("N")));
        var tree = new VirtualFileTree()
            .AddFile(Path.Combine(root, "art", "cover.png"))
            .AddFile(Path.Combine(root, "ART", "cover.png"));
        var authored = Path.Combine(root, "Art", "cover.png");

        Assert.Null(SongBarRenderer.ResolvePreviewImagePath(
            "/unused", authored, tree.Exists, tree.ListEntries, tree.DirectoryExists));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolvePreviewImagePath_WhenCaseDriftedDirectoryIsPresentButFileIsMissing_ShouldReturnNull(bool rooted)
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-case-dir-missing-" + Guid.NewGuid().ToString("N")));
        var tree = new VirtualFileTree().AddFile(Path.Combine(root, "song", "art", "Cover.PNG"));
        if (rooted)
        {
            Assert.Null(SongBarRenderer.ResolvePreviewImagePath(
                "/unused",
                Path.Combine(root, "song", "ART", "missing.png"),
                tree.Exists,
                tree.ListEntries,
                tree.DirectoryExists));
            return;
        }

        var node = new SongListNode
        {
            DatabaseChart = new SongChart
            {
                FilePath = Path.Combine(root, "song", "charts", "1.dtx"),
                PreviewImage = "../ART/missing.png"
            }
        };
        Assert.Null(SongBarRenderer.GetResolvedPreviewImagePath(
            node, tree.Exists, tree.ListEntries, tree.DirectoryExists));
    }

    [Fact]
    public void GetResolvedPreviewImagePath_WhenParentRelativeDirectoryAndNameCaseDiffer_ShouldResolveEachSegment()
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-bar-parent-case-" + Guid.NewGuid().ToString("N")));
        var charts = Path.Combine(root, "song", "charts");
        var actual = Path.Combine(root, "song", "art", "Cover.PNG");
        var tree = new VirtualFileTree().AddFile(actual);
        var node = new SongListNode
        {
            DatabaseChart = new SongChart
            {
                FilePath = Path.Combine(charts, "1.dtx"),
                PreviewImage = "../ART/cover.png"
            }
        };

        Assert.Equal(actual, SongBarRenderer.GetResolvedPreviewImagePath(
            node, tree.Exists, tree.ListEntries, tree.DirectoryExists));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolvePreviewImagePath_WhenAnExactAncestorCannotBeListed_ShouldResolveWithoutListingIt(bool rooted)
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-traverse-only-" + Guid.NewGuid().ToString("N")));
        var blocked = Path.Combine(root, "songs");
        var charts = Path.Combine(blocked, "song", "charts");
        var actual = Path.Combine(blocked, "song", "art", "Cover.PNG");
        var authored = rooted
            ? Path.Combine(blocked, "song", "ART", "cover.png")
            : "../ART/cover.png";
        var tree = new VirtualFileTree()
            .AddFile(actual)
            .WithoutListing(blocked);
        var listed = new List<string>();
        IEnumerable<string> ListEntries(string directory)
        {
            listed.Add(directory);
            return tree.ListEntries(directory);
        }

        string? resolved;
        if (rooted)
        {
            resolved = SongBarRenderer.ResolvePreviewImagePath(
                "/unused", authored, tree.Exists, ListEntries, tree.DirectoryExists);
        }
        else
        {
            var node = new SongListNode
            {
                DatabaseChart = new SongChart
                {
                    FilePath = Path.Combine(charts, "1.dtx"),
                    PreviewImage = authored
                }
            };
            resolved = SongBarRenderer.GetResolvedPreviewImagePath(
                node, tree.Exists, ListEntries, tree.DirectoryExists);
        }

        Assert.Equal(actual, resolved);
        Assert.DoesNotContain(blocked, listed);
    }

    [Fact]
    public void GetResolvedPreviewImagePath_WhenPreviewIsParentRelative_ShouldResolveAboveChartDirectory()
    {
        var root = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "dtx-bar-parent-" + Guid.NewGuid().ToString("N"));
        var charts = System.IO.Path.Combine(root, "song", "charts");
        System.IO.Directory.CreateDirectory(charts);
        try
        {
            var cover = System.IO.Path.Combine(root, "song", "cover.png");
            System.IO.File.WriteAllBytes(cover, Array.Empty<byte>());
            var node = new SongListNode
            {
                DatabaseChart = new SongChart
                {
                    FilePath = System.IO.Path.Combine(charts, "1.dtx"),
                    PreviewImage = "../cover.png"
                }
            };

            Assert.Equal(cover, SongBarRenderer.GetResolvedPreviewImagePath(node));
        }
        finally
        {
            System.IO.Directory.Delete(root, true);
        }
    }

    [Fact]
    public void GetResolvedPreviewImagePath_WhenNamedFileIsMissing_ShouldReturnNull()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dtx-bar-missing-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            var node = new SongListNode
            {
                DatabaseChart = new SongChart
                {
                    FilePath = System.IO.Path.Combine(dir, "chart.dtx"),
                    PreviewImage = "absent.png"
                }
            };

            Assert.Null(SongBarRenderer.GetResolvedPreviewImagePath(node));
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Dispose_ShouldReleaseWhitePixelOnce()
    {
        var renderer = (SongBarRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer));
        var whitePixel = new Mock<ITexture>();
        ReflectionHelpers.SetPrivateField(renderer, "_whitePixelResource", whitePixel.Object);

        renderer.Dispose();
        renderer.Dispose();

        whitePixel.Verify(x => x.RemoveReference(), Times.Once);
        Assert.True(ReflectionHelpers.GetPrivateField<bool>(renderer, "_disposed"));
        Assert.Null(ReflectionHelpers.GetPrivateField<object>(renderer, "_whitePixelResource"));
    }

    [Fact]
    public void Constructor_WhenDefaultGraphicsGeneratorThrows_ShouldReleaseWhitePixelResource()
    {
        var graphicsDevice = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        GC.SuppressFinalize(graphicsDevice);
        var renderTarget = (RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D));
        GC.SuppressFinalize(renderTarget);
        var whitePixelResource = new Mock<ITexture>();
        var resourceManager = new Mock<IResourceManager>();
        resourceManager.Setup(m => m.CreateTextureFromColor(Color.White)).Returns(whitePixelResource.Object);

        Assert.Throws<ArgumentNullException>(() =>
            new SongBarRenderer(graphicsDevice, resourceManager.Object, renderTarget));

        whitePixelResource.Verify(r => r.RemoveReference(), Times.Once);
    }

    private static SongListNode CreateScoreNode(SongScore[]? scores = null)
    {
        var song = new DTXMania.Game.Lib.Song.Entities.Song { Title = "Song" };
        var chart = new SongChart { FilePath = "/songs/chart.dtx", Song = song };
        song.Charts = [chart];

        return new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = song,
            DatabaseChart = chart,
            Scores = scores ?? [new SongScore { PlayCount = 1, BestRank = 99, FullCombo = false }]
        };
    }
}
