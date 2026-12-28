using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.DrumConfig;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The textures a Neon screen asks for: all of them, or no view.</summary>
    internal sealed class NeonViewArt
    {
        /// <summary>The rows of ui_icons.png every Neon screen draws from.</summary>
        private const int SharedIconRows = 5;

        private readonly Dictionary<string, ITexture> _textures;
        private ITexture? _white;
        private Rectangle[] _padArt = Array.Empty<Rectangle>();

        private NeonViewArt(Dictionary<string, ITexture> textures) => _textures = textures;

        /// <summary>A white pixel for plain rectangles.</summary>
        public ITexture White => _white!;

        public ITexture this[string path] => _textures[path];

        /// <summary>
        /// Null, with nothing held and one line logged naming the screen, when one of
        /// <paramref name="files"/> is missing or is a sheet without all its cells. A screen
        /// that draws icons from later rows asks for them with <paramref name="iconRows"/>.
        /// </summary>
        public static NeonViewArt? TryLoad(
            IResourceManager resources, ILogger? logger, IReadOnlyList<string> files, string screenName,
            int iconRows = SharedIconRows)
        {
            var textures = new Dictionary<string, ITexture>(files.Count);
            foreach (var path in files)
            {
                ITexture? texture = null;
                try
                {
                    texture = resources.LoadOptionalTexture(path);
                }
                catch (Exception ex)
                {
                    if (!ResourceProbe.IsQuiet)
                        logger?.LogDebug(ex, "Loading {File} failed", path);
                }

                if (texture != null && HasItsCells(path, texture, iconRows))
                {
                    textures.Add(path, texture);
                    continue;
                }

                texture?.RemoveReference();
                foreach (var held in textures.Values)
                    held.RemoveReference();
                logger?.LogInformation("CX Neon {Screen} unavailable: missing {File}", screenName, path);
                return null;
            }

            return new NeonViewArt(textures);
        }

        /// <summary>
        /// Call once after loading: makes the white pixel and, when the pad sheet was among
        /// the files, finds the pads in their cells. It can throw; <see cref="Release"/>
        /// then drops what is held.
        /// </summary>
        public void Prepare(IResourceManager resources)
        {
            _white = resources.CreateTextureFromColor(Color.White);
            _padArt = _textures.TryGetValue(TexturePath.PadCaps, out var pads)
                ? FindPadArt(pads)
                : Array.Empty<Rectangle>();
        }

        /// <summary>
        /// False, with one line logged naming the screen, when a file is not of the size in
        /// <paramref name="sizes"/>. For sheets and plates the layout cuts pieces out of.
        /// </summary>
        public bool HasSizes(IReadOnlyDictionary<string, Point> sizes, ILogger? logger, string screenName)
        {
            foreach (var (path, size) in sizes)
            {
                if (this[path].Width == size.X && this[path].Height == size.Y)
                    continue;
                logger?.LogInformation(
                    "CX Neon {Screen} unavailable: {File} is not {Width}x{Height}", screenName, path, size.X, size.Y);
                return false;
            }
            return true;
        }

        /// <summary>A lane's pad picture in 7_pads.png, without the margin of its cell.</summary>
        public Rectangle PadSource(int lane) => _padArt.Length == 0
            ? throw new InvalidOperationException("This screen did not load the pad sheet.")
            : _padArt[lane];

        public void Release()
        {
            foreach (var texture in _textures.Values)
                texture.RemoveReference();
            _textures.Clear();
            _white?.RemoveReference();
            _white = null;
        }

        private static Rectangle[] FindPadArt(ITexture sheet)
        {
            // A texture without pixels (a test double) keeps its whole cells.
            var texture = sheet.Texture;
            var pixels = texture == null ? null : new Color[texture.Width * texture.Height];
            texture?.GetData(pixels);

            var art = new Rectangle[PerformanceUILayout.LaneCount];
            for (int lane = 0; lane < art.Length; lane++)
            {
                var (column, row) = PerformanceUILayout.DrumPads.GetSpritePositionForLane(lane);
                var cell = new Rectangle(
                    column * (sheet.Width / 4), row * (sheet.Height / 3), sheet.Width / 4, sheet.Height / 3);
                art[lane] = pixels == null ? cell : NeonShapes.OpaqueBounds(pixels, sheet.Width, cell);
            }
            return art;
        }

        private static bool HasItsCells(string path, ITexture texture, int iconRows) => path switch
        {
            TexturePath.UiIcons => SongSelectionUILayout.Tabs.IsIconSheet(texture.Width, texture.Height, iconRows),
            TexturePath.PadCaps => DrumConfigRenderer.IsPadSheet(texture.Width, texture.Height),
            _ => PerformanceNeonLayout.SheetCells(path).Concat(TabNeonLayout.SheetCells(path))
                .All(new Rectangle(0, 0, texture.Width, texture.Height).Contains)
        };
    }
}
