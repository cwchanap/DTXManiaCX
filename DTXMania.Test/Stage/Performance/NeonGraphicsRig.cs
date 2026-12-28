#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Performance;

/// <summary>
/// The game's device with its bundled skin and fonts, for the CX Neon gameplay screens. With
/// <c>DTXMANIACX_NEON_PERFORMANCE_FRAMES</c> set to a folder, <see cref="Save"/> writes the
/// frames there as PNG files (<c>DTXMANIACX_NEON_PERFORMANCE_JACKET</c>: their jacket).
/// </summary>
internal abstract class NeonGraphicsRig : IDisposable
{
    private const string FramesVariable = "DTXMANIACX_NEON_PERFORMANCE_FRAMES";
    private const string JacketVariable = "DTXMANIACX_NEON_PERFORMANCE_JACKET";

    private readonly Microsoft.Xna.Framework.Game _game = new();
    private readonly ContentManager _contentManager;

    protected NeonGraphicsRig()
    {
        _ = new GraphicsDeviceManager(_game);
        _game.RunOneFrame();
        _contentManager = new ContentManager(
            _game.Services, Path.Combine(AppContext.BaseDirectory, "Content"));
        ManagedFont.ResetFontFactoryForTesting();
        ManagedFont.InitializeFontFactory(_contentManager);
        Resources = new ResourceManager(Device);
        Batch = new SpriteBatch(Device);
        Frame = new RenderTarget2D(
            Device, 1280, 720, false, SurfaceFormat.Color, DepthFormat.None, 0,
            RenderTargetUsage.PreserveContents);
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call => Log.Add(call.Arguments[2].ToString()!)));
        Logger = logger.Object;
    }

    public GraphicsDevice Device => _game.GraphicsDevice;
    public ResourceManager Resources { get; }
    public SpriteBatch Batch { get; }
    public RenderTarget2D Frame { get; }
    public Mock<IGraphicsManager> Graphics { get; } = new();
    public List<string> Log { get; } = new();
    protected ILogger Logger { get; }

    /// <summary>The texture of a playfield's gold title.</summary>
    public static RenderTarget2D TitleTarget<THud>(IPerformancePlayfield playfield) where THud : class
    {
        var title = GetPrivateField<NeonPlayTitle>(GetPrivateField<THud>(playfield, "_hud")!, "_title")!;
        return GetPrivateField<RenderTarget2D>(GetPrivateField<NeonGradientText>(title, "_texture")!, "_target")!;
    }

    /// <summary>The song time of the drawn frames.</summary>
    public double SongMs { get; init; }

    protected static SongListNode Song(string title, string artist, string difficulty, int level)
    {
        var jacket = Environment.GetEnvironmentVariable(JacketVariable);
        var chart = new SongChart
        {
            FilePath = Path.Combine(Path.GetTempPath(), "solar.dtx"),
            PreviewImage = jacket!,
            HasDrumChart = true,
            DrumLevel = level,
            DifficultyLevel = 3,
            DifficultyLabel = difficulty
        };
        var song = new SongEntity { Title = title, Artist = artist, Charts = new List<SongChart> { chart } };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSong = song,
            DatabaseChart = chart,
            ExistingCharts = new[] { chart }
        };
    }

    /// <summary>One frame in the stage's draw order.</summary>
    public Color[] Render(
        IPerformancePlayfield playfield, PerformanceFrameState frame, ChartManager? chart,
        Color? videoColour = null)
    {
        Device.SetRenderTarget(Frame);
        Device.Clear(Color.Black);

        Batch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend);
        if (videoColour is { } colour)
        {
            var white = Resources.CreateTextureFromColor(Color.White);
            white.Draw(
                Batch, PerformanceUILayout.Background.Bounds, null, colour, 0f, Vector2.Zero,
                SpriteEffects.None, 0.95f);
            white.RemoveReference();
        }
        playfield.DrawBase(Batch, chart, chart != null, SongMs);
        Batch.End();

        Batch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend);
        playfield.DrawOverlay(Batch, chart, chart != null, SongMs);
        Batch.End();

        playfield.DrawColumns(Batch, frame);

        Batch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend);
        playfield.DrawHud(Batch, frame);
        Batch.End();

        Batch.Begin(SpriteSortMode.Deferred, BlendState.Additive);
        playfield.DrawAdditive(Batch);
        Batch.End();

        Device.SetRenderTarget(null);
        var pixels = new Color[1280 * 720];
        Frame.GetData(pixels);
        return pixels;
    }

    public static Color At(Color[] pixels, int x, int y) => pixels[y * 1280 + x];

    /// <summary>Saves the frame last rendered when a folder is set.</summary>
    public void Save(string name)
    {
        var folder = Environment.GetEnvironmentVariable(FramesVariable);
        if (string.IsNullOrEmpty(folder))
            return;
        Directory.CreateDirectory(folder);
        using var stream = File.Create(Path.Combine(folder, name));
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

    public static bool Near(Color a, Color b) =>
        Math.Abs(a.R - b.R) <= 12 && Math.Abs(a.G - b.G) <= 12 && Math.Abs(a.B - b.B) <= 12;

    public static Color[] Crop(Color[] frame, Rectangle area) => Enumerable
        .Range(area.Top, area.Height)
        .SelectMany(y => frame.Skip(y * 1280 + area.Left).Take(area.Width))
        .ToArray();
}
