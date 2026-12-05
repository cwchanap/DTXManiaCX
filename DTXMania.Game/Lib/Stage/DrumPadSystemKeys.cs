using DTXMania.Game.Lib.Input;
using LaneType = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.LaneType;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// Default drum-pad system keys (menu navigation), following DTXManiaNX.
    /// A hit on a real pad (MIDI or gamepad, never a keyboard drum key) becomes the same
    /// command as the matching keyboard system key. Gameplay ignores pads, so there a hit stays
    /// a hit. Drum Key Mapping gets the commands too and ignores them while it listens for a
    /// binding or shows its Reset confirmation (<see cref="DrumConfigStage"/>); as in NX, an LC
    /// hit there leaves the screen.
    /// Song select adds its own pad actions in <see cref="SongSelectionStage"/>, where "x2"
    /// means two hits within 500 ms: bass drum x2 opens or closes Quick Settings, hi-hat x2
    /// steps the difficulty, floor tom switches tabs and floor tom x2 opens Search &amp; Filter.
    /// </summary>
    public static class DrumPadSystemKeys
    {
        public static InputCommandType? GetCommand(StageType? stage, int lane)
        {
            if (stage is null or StageType.Performance)
                return null;

            return (LaneType)lane switch
            {
                LaneType.HT => InputCommandType.MoveUp,
                LaneType.LT => InputCommandType.MoveDown,
                LaneType.CY or LaneType.RD => InputCommandType.Activate,
                // Back on Title asks to quit, so a stray crash hit must not keep opening that (NX ignores LC there too).
                LaneType.LC when stage != StageType.Title => InputCommandType.Back,
                _ => null
            };
        }
    }
}
