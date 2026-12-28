#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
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
        var window = Window();
        if (rowCount == 1)
            Type(window, "zzz");
        if (rowCount == 5)
        {
            window = Window(_songs.Aggregate(
                SongAuthors.Empty, (authors, song) => authors.WithSong(song, $"Charts of {song.Title}")));
        }
        if (withMessage)
            window.Message = ChartAuthorWindow.SaveFailedMessage;

        foreach (var areas in new[]
        {
            SongSelectionNeonLayout.AuthorWindow.GetAreas(window), SongSelectionUILayout.AuthorWindow.GetAreas(window)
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
        var alone = Song("Alone");
        var library = new SongLibrarySnapshot(1, new[] { alone }, new[] { Root }, 1, 1);
        var window = new ChartAuthorWindow(
            ChartAuthorTarget.ListFor(alone, library).Take(1).ToList(), library.RootSongs, SongAuthors.Empty);

        Assert.Null(SongSelectionNeonLayout.AuthorWindow.GetAreas(window).NextTarget);
        Assert.Null(SongSelectionUILayout.AuthorWindow.GetAreas(window).PreviousTarget);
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

    private NeonAuthorWindow View() =>
        new(
        NeonFontSet.TryLoad(_skin.Resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!, _loader,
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
        var chart = new SongChart
        {
            FilePath = Path.Combine(Pack, title, "1.dtx"),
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
            DirectoryPath = Path.Combine(Pack, title)
        };
    }
}
