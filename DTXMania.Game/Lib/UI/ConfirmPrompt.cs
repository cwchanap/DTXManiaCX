using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;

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

        public static readonly Rectangle Bounds = new((1280 - Width) / 2, (720 - Height) / 2, Width, Height);
        public static readonly Rectangle ConfirmButton = new(
            Bounds.Right - Padding - ButtonWidth, Bounds.Bottom - Padding - ButtonHeight, ButtonWidth, ButtonHeight);
        public static readonly Rectangle CancelButton = new(
            ConfirmButton.X - ButtonGap - ButtonWidth, ConfirmButton.Y, ButtonWidth, ButtonHeight);

        private readonly bool _acceptPads;

        public ConfirmPrompt(string title, string message, string confirmLabel, bool acceptPads)
        {
            Title = title;
            Message = message;
            ConfirmLabel = confirmLabel;
            _acceptPads = acceptPads;
        }

        public string Title { get; }
        /// <summary>Body text; '\n' starts a new line.</summary>
        public string Message { get; }
        public string ConfirmLabel { get; }
        public string CancelLabel => "CANCEL";
        public bool IsOpen { get; private set; }
        public bool ConfirmFocused { get; private set; }

        public void Open()
        {
            IsOpen = true;
            ConfirmFocused = false;
        }

        public void Close() => IsOpen = false;

        /// <summary>
        /// One frame of input while open. Returns the answer and closes on Confirmed or
        /// Cancelled; None leaves it open. <paramref name="mouse"/> is in virtual space.
        /// </summary>
        public ConfirmPromptResult Update(IInputManager? input, Point? mouse, bool leftClick)
        {
            if (!IsOpen)
                return ConfirmPromptResult.None;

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
        /// Dims the screen and paints the panel. Fonts are the caller's (Orbitron for the title
        /// and buttons, Share Tech Mono for the body); a missing font skips its text.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public void Draw(SpriteBatch sb, Texture2D white, SkinPalette palette, IFont? titleFont, IFont? bodyFont, IFont? buttonFont)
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
            if (bodyFont != null)
            {
                foreach (var line in Message.Split('\n'))
                {
                    bodyFont.DrawString(sb, line, new Vector2(panel.X + Padding, y), palette.TextSecondary);
                    y += bodyFont.LineSpacing + 4;
                }
                // Own row above the buttons: it is wider than the space beside them.
                bodyFont.DrawString(sb, Hint,
                    new Vector2(panel.X + Padding, ConfirmButton.Y - bodyFont.LineSpacing - 12),
                    palette.TextTertiary);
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
