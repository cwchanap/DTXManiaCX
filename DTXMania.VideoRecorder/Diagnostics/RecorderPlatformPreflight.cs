using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DTXMania.Automation.Process;
using DTXMania.VideoRecorder.Media;
using DTXMania.VideoRecorder.Workflow;

namespace DTXMania.VideoRecorder.Diagnostics;

internal sealed record RecorderPlatformFacts(
    bool IsWindows,
    bool IsMacOS,
    bool IsLinux,
    Version OsVersion,
    Architecture ProcessArchitecture);

internal sealed record RecorderPreflightGate(
    string Name,
    bool Passed,
    string Detail);

internal sealed record RecorderPlatformPreflightResult(
    IReadOnlyList<RecorderPreflightGate> Gates,
    string? MacRuntimeDirectory)
{
    public bool Passed => Gates.All(gate => gate.Passed);
}

/// <summary>
/// Shared record/doctor preflight for the native recorder launch
/// environment. HPA-515 recorder certification requires the bundled
/// osx-arm64 Debug runtime; a working PATH FFmpeg is deliberately not
/// accepted as evidence. Because <c>record</c> launches with
/// <c>dotnet run --no-build --configuration Debug</c> on every platform,
/// preflight certifies the exact Debug output artifact that launch will
/// execute. The Mac project is a net10.0 <c>WinExe</c> with the SDK default
/// <c>UseAppHost=true</c>, so <c>dotnet run --no-build</c> executes the
/// native apphost (<c>&lt;AssemblyName&gt;</c>, no extension on macOS) — not
/// the managed DLL. The Windows project is a net10.0-windows <c>WinExe</c>
/// with the same SDK default, so its apphost is
/// <c>&lt;AssemblyName&gt;.exe</c>. The "Debug output" gate therefore
/// certifies the apphost itself (existence + executable bit on macOS;
/// existence on Windows, which has no executable bit), since a
/// missing/non-executable apphost would pass a DLL-only gate and then fail
/// at process launch after the sandbox is already created. The Debug output
/// directory is resolved from the project's <c>&lt;TargetFramework&gt;</c>
/// rather than by enumerating <c>bin/Debug</c> framework directories (a
/// stale previous TFM could otherwise satisfy preflight while the current
/// project has no runnable Debug output).
/// </summary>
internal static class RecorderPlatformPreflight
{
    internal const string MacRuntimeRecoveryCommand =
        "dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj --configuration Debug";

    internal const string WindowsRuntimeRecoveryCommand =
        "dotnet build DTXMania.Game/DTXMania.Game.Windows.csproj --configuration Debug";

    private static readonly Regex TargetFrameworkRegex = new(
        @"<TargetFramework>\s*([^<\s]+)\s*</TargetFramework>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static RecorderPlatformFacts CaptureFacts() => new(
        OperatingSystem.IsWindows(),
        OperatingSystem.IsMacOS(),
        OperatingSystem.IsLinux(),
        CaptureOsVersion(),
        RuntimeInformation.ProcessArchitecture);

    /// <summary>
    /// Evaluates the platform gates. The "Game project exists" gate is
    /// common to Windows and macOS so doctor cannot report success when the
    /// resolved project is missing on either platform. Windows certifies the
    /// Debug output apphost (<c>&lt;AssemblyName&gt;.exe</c>) in the exact
    /// <c>bin/Debug/&lt;TargetFramework&gt;</c> directory
    /// <c>--no-build</c> will launch, with no native-runtime, version, or
    /// architecture rejection; macOS must be 15+ on Apple Silicon with the
    /// Mac project and a usable bundled runtime in the exact Debug output
    /// directory <c>--no-build</c> will launch. The 15+ floor is .NET 10's
    /// currently supported macOS minimum — macOS 14 reached Apple EOL in
    /// September 2026 and macOS 13 was never a .NET 10 target — and it
    /// subsumes the ScreenCaptureKit application-audio requirement of
    /// macOS 13+.
    /// </summary>
    internal static RecorderPlatformPreflightResult Evaluate(
        RecorderPlatformFacts facts,
        ResolvedRecorderTarget target)
        => EvaluateForRecord(facts, target);

