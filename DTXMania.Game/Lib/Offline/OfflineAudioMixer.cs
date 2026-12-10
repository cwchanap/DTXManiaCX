using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using DTXMania.Game.Lib.Config;

namespace DTXMania.Game.Lib.Offline;

/// <summary>Ordered decision recorded for one simulated voice (HPA-1019).</summary>
internal enum OfflineVoiceEventKind
{
    Start,
    Stop,
    Pause,
    Resume,
    Volume,
    Pan,
    Loop,
    Dispose
}

/// <summary>
/// One capture-relative voice decision. <see cref="Frame"/> is the capture frame
/// the decision happened on; the list order is the same-frame application order.
/// <see cref="SampleOffset"/> carries the paused playback position for
/// <see cref="OfflineVoiceEventKind.Resume"/>.
/// </summary>
internal readonly record struct OfflineVoiceEvent(
    long Frame,
    int VoiceId,
    OfflineVoiceEventKind Kind,
    OfflineAudioSource? Source = null,
    float Volume = 1.0f,
    float Pan = 0.0f,
    bool Loop = false,
    long SampleOffset = 0);

/// <summary>
/// Mixes the simulated-voice event log on the exact integer sample grid
/// (HPA-1019): one zeroed interleaved float array of
/// <c>frameCount × samplesPerFrame × 2</c> samples, ordered same-frame mutations
/// applied before the frame is summed, one-shot end and looping derived from the
/// decoded duration, and a single clip after summing.
/// </summary>
/// <remarks>
/// Stereo balance rule: pan 0 preserves both normalized stereo channels; moving
/// away from 0 attenuates the opposite channel linearly, so pan -1 mutes the
/// right channel and pan +1 mutes the left.
/// </remarks>
internal static class OfflineAudioMixer
{
    /// <summary>
    /// Renders exactly <paramref name="frameCount"/> frames of the event log.
    /// <paramref name="events"/> must be in frame order; same-frame events apply
    /// in list order before that frame is summed.
    /// </summary>
    public static float[] Mix(
        IReadOnlyList<OfflineVoiceEvent> events,
        long frameCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (frameCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount));
        }

        cancellationToken.ThrowIfCancellationRequested();

        const int samplesPerFrame = GameConstants.OfflineCapture.SamplesPerFrame;
        const int channels = GameConstants.OfflineCapture.Channels;

        // ponytail: the single mix buffer costs ~92 MB for a 4-minute capture and
        // ~230 MB for 10 minutes (plus retained sources); chunk the mix only if
        // unusually long songs or measured memory use require it.
        float[] buffer;
        try
        {
            var sampleCountPerChannel = checked(frameCount * samplesPerFrame);
            buffer = new float[checked(sampleCountPerChannel * channels)];
        }
        catch (Exception ex) when (ex is OverflowException or OutOfMemoryException)
        {
            throw new InvalidOperationException(
                $"The offline audio mix buffer for {frameCount} frames could not be allocated: "
                + ex.Message,
                ex);
        }

        var voices = new Dictionary<int, VoiceState>();
        var eventIndex = 0;
        for (long frame = 0; frame < frameCount; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (eventIndex < events.Count && events[eventIndex].Frame <= frame)
            {
                ApplyEvent(events[eventIndex], voices);
                eventIndex++;
            }

            var frameOffset = frame * samplesPerFrame * channels;
            foreach (var voice in voices.Values)
            {
                if (!voice.Playing)
                {
                    continue;
                }

                MixVoiceFrame(voice, frame, frameOffset, samplesPerFrame, buffer);
            }
        }

        for (var i = 0; i < buffer.Length; i++)
        {
            if ((i & 0xFFFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            buffer[i] = Math.Clamp(buffer[i], -1.0f, 1.0f);
        }

        return buffer;
    }

    /// <summary>
    /// Converts the mixed float samples to s16le and writes them to the target in
    /// small chunks, so no second full-size buffer is ever allocated.
    /// </summary>
    public static void WriteS16le(Stream destination, float[] interleavedStereo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(interleavedStereo);

        const int samplesPerChunk = 4096;
        var bytes = new byte[samplesPerChunk * 2];
        var position = 0;
        while (position < interleavedStereo.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var count = Math.Min(samplesPerChunk, interleavedStereo.Length - position);
            for (var i = 0; i < count; i++)
            {
                var clamped = Math.Clamp(interleavedStereo[position + i], -1.0f, 1.0f);
                var value = (short)Math.Round(clamped * short.MaxValue);
                bytes[i * 2] = (byte)(value & 0xFF);
                bytes[i * 2 + 1] = (byte)((value >> 8) & 0xFF);
            }

            destination.Write(bytes, 0, count * 2);
            position += count;
        }
    }

    private static void MixVoiceFrame(
        VoiceState voice,
        long frame,
        long frameOffset,
        int samplesPerFrame,
        float[] buffer)
    {
        var localSample = voice.SampleOffset + (frame - voice.SegmentStartFrame) * samplesPerFrame;
        var sourceFrames = voice.Source.SampleFrames;
        var leftGain = voice.Volume * (voice.Pan > 0.0f ? 1.0f - voice.Pan : 1.0f);
        var rightGain = voice.Volume * (voice.Pan < 0.0f ? 1.0f + voice.Pan : 1.0f);
        var samples = voice.Source.Samples;

        for (var i = 0; i < samplesPerFrame; i++)
        {
            var position = localSample + i;
            if (voice.Loop)
            {
                position %= sourceFrames;
            }
            else if (position >= sourceFrames)
            {
                return;
            }

            var index = (int)position * 2;
            buffer[frameOffset + i * 2] += samples[index] * leftGain;
            buffer[frameOffset + i * 2 + 1] += samples[index + 1] * rightGain;
        }
    }

    private static void ApplyEvent(
        OfflineVoiceEvent voiceEvent,
        Dictionary<int, VoiceState> voices)
    {
        switch (voiceEvent.Kind)
        {
            case OfflineVoiceEventKind.Start:
                voices[voiceEvent.VoiceId] = new VoiceState
                {
                    Source = voiceEvent.Source
                        ?? throw new InvalidOperationException("A voice start event has no source."),
                    Volume = voiceEvent.Volume,
                    Pan = voiceEvent.Pan,
                    Loop = voiceEvent.Loop,
                    Playing = true,
                    // A frame-zero seeded start carries the playback position an
                    // already-playing voice had when capture began.
                    SampleOffset = voiceEvent.SampleOffset,
                    SegmentStartFrame = voiceEvent.Frame
                };
                break;

            case OfflineVoiceEventKind.Resume:
                if (voices.TryGetValue(voiceEvent.VoiceId, out var resumed))
                {
                    resumed.SampleOffset = voiceEvent.SampleOffset;
                    resumed.SegmentStartFrame = voiceEvent.Frame;
                    resumed.Playing = true;
                }

                break;

            case OfflineVoiceEventKind.Pause:
                if (voices.TryGetValue(voiceEvent.VoiceId, out var paused))
                {
                    paused.Playing = false;
                }

                break;

            case OfflineVoiceEventKind.Stop:
            case OfflineVoiceEventKind.Dispose:
                voices.Remove(voiceEvent.VoiceId);
                break;

            case OfflineVoiceEventKind.Volume:
                if (voices.TryGetValue(voiceEvent.VoiceId, out var volume))
                {
                    volume.Volume = voiceEvent.Volume;
                }

                break;

            case OfflineVoiceEventKind.Pan:
                if (voices.TryGetValue(voiceEvent.VoiceId, out var pan))
                {
                    pan.Pan = voiceEvent.Pan;
                }

                break;

            case OfflineVoiceEventKind.Loop:
                if (voices.TryGetValue(voiceEvent.VoiceId, out var loop))
                {
                    loop.Loop = voiceEvent.Loop;
                }

                break;
        }
    }

    private sealed class VoiceState
    {
        public OfflineAudioSource Source = null!;
        public float Volume;
        public float Pan;
        public bool Loop;
        public bool Playing;
        public long SampleOffset;
        public long SegmentStartFrame;
    }
}
