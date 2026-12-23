using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Moq;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace DTXMania.Test.GameApi
{
    [Trait("Category", "Unit")]
    public class GameApiImplementationInputRoutingTests
    {
        private static (GameApiImplementation Api, FakeInputManager InputManager) CreateSut()
        {
            var inputManager = new FakeInputManager();
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.InputManager).Returns(inputManager);

            return (new GameApiImplementation(gameContext.Object), inputManager);
        }

        private static ButtonState AssertSingleInjectedButton(FakeInputManager inputManager)
        {
            var call = Assert.Single(inputManager.InjectedButtonCalls);
            return new ButtonState(call.ButtonId, call.IsPressed, call.Velocity);
        }

        [Theory]
        [InlineData("\"Down\"", InputType.KeyPress, "Key.Down", true)]
        [InlineData("\"Key.Escape\"", InputType.KeyRelease, "Key.Escape", false)]
        [InlineData("40", InputType.KeyPress, "Key.Down", true)]
        public async Task SendInputAsync_WithParsableKeyPayload_InjectsExpectedButton(
            string json,
            InputType inputType,
            string expectedButtonId,
            bool expectedPressed)
        {
            var (api, inputManager) = CreateSut();
            using var document = JsonDocument.Parse(json);

            var result = await api.SendInputAsync(new GameInput
            {
                Type = inputType,
                Data = document.RootElement.Clone()
            });

            Assert.True(result);
            var buttonState = AssertSingleInjectedButton(inputManager);
            Assert.Equal(expectedButtonId, buttonState.Id);
            Assert.Equal(expectedPressed, buttonState.IsPressed);
        }

        [Theory]
        [InlineData("{\"key\":\"Down\"}", InputType.KeyPress, "Key.Down", true)]
        [InlineData("{\"key\":\"Key.Escape\"}", InputType.KeyRelease, "Key.Escape", false)]
        public async Task SendInputAsync_WithObjectKeyPayload_InjectsExpectedButton(
            string json,
            InputType inputType,
            string expectedButtonId,
            bool expectedPressed)
        {
            var (api, inputManager) = CreateSut();
            using var document = JsonDocument.Parse(json);

            var result = await api.SendInputAsync(new GameInput
            {
                Type = inputType,
                Data = document.RootElement.Clone()
            });

            Assert.True(result);
            var buttonState = AssertSingleInjectedButton(inputManager);
            Assert.Equal(expectedButtonId, buttonState.Id);
            Assert.Equal(expectedPressed, buttonState.IsPressed);
        }

        [Fact]
        public async Task WithMidiNoteOnPayload_ShouldRouteThroughSimulatedMidiSource()
        {
            var configManager = new ConfigManager();
            configManager.SetMidiVelocityThreshold(36, 20);
            configManager.Config.KeyBindings["MIDI.36"] = 5;
            var midiBackend = new SimulatedMidiDeviceBackend();
            using var inputManager = new InputManager(configManager, midiBackend);
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.InputManager).Returns(inputManager);
            var api = new GameApiImplementation(gameContext.Object);
            LaneHitEventArgs? capturedLaneHit = null;
            inputManager.OnLaneHit += (_, args) => capturedLaneHit = args;

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MidiNoteOn,
                Data = JsonSerializer.SerializeToElement(new { noteNumber = 36, velocity = 100 })
            });

            Assert.True(result);
            inputManager.Update();

            var pressed = inputManager.ConsumePressedButtons();
            var button = Assert.Single(pressed, state => state.Id == "MIDI.36");
            Assert.True(button.IsPressed);
            Assert.Equal(100f / 127f, button.Velocity, precision: 4);
            Assert.NotNull(capturedLaneHit);
            Assert.Equal(5, capturedLaneHit!.Lane);
            Assert.Equal("MIDI.36", capturedLaneHit.Button.Id);
        }

        [Fact]
        public async Task SendInputAsync_WithMidiNoteOnPayload_NonInjectorBackend_ReturnsFalseAndDoesNotLogSuccess()
        {
            // Documents production behavior: the DryWetMidi backend does not implement
            // IMidiNoteInjector, so MIDI injection via the API is a no-op that returns false.
            // A warning is logged (verified here by capturing the ILogger).
            var configManager = new ConfigManager();
            var midiBackend = new Mock<IMidiDeviceBackend>();
            midiBackend.Setup(b => b.GetInputDevices())
                .Returns(System.Array.Empty<IMidiInputDevice>());
            using var inputManager = new InputManager(configManager, midiBackend.Object);

            // Direct manager-level assertion: no injector configured.
            Assert.False(inputManager.InjectMidiNote(36, 100, true));

            var logger = new Mock<Microsoft.Extensions.Logging.ILogger<GameApiImplementation>>();
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.InputManager).Returns(inputManager);
            var api = new GameApiImplementation(gameContext.Object, logger.Object);

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MidiNoteOn,
                Data = JsonSerializer.SerializeToElement(new { noteNumber = 36, velocity = 100 })
            });

            Assert.False(result);
            logger.Verify(
                l => l.Log(
                    Microsoft.Extensions.Logging.LogLevel.Warning,
                    It.IsAny<Microsoft.Extensions.Logging.EventId>(),
                    It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("MIDI note injection rejected")),
                    It.IsAny<System.Exception?>(),
                    It.IsAny<Func<It.IsAnyType, System.Exception?, string>>()),
                Times.Once);
        }

        [Theory]
        [InlineData("\"\"")]
        [InlineData("\"   \"")]
        [InlineData("null")]
        public async Task SendInputAsync_WithNullOrWhitespaceStringPayload_ReturnsFalse(string json)
        {
            var (api, inputManager) = CreateSut();
            using var document = JsonDocument.Parse(json);

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.KeyPress,
                Data = document.RootElement.Clone()
            });

            Assert.False(result);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"holdDurationMs\":50}")]
        public async Task SendInputAsync_WithObjectPayloadMissingKeyProperty_ReturnsFalse(string json)
        {
            var (api, inputManager) = CreateSut();
            using var document = JsonDocument.Parse(json);

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.KeyPress,
                Data = document.RootElement.Clone()
            });

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WithMissingPayload_ReturnsFalse()
        {
            var (api, inputManager) = CreateSut();

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.KeyPress
            });

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WithUnsupportedMouseMoveInputType_ReturnsFalse()
        {
            var (api, inputManager) = CreateSut();

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MouseMove,
                Data = JsonSerializer.SerializeToElement(new { x = 100, y = 200 })
            });

            Assert.False(result);
            Assert.Empty(inputManager.InjectedMouseClickCalls);
        }

        [Fact]
        public async Task SendInputAsync_WithMouseClickPayload_InjectsMouseClick()
        {
            var (api, inputManager) = CreateSut();

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MouseClick,
                Data = JsonSerializer.SerializeToElement(new { x = 100, y = 200, button = "left" })
            });

            Assert.True(result);
            var click = Assert.Single(inputManager.InjectedMouseClickCalls);
            Assert.Equal((100, 200), (click.X, click.Y));
        }

        [Theory]
        [InlineData("{\"y\":200}")]                                  // missing x
        [InlineData("{\"x\":1280,\"y\":200}")]                        // out of range
        [InlineData("{\"x\":\"100\",\"y\":200}")]                     // string coordinate
        [InlineData("{\"x\":100.5,\"y\":200}")]                       // fractional coordinate
        [InlineData("{\"x\":100,\"y\":200,\"button\":\"right\"}")]    // wrong button
        public async Task SendInputAsync_WithInvalidMouseClickPayload_ReturnsFalseAndInjectsNothing(string json)
        {
            var (api, inputManager) = CreateSut();
            using var document = JsonDocument.Parse(json);

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MouseClick,
                Data = document.RootElement.Clone()
            });

            Assert.False(result);
            Assert.Empty(inputManager.InjectedMouseClickCalls);
        }

        [Fact]
        public async Task WithMidiNoteOffPayload_ShouldRouteThroughSimulatedMidiSource()
        {
            var configManager = new ConfigManager();
            configManager.Config.KeyBindings["MIDI.36"] = 5;
            var midiBackend = new SimulatedMidiDeviceBackend();
            using var inputManager = new InputManager(configManager, midiBackend);
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.InputManager).Returns(inputManager);
            var api = new GameApiImplementation(gameContext.Object);

            // First press the note so a subsequent release has state to clear.
            var pressResult = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MidiNoteOn,
                Data = JsonSerializer.SerializeToElement(new { noteNumber = 36, velocity = 100 })
            });
            Assert.True(pressResult);
            inputManager.Update();

            // Now send the note-off — should also return true (simulated backend accepts it).
            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MidiNoteOff,
                Data = JsonSerializer.SerializeToElement(new { noteNumber = 36, velocity = 0 })
            });

            Assert.True(result);
        }

        [Theory]
        [InlineData("{\"noteNumber\":128,\"velocity\":100}", "noteNumber out of range")]
        [InlineData("{\"noteNumber\":-1,\"velocity\":100}", "noteNumber negative")]
        [InlineData("{\"noteNumber\":36,\"velocity\":128}", "velocity out of range")]
        [InlineData("{\"noteNumber\":36,\"velocity\":-1}", "velocity negative")]
        [InlineData("{\"velocity\":100}", "missing noteNumber")]
        [InlineData("{\"noteNumber\":36}", "missing velocity")]
        [InlineData("{}", "empty object")]
        public async Task SendInputAsync_WithInvalidMidiData_ReturnsFalse(string json, string scenario)
        {
            var (api, _) = CreateSut();

            var data = JsonDocument.Parse(json).RootElement.Clone();

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MidiNoteOn,
                Data = data
            });

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WithMidiNoteDataNotObject_ReturnsFalse()
        {
            var (api, _) = CreateSut();

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MidiNoteOn,
                Data = JsonSerializer.SerializeToElement("not-an-object")
            });

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WithMidiNoteMissingData_ReturnsFalse()
        {
            var (api, _) = CreateSut();

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.MidiNoteOn
            });

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WithNullInput_ReturnsFalse()
        {
            var (api, _) = CreateSut();

            var result = await api.SendInputAsync(null!);

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WithUnknownInputType_ReturnsFalse()
        {
            var (api, _) = CreateSut();

            var result = await api.SendInputAsync(new GameInput
            {
                Type = (InputType)999,
                Data = JsonSerializer.SerializeToElement(new { })
            });

            Assert.False(result);
        }

        [Fact]
        public async Task SendInputAsync_WhenInputManagerIsNull_ReturnsFalse()
        {
            // Simulate a game context where InputManager is null.
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(g => g.InputManager).Returns((InputManager?)null);
            var api = new GameApiImplementation(gameContext.Object);

            var result = await api.SendInputAsync(new GameInput
            {
                Type = InputType.KeyPress,
                Data = JsonSerializer.SerializeToElement("Down")
            });

            Assert.False(result);
        }
    }
}
