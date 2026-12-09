using System;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Immutable normalized offline audio source (HPA-1019): interleaved stereo
/// float PCM at 48 kHz. The array reference is the source identity the capture
/// records; keeping it alive until finalization is what keeps a released
/// <see cref="Resources.ISound"/> audible for the rest of the capture.
/// </summary>
internal sealed class OfflineAudioSource
{
    private readonly float[] _interleavedStereo;

    private OfflineAudioSource(float[] interleavedStereo)
    {
        _interleavedStereo = interleavedStereo;
        SampleFrames = interleavedStereo.Length / 2;
    }

    /// <summary>Number of stereo sample frames.</summary>
    public int SampleFrames { get; }

    /// <summary>Interleaved stereo samples (left, right, ...).</summary>
    public ReadOnlySpan<float> Samples => _interleavedStereo;

    public TimeSpan Duration => TimeSpan.FromSeconds(
        SampleFrames / (double)Config.GameConstants.OfflineCapture.SampleRate);

    /// <summary>
    /// Wraps normalized s16le stereo 48 kHz bytes produced by the offline
    /// normalizer. The bytes are validated once here so the mixer never has to.
    /// </summary>
    public static OfflineAudioSource FromS16leStereo48k(byte[] pcm)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        const int bytesPerSampleFrame = 2 * 2;
        if (pcm.Length == 0 || pcm.Length % bytesPerSampleFrame != 0)
        {
            throw new InvalidOperationException(
                $"Normalized offline audio must be non-empty frame-aligned s16le stereo "
                + $"(got {pcm.Length} bytes).");
        }

        var floats = new float[pcm.Length / 2];
        for (var i = 0; i < floats.Length; i++)
        {
            floats[i] = BitConverter.ToInt16(pcm, i * 2) / 32768f;
        }

        return new OfflineAudioSource(floats);
    }

    /// <summary>Silent source used for the absent optional-asset fallback.</summary>
    public static OfflineAudioSource Silence(int sampleFrames = 1)
    {
        if (sampleFrames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleFrames));
        }

        return new OfflineAudioSource(new float[sampleFrames * 2]);
    }
}
