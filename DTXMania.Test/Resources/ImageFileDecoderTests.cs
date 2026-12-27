using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using DTXMania.Game.Lib.Resources;
using Xunit;

namespace DTXMania.Test.Resources;

[Trait("Category", "Unit")]
public class ImageFileDecoderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ImageFileDecoderTests_" + Guid.NewGuid().ToString("N"));

    public ImageFileDecoderTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    [Fact]
    public void TryDecode_WhenPathMissing_ShouldReturnNullAndStayRetryable()
    {
        Assert.Null(ImageFileDecoder.TryDecode(null, out var cacheable));
        Assert.False(cacheable);
        Assert.Null(ImageFileDecoder.TryDecode("", out cacheable));
        Assert.False(cacheable);
        Assert.Null(ImageFileDecoder.TryDecode(Path.Combine(_dir, "absent.png"), out cacheable));
        Assert.False(cacheable);
    }

    [Fact]
    public void TryDecode_WhenFileTooLarge_ShouldReturnNullAndStayRetryable()
    {
        var path = Path.Combine(_dir, "huge.png");
        File.WriteAllBytes(path, new byte[ImageFileDecoder.MaxEncodedBytes + 1]);

        Assert.Null(ImageFileDecoder.TryDecode(path, out var cacheable));
        Assert.False(cacheable);
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpeg")]
    [InlineData("gif")]
    [InlineData("bmp")]
    [InlineData("tga")]
    public void TryDecode_WhenDeclaredDimensionsExceedBudget_ShouldRejectBeforeDecoding(string format)
    {
        // A tiny file can declare 10000×10000 (≈381 MiB decoded); it must be
        // rejected from the header alone, in every format stb_image accepts, and
        // stay retryable.
        var path = Path.Combine(_dir, "jacket.img");
        File.WriteAllBytes(path, BuildImageHeader(format, 10000, 10000));

        Assert.Null(ImageFileDecoder.TryDecode(path, out var cacheable));
        Assert.False(cacheable);
    }

    [Fact]
    public void TryDecode_WhenContentIsNotAnImage_ShouldReturnNullAsCacheableFailure()
    {
        var path = Path.Combine(_dir, "notes.png");
        File.WriteAllText(path, "not an image at all");

        Assert.Null(ImageFileDecoder.TryDecode(path, out var cacheable));
        Assert.True(cacheable);
    }

    [Fact]
    public void TryDecode_WhenFileIsCorrupt_ShouldReturnNullAsCacheableFailure()
    {
        var path = Path.Combine(_dir, "jacket.png");
        File.WriteAllBytes(path, BuildImageHeader("png", 400, 400));

        Assert.Null(ImageFileDecoder.TryDecode(path, out var cacheable));
        Assert.True(cacheable);
    }

    [Fact]
    public void TryDecode_WhenPngIsValid_ShouldReturnPremultipliedRgba()
    {
        var path = Path.Combine(_dir, "jacket.png");
        File.WriteAllBytes(path, BuildPng(2, 1, [200, 100, 50, 255, 200, 100, 50, 128]));

        var image = ImageFileDecoder.TryDecode(path, out _);

        Assert.NotNull(image);
        Assert.Equal(2, image!.Width);
        Assert.Equal(1, image.Height);
        // Opaque pixel unchanged; half-alpha pixel premultiplied like ManagedTexture.
        Assert.Equal(new byte[] { 200, 100, 50, 255 }, image.Pixels[..4]);
        Assert.Equal(new byte[] { (byte)(200 * (128 / 255f)), (byte)(100 * (128 / 255f)), (byte)(50 * (128 / 255f)), 128 },
            image.Pixels[4..8]);
    }

    [Fact]
    public void TryDecode_WithThumbnailSize_ShouldAverageEachBlockPremultiplied()
    {
        // 4x4 image in 2x2 quadrants, shrunk to 2x2: each output pixel is its
        // quadrant's premultiplied average.
        byte[] red = [255, 0, 0, 255], blue = [0, 0, 255, 255], half = [200, 100, 50, 128], clear = [9, 9, 9, 0];
        byte[][] rows =
        [
            [.. red, .. blue, .. half, .. half],
            [.. blue, .. red, .. half, .. half],
            [.. clear, .. clear, .. red, .. red],
            [.. clear, .. clear, .. red, .. red],
        ];
        var path = Path.Combine(_dir, "quadrants.png");
        File.WriteAllBytes(path, BuildPng(4, 4, rows.SelectMany(row => row).ToArray()));

        var image = ImageFileDecoder.TryDecode(path, out _, thumbnailSize: 2);

        Assert.NotNull(image);
        Assert.Equal(2, image!.Width);
        Assert.Equal(2, image.Height);
        Assert.Equal(new byte[] { 127, 0, 127, 255 }, image.Pixels[..4]);
        Assert.Equal(new byte[] { 100, 50, 25, 128 }, image.Pixels[4..8]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, image.Pixels[8..12]);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, image.Pixels[12..16]);
    }

    [Fact]
    public void Halves_ShouldAverageDownToOnePixel()
    {
        static byte[] Pixel(byte value) => [value, value, value, 255];
        var image = new DecodedImage(
            4, 2,
            [
                .. Pixel(0), .. Pixel(40), .. Pixel(100), .. Pixel(100),
                .. Pixel(80), .. Pixel(120), .. Pixel(200), .. Pixel(200)
            ]);

        var levels = image.Halves().ToList();

        Assert.Equal(new[] { (2, 1), (1, 1) }, levels.Select(level => (level.Width, level.Height)));
        Assert.Equal([.. Pixel(60), .. Pixel(150)], levels[0].Pixels);
        Assert.Equal(Pixel(105), levels[1].Pixels);
    }

    [Theory]
    [InlineData(2, 1, 44, 2, 1)]     // already small: kept at its own size
    [InlineData(100, 10, 44, 44, 10)] // only the long side shrinks
    public void TryDecode_WithThumbnailSize_ShouldCapEachSide(
        int width, int height, int size, int expectedWidth, int expectedHeight)
    {
        var path = Path.Combine(_dir, $"{width}x{height}.png");
        var rgba = Enumerable.Repeat(new byte[] { 200, 100, 50, 128 }, width * height).SelectMany(p => p).ToArray();
        File.WriteAllBytes(path, BuildPng(width, height, rgba));

        var image = ImageFileDecoder.TryDecode(path, out _, size);

        Assert.NotNull(image);
        Assert.Equal(expectedWidth, image!.Width);
        Assert.Equal(expectedHeight, image.Height);
        Assert.Equal(new byte[] { 100, 50, 25, 128 }, image.Pixels[..4]);
    }

    [Fact]
    public void TryDecode_WithThumbnailSize_WhenFileIsCorrupt_ShouldReturnNullAsCacheableFailure()
    {
        var path = Path.Combine(_dir, "corrupt.png");
        File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8]);

        var image = ImageFileDecoder.TryDecode(path, out var cacheable, thumbnailSize: 44);

        Assert.Null(image);
        Assert.True(cacheable);
    }

    /// <summary>Minimal valid RGBA PNG (8-bit, no filtering).</summary>
    private static byte[] BuildPng(int width, int height, byte[] rgba)
    {
        var raw = new List<byte>();
        for (int y = 0; y < height; y++)
        {
            raw.Add(0); // filter: none
            raw.AddRange(rgba.AsSpan(y * width * 4, width * 4).ToArray());
        }

        byte[] compressed;
        using (var output = new MemoryStream())
        {
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw.ToArray());
            compressed = output.ToArray();
        }

        var ihdr = new byte[13];
        WriteBigEndian(ihdr, 0, width);
        WriteBigEndian(ihdr, 4, height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA

        var png = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        AppendChunk(png, "IHDR", ihdr);
        AppendChunk(png, "IDAT", compressed);
        AppendChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void AppendChunk(List<byte> png, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, data.Length);
        png.AddRange(length);
        var typeAndData = new List<byte>(System.Text.Encoding.ASCII.GetBytes(type));
        typeAndData.AddRange(data);
        png.AddRange(typeAndData);
        var crc = new byte[4];
        WriteBigEndian(crc, 0, unchecked((int)Crc32(typeAndData.ToArray())));
        png.AddRange(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }

        return ~crc;
    }

    /// <summary>
    /// Minimal headers carrying real frame dimensions for the formats the
    /// decoded-size guard parses — enough bytes for the sniff, not a valid image.
    /// </summary>
    /// <summary>
    /// Header-only image files whose declared size stb_image reads without
    /// any pixel data following.
    /// </summary>
    private static byte[] BuildImageHeader(string format, int width, int height)
    {
        switch (format)
        {
            case "png":
                {
                    // IHDR (CRC left zero: stb_image skips it), then the header
                    // of an empty IDAT, where stb_image's header scan stops.
                    var bytes = new byte[41];
                    new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
                    WriteBigEndian(bytes, 8, 13); // IHDR length
                    System.Text.Encoding.ASCII.GetBytes("IHDR").CopyTo(bytes, 12);
                    WriteBigEndian(bytes, 16, width);
                    WriteBigEndian(bytes, 20, height);
                    bytes[24] = 8; // bit depth
                    bytes[25] = 6; // RGBA
                    System.Text.Encoding.ASCII.GetBytes("IDAT").CopyTo(bytes, 37);
                    return bytes;
                }
            case "jpeg":
                {
                    var bytes = new List<byte>
                    {
                        0xFF, 0xD8,             // SOI
                        0xFF, 0xE0, 0x00, 0x10  // APP0, 16-byte segment
                    };
                    bytes.AddRange(new byte[14]);
                    bytes.AddRange(new byte[]
                    {
                        0xFF, 0xC0,             // SOF0
                        0x00, 0x11,             // 17-byte segment
                        0x08,                   // sample precision
                        (byte)(height >> 8), (byte)height,
                        (byte)(width >> 8), (byte)width,
                        0x03,                   // three components
                        0x01, 0x11, 0x00, 0x02, 0x11, 0x00, 0x03, 0x11, 0x00
                    });
                    return bytes.ToArray();
                }
            case "gif":
                {
                    var bytes = new byte[13];
                    System.Text.Encoding.ASCII.GetBytes("GIF89a").CopyTo(bytes, 0);
                    bytes[6] = (byte)width; bytes[7] = (byte)(width >> 8);
                    bytes[8] = (byte)height; bytes[9] = (byte)(height >> 8);
                    return bytes;
                }
            case "bmp":
                {
                    var bytes = new byte[54];
                    bytes[0] = (byte)'B'; bytes[1] = (byte)'M';
                    WriteLittleEndian(bytes, 10, 54); // pixel data offset
                    WriteLittleEndian(bytes, 14, 40); // BITMAPINFOHEADER
                    WriteLittleEndian(bytes, 18, width);
                    WriteLittleEndian(bytes, 22, height);
                    bytes[26] = 1;  // planes
                    bytes[28] = 24; // bits per pixel
                    return bytes;
                }
            case "tga":
                {
                    var bytes = new byte[18];
                    bytes[2] = 2; // uncompressed true-color
                    bytes[12] = (byte)width; bytes[13] = (byte)(width >> 8);
                    bytes[14] = (byte)height; bytes[15] = (byte)(height >> 8);
                    bytes[16] = 32; // bits per pixel
                    return bytes;
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, null);
        }
    }

    private static void WriteBigEndian(byte[] bytes, int offset, int value)
    {
        bytes[offset] = (byte)(value >> 24);
        bytes[offset + 1] = (byte)(value >> 16);
        bytes[offset + 2] = (byte)(value >> 8);
        bytes[offset + 3] = (byte)value;
    }

    private static void WriteLittleEndian(byte[] bytes, int offset, int value)
    {
        bytes[offset] = (byte)value;
        bytes[offset + 1] = (byte)(value >> 8);
        bytes[offset + 2] = (byte)(value >> 16);
        bytes[offset + 3] = (byte)(value >> 24);
    }
}
