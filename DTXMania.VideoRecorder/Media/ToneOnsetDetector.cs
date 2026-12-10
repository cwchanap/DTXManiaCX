namespace DTXMania.VideoRecorder.Media;

/// <summary>
/// Narrowband tone-onset detection for the offline render audio acceptance
/// (HPA-1019). Uses a Hann-windowed Goertzel band energy with a documented
/// decibel threshold instead of a raw amplitude threshold, so AAC compression and
/// unrelated skin SFX elsewhere in the spectrum do not register as a marker.
/// </summary>
/// <remarks>
/// Detection contract: a marker is detected when the target band exceeds
/// <see cref="DefaultThresholdDb"/> and is at least
/// <see cref="DefaultGuardMarginDb"/> louder than both guard bands
/// (±<see cref="GuardOffsetHz"/>) for two consecutive analysis windows. The
/// analysis window (25 ms at 48 kHz) is 40 Hz wide, so the three fixture markers
/// (440, 660 and 1320 Hz) are each isolated from the others and from the bundled
/// CX Neon transition/result SFX.
/// </remarks>
public static class ToneOnsetDetector
{
    /// <summary>Analysis window in samples (25 ms at 48 kHz).</summary>
    public const int DefaultWindowSamples = 1200;

    /// <summary>
    /// Hop between analysis windows. The onset resolution must stay below one
    /// video frame (800 samples) so the measured BGM-to-chip distance can be
    /// compared with the authored chart offset within one frame.
    /// </summary>
    public const int DefaultHopSamples = 200;

    /// <summary>Full-scale band-energy floor for a marker tone (dB).</summary>
    public const double DefaultThresholdDb = -32.0;

    /// <summary>Minimum lead over the guard bands (dB).</summary>
    public const double DefaultGuardMarginDb = 10.0;

    /// <summary>
    /// Guard band offset from the target frequency (Hz). Must stay below the
    /// distance between fixture markers (220 Hz) and above the Hann mainlobe
    /// half-width (80 Hz at a 25 ms window) so an unrelated marker cannot leak
    /// into the guard.
    /// </summary>
    public const double GuardOffsetHz = 120.0;

    /// <summary>
    /// Finds the first sample offset of a detected tone onset, or -1 when the
    /// tone is not present. Samples are interleaved stereo float PCM.
    /// </summary>
    public static long FindOnset(
        ReadOnlySpan<float> interleavedStereo,
        int sampleRate,
        double frequencyHz,
        double thresholdDb = DefaultThresholdDb,
        int windowSamples = DefaultWindowSamples,
        int hopSamples = DefaultHopSamples)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (frequencyHz <= 0 || frequencyHz >= sampleRate / 2.0)
        {
            throw new ArgumentOutOfRangeException(nameof(frequencyHz));
        }

        // Both guards must stay inside the usable band and distinct from the
        // target: a negative guard has the same magnitude as its positive
        // mirror in real PCM, so it could never pass the margin check.
        if (frequencyHz - GuardOffsetHz <= 0 || frequencyHz + GuardOffsetHz >= sampleRate / 2.0)
        {
            throw new ArgumentOutOfRangeException(nameof(frequencyHz));
        }

        // A Hann window needs at least three samples: one divides by zero and
        // two has only zero weights, so neither can measure a tone.
        if (windowSamples < 3)
        {
            throw new ArgumentOutOfRangeException(nameof(windowSamples));
        }

        if (hopSamples <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hopSamples));
        }

        var sampleCount = interleavedStereo.Length / 2;
        var consecutive = 0;
        long runStart = 0;
        // Wide counter: start + hop can overflow int for a huge hop, which
        // would wrap negative and pass the fit check with a bogus window.
        for (long start = 0; start + windowSamples <= sampleCount; start += hopSamples)
        {
            var isMarker =
                BandEnergyDb(interleavedStereo, (int)start, windowSamples, sampleRate, frequencyHz) >= thresholdDb
                && BandEnergyDb(interleavedStereo, (int)start, windowSamples, sampleRate, frequencyHz - GuardOffsetHz)
                    + DefaultGuardMarginDb
                    <= BandEnergyDb(interleavedStereo, (int)start, windowSamples, sampleRate, frequencyHz)
                && BandEnergyDb(interleavedStereo, (int)start, windowSamples, sampleRate, frequencyHz + GuardOffsetHz)
                    + DefaultGuardMarginDb
                    <= BandEnergyDb(interleavedStereo, (int)start, windowSamples, sampleRate, frequencyHz);

            if (!isMarker)
            {
                consecutive = 0;
                continue;
            }

            if (consecutive == 0)
            {
                runStart = start;
            }

            consecutive++;
            if (consecutive >= 2)
            {
                // The window centre approximates the audible onset: a marker
                // starting at the window boundary (fixture markers start on video
                // frame boundaries) lands exactly on the centre of the first
                // window whose Hann-weighted energy clears the threshold.
                return runStart + windowSamples / 2;
            }
        }

        return -1;
    }

    /// <summary>
    /// Hann-windowed Goertzel amplitude of the left channel in dB (0 dB = full
    /// scale sine). The right channel carries the same markers in the fixture;
    /// one channel is enough and keeps the detector cheap.
    /// </summary>
    public static double BandEnergyDb(
        ReadOnlySpan<float> interleavedStereo,
        int startSample,
        int windowSamples,
        int sampleRate,
        double frequencyHz)
    {
        if (windowSamples < 3)
        {
            throw new ArgumentOutOfRangeException(nameof(windowSamples));
        }

        var omega = 2.0 * Math.PI * frequencyHz / sampleRate;
        var coefficient = 2.0 * Math.Cos(omega);
        double previous = 0.0;
        double previousPrevious = 0.0;

        for (var i = 0; i < windowSamples; i++)
        {
            var hann = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (windowSamples - 1));
            var sample = interleavedStereo[(startSample + i) * 2] * hann;
            var current = sample + coefficient * previous - previousPrevious;
            previousPrevious = previous;
            previous = current;
        }

        var real = previous - previousPrevious * Math.Cos(omega);
        var imaginary = previousPrevious * Math.Sin(omega);
        var magnitude = Math.Sqrt(real * real + imaginary * imaginary);

        // Hann coherent gain is 0.5; a full-scale sine has |DFT| = N / 4 after
        // the window, so amplitude = 4 * |DFT| / N.
        var amplitude = 4.0 * magnitude / windowSamples;
        return 20.0 * Math.Log10(Math.Max(amplitude, 1e-9));
    }
}
