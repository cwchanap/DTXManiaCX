using System;
using System.Linq;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game.Lib.Input;
using Xunit;

namespace DTXMania.Test.Input
{
    /// <summary>
    /// Tests for KeyBindings class
    /// </summary>
    public class KeyBindingsTests
    {
        #region Constructor Tests

        [Fact]
        public void Constructor_ShouldLoadDefaultBindings()
        {
            var bindings = new KeyBindings();
            Assert.True(bindings.ButtonToLane.Count > 0);
        }

        [Fact]
        public void Constructor_DefaultBindings_ShouldHave10Lanes()
        {
            var bindings = new KeyBindings();
            var lanes = bindings.ButtonToLane.Values.Distinct().OrderBy(x => x).ToList();
            Assert.Equal(10, lanes.Count);
        }

        #endregion

        #region GetLane Tests


        [Fact]
        public void ConcurrentLookupAndReload_ShouldNotThrow()
        {
            var bindings = new KeyBindings();

            var exception = Record.Exception(() =>
                System.Threading.Tasks.Parallel.For(0, 2_000, i =>
                {
                    if ((i & 1) == 0)
                        bindings.LoadDefaultBindings();
                    else
                        Assert.True(bindings.GetLane("Key.A") >= -1);
                }));

            Assert.Null(exception);
        }

        [Fact]
        public void GetLane_ExistingBinding_ShouldReturnLaneIndex()
        {
            var bindings = new KeyBindings();
            var lane = bindings.GetLane("Key.A");
            Assert.InRange(lane, 0, 9);
        }

        [Fact]
        public void GetLane_NonExistentBinding_ShouldReturnNegativeOne()
        {
            var bindings = new KeyBindings();
            var lane = bindings.GetLane("Key.NonExistent");
            Assert.Equal(-1, lane);
        }

        #endregion

        #region GetButtonsForLane Tests

        [Theory]
        [InlineData(0)]
        [InlineData(5)]
        [InlineData(9)]
        public void GetButtonsForLane_ValidLane_ShouldReturnButtons(int lane)
        {
            var bindings = new KeyBindings();
            var buttons = bindings.GetButtonsForLane(lane).ToList();
            Assert.True(buttons.Count > 0);
        }

        [Fact]
        public void GetButtonsForLane_UnboundLane_ShouldReturnEmpty()
        {
            var bindings = new KeyBindings();
            bindings.ClearAllBindings();
            var buttons = bindings.GetButtonsForLane(5).ToList();
            Assert.Empty(buttons);
        }

        #endregion

        #region BindButton Tests

        [Fact]
        public void BindButton_ValidBinding_ShouldAddMapping()
        {
            var bindings = new KeyBindings();
            bindings.BindButton("Key.Q", 3);
            Assert.Equal(3, bindings.GetLane("Key.Q"));
        }

        [Fact]
        public void BindButton_RaisesBindingsChangedEvent()
        {
            var bindings = new KeyBindings();
            bool eventRaised = false;
            bindings.BindingsChanged += (s, e) => eventRaised = true;

            bindings.BindButton("Key.Q", 0);

            Assert.True(eventRaised);
        }

        [Fact]
        public void BindButton_NegativeLane_ShouldThrow()
        {
            var bindings = new KeyBindings();
            Assert.Throws<ArgumentOutOfRangeException>(() => bindings.BindButton("Key.Q", -1));
        }

        [Fact]
        public void BindButton_LaneTooLarge_ShouldThrow()
        {
            var bindings = new KeyBindings();
            Assert.Throws<ArgumentOutOfRangeException>(() => bindings.BindButton("Key.Q", 10));
        }

        #endregion

        #region UnbindButton Tests

        [Fact]
        public void UnbindButton_ExistingBinding_ShouldRemoveMapping()
        {
            var bindings = new KeyBindings();
            bindings.BindButton("Key.Q", 3);
            bindings.UnbindButton("Key.Q");
            Assert.Equal(-1, bindings.GetLane("Key.Q"));
        }

