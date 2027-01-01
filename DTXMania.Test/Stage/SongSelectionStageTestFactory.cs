using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using DTXMania.Game;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Components;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using DTXMania.Test.Helpers;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage
{
    internal static class SongSelectionStageTestFactory
    {
        // HPA-804 review: Compat instances this factory installs are
        // factory-owned (stages borrow, never dispose, the shared manager).
        // Caller-provided managers are never tracked or disposed. Entries are
        // weak so managers stay collectible with their test game; ProcessExit
        // disposes only the survivors (best-effort — Compat holds no OS handles).
        private static readonly ConcurrentQueue<WeakReference<InputManager>> _factoryOwnedManagers = new();

        // HPA-1165 review: no test may depend on the host cursor — every factory path
        // that builds a stage ends up with a released-state provider unless the caller
        // supplies its own.
        internal static readonly Func<Microsoft.Xna.Framework.Input.MouseState> ReleasedMouseState =
            () => new Microsoft.Xna.Framework.Input.MouseState();

        static SongSelectionStageTestFactory()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                while (_factoryOwnedManagers.TryDequeue(out var reference))
                {
                    if (!reference.TryGetTarget(out var manager))
                        continue;
                    try { manager.Dispose(); }
                    catch { /* best-effort test cleanup */ }
                }
            };
        }

        /// <summary>A store of chart authors over a file of its own, without any author.</summary>
        public static SongAuthorStore CreateAuthorStore()
        {
            var path = Path.Combine(Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectionStageTestFactory",
                $"{System.Guid.NewGuid():N}-authors.json");
            TestTempArtifactTracker.RegisterFile(path);
            return SongAuthorStore.Load(path);
        }

        public static void SaveAuthors(SongAuthorStore store, Func<SongAuthors, SongAuthors> change) =>
            Assert.True(store.TrySave(change(store.Current)));

        /// <summary>The place in the All Songs tab: its list, breadcrumb and open folders.</summary>
        public static SongBrowseState AllSongsBrowse(SongSelectionStage stage) =>
            GetPrivateField<SongBrowseState>(stage, "_allSongsBrowse")!;

        public static SongSelectionStage CreateStage(
            BaseGame? game = null,
            Func<Microsoft.Xna.Framework.Input.MouseState>? mouseStateProvider = null)
        {
            game ??= CreateGame();
            // HPA-801: every test stage gets its own game-owned library over a
            // never-initialized temp database (construction is side-effect free).
            // The path lives under the DTXManiaCX_Tests convention folder so any
            // database a test materializes stays out of the %TEMP% root.
            var databasePath = Path.Combine(Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectionStageTestFactory",
                $"{System.Guid.NewGuid():N}.db");
            TestTempArtifactTracker.RegisterFile(databasePath);
            SetPrivateField(game, "_songLibrary", new SongLibrary(new SongDatabase(databasePath)));
            EnsureSharedInputManager(game);
            return CreateWithResourceManagerLoader(game, createPreviewInstance: null, mouseStateProvider);
        }

        // HPA-1224: factory stages resolve ordinary preview loads synchronously through
        // the stage's resource manager once the real rest wait elapses, so tests keep
        // stubbing TryLoadSound. Tests that need to hold a load open pass their own loader.
        private static SongSelectionStage CreateWithResourceManagerLoader(
            BaseGame game,
            Func<DTXMania.Game.Lib.Resources.ISound?, DTXMania.Game.Lib.Resources.ISoundInstance?>? createPreviewInstance,
            Func<Microsoft.Xna.Framework.Input.MouseState>? mouseStateProvider = null)
        {
            SongSelectionStage? stage = null;
            var loader = new ResourceManagerAssetLoader(() => stage == null
                ? null
                : GetPrivateField<DTXMania.Game.Lib.Resources.IResourceManager>(stage, "_resourceManager"));
            stage = new SongSelectionStage(game, createPreviewInstance, assetLoader: loader,
                mouseStateProvider: mouseStateProvider ?? ReleasedMouseState);
            return stage;
        }

        /// <summary>
        /// HPA-1224: rests the stage's preview controller for the full preview wait, so
        /// a requested ordinary preview loads (through the factory loader) and starts.
        /// Drives only the controller, not the whole stage update.
        /// </summary>
        public static void RestPreview(SongSelectionStage stage)
        {
            GetPrivateField<SongSelectionPreviewController>(stage, "_previewController")!
                .Update(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Timing.PreviewSoundWaitSeconds);
        }

        // HPA-802 review: stage whose preview controller uses a fake instance-creation
        // delegate so tests can drive the real successful-play path headlessly.
        public static SongSelectionStage CreateStage(
            BaseGame? game,
            Func<DTXMania.Game.Lib.Resources.ISound?, DTXMania.Game.Lib.Resources.ISoundInstance?>? createPreviewInstance,
            DTXMania.Game.Lib.Resources.IBackgroundAssetLoader? assetLoader = null)
        {
            game ??= CreateGame();
            var databasePath = Path.Combine(Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectionStageTestFactory",
                $"{System.Guid.NewGuid():N}.db");
            TestTempArtifactTracker.RegisterFile(databasePath);
            SetPrivateField(game, "_songLibrary", new SongLibrary(new SongDatabase(databasePath)));
            EnsureSharedInputManager(game);
            return assetLoader == null
                ? CreateWithResourceManagerLoader(game, createPreviewInstance)
                : new SongSelectionStage(game, createPreviewInstance, assetLoader: assetLoader,
                    mouseStateProvider: ReleasedMouseState);
        }

        /// <summary>
        /// A stage whose game exposes the caller's test-owned library (HPA-801).
        /// </summary>
        public static SongSelectionStage CreateStage(SongLibrary library)
        {
            var game = CreateGame();
            SetPrivateField(game, "_songLibrary", library);
            EnsureSharedInputManager(game);
            return new SongSelectionStage(game, createPreviewInstance: null,
                mouseStateProvider: ReleasedMouseState);
        }

        // HPA-802 task 3: stage whose tabs owner uses the caller's loader/writer seams so
        // stage-level tests can gate bookmark loads/writes with deterministic TCS tasks
        // while the real query functions still run (no owner-field access).
        public static SongSelectionStage CreateStage(
            SongLibrary library,
            Func<Task<List<SongListNode>>>? loadRecentPlaysAsync,
            Func<Task<List<SongListNode>>>? loadBookmarkedNodesAsync,
            Func<SongLibrary, int, bool, Task>? setBookmarkAsync)
        {
            var game = CreateGame();
            SetPrivateField(game, "_songLibrary", library);
            EnsureSharedInputManager(game);
            return new SongSelectionStage(
                game,
                createPreviewInstance: null,
                loadRecentPlaysAsync: loadRecentPlaysAsync,
                loadBookmarkedNodesAsync: loadBookmarkedNodesAsync,
                setBookmarkAsync: setBookmarkAsync,
                mouseStateProvider: ReleasedMouseState);
        }

        // HPA-802 final review: stage whose intake owner is captured through the
        // constructor createTabs factory — the stage hands its OWN intake instance to
        // the factory, so publication tests can assert owner facts (applied snapshot,
        // committed version, subscriptions) without owner-field reflection. Same
        // construction and default query functions as CreateStage().
        public static (SongSelectionStage Stage, SongSelectionLibraryIntake Intake) CreateStageWithIntake()
        {
            var game = CreateGame();
            var databasePath = Path.Combine(
                Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectionStageTestFactory",
                $"{System.Guid.NewGuid():N}.db");
            TestTempArtifactTracker.RegisterFile(databasePath);
            var library = new SongLibrary(new SongDatabase(databasePath));
            SetPrivateField(game, "_songLibrary", library);
            EnsureSharedInputManager(game);
            SongSelectionLibraryIntake? intake = null;
            var stage = new SongSelectionStage(
                game,
                createPreviewInstance: null,
                createTabs: (capturedIntake, getScope, logger) =>
                {
                    intake = capturedIntake;
                    return new SongSelectionTabs(() => library, capturedIntake, getScope, logger);
                },
                mouseStateProvider: ReleasedMouseState);
            return (stage, intake!);
        }

        // HPA-802 review: stage whose tabs owner is built through the constructor factory
        // seam — the test keeps the owner instance (no owner-field reflection) and
        // controls its loader/writer seams directly. Optional arguments keep the simple
        // wiring-test call sites short.
        public static (SongSelectionStage Stage, SongSelectionTabs Tabs) CreateStageWithTabs(
            SongLibrary? library = null,
            Func<Task<List<SongListNode>>>? loadRecentPlaysAsync = null,
            Func<Task<List<SongListNode>>>? loadBookmarkedNodesAsync = null,
            Func<SongLibrary, int, bool, Task>? setBookmarkAsync = null,
            Func<Microsoft.Xna.Framework.Input.MouseState>? mouseStateProvider = null)
        {
            var game = CreateGame();
            library ??= new SongLibrary(new SongDatabase(RegisterSongDatabasePath()));
            SetPrivateField(game, "_songLibrary", library);
            EnsureSharedInputManager(game);
            SongSelectionTabs? tabs = null;
            var stage = new SongSelectionStage(
                game,
                createPreviewInstance: null,
                createTabs: (intake, getScope, logger) => tabs = new SongSelectionTabs(
                    () => library,
                    intake,
                    getScope,
                    logger,
                    loadRecentPlaysAsync,
                    loadBookmarkedNodesAsync,
                    setBookmarkAsync),
                mouseStateProvider: mouseStateProvider ?? ReleasedMouseState);
            return (stage, tabs!);
        }

        // Same seam with a caller-built game (custom clocks/stubs — mirrors
        // CreateStage(BaseGame? game)); keeps tests off the owner-field reflection.
        public static (SongSelectionStage Stage, SongSelectionTabs Tabs) CreateStageWithTabs(
            BaseGame game,
            Func<Task<List<SongListNode>>>? loadRecentPlaysAsync = null,
            Func<Task<List<SongListNode>>>? loadBookmarkedNodesAsync = null,
            Func<SongLibrary, int, bool, Task>? setBookmarkAsync = null,
            Func<OnlineSongList?>? onlineListProvider = null)
        {
            var library = new SongLibrary(new SongDatabase(RegisterSongDatabasePath()));
            SetPrivateField(game, "_songLibrary", library);
            EnsureSharedInputManager(game);
            SongSelectionTabs? tabs = null;
            var stage = new SongSelectionStage(
                game,
                createPreviewInstance: null,
                createTabs: (intake, getScope, logger) => tabs = new SongSelectionTabs(
                    () => library,
                    intake,
                    getScope,
                    logger,
                    loadRecentPlaysAsync,
                    loadBookmarkedNodesAsync,
                    setBookmarkAsync),
                mouseStateProvider: ReleasedMouseState,
                onlineListProvider: onlineListProvider);
            return (stage, tabs!);
        }

        /// <summary>
        /// HPA-804: stages borrow the game-owned shared InputManager — test games
        /// must expose one (production BaseGame always does). Installs an isolated
        /// real InputManager only when the caller has not already provided one;
        /// created instances are factory-owned and disposed at process exit.
        /// </summary>
        internal static void EnsureSharedInputManager(BaseGame game)
        {
            if (game.InputManager == null)
            {
                var created = InputManagerTestFactory.CreateIsolatedRealInputManager(
                    out _,
                    new TestMidiDeviceBackend());
                SetProperty(game, nameof(BaseGame.InputManager), created);
                _factoryOwnedManagers.Enqueue(new WeakReference<InputManager>(created));
            }
        }

        private static string RegisterSongDatabasePath()
        {
            var databasePath = Path.Combine(
                Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectionStageTestFactory",
                $"{System.Guid.NewGuid():N}.db");
            TestTempArtifactTracker.RegisterFile(databasePath);
            return databasePath;
        }

        /// <summary>
        /// The test-owned library wired into the stage's game (HPA-801 replaced
        /// the shared SongManager.Instance with per-stage game-owned libraries).
        /// </summary>
        public static SongLibrary LibraryOf(SongSelectionStage stage)
        {
            var game = (DTXMania.Game.Lib.Stage.IStageGame)GetPrivateField<BaseGame>(stage, "_game");
            return game.SongLibrary ?? throw new InvalidOperationException(
                "test game must expose a song library");
        }

        public static void AttachCoreUi(
            SongSelectionStage stage,
            SongListDisplay? display = null,
            SongStatusPanel? statusPanel = null,
            PreviewImagePanel? previewPanel = null,
            UILabel? breadcrumb = null)
        {
            SetPrivateField(stage, "_songListDisplay", display ?? new SongListDisplay());
            SetPrivateField(stage, "_statusPanel", statusPanel ?? new SongStatusPanel());
            SetPrivateField(stage, "_previewImagePanel", previewPanel ?? new PreviewImagePanel());
            SetPrivateField(stage, "_breadcrumbLabel", breadcrumb ?? new UILabel());
        }

        public static SongListNode Box(string title, string directoryPath, params SongListNode[] children)
        {
            var box = new SongListNode
            {
                Type = NodeType.Box,
                Title = title,
                DirectoryPath = directoryPath,
                Children = children.ToList(),
            };
            foreach (var child in box.Children)
                child.Parent = box;
            return box;
        }

        public static SongListNode Score(string title, int songId, string chartPath)
        {
            var chart = new SongChart { FilePath = chartPath };
            var song = new SongEntity { Id = songId, Title = title, Charts = new List<SongChart> { chart } };
            chart.Song = song;
            chart.SongId = songId;
            return new SongListNode
            {
                Type = NodeType.Score,
                Title = title,
                DatabaseSongId = songId,
                DatabaseSong = song,
                DatabaseChart = chart,
            };
        }
    }
}
