using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using DTXMania.E2E.Support;

namespace DTXMania.E2E;

[Trait("Category", "E2E-Support")]
public sealed class FakeLibraryServerTests
{
    [Fact]
    public async Task List_ShouldServeGeneratedSongsWithEtag_AndAnswer304WhenUnchanged()
    {
        using var server = new FakeLibraryServer();
        using var client = new HttpClient();

        var response = await client.GetAsync(server.BaseUrl + "/library/songs");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var etag = Assert.Single(response.Headers.GetValues("ETag"));
        Assert.False(string.IsNullOrWhiteSpace(etag));
        Assert.Equal(server.ETag, etag);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var songs = document.RootElement.GetProperty("songs").EnumerateArray().ToList();
        Assert.NotEmpty(songs);
        Assert.Contains(songs, song => song.GetProperty("image").GetBoolean());
        Assert.Contains(songs, song => song.GetProperty("preview").GetBoolean());
        var first = songs[0];
        Assert.False(string.IsNullOrWhiteSpace(first.GetProperty("id").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(first.GetProperty("title").GetString()));
        Assert.True(first.GetProperty("charts").GetArrayLength() > 0);
        Assert.Equal(10, first.GetProperty("charts")[0].GetProperty("notes").GetArrayLength());

        using var conditional = new HttpRequestMessage(HttpMethod.Get, server.BaseUrl + "/library/songs");
        conditional.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var notModified = await client.SendAsync(conditional);

        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
        Assert.Equal(etag, Assert.Single(notModified.Headers.GetValues("ETag")));

        var requests = server.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal("GET", requests[0].Method);
        Assert.Equal("/library/songs", requests[0].Path);
        Assert.Equal(200, requests[0].Status);
        Assert.Equal("GET", requests[1].Method);
        Assert.Equal("/library/songs", requests[1].Path);
        Assert.Equal(etag, requests[1].Headers["If-None-Match"]);
        Assert.Equal(304, requests[1].Status);
    }

    [Fact]
    public async Task ImageAndPreview_ShouldServeGeneratedPngAndWav_And404WhenMissing()
    {
        var songs = new[]
        {
            Song("with-media", hasImage: true, hasPreview: true),
            Song("without-media", hasImage: false, hasPreview: false)
        };
        using var server = new FakeLibraryServer(songs);
        using var client = new HttpClient();

        var image = await client.GetAsync(server.BaseUrl + "/library/songs/with-media/image");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        var imageBytes = await image.Content.ReadAsByteArrayAsync();
        Assert.True(imageBytes.Length > 8);
        Assert.Equal(
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
            imageBytes.Take(8).ToArray());

        var preview = await client.GetAsync(server.BaseUrl + "/library/songs/with-media/preview");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal("audio/wav", preview.Content.Headers.ContentType?.MediaType);
        var previewBytes = await preview.Content.ReadAsByteArrayAsync();
        Assert.True(previewBytes.Length > 44);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(previewBytes, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(previewBytes, 8, 4));

        foreach (var path in new[]
                 {
                     "/library/songs/without-media/image",
                     "/library/songs/without-media/preview",
                     "/library/songs/unknown/image",
                     "/library/songs/unknown/preview"
                 })
        {
            var missing = await client.GetAsync(server.BaseUrl + path);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        Assert.Contains(server.Requests, request =>
            request.Path == "/library/songs/with-media/image" && request.Status == 200);
        Assert.Contains(server.Requests, request =>
            request.Path == "/library/songs/with-media/preview" && request.Status == 200);
        Assert.Contains(server.Requests, request =>
            request.Path == "/library/songs/without-media/image" && request.Status == 404);
    }

    [Fact]
    public async Task Answer_ShouldSwitchBetweenList304401403RedirectHtmlAndSilence()
    {
        using var server = new FakeLibraryServer();
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });

        server.Answer = FakeLibraryAnswer.NotModified;
        var notModified = await client.GetAsync(server.BaseUrl + "/library/songs");
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);

        server.Answer = FakeLibraryAnswer.Unauthorized;
        var unauthorized = await client.GetAsync(server.BaseUrl + "/library/songs");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        server.Answer = FakeLibraryAnswer.Forbidden;
        var forbidden = await client.GetAsync(server.BaseUrl + "/library/songs");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        server.Answer = FakeLibraryAnswer.Html;
        var html = await client.GetAsync(server.BaseUrl + "/library/songs");
        Assert.Equal(HttpStatusCode.OK, html.StatusCode);
        Assert.Equal("text/html", html.Content.Headers.ContentType?.MediaType);

