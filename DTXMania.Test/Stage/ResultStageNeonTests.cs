#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The results stage on a CX Neon skin (DTXCX-92) through a real activation and
/// deactivation without a graphics device: the view opt-in and fallback, the jacket, the
/// save state the view follows, and the unchanged input, sounds, telemetry and screenshot.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ResultStageNeonTests
{
    private const string Unavailable = "CX Neon results screen unavailable";
    // Built with the platform's separators, as the model reads the folder back from the chart path.
    private static readonly string SongFolder = Path.Combine(Path.GetTempPath(), "solar");
    private static readonly string SongPicture = Path.Combine(SongFolder, "jacket.png");

    public static IEnumerable<object[]> EveryResultFile() =>
        NeonSkinMock.ResultArtFiles().Select(path => new object[] { path });

    // The faces the layout is measured in, each at its own baked size.
    public static IEnumerable<object[]> EveryLayoutFont() => new[]
    {
        new object[] { "PermanentMarker", 62 },
        new object[] { "Kanit-Medium", 19 },
        new object[] { "Kanit-Medium", 13 },
        new object[] { "Kanit-Bold", 11 },
        new object[] { "Kanit-Bold", 13 },
        new object[] { "Kanit-Bold", 15 },
        new object[] { "Kanit-Black", 19 },
        new object[] { "Kanit-Black", 17 },
        new object[] { "Oxanium", 15 },
        new object[] { "Oxanium", 23 },
        new object[] { "Oxanium", 63 },
        new object[] { "Tomorrow", 16 }
    };

    // Those and the CJK fallbacks, which a skin may have in any size.
    public static IEnumerable<object[]> EveryRequiredFont() => EveryLayoutFont().Concat(new[]
    {
        new object[] { "BIZUDPGothic", 14 },
        new object[] { "NotoSerifJP", 24 }
    });

    [Fact]
    public void Activate_OnNeonTheme_ShouldUseTheViewAndLoadNothingClassic()
    {
        using var screen = new Screen();

        screen.Activate(Run());
        screen.Stage.Update(0.1);
        screen.Draw();

        var view = screen.View!;
        Assert.NotNull(view);
        Assert.Equal(new[] { "neon" }, screen.Stage.DrawEvents);
        Assert.Equal((0, 0), (screen.Stage.ClassicFonts, screen.Stage.Renderers));
        Assert.Null(screen.Field<ITexture>("_whitePixelResource"));
        Assert.Null(screen.Field<ResultScreenRenderer>("_resultRenderer"));
        screen.VerifyNoClassicBackground();
        screen.Skin.Resources.Verify(r => r.CreateTextureFromColor(It.IsAny<Color>()), Times.Once);
        Assert.Empty(screen.Log);

        screen.Stage.Deactivate();

        Assert.Null(screen.View);
        Assert.True(GetPrivateField<bool>(view, "_released"));
        screen.Skin.White!.Verify(t => t.RemoveReference(), Times.Once);
        screen.Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_ShouldHandTheViewThePlayedChartAndTheSkinsPlayerName()
    {
        using var screen = new Screen(playerName: "HAPADONA");

        screen.Activate(Run());

        var content = GetPrivateField<NeonResultContent>(screen.View!, "_content")!;
        Assert.Equal((true, "7.35", "HAPADONA"), (content.HasChart, content.Level, content.PlayerName));
    }

    [Fact]
    public void Activate_OnClassicTheme_ShouldNotAskForTheNeonView()
    {
        using var screen = new Screen(neon: false);

        screen.Activate(Run());
        screen.Draw();

        Assert.Null(screen.View);
        Assert.Equal(1, screen.Stage.Renderers);
        Assert.Equal(new[] { "begin", "background", "end" }, screen.Stage.DrawEvents);
        screen.Skin.Resources.Verify(
            r => r.TryLoadTexture(TexturePath.NeonResultHeader, out It.Ref<ITexture>.IsAny), Times.Never);
        Assert.Empty(screen.Log);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Theory]
    [MemberData(nameof(EveryResultFile))]
    public void Activate_WhenAResultFileIsMissing_ShouldDrawClassicAndHoldNothingOfTheView(string missing)
    {
        using var screen = new Screen(new NeonSkinMock { Missing = missing });

        screen.Activate(Run());

        screen.AssertClassicFallback();
    }

    // One file: each file's absence is covered above, and a throwing load takes one path for all.
    [Fact]
    public void Activate_WhenAResultFileThrowsOnLoad_ShouldDrawClassicAndHoldNothingOfTheView()
    {
        using var screen = new Screen(new NeonSkinMock { ThrowingTexture = TexturePath.NeonResultHeader });

        screen.Activate(Run());

        screen.AssertClassicFallback();
    }

    [Theory]
    [MemberData(nameof(EveryRequiredFont))]
    public void Activate_WhenAFontIsMissing_ShouldDrawClassicAndHoldNothingOfTheView(string family, int size)
    {
        using var screen = new Screen(new NeonSkinMock { MissingFont = (family, size) });

        screen.Activate(Run());

        screen.AssertClassicFallback();
    }

    [Theory]
    [MemberData(nameof(EveryLayoutFont))]
    public void Activate_WhenAFontHasAnotherSize_ShouldDrawClassicAndHoldNothingOfTheView(string family, int size)
    {
        using var screen = new Screen(new NeonSkinMock
        {
            FontSize = (loaded, requested) => loaded == family && requested == size ? requested + 1 : requested
        });

        screen.Activate(Run());

        screen.AssertClassicFallback();
    }

    [Theory]
    [InlineData(InputCommandType.Activate)]
    [InlineData(InputCommandType.Back)]
    public void Input_WithTheViewActive_ShouldSkipTheEntranceThenLeave(InputCommandType command)
    {
        using var screen = new Screen();
        screen.Activate(Run());

        screen.Press(command);

        Assert.True(screen.Reveal.IsComplete);
        screen.Stages.VerifyNoOtherCalls();
        Assert.Equal(0, screen.Marks);
        screen.SoundOf(SoundPath.NewRecord).Verify(s => s.Play(), Times.Once);

        screen.Press(command);

        screen.Stages.Verify(
            s => s.ChangeStage(StageType.SongSelect, It.Is<IStageTransition>(t => t is DTXManiaFadeTransition)),
            Times.Once);
        Assert.Equal(1, screen.Marks);
        Assert.NotNull(screen.View);
    }

    [Fact]
    public void Input_WhileSaving_ShouldSkipTheEntranceButNotLeave()
    {
        using var screen = new Screen();
        var save = screen.PendingSave();
        screen.Activate(Run());

        screen.Press(InputCommandType.Activate);
        screen.Press(InputCommandType.Activate);
        screen.Press(InputCommandType.Back);

        Assert.True(screen.Reveal.IsComplete);
        screen.Stages.VerifyNoOtherCalls();

        save.SetResult(ScoreSaveResult.Saved(1));
        screen.Stage.Update(0.1);
        screen.Press(InputCommandType.Activate);

        screen.Stages.Verify(
            s => s.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()), Times.Once);
    }

    [Fact]
    public void Input_AfterAFailedSave_ShouldRetryOnActivateAndLeaveOnBack()
    {
        using var screen = new Screen();
        screen.Stage.Saves.Enqueue(Task.FromResult(ScoreSaveResult.Failed("database busy")));
        var retry = screen.PendingSave();
        screen.Activate(Run());
        screen.Press(InputCommandType.Activate);
        Assert.Equal(NeonResultNotice.SaveError, screen.Notice);
        Assert.True(screen.View!.CymbalsRetry);

        screen.Press(InputCommandType.Activate);

        Assert.Equal(2, screen.Stage.SaveCalls);
        Assert.Equal(NeonResultNotice.Saving, screen.Notice);
        screen.Stages.VerifyNoOtherCalls();

        Assert.False(screen.View!.CymbalsRetry);

        retry.SetResult(ScoreSaveResult.Failed("still busy"));
        screen.Stage.Update(0.1);
        screen.Press(InputCommandType.Back);

        screen.Stages.Verify(
            s => s.ChangeStage(StageType.SongSelect, It.IsAny<IStageTransition>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SoundsAndTelemetry_ShouldBeTheSameOnBothLayouts(bool neon)
    {
        using var screen = new Screen(neon: neon);
        var save = screen.PendingSave();

        screen.Activate(Run());

        var telemetry = screen.Telemetry();
        Assert.Equal(SoundPath.FullCombo, telemetry.ResultSoundPath);
        Assert.Equal((true, false, "Saving"),
            (telemetry.NewRecord, telemetry.NewRecordSoundStarted, telemetry.ScoreSaveStatus));
        screen.SoundOf(SoundPath.FullCombo).Verify(s => s.Play(), Times.Once);
        screen.SoundOf(SoundPath.NewRecord).Verify(s => s.Play(), Times.Never);

        screen.Stage.Update(2.0);
        screen.Stage.Update(0.1);
        save.SetResult(ScoreSaveResult.Saved(1));
        screen.Stage.Update(0.1);

        telemetry = screen.Telemetry();
        Assert.Equal((true, true, "Saved"),
            (telemetry.NewRecord, telemetry.NewRecordSoundStarted, telemetry.ScoreSaveStatus));
        screen.SoundOf(SoundPath.FullCombo).Verify(s => s.Play(), Times.Once);
        screen.SoundOf(SoundPath.NewRecord).Verify(s => s.Play(), Times.Once);
    }

    [Fact]
    public void Screenshot_WithTheViewActive_ShouldBeTakenOnceWhenFullyRevealed()
    {
        using var screen = new Screen();
        screen.Activate(Run());

        screen.Draw();
        Assert.Equal(0, screen.Stage.Captures);

        screen.Press(InputCommandType.Activate);
        screen.Draw();
        screen.Draw();

        Assert.Equal(1, screen.Stage.Captures);
        Assert.Equal(new[] { "neon", "neon", "neon" }, screen.Stage.DrawEvents);
    }

    [Theory]
    [InlineData(true, true, "NewRecord")]
    [InlineData(true, false, "None")]
    [InlineData(false, true, "SaveError")]
    public void View_ShouldFollowTheSaveFromSavingToItsEnd(bool succeeds, bool record, string expected)
    {
        using var screen = new Screen();
        if (!record)
            screen.Stage.Previous = null;
        var save = screen.PendingSave();
        screen.Activate(Run());
        Assert.Equal(NeonResultNotice.Saving, screen.Notice);

        save.SetResult(succeeds ? ScoreSaveResult.Saved(1) : ScoreSaveResult.Failed("disk full"));
        screen.Stage.Update(0.1);

        Assert.Equal(expected, screen.Notice.ToString());
    }

    [Fact]
    public void View_WhenOnlyTheSongListRefreshFailed_ShouldSaySoUntilTheRetryWorks()
    {
        using var screen = new Screen();
        screen.Stage.Saves.Enqueue(Task.FromResult(ScoreSaveResult.RefreshFailed("no matching song")));
        screen.Stage.Saves.Enqueue(Task.FromResult(ScoreSaveResult.Failed("database busy")));
        screen.Stage.Saves.Enqueue(Task.FromResult(ScoreSaveResult.AlreadySaved(1)));
        screen.Activate(Run());
        screen.Press(InputCommandType.Activate);

        Assert.Equal(NeonResultNotice.RefreshError, screen.Notice);
        Assert.True(screen.View!.CymbalsRetry);
        Assert.Equal("Failed", screen.Telemetry().ScoreSaveStatus);

        screen.Press(InputCommandType.Activate);
        screen.Stage.Update(0.1);
        Assert.Equal(NeonResultNotice.RefreshError, screen.Notice);

        screen.Press(InputCommandType.Activate);
        screen.Stage.Update(0.1);

        Assert.Equal(NeonResultNotice.NewRecord, screen.Notice);
        Assert.False(screen.View!.CymbalsRetry);
        screen.Stages.VerifyNoOtherCalls();
    }

    [Fact]
    public void View_ShouldFollowALateSaveThatSucceedsAfterItsTimeout()
    {
        using var screen = new Screen();
        var save = screen.PendingSave();
        screen.Activate(Run());

        screen.ExpireTheSave();
        screen.Stage.Update(0.1);

        Assert.Equal(NeonResultNotice.SaveError, screen.Notice);

        save.SetResult(ScoreSaveResult.Saved(1));
        screen.Stage.Update(0.1);

        Assert.Equal(NeonResultNotice.NewRecord, screen.Notice);
    }

    [Theory]
    [InlineData("loads", "song")]
    [InlineData("fails", "default")]
    [InlineData("throws", "default")]
    [InlineData("1x1", "song")]
    public void Jacket_ShouldBeTheSongPictureThenTheDefaultOne(string songPicture, string shown)
    {
        using var screen = new Screen();
        var fallback = screen.Picture(TexturePath.ResultDefaultPreview);
        var song = songPicture switch
        {
            "loads" => screen.Picture(SongPicture),
            "1x1" => screen.Picture(SongPicture, 1),
            "fails" => screen.NoPicture(SongPicture),
            _ => screen.BrokenPicture(SongPicture)
        };

        screen.Activate(Run("jacket.png"));

        var jacket = GetPrivateField<ITexture>(screen.View!, "_jacket");
        Assert.Same(shown == "song" ? song!.Object : fallback!.Object, jacket);
        screen.VerifyAsked(TexturePath.ResultDefaultPreview, shown == "song" ? Times.Never() : Times.Once());
        Assert.Empty(screen.Log);
        screen.Stage.Deactivate();
        (shown == "song" ? song! : fallback!).Verify(t => t.RemoveReference(), Times.Once);
    }

    [Theory]
    [InlineData("jacket.png")]
    [InlineData(null)]
    public void Jacket_WhenNoPictureLoads_ShouldLeaveThePlaceholderAndTryEachOnce(string? previewImage)
    {
        using var screen = new Screen();
        screen.NoPicture(SongPicture);
        screen.NoPicture(TexturePath.ResultDefaultPreview);

        screen.Activate(Run(previewImage));

        Assert.Null(GetPrivateField<ITexture>(screen.View!, "_jacket"));
        screen.VerifyAsked(TexturePath.ResultDefaultPreview, Times.Once());
        screen.VerifyAsked(SongPicture, previewImage == null ? Times.Never() : Times.Once());
        Assert.Empty(screen.Log);
    }

    [Fact]
    public void Jacket_WhenBuildingTheViewFailsAfterItLoaded_ShouldBeReleased()
    {
        using var screen = new Screen();
        var picture = screen.Picture(SongPicture);
        // The artist is measured while the view is built, after its jacket has loaded.
        screen.Skin.OnMeasureText = text =>
        {
            if (text != "Signal Coast")
                return;
            screen.Skin.OnMeasureText = null;
            throw new InvalidOperationException("artist failed");
        };

        screen.Activate(Run("jacket.png"));

        Assert.Null(screen.View);
        picture.Verify(t => t.RemoveReference(), Times.Once);
        Assert.Contains(Unavailable, Assert.Single(screen.Log));
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void FirstUpdate_WhenItThrows_ShouldFallBackWithinTheSameRun()
    {
        using var screen = new Screen();
        var save = screen.PendingSave();
        screen.FailOnScoreText();

        screen.Activate(Run());

        screen.AssertFellBackOnce();
        Assert.Equal(0, screen.Reveal.ElapsedSeconds);
        screen.AssertTheRunGoesOnClassic(save);
    }

    [Fact]
    public void Rebuild_AfterADeviceReset_WhenItThrows_ShouldFallBackFromTheSameReveal()
    {
        using var screen = new Screen();
        var save = screen.PendingSave();
        screen.Activate(Run());
        screen.Stage.Update(0.4);
        var reveal = screen.Reveal;
        Assert.NotNull(screen.View);

        screen.Skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        screen.FailOnScoreText();
        screen.Stage.Update(0.1);

        screen.AssertFellBackOnce();
        Assert.Same(reveal, screen.Reveal);
        Assert.Equal(0.5, screen.Reveal.ElapsedSeconds, 6);
        screen.AssertTheRunGoesOnClassic(save);
    }

    [Fact]
    public void Draw_WhenTheViewThrows_ShouldDrawClassicInTheSameFrame()
    {
        using var screen = new Screen();
        screen.Activate(Run());
        var view = screen.View!;
        screen.Stage.NeonDraw = () => throw new InvalidOperationException("draw failed");

        screen.Draw();

        Assert.Null(screen.View);
        Assert.True(GetPrivateField<bool>(view, "_released"));
        Assert.Equal(new[] { "neon", "clear", "begin", "background", "end" }, screen.Stage.DrawEvents);
        Assert.Contains(Unavailable, Assert.Single(screen.Log));
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void ActivateDeactivateTwice_ShouldLeaveNoReferenceOrListenerBehind()
    {
        using var screen = new Screen();

        screen.Activate(Run());
        Assert.NotNull(screen.View);
        screen.Stage.Deactivate();
        screen.Activate(Run());
        Assert.NotNull(screen.View);
        screen.Stage.Deactivate();

        Assert.Null(screen.View);
        screen.Skin.Graphics.VerifyAdd(g => g.DeviceReset += It.IsAny<EventHandler>(), Times.Exactly(2));
        screen.Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Exactly(2));
        screen.Skin.AssertNothingHeld();
        Assert.All(screen.Sounds.Values, sound => sound.Verify(s => s.RemoveReference(), Times.Exactly(2)));
        Assert.Empty(screen.Log);
    }

    /// <summary>A full combo that beats the previous best, so the run is a new record.</summary>
    private static PerformanceResult Run(string? previewImage = null)
    {
        var chart = new SongChart
        {
            Id = 42,
            FilePath = Path.Combine(SongFolder, "extreme.dtx"),
            PreviewImage = previewImage!,
            HasDrumChart = true,
            DrumLevel = 735,
            DifficultyLevel = 3,
            DifficultyLabel = "extreme",
            DrumNoteCount = 1186
        };
        var song = new SongEntity { Title = "Solar Veil", Artist = "Signal Coast", Charts = new List<SongChart> { chart } };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = song.Title,
            DatabaseSong = song,
            DatabaseChart = chart,
            ExistingCharts = new[] { chart }
        };
        var summary = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            CompletionReason = CompletionReason.SongComplete,
            ClearFlag = true,
            Score = 965_820,
            MaxCombo = 1186,
            TotalNotes = 1186,
            PerfectCount = 1086,
            GreatCount = 100,
            PlayingSkill = 95.5,
            GameSkill = 140.4,
            AverageHitTimingMs = -2.4,
            FastCount = 95,
            SlowCount = 71
        };
        return new PerformanceResult(summary, node, 0);
    }

    private static SongScore PreviousBest() => new()
    {
        ChartId = 42,
        Instrument = EInstrumentPart.DRUMS,
        BestScore = 500_000,
        PlayCount = 3
    };

    private sealed class ScreenStage : ResultStage
    {
        public ScreenStage(IStageGame game) : base(game)
        {
        }

        public List<string> DrawEvents { get; } = new();
        public Queue<Task<ScoreSaveResult>> Saves { get; } = new();
        public SongScore? Previous { get; set; } = PreviousBest();
        public Action? NeonDraw { get; set; }
        public int SaveCalls { get; private set; }
        public int Captures { get; private set; }
        public int ClassicFonts { get; private set; }
        public int Renderers { get; private set; }

        internal override Task<ScoreSaveResult> SavePerformanceSummaryAsync(
            int chartId, EInstrumentPart instrument, PerformanceSummary summary)
        {
            SaveCalls++;
            return Saves.Count > 0 ? Saves.Dequeue() : Task.FromResult(ScoreSaveResult.Saved(1));
        }

        internal override SongScore? ResolvePreviousScore(SongChart? selectedChart) => Previous;

        internal override Task CaptureAndSaveResultScreenshotAsync(Task<byte[]?> captureTask)
        {
            Captures++;
            return Task.CompletedTask;
        }

        internal override IFont? CreateResultFont() => Classic(base.CreateResultFont);
        internal override IFont? CreateSmallResultFont() => Classic(base.CreateSmallResultFont);
        internal override IFont? CreateLargeResultFont() => Classic(base.CreateLargeResultFont);
        internal override IFont? CreateSerifNormalResultFont() => Classic(base.CreateSerifNormalResultFont);
        internal override IFont? CreateSerifSmallResultFont() => Classic(base.CreateSerifSmallResultFont);

        internal override ResultScreenRenderer CreateResultRenderer()
        {
            Renderers++;
            return base.CreateResultRenderer();
        }

        protected override void BeginSpriteBatchCore(SpriteBatch spriteBatch) => DrawEvents.Add("begin");

        protected override void EndSpriteBatchCore(SpriteBatch spriteBatch) => DrawEvents.Add("end");

        protected override void ClearDrawSurfaceCore(Color color)
        {
            Assert.Equal(Color.Black, color);
            DrawEvents.Add("clear");
        }

        internal override void DrawNeonViewCore(NeonResultView view, SpriteBatch spriteBatch)
        {
            DrawEvents.Add("neon");
            NeonDraw?.Invoke();
        }

        private IFont? Classic(Func<IFont?> create)
        {
            ClassicFonts++;
            return create();
        }
    }

    private sealed class Screen : IDisposable
    {
        private delegate bool TryLoadSoundResult(string path, out ISound? sound);
        private delegate bool TryLoadTextureResult(string path, out ITexture? texture);

        private readonly Mock<IStageGame> _game = new();
        private readonly Mock<ITexture> _background = new();

        public Screen(NeonSkinMock? skin = null, bool neon = true, string playerName = "")
        {
            Skin = skin ?? new NeonSkinMock();
            var resources = Skin.Resources;
            resources.SetupGet(r => r.CurrentTheme).Returns(neon
                ? SkinTheme.Parse(new[] { "Result.Layout=neon", "Result.PlayerName=" + playerName })
                : SkinTheme.Empty);
            resources.Setup(r => r.ResourceExists(It.Is<string>(path => path.StartsWith("Sounds/"))))
                .Returns(true);
            resources.Setup(r => r.TryLoadSound(It.IsAny<string>(), out It.Ref<ISound?>.IsAny))
                .Returns(new TryLoadSoundResult((string path, out ISound? sound) =>
                {
                    sound = SoundOf(path).Object;
                    return true;
                }));
            resources.Setup(r => r.ResourceExists(TexturePath.ResultBackground)).Returns(true);
            resources.Setup(r => r.LoadTexture(TexturePath.ResultBackground)).Returns(_background.Object);

            var logger = new Mock<ILogger>();
            logger.Setup(l => l.Log(
                    It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
                .Callback(new InvocationAction(call =>
                {
                    // Debug notes about optional art are not part of what the player's log shows.
                    if (call.Arguments[0] is LogLevel level && level >= LogLevel.Information)
                        Log.Add(call.Arguments[2]!.ToString()!);
                }));
            var loggerFactory = new Mock<ILoggerFactory>();
            loggerFactory.Setup(f => f.CreateLogger(It.IsAny<string>())).Returns(logger.Object);

            _game.Setup(g => g.InputManager).Returns(Input);
            _game.Setup(g => g.ResourceManager).Returns(resources.Object);
            _game.Setup(g => g.GraphicsManager).Returns(Skin.Graphics.Object);
            _game.Setup(g => g.GraphicsDevice).Returns((GraphicsDevice)null!);
            _game.Setup(g => g.LoggerFactory).Returns(loggerFactory.Object);
            _game.Setup(g => g.CanPerformStageTransition()).Returns(true);
            _game.Setup(g => g.MarkStageTransition()).Callback(() => Marks++);
            _game.Setup(g => g.CaptureScreenshotAsync()).Returns(Task.FromResult<byte[]?>(new byte[] { 1 }));

            Stage = new ScreenStage(_game.Object) { StageManager = Stages.Object };
            _background.Setup(t => t.Draw(It.IsAny<SpriteBatch>(), Vector2.Zero))
                .Callback(() => Stage.DrawEvents.Add("background"));
        }

        public NeonSkinMock Skin { get; }
        public FakeInputManager Input { get; } = new();
        public Mock<IStageManager> Stages { get; } = new();
        public Dictionary<string, Mock<ISound>> Sounds { get; } = new();
        public List<string> Log { get; } = new();
        public ScreenStage Stage { get; }
        public int Marks { get; private set; }

        public NeonResultView? View => Field<NeonResultView>("_neonView");
        public ResultRevealState Reveal => Field<ResultRevealState>("_revealState")!;
        public NeonResultNotice Notice => GetPrivateField<NeonResultNotice>(View!, "_notice");

        public T? Field<T>(string name) => GetPrivateField<T>(Stage, name);

        public void Activate(PerformanceResult run) => Stage.Activate(run);

        public void Press(InputCommandType command)
        {
            Input.QueueCommand(command);
            Stage.Update(0.01);
        }

        public void Draw()
        {
            SetPrivateField(Stage, "_spriteBatch", CreateUninitializedSpriteBatch());
            InvokePrivateMethod(Stage, "OnDraw", 0.0);
            SetPrivateField(Stage, "_spriteBatch", null);
        }

        public Mock<ISound> SoundOf(string path)
        {
            if (!Sounds.TryGetValue(path, out var sound))
            {
                sound = new Mock<ISound>();
                sound.Setup(s => s.Play()).Returns(new Mock<ISoundInstance>().Object);
                Sounds.Add(path, sound);
            }
            return sound;
        }

        public TaskCompletionSource<ScoreSaveResult> PendingSave()
        {
            var save = new TaskCompletionSource<ScoreSaveResult>();
            Stage.Saves.Enqueue(save.Task);
            return save;
        }

        /// <summary>Makes the running save look older than its timeout.</summary>
        public void ExpireTheSave()
        {
            var stopwatch = Field<Stopwatch>("_scoreSaveStopwatch")!;
            typeof(Stopwatch).GetField("_elapsed", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(stopwatch, Stopwatch.Frequency * 20);
        }

        public GameTelemetrySnapshot Telemetry()
        {
            var telemetry = new GameTelemetrySnapshot();
            Stage.PopulateTelemetry(telemetry);
            return telemetry;
        }

        // The score is only written by the view's first update and by a rebuild.
        public void FailOnScoreText() => Skin.OnMeasureText = text =>
        {
            if (text == "965,820")
                throw new InvalidOperationException("score failed");
        };

        public Mock<ITexture> Picture(string path, int size = 300)
        {
            var picture = new Mock<ITexture>();
            picture.SetupGet(t => t.Width).Returns(size);
            picture.SetupGet(t => t.Height).Returns(size);
            Skin.Resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture?>.IsAny!))
                .Returns(new TryLoadTextureResult((string _, out ITexture? texture) =>
                {
                    texture = picture.Object;
                    return true;
                }));
            return picture;
        }

        public Mock<ITexture>? NoPicture(string path)
        {
            Skin.Resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture?>.IsAny!)).Returns(false);
            return null;
        }

        public Mock<ITexture>? BrokenPicture(string path)
        {
            Skin.Resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture?>.IsAny!))
                .Throws(new InvalidOperationException("bad picture"));
            return null;
        }

        public void VerifyAsked(string path, Times times) => Skin.Resources.Verify(
            r => r.TryLoadTexture(path, out It.Ref<ITexture?>.IsAny!), times);

        /// <summary>Neither BaseStage nor the classic renderer asked for 8_background.jpg.</summary>
        public void VerifyNoClassicBackground()
        {
            Skin.Resources.Verify(r => r.LoadTexture(TexturePath.ResultBackground), Times.Never);
            VerifyAsked(TexturePath.ResultBackground, Times.Never());
        }

        public void AssertClassicFallback()
        {
            Assert.Null(View);
            Assert.Equal(1, Stage.Renderers);
            Assert.NotNull(Field<ResultScreenRenderer>("_resultRenderer"));
            Assert.NotNull(Field<ITexture>("_whitePixelResource"));
            Assert.Contains(Unavailable, Assert.Single(Log));
            Skin.Graphics.VerifyAdd(g => g.DeviceReset += It.IsAny<EventHandler>(), Times.Never);
            Draw();
            Assert.Equal(new[] { "begin", "background", "end" }, Stage.DrawEvents);
            Stage.Deactivate();
            Skin.AssertNothingHeld();
        }

        /// <summary>A view that was made and then gave up: gone, with its listener, and logged once.</summary>
        public void AssertFellBackOnce()
        {
            Assert.Null(View);
            Skin.Graphics.VerifyAdd(g => g.DeviceReset += It.IsAny<EventHandler>(), Times.Once);
            Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
            Assert.NotNull(Field<ResultScreenRenderer>("_resultRenderer"));
            Assert.Contains(Unavailable, Assert.Single(Log));
        }

        public void AssertTheRunGoesOnClassic(TaskCompletionSource<ScoreSaveResult> save)
        {
            Assert.Equal(1, Stage.SaveCalls);
            save.SetResult(ScoreSaveResult.Saved(1));
            Stage.Update(2.0);
            Stage.Update(0.1);
            Assert.True(Reveal.IsComplete);
            Draw();
            Draw();

            Assert.Equal(1, Stage.SaveCalls);
            Assert.Equal(1, Stage.Captures);
            Assert.Equal(
                new[] { "begin", "background", "end", "begin", "background", "end" }, Stage.DrawEvents);
            SoundOf(SoundPath.FullCombo).Verify(s => s.Play(), Times.Once);
            SoundOf(SoundPath.NewRecord).Verify(s => s.Play(), Times.Once);
            Skin.Resources.Verify(
                r => r.TryLoadSound(SoundPath.FullCombo, out It.Ref<ISound?>.IsAny), Times.Once);
            Skin.Resources.Verify(
                r => r.TryLoadSound(SoundPath.NewRecord, out It.Ref<ISound?>.IsAny), Times.Once);
            Assert.Single(Log);

            Stage.Deactivate();
            Skin.AssertNothingHeld();
            Assert.All(Sounds.Values, sound => sound.Verify(s => s.RemoveReference(), Times.Once));
        }

        public void Dispose()
        {
            try
            {
                Stage.Deactivate();
            }
            catch
            {
                // A failed test's teardown must not hide the assertion.
            }
        }
    }
}
