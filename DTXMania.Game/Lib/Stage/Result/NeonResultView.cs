using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Result
{
    /// <summary>
    /// The CX Neon results screen (DTXCX-92). It owns this screen's textures, fonts, jacket
    /// picture and rendered texts (title and score), and draws what the content, the reveal
    /// and the save state say. It decides nothing about the run or the stage.
    /// </summary>
    internal sealed class NeonResultView
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.NeonBackground, TexturePath.NeonTitleSwoosh, TexturePath.UiIcons,
            TexturePath.PadCaps, TexturePath.NeonTransitionChip, TexturePath.NeonTransitionChipShade,
            TexturePath.NeonResultHeader, TexturePath.NeonResultFooter,
            TexturePath.NeonResultRankSS, TexturePath.NeonResultRankS, TexturePath.NeonResultRankA,
            TexturePath.NeonResultRankB, TexturePath.NeonResultRankC, TexturePath.NeonResultRankD,
            TexturePath.NeonResultRankE, TexturePath.NeonResultRays, TexturePath.NeonResultClear,
            TexturePath.NeonResultFullCombo, TexturePath.NeonResultExcellent, TexturePath.NeonResultFailed,
            TexturePath.NeonResultNewRecord, TexturePath.NeonResultSaveError,
            TexturePath.NeonResultJacketFrame, TexturePath.NeonResultRow, TexturePath.NeonResultBarGlow,
            TexturePath.NeonResultFacts
        };

        private static readonly NeonFace[] Faces =
        {
            NeonFace.Marker62, NeonFace.Medium19, NeonFace.Medium13, NeonFace.Bold11, NeonFace.Bold15,
            NeonFace.Bold13, NeonFace.Black19, SongTransitionNeonLayout.Badge.NameFace, NeonFace.Oxanium15,
            SongTransitionNeonLayout.Badge.LevelFace, NeonFace.Oxanium23, NeonFace.Oxanium63, NeonFace.Tomorrow16
        };

        private const string ScreenName = "results screen";

        /// <summary>One line of text that stays as it is while the screen is open.</summary>
        private readonly record struct Line(NeonLabel? Label, ResultTextSlot Slot);

        private readonly record struct Row(
            Line Label, Line Count, Line Percent, Rectangle Bar, IReadOnlyList<NeonSlice> Glow, Color Tint);

        private readonly record struct Strip(
            Line FastLabel, Line Fast, Rectangle Bar, Line SlowLabel, Line Slow, Line Average);

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly IGraphicsManager _graphics;
        private readonly GraphicsDevice? _device;
        private readonly ITexture? _jacket;
        private readonly NeonResultContent _content;
        private readonly NeonCanvas _canvas;

        private ResultChip? _chip;
        private Line _artist, _name, _profile, _rate, _saving, _hint, _refreshError, _refreshHint;
        private readonly Row[] _rows = new Row[ResultNeonLayout.Rows.RowCount];
        private readonly Line[] _facts = new Line[3];
        private IReadOnlyList<NeonFactCell> _factCells = Array.Empty<NeonFactCell>();
        private Strip? _timing;

        private NeonLabel? _title;
        private NeonGradientText? _titleText;
        private NeonGradientText? _scoreText;
        private ResultScorePlacement _scorePlace;
        private SpriteBatch? _textBatch;

        // The rays keep turning after the reveal has ended or was skipped.
        private double _seconds;
        private float _badgeAlpha;
        private float _panelAlpha;
        private NeonResultNotice _notice;
        private bool _stale = true;
        private bool _released;

        private NeonResultView(
            NeonViewArt art, NeonFontSet fonts, GraphicsDevice? graphicsDevice, IGraphicsManager graphicsManager,
            ITexture? jacket, NeonResultContent content)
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
        /// view fails; the stage then keeps the classic layout. A jacket that cannot be
        /// loaded is not such a reason: the next path, then a placeholder, takes its place.
        /// </summary>
        public static NeonResultView? TryCreate(
            IResourceManager resources,
            GraphicsDevice? graphicsDevice,
            IGraphicsManager graphicsManager,
            NeonResultContent content,
            ILogger? logger = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            ITexture? jacket = null;
            try
            {
                using (new ResourceProbe(quiet: true))
                {
                    art = NeonViewArt.TryLoad(resources, logger, ArtFiles, ScreenName);
                    if (art != null)
                    {
                        art.Prepare(resources);
                        fonts = NeonFontSet.TryLoad(resources, logger, Faces, ScreenName);
                    }
                }
                if (art != null && fonts != null && fonts.HasBakedSizes(logger, ScreenName))
                {
                    jacket = LoadJacket(resources, content.JacketPaths, logger);
                    return new NeonResultView(art, fonts, graphicsDevice, graphicsManager, jacket, content);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon results screen unavailable");
            }

            jacket?.RemoveReference();
            art?.Release();
            fonts?.Release();
            return null;
        }

        /// <summary>
        /// Takes this frame's entrance and notice, and makes the title and score textures
        /// when they are still to be made (activation, or a device reset). Without a graphics
        /// device there are no textures to make.
        /// </summary>
        public void Update(
            double deltaSeconds, ResultRevealState reveal, ResultSaveState save, bool stored = false)
        {
            if (_released)
                return;

            _seconds += Math.Max(0.0, deltaSeconds);
            _badgeAlpha = reveal.RankProgress;
            _panelAlpha = reveal.PanelProgress;
            _notice = _content.Notice(save, stored);
            if (!_stale)
                return;

            // A failure here reaches the stage, which releases the view and draws classic.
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
            _canvas.Release();
            _art.Release();
            _fonts.Release();
            _jacket?.RemoveReference();
        }

        private static ITexture? LoadJacket(
            IResourceManager resources, IReadOnlyList<string> paths, ILogger? logger)
        {
            foreach (var path in paths)
            {
                try
                {
                    if (resources.LoadOptionalTexture(path) is { } picture)
                        return picture;
                }
                catch (Exception ex)
                {
                    logger?.LogDebug(ex, "Loading the jacket {File} failed", path);
                }
            }
            return null;
        }

        private void OnDeviceReset(object? sender, EventArgs e)
        {
            if (!_released)
                _stale = true;
        }

        private Line Fit(ResultTextSlot slot, string? text) => new(slot.Fit(_fonts, text), slot);

        private static float Width(Line line) => line.Label?.Width(line.Slot.Spacing) ?? 0f;

        private void BuildContent()
        {
            if (_content.HasChart)
                _chip = ResultNeonLayout.Chip.Fit(_fonts, _content.Tier, _content.DifficultyName, _content.Level);

            _artist = Fit(ResultNeonLayout.Artist.Text, _content.Artist);
            _name = Fit(ResultNeonLayout.PlayerRow.Name, _content.PlayerName);
            _profile = Fit(ResultNeonLayout.PlayerRow.Profile, _content.PlaybackProfile);
            _rate = Fit(ResultNeonLayout.PlayerRow.Rate, _content.Rate);
            _saving = Fit(ResultNeonLayout.Notice.Saving, NeonResultContent.SavingText);
            _hint = Fit(ResultNeonLayout.Notice.Hint, NeonResultContent.RetryHint);
            _refreshError = Fit(ResultNeonLayout.Notice.Saving, NeonResultContent.RefreshErrorText);
            _refreshHint = Fit(ResultNeonLayout.Notice.Hint, NeonResultContent.RefreshHint);

            for (int i = 0; i < _rows.Length; i++)
            {
                var row = _content.Judgments[i];
                var bar = ResultNeonLayout.Rows.BarFill(i, row.Share);
                _rows[i] = new Row(
                    Fit(ResultNeonLayout.Rows.Label(i), row.Label),
                    Fit(ResultNeonLayout.Rows.Count(i), row.Count),
                    Fit(ResultNeonLayout.Rows.Percent(i), row.Percent),
                    bar,
                    ResultNeonLayout.Rows.Glow(bar),
                    ResultNeonLayout.Rows.Tint(i));
            }

            var value = ResultNeonLayout.Facts.Value;
            _facts[0] = Fit(value, _content.MaxCombo);
            _facts[1] = Fit(value, _content.Skill);
            _facts[2] = Fit(value, _content.Notes);
            _factCells = ResultNeonLayout.Facts.Cells(Width(_facts[0]), Width(_facts[1]), Width(_facts[2]));

            if (_content.Timing is { } timing)
                _timing = BuildStrip(timing);
        }

        private Strip BuildStrip(NeonTimingStrip timing)
        {
            var fastLabel = Fit(ResultNeonLayout.Timing.FastLabel, NeonResultContent.FastLabel);
            var fast = Fit(ResultNeonLayout.Timing.Count, timing.Fast);
            var slowLabel = Fit(ResultNeonLayout.Timing.SlowLabel, NeonResultContent.SlowLabel);
            var slow = Fit(ResultNeonLayout.Timing.Count, timing.Slow);
            var place = ResultNeonLayout.Timing.Arrange(Width(fastLabel), Width(fast), Width(slowLabel), Width(slow));
            return new Strip(
                fastLabel with { Slot = place.FastLabel }, fast with { Slot = place.Fast }, place.Bar,
                slowLabel with { Slot = place.SlowLabel }, slow with { Slot = place.Slow },
                Fit(place.Average, timing.Average));
        }

        private void Rebuild()
        {
            DisposeRendered();
            try
            {
                RenderTitle();
                RenderScore();
            }
            catch
            {
                DisposeRendered();
                throw;
            }
        }

        private void RenderTitle()
        {
            var slot = ResultNeonLayout.Title.Text;
            _title = slot.Fit(_fonts, _content.Title);
            if (_device != null && _title is { } title && title.Size.X > 0f)
            {
                _titleText = NeonGoldTitle.Render(
                    TextBatch, slot.Face, title, slot.Anchor, includeGlyphInk: true,
                    inkHalf: ResultNeonLayout.Title.InkHalf);
            }
        }

        private void RenderScore()
        {
            var score = ResultNeonLayout.Score.Text.Fit(_fonts, _content.Score);
            _scorePlace = ResultNeonLayout.Score.Place(score?.Width() ?? 0f, trophy: !_content.Failed);
            if (_device != null && score is { } number && number.Size.X > 0f)
            {
                _scoreText = NeonGradientText.Render(
                    TextBatch, new[] { (number, number.TopLeft(_scorePlace.TextLeft)) },
                    ResultNeonLayout.Score.Box.Top, ResultNeonLayout.Score.Box.Bottom,
                    ResultNeonLayout.Score.Stops(_content.Failed), ResultNeonLayout.Score.Copies(_content.Failed),
                    includeGlyphInk: true);
            }
        }

        private void DisposeRendered()
        {
            _titleText?.Dispose();
            _titleText = null;
            _scoreText?.Dispose();
            _scoreText = null;
        }

        private SpriteBatch TextBatch => _textBatch ??= new SpriteBatch(_device!);

        private void DrawScreen()
        {
            _canvas.Image(TexturePath.NeonBackground, Point.Zero);
            DrawRays();
            DrawHeader();
            DrawFooter();
            Picture(_content.RankTexture, ResultNeonLayout.Rank.ArtPosition, _badgeAlpha);
            Picture(_content.OutcomeTexture, ResultNeonLayout.Outcome.ArtPosition, _panelAlpha);
            DrawScore();
            DrawNotice();
            DrawJacket();
            DrawSong();
            DrawPlayerRow();
            DrawRows();
            DrawFacts();
            DrawTiming();
        }

        private void Picture(string path, Point position, float alpha)
        {
            var texture = _art[path];
            _canvas.Image(path, new Rectangle(position.X, position.Y, texture.Width, texture.Height), alpha);
        }

        private void Write(Line line, float alpha)
        {
            var slot = line.Slot;
            if (slot.Slanted)
                _canvas.SlantedText(line.Label, slot.Anchor, slot.Color * alpha, slot.Align, slot.Spacing);
            else
                _canvas.Text(line.Label, slot.Anchor, slot.Color * alpha, slot.Align, slot.Spacing);
        }

        private void DrawRays()
        {
            var rays = _art[TexturePath.NeonResultRays];
            float degrees = ResultNeonLayout.Rays.RotationDegrees((float)_seconds);
            _canvas.Clipped(ResultNeonLayout.Rays.Clip, batch => rays.Draw(
                batch,
                new Rectangle(ResultNeonLayout.Rays.Center.ToPoint(), new Point(ResultNeonLayout.Rays.Size)),
                null, _content.RaysTint * _badgeAlpha, MathHelper.ToRadians(degrees),
                new Vector2(rays.Width / 2f, rays.Height / 2f), SpriteEffects.None, 0f));
        }

        private void DrawHeader()
        {
            _canvas.Image(TexturePath.NeonResultHeader, ResultNeonLayout.Header.ArtPosition);
            if (_chip is not { } chip)
                return;

            const int slice = SongTransitionNeonLayout.Badge.ArtSlice;
            _canvas.Sliced(TexturePath.NeonTransitionChip, chip.ArtBounds, slice, slice, tint: chip.Tint);
            _canvas.Sliced(TexturePath.NeonTransitionChipShade, chip.ArtBounds, slice, slice);
            Write(new Line(chip.Name, chip.NameSlot), 1f);
            Write(new Line(chip.Level, chip.LevelSlot), 1f);
        }

        /// <summary>A cymbal hit retries the save instead of opening the song list.</summary>
        internal bool CymbalsRetry => _notice is NeonResultNotice.SaveError or NeonResultNotice.RefreshError;

        private void DrawFooter()
        {
            _canvas.Image(TexturePath.NeonResultFooter, ResultNeonLayout.Footer.ArtPosition);
            foreach (var (lane, bounds) in ResultNeonLayout.Footer.Pads)
                _canvas.Pad(lane, bounds);
            foreach (var (icon, bounds) in ResultNeonLayout.Footer.Icons)
            {
                if (icon != NeonIcon.AllSongs || !CymbalsRetry)
                    _canvas.Icon(icon, bounds, Color.White);
            }
        }

        private void DrawScore()
        {
            if (_scorePlace.Trophy is { } trophy)
                _canvas.Icon(NeonIcon.Trophy, trophy, Color.White * _panelAlpha);
            _canvas.SlantedGradient(_scoreText, ResultNeonLayout.Score.Text.Anchor.Y, _panelAlpha);
        }

        private void DrawNotice()
        {
            switch (_notice)
            {
                case NeonResultNotice.Saving:
                    Write(_saving, _panelAlpha);
                    break;
                case NeonResultNotice.SaveError:
                    Picture(
                        TexturePath.NeonResultSaveError, ResultNeonLayout.Notice.SaveErrorArtPosition,
                        _panelAlpha);
                    Write(_hint, _panelAlpha);
                    break;
                case NeonResultNotice.RefreshError:
                    Write(_refreshError, _panelAlpha);
                    Write(_refreshHint, _panelAlpha);
                    break;
                case NeonResultNotice.NewRecord:
                    Picture(
                        TexturePath.NeonResultNewRecord, ResultNeonLayout.Notice.NewRecordArtPosition,
                        _panelAlpha);
                    break;
            }
        }

        private void DrawJacket()
        {
            var size = new Point(ResultNeonLayout.Jacket.Size);
            const float degrees = ResultNeonLayout.Jacket.RotationDegrees;
            if (_jacket != null)
            {
                _canvas.Turned(
                    _jacket, ResultNeonLayout.Jacket.Center, size,
                    ResultNeonLayout.Jacket.Source(_jacket.Width, _jacket.Height), degrees,
                    Color.White * _panelAlpha);
            }
            else
            {
                _canvas.Turned(
                    _art.White, ResultNeonLayout.Jacket.Center, size, new Rectangle(0, 0, 1, 1), degrees,
                    ResultNeonLayout.Jacket.PlaceholderColor * _panelAlpha);
            }
            Picture(TexturePath.NeonResultJacketFrame, ResultNeonLayout.Jacket.FrameArtPosition, _panelAlpha);
        }

        private void DrawSong()
        {
            if (_title is { } title)
            {
                float width = title.Width();
                _canvas.Gradient(
                    _titleText, ResultNeonLayout.Title.Pivot(width), ResultNeonLayout.Title.RotationDegrees,
                    _panelAlpha);
                _canvas.Image(
                    TexturePath.NeonTitleSwoosh, ResultNeonLayout.Title.Swoosh(width), _panelAlpha);
            }
            Write(_artist, _panelAlpha);
        }

        private void DrawPlayerRow()
        {
            Write(_name, _panelAlpha);
            Write(_profile, _panelAlpha);
            Write(_rate, _panelAlpha);
        }

        private void DrawRows()
        {
            var art = _art[TexturePath.NeonResultRow];
            var glow = _art[TexturePath.NeonResultBarGlow];
            for (int i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                var bounds = ResultNeonLayout.Rows.ArtBounds(i);
                _canvas.Image(art, bounds, ResultNeonLayout.Rows.NeutralSource, Color.White * _panelAlpha);
                _canvas.Image(art, bounds, ResultNeonLayout.Rows.TintSource, row.Tint * _panelAlpha);
                if (row.Bar.Width > 0)
                {
                    foreach (var slice in row.Glow)
                        _canvas.SlantedImage(glow, slice.Destination, slice.Source, row.Tint * _panelAlpha);
                    _canvas.SlantedFill(row.Bar, row.Tint * _panelAlpha);
                }
                Write(row.Label, _panelAlpha);
                Write(row.Count, _panelAlpha);
                Write(row.Percent, _panelAlpha);
            }
        }

        private void DrawFacts()
        {
            Picture(TexturePath.NeonResultFacts, ResultNeonLayout.Facts.ArtPosition, _panelAlpha);
            for (int i = 0; i < _factCells.Count; i++)
            {
                var cell = _factCells[i];
                _canvas.Icon(cell.Icon, cell.IconBounds, Color.White * _panelAlpha);
                Write(_facts[i] with { Slot = _facts[i].Slot with { Anchor = cell.ValueLeft } }, _panelAlpha);
            }
        }

        private void DrawTiming()
        {
            if (_timing is not { } strip)
                return;

            var (fast, mark, slow) = ResultNeonLayout.Timing.Split(strip.Bar, _content.Timing!.FastShare);
            Write(strip.FastLabel, _panelAlpha);
            Write(strip.Fast, _panelAlpha);
            Write(strip.SlowLabel, _panelAlpha);
            Write(strip.Slow, _panelAlpha);
            _canvas.SlantedFill(fast, ResultNeonLayout.Timing.FastColor * _panelAlpha);
            _canvas.SlantedFill(mark, ResultNeonLayout.Timing.MarkColor * _panelAlpha);
            _canvas.SlantedFill(slow, ResultNeonLayout.Timing.SlowColor * _panelAlpha);

            var plate = ResultNeonLayout.Timing.Plate(strip.Average.Slot.Anchor, Width(strip.Average));
            var edge = ResultNeonLayout.Timing.PlateEdgeColor * _panelAlpha;
            _canvas.Fill(plate, ResultNeonLayout.Timing.PlateColor * _panelAlpha);
            _canvas.Fill(new Rectangle(plate.X, plate.Y, plate.Width, 1), edge);
            _canvas.Fill(new Rectangle(plate.X, plate.Bottom - 1, plate.Width, 1), edge);
            _canvas.Fill(new Rectangle(plate.X, plate.Y, 1, plate.Height), edge);
            _canvas.Fill(new Rectangle(plate.Right - 1, plate.Y, 1, plate.Height), edge);
            Write(strip.Average, _panelAlpha);
        }
    }
}
