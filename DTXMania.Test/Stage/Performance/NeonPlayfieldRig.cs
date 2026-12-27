#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Performance;

/// <summary>A CX Neon playfield without a device, and what it drew on its mock textures.</summary>
internal sealed class NeonPlayfieldRig
{
    public NeonSkinMock Skin { get; init; } = new();

    public NeonLanesPlayfield? Create(
        ConfigData? config = null, Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle = null)
    {
        config ??= new ConfigData();
        return NeonLanesPlayfield.TryCreate(
            Skin.Resources.Object, null, Skin.Graphics.Object, Node(), 0, config,
            config.ShowCombo, config.AutoPlayLanes, Skin.Logger, renderTitle);
    }

    /// <summary>The draws of one frame's base step on a texture file.</summary>
    public IReadOnlyList<Drawn> Base(
        NeonLanesPlayfield playfield, string path, ChartManager? chart = null, double songMs = 0,
        bool transport = true)
    {
        // The white pixel is made after every file, so it is the rig's "white".
        var texture = path == "white" ? Skin.White! : Skin.Loaded(path);
        texture.Invocations.Clear();
        playfield.DrawBase(null!, chart, transport, songMs);
        return Draws(texture);
    }

    public static IReadOnlyList<Drawn> Draws(Mock<ITexture> texture) => texture.Invocations
        .Where(call => call.Method.Name == nameof(ITexture.Draw) && call.Arguments.Count == 8)
        .Select(call => new Drawn(
            (Rectangle)call.Arguments[1], (Rectangle?)call.Arguments[2], (Color)call.Arguments[3],
            (float)call.Arguments[7]))
        .ToList();

    public static SongListNode Node()
    {
        var chart = new SongChart
        {
            FilePath = Path.Combine(Path.GetTempPath(), "solar.dtx"),
            HasDrumChart = true,
            DrumLevel = 735,
            DifficultyLevel = 4,
            DifficultyLabel = "extreme"
        };
        var song = new SongEntity
        {
            Title = "Solar Veil",
            Artist = "Signal Coast",
            Charts = new List<SongChart> { chart }
        };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = song.Title,
            DatabaseSong = song,
            DatabaseChart = chart,
            ExistingCharts = new[] { chart }
        };
    }

    /// <summary>A chart at 120 BPM (a bar lasts 2 s) with one note per (lane, ms, channel).</summary>
    public static ChartManager Chart(params (int Lane, double Ms, int Channel)[] notes)
    {
        var parsed = new ParsedChart("neon.dtx") { Bpm = 120, DurationMs = 66_000 };
        int id = 0;
        foreach (var (lane, ms, channel) in notes)
            parsed.Notes.Add(new Note { Id = ++id, LaneIndex = lane, TimeMs = ms, Channel = channel });
        parsed.MeasureLines.Add(new MeasureLine { Bar = 0, TimeMs = 500 });
        return new ChartManager(parsed);
    }

    /// <summary>
    /// Offers the jacket, the spark art and the timing numbers, a new mock per load, and
    /// returns the list the loads are collected in.
    /// </summary>
    public IReadOnlyList<(string Path, Mock<ITexture> Texture)> OfferOptionalArt()
    {
        var loaded = new List<(string, Mock<ITexture>)>();
        ITexture Load(string path)
        {
            var inner = ReflectionHelpers.CreateUninitialized<Texture2D>();
            GC.SuppressFinalize(inner);
            var texture = new Mock<ITexture>();
            texture.SetupGet(t => t.Width).Returns(1024);
            texture.SetupGet(t => t.Height).Returns(1024);
            texture.SetupGet(t => t.Texture).Returns(inner);
            loaded.Add((path, texture));
            return texture.Object;
        }

        Skin.Resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        Skin.Resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns((string path) => Load(path));
        // The jacket comes through TryLoadTexture; the node's chart names none.
        var jacket = Load(TexturePath.ResultDefaultPreview);
        Skin.Resources.Setup(r => r.TryLoadTexture(TexturePath.ResultDefaultPreview, out jacket)).Returns(true);
        return loaded;
    }

    /// <summary>A texture that looks usable to the timing number display.</summary>
    public void OfferTimingNumbers()
    {
        var inner = ReflectionHelpers.CreateUninitialized<Texture2D>();
        GC.SuppressFinalize(inner);
        var texture = new Mock<ITexture>();
        texture.SetupGet(t => t.Width).Returns(1024);
        texture.SetupGet(t => t.Height).Returns(1024);
        texture.SetupGet(t => t.Texture).Returns(inner);
        Skin.Resources.Setup(r => r.ResourceExists(TexturePath.LagNumbers)).Returns(true);
        Skin.Resources.Setup(r => r.LoadTexture(TexturePath.LagNumbers)).Returns(texture.Object);
    }
}

internal readonly record struct Drawn(Rectangle Destination, Rectangle? Source, Color Color, float Depth);
