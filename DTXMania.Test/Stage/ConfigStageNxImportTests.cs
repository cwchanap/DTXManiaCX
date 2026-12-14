using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.TestData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

[Trait("Category", "Unit")]
public class ConfigStageNxImportTests : IDisposable
{
    private readonly string _dbPath;

    public ConfigStageNxImportTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"nxconfig_{Guid.NewGuid()}.db");
    }

    public void Dispose()
    {
        try { File.Delete(_dbPath); } catch { }
    }

    private (ConfigStage Stage, ConfigManager ConfigManager, InputManager InputManager, SongLibrary Library) CreateStage(ConfigManager? configManager = null, bool wireLibrary = true)
    {
        configManager ??= new ConfigManager();
        var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        // The game owns one library whose delegates the Config stage resolves
        // lazily at import/refresh time (HPA-801). wireLibrary: false models an
        // unrelated game stub that keeps the default-null DIM member.
        SongLibrary? library = null;
        if (wireLibrary)
        {
            library = new SongLibrary(new SongDatabase(_dbPath));
            ReflectionHelpers.SetPrivateField(game, "_songLibrary", library);
        }
        var availability = new FfmpegRuntimeAvailability(
            IsAvailable: true,
            DiagnosticReason: null,
            BinaryFolder: null);
        return (new ConfigStage(game, () => availability), configManager, inputManager, library);
    }


    private static (ConfigStage Stage, InputManager InputManager) CreateStage(
        IConfigManager configManager,
        ISongLibraryReloadService reloadService,
        Func<IProgress<NxImportProgress>?, CancellationToken, Task<NxImportResult>> nxImportAsync,
        Func<Task> refreshSongListAsync,
        Func<Func<Task<ConfigSongOperationCompletion>>, Task<ConfigSongOperationCompletion>>? backgroundRunner = null,
        Func<Task, Action<Task>, Task>? continuationRegistrar = null,
        Func<CancellationTokenSource>? cancellationTokenSourceFactory = null)
    {
        var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
        var game = ReflectionHelpers.CreateGame();
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
        ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
        var availability = new FfmpegRuntimeAvailability(
            IsAvailable: true,
            DiagnosticReason: null,
            BinaryFolder: null);
        return (
            new ConfigStage(
                game,
                () => availability,
                () => new Mock<IFolderPickerService>().Object,
                reloadService,
                nxImportAsync,
                refreshSongListAsync,
                backgroundRunner ?? (work => Task.Run(work)),
                continuationRegistrar,
                cancellationTokenSourceFactory),
            inputManager);
    }

    private static void InitializeStageMenu(ConfigStage stage, bool includePanels = false)
    {
        // Config is truth; only the item list (and optionally the system panel) need setup.
        // SongFolderPanel needs the stage's background-work scope for picker completions.
        if (includePanels)
        {
            stage.InstallTestBackgroundScope();
        }

        ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
        if (includePanels)
        {
            ReflectionHelpers.InvokePrivateMethod(stage, "InitializePanels");
        }
    }

    [Fact]
    public void SetupConfigItems_NxImportHelp_ShouldExplainLegacySpeedBucket()
    {
        var (stage, _, inputManager, _) = CreateStage();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(
                stage,
                "_categories");
            var importItem = categories
                .SelectMany(category => category.Items)
                .Single(item => item.Name == "Import NX Scores");

            Assert.Contains(
                "legacy 1.00x score bucket",
                importItem.Description);
        }
    }

    [Fact]
    public async Task Deactivate_ShouldCancelWithoutBlocking()
    {
        var config = new ConfigManager();
        var importStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var importCompletion = new TaskCompletionSource<NxImportResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var (stage, inputManager) = CreateStage(
            config,
            new DelegateSongLibraryReloadService(),
            (_, _) =>
            {
                importStarted.TrySetResult(true);
                return importCompletion.Task;
            },
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");
            await importStarted.Task;

            var cts = ReflectionHelpers.GetPrivateField<CancellationTokenSource>(stage, "_songOperationCts");
            Assert.NotNull(cts);

            var stopwatch = Stopwatch.StartNew();
            ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");
            stopwatch.Stop();

            Assert.True(cts.IsCancellationRequested);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1));

            importCompletion.TrySetResult(new NxImportResult());
        }
    }

    [Fact]
    public void StartNxScoreImport_ShouldCreateCancellationTokenSource()
    {
        var (stage, _, inputManager, _) = CreateStage();
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);

            Assert.Null(ReflectionHelpers.GetPrivateField<CancellationTokenSource>(stage, "_songOperationCts"));

            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");

            var cts = ReflectionHelpers.GetPrivateField<CancellationTokenSource>(stage, "_songOperationCts");
            Assert.NotNull(cts);
            Assert.False(cts.IsCancellationRequested);
        }
    }

    [Fact]
    public void StartNxScoreImport_WhenCtsConstructionFails_ShouldReleaseLeaseWithoutStartingWorker()
    {
        var importCalls = 0;
        var (stage, inputManager) = CreateStage(
            new ConfigManager(),
            new DelegateSongLibraryReloadService(),
            (_, _) =>
            {
                importCalls++;
                return Task.FromResult(new NxImportResult());
            },
            () => Task.CompletedTask,
            cancellationTokenSourceFactory: () =>
                throw new InvalidOperationException("cts setup failed"));
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);

            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");

            Assert.False(GetCoordinator(stage).IsBusy);
            Assert.Null(ReflectionHelpers.GetPrivateField<CancellationTokenSource>(
                stage,
                "_songOperationCts"));
            Assert.Equal("NX import could not be started.",
                ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));
            Assert.Equal(0, importCalls);
        }
    }

    [Fact]
    public async Task NxImportAndReload_ShouldNotOverlap()
    {
        var configData = new ConfigData();
        configData.SongRoots.Clear();
        configData.SongRoots.Add("/old");
        var config = new Mock<IConfigManager>();
        config.SetupGet(manager => manager.Config).Returns(configData);
        var importStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var importCompletion = new TaskCompletionSource<NxImportResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var (stage, inputManager) = CreateStage(
            config.Object,
            new DelegateSongLibraryReloadService(),
            (_, _) =>
            {
                importStarted.TrySetResult(true);
                return importCompletion.Task;
            },
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");
            await importStarted.Task;

            var result = ApplySongRoots(stage, new[] { "/new" });

            Assert.Equal(SongFolderApplyStatus.Busy, result.Status);
            config.Verify(manager => manager.SetSongRoots(
                 It.IsAny<IReadOnlyList<string>>()), Times.Never);

            importCompletion.TrySetResult(new NxImportResult());
            Assert.True(await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000));
        }
    }

    [Fact]
    public void UnchangedApply_ShouldNotAcquirePersistOrScan()
    {
        var root = Path.Combine(Path.GetTempPath(), "hpa191-unchanged");
        var configData = new ConfigData();
        configData.SongRoots.Clear();
        configData.SongRoots.Add(root);
        var config = new Mock<IConfigManager>();
        config.SetupGet(manager => manager.Config).Returns(configData);
        var reloadCalls = 0;
        var (stage, inputManager) = CreateStage(
            config.Object,
            new DelegateSongLibraryReloadService((_, _, _) =>
            {
                reloadCalls++;
                return Task.FromResult(new SongLibraryReloadResult(
                    SongLibraryReloadOutcome.Published, 0, 0, 0));
            }),
            (_, _) => Task.FromResult(new NxImportResult()),
            () => Task.CompletedTask);
        using (inputManager)
        {
            var result = ApplySongRoots(stage, new[] { root });

            Assert.Equal(SongFolderApplyStatus.Unchanged, result.Status);
            Assert.False(GetCoordinator(stage).IsBusy);
            Assert.Equal(0, reloadCalls);
            config.Verify(manager => manager.SetSongRoots(
                 It.IsAny<IReadOnlyList<string>>()), Times.Never);
        }
    }

    [Fact]
    public async Task ReorderOnlyApply_ShouldImportOnce()
    {
        var first = Path.Combine(Path.GetTempPath(), "hpa191-first");
        var second = Path.Combine(Path.GetTempPath(), "hpa191-second");
        var configData = new ConfigData();
        configData.SongRoots.Clear();
        configData.SongRoots.Add(first);
        configData.SongRoots.Add(second);
        var config = new Mock<IConfigManager>();
        config.SetupGet(manager => manager.Config).Returns(configData);
        config.Setup(manager => manager.SetSongRoots(
                It.IsAny<IReadOnlyList<string>>()))
            .Returns(new SongRootUpdateResult(
                SongRootUpdateStatus.Updated,
                new[] { second, first },
                Array.Empty<SongRootDiagnostic>()));
        var reloadCalls = 0;
        var (stage, inputManager) = CreateStage(
            config.Object,
            new DelegateSongLibraryReloadService((_, _, _) =>
            {
                reloadCalls++;
                return Task.FromResult(new SongLibraryReloadResult(
                    SongLibraryReloadOutcome.Published, 0, 2, 2));
            }),
            (_, _) => Task.FromResult(new NxImportResult()),
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            var result = ApplySongRoots(stage, new[] { second, first });

            Assert.Equal(SongFolderApplyStatus.Started, result.Status);
            Assert.True(await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000));
            Assert.Equal(1, reloadCalls);
            config.Verify(manager => manager.SetSongRoots(
                 It.IsAny<IReadOnlyList<string>>()), Times.Once);
        }
    }

    [Fact]
    public async Task ApplyViaSongFolderPanel_WhenReloadStarts_ShouldCloseAsCommittedSaveAndLeaveCoordinatorRunning()
    {
        var first = Path.Combine(Path.GetTempPath(), $"hpa191-panel-first-{Guid.NewGuid():N}");
        var second = Path.Combine(Path.GetTempPath(), $"hpa191-panel-second-{Guid.NewGuid():N}");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        try
        {
            var configData = new ConfigData();
            configData.SongRoots.Clear();
            configData.SongRoots.Add(first);
            var config = new Mock<IConfigManager>();
            config.SetupGet(manager => manager.Config).Returns(configData);
            config.Setup(manager => manager.SetSongRoots(
                    It.Is<IReadOnlyList<string>>(roots =>
                        roots.SequenceEqual(new[] { first, second }))))
                .Returns(new SongRootUpdateResult(
                    SongRootUpdateStatus.Updated,
                    new[] { first, second },
                    Array.Empty<SongRootDiagnostic>()));

            var picker = new Mock<IFolderPickerService>();
            picker.Setup(service => service.PickFolderAsync(first, It.IsAny<CancellationToken>()))
                .Returns(Task.FromResult(FolderPickerResult.Selected(second)));
            var reloadStarted = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var reloadCompletion = new TaskCompletionSource<SongLibraryReloadResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var (stage, inputManager) = CreateStage(
                config.Object,
                new DelegateSongLibraryReloadService((roots, _, _) =>
                {
                    Assert.Equal(new[] { first, second }, roots);
                    reloadStarted.TrySetResult(true);
                    return reloadCompletion.Task;
                }),
                (_, _) => Task.FromResult(new NxImportResult()),
                () => Task.CompletedTask);
            using (inputManager)
            {
                stage.InstallTestBackgroundScope();
                ReflectionHelpers.SetPrivateField(stage, "_songFolderPicker", picker.Object);
                InitializeStageMenu(stage, includePanels: true);
                var panel = ReflectionHelpers.GetPrivateField<SongFolderPanel>(
                    stage,
                    "_songFolderPanel")!;
                var events = new List<string>();
                panel.Saved += (_, _) => events.Add("Saved");
                panel.Closed += (_, _) => events.Add("Closed");

                ReflectionHelpers.InvokePrivateMethod(stage, "OpenPanel", panel);
                PressPanel(panel, Keys.Down);
                PressPanel(panel, Keys.Enter);
                await Task.Yield();
                // The pick runs on the scope worker; drain until it settles (while a
                // pick is pending the panel blocks navigation, so Apply is unreachable).
                SpinWait.SpinUntil(
                    () =>
                    {
                        stage.BackgroundWork!.Drain();
                        return ReflectionHelpers.GetPrivateField<CancellationTokenSource>(
                            panel,
                            "_pickerCancellation") == null;
                    },
                    TimeSpan.FromSeconds(5));

                for (var index = 0; index < 5; index++)
                    PressPanel(panel, Keys.Down);
                PressPanel(panel, Keys.Enter);

                await reloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));

                Assert.Equal(SongFolderApplyStatus.Started, panel.LastApplyStatus);
                Assert.False(panel.IsActive);
                Assert.Equal(new[] { "Saved", "Closed" }, events);
                Assert.Null(ReflectionHelpers.GetPrivateField<IConfigOverlayPanel>(
                    stage,
                    "_activePanel"));
                Assert.True(GetCoordinator(stage).IsBusy);

                panel.Activate();
                Assert.Equal(new[] { first, second }, panel.DraftRoots);

                reloadCompletion.TrySetResult(new SongLibraryReloadResult(
                    SongLibraryReloadOutcome.Published,
                    UnavailableRootCount: 0,
                    EnumeratedFileCount: 2,
                    DiscoveredScoreCount: 2));
                Assert.True(await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000));
            }
        }
        finally
        {
            if (Directory.Exists(first))
                Directory.Delete(first, recursive: true);
            if (Directory.Exists(second))
                Directory.Delete(second, recursive: true);
        }
    }

    [Fact]
    public async Task StartNxScoreImport_WhenNotRunning_ShouldSetStatusAndCompleteImport()
    {
        var (stage, _, inputManager, library) = CreateStage();
        await library.InitializeAsync();

        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);

            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");

            Assert.Equal("Importing NX scores...", ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));

            var completed = await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000);
            Assert.True(completed, "Import did not complete within timeout");

            var status = ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus");
            Assert.Contains("scanned", status);
        }
    }

    [Fact]
    public async Task StartNxScoreImport_WhenImportThrows_ShouldSetErrorStatus()
    {
        // The import delegate faults, so the stage must map the exception to the
        // explicit error status instead of reporting success.
        var (stage, inputManager) = CreateStage(
            new ConfigManager(),
            new DelegateSongLibraryReloadService(),
            (_, _) => throw new InvalidOperationException("import exploded"),
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);

            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");

            var completed = await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000);
            Assert.True(completed, "Import did not complete within timeout");

            Assert.StartsWith("NX import failed:", ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));
        }
    }

    [Fact]
    public async Task StartNxScoreImport_WhenDatabaseUnavailable_ShouldSetUnavailableStatus()
    {
        // The stage maps a DbUnavailable import result to the explicit unavailable
        // status. The delegate reports DbUnavailable=true directly, mirroring an
        // uninitialized game-owned database, rather than depending on library
        // resolution (HPA-801: the library is game-owned, not a singleton).
        var (stage, inputManager) = CreateStage(
            new ConfigManager(),
            new DelegateSongLibraryReloadService(),
            (_, _) => Task.FromResult(new NxImportResult { DbUnavailable = true }),
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);

            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");

            var completed = await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000);
            Assert.True(completed, "Import did not complete within timeout");

            Assert.Equal("NX import unavailable (no database)",
                ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));
        }
    }

    [Fact]
    public async Task StartNxScoreImport_WhenGameHasNoSongLibrary_ShouldFailClearly()
    {
        // HPA-801 Decision A: ConfigStage captures the game and resolves
        // game.SongLibrary only when the import executes. A game without a library
        // (unrelated stubs keep the default-null DIM) must fail clearly — no silent
        // fallback to a shared library, no misleading success.
        var (stage, _, inputManager, _) = CreateStage(wireLibrary: false);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);

            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");

            var completed = await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000);
            Assert.True(completed, "Import did not complete within timeout");

            var status = ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus");
            Assert.StartsWith("NX import failed:", status);
        }
    }

    [Fact]
    public void DrawImportStatus_WhenStatusPresent_ShouldDrawString()
    {
        var (stage, _, inputManager, _) = CreateStage();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var font = new Mock<IFont>();
            var spriteBatch = ReflectionHelpers.CreateUninitializedSpriteBatch();
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", spriteBatch);
            ReflectionHelpers.SetPrivateField(stage, "_importStatus", "Importing... 1 / 5");

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawImportStatus", spriteBatch);

            font.Verify(f => f.DrawString(spriteBatch, "Importing... 1 / 5", It.IsAny<Microsoft.Xna.Framework.Vector2>(), new Microsoft.Xna.Framework.Color(180, 220, 255)), Times.Once);
        }
    }

    [Fact]
    public void DrawImportStatus_WhenStatusExceedsItemColumn_ShouldTruncateBeforeHelpPanel()
    {
        var (stage, _, inputManager, _) = CreateStage();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns((string text) => new Microsoft.Xna.Framework.Vector2(text.Length * 10, 10));
            var spriteBatch = ReflectionHelpers.CreateUninitializedSpriteBatch();
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", spriteBatch);
            ReflectionHelpers.SetPrivateField(stage, "_importStatus", new string('x', 80));

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawImportStatus", spriteBatch);

            font.Verify(f => f.DrawString(
                spriteBatch,
                It.Is<string>(text => text.EndsWith("...")
                    && ConfigUILayout.ImportStatusPos.X + text.Length * 10 <= ConfigUILayout.HelpColumnX),
                It.IsAny<Microsoft.Xna.Framework.Vector2>(),
                new Microsoft.Xna.Framework.Color(180, 220, 255)), Times.Once);
        }
    }

    [Fact]
    public void DrawImportStatus_WhenStatusEmpty_ShouldNotDraw()
    {
        var (stage, _, inputManager, _) = CreateStage();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            var font = new Mock<IFont>();
            var spriteBatch = ReflectionHelpers.CreateUninitializedSpriteBatch();
            ReflectionHelpers.SetPrivateField(stage, "_font", font.Object);
            ReflectionHelpers.SetPrivateField(stage, "_spriteBatch", spriteBatch);
            ReflectionHelpers.SetPrivateField(stage, "_importStatus", "");

            ReflectionHelpers.InvokePrivateMethod(stage, "DrawImportStatus", spriteBatch);

            font.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Microsoft.Xna.Framework.Vector2>(), It.IsAny<Microsoft.Xna.Framework.Color>()), Times.Never);
        }
    }

    [Fact]
    public void DrawImportStatus_WhenFontNull_ShouldNotThrow()
    {
        var (stage, _, inputManager, _) = CreateStage();
        using (inputManager)
        {
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.SetPrivateField(stage, "_font", null);
            ReflectionHelpers.SetPrivateField(stage, "_importStatus", "some status");

            var exception = Record.Exception(() => ReflectionHelpers.InvokePrivateMethod(stage, "DrawImportStatus", (SpriteBatch)null!));

            Assert.Null(exception);
        }
    }

    [Fact]
    public async Task StartNxScoreImport_WhenScoresImported_ShouldRefreshRootSongs()
    {
        // Seed a drum chart + score.ini so the importer has something to import,
        // then verify that RootSongs is rebuilt from the database afterward.
        var songRoot = Path.Combine(Path.GetDirectoryName(_dbPath)!, "nxrefresh");
        Directory.CreateDirectory(songRoot);

        var dtxPath = Path.Combine(songRoot, "refresh.dtx");
        var iniPath = dtxPath + ".score.ini";
        await File.WriteAllTextAsync(dtxPath, "; dummy chart\n");
        await File.WriteAllTextAsync(iniPath,
            "[File]\nPlayCountDrums=5\nClearCountDrums=5\nBestRankDrums=1\n" +
            "[HiScore.Drums]\nScore=100000\nPerfect=10\nMaxCombo=10\nTotalChips=10\nUseMIDIIN=1\n" +
            "[HiSkill.Drums]\nSkill=100.0\n" +
            "[LastPlay.Drums]\nScore=100000\nSkill=100.0\nDateTime=5/15/2026 5:54:24 PM\n");

        var (stage, _, inputManager, library) = CreateStage();
        Assert.True(await library.InitializeAsync());

        using (var ctx = library.Database.CreateContext())
        {
            ctx.SongCharts.Add(new SongChart
            {
                Song = new SongEntity { Title = "Refresh Test" },
                FilePath = dtxPath,
                HasDrumChart = true,
                DrumLevel = 50
            });
            await ctx.SaveChangesAsync();
        }

        // Set search paths so RefreshSongListFromDatabaseAsync can find the chart.
        ReflectionHelpers.SetPrivateField(library, "_currentSearchPaths", new[] { songRoot });

        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);

            Assert.Empty(library.RootSongs);

            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");
            var completed = await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000);
            Assert.True(completed, "Import did not complete within timeout");

            // After import + refresh, RootSongs should contain the chart.
            Assert.NotEmpty(library.RootSongs);
            var node = Assert.Single(library.RootSongs);
            Assert.Equal("Refresh Test", node.Title);
            Assert.Equal(NodeType.Score, node.Type);
            Assert.Equal(5, node.Scores[0]!.PlayCount);
        }
    }

    [Fact]
    public async Task WorkerProgress_ShouldUpdateOnlyWhenDrained()
    {
        var config = new ConfigManager();
        IProgress<NxImportProgress>? progress = null;
        var importStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var importCompletion = new TaskCompletionSource<NxImportResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var (stage, inputManager) = CreateStage(
            config,
            new DelegateSongLibraryReloadService(),
            (reportedProgress, _) =>
            {
                progress = reportedProgress;
                importStarted.TrySetResult(true);
                return importCompletion.Task;
            },
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");
            await importStarted.Task;

            progress!.Report(new NxImportProgress { Imported = 2, Scanned = 3 });

            Assert.Equal("Importing NX scores...",
                ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));

            DrainOperationUpdates(stage);

            Assert.Equal("Importing... 2 imported / 3 scanned",
                ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));

            importCompletion.TrySetResult(new NxImportResult());
            Assert.True(await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000));
        }
    }

    [Fact]
    public async Task EveryTerminalPath_ShouldDisposeAndReleaseOnce()
    {
        var config = new ConfigManager();
        var (constructionStage, constructionInput) = CreateStage(
            config,
            new DelegateSongLibraryReloadService(),
            (_, _) => Task.FromResult(new NxImportResult()),
            () => Task.CompletedTask,
            _ => throw new InvalidOperationException("construction failed"));
        using (constructionInput)
        {
            constructionStage.InstallTestBackgroundScope();
            InitializeStageMenu(constructionStage, includePanels: false);
            ReflectionHelpers.InvokePrivateMethod(constructionStage, "StartNxScoreImport");
            Assert.False(GetCoordinator(constructionStage).IsBusy);
        }

        var terminal = new TaskCompletionSource<ConfigSongOperationCompletion>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var (registrationStage, registrationInput) = CreateStage(
            new ConfigManager(),
            new DelegateSongLibraryReloadService(),
            (_, _) => Task.FromResult(new NxImportResult()),
            () => Task.CompletedTask,
            _ => terminal.Task,
            (_, _) => throw new InvalidOperationException("registration failed"));
        using (registrationInput)
        {
            registrationStage.InstallTestBackgroundScope();
            InitializeStageMenu(registrationStage, includePanels: false);
            ReflectionHelpers.InvokePrivateMethod(registrationStage, "StartNxScoreImport");
            Assert.True(GetCoordinator(registrationStage).IsBusy);

            terminal.TrySetResult(new ConfigSongOperationCompletion("done"));
            Assert.True(await WaitUntilOperationCompletesAsync(registrationStage, timeoutMs: 5000));
            Assert.False(GetCoordinator(registrationStage).IsBusy);
        }
    }

    [Fact]
    public async Task StartNxScoreImport_WhenCanceled_ShouldPostCancelledTerminalStatus()
    {
        var config = new ConfigManager();
        var importStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var importCompletion = new TaskCompletionSource<NxImportResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var operationToken = CancellationToken.None;
        var (stage, inputManager) = CreateStage(
            config,
            new DelegateSongLibraryReloadService(),
            (_, token) =>
            {
                operationToken = token;
                importStarted.TrySetResult(true);
                return importCompletion.Task;
            },
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");
            await importStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            ReflectionHelpers.InvokePrivateMethod(stage, "CancelSongOperationForDeactivation");
            importCompletion.TrySetCanceled(operationToken);
            Assert.True(await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000));

            Assert.Equal("NX import cancelled",
                ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));
        }
    }

    [Fact]
    public async Task ProgressReportedAfterTerminal_ShouldNotOverwriteTerminalStatus()
    {
        var config = new ConfigManager();
        IProgress<NxImportProgress>? progress = null;
        var importStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var importCompletion = new TaskCompletionSource<NxImportResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var (stage, inputManager) = CreateStage(
            config,
            new DelegateSongLibraryReloadService(),
            (reportedProgress, _) =>
            {
                progress = reportedProgress;
                importStarted.TrySetResult(true);
                return importCompletion.Task;
            },
            () => Task.CompletedTask);
        using (inputManager)
        {
            stage.InstallTestBackgroundScope();
            InitializeStageMenu(stage, includePanels: false);
            ReflectionHelpers.InvokePrivateMethod(stage, "StartNxScoreImport");
            await importStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Queued progress applies before the FIFO-posted terminal, so the
            // terminal status wins the drain.
            progress!.Report(new NxImportProgress { Imported = 1, Scanned = 2 });
            importCompletion.TrySetResult(new NxImportResult());
            Assert.True(await WaitUntilOperationCompletesAsync(stage, timeoutMs: 5000));
            Assert.Equal("Imported 0 scores (0 charts scanned)",
                ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));

            // A late progress report must not overwrite the terminal status: the
            // operation lease is no longer current once the terminal applied.
            progress.Report(new NxImportProgress { Imported = 9, Scanned = 9 });
            DrainOperationUpdates(stage);

            Assert.Equal("Imported 0 scores (0 charts scanned)",
                ReflectionHelpers.GetPrivateField<string>(stage, "_importStatus"));
        }
    }

    private static SongFolderApplyResult ApplySongRoots(
        ConfigStage stage,
        IReadOnlyList<string> roots)
    {
        var method = typeof(ConfigStage).GetMethod(
            "ApplySongRoots",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return Assert.IsType<SongFolderApplyResult>(method!.Invoke(stage, new object[] { roots }));
    }

    private static void PressPanel(SongFolderPanel panel, Keys key) =>
        panel.Update(0, new KeyboardState(key), new KeyboardState());

    private static ConfigSongOperationCoordinator GetCoordinator(ConfigStage stage) =>
        ReflectionHelpers.GetPrivateField<ConfigSongOperationCoordinator>(
            stage,
            "_songOperationCoordinator");

    private static void DrainOperationUpdates(ConfigStage stage) =>
        stage.BackgroundWork?.Drain();

    private static async Task<bool> WaitUntilOperationCompletesAsync(ConfigStage stage, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (!GetCoordinator(stage).IsBusy)
            {
                DrainOperationUpdates(stage);
                return true;
            }
            await Task.Delay(50);
        }
        return false;
    }

    private sealed class DelegateSongLibraryReloadService : ISongLibraryReloadService
    {
        private readonly Func<
            IReadOnlyList<string>,
            IProgress<SongLibraryReloadProgress>?,
            CancellationToken,
            Task<SongLibraryReloadResult>> _reload;

        public DelegateSongLibraryReloadService(
            Func<
                IReadOnlyList<string>,
                IProgress<SongLibraryReloadProgress>?,
                CancellationToken,
                Task<SongLibraryReloadResult>>? reload = null)
        {
            _reload = reload ?? ((_, _, _) => Task.FromResult(
                new SongLibraryReloadResult(
                    SongLibraryReloadOutcome.Published,
                    UnavailableRootCount: 0,
                    EnumeratedFileCount: 0,
                    DiscoveredScoreCount: 0)));
        }

        public Task<SongLibraryReloadResult> ReloadAsync(
            IReadOnlyList<string> configuredRoots,
            IProgress<SongLibraryReloadProgress>? progress,
            CancellationToken cancellationToken) =>
            _reload(configuredRoots, progress, cancellationToken);
    }
}
