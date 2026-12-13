using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Content;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using DTXMania.Game.Lib.Utilities;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Managed font implementation with reference counting
    /// Based on DTXMania's CPrivateFont patterns with Japanese support
    /// Supports both SpriteFont-based and platform-specific font loading
    /// </summary>
    public class ManagedFont : IFont
    {
        #region Private Fields

        protected SpriteFont? _spriteFont;
        protected readonly string _sourcePath;
        protected readonly int _size;
        protected readonly FontStyle _style;
        protected int _referenceCount;
        protected bool _disposed;
        protected readonly object _lockObject = new object();
        protected char _defaultCharacter = '?';

        // Character support cache for performance. Normally points at a HashSet
        // shared with every ManagedFont wrapping the same SpriteFont (see
        // BuildCharacterCache); a family with audited singleton .notdef holes
        // gets a per-instance filtered copy instead — never mutate either.
        protected HashSet<char> _supportedCharacters = new HashSet<char>();
        protected bool _characterCacheBuilt = false;

        // Text rendering cache for performance (similar to CPrivateFastFont)
        protected readonly CacheManager<string, CachedTextRender> _textRenderCache = new CacheManager<string, CachedTextRender>();
        protected const int MaxCacheSize = 128;

        // Platform-specific font resources (implemented by derived classes)

        protected class CachedTextRender : IDisposable
        {
            public ITexture? Texture { get; set; }
            public TextRenderOptions Options { get; set; } = null!;
            public DateTime LastUsed { get; set; }
            public string Text { get; set; } = null!;

            public void Dispose()
            {
                Texture?.Dispose();
                Texture = null;
            }
        }

        #endregion

        #region Font Factory

        private static readonly object _fontFactoryLock = new object();
        private static ContentManager? _contentManager;
        private static SpriteFont? _defaultFont;
        private static readonly Dictionary<string, SpriteFont> _loadedFonts = new Dictionary<string, SpriteFont>();

        // Wired once from Game1.CreateLoadContentServices via ConfigureLogger;
        // defaults to a null logger so independent tests stay silent.
        private static ILogger<ManagedFont> _logger = NullLogger<ManagedFont>.Instance;

        // Asset names whose load failure was already reported, so repeated
        // CreateFont calls for a missing asset log once (guarded by
        // _fontFactoryLock like the rest of the factory state).
        private static readonly HashSet<string> _reportedFontFailures = new HashSet<string>();

        /// <summary>
        /// Supplies the font factory's logger (static factory: no constructor
        /// injection seam). Null restores the null logger used by independent tests.
        /// </summary>
        internal static void ConfigureLogger(ILogger<ManagedFont> logger)
        {
            lock (_fontFactoryLock)
            {
                _logger = logger ?? NullLogger<ManagedFont>.Instance;
                // A new logger starts a fresh reporting scope.
                _reportedFontFailures.Clear();
            }
        }

        /// <summary>
        /// Initialize the font factory with a ContentManager
        /// This should be called during application initialization
        /// </summary>
        public static void InitializeFontFactory(ContentManager contentManager)
        {
            lock (_fontFactoryLock)
            {
                _contentManager = contentManager ?? throw new ArgumentNullException(nameof(contentManager));
                // A new ContentManager is a new failure scope; earlier reports must not
                // suppress failures against it.
                _reportedFontFailures.Clear();
            }
        }

        /// <summary>
        /// Create a font from system font name or font file path. The returned
        /// font reports the baked asset's size and style, which may differ from
        /// the request when the family snaps to a different-sized SpriteFont
        /// (e.g. every size of the single-asset Bravura-Notation family reports
        /// the pinned 60pt).
        /// </summary>
        public static ManagedFont CreateFont(GraphicsDevice graphicsDevice, string fontPath, int size, FontStyle style = FontStyle.Regular)
        {
            lock (_fontFactoryLock)
            {
                if (_contentManager == null)
                    throw new InvalidOperationException("Font factory not initialized. Call InitializeFontFactory first.");

                var (assetName, resolvedStyle, resolvedSize) = GetBestSpriteFontAssetName(fontPath, size, style);
                var resolvedFamily = ResolveBakedFontFamily(fontPath);
                if (TryLoadSpriteFontAsset(assetName, out var spriteFont))
                    return new ManagedFont(spriteFont, fontPath, resolvedSize, resolvedStyle, false, resolvedFamily)
                        { LoadedAssetName = assetName };

                // The closest asset failed to load (e.g. the 8192px NotoSerifJP-48
                // atlas on a device limited to 4096px textures). Step down through
                // the family's smaller Regular assets so the text keeps as much of
                // its size as the device allows; the font reports the size it got.
                foreach (var (fallbackSize, fallbackAsset) in GetSmallerRegularAssets(fontPath, resolvedSize))
                {
                    if (TryLoadSpriteFontAsset(fallbackAsset, out spriteFont))
                        return new ManagedFont(spriteFont, fontPath, fallbackSize, FontStyle.Regular, false, resolvedFamily)
                            { LoadedAssetName = fallbackAsset };
                }

                return new ManagedFont(LoadDefaultSpriteFont(), fontPath, DefaultFontAssetSize, FontStyle.Regular, true, resolvedFamily)
                {
                    LoadedAssetName = DefaultFontAssetName
                };
            }
        }

        /// <summary>
        /// The baked SpriteFont asset this font draws with (e.g. "BIZUDPGothic-24", or
        /// "NotoSerifJP" when the requested family failed to load); null when it was
        /// wrapped from an existing SpriteFont. <see cref="SourcePath"/> keeps the request.
        /// </summary>
        public string? LoadedAssetName { get; private init; }

        private const string DefaultFontAssetName = "NotoSerifJP";
        private const int DefaultFontAssetSize = 14;

        /// <summary>
        /// Load (or reuse the cached) SpriteFont for a resolved asset name. A failure
        /// is logged once per asset and returns false.
        /// </summary>
        private static bool TryLoadSpriteFontAsset(string assetName, [NotNullWhen(true)] out SpriteFont? spriteFont)
        {
            if (_loadedFonts.TryGetValue(assetName, out spriteFont))
                return true;

            // CreateFont throws before calling when the factory is uninitialized,
            // so _contentManager is non-null here by construction.
            try
            {
                spriteFont = _contentManager!.Load<SpriteFont>(assetName);
                _loadedFonts[assetName] = spriteFont;
                return true;
            }
            catch (Exception ex)
            {
                // Direct font creation bypasses ResourceManager failure
                // reporting, so log the silent fallback once per asset —
                // callers only see a successfully created font.
                if (_reportedFontFailures.Add(assetName))
                {
                    _logger.LogWarning(ex,
                        "SpriteFont '{AssetName}' failed to load; falling back to a smaller or the default font",
                        assetName);
                }
                spriteFont = null;
                return false;
            }
        }

        /// <summary>
        /// Canonical baked family a font request resolves to: the requested
        /// family when it names one of the shipped SpriteFont sets, otherwise
        /// "NotoSerifJP" — the silent substitution every unrecognized path
        /// takes. Bare names and path-form requests ("Orbitron.ttf",
        /// "fonts/ShareTechMono.ttf") normalize identically.
        /// </summary>
        internal static string ResolveBakedFontFamily(string fontPath) =>
            TryResolveShippedFontFamily(fontPath, out var family) ? family : "NotoSerifJP";

        /// <summary>
        /// The shipped family <paramref name="fontPath"/> names, or false when
        /// it names none. Unlike <see cref="ResolveBakedFontFamily"/> this does
        /// not report the NotoSerifJP substitution, so callers wrapping an
        /// already-loaded SpriteFont get real provenance (or none) instead of
        /// a fabricated NotoSerifJP answer.
        /// </summary>
        internal static bool TryResolveShippedFontFamily(string fontPath, [NotNullWhen(true)] out string? family)
        {
            // Fold '\' into '/' before extracting the family name:
            // Path.GetFileNameWithoutExtension only honors the host OS's
            // separator, so a Windows-style request would miss every
            // shipped family on macOS/Linux and silently substitute.
            var familyKey = string.IsNullOrEmpty(fontPath)
                ? string.Empty
                : Path.GetFileNameWithoutExtension(fontPath.Replace('\\', '/'));

            if (string.Equals(familyKey, "ShareTechMono", StringComparison.OrdinalIgnoreCase))
            {
                family = "ShareTechMono";
                return true;
            }
            if (string.Equals(familyKey, "Orbitron", StringComparison.OrdinalIgnoreCase))
            {
                family = "Orbitron";
                return true;
            }
            if (string.Equals(familyKey, "BIZUDPGothic", StringComparison.OrdinalIgnoreCase))
            {
                family = "BIZUDPGothic";
                return true;
            }
            if (string.Equals(familyKey, "Bravura-Notation", StringComparison.OrdinalIgnoreCase))
            {
                family = "Bravura-Notation";
                return true;
            }
            if (string.Equals(familyKey, "NotoSerifJP", StringComparison.OrdinalIgnoreCase))
            {
                family = "NotoSerifJP";
                return true;
            }
            family = null;
            return false;
        }

        /// <summary>
        /// The default NotoSerifJP asset, the last resort when no asset of the
        /// requested family loads. Throws when even it cannot be loaded.
        /// </summary>
        private static SpriteFont LoadDefaultSpriteFont()
        {
            if (_defaultFont != null)
                return _defaultFont;

            try
            {
                _defaultFont = _contentManager!.Load<SpriteFont>(DefaultFontAssetName);
                _loadedFonts[DefaultFontAssetName] = _defaultFont;
                return _defaultFont;
            }
            catch (Exception defaultEx)
            {
                // Requested asset and default font both failed:
                // font creation is unavailable — report once.
                if (_reportedFontFailures.Add(DefaultFontAssetName))
                {
                    _logger.LogError(defaultEx,
                        "Failed to load default SpriteFont 'NotoSerifJP'; font creation is unavailable");
                }
                throw new NotSupportedException(
                    "Cannot create font - failed to load any SpriteFont. " +
                    "Please ensure NotoSerifJP.spritefont is built in your Content project. Error: " + defaultEx.Message);
            }
        }

        /// <summary>
        /// The family's Regular assets smaller than <paramref name="failedSize"/>,
        /// largest first: the fallback order when the closest asset fails to load.
        /// </summary>
        internal static IEnumerable<(int size, string assetName)> GetSmallerRegularAssets(string fontPath, int failedSize) =>
            GetFamilyAssets(fontPath).regular
                .Where(x => x.size < failedSize)
                .OrderByDescending(x => x.size);

        /// <summary>
        /// Pick the closest available SpriteFont asset for the requested
        /// (family, size, style). "ShareTechMono" selects the Latin monospace
        /// telemetry family (14/18px, no Bold) and "Orbitron" the Latin display
        /// family (14/18/24/32/40px, no Bold); "BIZUDPGothic" the CJK gothic for
        /// song titles (14/24/48px, no Bold); "Bravura-Notation" selects the
        /// SMuFL music-glyph family (single 60pt asset, no Bold); every other
        /// path uses the CJK-capable NotoSerifJP family (14/24/48px, Bold only
        /// at 14), so pre-existing callers keep their behavior. When no Bold
        /// asset is closer than the closest Regular one, the Regular asset wins
        /// and the returned style reflects the downgrade.
        /// </summary>
        /// <returns>The asset to load plus its baked size and style. The baked
        /// size, not the requested one, is what the resulting IFont reports.
        /// </returns>
        internal static (string assetName, FontStyle resolvedStyle, int resolvedSize) GetBestSpriteFontAssetName(string fontPath, int requestedSize, FontStyle style)
        {
            var (availableRegular, boldVariants) = GetFamilyAssets(fontPath);

            var closestRegular = availableRegular
                .OrderBy(x => Math.Abs(x.size - requestedSize))
                .First();

            if (style == FontStyle.Bold && boldVariants.Length > 0)
            {
                var closestBold = boldVariants
                    .OrderBy(x => Math.Abs(x.size - requestedSize))
                    .First();

                // Use Bold only if its size is closer than the closest Regular asset.
                // Otherwise prefer the right-sized Regular over the wrong-sized Bold.
                if (Math.Abs(closestBold.size - requestedSize) <= Math.Abs(closestRegular.size - requestedSize))
                {
                    return (closestBold.assetName, FontStyle.Bold, closestBold.size);
                }
            }

            return (closestRegular.assetName, FontStyle.Regular, closestRegular.size);
        }

        /// <summary>
        /// The baked SpriteFont assets of the family <paramref name="fontPath"/> names.
        /// </summary>
        private static ((int size, string assetName)[] regular, (int size, string assetName)[] bold) GetFamilyAssets(string fontPath)
        {
            (int size, string assetName)[] availableRegular;
            (int size, string assetName)[] boldVariants;

            switch (ResolveBakedFontFamily(fontPath))
            {
                case "ShareTechMono":
                {
                    availableRegular = new[]
                    {
                        (size: 11, assetName: "ShareTechMono-11"),
                        (size: 14, assetName: "ShareTechMono-14"),
                        (size: 18, assetName: "ShareTechMono-18")
                    };
                    boldVariants = Array.Empty<(int, string)>();
                    break;
                }
                case "Orbitron":
                {
                    availableRegular = new[]
                    {
                        (size: 10, assetName: "Orbitron-10"),
                        (size: 14, assetName: "Orbitron-14"),
                        (size: 18, assetName: "Orbitron-18"),
                        (size: 24, assetName: "Orbitron-24"),
                        (size: 32, assetName: "Orbitron-32"),
                        (size: 40, assetName: "Orbitron-40")
                    };
                    boldVariants = Array.Empty<(int, string)>();
                    break;
                }
                case "BIZUDPGothic":
                {
                    // CJK-capable gothic for song titles and artists (the open stand-in for
                    // NX's MS PGothic), baked at the same sizes as NotoSerifJP so a caller
                    // switching family keeps its size snapping. No Bold asset.
                    availableRegular = new[]
                    {
                        (size: 14, assetName: "BIZUDPGothic"),
                        (size: 24, assetName: "BIZUDPGothic-24"),
                        (size: 48, assetName: "BIZUDPGothic-48")
                    };
                    boldVariants = Array.Empty<(int, string)>();
                    break;
                }
                case "Bravura-Notation":
                {
                    // Single pinned asset: the notation font is only generated at
                    // 60pt (Bravura-Notation.spritefont), so every requested size
                    // resolves to it. 60pt measures ~20px/staff-space (HPA-410 Task 0
                    // specimen), matching the layout's 20px staff-space constant.
                    availableRegular = new[]
                    {
                        (size: 60, assetName: "Bravura-Notation")
                    };
                    boldVariants = Array.Empty<(int, string)>();
                    break;
                }
                default:
                {
                    availableRegular = new[]
                    {
                        (size: 14, assetName: "NotoSerifJP"),
                        (size: 24, assetName: "NotoSerifJP-24"),
                        (size: 48, assetName: "NotoSerifJP-48")
                    };
                    boldVariants = new[]
                    {
                        (size: 14, assetName: "NotoSerifJP-Bold")
                    };
                    break;
                }
            }

            return (availableRegular, boldVariants);
        }

        /// <summary>
        /// Create a font from existing SpriteFont. When
        /// <paramref name="sourcePath"/> names a shipped family the font
        /// records that provenance (drives the audited per-family coverage
        /// exclusions); an unrecognized path leaves provenance unknown
        /// rather than claiming NotoSerifJP.
        /// </summary>
        public static ManagedFont CreateFont(SpriteFont spriteFont, string sourcePath)
        {
            // Extract size from SpriteFont if possible, otherwise use default
            int size = (int)spriteFont.LineSpacing; // Approximate size from line spacing
            TryResolveShippedFontFamily(sourcePath, out var resolvedFamily);
            return new ManagedFont(spriteFont, sourcePath, size, FontStyle.Regular,
                resolvedFamily: resolvedFamily);
        }

        // ---- Test seams for the process-global font factory state ----
        //
        // _contentManager / _defaultFont / _loadedFonts are process-global
        // statics, so a font loaded by one test leaks to every later test in
        // the run unless the state is restored. The reflection-based
        // capture/restore previously lived in ManagedFontLogicTests; exposing
        // the same operations as internal methods here keeps the seam stable
        // across renames and lets tests reset isolated state without relying
        // on private field names. InternalsVisibleTo("DTXMania.Test") grants
        // access.
        /// <summary>
        /// Snapshot the current font-factory statics so a test can restore
        /// them after mutating the cache. The returned dictionary is a copy;
        /// mutating it does not affect the live cache.
        /// </summary>
        internal static (ContentManager? ContentManager, SpriteFont? DefaultFont, Dictionary<string, SpriteFont> LoadedFonts) CaptureFontFactoryStateForTesting()
        {
            lock (_fontFactoryLock)
            {
                return (_contentManager, _defaultFont, new Dictionary<string, SpriteFont>(_loadedFonts));
            }
        }

        /// <summary>
        /// Restore the font-factory statics to a previously captured state.
        /// Replaces <paramref name="loadedFonts"/> contents atomically under
        /// <see cref="_fontFactoryLock"/>. Pass null to clear the cache.
        /// </summary>
        internal static void RestoreFontFactoryStateForTesting(ContentManager? contentManager, SpriteFont? defaultFont, Dictionary<string, SpriteFont>? loadedFonts)
        {
            lock (_fontFactoryLock)
            {
                _contentManager = contentManager;
                _defaultFont = defaultFont;
                _loadedFonts.Clear();
                _reportedFontFailures.Clear();
                if (loadedFonts != null)
                {
                    foreach (var kvp in loadedFonts)
                        _loadedFonts[kvp.Key] = kvp.Value;
                }
            }
        }

        /// <summary>
        /// Reset the font-factory statics to the pristine uninitialized state
        /// (null content manager, null default font, empty cache). Use between
        /// tests that exercise factory initialization so a prior test's loaded
        /// SpriteFonts cannot satisfy a later test's load request from cache.
        /// </summary>
        internal static void ResetFontFactoryForTesting()
        {
            lock (_fontFactoryLock)
            {
                _contentManager = null;
                _defaultFont = null;
                _loadedFonts.Clear();
                _reportedFontFailures.Clear();
            }
        }

        #endregion

        #region Constructors

        /// <summary>
        /// Create font from system font name or font file path
        /// </summary>
        protected ManagedFont(GraphicsDevice graphicsDevice, string fontPath, int size, FontStyle style = FontStyle.Regular)
        {
            if (graphicsDevice == null)
                throw new ArgumentNullException(nameof(graphicsDevice));
            if (string.IsNullOrEmpty(fontPath))
                throw new ArgumentException("Font path cannot be null or empty", nameof(fontPath));

            _sourcePath = fontPath;
            _size = size;
            _style = style;

            try
            {
                LoadFont(graphicsDevice, fontPath, size, style);
            }
            catch (Exception ex)
            {
                throw new FontLoadException(_sourcePath, $"Failed to load font from {fontPath}", ex);
            }
        }

        /// <summary>
        /// Create font from existing SpriteFont
        /// </summary>
        public ManagedFont(SpriteFont spriteFont, string sourcePath, int size, FontStyle style = FontStyle.Regular,
            bool isDefaultFontFallback = false, string? resolvedFamily = null)
        {
            _spriteFont = spriteFont ?? throw new ArgumentNullException(nameof(spriteFont));
            _sourcePath = sourcePath ?? "Unknown";
            _size = size;
            _style = style;
            IsDefaultFontFallback = isDefaultFontFallback;
            ResolvedFamily = resolvedFamily;

            BuildCharacterCache();
        }

        #endregion

        #region IFont Properties

        public SpriteFont? SpriteFont => _spriteFont;
        public string SourcePath => _sourcePath;
        public int Size => _size;
        public FontStyle Style => _style;
        public bool IsDisposed => _disposed;
        public int ReferenceCount => _referenceCount;
        public float LineSpacing => _spriteFont?.LineSpacing ?? 0f;
        public bool IsDefaultFontFallback { get; }

        /// <summary>
        /// Canonical baked family this font's coverage claims belong to, set
        /// by the <see cref="CreateFont(GraphicsDevice, string, int, FontStyle)"/>
        /// and <see cref="CreateFont(SpriteFont, string)"/> factory paths. For
        /// the GraphicsDevice overload an unrecognized request resolves through
        /// the silent NotoSerifJP substitution, so the value is the family the
        /// bake actually came from; the SpriteFont overload records the family
        /// only when its source path names a shipped one. Lets
        /// callers detect silent substitution and gates the audited per-family
        /// .notdef exclusions in <see cref="BuildCharacterCache"/>. Null when
        /// provenance is unknown (mocks, unrecognized wrap paths).
        /// </summary>
        internal string? ResolvedFamily { get; }

        public char DefaultCharacter
        {
            get => _defaultCharacter;
            set
            {
                _defaultCharacter = value;
                if (_spriteFont != null)
                {
                    _spriteFont.DefaultCharacter = value;
                }
            }
        }

        #endregion

        #region Reference Counting

        public void AddReference()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ManagedFont));

            Interlocked.Increment(ref _referenceCount);
        }

        public void RemoveReference()
        {
            var newCount = Interlocked.Decrement(ref _referenceCount);
            if (newCount <= 0)
            {
                Dispose();
            }
        }

        #endregion

        #region Character Support

        public bool SupportsCharacter(char character)
        {
            if (_disposed)
                return false;

            if (!_characterCacheBuilt)
            {
                BuildCharacterCache();
            }

            return _supportedCharacters.Contains(character);
        }

        #endregion

        #region Text Measurement

        public Vector2 MeasureString(string text)
        {
            if (_disposed || string.IsNullOrEmpty(text))
                return Vector2.Zero;

            if (_spriteFont != null)
            {
                try
                {
                    return _spriteFont.MeasureString(text);
                }
                catch (ArgumentException)
                {
                    // Handle unsupported characters by replacing them
                    var sanitizedText = SanitizeText(text);
                    return _spriteFont.MeasureString(sanitizedText);
                }
            }

            return Vector2.Zero;
        }

        public Vector2 MeasureStringWrapped(string text, float maxWidth)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return Vector2.Zero;

            var lines = WrapText(text, maxWidth);
            var totalHeight = lines.Count * LineSpacing;
            var maxLineWidth = lines.Max(line => MeasureString(line).X);

            return new Vector2(maxLineWidth, totalHeight);
        }

        public XnaRectangle[] GetCharacterBounds(string text)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return new XnaRectangle[0];

            var bounds = new List<XnaRectangle>();
            var position = Vector2.Zero;

            foreach (char c in text)
            {
                if (c == '\n')
                {
                    position.X = 0;
                    position.Y += LineSpacing;
                    bounds.Add(XnaRectangle.Empty);
                    continue;
                }

                var charSize = MeasureString(c.ToString());
                bounds.Add(new XnaRectangle((int)position.X, (int)position.Y, (int)charSize.X, (int)charSize.Y));
                position.X += charSize.X;
            }

            return bounds.ToArray();
        }

        #endregion

        #region Text Rendering

        public virtual void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, XnaColor color)
        {
            if (_disposed || string.IsNullOrEmpty(text))
                return;

            if (_spriteFont != null)
            {
                try
                {
                    spriteBatch.DrawString(_spriteFont, text, position, color);
                }
                catch (ArgumentException)
                {
                    // Handle unsupported characters - improved character detection should make this more accurate
                    var sanitizedText = SanitizeText(text);
                    spriteBatch.DrawString(_spriteFont, sanitizedText, position, color);
                }
            }
        }

        public virtual void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, XnaColor color,
                              float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return;

            try
            {
                spriteBatch.DrawString(_spriteFont, text, position, color, rotation, origin, scale, effects, layerDepth);
            }
            catch (ArgumentException)
            {
                // Handle unsupported characters - improved character detection should make this more accurate
                var sanitizedText = SanitizeText(text);
                spriteBatch.DrawString(_spriteFont, sanitizedText, position, color, rotation, origin, scale, effects, layerDepth);
            }
        }

        [ExcludeFromCodeCoverage]
        public void DrawStringWithOutline(SpriteBatch spriteBatch, string text, Vector2 position,
                                         XnaColor textColor, XnaColor outlineColor, int outlineThickness = 1)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return;

            // Draw outline by drawing text in 8 directions
            for (int x = -outlineThickness; x <= outlineThickness; x++)
            {
                for (int y = -outlineThickness; y <= outlineThickness; y++)
                {
                    if (x == 0 && y == 0) continue;

                    var outlinePos = position + new Vector2(x, y);
                    DrawString(spriteBatch, text, outlinePos, outlineColor);
                }
            }

            // Draw main text on top
            DrawString(spriteBatch, text, position, textColor);
        }

        public void DrawStringWithGradient(SpriteBatch spriteBatch, string text, Vector2 position,
                                          XnaColor topColor, XnaColor bottomColor)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return;

            // For now, use a simple implementation - could be enhanced with custom shaders
            var textSize = MeasureString(text);
            var lines = text.Split('\n');
            var currentY = position.Y;

            foreach (var line in lines)
            {
                var lineHeight = LineSpacing;
                var progress = (currentY - position.Y) / textSize.Y;
                var color = XnaColor.Lerp(topColor, bottomColor, progress);

                DrawString(spriteBatch, line, new Vector2(position.X, currentY), color);
                currentY += lineHeight;
            }
        }

        [ExcludeFromCodeCoverage]
        public void DrawStringWithShadow(SpriteBatch spriteBatch, string text, Vector2 position,
                                        XnaColor textColor, XnaColor shadowColor, Vector2 shadowOffset)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return;

            // BackToFront batches need distinct planes: the shadow is slightly farther
            // than the text so equal-depth ordering cannot paint it over the glyphs.
            DrawString(spriteBatch, text, position + shadowOffset, shadowColor,
                0f, Vector2.Zero, Vector2.One, SpriteEffects.None, 0.01f);

            // Draw main text on top
            DrawString(spriteBatch, text, position, textColor,
                0f, Vector2.Zero, Vector2.One, SpriteEffects.None, 0f);
        }

        public void DrawStringWrapped(SpriteBatch spriteBatch, string text, XnaRectangle bounds,
                                     XnaColor color, TextAlignment alignment = TextAlignment.Left)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return;

            var lines = WrapText(text, bounds.Width);
            var currentY = bounds.Y;

            foreach (var line in lines)
            {
                if (currentY + LineSpacing > bounds.Bottom)
                    break;

                var lineSize = MeasureString(line);
                var x = bounds.X;

                switch (alignment)
                {
                    case TextAlignment.Center:
                        x = bounds.X + (int)((bounds.Width - lineSize.X) / 2);
                        break;
                    case TextAlignment.Right:
                        x = bounds.Right - (int)lineSize.X;
                        break;
                }

                DrawString(spriteBatch, line, new Vector2(x, currentY), color);
                currentY += (int)LineSpacing;
            }
        }

        #endregion

        #region Advanced Features

        public ITexture? CreateTextTexture(GraphicsDevice graphicsDevice, string text, XnaColor color)
        {
            var options = new TextRenderOptions { TextColor = color };
            return CreateTextTexture(graphicsDevice, text, options);
        }
        public ITexture? CreateTextTexture(GraphicsDevice graphicsDevice, string text, TextRenderOptions options)
        {
            // This method should not be used anymore - require a shared RenderTarget
            throw new InvalidOperationException("CreateTextTexture must be called with a shared RenderTarget. Use the overload that accepts RenderTarget2D.");
        }
        public ITexture? CreateTextTexture(GraphicsDevice graphicsDevice, string text, TextRenderOptions options, RenderTarget2D sharedRenderTarget)
        {
            if (_disposed || _spriteFont == null || string.IsNullOrEmpty(text))
                return null;

            if (sharedRenderTarget == null)
                throw new ArgumentNullException(nameof(sharedRenderTarget));

            // Check cache first
            var cacheKey = GenerateCacheKey(text, options);
            if (_textRenderCache.TryGet(cacheKey, out var cachedRender))
            {
                cachedRender.LastUsed = DateTime.Now;
                return cachedRender.Texture;
            }

            // Create new texture
            var texture = CreateTextTextureInternal(graphicsDevice, text, options, sharedRenderTarget);
            if (texture != null)
            {
                // Add to cache
                CacheTextTexture(cacheKey, text, texture, options);
            }

            return texture;
        }
        private ITexture? CreateTextTextureInternal(GraphicsDevice graphicsDevice, string text, TextRenderOptions options, RenderTarget2D sharedRenderTarget)
        {
            var textSize = MeasureString(text);
            var width = (int)Math.Ceiling(textSize.X);
            var height = (int)Math.Ceiling(textSize.Y);

            if (width <= 0 || height <= 0)
                return null; var spriteBatch = new SpriteBatch(graphicsDevice);
            bool begun = false;

            try
            {
                // Use the shared RenderTarget for rendering
                graphicsDevice.Clear(XnaColor.Transparent);

                spriteBatch.Begin();
                begun = true;

                // Apply rendering options
                if (options.EnableShadow)
                {
                    DrawStringWithShadow(spriteBatch, text, Vector2.Zero, options.TextColor,
                                       options.ShadowColor, options.ShadowOffset);
                }
                else if (options.EnableOutline)
                {
                    DrawStringWithOutline(spriteBatch, text, Vector2.Zero, options.TextColor,
                                        options.OutlineColor, options.OutlineThickness);
                }
                else if (options.EnableGradient)
                {
                    DrawStringWithGradient(spriteBatch, text, Vector2.Zero,
                                         options.GradientTopColor, options.GradientBottomColor);
                }
                else
                {
                    DrawString(spriteBatch, text, Vector2.Zero, options.TextColor);
                }
            }
            finally
            {
                if (begun)
                    spriteBatch.End();
                spriteBatch.Dispose();
            }

            // Create a texture from the rendered content
            return new ManagedTexture(graphicsDevice, sharedRenderTarget, $"TextTexture_{text.GetHashCode()}");
        }

        private string GenerateCacheKey(string text, TextRenderOptions options)
        {
            // Create a unique key based on text and rendering options
            var keyBuilder = new System.Text.StringBuilder();
            keyBuilder.Append(text);
            keyBuilder.Append('|');
            keyBuilder.Append(options.TextColor.PackedValue);
            keyBuilder.Append('|');
            keyBuilder.Append(options.EnableOutline);
            keyBuilder.Append('|');
            keyBuilder.Append(options.OutlineColor.PackedValue);
            keyBuilder.Append('|');
            keyBuilder.Append(options.OutlineThickness);
            keyBuilder.Append('|');
            keyBuilder.Append(options.EnableGradient);
            keyBuilder.Append('|');
            keyBuilder.Append(options.GradientTopColor.PackedValue);
            keyBuilder.Append('|');
            keyBuilder.Append(options.GradientBottomColor.PackedValue);
            keyBuilder.Append('|');
            keyBuilder.Append(options.EnableShadow);
            keyBuilder.Append('|');
            keyBuilder.Append(options.ShadowColor.PackedValue);
            keyBuilder.Append('|');
            keyBuilder.Append(options.ShadowOffset.X);
            keyBuilder.Append(',');
            keyBuilder.Append(options.ShadowOffset.Y);

            return keyBuilder.ToString();
        }
        private void CacheTextTexture(string cacheKey, string text, ITexture texture, TextRenderOptions options)
        {
            var cachedRender = new CachedTextRender
            {
                Texture = texture,
                Options = options,
                LastUsed = DateTime.Now,
                Text = text
            };

            _textRenderCache.Add(cacheKey, cachedRender);
        }

        public Vector2 GetKerning(char first, char second)
        {
            // MonoGame SpriteFont doesn't expose kerning information directly
            // This is a simplified implementation
            return Vector2.Zero;
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Platform-specific font loading implementation
        /// This implementation doesn't support loading from paths - only from existing SpriteFonts
        /// </summary>
        protected virtual void LoadFont(GraphicsDevice graphicsDevice, string fontPath, int size, FontStyle style)
        {
            // This implementation doesn't support dynamic font loading
            // It only works with pre-existing SpriteFont instances
            throw new NotSupportedException(
                "ManagedFont only supports existing SpriteFont instances. " +
                "Use the constructor that takes a SpriteFont parameter instead.");
        }

        /// <summary>
        /// Check if a font file is supported (implemented by derived classes)
        /// </summary>
        protected virtual bool IsSupportedFontFile(string fontPath)
        {
            var extension = Path.GetExtension(fontPath).ToLowerInvariant();
            return extension == ".ttf" || extension == ".otf" || extension == ".ttc" || extension == ".spritefont";
        }

        // Windows-specific font loading methods moved to platform-specific implementations

        // One supported-character set per SpriteFont, shared by every
        // ManagedFont that wraps it — NotoSerifJP alone carries ~22k entries,
        // so per-instance copies were significant. Entries die with the
        // SpriteFont via ConditionalWeakTable.
        private static readonly ConditionalWeakTable<SpriteFont, HashSet<char>> _spriteFontCharacterSets = new();
        private static readonly HashSet<char> EmptyCharacters = new HashSet<char>();

        /// <summary>
        /// Populate the supported-character cache from <see cref="SpriteFont.Characters"/>,
        /// the authoritative baked glyph list, minus the entries that only
        /// exist because the spritefont baker mapped a declared-range
        /// codepoint missing from the source TTF onto the font's single
        /// .notdef glyph. Replaces the old curated-range MeasureString probe,
        /// which threw an ArgumentException per missing character on fonts
        /// without a default character (Bravura-Notation, ~880 throws per
        /// build) and reported characters as supported that would render as
        /// the default glyph on fonts that do have one.
        /// </summary>
        protected void BuildCharacterCache()
        {
            var characters = _spriteFont != null ? GetCharacterSet(_spriteFont) : EmptyCharacters;
            _supportedCharacters = ExcludeAuditedSingletonHoles(characters);
            _characterCacheBuilt = true;
        }

        private static HashSet<char> GetCharacterSet(SpriteFont spriteFont) =>
            _spriteFontCharacterSets.GetValue(spriteFont, BuildCharacterSet);

        private static HashSet<char> BuildCharacterSet(SpriteFont spriteFont)
        {
            // Characters is null on uninitialized SpriteFonts, which tests
            // build via GetUninitializedObject.
            if (spriteFont.Characters == null)
                return EmptyCharacters;

            var notdefCharacters = GetNotdefMappedCharacters(spriteFont);
            return notdefCharacters.Count == 0
                ? new HashSet<char>(spriteFont.Characters)
                : new HashSet<char>(spriteFont.Characters.Where(c => !notdefCharacters.Contains(c)));
        }

        // The baker gives every declared-range codepoint absent from the
        // source cmap the same .notdef glyph, so Characters overstates real
        // coverage by thousands of entries (BIZ UDPGothic: 11,934 of 22,203;
        // NotoSerifJP: 8,417). Those entries share one ink signature —
        // texture bounds, crop and bearings — while genuine duplicate glyphs
        // (compatibility ideographs, blank space variants) repeat only a
        // handful of times, so any signature shared by
        // NotdefSignatureMinGroupSize or more codepoints is the .notdef slot
        // and its characters are not really covered.
        // shortcut: assumes no legitimate glyph signature is shared by that
        // many codepoints; a font reusing one glyph for dozens of characters
        // would lose them from coverage — upgrade to a real cmap read if a
        // shipped font ever does that. Groups smaller than the threshold are
        // invisible here, so per-family singleton .notdef holes are audited
        // separately in ShippedFamilyNotdefSingletons; a future shipped font
        // with fewer than NotdefSignatureMinGroupSize unaudited holes would
        // still over-report coverage for them until re-audited.
        private const int NotdefSignatureMinGroupSize = 8;

        private static HashSet<char> GetNotdefMappedCharacters(SpriteFont spriteFont)
        {
            var glyphs = spriteFont.GetGlyphs();
            if (glyphs == null || glyphs.Count == 0)
                return EmptyCharacters;

            return glyphs
                .GroupBy(pair => (
                    pair.Value.BoundsInTexture,
                    pair.Value.Cropping,
                    pair.Value.LeftSideBearing,
                    pair.Value.Width,
                    pair.Value.RightSideBearing))
                .Where(group => group.Count() >= NotdefSignatureMinGroupSize)
                .SelectMany(group => group.Select(pair => pair.Key))
                .ToHashSet();
        }

        // Audited singleton .notdef holes per shipped family: codepoints the
        // spritefont XML declares inside the baked ranges that the source
        // TTF's cmap lacks, so the baker still emits a Characters entry
        // pointing at the shared .notdef glyph — but as a group of one,
        // invisible to the NotdefSignatureMinGroupSize filter above. fc-scan
        // audit of the shipped sources: Orbitron's cmap lacks exactly U+005E
        // '^' (ASCII 32–126 is baked); ShareTechMono, BIZ UDPGothic and
        // NotoSerifJP have no singleton holes — their misses are exactly the
        // mass .notdef groups the signature filter already removes. Keyed on
        // the canonical ResolvedFamily names.
        private static readonly IReadOnlyDictionary<string, char[]> ShippedFamilyNotdefSingletons =
            new Dictionary<string, char[]>(StringComparer.Ordinal)
            {
                ["Orbitron"] = ['^'],
            };

        /// <summary>
        /// Removes the family's audited singleton .notdef holes from its
        /// supported-character set. Applies only with shipped-family
        /// provenance (<see cref="ResolvedFamily"/>), and never to a default
        /// fallback wrap — that font is NotoSerifJP whatever family was
        /// requested, so another family's audit does not describe its bake.
        /// The shared per-SpriteFont set is never mutated: the filtered copy
        /// is per-instance and is only allocated when a listed hole is
        /// actually present.
        /// </summary>
        private HashSet<char> ExcludeAuditedSingletonHoles(HashSet<char> characters)
        {
            if (IsDefaultFontFallback
                || ResolvedFamily == null
                || !ShippedFamilyNotdefSingletons.TryGetValue(ResolvedFamily, out var holes)
                || !holes.Any(characters.Contains))
                return characters;

            var filtered = new HashSet<char>(characters);
            foreach (var hole in holes)
                filtered.Remove(hole);
            return filtered;
        }

        private string SanitizeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            var result = new System.Text.StringBuilder(text.Length);

            foreach (char c in text)
            {
                // '\r' is skipped and '\n' handled by SpriteFont itself; keep
                // them so sanitizing cannot mangle line breaks.
                if (c is '\n' or '\r' || SupportsCharacter(c))
                {
                    result.Append(c);
                }
                else
                {
                    // Try to find a suitable replacement for Japanese characters
                    char replacement = GetCharacterReplacement(c);
                    // Glyph-only fonts (e.g. Bravura-Notation) have no default
                    // character: when even the replacement is unsupported the
                    // character must be dropped, or the draw/measure retry
                    // throws the same ArgumentException it just caught.
                    if (SupportsCharacter(replacement))
                    {
                        result.Append(replacement);
                    }
                }
            }

            return result.ToString();
        }

        private char GetCharacterReplacement(char unsupportedChar)
        {
            // Try to provide meaningful replacements for Japanese characters

            // For Hiragana, try to find Katakana equivalent
            if (unsupportedChar >= 0x3040 && unsupportedChar <= 0x309F)
            {
                char katakanaEquivalent = (char)(unsupportedChar + 0x0060); // Hiragana to Katakana offset
                if (SupportsCharacter(katakanaEquivalent))
                    return katakanaEquivalent;
            }

            // For Katakana, try to find Hiragana equivalent
            if (unsupportedChar >= 0x30A0 && unsupportedChar <= 0x30FF)
            {
                char hiraganaEquivalent = (char)(unsupportedChar - 0x0060); // Katakana to Hiragana offset
                if (SupportsCharacter(hiraganaEquivalent))
                    return hiraganaEquivalent;
            }

            // For fullwidth characters, try halfwidth equivalents
            if (unsupportedChar >= 0xFF00 && unsupportedChar <= 0xFFEF)
            {
                char halfwidthEquivalent = (char)(unsupportedChar - 0xFEE0);
                if (halfwidthEquivalent >= 0x20 && halfwidthEquivalent <= 0x7E && SupportsCharacter(halfwidthEquivalent))
                    return halfwidthEquivalent;
            }

            // For other characters, try common replacements
            switch (unsupportedChar)
            {
                case '…': return SupportsCharacter('.') ? '.' : _defaultCharacter;
                case '—': return SupportsCharacter('-') ? '-' : _defaultCharacter;
                case '\u2018': case '\u2019': return SupportsCharacter('\'') ? '\'' : _defaultCharacter; // Left/Right single quotation marks
                case '\u201C': case '\u201D': return SupportsCharacter('"') ? '"' : _defaultCharacter; // Left/Right double quotation marks
                default: return _defaultCharacter;
            }
        }

        private List<string> WrapText(string text, float maxWidth)
        {
            var lines = new List<string>();
            var words = text.Split(' ');
            var currentLine = "";

            foreach (var word in words)
            {
                var testLine = string.IsNullOrEmpty(currentLine) ? word : currentLine + " " + word;
                var testSize = MeasureString(testLine);

                if (testSize.X > maxWidth && !string.IsNullOrEmpty(currentLine))
                {
                    lines.Add(currentLine);
                    currentLine = word;
                }
                else
                {
                    currentLine = testLine;
                }
            }

            if (!string.IsNullOrEmpty(currentLine))
            {
                lines.Add(currentLine);
            }

            return lines;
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
                lock (_lockObject)
                {
                    if (!_disposed)
                    {
                        // Clean up text render cache - CacheManager handles disposal automatically
                        _textRenderCache.Clear();

                        // Note: SpriteFont disposal is handled by content manager
                        // We don't dispose it directly here
                        _disposed = true;
                    }
                }
            }
        }

        ~ManagedFont()
        {
            if (!_disposed)
            {
            }
            Dispose(false);
        }

        #endregion

        // Platform-specific font creation methods moved to derived classes
    }

    #region Helper Classes

    /// <summary>
    /// Font atlas data structure for platform-specific font implementations
    /// </summary>
    public class FontAtlas
    {
        public Texture2D Texture { get; set; } = null!;
        public Dictionary<char, CharacterData> Characters { get; set; } = null!;
        public int LineSpacing { get; set; }
    }

    /// <summary>
    /// Character data for font atlas
    /// </summary>
    public class CharacterData
    {
        public char Character { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int AtlasX { get; set; }
        public int AtlasY { get; set; }
        public int AtlasWidth { get; set; }
        public int AtlasHeight { get; set; }
    }

    #endregion
}
