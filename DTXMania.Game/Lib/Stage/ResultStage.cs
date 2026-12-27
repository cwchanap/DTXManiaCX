using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.Utilities;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// Result stage for displaying performance results after song completion
    /// Shows score, accuracy, combo, and other performance metrics
    /// </summary>
    public class ResultStage : BaseStage, IStageTelemetryProvider
    {
        #region Private Fields

        private SpriteBatch? _spriteBatch;
        private IResourceManager _resourceManager;
        private UIManager _uiManager;
        private IInputManager _inputManager;

        // Result data
        private PerformanceSummary? _performanceSummary;
        private DTXMania.Game.Lib.Song.SongListNode? _selectedSong;
        private int _selectedDifficulty;
        private EInstrumentPart _gameplayInstrument = EInstrumentPart.DRUMS;

        // UI components
        private IFont? _resultFont;
        private IFont? _smallResultFont;
        private IFont? _largeResultFont;
        private IFont? _valueResultFont;
        private IFont? _countResultFont;
        // Optional themed role faces (title/artist/playback captions); null
        // keeps the song-title family faces above for those texts (NX behavior).
        private IFont? _titleResultFont;
        private IFont? _artistResultFont;
        private IFont? _playbackResultFont;
        // Explicit NotoSerifJP faces for strings no preferred face covers.
        // Independent of the theme-driven song-title family above — which may
        // resolve to BIZ UDPGothic or a Latin-only face — and drawn unchecked;
        // every preferred face (role and family alike) is coverage-checked
        // against its real baked glyphs first.
        private IFont? _serifNormalResultFont;
        private IFont? _serifSmallResultFont;
        private ResultScreenModel? _resultModel;
        private ResultRevealState? _revealState;
        private ResultScreenRenderer? _resultRenderer;
        // The CX Neon screen, when the theme asks for it and it could be made; the classic
        // fonts, renderer and white pixel above are then not loaded.
        private NeonResultView? _neonView;
        private SongChart? _playedChart;
        private ISound? _resultSound;
        private ISound? _newRecordSound;
        private Texture2D? _whitePixel;

        // HPA-796: the stage's cached white pixel (ITexture); _whitePixel is its borrowed raw texture.
        private ITexture? _whitePixelResource;
        private bool _newRecordSoundPlayed;
        private bool _resultScreenshotRequested;
        private string? _resultSoundPath;
        private bool _newRecordSoundStarted;

        private sealed record ResultTelemetrySnapshot(
            string? ResultSoundPath,
            bool? NewRecord,
            bool NewRecordSoundStarted,
            ResultSaveState ScoreSaveState,
            string? ScoreSaveError);

        private static readonly ResultTelemetrySnapshot InactiveTelemetry = new(
            null,
            null,
            false,
            ResultSaveState.NotStarted,
            null);
        private volatile ResultTelemetrySnapshot? _telemetrySnapshot;

        // State
        private double _elapsedTime = 0.0;
        private SongChart? _scoreSaveChart;
        private EInstrumentPart _scoreSaveInstrument = EInstrumentPart.DRUMS;
        private Task<ScoreSaveResult>? _scoreSaveTask;
        private ResultSaveState _scoreSaveState = ResultSaveState.NotStarted;
        private string? _scoreSaveError;
        private Stopwatch? _scoreSaveStopwatch;
        private bool _scoreSaveTimedOut;
        private bool _scoreStored;
        private static readonly TimeSpan ScoreSaveTimeout = TimeSpan.FromSeconds(15);

        // Note: Using global stage transition debouncing from BaseGame

        private const string StageClearSoundPath = SoundPath.StageClear;
        private const string FullComboSoundPath = SoundPath.FullCombo;
        private const string ExcellentSoundPath = SoundPath.Excellent;
        private const string NewRecordSoundPath = SoundPath.NewRecord;
        // Not in SoundPath.cs on purpose: sfxgen scrapes that file into the CX Neon
        // pack inventory, which has no fail sound (spec §3).
        private const string StageFailedSoundPath = "Sounds/Stage failed.ogg";

        #endregion

        #region Properties

        public override StageType Type => StageType.Result;

        internal ResultSaveState ScoreSaveState => _scoreSaveState;

        internal string? ScoreSaveError => _scoreSaveError;

        #endregion

        #region Constructor

        public ResultStage(IStageGame game) : base(game)
        {
            // Initialize core systems
            _spriteBatch = CreateSpriteBatch(game.GraphicsDevice);
            _resourceManager = game.ResourceManager;
            _uiManager = new UIManager();
            _inputManager = game.InputManager;
        }

        /// <summary>
        /// Creates the <see cref="SpriteBatch"/> used by this stage. Extracted as a seam so
        /// headless tests can override it (returning null) instead of constructing a real
        /// SpriteBatch, whose internal <see cref="GraphicsResource"/> finalizers crash on an
        /// uninitialized <see cref="GraphicsDevice"/>. Mirrors PerformanceStage.CreateSpriteBatch.
        /// </summary>
        [ExcludeFromCodeCoverage]
        protected virtual SpriteBatch? CreateSpriteBatch(GraphicsDevice graphicsDevice)
            => graphicsDevice != null ? new SpriteBatch(graphicsDevice) : null;

        #endregion

        #region BaseStage Implementation

        protected override void OnActivate()
        {
            // No presentation/save fact from a previous activation may be attributed to
            // this payload while the new run is still initializing.
            _telemetrySnapshot = null;
            _resultModel = null;
            _resultSoundPath = null;
            _newRecordSoundStarted = false;

            ExtractSharedData();
            _scoreSaveChart = null;
            _scoreSaveInstrument = EInstrumentPart.DRUMS;
            _scoreSaveTask = null;
            _scoreSaveStopwatch = null;
            _scoreSaveTimedOut = false;
            _scoreStored = false;
            SetScoreSavePresentation(ResultSaveState.NotStarted);

            var selectedChart = ResolveSelectedChart();
            _playedChart = selectedChart;
            var previousScore = ResolvePreviousScore(selectedChart);
            _resultModel = CreateResultScreenModel(
                _performanceSummary,
                _selectedSong,
                _selectedDifficulty,
                selectedChart,
                previousScore);

            StartPerformanceSummarySave(selectedChart);

            InitializeComponents();
            _revealState = new ResultRevealState();
            _newRecordSoundPlayed = false;
            // StageManager caches this stage instance across plays: without the reset,
            // every result after the first would be silently skipped.
            _resultScreenshotRequested = false;
            UpdateNeonView(0.0);
            PlayResultSound();
            PublishTelemetry();

            // Clear any pending input commands to prevent auto-transition
            if (_inputManager != null)
            {
                _inputManager.ClearPendingCommands();
                _inputManager.ResetKeyRepeatStates();
            }

        }

        protected override void OnDeactivate()
        {
            // The stage instance is reused; after teardown only the inactive defaults may
            // be visible until the next activation publishes its own initialized state.
            _telemetrySnapshot = null;

            ObserveOutstandingSaveTask();

            // Clean up components
            CleanupComponents();
            _resultModel = null;
            _playedChart = null;
            _scoreSaveState = ResultSaveState.NotStarted;
            _scoreSaveError = null;
            _scoreStored = false;
        }

        protected override void OnUpdate(double deltaTime)
        {
            _elapsedTime += deltaTime;
            _revealState?.Update(deltaTime);
            PlayNewRecordSoundIfReady();
            ObservePerformanceSummarySave();

            // Handle input
            HandleInput();

            // After input, so that a skipped entrance shows in this frame.
            UpdateNeonView(deltaTime);

            // Update UI manager
            _uiManager?.Update(deltaTime);
        }

        [ExcludeFromCodeCoverage]
        protected override void OnDraw(double deltaTime)
        {
            var spriteBatch = _spriteBatch;
            if (spriteBatch == null)
                return;

            // BaseGame now renders every stage into the fixed 1280×720 virtual render target and
            // letterbox-scales it once to the window, so no per-stage viewport transform is needed
            // here (the previous CreateViewportTransform call was always identity under that model).
            if (_neonView != null)
            {
                try
                {
                    // The view begins and ends its own batches.
                    DrawNeonViewCore(_neonView, spriteBatch);
                }
                catch (Exception ex)
                {
                    FallBackFromNeon(ex);
                    ClearDrawSurfaceCore(Color.Black);
                }
            }

            if (_neonView == null)
            {
                BeginSpriteBatchCore(spriteBatch);

                if (_resultRenderer != null && _resultModel != null && _revealState != null)
                {
                    _resultRenderer.Draw(spriteBatch, _resultModel, _revealState);
                }
                else
                {
                    DrawBackground(spriteBatch);
                }

                EndSpriteBatchCore(spriteBatch);
            }

            // Schedule after the batch has ended so the queued capture resolves to the
            // fully revealed Result frame from this same draw (HPA-16).
            TryScheduleResultScreenshot();
        }

        #endregion

        #region Automatic Result Screenshot (HPA-16)

        /// <summary>
        /// Requests the one-shot automatic screenshot of the fully revealed Result screen.
        /// Invoked from <see cref="OnDraw"/> after the renderer drew and the sprite batch
        /// ended. Deliberately not gated on <see cref="StagePhase.Normal"/>:
        /// StageManager.DrawTransition draws outgoing Result pixels unchanged, so the first
        /// eligible fully revealed draw can be the exit-transition draw.
        /// </summary>
        internal void TryScheduleResultScreenshot()
        {
            if (_revealState?.IsComplete != true || _resultScreenshotRequested)
                return;

            Task<byte[]?> captureTask;
            try
            {
                captureTask = _game.CaptureScreenshotAsync();
            }
            catch (Exception ex)
            {
                // The concrete BaseGame queue is not expected to throw; if it ever does,
                // consume the one-shot rather than retrying every draw.
                _resultScreenshotRequested = true;
                LogResultScreenshotWarning("Automatic result screenshot request failed.", ex);
                return;
            }

            if (captureTask.IsCompletedSuccessfully && captureTask.Result is null)
            {
                // Existing _pendingScreenshot slot is busy; this request was never queued.
                // Keep _resultScreenshotRequested false so the next Result draw may retry.
                return;
            }

            _resultScreenshotRequested = true;
            _ = CaptureAndSaveResultScreenshotSafeAsync(captureTask);
        }

        private async Task CaptureAndSaveResultScreenshotSafeAsync(Task<byte[]?> captureTask)
        {
            try
            {
                await CaptureAndSaveResultScreenshotAsync(captureTask).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogResultScreenshotWarning("Automatic result screenshot could not be saved.", ex);
            }
        }

        /// <summary>
        /// Persistence seam: awaits the already-queued capture task and writes the PNG
        /// under the screenshots root. Override to inspect accepted capture tasks
        /// without a graphics device or filesystem.
        /// </summary>
        internal virtual async Task CaptureAndSaveResultScreenshotAsync(Task<byte[]?> captureTask)
        {
            var pngBytes = await captureTask.ConfigureAwait(false);
            if (pngBytes is null || pngBytes.Length == 0)
            {
                // Accepted task with no bytes: failed attempt, no retry (one-shot consumed).
                LogResultScreenshotWarning("Automatic result screenshot capture returned no image data.");
                return;
            }

            var screenshotsRoot = AppPaths.GetScreenshotsRoot();
            AppPaths.EnsureDirectory(screenshotsRoot);
            var destinationPath = AppPaths.BuildResultScreenshotPath(screenshotsRoot, DateTime.Now);
            await File.WriteAllBytesAsync(destinationPath, pngBytes).ConfigureAwait(false);
        }

        private void LogResultScreenshotWarning(string message, Exception? exception = null)
        {
            if (exception is null)
                Logger.LogWarning(message);
            else
                Logger.LogWarning(exception, message);
        }

        #endregion

        #region Components

        private void ExtractSharedData()
        {
            _selectedSong = null;
            _selectedDifficulty = 0;
            _gameplayInstrument = EInstrumentPart.DRUMS;

            if (_transitionPayload is PerformanceResult result)
            {
                _performanceSummary = result.Summary ?? CreateDefaultSummary();
                _selectedSong = result.Song;
                _selectedDifficulty = result.Difficulty;
                _gameplayInstrument = result.Instrument;
            }
            else
            {
                // Fallback: create default summary when activated without a performance result
                _performanceSummary = CreateDefaultSummary();
            }
        }

        private static PerformanceSummary CreateDefaultSummary() => new()
        {
            Score = 0,
            MaxCombo = 0,
            ClearFlag = false,
            CompletionReason = CompletionReason.Unknown
        };

        private void InitializeComponents()
        {
            if (!ThemeAsksForNeon || !TryCreateNeonView())
                LoadClassicVisuals();

            // Initialize sounds (optional — failure should not affect visuals)
            try
            {
                _resultSound = LoadSoundForPlate(_resultModel?.PlateKind ?? ResultPlateKind.StageCleared);
                _newRecordSound = _resultModel?.NewRecord == true ? TryLoadSound(NewRecordSoundPath) : null;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Failed to load result sounds");
                _resultSound = null;
                _newRecordSound = null;
            }
        }

        private bool ThemeAsksForNeon =>
            ResultNeonLayout.UsesNeonLayout(_resourceManager?.CurrentTheme ?? SkinTheme.Empty);

        // The Neon screen draws its own sky. BaseStage asks before the view can exist, so
        // this goes by the theme; the classic renderer loads its own background.
        protected override string? GetBackgroundTexturePath() =>
            ThemeAsksForNeon ? null : base.GetBackgroundTexturePath();

        private bool TryCreateNeonView()
        {
            try
            {
                var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
                var content = NeonResultContent.Create(
                    _resultModel!, _playedChart, ResultScreenRenderer.ResolvePlayerName(theme));
                _neonView = NeonResultView.TryCreate(
                    _resourceManager, _game.GraphicsDevice, _game.GraphicsManager, content, Logger);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "CX Neon results screen unavailable");
            }
            return _neonView != null;
        }

        private void UpdateNeonView(double deltaTime)
        {
            if (_neonView == null || _revealState == null)
                return;

            try
            {
                _neonView.Update(deltaTime, _revealState, _scoreSaveState, _scoreStored);
            }
            catch (Exception ex)
            {
                FallBackFromNeon(ex);
            }
        }

        // The run goes on: only the visuals change, so the save, the sounds and the reveal
        // are left alone.
        private void FallBackFromNeon(Exception ex)
        {
            _neonView?.Release();
            _neonView = null;
            Logger.LogWarning(ex, "CX Neon results screen unavailable");
            LoadClassicVisuals();
        }

        private void LoadClassicVisuals()
        {
            // HPA-796: acquire the cached white pixel once per activation; the result
            // renderer borrows the raw texture and never disposes it.
            _whitePixelResource = _resourceManager.CreateTextureFromColor(Color.White);
            _whitePixel = _whitePixelResource?.Texture;

            // Initialize fonts and renderer (core visual components)
            try
            {
                _resultFont = CreateResultFont();
                _smallResultFont = CreateSmallResultFont();
                _largeResultFont = CreateLargeResultFont();
                // Optional roles are acquired independently: one failure leaves
                // that role on the coverage fallback chain instead of disabling
                // the whole result renderer.
                _valueResultFont = AcquireOptionalRoleFont(CreateValueFont, "value");
                _countResultFont = AcquireOptionalRoleFont(CreateCountFont, "count");
                _titleResultFont = AcquireOptionalRoleFont(CreateTitleFont, "title");
                _artistResultFont = AcquireOptionalRoleFont(CreateArtistFont, "artist");
                _playbackResultFont = AcquireOptionalRoleFont(CreatePlaybackFont, "playback");
                _serifNormalResultFont = AcquireOptionalRoleFont(CreateSerifNormalResultFont, "serif-normal");
                _serifSmallResultFont = AcquireOptionalRoleFont(CreateSerifSmallResultFont, "serif-small");
                _resultRenderer = CreateResultRenderer();
                // A null model throws inside Load as before; the catch disables visuals.
                _resultRenderer?.Load(_resultModel!);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Failed to initialize result renderer; result visuals are disabled for this run");
                _resultFont?.RemoveReference();
                _smallResultFont?.RemoveReference();
                _largeResultFont?.RemoveReference();
                _valueResultFont?.RemoveReference();
                _countResultFont?.RemoveReference();
                _titleResultFont?.RemoveReference();
                _artistResultFont?.RemoveReference();
                _playbackResultFont?.RemoveReference();
                _serifNormalResultFont?.RemoveReference();
                _serifSmallResultFont?.RemoveReference();
                _resultRenderer?.Dispose();
                _resultFont = null;
                _smallResultFont = null;
                _largeResultFont = null;
                _valueResultFont = null;
                _countResultFont = null;
                _titleResultFont = null;
                _artistResultFont = null;
                _playbackResultFont = null;
                _serifNormalResultFont = null;
                _serifSmallResultFont = null;
                _resultRenderer = null;
            }
        }

        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateResultFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return _resourceManager.LoadFont(
                theme.GetSongTitleFontFamily(), ResultScreenRenderer.ResolveNormalFontSize(theme));
        }

        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateSmallResultFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return _resourceManager.LoadFont(theme.GetSongTitleFontFamily(), ResultUILayout.Fonts.Small);
        }

        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateLargeResultFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return _resourceManager.LoadFont(
                "NotoSerifJP", ResultScreenRenderer.ResolveLargeFontSize(theme), FontStyle.Bold);
        }

        /// <summary>
        /// Run one optional-role creator without letting its failure reach the
        /// outer initialization catch; a null result keeps the role on the
        /// coverage fallback chain.
        /// </summary>
        private IFont? AcquireOptionalRoleFont(Func<IFont?> acquire, string role)
        {
            try
            {
                return acquire();
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Result {Role} font failed to load; keeping the serif face", role);
                return null;
            }
        }

        /// <summary>
        /// Acquire one optional role face; an empty family, a failed load, or
        /// a font that is not the requested face (flagged default fallback or
        /// silent family substitution) yields null so the shared fallback
        /// chain keeps the role. Rejected owned references are released
        /// immediately.
        /// </summary>
        private IFont? TryLoadRoleFont(string family, int size)
        {
            if (family.Length == 0 || _resourceManager == null)
                return null;
            try
            {
                var font = _resourceManager.LoadFont(family, size);
                if (font != null
                    && (font.IsDefaultFontFallback || DisplayText.IsSubstitutedFontFamily(font, family)))
                {
                    font.RemoveReference();
                    return null;
                }
                return font;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Result role font '{Family}' failed to load; keeping the serif face", family);
                return null;
            }
        }

        /// <summary>
        /// Optional Latin display font for numeric values; null (NX) keeps the
        /// song-title family fonts for every text.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateValueFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return TryLoadRoleFont(
                ResultScreenRenderer.ResolveValueFontFamily(theme),
                ResultScreenRenderer.ResolveValueFontSize(theme));
        }

        /// <summary>
        /// Smaller companion of <see cref="CreateValueFont"/> for judgement
        /// counts and percentages; null keeps the song-title family fonts.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateCountFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return TryLoadRoleFont(
                ResultScreenRenderer.ResolveValueFontFamily(theme),
                ResultScreenRenderer.ResolveCountFontSize(theme));
        }

        /// <summary>
        /// Optional display face for the song title; null leaves the role to
        /// the coverage fallback chain (NX). Per-string coverage is checked at
        /// draw time.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateTitleFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return TryLoadRoleFont(
                ResultScreenRenderer.ResolveTitleFontFamily(theme),
                ResultScreenRenderer.ResolveTitleFontSize(theme));
        }

        /// <summary>
        /// Optional face for the artist caption; null leaves the role to the
        /// coverage fallback chain.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateArtistFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return TryLoadRoleFont(
                ResultScreenRenderer.ResolveArtistFontFamily(theme),
                ResultScreenRenderer.ResolveArtistFontSize(theme));
        }

        /// <summary>
        /// Optional mono caption face for the playback/save/hit-timing group;
        /// null leaves every playback row to the coverage fallback chain.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreatePlaybackFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return TryLoadRoleFont(
                ResultScreenRenderer.ResolvePlaybackFontFamily(theme),
                ResultScreenRenderer.ResolvePlaybackFontSize(theme));
        }

        /// <summary>
        /// Explicit NotoSerifJP face at the normal role's size — the
        /// theme-independent fallback for strings no preferred face (themed
        /// role or covering song-title family) covers, drawn unchecked.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateSerifNormalResultFont()
        {
            var theme = _resourceManager.CurrentTheme ?? SkinTheme.Empty;
            return _resourceManager.LoadFont(
                "NotoSerifJP", ResultScreenRenderer.ResolveNormalFontSize(theme));
        }

        /// <summary>
        /// Explicit NotoSerifJP face at the small role's size; companion of
        /// <see cref="CreateSerifNormalResultFont"/>.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal virtual IFont? CreateSerifSmallResultFont()
        {
            return _resourceManager.LoadFont("NotoSerifJP", ResultUILayout.Fonts.Small);
        }

        internal virtual ResultScreenRenderer CreateResultRenderer()
        {
            // _whitePixel is borrowed (stage-owned): the renderer draws the
            // playback backdrop with it but never disposes it.
            return new ResultScreenRenderer(_resourceManager, _smallResultFont, _resultFont, _largeResultFont,
                _valueResultFont, _countResultFont, _whitePixel, Logger,
                _titleResultFont, _artistResultFont, _playbackResultFont,
                _serifNormalResultFont, _serifSmallResultFont);
        }

        private void CleanupComponents()
        {
            // Cleanup resources — child renderers are disposed first; the cached white
            // pixel is released only afterwards (HPA-796 ownership order).
            _neonView?.Release();
            _neonView = null;
            _resultRenderer?.Dispose();
            _resultRenderer = null;
            _whitePixelResource?.RemoveReference();
            _whitePixelResource = null;
            _whitePixel = null;
            _resultFont?.RemoveReference();
            _resultFont = null;
            _smallResultFont?.RemoveReference();
            _smallResultFont = null;
            _valueResultFont?.RemoveReference();
            _valueResultFont = null;
            _countResultFont?.RemoveReference();
            _countResultFont = null;
            _largeResultFont?.RemoveReference();
            _largeResultFont = null;
            _titleResultFont?.RemoveReference();
            _titleResultFont = null;
            _artistResultFont?.RemoveReference();
            _artistResultFont = null;
            _playbackResultFont?.RemoveReference();
            _playbackResultFont = null;
            _serifNormalResultFont?.RemoveReference();
            _serifNormalResultFont = null;
            _serifSmallResultFont?.RemoveReference();
            _serifSmallResultFont = null;
            _resultSound?.RemoveReference();
            _resultSound = null;
            _newRecordSound?.RemoveReference();
            _newRecordSound = null;
            _resultSoundPath = null;
            _newRecordSoundStarted = false;
        }

        internal virtual SongChart? ResolveSelectedChart()
        {
            return _selectedSong?.GetCurrentDifficultyChart(_selectedDifficulty);
        }

        internal virtual SongScore? ResolvePreviousScore(SongChart? selectedChart)
        {
            if (_selectedSong == null || _performanceSummary == null)
                return null;

            // Non-default speeds never fall back to another variant. For the default
            // (1.00x) bucket, use GetDefaultSpeedScore so legacy SET.def nodes — which
            // populate the Scores[] array directly without publishing a ScoreVariants
            // entry — still resolve their previously-played score instead of appearing
            // as a first play.
            var speed = _performanceSummary.PlaySpeedPercent;
            // _selectedDifficulty is the song-select cursor, not necessarily the
            // played chart's score slot; resolve the effective slot so the
            // previous score matches ResolveSelectedChart (HPA-732).
            var scoreIndex = _selectedSong.ResolveEffectiveDifficultyIndex(_selectedDifficulty);
            if (speed == PlaySpeedRange.Default)
                return _selectedSong.GetDefaultSpeedScore(scoreIndex);

            return _selectedSong.GetScore(scoreIndex, speed);
        }

        internal virtual ResultScreenModel CreateResultScreenModel(
            PerformanceSummary? summary,
            DTXMania.Game.Lib.Song.SongListNode? selectedSong,
            int selectedDifficulty,
            SongChart? selectedChart,
            SongScore? previousScore)
        {
            return ResultScreenModel.Create(summary, selectedSong, selectedDifficulty, selectedChart, previousScore);
        }

        internal virtual Task<ScoreSaveResult> SavePerformanceSummaryAsync(
            int chartId,
            EInstrumentPart instrument,
            PerformanceSummary summary)
        {
            // Resolved at save time (HPA-801): genuine library operations require
            // a non-null game-owned instance — no silent fallback.
            var library = _game.SongLibrary ?? throw new InvalidOperationException(
                "Result score save requires the game-owned song library, but the game exposes none " +
                "(BaseGame.CreateLoadContentServices must construct it before the StageManager).");
            return library.Scores.UpdateScoreAsync(
                chartId,
                instrument,
                summary);
        }

        private void StartPerformanceSummarySave(SongChart? selectedChart)
        {
            if (_scoreSaveState == ResultSaveState.Saving)
                return;

            // A previous save may still be running even though the state is
            // Failed: ObservePerformanceSummarySave deliberately retains the
            // task after a timeout so a late completion can reconcile the UI
            // to SAVED. Starting a second save here would orphan that write
            // and allow two concurrent database operations for the same RunId
            // (database contention + unobserved task failures). Refuse to
            // retry until the previous task has completed; the player can
            // press Activate again after the late reconciliation resolves.
            var outstandingTask = _scoreSaveTask;
            if (outstandingTask != null && !outstandingTask.IsCompleted)
                return;

            if (selectedChart == null ||
                selectedChart.Id <= 0 ||
                _performanceSummary == null ||
                !_performanceSummary.IsSavable)
            {
                return;
            }

            _scoreSaveChart = selectedChart;
            _scoreSaveInstrument = _gameplayInstrument;
            SetScoreSavePresentation(ResultSaveState.Saving);
            _scoreSaveStopwatch = Stopwatch.StartNew();
            _scoreSaveTimedOut = false;

            try
            {
                _scoreSaveTask = SavePerformanceSummaryAsync(
                    selectedChart.Id,
                    _scoreSaveInstrument,
                    _performanceSummary);
            }
            catch (Exception ex)
            {
                _scoreSaveTask = null;
                _scoreSaveStopwatch = null;
                _scoreSaveTimedOut = false;
                SetScoreSavePresentation(ResultSaveState.Failed, ex.Message);
            }
        }

        private void ObservePerformanceSummarySave()
        {
            var task = _scoreSaveTask;
            if (task == null)
                return;

            if (!task.IsCompleted)
            {
                if (!_scoreSaveTimedOut
                    && _scoreSaveStopwatch != null
                    && _scoreSaveStopwatch.Elapsed >= ScoreSaveTimeout)
                {
                    // Report the timeout as FAILED but retain the task so a
                    // late completion can still reconcile the UI to SAVED.
                    // The save is not cancelled (the score service's
                    // UpdateScoreAsync does not accept a CancellationToken), so the database
                    // write may still commit after the deadline; clearing the
                    // task here would orphan that write and leave the player
                    // looking at a permanent FAILED for a save that succeeded.
                    _scoreSaveTimedOut = true;
                    _scoreSaveStopwatch = null;
                    SetScoreSavePresentation(
                        ResultSaveState.Failed,
                        "The score save timed out and could not be completed.");
                }
                return;
            }

            _scoreSaveTask = null;
            _scoreSaveStopwatch = null;
            _scoreSaveTimedOut = false;

            try
            {
                var result = task.GetAwaiter().GetResult();
                // Once stored, the score stays stored, whatever a retry reports.
                _scoreStored |= result.IsStored;
                if (result.IsSuccess)
                {
                    SetScoreSavePresentation(ResultSaveState.Saved);
                }
                else
                {
                    SetScoreSavePresentation(
                        ResultSaveState.Failed,
                        result.ErrorMessage ?? "The score could not be saved.");
                }
            }
            catch (Exception ex)
            {
                SetScoreSavePresentation(
                    ResultSaveState.Failed,
                    ex.GetBaseException().Message);
            }
        }

        private void SetScoreSavePresentation(
            ResultSaveState state,
            string? error = null)
        {
            _scoreSaveState = state;
            _scoreSaveError = state == ResultSaveState.Failed
                ? string.IsNullOrWhiteSpace(error)
                    ? "The score could not be saved."
                    : error.Trim()
                : null;
            _resultModel?.SetSavePresentation(
                new ResultSavePresentation(_scoreSaveState, _scoreSaveError, _scoreStored));
            PublishTelemetry();
        }

        private void ObserveOutstandingSaveTask()
        {
            var task = _scoreSaveTask;
            if (task == null)
                return;

            if (task.IsCompleted)
            {
                if (task.IsFaulted)
                    _ = task.Exception;
                return;
            }

            _ = task.ContinueWith(
                completed =>
                {
                    if (completed.IsFaulted)
                        _ = completed.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        #endregion

        #region Input Handling

        private void HandleInput()
        {
            if (_inputManager == null)
                return;

            // Process queued input commands from InputManager
            InputCommand? command;
            while ((command = _inputManager.GetNextCommand()) != null)
            {
                if (ExecuteInputCommand(command.Value))
                {
                    _inputManager.ClearPendingCommands();
                    break;
                }
            }
        }

        private bool ExecuteInputCommand(InputCommand command)
        {
            switch (command.Type)
            {
                case InputCommandType.Activate:
                case InputCommandType.Back:
                    if (_revealState != null && !_revealState.IsComplete)
                    {
                        _revealState.Complete();
                        PlayNewRecordSoundIfReady();
                        return true;
                    }

                    if (_scoreSaveState == ResultSaveState.Saving)
                        return true;

                    if (_scoreSaveState == ResultSaveState.Failed &&
                        command.Type == InputCommandType.Activate)
                    {
                        StartPerformanceSummarySave(_scoreSaveChart);
                        return true;
                    }

                    if (_game.CanPerformStageTransition())
                    {
                        _game.MarkStageTransition();
                        ReturnToSongSelect();
                    }
                    break;
            }

            return false;
        }

        private void ReturnToSongSelect()
        {
            // Return to song selection stage
            StageManager?.ChangeStage(StageType.SongSelect,
                new DTXManiaFadeTransition(0.5));
        }

        #endregion

        #region Sound

        internal static string ResultSoundPathFor(ResultPlateKind plateKind)
        {
            return plateKind switch
            {
                ResultPlateKind.Excellent => ExcellentSoundPath,
                ResultPlateKind.FullCombo => FullComboSoundPath,
                ResultPlateKind.StageCleared => StageClearSoundPath,
                ResultPlateKind.Failed => StageFailedSoundPath,
                _ => throw new ArgumentOutOfRangeException(nameof(plateKind))
            };
        }

        private ISound? LoadSoundForPlate(ResultPlateKind plateKind)
        {
            return TryLoadSound(ResultSoundPathFor(plateKind));
        }

        private ISound? TryLoadSound(string path)
        {
            if (_resourceManager == null || string.IsNullOrWhiteSpace(path))
                return null;

            try
            {
                if (!_resourceManager.ResourceExists(path))
                    return null;

                if (!_resourceManager.TryLoadSound(path, out var sound))
                {
                    // TryLoadSound reports the failure LoadSound hides behind its
                    // silent fallback; a failed load releases the fallback it got.
                    sound?.RemoveReference();
                    return null;
                }

                return sound;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void PlayResultSound()
        {
            if (_resultModel == null || _resultSound?.Play() == null)
                return;

            _resultSoundPath = ResultSoundPathFor(_resultModel.PlateKind);
            PublishTelemetry();
        }

        private void PlayNewRecordSoundIfReady()
        {
            if (_newRecordSoundPlayed || _resultModel?.NewRecord != true || _revealState?.IsComplete != true)
                return;

            if (_newRecordSound?.Play() != null)
            {
                _newRecordSoundStarted = true;
                PublishTelemetry();
            }
            _newRecordSoundPlayed = true;
        }

        #endregion

        #region Drawing

        [ExcludeFromCodeCoverage]
        protected virtual void BeginSpriteBatchCore(SpriteBatch spriteBatch) => spriteBatch.Begin();

        [ExcludeFromCodeCoverage]
        protected virtual void EndSpriteBatchCore(SpriteBatch spriteBatch) => spriteBatch.End();

        [ExcludeFromCodeCoverage]
        protected virtual void ClearDrawSurfaceCore(Color color) => _spriteBatch!.GraphicsDevice.Clear(color);

        [ExcludeFromCodeCoverage]
        internal virtual void DrawNeonViewCore(NeonResultView view, SpriteBatch spriteBatch) =>
            view.Draw(spriteBatch);

        [ExcludeFromCodeCoverage]
        private void DrawBackground(SpriteBatch spriteBatch)
        {
            // Draw DTXManiaNX authentic background graphics (8_background.jpg)
            DrawStageBackground(spriteBatch);

            // Draw fallback if no background loaded.
            // BaseGame renders every stage into the fixed 1280x720 virtual render target and
            // letterbox-scales it once to the window, so author the fallback rect in virtual
            // coords (no per-stage viewport transform is applied here).
            if (!IsBackgroundReady)
            {
                var backgroundRect = new Rectangle(0, 0,
                    ResultUILayout.NXViewport.Width, ResultUILayout.NXViewport.Height);
                var backgroundColor = ResultUILayout.Background.BackgroundColor;

                DrawFallbackBackground(spriteBatch, backgroundRect, backgroundColor);
            }
        }

        [ExcludeFromCodeCoverage]
        internal virtual Viewport GetBackgroundViewport()
        {
            // Virtual test seam with no production caller — overrides return without the base body.
            return _spriteBatch!.GraphicsDevice.Viewport;
        }

        internal virtual void DrawFallbackBackground(SpriteBatch spriteBatch, Rectangle backgroundRect, Color backgroundColor)
        {
            if (_whitePixel != null)
            {
                DrawTexture(spriteBatch, _whitePixel, backgroundRect, backgroundColor);
            }
        }

        [ExcludeFromCodeCoverage]
        internal virtual void DrawTexture(SpriteBatch spriteBatch, Texture2D texture, Rectangle destinationRectangle, Color color)
        {
            spriteBatch.Draw(texture, destinationRectangle, color);
        }

        #endregion

        #region Telemetry

        private void PublishTelemetry()
        {
            _telemetrySnapshot = new ResultTelemetrySnapshot(
                _resultSoundPath,
                _resultModel?.NewRecord,
                _newRecordSoundStarted,
                _scoreSaveState,
                _scoreSaveError);
        }

        public void PopulateTelemetry(GameTelemetrySnapshot telemetry)
        {
            ArgumentNullException.ThrowIfNull(telemetry);

            // StageManager exposes the stage before OnActivate copies the payload;
            // run facts must come from the immutable payload so polls cannot tear them.
            if (_transitionPayload is PerformanceResult result)
            {
                telemetry.SelectedSongTitle = result.Song?.DisplayTitle ?? result.Song?.Title;
                telemetry.SelectedDifficulty = result.Difficulty;
                telemetry.PlaybackAnchorCapturedFrameCount = result.PlaybackAnchorCapturedFrameCount;
                telemetry.PlaybackAnchorSongTimeMs = result.PlaybackAnchorSongTimeMs;
                if (result.Summary is { } summary)
                {
                    telemetry.ApplyPerformanceSummary(summary);
                    telemetry.StageCompleted = true;
                }
            }

            // Presentation and save facts are copied as one update-thread publication.
            // Before activation publishes (or after deactivation clears it), the inactive
            // defaults cannot attribute a previous run's state to the payload above.
            var state = _telemetrySnapshot ?? InactiveTelemetry;
            telemetry.ResultSoundPath = state.ResultSoundPath;
            telemetry.NewRecord = state.NewRecord;
            telemetry.NewRecordSoundStarted = state.NewRecordSoundStarted;
            telemetry.ScoreSaveStatus = state.ScoreSaveState.ToString();
            telemetry.ScoreSaveError = state.ScoreSaveError;
        }

        #endregion

        #region Disposal

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _spriteBatch?.Dispose();
                _uiManager?.Dispose();
                CleanupComponents();
            }

            base.Dispose(disposing);
        }

        #endregion
    }
}
