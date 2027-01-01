using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Pad visual states
    /// </summary>
    public enum PadState
    {
        Idle,
        Pressed
    }

    /// <summary>
    /// Visual state data for a single pad
    /// </summary>
    public class PadVisual
    {
        public PadState State { get; set; } = PadState.Idle;
        public double TimePressed { get; set; } = 0.0;
    }

    /// <summary>
    /// Renders visual pad indicators under each lane with idle and pressed states.
    /// Uses the same four-column pad sheet as Drum Key Mapping.
    /// Flashes when player hits pads, autoplay triggers, or during lane testing.
    /// </summary>
    public class PadRenderer : IDisposable, ILanesPadRenderer
    {
        #region Constants

        /// <summary>
        /// Press duration for judged hits (milliseconds)
        /// </summary>
        private const double PressDurationJudged = 90.0;

        /// <summary>
        /// NX (CActPerfDrumsPad) moves a hit pad in steps of 8 ms: 2 px down a step to 11 px,
        /// then 1 px up a step.
        /// </summary>
        private const double NxDipStepMs = 8.0;
        private const int NxDipDepth = 11;
        private const int NxDipDownSteps = 6;
        private const double NxPressDuration = (NxDipDownSteps + NxDipDepth) * NxDipStepMs;

        /// <summary>
        /// NX starts the lit pad at brightness 6, loses 1 each 18 ms and draws 50 alpha for each.
        /// </summary>
        private const double NxFlushStepMs = 18.0;
        private const int NxFlushSteps = 6;
        private const int NxFlushAlphaPerStep = 50;

        /// <summary>
        /// Expected sprite sheet rows (3 rows: cymbals, toms, pedals)
        /// </summary>
        private const int SpriteSheetRows = 3;

        /// <summary>
        /// Expected sprite sheet columns (4 columns for 7_pads.png layout)
        /// </summary>
        private const int SpriteSheetColumns = 4;

        /// <summary>The batch sorts by depth, so the lit pad is a little in front of the pad.</summary>
        private const float FlushDepthStep = 0.001f;

        #endregion

        #region Private Fields

        private readonly GraphicsDevice _graphicsDevice;
        private readonly IResourceManager _resourceManager;
        private readonly PadVisual[] _padVisuals;
        private readonly int _padOffsetY;
        private readonly bool _followsNx;

        private ITexture? _padSpriteSheet;
        private ITexture? _padFlushSheet;
        private int _cellWidth;
        private int _cellHeight;
        private int _spriteColumns;
        private bool _disposed;
        private Texture2D? _fallbackTexture;

        // HPA-796: the cached white pixel reference held by this renderer; _fallbackTexture is its borrowed raw texture.
        private ITexture? _fallbackTextureResource;

        /// <summary>
        /// Base depth for pad rendering (configurable to ensure proper layering)
        /// </summary>
        public float BaseDepth { get; set; } = 0.1f; // Much closer to front to ensure visibility

        #endregion

        #region Constructor

        /// <summary>
        /// Initializes a new instance of PadRenderer
        /// </summary>
        /// <param name="graphicsDevice">Graphics device for rendering</param>
        /// <param name="resourceManager">Resource manager for loading textures</param>
        /// <param name="followsNx">A hit pad dips and lights up as in DTXManiaNX, if the skin has the lit pads</param>
        public PadRenderer(GraphicsDevice graphicsDevice, IResourceManager resourceManager, bool followsNx = false)
        {
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _resourceManager = resourceManager ?? throw new ArgumentNullException(nameof(resourceManager));

            _padOffsetY = resourceManager.CurrentTheme?.GetInt("Performance.PadOffsetY", 0) ?? 0;

            // Initialize pad visuals for all lanes
            _padVisuals = new PadVisual[PerformanceUILayout.LaneCount];
            for (int i = 0; i < _padVisuals.Length; i++)
            {
                _padVisuals[i] = new PadVisual();
            }

            LoadPadTexture();
            if (followsNx) LoadPadFlushTexture();
            _followsNx = _padFlushSheet != null;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Triggers a pad press effect for the specified lane
        /// </summary>
        /// <param name="laneIndex">Lane index (0-based)</param>
        /// <param name="isJudgedHit">Whether this was a judged hit or just key input</param>
        public void TriggerPadPress(int laneIndex, bool isJudgedHit = true)
        {
            if (laneIndex < 0 || laneIndex >= _padVisuals.Length)
                return;

            _padVisuals[laneIndex].State = PadState.Pressed;
            _padVisuals[laneIndex].TimePressed = 0.0;
        }

        /// <summary>
        /// Updates pad visual states
        /// </summary>
        /// <param name="deltaTime">Time elapsed since last update in seconds</param>
        public void Update(double deltaTime)
        {
            for (int i = 0; i < _padVisuals.Length; i++)
            {
                var pad = _padVisuals[i];
                if (pad.State == PadState.Pressed)
                {
                    pad.TimePressed += deltaTime * 1000.0; // Convert to milliseconds

                    // Check if press duration has elapsed
                    if (pad.TimePressed >= (_followsNx ? NxPressDuration : PressDurationJudged))
                    {
                        pad.State = PadState.Idle;
                        pad.TimePressed = 0.0;
                    }
                }
            }
        }

        /// <summary>
        /// Draws pad indicators for all lanes
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        [ExcludeFromCodeCoverage]
        public void Draw(SpriteBatch spriteBatch)
        {
            if (spriteBatch == null || _disposed)
                return;

            for (int laneIndex = 0; laneIndex < _padVisuals.Length; laneIndex++)
            {
                DrawPadForLane(spriteBatch, laneIndex);
            }
        }

        #endregion

        #region Virtual Hooks

        [ExcludeFromCodeCoverage]
        protected virtual void DrawPadSpriteCore(ITexture texture, SpriteBatch spriteBatch, Rectangle destRect, Rectangle sourceRect, Color tint, float depth)
        {
            texture.Draw(
                spriteBatch,
                destRect,
                sourceRect,
                tint,
                0f,
                Vector2.Zero,
                SpriteEffects.None,
                depth);
        }

        [ExcludeFromCodeCoverage]
        protected virtual void DrawFallbackTextureCore(SpriteBatch spriteBatch, Texture2D texture, Rectangle destRect, Color color)
        {
            spriteBatch.Draw(texture, destRect, null, color, 0f, Vector2.Zero, SpriteEffects.None, BaseDepth);
        }

        /// <summary>
        /// Loads the pad sprite sheet texture and calculates cell dimensions
        /// </summary>
        private void LoadPadTexture()
        {
            try
            {
                // Try to load pad sprite sheet texture - use existing pad textures
                string[] padTexturePaths =
                {
                    TexturePath.PadCaps,                           // Primary: TexturePath constant
                    "Graphics/ScreenPlayDrums/7_PadCaps.png",      // DTXManiaNX path
                    "Graphics/pads.png",
                    "Graphics/pad_caps.png"
                };

                foreach (var path in padTexturePaths)
                {
                    try
                    {
                        if (_resourceManager.TryLoadTexture(path, out _padSpriteSheet) && _padSpriteSheet != null)
                        {
                            break;
                        }
                        // A miss leaves the uncached 1x1 fallback in the out
                        // parameter — dispose it so its GPU texture isn't
                        // leaked, then try the next candidate path.
                        _padSpriteSheet?.Dispose();
                        _padSpriteSheet = null;
                    }
                    catch (Exception)
                    {
                        // Continue trying other paths
                    }
                }

                if (_padSpriteSheet != null)
                {
                    CalculateCellDimensions();
                }
            }
            catch (Exception)
            {
                // Failed to load pad texture, pads won't be rendered
                _padSpriteSheet = null;
            }
        }

        /// <summary>Loads the skin's lit pads; a skin without them keeps the plain press effect.</summary>
        private void LoadPadFlushTexture()
        {
            if (_padSpriteSheet == null)
                return;

            try
            {
                if (_resourceManager.TryLoadTexture(TexturePath.PadFlush, out _padFlushSheet) && _padFlushSheet != null)
                    return;
                // A miss leaves the uncached 1x1 fallback, which only Dispose frees.
                _padFlushSheet?.Dispose();
            }
            catch (Exception)
            {
                // Optional picture
            }
            _padFlushSheet = null;
        }

        /// <summary>How far down a pad is, in pixels, this long after the hit.</summary>
        internal static int NxDip(double msSinceHit)
        {
            int step = (int)(msSinceHit / NxDipStepMs);
            return step <= NxDipDownSteps
                ? Math.Min(NxDipDepth, step * 2)
                : Math.Max(0, NxDipDepth - (step - NxDipDownSteps));
        }

        /// <summary>How visible the lit pad is (0 to 1), this long after the hit.</summary>
        internal static float NxFlushAlpha(double msSinceHit)
        {
            int brightness = Math.Max(0, NxFlushSteps - (int)(msSinceHit / NxFlushStepMs));
            return Math.Min(255, brightness * NxFlushAlphaPerStep) / 255f;
        }

        /// <summary>
        /// Calculates sprite sheet cell dimensions using defined constants
        /// </summary>
        private void CalculateCellDimensions()
        {
            if (_padSpriteSheet == null)
                return;

            var texW = _padSpriteSheet.Width;
            var texH = _padSpriteSheet.Height;


            // Use defined sprite sheet dimensions
            _spriteColumns = SpriteSheetColumns;
            _cellWidth = texW / SpriteSheetColumns;
            _cellHeight = texH / SpriteSheetRows;

        }

        /// <summary>
        /// Draws a pad indicator for a specific lane
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        /// <param name="laneIndex">Lane index to draw pad for</param>
        private void DrawPadForLane(SpriteBatch spriteBatch, int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= _padVisuals.Length)
                return;

            var pad = _padVisuals[laneIndex];
            var destRect = PerformanceUILayout.DrumPads.GetDestinationRect(laneIndex);
            destRect.Y += _padOffsetY;

            // Try sprite sheet rendering first
            if (_padSpriteSheet != null && TryDrawSpriteSheetPad(spriteBatch, pad, laneIndex, destRect))
            {
                return; // Successfully drew sprite
            }

            // Fallback: Draw colored rectangle when no sprite sheet available
            DrawFallbackPad(spriteBatch, pad, destRect, laneIndex);
        }

        /// <summary>
        /// Attempts to draw pad using sprite sheet
        /// </summary>
        private bool TryDrawSpriteSheetPad(SpriteBatch spriteBatch, PadVisual pad, int laneIndex, Rectangle destRect)
        {
            var spriteSheet = _padSpriteSheet;
            if (spriteSheet == null)
                return false;

            // Check if cell dimensions are valid
            if (_cellWidth <= 0 || _cellHeight <= 0)
                return false;

            var (columnIndex, rowIndex) = PerformanceUILayout.DrumPads.GetSpritePositionForLane(laneIndex);

            // Skip if we don't have a valid position mapping
            if (columnIndex < 0 || columnIndex >= _spriteColumns || rowIndex < 0 || rowIndex >= SpriteSheetRows)
                return false;

            // Calculate source rectangle based on lane type
            var sourceRect = new Rectangle(
                columnIndex * _cellWidth,
                rowIndex * _cellHeight,
                _cellWidth,
                _cellHeight
            );

            if (_followsNx)
            {
                DrawNxPad(spriteBatch, pad, destRect, sourceRect);
                return true;
            }

            // Use color tinting to show pressed state (brighter when pressed)
            Color tint = pad.State == PadState.Pressed ? Color.White * 1.5f : Color.White;

            // Draw with point sampling and alpha blending at configured depth
            DrawPadSpriteCore(spriteSheet, spriteBatch, destRect, sourceRect, tint, BaseDepth);
            return true;
        }

        private void DrawNxPad(SpriteBatch spriteBatch, PadVisual pad, Rectangle destRect, Rectangle sourceRect)
        {
            bool pressed = pad.State == PadState.Pressed;
            if (pressed)
                destRect.Y += NxDip(pad.TimePressed);
            DrawPadSpriteCore(_padSpriteSheet!, spriteBatch, destRect, sourceRect, Color.White, BaseDepth);
            float alpha = pressed ? NxFlushAlpha(pad.TimePressed) : 0f;
            if (alpha > 0f)
                DrawPadSpriteCore(_padFlushSheet!, spriteBatch, destRect, sourceRect, Color.White * alpha,
                    BaseDepth - FlushDepthStep);
        }

        /// <summary>
        /// Draws fallback colored rectangle when sprite sheet is unavailable
        /// </summary>
        private void DrawFallbackPad(SpriteBatch spriteBatch, PadVisual pad, Rectangle destRect, int laneIndex = -1)
        {
            // Acquire the shared cached white pixel once (HPA-796): the ResourceManager
            // owns the master texture; this renderer holds one reference until Dispose.
            if (_fallbackTextureResource == null && _fallbackTexture == null)
            {
                _fallbackTextureResource = _resourceManager.CreateTextureFromColor(Color.White);
                _fallbackTexture = _fallbackTextureResource?.Texture;
            }

            if (_fallbackTexture == null)
                return;

            // Draw colored rectangle fallback
            Color padColor = pad.State == PadState.Pressed ? Color.Red : Color.Yellow;
            DrawFallbackTextureCore(spriteBatch, _fallbackTexture, destRect, padColor);
        }

        #endregion

        #region IDisposable Implementation

        /// <summary>
        /// Disposes of resources used by the PadRenderer
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Protected dispose method
        /// </summary>
        /// <param name="disposing">Whether disposing from Dispose() call</param>
        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _padSpriteSheet?.RemoveReference();
                _padSpriteSheet = null;
                _padFlushSheet?.RemoveReference();
                _padFlushSheet = null;

                _fallbackTextureResource?.RemoveReference();
                _fallbackTextureResource = null;
                _fallbackTexture = null;

                _disposed = true;
            }
        }

        #endregion
    }
}
