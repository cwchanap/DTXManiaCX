using System.Diagnostics;
using System.Text.Json;

namespace DTXMania.VideoRecorder.Media;

internal sealed record RecordingArtifactVerification(
    string RawPath,
    string PublishedPath,
    string? Warning)
{
    public string? VerifierWarning => Warning;
}

/// <summary>
/// The sole owner of recorder artifact policy. Raw capture paths are checked
/// here, optional local media inspection happens here, and publication is a
/// non-destructive copy from the raw file.
/// </summary>
internal sealed class RecordingArtifactVerifier
{
    private static readonly TimeSpan DefaultExternalIoTimeout = TimeSpan.FromSeconds(15);

    private readonly TimeSpan _externalIoTimeout;
    private readonly Func<string?> _ffprobePathResolver;
    private readonly bool _requireFfprobe;
    private readonly bool _requireFinalizedMp4;

    public RecordingArtifactVerifier()
        : this(DefaultExternalIoTimeout, FindFfprobeOnPath, requireFfprobe: false)
    {
    }

    public RecordingArtifactVerifier(
        TimeSpan externalIoTimeout,
        Func<string?>? ffprobePathResolver = null,
        bool requireFfprobe = false,
        bool requireFinalizedMp4 = false)
    {
        if (externalIoTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(externalIoTimeout));

        _externalIoTimeout = externalIoTimeout;
        _ffprobePathResolver = ffprobePathResolver ?? FindFfprobeOnPath;
        _requireFfprobe = requireFfprobe;
        _requireFinalizedMp4 = requireFinalizedMp4;
    }

    internal RecordingArtifactVerifier(
        Func<string?> ffprobePathResolver,
        TimeSpan? externalIoTimeout = null,
        bool requireFfprobe = false,
        bool requireFinalizedMp4 = false)
        : this(externalIoTimeout ?? DefaultExternalIoTimeout, ffprobePathResolver, requireFfprobe, requireFinalizedMp4)
    {
        ArgumentNullException.ThrowIfNull(ffprobePathResolver);
    }

