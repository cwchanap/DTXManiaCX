using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Renders scrolling notes for the 10-lane GITADORA XG layout
    /// Handles note positioning, scrolling, and visual effects
    /// </summary>
    public class NoteRenderer : IDisposable, ILanesNoteRenderer
    {
        #region Constants

        /// <summary>
        /// Drum chips sprite sheet dimensions: 12 columns x 11 rows, 64px height per sprite
        /// </summary>
        private const int DrumChipsSpriteColumns = 12;
        private const int DrumChipsSpriteHeight = 64;

        /// <summary>
        /// Base animation frames (rows 2-9, 8 frames total)
        /// </summary>
        private const int BaseAnimationStartRow = 2;
        private const int BaseAnimationFrameCount = 8;

        /// <summary>
        /// Overlay animation frames (rows 0, 1, 10 - 3 frames total)
        /// </summary>
        private static readonly int[] OverlayAnimationRows = { 0, 1, 10 };

        /// <summary>
        /// Default note size for fallback rendering
        /// </summary>
        private static readonly Vector2 DefaultNoteSize = new Vector2(32, 16);

        // As in NX the judgement line (0.6) and the pads (0.1) cover the chips.
        internal const float NoteDepth = 0.66f;
        internal const float NoteOverlayDepth = 0.65f;

        // Offline render keeps its chips in front of the line and the pads.
        private const float OfflineNoteDepth = 0.06f;
        private const float OfflineNoteOverlayDepth = 0.05f;


        #endregion

        #region Private Fields

        private readonly GraphicsDevice _graphicsDevice;
        private readonly IResourceManager _resourceManager;
        private Texture2D? _whiteTexture;

        // HPA-796: the cached white pixel reference; _whiteTexture above is its borrowed raw texture.
        private ITexture? _whiteTextureResource;
        private ManagedSpriteTexture? _drumChipsTexture;
        private bool _disposed = false;

        // Cached lane positions for performance
        private readonly Vector2[] _lanePositions;
        private readonly Color[] _laneColors;
        private bool _chipSheetMissing;

        // Scroll speed calculation
        private double _scrollPixelsPerMs;

        // Animation timing
        private double _animationTimeMs = 0.0;
        private const double AnimationFrameDurationMs = 100.0; // 100ms per frame

        // Lane flash effects
        private readonly float[] _laneFlashAlpha;

        // NX sheet geometry and two-pass chip drawing (pattern, then bar); CX Neon's
        // generated sheet keeps the CX column order and overlay cycle.
        private readonly bool _nxChipSheet;
        private bool _colorCodedLeftBass;

        // Offline render keeps its own look: notes and lines end just below the judgement line, without beat lines.
        private readonly bool _offlineLook;
        private float ChipDepth => _offlineLook ? OfflineNoteDepth : NoteDepth;
        private float ChipOverlayDepth => _offlineLook ? OfflineNoteOverlayDepth : NoteOverlayDepth;

        public void SetColorCodedLeftBass(bool colorCoded) => _colorCodedLeftBass = colorCoded;

        #endregion

        #region Properties

        /// <summary>
        /// Current BPM for scroll speed calculation
        /// </summary>
        public double Bpm { get; private set; } = 120.0;

        /// <summary>
        /// Judgement line Y position
        /// </summary>
        public int JudgementY => LaneGeometry.Classic.HitLineY;

        /// <summary>
        /// Whether the renderer is ready to draw
        /// </summary>
        public bool IsReady
        {
            get
            {
                return !_disposed && _whiteTexture != null;
            }
        }

        /// <summary>
        /// Current scroll speed in pixels per millisecond
        /// </summary>
        public double ScrollPixelsPerMs => _scrollPixelsPerMs;

        /// <summary>
        /// How long notes and measure lines stay on the screen after their time, in milliseconds.
        /// </summary>
        public double PastMs =>
            _scrollPixelsPerMs <= 0 ? 0.0
            : _offlineLook ? LaneScroll.OfflinePastMs(_scrollPixelsPerMs)
            : LaneScroll.PastMs(JudgementY, _scrollPixelsPerMs, DrumChipsSpriteHeight);

        /// <summary>
        /// Current effective look-ahead time in milliseconds (for GetActiveNotes consistency)
        /// </summary>
        public double EffectiveLookAheadMs { get; private set; }

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a new NoteRenderer
        /// </summary>
        /// <param name="graphicsDevice">Graphics device for rendering</param>
        /// <param name="resourceManager">Resource manager for loading textures</param>
        /// <param name="followsNx">Treat notes and lines as NX does; false for offline render</param>
        public NoteRenderer(GraphicsDevice graphicsDevice, IResourceManager resourceManager, bool followsNx = true)
        {
            _offlineLook = !followsNx;
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _resourceManager = resourceManager ?? throw new ArgumentNullException(nameof(resourceManager));
            var theme = resourceManager.CurrentTheme ?? SkinTheme.Empty;
            _nxChipSheet = UsesNxChipSheet(theme);

            // Initialize white texture for drawing rectangles
            CreateWhiteTexture();

            // Load drum chips sprite texture
            LoadDrumChipsTexture();

            // Cache lane positions and colors for performance
            _lanePositions = new Vector2[PerformanceUILayout.LaneCount];
            var arcadeArtwork = theme.UsesArcadeArtwork();
            _laneColors = new Color[PerformanceUILayout.LaneCount];
            _laneFlashAlpha = new float[PerformanceUILayout.LaneCount];

            for (int i = 0; i < PerformanceUILayout.LaneCount; i++)
            {
                var laneX = LaneGeometry.Classic.CentreX(i);
                _lanePositions[i] = new Vector2(laneX - DefaultNoteSize.X / 2, 0); // Center note in lane
                _laneColors[i] = PerformanceUILayout.GetLaneColor(i, arcadeArtwork);
                _laneFlashAlpha[i] = 0.0f; // Initialize flash alpha to 0
            }

            // Initialize scroll speed with reasonable default value (will be set properly later)
            _scrollPixelsPerMs = 0.5; // Default scroll speed - notes move from top to judgement line in ~1200ms
            EffectiveLookAheadMs = 1200.0; // Default look-ahead time
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Sets the scroll speed from the NX drum velocity and user preference
        /// </summary>
        /// <param name="scrollSpeedSetting">User scroll speed setting (100 = normal, 200 = 2x faster, 50 = 0.5x slower)</param>
        public void SetScrollSpeed(int scrollSpeedSetting = 100)
        {
            if (scrollSpeedSetting <= 0)
                throw new ArgumentException("Scroll speed must be greater than 0", nameof(scrollSpeedSetting));

            _scrollPixelsPerMs = LaneScroll.PixelsPerMs(scrollSpeedSetting);
            EffectiveLookAheadMs = LaneScroll.LookAheadMs(JudgementY, _scrollPixelsPerMs, DrumChipsSpriteHeight);
        }

        /// <summary>
        /// Sets the BPM
        /// </summary>
        /// <param name="bpm">New BPM value</param>
        public void SetBpm(double bpm)
        {
            if (bpm <= 0)
                throw new ArgumentException("BPM must be greater than 0", nameof(bpm));

            Bpm = bpm;
        }



        /// <summary>
        /// Renders active notes on screen
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        /// <param name="activeNotes">Notes currently visible on screen</param>
        /// <param name="currentSongTimeMs">Current song time in milliseconds</param>
        [ExcludeFromCodeCoverage]
        public void DrawNotes(SpriteBatch spriteBatch, IEnumerable<Note> activeNotes, double currentSongTimeMs)
        {
            if (!IsReady || spriteBatch == null || activeNotes == null)
            {
                return;
            }

            var notesList = activeNotes.ToList(); // Convert to list to avoid multiple enumeration

            // First pass: Draw all base animations
            foreach (var note in notesList)
            {
                DrawNote(spriteBatch, note, currentSongTimeMs);
            }

            // The overlays follow in DrawNoteOverlays, one layer in front.

            // Draw lane flash effects on top of everything
            DrawLaneFlashEffects(spriteBatch);
        }

        /// <summary>
        /// Renders scrolling measure lines on the gameplay lane panel.
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        /// <param name="measureLines">Measure lines currently visible on screen</param>
        /// <param name="currentSongTimeMs">Current song time in milliseconds</param>
        [ExcludeFromCodeCoverage]
        public void DrawMeasureLines(
            SpriteBatch spriteBatch,
            IEnumerable<MeasureLine> measureLines,
            double currentSongTimeMs)
        {
            if (!IsReady || spriteBatch == null || measureLines == null)
                return;

            foreach (var line in measureLines)
            {
                DrawLine(
                    spriteBatch,
                    PerformanceUILayout.MeasureLine.GetDestinationRect(GetNoteScreenY(line.TimeMs, currentSongTimeMs)),
                    PerformanceUILayout.MeasureLine.Color);
            }
        }

        /// <summary>
        /// Renders the darker lines NX draws on the beats between measure lines.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public void DrawBeatLines(
            SpriteBatch spriteBatch,
            IEnumerable<BeatMarker> beats,
            double currentSongTimeMs)
        {
            if (_offlineLook || !IsReady || spriteBatch == null || beats == null)
                return;

            foreach (var beat in beats)
            {
                DrawLine(
                    spriteBatch,
                    PerformanceUILayout.MeasureLine.GetBeatDestinationRect(GetNoteScreenY(beat.TimeMs, currentSongTimeMs)),
                    PerformanceUILayout.MeasureLine.BeatColor);
            }
        }

        [ExcludeFromCodeCoverage]
        private void DrawLine(SpriteBatch spriteBatch, Rectangle destination, Color color)
        {
            if (destination.Bottom <= 0 || destination.Top >= PerformanceUILayout.LaneHeight)
                return;

            spriteBatch.Draw(
                _whiteTexture,
                destination,
                null,
                color,
                0f,
                Vector2.Zero,
                SpriteEffects.None,
                PerformanceUILayout.MeasureLine.Depth);
        }

        /// <summary>
        /// Renders a single note
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        /// <param name="note">Note to render</param>
        /// <param name="currentSongTimeMs">Current song time in milliseconds</param>
        public void DrawNote(SpriteBatch spriteBatch, Note note, double currentSongTimeMs)
        {
            if (!IsReady || spriteBatch == null || note == null)
                return;

            // Validate lane index
            if (note.LaneIndex < 0 || note.LaneIndex >= PerformanceUILayout.LaneCount)
                return;

            var noteY = GetNoteScreenY(note.TimeMs, currentSongTimeMs);

            if (IsNoteOutsideVisibleRange(noteY))
                return;

            // Get lane position and color
            var lanePosition = _lanePositions[note.LaneIndex];
            var noteColor = _laneColors[note.LaneIndex];

            // Create note rectangle, vertically centred on noteY
            var noteRect = new Rectangle(
                (int)lanePosition.X,
                GetCenteredTopY(noteY, DefaultNoteSize.Y),
                (int)DefaultNoteSize.X,
                (int)DefaultNoteSize.Y
            );

            // Draw the note using drum chip sprite if available, otherwise use colored rectangle
            if (_nxChipSheet
                && _drumChipsTexture != null && _drumChipsTexture.Texture != null && !_drumChipsTexture.Texture.IsDisposed
                && GetNxChipCell(note.Channel, _colorCodedLeftBass) is { } nxCell)
            {
                // NX tUpdateAndDraw_Chip_PatternOnly_Drums: every chip's animated pattern
                // (pedal foot, cymbal, tom ring...) from rows 2-9; its bar follows in
                // DrawNoteOverlays.
                int patternRow = BaseAnimationStartRow + GetNxPatternFrame(_animationTimeMs);
                var position = new Vector2(GetNxChipLeftX(note.LaneIndex, note.Channel),
                    GetCenteredTopY(noteY, DrumChipsSpriteHeight));
                spriteBatch.Draw(_drumChipsTexture.Texture, position,
                    new Rectangle(nxCell.X, patternRow * DrumChipsSpriteHeight, nxCell.Width, nxCell.Height),
                    Color.White, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, ChipDepth);
            }
            else if (_drumChipsTexture != null && _drumChipsTexture.Texture != null && !_drumChipsTexture.Texture.IsDisposed)
            {
                // Map note channel to sprite column (use channel-based mapping for shared lanes)
                var spriteColumn = GetSpriteColumnForChannel(note.Channel, _colorCodedLeftBass);


                if (spriteColumn >= 0)
                {
                    // Calculate sprite position centered on the lane
                    var spriteWidth = GetSpriteWidthForColumn(spriteColumn);
                    var centeredX = noteRect.X + (DefaultNoteSize.X - spriteWidth) / 2;
                    var spritePosition = new Vector2(centeredX, GetCenteredTopY(noteY, DrumChipsSpriteHeight));

                    // Get custom source rectangle for variable-width sprites
                    var sourceRect = GetCustomSpriteSourceRectangleForColumn(spriteColumn);

                    // Check if this is a snare/tom note that uses overlay frames
                    // Use both channel-based AND lane-based detection for maximum compatibility
                    if (IsSnareOrTomChannel(note.Channel) || IsSnareOrTomLane(note.LaneIndex))
                    {
                        // For snare/toms: Draw overlay animation ONLY (frames 0, 1, 10) at correct note depth
                        var overlayFrameIndex = (int)(_animationTimeMs / AnimationFrameDurationMs) % OverlayAnimationRows.Length;
                        var overlayRow = OverlayAnimationRows[overlayFrameIndex];
                        var overlaySourceRect = new Rectangle(sourceRect.X, overlayRow * DrumChipsSpriteHeight, sourceRect.Width, sourceRect.Height);
                        spriteBatch.Draw(_drumChipsTexture.Texture, spritePosition, overlaySourceRect, Color.White, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, ChipDepth);
                    }
                    else
                    {
                        // For all other notes: Draw BOTH base animation (2-9) AND overlay animation (0,1,10)
                        // Use correct depth layer for notes: 0.7f (from PerformanceStage depth structure)
                        // Draw base animation at note depth
                        var baseAnimationFrame = (int)(_animationTimeMs / AnimationFrameDurationMs) % BaseAnimationFrameCount;
                        var baseRow = BaseAnimationStartRow + baseAnimationFrame;
                        var baseSourceRect = new Rectangle(sourceRect.X, baseRow * DrumChipsSpriteHeight, sourceRect.Width, sourceRect.Height);
                        spriteBatch.Draw(_drumChipsTexture.Texture, spritePosition, baseSourceRect, Color.White, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, ChipDepth);


                        // TODO: Add overlay rendering for hit effects when needed
                        // This would be called separately for hit feedback effects
                    }
                }
                else
                {
                    // Invalid sprite column, fallback to colored rectangle
                    if (_whiteTexture != null)
                        spriteBatch.Draw(_whiteTexture, noteRect, null, noteColor, 0f, Vector2.Zero, SpriteEffects.None, 0.70f);
                }
            }
            else
            {
                // Fallback to colored rectangles
                if (_whiteTexture != null)
                    spriteBatch.Draw(_whiteTexture, noteRect, null, noteColor, 0f, Vector2.Zero, SpriteEffects.None, 0.70f);
            }

            // Optional: Draw note value for debugging (can be removed in final version)
        }

        /// <summary>
        /// Draws overlay animations for all active notes in effects pass (called from PerformanceStage)
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing (additive blend mode)</param>
        /// <param name="activeNotes">Notes currently visible on screen</param>
        /// <param name="currentSongTimeMs">Current song time in milliseconds</param>
        [ExcludeFromCodeCoverage]
        public void DrawNoteOverlays(SpriteBatch spriteBatch, IEnumerable<Note> activeNotes, double currentSongTimeMs)
        {
            if (!IsReady || spriteBatch == null || activeNotes == null)
                return;

            foreach (var note in activeNotes)
            {
                DrawNoteOverlay(spriteBatch, note, currentSongTimeMs);
            }
        }

        /// <summary>
        /// Renders overlay animation for a single note
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        /// <param name="note">Note to render overlay for</param>
        /// <param name="currentSongTimeMs">Current song time in milliseconds</param>
        private void DrawNoteOverlay(SpriteBatch spriteBatch, Note note, double currentSongTimeMs)
        {
            if (!IsReady || spriteBatch == null || note == null)
                return;

            // Only draw overlay for non-snare/tom notes (snare/tom use overlay as their main
            // animation). NX draws every chip's bar here.
            if (!_nxChipSheet && (IsSnareOrTomChannel(note.Channel) || IsSnareOrTomLane(note.LaneIndex)))
                return;

            // Validate lane index
            if (note.LaneIndex < 0 || note.LaneIndex >= PerformanceUILayout.LaneCount)
                return;

            var noteY = GetNoteScreenY(note.TimeMs, currentSongTimeMs);

            // Skip notes that are entirely below or above the screen
            if (IsNoteOutsideVisibleRange(noteY))
                return;

            // Only draw overlay if we have drum chips texture with valid, non-disposed texture
            if (_drumChipsTexture == null || _drumChipsTexture.Texture == null || _drumChipsTexture.Texture.IsDisposed)
                return;

            if (_nxChipSheet)
            {
                // NX tUpdateAndDraw_Chip_Drums: the chip's bar from row 0.
                if (GetNxChipCell(note.Channel, _colorCodedLeftBass) is not { } cell)
                    return;
                var barPosition = new Vector2(GetNxChipLeftX(note.LaneIndex, note.Channel),
                    GetCenteredTopY(noteY, DrumChipsSpriteHeight));
                spriteBatch.Draw(_drumChipsTexture.Texture, barPosition, cell, Color.White,
                    0f, Vector2.Zero, Vector2.One, SpriteEffects.None, ChipOverlayDepth);
                return;
            }

            // Map note channel to sprite column
            var spriteColumn = GetSpriteColumnForChannel(note.Channel, _colorCodedLeftBass);
            if (spriteColumn < 0)
                return;

            // Calculate sprite position centered on the lane
            var lanePosition = _lanePositions[note.LaneIndex];
            var spriteWidth = GetSpriteWidthForColumn(spriteColumn);
            var centeredX = lanePosition.X + (DefaultNoteSize.X - spriteWidth) / 2;
            var spritePosition = new Vector2(centeredX, GetCenteredTopY(noteY, DrumChipsSpriteHeight));

            // Get custom source rectangle for variable-width sprites
            var sourceRect = GetCustomSpriteSourceRectangleForColumn(spriteColumn);

            // Draw overlay animation with full opacity (zero transparency) and depth sorting
            var overlayFrameIndex = (int)(_animationTimeMs / AnimationFrameDurationMs) % OverlayAnimationRows.Length;
            var overlayRow = OverlayAnimationRows[overlayFrameIndex];
            var overlaySourceRect = new Rectangle(sourceRect.X, overlayRow * DrumChipsSpriteHeight, sourceRect.Width, sourceRect.Height);
            spriteBatch.Draw(_drumChipsTexture.Texture, spritePosition, overlaySourceRect, Color.White, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, ChipOverlayDepth);
        }

        /// <summary>
        /// Filters notes that should be visible on screen
        /// </summary>
        /// <param name="notes">All notes to check</param>
        /// <param name="currentSongTimeMs">Current song time in milliseconds</param>
        /// <param name="lookAheadMs">How far ahead to look for notes; omit to use the configured <see cref="EffectiveLookAheadMs"/></param>
        /// <returns>Notes that should be rendered</returns>
        public IEnumerable<Note> FilterVisibleNotes(IEnumerable<Note> notes, double currentSongTimeMs, double? lookAheadMs = null)
        {
            if (notes == null)
                return Enumerable.Empty<Note>();

            var startTime = currentSongTimeMs - 200.0; // Small buffer for notes just past judgement
            var endTime = currentSongTimeMs + (lookAheadMs ?? EffectiveLookAheadMs);

            return notes.Where(note => note.TimeMs >= startTime && note.TimeMs <= endTime);
        }

        /// <summary>
        /// Gets the screen Y position for a note at a given time
        /// </summary>
        /// <param name="noteTimeMs">Note timing in milliseconds</param>
        /// <param name="currentSongTimeMs">Current song time in milliseconds</param>
        /// <returns>Y position on screen</returns>
        public double GetNoteScreenY(double noteTimeMs, double currentSongTimeMs)
        {
            return LaneScroll.NoteY(JudgementY, _scrollPixelsPerMs, noteTimeMs, currentSongTimeMs);
        }

        /// <summary>
        /// Top edge for a sprite of <paramref name="height"/> whose vertical centre sits on
        /// <paramref name="centerY"/>. NX draws drum chips at <c>y - 32</c> so the chip
        /// (centred in its 64px cell) crosses the judgement line and its measure line on
        /// its centre; flooring matches <see cref="PerformanceUILayout.MeasureLine"/>.
        /// </summary>
        internal static int GetCenteredTopY(double centerY, double height)
        {
            return (int)Math.Floor(centerY - (height / 2.0));
        }

        /// <summary>
        /// Updates the renderer (call this every frame)
        /// </summary>
        /// <param name="deltaTime">Time elapsed since last update</param>
        public void Update(double deltaTime)
        {
            // Check if resources need to be reloaded (e.g., after device lost/reset)
            CheckAndReloadResources();

            // Update animation timing
            _animationTimeMs += deltaTime * 1000.0; // Convert to milliseconds

            // Update lane flash effects - exponential decay
            const float flashDecayRate = 8.0f; // Decay rate per second
            for (int i = 0; i < _laneFlashAlpha.Length; i++)
            {
                if (_laneFlashAlpha[i] > 0.0f)
                {
                    _laneFlashAlpha[i] *= (float)Math.Exp(-flashDecayRate * deltaTime);

                    // Clamp to 0 when very small to avoid floating point precision issues
                    if (_laneFlashAlpha[i] < 0.01f)
                    {
                        _laneFlashAlpha[i] = 0.0f;
                    }
                }
            }
        }

        /// <summary>
        /// Triggers a flash effect for the specified lane
        /// </summary>
        /// <param name="laneIndex">Lane index (0-9) to trigger flash for</param>
        public void TriggerLaneFlash(int laneIndex)
        {
            if (laneIndex >= 0 && laneIndex < _laneFlashAlpha.Length)
            {
                _laneFlashAlpha[laneIndex] = 1.0f;
            }
        }

        #endregion

        internal static bool IsNoteOutsideVisibleRange(double noteY) =>
            LaneScroll.IsBelowScreen(noteY, DrumChipsSpriteHeight) || noteY < -DrumChipsSpriteHeight / 2.0;

        #region Private Methods

        /// <summary>
        /// Checks if resources are invalid and reloads them if necessary
        /// This handles cases where textures become disposed after stage transitions
        /// </summary>
        private void CheckAndReloadResources()
        {
            // Check if white texture needs to be reloaded
            if (_whiteTexture == null)
            {
                CreateWhiteTexture();
            }

            // Check if drum chips texture needs to be reloaded
            if (_drumChipsTexture == null && !_chipSheetMissing)
            {
                LoadDrumChipsTexture();
            }
        }

        /// <summary>
        /// Draws lane flash effects as semi-transparent white quads
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for drawing</param>
        private void DrawLaneFlashEffects(SpriteBatch spriteBatch)
        {
            if (_whiteTexture == null || spriteBatch == null)
                return;

            for (int i = 0; i < _laneFlashAlpha.Length; i++)
            {
                if (_laneFlashAlpha[i] > 0.0f)
                {
                    // Get lane rectangle (full height)
                    var laneRect = LaneGeometry.Classic.LaneRectangle(i);

                    // Create semi-transparent white color based on flash alpha
                    var flashColor = Color.White * _laneFlashAlpha[i];

                    // Draw the flash effect with layer depth 0.69f (above background, below notes)
                    spriteBatch.Draw(_whiteTexture, laneRect, null, flashColor, 0f, Vector2.Zero, SpriteEffects.None, 0.69f);
                }
            }
        }

        /// <summary>
        /// Loads the drum chips sprite texture for note rendering
        /// </summary>
        private void LoadDrumChipsTexture()
        {
            try
            {
                // Clean up existing texture reference
                if (_drumChipsTexture?.Texture?.IsDisposed == true)
                {
                    _drumChipsTexture = null;
                }

                if (_drumChipsTexture != null)
                {
                    _drumChipsTexture.RemoveReference();
                    _drumChipsTexture = null;
                }

                // Missing sheets use the lane-colored rectangle path for this stage.
                // Avoid allocating a new failed-probe texture on every update.
                var baseTexture = _resourceManager.LoadOptionalTexture(TexturePath.DrumChips);
                _chipSheetMissing = baseTexture == null;
                if (baseTexture?.Texture != null)
                {
                    try
                    {
                        // Create ManagedSpriteTexture from the loaded texture
                        // Sprite sheet: 12 columns x 11 rows, variable width per column, 64px height
                        var spriteWidth = baseTexture.Texture.Width / DrumChipsSpriteColumns;
                        _drumChipsTexture = new ManagedSpriteTexture(
                            _graphicsDevice,
                            baseTexture.Texture,
                            TexturePath.DrumChips,
                            spriteWidth,
                            DrumChipsSpriteHeight
                        );

                        // Release the original reference after creating ManagedSpriteTexture
                        baseTexture.RemoveReference();
                        baseTexture = null;

                    }
                    catch (Exception)
                    {
                        // Clean up on error
                        if (baseTexture != null)
                        {
                            baseTexture.RemoveReference();
                            baseTexture = null;
                        }
                        _drumChipsTexture = null;
                        throw;
                    }
                }
                else
                {
                    _drumChipsTexture = null;
                }
            }
            catch (Exception)
            {
                _drumChipsTexture = null;
            }
        }

        /// <summary>
        /// Acquires the shared cached white pixel for drawing colored rectangles
        /// (HPA-796; also the reacquire path after stage transitions).
        /// </summary>
        private void CreateWhiteTexture()
        {
            try
            {
                // Drop a stale reference before reacquiring through the cache.
                _whiteTextureResource?.RemoveReference();
                _whiteTextureResource = null;
                _whiteTexture = null;
                _whiteTextureResource = _resourceManager.CreateTextureFromColor(Color.White);
                _whiteTexture = _whiteTextureResource?.Texture;
            }
            catch (Exception ex)
            {
                // Failing to acquire this texture is a critical error for the renderer.
                // Rethrow so the NoteRenderer is not instantiated in an invalid state where
                // it would fail silently during the render loop.
                throw new InvalidOperationException("Failed to create essential rendering resources for NoteRenderer.", ex);
            }
        }

        /// <summary>
        /// Maps DTX channel directly to sprite sheet column
        /// This ensures the correct sprite is shown based on the note's channel,
        /// especially important for lanes that have multiple channels (like lane 1 and 8)
        /// 
        /// noteOrder: ['13', '19', '12', '14', '15', '17', '16', '11', '1C', '1A', '18', '1B']
        /// Column positions:
        ///   0='13' BassDrum,      1='19' RideCymbal,      2='12' Snare,          3='14' HighTom,
        ///   4='15' LowTom,        5='17' FloorTom,        6='16' CrashCymbal,    7='11' HiHatClose,
        ///   8='1C' LeftCrash,     9='1A' LeftCrash,       10='18' HiHatOpen,     11='1B' LeftPedal
        /// </summary>
        /// <param name="channel">DTX channel (hex value)</param>
        /// <returns>Sprite column index or -1 if invalid</returns>
        /// <param name="colorCodedLeftBass">
        /// LBD Graphics type B keeps the left bass column; type A draws left bass as LP.
        /// </param>
        internal static int GetSpriteColumnForChannel(int channel, bool colorCodedLeftBass = false)
        {
            return channel switch
            {
                0x13 => 0,  // '13' BassDrum -> Column 0
                0x19 => 1,  // '19' Ride/RD -> Column 1
                0x12 => 2,  // '12' Snare -> Column 2
                0x14 => 3,  // '14' HighTom -> Column 3
                0x15 => 4,  // '15' LowTom -> Column 4
                0x17 => 5,  // '17' FloorTom -> Column 5
                0x16 => 6,  // '16' Crash/CY -> Column 6
                0x11 => 7,  // '11' HiHatClose -> Column 7
                0x1C => colorCodedLeftBass ? 8 : 11, // '1C' LeftBass -> Column 8 (type B) or the LP column 11 (type A)
                0x1A => 9,  // '1A' LeftCrash -> Column 9
                0x18 => 10, // '18' HiHatOpen -> Column 10
                0x1B => 11, // '1B' LeftPedal -> Column 11
                _ => -1     // Invalid channel
            };
        }

        /// <summary>
        /// Gets the sprite width for a specific column based on noteOrder mapping
        /// Column widths based on actual noteOrder: ['13', '19', '12', '14', '15', '17', '16', '11', '1C', '1A', '18', '1B']
        /// Your provided widths: LC:74, HH:48, CY:74, RD:58, SN:64, HT:56, LT:56, FT:56, BD:70, LP:58
        /// </summary>
        /// <param name="columnIndex">Sprite sheet column index (0-11)</param>
        /// <returns>Sprite width in pixels</returns>
        internal static int GetSpriteWidthForColumn(int columnIndex)
        {
            return columnIndex switch
            {
                0 => 70,  // Column 0: '13' BassDrum - BD width: 70
                1 => 58,  // Column 1: '19' RideCymbal - RD width: 58  
                2 => 64,  // Column 2: '12' Snare - SN width: 64
                3 => 56,  // Column 3: '14' HighTom - HT width: 56
                4 => 56,  // Column 4: '15' LowTom - LT width: 56
                5 => 56,  // Column 5: '17' FloorTom - FT width: 56
                6 => 74,  // Column 6: '16' RightCrash - CY width: 74
                7 => 48,  // Column 7: '11' HiHatClose - HH width: 48
                8 => 58,  // Column 8: '1C' LeftBass - LC width: 58
                9 => 74,  // Column 9: '1A' LeftCrash - LC width: 74
                10 => 48, // Column 10: '18' HiHatOpen - HH width: 48
                11 => 58, // Column 11: '1B' LeftPedal - LP width: 58
                _ => 64   // Default width
            };
        }

        /// <summary>
        /// "Performance.ChipSheetLayout": NX's 7_chips_drums.png column order by default;
        /// "cx" keeps the CX column order CX Neon's generated sheet is laid out in.
        /// </summary>
        internal static bool UsesNxChipSheet(ISkinTheme theme) =>
            !string.Equals(theme.GetString("Performance.ChipSheetLayout", "nx"), "cx",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// A channel's cell in NX's 7_chips_drums.png (CStagePerfDrumsScreen): BD, HH, SD,
        /// HT, LT, FT, CY, RD, LBD, LC, HHO, LP from x=0; y and height cover one 64px row.
        /// The left bass drum uses the LP cell, as NX's default LBD graphics (type A) do,
        /// or with <paramref name="colorCodedLeftBass"/> its own cell (type B).
        /// </summary>
        internal static Rectangle? GetNxChipCell(int channel, bool colorCodedLeftBass = false)
        {
            (int x, int width)? cell = channel switch
            {
                0x13 => (0, 70),   // BD
                0x11 => (70, 56),  // HH
                0x12 => (126, 64), // SD
                0x14 => (190, 56), // HT
                0x15 => (246, 56), // LT
                0x17 => (302, 56), // FT
                0x16 => (358, 74), // CY
                0x19 => (432, 48), // RD
                0x1C => colorCodedLeftBass ? (480, 58) : (660, 58), // LBD (type B: own cell; type A: the LP cell)
                0x1A => (538, 74), // LC
                0x18 => (612, 48), // HHO
                0x1B => (660, 58), // LP
                _ => null
            };
            return cell is { } c ? new Rectangle(c.x, 0, c.width, DrumChipsSpriteHeight) : null;
        }

        /// <summary>
        /// NX draws a chip 5px left of its lane's chip X (open hi-hat: 4px).
        /// </summary>
        internal static int GetNxChipLeftX(int laneIndex, int channel) =>
            PerformanceUILayout.NxChipX[Math.Clamp(laneIndex, 0, PerformanceUILayout.NxChipX.Length - 1)]
            - 5 + (channel == 0x18 ? 1 : 0);

        /// <summary>NX animates chip patterns through 8 rows at 70ms a frame.</summary>
        internal static int GetNxPatternFrame(double animationTimeMs) =>
            (int)(animationTimeMs / 70.0) % BaseAnimationFrameCount;

        /// <summary>
        /// Determines if a channel represents snare or tom drums that use overlay frames
        /// instead of base animation frames
        /// </summary>
        /// <param name="channel">DTX channel (hex value)</param>
        /// <returns>True if this is a snare/tom channel that uses overlay frames</returns>
        private bool IsSnareOrTomChannel(int channel)
        {
            return channel switch
            {
                0x12 => true, // Snare - uses overlay frames
                0x14 => true, // High Tom - uses overlay frames  
                0x15 => true, // Low Tom - uses overlay frames
                0x17 => true, // Floor Tom - uses overlay frames
                _ => false    // All other channels use base animation frames
            };
        }

        /// <summary>
        /// Legacy method - Determines if a lane represents snare or tom drums
        /// Kept for compatibility
        /// Updated for CORRECT lane order: LC, HH, LP, SN, HT, DB, LT, FT, CY
        /// </summary>
        /// <param name="laneIndex">DTX lane index (0-9)</param>
        /// <returns>True if this is a snare/tom lane that uses overlay frames</returns>
        private bool IsSnareOrTomLane(int laneIndex)
        {
            return laneIndex switch
            {
                3 => true,  // Lane 3: SN (Snare) - uses overlay frames (now in correct position)
                4 => true,  // Lane 4: HT (High Tom) - uses overlay frames  
                6 => true,  // Lane 6: LT (Low Tom) - uses overlay frames (now in correct position)
                7 => true,  // Lane 7: FT (Floor Tom) - uses overlay frames
                _ => false  // All other lanes use base animation frames
            };
        }

        /// <summary>
        /// Gets custom source rectangle for variable-width sprites by column
        /// Uses correct sprite sheet column ordering and widths
        /// </summary>
        /// <param name="columnIndex">Sprite sheet column index (0-11)</param>
        /// <returns>Source rectangle for the sprite</returns>
        internal static Rectangle GetCustomSpriteSourceRectangleForColumn(int columnIndex)
        {
            if (columnIndex < 0 || columnIndex >= 12)
                return new Rectangle(0, 0, 64, DrumChipsSpriteHeight); // Default

            // Calculate X position dynamically based on accumulated widths from GetSpriteWidthForColumn
            // This ensures single source of truth for sprite widths
            int xPosition = 0;
            for (int i = 0; i < columnIndex; i++)
            {
                xPosition += GetSpriteWidthForColumn(i);
            }

            var spriteWidth = GetSpriteWidthForColumn(columnIndex);

            return new Rectangle(
                xPosition,
                0, // Y will be set by animation frame
                spriteWidth,
                DrumChipsSpriteHeight
            );
        }

        #endregion

        #region IDisposable Implementation

        /// <summary>
        /// Disposes the renderer and releases resources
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
                // HPA-796: release the cached white pixel reference; the raw texture is
                // borrowed from the ResourceManager cache and never disposed here.
                _whiteTextureResource?.RemoveReference();
                _whiteTextureResource = null;
                _whiteTexture = null;
                _drumChipsTexture?.RemoveReference();
                _drumChipsTexture = null;
                _disposed = true;
            }
        }

        #endregion
    }
}
