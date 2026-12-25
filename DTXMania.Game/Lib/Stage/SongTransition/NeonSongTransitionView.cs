using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.SongTransition
{
    /// <summary>
    /// The CX Neon loading screen (DTXCX-97). It owns this screen's textures, fonts and
    /// rendered textures (title, blurred backdrop) and draws what the content and the
    /// elapsed time say. It decides nothing about the lifecycle.
    /// </summary>
    internal sealed class NeonSongTransitionView
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.NeonBackground, TexturePath.NeonTitleSwoosh, TexturePath.UiIcons,
            TexturePath.NeonTransitionSplit, TexturePath.NeonTransitionDisk,
            TexturePath.NeonTransitionJacketFrame, TexturePath.NeonTransitionChip,
            TexturePath.NeonTransitionChipShade, TexturePath.NeonTransitionProgressTrack,
            TexturePath.NeonTransitionProgressFill, TexturePath.NeonTransitionProgressStripes
        };

        private static readonly NeonFace[] Faces =
        {
            NeonFace.Marker62, NeonFace.Marker37, NeonFace.Medium19, NeonFace.Black17, NeonFace.Oxanium23
        };

        private const string ScreenName = "loading screen";

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly IGraphicsManager _graphics;
        private readonly GraphicsDevice? _device;
        private readonly ITexture? _jacket;
        private readonly NeonSongTransitionContent _content;
        private readonly NeonCanvas _canvas;

        private NeonFace _titleFace;
        private NeonLabel? _title;
        private NeonSwooshPlacement _swoosh;
        private NeonLabel? _artist;
        private Rectangle _badgeBox;
        private NeonLabel? _badgeName;
        private NeonLabel? _badgeLevel;
        private IReadOnlyList<NeonLabel?> _facts = Array.Empty<NeonLabel?>();
        private IReadOnlyList<NeonFactCell> _factCells = Array.Empty<NeonFactCell>();
        private float _contentWidth;
        private NeonLabel? _loading;
        private NeonLabel? _playback;
        private NeonLabel? _percent;
        private int _percentValue = -1;

        private NeonGradientText? _titleText;
        private RenderTarget2D? _backdrop;
        private SpriteBatch? _textBatch;
        private double _elapsed;
        private bool _stale = true;
        private bool _released;

        private NeonSongTransitionView(
            NeonViewArt art, NeonFontSet fonts, GraphicsDevice? graphicsDevice, IGraphicsManager graphicsManager,
            ITexture? jacket, NeonSongTransitionContent content)
        {
            _art = art;
            _fonts = fonts;
            _graphics = graphicsManager;
            _device = graphicsDevice;
            _jacket = jacket;
            _content = content;
            _canvas = new NeonCanvas(art);
            BuildContent();
            graphicsManager.DeviceReset += OnDeviceReset;
        }

        /// <summary>
        /// Null, with the reason logged and nothing held, when a texture or face the layout
        /// needs is missing, a face loaded in another size than its baked one, or building the
        /// view fails; the stage then keeps the classic layout.
        /// </summary>
        public static NeonSongTransitionView? TryCreate(
            IResourceManager resources,
            GraphicsDevice? graphicsDevice,
            IGraphicsManager graphicsManager,
            ITexture? jacket,
            NeonSongTransitionContent content,
            ILogger? logger = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            // The probe is quiet at the resource/font loader level: this screen reports
            // its own single unavailable line, and song select / the classic layout keep
            // their loader logs.
            using IDisposable? quiet = resources is ResourceManager
                ? ResourceManager.SuppressLoadFailureLogging()
                : null;
            try
            {
                art = NeonViewArt.TryLoad(resources, logger, ArtFiles, ScreenName, logLoadFailures: false);
                if (art != null)
                {
                    art.Prepare(resources);
                    fonts = NeonFontSet.TryLoad(resources, logger, Faces, ScreenName, logLoadFailures: false);
                    if (fonts != null && HasBakedSizes(fonts, logger))
                    {
                        return new NeonSongTransitionView(
                            art, fonts, graphicsDevice, graphicsManager, jacket, content);
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon loading screen unavailable");
            }

            art?.Release();
            fonts?.Release();
            return null;
        }

        /// <summary>
        /// Advances the clock and rebuilds the rendered title and backdrop when they are
        /// still to be made (activation, or a device reset). Without a graphics device only
        /// the clock and percent labels move.
        /// </summary>
        public void Update(double elapsedSeconds)
        {
            if (_released)
                return;

            _elapsed = elapsedSeconds;
            UpdatePercent();
            if (!_stale)
                return;

            // Activation and device-reset rebuild failures both reach the stage as one
            // explicit unavailable state; it releases the view and draws classic.
            Rebuild();
            _stale = false;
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
            _graphics.DeviceReset -= OnDeviceReset;
            DisposeRendered();
            _textBatch?.Dispose();
            _textBatch = null;
            _art.Release();
            _fonts.Release();
        }

        /// <summary>
        /// Scales the jacket's centred cover crop down through
        /// <see cref="SongTransitionNeonLayout.Backdrop.Steps"/> with linear filtering. Returns
        /// the final small target (the caller owns it); restores the previous render targets
        /// and disposes every other target at once, also when a step fails.
        /// </summary>
        internal static RenderTarget2D RenderBackdrop(
            GraphicsDevice device, SpriteBatch batch, ITexture jacket,
            Func<int, int, RenderTarget2D>? createTarget = null)
        {
            var steps = SongTransitionNeonLayout.Backdrop.Steps(jacket.Width, jacket.Height);
            var source = SongTransitionNeonLayout.Backdrop.Source(jacket.Width, jacket.Height);
            var create = createTarget ?? ((width, height) => new RenderTarget2D(
                device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0,
                RenderTargetUsage.PreserveContents));
            var previousTargets = device.GetRenderTargets();
            RenderTarget2D? previous = null;
            RenderTarget2D? failed = null;
            Exception? failure = null;
            try
            {
                foreach (var step in steps)
                {
                    RenderTarget2D? next = null;
                    try
                    {
                        next = create(step.X, step.X);
                        device.SetRenderTarget(next);
                        device.Clear(Color.Transparent);
                        batch.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp);
                        try
                        {
                            if (previous == null)
                                batch.Draw(jacket.Texture!, new Rectangle(0, 0, step.X, step.X), source, Color.White);
                            else
                                batch.Draw(previous, new Rectangle(0, 0, step.X, step.X), null, Color.White);
                        }
                        finally
                        {
                            batch.End();
                        }
                    }
                    catch (Exception ex)
                    {
                        failed = next;
                        failure = ex;
                        break;
                    }
                    previous?.Dispose();
                    previous = next;
                }
            }
            finally
            {
                device.SetRenderTargets(previousTargets);
                if (failure != null)
                {
                    failed?.Dispose();
                    previous?.Dispose();
                }
            }
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
            return previous!;
        }

        private static bool HasBakedSizes(NeonFontSet fonts, ILogger? logger)
        {
            foreach (var face in Faces)
            {
                var spec = NeonFontSet.Spec(face);
                int? loaded = fonts.LoadedFont(face)?.Size;
                if (loaded != spec.Size)
                {
                    logger?.LogInformation(
                        "CX Neon {Screen} unavailable: font {Family}-{Size} loaded at {Loaded}",
                        ScreenName, spec.Family, spec.Size, loaded);
                    return false;
                }
            }
            return true;
        }

        private void OnDeviceReset(object? sender, EventArgs e)
        {
            if (!_released)
                _stale = true;
        }

        private void BuildContent()
        {
            (_titleFace, _title) = SongTransitionNeonLayout.Title.Fit(_fonts, _content.Title);
            if (_title is { } title)
                _swoosh = SongTransitionNeonLayout.Title.Swoosh(title);
            _artist = string.IsNullOrEmpty(_content.Artist)
                ? null
                : _fonts.Label(
                    SongTransitionNeonLayout.Artist.Face, _content.Artist,
                    SongTransitionNeonLayout.Artist.MaxWidth, SongTransitionNeonLayout.Artist.Spacing);

            if (_content.HasChart)
            {
                _badgeLevel = _fonts.Label(
                    SongTransitionNeonLayout.Badge.LevelFace, _content.Level, 0,
                    SongTransitionNeonLayout.Badge.LevelSpacing, SongTransitionNeonLayout.Badge.LevelScale);
                float levelWidth = _badgeLevel is { } level
                    ? SongTransitionNeonLayout.Content.LabelWidth(level, SongTransitionNeonLayout.Badge.LevelSpacing)
                    : 0f;
                _badgeName = _fonts.Label(
                    SongTransitionNeonLayout.Badge.NameFace, _content.DifficultyName,
                    SongTransitionNeonLayout.Badge.NameMaxWidth(levelWidth),
                    SongTransitionNeonLayout.Badge.NameSpacing, SongTransitionNeonLayout.Badge.NameScale);
                float nameWidth = _badgeName is { } name
                    ? SongTransitionNeonLayout.Content.LabelWidth(name, SongTransitionNeonLayout.Badge.NameSpacing)
                    : 0f;
                _badgeBox = SongTransitionNeonLayout.Badge.Bounds(nameWidth, levelWidth);
            }

            _facts = SongTransitionNeonLayout.Facts.FitValues(
                _fonts, _content.Bpm, _content.Duration, _content.Notes);
            var widths = new float[3];
            for (int i = 0; i < widths.Length; i++)
                widths[i] = _facts[i] is { } value ? SongTransitionNeonLayout.Content.LabelWidth(value) : 0f;

            _contentWidth = SongTransitionNeonLayout.Content.Width(
                _title is { } titleLayout
                    ? SongTransitionNeonLayout.Title.LayoutWidth(_titleFace, titleLayout)
                    : 0f,
                _content.HasChart ? _badgeBox.Width : 0,
                SongTransitionNeonLayout.Facts.MinWidth(widths[0], widths[1], widths[2]));
            _factCells = SongTransitionNeonLayout.Facts.Cells(_contentWidth, widths[0], widths[1], widths[2]);

            _loading = _fonts.Label(
                SongTransitionNeonLayout.Status.Face, "LOADING", 0, SongTransitionNeonLayout.Status.Spacing);
            _playback = _content.PlaybackProfile.Length > 0
                ? _fonts.Label(
                    SongTransitionNeonLayout.Status.Face, _content.PlaybackProfile,
                    SongTransitionNeonLayout.Status.PlaybackMaxWidth, SongTransitionNeonLayout.Status.Spacing)
                : null;
            _percentValue = -1;
            UpdatePercent();
        }

        private void UpdatePercent()
        {
            float progress = SongTransitionNeonLayout.Progress.Fraction(
                _elapsed, SongTransitionUILayout.Timing.AutoTransitionDelay);
            int percent = SongTransitionNeonLayout.Progress.Percent(progress);
            if (percent == _percentValue)
                return;

            _percentValue = percent;
            _percent = _fonts.Label(
                SongTransitionNeonLayout.Status.Face, SongTransitionNeonLayout.Progress.PercentText(progress), 0,
                SongTransitionNeonLayout.Status.Spacing);
        }

        private void Rebuild()
        {
            DisposeRendered();
            if (_device == null)
                return;

            try
            {
                if (_title is { } title && title.Size.X > 0f)
                    _titleText = NeonGoldTitle.Render(
                        TextBatch, _titleFace, title, SongTransitionNeonLayout.Title.Left,
                        includeGlyphInk: true);
                if (_jacket?.Texture != null)
                    _backdrop = RenderBackdrop(_device, TextBatch, _jacket);
            }
            catch
            {
                DisposeRendered();
                throw;
            }
        }

        private void DisposeRendered()
        {
            _titleText?.Dispose();
            _titleText = null;
            _backdrop?.Dispose();
            _backdrop = null;
        }

        private SpriteBatch TextBatch => _textBatch ??= new SpriteBatch(_device!);

        private void DrawScreen()
        {
            _canvas.Image(TexturePath.NeonBackground, Point.Zero);
            if (_backdrop != null)
            {
                _canvas.Image(
                    _backdrop, SongTransitionNeonLayout.Backdrop.Bounds,
                    Color.White * SongTransitionNeonLayout.Backdrop.Opacity);
            }
            _canvas.Image(TexturePath.NeonTransitionSplit, SongTransitionNeonLayout.Split.Bounds);
            DrawDisk();
            DrawJacket();
            _canvas.Image(
                TexturePath.NeonTransitionJacketFrame, SongTransitionNeonLayout.Jacket.FrameArtPosition);
            DrawContent();
            DrawProgress();
            DrawStatus();
        }

        private void DrawDisk()
        {
            var center = SongTransitionNeonLayout.Disk.Center;
            const int size = SongTransitionNeonLayout.Disk.ArtSize;
            _canvas.Turned(
                _art[TexturePath.NeonTransitionDisk], center, new Point(size), new Rectangle(0, 0, size, size),
                MathHelper.ToDegrees(SongTransitionNeonLayout.Disk.Rotation((float)_elapsed)), Color.White);
        }

        private void DrawJacket()
        {
            const int picture = SongTransitionNeonLayout.Jacket.PictureSize;
            if (_jacket != null)
            {
                _canvas.Turned(
                    _jacket, SongTransitionNeonLayout.Jacket.Center, new Point(picture),
                    SongTransitionNeonLayout.Jacket.PictureSource(_jacket.Width, _jacket.Height),
                    SongTransitionNeonLayout.Jacket.RotationDegrees, Color.White);
                return;
            }

            _canvas.Turned(
                _art.White, SongTransitionNeonLayout.Jacket.Center, new Point(picture),
                new Rectangle(0, 0, 1, 1), SongTransitionNeonLayout.Jacket.RotationDegrees,
                SongTransitionNeonLayout.Jacket.PlaceholderColor);
        }

        private void DrawContent()
        {
            if (_content.HasChart)
            {
                var bounds = SongTransitionNeonLayout.Badge.ArtBounds(_badgeBox);
                _canvas.Sliced(
                    TexturePath.NeonTransitionChip, bounds, SongTransitionNeonLayout.Badge.ArtSlice,
                    SongTransitionNeonLayout.Badge.ArtSlice,
                    tint: SongTransitionNeonLayout.Badge.TierColor(_content.Tier));
                _canvas.Sliced(
                    TexturePath.NeonTransitionChipShade, bounds, SongTransitionNeonLayout.Badge.ArtSlice,
                    SongTransitionNeonLayout.Badge.ArtSlice);
                _canvas.SlantedText(
                    _badgeName, SongTransitionNeonLayout.Badge.NameLeft(_badgeBox), Color.White, NeonAlign.Left,
                    SongTransitionNeonLayout.Badge.NameSpacing);
                _canvas.SlantedText(
                    _badgeLevel, SongTransitionNeonLayout.Badge.LevelRight(_badgeBox), Color.White, NeonAlign.Right,
                    SongTransitionNeonLayout.Badge.LevelSpacing);
            }

            if (_title is { } title)
            {
                _canvas.Gradient(
                    _titleText, SongTransitionNeonLayout.Title.PivotPoint(title),
                    SongTransitionNeonLayout.Title.RotationDegrees);
                _canvas.TurnedImage(
                    TexturePath.NeonTitleSwoosh, _swoosh.Bounds, _swoosh.RotationDegrees);
            }

            if (!string.IsNullOrEmpty(_content.Artist))
            {
                _canvas.SlantedText(
                    _artist, SongTransitionNeonLayout.Artist.Left, NeonPalette.LoadingText, NeonAlign.Left,
                    SongTransitionNeonLayout.Artist.Spacing);
            }

            DrawFacts();
        }

        private void DrawFacts()
        {
            _canvas.Fill(SongTransitionNeonLayout.Facts.TopRule(_contentWidth), NeonPalette.LoadingRule);
            _canvas.Fill(SongTransitionNeonLayout.Facts.BottomRule(_contentWidth), NeonPalette.LoadingRule);
            for (int i = 0; i < _factCells.Count; i++)
            {
                var cell = _factCells[i];
                _canvas.Icon(cell.Icon, cell.IconBounds, Color.White);
                _canvas.SlantedText(_facts[i], cell.ValueLeft, NeonPalette.LoadingText);
            }
        }

        private void DrawProgress()
        {
            int width = SongTransitionNeonLayout.Progress.Width(SongTransitionNeonLayout.Progress.Fraction(
                _elapsed, SongTransitionUILayout.Timing.AutoTransitionDelay));
            _canvas.Transformed(SongTransitionNeonLayout.ProgressSkewMatrix, batch =>
            {
                _art[TexturePath.NeonTransitionProgressTrack].Draw(
                    batch, SongTransitionNeonLayout.Progress.Track, null, Color.White, 0f, Vector2.Zero,
                    SpriteEffects.None, 0f);
                if (width <= 0)
                    return;

                _art[TexturePath.NeonTransitionProgressFill].Draw(
                    batch, SongTransitionNeonLayout.Progress.FillPosition(width),
                    new Vector2(SongTransitionNeonLayout.Progress.FillScale(width), 1f), 0f, Vector2.Zero);
                _art[TexturePath.NeonTransitionProgressStripes].Draw(
                    batch,
                    new Rectangle(
                        SongTransitionNeonLayout.Progress.StripesPosition.X,
                        SongTransitionNeonLayout.Progress.StripesPosition.Y, width,
                        SongTransitionNeonLayout.Progress.FillHeight),
                    SongTransitionNeonLayout.Progress.StripesSource(width), Color.White, 0f, Vector2.Zero,
                    SpriteEffects.None, 0f);
            });
        }

        private void DrawStatus()
        {
            _canvas.SlantedText(
                _loading, SongTransitionNeonLayout.Status.LoadingLeft, NeonPalette.LoadingStatus, NeonAlign.Left,
                SongTransitionNeonLayout.Status.Spacing);
            if (_playback != null)
            {
                _canvas.SlantedText(
                    _playback, SongTransitionNeonLayout.Status.PlaybackCenter, NeonPalette.LoadingStatus,
                    NeonAlign.Center, SongTransitionNeonLayout.Status.Spacing);
            }
            _canvas.SlantedText(
                _percent, SongTransitionNeonLayout.Status.PercentRight, NeonPalette.LoadingStatus,
                NeonAlign.Right, SongTransitionNeonLayout.Status.Spacing);
        }
    }
}
