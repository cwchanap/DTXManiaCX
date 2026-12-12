using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.UI
{
    /// <summary>
    /// NX CPrivateFont "Edge" captions (song title / artist on the loading and result
    /// screens): one line of fill-coloured text inside a contrasting edge, squeezed
    /// horizontally once it is wider than its slot.
    /// </summary>
    public static class EdgeText
    {
        /// <summary>
        /// Horizontal squeeze NX applies to a caption wider than the limit
        /// (vcScaleRatio.X = limit / width); 1 when it fits or there is no limit.
        /// </summary>
        public static float ComputeSqueezedScaleX(float width, int maxWidth) =>
            maxWidth > 0 && width > maxWidth ? maxWidth / width : 1f;

        /// <summary>
        /// NotoSerifJP letters run ~15% taller and wider than the GDI+ sans NX draws its
        /// captions with at the same point size; this brings them to NX's size (and,
        /// with NotoSerifJP's taller ascent, onto NX's baseline).
        /// </summary>
        public const float NxFaceScale = 0.85f;

        /// <summary>
        /// GDI+ pads a caption bitmap on the left, so NX's first letter starts ~0.2 em
        /// right of the draw position.
        /// </summary>
        public const float LeftPaddingEm = 0.2f;

        /// <summary>
        /// At the same scale BIZ UDPGothic's capitals match NX's height, but they sit
        /// higher in the baked cell than NotoSerifJP's: its baseline lands ~0.18 em
        /// (of the NX point size) above NX's.
        /// </summary>
        public const float BizUdpGothicDropEm = 0.18f;

        /// <summary>
        /// Whole pixels to move a caption drawn at NX <paramref name="points"/> down so its
        /// baseline meets NX's; 0 for NotoSerifJP, whose offsets the layouts were tuned on.
        /// </summary>
        public static float BaselineOffsetY(IFont font, float points) =>
            DrawsBizUdpGothic((font as ManagedFont)?.LoadedAssetName, font?.SourcePath)
                ? MathF.Round(BizUdpGothicDropEm * points * 96f / 72f)
                : 0f;

        /// <summary>
        /// Whether the glyphs are BIZ UDPGothic's: judged by the loaded asset when known
        /// (a failed load falls back to NotoSerifJP but keeps the requested path), else
        /// by the requested family.
        /// </summary>
        internal static bool DrawsBizUdpGothic(string? loadedAssetName, string? sourcePath)
        {
            var family = loadedAssetName ?? Path.GetFileNameWithoutExtension(sourcePath ?? string.Empty);
            return family.StartsWith(SkinThemeExtensions.DefaultSongTitleFontFamily, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary><paramref name="position"/> moved down by <see cref="BaselineOffsetY"/>.</summary>
        public static Vector2 NxPosition(IFont font, Vector2 position, float points) =>
            new(position.X, position.Y + BaselineOffsetY(font, points));

        /// <summary>
        /// Scale that brings a baked SpriteFont to an NX point size. NX sizes its GDI+
        /// fonts in points and MonoGame bakes a SpriteFont's Size in points at 96 DPI,
        /// so both em boxes are pt * 96 / 72 px and the point-size ratio is the scale
        /// (times <see cref="NxFaceScale"/> for the face difference).
        /// </summary>
        public static float ScaleForPointSize(IFont font, float points) =>
            font.Size > 0 ? points / font.Size * NxFaceScale : 1f;

        /// <summary>Pixels NX's GDI+ padding moves a caption drawn at <paramref name="scale"/> right.</summary>
        public static float LeftPadding(IFont font, float scale) =>
            LeftPaddingEm * font.Size * 96f / 72f * scale;

        [ExcludeFromCodeCoverage]
        public static void Draw(SpriteBatch spriteBatch, IFont font, string text, Vector2 position,
            float scale, int maxWidth, Color fill, Color edge, int edgeThickness)
        {
            if (string.IsNullOrEmpty(text))
                return;

            float width = font.MeasureString(text).X * scale;
            var scaleVector = new Vector2(ComputeSqueezedScaleX(width, maxWidth) * scale, scale);
            position.X += LeftPadding(font, scale);

            for (int dy = -edgeThickness; dy <= edgeThickness; dy++)
            {
                for (int dx = -edgeThickness; dx <= edgeThickness; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    font.DrawString(spriteBatch, text, position + new Vector2(dx, dy), edge,
                        0f, Vector2.Zero, scaleVector, SpriteEffects.None, 0f);
                }
            }

            font.DrawString(spriteBatch, text, position, fill,
                0f, Vector2.Zero, scaleVector, SpriteEffects.None, 0f);
        }
    }
}