    /// <summary>
    /// Record/doctor gates (unchanged native policy): game project presence,
    /// platform Debug output apphost certification and, on macOS, the
    /// supported 15+/arm64 scope plus the bundled runtime the OBS workflow
    /// certifies. No PATH FFmpeg acceptance: a working PATH FFmpeg is
    /// deliberately not evidence for record.
    /// </summary>
    internal static RecorderPlatformPreflightResult EvaluateForRecord(
        RecorderPlatformFacts facts,
        ResolvedRecorderTarget target)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(target);

        var projectPath = Path.GetFullPath(target.Target.Path);
        var commonGates = new[]
        {
            new RecorderPreflightGate(
                "Game project exists",
                File.Exists(projectPath),
                projectPath),
        };

        if (facts.IsWindows)
        {
            return new RecorderPlatformPreflightResult(
                commonGates.Concat(EvaluateWindowsGates(projectPath)).ToArray(),
                null);
        }

        if (!facts.IsMacOS)
        {
            return new RecorderPlatformPreflightResult(
                commonGates
                    .Append(new RecorderPreflightGate(
                        "Platform",
                        Passed: false,
                        Detail: "dtx-video record is supported on Windows and macOS only."))
                    .ToArray(),
                null);
        }

        var projectDirectory = Path.GetDirectoryName(projectPath) ?? string.Empty;
        var debugOutputResolution = ResolveDebugOutputDirectory(projectPath, projectDirectory);
        var debugOutputDirectory = debugOutputResolution.Directory;
        var runtimeDirectory = Path.Combine(debugOutputDirectory, "runtimes", "osx-arm64", "MMTools");
        // dotnet run --no-build on a net10.0 WinExe with UseAppHost=true (the
        // SDK default for executable projects) executes the native apphost,
        // not the managed DLL. The apphost is named after the assembly with
        // no extension on macOS. Certify the apphost itself so a
        // missing/non-executable apphost cannot pass preflight and then fail
        // at process launch after the sandbox is created.
        var apphost = Path.Combine(debugOutputDirectory, ApphostName(projectPath));

        var macGates = new List<RecorderPreflightGate>
        {
            new RecorderPreflightGate(
                "macOS >= 15",
                facts.OsVersion.Major >= 15,
                $"found macOS {facts.OsVersion}"),
            new RecorderPreflightGate(
                "Apple Silicon (arm64)",
                facts.ProcessArchitecture == Architecture.Arm64,
                $"process architecture is {facts.ProcessArchitecture}"),
            new RecorderPreflightGate(
                "Mac game project",
                IsMacProject(projectPath),
                projectPath),
        };

        if (debugOutputResolution.TargetFramework is null)
        {
            // Target-framework resolution failed (project missing, IO error,
            // or no <TargetFramework> element). The bin/Debug fallback below
            // is retained only to name a diagnostic location in
            // MacRuntimeDirectory and the gate detail; the runtime/output
            // gates are deliberately not evaluated so a stale
            // bin/Debug/<previous-TFM> directory cannot satisfy preflight
            // when the current project's TFM is unreadable.
            macGates.Add(new RecorderPreflightGate(
                "Target framework",
                Passed: false,
                Detail: $"Could not read <TargetFramework> from '{projectPath.Replace('\\', '/')}'. "
                    + $"Diagnostic fallback Debug output directory is '{debugOutputDirectory.Replace('\\', '/')}'; "
                    + $"build the project so a readable <TargetFramework> is present."));
        }
        else
        {
            macGates.Add(new RecorderPreflightGate(
                "Debug output",
                IsUsableRuntimeBinary(apphost),
                DescribeRuntimeBinary(apphost, MacRuntimeRecoveryCommand)));
            macGates.Add(new RecorderPreflightGate(
                "Bundled ffmpeg",
                IsUsableRuntimeBinary(Path.Combine(runtimeDirectory, "ffmpeg")),
                DescribeRuntimeBinary(Path.Combine(runtimeDirectory, "ffmpeg"), MacRuntimeRecoveryCommand)));
            macGates.Add(new RecorderPreflightGate(
                "Bundled ffprobe",
                IsUsableRuntimeBinary(Path.Combine(runtimeDirectory, "ffprobe")),
                DescribeRuntimeBinary(Path.Combine(runtimeDirectory, "ffprobe"), MacRuntimeRecoveryCommand)));
        }

