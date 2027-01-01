using System;
using System.Threading;
using System.Threading.Tasks;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Loads song-select assets without stalling the update thread (HPA-1224):
    /// path resolution, file reads and decoding run on a worker, and the
    /// texture or sound is created on the update thread, which the DesktopGL
    /// build requires. A path may take time to find (an online preview file is
    /// fetched first), and it is resolved before a decode slot is taken, so a
    /// slow network never holds up local pictures.
    /// Completions arrive on the update thread. <c>isStillWanted</c> is asked
    /// on the worker before any path is resolved and before any decode, so a
    /// request that went stale is skipped without an answer, and again on the
    /// update thread at completion: when it returns false (the selection moved
    /// on), nothing is created and the callback does not run. It must therefore
    /// be safe to call from any thread.
    /// </summary>
    internal interface IBackgroundAssetLoader
    {
        /// <summary>
        /// Resolves the path with <paramref name="resolvePath"/> on the worker
        /// (null means "no image"), decodes it, and hands an owned texture
        /// (release with RemoveReference) to <paramref name="onLoaded"/>, or a
        /// null texture when there was nothing to load or the load failed.
        /// A positive <paramref name="thumbnailSize"/> shrinks the image on the
        /// worker so neither side of the texture exceeds it. With <paramref name="mipmaps"/>
        /// the texture stays clean when it is drawn much smaller than it is.
        /// </summary>
        Task LoadTexture(
            Func<CancellationToken, Task<string?>> resolvePath,
            Func<bool> isStillWanted,
            Action<TextureLoadResult> onLoaded,
            int thumbnailSize = 0,
            bool mipmaps = false);

        /// <summary>
        /// Resolves the sound path with <paramref name="resolvePath"/> on the worker
        /// (null means "no sound"), decodes it and hands an owned sound (release with
        /// RemoveReference) to <paramref name="onLoaded"/>, or null when there was
        /// nothing to load or the load failed.
        /// </summary>
        Task LoadSound(
            Func<CancellationToken, Task<string?>> resolvePath,
            Func<bool> isStillWanted,
            Action<ISound?> onLoaded);
    }

    /// <summary>
    /// Sync spellings for callers whose path is already known (local files).
    /// They wrap the path in an immediately completed task; the loader still
    /// waits for it before taking a decode slot.
    /// </summary>
    internal static class BackgroundAssetLoaderExtensions
    {
        public static Task LoadTexture(
            this IBackgroundAssetLoader loader,
            Func<string?> resolvePath,
            Func<bool> isStillWanted,
            Action<TextureLoadResult> onLoaded,
            int thumbnailSize = 0,
            bool mipmaps = false)
        {
            ArgumentNullException.ThrowIfNull(loader);
            ArgumentNullException.ThrowIfNull(resolvePath);
            return loader.LoadTexture(
                _ => Task.FromResult(resolvePath()),
                isStillWanted,
                onLoaded,
                thumbnailSize,
                mipmaps);
        }

        public static Task LoadSound(
            this IBackgroundAssetLoader loader,
            string path,
            Func<bool> isStillWanted,
            Action<ISound?> onLoaded)
        {
            ArgumentNullException.ThrowIfNull(loader);
            return loader.LoadSound(
                _ => Task.FromResult<string?>(path),
                isStillWanted,
                onLoaded);
        }
    }

    /// <summary>
    /// Outcome of <see cref="IBackgroundAssetLoader.LoadTexture"/>.
    /// <see cref="CacheableFailure"/> is true when a decode was attempted and
    /// failed, so the caller may stop retrying that path.
    /// </summary>
    internal readonly record struct TextureLoadResult(ITexture? Texture, string? Path, bool CacheableFailure);
}
