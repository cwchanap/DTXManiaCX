using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.DrumConfig;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>The textures of the Neon song select (HPA-1107): all of them, or no view.</summary>
    internal sealed class NeonViewArt
    {
        private static readonly string[] Files =
        {
            TexturePath.NeonBackground, TexturePath.NeonSongPlate, TexturePath.NeonHeader,
            TexturePath.NeonFooterPads, TexturePath.NeonFooterKeys, TexturePath.NeonKeycap,
            TexturePath.NeonHelp, TexturePath.NeonHelpOn,
            TexturePath.NeonSwitchPads, TexturePath.NeonSwitchKeys,
            TexturePath.NeonTab, TexturePath.NeonTabActive,
            TexturePath.NeonRow, TexturePath.NeonRowSelected,
            TexturePath.NeonJacketRing, TexturePath.NeonJacketFrame, TexturePath.NeonTitleSwoosh,
            TexturePath.NeonFacts, TexturePath.NeonDivider,
            TexturePath.NeonCardBasic, TexturePath.NeonCardBasicSelected,
            TexturePath.NeonCardAdvanced, TexturePath.NeonCardAdvancedSelected,
            TexturePath.NeonCardExtreme, TexturePath.NeonCardExtremeSelected,
            TexturePath.NeonCardMaster, TexturePath.NeonCardMasterSelected,
            TexturePath.NeonCardEncore, TexturePath.NeonCardEncoreSelected,
            TexturePath.NeonCardSingle, TexturePath.NeonCardPointer,
            TexturePath.NeonRecord, TexturePath.NeonRankEmpty,
            TexturePath.NeonRankSS, TexturePath.NeonRankS, TexturePath.NeonRankA, TexturePath.NeonRankB,
            TexturePath.NeonRankC, TexturePath.NeonRankD, TexturePath.NeonRankE,
            TexturePath.UiIcons, TexturePath.PadCaps, TexturePath.DrumKitSet
        };

        private readonly Dictionary<string, ITexture> _textures;
        private ITexture? _white;
        private Rectangle[] _padArt = Array.Empty<Rectangle>();

        private NeonViewArt(Dictionary<string, ITexture> textures) => _textures = textures;

        /// <summary>A white pixel for plain rectangles.</summary>
        public ITexture White => _white!;

        public ITexture this[string path] => _textures[path];

        /// <summary>
        /// Null, with nothing held and one line logged, when a file is missing or a shared
        /// sheet has the wrong size.
        /// </summary>
        public static NeonViewArt? TryLoad(IResourceManager resources, ILogger? logger)
        {
            var textures = new Dictionary<string, ITexture>(Files.Length);
            foreach (var path in Files)
            {
                ITexture? texture = null;
                try
                {
                    texture = resources.LoadOptionalTexture(path);
                }
                catch (Exception ex)
                {
                    logger?.LogDebug(ex, "Loading {File} failed", path);
                }

                if (texture != null && HasItsCells(path, texture))
                {
                    textures.Add(path, texture);
                    continue;
                }

                texture?.RemoveReference();
                foreach (var held in textures.Values)
                    held.RemoveReference();
                logger?.LogInformation("CX Neon song select unavailable: missing {File}", path);
                return null;
            }

            return new NeonViewArt(textures);
        }

        /// <summary>
        /// Call once after loading: makes the white pixel and finds the pads in their cells.
        /// It can throw; <see cref="Release"/> then drops what is held.
        /// </summary>
        public void Prepare(IResourceManager resources)
        {
            _white = resources.CreateTextureFromColor(Color.White);
            _padArt = FindPadArt(_textures[TexturePath.PadCaps]);
        }

        /// <summary>A lane's pad picture in 7_pads.png, without the margin of its cell.</summary>
        public Rectangle PadSource(int lane) => _padArt[lane];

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

        private static bool HasItsCells(string path, ITexture texture) => path switch
        {
            TexturePath.UiIcons => SongSelectionUILayout.Tabs.IsIconSheet(texture.Width, texture.Height),
            TexturePath.PadCaps => DrumConfigRenderer.IsPadSheet(texture.Width, texture.Height),
            _ => true
        };
    }
}
