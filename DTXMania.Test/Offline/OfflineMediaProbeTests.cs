using System;
using DTXMania.Game.Lib.Offline;
using Xunit;

namespace DTXMania.Test.Offline;

/// <summary>
/// The muxed capture is only published after the probe proves H.264/yuv420p
/// 1280x720 plus 48 kHz stereo AAC and a duration matching the sealed frames.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OfflineMediaProbeTests
{
    private static string ReplaceFirst(string source, string oldValue, string newValue)
    {
        var index = source.IndexOf(oldValue, StringComparison.Ordinal);
        Assert.True(index >= 0, $"Fixture does not contain '{oldValue}'.");
        return string.Concat(
            source.AsSpan(0, index),
            newValue,
            source.AsSpan(index + oldValue.Length));
    }

    private const string ValidProbeJson = """
        {
          "streams": [
            {
              "codec_type": "video",
              "codec_name": "h264",
              "width": 1280,
              "height": 720,
              "pix_fmt": "yuv420p",
              "nb_read_frames": "120",
              "duration": "2.000000"
            },
            {
              "codec_type": "audio",
              "codec_name": "aac",
              "sample_rate": "48000",
              "channels": 2,
              "duration": "2.010000"
            }
          ],
          "format": { "duration": "2.000000" }
        }
        """;

    [Fact]
    public void Validate_WhenStreamsAndDurationMatch_ShouldPass()
    {
        OfflineMediaProbe.Validate(ValidProbeJson, frameCount: 120);
    }

    [Fact]
    public void Validate_WhenAudioMissing_ShouldRejectTheCapture()
    {
        var json = ValidProbeJson.Replace("\"codec_type\": \"audio\"", "\"codec_type\": \"subtitle\"");

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(json, frameCount: 120));
        Assert.Contains("no audio stream", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_WhenAudioIsNotAac48kStereo_ShouldRejectTheCapture()
    {
        var mono = ValidProbeJson.Replace("\"channels\": 2", "\"channels\": 1");
        Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(mono, frameCount: 120));

        var wrongRate = ValidProbeJson.Replace("\"48000\"", "\"44100\"");
        Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(wrongRate, frameCount: 120));
    }

    [Fact]
    public void Validate_WhenVideoIsNotYuv420pH264_ShouldRejectTheCapture()
    {
        var wrongCodec = ValidProbeJson.Replace("\"h264\"", "\"h265\"");
        Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(wrongCodec, frameCount: 120));

        var wrongPixelFormat = ValidProbeJson.Replace("\"yuv420p\"", "\"yuv444p\"");
        Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(wrongPixelFormat, frameCount: 120));
    }

    [Fact]
    public void Validate_WhenDurationDoesNotMatchFrames_ShouldRejectTheCapture()
    {
        // Only the container (format) duration changes; both stream durations
        // stay at 2.0 s, so this fails if the container check is removed.
        var json = ValidProbeJson.Replace(
            "\"format\": { \"duration\": \"2.000000\" }",
            "\"format\": { \"duration\": \"4.000000\" }");

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(json, frameCount: 120));
        Assert.Contains("container duration", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_WhenVideoFramesWereDropped_ShouldRejectTheCapture()
    {
        var json = ValidProbeJson.Replace("\"nb_read_frames\": \"120\"", "\"nb_read_frames\": \"119\"");

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(json, frameCount: 120));
        Assert.Contains("decoded video frames", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_WhenVideoDurationIsShortDespiteFullLengthAudio_ShouldRejectTheCapture()
    {
        // Container duration stays 2.0 s because of the audio; the video stream
        // itself is short and must not publish. The video stream duration is
        // the first "2.000000" occurrence; the format duration must stay 2.0.
        var json = ReplaceFirst(
            ValidProbeJson,
            "\"duration\": \"2.000000\"",
            "\"duration\": \"1.900000\"");

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(json, frameCount: 120));
        Assert.Contains("video duration", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_WhenAudioDurationIsTruncatedBeyondPadding_ShouldRejectTheCapture()
    {
        // 60 ms short: above the ~43 ms AAC priming/padding maximum and the
        // 50 ms tolerance, so it cannot be explained by codec padding.
        var json = ValidProbeJson.Replace("\"2.010000\"", "\"1.940000\"");

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(json, frameCount: 120));
        Assert.Contains("audio duration", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_WhenAudioDurationIsWithinAacPadding_ShouldAcceptTheCapture()
    {
        // 30 ms long: inside the two-frame priming/padding allowance.
        var json = ValidProbeJson.Replace("\"2.010000\"", "\"2.030000\"");

        OfflineMediaProbe.Validate(json, frameCount: 120);
    }

    [Fact]
    public void Validate_WhenDecodedFrameCountIsMissing_ShouldRejectTheCapture()
    {
        var json = ValidProbeJson.Replace("\"nb_read_frames\": \"120\",", string.Empty);

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineMediaProbe.Validate(json, frameCount: 120));
        Assert.Contains("decoded video frames", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ComputeVerifyTimeout_ShouldScaleWithRecordingLength()
    {
        // Short capture keeps the 60 s floor.
        Assert.Equal(TimeSpan.FromSeconds(60), OfflineMediaProbe.ComputeVerifyTimeout(120));
        // One minute of video: startup plus three real-time passes.
        Assert.Equal(TimeSpan.FromSeconds(210), OfflineMediaProbe.ComputeVerifyTimeout(3600));
        // Ten minutes of video: three passes exceed the 15-minute clamp.
        Assert.Equal(TimeSpan.FromSeconds(900), OfflineMediaProbe.ComputeVerifyTimeout(36000));
        Assert.True(
            OfflineMediaProbe.ComputeVerifyTimeout(18000)
            > OfflineMediaProbe.ComputeVerifyTimeout(3600));
    }

    [Fact]
    public void BuildArguments_ShouldProbeStreamsFormatAndDecodedFrameCount()
    {
        var arguments = OfflineMediaProbe.BuildArguments("/out/capture.mp4");

        Assert.Contains("-count_frames", arguments);
        Assert.Contains("-show_entries", arguments);
        Assert.Contains("/out/capture.mp4", arguments);
        Assert.Contains(
            "stream=codec_type,codec_name,width,height,pix_fmt,sample_rate,channels,nb_read_frames,duration:format=duration",
            arguments);
    }
}
