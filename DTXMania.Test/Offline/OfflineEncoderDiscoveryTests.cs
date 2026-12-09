using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Offline;

namespace DTXMania.Test.Offline;

[Trait("Category", "Unit")]
public sealed class OfflineEncoderDiscoveryTests
{
    private const string CapableEncoders =
        "Encoders:\n V....D libx264              libx264 H.264 / AVC\n A....D aac                  AAC (Advanced Audio Coding)\n";

    private const string IncompleteEncoders =
        "Encoders:\n V....D libx264              libx264 H.264 / AVC\n A....D aac_at               aac (AudioToolbox)\n";

    private const string CapableMuxers =
        "Muxers:\n  E  mp4             MP4 (MPEG-4 Part 14)\n";

    private const string IncompleteMuxers =
        "Muxers:\n  E  matroska        Matroska\n";

    [Fact]
    public void Resolve_WhenFirstCandidateIsCapable_ShouldSelectIt()
    {
        var candidates = new[]
        {
            ("/bundled/ffmpeg", "/bundled/ffprobe"),
            ("/path/ffmpeg", "/path/ffprobe")
        };

        var selection = OfflineEncoderDiscovery.Resolve(
            candidates,
            (executable, arguments) => CapabilityResponse(executable, arguments, capable: true));

        Assert.Equal("/bundled/ffmpeg", selection.FfmpegPath);
        Assert.Equal("/bundled/ffprobe", selection.FfprobePath);
    }

    [Fact]
    public void Resolve_WhenFirstCandidateLacksCapability_ShouldFallBackToPathPair()
    {
        var candidates = new[]
        {
            ("/bundled/ffmpeg", "/bundled/ffprobe"),
            ("/path/ffmpeg", "/path/ffprobe")
        };

        var selection = OfflineEncoderDiscovery.Resolve(
            candidates,
            (executable, arguments) => CapabilityResponse(
                executable,
                arguments,
                capable: executable.StartsWith("/path", StringComparison.Ordinal)));

        Assert.Equal("/path/ffmpeg", selection.FfmpegPath);
        Assert.Equal("/path/ffprobe", selection.FfprobePath);
    }

