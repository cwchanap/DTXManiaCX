using System;
using System.Collections.Generic;
using System.IO;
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
    private readonly FixedFrameClock _clock;
    private readonly Action<string> _reportFatalFailure;
    private readonly ILogger _logger;
    private readonly List<OfflineVoiceEvent> _events = new();
    private long _captureStartFrame = -1;
    private long _sealedFrame = -1;
    private int _nextVoiceId;

    public OfflineSoundTransport(
        FixedFrameClock clock,
        Action<string> reportFatalFailure,
        ILogger? logger = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _reportFatalFailure = reportFatalFailure
            ?? throw new ArgumentNullException(nameof(reportFatalFailure));
        _logger = logger ?? NullLogger.Instance;
    }

    public long SamplesPerFrame => GameConstants.OfflineCapture.SamplesPerFrame;

    /// <summary>Current absolute frame index on the fixed clock.</summary>
    public long CurrentFrame => _clock.CompletedFrameCount;

    internal int CreateVoiceId() => Interlocked.Increment(ref _nextVoiceId);

    public OfflineSoundVoice CreateVoice(OfflineAudioSource source) =>
        new(this, source);

    public void BeginCapture(long startFrameIndex)
    {
        lock (_sync)
        {
            _captureStartFrame = startFrameIndex;
            _sealedFrame = -1;
            _events.Clear();
        }
    }

    public void EndCapture(long frameCount)
    {
        lock (_sync)
        {
            _sealedFrame = frameCount;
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

    public float[] RenderMix(long frameCount)
    {
        OfflineVoiceEvent[] snapshot;
        lock (_sync)
        {
            snapshot = _events.ToArray();
        }

        return OfflineAudioMixer.Mix(snapshot, frameCount);
    }

    public void WritePcm(Stream destination, long frameCount, CancellationToken cancellationToken)
    {
        var mix = RenderMix(frameCount);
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
