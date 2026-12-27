#nullable enable

using System;
using System.IO;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;

namespace DTXMania.Test.Helpers;

/// <summary>A real device with the bundled CX Neon skin and a 1280x720 frame, for device tests.</summary>
internal sealed class NeonRig : IDisposable
{
    private readonly Microsoft.Xna.Framework.Game _game = new();
    private readonly ContentManager _contentManager;
    private readonly Color[] _sky = new Color[1280 * 720];

    public NeonRig()
    {
        _ = new GraphicsDeviceManager(_game);
        _game.RunOneFrame();
        _contentManager = new ContentManager(
            _game.Services, Path.Combine(AppContext.BaseDirectory, "Content"));
        ManagedFont.ResetFontFactoryForTesting();
        ManagedFont.InitializeFontFactory(_contentManager);
        Resources = new ResourceManager(Device);
        Batch = new SpriteBatch(Device);
        Frame = new RenderTarget2D(Device, 1280, 720);
        var sky = Resources.LoadTexture(TexturePath.NeonBackground);
        sky.Texture!.GetData(_sky);
        sky.RemoveReference();
    }

    public GraphicsDevice Device => _game.GraphicsDevice;
    public ResourceManager Resources { get; }
    public SpriteBatch Batch { get; }
    public RenderTarget2D Frame { get; }
    public Mock<IGraphicsManager> Graphics { get; } = new();

    public Color Sky(int x, int y) => At(_sky, x, y);

    public static Color At(Color[] pixels, int x, int y) => pixels[y * 1280 + x];

    public Color[] Draw(Action<SpriteBatch> draw)
    {
        Device.SetRenderTarget(Frame);
        draw(Batch);
        Device.SetRenderTarget(null);
        return FramePixels();
    }

    public Color[] FramePixels()
    {
        var pixels = new Color[1280 * 720];
        Frame.GetData(pixels);
        return pixels;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        Frame.SaveAsPng(stream, Frame.Width, Frame.Height);
    }

    public void Dispose()
    {
        Frame.Dispose();
        Batch.Dispose();
        Resources.Dispose();
        _contentManager.Dispose();
        ManagedFont.ResetFontFactoryForTesting();
        _game.Dispose();
    }
}
