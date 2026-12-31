using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// Draws the delete confirmation and its error box, last on both layouts (DTXCX-96
    /// spec section 5): the shared prompt Title uses, with the prompt's own faces the
    /// stage loaded and the CJK serif beside them for the name line. Knows nothing
    /// about songs or the stage.
    /// </summary>
    internal static class SongDeletePromptRenderer
    {
        public static void Draw(
            SpriteBatch spriteBatch,
            Texture2D? whitePixel,
            ISkinTheme? theme,
            ConfirmPrompt? prompt,
            ConfirmPrompt? errorBox,
            IFont? titleFont,
            IFont? bodyFont,
            IFont? buttonFont,
            IFont? bodyFallbackFont)
        {
            if (whitePixel == null
                || (prompt is not { IsOpen: true } && errorBox is not { IsOpen: true }))
                return;

            var palette = SkinPalette.Resolve(theme);
            prompt?.Draw(spriteBatch, whitePixel, palette, titleFont, bodyFont, buttonFont, bodyFallbackFont);
            errorBox?.Draw(spriteBatch, whitePixel, palette, titleFont, bodyFont, buttonFont, bodyFallbackFont);
        }
    }
}
