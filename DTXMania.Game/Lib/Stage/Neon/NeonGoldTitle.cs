#nullable enable

using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>
    /// The colours of a title: gradient stops, the flat copies under it, and how far above and
    /// below its middle the gradient runs.
    /// </summary>
    internal sealed record NeonTitleLook(
        IReadOnlyList<(float At, Color Color)> Stops, IReadOnlyList<(Vector2 Offset, Color Color)> Copies,
        float InkHalf);

    /// <summary>The gold title of the Neon screens: gradient, edge glow and drop shadow.</summary>
    internal static class NeonGoldTitle
    {
        private static readonly Color Glow = NeonPalette.TitleEdge * 0.07f;

        private static readonly (Vector2, Color)[] Copies =
        {
            (new(-4f, 0f), Glow), (new(4f, 0f), Glow), (new(0f, -4f), Glow), (new(0f, 6f), Glow),
            (new(-3f, -3f), Glow), (new(3f, -3f), Glow), (new(-3f, 5f), Glow), (new(3f, 5f), Glow),
            (new(0f, 4f), NeonPalette.TitleDrop), (new(-1f, 5f), NeonPalette.TitleDrop),
            (new(-1f, 2f), NeonPalette.TitleEdge)
        };

        /// <summary>The usual gold for a title drawn <paramref name="inkHalf"/> above and below its middle.</summary>
        public static NeonTitleLook Gold(float inkHalf) => new(NeonPalette.TitleStops, Copies, inkHalf);

        /// <summary>
        /// Makes the title texture for <paramref name="label"/> placed at <paramref name="anchor"/>.
        /// The target is sized from the label box unless <paramref name="includeGlyphInk"/> is true.
        /// The gradient runs <paramref name="inkHalf"/> above and below the anchor; null takes
        /// half the face's baked size, which fits a title drawn at that size.
        /// </summary>
        public static NeonGradientText Render(
            SpriteBatch batch, NeonFace face, NeonLabel label, Vector2 anchor, bool includeGlyphInk,
            float? inkHalf = null) =>
            Render(batch, face, label, anchor, includeGlyphInk, Gold(inkHalf ?? NeonFontSet.Spec(face).Size * 0.5f));

        /// <summary>As above, in the colours of <paramref name="look"/>.</summary>
        public static NeonGradientText Render(
            SpriteBatch batch, NeonFace face, NeonLabel label, Vector2 anchor, bool includeGlyphInk,
            NeonTitleLook look) =>
            NeonGradientText.Render(
                batch, new[] { (label, label.TopLeft(anchor)) }, anchor.Y - look.InkHalf, anchor.Y + look.InkHalf,
                look.Stops, look.Copies, includeGlyphInk);
    }
}
