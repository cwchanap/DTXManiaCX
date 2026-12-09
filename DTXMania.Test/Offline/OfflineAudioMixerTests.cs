using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using DTXMania.Game.Lib.Offline;
using Xunit;

namespace DTXMania.Test.Offline;

/// <summary>
/// Exact-grid mixer behavior (HPA-1019): 800 samples/channel/frame, ordered
/// same-frame application, one-shot/loop end, gain/pan, clipping and silence.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OfflineAudioMixerTests
{
    private const int SamplesPerFrame = 800;

    [Fact]
    public void Mix_WithNoEvents_ShouldProduceExactSilentSampleCount()
    {
        var mix = OfflineAudioMixer.Mix(Array.Empty<OfflineVoiceEvent>(), 3);

        Assert.Equal(3 * SamplesPerFrame * 2, mix.Length);
        Assert.All(mix, sample => Assert.Equal(0.0f, sample));
    }

    [Fact]
    public void Mix_WithWideFrameCount_ShouldUseCheckedExactCount()
    {
        var mix = OfflineAudioMixer.Mix(Array.Empty<OfflineVoiceEvent>(), 150);

        Assert.Equal(150 * SamplesPerFrame * 2, mix.Length);
    }

    [Fact]
    public void Mix_CaptureFrameIndex_ShouldMapToTheExactSampleGrid()
    {
        // The capture frame index is the common clock for video and audio: frame
        // k starts at sample k * 800 per channel, with no rounding drift.
        var source = ConstantSource(0.5f, SampleFrames(10));
        var mix = OfflineAudioMixer.Mix(
            new[] { Start(1, frame: 7, source) },
            8);

        var expectedStart = 7 * SamplesPerFrame * 2;
        Assert.Equal(0.0f, mix[expectedStart - 1]);
        Assert.Equal(0.5f, mix[expectedStart], 4);
    }

    [Fact]
    public void Mix_StartAtFrame_ShouldBeginExactlyOnThatFrame()
    {
        var source = ConstantSource(0.5f, SampleFrames(2));
        var events = new[] { Start(1, frame: 1, source) };

        var mix = OfflineAudioMixer.Mix(events, 3);

        AssertFrameIsSilent(mix, 0);
        AssertFrameIs(mix, 1, 0.5f);
        AssertFrameIs(mix, 2, 0.5f);
    }

    [Fact]
    public void Mix_OneShotEnd_ShouldUseDecodedDuration()
    {
        // One-frame source: only frame 0 is audible even though the capture continues.
        var source = ConstantSource(0.5f, SampleFrames(1));
        var events = new[] { Start(1, frame: 0, source) };

        var mix = OfflineAudioMixer.Mix(events, 2);

        AssertFrameIs(mix, 0, 0.5f);
        AssertFrameIsSilent(mix, 1);
    }

    [Fact]
    public void Mix_LoopedVoice_ShouldWrapBySourceLength()
    {
        var source = ConstantSource(0.25f, SampleFrames(1));
        var events = new[] { Start(1, frame: 0, source, loop: true) };

        var mix = OfflineAudioMixer.Mix(events, 3);

        AssertFrameIs(mix, 0, 0.25f);
        AssertFrameIs(mix, 1, 0.25f);
        AssertFrameIs(mix, 2, 0.25f);
    }

    [Fact]
    public void Mix_StopBeforeSumming_ShouldSilenceTheStopFrame()
    {
        var source = ConstantSource(0.5f, SampleFrames(10));
        var events = new[]
        {
            Start(1, frame: 0, source),
            new OfflineVoiceEvent(2, 1, OfflineVoiceEventKind.Stop)
        };

        var mix = OfflineAudioMixer.Mix(events, 3);

        AssertFrameIs(mix, 0, 0.5f);
        AssertFrameIs(mix, 1, 0.5f);
        AssertFrameIsSilent(mix, 2);
    }

    [Fact]
    public void Mix_SameFrameStartThenMute_ShouldEmitSilence()
    {
        // SongTimer starts the scheduled BGM and the stage mutes it in the same
        // frame: the final same-frame gain must apply before samples are summed.
        var source = ConstantSource(0.5f, SampleFrames(10));
        var events = new[]
        {
            Start(1, frame: 0, source),
            new OfflineVoiceEvent(0, 1, OfflineVoiceEventKind.Volume, Volume: 0.0f)
        };

        var mix = OfflineAudioMixer.Mix(events, 1);

        AssertFrameIsSilent(mix, 0);
    }

    [Fact]
    public void Mix_VolumeChange_ShouldApplyFromItsFrameOnward()
    {
        var source = ConstantSource(0.5f, SampleFrames(10));
        var events = new[]
        {
            Start(1, frame: 0, source),
            new OfflineVoiceEvent(1, 1, OfflineVoiceEventKind.Volume, Volume: 0.2f)
        };

        var mix = OfflineAudioMixer.Mix(events, 2);

        AssertFrameIs(mix, 0, 0.5f);
        // Source amplitude 0.5 scaled by the new volume 0.2.
        AssertFrameIs(mix, 1, 0.1f);
    }

    [Fact]
    public void Mix_PanZero_ShouldPreserveBothStereoChannels()
    {
        var source = StereoSource(left: 0.4f, right: 0.2f, SampleFrames(1));
        var events = new[] { Start(1, frame: 0, source) };

        var mix = OfflineAudioMixer.Mix(events, 1);

        Assert.Equal(0.4f, mix[0], 4);
        Assert.Equal(0.2f, mix[1], 4);
    }

    [Fact]
    public void Mix_PanNegative_ShouldAttenuateTheOppositeChannelLinearly()
    {
        var source = StereoSource(left: 0.4f, right: 0.4f, SampleFrames(1));

        var halfLeft = OfflineAudioMixer.Mix(
            new[] { Start(1, frame: 0, source, pan: -0.5f) },
            1);
        Assert.Equal(0.4f, halfLeft[0], 4);
        Assert.Equal(0.2f, halfLeft[1], 4);

        var fullLeft = OfflineAudioMixer.Mix(
            new[] { Start(1, frame: 0, source, pan: -1.0f) },
            1);
        Assert.Equal(0.4f, fullLeft[0], 4);
        Assert.Equal(0.0f, fullLeft[1], 4);
    }

    [Fact]
    public void Mix_PanPositive_ShouldMuteTheLeftChannelAtFullRight()
    {
        var source = StereoSource(left: 0.4f, right: 0.4f, SampleFrames(1));

        var mix = OfflineAudioMixer.Mix(
            new[] { Start(1, frame: 0, source, pan: 0.75f) },
            1);

        Assert.Equal(0.1f, mix[0], 4);
        Assert.Equal(0.4f, mix[1], 4);
    }

    [Fact]
    public void Mix_SumAboveFullScale_ShouldClipOnceAfterSumming()
    {
        var first = ConstantSource(0.8f, SampleFrames(1));
        var second = ConstantSource(0.8f, SampleFrames(1));
        var events = new[]
        {
            Start(1, frame: 0, first),
            Start(2, frame: 0, second)
        };

        var mix = OfflineAudioMixer.Mix(events, 1);

        AssertFrameIs(mix, 0, 1.0f);
    }

    [Fact]
    public void Mix_OverlappingVoices_ShouldSumInEventOrder()
    {
        var first = StereoSource(left: 0.4f, right: 0.1f, SampleFrames(1));
        var second = StereoSource(left: 0.1f, right: 0.2f, SampleFrames(1));
        var events = new[]
        {
            Start(1, frame: 0, first),
            Start(2, frame: 0, second)
        };

        var mix = OfflineAudioMixer.Mix(events, 1);

        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.3f, mix[1], 4);
    }

    [Fact]
    public void Mix_PauseAndResumeWithOffset_ShouldSkipThePausedFrames()
    {
        var source = ConstantSource(0.5f, SampleFrames(4));
        var events = new[]
        {
            Start(1, frame: 0, source),
            new OfflineVoiceEvent(1, 1, OfflineVoiceEventKind.Pause),
            new OfflineVoiceEvent(3, 1, OfflineVoiceEventKind.Resume, SampleOffset: SamplesPerFrame)
        };

        var mix = OfflineAudioMixer.Mix(events, 5);

        AssertFrameIs(mix, 0, 0.5f);
        AssertFrameIsSilent(mix, 1);
        AssertFrameIsSilent(mix, 2);
        // Resumed one frame into the (four-frame) source: audible frames 1..3.
        AssertFrameIs(mix, 3, 0.5f);
        AssertFrameIs(mix, 4, 0.5f);
    }

    [Fact]
    public void WriteS16le_ShouldWriteExactStereoFrameAlignedBytes()
    {
        var mix = OfflineAudioMixer.Mix(Array.Empty<OfflineVoiceEvent>(), 2);
        mix[0] = 1.0f;
        mix[1] = -1.0f;
        using var stream = new MemoryStream();

        OfflineAudioMixer.WriteS16le(stream, mix, CancellationToken.None);

        Assert.Equal(2 * SamplesPerFrame * 2 * 2, stream.Length);
        var bytes = stream.ToArray();
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(bytes, 0));
        Assert.Equal((short)-short.MaxValue, BitConverter.ToInt16(bytes, 2));
        Assert.Equal(0, BitConverter.ToInt16(bytes, 4));
    }

    private static void AssertFrameIs(float[] mix, long frame, float expected)
    {
        for (var i = 0; i < SamplesPerFrame; i++)
        {
            Assert.Equal(expected, mix[(frame * SamplesPerFrame + i) * 2], 4);
            Assert.Equal(expected, mix[(frame * SamplesPerFrame + i) * 2 + 1], 4);
        }
    }

    private static void AssertFrameIsSilent(float[] mix, long frame) => AssertFrameIs(mix, frame, 0.0f);

    private static int SampleFrames(int frames) => frames * SamplesPerFrame;

    private static OfflineVoiceEvent Start(
        int voiceId,
        long frame,
        OfflineAudioSource source,
        float volume = 1.0f,
        float pan = 0.0f,
        bool loop = false) =>
        new(frame, voiceId, OfflineVoiceEventKind.Start, source, volume, pan, loop);

    private static OfflineAudioSource ConstantSource(float value, int sampleFrames)
    {
        var pcm = new byte[sampleFrames * 4];
        var sample = (short)Math.Round(value * short.MaxValue);
        for (var i = 0; i < sampleFrames * 2; i++)
        {
            BitConverter.GetBytes(sample).CopyTo(pcm, i * 2);
        }

        return OfflineAudioSource.FromS16leStereo48k(pcm);
    }

    private static OfflineAudioSource StereoSource(float left, float right, int sampleFrames)
    {
        var pcm = new byte[sampleFrames * 4];
        var leftBytes = BitConverter.GetBytes((short)Math.Round(left * short.MaxValue));
        var rightBytes = BitConverter.GetBytes((short)Math.Round(right * short.MaxValue));
        for (var i = 0; i < sampleFrames; i++)
        {
            leftBytes.CopyTo(pcm, i * 4);
            rightBytes.CopyTo(pcm, i * 4 + 2);
        }

        return OfflineAudioSource.FromS16leStereo48k(pcm);
    }
}