    public async Task<RecordingArtifactVerification> VerifyAndPublishAsync(
        string rawPath,
        string captureRoot,
        string publishDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(captureRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(publishDirectory);

        var containedRawPath = EnsureContained(rawPath, captureRoot);
        if (!File.Exists(containedRawPath))
        {
            throw new InvalidOperationException(
                $"Raw capture output file was not found: '{containedRawPath}'.");
        }

        var rawInfo = new FileInfo(containedRawPath);
        if (rawInfo.Length <= 0)
        {
            throw new InvalidOperationException(
                $"Raw capture output file is empty: '{containedRawPath}'.");
        }

        // Finalized-MP4 policy is render-only: record keeps accepting
        // whatever container OBS is configured with (MKV/MOV/FLV/...), as it
        // did before the offline render path shared this verifier.
        if (_requireFinalizedMp4 &&
            !string.Equals(rawInfo.Extension, ".mp4", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Raw capture output file is not a finalized MP4: '{containedRawPath}'.");
        }

        if (_requireFinalizedMp4 &&
            rawInfo.Name.Contains(".partial.", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Raw capture output file is a partial capture, not a finalized MP4: '{containedRawPath}'.");
        }

        var warning = await VerifyMediaStreamsAsync(containedRawPath, cancellationToken)
            .ConfigureAwait(false);

        var publishRoot = Path.GetFullPath(publishDirectory);
        Directory.CreateDirectory(publishRoot);
        var fileName = Path.GetFileName(containedRawPath);
        if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or "..")
        {
            throw new InvalidOperationException(
                $"Raw capture output path does not contain a file name: '{containedRawPath}'.");
        }

        var destination = Path.Combine(publishRoot, fileName);
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            throw new InvalidOperationException(
                $"Published artifact collision: destination '{destination}' already exists.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        // Stage under a temporary name and publish with ONE commit point
        // (no-overwrite move): a late Ctrl+C or a post-copy failure must
        // never leave a published MP4 behind. The raw capture is only ever
        // read; the OBS contract (raw untouched, publication is a copy) holds.
        var stagingPath = destination + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            // Cancellable chunked copy (CopyToAsync observes the token per
            // chunk): a late Ctrl+C aborts the staged copy instead of always
            // running it to completion. CreateNew keeps the no-overwrite
            // guarantee File.Copy would give the staging name.
            await using (var source = File.OpenRead(containedRawPath))
            await using (var staging = new FileStream(
                stagingPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 65536,
                useAsync: true))
            {
                await source.CopyToAsync(staging, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(stagingPath, destination, overwrite: false);
        }
        catch
        {
            TryDeleteFile(stagingPath);
            throw;
        }
        return new RecordingArtifactVerification(containedRawPath, destination, warning);
    }

    private async Task<string?> VerifyMediaStreamsAsync(
        string rawPath,
        CancellationToken cancellationToken)
    {
        var ffprobePath = _ffprobePathResolver();
        if (string.IsNullOrWhiteSpace(ffprobePath))
        {
            if (_requireFfprobe)
            {
                throw new InvalidOperationException(
                    "ffprobe is required for verification but was not found on PATH.");
            }

            return "ffprobe unavailable on PATH; media stream validation skipped.";
        }

        var startInfo = CreateFfprobeStartInfo(ffprobePath, rawPath);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Unable to start ffprobe.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_externalIoTimeout);
            var standardOutput = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var standardError = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await Task.WhenAll(
                        standardOutput,
                        standardError,
                        process.WaitForExitAsync(timeout.Token))
                    .ConfigureAwait(false);
            }
            catch
            {
                TryKill(process);
                throw;
            }

            var output = await standardOutput.ConfigureAwait(false);
            var error = await standardError.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"ffprobe failed while validating '{rawPath}' (exit code {process.ExitCode}): {error}");
            }

            if (!ContainsAudioAndVideo(output))
            {
                throw new InvalidOperationException(
                    "ffprobe output must contain at least one video and one audio stream.");
            }

            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"ffprobe did not finish within {_externalIoTimeout}.");
        }
    }

    private static bool ContainsAudioAndVideo(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            if (!document.RootElement.TryGetProperty("streams", out var streams) ||
                streams.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var hasAudio = false;
            var hasVideo = false;
            foreach (var stream in streams.EnumerateArray())
            {
                if (!stream.TryGetProperty("codec_type", out var codecType) ||
                    codecType.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                hasAudio |= string.Equals(codecType.GetString(), "audio", StringComparison.OrdinalIgnoreCase);
                hasVideo |= string.Equals(codecType.GetString(), "video", StringComparison.OrdinalIgnoreCase);
            }

            return hasAudio && hasVideo;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static ProcessStartInfo CreateFfprobeStartInfo(string ffprobePath, string rawPath)
    {
        var arguments = new[]
        {
            "-v",
            "error",
            "-show_entries",
            "stream=codec_type",
            "-of",
            "json",
            rawPath
        };

        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        var extension = Path.GetExtension(ffprobePath);
        var isWindowsBatch = OperatingSystem.IsWindows() &&
            (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
             extension.Equals(".bat", StringComparison.OrdinalIgnoreCase));

        if (isWindowsBatch)
        {
            var batchArguments = new[] { ffprobePath }.Concat(arguments);
            foreach (var argument in batchArguments)
            {
                if (argument.Contains('%'))
                {
                    throw new InvalidOperationException(
                        $"Refusing to pass an argument containing a percent sign to the Windows " +
                        $"batch invocation of ffprobe ('{argument}'). Batch variable expansion via " +
                        $"ComSpec is unsafe for recorder-controlled paths such as capture%NAME%.mp4.");
                }
            }

            var command = string.Join(
                " ",
                batchArguments.Select(QuoteCommandArgument));
            startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            startInfo.Arguments = $"/d /s /c call {command}";
            return startInfo;
        }

        startInfo.FileName = ffprobePath;
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        return startInfo;
    }

    private static string QuoteCommandArgument(string value) =>
        "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string EnsureContained(string rawPath, string captureRoot)
    {
        // The verifier is the sole trust boundary for raw capture paths and the
        // design requires the capture backend to return a fully qualified path. Reject a
        // relative path before normalization: GetFullPath would silently fold
        // it against the recorder working directory, which could then pass or
        // fail containment based on where the recorder happened to run.
        if (!Path.IsPathFullyQualified(rawPath))
        {
            throw new InvalidOperationException(
                $"Raw capture output path '{rawPath}' must be a fully qualified path.");
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(captureRoot));
        var raw = Path.GetFullPath(rawPath);
        var relative = Path.GetRelativePath(root, raw);
        var escapes = Path.IsPathRooted(relative)
            || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        if (escapes)
        {
            throw new InvalidOperationException(
                $"Raw capture output path '{raw}' is outside configured capture output directory '{root}'.");
        }

        return raw;
    }

    // The only extensions CreateFfprobeStartInfo can actually launch on
    // Windows: native executables (.com/.exe, launched directly with
    // UseShellExecute=false) and .cmd/.bat shims (launched through cmd.exe).
    // PATHEXT on a stock Windows install also lists .vbs/.js/.wsf/.msc and
    // Python installers add .py/.pyw, but UseShellExecute=false does not
    // consult file associations, so selecting any of those would resolve a
    // file that Process.Start cannot launch. Keep this set aligned with the
    // invocation paths in CreateFfprobeStartInfo. Order matches stock Windows
    // PATHEXT precedence (.COM;.EXE;.BAT;.CMD) so the unset-PATHEXT fallback
    // resolves the same shim a stock install would.
    private static readonly string[] SupportedWindowsExtensions = { ".com", ".exe", ".cmd", ".bat" };

    // The single ffprobe PATH resolver used by both the verifier (during
    // recording) and the doctor command. Exposed as internal so doctor does
    // not maintain a second, narrower PATH-lookup policy that would report
    // .cmd/.bat shims as unavailable here while record actually invokes them.
    internal static string? FindFfprobeOnPath()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        // Probe extensions in precedence order: the bare name first (preserving
        // the original dotless-binary behavior), then Windows executable
        // extensions. On Windows, PATHEXT is filtered down to the extensions
        // CreateFfprobeStartInfo can actually launch (see
        // FilterSupportedWindowsExtensions); when it is unset we fall back to
        // .com/.exe/.cmd/.bat so the default resolver can still reach the batch
        // handling in CreateFfprobeStartInfo for ffprobe.cmd/ffprobe.bat shims.
        var extensions = GetExecutableExtensions();
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(directory, "ffprobe" + extension);
                if (IsRunnableFile(candidate))
                    return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is an executable file the game would
    /// accept: on Unix a file that merely exists without any execute bit is
    /// not runnable (mirrors the game's FfmpegRuntime.IsRunnableFile), so
    /// PATH resolution must skip it and keep searching instead of letting
    /// preflight pass and the game fail after sandbox creation.
    /// </summary>
    internal static bool IsRunnableFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            var mode = File.GetUnixFileMode(path);
            const UnixFileMode executable =
                UnixFileMode.UserExecute |
                UnixFileMode.GroupExecute |
                UnixFileMode.OtherExecute;
            return (mode & executable) != 0;
        }
        catch (PlatformNotSupportedException)
        {
            return true;
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static IReadOnlyList<string> GetExecutableExtensions()
    {
        // The bare name is always probed first to preserve the original
        // behavior for non-Windows platforms and for Windows directories that
        // ship a dotless ffprobe binary.
        var extensions = new List<string> { string.Empty };
        if (OperatingSystem.IsWindows())
        {
            var pathExt = Environment.GetEnvironmentVariable("PATHEXT");
            extensions.AddRange(FilterSupportedWindowsExtensions(pathExt));
        }

        return extensions;
    }

    // Pure projection of PATHEXT onto the extensions CreateFfprobeStartInfo can
    // actually launch. Exposed as internal for direct unit testing without env
    // var mutation (xUnit runs test classes in parallel). Returns the supported
    // extensions in their PATHEXT precedence order, deduplicated case-
    // insensitively. When PATHEXT is null/blank, falls back to the canonical
    // .com/.exe/.cmd/.bat order so the default resolver can still reach the
    // batch handling in CreateFfprobeStartInfo for ffprobe.cmd/ffprobe.bat
    // shims.
    internal static IReadOnlyList<string> FilterSupportedWindowsExtensions(string? pathExt)
    {
        if (string.IsNullOrWhiteSpace(pathExt))
            return SupportedWindowsExtensions;

        var filtered = new List<string>(capacity: SupportedWindowsExtensions.Length);
        foreach (var ext in pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = ext.Trim();
            if (trimmed.Length == 0)
                continue;

            if (!SupportedWindowsExtensions.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                continue;

            if (!filtered.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                filtered.Add(trimmed);
        }

        return filtered;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
