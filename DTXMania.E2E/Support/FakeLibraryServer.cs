using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DTXMania.E2E.Support;

/// <summary>The answer the fake library server gives to a list request.</summary>
public enum FakeLibraryAnswer
{
    ValidList,
    NotModified,
    Unauthorized,
    Forbidden,
    LoginRedirect,
    Html,
    Silent
}

public sealed record FakeLibraryChart(string Label, int Level, long Bytes, IReadOnlyList<int> Notes);

public sealed record FakeLibrarySong(
    string Id,
    string Title,
    string Artist,
    string Author,
    string Published,
    double Bpm,
    int Seconds,
    long Bytes,
    bool HasImage,
    bool HasPreview,
    IReadOnlyList<FakeLibraryChart> Charts)
{
    /// <summary>A generated mixed-looking list used when no songs are passed in.</summary>
    public static IReadOnlyList<FakeLibrarySong> CreateDefaultList() => new[]
    {
        new FakeLibrarySong(
            "approvedtx-4821",
            "Comet Parade",
            "Approved Artist",
            "approvedtx",
            "2026-12-16",
            134,
            242,
            11_743_232,
            true,
            true,
            new[] { new FakeLibraryChart("MASTER", 780, 48_213, new[] { 12, 8, 4, 24, 10, 16, 6, 8, 5, 7 }) }),
        new FakeLibrarySong(
            "approvedtx-4820",
            "Red Line Runner",
            "Second Artist",
            "approvedtx",
            "2026-12-15",
            156,
            198,
            9_812_000,
            true,
            true,
            new[] { new FakeLibraryChart("EXTREME", 640, 41_002, new[] { 4, 2, 6, 18, 12, 20, 8, 4, 9, 3 }) }),
        new FakeLibrarySong(
            "approvedtx-4819",
            "Glass Harbor",
            "Third Artist",
            "approvedtx",
            "2026-12-14",
            118,
            274,
            13_204_800,
            true,
            true,
            new[] { new FakeLibraryChart("ADVANCED", 410, 29_551, new[] { 6, 4, 3, 14, 8, 12, 5, 2, 3, 4 }) })
    };
}

public sealed class FakeLibraryRequest
{
    private int _status;

    internal FakeLibraryRequest(string method, string path, IReadOnlyDictionary<string, string> headers)
    {
        Method = method;
        Path = path;
        Headers = headers;
    }

    public string Method { get; }

    public string Path { get; }

    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>The response status, or 0 while the request is held or never answered.</summary>
    public int Status
    {
        get => Volatile.Read(ref _status);
        internal set => Volatile.Write(ref _status, value);
    }

    public override string ToString() =>
        $"{Method} {Path} -> {(Status == 0 ? "held" : Status.ToString(CultureInfo.InvariantCulture))}";
}

/// <summary>
/// Local fake of the online library server (DTXCX-85): serves a generated list and
/// generated picture and sound bytes, switches its list answer while the game runs
/// (valid list, 304, 401, 403, login redirect, HTML, or a held silent request), and
/// records every request for assertions. A plain loopback TCP listener keeps the port
/// bound from construction, avoids URL ACLs, and lets a request be held or dropped cleanly.
/// </summary>
public sealed class FakeLibraryServer : IDisposable
{
    private const int MaxRequestHeaderBytes = 64 * 1024;
    private const string LoginPath = "/login";
    private const string ListPath = "/library/songs";
    private static readonly byte[] HtmlBody =
        Encoding.UTF8.GetBytes("<!doctype html><html><body><h1>Sign in</h1></body></html>");

    private readonly IReadOnlyList<FakeLibrarySong> _songs;
    private readonly Dictionary<string, byte[]> _images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _previews = new(StringComparer.Ordinal);
    private readonly byte[] _listJson;
    private readonly string _etag;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _disposeSource = new();
    private readonly object _gate = new();
    private readonly List<FakeLibraryRequest> _requests = new();
    private readonly ConcurrentDictionary<TcpClient, byte> _clients = new();
    private readonly object _handlersGate = new();
    private readonly HashSet<Task> _handlers = new();
    private readonly Task _acceptLoop;
    private FakeLibraryAnswer _answer = FakeLibraryAnswer.ValidList;
    private TaskCompletionSource _answerChanged = NewAnswerSignal();
    private int _disposed;

