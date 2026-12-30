using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.UI;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.UI
{
    [Trait("Category", "Unit")]
    public class ConfirmPromptTests
    {
        private static ConfirmPrompt OpenPrompt(bool acceptPads)
        {
            var prompt = new ConfirmPrompt("RESET?", "Body", "RESET", acceptPads);
            prompt.Open();
            return prompt;
        }

        [Fact]
        public void Activate_RightAfterOpening_Cancels()
        {
            var prompt = OpenPrompt(acceptPads: true);
            var input = new FakeInputManager();
            input.SetCommandPressed(InputCommandType.Activate, true);

            Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(input, null, false));
            Assert.False(prompt.IsOpen);
        }

        [Fact]
        public void MovingToTheConfirmButton_ThenActivate_Confirms()
        {
            var prompt = OpenPrompt(acceptPads: true);
            var input = new FakeInputManager();
            input.SetCommandPressed(InputCommandType.MoveRight, true);
            Assert.Equal(ConfirmPromptResult.None, prompt.Update(input, null, false));
            Assert.True(prompt.ConfirmFocused);

            input.SetCommandPressed(InputCommandType.MoveRight, false);
            input.SetCommandPressed(InputCommandType.Activate, true);

            Assert.Equal(ConfirmPromptResult.Confirmed, prompt.Update(input, null, false));
        }

        [Fact]
        public void LeftAndRight_PickASide_UpAndDownToggle()
        {
            var prompt = OpenPrompt(acceptPads: true);
            var input = new FakeInputManager();

            void Move(InputCommandType command)
            {
                input.SetCommandPressed(command, true);
                Assert.Equal(ConfirmPromptResult.None, prompt.Update(input, null, false));
                input.SetCommandPressed(command, false);
            }

            Move(InputCommandType.MoveLeft);
            Assert.False(prompt.ConfirmFocused); // CANCEL is on the left: Left never arms the confirm button
            Move(InputCommandType.MoveRight);
            Assert.True(prompt.ConfirmFocused);
            Move(InputCommandType.MoveRight);
            Assert.True(prompt.ConfirmFocused);
            Move(InputCommandType.MoveUp);
            Assert.False(prompt.ConfirmFocused);
            Move(InputCommandType.MoveDown);
            Assert.True(prompt.ConfirmFocused);
            Move(InputCommandType.MoveLeft);
            Assert.False(prompt.ConfirmFocused);
        }

        [Fact]
        public void ATomAndCymbalChord_OnlyMovesFocus_AndALaterCymbalConfirms()
        {
            var prompt = OpenPrompt(acceptPads: true);
            var input = new FakeInputManager();
            foreach (var command in new[] { InputCommandType.MoveDown, InputCommandType.Activate })
            {
                input.SetCommandPressed(command, true);
                input.SetPadCommandPressed(command, true);
            }

            Assert.Equal(ConfirmPromptResult.None, prompt.Update(input, null, false));
            Assert.True(prompt.IsOpen);
            Assert.True(prompt.ConfirmFocused);

            input.SetCommandPressed(InputCommandType.MoveDown, false);
            input.SetPadCommandPressed(InputCommandType.MoveDown, false);

            Assert.Equal(ConfirmPromptResult.Confirmed, prompt.Update(input, null, false));
        }

        [Fact]
        public void WithoutPads_PadCommandsAreIgnored()
        {
            var prompt = OpenPrompt(acceptPads: false);
            var input = new FakeInputManager();
            foreach (var command in new[] { InputCommandType.MoveRight, InputCommandType.Activate, InputCommandType.Back })
            {
                input.SetCommandPressed(command, true);
                input.SetPadCommandPressed(command, true);
            }

            Assert.Equal(ConfirmPromptResult.None, prompt.Update(input, null, false));
            Assert.True(prompt.IsOpen);
            Assert.False(prompt.ConfirmFocused);
        }

        [Fact]
        public void WithPads_ABackPadCancels()
        {
            var prompt = OpenPrompt(acceptPads: true);
            var input = new FakeInputManager();
            input.SetCommandPressed(InputCommandType.Back, true);
            input.SetPadCommandPressed(InputCommandType.Back, true);

            Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(input, null, false));
        }

        [Fact]
        public void Clicks_PickAButton_AndOutsideCancels()
        {
            var prompt = OpenPrompt(acceptPads: false);
            Assert.Equal(ConfirmPromptResult.Confirmed, prompt.Update(null, ConfirmPrompt.ConfirmButton.Center, true));

            prompt.Open();
            Assert.Equal(ConfirmPromptResult.None, prompt.Update(null, ConfirmPrompt.Bounds.Center, true));
            Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(null, new Point(5, 5), true));
        }

        [Fact]
        public void Update_WhenClosed_DoesNothing()
        {
            var prompt = new ConfirmPrompt("QUIT?", "Body", "QUIT", acceptPads: true);
            var input = new FakeInputManager();
            input.SetCommandPressed(InputCommandType.Activate, true);

            Assert.Equal(ConfirmPromptResult.None, prompt.Update(input, ConfirmPrompt.ConfirmButton.Center, true));
        }

        // ---------- The single-button form (the error box) ----------

        private static ConfirmPrompt OpenErrorPrompt()
        {
            var prompt = new ConfirmPrompt(
                "COULD NOT DELETE THE SONG",
                "The list shows what is left.",
                "OK",
                acceptPads: true,
                singleButton: true);
            prompt.Open();
            return prompt;
        }

        [Fact]
        public void SingleButton_EnterCloses()
        {
            var prompt = OpenErrorPrompt();
            Assert.True(prompt.HasSingleButton);
            var input = new FakeInputManager();
            input.SetCommandPressed(InputCommandType.Activate, true);

            Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(input, null, false));
            Assert.False(prompt.IsOpen);
        }

        [Fact]
        public void SingleButton_EscapeCloses()
        {
            var prompt = OpenErrorPrompt();
            var input = new FakeInputManager();
            input.SetCommandPressed(InputCommandType.Back, true);

            Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(input, null, false));
            Assert.False(prompt.IsOpen);
        }

        [Fact]
        public void SingleButton_APadHitCloses()
        {
            // It decides nothing, so every pad closes it — the CY/RD and LC pads that
            // answer a two-button prompt, and the HT/LT pads that only move a menu.
            foreach (var command in new[]
            {
                InputCommandType.Back,
                InputCommandType.Activate,
                InputCommandType.MoveUp,
                InputCommandType.MoveDown,
            })
            {
                var prompt = OpenErrorPrompt();
                var input = new FakeInputManager();
                input.SetCommandPressed(command, true);
                input.SetPadCommandPressed(command, true);

                Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(input, null, false));
                Assert.False(prompt.IsOpen);
            }
        }

        [Fact]
        public void SingleButton_AClickOnTheButtonOrOutsideCloses_AndInsideLeavesItOpen()
        {
            var prompt = OpenErrorPrompt();
            Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(null, ConfirmPrompt.CancelButton.Center, true));
            Assert.False(prompt.IsOpen);

            prompt.Open();
            Assert.Equal(ConfirmPromptResult.Cancelled, prompt.Update(null, new Point(5, 5), true));

            prompt.Open();
            Assert.Equal(ConfirmPromptResult.None, prompt.Update(null, ConfirmPrompt.Bounds.Center, true));
            Assert.True(prompt.IsOpen);
        }

        [Fact]
        public void SingleButton_MovesDoNothing()
        {
            var prompt = OpenErrorPrompt();
            var input = new FakeInputManager();
            input.SetCommandPressed(InputCommandType.MoveRight, true);

            Assert.Equal(ConfirmPromptResult.None, prompt.Update(input, null, false));
            Assert.True(prompt.IsOpen);
            Assert.False(prompt.ConfirmFocused);
        }

        [Fact]
        public void FallbackLines_StayOnTheirRows_WithEitherFont()
        {
            const float bodySpacing = 14f;
            const float serifSpacing = 20f;
            const float firstTop = 100f;
            var pitch = bodySpacing + ConfirmPrompt.LineGap;

            // Rows advance by the prompt's own pitch, so line 2 starts on the same row
            // whichever face line 1 took.
            Assert.Equal(firstTop + pitch, ConfirmPrompt.LineRow(1, firstTop, bodySpacing));

            // A line in the taller serif face is centred in its row: the row centre is
            // unchanged, half the excess hangs above the row top, and the next row is
            // a full pitch down from the row top, not from the line's own extent.
            var rowTop = ConfirmPrompt.LineRow(0, firstTop, bodySpacing);
            var serifTop = ConfirmPrompt.FallbackLineTop(rowTop, bodySpacing, serifSpacing);
            Assert.Equal(rowTop + (pitch - serifSpacing) / 2f, serifTop);
            Assert.Equal(rowTop + pitch / 2f, serifTop + serifSpacing / 2f);
        }
    }
}
