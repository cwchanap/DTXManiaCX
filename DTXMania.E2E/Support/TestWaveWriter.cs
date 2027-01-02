using System.Text;

namespace DTXMania.E2E.Support;

/// <summary>Builds small mono 16-bit sine WAVs, so fixtures need no audio assets.</summary>
internal static class TestWaveWriter
{
    /// <summary>A tone of <paramref name="toneSeconds"/>, then silence to the end of the file.</summary>
    internal static byte[] CreateTone(
        double frequencyHz,
        double durationSeconds,
        double toneSeconds,
        double amplitude = 0.2,
        int sampleRate = 48_000)
    {
        const short channelCount = 1;
        const short bitsPerSample = 16;
        var sampleCount = (int)(sampleRate * durationSeconds);
        var toneSamples = (int)(sampleRate * toneSeconds);
        var bytesPerSample = bitsPerSample / 8;
        var dataLength = sampleCount * channelCount * bytesPerSample;

        using var stream = new MemoryStream(44 + dataLength);
        using var writer = new BinaryWriter(stream, Encoding.ASCII);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channelCount);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channelCount * bytesPerSample);
        writer.Write((short)(channelCount * bytesPerSample));
        writer.Write(bitsPerSample);
        writer.Write("data"u8);
        writer.Write(dataLength);

        for (var sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
        {
            var sample = sampleIndex < toneSamples
                ? (short)Math.Round(
                    Math.Sin(2.0 * Math.PI * frequencyHz * sampleIndex / sampleRate)
                    * short.MaxValue * amplitude)
                : (short)0;
            writer.Write(sample);
        }

        writer.Flush();
        return stream.ToArray();
    }
}
