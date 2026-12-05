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
    }
}
