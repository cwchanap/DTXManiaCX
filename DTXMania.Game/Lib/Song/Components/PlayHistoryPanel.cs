using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Song.Components
{
    /// <summary>
    /// DTXManiaNX-style five-row play history panel for song selection.
    /// </summary>
    public sealed class PlayHistoryPanel : UIElement
    {
        private ITexture? _panelTexture;
        private SpriteFont? _font;
        private IFont? _managedFont;
        private IResourceManager? _resourceManager;
        private string[] _historyLines = Array.Empty<string>();
        private SongListNode? _song;
        private int _difficulty;
        private object? _shownScores;

        /// <summary>
        /// Exact play-speed profile used by the compatibility update overload.
        /// </summary>
        public int PlaySpeedPercent { get; set; } = PlaySpeedRange.Default;

        /// <summary>
        /// Row text color: "SongSelect.HistoryText" → "UI.TextPrimary" → the NX
        /// default (yellow), so themeless skins render exactly as before.
        /// </summary>
        internal static Color ResolveHistoryTextColor(ISkinTheme theme) =>
            theme.GetColor("SongSelect.HistoryText",
                theme.GetColor("UI.TextPrimary", DTXManiaVisualTheme.FontEffects.DefaultTextColor));

        /// <summary>
        /// Whether a song with no recorded plays hides the panel entirely. NX
        /// leaves the empty frame on screen; skins can drop it so the song wheel
        /// isn't covered by a caption with nothing under it.
        /// </summary>
        internal static bool ResolveHideWhenEmpty(ISkinTheme theme) =>
            bool.TryParse(theme.GetString("SongSelect.HideEmptyHistoryPanel", "false"), out var hide) && hide;

        internal static bool ShouldShowPanel(int rowCount, bool hideWhenEmpty) =>
            rowCount > 0 || !hideWhenEmpty;

        public PlayHistoryPanel()
        {
            Position = SongSelectionUILayout.PlayHistoryPanel.Position;
            Size = SongSelectionUILayout.PlayHistoryPanel.Size;
            Visible = false;
        }

        /// <summary>
        /// Font used for rendering history rows. Assigning this also derives the
        /// underlying <c>SpriteFont</c>, so this is the single source of truth for
        /// text rendering. There is intentionally no separate raw <c>Font</c>
        /// setter to avoid a dual-source-of-truth where one setter could silently
        /// shadow the other.
        /// </summary>
        public IFont? ManagedFont
        {
            get => _managedFont;
            set
            {
                _managedFont = value;
                _font = value?.SpriteFont;
            }
        }

        public float TextScale { get; set; } = SongSelectionUILayout.PlayHistoryPanel.FontScale;

        public void Initialize(IResourceManager resourceManager)
        {
            ReleaseTexture();
            _resourceManager = resourceManager;

            if (resourceManager == null)
                return;

            try
            {
                _panelTexture = resourceManager.LoadTexture(TexturePath.PlayHistoryPanel);
            }
            catch (Exception)
            {
                _panelTexture = null;
            }
        }

        /// <summary>
        /// Refreshes the displayed history for the given song/difficulty. Passing
        /// <c>null</c> (or a non-score node) clears and hides the panel. The
        /// parameter is nullable by contract because the selection pipeline can
        /// signal "nothing selected" with null.
        /// </summary>
        public void UpdateSongInfo(SongListNode? song, int difficulty)
        {
            UpdateSongInfo(song, difficulty, PlaySpeedPercent);
        }

        /// <summary>
        /// Refreshes history from one exact speed variant. Missing variants are
        /// displayed as unplayed and never borrow the default-speed history.
        /// </summary>
        public void UpdateSongInfo(
            SongListNode? song,
            int difficulty,
            int playSpeedPercent)
        {
            PlaySpeedPercent = playSpeedPercent;
            _song = song;
            _difficulty = difficulty;
            _shownScores = song?.ScoreVariants;

            if (song == null || song.Type != NodeType.Score)
            {
                ClearHistory();
                return;
            }

            var score = ResolveScore(song, difficulty, playSpeedPercent);
            if (score == null)
            {
                ClearHistory();
                return;
            }

            // Render imported/CX history rows verbatim; do not rewrite the status text.
            _historyLines = score.PlayHistoryLines?
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Take(SongSelectionUILayout.PlayHistoryPanel.MaxRows)
                .ToArray() ?? Array.Empty<string>();

            Visible = ShouldShowPanel(_historyLines.Length,
                ResolveHideWhenEmpty(_resourceManager?.CurrentTheme ?? SkinTheme.Empty));
        }

        /// <summary>Shows a run that was saved while its song is already on the panel.</summary>
        protected override void OnUpdate(double deltaTime)
        {
            base.OnUpdate(deltaTime);
            if (_song != null && !ReferenceEquals(_song.ScoreVariants, _shownScores))
                UpdateSongInfo(_song, _difficulty);
        }

        internal static Entities.SongScore? ResolveScore(
            SongListNode? song,
            int difficulty,
            int playSpeedPercent)
        {
            if (song == null)
                return null;

            // History belongs to the chart GetCurrentDifficultyChart plays;
            // its score slot can differ from the raw cursor (HPA-732).
            var scoreIndex = song.ResolveEffectiveDifficultyIndex(difficulty);
            return playSpeedPercent == PlaySpeedRange.Default
                ? song.GetScore(scoreIndex)
                : song.GetScore(scoreIndex, playSpeedPercent);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                ReleaseTexture();

            base.Dispose(disposing);
        }

        private void ClearHistory()
        {
            _historyLines = Array.Empty<string>();
            Visible = false;
        }

        private void ReleaseTexture()
        {
            _panelTexture?.RemoveReference();
            _panelTexture = null;
        }

        [ExcludeFromCodeCoverage]
        protected override void OnDraw(SpriteBatch spriteBatch, double deltaTime)
        {
            if (!Visible)
                return;

            var origin = AbsolutePosition;

            if (_panelTexture != null)
            {
                try
                {
                    _panelTexture.Draw(spriteBatch, origin);
                }
                catch (ObjectDisposedException)
                {
                    // The background texture was disposed out from under us (texture-
                    // lifecycle defect). Release our handle so we stop trying to draw a
                    // dead texture, and surface the condition so it isn't invisible.
                    ReleaseTexture();
                }
            }

            var textOrigin = new Vector2(
                origin.X + SongSelectionUILayout.PlayHistoryPanel.TextOffsetX,
                origin.Y + SongSelectionUILayout.PlayHistoryPanel.TextOffsetY);

            for (int i = 0; i < _historyLines.Length; i++)
            {
                DrawText(
                    spriteBatch,
                    _historyLines[i],
                    textOrigin + new Vector2(0, i * SongSelectionUILayout.PlayHistoryPanel.RowSpacing));
            }

            base.OnDraw(spriteBatch, deltaTime);
        }

        [ExcludeFromCodeCoverage]
        private void DrawText(SpriteBatch spriteBatch, string text, Vector2 position)
        {
            if (spriteBatch == null || string.IsNullOrWhiteSpace(text))
                return;

            var shadow = position + DTXManiaVisualTheme.FontEffects.DefaultShadowOffset;
            var scale = new Vector2(TextScale);
            var textColor = ResolveHistoryTextColor(_resourceManager?.CurrentTheme ?? SkinTheme.Empty);
            if (_font != null)
            {
                spriteBatch.DrawString(_font, text, shadow, DTXManiaVisualTheme.FontEffects.DefaultShadowColor,
                    0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                spriteBatch.DrawString(_font, text, position, textColor,
                    0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
            else if (_managedFont != null)
            {
                _managedFont.DrawString(spriteBatch, text, shadow, DTXManiaVisualTheme.FontEffects.DefaultShadowColor,
                    0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                _managedFont.DrawString(spriteBatch, text, position, textColor,
                    0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
        }
    }
}
