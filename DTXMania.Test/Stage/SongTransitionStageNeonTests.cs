#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongTransition;
using DTXMania.Game.Lib.UI;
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
/// The loading stage on a CX Neon skin (DTXCX-97) through a real activation and
/// deactivation without a graphics device: the view opt-in and fallback, the jacket
/// hand-over, and the unchanged lifecycle and hand-over.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongTransitionStageNeonTests
{
    public static IEnumerable<object[]> EveryLoadingFile() =>
        NeonSkinMock.LoadingArtFiles().Select(path => new object[] { path });

    public static IEnumerable<object[]> EveryRequiredFont() => new[]
    {
        new object[] { "PermanentMarker", 62 },
        new object[] { "PermanentMarker", 37 },
        new object[] { "Kanit-Medium", 19 },
        new object[] { "Kanit-Black", 17 },
        new object[] { "Oxanium", 23 }
    };

    [Fact]
    public void Activate_OnNeonTheme_ShouldUseViewAndLoadOnlySoundAndJacket()
    {
        using var screen = new Screen();
        var song = CreateSong(ExtremeChart());

        screen.Activate(new SongPlayRequest(song, 0));

        Assert.NotNull(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.Null(screen.Field<UIManager>("_uiManager"));
        Assert.Null(screen.Field<ITexture>("_backgroundTexture"));
        Assert.Null(screen.Field<ITexture>("_whitePixelResource"));
        Assert.Null(screen.Field<IFont>("_titleFont"));
        Assert.Null(screen.Field<SpriteBatch>("_spriteBatch"));
        Assert.Empty(screen.Log);
        screen.Sound.Verify(sound => sound.Play(0.9f), Times.Once);
        screen.Skin.Resources.Verify(resources => resources.LoadSound(It.IsAny<string>()), Times.Once);
        screen.Skin.Resources.Verify(resources => resources.LoadTexture(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void Activate_OnNeonTheme_BeforeAnyUpdate_ViewShouldAlreadyHaveItsContent()
    {
        using var screen = new Screen();
        var song = CreateSong(ExtremeChart());

        screen.Activate(new SongPlayRequest(song, 0));

        var view = screen.Field<NeonSongTransitionView>("_neonView")!;
        var content = GetPrivateField<NeonSongTransitionContent>(view, "_content")!;
        Assert.Equal("Solar Veil", content.Title);
        Assert.Equal("Signal Coast", content.Artist);
        Assert.True(content.HasChart);
        Assert.Equal(2, content.Tier);
        Assert.Equal("EXTREME", content.DifficultyName);
        Assert.Equal("7.35", content.Level);
        Assert.Equal("176", content.Bpm);
        Assert.Equal("3:42", content.Duration);
        Assert.Equal("1,186", content.Notes);
        Assert.Equal(string.Empty, content.PlaybackProfile);
        Assert.Equal(NeonFace.Marker62, GetPrivateField<NeonFace>(view, "_titleFace"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view, "_title"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view, "_artist"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view, "_badgeName"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view, "_badgeLevel"));
        Assert.Equal(3, GetPrivateField<IReadOnlyList<NeonFactCell>>(view, "_factCells")!.Count);
        Assert.NotNull(GetPrivateField<NeonLabel?>(view, "_loading"));
        Assert.NotNull(GetPrivateField<NeonLabel?>(view, "_percent"));
        Assert.Null(GetPrivateField<NeonLabel?>(view, "_playback"));
        Assert.Equal(0.0, GetPrivateField<double>(view, "_elapsed"));
    }

    [Fact]
    public void Activate_OnClassicTheme_ShouldUseClassicLayoutAndLogNothing()
    {
        using var screen = new Screen(neon: false);
        var song = CreateSong(ExtremeChart());

        screen.Activate(new SongPlayRequest(song, 0));

        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        Assert.NotNull(screen.Field<ITexture>("_whitePixelResource"));
        Assert.Empty(screen.Log);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void GetBackgroundTexturePath_ShouldReturnNullAndBaseStageShouldLoadNoBackground()
    {
        using var screen = new Screen(neon: false);

        var path = InvokePrivateMethod<string>(screen.Stage, "GetBackgroundTexturePath");

        Assert.Null(path);
        screen.Skin.Resources.Verify(
            resources => resources.TryLoadTexture(
                SongTransitionUILayout.Background.DefaultBackgroundPath, out It.Ref<ITexture>.IsAny),
            Times.Never);
    }

    [Theory]
    [MemberData(nameof(EveryLoadingFile))]
    public void Activate_MissingLoadingArt_ShouldUseClassicLayoutLeavingNoReference(string missing)
    {
        using var screen = new Screen(new NeonSkinMock { Missing = missing });

        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        Assert.NotNull(screen.Field<ITexture>("_whitePixelResource"));
        var line = Assert.Single(screen.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains(missing, line);
        screen.Skin.Resources.Verify(resources => resources.LoadSound(It.IsAny<string>()), Times.Once);
        screen.Sound.Verify(sound => sound.Play(0.9f), Times.Once);
        screen.Stage.Deactivate();
        screen.Sound.Verify(sound => sound.RemoveReference(), Times.Once);
        screen.Skin.AssertNothingHeld();
    }

    [Theory]
    [MemberData(nameof(EveryRequiredFont))]
    public void Activate_MissingRequiredFont_ShouldUseClassicLayoutLeavingNoReference(string family, int size)
    {
        using var screen = new Screen(new NeonSkinMock { MissingFont = (family, size) });

        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        var line = Assert.Single(screen.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains($"{family}-{size}", line);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_TitleFaceReturnedAt37PtForThe62PtRequest_ShouldUseClassicLayout()
    {
        var skin = new NeonSkinMock
        {
            FontSize = (family, size) => family == "PermanentMarker" && size == 62 ? 37 : size
        };
        using var screen = new Screen(skin);

        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        var line = Assert.Single(screen.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        Assert.Contains("PermanentMarker-62", line);
        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_WhenTheViewThrowsOnDeviceWatch_ShouldUseClassicLayoutWithOneLogLine()
    {
        var skin = new NeonSkinMock();
        skin.Graphics.SetupAdd(g => g.DeviceReset += It.IsAny<EventHandler>())
            .Throws(new InvalidOperationException("no manager"));
        using var screen = new Screen(skin);

        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        var line = Assert.Single(screen.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Theory]
    [InlineData("texture")]
    [InlineData("font")]
    public void Activate_WhenALoaderThrows_ShouldUseClassicLayoutWithOneLogLineAndNoReference(string failing)
    {
        var skin = failing == "texture"
            ? new NeonSkinMock { ThrowingTexture = TexturePath.NeonTransitionDisk }
            : new NeonSkinMock { ThrowingFont = ("Oxanium", 23) };
        using var screen = new Screen(skin);

        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        Assert.NotNull(screen.Field<ITexture>("_whitePixelResource"));
        var line = Assert.Single(screen.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_DefaultJacketFailureWhiteFallback_ShouldDisposeItOnceAndPassNoJacket()
    {
        var skin = new NeonSkinMock();
        var fallback = new Mock<ITexture>();
        var fallbackResult = fallback.Object;
        skin.Resources.Setup(resources => resources.TryLoadTexture(
                TexturePath.ResultDefaultPreview, out fallbackResult))
            .Returns(false);
        using var screen = new Screen(skin);

        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        var view = screen.Field<NeonSongTransitionView>("_neonView")!;
        Assert.NotNull(view);
        Assert.Null(screen.Field<ITexture>("_previewTexture"));
        Assert.Null(GetPrivateField<ITexture?>(view, "_jacket"));
        Assert.Null(GetPrivateField<RenderTarget2D?>(view, "_backdrop"));
        fallback.Verify(texture => texture.Dispose(), Times.Once);
        fallback.Verify(texture => texture.RemoveReference(), Times.Never);
        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_RealOneByOneDefaultJacket_ShouldStillBeHandedToTheView()
    {
        var skin = new NeonSkinMock();
        var jacket = new Mock<ITexture>();
        jacket.SetupGet(texture => texture.Width).Returns(1);
        jacket.SetupGet(texture => texture.Height).Returns(1);
        var jacketResult = jacket.Object;
        skin.Resources.Setup(resources => resources.TryLoadTexture(
                TexturePath.ResultDefaultPreview, out jacketResult))
            .Returns(true);
        using var screen = new Screen(skin);

        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        var view = screen.Field<NeonSongTransitionView>("_neonView")!;
        Assert.Same(jacket.Object, screen.Field<ITexture>("_previewTexture"));
        Assert.Same(jacket.Object, GetPrivateField<ITexture?>(view, "_jacket"));
        screen.Stage.Deactivate();
        jacket.Verify(texture => texture.RemoveReference(), Times.Once);
        jacket.Verify(texture => texture.Dispose(), Times.Never);
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_OnNeonTheme_AutoStartShouldHandOverTheSameRequest()
    {
        using var screen = new Screen();
        var prepared = new ParsedChart("prepared.dtx");
        var payload = new SongPlayRequest(CreateSong(ExtremeChart()), 3, prepared);

        screen.Activate(payload);
        screen.Stage.Update(SongTransitionUILayout.Timing.AutoTransitionDelay);

        screen.Stages.Verify(stages => stages.ChangeStage(
            StageType.Performance,
            It.IsAny<IStageTransition>(),
            It.Is<SongPlayRequest>(request =>
                ReferenceEquals(request, payload) && ReferenceEquals(request.Chart, prepared) &&
                request.Difficulty == 3)), Times.Once);
        var view = screen.Field<NeonSongTransitionView>("_neonView")!;
        Assert.Equal(
            SongTransitionUILayout.Timing.AutoTransitionDelay, GetPrivateField<double>(view, "_elapsed"));
        Assert.Equal(100, GetPrivateField<int>(view, "_percentValue"));
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_OnNeonTheme_SkipShouldStartAtOnceWithTheSameRequest()
    {
        using var screen = new Screen();
        var prepared = new ParsedChart("prepared.dtx");
        var payload = new SongPlayRequest(CreateSong(ExtremeChart()), 2, prepared);
        screen.Activate(payload);

        screen.Input.QueueCommand(InputCommandType.Activate);
        screen.Stage.Update(0.1);

        screen.Stages.Verify(stages => stages.ChangeStage(
            StageType.Performance,
            It.IsAny<IStageTransition>(),
            It.Is<SongPlayRequest>(request =>
                ReferenceEquals(request, payload) && ReferenceEquals(request.Chart, prepared) &&
                request.Difficulty == 2)), Times.Once);
        Assert.Equal(1, screen.Marks);
        Assert.Equal(0.1, GetPrivateField<double>(screen.Stage, "_elapsedTime"), 3);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_OnNeonTheme_BackShouldReturnToSongSelectWithTheHandoff()
    {
        using var screen = new Screen();
        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));

        screen.Input.QueueCommand(InputCommandType.Back);
        screen.Stage.Update(0.1);

        screen.Stages.Verify(stages => stages.ChangeStage(
            StageType.SongSelect,
            It.Is<IStageTransition>(transition => transition is InstantTransition),
            It.Is<StageTransitionPayload>(payload => payload is SongSelectInputHandoff)), Times.Once);
        Assert.Equal(1, screen.Marks);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_OnNeonTheme_SoundTelemetryAndPlaybackProfileShouldStayAsBefore()
    {
        using var screen = new Screen();
        screen.Config.PlaySpeedPercent = 125;
        screen.Config.PitchSemitones = 3;
        var song = CreateSong(ExtremeChart());

        screen.Activate(new SongPlayRequest(song, 1));

        screen.Sound.Verify(sound => sound.Play(0.9f), Times.Once);
        var telemetry = new GameTelemetrySnapshot();
        screen.Stage.PopulateTelemetry(telemetry);
        Assert.Equal(song.DisplayTitle, telemetry.SelectedSongTitle);
        Assert.Equal(1, telemetry.SelectedDifficulty);
        Assert.True(telemetry.ChartLoaded);
        Assert.Equal(125, telemetry.PlaySpeedPercent);
        Assert.Equal(3, telemetry.PitchSemitones);
        Assert.False(telemetry.PlaybackProfileFrozen);
        var view = screen.Field<NeonSongTransitionView>("_neonView")!;
        var content = GetPrivateField<NeonSongTransitionContent>(view, "_content")!;
        Assert.Equal("PLAY 1.25x · PITCH +3 st", content.PlaybackProfile);
        Assert.NotNull(GetPrivateField<NeonLabel?>(view, "_playback"));
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_WhenAlreadyActive_ShouldBeANoOpAndReleaseTheOneViewOnDeactivate()
    {
        using var screen = new Screen();
        var payload = new SongPlayRequest(CreateSong(ExtremeChart()), 0);

        screen.Activate(payload);
        var view = screen.Field<NeonSongTransitionView>("_neonView");
        Assert.NotNull(view);
        Assert.Equal(StagePhase.Normal, screen.Stage.CurrentPhase);

        screen.Activate(payload);

        Assert.Same(view, screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.Equal(StagePhase.Normal, screen.Stage.CurrentPhase);
        Assert.Equal(1, screen.Stage.SpriteBatchesCreated);
        screen.Sound.Verify(sound => sound.Play(0.9f), Times.Once);
        screen.Skin.Graphics.VerifyAdd(g => g.DeviceReset += It.IsAny<EventHandler>(), Times.Once);
        Assert.Empty(screen.Log);

        screen.Stage.Deactivate();

        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.Equal(StagePhase.Inactive, screen.Stage.CurrentPhase);
        screen.Sound.Verify(sound => sound.RemoveReference(), Times.Once);
        screen.Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);
        screen.Skin.AssertNothingHeld();
        Assert.Empty(screen.Log);
    }

    [Fact]
    public void ActivateDeactivateTwice_ShouldLeaveNoReferenceOrListenerBehind()
    {
        using var screen = new Screen();
        var payload = new SongPlayRequest(CreateSong(ExtremeChart()), 0);

        screen.Activate(payload);
        Assert.NotNull(screen.Field<NeonSongTransitionView>("_neonView"));
        screen.Stage.Deactivate();
        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        screen.Activate(payload);
        Assert.NotNull(screen.Field<NeonSongTransitionView>("_neonView"));
        screen.Stage.Deactivate();
        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));

        screen.Skin.AssertNothingHeld();
        screen.Skin.Graphics.VerifyAdd(
            graphics => graphics.DeviceReset += It.IsAny<EventHandler>(), Times.Exactly(2));
        screen.Skin.Graphics.VerifyRemove(
            graphics => graphics.DeviceReset -= It.IsAny<EventHandler>(), Times.Exactly(2));
        screen.Sound.Verify(sound => sound.Play(0.9f), Times.Exactly(2));
        Assert.Empty(screen.Log);
    }

    [Fact]
    public void Update_WhenNeonViewFailsAfterActivation_ShouldReleaseAndSwitchToClassicWithoutRestart()
    {
        using var screen = new Screen();
        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));
        var view = screen.Field<NeonSongTransitionView>("_neonView")!;
        Assert.NotNull(view);
        Assert.Null(screen.Field<UIManager>("_uiManager"));
        Assert.Null(screen.Field<ITexture>("_whitePixelResource"));
        screen.Stage.Update(0.5);
        Assert.Equal(0.5, screen.Field<double>("_elapsedTime"), 3);
        Assert.Empty(screen.Log);
        screen.Sound.Verify(sound => sound.Play(0.9f), Times.Once);

        screen.Skin.Graphics.Raise(g => g.DeviceReset += null, EventArgs.Empty);
        screen.Skin.OnMeasureString = () => throw new InvalidOperationException("rebuild failed");

        var failure = Record.Exception(() => screen.Stage.Update(0.1));

        Assert.Null(failure);
        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.True(GetPrivateField<bool>(view, "_released"));
        Assert.Null(GetPrivateField<NeonGradientText?>(view, "_titleText"));
        Assert.Null(GetPrivateField<RenderTarget2D?>(view, "_backdrop"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        Assert.NotNull(screen.Field<ITexture>("_whitePixelResource"));
        Assert.NotNull(screen.Field<IFont>("_titleFont"));
        Assert.Equal(0.6, screen.Field<double>("_elapsedTime"), 3);
        var line = Assert.Single(screen.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        screen.Sound.Verify(sound => sound.Play(0.9f), Times.Once);
        screen.Skin.Resources.Verify(resources => resources.LoadSound(It.IsAny<string>()), Times.Once);
        screen.Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);

        // The classic layout keeps drawing on the same clock with no retry or log spam.
        screen.Skin.OnMeasureString = null;
        screen.Stage.Update(0.1);
        screen.Stage.Update(0.1);
        Assert.Single(screen.Log);
        Assert.Equal(0.8, screen.Field<double>("_elapsedTime"), 3);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Draw_WhenNeonViewThrows_ShouldReleaseAndDrawClassicInTheSameFrame()
    {
        using var screen = new Screen();
        var background = new Mock<ITexture>();
        screen.Skin.Resources.Setup(resources => resources.LoadTexture(
                SongTransitionUILayout.Background.DefaultBackgroundPath))
            .Returns(background.Object);
        background.Setup(texture => texture.Draw(It.IsAny<SpriteBatch>(), Vector2.Zero))
            .Callback(() => screen.Stage.DrawEvents.Add("background"));
        screen.Activate(new SongPlayRequest(CreateSong(ExtremeChart()), 0));
        var view = screen.Field<NeonSongTransitionView>("_neonView")!;
        Assert.NotNull(view);
        Assert.Null(screen.Field<UIManager>("_uiManager"));
        SetPrivateField(screen.Stage, "_spriteBatch", CreateUninitializedSpriteBatch());

        var failure = Record.Exception(() => InvokePrivateMethod(screen.Stage, "OnDraw", 0.0));

        Assert.Null(failure);
        Assert.Null(screen.Field<NeonSongTransitionView>("_neonView"));
        Assert.True(GetPrivateField<bool>(view, "_released"));
        Assert.NotNull(screen.Field<UIManager>("_uiManager"));
        Assert.NotNull(screen.Field<ITexture>("_whitePixelResource"));
        Assert.NotNull(screen.Field<IFont>("_titleFont"));
        background.Verify(texture => texture.Draw(It.IsAny<SpriteBatch>(), Vector2.Zero), Times.Once);
        Assert.Equal(new[] { "clear", "begin", "background", "end" }, screen.Stage.DrawEvents);
        var line = Assert.Single(screen.Log);
        Assert.Contains("unavailable", line);
        Assert.Contains("loading screen", line);
        screen.Skin.Graphics.VerifyRemove(g => g.DeviceReset -= It.IsAny<EventHandler>(), Times.Once);

        SetPrivateField(screen.Stage, "_spriteBatch", null);
        screen.Stage.Deactivate();
        background.Verify(texture => texture.RemoveReference(), Times.Once);
        screen.Skin.AssertNothingHeld();
    }

    private static SongChart ExtremeChart() => new()
    {
        FilePath = "extreme.dtx",
        PreviewImage = null!,
        HasDrumChart = true,
        DrumLevel = 735,
        DifficultyLevel = 3,
        DifficultyLabel = "extreme",
        Bpm = 176,
        Duration = 222,
        DrumNoteCount = 1186
    };

    private static SongListNode CreateSong(params SongChart[] charts)
    {
        var song = new SongEntity { Title = "Solar Veil", Artist = "Signal Coast", Charts = charts.ToList() };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = song.Title,
            DatabaseSong = song,
            DatabaseChart = charts[0],
            ExistingCharts = charts
        };
    }

    private sealed class ScreenStage : SongTransitionStage
    {
        public ScreenStage(IStageGame game) : base(game)
        {
        }

        public int SpriteBatchesCreated { get; private set; }
        public List<string> DrawEvents { get; } = new();

        protected override SpriteBatch? CreateSpriteBatch(GraphicsDevice graphicsDevice)
        {
            SpriteBatchesCreated++;
            return base.CreateSpriteBatch(graphicsDevice);
        }

        protected override void BeginSpriteBatchCore(SpriteBatch spriteBatch) => DrawEvents.Add("begin");

        protected override void EndSpriteBatchCore(SpriteBatch spriteBatch) => DrawEvents.Add("end");

        protected override void ClearDrawSurfaceCore(Color color)
        {
            Assert.Equal(Color.Black, color);
            DrawEvents.Add("clear");
        }
    }

    private sealed class Screen : IDisposable
    {
        private readonly Mock<IConfigManager> _configManager = new();
        private readonly Mock<IStageGame> _game = new();
        public Screen(NeonSkinMock? skin = null, bool neon = true)
        {
            Skin = skin ?? new NeonSkinMock();
            if (neon)
            {
                Skin.Resources.SetupGet(resources => resources.CurrentTheme)
                    .Returns(SkinTheme.Parse(new[] { "Transition.Layout=neon" }));
            }
            Skin.Resources.Setup(resources => resources.LoadSound(It.IsAny<string>())).Returns(Sound.Object);
            _configManager.SetupGet(manager => manager.Config).Returns(Config);
            var loggerFactory = new Mock<ILoggerFactory>();
            var logger = new Mock<ILogger>();
            logger.Setup(l => l.Log(
                    It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
                .Callback(new InvocationAction(call => Log.Add(call.Arguments[2].ToString()!)));
            loggerFactory.Setup(factory => factory.CreateLogger(It.IsAny<string>())).Returns(logger.Object);
            _game.Setup(game => game.InputManager).Returns(Input);
            _game.Setup(game => game.ConfigManager).Returns(_configManager.Object);
            _game.Setup(game => game.ResourceManager).Returns(Skin.Resources.Object);
            _game.Setup(game => game.GraphicsManager).Returns(Skin.Graphics.Object);
            _game.Setup(game => game.GraphicsDevice).Returns((GraphicsDevice)null!);
            _game.Setup(game => game.LoggerFactory).Returns(loggerFactory.Object);
            _game.Setup(game => game.CanPerformStageTransition()).Returns(true);
            _game.Setup(game => game.MarkStageTransition()).Callback(() => Marks++);
            Stage = new ScreenStage(_game.Object) { StageManager = Stages.Object };
        }

        public NeonSkinMock Skin { get; }
        public FakeInputManager Input { get; } = new();
        public ConfigData Config { get; } = new();
        public Mock<ISound> Sound { get; } = new();
        public Mock<IStageManager> Stages { get; } = new();
        public List<string> Log { get; } = new();
        public ScreenStage Stage { get; }
        public int Marks { get; private set; }

        public void Activate(SongPlayRequest payload) => Stage.Activate(payload);

        public T? Field<T>(string name) => GetPrivateField<T>(Stage, name);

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
