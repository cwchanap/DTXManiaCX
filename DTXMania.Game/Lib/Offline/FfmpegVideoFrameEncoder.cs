using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// H.264/yuv420p raw-RGBA encoder process for offline capture (HPA-1019).
/// </summary>
/// <remarks>
/// Reads the already-rendered 1280x720 virtual target into one reused buffer and
/// writes it synchronously into the validated FFmpeg stdin: backpressure is
/// intentional and no raw frames are queued or dropped. stderr is drained
/// concurrently so a chatty encoder cannot block; the temporary MP4 is only
/// published (moved to the session's unique output path) after a clean exit and
/// a non-empty file.
/// </remarks>
internal sealed class FfmpegVideoFrameEncoder : IVideoFrameEncoder
{
    private const int OutputWidth = GameConstants.Display.VirtualWidth;
    private const int OutputHeight = GameConstants.Display.VirtualHeight;

    private readonly object _sync = new();
    private readonly Process _process;
    private readonly Stream _standardInput;
    private readonly Task<string> _standardError;
    private readonly byte[] _frameBuffer = new byte[OutputWidth * OutputHeight * 4];
    private readonly string _temporaryPath;
    private readonly string _outputPath;
    private bool _standardInputClosed;
    private bool _aborted;

    private FfmpegVideoFrameEncoder(
        Process process,
        string temporaryPath,
        string outputPath)
    {
        _process = process;
        _standardInput = process.StandardInput.BaseStream;
        _standardError = process.StandardError.ReadToEndAsync();
        // Observe a failed stderr drain after Abort kills the process; finalization
        // still awaits the same task to report a real encoder failure.
        _ = _standardError.ContinueWith(
            static task => task.Exception,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        _temporaryPath = temporaryPath;
        _outputPath = outputPath;
    }

    /// <summary>
    /// Starts the validated FFmpeg with an argument-list invocation writing a raw
    /// RGBA 1280x720 60 fps stream to a temporary MP4 next to the final path.
    /// </summary>
    public static IVideoFrameEncoder Start(string ffmpegPath, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var temporaryPath = outputPath + ".partial.mp4";
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        AddArguments(startInfo, temporaryPath);

        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Unable to start the FFmpeg encoder '{ffmpegPath}'.");
            }
        }
        catch (Exception ex)
        {
            process.Dispose();
            throw new InvalidOperationException(
                $"Unable to start the FFmpeg encoder '{ffmpegPath}': {ex.Message}",
                ex);
        }

        return new FfmpegVideoFrameEncoder(process, temporaryPath, outputPath);
    }

    internal static void AddArguments(ProcessStartInfo startInfo, string outputPath)
    {
        var arguments = new[]
        {
            "-hide_banner",
            "-loglevel", "error",
            "-f", "rawvideo",
            "-pixel_format", "rgba",
            "-video_size", $"{OutputWidth}x{OutputHeight}",
            "-framerate", GameConstants.OfflineCapture.FramesPerSecond.ToString(),
            "-i", "pipe:0",
            "-an",
            "-c:v", "libx264",
            "-preset", "veryfast",
            "-crf", "18",
            "-pix_fmt", "yuv420p",
            "-r", GameConstants.OfflineCapture.FramesPerSecond.ToString(),
            "-f", "mp4",
            "-y",
            outputPath
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
    }

    public void WriteFrame(RenderTarget2D renderTarget)
    {
        ArgumentNullException.ThrowIfNull(renderTarget);

        if (renderTarget.Width != OutputWidth || renderTarget.Height != OutputHeight)
        {
            throw new InvalidOperationException(
                $"Offline capture requires the {OutputWidth}x{OutputHeight} virtual render "
                + $"target, but the bound target is {renderTarget.Width}x{renderTarget.Height}.");
        }

        lock (_sync)
        {
            if (_aborted)
            {
                throw new InvalidOperationException("The FFmpeg encoder was aborted.");
            }
        }

        renderTarget.GetData(_frameBuffer);

        try
        {
            _standardInput.Write(_frameBuffer, 0, _frameBuffer.Length);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw new InvalidOperationException(
                "The FFmpeg encoder rejected a frame (its process exited or the input pipe closed).",
                ex);
        }
    }

    public async Task FinalizeAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        CloseStandardInput();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            await _process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Abort();
            throw new TimeoutException(
                $"The FFmpeg encoder did not finish within {timeout.TotalSeconds:0.#} seconds.");
        }
        catch (OperationCanceledException)
        {
            Abort();
            throw;
        }

        string standardError;
        try
        {
            standardError = await _standardError.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A failed stderr drain (aborted stream) must not leak the temporary file.
            standardError = $"<stderr drain failed: {ex.Message}>";
        }

        bool aborted;
        lock (_sync)
        {
            aborted = _aborted;
        }

        if (aborted)
        {
            throw new OperationCanceledException(
                "The FFmpeg encoder was aborted before finalization completed.");
        }

        if (_process.ExitCode != 0)
        {
            DeleteTemporaryFile();
            throw new InvalidOperationException(
                $"The FFmpeg encoder exited with code {_process.ExitCode}: {Tail(standardError)}");
        }

        if (!File.Exists(_temporaryPath) || new FileInfo(_temporaryPath).Length == 0)
        {
            DeleteTemporaryFile();
            throw new InvalidOperationException(
                "The FFmpeg encoder produced no output file; the capture is invalid.");
        }

        try
        {
            File.Move(_temporaryPath, _outputPath, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeleteTemporaryFile();
            throw new InvalidOperationException(
                $"Unable to publish the captured video to '{_outputPath}': {ex.Message}",
                ex);
        }
    }

    public void Abort()
    {
        lock (_sync)
        {
            if (_aborted)
            {
                return;
            }

            _aborted = true;
        }

        CloseStandardInput();
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
        catch (NotSupportedException)
        {
        }

        DeleteTemporaryFile();
    }

    public void Dispose()
    {
        Abort();
        _process.Dispose();
    }

    private void CloseStandardInput()
    {
        lock (_sync)
        {
            if (_standardInputClosed)
            {
                return;
            }

            _standardInputClosed = true;
        }

        try
        {
            _standardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The encoder may already have closed its end of the pipe.
        }
    }

    private void DeleteTemporaryFile()
    {
        try
        {
            if (File.Exists(_temporaryPath))
            {
                File.Delete(_temporaryPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Tail(string value)
    {
        const int maximumLength = 2_000;
        var trimmed = value.Trim();
        return trimmed.Length <= maximumLength
            ? trimmed
            : trimmed[^maximumLength..];
    }
}
