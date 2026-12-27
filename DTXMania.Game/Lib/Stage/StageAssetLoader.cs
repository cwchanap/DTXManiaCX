using System;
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
    /// <see cref="StageBackgroundWorkScope"/> (HPA-1224): the decode runs on
    /// the thread pool and the completion is applied by the scope's drain at
    /// the start of the stage update. Work started by a retired activation is
    /// dropped with it. Without a live scope or graphics device nothing loads.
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
            Func<string?> resolvePath,
            Func<bool> isStillWanted,
            Action<TextureLoadResult> onLoaded,
            int thumbnailSize = 0,
            bool mipmaps = false)
        {
            var scope = _getScope();
            if (scope == null)
                return Task.CompletedTask;

            return scope.RunAsync<(string? Path, DecodedImage? Image, DecodedImage[] Smaller, bool CacheableFailure)>(
                async token =>
                {
                    await _imageDecodeSlots.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        // A request that went stale while queued (the bar scrolled
                        // away, the stage left) is skipped before touching the disk.
                        if (token.IsCancellationRequested || !isStillWanted())
                            return (null, null, [], false);

                        var path = resolvePath();
                        var image = ImageFileDecoder.TryDecode(path, out var cacheableFailure, thumbnailSize);
                        var smaller = mipmaps && image != null ? image.Halves().ToArray() : [];
                        return (path, image, smaller, cacheableFailure);
                    }
                    finally
                    {
                        _imageDecodeSlots.Release();
                    }
                },
                decoded =>
                {
                    if (!isStillWanted())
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
            string path,
            Func<bool> isStillWanted,
            Action<ISound?> onLoaded)
        {
            var scope = _getScope();
            if (scope == null)
                return Task.CompletedTask;

            return scope.Run(
                // A stale request is skipped before any decode (an MP3 starts
                // FFmpeg). A missing preview file is ordinary metadata drift,
                // not a failure.
                token => !token.IsCancellationRequested && isStillWanted() && System.IO.File.Exists(path)
                    ? _soundFactory.Decode(path, path, token)
                    : null,
                decoded =>
                {
                    if (!isStillWanted())
                        return;

                    ISound? sound = null;
                    if (decoded != null)
                    {
                        try
                        {
                            sound = _soundFactory.Create(decoded, path);
                            sound.AddReference();
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Preview sound could not be created: {Path}", path);
                            _soundFactory.ReportLoadFailure(path, ex);
                        }
                    }

                    onLoaded(sound);
                },
                ex =>
                {
                    _logger.LogWarning(ex, "Preview sound could not be decoded: {Path}", path);
                    // A retired/canceled request must not poison a capture; only the
                    // current wanted preview failure is a real render failure.
                    if (isStillWanted())
                    {
                        _soundFactory.ReportLoadFailure(path, ex);
                        onLoaded(null);
                    }
                });
        }
    }
}
