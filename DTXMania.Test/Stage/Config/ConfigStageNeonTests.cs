#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.Utilities;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage.Config;

/// <summary>
/// The config stage on a CX Neon skin (DTXCX-91) through a real activation without a graphics
/// device: the view opt-in and fallback, skin changes while the screen is open, the order of
/// the Drums settings, Tab, and value editing on both layouts.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ConfigStageNeonTests
{
    private const string Mapping = "Drum Key Mapping";
    private const string Unavailable = "CX Neon config screen unavailable";

    public static IEnumerable<object[]> EveryConfigFile() =>
        NeonSkinMock.ConfigArtFiles().Select(path => new object[] { path });

    // The faces the layout is measured in, each at its own baked size.
    public static IEnumerable<object[]> EveryLayoutFont() => new[]
    {
        new object[] { "Kanit-Black", 19 },
        new object[] { "Kanit-Bold", 15 },
        new object[] { "Kanit-Bold", 13 },
        new object[] { "Kanit-Medium", 13 }
    };

    // --- layout choice and fallback -----------------------------------------

    [Fact]
    public void Activate_OnNeonTheme_ShouldDrawTheViewAndLoadNothingClassic()
    {
        using var screen = new Screen();

        screen.Stage.Activate();
        screen.Draw();

        Assert.NotNull(screen.View);
        Assert.Equal(new[] { "neon", "begin", "end" }, screen.Stage.DrawEvents);
        Assert.Empty(screen.Log);
        screen.Skin.Resources.Verify(
            r => r.TryLoadTexture(TexturePath.ConfigBackground, out It.Ref<ITexture>.IsAny), Times.Never);

        screen.Stage.Deactivate();

        Assert.Null(screen.View);
        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_OnClassicTheme_ShouldNotAskForTheNeonView()
    {
        using var screen = new Screen(neon: false);

        screen.Stage.Activate();
        screen.Draw();

        Assert.Null(screen.View);
        Assert.DoesNotContain("neon", screen.Stage.DrawEvents);
        Assert.Empty(screen.Log);
        screen.Skin.Resources.Verify(
            r => r.TryLoadTexture(It.Is<string>(path => path.Contains("neon")), out It.Ref<ITexture>.IsAny),
            Times.Never);
    }

    [Theory]
    [MemberData(nameof(EveryConfigFile))]
    public void Activate_WithOneFileMissing_ShouldLogOnceAndStayClassic(string path)
    {
        using var screen = new Screen(new NeonSkinMock { Missing = path });

        screen.Stage.Activate();
        screen.Draw();

        AssertClassic(screen);
        Assert.Equal($"{Unavailable}: missing {path}", Assert.Single(screen.Log));
    }

    [Theory]
    [InlineData(TexturePath.NeonConfigValue, 80, 75)]
    [InlineData(TexturePath.NeonConfigArrows, 24, 24)]
    public void Activate_WithArtThatIsCutUpInAnotherSize_ShouldLogOnceAndStayClassic(
        string path, int width, int height)
    {
        var skin = new NeonSkinMock();
        skin.Sizes[path] = new Point(width, height);
        using var screen = new Screen(skin);

        screen.Stage.Activate();
        screen.Draw();

        AssertClassic(screen);
        Assert.StartsWith($"{Unavailable}: {path} is not", Assert.Single(screen.Log));
    }

    [Fact]
    public void Draw_WithoutSettings_ShouldDrawNothingAndKeepTheView()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        screen.Categories.Clear();

        screen.Draw();

        Assert.Null(screen.Stage.Content);
        Assert.NotNull(screen.View);
        Assert.Empty(screen.Log);
    }

    [Theory]
    [MemberData(nameof(EveryLayoutFont))]
    public void Activate_WithAFontMissingOrInAnotherSize_ShouldLogOnceAndStayClassic(string family, int size)
    {
        using var missing = new Screen(new NeonSkinMock { MissingFont = (family, size), OfferDefaultFont = true });
        using var resized = new Screen(new NeonSkinMock
        {
            FontSize = (name, wanted) => name == family && wanted == size ? wanted + 1 : wanted
        });

        foreach (var screen in new[] { missing, resized })
        {
            screen.Stage.Activate();

            AssertClassic(screen);
            Assert.StartsWith(Unavailable, Assert.Single(screen.Log));
        }
    }

    [Fact]
    public void Draw_WhenTheViewFails_ShouldDrawClassicInTheSameFrame()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        screen.Stage.NeonDraw = () => throw new InvalidOperationException("draw failed");
        screen.Press(Keys.Down, Keys.Enter);
        Assert.Equal(Mapping, screen.Selected);

        screen.Draw();

        AssertClassic(screen);
        Assert.Contains("background", screen.Stage.DrawEvents);
        Assert.StartsWith(Unavailable, Assert.Single(screen.Log));
        Assert.Equal(Mapping, screen.Items(1)[^1].Name);
        // The list stands at the row's new place at once instead of sliding there.
        Assert.Equal(screen.Categories[1].SelectedIndex, GetPrivateField<double>(screen.Stage, "_itemScroll"));
        screen.Update();
        Assert.Equal(Mapping, screen.Selected);
    }

    [Fact]
    public void ActivateAndDeactivateTwice_ShouldHoldNothing()
    {
        using var screen = new Screen();
        for (int visit = 0; visit < 2; visit++)
        {
            screen.Stage.Activate();
            Assert.NotNull(screen.View);
            screen.Stage.Deactivate();
        }

        screen.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Draw_WithAPanelOpen_ShouldDrawItInItsOwnBatchAfterTheView()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        var panel = new Mock<IConfigOverlayPanel>();
        panel.SetupGet(p => p.IsActive).Returns(true);
        panel.Setup(p => p.Draw(
                It.IsAny<SpriteBatch>(), It.IsAny<IFont?>(), It.IsAny<IFont?>(), It.IsAny<Texture2D?>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<IFont?>(), It.IsAny<IFont?>()))
            .Callback(() => screen.Stage.DrawEvents.Add("panel"));
        SetPrivateField(screen.Stage, "_activePanel", panel.Object);

        screen.Draw();

        Assert.Equal(new[] { "neon", "begin", "panel", "end" }, screen.Stage.DrawEvents);
    }

    // --- the content the view gets ------------------------------------------

    [Fact]
    public void Draw_ShouldHandTheViewFocusEditingAndStatus()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        SetPrivateField(screen.Stage, "_importStatus", "Importing 3/9");
        screen.Draw();
        var categories = screen.Stage.Content!;
        SetPrivateField(screen.Stage, "_songFolderStatus", "Reloading songs");
        screen.Press(Keys.Enter, Keys.Down, Keys.Down, Keys.Down, Keys.Enter);
        screen.Draw();
        var editing = screen.Stage.Content!;

        Assert.Equal((0, null, false, "Importing 3/9"),
            (categories.Category, categories.BrightRow, categories.Editing, categories.Status));
        Assert.Equal((0, 3, true, "Reloading songs"),
            (editing.Category, editing.BrightRow, editing.Editing, editing.Status));
        Assert.Equal("Input Adjust", editing.Rows[3].Name);
    }

    // --- order of the Drums settings ----------------------------------------

    [Fact]
    public void DrumsItems_ShouldOnlyMoveDrumKeyMappingOnNeon()
    {
        using var neon = new Screen();
        using var classic = new Screen(neon: false);
        neon.Stage.Activate();
        classic.Stage.Activate();

        var neonNames = neon.Items(1).Select(item => item.Name).ToList();
        var classicNames = classic.Items(1).Select(item => item.Name).ToList();

        Assert.Equal(Mapping, neonNames[0]);
        Assert.Equal(Mapping, classicNames[^1]);
        Assert.Equal(classicNames.SkipLast(1), neonNames.Skip(1));
        Assert.Equal(classic.Items(0).Select(item => item.Name), neon.Items(0).Select(item => item.Name));
    }

    // --- skin changes -------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkinChange_ShouldFollowTheNewSkinsLayoutAndKeepTheFocus(bool duringAnEdit)
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        // Leave another Drums setting focused, then go to the Skin row.
        screen.Press(Keys.Down, Keys.Enter, Keys.Down, Keys.Down, Keys.Escape, Keys.Up, Keys.Enter);
        screen.Press(Keys.Down, Keys.Down, Keys.Down, Keys.Down);
        Assert.Equal("Skin", screen.Selected);
        if (duringAnEdit)
            screen.Press(Keys.Enter);
        var before = screen.Values();
        var first = screen.View!;

        screen.Press(Keys.Right);

        Assert.Equal("NxSkin", screen.SelectedValue);
        Assert.Null(screen.View);
        Assert.True(GetPrivateField<bool>(first, "_released"));
        screen.Skin.AssertNothingHeld();
        Assert.Equal(Mapping, screen.Items(1)[^1].Name);
        AssertKept();

        screen.Press(Keys.Left);

        Assert.Equal("Default", screen.SelectedValue);
        Assert.NotNull(screen.View);
        Assert.NotSame(first, screen.View);
        Assert.Equal(Mapping, screen.Items(1)[0].Name);
        AssertKept();
        Assert.DoesNotContain(screen.Log, line => line.Contains("unavailable"));

        void AssertKept()
        {
            Assert.Equal("Skin", screen.Selected);
            Assert.Equal(duringAnEdit, screen.Editing);
            Assert.Equal("Lane Display", screen.Categories[1].SelectedItem!.Name);
            Assert.Equal(before, screen.Values());
        }
    }

    [Fact]
    public void SkinChange_BeforeTheFirstVisitToDrums_ShouldKeepDrumsAtItsFirstRow()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        // Passing Drums in the category list is not a visit.
        screen.Press(Keys.Down, Keys.Up, Keys.Enter, Keys.Down, Keys.Down, Keys.Down, Keys.Down);
        Assert.Equal("Skin", screen.Selected);

        screen.Press(Keys.Right);
        Assert.Null(screen.View);
        Assert.Equal(0, screen.Categories[1].SelectedIndex);

        screen.Press(Keys.Left);
        Assert.NotNull(screen.View);
        Assert.Equal(0, screen.Categories[1].SelectedIndex);

        screen.Press(Keys.Right, Keys.Escape, Keys.Down, Keys.Enter);
        Assert.Equal("Scroll Speed", screen.Selected);
    }

    [Fact]
    public void SkinChange_AfterChoosingTheFirstDrumsRow_ShouldKeepThatSetting()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        screen.Press(Keys.Down, Keys.Enter);
        Assert.Equal(Mapping, screen.Selected);

        screen.Press(Keys.Escape, Keys.Up, Keys.Enter, Keys.Down, Keys.Down, Keys.Down, Keys.Down, Keys.Right);

        Assert.Null(screen.View);
        Assert.Equal(Mapping, screen.Categories[1].SelectedItem!.Name);
    }

    [Fact]
    public void SkinChange_ThatFails_ShouldKeepSkinAndLayout()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        screen.Press(Keys.Enter, Keys.Down, Keys.Down, Keys.Down, Keys.Down);
        var view = screen.View;
        screen.RemoveNxSkin();

        screen.Press(Keys.Right);

        Assert.Equal(("Skin", "Default"), (screen.Selected, screen.SelectedValue));
        Assert.Same(view, screen.View);
        Assert.False(GetPrivateField<bool>(view!, "_released"));
        Assert.Equal(Mapping, screen.Items(1)[0].Name);
    }

    // --- editing on both layouts --------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Editing_ShouldStepStopAtTheLimitsAndEndOnTheSameRow(bool neon)
    {
        using var screen = new Screen(neon: neon);
        screen.Stage.Activate();
        screen.Press(Keys.Enter, Keys.Down, Keys.Down, Keys.Down);
        Assert.Equal("Input Adjust", screen.Selected);

        screen.Press(Keys.Enter, Keys.Up, Keys.Right, Keys.Up, Keys.Down);
        Assert.Equal((true, 2), (screen.Editing, screen.Config.InputAdjustMs));
        screen.Press(Keys.Enter);
        Assert.Equal((false, "Input Adjust"), (screen.Editing, screen.Selected));

        screen.Press(Keys.Enter, Keys.Left, Keys.Escape);
        Assert.Equal((false, "Input Adjust", 1), (screen.Editing, screen.Selected, screen.Config.InputAdjustMs));

        screen.Press(Keys.Right, Keys.Right, Keys.Left);
        Assert.Equal((false, 2), (screen.Editing, screen.Config.InputAdjustMs));

        screen.Press(Keys.Enter);
        screen.Press(Enumerable.Repeat(Keys.Up, 120).ToArray());
        int highest = screen.Config.InputAdjustMs;
        screen.Press(Keys.Up);
        Assert.Equal(highest, screen.Config.InputAdjustMs);
        screen.Press(Enumerable.Repeat(Keys.Down, 240).ToArray());
        int lowest = screen.Config.InputAdjustMs;
        screen.Press(Keys.Down);
        Assert.Equal(lowest, screen.Config.InputAdjustMs);
        Assert.True(lowest < 0 && highest > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activate_OnAnOnOffSetting_ShouldToggleWithOneHit(bool neon)
    {
        using var screen = new Screen(neon: neon);
        screen.Stage.Activate();
        screen.Press(Keys.Enter, Keys.Down, Keys.Down);
        bool before = screen.Config.VSyncWait;

        screen.Press(Keys.Enter);

        Assert.Equal(("VSync Wait", false, !before), (screen.Selected, screen.Editing, screen.Config.VSyncWait));
    }

    // --- Tab ----------------------------------------------------------------

    [Fact]
    public void Tab_OnTheCategories_ShouldSwitchBetweenSystemAndDrums()
    {
        using var screen = new Screen();
        screen.Stage.Activate();

        screen.Press(Keys.Tab);
        Assert.Equal((1, true), (screen.Category, screen.FocusOnCategories));
        screen.Press(Keys.Tab);
        Assert.Equal((0, true), (screen.Category, screen.FocusOnCategories));
        screen.Press(Keys.Up);
        Assert.Equal(2, screen.Category);
        screen.Press(Keys.Tab);
        Assert.Equal((0, true), (screen.Category, screen.FocusOnCategories));
    }

    [Fact]
    public void Tab_OnTheRows_ShouldKeepTheFocusThereAndEachCategorysRow()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        screen.Press(Keys.Enter, Keys.Down, Keys.Down);

        screen.Press(Keys.Tab);
        Assert.Equal((1, false), (screen.Category, screen.FocusOnCategories));
        Assert.Equal(screen.Items(1)[0].Name, screen.Selected);
        screen.Press(Keys.Down, Keys.Tab);
        Assert.Equal((0, "VSync Wait"), (screen.Category, screen.Selected));
        screen.Press(Keys.Tab);
        Assert.Equal((1, screen.Items(1)[1].Name), (screen.Category, screen.Selected));
    }

    [Fact]
    public void Tab_OnTheClassicLayout_ShouldDoNothing()
    {
        using var screen = new Screen(neon: false);
        screen.Stage.Activate();

        screen.Press(Keys.Tab);
        Assert.Equal((0, true), (screen.Category, screen.FocusOnCategories));
        screen.Press(Keys.Enter, Keys.Down, Keys.Down, Keys.Tab);
        Assert.Equal((0, false, "VSync Wait"), (screen.Category, screen.FocusOnCategories, screen.Selected));
    }

    [Fact]
    public void Tab_Held_ShouldSwitchOnce()
    {
        using var screen = new Screen();
        screen.Stage.Activate();

        screen.Hold(Keys.Tab);
        screen.Update();
        screen.Update();

        Assert.Equal(1, screen.Category);
    }

    [Fact]
    public void Tab_DuringAnEdit_ShouldDoNothing()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        screen.Press(Keys.Enter, Keys.Down, Keys.Down, Keys.Down, Keys.Enter);

        screen.Press(Keys.Tab);

        Assert.Equal((0, "Input Adjust", true), (screen.Category, screen.Selected, screen.Editing));
    }

    [Fact]
    public void Tab_WithAlt_ShouldBeLeftToTheSystemsWindowSwitch()
    {
        using var screen = new Screen();
        screen.Stage.Activate();

        screen.Hold(Keys.LeftAlt);
        screen.Press(Keys.Tab);

        Assert.Equal(0, screen.Category);
    }

    [Fact]
    public void Tab_WithAPanelOpen_ShouldDoNothing()
    {
        using var screen = new Screen();
        screen.Stage.Activate();
        var panel = new Mock<IConfigOverlayPanel>();
        panel.SetupGet(p => p.IsActive).Returns(true);
        SetPrivateField(screen.Stage, "_activePanel", panel.Object);

        screen.Press(Keys.Tab);

        Assert.Equal(0, screen.Category);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tab_BoundToASystemAction_ShouldOnlyDoThatAction(bool neon)
    {
        using var screen = new Screen(neon: neon);
        screen.Input.SetKeyMapping(Keys.Tab, InputCommandType.MoveUp);
        screen.Stage.Activate();

        screen.Press(Keys.Tab);

        Assert.Equal(2, screen.Category);
    }

    private static void AssertClassic(Screen screen)
    {
        Assert.Null(screen.View);
        screen.Skin.AssertNothingHeld();
    }

    private sealed class ScreenStage : ConfigStage
    {
        public ScreenStage(IStageGame game)
            : base(game, () => new FfmpegRuntimeAvailability(true, null, null), () => Mock.Of<IFolderPickerService>())
        {
        }

        public List<string> DrawEvents { get; } = new();
        public Action? NeonDraw { get; set; }
        public NeonConfigContent? Content { get; private set; }

        protected override void InitializeGraphics()
        {
            SetPrivateField(this, "_resourceManager", _game.ResourceManager);
            InvokePrivateMethod(this, "LoadSkinVisuals");
        }

        internal override void DrawNeonViewCore(NeonConfigView view, SpriteBatch spriteBatch, NeonConfigContent content)
        {
            DrawEvents.Add("neon");
            Content = content;
            NeonDraw?.Invoke();
        }

        protected override void BeginDrawFrame(SpriteBatch spriteBatch) => DrawEvents.Add("begin");
        protected override void EndDrawFrame(SpriteBatch spriteBatch) => DrawEvents.Add("end");
        protected override void DrawConfigBackground(SpriteBatch spriteBatch) => DrawEvents.Add("background");
        protected override void DrawItemList(SpriteBatch spriteBatch) => DrawEvents.Add("items");
        protected override void DrawFilledRectangle(SpriteBatch spriteBatch, Rectangle bounds, Color color)
        {
        }
    }

    private sealed class Screen : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "dtx-config-neon-" + Guid.NewGuid().ToString("N"));
        private readonly ConfigManager _configManager = new();

        public Screen(NeonSkinMock? skin = null, bool neon = true)
        {
            Skin = skin ?? new NeonSkinMock();
            var bundled = SkinManager.ResolveBundledSystemSkinRootFromCandidates(
                AppPaths.GetBundledSystemSkinRootCandidates())!;
            var graphics = Directory.CreateDirectory(Path.Combine(NxSkin, "Graphics"));
            File.WriteAllBytes(Path.Combine(graphics.FullName, "1_background.jpg"), new byte[] { 0xFF });
            _configManager.Config.SystemSkinRoot = _root;

            var current = bundled;
            var resources = Skin.Resources;
            resources.Setup(r => r.SetSkinPath(It.IsAny<string>())).Callback((string path) => current = path);
            resources.Setup(r => r.GetCurrentEffectiveSkinPath()).Returns(() => current);
            resources.SetupGet(r => r.CurrentTheme).Returns(() => neon && !current.Contains("NxSkin")
                ? SkinTheme.Parse(new[] { "Config.Layout=neon" })
                : SkinTheme.Empty);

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

            var game = new Mock<IStageGame>();
            game.Setup(g => g.ConfigManager).Returns(_configManager);
            game.Setup(g => g.InputManager).Returns(Input);
            game.Setup(g => g.ResourceManager).Returns(resources.Object);
            game.Setup(g => g.LoggerFactory).Returns(loggerFactory.Object);
            Stage = new ScreenStage(game.Object) { StageManager = Mock.Of<IStageManager>() };
        }

        public NeonSkinMock Skin { get; }
        public FakeInputManager Input { get; } = new();
        public List<string> Log { get; } = new();
        public ScreenStage Stage { get; }
        public ConfigData Config => _configManager.Config;

        public NeonConfigView? View => GetPrivateField<NeonConfigView>(Stage, "_neonView");
        public List<ConfigCategory> Categories => GetPrivateField<List<ConfigCategory>>(Stage, "_categories")!;
        public int Category => GetPrivateField<int>(Stage, "_currentCategoryIndex");
        public bool FocusOnCategories => GetPrivateField<bool>(Stage, "_focusOnMenu");
        public string? Selected => Telemetry().ConfigSelectedItem;
        public string? SelectedValue => Telemetry().ConfigSelectedValue;
        public bool Editing => Telemetry().ConfigValueEditing == true;

        private string NxSkin => Path.Combine(_root, "NxSkin");

        public IReadOnlyList<IConfigItem> Items(int category) => Categories[category].Items;

        /// <summary>Every setting's text except the skin's, by name.</summary>
        public List<string> Values() => Categories.SelectMany(category => category.Items)
            .Where(item => item.Name != "Skin").Select(item => item.GetDisplayText()).Order().ToList();

        public void RemoveNxSkin() => Directory.Delete(NxSkin, recursive: true);

        public void Press(params Keys[] keys)
        {
            foreach (var key in keys)
            {
                Hold(key);
                Input.InjectButton($"Key.{key}", false);
                Update();
            }
        }

        public void Hold(Keys key)
        {
            Input.InjectButton($"Key.{key}", true);
            Update();
        }

        public void Update()
        {
            Input.Update();
            Stage.Update(0.016);
        }

        public void Draw()
        {
            SetPrivateField(Stage, "_spriteBatch", CreateUninitializedSpriteBatch());
            InvokePrivateMethod(Stage, "OnDraw", 0.0);
            SetPrivateField(Stage, "_spriteBatch", null);
        }

        public void Dispose()
        {
            Stage.Dispose();
            Input.Dispose();
            try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* best effort */ }
        }

        private GameTelemetrySnapshot Telemetry()
        {
            var telemetry = new GameTelemetrySnapshot();
            Stage.PopulateTelemetry(telemetry);
            return telemetry;
        }
    }
}
