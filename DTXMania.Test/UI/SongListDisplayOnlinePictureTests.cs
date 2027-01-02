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

        // A failed row does not ask again at every later rest while its bar stays cached.
        display.MoveNext();
        display.Update(1.0);
        Assert.False(display.IsScrolling);
        foreach (var request in loader.TextureRequests.Skip(beforeMove))
        {
            var path = await request.ResolvePathAsync(CancellationToken.None);
            Assert.True(path == null || IdOf(path) != "song-0", "row 0 asked again at the next rest");
        }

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
    public async Task QueuedOnlinePicture_WhenScrollingStarts_ShouldNotStartDownloadAndAskAgainAtNextRest()
    {
        var songJsons = Enumerable.Range(0, 30)
            .Select(index => OnlinePreviewFixture.SongJson($"song-{index}"))
            .ToArray();
        var listJson = OnlinePreviewFixture.ListJson(songJsons);
        var releaseImages = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new FakeHttpHandler
        {
            Respond = async (request, _, _) =>
            {
                if (OnlinePreviewFixture.IsListRequest(request))
                    return OnlinePreviewFixture.JsonResponse(listJson, etag: "\"v1\"");
                if (request.RequestUri!.AbsolutePath.EndsWith("/image", StringComparison.Ordinal))
                {
                    await releaseImages.Task;
                    return OnlinePreviewFixture.BytesResponse(OnlinePreviewFixture.PngBytes, "image/png");
                }
                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            }
        };
        var (display, loader, _, _) = await CreateDisplayWithHandlerAsync(handler, listJson);
        display.Activate();
        display.Update(0);

        var firstRest = loader.TextureRequests.Take(13).ToArray();
        Assert.Equal(13, firstRest.Length);
        var resolutions = firstRest.Take(4)
            .Select(request => request.ResolvePathAsync(CancellationToken.None))
            .ToArray();
        await WaitUntilAsync(
            () => handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)) == 3);

        display.MoveNext();
        Assert.True(display.IsScrolling);
        Assert.False(firstRest[3].IsStillWanted());

        releaseImages.SetResult();
        var paths = await Task.WhenAll(resolutions).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.All(paths, path => Assert.Null(path));
        Assert.Equal(
            3,
            handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));

        display.Update(1.0);
        Assert.False(display.IsScrolling);
        Assert.Equal(26, loader.TextureRequests.Count);
        Assert.All(loader.TextureRequests.Skip(13), request => Assert.True(request.IsStillWanted()));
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

    private Task<(SongListDisplay Display, FakeBackgroundAssetLoader Loader, List<Game.Lib.Song.SongListNode> Rows, FakeHttpHandler Handler)> CreateDisplayAsync(
        params string[] songJsons)
    {
        var listJson = OnlinePreviewFixture.ListJson(songJsons);
        var handler = new FakeHttpHandler { Respond = OnlinePreviewFixture.RespondWith(listJson, etag: "\"v1\"") };
        return CreateDisplayWithHandlerAsync(handler, listJson);
    }

    private async Task<(SongListDisplay Display, FakeBackgroundAssetLoader Loader, List<Game.Lib.Song.SongListNode> Rows, FakeHttpHandler Handler)> CreateDisplayWithHandlerAsync(
        FakeHttpHandler handler,
        string listJson)
    {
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

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                throw new Xunit.Sdk.XunitException("Condition was not met in time.");
            await Task.Delay(10);
        }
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
