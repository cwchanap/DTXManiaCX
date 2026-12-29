using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Update;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Startup
{
    /// <summary>
    /// The CX Neon startup screen (DTXCX-88). It owns this screen's textures and fonts and
    /// draws what the content and the elapsed time say. It decides nothing about startup.
    /// </summary>
    internal sealed class NeonStartupView
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.NeonBackground, TexturePath.NeonStartupRing, TexturePath.NeonStartupDial,
            TexturePath.NeonStartupWordmark, TexturePath.NeonTransitionProgressTrack,
            TexturePath.NeonTransitionProgressFill, TexturePath.NeonTransitionProgressStripes
        };

        private static readonly NeonFace[] Faces = { NeonFace.Caps15, NeonFace.Caps13, NeonFace.Caps11 };

        internal const string ScreenName = "startup screen";

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly NeonCanvas _canvas;
        private readonly NeonLabel? _stepTotal;
        private readonly NeonLabel? _version;

        private NeonStartupContent _content = new();
        private NeonLabel? _status;
        private NeonLabel? _step;
        private NeonLabel? _detail;
        private NeonLabel? _charts;
        private double _elapsed;
        private bool _released;

        private NeonStartupView(NeonViewArt art, NeonFontSet fonts)
        {
            _art = art;
            _fonts = fonts;
            _canvas = new NeonCanvas(art);
            _stepTotal = StartupNeonLayout.StepTotal.Fit(fonts, $"/ {NeonStartupContent.StepCount}");
            _version = StartupNeonLayout.Version.Fit(
                fonts, $"DTXManiaCX v{ApplicationVersion.DisplayWithPrerelease}");
        }

        /// <summary>
        /// Null, with the reason logged and nothing held, when a texture or face is missing, the
        /// dial or a face has another size than expected, or building the view fails; the
        /// stage then keeps the classic layout.
        /// </summary>
        public static NeonStartupView? TryCreate(IResourceManager resources, ILogger? logger = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            try
            {
                using var probe = new ResourceProbe(quiet: true);
                art = NeonViewArt.TryLoad(resources, logger, ArtFiles, ScreenName);
                if (art != null && art.HasSizes(StartupNeonLayout.CutArtSizes, logger, ScreenName))
                {
                    art.Prepare(resources);
                    fonts = NeonFontSet.TryLoad(resources, logger, Faces, ScreenName);
                    if (fonts != null && fonts.HasBakedSizes(logger, ScreenName))
                        return new NeonStartupView(art, fonts);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon {Screen} unavailable", ScreenName);
            }

            art?.Release();
            fonts?.Release();
            return null;
        }

        public void Update(double elapsedSeconds, NeonStartupContent content)
        {
            _elapsed = elapsedSeconds;
            if (_released || content == _content)
                return;

            // A scan reports a new file nearly every frame, so only what changed is fitted again.
            var shown = _content;
            _content = content;
            if (content.Status != shown.Status)
                _status = StartupNeonLayout.Status.Fit(_fonts, content.Status);
            if (content.StepText != shown.StepText)
                _step = StartupNeonLayout.Step.Fit(_fonts, content.StepText);

            bool chartsChanged = content.Charts != shown.Charts;
            if (chartsChanged)
                _charts = StartupNeonLayout.Charts.Fit(_fonts, content.Charts);
            // The chart count's width decides how much room the file name has.
            if (chartsChanged || content.Folder != shown.Folder || content.File != shown.File)
                _detail = StartupNeonLayout.FitDetail(_fonts, content.Folder, content.File, ChartsWidth);
        }

        /// <summary>Begins and ends its own batches.</summary>
        public void Draw(SpriteBatch spriteBatch)
        {
            if (_released)
                return;

            _canvas.Start(spriteBatch);
            try
            {
                DrawScreen();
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

        private float ChartsWidth => _charts?.Width(StartupNeonLayout.Charts.Spacing) ?? 0f;

        private void DrawScreen()
        {
            _canvas.Image(TexturePath.NeonBackground, Point.Zero);
            _canvas.Image(TexturePath.NeonStartupRing, Point.Zero);
            const int dial = StartupNeonLayout.Dial.ArtSize;
            _canvas.Turned(
                _art[TexturePath.NeonStartupDial], StartupNeonLayout.Dial.Center, new Point(dial),
                new Rectangle(0, 0, dial, dial), StartupNeonLayout.Dial.Degrees(_elapsed), Color.White);
            _canvas.Image(TexturePath.NeonStartupWordmark, StartupNeonLayout.WordmarkPosition);

            _canvas.Text(_status, StartupNeonLayout.Status);
            _canvas.Text(_step, StartupNeonLayout.Step);
            _canvas.Text(_stepTotal, StartupNeonLayout.StepTotal);
            StartupNeonLayout.Bar.Draw(_canvas, _art, _content.BarFraction);
            _canvas.Text(_detail, StartupNeonLayout.Detail(ChartsWidth));
            _canvas.Text(_charts, StartupNeonLayout.Charts);
            _canvas.Text(_version, StartupNeonLayout.Version);
        }
    }
}
