#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Performance;

/// <summary>
/// The CX Neon Lanes screen (DTXCX-93) drawn on a real device with the bundled skin, in the
/// stage's draw order. With <c>DTXMANIACX_NEON_PERFORMANCE_FRAMES</c> set to a folder, the
/// frames are also saved there as PNG files (<c>DTXMANIACX_NEON_PERFORMANCE_JACKET</c>: their
/// jacket).
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonLanesPlayfieldGraphicsTests
{
    private const string FramesVariable = "DTXMANIACX_NEON_PERFORMANCE_FRAMES";
    private const string JacketVariable = "DTXMANIACX_NEON_PERFORMANCE_JACKET";

    private const double SongMs = 132_000;
    private const double TotalMs = 222_000;

    [GraphicsFact]
    public void MockupMoment_ShouldDrawWithoutLeavingABatchOrAChangedRenderTarget()
    {
        using var rig = new Rig();
        var (playfield, chart, frame) = rig.MockupMoment();
        rig.Device.SetRenderTarget(rig.Frame);

        playfield.DrawColumns(rig.Batch, frame);

        Assert.Same(rig.Frame, Assert.Single(rig.Device.GetRenderTargets()).RenderTarget);
        // Begin throws when the step left a batch open.
        rig.Batch.Begin();
        rig.Batch.End();
        rig.Device.SetRenderTarget(null);

        var pixels = rig.Render(playfield, frame, chart);
        rig.Save("Performance-mockup-720.png");
        // The lane frame, a chip, a count row's edge and the jacket are there.
        Assert.True(Near(Rig.At(pixels, 286, 300), new Color(50, 126, 234)), $"{Rig.At(pixels, 286, 300)}");
        Assert.True(Rig.At(pixels, 675, 65).B > 200);
        Assert.NotEqual(Rig.At(pixels, 140, 420), Rig.At(pixels, 140, 600));
        playfield.Dispose();
    }

    [GraphicsFact]
    public void PlainTitle_ShouldStandInTheRowsOfTheGoldTitle()
    {
        using var rig = new Rig();
        var frame = new PerformanceFrameState();
        using var playfield = rig.Create(renderTitle: (_, _) => throw new InvalidOperationException("no target"));

        var pixels = rig.Render(playfield, frame, null);
        rig.Save("Performance-plain-title-720.png");

        // The gold title's ink is about rows 249 to 283; the swoosh below starts at 276.
        var rows = Enumerable.Range(234, 41)
            .Where(y => Enumerable.Range(1040, 216).Any(x => Near(Rig.At(pixels, x, y), NeonPalette.Gold)))
            .ToList();
        Assert.InRange(rows.First(), 247, 257);
        Assert.InRange(rows.Last(), 268, 274);
    }

    [GraphicsFact]
    public void ChartVideo_ShouldShowOverTheSkyAndUnderTheLanes()
    {
        using var rig = new Rig();
        var (playfield, chart, frame) = rig.MockupMoment();

        var still = rig.Render(playfield, frame, chart);
        var video = rig.Render(playfield, frame, chart, videoColour: Color.Lime);
        playfield.Dispose();

        // Through the left column's shade the video shows; on the lane floor it does not.
        Assert.True(Rig.At(video, 8, 8).G > Rig.At(still, 8, 8).G + 40);
        Assert.Equal(Rig.At(still, 430, 100), Rig.At(video, 430, 100));
    }

    [GraphicsFact]
    public void DeviceReset_ShouldReplaceTheTitleTexture()
    {
        using var rig = new Rig();
        var playfield = rig.Create();
        var first = TitleTarget(playfield);

        rig.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        playfield.Update(0.016, false);
        var second = TitleTarget(playfield);

        Assert.True(first.IsDisposed);
        Assert.False(second.IsDisposed);
        playfield.Dispose();
        Assert.True(second.IsDisposed);
        Assert.Empty(rig.Log);
    }

    [GraphicsFact]
    public void Words_WithALostLetteringPicture_ShouldBeWritten()
    {
        using var rig = new Rig();
        var frame = new PerformanceFrameState();
        var sheet = rig.Resources.LoadTexture(TexturePath.NeonPlayJudgements);
        var playfield = rig.Create();
        var none = rig.Render(playfield, frame, null);
        int[] lanes = { 1, 3, 5, 7, 9 };
        for (int i = 0; i < lanes.Length; i++)
            playfield.OnJudgement(Judged(lanes[i], (JudgementType)i), frame, false);
        // The pads go back; the words are still at rest.
        playfield.Update(0.2, true);
        var pictured = rig.Render(playfield, frame, null);
        rig.Save("Performance-words-rest-720.png");

        sheet.Texture!.Dispose();
        var written = rig.Render(playfield, frame, null);
        rig.Save("Performance-words-written-rest-720.png");

        foreach (var lane in lanes)
        {
            var box = PerformanceNeonLayout.WordBounds(lane, 1f);
            Assert.NotEqual(Crop(none, box), Crop(written, box));
            Assert.NotEqual(Crop(pictured, box), Crop(written, box));
        }

        // Fresh words are opaque: each is written in its judgment's colour.
        for (int i = 0; i < lanes.Length; i++)
            playfield.OnJudgement(Judged(lanes[i], (JudgementType)i), frame, false);
        var fresh = rig.Render(playfield, frame, null);
        for (int i = 0; i < lanes.Length; i++)
        {
            var colour = PerformanceNeonLayout.WordColour((JudgementType)i);
            Assert.Contains(
                Crop(fresh, PerformanceNeonLayout.WordBounds(lanes[i], 1.25f)), pixel => Near(pixel, colour));
        }
        playfield.Dispose();
        sheet.RemoveReference();
    }

    [GraphicsFact]
    public void Words_AtTheirLargest_ShouldDrawWithAndWithoutTheLetteringPicture()
    {
        using var rig = new Rig();
        var frame = new PerformanceFrameState();
        var sheet = rig.Resources.LoadTexture(TexturePath.NeonPlayJudgements);
        var playfield = rig.Create();
        var none = rig.Render(playfield, frame, null);
        for (int i = 0; i < 5; i++)
            playfield.OnJudgement(Judged(1 + i * 2, (JudgementType)i), frame, false);
        var pictured = rig.Render(playfield, frame, null);
        rig.Save("Performance-words-largest-720.png");
        sheet.Texture!.Dispose();
        var written = rig.Render(playfield, frame, null);
        rig.Save("Performance-words-written-largest-720.png");

        var box = PerformanceNeonLayout.WordBounds(1, 1.25f);
        Assert.NotEqual(Crop(none, box), Crop(pictured, box));
        Assert.NotEqual(Crop(none, box), Crop(written, box));
        playfield.Dispose();
        sheet.RemoveReference();
    }

    [GraphicsFact]
    public void EveryLane_ShouldDrawItsBurstWordAndTimingNumber()
    {
        using var rig = new Rig();
        var frame = new PerformanceFrameState();
        var first = rig.Create();
        var none = rig.Render(first, frame, null);
        first.Dispose();

        for (int lane = 0; lane < 10; lane++)
        {
            var playfield = rig.Create();
            playfield.OnJudgement(
                new JudgementEvent(1, lane, lane % 2 == 0 ? -117 : 34, JudgementType.Great, Channels[lane]), frame,
                true);
            playfield.Update(0.06, true);
            var pixels = rig.Render(playfield, frame, null);
            rig.Save($"Performance-lane-{lane}-720.png");

            int x = PerformanceNeonLayout.Geometry.CentreX(lane);
            var spark = new Rectangle(x - 10, 571, 20, 20);
            Assert.NotEqual(Crop(none, spark), Crop(pixels, spark));
            var word = PerformanceNeonLayout.WordBounds(lane, 1f);
            Assert.NotEqual(Crop(none, word), Crop(pixels, word));
            var number = new Rectangle(
                x - 8, PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextCenterY(lane) + 15, 16, 12);
            Assert.NotEqual(Crop(none, number), Crop(pixels, number));
            playfield.Dispose();
        }
    }

    [GraphicsFact]
    public void ExtremeValues_ShouldDrawWithTheSongTextsAndCountsAtTheirWidest()
    {
        using var rig = new Rig();
        var playfield = rig.Create(
            "とても長い曲名のテスト：銀河を駆ける流星群のアンセム (Extended Celestial Mix)",
            "Signal Coast featuring The Very Long Named Orchestra of the Northern Sky",
            "ULTIMATE EXTENDED MASTER PLUS", level: 999, config: new ConfigData { ScrollSpeed = 2000 });
        var frame = new PerformanceFrameState
        {
            Score = 9_999_999,
            Combo = 9999,
            MaxCombo = 9999,
            Life = 1f,
            Achievement = 100,
            StatusPerfectCount = 9999,
            StatusGreatCount = 9999,
            StatusGoodCount = 9999,
            StatusPoorCount = 9999,
            StatusMissCount = 9999,
            FastCount = 9999,
            SlowCount = 9999,
            Progress = 1f,
            ElapsedMs = 5_999_000,
            TotalMs = 5_999_000,
            Position = new ChartPosition(999, 999, 999, 999, 100)
        };
        for (int lane = 0; lane < 10; lane++)
        {
            playfield.OnJudgement(
                new JudgementEvent(lane, lane, -117, JudgementType.Perfect, Channels[lane]), frame, true);
        }

        var pixels = rig.Render(playfield, frame, null);
        rig.Save("Performance-extremes-720.png");

        Assert.NotEqual(Color.Black, Rig.At(pixels, 140, 152));
        playfield.Dispose();
    }

    private static readonly int[] Channels = { 0x1A, 0x11, 0x1B, 0x12, 0x14, 0x13, 0x15, 0x17, 0x16, 0x19 };

    private static JudgementEvent Judged(int lane, JudgementType type) => new(1, lane, 0, type, Channels[lane]);

    private static bool Near(Color a, Color b) =>
        Math.Abs(a.R - b.R) <= 12 && Math.Abs(a.G - b.G) <= 12 && Math.Abs(a.B - b.B) <= 12;

    private static Color[] Crop(Color[] frame, Rectangle area) => Enumerable
        .Range(area.Top, area.Height)
        .SelectMany(y => frame.Skip(y * 1280 + area.Left).Take(area.Width))
        .ToArray();

    private static RenderTarget2D TitleTarget(NeonLanesPlayfield playfield) =>
        GetPrivateField<RenderTarget2D>(
            GetPrivateField<NeonGradientText>(
                GetPrivateField<NeonLanesHud>(playfield, "_hud")!, "_titleText")!, "_target")!;

    // The game's device and its bundled skin and fonts.
    private sealed class Rig : IDisposable
    {
        private readonly Microsoft.Xna.Framework.Game _game = new();
        private readonly ContentManager _contentManager;

        public Rig()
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
        private ILogger Logger { get; }

        public NeonLanesPlayfield Create(
            string title = "Solar Veil", string artist = "Signal Coast", string difficulty = "extreme",
            int level = 735, ConfigData? config = null,
            Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle = null)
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
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = title,
                DatabaseSong = song,
                DatabaseChart = chart,
                ExistingCharts = new[] { chart }
            };
            config ??= new ConfigData();
            return NeonLanesPlayfield.TryCreate(
                    Resources, Device, Graphics.Object, node, 0, config,
                    config.ShowCombo, config.AutoPlayLanes, Logger, renderTitle)
                ?? throw new InvalidOperationException("The bundled skin gave no gameplay screen.");
        }

        /// <summary>The moment of the mockup, with its notes where the mockup has them.</summary>
        public (NeonLanesPlayfield, ChartManager, PerformanceFrameState) MockupMoment()
        {
            var playfield = Create();
            double speed = LaneScroll.PixelsPerMs(ScrollSpeedRange.Default);
            double At(int y) => SongMs + (581 - y) / speed;

            var parsed = new ParsedChart("solar.dtx") { Bpm = 176, DurationMs = TotalMs };
            var chips = new (int Lane, int[] Rows)[]
            {
                (1, new[] { 26, 65, 104, 182, 221, 260, 338, 376, 572 }), (2, new[] { 182 }),
                (3, new[] { 143, 299, 455 }), (4, new[] { 533 }), (5, new[] { 65, 221, 377, 416, 533 }),
                (6, new[] { 494 }), (7, new[] { 416 }), (8, new[] { 299 })
            };
            int id = 0;
            foreach (var (lane, rows) in chips)
            {
                foreach (var y in rows)
                {
                    parsed.Notes.Add(new Note
                    {
                        Id = ++id,
                        LaneIndex = lane,
                        TimeMs = At(y),
                        Channel = Channels[lane]
                    });
                }
            }
            foreach (var y in new[] { 531, 375, 219, 63 })
                parsed.MeasureLines.Add(new MeasureLine { Bar = 0, TimeMs = At(y) });

            // The strip's sections as the mockup shows them: widths, and the blue ones.
            int[] widths =
            {
                4, 12, 16, 12, 6, 5, 5, 11, 16, 16, 9, 8, 14, 13, 7, 5, 5, 9, 16, 18, 13, 5, 11, 12, 8, 5, 7, 6,
                14, 18, 17, 9, 7, 11, 8, 5, 8, 5, 11, 17, 19, 13, 5, 9, 8, 5, 9, 8, 7, 15, 19, 16, 9, 6, 8, 4, 9,
                11, 5, 11, 18, 18, 12, 5
            };
            int[] blue = { 6, 21, 22, 32 };
            var missed = new HashSet<double>();
            for (int section = 0; section < widths.Length; section++)
            {
                // Lane -1 counts for the strip and is never drawn as a chip.
                double middle = (section + 0.5) * TotalMs / 64;
                int count = (int)Math.Ceiling((widths[section] / 2 - 1) * 2.5);
                for (int i = 0; i < Math.Max(1, count); i++)
                    parsed.Notes.Add(new Note { Id = ++id, LaneIndex = -1, TimeMs = middle + i });
                if (blue.Contains(section))
                    missed.Add(middle);
            }
            var chart = new ChartManager(parsed);

            var frame = new PerformanceFrameState
            {
                Score = 610_700,
                Combo = 403,
                MaxCombo = 403,
                Life = 0.92f,
                Achievement = 52.47,
                StatusPerfectCount = 649,
                StatusGreatCount = 29,
                StatusGoodCount = 6,
                StatusPoorCount = 2,
                StatusMissCount = 1,
                FastCount = 12,
                SlowCount = 9,
                Progress = (float)(SongMs / TotalMs),
                ElapsedMs = SongMs,
                TotalMs = TotalMs,
                Position = new ChartPosition(176, 176, 97, 163, 100)
            };

            Render(playfield, frame, chart);
            foreach (var note in chart.AllNotes.Where(n => n.LaneIndex < 0 && n.TimeMs < SongMs))
            {
                if (!missed.Any(middle => Math.Abs(note.TimeMs - middle) < 100))
                    playfield.OnJudgement(new JudgementEvent(note.Id, 0, 0, JudgementType.Perfect), frame, false);
            }
            playfield.Update(5.0, true);
            playfield.Effects.ClearAll();

            playfield.Effects.SuppressSpawnForTesting = true;
            playfield.OnJudgement(Judged(1, JudgementType.Perfect), frame, false);
            playfield.Effects.SuppressSpawnForTesting = false;
            playfield.Update(0.15, true);
            playfield.OnJudgement(Judged(3, JudgementType.Perfect), frame, false);
            playfield.OnJudgement(Judged(9, JudgementType.Perfect), frame, false);
            playfield.Update(0.06, true);
            playfield.Update(0.07, true);
            playfield.Update(0.05, false);
            return (playfield, chart, frame);
        }

        /// <summary>One frame in the stage's draw order.</summary>
        public Color[] Render(
            NeonLanesPlayfield playfield, PerformanceFrameState frame, ChartManager? chart,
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
    }
}
