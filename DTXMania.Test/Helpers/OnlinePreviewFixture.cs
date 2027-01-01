using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Online;

namespace DTXMania.Test.Helpers;

/// <summary>Small fake-server helpers for the DTXCX-85 preview tests.</summary>
internal static class OnlinePreviewFixture
{
    public const string BaseAddress = "http://library.test";

    /// <summary>A valid 1x1 RGBA PNG.</summary>
    public static byte[] PngBytes { get; } = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");

    public static string SongJson(
        string id, bool image = true, bool preview = true, int day = 16) =>
        $$"""
        {"id":"{{id}}","title":"Song {{id}}","artist":"Artist","author":"approvedtx","published":"2026-12-{{day:00}}",
         "bpm":134,"seconds":242,"bytes":100,"image":{{(image ? "true" : "false")}},"preview":{{(preview ? "true" : "false")}},
         "charts":[{"label":"MASTER","level":100,"bytes":10,"notes":[1,2,3,4,5,6,7,8,9,10]}]}
        """;

    public static string ListJson(params string[] songJsons) =>
        "{\"songs\":[" + string.Join(",", songJsons) + "]}";

    public static HttpResponseMessage JsonResponse(
        string json, string? etag = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (etag != null)
            response.Headers.TryAddWithoutValidation("ETag", etag);
        return response;
    }

    public static HttpResponseMessage BytesResponse(byte[] bytes, string contentType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    public static bool IsListRequest(HttpRequestMessage request) =>
        request.RequestUri!.AbsolutePath.EndsWith("/library/songs", StringComparison.Ordinal);

    public static bool IsImageRequest(HttpRequestMessage request, string id) =>
        request.RequestUri!.AbsolutePath.EndsWith($"/library/songs/{id}/image", StringComparison.Ordinal);

    public static bool IsPreviewRequest(HttpRequestMessage request, string id) =>
        request.RequestUri!.AbsolutePath.EndsWith($"/library/songs/{id}/preview", StringComparison.Ordinal);

    /// <summary>A handler answering the list and every image/preview with fixed bytes; 404 otherwise.</summary>
    public static Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> RespondWith(
        string listJson, string? etag = null, byte[]? imageBytes = null, byte[]? previewBytes = null) =>
        (request, _, _) =>
        {
            if (IsListRequest(request))
                return Task.FromResult(JsonResponse(listJson, etag));
            if (request.RequestUri!.AbsolutePath.EndsWith("/image", StringComparison.Ordinal))
                return Task.FromResult(BytesResponse(imageBytes ?? PngBytes, "image/png"));
            if (request.RequestUri!.AbsolutePath.EndsWith("/preview", StringComparison.Ordinal))
                return Task.FromResult(BytesResponse(previewBytes ?? new byte[] { 1, 2, 3 }, "audio/ogg"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        };

    public static OnlineLibrary CreateLibrary(
        FakeHttpHandler handler,
        string folder,
        Func<string?>? address = null)
    {
        var client = new OnlineLibraryClient(new HttpClient(handler));
        return new OnlineLibrary(client, address ?? (() => BaseAddress), folder);
    }

    public static async Task<(OnlineLibrary Library, FakeHttpHandler Handler, string Folder)> AdoptAsync(
        string root,
        string listJson,
        string? etag = null,
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>>? respond = null)
    {
        var folder = System.IO.Path.Combine(root, Guid.NewGuid().ToString("N"), "LibraryPreviews");
        var handler = new FakeHttpHandler
        {
            Respond = respond ?? RespondWith(listJson, etag)
        };
        var library = CreateLibrary(handler, folder);
        await library.RequestListAsync().ConfigureAwait(false);
        return (library, handler, folder);
    }

    /// <summary>The Latest songs rows for the library's current list, with no local matches.</summary>
    public static List<SongListNode> OnlineRows(OnlineLibrary library)
    {
        var matching = LatestSongsBuilder.Match(library.Current!, Array.Empty<SongListNode>());
        return LatestSongsBuilder.BuildRows(matching);
    }
}