        [Fact]
        public void UnbindButton_ExistingBinding_RaisesBindingsChangedEvent()
        {
            var bindings = new KeyBindings();
            bindings.BindButton("Key.Q", 3);

            bool eventRaised = false;
            bindings.BindingsChanged += (s, e) => eventRaised = true;
            bindings.UnbindButton("Key.Q");

            Assert.True(eventRaised);
        }

        [Fact]
        public void UnbindButton_NonExistentBinding_ShouldNotRaiseEvent()
        {
            var bindings = new KeyBindings();
            bool eventRaised = false;
            bindings.BindingsChanged += (s, e) => eventRaised = true;

            bindings.UnbindButton("Key.NonExistent");

            Assert.False(eventRaised);
        }

        #endregion

        #region UnbindLane Tests

        [Fact]
        public void UnbindLane_BoundLane_ShouldRemoveAllButtons()
        {
            var bindings = new KeyBindings();
            bindings.BindButton("Key.Q", 5);
            bindings.BindButton("Key.W", 5);

            bindings.UnbindLane(5);

            Assert.Empty(bindings.GetButtonsForLane(5));
        }

        [Fact]
        public void UnbindLane_BoundLane_RaisesBindingsChangedEvent()
        {
            var bindings = new KeyBindings();
            bindings.BindButton("Key.Q", 5);

            bool eventRaised = false;
            bindings.BindingsChanged += (s, e) => eventRaised = true;
            bindings.UnbindLane(5);

            Assert.True(eventRaised);
        }

        [Fact]
        public void UnbindLane_UnboundLane_ShouldNotRaiseEvent()
        {
            var bindings = new KeyBindings();
            bindings.ClearAllBindings();

            bool eventRaised = false;
            bindings.BindingsChanged += (s, e) => eventRaised = true;
            bindings.UnbindLane(5);

            Assert.False(eventRaised);
        }

        [Fact]
        public void UnbindKeyboardButtonsForLane_MixedDeviceLane_ShouldRemoveOnlyKeyboardButtons()
        {
            var bindings = new KeyBindings();
            bindings.BindButton("MIDI.36", 6);
            bindings.BindButton("Pad.A", 6);
            bindings.BindButton("Key.Space", 6);

            bindings.UnbindKeyboardButtonsForLane(6);

            var buttons = bindings.GetButtonsForLane(6).ToList();
            Assert.DoesNotContain("Key.Space", buttons);
            Assert.Contains("MIDI.36", buttons);
            Assert.Contains("Pad.A", buttons);
        }

        [Fact]
        public void UnbindKeyboardButtonsForLane_LaneWithoutKeyboardBinding_ShouldNotRaiseEvent()
        {
            var bindings = new KeyBindings();
            bindings.ClearAllBindings();
            bindings.BindButton("MIDI.36", 6);

            bool eventRaised = false;
            bindings.BindingsChanged += (s, e) => eventRaised = true;

            bindings.UnbindKeyboardButtonsForLane(6);

            Assert.False(eventRaised);
            Assert.Equal(6, bindings.GetLane("MIDI.36"));
        }

        #endregion

        #region ClearAllBindings Tests

        [Fact]
        public void ClearAllBindings_ShouldRemoveAllMappings()
        {
            var bindings = new KeyBindings();
            bindings.ClearAllBindings();
            Assert.Empty(bindings.ButtonToLane);
        }

        [Fact]
        public void ClearAllBindings_RaisesBindingsChangedEvent()
        {
            var bindings = new KeyBindings();
            bool eventRaised = false;
            bindings.BindingsChanged += (s, e) => eventRaised = true;

            bindings.ClearAllBindings();

            Assert.True(eventRaised);
        }

        #endregion

        #region GetLaneDescription Tests

