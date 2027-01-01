#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.Stage.SongTransition;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;

namespace DTXMania.Test.Helpers;

/// <summary>A resource manager that hands out counted mock textures and fonts (HPA-1107).</summary>
internal sealed class NeonSkinMock
{
    private delegate bool TryLoadTextureResult(string path, out ITexture texture);

    private static readonly string[] SharedArt = { TexturePath.UiIcons, TexturePath.PadCaps, TexturePath.DrumKitSet };

    private readonly List<Mock<ITexture>> _textures = new();
    private readonly List<Mock<IFont>> _fonts = new();
    private Mock<IResourceManager>? _resources;
    private readonly Dictionary<string, Mock<ITexture>> _byPath = new();

    public string? Missing { get; init; }
    public bool OfferWhiteFallback { get; init; }
    /// <summary>Throws from the texture loader for this path (a failing loader, not a missing file).</summary>
    public string? ThrowingTexture { get; init; }
    public string? MissingFontFamily { get; init; }
    /// <summary>Fails only this baked family-size request (e.g. Marker37 without Marker62).</summary>
    public (string Family, int Size)? MissingFont { get; init; }
    /// <summary>Throws from the font loader for this exact family-size.</summary>
    public (string Family, int Size)? ThrowingFont { get; init; }
    /// <summary>Size the loader hands back for a requested family-size; defaults to the request.</summary>
    public Func<string, int, int> FontSize { get; init; } = (_, size) => size;
    /// <summary>Hands out the default font for the missing family, as the resource manager does.</summary>
    public bool OfferDefaultFont { get; init; }
    /// <summary>Fails when the pad sheet's pixels are asked for.</summary>
    public bool UnreadablePadPixels { get; init; }
    /// <summary>Hands out a notation font that lacks one glyph.</summary>
    public bool IncompleteNotationFont { get; init; }
    /// <summary>Only for device tests: the view writes its gradient text on it.</summary>
    public GraphicsDevice? Device { get; init; }
    /// <summary>Runs inside every DrawString of a handed-out font.</summary>
    public Action? OnDrawString { get; set; }
    /// <summary>Runs inside every MeasureString of a handed-out font.</summary>
    public Action? OnMeasureString { get; set; }
    /// <summary>Like <see cref="OnMeasureString"/>, told which text is measured.</summary>
    public Action<string>? OnMeasureText { get; set; }
    public Dictionary<string, Point> Sizes { get; } = new()
    {
        [TexturePath.UiIcons] = new Point(384, 576),
        [TexturePath.PadCaps] = new Point(384, 288),
        [TexturePath.NeonStartupDial] = new Point(434, 434),
        [TexturePath.NeonTitleFooter] = new Point(1280, 75),
        [TexturePath.NeonConfigValue] = new Point(92, 75),
        [TexturePath.NeonConfigArrows] = new Point(48, 24),
        [TexturePath.NeonPlayLanes] = new Point(764, 720),
        [TexturePath.NeonPlayPadStrip] = new Point(702, 111),
        [TexturePath.NeonPlayChips] = new Point(880, 33),
        [TexturePath.NeonPlayHits] = new Point(1600, 184),
        [TexturePath.NeonPlayJudgements] = new Point(410, 46),
        [TexturePath.NeonPlayCombo] = new Point(1000, 272),
        [TexturePath.NeonPlayIcons] = new Point(84, 28),
        [TexturePath.NeonPlayBars] = new Point(205, 200),
        [TexturePath.NeonPlayTabLegend] = new Point(1000, 438),
        [TexturePath.NeonPlayTabJudgements] = new Point(995, 106),
        [TexturePath.NeonPlayTabCombo] = new Point(720, 224),
        [TexturePath.NeonPlayTabParts] = new Point(1053, 151),
        [TexturePath.NeonDrumMapPlate] = new Point(530, 196),
        [TexturePath.NeonDrumMapPadHalo] = new Point(900, 90),
        [TexturePath.NeonDrumMapBadge] = new Point(450, 150),
        [TexturePath.NeonDrumMapChips] = new Point(576, 56),
        [TexturePath.NeonDrumMapDialog] = new Point(776, 442)
    };
    public Mock<ITexture> Fallback { get; } = new();
    /// <summary>The white pixel last handed out by <c>CreateTextureFromColor</c>.</summary>
    public Mock<ITexture>? White { get; private set; }
    public Mock<IGraphicsManager> Graphics { get; } = new();
    public List<string> Log { get; } = new();
    /// <summary>A logger writing to <see cref="Log"/>.</summary>
    public ILogger Logger => CaptureLogger();
    /// <summary>The mock last handed out for a texture file.</summary>
    public Mock<ITexture> Loaded(string path) => _byPath[path];

