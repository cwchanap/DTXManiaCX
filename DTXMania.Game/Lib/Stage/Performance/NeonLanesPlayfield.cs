#nullable enable

using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Layout = DTXMania.Game.Lib.UI.Layout.PerformanceNeonLayout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The CX Neon Lanes screen (DTXCX-93): sky, ten equal lanes, chips, hit line, pads and
    /// section strip, with its columns, judgment words, sparks and timing numbers. It decides
    /// nothing about the run.
    /// </summary>
    internal sealed class NeonLanesPlayfield : IPerformancePlayfield
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.NeonBackground, TexturePath.NeonTitleSwoosh, TexturePath.UiIcons, TexturePath.PadCaps,
            TexturePath.NeonTransitionChip, TexturePath.NeonTransitionChipShade,
            TexturePath.NeonPlayLanes, TexturePath.NeonPlayLaneTint, TexturePath.NeonPlayPadStrip,
            TexturePath.NeonPlayHitLine, TexturePath.NeonPlayChips, TexturePath.NeonPlayJudgements,
            TexturePath.NeonPlayCombo, TexturePath.NeonPlayLeftPanel, TexturePath.NeonPlayRightPanel,
            TexturePath.NeonPlayIcons, TexturePath.NeonPlayJacketFrame, TexturePath.NeonPlayBars
        };

        // Offline render keeps the skin's older, softer hit effect, so it does not need the sharp one.
        private static readonly string[] GameplayArtFiles = [.. ArtFiles, TexturePath.NeonPlayHits];

        private static readonly Rectangle[] LaneFrameSides = { Layout.LanesLeftFrame, Layout.LanesRightFrame };

        private const string ScreenName = "gameplay screen";

        // Depths in the stage's first batch, which draws larger values first. The old
        // background is at 1.0 and the chart video at 0.95.
        private const float SkyDepth = 0.98f;
        private const float PanelDepth = 0.90f;
        private const float LanesDepth = 0.85f;
        private const float TintDepth = 0.84f;
        private const float FlashDepth = 0.80f;
        private const float MeasureLineDepth = 0.70f;
        private const float ChipDepth = 0.65f;
        private const float OfflineChipDepth = 0.30f;
        private const float HitLineDepth = 0.60f;
        private const float PadBoxDepth = 0.50f;
        private const float PadBoxGlowDepth = 0.49f;
        private const float PadDepth = 0.48f;
        private const float PadGlowDepth = 0.47f;
        private const float SectionDepth = 0.22f;
        private const float WashDepth = 0.21f;
        private const float NowLineDepth = 0.20f;

        private const double PadHitMs = 175.0;
        private const int PadLift = 3;
        /// <summary>The pad picture's box in the middle of its lane box.</summary>
        private const int PadPictureSize = 66;
        private const int PadPictureTop = 628;
        /// <summary>Premultiplied with no alpha: adds 0.65 of the picture, 1.65 in all.</summary>
        private static readonly Color PadGlow = new(166, 166, 166, 0);

        private const float FlashPeak = 0.25f;
        private const float FlashDecayPerSecond = 8f;
        private static readonly Color MeasureLineColor = new Color(150, 160, 210) * 0.4f;
        private static readonly Color BeatLineColor = new Color(150, 160, 210) * 0.25f;
        private static readonly Color SectionWash = Color.White * (20 / 255f);

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly IGraphicsManager _graphics;
        private readonly ITexture? _jacket;
        private readonly NeonCanvas _canvas;
        private readonly NeonLanesHud _hud;
        private readonly NeonJudgementText _words;
        private readonly bool _showLaneBackground, _showMeasureLines, _followsNx, _showHitLine, _laneFlash, _colorCodedLeftBass;
        private readonly bool _allAutoPlay;
        private readonly double[] _padMs = new double[PerformanceUILayout.LaneCount];
        private readonly float[] _flash = new float[PerformanceUILayout.LaneCount];
        private readonly ProgressSectionBar _sections = new();
        private readonly JudgedNotes _judgedNotes;
        private int _scrollSpeedPercent;
        private bool _transportActive;
        // The last frame drawn while the song played. Stopping the audio (Back, or the end
        // of the run) resets the song clock, and the screen is still drawn through the fade.
        private PerformanceFrameState? _lastPlayed;
        private bool _disposed;

        private NeonLanesPlayfield(
            NeonViewArt art, NeonFontSet fonts, IResourceManager resources, GraphicsDevice? device,
            IGraphicsManager graphics, ITexture? jacket, NeonPlayContent content, ConfigData config,
            bool showCombo, IReadOnlySet<int> autoPlayLanes, bool followsNx,
            Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle, ILogger? logger)
        {
            _art = art;
            _fonts = fonts;
            _graphics = graphics;
            _jacket = jacket;
            _showLaneBackground = config.LaneDisplayMode.ShowsLaneBackground();
            _showMeasureLines = config.LaneDisplayMode.ShowsMeasureLines();
            _followsNx = followsNx;
            _judgedNotes = new JudgedNotes(followsNx);
            _showHitLine = config.ShowJudgementLine;
            _laneFlash = config.EnableLaneFlush;
            _colorCodedLeftBass = config.ColorCodeLeftBass;
            _allAutoPlay = LanesPlayfield.AllLanesAutoPlay(autoPlayLanes);
            _scrollSpeedPercent = config.ScrollSpeed;
            _canvas = new NeonCanvas(art);
            _words = new NeonJudgementText(art[TexturePath.NeonPlayJudgements], fonts);
            _hud = new NeonLanesHud(
                art, fonts, device, jacket, content, showCombo, renderTitle, logger);
            Effects = new NxAttackEffectManager(
                resources, followsNx ? SharpHitEffect(art) : NxAttackEffectSettings.Default, geometry: Layout.Geometry);
            Timing = new HitTimingFeedbackDisplay(resources, Layout.Geometry);
            _hud.UpdateTitle();
            graphics.DeviceReset += OnDeviceReset;
        }

        /// <summary>
        /// Null, with one line logged and nothing held, when a texture or face the layout
        /// needs is missing, a face loaded in another size than its baked one, or building
        /// fails; the stage then keeps classic Lanes. A missing jacket is no such reason.
        /// </summary>
        /// <param name="config">The display options no run state holds; read once, here.</param>
        /// <param name="showCombo">The run's frozen combo option.</param>
        /// <param name="autoPlayLanes">The run's frozen autoplay lanes.</param>
        /// <param name="followsNx">Hits, notes and lines as in DTXManiaNX; false for offline render.</param>
        /// <param name="renderTitle">Makes the title texture; null uses the gold title.</param>
        public static NeonLanesPlayfield? TryCreate(
            IResourceManager resources,
            GraphicsDevice? graphicsDevice,
            IGraphicsManager graphicsManager,
            SongListNode? song,
            int difficulty,
            ConfigData config,
            bool showCombo,
            IReadOnlySet<int> autoPlayLanes,
            bool followsNx,
            ILogger? logger = null,
            Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            ITexture? jacket = null;
            try
            {
                using (new ResourceProbe(quiet: true))
                {
                    art = NeonViewArt.TryLoad(
                        resources, logger, followsNx ? GameplayArtFiles : ArtFiles, ScreenName);
                    if (art != null)
                    {
                        art.Prepare(resources);
                        fonts = NeonFontSet.TryLoad(resources, logger, Layout.Faces, ScreenName);
                    }
                }
                if (art != null && fonts != null && fonts.HasBakedSizes(logger, ScreenName))
                {
                    var chart = song?.GetCurrentDifficultyChart(difficulty);
                    jacket = NeonJacket.LoadFor(resources, chart, logger).Picture;
                    var content = new NeonPlayContent(song, difficulty, resources.CurrentTheme ?? SkinTheme.Empty);
                    return new NeonLanesPlayfield(
                        art, fonts, resources, graphicsDevice, graphicsManager, jacket, content, config,
                        showCombo, autoPlayLanes, followsNx, renderTitle, logger);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon gameplay screen unavailable");
            }

            jacket?.RemoveReference();
            art?.Release();
            fonts?.Release();
            return null;
        }

        private static NxAttackEffectSettings SharpHitEffect(NeonViewArt art) => new()
        {
            FollowsNx = true,
            Art = new NxHitArt(
                art[TexturePath.NeonPlayHits], Layout.HitSparkCell, Layout.HitStarCell,
                art[TexturePath.NeonPlayChips], Layout.ChipPiece)
        };

        internal static void PrepareFirstHit()
        {
            FirstHitWarmup.Compile<NeonLanesPlayfield>(nameof(OnJudgement), nameof(OnLaneInput), nameof(OnAutoHit));
            NeonJudgementText.PrepareFirstHit();
            _ = Layout.Geometry.TimingNumberPosition(0, 1);
        }

        public DrumsNoteDisplayStyle Mode => DrumsNoteDisplayStyle.Lanes;

        public (int Left, int Right) LaneArea => (Layout.Geometry.AreaLeft, Layout.Geometry.AreaRight);

        internal NxAttackEffectManager Effects { get; }
        internal HitTimingFeedbackDisplay Timing { get; }
        internal NeonPlayFrameTexts? ShownTexts => _hud.ShownTexts;
        internal int ShownCombo => _hud.ShownCombo;
        internal NeonWord? Word(int lane) => _words.Word(lane);

        /// <param name="gameplayActive">
        /// False while loading, counting down or paused: words, sparks, timing numbers and
        /// the lane flash then stand still. Pads and the title texture always update.
        /// </param>
        public void Update(double deltaTime, bool gameplayActive)
        {
            for (int lane = 0; lane < _padMs.Length; lane++)
                _padMs[lane] = Math.Max(0.0, _padMs[lane] - deltaTime * 1000.0);
            _hud.UpdateTitle();
            if (!gameplayActive)
                return;

            _words.Update(deltaTime);
            Effects.Update(deltaTime);
            Timing.Update(deltaTime);
            float decay = (float)Math.Exp(-FlashDecayPerSecond * deltaTime);
            for (int lane = 0; lane < _flash.Length; lane++)
                _flash[lane] = _flash[lane] * decay < 0.01f ? 0f : _flash[lane] * decay;
        }

        public void OnChartPublished(double bpm, int scrollSpeedPercent) => _scrollSpeedPercent = scrollSpeedPercent;

        public void OnLaneInput(int lane) => PressPad(lane);
        public void OnAutoHit(int lane) => PressPad(lane);
        public void OnScrollSpeedChanged(int scrollSpeedPercent) => _scrollSpeedPercent = scrollSpeedPercent;

        public void OnJudgement(JudgementEvent judgement, PerformanceFrameState frame, bool showHitTiming)
        {
            _sections.Record(judgement.NoteRef, judgement.Type);
            _judgedNotes.Record(judgement);
            if (judgement.IsHit())
            {
                Effects.Spawn(judgement.Lane, judgement.Type, judgement.Channel, _colorCodedLeftBass);
                PressPad(judgement.Lane);
                if (_laneFlash && judgement.Lane >= 0 && judgement.Lane < _flash.Length)
                    _flash[judgement.Lane] = 1f;
            }
            _words.Spawn(judgement);
            if (showHitTiming)
                Timing.Spawn(judgement);
        }

        public void DrawBase(SpriteBatch spriteBatch, ChartManager? chart, bool transportActive, double songTimeMs)
        {
            if (chart != null)
                _sections.Bind(chart);
            _transportActive = transportActive;
            if (!transportActive && _lastPlayed is { } last)
                songTimeMs = last.ElapsedMs;

            Draw(spriteBatch, _art[TexturePath.NeonBackground], new Rectangle(0, 0, 1280, 720), null, SkyDepth);
            _hud.DrawPanels(spriteBatch, PanelDepth);
            DrawLanes(spriteBatch);
            if (transportActive && chart != null && _showMeasureLines)
                DrawMeasureLines(spriteBatch, chart, songTimeMs);
            if (_showHitLine)
                Draw(spriteBatch, _art[TexturePath.NeonPlayHitLine], Layout.HitLine, null, HitLineDepth);
            DrawPads(spriteBatch);
            if (transportActive && chart != null)
                DrawChips(spriteBatch, chart, songTimeMs);
            if (chart != null)
                DrawSections(spriteBatch, songTimeMs);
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

            _canvas.Start(spriteBatch);
            try
            {
                _hud.Draw(_canvas);
                _words.Draw(_canvas);
            }
            finally
            {
                _canvas.Finish();
            }
        }

        public void DrawHud(SpriteBatch spriteBatch, PerformanceFrameState frame) => Timing.Draw(spriteBatch);

        public void DrawAdditive(SpriteBatch spriteBatch) => Effects.Draw(spriteBatch);

        public BlendState AdditiveBlend => Effects.Blend;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _graphics.DeviceReset -= OnDeviceReset;
            _hud.Dispose();
            Effects.Dispose();
            Timing.Dispose();
            _canvas.Release();
            _art.Release();
            _fonts.Release();
            _jacket?.RemoveReference();
        }

        private void OnDeviceReset(object? sender, EventArgs e) => _hud.InvalidateTitle();

        private void PressPad(int lane)
        {
            if (lane >= 0 && lane < _padMs.Length)
                _padMs[lane] = PadHitMs;
        }

        private static void Draw(
            SpriteBatch batch, ITexture texture, Rectangle bounds, Rectangle? source, float depth,
            Color? color = null) =>
            texture.Draw(
                batch, bounds, source, color ?? Color.White, 0f, Vector2.Zero, SpriteEffects.None, depth);

        private void Fill(SpriteBatch batch, Rectangle bounds, Color color, float depth) =>
            Draw(batch, _art.White, bounds, null, depth, color);

        private void DrawLanes(SpriteBatch batch)
        {
            var lanes = _art[TexturePath.NeonPlayLanes];
            if (!_showLaneBackground)
            {
                // Without the floor only the frame stays.
                foreach (var side in LaneFrameSides)
                {
                    var bounds = side;
                    bounds.Offset(Layout.Lanes.Location);
                    Draw(batch, lanes, bounds, side, LanesDepth);
                }
            }
            else
            {
                Draw(batch, lanes, Layout.Lanes, null, LanesDepth);
                Draw(batch, _art[TexturePath.NeonPlayLaneTint], Layout.LaneTint, null, TintDepth);
            }

            for (int lane = 0; lane < _flash.Length; lane++)
            {
                if (_flash[lane] > 0f)
                    Fill(batch, Layout.Geometry.LaneRectangle(lane), Color.White * (FlashPeak * _flash[lane]), FlashDepth);
            }
        }

        // Notes and lines fall on past the hit line as in NX; in offline render lines end just below it.
        private double PastMs(double speed, int chipHeight) =>
            _followsNx ? LaneScroll.PastMs(Layout.HitLineY, speed, chipHeight) : LaneScroll.OfflinePastMs(speed);

        private void DrawMeasureLines(SpriteBatch batch, ChartManager chart, double songTimeMs)
        {
            double speed = LaneScroll.PixelsPerMs(_scrollSpeedPercent);
            int chipHeight = Layout.ChipCell(0).Height;
            double lookAhead = LaneScroll.LookAheadMs(Layout.HitLineY, speed, chipHeight);
            double past = PastMs(speed, chipHeight);
            if (_followsNx)
            {
                foreach (var beat in chart.GetActiveBeatLines(songTimeMs, lookAhead, past))
                    DrawLine(beat.TimeMs, BeatLineColor);
            }
            foreach (var line in chart.GetActiveMeasureLines(songTimeMs, lookAhead, past))
                DrawLine(line.TimeMs, MeasureLineColor);

            void DrawLine(double timeMs, Color color)
            {
                double y = LaneScroll.NoteY(Layout.HitLineY, speed, timeMs, songTimeMs);
                if (y < 0 || y >= PerformanceUILayout.LaneHeight)
                    return;
                Fill(
                    batch, new Rectangle(Layout.LaneTint.X, (int)Math.Floor(y), Layout.LaneTint.Width, 1),
                    color, MeasureLineDepth);
            }
        }

        private void DrawPads(SpriteBatch batch)
        {
            var strip = _art[TexturePath.NeonPlayPadStrip];
            var pads = _art[TexturePath.PadCaps];
            for (int lane = 0; lane < _padMs.Length; lane++)
            {
                bool hit = _padMs[lane] > 0;
                int lift = hit ? PadLift : 0;

                var cell = Layout.PadCell(lane);
                var box = new Rectangle(
                    Layout.PadStrip.X + cell.X, Layout.PadStrip.Y - lift, cell.Width, cell.Height);
                var source = _art.PadSource(lane);
                var picture = NeonShapes.FitPad(
                    source.Size,
                    new Rectangle(
                        Layout.Geometry.CentreX(lane) - PadPictureSize / 2, PadPictureTop - lift,
                        PadPictureSize, PadPictureSize));

                Draw(batch, strip, box, cell, PadBoxDepth);
                Draw(batch, pads, picture, source, PadDepth);
                if (hit)
                {
                    Draw(batch, strip, box, cell, PadBoxGlowDepth, PadGlow);
                    Draw(batch, pads, picture, source, PadGlowDepth, PadGlow);
                }
            }
        }

        private void DrawChips(SpriteBatch batch, ChartManager chart, double songTimeMs)
        {
            var chips = _art[TexturePath.NeonPlayChips];
            double speed = LaneScroll.PixelsPerMs(_scrollSpeedPercent);
            int chipHeight = Layout.ChipCell(0).Height;
            double lookAhead = LaneScroll.LookAheadMs(Layout.HitLineY, speed, chipHeight);
            double past = PastMs(speed, chipHeight);
            foreach (var note in _judgedNotes.StillShown(chart, songTimeMs, lookAhead, past))
            {
                double y = LaneScroll.NoteY(Layout.HitLineY, speed, note.TimeMs, songTimeMs);
                if (note.LaneIndex < 0 || note.LaneIndex >= PerformanceUILayout.LaneCount)
                    continue;
                // DTX channel 1C is the left bass drum, on the left pedal's lane.
                var cell = _colorCodedLeftBass && note.Channel == 0x1C
                    ? Layout.ChipBassCell
                    : Layout.ChipCell(note.LaneIndex);
                Draw(batch, chips, Layout.ChipBounds(note.LaneIndex, y), cell, _followsNx ? ChipDepth : OfflineChipDepth);
            }
        }

        private void DrawSections(SpriteBatch batch, double songTimeMs)
        {
            if (!_sections.IsBound)
                return;

            for (int i = 0; i < ProgressSectionBar.SectionCount; i++)
            {
                var section = _sections.GetSection(i, songTimeMs, _allAutoPlay);
                if (Layout.SectionColor(section.State) is { } color)
                    Fill(batch, Layout.SectionRect(i, section.Width), color, SectionDepth);
            }

            var now = Layout.NowLine(_sections.GetFraction(songTimeMs));
            var strip = Layout.SectionStrip;
            if (strip.Bottom > now.Bottom)
                Fill(batch, new Rectangle(strip.X, now.Bottom, strip.Width, strip.Bottom - now.Bottom), SectionWash, WashDepth);
            Fill(batch, now, Color.White, NowLineDepth);
        }
    }
}