        server.Answer = FakeLibraryAnswer.LoginRedirect;
        var redirect = await client.GetAsync(server.BaseUrl + "/library/songs");
        Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
        Assert.NotNull(redirect.Headers.Location);
        var location = redirect.Headers.Location!;
        Assert.Equal("/login", location.OriginalString);
        Assert.DoesNotContain(server.Requests, request => request.Path == "/login");
        var login = await client.GetAsync(new Uri(new Uri(server.BaseUrl), location));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("text/html", login.Content.Headers.ContentType?.MediaType);

        server.Answer = FakeLibraryAnswer.ValidList;
        var list = await client.GetAsync(server.BaseUrl + "/library/songs");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal("application/json", list.Content.Headers.ContentType?.MediaType);

        var requests = server.Requests;
        Assert.Contains(requests, request => request.Path == "/library/songs" && request.Status == 304);
        Assert.Contains(requests, request => request.Path == "/library/songs" && request.Status == 401);
        Assert.Contains(requests, request => request.Path == "/library/songs" && request.Status == 403);
        Assert.Contains(requests, request => request.Path == "/library/songs" && request.Status == 302);
        Assert.Contains(requests, request => request.Path == "/library/songs" && request.Status == 200);
        Assert.Contains(requests, request => request.Path == "/login" && request.Status == 200);
    }

    [Fact]
    public async Task SilentAnswer_ShouldHoldTheRequestUntilTheAnswerChanges()
    {
        using var server = new FakeLibraryServer();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        server.Answer = FakeLibraryAnswer.Silent;

        var pending = client.GetAsync(server.BaseUrl + "/library/songs");
        await WaitUntilAsync(() => server.Requests.Any(request => request.Path == "/library/songs"));
        Assert.False(pending.IsCompleted);
        Assert.Equal(0, server.Requests.Single(request => request.Path == "/library/songs").Status);

        server.Answer = FakeLibraryAnswer.Forbidden;
        var response = await pending;

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(403, server.Requests.Single(request => request.Path == "/library/songs").Status);
    }

    [Fact]
    public async Task SilentAnswer_ShouldHoldOnlyTheListRequest_WhileMediaAndLoginAnswerImmediately()
    {
        var songs = new[]
        {
            Song("with-media", hasImage: true, hasPreview: true)
        };
        using var server = new FakeLibraryServer(songs);
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        server.Answer = FakeLibraryAnswer.Silent;

        var heldList = client.GetAsync(server.BaseUrl + "/library/songs");
        await WaitUntilAsync(() => server.Requests.Any(request => request.Path == "/library/songs"));
        Assert.False(heldList.IsCompleted);

        var image = await client.GetAsync(server.BaseUrl + "/library/songs/with-media/image")
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);

        var preview = await client.GetAsync(server.BaseUrl + "/library/songs/with-media/preview")
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal("audio/wav", preview.Content.Headers.ContentType?.MediaType);

        var login = await client.GetAsync(server.BaseUrl + "/login")
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("text/html", login.Content.Headers.ContentType?.MediaType);

        Assert.False(heldList.IsCompleted);
        server.Answer = FakeLibraryAnswer.ValidList;
        var list = await heldList.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal("application/json", list.Content.Headers.ContentType?.MediaType);

        Assert.Contains(server.Requests, request =>
            request.Path == "/library/songs/with-media/image" && request.Status == 200);
        Assert.Contains(server.Requests, request =>
            request.Path == "/library/songs/with-media/preview" && request.Status == 200);
        Assert.Contains(server.Requests, request => request.Path == "/login" && request.Status == 200);
        Assert.Contains(server.Requests, request => request.Path == "/library/songs" && request.Status == 200);
    }

    [Fact]
    public async Task Dispose_WhileHoldingASilentRequest_ShouldCloseTheConnection()
    {
        var server = new FakeLibraryServer();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        server.Answer = FakeLibraryAnswer.Silent;

        var pending = client.GetAsync(server.BaseUrl + "/library/songs");
        await WaitUntilAsync(() => server.Requests.Any(request => request.Path == "/library/songs"));
        Assert.False(pending.IsCompleted);

        server.Dispose();

        var completed = await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(pending, completed);
        Assert.NotNull(await Record.ExceptionAsync(async () => await pending));

        // Idempotent and no longer accepting requests.
        server.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(server.BaseUrl + "/library/songs"));
    }

    private static FakeLibrarySong Song(string id, bool hasImage, bool hasPreview) =>
        new(
            id,
            "Title " + id,
            "Artist",
            "approvedtx",
            "2026-12-16",
            120,
            60,
            1_000_000,
            hasImage,
            hasPreview,
            new[]
            {
                new FakeLibraryChart("MASTER", 500, 48_213, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })
            });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Timed out waiting for the fake library server request.");
            await Task.Delay(10);
        }
    }
}
