using System;
using System.Threading;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework.Audio;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// Playback state of the song-select preview (HPA-802). <see cref="None"/> is
    /// ordinary interactive mode; <see cref="Prepared"/>, <see cref="Playing"/> and
    /// <see cref="Failed"/> track the stopped prepared preview lifecycle.
    /// </summary>
    internal enum SongSelectionPreviewState
    {
        None,
        Prepared,
        Playing,
        Failed
    }

    /// <summary>
    /// Owns the song-select preview audio facts (HPA-802): the managed preview
    /// sound/instance references, the ordinary rest-gated start, stopped prepared
    /// playback, playback state and elapsed playback time. Accepts audio paths
    /// only — no songs, charts or UI.
    ///
    /// HPA-1224: like NX's PreviewSoundWait, an ordinary preview is only loaded
    /// once the cursor has rested on the song for
    /// <see cref="SongSelectionUILayout.Timing.PreviewSoundWaitSeconds"/>; the
    /// decode runs on a worker through <see cref="IBackgroundAssetLoader"/> and the
    /// result is discarded if the selection moved on meanwhile. The prepared-chart
    /// path still loads synchronously through the resource manager, because the
    /// prepare command reports whether the preview loaded.
    /// </summary>
    internal sealed class SongSelectionPreviewController
    {
        private readonly Func<IResourceManager?> _getResourceManager;
        private readonly IBackgroundAssetLoader? _loader;
        private readonly ILogger _logger;
        private readonly Func<ISound?, ISoundInstance?> _createInstance;
        private ISound? _sound;
        private ISoundInstance? _instance;
        private string? _pendingPath;
        private string? _inFlightPath;
        private double _restSeconds;
        private int _requestVersion;
        private double _playedMs;
        private SongSelectionPreviewState _state = SongSelectionPreviewState.None;

        public SongSelectionPreviewController(
            Func<IResourceManager?> getResourceManager,
            IBackgroundAssetLoader? loader,
            ILogger logger)
            : this(getResourceManager, loader, logger, CreateProductionInstance)
        {
        }

        // HPA-802 review: narrow test seam — tests supply this delegate to drive the
        // real successful-play path with fake instances. Production keeps the
        // three-argument constructor; the sound factory already chose the voice
        // implementation when the ManagedSound was constructed (HPA-1019).
        internal SongSelectionPreviewController(
            Func<IResourceManager?> getResourceManager,
            IBackgroundAssetLoader? loader,
            ILogger logger,
            Func<ISound?, ISoundInstance?> createInstance)
        {
            _getResourceManager = getResourceManager ?? throw new ArgumentNullException(nameof(getResourceManager));
            _loader = loader;
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _createInstance = createInstance ?? throw new ArgumentNullException(nameof(createInstance));
        }

        private static ISoundInstance? CreateProductionInstance(ISound? previewSound) =>
            previewSound?.CreateInstance();

        /// <summary>Playback state of the prepared preview; <see cref="SongSelectionPreviewState.None"/> in ordinary mode.</summary>
        public SongSelectionPreviewState PreparedState => _state;

        /// <summary>Actual playback time of the prepared preview, in milliseconds.</summary>
        public double PlayedMs => _playedMs;

        /// <summary>
        /// Length of one pass of the prepared preview sound, in milliseconds;
        /// 0 in ordinary mode or before the prepared sound loaded.
        /// </summary>
        public double PreparedDurationMs
        {
            get
            {
                // Read the reference once: a concurrent Stop() can release it.
                var sound = _sound;
                return _state != SongSelectionPreviewState.None && sound != null
                    ? sound.Duration.TotalMilliseconds
                    : 0.0;
            }
        }

        /// <summary>True while a managed preview sound reference is held.</summary>
        public bool HasLoadedSound => _sound != null;

        /// <summary>True while an ordinary preview waits for the cursor to rest.</summary>
        public bool IsWaitingForRest => _pendingPath != null;

        /// <summary>
        /// Requests the ordinary interactive preview. Fully resets any previous
        /// preview first (the controller is single-voice, so a caller that skipped
        /// Stop cannot leave a previous instance audible); nothing is read until
        /// the cursor has rested for the preview wait (HPA-1224).
        /// </summary>
        public void RequestPreview(string previewPath)
        {
            Stop();
            _pendingPath = previewPath;
        }

        /// <summary>
        /// Loads the prepared preview synchronously but keeps it stopped: a
        /// successful load publishes the <see cref="SongSelectionPreviewState.Prepared"/>
        /// state with a zeroed elapsed time; a failed or throwing load releases
        /// any fallback and reports false.
        /// </summary>
        public bool LoadStopped(string previewPath)
        {
            Stop();

            try
            {
                // TryLoadSound reports the failure LoadSound hides behind its
                // silent fallback; a failed load releases the fallback it got.
                var resourceManager = _getResourceManager();
                if (resourceManager != null
                    && resourceManager.TryLoadSound(previewPath, out _sound)
                    && _sound != null)
                {
                    _playedMs = 0.0;
                    _state = SongSelectionPreviewState.Prepared;
                    return true;
                }

                ReleaseSoundReference();
                return false;
            }
            catch (Exception)
            {
                ReleaseSoundReference();
                return false;
            }
        }

        /// <summary>
        /// Explicitly starts the stopped prepared preview. Idempotent while playing;
        /// an instance that stopped unexpectedly marks the state Failed and never
        /// restarts. Returns the existing error messages verbatim.
        /// </summary>
        public (bool Success, string? Error) StartPrepared()
        {
            if (_state == SongSelectionPreviewState.Playing)
            {
                if (_instance?.State == SoundState.Playing)
                    return (true, null);

                _state = SongSelectionPreviewState.Failed;
                return (false, "The prepared preview stopped unexpectedly.");
            }

            if (_state != SongSelectionPreviewState.Prepared)
                return (false, "The prepared chart preview is not ready to play.");

            try
            {
                if (_instance != null)
                    DisposeInstance();

                _instance = _createInstance(_sound);
                if (_instance == null)
                    return MarkFailed("The prepared chart preview instance could not be created.");

                _instance.Volume = SongSelectionUILayout.Audio.PreviewSoundVolume;
                _instance.IsLooped = true;
                _instance.Play();
                _playedMs = 0.0;
                _state = SongSelectionPreviewState.Playing;
                return (true, null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Prepared chart preview could not be started");
                DisposeInstance();
                return MarkFailed("The prepared chart preview could not be started.");
            }
        }

        /// <summary>
        /// Stop contract: stop/dispose the current preview instance, release the
        /// managed sound reference, drop any waiting or in-flight ordinary load and
        /// reset the playback state to None and the elapsed time to zero. Idempotent.
        /// </summary>
        public void Stop()
        {
            // An in-flight load for the old request is discarded on arrival.
            _requestVersion++;
            _pendingPath = null;
            _inFlightPath = null;
            _restSeconds = 0.0;

            // Stop preview sound instance
            if (_instance != null)
            {
                try
                {
                    if (_instance.State == SoundState.Playing)
                    {
                        _instance.Stop();
                    }
                }
                catch (Exception)
                {
                }
                finally
                {
                    DisposeInstance();
                }
            }

            // Release managed preview sound reference.
            ReleaseSoundReference();

            // Reset prepared playback state.
            _state = SongSelectionPreviewState.None;
            _playedMs = 0.0;
        }

        /// <summary>
        /// Advances prepared playback time (only while actually playing; a
        /// negative delta clamps to zero, an unexpected stop marks the state Failed
        /// without restarting) and the ordinary rest wait. The wait only counts
        /// while <paramref name="isListMoving"/> is false; once it reaches the
        /// preview wait, the requested preview is decoded off the update thread and
        /// starts as soon as it arrives. A decode still in flight when the list
        /// starts moving is dropped and waits for rest again (HPA-1222), so it never
        /// starts mid-scroll and a reversal still loads it. Prepared, Playing and Failed states never
        /// auto-start or fall back: the wait is only armed by <see cref="RequestPreview"/>.
        /// </summary>
        public void Update(double deltaTime, bool isListMoving = false)
        {
            if (_state == SongSelectionPreviewState.Playing)
            {
                if (_instance?.State == SoundState.Playing)
                {
                    _playedMs += Math.Max(0.0, deltaTime) * 1000.0;
                }
                else
                {
                    // Explicitly-started prepared previews never restart themselves or fall
                    // back to the ordinary primary-chart preview after an unexpected stop.
                    _state = SongSelectionPreviewState.Failed;
                }
            }

            if (isListMoving && _inFlightPath != null)
            {
                _requestVersion++;
                _pendingPath = _inFlightPath;
                _inFlightPath = null;
            }

            if (_pendingPath == null || _state != SongSelectionPreviewState.None)
                return;

            _restSeconds = isListMoving ? 0.0 : _restSeconds + Math.Max(0.0, deltaTime);
            if (_restSeconds < SongSelectionUILayout.Timing.PreviewSoundWaitSeconds)
                return;

            var path = _pendingPath;
            _pendingPath = null;
            if (_loader == null)
                return;

            var request = _requestVersion;
            _inFlightPath = path;
            _loader.LoadSound(path, () => request == Volatile.Read(ref _requestVersion), OnPreviewLoaded);
        }

        private void OnPreviewLoaded(ISound? sound)
        {
            _inFlightPath = null;
            if (sound == null)
                return;

            ReleaseSoundReference();
            _sound = sound;

            try
            {
                DisposeInstance();
                _instance = _createInstance(_sound);
                if (_instance != null)
                {
                    _instance.Volume = SongSelectionUILayout.Audio.PreviewSoundVolume;
                    _instance.IsLooped = true;
                    _instance.Play();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Song preview playback failed");
                DisposeInstance();
            }
        }

        private (bool Success, string? Error) MarkFailed(string error)
        {
            _state = SongSelectionPreviewState.Failed;
            return (false, error);
        }

        private void DisposeInstance()
        {
            if (_instance == null)
                return;

            try
            {
                _instance.Dispose();
            }
            catch (Exception)
            {
            }
            finally
            {
                _instance = null;
            }
        }

        private void ReleaseSoundReference()
        {
            _sound?.RemoveReference();
            _sound = null;
        }
    }
}
