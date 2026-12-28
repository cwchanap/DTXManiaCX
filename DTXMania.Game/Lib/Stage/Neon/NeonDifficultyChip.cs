#nullable enable

using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The difficulty badge of the CX Neon gameplay screens: the loading screen's art, name and level.</summary>
    internal sealed class NeonDifficultyChip
    {
        private readonly Rectangle _art;
        private readonly Color _tint;
        private readonly NeonTextSlot _nameSlot, _levelSlot;
        private readonly NeonLabel? _name, _level;

        /// <param name="art">Where the art goes, glow included.</param>
        public NeonDifficultyChip(
            Rectangle art, int tier, NeonLabel? name, NeonTextSlot nameSlot, NeonLabel? level, NeonTextSlot levelSlot)
        {
            _art = art;
            _tint = NeonPalette.Tier(tier);
            _name = name;
            _nameSlot = nameSlot;
            _level = level;
            _levelSlot = levelSlot;
        }

        /// <summary>The level always shows whole; a long name is narrowed, then cut.</summary>
        /// <param name="room">What name and level share, without the gap between them.</param>
        public static (NeonLabel? Name, NeonLabel? Level) Fit(
            NeonFontSet fonts, float room, NeonTextSlot name, NeonTextSlot level, string nameText, string levelText)
        {
            var levelLabel = level.Fit(fonts, levelText);
            int nameRoom = (int)MathF.Floor(room - (levelLabel?.Width(level.Spacing) ?? 0f));
            return ((name with { MaxWidth = nameRoom }).Fit(fonts, nameText), levelLabel);
        }

        public void Draw(NeonCanvas canvas)
        {
            const int slice = SongTransitionNeonLayout.Badge.ArtSlice;
            canvas.Sliced(TexturePath.NeonTransitionChip, _art, slice, slice, tint: _tint);
            canvas.Sliced(TexturePath.NeonTransitionChipShade, _art, slice, slice);
            canvas.Text(_name, _nameSlot);
            canvas.Text(_level, _levelSlot);
        }
    }
}
