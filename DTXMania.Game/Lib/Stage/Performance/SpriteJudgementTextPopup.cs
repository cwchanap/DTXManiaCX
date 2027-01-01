using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Performance
{
    public sealed class SpriteJudgementTextPopup
    {
        private readonly bool _framed;
        private double _elapsedSeconds;

        public SpriteJudgementTextPopup(
            JudgementType judgementType,
            Rectangle sourceRectangle,
            Vector2 position,
            JudgementEvent? sourceJudgementEvent = null)
        {
            JudgementType = judgementType;
            SourceRectangle = sourceRectangle;
            Position = position;
            SourceJudgementEvent = sourceJudgementEvent;
            Alpha = 1f;
            Scale = PerformanceUILayout.SpriteJudgementTextAssets.InitialScale;
            IsActive = true;
        }

        /// <summary>A word that plays the rows of NX's frame sheet instead of scaling and fading.</summary>
        internal static SpriteJudgementTextPopup CreateFramed(JudgementEvent judgementEvent) => new(judgementEvent);

        private SpriteJudgementTextPopup(JudgementEvent judgementEvent)
            : this(
                judgementEvent.Type,
                PerformanceUILayout.SpriteJudgementTextAssets.GetFrameSource(judgementEvent.Type, 0),
                PerformanceUILayout.SpriteJudgementTextAssets.GetFramePosition(judgementEvent.Lane),
                judgementEvent)
        {
            _framed = true;
            Scale = 1f;
        }

        public JudgementType JudgementType { get; }
        public Rectangle SourceRectangle { get; private set; }
        public Vector2 Position { get; }
        internal JudgementEvent? SourceJudgementEvent { get; }
        public float Alpha { get; private set; }
        public float Scale { get; private set; }
        public bool IsActive { get; private set; }

        public bool Update(double deltaTime)
        {
            if (!IsActive)
                return false;

            _elapsedSeconds += Math.Max(0.0, deltaTime);
            if (_framed)
                return UpdateFrame();

            var totalDuration = PerformanceUILayout.SpriteJudgementTextAssets.TotalDurationSeconds;
            if (_elapsedSeconds >= totalDuration)
            {
                Alpha = 0f;
                Scale = PerformanceUILayout.SpriteJudgementTextAssets.SettledScale;
                IsActive = false;
                return false;
            }

            var popDuration = PerformanceUILayout.SpriteJudgementTextAssets.PopDurationSeconds;
            if (_elapsedSeconds < popDuration)
            {
                var popProgress = (float)(_elapsedSeconds / popDuration);
                Scale = MathHelper.Lerp(
                    PerformanceUILayout.SpriteJudgementTextAssets.InitialScale,
                    PerformanceUILayout.SpriteJudgementTextAssets.SettledScale,
                    popProgress);
            }
            else
            {
                Scale = PerformanceUILayout.SpriteJudgementTextAssets.SettledScale;
            }

            var fadeStart = popDuration;
            var fadeProgress = (float)((_elapsedSeconds - fadeStart) / (totalDuration - fadeStart));
            Alpha = MathHelper.Clamp(1f - fadeProgress, 0f, 1f);
            return true;
        }

        private bool UpdateFrame()
        {
            int frame = (int)(_elapsedSeconds / PerformanceUILayout.SpriteJudgementTextAssets.FrameSeconds);
            // NX stops its counter on the last row, so that row is never drawn.
            IsActive = frame < PerformanceUILayout.SpriteJudgementTextAssets.FrameCount - 1;
            if (IsActive)
                SourceRectangle = PerformanceUILayout.SpriteJudgementTextAssets.GetFrameSource(JudgementType, frame);
            return IsActive;
        }
    }

    public sealed class SpriteJudgementTextPopupManager : IDisposable
    {
        private readonly List<SpriteJudgementTextPopup> _activePopups;
        private readonly Action<JudgementEvent>? _fontFallback;
        private readonly IResourceManager? _resourceManager;
        private readonly Func<ITexture, bool> _isInvalidTexture;
        private ITexture? _spriteTexture;
        /// <summary>The held texture is NX's frame sheet, not the XG word sheet.</summary>
        private readonly bool _framed;
        private bool _reloadAttempted;
        private bool _disposed;

        /// <param name="followsNx">Play NX's word animation when the skin has its frame sheet.</param>
        public SpriteJudgementTextPopupManager(
            IResourceManager resourceManager, Action<JudgementEvent>? fontFallback = null, bool followsNx = false)
            : this(
                followsNx ? LoadSpriteTexture(resourceManager, framed: true) : null,
                resourceManager,
                fontFallback)
        {
        }

        private SpriteJudgementTextPopupManager(
            ITexture? frameSheet, IResourceManager resourceManager, Action<JudgementEvent>? fontFallback)
            : this(
                frameSheet ?? LoadSpriteTexture(resourceManager, framed: false),
                fontFallback,
                new List<SpriteJudgementTextPopup>(),
                resourceManager,
                framed: frameSheet != null)
        {
        }

        private SpriteJudgementTextPopupManager(
            ITexture? spriteTexture,
            Action<JudgementEvent>? fontFallback,
            List<SpriteJudgementTextPopup> activePopups,
            IResourceManager? resourceManager = null,
            Func<ITexture, bool>? isInvalidTexture = null,
            bool framed = false)
        {
            _spriteTexture = spriteTexture;
            _framed = framed;
            _fontFallback = fontFallback;
            _activePopups = activePopups;
            _resourceManager = resourceManager;
            _isInvalidTexture = isInvalidTexture ?? (texture => IsInvalidSpriteTexture(texture, framed));
            // If no valid texture was available at construction, don't retry on every call;
            // reload is only attempted after a mid-stage invalidation of a previously valid
            // texture (see TryReloadSpriteTexture).
            _reloadAttempted = spriteTexture == null;
        }

        internal static SpriteJudgementTextPopupManager CreateForTesting(
            ITexture? spriteTexture,
            Action<JudgementEvent>? fontFallback = null,
            List<SpriteJudgementTextPopup>? activePopups = null,
            IResourceManager? resourceManager = null,
            Func<ITexture, bool>? isInvalidTexture = null,
            bool framed = false)
        {
            return new SpriteJudgementTextPopupManager(
                spriteTexture,
                fontFallback,
                activePopups ?? new List<SpriteJudgementTextPopup>(),
                resourceManager,
                isInvalidTexture,
                framed);
        }

        internal IReadOnlyList<SpriteJudgementTextPopup> ActivePopupsForTesting => _activePopups;

        public int ActivePopupCount => _activePopups.Count;

        public void SpawnPopup(JudgementEvent judgementEvent)
        {
            if (_disposed || judgementEvent == null)
                return;

            if (!TryEnsureSpriteTextureAvailable())
            {
                _fontFallback?.Invoke(judgementEvent);
                return;
            }

            try
            {
                if (_framed)
                {
                    // Like NX, a lane shows one word at a time.
                    var word = SpriteJudgementTextPopup.CreateFramed(judgementEvent);
                    _activePopups.RemoveAll(popup => popup.SourceJudgementEvent?.Lane == judgementEvent.Lane);
                    _activePopups.Add(word);
                    return;
                }

                var source = PerformanceUILayout.SpriteJudgementTextAssets.GetJudgementSource(judgementEvent.Type);
                var position = PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextPosition(judgementEvent.Lane, source);
                _activePopups.Add(new SpriteJudgementTextPopup(judgementEvent.Type, source, position, judgementEvent));
            }
            catch (ArgumentOutOfRangeException)
            {
                _fontFallback?.Invoke(judgementEvent);
                return;
            }
        }

        public void Update(double deltaTime)
        {
            if (_disposed)
                return;

            for (int i = _activePopups.Count - 1; i >= 0; i--)
            {
                if (!_activePopups[i].Update(deltaTime))
                {
                    _activePopups.RemoveAt(i);
                }
            }
        }

        public void Draw(SpriteBatch spriteBatch)
        {
            if (_disposed)
                return;

            if (!TryEnsureSpriteTextureAvailable())
            {
                MigrateActivePopupsToFontFallback();
                return;
            }

            if (spriteBatch == null)
                return;

            foreach (var popup in _activePopups)
            {
                if (!popup.IsActive || popup.Alpha <= 0f)
                    continue;

                var spriteTexture = _spriteTexture;
                if (spriteTexture == null)
                    return;

                var source = popup.SourceRectangle;
                var width = Math.Max(1, (int)MathF.Round(source.Width * popup.Scale));
                var height = Math.Max(1, (int)MathF.Round(source.Height * popup.Scale));
                var dest = new Rectangle(
                    (int)MathF.Round(popup.Position.X - (width - source.Width) / 2f),
                    (int)MathF.Round(popup.Position.Y - (height - source.Height) / 2f),
                    width,
                    height);

                try
                {
                    spriteTexture.Draw(
                        spriteBatch,
                        dest,
                        source,
                        Color.White * popup.Alpha,
                        0f,
                        Vector2.Zero,
                        SpriteEffects.None,
                        0.5f);
                }
                catch (Exception ex)
                {
                    if (!HandleSpriteDrawFailure(spriteTexture, ex))
                        throw;

                    return;
                }
            }
        }

        public void ClearAll()
        {
            _activePopups.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _activePopups.Clear();
            ReleaseHeldSpriteTexture();
            _disposed = true;
        }

        private static ITexture? LoadSpriteTexture(IResourceManager resourceManager, bool framed)
        {
            ArgumentNullException.ThrowIfNull(resourceManager);

            var path = framed ? TexturePath.JudgeStringFrames : TexturePath.JudgeStringsXg;
            ITexture? texture = null;
            try
            {
                if (!resourceManager.ResourceExists(path))
                    return null;

                texture = resourceManager.LoadTexture(path);
                if (IsInvalidSpriteTexture(texture, framed))
                {
                    var invalidTexture = texture;
                    texture = null;
                    invalidTexture.RemoveReference();
                    return null;
                }

                return texture;
            }
            catch (Exception)
            {
                texture?.RemoveReference();
                return null;
            }
        }

        private bool TryEnsureSpriteTextureAvailable()
        {
            var spriteTexture = _spriteTexture;
            if (spriteTexture == null)
                return TryReloadSpriteTexture();

            try
            {
                if (!_isInvalidTexture(spriteTexture))
                    return true;
            }
            catch (Exception)
            {
            }

            ReleaseHeldSpriteTexture();
            return TryReloadSpriteTexture();
        }

        private bool TryReloadSpriteTexture()
        {
            // After mid-stage invalidation (e.g. graphics device reset), attempt to reload
            // the sprite texture once before falling back to the font renderer. Without this
            // the manager would permanently route every judgement to the font fallback.
            // Retry at most once per invalidation episode to avoid loading on every call.
            if (_reloadAttempted || _resourceManager == null || _disposed)
                return false;

            _reloadAttempted = true;
            var reloaded = LoadSpriteTexture(_resourceManager, _framed);
            if (reloaded == null)
                return false;

            // A successful reload resets the guard so a future invalidation can retry.
            _reloadAttempted = false;
            _spriteTexture = reloaded;
            return true;
        }

        private void ReleaseHeldSpriteTexture()
        {
            var spriteTexture = _spriteTexture;
            if (spriteTexture == null)
                return;

            _spriteTexture = null;
            try
            {
                spriteTexture.RemoveReference();
            }
            catch (Exception)
            {
            }
        }

        private void MigrateActivePopupsToFontFallback()
        {
            if (_activePopups.Count == 0)
                return;

            foreach (var popup in _activePopups)
            {
                if (popup.IsActive && popup.SourceJudgementEvent != null)
                    _fontFallback?.Invoke(popup.SourceJudgementEvent);
            }

            _activePopups.Clear();
        }

        private bool HandleSpriteDrawFailure(ITexture spriteTexture, Exception exception)
        {
            var invalid = true;
            try
            {
                invalid = _isInvalidTexture(spriteTexture);
            }
            catch
            {
            }

            if (!invalid)
                return false;

            ReleaseHeldSpriteTexture();
            MigrateActivePopupsToFontFallback();
            return true;
        }

        private static bool IsInvalidSpriteTexture(ITexture texture, bool framed)
        {
            if (texture.IsDisposed)
                return true;

            var (width, height) = framed
                ? (PerformanceUILayout.SpriteJudgementTextAssets.FrameSheetWidth,
                    PerformanceUILayout.SpriteJudgementTextAssets.FrameSheetHeight)
                : (PerformanceUILayout.SpriteJudgementTextAssets.RequiredTextureWidth,
                    PerformanceUILayout.SpriteJudgementTextAssets.RequiredTextureHeight);
            if (texture.Width < width || texture.Height < height)
                return true;

            var spriteTexture = texture.Texture;
            return spriteTexture == null || spriteTexture.IsDisposed;
        }
    }
}
