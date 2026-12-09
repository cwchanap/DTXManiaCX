using DTXMania.VideoRecorder.Media;

namespace DTXMania.VideoRecorder.Tests.Media;

public sealed class ToneOnsetDetectorTests
{
    private const int SampleRate = 48_000;

    [Fact]
    public void FindOnset_ShouldLocateATonePlacedAtAKnownOffset()
    {
        var pcm = new float[SampleRate * 2 * 2];
        var onset = SampleRate; // one second of silence first
        AddTone(pcm, onset, SampleRate / 2, 440.0, amplitude: 0.2);

        var detected = ToneOnsetDetector.FindOnset(pcm, SampleRate, 440.0);

        Assert.InRange(
            detected,
            onset - ToneOnsetDetector.DefaultHopSamples,
            onset + ToneOnsetDetector.DefaultHopSamples);
    }

    [Fact]
    public void FindOnset_ShouldNotDetectAStrongOffFrequencyTone()
    {
        var pcm = new float[SampleRate * 2];
        AddTone(pcm, 0, SampleRate, 440.0, amplitude: 0.5);
        AddTone(pcm, 0, SampleRate, 1320.0, amplitude: 0.5);

        Assert.Equal(-1, ToneOnsetDetector.FindOnset(pcm, SampleRate, 660.0));
    }

    [Fact]
    public void FindOnset_AgainstMixedUnrelatedSignal_ShouldIdentifyOnlyTheAddedMarker()
    {
        var pcm = new float[SampleRate * 2];
        // Deterministic noise floor plus two unrelated skin-SFX-like tones.
        var random = new Random(1019);
        for (var i = 0; i < pcm.Length; i++)
        {
            pcm[i] = (float)(random.NextDouble() * 0.02 - 0.01);
        }

        AddTone(pcm, 0, SampleRate, 440.0, amplitude: 0.3);
        AddTone(pcm, 0, SampleRate, 1320.0, amplitude: 0.3);
        Assert.Equal(-1, ToneOnsetDetector.FindOnset(pcm, SampleRate, 660.0));

        var markerOnset = SampleRate / 2;
        AddTone(pcm, markerOnset, SampleRate / 4, 660.0, amplitude: 0.2);
        var detected = ToneOnsetDetector.FindOnset(pcm, SampleRate, 660.0);

        Assert.InRange(
            detected,
            markerOnset - ToneOnsetDetector.DefaultHopSamples,
            markerOnset + ToneOnsetDetector.DefaultHopSamples);
    }

    [Fact]
    public void FindOnset_WithSilence_ShouldReportNoTone()
    {
        var pcm = new float[SampleRate * 2];

        Assert.Equal(-1, ToneOnsetDetector.FindOnset(pcm, SampleRate, 440.0));
    }

    [Fact]
    public void BandEnergyDb_ShouldFollowTheToneAmplitude()
    {
        var quiet = new float[SampleRate * 2];
        AddTone(quiet, 0, SampleRate, 660.0, amplitude: 0.1);
        var loud = new float[SampleRate * 2];
        AddTone(loud, 0, SampleRate, 660.0, amplitude: 0.4);

        var quietDb = ToneOnsetDetector.BandEnergyDb(
            quiet, 0, ToneOnsetDetector.DefaultWindowSamples, SampleRate, 660.0);
        var loudDb = ToneOnsetDetector.BandEnergyDb(
            loud, 0, ToneOnsetDetector.DefaultWindowSamples, SampleRate, 660.0);

        Assert.Equal(20.0 * Math.Log10(0.1), quietDb, 0);
        Assert.Equal(20.0 * Math.Log10(0.4), loudDb, 0);
        Assert.True(loudDb > quietDb);
    }

    [Fact]
    public void FindOnset_RejectsInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ToneOnsetDetector.FindOnset(new float[2], SampleRate, frequencyHz: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ToneOnsetDetector.FindOnset(new float[2], SampleRate, frequencyHz: SampleRate));
    }

    private static void AddTone(
        float[] interleavedStereo,
        int startSample,
        int sampleCount,
        double frequencyHz,
        double amplitude)
    {
        for (var i = 0; i < sampleCount; i++)
        {
            var sample = (float)(Math.Sin(2.0 * Math.PI * frequencyHz * i / SampleRate) * amplitude);
            var index = (startSample + i) * 2;
            if (index + 1 >= interleavedStereo.Length)
            {
                return;
            }

            interleavedStereo[index] += sample;
            interleavedStereo[index + 1] += sample;
        }
    }
}
