using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using DTXMania.Game.Lib.Utilities;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Core resource manager implementation for DTXManiaCX
    /// Based on DTXMania's CSkin and resource management patterns
    /// </summary>
    public class ResourceManager : IResourceManager
    {
        #region Private Fields

        private readonly GraphicsDevice _graphicsDevice;
        private readonly ILogger<ResourceManager> _logger;

        // Set while a TryLoad* probe runs on this thread, so a missing file inside it is
        // classified as an optional miss (Debug). Thread-static: the load and the failure
        // callback run synchronously on the calling thread.
        [ThreadStatic]
        private static int _optionalProbeDepth;

        // Set while the loading screen probes its optional assets/fonts on this thread, so
        // ResourceManager and ManagedFont stay quiet and the screen logs its one line.
        [ThreadStatic]
        private static int _suppressLoadFailureLogDepth;

        // Paths whose required-asset miss was already reported at Warning (once per path
        // until the skin changes).
        private ConcurrentDictionary<string, byte> _reportedMissingResources = new();
        private readonly ConcurrentDictionary<string, ITexture> _textureCache;
        private readonly ConcurrentDictionary<string, IFont> _fontCache;
        private readonly ConcurrentDictionary<string, ISound> _soundCache;
        private readonly object _lockObject = new object();

        private string _currentSkinPath = "System/";
        private string _fallbackSkinPath = "System/";
        private string _boxDefSkinPath = "";
        private bool _useBoxDefSkin = true;

        // Debug-only update-thread guard for skin switching. EvictSkinDependentCache
        // disposes cached textures synchronously and is only safe when run on the
        // same thread that drives OnDraw (the game loop is single-threaded today).
        // BaseGame.Initialize calls RegisterUpdateThread() once on the main thread;
        // SetSkinPath then asserts it is running on that thread. Tests do not register,
        // so the assert is a no-op for them. See EvictSkinDependentCache remarks.
        // 0 = not registered (ManagedThreadId is always positive, so 0 is a safe sentinel).
        private static int _expectedUpdateThreadId;

        /// <summary>
        /// Captures the calling thread as the update thread for the debug-only
        /// skin-switch thread assertion in <see cref="SetSkinPath"/>. Call once from
        /// the game loop thread (BaseGame.Initialize). Safe to call multiple times;
        /// the first call wins. No-op in Release builds.
        /// </summary>
        internal static void RegisterUpdateThread()
        {
            int tid = Environment.CurrentManagedThreadId;
            Interlocked.CompareExchange(ref _expectedUpdateThreadId, tid, 0);
        }

        /// <summary>True while a <see cref="SuppressLoadFailureLogging"/> scope is active.</summary>
        internal static bool LoadFailureLoggingSuppressed => _suppressLoadFailureLogDepth > 0;

        /// <summary>
        /// Suppresses ResourceManager and ManagedFont load-failure logs on the current
        /// thread until the returned scope is disposed. Used by the loading screen's
        /// probe, which reports its own single unavailable line; the depth returns to
        /// its previous value even when the probe throws.
        /// </summary>
        internal static IDisposable SuppressLoadFailureLogging()
        {
            _suppressLoadFailureLogDepth++;
            return new LoadFailureLogScope();
        }

        private sealed class LoadFailureLogScope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                _suppressLoadFailureLogDepth--;
            }
        }

        private bool _disposed = false;
        private ISkinTheme? _currentTheme;

        // Read-only bundled System skin root (macOS .app Contents/Resources/System or
        // portable System/ sibling to the executable). Used as the ultimate fallback
        // when the writable app-data System skin is missing assets. Null when no
        // bundled System directory exists (e.g. dev runs, Windows-installed builds
        // where the installer already seeds app-data).
        private string? _bundledSystemSkinRoot;

        // Cached app data root to avoid repeated OS checks and path calculations
        private readonly string _cachedAppDataRoot;

        // Mode-aware sound factory (HPA-1019): live by default, render mode swaps
        // in normalization + simulated voices. Skin sharing/caching is unchanged.
        private readonly IGameSoundFactory _soundFactory;

        // Statistics tracking
        private int _cacheHits = 0;
        private int _cacheMisses = 0;
        private readonly Stopwatch _totalLoadTime = new Stopwatch();

        #endregion

        #region Constructor

        public ResourceManager(GraphicsDevice graphicsDevice, ILogger<ResourceManager>? logger = null)
            : this(graphicsDevice, logger, LiveGameSoundFactory.Default)
        {
        }

        internal ResourceManager(
            GraphicsDevice graphicsDevice,
            ILogger<ResourceManager>? logger,
            IGameSoundFactory soundFactory)
        {
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _logger = logger ?? NullLogger<ResourceManager>.Instance;
            _soundFactory = soundFactory ?? throw new ArgumentNullException(nameof(soundFactory));
            _textureCache = new ConcurrentDictionary<string, ITexture>();
            _fontCache = new ConcurrentDictionary<string, IFont>();
            _soundCache = new ConcurrentDictionary<string, ISound>();

            // Cache app data root once to avoid repeated OS checks and path calculations
            _cachedAppDataRoot = AppPaths.GetAppDataRoot();

            // Resolve the read-only bundled System skin root (null if none exists on disk).
            _bundledSystemSkinRoot = ResolveBundledSystemSkinRoot();

            // Initialize default skin path
            InitializeDefaultSkinPath();
        }

        #endregion

        #region IResourceManager Implementation

        public ITexture LoadTexture(string path)
        {
            return LoadTexture(path, false);
        }

        public ITexture LoadTexture(string path, bool enableTransparency)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Path cannot be null or empty", nameof(path));

            // Normalize path for case-insensitive comparison (Windows compatibility)
            // Don't add directory separator to file paths
            var normalizedPath = NormalizeFilePath(path);
            var cacheKey = $"{normalizedPath}|{enableTransparency}";

            // Check cache first
            if (_textureCache.TryGetValue(cacheKey, out var cachedTexture))
            {
                try
                {
                    cachedTexture.AddReference();
                    Interlocked.Increment(ref _cacheHits);
                    return cachedTexture;
                }
                catch (ObjectDisposedException)
                {
                    _textureCache.TryRemove(cacheKey, out _);
                    // Continue to load a new texture
                }
            }

            Interlocked.Increment(ref _cacheMisses);
            _totalLoadTime.Start();

            try
            {
                var resolvedPath = FindResource(path);
                if (resolvedPath == null)
                {
                    var errorMsg = $"Texture not found: {path} (resolved: {ResolvePath(path)})";
                    OnResourceLoadFailed(new ResourceLoadFailedEventArgs(path,
                        new FileNotFoundException(errorMsg), errorMsg));
                    return CreateFallbackTexture(path);
                }

                // Create texture parameters
                var creationParams = new TextureCreationParams
                {
                    EnableTransparency = enableTransparency,
                    TransparencyColor = Color.Black
                };

                // Load and create texture
                var texture = CreateTextureCore(resolvedPath, path, creationParams);
                texture.AddReference();

                // Cache the texture
                _textureCache.TryAdd(cacheKey, texture);

                return texture;
            }
            catch (Exception ex)
            {
                var errorMsg = $"Failed to load texture: {path}";
                OnResourceLoadFailed(new ResourceLoadFailedEventArgs(path, ex, errorMsg));
                return CreateFallbackTexture(path);
            }
            finally
            {
                _totalLoadTime.Stop();
            }
        }

        public bool TryLoadTexture(string path, out ITexture texture)
        {
            // LoadTexture always returns a texture — the 1x1 fallback on
            // failure — so the only success signal is whether the load
            // raised ResourceLoadFailed for this path. The detection lives
            // here, next to the event it observes, rather than being copied
            // into every caller that needs it.
            var failed = false;
            EventHandler<ResourceLoadFailedEventArgs> handler = (_, e) =>
            {
                if (string.Equals(e.Path, path, AppPaths.SkinPathComparison))
                    failed = true;
            };
            ResourceLoadFailed += handler;
            _optionalProbeDepth++;
            try
            {
                texture = LoadTexture(path);
            }
            finally
            {
                _optionalProbeDepth--;
                ResourceLoadFailed -= handler;
            }
            return !failed;
        }

        public bool TryLoadSound(string path, [NotNullWhen(true)] out ISound? sound)
        {
            var failed = false;
            EventHandler<ResourceLoadFailedEventArgs> handler = (_, e) =>
            {
                if (string.Equals(e.Path, path, AppPaths.SkinPathComparison))
                    failed = true;
            };
            ResourceLoadFailed += handler;
            _optionalProbeDepth++;
            try
            {
                sound = LoadSound(path);
            }
            finally
            {
                _optionalProbeDepth--;
                ResourceLoadFailed -= handler;
            }
            return !failed;
        }

        public IFont? LoadFont(string path, int size)
        {
            return LoadFont(path, size, FontStyle.Regular);
        }

        public IFont? LoadFont(string path, int size, FontStyle style)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Path cannot be null or empty", nameof(path));

            // Normalize path for case-insensitive comparison (Windows compatibility)
            // Don't add directory separator to file paths
            var normalizedPath = NormalizeFilePath(path);

            // Key on the resolved baked asset, not the requested size/style:
            // requested sizes that snap to the same SpriteFont (e.g. every
            // size of the single-asset Bravura-Notation family, or a Bold
            // request with no Bold variant) share one cache entry instead of
            // building a ManagedFont and character cache per request.
            var (resolvedAsset, resolvedStyle, _) = ManagedFont.GetBestSpriteFontAssetName(normalizedPath, size, style);
            var cacheKey = $"{normalizedPath}|{resolvedAsset}|{resolvedStyle}";

            // Check cache first
            if (_fontCache.TryGetValue(cacheKey, out var cachedFont))
            {
                try
                {
                    cachedFont.AddReference();
                    Interlocked.Increment(ref _cacheHits);
                    return cachedFont;
                }
                catch (ObjectDisposedException)
                {
                    _fontCache.TryRemove(cacheKey, out _);
                    // Continue to load a new font
                }
            }

            Interlocked.Increment(ref _cacheMisses);
            _totalLoadTime.Start();

            try
            {
                // Create font using ManagedFont factory
                var font = CreateFontCore(normalizedPath, size, style);
                font.AddReference();

                // Cache the font
                _fontCache.TryAdd(cacheKey, font);

                return font;
            }
            catch (Exception ex)
            {
                var errorMsg = $"Failed to load font: {path}";
                OnResourceLoadFailed(new ResourceLoadFailedEventArgs(path, ex, errorMsg));
                // Null only when even the fallback font could not be created (logged there).
                return CreateFallbackFont(path, size, style);
            }
            finally
            {
                _totalLoadTime.Stop();
            }
        }

        public ISound? LoadSound(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Path cannot be null or empty", nameof(path));

            // Normalize path for case-insensitive comparison (Windows compatibility)
            var normalizedPath = NormalizeFilePath(path);
            var cacheKey = normalizedPath;

            // Check cache first
            if (_soundCache.TryGetValue(cacheKey, out var cachedSound))
            {
                try
                {
                    cachedSound.AddReference();
                    Interlocked.Increment(ref _cacheHits);
                    return cachedSound;
                }
                catch (ObjectDisposedException)
                {
                    _soundCache.TryRemove(cacheKey, out _);
                    // Continue to load a new sound
                }
            }

            Interlocked.Increment(ref _cacheMisses);
            _totalLoadTime.Start();

            try
            {
                // Resolve path using skin system
                var resolvedPath = ResolvePath(path);

                // Validate file exists
                if (!File.Exists(resolvedPath))
                {
                    // Try fallback skin
                    var fallbackPath = ResolvePathWithSkin(path, _fallbackSkinPath);
                    if (File.Exists(fallbackPath))
                    {
                        resolvedPath = fallbackPath;
                    }
                    else
                    {
                        // Try read-only bundled System skin (macOS .app / portable build)
                        var bundledPath = TryResolveFromBundledSkin(path);
                        if (bundledPath != null && File.Exists(bundledPath))
                        {
                            resolvedPath = bundledPath;
                        }
                        else
                        {
                            var errorMsg = $"Sound not found: {path} (resolved: {resolvedPath})";
                            OnResourceLoadFailed(new ResourceLoadFailedEventArgs(path,
                                new FileNotFoundException(errorMsg), errorMsg));
                            // Null only when even the silent fallback could not be created (logged there).
                            return CreateFallbackSound(path);
                        }
                    }
                }

                // Load and create sound
                var sound = CreateSoundCore(resolvedPath, path);
                sound.AddReference();

                // Cache the sound
                _soundCache.TryAdd(cacheKey, sound);

                return sound;
            }
            catch (Exception ex)
            {
                var errorMsg = $"Failed to load sound: {path}";
                // The mode-aware signal reaches the capture session even when this
                // caller or an upstream stage catches the failure.
                _soundFactory.ReportLoadFailure(path, ex);
                OnResourceLoadFailed(new ResourceLoadFailedEventArgs(path, ex, errorMsg));
                if (!_soundFactory.AllowsSilentLoadFallback)
                {
                    // Render mode: a decoded-required source must fail loudly, not
                    // become silent PCM.
                    throw;
                }

                // Null only when even the silent fallback could not be created (logged there).
                return CreateFallbackSound(path);
            }
            finally
            {
                _totalLoadTime.Stop();
            }
        }

        public ITexture CreateTextureFromColor(Color color)
        {
            var cacheKey = $"__Color|{color.PackedValue}";

            if (_textureCache.TryGetValue(cacheKey, out var cachedTexture))
            {
                try
                {
                    cachedTexture.AddReference();
                    Interlocked.Increment(ref _cacheHits);
                    return cachedTexture;
                }
                catch (ObjectDisposedException)
                {
                    _textureCache.TryRemove(cacheKey, out _);
                    // Continue to create new texture
                }
            }

            // Create new texture (either no cache entry or disposed texture was removed)
            var managedTexture = CreateColorTextureCore(color, cacheKey);
            managedTexture.AddReference();

            _textureCache.TryAdd(cacheKey, managedTexture);

            return managedTexture;
        }

        public void SetSkinPath(string skinPath)
        {
            if (string.IsNullOrEmpty(skinPath))
                throw new ArgumentException("Skin path cannot be null or empty", nameof(skinPath));

            // Debug-only: skin switch must run on the update thread because
            // EvictSkinDependentCache disposes cached textures synchronously and a
            // concurrent draw would observe a disposed GPU resource. No-op when
            // RegisterUpdateThread() has not been called (tests, headless harness):
            // _expectedUpdateThreadId stays at the 0 sentinel.
            Debug.Assert(
                _expectedUpdateThreadId == 0 ||
                Environment.CurrentManagedThreadId == _expectedUpdateThreadId,
                "SetSkinPath must run on the update thread; EvictSkinDependentCache disposes textures synchronously.");

            SkinChangedEventArgs eventArgs;
            lock (_lockObject)
            {
                var oldSkinPath = _currentSkinPath;
                var requestedPath = NormalizePath(skinPath);

                // Validate skin path. An invalid configured skin (deleted,
                // moved, or missing validation files) must be treated as
                // completely unavailable — not retained with per-file
                // fallback. Without this, a partially damaged skin (missing
                // validation backgrounds but retaining other graphics) would
                // load custom textures from the damaged directory while the
                // theme resolution falls through to the bundled CX Neon
                // theme, recreating the artwork/layout mismatch this design
                // was intended to prevent. Resolving to _fallbackSkinPath
                // ensures the theme and all assets have the same origin.
                if (ValidateSkinPath(requestedPath))
                {
                    _currentSkinPath = requestedPath;
                }
                else
                {
                    _currentSkinPath = _fallbackSkinPath;
                }

                // Invalidate the cached theme before notifying subscribers so
                // synchronous SkinChanged handlers querying CurrentTheme observe
                // the invalidated state and reload for the new skin.
                _currentTheme = null;

                // When the skin actually changes, evict all cached textures and sounds
                // so subsequent LoadTexture/LoadSound calls resolve against the new skin.
                // The cache is keyed by relative path (not resolved absolute path), so
                // without eviction the old skin's assets would be served until a full
                // restart. The font cache is intentionally preserved: theme font
                // *choices* (family/size in Theme.ini) are skin-specific, but the
                // SpriteFont assets themselves are global Content resources resolved
                // by family name (e.g. "Orbitron" -> Content/Orbitron-*.spritefont),
                // and the font cache key is "{path}|{size}|{style}" with no skin
                // component. Two skins using the same family share one cached entry,
                // which is correct because the underlying asset is identical.
                //
                // AppPaths.SkinPathComparison matches ConfigManager.SetSkinPath's
                // comparison so both layers agree on whether a path change is "real".
                // A casing-only difference on a case-insensitive FS would otherwise
                // evict the cache and raise SkinChanged here while ConfigManager
                // treats it as a no-op, causing a restart to load the old path.
                if (!string.Equals(oldSkinPath, _currentSkinPath, AppPaths.SkinPathComparison))
                {
                    EvictSkinDependentCache();
                }

                eventArgs = new SkinChangedEventArgs(oldSkinPath, _currentSkinPath);
            }

            // Raise the event outside _lockObject so subscribers that call back
            // into ResourceManager (e.g. querying CurrentTheme, reloading
            // textures) cannot deadlock. Eviction and theme invalidation have
            // already completed under the lock, so handlers observe a
            // consistent post-switch state.
            OnSkinChanged(eventArgs);
        }

        /// <summary>
        /// Disposes and clears all skin-dependent cached textures and sounds.
        /// Called when the skin path changes so subsequent loads resolve from the
        /// new skin. The font cache is preserved: theme font *choices* (family/size
        /// in Theme.ini) are skin-specific, but the SpriteFont assets themselves
        /// are global Content resources resolved by family name, and the font
        /// cache key has no skin component. Two skins using the same family share
        /// one cached entry, which is correct because the underlying asset is
        /// identical. Color textures (keyed "__Color|…") are also preserved
        /// because they are solid-color UI primitives that do not vary by skin.
        /// Absolute-path entries (song-local chart previews and jacket images
        /// loaded via Path.GetFullPath) are preserved too: they are not resolved
        /// through the skin, are held by stages independently of the current skin,
        /// and disposing them here would leave the owning stage with a disposed
        /// resource. Stages that hold skin-relative texture references reload
        /// them on their next OnActivate (the documented design).
        /// </summary>
        /// <remarks>
        /// Safety invariant: this method calls Dispose() directly on every cached
        /// texture/sound, bypassing reference counting. ManagedTexture.Dispose()
        /// unconditionally releases the underlying GPU texture regardless of the
        /// current reference count, and RemoveReference() deliberately does NOT
        /// auto-dispose (see ManagedTexture.RemoveReference). Decrementing refs
        /// instead of disposing would therefore leave the old skin's textures
        /// alive until CollectUnusedResources runs, defeating live reload.
        ///
        /// This is safe only because of two design invariants that callers must
        /// preserve:
        ///  1. Eviction runs inside the caller's lock, BEFORE OnSkinChanged is
        ///     raised (the event is raised outside the lock in SetSkinPath).
        ///     Subscribers that react by reloading observe an empty cache.
        ///  2. No stage draws a skin-dependent texture between SkinChanged and its
        ///     own OnActivate (where it re-resolves and reloads). Stages holding
        ///     disposed references must not touch them after the skin switch until
        ///     they have reloaded. The game loop is single-threaded today, so this
        ///     holds by construction; if draw and update ever run concurrently this
        ///     contract must be revisited.
        /// </remarks>
        private void EvictSkinDependentCache()
        {
            // A different skin may resolve (or miss) the same relative paths afresh.
            _reportedMissingResources?.Clear();
            // Preserve non-skin-dependent entries:
            //  - "__Color|…" textures are solid-color UI primitives (CreateTextureFromColor).
            //  - Absolute-path keys are song-local resources (chart preview audio, jacket
            //    images) loaded via LoadSound/LoadTexture with Path.GetFullPath specifically
            //    to bypass skin resolution (see SongSelectionStage.LoadPreviewSound). They are
            //    held by stages independently of the current skin, so disposing them here
            //    would leave the stage with a disposed ISound/ITexture and silently break
            //    preview playback. Skin assets are always cached under RELATIVE keys
            //    (TexturePath/SoundPath constants), so they are still evicted below.
            var skinDependentKeys = _textureCache.Keys
                .Where(k => !k.StartsWith("__Color|", StringComparison.Ordinal)
                            && !IsAbsolutePathCacheKey(k))
                .ToList();

            foreach (var key in skinDependentKeys)
            {
                if (_textureCache.TryRemove(key, out var texture))
                {
                    try { texture.Dispose(); }
                    catch (Exception) { }
                }
            }

            var soundKeys = _soundCache.Keys
                .Where(k => !IsAbsolutePathCacheKey(k))
                .ToList();
            foreach (var key in soundKeys)
            {
                if (_soundCache.TryRemove(key, out var sound))
                {
                    try { sound.Dispose(); }
                    catch (Exception) { }
                }
            }
        }

        /// <summary>
        /// Determines whether a cache key refers to an absolute (song-local) path
        /// rather than a skin-relative one. Texture keys are "&lt;path&gt;|&lt;bool&gt;";
        /// sound keys are the bare path. Skin assets are always cached under
        /// relative keys (TexturePath/SoundPath constants), so a rooted path
        /// indicates a song-local resource (chart preview, jacket) that a stage
        /// still holds and which must therefore survive a skin switch.
        /// </summary>
        private static bool IsAbsolutePathCacheKey(string key)
        {
            int separator = key.LastIndexOf('|');
            string pathPart = separator >= 0 ? key.Substring(0, separator) : key;
            return Path.IsPathRooted(pathPart);
        }

        public string ResolvePath(string relativePath)
        {
            // DTXMania-style path resolution: box.def skin takes priority over system skin
            if (!string.IsNullOrEmpty(_boxDefSkinPath) && _useBoxDefSkin)
            {
                return ResolvePathWithSkin(relativePath, _boxDefSkinPath);
            }
            else
            {
                return ResolvePathWithSkin(relativePath, _currentSkinPath);
            }
        }

        public bool ResourceExists(string relativePath) =>
            !string.IsNullOrEmpty(relativePath) && FindResource(relativePath) != null;

        private static readonly HashSet<string> SkinLocalTextures = new(
            TexturePath.GetLaneHitEffectPaths(), AppPaths.SkinPathComparer)
        {
            TexturePath.PadCaps, TexturePath.DrumChips, TexturePath.LongNotes, TexturePath.LaneStrips,
            TexturePath.ChipWave,
            // HPA-1165: the song list header and the four corner tab files ride on the
            // active skin's own art. Existence checks and loads must not complete a
            // half-authored set from another skin (the bundled one ships none of these).
            TexturePath.SongListHeaderPanel,
            TexturePath.SongListTabAll, TexturePath.SongListTabRecent,
            TexturePath.SongListTabBookmarks, TexturePath.SongListTabCursor
        };

        // Existence checks and loads must agree. These assets encode the active
        // skin's lane order, palette and geometry. A bundled hit would mask alternate
        // local pad paths and put CX ride art in the NX hi-hat column.
        private string? FindResource(string relativePath)
        {
            var local = ResolvePath(relativePath);
            if (File.Exists(local))
                return local;

            if (SkinLocalTextures.Contains(NormalizeFilePath(relativePath)))
                return null;

            var fallback = ResolvePathWithSkin(relativePath, _fallbackSkinPath);
            if (File.Exists(fallback))
                return fallback;

            var bundled = TryResolveFromBundledSkin(relativePath);
            return File.Exists(bundled) ? bundled : null;
        }

        /// <summary>
        /// Set box.def skin path for temporary skin override
        /// Based on DTXMania's box.def skin system
        /// </summary>
        /// <param name="boxDefSkinPath">Path to box.def skin directory</param>
        public void SetBoxDefSkinPath(string boxDefSkinPath)
        {
            // NOTE: This evicts the skin-dependent cache (when the effective skin
            // actually changes) but does NOT raise SkinChanged. box.def skins are
            // per-song-set overrides, not a global skin selection — callers that
            // need global reload notification subscribe to SkinChanged via
            // SetSkinPath instead. The theme cache is always invalidated here
            // regardless of whether eviction runs, so the next CurrentTheme read
            // reloads for the (possibly) new effective skin.
            //
            // Validation invariant: an invalid box.def path (deleted, moved, or
            // missing validation files) is rejected and the override is cleared,
            // mirroring SetSkinPath's all-or-nothing fallback. Without this, an
            // invalid box.def path would take priority in ResolvePath while
            // missing files fall through individually to _fallbackSkinPath,
            // reproducing the damaged-skin mixture (custom textures + CX Neon
            // fallback theme) that SetSkinPath's validation prevents.
            lock (_lockObject)
            {
                // Capture the effective skin before mutation so we can detect
                // whether the switch actually changes which skin ResolvePath
                // uses. The cache is keyed by relative path, so without
                // eviction a box.def switch would serve the previous skin's
                // textures until a restart.
                var oldEffective = EffectiveSkinPathNoLock();

                // Don't use NormalizePath for box.def skins - preserve relative paths
                // so they resolve relative to the current working directory (song location)
                var path = boxDefSkinPath ?? "";
                if (string.IsNullOrEmpty(path))
                {
                    _boxDefSkinPath = "";
                }
                else
                {
                    // Normalize the candidate for both storage and validation.
                    // Relative paths are preserved as relative (resolved against
                    // CWD at lookup time), but validation uses the same CWD now.
                    string candidate;
                    if (Path.IsPathRooted(path))
                    {
                        candidate = NormalizePath(path);
                    }
                    else
                    {
                        candidate = path.Replace('\\', Path.DirectorySeparatorChar)
                                        .Replace('/', Path.DirectorySeparatorChar);
                        if (!candidate.EndsWith(Path.DirectorySeparatorChar.ToString()))
                        {
                            candidate += Path.DirectorySeparatorChar;
                        }
                    }

                    // Validate the effective box-def directory. PathValidator
                    // works with both absolute and relative paths (uses
                    // Directory.Exists / File.Exists, which resolve relative
                    // paths against the current working directory). An invalid
                    // path clears the override so ResolvePath falls back to
                    // _currentSkinPath instead of serving a mixed skin.
                    if (ValidateSkinPath(candidate))
                    {
                        _boxDefSkinPath = candidate;
                    }
                    else
                    {
                        _boxDefSkinPath = "";
                    }
                }

                _currentTheme = null;

                if (!string.Equals(oldEffective, EffectiveSkinPathNoLock(), AppPaths.SkinPathComparison))
                {
                    EvictSkinDependentCache();
                }
            }
        }

        /// <summary>
        /// Enable or disable box.def skin usage
        /// </summary>
        /// <param name="useBoxDefSkin">True to use box.def skins when available</param>
        public void SetUseBoxDefSkin(bool useBoxDefSkin)
        {
            // NOTE: Same eviction-without-SkinChanged contract as SetBoxDefSkinPath
            // above — box.def toggles are per-song-set, not a global skin change.
            lock (_lockObject)
            {
                var oldEffective = EffectiveSkinPathNoLock();
                _useBoxDefSkin = useBoxDefSkin;
                _currentTheme = null;

                if (!string.Equals(oldEffective, EffectiveSkinPathNoLock(), AppPaths.SkinPathComparison))
                {
                    EvictSkinDependentCache();
                }
            }
        }

        /// <summary>
        /// Get current effective skin path (considering box.def override)
        /// </summary>
        /// <returns>Current skin path being used</returns>
        /// <remarks>
        /// This read is intentionally lock-free. The game loop (update + draw)
        /// is single-threaded today, and SetSkinPath / SetBoxDefSkinPath /
        /// SetUseBoxDefSkin are only called from the update thread. The fields
        /// read here (_boxDefSkinPath, _useBoxDefSkin, _currentSkinPath) are
        /// references/bools, so reads are atomic at the CLR level. If draw and
        /// update ever run concurrently, this method must be revisited.
        /// </remarks>
        public string GetCurrentEffectiveSkinPath()
        {
            return EffectiveSkinPathNoLock();
        }

        /// <summary>
        /// Computes the effective skin path from the current field state.
        /// Callers must hold _lockObject when the fields may be mutating
        /// (e.g. from SetBoxDefSkinPath / SetUseBoxDefSkin). The public
        /// GetCurrentEffectiveSkinPath calls this without the lock — see its
        /// remarks for the single-threaded rationale.
        /// </summary>
        private string EffectiveSkinPathNoLock()
        {
            if (!string.IsNullOrEmpty(_boxDefSkinPath) && _useBoxDefSkin)
            {
                return _boxDefSkinPath;
            }
            return _currentSkinPath;
        }

        /// <summary>
        /// Theme for the effective skin. Lazily loaded; invalidated whenever the
        /// skin path, box.def path, or box.def usage changes.
        /// </summary>
        /// <remarks>
        /// Same single-threaded invariant as
        /// <see cref="GetCurrentEffectiveSkinPath"/>: the game loop (update +
        /// draw) is single-threaded today, and the theme invalidation sites
        /// (<see cref="SetSkinPath"/>, <see cref="SetBoxDefSkinPath"/>,
        /// <see cref="SetUseBoxDefSkin"/>) are only called from the update
        /// thread. The lazy-load loop below calls
        /// <see cref="GetCurrentEffectiveSkinPath"/> (lock-free) to snapshot
        /// the effective skin; if the skin changes mid-load the loop discards
        /// the stale result and retries. This retry loop is safe only because
        /// no other thread mutates the skin state concurrently. If draw and
        /// update ever run concurrently, this property must be revisited.
        /// </remarks>
        public ISkinTheme CurrentTheme
        {
            get
            {
                // Fast path: return the cached theme under the lock.
                lock (_lockObject)
                {
                    if (_currentTheme != null)
                        return _currentTheme;
                }

                // Slow path: resolve the theme file path and parse it outside
                // the lock so concurrent resource operations (ResolvePath, texture
                // lookups, etc.) are not blocked on File.ReadAllLines disk I/O.
                // Capture one effective-skin snapshot used for both path resolution
                // and the post-load publish check. If the skin changes before we
                // publish, discard the stale load and retry rather than returning it.
                while (true)
                {
                    var loadedForSkinPath = GetCurrentEffectiveSkinPath();
                    var themePath = ResolveThemeFilePath(loadedForSkinPath);
                    var loaded = SkinTheme.Load(themePath);

                    lock (_lockObject)
                    {
                        // Another caller may have loaded — or the skin may have been
                        // invalidated — between the fast-path check and now. Prefer
                        // any already-cached instance. If the effective skin path
                        // changed since we resolved the theme file, discard our load
                        // and retry for the new skin.
                        if (_currentTheme != null)
                            return _currentTheme;
                        if (!string.Equals(GetCurrentEffectiveSkinPath(), loadedForSkinPath,
                                            AppPaths.SkinPathComparison))
                            continue;
                        _currentTheme = loaded;
                        return _currentTheme;
                    }
                }
            }
        }

        /// <summary>
        /// Finds Theme.ini for the effective skin. Unlike texture resolution
        /// (which falls through effective → fallback → bundled for every skin),
        /// theme resolution is gated on whether the effective skin IS the default
        /// skin (or an invalid path that ResourceManager is silently falling
        /// back from). A valid custom or box.def skin without its own Theme.ini
        /// gets <see cref="SkinTheme.Empty"/> — this preserves byte-identical NX
        /// behavior for legacy/box.def skins and prevents CX Neon layout
        /// overrides from leaking into skins that use different artwork.
        ///
        /// When the effective skin is the default (i.e. equals
        /// <see cref="_fallbackSkinPath"/>) OR is invalid/deleted (so that
        /// texture resolution is already silently serving bundled CX Neon
        /// assets), all three tiers are consulted: effective, fallback, then
        /// the read-only bundled root. Without the invalid-path branch, a
        /// deleted configured skin would load CX Neon textures via fallback
        /// while returning SkinTheme.Empty — applying NX defaults instead of
        /// the CX Neon font/position/scaling overrides the bundled assets
        /// were designed for.
        /// </summary>
        /// <param name="effectiveSkinPath">
        /// Snapshot of the effective skin path from the caller so resolution and
        /// the subsequent publish check share one consistent value.
        /// </param>
        private string ResolveThemeFilePath(string effectiveSkinPath)
        {
            var effectivePath = Path.Combine(effectiveSkinPath, SkinTheme.ThemeFileName);
            if (File.Exists(effectivePath))
                return effectivePath;

            // Distinguish valid custom skins from invalid/deleted paths.
            // A valid custom skin (effective validates on disk AND is not the
            // default root) with no Theme.ini returns Empty — preserving NX
            // behavior for legacy skins and preventing CX Neon overrides from
            // leaking into custom artwork.
            // An invalid path (deleted, moved, incomplete) means texture
            // resolution is already falling through to the bundled CX Neon
            // assets, so the theme must follow suit and consult the
            // fallback/bundled tiers — otherwise CX Neon textures render with
            // NX theme defaults (wrong fonts, positions, scaling).
            var effectiveIsValid = ValidateSkinPath(effectiveSkinPath);
            var isDefaultSkin = !string.IsNullOrEmpty(effectiveSkinPath)
                && string.Equals(effectiveSkinPath, _fallbackSkinPath, AppPaths.SkinPathComparison);

            if (effectiveIsValid && !isDefaultSkin)
                return string.Empty;

            // Invalid or default → consult fallback then bundled tiers.
            var fallbackPath = Path.Combine(_fallbackSkinPath, SkinTheme.ThemeFileName);
            if (File.Exists(fallbackPath))
                return fallbackPath;

            var bundledPath = TryResolveFromBundledSkin(SkinTheme.ThemeFileName);
            if (bundledPath != null && File.Exists(bundledPath))
                return bundledPath;

            // No theme file on any tier. Return an empty string so
            // SkinTheme.Load short-circuits on IsNullOrWhiteSpace and returns
            // Empty without a redundant File.Exists stat on a known-missing path.
            return string.Empty;
        }

        public void UnloadAll()
        {
            lock (_lockObject)
            {
                // Dispose all cached textures
                foreach (var texture in _textureCache.Values)
                {
                    texture.Dispose();
                }
                _textureCache.Clear();

                // Dispose all cached fonts
                foreach (var font in _fontCache.Values)
                {
                    font.Dispose();
                }
                _fontCache.Clear();

                // Dispose all cached sounds
                foreach (var sound in _soundCache.Values)
                {
                    sound.Dispose();
                }
                _soundCache.Clear();

            }
        }

        public void UnloadByPattern(string pathPattern)
        {
            if (string.IsNullOrEmpty(pathPattern))
                return;

            lock (_lockObject)
            {
                // Unload matching textures
                var texturesToRemove = _textureCache.Keys
                    .Where(key => key.Contains(pathPattern))
                    .ToList();

                foreach (var key in texturesToRemove)
                {
                    if (_textureCache.TryRemove(key, out var texture))
                    {
                        texture.Dispose();
                    }
                }

                // Unload matching fonts
                var fontsToRemove = _fontCache.Keys
                    .Where(key => key.Contains(pathPattern))
                    .ToList();

                foreach (var key in fontsToRemove)
                {
                    if (_fontCache.TryRemove(key, out var font))
                    {
                        font.Dispose();
                    }
                }

                // Unload matching sounds
                var soundsToRemove = _soundCache.Keys
                    .Where(key => key.Contains(pathPattern))
                    .ToList();

                foreach (var key in soundsToRemove)
                {
                    if (_soundCache.TryRemove(key, out var sound))
                    {
                        sound.Dispose();
                    }
                }

            }
        }

        public ResourceUsageInfo GetUsageInfo()
        {
            return new ResourceUsageInfo
            {
                LoadedTextures = _textureCache.Count,
                LoadedFonts = _fontCache.Count,
                LoadedSounds = _soundCache.Count,
                TotalMemoryUsage = CalculateMemoryUsage(),
                CacheHits = _cacheHits,
                CacheMisses = _cacheMisses,
                TotalLoadTime = _totalLoadTime.Elapsed
            };
        }

        public void CollectUnusedResources()
        {
            lock (_lockObject)
            {
                // Remove textures with zero references
                var unusedTextures = _textureCache
                    .Where(kvp => kvp.Value.ReferenceCount <= 0)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var key in unusedTextures)
                {
                    if (_textureCache.TryRemove(key, out var texture))
                    {
                        texture.Dispose();
                    }
                }

                // Remove fonts with zero references
                var unusedFonts = _fontCache
                    .Where(kvp => kvp.Value.ReferenceCount <= 0)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var key in unusedFonts)
                {
                    if (_fontCache.TryRemove(key, out var font))
                    {
                        font.Dispose();
                    }
                }

                // Remove sounds with zero references
                var unusedSounds = _soundCache
                    .Where(kvp => kvp.Value.ReferenceCount <= 0)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var key in unusedSounds)
                {
                    if (_soundCache.TryRemove(key, out var sound))
                    {
                        sound.Dispose();
                    }
                }

            }
        }

        #endregion

        #region Events

        public event EventHandler<ResourceLoadFailedEventArgs>? ResourceLoadFailed;
        public event EventHandler<SkinChangedEventArgs>? SkinChanged;

        protected virtual void OnResourceLoadFailed(ResourceLoadFailedEventArgs e)
        {
            ResourceLoadFailed?.Invoke(this, e);

            if (LoadFailureLoggingSuppressed)
                return;

            // Classification is by caller intent, not exception type: a missing file
            // behind TryLoadTexture/TryLoadSound is an explicit optional probe (Debug),
            // while a missing file behind LoadTexture/LoadSound is a required asset and
            // is reported once per path at Warning (the 1x1/silent fallback is not
            // cached, so every later miss would otherwise repeat). Genuine decode/I/O
            // failures always warn with the original exception.
            if (e.Exception is FileNotFoundException)
            {
                if (_optionalProbeDepth == 0
                    && (_reportedMissingResources ??= new()).TryAdd(e.Path ?? string.Empty, 0))
                {
                    _logger.LogWarning(e.Exception, "Required resource not found: {Path}", e.Path);
                }
                else
                {
                    _logger.LogDebug(e.Exception, "Optional resource not found: {Path}", e.Path);
                }
            }
            else
            {
                _logger.LogWarning(e.Exception, "Resource load failed: {Path}", e.Path);
            }
        }

        protected virtual void OnSkinChanged(SkinChangedEventArgs e)
        {
            SkinChanged?.Invoke(this, e);
        }

        #endregion

        #region Virtual Hooks

        protected virtual ITexture CreateTextureCore(string resolvedPath, string originalPath, TextureCreationParams creationParams)
        {
            return new ManagedTexture(_graphicsDevice, resolvedPath, originalPath, creationParams);
        }

        protected virtual IFont CreateFontCore(string normalizedPath, int size, FontStyle style)
        {
            return ManagedFont.CreateFont(_graphicsDevice, normalizedPath, size, style);
        }

        protected virtual ISound CreateSoundCore(string resolvedPath, string originalPath)
        {
            var decoded = _soundFactory.Decode(resolvedPath, originalPath);
            return _soundFactory.Create(decoded, originalPath);
        }

        protected virtual ITexture CreateColorTextureCore(Color color, string cacheKey)
        {
            var texture = new Texture2D(_graphicsDevice, 1, 1);
            texture.SetData(new[] { color });
            return new ManagedTexture(_graphicsDevice, texture, cacheKey);
        }

        private void InitializeDefaultSkinPath()
        {
            // The default skin is the bundled root ({app}\System on Windows,
            // Contents/Resources/System on macOS) — application-managed content
            // replaced on every upgrade. The writable app-data System root is
            // scanned for custom skin subdirectories only; it is no longer the
            // default skin itself. This avoids the mixed-skin problem where
            // old NX assets in app-data shadowed the bundled CX Neon skin.
            //
            // Prefer the bundled root when it validates. Fall back to app-data
            // System (e.g. dev builds with no bundled root, or users who
            // explicitly populated app-data). Create the app-data directory
            // structure either way so custom-skin discovery has a place to scan.
            var appDataSystemPath = NormalizePath(Path.Combine(_cachedAppDataRoot, "System"));

            if (_bundledSystemSkinRoot != null && ValidateSkinPath(_bundledSystemSkinRoot))
            {
                _currentSkinPath = _fallbackSkinPath = _bundledSystemSkinRoot;
            }
            else if (ValidateSkinPath(appDataSystemPath))
            {
                _currentSkinPath = _fallbackSkinPath = appDataSystemPath;
            }
            else
            {
                // No validating skin on disk. Use app-data System as the path
                // (DTXMania compatibility) and create the directory structure so
                // custom-skin discovery has a place to scan. The bundled root
                // (if non-null but non-validating) stays as _bundledSystemSkinRoot
                // for ResolvePath's third-tier fallback.
                _currentSkinPath = _fallbackSkinPath = appDataSystemPath;
                CreateDefaultSkinStructure();
            }
        }

        private void CreateDefaultSkinStructure()
        {
            try
            {
                // Use cached app data root for testability and consistency
                var systemPath = Path.Combine(_cachedAppDataRoot, "System");
                var graphicsPath = Path.Combine(systemPath, "Graphics");
                var fontsPath = Path.Combine(systemPath, "Fonts");

                // Create directories if they don't exist
                if (!Directory.Exists(systemPath))
                    Directory.CreateDirectory(systemPath);

                if (!Directory.Exists(graphicsPath))
                    Directory.CreateDirectory(graphicsPath);

                if (!Directory.Exists(fontsPath))
                    Directory.CreateDirectory(fontsPath);

            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to create default skin structure");
            }
        }

        private string ResolvePathWithSkin(string relativePath, string skinPath)
        {
            if (Path.IsPathRooted(relativePath))
                return relativePath;

            // Combine skin path with relative path, ensuring it's relative to current working directory
            var combinedPath = Path.Combine(skinPath, relativePath);

            // Convert to full path relative to current working directory
            var fullPath = Path.GetFullPath(combinedPath);

            return fullPath;
        }

        /// <summary>
        /// Resolve the read-only bundled System skin root from the candidate paths
        /// (macOS .app Contents/Resources/System, portable System/ sibling to the
        /// executable). Returns the first existing candidate with a trailing
        /// separator, or null when no bundled System directory exists.
        /// </summary>
        private string? ResolveBundledSystemSkinRoot()
        {
            return ResolveBundledSystemSkinRootFromCandidates(AppPaths.GetBundledSystemSkinRootCandidates());
        }

        /// <summary>
        /// Core logic of <see cref="ResolveBundledSystemSkinRoot"/> extracted as an
        /// internal static method so the candidate iteration, validation, and
        /// trailing-separator normalization are unit-testable without a real
        /// assembly directory or files on disk.
        /// </summary>
        /// <param name="candidates">Ordered candidate bundled System skin root paths.</param>
        /// <returns>The first existing, validating candidate with a trailing separator, or null.</returns>
        internal static string? ResolveBundledSystemSkinRootFromCandidates(IEnumerable<string> candidates)
        {
            foreach (var candidate in candidates)
            {
                try
                {
                    // Use ValidateSkinPath (not just Directory.Exists) so the bundled
                    // root picked here matches the one SkinManager advertises as Default.
                    // A candidate that exists but lacks the validation files (e.g. a
                    // partial macOS .app bundle) would otherwise become the runtime
                    // fallback while the dropdown advertises a different, validating
                    // candidate — leaving the initial skin rendering white/silent.
                    if (PathValidator.IsValidSkinPath(candidate))
                    {
                        var normalized = candidate.EndsWith(Path.DirectorySeparatorChar.ToString())
                            ? candidate
                            : candidate + Path.DirectorySeparatorChar;
                        return normalized;
                    }
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        /// <summary>
        /// Resolve a relative resource path against the read-only bundled System skin.
        /// Returns null when no bundled root is available or the path is absolute, so
        /// callers can treat null as "no bundled hit" and fall through to the
        /// fallback texture/sound. Mirrors ResolvePathWithSkin's absolute-path guard.
        /// </summary>
        internal string? TryResolveFromBundledSkin(string relativePath)
        {
            var bundledRoot = _bundledSystemSkinRoot;
            if (string.IsNullOrEmpty(bundledRoot))
                return null;
            if (Path.IsPathRooted(relativePath))
                return null;

            try
            {
                return Path.GetFullPath(Path.Combine(bundledRoot, relativePath));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            string resolvedPath;

            // Avoid redundant resolution for already-absolute paths
            // AppPaths.GetDefaultSystemSkinRoot() already returns Path.GetFullPath(...)
            if (Path.IsPathRooted(path))
            {
                resolvedPath = Path.GetFullPath(path);
            }
            else
            {
                resolvedPath = AppPaths.ResolvePath(path, _cachedAppDataRoot);
            }

            // Ensure directory path ends with directory separator
            return resolvedPath.EndsWith(Path.DirectorySeparatorChar.ToString())
                ? resolvedPath
                : resolvedPath + Path.DirectorySeparatorChar;
        }

        private string NormalizeFilePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            // Normalize separators on every platform. Lowercase only on
            // Windows (NTFS/ReFS are case-insensitive by default) so the cache
            // treats Graphics/Panel.png and Graphics/panel.png as the same
            // file. On macOS/Linux, preserve case so distinct files on a
            // case-sensitive volume get distinct cache entries — matching
            // AppPaths.SkinPathComparison's platform-aware semantics.
            var normalized = path.Replace('\\', '/');
            return OperatingSystem.IsWindows()
                ? normalized.ToLowerInvariant()
                : normalized;
        }

        private bool ValidateSkinPath(string skinPath)
        {
            // Based on DTXMania's bIsValid pattern - check for key files
            // For default skin (System/), files are directly in Graphics/
            // For custom skins (System/{SkinName}/), files are in Graphics/ subdirectory
            var validationFiles = new[]
            {
                Path.GetFullPath(Path.Combine(skinPath, "Graphics", "1_background.jpg")),
                Path.GetFullPath(Path.Combine(skinPath, "Graphics", "2_background.jpg"))
            };

            return validationFiles.Any(File.Exists);
        }

        protected virtual ITexture CreateFallbackTexture(string originalPath)
        {
            // Create a simple 1x1 white texture as fallback.
            // Throws on failure — never returns null — so LoadTexture and the
            // TryLoadTexture out contract stay genuinely non-null.
            var texture = new Texture2D(_graphicsDevice, 1, 1);
            texture.SetData(new[] { Color.White });

            var fallback = new ManagedTexture(_graphicsDevice, texture, originalPath);
            fallback.AddReference();
            return fallback;
        }

        protected virtual IFont? CreateFallbackFont(string originalPath, int size, FontStyle style)
        {
            // Create fallback font using system default
            try
            {
                var fallback = ManagedFont.CreateFont(_graphicsDevice, "Arial", size, style);
                fallback.AddReference();
                return fallback;
            }
            catch (Exception ex)
            {
                // If even Arial fails, return null - calling code should handle this
                if (!LoadFailureLoggingSuppressed)
                    _logger.LogWarning(ex, "Fallback font creation failed for '{Path}'", originalPath);
                return null;
            }
        }

        protected virtual ISound? CreateFallbackSound(string originalPath)
        {
            // Create the factory's silent fallback: a native effect in live mode,
            // normalized silence in render mode (never a SoundEffect there).
            try
            {
                var fallback = _soundFactory.CreateSilent(originalPath);
                fallback?.AddReference();
                return fallback;
            }
            catch (Exception ex)
            {
                // If even silent sound fails, return null - calling code should handle this
                _logger.LogWarning(ex, "Fallback sound creation failed for '{Path}'", originalPath);
                return null;
            }
        }

        private long CalculateMemoryUsage()
        {
            long total = 0;

            foreach (var texture in _textureCache.Values)
            {
                total += texture.MemoryUsage;
            }

            // Font memory usage is harder to calculate, use approximation
            total += _fontCache.Count * 1024; // Rough estimate

            // Sound memory usage approximation (varies by format and length)
            total += _soundCache.Count * 512; // Rough estimate

            return total;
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
            if (!_disposed && disposing)
            {
                UnloadAll();
                _disposed = true;
            }
        }

        ~ResourceManager()
        {
            Dispose(false);
        }

        #endregion
    }
}
