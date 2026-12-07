using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Renders the left-side performance status panel: difficulty level,
    /// current skill percentage, and (optionally) the MAX badge sprite.
    /// </summary>
    public class SkillPanelDisplay : IDisposable, ILanesSkillPanel
    {
        #region Private Fields

        private readonly GraphicsDevice _graphicsDevice;
        private readonly SongChart? _chart;
        private readonly string? _difficultyLabel;
        private IFont? _font;
        private ITexture? _maxBadgeTexture;
        private ITexture? _smallRateNumbersTexture;
        private ITexture? _largeRateNumbersTexture;
        private ITexture? _levelNumbersTexture;
        private ITexture? _ratePercentTexture;
        private ITexture? _difficultyPanelTexture;
        private bool _disposed;

        #endregion

        #region Constructor

        public SkillPanelDisplay(IResourceManager resourceManager, GraphicsDevice graphicsDevice, SongChart? chart, string? difficultyLabel = null)
        {
            if (resourceManager == null) throw new ArgumentNullException(nameof(resourceManager));
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _chart = chart;
            // The per-level badge name (BASIC/ADVANCED/EXTREME/...) lives on the song-select slot
            // — SongListNode.DifficultyLabels[index], a slot-keyed string[5] — not on the chart
            // entity. SongChart.DifficultyLabels is a *different*, instrument-keyed dict that is
            // [NotMapped], so it is not the source here. The caller (PerformanceStage) reads the
            // slot label and supplies it; see CreateSongNodeFromDatabaseEntities for how it is
            // recovered from SET.def.
            //
            // A slot label is only authoritative when it names a real badge tier. For a
            // single-chart song, SongListNode.CreateSongNode fills the slot with a synthetic
            // display string ("DRUMS Lv.36") that GetDifficultyPanelSourceRect never matches,
            // silently falling through to the default DTX cell. In that case prefer the chart's
            // persisted DifficultyLabel (the authentic SET.def label), which selects the right cell.
            _difficultyLabel = ResolveBadgeLabel(difficultyLabel, chart?.DifficultyLabel);

            try
            {
                _font = ManagedFont.CreateFont(_graphicsDevice, "NotoSerifJP", 24, FontStyle.Bold);
            }
            catch (Exception)
            {
                _font = null;
            }

            _maxBadgeTexture = TryLoadTexture(resourceManager, TexturePath.SkillMax, "skill max badge");

            _smallRateNumbersTexture = TryLoadTexture(resourceManager, TexturePath.RateNumbersSmall, "small rate numbers");
            _largeRateNumbersTexture = TryLoadTexture(resourceManager, TexturePath.RateNumbersLarge, "large rate numbers");
            _levelNumbersTexture = TryLoadTexture(resourceManager, TexturePath.LevelNumbers, "level numbers");
            _ratePercentTexture = TryLoadTexture(resourceManager, TexturePath.RatePercent, "rate percent");
            _difficultyPanelTexture = TryLoadTexture(resourceManager, TexturePath.PerformanceDifficultyPanel, "difficulty badge");
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Update the panel state. No animation yet.
        /// </summary>
        /// <param name="deltaTime">Time elapsed since last update</param>
        public void Update(double deltaTime) { /* no animation yet */ }

        /// <summary>
        /// Draw the skill panel contents.
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        [ExcludeFromCodeCoverage]
        public void Draw(SpriteBatch spriteBatch, in PerformanceFrameState state)
        {
            if (_disposed || spriteBatch == null) return;

            int level = _chart?.DrumLevel ?? 0;
            int levelDec = _chart?.DrumLevelDec ?? 0;

            // Difficulty badge (7_Difficulty.png). NX draws the 60x60 cell for the chart's difficulty
            // label at (14 + n本体X, 266 + n本体Y), which equals DifficultyIcon.Bounds. The level number
            // is drawn on top of its lower band, in front of the badge at its explicit BadgeDepth,
            // so equal-depth submission order cannot hide the digits.
            if (_difficultyPanelTexture != null)
            {
                var iconBounds = PerformanceUILayout.SkillPanel.DifficultyIcon.Bounds;
                _difficultyPanelTexture.Draw(
                    spriteBatch,
                    iconBounds,
                    GetDifficultyPanelSourceRect(_difficultyLabel),
                    Color.White,
                    0f,
                    Vector2.Zero,
                    SpriteEffects.None,
                    PerformanceUILayout.SkillPanel.DifficultyIcon.BadgeDepth);
            }

            string levelText = FormatLevelText(level, levelDec);
            if (_levelNumbersTexture != null && CanRenderWithLevelTexture(levelText))
            {
                DrawLevelNumberText(spriteBatch, levelText);
            }
            else
            {
                DrawFallbackText(spriteBatch, levelText, PerformanceUILayout.SkillPanel.LevelNumber.FallbackPosition);
            }

            string skillText = FormatSkillText(state.Achievement);
            var achievementRun = PerformanceUILayout.SkillPanel.SkillPercent.GetRunDestination(skillText);
            if (_largeRateNumbersTexture != null)
            {
                DrawAchievementText(spriteBatch, skillText, achievementRun);
            }
            else
            {
                DrawFallbackText(spriteBatch, skillText, PerformanceUILayout.SkillPanel.SkillPercent.FallbackPosition);
            }

            var percentCell = PerformanceUILayout.SkillPanel.SkillPercent.GetPercentDestination();
            if (_ratePercentTexture != null)
            {
                var fit = LayoutGeometry.ComputeAspectFit(percentCell, _ratePercentTexture.Width, _ratePercentTexture.Height);
                var percentDestination = new Rectangle(
                    percentCell.Right - fit.Width,
                    percentCell.Bottom - fit.Height,
                    fit.Width,
                    fit.Height);
                _ratePercentTexture.Draw(spriteBatch, percentDestination, null, Color.White,
                    0f, Vector2.Zero, SpriteEffects.None, 0f);
            }
            else
            {
                DrawFallbackText(spriteBatch, "%", percentCell.Location.ToVector2());
            }

            // Game skill ("曲別SKILL"): the level-weighted skill value NX draws near the bottom of
            // the panel via tCalculateGameSkillFromPlayingSkill. Without this the panel's SKILL slot
            // shows no number. Reuses the large rate-number sprite, mirroring NX t大文字表示.
            string gameSkillText = FormatSkillText(SongScore.CalculateGameSkill(state.Achievement, level, levelDec));
            if (_largeRateNumbersTexture != null)
            {
                DrawLargeRateText(spriteBatch, gameSkillText, PerformanceUILayout.SkillPanel.GameSkill.NumbersPosition);
            }
            else
            {
                DrawFallbackText(spriteBatch, gameSkillText, PerformanceUILayout.SkillPanel.GameSkill.NumbersPosition);
            }

            DrawJudgementCounts(spriteBatch, state);

            if (state.IsMaxSkill && _maxBadgeTexture != null)
            {
                // Fit the badge into its own slot (aspect-fit handles custom skin sizes too).
                var maxBadgeDestination = LayoutGeometry.ComputeAspectFit(
                    PerformanceUILayout.SkillPanel.SkillPercent.MaxBadgeSlot,
                    _maxBadgeTexture.Width,
                    _maxBadgeTexture.Height);
                _maxBadgeTexture.Draw(spriteBatch, maxBadgeDestination, null, Color.White,
                    0f, Vector2.Zero, SpriteEffects.None, 0f);
            }
        }

        /// <summary>
        /// Format the difficulty level text using DTXManiaNX encoding rules.
        /// Match DTXManiaNX CScoreIni.tCalculateGameSkillFromPlayingSkill encoding:
        ///   level &gt;= 100 → displayed = level/100  (e.g. 850 → 8.50)
        ///   level &lt;  100 → displayed = level/10 + levelDec/100  (e.g. 80+50 → 8.50)
        /// </summary>
        public static string FormatLevelText(int level, int levelDec)
            => ChartLevelFormatter.Format(level, levelDec);

        /// <summary>
        /// Maps a difficulty label to its 60x60 source cell in 7_Difficulty.png (scene 7 of the
        /// default Script/difficult.dtxs). All cells share X=0; the label selects the Y offset.
        /// Unknown/empty labels fall back to the first cell ("DTX"), matching NX's default rect.
        /// </summary>
        public static Rectangle GetDifficultyPanelSourceRect(string? label)
        {
            const int cell = 60;
            int row = DifficultyTierRows.TryGetValue((label ?? string.Empty).Trim(), out var r) ? r : 0;
            return new Rectangle(0, row * cell, cell, cell);
        }

        /// <summary>
        /// Returns true when <paramref name="label"/> names a real difficulty-tier badge cell
        /// (DTX, BASIC, ADVANCED, EXTREME, ...). Synthetic song-select labels such as
        /// "DRUMS Lv.36" return false so the caller can fall back to the chart's persisted
        /// DifficultyLabel instead of rendering the default DTX cell.
        /// </summary>
        public static bool IsKnownDifficultyTier(string? label)
        {
            return !string.IsNullOrWhiteSpace(label)
                && DifficultyTierRows.ContainsKey(label.Trim());
        }

        /// <summary>
        /// Shared, case-insensitive table of authentic difficulty-tier names to their row in
        /// 7_Difficulty.png. Drives both <see cref="GetDifficultyPanelSourceRect"/> and
        /// <see cref="IsKnownDifficultyTier"/> so a label is classified consistently.
        /// </summary>
        private static readonly Dictionary<string, int> DifficultyTierRows =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["DTX"] = 0,
                ["DEBUT"] = 1,
                ["NOVICE"] = 2,
                ["REGULAR"] = 3,
                ["EXPERT"] = 4,
                ["MASTER"] = 5,
                ["BASIC"] = 6,
                ["ADVANCED"] = 7,
                ["EXTREME"] = 8,
                ["RAW"] = 9,
                ["RWS"] = 10,
                ["REAL"] = 11,
            };

        /// <summary>
        /// Chooses the label that drives the performance-stage difficulty badge. Prefers a slot
        /// label that names a real badge tier; otherwise falls back to the chart's persisted
        /// DifficultyLabel (the authentic SET.def label). Keeps the slot label when neither is a
        /// known tier so a non-empty display string is still rendered as the default DTX cell.
        /// </summary>
        private static string? ResolveBadgeLabel(string? slotLabel, string? chartLabel)
        {
            if (IsKnownDifficultyTier(slotLabel))
                return slotLabel;
            if (!string.IsNullOrWhiteSpace(chartLabel))
                return chartLabel;
            return slotLabel;
        }

        /// <summary>
        /// Format the skill percentage as a 6-character right-aligned string with two decimals.
        /// </summary>
        public static string FormatSkillText(double skill)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0,6:##0.00}", skill);
        }

        public static string FormatJudgementCount(int count)
        {
            var clamped = Math.Clamp(count, 0, 9999);
            return string.Format(CultureInfo.InvariantCulture, "{0,4:###0}", clamped);
        }

        public static string FormatJudgementPercent(int count, int total)
        {
            var percent = total <= 0
                ? 0
                : (int)Math.Round(count * 100.0 / total, MidpointRounding.AwayFromZero);
            return string.Format(CultureInfo.InvariantCulture, "{0,3:##0}%", Math.Clamp(percent, 0, 100));
        }

        public static int GetProcessedJudgementCount(
            int perfectCount,
            int greatCount,
            int goodCount,
            int poorCount,
            int missCount)
        {
            return Math.Max(0, perfectCount)
                + Math.Max(0, greatCount)
                + Math.Max(0, goodCount)
                + Math.Max(0, poorCount)
                + Math.Max(0, missCount);
        }

        private static ITexture? TryLoadTexture(IResourceManager resourceManager, string path, string displayName)
        {
            try
            {
                resourceManager.TryLoadTexture(path, out var texture);
                return texture;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void DrawJudgementCounts(SpriteBatch spriteBatch, in PerformanceFrameState state)
        {
            var total = GetProcessedJudgementCount(state.PerfectCount, state.GreatCount, state.GoodCount, state.PoorCount, state.MissCount);
            DrawSmallRateText(spriteBatch, FormatJudgementCount(state.PerfectCount), PerformanceUILayout.SkillPanel.JudgementCounts.PerfectCountPos);
            DrawSmallRateText(spriteBatch, FormatJudgementCount(state.GreatCount), PerformanceUILayout.SkillPanel.JudgementCounts.GreatCountPos);
            DrawSmallRateText(spriteBatch, FormatJudgementCount(state.GoodCount), PerformanceUILayout.SkillPanel.JudgementCounts.GoodCountPos);
            DrawSmallRateText(spriteBatch, FormatJudgementCount(state.PoorCount), PerformanceUILayout.SkillPanel.JudgementCounts.PoorCountPos);
            DrawSmallRateText(spriteBatch, FormatJudgementCount(state.MissCount), PerformanceUILayout.SkillPanel.JudgementCounts.MissCountPos);
            DrawSmallRateText(spriteBatch, FormatJudgementCount(state.MaxCombo), PerformanceUILayout.SkillPanel.JudgementCounts.MaxComboCountPos);

            DrawSmallRateText(spriteBatch, FormatJudgementPercent(state.PerfectCount, total), PerformanceUILayout.SkillPanel.JudgementCounts.PerfectPercentPos);
            DrawSmallRateText(spriteBatch, FormatJudgementPercent(state.GreatCount, total), PerformanceUILayout.SkillPanel.JudgementCounts.GreatPercentPos);
            DrawSmallRateText(spriteBatch, FormatJudgementPercent(state.GoodCount, total), PerformanceUILayout.SkillPanel.JudgementCounts.GoodPercentPos);
            DrawSmallRateText(spriteBatch, FormatJudgementPercent(state.PoorCount, total), PerformanceUILayout.SkillPanel.JudgementCounts.PoorPercentPos);
            DrawSmallRateText(spriteBatch, FormatJudgementPercent(state.MissCount, total), PerformanceUILayout.SkillPanel.JudgementCounts.MissPercentPos);
            DrawSmallRateText(spriteBatch, FormatJudgementPercent(state.MaxCombo, total), PerformanceUILayout.SkillPanel.JudgementCounts.MaxComboPercentPos);
        }

        private void DrawSmallRateText(SpriteBatch spriteBatch, string text, Vector2 position)
        {
            if (_smallRateNumbersTexture == null)
            {
                DrawFallbackText(spriteBatch, text, position);
                return;
            }

            var x = position.X;
            foreach (var ch in text)
            {
                var source = GetSmallRateSourceRectangle(ch);
                if (source.HasValue)
                {
                    _smallRateNumbersTexture.Draw(spriteBatch, new Vector2(x, position.Y), source.Value);
                }

                x += 20;
            }
        }

        private void DrawLargeRateText(SpriteBatch spriteBatch, string text, Vector2 position)
        {
            var x = position.X;
            foreach (var ch in text)
            {
                var source = GetLargeRateSourceRectangle(ch);
                if (source.HasValue)
                {
                    _largeRateNumbersTexture!.Draw(spriteBatch, new Vector2(x, position.Y), source.Value);
                }

                x += PerformanceUILayout.SkillPanel.SkillPercent.GetAdvance(ch);
            }
        }

        /// <summary>
        /// Draw the achievement group in its precomputed right-aligned run: fixed scaled
        /// advances (leading format padding is not projected) with the percent drawn
        /// separately as the last glyph of the group.
        /// </summary>
        private void DrawAchievementText(SpriteBatch spriteBatch, string text, Rectangle run)
        {
            var scale = PerformanceUILayout.SkillPanel.SkillPercent.Scale;

            var advance = 0;
            foreach (var ch in text.TrimStart())
            {
                var source = GetLargeRateSourceRectangle(ch);
                if (source.HasValue)
                {
                    // Common scaled edges keep rounding from overflowing the run.
                    var left = run.X + (int)Math.Round(advance * scale);
                    var right = run.X + (int)Math.Round((advance + source.Value.Width) * scale);
                    _largeRateNumbersTexture!.Draw(
                        spriteBatch,
                        new Rectangle(left, run.Y, right - left, run.Height),
                        source.Value,
                        Color.White,
                        0f,
                        Vector2.Zero,
                        SpriteEffects.None,
                        0f);
                }

                advance += PerformanceUILayout.SkillPanel.SkillPercent.GetAdvance(ch);
            }
        }

        private void DrawLevelNumberText(SpriteBatch spriteBatch, string text)
        {
            var slot = PerformanceUILayout.SkillPanel.LevelNumber.Slot;
            var runWidth = GetLevelTextWidth(text);

            double scale;
            Rectangle run;
            if (runWidth > slot.Width)
            {
                // Longer formatted levels (e.g. hundredths-encoded "99.99") shrink only
                // when the native run cannot fit the band.
                run = LayoutGeometry.ComputeAspectFit(slot, runWidth, PerformanceUILayout.SkillPanel.LevelNumber.DigitHeight);
                scale = run.Width / (double)runWidth;
            }
            else
            {
                scale = 1.0;
                run = new Rectangle(
                    slot.X + (slot.Width - runWidth) / 2,
                    slot.Y,
                    runWidth,
                    PerformanceUILayout.SkillPanel.LevelNumber.DigitHeight);
            }

            var advance = 0;
            foreach (var ch in text)
            {
                var source = GetLevelNumberSourceRectangle(ch);
                if (source.HasValue)
                {
                    var left = run.X + (int)Math.Round(advance * scale);
                    var right = run.X + (int)Math.Round((advance + source.Value.Width) * scale);
                    _levelNumbersTexture!.Draw(
                        spriteBatch,
                        new Rectangle(left, run.Y, right - left, run.Height),
                        source.Value,
                        Color.White,
                        0f,
                        Vector2.Zero,
                        SpriteEffects.None,
                        0f);
                    advance += source.Value.Width;
                }
            }
        }

        /// <summary>Native width of a level run, from the same cell widths the draw path uses.</summary>
        private static int GetLevelTextWidth(string text)
        {
            var width = 0;
            foreach (var ch in text)
            {
                width += GetLevelNumberSourceRectangle(ch)?.Width ?? 0;
            }

            return width;
        }

        private static Rectangle? GetSmallRateSourceRectangle(char ch)
        {
            if (ch >= '0' && ch <= '9')
                return new Rectangle((ch - '0') * 20, 0, 20, 26);
            if (ch == '%')
                return new Rectangle(200, 0, 20, 26);
            if (ch == '.')
                return new Rectangle(210, 0, 10, 26);
            return null;
        }

        private static Rectangle? GetLargeRateSourceRectangle(char ch)
        {
            const int digitWidth = PerformanceUILayout.SkillPanel.SkillPercent.DigitWidth;
            const int digitHeight = PerformanceUILayout.SkillPanel.SkillPercent.DigitHeight;
            if (ch >= '0' && ch <= '9')
                return new Rectangle((ch - '0') * digitWidth, 0, digitWidth, digitHeight);
            if (ch == '.')
                return new Rectangle(
                    PerformanceUILayout.SkillPanel.SkillPercent.PeriodSourceX,
                    0,
                    PerformanceUILayout.SkillPanel.SkillPercent.PeriodWidth,
                    digitHeight);
            return null;
        }

        private static Rectangle? GetLevelNumberSourceRectangle(char ch)
        {
            const int digitWidth = PerformanceUILayout.SkillPanel.LevelNumber.DigitWidth;
            const int digitHeight = PerformanceUILayout.SkillPanel.LevelNumber.DigitHeight;
            if (ch >= '0' && ch <= '9')
                return new Rectangle((ch - '0') * digitWidth, 0, digitWidth, digitHeight);
            if (ch == '.')
                return new Rectangle(
                    PerformanceUILayout.SkillPanel.LevelNumber.PeriodSourceX,
                    0,
                    PerformanceUILayout.SkillPanel.LevelNumber.PeriodWidth,
                    digitHeight);
            return null;
        }

        /// <summary>
        /// Checks whether every character in the level text can be rendered
        /// using the level-number sprite sheet (digits and dot only).
        /// Falls back to font rendering for unsupported characters like '--'.
        /// </summary>
        private static bool CanRenderWithLevelTexture(string text)
        {
            foreach (var ch in text)
            {
                if (GetLevelNumberSourceRectangle(ch) == null)
                    return false;
            }
            return true;
        }

        private void DrawFallbackText(SpriteBatch spriteBatch, string text, Vector2 position)
        {
            _font?.DrawStringWithShadow(spriteBatch, text,
                position,
                Color.White,
                PerformanceUILayout.Visual.StandardShadowColor,
                PerformanceUILayout.Visual.StandardShadowOffset);
        }

        #endregion

        #region IDisposable Implementation

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            if (disposing)
            {
                _font?.Dispose();
                _font = null;
                _maxBadgeTexture?.RemoveReference();
                _maxBadgeTexture = null;
                _smallRateNumbersTexture?.RemoveReference();
                _smallRateNumbersTexture = null;
                _largeRateNumbersTexture?.RemoveReference();
                _largeRateNumbersTexture = null;
                _levelNumbersTexture?.RemoveReference();
                _levelNumbersTexture = null;
                _ratePercentTexture?.RemoveReference();
                _ratePercentTexture = null;
                _difficultyPanelTexture?.RemoveReference();
                _difficultyPanelTexture = null;
            }
            _disposed = true;
        }

        #endregion
    }
}
