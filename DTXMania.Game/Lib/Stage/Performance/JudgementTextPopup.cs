using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Individual judgement text popup that displays and animates
    /// Spawns on JudgementEvent and fades out over 0.6s while rising 30px
    /// </summary>
    public class JudgementTextPopup
    {
        #region Fields

        private readonly string _text;
        private readonly Vector2 _initialPosition;
        private readonly float _riseDistance;
        private readonly JudgementType? _judgementType;
        private float _alpha;
        private float _yOffset;
        private float _elapsedTime;
        private bool _isActive;

        // Animation constants
        private const float FadeDuration = 0.6f; // 0.6 seconds
        private const float RiseDistance = 30f;  // 30 pixels

        #endregion

        #region Properties

        public string Text => _text;
        public float Alpha => _alpha;
        public float YOffset => _yOffset;
        public bool IsActive => _isActive;
        public Vector2 CurrentPosition => new Vector2(_initialPosition.X, _initialPosition.Y - _yOffset);

        /// <summary>
        /// The judgement this popup was spawned for, when the caller supplied it.
        /// Popup color keys off this semantic type, never the display text.
        /// </summary>
        public JudgementType? JudgementType => _judgementType;

        #endregion

        #region Constructor

        public JudgementTextPopup(string text, Vector2 position, float riseDistance = RiseDistance, JudgementType? judgementType = null)
        {
            _text = text ?? string.Empty;
            _initialPosition = position;
            _riseDistance = riseDistance;
            _judgementType = judgementType;
            _alpha = 1.0f;
            _yOffset = 0f;
            _elapsedTime = 0f;
            _isActive = true;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Update the popup animation
        /// </summary>
        /// <param name="deltaTime">Time elapsed since last update</param>
        /// <returns>True if popup is still active, false if completed</returns>
        public bool Update(double deltaTime)
        {
            if (!_isActive)
                return false;

            _elapsedTime += (float)deltaTime;

            // Calculate progress (0.0 to 1.0)
            float progress = _elapsedTime / FadeDuration;

            if (progress >= 1.0f)
            {
                // Animation complete
                _isActive = false;
                _alpha = 0f;
                _yOffset = _riseDistance;
                return false;
            }

            // Update alpha (fade out)
            _alpha = 1.0f - progress;

            // Update y offset (rise up)
            _yOffset = progress * _riseDistance;

            return true;
        }

        #endregion
    }

    /// <summary>
    /// Manages all judgement text popups for the performance stage
    /// Spawns popups on JudgementEvents and handles their lifecycle
    /// </summary>
    public class JudgementTextPopupManager : IDisposable
    {
        #region Fields

        private readonly List<JudgementTextPopup> _activePopups;
        private readonly IFont? _font;
        private readonly IResourceManager _resourceManager;
        private readonly Action<IFont, SpriteBatch, string, int, int, Color> _drawText;
        private bool _disposed = false;

        // Text display strings for judgement types. internal (HPA-509) so the Tab HUD
        // reuses the exact wording — including Poor — without copying; never mutated.
        internal static readonly Dictionary<JudgementType, string> JudgementTexts = new Dictionary<JudgementType, string>
        {
            { JudgementType.Perfect, "Perfect" },
            { JudgementType.Great, "Great" },
            { JudgementType.Good, "Good" },
            { JudgementType.Poor, "Poor" },
            { JudgementType.Miss, "Miss" }
        };

        #endregion

        #region Constructor

        public JudgementTextPopupManager(GraphicsDevice graphicsDevice, IResourceManager resourceManager)
            : this(resourceManager, LoadJudgementFont(graphicsDevice, resourceManager))
        {
        }

        internal JudgementTextPopupManager(IResourceManager resourceManager)
            : this(resourceManager, LoadJudgementFontFromResources(resourceManager))
        {
        }

        internal static JudgementTextPopupManager CreateForTesting(
            GraphicsDevice graphicsDevice,
            IResourceManager resourceManager,
            IFont? font = null,
            List<JudgementTextPopup>? activePopups = null,
            bool disposed = false,
            Action<IFont, SpriteBatch, string, int, int, Color>? drawText = null)
        {
            ArgumentNullException.ThrowIfNull(graphicsDevice);
            var manager = new JudgementTextPopupManager(resourceManager, font, activePopups, drawText);
            if (disposed)
            {
                manager.Dispose();
            }

            return manager;
        }

        private JudgementTextPopupManager(
            IResourceManager resourceManager,
            IFont? font,
            List<JudgementTextPopup>? activePopups = null,
            Action<IFont, SpriteBatch, string, int, int, Color>? drawText = null)
        {
            _resourceManager = resourceManager ?? throw new ArgumentNullException(nameof(resourceManager));
            _activePopups = activePopups ?? new List<JudgementTextPopup>();
            _font = font;
            _drawText = drawText ?? DrawTextWithFont;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Spawn a judgement text popup for a judgement event
        /// </summary>
        /// <param name="judgementEvent">The judgement event that occurred</param>
        public void SpawnPopup(JudgementEvent judgementEvent)
        {
            if (_disposed || judgementEvent == null)
                return;

            // Get the text for this judgement type
            if (JudgementTexts.TryGetValue(judgementEvent.Type, out var text))
            {
                var popup = new JudgementTextPopup(
                    text,
                    GetPopupPosition(judgementEvent.Lane, text),
                    judgementType: judgementEvent.Type);
                _activePopups.Add(popup);
            }
            else
            {
            }
        }

        /// <summary>
        /// Update all active popups
        /// </summary>
        /// <param name="deltaTime">Time elapsed since last update</param>
        public void Update(double deltaTime)
        {
            if (_disposed)
                return;

            // Update all popups and remove completed ones
            for (int i = _activePopups.Count - 1; i >= 0; i--)
            {
                if (!_activePopups[i].Update(deltaTime))
                {
                    _activePopups.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Draw all active popups
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        public void Draw(SpriteBatch spriteBatch)
        {
            if (_disposed || spriteBatch == null || _font == null)
                return;

            foreach (var popup in _activePopups)
            {
                if (popup.IsActive && popup.Alpha > 0f)
                {
                    // Color keys off the originating judgement type, not the text.
                    var color = GetJudgementColor(popup.JudgementType);

                    // Apply alpha fade
                    color = color * popup.Alpha;

                    // Draw the text at the current position
                    var position = popup.CurrentPosition;
                    _drawText(_font, spriteBatch, popup.Text, (int)position.X, (int)position.Y, color);
                }
            }
        }

        /// <summary>
        /// Clear all active popups
        /// </summary>
        public void ClearAll()
        {
            _activePopups.Clear();
        }

        /// <summary>
        /// Get the number of active popups
        /// </summary>
        public int ActivePopupCount => _activePopups.Count;

        #endregion

        #region Private Methods

        /// <summary>
        /// Top-left of a fallback word: centered on the lane's NX judge text row,
        /// the same row the sprite text and the lag numbers use, so adjacent lanes
        /// do not share a line and the lag run stays next to its word.
        /// </summary>
        private Vector2 GetPopupPosition(int laneIndex, string text)
        {
            var center = GetLaneCenterPosition(laneIndex);
            var size = _font?.MeasureString(text) ?? Vector2.Zero;
            return new Vector2(center.X - size.X / 2f, center.Y - size.Y / 2f);
        }

        /// <summary>
        /// Center of a lane's judge text row (screen center for an invalid lane).
        /// </summary>
        /// <param name="laneIndex">Lane index</param>
        /// <returns>Center of the lane's text row</returns>
        private Vector2 GetLaneCenterPosition(int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= PerformanceUILayout.LaneCount)
            {
                // Default to center of screen if invalid lane
                return new Vector2(PerformanceUILayout.ScreenWidth / 2, PerformanceUILayout.JudgelineY - 50);
            }

            return new Vector2(
                PerformanceUILayout.GetLaneX(laneIndex),
                PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextCenterY(laneIndex));
        }

        /// <summary>
        /// Get the color for a judgement type. Popups spawned without a type
        /// (legacy text-only construction) fall back to white.
        /// </summary>
        /// <param name="judgementType">The judgement type the popup was spawned for</param>
        /// <returns>Color for the judgement</returns>
        private Color GetJudgementColor(JudgementType? judgementType)
        {
            return judgementType switch
            {
                JudgementType.Perfect => Color.Yellow,
                JudgementType.Great => Color.LightGreen,
                JudgementType.Good => Color.LightBlue,
                JudgementType.Poor => Color.Orange,
                JudgementType.Miss => Color.Red,
                _ => Color.White
            };
        }

        private static IFont? LoadJudgementFont(GraphicsDevice graphicsDevice, IResourceManager resourceManager)
        {
            ArgumentNullException.ThrowIfNull(graphicsDevice);
            return LoadJudgementFontFromResources(resourceManager);
        }

        private static IFont? LoadJudgementFontFromResources(IResourceManager resourceManager)
        {
            ArgumentNullException.ThrowIfNull(resourceManager);

            try
            {
                return resourceManager.LoadFont("NotoSerifJP", PerformanceUILayout.Typography.JudgementFontSize);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void DrawTextWithFont(IFont font, SpriteBatch spriteBatch, string text, int x, int y, Color color)
        {
            // Sit just in front of the 0.5 sprite/timing feedback while shutters (0.2)
            // and the danger tint (0.05) still draw in front of the font fallback.
            font.DrawString(spriteBatch, text, new Vector2(x, y), color,
                0f, Vector2.Zero, Vector2.One, SpriteEffects.None, 0.49f);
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
            if (!_disposed)
            {
                if (disposing)
                {
                    _activePopups.Clear();
                    _font?.RemoveReference();
                }

                _disposed = true;
            }
        }

        #endregion
    }
}
