using System.Collections.Generic;
using DTXMania.Game.Lib.Utilities;

namespace DTXMania.Game.Lib.Config
{
    public class ConfigData
    {
        // System settings
        public string SkinPath { get; set; } = AppPaths.GetDefaultSystemSkinRoot();

        public List<string> SongRoots { get; } = new();

        public ConfigData()
        {
            SongRoots.Add(AppPaths.GetDefaultSongsPath());
        }

        // Skin settings
        public bool UseBoxDefSkin { get; set; } = true;
        public string SystemSkinRoot { get; set; } = AppPaths.GetDefaultSystemSkinRoot();

        // Display settings
        public int ScreenWidth { get; set; } = 1280;
        public int ScreenHeight { get; set; } = 720;
        public bool FullScreen { get; set; } = false;
        public bool VSyncWait { get; set; } = true;

        // Input settings
        public Dictionary<string, int> KeyBindings { get; set; } = new();
        public HashSet<int> UnboundDrumLanes { get; set; } = new();
        public HashSet<string> UnboundDrumButtons { get; set; } = new();
        public Dictionary<string, string> SystemKeyBindings { get; set; } = new();
        // Get-only by design: ConfigManager only ever .Clear()s / indexes / .Remove()s
        // this dictionary (verified across the codebase). A public setter would allow
        // `config.MidiVelocityThresholds = null`, NRE-ing the hot read path in
        // GetMidiVelocityThreshold. Other config fields retain setters for compat.
        public Dictionary<int, int> MidiVelocityThresholds { get; } = new();

        // Game settings
        public int ScrollSpeed { get; set; } = ScrollSpeedRange.Default;
        public int PlaySpeedPercent { get; set; } = PlaySpeedRange.Default;
        public int PitchSemitones { get; set; } = PitchRange.Default;
        public bool Metronome { get; set; } = false;

        /// <summary>Loudness of the metronome clicks, in percent.</summary>
        public int MetronomeVolume { get; set; } = MetronomeVolumeRange.Default;
        public bool RandomSelectFromSubBox { get; set; } = false;
        public HashSet<int> AutoPlayLanes { get; } = new();
        public bool NoFail { get; set; } = false;
        public int Risky { get; set; } = RiskyRange.Default;
        public GaugeDamageLevel DamageLevel { get; set; } = GaugeDamageLevel.Normal;
        public bool AutoAddGauge { get; set; } = true;
        public DrumsLaneDisplayMode LaneDisplayMode { get; set; } = DrumsLaneDisplayMode.AllOn;
        public DrumsNoteDisplayStyle NoteDisplayStyle { get; set; } = DrumsNoteDisplayStyle.Lanes;

        /// <summary>Shows the pads' names in the legend of the CX Neon Tab screen.</summary>
        public bool ShowTabPadNames { get; set; } = false;

        /// <summary>Colors the noteheads of the CX Neon Tab screen by pad; off draws them white.</summary>
        public bool ColorTabNotes { get; set; } = true;
        public bool ShowJudgementLine { get; set; } = true;
        public bool EnableLaneFlush { get; set; } = false;
        public bool ShowCombo { get; set; } = true;
        public bool ShowHitTimingFeedback { get; set; } = false;

        /// <summary>
        /// When true, CY and RD pads may hit each other's notes (DTXManiaNX CYGroup "shared"),
        /// so a kit with one right cymbal can play both lanes. Off keeps the lanes separate.
        /// </summary>
        public bool ShareCymbalLanes { get; set; } = false;

        /// <summary>
        /// When true, left bass (LBD) chips use their own cell of the NX chip sheet instead
        /// of the LP chip (DTXManiaNX LBDGraphics type B). Offline renders turn it on.
        /// </summary>
        public bool ColorCodeLeftBass { get; set; } = false;

        /// <summary>
        /// Input Adjust in milliseconds, with DTXManiaNX InputAdjustTimeDrums meaning and range
        /// (-99 to +99): every player hit is judged at its time plus this value, so a negative
        /// value judges hits earlier, for players (or setups) that hit late. <c>0</c> is no
        /// adjustment. Autoplay, note visuals, BGM events and completion use the plain song clock.
        /// </summary>
        public int InputAdjustMs { get; set; } = InputAdjustRange.Default;

        // API settings
        /// <summary>
        /// Enables the Game API server for MCP (Model Context Protocol) communication.
        /// Defaults to false for security. Set to true explicitly to enable external tool access.
        /// </summary>
        public bool EnableGameApi { get; set; } = false;

        /// <summary>
        /// The port number for the Game API server. Default is 8080.
        /// Change this if the default port is already in use.
        /// </summary>
        public int GameApiPort { get; set; } = 8080;

        /// <summary>
        /// API key for authenticating requests to the Game API server.
        /// If set, all API requests must include this key in the X-Api-Key header.
        /// Use an empty string to represent "no key configured"; this property should not be null.
        /// Leave empty to allow unauthenticated access (not recommended for production).
        /// </summary>
        public string GameApiKey { get; set; } = string.Empty;

        // Online library settings
        /// <summary>
        /// Address of the online song library. The word <c>Default</c> stands for the
        /// built-in address, empty turns the feature off. No Config screen entry.
        /// </summary>
        public string LibraryUrl { get; set; } = "Default";
    }
}
