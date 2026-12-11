using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace DTXMania.E2E.Support;

/// <summary>
/// Shared ffprobe media inspection for the render smokes (HPA-1019 engine
/// smoke and the HPA-1020 CLI smokes). The CLI already ran the strict N/60
/// verifier before publishing; these probes only assert the published
/// artifact's actual encoded shape.
/// </summary>
internal sealed record VideoProbe(
    string CodecName,
    int Width,
    int Height,
    string PixelFormat,
    string FrameRate,
    long FrameCount,
    double DurationSeconds,
    string? AudioCodecName,
    int AudioSampleRate,
    int AudioChannels,
    double AudioDurationSeconds);

/// <summary>
/// The single ffprobe helper shared by the render smokes: reuses the
/// recorder's process pattern (argument list, concurrent stdout/stderr
/// drain, bounded lifetime) to assert the actual encoded stream.
/// </summary>
internal static class MediaProbe
{
    internal static async Task<VideoProbe> ProbeVideoAsync(
        string ffprobePath,
        string videoPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-v", "error",
            "-count_frames",
            "-show_entries",
            "stream=codec_type,codec_name,width,height,pix_fmt,r_frame_rate,nb_read_frames,sample_rate,channels,duration:format=duration",
            "-of", "json",
            videoPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Unable to start ffprobe.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));

        try
        {
            await Task.WhenAll(
                    standardOutput,
                    standardError,
                    process.WaitForExitAsync(timeout.Token))
                .WaitAsync(timeout.Token);
        }
        catch
        {
            TryKill(process);
            throw;
        }

        var error = await standardError;
        Assert.True(
            process.ExitCode == 0,
            $"ffprobe failed while validating '{videoPath}' (exit code {process.ExitCode}): {error}");

        using var document = JsonDocument.Parse(await standardOutput);
        var streams = document.RootElement.GetProperty("streams");
        JsonElement? video = null;
        JsonElement? audio = null;
        foreach (var stream in streams.EnumerateArray())
        {
            var codecType = stream.GetProperty("codec_type").GetString();
            if (string.Equals(codecType, "video", StringComparison.Ordinal))
                video = stream;
            else if (string.Equals(codecType, "audio", StringComparison.Ordinal))
                audio = stream;
        }

        Assert.NotNull(video);
        Assert.NotNull(audio);
        var format = document.RootElement.GetProperty("format");
        return new VideoProbe(
            video!.Value.GetProperty("codec_name").GetString() ?? string.Empty,
            video!.Value.GetProperty("width").GetInt32(),
            video!.Value.GetProperty("height").GetInt32(),
            video!.Value.GetProperty("pix_fmt").GetString() ?? string.Empty,
            video!.Value.GetProperty("r_frame_rate").GetString() ?? string.Empty,
            long.Parse(
                video!.Value.GetProperty("nb_read_frames").GetString() ?? "0",
                CultureInfo.InvariantCulture),
            double.Parse(
                format.GetProperty("duration").GetString() ?? "0",
                CultureInfo.InvariantCulture),
            audio!.Value.GetProperty("codec_name").GetString(),
            int.Parse(audio!.Value.GetProperty("sample_rate").GetString() ?? "0", CultureInfo.InvariantCulture),
            audio!.Value.GetProperty("channels").GetInt32(),
            double.Parse(
                audio!.Value.TryGetProperty("duration", out var audioDuration)
                    ? audioDuration.GetString() ?? "0"
                    : format.GetProperty("duration").GetString() ?? "0",
                CultureInfo.InvariantCulture));
    }

    internal static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var names = OperatingSystem.IsWindows()
            ? new[] { fileName, fileName + ".exe" }
            : new[] { fileName };
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    internal static void TryKill(Process process)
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
