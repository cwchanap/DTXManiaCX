using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Xunit;

namespace DTXMania.Test.UI;

/// <summary>Latest songs row pictures through the loader (DTXCX-85, spec §6).</summary>
[Trait("Category", "Unit")]
public sealed class SongListDisplayOnlinePictureTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "dtx-row-pictures-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = new();

    public SongListDisplayOnlinePictureTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            try { disposable.Dispose(); } catch { /* best effort */ }
        }

        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    [Fact]
    public async Task OnlinePictures_ShouldAskOncePerVisibleBarOnlyAtRest()
    {
        var (display, loader, _, _) = await CreateDisplayAsync(
            Enumerable.Range(0, 30).Select(index => OnlinePreviewFixture.SongJson($"song-{index}")).ToArray());
        display.Activate();

        display.MoveNext();
        display.MoveNext();
        display.Update(0.016);
        Assert.True(display.IsScrolling);
        Assert.Empty(loader.TextureRequests);

        display.Update(1.0);
        Assert.False(display.IsScrolling);
        var firstRest = loader.TextureRequests;
        Assert.Equal(13, firstRest.Count);

        // Thirteen visible bars ask; the margin cache does not.
        var requested = new List<int>();
        foreach (var request in firstRest)
        {
            var path = await request.ResolvePathAsync(CancellationToken.None);
            requested.Add(IdIndex(IdOf(path!)));
        }
        int center = ((display.SelectedIndex % 30) + 30) % 30;
        Assert.Equal(
            Enumerable.Range(center - SongSelectionUILayout.SongBars.CenterIndex, 13)
                .Select(index => (index + 30) % 30).ToArray(),
            requested.ToArray());

        display.Update(0);
        display.Update(0);
        Assert.Equal(13, loader.TextureRequests.Count);
    }

    [Fact]
    public async Task FailedOnlinePicture_ShouldAskAgainAfterItsBarLeavesTheCacheAndReturns()
    {
        var (display, loader, rows, _) = await CreateDisplayAsync(
            Enumerable.Range(0, 30).Select(index => OnlinePreviewFixture.SongJson($"song-{index}")).ToArray());
        display.Activate();
        display.Update(0);

        FakeBackgroundAssetLoader.TextureRequest? row0Request = null;
        foreach (var request in loader.TextureRequests)
        {
            var path = await request.ResolvePathAsync(CancellationToken.None);
            if (IdOf(path!) == "song-0")
                row0Request = request;
        }
        Assert.NotNull(row0Request);

        row0Request!.OnLoaded(new TextureLoadResult(null, null, true));
        int beforeMove = loader.TextureRequests.Count;
        display.Update(0);
        Assert.Equal(beforeMove, loader.TextureRequests.Count);

        // At row 15 the visible-plus-margin window covers rows 4..28, so row 0's
        // bar is released; back at row 0 the new bar asks again.
        display.SelectedIndex = 15;
        display.Update(1.0);
        Assert.False(row0Request.IsStillWanted());
        Assert.Null(display.GetCachedBar(rows[0]));

        display.SelectedIndex = 0;
        display.Update(1.0);
        var askedAgain = false;
        foreach (var request in loader.TextureRequests.Skip(beforeMove))
        {
            var path = await request.ResolvePathAsync(CancellationToken.None);
            askedAgain |= path != null && IdOf(path) == "song-0";
        }
        Assert.True(askedAgain, "row 0 did not ask again after its bar returned");
    }

    [Fact]
    public async Task RowWithoutImage_ShouldAskForNothingAndKeepTheDefault()
    {
        var (display, loader, rows, handler) = await CreateDisplayAsync(
            OnlinePreviewFixture.SongJson("song-0", image: false));
        display.Activate();
        display.Update(0);
        display.Update(0);

        Assert.Empty(loader.TextureRequests);
        Assert.Empty(handler.RequestsTo("/song-0/image"));
        Assert.Null(display.GetCachedBar(rows[0])!.PreviewImage);
    }

    private async Task<(SongListDisplay Display, FakeBackgroundAssetLoader Loader, List<Game.Lib.Song.SongListNode> Rows, FakeHttpHandler Handler)> CreateDisplayAsync(
        params string[] songJsons)
    {
        var listJson = OnlinePreviewFixture.ListJson(songJsons);
        var handler = new FakeHttpHandler { Respond = OnlinePreviewFixture.RespondWith(listJson, etag: "\"v1\"") };
        var library = OnlinePreviewFixture.CreateLibrary(handler, Path.Combine(_root, Guid.NewGuid().ToString("N"), "LibraryPreviews"));
        _disposables.Add(library);
        await library.RequestListAsync();
        var rows = OnlinePreviewFixture.OnlineRows(library);
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay
        {
            AssetLoader = loader,
            OnlineLibrary = library,
            CurrentList = rows
        };
        return (display, loader, rows, handler);
    }

    private static string IdOf(string path)
    {
        var name = Path.GetFileName(path);
        int prefix = name.IndexOf('-');
        int suffix = name.LastIndexOf("-image.", StringComparison.Ordinal);
        return name.Substring(prefix + 1, suffix - prefix - 1);
    }

    private static int IdIndex(string id) => int.Parse(id.Substring("song-".Length));
}
