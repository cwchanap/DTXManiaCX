using System;
using System.Collections.Generic;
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
        VoiceId = transport.CreateVoiceId();
    }

    internal int VoiceId { get; }

    /// <summary>
    /// True when the voice no longer needs to be tracked for capture-start
    /// seeding: it was started and has stopped or reached the end of its
    /// one-shot duration. Never-started voices and paused/looped voices are kept
    /// because an owner may still start or resume them inside the capture.
    /// </summary>
    /// <remarks>Callers must hold <see cref="OfflineSoundTransport.VoiceStateLock"/>.</remarks>
    internal bool IsFinished => _disposed || (_hasStarted && CurrentState == SoundState.Stopped);

    // A one-shot ends on the sample clock, even without an explicit Stop.
    private SoundState StateAt(long sampleOffset) =>
        _state == SoundState.Playing && !_looped && sampleOffset >= _source.SampleFrames
            ? SoundState.Stopped
            : _state;

    private SoundState CurrentState => StateAt(ElapsedSamples());

    /// <summary>Seed existing voices at their current sample position under the transport lock.</summary>
    internal void AppendCaptureStartEvents(List<OfflineVoiceEvent> events, bool seedPlaying = true)
    {
        var elapsed = ElapsedSamples();
        var state = StateAt(elapsed);
        if (state == SoundState.Stopped || (!seedPlaying && state != SoundState.Paused))
        {
            return;
        }

        var start = new OfflineVoiceEvent(0, VoiceId, OfflineVoiceEventKind.Start, _source, _volume, _pan, _looped, elapsed);
        events.Add(start);
        if (state == SoundState.Paused)
        {
            events.Add(start with { Kind = OfflineVoiceEventKind.Pause });
        }
    }

    public float Volume
    {
        get => _volume;
        set
        {
            lock (_transport.VoiceStateLock)
            {
                ThrowIfDisposed();
                var wasRunning = CurrentState != SoundState.Stopped;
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
                var wasRunning = CurrentState != SoundState.Stopped;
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
                return CurrentState;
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
                // Check before the flip. Looping cannot revive a finished one-shot,
                // and unlooping a live voice still needs to reach the mixer.
                _state = CurrentState;
                _looped = value;
                RecordIfRunning(OfflineVoiceEventKind.Loop, _state != SoundState.Stopped);
            }
        }
    }

    public void Play()
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            if (CurrentState == SoundState.Playing)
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
            StartSegment(OfflineVoiceEventKind.Start);
        }
    }

    public void Pause()
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            if (CurrentState != SoundState.Playing)
            {
                return;
            }

            _sampleOffset = ElapsedSamples();
            _state = SoundState.Paused;
            Record(OfflineVoiceEventKind.Pause, _sampleOffset);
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
            StartSegment(OfflineVoiceEventKind.Resume);
        }
    }

    private void StartSegment(OfflineVoiceEventKind kind)
    {
        _segmentStartFrame = _transport.CurrentFrame;
        // A previous prune may have removed this voice from capture-start seeding.
        _transport.RegisterVoice(this);
        Record(kind, _sampleOffset);
    }

    public void Stop()
    {
        lock (_transport.VoiceStateLock)
        {
            ThrowIfDisposed();
            if (_state == SoundState.Stopped)
            {
                return;
            }

            _state = SoundState.Stopped;
            _sampleOffset = 0;
            Record(OfflineVoiceEventKind.Stop, 0);
        }
    }

    public void Stop(bool immediate) => Stop();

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
                Record(OfflineVoiceEventKind.Dispose, 0);
            }

            _state = SoundState.Stopped;
            _disposed = true;
            _transport.UnregisterVoice(VoiceId);
        }
    }

    private void RecordIfRunning(OfflineVoiceEventKind kind, bool wasRunning)
    {
        // Otherwise the next Start event carries the new settings.
        if (wasRunning)
        {
            Record(kind, _sampleOffset);
        }
    }

    private void Record(OfflineVoiceEventKind kind, long sampleOffset) =>
        _transport.RecordDecision(VoiceId, kind, _source, _volume, _pan, _looped, sampleOffset);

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
