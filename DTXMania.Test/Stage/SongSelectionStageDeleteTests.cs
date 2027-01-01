using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage;

/// <summary>
/// The Delete key, the confirmation prompt, the running delete and the cursor's
/// neighbour rule in song select (DTXCX-96 spec sections 3, 4 and 5), driven over a
/// real scanned library with real files.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongSelectionStageDeleteTests : IDisposable
{
    private const int HiHat = 1;
    private const int LeftPedal = 2;
    private const int Snare = 3;
    private const int BassDrum = 5;
    private const int FloorTom = 7;

    private readonly string _testRoot = Path.Combine(
        Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectionStageDeleteTests",
        Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public SongSelectionStageDeleteTests()
    {
        Directory.CreateDirectory(_testRoot);
        _dbPath = Path.Combine(_testRoot, "songs.db");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testRoot))
                Directory.Delete(_testRoot, true);
        }
        catch
        {
            // Best-effort cleanup for temp test assets.
        }
    }

    private string SongsRoot => Path.Combine(_testRoot, "Songs");

    private string P(params string[] segments) =>
        Path.Combine(new[] { SongsRoot }.Concat(segments).ToArray());

    private void WriteChart(string title, string level, params string[] segments) =>
        WriteDtx(title, level, preview: null, segments);

    /// <summary>Same, with the song's own artist (the shared fixture artist would
    /// merge the folders on By artist).</summary>
    private void WriteArtistChart(string title, string level, string artist, params string[] segments)
    {
        var path = P(segments);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, new[]
        {
            $"#TITLE: {title}",
            $"#ARTIST: {artist}",
            "#BPM: 120",
            $"#DLEVEL: {level}",
        });
    }

    private void WriteDtx(string title, string level, string? preview, params string[] segments)
    {
        var path = P(segments);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var lines = new List<string>
        {
            $"#TITLE: {title}",
            "#ARTIST: Fixture Artist",
            "#BPM: 120",
            $"#DLEVEL: {level}",
        };
        if (preview != null)
            lines.Add($"#PREVIEW: {preview}");
        File.WriteAllLines(path, lines);
    }

    private void WriteBoxDef(params string[] segments)
    {
        var path = P(segments);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, new[] { $"#TITLE: {Path.GetFileName(Path.GetDirectoryName(path)!)}" });
    }

    /// <summary>A confirmed delete whose completion the test controls through the stage's
    /// constructor seam; the production input path still starts and harvests it.</summary>
    private static (Func<SongListNode, SongDeletionPlan, Task<SongLibraryDeleteResult>> DeleteSongAsync,
        TaskCompletionSource<SongDeletionPlan> ConfirmedPlan,
        TaskCompletionSource<SongLibraryDeleteResult> Completion) ControlledDelete()
    {
        var confirmedPlan = new TaskCompletionSource<SongDeletionPlan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<SongLibraryDeleteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        return ((_, plan) =>
        {
            confirmedPlan.TrySetResult(plan);
            return completion.Task;
        }, confirmedPlan, completion);
    }

    /// <summary>Drives a real confirmed delete to its FilesChanged error box through the
    /// stage input path and constructor seams.</summary>
    private async Task<(Screen Screen, ConfirmPrompt ErrorBox)> ScreenWithFilesChangedErrorBox(SongLibrary library)
    {
        var (deleteSongAsync, confirmedPlan, completion) = ControlledDelete();
        var screen = new Screen(library, deleteSongAsync: deleteSongAsync);
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await confirmedPlan.Task.WaitAsync(TimeSpan.FromSeconds(10));
        completion.SetResult(new SongLibraryDeleteResult(
            SongLibraryDeleteStatus.Executed,
            SongDeletionOutcome.FilesChanged,
            FileName: null,
            ListRefreshed: true,
            HierarchyVersionBeforeRebuild: screen.Intake.AppliedSnapshot!.HierarchyVersion));
        screen.WaitForDeleteTakenIn();
        Assert.NotNull(screen.ErrorBox);
        Assert.Equal(SongDeletePrompt.FilesChangedText, screen.ErrorBox.Message);
        return (screen, screen.ErrorBox);
    }

    /// <summary>Records every confirmed delete at the stage's constructor-injected
    /// runner boundary, then delegates to the real library or a test-controlled runner.</summary>
    private sealed class DeleteRunnerProbe
    {
        private readonly Func<SongListNode, SongDeletionPlan, Task<SongLibraryDeleteResult>> _inner;
        private readonly object _gate = new();
        private readonly List<Task<SongLibraryDeleteResult>> _tasks = new();

        public DeleteRunnerProbe(Func<SongListNode, SongDeletionPlan, Task<SongLibraryDeleteResult>> inner)
        {
            _inner = inner;
        }

        public int Count
        {
            get { lock (_gate) return _tasks.Count; }
        }

        public Task<SongLibraryDeleteResult>? LastTask
        {
            get { lock (_gate) return _tasks.LastOrDefault(); }
        }

        public Task<SongLibraryDeleteResult> Run(SongListNode song, SongDeletionPlan plan)
        {
            var task = RunInner(song, plan);
            lock (_gate)
                _tasks.Add(task);
            return task;
        }

        private async Task<SongLibraryDeleteResult> RunInner(SongListNode song, SongDeletionPlan plan)
        {
            // Yield first so the probe records the run even when the delegated library
            // reaches a gated file before its first incomplete await.
            await Task.Yield();
            return await _inner(song, plan);
        }
    }

    /// <summary>A delete-file seam the test gates: it enters, waits, then deletes.</summary>
    private (Func<string[], SongDeletion> Create, TaskCompletionSource Entered, TaskCompletionSource Release)
        GatedDeletion(params string[] gatedFileNames)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return (
            roots => new SongDeletion(roots, null, deleteFile: path =>
            {
                if (gatedFileNames.Any(name => path.EndsWith(name, StringComparison.Ordinal)))
                {
                    entered.TrySetResult();
                    release.Task.Wait(TimeSpan.FromSeconds(10));
                }
                File.Delete(path);
            }),
            entered,
            release);
    }

    /// <summary>A headless-activating stage: the real Activate without graphics work.</summary>
    private sealed class HeadlessSongSelectionStage : SongSelectionStage
    {
        public HeadlessSongSelectionStage(
            IStageGame game,
            Func<ISound?, ISoundInstance?>? createPreviewInstance,
            Func<SongSelectionLibraryIntake, Func<StageBackgroundWorkScope?>,
                Microsoft.Extensions.Logging.ILogger, SongSelectionTabs> createTabs,
            IBackgroundAssetLoader assetLoader,
            Func<Microsoft.Xna.Framework.Input.MouseState>? mouseStateProvider,
            Func<int, int>? randomCandidateIndex,
            Func<SongListNode, SongDeletionPlan, Task<SongLibraryDeleteResult>>? deleteSongAsync,
            Action<ConfirmPrompt>? deleteOverlayOpened,
            Func<OnlineSongList?>? onlineListProvider)
            : base(game, createPreviewInstance,
                createTabs: createTabs,
                assetLoader: assetLoader,
                mouseStateProvider: mouseStateProvider,
                randomCandidateIndex: randomCandidateIndex,
                deleteSongAsync: deleteSongAsync,
                deleteOverlayOpened: deleteOverlayOpened,
                onlineListProvider: onlineListProvider)
        {
        }

        protected override void InitializeSpriteBatch()
        {
            // Headless: skip SpriteBatch creation only; resource initialization stays real.
        }

        protected override void InitializeStageRenderTargets()
        {
            // Headless: no GraphicsDevice/RenderTargetManager.
        }
    }

    /// <summary>
    /// A stub face for the prompt's own fonts: real enough for face selection
    /// (no fallback flag, every character covered) without a SpriteFont.
    /// </summary>
    private static IFont StubFont()
    {
        var font = new Mock<IFont>();
        font.SetupGet(f => f.IsDefaultFontFallback).Returns(false);
        font.SetupGet(f => f.LineSpacing).Returns(12f);
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
        return font.Object;
    }

    /// <summary>Gates for the Recent and Bookmarks loads the tests set per phase.</summary>
    private sealed class ReloadGate
    {
        public TaskCompletionSource? Hold;
        public bool Fail;
    }

    /// <summary>Records warnings, so tests can see what the stage reports.</summary>
    private sealed class RecordingLoggerFactory : Microsoft.Extensions.Logging.ILoggerFactory
    {
        public List<string> Warnings { get; } = new();

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new Recorder(Warnings);
        public void AddProvider(Microsoft.Extensions.Logging.ILoggerProvider provider) { }
        public void Dispose() { }

        private sealed class Recorder(List<string> warnings) : Microsoft.Extensions.Logging.ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) =>
                logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;
            public void Log<TState>(
                Microsoft.Extensions.Logging.LogLevel logLevel,
                Microsoft.Extensions.Logging.EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                    warnings.Add(formatter(state, exception));
            }
        }
    }

    /// <summary>
    /// The stage with its real UI and tabs over a real scanned library, driven by real
    /// input, activated headlessly. <paramref name="fontResolver"/> answers the prompt
    /// faces' 2-arg LoadFont (null resolver: every face loads as a stub); it decides
    /// which faces a test's stage can acquire.
    /// </summary>
    private sealed class Screen : IDisposable
    {
        public Screen(
            SongLibrary library,
            ReloadGate? gate = null,
            Func<ISound?, ISoundInstance?>? createPreviewInstance = null,
            Func<int, int>? randomCandidateIndex = null,
            RecordingLoggerFactory? loggerFactory = null,
            Func<string, int, IFont?>? fontResolver = null,
            IBackgroundAssetLoader? assetLoader = null,
            Func<SongListNode, SongDeletionPlan, Task<SongLibraryDeleteResult>>? deleteSongAsync = null,
            Func<MouseState>? mouseStateProvider = null)
        {
            Library = library;
            var keyboard = new ScriptedKeyboardStateProvider();
            Keyboard = keyboard;
            Input = InputManagerTestFactory.CreateIsolatedRealInputManager(
                out var configManager, new SimulatedMidiDeviceBackend(), keyboard.GetState);
            ConfigManager = configManager;
            Input.PadCommandResolver = lane => DrumPadSystemKeys.GetCommand(StageType.SongSelect, lane);
            for (int lane = 0; lane < 10; lane++)
                Input.KeyBindings.BindButton($"MIDI.{60 + lane}", lane);

            Game = new Mock<IStageGame>();
            Game.Setup(g => g.InputManager).Returns(Input);
            Game.Setup(g => g.ConfigManager).Returns(ConfigManager);
            Game.Setup(g => g.SongLibrary).Returns(Library);
            Game.Setup(g => g.ResourceManager).Returns(ResourceManager.Object);
            Microsoft.Extensions.Logging.ILoggerFactory stageLoggerFactory = loggerFactory
                ?? (Microsoft.Extensions.Logging.ILoggerFactory)Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
            Game.Setup(g => g.LoggerFactory).Returns(stageLoggerFactory);
            Game.Setup(g => g.MapMouseToVirtual(It.IsAny<Point>())).Returns<Point>(p => p);
            Game.Setup(g => g.CanPerformStageTransition()).Returns(true);
            Game.Setup(g => g.GetTextInputSource()).Returns(new FakeTextInputSource());

            SongSelectionTabs? tabs = null;
            SongSelectionLibraryIntake? intake = null;
            SongSelectionStage? stageLocal = null;
            DeleteRuns = new DeleteRunnerProbe(deleteSongAsync ?? library.DeleteSongAsync);
            var loader = assetLoader ?? new ResourceManagerAssetLoader(() => ResourceManager.Object);
            stageLocal = new HeadlessSongSelectionStage(
                Game.Object,
                createPreviewInstance,
                (capturedIntake, getScope, logger) =>
                {
                    intake = capturedIntake;
                    return tabs = new SongSelectionTabs(
                        () => library, capturedIntake, getScope, logger,
                        LoadRecentRows(gate), LoadBookmarkRows(gate),
                        (_, _, _) => Task.CompletedTask);
                },
                loader,
                mouseStateProvider ?? (() => new MouseState()),
                randomCandidateIndex,
                DeleteRuns.Run,
                _deleteOverlays.Add,
                () => OnlineList);
            Stage = stageLocal;
            Tabs = tabs!;
            Intake = intake!;
            Stage.StageManager = Stages.Object;
            ResourceManager.Setup(x => x.CurrentTheme).Returns(() => null!);
            // The prompt faces load through the 2-arg overload; the resolver decides
            // which of them this stage can acquire (null resolver: all, as stubs —
            // a resolver's null answer is honored, the face really failed).
            ResourceManager.Setup(x => x.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
                .Returns<string, int>((family, size) => fontResolver == null ? StubFont() : fontResolver(family, size));

            Stage.Activate();
            Settle();
        }

        public Mock<IStageGame> Game { get; }
        public Mock<IResourceManager> ResourceManager { get; } = new();
        public SongLibrary Library { get; }
        public InputManager Input { get; }
        public ConfigManager ConfigManager { get; }
        public ScriptedKeyboardStateProvider Keyboard { get; }
        public Mock<IStageManager> Stages { get; } = new();
        public SongSelectionStage Stage { get; }
        public SongSelectionTabs Tabs { get; }
        public SongSelectionLibraryIntake Intake { get; }
        public DeleteRunnerProbe DeleteRuns { get; }
        public OnlineSongList? OnlineList { get; set; }
        private readonly List<ConfirmPrompt> _deleteOverlays = new();
        public SongListDisplay Display => GetPrivateField<SongListDisplay>(Stage, "_songListDisplay")!;
        public SongSearchFilterModal Search => GetPrivateField<SongSearchFilterModal>(Stage, "_searchFilterModal")!;
        public QuickSettingsPopup QuickSettings => GetPrivateField<QuickSettingsPopup>(Stage, "_quickSettingsPopup")!;

        public ConfirmPrompt? DeletePrompt => _deleteOverlays.LastOrDefault(
            overlay => overlay.IsOpen && !overlay.HasSingleButton);
        public ConfirmPrompt? ErrorBox => _deleteOverlays.LastOrDefault(
            overlay => overlay.IsOpen && overlay.HasSingleButton);
        public ChartAuthorWindow? AuthorWindow => GetPrivateField<ChartAuthorWindow>(Stage, "_authorWindow");

        public string?[] Titles => Display.CurrentList.Select(row => row.Title).ToArray();
        public SongListNode? Selected => Display.SelectedSong;
        public int Difficulty => GetPrivateField<int>(Stage, "_currentDifficulty");
        public SongChart? ShownChart => Selected.GetCurrentDifficultyChart(Difficulty);
        public GameTelemetrySnapshot Telemetry
        {
            get
            {
                var snapshot = new GameTelemetrySnapshot();
                Stage.PopulateTelemetry(snapshot);
                return snapshot;
            }
        }

        private Func<Task<List<SongListNode>>> LoadRecentRows(ReloadGate? gate) => async () =>
        {
            if (gate?.Hold != null)
                await gate.Hold.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (gate?.Fail == true)
                throw new InvalidOperationException("reload failed");
            return await Library.Queries.GetRecentlyPlayedNodesAsync();
        };

        private Func<Task<List<SongListNode>>> LoadBookmarkRows(ReloadGate? gate) => async () =>
        {
            if (gate?.Hold != null)
                await gate.Hold.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (gate?.Fail == true)
                throw new InvalidOperationException("reload failed");
            return await Library.Queries.GetBookmarkedNodesAsync();
        };

        public void Frame()
        {
            Input.Update(0.016);
            Stage.Update(0.016);
            Display.Update(0.016);
        }

        public void Settle()
        {
            for (int frame = 0; frame < 100; frame++)
                Frame();
            Assert.True(Display.IsScrollComplete);
        }

        /// <summary>The keys that are down from this frame on.</summary>
        public void Hold(params Keys[] keys)
        {
            Keyboard.SetState(new KeyboardState(keys));
            Frame();
        }

        public void Tap(Keys key)
        {
            Hold(key);
            Hold();
        }

        public void Hit(int lane)
        {
            Assert.True(Input.InjectMidiNote(60 + lane, 100, isPressed: true));
            Frame();
        }

        public void Click(Point point)
        {
            Assert.True(Input.InjectMouseClick(point.X, point.Y));
            Frame();
        }

        public void Go(SongSelectionTab tab)
        {
            InvokePrivateMethod(Stage, "SwitchToTab", tab);
            Settle();
        }

        public void Select(string title)
        {
            Display.SelectedIndex = Array.IndexOf(Titles, title);
            Assert.Equal(title, Selected!.Title);
        }

        /// <summary>Selects the Recent row whose title starts with the song title
        /// (the tab labels rows with their play speed).</summary>
        public void SelectRecent(string title)
        {
            Display.SelectedIndex = Array.FindIndex(Titles, row => row != null && row.StartsWith(title, StringComparison.Ordinal));
            Assert.StartsWith(title, Selected!.Title);
        }

        public bool HasRow(string title) =>
            Titles.Any(row => row != null && row.StartsWith(title, StringComparison.Ordinal));

        /// <summary>Opens the first folder whose children contain the title.</summary>
        public void OpenFolderWith(string title)
        {
            Display.SelectedIndex = Display.CurrentList.FindIndex(
                node => node.Children is { } children && children.Any(song => song.Title == title));
            Tap(Keys.Enter);
            Settle();
        }

        /// <summary>Confirms the delete prompt with a click on the DELETE button.</summary>
        public void ConfirmDelete()
        {
            Assert.NotNull(DeletePrompt);
            Click(ConfirmPrompt.ConfirmButton.Center);
        }

        /// <summary>Opens the delete prompt on the row with the given title (a Recent
        /// row's title carries its play speed after the song title).</summary>
        public void OpenDeletePrompt(string title)
        {
            int index = Array.IndexOf(Titles, title);
            if (index < 0)
                index = Array.FindIndex(Titles, row => row != null && row.StartsWith(title, StringComparison.Ordinal));
            Display.SelectedIndex = index;
            Assert.StartsWith(title, Selected!.Title);
            Tap(Keys.Delete);
            Assert.NotNull(DeletePrompt);
        }

        /// <summary>Runs the first update after the finished delete reaches the runner boundary.</summary>
        public void WaitForDeleteTakenIn()
        {
            Task<SongLibraryDeleteResult>? task = null;
            Assert.True(System.Threading.SpinWait.SpinUntil(
                () => (task = DeleteRuns.LastTask) != null, TimeSpan.FromSeconds(10)));
            Assert.True(System.Threading.SpinWait.SpinUntil(
                () => task!.IsCompleted, TimeSpan.FromSeconds(10)));
            Frame();
        }

        /// <summary>
        /// Loads the real corner tabs against stubbed textures, so clicks reach the
        /// production hit test (TryLoad runs headless; only drawing needs real art).
        /// </summary>
        public void InstallCornerTabs()
        {
            ITexture icon = new Mock<ITexture>().Object;
            ResourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out icon)).Returns(true);
            var tabs = SongSelectionCornerTabs.TryLoad(ResourceManager.Object, hasListHeader: true);
            Assert.NotNull(tabs);
            SetPrivateField(Stage, "_cornerTabs", tabs);
        }

        public void WaitFor(Func<bool> condition) => Assert.True(
            System.Threading.SpinWait.SpinUntil(() =>
            {
                Frame();
                return condition();
            }, TimeSpan.FromSeconds(10)));

        public bool StartedAnyPlay => Stages.Invocations
            .SelectMany(call => call.Arguments)
            .OfType<SongPlayRequest>()
            .Any();

        public string? StartedTitle => Stages.Invocations
            .SelectMany(call => call.Arguments)
            .OfType<SongPlayRequest>()
            .LastOrDefault()?.Song.Title;

        public void Dispose()
        {
            // Deactivates (releasing the stage's fonts, sounds and UI) when still active,
            // then drains pending bookmark writes; the input manager last.
            Stage.Dispose();
            Input.Dispose();
        }
    }

    // ---------- Latest songs rows for one local song ----------

    private static OnlineSong OnlineSongFor(string id, string title, string chartPath, int day)
    {
        long bytes = new FileInfo(chartPath).Length;
        return new OnlineSong(
            id, title, "List Artist", "approvedtx", new DateOnly(2026, 12, day), 120, 60, bytes,
            hasImage: false, hasPreview: false,
            new[] { new OnlineChart("MASTER", 500, bytes, new int[10]) });
    }

    [Fact]
    public async Task LatestSongs_TwoRowsForOneLocalSong_ShouldBothBeBlockedAndSecondStaySelectedAfterDelete()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        File.WriteAllBytes(P("Solo", "preview.wav"), Array.Empty<byte>());
        using var library = await ScannedLibraryAsync();
        var chartPath = P("Solo", "a.dtx");
        var list = new OnlineSongList(new[]
        {
            OnlineSongFor("list-one", "List One", chartPath, day: 2),
            OnlineSongFor("list-two", "List Two", chartPath, day: 1)
        });
        var confirmed = new TaskCompletionSource<SongDeletionPlan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<SongLibraryDeleteResult> DeleteHeld(SongListNode song, SongDeletionPlan plan)
        {
            confirmed.TrySetResult(plan);
            return DeleteAfterGate();
            async Task<SongLibraryDeleteResult> DeleteAfterGate()
            {
                await gate.Task.ConfigureAwait(false);
                return await library.DeleteSongAsync(song, plan).ConfigureAwait(false);
            }
        }

        var probe = new PreviewProbe();
        using var screen = new Screen(
            library, createPreviewInstance: probe.CreateInstance, assetLoader: probe.Loader,
            deleteSongAsync: DeleteHeld);
        screen.OnlineList = list;
        screen.Frame();
        Assert.True(screen.Tabs.LatestSongsAvailable);
        screen.Go(SongSelectionTab.LatestSongs);
        Assert.Equal(2, screen.Titles.Length);
        screen.Display.SelectedIndex = 1;
        Assert.Equal("list-two", screen.Selected!.OnlineSong!.Id);

        screen.Settle();
        screen.Tap(Keys.Delete);
        Assert.NotNull(screen.DeletePrompt);
        screen.ConfirmDelete();
        await confirmed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        screen.Settle();
        var requestsWhileBlocked = probe.Loader.SoundRequests.Count;
        int stageChanges = screen.Stages.Invocations.Count(
            call => call.Method.Name == nameof(IStageManager.ChangeStage));

        // Moving between the two rows of the deleting song: neither starts nor plays a preview.
        screen.Display.SelectedIndex = 0;
        screen.Frame();
        screen.Settle();
        Assert.Equal(requestsWhileBlocked, probe.Loader.SoundRequests.Count);
        Assert.False(screen.StartedAnyPlay);
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
        Assert.Equal(stageChanges, screen.Stages.Invocations.Count(
            call => call.Method.Name == nameof(IStageManager.ChangeStage)));

        screen.Display.SelectedIndex = 1;
        screen.Frame();
        screen.Settle();
        Assert.Equal(requestsWhileBlocked, probe.Loader.SoundRequests.Count);
        Assert.False(screen.StartedAnyPlay);
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
        Assert.Equal(stageChanges, screen.Stages.Invocations.Count(
            call => call.Method.Name == nameof(IStageManager.ChangeStage)));

        gate.SetResult();
        screen.WaitFor(() => screen.Selected?.Title == "List Two");
        Assert.Equal("list-two", screen.Selected!.OnlineSong!.Id);
        Assert.Equal(1, screen.Display.SelectedIndex);
        Assert.Equal(new[] { "List One", "List Two" }, screen.Titles);
        Assert.False(screen.Telemetry.SelectedSongDownloaded);
        Assert.Equal(2, screen.Telemetry.LatestSongCount);
        Assert.Null(screen.ErrorBox);
        Assert.False(screen.StartedAnyPlay);
    }

    [Fact]
    public async Task LatestSongs_FailedDeleteOfTheSelectedSong_ShouldBringItsPreviewBack()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        File.WriteAllBytes(P("Solo", "preview.wav"), Array.Empty<byte>());
        using var library = await ScannedLibraryAsync(createSongDeletion: roots => new SongDeletion(
            roots, null, deleteFile: _ => throw new InvalidOperationException("still playing")));
        var chartPath = P("Solo", "a.dtx");
        var list = new OnlineSongList(new[]
        {
            OnlineSongFor("list-one", "List One", chartPath, day: 2),
            OnlineSongFor("list-two", "List Two", chartPath, day: 1)
        });
        var probe = new PreviewProbe();
        using var screen = new Screen(
            library, createPreviewInstance: probe.CreateInstance, assetLoader: probe.Loader);
        screen.OnlineList = list;
        screen.Frame();
        screen.Go(SongSelectionTab.LatestSongs);
        var initialRequests = probe.Loader.SoundRequests.Count;
        screen.Display.SelectedIndex = 1;
        screen.Frame();
        screen.WaitFor(() => probe.Loader.SoundRequests.Count > initialRequests);
        probe.CompleteSound(probe.Loader.SoundRequests.Count - 1);
        Assert.Single(probe.Instances);
        var requestsBefore = probe.Loader.SoundRequests.Count;

        screen.Tap(Keys.Delete);
        Assert.NotNull(screen.DeletePrompt);
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();

        screen.WaitFor(() => probe.Loader.SoundRequests.Count > requestsBefore);
        probe.CompleteSound(probe.Loader.SoundRequests.Count - 1);
        Assert.Equal(2, probe.Instances.Count);
        Assert.Equal("list-two", screen.Selected!.OnlineSong!.Id);
        Assert.True(screen.Telemetry.SelectedSongDownloaded);
    }

    /// <summary>The private start gate for the selected row, without any overlay policy.</summary>
    private static bool CanStartSelectedSong(Screen screen)
    {
        object[] args = { screen.Selected!, null! };
        var result = InvokePrivateMethod(screen.Stage, "CanStartSongSelection", args);
        Assert.NotNull(result);
        return (bool)result;
    }

    /// <summary>A library scanned over the songs root, with optional seams.</summary>
    private async Task<SongLibrary> ScannedLibraryAsync(
        string? bundledSongsRoot = null,
        Func<string[], SongDeletion>? createSongDeletion = null,
        Func<string[], Task<SongDatabaseHierarchy?>>? prepareHierarchyFromDatabaseOnceAsync = null)
    {
        var library = new SongLibrary(
            new SongDatabase(_dbPath),
            bundledSongsRoot: bundledSongsRoot,
            createSongDeletion: createSongDeletion,
            prepareHierarchyFromDatabaseOnceAsync: prepareHierarchyFromDatabaseOnceAsync);
        Assert.True(await library.InitializeAsync(purgeDatabaseFirst: true));
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        return library;
    }

    private static List<SongListNode> ScoreNodes(IReadOnlyList<SongListNode> roots)
    {
        var result = new List<SongListNode>();
        void Walk(IEnumerable<SongListNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Type == NodeType.Score)
                    result.Add(node);
                if (node.Children is { Count: > 0 })
                    Walk(node.Children);
            }
        }
        Walk(roots);
        return result;
    }

    private static int SongIdByTitle(SongLibrary library, string title)
    {
        using var context = library.Database.CreateContext();
        return context.Songs.Single(song => song.Title == title).Id;
    }

    private static async Task SeedPlayAsync(SongLibrary library, string chartPath, int score)
    {
        var chartId = ChartIdByPath(library, chartPath);
        await new SongScoreStore(library.Database)
            .UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, Summary(score));
    }

    private static int ChartIdByPath(SongLibrary library, string path)
    {
        using var context = library.Database.CreateContext();
        var normalized = SongPathIdentity.Normalize(path);
        return context.SongCharts.Single(chart => chart.FilePath == normalized).Id;
    }

    private static PerformanceSummary Summary(int score) => new()
    {
        RunId = Guid.NewGuid(),
        PlaySpeedPercent = 100,
        Score = score,
        MaxCombo = 10,
        ClearFlag = true,
        PerfectCount = 10,
        TotalNotes = 10,
        PlayingSkill = 50.0,
        GameSkill = 50.0,
        ChartLevel = 50,
        CompletionReason = CompletionReason.SongComplete,
    };

    /// <summary>Stubs preview sounds: any path "loads", and instances report playing.</summary>
    private static Mock<ISoundInstance> StubPreviewSounds(Mock<IResourceManager> resourceManager)
    {
        var sound = new Mock<ISound>();
        var instance = new Mock<ISoundInstance>();
        instance.SetupGet(x => x.State).Returns(SoundState.Playing);
        sound.Setup(x => x.CreateInstance()).Returns(instance.Object);
        ISound? outSound = sound.Object;
        resourceManager.Setup(x => x.TryLoadSound(It.IsAny<string>(), out outSound)).Returns(true);
        return instance;
    }

    /// <summary>
    /// The constructor-owned preview seams for stage tests: the asset loader records
    /// ordinary preview requests for the test to complete, and every created playback
    /// instance is an observable collaborator instead of the stage's private controller.
    /// </summary>
    private sealed class PreviewProbe
    {
        public FakeBackgroundAssetLoader Loader { get; } = new();
        public List<Mock<ISoundInstance>> Instances { get; } = new();

        public ISoundInstance? CreateInstance(ISound? sound)
        {
            var instance = new Mock<ISoundInstance>();
            instance.SetupGet(x => x.State).Returns(SoundState.Playing);
            Instances.Add(instance);
            return instance.Object;
        }

        public Mock<ISound> NewSound()
        {
            var sound = new Mock<ISound>();
            sound.SetupGet(x => x.Duration).Returns(TimeSpan.FromSeconds(1));
            return sound;
        }

        public Mock<ISound> CompleteSound(int requestIndex)
        {
            var sound = NewSound();
            Assert.True(Loader.SoundRequests[requestIndex].Complete(sound.Object));
            return sound;
        }
    }

    // ---------- Opening: the six tabs, a filtered list, level-folder counts ----------

    [Fact]
    public async Task Delete_OnASongInEveryTabAndInAFilteredList_ShouldOpenThePrompt()
    {
        WriteChart("SongA", "500", P("Pack", "a.dtx"));
        WriteChart("SongA", "600", P("Pack", "b.dtx"));
        WriteChart("SongA", "700", P("Pack", "c.dtx"));
        WriteChart("SongB", "500", P("Pack", "d.dtx"));
        WriteChart("SongC", "500", P("Other", "e.dtx"));
        using var library = await ScannedLibraryAsync();
        await SeedPlayAsync(library, P("Pack", "a.dtx"), 100000);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongA"), true);
        using var screen = new Screen(library);

        foreach (var tab in SongSelectionTabs.TabsWithoutLatestSongs)
        {
            screen.Go(tab);
            if (tab is SongSelectionTab.RecentPlays or SongSelectionTab.Bookmarks)
                screen.WaitFor(() => screen.HasRow("SongA"));
            else if (tab != SongSelectionTab.AllSongs)
                screen.OpenFolderWith("SongA");
            if (tab == SongSelectionTab.RecentPlays)
                screen.SelectRecent("SongA");
            else
                screen.Select("SongA");
            screen.Tap(Keys.Delete);
            Assert.NotNull(screen.DeletePrompt);
            Assert.Equal(SongDeletePrompt.Title, screen.DeletePrompt!.Title);
            screen.Tap(Keys.Escape);
            Assert.Null(screen.DeletePrompt);
        }

        // A filtered list on All Songs.
        screen.Go(SongSelectionTab.AllSongs);
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "SongA" });
        screen.Settle();
        Assert.Equal(new[] { "SongA" }, screen.Titles);
        screen.OpenDeletePrompt("SongA");
        Assert.NotNull(screen.DeletePrompt);
    }

    [Fact]
    public async Task Delete_FromALevelFolderShowingOneChart_ShouldCountTheWholeSong()
    {
        WriteChart("SongA", "500", P("Pack", "a.dtx"));
        WriteChart("SongA", "600", P("Pack", "b.dtx"));
        WriteChart("SongA", "700", P("Pack", "c.dtx"));
        WriteChart("SongB", "500", P("Other", "d.dtx"));
        using var library = await ScannedLibraryAsync();
        var (deleteSongAsync, confirmedPlan, completion) = ControlledDelete();
        using var screen = new Screen(library, deleteSongAsync: deleteSongAsync);

        screen.Go(SongSelectionTab.ByLevel);
        screen.OpenFolderWith("SongA");
        screen.Select("SongA");
        // The level folder's row knows only this one chart.
        Assert.Single(screen.Selected!.ExistingCharts!);

        screen.Tap(Keys.Delete);
        Assert.NotNull(screen.DeletePrompt);
        screen.ConfirmDelete();

        var plan = await confirmedPlan.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(3, plan.ChartCount);
        completion.SetResult(new SongLibraryDeleteResult(
            SongLibraryDeleteStatus.Executed,
            SongDeletionOutcome.Deleted,
            FileName: null,
            ListRefreshed: true,
            HierarchyVersionBeforeRebuild: screen.Intake.AppliedSnapshot!.HierarchyVersion));
        screen.WaitForDeleteTakenIn();
    }

    // ---------- Nothing happens ----------

    [Fact]
    public async Task Delete_OnAFolderOnBackOrRandom_ShouldDoNothing()
    {
        WriteChart("SongA", "500", P("Pack", "a.dtx"));
        WriteChart("SongB", "500", P("Pack", "b.dtx"));
        WriteBoxDef(P("Pack", "box.def"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);

        // The folder at the top of All Songs.
        screen.Select("Pack");
        screen.Tap(Keys.Delete);
        Assert.Null(screen.DeletePrompt);

        // Inside the folder: the Back row, then the Random row.
        screen.Tap(Keys.Enter);
        screen.Settle();
        screen.Select("..");
        screen.Tap(Keys.Delete);
        Assert.Null(screen.DeletePrompt);
        screen.Select("Random Select");
        screen.Tap(Keys.Delete);
        Assert.Null(screen.DeletePrompt);

        Assert.True(File.Exists(P("Pack", "a.dtx")));
    }

    [Fact]
    public async Task Delete_OnAProtectedSong_ShouldDoNothing()
    {
        // The whole songs root acts as the bundled songs folder: nothing inside is offered.
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync(bundledSongsRoot: SongsRoot);
        using var screen = new Screen(library);

        screen.Select("SongA");
        screen.Tap(Keys.Delete);

        Assert.Null(screen.DeletePrompt);
        Assert.Equal(0, screen.DeleteRuns.Count);
    }

    [Fact]
    public async Task Delete_BeforeTheLibraryIsThere_ShouldDoNothing()
    {
        // An uninitialized library: the scan never ran, so no snapshot is applied.
        using var library = new SongLibrary(new SongDatabase(_dbPath));
        Assert.True(await library.InitializeAsync(purgeDatabaseFirst: true));
        using var screen = new Screen(library);
        Assert.Empty(screen.Titles);

        screen.Tap(Keys.Delete);

        Assert.Null(screen.DeletePrompt);
    }

    [Fact]
    public async Task Delete_WhileTheListScrolls_ShouldDoNothing()
    {
        WriteChart("Alpha", "500", "Alpha", "a.dtx");
        WriteChart("Beta", "500", "Beta", "b.dtx");
        WriteChart("Gamma", "500", "Gamma", "c.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);

        screen.Hold(Keys.Down, Keys.Delete);
        Assert.Null(screen.DeletePrompt);
        screen.Hold();
        screen.Settle();
        Assert.Equal("Beta", screen.Selected!.Title);
        Assert.Null(screen.DeletePrompt);
    }

    [Fact]
    public async Task Delete_InTheSameUpdateAsATabSwitch_ShouldDoNothing()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);

        screen.Hold(Keys.Tab, Keys.Delete);
        Assert.Null(screen.DeletePrompt);
        screen.Hold();
        screen.Settle();

        // The tab switch itself went through; Delete did not open on the new tab's rows.
        Assert.Null(screen.DeletePrompt);
        Assert.Equal(SongSelectionTab.RecentPlays, screen.Tabs.ActiveTab);
    }

    [Theory]
    [InlineData("search")]
    [InlineData("quick")]
    [InlineData("guide")]
    [InlineData("author")]
    public async Task Delete_UnderAnotherOverlay_ShouldDoNothing(string overlay)
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.Select("SongA");
        if (overlay == "search")
            screen.Search.Open(SongFilterCriteria.Default);
        else if (overlay == "guide")
            SetPrivateField(screen.Stage, "_guideOpen", true);
        else if (overlay == "author")
        {
            screen.Settle();
            screen.Tap(Keys.E);
            Assert.NotNull(screen.AuthorWindow);
        }
        else
            screen.QuickSettings.Open(QuickSettingsPopup.CreateItems(screen.ConfigManager, () => false));

        screen.Tap(Keys.Delete);

        Assert.Null(screen.DeletePrompt);
    }

    [Fact]
    public async Task Delete_WhileARemoveRuns_ShouldDoNothingOnAnyRow()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        var (create, entered, release) = GatedDeletion("a.dtx");
        using var library = await ScannedLibraryAsync(createSongDeletion: create);
        using var screen = new Screen(library);
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, screen.DeleteRuns.Count);

        screen.Select("SongB");
        screen.Tap(Keys.Delete);

        Assert.Null(screen.DeletePrompt);
        release.TrySetResult();
        screen.WaitForDeleteTakenIn();
    }

    [Fact]
    public async Task Dispose_WithARunningDelete_ShouldWaitForItToFinish()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        var (deleteSongAsync, confirmedPlan, completion) = ControlledDelete();
        using var screen = new Screen(library, deleteSongAsync: deleteSongAsync);
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await confirmedPlan.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var disposal = Task.Run(() => screen.Dispose());
        await Task.Delay(150);
        Assert.False(disposal.IsCompleted);

        completion.SetResult(new SongLibraryDeleteResult(
            SongLibraryDeleteStatus.Executed,
            SongDeletionOutcome.Deleted,
            FileName: null,
            ListRefreshed: true,
            HierarchyVersionBeforeRebuild: 1));
        await disposal.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Delete_WithASystemCommand_ShouldOnlyDoThat()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.Input.AddKeyMapping(Keys.Delete, InputCommandType.MoveDown);

        screen.Tap(Keys.Delete);
        screen.Settle();

        Assert.Null(screen.DeletePrompt);
        Assert.Equal("SongB", screen.Selected!.Title);
    }

    // ---------- The prompt: nothing changes behind it ----------

    [Fact]
    public async Task WhileThePromptIsOpen_KeysAndPadsShouldChangeNothingBehindIt()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        WriteChart("SongC", "500", "Third", "c.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.Select("SongB");
        screen.Tap(Keys.Delete);
        var prompt = screen.DeletePrompt;

        foreach (var key in new[]
        {
            Keys.A, Keys.B, Keys.E, Keys.S, Keys.Tab, Keys.F2, Keys.H, Keys.OemQuestion, Keys.Back,
        })
        {
            screen.Tap(key);
        }
        for (int lane = 0; lane < 10; lane++)
            screen.Hit(lane);

        Assert.Same(prompt, screen.DeletePrompt);
        Assert.True(screen.DeletePrompt!.IsOpen);
        Assert.Equal("SongB", screen.Selected!.Title);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        Assert.False(screen.Search.IsOpen);
        Assert.True(File.Exists(P("Solo", "a.dtx")));
    }

    [Fact]
    public async Task AClickOnACornerTabWhileThePromptIsOpen_ShouldCancelItAndChangeNothingBehindIt()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.InstallCornerTabs();
        screen.Select("SongB");
        screen.Tap(Keys.Delete);
        Assert.NotNull(screen.DeletePrompt);

        // A click on the Recent tab — through the production corner-tab hit test — is
        // outside the prompt: it cancels the prompt and does not reach the tab.
        var tabPoint = new Point((int)SongSelectionUILayout.CornerTabs.RecentCentreX, 46);
        screen.Click(tabPoint);

        Assert.Null(screen.DeletePrompt);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        Assert.Equal("SongB", screen.Selected!.Title);
        Assert.Equal(0, screen.DeleteRuns.Count);
        Assert.True(File.Exists(P("Solo", "a.dtx")));

        // The same point is really a tab: without the prompt it switches.
        screen.Click(tabPoint);
        Assert.Equal(SongSelectionTab.RecentPlays, screen.Tabs.ActiveTab);
    }

    [Fact]
    public async Task AfterThePromptCloses_EarlierInputShouldHaveNoEffect()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        WriteChart("SongC", "500", "Third", "c.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.Select("SongB");
        screen.Tap(Keys.Delete);

        // The arrow is held through closing; Escape itself is the Back command.
        screen.Hold(Keys.Down);
        screen.Hold(Keys.Down, Keys.Escape);
        for (int frame = 0; frame < 60; frame++)
            screen.Frame();

        Assert.Null(screen.DeletePrompt);
        Assert.Equal("SongB", screen.Selected!.Title);
        Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        Assert.False(screen.Display.IsScrolling);
        Assert.Empty(screen.Stages.Invocations);
        screen.Hold();

        // A floor tom before the prompt and one after it are no double hit.
        SetPrivateField(screen.Stage, "_lastDoubleHitPadLane", FloorTom);
        SetPrivateField(screen.Stage, "_lastDoubleHitPadTime", GetPrivateField<double>(screen.Stage, "_elapsedTime"));
        screen.Tap(Keys.Delete);
        Assert.NotNull(screen.DeletePrompt);
        screen.Tap(Keys.Escape);
        screen.Hit(FloorTom);
        Assert.False(screen.Search.IsOpen);
        Assert.Equal(SongSelectionTab.RecentPlays, screen.Tabs.ActiveTab);
    }

    [Theory]
    [InlineData("cancelButton")]
    [InlineData("escape")]
    [InlineData("outside")]
    public async Task Cancellation_ShouldDeleteNothing(string how)
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.OpenDeletePrompt("SongA");

        if (how == "cancelButton")
            screen.Click(ConfirmPrompt.CancelButton.Center);
        else if (how == "outside")
            screen.Click(new Point(640, 60));
        else
            screen.Tap(Keys.Escape);

        Assert.Null(screen.DeletePrompt);
        Assert.Equal(0, screen.DeleteRuns.Count);
        Assert.True(File.Exists(P("Solo", "a.dtx")));
    }

    // ---------- Starting the delete: preview and prepared chart ----------

    [Fact]
    public async Task ConfirmingAPlayingPreview_ShouldStopIt()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync();
        var probe = new PreviewProbe();
        using var screen = new Screen(library,
            createPreviewInstance: probe.CreateInstance,
            assetLoader: probe.Loader);
        var activatedRequests = probe.Loader.SoundRequests.Count;
        screen.Select("SongB");
        screen.Select("SongA");
        screen.WaitFor(() => probe.Loader.SoundRequests.Count > activatedRequests);
        var sound = probe.CompleteSound(probe.Loader.SoundRequests.Count - 1);
        var instance = Assert.Single(probe.Instances);
        instance.Verify(x => x.Play(), Times.Once);

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        instance.Verify(x => x.Stop(), Times.Once);
        instance.Verify(x => x.Dispose(), Times.Once);
        sound.Verify(x => x.RemoveReference(), Times.Once);
        screen.WaitForDeleteTakenIn();
    }

    [Fact]
    public async Task ConfirmingWhileAPreviewIsStillLoading_ShouldNeverStartIt()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync();
        var probe = new PreviewProbe();
        using var screen = new Screen(library,
            createPreviewInstance: probe.CreateInstance,
            assetLoader: probe.Loader);
        var activatedRequests = probe.Loader.SoundRequests.Count;
        // Let the ordinary rest wait submit the decode, then confirm while it is in flight.
        screen.Select("SongB");
        screen.Select("SongA");
        screen.WaitFor(() => probe.Loader.SoundRequests.Count > activatedRequests);
        var requestIndex = probe.Loader.SoundRequests.Count - 1;
        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        Assert.False(probe.Loader.SoundRequests[requestIndex].Complete(probe.NewSound().Object));
        for (int frame = 0; frame < 120; frame++)
            screen.Frame();

        Assert.Equal(requestIndex + 1, probe.Loader.SoundRequests.Count);
        Assert.Empty(probe.Instances);
        screen.WaitForDeleteTakenIn();
    }

    [Fact]
    public async Task Confirming_ShouldClearThePreparedChart()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync();
        // A play gives the chart its difficulty slot, so it can be prepared.
        await SeedPlayAsync(library, P("Solo", "a.dtx"), 50000);
        // The prepare path checks the preview file on disk; the load itself is stubbed.
        File.WriteAllBytes(P("Solo", "preview.wav"), Array.Empty<byte>());
        using var screen = new Screen(library);
        StubPreviewSounds(screen.ResourceManager);
        var (prepared, error) = InvokePrivateMethod<(bool, string?)>(
            screen.Stage, "PrepareVideoChart", P("Solo", "a.dtx"));
        Assert.True(prepared, error);
        Assert.NotNull(screen.Telemetry.PreparedChartIdentity);

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();

        Assert.Null(screen.Telemetry.PreparedChartIdentity);
        screen.WaitForDeleteTakenIn();
    }

    // ---------- While the delete runs ----------

    [Fact]
    public async Task DuringTheDelete_TheSongCannotStartOrPreview_AndOtherSongsStart()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        var (create, entered, release) = GatedDeletion("a.dtx");
        using var library = await ScannedLibraryAsync(createSongDeletion: create);
        // Random candidates walk the list in order: [SongA, SongB] — always SongA.
        var probe = new PreviewProbe();
        using var screen = new Screen(library,
            randomCandidateIndex: _ => 0,
            createPreviewInstance: probe.CreateInstance,
            assetLoader: probe.Loader);
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var requestsBeforeBlockedSelection = probe.Loader.SoundRequests.Count;

        // Enter does not start it, Random does not start it, and its preview does not load.
        screen.Select("SongA");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
        screen.Select("Random Select"); // the gate's song is picked
        screen.Settle();
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
        Assert.Null(screen.StartedTitle);
        screen.Settle();
        screen.Select("SongA");
        screen.Settle();
        Assert.Equal(requestsBeforeBlockedSelection, probe.Loader.SoundRequests.Count);

        // Other songs start as usual.
        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.Equal("SongB", screen.StartedTitle);

        release.TrySetResult();
        screen.WaitForDeleteTakenIn();

        // Whatever the reconcile's timing in the update the delete ends in, the song
        // itself never started; its limits hold until the new library is shown.
        Assert.Equal("SongB", screen.StartedTitle);
        screen.WaitFor(() => !screen.Titles.Contains("SongA"));
    }

    [Fact]
    public async Task LeavingSongSelectDuringTheDelete_ItFinishes_AndTheSongIsGoneOnReturn_WithAnError()
    {
        // The chart file goes; the empty folder delete fails: the song is gone from the
        // list and the delete reports the folder it could not remove.
        WriteChart("SongA", "500", "Solo", "a.dtx");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var library = await ScannedLibraryAsync(createSongDeletion: roots => new SongDeletion(
            roots, null,
            deleteFile: path =>
            {
                if (path.EndsWith("a.dtx", StringComparison.Ordinal))
                {
                    entered.TrySetResult();
                    release.Task.Wait(TimeSpan.FromSeconds(10));
                }
                File.Delete(path);
            },
            deleteEmptyDirectory: _ => throw new IOException("folder in use")));
        using var screen = new Screen(library);
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        screen.Stage.Deactivate();
        release.TrySetResult();
        var deleteTask = screen.DeleteRuns.LastTask;
        Assert.NotNull(deleteTask);
        Assert.True(System.Threading.SpinWait.SpinUntil(
            () => deleteTask.IsCompleted, TimeSpan.FromSeconds(10)));

        screen.Stage.Activate();
        screen.WaitFor(() => !screen.Titles.Contains("SongA"));
        Assert.False(File.Exists(P("Solo", "a.dtx")));

        // The error shows on the next visit, once no other overlay is open.
        screen.WaitFor(() => screen.ErrorBox != null);
        Assert.Equal(SongDeletePrompt.ErrorTitle, screen.ErrorBox!.Title);
        // The error names the file, not its path (spec section 5).
        Assert.Equal(SongDeletePrompt.FileErrorText("Solo"), screen.ErrorBox.Message);
        Assert.True(screen.ErrorBox.HasSingleButton);

        // Any answer closes it.
        screen.Tap(Keys.Enter);
        Assert.Null(screen.ErrorBox);
    }

    // ---------- The list could not be refreshed ----------

    [Fact]
    public async Task TheListCouldNotBeRefreshed_TheSongCannotStartOrPreviewUntilANewLibraryArrives()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteDtx("SongB", "500", preview: "preview.wav", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync(
            prepareHierarchyFromDatabaseOnceAsync: _ => Task.FromResult<SongDatabaseHierarchy?>(null));
        // Random candidates walk the list in order: [SongA, SongB] — always SongB.
        var probe = new PreviewProbe();
        using var screen = new Screen(library,
            randomCandidateIndex: count => count - 1,
            createPreviewInstance: probe.CreateInstance,
            assetLoader: probe.Loader);
        screen.OpenDeletePrompt("SongB");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();

        // The list was not refreshed: the song is still on it and blocked, and the
        // error says so. The files went (nothing gated them), so the message keeps
        // that removal fact (finding 10).
        Assert.Contains("SongB", screen.Titles);
        Assert.NotNull(screen.ErrorBox);
        Assert.Equal(SongDeletePrompt.RefreshErrorTitle, screen.ErrorBox!.Title);
        Assert.Equal(SongDeletePrompt.ListNotRefreshedText, screen.ErrorBox.Message);
        Assert.DoesNotContain(SongDeletePrompt.ListShowsWhatIsLeft, screen.ErrorBox.Message);
        screen.Tap(Keys.Enter); // close the error box
        Assert.Null(screen.ErrorBox);

        // Move to the unrestricted song first so selecting the blocked one is a real
        // selection change; it must not submit another ordinary preview request.
        screen.Select("SongA");
        screen.Settle();
        var requestsBeforeBlockedSelection = probe.Loader.SoundRequests.Count;
        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
        screen.Settle();
        Assert.Equal(requestsBeforeBlockedSelection, probe.Loader.SoundRequests.Count);
        screen.Select("Random Select"); // the gate's song is picked
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
        Assert.Null(screen.StartedTitle);

        // Other songs start.
        screen.Select("SongA");
        screen.Tap(Keys.Enter);
        Assert.Equal("SongA", screen.StartedTitle);

        // A new library arrives (a scan from Config would): the limits end with it.
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        screen.WaitFor(() => !screen.Titles.Contains("SongB"));
    }

    [Fact]
    public async Task TheErrorWaitsForAnOpenSearchAndFilterWindow()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        var (create, entered, release) = GatedDeletion("a.dtx");
        // The gated file's delete throws once released: the delete fails and pends an error.
        using var library = new SongLibrary(
            new SongDatabase(_dbPath),
            createSongDeletion: roots => new SongDeletion(roots, null, deleteFile: path =>
            {
                if (path.EndsWith("a.dtx", StringComparison.Ordinal))
                {
                    entered.TrySetResult();
                    release.Task.Wait(TimeSpan.FromSeconds(10));
                    throw new IOException("in use");
                }
                File.Delete(path);
            }));
        Assert.True(await library.InitializeAsync(purgeDatabaseFirst: true));
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        using var screen = new Screen(library);

        // The player confirms the delete and opens Search & Filter while it runs.
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        screen.Tap(Keys.Back);
        Assert.True(screen.Search.IsOpen);

        release.TrySetResult();
        screen.WaitForDeleteTakenIn();

        // The error waits: the box does not show while the window is open.
        Assert.Null(screen.ErrorBox);

        screen.Tap(Keys.Escape);
        Assert.False(screen.Search.IsOpen);
        screen.WaitFor(() => screen.ErrorBox != null);
        Assert.Equal(SongDeletePrompt.ErrorTitle, screen.ErrorBox!.Title);
        // The error names the file, not its path (spec section 5).
        Assert.Equal(SongDeletePrompt.FileErrorText("a.dtx"), screen.ErrorBox.Message);
        screen.Tap(Keys.Enter);
        Assert.Null(screen.ErrorBox);
    }

    [Theory]
    [InlineData(HiHat)]
    [InlineData(LeftPedal)]
    [InlineData(Snare)]
    [InlineData(BassDrum)]
    [InlineData(FloorTom)]
    public async Task TheErrorBox_ARawPadHitWithoutAMenuCommand_ShouldCloseIt(int lane)
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        var (screen, box) = await ScreenWithFilesChangedErrorBox(library);
        using (screen)
        {
            screen.Hit(lane);

            Assert.False(box.IsOpen);
            Assert.Null(screen.ErrorBox);
            // Even the floor tom does not switch tabs behind the box.
            Assert.Equal(SongSelectionTab.AllSongs, screen.Tabs.ActiveTab);
        }
    }

    [Fact]
    public async Task TheErrorBox_ARawPadHitAndEnterInOneUpdate_ShouldOnlyCloseIt()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        var (screen, box) = await ScreenWithFilesChangedErrorBox(library);
        using (screen)
        {
            // InputManager raises the lane before it queues the keyboard edge in the same
            // update; the modal must still swallow that Enter rather than start the song.
            screen.Keyboard.SetState(new KeyboardState(Keys.Enter));
            Assert.True(screen.Input.InjectMidiNote(60 + Snare, 100, isPressed: true));
            screen.Frame();

            Assert.False(box.IsOpen);
            Assert.Null(screen.ErrorBox);
            Assert.False(screen.StartedAnyPlay);
        }
    }

    [Theory]
    [InlineData(HiHat)]
    [InlineData(FloorTom)]
    public async Task TheDeletePrompt_ARawPadHit_ShouldStayOpenAndDeleteNothing(int lane)
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.OpenDeletePrompt("SongA");

        screen.Hit(lane);

        Assert.NotNull(screen.DeletePrompt);
        Assert.True(screen.DeletePrompt!.IsOpen);
        Assert.Equal(0, screen.DeleteRuns.Count);
        Assert.True(File.Exists(P("Solo", "a.dtx")));
    }

    // ---------- The library is busy ----------

    [Fact]
    public async Task Delete_WhileAScanHoldsTheSlot_ShouldNotOpenThePrompt()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scansStarted = 0;
        SongLibrary library = null!;
        library = new SongLibrary(
            new SongDatabase(_dbPath),
            buildEnumerationBatchAsync: (paths, progress, token) =>
            {
                scansStarted++;
                if (scansStarted == 1)
                    return library.BuildEnumerationBatchAsync(paths, progress, token);
                entered.TrySetResult();
                return release.Task.ContinueWith(
                    _ => library.BuildEnumerationBatchAsync(paths, progress, token),
                    TaskScheduler.Default).Unwrap();
            });
        using var libraryDisposal = library;
        Assert.True(await library.InitializeAsync(purgeDatabaseFirst: true));
        var setupScan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, setupScan.Outcome);

        using var screen = new Screen(library);

        // A scan from Config holds the slot: the library is loading, so nothing
        // opens (spec section 5). The execution-time busy check stays underneath.
        var scanTask = library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        screen.Select("SongA");
        screen.Tap(Keys.Delete);

        Assert.Null(screen.DeletePrompt);
        Assert.Equal(0, screen.DeleteRuns.Count);
        Assert.True(File.Exists(P("Solo", "a.dtx")));

        release.TrySetResult();
        var scan = await scanTask;
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        screen.WaitFor(() => screen.Titles.Contains("SongA"));
    }

    [Fact]
    public async Task ConfirmingWhileAScanStartedAfterThePromptOpened_ShouldDeleteNothingAndReportBusy()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scansStarted = 0;
        SongLibrary library = null!;
        library = new SongLibrary(
            new SongDatabase(_dbPath),
            buildEnumerationBatchAsync: (paths, progress, token) =>
            {
                scansStarted++;
                if (scansStarted == 1)
                    return library.BuildEnumerationBatchAsync(paths, progress, token);
                entered.TrySetResult();
                return release.Task.ContinueWith(
                    _ => library.BuildEnumerationBatchAsync(paths, progress, token),
                    TaskScheduler.Default).Unwrap();
            });
        using var libraryDisposal = library;
        Assert.True(await library.InitializeAsync(purgeDatabaseFirst: true));
        var setupScan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, setupScan.Outcome);

        var logs = new RecordingLoggerFactory();
        using var screen = new Screen(library, loggerFactory: logs);

        // The prompt opens while the library is idle; the scan starts after it.
        screen.OpenDeletePrompt("SongA");
        var scanTask = library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        screen.ConfirmDelete();

        // Nothing was deleted, no box says the files changed, and the stage reported
        // the busy answer instead of dropping it (spec section 3).
        screen.WaitForDeleteTakenIn();
        Assert.True(File.Exists(P("Solo", "a.dtx")));
        Assert.Null(screen.ErrorBox);
        Assert.Contains(logs.Warnings, message => message.Contains("busy", StringComparison.OrdinalIgnoreCase));

        release.TrySetResult();
        var scan = await scanTask;
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        screen.WaitFor(() => screen.Titles.Contains("SongA"));
    }

    // ---------- A partly deleted song on Recent and Bookmarks ----------

    [Fact]
    public async Task APartlyDeletedSong_OnRecentAndBookmarks_WithTheReloadHeldAndThenFailed()
    {
        WriteChart("SongA", "500", P("Mix", "a.dtx"));
        WriteChart("SongA", "600", P("Mix", "b.dtx"));
        WriteChart("SongB", "500", P("Mix", "c.dtx"));
        // a.dtx goes, b.dtx fails and stays: the song is only partly deleted.
        var deletion = new SongDeletion(
            new[] { SongPathIdentity.Normalize(SongsRoot) }, null,
            deleteFile: path =>
            {
                if (path.EndsWith("b.dtx", StringComparison.Ordinal))
                    throw new InvalidOperationException("still playing");
                File.Delete(path);
            });
        using var library = await ScannedLibraryAsync(createSongDeletion: _ => deletion);
        await SeedPlayAsync(library, P("Mix", "a.dtx"), 100000);
        await SeedPlayAsync(library, P("Mix", "b.dtx"), 90000);
        await SeedPlayAsync(library, P("Mix", "c.dtx"), 80000);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongA"), true);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongB"), true);

        var gate = new ReloadGate();
        using var screen = new Screen(library, gate);
        screen.Go(SongSelectionTab.RecentPlays);
        screen.WaitFor(() => screen.Tabs.RecentPlayNodes?.Count == 2);

        gate.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();

        // The song's old rows leave both tabs before the new rows arrive, even though
        // the reload is still held: the caches lose them at once, the displayed list
        // with the pending tab refresh.
        Assert.DoesNotContain(screen.Tabs.RecentPlayNodes!, node => node.Title!.StartsWith("SongA", StringComparison.Ordinal));
        Assert.DoesNotContain(screen.Tabs.BookmarkNodes!, node => node.Title == "SongA");
        screen.WaitFor(() => !screen.Titles.Any(row => row!.StartsWith("SongA", StringComparison.Ordinal)));
        // What is on screen is SongB's row only.
        Assert.Equal(1, screen.Titles.Count(row => row != null && row.StartsWith("SongB", StringComparison.Ordinal)));

        // All Songs still has the rest of the song: only the chart that is left.
        screen.Go(SongSelectionTab.AllSongs);
        Assert.Contains("SongA", screen.Titles);
        screen.Select("SongA");
        Assert.Equal(1, screen.Selected!.AvailableDifficulties);
        Assert.Equal(
            SongPathIdentity.Normalize(P("Mix", "b.dtx")),
            screen.Selected.ExistingCharts!.Single().FilePath);

        // The held reload fails: the old rows stay gone.
        gate.Fail = true;
        gate.Hold.TrySetResult();
        screen.WaitFor(() => screen.Tabs.RecentPlaysLoadFailed);
        Assert.DoesNotContain(screen.Tabs.RecentPlayNodes!, node => node.Title!.StartsWith("SongA", StringComparison.Ordinal));

        // A good reload brings what is left back, on both tabs.
        gate.Fail = false;
        gate.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.Go(SongSelectionTab.RecentPlays);
        gate.Hold.TrySetResult();
        screen.WaitFor(() =>
        {
            var node = screen.Tabs.RecentPlayNodes?.FirstOrDefault(n => n.Title!.StartsWith("SongA", StringComparison.Ordinal));
            if (node == null)
                return false;
            var charts = node.DatabaseSong!.Charts.Select(c => c.FilePath).ToArray();
            Assert.Equal(new[] { SongPathIdentity.Normalize(P("Mix", "b.dtx")) }, charts);
            return true;
        });
        screen.Go(SongSelectionTab.Bookmarks);
        screen.WaitFor(() => screen.Tabs.BookmarkNodes!.Any(node => node.Title == "SongA"));
        Assert.Equal(
            new[] { SongPathIdentity.Normalize(P("Mix", "b.dtx")) },
            screen.Tabs.BookmarkNodes!.Single(node => node.Title == "SongA").DatabaseSong!.Charts
                .Select(chart => chart.FilePath));
    }

    [Fact]
    public async Task APartlyDeletedSong_StaysBlockedUntilTheRefreshedHierarchyIsApplied()
    {
        WriteChart("SongA", "500", P("Mix", "a.dtx"));
        WriteChart("SongA", "600", P("Mix", "b.dtx"));
        // a.dtx goes, b.dtx fails and stays: the rebuilt library still offers the song.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletion = new SongDeletion(
            new[] { SongPathIdentity.Normalize(SongsRoot) }, null,
            deleteFile: path =>
            {
                entered.TrySetResult();
                release.Task.Wait(TimeSpan.FromSeconds(10));
                if (path.EndsWith("b.dtx", StringComparison.Ordinal))
                    throw new InvalidOperationException("still playing");
                File.Delete(path);
            });
        using var library = await ScannedLibraryAsync(createSongDeletion: _ => deletion);
        var screenRef = new Screen?[1];
        var finishInsideUpdate = false;
        using var screen = new Screen(library, mouseStateProvider: () =>
        {
            if (!finishInsideUpdate)
                return new MouseState();
            finishInsideUpdate = false;
            release.TrySetResult();
            var deleteTask = screenRef[0]!.DeleteRuns.LastTask;
            Assert.NotNull(deleteTask);
            Assert.True(System.Threading.SpinWait.SpinUntil(
                () => deleteTask.IsCompleted, TimeSpan.FromSeconds(10)));
            return new MouseState();
        });
        screenRef[0] = screen;
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Finish the worker inside input sampling: this update's publication drain has
        // already passed, while its end-of-update harvest still sees the completed delete.
        finishInsideUpdate = true;
        screen.Frame();

        Assert.False(CanStartSelectedSong(screen));

        // The next update drains the publication and reconciles it. The surviving chart
        // may start again then; the restriction must not wait for the whole song to vanish.
        screen.WaitFor(() => screen.ErrorBox != null);
        Assert.True(CanStartSelectedSong(screen));
        Assert.Equal(
            SongPathIdentity.Normalize(P("Mix", "b.dtx")),
            screen.Selected!.ExistingCharts!.Single().FilePath);
    }

    // ---------- The cursor ----------

    [Fact]
    public async Task Cursor_AMiddleSong_ShouldHandTheCursorToTheNextOne()
    {
        WriteChart("Alpha", "500", "Alpha", "a.dtx");
        WriteChart("Beta", "500", "Beta", "b.dtx");
        WriteChart("Gamma", "500", "Gamma", "c.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("Beta");
        screen.ConfirmDelete();

        screen.WaitFor(() => !screen.Titles.Contains("Beta"));
        Assert.Equal(new[] { "Alpha", "Gamma", "Random Select" }, screen.Titles);
        Assert.Equal("Gamma", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TheLastSongBeforeRandom_ShouldHandTheCursorToTheOneBefore()
    {
        WriteChart("Alpha", "500", "Alpha", "a.dtx");
        WriteChart("Beta", "500", "Beta", "b.dtx");
        WriteChart("Gamma", "500", "Gamma", "c.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("Gamma");
        screen.ConfirmDelete();

        screen.WaitFor(() => !screen.Titles.Contains("Gamma"));
        Assert.Equal(new[] { "Alpha", "Beta", "Random Select" }, screen.Titles);
        Assert.Equal("Beta", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TheOnlySongOfALevelFolder_ShouldOpenTheListOutsideOnTheFoldersNeighbour()
    {
        WriteChart("SongA", "500", P("Pack", "a.dtx"));
        WriteChart("SongB", "700", P("Other", "b.dtx"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.Go(SongSelectionTab.ByLevel);
        screen.OpenFolderWith("SongA");
        screen.Select("SongA");

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        // The level folder is gone; the list shows the top again and the cursor sits on
        // the neighbour of the folder that left.
        screen.WaitFor(() => !screen.Titles.Contains("SongA") && !screen.Titles.Contains("Level 5.00 – 5.99"));
        Assert.Equal(new[] { "Level 7.00 – 7.49", "Random Select" }, screen.Titles);
        Assert.Equal("Level 7.00 – 7.49", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_InAnArtistFolderThatSurvives_TheCursorKeepsItsNeighbour()
    {
        WriteChart("SongA", "500", P("Pack", "a.dtx"));
        WriteChart("SongB", "700", P("Other", "b.dtx"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.Go(SongSelectionTab.ByArtist);
        screen.OpenFolderWith("SongA");
        screen.Select("SongA");

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        // The artist folder survives with SongB in it: the cursor hands over to the
        // next row that is still there.
        screen.WaitFor(() => !screen.Titles.Contains("SongA"));
        Assert.Equal(new[] { "..", "SongB", "Random Select" }, screen.Titles);
        Assert.Equal("SongB", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TheOnlySongOfABox_ShouldOpenTheListOnTheNeighbourOfTheBox()
    {
        WriteChart("SongA", "500", P("Pack", "a.dtx"));
        WriteChart("SongB", "500", P("Other", "b.dtx"));
        WriteBoxDef(P("Pack", "box.def"));
        WriteBoxDef(P("Other", "box.def"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.OpenFolderWith("SongA"); // opens Pack
        screen.Select("SongA");

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        // The box kept its folder (it is a box folder), but with no songs left it is
        // gone from the list; the cursor lands on the neighbour of the open box.
        screen.WaitFor(() => !screen.Titles.Contains("SongA") && !screen.Titles.Contains("Pack"));
        Assert.Equal(new[] { "Other", "Random Select" }, screen.Titles);
        Assert.Equal("Other", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TwoNestedBoxesThatBothEndUpEmpty_ShouldLeadToTheNeighbourOfTheOuterOne()
    {
        WriteChart("SongZ", "500", P("Pack", "Inner", "z.dtx"));
        WriteChart("SongW", "500", P("Lone", "w.dtx"));
        WriteBoxDef(P("Pack", "box.def"));
        WriteBoxDef(P("Pack", "Inner", "box.def"));
        WriteBoxDef(P("Lone", "box.def"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.OpenFolderWith("Inner"); // opens Pack
        screen.OpenFolderWith("SongZ"); // opens Inner
        screen.Select("SongZ");

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        // Inner and Pack both end up empty and leave the list; the cursor moves to the
        // neighbour of the OUTER box.
        screen.WaitFor(() => !screen.Titles.Contains("SongZ") && !screen.Titles.Contains("Pack"));
        Assert.Equal(new[] { "Lone", "Random Select" }, screen.Titles);
        Assert.Equal("Lone", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TheOnlySongOfAMiddleFolder_ShouldOpenTheListOnTheFoldersNeighbour()
    {
        WriteChart("SongInAlpha", "500", "Alpha", "a.dtx");
        WriteChart("SongInMid", "500", "Mid", "m.dtx");
        WriteChart("SongInOmega", "500", "Omega", "o.dtx");
        WriteBoxDef(P("Alpha", "box.def"));
        WriteBoxDef(P("Mid", "box.def"));
        WriteBoxDef(P("Omega", "box.def"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.OpenFolderWith("SongInMid"); // opens Mid
        screen.Select("SongInMid");

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        // Mid's folder is gone and was not the first row: the cursor sits on its
        // neighbour Omega, not on the first row of the rebuilt list.
        screen.WaitFor(() => !screen.Titles.Contains("SongInMid") && !screen.Titles.Contains("Mid"));
        Assert.Equal(new[] { "Alpha", "Omega", "Random Select" }, screen.Titles);
        Assert.Equal("Omega", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TwoNestedBoxesNotFirst_ShouldLeadToTheNeighbourOfTheOuterOne()
    {
        WriteChart("SongZ", "500", P("Pack", "Inner", "z.dtx"));
        WriteChart("SongW", "500", P("Lone", "w.dtx"));
        WriteChart("SongS", "500", P("Sigma", "s.dtx"));
        WriteBoxDef(P("Pack", "box.def"));
        WriteBoxDef(P("Pack", "Inner", "box.def"));
        WriteBoxDef(P("Lone", "box.def"));
        WriteBoxDef(P("Sigma", "box.def"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.OpenFolderWith("Inner"); // opens Pack
        screen.OpenFolderWith("SongZ"); // opens Inner
        screen.Select("SongZ");

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        // Inner and Pack both end up empty and leave the list; Pack was not the first
        // row, so the cursor lands on its neighbour Sigma, not on the first row.
        screen.WaitFor(() => !screen.Titles.Contains("SongZ") && !screen.Titles.Contains("Pack"));
        Assert.Equal(new[] { "Lone", "Sigma", "Random Select" }, screen.Titles);
        Assert.Equal("Sigma", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TheOnlySongOfAnArtist_ShouldOpenTheListOnTheFoldersNeighbour()
    {
        WriteArtistChart("SongA", "500", "Alpha Artist", "Alpha", "a.dtx");
        WriteArtistChart("SongM", "500", "Mid Artist", "Mid", "m.dtx");
        WriteArtistChart("SongZ", "500", "Zeta Artist", "Omega", "z.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        screen.Go(SongSelectionTab.ByArtist);
        screen.OpenFolderWith("SongM"); // opens Mid Artist
        screen.Select("SongM");

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        // Mid Artist's folder is gone and was not the first row: the cursor sits on
        // its neighbour Zeta Artist, not on the first row of the rebuilt list.
        screen.WaitFor(() => !screen.Titles.Contains("..") && screen.Titles.Contains("Zeta Artist"));
        Assert.Equal(new[] { "Alpha Artist", "Zeta Artist", "Random Select" }, screen.Titles);
        Assert.Equal("Zeta Artist", screen.Selected!.Title);
    }

    [Fact]
    public async Task Cursor_TheLastSongOfTheLibrary_ShouldLeaveAnEmptyList()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        Assert.Equal(new[] { "SongA", "Random Select" }, screen.Titles);

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();

        screen.WaitFor(() => !screen.Titles.Contains("SongA"));
        Assert.Empty(screen.Titles);
        Assert.Null(screen.Selected);
        Assert.False(File.Exists(P("Solo", "a.dtx")));
    }

    [Fact]
    public async Task Cursor_InAFilteredList_ShouldHandTheCursorToItsNeighbour()
    {
        WriteChart("Alpha", "500", "Alpha", "a.dtx");
        WriteChart("Beta", "500", "Beta", "b.dtx");
        WriteChart("Gamma", "500", "Gamma", "c.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);
        InvokePrivateMethod(screen.Stage, "OnFilterApplied", screen.Stage,
            SongFilterCriteria.Default with { SearchQuery = "a" });
        screen.Settle();
        // A filtered list has no Random row.
        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, screen.Titles);

        screen.OpenDeletePrompt("Beta");
        screen.ConfirmDelete();

        screen.WaitFor(() => !screen.Titles.Contains("Beta"));
        Assert.Equal("Gamma", screen.Selected!.Title);
    }

    [Fact]
    public async Task PanelsAndPreview_ShouldFollowTheNewRow()
    {
        WriteDtx("Alpha", "500", preview: "a.wav", "Alpha", "a.dtx");
        WriteDtx("Beta", "500", preview: "b.wav", "Beta", "b.dtx");
        WriteDtx("Gamma", "500", preview: "c.wav", "Gamma", "c.dtx");
        File.WriteAllText(P("Alpha", "jacket.png"), "alpha jacket");
        File.WriteAllText(P("Beta", "jacket.png"), "beta jacket");
        var gammaJacket = P("Gamma", "jacket.png");
        File.WriteAllText(gammaJacket, "gamma jacket");
        using var library = await ScannedLibraryAsync();
        var assetLoader = new FakeBackgroundAssetLoader();
        using var screen = new Screen(library, assetLoader: assetLoader);

        screen.OpenDeletePrompt("Beta");
        screen.ConfirmDelete();

        screen.WaitFor(() => !screen.Titles.Contains("Beta"));
        Assert.Equal("Gamma", screen.Selected!.Title);
        Assert.Equal("Gamma", screen.Telemetry.SelectedSongTitle);
        // The jacket panel follows the row the cursor moved to: its asset request
        // resolves to Gamma's jacket through the constructor-injected loader.
        screen.WaitFor(() => assetLoader.TextureRequests.Any(
            request => string.Equals(request.ResolvePath(), gammaJacket, StringComparison.Ordinal)));
        // The preview followed the row the cursor moved to: its sound is what loads.
        screen.WaitFor(() => assetLoader.SoundRequests.Any(
            request => request.Path.EndsWith("c.wav", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ThePlayerMovesOnBeforeTheRefresh_TheNewRowStaysSelected()
    {
        WriteChart("Alpha", "500", "Alpha", "a.dtx");
        WriteChart("Beta", "500", "Beta", "b.dtx");
        WriteChart("Gamma", "500", "Gamma", "c.dtx");
        var (create, entered, release) = GatedDeletion("b.dtx");
        using var library = await ScannedLibraryAsync(createSongDeletion: create);
        using var screen = new Screen(library);
        screen.OpenDeletePrompt("Beta");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The player moves on while the delete runs.
        screen.Tap(Keys.Down);
        screen.Settle();
        Assert.Equal("Gamma", screen.Selected!.Title);

        release.TrySetResult();
        screen.WaitForDeleteTakenIn();
        screen.WaitFor(() => !screen.Titles.Contains("Beta"));

        Assert.Equal("Gamma", screen.Selected!.Title);
    }

    [Fact]
    public async Task Deleted_WhenTheAppliedSnapshotStillOffersTheSong_ShouldRestrictUntilANewerHierarchy()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        var (deleteSongAsync, confirmedPlan, completion) = ControlledDelete();
        using var screen = new Screen(library, deleteSongAsync: deleteSongAsync);
        var hierarchyVersion = screen.Intake.AppliedSnapshot!.HierarchyVersion;

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await confirmedPlan.Task.WaitAsync(TimeSpan.FromSeconds(10));
        completion.SetResult(new SongLibraryDeleteResult(
            SongLibraryDeleteStatus.Executed,
            SongDeletionOutcome.Deleted,
            FileName: null,
            ListRefreshed: true,
            HierarchyVersionBeforeRebuild: hierarchyVersion));
        screen.WaitForDeleteTakenIn();

        // The applied snapshot is still the pre-delete one, so the row cannot start.
        screen.Select("SongA");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);

        // Once this stage has a newer hierarchy, the same row may start again.
        var applied = screen.Intake.AppliedSnapshot!;
        screen.Intake.Install(new SongLibrarySnapshot(
            applied.Version + 1,
            applied.RootSongs,
            applied.ActiveRoots,
            applied.EnumeratedFileCount,
            applied.DiscoveredScoreCount,
            hierarchyVersion: applied.HierarchyVersion + 1));
        screen.Tap(Keys.Enter);
        Assert.Equal("SongA", screen.StartedTitle);
    }

    [Fact]
    public async Task Deleted_WhenNoSnapshotIsApplied_ShouldRestrictDespiteListRefreshed()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        var (deleteSongAsync, confirmedPlan, completion) = ControlledDelete();
        using var screen = new Screen(library, deleteSongAsync: deleteSongAsync);
        var hierarchyVersion = screen.Intake.AppliedSnapshot!.HierarchyVersion;

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await confirmedPlan.Task.WaitAsync(TimeSpan.FromSeconds(10));
        screen.Intake.Reset();
        completion.SetResult(new SongLibraryDeleteResult(
            SongLibraryDeleteStatus.Executed,
            SongDeletionOutcome.Deleted,
            FileName: null,
            ListRefreshed: true,
            HierarchyVersionBeforeRebuild: hierarchyVersion));
        screen.WaitForDeleteTakenIn();

        screen.Select("SongA");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
    }

    [Fact]
    public async Task Deleted_WhenANewerHierarchyWasAlreadyApplied_ShouldNotRestrictEvenWithoutARefresh()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        var (deleteSongAsync, confirmedPlan, completion) = ControlledDelete();
        using var screen = new Screen(library, deleteSongAsync: deleteSongAsync);
        var applied = screen.Intake.AppliedSnapshot!;
        var hierarchyVersion = applied.HierarchyVersion;

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await confirmedPlan.Task.WaitAsync(TimeSpan.FromSeconds(10));
        screen.Intake.Install(new SongLibrarySnapshot(
            applied.Version + 1,
            applied.RootSongs,
            applied.ActiveRoots,
            applied.EnumeratedFileCount,
            applied.DiscoveredScoreCount,
            hierarchyVersion: applied.HierarchyVersion + 2));
        completion.SetResult(new SongLibraryDeleteResult(
            SongLibraryDeleteStatus.Executed,
            SongDeletionOutcome.Deleted,
            FileName: null,
            ListRefreshed: false,
            HierarchyVersionBeforeRebuild: hierarchyVersion + 1));
        screen.WaitForDeleteTakenIn();

        screen.WaitFor(() => screen.ErrorBox != null);
        screen.Tap(Keys.Enter); // close the error box
        Assert.Null(screen.ErrorBox);
        screen.Tap(Keys.Enter);
        Assert.Equal("SongA", screen.StartedTitle);
    }

    [Fact]
    public async Task FailedDelete_WhenTheSongStaysSelected_ShouldRearmTheOrdinaryPreview()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        File.WriteAllBytes(P("Solo", "preview.wav"), Array.Empty<byte>());
        using var library = await ScannedLibraryAsync(createSongDeletion: roots => new SongDeletion(
            roots, null,
            deleteFile: _ => throw new InvalidOperationException("still playing")));
        var probe = new PreviewProbe();
        using var screen = new Screen(library,
            createPreviewInstance: probe.CreateInstance,
            assetLoader: probe.Loader);
        var activatedRequests = probe.Loader.SoundRequests.Count;
        screen.Select("SongB");
        screen.Select("SongA");
        screen.WaitFor(() => probe.Loader.SoundRequests.Count > activatedRequests);
        var firstRequestIndex = probe.Loader.SoundRequests.Count - 1;
        probe.CompleteSound(firstRequestIndex);
        var firstInstance = Assert.Single(probe.Instances);
        firstInstance.Verify(x => x.Play(), Times.Once);

        screen.Tap(Keys.Delete);
        screen.ConfirmDelete();

        firstInstance.Verify(x => x.Stop(), Times.Once);
        screen.WaitFor(() => probe.Loader.SoundRequests.Count > firstRequestIndex + 1);
        probe.CompleteSound(probe.Loader.SoundRequests.Count - 1);
        Assert.Equal(2, probe.Instances.Count);
        probe.Instances[1].Verify(x => x.Play(), Times.Once);
    }

    [Fact]
    public async Task FailedDelete_WhenAnotherSongIsSelected_ShouldNotRestartItsPreview()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteDtx("SongB", "500", preview: "preview.wav", "Other", "b.dtx");
        File.WriteAllBytes(P("Solo", "preview.wav"), Array.Empty<byte>());
        File.WriteAllBytes(P("Other", "preview.wav"), Array.Empty<byte>());
        using var library = await ScannedLibraryAsync();
        var (deleteSongAsync, confirmedPlan, completion) = ControlledDelete();
        var probe = new PreviewProbe();
        using var screen = new Screen(library,
            createPreviewInstance: probe.CreateInstance,
            assetLoader: probe.Loader,
            deleteSongAsync: deleteSongAsync);
        var activatedRequests = probe.Loader.SoundRequests.Count;

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await confirmedPlan.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // While SongA's delete runs, the player moves to SongB and its ordinary
        // preview owns the single preview voice.
        screen.Select("SongB");
        screen.WaitFor(() => probe.Loader.SoundRequests.Count > activatedRequests);
        probe.CompleteSound(probe.Loader.SoundRequests.Count - 1);
        var instance = Assert.Single(probe.Instances);
        instance.Verify(x => x.Play(), Times.Once);
        var requestCount = probe.Loader.SoundRequests.Count;

        completion.SetResult(new SongLibraryDeleteResult(
            SongLibraryDeleteStatus.Executed,
            SongDeletionOutcome.Failed,
            FileName: P("Solo", "a.dtx"),
            ListRefreshed: true,
            HierarchyVersionBeforeRebuild: screen.Intake.AppliedSnapshot!.HierarchyVersion));
        screen.WaitForDeleteTakenIn();
        screen.Settle();

        Assert.Equal(requestCount, probe.Loader.SoundRequests.Count);
        var onlyInstance = Assert.Single(probe.Instances);
        onlyInstance.Verify(x => x.Play(), Times.Once);
        onlyInstance.Verify(x => x.Stop(), Times.Never);
        onlyInstance.Verify(x => x.Dispose(), Times.Never);
    }

    // ---------- Final review fixes (part B) ----------

    [Fact]
    public async Task Cursor_ThePublicationDrainsBeforeTheHarvest_TheRecentCursorLandsOnTheNeighbour()
    {
        WriteChart("Alpha", "500", "Alpha", "a.dtx");
        WriteChart("Beta", "500", "Beta", "b.dtx");
        WriteChart("Gamma", "500", "Gamma", "c.dtx");
        using var library = await ScannedLibraryAsync();
        // Seeded Gamma first so the Recent ranking (latest play first) shows
        // [Alpha, Beta, Gamma] and Beta's neighbour is Gamma.
        await SeedPlayAsync(library, P("Gamma", "c.dtx"), 98000);
        await SeedPlayAsync(library, P("Beta", "b.dtx"), 99000);
        await SeedPlayAsync(library, P("Alpha", "a.dtx"), 100000);
        var gate = new ReloadGate();
        using var screen = new Screen(library, gate);
        screen.Go(SongSelectionTab.RecentPlays);
        screen.WaitFor(() => screen.Tabs.RecentPlayNodes?.Count == 3);
        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" },
            screen.Titles.Select(row => row!.Split('[')[0].Trim()).ToArray());

        // The reload is held, so the raw Recent cache keeps Beta while the delete's
        // rebuild publication drains: the rule must compare the rows the player sees,
        // not the raw cache (finding 5).
        gate.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.OpenDeletePrompt("Beta");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();
        screen.WaitFor(() => !screen.HasRow("Beta"));

        // The neighbour, not the first row.
        Assert.StartsWith("Gamma", screen.Selected!.Title);
    }

    [Fact]
    public async Task TwoFailedRebuilds_ShouldKeepBothSongsBlockedUntilAScanDropsThem()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync(
            prepareHierarchyFromDatabaseOnceAsync: _ => Task.FromResult<SongDatabaseHierarchy?>(null));
        using var screen = new Screen(library);

        // The first failed rebuild's restriction survives the second delete.
        screen.OpenDeletePrompt("SongB");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();
        screen.WaitFor(() => screen.ErrorBox != null);
        screen.Tap(Keys.Enter); // close the error box
        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();
        screen.WaitFor(() => screen.ErrorBox != null);
        screen.Tap(Keys.Enter); // close the error box

        screen.Select("SongA");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);
        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);

        // A successful hierarchy replacement without the songs resolves both.
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        screen.WaitFor(() => !screen.Titles.Contains("SongA") && !screen.Titles.Contains("SongB"));
    }

    [Fact]
    public async Task ScoreOnlyVersionIncreaseAndReactivation_ShouldNotClearTheRestrictionBeforeAHierarchyRebuild()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        // b.dtx survives: the delete fails, and the failed rebuild keeps the old tree.
        var deletion = new SongDeletion(
            new[] { SongPathIdentity.Normalize(SongsRoot) }, null,
            deleteFile: path =>
            {
                if (path.EndsWith("b.dtx", StringComparison.Ordinal))
                    throw new IOException("in use");
                File.Delete(path);
            });
        var failRebuild = true;
        SongLibrary? hierarchyLibrary = null;
        using var library = await ScannedLibraryAsync(
            createSongDeletion: _ => deletion,
            prepareHierarchyFromDatabaseOnceAsync: paths =>
                failRebuild
                    ? Task.FromResult<SongDatabaseHierarchy?>(null)
                    : hierarchyLibrary!.Hierarchy.PrepareHierarchyFromDatabaseOnceAsync(paths));
        hierarchyLibrary = library;
        using var screen = new Screen(library);
        screen.OpenDeletePrompt("SongB");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();
        screen.WaitFor(() => screen.ErrorBox != null);
        screen.Tap(Keys.Enter); // close the error box
        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);

        // A score saved meanwhile raises the library's publication version without a
        // hierarchy replacement. Reactivation applies that newer version, but it is
        // still the pre-delete tree and must not clear the restriction.
        var chartId = ChartIdByPath(library, P("Solo", "a.dtx"));
        var save = await library.Scores.UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, Summary(70000));
        Assert.True(save.IsSuccess, save.ErrorMessage);
        screen.Stage.Deactivate();
        screen.Stage.Activate();
        screen.Settle();
        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);

        // A successful hierarchy replacement is enough even when the surviving song
        // is still in it: the list now matches the disk, so the restriction ends.
        failRebuild = false;
        await library.RefreshSongListFromDatabaseAsync();
        var refreshedVersion = library.GetLibrarySnapshot().Version;
        var intake = screen.Intake;
        screen.WaitFor(() => intake.AppliedSnapshot?.Version >= refreshedVersion);
        screen.Settle();
        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.Equal("SongB", screen.StartedTitle);
    }

    [Fact]
    public async Task PreparingAPreparedChart_WhileItsDeleteRuns_ShouldRefuse()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        var (create, entered, release) = GatedDeletion("a.dtx");
        using var library = await ScannedLibraryAsync(createSongDeletion: create);
        await SeedPlayAsync(library, P("Solo", "a.dtx"), 50000);
        File.WriteAllBytes(P("Solo", "preview.wav"), Array.Empty<byte>());
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The delete is owed an update look: the prepared chart is refused (finding 7).
        var (prepared, error) = InvokePrivateMethod<(bool, string?)>(
            screen.Stage, "PrepareVideoChart", P("Solo", "a.dtx"));
        Assert.False(prepared);
        Assert.Contains("deleted", error, StringComparison.OrdinalIgnoreCase);
        Assert.Null(screen.Telemetry.PreparedChartIdentity);

        release.TrySetResult();
        screen.WaitForDeleteTakenIn();
    }

    [Fact]
    public async Task PreparingAPreparedChart_WithAnUnresolvedFailedRefresh_ShouldRefuse()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync(
            prepareHierarchyFromDatabaseOnceAsync: _ => Task.FromResult<SongDatabaseHierarchy?>(null));
        await SeedPlayAsync(library, P("Solo", "a.dtx"), 50000);
        File.WriteAllBytes(P("Solo", "preview.wav"), Array.Empty<byte>());
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();
        screen.Tap(Keys.Enter); // close the error box

        // The restriction of the unresolved failed refresh blocks preparation too.
        var (prepared, error) = InvokePrivateMethod<(bool, string?)>(
            screen.Stage, "PrepareVideoChart", P("Solo", "a.dtx"));
        Assert.False(prepared);
        Assert.Contains("deleted", error, StringComparison.OrdinalIgnoreCase);
        Assert.Null(screen.Telemetry.PreparedChartIdentity);
    }

    [Fact]
    public async Task FilesChanged_ShouldStillReloadTheTabs()
    {
        WriteChart("SongA", "500", P("Mix", "a.dtx"));
        WriteChart("SongA", "600", P("Mix", "b.dtx"));
        WriteChart("SongA", "700", P("Mix", "c.dtx"));
        WriteChart("SongB", "500", P("Other", "d.dtx"));
        using var library = await ScannedLibraryAsync();
        await SeedPlayAsync(library, P("Mix", "a.dtx"), 100000);
        await SeedPlayAsync(library, P("Mix", "c.dtx"), 99000);
        await SeedPlayAsync(library, P("Other", "d.dtx"), 98000);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongA"), true);
        var gate = new ReloadGate();
        using var screen = new Screen(library, gate);
        screen.Go(SongSelectionTab.RecentPlays);
        screen.WaitFor(() => screen.Tabs.RecentPlayNodes?.Count == 2);

        // The reload is held while the files change under the open prompt.
        gate.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.OpenDeletePrompt("SongA");
        File.Delete(P("Mix", "a.dtx"));
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();

        // FilesChanged: nothing was deleted by the game, the box says so, and the
        // tabs were still dropped and reloaded (finding 8): the stale cached row
        // with the now-missing difficulty leaves the tab while the reload waits.
        Assert.NotNull(screen.ErrorBox);
        Assert.Equal(SongDeletePrompt.FilesChangedText, screen.ErrorBox!.Message);
        screen.Tap(Keys.Enter); // close the error box
        screen.WaitFor(() => !screen.HasRow("SongA"));

        // The kept song still starts; SongA's row is gone so it cannot be played.
        screen.SelectRecent("SongB");
        screen.Tap(Keys.Enter);
        Assert.StartsWith("SongB", screen.StartedTitle);

        // The released reload brings the song back with its remaining charts only.
        gate.Hold.TrySetResult();
        screen.Go(SongSelectionTab.AllSongs);
        screen.WaitFor(() => screen.Titles.Contains("SongA"));
        screen.Select("SongA");
        Assert.Equal(2, screen.Selected!.AvailableDifficulties);
        Assert.DoesNotContain(screen.Selected.ExistingCharts!, chart => chart.FilePath == SongPathIdentity.Normalize(P("Mix", "a.dtx")));
    }

    [Fact]
    public async Task ReplacementAfterFilesChanged_ShouldNotBeAcceptedOnRetry()
    {
        var chart = P("Solo", "basic.dtx");
        WriteChart("SongA", "500", chart);
        WriteChart("SongB", "500", P("Other", "b.dtx"));
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("SongA");
        File.WriteAllText(chart, "#TITLE: Replacement\n#ARTIST: Someone else\n#BPM: 120\n#DLEVEL: 500\nlonger body");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();
        Assert.NotNull(screen.ErrorBox);
        Assert.Equal(SongDeletePrompt.FilesChangedText, screen.ErrorBox!.Message);
        screen.Tap(Keys.Enter); // close the error box

        // The database still carries SongA's scanned fingerprint. A retry must decline
        // the replacement instead of treating it as the new baseline under SongA's title.
        screen.Select("SongA");
        screen.Tap(Keys.Delete);

        Assert.Null(screen.DeletePrompt);
        screen.WaitFor(() => screen.ErrorBox != null);
        Assert.Equal(SongDeletePrompt.RescanRequiredText, screen.ErrorBox!.Message);
        Assert.True(File.Exists(chart));
    }

    [Fact]
    public async Task AFailedDelete_WithAFailedRebuild_ShouldSayNothingAboutDeletion()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        var deletion = new SongDeletion(
            new[] { SongPathIdentity.Normalize(SongsRoot) }, null,
            deleteFile: path =>
            {
                if (path.EndsWith("b.dtx", StringComparison.Ordinal))
                    throw new IOException("in use");
                File.Delete(path);
            });
        using var library = await ScannedLibraryAsync(
            createSongDeletion: _ => deletion,
            prepareHierarchyFromDatabaseOnceAsync: _ => Task.FromResult<SongDatabaseHierarchy?>(null));
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("SongB");
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();

        // The delete failed and the rebuild failed: the message claims no removal
        // (finding 10), and the song stays blocked until a newer hierarchy arrives.
        Assert.NotNull(screen.ErrorBox);
        Assert.Equal(SongDeletePrompt.ErrorTitle, screen.ErrorBox!.Title);
        Assert.Equal(SongDeletePrompt.RefreshFailedText, screen.ErrorBox.Message);
        screen.Tap(Keys.Enter); // close the error box
        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);

        // The other song still starts.
        screen.Select("SongA");
        screen.Tap(Keys.Enter);
        Assert.Equal("SongA", screen.StartedTitle);
    }

    [Fact]
    public async Task FailedRefresh_WhenAHierarchyRebuildLandsWhileAway_ShouldClearTheRestriction()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletion = new SongDeletion(
            new[] { SongPathIdentity.Normalize(SongsRoot) }, null,
            deleteFile: path =>
            {
                if (path.EndsWith("b.dtx", StringComparison.Ordinal))
                {
                    entered.TrySetResult();
                    release.Task.Wait(TimeSpan.FromSeconds(10));
                    throw new IOException("in use");
                }
                File.Delete(path);
            });
        var failRebuild = true;
        SongLibrary? hierarchyLibrary = null;
        using var library = await ScannedLibraryAsync(
            createSongDeletion: _ => deletion,
            prepareHierarchyFromDatabaseOnceAsync: paths =>
                failRebuild
                    ? Task.FromResult<SongDatabaseHierarchy?>(null)
                    : hierarchyLibrary!.Hierarchy.PrepareHierarchyFromDatabaseOnceAsync(paths));
        hierarchyLibrary = library;
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("SongB");
        screen.ConfirmDelete();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var deleteTask = screen.DeleteRuns.LastTask!;
        screen.Stage.Deactivate();
        release.TrySetResult();
        var result = await deleteTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SongDeletionOutcome.Failed, result.Outcome);

        // The player reloads from Config while song select is away. That successful
        // hierarchy lands before the stage's first harvest back in song select.
        failRebuild = false;
        await library.RefreshSongListFromDatabaseAsync();
        screen.Stage.Activate();
        screen.Settle();
        screen.WaitFor(() => screen.ErrorBox != null);
        screen.Tap(Keys.Enter); // close the error box

        screen.Select("SongB");
        screen.Tap(Keys.Enter);
        Assert.Equal("SongB", screen.StartedTitle);
    }

    [Fact]
    public async Task FilesChanged_WithAFailedRebuild_ShouldSayNothingAboutDeletion()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        using var library = await ScannedLibraryAsync(
            prepareHierarchyFromDatabaseOnceAsync: _ => Task.FromResult<SongDatabaseHierarchy?>(null));
        using var screen = new Screen(library);

        screen.OpenDeletePrompt("SongA");
        File.Delete(P("Solo", "a.dtx"));
        screen.ConfirmDelete();
        screen.WaitForDeleteTakenIn();

        // Nothing was deleted by the game and the rebuild failed: no removal claim.
        Assert.NotNull(screen.ErrorBox);
        Assert.Equal(SongDeletePrompt.RefreshFailedText, screen.ErrorBox!.Message);
    }

    [Fact]
    public async Task AThrowingRebuild_ShouldSurfaceTheErrorAndRestrictTheSong()
    {
        WriteDtx("SongA", "500", preview: "preview.wav", "Solo", "a.dtx");
        WriteChart("SongB", "500", "Other", "b.dtx");
        var logs = new RecordingLoggerFactory();
        using var library = await ScannedLibraryAsync(
            prepareHierarchyFromDatabaseOnceAsync: _ => throw new InvalidOperationException("database gone"));
        using var screen = new Screen(library, loggerFactory: logs);

        screen.OpenDeletePrompt("SongA");
        screen.ConfirmDelete();

        // The worker's unexpected exception surfaces through the error box and a
        // conservative restriction (finding 10).
        screen.WaitForDeleteTakenIn();
        screen.WaitFor(() => screen.ErrorBox != null);
        Assert.Equal(SongDeletePrompt.ErrorTitle, screen.ErrorBox!.Title);
        Assert.Equal(SongDeletePrompt.RefreshFailedText, screen.ErrorBox.Message);
        screen.Tap(Keys.Enter); // close the error box
        Assert.Contains(logs.Warnings, message => message.Contains("unexpectedly", StringComparison.OrdinalIgnoreCase));

        // The tree still shows the song; the restriction keeps it blocked.
        screen.Select("SongA");
        screen.Tap(Keys.Enter);
        Assert.False(screen.StartedAnyPlay);

        // A successful scan resolves the restriction.
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        screen.WaitFor(() => !screen.Titles.Contains("SongA"));
    }

    [Fact]
    public async Task Delete_WhenOnlyThePromptBodyFaceIsMissing_ShouldStillOpen()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library, fontResolver: (family, _) =>
            family == ConfirmPrompt.BodyFontFamily ? null : StubFont());

        // The serif fallback face is still there, so the essential body can be drawn.
        screen.OpenDeletePrompt("SongA");
        Assert.NotNull(screen.DeletePrompt);
    }

    [Fact]
    public async Task Delete_WhenNoPromptFaceLoads_ShouldFailClosed()
    {
        WriteChart("SongA", "500", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync();
        using var screen = new Screen(library, fontResolver: (_, _) => null);

        // Without a usable face for the body the destructive confirmation cannot be
        // presented, so no prompt is offered (finding 11).
        screen.Select("SongA");
        screen.Tap(Keys.Delete);
        Assert.Null(screen.DeletePrompt);
        Assert.True(File.Exists(P("Solo", "a.dtx")));
    }
}
