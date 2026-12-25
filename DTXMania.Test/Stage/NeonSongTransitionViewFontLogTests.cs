#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongTransition;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>
/// The loading screen's single unavailable line when the font probe runs through
/// the real ResourceManager/ManagedFont loader into one shared log sink (DTXCX-97).
/// </summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class NeonSongTransitionViewFontLogTests : IDisposable
{
    private static readonly NeonFace[] LoadingFaces =
    {
        NeonFace.Marker62, NeonFace.Marker37, NeonFace.Medium19, NeonFace.Black17, NeonFace.Oxanium23
    };

    private readonly string _skinRoot;

    public NeonSongTransitionViewFontLogTests()
    {
        _skinRoot = Path.Combine(
            Path.GetTempPath(), "DTXManiaCX_Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_skinRoot, "Graphics"));
        File.WriteAllBytes(Path.Combine(_skinRoot, "Graphics", "1_background.jpg"), Array.Empty<byte>());
        foreach (var path in NeonSkinMock.LoadingArtFiles())
        {
            var full = Path.Combine(_skinRoot, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, Array.Empty<byte>());
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_skinRoot, recursive: true); } catch { }
    }

    [Fact]
    public void TryCreate_RealLoaderMissingFont_ShouldLogOnlyTheUnavailableLineAndReleaseEverything()
    {
        var content = new TestContentManager(asset =>
            asset.StartsWith("Oxanium-", StringComparison.Ordinal)
                ? new ContentLoadException($"{asset} is missing")
                : null);
        using var probe = new Probe(_skinRoot, content);

        var view = probe.CreateView();

        Assert.Null(view);
        AssertNothingHeld(probe.Manager);
        Assert.NotEmpty(probe.Manager.CreatedFonts);
        Assert.Contains("Oxanium-23", content.Requested);
        Assert.Contains("NotoSerifJP", content.Requested);
        var line = Assert.Single(probe.Lines);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains("Oxanium-23", line);

        // A normal (song select) load keeps the loader warnings once the probe ends.
        probe.Lines.Clear();
        Assert.Null(NeonFontSet.TryLoad(probe.Manager, probe.SongSelectLogger, LoadingFaces, "song select"));
        Assert.Contains(probe.Lines, message => message.Contains("failed to load", StringComparison.Ordinal));
        Assert.Contains(probe.Lines, message =>
            message.Contains("CX Neon song select unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public void TryCreate_RealLoaderThrowingFont_ShouldLogOnlyTheUnavailableLineAndReleaseEverything()
    {
        var content = new TestContentManager(_ => new InvalidOperationException("font asset failed"));
        using var probe = new Probe(_skinRoot, content);

        var view = probe.CreateView();

        Assert.Null(view);
        AssertNothingHeld(probe.Manager);
        Assert.Empty(probe.Manager.CreatedFonts);
        Assert.Contains("PermanentMarker-62", content.Requested);
        Assert.Contains("NotoSerifJP", content.Requested);
        var line = Assert.Single(probe.Lines);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains("PermanentMarker-62", line);
    }

    [Fact]
    public void TryCreate_RealLoaderWhenTheFallbackFontThrows_ShouldLogOneLineAndRestoreLoaderLogging()
    {
        var content = new TestContentManager(_ => new InvalidOperationException("font asset failed"));
        using var probe = new Probe(_skinRoot, content, throwFromFallback: true);

        var view = probe.CreateView();

        Assert.Null(view);
        AssertNothingHeld(probe.Manager);
        var line = Assert.Single(probe.Lines);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains("PermanentMarker-62", line);

        // The suppression scope must unwind when the loader throws.
        probe.Lines.Clear();
        var exception = Assert.Throws<InvalidOperationException>(
            () => probe.Manager.LoadFont("PermanentMarker", 62));
        Assert.Contains("font loader failed", exception.Message);
        Assert.Contains(probe.Lines, message => message.Contains("failed to load", StringComparison.Ordinal));
        Assert.Contains(probe.Lines, message =>
            message.Contains("Resource load failed: PermanentMarker", StringComparison.Ordinal));
    }

    private static void AssertNothingHeld(HeadlessResourceManager manager)
    {
        Assert.True(manager.Textures.Count >= NeonSkinMock.LoadingArtFiles().Count());
        Assert.All(manager.Textures, texture =>
        {
            Assert.Equal(1, texture.Adds);
            Assert.Equal(1, texture.Removes);
        });
        Assert.All(manager.CreatedFonts, font =>
        {
            Assert.True(font.IsDisposed);
            Assert.Equal(0, font.ReferenceCount);
        });
    }

    private static NeonSongTransitionContent SampleContent() => new()
    {
        Title = "Solar Veil",
        Artist = "Signal Coast",
        HasChart = true,
        Tier = 2,
        DifficultyName = "EXTREME",
        Level = "7.35",
        Bpm = "176",
        Duration = "3:42",
        Notes = "1,186"
    };

    private sealed class Probe : IDisposable
    {
        private readonly (ContentManager? ContentManager, SpriteFont? DefaultFont, Dictionary<string, SpriteFont> LoadedFonts) _fontState;

        public Probe(string skinRoot, ContentManager content, bool throwFromFallback = false)
        {
            _fontState = ManagedFont.CaptureFontFactoryStateForTesting();
            LogFactory = LoggerFactory.Create(builder =>
                builder.SetMinimumLevel(LogLevel.Trace).AddProvider(new SinkProvider(Lines)));
            ManagedFont.ConfigureLogger(LogFactory.CreateLogger<ManagedFont>());
            ManagedFont.InitializeFontFactory(content);
            Manager = new HeadlessResourceManager(
                LogFactory.CreateLogger<ResourceManager>(), throwFromFallback);
            Manager.SetSkinPath(skinRoot);
            ProbeLogger = LogFactory.CreateLogger("stage");
            SongSelectLogger = LogFactory.CreateLogger("song select");
            Lines.Clear();
        }

        public List<string> Lines { get; } = new();
        public ILoggerFactory LogFactory { get; }
        public HeadlessResourceManager Manager { get; }
        public ILogger ProbeLogger { get; }
        public ILogger SongSelectLogger { get; }
        public Mock<IGraphicsManager> Graphics { get; } = new();

        public NeonSongTransitionView? CreateView() => NeonSongTransitionView.TryCreate(
            Manager, null, Graphics.Object, null, SampleContent(), ProbeLogger);

        public void Dispose()
        {
            Manager.Dispose();
            ManagedFont.RestoreFontFactoryStateForTesting(
                _fontState.ContentManager, _fontState.DefaultFont, _fontState.LoadedFonts);
            ManagedFont.ConfigureLogger(NullLogger<ManagedFont>.Instance);
            LogFactory.Dispose();
        }
    }

    private sealed class HeadlessResourceManager : ResourceManager
    {
        private readonly bool _throwFromFallback;

        public HeadlessResourceManager(ILogger<ResourceManager> logger, bool throwFromFallback)
            : base((GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice)), logger)
        {
            _throwFromFallback = throwFromFallback;
        }

        public List<ManagedFont> CreatedFonts { get; } = new();
        public List<TrackedTexture> Textures { get; } = new();

        protected override ITexture CreateTextureCore(
            string resolvedPath, string originalPath, TextureCreationParams creationParams) =>
            NewTexture(originalPath);

        protected override ITexture CreateColorTextureCore(Color color, string cacheKey) =>
            NewTexture(cacheKey);

        protected override IFont CreateFontCore(string normalizedPath, int size, FontStyle style)
        {
            var font = base.CreateFontCore(normalizedPath, size, style);
            if (font is ManagedFont managed)
                CreatedFonts.Add(managed);
            return font;
        }

        protected override IFont? CreateFallbackFont(string originalPath, int size, FontStyle style)
        {
            if (_throwFromFallback)
                throw new InvalidOperationException("font loader failed");
            var font = base.CreateFallbackFont(originalPath, size, style);
            if (font is ManagedFont managed)
                CreatedFonts.Add(managed);
            return font;
        }

        private ITexture NewTexture(string path)
        {
            var isIcons = path == TexturePath.UiIcons;
            var mock = new Mock<ITexture>();
            mock.SetupGet(texture => texture.Width).Returns(isIcons ? 384 : 100);
            mock.SetupGet(texture => texture.Height).Returns(isIcons ? 480 : 100);
            var tracked = new TrackedTexture();
            mock.Setup(texture => texture.AddReference()).Callback(tracked.Add);
            mock.Setup(texture => texture.RemoveReference()).Callback(tracked.Remove);
            Textures.Add(tracked);
            return mock.Object;
        }
    }

    private sealed class TrackedTexture
    {
        public int Adds { get; private set; }
        public int Removes { get; private set; }

        public void Add() => Adds++;
        public void Remove() => Removes++;
    }

    private sealed class TestContentManager : ContentManager
    {
        private readonly Func<string, Exception?> _failure;

        public TestContentManager(Func<string, Exception?> failure)
            : base(new NoServices())
        {
            _failure = failure;
        }

        public List<string> Requested { get; } = new();

        public override T Load<T>(string assetName)
        {
            Requested.Add(assetName);
            if (_failure(assetName) is { } exception)
                throw exception;
            return (T)(object)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
        }

        private sealed class NoServices : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }
    }

    private sealed class SinkProvider : ILoggerProvider
    {
        private readonly List<string> _lines;

        public SinkProvider(List<string> lines) => _lines = lines;

        public ILogger CreateLogger(string categoryName) => new SinkLogger(_lines);

        public void Dispose()
        {
        }
    }

    private sealed class SinkLogger : ILogger
    {
        private readonly List<string> _lines;

        public SinkLogger(List<string> lines) => _lines = lines;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => _lines.Add(formatter(state, exception));
    }
}
