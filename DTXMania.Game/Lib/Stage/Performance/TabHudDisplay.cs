using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using TabHud = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.TabHud;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Compact Tab-mode HUD renderer (HPA-509), styled after the skin's neon panel
    /// language: a title panel and a SCORE panel on top, combo + judgement above the
    /// strip hit marker, a segmented LIFE gauge, a thin progress rail and a bottom
    /// stats panel. Presentation only — every value arrives via
    /// <see cref="PerformanceFrameState"/>; the level-weighted game skill reuses the shared
    /// <see cref="SongScore.CalculateGameSkill"/> formula on the same chart values
    /// SkillPanelDisplay draws. Colors come from the theme-resolved
    /// <see cref="SkinPalette"/>; panels use the skin's nine-slice
    /// <see cref="TabModeArt.Panel"/> when present. Fonts are built once and released on dispose;
    /// the white-pixel primitive is the stage's shared fallback texture, borrowed
    /// and never disposed here. When acquisition fails <see cref="IsReady"/> stays
    /// false and the stage rolls the strip back to a consistent Lanes fallback.
    /// </summary>
    public class TabHudDisplay : IDisposable
    {
        // Upper-case judgement words in the skin's display caps, built once from the
        // shared popup table so the Tab HUD never allocates a word per judgement.
        private static readonly Dictionary<JudgementType, string> JudgementWords = BuildJudgementWords();

        private readonly SongChart? _chart;
        private readonly string _title;
        private readonly string _artist;
        private readonly Texture2D? _whiteTexture;
        private readonly Action<SpriteBatch?, Rectangle, Color, float>? _fillRectangle;
        private readonly Action<SpriteBatch?, Rectangle, int, Color, Color>? _drawChamfered;
        private readonly TabModeArt _art;
        private IFont? _comboFont;
        private IFont? _scoreFont;
        private IFont? _titleFont;
        private IFont? _artistFont;
        private IFont? _valueFont;
        private IFont? _captionFont;
        private IFont? _monoFont;
        private bool _resourcesReady;
        private bool _disposed;

        // Newest-wins judgement popup slot (HPA-509): each judgement replaces the
        // previous popup — no queue/stack — reusing JudgementTextPopup's own
        // fade/rise/expiry. The fixed fast/slow line rides above it.
        private JudgementTextPopup? _popup;
        private Color _popupColor;
        private string? _popupTimingText;
        private bool _popupTimingIsSlow;
        private readonly ILogger<TabHudDisplay>? _logger;

        // Combo milestone (HPA-724): this display alone owns the remembered
        // previous combo and the ring timer. NotifyCombo consumes the post-rules
        // value (decrease → cancel, a positive 100-crossing → trigger, always
        // store); Update advances the timer; DrawCombo renders from the flag —
        // no draw-time milestone detection, no MaxCombo, no second counter.
        private int _milestonePreviousCombo;
        private bool _milestoneActive;
        private double _milestoneElapsed;

        // Per-lane key flash slots (HPA-509): one timer+color per lane, overwritten by
        // manual input / judged hits (lane color) / Miss (danger) — never a queue.
        // Each lane lights the key cap its strip label sits in.
        private readonly float[] _flashTimers = new float[PerformanceUILayout.LaneCount];
        private readonly Color[] _flashColors = new Color[PerformanceUILayout.LaneCount];
        private readonly Rectangle[] _keyCapsByLane = new Rectangle[PerformanceUILayout.LaneCount];

        // Per-frame string caches (HPA-509 review): rebuilt only when the underlying
        // value changes — the same convention ScoreDisplay and ComboDisplay use.
        private int _lastScore = -1;
        private string _cachedScoreText = string.Empty;
        private float _cachedScoreWidth;
        private string? _cachedTitle;
        private string? _cachedArtist;
        private int _lastCombo = -1;
        private string _cachedComboText = string.Empty;
        private Vector2 _cachedComboSize;
        private int _lastElapsedSec = -1;
        private int _lastTotalSec = -1;
        private string _cachedTimeText = string.Empty;
        private Vector2 _cachedTimeSize;
        private string[]? _cachedStatLabels;
        private (int, int, int, int, int, int, int, int, double, double)? _lastStatsKey;
        private readonly string[] _cachedStatValues = new string[9];
        private string? _cachedTimingText;
        private Vector2 _cachedTimingSize;

        // Chart position panel (HPA-773): fitted rows cached per distinct
        // ChartPosition. The initialized flag forces the very first draw to build
        // the cache even when Position is null — null == null would otherwise skip
        // the key comparison and leave the panel empty until a chart binds.
        private bool _positionPanelInitialized;
        private ChartPosition? _cachedPositionKey;
        private string _cachedBpmText = string.Empty;
        private string _cachedMeasureText = string.Empty;
        private string? _cachedSpeedText;

        public TabHudDisplay(GraphicsDevice graphicsDevice, SongChart? chart, string? title, string? artist,
            Texture2D? whiteTexture = null, SkinPalette? palette = null, TabModeArt? art = null,
            ILogger<TabHudDisplay>? logger = null)
            : this(chart, title, artist, whiteTexture, palette, art, logger,
                FontFactory(graphicsDevice),
                // The lambdas run only when a white texture exists, and the
                // Draw/DrawKeyFlashes guards keep a null batch off the seam then
                // (MonoGame's draw call is non-nullable; the '!' records that).
                whiteTexture == null ? null : (batch, rect, color, depth) =>
                    batch!.Draw(whiteTexture, rect, null, color, 0f, Vector2.Zero, SpriteEffects.None, depth),
                whiteTexture == null ? null : (batch, rect, chamfer, fill, border) =>
                    ChamferedBox.Draw(batch!, whiteTexture, rect, chamfer, fill, border, TabHud.DepthPanel, TabHud.DepthPanelBorder))
        {
        }

        internal TabHudDisplay(SongChart? chart, string? title, string? artist,
            Texture2D? whiteTexture, SkinPalette? palette, TabModeArt? art,
            ILogger<TabHudDisplay>? logger, Func<string, int, IFont>? createFont,
            Action<SpriteBatch?, Rectangle, Color, float>? fillRectangle,
            Action<SpriteBatch?, Rectangle, int, Color, Color>? drawChamfered)
        {
            _chart = chart;
            _title = title ?? string.Empty;
            _artist = artist ?? string.Empty;
            _whiteTexture = whiteTexture;
            _fillRectangle = fillRectangle;
            _drawChamfered = drawChamfered;
            _logger = logger;
            Palette = palette ?? SkinPalette.Default;
            _art = art ?? TabModeArt.None;

            // Lane→key-cap anchors for the flash slots; all ten primary labels map
            // one-to-one onto lanes 0-9 (verified by test), so a plain array suffices.
            foreach (var anchor in NotationStripLayout.GetKeyColumnLabels())
            {
                if (anchor.Lane >= 0 && anchor.Lane < _keyCapsByLane.Length)
                    _keyCapsByLane[anchor.Lane] = NotationStripLayout.GetKeyCapRect(anchor);
            }

            if (createFont != null) AcquireDrawResources(createFont);
        }

        private static Func<string, int, IFont> FontFactory(GraphicsDevice device)
        {
            ArgumentNullException.ThrowIfNull(device);
            return (family, size) => ManagedFont.CreateFont(device, family, size);
        }

        /// <summary>Theme-resolved colors shared with the notation strip.</summary>
        public SkinPalette Palette { get; }

        /// <summary>
        /// True once every draw resource (fonts + the shared white pixel) is held
        /// and the display has not been disposed. The stage keys its single
        /// Tab-HUD/Lanes decision on this flag — a HUD that failed to load falls
        /// back to the normal Lanes display (HPA-509 review).
        /// </summary>
        public bool IsReady => _resourcesReady && !_disposed;

        private bool HasDrawResources =>
            _fillRectangle != null && _drawChamfered != null
            && _comboFont != null && _scoreFont != null && _valueFont != null
            && _captionFont != null && _monoFont != null
            && _titleFont != null && _artistFont != null;

        [ExcludeFromCodeCoverage]
        private void AcquireDrawResources(Func<string, int, IFont> createFont)
        {
            try
            {
                _comboFont = createFont(TabHud.DisplayFontFamily, TabHud.ComboFontSizePt);
                _scoreFont = createFont(TabHud.DisplayFontFamily, TabHud.ScoreFontSizePt);
                _valueFont = createFont(TabHud.DisplayFontFamily, TabHud.ValueFontSizePt);
                _captionFont = createFont(TabHud.DisplayFontFamily, TabHud.CaptionFontSizePt);
                _monoFont = createFont(TabHud.MonoFontFamily, TabHud.MonoFontSizePt);

                // The display/mono faces bake only a cmap subset: the title/artist
                // keep them solely when the actual acquired font covers the whole
                // string, otherwise the candidate is released and the CJK-capable
                // serif takes over (its own default glyph still marks text even it
                // cannot render).
                _titleFont = createFont(TabHud.DisplayFontFamily, TabHud.TitleFontSizePt);
                if (!DisplayText.CanRender(_titleFont, _title))
                {
                    ReleaseAcquiredFont(ref _titleFont);
                    _titleFont = createFont(TabHud.SerifFontFamily, TabHud.SerifTitleFontSizePt);
                }
                _artistFont = createFont(TabHud.MonoFontFamily, TabHud.MonoFontSizePt);
                if (!DisplayText.CanRender(_artistFont, _artist))
                {
                    ReleaseAcquiredFont(ref _artistFont);
                    _artistFont = createFont(TabHud.SerifFontFamily, TabHud.SerifSmallFontSizePt);
                }

                _resourcesReady = HasDrawResources;
            }
            catch (Exception ex)
            {
                // Log (Error, Release-visible through the Console-backed stage
                // logger) and let the stage fall back to the Lanes HUD (IsReady
                // stays false). The original exception is preserved; direct font
                // creation never goes through ResourceManager, so this is not
                // reported by OnResourceLoadFailed.
                try { _logger?.LogError(ex, "TabHudDisplay: failed to acquire fonts"); }
                catch
                {
                    try { Dispose(true); }
                    catch { }
                    throw;
                }
                Dispose(true);
            }
        }

        /// <summary>
        /// Releases a coverage-rejected candidate during acquisition. The field
        /// is cleared before disposing so a throwing Dispose cannot leave a
        /// disposed font referenced (and re-disposed by <see cref="Dispose(bool)"/>).
        /// </summary>
        private static void ReleaseAcquiredFont(ref IFont? font)
        {
            var rejected = font;
            font = null;
            rejected?.Dispose();
        }

        /// <summary>
        /// Draw the whole Tab HUD from the given snapshot. Skipped entirely when
        /// resources failed to acquire.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public void Draw(SpriteBatch? spriteBatch, in PerformanceFrameState state, bool hideCombo)
        {
            // A null batch is allowed through when no white texture exists (the
            // headless seam draws fonts and rectangles with it); with a white
            // texture the installed lambdas need a real batch, so the draw skips.
            if (_disposed || (spriteBatch == null && _whiteTexture != null) || !HasDrawResources)
                return;

            DrawHeader(spriteBatch, state.Score);
            DrawPositionPanel(spriteBatch, state);
            DrawCombo(spriteBatch, state, hideCombo);
            DrawTransientFeedback(spriteBatch);
            DrawLife(spriteBatch, state.Life);
            DrawProgress(spriteBatch, state.Progress, state.ElapsedMs, state.TotalMs);
            DrawStatsRow(spriteBatch, state);
        }

        /// <summary>
        /// Advance the popup slot and key flash decay. Called from the stage's update
        /// path next to the other presentation components.
        /// </summary>
        public void Update(double deltaTime)
        {
            if (!(deltaTime > 0))
                return;

            if (_popup != null && !_popup.Update(deltaTime))
            {
                _popup = null;
                _popupTimingText = null;
            }

            if (_milestoneActive)
            {
                // Task 2 time convention: accumulate double seconds straight
                // from the double deltaTime; the ring retires when the float
                // elapsed meets the float duration constant.
                _milestoneElapsed += deltaTime;
                if ((float)_milestoneElapsed >= PerformanceUILayout.TabHitEffects.ComboRingDurationSeconds)
                    _milestoneActive = false;
            }

            float decay = (float)deltaTime * PerformanceUILayout.Animation.FlashDecayRate;
            for (int lane = 0; lane < _flashTimers.Length; lane++)
            {
                if (_flashTimers[lane] > 0f)
                    _flashTimers[lane] = MathF.Max(0f, _flashTimers[lane] - decay);
            }
        }

        /// <summary>
        /// Feed the post-rules current combo (HPA-724): a decrease (combo reset)
        /// cancels the milestone, a positive 100-combo threshold crossing in
        /// integer-division terms triggers it, and every call stores the count
        /// as the remembered previous combo. No judgement-type branch — the
        /// milestone is independent of how the combo was gained.
        /// </summary>
        public void NotifyCombo(int combo)
        {
            combo = Math.Max(0, combo);
            if (combo < _milestonePreviousCombo)
                _milestoneActive = false;
            else if (combo / 100 > _milestonePreviousCombo / 100)
            {
                _milestoneActive = true;
                _milestoneElapsed = 0;
            }
            _milestonePreviousCombo = combo;
        }

        /// <summary>
        /// Replace the judgement popup slot (newest wins) and optionally show the
        /// per-hit fast/slow line, gated by the stage's existing timing-feedback
        /// predicate. The word comes from JudgementTextPopupManager's shared table in
        /// display caps, its color from the palette's judgement ramp; fast/slow
        /// classification uses the shared rounded ProjectDelta.
        /// </summary>
        public void NotifyJudgement(JudgementType type, bool showTiming, double deltaMs)
        {
            if (!JudgementWords.TryGetValue(type, out var word))
                return;

            // No _disposed guard: this is pure presentation state (no GPU resources)
            // and the draw paths separately skip when fonts failed to acquire.
            // Half-width centering needs a font; without one (acquisition failed) the
            // draw is skipped anyway, so fall back to the raw center x.
            float halfWidth = _valueFont != null ? _valueFont.MeasureString(word).X / 2f : 0f;
            _popup = new JudgementTextPopup(
                word,
                new Vector2(TabHud.HitFeedbackCenterX - halfWidth, TabHud.PopupWordTop),
                TabHud.PopupRiseDistance,
                type);
            _popupColor = Palette.ForJudgement(type);

            if (showTiming)
            {
                var projection = PerformanceUILayout.HitTimingFeedback.ProjectDelta(deltaMs);
                _popupTimingText = projection.Text;
                _popupTimingIsSlow = projection.IsSlow;
            }
            else
            {
                _popupTimingText = null;
            }
        }

        /// <summary>
        /// Refresh (overwrite) a lane's key flash slot — manual input or a judged hit
        /// lights the cap in its lane color, a Miss in the danger color. No queue: the
        /// newest event for a lane wins.
        /// </summary>
        public void TriggerKeyFlash(int lane, bool isMiss = false)
        {
            if (lane < 0 || lane >= _flashTimers.Length)
                return;

            _flashTimers[lane] = 1f;
            _flashColors[lane] = isMiss ? Palette.Danger : PerformanceUILayout.GetLaneColor(lane);
        }

        /// <summary>
        /// Draw the per-lane key flashes in the BASE BackToFront pass, immediately
        /// after the notation strip: depth 0.35 sits between the key-cap fill (0.38)
        /// and the cap border (0.33), so a lit cap keeps its outline and its label
        /// (0.30) on top.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public void DrawKeyFlashes(SpriteBatch? spriteBatch)
        {
            if (_disposed || (spriteBatch == null && _whiteTexture != null) || _fillRectangle == null)
                return;

            for (int lane = 0; lane < _flashTimers.Length; lane++)
            {
                float timer = _flashTimers[lane];
                if (timer <= 0f)
                    continue;

                FillRectangle(
                    spriteBatch,
                    _keyCapsByLane[lane],
                    _flashColors[lane] * (TabHud.KeyFlashAlpha * timer),
                    TabHud.DepthKeyFlash);
            }
        }

        /// <summary>
        /// Draw the newest-wins judgement word (fading/rising via the reused popup)
        /// and the fixed per-hit fast/slow line above it.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawTransientFeedback(SpriteBatch? spriteBatch)
        {
            if (_popup == null || !_popup.IsActive)
                return;

            var position = _popup.CurrentPosition;
            DrawShadowed(spriteBatch, _valueFont!, _popup.Text, position, _popupColor * _popup.Alpha);

            if (_popupTimingText != null)
            {
                if (_popupTimingText != _cachedTimingText)
                {
                    _cachedTimingSize = _monoFont!.MeasureString(_popupTimingText);
                    _cachedTimingText = _popupTimingText;
                }
                var timingColor = _popupTimingIsSlow ? Palette.Danger : Palette.Accent;
                // The line rides a fixed gap above the word's current position so
                // the popup's shortened Tab rise can never sweep through it.
                float timingTop = position.Y - _cachedTimingSize.Y - TabHud.PopupTimingGap;
                DrawShadowed(
                    spriteBatch,
                    _monoFont!,
                    _popupTimingText,
                    new Vector2(TabHud.HitFeedbackCenterX - _cachedTimingSize.X / 2f, timingTop),
                    timingColor * _popup.Alpha);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawHeader(SpriteBatch? spriteBatch, int score)
        {
            int height = TabHud.HeaderBottom - TabHud.HeaderTop;

            // Title panel: title in the display face (serif for CJK), artist below it.
            var titlePanel = new Rectangle(TabHud.HeaderLeft, TabHud.HeaderTop, TabHud.TitlePanelRight - TabHud.HeaderLeft, height);
            DrawPanel(spriteBatch, titlePanel, TabHud.PanelChamfer);
            float textMaxWidth = titlePanel.Width - 2 * TabHud.PanelPaddingX;
            _cachedTitle ??= TextHelper.TruncateToWidth(_title, textMaxWidth, _titleFont!);
            _cachedArtist ??= TextHelper.TruncateToWidth(_artist, textMaxWidth, _artistFont!);
            float textX = titlePanel.X + TabHud.PanelPaddingX;
            DrawText(
                spriteBatch,
                _titleFont!,
                _cachedTitle,
                new Vector2(textX, MathF.Round(TabHud.HeaderTitleCenterY - _titleFont!.LineSpacing / 2f)),
                Palette.TextPrimary);
            DrawText(
                spriteBatch,
                _artistFont!,
                _cachedArtist,
                new Vector2(textX, MathF.Round(TabHud.HeaderArtistCenterY - _artistFont!.LineSpacing / 2f)),
                Palette.TextSecondary);

            // SCORE panel: caption pill on the left, zero-padded digits right-aligned
            // like the Lanes score counter.
            var scorePanel = new Rectangle(TabHud.ScorePanelLeft, TabHud.HeaderTop, TabHud.HeaderRight - TabHud.ScorePanelLeft, height);
            DrawPanel(spriteBatch, scorePanel, TabHud.PanelChamfer);
            int captionRight = DrawCaption(spriteBatch, "SCORE", scorePanel.X + TabHud.PanelPaddingX, scorePanel.Center.Y, alignRight: false);

            if (score != _lastScore)
            {
                _cachedScoreText = Math.Max(0, score).ToString("D" + TabHud.ScoreDigits, CultureInfo.InvariantCulture);
                _cachedScoreWidth = _scoreFont!.MeasureString(_cachedScoreText).X;
                _lastScore = score;
            }
            // Right-aligned, but never closer than ScoreCaptionGap to the caption pill.
            var scorePosition = new Vector2(
                MathF.Max(captionRight + TabHud.ScoreCaptionGap, scorePanel.Right - TabHud.PanelPaddingX - _cachedScoreWidth),
                scorePanel.Center.Y - _scoreFont!.LineSpacing / 2f);
            DrawGlowing(spriteBatch, _scoreFont!, _cachedScoreText, scorePosition, Palette.TextPrimary);
        }

        [ExcludeFromCodeCoverage]
        private void DrawPositionPanel(SpriteBatch? spriteBatch, in PerformanceFrameState state)
        {
            var panel = new Rectangle(
                TabHud.PositionPanelLeft,
                TabHud.PositionPanelTop,
                TabHud.PositionPanelRight - TabHud.PositionPanelLeft,
                TabHud.PositionPanelBottom - TabHud.PositionPanelTop);
            DrawPanel(spriteBatch, panel, TabHud.PanelChamfer);

            if (!_positionPanelInitialized || state.Position != _cachedPositionKey)
            {
                var text = FormatPositionPanel(state.Position);
                float maxWidth = panel.Width - 2 * TabHud.PanelPaddingX;
                _cachedBpmText = TextHelper.TruncateToWidth(text.BpmLine, maxWidth, _valueFont!);
                _cachedMeasureText = TextHelper.TruncateToWidth(text.MeasureLine, maxWidth, _monoFont!);
                _cachedSpeedText = text.SpeedLine == null
                    ? null
                    : TextHelper.TruncateToWidth(text.SpeedLine, maxWidth, _monoFont!);
                _cachedPositionKey = state.Position;
                _positionPanelInitialized = true;
            }

            // BPM and MEASURE anchor to the panel top; the subline anchors to the
            // panel bottom so its reserved slot never shifts between unity and
            // non-unity speeds.
            float textX = panel.X + TabHud.PanelPaddingX;
            float bpmY = panel.Y + TabHud.PositionPanelInsetY;
            float measureY = bpmY + _valueFont!.LineSpacing + TabHud.PositionRowGap;
            float speedY = panel.Bottom - TabHud.PositionPanelInsetY - _monoFont!.LineSpacing;
            DrawText(spriteBatch, _valueFont!, _cachedBpmText, new Vector2(textX, bpmY), Palette.TextPrimary);
            DrawText(spriteBatch, _monoFont!, _cachedMeasureText, new Vector2(textX, measureY), Palette.TextSecondary);
            if (_cachedSpeedText != null)
                DrawText(spriteBatch, _monoFont!, _cachedSpeedText, new Vector2(textX, speedY), Palette.Accent);
        }

        [ExcludeFromCodeCoverage]
        private void DrawCombo(SpriteBatch? spriteBatch, in PerformanceFrameState state, bool hideCombo)
        {
            // Same gate as the Lanes combo draw: ShowCombo=false hides it entirely.
            if (hideCombo || state.Combo <= 0)
                return;

            if (state.Combo != _lastCombo)
            {
                _cachedComboText = state.Combo.ToString(CultureInfo.InvariantCulture);
                _cachedComboSize = _comboFont!.MeasureString(_cachedComboText);
                _lastCombo = state.Combo;
            }
            Vector2 position = new(
                TabHud.HitFeedbackCenterX - _cachedComboSize.X / 2f,
                TabHud.HitFeedbackTop);

            // Gold number and optional ring only while the milestone timer runs;
            // a missing ring texture skips just the ring.
            bool milestone = _milestoneActive;
            if (milestone)
                DrawComboRing(spriteBatch, position);

            DrawGlowing(
                spriteBatch,
                _comboFont!,
                _cachedComboText,
                position,
                milestone ? Palette.Perfect : Palette.TextPrimary,
                milestone ? Palette.Perfect : null);

            const string caption = "COMBO";
            float captionWidth = _captionFont!.MeasureString(caption).X;
            DrawShadowed(
                spriteBatch,
                _captionFont!,
                caption,
                new Vector2(TabHud.HitFeedbackCenterX - captionWidth / 2f, position.Y + _cachedComboSize.Y + TabHud.ComboCaptionGap),
                Palette.Accent);
        }

        [ExcludeFromCodeCoverage]
        private void DrawLife(SpriteBatch? spriteBatch, float life)
        {
            int height = TabHud.LifeBottom - TabHud.LifeTop;
            DrawCaption(spriteBatch, "LIFE", TabHud.LifeLabelRight, TabHud.LifeTop + height / 2, alignRight: true);

            // Segmented gauge in a small chamfered frame; each segment's color follows
            // its position (danger quarter red→amber, then accent→success) and only the
            // segments under the current life are lit — the last one partially.
            var frame = new Rectangle(TabHud.LifeLeft, TabHud.LifeTop, TabHud.LifeRight - TabHud.LifeLeft, height);
            DrawPanel(spriteBatch, frame, TabHud.CaptionChamfer);

            var inner = new Rectangle(
                frame.X + TabHud.LifeInset,
                frame.Y + TabHud.LifeInset,
                frame.Width - 2 * TabHud.LifeInset,
                frame.Height - 2 * TabHud.LifeInset);
            int count = TabHud.LifeSegmentCount;
            float segmentWidth = (inner.Width - (count - 1) * TabHud.LifeSegmentGap) / (float)count;
            float lit = Clamp01(life) * count;
            for (int i = 0; i < count; i++)
            {
                int x = inner.X + (int)MathF.Round(i * (segmentWidth + TabHud.LifeSegmentGap));
                int width = (int)MathF.Round(segmentWidth);
                Color color = Palette.GaugeSegment((i + 0.5f) / count);
                FillRectangle(spriteBatch, new Rectangle(x, inner.Y, width, inner.Height), color * TabHud.LifeUnlitAlpha, TabHud.DepthBarBack);

                float fill = Math.Clamp(lit - i, 0f, 1f);
                if (fill > 0f)
                {
                    FillRectangle(
                        spriteBatch,
                        new Rectangle(x, inner.Y, Math.Max(1, (int)(width * fill)), inner.Height),
                        color,
                        TabHud.DepthBarFill);
                }
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawProgress(SpriteBatch? spriteBatch, float progress, double elapsedMs, double totalMs)
        {
            // FormatDuration throws on NaN/overflow, so non-finite or absurd
            // millisecond inputs (e.g. a chart with a degenerate BPM) collapse to
            // zero first; elapsed is then clamped to the chart total so the header
            // can never read past the song's end (HPA-509 review).
            double totalSec = ToSafeSeconds(totalMs);
            int eSec = (int)Math.Min(ToSafeSeconds(elapsedMs), totalSec);
            int tSec = (int)totalSec;
            if (eSec != _lastElapsedSec || tSec != _lastTotalSec)
            {
                _cachedTimeText =
                    SongStatusPanel.FormatDuration(eSec) +
                    " / " +
                    SongStatusPanel.FormatDuration(tSec);
                _cachedTimeSize = _monoFont!.MeasureString(_cachedTimeText);
                _lastElapsedSec = eSec;
                _lastTotalSec = tSec;
            }
            // Right-aligned so the rail's fixed left edge can never shift with the
            // text width.
            float centerY = (TabHud.ProgressTop + TabHud.ProgressBottom) / 2f;
            Vector2 timePosition = new(
                TabHud.ProgressBarLeft - TabHud.ProgressBarGap - _cachedTimeSize.X,
                centerY - _cachedTimeSize.Y / 2f);
            DrawShadowed(spriteBatch, _monoFont!, _cachedTimeText, timePosition, Palette.TextSecondary);

            // Thin rail fixed at ProgressBarLeft with a bright head at the fill end.
            var track = new Rectangle(
                TabHud.ProgressBarLeft,
                (int)(centerY - TabHud.ProgressBarHeight / 2f),
                Math.Max(0, TabHud.ProgressRight - TabHud.ProgressBarLeft),
                TabHud.ProgressBarHeight);
            FillRectangle(spriteBatch, track, Palette.TextFaint * TabHud.ProgressTrackAlpha, TabHud.DepthBarBack);

            float clamped = Clamp01(progress);
            if (clamped > 0f && track.Width > 0)
            {
                int fillWidth = (int)(track.Width * clamped);
                FillRectangle(spriteBatch, new Rectangle(track.X, track.Y, fillWidth, track.Height), Palette.Accent, TabHud.DepthBarFill);
                FillRectangle(
                    spriteBatch,
                    new Rectangle(track.X + fillWidth - 2, track.Y - 3, 2, track.Height + 6),
                    Palette.TextPrimary,
                    TabHud.DepthText);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawStatsRow(SpriteBatch? spriteBatch, in PerformanceFrameState state)
        {
            // Level-weighted game skill: same shared formula and same chart values
            // SkillPanelDisplay.Draw uses — no new skill formula here.
            double gameSkill = SongScore.CalculateGameSkill(
                state.Achievement,
                _chart?.DrumLevel ?? 0,
                _chart?.DrumLevelDec ?? 0);

            var panel = new Rectangle(TabHud.StatsLeft, TabHud.StatsTop, TabHud.StatsRight - TabHud.StatsLeft, TabHud.StatsBottom - TabHud.StatsTop);
            DrawPanel(spriteBatch, panel, TabHud.PanelChamfer);

            // Fast/Slow totals are always visible, independent of the per-hit timing
            // preference. Trim the legacy 4-wide judgement
            // padding so every value's left edge aligns with its label.
            float tileWidth = panel.Width / (float)_cachedStatValues.Length;
            float textMaxWidth = tileWidth - 2 * TabHud.StatsTilePadX;
            var statsKey = (state.PerfectCount, state.GreatCount, state.GoodCount, state.PoorCount,
                state.MissCount, state.MaxCombo, state.FastCount, state.SlowCount,
                state.Achievement, gameSkill);
            if (statsKey != _lastStatsKey)
            {
                // Values get the same tile-width bound as labels — a four-digit
                // FAST/SLOW pair would otherwise bleed into ACHIEVE (PR #203 review).
                _cachedStatValues[0] = TextHelper.TruncateToWidth(SkillPanelDisplay.FormatJudgementCount(state.PerfectCount).Trim(), textMaxWidth, _valueFont!);
                _cachedStatValues[1] = TextHelper.TruncateToWidth(SkillPanelDisplay.FormatJudgementCount(state.GreatCount).Trim(), textMaxWidth, _valueFont!);
                _cachedStatValues[2] = TextHelper.TruncateToWidth(SkillPanelDisplay.FormatJudgementCount(state.GoodCount).Trim(), textMaxWidth, _valueFont!);
                _cachedStatValues[3] = TextHelper.TruncateToWidth(SkillPanelDisplay.FormatJudgementCount(state.PoorCount).Trim(), textMaxWidth, _valueFont!);
                _cachedStatValues[4] = TextHelper.TruncateToWidth(SkillPanelDisplay.FormatJudgementCount(state.MissCount).Trim(), textMaxWidth, _valueFont!);
                _cachedStatValues[5] = TextHelper.TruncateToWidth(state.MaxCombo.ToString(CultureInfo.InvariantCulture), textMaxWidth, _valueFont!);
                _cachedStatValues[6] = TextHelper.TruncateToWidth($"{state.FastCount.ToString(CultureInfo.InvariantCulture)}/{state.SlowCount.ToString(CultureInfo.InvariantCulture)}", textMaxWidth, _valueFont!);
                _cachedStatValues[7] = TextHelper.TruncateToWidth(SkillPanelDisplay.FormatSkillText(state.Achievement).Trim() + "%", textMaxWidth, _valueFont!);
                _cachedStatValues[8] = TextHelper.TruncateToWidth(SkillPanelDisplay.FormatSkillText(gameSkill).Trim(), textMaxWidth, _valueFont!);
                _lastStatsKey = statsKey;
            }

            // The label strings and tile width are both fixed, so the truncation is
            // computed once and reused every frame.
            _cachedStatLabels ??= BuildStatLabels(textMaxWidth);
            float labelY = panel.Y + TabHud.StatsLabelInsetY;
            float valueY = labelY + _monoFont!.LineSpacing + TabHud.StatsValueGap;
            for (int i = 0; i < _cachedStatValues.Length; i++)
            {
                float x = panel.X + i * tileWidth;
                if (i > 0)
                {
                    FillRectangle(
                        spriteBatch,
                        new Rectangle((int)x, panel.Y + TabHud.StatsDividerInsetY, 1, panel.Height - 2 * TabHud.StatsDividerInsetY),
                        Palette.TextFaint * TabHud.StatsDividerAlpha,
                        TabHud.DepthPanelBorder);
                }

                float textX = x + TabHud.StatsTilePadX;
                DrawText(spriteBatch, _monoFont!, _cachedStatLabels[i], new Vector2(textX, labelY), StatLabelColor(i));
                DrawText(spriteBatch, _valueFont!, _cachedStatValues[i], new Vector2(textX, valueY), i == 8 ? Palette.Accent : Palette.TextPrimary);
            }
        }

        // Judgement tiles carry the judgement ramp (as the result ledger does);
        // the remaining tiles read on the secondary text step.
        private Color StatLabelColor(int tile) => tile switch
        {
            0 => Palette.Perfect,
            1 => Palette.Great,
            2 => Palette.Good,
            3 => Palette.Poor,
            4 => Palette.Miss,
            _ => Palette.TextSecondary,
        };

        [ExcludeFromCodeCoverage]
        private string[] BuildStatLabels(float maxWidth)
        {
            // Constrain every label inside its own tile: an unconstrained long
            // label bleeds into the next tile. The five judgement captions come
            // from the shared uppercase JudgementWords in explicit enum order —
            // never dictionary iteration (HPA-736).
            return new[]
            {
                TextHelper.TruncateToWidth(JudgementWords[JudgementType.Perfect], maxWidth, _monoFont!),
                TextHelper.TruncateToWidth(JudgementWords[JudgementType.Great], maxWidth, _monoFont!),
                TextHelper.TruncateToWidth(JudgementWords[JudgementType.Good], maxWidth, _monoFont!),
                TextHelper.TruncateToWidth(JudgementWords[JudgementType.Poor], maxWidth, _monoFont!),
                TextHelper.TruncateToWidth(JudgementWords[JudgementType.Miss], maxWidth, _monoFont!),
                TextHelper.TruncateToWidth("MAX COMBO", maxWidth, _monoFont!),
                TextHelper.TruncateToWidth("FAST/SLOW", maxWidth, _monoFont!),
                TextHelper.TruncateToWidth("ACHIEVE", maxWidth, _monoFont!),
                TextHelper.TruncateToWidth("SKILL", maxWidth, _monoFont!),
            };
        }

        /// <summary>
        /// Caption pill (SCORE / LIFE): accent-outlined chamfered tag with the caption
        /// in the display face, anchored at <paramref name="x"/> (its left edge, or its
        /// right edge when <paramref name="alignRight"/>), centered on <paramref name="centerY"/>.
        /// The fill is opaque so a bright backdrop never shows through the caption.
        /// Returns the pill's right edge.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private int DrawCaption(SpriteBatch? spriteBatch, string text, int x, int centerY, bool alignRight)
        {
            var size = _captionFont!.MeasureString(text);
            int width = (int)MathF.Ceiling(size.X) + 2 * TabHud.CaptionPadX;
            var pill = new Rectangle(
                alignRight ? x - width : x,
                centerY - TabHud.CaptionHeight / 2,
                width,
                TabHud.CaptionHeight);
            DrawChamfered(spriteBatch, pill, TabHud.CaptionChamfer, Palette.KeyColumn, Palette.Accent);
            DrawText(
                spriteBatch,
                _captionFont!,
                text,
                new Vector2(pill.X + TabHud.CaptionPadX, MathF.Round(centerY - _captionFont!.LineSpacing / 2f)),
                Palette.TextPrimary);
            return pill.Right;
        }

        [ExcludeFromCodeCoverage]
        private void DrawPanel(SpriteBatch? spriteBatch, Rectangle rect, int chamfer)
        {
            var panel = _art.Panel?.Texture;
            if (panel == null)
            {
                DrawChamfered(spriteBatch, rect, chamfer, Palette.Panel, Palette.Accent * TabHud.PanelBorderAlpha);
                return;
            }

            // Skin panel art: the border and glow are baked, so the whole plate sits
            // on the panel plane.
            Span<Rectangle> sources = stackalloc Rectangle[9];
            Span<Rectangle> destinations = stackalloc Rectangle[9];
            TabModeArt.GetNineSlice(rect, panel.Width, panel.Height, TabHud.PanelArtCorner, sources, destinations);
            // MonoGame's SpriteBatch.Draw is non-nullable; the ! is a localized capture.
            // Panel art does not by itself prove a batch exists (headless stages run with
            // TabModeArt.None); pre-task behavior kept.
            var panelBatch = spriteBatch!;
            for (int i = 0; i < 9; i++)
            {
                if (destinations[i].Width > 0 && destinations[i].Height > 0)
                    panelBatch.Draw(panel, destinations[i], sources[i], Color.White, 0f, Vector2.Zero, SpriteEffects.None, TabHud.DepthPanel);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawChamfered(SpriteBatch? spriteBatch, Rectangle r, int c, Color fill, Color border)
        {
            _drawChamfered?.Invoke(spriteBatch, r, c, fill, border);
        }

        [ExcludeFromCodeCoverage]
        private static void DrawText(SpriteBatch? spriteBatch, IFont font, string text, Vector2 position, Color color)
        {
            // IFont.DrawString's contract is non-nullable; the pre-task behavior
            // handed it the possibly-null batch unchanged (its null path is its own).
            var batch = spriteBatch!;
            font.DrawString(batch, text, position, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, TabHud.DepthText);
        }

        /// <summary>
        /// Big digits (score, combo) with a soft accent glow: four faint accent copies
        /// offset around the text on the shadow plane, then the text itself. The combo
        /// milestone passes <paramref name="glowColor"/> to gild the glow too; every
        /// other caller keeps the accent default and its draw counts.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawGlowing(SpriteBatch? spriteBatch, IFont font, string text, Vector2 position, Color color, Color? glowColor = null)
        {
            // Same non-nullable IFont contract as DrawText: capture once for the loop.
            var batch = spriteBatch!;
            Color glow = (glowColor ?? Palette.Accent) * TabHud.GlowAlpha;
            float o = TabHud.GlowOffset;
            for (int i = 0; i < 4; i++)
            {
                var offset = new Vector2(i < 2 ? (i == 0 ? -o : o) : 0f, i >= 2 ? (i == 2 ? -o : o) : 0f);
                font.DrawString(batch, text, position + offset, glow, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, TabHud.DepthTextShadow);
            }
            DrawText(spriteBatch, font, text, position, color);
        }

        /// <summary>
        /// The optional HPA-724 milestone ring centered behind the combo number,
        /// expanding <see cref="PerformanceUILayout.TabHitEffects.ComboRingStartScale"/> →
        /// end scale while fading from spawn to expiry (linear, no peak phase — the
        /// strip layers' hold-then-fade curve does not apply). Drawn through
        /// ITexture.Draw in the existing BackToFront AlphaBlend UI batch at
        /// DepthComboRing, between the bar-fill and text-shadow planes.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawComboRing(SpriteBatch? spriteBatch, Vector2 position)
        {
            if (_art.ComboRing is not ITexture ring || ring.IsDisposed)
                return;

            float duration = PerformanceUILayout.TabHitEffects.ComboRingDurationSeconds;
            double elapsed = Math.Clamp(_milestoneElapsed, 0d, (double)duration);
            float progress = (float)(elapsed / duration);
            float scale = MathHelper.Lerp(
                PerformanceUILayout.TabHitEffects.ComboRingStartScale,
                PerformanceUILayout.TabHitEffects.ComboRingEndScale,
                progress);
            float alpha = MathHelper.Lerp(
                PerformanceUILayout.TabHitEffects.StartAlpha,
                PerformanceUILayout.TabHitEffects.EndAlpha,
                progress);
            var center = new Vector2(position.X + _cachedComboSize.X / 2f, position.Y + _cachedComboSize.Y / 2f);
            // The strip's shared aspect-fit helper keeps non-square custom ring
            // textures unstretched (whole PNG fitted, centered, rounded).
            var destination = TabHitEffects.CenteredDestination(
                center,
                PerformanceUILayout.TabHitEffects.ComboRingSize,
                PerformanceUILayout.TabHitEffects.ComboRingSize,
                scale,
                (ring.Width, ring.Height));
            // MonoGame's draw call is non-nullable; the '!' records the headless seam
            // (tests drive Draw with a null batch through mock textures).
            ring.Draw(spriteBatch!, destination, null, Palette.Perfect * alpha, 0f, Vector2.Zero, SpriteEffects.None,
                PerformanceUILayout.TabHitEffects.DepthComboRing);
        }

        /// <summary>
        /// Draw Tab HUD text that floats over the BGA (combo caption, judgement,
        /// timing, progress time) with the shared shadow convention. Two explicit
        /// draw calls with their own planes replace DrawStringWithShadow — passing a
        /// depth through the shared helper shifted every legacy caller's shadow
        /// (HPA-509 review). The shadow color tracks the text's alpha so fading
        /// popups do not leave a fixed-opacity ghost.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private static void DrawShadowed(
            SpriteBatch? spriteBatch,
            IFont font,
            string text,
            Vector2 position,
            Color color)
        {
            // Same non-nullable IFont contract as DrawText.
            var batch = spriteBatch!;
            Color shadow = PerformanceUILayout.Visual.StandardShadowColor * (color.A / 255f);
            font.DrawString(
                batch,
                text,
                position + PerformanceUILayout.Visual.StandardShadowOffset,
                shadow,
                0f,
                Vector2.Zero,
                Vector2.One,
                SpriteEffects.None,
                TabHud.DepthTextShadow);
            DrawText(spriteBatch, font, text, position, color);
        }

        [ExcludeFromCodeCoverage]
        private void FillRectangle(SpriteBatch? spriteBatch, Rectangle rect, Color color, float depth)
        {
            _fillRectangle?.Invoke(spriteBatch, rect, color, depth);
        }

        private static Dictionary<JudgementType, string> BuildJudgementWords()
        {
            var words = new Dictionary<JudgementType, string>();
            foreach (var (type, text) in JudgementTextPopupManager.JudgementTexts)
                words[type] = text.ToUpperInvariant();
            return words;
        }

        /// <summary>Formatted Tab HUD position panel rows (HPA-773).</summary>
        internal readonly record struct PositionPanelText(string BpmLine, string MeasureLine, string? SpeedLine);

        /// <summary>
        /// Pure formatter for the Tab HUD position panel (HPA-773): effective BPM in
        /// invariant "0.###", the one-based measure over the chart total, and the
        /// chart-BPM/speed subline only at non-unity speed (PlaySpeedRange.Format).
        /// A null chart position (no chart bound yet) yields placeholder dashes.
        /// </summary>
        internal static PositionPanelText FormatPositionPanel(ChartPosition? position)
        {
            if (position is not ChartPosition value)
                return new PositionPanelText("BPM --", "MEASURE --", null);

            string? speedLine = value.PlaySpeedPercent == PlaySpeedRange.Default
                ? null
                : $"Chart {value.ChartBpm.ToString("0.###", CultureInfo.InvariantCulture)} | {PlaySpeedRange.Format(value.PlaySpeedPercent)}";
            return new PositionPanelText(
                "BPM " + value.EffectiveBpm.ToString("0.###", CultureInfo.InvariantCulture),
                $"MEASURE {value.Measure.ToString(CultureInfo.InvariantCulture)} / {value.TotalMeasures.ToString(CultureInfo.InvariantCulture)}",
                speedLine);
        }

        /// <summary>
        /// Milliseconds → bounded seconds for <see cref="SongStatusPanel.FormatDuration"/>:
        /// non-finite inputs return 0 and the result is clamped well below
        /// TimeSpan.FromSeconds' range so a degenerate chart can never throw.
        /// </summary>
        internal static double ToSafeSeconds(double ms)
        {
            if (!double.IsFinite(ms))
                return 0.0;
            return Math.Clamp(ms / 1000.0, 0.0, 359999.0);
        }

        internal static float Clamp01(float value)
        {
            // The stage already clamps progress; guard anyway so a NaN (e.g. a
            // zero-duration chart) can never become a garbage fill width.
            if (!float.IsFinite(value))
                return 0f;
            return Math.Clamp(value, 0f, 1f);
        }

        // HPA-509 test accessors: flash slots and the popup slot are plain state
        // (no GPU involvement), so tests observe them directly.
        internal JudgementTextPopup? PopupForTesting => _popup;
        internal Color PopupColorForTesting => _popupColor;
        internal (string? Text, bool IsSlow) PopupTimingForTesting => (_popupTimingText, _popupTimingIsSlow);
        internal IReadOnlyList<float> FlashTimersForTesting => _flashTimers;
        internal IReadOnlyList<Color> FlashColorsForTesting => _flashColors;
        internal IReadOnlyList<Rectangle> KeyCapsByLaneForTesting => _keyCapsByLane;

        // HPA-724 test accessors: the milestone state is plain state (no GPU),
        // so tests observe it directly.
        internal bool MilestoneActiveForTesting => _milestoneActive;
        internal double MilestoneElapsedForTesting => _milestoneElapsed;
        internal int MilestonePreviousComboForTesting => _milestonePreviousCombo;

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;

            _disposed = true;
            _resourcesReady = false;
            if (disposing)
            {
                Exception? firstFailure = null;
                void Release(IFont? font)
                {
                    try { font?.Dispose(); }
                    catch (Exception ex) { firstFailure ??= ex; }
                }
                Release(_comboFont);
                _comboFont = null;
                Release(_scoreFont);
                _scoreFont = null;
                Release(_titleFont);
                _titleFont = null;
                Release(_artistFont);
                _artistFont = null;
                Release(_valueFont);
                _valueFont = null;
                Release(_captionFont);
                _captionFont = null;
                Release(_monoFont);
                _monoFont = null;
                // _whiteTexture belongs to the stage (the shared fallback pixel) —
                // this class borrows it and must not dispose it.
                if (firstFailure != null) ExceptionDispatchInfo.Capture(firstFailure).Throw();
            }
        }
    }
}