    public FakeLibraryServer(IReadOnlyList<FakeLibrarySong>? songs = null)
    {
        _songs = songs ?? FakeLibrarySong.CreateDefaultList();
        _listJson = BuildListJson(_songs);
        _etag = BuildETag(_listJson);
        for (var index = 0; index < _songs.Count; index++)
        {
            var song = _songs[index];
            if (song.HasImage)
                _images[song.Id] = TestPngWriter.CreatePng(
                    64, 64, (byte)(40 + index * 35), (byte)(120 + index * 20), 210);
            if (song.HasPreview)
                _previews[song.Id] = CreateWave(330 + index * 110);
        }

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = AcceptLoopAsync(_disposeSource.Token);
    }

    public int Port { get; }

    public string BaseUrl => $"http://127.0.0.1:{Port}";

    public string ETag => _etag;

    public IReadOnlyList<FakeLibrarySong> Songs => _songs;

    /// <summary>The current list answer; switching away from Silent releases held requests.</summary>
    public FakeLibraryAnswer Answer
    {
        get
        {
            lock (_gate)
                return _answer;
        }
        set
        {
            lock (_gate)
            {
                if (_answer == value)
                    return;
                _answer = value;
                var previous = _answerChanged;
                _answerChanged = NewAnswerSignal();
                previous.TrySetResult();
            }
        }
    }

