using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// Abstract base class for all stages implementing common functionality
    /// Based on DTXManiaNX CStage patterns with phase management
    /// </summary>
    public abstract class BaseStage : IStage
    {
        #region Fields

        protected readonly IStageGame _game;
        protected StagePhase _currentPhase = StagePhase.Inactive;
        protected bool _disposed = false;
        protected bool _isFirstUpdate = true;
        protected volatile StageTransitionPayload? _transitionPayload;

        private ILogger? _logger;

        // Background system
        private ITexture? _stageBackgroundTexture;
        private bool _backgroundLoadAttempted = false;

        // Stage-local background work (HPA-799): fresh scope per activation,
        // drained at the start of Update, retired synchronously before OnDeactivate.
        private StageBackgroundWorkScope? _backgroundWork;

        #endregion

        #region Properties

        /// <summary>
        /// Stage logger, categorized by the concrete stage type. Resolved lazily from
        /// <see cref="IStageGame.LoggerFactory"/>; a no-op logger when none is provided.
        /// </summary>
        protected ILogger Logger =>
            _logger ??= _game?.LoggerFactory?.CreateLogger(GetType()) ?? NullLogger.Instance;

        public abstract StageType Type { get; }
        public StagePhase CurrentPhase => _currentPhase;
        public IStageManager? StageManager { get; set; }

        /// <summary>
        /// Whether the stage is active (opposite of b活性化してない)
        /// </summary>
        public bool IsActive => _currentPhase != StagePhase.Inactive;

        /// <summary>
        /// Stage-local background work scope for the current activation (HPA-799).
        /// Created on Activate, drained by Update before stage logic, and retired
        /// synchronously before OnDeactivate; null outside an active activation.
        /// Internal because the scope type is internal; all stage subclasses and
        /// test fixtures live inside this assembly (plus InternalsVisibleTo).
        /// </summary>
        internal StageBackgroundWorkScope? BackgroundWork => _backgroundWork;

        #endregion

        #region Constructor

        protected BaseStage(IStageGame game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        #endregion

        #region IStage Implementation

        public virtual void Activate()
        {
            Activate(null);
        }

        public virtual void Activate(StageTransitionPayload? payload)
        {
            if (_currentPhase != StagePhase.Inactive)
            {
                return;
            }

            // Store typed transition payload
            _transitionPayload = payload;

            // Reset state
            _isFirstUpdate = true;
            _currentPhase = StagePhase.FadeIn;

            // Fresh stage-local scope per activation, available to OnActivate.
            // Retire any leftover scope so queued owned results cannot leak.
            RetireBackgroundWork();
            _backgroundWork = CreateBackgroundWorkScope();
            var scope = _backgroundWork;

            // Load stage background
            LoadStageBackground();
            if (!ReferenceEquals(scope, _backgroundWork))
                return;

            // Perform stage-specific activation
            OnActivate();
        }

        public virtual void Deactivate()
        {
            if (_currentPhase == StagePhase.Inactive)
                return;

            // Retire queued background work before stage teardown so dropped
            // results cannot reach disposed UI/resources (HPA-799).
            RetireBackgroundWork();
            if (_backgroundWork != null || _currentPhase == StagePhase.Inactive)
                return;

            Exception? failure = null;
            try { OnDeactivate(); }
            catch (Exception ex) { failure = ex; }
            if (_backgroundWork == null)
            {
                try { CleanupStageBackground(); }
                catch (Exception ex) { failure ??= ex; }
            }
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
            if (_backgroundWork != null)
                return;

            // Reset state
            _currentPhase = StagePhase.Inactive;
            _isFirstUpdate = true;
            _transitionPayload = null;
        }

        /// <summary>Longest single hold of the update thread for background work.</summary>
        internal static readonly TimeSpan BackgroundWorkHoldLimit = TimeSpan.FromSeconds(60);

        /// <summary>
        /// True while the stage wants the update thread held until its background
        /// work finishes, so no frames pass meanwhile (offline render only).
        /// </summary>
        protected virtual bool HoldsFramesForBackgroundWork => false;

        /// <summary>
        /// Applies background-work results as they arrive, without returning to
        /// the frame loop, while <see cref="HoldsFramesForBackgroundWork"/> holds.
        /// Gives up after <see cref="BackgroundWorkHoldLimit"/> and lets frames run.
        /// </summary>
        private void HoldForBackgroundWork()
        {
            var scope = _backgroundWork;
            if (scope == null || !HoldsFramesForBackgroundWork)
                return;

            var deadline = DateTime.UtcNow + BackgroundWorkHoldLimit;
            while (HoldsFramesForBackgroundWork
                && _currentPhase != StagePhase.Inactive
                && ReferenceEquals(scope, _backgroundWork))
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero || !scope.WaitForPending(remaining))
                    return;
                scope.Drain();
            }
        }

        public virtual void Update(double deltaTime)
        {
            if (_currentPhase == StagePhase.Inactive)
                return;

            // Apply background-work results before stage logic and input,
            // capped at a bounded budget per frame (HPA-799).
            _backgroundWork?.Drain();

            // A drained callback may have triggered a synchronous
            // InstantTransition/Deactivate; never continue while inactive.
            if (_currentPhase == StagePhase.Inactive)
                return;

            HoldForBackgroundWork();
            if (_currentPhase == StagePhase.Inactive)
                return;

            // Handle first update
            if (_isFirstUpdate)
            {
                _isFirstUpdate = false;
                OnFirstUpdate(deltaTime);
            }

            // OnFirstUpdate may also have deactivated the stage synchronously.
            if (_currentPhase == StagePhase.Inactive)
                return;

            // Update phase-specific logic
            UpdatePhase(deltaTime);

            // Perform stage-specific update
            OnUpdate(deltaTime);
        }

        public virtual void Draw(double deltaTime)
        {
            if (_currentPhase == StagePhase.Inactive)
                return;

            // An instant transition activates a stage inside the outgoing stage's
            // update and draws it in the same tick, before its own first update
            // could hold. Hold here too so that first frame is not a loading frame.
            if (_isFirstUpdate)
            {
                HoldForBackgroundWork();
                if (_currentPhase == StagePhase.Inactive)
                    return;
            }

            OnDraw(deltaTime);
        }

        public virtual void OnTransitionIn(IStageTransition transition)
        {

            _currentPhase = StagePhase.FadeIn;
            OnTransitionInStarted(transition);
        }

        public virtual void OnTransitionOut(IStageTransition transition)
        {

            _currentPhase = StagePhase.FadeOut;
            OnTransitionOutStarted(transition);
        }

        public virtual void OnTransitionComplete()
        {
            _currentPhase = StagePhase.Normal;
            OnTransitionCompleted();
        }

        #endregion

        #region Protected Virtual Methods

        /// <summary>
        /// Called when the stage is activated
        /// </summary>
        protected virtual void OnActivate() { }

        /// <summary>
        /// Called when the stage is deactivated
        /// </summary>
        protected virtual void OnDeactivate() { }

        /// <summary>
        /// Called on the first update after activation
        /// </summary>
        protected virtual void OnFirstUpdate(double deltaTime) { }

        /// <summary>
        /// Called every update
        /// </summary>
        protected virtual void OnUpdate(double deltaTime) { }

        /// <summary>
        /// Called every draw
        /// </summary>
        protected virtual void OnDraw(double deltaTime) { }

        /// <summary>
        /// Called when a transition in starts
        /// </summary>
        protected virtual void OnTransitionInStarted(IStageTransition transition) { }

        /// <summary>
        /// Called when a transition out starts
        /// </summary>
        protected virtual void OnTransitionOutStarted(IStageTransition transition) { }

        /// <summary>
        /// Called when a transition completes
        /// </summary>
        protected virtual void OnTransitionCompleted() { }


        #endregion

        #region Protected Helper Methods

        /// <summary>
        /// Change to another stage with optional transition
        /// </summary>
        protected void ChangeStage(StageType stageType, IStageTransition? transition = null)
        {
            StageManager?.ChangeStage(stageType, transition ?? new InstantTransition());
        }

        /// <summary>
        /// Change to another stage with a typed transition payload
        /// </summary>
        protected void ChangeStage(StageType stageType, IStageTransition transition, StageTransitionPayload? payload)
        {
            StageManager?.ChangeStage(stageType, transition ?? new InstantTransition(), payload);
        }

        /// <summary>
        /// Retires the current background-work scope synchronously (HPA-799); idempotent.
        /// Called by Deactivate before OnDeactivate; stages overriding Deactivate with
        /// their own teardown call this first so dropped results cannot reach disposed
        /// resources.
        /// </summary>
        protected void RetireBackgroundWork()
        {
            var scope = _backgroundWork;
            _backgroundWork = null;
            scope?.Retire();
        }

        /// <summary>
        /// Internal headless-test seam (HPA-799): installs a fresh scope without
        /// activation for stages that cannot call Activate under test (GPU-dependent
        /// construction). Any previous scope is retired synchronously. Never used by
        /// production code and intentionally the only such seam.
        /// </summary>
        internal StageBackgroundWorkScope InstallTestBackgroundScope()
        {
            RetireBackgroundWork();
            var scope = CreateBackgroundWorkScope();
            _backgroundWork = scope;
            return scope;
        }

        /// <summary>
        /// Creates a scope whose update-thread callback failures are logged instead of
        /// escaping Drain into Game.Update (HPA-799).
        /// </summary>
        private StageBackgroundWorkScope CreateBackgroundWorkScope() =>
            new(exception => Logger.LogError(
                exception,
                "{Stage}: a background-work callback failed on the update thread",
                GetType().Name));

        #endregion

        #region Background Management

        /// <summary>
        /// Gets the background texture path for this stage type
        /// Override to provide custom background texture path
        /// </summary>
        protected virtual string? GetBackgroundTexturePath()
        {
            return Type switch
            {
                StageType.Startup => TexturePath.StartupBackground,
                StageType.Title => TexturePath.TitleBackground,
                StageType.SongSelect => TexturePath.SongSelectionBackground,
                StageType.SongTransition => TexturePath.SongTransitionBackground,
                StageType.Performance => TexturePath.PerformanceBackground,
                StageType.Result => TexturePath.ResultBackground,
                _ => null
            };
        }

        /// <summary>
        /// Gets a fallback background texture path when the selected background is unavailable.
        /// </summary>
        protected virtual string? GetBackgroundTextureFallbackPath() => null;

        /// <summary>
        /// Load the background texture for this stage
        /// </summary>
        private void LoadStageBackground()
        {
            if (_backgroundLoadAttempted)
                return;

            _backgroundLoadAttempted = true;
            var scope = _backgroundWork;
            ITexture? texture = null;

            try
            {
                var texturePath = GetBackgroundTexturePath();
                if (!ReferenceEquals(scope, _backgroundWork))
                    return;
                if (!string.IsNullOrEmpty(texturePath))
                    texture = _game.ResourceManager.LoadOptionalTexture(texturePath);
                if (texture == null)
                {
                    var fallbackTexturePath = GetBackgroundTextureFallbackPath();
                    if (!string.IsNullOrEmpty(fallbackTexturePath) && fallbackTexturePath != texturePath)
                        texture = _game.ResourceManager.LoadOptionalTexture(fallbackTexturePath);
                }
            }
            catch (Exception)
            {
                try { texture?.RemoveReference(); }
                catch { }
                texture = null;
            }
            if (!ReferenceEquals(scope, _backgroundWork))
            {
                texture?.RemoveReference();
                return;
            }
            _stageBackgroundTexture = texture;
        }

        /// <summary>
        /// Cleanup the background texture
        /// </summary>
        private void CleanupStageBackground()
        {
            var texture = _stageBackgroundTexture;
            _stageBackgroundTexture = null;
            _backgroundLoadAttempted = false;
            texture?.RemoveReference();
        }

        /// <summary>
        /// Draw the stage background
        /// Call this in your OnDraw implementation before drawing other content
        /// </summary>
        protected void DrawStageBackground(SpriteBatch spriteBatch)
        {
            DrawStageBackground(spriteBatch, Vector2.Zero);
        }

        /// <summary>
        /// Draw the stage background at a specific position
        /// </summary>
        protected void DrawStageBackground(SpriteBatch spriteBatch, Vector2 position)
        {
            if (_stageBackgroundTexture != null)
            {
                _stageBackgroundTexture.Draw(spriteBatch, position);
            }
        }

        /// <summary>
        /// Draw the stage background with custom parameters
        /// </summary>
        protected void DrawStageBackground(SpriteBatch spriteBatch, Rectangle destinationRectangle)
        {
            if (_stageBackgroundTexture != null)
            {
                spriteBatch.Draw(_stageBackgroundTexture.Texture, destinationRectangle, Color.White);
            }
        }

        /// <summary>
        /// Check if the background texture is loaded and ready
        /// </summary>
        protected bool IsBackgroundReady => _stageBackgroundTexture != null;

        #endregion

        #region Private Methods

        private void UpdatePhase(double deltaTime)
        {
            // Handle automatic phase transitions
            switch (_currentPhase)
            {
                case StagePhase.FadeIn:
                    // Transition to normal after fade in completes
                    // This will be handled by the transition system
                    break;

                case StagePhase.Normal:
                    // Normal operation
                    break;

                case StagePhase.FadeOut:
                    // Transition out in progress
                    break;
            }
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
                try
                {
                    if (disposing)
                    {
                        // Deactivate if still active
                        if (_currentPhase != StagePhase.Inactive)
                        {
                            Deactivate();
                        }
                    }
                }
                finally
                {
                    // Clear transition payload
                    _transitionPayload = null;
                    _disposed = true;
                }
            }
        }

        #endregion
    }
}
