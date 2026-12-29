using System;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Title
{
    /// <summary>
    /// The CX Neon title menu, footer and version (DTXCX-89), drawn over the stage's own
    /// backdrop. It owns their textures and fonts, and decides nothing.
    /// </summary>
    internal sealed class NeonTitleView
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.UiIcons, TexturePath.PadCaps, TexturePath.NeonTitleRow,
            TexturePath.NeonTitleRowFocused, TexturePath.NeonTitlePower, TexturePath.NeonTitleFooter
        };

        private static readonly NeonFace[] Faces = { NeonFace.Black22, NeonFace.Black26, NeonFace.Oxanium12 };

        private const string ScreenName = "title screen";

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly NeonCanvas _canvas;
        private readonly NeonLabel?[] _labels;
        private readonly NeonLabel?[] _focusedLabels;
        private readonly NeonLabel? _version;
        private bool _released;

        private NeonTitleView(NeonViewArt art, NeonFontSet fonts, string version)
        {
            _art = art;
            _fonts = fonts;
            _canvas = new NeonCanvas(art);
            _labels = FitLabels(focused: false);
            _focusedLabels = FitLabels(focused: true);
            _version = TitleNeonLayout.Footer.Version.Fit(fonts, version);
        }

        /// <summary>
        /// Null, with the reason logged and nothing held, when a texture or face is missing or
        /// of another size than the layout needs, or preparing the view fails; the stage then
        /// shows the classic menu.
        /// </summary>
        public static NeonTitleView? TryCreate(IResourceManager resources, string version, ILogger? logger = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            try
            {
                using var probe = new ResourceProbe(quiet: true);
                art = NeonViewArt.TryLoad(resources, logger, ArtFiles, ScreenName);
                if (art != null && art.HasSizes(TitleNeonLayout.UnscaledArtSizes, logger, ScreenName))
                {
                    art.Prepare(resources);
                    fonts = NeonFontSet.TryLoad(resources, logger, Faces, ScreenName);
                    if (fonts != null && fonts.HasBakedSizes(logger, ScreenName))
                        return new NeonTitleView(art, fonts, version);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon title screen unavailable");
            }

            art?.Release();
            fonts?.Release();
            return null;
        }

        /// <summary>Begins and ends its own batches.</summary>
        public void Draw(SpriteBatch spriteBatch, int focusedIndex)
        {
            if (_released)
                return;

            _canvas.Start(spriteBatch);
            try
            {
                for (int i = 0; i < _labels.Length; i++)
                    DrawButton(i, i == focusedIndex);
                DrawFooter();
            }
            finally
            {
                _canvas.Finish();
            }
        }

        public void Release()
        {
            if (_released)
                return;

            _released = true;
            _art.Release();
            _fonts.Release();
        }

        private NeonLabel?[] FitLabels(bool focused) => TitleNeonLayout.Menu.Labels
            .Select((text, i) => TitleNeonLayout.Menu.Label(i, focused).Fit(_fonts, text)).ToArray();

        private void DrawButton(int index, bool focused)
        {
            _canvas.Image(
                focused ? TexturePath.NeonTitleRowFocused : TexturePath.NeonTitleRow,
                TitleNeonLayout.Menu.ArtBounds(index, focused));
            switch (index)
            {
                case 0:
                    _canvas.Icon(NeonIcon.Drums, TitleNeonLayout.Menu.IconBounds(index, focused), Color.White);
                    break;
                case 1:
                    _canvas.Icon(NeonIcon.Settings, TitleNeonLayout.Menu.IconBounds(index, focused), Color.White);
                    break;
                default:
                    _canvas.Image(
                        _art[TexturePath.NeonTitlePower], TitleNeonLayout.Menu.PowerBounds(index, focused), null,
                        TitleNeonLayout.Menu.PowerColor(focused));
                    break;
            }
            _canvas.Text((focused ? _focusedLabels : _labels)[index], TitleNeonLayout.Menu.Label(index, focused));
        }

        private void DrawFooter()
        {
            _canvas.Image(TexturePath.NeonTitleFooter, TitleNeonLayout.Footer.ArtPosition);
            foreach (var (lane, bounds) in TitleNeonLayout.Footer.Pads)
                _canvas.Pad(lane, bounds);
            _canvas.Icon(NeonIcon.Confirm, TitleNeonLayout.Footer.CheckBounds, Color.White);
            _canvas.Text(_version, TitleNeonLayout.Footer.Version);
        }
    }
}
