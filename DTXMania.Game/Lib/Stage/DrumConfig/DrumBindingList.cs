using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using DTXMania.Game.Lib.Input;
using L = DTXMania.Game.Lib.UI.Layout.DrumConfigUILayout;

namespace DTXMania.Game.Lib.Stage.DrumConfig
{
    public enum DrumChipKind { Key, Midi, Other, Listening }

    /// <summary>
    /// One chip in a bindings row. <see cref="Index"/> is the binding's position in the lane's
    /// sorted list (-1 for the Listening chip). The control rectangles are empty unless the chip
    /// is focused; <see cref="Decrement"/>/<see cref="Increment"/> exist only on MIDI chips.
    /// </summary>
    public readonly record struct DrumChip(
        int Index,
        string ButtonId,
        DrumChipKind Kind,
        string Prefix,
        string Value,
        string? Velocity,
        int MidiNote,
        bool Focused,
        Rectangle Bounds,
        Rectangle Decrement,
        Rectangle Increment,
        Rectangle Remove)
    {
        /// <summary>
        /// Further bindings of the same kind this chip stands for, counted beside it (the CX
        /// Neon rows show one key and one note).
        /// </summary>
        public int More { get; init; }
    }

    /// <summary>
    /// Laid-out row: the visible chips, how many did not fit, and where the "+N" count goes
    /// (left edge, vertical center).
    /// </summary>
    public sealed record DrumBindingRow(int Lane, Rectangle Bounds, IReadOnlyList<DrumChip> Chips, int HiddenCount, Vector2 OverflowPosition);

    /// <summary>The sizes of a layout's binding chips, in pixels, and how wide its texts are.</summary>
    public sealed record DrumChipSizes(
        int Height,
        int Gap,
        int PadX,
        int PadRightWithControls,
        int PrefixGap,
        int VelocityGap,
        int ControlSize,
        int ControlGap,
        int ControlLeadGap,
        int RemoveLeadGap,
        Func<string, float> MeasureValue,
        Func<string, float> MeasureSmall,
        Func<string, float> MeasureMore)
    {
        /// <summary>The classic page's chips, in its one face.</summary>
        public static DrumChipSizes Classic(Func<string, float> measure) => new(
            L.ChipHeight, L.ChipGap, L.ChipPadX, L.ChipPadRightWithControls, L.ChipPrefixGap, L.ChipVelocityGap,
            L.ControlSize, L.ControlGap, L.ControlLeadGap, L.RemoveLeadGap,
            measure, text => measure(text) * L.SmallTextScale, text => measure(text) * L.SmallTextScale);
    }

    /// <summary>
    /// Pure layout for the bindings list (no GraphicsDevice): binding order, chip geometry and
    /// hit-testing. Text widths come from a measure function so geometry matches the font in
    /// game and stays deterministic in tests.
    /// </summary>
    public static class DrumBindingList
    {
        /// <summary>
        /// Buttons bound to <paramref name="lane"/> in display order: keyboard keys (by label),
        /// then MIDI notes (by note number), then anything else (by id).
        /// </summary>
        public static IReadOnlyList<string> GetBindings(IReadOnlyDictionary<string, int> buttonToLane, int lane) =>
            buttonToLane
                .Where(kvp => kvp.Value == lane)
                .Select(kvp => kvp.Key)
                .OrderBy(KindOrder)
                .ThenBy(id => KeyBindings.TryParseMidiButtonId(id, out var note) ? note : 0)
                .ThenBy(id => KeyBindings.FormatButtonId(id), StringComparer.Ordinal)
                .ToList();

        private static int KindOrder(string id) => KindOf(id) switch
        {
            DrumChipKind.Key => 0,
            DrumChipKind.Midi => 1,
            _ => 2,
        };

        public static DrumChipKind KindOf(string buttonId)
        {
            if (KeyBindings.IsKeyboardButtonId(buttonId))
                return DrumChipKind.Key;
            if (KeyBindings.TryParseMidiButtonId(buttonId, out _))
                return DrumChipKind.Midi;
            return DrumChipKind.Other;
        }

