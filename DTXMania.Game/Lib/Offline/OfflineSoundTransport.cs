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
    private readonly Timer? _pruneTimer;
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

        // Fire-and-forget sounds can finish even if no more voices are created.
        // Keep the timer alive with the transport, but only capture a weak reference.
        var target = new WeakReference<OfflineSoundTransport>(this);
        void Prune(object? state)
        {
            if (target.TryGetTarget(out var transport))
            {
                transport.PruneFinishedVoicesNow();
            }
            else if (state is Timer timer)
            {
                timer.Dispose();
            }
        }

        if (pruneScheduler != null)
        {
            pruneScheduler(() => Prune(null));
            return;
        }

        // This overload passes the timer itself to the callback.
        _pruneTimer = new Timer(Prune);
        _pruneTimer.Change(pruneInterval, pruneInterval);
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

    /// <summary>
    /// When false, a voice still playing at capture start (e.g. the Title voice
    /// running into Song Select) is not seeded, so the capture opens silent and
    /// records only sounds started inside it. Paused voices are still seeded so
    /// a later resume continues. The game's render mode sets false.
    /// </summary>
    internal bool SeedPlayingVoicesAtCaptureStart { get; init; } = true;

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

    internal void PruneFinishedVoicesNow()
    {
        lock (_sync)
        {
            PruneFinishedVoicesLocked();
        }
    }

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
        // Dictionary.Remove preserves active enumerators on .NET Core 3+.
        foreach (var (id, voice) in _voices)
        {
            if (voice.IsFinished)
            {
                _voices.Remove(id);
            }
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

            // Seed the mixer in creation order before recording live decisions.
            foreach (var voice in _voices.Values.OrderBy(voice => voice.VoiceId))
            {
                voice.AppendCaptureStartEvents(_events, SeedPlayingVoicesAtCaptureStart);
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

            var frame = CurrentFrame - _captureStartFrame;
            if (frame < 0 || (_sealedFrame >= 0 && frame >= _sealedFrame))
            {
                return;
            }

            _events.Add(new OfflineVoiceEvent(frame, voiceId, kind, source, volume, pan, loop, sampleOffset));
        }
    }

    internal IReadOnlyList<OfflineVoiceEvent> SnapshotEvents()
    {
        lock (_sync)
        {
            return _events.ToArray();
        }
    }

    // Copy under the lock, then mix the sealed log off the game thread.
    public float[] RenderMix(long frameCount, CancellationToken cancellationToken = default) =>
        OfflineAudioMixer.Mix(SnapshotEvents(), frameCount, cancellationToken);

    public void WritePcm(Stream destination, long frameCount, CancellationToken cancellationToken)
    {
        var mix = RenderMix(frameCount, cancellationToken);
        OfflineAudioMixer.WriteS16le(destination, mix, cancellationToken);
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
