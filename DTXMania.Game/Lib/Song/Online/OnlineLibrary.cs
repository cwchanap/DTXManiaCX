using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Song.Online;

/// <summary>
/// Game-owned connection to the online song library (DTXCX-85, spec sections 1-3 and 6):
/// holds the current list or nothing, asks for the list, and fetches preview files into
/// its cache folder.
/// </summary>
public sealed class OnlineLibrary : IDisposable
{
    internal const int MaxConcurrentFetches = 4;

    private readonly OnlineLibraryClient _client;
    private readonly Func<string?> _getConfiguredAddress;
    private readonly string _previewFolder;
    private readonly ILogger _logger;
    private readonly Action? _onSkippedBeforeCleanup;
    private readonly SemaphoreSlim _fetchSlots = new(MaxConcurrentFetches, MaxConcurrentFetches);
    private readonly CancellationTokenSource _disposeSource = new();
    private readonly object _gate = new();
    private readonly Dictionary<FetchKey, string> _fetchedPaths = new();
    private readonly Dictionary<FetchKey, FetchOperation> _inFlight = new();
    private readonly ConditionalWeakTable<OnlineSong, SongListOrigin> _songListNumbers = new();
    private readonly Task _startupCleanup;

    private OnlineSongList? _lastList;
    private string? _etag;
    private int _listNumber;
    private Task? _listRequest;
    private volatile OnlineSongList? _current;
    private bool _disposed;

    // onSkippedBeforeCleanup is a test seam: it pauses a skipped operation after it has
    // left _inFlight and before its cleanup runs.
    internal OnlineLibrary(
        OnlineLibraryClient client,
        Func<string?> getConfiguredAddress,
        string? previewFolder = null,
        ILogger? logger = null,
        Action? onSkippedBeforeCleanup = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _getConfiguredAddress = getConfiguredAddress ?? throw new ArgumentNullException(nameof(getConfiguredAddress));
        _previewFolder = previewFolder ?? AppPaths.GetLibraryPreviewsPath();
        _logger = logger ?? NullLogger.Instance;
        _onSkippedBeforeCleanup = onSkippedBeforeCleanup;
        _startupCleanup = Task.Run(ClearPreviewFolder);
    }

    /// <summary>The list, or null when the tab must not show. Read from the update thread.</summary>
    public OnlineSongList? Current => _current;

    internal int ListNumber
    {
        get
        {
            lock (_gate)
            {
                return _listNumber;
            }
        }
    }

    internal Task StartupCleanup => _startupCleanup;

