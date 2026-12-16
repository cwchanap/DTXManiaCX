using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework.Audio;
using Xunit;

namespace DTXMania.Test.Offline;

/// <summary>
/// Simulated offline voice transport (HPA-1019): decisions are recorded on the
/// capture-relative fixed frame index, state follows simulated time, and the mix
/// reflects the actual ordered decisions.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OfflineSoundTransportTests
{
    private const int SamplesPerFrame = 800;

    [Fact]
    public void RepeatedFireAndForgetVoices_ShouldReleaseFinishedOnes()
    {
        var clock = new FixedFrameClock();
        Action? pruneTick = null;
        var transport = CreateTransport(clock, out _, scheduler => pruneTick = scheduler);

        // Menu/navigation play calls discard the returned instance and never
        // dispose it; finished voices must not accumulate with their PCM.
        for (var i = 0; i < 40; i++)
        {
            var voice = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
            voice.Play();
            Advance(clock, 2);
        }

        // The periodic pass releases the remaining finished voices without another
        // creation or capture start. It is driven explicitly so the test makes no
        // wall-clock timer-interval assumption.
        Assert.NotNull(pruneTick);
        pruneTick();
        Assert.Equal(0, transport.RegisteredVoiceCount);
    }

    [Fact]
    public void FinalFinishedVoice_ShouldBeReleasedWithoutAnotherCreationOrCaptureStart()
    {
        var clock = new FixedFrameClock();
        Action? pruneTick = null;
        var transport = CreateTransport(clock, out _, scheduler => pruneTick = scheduler);
        var voice = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
        voice.Play();
        Advance(clock, 2);
        Assert.Equal(1, transport.RegisteredVoiceCount);

        Assert.NotNull(pruneTick);
        pruneTick();
        Assert.Equal(0, transport.RegisteredVoiceCount);
    }

    [Fact]
    public void OwnedVoiceStoppedThenPruned_WhenReplayed_ShouldBeSeededAtCaptureStart()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        var owned = transport.CreateVoice(ConstantSource(0.5f, 100 * SamplesPerFrame));
        owned.Play();
        Advance(clock, 2);
        owned.Stop();

        // A later creation prunes the stopped owned voice.
        var other = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
        other.Play();
        Advance(clock, 2);

        // The owner replays the retained voice before capture starts.
        owned.Play();
        Advance(clock, 1);

        transport.BeginCapture(clock.CompletedFrameCount);
        var seeded = Assert.Single(transport.SnapshotEvents());
        Assert.Equal(OfflineVoiceEventKind.Start, seeded.Kind);
        Assert.Equal(owned.VoiceId, seeded.VoiceId);

        var mix = transport.RenderMix(1);
        Assert.Equal(0.5f, mix[0], 4);
    }

    [Fact]
    public void PruningFinishedVoices_ShouldKeepAnActiveVoiceForCaptureStartSeeding()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        var active = transport.CreateVoice(ConstantSource(0.5f, 100 * SamplesPerFrame));
        active.Play();
        Advance(clock, 1);

        for (var i = 0; i < 20; i++)
        {
            var shortVoice = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
            shortVoice.Play();
            Advance(clock, 2);
        }

        Assert.InRange(transport.RegisteredVoiceCount, 1, 2);

        transport.BeginCapture(clock.CompletedFrameCount);
        var seeded = Assert.Single(transport.SnapshotEvents());
        Assert.Equal(OfflineVoiceEventKind.Start, seeded.Kind);
        Assert.Equal(active.VoiceId, seeded.VoiceId);

        var mix = transport.RenderMix(2);
        Assert.Equal(0.5f, mix[0], 4);
    }

    [Fact]
    public void ResumeTransition_WhenThePrunePassRunsInTheWindow_ShouldStayRegisteredAndBeSeeded()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        using var transitionEntered = new ManualResetEventSlim(false);
        using var releaseTransition = new ManualResetEventSlim(false);
        transport.ResumeTransitionGate = () =>
        {
            // Same thread as the resuming voice, inside its transition window:
            // run a real prune pass while the new segment start is not set yet.
            transport.PruneFinishedVoicesNow();
            transitionEntered.Set();
            Assert.True(
                releaseTransition.Wait(TimeSpan.FromSeconds(5)),
                "The test never released the resume transition window.");
        };

        var voice = transport.CreateVoice(ConstantSource(0.5f, 4 * SamplesPerFrame));
        voice.Play();
        Advance(clock, 2);
        voice.Pause();
        Advance(clock, 2); // the stale segment start now looks past the one-shot end

        Exception? resumeError = null;
        var resumeThread = new Thread(() =>
        {
            try
            {
                voice.Resume();
            }
            catch (Exception ex)
            {
                resumeError = ex;
            }
        })
        {
            IsBackground = true
        };
        resumeThread.Start();

        Assert.True(transitionEntered.Wait(TimeSpan.FromSeconds(5)));
        // Mutation-sensitive: the Playing transition must be serialized on the
        // same lock the prune pass uses, otherwise the pruner could acquire it
        // mid-transition.
        Assert.True(
            transport.IsVoiceStateLockHeldByAnotherThreadForTest(),
            "Resume published Playing without holding the voice-state lock.");
        releaseTransition.Set();

        Assert.True(resumeThread.Join(TimeSpan.FromSeconds(5)), "Resume never completed.");
        Assert.Null(resumeError);
        Assert.Equal(1, transport.RegisteredVoiceCount);

        transport.BeginCapture(clock.CompletedFrameCount);
        var seeded = Assert.Single(transport.SnapshotEvents());
        Assert.Equal(OfflineVoiceEventKind.Start, seeded.Kind);
        Assert.Equal(voice.VoiceId, seeded.VoiceId);
        Assert.Equal(2 * SamplesPerFrame, seeded.SampleOffset);

        // The resumed voice continues from its paused position and is audible.
        var mix = transport.RenderMix(3);
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.5f, mix[SamplesPerFrame * 2], 4);
        Assert.Equal(0.0f, mix[2 * SamplesPerFrame * 2], 4);
    }

    [Fact]
    public void RecordDecision_BeforeCaptureStart_ShouldNotBeRecorded()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        Advance(clock, 5);

        var voice = transport.CreateVoice(ConstantSource(0.5f, 2));
        voice.Play();

        Assert.All(transport.RenderMix(1), sample => Assert.Equal(0.0f, sample));
    }

    [Fact]
    public void BeginCapture_WithAnAlreadyPlayingLoopedVoice_ShouldSeedItAtFrameZero()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        var voice = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
        voice.IsLooped = true;
        voice.Play();
        Advance(clock, 10);

        transport.BeginCapture(clock.CompletedFrameCount);

        var mix = transport.RenderMix(2);
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.5f, mix[SamplesPerFrame * 2], 4);
        var seeded = Assert.Single(transport.SnapshotEvents());
        Assert.Equal(0, seeded.Frame);
        Assert.Equal(10 * SamplesPerFrame, seeded.SampleOffset);
    }

    [Fact]
    public void BeginCapture_WithAnAlreadyPlayingOneShot_ShouldContinueFromItsCurrentPosition()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 4 * SamplesPerFrame));
        voice.Play();
        Advance(clock, 2);

        transport.BeginCapture(clock.CompletedFrameCount);

        var mix = transport.RenderMix(4);
        // Two capture frames of the four-frame source remain when capture starts.
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.5f, mix[SamplesPerFrame * 2], 4);
        Assert.Equal(0.0f, mix[2 * SamplesPerFrame * 2], 4);
        Assert.Equal(0.0f, mix[3 * SamplesPerFrame * 2], 4);
    }

    [Fact]
    public void BeginCapture_WithoutPlayingSeeding_ShouldOpenSilentButKeepPausedVoices()
    {
        var clock = new FixedFrameClock();
        var transport = new OfflineSoundTransport(clock, _ => { }) { SeedPlayingVoicesAtCaptureStart = false };
        var playing = transport.CreateVoice(ConstantSource(0.5f, 8 * SamplesPerFrame));
        playing.Play();
        var paused = transport.CreateVoice(ConstantSource(0.25f, 8 * SamplesPerFrame));
        paused.Play();
        Advance(clock, 2);
        paused.Pause();

        transport.BeginCapture(clock.CompletedFrameCount);

        var events = transport.SnapshotEvents();
        Assert.DoesNotContain(events, e => e.VoiceId == playing.VoiceId);
        Assert.Contains(events, e => e.VoiceId == paused.VoiceId && e.Kind == OfflineVoiceEventKind.Pause);
        Assert.All(transport.RenderMix(2), sample => Assert.Equal(0.0f, sample));
    }

    [Fact]
    public void BeginCapture_WithAVoiceStoppedBeforeCapture_ShouldNotSeedIt()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        var voice = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
        voice.Play();
        Advance(clock, 1);
        voice.Stop();

        transport.BeginCapture(clock.CompletedFrameCount);

        Assert.Empty(transport.SnapshotEvents());
        var mix = transport.RenderMix(1);
        Assert.All(mix, sample => Assert.Equal(0.0f, sample));
    }

    [Fact]
    public void BeginCapture_WithAPausedVoice_ShouldSeedItPausedAndResumeFromItsPosition()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 8 * SamplesPerFrame));
        voice.Play();
        Advance(clock, 2);
        voice.Pause();

        transport.BeginCapture(clock.CompletedFrameCount);
        var pausedMix = transport.RenderMix(1);
        Assert.All(pausedMix, sample => Assert.Equal(0.0f, sample));

        Advance(clock, 1);
        voice.Resume();
        var resume = Assert.Single(
            transport.SnapshotEvents(),
            e => e.Kind == OfflineVoiceEventKind.Resume);
        Assert.Equal(2 * SamplesPerFrame, resume.SampleOffset);
        var mix = transport.RenderMix(2);
        Assert.Equal(0.0f, mix[0], 4);
        // Resume continues at the two-frame paused position.
        Assert.Equal(0.5f, mix[SamplesPerFrame * 2], 4);
    }

    [Fact]
    public void RecordDecision_DuringCapture_ShouldUseCaptureRelativeFrame()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        Advance(clock, 321);
        transport.BeginCapture(clock.CompletedFrameCount);

        var voice = transport.CreateVoice(ConstantSource(0.5f, 2));
        voice.Play();
        Advance(clock, 2);
        voice.Stop();

        var events = transport.SnapshotEvents();
        Assert.Contains(events, e => e.Kind == OfflineVoiceEventKind.Start && e.Frame == 0);
        Assert.Contains(events, e => e.Kind == OfflineVoiceEventKind.Stop && e.Frame == 2);

        var mix = transport.RenderMix(3);
        // Start on capture frame 0, stop on capture frame 2.
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.5f, mix[1], 4);
        Assert.Equal(0.0f, mix[2 * SamplesPerFrame * 2], 4);
    }

    [Fact]
    public void RecordDecision_AfterCaptureSealed_ShouldNotBeRecorded()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(clock.CompletedFrameCount);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 2));
        voice.Play();
        var eventsBeforeSeal = transport.SnapshotEvents();
        transport.EndCapture(1);

        // A later gameplay update must not append to the sealed log.
        Advance(clock, 1);
        voice.Volume = 0.0f;
        voice.Stop();
        Assert.Equal(eventsBeforeSeal, transport.SnapshotEvents());

        var mix = transport.RenderMix(2);
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.0f, mix[SamplesPerFrame * 2], 4);
    }

    [Fact]
    public void OneShotVoice_ShouldReportStoppedAfterItsDuration()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 1));

        voice.Play();
        Assert.Equal(SoundState.Playing, voice.State);

        Advance(clock, 1);
        Assert.Equal(SoundState.Stopped, voice.State);
    }

    [Fact]
    public void LoopedVoice_ShouldStayPlaying()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 1));
        voice.IsLooped = true;

        voice.Play();
        Advance(clock, 10);

        Assert.Equal(SoundState.Playing, voice.State);
    }

    [Fact]
    public void SameFrameStartThenMute_ShouldRenderSilence()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 10));

        voice.Play();
        voice.Volume = 0.0f;

        var mix = transport.RenderMix(1);
        Assert.All(mix, sample => Assert.Equal(0.0f, sample, 4));
    }

    [Fact]
    public void PauseAndResume_ShouldRecordThePausedSampleOffset()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 4 * SamplesPerFrame));

        voice.Play();
        Advance(clock, 1);
        voice.Pause();
        Advance(clock, 2);
        voice.Resume();

        var recorded = transport.SnapshotEvents();
        Assert.Equal(3, recorded.Count);
        var resume = Assert.Single(recorded, e => e.Kind == OfflineVoiceEventKind.Resume);
        Assert.Equal(SamplesPerFrame, resume.SampleOffset);
        var mix = transport.RenderMix(4);
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.0f, mix[SamplesPerFrame * 2], 4);
        Assert.Equal(0.0f, mix[2 * SamplesPerFrame * 2], 4);
        // Resume continues at the paused one-frame position.
        Assert.Equal(0.5f, mix[3 * SamplesPerFrame * 2], 4);
    }

    [Fact]
    public void Pause_AfterOneShotEndsNaturally_ShouldNotPauseOrRecord()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var voice = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
        voice.Play();
        Advance(clock, 2);
        Assert.Equal(SoundState.Stopped, voice.State);

        voice.Pause();

        // Pausing a finished voice must not resurrect it as Paused (which
        // would block pruning and seed it at a later capture start).
        Assert.Equal(SoundState.Stopped, voice.State);
        Assert.DoesNotContain(
            transport.SnapshotEvents(),
            e => e.Kind == OfflineVoiceEventKind.Pause);
    }

    [Fact]
    public void SettingLoopAfterOneShotEndsNaturally_ShouldNotResurrectTheVoice()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var voice = transport.CreateVoice(ConstantSource(0.5f, SamplesPerFrame));
        voice.Play();
        Advance(clock, 2);

        voice.IsLooped = true;

        Assert.Equal(SoundState.Stopped, voice.State);
        Assert.DoesNotContain(
            transport.SnapshotEvents(),
            e => e.Kind == OfflineVoiceEventKind.Loop);
        var mix = transport.RenderMix(3);
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.0f, mix[SamplesPerFrame * 2], 4);
        Assert.Equal(0.0f, mix[2 * SamplesPerFrame * 2], 4);

        voice.Play();
        Assert.Equal(SoundState.Playing, voice.State);
        Assert.Equal(
            2,
            transport.SnapshotEvents().Count(e => e.Kind == OfflineVoiceEventKind.Start));
    }

    [Fact]
    public void DisposeWhilePlaying_ShouldRemoveTheVoiceFromTheMix()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var voice = transport.CreateVoice(ConstantSource(0.5f, 10));
        voice.Play();
        Advance(clock, 1);
        voice.Dispose();
        Advance(clock, 1);

        var mix = transport.RenderMix(2);
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.0f, mix[SamplesPerFrame * 2], 4);
        Assert.True(voice.IsDisposed);
    }

    [Fact]
    public void RenderMix_WithNoVoices_ShouldProduceExactSilence()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);

        var mix = transport.RenderMix(150);

        Assert.Equal(150 * SamplesPerFrame * 2, mix.Length);
        Assert.All(mix, sample => Assert.Equal(0.0f, sample));
    }

    [Fact]
    public void WritePcm_ShouldEmitExactlyFrameCountSamples()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        using var stream = new MemoryStream();

        transport.WritePcm(stream, 2, CancellationToken.None);

        Assert.Equal(2 * SamplesPerFrame * 2 * 2, stream.Length);
    }

    [Fact]
    public void OfflineManagedSound_ShouldExposeSimulatedVoiceAndDuration()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var factory = new OfflineGameSoundFactory(ffmpegPath: "unused", transport);
        var pcm = ConstantPcm(0.5f, sampleFrames: 4800);

        using var sound = factory.Create(
            new DecodedSound(pcm, 48000, AudioChannels.Stereo, isWaveFile: false),
            "chart.wav");

        Assert.Null(sound.SoundEffect);
        Assert.Equal(TimeSpan.FromSeconds(0.1), sound.Duration);
        using var instance = sound.CreateInstance();
        var voice = Assert.IsType<OfflineSoundVoice>(instance);
        voice.Play();

        var mix = transport.RenderMix(1);
        Assert.Equal(0.5f, mix[0], 4);
    }

    [Fact]
    public void DisposingManagedSound_ShouldNotSilenceAnAlreadyPlayingVoice()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(0);
        var factory = new OfflineGameSoundFactory(ffmpegPath: "unused", transport);
        var sound = factory.Create(
            new DecodedSound(ConstantPcm(0.5f, 4800), 48000, AudioChannels.Stereo),
            "chart.wav");

        using var voice = sound.CreateInstance();
        voice!.Play();
        // The source reference is retained by the capture: dropping the managed
        // sound reference while the voice still plays must not cut the audio.
        sound.Dispose();
        Advance(clock, 1);

        var mix = transport.RenderMix(2);
        Assert.Equal(0.5f, mix[0], 4);
        Assert.Equal(0.5f, mix[SamplesPerFrame * 2], 4);
    }

    [Fact]
    public void AbandonCapture_ShouldDropTheRecordedLogStopRecordingAndReleasePcm()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out _);
        transport.BeginCapture(clock.CompletedFrameCount);
        var weakSource = RecordDecisionAndDropSource(transport);
        AssertHasRecordedEvents(transport);

        transport.AbandonCapture();

        Assert.Empty(transport.SnapshotEvents());

        // Decisions after the failure are outside any capture and never append.
        transport.RecordDecision(
            2,
            OfflineVoiceEventKind.Start,
            OfflineAudioSource.Silence(),
            1f,
            0f,
            loop: false,
            sampleOffset: 0);
        Assert.Empty(transport.SnapshotEvents());

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(
            weakSource.IsAlive,
            "The abandoned capture log still retains its normalized PCM sources.");
    }

    /// <summary>
    /// Records one decision with a source that has no other owner, so returning
    /// only a weak reference proves the log was its sole retainer. Kept out of
    /// line so no debug-build temp from the snapshot array roots the source.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RecordDecisionAndDropSource(OfflineSoundTransport transport)
    {
        var source = ConstantSource(0.5f, SamplesPerFrame);
        transport.RecordDecision(
            1,
            OfflineVoiceEventKind.Start,
            source,
            1f,
            0f,
            loop: false,
            sampleOffset: 0);
        return new WeakReference(source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AssertHasRecordedEvents(OfflineSoundTransport transport) =>
        Assert.NotEmpty(transport.SnapshotEvents());

    [Fact]
    public void ReportLoadFailure_ShouldForwardOneStickyMessage()
    {
        var clock = new FixedFrameClock();
        var transport = CreateTransport(clock, out var failures);

        transport.ReportLoadFailure("chart.wav", new InvalidDataException("corrupt"));

        Assert.Single(failures);
        Assert.Contains("chart.wav", failures[0], StringComparison.Ordinal);
        Assert.Contains("corrupt", failures[0], StringComparison.Ordinal);
    }

    private static OfflineSoundTransport CreateTransport(
        FixedFrameClock clock,
        out List<string> failures,
        Action<Action>? pruneScheduler = null)
    {
        var captured = new List<string>();
        failures = captured;
        // Tests drive (or skip) the periodic pass explicitly; they never depend
        // on a wall-clock timer interval.
        return new OfflineSoundTransport(
            clock,
            captured.Add,
            logger: null,
            TimeSpan.FromHours(1),
            pruneScheduler ?? (_ => { }));
    }

    private static void Advance(FixedFrameClock clock, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            Assert.True(clock.BeginUpdate());
            Assert.True(clock.CompleteDraw());
        }
    }

    private static OfflineAudioSource ConstantSource(float value, int sampleFrames) =>
        OfflineAudioSource.FromS16leStereo48k(ConstantPcm(value, sampleFrames));

    private static byte[] ConstantPcm(float value, int sampleFrames)
    {
        var pcm = new byte[sampleFrames * 4];
        var sample = (short)Math.Round(value * short.MaxValue);
        for (var i = 0; i < sampleFrames * 2; i++)
        {
            BitConverter.GetBytes(sample).CopyTo(pcm, i * 2);
        }

        return pcm;
    }
}
