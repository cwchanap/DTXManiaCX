using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// <see cref="IBackgroundAssetLoader"/> over the active stage's
    /// <see cref="StageBackgroundWorkScope"/> (HPA-1224): the path wait and decode
    /// run on the thread pool and the completion is applied by the scope's drain at
    /// the start of the stage update. Work started by a retired activation is
    /// dropped with it. Without a live scope or graphics device nothing loads.
    ///
    /// DTXCX-85: a path may be slow to find (the online library fetches the file
    /// first), so the path is awaited before a decode slot is taken. A slow fetch
    /// therefore never occupies one of the image decode slots a local picture needs.
    /// </summary>
    internal sealed class StageAssetLoader : IBackgroundAssetLoader
    {
        /// <summary>
        /// Image decodes that may run at once. Entering a box asks for a jacket
        /// per cached bar (up to 25); stb decodes each at full size in native
        /// memory before thumbnailing, so this caps that peak and leaves cores
        /// for the update thread. Queued requests that go stale are skipped
        /// when they get a slot.
        /// </summary>
        internal const int MaxConcurrentImageDecodes = 2;

        private readonly SemaphoreSlim _imageDecodeSlots = new(MaxConcurrentImageDecodes, MaxConcurrentImageDecodes);
        private readonly Func<StageBackgroundWorkScope?> _getScope;
        private readonly Func<GraphicsDevice?> _getGraphicsDevice;
        private readonly ILogger _logger;
        private readonly IGameSoundFactory _soundFactory;

        public StageAssetLoader(
            Func<StageBackgroundWorkScope?> getScope,
            Func<GraphicsDevice?> getGraphicsDevice,
            ILogger logger)
            : this(getScope, getGraphicsDevice, logger, LiveGameSoundFactory.Default)
        {
        }

        public StageAssetLoader(
            Func<StageBackgroundWorkScope?> getScope,
            Func<GraphicsDevice?> getGraphicsDevice,
            ILogger logger,
            IGameSoundFactory soundFactory)
        {
            _getScope = getScope ?? throw new ArgumentNullException(nameof(getScope));
            _getGraphicsDevice = getGraphicsDevice ?? throw new ArgumentNullException(nameof(getGraphicsDevice));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _soundFactory = soundFactory ?? throw new ArgumentNullException(nameof(soundFactory));
        }

        public Task LoadTexture(
            Func<CancellationToken, Task<string?>> resolvePath,
            Func<bool> isStillWanted,
            Action<TextureLoadResult> onLoaded,
            int thumbnailSize = 0,
            bool mipmaps = false)
        {
            ArgumentNullException.ThrowIfNull(resolvePath);
            ArgumentNullException.ThrowIfNull(isStillWanted);
            ArgumentNullException.ThrowIfNull(onLoaded);

            var scope = _getScope();
            if (scope == null)
                return Task.CompletedTask;

            return scope.RunAsync<TextureWork>(
                async token =>
                {
                    // Wait for the path before taking a decode slot: a hanging network
                    // fetch must not hold a slot a local picture needs.
                    var (wanted, path) = await ResolveWantedPathAsync(resolvePath, isStillWanted, token)
                        .ConfigureAwait(false);
                    if (!wanted)
                        return TextureWork.DroppedWork;

                    if (string.IsNullOrEmpty(path))
                        return new TextureWork(null, null, [], false, false);

                    await _imageDecodeSlots.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        // A request that went stale while waiting for a slot is skipped
                        // before decoding.
                        if (token.IsCancellationRequested || !isStillWanted())
                            return TextureWork.DroppedWork;

                        var image = ImageFileDecoder.TryDecode(path, out var cacheableFailure, thumbnailSize);
                        var smaller = mipmaps && image != null ? image.Halves().ToArray() : [];
                        return new TextureWork(path, image, smaller, cacheableFailure, false);
                    }
                    finally
                    {
                        _imageDecodeSlots.Release();
                    }
                },
                decoded =>
                {
                    // A request the loader dropped gets no answer at all, so a row whose
                    // request belonged to an earlier rest knows it still has no picture.
                    if (decoded.Dropped || !isStillWanted())
                        return;

                    ITexture? texture = null;
                    var cacheableFailure = decoded.CacheableFailure;
                    var graphicsDevice = _getGraphicsDevice();
                    if (decoded.Image != null && graphicsDevice != null)
                    {
                        try
                        {
                            texture = ImageFileDecoder.CreateTexture(
                                graphicsDevice, decoded.Image, decoded.Path!, decoded.Smaller);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Preview image could not be created: {Path}", decoded.Path);
                            cacheableFailure = true;
                        }
                    }

                    onLoaded(new TextureLoadResult(texture, decoded.Path, texture == null && cacheableFailure));
                },
                ex =>
                {
                    _logger.LogWarning(ex, "Preview image load failed");
                    if (isStillWanted())
                        onLoaded(new TextureLoadResult(null, null, false));
                });
        }

        public Task LoadSound(
            Func<CancellationToken, Task<string?>> resolvePath,
            Func<bool> isStillWanted,
            Action<ISound?> onLoaded)
        {
            ArgumentNullException.ThrowIfNull(resolvePath);
            ArgumentNullException.ThrowIfNull(isStillWanted);
            ArgumentNullException.ThrowIfNull(onLoaded);

            var scope = _getScope();
            if (scope == null)
                return Task.CompletedTask;

            // Per-call so a decode fault reports the path this request resolved.
            string? soundPath = null;
            return scope.RunAsync<SoundWork>(
                async token =>
                {
                    // The path wait happens before any decode work, so a slow network
                    // preview never starts an MP3 decode (FFmpeg) that would hold up others.
                    var (wanted, path) = await ResolveWantedPathAsync(resolvePath, isStillWanted, token)
                        .ConfigureAwait(false);
                    if (!wanted)
                        return SoundWork.DroppedWork;

                    // A missing preview file is ordinary metadata drift, not a failure.
                    if (string.IsNullOrEmpty(path) || !File.Exists(path))
                        return new SoundWork(null, null, false);

                    soundPath = path;
                    var decoded = _soundFactory.Decode(path, path, token);
                    return new SoundWork(path, decoded, false);
                },
                result =>
                {
                    if (result.Dropped || !isStillWanted())
                        return;

                    ISound? sound = null;
                    if (result.Decoded != null)
                    {
                        try
                        {
                            sound = _soundFactory.Create(result.Decoded, result.Path!);
                            sound.AddReference();
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Preview sound could not be created: {Path}", result.Path);
                            _soundFactory.ReportLoadFailure(result.Path!, ex);
                        }
                    }

                    onLoaded(sound);
                },
                ex =>
                {
                    _logger.LogWarning(ex, "Preview sound could not be decoded: {Path}", soundPath);
                    // A retired/canceled request must not poison a capture; only the
                    // current wanted preview failure is a real render failure.
                    if (isStillWanted())
                    {
                        if (soundPath != null)
                            _soundFactory.ReportLoadFailure(soundPath, ex);
                        onLoaded(null);
                    }
                });
        }

        /// <summary>
        /// Resolves a request's path unless the request is stale: one that went stale in the
        /// queue is skipped before touching the disk or the network, and one that went stale
        /// or was cancelled during the wait is not wanted any more either.
        /// </summary>
        private static async Task<(bool Wanted, string? Path)> ResolveWantedPathAsync(
            Func<CancellationToken, Task<string?>> resolvePath,
            Func<bool> isStillWanted,
            CancellationToken token)
        {
            if (token.IsCancellationRequested || !isStillWanted())
                return (false, null);

            try
            {
                var path = await resolvePath(token).ConfigureAwait(false);
                return (!token.IsCancellationRequested && isStillWanted(), path);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return (false, null);
            }
        }

        private readonly record struct TextureWork(
            string? Path,
            DecodedImage? Image,
            DecodedImage[] Smaller,
            bool CacheableFailure,
            bool Dropped)
        {
            internal static TextureWork DroppedWork => new(null, null, [], false, true);
        }

        private readonly record struct SoundWork(string? Path, DecodedSound? Decoded, bool Dropped)
        {
            internal static SoundWork DroppedWork => new(null, null, true);
        }
    }
}