    public IReadOnlyList<FakeLibraryRequest> Requests
    {
        get
        {
            lock (_gate)
                return _requests.ToArray();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _disposeSource.Cancel();
        try
        {
            _listener.Stop();
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        foreach (var client in _clients.Keys)
        {
            try
            {
                client.Close();
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        Task[] handlers;
        lock (_handlersGate)
            handlers = _handlers.ToArray();
        if (handlers.Length > 0)
        {
            try
            {
                Task.WaitAll(handlers, TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
            }
        }

        try
        {
            _acceptLoop.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
        }

        _disposeSource.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (token.IsCancellationRequested)
            {
                break;
            }

            if (token.IsCancellationRequested)
            {
                client.Dispose();
                break;
            }

            _clients[client] = 0;
            var handler = HandleClientAsync(client, token);
            lock (_handlersGate)
                _handlers.Add(handler);
            _ = handler.ContinueWith(
                completed =>
                {
                    lock (_handlersGate)
                        _handlers.Remove(completed);
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = await ReadRequestAsync(stream, token).ConfigureAwait(false);
                if (request is null)
                    return;

                var entry = new FakeLibraryRequest(request.Method, request.Path, request.Headers);
                lock (_gate)
                    _requests.Add(entry);

                FakeLibraryResponse response;
                if (request.Path == ListPath)
                {
                    var answer = await WaitForAnswerAsync(token).ConfigureAwait(false);
                    response = BuildListAnswerResponse(request, answer);
                }
                else
                {
                    response = BuildOtherResponse(request);
                }

                entry.Status = response.Status;
                await WriteResponseAsync(stream, response, token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
        }
        finally
        {
            _clients.TryRemove(client, out _);
        }
    }

    private async Task<FakeLibraryAnswer> WaitForAnswerAsync(CancellationToken token)
    {
        while (true)
        {
            FakeLibraryAnswer answer;
            Task changed;
            lock (_gate)
            {
                answer = _answer;
                changed = _answerChanged.Task;
                if (answer != FakeLibraryAnswer.Silent)
                    return answer;
            }

            await changed.WaitAsync(token).ConfigureAwait(false);
        }
    }

    private FakeLibraryResponse BuildOtherResponse(RawRequest request)
    {
        if (request.Path == LoginPath)
            return FakeLibraryResponse.Html(200, HtmlBody);

        if (TryParseFileRequest(request.Path, out var songId, out var kind))
        {
            if (kind == "image" && _images.TryGetValue(songId, out var image))
                return FakeLibraryResponse.Bytes(200, "image/png", image);
            if (kind == "preview" && _previews.TryGetValue(songId, out var preview))
                return FakeLibraryResponse.Bytes(200, "audio/wav", preview);
            return FakeLibraryResponse.Text(404, "Not Found");
        }

        return FakeLibraryResponse.Text(404, "Not Found");
    }

    private FakeLibraryResponse BuildListAnswerResponse(RawRequest request, FakeLibraryAnswer answer)
    {
        return answer switch
        {
            FakeLibraryAnswer.ValidList => BuildListResponse(request),
            FakeLibraryAnswer.NotModified =>
                FakeLibraryResponse.Empty(304, new[] { ("ETag", _etag) }),
            FakeLibraryAnswer.Unauthorized => FakeLibraryResponse.Text(401, "Unauthorized"),
            FakeLibraryAnswer.Forbidden => FakeLibraryResponse.Text(403, "Forbidden"),
            FakeLibraryAnswer.LoginRedirect =>
                FakeLibraryResponse.Empty(302, new[] { ("Location", LoginPath) }),
            FakeLibraryAnswer.Html => FakeLibraryResponse.Html(200, HtmlBody),
            FakeLibraryAnswer.Silent =>
                throw new InvalidOperationException("Silent requests are held before a response is built."),
            _ => FakeLibraryResponse.Empty(404)
        };
    }

    private FakeLibraryResponse BuildListResponse(RawRequest request)
    {
        if (MatchesETag(request.GetHeader("If-None-Match"), _etag))
            return FakeLibraryResponse.Empty(304, new[] { ("ETag", _etag) });
        return FakeLibraryResponse.Bytes(200, "application/json", _listJson, new[] { ("ETag", _etag) });
    }

    private static bool MatchesETag(string? ifNoneMatch, string etag)
    {
        if (string.IsNullOrWhiteSpace(ifNoneMatch))
            return false;

        foreach (var token in ifNoneMatch.Split(','))
        {
            var candidate = token.Trim();
            if (candidate == "*" || string.Equals(candidate, etag, StringComparison.Ordinal))
                return true;
            if (candidate.StartsWith("W/", StringComparison.Ordinal)
                && string.Equals(candidate[2..], etag, StringComparison.Ordinal))
                return true;
            if (etag.StartsWith("W/", StringComparison.Ordinal)
                && string.Equals(candidate, etag[2..], StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static bool TryParseFileRequest(string path, out string songId, out string kind)
    {
        const string prefix = "/library/songs/";
        songId = string.Empty;
        kind = string.Empty;
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        var rest = path[prefix.Length..];
        var slash = rest.IndexOf('/');
        if (slash <= 0)
            return false;

        songId = Uri.UnescapeDataString(rest[..slash]);
        kind = rest[(slash + 1)..];
        return kind is "image" or "preview";
    }

    private static async Task<RawRequest?> ReadRequestAsync(NetworkStream stream, CancellationToken token)
    {
        var buffer = new byte[4096];
        using var collected = new MemoryStream();
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0)
                return null;

            collected.Write(buffer, 0, read);
            if (collected.Length > MaxRequestHeaderBytes)
                return null;

            headerEnd = FindHeaderEnd(collected.GetBuffer(), (int)collected.Length);
        }

        var headerText = Encoding.ASCII.GetString(collected.GetBuffer(), 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0)
            return null;

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
            return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < lines.Length; index++)
        {
            var line = lines[index];
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (headers.TryGetValue(name, out var existing))
                headers[name] = existing + ", " + value;
            else
                headers[name] = value;
        }

        return new RawRequest(requestLine[0], ResolvePath(requestLine[1]), headers);
    }

    private static string ResolvePath(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var absolute)
            && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
        {
            target = absolute.AbsolutePath;
        }

        var query = target.IndexOf('?');
        return query >= 0 ? target[..query] : target;
    }

    private static int FindHeaderEnd(byte[] buffer, int length)
    {
        for (var index = 0; index <= length - 4; index++)
        {
            if (buffer[index] == '\r' && buffer[index + 1] == '\n'
                && buffer[index + 2] == '\r' && buffer[index + 3] == '\n')
            {
                return index;
            }
        }

        return -1;
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream, FakeLibraryResponse response, CancellationToken token)
    {
        var builder = new StringBuilder();
        builder.Append("HTTP/1.1 ")
            .Append(response.Status.ToString(CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(response.Reason)
            .Append("\r\n");
        builder.Append("Connection: close\r\n");
        builder.Append("Content-Length: ")
            .Append(response.Body.Length.ToString(CultureInfo.InvariantCulture))
            .Append("\r\n");
        if (response.ContentType is not null)
            builder.Append("Content-Type: ").Append(response.ContentType).Append("\r\n");
        foreach (var (name, value) in response.Headers)
            builder.Append(name).Append(": ").Append(value).Append("\r\n");
        builder.Append("\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(builder.ToString()), token).ConfigureAwait(false);
        if (response.Body.Length > 0)
            await stream.WriteAsync(response.Body, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static byte[] BuildListJson(IReadOnlyList<FakeLibrarySong> songs)
    {
        var payload = new
        {
            songs = songs.Select(song => new
            {
                id = song.Id,
                title = song.Title,
                artist = song.Artist,
                author = song.Author,
                published = song.Published,
                bpm = song.Bpm,
                seconds = song.Seconds,
                bytes = song.Bytes,
                image = song.HasImage,
                preview = song.HasPreview,
                charts = song.Charts.Select(chart => new
                {
                    label = chart.Label,
                    level = chart.Level,
                    bytes = chart.Bytes,
                    notes = chart.Notes
                }).ToArray()
            }).ToArray()
        };
        return JsonSerializer.SerializeToUtf8Bytes(payload);
    }

    private static string BuildETag(byte[] json)
    {
        var hash = SHA256.HashData(json);
        return "\"" + Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant() + "\"";
    }

    private static byte[] CreateWave(int frequencyHz)
    {
        const int sampleRate = 44_100;
        const short channelCount = 1;
        const short bitsPerSample = 16;
        const double durationSeconds = 0.5;
        var sampleCount = (int)(sampleRate * durationSeconds);
        var bytesPerSample = bitsPerSample / 8;
        var dataLength = sampleCount * channelCount * bytesPerSample;
        using var stream = new MemoryStream(44 + dataLength);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channelCount);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channelCount * bytesPerSample);
        writer.Write((short)(channelCount * bytesPerSample));
        writer.Write(bitsPerSample);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
        for (var sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
        {
            var phase = 2.0 * Math.PI * frequencyHz * sampleIndex / sampleRate;
            var sample = (short)Math.Round(Math.Sin(phase) * short.MaxValue * 0.2);
            writer.Write(sample);
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static TaskCompletionSource NewAnswerSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed record RawRequest(
        string Method, string Path, IReadOnlyDictionary<string, string> Headers)
    {
        public string? GetHeader(string name) => Headers.TryGetValue(name, out var value) ? value : null;
    }

    private sealed record FakeLibraryResponse(
        int Status,
        string Reason,
        string? ContentType,
        byte[] Body,
        IReadOnlyList<(string Name, string Value)> Headers)
    {
        public static FakeLibraryResponse Empty(
            int status, IReadOnlyList<(string Name, string Value)>? headers = null) =>
            new(status, ReasonFor(status), null, Array.Empty<byte>(), headers ?? Array.Empty<(string, string)>());

        public static FakeLibraryResponse Text(int status, string text) =>
            new(status, ReasonFor(status), "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text),
                Array.Empty<(string, string)>());

        public static FakeLibraryResponse Html(int status, byte[] body) =>
            new(status, ReasonFor(status), "text/html; charset=utf-8", body, Array.Empty<(string, string)>());

        public static FakeLibraryResponse Bytes(
            int status,
            string contentType,
            byte[] body,
            IReadOnlyList<(string Name, string Value)>? headers = null) =>
            new(status, ReasonFor(status), contentType, body, headers ?? Array.Empty<(string, string)>());

        private static string ReasonFor(int status) => status switch
        {
            200 => "OK",
            302 => "Found",
            304 => "Not Modified",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            _ => "OK"
        };
    }
}
