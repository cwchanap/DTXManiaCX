#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Notation;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Layout = DTXMania.Game.Lib.UI.Layout.TabNeonLayout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The CX Neon Tab screen (DTXCX-102): background, notation strip and pad legend, with its
    /// head-up display, judgment word and hit effects. It decides nothing about the run.
    /// </summary>
    internal sealed class NeonTabPlayfield : IPerformancePlayfield
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.UiIcons, TexturePath.PadCaps, TexturePath.NeonTransitionChip,
            TexturePath.NeonTransitionChipShade, TexturePath.NeonPlayIcons, TexturePath.NeonPlayTabBackground,
            TexturePath.NeonPlayTabShade, TexturePath.NeonPlayTabCoverFade, TexturePath.NeonPlayTabRecord,
            TexturePath.NeonPlayTabStrip, TexturePath.NeonPlayTabLegend, TexturePath.NeonPlayTabMarker,
            TexturePath.NeonPlayTabJudgements, TexturePath.NeonPlayTabCombo, TexturePath.NeonPlayTabParts
        };

        private const string ScreenName = "Tab screen";

        // Depths in the stage's first batch, which draws larger values first. The old
        // background is at 1.0 and the chart video at 0.95; NotationInk writes the notes
        // at 0.65 and 0.55.
        private const float BackgroundDepth = 0.99f;
        private const float CoverDepth = 0.98f;
        private const float CoverFadeDepth = 0.97f;
        private const float ShadeDepth = 0.93f;
        private const float StripDepth = 0.90f;
        private const float LineDepth = 0.80f;
        private const float NumberDepth = 0.50f;
        private const float LegendDepth = 0.40f;
        // Lit plates and pads overlap their neighbours, so each has its own depth: the batch
        // sorts equal ones by chance.
        private const float LitPlateDepth = 0.39f;
        private const float PadDepth = 0.38f;
        private const float PadDepthStep = 0.0005f;
        private const float MarkerDepth = 0.35f;

        private const double PadHitMs = 175.0;

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly TabModeArt _effectArt;
        private readonly IFont _notationFont;
        private readonly IGraphicsManager _graphics;
        private readonly ITexture? _jacket;
        private readonly bool _isOwnJacket;
        private readonly NeonCanvas _canvas;
        private readonly NeonTabHud _hud;
        private readonly NeonTabWord _word;
        private readonly NotationInk _ink;
        private readonly Func<IReadOnlyList<Note>, Color>? _headColor;
        private readonly (double TimeMs, int Lead, NeonLabel? Number)[] _measures;
        private readonly double[] _beats;
        private readonly bool _padNames;
        private readonly IReadOnlySet<int> _automatedLanes;
        private readonly Color _ringColor;
        private readonly double[] _padMs = new double[PerformanceUILayout.LaneCount];
        private int _scrollSpeedPercent;
        private bool _transportActive;
        // The last frame drawn while the song played. Stopping the audio (Back, or the end
        // of the run) resets the song clock, and the screen is still drawn through the fade.
        private PerformanceFrameState? _lastPlayed;
        private bool _disposed;

        private NeonTabPlayfield(
            NeonViewArt art, NeonFontSet fonts, TabModeArt effectArt, IFont notationFont, ISkinTheme theme,
            GraphicsDevice? device, IGraphicsManager graphics, (ITexture? Picture, bool IsOwn) jacket,
            NeonPlayContent content, ConfigData config, bool showCombo, IReadOnlySet<int> autoPlayLanes,
            ParsedChart chart, NotationChart notation,
            Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle, ILogger? logger)
        {
            _art = art;
            _fonts = fonts;
            _effectArt = effectArt;
            _notationFont = notationFont;
            _graphics = graphics;
            (_jacket, _isOwnJacket) = jacket;
            _automatedLanes = autoPlayLanes;
            _padNames = config.ShowTabPadNames;
            _scrollSpeedPercent = config.ScrollSpeed;
            bool colorCodeLeftBass = config.ColorCodeLeftBass;
            if (config.ColorTabNotes)
                _headColor = notes => Layout.HeadColor(notes, colorCodeLeftBass);

            _ink = new NotationInk(notationFont, notation, chart.MeasureLines, NotationGeometry.Neon);
            // The last line only closes the last measure, so it has no number.
            _measures = chart.MeasureLines
                .Select((line, index) => (
                    line.TimeMs,
                    Layout.BarlineLead(_ink.ReachBefore(index)),
                    index < chart.MeasureLines.Count - 1
                        ? Layout.MeasureNumber.Fit(fonts, (index + 1).ToString("D3", CultureInfo.InvariantCulture))
                        : null))
                .ToArray();
            _beats = chart.BeatMarkers.Where(beat => !beat.IsMeasureStart).Select(beat => beat.TimeMs).ToArray();

            var palette = SkinPalette.Resolve(theme);
            _ringColor = palette.Perfect;
            Effects = new TabHitEffects(
                palette, effectArt, notation, NotationGeometry.Neon,
                (lane, channel) => Layout.BurstColor(lane, channel, colorCodeLeftBass));
            _canvas = new NeonCanvas(art);
            _word = new NeonTabWord(art[TexturePath.NeonPlayTabJudgements], fonts);
            _hud = new NeonTabHud(art, fonts, device, _jacket, content, showCombo, renderTitle, logger);
            _hud.UpdateTitle();
            graphics.DeviceReset += OnDeviceReset;
        }

        /// <summary>
        /// Null, with one line logged and nothing held, when a texture or face the layout needs
        /// is missing or damaged, the notation font lacks a glyph, or building fails; the stage
        /// then tries the first Tab layout. A missing jacket or effect picture is no such reason.
        /// </summary>
        /// <param name="config">The display options no run state holds; read once, here.</param>
        /// <param name="showCombo">The run's frozen combo option.</param>
        /// <param name="autoPlayLanes">The run's frozen autoplay lanes.</param>
        /// <param name="chart">The finalized chart, for its measures and beats.</param>
        /// <param name="renderTitle">Makes the title texture; null uses the layout's look.</param>
        public static NeonTabPlayfield? TryCreate(
            IResourceManager resources,
            GraphicsDevice? graphicsDevice,
            IGraphicsManager graphicsManager,
            SongListNode? song,
            int difficulty,
            ConfigData config,
            bool showCombo,
            IReadOnlySet<int> autoPlayLanes,
            ParsedChart chart,
            NotationChart notation,
            ILogger? logger = null,
            Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            TabModeArt? effectArt = null;
            IFont? notationFont = null;
            ITexture? jacket = null;
            try
            {
                using (new ResourceProbe(quiet: true))
                {
                    art = NeonViewArt.TryLoad(resources, logger, ArtFiles, ScreenName);
                    if (art != null)
                    {
                        art.Prepare(resources);
                        fonts = NeonFontSet.TryLoad(resources, logger, Layout.Faces, ScreenName);
                    }
                }
                if (art != null && fonts != null && fonts.HasBakedSizes(logger, ScreenName))
                {
                    notationFont = NotationInk.LoadFont(resources);
                    if (NotationInk.HasEveryGlyph(notationFont))
                    {
                        var theme = resources.CurrentTheme ?? SkinTheme.Empty;
                        effectArt = TabModeArt.Load(resources, theme);
                        var picture = NeonJacket.LoadFor(
                            resources, song?.GetCurrentDifficultyChart(difficulty), logger);
                        jacket = picture.Picture;
                        return new NeonTabPlayfield(
                            art, fonts, effectArt, notationFont, theme, graphicsDevice, graphicsManager, picture,
                            new NeonPlayContent(song, difficulty, theme), config, showCombo, autoPlayLanes, chart,
                            notation, renderTitle, logger);
                    }
                    logger?.LogInformation("CX Neon {Screen} unavailable: incomplete notation font", ScreenName);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon {Screen} unavailable", ScreenName);
            }

            jacket?.RemoveReference();
            effectArt?.Release();
            notationFont?.RemoveReference();
            art?.Release();
            fonts?.Release();
            return null;
        }

        internal static void PrepareFirstHit()
        {
            FirstHitWarmup.Compile<NeonTabPlayfield>(nameof(OnJudgement), nameof(OnLaneInput), nameof(OnAutoHit));
            NeonTabWord.PrepareFirstHit();
            FirstHitWarmup.Compile<ComboMilestone>(nameof(ComboMilestone.Notify));
            _ = Layout.BurstColor(0, 0, false);
        }

        public DrumsNoteDisplayStyle Mode => DrumsNoteDisplayStyle.Tab;

        public bool ShowsScrollSpeed => true;

        public (int Left, int Right) LaneArea => (Layout.Screen.Left, Layout.Screen.Right);

        internal TabHitEffects Effects { get; }
        internal ComboMilestone Milestone { get; } = new();
        internal NeonWord? Word => _word.Word;
        internal string? TimingText => _word.TimingText;
        internal NeonPlayFrameTexts? ShownTexts => _hud.ShownTexts;
        internal int ShownCombo => _hud.ShownCombo;
        internal int PlayedWaveWidth => _hud.PlayedWaveWidth;
        internal ITexture? JacketForTesting => _jacket;

        /// <param name="gameplayActive">
        /// False while loading, counting down or paused: word, effects and combo ring then
        /// stand still. Pads and the title texture always update.
        /// </param>
        public void Update(double deltaTime, bool gameplayActive)
        {
            for (int lane = 0; lane < _padMs.Length; lane++)
                _padMs[lane] = Math.Max(0.0, _padMs[lane] - deltaTime * 1000.0);
            _hud.UpdateTitle();
            if (!gameplayActive)
                return;

            _word.Update(deltaTime);
            Effects.Update(deltaTime);
            Milestone.Update(deltaTime);
        }

        public void OnChartPublished(double bpm, int scrollSpeedPercent) => _scrollSpeedPercent = scrollSpeedPercent;

        public void OnLaneInput(int lane) => PressPad(lane);
        public void OnAutoHit(int lane) => PressPad(lane);
        public void OnScrollSpeedChanged(int scrollSpeedPercent) => _scrollSpeedPercent = scrollSpeedPercent;

        public void OnJudgement(JudgementEvent judgement, PerformanceFrameState frame, bool showHitTiming)
        {
            bool hit = judgement.IsHit();
            if (hit)
                PressPad(judgement.Lane);
            if (TabPlayfield.ShowsWord(_automatedLanes, judgement.Lane))
                _word.Show(judgement.Type, hit && showHitTiming ? judgement.DeltaMs : null);
            Effects.OnJudgement(judgement.Type, judgement.Lane, judgement.NoteRef, judgement.Channel);
            Milestone.Notify(frame.Combo);
        }

        public void DrawBase(SpriteBatch spriteBatch, ChartManager? chart, bool transportActive, double songTimeMs)
        {
            _transportActive = transportActive;
            if (!transportActive && _lastPlayed is { } last)
                songTimeMs = last.ElapsedMs;

            Draw(spriteBatch, TexturePath.NeonPlayTabBackground, Layout.Screen, null, BackgroundDepth);
            if (_isOwnJacket && _jacket != null)
            {
                _jacket.Draw(
                    spriteBatch, Layout.Cover, Layout.CoverSource(_jacket.Width, _jacket.Height), Color.White, 0f,
                    Vector2.Zero, SpriteEffects.None, CoverDepth);
                Draw(spriteBatch, TexturePath.NeonPlayTabCoverFade, Layout.CoverFade, null, CoverFadeDepth);
            }
            Draw(spriteBatch, TexturePath.NeonPlayTabShade, Layout.Screen, null, ShadeDepth);
            Draw(spriteBatch, TexturePath.NeonPlayTabStrip, Layout.StripPicture, null, StripDepth);
            DrawLines(spriteBatch, songTimeMs);
            // Null only without a device.
            if (_art.White.Texture is { } pixel)
                _ink.DrawNotes(spriteBatch, pixel, songTimeMs, _scrollSpeedPercent, Layout.Ink, _headColor);
            DrawLegend(spriteBatch);
            Draw(spriteBatch, TexturePath.NeonPlayTabMarker, Layout.Marker, null, MarkerDepth);
        }

        // The notes are part of the base step.
        public void DrawOverlay(SpriteBatch spriteBatch, ChartManager? chart, bool transportActive, double songTimeMs)
        {
        }

        public void DrawColumns(SpriteBatch spriteBatch, PerformanceFrameState frame)
        {
            if (_transportActive)
                _lastPlayed = frame;
            else if (_lastPlayed is { } last)
                frame = frame with { ElapsedMs = last.ElapsedMs, Position = last.Position };
            _hud.Refresh(frame, _scrollSpeedPercent);
            // Headless stage tests have no batch to open.
            if (spriteBatch == null)
                return;

            // Here and not in the additive step, so that bursts stay behind the word.
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Additive);
            try
            {
                Effects.Draw(spriteBatch);
            }
            finally
            {
                spriteBatch.End();
            }

            _canvas.Start(spriteBatch);
            try
            {
                _hud.Draw(_canvas, Ring());
                _word.Draw(_canvas);
            }
            finally
            {
                _canvas.Finish();
            }
        }

        public void DrawHud(SpriteBatch spriteBatch, PerformanceFrameState frame)
        {
        }

        public void DrawAdditive(SpriteBatch spriteBatch)
        {
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _graphics.DeviceReset -= OnDeviceReset;
            _hud.Dispose();
            _canvas.Release();
            _art.Release();
            _fonts.Release();
            _effectArt.Release();
            _notationFont.RemoveReference();
            _jacket?.RemoveReference();
        }

        private void OnDeviceReset(object? sender, EventArgs e) => _hud.InvalidateTitle();

        private void PressPad(int lane)
        {
            if (lane >= 0 && lane < _padMs.Length)
                _padMs[lane] = PadHitMs;
        }

        private (ITexture Picture, Rectangle Bounds, Color Color)? Ring()
        {
            if (!Milestone.Active || _effectArt.ComboRing is not { IsDisposed: false } picture)
                return null;
            var (bounds, alpha) = Milestone.Ring(
                Layout.ComboRingCentre(ShownCombo), (picture.Width, picture.Height));
            return (picture, bounds, _ringColor * alpha);
        }

        private void Draw(
            SpriteBatch batch, string path, Rectangle bounds, Rectangle? source, float depth) =>
            _art[path].Draw(batch, bounds, source, Color.White, 0f, Vector2.Zero, SpriteEffects.None, depth);

        private void Fill(SpriteBatch batch, Rectangle bounds, Color color) =>
            _art.White.Draw(batch, bounds, null, color, 0f, Vector2.Zero, SpriteEffects.None, LineDepth);

        /// <summary>Barlines with their thin ends and numbers, and the dashed beat lines.</summary>
        private void DrawLines(SpriteBatch batch, double songTimeMs)
        {
            foreach (double beat in _beats)
            {
                if (LineX(beat, Layout.LineLead, songTimeMs) is not { } x)
                    continue;
                for (int y = Layout.BeatLineTop; y < Layout.BeatLineBottom; y += Layout.BeatDashPitch)
                    Fill(batch, new Rectangle(x, y, 1, Layout.BeatDash), Layout.BeatLineColor);
            }

            foreach (var (time, lead, number) in _measures)
            {
                if (LineX(time, lead, songTimeMs) is not { } x)
                    continue;
                foreach (var (top, bottom) in Layout.MeasureLines)
                    Fill(batch, new Rectangle(x, top, 1, bottom - top), Layout.MeasureLineColor);
                Fill(
                    batch,
                    new Rectangle(x, Layout.BarlineTop, Layout.BarlineWidth, Layout.BarlineBottom - Layout.BarlineTop),
                    Layout.BarlineColor);
                if (number is { } label)
                {
                    var slot = Layout.MeasureNumber;
                    var place = label.TopLeft(slot.Anchor);
                    label.Run.Font.DrawString(
                        batch, label.Run.Text, new Vector2(x + MathF.Round(place.X), MathF.Round(place.Y)),
                        slot.Color, 0f, Vector2.Zero, label.Run.Scale, SpriteEffects.None, NumberDepth);
                }
            }
        }

        /// <summary>Where the line of this time stands, or null when neither it nor its number shows.</summary>
        private int? LineX(double timeMs, int lead, double songTimeMs)
        {
            double x = NotationStripLayout.ToScreenX(timeMs, songTimeMs, _scrollSpeedPercent) - lead;
            return x >= 0 && x <= Layout.Strip.Right ? (int)Math.Round(x) : null;
        }

        private void DrawLegend(SpriteBatch batch)
        {
            Draw(batch, TexturePath.NeonPlayTabLegend, Layout.Legend, Layout.LegendSource(_padNames), LegendDepth);
            var pads = _art[TexturePath.PadCaps];
            for (int lane = 0; lane < _padMs.Length; lane++)
            {
                if (_padMs[lane] > 0)
                {
                    Draw(
                        batch, TexturePath.NeonPlayTabLegend, Layout.LitPlateBounds(lane, _padNames),
                        Layout.LitPlateSource(lane, _padNames), LitPlateDepth - lane * PadDepthStep);
                }
                var source = _art.PadSource(lane);
                pads.Draw(
                    batch, NeonShapes.FitPad(source.Size, Layout.PadBox(lane, _padNames)), source, Color.White, 0f,
                    Vector2.Zero, SpriteEffects.None, PadDepth - lane * PadDepthStep);
            }
        }
    }
}
