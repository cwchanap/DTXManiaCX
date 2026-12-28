#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.DrumConfig;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using N = DTXMania.Game.Lib.UI.Layout.DrumConfigNeonLayout;

namespace DTXMania.Test.UI;

/// <summary>The CX Neon drum mapping screen's places and texts (DTXCX-90), on the real baked fonts.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class DrumConfigNeonLayoutTests
{
    private const int LaneCount = 10;
    private static readonly Rectangle ScreenBox = new(0, 0, 1280, 720);
    private static readonly ConcurrentDictionary<string, SpriteFont> Baked = new();
    private static readonly NeonFontSet Fonts = LoadFonts();

    private static NeonFontSet LoadFonts()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) => new ManagedFont(
                Baked.GetOrAdd(
                    ManagedFont.GetBestSpriteFontAssetName(family, size, FontStyle.Regular).assetName,
                    name => SpriteFontXnb.ReadSpriteFont(
                        Path.Combine(AppContext.BaseDirectory, "Content", name + ".xnb"))),
                family, size));
        return NeonFontSet.TryLoad(resources.Object, null, new[]
        {
            NeonFace.Medium13, NeonFace.Medium19, NeonFace.Bold11, NeonFace.Bold12, NeonFace.Bold13, NeonFace.Bold15,
            NeonFace.Black19, NeonFace.Caps11, NeonFace.Caps13
        }, "drum mapping screen")!;
    }

    private static float Width(NeonTextSlot slot, string text) => slot.Fit(Fonts, text)!.Value.Width(slot.Spacing);

    private static DrumChipSizes Sizes() => N.Chips.Sizes(Width);

    private static DrumBindingRow Summary(params string[] buttons) =>
        N.Rows.Summarize(3, buttons, text => Width(N.Chips.Value, text));

    private static DrumBindingRow Plate(int focused, int velocity, params string[] buttons) =>
        DrumBindingList.LayoutChips(
            5, N.Plate.Box, N.Plate.ChipArea, buttons, _ => velocity, focused, focused, false, Sizes());

    private static string[] Notes(int first, int count) =>
        Enumerable.Range(first, count).Select(note => $"MIDI.{note}").ToArray();

    // --- opt-in ---------------------------------------------------------------

    [Theory]
    [InlineData(null, false)]
    [InlineData("DrumConfig.Layout=classic", false)]
    [InlineData("DrumConfig.Layout=other", false)]
    [InlineData("Result.Layout=neon", false)]
    [InlineData("DrumConfig.Layout=Neon", true)]
    public void UsesNeonLayout_ShouldBeOnlyForTheNamedLayout(string? line, bool expected) =>
        Assert.Equal(expected, N.UsesNeonLayout(
            line == null ? SkinTheme.Empty : SkinTheme.Parse(new[] { line })));

    // --- places ---------------------------------------------------------------

    private static IEnumerable<(string Name, Rectangle Box)> Places()
    {
        yield return ("header", new Rectangle(0, 0, 1280, 73));
        yield return ("kit", N.Kit.Art);
        yield return ("plate", N.Plate.Box);
        yield return ("status", new Rectangle((int)N.Status.Left.X, (int)N.Status.Left.Y - 8, N.Status.MaxWidth, 16));
        yield return ("list heads", new Rectangle(683, 103, 553, 16));
        for (int lane = 0; lane < LaneCount; lane++)
            yield return ($"row {lane}", N.Rows.Box(lane));
        yield return ("footer", new Rectangle(0, 655, 1280, 65));
    }

    [Fact]
    public void Places_ShouldStayOnTheScreenAndOffEachOther()
    {
        var places = Places().ToList();
        for (int i = 0; i < places.Count; i++)
        {
            Assert.True(ScreenBox.Contains(places[i].Box), $"{places[i]} leaves the screen");
            for (int j = i + 1; j < places.Count; j++)
                Assert.False(places[i].Box.Intersects(places[j].Box), $"{places[i]} overlaps {places[j]}");
        }
    }

    [Fact]
    public void PadPictures_ShouldStayInTheirAreaAndOffEachOther()
    {
        for (int lane = 0; lane < LaneCount; lane++)
        {
            Assert.True(N.Kit.Art.Contains(N.Kit.Pad(lane, selected: false)));
            Assert.True(N.Rows.Box(lane).Contains(N.Rows.Pad(lane)));
            Assert.True(N.Rows.Box(lane).Contains(N.Rows.Pencil(lane)));
            for (int other = lane + 1; other < LaneCount; other++)
            {
                float apart = (N.Kit.PadCenter(lane) - N.Kit.PadCenter(other)).ToVector2().Length();
                Assert.True(apart > N.Badge.DiskSize, $"pads {lane} and {other} are {apart} px apart");
            }
        }
    }

    [Fact]
    public void FooterParts_ShouldStayInTheFooterAndOffEachOther()
    {
        var parts = N.Footer.Pads.Select(pad => pad.Bounds)
            .Append(N.Footer.BackIcon).Append(N.Footer.ConfirmIcon).Append(N.Footer.Reset).ToList();
        for (int i = 0; i < parts.Count; i++)
        {
            Assert.True(new Rectangle(0, 655, 1280, 65).Contains(parts[i]));
            for (int j = i + 1; j < parts.Count; j++)
                Assert.False(parts[i].Intersects(parts[j]), $"{parts[i]} overlaps {parts[j]}");
        }
        // The wash darkens whole pads, and never the round arrow, which still works.
        var washes = N.Footer.Washes.Append(N.Footer.LeftCymbalWash).ToList();
        Assert.All(N.Footer.Pads, pad => Assert.Contains(washes, wash => wash.Contains(pad.Bounds.Center)));
        Assert.All(washes, wash => Assert.False(wash.Intersects(N.Footer.Reset)));
    }

    // --- clicks ---------------------------------------------------------------

    [Fact]
    public void Areas_PadPictureDrumAndRow_ShouldAllGiveTheirLane()
    {
        for (int lane = 0; lane < LaneCount; lane++)
        {
            var drum = DrumKitLayout.Pieces[lane].Bounds.Center;
            var classic = DrumConfigUILayout.KitArt;
            var onScreen = new Point(
                N.Kit.Art.X + (int)((drum.X - classic.X) * N.Kit.Art.Width / classic.Width),
                N.Kit.Art.Y + (int)((drum.Y - classic.Y) * N.Kit.Art.Height / classic.Height));

            Assert.Equal(lane, DrumConfigAreas.Neon.HitTestLane(N.Kit.PadCenter(lane)));
            Assert.Equal(lane, DrumConfigAreas.Neon.HitTestLane(onScreen));
            Assert.Equal(lane, DrumConfigAreas.Neon.HitTestLane(N.Rows.Box(lane).Center));
            Assert.Equal(lane, DrumConfigAreas.Neon.HitTestRow(N.Rows.Box(lane).Center));
            Assert.Equal(-1, DrumConfigAreas.Neon.HitTestRow(N.Kit.PadCenter(lane)));
        }
    }

    [Theory]
    [InlineData(640, 90)]  // between header and kit
    [InlineData(683, 176)] // between two rows
    [InlineData(340, 640)] // the status line
    [InlineData(65, 685)]  // a footer pad is a hint, not a button
    public void Areas_EmptyPlaces_ShouldHitNothing(int x, int y)
    {
        var point = new Point(x, y);
        Assert.Equal(-1, DrumConfigAreas.Neon.HitTestLane(point));
        Assert.False(DrumConfigAreas.Neon.Reset.Contains(point));
        Assert.False(DrumConfigAreas.Neon.Exit.Contains(point));
        Assert.False(DrumConfigAreas.Neon.PlateButton.Contains(point));
    }

    [Fact]
    public void Areas_ShouldFollowTheirLayout()
    {
        var classic = DrumConfigAreas.Classic(usesPadIcons: false);
        Assert.Equal(DrumConfigUILayout.ResetButton, classic.Reset);
        Assert.Equal("Left Cymbal", classic.PadNames[0]);
        Assert.False(classic.Exit.Contains(Point.Zero));
        Assert.False(classic.PlateButton.Contains(Point.Zero));

        Assert.Equal(N.PadNames, DrumConfigAreas.Neon.PadNames);
        Assert.Equal(N.Status.Idle, DrumConfigAreas.Neon.IdleStatus);
        // Each button lies on the picture it belongs to.
        Assert.True(N.Footer.Reset.Contains(N.Footer.ResetIcon));
        Assert.True(N.Header.Gear.Contains(N.Header.GearIcon));
        Assert.True(N.Plate.Box.Contains(N.Plate.Button));
        Assert.False(N.Plate.Button.Intersects(N.Plate.ChipArea));
    }

    // --- row summary ----------------------------------------------------------

    [Theory]
    [InlineData("", "", "", 0, true)]
    [InlineData("Key.S", "S", "", 0, false)]
    [InlineData("MIDI.38", "", "38", 0, false)]
    [InlineData("Key.S,MIDI.38", "S", "38", 0, false)]
    [InlineData("Key.B,Key.S,MIDI.33,MIDI.38,MIDI.40", "B+1", "33+2", 0, false)]
    [InlineData("Pad.A", "", "", 1, false)]
    [InlineData("Key.S,Pad.A,Pad.B", "S", "", 2, false)]
    public void Summarize_ShouldShowTheFirstKeyAndNoteAndCountTheRest(
        string buttons, string key, string note, int others, bool unbound)
    {
        var row = Summary(buttons.Split(',', StringSplitOptions.RemoveEmptyEntries));

        string Cell(DrumChipKind kind) => row.Chips.Where(chip => chip.Kind == kind)
            .Select(chip => chip.Value + (chip.More > 0 ? $"+{chip.More}" : "")).SingleOrDefault() ?? "";
        Assert.Equal(key, Cell(DrumChipKind.Key));
        Assert.Equal(note, Cell(DrumChipKind.Midi));
        Assert.Equal(others, row.HiddenCount);
        Assert.Equal(unbound, N.Rows.IsUnbound(row));
        Assert.All(row.Chips, chip => Assert.True(row.Bounds.Contains(chip.Bounds)));
        // A cell never offers an edit; those are on the plate.
        Assert.All(row.Chips, chip => Assert.True(chip.Remove.IsEmpty && chip.Increment.IsEmpty));
    }

    [Fact]
    public void Summarize_ShouldPointAtTheBindingTheCellShows()
    {
        var row = Summary("Key.B", "Key.S", "MIDI.33", "MIDI.38");
        Assert.Equal(new[] { (0, "Key.B"), (2, "MIDI.33") }, row.Chips.Select(chip => (chip.Index, chip.ButtonId)));
    }

    [Fact]
    public void RowTexts_LongestKeyAndCounts_ShouldNotTouchEachOther()
    {
        var row = Summary("Key.OemCloseBrackets", "Key.BrowserFavorites", "MIDI.127", "MIDI.126");
        var cap = row.Chips[0].Bounds;
        Assert.True(Width(N.Rows.KeyText with { MaxWidth = 0 }, "BrowserFavorites") > N.Rows.CapTextWidth);
        Assert.Equal(96, cap.Width);
        Assert.InRange(Width(N.Rows.KeyText, "BrowserFavorites"), 1f, cap.Width - 2 * 9 + 0.01f);

        float more = Width(N.Chips.More, "+12");
        float keyMoreRight = N.Rows.KeyMoreLeft(3, cap).X + more;
        float noteHalf = Width(N.Rows.Note, "127") / 2f;
        Assert.True(cap.Right < N.Rows.KeyMoreLeft(3, cap).X);
        Assert.True(keyMoreRight < N.Rows.NoteCenter(3).X - noteHalf);
        Assert.True(N.Rows.NoteCenter(3).X + noteHalf < N.Rows.NoteMoreLeft(3).X);
        Assert.True(N.Rows.NoteMoreLeft(3).X + more < N.Rows.Pencil(3).X);
        // The longest name with its tag ends before the widest cap.
        Assert.All(N.PadNames, name => Assert.True(
            N.Rows.NameLeft(3).X + Width(N.Rows.Name, name) + N.Rows.UnboundGap
            + Width(N.Rows.Unbound, N.Rows.UnboundText) < cap.X, name));
    }

    [Theory]
    [InlineData("HIT  MIDI 127  VEL 127", 0f)]
    [InlineData("HIT  MIDI 127  VEL 127", 1000f)]
    [InlineData("HIT  KEY BrowserFavorites", 0f)]
    [InlineData("HIT  KEY BrowserFavorites", 1000f)]
    public void HitReadout_ShouldStayInItsRowAndOffThePadName(string text, float keyWidth)
    {
        var cap = N.Rows.Cap(3, keyWidth);
        var box = N.Rows.HitBox(3, Width(N.Rows.Hit(cap), text));
        Assert.True(N.Rows.Box(3).Contains(box));
        Assert.True(box.X > N.Rows.NameLeft(3).X + N.PadNames.Max(name => Width(N.Rows.Name, name)));
        Assert.True(box.X > cap.Right, $"{box} covers the key cap {cap}");
    }

    [Fact]
    public void HitReadout_BesideTheWidestKey_ShouldStillShowNoteAndVelocity()
    {
        const string text = "HIT  MIDI 127  VEL 127";
        Assert.Equal(text, N.Rows.Hit(N.Rows.Cap(3, 1000f)).Fit(Fonts, text)!.Value.Run.Text);
    }

    // --- plate ----------------------------------------------------------------

    private static void AssertInsidePlate(DrumBindingRow plate)
    {
        var last = 0;
        foreach (var chip in plate.Chips)
        {
            Assert.True(N.Plate.ChipArea.Contains(chip.Bounds), $"{chip.Value} at {chip.Bounds}");
            Assert.True(chip.Bounds.X >= last);
            last = chip.Bounds.Right;
            if (!chip.Focused)
                continue;
            Assert.True(chip.Bounds.Contains(chip.Remove));
            Assert.True(chip.Bounds.Contains(chip.Decrement) && chip.Bounds.Contains(chip.Increment));
        }
        if (plate.HiddenCount > 0)
        {
            float right = plate.OverflowPosition.X + Width(N.Chips.More, $"+{plate.HiddenCount}");
            Assert.True(right <= N.Plate.ChipArea.Right, $"+{plate.HiddenCount} ends at {right}");
        }
    }

    [Fact]
    public void Plate_HiddenBindings_ShouldKeepRoomForTheCountInItsOwnFace()
    {
        const float wide = 120f;
        var plate = DrumBindingList.LayoutChips(
            5, N.Plate.Box, N.Plate.ChipArea, Notes(30, 14), _ => 0, 0, 0, false,
            Sizes() with { MeasureMore = _ => wide });
        Assert.True(plate.HiddenCount > 0);
        Assert.InRange(plate.OverflowPosition.X + wide, 0f, N.Plate.ChipArea.Right);
    }

    [Fact]
    public void Plate_OneBinding_ShouldShowItWithItsControls()
    {
        var plate = Plate(0, 0, "MIDI.38");
        var chip = Assert.Single(plate.Chips);
        Assert.Equal("VEL 0", chip.Velocity);
        Assert.True(chip.Decrement.Right <= chip.Increment.X && chip.Increment.Right <= chip.Remove.X);
        Assert.Equal(0, plate.HiddenCount);
        AssertInsidePlate(plate);
    }

    [Fact]
    public void Plate_TheMockupsBindings_ShouldLeaveOneHidden()
    {
        var plate = DrumBindingList.LayoutChips(
            5, N.Plate.Box, N.Plate.ChipArea, new[] { "Key.Space", "Key.B", "MIDI.33", "MIDI.35", "MIDI.36" },
            note => note switch { 36 => 20, 35 => 10, _ => 0 }, 4, 4, false, Sizes());
        Assert.Equal(new[] { "B", "33", "35", "36" }, plate.Chips.Select(chip => chip.Value));
        Assert.Equal(1, plate.HiddenCount);
        AssertInsidePlate(plate);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(12)]
    public void Plate_MoreThanFit_ShouldKeepTheFocusedOneInViewAndCountTheRest(int focused)
    {
        var buttons = new[] { "Key.OemCloseBrackets" }.Concat(Notes(110, 12)).ToArray();
        var plate = Plate(focused, 127, buttons);

        Assert.Contains(plate.Chips, chip => chip.Focused && chip.Index == focused);
        Assert.Equal(buttons.Length - plate.Chips.Count, plate.HiddenCount);
        Assert.True(plate.HiddenCount > 0);
        if (focused > 0)
            AssertInsidePlate(plate);
        else
            Assert.True(N.Plate.ChipArea.Contains(plate.Chips[0].Bounds) && plate.Chips[0].Decrement.IsEmpty);
    }

    [Fact]
    public void PlateTexts_ShouldFitBesideTheirIcons()
    {
        var titles = N.PadNames.Select(name => name.ToUpperInvariant()).Append(N.Plate.ResetTitle);
        float listeningLeft = N.Plate.ListeningLabel.Anchor.X - Width(N.Plate.ListeningLabel, N.Plate.ListeningText);
        Assert.All(titles, title =>
            Assert.True(N.Plate.Name.Anchor.X + Width(N.Plate.Name, title) < listeningLeft, title));
        Assert.True(N.Plate.ListeningLabel.Anchor.X < N.Plate.Button.X);
        Assert.True(N.Plate.Note.Anchor.X + Width(N.Plate.Note, N.Plate.ResetNote) < N.Plate.Box.Right);
        Assert.True(N.Plate.ChipArea.X + Width(N.Chips.Value, N.Plate.UnboundText) < N.Plate.ChipArea.Right);
    }

    // --- long texts -----------------------------------------------------------

    [Theory]
    [InlineData("USB Drum")]
    [InlineData("No device (keyboard works)")]
    [InlineData("Alesis Surge Mesh Kit USB MIDI Interface Port Number One With A Very Long Name XX +3 more")]
    [InlineData("ローランド電子ドラム音源モジュール用USB接続インターフェース第一ポート入力端子とても長い名前")]
    public void DeviceName_ShouldStayBetweenTheGameNameAndTheGear(string name)
    {
        var (dot, midiLeft) = N.Header.Place(Width(N.Header.Device, name), Width(N.Header.Midi, "MIDI"));
        // The baked "DTXManiaCX" of the header file ends at 566.
        Assert.True(midiLeft.X > 566 + 20, $"MIDI starts at {midiLeft.X}");
        Assert.True(midiLeft.X + Width(N.Header.Midi, "MIDI") <= dot.X);
        Assert.True(dot.Right <= N.Header.DeviceRight - Width(N.Header.Device, name));
        Assert.True(N.Header.DeviceRight < N.Header.Gear.X);
    }

    [Fact]
    public void StatusLine_MostMessages_ShouldNeedNoNarrowing()
    {
        // Only a move that also empties a pad, with the longest names, may be narrowed.
        Assert.True(Width(N.Status.Text, N.Status.Idle) <= N.Status.MaxWidth);
        Assert.True(Width(N.Status.Text, N.Status.IdleOverflow) <= N.Status.MaxWidth);
        Assert.True(Width(N.Status.Text, "Moved MIDI 127 from Right cymbal to Left cymbal.") <= N.Status.MaxWidth);
        var listening = Width(N.Status.Text, "Listening for ") + Width(N.Status.Emphasis, "Right cymbal")
            + Width(N.Status.Text, ": hit a pad or key to add it. Esc stops.");
        Assert.True(listening <= N.Status.MaxWidth);

        float longest = Width(
            N.Status.Text, "Moved KEY OemCloseBrackets from Right cymbal to Left cymbal. Right cymbal has no binding now.");
        Assert.True(N.Status.MaxWidth / longest > 0.8f, $"the longest line is {longest} px wide");
    }

    [Fact]
    public void PromptTexts_ShouldFitThePanelAndButtons()
    {
        var panel = ConfirmPrompt.Bounds;
        Assert.True(N.Dialog.Title.Anchor.X + Width(N.Dialog.Title, "RESET DRUM BINDINGS?") < panel.Right - 20);
        Assert.True(N.Dialog.Message(1).Anchor.X + Width(
            N.Dialog.Message(1), "All MIDI pad bindings and velocity thresholds are removed.") < panel.Right - 20);
        Assert.True(N.Dialog.Hint.Anchor.X + Width(N.Dialog.Hint, ConfirmPrompt.Hint) < panel.Right - 20);
        foreach (var confirm in new[] { false, true })
        {
            var looks = new[] { N.Dialog.Button(confirm, false), N.Dialog.Button(confirm, true) };
            var button = confirm ? ConfirmPrompt.ConfirmButton : ConfirmPrompt.CancelButton;
            Assert.All(looks, look => Assert.Equal(button.Center, look.Art.Destination.Center));
            Assert.NotEqual(looks[0].Art.Source, looks[1].Art.Source);
        }
    }

    [Fact]
    public void Contain_ShouldKeepThePicturesShape()
    {
        Assert.Equal(new Rectangle(10, 30, 80, 40), N.Contain(new Point(200, 100), new Rectangle(10, 10, 80, 80)));
        Assert.Equal(new Rectangle(30, 10, 40, 80), N.Contain(new Point(100, 200), new Rectangle(10, 10, 80, 80)));
    }
}
