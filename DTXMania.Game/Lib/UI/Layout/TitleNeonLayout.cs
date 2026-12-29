using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The CX Neon title screen layout (DTXCX-89), measured from the mockup at 1280x720.
    /// The backdrop with the drummer and wordmark (2_arcade.jpg) is the stage's own.
    /// </summary>
    internal static class TitleNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("Title.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>The picture drawn at its own size, which must be this one to fit the screen.</summary>
        public static readonly IReadOnlyDictionary<string, Point> UnscaledArtSizes = new Dictionary<string, Point>
        {
            [TexturePath.NeonTitleFooter] = new(1280, 75)
        };

        /// <summary>
        /// The three menu buttons. Art: 2_neon_row.png, and 2_neon_row_focused.png for the
        /// chosen one, which sits further left and has larger dark text. Both have their
        /// chevron on them.
        /// </summary>
        public static class Menu
        {
            /// <summary>The entries' names, in the stage's order.</summary>
            public static readonly IReadOnlyList<string> Labels = new[] { "GAME START", "CONFIG", "EXIT" };

            public const int ArtWidth = 439;
            public const int RowHeight = 71;
            private const int Top = 326;
            private const int Pitch = 81;
            private const int ArtLeft = 86;
            private const int FocusShift = -26;

            /// <summary>Where the chevron on the art begins, from the art's left edge.</summary>
            public const int ChevronLeft = 392;

            /// <summary>Where the button's art goes.</summary>
            public static Rectangle ArtBounds(int index, bool focused) =>
                new(Left(focused), Top + (index * Pitch), ArtWidth, RowHeight);

            /// <summary>
            /// The area that reacts to the mouse. It covers the button focused and not, so it
            /// stays put when the focus moves.
            /// </summary>
            public static Rectangle HitBounds(int index) =>
                Rectangle.Union(ArtBounds(index, focused: false), ArtBounds(index, focused: true));

            /// <summary>The place of the drum or gear, a cell of the icon sheet.</summary>
            public static Rectangle IconBounds(int index, bool focused) =>
                focused ? AroundIconCentre(index, focused, 60, 56) : AroundIconCentre(index, focused, 56, 52);

            /// <summary>EXIT's icon. Art: 2_neon_power.png.</summary>
            public static Rectangle PowerBounds(int index, bool focused) =>
                AroundIconCentre(index, focused, 36, 36);

            /// <summary>Pink on a dark button; it would be hard to see on the bright one.</summary>
            public static Color PowerColor(bool focused) => focused ? FocusedText : new Color(255, 147, 173);

            /// <summary>The entry's name, between the icon and the chevron.</summary>
            public static NeonTextSlot Label(int index, bool focused)
            {
                int left = Left(focused) + 110;
                return new NeonTextSlot(
                    focused ? NeonFace.Black26 : NeonFace.Black22,
                    focused ? FocusedText : new Color(242, 247, 255),
                    new Vector2(left, Top + (index * Pitch) + 37),
                    MaxWidth: Left(focused) + ChevronLeft - 12 - left, Spacing: focused ? -1f : -0.6f, Slanted: true);
            }

            private static readonly Color FocusedText = new(4, 21, 52);

            private static int Left(bool focused) => ArtLeft + (focused ? FocusShift : 0);

            private static Rectangle AroundIconCentre(int index, bool focused, int width, int height) =>
                new(Left(focused) + 64 - (width / 2), Top + (index * Pitch) + 35 - (height / 2), width, height);
        }

        /// <summary>Art: 2_neon_footer.png, with the pad pictures (pad_caps) and the check on it.</summary>
        public static class Footer
        {
            public static readonly Point ArtPosition = new(0, 645);
            public static readonly Rectangle Box = new(0, 655, 1280, 65);

            /// <summary>The high tom moves up, the low tom down; crash and ride choose.</summary>
            public static readonly IReadOnlyList<(int Lane, Rectangle Bounds)> Pads = new (int, Rectangle)[]
            {
                (4, new(161, 663, 46, 46)), (6, new(283, 663, 43, 43)),
                (8, new(1047, 660, 51, 51)), (9, new(1120, 658, 57, 57))
            };

            public static readonly Rectangle CheckBounds = new(1199, 665, 47, 47);

            /// <summary>The version number, in the free middle between arrows and strike panel.</summary>
            public static readonly NeonTextSlot Version = new(
                NeonFace.Oxanium12, new Color(129, 148, 196), new Vector2(690, 688), NeonAlign.Center,
                MaxWidth: 560);
        }
    }
}
