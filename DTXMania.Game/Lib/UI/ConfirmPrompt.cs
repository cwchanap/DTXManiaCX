using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Utilities;

namespace DTXMania.Game.Lib.UI
{
    public enum ConfirmPromptResult { None, Confirmed, Cancelled }

    /// <summary>
    /// A two-button modal in the CX Neon look, centered on the 1280x720 virtual screen, for
    /// actions that are hard to undo (Reset to defaults, quitting). CANCEL has focus when it
    /// opens, so a stray Enter or pad hit dismisses it. Left picks CANCEL, Right the confirm
    /// button and Up/Down toggle; a move ends the frame, so an Activate with it is ignored.
    /// Activate picks the focused button, Back cancels, and a click picks a button (a click
    /// outside the panel cancels). Without <c>acceptPads</c>, pad commands are ignored so only
    /// the keyboard or mouse can answer.
    /// </summary>
    /// <remarks>
    /// The single-button form (<c>singleButton: true</c>) is the error box: one button where
    /// CANCEL sits, with the focus and in the accent colour, no hint line, and every answer
    /// closes it — nothing rides on the choice, so any pad hit closes it too, the tom pads
    /// (HT/LT) that only move a menu elsewhere included. With a fallback body
    /// font, each body line is drawn in the prompt's own face when that face can draw the line
    /// and in the fallback (the CJK serif) otherwise, unless the caller pinned the first line's
    /// face because it measured that composed line; every line is cut to the box with the face
    /// that draws it. Rows keep the prompt font's pitch and a line in the taller fallback face
    /// is centred in its row, so it pushes nothing down.
    /// </remarks>
    public sealed class ConfirmPrompt
    {
        public const int Width = 560;
        public const int Height = 224;
        public const int ButtonWidth = 150;
        public const int ButtonHeight = 34;
        public const int ButtonGap = 12;
        public const int Padding = 24;
        public const string Hint = "Move to switch   Select to pick   Back to cancel";

        // Fonts the CX Neon pages use (Drum Key Mapping loads the same three).
        public const string DisplayFontFamily = "Orbitron";
        public const int TitleFontSize = 18;
        public const int ButtonFontSize = 10;
        public const string BodyFontFamily = "ShareTechMono";
        public const int BodyFontSize = 11;

        // The CJK face a body line falls back to when the prompt's own face cannot
        // draw it; 14 is the serif's smallest size in the game, next to 11 here.
        public const string SerifFontFamily = "NotoSerifJP";
        public const int SerifFontSize = 14;

        /// <summary>Horizontal budget for body text inside the panel.</summary>
        public const int TextWidth = Width - (2 * Padding);

        /// <summary>Gap between body-line rows; rows keep this pitch for every face.</summary>
        public const float LineGap = 4;

        public static readonly Rectangle Bounds = new((1280 - Width) / 2, (720 - Height) / 2, Width, Height);
        public static readonly Rectangle ConfirmButton = new(
            Bounds.Right - Padding - ButtonWidth, Bounds.Bottom - Padding - ButtonHeight, ButtonWidth, ButtonHeight);
        public static readonly Rectangle CancelButton = new(
            ConfirmButton.X - ButtonGap - ButtonWidth, ConfirmButton.Y, ButtonWidth, ButtonHeight);

        private readonly bool _acceptPads;
        private readonly bool _singleButton;
        private readonly IFont? _firstBodyLineFont;

        public ConfirmPrompt(
            string title,
            string message,
            string confirmLabel,
            bool acceptPads,
            bool singleButton = false,
            IFont? firstBodyLineFont = null)
        {
            Title = title;
            Message = message;
            ConfirmLabel = confirmLabel;
            _acceptPads = acceptPads;
            _singleButton = singleButton;
            _firstBodyLineFont = firstBodyLineFont;
        }

        public string Title { get; }
        /// <summary>Body text; '\n' starts a new line.</summary>
        public string Message { get; }
        public string ConfirmLabel { get; }
        public string CancelLabel => "CANCEL";
        public bool IsOpen { get; private set; }
        public bool ConfirmFocused { get; private set; }

        /// <summary>True for the one-button error box: the button sits where CANCEL is.</summary>
        public bool HasSingleButton => _singleButton;