        [Fact]
        public void GetLaneDescription_BoundLane_ShouldReturnButtonNames()
        {
            var bindings = new KeyBindings();
            var description = bindings.GetLaneDescription(0);
            Assert.False(string.IsNullOrEmpty(description));
            Assert.NotEqual("Unbound", description);
        }

        [Fact]
        public void GetLaneDescription_UnboundLane_ShouldReturnUnbound()
        {
            var bindings = new KeyBindings();
            bindings.ClearAllBindings();
            var description = bindings.GetLaneDescription(5);
            Assert.Equal("Unbound", description);
        }

        #endregion

        #region FormatButtonId Tests

        [Fact]
        public void FormatButtonId_KeyA_ShouldReturnA()
        {
            Assert.Equal("A", KeyBindings.FormatButtonId("Key.A"));
        }

        [Fact]
        public void FormatButtonId_Space_ShouldReturnSpace()
        {
            Assert.Equal("Space", KeyBindings.FormatButtonId("Key.Space"));
        }

        [Fact]
        public void FormatButtonId_OemSemicolon_ShouldReturnSemicolon()
        {
            Assert.Equal(";", KeyBindings.FormatButtonId("Key.OemSemicolon"));
        }

        [Fact]
        public void FormatButtonId_MidiNote_ShouldReturnMIDIFormat()
        {
            Assert.Equal("MIDI 36", KeyBindings.FormatButtonId("MIDI.36"));
        }

        [Fact]
        public void FormatButtonId_PadButton_ShouldReturnPadFormat()
        {
            Assert.Equal("Pad A", KeyBindings.FormatButtonId("Pad.A"));
        }

        [Fact]
        public void FormatButtonId_Unknown_ShouldReturnAsIs()
        {
            Assert.Equal("Unknown.Button", KeyBindings.FormatButtonId("Unknown.Button"));
        }

        #endregion

        #region CreateButtonId Tests

        [Fact]
        public void CreateKeyButtonId_ShouldReturnKeyPrefix()
        {
            var id = KeyBindings.CreateKeyButtonId(Keys.A);
            Assert.Equal("Key.A", id);
        }

        [Fact]
        public void CreateMidiButtonId_ShouldReturnMidiPrefix()
        {
            var id = KeyBindings.CreateMidiButtonId(36);
            Assert.Equal("MIDI.36", id);
        }

        [Theory]
        [InlineData("MIDI.0", 0)]
        [InlineData("MIDI.36", 36)]
        [InlineData("MIDI.127", 127)]
        public void TryParseMidiButtonId_ValidId_ShouldReturnNoteNumber(string buttonId, int expected)
        {
            Assert.True(KeyBindings.TryParseMidiButtonId(buttonId, out var noteNumber));
            Assert.Equal(expected, noteNumber);
        }

        [Theory]
        [InlineData("")]
        [InlineData("MIDI.")]
        [InlineData("MIDI.+36")]
        [InlineData("MIDI. 36")]
        [InlineData("MIDI.36 ")]
        [InlineData("MIDI.bad")]
        [InlineData("MIDI.-1")]
        [InlineData("MIDI.128")]
        [InlineData("Key.A")]
        [InlineData("Pad.A")]
        // Zero-padded forms must be rejected so only canonical CreateMidiButtonId output round-trips.
        // "MIDI.00" would otherwise collide with the canonical "MIDI.0", and "MIDI.036" with "MIDI.36".
        [InlineData("MIDI.00")]
        [InlineData("MIDI.01")]
        [InlineData("MIDI.036")]
        [InlineData("MIDI.0127")]
        public void TryParseMidiButtonId_InvalidId_ShouldReturnFalse(string buttonId)
        {
            Assert.False(KeyBindings.TryParseMidiButtonId(buttonId, out var noteNumber));
            Assert.Equal(0, noteNumber);
        }

