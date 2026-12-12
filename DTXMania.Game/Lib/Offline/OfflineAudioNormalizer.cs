using System;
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
            XaDecodedSound? xa = extension switch
            {
                ".wav" or ".ogg" or ".mp3" => null,
                ".xa" => XaDecoder.Decode(File.ReadAllBytes(resolvedPath)),
                _ => throw new NotSupportedException(
                    $"Audio format not supported in offline render mode: {extension}")
            };
            var pcm = RunFfmpeg(resolvedPath, xa, cancellationToken);

            const int bytesPerStereoFrame = 2 * GameConstants.OfflineCapture.Channels;
            if (pcm.Length == 0 || pcm.Length % bytesPerStereoFrame != 0)
            {
                throw new InvalidOperationException(
                    $"The normalizer produced {pcm.Length} bytes; s16le stereo output must be "
                    + "non-empty and frame-aligned.");
            }

            return pcm;
        }
        // A retired load must propagate cancellation to its owning scope.
        catch (Exception ex) when (ex is not (SoundLoadException or OperationCanceledException))
        {
            throw new SoundLoadException(
                sourcePath,
                $"Failed to normalize offline audio '{resolvedPath}': {ex.Message}",
                ex);
        }
    }

    private byte[] RunFfmpeg(string resolvedPath, XaDecodedSound? xa, CancellationToken cancellationToken)
    {
        string[] input = xa is { } decoded
            ? ["-f", "s16le", "-ar", decoded.SampleRate.ToString(), "-ac", decoded.Channels.ToString(), "-i", "pipe:0"]
            : ["-i", resolvedPath];

        var startInfo = OfflineMediaProcess.ReaderStartInfo(_ffmpegPath,
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            .. input,
            "-vn", "-acodec", "pcm_s16le",
            "-ar", GameConstants.OfflineCapture.SampleRate.ToString(),
            "-ac", GameConstants.OfflineCapture.Channels.ToString(),
            "-f", "s16le", "pipe:1"
        ]);
        var stdinPcm = xa?.PcmData;
        startInfo.RedirectStandardInput = stdinPcm != null;
        using var process = OfflineMediaProcess.Start(startInfo, "FFmpeg");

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
                + OfflineMediaProcess.ErrorTail(standardError.GetAwaiter().GetResult()));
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
        catch (Exception ex)
        {
            // A failed pipe or retired load must not leave a decoder running.
            TryKillAndReap(process);
            if (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"FFmpeg normalization did not finish within {timeout.TotalSeconds:0.#} seconds.");
            }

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

    /// <summary>
    /// Kills the decoder and waits, bounded, for the exit so a retired load never
    /// leaves a running or unreaped child process behind.
    /// </summary>
    private static void TryKillAndReap(Process process)
    {
        OfflineMediaProcess.TryKill(process);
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
}