    [Fact]
    public void Resolve_WhenNoPairIsCapable_ShouldThrowWithPathsAndInstallGuidance()
    {
        var candidates = new[]
        {
            ("/bundled/ffmpeg", "/bundled/ffprobe"),
            ("/path/ffmpeg", "/path/ffprobe")
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            OfflineEncoderDiscovery.Resolve(
                candidates,
                (executable, arguments) => CapabilityResponse(executable, arguments, capable: false)));

        Assert.Contains("/bundled/ffmpeg", exception.Message, StringComparison.Ordinal);
        Assert.Contains("/path/ffmpeg", exception.Message, StringComparison.Ordinal);
        Assert.Contains("libx264", exception.Message, StringComparison.Ordinal);
        Assert.Contains("mp4", exception.Message, StringComparison.Ordinal);
        Assert.Contains("PATH", exception.Message, StringComparison.Ordinal);
        Assert.Contains("ffprobe", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_WhenNoCandidatesExist_ShouldThrowMissingPairMessage()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OfflineEncoderDiscovery.Resolve(
                Array.Empty<(string, string)>(),
                (_, _) => new OfflineEncoderDiscovery.CommandResult(0, string.Empty, string.Empty)));

        Assert.Contains("No ffmpeg/ffprobe pair", exception.Message, StringComparison.Ordinal);
        Assert.Contains("PATH", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidatePair_WhenFfprobeExitsNonZero_ShouldReportProbeFailure()
    {
        var reason = OfflineEncoderDiscovery.ValidatePair(
            ("/ffmpeg", "/ffprobe"),
            (executable, _) => executable == "/ffprobe"
                ? new OfflineEncoderDiscovery.CommandResult(2, string.Empty, "boom")
                : new OfflineEncoderDiscovery.CommandResult(0, CapableEncoders, string.Empty));

        Assert.NotNull(reason);
        Assert.Contains("ffprobe exited with code 2", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidatePair_WhenAacEncoderIsMissing_ShouldRejectAacAtSubstitute()
    {
        var reason = OfflineEncoderDiscovery.ValidatePair(
            ("/ffmpeg", "/ffprobe"),
            (executable, arguments) => arguments.Contains("-version")
                ? new OfflineEncoderDiscovery.CommandResult(0, "ffprobe version 6", string.Empty)
                : arguments.Contains("-encoders")
                    ? new OfflineEncoderDiscovery.CommandResult(0, IncompleteEncoders, string.Empty)
                    : new OfflineEncoderDiscovery.CommandResult(0, CapableMuxers, string.Empty));

        Assert.NotNull(reason);
        Assert.Contains("aac", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidatePair_WhenMp4MuxerIsMissing_ShouldRejectPair()
    {
        var reason = OfflineEncoderDiscovery.ValidatePair(
            ("/ffmpeg", "/ffprobe"),
            (_, arguments) => arguments.Contains("-version")
                ? new OfflineEncoderDiscovery.CommandResult(0, "ffprobe version 6", string.Empty)
                : arguments.Contains("-encoders")
                    ? new OfflineEncoderDiscovery.CommandResult(0, CapableEncoders, string.Empty)
                    : new OfflineEncoderDiscovery.CommandResult(0, IncompleteMuxers, string.Empty));

        Assert.NotNull(reason);
        Assert.Contains("mp4", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidatePair_WhenPairIsCapable_ShouldReturnNull()
    {
        var reason = OfflineEncoderDiscovery.ValidatePair(
            ("/ffmpeg", "/ffprobe"),
            (executable, arguments) => CapabilityResponse(executable, arguments, capable: true));

        Assert.Null(reason);
    }

    [Theory]
    [InlineData("V....D libx264   libx264 H.264", "libx264", true)]
    [InlineData(" A....D aac_at    aac (AudioToolbox)", "aac", false)]
    [InlineData(" A....D aac       AAC", "aac", true)]
    [InlineData("  E  mp4           MP4", "mp4", true)]
    [InlineData("  E  mp4_x         MP4", "mp4", false)]
    public void ContainsToken_ShouldMatchWholeTokensOnly(string output, string token, bool expected)
    {
        Assert.Equal(expected, OfflineEncoderDiscovery.ContainsToken(output, token));
    }

    [Fact]
    public void AddArguments_ShouldBuildRawRgbaLibx264Yuv420pInvocation()
    {
        var startInfo = new ProcessStartInfo();
        FfmpegVideoFrameEncoder.AddArguments(startInfo, "/output/capture.mp4");
        var arguments = startInfo.ArgumentList.ToArray();

        Assert.Contains("-f", arguments);
        Assert.Contains("rawvideo", arguments);
        Assert.Contains("rgba", arguments);
        Assert.Contains("1280x720", arguments);
        Assert.Contains("libx264", arguments);
        Assert.Contains("yuv420p", arguments);
        Assert.Contains("mp4", arguments);
        Assert.Equal("/output/capture.mp4", arguments[^1]);
        Assert.Equal("60", arguments[Array.IndexOf(arguments, "-framerate") + 1]);
        Assert.Equal("pipe:0", arguments[Array.IndexOf(arguments, "-i") + 1]);
    }

    [Fact]
    public void Start_WhenFfmpegExecutableIsMissing_ShouldThrowActionableError()
    {
        var output = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-missing-" + Guid.NewGuid().ToString("N") + ".mp4");
        var missingExecutable = Path.Combine(Path.GetTempPath(), "definitely-missing-ffmpeg-binary");

        var exception = Assert.Throws<InvalidOperationException>(() =>
            FfmpegVideoFrameEncoder.Start(missingExecutable, output));

        Assert.Contains("FFmpeg encoder", exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    private static OfflineEncoderDiscovery.CommandResult CapabilityResponse(
        string executable,
        IReadOnlyList<string> arguments,
        bool capable)
    {
        if (executable.Contains("ffprobe", StringComparison.Ordinal))
        {
            return new OfflineEncoderDiscovery.CommandResult(0, "ffprobe version 6.1", string.Empty);
        }

        if (arguments.Contains("-encoders"))
        {
            return new OfflineEncoderDiscovery.CommandResult(
                0,
                capable ? CapableEncoders : IncompleteEncoders,
                string.Empty);
        }

        if (arguments.Contains("-muxers"))
        {
            return new OfflineEncoderDiscovery.CommandResult(
                0,
                capable ? CapableMuxers : IncompleteMuxers,
                string.Empty);
        }

        return new OfflineEncoderDiscovery.CommandResult(0, string.Empty, string.Empty);
    }
}
