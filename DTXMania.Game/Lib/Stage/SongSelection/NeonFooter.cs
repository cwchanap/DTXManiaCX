using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game.Lib.Stage.Neon;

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

        /// <summary>False while the key belongs to a system command: the hint hides (DTXCX-96).</summary>
        internal bool HasAuthorKey { get; }
        internal bool HasDeleteKey { get; }

        // Arrow keys that no longer do what the art shows, with the names of the new keys.
        private readonly List<(Rectangle Keycap, NeonLabel? Name)> _reboundArrows = new();

        // The key hints for each captions/All Songs pair, with their text already fitted.
        private readonly Dictionary<(bool, bool), List<(NeonKeyHint Hint, NeonLabel? Key, NeonLabel? Caption)>>
            _hints = new();

        /// <param name="keys">The system key bindings; they only change in Config.</param>
        public NeonFooter(NeonFontSet fonts, IReadOnlyDictionary<Keys, InputCommandType> keys)
        {
            _timesTwo = fonts.Label(NeonFace.Oxanium15, "×2");
            _song = fonts.Label(NeonFace.Medium13, "Song");
            _difficulty = fonts.Label(NeonFace.Medium13, "Difficulty");
            _enter = fonts.Label(
                NeonFace.Bold11, ActivateKey(keys),
                SongSelectionNeonLayout.KeyFooter.EnterWidth);
            _select = fonts.Label(NeonFace.Black19, "SELECT");
            _question = fonts.Label(NeonFace.Bold15, "?");

            foreach (var (command, arrow, keycap) in SongSelectionNeonLayout.KeyFooter.ArrowKeys)
            {
                if (ReboundKey(keys, command, arrow) is { } name)
                    _reboundArrows.Add((keycap, fonts.Label(NeonFace.Bold11, name, keycap.Width - 4)));
            }

            // A system command on E or Delete wins over the Chart author window and the delete.
            HasAuthorKey = !keys.ContainsKey(Keys.E);
            HasDeleteKey = !keys.ContainsKey(Keys.Delete);
            foreach (bool captions in new[] { false, true })
            {
                foreach (bool allSongs in new[] { false, true })
                {
                    var hints = new List<(NeonKeyHint, NeonLabel?, NeonLabel?)>();
                    foreach (var hint in SongSelectionNeonLayout.KeyFooter.Hints(
                        captions, allSongs, HasAuthorKey, HasDeleteKey))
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

        /// <summary>The name of the key that selects.</summary>
        internal static string ActivateKey(IReadOnlyDictionary<Keys, InputCommandType> keys) =>
            ReboundKey(keys, InputCommandType.Activate, Keys.Enter) ?? "ENTER";

        /// <summary>
        /// Null while <paramref name="defaultKey"/> still gives the command, else a short name
        /// of the key that does, or a dash when none does.
        /// </summary>
        internal static string? ReboundKey(
            IReadOnlyDictionary<Keys, InputCommandType> keys, InputCommandType command, Keys defaultKey)
        {
            if (keys.TryGetValue(defaultKey, out var bound) && bound == command)
                return null;

            var others = keys.Where(pair => pair.Value == command).Select(pair => pair.Key).ToList();
            return others.Count == 0 ? "-" : KeyName(others[0]);
        }

        private static string KeyName(Keys key) => key switch
        {
            Keys.Up => "↑",
            Keys.Down => "↓",
            Keys.Left => "←",
            Keys.Right => "→",
            Keys.Escape => "ESC",
            Keys.PageUp => "PGUP",
            Keys.PageDown => "PGDN",
            Keys.Insert => "INS",
            Keys.Delete => "DEL",
            Keys.CapsLock => "CAPS",
            Keys.LeftShift => "LSHIFT",
            Keys.RightShift => "RSHIFT",
            Keys.LeftControl => "LCTRL",
            Keys.RightControl => "RCTRL",
            Keys.LeftAlt => "LALT",
            Keys.RightAlt => "RALT",
            >= Keys.D0 and <= Keys.D9 => $"{key - Keys.D0}",
            >= Keys.NumPad0 and <= Keys.NumPad9 => $"NUM{key - Keys.NumPad0}",
            Keys.Add => "NUM+",
            Keys.Subtract => "NUM-",
            Keys.Multiply => "NUM*",
            Keys.Divide => "NUM/",
            Keys.Decimal => "NUM.",
            Keys.OemQuestion => "/",
            Keys.OemPeriod => ".",
            Keys.OemComma => ",",
            Keys.OemSemicolon => ";",
            Keys.OemQuotes => "'",
            Keys.OemOpenBrackets => "[",
            Keys.OemCloseBrackets => "]",
            Keys.OemPipe or Keys.OemBackslash => "\\",
            Keys.OemMinus => "-",
            Keys.OemPlus => "=",
            Keys.OemTilde => "`",
            _ => key.ToString().ToUpperInvariant()
        };

        public void Draw(
            NeonCanvas canvas, bool keyboardHints, bool captions, bool allSongs, bool confirmDimmed = false)
        {
            if (keyboardHints)
                DrawKeys(canvas, captions, allSongs, confirmDimmed);
            else
                DrawPads(canvas, confirmDimmed);

            var ring = SongSelectionNeonLayout.Help.Ring(
                keyboardHints, captions, allSongs, HasAuthorKey, HasDeleteKey);
            // In the keyboard view "?" toggles the captions, and stays lit while they show.
            bool lit = keyboardHints && captions;
            canvas.Image(
                lit ? TexturePath.NeonHelpOn : TexturePath.NeonHelp,
                SongSelectionNeonLayout.Help.ArtBounds(ring));
            canvas.Text(
                _question, ring.Center.ToVector2(), lit ? NeonPalette.HelpOnText : NeonPalette.HelpText,
                NeonAlign.Center);
        }

        private void DrawPads(NeonCanvas canvas, bool confirmDimmed)
        {
            float confirmAlpha = confirmDimmed ? SongSelectionNeonLayout.ConfirmDim : 1f;
            canvas.Image(TexturePath.NeonFooterPads, SongSelectionNeonLayout.PadFooter.ArtPosition);
            canvas.Image(
                TexturePath.NeonConfirmPads,
                new Rectangle(
                    SongSelectionNeonLayout.PadFooter.ConfirmArtPosition,
                    SongSelectionNeonLayout.PadFooter.ConfirmBounds.Size),
                confirmAlpha);
            foreach (var (lane, bounds) in SongSelectionNeonLayout.PadFooter.Pads)
            {
                bool onConfirm = SongSelectionNeonLayout.PadFooter.ConfirmLanes.Contains(lane);
                canvas.Pad(lane, bounds, onConfirm ? confirmAlpha : 1f);
            }
            foreach (var (icon, bounds) in SongSelectionNeonLayout.PadFooter.Icons)
            {
                float alpha = icon == NeonIcon.Confirm ? confirmAlpha : 1f;
                canvas.Icon(icon, bounds, Color.White * alpha);
            }
            foreach (var center in SongSelectionNeonLayout.PadFooter.TimesTwoCenters)
                canvas.SlantedText(_timesTwo, center, NeonPalette.TimesTwo, NeonAlign.Center);
        }

        private void DrawKeys(NeonCanvas canvas, bool captions, bool allSongs, bool confirmDimmed)
        {
            float confirmAlpha = confirmDimmed ? SongSelectionNeonLayout.ConfirmDim : 1f;
            canvas.Image(TexturePath.NeonFooterKeys, SongSelectionNeonLayout.KeyFooter.ArtPosition);
            canvas.Image(
                TexturePath.NeonConfirmKeys,
                new Rectangle(
                    SongSelectionNeonLayout.KeyFooter.ConfirmArtPosition,
                    SongSelectionNeonLayout.KeyFooter.ConfirmBounds.Size),
                confirmAlpha);
            canvas.Text(_song, SongSelectionNeonLayout.KeyFooter.SongLeft, NeonPalette.FooterText);
            canvas.Text(_difficulty, SongSelectionNeonLayout.KeyFooter.DifficultyLeft, NeonPalette.FooterText);

            foreach (var (keycap, name) in _reboundArrows)
                DrawKeycap(canvas, keycap, name);

            foreach (var (hint, key, caption) in _hints[(captions, allSongs)])
            {
                DrawKeycap(canvas, hint.Keycap, key);
                if (captions)
                    canvas.Text(caption, hint.CaptionLeft, NeonPalette.FooterText);
                else
                    canvas.Icon(hint.Icon, hint.IconBounds, Color.White);
            }

            canvas.Text(
                _enter, SongSelectionNeonLayout.KeyFooter.EnterCenter, NeonPalette.SelectText * confirmAlpha,
                NeonAlign.Center);
            canvas.Text(
                _select, SongSelectionNeonLayout.KeyFooter.SelectLeft, NeonPalette.SelectText * confirmAlpha);
        }

        private static void DrawKeycap(NeonCanvas canvas, Rectangle keycap, NeonLabel? name)
        {
            canvas.Sliced(TexturePath.NeonKeycap, keycap, 8, 8);
            canvas.Text(
                name, new Vector2(keycap.Center.X, SongSelectionNeonLayout.KeyFooter.KeyTextY),
                Color.White, NeonAlign.Center);
        }
    }
}