        [Fact]
        public void TryParseMidiButtonId_ShouldRoundTripCreateMidiButtonIdForFullRange()
        {
            // Every canonical ID produced by CreateMidiButtonId(0..127) must parse back to the same
            // note number — this is the round-trip invariant the zero-padding rejection protects.
            for (var note = 0; note <= 127; note++)
            {
                var id = KeyBindings.CreateMidiButtonId(note);
                Assert.True(KeyBindings.TryParseMidiButtonId(id, out var parsed), $"Failed to round-trip {id}");
                Assert.Equal(note, parsed);
            }
        }

        [Fact]
        public void CreatePadButtonId_ShouldReturnPadPrefix()
        {
            var id = KeyBindings.CreatePadButtonId("Button1");
            Assert.Equal("Pad.Button1", id);
        }

        #endregion

        #region GetLaneName Tests

        [Theory]
        [InlineData(0, "Left Cymbal")]
        [InlineData(1, "Hi-Hat")]
        [InlineData(2, "Left Pedal")]
        [InlineData(3, "Snare")]
        [InlineData(4, "High Tom")]
        [InlineData(5, "Bass Drum")]
        [InlineData(6, "Low Tom")]
        [InlineData(7, "Floor Tom")]
        [InlineData(8, "Cymbal")]
        [InlineData(9, "Ride")]
        public void GetLaneName_KnownLane_ShouldReturnCorrectName(int lane, string expectedName)
        {
            Assert.Equal(expectedName, KeyBindings.GetLaneName(lane));
        }

        [Fact]
        public void GetLaneName_UnknownLane_ShouldReturnLanePrefix()
        {
            var name = KeyBindings.GetLaneName(99);
            Assert.StartsWith("Lane", name);
        }

        #endregion

        #region LoadDefaultBindings Tests

        [Theory]
        [InlineData("Key.A", 0)]            // Left Cymbal
        [InlineData("Key.J", 1)]            // Hi-Hat
        [InlineData("Key.G", 2)]            // Left Pedal
        [InlineData("Key.S", 3)]            // Snare
        [InlineData("Key.K", 4)]            // High Tom
        [InlineData("Key.Space", 5)]        // Bass Drum
        [InlineData("Key.L", 6)]            // Low Tom
        [InlineData("Key.F", 7)]            // Floor Tom
        [InlineData("Key.D", 8)]            // Cymbal
        [InlineData("Key.OemSemicolon", 9)] // Ride
        public void LoadDefaultBindings_ShouldMapDefaultKeysToCanonicalLanes(string buttonId, int expectedLane)
        {
            var bindings = new KeyBindings();
            Assert.Equal(expectedLane, bindings.GetLane(buttonId));
        }

        [Fact]
        public void LoadDefaultBindings_ShouldResetToDefaults()
        {
            var bindings = new KeyBindings();
            bindings.ClearAllBindings();
            Assert.Empty(bindings.ButtonToLane);

            bindings.LoadDefaultBindings();
            Assert.True(bindings.ButtonToLane.Count > 0);
        }

        [Fact]
        public void LoadDefaultBindings_AfterMutation_ShouldRestoreDefaultLaneAssignments()
        {
            var bindings = new KeyBindings();
            // Mutate: rebind and clear a few lanes
            bindings.BindButton("Key.S", 9);     // move snare key to a different lane
            bindings.UnbindButton("Key.Space");   // remove bass drum key

            // Precondition: mutations are in effect
            Assert.NotEqual(3, bindings.GetLane("Key.S"));
            Assert.Equal(-1, bindings.GetLane("Key.Space"));

            bindings.LoadDefaultBindings();

            // Lane 3 (Snare) should map to "Key.S"
            Assert.Equal(3, bindings.GetLane("Key.S"));
            // Lane 5 (Bass Drum) should map to "Key.Space"
            Assert.Equal(5, bindings.GetLane("Key.Space"));
        }

        #endregion
    }
}
