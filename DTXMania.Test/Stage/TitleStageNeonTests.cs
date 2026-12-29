#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Diagnostics.CrashReporting;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Title;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Update;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace DTXMania.Test.Stage;

/// <summary>
/// The title stage choosing between the CX Neon and the classic menu (DTXCX-89): the mouse
/// follows the layout on screen, a skin change takes effect on the next visit, and the quit
/// prompt and both notices keep their priority.
/// </summary>
[Trait("Category", "Unit")]
public sealed class TitleStageNeonTests
{
    private static readonly SkinTheme Neon = SkinTheme.Parse(new[] { "Title.Layout=neon" });

    // On each classic menu row, right of the Neon buttons.
    private static readonly Point[] ClassicRows = { new(620, 532), new(620, 571), new(620, 610) };

    private readonly NeonSkinMock _skin = new();
    private readonly Mock<IStageManager> _stages = new();
    private ISkinTheme _theme = Neon;

    [Fact]
    public void Activate_NeonTheme_ShouldShowTheNeonMenuWithoutLoadingTheClassicArt()
    {
        var (stage, _) = Activated();

        Assert.NotNull(View(stage));
        Assert.DoesNotContain(TexturePath.TitleMenu, AskedTextures());
        // The notices and the quit prompt still need these.
        _skin.Resources.Verify(r => r.LoadFont("NotoSerifJP", 14), Times.Once);
        _skin.Resources.Verify(
            r => r.LoadFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.TitleFontSize), Times.Once);
    }

    [Fact]
    public void Activate_ClassicTheme_ShouldLoadNoNeonArt()
    {
        _theme = SkinTheme.Empty;

        var (stage, _) = Activated();

        Assert.Null(View(stage));
        Assert.Contains(TexturePath.TitleMenu, AskedTextures());
        Assert.DoesNotContain(AskedTextures(), path => path.Contains("2_neon_", StringComparison.Ordinal));
    }

    [Fact]
    public void Activate_NeonThemeWithAMissingFile_ShouldShowTheClassicMenu()
    {
        var skin = new NeonSkinMock { Missing = TexturePath.NeonTitlePower };
        var (stage, _) = Activated(skin);

        Assert.Null(View(stage));
        skin.Resources.Verify(r => r.TryLoadTexture(TexturePath.TitleMenu, out It.Ref<ITexture>.IsAny), Times.Once);
        Hover(stage, ClassicRows[1]);
        Assert.Equal(1, Focus(stage));
    }

    [Fact]
    public void NeonMenu_ShouldNameTheStagesEntriesInOrder()
    {
        var (stage, _) = Activated();

        Assert.Equal(GetPrivateField<string[]>(stage, "_menuItems"), TitleNeonLayout.Menu.Labels);
    }

    [Theory]
    [InlineData(0, StageType.SongSelect)]
    [InlineData(1, StageType.Config)]
    [InlineData(2, null)]
    public void Click_OnANeonButton_ShouldFocusAndChooseIt(int index, StageType? opens)
    {
        var (stage, game) = Activated();
        var box = TitleNeonLayout.Menu.HitBounds(index);

        foreach (var at in new[]
        {
            box.Location, new Point(box.Right - 1, box.Bottom - 1), box.Center
        })
        {
            SetPrivateField(stage, "_currentMenuIndex", (index + 1) % 3);
            Hover(stage, new Point(1, 1));
            Hover(stage, at);
            Assert.Equal(index, Focus(stage));
        }

        Click(stage, box.Center);

        Assert.Equal(opens is null, Prompt(stage).IsOpen);
        _stages.Verify(
            s => s.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
            Times.Exactly(opens is null ? 0 : 1));
        if (opens is { } type)
            _stages.Verify(s => s.ChangeStage(type, It.IsAny<IStageTransition>()), Times.Once);
        Assert.Equal(0, game.ExitRequests);
    }

    [Fact]
    public void Click_BesideTheNeonButtons_ShouldDoNothing()
    {
        var (stage, _) = Activated();
        var first = TitleNeonLayout.Menu.HitBounds(0);
        var gap = new Point(first.Center.X, first.Bottom + 5);
        Assert.False(TitleNeonLayout.Menu.HitBounds(1).Contains(gap));

        foreach (var at in ClassicRows.Append(gap).Append(new Point(first.Right, first.Center.Y))
            .Append(TitleNeonLayout.Footer.CheckBounds.Center))
        {
            Click(stage, at);
            Assert.Equal(0, Focus(stage));
        }

        Assert.False(Prompt(stage).IsOpen);
        _stages.VerifyNoOtherCalls();
    }

    [Fact]
    public void Mouse_OnTheClassicLayout_ShouldUseTheClassicRowsOnly()
    {
        _theme = SkinTheme.Empty;
        var (stage, _) = Activated();

        for (int i = 2; i >= 0; i--)
        {
            Hover(stage, ClassicRows[i]);
            Assert.Equal(i, Focus(stage));
        }
        Click(stage, TitleNeonLayout.Menu.HitBounds(1).Center);
        Assert.Equal(0, Focus(stage));
        _stages.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestingPointer_ShouldNotTakeTheFocusUntilItMovesOrClicks(bool neon)
    {
        _theme = neon ? Neon : SkinTheme.Empty;
        var (stage, _) = Activated();
        Point On(int entry) => neon ? TitleNeonLayout.Menu.HitBounds(entry).Center : ClassicRows[entry];

        // Each visit begins with the pointer already lying on EXIT.
        void VisitAgain()
        {
            stage.Deactivate();
            stage.MouseNow = Mouse(On(2), pressed: false);
            stage.Activate();
            Frame(stage, On(2), pressed: false);
            Frame(stage, On(2), pressed: false);
            Assert.Equal(0, Focus(stage));
        }

        VisitAgain();
        Frame(stage, On(2) + new Point(1, 0), pressed: false);
        Assert.Equal(2, Focus(stage));

        VisitAgain();
        Frame(stage, On(2), pressed: true);
        Assert.Equal(2, Focus(stage));
        Assert.True(Prompt(stage).IsOpen);
    }

    [Fact]
    public void SkinChange_ShouldTakeEffectOnTheNextVisitInBothDirections()
    {
        var (stage, _) = Activated();
        foreach (var neon in new[] { false, true })
        {
            stage.Deactivate();
            Assert.Null(View(stage));
            _theme = neon ? Neon : SkinTheme.Empty;
            stage.Activate();

            Assert.Equal(neon, View(stage) != null);
            SetPrivateField(stage, "_currentMenuIndex", 0);
            Hover(stage, neon ? TitleNeonLayout.Menu.HitBounds(1).Center : ClassicRows[1]);
            Assert.Equal(1, Focus(stage));
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void VisitingTwice_ShouldLeaveNothingHeld(bool neon, bool deactivateLast)
    {
        _theme = neon ? Neon : SkinTheme.Empty;
        var (stage, _) = Activated();
        stage.Deactivate();
        stage.Activate();
        if (deactivateLast)
            stage.Deactivate();

        stage.Dispose();

        _skin.AssertNothingHeld();
    }

    [Fact]
    public void QuitPrompt_ShouldKeepTheMouseFromTheNeonButtons()
    {
        var (stage, _) = Activated();
        Frame(stage, TitleNeonLayout.Menu.HitBounds(2).Center, pressed: true);
        Assert.True(Prompt(stage).IsOpen);

        Frame(stage, TitleNeonLayout.Menu.HitBounds(0).Center, pressed: false);
        Assert.True(Prompt(stage).IsOpen);
        Assert.Equal(2, Focus(stage));

        // A click beside the prompt cancels it and does nothing else.
        Frame(stage, TitleNeonLayout.Menu.HitBounds(0).Center, pressed: true);
        Assert.False(Prompt(stage).IsOpen);
        Assert.Equal(2, Focus(stage));
        _stages.VerifyNoOtherCalls();
    }

    [Fact]
    public void CrashNotice_ShouldTakeClicksBeforeTheNeonButtons()
    {
        var (stage, _) = Activated(inbox: InboxWithOneReport());
        var notice = GetPrivateField<CrashReportNotification>(stage, "_crashReportNotification")!;
        Assert.True(notice.IsBannerVisible);

        Frame(stage, new Point(1100, 44), pressed: true);
        Assert.False(notice.IsBannerVisible);
        Frame(stage, TitleNeonLayout.Menu.HitBounds(1).Center, pressed: false);
        Frame(stage, TitleNeonLayout.Menu.HitBounds(1).Center, pressed: true);

        Assert.Equal(0, Focus(stage));
        _stages.VerifyNoOtherCalls();
    }

    [Fact]
    public void UpdateNotice_ShouldTakeClicksBeforeTheNeonButtons()
    {
        var (stage, _) = Activated(updates: UpdatesIn(GameUpdateState.Available));
        var notice = GetPrivateField<GameUpdateNotification>(stage, "_updateNotification")!;
        Assert.True(notice.IsBannerVisible);

        Frame(stage, new Point(1100, 108), pressed: true);
        Assert.True(notice.IsOpen);
        Frame(stage, TitleNeonLayout.Menu.HitBounds(1).Center, pressed: false);
        Frame(stage, TitleNeonLayout.Menu.HitBounds(1).Center, pressed: true);

        Assert.True(notice.IsOpen);
        Assert.Equal(0, Focus(stage));
        _stages.VerifyNoOtherCalls();
    }

    [Fact]
    public void UpdateDownload_ShouldKeepTheMouseFromTheNeonButtons()
    {
        var (stage, _) = Activated(updates: UpdatesIn(GameUpdateState.Downloading));

        Frame(stage, TitleNeonLayout.Menu.HitBounds(1).Center, pressed: false);
        Frame(stage, TitleNeonLayout.Menu.HitBounds(1).Center, pressed: true);

        Assert.Equal(0, Focus(stage));
        _stages.VerifyNoOtherCalls();
    }

    private (TestStage Stage, StageGame Game) Activated(
        NeonSkinMock? skin = null, ICrashReportInbox? inbox = null, IGameUpdateService? updates = null)
    {
        skin ??= _skin;
        skin.Resources.SetupGet(r => r.CurrentTheme).Returns(() => _theme);
        var game = new StageGame(skin.Resources.Object, inbox, updates);
        var stage = new TestStage(game) { StageManager = _stages.Object };
        stage.Activate();
        return (stage, game);
    }

    private IEnumerable<string> AskedTextures() => _skin.Resources.Invocations
        .Where(call => call.Method.Name == nameof(IResourceManager.TryLoadTexture))
        .Select(call => (string)call.Arguments[0]!).ToList();

    private static NeonTitleView? View(TitleStage stage) => GetPrivateField<NeonTitleView>(stage, "_neonView");

    private static int Focus(TitleStage stage) => GetPrivateField<int>(stage, "_currentMenuIndex");

    private static ConfirmPrompt Prompt(TitleStage stage) => GetPrivateField<ConfirmPrompt>(stage, "_quitPrompt")!;

    private static void Hover(TitleStage stage, Point at)
    {
        SetMouse(stage, at, pressed: false);
        InvokePrivateMethod(stage, "HandleMouseInput");
    }

    private static void Click(TitleStage stage, Point at)
    {
        SetMouse(stage, at, pressed: true);
        InvokePrivateMethod(stage, "HandleMouseInput");
    }

    /// <summary>One whole update of the stage, faded in, with the mouse there.</summary>
    private static void Frame(TestStage stage, Point at, bool pressed)
    {
        SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
        InvokePrivateMethod(stage, "OnFirstUpdate", 0.016);
        stage.MouseNow = Mouse(at, pressed);
        InvokePrivateMethod(stage, "OnUpdate", 0.016);
    }

    private static void SetMouse(TitleStage stage, Point at, bool pressed)
    {
        SetPrivateField(stage, "_previousMouseState", Mouse(at, pressed: false));
        SetPrivateField(stage, "_currentMouseState", Mouse(at, pressed));
    }

    private static MouseState Mouse(Point at, bool pressed) => new(
        at.X, at.Y, 0, pressed ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
        ButtonState.Released, ButtonState.Released, ButtonState.Released);

    private static ICrashReportInbox InboxWithOneReport()
    {
        var report = new CrashReportSummary(
            "report-1", DateTimeOffset.UnixEpoch, "build-1", "Linux", "x64", "Title",
            "System.InvalidOperationException", "report-1.txt");
        var inbox = new Mock<ICrashReportInbox>();
        inbox.Setup(i => i.GetReports())
            .Returns(new List<CrashReportInboxItem> { new(report, IsAcknowledged: false) });
        return inbox.Object;
    }

    private static IGameUpdateService UpdatesIn(GameUpdateState state)
    {
        var updates = new Mock<IGameUpdateService>();
        updates.Setup(u => u.GetSnapshot()).Returns(new GameUpdateSnapshot(
            state, "1.2.3", "https://example.com/installer.exe", "sha256:" + new string('a', 64), null, null));
        return updates.Object;
    }

    /// <summary>The real stage without a graphics device: it never draws here.</summary>
    private sealed class TestStage : TitleStage
    {
        public TestStage(IStageGame game) : base(game)
        {
        }

        public MouseState MouseNow { get; set; }

        protected override MouseState ReadMouse() => MouseNow;

        protected override SpriteBatch CreateTitleSpriteBatch(GraphicsDevice graphicsDevice) => null!;
    }

    private sealed class StageGame : IStageGame
    {
        public StageGame(IResourceManager resources, ICrashReportInbox? inbox, IGameUpdateService? updates)
        {
            ResourceManager = resources;
            CrashReportInbox = inbox ?? new Mock<ICrashReportInbox>().Object;
            GameUpdateService = updates ?? DisabledGameUpdateService.Instance;
        }

        public GraphicsDevice GraphicsDevice => null!;
        public IStageManager StageManager => null!;
        public IConfigManager ConfigManager { get; } = new ConfigManager();
        public IInputManager InputManager { get; } = new FakeInputManager();
        public IGraphicsManager GraphicsManager => null!;
        public IResourceManager ResourceManager { get; }
        public ICrashReportInbox CrashReportInbox { get; }
        public IGameUpdateService GameUpdateService { get; }
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
        public int ExitRequests { get; private set; }
        public bool CanPerformStageTransition() => true;
        public void MarkStageTransition()
        {
        }
        public Point? MapMouseToVirtual(Point windowPoint) => windowPoint;
        public ITextInputSource? GetTextInputSource() => null;
        public void RequestExit() => ExitRequests++;
    }
}
