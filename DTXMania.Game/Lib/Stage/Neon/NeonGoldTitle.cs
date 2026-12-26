using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The gold title of the Neon screens: gradient, edge glow and drop shadow.</summary>
    internal static class NeonGoldTitle
    {
        /// <summary>
        /// Makes the title texture for <paramref name="label"/> placed at <paramref name="anchor"/>.
        /// The target is sized from the label box unless <paramref name="includeGlyphInk"/> is true.
        /// The gradient runs <paramref name="inkHalf"/> above and below the anchor; null takes
        /// half the face's baked size, which fits a title drawn at that size.
        /// </summary>
        public static NeonGradientText Render(
            SpriteBatch batch, NeonFace face, NeonLabel label, Vector2 anchor, bool includeGlyphInk,
            float? inkHalf = null)
        {
            float half = inkHalf ?? NeonFontSet.Spec(face).Size * 0.5f;
            var glow = NeonPalette.TitleEdge * 0.07f;
            return NeonGradientText.Render(
                batch, new[] { (label, label.TopLeft(anchor)) }, anchor.Y - half, anchor.Y + half,
                NeonPalette.TitleStops,
                new (Vector2, Color)[]
                {
                    (new(-4f, 0f), glow), (new(4f, 0f), glow), (new(0f, -4f), glow), (new(0f, 6f), glow),
                    (new(-3f, -3f), glow), (new(3f, -3f), glow), (new(-3f, 5f), glow), (new(3f, 5f), glow),
                    (new(0f, 4f), NeonPalette.TitleDrop), (new(-1f, 5f), NeonPalette.TitleDrop),
                    (new(-1f, 2f), NeonPalette.TitleEdge)
                },
                includeGlyphInk);
        }
    }
}
