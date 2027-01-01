using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>Owns the Lanes visual components; gameplay and the white pixel are borrowed.</summary>
    public sealed class LanesPlayfield : IPerformancePlayfield
    {
        private readonly IResourceManager _resources;
        private readonly Action<SpriteBatch, Rectangle, Color, float>? _drawWhite;
        private readonly bool _hideLaneBackground, _hideMeasureLines, _hideJudgementLine, _hideCombo, _laneFlush, _colorCodedLeftBass;
        private readonly LaneBackgroundRenderer _lanes;
        private readonly ILanesJudgementLine _line;
        private readonly ILanesNoteRenderer _notes;
        private readonly ILanesPadRenderer _pads;
        private readonly NxAttackEffectManager _effects;
        private readonly JudgementTextPopupManager _fontPopups;
        private readonly SpriteJudgementTextPopupManager _spritePopups;
        private readonly HitTimingFeedbackDisplay _timing;
        private readonly ILanesScoreDisplay _score;
        private readonly ILanesComboDisplay _combo;
        private readonly ILanesSkillPanel _skillPanel;
        private readonly ILanesSkillMeter _skillMeter;
        private ITexture? _laneTexture, _lineTexture, _gaugeBase, _gaugeFill, _progressBase, _skillTexture;
        private ITexture? _speedBadges;
        private int _scrollSpeedPercent;
        // NX section progress bar; null when the skin keeps the plain fill.
        private readonly ProgressSectionBar? _sectionBar;
        private readonly bool _allAutoPlay;
        private readonly JudgedNotes _judgedNotes;
        // Release acquired textures in acquisition order, including on constructor failure.
        private readonly List<(ITexture Texture, bool Cached)> _ownedTextures = new();
        private bool _disposed;

        /// <param name="followsNx">Hits, notes, lines, pads and words as in DTXManiaNX; false for offline render</param>
        public LanesPlayfield(GraphicsDevice device, IResourceManager resources, Texture2D? whitePixel,
            SongChart? chart, ConfigData config, bool followsNx)
            : this(resources, config, new LanesVisualFactory(device, resources, whitePixel, chart, followsNx),
                whitePixel == null ? null : (batch, bounds, color, depth) =>
                    DrawProgressFill(batch, whitePixel, bounds, color, depth),
                followsNx)
        {
        }

        internal LanesPlayfield(IResourceManager resources, ConfigData config, ILanesVisualFactory visuals,
            Action<SpriteBatch, Rectangle, Color, float>? drawWhite = null, bool followsNx = true)
        {
            _resources = resources;
            _drawWhite = drawWhite;
            _judgedNotes = new JudgedNotes(followsNx);
            _hideLaneBackground = !config.LaneDisplayMode.ShowsLaneBackground();
            _hideMeasureLines = !config.LaneDisplayMode.ShowsMeasureLines();
            _hideJudgementLine = !config.ShowJudgementLine;
            _hideCombo = !config.ShowCombo;
            _laneFlush = config.EnableLaneFlush;
            _colorCodedLeftBass = config.ColorCodeLeftBass;
            _scrollSpeedPercent = config.ScrollSpeed;
            _allAutoPlay = AllLanesAutoPlay(config.AutoPlayLanes);
            try
            {
                _lanes = visuals.CreateBackground();
                _line = visuals.CreateLine();
                _score = visuals.CreateScore();
                _combo = visuals.CreateCombo();
                _skillPanel = visuals.CreateSkillPanel();
                _skillMeter = visuals.CreateSkillMeter();
                _notes = visuals.CreateNotes();
                _notes.SetColorCodedLeftBass(_colorCodedLeftBass);
                _effects = visuals.CreateEffects();
                _fontPopups = visuals.CreateFontPopups();
                _spritePopups = visuals.CreateSpritePopups(e => _fontPopups.SpawnPopup(e));
                _timing = visuals.CreateTiming();
                _pads = visuals.CreatePads();
                _laneTexture = AcquireOptional(TexturePath.LaneStrips);
                _lineTexture = Acquire(TexturePath.HitBar);
                _gaugeBase = Acquire(TexturePath.GaugeFrame);
                _gaugeFill = Acquire(TexturePath.GaugeFill);
                _progressBase = Acquire(TexturePath.ProgressFrame);
                if (UsesNxProgressBar(resources.CurrentTheme ?? SkinTheme.Empty))
                    _sectionBar = new ProgressSectionBar();
                if (ShowsSpeedBadge(resources.CurrentTheme ?? SkinTheme.Empty))
                    _speedBadges = AcquireOptional(TexturePath.PanelIcons);
                _skillTexture = Own(
                    LoadSkillPanelTexture(resources, resources.CurrentTheme ?? SkinTheme.Empty, out var skillCached),
                    skillCached);
            }
            catch
            {
                try { Dispose(); }
                catch { }
                throw;
            }
        }

        public DrumsNoteDisplayStyle Mode => DrumsNoteDisplayStyle.Lanes;

        public void Update(double deltaTime, bool gameplayActive)
        {
            _lanes.Update(deltaTime);
            _line.Update(deltaTime);
            _score.Update(deltaTime);
            _combo.Update(deltaTime);
            _skillPanel.Update(deltaTime);
            _skillMeter.Update(deltaTime);
            _pads.Update(deltaTime);
            if (!gameplayActive) return;
            _notes.Update(deltaTime);
            _effects.Update(deltaTime);
            _spritePopups.Update(deltaTime);
            _fontPopups.Update(deltaTime);
            _timing.Update(deltaTime);
        }

        public void OnChartPublished(double bpm, int scrollSpeedPercent)
        {
            _notes.SetBpm(bpm);
            _notes.SetScrollSpeed(scrollSpeedPercent);
            _scrollSpeedPercent = scrollSpeedPercent;
        }

        public void OnLaneInput(int lane) => _pads.TriggerPadPress(lane, false);
        public void OnAutoHit(int lane) => _pads.TriggerPadPress(lane, true);
        public void OnScrollSpeedChanged(int scrollSpeedPercent)
        {
            _notes.SetScrollSpeed(scrollSpeedPercent);
            _scrollSpeedPercent = scrollSpeedPercent;
        }

        public void OnJudgement(JudgementEvent judgement, PerformanceFrameState frame, bool showHitTiming)
        {
            _score.Score = frame.Score;
            _combo.Combo = frame.Combo;
            _skillMeter.Skill = frame.Achievement;
            _sectionBar?.Record(judgement.NoteRef, judgement.Type);
            _judgedNotes.Record(judgement);
            if (judgement.IsHit())
            {
                _effects.Spawn(judgement.Lane, judgement.Type, judgement.Channel, _colorCodedLeftBass);
                _pads.TriggerPadPress(judgement.Lane, true);
                if (_laneFlush) _notes.TriggerLaneFlash(judgement.Lane);
            }
            _spritePopups.SpawnPopup(judgement);
            if (showHitTiming) _timing.Spawn(judgement);
        }

        public void DrawBase(SpriteBatch batch, ChartManager? chart, bool transportActive, double songTimeMs)
        {
            if (chart != null) _sectionBar?.Bind(chart);
            DrawLaneBackgrounds(batch, _laneTexture, _lanes, _hideLaneBackground);
            if (transportActive && chart != null && !_hideMeasureLines)
            {
                double lookAhead = _notes.EffectiveLookAheadMs > 0
                    ? _notes.EffectiveLookAheadMs : PerformanceUILayout.NoteDefaultLookAheadMs;
                _notes.DrawBeatLines(batch, chart.GetActiveBeatLines(songTimeMs, lookAhead, _notes.PastMs), songTimeMs);
                _notes.DrawMeasureLines(batch, chart.GetActiveMeasureLines(songTimeMs, lookAhead, _notes.PastMs), songTimeMs);
            }
            _pads.Draw(batch);
            if (transportActive && chart != null)
            {
                var notes = _judgedNotes.StillShown(chart, songTimeMs, NoteLookAhead(), _notes.PastMs).ToList();
                _notes.DrawNotes(batch, notes, songTimeMs);
                _notes.DrawNoteOverlays(batch, notes, songTimeMs);
            }
            DrawJudgementLine(batch, _lineTexture, _line, _hideJudgementLine);
        }

        private double NoteLookAhead() => _notes.EffectiveLookAheadMs > 0 ? _notes.EffectiveLookAheadMs : 1500.0;

        public void DrawHud(SpriteBatch batch, PerformanceFrameState frame)
        {
            DrawSkillPanel(batch, _skillTexture);
            DrawProgressFrame(batch, _progressBase);
            if (_sectionBar != null)
                DrawSectionBar(batch, _sectionBar, frame, _allAutoPlay, _drawWhite);
            else if (ProgressFill(frame.Progress) is { } fill)
                _drawWhite?.Invoke(batch, fill.Bounds, fill.Color, fill.Depth);
            _skillPanel.Draw(batch, frame);
            _skillMeter.Draw(batch);
            DrawGauge(batch, _gaugeBase, _gaugeFill, frame.Life);
            DrawSpeedBadge(batch, _speedBadges, _gaugeBase, _scrollSpeedPercent);
            _score.Draw(batch);
            if (!_hideCombo) _combo.Draw(batch);
            // Judgement feedback rides the HUD pass so it stays above the notes drawn in the
            // earlier pass; sprite failure migrates to the font fallback
            // before that fallback draws in this same pass.
            _spritePopups.Draw(batch);
            _fontPopups.Draw(batch);
            _timing.Draw(batch);
        }

        internal static void DrawLaneBackgrounds(SpriteBatch batch, ITexture? texture,
            LaneBackgroundRenderer? fallback, bool hidden)
        {
            if (hidden) return;
            if (texture == null)
            {
                fallback?.Draw(batch);
                return;
            }
            int count = Math.Min(PerformanceUILayout.LaneCount, PerformanceUILayout.LaneStrips.SourceRects.Length);
            for (int i = 0; i < count; i++)
                texture.Draw(batch, PerformanceUILayout.LaneStrips.GetDestinationRect(i),
                    PerformanceUILayout.LaneStrips.SourceRects[i], Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.8f);
        }

        internal static void DrawJudgementLine(SpriteBatch batch, ITexture? texture,
            ILanesJudgementLine? fallback, bool hidden)
        {
            if (hidden) return;
            if (texture == null)
                fallback?.Draw(batch);
            else
                texture.Draw(batch, PerformanceUILayout.HitBar.Bounds,
                    PerformanceUILayout.HitBar.GetSourceRect(texture.Width, texture.Height),
                    Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.6f);
        }

        internal static void DrawSkillPanel(SpriteBatch batch, ITexture? texture)
        {
            if (texture != null)
            {
                var pos = PerformanceUILayout.SkillPanel.PanelPosition;
                texture.Draw(batch, new Rectangle((int)pos.X, (int)pos.Y, texture.Width, texture.Height),
                    null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.2f);
            }
        }

        internal static void DrawProgressFrame(SpriteBatch batch, ITexture? texture)
        {
            if (texture != null)
            {
                var bounds = PerformanceUILayout.Progress.FrameBounds;
                texture.Draw(batch, new Rectangle(bounds.X, bounds.Y, texture.Width, texture.Height),
                    null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.2f);
            }
        }

        /// <summary>
        /// "Performance.ProgressBarStyle": NX's section bar by default; "fill" keeps the
        /// plain light-blue fill CX Neon uses.
        /// </summary>
        internal static bool UsesNxProgressBar(ISkinTheme theme) =>
            !string.Equals(theme.GetString("Performance.ProgressBarStyle", "nx"), "fill",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>NX greys the whole bar only when every drum lane is on autoplay.</summary>
        internal static bool AllLanesAutoPlay(IReadOnlySet<int> autoPlayLanes)
        {
            for (int lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
            {
                if (!autoPlayLanes.Contains(lane)) return false;
            }
            return true;
        }

        // Stripes under the edge line and fill, and the section blocks on top, all in
        // front of the 7_Drum_Progress_bg frame (0.2).
        internal const float SectionBarStripeDepth = 0.1995f;
        internal const float SectionBarFillDepth = 0.199f;
        internal const float SectionBarBlockDepth = 0.1985f;

        internal static void DrawSectionBar(SpriteBatch batch, ProgressSectionBar bar, PerformanceFrameState frame,
            bool allAutoPlay, Action<SpriteBatch, Rectangle, Color, float>? drawWhite)
        {
            if (drawWhite == null) return;
            double songMs = frame.Progress * frame.TotalMs;
            foreach (var (bounds, color) in ProgressSectionBar.GetStripes())
                drawWhite(batch, bounds, color, SectionBarStripeDepth);
            foreach (var (bounds, color) in bar.GetFill(songMs))
                drawWhite(batch, bounds, color, SectionBarFillDepth);
            foreach (var (bounds, color) in bar.GetBlocks(songMs, allAutoPlay))
                drawWhite(batch, bounds, color, SectionBarBlockDepth);
        }

        internal static (Rectangle Bounds, Color Color, float Depth)? ProgressFill(float progress)
        {
            if (!(progress > 0)) return null;
            var bar = PerformanceUILayout.Progress.BarBounds;
            var height = (int)(bar.Height * progress);
            return (new Rectangle(bar.X, bar.Bottom - height, bar.Width, height), Color.LightBlue, 0.2f);
        }

        internal static void DrawProgressFill(SpriteBatch batch, Texture2D? whitePixel,
            Rectangle bounds, Color color, float depth)
        {
            if (whitePixel != null)
                batch.Draw(whitePixel, bounds, null, color, 0f, Vector2.Zero, SpriteEffects.None, depth);
        }

        internal static void DrawGauge(SpriteBatch batch, ITexture? gaugeBase, ITexture? gaugeFill, float life)
        {
            if (gaugeBase != null)
            {
                var pos = PerformanceUILayout.Gauge.FramePosition;
                gaugeBase.Draw(batch, new Rectangle((int)pos.X, (int)pos.Y, gaugeBase.Width, gaugeBase.Height),
                    null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.19f);
            }
            if (gaugeFill != null && life > 0)
            {
                var origin = PerformanceUILayout.Gauge.FillOrigin;
                var width = (int)(gaugeFill.Width * life);
                var height = PerformanceUILayout.Gauge.FillHeight;
                gaugeFill.Draw(batch, new Rectangle((int)origin.X, (int)origin.Y, width, height),
                    new Rectangle(0, 0, width, height), Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.18f);
            }
        }

        /// <summary>
        /// NX's SPEED badge in the box at the gauge's right end (CActPerfDrumsGauge):
        /// one 7_panel_icons.jpg row per 0.5x step, drawn at 32x32.
        /// </summary>
        internal static void DrawSpeedBadge(SpriteBatch batch, ITexture? badges, ITexture? gaugeBase, int scrollSpeedPercent)
        {
            if (badges == null) return;
            int frameWidth = gaugeBase?.Width ?? PerformanceUILayout.Gauge.HiSpeedBadge.DefaultFrameWidth;
            var position = PerformanceUILayout.Gauge.HiSpeedBadge.GetPosition(frameWidth);
            var size = PerformanceUILayout.Gauge.HiSpeedBadge.DrawSize;
            badges.Draw(batch, new Rectangle((int)position.X, (int)position.Y, size.X, size.Y),
                GetSpeedBadgeSource(scrollSpeedPercent, badges.Height),
                Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.17f);
        }

        /// <summary>
        /// Badge row for a scroll speed: NX's row n reads (n + 1) * 0.5x, so 100% is row 1
        /// and 400% row 7; rows past the sheet's last one reuse it.
        /// </summary>
        internal static Rectangle GetSpeedBadgeSource(int scrollSpeedPercent, int sheetHeight)
        {
            int cell = PerformanceUILayout.Gauge.HiSpeedBadge.CellHeight;
            int lastRow = Math.Max(0, sheetHeight / cell - 1);
            int row = Math.Clamp((int)Math.Round(scrollSpeedPercent / 50.0) - 1, 0, Math.Min(20, lastRow));
            var size = PerformanceUILayout.Gauge.HiSpeedBadge.Size;
            return new Rectangle(0, row * cell, (int)size.X, (int)size.Y);
        }

        /// <summary>
        /// "Performance.ShowSpeedBadge" → true (NX). CX Neon's icon strip carries no
        /// speed labels, so it turns the badge off.
        /// </summary>
        internal static bool ShowsSpeedBadge(ISkinTheme theme) =>
            theme.GetBool("Performance.ShowSpeedBadge", true);

        public void DrawAdditive(SpriteBatch batch) => _effects.Draw(batch);

        public BlendState AdditiveBlend => _effects.Blend;

        private ITexture? Acquire(string path)
        {
            var texture = TryLoad(_resources, path, out var cached);
            return Own(texture, cached);
        }

        /// <summary>
        /// Like <see cref="Acquire"/>, but a failed load yields null instead of the 1x1
        /// fallback, so optional art is skipped rather than drawn as a white block.
        /// </summary>
        private ITexture? AcquireOptional(string path) => Own(LoadOptional(_resources, path, out var cached), cached);

        internal static ITexture? LoadOptional(IResourceManager resources, string path, out bool cached)
        {
            var texture = TryLoad(resources, path, out cached);
            if (cached && texture != null)
                return texture;
            ReleaseRejectedTexture(ref texture, cached);
            cached = false;
            return null;
        }

        private ITexture? Own(ITexture? texture, bool cached)
        {
            if (texture != null) _ownedTextures.Add((texture, cached));
            return texture;
        }

        internal static ITexture? LoadSkillPanelTexture(IResourceManager resources, ISkinTheme theme) =>
            LoadSkillPanelTexture(resources, theme, out _);

        internal static ITexture? LoadSkillPanelTexture(IResourceManager resources, ISkinTheme theme, out bool cached)
        {
            string path = ResolveSkillPanelTexturePath(theme);
            var texture = TryLoad(resources, path, out cached);
            try
            {
                if (texture != null && texture.Width > 1 && texture.Height > 1) return texture;
                ReleaseRejectedTexture(ref texture, cached);
                if (string.Equals(path, TexturePath.SkillPanel, StringComparison.Ordinal))
                {
                    cached = false;
                    return null;
                }
                texture = TryLoad(resources, TexturePath.SkillPanel, out cached);
                if (texture != null && texture.Width > 1 && texture.Height > 1) return texture;
                ReleaseRejectedTexture(ref texture, cached);
                cached = false;
                return null;
            }
            catch
            {
                try { ReleaseRejectedTexture(ref texture, cached); }
                catch { }
                throw;
            }
        }

        private static void ReleaseRejectedTexture(ref ITexture? texture, bool cached)
        {
            var invalid = texture;
            texture = null;
            if (cached) invalid?.RemoveReference();
            else invalid?.Dispose();
        }

        private static ITexture? TryLoad(IResourceManager resources, string path, out bool cached)
        {
            try { cached = resources.TryLoadTexture(path, out var texture); return texture; }
            catch { cached = false; return null; }
        }

        internal static string ResolveSkillPanelTexturePath(ISkinTheme theme)
        {
            var path = theme.GetString("Performance.SkillPanelTexture", TexturePath.SkillPanel);
            return string.IsNullOrWhiteSpace(path) ? TexturePath.SkillPanel : path;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Exception? firstFailure = null;
            void Release(Action action)
            {
                try { action(); }
                catch (Exception ex) { firstFailure ??= ex; }
            }
            Release(() => _lanes?.Dispose());
            Release(() => _line?.Dispose());
            Release(() => _score?.Dispose());
            Release(() => _combo?.Dispose());
            Release(() => _skillPanel?.Dispose());
            Release(() => _skillMeter?.Dispose());
            Release(() => _notes?.Dispose());
            Release(() => _effects?.Dispose());
            Release(() => _spritePopups?.Dispose());
            Release(() => _fontPopups?.Dispose());
            Release(() => _timing?.Dispose());
            Release(() => _pads?.Dispose());
            foreach (var (texture, cached) in _ownedTextures)
                Release(cached ? texture.RemoveReference : texture.Dispose);
            _ownedTextures.Clear();
            _laneTexture = _lineTexture = _gaugeBase = _gaugeFill = _progressBase = _skillTexture = null;
            if (firstFailure != null) ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }
    }
}
