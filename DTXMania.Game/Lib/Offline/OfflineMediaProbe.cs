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
    private const double DurationToleranceSeconds = 0.25;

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
        "-show_entries",
        "stream=codec_type,codec_name,width,height,pix_fmt,sample_rate,channels:format=duration",
        "-of", "json",
        mediaPath
    };

    /// <summary>Validates the ffprobe JSON contract for a muxed capture.</summary>
    internal static void Validate(string json, long frameCount)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("streams", out var streams)
            || streams.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("ffprobe reported no streams for the muxed capture.");
        }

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
        var expected = frameCount / (double)GameConstants.OfflineCapture.FramesPerSecond;
        Require(
            Math.Abs(duration - expected) <= DurationToleranceSeconds,
            $"The muxed capture duration {duration:0.###}s does not match the sealed "
            + $"{frameCount} frames ({expected:0.###}s).");
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number
                ? value.GetRawText()
                : null;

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
