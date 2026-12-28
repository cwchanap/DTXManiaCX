using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>One of the three category buttons: its art, icon and text, dark or bright.</summary>
    internal readonly record struct ConfigCategoryPlace(Point Art, Rectangle Icon, NeonTextSlot Text);

    /// <summary>
    /// Where a row's value goes: its text, the middle of the arrow at its left and the framed
    /// box it sits in while it is edited.
    /// </summary>
    internal readonly record struct ConfigValuePlace(NeonTextSlot Text, Vector2 LeftArrow, Rectangle Box);

    /// <summary>
    /// The CX Neon config screen layout (DTXCX-91), measured from the mockup at 1280x720.
    /// Its colours are its own: no other screen has these plates.
    /// </summary>
    internal static class ConfigNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("Config.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>The 1280x720 game screen; the sky fills it.</summary>
        public static readonly Rectangle Screen = new(0, 0, 1280, 720);

        private static readonly Color Light = new(244, 248, 255);

        /// <summary>Pixels between the letters of names, values and categories, as the mockup sets them.</summary>
        internal const float LetterSpacing = -0.5f;

        /// <summary>Text on a bright plate.</summary>
        private static readonly Color Dark = new(4, 21, 52);

        /// <summary>
        /// The art this layout cuts pieces out of. A file of another size cannot hold them,
        /// so the screen is not drawn with it.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, Point> CutArtSizes = new Dictionary<string, Point>
        {
            [TexturePath.NeonConfigValue] = new(92, 75),
            [TexturePath.NeonConfigArrows] = new(48, 24)
        };

        /// <summary>Art: 4_neon_header.png.</summary>
        public static class Header
        {
            public static readonly Point ArtPosition = Point.Zero;

            /// <summary>The bar down to its rule, without the glow under it.</summary>
            public static readonly Rectangle Box = new(0, 0, 1280, 74);
        }

        /// <summary>Art: 4_neon_picture_*.png, centred on (242, 252).</summary>
        public static class Picture
        {
            public static readonly Point ArtPosition = new(114, 124);
        }

        /// <summary>Art: 4_neon_category.png and 4_neon_category_on.png.</summary>
        public static class Categories
        {
            private const int ArtX = 59;
            private const int FirstTop = 357;
            private const int Pitch = 75;
            private const int MiddleY = 33;
            private const float WordY = 34.25f;

            /// <summary>The current category stands this much further right.</summary>
            private const int LitShift = 12;

            // Word and where it starts, icon, its middle and size, in the stage's order.
            private static readonly (string Word, float WordX, NeonIcon Icon, float IconX, int Size)[] Parts =
            {
                ("SYSTEM", 147, NeonIcon.Settings, 107, 38), ("DRUMS", 151, NeonIcon.Drums, 109, 40),
                ("EXIT", 147, NeonIcon.Back, 107, 38)
            };

            public static readonly IReadOnlyList<string> Pictures = new[]
            {
                TexturePath.NeonConfigPictureSystem, TexturePath.NeonConfigPictureDrums,
                TexturePath.NeonConfigPictureExit
            };

            public static int Count => Parts.Length;

            public static string Word(int category) => Parts[category].Word;

            public static NeonIcon Icon(int category) => Parts[category].Icon;

            public static ConfigCategoryPlace Place(int category, bool current)
            {
                var part = Parts[category];
                int shift = current ? LitShift : 0;
                int top = FirstTop + category * Pitch;
                return new ConfigCategoryPlace(
                    new Point(ArtX + shift, top),
                    Around(new Vector2(part.IconX + shift, top + MiddleY), part.Size),
                    new NeonTextSlot(
                        NeonFace.Black19, current ? Dark : Light, new Vector2(part.WordX + shift, top + WordY),
                        MaxWidth: 220, Spacing: LetterSpacing, Slanted: true));
            }
        }

        /// <summary>Art: 4_neon_row.png and 4_neon_row_on.png.</summary>
        public static class Rows
        {
            public const int Visible = 8;

            /// <summary>The focused row stays at the fourth place until the list reaches an end.</summary>
            private const int FocusPlace = 3;

            private const int ArtX = 484;
            private const int ArtWidth = 737;
            private const int Top = 116;
            private const int Pitch = 63;
            private const int Height = 57;
            private const int MiddleY = 29;

            /// <summary>Not a whole or half pixel, so that every row rounds the same way.</summary>
            private const float TextY = 29.25f;
            private const int NameX = 521;

            /// <summary>The value's usual room, between its two arrows. A long one takes more at the left.</summary>
            private const int ValueRight = 1166;
            private const int ValueWidth = 180;

            /// <summary>From the value's room to the left arrow's middle and to the box's left edge.</summary>
            private const int ArrowGap = 14;
            private const int EditArrowGap = 16;
            private const int BoxGap = 36;

            /// <summary>Free space between a name and the box of a long value.</summary>
            private const int NameGap = 14;

            private const int BoxRight = 1198;
            private const int BoxTop = 7;
            private const int BoxHeight = 43;

            public static readonly Rectangle Area = new(ArtX, Top, ArtWidth, (Visible - 1) * Pitch + Height);

            public static readonly Color ArrowColor = Light;
            public static readonly Color ArrowOnBright = Dark;
            public static readonly Color ArrowEditing = new(117, 250, 255);
            private static readonly Color ValueColor = new(138, 244, 255);

            /// <summary>The first of the visible rows, for a focused row out of <paramref name="count"/>.</summary>
            public static int First(int focused, int count) =>
                Math.Clamp(focused - FocusPlace, 0, Math.Max(0, count - Visible));

            /// <param name="row">Place among the visible rows, 0 to 7.</param>
            public static Rectangle Art(int row) => new(ArtX, Top + row * Pitch, ArtWidth, Height);

            public static NeonTextSlot Name(int row, bool bright) => new(
                NeonFace.Bold15, bright ? Dark : Light, new Vector2(NameX, Art(row).Y + TextY),
                MaxWidth: ValueRight - ValueWidth - BoxGap - NameGap - NameX, Spacing: LetterSpacing,
                Slanted: true);

            /// <summary>
            /// The value of a row whose name is <paramref name="nameWidth"/> wide.
            /// <paramref name="valueWidth"/> is the value's full width; a text that is still too
            /// wide for its place is narrowed, then cut, by the slot.
            /// </summary>
            public static ConfigValuePlace Value(
                int row, float nameWidth, float valueWidth, bool bright, bool editing)
            {
                int room = ValueRight - BoxGap - NameGap - NameX - (int)MathF.Ceiling(nameWidth);
                int width = Math.Clamp((int)MathF.Ceiling(valueWidth), ValueWidth, Math.Max(ValueWidth, room));
                int left = ValueRight - width;
                var color = editing ? Color.White : bright ? Dark : ValueColor;
                return new ConfigValuePlace(
                    new NeonTextSlot(
                        NeonFace.Bold15, color, new Vector2(left + width / 2f, Art(row).Y + TextY),
                        NeonAlign.Center, width, Spacing: LetterSpacing, Slanted: true),
                    new Vector2(left - (editing ? EditArrowGap : ArrowGap), ArrowY(row)),
                    new Rectangle(left - BoxGap, Art(row).Y + BoxTop, BoxRight - left + BoxGap, BoxHeight));
            }

            /// <summary>The middle of the arrow at the right of a value, or of a row that opens something.</summary>
            public static Vector2 RightArrow(int row, bool editing) =>
                new(editing ? 1178 : 1180, ArrowY(row));

            /// <summary>The five pads of the Drum Key Mapping row, and the arrow after them.</summary>
            public static readonly IReadOnlyList<int> MappingLanes = new[] { 3, 4, 5, 6, 7 };

            public static Rectangle MappingPad(int row, int index) =>
                Around(new Vector2(983 + index * 42, Middle(row)), 37);

            public static Vector2 MappingArrow(int row) => new(1186, Middle(row));

            private static int Middle(int row) => Art(row).Y + MiddleY;

            private static int ArrowY(int row) => Middle(row) + 2;
        }

        /// <summary>The framed box of an edited value. Art: 4_neon_value.png.</summary>
        public static class ValueBox
        {
            /// <summary>The glow and lean around the box in its art, and the art's fixed ends.</summary>
            public const int Margin = 16;
            public const int End = 42;

            public static Rectangle Art(Rectangle box)
            {
                box.Inflate(Margin, Margin);
                return box;
            }
        }

        /// <summary>Art: 4_neon_arrows.png, two square cells.</summary>
        public static class Arrows
        {
            public static readonly Point Size = new(24, 24);

            public static Rectangle Source(bool editing) => new(new Point(editing ? Size.X : 0, 0), Size);
        }

        /// <summary>The thin bar right of the rows that shows which part of a long list is visible.</summary>
        public static class Position
        {
            public static readonly Rectangle Track = new(1236, Rows.Area.Y, 4, Rows.Area.Height);
            public static readonly Color TrackColor = new Color(86, 98, 191) * 0.45f;
            public static readonly Color ThumbColor = new(138, 244, 255);

            /// <summary>Null when all rows are visible.</summary>
            public static Rectangle? Thumb(int first, int count)
            {
                if (count <= Rows.Visible)
                    return null;

                int height = Track.Height * Rows.Visible / count;
                int top = Track.Y + (Track.Height - height) * first / (count - Rows.Visible);
                return new Rectangle(Track.X, top, Track.Width, height);
            }
        }

        /// <summary>One line above the rows: a running or finished import or reload.</summary>
        public static readonly NeonTextSlot Status = new(
            NeonFace.Medium13, new Color(180, 220, 255), new Vector2(521, 95), MaxWidth: 690);

        /// <summary>What the focused setting does, under the rows.</summary>
        public static class Help
        {
            public const int Width = 690;

            public static readonly IReadOnlyList<NeonTextSlot> Lines = new[] { Line(625), Line(642) };

            private static NeonTextSlot Line(int middleY) => new(
                NeonFace.Medium13, new Color(191, 214, 255), new Vector2(521, middleY), MaxWidth: Width);
        }

        /// <summary>
        /// Art: 4_neon_footer.png and, with the low tom further right for the two words,
        /// 4_neon_footer_edit.png. The pads are the ones that work here.
        /// </summary>
        public static class Footer
        {
            public static readonly Point ArtPosition = new(0, 645);
            public static readonly Rectangle Box = new(0, 655, 1280, 65);

            // Lane, middle of its cap and how wide the picture's box is.
            private static readonly (int Lane, int X, int Width)[] Caps =
            {
                (0, 65, 51), (4, 238, 44), (6, 358, 44), (8, 1073, 51), (9, 1149, 56)
            };

            private const int LowTomShiftEditing = 103;

            public static IEnumerable<(int Lane, Rectangle Bounds)> Pads(bool editing)
            {
                foreach (var (lane, x, width) in Caps)
                {
                    int middle = editing && lane == 6 ? x + LowTomShiftEditing : x;
                    yield return (lane, new Rectangle(middle - width / 2, 664, width, 45));
                }
            }

            public static readonly (NeonIcon Icon, Rectangle Bounds) Back =
                (NeonIcon.Back, Around(new Vector2(122, 688), 30));

            /// <summary>Tab, to the other category; not while editing.</summary>
            public static readonly (NeonIcon Icon, Rectangle Bounds) OtherCategory =
                (NeonIcon.Folder, Around(new Vector2(954, 688), 36));

            public static readonly (NeonIcon Icon, Rectangle Bounds) Confirm =
                (NeonIcon.Confirm, Around(new Vector2(1222, 691), 48));

            private static readonly NeonTextSlot Word = new(
                NeonFace.Bold12, new Color(191, 238, 255), Spacing: -0.9f);

            public static readonly NeonTextSlot Increase = Word with { Anchor = new Vector2(330, 689) };
            public static readonly NeonTextSlot Decrease = Word with { Anchor = new Vector2(552, 689) };
        }

        private static Rectangle Around(Vector2 middle, int size) =>
            new((int)MathF.Round(middle.X - size / 2f), (int)MathF.Round(middle.Y - size / 2f), size, size);
    }
}