        return new RecorderPlatformPreflightResult(
            commonGates.Concat(macGates).ToArray(),
            runtimeDirectory);
    }

    /// <summary>
    /// Render gates: the shared TFM/apphost launch certification plus PATH
    /// media tools. Render never inherits the OBS/bundled decoder
    /// certification gates — Windows requires ffprobe on PATH for CLI
    /// verification while the game's capable bundled pair remains the
    /// encoder authority, macOS requires full PATH ffmpeg/ffprobe, and Linux
    /// (DesktopGL under Xvfb/llvmpipe) requires the Mac game project's Debug
    /// apphost, a DISPLAY, and full PATH ffmpeg/ffprobe.
    /// The supported macOS 15+/Apple Silicon scope is retained.
    /// Tool and DISPLAY resolvers are injectable so tests stay hermetic without
    /// process-global PATH mutation.
    /// </summary>
    internal static RecorderPlatformPreflightResult EvaluateForRender(
        RecorderPlatformFacts facts,
        ResolvedRecorderTarget target,
        Func<string?>? ffmpegResolver = null,
        Func<string?>? ffprobeResolver = null,
        Func<string?>? displayResolver = null)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(target);

        ffmpegResolver ??= FindFfmpegOnPath;
        ffprobeResolver ??= RecordingArtifactVerifier.FindFfprobeOnPath;
        displayResolver ??= () => Environment.GetEnvironmentVariable("DISPLAY");

        var projectPath = Path.GetFullPath(target.Target.Path);
        var commonGates = new[]
        {
            new RecorderPreflightGate(
                "Game project exists",
                File.Exists(projectPath),
                projectPath),
        };

        if (facts.IsWindows)
        {
            var windowsGates = new List<RecorderPreflightGate>(
                EvaluateWindowsGates(projectPath));
            var ffprobePath = ffprobeResolver();
            windowsGates.Add(new RecorderPreflightGate(
                "ffprobe on PATH",
                !string.IsNullOrWhiteSpace(ffprobePath),
                string.IsNullOrWhiteSpace(ffprobePath)
                    ? "ffprobe is required on PATH for dtx-video render verification; install a full FFmpeg build."
                    : ffprobePath));
            return new RecorderPlatformPreflightResult(
                commonGates.Concat(windowsGates).ToArray(),
                null);
        }

        if (!facts.IsMacOS)
        {
            if (facts.IsLinux)
            {
                return EvaluateLinuxRenderGates(
                    projectPath,
                    ffmpegResolver,
                    ffprobeResolver,
                    displayResolver);
            }

            return new RecorderPlatformPreflightResult(
                commonGates
                    .Append(new RecorderPreflightGate(
                        "Platform",
                        Passed: false,
                        Detail: "dtx-video render is supported on Windows, macOS and Linux only."))
                    .ToArray(),
                null);
        }

        var projectDirectory = Path.GetDirectoryName(projectPath) ?? string.Empty;
        var debugOutputResolution = ResolveDebugOutputDirectory(projectPath, projectDirectory);
        var debugOutputDirectory = debugOutputResolution.Directory;
        var apphost = Path.Combine(debugOutputDirectory, ApphostName(projectPath));

        var macGates = new List<RecorderPreflightGate>
        {
            new RecorderPreflightGate(
                "macOS >= 15",
                facts.OsVersion.Major >= 15,
                $"found macOS {facts.OsVersion}"),
            new RecorderPreflightGate(
                "Apple Silicon (arm64)",
                facts.ProcessArchitecture == Architecture.Arm64,
                $"process architecture is {facts.ProcessArchitecture}"),
            new RecorderPreflightGate(
                "Mac game project",
                IsMacProject(projectPath),
                projectPath),
        };

        if (debugOutputResolution.TargetFramework is null)
        {
            macGates.Add(new RecorderPreflightGate(
                "Target framework",
                Passed: false,
                Detail: $"Could not read <TargetFramework> from '{projectPath.Replace('\\', '/')}'. "
                    + $"Diagnostic fallback Debug output directory is '{debugOutputDirectory.Replace('\\', '/')}'; "
                    + $"build the project so a readable <TargetFramework> is present."));
        }
        else
        {
            macGates.Add(new RecorderPreflightGate(
                "Debug output",
                IsUsableRuntimeBinary(apphost),
                DescribeRuntimeBinary(apphost, MacRuntimeRecoveryCommand)));
        }

        var ffmpegPath = ffmpegResolver();
        macGates.Add(new RecorderPreflightGate(
            "ffmpeg on PATH",
            !string.IsNullOrWhiteSpace(ffmpegPath),
            string.IsNullOrWhiteSpace(ffmpegPath)
                ? "ffmpeg is required on PATH for dtx-video render; install a full FFmpeg build."
                : ffmpegPath));
        var renderFfprobePath = ffprobeResolver();
        macGates.Add(new RecorderPreflightGate(
            "ffprobe on PATH",
            !string.IsNullOrWhiteSpace(renderFfprobePath),
            string.IsNullOrWhiteSpace(renderFfprobePath)
                ? "ffprobe is required on PATH for dtx-video render verification; install a full FFmpeg build."
                : renderFfprobePath));

        return new RecorderPlatformPreflightResult(
            commonGates.Concat(macGates).ToArray(),
            null);
    }

    /// <summary>
    /// Linux render gates (HPA-1020): the DesktopGL game project (the Mac
    /// csproj, which is the already-proven net10.0 DesktopGL build) with its
    /// TFM-pinned Debug apphost, a DISPLAY for Xvfb/llvmpipe, and full PATH
    /// ffmpeg/ffprobe. Render never inherits the OBS/bundled decoder
    /// certification gates. Resolvers are injectable so tests stay hermetic.
    /// </summary>
    private static RecorderPlatformPreflightResult EvaluateLinuxRenderGates(
        string projectPath,
        Func<string?> ffmpegResolver,
        Func<string?> ffprobeResolver,
        Func<string?> displayResolver)
    {
        var commonGates = new[]
        {
            new RecorderPreflightGate(
                "Game project exists",
                File.Exists(projectPath),
                projectPath),
        };

        var projectDirectory = Path.GetDirectoryName(projectPath) ?? string.Empty;
        var debugOutputResolution = ResolveDebugOutputDirectory(projectPath, projectDirectory);
        var debugOutputDirectory = debugOutputResolution.Directory;
        var apphost = Path.Combine(debugOutputDirectory, ApphostName(projectPath));

        var linuxGates = new List<RecorderPreflightGate>
        {
            new RecorderPreflightGate(
                "Linux game project",
                IsMacProject(projectPath),
                projectPath),
        };

        if (debugOutputResolution.TargetFramework is null)
        {
            linuxGates.Add(new RecorderPreflightGate(
                "Target framework",
                Passed: false,
                Detail: $"Could not read <TargetFramework> from '{projectPath.Replace('\\', '/')}'. "
                    + $"Diagnostic fallback Debug output directory is '{debugOutputDirectory.Replace('\\', '/')}'; "
                    + $"build the project so a readable <TargetFramework> is present."));
        }
        else
        {
            linuxGates.Add(new RecorderPreflightGate(
                "Debug output",
                IsUsableRuntimeBinary(apphost),
                DescribeRuntimeBinary(apphost, MacRuntimeRecoveryCommand)));
        }

        var display = displayResolver();
        linuxGates.Add(new RecorderPreflightGate(
            "DISPLAY",
            !string.IsNullOrWhiteSpace(display),
            string.IsNullOrWhiteSpace(display)
                ? "DISPLAY is not set; run dtx-video render under Xvfb "
                    + "(e.g. xvfb-run -a -s \"-screen 0 1280x720x24\")."
                : display));

        var ffmpegPath = ffmpegResolver();
        linuxGates.Add(new RecorderPreflightGate(
            "ffmpeg on PATH",
            !string.IsNullOrWhiteSpace(ffmpegPath),
            string.IsNullOrWhiteSpace(ffmpegPath)
                ? "ffmpeg is required on PATH for dtx-video render; install a full FFmpeg build."
                : ffmpegPath));

        var ffprobePath = ffprobeResolver();
        linuxGates.Add(new RecorderPreflightGate(
            "ffprobe on PATH",
            !string.IsNullOrWhiteSpace(ffprobePath),
            string.IsNullOrWhiteSpace(ffprobePath)
                ? "ffprobe is required on PATH for dtx-video render verification; install a full FFmpeg build."
                : ffprobePath));

        return new RecorderPlatformPreflightResult(
            commonGates.Concat(linuxGates).ToArray(),
            null);
    }

    /// <summary>
    /// Resolves a dotless ffmpeg binary from PATH. The sibling verifier owns
    /// the ffprobe resolver; render keeps this ffmpeg-only lookup local
    /// rather than widening the verifier's surface.
    /// </summary>
    internal static string? FindFfmpegOnPath()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, "ffmpeg");
            if (RecordingArtifactVerifier.IsRunnableFile(candidate))
                return candidate;
        }

        return null;
    }

    private static bool IsMacProject(string projectPath)
        => projectPath.Replace('\\', '/')
            .EndsWith(GameProjectPaths.Mac, StringComparison.Ordinal);

    /// <summary>
    /// Windows-only gates. <c>dotnet run --no-build</c> on a net10.0-windows
    /// <c>WinExe</c> with the SDK default <c>UseAppHost=true</c> executes the
    /// native apphost (<c>&lt;AssemblyName&gt;.exe</c>), not the managed DLL.
    /// The "Debug output" gate certifies that apphost in the TFM-pinned
    /// <c>bin/Debug</c> directory so a clean checkout cannot pass preflight
    /// and then fail at process launch after the sandbox is created — the
    /// same ordering guarantee the Mac gates provide. When the project's
    /// <c>&lt;TargetFramework&gt;</c> is unreadable, a failed "Target
    /// framework" gate replaces the "Debug output" gate so a stale
    /// <c>bin/Debug</c> directory cannot satisfy preflight.
    /// </summary>
    private static IEnumerable<RecorderPreflightGate> EvaluateWindowsGates(string projectPath)
    {
        var projectDirectory = Path.GetDirectoryName(projectPath) ?? string.Empty;
        var debugOutputResolution = ResolveDebugOutputDirectory(projectPath, projectDirectory);
        var debugOutputDirectory = debugOutputResolution.Directory;
        var apphost = Path.Combine(debugOutputDirectory, WindowsApphostName(projectPath));

        if (debugOutputResolution.TargetFramework is null)
        {
            // Target-framework resolution failed (project missing, IO error,
            // or no <TargetFramework> element). The fallback directory is
            // retained only to name a diagnostic location in the gate detail;
            // the Debug output gate is deliberately not evaluated so a stale
            // bin/Debug directory cannot satisfy preflight when the current
            // project's TFM is unreadable.
            yield return new RecorderPreflightGate(
                "Target framework",
                Passed: false,
                Detail: $"Could not read <TargetFramework> from '{projectPath.Replace('\\', '/')}'. "
                    + $"Diagnostic fallback Debug output directory is '{debugOutputDirectory.Replace('\\', '/')}'; "
                    + $"build the project so a readable <TargetFramework> is present.");
            yield break;
        }

        yield return new RecorderPreflightGate(
            "Debug output",
            IsUsableRuntimeBinary(apphost),
            DescribeRuntimeBinary(apphost, WindowsRuntimeRecoveryCommand));
    }

    /// <summary>
    /// Derives the native apphost file name that
    /// <c>dotnet run --no-build</c> executes for a net10.0 <c>WinExe</c>
    /// project with the SDK default <c>UseAppHost=true</c>. The apphost is
    /// named after the assembly with no extension on macOS. This matches the
    /// default MSBuild assembly name for a single-target project that does
    /// not override <c>&lt;AssemblyName&gt;</c>.
    /// </summary>
    private static string ApphostName(string projectPath)
        => Path.GetFileNameWithoutExtension(projectPath);

    /// <summary>
    /// Derives the native Windows apphost file name that
    /// <c>dotnet run --no-build</c> executes for a net10.0-windows
    /// <c>WinExe</c> project with the SDK default <c>UseAppHost=true</c>:
    /// <c>&lt;AssemblyName&gt;.exe</c>.
    /// </summary>
    private static string WindowsApphostName(string projectPath)
        => Path.GetFileNameWithoutExtension(projectPath) + ".exe";

    /// <summary>
    /// Resolves the single Debug output directory that
    /// <c>dotnet run --no-build --configuration Debug</c> will launch, by
    /// reading <c>&lt;TargetFramework&gt;</c> from the project file. This
    /// intentionally does not enumerate <c>bin/Debug</c> framework
    /// directories: a stale previous TFM could otherwise satisfy preflight
    /// while the current project has no runnable Debug output. When the
    /// project file or target framework cannot be read,
    /// <see cref="DebugOutputResolution.TargetFramework"/> is null and the
    /// returned <see cref="DebugOutputResolution.Directory"/> falls back to
    /// the <c>bin/Debug</c> root — deliberately not a fabricated TFM
    /// subdirectory, which would hardcode a framework name that drifts on
    /// every retarget and is wrong for TFMs like <c>net10.0-windows</c>.
    /// The fallback keeps downstream diagnostic strings (gate detail,
    /// <see cref="RecorderPlatformPreflightResult.MacRuntimeDirectory"/>)
    /// naming a real location; the caller must add a failed gate in that
    /// case rather than relying on the fallback directory to satisfy
    /// runtime/output gates, since a stale <c>bin/Debug/&lt;TFM&gt;</c>
    /// directory could otherwise pass those <see cref="File.Exists"/> checks.
    /// </summary>
    private static DebugOutputResolution ResolveDebugOutputDirectory(
        string projectPath,
        string projectDirectory)
    {
        var targetFramework = ReadTargetFramework(projectPath);
        var binDebug = Path.Combine(projectDirectory, "bin", "Debug");
        return new DebugOutputResolution(
            targetFramework is null ? binDebug : Path.Combine(binDebug, targetFramework),
            targetFramework);
    }

    private sealed record DebugOutputResolution(
        string Directory,
        string? TargetFramework);

    private static string? ReadTargetFramework(string projectPath)
    {
        if (!File.Exists(projectPath))
            return null;
        string projectXml;
        try
        {
            projectXml = File.ReadAllText(projectPath);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        var match = TargetFrameworkRegex.Match(projectXml);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static bool IsUsableRuntimeBinary(string path)
        => File.Exists(path) && IsExecutable(path);

    private static string DescribeRuntimeBinary(string path, string recoveryCommand)
        => File.Exists(path) && IsExecutable(path)
            ? path
            : $"'{path}' is missing or not executable. Build the Debug output first: {recoveryCommand}";

    private static bool IsExecutable(string path)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            // The host filesystem has no executable bit (e.g. Windows CI
            // evaluating synthetic macOS facts); existence is the strongest
            // check available there.
            return true;
        }

        var mode = File.GetUnixFileMode(path);
        return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    private static Version CaptureOsVersion()
    {
        // On .NET 5+ (this project targets net10.0), Environment.OSVersion
        // returns the macOS product version directly (e.g. macOS 26 reports
        // 26.5.2), not the Darwin kernel version. The "macOS >= 15" gate
        // therefore compares product versions without any Darwin conversion.
        return Environment.OSVersion.Version;
    }
}
