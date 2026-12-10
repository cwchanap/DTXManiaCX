using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Game.Lib.Offline;

/// <summary>Explicit validated ffmpeg/ffprobe pair used by offline capture.</summary>
public sealed record OfflineEncoderSelection(string FfmpegPath, string FfprobePath);

/// <summary>
/// Launch-only capability discovery for the offline render encoder (HPA-1019).
/// </summary>
/// <remarks>
/// Reuses <see cref="FfmpegRuntime"/>'s bundled-folder/PATH resolvers without
/// changing the shared FFMpegCore configuration. On Windows the existing bundled
/// pair is preferred when it is capable; otherwise (and on Linux/macOS) a full
/// pair from PATH is required. The selected pair is probed once with
/// <c>-encoders</c>, <c>-muxers</c> and <c>ffprobe -version</c>; an incapable or
/// missing pair fails startup with the checked paths and install guidance.
/// </remarks>
public static class OfflineEncoderDiscovery
{
    private const string InstallGuidance =
        "Install a full FFmpeg build with the libx264 encoder, the aac encoder and the mp4 "
        + "muxer, plus ffprobe on PATH (Windows: install a full build and add its bin directory "
        + "to PATH; macOS: brew install ffmpeg; Linux: install the ffmpeg package), then restart.";

    internal sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError);

    /// <summary>
    /// Resolves and validates the encoder pair for this host. Throws
    /// <see cref="InvalidOperationException"/> with actionable diagnostics when no
    /// capable pair is available.
    /// </summary>
    public static OfflineEncoderSelection Resolve() => Resolve(CreateCandidates(), RunCommand);

    internal static OfflineEncoderSelection Resolve(
        IReadOnlyList<(string FfmpegPath, string FfprobePath)> candidates,
        Func<string, IReadOnlyList<string>, CommandResult> run)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(run);

        var failures = new List<string>();
        foreach (var candidate in candidates)
        {
            var capabilityFailure = ValidatePair(candidate, run);
            if (capabilityFailure == null)
            {
                return new OfflineEncoderSelection(candidate.FfmpegPath, candidate.FfprobePath);
            }

            failures.Add(
                $"ffmpeg '{candidate.FfmpegPath}' / ffprobe '{candidate.FfprobePath}': {capabilityFailure}");
        }

        var checkedText = failures.Count == 0
            ? "No ffmpeg/ffprobe pair was found in the bundled runtime or on PATH."
            : "Checked: " + string.Join("; ", failures);
        throw new InvalidOperationException(
            "Offline render mode needs a usable FFmpeg encoder pair. "
            + checkedText
            + " "
            + InstallGuidance);
    }

    private static List<(string FfmpegPath, string FfprobePath)> CreateCandidates()
    {
        var candidates = new List<(string FfmpegPath, string FfprobePath)>();

        // Windows keeps the existing bundled pair as the first choice, but only if it
        // passes the capability probe below. Linux/macOS always use the full PATH pair:
        // the bundled macOS runtime is the decode-only LGPL build and must stay untouched.
        if (OperatingSystem.IsWindows())
        {
            var assemblyDirectory = Path.GetDirectoryName(
                typeof(OfflineEncoderDiscovery).Assembly.Location);
            var bundled = FfmpegRuntime.GetBundledPair(assemblyDirectory);
            if (bundled is { } bundledPair)
            {
                candidates.Add(bundledPair);
            }
        }

        var pathPair = FfmpegRuntime.FindPairOnPath(Environment.GetEnvironmentVariable("PATH"));
        // A pair is only a duplicate when BOTH executables match: PATH may
        // resolve the same ffmpeg with a working ffprobe the bundle lacks.
        if (pathPair is { } onPath
            && !candidates.Any(candidate => string.Equals(
                    candidate.FfmpegPath,
                    onPath.FfmpegPath,
                    StringComparison.OrdinalIgnoreCase)
                && string.Equals(
                    candidate.FfprobePath,
                    onPath.FfprobePath,
                    StringComparison.OrdinalIgnoreCase)))
        {
            candidates.Add(onPath);
        }

        return candidates;
    }

    /// <summary>
    /// Runs the one-shot capability probe. Returns null when the pair is capable,
    /// otherwise an actionable reason. Never throws for an ordinary probe failure.
    /// </summary>
    internal static string? ValidatePair(
        (string FfmpegPath, string FfprobePath) candidate,
        Func<string, IReadOnlyList<string>, CommandResult> run)
    {
        CommandResult probe;
        try
        {
            probe = run(candidate.FfprobePath, new[] { "-version" });
        }
        catch (Exception ex)
        {
            return $"ffprobe could not run: {ex.Message}";
        }

        if (probe.ExitCode != 0)
        {
            return $"ffprobe exited with code {probe.ExitCode}.";
        }

        CommandResult encoders;
        try
        {
            encoders = run(candidate.FfmpegPath, new[] { "-hide_banner", "-encoders" });
        }
        catch (Exception ex)
        {
            return $"ffmpeg could not run: {ex.Message}";
        }

        if (encoders.ExitCode != 0)
        {
            return $"ffmpeg exited with code {encoders.ExitCode}.";
        }

        if (!ContainsToken(encoders.StandardOutput, "libx264"))
        {
            return "the libx264 encoder is unavailable.";
        }

        if (!ContainsToken(encoders.StandardOutput, "aac"))
        {
            return "the aac encoder is unavailable.";
        }

        CommandResult muxers;
        try
        {
            muxers = run(candidate.FfmpegPath, new[] { "-hide_banner", "-muxers" });
        }
        catch (Exception ex)
        {
            return $"ffmpeg could not list muxers: {ex.Message}";
        }

        if (muxers.ExitCode != 0)
        {
            return $"ffmpeg -muxers exited with code {muxers.ExitCode}.";
        }

        if (!ContainsToken(muxers.StandardOutput, "mp4"))
        {
            return "the mp4 muxer is unavailable.";
        }

        return null;
    }

    internal static bool ContainsToken(string output, string token)
    {
        // ffmpeg capability listings put the capability flags first and the name in
        // the next whitespace-delimited column; descriptions may repeat a shorter
        // token (e.g. "aac_at  aac (AudioToolbox)"), so only the name column counts.
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.AsSpan().TrimEnd('\r');
            var index = 0;
            SkipWhitespace(line, ref index);
            if (index == line.Length)
            {
                continue;
            }

            SkipToken(line, ref index);
            SkipWhitespace(line, ref index);
            if (index == line.Length)
            {
                continue;
            }

            var nameStart = index;
            SkipToken(line, ref index);
            if (line[nameStart..index].SequenceEqual(token.AsSpan()))
            {
                return true;
            }
        }

        return false;
    }

    private static void SkipWhitespace(ReadOnlySpan<char> line, ref int index)
    {
        while (index < line.Length && char.IsWhiteSpace(line[index]))
        {
            index++;
        }
    }

    private static void SkipToken(ReadOnlySpan<char> line, ref int index)
    {
        while (index < line.Length && !char.IsWhiteSpace(line[index]))
        {
            index++;
        }
    }

    private static CommandResult RunCommand(string executable, IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Unable to start '{executable}'.");
        }

        // One deadline bounds process exit and both stream reads: the process
        // can exit while a helper still holds a pipe open, and an unbounded
        // read would then hang startup instead of failing this candidate.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var standardOutput = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var standardError = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            process.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult();
            return new CommandResult(
                process.ExitCode,
                standardOutput.WaitAsync(deadline.Token).GetAwaiter().GetResult(),
                standardError.WaitAsync(deadline.Token).GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw new TimeoutException($"'{executable}' did not finish within 20 seconds.");
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
