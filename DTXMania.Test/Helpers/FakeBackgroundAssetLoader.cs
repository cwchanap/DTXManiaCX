using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Test.Helpers;

/// <summary>
/// Records background load requests so a test decides when (and with what)
/// each one completes. Completion mirrors StageAssetLoader: a result is
/// delivered only while the request is still wanted.
/// </summary>
internal sealed class FakeBackgroundAssetLoader : IBackgroundAssetLoader
{
    public List<TextureRequest> TextureRequests { get; } = new();
    public List<SoundRequest> SoundRequests { get; } = new();

    public Task LoadTexture(
        Func<CancellationToken, Task<string?>> resolvePath, Func<bool> isStillWanted,
        Action<TextureLoadResult> onLoaded, int thumbnailSize = 0, bool mipmaps = false)
    {
        TextureRequests.Add(new TextureRequest(resolvePath, isStillWanted, onLoaded, thumbnailSize, mipmaps));
        return Task.CompletedTask;
    }

    public Task LoadSound(
        Func<CancellationToken, Task<string?>> resolvePath, Func<bool> isStillWanted, Action<ISound?> onLoaded)
    {
        SoundRequests.Add(new SoundRequest(resolvePath, isStillWanted, onLoaded));
        return Task.CompletedTask;
    }

    internal sealed record TextureRequest(
        Func<CancellationToken, Task<string?>> ResolvePathAsync,
        Func<bool> IsStillWanted,
        Action<TextureLoadResult> OnLoaded,
        int ThumbnailSize = 0,
        bool Mipmaps = false)
    {
        public string? ResolvePath() => ResolvePathAsync(CancellationToken.None).GetAwaiter().GetResult();

        public bool Complete(ITexture? texture, bool cacheableFailure = false)
        {
            if (!IsStillWanted())
                return false;

            OnLoaded(new TextureLoadResult(texture, ResolvePath(), cacheableFailure));
            return true;
        }
    }

    internal sealed record SoundRequest(
        Func<CancellationToken, Task<string?>> ResolvePathAsync,
        Func<bool> IsStillWanted,
        Action<ISound?> OnLoaded)
    {
        public string Path => ResolvePathAsync(CancellationToken.None).GetAwaiter().GetResult() ?? "";

        public bool Complete(ISound? sound)
        {
            if (!IsStillWanted())
                return false;

            OnLoaded(sound);
            return true;
        }
    }
}