        /// <summary>
        /// Row top of body line <paramref name="lineIndex"/>: rows advance by the prompt's
        /// own pitch, whatever face a line takes.
        /// </summary>
        public static float LineRow(int lineIndex, float firstLineTop, float bodyLineSpacing) =>
            firstLineTop + lineIndex * (bodyLineSpacing + LineGap);

        /// <summary>
        /// Top for a body line drawn in a taller face inside its row of the prompt's own
        /// pitch: centred in the row, so it does not push the rows below it down.
        /// </summary>
        public static float FallbackLineTop(float rowTop, float bodyLineSpacing, float lineFontLineSpacing) =>
            rowTop + ((bodyLineSpacing + LineGap) - lineFontLineSpacing) / 2f;

        public void Open()
        {
            IsOpen = true;
            ConfirmFocused = false;
        }

        public void Close() => IsOpen = false;

        /// <summary>
        /// One frame of input while open. Returns the answer and closes on Confirmed or
        /// Cancelled; None leaves it open. <paramref name="mouse"/> is in virtual space.
        /// In the single-button form every answer closes it with Cancelled: it decides
        /// nothing, so Enter, Escape, any pad hit (the tom pads HT/LT included) and a click
        /// on the button or outside the panel all count, and keyboard moves do nothing.
        /// </summary>
        public ConfirmPromptResult Update(IInputManager? input, Point? mouse, bool leftClick)
        {
            if (!IsOpen)
                return ConfirmPromptResult.None;

            if (_singleButton)
            {
                if (leftClick && mouse is { } click
                    && (CancelButton.Contains(click) || !Bounds.Contains(click)))
                    return Finish(ConfirmPromptResult.Cancelled);
                // It decides nothing, so any hit closes it: Enter, Escape and every pad,
                // HT/LT included — one hit is enough, whatever acceptPads says.
                if (Pressed(input, InputCommandType.Activate)
                    || input?.IsBackActionTriggered() == true
                    || AnyPadHit(input))
                    return Finish(ConfirmPromptResult.Cancelled);
                return ConfirmPromptResult.None;
            }

            if (leftClick && mouse is { } p)
            {
                if (ConfirmButton.Contains(p))
                    return Finish(ConfirmPromptResult.Confirmed);
                if (CancelButton.Contains(p) || !Bounds.Contains(p))
                    return Finish(ConfirmPromptResult.Cancelled);
            }

            if (input?.IsBackActionTriggered() == true
                && (_acceptPads || !input.IsPadCommandPressed(InputCommandType.Back)))
                return Finish(ConfirmPromptResult.Cancelled);

            // A move ends the frame: a tom + cymbal chord (MoveDown + Activate together) must
            // not move to the confirm button and press it at once, so confirming always takes a
            // later, separate Activate.
            // Left/Right point at a side (CANCEL is on the left), so Left never arms the confirm
            // button; Up/Down toggle, which is all the HT/LT pads have.
            bool left = Pressed(input, InputCommandType.MoveLeft);
            bool right = Pressed(input, InputCommandType.MoveRight);
            bool toggle = Pressed(input, InputCommandType.MoveUp) || Pressed(input, InputCommandType.MoveDown);
            if (left || right || toggle)
            {
                ConfirmFocused = left ? false : right || !ConfirmFocused;
                return ConfirmPromptResult.None;
            }

            if (Pressed(input, InputCommandType.Activate))
                return Finish(ConfirmFocused ? ConfirmPromptResult.Confirmed : ConfirmPromptResult.Cancelled);

            return ConfirmPromptResult.None;
        }

        private ConfirmPromptResult Finish(ConfirmPromptResult result)
        {
            IsOpen = false;
            return result;
        }

        private bool Pressed(IInputManager? input, InputCommandType command) =>
            input != null && input.IsCommandPressed(command)
            && (_acceptPads || !input.IsPadCommandPressed(command));

        /// <summary>
        /// True when any drum pad raised a command this frame — the pads map to Activate,
        /// Back and the HT/LT moves, and the error box closes on all of them.
        /// </summary>
        private static bool AnyPadHit(IInputManager? input) =>
            input != null
            && (input.IsPadCommandPressed(InputCommandType.Activate)
                || input.IsPadCommandPressed(InputCommandType.Back)
                || input.IsPadCommandPressed(InputCommandType.MoveUp)
                || input.IsPadCommandPressed(InputCommandType.MoveDown));

