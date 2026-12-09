using System;
using System.Collections.Generic;
using System.Threading;
using DTXMania.Game.Lib.Offline;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.SongSelection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework.Audio;
using Moq;
using Xunit;

namespace DTXMania.Test.Offline;

/// <summary>
/// The prepared preview's State/PlayedMs contract works in render mode without a
/// native instance: the simulated voice reports Playing on the fixed clock and
/// stops when the owner stops it (HPA-1019).
/// </summary>
[Trait("Category", "Unit")]
public sealed class OfflinePreviewPlaybackTests
{
    [Fact]
    public void PreparedPreview_WithSimulatedVoice_ShouldReportPlayingAndElapsed()
    {
        var clock = new FixedFrameClock();
        var transport = new OfflineSoundTransport(clock, _ => { });
        transport.BeginCapture(0);
        var factory = new OfflineGameSoundFactory("ffmpeg-unused", transport);
        var sound = factory.Create(
            new DecodedSound(ConstantPcm(4800), 48000, AudioChannels.Stereo),
            "preview.wav");
        sound.AddReference();

        ISound? loaded = sound;
        var resources = new Mock<IResourceManager>();
        resources
            .Setup(x => x.TryLoadSound("preview.wav", out loaded))
            .Returns(true);
        var controller = new SongSelectionPreviewController(
            () => resources.Object,
            loader: null,
            NullLogger.Instance,
            previewSound => previewSound?.CreateInstance());

        Assert.True(controller.LoadStopped("preview.wav"));
        Assert.Equal(SongSelectionPreviewState.Prepared, controller.PreparedState);
        Assert.Equal(0.0, controller.PlayedMs);

        var (success, error) = controller.StartPrepared();
        Assert.True(success, error);
        Assert.Equal(SongSelectionPreviewState.Playing, controller.PreparedState);

        controller.Update(0.5);
        Assert.Equal(500.0, controller.PlayedMs, 3);

        // Simulated playback has no wall-clock state: one second of capture time
        // leaves the looped preview playing.
        for (var i = 0; i < 60; i++)
        {
            Assert.True(clock.BeginUpdate());
            Assert.True(clock.CompleteDraw());
        }

        controller.Update(1.0 / 60.0);
        Assert.Equal(SongSelectionPreviewState.Playing, controller.PreparedState);

        controller.Stop();
        Assert.Equal(SongSelectionPreviewState.None, controller.PreparedState);
        Assert.Equal(0.0, controller.PlayedMs);
        Assert.True(sound.IsDisposed);

        // The preview start and stop decisions are on the capture frame log.
        var events = transport.SnapshotEvents();
        Assert.Contains(events, e =>
            e.Kind == OfflineVoiceEventKind.Start && e.Source is not null);
        Assert.Contains(events, e => e.Kind == OfflineVoiceEventKind.Stop);
    }

    [Fact]
    public async System.Threading.Tasks.Task SoundlessChart_WhenRender_ShouldPrepareAnEmptySet()
    {
        var set = await DTXMania.Game.Lib.Stage.Performance.PreparedGameplayAudioSet.PrepareAsync(
            mainBackgroundPath: null,
            scheduledBgmSourcePaths: Array.Empty<string>(),
            chipSourcePathsByWavId: new Dictionary<string, string>(),
            modifiers: new DTXMania.Game.Lib.Stage.Performance.PlaybackModifiers(100, 0),
            processor: null,
            cache: null,
            progress: null,
            cancellationToken: CancellationToken.None,
            defaultSoundLoader: _ => throw new InvalidOperationException("must not load"),
            preparedSoundFactory: (_, _) => throw new InvalidOperationException("must not create"),
            failOnLoadError: true);

        Assert.Null(set.MainBackground);
        Assert.Empty(set.ChipSoundsByWavId);
        set.Dispose();
    }

    private static byte[] ConstantPcm(int sampleFrames)
    {
        var pcm = new byte[sampleFrames * 4];
        var sample = (short)(0.2 * short.MaxValue);
        for (var i = 0; i < sampleFrames * 2; i++)
        {
            BitConverter.GetBytes(sample).CopyTo(pcm, i * 2);
        }

        return pcm;
    }
}
