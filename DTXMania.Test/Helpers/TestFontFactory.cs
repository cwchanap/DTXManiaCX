using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Test.Helpers
{
    /// <summary>
    /// Builds a real SpriteFont over a 1x1 atlas. Device tests need a usable font but the
    /// Content Pipeline is unavailable in unit tests, so every printable ASCII character maps
    /// to the same one-pixel glyph with a two-pixel advance (width 1, right bearing 1). Callers
    /// own both the returned font and the texture it samples.
    /// </summary>
    /// <remarks>
    /// Every glyph also shares identical bounds/cropping/kerning, so do not wrap the
    /// result in <see cref="ManagedFont"/>: its mass-.notdef filter treats a glyph
    /// signature shared by 8+ codepoints as the .notdef slot and would classify all
    /// ASCII as unsupported. Pass it as a raw SpriteFont (or behind a mock IFont), or
    /// use a real baked font when coverage itself is under test.
    /// </remarks>
    public static class TestFontFactory
    {
        public static SpriteFont Create(GraphicsDevice graphicsDevice, out Texture2D texture, int lineSpacing = 38)
        {
            return Create(graphicsDevice, Color.White, out texture, lineSpacing);
        }

        /// <summary>
        /// Uniform-atlas variant: every glyph samples <paramref name="atlasColor"/>,
        /// so pixel readback can prove WHICH face carried the ink (a red atlas
        /// renders red text, a white atlas renders white text).
        /// </summary>
        public static SpriteFont Create(GraphicsDevice graphicsDevice, Color atlasColor, out Texture2D texture, int lineSpacing = 38)
        {
            return CreateCore(graphicsDevice, atlasColor, null, null, out texture, lineSpacing);
        }

        /// <summary>
        /// Two-texel variant: every glyph samples <paramref name="atlasColor"/>
        /// (texel 0) except <paramref name="accentGlyph"/>, which samples texel 1
        /// (<paramref name="accentColor"/>). Lets a test prove a specific glyph —
        /// e.g. the U+2605 bookmark star, which sits outside ASCII and would
        /// otherwise be indistinguishable from the '?' default substitution —
        /// was actually drawn rather than merely attempted.
        /// </summary>
        public static SpriteFont CreateWithAccentedGlyph(
            GraphicsDevice graphicsDevice, Color atlasColor, char accentGlyph, Color accentColor,
            out Texture2D texture, int lineSpacing = 38)
        {
            return CreateCore(graphicsDevice, atlasColor, accentGlyph, accentColor, out texture, lineSpacing);
        }

        private static SpriteFont CreateCore(
            GraphicsDevice graphicsDevice, Color atlasColor, char? accentGlyph, Color? accentColor,
            out Texture2D texture, int lineSpacing)
        {
            var hasAccent = accentGlyph.HasValue && accentColor.HasValue;
            texture = new Texture2D(graphicsDevice, hasAccent ? 2 : 1, 1);
            texture.SetData(hasAccent ? new[] { atlasColor, accentColor!.Value } : new[] { atlasColor });
            return BuildSpriteFont(texture, hasAccent ? accentGlyph : null, lineSpacing);
        }

        /// <summary>
        /// Headless twin of the device factory for tests that inspect the built
        /// SpriteFont's glyph tables: identical construction over a
        /// caller-owned atlas that is never sampled. Pass a two-texel-wide
        /// texture when <paramref name="accentGlyph"/> is set.
        /// </summary>
        internal static SpriteFont CreateOverTexture(Texture2D texture, char? accentGlyph = null)
        {
            return BuildSpriteFont(texture, accentGlyph, lineSpacing: 38);
        }

        private static SpriteFont BuildSpriteFont(Texture2D texture, char? accentGlyph, int lineSpacing)
        {
            // (char, atlas rect) pairs sorted ascending — SpriteFont requires an
            // ascending character map, and the accent glyph may live outside
            // the ASCII range (U+2605 sorts after '~'). Texel 0 carries the
            // uniform atlas color; the accent glyph alone samples texel 1.
            var glyphs = new List<(char Character, Rectangle AtlasRect)>();
            for (var c = ' '; c <= '~'; c++)
                glyphs.Add((c, new Rectangle(0, 0, 1, 1)));
            if (accentGlyph.HasValue)
            {
                var accent = accentGlyph.Value;
                var atlasRect = new Rectangle(1, 0, 1, 1);
                var index = glyphs.FindIndex(g => g.Character == accent);
                if (index >= 0)
                    glyphs[index] = (accent, atlasRect);
                else
                    glyphs.Add((accent, atlasRect));
                glyphs.Sort((a, b) => a.Character.CompareTo(b.Character));
            }

            var characters = new List<char>();
            var glyphBounds = new List<Rectangle>();
            var cropping = new List<Rectangle>();
            var kerning = new List<Vector3>();
            foreach (var (character, atlasRect) in glyphs)
            {
                characters.Add(character);
                // glyphBounds selects the sampled atlas texels
                // (Glyph.BoundsInTexture); cropping only offsets the draw
                // position, so the accent rect must land here. Every glyph
                // keeps the shared 1x1 layout crop.
                glyphBounds.Add(atlasRect);
                cropping.Add(new Rectangle(0, 0, 1, 1));
                kerning.Add(new Vector3(0f, 1f, 1f));
            }

            return new SpriteFont(texture, glyphBounds, cropping, characters, lineSpacing, 0f, kerning, '?');
        }

        /// <summary>
        /// Runs <paramref name="action"/> with ManagedFont's static font factory forced
        /// unavailable (ContentManager null, font cache emptied), so code under test takes its
        /// font-unavailable path. Captures and restores ManagedFont's static state; callers must
        /// be in <c>[Collection("ManagedFont")]</c> so static mutations are serialized.
        /// </summary>
        internal static T WithManagedFontUnavailable<T>(Func<T> action)
        {
            var state = ManagedFont.CaptureFontFactoryStateForTesting();
            try
            {
                ManagedFont.ResetFontFactoryForTesting();
                return action();
            }
            finally
            {
                ManagedFont.RestoreFontFactoryStateForTesting(
                    state.ContentManager, state.DefaultFont, state.LoadedFonts);
            }
        }
    }
}
