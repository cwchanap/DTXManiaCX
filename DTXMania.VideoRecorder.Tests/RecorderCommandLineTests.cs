using DTXMania.VideoRecorder;
using DTXMania.VideoRecorder.Configuration;

namespace DTXMania.VideoRecorder.Tests;

public sealed class RecorderCommandLineTests
{
    private const string ObsUrlEnvironmentVariable = "DTXMANIA_VIDEO_OBS_URL";
    private const string ObsOutputEnvironmentVariable = "DTXMANIA_VIDEO_OBS_OUTPUT_DIR";
    private const string AppDataEnvironmentVariable = "DTXMANIA_APPDATA_ROOT";

    [Fact]
    public void Parse_EmptyArgs_ShouldExpectUsageFailure()
    {
        Assert.Throws<ArgumentException>(() => RecorderCommandLine.Parse(Array.Empty<string>()));
    }

    [Fact]
    public void Parse_UnknownVerb_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(() => RecorderCommandLine.Parse(new[] { "frobnicate" }));
    }

    [Fact]
    public void Parse_DoctorWithoutArguments_ShouldExpectDoctorVerb()
    {
        var command = RecorderCommandLine.Parse(new[] { "doctor" });

        Assert.Equal(RecorderVerb.Doctor, command.Verb);
    }

    [Fact]
    public void Parse_DoctorWithArguments_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "doctor", "--chart", "x" }));
    }

    [Fact]
    public void Parse_RecordMissingChartAndOutput_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "record" }));
    }

    [Fact]
    public void Parse_RecordMissingOutput_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "record", "--chart", "/tmp/chart.dtx" }));
    }

    [Fact]
    public void Parse_RecordUnknownOption_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "record", "--verbose", "x", "--output", "/tmp/out" }));
    }

    [Fact]
    public void Parse_RecordDuplicateChart_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "record", "--chart", "a", "--chart", "b", "--output", "/tmp/out" }));
    }

    [Fact]
    public void Parse_RecordWithChartAndOutput_ShouldExpectRecordVerb()
    {
        var command = RecorderCommandLine.Parse(new[] { "record", "--chart", "/tmp/chart.dtx", "--output", "/tmp/out" });

        Assert.Equal(RecorderVerb.Record, command.Verb);
        Assert.Equal("/tmp/chart.dtx", command.ChartPath);
        Assert.Equal("/tmp/out", command.OutputDirectory);
    }

    [Fact]
    public void ReadEnvironment_AppDataRootOverride_ShouldExpectOverrideToWin()
    {
        var overrideRoot = CreateTempDirectory();

        try
        {
            var environment = RecorderCommandLine.ReadEnvironment(
                name => name == AppDataEnvironmentVariable ? overrideRoot : null,
                requireOutputDirectory: false);

            Assert.Equal(Path.GetFullPath(overrideRoot), environment.SourceAppDataRoot);
            Assert.Equal(new Uri("ws://127.0.0.1:4455"), environment.ObsUrl);
        }
        finally
        {
            Delete(overrideRoot);
        }
    }

    [Fact]
    public void ReadEnvironment_RecordWithoutObsOutputDirectory_ShouldExpectFailure()
    {
        Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ReadEnvironment(
                _ => null,
                requireOutputDirectory: true));
    }

    [Fact]
    public void ReadEnvironment_NonWebSocketObsUrl_ShouldExpectFailure()
    {
        Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ReadEnvironment(
                name => name == ObsUrlEnvironmentVariable ? "http://127.0.0.1:4455" : null,
                requireOutputDirectory: false));
    }

    [Fact]
    public void ValidateRecord_NonLoopbackObsUrl_ShouldExpectFailure()
    {
        var environment = CreateEnvironment(obsUrl: "ws://192.168.0.5:4455");
        var outputDirectory = CreateTempDirectory();
        var command = new RecorderCommand(RecorderVerb.Record, "/nonexistent/chart.dtx", outputDirectory);

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(
                () => RecorderCommandLine.ValidateRecord(command, environment, isWindows: true, isMacOS: false));

            Assert.Contains("loopback", exception.Message);
        }
        finally
        {
            Delete(outputDirectory);
        }
    }

    [Fact]
    public void ValidateRecord_RelativeChartPath_ShouldExpectFailure()
    {
        var environment = CreateEnvironment();
        var command = new RecorderCommand(RecorderVerb.Record, "chart.dtx", CreateTempDirectory());

        try
        {
            Assert.Throws<InvalidOperationException>(
                () => RecorderCommandLine.ValidateRecord(command, environment, isWindows: true, isMacOS: false));
        }
        finally
        {
            Delete(command.OutputDirectory!);
        }
    }

    [Fact]
    public void ValidateRecord_MissingChartFile_ShouldExpectFileNotFound()
    {
        var environment = CreateEnvironment();
        var missingChart = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.dtx");
        var command = new RecorderCommand(RecorderVerb.Record, missingChart, CreateTempDirectory());

        try
        {
            Assert.Throws<FileNotFoundException>(
                () => RecorderCommandLine.ValidateRecord(command, environment, isWindows: true, isMacOS: false));
        }
        finally
        {
            Delete(command.OutputDirectory!);
        }
    }

    [Fact]
    public void ValidateRecord_PublishPathIsFile_ShouldExpectFailure()
    {
        var environment = CreateEnvironment();
        var publishFile = Path.Combine(Path.GetTempPath(), $"dtx-video-test-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(publishFile, "file");
        var command = new RecorderCommand(RecorderVerb.Record, CreateChartFile(), publishFile);

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(
                () => RecorderCommandLine.ValidateRecord(command, environment, isWindows: true, isMacOS: false));

            Assert.Contains("file, not a directory", exception.Message);
        }
        finally
        {
            File.Delete(publishFile);
            Delete(Path.GetDirectoryName(command.ChartPath!)!);
        }
    }

    [Fact]
    public void ValidateRecord_MissingObsOutputDirectory_ShouldExpectFailure()
    {
        var environment = CreateEnvironment(
            obsOutputDirectory: Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var command = new RecorderCommand(RecorderVerb.Record, CreateChartFile(), CreateTempDirectory());

        try
        {
            Assert.Throws<InvalidOperationException>(
                () => RecorderCommandLine.ValidateRecord(command, environment, isWindows: true, isMacOS: false));
        }
        finally
        {
            Delete(Path.GetDirectoryName(command.ChartPath!)!);
            Delete(command.OutputDirectory!);
        }
    }

    [Fact]
    public void ValidateRecord_WindowsWithWritableDirectories_ShouldExpectSuccess()
    {
        using var fixture = RecordFixture.Create();

        RecorderCommandLine.ValidateRecord(
            fixture.Command,
            fixture.Environment,
            isWindows: true,
            isMacOS: false);
    }

    [Fact]
    public void ValidateRecord_MacOsWithWritableDirectories_ShouldExpectSuccess()
    {
        using var fixture = RecordFixture.Create();

        RecorderCommandLine.ValidateRecord(
            fixture.Command,
            fixture.Environment,
            isWindows: false,
            isMacOS: true);
    }

    [Fact]
    public void ValidateRecord_UnsupportedOs_ShouldExpectPlatformNotSupported()
    {
        using var fixture = RecordFixture.Create();

        Assert.Throws<PlatformNotSupportedException>(
            () => RecorderCommandLine.ValidateRecord(
                fixture.Command,
                fixture.Environment,
                isWindows: false,
                isMacOS: false));
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_Windows_ShouldExpectLocalApplicationData()
    {
        var root = RecorderCommandLine.GetDefaultSourceAppDataRoot(
            isWindows: true,
            isMacOS: false,
            getFolderPath: _ => "/win/local",
            getEnvironmentVariable: _ => null);

        Assert.Equal(Path.Combine("/win/local", "DTXManiaCX"), root);
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_WindowsUnusableBasePath_ShouldExpectHomeConfigFallback()
    {
        var root = RecorderCommandLine.GetDefaultSourceAppDataRoot(
            isWindows: true,
            isMacOS: false,
            getFolderPath: folder => folder == Environment.SpecialFolder.UserProfile ? "/win/home" : "relative",
            getEnvironmentVariable: _ => null);

        Assert.Equal(Path.Combine("/win/home", ".config", "DTXManiaCX"), root);
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_MacOsUserProfileAvailable_ShouldExpectLibraryApplicationSupport()
    {
        var root = RecorderCommandLine.GetDefaultSourceAppDataRoot(
            isWindows: false,
            isMacOS: true,
            getFolderPath: folder => folder == Environment.SpecialFolder.UserProfile ? "/Users/tester" : "",
            getEnvironmentVariable: _ => null);

        Assert.Equal(
            Path.Combine(Path.Combine("/Users/tester", "Library", "Application Support"), "DTXManiaCX"),
            root);
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_MacOsUserProfileEmpty_ShouldFallBackToPersonal()
    {
        var root = RecorderCommandLine.GetDefaultSourceAppDataRoot(
            isWindows: false,
            isMacOS: true,
            getFolderPath: folder => folder == Environment.SpecialFolder.Personal ? "/Users/personal" : "",
            getEnvironmentVariable: _ => null);

        Assert.Equal(
            Path.Combine(Path.Combine("/Users/personal", "Library", "Application Support"), "DTXManiaCX"),
            root);
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_MacOsUserProfileAndPersonalEmpty_ShouldFallBackToHome()
    {
        var root = RecorderCommandLine.GetDefaultSourceAppDataRoot(
            isWindows: false,
            isMacOS: true,
            getFolderPath: _ => "",
            getEnvironmentVariable: name => name == "HOME" ? "/Users/envhome" : null);

        Assert.Equal(
            Path.Combine(Path.Combine("/Users/envhome", "Library", "Application Support"), "DTXManiaCX"),
            root);
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_OtherOs_ShouldExpectApplicationData()
    {
        var root = RecorderCommandLine.GetDefaultSourceAppDataRoot(
            isWindows: false,
            isMacOS: false,
            getFolderPath: folder => folder == Environment.SpecialFolder.ApplicationData ? "/xdg/config" : "",
            getEnvironmentVariable: _ => null);

        Assert.Equal(Path.Combine("/xdg/config", "DTXManiaCX"), root);
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_OtherOsUnusableBasePath_ShouldExpectHomeConfigFallback()
    {
        var root = RecorderCommandLine.GetDefaultSourceAppDataRoot(
            isWindows: false,
            isMacOS: false,
            getFolderPath: folder => folder == Environment.SpecialFolder.UserProfile ? "/home/tester" : "",
            getEnvironmentVariable: _ => null);

        Assert.Equal(Path.Combine("/home/tester", ".config", "DTXManiaCX"), root);
    }

    [Fact]
    public void GetDefaultSourceAppDataRoot_NoHomeDirectoryAnywhere_ShouldExpectFailure()
    {
        Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.GetDefaultSourceAppDataRoot(
                isWindows: false,
                isMacOS: true,
                getFolderPath: _ => "",
                getEnvironmentVariable: _ => null));
    }

    private static RecorderEnvironment CreateEnvironment(
        string? obsUrl = null,
        string? obsOutputDirectory = null,
        string? sourceAppDataRoot = null)
        => RecorderCommandLine.ReadEnvironment(
            name => name switch
            {
                ObsUrlEnvironmentVariable => obsUrl,
                ObsOutputEnvironmentVariable => obsOutputDirectory,
                AppDataEnvironmentVariable => sourceAppDataRoot,
                _ => null
            },
            requireOutputDirectory: false);

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "dtx-video-cli-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CreateChartFile()
    {
        var directory = CreateTempDirectory();
        var chartPath = Path.Combine(directory, "chart.dtx");
        File.WriteAllText(chartPath, "#TITLE: test\n");
        return chartPath;
    }

    private static void Delete(string path) => TestSourceConfigDatabase.DeleteDirectory(path);

    private sealed class RecordFixture : IDisposable
    {
        private readonly string _root;

        private RecordFixture(string root, RecorderCommand command, RecorderEnvironment environment)
        {
            _root = root;
            Command = command;
            Environment = environment;
        }

        public RecorderCommand Command { get; }

        public RecorderEnvironment Environment { get; }

        public static RecordFixture Create()
        {
            var root = CreateTempDirectory();
            var songs = Path.Combine(root, "Songs");
            Directory.CreateDirectory(songs);
            var systemSkin = Path.Combine(root, "System");
            Directory.CreateDirectory(systemSkin);
            TestSourceConfigDatabase.Create(root, TestSourceConfigDatabase.BuildValidRows(root));
            var chartPath = Path.Combine(root, "chart.dtx");
            File.WriteAllText(chartPath, "#TITLE: test\n");
            var publishDirectory = Path.Combine(root, "publish");
            var obsOutputDirectory = Path.Combine(root, "obs-output");
            Directory.CreateDirectory(obsOutputDirectory);

            var environment = RecorderCommandLine.ReadEnvironment(
                name => name switch
                {
                    ObsOutputEnvironmentVariable => obsOutputDirectory,
                    AppDataEnvironmentVariable => root,
                    _ => null
                },
                requireOutputDirectory: false);
            return new RecordFixture(
                root,
                new RecorderCommand(RecorderVerb.Record, chartPath, publishDirectory),
                environment);
        }

        public void Dispose() => Delete(_root);
    }

    [Fact]
    public void Parse_RenderWithPositionalChart_ShouldDefaultOutputToRenders()
    {
        var command = RecorderCommandLine.Parse(new[] { "render", "song.dtx" });

        Assert.Equal(RecorderVerb.Render, command.Verb);
        Assert.Equal(Path.GetFullPath("song.dtx"), command.ChartPath);
        Assert.Equal(Path.Combine(Directory.GetCurrentDirectory(), "renders"), command.OutputDirectory);
        Assert.Null(command.SongRoot);
    }

    [Fact]
    public void Parse_RenderWithExplicitOptions_ShouldNormalizePathsOnce()
    {
        var command = RecorderCommandLine.Parse(new[]
        {
            "render", "song.dtx", "--output", "out", "--song-root", "songs"
        });

        Assert.Equal(RecorderVerb.Render, command.Verb);
        Assert.True(Path.IsPathFullyQualified(command.ChartPath));
        Assert.True(Path.IsPathFullyQualified(command.OutputDirectory));
        Assert.True(Path.IsPathFullyQualified(command.SongRoot));
    }

    [Theory]
    [InlineData("--chart")]
    [InlineData("--verbose")]
    public void Parse_RenderWithRejectedOption_ShouldExpectFailure(string option)
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "render", "song.dtx", option, "x" }));
    }

    [Fact]
    public void Parse_RenderWithDuplicateOutput_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(
                new[] { "render", "song.dtx", "--output", "a", "--output", "b" }));
    }

    [Fact]
    public void Parse_RenderWithDuplicateSongRoot_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(
                new[] { "render", "song.dtx", "--song-root", "a", "--song-root", "b" }));
    }

    [Fact]
    public void Parse_RenderWithTwoCharts_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "render", "a.dtx", "b.dtx" }));
    }

    [Fact]
    public void Parse_RenderWithoutChart_ShouldExpectFailure()
    {
        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "render", "--output", "out" }));
    }

    [Fact]
    public void Parse_RenderWithoutLookOptions_ShouldLeaveSkinAndScrollSpeedUnset()
    {
        var command = RecorderCommandLine.Parse(new[] { "render", "song.dtx" });

        Assert.Null(command.SkinPath);
        Assert.Null(command.ScrollSpeedPercent);
    }

    [Theory]
    [InlineData("50", 50)]
    [InlineData("400", 400)]
    public void Parse_RenderWithSkinAndScrollSpeed_ShouldNormalizeTheSkinAndKeepThePercent(
        string value,
        int expectedPercent)
    {
        var command = RecorderCommandLine.Parse(new[]
        {
            "render", "song.dtx", "--skin", "skins/NX", "--scroll-speed", value
        });

        Assert.Equal(Path.GetFullPath("skins/NX"), command.SkinPath);
        Assert.Equal(expectedPercent, command.ScrollSpeedPercent);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("25")]
    [InlineData("450")]
    [InlineData("125")]
    [InlineData("4.0")]
    [InlineData("-100")]
    [InlineData("fast")]
    public void Parse_RenderWithScrollSpeedOutsideTheGameSteps_ShouldExpectFailure(string value)
    {
        var exception = Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(new[] { "render", "song.dtx", "--scroll-speed", value }));

        Assert.Contains("--scroll-speed", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--skin")]
    [InlineData("--scroll-speed")]
    public void Parse_RenderWithDuplicateLookOption_ShouldExpectFailure(string option)
    {
        var value = option == "--skin" ? "skin" : "200";

        Assert.Throws<ArgumentException>(
            () => RecorderCommandLine.Parse(
                new[] { "render", "song.dtx", option, value, option, value }));
    }

    [Theory]
    [InlineData("1_background.jpg")]
    [InlineData("2_background.jpg")]
    public void ValidateRender_WithSkinThatHasABackground_ShouldSucceed(string background)
    {
        using var fixture = RenderFixture.Create();
        var skin = fixture.CreateSkin(background);

        RecorderCommandLine.ValidateRender(
            fixture.Command with { SkinPath = skin },
            RecorderCommandLine.ReadRenderEnvironment(),
            isWindows: true,
            isMacOS: false);
    }

    [Fact]
    public void ValidateRender_WithFolderThatIsNotASkin_ShouldExpectFailure()
    {
        using var fixture = RenderFixture.Create();
        var notASkin = fixture.CreateSkin("other.png");

        var exception = Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ValidateRender(
                fixture.Command with { SkinPath = notASkin },
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: true,
                isMacOS: false));

        Assert.Contains("not a skin folder", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateRender_WithRelativeSkin_ShouldExpectFailure()
    {
        using var fixture = RenderFixture.Create();

        var exception = Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ValidateRender(
                fixture.Command with { SkinPath = Path.Combine("skins", "NX") },
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: true,
                isMacOS: false));

        Assert.Contains("absolute", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(125)]
    [InlineData(450)]
    public void ValidateRender_WithScrollSpeedOutsideTheGameSteps_ShouldExpectFailure(int percent)
    {
        using var fixture = RenderFixture.Create();

        var exception = Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ValidateRender(
                fixture.Command with { ScrollSpeedPercent = percent },
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: true,
                isMacOS: false));

        Assert.Contains("--scroll-speed", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateRender_WithMissingSkin_ShouldExpectFailure()
    {
        using var fixture = RenderFixture.Create();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        var exception = Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ValidateRender(
                fixture.Command with { SkinPath = missing },
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: true,
                isMacOS: false));

        Assert.Contains("does not exist", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadRenderEnvironment_WithInvalidObsSettings_ShouldIgnoreThem()
    {
        var environment = RecorderCommandLine.ReadRenderEnvironment();

        Assert.Equal(new Uri("ws://127.0.0.1:4455"), environment.ObsUrl);
        Assert.Equal(string.Empty, environment.ObsOutputDirectory);
        Assert.Equal(string.Empty, environment.SourceAppDataRoot);
    }

    [Fact]
    public void ValidateRender_WithInvalidObsUrlAndMissingSourceConfig_ShouldSucceed()
    {
        using var fixture = RenderFixture.Create();
        // Even a non-loopback OBS URL and a missing source config must not
        // fail render validation: render reads neither.
        var environment = new RecorderEnvironment(
            new Uri("ws://192.168.0.5:4455"),
            "secret",
            string.Empty,
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

        RecorderCommandLine.ValidateRender(
            fixture.Command,
            environment,
            isWindows: true,
            isMacOS: false);
    }

    [Fact]
    public void ValidateRender_WithChartOutsideSongRoot_ShouldExpectFailure()
    {
        using var fixture = RenderFixture.Create();
        var outside = new RecorderCommand(
            RecorderVerb.Render,
            fixture.Command.ChartPath,
            fixture.Command.OutputDirectory,
            fixture.OutsideRoot);

        var exception = Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ValidateRender(
                outside,
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: true,
                isMacOS: false));

        Assert.Contains("outside song root", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateRender_WithMissingSongRoot_ShouldExpectFailure()
    {
        using var fixture = RenderFixture.Create();
        var missing = fixture.Command with
        {
            SongRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
        };

        Assert.Throws<InvalidOperationException>(
            () => RecorderCommandLine.ValidateRender(
                missing,
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: true,
                isMacOS: false));
    }

    [Fact]
    public void ValidateRender_WithMissingChart_ShouldExpectFileNotFound()
    {
        using var fixture = RenderFixture.Create();
        var missing = fixture.Command with
        {
            ChartPath = Path.Combine(
                Path.GetDirectoryName(fixture.Command.ChartPath)!,
                "missing.dtx")
        };

        Assert.Throws<FileNotFoundException>(
            () => RecorderCommandLine.ValidateRender(
                missing,
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: true,
                isMacOS: false));
    }

    [Fact]
    public void ValidateRender_UnsupportedOs_ShouldExpectPlatformNotSupported()
    {
        using var fixture = RenderFixture.Create();

        Assert.Throws<PlatformNotSupportedException>(
            () => RecorderCommandLine.ValidateRender(
                fixture.Command,
                RecorderCommandLine.ReadRenderEnvironment(),
                isWindows: false,
                isMacOS: false));
    }

    /// <summary>
    /// HPA-1020: Linux is a supported render host (DesktopGL under Xvfb);
    /// record stays Windows/macOS-only.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    [Fact]
    public void ValidateRender_LinuxOs_ShouldSucceed()
    {
        using var fixture = RenderFixture.Create();

        RecorderCommandLine.ValidateRender(
            fixture.Command,
            RecorderCommandLine.ReadRenderEnvironment(),
            isWindows: false,
            isMacOS: false,
            isLinux: true);
    }

    [Fact]
    public void Validate_DispatchesRenderVerbToRenderValidation()
    {
        using var fixture = RenderFixture.Create();

        // Must not throw despite the empty source root and OBS settings that
        // would fail record validation.
        RecorderCommandLine.Validate(
            fixture.Command,
            new RecorderEnvironment(
                new Uri("ws://192.168.0.5:4455"),
                string.Empty,
                string.Empty,
                string.Empty));
    }

    private sealed class RenderFixture : IDisposable
    {
        private readonly string _root;

        private RenderFixture(string root, RecorderCommand command, string outsideRoot)
        {
            _root = root;
            Command = command;
            OutsideRoot = outsideRoot;
        }

        public RecorderCommand Command { get; }

        public string OutsideRoot { get; }

        /// <summary>Creates a skin-shaped folder holding one Graphics file.</summary>
        public string CreateSkin(string graphicsFileName)
        {
            var skin = Path.Combine(_root, "Skin " + Guid.NewGuid().ToString("N"));
            var graphics = Path.Combine(skin, "Graphics");
            Directory.CreateDirectory(graphics);
            File.WriteAllBytes(Path.Combine(graphics, graphicsFileName), new byte[] { 0xFF, 0xD8 });
            return skin;
        }

        public static RenderFixture Create()
        {
            var root = CreateTempDirectory();
            var chartPath = Path.Combine(root, "Songs", "chart.dtx");
            Directory.CreateDirectory(Path.GetDirectoryName(chartPath)!);
            File.WriteAllText(chartPath, "#TITLE: test\n");
            var publishDirectory = Path.Combine(root, "renders-out");
            var outsideRoot = CreateTempDirectory();

            return new RenderFixture(
                root,
                new RecorderCommand(RecorderVerb.Render, chartPath, publishDirectory),
                outsideRoot);
        }

        public void Dispose()
        {
            Delete(_root);
            Delete(OutsideRoot);
        }
    }
}
