using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// ffprobe verification of the muxed offline capture (HPA-1019). The capture is
/// published only after the muxed file proves H.264/yuv420p 1280x720 video plus
/// 48 kHz stereo AAC audio and a media duration matching the sealed frame count.
/// </summary>
internal static class OfflineMediaProbe
{
    // Video stream duration must match the sealed frame count within container
    // rounding (one frame plus a small margin).
    private const double VideoDurationToleranceSeconds = 0.05;

    // Minimum probe budget: process startup plus a short-capture frame count.
    private static readonly TimeSpan MinimumVerifyTimeout = TimeSpan.FromSeconds(60);

    // Upper clamp for the scaled budget; the caller's finalization deadline still
    // cuts this shorter, so a very long render remains bounded by its own budget.
    private static readonly TimeSpan MaximumVerifyTimeout = TimeSpan.FromSeconds(900);

    // AAC priming/padding is at most two 1024-sample encoder frames at 48 kHz:
    // 2 * 1024 / 48000 = 42.67 ms. Allow 50 ms so an additional container
    // timebase rounding step cannot reject a valid stream; a longer audio track
    // than this cannot be explained by codec padding and is rejected.
    private const double AacDurationToleranceSeconds = 0.05;

    /// <summary>
    /// Verification budget for a sealed capture. <c>-count_frames</c> decodes the
    /// entire video, so the budget scales with recording length instead of a fixed
    /// 60 s: three times real duration plus 30 s startup, clamped to
    /// [60 s, 15 min]. The caller's finalization deadline remains the hard bound.
    /// </summary>
    internal static TimeSpan ComputeVerifyTimeout(long frameCount)
    {
        if (frameCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount));
        }

        var seconds = 30.0 + frameCount
            / (double)GameConstants.OfflineCapture.FramesPerSecond * 3.0;
        var clamped = Math.Clamp(
            seconds,
            MinimumVerifyTimeout.TotalSeconds,
            MaximumVerifyTimeout.TotalSeconds);
        return TimeSpan.FromSeconds(clamped);
    }

    public static async Task VerifyAsync(
        string ffprobePath,
        string mediaPath,
        long frameCount,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffprobePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaPath);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in BuildArguments(mediaPath))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("Unable to start ffprobe for the muxed capture.");
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Unable to start ffprobe '{ffprobePath}': {ex.Message}", ex);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var standardOutput = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var standardError = process.StandardError.ReadToEndAsync(deadline.Token);

        try
        {
            await Task.WhenAll(
                    standardOutput,
                    standardError,
                    process.WaitForExitAsync(deadline.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new TimeoutException(
                $"ffprobe did not verify the muxed capture within {timeout.TotalSeconds:0.#} seconds.");
        }
        catch
        {
            TryKill(process);
            throw;
        }

        var error = await standardError.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"ffprobe failed while validating '{mediaPath}' (exit code {process.ExitCode}): {error}");
        }

        Validate(await standardOutput.ConfigureAwait(false), frameCount);
    }

    internal static IReadOnlyList<string> BuildArguments(string mediaPath) => new[]
    {
        "-v", "error",
        "-count_frames",
        "-show_entries",
        "stream=codec_type,codec_name,width,height,pix_fmt,sample_rate,channels,nb_read_frames,duration:format=duration",
        "-of", "json",
        mediaPath
    };

    /// <summary>
    /// Validates the ffprobe JSON contract for a muxed capture: H.264/yuv420p
    /// 1280x720 video with exactly the sealed decoded frame count, 48 kHz stereo
    /// AAC audio, and each stream's duration independently (full-length audio
    /// must not mask dropped video frames).
    /// </summary>
    internal static void Validate(string json, long frameCount)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("streams", out var streams)
            || streams.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("ffprobe reported no streams for the muxed capture.");
        }

        var expectedVideoDuration = frameCount / (double)GameConstants.OfflineCapture.FramesPerSecond;
        var hasVideo = false;
        var hasAudio = false;
        foreach (var stream in streams.EnumerateArray())
        {
            var codecType = GetString(stream, "codec_type");
            if (string.Equals(codecType, "video", StringComparison.OrdinalIgnoreCase))
            {
                hasVideo = true;
                Require(GetString(stream, "codec_name") == "h264",
                    "The muxed capture video must be H.264.");
                Require(GetInt(stream, "width") == GameConstants.Display.VirtualWidth
                    && GetInt(stream, "height") == GameConstants.Display.VirtualHeight,
                    "The muxed capture video must be 1280x720.");
                Require(GetString(stream, "pix_fmt") == "yuv420p",
                    "The muxed capture video must be yuv420p.");

                var decodedFrames = GetLong(stream, "nb_read_frames");
                Require(
                    decodedFrames == frameCount,
                    $"The muxed capture contains {decodedFrames} decoded video frames; "
                    + $"the capture sealed {frameCount}.");

                var videoDuration = GetDouble(stream, "duration");
                Require(
                    videoDuration >= 0.0
                    && Math.Abs(videoDuration - expectedVideoDuration) <= VideoDurationToleranceSeconds,
                    $"The muxed capture video duration {videoDuration:0.###}s does not match the "
                    + $"sealed {frameCount} frames ({expectedVideoDuration:0.###}s).");
            }
            else if (string.Equals(codecType, "audio", StringComparison.OrdinalIgnoreCase))
            {
                hasAudio = true;
                Require(GetString(stream, "codec_name") == "aac",
                    "The muxed capture audio must be AAC.");
                Require(GetString(stream, "sample_rate") == "48000",
                    "The muxed capture audio must be 48 kHz.");
                Require(GetInt(stream, "channels") == 2,
                    "The muxed capture audio must be stereo.");

                var audioDuration = GetDouble(stream, "duration");
                Require(
                    audioDuration >= 0.0
                    && Math.Abs(audioDuration - expectedVideoDuration) <= AacDurationToleranceSeconds,
                    $"The muxed capture audio duration {audioDuration:0.###}s does not match the "
                    + $"sealed {frameCount} frames within AAC padding tolerance "
                    + $"({expectedVideoDuration:0.###}s).");
            }
        }

        Require(hasVideo, "The muxed capture has no video stream.");
        Require(hasAudio, "The muxed capture has no audio stream.");

        var durationText = document.RootElement.TryGetProperty("format", out var format)
            ? GetString(format, "duration")
            : null;
        Require(
            double.TryParse(durationText, NumberStyles.Float, CultureInfo.InvariantCulture, out var duration),
            "ffprobe reported no usable duration for the muxed capture.");
        Require(
            Math.Abs(duration - expectedVideoDuration) <= AacDurationToleranceSeconds,
            $"The muxed capture container duration {duration:0.###}s does not match the sealed "
            + $"{frameCount} frames ({expectedVideoDuration:0.###}s).");
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number
                ? value.GetRawText()
                : null;

    private static long GetLong(JsonElement element, string name) =>
        long.TryParse(GetString(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : -1;

    private static double GetDouble(JsonElement element, string name) =>
        double.TryParse(GetString(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : -1.0;

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            ? int.TryParse(value.GetRawText(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                ? number
                : -1
            : -1;

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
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
        catch (Exception ex) when (
            ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
    }
}
