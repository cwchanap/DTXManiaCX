using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Resources;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SongRank = DTXMania.Game.Lib.Song.Entities.SongRank;

namespace DTXMania.Game.Lib.Song.Components
{
    /// <summary>
    /// Draws song bar titles and resolves clear lamps.
    /// Equivalent to DTXManiaNX song bar generation methods.
    ///
    /// HPA-1224: a title is drawn once into its own render target, which the bar
    /// then draws directly as a texture. There is no GPU readback and no per-title
    /// CPU buffer. <see cref="SongListDisplay"/> owns the pooled targets and calls
    /// <see cref="RenderTitle"/> in the Update phase only, so render-target
    /// switches never happen mid-draw.
    /// </summary>
    public class SongBarRenderer : IDisposable
    {
        #region Constants

        private const int TITLE_TEXTURE_WIDTH = SongSelectionUILayout.SongBars.TitleTextureWidth;
        private const int TITLE_TEXTURE_HEIGHT = SongSelectionUILayout.SongBars.TitleTextureHeight;
        private const int DifficultyCount = 5;

        #endregion

        #region Fields

        private readonly GraphicsDevice _graphicsDevice;
        private readonly IResourceManager _resourceManager;
        private SpriteFont? _font;

        // HPA-796: the renderer owns one cached white pixel from the ResourceManager
        // (RemoveReference on Dispose); the generator borrows its raw texture.
        private ITexture? _whitePixelResource;
        private SpriteBatch? _spriteBatch;

        // Clear lamps are generated once per (difficulty, clear status) and owned by
        // the generator, which must stay alive while bars draw them.
        private DefaultGraphicsGenerator? _graphicsGenerator;
        private bool _disposed;

        #endregion

        #region Constructor

