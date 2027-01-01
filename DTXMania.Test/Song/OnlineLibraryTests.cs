using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class OnlineLibraryTests : IDisposable
{
    private const string BaseAddress = "http://library.test";
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "online-library-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = new();

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            try
            {
                disposable.Dispose();
            }
            catch
            {
                // Best effort.
            }
        }

        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort; the OS cleans temp folders.
        }
    }

    private (OnlineLibrary Library, FakeHttpHandler Handler, string Folder) CreateLibrary(
        FakeHttpHandler? handler = null,
        Func<string?>? address = null,
        TimeSpan? timeout = null,
        ILogger<OnlineLibrary>? logger = null,
        string? previewFolder = null,
        Action? onSkippedBeforeCleanup = null)
    {
        handler ??= new FakeHttpHandler();
        var folder = previewFolder ?? Path.Combine(_root, Guid.NewGuid().ToString("N"), "LibraryPreviews");
        var client = new OnlineLibraryClient(new HttpClient(handler), timeout);
        var library = new OnlineLibrary(
            client,
            address ?? (() => BaseAddress),
            folder,
            logger,
            onSkippedBeforeCleanup);
        _disposables.Add(library);
        return (library, handler, folder);
    }

    private static HttpResponseMessage JsonResponse(
        string json,
        string? etag = null,
        HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (etag != null)
            response.Headers.TryAddWithoutValidation("ETag", etag);
        return response;
    }

    private static HttpResponseMessage BytesResponse(
        byte[] bytes,
        string contentType,
        HttpStatusCode status = HttpStatusCode.OK)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new HttpResponseMessage(status) { Content = content };
    }

    private static string SongJson(string id, bool image = true, bool preview = true) =>
        $$"""
        {"id":"{{id}}","title":"Song {{id}}","artist":"Artist","author":"approvedtx","published":"2026-12-16",
         "bpm":134,"seconds":242,"bytes":100,"image":{{(image ? "true" : "false")}},"preview":{{(preview ? "true" : "false")}},
         "charts":[{"label":"MASTER","level":100,"bytes":10,"notes":[1,2,3,4,5,6,7,8,9,10]}]}
        """;

    private static string ListJson(params string[] songs) =>
        "{\"songs\":[" + string.Join(",", songs) + "]}";

    private static bool IsListRequest(HttpRequestMessage request) =>
        request.RequestUri!.AbsolutePath.EndsWith("/library/songs", StringComparison.Ordinal);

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

    private static WeakReference WeakSongOfCurrentList(OnlineLibrary library)
    {
        var song = library.Current!.Songs[0];
        return new WeakReference(song);
    }

    private static void ForceGarbageCollection()
    {
        for (var pass = 0; pass < 3; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    // ── The list request ────────────────────────────────────────────────

    [Fact]
    public async Task RequestList_WithValidList_ShouldGiveList()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (request, _, _) =>
            Task.FromResult(IsListRequest(request)
                ? JsonResponse(ListJson(SongJson("song-1")))
                : new HttpResponseMessage(HttpStatusCode.NotFound));

        await library.RequestListAsync();

        Assert.NotNull(library.Current);
        Assert.Equal(new[] { "song-1" }, library.Current!.Songs.Select(song => song.Id).ToArray());
        var request = Assert.Single(handler.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal(BaseAddress + "/library/songs", request.Url);
    }

    [Fact]
    public async Task RequestList_WithEmptyList_ShouldGiveEmptyList()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, _, _) => Task.FromResult(JsonResponse("{\"songs\":[]}"));

        await library.RequestListAsync();

        Assert.NotNull(library.Current);
        Assert.Empty(library.Current!.Songs);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(500)]
    public async Task RequestList_WhenServerRefuses_ShouldGiveNoList(int statusCode)
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, _, _) =>
            Task.FromResult(new HttpResponseMessage((HttpStatusCode)statusCode));

        await library.RequestListAsync();

        Assert.Null(library.Current);
    }

    [Fact]
    public async Task RequestList_WithRedirectToLoginPage_ShouldNotFollowAndGiveNoList()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, index, _) =>
        {
            if (index == 0)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(BaseAddress + "/login");
                return Task.FromResult(redirect);
            }
            return Task.FromResult(JsonResponse(ListJson(SongJson("login-page"))));
        };

        await library.RequestListAsync();

        Assert.Null(library.Current);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(BaseAddress + "/library/songs", request.Url);
    }

    [Theory]
    [InlineData("<html>login</html>")]
    [InlineData("{broken")]
    [InlineData("{\"title\":\"no songs\"}")]
    [InlineData("{\"songs\":{}}")]
    public async Task RequestList_WhenAnswerIsNotAValidList_ShouldGiveNoList(string body)
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/html")
            });

        await library.RequestListAsync();

        Assert.Null(library.Current);
    }

    [Fact]
    public async Task RequestList_WhenConnectionFails_ShouldGiveNoList()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, _, _) => throw new HttpRequestException("connection refused");

        await library.RequestListAsync();

        Assert.Null(library.Current);
    }

    [Fact]
    public async Task RequestList_WhenNoAnswerInTime_ShouldGiveNoList()
    {
        var (library, handler, _) = CreateLibrary(timeout: TimeSpan.FromMilliseconds(50));
        handler.Respond = async (_, _, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return JsonResponse(ListJson(SongJson("late")));
        };

        var request = library.RequestListAsync();
        await request.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Null(library.Current);
    }

    [Fact]
    public async Task RequestList_WhenRefused_ShouldLogOneInformationLineWithoutAddress()
    {
        var logger = new CapturingLogger<OnlineLibrary>();
        var (library, handler, _) = CreateLibrary(logger: logger);
        handler.Respond = (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));

        await library.RequestListAsync();

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.DoesNotContain("library.test", entry.Message);
        Assert.DoesNotContain("http://", entry.Message);
    }

    [Fact]
    public async Task RequestList_WithDefaultAddress_ShouldUseBuiltInAddress()
    {
        var (library, handler, _) = CreateLibrary(address: () => "Default");
        handler.Respond = (_, _, _) => Task.FromResult(JsonResponse("{\"songs\":[]}"));

        await library.RequestListAsync();

        Assert.Equal(
            OnlineLibraryClient.DefaultAddress + "/library/songs",
            Assert.Single(handler.Requests).Url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RequestList_WithEmptyAddress_ShouldSendNothing(string address)
    {
        var (library, handler, _) = CreateLibrary(address: () => address);

        await library.RequestListAsync();

        Assert.Equal(0, handler.RequestCount);
        Assert.Null(library.Current);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("Default", OnlineLibraryClient.DefaultAddress)]
    [InlineData(" default ", OnlineLibraryClient.DefaultAddress)]
    [InlineData("http://localhost:8080/", "http://localhost:8080")]
    [InlineData("not an address", null)]
    public void ResolveAddress_ShouldMatchTheSettingContract(string? configured, string? expected)
    {
        Assert.Equal(expected, OnlineLibraryClient.ResolveAddress(configured));
    }

    [Fact]
    public async Task RequestList_WhenNotModified_ShouldKeepSameObjectAndSendETag()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, index, _) => Task.FromResult(index == 0
            ? JsonResponse(ListJson(SongJson("song-1")), etag: "\"v1\"")
            : new HttpResponseMessage(HttpStatusCode.NotModified));

        await library.RequestListAsync();
        var first = library.Current;
        await library.RequestListAsync();

        Assert.NotNull(first);
        Assert.Same(first, library.Current);
        Assert.Equal("\"v1\"", handler.Requests[1].IfNoneMatch);
    }

    [Fact]
    public async Task RequestList_WhenNotModifiedAfterRefused_ShouldBringTheListBack()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, index, _) => Task.FromResult(index switch
        {
            0 => JsonResponse(ListJson(SongJson("song-1")), etag: "\"v1\""),
            1 => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            _ => new HttpResponseMessage(HttpStatusCode.NotModified)
        });

        await library.RequestListAsync();
        var first = library.Current;
        await library.RequestListAsync();
        Assert.Null(library.Current);
        await library.RequestListAsync();

        Assert.Same(first, library.Current);
        Assert.Equal("\"v1\"", handler.Requests[2].IfNoneMatch);
    }

    [Fact]
    public async Task RequestList_WhenNotModifiedWithoutEarlierList_ShouldGiveNone()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));

        await library.RequestListAsync();

        Assert.Null(library.Current);
    }

    [Fact]
    public async Task RequestList_WithUnchangedETag_ShouldKeepSameObject()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, index, _) => Task.FromResult(index == 0
            ? JsonResponse(ListJson(SongJson("first")), etag: "\"v1\"")
            : JsonResponse(ListJson(SongJson("second")), etag: "\"v1\""));

        await library.RequestListAsync();
        var first = library.Current;
        await library.RequestListAsync();

        Assert.Same(first, library.Current);
    }

    [Fact]
    public async Task RequestList_CalledTwiceWhileRunning_ShouldSendOnce()
    {
        var (library, handler, _) = CreateLibrary();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Respond = async (_, _, _) =>
        {
            started.TrySetResult();
            return await release.Task;
        };

        var first = library.RequestListAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = library.RequestListAsync();

        Assert.Same(first, second);
        Assert.Equal(1, handler.RequestCount);
        Assert.Null(library.Current);

        release.SetResult(JsonResponse(ListJson(SongJson("song-1"))));
        await first.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, handler.RequestCount);
        Assert.NotNull(library.Current);
    }

    [Fact]
    public async Task RequestList_WhileRunning_ShouldKeepLastAnswer()
    {
        var (library, handler, _) = CreateLibrary();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        handler.Respond = async (_, _, _) =>
        {
            if (System.Threading.Interlocked.Increment(ref calls) == 1)
                return JsonResponse(ListJson(SongJson("first")), etag: "\"v1\"");
            started.TrySetResult();
            return await release.Task;
        };

        await library.RequestListAsync();
        var first = library.Current;
        var secondRequest = library.RequestListAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Same(first, library.Current);

        release.SetResult(JsonResponse(ListJson(SongJson("second")), etag: "\"v2\""));
        await secondRequest.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.NotSame(first, library.Current);
        Assert.Equal("second", library.Current!.Songs[0].Id);
    }

    [Fact]
    public async Task AdoptedLists_ShouldNotRetainSongsAfterCallersDropThem()
    {
        var (library, handler, _) = CreateLibrary();
        var listCalls = 0;
        handler.Respond = (request, _, _) =>
        {
            if (!IsListRequest(request))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var call = System.Threading.Interlocked.Increment(ref listCalls);
            return Task.FromResult(JsonResponse(ListJson(SongJson($"song-{call}"))));
        };

        await library.RequestListAsync();
        var weakSong = WeakSongOfCurrentList(library);
        for (var visit = 0; visit < 3; visit++)
            await library.RequestListAsync();
        ForceGarbageCollection();

        Assert.NotNull(library.Current);
        Assert.False(weakSong.IsAlive);
    }

    // ── Files ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(OnlineFileKind.Image, "image/png", ".png")]
    [InlineData(OnlineFileKind.Image, "image/jpeg", ".jpg")]
    [InlineData(OnlineFileKind.Image, "image/bmp", ".bmp")]
    [InlineData(OnlineFileKind.Preview, "audio/wav", ".wav")]
    [InlineData(OnlineFileKind.Preview, "audio/ogg", ".ogg")]
    [InlineData(OnlineFileKind.Preview, "audio/mpeg", ".mp3")]
    [InlineData(OnlineFileKind.Preview, "audio/x-xa", ".xa")]
    public async Task FetchFile_ShouldNameFileByContentType(
        OnlineFileKind kind,
        string contentType,
        string expectedEnding)
    {
        var (library, handler, _) = CreateLibrary();
        var payload = Encoding.UTF8.GetBytes("payload");
        handler.Respond = (request, _, _) => Task.FromResult(IsListRequest(request)
            ? JsonResponse(ListJson(SongJson("song-1")))
            : BytesResponse(payload, contentType));
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        var path = await library.FetchFileAsync(song, kind, () => true);

        Assert.NotNull(path);
        Assert.EndsWith(expectedEnding, path);
        Assert.Equal(payload, File.ReadAllBytes(path!));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path!)!));
        var endpoint = kind == OnlineFileKind.Image ? "image" : "preview";
        var request = Assert.Single(
            handler.Requests,
            item => !item.Url.EndsWith("/library/songs", StringComparison.Ordinal));
        Assert.EndsWith($"/library/songs/{song.Id}/{endpoint}", request.Url);
    }

    [Theory]
    [InlineData(OnlineFileKind.Image, "image/webp")]
    [InlineData(OnlineFileKind.Preview, "audio/flac")]
    public async Task FetchFile_WithTypeTheGameCannotDecode_ShouldGiveNoFile(
        OnlineFileKind kind,
        string contentType)
    {
        var (library, handler, folder) = CreateLibrary();
        handler.Respond = (request, _, _) => Task.FromResult(IsListRequest(request)
            ? JsonResponse(ListJson(SongJson("song-1")))
            : BytesResponse(Encoding.UTF8.GetBytes("unsupported"), contentType));
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        var path = await library.FetchFileAsync(song, kind, () => true);

        Assert.Null(path);
        Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task FetchFile_WhenListSaysItDoesNotExist_ShouldNotRequest()
    {
        var (library, handler, _) = CreateLibrary();
        handler.Respond = (_, _, _) =>
            Task.FromResult(JsonResponse(ListJson(SongJson("song-1", image: false, preview: false))));
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        Assert.Null(await library.FetchFileAsync(song, OnlineFileKind.Image, () => true));
        Assert.Null(await library.FetchFileAsync(song, OnlineFileKind.Preview, () => true));
        Assert.Single(handler.Requests);
        Assert.EndsWith("/library/songs", handler.Requests[0].Url);
    }

    [Fact]
    public async Task FetchFile_ForTwoCallers_ShouldFetchOncePerList()
    {
        var (library, handler, _) = CreateLibrary();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var payload = Encoding.UTF8.GetBytes("picture");
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
                return JsonResponse(ListJson(SongJson("song-1")));
            started.TrySetResult();
            return await release.Task;
        };
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        var first = library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        release.SetResult(BytesResponse(payload, "image/png"));

        var paths = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.NotNull(paths[0]);
        Assert.Equal(paths[0], paths[1]);
        Assert.Equal(1, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));

        var third = await library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        Assert.Equal(paths[0], third);
        Assert.Equal(1, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FetchFile_RunsFourAtATime()
    {
        var (library, handler, _) = CreateLibrary();
        var songs = Enumerable.Range(0, 5).Select(index => $"song-{index}").ToArray();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0;
        var maxActive = 0;
        var maxLock = new object();
        var imageRequests = 0;
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
                return JsonResponse(ListJson(songs.Select(id => SongJson(id)).ToArray()));

            var nowActive = System.Threading.Interlocked.Increment(ref active);
            lock (maxLock)
                maxActive = Math.Max(maxActive, nowActive);
            if (System.Threading.Interlocked.Increment(ref imageRequests) == 4)
                started.TrySetResult();
            try
            {
                await release.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return BytesResponse(new byte[] { 1, 2, 3 }, "image/png");
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref active);
            }
        };
        await library.RequestListAsync();
        var list = library.Current!.Songs;

        var fetches = list.Select(song => library.FetchFileAsync(song, OnlineFileKind.Image, () => true)).ToArray();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(50);

        Assert.Equal(4, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
        Assert.Equal(4, maxActive);

        release.SetResult();
        var paths = await Task.WhenAll(fetches).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.All(paths, path => Assert.NotNull(path));
        Assert.Equal(5, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
        Assert.Equal(4, maxActive);
    }

    [Fact]
    public async Task FetchFile_ThatIsNoLongerWantedWhenItsTurnComes_ShouldBeSkipped()
    {
        var (library, handler, _) = CreateLibrary();
        var songs = Enumerable.Range(0, 5).Select(index => $"song-{index}").ToArray();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var imageRequests = 0;
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
                return JsonResponse(ListJson(songs.Select(id => SongJson(id)).ToArray()));
            if (System.Threading.Interlocked.Increment(ref imageRequests) == 4)
                started.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return BytesResponse(new byte[] { 1 }, "image/png");
        };
        await library.RequestListAsync();
        var list = library.Current!.Songs;

        var blockers = list.Take(4)
            .Select(song => library.FetchFileAsync(song, OnlineFileKind.Image, () => true))
            .ToArray();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var wanted = true;
        var skipped = library.FetchFileAsync(list[4], OnlineFileKind.Image, () => wanted);
        await Task.Delay(50);
        wanted = false;
        release.SetResult();

        await Task.WhenAll(blockers).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Null(await skipped.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.DoesNotContain(handler.Requests, request => request.Url.Contains("song-4", StringComparison.Ordinal));

        wanted = true;
        var later = await library.FetchFileAsync(list[4], OnlineFileKind.Image, () => wanted);
        Assert.NotNull(later);
        Assert.Contains(handler.Requests, request => request.Url.EndsWith("/song-4/image", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FetchFile_ThatFailed_ShouldWorkTheNextTime()
    {
        var (library, handler, folder) = CreateLibrary();
        var payload = Encoding.UTF8.GetBytes("picture");
        var imageCalls = 0;
        handler.Respond = (request, _, _) =>
        {
            if (IsListRequest(request))
                return Task.FromResult(JsonResponse(ListJson(SongJson("song-1"))));
            return Task.FromResult(System.Threading.Interlocked.Increment(ref imageCalls) == 1
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : BytesResponse(payload, "image/png"));
        };
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        Assert.Null(await library.FetchFileAsync(song, OnlineFileKind.Image, () => true));
        Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));

        var path = await library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        Assert.NotNull(path);
        Assert.Equal(payload, File.ReadAllBytes(path!));
        Assert.Equal(2, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FetchFile_AfterCallerGaveUp_ShouldFinishAndKeepItsFile()
    {
        var (library, handler, folder) = CreateLibrary();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var payload = Encoding.UTF8.GetBytes("picture");
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
                return JsonResponse(ListJson(SongJson("song-1")));
            started.TrySetResult();
            return await release.Task;
        };
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        using var cancellation = new CancellationTokenSource();
        var fetch = library.FetchFileAsync(song, OnlineFileKind.Image, () => true, cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancellation.Cancel();
        Assert.Null(await fetch.WaitAsync(TimeSpan.FromSeconds(2)));

        release.SetResult(BytesResponse(payload, "image/png"));
        await WaitUntilAsync(() => Directory.GetFiles(folder, "*.png").Length == 1);
        var path = Assert.Single(Directory.GetFiles(folder, "*.png"));
        Assert.Equal(payload, File.ReadAllBytes(path));

        var again = await library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        Assert.Equal(path, again);
        Assert.Equal(1, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FetchFile_WhenCallerStopsWantingIt_ShouldFinishAndKeepItsFile()
    {
        var (library, handler, folder) = CreateLibrary();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var payload = Encoding.UTF8.GetBytes("picture");
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
                return JsonResponse(ListJson(SongJson("song-1")));
            started.TrySetResult();
            return await release.Task;
        };
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        var wanted = true;
        var fetch = library.FetchFileAsync(song, OnlineFileKind.Image, () => wanted);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        wanted = false;
        release.SetResult(BytesResponse(payload, "image/png"));

        Assert.Null(await fetch.WaitAsync(TimeSpan.FromSeconds(2)));
        await WaitUntilAsync(() => Directory.GetFiles(folder, "*.png").Length == 1);

        wanted = true;
        var path = await library.FetchFileAsync(song, OnlineFileKind.Image, () => wanted);
        Assert.NotNull(path);
        Assert.Equal(payload, File.ReadAllBytes(path!));
        Assert.Equal(1, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FetchFile_ShouldNotExposeHalfWrittenFileUnderFinalName()
    {
        var (library, handler, folder) = CreateLibrary();
        var firstRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new byte[] { 1, 2, 3 };
        var second = new byte[] { 4, 5, 6 };
        handler.Respond = (request, _, _) =>
        {
            if (IsListRequest(request))
                return Task.FromResult(JsonResponse(ListJson(SongJson("song-1"))));
            var content = new StreamContent(new GatedStream(first, second, firstRead, release));
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        };
        await library.RequestListAsync();
        var song = library.Current!.Songs[0];

        var fetch = library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        await firstRead.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(Directory.GetFiles(folder, "*.png"));

        release.SetResult();
        var path = await fetch.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.NotNull(path);
        Assert.EndsWith(".png", path);
        Assert.Equal(first.Concat(second).ToArray(), File.ReadAllBytes(path!));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public async Task Startup_ShouldEmptyThePreviewFolderBeforeTheFirstFetch()
    {
        var folder = Path.Combine(_root, Guid.NewGuid().ToString("N"), "LibraryPreviews");
        Directory.CreateDirectory(Path.Combine(folder, "nested"));
        File.WriteAllText(Path.Combine(folder, "1-old-image.png"), "old");
        File.WriteAllText(Path.Combine(folder, "nested", "old.tmp"), "old");

        var (library, _, _) = CreateLibrary(previewFolder: folder);
        await library.StartupCleanup.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public async Task FetchFile_ForOldListAfterNewListBecameCurrent_ShouldStayWithTheOldList()
    {
        var (library, handler, _) = CreateLibrary();
        var oldStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOld = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listCalls = 0;
        var imageCalls = 0;
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
            {
                var call = System.Threading.Interlocked.Increment(ref listCalls);
                return call == 1
                    ? JsonResponse(ListJson(SongJson("same-id")), etag: "\"v1\"")
                    : JsonResponse(ListJson(SongJson("same-id")), etag: "\"v2\"");
            }

            if (System.Threading.Interlocked.Increment(ref imageCalls) == 1)
            {
                oldStarted.TrySetResult();
                return await releaseOld.Task;
            }
            return BytesResponse(Encoding.UTF8.GetBytes("new"), "image/png");
        };

        await library.RequestListAsync();
        var oldSong = library.Current!.Songs[0];
        await library.RequestListAsync();
        var newSong = library.Current!.Songs[0];
        Assert.NotSame(oldSong, newSong);

        var oldFetch = library.FetchFileAsync(oldSong, OnlineFileKind.Image, () => true);
        await oldStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var newFetch = library.FetchFileAsync(newSong, OnlineFileKind.Image, () => true);
        await WaitUntilAsync(
            () => handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)) == 2,
            timeoutMs: 500);
        var newPath = await newFetch.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(newPath);
        Assert.StartsWith("2-", Path.GetFileName(newPath!));
        Assert.Equal("new", File.ReadAllText(newPath!));

        releaseOld.SetResult(BytesResponse(Encoding.UTF8.GetBytes("old"), "image/png"));
        var oldPath = await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(oldPath);
        Assert.StartsWith("1-", Path.GetFileName(oldPath!));
        Assert.Equal("old", File.ReadAllText(oldPath!));
        Assert.NotEqual(newPath, oldPath);
        Assert.Equal("new", File.ReadAllText(newPath!));

        var currentPath = await library.FetchFileAsync(newSong, OnlineFileKind.Image, () => true);
        Assert.Equal(newPath, currentPath);
        Assert.Equal(2, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FetchFile_SkippedOperation_ShouldNotDeleteReplacementTemporaryFile()
    {
        var skippedEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSkipped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (library, handler, folder) = CreateLibrary(onSkippedBeforeCleanup: () =>
        {
            skippedEntered.TrySetResult();
            releaseSkipped.Task.GetAwaiter().GetResult();
        });
        var songs = Enumerable.Range(0, 4).Select(index => $"blocker-{index}").Append("shared").ToArray();
        var blockersStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBlockers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockerRequests = 0;
        var replacementFirstRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReplacementBody = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new byte[] { 1, 2 };
        var second = new byte[] { 3, 4 };
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
                return JsonResponse(ListJson(songs.Select(id => SongJson(id)).ToArray()));
            if (request.RequestUri!.AbsolutePath.Contains("blocker-", StringComparison.Ordinal))
            {
                if (System.Threading.Interlocked.Increment(ref blockerRequests) == 4)
                    blockersStarted.TrySetResult();
                await releaseBlockers.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return BytesResponse(new byte[] { 9 }, "image/png");
            }
            var content = new StreamContent(new GatedStream(first, second, replacementFirstRead, releaseReplacementBody));
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        };
        await library.RequestListAsync();
        var list = library.Current!.Songs;
        var shared = list.Single(song => song.Id == "shared");

        var blockerFetches = list.Where(song => song.Id.StartsWith("blocker-", StringComparison.Ordinal))
            .Select(song => library.FetchFileAsync(song, OnlineFileKind.Image, () => true))
            .ToArray();
        await blockersStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var oldWanted = true;
        var oldFetch = library.FetchFileAsync(shared, OnlineFileKind.Image, () => oldWanted);
        await Task.Delay(50);
        oldWanted = false;
        releaseBlockers.SetResult();
        await Task.WhenAll(blockerFetches).WaitAsync(TimeSpan.FromSeconds(2));
        await skippedEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var replacementFetch = library.FetchFileAsync(shared, OnlineFileKind.Image, () => true);
        await replacementFirstRead.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotEmpty(Directory.GetFiles(folder, "*.tmp"));

        releaseSkipped.SetResult();
        Assert.Null(await oldFetch.WaitAsync(TimeSpan.FromSeconds(2)));
        releaseReplacementBody.SetResult();
        var path = await replacementFetch.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.Equal(first.Concat(second).ToArray(), File.ReadAllBytes(path!));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public async Task FetchFile_ForChangedListWithSameSongId_ShouldKeepNewFileWhenOldAnswerComesLast()
    {
        var (library, handler, _) = CreateLibrary();
        var oldStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOld = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listCalls = 0;
        var imageCalls = 0;
        handler.Respond = async (request, _, _) =>
        {
            if (IsListRequest(request))
            {
                var call = System.Threading.Interlocked.Increment(ref listCalls);
                return call == 1
                    ? JsonResponse(ListJson(SongJson("same-id")), etag: "\"v1\"")
                    : JsonResponse(ListJson(SongJson("same-id")), etag: "\"v2\"");
            }

            if (System.Threading.Interlocked.Increment(ref imageCalls) == 1)
            {
                oldStarted.TrySetResult();
                return await releaseOld.Task;
            }
            return BytesResponse(Encoding.UTF8.GetBytes("new"), "image/png");
        };

        await library.RequestListAsync();
        var oldSong = library.Current!.Songs[0];
        var oldFetch = library.FetchFileAsync(oldSong, OnlineFileKind.Image, () => true);
        await oldStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await library.RequestListAsync();
        var newSong = library.Current!.Songs[0];
        var newPath = await library.FetchFileAsync(newSong, OnlineFileKind.Image, () => true);
        Assert.NotNull(newPath);
        Assert.Equal("new", File.ReadAllText(newPath!));
        Assert.StartsWith("2-", Path.GetFileName(newPath!));

        releaseOld.SetResult(BytesResponse(Encoding.UTF8.GetBytes("old"), "image/png"));
        var oldPath = await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(oldPath);
        Assert.StartsWith("1-", Path.GetFileName(oldPath!));
        Assert.Equal("old", File.ReadAllText(oldPath!));
        Assert.NotEqual(newPath, oldPath);

        var currentPath = await library.FetchFileAsync(newSong, OnlineFileKind.Image, () => true);
        Assert.Equal(newPath, currentPath);
        Assert.Equal("new", File.ReadAllText(currentPath!));
        Assert.Equal(2, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FetchFile_AfterNotModified_ShouldNotFetchAgain()
    {
        var (library, handler, _) = CreateLibrary();
        var listCalls = 0;
        var payload = Encoding.UTF8.GetBytes("picture");
        handler.Respond = (request, _, _) =>
        {
            if (IsListRequest(request))
            {
                return Task.FromResult(System.Threading.Interlocked.Increment(ref listCalls) == 1
                    ? JsonResponse(ListJson(SongJson("song-1")), etag: "\"v1\"")
                    : new HttpResponseMessage(HttpStatusCode.NotModified));
            }
            return Task.FromResult(BytesResponse(payload, "image/png"));
        };
        await library.RequestListAsync();
        var firstList = library.Current;
        var song = firstList!.Songs[0];
        var path = await library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        Assert.NotNull(path);

        await library.RequestListAsync();

        Assert.Same(firstList, library.Current);
        var again = await library.FetchFileAsync(song, OnlineFileKind.Image, () => true);
        Assert.Equal(path, again);
        Assert.Equal(1, handler.Requests.Count(request => request.Url.EndsWith("/image", StringComparison.Ordinal)));
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly object _gate = new();

        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (_gate)
            {
                Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }

    private sealed class GatedStream : Stream
    {
        private readonly byte[] _first;
        private readonly byte[] _second;
        private readonly TaskCompletionSource _firstRead;
        private readonly TaskCompletionSource _release;
        private int _stage;

        public GatedStream(
            byte[] first,
            byte[] second,
            TaskCompletionSource firstRead,
            TaskCompletionSource release)
        {
            _first = first;
            _second = second;
            _firstRead = firstRead;
            _release = release;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            var stage = Volatile.Read(ref _stage);
            if (stage == 0)
            {
                Volatile.Write(ref _stage, 1);
                _firstRead.TrySetResult();
                _first.CopyTo(buffer);
                return _first.Length;
            }
            if (stage == 1)
            {
                await _release.Task.WaitAsync(cancellationToken);
                Volatile.Write(ref _stage, 2);
                _second.CopyTo(buffer);
                return _second.Length;
            }
            return 0;
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
