using System;
using System.IO;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework.Audio;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Handles loading and managing background music for gameplay
    /// Provides async loading and creates SongTimer instances for precise timing
    /// </summary>
    public class AudioLoader : IDisposable
    {
        #region Private Fields

        private readonly IResourceManager _resourceManager;
        private readonly IGameSoundFactory _soundFactory;
        private ISound? _loadedSound;
        private bool _ownsLoadedSound;
        private bool _disposed = false;

        #endregion

        #region Properties

        /// <summary>
        /// Whether audio is currently loaded and ready
        /// </summary>
        public bool IsLoaded => _loadedSound != null && !_disposed;

        /// <summary>
        /// Path to the currently loaded audio file
        /// </summary>
        public string LoadedAudioPath { get; private set; } = "";

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a new AudioLoader with the specified resource manager
        /// </summary>
        /// <param name="resourceManager">Resource manager for loading audio files</param>
        public AudioLoader(IResourceManager resourceManager)
            : this(resourceManager, null)
        {
        }

        public AudioLoader(IResourceManager resourceManager, IGameSoundFactory? soundFactory)
        {
            _resourceManager = resourceManager ?? throw new ArgumentNullException(nameof(resourceManager));
            _soundFactory = soundFactory ?? LiveGameSoundFactory.Default;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Loads background music asynchronously
        /// </summary>
        /// <param name="audioPath">Path to the audio file (absolute or relative to DTX file)</param>
        /// <returns>Task that completes when loading is finished</returns>
        public async Task LoadBackgroundMusicAsync(string audioPath)
        {
            if (string.IsNullOrEmpty(audioPath))
                throw new ArgumentException("Audio path cannot be null or empty", nameof(audioPath));

            if (_disposed)
                throw new ObjectDisposedException(nameof(AudioLoader));

            // Dispose previous sound if any
            UnloadCurrentSound();

            try
            {
                // Validate file exists
                if (!File.Exists(audioPath))
                {
                    throw new FileNotFoundException($"Audio file not found: {audioPath}");
                }

                // For DTX audio files, we need to bypass the ResourceManager's skin system
                // and load the sound directly since these files are not part of the skin
                // Decode and create stay on the worker, exactly as before; the
                // factory keeps chart audio off skin resolution and, in render
                // mode, off native SoundEffect construction.
                _loadedSound = await Task.Run(
                    () => _soundFactory.Create(_soundFactory.Decode(audioPath, audioPath), audioPath));
                _loadedSound.AddReference(); // Ensure proper reference counting
                _ownsLoadedSound = true;
                LoadedAudioPath = audioPath;

            }
            catch (Exception ex)
            {
                UnloadCurrentSound();
                _soundFactory.ReportLoadFailure(audioPath, ex);
                throw new InvalidOperationException($"Failed to load background music: {audioPath}", ex);
            }
        }

        /// <summary>
        /// Creates a SongTimer instance for the loaded audio
        /// </summary>
        /// <param name="logger">Optional logger action for logging errors and warnings</param>
        /// <returns>SongTimer instance, or null if no audio is loaded</returns>
        public SongTimer? CreateSongTimer(Action<string>? logger = null)
            => CreateSongTimer(100, 0.0f, logger);

        public SongTimer? CreateSongTimer(
            int playSpeedPercent,
            float runtimePitch,
            Action<string>? logger = null)
        {
            if (!IsLoaded)
            {
                logger?.Invoke("AudioLoader: Cannot create SongTimer - no audio loaded");
                return null;
            }

            try
            {
                var soundInstance = _loadedSound?.CreateInstance();
                if (soundInstance == null)
                {
                    logger?.Invoke("AudioLoader: Failed to create sound instance");
                    return null;
                }

                var songTimer = new SongTimer(soundInstance, playSpeedPercent, logger)
                {
                    Pitch = runtimePitch
                };
                return songTimer;
            }
            catch (Exception ex)
            {
                logger?.Invoke($"AudioLoader: Failed to create SongTimer: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Preloads audio for a specific chart
        /// </summary>
        /// <param name="chartPath">Path to the DTX chart file</param>
        /// <param name="backgroundAudioPath">Path to the background audio (from ParsedChart) - should already be resolved</param>
        /// <returns>Task that completes when preloading is finished</returns>
        public async Task PreloadForChartAsync(string chartPath, string backgroundAudioPath)
        {
            if (string.IsNullOrEmpty(backgroundAudioPath))
            {
                return;
            }


            // The background audio path should already be resolved by DTXChartParser
            // Just use it directly without further path manipulation
            await LoadBackgroundMusicAsync(backgroundAudioPath);
        }

        /// <summary>
        /// Unloads the currently loaded audio
        /// </summary>
        public void UnloadCurrentSound()
        {
            if (_loadedSound != null)
            {
                if (_ownsLoadedSound)
                    _loadedSound.RemoveReference();
                _loadedSound = null;
                _ownsLoadedSound = false;
                LoadedAudioPath = "";
            }
        }

        /// <summary>
        /// Binds a sound owned by PreparedGameplayAudioSet. AudioLoader creates
        /// and disposes playback instances but never releases the borrowed sound.
        /// </summary>
        public void BindBorrowedBackground(ISound? borrowedSound, string? sourcePath)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(AudioLoader));

            UnloadCurrentSound();
            _loadedSound = borrowedSound;
            _ownsLoadedSound = false;
            LoadedAudioPath = borrowedSound != null ? sourcePath ?? string.Empty : string.Empty;
        }

        /// <summary>
        /// Gets information about the loaded audio
        /// </summary>
        /// <returns>Audio information, or null if no audio is loaded</returns>
        public AudioInfo? GetAudioInfo()
        {
            if (!IsLoaded)
                return null;

            return new AudioInfo
            {
                FilePath = LoadedAudioPath,
                FileName = Path.GetFileName(LoadedAudioPath),
                FileSize = File.Exists(LoadedAudioPath) ? new FileInfo(LoadedAudioPath).Length : 0,
                IsLoaded = true
            };
        }

        #endregion

        #region IDisposable Implementation

        /// <summary>
        /// Disposes the AudioLoader and releases resources
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Protected dispose method
        /// </summary>
        /// <param name="disposing">Whether disposing from Dispose() call</param>
        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                UnloadCurrentSound();
                _disposed = true;
            }
        }

        #endregion
    }

    /// <summary>
    /// Information about loaded audio
    /// </summary>
    public class AudioInfo
    {
        public string FilePath { get; set; } = "";
        public string FileName { get; set; } = "";
        public long FileSize { get; set; }
        public bool IsLoaded { get; set; }

        public override string ToString()
        {
            return $"Audio: {FileName} ({FileSize / 1024}KB) - {(IsLoaded ? "Loaded" : "Not Loaded")}";
        }
    }
}
