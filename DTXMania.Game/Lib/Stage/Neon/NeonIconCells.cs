using System;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The cells of ui_icons.png the Neon screens draw, in sheet order.</summary>
    internal enum NeonIcon
    {
        AllSongs, Recent, Bookmarks, Search, Tempo, Duration, Notes, Drums, Trophy,
        Skill, Combo, Clear, Back, Confirm, Difficulty, Folder, Settings,
        Reset = 18, Edit = 19, ByArtist = 20, Trash = 21, Cloud = 22, ByAuthor = 23
    }

    /// <summary>The icon sheet's cells and how an icon lines up with text beside it.</summary>
    internal static class NeonIconCells
    {
        private const int IconGap = 5;

        /// <summary>The source cell of an icon in ui_icons.png, four to a row.</summary>
        public static Rectangle IconSource(NeonIcon icon)
        {
            const int cell = SongSelectionUILayout.Tabs.IconCell;
            return new Rectangle((int)icon % 4 * cell, (int)icon / 4 * cell, cell, cell);
        }

        /// <summary>Centres an icon and the text after it, as one group. A width of 0 centres the icon alone.</summary>
        public static (Rectangle Icon, Vector2 TextLeft) CenterIconText(Vector2 center, int iconSize, float textWidth)
        {
            float width = textWidth > 0 ? iconSize + IconGap + textWidth : iconSize;
            var icon = new Rectangle(
                (int)MathF.Round(center.X - width / 2f), (int)MathF.Round(center.Y - iconSize / 2f), iconSize, iconSize);
            return (icon, new Vector2(icon.Right + IconGap, center.Y));
        }
    }
}
