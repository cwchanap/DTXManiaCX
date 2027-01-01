using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Records every request and lets a test decide each answer. Request snapshots stay
/// readable after <see cref="HttpClient"/> disposes the original message.
/// </summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly object _gate = new();
    private readonly List<RecordedRequest> _requests = new();
    private int _requestCount;

    public Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
        (_, _, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));

    public int RequestCount
    {
        get
        {
            lock (_gate)
            {
                return _requests.Count;
            }
        }
    }

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return _requests.ToArray();
            }
        }
    }

    public IReadOnlyList<RecordedRequest> RequestsTo(string pathEnd)
    {
        lock (_gate)
        {
            return _requests
                .Where(request => request.Url.EndsWith(pathEnd, StringComparison.Ordinal))
                .ToArray();
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        int index;
        lock (_gate)
        {
            index = _requestCount++;
            var ifNoneMatch = request.Headers.TryGetValues("If-None-Match", out var values)
                ? values.FirstOrDefault()
                : null;
            _requests.Add(new RecordedRequest(
                request.Method.Method,
                request.RequestUri?.ToString() ?? string.Empty,
                ifNoneMatch));
        }

        return Respond(request, index, cancellationToken);
    }

    internal sealed record RecordedRequest(string Method, string Url, string? IfNoneMatch);
}
