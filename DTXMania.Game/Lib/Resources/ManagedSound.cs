using Microsoft.Xna.Framework.Audio;
using System;
using System.IO;
using System.Threading;
using NVorbis;
using FFMpegCore;
using FFMpegCore.Pipes;
using DTXMania.Game.Lib.Offline;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Managed sound implementation with reference counting
    /// Based on DTXMania's sound management patterns
    /// </summary>
    public class ManagedSound : ISound
    {
        #region Private Fields

        private SoundEffect? _soundEffect;
        private readonly string _sourcePath;
        private readonly OfflineSoundTransport? _offlineTransport;
        private OfflineAudioSource? _offlineSource;
        private int _referenceCount = 0;
        private bool _disposed = false;

        #endregion

        #region Properties

        public SoundEffect? SoundEffect => _soundEffect;
        public string SourcePath => _sourcePath;
        public TimeSpan Duration => _offlineSource?.Duration ?? _soundEffect?.Duration ?? TimeSpan.Zero;
        public bool IsDisposed => _disposed;
        public int ReferenceCount => _referenceCount;

        #endregion

        #region Constructor

        /// <summary>
        /// Create sound from file path
        /// </summary>
        public ManagedSound(string filePath, string? sourcePath = null)
            : this(Decode(filePath, sourcePath), sourcePath ?? filePath)
        {
        }

        /// <summary>
        /// Create sound from audio decoded by <see cref="Decode"/> (HPA-1224).
        /// The decode can run on a worker thread; this constructor creates the
        /// SoundEffect and belongs on the update thread.
        /// </summary>
        internal ManagedSound(DecodedSound decoded, string sourcePath)
        {
            ArgumentNullException.ThrowIfNull(decoded);
            _sourcePath = sourcePath ?? "Unknown";

            try
            {
                if (decoded.IsWaveFile)
                {
                    using var wave = new MemoryStream(decoded.Data, writable: false);
                    _soundEffect = SoundEffect.FromStream(wave);
                }
                else
                {
                    _soundEffect = new SoundEffect(decoded.Data, decoded.SampleRate, decoded.Channels);
                }
            }
            catch (Exception ex)
            {
                throw new SoundLoadException(_sourcePath, $"Failed to create sound from {_sourcePath}", ex);
            }
        }

        /// <summary>
        /// Create a render-mode sound from normalized s16le stereo 48 kHz PCM
        /// (HPA-1019). The voice implementation is chosen here, once: the
        /// sound holds no native <see cref="SoundEffect"/> and every playback
        /// instance is a simulated voice on the fixed clock.
        /// </summary>
        internal ManagedSound(DecodedSound decoded, string sourcePath, OfflineSoundTransport transport)
        {
            ArgumentNullException.ThrowIfNull(decoded);
            ArgumentNullException.ThrowIfNull(transport);
            _offlineTransport = transport;
            _sourcePath = sourcePath ?? "Unknown";
            try
            {
                _offlineSource = OfflineAudioSource.FromS16leStereo48k(decoded.Data);
            }
            catch (Exception ex)
            {
                throw new SoundLoadException(_sourcePath, $"Failed to create offline sound from {_sourcePath}", ex);
            }
        }

        /// <summary>
        /// Create a render-mode sound over an already normalized source (the
        /// generated silent fallback path).
        /// </summary>
        internal ManagedSound(OfflineAudioSource source, string sourcePath, OfflineSoundTransport transport)
        {
            _offlineTransport = transport ?? throw new ArgumentNullException(nameof(transport));
            _offlineSource = source ?? throw new ArgumentNullException(nameof(source));
            _sourcePath = sourcePath ?? "Unknown";
        }

        /// <summary>
        /// Create sound from existing SoundEffect
        /// </summary>
        public ManagedSound(SoundEffect soundEffect, string sourcePath)
        {
            _soundEffect = soundEffect ?? throw new ArgumentNullException(nameof(soundEffect));
            _sourcePath = sourcePath ?? "Unknown";
        }

        #endregion

        #region Reference Counting

        public void AddReference()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ManagedSound));

            Interlocked.Increment(ref _referenceCount);
        }

        public void RemoveReference()
        {
            if (_disposed)
                return;

            var newCount = Interlocked.Decrement(ref _referenceCount);
            if (newCount <= 0)
            {
                Dispose();
            }
        }

        #endregion

        #region Playback

        public ISoundInstance? Play()
        {
            if (_disposed)
                return null;

            var instance = CreateInstance();
            instance?.Play();
            return instance;
        }



        public ISoundInstance? Play(float volume)
        {
            return Play(volume, false); // Default to no loop
        }

        public ISoundInstance? Play(float volume, float pitch, float pan)
        {
            return Play(volume, pitch, pan, false); // Default to no loop
        }

        public ISoundInstance? Play(float volume, bool loop = false)
        {
            var instance = CreateInstance();
            if (instance != null)
            {
                instance.Volume = Math.Clamp(volume, 0.0f, 1.0f);
                instance.IsLooped = loop;
                instance.Play();
            }
            return instance;
        }

        public ISoundInstance? Play(float volume, float pitch, float pan, bool loop = false)
        {
            var instance = CreateInstance();
            if (instance != null)
            {
                instance.Volume = Math.Clamp(volume, 0.0f, 1.0f);
                instance.Pitch = Math.Clamp(pitch, -1.0f, 1.0f);
                instance.Pan = Math.Clamp(pan, -1.0f, 1.0f);
                instance.IsLooped = loop;
                instance.Play();
            }
            return instance;
        }

        public ISoundInstance? CreateInstance()
        {
            if (_disposed)
                return null;

            if (_offlineTransport != null)
            {
                return _offlineSource == null
                    ? null
                    : _offlineTransport.CreateVoice(_offlineSource);
            }

            return _soundEffect?.CreateInstance() is { } instance
                ? new SoundInstanceWrapper(instance)
                : null;
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Reads and decodes an audio file to 16-bit PCM without touching the
        /// audio device, so it can run on a worker thread (HPA-1224). WAV files
        /// keep their bytes for SoundEffect.FromStream. Throws
        /// <see cref="SoundLoadException"/> on failure.
        /// </summary>
        internal static DecodedSound Decode(string filePath, string? sourcePath = null)
        {
            if (string.IsNullOrEmpty(filePath))
                throw new ArgumentException("File path cannot be null or empty", nameof(filePath));

            var reportedPath = sourcePath ?? filePath;
            try
            {
                if (!File.Exists(filePath))
                    throw new FileNotFoundException($"Sound file not found: {filePath}");

                var extension = Path.GetExtension(filePath).ToLowerInvariant();
                return extension switch
                {
                    ".wav" => new DecodedSound(File.ReadAllBytes(filePath), 0, AudioChannels.Stereo, isWaveFile: true),
                    ".ogg" => DecodeOggFile(filePath),
                    ".mp3" => DecodeMp3File(filePath, reportedPath),
                    ".xa" => DecodeXaFile(filePath),
                    _ => throw new NotSupportedException($"Audio format not supported: {extension}")
                };
            }
            catch (SoundLoadException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new SoundLoadException(reportedPath, $"Failed to load sound from {filePath}", ex);
            }
        }

        private static DecodedSound DecodeOggFile(string filePath)
        {
            using var vorbisReader = new VorbisReader(filePath);

            // Get audio properties
            var sampleRate = vorbisReader.SampleRate;
            var channels = vorbisReader.Channels;
            var totalSamples = (int)vorbisReader.TotalSamples;

            // Read all samples into a float array
            var floatBuffer = new float[totalSamples * channels];
            var samplesRead = vorbisReader.ReadSamples(floatBuffer, 0, floatBuffer.Length);

            // Convert float samples to 16-bit PCM
            var pcmData = new byte[samplesRead * 2]; // 16-bit = 2 bytes per sample
            for (int i = 0; i < samplesRead; i++)
            {
                // Clamp and convert float [-1.0, 1.0] to short [-32768, 32767]
                var sample = Math.Clamp(floatBuffer[i], -1.0f, 1.0f);
                var pcmSample = (short)(sample * 32767);

                // Write as little-endian 16-bit
                pcmData[i * 2] = (byte)(pcmSample & 0xFF);
                pcmData[i * 2 + 1] = (byte)((pcmSample >> 8) & 0xFF);
            }

            var audioChannels = channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;
            return new DecodedSound(pcmData, sampleRate, audioChannels);
        }

        private static DecodedSound DecodeXaFile(string filePath)
        {
            var decoded = XaDecoder.Decode(File.ReadAllBytes(filePath));
            var audioChannels = decoded.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;
            return new DecodedSound(decoded.PcmData, decoded.SampleRate, audioChannels);
        }

        private static DecodedSound DecodeMp3File(string filePath, string reportedPath)
        {
            try
            {
                var runtime = FfmpegRuntime.EnsureConfigured();
                if (!runtime.IsAvailable)
                {
                    throw new SoundLoadException(reportedPath,
                        $"Bundled FFmpeg runtime is not available: {runtime.DiagnosticReason} " +
                        $"Rebuild or reinstall CX to restore it.\n" +
                        $"Alternatively, convert {Path.GetFileName(filePath)} to WAV or OGG format.");
                }

                // First, probe the file to get audio information
                var mediaInfo = FFProbe.Analyse(filePath);
                var audioStream = mediaInfo.PrimaryAudioStream;

                if (audioStream == null)
                {
                    throw new InvalidOperationException($"No audio stream found in file: {filePath}");
                }

                // Detect original channel count and preserve it
                var originalChannels = audioStream.Channels;
                var targetChannels = originalChannels > 0 ? originalChannels : 2; // Default to stereo if unknown

                // Use FFMpegCore to convert MP3 to raw PCM data
                using var outputStream = new MemoryStream();

                // Convert MP3 to raw PCM data (no WAV header, just samples)
                // Preserve original channel count instead of forcing stereo output
                // Note: MonoGame only supports Mono/Stereo, so 3+ channels will be downmixed to stereo
                FFMpegArguments
                    .FromFileInput(filePath)
                    .OutputToPipe(new StreamPipeSink(outputStream), options => options
                        .WithAudioCodec("pcm_s16le") // 16-bit signed little-endian PCM
                        .WithAudioSamplingRate(44100) // Standard sample rate
                        .WithCustomArgument($"-ac {targetChannels}") // Preserve original channel count
                        .ForceFormat("s16le")) // Raw 16-bit little-endian format (no container)
                    .ProcessSynchronously();

                // Validate output stream
                if (outputStream.Length == 0)
                {
                    throw new InvalidOperationException("FFMpeg produced empty output stream");
                }

                // Map channel count to MonoGame's AudioChannels enum (only supports Mono/Stereo)
                const int sampleRate = 44100;
                var audioChannels = targetChannels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;
                return new DecodedSound(outputStream.ToArray(), sampleRate, audioChannels);
            }
            catch (SoundLoadException)
            {
                throw;
            }
            catch (FileNotFoundException ex) when (ex.Message.Contains("ffmpeg"))
            {
                throw new SoundLoadException(reportedPath,
                    $"FFMpeg binary not found. The bundled platform FFmpeg runtime is missing or unusable. " +
                    $"Rebuild or reinstall CX to restore it.\n" +
                    $"Alternatively, convert {Path.GetFileName(filePath)} to WAV or OGG format.", ex);
            }
            catch (Exception ex)
            {
                throw new SoundLoadException(reportedPath,
                    $"Failed to convert MP3 file using bundled FFMpeg: {filePath}. " +
                    $"Error: {ex.Message}. Consider converting the file to WAV or OGG format for better compatibility.", ex);
            }
        }

        #endregion

        #region IDisposable Implementation

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _soundEffect?.Dispose();
                    _soundEffect = null;
                    // Release the normalized PCM so a disposed cache entry does
                    // not retain decoded audio; live voices/events keep their
                    // own source references.
                    _offlineSource = null;
                }
                _disposed = true;
            }
        }

        #endregion
    }

    /// <summary>
    /// Audio read and decoded off the update thread (HPA-1224): 16-bit PCM, or
    /// a WAV file's raw bytes. <see cref="ManagedSound"/> creates the
    /// SoundEffect from it on the update thread. Render mode instead carries the
    /// normalized s16le stereo 48 kHz PCM here.
    /// </summary>
    public sealed class DecodedSound
    {
        public DecodedSound(byte[] data, int sampleRate, AudioChannels channels, bool isWaveFile = false)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            SampleRate = sampleRate;
            Channels = channels;
            IsWaveFile = isWaveFile;
        }

        public byte[] Data { get; }
        public int SampleRate { get; }
        public AudioChannels Channels { get; }
        public bool IsWaveFile { get; }
    }

    /// <summary>
    /// Exception thrown when sound loading fails
    /// </summary>
    public class SoundLoadException : Exception
    {
        public string SoundPath { get; }

        public SoundLoadException(string soundPath, string message) : base(message)
        {
            SoundPath = soundPath;
        }

        public SoundLoadException(string soundPath, string message, Exception innerException) : base(message, innerException)
        {
            SoundPath = soundPath;
        }
    }
}