        public SongBarRenderer(GraphicsDevice graphicsDevice, IResourceManager resourceManager,
                              RenderTarget2D sharedRenderTarget)
        {
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _resourceManager = resourceManager ?? throw new ArgumentNullException(nameof(resourceManager));
            if (sharedRenderTarget == null)
                throw new ArgumentNullException(nameof(sharedRenderTarget));

            _whitePixelResource = _resourceManager.CreateTextureFromColor(Color.White);

            try
            {
                // The generator's constructor throws on a null white pixel, preserving
                // the fail-fast when CreateTextureFromColor returned nothing.
                _graphicsGenerator = new DefaultGraphicsGenerator(_graphicsDevice, sharedRenderTarget, _whitePixelResource?.Texture!);
                _spriteBatch = new SpriteBatch(_graphicsDevice);
            }
            catch
            {
                _graphicsGenerator?.Dispose();
                _graphicsGenerator = null;
                _whitePixelResource?.RemoveReference();
                _whitePixelResource = null;
                throw;
            }
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Set the font for title rendering. Null clears it.
        /// </summary>
        public void SetFont(SpriteFont? font)
        {
            _font = font;
        }

        /// <summary>
        /// Generates every clear-lamp variant up front, so scrolling never has to
        /// generate one. There are only difficulty × status variants.
        /// </summary>
        public void PreGenerateClearLamps()
        {
            if (_graphicsGenerator == null)
                return;

            for (int difficulty = 0; difficulty < DifficultyCount; difficulty++)
            {
                foreach (ClearStatus status in Enum.GetValues<ClearStatus>())
                    _graphicsGenerator.GenerateEnhancedClearLamp(difficulty, status);
            }
        }

        /// <summary>
        /// Creates a render target sized for one bar title. The caller owns it.
        /// </summary>
        public RenderTarget2D CreateTitleTarget()
        {
            return new RenderTarget2D(
                _graphicsDevice,
                TITLE_TEXTURE_WIDTH,
                TITLE_TEXTURE_HEIGHT,
                false,
                SurfaceFormat.Color,
                DepthFormat.None,
                0,
                RenderTargetUsage.PreserveContents);
        }

        /// <summary>
        /// Draws a node's title into <paramref name="target"/>: rendered at 2x
        /// (NX-authentic) and drawn by the bar at 0.5x for anti-aliased text, with
        /// long titles compressed horizontally. Must run in the Update phase.
        /// <paramref name="font"/> is the per-bar display face the cache entry
        /// already chose for this title (null keeps the shared <see cref="SetFont"/>
        /// font, the CJK-capable fallback). Returns false when no font is set or
        /// there is nothing to draw.
        /// </summary>
        public bool RenderTitle(
            SongListNode songNode, RenderTarget2D target, SpriteFont? font = null,
            float titleLeftX = 0f, Rectangle? titleBand = null, Rectangle? counterBounds = null)
        {
            var face = font ?? _font;
            if (face == null || _spriteBatch == null || songNode == null || target == null)
                return false;

            var displayText = GetDisplayText(songNode);
            if (string.IsNullOrEmpty(displayText))
                return false;

            try
            {
                // NX-authentic: 2x render, 0.5x display for anti-aliased text
                var renderScale = SongSelectionUILayout.SongBars.TitleRenderScale;
                var theme = _resourceManager.CurrentTheme;

                // Measure text at native scale, then project to 2x to determine if compression is needed
                var textSize = face.MeasureString(displayText);
                var scaledTextWidth = textSize.X * renderScale;
                bool latest = songNode.OnlineSong != null;
                var maxRenderWidth = titleBand is { } band
                    ? ResolveMaxTitleRenderWidth(theme, latest, titleLeftX, band, counterBounds)
                    : ResolveMaxTitleRenderWidth(theme, latest);

                // Calculate horizontal compression if text exceeds max width
                float horizontalScale = renderScale;
                if (scaledTextWidth > maxRenderWidth)
                {
                    horizontalScale = maxRenderWidth / textSize.X;
                }

                var previousRenderTargets = _graphicsDevice.GetRenderTargets();
                try
                {
                    _graphicsDevice.SetRenderTarget(target);
                    _graphicsDevice.Clear(Color.Transparent);

                    _spriteBatch.Begin();
                    try
                    {
                        var textColor = GetNodeTypeColor(songNode, theme);
                        var textScale = new Vector2(horizontalScale, renderScale);
                        var scaledLineSpacing = face.LineSpacing * renderScale;
                        var position = new Vector2(
                            SongSelectionUILayout.SongBars.TextPositionX,
                            (TITLE_TEXTURE_HEIGHT - scaledLineSpacing) / 2);

                        // Shadow at 2x for crisp shadow at display size
                        var shadowOffset = new Vector2(2, 2); // 2px at render resolution; 1px at TitleDisplayScale (0.5x)
                        var shadowColor = Color.Black * 0.6f;
                        _spriteBatch.DrawString(face, displayText, position + shadowOffset, shadowColor,
                            0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);

                        _spriteBatch.DrawString(face, displayText, position, textColor,
                            0f, Vector2.Zero, textScale, SpriteEffects.None, 0f);
                    }
                    finally
                    {
                        _spriteBatch.End();
                    }
                }
                finally
                {
                    _graphicsDevice.SetRenderTargets(previousRenderTargets);
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Render-pixel ceiling for one pooled title's ink: the title texture's
        /// own capacity and the tightest positive screen-edge budget among the
        /// selected and unselected positions under <paramref name="theme"/>,
        /// whichever binds first. A position parked off-screen has no budget
        /// and must not zero the texture shared with visible positions.
        /// Displayed ink is render width ×
        /// <see cref="SongSelectionUILayout.SongBars.TitleDisplayScale"/>.
        /// </summary>
        internal static float ResolveMaxTitleRenderWidth(ISkinTheme theme)
        {
            var textureCapacity = TITLE_TEXTURE_WIDTH - SongSelectionUILayout.SongBars.TextPositionX * 2;
            var selectedTitleX = SongListDisplay.ResolveSelectedBarX(theme)
                + SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX;
            var unselectedTitleX = SongListDisplay.ResolveUnselectedBarX(theme)
                + SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX;
            var selectedBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(selectedTitleX);
            var unselectedBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(unselectedTitleX);
            var visibleBudget = selectedBudget > 0f && unselectedBudget > 0f
                ? Math.Min(selectedBudget, unselectedBudget)
                : Math.Max(selectedBudget, unselectedBudget);

            return visibleBudget > 0f
                ? Math.Min(textureCapacity, visibleBudget * SongSelectionUILayout.SongBars.TitleRenderScale)
                : textureCapacity;
        }

        /// <summary>The shared title budget for a node, after the Latest rows' shift.</summary>
        internal static float ResolveMaxTitleRenderWidth(ISkinTheme theme, bool latest)
        {
            float width = ResolveMaxTitleRenderWidth(theme);
            return latest
                ? Math.Max(0f, width - SongSelectionUILayout.SongBars.Latest.TitleShift
                    * SongSelectionUILayout.SongBars.TitleRenderScale)
                : width;
        }

        /// <summary>
        /// Title render budget for a row at <paramref name="titleBand"/>: the shared budget,
        /// tightened by the item counter's occupied bounds when the band crosses the counter.
        /// </summary>
        internal static float ResolveMaxTitleRenderWidth(
            ISkinTheme theme, bool latest, float titleLeftX, Rectangle titleBand, Rectangle? counterBounds)
        {
            float width = ResolveMaxTitleRenderWidth(theme, latest);
            if (counterBounds is { Width: > 0, Height: > 0 } counter)
            {
                float displayBudget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(
                    titleLeftX, titleBand.Top, titleBand.Height, counter);
                width = Math.Min(width, displayBudget * SongSelectionUILayout.SongBars.TitleRenderScale);
            }
            return Math.Max(0f, width);
        }

        /// <summary>
        /// Clear lamp for a score node at one difficulty and exact speed profile,
        /// or null for non-score nodes. The generator owns the texture (do not
        /// release it).
        /// </summary>
        public ITexture? GetClearLamp(SongListNode? songNode, int difficulty, int playSpeedPercent)
        {
            if (songNode == null || songNode.Type != NodeType.Score || _graphicsGenerator == null)
                return null;

            return _graphicsGenerator.GenerateEnhancedClearLamp(
                difficulty,
                ResolveClearStatus(songNode, difficulty, playSpeedPercent));
        }

        #endregion

        #region Static Helpers

        /// <summary>The colour scaled in RGB only (a CSS brightness filter), alpha kept.</summary>
        internal static Color ScaleBrightness(Color color, float factor) => new(
            (int)MathF.Round(color.R * factor), (int)MathF.Round(color.G * factor),
            (int)MathF.Round(color.B * factor), color.A);

        /// <summary>
        /// Resolve a node's chart picture (#PREIMAGE) to an existing absolute path, or
        /// null when the chart names none, the named file is missing, or the reference
        /// is unusable. Shared by song rows, the Chart author window and the big picture.
        /// </summary>
        internal static string? GetResolvedPreviewImagePath(
            SongListNode? songNode,
            Func<string, bool>? fileExists = null,
            Func<string, IEnumerable<string>>? listEntries = null,
            Func<string, bool>? directoryExists = null)
        {
            var chart = songNode?.DatabaseChart;
            var filePath = chart?.FilePath;
            if (chart == null || string.IsNullOrEmpty(filePath))
                return null;

            string? songDirectory;
            try
            {
                songDirectory = Path.GetDirectoryName(filePath);
            }
            catch (Exception)
            {
                return null;
            }

            return ResolvePreviewImagePath(
                songDirectory, chart.PreviewImage, fileExists, listEntries, directoryExists);
        }

        /// <summary>
        /// Stable pure-string identity of a node's chart picture reference for negative
        /// caching; null when the chart carries no usable #PREIMAGE reference.
        /// </summary>
        internal static string? GetPreviewImageReference(SongListNode? songNode)
        {
            var chart = songNode?.DatabaseChart;
            if (chart == null
                || string.IsNullOrEmpty(chart.FilePath)
                || string.IsNullOrEmpty(chart.PreviewImage)
                || chart.PreviewImage.IndexOf('\0') >= 0)
            {
                return null;
            }

            return chart.FilePath + "\0" + chart.PreviewImage;
        }

        /// <summary>
        /// Finds the chart's own picture in <paramref name="songDirectory"/>: exact first,
        /// then a unique case-insensitive match (<see cref="SongFileLookup"/>). Returns
        /// null when the chart names none or the named file is missing or ambiguous, so
        /// callers fall through to the conventional preview/jacket/banner names or the
        /// default picture.
        /// </summary>
        internal static string? ResolvePreviewImagePath(
            string? songDirectory,
            string? previewImage,
            Func<string, bool>? fileExists = null,
            Func<string, IEnumerable<string>>? listEntries = null,
            Func<string, bool>? directoryExists = null)
        {
            if (string.IsNullOrEmpty(previewImage))
                return null;

            var exists = fileExists ?? File.Exists;
            var list = listEntries ?? Directory.EnumerateFileSystemEntries;
            try
            {
                var normalized = previewImage
                    .Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(normalized) || IsDriveLetterRooted(normalized))
                {
                    return SongFileLookup.ResolveAbsolute(normalized, exists, list, directoryExists);
                }

                if (string.IsNullOrEmpty(songDirectory))
                    return null;

                if (HasParentDirectorySegment(normalized))
                {
                    // #PREIMAGE may point above the chart directory (e.g. ../cover.png),
                    // as the old Path.Combine resolution allowed; collapse the parent
                    // segments lexically and resolve the combined path from the root.
                    return SongFileLookup.ResolveAbsolute(
                        Path.Combine(songDirectory, normalized), exists, list, directoryExists);
                }

                return SongFileLookup.Resolve(songDirectory, previewImage, exists, list);
            }
            catch (Exception)
            {
                // A #PREIMAGE value with platform-invalid characters must not fail the load.
                return null;
            }
        }

        private static bool HasParentDirectorySegment(string normalized) =>
            normalized
                .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => string.Equals(segment, "..", StringComparison.Ordinal));

        private static bool IsDriveLetterRooted(string normalized) =>
            normalized.Length >= 2
            && normalized[1] == ':'
            && char.IsAsciiLetter(normalized[0]);

        /// <summary>NX CSongManager title of the BACK node.</summary>
        internal const string BackBoxDisplayText = "<< BACK";

        /// <summary>NX CSongManager title of the RANDOM SELECT node.</summary>
        internal const string RandomDisplayText = "< RANDOM SELECT >";

        private const string DtxFilesFolderPrefix = "DTXFiles.";

        internal static string GetDisplayText(SongListNode songNode)
        {
            return songNode.Type switch
            {
                NodeType.BackBox => BackBoxDisplayText,
                // A built folder is not on disk: its name is a level range or an artist.
                NodeType.Box when songNode.Group != null => songNode.DisplayTitle,
                NodeType.Box => GetBoxDisplayTitle(songNode.DisplayTitle),
                NodeType.Random => RandomDisplayText,
                NodeType.Score => songNode.DisplayTitle ?? "Unknown Song",
                _ => songNode.DisplayTitle ?? "Unknown"
            };
        }

        /// <summary>
        /// NX shows a "DTXFiles.xxx" folder as "xxx" (CSongManager drops the 9-character
        /// prefix); every other BOX title is shown as is.
        /// </summary>
        internal static string GetBoxDisplayTitle(string? title)
        {
            if (string.IsNullOrEmpty(title))
                return "Unknown";

            return title.Length > DtxFilesFolderPrefix.Length
                && title.StartsWith(DtxFilesFolderPrefix, StringComparison.OrdinalIgnoreCase)
                ? title.Substring(DtxFilesFolderPrefix.Length)
                : title;
        }

        /// <summary>
        /// Bar title colour. NX draws every title white except a BOX, which takes its
        /// box.def colour; a skin can tint BOX/BACK/RANDOM titles with
        /// "SongSelect.BoxTitleColor" / "SongSelect.BackTitleColor" / "SongSelect.RandomTitleColor".
        /// </summary>
        internal static Color GetNodeTypeColor(SongListNode songNode, ISkinTheme? theme = null)
        {
            theme ??= SkinTheme.Empty;
            return songNode.Type switch
            {
                NodeType.Box => theme.GetColor("SongSelect.BoxTitleColor", songNode.TextColor),
                NodeType.BackBox => theme.GetColor("SongSelect.BackTitleColor", Color.White),
                NodeType.Random => theme.GetColor("SongSelect.RandomTitleColor", Color.White),
                _ => Color.White
            };
        }

        internal static BarType GetBarType(SongListNode songNode)
        {
            return songNode.Type switch
            {
                NodeType.Score => BarType.Score,
                NodeType.Box => BarType.Box,
                NodeType.BackBox => BarType.Other,
                NodeType.Random => BarType.Other,
                _ => BarType.Other
            };
        }

        internal static ClearStatus ResolveClearStatus(
            SongListNode songNode,
            int difficulty,
            int playSpeedPercent)
        {
            if (songNode == null)
                return ClearStatus.NotPlayed;

            // The lamp describes the chart GetCurrentDifficultyChart plays;
            // its score slot can differ from the raw cursor (HPA-732).
            var scoreIndex = songNode.ResolveEffectiveDifficultyIndex(difficulty);
            var score = playSpeedPercent == PlaySpeedRange.Default
                ? songNode.GetScore(scoreIndex)
                : songNode.GetScore(scoreIndex, playSpeedPercent);
            if (score == null || score.PlayCount <= 0)
                return ClearStatus.NotPlayed;

            if (score.FullCombo)
                return ClearStatus.FullCombo;

            // The lamp keeps "A or better" per HPA-1121; the Cleared filter uses ClearCount.
            return score.BestRankGrade <= SongRank.A
                ? ClearStatus.Clear
                : ClearStatus.Failed;
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (_disposed)
                return;

            _graphicsGenerator?.Dispose();
            _graphicsGenerator = null;
            _spriteBatch?.Dispose();
            _spriteBatch = null;
            _whitePixelResource?.RemoveReference();
            _whitePixelResource = null;
            _disposed = true;
        }

        #endregion
    }

    /// <summary>
    /// Clear status for songs
    /// </summary>
    public enum ClearStatus
    {
        NotPlayed,
        Failed,
        Clear,
        FullCombo
    }

    /// <summary>
    /// Bar type for different content types
    /// Equivalent to DTXManiaNX EBarType
    /// </summary>
    public enum BarType
    {
        Score,      // Regular songs
        Box,        // Folders/directories
        Other       // Random, back navigation, etc.
    }

    /// <summary>
    /// One cached song bar (HPA-1224). Equivalent to DTXManiaNX STBarInformation.
    /// <see cref="SongListDisplay"/> keeps one per node in its window of visible
    /// bars plus a margin.
    /// </summary>
    public class SongBarInfo
    {
        public SongListNode SongNode { get; set; } = null!;
        public BarType BarType { get; set; }
        public string TitleString { get; set; } = null!;
        public Color TextColor { get; set; }

        /// <summary>Pooled title render target, owned by SongListDisplay's pool.</summary>
        public ITexture? TitleTexture { get; set; }

        /// <summary>
        /// The display face chosen once for this bar's title (themed role face
        /// when it covers <see cref="TitleString"/>, else null = the shared
        /// CJK-capable font). Borrowed — SongListDisplay does not own a
        /// reference; it is released by the stage that acquired it.
        /// </summary>
        internal IFont? TitleFace { get; set; }

        /// <summary>Jacket thumbnail; this bar owns one reference.</summary>
        public ITexture? PreviewImage { get; set; }

        /// <summary>
        /// The jackets of a built folder's first songs, null where a song has none or it is
        /// not loaded yet; this bar owns one reference each. Empty for every other bar.
        /// </summary>
        internal ITexture?[] FolderJackets { get; set; } = Array.Empty<ITexture?>();

        /// <summary>Clear lamp; owned by the renderer's generator.</summary>
        public ITexture? ClearLamp { get; set; }

        public int DifficultyLevel { get; set; } = -1;
        public int PlaySpeedPercent { get; set; } = PlaySpeedRange.Default;

        /// <summary>A jacket load was started (or there is nothing to load).</summary>
        internal bool PreviewImageRequested { get; set; }

        /// <summary>
        /// The rest of the list an online row's picture request belongs to (DTXCX-85);
        /// -1 when none is in flight.
        /// </summary>
        internal int OnlinePreviewRest { get; set; } = -1;

        /// <summary>
        /// A picture request for this online row failed during the current screen visit;
        /// it asks again only after leaving the screen and coming back.
        /// </summary>
        internal bool OnlinePreviewFailed { get; set; }

        /// <summary>
        /// The title was rendered once, successfully or not. A failed render
        /// (a glyph the font lacks) is not retried every frame; the bar draws
        /// its direct-text fallback until it leaves the cache.
        /// </summary>
        internal bool TitleRenderAttempted { get; set; }

        /// <summary>Render-pixel width the current pooled title was fitted to (see ResolveMaxTitleRenderWidth).</summary>
        internal float TitleRenderWidth { get; set; } = -1f;

        private volatile bool _released;

        /// <summary>
        /// Set when the bar leaves the cache. Volatile, so a jacket decode
        /// still queued on a worker sees it and skips the work.
        /// </summary>
        internal bool Released
        {
            get => _released;
            set => _released = value;
        }
    }
}
