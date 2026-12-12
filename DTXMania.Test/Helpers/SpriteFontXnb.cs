using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace DTXMania.Test.Helpers;

internal static class SpriteFontXnb
{
    /// <summary>Baked metrics of the font asset's SpriteFont payload (no GPU upload).</summary>
    internal readonly record struct Metrics(
        int LineSpacing,
        float Spacing,
        IReadOnlyDictionary<char, float> Advances);

    // The full SpriteFontReader payload, retained so tests can rebuild a real
    // SpriteFont (glyph bounds/cropping drive vertical ink metrics) as well as
    // the advance table ReadMetrics projects.
    private readonly record struct Payload(
        int LineSpacing,
        float Spacing,
        List<Rectangle> GlyphBounds,
        List<Rectangle> Cropping,
        List<char> Characters,
        List<Vector3> Kerning,
        char? DefaultCharacter);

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

    /// <summary>
    /// Rebuilds the asset's SpriteFont from its XNB payload with a null texture —
    /// MeasureString, GetGlyphs and the glyph metrics all work headless; only
    /// actual GPU upload/draw would need the atlas.
    /// </summary>
    internal static SpriteFont ReadSpriteFont(string path)
    {
        var payload = ReadPayload(path);
        return new SpriteFont(null!, payload.GlyphBounds, payload.Cropping,
            payload.Characters, payload.LineSpacing, payload.Spacing,
            payload.Kerning, payload.DefaultCharacter);
    }

    internal static Metrics ReadMetrics(string path)
    {
        var payload = ReadPayload(path);
        var advances = new Dictionary<char, float>(payload.Characters.Count);
        for (var i = 0; i < payload.Characters.Count; i++)
        {
            var k = payload.Kerning[i];
            advances[payload.Characters[i]] = k.X + k.Y + k.Z;
        }

        return new Metrics(payload.LineSpacing, payload.Spacing, advances);
    }

    private static Payload ReadPayload(string path)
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
        // Glyph bounds (atlas source rects) and cropping rects (line-space ink
        // placement) precede the character map, index-aligned with it.
        var rectangleLists = new List<Rectangle>[2];
        for (var list = 0; list < 2; list++)
        {
            Assert.Contains(".Rectangle,", typeReaders[reader.Read7BitEncodedInt() - 1]);
            var count = reader.ReadInt32();
            var rectangles = new List<Rectangle>(count);
            for (var i = 0; i < count; i++)
                rectangles.Add(new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
            rectangleLists[list] = rectangles;
        }
        Assert.Contains("System.Char,", typeReaders[reader.Read7BitEncodedInt() - 1]);
        var characterCount = reader.ReadInt32();
        var characters = new List<char>(characterCount);
        for (var i = 0; i < characterCount; i++)
            characters.Add(reader.ReadChar()); // XNB chars use variable-width UTF-8, not UInt16.
        var lineSpacing = reader.ReadInt32();
        Assert.True(lineSpacing > 0, $"Invalid SpriteFont line spacing in {path}");
        var spacing = reader.ReadSingle();

        // Kerning entries are index-aligned with the character map; each Vector3 is
        // (left side bearing, glyph width, right side bearing).
        Assert.Contains(".Vector3,", typeReaders[reader.Read7BitEncodedInt() - 1]);
        var advanceCount = reader.ReadInt32();
        Assert.Equal(characterCount, advanceCount);
        var kerning = new List<Vector3>(advanceCount);
        for (var i = 0; i < advanceCount; i++)
        {
            var leftSideBearing = reader.ReadSingle();
            var glyphWidth = reader.ReadSingle();
            var rightSideBearing = reader.ReadSingle();
            kerning.Add(new Vector3(leftSideBearing, glyphWidth, rightSideBearing));
        }
        var defaultCharacter = reader.ReadBoolean() ? reader.ReadChar() : (char?)null;

        return new Payload(lineSpacing, spacing, rectangleLists[0], rectangleLists[1],
            characters, kerning, defaultCharacter);
    }
}
