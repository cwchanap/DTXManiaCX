#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.DrumConfig;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Xunit;
using N = DTXMania.Game.Lib.UI.Layout.DrumConfigNeonLayout;

namespace DTXMania.Test.Stage.DrumConfig;

/// <summary>
/// The CX Neon drum mapping screen (DTXCX-90) drawn on a real device with the bundled skin.
/// With <c>DTXMANIACX_NEON_DRUM_MAPPING_FRAMES</c> set to a folder, every frame is also
/// saved there as a PNG file.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonDrumConfigViewGraphicsTests
{
    private const string FramesVariable = "DTXMANIACX_NEON_DRUM_MAPPING_FRAMES";
    private const string LongDevice =
        "Alesis Surge Mesh Kit USB MIDI Interface Port Number One With A Very Long Name XX";

    /// <summary>The mockups' bindings, in lane order.</summary>
    private static string[][] Bindings() => new[]
    {
        new[] { "Key.A", "MIDI.49", "MIDI.55" }, new[] { "Key.J", "MIDI.42", "MIDI.46" }, new[] { "Key.G", "MIDI.44" },
        new[] { "Key.S", "MIDI.38" }, new[] { "Key.K", "MIDI.48" },
        new[] { "Key.Space", "Key.B", "MIDI.33", "MIDI.35", "MIDI.36" }, new[] { "Key.L", "MIDI.45" },
        new[] { "Key.F", "MIDI.41" }, new[] { "Key.D", "MIDI.57" }, Array.Empty<string>()
    };

    private sealed record State(string Name, int Lane)
    {
        public string[][] Buttons { get; init; } = Bindings();
        public int Chip { get; init; }
        public bool Listening { get; init; }
        public int HitLane { get; init; } = -1;
        public string? HitText { get; init; }
        public int Hovered { get; init; } = -1;
        public DrumStatusLine Status { get; init; } = new(N.Status.Idle, DrumStatusTone.Hint);
        public (string, bool) Midi { get; init; } = ("USB Drum ドラム", true);
        public ConfirmPrompt? Prompt { get; init; }
    }

    private static IEnumerable<State> States()
    {
        yield return new("Original", 4);
        yield return new("Bindings", 5)
        {
            Chip = 4,
            HitLane = 3,
            HitText = "HIT  MIDI 38  VEL 96",
            Status = new(N.Status.IdleOverflow, DrumStatusTone.Hint)
        };
        yield return new("Listening", 3)
        {
            Listening = true,
            Status = new("Listening for ", DrumStatusTone.Accent, "Snare", ": hit a pad or key to add it. Esc stops.")
        };
        var moved = Bindings();
        moved[8] = new[] { "Key.D", "MIDI.51", "MIDI.57" };
        yield return new("Unbound", 9)
        {
            Buttons = moved,
            Status = new("Moved MIDI 51 from Ride to Right cymbal. Ride has no binding now.", DrumStatusTone.Danger)
        };
        yield return new("Reset", -1) { Prompt = OpenPrompt() };
        yield return new("ResetFocused", -1) { Hovered = 6, Midi = ("No device (keyboard works)", false) };
        var many = Bindings();
        many[4] = new[] { "Key.OemCloseBrackets" }
            .Concat(Enumerable.Range(100, 12).Select(note => $"MIDI.{note}")).ToArray();
        yield return new("LongNames", 4)
        {
            Buttons = many,
            Chip = 12,
            HitLane = 4,
            HitText = "HIT  KEY OemCloseBrackets",
            Midi = (LongDevice, true),
            Status = new(
                "Moved KEY OemCloseBrackets from Right cymbal to Bass drum. Right cymbal has no binding now.",
                DrumStatusTone.Danger)
        };
        yield return new("Overflow", 4)
        {
            Buttons = many,
            HitLane = 4,
            HitText = "HIT  MIDI 100  VEL 127",
            Status = new(N.Status.IdleOverflow, DrumStatusTone.Hint)
        };
    }

    private static ConfirmPrompt OpenPrompt()
    {
        var prompt = new ConfirmPrompt(
            "RESET DRUM BINDINGS?",
            "Every lane goes back to its default keyboard key.\n"
            + "All MIDI pad bindings and velocity thresholds are removed.",
            "RESET", acceptPads: false);
        prompt.Open();
        return prompt;
    }

    private static DrumConfigView Frame(NeonDrumConfigView view, State state)
    {
        var flash = new float[10];
        var texts = new string?[10];
        if (state.HitLane >= 0)
        {
            flash[state.HitLane] = 1f;
            texts[state.HitLane] = state.HitText;
        }
        return new DrumConfigView
        {
            Rows = state.Buttons
                .Select((buttons, lane) => N.Rows.Summarize(lane, buttons, view.ChipSizes.MeasureValue)).ToArray(),
            Plate = state.Lane < 0 ? null : DrumBindingList.LayoutChips(
                state.Lane, N.Plate.Box, N.Plate.ChipArea, state.Buttons[state.Lane],
                note => note switch { 36 => 20, 35 => 10, _ => 0 }, state.Listening ? -1 : state.Chip, state.Chip,
                listening: false, view.ChipSizes),
            SelectedLane = state.Lane,
            ResetFocused = state.Lane < 0,
            HoveredLane = state.Hovered,
            ListeningLane = state.Listening ? state.Lane : -1,
            Flash = flash,
            FlashText = texts,
            Status = state.Status,
            Midi = state.Midi,
            ResetPrompt = state.Prompt
        };
    }

    [GraphicsFact]
    public void Draw_EveryState_ShouldLeaveNoBatchOrTargetBehind()
    {
        using var rig = new NeonRig();
        var folder = Environment.GetEnvironmentVariable(FramesVariable);
        var view = NeonDrumConfigView.TryCreate(rig.Resources);
        Assert.NotNull(view);

        foreach (var state in States())
        {
            rig.Device.SetRenderTarget(rig.Frame);

            view.Draw(rig.Batch, Frame(view, state));

            Assert.Same(rig.Frame, Assert.Single(rig.Device.GetRenderTargets()).RenderTarget);
            // Begin throws when the view left a batch open.
            rig.Batch.Begin();
            rig.Batch.End();
            rig.Device.SetRenderTarget(null);
            if (!string.IsNullOrEmpty(folder))
                rig.Save(Path.Combine(folder, $"{state.Name}.png"));
        }
        view.Release();
    }

    [GraphicsFact]
    public void Draw_Hit_ShouldTintOnlyItsPadAndRow()
    {
        using var rig = new NeonRig();
        var view = NeonDrumConfigView.TryCreate(rig.Resources)!;
        var quiet = rig.Draw(batch => view.Draw(batch, Frame(view, new State("Quiet", 0))));
        var hit = rig.Draw(batch => view.Draw(batch, Frame(view, new State("Hit", 0) { HitLane = 7, HitText = "HIT" })));

        bool Changed(Point p) => NeonRig.At(quiet, p.X, p.Y) != NeonRig.At(hit, p.X, p.Y);

        Assert.True(Changed(N.Kit.PadCenter(7) + new Point(N.Badge.DiskSize / 2 + 6, 0)));
        Assert.True(Changed(N.Rows.Box(7).Location + new Point(200, 5)));
        for (int lane = 0; lane < 10; lane++)
        {
            if (lane == 7)
                continue;
            Assert.False(Changed(N.Rows.Box(lane).Location + new Point(200, 5)));
        }
        view.Release();
    }
}
