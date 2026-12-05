using System;
using System.IO;
using Microsoft.Xna.Framework.Graphics;
using StbImageSharp;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Pixels of an image file decoded off the update thread (HPA-1224): RGBA,
    /// premultiplied like <see cref="TextureCreationParams.PremultiplyAlpha"/>.
    /// The GPU texture is created from it on the update thread.
    /// </summary>
    internal sealed class DecodedImage
    {
        public DecodedImage(int width, int height, byte[] pixels)
        {
            Width = width;
            Height = height;
            Pixels = pixels;
        }

        public int Width { get; }
        public int Height { get; }
        public byte[] Pixels { get; }
    }

    /// <summary>
    /// Reads and decodes song jackets and preview images on a worker thread,
    /// then creates the texture on the update thread (HPA-1224). Uses the same
    /// stb_image decoder Texture2D.FromStream uses, so the pixels match a
    /// ResourceManager load.
    /// </summary>
    internal static class ImageFileDecoder
    {
        // Guards against pathological files (corrupt headers claiming huge
        // buffers), not jacket quality — real jackets well past 500KB decode fine.
        internal const int MaxEncodedBytes = 8 * 1024 * 1024; // 8 MiB

        // The encoded-size cap does not bound decoded size: a highly
        // compressible file can stay under it while declaring dimensions that
        // explode on decode (width × height × 4 bytes). Header-declared
        // dimensions are checked against this budget before decoding. 256 MiB
        // admits an 8192×8192 jacket, already at the GPU texture ceiling.
        internal const long MaxDecodedBytes = 256L * 1024 * 1024;

        /// <summary>
        /// Decodes an image file. Safe to call off the update thread. Returns
        /// null when the file is missing, over a size guard, or not decodable.
        /// <paramref name="cacheableFailure"/> is set only once a decode was
        /// genuinely attempted, so callers may negative-cache that path; a
        /// missing or guard-rejected file stays retryable.
        /// </summary>
        public static DecodedImage? TryDecode(string? path, out bool cacheableFailure)
        {
            cacheableFailure = false;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return null;

            try
            {
                if (new FileInfo(path).Length > MaxEncodedBytes)
                    return null;

                if (TryReadImageDimensions(path, out var width, out var height)
                    && (long)width * height > MaxDecodedBytes / 4)
                {
                    return null;
                }

                cacheableFailure = true;
                using var stream = File.OpenRead(path);
                var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
                if (image?.Data == null || image.Width <= 0 || image.Height <= 0)
                    return null;

                PremultiplyAlpha(image.Data);
                return new DecodedImage(image.Width, image.Height, image.Data);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Creates the texture on the update thread. The returned texture
        /// carries one reference owned by the caller (release with
        /// RemoveReference). It is not in any ResourceManager cache.
        /// </summary>
        public static ITexture CreateTexture(GraphicsDevice graphicsDevice, DecodedImage image, string sourcePath)
        {
            var texture2D = new Texture2D(graphicsDevice, image.Width, image.Height);
            try
            {
                texture2D.SetData(image.Pixels);
            }
            catch
            {
                texture2D.Dispose();
                throw;
            }

            var texture = new ManagedTexture(graphicsDevice, texture2D, sourcePath);
            texture.AddReference();
            return texture;
        }

        /// <summary>Same premultiply as ManagedTexture.ApplyPremultipliedAlpha.</summary>
        private static void PremultiplyAlpha(byte[] rgba)
        {
            for (int i = 0; i + 3 < rgba.Length; i += 4)
            {
                var alpha = rgba[i + 3];
                if (alpha == 255)
                    continue;

                var factor = alpha / 255f;
                rgba[i] = (byte)(rgba[i] * factor);
                rgba[i + 1] = (byte)(rgba[i + 1] * factor);
                rgba[i + 2] = (byte)(rgba[i + 2] * factor);
            }
        }

        /// <summary>
        /// Read a file's declared pixel dimensions from its header without
        /// decoding it, covering the formats jacket art uses (PNG, GIF, BMP,
        /// JPEG). Returns false for unrecognized or unparseable files so the
        /// decoder can decide.
        /// </summary>
        internal static bool TryReadImageDimensions(string path, out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                using var stream = File.OpenRead(path);
                var header = new byte[32];
                var read = stream.Read(header, 0, header.Length);
                if (read < 10)
                    return false;

                // PNG: 8-byte signature, then the first chunk must be IHDR —
                // length (4B BE), type (4B), width/height (4B BE each).
                if (read >= 24
                    && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                    && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A
                    && header[12] == 'I' && header[13] == 'H' && header[14] == 'D' && header[15] == 'R')
                {
                    width = ReadBigEndianInt32(header, 16);
                    height = ReadBigEndianInt32(header, 20);
                    return width > 0 && height > 0;
                }

                // GIF: "GIF87a"/"GIF89a", logical screen width/height as
                // little-endian uint16 at offsets 6 and 8.
                if (read >= 10
                    && header[0] == 'G' && header[1] == 'I' && header[2] == 'F'
                    && header[3] == '8' && (header[4] == '7' || header[4] == '9') && header[5] == 'a')
                {
                    width = header[6] | (header[7] << 8);
                    height = header[8] | (header[9] << 8);
                    return width > 0 && height > 0;
                }

                // BMP: "BM", width/height as little-endian int32 at 18/22
                // inside the BITMAPINFOHEADER; a negative height marks a
                // top-down row order.
                if (read >= 26 && header[0] == 'B' && header[1] == 'M')
                {
                    width = ReadLittleEndianInt32(header, 18);
                    var rawHeight = ReadLittleEndianInt32(header, 22);
                    height = rawHeight == int.MinValue ? 0 : Math.Abs(rawHeight);
                    return width > 0 && height > 0;
                }

                // JPEG: SOI then length-prefixed marker segments; the frame
                // dimensions live in the first SOF segment.
                if (header[0] == 0xFF && header[1] == 0xD8)
                    return TryReadJpegDimensions(stream, out width, out height);
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>
        /// Walk JPEG marker segments until the first SOF segment and return
        /// its frame dimensions. Each segment is skipped by its declared
        /// length, so payload bytes are never mistaken for markers; SOF
        /// always precedes the entropy-coded scan data.
        /// </summary>
        private static bool TryReadJpegDimensions(Stream stream, out int width, out int height)
        {
            width = 0;
            height = 0;
            stream.Seek(2, SeekOrigin.Begin); // skip the SOI marker
            while (stream.Position < stream.Length)
            {
                // A segment boundary must start with a marker prefix; anything
                // else means the stream is not well-formed JPEG.
                if (stream.ReadByte() != 0xFF)
                    return false;
                int marker;
                do
                {
                    marker = stream.ReadByte(); // skip marker fill bytes
                } while (marker == 0xFF);
                if (marker <= 0)
                    return false;
                // Standalone markers (SOI, EOI, TEM, RST0-7) carry no payload.
                if (marker == 0xD8 || marker == 0xD9 || marker == 0x01
                    || (marker >= 0xD0 && marker <= 0xD7))
                    continue;

                var lengthHi = stream.ReadByte();
                var lengthLo = stream.ReadByte();
                if (lengthHi < 0 || lengthLo < 0)
                    return false;
                var segmentLength = (lengthHi << 8) | lengthLo; // includes its own 2 bytes
                if (segmentLength < 2)
                    return false;

                // SOF markers are C0-CF except DHT (C4), reserved JPG (C8),
                // and DAC (CC).
                if (marker >= 0xC0 && marker <= 0xCF
                    && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    if (segmentLength < 7)
                        return false;
                    stream.ReadByte(); // sample precision
                    var hHi = stream.ReadByte();
                    var hLo = stream.ReadByte();
                    var wHi = stream.ReadByte();
                    var wLo = stream.ReadByte();
                    if ((hHi | hLo | wHi | wLo) < 0)
                        return false;
                    height = (hHi << 8) | hLo;
                    width = (wHi << 8) | wLo;
                    return width > 0 && height > 0;
                }

                stream.Seek(segmentLength - 2, SeekOrigin.Current);
            }
            return false;
        }

        private static int ReadBigEndianInt32(byte[] bytes, int offset) =>
            (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];

        private static int ReadLittleEndianInt32(byte[] bytes, int offset) =>
            bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);
    }
}