        /// <summary>Chip text for a button: ("KEY", "A"), ("MIDI", "38") or ("PAD", "A").</summary>
        public static (string Prefix, string Value) ChipText(string buttonId)
        {
            if (KeyBindings.TryParseMidiButtonId(buttonId, out var note))
                return ("MIDI", note.ToString());
            var label = KeyBindings.FormatButtonId(buttonId);
            if (KeyBindings.IsKeyboardButtonId(buttonId))
                return ("KEY", label);
            if (label.StartsWith("Pad ", StringComparison.Ordinal))
                return ("PAD", label.Substring(4));
            return ("BTN", label);
        }

        /// <summary>
        /// The "VEL n" tag for a MIDI chip: always on the focused chip (it is the one being
        /// edited), otherwise only when the note has a threshold.
        /// </summary>
        public static string? VelocityText(int threshold, bool focused) =>
            focused || threshold > 0 ? $"VEL {threshold}" : null;

        /// <summary>Lane of the row under the point, or -1.</summary>
        public static int HitTestRow(int x, int y)
        {
            for (int lane = 0; lane < L.LaneCount; lane++)
            {
                if (L.GetRowRect(lane).Contains(x, y))
                    return lane;
            }
            return -1;
        }

        /// <summary>
        /// Lays out one row. <paramref name="focusedChip"/> is an index into
        /// <paramref name="buttons"/> (-1 for none); with <paramref name="listening"/> a Listening
        /// chip is appended and kept in view. When the chips do not fit, the visible window slides
        /// so the focused (or Listening) chip stays on screen and a "+N" count marks the rest.
        /// </summary>
        public static DrumBindingRow LayoutRow(
            int lane,
            IReadOnlyList<string> buttons,
            Func<int, int> velocityThreshold,
            int focusedChip,
            bool listening,
            Func<string, float> measure)
        {
            var row = L.GetRowRect(lane);
            var area = new Rectangle(
                row.X + L.ChipsOffsetX, row.Y + L.ChipsOffsetY,
                row.Width - L.ChipsOffsetX - L.ChipsRightInset, L.ChipHeight);
            return LayoutChips(
                lane, row, area, buttons, velocityThreshold, focusedChip, focusedChip, listening,
                DrumChipSizes.Classic(measure));
        }

