namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Helpers for texture loads whose failure has a caller-visible fallback path.
    /// </summary>
    internal static class ResourceManagerTextureExtensions
    {
        /// <summary>
        /// Returns the texture only when the real asset loaded. A failed probe's
        /// uncached 1x1 fallback is disposed because RemoveReference cannot reclaim it.
        /// Exceptions from the probe propagate unchanged.
        /// </summary>
        public static ITexture? LoadOptionalTexture(this IResourceManager resourceManager, string path)
        {
            if (resourceManager.TryLoadTexture(path, out var texture))
                return texture;

            texture?.Dispose();
            return null;
        }
    }
}
