namespace DTXMania.Game.Lib.Config
{
    /// <summary>
    /// Centralized game-wide constants for DTXManiaCX
    /// </summary>
    public static class GameConstants
    {
        /// <summary>
        /// Display constants. All stage layouts are authored in a fixed virtual resolution;
        /// the game renders every stage into a render target of this size and then
        /// letterbox-scales that target once to fill the physical window (see BaseGame.Draw).
        /// </summary>
        public static class Display
        {
            /// <summary>
            /// Virtual render width every stage is authored against (matches DTXManiaNX 1280x720).
            /// </summary>
            public const int VirtualWidth = 1280;

            /// <summary>
            /// Virtual render height every stage is authored against (matches DTXManiaNX 1280x720).
            /// </summary>
            public const int VirtualHeight = 720;
        }

        /// <summary>
        /// Stage transition timing constants
        /// </summary>
        public static class StageTransition
        {
            /// <summary>
            /// Global debounce delay in seconds to prevent rapid stage transitions
            /// </summary>
            public const double DebounceDelaySeconds = 0.5;
        }

        /// <summary>
        /// JSON-RPC server configuration constants
        /// </summary>
        public static class JsonRpc
        {
            /// <summary>
            /// Maximum request body size in bytes (8 KB)
            /// </summary>
            public const long MaxRequestBodyBytes = 8 * 1024;

            /// <summary>
            /// Default server port
            /// </summary>
            public const int DefaultPort = 8080;

            /// <summary>
            /// Server shutdown timeout in milliseconds
            /// </summary>
            public const int ShutdownTimeoutMs = 5000;

            /// <summary>
            /// Environment variable carrying the per-launch automation token. When set the game
            /// is driven by the E2E harness/MCP out-of-process tooling: the JSON-RPC health
            /// endpoint reports it back and the Windows auto-update composition disables itself.
            /// </summary>
            public const string LaunchTokenEnvironmentVariable = "DTXMANIA_LAUNCH_TOKEN";
        }

        /// <summary>
        /// Offline render capture constants (HPA-1019). The feature is launch-only:
        /// <see cref="RenderDirectoryEnvironmentVariable"/> unset keeps the existing
        /// live clock, graphics pacing and API behavior.
        /// </summary>
        public static class OfflineCapture
        {
            /// <summary>
            /// Environment variable naming the absolute output directory. Unset means
            /// the offline capture feature is inactive.
            /// </summary>
            public const string RenderDirectoryEnvironmentVariable = "DTXMANIA_RENDER_DIR";

            /// <summary>
            /// Fixed media frame rate of the offline clock and the encoded video.
            /// </summary>
            public const int FramesPerSecond = 60;

            /// <summary>
            /// Normalized offline audio output: 48 kHz stereo s16le, mixed on the
            /// exact integer sample grid (800 samples per channel per frame).
            /// </summary>
            public const int SampleRate = 48_000;

            public const int Channels = 2;

            public const int SamplesPerFrame = SampleRate / FramesPerSecond;

            /// <summary>
            /// Bounded server-owned deadline for stopCapture finalization (encoder drain,
            /// process exit and publication), independent of the requesting HTTP client.
            /// </summary>
            public const int CaptureFinalizeTimeoutSeconds = 300;
        }

        /// <summary>
        /// Input system configuration constants
        /// </summary>
        public static class Input
        {
            /// <summary>
            /// Interval in milliseconds between device scans for hot-plug detection
            /// </summary>
            public const double DeviceScanIntervalMs = 3000.0;

            /// <summary>
            /// Target update latency in milliseconds for input processing
            /// </summary>
            public const double TargetUpdateLatencyMs = 1.0;
        }

        /// <summary>
        /// Performance stage timing constants
        /// </summary>
        public static class Performance
        {
            /// <summary>
            /// Buffer time in seconds after song ends before stage completion
            /// </summary>
            public const double SongEndBufferSeconds = 3.0;

            /// <summary>
            /// Ready countdown duration in seconds before song starts
            /// </summary>
            public const double ReadyCountdownSeconds = 1.0;
        }

        /// <summary>
        /// Resource management constants
        /// </summary>
        public static class Resources
        {
            /// <summary>
            /// Default skin path
            /// </summary>
            public const string DefaultSkinPath = "System/";

            /// <summary>
            /// Default fallback skin path.
            /// Intentionally the same as DefaultSkinPath - DTXMania uses a single System/ directory
            /// for all default resources. A separate fallback is not needed as the System/ folder
            /// contains all required fallback assets.
            /// </summary>
            public const string FallbackSkinPath = "System/";
        }

        /// <summary>
        /// Task execution constants
        /// </summary>
        public static class Tasks
        {
            /// <summary>
            /// Default timeout in milliseconds for async task completion during cleanup
            /// </summary>
            public const int CleanupTimeoutMs = 1000;
        }

        /// <summary>
        /// Play history display and persistence constants.
        /// These values are the single source of truth for how many recent-play
        /// rows are kept in the database, projected onto SongScore.PlayHistoryLines,
        /// and rendered by the play-history badge panel. Changing this constant
        /// automatically adjusts all three layers so they cannot desync.
        /// </summary>
        public static class PlayHistory
        {
            /// <summary>
            /// Maximum number of recent-play rows to persist, project, and display.
            /// </summary>
            public const int MaxRecentPlays = 5;
        }
    }
}
