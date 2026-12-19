using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Result
{
    public sealed class ResultScreenRenderer : IDisposable
    {
        private readonly IResourceManager _resources;
        private readonly IFont? _smallFont;
        private readonly IFont? _normalFont;
        private readonly IFont? _largeFont;
        private readonly IFont? _valueFont;
        private readonly IFont? _countFont;
        // Optional themed role faces; each is null (NX) or falls back per
        // string when the acquired face cannot cover the text.
        private readonly IFont? _titleFont;
        private readonly IFont? _artistFont;
        private readonly IFont? _playbackFont;
        // Explicit NotoSerifJP faces for strings no preferred face covers:
        // theme-independent of the song-title family fonts, which are
        // themselves coverage-checked per string before this unchecked
        // fallback. Their bake carries the broadest CJK and middle-dot
        // coverage of the shipped faces.
        private readonly IFont? _serifNormalFont;
        private readonly IFont? _serifSmallFont;
        // Borrowed from ResultStage._whitePixel: drawn behind the playback
        // group only; never disposed or reference-tracked by this renderer.
        private readonly Texture2D? _playbackBackdropTexture;
        private readonly List<ITexture> _loadedTextures = new();
        private readonly ILogger _logger;
        // Per-(font, text) CanRender memoization: the model's strings are
        // stable across frames, so rescanning them every draw is waste. The
        // cache keys on font references, so swapped faces recompute naturally.
        private readonly DisplayText.CanRenderCache _coverageCache = new();

        private ITexture? _backgroundTexture;
        private ITexture? _rankBackgroundTexture;
        private ITexture? _rankTexture;
        private ITexture? _plateTexture;
        private ITexture? _jacketPanelTexture;
        private ITexture? _skillPanelTexture;
        private ITexture? _previewTexture;
        private ITexture? _newRecordTexture;
        // NX bitmap panel art (Result.PanelStyle=bitmap); all optional.
        private ITexture? _rateSmallTexture;
        private ITexture? _rateLargeTexture;
        private ITexture? _ratePercentTexture;
        private ITexture? _skillMaxTexture;
        private ITexture? _difficultyBadgeTexture;
        private ITexture? _levelDigitsTexture;
        private ITexture? _scoreDigitsTexture;
        private ITexture? _progressPanelTexture;
        private ITexture? _lagNumbersTexture;
        private bool _disposed;
        private List<(ITexture texture, int original)>? _panelOriginalTransparency;

        public ResultScreenRenderer(
            IResourceManager resources,
            IFont? smallFont,
            IFont? normalFont,
            IFont? largeFont,
            IFont? valueFont = null,
            IFont? countFont = null,
            Texture2D? playbackBackdropTexture = null,
            ILogger? logger = null,
            IFont? titleFont = null,
            IFont? artistFont = null,
            IFont? playbackFont = null,
            IFont? serifNormalFont = null,
            IFont? serifSmallFont = null)
        {
            _logger = logger ?? NullLogger.Instance;
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));
            _smallFont = smallFont;
            _normalFont = normalFont;
            _largeFont = largeFont;
            _valueFont = valueFont;
            _countFont = countFont;
            _titleFont = titleFont;
            _artistFont = artistFont;
            _playbackFont = playbackFont;
            _serifNormalFont = serifNormalFont;
            _serifSmallFont = serifSmallFont;
            _playbackBackdropTexture = playbackBackdropTexture;
        }

        public static Matrix CreateViewportTransform(Viewport viewport)
        {
            var scaleX = viewport.Width / (float)ResultUILayout.NXViewport.Width;
            var scaleY = viewport.Height / (float)ResultUILayout.NXViewport.Height;
            var scale = Math.Min(scaleX, scaleY);
            var offsetX = viewport.X + (viewport.Width - ResultUILayout.NXViewport.Width * scale) / 2.0f;
            var offsetY = viewport.Y + (viewport.Height - ResultUILayout.NXViewport.Height * scale) / 2.0f;

            return Matrix.CreateScale(scale, scale, 1.0f)
                * Matrix.CreateTranslation(offsetX, offsetY, 0.0f);
        }

        public void Load(ResultScreenModel model)
        {
            if (model == null)
                throw new ArgumentNullException(nameof(model));

            ObjectDisposedException.ThrowIf(_disposed, this);

            ReleaseLoadedTextures();

            _backgroundTexture = LoadTextureIfAvailable(TexturePath.ResultBackground);
            _rankBackgroundTexture = LoadTextureIfAvailable(GetRankBackgroundPath(model.Rank));
            var useArcadeRankS = model.Rank == ResultRank.S && _resources.CurrentTheme.UsesArcadeArtwork();
            var rankTexturePath = useArcadeRankS ? TexturePath.ArcadeRankS : GetRankTexturePath(model.Rank);
            _rankTexture = LoadRankTextureIfAvailable(rankTexturePath);
            if (_rankTexture == null && useArcadeRankS)
                _rankTexture = LoadRankTextureIfAvailable(GetRankTexturePath(model.Rank));
            _plateTexture = model.PlateKind == ResultPlateKind.Failed
                ? null
                : LoadTextureIfAvailable(GetPlateTexturePath(model.PlateKind));
            _jacketPanelTexture = LoadTextureIfAvailable(TexturePath.ResultJacketPanel);
            _skillPanelTexture = LoadTextureIfAvailable(TexturePath.ResultSkillPanel);
            _previewTexture = LoadTextureIfAvailable(model.PreviewImagePath)
                ?? LoadTextureIfAvailable(TexturePath.ResultDefaultPreview);
            _newRecordTexture = model.NewRecord
                ? LoadTextureIfAvailable(TexturePath.ResultNewRecord)
                : null;

            if (UsesBitmapPanel(_resources.CurrentTheme ?? SkinTheme.Empty))
            {
                _rateSmallTexture = LoadSheetIfAvailable(TexturePath.RateNumbersSmall);
                _rateLargeTexture = LoadSheetIfAvailable(TexturePath.RateNumbersLarge);
                _ratePercentTexture = LoadSheetIfAvailable(TexturePath.RatePercent);
                _skillMaxTexture = LoadSheetIfAvailable(TexturePath.SkillMax);
                _difficultyBadgeTexture = LoadSheetIfAvailable(TexturePath.PerformanceDifficultyPanel);
                _levelDigitsTexture = LoadSheetIfAvailable(TexturePath.LevelNumbers);
                _scoreDigitsTexture = LoadSheetIfAvailable(TexturePath.ScoreNumbers);
                _progressPanelTexture = LoadSheetIfAvailable(TexturePath.ResultProgressBarPanel);
                _lagNumbersTexture = LoadSheetIfAvailable(TexturePath.LagNumbers);
            }
        }

        [ExcludeFromCodeCoverage]
        public void Draw(SpriteBatch spriteBatch, ResultScreenModel model, ResultRevealState reveal)
        {
            if (_disposed || spriteBatch == null || model == null || reveal == null)
                return;

            DrawTexture(spriteBatch, _backgroundTexture, Vector2.Zero);
            DrawTexture(spriteBatch, _rankBackgroundTexture, Vector2.Zero);
            DrawRank(spriteBatch, reveal);

            if (reveal.PanelProgress <= 0.0f)
                return;

            // Apply panel reveal alpha so visuals match the animation progress.
            // ITexture.Transparency (0-255) is multiplied into every draw call.
            var panelAlpha = Math.Clamp(reveal.PanelProgress, 0.0f, 1.0f);
            var transparency = (int)Math.Round(panelAlpha * 255);

            ApplyPanelTransparency(transparency);

            try
            {
                var theme = _resources.CurrentTheme ?? SkinTheme.Empty;
                DrawTexture(spriteBatch, _plateTexture, ResolvePlatePosition(theme));
                if (model.PlateKind == ResultPlateKind.Failed)
                    DrawText(spriteBatch, _largeFont, "FAILED", ResolveFailedTextPosition(theme), Color.Red);

                bool bitmapPanel = UsesBitmapPanel(theme);
                DrawTexture(spriteBatch, _jacketPanelTexture, ResolveJacketPanelPosition(theme));
                if (bitmapPanel)
                    DrawRotatedPreview(spriteBatch);
                else
                    DrawPreview(spriteBatch, theme);
                DrawTexture(spriteBatch, _skillPanelTexture, ResultUILayout.SkillPanel.PanelPosition);
                if (bitmapPanel)
                    DrawNxPanel(spriteBatch, model, panelAlpha);
                else
                    DrawModelText(spriteBatch, model, panelAlpha);

                if (model.NewRecord)
                    DrawTexture(spriteBatch, _newRecordTexture, ResolveNewRecordPosition(theme));
            }
            finally
            {
                RestorePanelTransparency();
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            ReleaseLoadedTextures();
            _disposed = true;
        }

        private static bool IsMissingTextureFallback(ITexture texture) =>
            texture.Width == 1 && texture.Height == 1;

        private ITexture? LoadRankTextureIfAvailable(string? path)
        {
            var texture = LoadTextureIfAvailable(path);
            if (texture == null || !IsMissingTextureFallback(texture))
                return texture;

            // Rank badges are never legitimate 1x1 assets: this is ResourceManager's
            // uncached failure texture, which RemoveReference would not reclaim.
            _loadedTextures.Remove(texture);
            try { texture.Dispose(); }
            catch (Exception) { }
            return null;
        }

        private ITexture? LoadTextureIfAvailable(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            if (!ResourceExists(path))
            {
                // ResourceManager never sees a pre-checked miss, so report it here (Debug:
                // optional skin art, e.g. a rank badge, may legitimately be absent).
                _logger.LogDebug("Optional result texture unavailable: {Path}", path);
                return null;
            }

            try
            {
                var texture = _resources.LoadTexture(path);
                if (texture != null)
                    _loadedTextures.Add(texture);

                return texture;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Loads an NX bitmap sheet the panel slices glyphs from. A file that exists but
        /// fails to load yields no sheet (the caller-owned 1x1 failure texture is
        /// released), so the panel falls back to font text instead of slicing it.
        /// </summary>
        private ITexture? LoadSheetIfAvailable(string path)
        {
            if (!ResourceExists(path))
            {
                _logger.LogDebug("Optional result texture unavailable: {Path}", path);
                return null;
            }

            ITexture? texture = null;
            try
            {
                if (_resources.TryLoadTexture(path, out texture))
                {
                    _loadedTextures.Add(texture);
                    return texture;
                }
            }
            catch (Exception)
            {
                return null;
            }

            try { texture?.Dispose(); }
            catch (Exception) { }
            return null;
        }

        private bool ResourceExists(string path)
        {
            try
            {
                return _resources.ResourceExists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void ReleaseLoadedTextures()
        {
            // Copy and clear immediately so the list is always reset even if
            // RemoveReference throws during iteration.
            var textures = new List<ITexture>(_loadedTextures);
            _loadedTextures.Clear();
            _backgroundTexture = null;
            _rankBackgroundTexture = null;
            _rankTexture = null;
            _plateTexture = null;
            _jacketPanelTexture = null;
            _skillPanelTexture = null;
            _previewTexture = null;
            _newRecordTexture = null;
            _rateSmallTexture = null;
            _rateLargeTexture = null;
            _ratePercentTexture = null;
            _skillMaxTexture = null;
            _difficultyBadgeTexture = null;
            _levelDigitsTexture = null;
            _scoreDigitsTexture = null;
            _progressPanelTexture = null;
            _lagNumbersTexture = null;

            foreach (var texture in textures)
            {
                texture.RemoveReference();
            }
        }

        [ExcludeFromCodeCoverage]
        private static void DrawTexture(SpriteBatch spriteBatch, ITexture? texture, Vector2 position)
        {
            texture?.Draw(spriteBatch, position);
        }

        /// <summary>
        /// Applies panel reveal transparency to all panel textures.
        /// Stored original values are kept for restoration via <see cref="RestorePanelTransparency"/>.
        /// </summary>
        private void ApplyPanelTransparency(int transparency)
        {
            _panelOriginalTransparency = new List<(ITexture texture, int original)>();

            foreach (var texture in new[]
            {
                _plateTexture, _jacketPanelTexture, _previewTexture, _skillPanelTexture, _newRecordTexture,
                _rateSmallTexture, _rateLargeTexture, _ratePercentTexture, _skillMaxTexture,
                _difficultyBadgeTexture, _levelDigitsTexture, _scoreDigitsTexture, _progressPanelTexture,
                _lagNumbersTexture
            })
            {
                if (texture != null)
                {
                    _panelOriginalTransparency.Add((texture, texture.Transparency));
                    texture.Transparency = (int)Math.Round(texture.Transparency * (transparency / 255.0));
                }
            }
        }

        private void RestorePanelTransparency()
        {
            if (_panelOriginalTransparency == null)
                return;

            foreach (var (texture, original) in _panelOriginalTransparency)
            {
                if (!texture.IsDisposed)
                    texture.Transparency = original;
            }

            _panelOriginalTransparency.Clear();
        }

        [ExcludeFromCodeCoverage]
        private void DrawRank(SpriteBatch spriteBatch, ResultRevealState reveal)
        {
            if (_rankTexture == null || reveal.RankProgress <= 0.0f)
                return;

            var visibleHeight = Math.Clamp(
                (int)Math.Round(_rankTexture.Height * reveal.RankProgress),
                0,
                _rankTexture.Height);

            if (visibleHeight <= 0)
                return;

            var badgePosition = ResolveRankBadgePosition(_resources.CurrentTheme ?? SkinTheme.Empty);
            var source = new Rectangle(
                0,
                0,
                _rankTexture.Width,
                visibleHeight);
            var destination = new Rectangle(
                (int)badgePosition.X,
                (int)badgePosition.Y + (_rankTexture.Height - visibleHeight),
                _rankTexture.Width,
                visibleHeight);

            _rankTexture.Draw(
                spriteBatch,
                destination,
                source,
                Color.White,
                0f,
                Vector2.Zero,
                SpriteEffects.None,
                0f);
        }

        [ExcludeFromCodeCoverage]
        private void DrawPreview(SpriteBatch spriteBatch, ISkinTheme theme)
        {
            var previewPosition = ResolveJacketPreviewPosition(theme);
            var destination = new Rectangle(
                (int)previewPosition.X,
                (int)previewPosition.Y,
                ResultUILayout.Jacket.PreviewDestination.Width,
                ResultUILayout.Jacket.PreviewDestination.Height);

            _previewTexture?.Draw(
                spriteBatch,
                destination,
                null,
                Color.White,
                0f,
                Vector2.Zero,
                SpriteEffects.None,
                0f);
        }

        /// <summary>
        /// Song title position on the result screen: NX-absolute (500, 630) by
        /// default; the Y crosses the CX Neon jacket panel's bottom border, so a
        /// skin may shift it via the "Result.TitleY" layout key.
        /// </summary>
        internal static Vector2 ResolveTitlePosition(ISkinTheme theme) => new(
            ResultUILayout.SongInfo.TitlePosition.X,
            theme.GetInt("Result.TitleY", (int)ResultUILayout.SongInfo.TitlePosition.Y));

        /// <summary>
        /// Artist position under the title: "Result.ArtistY" → NX (500, 665).
        /// </summary>
        internal static Vector2 ResolveArtistPosition(ISkinTheme theme) => new(
            ResultUILayout.SongInfo.ArtistPosition.X,
            theme.GetInt("Result.ArtistY", (int)ResultUILayout.SongInfo.ArtistPosition.Y));

        /// <summary>
        /// Chart level value position: NX draws it at a diagonal slot baked into the
        /// NX skill-panel art; a skin with its own panel layout may relocate it via
        /// "Result.LevelX" / "Result.LevelY".
        /// </summary>
        internal static Vector2 ResolveLevelPosition(ISkinTheme theme) => new(
            theme.GetInt("Result.LevelX", (int)ResultUILayout.SkillPanel.LevelPosition.X),
            theme.GetInt("Result.LevelY", (int)ResultUILayout.SkillPanel.LevelPosition.Y));

        /// <summary>
        /// Playing-skill value position: "Result.PlayingSkillX" / "Result.PlayingSkillY"
        /// → NX (238, 537).
        /// </summary>
        internal static Vector2 ResolvePlayingSkillPosition(ISkinTheme theme) => new(
            theme.GetInt("Result.PlayingSkillX", (int)ResultUILayout.SkillPanel.PlayingSkillPosition.X),
            theme.GetInt("Result.PlayingSkillY", (int)ResultUILayout.SkillPanel.PlayingSkillPosition.Y));

        /// <summary>
        /// FAILED text position: NX places it over the (undrawn) plate slot at (420, 156),
        /// which collides with a skin's rank badge art; "Result.FailedTextX" /
        /// "Result.FailedTextY" relocate it.
        /// </summary>
        internal static Vector2 ResolveFailedTextPosition(ISkinTheme theme) => new(
            theme.GetInt("Result.FailedTextX", (int)ResultUILayout.ResultPlate.FailedTextPosition.X),
            theme.GetInt("Result.FailedTextY", (int)ResultUILayout.ResultPlate.FailedTextPosition.Y));

        /// <summary>
        /// Score text position: "Result.ScoreX" / "Result.ScoreY" → NX (30, 58).
        /// </summary>
        internal static Vector2 ResolveScorePosition(ISkinTheme theme) => new(
            theme.GetInt("Result.ScoreX", (int)ResultUILayout.Score.Position.X),
            theme.GetInt("Result.ScoreY", (int)ResultUILayout.Score.Position.Y));

        /// <summary>
        /// Rank badge position: "Result.RankBadgeX" / "Result.RankBadgeY" → NX (480, 0).
        /// The clear plate at NX (315, 100) overlaps a 274px badge there, so skins with
        /// large badge art can move the badge out of the plate slot.
        /// </summary>
        internal static Vector2 ResolveRankBadgePosition(ISkinTheme theme) => new(
            theme.GetInt("Result.RankBadgeX", (int)ResultUILayout.Rank.BadgePosition.X),
            theme.GetInt("Result.RankBadgeY", (int)ResultUILayout.Rank.BadgePosition.Y));

        /// <summary>
        /// Clear plate position: "Result.PlateX" / "Result.PlateY" → NX (315, 100).
        /// </summary>
        internal static Vector2 ResolvePlatePosition(ISkinTheme theme) => new(
            theme.GetInt("Result.PlateX", (int)ResultUILayout.ResultPlate.Position.X),
            theme.GetInt("Result.PlateY", (int)ResultUILayout.ResultPlate.Position.Y));

        /// <summary>
        /// Point size for the large result font (score / FAILED): "Result.FontLarge"
        /// → NX 32. NX draws the score alone at the top-left where 32pt reads fine;
        /// a skin that folds the score into a stats panel can scale it down.
        /// </summary>
        internal static int ResolveLargeFontSize(ISkinTheme theme) =>
            theme.GetInt("Result.FontLarge", ResultUILayout.Fonts.Large);

        /// <summary>
        /// Point size for the normal result font (title / level / skills):
        /// "Result.FontNormal" → NX 20. NotoSerifJP renders 20pt glyphs ~23px tall
        /// against the panel's ~12px baked labels; a skin can step values down to
        /// keep its type scale even.
        /// </summary>
        internal static int ResolveNormalFontSize(ISkinTheme theme) =>
            theme.GetInt("Result.FontNormal", ResultUILayout.Fonts.Normal);

        /// <summary>
        /// Game skill value position: "Result.GameSkillX" / "Result.GameSkillY"
        /// → NX (268, 623).
        /// </summary>
        internal static Vector2 ResolveGameSkillPosition(ISkinTheme theme) => new(
            theme.GetInt("Result.GameSkillX", (int)ResultUILayout.SkillPanel.GameSkillPosition.X),
            theme.GetInt("Result.GameSkillY", (int)ResultUILayout.SkillPanel.GameSkillPosition.Y));

        /// <summary>
        /// Jacket panel position: "Result.JacketPanelX" / "Result.JacketPanelY"
        /// → NX (467, 287). A skin can align its top edge with the skill panel's.
        /// </summary>
        internal static Vector2 ResolveJacketPanelPosition(ISkinTheme theme) => new(
            theme.GetInt("Result.JacketPanelX", (int)ResultUILayout.Jacket.PanelPosition.X),
            theme.GetInt("Result.JacketPanelY", (int)ResultUILayout.Jacket.PanelPosition.Y));

        /// <summary>
        /// Right edge the centered captions may use on the jacket side: the
        /// loaded panel texture's right edge, or the authored panel width
        /// when the asset is absent or ResourceManager's 1x1 decode-failure
        /// fallback — a texture that small counts as absent, the same
        /// sentinel QuickSettingsPopup already treats as missing. Without
        /// this a failed decode would collapse the caption envelope to zero
        /// and hide the title/artist entirely.
        /// </summary>
        internal static int ResolveJacketPanelRightX(ISkinTheme theme, ITexture? jacketPanelTexture)
        {
            var width = jacketPanelTexture is { Width: > 1, Height: > 1 } panel
                ? panel.Width
                : ResultUILayout.Jacket.PanelWidth;
            return (int)ResolveJacketPanelPosition(theme).X + width;
        }

        /// <summary>
        /// Jacket preview position (the NX 245x245 size is kept):
        /// "Result.JacketPreviewX" / "Result.JacketPreviewY" → NX (519, 338).
        /// When preview overrides are absent, falls back to the resolved jacket
        /// panel position plus the NX panel→preview offset so the preview stays
        /// aligned when only the panel is relocated.
        /// </summary>
        internal static Vector2 ResolveJacketPreviewPosition(ISkinTheme theme)
        {
            var panel = ResolveJacketPanelPosition(theme);
            var defaultOffsetX = ResultUILayout.Jacket.PreviewDestination.X
                - (int)ResultUILayout.Jacket.PanelPosition.X;
            var defaultOffsetY = ResultUILayout.Jacket.PreviewDestination.Y
                - (int)ResultUILayout.Jacket.PanelPosition.Y;
            return new Vector2(
                theme.GetInt("Result.JacketPreviewX", (int)panel.X + defaultOffsetX),
                theme.GetInt("Result.JacketPreviewY", (int)panel.Y + defaultOffsetY));
        }

        /// <summary>
        /// NEW RECORD badge position: "Result.NewRecordX" / "Result.NewRecordY"
        /// → NX (298, 582), which lands inside the CX skill panel's LEVEL/PLAY
        /// footer; skins relocate it next to their skill value.
        /// </summary>
        internal static Vector2 ResolveNewRecordPosition(ISkinTheme theme) => new(
            theme.GetInt("Result.NewRecordX", (int)ResultUILayout.NewRecord.BadgePosition.X),
            theme.GetInt("Result.NewRecordY", (int)ResultUILayout.NewRecord.BadgePosition.Y));

        /// <summary>
        /// Horizontal centering axis for the song title: "Result.TitleCenterX",
        /// 0 = disabled (NX left-aligned). Centering keeps the caption on the same
        /// axis as the jacket regardless of the title's length.
        /// </summary>
        internal static int ResolveTitleCenterX(ISkinTheme theme) =>
            theme.GetInt("Result.TitleCenterX", 0);

        /// <summary>
        /// Horizontal centering axis for the artist: "Result.ArtistCenterX",
        /// 0 = disabled (NX left-aligned).
        /// </summary>
        internal static int ResolveArtistCenterX(ISkinTheme theme) =>
            theme.GetInt("Result.ArtistCenterX", 0);

        /// <summary>
        /// Left-aligned x unless a centering axis is set, in which case the text
        /// centers on that axis.
        /// </summary>
        internal static float ApplyCenterX(float x, int centerX, float textWidth) =>
            centerX > 0 ? centerX - textWidth / 2f : x;

        /// <summary>
        /// Width budget for a centered song-info caption (title/artist): the
        /// caption lives in the jacket panel's footer, so its ink must stay
        /// right of the skill panel's value column — the shared value right
        /// edge the PLAY value anchors to — and inside the jacket panel's
        /// right edge. A skin without a right-aligned value column falls back
        /// to the panel's own left edge so the caption still stays inside its
        /// scrim. <paramref name="jacketPanelRightX"/> is the resolved panel's
        /// right edge.
        /// </summary>
        internal static float ResolveCenteredCaptionMaxWidth(ISkinTheme theme, int centerX, int jacketPanelRightX)
        {
            int leftBound = ResolveValueRightX(theme);
            if (leftBound <= 0)
                leftBound = (int)ResolveJacketPanelPosition(theme).X;
            return Math.Max(0f, 2f * Math.Min(centerX - leftBound, jacketPanelRightX - centerX));
        }

        /// <summary>
        /// Horizontal squeeze for one centered caption: 1 when no axis is
        /// set or the measured width fits the envelope, the shrink factor
        /// when it overflows — and 1 again when the envelope collapsed to
        /// nothing (a custom axis outside the panel/value bounds), because
        /// a zero-width caption is invisible rather than compliant.
        /// </summary>
        private static float ResolveCaptionScaleX(ISkinTheme theme, int centerX, int jacketPanelRightX, float measuredWidth)
        {
            if (centerX <= 0)
                return 1f;
            var maxWidth = ResolveCenteredCaptionMaxWidth(theme, centerX, jacketPanelRightX);
            return maxWidth > 0f && measuredWidth > maxWidth ? maxWidth / measuredWidth : 1f;
        }

        /// <summary>
        /// Draw scale for normal-font texts (title / level / skills):
        /// "Result.FontNormalScale" percent → NX 100. NotoSerifJP SpriteFonts are
        /// baked only at 14/24/48px, so intermediate optical sizes come from
        /// drawing the 24px asset scaled down (e.g. 75 → ~18px glyphs).
        /// </summary>
        internal static float ResolveNormalFontScale(ISkinTheme theme) =>
            theme.GetInt("Result.FontNormalScale", 100) / 100f;

        /// <summary>
        /// Draw scale for the score value only (FAILED keeps the full-size large
        /// font as banner text): "Result.ScoreScale" percent → NX 100.
        /// </summary>
        internal static float ResolveScoreScale(ISkinTheme theme) =>
            theme.GetInt("Result.ScoreScale", 100) / 100f;

        /// <summary>
        /// Score value color: "Result.ScoreText" → NX white. The bold NotoSerifJP
        /// asset only exists at 14px, so a skin marks its score header with an
        /// accent color instead of weight.
        /// </summary>
        internal static Color ResolveScoreColor(ISkinTheme theme) =>
            theme.GetColor("Result.ScoreText", Color.White);

        /// <summary>
        /// Right edge for score/level/play/skill values: "Result.ValueRightX",
        /// 0 = disabled (NX left-aligned). A shared right edge turns the value
        /// column into a ledger against the panel's left-aligned labels.
        /// </summary>
        internal static int ResolveValueRightX(ISkinTheme theme) =>
            theme.GetInt("Result.ValueRightX", 0);

        /// <summary>
        /// Right edge for judgement counts: "Result.CountRightX", 0 = disabled.
        /// </summary>
        internal static int ResolveCountRightX(ISkinTheme theme) =>
            theme.GetInt("Result.CountRightX", 0);

        /// <summary>
        /// Right edge for judgement percentages: "Result.PercentRightX", 0 = disabled.
        /// </summary>
        internal static int ResolvePercentRightX(ISkinTheme theme) =>
            theme.GetInt("Result.PercentRightX", 0);

        /// <summary>
        /// Left-aligned x unless a right edge is set, in which case the text's
        /// right edge anchors to it.
        /// </summary>
        internal static float ApplyRightX(float x, int rightX, float textWidth) =>
            rightX > 0 ? rightX - textWidth : x;

        /// <summary>
        /// Judgement count color: "Result.{judgement}Text" (Perfect/Great/Good/
        /// Poor/Miss/Combo) → NX white. Skins can tint each count to match its
        /// baked row label.
        /// </summary>
        internal static Color ResolveCountColor(ISkinTheme theme, string judgement) =>
            theme.GetColor($"Result.{judgement}Text", Color.White);

        /// <summary>
        /// Judgement percentage color: "Result.PercentText" → NX white. Skins
        /// can dim the derived percentages against the primary counts.
        /// </summary>
        internal static Color ResolvePercentColor(ISkinTheme theme) =>
            theme.GetColor("Result.PercentText", Color.White);

        /// <summary>
        /// Playback/save group origin: "Result.PlaybackInfoX" / "Result.PlaybackInfoY"
        /// → NX (30,108), the truss band below the score. All four playback rows
        /// derive from this single origin via their baked offsets; a skin such as
        /// CX Neon pins the legacy (830,310) group over its dark background.
        /// </summary>
        internal static Vector2 ResolvePlaybackGroupOrigin(ISkinTheme theme) => new(
            theme.GetInt("Result.PlaybackInfoX", (int)ResultUILayout.PlaybackPresentation.GroupOrigin.X),
            theme.GetInt("Result.PlaybackInfoY", (int)ResultUILayout.PlaybackPresentation.GroupOrigin.Y));

        /// <summary>
        /// Playback profile row: group origin + (0,0).
        /// </summary>
        internal static Vector2 ResolvePlaybackProfilePosition(ISkinTheme theme) =>
            ResolvePlaybackGroupOrigin(theme) + ResultUILayout.PlaybackPresentation.ProfileOffset;

        /// <summary>
        /// Score bucket row: group origin + (0,26).
        /// </summary>
        internal static Vector2 ResolvePlaybackScoreBucketPosition(ISkinTheme theme) =>
            ResolvePlaybackGroupOrigin(theme) + ResultUILayout.PlaybackPresentation.ScoreBucketOffset;

        /// <summary>
        /// Hit timing row: group origin + (0,87), the slot the retry guidance takes when a
        /// score save failed.
        /// </summary>
        internal static Vector2 ResolvePlaybackHitTimingPosition(ISkinTheme theme) =>
            ResolvePlaybackGroupOrigin(theme) + ResultUILayout.PlaybackPresentation.HitTimingOffset;

        /// <summary>
        /// Save status row: group origin + (0,60).
        /// </summary>
        internal static Vector2 ResolvePlaybackSaveStatusPosition(ISkinTheme theme) =>
            ResolvePlaybackGroupOrigin(theme) + ResultUILayout.PlaybackPresentation.SaveStatusOffset;

        /// <summary>
        /// Wrapped retry-guidance rectangle: group origin + (0,87), height 54
        /// (two lines of the small playback font). The wrap width is capped so
        /// the text's right edge stays inside the playback backdrop; at the NX
        /// origin the backdrop is itself capped by the FAILED banner on failed
        /// results, so the full 420px block would spill glyphs onto it.
        /// </summary>
        internal static Rectangle ResolvePlaybackSaveGuidanceBounds(
            ISkinTheme theme, float failedBannerHeight = 0f, ResultPlateKind plateKind = ResultPlateKind.Failed)
        {
            var origin = ResolvePlaybackGroupOrigin(theme);
            var offset = ResultUILayout.PlaybackPresentation.SaveGuidanceOffset;
            var size = ResultUILayout.PlaybackPresentation.SaveGuidanceSize;
            var x = (int)origin.X + (int)offset.X;
            var backdrop = ResolvePlaybackBackdropBounds(theme, hasGuidance: true, failedBannerHeight, plateKind);
            var width = Math.Min(
                size.X,
                backdrop.Right - ResultUILayout.PlaybackPresentation.BackdropPadding - x);
            return new Rectangle(
                x,
                (int)origin.Y + (int)offset.Y,
                width,
                size.Y);
        }

        /// <summary>
        /// Backdrop plate behind the playback group: covers the three rows, and
        /// additionally the guidance block only when its text is present, else the
        /// hit timing row when <paramref name="hasHitTiming"/>.
        /// The NX right edge clears FAILED; the bottom clears the skill panel.
        /// <paramref name="failedBannerHeight"/> is the drawn height of the
        /// FAILED banner (its font's line spacing); 0 treats the banner as
        /// its anchor point. The banner cap only applies when
        /// <paramref name="plateKind"/> is <see cref="ResultPlateKind.Failed"/> —
        /// the banner is not drawn on cleared results, so a failed save must
        /// not narrow the plate.
        /// </summary>
        internal static Rectangle ResolvePlaybackBackdropBounds(
            ISkinTheme theme, bool hasGuidance, float failedBannerHeight = 0f, ResultPlateKind plateKind = ResultPlateKind.Failed,
            bool hasHitTiming = false)
        {
            var origin = ResolvePlaybackGroupOrigin(theme);
            var pad = ResultUILayout.PlaybackPresentation.BackdropPadding;
            var bottomOffset = hasGuidance
                ? ResultUILayout.PlaybackPresentation.SaveGuidanceOffset.Y
                    + ResultUILayout.PlaybackPresentation.SaveGuidanceSize.Y
                : hasHitTiming
                    ? ResultUILayout.PlaybackPresentation.HitTimingOffset.Y
                        + ResultUILayout.PlaybackPresentation.RowHeight
                    : ResultUILayout.PlaybackPresentation.SaveStatusOffset.Y
                        + ResultUILayout.PlaybackPresentation.RowHeight;
            var width = ResultUILayout.PlaybackPresentation.SaveGuidanceSize.X + pad * 2;
            var left = (int)origin.X - pad;
            var top = (int)origin.Y - pad;
            var height = (int)bottomOffset + pad * 2;
            // The backdrop's right edge must not run under the FAILED banner
            // text, which has no scrim of its own. Cap it at the theme-
            // resolved FAILED position whenever the banner sits right of the
            // backdrop's left edge AND its vertical span overlaps the plate —
            // a banner parked above or below the group cannot collide, so it
            // must not narrow the backdrop (or the guidance that derives from
            // it). The NX defaults reduce to the same 396px cap as before,
            // but a skin that relocates FAILED or nudges the playback group
            // keeps the clearance automatically. The whole check is gated on
            // the plate kind: the banner is only drawn on failed results.
            if (plateKind == ResultPlateKind.Failed)
            {
                var failedTextPosition = ResolveFailedTextPosition(theme);
                var overlapsVertically =
                    failedTextPosition.Y < top + height
                    && failedTextPosition.Y + failedBannerHeight > top;
                if (failedTextPosition.X > left && overlapsVertically)
                    width = Math.Min(width, (int)failedTextPosition.X - left);
            }
            return new Rectangle(left, top, width, height);
        }

        /// <summary>
        /// Colour for the numeric values that are not judgement counts (play %,
        /// skill; the level resolves separately through <see cref="ResolveLevelColor"/>).
        /// The built-in default stays white — the historical value — so skins
        /// with dark panel art keep readable digits; the NX default skin pins
        /// charcoal via System/Theme.ini because its panel artwork is bright.
        /// </summary>
        internal static Color ResolveValueColor(ISkinTheme theme) =>
            theme.GetColor("Result.ValueText", Color.White);

        /// <summary>
        /// Song title color: "Result.TitleText" → NX white.
        /// </summary>
        internal static Color ResolveTitleColor(ISkinTheme theme) =>
            theme.GetColor("Result.TitleText", Color.White);

        /// <summary>
        /// Artist color: "Result.ArtistText" → NX light gray.
        /// </summary>
        internal static Color ResolveArtistColor(ISkinTheme theme) =>
            theme.GetColor("Result.ArtistText", Color.LightGray);

        /// <summary>
        /// Font family for numeric values (score/counts/percents/level/skills):
        /// "Result.FontValueFamily", empty = disabled (NX draws every text with
        /// NotoSerifJP). Values are ASCII, so skins can render them with a
        /// Latin display family while titles keep the CJK-capable serif.
        /// </summary>
        internal static string ResolveValueFontFamily(ISkinTheme theme) =>
            theme.GetString("Result.FontValueFamily", string.Empty);

        /// <summary>
        /// Point size for the value font (score/level/play/skill): "Result.FontValueSize" → 18.
        /// Only consulted when "Result.FontValueFamily" is set.
        /// </summary>
        internal static int ResolveValueFontSize(ISkinTheme theme) =>
            theme.GetInt("Result.FontValueSize", 18);

        /// <summary>
        /// Point size for the count font (judgement counts/percents):
        /// "Result.FontValueSmallSize" → 14. Only consulted when
        /// "Result.FontValueFamily" is set.
        /// </summary>
        internal static int ResolveCountFontSize(ISkinTheme theme) =>
            theme.GetInt("Result.FontValueSmallSize", 14);

        /// <summary>
        /// Font family for the song title: "Result.TitleFontFamily", empty =
        /// disabled (NX serif normal font, scaled by "Result.FontNormalScale").
        /// Titles can be CJK, so a Latin-only family falls back per string.
        /// </summary>
        internal static string ResolveTitleFontFamily(ISkinTheme theme) =>
            theme.GetString("Result.TitleFontFamily", string.Empty);

        /// <summary>
        /// Point size for the title face: "Result.TitleFontSize" → NX normal.
        /// </summary>
        internal static int ResolveTitleFontSize(ISkinTheme theme) =>
            theme.GetInt("Result.TitleFontSize", ResultUILayout.Fonts.Normal);

        /// <summary>
        /// Font family for the artist caption: "Result.ArtistFontFamily",
        /// empty = disabled (NX serif small font).
        /// </summary>
        internal static string ResolveArtistFontFamily(ISkinTheme theme) =>
            theme.GetString("Result.ArtistFontFamily", string.Empty);

        /// <summary>
        /// Point size for the artist face: "Result.ArtistFontSize" → NX small.
        /// </summary>
        internal static int ResolveArtistFontSize(ISkinTheme theme) =>
            theme.GetInt("Result.ArtistFontSize", ResultUILayout.Fonts.Small);

        /// <summary>
        /// Mono caption family for the playback group (profile, score bucket,
        /// save status/error/guidance, hit timing): "Result.PlaybackFontFamily",
        /// empty = disabled (NX serif small font for every playback row).
        /// </summary>
        internal static string ResolvePlaybackFontFamily(ISkinTheme theme) =>
            theme.GetString("Result.PlaybackFontFamily", string.Empty);

        /// <summary>
        /// Point size for the playback caption face: "Result.PlaybackFontSize"
        /// → NX small. Only consulted when "Result.PlaybackFontFamily" is set.
        /// </summary>
        internal static int ResolvePlaybackFontSize(ISkinTheme theme) =>
            theme.GetInt("Result.PlaybackFontSize", ResultUILayout.Fonts.Small);

        /// <summary>
        /// Y offset added to every judgement count/percent row:
        /// "Result.CountYOffset" → 0. Compensates for a value font whose glyph
        /// metrics differ from NotoSerifJP's without 12 per-row keys.
        /// </summary>
        internal static int ResolveCountYOffset(ISkinTheme theme) =>
            theme.GetInt("Result.CountYOffset", 0);

        /// <summary>
        /// Right edge for the difficulty-tier name ("BASIC", "MASTER", ...) on
        /// the level row: "Result.LevelLabelRightX" → 0 = not drawn (NX shows
        /// only the numeric level).
        /// </summary>
        internal static int ResolveLevelLabelRightX(ISkinTheme theme) =>
            theme.GetInt("Result.LevelLabelRightX", 0);

        /// <summary>
        /// Color for the difficulty-tier name: "Result.LevelLabelText" → light gray.
        /// </summary>
        internal static Color ResolveLevelLabelColor(ISkinTheme theme) =>
            theme.GetColor("Result.LevelLabelText", Color.LightGray);

        /// <summary>
        /// Chart level color: "Result.LevelText" → falls back to
        /// <see cref="ResolveValueColor"/>. On the NX skin the level sits on the
        /// skill panel's dark header band rather than the bright judgement
        /// bars, so that skin pins a light color while the other values stay
        /// charcoal. Skins without the key keep their existing value color.
        /// </summary>
        internal static Color ResolveLevelColor(ISkinTheme theme) =>
            theme.GetColor("Result.LevelText", ResolveValueColor(theme));

        /// <summary>
        /// Drawn height of the FAILED banner (the large font's line spacing);
        /// 0 when no large font is loaded, which reduces the vertical-overlap
        /// test to the banner's anchor point.
        /// </summary>
        private float FailedBannerHeight => _largeFont?.LineSpacing ?? 0f;

        [ExcludeFromCodeCoverage]
        private void DrawModelText(SpriteBatch spriteBatch, ResultScreenModel model, float panelAlpha = 1.0f)
        {
            var theme = _resources.CurrentTheme ?? SkinTheme.Empty;
            var normalScale = ResolveNormalFontScale(theme);

            // Numeric texts prefer the skin's value/count fonts (Latin display
            // family baked at target size, drawn unscaled); without them the
            // NX fonts and scales apply unchanged.
            var valueFont = _valueFont ?? _normalFont;
            var valueScale = _valueFont != null ? 1.0f : normalScale;
            var scoreFont = _valueFont ?? _largeFont;
            var scoreScale = _valueFont != null ? 1.0f : ResolveScoreScale(theme);
            var countFont = _countFont ?? _smallFont;
            var valueRightX = ResolveValueRightX(theme);
            var countRightX = ResolveCountRightX(theme);
            var percentRightX = ResolvePercentRightX(theme);
            var countYOffset = ResolveCountYOffset(theme);
            var percentColor = ResolvePercentColor(theme);

            DrawValue(spriteBatch, scoreFont, model.ScoreText, ResolveScorePosition(theme),
                valueRightX, ResolveScoreColor(theme), scoreScale);

            // Metadata roles: per string the chain is the themed title/artist
            // face, then the song-title family font when its real baked
            // glyphs cover the text, then the explicit NotoSerifJP serif
            // unchecked, then the family font unchecked — measure, centering
            // and ink all stay on the chosen face. The title role face is
            // baked at its own size (scale 1.0); every other outcome keeps
            // the NX FontNormalScale shrink.
            var titleFont = DisplayText.SelectFont(model.Title, _coverageCache,
                _serifNormalFont, _normalFont, _titleFont, _normalFont);
            var titleScale = titleFont != null && ReferenceEquals(titleFont, _titleFont)
                ? 1.0f
                : normalScale;
            // Centered captions share one envelope: right of the skill
            // panel's value column (PLAY value right edge) and inside the
            // jacket panel's right edge. Wider faces squeeze X only — the
            // full title still draws, just narrower.
            var jacketPanelRightX = ResolveJacketPanelRightX(theme, _jacketPanelTexture);
            var titleCenterX = ResolveTitleCenterX(theme);
            var titleScaleX = 1f;
            var titlePosition = ResolveTitlePosition(theme);
            if (titleFont != null && !string.IsNullOrEmpty(model.Title))
            {
                var measuredTitleWidth = titleFont.MeasureString(model.Title).X * titleScale;
                titleScaleX = ResolveCaptionScaleX(theme, titleCenterX, jacketPanelRightX, measuredTitleWidth);
                titlePosition.X = ApplyCenterX(
                    titlePosition.X, titleCenterX, measuredTitleWidth * titleScaleX);
            }
            DrawText(spriteBatch, titleFont, model.Title, titlePosition, ResolveTitleColor(theme),
                new Vector2(titleScaleX * titleScale, titleScale));

            var artistFont = DisplayText.SelectFont(model.Artist, _coverageCache,
                _serifSmallFont, _smallFont, _artistFont, _smallFont);
            var artistCenterX = ResolveArtistCenterX(theme);
            var artistScaleX = 1f;
            var artistPosition = ResolveArtistPosition(theme);
            if (artistFont != null && !string.IsNullOrEmpty(model.Artist))
            {
                var measuredArtistWidth = artistFont.MeasureString(model.Artist).X;
                artistScaleX = ResolveCaptionScaleX(theme, artistCenterX, jacketPanelRightX, measuredArtistWidth);
                artistPosition.X = ApplyCenterX(
                    artistPosition.X, artistCenterX, measuredArtistWidth * artistScaleX);
            }
            DrawText(spriteBatch, artistFont, model.Artist, artistPosition, ResolveArtistColor(theme),
                new Vector2(artistScaleX, 1f));

            // The text panel keeps its save status and hit-timing rows on every run.
            DrawPlaybackGroup(spriteBatch, model, theme, panelAlpha, ShowsPlaybackProfile(theme, model));

            DrawValue(spriteBatch, valueFont, model.ChartLevelText, ResolveLevelPosition(theme),
                valueRightX, ResolveLevelColor(theme), valueScale);

            // Difficulty-tier name ("BASIC"/"MASTER"/...) beside the level value,
            // in the count font so it reads as an annotation of the number.
            var levelLabelRightX = ResolveLevelLabelRightX(theme);
            if (levelLabelRightX > 0 && model.DifficultyLabelText.Length > 0)
            {
                var labelPosition = ResolveLevelPosition(theme);
                labelPosition.Y += countYOffset;
                DrawValue(spriteBatch, countFont, model.DifficultyLabelText, labelPosition,
                    levelLabelRightX, ResolveLevelLabelColor(theme), 1.0f);
            }
            DrawValue(spriteBatch, valueFont, model.PlayingSkillText, ResolvePlayingSkillPosition(theme),
                valueRightX, ResolveValueColor(theme), valueScale);
            DrawValue(spriteBatch, valueFont, model.GameSkillText, ResolveGameSkillPosition(theme),
                valueRightX, ResolveValueColor(theme), valueScale);

            var countRows = new[]
            {
                (count: model.PerfectCountText, countPos: ResultUILayout.SkillPanel.PerfectCountPosition,
                 percent: model.PerfectPercentText, percentPos: ResultUILayout.SkillPanel.PerfectPercentPosition,
                 judgement: "Perfect"),
                (count: model.GreatCountText, countPos: ResultUILayout.SkillPanel.GreatCountPosition,
                 percent: model.GreatPercentText, percentPos: ResultUILayout.SkillPanel.GreatPercentPosition,
                 judgement: "Great"),
                (count: model.GoodCountText, countPos: ResultUILayout.SkillPanel.GoodCountPosition,
                 percent: model.GoodPercentText, percentPos: ResultUILayout.SkillPanel.GoodPercentPosition,
                 judgement: "Good"),
                (count: model.PoorCountText, countPos: ResultUILayout.SkillPanel.PoorCountPosition,
                 percent: model.PoorPercentText, percentPos: ResultUILayout.SkillPanel.PoorPercentPosition,
                 judgement: "Poor"),
                (count: model.MissCountText, countPos: ResultUILayout.SkillPanel.MissCountPosition,
                 percent: model.MissPercentText, percentPos: ResultUILayout.SkillPanel.MissPercentPosition,
                 judgement: "Miss"),
                (count: model.MaxComboText, countPos: ResultUILayout.SkillPanel.MaxComboCountPosition,
                 percent: model.MaxComboPercentText, percentPos: ResultUILayout.SkillPanel.MaxComboPercentPosition,
                 judgement: "Combo"),
            };

            foreach (var row in countRows)
            {
                DrawValue(spriteBatch, countFont, row.count,
                    new Vector2(row.countPos.X, row.countPos.Y + countYOffset),
                    countRightX, ResolveCountColor(theme, row.judgement), 1.0f);
                DrawValue(spriteBatch, countFont, row.percent,
                    new Vector2(row.percentPos.X, row.percentPos.Y + countYOffset),
                    percentRightX, percentColor, 1.0f);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawPlaybackGroup(SpriteBatch spriteBatch, ResultScreenModel model, ISkinTheme theme, float panelAlpha,
            bool showProfile)
        {
            // The whole playback group (plate + labels) shares the panel
            // reveal alpha so the light label text does not appear over the
            // bright NX background before the plate fades in.
            DrawPlaybackBackdrop(spriteBatch, model, panelAlpha);
            // Every playback row prefers the mono caption face, then the
            // song-title small font — coverage-checked, so a known-noncovering
            // face is never picked. A row whose text neither covers keeps the
            // explicit NotoSerifJP serif, then the small font unchecked: those
            // fallbacks preserve each face's explicit missing-glyph behavior
            // rather than guaranteeing coverage.
            if (showProfile)
            {
                var profileFont = DisplayText.SelectFont(model.PlaybackProfileText, _coverageCache,
                    _serifSmallFont, _smallFont, _playbackFont, _smallFont);
                DrawText(
                    spriteBatch,
                    profileFont,
                    model.PlaybackProfileText,
                    ResolvePlaybackProfilePosition(theme),
                    ResultUILayout.PlaybackPresentation.ProfileColor * panelAlpha);
                var scoreBucketFont = DisplayText.SelectFont(model.ScoreBucketText, _coverageCache,
                    _serifSmallFont, _smallFont, _playbackFont, _smallFont);
                DrawText(
                    spriteBatch,
                    scoreBucketFont,
                    model.ScoreBucketText,
                    ResolvePlaybackScoreBucketPosition(theme),
                    ResultUILayout.PlaybackPresentation.ScoreBucketColor * panelAlpha);
            }
            // The persisted failure detail rides inline after the FAILED
            // status text, truncated to the row's remaining pixel width —
            // the two-line guidance block below holds the retry instruction
            // only, so the detail stays visible instead of being clipped.
            // The row's face is chosen from the UNTRUNCATED status + separator
            // + error probe, so an unsupported error character forces the
            // serif fallback even when truncation would have dropped it;
            // status, separator, truncation and ink then share that face.
            var saveStatusText = model.SaveStatusText;
            var saveRowFont = DisplayText.SelectFont(
                model.SaveErrorText.Length > 0
                    ? $"{saveStatusText} · {model.SaveErrorText}"
                    : saveStatusText,
                _coverageCache,
                _serifSmallFont,
                _smallFont,
                _playbackFont,
                _smallFont);
            if (saveRowFont != null && model.SaveErrorText.Length > 0)
            {
                var statusPosition = ResolvePlaybackSaveStatusPosition(theme);
                var errorBudget = ResolvePlaybackBackdropBounds(theme, hasGuidance: true, FailedBannerHeight, model.PlateKind).Right
                    - ResultUILayout.PlaybackPresentation.BackdropPadding
                    - statusPosition.X
                    - saveRowFont.MeasureString(saveStatusText).X
                    - saveRowFont.MeasureString(" · ").X;
                var saveErrorText = TextHelper.TruncateToWidth(model.SaveErrorText, errorBudget, saveRowFont);
                if (!string.IsNullOrEmpty(saveErrorText))
                    saveStatusText = $"{saveStatusText} · {saveErrorText}";
            }
            DrawText(
                spriteBatch,
                saveRowFont,
                saveStatusText,
                ResolvePlaybackSaveStatusPosition(theme),
                ResolveSaveStatusColor(model.SavePresentation.State) * panelAlpha);
            if (!string.IsNullOrEmpty(model.SaveGuidanceText))
            {
                var guidanceFont = DisplayText.SelectFont(model.SaveGuidanceText, _coverageCache,
                    _serifSmallFont, _smallFont, _playbackFont, _smallFont);
                guidanceFont?.DrawStringWrapped(
                    spriteBatch,
                    model.SaveGuidanceText,
                    ResolvePlaybackSaveGuidanceBounds(theme, FailedBannerHeight, model.PlateKind),
                    ResultUILayout.PlaybackPresentation.GuidanceColor * panelAlpha);
            }
            else if (model.HitTimingText.Length > 0)
            {
                var timingFont = DisplayText.SelectFont(model.HitTimingText, _coverageCache,
                    _serifSmallFont, _smallFont, _playbackFont, _smallFont);
                if (timingFont != null)
                {
                    var timingPosition = ResolvePlaybackHitTimingPosition(theme);
                    var timingBudget = ResolvePlaybackBackdropBounds(
                            theme, hasGuidance: false, FailedBannerHeight, model.PlateKind, hasHitTiming: true).Right
                        - ResultUILayout.PlaybackPresentation.BackdropPadding
                        - timingPosition.X;
                    DrawText(
                        spriteBatch,
                        timingFont,
                        TextHelper.TruncateToWidth(model.HitTimingText, timingBudget, timingFont),
                        timingPosition,
                        ResultUILayout.PlaybackPresentation.HitTimingColor * panelAlpha);
                }
            }
        }

        /// <summary>
        /// "Result.PanelStyle" → "bitmap": NX draws every panel value with the skin's
        /// bitmap numerals (7_Ratenumber_s/l, 7_LevelNumber, 7_score numbersGD), the
        /// player name in the top band and a rotated jacket. "text" keeps the font-drawn
        /// ledger for skins whose panel art is laid out for it (CX Neon).
        /// </summary>
        internal static bool UsesBitmapPanel(ISkinTheme theme) =>
            !string.Equals(
                theme.GetString("Result.PanelStyle", "bitmap")?.Trim(),
                "text",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// NX only mentions a changed play speed; CX also needs room for a save in
        /// progress (input waits for it) or a failed one, and for the average hit timing
        /// used to tune Input Adjust (NX's fast/slow counts carry no signed average).
        /// "Result.ShowDefaultPlaybackProfile" keeps the group on screen always.
        /// </summary>
        internal static bool ShouldShowPlaybackGroup(ISkinTheme theme, ResultScreenModel model) =>
            ShowsPlaybackProfile(theme, model)
            || model.SavePresentation.State is ResultSaveState.Saving or ResultSaveState.Failed
            || model.HitTimingText.Length > 0;

        /// <summary>
        /// The speed/pitch profile and score-bucket captions only appear for a changed
        /// speed or pitch, on both panel styles; "Result.ShowDefaultPlaybackProfile"
        /// keeps them for default runs.
        /// </summary>
        internal static bool ShowsPlaybackProfile(ISkinTheme theme, ResultScreenModel model) =>
            theme.GetBool("Result.ShowDefaultPlaybackProfile", false)
            || !PlaybackProfileFormatter.IsDefault(model.Summary.PlaySpeedPercent, model.Summary.PitchSemitones);

        /// <summary>NX's four-column judgement count, without the gameplay HUD's 9999 cap.</summary>
        internal static string FormatResultCount(int count) =>
            string.Format(CultureInfo.InvariantCulture, "{0,4:###0}", Math.Max(0, count));

        /// <summary>Advance that fits a count run into NX's four cells (narrower past four digits).</summary>
        internal static float ResolveCountAdvance(int length, float cellAdvance = NxResultGlyphs.SmallAdvance) =>
            length > CountCells ? cellAdvance * CountCells / length : cellAdvance;

        /// <summary>Horizontal scale that fits fallback text of <paramref name="width"/> into four cells.</summary>
        internal static float ResolveCountTextScale(float width, float cellAdvance = NxResultGlyphs.SmallAdvance) =>
            width > cellAdvance * CountCells ? cellAdvance * CountCells / width : 1f;

        private const int CountCells = 4;

        /// <summary>
        /// Rotated jacket centre: NX Translation(-28, -94.5) then RotationZ(0.3) in its
        /// screen-centred, y-up space.
        /// </summary>
        internal static readonly Vector2 NxJacketCenter = new(641.18f, 458.55f);
        internal const float NxJacketRotation = -0.3f;
        internal const float NxJacketSize = 245f;

        [ExcludeFromCodeCoverage]
        private void DrawRotatedPreview(SpriteBatch spriteBatch)
        {
            if (_previewTexture == null || _previewTexture.Width <= 0 || _previewTexture.Height <= 0)
                return;

            float scale = Math.Min(NxJacketSize / _previewTexture.Width, NxJacketSize / _previewTexture.Height);
            _previewTexture.Draw(spriteBatch, NxJacketCenter, new Vector2(scale, scale), NxJacketRotation,
                new Vector2(_previewTexture.Width / 2f, _previewTexture.Height / 2f));
        }

        /// <summary>
        /// NX CActResultParameterPanel: bitmap numerals at fixed offsets from the panel
        /// origin, the score top-left, and edge-drawn title/artist under the jacket.
        /// A missing numeral sheet falls back to the value font at the same spot.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawNxPanel(SpriteBatch spriteBatch, ResultScreenModel model, float panelAlpha)
        {
            var theme = _resources.CurrentTheme ?? SkinTheme.Empty;
            var summary = model.Summary;
            var origin = ResultUILayout.SkillPanel.PanelPosition.ToPoint();
            var textColor = Color.White * panelAlpha;
            var valueFont = _valueFont ?? _normalFont;
            var countFont = _countFont ?? _smallFont;

            DrawNxScore(spriteBatch, summary.Score, panelAlpha);

            if (_normalFont != null)
            {
                var namePosition = EdgeText.NxPosition(_normalFont,
                    (origin + NxResultGlyphs.Offsets.PlayerName).ToVector2(), NxResultGlyphs.SongInfo.PlayerNamePointSize);
                float nameScale = EdgeText.ScaleForPointSize(_normalFont, NxResultGlyphs.SongInfo.PlayerNamePointSize);
                _normalFont.DrawString(spriteBatch, ResolvePlayerName(theme), namePosition, textColor,
                    0f, Vector2.Zero, new Vector2(nameScale, nameScale), SpriteEffects.None, 0f);
            }

            var rows = new[]
            {
                summary.PerfectCount, summary.GreatCount, summary.GoodCount,
                summary.PoorCount, summary.MissCount, summary.MaxCombo
            };
            for (int i = 0; i < rows.Length; i++)
            {
                int y = origin.Y + NxResultGlyphs.Offsets.FirstRowY + i * NxResultGlyphs.Offsets.RowSpacing;
                DrawSmallRun(spriteBatch, FormatResultCount(rows[i]),
                    new Vector2(origin.X + NxResultGlyphs.Offsets.CountX, y), countFont, textColor, fitToCells: true);
                DrawSmallRun(spriteBatch, SkillPanelDisplay.FormatJudgementPercent(rows[i], summary.TotalNotes),
                    new Vector2(origin.X + NxResultGlyphs.Offsets.PercentX, y), countFont, textColor);
            }

            if (summary.PlayingSkill >= 100.0 && _skillMaxTexture != null)
            {
                _skillMaxTexture.Draw(spriteBatch, (origin + NxResultGlyphs.Offsets.SkillMax).ToVector2());
            }
            else
            {
                DrawLargeRun(spriteBatch, SkillPanelDisplay.FormatSkillText(summary.PlayingSkill),
                    (origin + NxResultGlyphs.Offsets.Achievement).ToVector2(), valueFont, textColor);
                _ratePercentTexture?.Draw(spriteBatch, (origin + NxResultGlyphs.Offsets.AchievementPercent).ToVector2());
            }

            DrawLargeRun(spriteBatch, SkillPanelDisplay.FormatSkillText(summary.GameSkill),
                (origin + NxResultGlyphs.Offsets.GameSkill).ToVector2(), valueFont, textColor);

            _difficultyBadgeTexture?.Draw(spriteBatch, (origin + NxResultGlyphs.Offsets.DifficultyBadge).ToVector2(),
                SkillPanelDisplay.GetDifficultyPanelSourceRect(model.DifficultyLabelText));
            if (model.ChartLevelText != "--")
                DrawLevelRun(spriteBatch, model.ChartLevelText,
                    (origin + NxResultGlyphs.Offsets.Level).ToVector2(), valueFont, textColor);

            _progressPanelTexture?.Draw(spriteBatch, (origin + NxResultGlyphs.Offsets.ProgressPanel).ToVector2());

            if (summary.FastCount + summary.SlowCount > 0)
            {
                DrawLagRun(spriteBatch, FormatResultCount(summary.FastCount),
                    origin + NxResultGlyphs.Offsets.FastCountRight, red: false, countFont, textColor);
                DrawLagRun(spriteBatch, FormatResultCount(summary.SlowCount),
                    origin + NxResultGlyphs.Offsets.SlowCountRight, red: true, countFont, Color.Red * panelAlpha);
            }

            DrawNxSongInfo(spriteBatch, model, panelAlpha);

            if (ShouldShowPlaybackGroup(theme, model))
                DrawPlaybackGroup(spriteBatch, model, theme, panelAlpha, ShowsPlaybackProfile(theme, model));
        }

        /// <summary>
        /// Player name in the panel's top band: "Result.PlayerName" → NX "GUEST".
        /// </summary>
        internal static string ResolvePlayerName(ISkinTheme theme)
        {
            var name = theme.GetString("Result.PlayerName", string.Empty);
            return string.IsNullOrWhiteSpace(name) ? "GUEST" : name.Trim();
        }

        /// <summary>NX "{0,7:######0}" score: leading blanks, not zeros.</summary>
        internal static string FormatNxScore(int score) =>
            string.Format(CultureInfo.InvariantCulture, "{0,7:######0}", Math.Clamp(score, 0, 9_999_999));

        [ExcludeFromCodeCoverage]
        private void DrawNxScore(SpriteBatch spriteBatch, int score, float panelAlpha)
        {
            var text = FormatNxScore(score);
            if (_scoreDigitsTexture == null)
            {
                DrawText(spriteBatch, _valueFont ?? _largeFont, text.TrimStart(),
                    NxResultGlyphs.Score.Origin.ToVector2(), Color.White * panelAlpha);
                return;
            }

            for (int i = 0; i < text.Length; i++)
            {
                var source = NxResultGlyphs.ScoreSource(text[i]);
                if (source.HasValue)
                    _scoreDigitsTexture.Draw(spriteBatch,
                        new Vector2(NxResultGlyphs.Score.Origin.X + i * NxResultGlyphs.Score.Advance,
                            NxResultGlyphs.Score.Origin.Y),
                        source.Value);
            }

            _scoreDigitsTexture.Draw(spriteBatch, NxResultGlyphs.Score.LabelPosition.ToVector2(),
                NxResultGlyphs.Score.LabelSource);
        }

        [ExcludeFromCodeCoverage]
        private void DrawSmallRun(SpriteBatch spriteBatch, string text, Vector2 position, IFont? fallbackFont,
            Color fallbackColor, bool fitToCells = false)
        {
            if (_rateSmallTexture == null)
            {
                if (fitToCells)
                    DrawFittedCountText(spriteBatch, fallbackFont, text.Trim(), position, fallbackColor,
                        NxResultGlyphs.SmallAdvance, rightAlign: false);
                else
                    DrawText(spriteBatch, fallbackFont, text.Trim(), position, fallbackColor);
                return;
            }

            float advance = fitToCells ? ResolveCountAdvance(text.Length) : NxResultGlyphs.SmallAdvance;
            float glyphScale = advance / NxResultGlyphs.SmallAdvance;
            foreach (var ch in text)
            {
                var source = NxResultGlyphs.SmallRateSource(ch);
                if (source.HasValue)
                {
                    if (glyphScale < 1f)
                        _rateSmallTexture.Draw(spriteBatch,
                            new Rectangle((int)position.X, (int)position.Y,
                                (int)MathF.Round(source.Value.Width * glyphScale), source.Value.Height),
                            source.Value, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                    else
                        _rateSmallTexture.Draw(spriteBatch, position, source.Value);
                }
                position.X += advance;
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawLargeRun(SpriteBatch spriteBatch, string text, Vector2 position, IFont? fallbackFont, Color fallbackColor)
        {
            if (_rateLargeTexture == null)
            {
                DrawText(spriteBatch, fallbackFont, text.Trim(), position, fallbackColor);
                return;
            }

            foreach (var ch in text)
            {
                var source = NxResultGlyphs.LargeRateSource(ch);
                if (source.HasValue)
                    _rateLargeTexture.Draw(spriteBatch, position, source.Value);
                position.X += NxResultGlyphs.LargeRateAdvance(ch);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawLevelRun(SpriteBatch spriteBatch, string text, Vector2 position, IFont? fallbackFont, Color fallbackColor)
        {
            if (_levelDigitsTexture == null)
            {
                DrawText(spriteBatch, fallbackFont, text, position, fallbackColor);
                return;
            }

            foreach (var ch in text)
            {
                var source = NxResultGlyphs.LevelSource(ch);
                if (source.HasValue)
                    _levelDigitsTexture.Draw(spriteBatch, position, source.Value);
                position.X += NxResultGlyphs.LevelAdvanceFor(ch);
            }
        }

        /// <summary>
        /// NX tDrawLagCounterText: right-justified, 15px per digit, fitted into four cells.
        /// Without the lag sheet the count is drawn as text in the same four cells.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawLagRun(SpriteBatch spriteBatch, string text, Point rightTop, bool red,
            IFont? fallbackFont, Color fallbackColor)
        {
            if (_lagNumbersTexture == null)
            {
                DrawFittedCountText(spriteBatch, fallbackFont, text.Trim(), rightTop.ToVector2(), fallbackColor,
                    NxResultGlyphs.LagAdvance, rightAlign: true);
                return;
            }

            float advance = ResolveCountAdvance(text.Length, NxResultGlyphs.LagAdvance);
            float glyphScale = advance / NxResultGlyphs.LagAdvance;
            float x = rightTop.X;
            for (int i = text.Length - 1; i >= 0; i--)
            {
                var source = NxResultGlyphs.LagSource(text[i], red);
                if (source.HasValue)
                {
                    int width = (int)MathF.Round(source.Value.Width * glyphScale);
                    _lagNumbersTexture.Draw(spriteBatch,
                        new Rectangle((int)MathF.Round(x) - width, rightTop.Y, width, source.Value.Height),
                        source.Value, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                }
                x -= advance;
            }
        }

        /// <summary>Count text squeezed horizontally into four cells of <paramref name="cellAdvance"/>.</summary>
        [ExcludeFromCodeCoverage]
        private static void DrawFittedCountText(SpriteBatch spriteBatch, IFont? font, string text, Vector2 position,
            Color color, float cellAdvance, bool rightAlign)
        {
            if (font == null || string.IsNullOrEmpty(text))
                return;

            float width = font.MeasureString(text).X;
            float scale = ResolveCountTextScale(width, cellAdvance);
            if (rightAlign)
                position.X -= width * scale;
            font.DrawString(spriteBatch, text, position, color, 0f, Vector2.Zero, new Vector2(scale, 1f),
                SpriteEffects.None, 0f);
        }

        [ExcludeFromCodeCoverage]
        private void DrawNxSongInfo(SpriteBatch spriteBatch, ResultScreenModel model, float panelAlpha)
        {
            if (_normalFont == null)
                return;

            // The bitmap panel keeps NX's single song-title face; a string it
            // cannot cover moves to the explicit NotoSerifJP serif, then the
            // same family font unchecked. The unchecked fallbacks preserve
            // each face's explicit missing-glyph behavior — they are not
            // coverage guarantees.
            var theme = _resources.CurrentTheme ?? SkinTheme.Empty;
            var fill = Color.Black * panelAlpha;
            var edge = Color.White * panelAlpha;
            var titleFace = DisplayText.SelectFont(model.Title, _coverageCache,
                _serifNormalFont, _normalFont, _normalFont);
            var artistFace = DisplayText.SelectFont(model.Artist, _coverageCache,
                _serifSmallFont, _normalFont, _normalFont);
            EdgeText.Draw(spriteBatch, titleFace!, model.Title,
                EdgeText.NxPosition(titleFace!, ResolveTitlePosition(theme), NxResultGlyphs.SongInfo.TitlePointSize),
                EdgeText.ScaleForPointSize(titleFace!, NxResultGlyphs.SongInfo.TitlePointSize),
                ResultUILayout.SongInfo.MaxWidth, fill, edge, NxResultGlyphs.SongInfo.EdgeThickness);
            EdgeText.Draw(spriteBatch, artistFace!, model.Artist,
                EdgeText.NxPosition(artistFace!, ResolveArtistPosition(theme), NxResultGlyphs.SongInfo.ArtistPointSize),
                EdgeText.ScaleForPointSize(artistFace!, NxResultGlyphs.SongInfo.ArtistPointSize),
                ResultUILayout.SongInfo.MaxWidth, fill, edge, NxResultGlyphs.SongInfo.EdgeThickness);
        }

        /// <summary>
        /// Dark plate behind the playback group text (bright NX truss art);
        /// drawn before the rows. The pixel texture is borrowed, so this is a
        /// no-op when it was not supplied.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private void DrawPlaybackBackdrop(SpriteBatch spriteBatch, ResultScreenModel model, float panelAlpha = 1.0f)
        {
            if (spriteBatch == null || _playbackBackdropTexture == null)
                return;

            var theme = _resources.CurrentTheme ?? SkinTheme.Empty;
            spriteBatch.Draw(
                _playbackBackdropTexture,
                ResolvePlaybackBackdropBounds(theme, !string.IsNullOrEmpty(model.SaveGuidanceText), FailedBannerHeight, model.PlateKind,
                    hasHitTiming: model.HitTimingText.Length > 0),
                ResultUILayout.PlaybackPresentation.BackdropColor * panelAlpha);
        }

        internal static Color ResolveSaveStatusColor(ResultSaveState state)
        {
            return state switch
            {
                ResultSaveState.Saving => ResultUILayout.PlaybackPresentation.SavingColor,
                ResultSaveState.Saved => ResultUILayout.PlaybackPresentation.SavedColor,
                ResultSaveState.Failed => ResultUILayout.PlaybackPresentation.FailedColor,
                _ => ResultUILayout.PlaybackPresentation.NotStartedColor
            };
        }

        /// <summary>
        /// Draws a value text left-aligned at <paramref name="position"/>, or
        /// with its right edge anchored to <paramref name="rightX"/> when the
        /// skin sets one.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private static void DrawValue(SpriteBatch spriteBatch, IFont? font, string text,
            Vector2 position, int rightX, Color color, float scale)
        {
            if (font == null || string.IsNullOrEmpty(text))
                return;

            position.X = ApplyRightX(position.X, rightX, font.MeasureString(text).X * scale);
            DrawText(spriteBatch, font, text, position, color, scale);
        }

        [ExcludeFromCodeCoverage]
        private static void DrawText(SpriteBatch spriteBatch, IFont? font, string text, Vector2 position, Color color)
        {
            if (font == null || string.IsNullOrEmpty(text))
                return;

            font.DrawString(spriteBatch, text, position, color);
        }

        [ExcludeFromCodeCoverage]
        private static void DrawText(SpriteBatch spriteBatch, IFont? font, string text, Vector2 position, Color color, float scale) =>
            DrawText(spriteBatch, font, text, position, color, new Vector2(scale, scale));

        /// <summary>
        /// Non-uniform variant for captions compressed horizontally only:
        /// <paramref name="scale"/> is (horizontal, vertical); (1,1) keeps the
        /// plain 4-argument draw every other caller relies on.
        /// </summary>
        [ExcludeFromCodeCoverage]
        private static void DrawText(SpriteBatch spriteBatch, IFont? font, string text, Vector2 position, Color color, Vector2 scale)
        {
            if (font == null || string.IsNullOrEmpty(text))
                return;

            if (scale == Vector2.One)
            {
                font.DrawString(spriteBatch, text, position, color);
                return;
            }

            font.DrawString(spriteBatch, text, position, color,
                0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static string? GetRankTexturePath(ResultRank rank)
        {
            return rank switch
            {
                ResultRank.SS => TexturePath.ResultRankSS,
                ResultRank.S => TexturePath.ResultRankS,
                ResultRank.A => TexturePath.ResultRankA,
                ResultRank.B => TexturePath.ResultRankB,
                ResultRank.C => TexturePath.ResultRankC,
                ResultRank.D => TexturePath.ResultRankD,
                ResultRank.E => TexturePath.ResultRankE,
                ResultRank.F => TexturePath.ResultRankF,
                _ => null
            };
        }

        private static string? GetRankBackgroundPath(ResultRank rank)
        {
            return rank switch
            {
                ResultRank.SS => TexturePath.ResultBackgroundRankSS,
                ResultRank.S => TexturePath.ResultBackgroundRankS,
                ResultRank.A => TexturePath.ResultBackgroundRankA,
                ResultRank.B => TexturePath.ResultBackgroundRankB,
                ResultRank.C => TexturePath.ResultBackgroundRankC,
                ResultRank.D => TexturePath.ResultBackgroundRankD,
                ResultRank.E => TexturePath.ResultBackgroundRankE,
                ResultRank.F => TexturePath.ResultBackgroundRankE, // F reuses the existing E background.
                _ => null
            };
        }

        private static string GetPlateTexturePath(ResultPlateKind plateKind)
        {
            return plateKind switch
            {
                ResultPlateKind.Excellent => TexturePath.ResultPlateExcellent,
                ResultPlateKind.FullCombo => TexturePath.ResultPlateFullCombo,
                ResultPlateKind.StageCleared => TexturePath.ResultPlateStageCleared,
                _ => TexturePath.ResultPlateStageCleared
            };
        }
    }
}
