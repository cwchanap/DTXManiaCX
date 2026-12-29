#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Startup;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage;

/// <summary>
/// The startup stage on a CX Neon skin (DTXCX-88) through a real activation and deactivation
/// without a graphics device: the view opt-in and fallback, the texts it is given, and the
/// unchanged startup work and hand-over to Title.
/// </summary>
[Trait("Category", "Unit")]
public sealed class StartupStageNeonTests
{
    public static IEnumerable<object[]> EveryStartupFile() =>
        NeonSkinMock.StartupArtFiles().Select(path => new object[] { path });

    [Fact]
    public void Activate_OnNeonTheme_ShouldShowTheFirstStepBeforeAnyUpdateAndLoadNothingClassic()
    {
        using var screen = new Screen();

        screen.Stage.Activate();

        Assert.Equal("Loading sounds", screen.Content!.Status);
        Assert.Equal(1, screen.Content.Step);
        Assert.Null(screen.Field<ITexture>("_whitePixelResource"));
        Assert.Null(screen.Field<IFont>("_font"));
        Assert.Null(screen.Field<IFont>("_boldFont"));
        Assert.Empty(screen.Log);
    }

    [Fact]
    public void Activate_OnClassicTheme_ShouldUseClassicLayoutAndLogNothing()
    {
        using var screen = new Screen(neon: false);

        screen.Stage.Activate();

        screen.AssertClassic();
        Assert.Empty(screen.Log);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    [Theory]
    [MemberData(nameof(EveryStartupFile))]
    public void Activate_MissingArt_ShouldUseClassicLayoutWithOneLogLine(string missing)
    {
        using var screen = new Screen(new NeonSkinMock { Missing = missing });

        screen.Stage.Activate();

        screen.AssertClassicAfterOneLogLine(missing);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(13)]
    [InlineData(11)]
    public void Activate_MissingFont_ShouldUseClassicLayoutWithOneLogLine(int size)
    {
        using var screen = new Screen(new NeonSkinMock { MissingFont = ("SairaCondensed", size) });

        screen.Stage.Activate();

        screen.AssertClassicAfterOneLogLine($"SairaCondensed-{size}");
    }

    [Fact]
    public void Activate_FontLoadedAtAnotherSize_ShouldUseClassicLayoutWithOneLogLine()
    {
        using var screen = new Screen(new NeonSkinMock
        {
            FontSize = (family, size) => family == "SairaCondensed" && size == 13 ? 11 : size
        });

        screen.Stage.Activate();

        screen.AssertClassicAfterOneLogLine("SairaCondensed-13");
    }

    [Fact]
    public void Activate_LoaderThrows_ShouldUseClassicLayoutWithOneLogLine()
    {
        using var screen = new Screen(new NeonSkinMock { ThrowingTexture = TexturePath.NeonStartupDial });

        screen.Stage.Activate();

        screen.AssertClassicAfterOneLogLine("startup screen");
    }

    [Fact]
    public void Activate_DialOfAnotherSize_ShouldUseClassicLayoutWithOneLogLine()
    {
        var skin = new NeonSkinMock();
        skin.Sizes[TexturePath.NeonStartupDial] = new Point(868, 868);
        using var screen = new Screen(skin);

        screen.Stage.Activate();

        screen.AssertClassicAfterOneLogLine("is not 434x434");
    }

    [Fact]
    public void Draw_WhenTheViewFails_ShouldDrawClassicInTheSameFrame()
    {
        using var screen = new Screen();
        screen.Stage.Activate();

        // The stub batch has no device, so the view cannot begin a pass on it.
        screen.Stage.Draw(0.016);

        Assert.Equal(1, screen.Stage.ClassicFrames);
        Assert.Equal(0, screen.Stage.ClassicFramesBeforeClear);
        screen.Game.Verify(game => game.ReportStartupFrameRendered(), Times.Once);
        screen.AssertClassicAfterOneLogLine("startup screen");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fallback_WhenTheClassicLayoutFailsToo_ShouldHoldNothing(bool whileDrawing)
    {
        var skin = new NeonSkinMock();
        using var screen = new Screen(skin);
        screen.Stage.Activate();
        screen.Stage.BoldFontFails = true;
        skin.OnMeasureString = () => throw new InvalidOperationException("no metrics");

        Assert.Throws<IOException>(() =>
        {
            if (whileDrawing)
                screen.Stage.Draw(0.016);
            else
                screen.Stage.Update(0.016);
        });

        skin.AssertNothingHeld();
        screen.Stage.Deactivate();
        skin.AssertNothingHeld();
    }

    [Fact]
    public void Update_WhenTheViewFails_ShouldGoOnWithTheClassicLayout()
    {
        var skin = new NeonSkinMock();
        using var screen = new Screen(skin);
        screen.Stage.Activate();
        skin.OnMeasureString = () => throw new InvalidOperationException("no metrics");

        screen.Stage.Update(0.016);

        skin.OnMeasureString = null;
        screen.AssertClassicAfterOneLogLine("startup screen");
    }

    [Fact]
    public void Update_Scan_ShouldShowEveryStepAndRequestTitleOnce()
    {
        using var screen = new Screen();
        screen.Stage.NeedsScan = new TaskCompletionSource<bool>();
        screen.Stage.Scan = new TaskCompletionSource<SongEnumerationResult>();
        screen.Stage.Activate();
        screen.MarkFrameRendered();

        screen.UpdateUntil(content => content.Status == "Checking songs");
        screen.Stage.NeedsScan.SetResult(true);
        screen.UpdateUntil(content => content.Status == "Scanning songs");
        screen.Stage.Report(new EnumerationProgress
        {
            CurrentDirectory = Path.Combine("songs", "新世界のα"),
            CurrentFile = "extreme.dtx",
            DiscoveredSongs = 3818
        });
        screen.UpdateUntil(content => content.Folder == "新世界のα" && content.File == "extreme.dtx" && content.Charts == "3,818 charts");
        screen.Stage.Report(new EnumerationProgress { CurrentOperation = "Saving songs", DiscoveredSongs = 9 });
        screen.UpdateUntil(content => content.Status == "Saving songs" && content.Charts == "3,818 charts");
        screen.Stage.Scan.SetResult(Imported);
        screen.UpdateUntilTitle();

        Assert.Equal(
            new[]
            {
                "Loading sounds", "Checking settings", "Opening library", "Loading songs", "Loading scores",
                "Checking files", "Checking songs", "Scanning songs", "Saving songs", "Building playlists",
                "Saving library", "Ready"
            },
            screen.Statuses);
        screen.AssertTitleRequestedOnceAndLibraryReady();
        Assert.Empty(screen.Log);
    }

    [Fact]
    public void Update_NewFileInTheScan_ShouldFitOnlyTheTextsThatChanged()
    {
        using var screen = new Screen();
        screen.Stage.NeedsScan.SetResult(true);
        screen.Stage.Activate();
        screen.UpdateUntil(content => content.Status == "Scanning songs");
        var measured = new HashSet<string>();
        screen.Skin.OnMeasureText = text => measured.Add(text);

        screen.Stage.Report(new EnumerationProgress { CurrentFile = "extreme.dtx", DiscoveredSongs = 7 });
        screen.UpdateUntil(content => content.Charts == "7 charts");

        Assert.Equal(new[] { "7 charts", "extreme.dtx" }, measured.Order());
    }

    [Fact]
    public void Update_StoringReportInTheSameFrameAsTheLastFile_ShouldKeepThatFilesCount()
    {
        using var screen = new Screen();
        screen.Stage.NeedsScan.SetResult(true);
        screen.Stage.Activate();
        screen.UpdateUntil(content => content.Status == "Scanning songs");

        screen.Stage.Report(new EnumerationProgress { CurrentFile = "extreme.dtx", DiscoveredSongs = 6004 });
        screen.Stage.Report(new EnumerationProgress { CurrentOperation = "Matching charts" });
        screen.UpdateUntil(content => content.Status == "Matching charts");

        Assert.Equal("6,004 charts", screen.Content!.Charts);
    }

    [Fact]
    public void Update_SavedLibrary_ShouldSayItIsLoadingSavedSongs()
    {
        using var screen = new Screen();
        screen.Stage.NeedsScan.SetResult(false);
        screen.Stage.Saved = new TaskCompletionSource();
        screen.Stage.Activate();
        screen.MarkFrameRendered();

        screen.UpdateUntil(content => content.Status == "Loading saved songs");
        Assert.Equal(string.Empty, screen.Content!.File);
        Assert.Equal(string.Empty, screen.Content.Charts);
        screen.Stage.Saved.SetResult();
        screen.UpdateUntilTitle();

        Assert.DoesNotContain("Scanning songs", screen.Statuses);
        Assert.Equal(1, screen.Stage.PublishedHierarchies);
        screen.AssertTitleRequestedOnceAndLibraryReady();
    }

    [Fact]
    public void Update_NoActiveSongFolders_ShouldReachTitleWithAnEmptyLibrary()
    {
        using var screen = new Screen();
        screen.Stage.NeedsScan.SetResult(true);
        screen.Stage.Scan.SetResult(new SongEnumerationResult(SongEnumerationOutcome.NoActiveRoots, null!, null!));
        screen.Stage.Activate();
        screen.MarkFrameRendered();

        screen.UpdateUntilTitle();

        Assert.Equal(1, screen.Stage.EmptyLibraries);
        screen.AssertTitleRequestedOnceAndLibraryReady();
    }

    [Fact]
    public void Update_ScanFails_ShouldReachTitleWithTheSavedLibraryOnTheNeonLayout()
    {
        using var screen = new Screen();
        screen.Stage.NeedsScan.SetResult(true);
        screen.Stage.Saved = new TaskCompletionSource();
        screen.Stage.Activate();
        screen.MarkFrameRendered();
        screen.UpdateUntil(content => content.Status == "Scanning songs");
        screen.Stage.Report(new EnumerationProgress { CurrentFile = "extreme.dtx", DiscoveredSongs = 7 });
        screen.UpdateUntil(content => content.Charts == "7 charts");

        screen.Stage.Scan.SetException(new IOException("disk gone"));
        screen.UpdateUntil(content => content.Status == "Loading saved songs");
        Assert.Equal(string.Empty, screen.Content!.File);
        Assert.Equal(string.Empty, screen.Content.Charts);
        screen.Stage.Saved.SetResult();
        screen.UpdateUntilTitle();

        Assert.NotNull(screen.Content);
        Assert.Equal(1, screen.Stage.PublishedHierarchies);
        screen.AssertTitleRequestedOnceAndLibraryReady();
    }

    [Fact]
    public void ActivateAndDeactivate_Twice_ShouldStartAfreshAndHoldNothing()
    {
        using var screen = new Screen();
        screen.Stage.NeedsScan.SetResult(true);
        screen.Stage.Activate();
        screen.UpdateUntil(content => content.Status == "Scanning songs");
        screen.Stage.Report(new EnumerationProgress { CurrentFile = "extreme.dtx", DiscoveredSongs = 7 });
        screen.UpdateUntil(content => content.Charts == "7 charts");
        screen.Stage.Deactivate();
        Assert.Null(screen.Field<NeonStartupView>("_neonView"));

        screen.Stage.NeedsScan = new TaskCompletionSource<bool>();
        screen.Stage.Activate();

        Assert.Equal("Loading sounds", screen.Content!.Status);
        screen.UpdateUntil(content => content.Step == 7);
        Assert.Equal("Checking songs", screen.Content.Status);
        screen.Stage.NeedsScan.SetResult(true);
        screen.UpdateUntil(content => content.Status == "Scanning songs");
        Assert.Equal(string.Empty, screen.Content.Charts);
        screen.Stage.Deactivate();
        screen.Skin.AssertNothingHeld();
    }

    private static readonly SongEnumerationResult Imported =
        new(SongEnumerationOutcome.ImportedAndPublished, null!, null!);

    // Uninitialized MonoGame stubs must never reach their finalizers, which would abort the host.
    private static T Stub<T>() where T : class
    {
        var stub = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(stub);
        return stub;
    }

    /// <summary>Startup with its library work under the test's control.</summary>
    private sealed class ScreenStage : StartupStage
    {
        private volatile IProgress<EnumerationProgress>? _progress;

        public ScreenStage(IStageGame game) : base(game)
        {
        }

        public TaskCompletionSource<bool> NeedsScan { get; set; } = new();
        public TaskCompletionSource<SongEnumerationResult> Scan { get; set; } = new();
        public TaskCompletionSource? Saved { get; set; }
        public bool BoldFontFails { get; set; }
        public int ClassicFrames { get; private set; }
        /// <summary>Classic frames drawn before the surface was cleared; null when it never was.</summary>
        public int? ClassicFramesBeforeClear { get; private set; }
        public int EmptyLibraries { get; private set; }
        public int PublishedHierarchies { get; private set; }
        public int LibraryReady { get; private set; }

        public void Report(EnumerationProgress progress)
        {
            Assert.True(SpinWait.SpinUntil(() => _progress != null, TimeSpan.FromSeconds(10)), "no scan started");
            _progress!.Report(progress);
        }

        protected override GraphicsDevice GetGraphicsDeviceCore() => null!;

        protected override Viewport GetViewportCore() => new(0, 0, 1280, 720);

        protected override SpriteBatch CreateSpriteBatchCore(GraphicsDevice graphicsDevice) => Stub<SpriteBatch>();

        protected override IFont? CreateFontCore(
            IResourceManager resourceManager, string fontFamily, int size, FontStyle style) =>
            BoldFontFails && style == FontStyle.Bold
                ? throw new IOException("no bold font")
                : resourceManager.LoadFont("NotoSerifJP", size);

        protected override void ClearDrawSurfaceCore(Color color) => ClassicFramesBeforeClear = ClassicFrames;

        protected override IFont? CreateStatusFallbackFontCore(IResourceManager? resourceManager, int size) => null;

        protected override void BeginSpriteBatchCore(SpriteBatch spriteBatch) => ClassicFrames++;

        protected override void EndSpriteBatchCore(SpriteBatch spriteBatch)
        {
        }

        protected override void DrawSolidRectCore(
            SpriteBatch spriteBatch, Texture2D texture, Rectangle destination, Color color)
        {
        }

        protected override Task<bool> InitializeDatabaseCoreAsync() => Task.FromResult(true);

        protected override Task<bool> NeedsEnumerationCoreAsync(string[] songPaths, bool forceEnumeration) =>
            NeedsScan.Task;

        protected override Task<SongEnumerationResult> EnumerateSongsCoreAsync(
            string[] songPaths, IProgress<EnumerationProgress> progressReporter, CancellationToken cancellationToken)
        {
            _progress = progressReporter;
            return Scan.Task;
        }

        protected override async Task<SongDatabaseHierarchy?> PrepareHierarchyFromDatabaseOnceCoreAsync(
            string[] songPaths)
        {
            if (Saved != null)
                await Saved.Task;
            return new SongDatabaseHierarchy(Array.Empty<SongListNode>(), songPaths, 0);
        }

        protected override void PublishDatabaseHierarchyCore(SongDatabaseHierarchy hierarchy) =>
            PublishedHierarchies++;

        protected override void PublishEmptyLibraryCore() => EmptyLibraries++;

        protected override void MarkSongLibraryInitialized() => LibraryReady++;
    }

    private sealed class Screen : IDisposable
    {
        private readonly Mock<IConfigManager> _config = new();
        private readonly List<string> _statuses = new();

        public Screen(NeonSkinMock? skin = null, bool neon = true)
        {
            Skin = skin ?? new NeonSkinMock();
            Skin.Resources.SetupGet(resources => resources.CurrentTheme)
                .Returns(SkinTheme.Parse(neon ? new[] { "Startup.Layout=neon" } : Array.Empty<string>()));
            _config.SetupGet(manager => manager.Config).Returns(new ConfigData());
            var loggers = new Mock<ILoggerFactory>();
            loggers.Setup(factory => factory.CreateLogger(It.IsAny<string>())).Returns(Skin.Logger);
            Game.Setup(game => game.ConfigManager).Returns(_config.Object);
            Game.Setup(game => game.ResourceManager).Returns(Skin.Resources.Object);
            Game.Setup(game => game.StageManager).Returns(Stages.Object);
            Game.Setup(game => game.LoggerFactory).Returns(loggers.Object);
            Stage = new ScreenStage(Game.Object) { StageManager = Stages.Object };
        }

        public NeonSkinMock Skin { get; }
        public Mock<IStageGame> Game { get; } = new();
        public Mock<IStageManager> Stages { get; } = new();
        public ScreenStage Stage { get; }
        public IReadOnlyList<string> Log => Skin.Log.Where(line => line.Contains("Neon")).ToList();
        public IReadOnlyList<string> Statuses => _statuses;

        /// <summary>What the Neon view was last given; null on the classic layout.</summary>
        public NeonStartupContent? Content => Field<NeonStartupView>("_neonView") is { } view
            ? GetPrivateField<NeonStartupContent>(view, "_content")
            : null;

        public T? Field<T>(string name) => GetPrivateField<T>(Stage, name);

        /// <summary>Title waits for a drawn frame, which these tests cannot draw on the Neon layout.</summary>
        public void MarkFrameRendered() => SetPrivateField(Stage, "_hasRenderedStartupFrame", true);

        public void UpdateUntil(Func<NeonStartupContent, bool> reached) =>
            UpdateUntilTrue(() => Content is { } content && reached(content));

        public void UpdateUntilTitle() => UpdateUntilTrue(() => Field<bool>("_titleTransitionRequested"));

        private void UpdateUntilTrue(Func<bool> reached)
        {
            NoteStatus();
            Assert.True(
                SpinWait.SpinUntil(
                    () =>
                    {
                        if (reached())
                            return true;
                        Stage.Update(0.016);
                        NoteStatus();
                        return reached();
                    },
                    TimeSpan.FromSeconds(10)),
                $"startup stood at '{Content?.Status}'");
        }

        private void NoteStatus()
        {
            if (Content?.Status is { } status && _statuses.LastOrDefault() != status)
                _statuses.Add(status);
        }

        public void AssertTitleRequestedOnceAndLibraryReady()
        {
            Stage.Update(0.016);
            Stages.Verify(
                stages => stages.ChangeStage(StageType.Title, It.IsAny<StartupToTitleTransition>()), Times.Once);
            Assert.Equal(1, Stage.LibraryReady);
        }

        public void AssertClassic()
        {
            Assert.Null(Field<NeonStartupView>("_neonView"));
            Assert.NotNull(Field<ITexture>("_whitePixelResource"));
            Assert.NotNull(Field<IFont>("_font"));
            Assert.NotNull(Field<IFont>("_boldFont"));
        }

        public void AssertClassicAfterOneLogLine(string reason)
        {
            AssertClassic();
            var line = Assert.Single(Log);
            Assert.Contains("CX Neon startup screen unavailable", line);
            Assert.Contains(reason, line);
            Stage.Deactivate();
            Skin.AssertNothingHeld();
        }

        public void Dispose()
        {
            try
            {
                Stage.Deactivate();
            }
            catch
            {
                // A failed test's teardown must not hide the assertion.
            }
        }
    }
}
