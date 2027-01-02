using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace DTXMania.Game.Lib.Song.Online;

/// <summary>The kind of preview file fetched for an online song.</summary>
public enum OnlineFileKind
{
    Image,
    Preview
}

internal enum OnlineListResultKind
{
    List,
    NotModified,
    Failed
}

internal sealed record OnlineListResult(
    OnlineListResultKind Kind,
    OnlineSongList? List,
    string? ETag,
    string? FailureReason)
{
    internal static OnlineListResult FromList(OnlineSongList list, string? etag) =>
        new(OnlineListResultKind.List, list, etag, null);

    internal static OnlineListResult NotModified(string? etag) =>
        new(OnlineListResultKind.NotModified, null, etag, null);

    internal static OnlineListResult Failed(string reason) =>
        new(OnlineListResultKind.Failed, null, null, reason);
}

/// <summary>
/// The HTTP contract with the online library (DTXCX-85): list, picture and preview sound.
/// Owns the <see cref="HttpClient"/>, addresses, headers and status codes; redirects are
/// never followed because a redirect is the login page.
/// </summary>
public sealed class OnlineLibraryClient : IDisposable
{
    public const string DefaultAddress = "https://api.dtx.hapadona.com";
    public const string DefaultAddressToken = "Default";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _timeout;

    internal OnlineLibraryClient(TimeSpan? timeout = null)
        : this(CreateHttpClient(), timeout)
    {
    }

    internal OnlineLibraryClient(HttpClient httpClient, TimeSpan? timeout = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _timeout = timeout ?? DefaultTimeout;
    }

    private static HttpClient CreateHttpClient() =>
        new(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

    /// <summary>
    /// Resolves the stored <c>LibraryUrl</c> value: the <c>Default</c> token stands for the
    /// built-in address, empty turns the feature off, and anything other than an absolute
    /// HTTP or HTTPS address counts as off.
    /// </summary>
    public static string? ResolveAddress(string? configuredValue)
    {
        if (string.IsNullOrWhiteSpace(configuredValue))
            return null;

        var value = configuredValue.Trim();
        if (string.Equals(value, DefaultAddressToken, StringComparison.OrdinalIgnoreCase))
            value = DefaultAddress;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        return value.TrimEnd('/');
    }

    internal async Task<OnlineListResult> GetListAsync(
        string address,
        string? etag,
        CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeoutSource(cancellationToken);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ListAddress(address));
            if (!string.IsNullOrEmpty(etag))
                request.Headers.TryAddWithoutValidation("If-None-Match", etag);

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .WaitAsync(timeout.Token)
                .ConfigureAwait(false);

            var responseEtag = ReadETag(response);
            if (response.StatusCode == HttpStatusCode.NotModified)
                return OnlineListResult.NotModified(responseEtag);
            if (response.StatusCode != HttpStatusCode.OK)
                return OnlineListResult.Failed($"status {(int)response.StatusCode}");

            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return OnlineSongList.TryParse(body, out var list)
                ? OnlineListResult.FromList(list!, responseEtag)
                : OnlineListResult.Failed("invalid response");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OnlineListResult.Failed("timeout");
        }
        catch (OperationCanceledException)
        {
            return OnlineListResult.Failed("canceled");
        }
        catch (Exception)
        {
            return OnlineListResult.Failed("no connection");
        }
    }

    /// <summary>
    /// Downloads one file into the stream opened by <paramref name="openDestination"/> and
    /// returns the ending chosen from the response content type, or null when the response
    /// failed or its type is not one the game can decode. The file is opened only after a
    /// 200 with a supported type.
    /// </summary>
    internal async Task<string?> DownloadFileAsync(
        string address,
        OnlineFileKind kind,
        string songId,
        Func<string, Stream> openDestination,
        CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeoutSource(cancellationToken);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, FileAddress(address, kind, songId));
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .WaitAsync(timeout.Token)
                .ConfigureAwait(false);

            if (response.StatusCode != HttpStatusCode.OK)
                return null;
            if (!TryGetExtension(kind, response.Content.Headers.ContentType?.MediaType, out var extension))
                return null;

            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using var destination = openDestination(extension);
            await source.CopyToAsync(destination, timeout.Token).ConfigureAwait(false);
            await destination.FlushAsync(timeout.Token).ConfigureAwait(false);
            return extension;
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static bool TryGetExtension(OnlineFileKind kind, string? contentType, out string extension)
    {
        extension = string.Empty;
        if (string.IsNullOrWhiteSpace(contentType))
            return false;

        var mediaType = contentType.Trim().ToLowerInvariant();
        var parameters = mediaType.IndexOf(';');
        if (parameters >= 0)
            mediaType = mediaType[..parameters].Trim();

        var mapped = kind switch
        {
            OnlineFileKind.Image => mediaType switch
            {
                "image/png" => ".png",
                "image/jpeg" or "image/jpg" or "image/pjpeg" => ".jpg",
                "image/bmp" or "image/x-ms-bmp" => ".bmp",
                _ => null
            },
            OnlineFileKind.Preview => mediaType switch
            {
                "audio/wav" or "audio/x-wav" or "audio/wave" or "audio/vnd.wave" => ".wav",
                "audio/ogg" or "application/ogg" or "audio/vorbis" or "audio/x-ogg" => ".ogg",
                "audio/mpeg" or "audio/mp3" or "audio/x-mp3" => ".mp3",
                "audio/xa" or "audio/x-xa" or "audio/x-psx-xa" or "audio/vnd.xa" => ".xa",
                _ => null
            },
            _ => null
        };

        if (mapped == null)
            return false;
        extension = mapped;
        return true;
    }

    private CancellationTokenSource CreateTimeoutSource(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_timeout != Timeout.InfiniteTimeSpan)
            source.CancelAfter(_timeout);
        return source;
    }

    private static string? ReadETag(HttpResponseMessage response)
    {
        var tag = response.Headers.ETag?.ToString();
        if (string.IsNullOrWhiteSpace(tag)
            && response.Headers.TryGetValues("ETag", out var values))
        {
            tag = values.FirstOrDefault();
        }
        return string.IsNullOrWhiteSpace(tag) ? null : tag;
    }

    private static string ListAddress(string address) =>
        address.TrimEnd('/') + "/library/songs";

    private static string FileAddress(string address, OnlineFileKind kind, string songId) =>
        $"{address.TrimEnd('/')}/library/songs/{Uri.EscapeDataString(songId)}/{(kind == OnlineFileKind.Image ? "image" : "preview")}";

    public void Dispose() => _httpClient.Dispose();
}
