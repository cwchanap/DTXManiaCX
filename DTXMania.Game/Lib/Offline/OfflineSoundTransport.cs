using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Audio transport that the game-owned offline capture consumes (HPA-1019): the
/// fixture-free counterpart of the native mixer. Records only capture-relative
/// voice decisions and renders the exact integer sample grid after the capture is
/// sealed.
/// </summary>
internal interface IOfflineAudioTrack
{
    long SamplesPerFrame { get; }

    void BeginCapture(long startFrameIndex);

    void EndCapture(long frameCount);

    /// <summary>
    /// Discards the recorded log of a failed or disposed capture: later decisions
    /// are outside any capture, and the retained normalized PCM is released.
    /// </summary>
    void AbandonCapture();

    void WritePcm(Stream destination, long frameCount, CancellationToken cancellationToken);
}

/// <summary>
/// Game-owned simulated-voice transport for render mode (HPA-1019). One instance
/// per render process: it creates the voices every <see cref="ManagedSound"/>
/// hands out, records the ordered decisions on the fixed frame clock, and mixes
/// them for the mux after the capture seals. It never touches a sound card.
/// </summary>
internal sealed class OfflineSoundTransport : IOfflineAudioTrack
{
    private readonly object _sync = new();
    private readonly PruneSchedule _pruneSchedule;
    private readonly FixedFrameClock _clock;
    private readonly Action<string> _reportFatalFailure;
    private readonly ILogger _logger;
    private readonly List<OfflineVoiceEvent> _events = new();
    private readonly Dictionary<int, OfflineSoundVoice> _voices = new();
    private long _captureStartFrame = -1;
    private long _sealedFrame = -1;
    private int _nextVoiceId;

    public OfflineSoundTransport(
        FixedFrameClock clock,
        Action<string> reportFatalFailure,
        ILogger? logger = null)
        : this(clock, reportFatalFailure, logger, TimeSpan.FromSeconds(1))
    {
    }

