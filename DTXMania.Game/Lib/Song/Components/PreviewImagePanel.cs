using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;

namespace DTXMania.Game.Lib.Song.Components
{
    /// <summary>
    /// DTXManiaNX-compatible preview image panel for displaying album art and preview videos
    /// Equivalent to CActSelectPreimagePanel from DTXManiaNX
    /// </summary>
    public class PreviewImagePanel : UIElement
    {
        #region Fields

        private SongListNode? _currentSong;
        private ITexture? _currentPreviewTexture;
        private ITexture? _defaultPreviewTexture;
        private ITexture? _preimagePanelTexture;
        private IResourceManager? _resourceManager;
        private Texture2D? _whitePixel;

        // DTXManiaNX layout constants (authentic positioning)
        // Position determined by status panel presence:
        // - Without status panel: X:18, Y:88 (368×368 pixels)
        // - With status panel: X:250, Y:34 (292×292 pixels)
        private const int WITHOUT_STATUS_PANEL_X = 18;
        private const int WITHOUT_STATUS_PANEL_Y = 88;
        private const int WITHOUT_STATUS_PANEL_SIZE = 368;

        private const int WITH_STATUS_PANEL_X = 250;
        private const int WITH_STATUS_PANEL_Y = 34;
        private const int WITH_STATUS_PANEL_SIZE = 292;

        // Content offsets from DTXManiaNX
        private const int CONTENT_OFFSET_WITHOUT_STATUS = 37; // X+37, Y+24
        private const int CONTENT_OFFSET_Y_WITHOUT_STATUS = 24;
        private const int CONTENT_OFFSET_WITH_STATUS = 8; // X+8, Y+8

        private bool _hasStatusPanel = true; // Default to with status panel

        // HPA-1224: like NX's PreviewImageWait, the image is only loaded after the
        // cursor has rested on the song; the file is found and decoded off the
        // update thread. A newer selection discards an in-flight load.
        private double _restSeconds;
        private bool _loadPending;
        private bool _loadInFlight;
        private bool _loadComplete;
        private int _requestVersion;

        // Published active song roots, ordered by the library snapshot that supplied
        // the selected node. This is intentionally a copied collection.
        private IReadOnlyList<string> _activeSongRootPaths = Array.Empty<string>();

        #endregion

        #region Properties

        /// <summary>
        /// Whether the status panel is present (affects positioning and size)
        /// </summary>
        public bool HasStatusPanel
        {
            get => _hasStatusPanel;
            set
            {
                if (_hasStatusPanel != value)
                {
                    _hasStatusPanel = value;
                    UpdatePositionAndSize();
                }
            }
        }

        /// <summary>
        /// White pixel texture for backgrounds. Null until a stage injects one;
        /// drawing falls back to skipping the programmatic border/placeholder.
        /// </summary>
        public Texture2D? WhitePixel
        {
            get => _whitePixel;
            set => _whitePixel = value;
        }

        /// <summary>
        /// Loads the preview image off the update thread. Without one the panel
        /// shows the default preview.
        /// </summary>
        internal IBackgroundAssetLoader? AssetLoader { get; set; }

        /// <summary>Fetches the big picture of a not-downloaded Latest songs row (DTXCX-85).</summary>
        internal OnlineLibrary? OnlineLibrary { get; set; }

        /// <summary>Test seams for chart-picture lookups; null uses the file system.</summary>
        internal Func<string, bool>? PreviewImageFileExists { get; set; }
        internal Func<string, IEnumerable<string>>? PreviewImageDirectoryEntries { get; set; }
        internal Func<string, bool>? PreviewImageDirectoryExists { get; set; }

        /// <summary>
        /// Set by the stage each frame: while the song list is moving the rest
        /// wait does not count, so no image is loaded mid-scroll.
        /// </summary>
        public bool IsListMoving { get; set; }