    /// <summary>Set the mock up as configured above, on first use.</summary>
    public Mock<IResourceManager> Resources => _resources ??= CreateResources();

    /// <summary>Every song select file and the shared files the view draws, not the view's own list.</summary>
    public static IEnumerable<string> SongSelectArtFiles() =>
        NeonConstants("Graphics/5_neon_").Concat(SharedArt);

    /// <summary>
    /// Every startup screen file it must load: its own 1_neon_* files, the song select sky and
    /// the progress bar it shares with the loading screen.
    /// </summary>
    public static IEnumerable<string> StartupArtFiles() => new[]
    {
        TexturePath.NeonBackground,
        TexturePath.NeonTransitionProgressTrack,
        TexturePath.NeonTransitionProgressFill,
        TexturePath.NeonTransitionProgressStripes
    }.Concat(NeonConstants("Graphics/1_neon_"));

    /// <summary>
    /// Every loading screen file it must load: its own 6_neon_* files, the song select sky
    /// and title swoosh, and the shared UI icon sheet. No pads or other song select art.
    /// </summary>
    public static IEnumerable<string> LoadingArtFiles() => new[]
    {
        TexturePath.NeonBackground,
        TexturePath.NeonTitleSwoosh,
        TexturePath.UiIcons
    }.Concat(NeonConstants("Graphics/6_neon_"));

    /// <summary>
    /// Every config screen file it must load: its own 4_neon_* files, the song select sky,
    /// and the icon and pad sheets.
    /// </summary>
    public static IEnumerable<string> ConfigArtFiles() => new[]
    {
        TexturePath.NeonBackground,
        TexturePath.UiIcons,
        TexturePath.PadCaps
    }.Concat(NeonConstants("Graphics/4_neon_"));

    /// <summary>
    /// Every results screen file it must load: its own 8_neon_* files, the song select sky
    /// and title swoosh, the icon and pad sheets, and the loading screen's difficulty chip.
    /// </summary>
    public static IEnumerable<string> ResultArtFiles() => new[]
    {
        TexturePath.NeonBackground,
        TexturePath.NeonTitleSwoosh,
        TexturePath.UiIcons,
        TexturePath.PadCaps,
        TexturePath.NeonTransitionChip,
        TexturePath.NeonTransitionChipShade
    }.Concat(NeonConstants("Graphics/8_neon_"));

    /// <summary>
    /// Every Lanes gameplay file it must load: its own 7_neon_* files, the song select sky and
    /// title swoosh, the icon and pad sheets, and the loading screen's difficulty chip.
    /// </summary>
    public static IEnumerable<string> PerformanceArtFiles() => new[]
    {
        TexturePath.NeonBackground,
        TexturePath.NeonTitleSwoosh,
        TexturePath.UiIcons,
        TexturePath.PadCaps,
        TexturePath.NeonTransitionChip,
        TexturePath.NeonTransitionChipShade
    }.Concat(NeonConstants("Graphics/7_neon_").Except(NeonConstants("Graphics/7_neon_tab_")));

    /// <summary>
    /// Every Tab gameplay file it must load: its own 7_neon_tab_* files, the icon and pad
    /// sheets, the loading screen's difficulty chip and the Lanes icons.
    /// </summary>
    public static IEnumerable<string> TabArtFiles() => new[]
    {
        TexturePath.UiIcons,
        TexturePath.PadCaps,
        TexturePath.NeonTransitionChip,
        TexturePath.NeonTransitionChipShade,
        TexturePath.NeonPlayIcons
    }.Concat(NeonConstants("Graphics/7_neon_tab_"));

    /// <summary>Every title screen file it must load: its own 2_neon_* files and the icon and pad sheets.</summary>
    public static IEnumerable<string> TitleArtFiles() => new[]
    {
        TexturePath.UiIcons,
        TexturePath.PadCaps
    }.Concat(NeonConstants("Graphics/2_neon_"));

    /// <summary>
    /// Every drum mapping file it must load: its own drumkit_neon_* files, the drum set
    /// picture, the song select sky, and the icon and pad sheets.
    /// </summary>
    public static IEnumerable<string> DrumMappingArtFiles() => new[]
    {
        TexturePath.NeonBackground,
        TexturePath.DrumKitSet,
        TexturePath.UiIcons,
        TexturePath.PadCaps
    }.Concat(NeonConstants("Graphics/drumkit_neon_"));

