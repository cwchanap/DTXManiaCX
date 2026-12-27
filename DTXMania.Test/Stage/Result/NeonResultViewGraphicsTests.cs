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
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Result;

/// <summary>
/// The CX Neon results screen (DTXCX-92) drawn on a real device with the bundled skin.
/// With <c>DTXMANIACX_NEON_RESULT_FRAMES</c> set to a folder, the five mockup states are
/// also saved there as PNG files (<c>DTXMANIACX_NEON_RESULT_JACKET</c>: their jacket).
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonResultViewGraphicsTests
{
    private const string FramesVariable = "DTXMANIACX_NEON_RESULT_FRAMES";
    private const string JacketVariable = "DTXMANIACX_NEON_RESULT_JACKET";

    /// <summary>A run of the mockup: judgments are PERFECT, GREAT, GOOD, POOR and MISS.</summary>
    private sealed record Run(
        string Name, int[] Judgments, int MaxCombo, int Score, bool Record, bool Clear, int Fast, int Slow,
        ResultSaveState Save, bool Stored = false);

    private static readonly Run[] MockupRuns =
    {
        new("S", new[] { 1086, 66, 24, 6, 4 }, 850, 965_820, true, true, 95, 71, ResultSaveState.Saved),
        new("SS", new[] { 1177, 9, 0, 0, 0 }, 1186, 999_241, true, true, 14, 10, ResultSaveState.Saved),
        new("A", new[] { 956, 115, 73, 21, 21 }, 404, 873_450, false, true, 170, 119, ResultSaveState.Saved),
        new("Failed", new[] { 355, 90, 63, 54, 92 }, 58, 382_160, false, false, 121, 133, ResultSaveState.Saved),
        new("SaveError", new[] { 1086, 66, 24, 6, 4 }, 850, 965_820, true, true, 95, 71, ResultSaveState.Failed),
        new("RefreshError", new[] { 1086, 66, 24, 6, 4 }, 850, 965_820, true, true, 95, 71, ResultSaveState.Failed, Stored: true)
    };

    [GraphicsFact]
    public void Draw_EveryMockupState_ShouldLeaveNoBatchTargetOrDeviceStateBehind()
    {
        using var rig = new Rig();
        var folder = Environment.GetEnvironmentVariable(FramesVariable);
        var jacket = Environment.GetEnvironmentVariable(JacketVariable);
        var scissor = new Rectangle(3, 5, 7, 11);

        foreach (var run in MockupRuns)
        {
            var view = rig.CreateView(Content(run, jacket));
            view.Update(0.0, Revealed(), run.Save, run.Stored);
            rig.Device.SetRenderTarget(rig.Frame);
            rig.Device.ScissorRectangle = scissor;

            view.Draw(rig.Batch);

            Assert.Same(rig.Frame, Assert.Single(rig.Device.GetRenderTargets()).RenderTarget);
            Assert.Equal(scissor, rig.Device.ScissorRectangle);
            // SpriteBatch leaves its own state behind, as on every screen; the clip must not stay.
            Assert.False(rig.Device.RasterizerState.ScissorTestEnable);
            // Begin throws when the view left a batch open.
            rig.Batch.Begin();
            rig.Batch.End();
            rig.Device.SetRenderTarget(null);

            var pixels = rig.FramePixels();
            Assert.NotEqual(rig.Sky(900, 270), Rig.At(pixels, 900, 270));
            Assert.NotEqual(rig.Sky(277, 260), Rig.At(pixels, 277, 260));
            if (!string.IsNullOrEmpty(folder))
                rig.Save(Path.Combine(folder, $"Results-{run.Name}-720.png"));
            view.Release();
        }
    }

    [GraphicsFact]
    public void NoticeSlot_ShouldShowTheSaveAsItStands()
    {
        using var rig = new Rig();
        var view = rig.CreateView(Content(MockupRuns[0], null));
        var reveal = Revealed();
        // Below the score; and left of the error banner, where only the retry hint can be.
        var slot = new Rectangle(0, 575, 555, 70);
        var hintStart = new Rectangle(40, 630, 60, 16);

        // No time passes, so the rays stand still and only the notice can differ.
        Color[] Frame(ResultSaveState save, bool stored = false)
        {
            view.Update(0.0, reveal, save, stored);
            return rig.Draw(view);
        }

        var none = Frame(ResultSaveState.NotStarted);
        var saving = Frame(ResultSaveState.Saving);
        var failed = Frame(ResultSaveState.Failed);
        var refreshFailed = Frame(ResultSaveState.Failed, stored: true);
        var record = Frame(ResultSaveState.Saved);
        view.Release();

        var slots = new[] { none, saving, failed, refreshFailed, record }.Select(frame => Crop(frame, slot)).ToList();
        for (int i = 0; i < slots.Count; i++)
        {
            for (int j = i + 1; j < slots.Count; j++)
                Assert.False(slots[i].SequenceEqual(slots[j]), $"notices {i} and {j} look the same");
        }
        Assert.NotEqual(Crop(none, hintStart), Crop(failed, hintStart));
        Assert.Equal(Crop(none, hintStart), Crop(saving, hintStart));
        Assert.Equal(Crop(none, hintStart), Crop(record, hintStart));

        // Only while a cymbal hit retries, the footer hides the song list icon after them.
        var songList = ResultNeonLayout.Footer.Icons.Single(icon => icon.Icon == NeonIcon.AllSongs).Bounds;
        Assert.NotEqual(Crop(none, songList), Crop(failed, songList));
        Assert.Equal(Crop(failed, songList), Crop(refreshFailed, songList));
        Assert.Equal(Crop(none, songList), Crop(saving, songList));
        Assert.Equal(Crop(none, songList), Crop(record, songList));
    }

    [GraphicsFact]
    public void Entrance_ShouldShowTheBadgeThenTheRestAndHaveSkyHeaderAndFooterFromTheStart()
    {
        using var rig = new Rig();
        var content = Content(MockupRuns[0], null);
        var view = rig.CreateView(content);
        // The same run with another lettering and score.
        var other = rig.CreateView(content with { OutcomeTexture = TexturePath.NeonResultFailed, Score = "1" });
        var reveal = new ResultRevealState();

        Color[] Frame(NeonResultView shown)
        {
            shown.Update(0.0, reveal, ResultSaveState.Saved);
            return rig.Draw(shown);
        }

        var start = Frame(view);
        reveal.Update(ResultRevealState.RankRevealSeconds);
        var badge = Frame(view);
        var otherBadge = Frame(other);
        reveal.Complete();
        var done = Frame(view);
        var otherDone = Frame(other);
        view.Release();
        other.Release();

        // Rays and badge in the left column; jacket, title, rows, facts and timing on the right.
        var left = new[] { new Point(277, 260), new Point(40, 200) };
        var right = new[]
        {
            new Point(614, 149), new Point(720, 132), new Point(900, 270), new Point(900, 567),
            new Point(700, 629)
        };
        Assert.All(left.Concat(right), p => Assert.Equal(rig.Sky(p.X, p.Y), Rig.At(start, p.X, p.Y)));
        Assert.All(left, p => Assert.NotEqual(rig.Sky(p.X, p.Y), Rig.At(badge, p.X, p.Y)));
        Assert.All(right, p => Assert.Equal(rig.Sky(p.X, p.Y), Rig.At(badge, p.X, p.Y)));
        Assert.All(right, p => Assert.NotEqual(rig.Sky(p.X, p.Y), Rig.At(done, p.X, p.Y)));
        // Lettering and score come with the right side.
        Assert.Equal(badge, otherBadge);
        Assert.NotEqual(done, otherDone);
        foreach (var p in new[] { new Point(30, 30), new Point(30, 710) })
        {
            Assert.NotEqual(rig.Sky(p.X, p.Y), Rig.At(start, p.X, p.Y));
            Assert.Equal(Rig.At(start, p.X, p.Y), Rig.At(done, p.X, p.Y));
        }
    }

    [GraphicsFact]
    public void Rays_ShouldKeepTurningAfterTheRevealAndStayInTheLeftColumn()
    {
        using var rig = new Rig();
        var view = rig.CreateView(Content(MockupRuns[0], null));
        var reveal = Revealed();

        view.Update(2.0, reveal, ResultSaveState.Saved);
        var first = rig.Draw(view);
        view.Update(5.0, reveal, ResultSaveState.Saved);
        var later = rig.Draw(view);
        view.Release();

        var changed = new List<Point>();
        for (int y = 0; y < 720; y++)
        {
            for (int x = 0; x < 1280; x++)
            {
                if (Rig.At(first, x, y) != Rig.At(later, x, y))
                    changed.Add(new Point(x, y));
            }
        }
        Assert.NotEmpty(changed);
        Assert.All(changed, p => Assert.True(ResultNeonLayout.Rays.Clip.Contains(p), $"{p} is outside the rays"));
    }

    [GraphicsFact]
    public void Jacket_ShouldDrawThePlaceholderOrEvenA1x1Picture()
    {
        using var rig = new Rig();
        var folder = Directory.CreateTempSubdirectory("dtx-result-jacket-").FullName;
        try
        {
            var path = Path.Combine(folder, "tiny.png");
            using (var tiny = new Texture2D(rig.Device, 1, 1))
            {
                tiny.SetData(new[] { Color.Lime });
                using var stream = File.Create(path);
                tiny.SaveAsPng(stream, 1, 1);
            }
            var centre = ResultNeonLayout.Jacket.Center.ToPoint();

            var shown = rig.CreateView(Content(MockupRuns[0], path));
            shown.Update(0.0, Revealed(), ResultSaveState.Saved);
            var picture = rig.Draw(shown);
            shown.Release();
            var none = rig.CreateView(
                Content(MockupRuns[0], null) with { JacketPaths = new[] { Path.Combine(folder, "gone.png") } });
            none.Update(0.0, Revealed(), ResultSaveState.Saved);
            var placeholder = rig.Draw(none);
            none.Release();

            Assert.Equal(Color.Lime, Rig.At(picture, centre.X, centre.Y));
            Assert.Equal(ResultNeonLayout.Jacket.PlaceholderColor, Rig.At(placeholder, centre.X, centre.Y));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [GraphicsFact]
    public void DeviceReset_ShouldReplaceTheTextTexturesAndReleaseShouldDisposeThem()
    {
        using var rig = new Rig();
        var view = rig.CreateView(Content(MockupRuns[0], null));
        view.Update(0.0, Revealed(), ResultSaveState.Saved);
        var title = Target(view, "_titleText");
        var score = Target(view, "_scoreText");

        rig.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        view.Update(0.1, Revealed(), ResultSaveState.Saved);

        var newTitle = Target(view, "_titleText");
        var newScore = Target(view, "_scoreText");
        Assert.True(title.IsDisposed && score.IsDisposed);
        Assert.False(newTitle.IsDisposed || newScore.IsDisposed);
        var textBatch = GetPrivateField<SpriteBatch>(view, "_textBatch")!;
        // The state the canvas clips the rays with is made by the first draw.
        rig.Draw(view);
        var clip = GetPrivateField<RasterizerState>(GetPrivateField<NeonCanvas>(view, "_canvas")!, "_scissor")!;

        view.Release();

        Assert.True(newTitle.IsDisposed && newScore.IsDisposed && textBatch.IsDisposed);
        Assert.True(clip.IsDisposed);
        rig.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
    }

    [GraphicsFact]
    public void Update_WhenTheScoreFailsAfterTheTitleWasMade_ShouldDisposeTheTitle()
    {
        using var rig = new Rig();
        var written = new List<RenderTarget2D>();
        var skin = new NeonSkinMock { Device = rig.Device };
        skin.OnDrawString = () =>
            written.Add((RenderTarget2D)rig.Device.GetRenderTargets().Single().RenderTarget);
        skin.OnMeasureText = text =>
        {
            if (text == "965,820")
                throw new InvalidOperationException("score failed");
        };
        var view = NeonResultView.TryCreate(
            skin.Resources.Object, rig.Device, skin.Graphics.Object, Content(MockupRuns[0], null))!;

        Assert.Throws<InvalidOperationException>(
            () => view.Update(0.0, Revealed(), ResultSaveState.Saved));

        Assert.NotEmpty(written);
        Assert.All(written, target => Assert.True(target.IsDisposed));
        Assert.Null(GetPrivateField<NeonGradientText>(view, "_titleText"));
        view.Release();
        skin.AssertNothingHeld();
    }

    private static Color[] Crop(Color[] frame, Rectangle area) => Enumerable
        .Range(area.Top, area.Height)
        .SelectMany(y => frame.Skip(y * 1280 + area.Left).Take(area.Width))
        .ToArray();

    private static RenderTarget2D Target(NeonResultView view, string field) =>
        GetPrivateField<RenderTarget2D>(GetPrivateField<NeonGradientText>(view, field)!, "_target")!;

    private static ResultRevealState Revealed()
    {
        var reveal = new ResultRevealState();
        reveal.Complete();
        return reveal;
    }

    // The data a finished run of the mockup's chart gives the screen.
    private static NeonResultContent Content(Run run, string? jacket)
    {
        const int notes = 1186;
        const int level = 735;
        var chart = new SongChart
        {
            Id = 1,
            FilePath = Path.Combine(Path.GetTempPath(), "solar.dtx"),
            PreviewImage = jacket!,
            HasDrumChart = true,
            DrumLevel = level,
            DifficultyLevel = 3,
            DifficultyLabel = "extreme",
            DrumNoteCount = notes
        };
        var song = new SongEntity
        {
            Title = "Solar Veil",
            Artist = "Signal Coast",
            Charts = new List<SongChart> { chart }
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = song.Title,
            DatabaseSong = song,
            DatabaseChart = chart
        };
        // The mockup's rate is (85 Perfect + 35 Great + 15 combo) of the notes, and its skill that
        // rate at the chart's level.
        double rate = (85.0 * run.Judgments[0] + 35.0 * run.Judgments[1] + 15.0 * run.MaxCombo) / notes;
        var summary = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            CompletionReason = run.Clear ? CompletionReason.SongComplete : CompletionReason.PlayerFailed,
            ClearFlag = run.Clear,
            Score = run.Score,
            MaxCombo = run.MaxCombo,
            TotalNotes = notes,
            PerfectCount = run.Judgments[0],
            GreatCount = run.Judgments[1],
            GoodCount = run.Judgments[2],
            PoorCount = run.Judgments[3],
            MissCount = run.Judgments[4],
            PlayingSkill = rate,
            GameSkill = rate * (level / 100.0) * 0.2,
            AverageHitTimingMs = -2.0,
            FastCount = run.Fast,
            SlowCount = run.Slow
        };
        var previous = run.Record
            ? new SongScore { ChartId = 1, Instrument = EInstrumentPart.DRUMS, BestScore = 1, PlayCount = 1 }
            : null;
        var model = ResultScreenModel.Create(summary, node, 0, chart, previous);
        return NeonResultContent.Create(model, chart, "HAPADONA");
    }

    // The game's device and its bundled skin and fonts.
    private sealed class Rig : IDisposable
    {
        private readonly Microsoft.Xna.Framework.Game _game = new();
        private readonly ContentManager _contentManager;
        private readonly ResourceManager _resources;
        private readonly Color[] _sky = new Color[1280 * 720];

        public Rig()
        {
            _ = new GraphicsDeviceManager(_game);
            _game.RunOneFrame();
            _contentManager = new ContentManager(
                _game.Services, Path.Combine(AppContext.BaseDirectory, "Content"));
            ManagedFont.ResetFontFactoryForTesting();
            ManagedFont.InitializeFontFactory(_contentManager);
            _resources = new ResourceManager(Device);
            Batch = new SpriteBatch(Device);
            Frame = new RenderTarget2D(Device, 1280, 720);
            var sky = _resources.LoadTexture(TexturePath.NeonBackground);
            sky.Texture!.GetData(_sky);
            sky.RemoveReference();
        }

        public GraphicsDevice Device => _game.GraphicsDevice;
        public SpriteBatch Batch { get; }
        public RenderTarget2D Frame { get; }
        public Mock<IGraphicsManager> Graphics { get; } = new();

        public NeonResultView CreateView(NeonResultContent content) =>
            NeonResultView.TryCreate(_resources, Device, Graphics.Object, content)
            ?? throw new InvalidOperationException("The bundled skin gave no results view.");

        public Color Sky(int x, int y) => At(_sky, x, y);

        public static Color At(Color[] pixels, int x, int y) => pixels[y * 1280 + x];

        public Color[] Draw(NeonResultView view)
        {
            Device.SetRenderTarget(Frame);
            view.Draw(Batch);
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
            _resources.Dispose();
            _contentManager.Dispose();
            ManagedFont.ResetFontFactoryForTesting();
            _game.Dispose();
        }
    }
}
