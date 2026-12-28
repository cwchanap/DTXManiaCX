using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.DrumConfig;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The CX Neon drum mapping screen (DTXCX-90), measured from the mockup at 1280x720:
    /// places, sheet cells, pad names, colours and text styles. A slot's anchor is where
    /// that side of the text goes; its Y is the vertical centre of the capitals.
    /// </summary>
    internal static class DrumConfigNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("DrumConfig.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>The pads' names in lane order.</summary>
        public static readonly IReadOnlyList<string> PadNames = new[]
        {
            "Left cymbal", "Hi-hat", "Left pedal", "Snare", "High tom", "Bass drum", "Low tom", "Floor tom",
            "Right cymbal", "Ride"
        };

        /// <summary>The pads' colours in lane order, for glows, the plate and hit readouts.</summary>
        public static readonly IReadOnlyList<Color> PadColors = new Color[]
        {
            new(219, 112, 147), new(0, 191, 255), new(255, 105, 180), new(255, 255, 0), new(40, 200, 60),
            new(147, 112, 219), new(255, 30, 30), new(255, 165, 0), new(0, 191, 255), new(53, 245, 180)
        };

        public static readonly Color Danger = new(255, 110, 148);
        public static readonly Color DangerText = new(255, 151, 178);
        public static readonly Color DarkText = new(7, 22, 59);
        public static readonly Color PaleText = new(214, 228, 255);
        private static readonly Color Caption = new(163, 219, 255);
        private static readonly Color Listening = new(127, 246, 255);

        /// <summary>
        /// The sheets whose cells this layout cuts out. One of another size cannot hold them,
        /// so the screen is not drawn with it.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, Point> SheetSizes = new Dictionary<string, Point>
        {
            [TexturePath.NeonDrumMapPlate] = new(530, 196),
            [TexturePath.NeonDrumMapPadHalo] = new(10 * Badge.HaloSize, Badge.HaloSize),
            [TexturePath.NeonDrumMapBadge] = new(3 * Badge.CellSize, Badge.CellSize),
            [TexturePath.NeonDrumMapChips] = new(8 * Chips.CellWidth, Chips.CellHeight),
            [TexturePath.NeonDrumMapDialog] = new(776, 442)
        };

        /// <summary>The largest place inside <paramref name="box"/> for a picture of the given shape.</summary>
        public static Rectangle Contain(Point picture, Rectangle box)
        {
            float scale = Math.Min(box.Width / (float)picture.X, box.Height / (float)picture.Y);
            int width = (int)MathF.Round(picture.X * scale);
            int height = (int)MathF.Round(picture.Y * scale);
            return new Rectangle(
                box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height);
        }

        /// <summary>
        /// The baked bold faces set their letters wider than the mockup's browser does; this
        /// brings them back together.
        /// </summary>
        private const float BoldSpacing = -0.7f;

        private static Rectangle Around(Point center, int size) =>
            new(center.X - size / 2, center.Y - size / 2, size, size);

        /// <summary>Art: drumkit_neon_header.png. The MIDI device stands left of the gear, from right to left.</summary>
        public static class Header
        {
            public static readonly Rectangle Gear = new(1141, 16, 46, 41);
            public static readonly Rectangle GearIcon = new(1149, 21, 30, 30);

            public const int DeviceRight = 1124;
            public const int CenterY = 37;
            public const int Gap = 9;
            public const int DotSize = 9;
            public static readonly Color Connected = new(86, 247, 164);
            public static readonly Color NotConnected = new(92, 107, 150);

            public static readonly NeonTextSlot Midi = new(NeonFace.Caps11, Caption, Scale: 1.02f, Spacing: 1.5f);
            public static readonly NeonTextSlot Device = new(
                NeonFace.Medium13, PaleText, new(DeviceRight, CenterY), NeonAlign.Right, MaxWidth: 440, Scale: 0.923f);

            /// <summary>The dot and the left end of "MIDI" beside a device name and caption of these widths.</summary>
            public static (Rectangle Dot, Vector2 MidiLeft) Place(float nameWidth, float midiWidth)
            {
                int dotX = DeviceRight - (int)MathF.Ceiling(nameWidth) - Gap - DotSize;
                return (
                    new Rectangle(dotX, CenterY - DotSize / 2, DotSize, DotSize),
                    new Vector2(dotX - Gap - MathF.Ceiling(midiWidth), CenterY));
            }
        }

        /// <summary>Art: drumkit_set.png with a pad picture on each piece.</summary>
        public static class Kit
        {
            public static readonly Rectangle Art = new(48, 127, 585, 381);

            /// <summary>Pad picture centres in the kit picture at its classic size, 660x430.</summary>
            private static readonly Point[] Centers =
            {
                new(145, 57), new(80, 170), new(83, 358), new(194, 214), new(263, 134), new(326, 290),
                new(389, 123), new(478, 236), new(474, 47), new(565, 157)
            };

            public static Point PadCenter(int lane) => new(
                (int)MathF.Round(Art.X + Centers[lane].X * Art.Width / 660f),
                (int)MathF.Round(Art.Y + Centers[lane].Y * Art.Height / 430f));

            public static Rectangle Pad(int lane, bool selected) => Around(PadCenter(lane), selected ? 45 : 50);

            /// <summary>Lane of the pad picture under the point, else of the drum behind it, or -1.</summary>
            public static int HitTest(Point point)
            {
                for (int lane = 0; lane < Centers.Length; lane++)
                {
                    if ((point - PadCenter(lane)).ToVector2().Length() <= Badge.DiskSize / 2f)
                        return lane;
                }

                // The classic click shapes trace the same picture where that page draws it.
                var classic = DrumConfigUILayout.KitArt;
                return DrumKitLayout.HitTestShape(
                    classic.X + (point.X - Art.X) * classic.Width / (float)Art.Width,
                    classic.Y + (point.Y - Art.Y) * classic.Height / (float)Art.Height);
            }
        }

        /// <summary>Art: drumkit_neon_badge.png, _pad_flash.png and _pad_halo.png, centred on what they mark.</summary>
        public static class Badge
        {
            public const int CellSize = 150;
            public const int DiskSize = 65;
            public const int FlashSize = 180;
            public const int HaloSize = 90;

            public static readonly Rectangle Disk = Cell(0);
            public static readonly Rectangle Glow = Cell(1);
            public static readonly Rectangle ResetRing = Cell(2);

            public static Rectangle Place(Point center) => Around(center, CellSize);
            public static Rectangle FlashPlace(Point center) => Around(center, FlashSize);

            public static NeonSlice Halo(int lane) => new(
                new Rectangle(lane * HaloSize, 0, HaloSize, HaloSize), Around(Kit.PadCenter(lane), HaloSize));

            private static Rectangle Cell(int index) => new(index * CellSize, 0, CellSize, CellSize);
        }

        /// <summary>Art: drumkit_neon_plate.png. The selected pad and all its bindings, below the kit.</summary>
        public static class Plate
        {
            public static readonly Rectangle Box = new(85, 524, 510, 96);
            public static readonly Rectangle Art = new(75, 524, 530, 96);
            public static readonly Rectangle DarkSource = new(0, 0, 530, 96);
            public static readonly Rectangle TintSource = new(0, 100, 530, 96);
            public static readonly Rectangle Pad = new(117, 529, 46, 46);
            public static readonly Rectangle ResetIcon = new(119, 532, 40, 40);
            /// <summary>The pencil, or the back arrow while listening.</summary>
            public static readonly Rectangle Button = new(543, 536, 30, 30);
            public static readonly Rectangle ChipArea = new(107, 580, 478, 28);

            public const string ListeningText = "Listening\u2026";
            public const string UnboundText = "NO BINDING";
            public const string ResetTitle = "RESET TO DEFAULTS";
            public const string ResetNote = "Enter or a click asks first. Pads cannot reset.";

            public static readonly NeonTextSlot Name = new(
                NeonFace.Black19, Color.White, new(177, 551), MaxWidth: 240, Scale: 0.947f, Spacing: BoldSpacing,
                Slanted: true);
            public static readonly NeonTextSlot ListeningLabel = new(
                NeonFace.Bold15, Listening, new(533, 551), NeonAlign.Right, Spacing: -1.1f, Slanted: true);
            public static readonly NeonTextSlot Note = new(
                NeonFace.Medium13, PaleText, new(107, 594), MaxWidth: 460, Scale: 0.865f, Slanted: true);
        }

        /// <summary>
        /// Art: drumkit_neon_chips.png. Each shape is centred on its cell; the 40 px wide ones
        /// are stretched between their ends.
        /// </summary>
        public static class Chips
        {
            public const int CellWidth = 72;
            public const int CellHeight = 56;
            private const int End = 32;
            private const int ShapeWidth = 40;

            public const int KeyCap = 0, Plain = 1, Focused = 2, Unbound = 3, Minus = 4, Plus = 5, Remove = 6, Wash = 7;

            public const int PadX = 10;
            public const int PrefixGap = 8;
            public const int VelocityGap = 6;

            public static readonly NeonTextSlot Value = new(
                NeonFace.Bold12, Color.White, Spacing: BoldSpacing, Slanted: true);
            public static readonly NeonTextSlot Prefix = new(
                NeonFace.Caps11, Caption, Scale: 0.955f, Spacing: 0.5f, Slanted: true);
            public static readonly NeonTextSlot Velocity = Prefix with { Color = new(195, 213, 255) };
            public static readonly NeonTextSlot More = new(
                NeonFace.Bold11, new(143, 233, 255), Scale: 0.955f, Spacing: BoldSpacing, Slanted: true);

            /// <param name="measure">How wide a text is in one of this layout's slots.</param>
            public static DrumChipSizes Sizes(Func<NeonTextSlot, string, float> measure) => new(
                Height: 28, Gap: 7, PadX, PadRightWithControls: 7, PrefixGap, VelocityGap, ControlSize: 20,
                ControlGap: 6, ControlLeadGap: 6, RemoveLeadGap: 6,
                text => measure(Value, text), text => measure(Prefix, text), text => measure(More, text));

            /// <summary>The sheet's pieces for a stretched shape that fills <paramref name="box"/>.</summary>
            public static IEnumerable<NeonSlice> Stretched(int cell, Rectangle box)
            {
                const int margin = (CellWidth - ShapeWidth) / 2;
                var place = new Rectangle(
                    box.X - margin, box.Y - (CellHeight - box.Height) / 2, box.Width + 2 * margin, CellHeight);
                var (left, middle, right) = NeonShapes.Slices(CellWidth, CellHeight, place, End, End);
                return new[] { left, middle, right }
                    .Select(slice => slice with { Source = slice.Source with { X = slice.Source.X + cell * CellWidth } });
            }

            /// <summary>The whole cell of a control button that is drawn on <paramref name="box"/>.</summary>
            public static NeonSlice Button(int cell, Rectangle box) => new(
                new Rectangle(cell * CellWidth, 0, CellWidth, CellHeight),
                new Rectangle(
                    box.X - (CellWidth - box.Width) / 2, box.Y - (CellHeight - box.Height) / 2, CellWidth, CellHeight));
        }

        /// <summary>The one line below the plate.</summary>
        public static class Status
        {
            public const string Idle =
                "Hit a pad to test it. Enter adds, Del removes, -/+ velocity, Esc saves and exits.";

            /// <summary>Instead of <see cref="Idle"/> while the plate counts bindings it does not show.</summary>
            public const string IdleOverflow =
                "Left/Right selects a binding. Enter adds, Del removes, -/+ velocity, Esc exits.";
            public const int MaxWidth = 593;
            public static readonly Vector2 Left = new(52, 638);
            public static readonly NeonTextSlot Text = new(NeonFace.Medium13, Color.White, Left, Scale: 0.865f);
            public static readonly NeonTextSlot Emphasis = new(
                NeonFace.Bold11, Color.White, Left, Scale: 1.02f, Spacing: BoldSpacing);

            public static Color ColorOf(DrumStatusTone tone) => tone switch
            {
                DrumStatusTone.Accent => Listening,
                DrumStatusTone.Danger => DangerText,
                DrumStatusTone.Success => new Color(121, 247, 184),
                _ => new Color(188, 204, 234)
            };
        }

        /// <summary>
        /// Art: drumkit_neon_row*.png. The list at the right: per pad its picture, name, first
        /// key, first note and a pencil.
        /// </summary>
        public static class Rows
        {
            private const int Left = 683;
            private const int Top = 129;
            private const int Pitch = 51;
            private const int Height = 45;
            private const int KeyCenterX = 1044;
            private const int NoteCenterX = 1139;
            private const int CapMinWidth = 45;
            private const int CapMaxWidth = 96;
            private const int CapPadding = 9;

            /// <summary>The widest a key's name may be on its cap.</summary>
            public const int CapTextWidth = CapMaxWidth - 2 * CapPadding;

            public const string NoneText = "\u2013";
            public const string ListeningText = "\u2026";
            public const string UnboundText = "UNBOUND";
            public const int UnboundGap = 10;

            private static readonly NeonTextSlot HeadSlot = new(
                NeonFace.Caps13, Caption, new(708, 111), Scale: 0.98f, Spacing: 2f);
            public static readonly IReadOnlyList<(string Text, NeonTextSlot Slot)> Heads = new[]
            {
                ("PAD", HeadSlot),
                ("KEY", HeadSlot with { Anchor = new(KeyCenterX, 111), Align = NeonAlign.Center }),
                ("MIDI", HeadSlot with { Anchor = new(NoteCenterX, 111), Align = NeonAlign.Center })
            };

            public static readonly NeonTextSlot Name = new(NeonFace.Medium19, Color.White, Scale: 0.75f, Slanted: true);
            public static readonly NeonTextSlot Note = Name with { Align = NeonAlign.Center };
            public static readonly NeonTextSlot KeyText = new(
                NeonFace.Bold12, Color.White, Align: NeonAlign.Center, MaxWidth: CapTextWidth,
                Spacing: BoldSpacing, Slanted: true);
            public static readonly NeonTextSlot Unbound = new(
                NeonFace.Bold11, DangerText, Scale: 0.955f, Spacing: BoldSpacing, Slanted: true);
            public static readonly Color UnboundSelected = new(143, 15, 67);
            public static readonly Color MoreSelected = new(10, 74, 120);
            public static readonly Color HitBack = new Color(7, 13, 43) * (0xEE / 255f);
            private const int HitPadding = 10;
            private const int HitGap = 4;
            private const int HitBoxRight = Left + 541;

            public static Rectangle Box(int lane) => new(Left, Top + lane * Pitch, 553, Height);

            /// <summary>The row files are 4 px wider at each side, for the lean.</summary>
            public static Rectangle Art(int lane) => new(Left - 4, Top + lane * Pitch, 561, Height);

            public static Rectangle Pad(int lane) => new(Left + 22, Box(lane).Y + 3, 38, 38);
            public static Rectangle Pencil(int lane) => new(Left + 515, Box(lane).Y + 11, 24, 24);
            public static Vector2 NameLeft(int lane) => new(Left + 76, CenterY(lane));
            public static Vector2 NoteCenter(int lane) => new(NoteCenterX, CenterY(lane));
            public static Vector2 NoteMoreLeft(int lane) => new(Left + 477, CenterY(lane));

            /// <summary>"+N" beside the key cap, which a wide key pushes to the right.</summary>
            public static Vector2 KeyMoreLeft(int lane, Rectangle cap) =>
                new(Math.Max(Left + 398, cap.Right + 5), CenterY(lane));

            public static Rectangle Cap(int lane, float textWidth)
            {
                int width = Math.Clamp((int)MathF.Ceiling(textWidth) + 2 * CapPadding, CapMinWidth, CapMaxWidth);
                return new Rectangle(KeyCenterX - width / 2, Box(lane).Y + 9, width, 27);
            }

            /// <summary>A hit's readout beside the row's key cap, which it never covers.</summary>
            public static NeonTextSlot Hit(Rectangle cap) => new(
                NeonFace.Bold11, Color.White, Align: NeonAlign.Right,
                MaxWidth: Math.Min(134, HitBoxRight - cap.Right - HitGap - 2 * HitPadding), Scale: 0.955f,
                Spacing: -1f, Slanted: true);

            /// <summary>The dark box of a hit's readout, over the row's right end.</summary>
            public static Rectangle HitBox(int lane, float textWidth)
            {
                int width = (int)MathF.Ceiling(textWidth) + 2 * HitPadding;
                return new Rectangle(HitBoxRight - width, Box(lane).Y + 8, width, 29);
            }

            public static Vector2 HitRight(Rectangle box) => new(box.Right - HitPadding, box.Center.Y);

            private static int CenterY(int lane) => Box(lane).Y + 22;

            /// <summary>Lane of the row under the point, or -1.</summary>
            public static int HitTest(Point point)
            {
                for (int lane = 0; lane < PadNames.Count; lane++)
                {
                    if (Box(lane).Contains(point))
                        return lane;
                }
                return -1;
            }

            /// <summary>
            /// A row as a summary: at most one chip for the keys and one for the notes, each on
            /// its cell and with the rest counted in <see cref="DrumChip.More"/>. The hidden
            /// count is that of the bindings that are neither, so that such a pad does not look
            /// unbound. <paramref name="buttons"/> are in <see cref="DrumBindingList"/> order.
            /// </summary>
            public static DrumBindingRow Summarize(
                int lane, IReadOnlyList<string> buttons, Func<string, float> measureKey)
            {
                var chips = new List<DrumChip>(2);
                int others = buttons.Count;
                foreach (var kind in new[] { DrumChipKind.Key, DrumChipKind.Midi })
                {
                    int count = buttons.Count(id => DrumBindingList.KindOf(id) == kind);
                    if (count == 0)
                        continue;

                    others -= count;
                    int first = 0;
                    while (DrumBindingList.KindOf(buttons[first]) != kind)
                        first++;
                    var (prefix, value) = DrumBindingList.ChipText(buttons[first]);
                    var bounds = kind == DrumChipKind.Key
                        ? Cap(lane, measureKey(value))
                        : new Rectangle(NoteCenterX - 20, Box(lane).Y + 9, 40, 27);
                    chips.Add(new DrumChip(
                        first, buttons[first], kind, prefix, value, null, -1, false, bounds,
                        Rectangle.Empty, Rectangle.Empty, Rectangle.Empty)
                    { More = count - 1 });
                }
                return new DrumBindingRow(lane, Box(lane), chips, others, Vector2.Zero);
            }

            /// <summary>Whether a summarized row's pad has no binding of any kind.</summary>
            public static bool IsUnbound(DrumBindingRow row) => row.Chips.Count == 0 && row.HiddenCount == 0;
        }

        /// <summary>Art: drumkit_neon_footer.png. The pads are hints; only the round arrow is a button.</summary>
        public static class Footer
        {
            public static readonly Point ArtPosition = new(0, 645);
            public static readonly IReadOnlyList<(int Lane, Rectangle Bounds)> Pads = new (int, Rectangle)[]
            {
                (0, new(40, 660, 51, 51)), (4, new(213, 660, 51, 51)), (6, new(333, 660, 51, 51)),
                (8, new(1043, 660, 51, 51)), (9, new(1120, 660, 51, 51))
            };
            public static readonly Rectangle BackIcon = new(107, 673, 30, 30);
            public static readonly Rectangle ConfirmIcon = new(1197, 663, 48, 48);
            public static readonly Rectangle Reset = new(936, 669, 38, 38);
            public static readonly Rectangle ResetIcon = new(940, 673, 30, 30);

            /// <summary>Darkens the left cymbal, which can still stop a listen that a pad started.</summary>
            public static readonly Rectangle LeftCymbalWash = new(34, 663, 112, 50);

            /// <summary>Darkens the pads that never do their footer job while listening.</summary>
            public static readonly IReadOnlyList<Rectangle> Washes = new Rectangle[]
            {
                new(207, 663, 100, 50), new(327, 663, 100, 50), new(1037, 663, 214, 50)
            };
        }

        /// <summary>
        /// Art: drumkit_neon_dialog.png. The reset prompt, on the panel and buttons that
        /// <see cref="ConfirmPrompt"/> hit-tests.
        /// </summary>
        public static class Dialog
        {
            private const int PanelPad = 70;
            private const int ButtonPad = 22;
            private static readonly Point Corner = ConfirmPrompt.Bounds.Location;

            public static readonly Rectangle PanelSource = new(0, 0, 700, 364);
            public static readonly Rectangle Panel = new(Corner.X - PanelPad, Corner.Y - PanelPad, 700, 364);
            public static readonly Color Shade = Color.Black * 0.6f;

            public static readonly NeonTextSlot Title = new(
                NeonFace.Black19, Color.White, new(Corner.X + 24, Corner.Y + 32), MaxWidth: 512, Scale: 0.947f,
                Spacing: BoldSpacing, Slanted: true);
            private static readonly NeonTextSlot MessageSlot = new(
                NeonFace.Medium13, PaleText, new(Corner.X + 24, Corner.Y + 76), MaxWidth: 512, Scale: 0.923f);
            public static readonly NeonTextSlot Hint = new(
                NeonFace.Medium13, new(159, 180, 230), new(Corner.X + 24, Corner.Y + 143), MaxWidth: 512,
                Scale: 0.81f);
            private static readonly NeonTextSlot ButtonSlot = new(
                NeonFace.Bold13, Color.White, Align: NeonAlign.Center, Scale: 0.98f, Spacing: BoldSpacing,
                Slanted: true);

            public static NeonTextSlot Message(int line) =>
                MessageSlot with { Anchor = MessageSlot.Anchor + new Vector2(0, 24 * line) };

            /// <summary>A button's cell, where it goes, and its label's style.</summary>
            public static (NeonSlice Art, NeonTextSlot Label) Button(bool confirm, bool focused)
            {
                var box = confirm ? ConfirmPrompt.ConfirmButton : ConfirmPrompt.CancelButton;
                int cell = (confirm ? 1 : 0) + (focused ? 2 : 0);
                var color = focused ? DarkText : confirm ? new Color(255, 196, 211) : Color.White;
                return (
                    new NeonSlice(
                        new Rectangle(cell * 194, 364, 194, 78),
                        new Rectangle(box.X - ButtonPad, box.Y - ButtonPad, 194, 78)),
                    ButtonSlot with { Color = color, Anchor = box.Center.ToVector2() });
            }
        }
    }
}
