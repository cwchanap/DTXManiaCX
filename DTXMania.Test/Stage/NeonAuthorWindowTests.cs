#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>The places and the pictures of the Chart author window (DTXCX-87), without a device.</summary>
[Trait("Category", "Unit")]
public class NeonAuthorWindowTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "author-pictures");
    private static readonly string Pack = Path.Combine(Root, "Winter pack");

    private readonly NeonSkinMock _skin = new();
    private readonly FakeBackgroundAssetLoader _loader = new();
    private readonly SongListNode[] _songs =
        { Song("Aurora"), Song("Break Signal"), Song("Cinder"), Song("Drift"), Song("Ember Road") };

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(5, true)]
    public void Areas_OfBothLooks_ShouldKeepClickTargetsApartAndInsideThePanel(int rowCount, bool withMessage)
    {
        foreach (var areas in new[]
        {
            SongSelectionNeonLayout.AuthorWindow.GetAreas(rowCount, withMessage, hasSteps: true),
            SongSelectionUILayout.AuthorWindow.GetAreas(rowCount, hasArrows: true)
        })
        {
            Assert.Equal(rowCount, areas.Rows.Count);
            var targets = areas.Rows
                .Concat(new[] { areas.PreviousTarget, areas.NextTarget, areas.Close }.OfType<Rectangle>())
                .ToList();
            Assert.All(targets, target => Assert.True(areas.Panel.Contains(target)));
            for (int i = 0; i < targets.Count; i++)
                Assert.All(targets.Skip(i + 1), other => Assert.False(other.Intersects(targets[i])));
        }
    }

    [Fact]
    public void Areas_WithNothingToSwitchTo_ShouldHaveNoSteps()
    {
        Assert.Null(SongSelectionNeonLayout.AuthorWindow.GetAreas(3, false, hasSteps: false).NextTarget);
        Assert.Null(SongSelectionUILayout.AuthorWindow.GetAreas(3, hasArrows: false).PreviousTarget);
    }

    [Fact]
    public void Open_OnASong_ShouldLoadItsJacketAndTheFoldersFourInItsPlaceAfterTheSwitch()
    {
        var view = View();
        var window = Window();

        view.Update(window);
        view.Update(window);
        var jacket = new Mock<ITexture>();
        Assert.True(Assert.Single(_loader.TextureRequests).Complete(jacket.Object));
        Assert.EndsWith("Cinder.png", _loader.TextureRequests[0].ResolvePath());
        jacket.Verify(texture => texture.RemoveReference(), Times.Never);

        window.ChangeTarget(1);
        view.Update(window);

        jacket.Verify(texture => texture.RemoveReference(), Times.Once);
        Assert.Equal(
            new[] { "Aurora.png", "Break Signal.png", "Cinder.png", "Drift.png" },
            _loader.TextureRequests.Skip(1).Select(request => Path.GetFileName(request.ResolvePath())));
    }

    [Fact]
    public void Close_ShouldGiveBackPicturesOnceAndRefuseTheLateOnes()
    {
        var view = View();
        var window = Window();
        window.ChangeTarget(1);
        view.Update(window);
        var arrived = new Mock<ITexture>();
        Assert.True(_loader.TextureRequests[0].Complete(arrived.Object));

        view.Update(null);
        view.Update(null);
        view.Release();

        arrived.Verify(texture => texture.RemoveReference(), Times.Once);
        Assert.All(_loader.TextureRequests.Skip(1), request => Assert.False(request.IsStillWanted()));
    }

    [Fact]
    public void OpenAgain_ShouldLoadThePicturesAgain()
    {
        var view = View();
        view.Update(Window());
        view.Update(null);

        view.Update(Window());

        Assert.Equal(2, _loader.TextureRequests.Count);
        Assert.False(_loader.TextureRequests[0].IsStillWanted());
        Assert.True(_loader.TextureRequests[1].IsStillWanted());
    }

    [Fact]
    public void Open_OnASongWithoutAPicture_ShouldAskForNothing()
    {
        _songs[2].DatabaseChart!.PreviewImage = "";

        View().Update(Window());

        Assert.Empty(_loader.TextureRequests);
    }




    [Fact]
    public async Task Open_WhenChartPictureLookupBlocks_ShouldReturnBeforeTheLookupIsReleased()
    {
        var scope = new StageBackgroundWorkScope();
        var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance);
        var fonts = NeonFontSet.TryLoad(
            _skin.Resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!;
        var view = new NeonAuthorWindow(fonts, loader, new PreviewImagePanel());
        var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseLookup = new ManualResetEventSlim(false);
        view.PreviewImageFileExists = path =>
        {
            lookupStarted.TrySetResult();
            releaseLookup.Wait(TimeSpan.FromSeconds(5));
            return File.Exists(path);
        };
        try
        {
            var update = Task.Run(() => view.Update(Window()));
            Assert.True(
                await Task.WhenAny(update, Task.Delay(TimeSpan.FromSeconds(5))) == update,
                "Opening the author window blocked on the chart-picture lookup.");
            await lookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(releaseLookup.IsSet);

            releaseLookup.Set();
            await update;
            Assert.True(SpinWait.SpinUntil(
                () => scope.WaitForPending(TimeSpan.Zero), TimeSpan.FromSeconds(5)));
            scope.Drain();
        }
        finally
        {
            releaseLookup.Set();
            scope.Retire();
        }
    }

    [Fact]
    public void Open_WhenChartPictureIsParentRelative_ShouldResolveAboveTheChartDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-author-parent-" + Guid.NewGuid().ToString("N"));
        var charts = Path.Combine(root, "song", "charts");
        Directory.CreateDirectory(charts);
        try
        {
            var cover = Path.Combine(root, "song", "cover.png");
            File.WriteAllBytes(cover, Array.Empty<byte>());
            var chart = _songs[2].DatabaseChart!;
            chart.FilePath = Path.Combine(charts, "1.dtx");
            chart.PreviewImage = "../cover.png";

            var view = View();
            view.Update(Window());

            var request = Assert.Single(_loader.TextureRequests);
            Assert.Equal(Path.GetFullPath(cover), request.ResolvePath());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Open_WhenCaseDriftedDirectoryAndName_ShouldResolveTheExistingPicture(bool rooted)
    {
        var root = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "dtx-author-case-dir-" + Guid.NewGuid().ToString("N")));
        var charts = Path.Combine(root, "song", "charts");
        var actual = Path.Combine(root, "song", "art", "Cover.PNG");
        var authored = rooted
            ? Path.Combine(root, "song", "ART", "cover.png")
            : "../ART/cover.png";
        var tree = new VirtualFileTree().AddFile(actual);
        var chart = _songs[2].DatabaseChart!;
        chart.FilePath = Path.Combine(charts, "1.dtx");
        chart.PreviewImage = authored;
        var view = View();
        view.PreviewImageFileExists = tree.Exists;
        view.PreviewImageDirectoryEntries = tree.ListEntries;
        view.PreviewImageDirectoryExists = tree.DirectoryExists;

        view.Update(Window());

        var request = Assert.Single(_loader.TextureRequests);
        Assert.Equal(actual, request.ResolvePath());
    }

    [Fact]
    public void Open_WhenTheChartPictureIsMissing_ShouldResolveToNothing()
    {
        _songs[2].DatabaseChart!.PreviewImage = "missing.png";

        View().Update(Window());

        var request = Assert.Single(_loader.TextureRequests);
        Assert.Null(request.ResolvePath());
    }

    [Fact]
    public void ATypedNameTooLongForTheField_ShouldNeverStartWithHalfAnEmoji()
    {
        var measured = new List<string>();
        // Fonts measure only with a device, and one size for all makes the text too wide.
        var skin = new NeonSkinMock
        {
            Device = ReflectionHelpers.CreateUninitialized<GraphicsDevice>(),
            FontSize = (_, _) => 13,
            OnMeasureText = measured.Add
        };
        var window = Window();
        Type(window, string.Concat(Enumerable.Repeat("🥁", 20)));

        View(skin).Update(window);

        var cut = measured.Where(text => text.StartsWith('…')).ToList();
        Assert.NotEmpty(cut);
        Assert.All(cut, text => Assert.False(char.IsLowSurrogate(text[1])));
    }

    [Fact]
    public void ReleaseOfTheView_ShouldGiveTheWindowsPicturesBack()
    {
        var view = _skin.CreateView(assetLoader: _loader)!;
        view.Update(0.0, new NeonViewState(
            SongSelectionTab.AllSongs, false, false, false, true, "", null, null, AuthorWindow: Window()));
        var jacket = new Mock<ITexture>();
        Assert.True(Assert.Single(_loader.TextureRequests).Complete(jacket.Object));

        view.Release();

        jacket.Verify(texture => texture.RemoveReference(), Times.Once);
        _skin.AssertNothingHeld();
    }

    private NeonAuthorWindow View(NeonSkinMock? skin = null) =>
        new(
        NeonFontSet.TryLoad((skin ?? _skin).Resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!, _loader,
        new PreviewImagePanel());

    private ChartAuthorWindow Window(SongAuthors? authors = null)
    {
        var library = new SongLibrarySnapshot(
            1, _songs, new[] { Root }, _songs.Length, _songs.Length);
        return new ChartAuthorWindow(
            ChartAuthorTarget.ListFor(_songs[2], library), library.RootSongs,
            authors ?? SongAuthors.Empty.WithSong(_songs[0], "approvedtx").WithSong(_songs[1], "jumprocks1"));
    }

    private static void Type(ChartAuthorWindow window, string text)
    {
        window.UpdateOpeningKey(isDown: false);
        foreach (char character in text)
            window.Type(character);
    }

    private static SongListNode Song(string title)
    {
        var songDirectory = Path.Combine(Pack, title);
        Directory.CreateDirectory(songDirectory);
        var imagePath = Path.Combine(songDirectory, $"{title}.png");
        if (!File.Exists(imagePath))
            File.WriteAllBytes(imagePath, Array.Empty<byte>());
        var chart = new SongChart
        {
            FilePath = Path.Combine(songDirectory, "1.dtx"),
            HasDrumChart = true,
            DrumLevel = 50,
            PreviewImage = $"{title}.png"
        };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSong = new SongEntity { Title = title, Charts = new List<SongChart> { chart } },
            DatabaseChart = chart,
            ExistingCharts = new[] { chart },
            DirectoryPath = songDirectory
        };
    }
}