        /// <summary>
        /// Ordered active song roots used only as a fallback for relative chart paths.
        /// Absolute chart paths remain authoritative.
        /// </summary>
        public IReadOnlyList<string> ActiveSongRootPaths
        {
            get => _activeSongRootPaths;
            set => _activeSongRootPaths = Array.AsReadOnly(
                (value ?? Array.Empty<string>()).ToArray());
        }

        #endregion

        #region Constructor

        public PreviewImagePanel()
        {
            UpdatePositionAndSize();
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Initialize with resource manager for loading preview images
        /// </summary>
        public void Initialize(IResourceManager resourceManager)
        {
            _resourceManager = resourceManager;
            LoadDefaultPreviewTexture();
            LoadPreimagePanelTexture();
        }

        /// <summary>
        /// Update the displayed song (DTXManiaNX t選択曲が変更された equivalent).
        /// Nothing is read here: the image loads once the cursor has rested.
        /// </summary>
        public void UpdateSelectedSong(SongListNode? song)
        {
            if (_currentSong == song)
                return;

            _currentSong = song;
            ResetPreviewLoad(loadPending: song?.Type == NodeType.Score);
        }

        /// <summary>
        /// Clears the selected-song presentation when a library publication removes the
        /// previous chart. This releases its texture immediately so a stale preimage cannot
        /// survive while Song Select resets to the replacement list.
        /// </summary>
        public void ClearSelectedSong()
        {
            _currentSong = null;
            ResetPreviewLoad(loadPending: false);
        }

        /// <summary>
        /// Advances the rest wait (called from stage) and starts the image load
        /// once the cursor has rested for the NX preview image wait.
        /// </summary>
        public override void Update(double deltaTime)
        {
            base.Update(deltaTime);

            // A load still in flight when the list starts moving is dropped and
            // waits for rest again (HPA-1222): it never lands mid-scroll, and a
            // reversal onto the same song still loads it.
            if (IsListMoving && _loadInFlight)
            {
                _requestVersion++;
                _loadInFlight = false;
                _loadPending = true;
            }

            if (!_loadPending)
                return;

            _restSeconds = IsListMoving ? 0.0 : _restSeconds + Math.Max(0.0, deltaTime);
            if (_restSeconds < SongSelectionUILayout.Timing.PreviewImageWaitSeconds)
                return;

            _loadPending = false;
            BeginPreviewImageLoad();
        }

        #endregion

        #region Protected Methods

        protected override void OnDraw(SpriteBatch spriteBatch, double deltaTime)
        {
            if (!Visible)
            {
                return;
            }

            var bounds = GetPanelBounds();

            // Draw background panel
            DrawBackground(spriteBatch, bounds);

            // Draw preview content
            DrawPreviewContent(spriteBatch, bounds);

            base.OnDraw(spriteBatch, deltaTime);
        }

        #endregion

        #region Private Methods

        private void UpdatePositionAndSize()
        {
            var (frameWidth, frameHeight, _, _, _) = GetPanelMetrics();
            if (_hasStatusPanel)
            {
                // With status panel: X:250, Y:34
                Position = new Vector2(WITH_STATUS_PANEL_X, WITH_STATUS_PANEL_Y);
                Size = new Vector2(frameWidth, frameHeight);
            }
            else
            {
                // Without status panel: X:18, Y:88
                Position = new Vector2(WITHOUT_STATUS_PANEL_X, WITHOUT_STATUS_PANEL_Y);
                Size = new Vector2(frameWidth, frameHeight);
            }
        }

        private Rectangle GetPanelBounds()
        {
            var (frameWidth, frameHeight, _, _, _) = GetPanelMetrics();
            return new Rectangle((int)Position.X, (int)Position.Y, frameWidth, frameHeight);
        }

        private Rectangle GetContentBounds(Rectangle panelBounds)
        {
            var (_, _, contentOffsetX, contentOffsetY, contentSize) = GetPanelMetrics();
            return new Rectangle(
                panelBounds.X + contentOffsetX,
                panelBounds.Y + contentOffsetY,
                contentSize,
                contentSize);
        }

        private (int FrameWidth, int FrameHeight, int ContentOffsetX, int ContentOffsetY, int ContentSize) GetPanelMetrics()
        {
            int contentOffsetX;
            int contentOffsetY;
            int fallbackFrameWidth;
            int fallbackFrameHeight;
            int fallbackContentSize;

            if (_hasStatusPanel)
            {
                contentOffsetX = CONTENT_OFFSET_WITH_STATUS;
                contentOffsetY = CONTENT_OFFSET_WITH_STATUS;
                fallbackFrameWidth = WITH_STATUS_PANEL_SIZE;
                fallbackFrameHeight = WITH_STATUS_PANEL_SIZE;
            }
            else
            {
                contentOffsetX = CONTENT_OFFSET_WITHOUT_STATUS;
                contentOffsetY = CONTENT_OFFSET_Y_WITHOUT_STATUS;
                fallbackFrameWidth = WITHOUT_STATUS_PANEL_SIZE;
                fallbackFrameHeight = WITHOUT_STATUS_PANEL_SIZE;
            }

            fallbackContentSize = Math.Min(
                Math.Max(0, fallbackFrameWidth - (contentOffsetX * 2)),
                Math.Max(0, fallbackFrameHeight - (contentOffsetY * 2)));

            if (_preimagePanelTexture != null)
            {
                int frameWidth = _preimagePanelTexture.Width;
                int frameHeight = _preimagePanelTexture.Height;
                int availableWidth = Math.Max(0, frameWidth - (contentOffsetX * 2));
                int availableHeight = Math.Max(0, frameHeight - (contentOffsetY * 2));
                int contentSize = Math.Min(availableWidth, availableHeight);
                return (frameWidth, frameHeight, contentOffsetX, contentOffsetY, contentSize);
            }

            return (fallbackFrameWidth, fallbackFrameHeight, contentOffsetX, contentOffsetY, fallbackContentSize);
        }

        /// <summary>
        /// Load default preview texture: the skin's CX "5_default_preview.png",
        /// else NX's "5_preimage default.png" (the default System skin ships only
        /// the NX file; LoadTexture would return a white fallback for the other).
        /// </summary>
        private void LoadDefaultPreviewTexture()
        {
            try
            {
                _defaultPreviewTexture = null;
                if (_resourceManager == null)
                    return;

                var path = _resourceManager.ResourceExists(TexturePath.DefaultPreview)
                    ? TexturePath.DefaultPreview
                    : TexturePath.ResultDefaultPreview;
                if (_resourceManager.ResourceExists(path))
                    _defaultPreviewTexture = _resourceManager.LoadTexture(path);
            }
            catch (Exception)
            {
                _defaultPreviewTexture = null;
            }
        }

        /// <summary>
        /// Load the ornate preimage panel frame texture (NX-authentic)
        /// </summary>
        private void LoadPreimagePanelTexture()
        {
            try
            {
                if (_resourceManager != null)
                {
                    // Check if texture actually exists before loading
                    // ResourceManager.LoadTexture returns a fallback texture instead of throwing,
                    // so we must use ResourceExists to detect missing skin textures
                    if (_resourceManager.ResourceExists(TexturePath.PreimagePanel))
                    {
                        _preimagePanelTexture = _resourceManager.LoadTexture(TexturePath.PreimagePanel);
                    }
                    else
                    {
                        _preimagePanelTexture = null;
                    }
                }
            }
            catch (Exception)
            {
                _preimagePanelTexture = null;
            }

            UpdatePositionAndSize();
        }

        private void ResetPreviewLoad(bool loadPending)
        {
            ReleaseCurrentPreviewTexture();
            _requestVersion++;
            _restSeconds = 0.0;
            _loadPending = loadPending;
            _loadInFlight = false;
            _loadComplete = false;
        }

        private void ReleaseCurrentPreviewTexture()
        {
            _currentPreviewTexture?.RemoveReference();
            _currentPreviewTexture = null;
        }

        private void AssignDefaultPreviewTexture()
        {
            if (_defaultPreviewTexture == null)
            {
                _currentPreviewTexture = null;
                return;
            }

            _defaultPreviewTexture.AddReference();
            _currentPreviewTexture = _defaultPreviewTexture;
        }

        /// <summary>
        /// True once the selected chart's image (or the default image) has finished
        /// loading, or when nothing is selected that loads one. False while the panel
        /// still shows the placeholder for the selected chart.
        /// </summary>
        public bool IsPreviewImageSettled =>
            _currentSong?.Type != NodeType.Score || _loadComplete;

        /// <summary>The selected song's jacket once it has loaded, else null (HPA-1107).</summary>
        internal ITexture? ShownPreview =>
            ShouldDisplayPreview() ? _currentPreviewTexture ?? _defaultPreviewTexture : null;

        /// <summary>The skin's default jacket, if it has one.</summary>
        internal ITexture? DefaultPreview => _defaultPreviewTexture;

        /// <summary>
        /// Check if preview should be displayed (once its load has finished)
        /// </summary>
        private bool ShouldDisplayPreview()
        {
            return _loadComplete &&
                   _currentSong?.Type == NodeType.Score &&
                   (_currentPreviewTexture != null || _defaultPreviewTexture != null);
        }

        /// <summary>
        /// Starts the off-thread load of the selected song's preview image. The
        /// song directory comes from node data on the update thread; finding the
        /// file and decoding it run on the worker. No image (or a failed load)
        /// shows the default preview. A not-downloaded Latest songs row uses the
        /// online library's picture instead of files on disk (DTXCX-85).
        /// </summary>
        private void BeginPreviewImageLoad()
        {
            if (_currentSong is not { Type: NodeType.Score } song)
                return;

            var request = _requestVersion;
            if (SongGroupBuilder.IsOnlineListRow(song))
            {
                BeginOnlinePreviewImageLoad(song, request);
                return;
            }

            var songDirectory = GetSongDirectoryFromNode(song);
            var chart = song.DatabaseChart;
            var hasChartPicture = SongBarRenderer.GetPreviewImageReference(song) != null;
            var activeRoots = _activeSongRootPaths;
            var fileExists = PreviewImageFileExists;
            var listEntries = PreviewImageDirectoryEntries;
            var directoryExists = PreviewImageDirectoryExists;

            if (AssetLoader == null || (string.IsNullOrEmpty(songDirectory) && !hasChartPicture))
            {
                CompletePreviewImageLoad(null);
                return;
            }

            // Shrunk on the worker to the panel's content size, so a large
            // image never puts its full-size pixels on the managed heap.
            _loadInFlight = true;
            AssetLoader.LoadTexture(
                _ => Task.FromResult(ResolveLocalPreviewImage(
                    chart, songDirectory, activeRoots, fileExists, listEntries, directoryExists)),
                () => request == Volatile.Read(ref _requestVersion),
                result => CompletePreviewImageLoad(result.Texture),
                GetPanelMetrics().ContentSize);
        }

        /// <summary>
        /// Resolves a local song's picture on the worker: the chart's own #PREIMAGE
        /// (using that same chart's directory), else the conventional preview,
        /// jacket and banner names in the song directory.
        /// </summary>
        private static string? ResolveLocalPreviewImage(
            SongChart? chart,
            string? songDirectory,
            IReadOnlyList<string> activeRoots,
            Func<string, bool>? fileExists,
            Func<string, IEnumerable<string>>? listEntries,
            Func<string, bool>? directoryExists)
        {
            if (chart != null
                && !string.IsNullOrEmpty(chart.FilePath)
                && !string.IsNullOrEmpty(chart.PreviewImage))
            {
                string? chartDirectory;
                try
                {
                    chartDirectory = System.IO.Path.GetDirectoryName(chart.FilePath);
                }
                catch (Exception)
                {
                    chartDirectory = null;
                }

                if (!string.IsNullOrEmpty(chartDirectory))
                {
                    var resolvedChartDirectory = ResolveSongDirectoryPath(chartDirectory, activeRoots);
                    if (SongBarRenderer.ResolvePreviewImagePath(
                            resolvedChartDirectory,
                            chart.PreviewImage,
                            fileExists,
                            listEntries,
                            directoryExists) is { } chartPicture)
                    {
                        return chartPicture;
                    }
                }
            }

            return FindPreviewImagePath(
                songDirectory, activeRoots, fileExists, listEntries, directoryExists);
        }

        private void BeginOnlinePreviewImageLoad(SongListNode song, int request)
        {
            var onlineSong = song.OnlineSong;
            var library = OnlineLibrary;
            if (AssetLoader == null || library == null || onlineSong is not { HasImage: true })
            {
                CompletePreviewImageLoad(null);
                return;
            }

            _loadInFlight = true;
            Func<bool> isStillWanted = () => request == Volatile.Read(ref _requestVersion);
            AssetLoader.LoadTexture(
                async token => await library
                    .FetchFileAsync(onlineSong, OnlineFileKind.Image, isStillWanted, token)
                    .ConfigureAwait(false),
                isStillWanted,
                result => CompletePreviewImageLoad(result.Texture),
                GetPanelMetrics().ContentSize);
        }

        private void CompletePreviewImageLoad(ITexture? texture)
        {
            _loadInFlight = false;
            ReleaseCurrentPreviewTexture();
            if (texture != null)
                _currentPreviewTexture = texture;
            else
                AssignDefaultPreviewTexture();
            _loadComplete = true;
        }

        /// <summary>
        /// Resolves the song directory and finds its preview image: the chart's own
        /// #PREIMAGE first, then the conventional preview, jacket and banner names.
        /// Runs on the worker thread: it only touches the file system and its arguments.
        /// </summary>
        internal static string? FindPreviewImagePath(
            string? songDirectory,
            string? chartPreviewImage,
            IReadOnlyList<string> activeSongRootPaths,
            Func<string, bool>? fileExists = null,
            Func<string, IEnumerable<string>>? listEntries = null,
            Func<string, bool>? directoryExists = null)
        {
            if (string.IsNullOrEmpty(songDirectory))
            {
                return SongBarRenderer.ResolvePreviewImagePath(
                    null, chartPreviewImage, fileExists, listEntries, directoryExists);
            }

            var resolvedDirectory = ResolveSongDirectoryPath(songDirectory, activeSongRootPaths);
            if (SongBarRenderer.ResolvePreviewImagePath(
                    resolvedDirectory, chartPreviewImage, fileExists, listEntries, directoryExists) is { } chartPicture)
            {
                return chartPicture;
            }

            return System.IO.Directory.Exists(resolvedDirectory)
                ? FindPreviewImageFileCore(resolvedDirectory, fileExists, listEntries)
                : null;
        }

        internal static string? FindPreviewImagePath(
            string? songDirectory,
            IReadOnlyList<string> activeSongRootPaths,
            Func<string, bool>? fileExists = null,
            Func<string, IEnumerable<string>>? listEntries = null,
            Func<string, bool>? directoryExists = null) =>
            FindPreviewImagePath(
                songDirectory, null, activeSongRootPaths, fileExists, listEntries, directoryExists);

        /// <summary>
        /// Get the song directory from a SongListNode by checking DatabaseSong charts and DirectoryPath
        /// </summary>
        private string? GetSongDirectoryFromNode(SongListNode songNode)
        {
            string? songDirectory = null;

            // Try to get song directory from the node's charts. Prefer the
            // filtered chart set the slots were built from: the unfiltered
            // DatabaseSong.Charts can carry a row whose folder was deleted.
            var directoryChart = songNode.ExistingCharts?.FirstOrDefault()
                ?? songNode.DatabaseSong?.Charts?.FirstOrDefault();
            var chartPath = directoryChart?.FilePath;
            if (!string.IsNullOrEmpty(chartPath))
            {
                songDirectory = System.IO.Path.GetDirectoryName(chartPath);
            }

            // If we couldn't get directory from chart, try the DirectoryPath property
            if (string.IsNullOrEmpty(songDirectory) && !string.IsNullOrEmpty(songNode.DirectoryPath))
            {
                songDirectory = songNode.DirectoryPath;
            }

            return songDirectory;
        }

        /// <summary>
        /// Resolve a song directory to an absolute path by checking multiple possible locations
        /// </summary>
        private static string ResolveSongDirectoryPath(string songDirectory, IReadOnlyList<string> activeSongRootPaths)
        {
            // An absolute chart path comes from the selected score and must not be
            // remapped through a potentially newer library-root snapshot.
            if (System.IO.Path.IsPathRooted(songDirectory))
                return songDirectory;

            // Relative legacy metadata is resolved against the roots that were active
            // for this published library, in configured order.
            try
            {
                var workingDir = Environment.CurrentDirectory;
                var possiblePaths = new List<string>();
                foreach (var activeRoot in activeSongRootPaths)
                {
                    if (!string.IsNullOrWhiteSpace(activeRoot))
                    {
                        possiblePaths.Add(System.IO.Path.GetFullPath(
                            System.IO.Path.Combine(activeRoot, songDirectory)));
                    }
                }

                // Preserve prior convenience fallbacks after the authoritative
                // published roots have been exhausted.
                possiblePaths.Add(System.IO.Path.GetFullPath(songDirectory));
                possiblePaths.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(workingDir, "DTXFiles", songDirectory)));
                possiblePaths.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(workingDir, "..", "DTXFiles", songDirectory)));
                possiblePaths.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(workingDir, "Songs", songDirectory)));
                possiblePaths.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(workingDir, "..", "Songs", songDirectory)));

                foreach (var testPath in possiblePaths)
                {
                    if (System.IO.Directory.Exists(testPath))
                    {
                        return testPath;
                    }
                }
            }
            catch (Exception)
            {
                // Working directory can be unavailable (e.g., deleted temp dirs in
                // tests). Preserve a deterministic root-first fallback in that case.
                foreach (var activeRoot in activeSongRootPaths)
                {
                    try
                    {
                        var fromActiveRoot = System.IO.Path.GetFullPath(
                            System.IO.Path.Combine(activeRoot, songDirectory));
                        if (System.IO.Directory.Exists(fromActiveRoot))
                            return fromActiveRoot;
                    }
                    catch (Exception)
                    {
                    }
                }

                try
                {
                    return System.IO.Path.GetFullPath(
                        System.IO.Path.Combine(AppContext.BaseDirectory, songDirectory));
                }
                catch (Exception)
                {
                }
            }

            return songDirectory;
        }

        /// <summary>
        /// Find a preview image file by searching for known preview filenames with supported extensions.
        /// Each literal candidate resolves exact-first through <see cref="SongFileLookup"/>,
        /// keeping the existing candidate priorities; a unique case-insensitive
        /// fallback (e.g. JACKET.PNG) wins over the next candidate, exactly as
        /// an exact hit would. Resource-load retry/failure behavior above is unchanged.
        /// </summary>
        private static string? FindPreviewImageFile(string songDirectory) =>
            FindPreviewImageFileCore(songDirectory, null, null);

        private static string? FindPreviewImageFileCore(
            string songDirectory,
            Func<string, bool>? fileExists,
            Func<string, IEnumerable<string>>? listEntries)
        {
            string[] previewExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };
            string[] previewNames = { "preview", "jacket", "banner" };
            var exists = fileExists ?? System.IO.File.Exists;
            var list = listEntries ?? System.IO.Directory.EnumerateFileSystemEntries;

            // Try to find preview image
            foreach (var name in previewNames)
            {
                foreach (var ext in previewExtensions)
                {
                    var resolved = SongFileLookup.Resolve(
                        songDirectory,
                        name + ext,
                        exists,
                        list);
                    if (resolved != null)
                    {
                        return resolved;
                    }
                }
            }

            return null;
        }

        private void DrawBackground(SpriteBatch spriteBatch, Rectangle bounds)
        {
            // Use NX-authentic preimage panel frame texture if available
            // Draw at natural texture size (matching NX's tDraw2D behavior), not scaled to bounds.
            // The texture is designed for the natural panel size and has a transparent right portion.
            if (_preimagePanelTexture != null)
            {
                var naturalBounds = new Rectangle(bounds.X, bounds.Y,
                    _preimagePanelTexture.Width, _preimagePanelTexture.Height);
                _preimagePanelTexture.Draw(spriteBatch, naturalBounds, null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                return;
            }

            // Fallback to programmatic border
            if (_whitePixel == null)
                return;

            var backgroundColor = Color.Black * 0.8f;
            spriteBatch.Draw(_whitePixel, bounds, backgroundColor);

            var borderColor = Color.White * 0.4f;
            var borderThickness = 2;

            ChamferedBox.Border(spriteBatch, _whitePixel, bounds, borderThickness, borderColor);
        }

        private void DrawPreviewContent(SpriteBatch spriteBatch, Rectangle bounds)
        {
            var contentBounds = GetContentBounds(bounds);

            // Only show the preview image once its load has finished
            ITexture? textureToUse = null;
            if (ShouldDisplayPreview())
            {
                textureToUse = _currentPreviewTexture ?? _defaultPreviewTexture;
            }

            if (textureToUse != null)
            {
                try
                {
                    // Stretch to fill the content area (matching NX behavior - no letterboxing).
                    // The frame texture's opaque interior would otherwise show as gray gaps
                    // around non-square images.
                    textureToUse.Draw(spriteBatch, contentBounds, null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
                }
                catch (ObjectDisposedException)
                {
                    ClearDisposedTextureReference(textureToUse);
                    DrawPlaceholder(spriteBatch, contentBounds);
                }
                catch (Exception)
                {
                    DrawPlaceholder(spriteBatch, contentBounds);
                }
            }
            else
            {
                // Draw placeholder while the image is waiting or loading
                DrawPlaceholder(spriteBatch, contentBounds);
            }
        }

        private void ClearDisposedTextureReference(ITexture textureToUse)
        {
            if (ReferenceEquals(_currentPreviewTexture, textureToUse))
            {
                _currentPreviewTexture = null;
            }

            if (ReferenceEquals(_defaultPreviewTexture, textureToUse))
            {
                _defaultPreviewTexture = null;
            }
        }

        private void DrawPlaceholder(SpriteBatch spriteBatch, Rectangle bounds)
        {
            if (_whitePixel == null)
                return;

            // Draw placeholder background
            var placeholderColor = Color.DarkGray * 0.5f;
            spriteBatch.Draw(_whitePixel, bounds, placeholderColor);

            // Draw placeholder icon (simple cross pattern)
            var centerX = bounds.X + bounds.Width / 2;
            var centerY = bounds.Y + bounds.Height / 2;
            var iconSize = Math.Min(bounds.Width, bounds.Height) / 4;

            var iconColor = Color.Gray;
            var iconThickness = 4;

            // Horizontal line
            spriteBatch.Draw(_whitePixel,
                new Rectangle(centerX - iconSize / 2, centerY - iconThickness / 2, iconSize, iconThickness),
                iconColor);

            // Vertical line
            spriteBatch.Draw(_whitePixel,
                new Rectangle(centerX - iconThickness / 2, centerY - iconSize / 2, iconThickness, iconSize),
                iconColor);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // Release reference-counted textures before nulling references.
                // The ResourceManager handles actual disposal via reference counting.
                ReleaseCurrentPreviewTexture();
                _defaultPreviewTexture?.RemoveReference();
                _preimagePanelTexture?.RemoveReference();

                _currentPreviewTexture = null;
                _defaultPreviewTexture = null;
                _preimagePanelTexture = null;
            }

            base.Dispose(disposing);
        }

        #endregion
    }
}
