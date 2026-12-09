using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Resources
{
    public static class ResourceManagerFactory
    {
        /// <summary>
        /// Create a ResourceManager instance
        /// </summary>
        /// <param name="graphicsDevice">Graphics device</param>
        /// <param name="logger">Optional logger for load-failure classification;
        /// defaults to a null logger for independent tests</param>
        /// <returns>ResourceManager instance</returns>
        public static ResourceManager CreateResourceManager(GraphicsDevice graphicsDevice, ILogger<ResourceManager>? logger = null)
        {
            return new ResourceManager(graphicsDevice, logger);
        }

        /// <summary>
        /// Creates the manager with the game-owned mode-aware sound factory
        /// (HPA-1019). Render mode passes one that normalizes and hands out
        /// simulated voices; live mode keeps the default.
        /// </summary>
        internal static ResourceManager CreateResourceManager(
            GraphicsDevice graphicsDevice,
            ILogger<ResourceManager>? logger,
            IGameSoundFactory soundFactory)
        {
            return new ResourceManager(graphicsDevice, logger, soundFactory);
        }
    }
}
