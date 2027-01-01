using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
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

    [Theory]
    [InlineData(7)]
    [InlineData(13)]
    public async Task AtRest_ShouldAskOnlyForOnScreenRowsAndAtTheNextRestAskAnew(int visibleRows)
    {
        var (library, handler, _) = await CreateLibraryAsync(
            Enumerable.Range(0, 30).Select(index => OnlinePreviewFixture.SongJson($"song-{index}")).ToArray());
        var loader = new FakeBackgroundAssetLoader();
        var rows = OnlinePreviewFixture.OnlineRows(library);
        var display = new SongListDisplay
        {
            AssetLoader = loader,
            OnlineLibrary = library,
            VisibleRows = visibleRows,
            CurrentList = rows
        };
        display.Activate();

        display.MoveNext();
        display.MoveNext();
        display.Update(0.016);
        Assert.True(display.IsScrolling);
        Assert.Empty(loader.TextureRequests);

        // The stop at row 2 asks once for each row on screen, including rows that
        // entered the cache while the list was moving.
        display.Update(1.0);
        Assert.False(display.IsScrolling);
        var firstRest = loader.TextureRequests.Where(request => request.IsStillWanted()).ToList();
        Assert.Equal(visibleRows, firstRest.Count);

        int center = visibleRows / 2;
        var expectedRows = Enumerable.Range(-center, visibleRows)
            .Select(offset => ((2 + offset) % rows.Count + rows.Count) % rows.Count)
            .OrderBy(index => index)
            .ToArray();
        var requestedIds = new List<string>();
        foreach (var request in firstRest)
        {
            var path = await request.ResolvePathAsync(CancellationToken.None);
            Assert.NotNull(path);
            requestedIds.Add(IdOf(path!));
        }

        Assert.Equal(expectedRows, requestedIds.Select(IdIndex).OrderBy(index => index).ToArray());
        Assert.Contains("song-5", requestedIds);
        int justOffScreen = (2 + center + 1 + rows.Count) % rows.Count;
        Assert.DoesNotContain($"song-{justOffScreen}", requestedIds);

        // Moving again makes the queued requests unwanted; the next stop asks anew.
        int beforeMove = loader.TextureRequests.Count;
        display.MoveNext();
        display.Update(0.016);
        Assert.Equal(beforeMove, loader.TextureRequests.Count);
        Assert.All(loader.TextureRequests, request => Assert.False(request.IsStillWanted()));

        display.Update(1.0);
        var secondRest = loader.TextureRequests.Skip(beforeMove)
            .Where(request => request.IsStillWanted()).ToList();
        Assert.Equal(visibleRows, secondRest.Count);
    }

    [Fact]
    public async Task FourHeldFetches_ShouldSkipAnUnwantedWaitingRow_AndAskAgainOnReturn()
    {
        var songs = Enumerable.Range(0, 12).Select(index => OnlinePreviewFixture.SongJson($"song-{index}")).ToArray();
        var listJson = OnlinePreviewFixture.ListJson(songs);
        var held = new ConcurrentDictionary<string, TaskCompletionSource<HttpResponseMessage>>();
        int grantRow8Immediately = 0;
        var handler = new FakeHttpHandler
        {
            Respond = async (request, _, _) =>
            {
                if (OnlinePreviewFixture.IsListRequest(request))
                    return OnlinePreviewFixture.JsonResponse(listJson);
                if (!request.RequestUri!.AbsolutePath.EndsWith("/image", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.NotFound);

                string id = request.RequestUri.Segments[^2].TrimEnd('/');
                if (id == "song-8" && Volatile.Read(ref grantRow8Immediately) == 1)
                    return OnlinePreviewFixture.BytesResponse(OnlinePreviewFixture.PngBytes, "image/png");

                var gate = new TaskCompletionSource<HttpResponseMessage>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                held[id] = gate;
                return await gate.Task;
            }
        };
        var library = OnlinePreviewFixture.CreateLibrary(
            handler, Path.Combine(_root, "LibraryPreviews"));
        _disposables.Add(library);
        await library.RequestListAsync();

        try
        {
            var loader = new FakeBackgroundAssetLoader();
            var rows = OnlinePreviewFixture.OnlineRows(library);
            var display = new SongListDisplay
            {
                AssetLoader = loader,
                OnlineLibrary = library,
                VisibleRows = 7,
                CurrentList = rows
            };
            display.SelectedIndex = 4;
            display.Activate();
            display.Update(0);

            // On screen at row 4: rows 1..7. Four fetches run and are held; rows 5..7 wait.
            var firstRest = loader.TextureRequests.Where(request => request.IsStillWanted()).ToList();
            Assert.Equal(7, firstRest.Count);
            var resolving = firstRest.Select(request => request.ResolvePathAsync(CancellationToken.None)).ToList();
            Assert.True(SpinWait.SpinUntil(() => held.Count == 4, TimeSpan.FromSeconds(5)));

            // Move one row down: rows 2..8 are on screen. Row 8 (the eighth row) asks and waits.
            display.SelectedIndex = 5;
            display.Update(0);
            var afterFirstMove = loader.TextureRequests.Where(request => request.IsStillWanted()).ToList();
            var waitingRow8 = afterFirstMove.Last();
            var row8Task = waitingRow8.ResolvePathAsync(CancellationToken.None);
            await Task.Delay(50);
            Assert.Empty(handler.RequestsTo("/song-8/image"));

            // Row 8 moves just off screen again; its waiting request becomes unwanted.
            display.SelectedIndex = 4;
            display.Update(0);
            Assert.False(waitingRow8.IsStillWanted());

            // A slot gets free: the skipped row is not sent to the server.
            held.Values.First().SetResult(
                OnlinePreviewFixture.BytesResponse(OnlinePreviewFixture.PngBytes, "image/png"));
            Assert.Null(await row8Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Empty(handler.RequestsTo("/song-8/image"));

            // Back on screen at rest: it asks once and gets its picture.
            display.SelectedIndex = 5;
            display.Update(0);
            Volatile.Write(ref grantRow8Immediately, 1);
            // On screen rows 2..8 are asked in order; the fresh row 8 request is last.
            var freshRow8 = loader.TextureRequests[^1];
            Assert.True(freshRow8.IsStillWanted());
            var row8Path = await freshRow8.ResolvePathAsync(CancellationToken.None);
            Assert.NotNull(row8Path);
            var texture = new Moq.Mock<ITexture>();
            freshRow8.OnLoaded(new TextureLoadResult(texture.Object, row8Path, false));
            Assert.Same(texture.Object, display.GetCachedBar(rows[8])!.PreviewImage);
            Assert.Single(handler.RequestsTo("/song-8/image"));
            GC.KeepAlive(resolving);
        }
        finally
        {
            Volatile.Write(ref grantRow8Immediately, 0);
            foreach (var gate in held.Values)
                gate.TrySetResult(OnlinePreviewFixture.BytesResponse(new byte[] { 0, 1, 2 }, "image/png"));
        }
    }

    [Fact]
    public async Task FailedRow_ShouldAskAgainOnlyAfterLeavingTheScreenAndComingBack()
    {
        var (library, handler, _) = await CreateLibraryAsync(
            Enumerable.Range(0, 20).Select(index => OnlinePreviewFixture.SongJson($"song-{index}")).ToArray());
        var loader = new FakeBackgroundAssetLoader();
        var rows = OnlinePreviewFixture.OnlineRows(library);
        var display = new SongListDisplay
        {
            AssetLoader = loader,
            OnlineLibrary = library,
            VisibleRows = 7,
            CurrentList = rows
        };
        display.Activate();
        display.Update(0);

        var initial = loader.TextureRequests.Where(request => request.IsStillWanted()).ToList();
        Assert.Equal(7, initial.Count);
        FakeBackgroundAssetLoader.TextureRequest? row0Request = null;
        foreach (var request in initial)
        {
            var path = await request.ResolvePathAsync(CancellationToken.None);
            if (path != null && IdOf(path) == "song-0")
                row0Request = request;
        }

        Assert.NotNull(row0Request);
        Assert.True(row0Request!.IsStillWanted());
        row0Request.OnLoaded(new TextureLoadResult(null, null, true));

        // Still on screen after one row: failed row does not ask again.
        int beforeMove = loader.TextureRequests.Count;
        display.SelectedIndex = 1;
        display.Update(0);
        Assert.True(display.GetCachedBar(rows[0])!.OnlinePreviewFailed);
        Assert.Equal(6, loader.TextureRequests.Skip(beforeMove).Count(request => request.IsStillWanted()));

        // Leaving the screen clears the failure; coming back asks again and keeps the picture.
        display.SelectedIndex = 10;
        display.Update(0);
        Assert.False(display.GetCachedBar(rows[0])?.OnlinePreviewFailed ?? false);

        int beforeReturn = loader.TextureRequests.Count;
        display.SelectedIndex = 0;
        display.Update(0);
        var returned = loader.TextureRequests.Skip(beforeReturn)
            .Where(request => request.IsStillWanted()).ToList();
        Assert.Equal(7, returned.Count);
        FakeBackgroundAssetLoader.TextureRequest? returnedRow0 = null;
        foreach (var request in returned)
        {
            var path = await request.ResolvePathAsync(CancellationToken.None);
            if (path != null && IdOf(path) == "song-0")
                returnedRow0 = request;
        }

        Assert.NotNull(returnedRow0);
        var texture = new Moq.Mock<ITexture>();
        returnedRow0!.OnLoaded(new TextureLoadResult(texture.Object, null, false));
        Assert.Same(texture.Object, display.GetCachedBar(rows[0])!.PreviewImage);
        Assert.True(handler.RequestCount > 0);
    }

    [Fact]
    public async Task RowWithoutImage_ShouldAskForNothingAndKeepTheDefault()
    {
        var (library, handler, _) = await CreateLibraryAsync(
            OnlinePreviewFixture.SongJson("song-0", image: false));
        var loader = new FakeBackgroundAssetLoader();
        var rows = OnlinePreviewFixture.OnlineRows(library);
        var display = new SongListDisplay
        {
            AssetLoader = loader,
            OnlineLibrary = library,
            VisibleRows = 7,
            CurrentList = rows
        };
        display.Activate();
        display.Update(0);
        display.Update(0);

        Assert.Empty(loader.TextureRequests);
        Assert.Empty(handler.RequestsTo("/song-0/image"));
        Assert.Null(display.GetCachedBar(rows[0])!.PreviewImage);
    }

    [Fact]
    public async Task BrokenRowPicture_ShouldFallBackToDefaultAndNotRetryOnScreen()
    {
        var (library, _, _) = await CreateLibraryAsync(OnlinePreviewFixture.SongJson("song-0"));
        var loader = new FakeBackgroundAssetLoader();
        var rows = OnlinePreviewFixture.OnlineRows(library);
        var display = new SongListDisplay
        {
            AssetLoader = loader,
            OnlineLibrary = library,
            VisibleRows = 7,
            CurrentList = rows
        };
        display.Activate();
        display.Update(0);

        var request = Assert.Single(loader.TextureRequests);
        var path = await request.ResolvePathAsync(CancellationToken.None);
        Assert.NotNull(path);
        request.OnLoaded(new TextureLoadResult(null, path, true));

        Assert.Null(display.GetCachedBar(rows[0])!.PreviewImage);
        Assert.True(display.GetCachedBar(rows[0])!.OnlinePreviewFailed);
        int requests = loader.TextureRequests.Count;
        display.Update(0);
        display.Update(0);
        Assert.Equal(requests, loader.TextureRequests.Count);
    }

    [Fact]
    public async Task LateDuplicateRowPicture_ShouldBeDroppedAndReleased()
    {
        var (library, _, _) = await CreateLibraryAsync(OnlinePreviewFixture.SongJson("song-0"));
        var loader = new FakeBackgroundAssetLoader();
        var rows = OnlinePreviewFixture.OnlineRows(library);
        var display = new SongListDisplay
        {
            AssetLoader = loader,
            OnlineLibrary = library,
            VisibleRows = 7,
            CurrentList = rows
        };
        display.Activate();
        display.Update(0);

        var request = Assert.Single(loader.TextureRequests);
        var first = new Moq.Mock<ITexture>();
        var late = new Moq.Mock<ITexture>();
        request.OnLoaded(new TextureLoadResult(first.Object, null, false));
        Assert.Same(first.Object, display.GetCachedBar(rows[0])!.PreviewImage);

        request.OnLoaded(new TextureLoadResult(late.Object, null, false));

        late.Verify(texture => texture.RemoveReference(), Moq.Times.Once);
        first.Verify(texture => texture.RemoveReference(), Moq.Times.Never);
        Assert.Same(first.Object, display.GetCachedBar(rows[0])!.PreviewImage);
    }

    [Fact]
    public async Task FetchThatAlreadyRuns_ShouldSaveItsFileAfterScrollingAway_AndTheLatePictureIsDropped()
    {
        var songs = Enumerable.Range(0, 20).Select(index => OnlinePreviewFixture.SongJson($"song-{index}")).ToArray();
        var listJson = OnlinePreviewFixture.ListJson(songs);
        var held = new ConcurrentDictionary<string, TaskCompletionSource<HttpResponseMessage>>();
        var handler = new FakeHttpHandler
        {
            Respond = async (request, _, _) =>
            {
                if (OnlinePreviewFixture.IsListRequest(request))
                    return OnlinePreviewFixture.JsonResponse(listJson);
                string id = request.RequestUri!.Segments[^2].TrimEnd('/');
                var gate = new TaskCompletionSource<HttpResponseMessage>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                held[id] = gate;
                return await gate.Task;
            }
        };
        var folder = Path.Combine(_root, "LibraryPreviews");
        var library = OnlinePreviewFixture.CreateLibrary(handler, folder);
        _disposables.Add(library);
        await library.RequestListAsync();

        var scope = new StageBackgroundWorkScope();
        var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance);
        try
        {
            var rows = OnlinePreviewFixture.OnlineRows(library);
            var display = new SongListDisplay
            {
                AssetLoader = loader,
                OnlineLibrary = library,
                VisibleRows = 7,
                CurrentList = rows
            };
            display.Activate();
            display.Update(0);
            Assert.True(SpinWait.SpinUntil(() => held.Count >= 4, TimeSpan.FromSeconds(5)));

            // At least one of the four running rows leaves the screen when the list
            // moves from row 0 to row 5.
            var leavingId = held.Keys.First(id => id != "song-2" && id != "song-3");
            int leavingIndex = IdIndex(leavingId);
            display.SelectedIndex = 5;
            display.Update(0);
            held[leavingId].SetResult(OnlinePreviewFixture.BytesResponse(OnlinePreviewFixture.PngBytes, "image/png"));
            string? saved = null;
            Assert.True(SpinWait.SpinUntil(
                () => (saved = Directory.Exists(folder)
                    ? Directory.EnumerateFiles(folder, $"*-{leavingId}-image.*").FirstOrDefault()
                    : null) != null,
                TimeSpan.FromSeconds(5)), "The running fetch did not keep its file.");
            Assert.NotNull(saved);
            Assert.True(SpinWait.SpinUntil(
                () => scope.WaitForPending(TimeSpan.Zero), TimeSpan.FromSeconds(5)));
            scope.Drain();
            Assert.Null(display.GetCachedBar(rows[leavingIndex])?.PreviewImage);
        }
        finally
        {
            foreach (var gate in held.Values)
                gate.TrySetResult(OnlinePreviewFixture.BytesResponse(new byte[] { 0, 1, 2 }, "image/png"));
            scope.Retire();
        }
    }

    [Fact]
    public async Task FetchThatAlreadyRuns_ShouldSaveItsFileAfterLeavingSongSelect_AndTheLatePictureIsDropped()
    {
        var (library, handler, folder) = await CreateLibraryAsyncWithFolder(OnlinePreviewFixture.SongJson("song-0"));
        var held = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        // The list is already served; make the image endpoint wait.
        handler.Respond = (request, _, _) =>
        {
            if (OnlinePreviewFixture.IsListRequest(request))
                return Task.FromResult(OnlinePreviewFixture.JsonResponse(
                    OnlinePreviewFixture.ListJson(OnlinePreviewFixture.SongJson("song-0")),
                    etag: "\"v1\""));
            if (request.RequestUri!.AbsolutePath.EndsWith("/image", StringComparison.Ordinal))
                return held.Task;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        };
        var scope = new StageBackgroundWorkScope();
        var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance);
        try
        {
            var rows = OnlinePreviewFixture.OnlineRows(library);
            var display = new SongListDisplay
            {
                AssetLoader = loader,
                OnlineLibrary = library,
                VisibleRows = 7,
                CurrentList = rows
            };
            display.Activate();
            display.Update(0);
            Assert.True(SpinWait.SpinUntil(
                () => handler.RequestsTo("/song-0/image").Count == 1, TimeSpan.FromSeconds(5)));

            scope.Retire();
            held.SetResult(OnlinePreviewFixture.BytesResponse(OnlinePreviewFixture.PngBytes, "image/png"));
            Assert.True(SpinWait.SpinUntil(
                () => Directory.Exists(folder)
                    && Directory.EnumerateFiles(folder, "*-song-0-image.*").Any(),
                TimeSpan.FromSeconds(5)), "The running fetch did not keep its file after the stage left.");
            scope.Drain();
            Assert.Null(display.GetCachedBar(rows[0])?.PreviewImage);
        }
        finally
        {
            held.TrySetResult(OnlinePreviewFixture.BytesResponse(new byte[] { 0, 1, 2 }, "image/png"));
            scope.Retire();
        }
    }


    [Fact]
    public async Task FourHeldOnlineFetches_ShouldNotHoldUpALocalPicture()
    {
        var songs = Enumerable.Range(0, 4).Select(index => OnlinePreviewFixture.SongJson($"song-{index}")).ToArray();
        var listJson = OnlinePreviewFixture.ListJson(songs);
        var held = new ConcurrentDictionary<string, TaskCompletionSource<HttpResponseMessage>>();
        var handler = new FakeHttpHandler
        {
            Respond = async (request, _, _) =>
            {
                if (OnlinePreviewFixture.IsListRequest(request))
                    return OnlinePreviewFixture.JsonResponse(listJson);
                string id = request.RequestUri!.Segments[^2].TrimEnd('/');
                var gate = new TaskCompletionSource<HttpResponseMessage>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                held[id] = gate;
                return await gate.Task;
            }
        };
        var library = OnlinePreviewFixture.CreateLibrary(handler, Path.Combine(_root, "LibraryPreviews"));
        _disposables.Add(library);
        await library.RequestListAsync();
        var localPicture = Path.Combine(_root, "local.png");
        File.WriteAllBytes(localPicture, OnlinePreviewFixture.PngBytes);
        var scope = new StageBackgroundWorkScope();
        var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance);
        try
        {
            for (int i = 0; i < 4; i++)
            {
                var onlineSong = library.Current!.Songs[i];
                _ = loader.LoadTexture(
                    token => library.FetchFileAsync(onlineSong, OnlineFileKind.Image, () => true, token),
                    () => true,
                    _ => { },
                    thumbnailSize: 16);
            }

            Assert.True(SpinWait.SpinUntil(() => held.Count == 4, TimeSpan.FromSeconds(5)));
            TextureLoadResult? local = null;
            var worker = loader.LoadTexture(
                _ => Task.FromResult<string?>(localPicture),
                () => true,
                result => local = result,
                thumbnailSize: 16);
            await worker.WaitAsync(TimeSpan.FromSeconds(5));
            scope.Drain();

            Assert.NotNull(local);
            Assert.Equal(localPicture, local!.Value.Path);
        }
        finally
        {
            foreach (var gate in held.Values.ToArray())
                gate.TrySetResult(OnlinePreviewFixture.BytesResponse(OnlinePreviewFixture.PngBytes, "image/png"));
            scope.Retire();
        }
    }

    private async Task<(OnlineLibrary Library, FakeHttpHandler Handler, string Folder)> CreateLibraryAsyncWithFolder(
        params string[] songJsons)
    {
        var folder = Path.Combine(_root, Guid.NewGuid().ToString("N"), "LibraryPreviews");
        var listJson = OnlinePreviewFixture.ListJson(songJsons);
        var handler = new FakeHttpHandler { Respond = OnlinePreviewFixture.RespondWith(listJson, etag: "\"v1\"") };
        var library = OnlinePreviewFixture.CreateLibrary(handler, folder);
        _disposables.Add(library);
        await library.RequestListAsync();
        return (library, handler, folder);
    }

    private async Task<(OnlineLibrary Library, FakeHttpHandler Handler, string Folder)> CreateLibraryAsync(
        params string[] songJsons)
    {
        var (library, handler, folder) = await CreateLibraryAsyncWithFolder(songJsons);
        return (library, handler, folder);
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
