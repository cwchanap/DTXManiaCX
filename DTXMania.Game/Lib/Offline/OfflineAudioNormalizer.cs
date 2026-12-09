using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Render-only audio normalization (HPA-1019): invokes the validated explicit
/// FFmpeg executable through a small <see cref="ProcessStartInfo.ArgumentList"/>
/// helper — not FFMpegCore, DecodeMp3File or a preliminary FFProbe — and returns
/// s16le stereo 48 kHz PCM. WAV/OGG/MP3 use the resolved path as input; XA is
/// decoded by the existing <see cref="XaDecoder"/> and piped as raw PCM.
/// </summary>
/// <remarks>
/// stdout and stderr are drained concurrently, an XA stdin write runs
/// concurrently and closes the pipe, and the process lifetime is bounded so a
/// hung decoder cannot stall the render. Live decode paths are untouched.
/// </remarks>
internal sealed class OfflineAudioNormalizer
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);

    private readonly string _ffmpegPath;
    private readonly TimeSpan _timeout;

    // ponytail: one FFmpeg process per loaded sound (one per unique chart path
    // per preparation); batch into a single process only if measured load time
    // justifies the extra orchestration.
    public OfflineAudioNormalizer(string ffmpegPath, TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        _ffmpegPath = ffmpegPath;
        _timeout = timeout ?? DefaultTimeout;
        if (_timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }
    }

    /// <summary>
    /// Normalizes one sound file. Returns non-empty frame-aligned s16le stereo
    /// 48 kHz bytes or throws <see cref="SoundLoadException"/>.
    /// </summary>
    public byte[] Normalize(string resolvedPath, string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resolvedPath);
        sourcePath = string.IsNullOrWhiteSpace(sourcePath) ? resolvedPath : sourcePath;

        if (!File.Exists(resolvedPath))
        {
            throw new SoundLoadException(
                sourcePath,
                $"Referenced audio source was not found: {resolvedPath}");
        }

        var extension = Path.GetExtension(resolvedPath).ToLowerInvariant();
        try
        {
            var pcm = extension switch
            {
                ".wav" or ".ogg" or ".mp3" => NormalizeFileInput(resolvedPath),
                ".xa" => NormalizeXaInput(resolvedPath),
                _ => throw new NotSupportedException(
                    $"Audio format not supported in offline render mode: {extension}")
            };

            const int bytesPerStereoFrame = 2 * GameConstants.OfflineCapture.Channels;
            if (pcm.Length == 0 || pcm.Length % bytesPerStereoFrame != 0)
            {
                throw new InvalidOperationException(
                    $"The normalizer produced {pcm.Length} bytes; s16le stereo output must be "
                    + "non-empty and frame-aligned.");
            }

            return pcm;
        }
        catch (SoundLoadException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SoundLoadException(
                sourcePath,
                $"Failed to normalize offline audio '{resolvedPath}': {ex.Message}",
                ex);
        }
    }

    private byte[] NormalizeFileInput(string resolvedPath)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error",
            "-i", resolvedPath,
            "-vn",
            "-acodec", "pcm_s16le",
            "-ar", GameConstants.OfflineCapture.SampleRate.ToString(),
            "-ac", GameConstants.OfflineCapture.Channels.ToString(),
            "-f", "s16le",
            "pipe:1"
        };
        return RunFfmpeg(arguments, stdinPcm: null);
    }

    private byte[] NormalizeXaInput(string resolvedPath)
    {
        var decoded = XaDecoder.Decode(File.ReadAllBytes(resolvedPath));
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error",
            "-f", "s16le",
            "-ar", decoded.SampleRate.ToString(),
            "-ac", decoded.Channels.ToString(),
            "-i", "pipe:0",
            "-vn",
            "-acodec", "pcm_s16le",
            "-ar", GameConstants.OfflineCapture.SampleRate.ToString(),
            "-ac", GameConstants.OfflineCapture.Channels.ToString(),
            "-f", "s16le",
            "pipe:1"
        };
        return RunFfmpeg(arguments, decoded.PcmData);
    }

    private byte[] RunFfmpeg(IReadOnlyList<string> arguments, byte[]? stdinPcm)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdinPcm != null,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Unable to start FFmpeg '{_ffmpegPath}'.");
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Unable to start FFmpeg '{_ffmpegPath}': {ex.Message}", ex);
        }

        using var deadline = new CancellationTokenSource(_timeout);
        var standardOutput = ReadAllBytesAsync(process.StandardOutput.BaseStream, deadline.Token);
        var standardError = process.StandardError.ReadToEndAsync(deadline.Token);
        var standardInput = stdinPcm == null
            ? Task.CompletedTask
            : WriteStandardInputAsync(process, stdinPcm, deadline.Token);

        try
        {
            Task.WhenAll(
                    standardOutput,
                    standardError,
                    process.WaitForExitAsync(deadline.Token),
                    standardInput)
                .GetAwaiter()
                .GetResult();
        }
        catch (OperationCanceledException) when (!process.HasExited)
        {
            TryKill(process);
            throw new TimeoutException(
                $"FFmpeg normalization did not finish within {_timeout.TotalSeconds:0.#} seconds.");
        }
        catch (AggregateException aggregate)
        {
            TryKill(process);
            throw aggregate.GetBaseException();
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"FFmpeg normalization exited with code {process.ExitCode}: "
                + Tail(standardError.GetAwaiter().GetResult()));
        }

        return standardOutput.GetAwaiter().GetResult();
    }

    private static async Task WriteStandardInputAsync(
        Process process,
        byte[] pcm,
        CancellationToken cancellationToken)
    {
        try
        {
            await process.StandardInput.BaseStream
                .WriteAsync(pcm, cancellationToken)
                .ConfigureAwait(false);
            await process.StandardInput.BaseStream
                .FlushAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (IOException)
        {
            // FFmpeg rejected the input; its exit code and stderr are the failure.
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream source, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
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

    private static string Tail(string value)
    {
        const int maximumLength = 2_000;
        var trimmed = value.Trim();
        return trimmed.Length <= maximumLength ? trimmed : trimmed[^maximumLength..];
    }
}
