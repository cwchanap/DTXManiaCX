using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Diagnostics.CrashReporting;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.Update;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Threading.Tasks;

namespace DTXMania.Game.Lib.Stage
{
    public interface IStageGame
    {
        GraphicsDevice GraphicsDevice { get; }
        IStageManager StageManager { get; }
        IConfigManager ConfigManager { get; }
        IInputManager InputManager { get; }
        IGraphicsManager GraphicsManager { get; }
        IResourceManager ResourceManager { get; }
        ILoggerFactory LoggerFactory { get; }

        /// <summary>
        /// The game-owned mode-aware sound factory (HPA-1019). Live by default so
        /// existing implementations and test stubs stay valid; render mode swaps
        /// in normalization plus simulated voices.
        /// </summary>
        IGameSoundFactory SoundFactory => LiveGameSoundFactory.Default;

        /// <summary>
        /// Render-mode capture failure sink (HPA-1019). Null in live play; render
        /// mode returns the game-owned capture session's thread-safe reporter so
        /// active chart-background-video failures fail the capture. A non-null
        /// reporter also opts the chart video player into its bounded frame wait.
        /// </summary>
        Action<string>? OfflineCaptureFailureReporter => null;

        /// <summary>
        /// The game-owned offline capture session (same instance as
        /// <c>IGameContext.OfflineCapture</c>). Null in live play and in
        /// test stubs via this default; stages read its snapshot only to
        /// record the playback-start anchor.
        /// </summary>
        IOfflineCaptureControl? OfflineCapture => null;

        bool CanPerformStageTransition();
        void MarkStageTransition();

        /// <summary>
        /// Maps raw window mouse coordinates into the fixed 1280x720 virtual render target.
        /// Returns null when the point lands outside the letterboxed virtual area.
        /// </summary>
        Point? MapMouseToVirtual(Point windowPoint);

        /// <summary>
        /// Builds a text-input source for OS text events (used by the song search modal).
        /// Returns null in headless/test environments where no OS window is available.
        /// </summary>
        ITextInputSource? GetTextInputSource();

        /// <summary>
        /// Requests game process termination.
        /// </summary>
        void RequestExit();

        /// <summary>
        /// Diagnostic hook fired when the Startup stage is activated.
        /// Default implementation is a best-effort no-op.
        /// </summary>
        void ReportStartupActivated() { }

        /// <summary>
        /// Diagnostic hook fired when the Startup stage renders its first frame.
        /// Default implementation is a best-effort no-op.
        /// </summary>
        void ReportStartupFrameRendered() { }

        /// <summary>
        /// Diagnostic hook fired when the Startup stage requests the song load
        /// summary and transitions to the Title stage. Default implementation is
        /// a best-effort no-op.
        /// </summary>
        void ReportStartupSummaryAndTitleRequested() { }

        /// <summary>
        /// The crash-report inbox the title stage surfaces to the player. The default
        /// implementation is the null-object facade so existing <see cref="IStageGame"/>
        /// implementations and test stubs remain valid without modification; the concrete
        /// <see cref="Game"/> (<c>BaseGame</c>) overrides this to forward the inbox wired into
        /// its <see cref="IGameCrashDiagnostics"/>.
        /// </summary>
        ICrashReportInbox CrashReportInbox => EmptyCrashReportInbox.Instance;

        /// <summary>
        /// The process-owned Windows auto-update facade the title stage surfaces to the player.
        /// The default implementation is the disabled singleton so existing <see cref="IStageGame"/>
        /// implementations and test stubs remain valid without modification; the concrete <see
        /// cref="Game"/> (<c>BaseGame</c>) overrides this with one production <see
        /// cref="Update.GameUpdateService"/> for its lifetime when the updater is enabled.
        /// </summary>
        IGameUpdateService GameUpdateService => DisabledGameUpdateService.Instance;

        /// <summary>
        /// The game-owned song library (HPA-801). The default implementation is
        /// null so existing <see cref="IStageGame"/> implementations and test
        /// stubs remain valid without instantiating SQLite-backed services; the
        /// concrete <see cref="Game"/> (<c>BaseGame</c>) overrides this with the
        /// one library constructed in <c>CreateLoadContentServices</c>. Stages
        /// must resolve it lazily and treat null as an error — never a silent
        /// fallback to a shared instance.
        /// </summary>
        DTXMania.Game.Lib.Song.SongLibrary? SongLibrary => null;

        /// <summary>
        /// The game-owned chart authors the player has set. Null by default, so existing
        /// implementations and test stubs stay valid; song select then shows no authors.
        /// </summary>
        DTXMania.Game.Lib.Song.SongAuthorStore? SongAuthorStore => null;

        /// <summary>
        /// The game-owned connection to the online song library (DTXCX-85). Null by default,
        /// so existing implementations and test stubs stay valid; the concrete
        /// <see cref="Game"/> (<c>BaseGame</c>) overrides it with the one instance constructed
        /// in <c>CreateLoadContentServices</c>. Its <c>Current</c> list is the tab's presence.
        /// </summary>
        DTXMania.Game.Lib.Song.Online.OnlineLibrary? OnlineLibrary => null;

        /// <summary>
        /// Requests a screenshot capture to occur on the next Draw() call, returning the
        /// PNG bytes when fulfilled. Default implementation returns a synchronously
        /// completed null task so headless/test implementations remain valid without
        /// modification; the concrete <see cref="Game"/> (<c>BaseGame</c>) forwards this
        /// to the same capture queue used by the game API.
        /// </summary>
        Task<byte[]?> CaptureScreenshotAsync() => Task.FromResult<byte[]?>(null);
    }
}
