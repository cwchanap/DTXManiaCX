using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using Xunit;

namespace DTXMania.Test.Offline;

/// <summary>
/// Render-only normalization (HPA-1019): explicit-FFmpeg WAV/OGG/MP3 and XA raw
/// PCM input all produce non-empty frame-aligned s16le stereo 48 kHz output.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OfflineAudioNormalizerTests
{
    private static readonly Lazy<string?> s_ffmpegPath = new(FindFfmpeg);

    [FfmpegFact]
    public void Normalize_Wav_ShouldProduce48kStereoPcm()
    {
        var wavPath = Path.Combine(CreateTempDirectory(), "tone.wav");
        WriteMonoToneWave(wavPath, frequencyHz: 440.0, sampleFrames: 4800);

        var normalizer = new OfflineAudioNormalizer(s_ffmpegPath.Value!);
        var pcm = normalizer.Normalize(wavPath, wavPath);

        AssertFrameAlignedStereo(pcm);
        // 100 ms at 48 kHz stereo: container upmixing must preserve the timeline.
        Assert.InRange(pcm.Length, 4800 * 4 - 4, 4800 * 4 + 4);
        Assert.True(HasAudibleEnergy(pcm));
    }

    [FfmpegFact]
    public void Normalize_Ogg_ShouldProduce48kStereoPcm()
    {
        var normalizer = new OfflineAudioNormalizer(s_ffmpegPath.Value!);
        var pcm = normalizer.Normalize(TestAudioPath("ffmpeg-tone.ogg"), "ffmpeg-tone.ogg");

        AssertFrameAlignedStereo(pcm);
        Assert.True(HasAudibleEnergy(pcm));
    }

    [FfmpegFact]
    public void Normalize_Mp3_ShouldProduce48kStereoPcm()
    {
        var normalizer = new OfflineAudioNormalizer(s_ffmpegPath.Value!);
        var pcm = normalizer.Normalize(TestAudioPath("ffmpeg-tone.mp3"), "ffmpeg-tone.mp3");

        AssertFrameAlignedStereo(pcm);
        Assert.True(HasAudibleEnergy(pcm));
    }

    [FfmpegFact]
    public void Normalize_NonPcm16Wav_WhenEncoderAvailable_ShouldDecodeThroughFfmpeg()
    {
        var directory = CreateTempDirectory();
        var sourcePath = Path.Combine(directory, "source.wav");
        WriteMonoToneWave(sourcePath, frequencyHz: 440.0, sampleFrames: 4800);
        var adpcmPath = Path.Combine(directory, "adpcm.wav");
        if (!TryEncodeAdpcmWav(adpcmPath, sourcePath))
        {
            // The bundled macOS runtime decodes ADPCM but cannot encode it; only a
            // full build can author this fixture.
            return;
        }

        var normalizer = new OfflineAudioNormalizer(s_ffmpegPath.Value!);
        var pcm = normalizer.Normalize(adpcmPath, adpcmPath);

        AssertFrameAlignedStereo(pcm);
        Assert.True(HasAudibleEnergy(pcm));
    }

    [FfmpegFact]
    public void Normalize_Xa_ShouldPipeDecodedRawPcm()
    {
        var xaPath = Path.Combine(CreateTempDirectory(), "tone.xa");
        WriteSingleBlockXa(xaPath);

        var normalizer = new OfflineAudioNormalizer(s_ffmpegPath.Value!);
        var pcm = normalizer.Normalize(xaPath, xaPath);

        AssertFrameAlignedStereo(pcm);
        Assert.True(HasAudibleEnergy(pcm));
    }

    [FfmpegFact]
    public void Normalize_CorruptAudio_ShouldThrowSoundLoadException()
    {
        var corruptPath = Path.Combine(CreateTempDirectory(), "corrupt.ogg");
        File.WriteAllText(corruptPath, "not audio");
        var normalizer = new OfflineAudioNormalizer(s_ffmpegPath.Value!);

        Assert.Throws<SoundLoadException>(() => normalizer.Normalize(corruptPath, corruptPath));
    }

    [Fact]
    public void Normalize_MissingFile_ShouldThrowSoundLoadException()
    {
        var missingPath = Path.Combine(CreateTempDirectory(), "missing.wav");
        var normalizer = new OfflineAudioNormalizer("ffmpeg");

        Assert.Throws<SoundLoadException>(() => normalizer.Normalize(missingPath, missingPath));
    }

    [UnixFact]
    public void Normalize_WavAndXa_ShouldPassNoStdinToFfmpeg()
    {
        var directory = CreateTempDirectory();
        var argumentsPath = Path.Combine(directory, "ffmpeg.args");
        var fakeFfmpeg = WriteArgumentRecordingDecoderScript(directory, argumentsPath);
        var normalizer = new OfflineAudioNormalizer(fakeFfmpeg);

        foreach (var extension in new[] { ".wav", ".xa" })
        {
            if (File.Exists(argumentsPath))
            {
                File.Delete(argumentsPath);
            }

            var audioPath = Path.Combine(directory, "tone" + extension);
            if (extension == ".xa")
            {
                WriteSingleBlockXa(audioPath);
            }
            else
            {
                File.WriteAllBytes(audioPath, new byte[] { 1, 2, 3 });
            }

            normalizer.Normalize(audioPath, audioPath);

            Assert.Contains("-nostdin", File.ReadAllLines(argumentsPath));
        }
    }

    [UnixFact]
    public void Normalize_WhenTheLoadIsRetiredMidDecode_ShouldKillAndReapTheDecoderChild()
    {
        var directory = CreateTempDirectory();
        var pidPath = Path.Combine(directory, "decoder.pid");
        var fakeFfmpeg = WriteHangingDecoderScript(directory, pidPath);
        var audioPath = Path.Combine(directory, "tone.wav");
        File.WriteAllBytes(audioPath, new byte[] { 1, 2, 3 });

        var normalizer = new OfflineAudioNormalizer(fakeFfmpeg);
        using var cancellation = new CancellationTokenSource();
        var stopwatch = Stopwatch.StartNew();

        // Cancel only after the decoder signals readiness: a pre-canceled token
        // would throw before launch and never create the pid file.
        var worker = Task.Run(() => normalizer.Normalize(audioPath, audioPath, cancellation.Token));
        try
        {
            Assert.True(
                SpinWait.SpinUntil(() => File.Exists(pidPath), TimeSpan.FromSeconds(5)),
                "The fake decoder never started.");
            cancellation.Cancel();

            // A retired load surfaces as cancellation, never as a capture failure.
            Assert.ThrowsAny<OperationCanceledException>(() => worker.GetAwaiter().GetResult());
        }
        finally
        {
            // Even when the readiness assert fails, cancel and reap the worker
            // (bounded) so its decoder child cannot outlive the test.
            cancellation.Cancel();
            try
            {
                _ = worker.Wait(TimeSpan.FromSeconds(5));
            }
            catch (Exception)
            {
                // The worker's cancellation is the expected outcome here; a
                // primary assert failure above must not be masked.
            }
        }

        stopwatch.Stop();
        var childId = int.Parse(File.ReadAllText(pidPath).Trim());
        Assert.True(
            SpinWait.SpinUntil(() => !IsProcessRunning(childId), TimeSpan.FromSeconds(5)),
            "The retired decode left its decoder child running instead of killing and reaping it.");
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(15),
            $"The retired decode took {stopwatch.Elapsed}.");
    }

    [UnixFact]
    public void WaitForDecoderCompletion_WhenAPipeReadFaults_ShouldKillAndReapTheDecoderChild()
    {
        var directory = CreateTempDirectory();
        var pidPath = Path.Combine(directory, "decoder.pid");
        var fakeFfmpeg = WriteHangingDecoderScript(directory, pidPath);
        var startInfo = new ProcessStartInfo
        {
            FileName = fakeFfmpeg,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Could not start the hanging decoder test child.");

        try
        {
            var completion = Task.FromException(new IOException("stdout pipe broke"));

            Assert.Throws<IOException>(() =>
                OfflineAudioNormalizer.WaitForDecoderCompletion(
                    process,
                    completion,
                    CancellationToken.None,
                    TimeSpan.FromSeconds(30)));

            Assert.True(
                process.WaitForExit(5_000),
                "A faulted pipe read left its decoder child running instead of killing and reaping it.");
        }
        finally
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

            process.WaitForExit(5_000);
        }
    }

    private static bool IsProcessRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string WriteHangingDecoderScript(string directory, string pidPath)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();

        var scriptPath = Path.Combine(directory, "hanging-ffmpeg.sh");
        File.WriteAllText(
            scriptPath,
            "#!/bin/sh\n"
            + $"echo $$ > '{pidPath}'\n"
            + "sleep 60\n");
        File.SetUnixFileMode(
            scriptPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return scriptPath;
    }

    private static string WriteArgumentRecordingDecoderScript(string directory, string argumentsPath)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();

        var scriptPath = Path.Combine(directory, "argument-recording-ffmpeg.sh");
        File.WriteAllText(
            scriptPath,
            "#!/bin/sh\n"
            + $"printf '%s\\n' \"$@\" > '{argumentsPath}'\n"
            + "printf abcd\n");
        File.SetUnixFileMode(
            scriptPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return scriptPath;
    }

    /// <summary>Runs only where a POSIX shell can stand in for FFmpeg.</summary>
    public sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (OperatingSystem.IsWindows())
            {
                Skip = "Uses a POSIX shell script as the hanging decoder.";
            }
        }
    }

    private static void AssertFrameAlignedStereo(byte[] pcm)
    {
        Assert.NotEmpty(pcm);
        Assert.Equal(0, pcm.Length % (2 * GameConstants.OfflineCapture.Channels));
    }

    private static bool HasAudibleEnergy(byte[] pcm)
    {
        var peak = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2))));
        }

        return peak > 1000;
    }

    private static string TestAudioPath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", "Audio", fileName);

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-normalizer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void WriteMonoToneWave(string path, double frequencyHz, int sampleFrames)
    {
        const int sampleRate = 48_000;
        const short channels = 1;
        const short bitsPerSample = 16;
        var dataLength = sampleFrames * channels * bitsPerSample / 8;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataLength);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bitsPerSample / 8);
        writer.Write((short)(channels * bitsPerSample / 8));
        writer.Write(bitsPerSample);
        writer.Write("data"u8.ToArray());
        writer.Write(dataLength);
        for (var i = 0; i < sampleFrames; i++)
        {
            writer.Write((short)Math.Round(
                Math.Sin(2.0 * Math.PI * frequencyHz * i / sampleRate) * short.MaxValue * 0.2));
        }
    }

    /// <summary>
    /// Writes one minimal 8-bit mono KWD1 block: 32 samples of a DC-heavy block.
    /// The decoder derives the PCM; FFmpeg only upmixes it to the capture grid.
    /// </summary>
    private static void WriteSingleBlockXa(string path)
    {
        const int headerSize = 32;
        const int blockSamples = 32;
        const int dataLength = 1 + blockSamples; // 8-bit: 4 * 8 + 1
        var data = new byte[headerSize + dataLength];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0, 4), 0x3144574B); // "KWD1"
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4, 4), dataLength);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8, 4), blockSamples);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12, 2), 48_000);
        data[14] = 8; // bits
        data[15] = 1; // channels
        data[headerSize] = 0x00; // gain factor 0, no range shift
        for (var i = 0; i < blockSamples; i++)
        {
            data[headerSize + 1 + i] = (byte)(i % 2 == 0 ? 0x20 : 0xE0);
        }

        File.WriteAllBytes(path, data);
    }

    private static bool TryEncodeAdpcmWav(string destinationPath, string sourcePath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = s_ffmpegPath.Value!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-v", "error", "-y", "-i", sourcePath, "-ac", "1", "-c:a", "adpcm_ima_wav", destinationPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo);
        if (process == null)
        {
            return false;
        }

        // Drain asynchronously under the deadline: a blocking ReadToEnd before
        // the timed wait would ignore the 60-second bound if the child stalls
        // with stderr open.
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60_000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // The child may have exited between the timeout and the kill.
            }

            return false;
        }

        standardOutput.GetAwaiter().GetResult();
        standardError.GetAwaiter().GetResult();
        return process.ExitCode == 0 && File.Exists(destinationPath);
    }

    private static string? FindFfmpeg()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(directory, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        var bundledFolder = FfmpegRuntime.EnsureConfigured().BinaryFolder;
        if (!string.IsNullOrWhiteSpace(bundledFolder))
        {
            var candidate = Path.Combine(
                bundledFolder!,
                OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Skips when no FFmpeg executable is reachable from the test host.</summary>
    public sealed class FfmpegFactAttribute : FactAttribute
    {
        public FfmpegFactAttribute()
        {
            if (s_ffmpegPath.Value is null)
            {
                Skip = "No FFmpeg executable is available on PATH or in the bundled runtime.";
            }
        }
    }
}