    private static IEnumerable<string> NeonConstants(string pathPrefix) => typeof(TexturePath)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.Name.StartsWith("Neon", StringComparison.Ordinal))
        .Select(field => (string)field.GetRawConstantValue()!)
        .Where(path => path.StartsWith(pathPrefix, StringComparison.Ordinal));

    public NeonSongSelectView? CreateView(
        SongListDisplay? list = null, IBackgroundAssetLoader? assetLoader = null)
    {
        return NeonSongSelectView.TryCreate(
            Resources.Object, Device!, Graphics.Object, list ?? new SongListDisplay(),
            new PreviewImagePanel(), new Dictionary<Keys, InputCommandType>(), CaptureLogger(), assetLoader);
    }

    public NeonSongTransitionView? CreateTransitionView(ITexture? jacket, NeonSongTransitionContent content)
    {
        return NeonSongTransitionView.TryCreate(
            Resources.Object, Device, Graphics.Object, jacket, content, CaptureLogger());
    }

    private ILogger CaptureLogger()
    {
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call => Log.Add(call.Arguments[2].ToString()!)));
        return logger.Object;
    }

    /// <summary>Every texture and font handed out was given back exactly once.</summary>
    public void AssertNothingHeld()
    {
        Assert.All(_textures, texture => texture.Verify(t => t.RemoveReference(), Times.Once));
        Assert.All(_fonts, font => font.Verify(f => f.RemoveReference(), Times.Once));
    }

    private Mock<IResourceManager> CreateResources()
    {
        var resources = new Mock<IResourceManager>();
        var known = SongSelectArtFiles().Concat(LoadingArtFiles()).Concat(ResultArtFiles())
            .Concat(PerformanceArtFiles()).Concat(TabArtFiles()).Concat(StartupArtFiles())
            .Concat(TitleArtFiles()).Concat(ConfigArtFiles()).Concat(DrumMappingArtFiles())
            .Append(TexturePath.TitleMenu).ToHashSet();
        // One setup for all files: Moq is slow at dozens of setups with an out parameter.
        resources.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny))
            .Returns(new TryLoadTextureResult((string path, out ITexture texture) =>
            {
                texture = null!;
                if (!known.Contains(path))
                    return false;
                if (path == ThrowingTexture)
                    throw new InvalidOperationException($"loading {path} failed");
                if (path == Missing)
                {
                    texture = OfferWhiteFallback ? Fallback.Object : null!;
                    return false;
                }
                texture = Texture(path).Object;
                return true;
            }));
        resources.Setup(r => r.CreateTextureFromColor(It.IsAny<Color>())).Returns(() =>
        {
            White = Texture("white");
            return White.Object;
        });
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) =>
            {
                if (ThrowingFont is { } thrown && thrown.Family == family && thrown.Size == size)
                    throw new InvalidOperationException($"loading {family}-{size} failed");
                if (IsMissingFont(family, size))
                    return OfferDefaultFont ? Font(14, isDefault: true) : null!;
                return Font(FontSize(family, size), hasEveryGlyph: family == "Bravura-Notation" && !IncompleteNotationFont);
            });
        return resources;
    }

    private bool IsMissingFont(string family, int size) =>
        family == MissingFontFamily || (MissingFont is { } missing && missing.Family == family && missing.Size == size);

    private Mock<ITexture> Texture(string path)
    {
        var size = Sizes.TryGetValue(path, out var known) ? known : new Point(100, 100);
        var texture = new Mock<ITexture>();
        texture.SetupGet(t => t.Width).Returns(size.X);
        texture.SetupGet(t => t.Height).Returns(size.Y);
        if (UnreadablePadPixels && path == TexturePath.PadCaps)
            texture.SetupGet(t => t.Texture).Throws(new InvalidOperationException("unreadable"));
        _textures.Add(texture);
        _byPath[path] = texture;
        return texture;
    }

    private IFont Font(int size, bool isDefault = false, bool hasEveryGlyph = false)
    {
        var font = new Mock<IFont>();
        font.SetupGet(f => f.Size).Returns(size);
        font.SetupGet(f => f.IsDefaultFontFallback).Returns(isDefault);
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(hasEveryGlyph);
        // Without a device the fonts measure nothing, so the view writes no text textures.
        font.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns((string text) =>
            {
                OnMeasureString?.Invoke();
                OnMeasureText?.Invoke(text);
                return Device != null ? new Vector2(10f * text.Length, size) : Vector2.Zero;
            });
        if (Device != null)
        {
            font.Setup(f => f.DrawString(
                    It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                    It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(),
                    It.IsAny<float>()))
                .Callback(() => OnDrawString?.Invoke());
        }
        _fonts.Add(font);
        return font.Object;
    }
}