        /// <summary>
        /// Dims the screen and paints the panel. Fonts are the caller's (Orbitron for the title
        /// and buttons, Share Tech Mono for the body); a missing font skips its text.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public void Draw(SpriteBatch sb, Texture2D white, SkinPalette palette, IFont? titleFont, IFont? bodyFont, IFont? buttonFont, IFont? bodyFallbackFont = null)
        {
            if (!IsOpen)
                return;

            sb.Draw(white, new Rectangle(0, 0, 1280, 720), Color.Black * 0.6f);

            var panel = Bounds;
            ChamferedBox.Draw(sb, white, Inflate(panel, 3), 11, Color.Transparent, palette.Danger * 0.35f);
            ChamferedBox.Draw(sb, white, panel, 8, new Color(0x0B, 0x12, 0x20) * 0.97f, palette.Danger * 0.85f);
            sb.Draw(white, new Rectangle(panel.X + Padding, panel.Y + 52, panel.Width - (2 * Padding), 1), palette.Danger * 0.4f);

            float y = panel.Y + 18;
            if (titleFont != null)
                titleFont.DrawString(sb, Title, new Vector2(panel.X + Padding, y), palette.TextPrimary);

            y = panel.Y + 66;
            // The body is essential (DTXCX-96 final review): when the prompt's own face
            // was not acquired, the CJK serif draws it rather than skipping it; rows
            // take whichever face is present as their pitch.
            var bodyFace = bodyFont ?? bodyFallbackFont;
            if (bodyFace != null)
            {
                var lines = Message.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    // The prompt's own face when it can draw the line, the CJK serif
                    // otherwise; rows keep the pitch face's pitch either way. The
                    // caller can pin the first line's face when it measured a composed
                    // line before cutting it (the face choice must not change after
                    // unsupported characters fall out of the visible prefix).
                    var rowTop = LineRow(i, y, bodyFace.LineSpacing);
                    var lineFont = i == 0 && _firstBodyLineFont != null
                        ? _firstBodyLineFont
                        : DisplayText.SelectFont(lines[i], bodyFont, bodyFallbackFont);
                    var lineText = TextHelper.TruncateToWidth(lines[i], TextWidth, lineFont) ?? lines[i];
                    var top = ReferenceEquals(lineFont, bodyFace)
                        ? rowTop
                        : FallbackLineTop(rowTop, bodyFace.LineSpacing, lineFont!.LineSpacing);
                    lineFont.DrawString(sb, lineText, new Vector2(panel.X + Padding, top), palette.TextSecondary);
                }
                if (!_singleButton)
                {
                    // Own row above the buttons: it is wider than the space beside them.
                    bodyFace.DrawString(sb, Hint,
                        new Vector2(panel.X + Padding, ConfirmButton.Y - bodyFace.LineSpacing - 12),
                        palette.TextTertiary);
                }
            }

            if (_singleButton)
            {
                // The error box: one button where CANCEL is, with the focus and the accent colour.
                DrawButton(sb, white, palette, buttonFont, CancelButton, ConfirmLabel, focused: true, palette.Accent);
                return;
            }

            DrawButton(sb, white, palette, buttonFont, CancelButton, CancelLabel, !ConfirmFocused, palette.Accent);
            DrawButton(sb, white, palette, buttonFont, ConfirmButton, ConfirmLabel, ConfirmFocused, palette.Danger);
        }

        [ExcludeFromCodeCoverage]
        private static void DrawButton(SpriteBatch sb, Texture2D white, SkinPalette palette, IFont? font,
            Rectangle r, string label, bool focused, Color tone)
        {
            if (focused)
                ChamferedBox.Draw(sb, white, Inflate(r, 3), 8, Color.Transparent, tone * 0.45f);
            ChamferedBox.Draw(sb, white, r, 6,
                focused ? Color.Lerp(new Color(0x10, 0x19, 0x2B), tone, 0.28f) : new Color(0x10, 0x19, 0x2B) * 0.92f,
                tone * (focused ? 1f : 0.5f));
            if (font == null)
                return;
            var size = font.MeasureString(label);
            font.DrawString(sb, label,
                new Vector2(MathF.Round(r.Center.X - (size.X / 2f)), MathF.Round(r.Center.Y - (font.LineSpacing / 2f))),
                focused ? palette.TextPrimary : palette.TextSecondary);
        }

        private static Rectangle Inflate(Rectangle r, int amount)
        {
            r.Inflate(amount, amount);
            return r;
        }
    }
}
