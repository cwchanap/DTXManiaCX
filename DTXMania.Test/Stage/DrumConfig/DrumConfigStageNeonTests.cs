#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.DrumConfig;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using L = DTXMania.Game.Lib.UI.Layout.DrumConfigUILayout;
using N = DTXMania.Game.Lib.UI.Layout.DrumConfigNeonLayout;
using XnaButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace DTXMania.Test.Stage.DrumConfig;

/// <summary>
/// The drum mapping stage on a CX Neon skin (DTXCX-90): real activation, input manager and
/// config, without a graphics device. The input rules run on both layouts.
/// </summary>
[Trait("Category", "Unit")]
[Collection("AppPaths")]
public sealed class DrumConfigStageNeonTests
{
    private const int Snare = 3, HighTom = 4, BassDrum = 5, RightCymbal = 8, Ride = 9, Reset = 10;
    private const string LeftCymbalPad = "MIDI.49";
    private const string SnarePad = "MIDI.38";
    private const string HighTomPad = "MIDI.48";
    private const string LowTomPad = "MIDI.45";
    private const string RightCymbalPad = "MIDI.57";
    private const string RidePad = "MIDI.51";
    private const string FreePad = "MIDI.99";

    /// <summary>On the classic page's reset button, left of the gear that covers its right half here.</summary>
    private static readonly Point ClassicResetOnly = new(L.ResetButton.X + 20, L.ResetButton.Center.Y);

    // --- which layout ---------------------------------------------------------

