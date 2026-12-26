using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>One string ready to draw: its face, the text (cut if needed) and its scale.</summary>
    internal readonly record struct NeonRun(IFont Font, string Text, Vector2 Scale)
    {
        /// <summary>Drawn size on screen, before the slant.</summary>
        internal Vector2 Size => Font.MeasureString(Text) * Scale;
    }

    /// <summary>Glyph ink bounds relative to a label's top-left, before any slant or turn.</summary>
    internal readonly record struct NeonInkBounds(float Left, float Top, float Right, float Bottom);

    /// <summary>
    /// Text rules of the Neon song select (HPA-1107): which face draws a string, how it
    /// fits a width and where it goes under the slant. No textures, no graphics device.
    /// </summary>
    internal static class NeonText
    {
        /// <summary>Long text is narrowed down to this share of its width before it is cut.</summary>
        internal const float MinWidthScale = 0.6f;

        /// <summary>The one angle of all slanted text: the mockup's most used skew.</summary>
        internal const float SlantDegrees = 8f;

        private static readonly float SlantTangent = MathF.Tan(MathHelper.ToRadians(SlantDegrees));

        private static readonly ConditionalWeakTable<SpriteFont, Dictionary<char, SpriteFont.Glyph>> GlyphTables = new();

        /// <summary><paramref name="text"/> with each run of white space, line breaks too, as one space.</summary>
        [return: NotNullIfNotNull(nameof(text))]
        internal static string? SingleLine(string? text) =>
            text == null ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        /// <summary>SpriteBatch transform of the slanted pass: letter tops lean right.</summary>
        internal static Matrix SlantMatrix => Matrix.Identity with { M21 = -SlantTangent };

        /// <summary>
        /// Draw position inside the <see cref="SlantMatrix"/> pass for text of
        /// <paramref name="height"/> that belongs at <paramref name="position"/>. The matrix
        /// pulls everything left by its distance from the top of the screen; giving the
        /// text's middle row that much back makes each string lean around its own middle.
        /// </summary>
        internal static Vector2 SlantedPosition(Vector2 position, float height) =>
            new(position.X + SlantTangent * (position.Y + height / 2f), position.Y);

        /// <summary>
        /// Draw position inside <see cref="SlantMatrix"/> for <paramref name="label"/> at
        /// <paramref name="anchor"/>, aligned by its width with <paramref name="spacing"/>
        /// between letters and leaning about its own middle row.
        /// </summary>
        internal static Vector2 SlantedTopLeft(
            NeonLabel label, Vector2 anchor, NeonAlign align = NeonAlign.Left, float spacing = 0f)
        {
            var topLeft = label.TopLeft(anchor, align, spacing);
            return SlantedPosition(topLeft, (anchor.Y - topLeft.Y) * 2f);
        }

        /// <summary>
        /// Ink rectangle of the glyphs <paramref name="label"/> draws, relative to its
        /// top-left. Mirrors SpriteBatch.DrawString's pen advance and glyph resolution with
        /// the baked glyph bounds, so ink wider than the measured advance is included.
        /// </summary>
        internal static NeonInkBounds InkBounds(NeonLabel label, float spacing = 0f)
        {
            var box = new NeonInkBounds(0f, 0f, label.Size.X, label.Size.Y);
            var glyphs = GlyphInkBounds(label, spacing);
            float left = float.MaxValue, top = float.MaxValue;
            float right = float.MinValue, bottom = float.MinValue;
            foreach (var glyph in glyphs)
            {
                left = MathF.Min(left, glyph.Left);
                top = MathF.Min(top, glyph.Top);
                right = MathF.Max(right, glyph.Right);
                bottom = MathF.Max(bottom, glyph.Bottom);
            }
            return glyphs.Count == 0 ? box : new NeonInkBounds(left, top, right, bottom);
        }

        /// <summary>
        /// One ink rectangle per drawn glyph, relative to the label's top-left, in draw
        /// order. A label whose font has no baked glyph table yields one box-sized rectangle.
        /// </summary>
        internal static IReadOnlyList<NeonInkBounds> GlyphInkBounds(NeonLabel label, float spacing = 0f)
        {
            var box = new NeonInkBounds(0f, 0f, label.Size.X, label.Size.Y);
            var font = label.Run.Font.SpriteFont;
            if (font == null || string.IsNullOrEmpty(label.Run.Text) || font.Glyphs == null)
                return new[] { box };

            var glyphs = GlyphTables.GetValue(font, static f => f.GetGlyphs());
            var scale = label.Run.Scale;
            float glyphSpacing = font.Spacing + (scale.X != 0f ? spacing / scale.X : 0f);
            float offsetX = 0f, offsetY = 0f;
            bool first = true;
            var bounds = new List<NeonInkBounds>();
            foreach (char c in label.Run.Text)
            {
                if (c == '\r')
                    continue;
                if (c == '\n')
                {
                    offsetX = 0f;
                    offsetY += font.LineSpacing;
                    first = true;
                    continue;
                }
                if (!TryResolveGlyph(font, glyphs, c, out var glyph))
                    continue;
                if (first)
                {
                    offsetX = MathF.Max(glyph.LeftSideBearing, 0f);
                    first = false;
                }
                else
                {
                    offsetX += glyphSpacing + glyph.LeftSideBearing;
                }

                // A mapped whitespace glyph can park a blank texel far outside the line.
                if (!(char.IsWhiteSpace(c) && glyphs.ContainsKey(c))
                    && glyph.BoundsInTexture.Width > 0 && glyph.BoundsInTexture.Height > 0)
                {
                    float inkLeft = offsetX + glyph.Cropping.X;
                    float inkTop = offsetY + glyph.Cropping.Y;
                    bounds.Add(new NeonInkBounds(
                        inkLeft * scale.X, inkTop * scale.Y,
                        (inkLeft + glyph.BoundsInTexture.Width) * scale.X,
                        (inkTop + glyph.BoundsInTexture.Height) * scale.Y));
                }
                offsetX += glyph.Width + glyph.RightSideBearing;
            }

            return bounds.Count > 0 ? bounds : new[] { box };
        }

        private static bool TryResolveGlyph(
            SpriteFont font, IReadOnlyDictionary<char, SpriteFont.Glyph> glyphs, char c,
            out SpriteFont.Glyph glyph)
        {
            if (TryLookupGlyph(glyphs, c, out glyph))
                return true;
            // MonoGame resolves DefaultCharacter through the same case fallback when set.
            return font.DefaultCharacter is { } fallback && TryLookupGlyph(glyphs, fallback, out glyph);
        }

        private static bool TryLookupGlyph(
            IReadOnlyDictionary<char, SpriteFont.Glyph> glyphs, char c, out SpriteFont.Glyph glyph)
        {
            if (glyphs.TryGetValue(c, out glyph))
                return true;
            return glyphs.TryGetValue(char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c), out glyph);
        }

        /// <summary>
        /// The run that draws <paramref name="text"/> in a role of <paramref name="pointSize"/>.
        /// The face is <paramref name="roleFont"/> when it covers the whole string, else
        /// the CJK fallback: the first of <paramref name="fallbacks"/> (smallest first) at least
        /// as large as the role. Either is scaled to the role's size. Text wider than
        /// <paramref name="maxWidth"/> (0 = no limit) is narrowed down to 60%, then cut;
        /// <paramref name="spacing"/> is the screen pixels drawn between letters, which the
        /// room has to hold too. Null when neither face was loaded.
        /// </summary>
        internal static NeonRun? Fit(
            string? text, IFont? roleFont, float pointSize, IReadOnlyList<IFont?> fallbacks, int maxWidth = 0,
            float spacing = 0f)
        {
            var fallback = fallbacks.FirstOrDefault(f => f?.Size >= pointSize)
                ?? fallbacks.LastOrDefault(f => f != null);
            var font = DisplayText.SelectFont(text, roleFont, fallback);
            if (font == null)
                return null;

            var shown = text ?? string.Empty;
            var scale = (float)pointSize / font.Size;
            // Only the glyphs can narrow: the letter spacing is added in screen pixels.
            float Gaps(string value) => spacing * Math.Max(0, value.Length - 1);
            var width = font.MeasureString(shown).X * scale;
            var room = maxWidth - Gaps(shown);
            var narrow = maxWidth > 0 && width > room ? room / width : 1f;
            if (narrow < MinWidthScale)
            {
                narrow = MinWidthScale;
                shown = TextHelper.TruncateToWidthCore(
                    shown, maxWidth,
                    cut => new Vector2(font.MeasureString(cut).X * scale * MinWidthScale + Gaps(cut), 0f),
                    truncateStart: false);
            }

            return new NeonRun(font, shown, new Vector2(scale * narrow, scale));
        }
    }
}