        /// <summary>
        /// Lays out chips from the left of <paramref name="area"/> in the given sizes. The chip
        /// kept in view is <paramref name="shownChip"/>, or the Listening chip when there is one;
        /// only <paramref name="focusedChip"/> gets its controls.
        /// </summary>
        public static DrumBindingRow LayoutChips(
            int lane,
            Rectangle bounds,
            Rectangle area,
            IReadOnlyList<string> buttons,
            Func<int, int> velocityThreshold,
            int focusedChip,
            int shownChip,
            bool listening,
            DrumChipSizes sizes)
        {
            var specs = new List<DrumChip>(buttons.Count + 1);
            var widths = new List<int>(buttons.Count + 1);
            for (int i = 0; i < buttons.Count; i++)
            {
                var id = buttons[i];
                var kind = KindOf(id);
                var (prefix, value) = ChipText(id);
                int note = kind == DrumChipKind.Midi && KeyBindings.TryParseMidiButtonId(id, out var n) ? n : -1;
                bool focused = !listening && i == focusedChip;
                var velocity = note >= 0 ? VelocityText(Math.Clamp(velocityThreshold(note), 0, 127), focused) : null;
                specs.Add(new DrumChip(i, id, kind, prefix, value, velocity, note, focused,
                    Rectangle.Empty, Rectangle.Empty, Rectangle.Empty, Rectangle.Empty));
                widths.Add(ChipWidth(kind, prefix, value, velocity, focused, sizes));
            }
            if (listening)
            {
                specs.Add(new DrumChip(-1, string.Empty, DrumChipKind.Listening, string.Empty, L.ListeningLabel, null, -1,
                    false, Rectangle.Empty, Rectangle.Empty, Rectangle.Empty, Rectangle.Empty));
                widths.Add(ChipWidth(DrumChipKind.Listening, string.Empty, L.ListeningLabel, null, false, sizes));
            }

            int anchor = listening ? specs.Count - 1 : Math.Clamp(shownChip, 0, Math.Max(0, specs.Count - 1));
            int markerReserve = (int)MathF.Ceiling(sizes.MeasureMore($"+{specs.Count}")) + sizes.Gap;
            int start = 0;
            int end = Fit(start);
            while (anchor >= end && start < anchor)
                end = Fit(++start);
            if (end == start && start < specs.Count)
                end = start + 1; // a single chip wider than the row still shows (clipped)

            var chips = new List<DrumChip>(end - start);
            int x = area.X;
            for (int i = start; i < end; i++)
            {
                chips.Add(PlaceControls(specs[i], new Rectangle(x, area.Y, widths[i], sizes.Height), sizes));
                x += widths[i] + sizes.Gap;
            }

            int hidden = specs.Count - (end - start);
            return new DrumBindingRow(lane, bounds, chips, hidden, new Vector2(x, area.Y + (sizes.Height / 2)));

            int Fit(int from)
            {
                int cx = area.X;
                int last = from;
                for (int i = from; i < specs.Count; i++)
                {
                    // The "+N" marker needs room whenever a chip stays hidden: one after this
                    // chip, or one before the window.
                    int limit = from > 0 || i < specs.Count - 1 ? area.Right - markerReserve : area.Right;
                    if (cx + widths[i] > limit)
                        break;
                    cx += widths[i] + sizes.Gap;
                    last = i + 1;
                }
                return last;
            }
        }

        /// <summary>Chip of <paramref name="row"/> under the point, or null.</summary>
        public static DrumChip? HitTestChip(DrumBindingRow row, int x, int y)
        {
            foreach (var chip in row.Chips)
            {
                if (chip.Bounds.Contains(x, y))
                    return chip;
            }
            return null;
        }

        private static int ChipWidth(DrumChipKind kind, string prefix, string value, string? velocity, bool focused,
            DrumChipSizes sizes)
        {
            float w = sizes.PadX;
            if (kind == DrumChipKind.Listening)
                w += L.ListeningDotSize + L.ListeningDotGap;
            else
                w += sizes.MeasureSmall(prefix) + sizes.PrefixGap;
            w += sizes.MeasureValue(value);
            if (velocity != null)
                w += sizes.VelocityGap + sizes.MeasureSmall(velocity);

            if (focused)
            {
                if (kind == DrumChipKind.Midi)
                    w += sizes.ControlLeadGap + (sizes.ControlSize * 2) + sizes.ControlGap + sizes.RemoveLeadGap;
                else
                    w += sizes.ControlLeadGap;
                w += sizes.ControlSize + sizes.PadRightWithControls;
            }
            else
            {
                w += sizes.PadX;
            }
            return (int)MathF.Ceiling(w);
        }

        private static DrumChip PlaceControls(DrumChip chip, Rectangle bounds, DrumChipSizes sizes)
        {
            if (!chip.Focused)
                return chip with { Bounds = bounds };

            int y = bounds.Y + ((bounds.Height - sizes.ControlSize) / 2);
            var remove = new Rectangle(bounds.Right - sizes.PadRightWithControls - sizes.ControlSize, y, sizes.ControlSize, sizes.ControlSize);
            if (chip.Kind != DrumChipKind.Midi)
                return chip with { Bounds = bounds, Remove = remove };

            var increment = new Rectangle(remove.X - sizes.RemoveLeadGap - sizes.ControlSize, y, sizes.ControlSize, sizes.ControlSize);
            var decrement = new Rectangle(increment.X - sizes.ControlGap - sizes.ControlSize, y, sizes.ControlSize, sizes.ControlSize);
            return chip with { Bounds = bounds, Decrement = decrement, Increment = increment, Remove = remove };
        }
    }
}
