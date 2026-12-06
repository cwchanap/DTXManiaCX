using Xunit;

namespace DTXMania.Test.Helpers;

internal static class SpriteFontXnb
{
    /// <summary>Baked metrics of the font asset's SpriteFont payload (no GPU upload).</summary>
    internal readonly record struct Metrics(
        int LineSpacing,
        float Spacing,
        IReadOnlyDictionary<char, float> Advances);

    internal static int ReadLineSpacing(string path) => ReadMetrics(path).LineSpacing;

    /// <summary>
    /// Advance width of <paramref name="text"/> from the asset's baked kerning table:
    /// every glyph's left bearing + width + right bearing, plus inter-character spacing.
    /// This is a bound for SpriteFont.MeasureString, not a request for a GPU atlas.
    /// </summary>
    internal static float ReadTextWidth(string path, string text)
    {
        var metrics = ReadMetrics(path);
        var width = 0f;
        foreach (var c in text)
        {
            Assert.True(metrics.Advances.TryGetValue(c, out var advance),
                $"'{c}' is not in the baked character map of {path}");
            width += advance + metrics.Spacing;
        }

        return width;
    }

    internal static Metrics ReadMetrics(string path)
    {
        // Read the built asset's SpriteFontReader payload without uploading its atlas to a GPU.
        // shortcut: supports the project's uncompressed XNB v5 fonts; use a full XNB reader if compression changes.
        using var reader = new BinaryReader(File.OpenRead(path));
        Assert.Equal("XNB", new string(reader.ReadChars(3)));
        reader.ReadByte(); // platform
        Assert.Equal(5, reader.ReadByte());
        Assert.Equal(0, reader.ReadByte() & 0xC0); // neither LZX nor LZ4
        Assert.Equal(reader.BaseStream.Length, reader.ReadInt32());
        var typeReaders = new string[reader.Read7BitEncodedInt()];
        for (var i = 0; i < typeReaders.Length; i++)
        {
            typeReaders[i] = reader.ReadString();
            Assert.Equal(0, reader.ReadInt32()); // reader version
        }
        Assert.Equal(0, reader.Read7BitEncodedInt()); // shared resources
        Assert.Contains(".SpriteFontReader,", typeReaders[reader.Read7BitEncodedInt() - 1]);
        Assert.Contains(".Texture2DReader", typeReaders[reader.Read7BitEncodedInt() - 1]);
        reader.ReadInt32(); // surface format
        reader.ReadInt32(); // atlas width
        reader.ReadInt32(); // atlas height
        var mipCount = reader.ReadInt32();
        for (var i = 0; i < mipCount; i++)
        {
            var byteCount = reader.ReadInt32();
            reader.BaseStream.Seek(byteCount, SeekOrigin.Current);
        }
        // Glyph rectangles and cropping rectangles precede the character map.
        for (var list = 0; list < 2; list++)
        {
            Assert.Contains(".Rectangle,", typeReaders[reader.Read7BitEncodedInt() - 1]);
            var count = reader.ReadInt32();
            reader.BaseStream.Seek(count * 4L * sizeof(int), SeekOrigin.Current);
        }
        Assert.Contains("System.Char,", typeReaders[reader.Read7BitEncodedInt() - 1]);
        var characterCount = reader.ReadInt32();
        var characters = new char[characterCount];
        for (var i = 0; i < characterCount; i++)
            characters[i] = reader.ReadChar(); // XNB chars use variable-width UTF-8, not UInt16.
        var lineSpacing = reader.ReadInt32();
        Assert.True(lineSpacing > 0, $"Invalid SpriteFont line spacing in {path}");
        var spacing = reader.ReadSingle();

        // Kerning entries are index-aligned with the character map; each Vector3 is
        // (left side bearing, glyph width, right side bearing).
        Assert.Contains(".Vector3,", typeReaders[reader.Read7BitEncodedInt() - 1]);
        var advanceCount = reader.ReadInt32();
        Assert.Equal(characterCount, advanceCount);
        var advances = new Dictionary<char, float>(advanceCount);
        for (var i = 0; i < advanceCount; i++)
        {
            var leftSideBearing = reader.ReadSingle();
            var glyphWidth = reader.ReadSingle();
            var rightSideBearing = reader.ReadSingle();
            advances[characters[i]] = leftSideBearing + glyphWidth + rightSideBearing;
        }

        return new Metrics(lineSpacing, spacing, advances);
    }
}
