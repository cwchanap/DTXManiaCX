using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>
    /// How one line of a CX Neon screen is written: face, colour, size, the widest it may
    /// be (0 = no limit) and where its anchor is. An anchor's Y is the vertical centre of
    /// the capitals or digits. <paramref name="Slanted"/> lines go through the slanted pass.
    /// </summary>
    internal readonly record struct NeonTextSlot(
        NeonFace Face, Color Color, Vector2 Anchor = default, NeonAlign Align = NeonAlign.Left,
        int MaxWidth = 0, float Scale = 1f, float Spacing = 0f, bool Slanted = false)
    {
        /// <summary><paramref name="text"/> in this line's face, narrowed or cut to its width.</summary>
        public NeonLabel? Fit(NeonFontSet fonts, string? text) =>
            fonts.Label(Face, text, MaxWidth, Spacing, Scale);
    }
}