    /// <summary>
    /// Asks for the list in the background. A request that is still running is shared, not
    /// repeated; while it runs the last answer stays. An empty address sends nothing.
    /// </summary>
    public Task RequestListAsync()
    {
        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;
            if (_listRequest != null)
                return _listRequest;

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _listRequest = completion.Task;
            _ = Task.Run(() => RunListRequestAsync(completion));
            return completion.Task;
        }
    }

    /// <summary>
    /// Fetches one preview file for the current list. The same file is fetched once per
    /// list for any number of callers. A request no longer wanted when its turn comes is
    /// skipped without a request; a fetch that already runs finishes and keeps its file
    /// even when its caller cancelled or stopped wanting it. Returns the file path, or null
    /// when the list says the file does not exist, the fetch failed or the caller gave up.
    /// </summary>
    public async Task<string?> FetchFileAsync(
        OnlineSong song,
        OnlineFileKind kind,
        Func<bool> isStillWanted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(isStillWanted);

        if (kind == OnlineFileKind.Image && !song.HasImage)
            return null;
        if (kind == OnlineFileKind.Preview && !song.HasPreview)
            return null;
        if (kind != OnlineFileKind.Image && kind != OnlineFileKind.Preview)
            return null;

        var address = OnlineLibraryClient.ResolveAddress(_getConfiguredAddress());
        if (address == null)
            return null;

        FetchKey key;
        lock (_gate)
        {
            if (_disposed || _current == null)
                return null;
            // An old list's song keeps the number of the list it came from, even after a
            // newer list became Current: two lists sharing a song id never share files.
            // The weak table lets songs of replaced lists be collected once callers drop them.
            var listNumber = _songListNumbers.TryGetValue(song, out var origin) ? origin.Number : _listNumber;
            key = new FetchKey(listNumber, song.Id, kind);
        }

        if (cancellationToken.IsCancellationRequested || !isStillWanted())
            return null;

        FetchOperation? operation = null;
        while (operation == null)
        {
            string? cached;
            string? joinedPath = null;
            lock (_gate)
            {
                if (_disposed)
                    return null;
                if (_fetchedPaths.TryGetValue(key, out cached))
                {
                    joinedPath = cached;
                }
                else if (_inFlight.TryGetValue(key, out var existing))
                {
                    existing.Waiters.Add(new FetchWaiter(isStillWanted, cancellationToken));
                    existing.WaiterVersion++;
                    operation = existing;
                }
                else
                {
                    var created = new FetchOperation(key, address);
                    created.Waiters.Add(new FetchWaiter(isStillWanted, cancellationToken));
                    created.WaiterVersion++;
                    _inFlight[key] = created;
                    operation = created;
                    _ = Task.Run(() => RunFetchOperationAsync(created));
                }
            }

            if (joinedPath != null)
            {
                if (File.Exists(joinedPath))
                {
                    if (cancellationToken.IsCancellationRequested || !isStillWanted())
                        return null;
                    return joinedPath;
                }

                lock (_gate)
                {
                    if (_fetchedPaths.TryGetValue(key, out var currentPath) && currentPath == joinedPath)
                        _fetchedPaths.Remove(key);
                }
            }
        }

        try
        {
            var path = await operation.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(path))
                return null;
            if (cancellationToken.IsCancellationRequested || !isStillWanted())
                return null;
            return path;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private async Task RunListRequestAsync(TaskCompletionSource completion)
    {
        try
        {
            var address = OnlineLibraryClient.ResolveAddress(_getConfiguredAddress());
            if (address == null)
            {
                SetCurrent(null);
                return;
            }

            string? etag;
            lock (_gate)
            {
                etag = _etag;
            }

            var result = await _client.GetListAsync(address, etag, _disposeSource.Token).ConfigureAwait(false);
            if (!_disposeSource.IsCancellationRequested)
                ApplyListResult(result);
        }
        catch (Exception)
        {
            if (!_disposeSource.IsCancellationRequested)
            {
                SetCurrent(null);
                _logger.LogInformation("The song library list request failed");
            }
        }
        finally
        {
            lock (_gate)
            {
                _listRequest = null;
            }
            completion.TrySetResult();
        }
    }

    private void ApplyListResult(OnlineListResult result)
    {
        var refused = false;
        var reason = result.FailureReason ?? "failed";
        lock (_gate)
        {
            if (_disposed)
                return;

            switch (result.Kind)
            {
                case OnlineListResultKind.List when result.List != null:
                    if (_lastList != null
                        && !string.IsNullOrEmpty(result.ETag)
                        && string.Equals(result.ETag, _etag, StringComparison.Ordinal))
                    {
                        // An unchanged list keeps the same object and its files.
                        _current = _lastList;
                    }
                    else
                    {
                        _lastList = result.List;
                        _etag = result.ETag;
                        _listNumber++;
                        _current = result.List;
                        foreach (var song in result.List.Songs)
                        {
                            _songListNumbers.Remove(song);
                            _songListNumbers.Add(song, new SongListOrigin(_listNumber));
                        }
                    }
                    break;
                case OnlineListResultKind.NotModified:
                    if (_lastList != null)
                    {
                        _current = _lastList;
                        if (result.ETag != null)
                            _etag = result.ETag;
                    }
                    else
                    {
                        _current = null;
                        refused = true;
                        reason = "not modified without an earlier list";
                    }
                    break;
                default:
                    _current = null;
                    refused = true;
                    break;
            }
        }

        if (refused)
            _logger.LogInformation("The song library list request was refused: {Reason}", reason);
    }

    private async Task RunFetchOperationAsync(FetchOperation operation)
    {
        var slotAcquired = false;
        var tempUsed = false;
        string? finalPath = null;
        var tempPath = Path.Combine(_previewFolder, BaseFileName(operation.Key) + ".tmp");
        try
        {
            await _startupCleanup.ConfigureAwait(false);
            await _fetchSlots.WaitAsync(_disposeSource.Token).ConfigureAwait(false);
            slotAcquired = true;

            if (!ShouldFetchWhenTurn(operation))
            {
                _onSkippedBeforeCleanup?.Invoke();
                return;
            }

            var extension = await _client.DownloadFileAsync(
                operation.Address,
                operation.Key.Kind,
                operation.Key.SongId,
                () =>
                {
                    Directory.CreateDirectory(_previewFolder);
                    var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                    tempUsed = true;
                    return stream;
                },
                _disposeSource.Token).ConfigureAwait(false);

            if (extension == null)
                return;

            var destination = Path.Combine(_previewFolder, BaseFileName(operation.Key) + extension);
            File.Move(tempPath, destination, overwrite: true);
            finalPath = destination;
        }
        catch (Exception)
        {
            finalPath = null;
        }
        finally
        {
            if (slotAcquired)
                _fetchSlots.Release();
            // A skipped operation never opened a temporary file: never touch the path a
            // replacement operation for the same key may already be writing.
            if (finalPath == null && tempUsed)
                TryDeleteFile(tempPath);
            CompleteOperation(operation, finalPath);
        }
    }

    private bool ShouldFetchWhenTurn(FetchOperation operation)
    {
        while (true)
        {
            FetchWaiter[] waiters;
            int version;
            lock (_gate)
            {
                if (_disposed)
                    return false;
                version = operation.WaiterVersion;
                waiters = operation.Waiters.ToArray();
            }

            var wanted = false;
            foreach (var waiter in waiters)
            {
                if (!waiter.CancellationToken.IsCancellationRequested && waiter.IsStillWanted())
                {
                    wanted = true;
                    break;
                }
            }

            lock (_gate)
            {
                if (wanted)
                    return true;
                if (operation.WaiterVersion == version)
                {
                    RemoveInFlight(operation);
                    return false;
                }
            }
        }
    }

    private void CompleteOperation(FetchOperation operation, string? path)
    {
        lock (_gate)
        {
            if (path != null)
                _fetchedPaths[operation.Key] = path;
            RemoveInFlight(operation);
            operation.Completion.TrySetResult(path);
        }
    }

    private void RemoveInFlight(FetchOperation operation)
    {
        if (_inFlight.TryGetValue(operation.Key, out var current) && ReferenceEquals(current, operation))
            _inFlight.Remove(operation.Key);
    }

    private void SetCurrent(OnlineSongList? list)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _current = list;
        }
    }

    private void ClearPreviewFolder()
    {
        try
        {
            if (!Directory.Exists(_previewFolder))
            {
                Directory.CreateDirectory(_previewFolder);
                return;
            }

            foreach (var path in Directory.EnumerateFileSystemEntries(_previewFolder))
            {
                try
                {
                    if (Directory.Exists(path))
                        Directory.Delete(path, recursive: true);
                    else
                        File.Delete(path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(exception, "Could not remove an old library preview file");
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Could not empty the library preview folder");
        }
    }

    private static string BaseFileName(FetchKey key) =>
        $"{key.Number}-{key.SongId}-{(key.Kind == OnlineFileKind.Image ? "image" : "preview")}";

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is removed by the next start's cleanup.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        _disposeSource.Cancel();
        _client.Dispose();
    }

    private readonly record struct FetchKey(int Number, string SongId, OnlineFileKind Kind);

    private sealed class SongListOrigin
    {
        internal SongListOrigin(int number)
        {
            Number = number;
        }

        internal int Number { get; }
    }

    private sealed record FetchWaiter(Func<bool> IsStillWanted, CancellationToken CancellationToken);

    private sealed class FetchOperation
    {
        internal FetchOperation(FetchKey key, string address)
        {
            Key = key;
            Address = address;
        }

        internal FetchKey Key { get; }
        internal string Address { get; }
        internal List<FetchWaiter> Waiters { get; } = new();
        internal int WaiterVersion { get; set; }
        internal TaskCompletionSource<string?> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
