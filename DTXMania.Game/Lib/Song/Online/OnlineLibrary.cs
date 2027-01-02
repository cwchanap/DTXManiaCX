using System;
using System.Collections.Generic;
using System.IO;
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
    /// <summary>
    /// Launch-only kill switch for the online song library. Truthy values are
    /// <c>1</c>, <c>true</c> and <c>yes</c>; every other value keeps the configured address.
    /// </summary>
    public const string DisableEnvironmentVariable = "DTXMANIA_DISABLE_ONLINE_LIBRARY";

    internal const int MaxConcurrentFetches = 4;
    private const int MaxConcurrentImageFetches = 3;

    private readonly OnlineLibraryClient _client;
    private readonly Func<string?> _getConfiguredAddress;
    private readonly string _previewFolder;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _fetchSlots = new(MaxConcurrentFetches, MaxConcurrentFetches);
    private readonly SemaphoreSlim _imageFetchSlots = new(MaxConcurrentImageFetches, MaxConcurrentImageFetches);
    private readonly bool _disabledByEnvironment = IsDisabledByEnvironment();
    private readonly CancellationTokenSource _disposeSource = new();
    private readonly object _gate = new();
    private readonly Dictionary<(OnlineSong Song, OnlineFileKind Kind), Task<string?>> _fetches = new();
    private readonly Task _startupCleanup;

    private OnlineSongList? _lastList;
    private string? _etag;
    private int _fileNumber;
    private Task? _listRequest;
    private volatile OnlineSongList? _current;
    private bool _disposed;

    internal OnlineLibrary(
        OnlineLibraryClient client,
        Func<string?> getConfiguredAddress,
        string? previewFolder = null,
        ILogger? logger = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _getConfiguredAddress = getConfiguredAddress ?? throw new ArgumentNullException(nameof(getConfiguredAddress));
        _previewFolder = previewFolder ?? AppPaths.GetLibraryPreviewsPath();
        _logger = logger ?? NullLogger.Instance;
        _startupCleanup = Task.Run(ClearPreviewFolder);
    }

    /// <summary>The list, or null when the tab must not show. Read from the update thread.</summary>
    public OnlineSongList? Current => _current;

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
            // The request clears the field under the same lock, so only after this.
            return _listRequest ??= Task.Run(RunListRequestAsync);
        }
    }

    /// <summary>
    /// Fetches one preview file. The same file is fetched once per list for any number
    /// of callers. At most four downloads run, no more than three of them pictures; a
    /// caller whose turn comes after it stopped wanting the file leaves without a
    /// request. A download that already runs uses the library token, so it finishes and
    /// keeps its file after the caller leaves.
    /// </summary>
    public async Task<string?> FetchFileAsync(
        OnlineSong song,
        OnlineFileKind kind,
        Func<bool> isStillWanted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(isStillWanted);

        if (!(kind == OnlineFileKind.Image ? song.HasImage : song.HasPreview))
            return null;

        var address = ResolveConfiguredAddress();
        if (address == null)
            return null;

        lock (_gate)
        {
            if (_disposed || _current == null)
                return null;
        }

        if (cancellationToken.IsCancellationRequested || !isStillWanted())
            return null;

        var key = (song, kind);
        Task<string?>? cached;
        lock (_gate)
        {
            _fetches.TryGetValue(key, out cached);
        }
        if (cached != null)
            return await WaitForFetchAsync(cached, isStillWanted, cancellationToken).ConfigureAwait(false);

        var isImage = kind == OnlineFileKind.Image;
        var imageSlotAcquired = false;
        var fetchSlotAcquired = false;
        var slotsTransferred = false;
        try
        {
            if (isImage)
            {
                await _imageFetchSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
                imageSlotAcquired = true;
            }
            await _fetchSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
            fetchSlotAcquired = true;
            if (cancellationToken.IsCancellationRequested || !isStillWanted())
                return null;

            Task<string?> fetch;
            lock (_gate)
            {
                if (_disposed)
                    return null;
                if (!_fetches.TryGetValue(key, out fetch!))
                {
                    var fileNumber = ++_fileNumber;
                    fetch = Task.Run(() => DownloadFileAsync(key, address, fileNumber));
                    _fetches[key] = fetch;
                    slotsTransferred = true;
                    _ = fetch.ContinueWith(
                        completed =>
                        {
                            if (completed.Result == null)
                                RemoveFetch(key, fetch);
                        },
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }
            }

            return await WaitForFetchAsync(fetch, isStillWanted, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            if (!slotsTransferred)
            {
                if (fetchSlotAcquired)
                    _fetchSlots.Release();
                if (imageSlotAcquired)
                    _imageFetchSlots.Release();
            }
        }
    }

    private string? ResolveConfiguredAddress() =>
        _disabledByEnvironment
            ? null
            : OnlineLibraryClient.ResolveAddress(_getConfiguredAddress());

    private static bool IsDisabledByEnvironment()
    {
        var raw = Environment.GetEnvironmentVariable(DisableEnvironmentVariable);
        return string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> WaitForFetchAsync(
        Task<string?> fetch,
        Func<bool> isStillWanted,
        CancellationToken cancellationToken)
    {
        try
        {
            var path = await fetch.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(path)
                || cancellationToken.IsCancellationRequested
                || !isStillWanted())
            {
                return null;
            }
            return path;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private async Task RunListRequestAsync()
    {
        try
        {
            var address = ResolveConfiguredAddress();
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
                        _current = result.List;
                        _fetches.Clear();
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

    private async Task<string?> DownloadFileAsync(
        (OnlineSong Song, OnlineFileKind Kind) key,
        string address,
        int fileNumber)
    {
        string? path = null;
        string? result = null;
        try
        {
            await _startupCleanup.ConfigureAwait(false);
            var extension = await _client.DownloadFileAsync(
                address,
                key.Kind,
                key.Song.Id,
                fileExtension =>
                {
                    Directory.CreateDirectory(_previewFolder);
                    path = Path.Combine(
                        _previewFolder,
                        $"{fileNumber}-{key.Song.Id}-{(key.Kind == OnlineFileKind.Image ? "image" : "preview")}{fileExtension}");
                    return new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                },
                _disposeSource.Token).ConfigureAwait(false);

            if (extension != null)
                result = path;
        }
        catch (Exception)
        {
            result = null;
        }
        finally
        {
            _fetchSlots.Release();
            if (key.Kind == OnlineFileKind.Image)
                _imageFetchSlots.Release();
        }

        if (result == null && path != null)
            TryDeleteFile(path);
        return result;
    }

    private void RemoveFetch((OnlineSong Song, OnlineFileKind Kind) key, Task<string?> fetch)
    {
        lock (_gate)
        {
            if (_fetches.TryGetValue(key, out var current) && ReferenceEquals(current, fetch))
                _fetches.Remove(key);
        }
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
}
