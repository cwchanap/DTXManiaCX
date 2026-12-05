using System;
using System.IO;
using System.Runtime.InteropServices;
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
        // explode on decode (width × height × 4 bytes). The dimensions stb_image
        // reads from the header are checked against this budget first. 256 MiB
        // admits an 8192×8192 jacket, already at the GPU texture ceiling.
        internal const long MaxDecodedBytes = 256L * 1024 * 1024;

        /// <summary>
        /// Decodes an image file. Safe to call off the update thread. Returns
        /// null when the file is missing, over a size guard, or not decodable.
        /// <paramref name="cacheableFailure"/> is set only once a decode was
        /// genuinely attempted, so callers may negative-cache that path; a
        /// missing or guard-rejected file stays retryable. A positive
        /// <paramref name="thumbnailSize"/> shrinks the image so neither side
        /// exceeds it, without a full-size managed buffer.
        /// </summary>
        public static DecodedImage? TryDecode(string? path, out bool cacheableFailure, int thumbnailSize = 0)
        {
            cacheableFailure = false;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return null;

            try
            {
                if (new FileInfo(path).Length > MaxEncodedBytes)
                    return null;

                using var stream = File.OpenRead(path);

                // stb_image reads the declared size from the header of every
                // format it decodes; content it cannot identify is not an image.
                var info = ImageInfo.FromStream(stream);
                if (info == null)
                {
                    cacheableFailure = true;
                    return null;
                }

                if (info.Value.Width <= 0 || info.Value.Height <= 0)
                {
                    cacheableFailure = true;
                    return null;
                }

                if ((long)info.Value.Width * info.Value.Height > MaxDecodedBytes / 4)
                    return null;

                stream.Position = 0;
                cacheableFailure = true;
                if (thumbnailSize > 0)
                    return DecodeThumbnail(stream, thumbnailSize);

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
        /// carries one reference owned by the caller. It is not in any
        /// ResourceManager cache, so releasing the last reference
        /// (RemoveReference) disposes it.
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

            var texture = new ManagedTexture(graphicsDevice, texture2D, sourcePath) { DisposeWhenUnreferenced = true };
            texture.AddReference();
            return texture;
        }

        /// <summary>
        /// Decodes into stb_image's native buffer and box-filters it down to at
        /// most <paramref name="size"/> per side, premultiplied. Jackets are
        /// decoded for every bar that scrolls in, so this keeps the full-size
        /// pixels off the managed heap: a large-object allocation per bar would
        /// trigger Gen2 collections while a key is held.
        /// </summary>
        private static unsafe DecodedImage? DecodeThumbnail(Stream stream, int size)
        {
            int width, height, components;
            byte* source = StbImage.stbi__load_and_postprocess_8bit(
                new StbImage.stbi__context(stream), &width, &height, &components,
                (int)ColorComponents.RedGreenBlueAlpha);
            if (source == null)
                return null;

            try
            {
                if (width <= 0 || height <= 0)
                    return null;

                int outWidth = Math.Min(width, size);
                int outHeight = Math.Min(height, size);
                var pixels = new byte[outWidth * outHeight * 4];
                for (int ty = 0; ty < outHeight; ty++)
                {
                    // long math: an extreme aspect (1×16M) overflows int here.
                    int y0 = (int)((long)ty * height / outHeight);
                    int y1 = Math.Max(y0 + 1, (int)((long)(ty + 1) * height / outHeight));
                    for (int tx = 0; tx < outWidth; tx++)
                    {
                        int x0 = (int)((long)tx * width / outWidth);
                        int x1 = Math.Max(x0 + 1, (int)((long)(tx + 1) * width / outWidth));
                        long r = 0, g = 0, b = 0, a = 0;
                        for (int y = y0; y < y1; y++)
                        {
                            byte* pixel = source + ((long)y * width + x0) * 4;
                            for (int x = x0; x < x1; x++, pixel += 4)
                            {
                                int alpha = pixel[3];
                                r += pixel[0] * alpha;
                                g += pixel[1] * alpha;
                                b += pixel[2] * alpha;
                                a += alpha;
                            }
                        }

                        long count = (long)(x1 - x0) * (y1 - y0);
                        int o = (ty * outWidth + tx) * 4;
                        pixels[o] = (byte)(r / (255 * count));
                        pixels[o + 1] = (byte)(g / (255 * count));
                        pixels[o + 2] = (byte)(b / (255 * count));
                        pixels[o + 3] = (byte)(a / count);
                    }
                }

                return new DecodedImage(outWidth, outHeight, pixels);
            }
            finally
            {
                // StbImageSharp 2.30 allocates results with Marshal.AllocHGlobal
                // (its internal CRuntime.malloc), so this is its stbi_image_free.
                Marshal.FreeHGlobal((IntPtr)source);
            }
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
    }
}