    [Fact]
    public void Activate_OnNeonTheme_ShouldUseTheNeonViewAndItsAreas()
    {
        using var page = new Page();
        page.Stage.Activate();

        Assert.True(page.IsNeon);
        Assert.Equal(0, page.Stage.ClassicRenderersAsked);
        Assert.Same(DrumConfigAreas.Neon, page.Areas);
        Assert.Equal(N.Status.Idle, page.StatusText);
        Assert.Equal(0, page.Focus);
        Assert.Empty(page.Skin.Log);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("DrumConfig.Layout=classic")]
    [InlineData("Result.Layout=neon")]
    public void Activate_OnAnyOtherTheme_ShouldUseTheClassicPageAndLoadNoNeonFile(string? theme)
    {
        using var page = new Page(theme: theme);
        page.Stage.Activate();

        AssertClassic(page);
        Assert.Empty(page.Skin.Log);
        page.Skin.Resources.Verify(
            r => r.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny), Times.Never);
    }

    public static TheoryData<string> ArtFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in NeonSkinMock.DrumMappingArtFiles())
            data.Add(file);
        return data;
    }

    [Theory]
    [MemberData(nameof(ArtFiles))]
    public void Activate_MissingArt_ShouldUseTheClassicPageLeavingNoReference(string missing)
    {
        using var page = new Page(new NeonSkinMock { Missing = missing, OfferWhiteFallback = true });
        page.Stage.Activate();

        AssertClassic(page);
        Assert.Contains(missing, Assert.Single(page.Skin.Log));
        page.Stage.Deactivate();
        page.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_SheetOfAnotherSize_ShouldUseTheClassicPageLeavingNoReference()
    {
        var skin = new NeonSkinMock();
        skin.Sizes[TexturePath.NeonDrumMapChips] = new Point(575, 56);
        using var page = new Page(skin);
        page.Stage.Activate();

        AssertClassic(page);
        Assert.Contains(TexturePath.NeonDrumMapChips, Assert.Single(page.Skin.Log));
        page.Skin.AssertNothingHeld();
    }

    [Fact]
    public void Activate_MissingOrWrongSizedFont_ShouldUseTheClassicPageLeavingNoReference()
    {
        var skins = new[]
        {
            new NeonSkinMock { MissingFontFamily = "Kanit-Medium", OfferDefaultFont = true },
            new NeonSkinMock { FontSize = (_, size) => size == 19 ? 18 : size },
            new NeonSkinMock { ThrowingTexture = TexturePath.NeonDrumMapRow }
        };
        foreach (var skin in skins)
        {
            using var page = new Page(skin);
            page.Stage.Activate();

            AssertClassic(page);
            Assert.Contains("unavailable", Assert.Single(page.Skin.Log));
            page.Skin.AssertNothingHeld();
        }
    }

    [Fact]
    public void Activate_AfterASkinChange_ShouldChangeTheLayoutBothWaysAndHoldNothing()
    {
        using var page = new Page();
        foreach (var neon in new[] { true, false, true, true, false })
        {
            page.SetTheme(neon ? "DrumConfig.Layout=neon" : null);
            page.Stage.Activate();
            Assert.Equal(neon, page.IsNeon);
            // The other layout's button is not left behind.
            page.Click(neon ? ClassicResetOnly : N.Footer.Reset.Center);
            Assert.False(page.Prompt.IsOpen);
            page.Click(neon ? N.Footer.Reset.Center : L.ResetButton.Center);
            Assert.True(page.Prompt.IsOpen);
            page.Stage.Deactivate();
            page.Skin.AssertNothingHeld();
        }
    }

    private static void AssertClassic(Page page)
    {
        Assert.False(page.IsNeon);
        Assert.Equal(1, page.Stage.ClassicRenderersAsked);
        Assert.Equal(L.ResetButton, page.Areas.Reset);
        Assert.Equal(10, page.Rows.Count);
        Assert.Null(page.Plate);
    }

    // --- the input table, on both layouts --------------------------------------

    [Theory, InlineData(true), InlineData(false)]
    public void Browsing_Pads_ShouldMoveListenAndLeave(bool neon)
    {
        using var page = Page.Open(neon);

        page.Press(LowTomPad);
        Assert.Equal(1, page.Focus);
        page.Press(HighTomPad);
        Assert.Equal(0, page.Focus);
        Assert.False(page.Capture.IsListening);
        foreach (var cymbal in new[] { RightCymbalPad, RidePad })
        {
            page.Press(cymbal);
            Assert.True(page.Capture.IsListening);
            page.Press("Key.Escape");
            Assert.False(page.Capture.IsListening);
        }
        page.RightClick();
        page.VerifyLeft(Times.Never());

        page.Press(LeftCymbalPad);
        page.VerifyLeft(Times.Once());
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Browsing_Escape_ShouldLeave(bool neon)
    {
        using var page = Page.Open(neon);
        page.Press("Key.Escape");
        page.VerifyLeft(Times.Once());
    }

    [Theory, InlineData(true), InlineData(false)]
    public void ListeningStartedByAPad_ShouldTakeOneHitAndLetTheLeftCymbalCancel(bool neon)
    {
        foreach (var pad in new[] { HighTomPad, LowTomPad, RightCymbalPad, RidePad })
        {
            using var page = Page.Open(neon);
            page.Press(RidePad);
            page.Press(pad);
            Assert.False(page.Capture.IsListening);
            Assert.Equal(0, page.LaneOf(pad));
        }

        using var cancelled = Page.Open(neon);
        var before = cancelled.Bindings();
        foreach (Action stop in new Action[]
        {
            () => cancelled.Press(LeftCymbalPad), () => cancelled.Press("Key.Escape"), cancelled.RightClick
        })
        {
            cancelled.Press(RidePad);
            Assert.True(cancelled.Capture.IsListening);
            Assert.Contains("LC/Esc cancels", cancelled.StatusText);
            stop();
            Assert.False(cancelled.Capture.IsListening);
        }
        Assert.Equal(before, cancelled.Bindings());
        cancelled.VerifyLeft(Times.Never());
    }

    [Theory, InlineData(true), InlineData(false)]
    public void ListeningStartedByEnter_ShouldTakeEveryPadUntilEscapeOrARightClick(bool neon)
    {
        using var page = Page.Open(neon);
        page.Press("Key.Down");
        page.Press("Key.Enter");
        foreach (var pad in new[] { HighTomPad, LowTomPad, RightCymbalPad, RidePad, LeftCymbalPad })
        {
            page.Press(pad);
            Assert.True(page.Capture.IsListening);
            Assert.Equal(1, page.LaneOf(pad));
        }
        page.Press("Key.Escape");
        Assert.False(page.Capture.IsListening);
        page.Press("Key.Enter");
        page.RightClick();
        Assert.False(page.Capture.IsListening);
        page.VerifyLeft(Times.Never());
    }

    [Theory, InlineData(true), InlineData(false)]
    public void ResetFocused_Pads_ShouldMoveOrExplainButNeverOpenThePrompt(bool neon)
    {
        using var page = Page.Open(neon);
        page.Press("Key.Up");
        Assert.Equal(Reset, page.Focus);
        page.RightClick();
        foreach (var cymbal in new[] { RightCymbalPad, RidePad })
        {
            page.Press(cymbal);
            Assert.False(page.Prompt.IsOpen);
            Assert.Contains("Reset needs Enter", page.StatusText);
        }
        page.Press(HighTomPad);
        Assert.Equal(Ride, page.Focus);
        page.Press(LowTomPad);
        Assert.Equal(Reset, page.Focus);
        page.Press(LeftCymbalPad);
        page.VerifyLeft(Times.Once());

        using var byKey = Page.Open(neon);
        byKey.Press("Key.Up");
        byKey.Press("Key.Escape");
        byKey.VerifyLeft(Times.Once());
    }

    [Theory, InlineData(true), InlineData(false)]
    public void PromptOpen_ShouldIgnorePadsAndRightClicks(bool neon)
    {
        using var page = Page.Open(neon);
        page.Press("Key.Up");
        page.Press("Key.Enter");
        Assert.True(page.Prompt.IsOpen);
        var before = page.Bindings();
        foreach (var pad in new[] { HighTomPad, LowTomPad, RightCymbalPad, RidePad, LeftCymbalPad })
        {
            page.Press(pad);
            Assert.True(page.Prompt.IsOpen);
            Assert.False(page.Prompt.ConfirmFocused);
        }
        page.RightClick();
        Assert.True(page.Prompt.IsOpen);
        page.Press("Key.Escape");
        Assert.False(page.Prompt.IsOpen);
        Assert.Equal(before, page.Bindings());
        page.VerifyLeft(Times.Never());

        page.Press("Key.Enter");
        page.Press("Key.Right");
        page.Press("Key.Enter");
        Assert.False(page.Prompt.IsOpen);
        Assert.DoesNotContain(page.Bindings(), binding => binding.Key.StartsWith("MIDI.", StringComparison.Ordinal));
        Assert.Contains("reset to defaults", page.StatusText);
    }

    // --- clicks on Neon while browsing ----------------------------------------

    [Fact]
    public void Click_RowPadPictureOrDrum_ShouldSelectAndListen()
    {
        for (int lane = 0; lane < 10; lane++)
        {
            var places = new[]
            {
                N.Rows.NameLeft(lane).ToPoint(), N.Rows.Pencil(lane).Center, N.Kit.PadCenter(lane),
                N.Kit.PadCenter(lane) + new Point(N.Badge.DiskSize / 2 - 1, 0)
            };
            foreach (var place in places)
            {
                using var page = Page.Open(neon: true);
                page.Click(place);
                Assert.Equal(lane, page.Focus);
                Assert.True(page.Capture.IsListening);
                Assert.Equal(lane, page.Capture.Lane);
                page.AssertSameLaneEverywhere(lane);
            }
        }
    }

    [Fact]
    public void Click_KeyCapOrNote_ShouldFocusThatBindingWithoutListening()
    {
        using var page = Page.Open(neon: true);
        page.Bind(BassDrum, "Key.B", "MIDI.33", "MIDI.35");
        page.Frame();

        page.Click(page.Rows[BassDrum].Chips.Single(chip => chip.Kind == DrumChipKind.Midi).Bounds.Center);
        Assert.False(page.Capture.IsListening);
        Assert.Equal("MIDI.33", page.FocusedOnPlate);

        page.Click(page.Rows[BassDrum].Chips.Single(chip => chip.Kind == DrumChipKind.Key).Bounds.Center);
        Assert.False(page.Capture.IsListening);
        Assert.Equal("Key.B", page.FocusedOnPlate);
        page.AssertSameLaneEverywhere(BassDrum);
    }

    [Fact]
    public void Click_PlateChipsAndControls_ShouldEditTheBindingUnderThePointer()
    {
        using var page = Page.Open(neon: true);
        page.Click(page.Rows[Snare].Chips[0].Bounds.Center);
        page.Bind(Snare, "MIDI.40", "MIDI.41");
        page.Frame();

        foreach (var (note, clicks) in new[] { (40, 2), (41, 3) })
        {
            page.Click(page.OnPlate($"MIDI.{note}").Bounds.Center);
            Assert.Equal($"MIDI.{note}", page.FocusedOnPlate);
            for (int i = 0; i < clicks; i++)
                page.Click(page.OnPlate($"MIDI.{note}").Increment.Center);
            page.Click(page.OnPlate($"MIDI.{note}").Decrement.Center);
            Assert.Equal(clicks - 1, page.Config.GetMidiVelocityThreshold(note));
            Assert.Equal($"VEL {clicks - 1}", page.OnPlate($"MIDI.{note}").Velocity);
        }
        Assert.Equal(0, page.Config.GetMidiVelocityThreshold(38));

        page.Click(page.OnPlate("MIDI.40").Bounds.Center);
        page.Click(page.OnPlate("MIDI.40").Remove.Center);
        Assert.Equal(-1, page.LaneOf("MIDI.40"));
        Assert.Equal(Snare, page.LaneOf("MIDI.41"));
        Assert.Equal(Snare, page.LaneOf(SnarePad));
        Assert.False(page.Capture.IsListening);
        Assert.Equal("Removed MIDI 40 from Snare.", page.StatusText);
    }

    [Fact]
    public void Click_ButtonsWhileBrowsing_ShouldDoTheirPart()
    {
        using var page = Page.Open(neon: true);
        page.Press("Key.Down");
        page.Click(N.Plate.Button.Center);
        Assert.True(page.Capture.IsListening);
        Assert.Equal(1, page.Capture.Lane);
        page.Click(N.Plate.Button.Center);
        Assert.False(page.Capture.IsListening);
        Assert.Equal(1, page.Focus);

        page.Click(N.Footer.Reset.Center);
        Assert.True(page.Prompt.IsOpen);
        Assert.Equal(Reset, page.Focus);
        page.Click(ConfirmPrompt.CancelButton.Center);
        Assert.False(page.Prompt.IsOpen);

        // With reset selected the plate has no pencil.
        page.Click(N.Plate.Button.Center);
        Assert.False(page.Capture.IsListening);

        page.VerifyLeft(Times.Never());
        page.Click(N.Header.Gear.Center);
        page.VerifyLeft(Times.Once());
    }

    [Fact]
    public void Click_WhereNothingIsOrTheClassicPageHadAButton_ShouldDoNothing()
    {
        using var page = Page.Open(neon: true);
        var places = N.Footer.Pads.Select(pad => pad.Bounds.Center)
            .Concat(new[]
            {
                ClassicResetOnly, new Point(640, 90), new Point(660, 300), N.Plate.Pad.Center,
                N.Footer.BackIcon.Center, N.Footer.ConfirmIcon.Center, N.Status.Left.ToPoint()
            });
        foreach (var place in places)
        {
            page.Click(place);
            Assert.Equal(0, page.Focus);
            Assert.False(page.Capture.IsListening || page.Prompt.IsOpen, $"{place} did something");
        }
        page.VerifyLeft(Times.Never());
    }

    // --- clicks on Neon while listening ---------------------------------------

    [Fact]
    public void Click_AnotherPadWhileListening_ShouldMoveTheListenThere()
    {
        using var page = Page.Open(neon: true);
        page.Click(N.Rows.NameLeft(Snare).ToPoint());
        foreach (var (lane, place) in new[]
        {
            (Ride, N.Rows.NameLeft(Ride).ToPoint()), (HighTom, page.Rows[HighTom].Chips[0].Bounds.Center),
            (BassDrum, N.Kit.PadCenter(BassDrum))
        })
        {
            page.Click(place);
            Assert.True(page.Capture.IsListening);
            Assert.Equal(lane, page.Capture.Lane);
            page.AssertSameLaneEverywhere(lane);
        }
    }

    [Fact]
    public void Click_ButtonsWhileListening_ShouldOnlyStopIt()
    {
        using var page = Page.Open(neon: true);
        foreach (var button in new[] { N.Header.Gear, N.Plate.Button })
        {
            page.Click(N.Rows.NameLeft(Snare).ToPoint());
            page.Click(button.Center);
            Assert.False(page.Capture.IsListening);
            Assert.Equal(Snare, page.Focus);
            page.VerifyLeft(Times.Never());
        }

        page.Click(N.Rows.NameLeft(Snare).ToPoint());
        page.Click(N.Footer.Reset.Center);
        Assert.False(page.Capture.IsListening);
        Assert.True(page.Prompt.IsOpen);
    }

    [Fact]
    public void Click_ListeningPadOrPlateChip_ShouldChangeNothing()
    {
        using var page = Page.Open(neon: true);
        page.Click(N.Rows.NameLeft(Snare).ToPoint());
        var before = page.Bindings();
        Assert.All(page.Plate!.Chips, chip => Assert.False(chip.Focused));

        foreach (var place in new[]
        {
            N.Kit.PadCenter(Snare), page.Rows[Snare].Chips[0].Bounds.Center, page.OnPlate(SnarePad).Bounds.Center,
            new Point(page.OnPlate(SnarePad).Bounds.Right - 8, page.OnPlate(SnarePad).Bounds.Center.Y)
        })
        {
            page.Click(place);
            Assert.True(page.Capture.IsListening);
            Assert.Equal(Snare, page.Capture.Lane);
        }
        Assert.Equal(before, page.Bindings());
    }

    // --- one state everywhere -------------------------------------------------

    [Fact]
    public void Selecting_ByKeyPadOrTab_ShouldShowTheSameLaneOnPlateAndRow()
    {
        using var page = Page.Open(neon: true);
        page.AssertSameLaneEverywhere(0);
        page.Press("Key.Down");
        page.AssertSameLaneEverywhere(1);
        page.Press(LowTomPad);
        page.AssertSameLaneEverywhere(2);
        page.Press("Key.Tab");
        page.AssertSameLaneEverywhere(Snare);

        page.Click(N.Footer.Reset.Center);
        page.Press("Key.Escape");
        Assert.Equal(Reset, page.Focus);
        Assert.Null(page.Plate);
    }

    [Fact]
    public void MovingTheOnlyBinding_ShouldFlagTheOtherPadUntilItIsBoundAgain()
    {
        using var page = Page.Open(neon: true);
        page.Unbind(Ride);
        page.Bind(Ride, RidePad);
        page.Frame();
        Assert.False(N.Rows.IsUnbound(page.Rows[Ride]));

        page.Click(N.Rows.NameLeft(RightCymbal).ToPoint());
        page.Press(RidePad);
        Assert.True(N.Rows.IsUnbound(page.Rows[Ride]));
        Assert.Equal(
            "Moved MIDI 51 from Ride to Right cymbal. Ride has no binding now.", page.StatusText);

        page.Click(N.Rows.NameLeft(Ride).ToPoint());
        page.Press(FreePad);
        Assert.False(N.Rows.IsUnbound(page.Rows[Ride]));
        Assert.Equal("Added MIDI 99 to Ride.", page.StatusText);

        // The right cymbal keeps another binding, so losing this one is no loss.
        page.Press(RidePad);
        Assert.False(N.Rows.IsUnbound(page.Rows[RightCymbal]));
        Assert.Equal("Moved MIDI 51 from Right cymbal to Ride.", page.StatusText);
    }

    [Fact]
    public void Capturing_ShouldKeepTheNewBindingInViewOnThePlate()
    {
        using var page = Page.Open(neon: true);
        page.Click(N.Rows.NameLeft(Snare).ToPoint());
        for (int note = 100; note < 112; note++)
        {
            page.Press($"MIDI.{note}");
            Assert.Contains(page.Plate!.Chips, chip => chip.ButtonId == $"MIDI.{note}");
        }
        Assert.True(page.Plate!.HiddenCount > 0);
        page.Press("Key.Escape");
        Assert.Equal("MIDI.111", page.FocusedOnPlate);
    }

    [Fact]
    public void HiddenBindings_ShouldBeHintedAtAndReachableWithRight()
    {
        using var page = Page.Open(neon: true);
        page.Bind(Snare, Enumerable.Range(100, 12).Select(note => $"MIDI.{note}").ToArray());
        page.Click(N.Rows.NameLeft(Snare).ToPoint());
        page.Press("Key.Escape");
        Assert.True(page.Plate!.HiddenCount > 0);
        Assert.Equal(N.Status.IdleOverflow, page.StatusText);

        int count = page.Plate.Chips.Count + page.Plate.HiddenCount;
        var reached = new HashSet<string?> { page.FocusedOnPlate };
        for (int press = 1; press < count; press++)
        {
            page.Press("Key.Right");
            reached.Add(page.FocusedOnPlate);
        }
        Assert.Equal(page.Bindings().Where(entry => entry.Value == Snare).Select(entry => entry.Key), reached.Order(StringComparer.Ordinal));

        page.Press("Key.Down");
        Assert.Equal(N.Status.Idle, page.StatusText);
    }

    // --- harness --------------------------------------------------------------

    private sealed class PageStage : DrumConfigStage
    {
        public PageStage(IStageGame game) : base(game)
        {
        }

        public int ClassicRenderersAsked { get; private set; }

        protected override SpriteBatch? CreateSpriteBatch() => null;

        protected override DrumConfigRenderer? CreateClassicRenderer()
        {
            ClassicRenderersAsked++;
            return null;
        }
    }

    /// <summary>The page with a real config and input manager; the pads raise their menu commands as in the game.</summary>
    private sealed class Page : IDisposable
    {
        private readonly Mock<IStageManager> _stages = new();
        private readonly TestMidiInputDevice _kit = new("kit", "Test kit");
        private readonly InputManager _input;

        public Page(NeonSkinMock? skin = null, string? theme = "DrumConfig.Layout=neon")
        {
            Skin = skin ?? new NeonSkinMock();
            SetTheme(theme);
            Config = InputManagerTestFactory.CreateIsolatedConfigManager();
            _input = InputManagerTestFactory.CreateRealInputManager(Config, new TestMidiDeviceBackend(_kit));
            _input.PadCommandResolver = lane => DrumPadSystemKeys.GetCommand(StageType.DrumConfig, lane);
            Bind(0, LeftCymbalPad);
            Bind(Snare, SnarePad);
            Bind(HighTom, HighTomPad);
            Bind(6, LowTomPad);
            Bind(RightCymbal, RightCymbalPad);
            Bind(Ride, RidePad);

            var loggers = new Mock<ILoggerFactory>();
            loggers.Setup(factory => factory.CreateLogger(It.IsAny<string>())).Returns(Skin.Logger);
            var game = new Mock<IStageGame>();
            game.SetupGet(g => g.ConfigManager).Returns(Config);
            game.SetupGet(g => g.InputManager).Returns(_input);
            game.SetupGet(g => g.ResourceManager).Returns(Skin.Resources.Object);
            game.SetupGet(g => g.LoggerFactory).Returns(loggers.Object);
            game.Setup(g => g.MapMouseToVirtual(It.IsAny<Point>())).Returns((Point point) => point);
            Stage = new PageStage(game.Object) { StageManager = _stages.Object };
        }

        public static Page Open(bool neon)
        {
            var page = new Page(theme: neon ? "DrumConfig.Layout=neon" : null);
            page.Stage.Activate();
            Assert.Equal(neon, page.IsNeon);
            return page;
        }

        public NeonSkinMock Skin { get; }
        public ConfigManager Config { get; }
        public PageStage Stage { get; }

        public bool IsNeon => Field<NeonDrumConfigView>("_neonView") != null;
        public int Focus => Field<int>("_focusIndex");
        public DrumConfigAreas Areas => Field<DrumConfigAreas>("_areas")!;
        public DrumCaptureSession Capture => Field<DrumCaptureSession>("_capture")!;
        public ConfirmPrompt Prompt => Field<ConfirmPrompt>("_resetPrompt")!;
        public IReadOnlyList<DrumBindingRow> Rows => Field<IReadOnlyList<DrumBindingRow>>("_rows")!;
        public DrumBindingRow? Plate => Field<DrumBindingRow>("_plate");
        public string? FocusedOnPlate => Plate?.Chips.Where(chip => chip.Focused).Select(chip => chip.ButtonId).SingleOrDefault();
        public string StatusText
        {
            get
            {
                var line = ReflectionHelpers.InvokePrivateMethod<DrumStatusLine>(Stage, "BuildStatusLine");
                return line.Text + line.Emphasis + line.Suffix;
            }
        }

        private T? Field<T>(string name) => ReflectionHelpers.GetPrivateField<T>(Stage, name);

        public void SetTheme(string? line) => Skin.Resources.SetupGet(r => r.CurrentTheme)
            .Returns(line == null ? SkinTheme.Empty : SkinTheme.Parse(new[] { line }));

        public void Bind(int lane, params string[] buttons) => Edit(map =>
        {
            foreach (var button in buttons)
                map.BindButton(button, lane);
        });

        public void Unbind(int lane) => Edit(map =>
        {
            foreach (var button in map.ButtonToLane.Where(entry => entry.Value == lane).Select(entry => entry.Key).ToList())
                map.UnbindButton(button);
        });

        private void Edit(Action<KeyBindings> edit)
        {
            var map = _input.KeyBindings.Clone();
            edit(map);
            Config.SetKeyBindings(map);
        }

        public int LaneOf(string button) => _input.KeyBindings.GetLane(button);

        public List<KeyValuePair<string, int>> Bindings() =>
            _input.KeyBindings.ButtonToLane.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList();

        public DrumChip OnPlate(string button) => Plate!.Chips.Single(chip => chip.ButtonId == button);

        /// <summary>One frame with the button pressed, then its release.</summary>
        public void Press(string button)
        {
            Send(button, true);
            Frame();
            Send(button, false);
        }

        private void Send(string button, bool pressed)
        {
            if (KeyBindings.TryParseMidiButtonId(button, out var note))
                _kit.EmitNote(note, pressed ? 100 : 0, pressed);
            else
                Assert.True(_input.InjectButton(button, pressed));
            _input.Update(0.016);
        }

        public void Frame() => Step(default, false, false);

        public void Click(Point point)
        {
            Step(point, false, false);
            Step(point, true, false);
            Step(point, false, false);
        }

        public void RightClick()
        {
            Step(default, false, true);
            Step(default, false, false);
        }

        private void Step(Point point, bool left, bool right) => ReflectionHelpers.InvokePrivateMethod(
            Stage, "Step", 0.016, new MouseState(
                point.X, point.Y, 0, left ? XnaButtonState.Pressed : XnaButtonState.Released, XnaButtonState.Released,
                right ? XnaButtonState.Pressed : XnaButtonState.Released, XnaButtonState.Released,
                XnaButtonState.Released));

        public void VerifyLeft(Times times) => _stages.Verify(
            stages => stages.ChangeStage(StageType.Config, It.IsAny<IStageTransition>()), times);

        public void AssertSameLaneEverywhere(int lane)
        {
            Assert.Equal(lane, Focus);
            Assert.Equal(lane, Plate!.Lane);
            Assert.Equal(lane, Rows[lane].Lane);
            Assert.Equal(
                Bindings().Where(entry => entry.Value == lane).Select(entry => entry.Key).Order(),
                Plate.Chips.Select(chip => chip.ButtonId).Order());
        }

        public void Dispose()
        {
            Stage.Deactivate();
            _input.Dispose();
        }
    }
}
