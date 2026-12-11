using System.Runtime.InteropServices;
using DTXMania.Automation.Process;
using DTXMania.VideoRecorder.Diagnostics;
using DTXMania.VideoRecorder.Media;
using DTXMania.VideoRecorder.Workflow;

namespace DTXMania.VideoRecorder.Tests.Diagnostics;

// These tests and RecorderGameLaunchPolicyTests mutate process-wide PATH;
// the two classes must never run concurrently or one test's PATH leaks
// into the other's resolvers/assertions.
[CollectionDefinition("Environment Mutation Tests", DisableParallelization = true)]
[Collection("Environment Mutation Tests")]
public sealed class RecorderPlatformPreflightTests
{
    // Single source for the generated fixture TFMs: the fake game projects
    // must carry the same TargetFramework values as the real projects, and
    // every bin/Debug path helper derives from these.
    private const string MacTargetFramework = "net10.0";
    private const string WindowsTargetFramework = "net10.0-windows";

    [Fact]
    public void Evaluate_WindowsFactsWithDebugOutput_ReportsProjectAndDebugOutputGates()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Windows);
        WriteWindowsApphost(repo, GameProjectPaths.Windows);
        try
        {
            var result = RecorderPlatformPreflight.Evaluate(
                Facts(isWindows: true, isMacOS: false, new Version(10, 0, 22621), Architecture.X64),
                CreateTarget(repo, GameProjectPaths.Windows));

            Assert.True(result.Passed);
            // Windows keeps the common project-existence gate and adds the
            // Debug output gate, but no native-runtime/version/architecture
            // gates.
            Assert.Equal(2, result.Gates.Count);
            Assert.True(result.Gates.Single(g => g.Name == "Game project exists").Passed);
            Assert.True(result.Gates.Single(g => g.Name == "Debug output").Passed);
            Assert.Null(result.MacRuntimeDirectory);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_WindowsFactsWithoutDebugOutput_FailsDebugOutputGateWithRecoveryCommand()
    {
        // Regression: CreateOptions applies --no-build --configuration Debug
        // to Windows as well, so dotnet run --no-build executes the native
        // apphost (DTXMania.Game.Windows.exe) from bin/Debug/net10.0-windows.
        // A clean Windows checkout has the project but no bin/Debug output;
        // preflight must reject it on the "Debug output" gate BEFORE the
        // recorder sandbox is created, with the Windows recovery command.
        // Without this gate, preflight would pass, the sandbox would be
        // created, and dotnet run --no-build would fail post-sandbox — the
        // exact ordering problem preflight exists to prevent.
        var repo = CreateFakeRepo(GameProjectPaths.Windows);
        try
        {
            var result = RecorderPlatformPreflight.Evaluate(
                Facts(isWindows: true, isMacOS: false, new Version(10, 0, 22621), Architecture.X64),
                CreateTarget(repo, GameProjectPaths.Windows));

            Assert.False(result.Passed);
            var debugGate = FailedGate(result, "Debug output");
            Assert.Contains(RecorderPlatformPreflight.WindowsRuntimeRecoveryCommand, debugGate.Detail);
            // The common project-existence gate still passes, isolating the
            // failure to the Debug output gate.
            Assert.True(result.Gates.Single(g => g.Name == "Game project exists").Passed);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_WindowsFactsWithMissingProject_FailsProjectAndTargetFrameworkGates()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Windows);
        // Remove the project file so the common existence gate fails even on
        // Windows, where the old early-return skipped all validation. With the
        // project missing, <TargetFramework> is also unreadable, so the
        // Windows "Target framework" gate fails alongside it (the Debug
        // output gate is deliberately not evaluated so a stale bin/Debug
        // directory cannot satisfy preflight when the project is gone).
        File.Delete(Resolve(repo, GameProjectPaths.Windows));
        try
        {
            var result = RecorderPlatformPreflight.Evaluate(
                Facts(isWindows: true, isMacOS: false, new Version(10, 0, 22621), Architecture.X64),
                CreateTarget(repo, GameProjectPaths.Windows));

            Assert.False(result.Passed);
            Assert.Equal(2, result.Gates.Count);
            var projectGate = result.Gates.Single(g => g.Name == "Game project exists");
            Assert.False(projectGate.Passed);
            var tfmGate = result.Gates.Single(g => g.Name == "Target framework");
            Assert.False(tfmGate.Passed);
            // The Debug output gate must be absent (not merely failing) so a
            // stale bin/Debug directory cannot green-light preflight when the
            // project file is missing.
            Assert.DoesNotContain(result.Gates, g => g.Name == "Debug output");
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_UnsupportedPlatformFacts_FailsPlatformGateOnly()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        try
        {
            var result = RecorderPlatformPreflight.Evaluate(
                Facts(isWindows: false, isMacOS: false, new Version(0, 0), Architecture.X64),
                CreateTarget(repo, GameProjectPaths.Mac));

            Assert.False(result.Passed);
            Assert.Null(result.MacRuntimeDirectory);
            // The common project-existence gate is present (and passes here
            // because the fake repo wrote the project), but the platform gate
            // is the one that rejects an unsupported host.
            var gate = FailedGate(result, "Platform");
            Assert.Contains("Windows and macOS only", gate.Detail);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs14Arm64_FailsVersionGate()
    {
        // macOS 14 was .NET 10's supported floor at GA, but it reached Apple
        // EOL in September 2026 and dropped off Microsoft's support matrix.
        // The currently supported .NET 10 minimum is macOS 15, so preflight
        // must reject macOS 14 on the version gate.
        var repo = CreateMacRuntimeRepo();
        try
        {
            var result = EvaluateMac(repo, new Version(14, 0), Architecture.Arm64);

            var gate = FailedGate(result, "macOS >= 15");
            Assert.Contains("macOS 14", gate.Detail);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15X64_FailsArchitectureGate()
    {
        var repo = CreateMacRuntimeRepo();
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.X64);

            var gate = FailedGate(result, "Apple Silicon (arm64)");
            Assert.Contains("X64", gate.Detail);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15Arm64WithWrongProject_FailsTargetGate()
    {
        var repo = CreateMacRuntimeRepo();
        WriteProject(repo, GameProjectPaths.Windows);
        try
        {
            var result = RecorderPlatformPreflight.Evaluate(
                Facts(isWindows: false, isMacOS: true, new Version(15, 0), Architecture.Arm64),
                CreateTarget(repo, GameProjectPaths.Windows));

            Assert.False(result.Passed);
            var gate = FailedGate(result, "Mac game project");
            Assert.Contains("DTXMania.Game.Windows.csproj", gate.Detail);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15Arm64WithoutFfmpeg_FailsRuntimeGateWithRecoveryCommand()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffprobe", executable: true);
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            var gate = FailedGate(result, "Bundled ffmpeg");
            Assert.Contains(RecorderPlatformPreflight.MacRuntimeRecoveryCommand, gate.Detail);
            var ffprobeGate = Assert.Single(result.Gates, g => g.Name == "Bundled ffprobe");
            Assert.True(ffprobeGate.Passed);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15Arm64WithoutFfprobe_FailsRuntimeGateWithRecoveryCommand()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: true);
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            var gate = FailedGate(result, "Bundled ffprobe");
            Assert.Contains(RecorderPlatformPreflight.MacRuntimeRecoveryCommand, gate.Detail);
            var ffmpegGate = Assert.Single(result.Gates, g => g.Name == "Bundled ffmpeg");
            Assert.True(ffmpegGate.Passed);
        }
        finally
        {
            Delete(repo);
        }
    }

    [SkippableFact]
    public void Evaluate_MacOs15Arm64WithNonExecutablePair_FailsRuntimeGates()
    {
        Skip.IfNot(UnixFileModeSupported, "Unix file mode is not representable on this host.");

        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: false);
        WriteRuntimeBinary(repo, "ffprobe", executable: false);
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            Assert.False(result.Passed);
            Assert.Contains(RecorderPlatformPreflight.MacRuntimeRecoveryCommand,
                FailedGate(result, "Bundled ffmpeg").Detail);
            Assert.Contains(RecorderPlatformPreflight.MacRuntimeRecoveryCommand,
                FailedGate(result, "Bundled ffprobe").Detail);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15Arm64WithExecutablePair_Passes()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: true);
        WriteRuntimeBinary(repo, "ffprobe", executable: true);
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            Assert.True(result.Passed);
            Assert.All(result.Gates, gate => Assert.True(gate.Passed));
            Assert.Equal(RuntimeDirectory(repo), result.MacRuntimeDirectory);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15Arm64WithManagedDllButNoApphost_FailsDebugOutputGate()
    {
        // Regression: the Mac project is a net10.0 WinExe with the SDK default
        // UseAppHost=true, so dotnet run --no-build executes the native
        // apphost (DTXMania.Game.Mac, no extension), not the managed DLL.
        // A previous version of the "Debug output" gate checked only the
        // managed DLL, so a missing/non-executable apphost would pass
        // preflight, create the sandbox, and then fail at process launch —
        // the exact ordering problem preflight exists to prevent. This test
        // stages the DLL + bundled ffmpeg/ffprobe but NO apphost and asserts
        // preflight fails on the "Debug output" gate.
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteManagedAssembly(repo, GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: true);
        WriteRuntimeBinary(repo, "ffprobe", executable: true);
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            Assert.False(result.Passed);
            var debugGate = FailedGate(result, "Debug output");
            Assert.Contains(RecorderPlatformPreflight.MacRuntimeRecoveryCommand, debugGate.Detail);
            // The bundled runtime gates pass, isolating the failure to the
            // apphost-only "Debug output" gate.
            var ffmpegGate = Assert.Single(result.Gates, g => g.Name == "Bundled ffmpeg");
            Assert.True(ffmpegGate.Passed);
            var ffprobeGate = Assert.Single(result.Gates, g => g.Name == "Bundled ffprobe");
            Assert.True(ffprobeGate.Passed);
        }
        finally
        {
            Delete(repo);
        }
    }

    [SkippableFact]
    public void Evaluate_MacOs15Arm64WithNonExecutableApphost_FailsDebugOutputGate()
    {
        // The apphost exists but is not executable. dotnet run --no-build
        // would fail to launch it, so preflight must reject it the same way
        // it rejects a non-executable ffmpeg/ffprobe.
        Skip.IfNot(UnixFileModeSupported, "Unix file mode is not representable on this host.");

        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteManagedAssembly(repo, GameProjectPaths.Mac);
        WriteNonExecutableApphost(repo, GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: true);
        WriteRuntimeBinary(repo, "ffprobe", executable: true);
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            Assert.False(result.Passed);
            var debugGate = FailedGate(result, "Debug output");
            Assert.Contains(RecorderPlatformPreflight.MacRuntimeRecoveryCommand, debugGate.Detail);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15Arm64WithStaleTfmRuntimeOnly_FailsDebugOutputGate()
    {
        // Project targets net10.0, but only a stale previous-TFM runtime
        // exists (net8.0 — the TFM every pre-retarget checkout actually left
        // in bin/Debug). The old enumerator-based resolution would accept
        // the stale runtime; the TFM-pinned resolver must reject it because
        // the current Debug output directory has no build output.
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        var staleRuntime = Path.Combine(
            repo, "DTXMania.Game", "bin", "Debug", "net8.0", "runtimes", "osx-arm64", "MMTools");
        WriteExecutableFile(Path.Combine(staleRuntime, "ffmpeg"));
        WriteExecutableFile(Path.Combine(staleRuntime, "ffprobe"));
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            Assert.False(result.Passed);
            var debugGate = FailedGate(result, "Debug output");
            Assert.Contains(MacTargetFramework, debugGate.Detail);
            // The resolved runtime directory must follow the current TFM, not
            // the stale one, so a stale net8.0 runtime cannot satisfy gates.
            Assert.Contains(MacTargetFramework, result.MacRuntimeDirectory!);
            Assert.DoesNotContain("net8.0", result.MacRuntimeDirectory!);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void Evaluate_MacOs15Arm64WithUnreadableTargetFramework_FailsTargetFrameworkGateBeforeRuntimeGates()
    {
        // Project file exists but carries no readable <TargetFramework>, while
        // a stale bin/Debug build output (apphost + bundled
        // ffmpeg/ffprobe) is present. The bin/Debug fallback must NOT let the
        // runtime/output gates pass: preflight fails on a dedicated
        // "Target framework" gate, and the runtime/output gates are not
        // evaluated, so a stale previous-TFM directory cannot satisfy
        // preflight when the current project's TFM is unreadable.
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        OverwriteProjectWithoutTargetFramework(repo, GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: true);
        WriteRuntimeBinary(repo, "ffprobe", executable: true);
        try
        {
            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            Assert.False(result.Passed);

            var tfmGate = FailedGate(result, "Target framework");
            Assert.Contains(GameProjectPaths.Mac, tfmGate.Detail);
            // The gate detail normalizes separators, so bin/Debug appears
            // verbatim on every host OS.
            Assert.Contains("bin/Debug", tfmGate.Detail);

            // The runtime/output gates must be absent (not merely failing) so
            // a stale previous-TFM directory cannot green-light preflight.
            Assert.DoesNotContain(result.Gates, gate => gate.Name == "Debug output");
            Assert.DoesNotContain(result.Gates, gate => gate.Name == "Bundled ffmpeg");
            Assert.DoesNotContain(result.Gates, gate => gate.Name == "Bundled ffprobe");

            // The fallback directory is still surfaced for diagnostics.
            Assert.Contains(Path.Combine("bin", "Debug"), result.MacRuntimeDirectory!);
        }
        finally
        {
            Delete(repo);
        }
    }

    [SkippableFact]
    public void Evaluate_MacOs15Arm64WithPermissionDeniedProject_FailsTargetFrameworkGateBeforeRuntimeGates()
    {
        // Regression: File.ReadAllText throws UnauthorizedAccessException (not
        // IOException) when the project file exists but is unreadable due to
        // file permissions. ReadTargetFramework must catch it and return null
        // so Evaluate reports a failed "Target framework" gate rather than
        // propagating the exception and crashing preflight after the sandbox
        // is created. Stages a valid <TargetFramework> plus a stale Debug
        // build output (apphost + bundled ffmpeg/ffprobe) so the only thing
        // preventing TFM resolution is the permission denial.
        Skip.IfNot(UnixFileModeSupported, "Unix file mode is not representable on this host.");

        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: true);
        WriteRuntimeBinary(repo, "ffprobe", executable: true);
        var projectPath = Resolve(repo, GameProjectPaths.Mac);
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            File.SetUnixFileMode(projectPath, UnixFileMode.None);
        try
        {
            // If the test host can still read a 000-mode file (e.g. running
            // as root), the permission-denied path is not exercisable here;
            // skip rather than assert falsely.
            Skip.If(CanReadDespiteModeNone(projectPath),
                "Test host bypasses file read permissions (running as root).");

            var result = EvaluateMac(repo, new Version(15, 0), Architecture.Arm64);

            Assert.False(result.Passed);

            var tfmGate = FailedGate(result, "Target framework");
            Assert.Contains(GameProjectPaths.Mac, tfmGate.Detail);
            Assert.Contains("bin/Debug", tfmGate.Detail);

            // The runtime/output gates must be absent (not merely failing) so
            // a stale previous-TFM directory cannot green-light preflight when
            // the current project's TFM is unreadable.
            Assert.DoesNotContain(result.Gates, gate => gate.Name == "Debug output");
            Assert.DoesNotContain(result.Gates, gate => gate.Name == "Bundled ffmpeg");
            Assert.DoesNotContain(result.Gates, gate => gate.Name == "Bundled ffprobe");

            // The fallback directory is still surfaced for diagnostics.
            Assert.Contains(Path.Combine("bin", "Debug"), result.MacRuntimeDirectory!);
        }
        finally
        {
            // Restore read/write so the shared Delete helper can remove the
            // file even on hosts where unlink requires write permission on
            // the file itself (defensive; POSIX only requires parent write).
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                File.SetUnixFileMode(projectPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Delete(repo);
        }
    }

    private static bool CanReadDespiteModeNone(string path)
    {
        try
        {
            File.ReadAllText(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void OverwriteProjectWithoutTargetFramework(string root, string relativeProjectPath)
    {
        var projectPath = Resolve(root, relativeProjectPath);
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
        // Project file with no <TargetFramework> element so ReadTargetFramework
        // returns null and the fallback path is exercised.
        File.WriteAllText(
            projectPath,
            "<Project Sdk=\"Microsoft.NET.Sdk\">"
                + "<PropertyGroup><AssemblyName>DTXMania.Game.Mac</AssemblyName></PropertyGroup>"
                + "</Project>");
    }

    private static RecorderPlatformPreflightResult EvaluateMac(
        string repo,
        Version osVersion,
        Architecture architecture)
        => RecorderPlatformPreflight.Evaluate(
            Facts(isWindows: false, isMacOS: true, osVersion, architecture),
            CreateTarget(repo, GameProjectPaths.Mac));

    [Fact]
    public void PathResolvers_WhenCandidateIsNotExecutable_ShouldKeepSearching()
    {
        // Unix-only distinction: a PATH file without any execute bit exists
        // but is not runnable (the game discovery rejects it too), so both
        // resolvers must skip it instead of reporting it found. Windows has
        // no execute bit; existence is the runnable check there.
        if (OperatingSystem.IsWindows())
            return;

        var plainDirectory = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-path-resolver-plain",
            Guid.NewGuid().ToString("N"));
        var executableDirectory = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-path-resolver-exec",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(plainDirectory);
        Directory.CreateDirectory(executableDirectory);
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var plainFfmpeg = Path.Combine(plainDirectory, "ffmpeg");
            File.WriteAllText(plainFfmpeg, string.Empty);
            File.SetUnixFileMode(plainFfmpeg, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var plainFfprobe = Path.Combine(plainDirectory, "ffprobe");
            File.WriteAllText(plainFfprobe, string.Empty);
            File.SetUnixFileMode(plainFfprobe, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var executableFfmpeg = Path.Combine(executableDirectory, "ffmpeg");
            File.WriteAllText(executableFfmpeg, string.Empty);
            File.SetUnixFileMode(
                executableFfmpeg,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            Environment.SetEnvironmentVariable(
                "PATH",
                plainDirectory + Path.PathSeparator + executableDirectory);
            Assert.Equal(executableFfmpeg, RecorderPlatformPreflight.FindFfmpegOnPath());

            Environment.SetEnvironmentVariable("PATH", plainDirectory);
            Assert.Null(RecorderPlatformPreflight.FindFfmpegOnPath());
            Assert.Null(RecordingArtifactVerifier.FindFfprobeOnPath());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            if (Directory.Exists(plainDirectory))
                Directory.Delete(plainDirectory, recursive: true);
            if (Directory.Exists(executableDirectory))
                Directory.Delete(executableDirectory, recursive: true);
        }
    }

    private static RecorderPlatformFacts Facts(
        bool isWindows,
        bool isMacOS,
        Version osVersion,
        Architecture architecture,
        bool isLinux = false)
        => new(isWindows, isMacOS, isLinux, osVersion, architecture);

    private static ResolvedRecorderTarget CreateTarget(string repo, string relativeProjectPath)
        => new(repo, repo, GameLaunchTarget.Project(Resolve(repo, relativeProjectPath)));

    private static string CreateFakeRepo(string relativeProjectPath)
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-preflight-repo",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "DTXMania.sln"), string.Empty);
        WriteProject(root, relativeProjectPath);
        return root;
    }

    private static string CreateMacRuntimeRepo()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        WriteRuntimeBinary(repo, "ffmpeg", executable: true);
        WriteRuntimeBinary(repo, "ffprobe", executable: true);
        return repo;
    }

    private static void WriteProject(string root, string relativeProjectPath)
    {
        var projectPath = Resolve(root, relativeProjectPath);
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
        // The fake project carries the same TargetFramework the real project
        // does, so the TFM-pinned Debug output resolver exercises the
        // production path rather than the unreadable-project fallback.
        var targetFramework = TargetFrameworkFor(relativeProjectPath);
        File.WriteAllText(
            projectPath,
            "<Project Sdk=\"Microsoft.NET.Sdk\">"
                + $"<PropertyGroup><TargetFramework>{targetFramework}</TargetFramework></PropertyGroup>"
                + "</Project>");
    }

    private static string TargetFrameworkFor(string relativeProjectPath)
        => relativeProjectPath == GameProjectPaths.Windows
            ? WindowsTargetFramework
            : MacTargetFramework;

    private static string Resolve(string root, string relativeProjectPath)
        => Path.Combine(new[] { root }.Concat(relativeProjectPath.Split('/')).ToArray());

    private static string RuntimeDirectory(string repo)
        => Path.Combine(repo, "DTXMania.Game", "bin", "Debug", MacTargetFramework, "runtimes", "osx-arm64", "MMTools");

    private static void WriteApphost(string repo, string relativeProjectPath)
    {
        // dotnet run --no-build on a net10.0 WinExe with UseAppHost=true
        // executes the native apphost (named after the assembly, no extension
        // on macOS), not the managed DLL. Tests must therefore stage the
        // apphost — the artifact the "Debug output" gate certifies.
        var projectPath = Resolve(repo, relativeProjectPath);
        var assemblyName = Path.GetFileNameWithoutExtension(projectPath);
        var debugDir = Path.Combine(
            Path.GetDirectoryName(projectPath)!, "bin", "Debug", TargetFrameworkFor(relativeProjectPath));
        WriteExecutableFile(Path.Combine(debugDir, assemblyName));
    }

    private static void WriteWindowsApphost(string repo, string relativeProjectPath)
    {
        // dotnet run --no-build on a net10.0-windows WinExe with
        // UseAppHost=true executes the native apphost (named after the
        // assembly with a .exe extension on Windows). Tests stage the apphost
        // in the TFM-pinned bin/Debug/net10.0-windows directory — the artifact
        // the Windows "Debug output" gate certifies. On Unix test hosts the
        // executable bit is set so IsExecutable (which keys off the host OS,
        // not the synthetic facts) treats it as usable.
        var projectPath = Resolve(repo, relativeProjectPath);
        var assemblyName = Path.GetFileNameWithoutExtension(projectPath);
        var debugDir = Path.Combine(
            Path.GetDirectoryName(projectPath)!, "bin", "Debug", TargetFrameworkFor(relativeProjectPath));
        WriteExecutableFile(Path.Combine(debugDir, assemblyName + ".exe"));
    }

    private static void WriteNonExecutableApphost(string repo, string relativeProjectPath)
    {
        var projectPath = Resolve(repo, relativeProjectPath);
        var assemblyName = Path.GetFileNameWithoutExtension(projectPath);
        var debugDir = Path.Combine(
            Path.GetDirectoryName(projectPath)!, "bin", "Debug", TargetFrameworkFor(relativeProjectPath));
        var path = Path.Combine(debugDir, assemblyName);
        Directory.CreateDirectory(debugDir);
        File.WriteAllText(path, "stub");
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private static void WriteManagedAssembly(string repo, string relativeProjectPath)
    {
        var projectPath = Resolve(repo, relativeProjectPath);
        var assemblyName = Path.GetFileNameWithoutExtension(projectPath);
        var debugDir = Path.Combine(
            Path.GetDirectoryName(projectPath)!, "bin", "Debug", TargetFrameworkFor(relativeProjectPath));
        Directory.CreateDirectory(debugDir);
        File.WriteAllText(Path.Combine(debugDir, assemblyName + ".dll"), "stub");
    }

    private static void WriteRuntimeBinary(string repo, string name, bool executable)
    {
        var path = Path.Combine(RuntimeDirectory(repo), name);
        if (executable)
        {
            WriteExecutableFile(path);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "stub");
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private static void WriteExecutableFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "stub");
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static bool UnixFileModeSupported =>
        OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    private static RecorderPreflightGate FailedGate(RecorderPlatformPreflightResult result, string name)
    {
        var gate = Assert.Single(result.Gates, g => g.Name == name);
        Assert.False(gate.Passed);
        return gate;
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    [Fact]
    public void EvaluateForRender_MacOs15Arm64WithApphostAndPathTools_PassesWithoutBundledGates()
    {
        // Render must not inherit the OBS/bundled decoder certification
        // gates: no bundled runtime is staged here at all.
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        try
        {
            var result = RecorderPlatformPreflight.EvaluateForRender(
                Facts(isWindows: false, isMacOS: true, new Version(15, 0), Architecture.Arm64),
                CreateTarget(repo, GameProjectPaths.Mac),
                ffmpegResolver: () => "/usr/local/bin/ffmpeg",
                ffprobeResolver: () => "/usr/local/bin/ffprobe");

            Assert.True(result.Passed);
            Assert.All(result.Gates, gate => Assert.True(gate.Passed));
            Assert.DoesNotContain(result.Gates, gate => gate.Name.StartsWith("Bundled", StringComparison.Ordinal));
            Assert.Null(result.MacRuntimeDirectory);
            Assert.Contains(result.Gates, gate => gate.Name == "ffmpeg on PATH");
            Assert.Contains(result.Gates, gate => gate.Name == "ffprobe on PATH");
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void EvaluateForRender_MacOs15Arm64WithoutPathTools_FailsToolGatesOnly()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        try
        {
            var result = RecorderPlatformPreflight.EvaluateForRender(
                Facts(isWindows: false, isMacOS: true, new Version(15, 0), Architecture.Arm64),
                CreateTarget(repo, GameProjectPaths.Mac),
                ffmpegResolver: () => null,
                ffprobeResolver: () => null);

            Assert.False(result.Passed);
            Assert.True(Assert.Single(result.Gates, gate => gate.Name == "Debug output").Passed);
            FailedGate(result, "ffmpeg on PATH");
            FailedGate(result, "ffprobe on PATH");
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void EvaluateForRender_MacOs15Arm64WithoutBundledRuntime_PassesWhileRecordFails()
    {
        // The distinguishing gate: record/doctor require the bundled runtime
        // pair, render requires PATH tools instead.
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        try
        {
            var record = RecorderPlatformPreflight.EvaluateForRecord(
                Facts(isWindows: false, isMacOS: true, new Version(15, 0), Architecture.Arm64),
                CreateTarget(repo, GameProjectPaths.Mac));
            Assert.False(record.Passed);

            var render = RecorderPlatformPreflight.EvaluateForRender(
                Facts(isWindows: false, isMacOS: true, new Version(15, 0), Architecture.Arm64),
                CreateTarget(repo, GameProjectPaths.Mac),
                ffmpegResolver: () => "/usr/local/bin/ffmpeg",
                ffprobeResolver: () => "/usr/local/bin/ffprobe");
            Assert.True(render.Passed);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void EvaluateForRender_WindowsWithApphostAndFfprobe_PassesWithoutEncoderGate()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Windows);
        WriteWindowsApphost(repo, GameProjectPaths.Windows);
        try
        {
            var result = RecorderPlatformPreflight.EvaluateForRender(
                Facts(isWindows: true, isMacOS: false, new Version(10, 0), Architecture.X64),
                CreateTarget(repo, GameProjectPaths.Windows),
                ffprobeResolver: () => "C:\\ffmpeg\\bin\\ffprobe.exe");

            Assert.True(result.Passed);
            Assert.All(result.Gates, gate => Assert.True(gate.Passed));
            Assert.Contains(result.Gates, gate => gate.Name == "ffprobe on PATH");
            Assert.DoesNotContain(result.Gates, gate => gate.Name == "ffmpeg on PATH");
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void EvaluateForRender_WindowsWithoutFfprobe_FailsToolGate()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Windows);
        WriteWindowsApphost(repo, GameProjectPaths.Windows);
        try
        {
            var result = RecorderPlatformPreflight.EvaluateForRender(
                Facts(isWindows: true, isMacOS: false, new Version(10, 0), Architecture.X64),
                CreateTarget(repo, GameProjectPaths.Windows),
                ffprobeResolver: () => null);

            Assert.False(result.Passed);
            var gate = FailedGate(result, "ffprobe on PATH");
            Assert.Contains("FFmpeg", gate.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void EvaluateForRender_UnsupportedPlatform_FailsRenderPlatformGate()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        try
        {
            var result = RecorderPlatformPreflight.EvaluateForRender(
                Facts(isWindows: false, isMacOS: false, new Version(0, 0), Architecture.X64),
                CreateTarget(repo, GameProjectPaths.Mac));

            Assert.False(result.Passed);
            var gate = FailedGate(result, "Platform");
            Assert.Contains("render", gate.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Delete(repo);
        }
    }

    /// <summary>
    /// HPA-1020 Linux render: the DesktopGL game project (the Mac csproj)
    /// with its TFM-pinned executable Debug apphost, a DISPLAY, and full
    /// PATH ffmpeg/ffprobe — and none of the OBS/bundled decoder gates.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    [Fact]
    public void EvaluateForRender_LinuxWithAllGates_ShouldPassWithoutBundledGates()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        try
        {
            var result = EvaluateLinuxRender(repo);

            Assert.True(result.Passed);
            Assert.All(result.Gates, gate => Assert.True(gate.Passed));
            Assert.Null(result.MacRuntimeDirectory);
            Assert.DoesNotContain(result.Gates, gate => gate.Name.StartsWith("Bundled", StringComparison.Ordinal));
            Assert.Contains(result.Gates, gate => gate.Name == "DISPLAY");
            Assert.Contains(result.Gates, gate => gate.Name == "ffmpeg on PATH");
            Assert.Contains(result.Gates, gate => gate.Name == "ffprobe on PATH");
        }
        finally
        {
            Delete(repo);
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void EvaluateForRender_LinuxWithoutDisplay_ShouldFailDisplayGateWithXvfbGuidance()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        try
        {
            var result = EvaluateLinuxRender(repo, display: null);

            Assert.False(result.Passed);
            var gate = FailedGate(result, "DISPLAY");
            Assert.Contains("xvfb", gate.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void EvaluateForRender_LinuxWithoutApphost_ShouldFailDebugOutputGateBeforeLaunch()
    {
        // The managed DLL alone must not satisfy preflight: dotnet run
        // --no-build executes the native apphost, so a missing apphost would
        // fail at process launch after the sandbox is already created.
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteManagedAssembly(repo, GameProjectPaths.Mac);
        try
        {
            var result = EvaluateLinuxRender(repo);

            Assert.False(result.Passed);
            var gate = FailedGate(result, "Debug output");
            Assert.Contains("Debug output", gate.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void EvaluateForRender_LinuxWithoutFfmpeg_ShouldFailToolGate()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        try
        {
            var result = EvaluateLinuxRender(repo, ffmpeg: null);

            Assert.False(result.Passed);
            FailedGate(result, "ffmpeg on PATH");
            Assert.True(Assert.Single(result.Gates, gate => gate.Name == "ffprobe on PATH").Passed);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void EvaluateForRender_LinuxWithoutFfprobe_ShouldFailToolGate()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        WriteApphost(repo, GameProjectPaths.Mac);
        try
        {
            var result = EvaluateLinuxRender(repo, ffprobe: null);

            Assert.False(result.Passed);
            var gate = FailedGate(result, "ffprobe on PATH");
            Assert.Contains("FFmpeg", gate.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void EvaluateForRender_LinuxWithWindowsProject_ShouldFailProjectGate()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Windows);
        WriteWindowsApphost(repo, GameProjectPaths.Windows);
        try
        {
            var result = RecorderPlatformPreflight.EvaluateForRender(
                Facts(isWindows: false, isMacOS: false, new Version(6, 8), Architecture.X64, isLinux: true),
                CreateTarget(repo, GameProjectPaths.Windows),
                ffmpegResolver: () => "/usr/bin/ffmpeg",
                ffprobeResolver: () => "/usr/bin/ffprobe",
                displayResolver: () => ":99");

            Assert.False(result.Passed);
            FailedGate(result, "Linux game project");
        }
        finally
        {
            Delete(repo);
        }
    }

    /// <summary>
    /// HPA-1020: record/doctor stay explicitly Windows/macOS-only even though
    /// render now launches on Linux.
    /// </summary>
    [Trait("Category", "LinuxCase")]
    [Fact]
    public void EvaluateForRecord_LinuxFacts_ShouldRejectPlatform()
    {
        var repo = CreateFakeRepo(GameProjectPaths.Mac);
        try
        {
            var result = RecorderPlatformPreflight.EvaluateForRecord(
                Facts(isWindows: false, isMacOS: false, new Version(6, 8), Architecture.X64, isLinux: true),
                CreateTarget(repo, GameProjectPaths.Mac));

            Assert.False(result.Passed);
            var gate = FailedGate(result, "Platform");
            Assert.Contains("Windows and macOS only", gate.Detail);
        }
        finally
        {
            Delete(repo);
        }
    }

    private static RecorderPlatformPreflightResult EvaluateLinuxRender(
        string repo,
        string? display = ":99",
        string? ffmpeg = "/usr/bin/ffmpeg",
        string? ffprobe = "/usr/bin/ffprobe")
        => RecorderPlatformPreflight.EvaluateForRender(
            Facts(isWindows: false, isMacOS: false, new Version(6, 8), Architecture.X64, isLinux: true),
            CreateTarget(repo, GameProjectPaths.Mac),
            ffmpegResolver: () => ffmpeg,
            ffprobeResolver: () => ffprobe,
            displayResolver: () => display);
}
