using System;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework.Audio;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Simulated offline voice (HPA-1019). Replaces the native
/// <see cref="SoundInstanceWrapper"/> in render mode: transport state and the
/// audible interval are derived from the fixed frame clock, and every actual
/// start/stop/gain/pan/loop/dispose decision is recorded on the capture-relative
/// frame index. No sound card or wall-clock playback state is involved.
/// </summary>
internal sealed class OfflineSoundVoice : ISoundInstance
{
    private readonly OfflineSoundTransport _transport;
    private readonly OfflineAudioSource _source;
    private readonly int _voiceId;
    private float _volume = 1.0f;
    private float _pitch;
    private float _pan;
    private bool _looped;
    private bool _disposed;
    private bool _hasStarted;
    private SoundState _state = SoundState.Stopped;

    // Playback position bookkeeping: samples already played before the current
    // playing segment, and the absolute frame the segment started on.
    private long _sampleOffset;
    private long _segmentStartFrame;

    public OfflineSoundVoice(OfflineSoundTransport transport, OfflineAudioSource source)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _voiceId = transport.CreateVoiceId();
    }

    internal int VoiceId => _voiceId;

    /// <summary>
    /// True when the voice no longer needs to be tracked for capture-start
    /// seeding: it was started and has stopped or reached the end of its
    /// one-shot duration. Never-started voices and paused/looped voices are kept
    /// because an owner may still start or resume them inside the capture.
    /// </summary>
    /// <remarks>Callers must hold <see cref="OfflineSoundTransport.VoiceStateLock"/>.</remarks>
    internal bool IsFinished
    {
        get
        {
            if (_disposed)
            {
                return true;
            }

            if (_state == SoundState.Paused)
            {
                return false;
            }

            if (_state == SoundState.Stopped)
            {
                return _hasStarted;
            }

            return !_looped && ElapsedSamples() >= _source.SampleFrames;
        }
    }

    /// <summary>
    /// Snapshot of a voice that is already playing or paused when the capture
    /// starts. The transport seeds it as a frame-zero event so its earlier start
    /// is not lost (the mixer cannot create a voice from a later volume/stop
    /// event). Returns false for stopped or naturally-ended voices.
    /// </summary>
    /// <remarks>Callers must hold <see cref="OfflineSoundTransport.VoiceStateLock"/>.</remarks>
    internal bool TryCaptureStartState(out OfflineVoiceEvent startEvent, out bool paused)
    {
        startEvent = default;
        paused = false;
        if (_disposed || _state == SoundState.Stopped)
        {
            return false;
        }

        var elapsed = ElapsedSamples();
        if (_state == SoundState.Playing
            && !_looped
            && elapsed >= _source.SampleFrames)
        {
            return false;
        }

        startEvent = new OfflineVoiceEvent(
            0,
            _voiceId,
            OfflineVoiceEventKind.Start,
            _source,
            _volume,
            _pan,
            _looped,
            elapsed);
        paused = _state == SoundState.Paused;
        return true;
    }

    public float Volume
    {
        get => _volume;
        set
        {
            lock (_transport.VoiceStateLock)
            {
                ThrowIfDisposed();
                var wasRunning = State != SoundState.Stopped;
                _volume = Math.Clamp(value, 0.0f, 1.0f);
                RecordIfRunning(OfflineVoiceEventKind.Volume, wasRunning);
            }
        }
    }

    public float Pitch
    {
        get => _pitch;
        set
        {
            ThrowIfDisposed();
            // v1 captures the default playback profile (pitch 0); no resampling
            // is applied, but the value is kept for existing callers.
            _pitch = Math.Clamp(value, -1.0f, 1.0f);
        }
    }

    public float Pan
    {
        get => _pan;
        set
        {
            lock (_transport.VoiceStateLock)
            {
                ThrowIfDisposed();
                var wasRunning = State != SoundState.Stopped;
                _pan = Math.Clamp(value, -1.0f, 1.0f);
                RecordIfRunning(OfflineVoiceEventKind.Pan, wasRunning);
            }
        }
    }

    public SoundState State
    {
        get
        {
            lock (_transport.VoiceStateLock)
            {
                if (_disposed || _state != SoundState.Playing || _looped)
                {
                    return _state;
                }

                return ElapsedSamples() >= _source.SampleFrames
                    ? SoundState.Stopped
                    : SoundState.Playing;
            }
        }
    }

    public bool IsDisposed => _disposed;

    public bool IsLooped
    {
        get => _looped;
        set
        {
            lock (_transport.VoiceStateLock)
            {
                ThrowIfDisposed();
                // Persist natural completion before changing _looped: once looped,
                // State can no longer derive that the one-shot reached its end.
                if (!_looped
                    && _state == SoundState.Playing
                    && ElapsedSamples() >= _source.SampleFrames)
                {
                    _state = SoundState.Stopped;
                }

                // Capture before flipping _looped: State derives Stopped from
                // !_looped, so rechecking afterwards would resurrect a
                // naturally finished one-shot (or drop unlooping a live loop).
                var wasRunning = State != SoundState.Stopped;
                _looped = value;
                RecordIfRunning(OfflineVoiceEventKind.Loop, wasRunning);
            }
        }
    }

    public void Play()
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            if (State == SoundState.Playing)
            {
                return;
            }

            if (_state == SoundState.Paused)
            {
                Resume();
                return;
            }

            _state = SoundState.Playing;
            _hasStarted = true;
            _sampleOffset = 0;
            _segmentStartFrame = _transport.CurrentFrame;
            // A replay of an owned voice that a prune previously removed must be
            // visible again for capture-start seeding.
            _transport.RegisterVoice(this);
            _transport.RecordDecision(
                _voiceId,
                OfflineVoiceEventKind.Start,
                _source,
                _volume,
                _pan,
                _looped,
                sampleOffset: 0);
        }
    }

    public void Pause()
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            // State (not _state) reports a naturally finished one-shot as
            // Stopped even though _state is still Playing.
            if (State != SoundState.Playing)
            {
                return;
            }

            _sampleOffset = ElapsedSamples();
            _state = SoundState.Paused;
            _transport.RecordDecision(
                _voiceId,
                OfflineVoiceEventKind.Pause,
                _source,
                _volume,
                _pan,
                _looped,
                sampleOffset: _sampleOffset);
        }
    }

    public void Resume()
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            if (_state != SoundState.Paused)
            {
                return;
            }

            _state = SoundState.Playing;
            _transport.ResumeTransitionGate?.Invoke();
            _segmentStartFrame = _transport.CurrentFrame;
            // The periodic prune pass may have observed this transition and removed
            // the voice; re-register so a resumable voice is never lost for
            // capture-start seeding.
            _transport.RegisterVoice(this);
            _transport.RecordDecision(
                _voiceId,
                OfflineVoiceEventKind.Resume,
                _source,
                _volume,
                _pan,
                _looped,
                sampleOffset: _sampleOffset);
        }
    }

    public void Stop()
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            StopCore();
        }
    }

    public void Stop(bool immediate)
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            StopCore();
        }
    }

    public void Dispose()
    {
        lock (_transport.VoiceStateLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_state != SoundState.Stopped)
            {
                _transport.RecordDecision(
                    _voiceId,
                    OfflineVoiceEventKind.Dispose,
                    _source,
                    _volume,
                    _pan,
                    _looped,
                    sampleOffset: 0);
            }

            _state = SoundState.Stopped;
            _disposed = true;
            _transport.UnregisterVoice(_voiceId);
        }
    }

    /// <summary>Caller must hold <see cref="OfflineSoundTransport.VoiceStateLock"/>.</summary>
    private void StopCore()
    {
        if (_state == SoundState.Stopped)
        {
            return;
        }

        _state = SoundState.Stopped;
        _sampleOffset = 0;
        _transport.RecordDecision(
            _voiceId,
            OfflineVoiceEventKind.Stop,
            _source,
            _volume,
            _pan,
            _looped,
            sampleOffset: 0);
    }

    private void RecordIfRunning(OfflineVoiceEventKind kind, bool wasRunning)
    {
        if (!wasRunning)
        {
            // The next Start event carries the current values.
            return;
        }

        _transport.RecordDecision(
            _voiceId,
            kind,
            _source,
            _volume,
            _pan,
            _looped,
            sampleOffset: _sampleOffset);
    }

    private long ElapsedSamples()
    {
        if (_state != SoundState.Playing)
        {
            return _sampleOffset;
        }

        var frames = _transport.CurrentFrame - _segmentStartFrame;
        return _sampleOffset + frames * GameConstants.OfflineCapture.SamplesPerFrame;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(OfflineSoundVoice));
        }
    }
}
