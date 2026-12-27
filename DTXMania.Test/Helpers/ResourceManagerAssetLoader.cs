using System;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Completes background loads at once through a resource manager, so stage
/// tests keep stubbing TryLoadSound while the stage's real rest wait decides
/// when the ordinary preview is requested. Like StageAssetLoader, a result is
/// delivered only while still wanted, and a sound nobody wants is released.
/// </summary>
internal sealed class ResourceManagerAssetLoader : IBackgroundAssetLoader
{
    private readonly Func<IResourceManager?> _getResourceManager;

    public ResourceManagerAssetLoader(Func<IResourceManager?> getResourceManager)
    {
        _getResourceManager = getResourceManager;
    }

    public Task LoadTexture(
        Func<string?> resolvePath, Func<bool> isStillWanted, Action<TextureLoadResult> onLoaded, int thumbnailSize = 0,
        bool mipmaps = false)
    {
        if (isStillWanted())
            onLoaded(new TextureLoadResult(null, resolvePath(), CacheableFailure: false));
        return Task.CompletedTask;
    }

    public Task LoadSound(string path, Func<bool> isStillWanted, Action<ISound?> onLoaded)
    {
        ISound? sound = null;
        var resourceManager = _getResourceManager();
        if (resourceManager != null)
        {
            try
            {
                if (resourceManager.TryLoadSound(path, out var loaded))
                    sound = loaded;
                else
                    loaded?.RemoveReference();
            }
            catch (Exception)
            {
                sound = null;
            }
        }

        if (isStillWanted())
            onLoaded(sound);
        else
            sound?.RemoveReference();
        return Task.CompletedTask;
    }
}
