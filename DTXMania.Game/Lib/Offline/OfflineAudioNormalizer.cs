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
    /// 48 kHz bytes or throws <see cref="SoundLoadException"/>. A cancellation of
    /// <paramref name="cancellationToken"/> (a retired load) kills and reaps the
    /// decoder child and surfaces as <see cref="OperationCanceledException"/>, so
    /// retired work stays silent and never poisons a capture.
    /// </summary>
    public byte[] Normalize(
        string resolvedPath,
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resolvedPath);
        sourcePath = string.IsNullOrWhiteSpace(sourcePath) ? resolvedPath : sourcePath;
        cancellationToken.ThrowIfCancellationRequested();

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
                ".wav" or ".ogg" or ".mp3" => NormalizeFileInput(resolvedPath, cancellationToken),
                ".xa" => NormalizeXaInput(resolvedPath, cancellationToken),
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
        catch (OperationCanceledException)
        {
            // A retired/canceled load is not a capture failure; the caller's scope
            // recognizes the cancellation. Never wrap it in SoundLoadException.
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

    private byte[] NormalizeFileInput(string resolvedPath, CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-i", resolvedPath,
            "-vn",
            "-acodec", "pcm_s16le",
            "-ar", GameConstants.OfflineCapture.SampleRate.ToString(),
            "-ac", GameConstants.OfflineCapture.Channels.ToString(),
            "-f", "s16le",
            "pipe:1"
        };
        return RunFfmpeg(arguments, stdinPcm: null, cancellationToken);
    }

    private byte[] NormalizeXaInput(string resolvedPath, CancellationToken cancellationToken)
    {
        var decoded = XaDecoder.Decode(File.ReadAllBytes(resolvedPath));
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostdin",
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
        return RunFfmpeg(arguments, decoded.PcmData, cancellationToken);
    }

    private byte[] RunFfmpeg(
        IReadOnlyList<string> arguments,
        byte[]? stdinPcm,
        CancellationToken cancellationToken)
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

        // The deadline and the caller's scope token are linked: a retired load
        // cancels the child immediately, while a hung decoder still hits the bound.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var standardOutput = ReadAllBytesAsync(process.StandardOutput.BaseStream, deadline.Token);
        var standardError = process.StandardError.ReadToEndAsync(deadline.Token);
        var standardInput = stdinPcm == null
            ? Task.CompletedTask
            : WriteStandardInputAsync(process, stdinPcm, deadline.Token);

        WaitForDecoderCompletion(
            process,
            Task.WhenAll(
                standardOutput,
                standardError,
                process.WaitForExitAsync(deadline.Token),
                standardInput),
            cancellationToken,
            _timeout);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"FFmpeg normalization exited with code {process.ExitCode}: "
                + Tail(standardError.GetAwaiter().GetResult()));
        }

        return standardOutput.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Waits for the decoder and pipe drains, converting a deadline cancellation
    /// to a timeout. Internal so process-failure tests can inject a faulted pipe
    /// task against a real child.
    /// </summary>
    internal static void WaitForDecoderCompletion(
        Process process,
        Task completion,
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        try
        {
            completion.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // Kill and reap before surfacing: the decoder child must not outlive the
            // retired load, and its reaped handle keeps no pipe/file open.
            TryKillAndReap(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new TimeoutException(
                $"FFmpeg normalization did not finish within {timeout.TotalSeconds:0.#} seconds.");
        }
        catch (Exception)
        {
            // GetAwaiter().GetResult() rethrows the first inner failure directly,
            // not an AggregateException; every non-cancellation failure still owns
            // the decoder child and must reap it before surfacing.
            TryKillAndReap(process);
            throw;
        }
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

    /// <summary>
    /// Kills the decoder and waits, bounded, for the exit so a retired load never
    /// leaves a running or unreaped child process behind.
    /// </summary>
    private static void TryKillAndReap(Process process)
    {
        TryKill(process);
        try
        {
            process.WaitForExit(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or System.ComponentModel.Win32Exception
                or NotSupportedException)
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