    internal OfflineSoundTransport(
        FixedFrameClock clock,
        Action<string> reportFatalFailure,
        ILogger? logger,
        TimeSpan pruneInterval,
        Action<Action>? pruneScheduler = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _reportFatalFailure = reportFatalFailure
            ?? throw new ArgumentNullException(nameof(reportFatalFailure));
        _logger = logger ?? NullLogger.Instance;
        if (pruneInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pruneInterval));
        }

        // Finished fire-and-forget voices must be released even when no further
        // voice is created and capture never starts: a weak periodic pruner does
        // it independently of gameplay events without keeping the transport alive.
        _pruneSchedule = new PruneSchedule(this, pruneInterval, pruneScheduler);
    }

    public long SamplesPerFrame => GameConstants.OfflineCapture.SamplesPerFrame;

    /// <summary>
    /// Lock guarding the voice registry and every voice's playback state. The
    /// periodic pruner and the game thread's play/pause/resume/stop transitions
    /// are serialized on it, so a prune pass can never observe a half-applied
    /// transition (e.g. Playing republished before its new segment start).
    /// </summary>
    internal object VoiceStateLock => _sync;

    /// <summary>
    /// Test-only seam: invoked inside a paused voice's Resume transition after
    /// Playing is published and before the new segment start is set, while
    /// <see cref="VoiceStateLock"/> is held. Lets the deterministic resume/prune
    /// race test run a real prune pass exactly in that window.
    /// </summary>
    internal Action? ResumeTransitionGate { get; set; }

    /// <summary>Current absolute frame index on the fixed clock.</summary>
    public long CurrentFrame => _clock.CompletedFrameCount;

    internal int CreateVoiceId() => Interlocked.Increment(ref _nextVoiceId);

    public OfflineSoundVoice CreateVoice(OfflineAudioSource source)
    {
        var voice = new OfflineSoundVoice(this, source);
        RegisterVoice(voice);
        return voice;
    }

    /// <summary>
    /// Registers a voice that is starting playback. Called on every fresh start,
    /// including a replay of an owned voice that a previous prune removed; active
    /// and paused voices must stay visible for capture-start seeding.
    /// </summary>
    internal void RegisterVoice(OfflineSoundVoice voice)
    {
        lock (_sync)
        {
            PruneFinishedVoicesLocked();
            _voices[voice.VoiceId] = voice;
        }
    }

    internal int RegisteredVoiceCount
    {
        get
        {
            lock (_sync)
            {
                return _voices.Count;
            }
        }
    }

    private void PruneFinishedVoices()
    {
        lock (_sync)
        {
            PruneFinishedVoicesLocked();
        }
    }

    /// <summary>Test-only: runs one periodic prune pass synchronously.</summary>
    internal void PruneFinishedVoicesNow() => PruneFinishedVoices();

    /// <summary>
    /// Test-only: true when another thread currently owns
    /// <see cref="VoiceStateLock"/>.
    /// </summary>
    internal bool IsVoiceStateLockHeldByAnotherThreadForTest()
    {
        if (!Monitor.TryEnter(_sync))
        {
            return true;
        }

        Monitor.Exit(_sync);
        return false;
    }

    private void PruneFinishedVoicesLocked()
    {
        if (_voices.Count == 0)
        {
            return;
        }

        List<int>? finished = null;
        foreach (var pair in _voices)
        {
            if (pair.Value.IsFinished)
            {
                (finished ??= new List<int>()).Add(pair.Key);
            }
        }

        if (finished == null)
        {
            return;
        }

        foreach (var voiceId in finished)
        {
            _voices.Remove(voiceId);
        }
    }

    internal void UnregisterVoice(int voiceId)
    {
        lock (_sync)
        {
            _voices.Remove(voiceId);
        }
    }

    public void BeginCapture(long startFrameIndex)
    {
        lock (_sync)
        {
            _captureStartFrame = startFrameIndex;
            _sealedFrame = -1;
            _events.Clear();
            PruneFinishedVoicesLocked();

            // Voices that were already playing when capture started (menu/transition
            // skins, background, or a caller that started mid-playback) are seeded as
            // frame-zero decisions carrying their current position and settings; a
            // later stop/volume event alone could not create them in the mixer.
            foreach (var voice in _voices.Values.OrderBy(voice => voice.VoiceId))
            {
                if (!voice.TryCaptureStartState(out var startEvent, out var paused))
                {
                    continue;
                }

                _events.Add(startEvent);
                if (paused)
                {
                    _events.Add(new OfflineVoiceEvent(
                        0,
                        voice.VoiceId,
                        OfflineVoiceEventKind.Pause,
                        startEvent.Source,
                        startEvent.Volume,
                        startEvent.Pan,
                        startEvent.Loop,
                        startEvent.SampleOffset));
                }
            }
        }
    }

    public void EndCapture(long frameCount)
    {
        lock (_sync)
        {
            _sealedFrame = frameCount;
        }
    }

    public void AbandonCapture()
    {
        lock (_sync)
        {
            // The failed/disposed capture never renders its log: stop recording and
            // drop the events, which is what retains the normalized PCM sources.
            _captureStartFrame = -1;
            _sealedFrame = -1;
            _events.Clear();
        }
    }

    /// <summary>
    /// Records one ordered decision at the current capture-relative frame. Events
    /// before capture start, and decisions taken after the capture sealed, are
    /// outside the capture window and therefore never audible.
    /// </summary>
    public void RecordDecision(
        int voiceId,
        OfflineVoiceEventKind kind,
        OfflineAudioSource source,
        float volume,
        float pan,
        bool loop,
        long sampleOffset)
    {
        lock (_sync)
        {
            if (_captureStartFrame < 0)
            {
                return;
            }

            var frame = _clock.CompletedFrameCount - _captureStartFrame;
            if (frame < 0 || (_sealedFrame >= 0 && frame >= _sealedFrame))
            {
                return;
            }

            _events.Add(new OfflineVoiceEvent(
                frame,
                voiceId,
                kind,
                source,
                volume,
                pan,
                loop,
                sampleOffset));
        }
    }

    /// <summary>
    /// Renders exactly <paramref name="frameCount"/> frames of the recorded log.
    /// Called off the game thread after the capture sealed.
    /// </summary>
    internal IReadOnlyList<OfflineVoiceEvent> SnapshotEvents()
    {
        lock (_sync)
        {
            return _events.ToArray();
        }
    }

    public float[] RenderMix(long frameCount, CancellationToken cancellationToken = default)
    {
        OfflineVoiceEvent[] snapshot;
        lock (_sync)
        {
            snapshot = _events.ToArray();
        }

        return OfflineAudioMixer.Mix(snapshot, frameCount, cancellationToken);
    }

    public void WritePcm(Stream destination, long frameCount, CancellationToken cancellationToken)
    {
        var mix = RenderMix(frameCount, cancellationToken);
        OfflineAudioMixer.WriteS16le(destination, mix, cancellationToken);
    }

    /// <summary>
    /// Weak periodic pruner: it never roots the transport, and disposes itself
    /// once the transport has been collected.
    /// </summary>
    private sealed class PruneSchedule
    {
        private readonly WeakReference<OfflineSoundTransport> _target;
        private Timer? _timer;

        public PruneSchedule(
            OfflineSoundTransport target,
            TimeSpan interval,
            Action<Action>? scheduler = null)
        {
            _target = new WeakReference<OfflineSoundTransport>(target);
            if (scheduler != null)
            {
                // Test seam: the periodic pass is driven explicitly instead of by
                // a wall-clock timer, so release tests need no interval assumption.
                scheduler(Tick);
                return;
            }

            _timer = new Timer(_ => Tick(), null, interval, interval);
        }

        private void Tick()
        {
            if (_target.TryGetTarget(out var target))
            {
                target.PruneFinishedVoices();
                return;
            }

            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>
    /// Fatal normalization/decode signal. The capture session keeps one sticky
    /// failure so an upstream stage catch cannot hide a corrupt required chart
    /// sound. Live mode never creates this transport.
    /// </summary>
    public void ReportLoadFailure(string sourcePath, Exception exception)
    {
        var message = $"Offline render audio failed ({sourcePath}): {exception.Message}";
        _logger.LogError(exception, "{Message}", message);
        _reportFatalFailure(message);
    }
}
