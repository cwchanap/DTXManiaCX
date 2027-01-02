using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DTXMania.E2E.Support;

/// <summary>The answer the fake library server gives to a list request; null means hold.</summary>
public readonly record struct FakeLibraryAnswer(int? Status)
{
    public static FakeLibraryAnswer ValidList => new(200);
    public static FakeLibraryAnswer Unauthorized => new(401);
    public static FakeLibraryAnswer Hold => new(null);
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
    bool Image,
    bool Preview,
    IReadOnlyList<FakeLibraryChart> Charts);

public sealed record FakeLibraryRequest(string Method, string Path, int Status);

/// <summary>
/// Local Kestrel fake of the online library server (DTXCX-85) for the black-box smoke:
/// generated list, picture and sound bytes, a switchable list answer and a request log.
/// </summary>
public sealed class FakeLibraryServer : IDisposable
{
    private readonly WebApplication _app;
    private readonly object _gate = new();
    private readonly List<FakeLibraryRequest> _requests = new();
    private readonly byte[] _listJson;
    private readonly Dictionary<string, byte[]> _images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _previews = new(StringComparer.Ordinal);
    private TaskCompletionSource _answerChanged = NewAnswerSignal();
    private FakeLibraryAnswer _answer = FakeLibraryAnswer.ValidList;

    public FakeLibraryServer(IReadOnlyList<FakeLibrarySong> songs)
    {
        _listJson = JsonSerializer.SerializeToUtf8Bytes(
            new { songs },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        foreach (var (index, song) in songs.Select((song, index) => (index, song)))
        {
            if (song.Image)
                _images[song.Id] = TestPngWriter.CreatePng(96, 96, (byte)(60 + index * 70), 40, 160);
            if (song.Preview)
                _previews[song.Id] = TestWaveWriter.CreateTone(220 + index * 80, 0.25, 0.2);
        }

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapGet("/library/songs", HandleListAsync);
        _app.MapGet("/library/songs/{id}/image", (string id) => HandleMedia(id, image: true));
        _app.MapGet("/library/songs/{id}/preview", (string id) => HandleMedia(id, image: false));
        _app.StartAsync().GetAwaiter().GetResult();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        Port = new Uri(addresses!.Addresses.Single()).Port;
    }

    public int Port { get; }

    public string BaseUrl => $"http://127.0.0.1:{Port}";

    public IReadOnlyList<FakeLibraryRequest> Requests
    {
        get
        {
            lock (_gate)
                return _requests.ToArray();
        }
    }

    public FakeLibraryAnswer Answer
    {
        get
        {
            lock (_gate)
                return _answer;
        }
        set
        {
            TaskCompletionSource changed;
            lock (_gate)
            {
                _answer = value;
                changed = _answerChanged;
                _answerChanged = NewAnswerSignal();
            }
            changed.TrySetResult();
        }
    }

    private async Task<IResult> HandleListAsync()
    {
        var status = await WaitForStatusAsync().ConfigureAwait(false);
        Log("GET", "/library/songs", status);
        return status == 200
            ? Results.Bytes(_listJson, "application/json")
            : Results.StatusCode(status);
    }

    private IResult HandleMedia(string id, bool image)
    {
        var files = image ? _images : _previews;
        var found = files.TryGetValue(id, out var bytes);
        var path = $"/library/songs/{id}/{(image ? "image" : "preview")}";
        Log("GET", path, found ? 200 : 404);
        return found
            ? Results.Bytes(bytes!, image ? "image/png" : "audio/wav")
            : Results.NotFound();
    }

    private async Task<int> WaitForStatusAsync()
    {
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (_answer.Status is { } status)
                    return status;
                changed = _answerChanged.Task;
            }
            await changed.ConfigureAwait(false);
        }
    }

    private void Log(string method, string path, int status)
    {
        lock (_gate)
            _requests.Add(new FakeLibraryRequest(method, path, status));
    }

    private static TaskCompletionSource NewAnswerSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose()
    {
        // Unblock a held list answer before StopAsync waits for it.
        Answer = FakeLibraryAnswer.Unauthorized;
        _app.StopAsync().GetAwaiter().GetResult();
        _app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
