using System;
using System.Threading.Tasks;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Loads song-select assets without stalling the update thread (HPA-1224):
    /// file reads and decoding run on a worker, and the texture or sound is
    /// created on the update thread, which the DesktopGL build requires.
    /// Completions arrive on the update thread. <c>isStillWanted</c> is asked
    /// on the worker before any file is touched, so a request that went stale
    /// in the queue is skipped, and again on the update thread at completion:
    /// when it returns false (the selection moved on), nothing is created and
    /// the callback does not run. It must therefore be safe to call from any
    /// thread.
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
            Func<string?> resolvePath,
            Func<bool> isStillWanted,
            Action<TextureLoadResult> onLoaded,
            int thumbnailSize = 0,
            bool mipmaps = false);

        /// <summary>
        /// Decodes the sound on the worker and hands an owned sound (release
        /// with RemoveReference) to <paramref name="onLoaded"/>, or null on
        /// failure.
        /// </summary>
        Task LoadSound(
            string path,
            Func<bool> isStillWanted,
            Action<ISound?> onLoaded);
    }

    /// <summary>
    /// Outcome of <see cref="IBackgroundAssetLoader.LoadTexture"/>.
    /// <see cref="CacheableFailure"/> is true when a decode was attempted and
    /// failed, so the caller may stop retrying that path.
    /// </summary>
    internal readonly record struct TextureLoadResult(ITexture? Texture, string? Path, bool CacheableFailure);
}
