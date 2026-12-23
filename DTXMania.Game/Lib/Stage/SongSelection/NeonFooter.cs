using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>The two footers of the Neon song select (HPA-1107): drum pads or keys.</summary>
    internal sealed class NeonFooter
    {
        private readonly NeonLabel? _timesTwo;
        private readonly NeonLabel? _song;
        private readonly NeonLabel? _difficulty;
        private readonly NeonLabel? _enter;
        private readonly NeonLabel? _select;
        private readonly NeonLabel? _question;

        // The key hints for each captions/All Songs pair, with their text already fitted.
        private readonly Dictionary<(bool, bool), List<(NeonKeyHint Hint, NeonLabel? Key, NeonLabel? Caption)>>
            _hints = new();

        public NeonFooter(NeonFontSet fonts)
        {
            _timesTwo = fonts.Label(NeonFace.Oxanium15, "×2");
            _song = fonts.Label(NeonFace.Medium13, "Song");
            _difficulty = fonts.Label(NeonFace.Medium13, "Difficulty");
            _enter = fonts.Label(NeonFace.Bold11, "ENTER");
            _select = fonts.Label(NeonFace.Black19, "SELECT");
            _question = fonts.Label(NeonFace.Bold15, "?");

            foreach (bool captions in new[] { false, true })
            {
                foreach (bool allSongs in new[] { false, true })
                {
                    var hints = new List<(NeonKeyHint, NeonLabel?, NeonLabel?)>();
                    foreach (var hint in SongSelectionNeonLayout.KeyFooter.Hints(captions, allSongs))
                    {
                        hints.Add((
                            hint,
                            fonts.Label(NeonFace.Bold11, hint.Key, hint.Keycap.Width - 4),
                            fonts.Label(NeonFace.Medium13, hint.Caption)));
                    }
                    _hints[(captions, allSongs)] = hints;
                }
            }
        }

        public void Draw(NeonCanvas canvas, bool keyboardHints, bool captions, bool allSongs)
        {
            if (keyboardHints)
                DrawKeys(canvas, captions, allSongs);
            else
                DrawPads(canvas);

            var ring = SongSelectionNeonLayout.Help.Ring(keyboardHints, captions, allSongs);
            // In the keyboard view "?" toggles the captions, and stays lit while they show.
            bool lit = keyboardHints && captions;
            canvas.Image(
                lit ? TexturePath.NeonHelpOn : TexturePath.NeonHelp,
                SongSelectionNeonLayout.Help.ArtBounds(ring));
            canvas.Text(
                _question, ring.Center.ToVector2(), lit ? NeonPalette.HelpOnText : NeonPalette.HelpText,
                NeonAlign.Center);
        }

        private void DrawPads(NeonCanvas canvas)
        {
            canvas.Image(TexturePath.NeonFooterPads, SongSelectionNeonLayout.PadFooter.ArtPosition);
            foreach (var (lane, bounds) in SongSelectionNeonLayout.PadFooter.Pads)
                canvas.Pad(lane, bounds);
            foreach (var (icon, bounds) in SongSelectionNeonLayout.PadFooter.Icons)
                canvas.Icon(icon, bounds, Color.White);
            foreach (var center in SongSelectionNeonLayout.PadFooter.TimesTwoCenters)
                canvas.SlantedText(_timesTwo, center, NeonPalette.TimesTwo, NeonAlign.Center);
        }

        private void DrawKeys(NeonCanvas canvas, bool captions, bool allSongs)
        {
            canvas.Image(TexturePath.NeonFooterKeys, SongSelectionNeonLayout.KeyFooter.ArtPosition);
            canvas.Text(_song, SongSelectionNeonLayout.KeyFooter.SongLeft, NeonPalette.FooterText);
            canvas.Text(_difficulty, SongSelectionNeonLayout.KeyFooter.DifficultyLeft, NeonPalette.FooterText);

            foreach (var (hint, key, caption) in _hints[(captions, allSongs)])
            {
                canvas.Sliced(TexturePath.NeonKeycap, hint.Keycap, 8, 8);
                canvas.Text(
                    key, new Vector2(hint.Keycap.Center.X, SongSelectionNeonLayout.KeyFooter.KeyTextY),
                    Color.White, NeonAlign.Center);
                if (captions)
                    canvas.Text(caption, hint.CaptionLeft, NeonPalette.FooterText);
                else
                    canvas.Icon(hint.Icon, hint.IconBounds, Color.White);
            }

            canvas.Text(
                _enter, SongSelectionNeonLayout.KeyFooter.EnterCenter, NeonPalette.SelectText, NeonAlign.Center);
            canvas.Text(_select, SongSelectionNeonLayout.KeyFooter.SelectLeft, NeonPalette.SelectText);
        }
    }
}
