using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Resources
{
    [Collection("AppPaths")]
    [Trait("Category", "Unit")]
    public class ResourceManagerLogicTests : IDisposable
    {
        private sealed class TestableResourceManager : ResourceManager
        {
            public Func<string, string, TextureCreationParams, ITexture>? CreateTextureCoreHandler { get; set; }
            public Func<string, int, FontStyle, IFont>? CreateFontCoreHandler { get; set; }
            public Func<string, string, ISound>? CreateSoundCoreHandler { get; set; }
            public Func<Color, string, ITexture>? CreateColorTextureCoreHandler { get; set; }
            public Func<string, ITexture>? CreateFallbackTextureHandler { get; set; }
            public Func<string, int, FontStyle, IFont>? CreateFallbackFontHandler { get; set; }
            public Func<string, ISound>? CreateFallbackSoundHandler { get; set; }

            public TestableResourceManager()
                : base((GraphicsDevice)FormatterServices.GetUninitializedObject(typeof(GraphicsDevice)))
            {
            }

            protected override ITexture CreateTextureCore(string resolvedPath, string originalPath, TextureCreationParams creationParams)
                => CreateTextureCoreHandler?.Invoke(resolvedPath, originalPath, creationParams)
                    ?? throw new InvalidOperationException("CreateTextureCoreHandler was not configured.");

            protected override IFont CreateFontCore(string normalizedPath, int size, FontStyle style)
                => CreateFontCoreHandler?.Invoke(normalizedPath, size, style)
                    ?? throw new InvalidOperationException("CreateFontCoreHandler was not configured.");

            protected override ISound CreateSoundCore(string resolvedPath, string originalPath)
                => CreateSoundCoreHandler?.Invoke(resolvedPath, originalPath)
                    ?? throw new InvalidOperationException("CreateSoundCoreHandler was not configured.");

            protected override ITexture CreateColorTextureCore(Color color, string cacheKey)
                => CreateColorTextureCoreHandler?.Invoke(color, cacheKey)
                    ?? throw new InvalidOperationException("CreateColorTextureCoreHandler was not configured.");

            protected override ITexture CreateFallbackTexture(string originalPath)
                => CreateFallbackTextureHandler?.Invoke(originalPath)
                    ?? throw new InvalidOperationException("CreateFallbackTextureHandler was not configured.");

            protected override IFont CreateFallbackFont(string originalPath, int size, FontStyle style)
                => CreateFallbackFontHandler?.Invoke(originalPath, size, style)
                    ?? throw new InvalidOperationException("CreateFallbackFontHandler was not configured.");

            protected override ISound CreateFallbackSound(string originalPath)
                => CreateFallbackSoundHandler?.Invoke(originalPath)
                    ?? throw new InvalidOperationException("CreateFallbackSoundHandler was not configured.");
        }

        private readonly string _testDataPath;
        private readonly string _defaultSkinRoot;
        private readonly string _customSkinRoot;
        private readonly string _boxDefSkinRoot;

        public ResourceManagerLogicTests()
        {
            _testDataPath = Path.Combine(Path.GetTempPath(), "DTXManiaCX_Tests", Guid.NewGuid().ToString());
            _defaultSkinRoot = Path.Combine(_testDataPath, "System");
            _customSkinRoot = Path.Combine(_defaultSkinRoot, "Custom");
            _boxDefSkinRoot = Path.Combine(_testDataPath, "Songs", "BoxSkin");

            CreateSkinRoot(_defaultSkinRoot);
            CreateSkinRoot(_customSkinRoot);
            CreateSkinRoot(_boxDefSkinRoot);

            File.WriteAllText(Path.Combine(_defaultSkinRoot, "Graphics", "fallback_only.png"), "fallback");
            File.WriteAllText(Path.Combine(_customSkinRoot, "Graphics", "current_only.png"), "current");
            File.WriteAllText(Path.Combine(_boxDefSkinRoot, "Graphics", "box_only.png"), "box");
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void SetSkinPath_WithNullOrEmpty_ShouldThrowArgumentException(string? skinPath)
        {
            var resourceManager = CreateResourceManager();

            Assert.Throws<ArgumentException>(() => resourceManager.SetSkinPath(skinPath!));
        }

        [Fact]
        public void SetSkinPath_WithValidSkin_ShouldNormalizePathAndRaiseSkinChanged()
        {
            var resourceManager = CreateResourceManager();
            SkinChangedEventArgs? eventArgs = null;
            resourceManager.SkinChanged += (_, args) => eventArgs = args;

            resourceManager.SetSkinPath(_customSkinRoot);

            var expectedPath = NormalizeDirectory(_customSkinRoot);
            Assert.Equal(expectedPath, resourceManager.GetCurrentEffectiveSkinPath());
            Assert.NotNull(eventArgs);
            Assert.Equal(NormalizeDirectory(AppPaths.GetDefaultSystemSkinRoot()), eventArgs!.OldSkinPath);
            Assert.Equal(expectedPath, eventArgs.NewSkinPath);
        }

        [Fact]
        public void SetSkinPath_WithInvalidSkin_ShouldFallBackToFallbackSkinPath()
        {
            // An invalid configured skin (missing validation backgrounds) must
            // be treated as completely unavailable. SetSkinPath should replace
            // it with _fallbackSkinPath so all resources and the theme share
            // the same origin — not retain the invalid path and fall back
            // per file.
            var fallbackSkin = _defaultSkinRoot;
            var resourceManager = CreateTestableResourceManager(null, fallbackSkin);
            SkinChangedEventArgs? eventArgs = null;
            resourceManager.SkinChanged += (_, args) => eventArgs = args;

            // Create a damaged skin: has a custom texture but lacks validation
            // backgrounds, so ValidateSkinPath returns false.
            var damagedSkin = Path.Combine(_testDataPath, "System", "DamagedSkin");
            Directory.CreateDirectory(Path.Combine(damagedSkin, "Graphics"));
            File.WriteAllText(Path.Combine(damagedSkin, "Graphics", "custom.png"), "custom");

            resourceManager.SetSkinPath(damagedSkin);

            // Effective skin is the fallback, not the damaged directory.
            Assert.Equal(NormalizeDirectory(fallbackSkin),
                resourceManager.GetCurrentEffectiveSkinPath());
            // SkinChanged fired (from the initial default to the fallback).
            Assert.NotNull(eventArgs);
        }

        [Fact]
        public void LoadTexture_WithInvalidConfiguredSkin_ShouldLoadFromFallbackNotDamagedSkin()
        {
            // Regression: a partially damaged skin (missing validation
            // backgrounds but retaining other graphics) must NOT load its
            // custom textures. SetSkinPath replaces the invalid path with
            // _fallbackSkinPath, so LoadTexture resolves against the fallback
            // skin — not the damaged directory.
            var fallbackSkin = _defaultSkinRoot;
            // Put a texture in the fallback skin.
            File.WriteAllText(Path.Combine(fallbackSkin, "Graphics", "shared.png"), "fallback");

            var damagedSkin = Path.Combine(_testDataPath, "System", "DamagedSkin");
            Directory.CreateDirectory(Path.Combine(damagedSkin, "Graphics"));
            // Damaged skin has the same texture file but with different content.
            File.WriteAllText(Path.Combine(damagedSkin, "Graphics", "shared.png"), "damaged");

            var resourceManager = CreateTestableResourceManager(null, fallbackSkin);
            string? resolvedPath = null;
            resourceManager.CreateTextureCoreHandler = (resolved, _, _) =>
            {
                resolvedPath = resolved;
                return CreateTextureMock().Object;
            };

            resourceManager.SetSkinPath(damagedSkin);
            resourceManager.LoadTexture("Graphics/shared.png");

            // The texture must be loaded from the fallback skin, not the
            // damaged directory.
            Assert.Equal(
                Path.GetFullPath(Path.Combine(fallbackSkin, "Graphics", "shared.png")),
                resolvedPath);
        }

        [Fact]
        public void ResolvePath_WithBoxDefEnabled_ShouldUseBoxDefSkin()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);
            resourceManager.SetUseBoxDefSkin(true);

            var resolvedPath = resourceManager.ResolvePath("Graphics/box_only.png");

            Assert.Equal(
                Path.GetFullPath(Path.Combine(_boxDefSkinRoot, "Graphics", "box_only.png")),
                resolvedPath);
        }

        [Fact]
        public void ResolvePath_WithBoxDefDisabled_ShouldUseCurrentSkin()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);
            resourceManager.SetUseBoxDefSkin(false);

            var resolvedPath = resourceManager.ResolvePath("Graphics/current_only.png");

            Assert.Equal(
                Path.GetFullPath(Path.Combine(_customSkinRoot, "Graphics", "current_only.png")),
                resolvedPath);
        }

        [Fact]
        public void ResolvePath_WithAbsolutePath_ShouldReturnAbsolutePath()
        {
            var resourceManager = CreateResourceManager();
            var absolutePath = Path.GetFullPath(Path.Combine(_testDataPath, "absolute.txt"));
            File.WriteAllText(absolutePath, "absolute");

            var resolvedPath = resourceManager.ResolvePath(absolutePath);

            Assert.Equal(absolutePath, resolvedPath);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void LoadTexture_WithNullOrEmptyPath_ShouldThrowArgumentException(string? path)
        {
            var resourceManager = CreateResourceManager();

            Assert.Throws<ArgumentException>(() => resourceManager.LoadTexture(path!));
        }

        [Fact]
        public void LoadTexture_WhenCachedTextureExists_ShouldAddReferenceIncrementHitsAndReturnCachedTexture()
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var cachedTexture = CreateTextureMock();
            var cacheKey = $"{NormalizeFilePathForTest("Graphics/Test.png")}|False";
            textureCache[cacheKey] = cachedTexture.Object;

            var loadedTexture = resourceManager.LoadTexture("Graphics/Test.png");

            Assert.Same(cachedTexture.Object, loadedTexture);
            cachedTexture.Verify(x => x.AddReference(), Times.Once);
            Assert.Equal(1, GetPrivateField<int>(resourceManager, "_cacheHits"));
            Assert.Equal(0, GetPrivateField<int>(resourceManager, "_cacheMisses"));
        }

        [Fact]
        public void LoadTexture_CacheKeyCaseSensitivity_ShouldMatchPlatformBehavior()
        {
            // On Windows (case-insensitive FS), paths differing only by case
            // share one cache entry. On macOS/Linux (case-sensitive FS), they
            // get distinct entries so Graphics/Panel.png and Graphics/panel.png
            // — distinct files on a case-sensitive volume — are not conflated.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            // Create the file on disk so the cache-miss path can succeed.
            // On a case-insensitive FS (macOS default, Windows) both names
            // resolve to the same file. On a case-sensitive FS (Linux) they
            // are distinct files — create both so the load succeeds either way.
            File.WriteAllText(Path.Combine(_customSkinRoot, "Graphics", "Panel.png"), "panel");
            try { File.WriteAllText(Path.Combine(_customSkinRoot, "Graphics", "panel.png"), "panel"); }
            catch (IOException) { /* case-insensitive FS: same file, already written */ }
            var upperTexture = CreateTextureMock();
            var lowerTexture = CreateTextureMock();
            resourceManager.CreateTextureCoreHandler = (resolved, _, _) =>
            {
                return resolved.EndsWith("Panel.png") ? upperTexture.Object : lowerTexture.Object;
            };

            var loadedUpper = resourceManager.LoadTexture("Graphics/Panel.png");
            Assert.Same(upperTexture.Object, loadedUpper);

            // A path differing only by case should hit on Windows but miss on
            // case-sensitive platforms, where it is a distinct cache key.
            var loadedLower = resourceManager.LoadTexture("Graphics/panel.png");
            if (OperatingSystem.IsWindows())
            {
                Assert.Same(upperTexture.Object, loadedLower);
            }
            else
            {
                Assert.Same(lowerTexture.Object, loadedLower);
                // Distinct cache entries on case-sensitive volumes.
                Assert.Equal(2, textureCache.Count);
            }
        }

        [Fact]
        public void LoadTexture_WhenCachedTextureDisposed_ShouldReloadUsingFallbackSkin()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var disposedTexture = CreateTextureMock();
            var reloadedTexture = CreateTextureMock();
            var fallbackPath = Path.GetFullPath(Path.Combine(_defaultSkinRoot, "Graphics", "fallback_only.png"));
            string? resolvedPath = null;
            TextureCreationParams? creationParams = null;

            disposedTexture.Setup(x => x.AddReference()).Throws(new ObjectDisposedException("ITexture"));
            resourceManager.CreateTextureCoreHandler = (resolved, _, parameters) =>
            {
                resolvedPath = resolved;
                creationParams = parameters;
                return reloadedTexture.Object;
            };
            var disposedKey = $"{NormalizeFilePathForTest("Graphics/fallback_only.png")}|False";
            textureCache[disposedKey] = disposedTexture.Object;

            var loadedTexture = resourceManager.LoadTexture("Graphics/fallback_only.png");

            Assert.Same(reloadedTexture.Object, loadedTexture);
            Assert.Equal(fallbackPath, resolvedPath);
            Assert.NotNull(creationParams);
            Assert.False(creationParams!.EnableTransparency);
            disposedTexture.Verify(x => x.AddReference(), Times.Once);
            reloadedTexture.Verify(x => x.AddReference(), Times.Once);
            Assert.Equal(0, GetPrivateField<int>(resourceManager, "_cacheHits"));
            Assert.Equal(1, GetPrivateField<int>(resourceManager, "_cacheMisses"));
            Assert.Same(reloadedTexture.Object, textureCache[disposedKey]);
        }

        [Fact]
        public void LoadTexture_WhenTextureMissingInAllSkins_ShouldRaiseEventAndReturnFallbackTexture()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackTexture = CreateTextureMock();
            ResourceLoadFailedEventArgs? eventArgs = null;

            resourceManager.CreateFallbackTextureHandler = _ => fallbackTexture.Object;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loadedTexture = resourceManager.LoadTexture("Graphics/missing.png");

            Assert.Same(fallbackTexture.Object, loadedTexture);
            Assert.NotNull(eventArgs);
            Assert.Equal("Graphics/missing.png", eventArgs!.Path);
            Assert.IsType<FileNotFoundException>(eventArgs.Exception);
            Assert.Contains("Texture not found", eventArgs.ErrorMessage);
            Assert.Empty(GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache"));
        }

        [Fact]
        public void LoadTexture_WhenTextureCreationThrows_ShouldRaiseEventAndReturnFallbackTexture()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackTexture = CreateTextureMock();
            var texturePath = Path.Combine(_customSkinRoot, "Graphics", "throws.png");
            ResourceLoadFailedEventArgs? eventArgs = null;

            File.WriteAllText(texturePath, "current");
            resourceManager.CreateTextureCoreHandler = (_, _, _) => throw new InvalidOperationException("load failed");
            resourceManager.CreateFallbackTextureHandler = _ => fallbackTexture.Object;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loadedTexture = resourceManager.LoadTexture("Graphics/throws.png");

            Assert.Same(fallbackTexture.Object, loadedTexture);
            Assert.NotNull(eventArgs);
            Assert.IsType<InvalidOperationException>(eventArgs!.Exception);
            Assert.Equal("load failed", eventArgs.Exception.Message);
            Assert.Contains("Failed to load texture", eventArgs.ErrorMessage);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void LoadFont_WithNullOrEmptyPath_ShouldThrowArgumentException(string? path)
        {
            var resourceManager = CreateResourceManager();

            Assert.Throws<ArgumentException>(() => resourceManager.LoadFont(path!, 24));
        }

        [Fact]
        public void LoadFont_WhenCachedFontExists_ShouldAddReferenceIncrementHitsAndReturnCachedFont()
        {
            var resourceManager = CreateResourceManager();
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");
            var cachedFont = CreateFontMock();
            var fontKey = $"{NormalizeFilePathForTest("Fonts/Test.ttf")}|NotoSerifJP-24|Regular";
            fontCache[fontKey] = cachedFont.Object;

            var loadedFont = resourceManager.LoadFont("Fonts/Test.ttf", 24);

            Assert.Same(cachedFont.Object, loadedFont);
            cachedFont.Verify(x => x.AddReference(), Times.Once);
            Assert.Equal(1, GetPrivateField<int>(resourceManager, "_cacheHits"));
            Assert.Equal(0, GetPrivateField<int>(resourceManager, "_cacheMisses"));
        }

        [Fact]
        public void LoadFont_WhenCachedFontDisposed_ShouldReloadAndReplaceCacheEntry()
        {
            var resourceManager = CreateTestableResourceManager();
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");
            var disposedFont = CreateFontMock();
            var reloadedFont = CreateFontMock();
            string? normalizedPath = null;
            int size = 0;
            FontStyle? style = null;

            disposedFont.Setup(x => x.AddReference()).Throws(new ObjectDisposedException("IFont"));
            resourceManager.CreateFontCoreHandler = (path, fontSize, fontStyle) =>
            {
                normalizedPath = path;
                size = fontSize;
                style = fontStyle;
                return reloadedFont.Object;
            };
            // Keyed on the resolved asset: "Test.ttf" resolves to the default
            // family, and size 24 Bold snaps back to the Regular-24 asset.
            var disposedFontKey = $"{NormalizeFilePathForTest("Fonts/Test.ttf")}|NotoSerifJP-24|Regular";
            fontCache[disposedFontKey] = disposedFont.Object;

            var loadedFont = resourceManager.LoadFont("Fonts/Test.ttf", 24, FontStyle.Bold);

            Assert.Same(reloadedFont.Object, loadedFont);
            Assert.Equal(NormalizeFilePathForTest("Fonts/Test.ttf"), normalizedPath);
            Assert.Equal(24, size);
            Assert.Equal(FontStyle.Bold, style);
            disposedFont.Verify(x => x.AddReference(), Times.Once);
            reloadedFont.Verify(x => x.AddReference(), Times.Once);
            Assert.Equal(0, GetPrivateField<int>(resourceManager, "_cacheHits"));
            Assert.Equal(1, GetPrivateField<int>(resourceManager, "_cacheMisses"));
            Assert.Same(reloadedFont.Object, fontCache[disposedFontKey]);
        }

        [Fact]
        public void LoadFont_WhenCreationThrows_ShouldRaiseEventAndReturnFallbackFont()
        {
            var resourceManager = CreateTestableResourceManager();
            var fallbackFont = CreateFontMock();
            ResourceLoadFailedEventArgs? eventArgs = null;

            resourceManager.CreateFontCoreHandler = (_, _, _) => throw new InvalidOperationException("font failed");
            resourceManager.CreateFallbackFontHandler = (_, _, _) => fallbackFont.Object;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loadedFont = resourceManager.LoadFont("Fonts/Test.ttf", 18, FontStyle.Italic);

            Assert.Same(fallbackFont.Object, loadedFont);
            Assert.NotNull(eventArgs);
            Assert.IsType<InvalidOperationException>(eventArgs!.Exception);
            Assert.Equal("font failed", eventArgs.Exception.Message);
            Assert.Contains("Failed to load font", eventArgs.ErrorMessage);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void LoadSound_WithNullOrEmptyPath_ShouldThrowArgumentException(string? path)
        {
            var resourceManager = CreateResourceManager();

            Assert.Throws<ArgumentException>(() => resourceManager.LoadSound(path!));
        }

        [Fact]
        public void LoadSound_WhenCachedSoundExists_ShouldAddReferenceIncrementHitsAndReturnCachedSound()
        {
            var resourceManager = CreateResourceManager();
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");
            var cachedSound = CreateSoundMock();
            soundCache[NormalizeFilePathForTest("Sounds/Test.ogg")] = cachedSound.Object;

            var loadedSound = resourceManager.LoadSound("Sounds/Test.ogg");

            Assert.Same(cachedSound.Object, loadedSound);
            cachedSound.Verify(x => x.AddReference(), Times.Once);
            Assert.Equal(1, GetPrivateField<int>(resourceManager, "_cacheHits"));
            Assert.Equal(0, GetPrivateField<int>(resourceManager, "_cacheMisses"));
        }

        [Fact]
        public void LoadSound_WhenCachedSoundDisposed_ShouldReloadUsingFallbackSkin()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");
            var disposedSound = CreateSoundMock();
            var reloadedSound = CreateSoundMock();
            var fallbackPath = Path.GetFullPath(Path.Combine(_defaultSkinRoot, "Sounds", "Fallback_Only.ogg"));
            string? resolvedPath = null;

            Directory.CreateDirectory(Path.Combine(_defaultSkinRoot, "Sounds"));
            File.WriteAllText(fallbackPath, "fallback");

            disposedSound.Setup(x => x.AddReference()).Throws(new ObjectDisposedException("ISound"));
            resourceManager.CreateSoundCoreHandler = (resolved, _) =>
            {
                resolvedPath = resolved;
                return reloadedSound.Object;
            };
            var disposedSoundKey = NormalizeFilePathForTest("Sounds/Fallback_Only.ogg");
            soundCache[disposedSoundKey] = disposedSound.Object;

            var loadedSound = resourceManager.LoadSound("Sounds/Fallback_Only.ogg");

            Assert.Same(reloadedSound.Object, loadedSound);
            Assert.Equal(fallbackPath, resolvedPath);
            disposedSound.Verify(x => x.AddReference(), Times.Once);
            reloadedSound.Verify(x => x.AddReference(), Times.Once);
            Assert.Equal(0, GetPrivateField<int>(resourceManager, "_cacheHits"));
            Assert.Equal(1, GetPrivateField<int>(resourceManager, "_cacheMisses"));
            Assert.Same(reloadedSound.Object, soundCache[disposedSoundKey]);
        }

        [Fact]
        public void LoadSound_WhenSoundMissingInAllSkins_ShouldRaiseEventAndReturnFallbackSound()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackSound = CreateSoundMock();
            ResourceLoadFailedEventArgs? eventArgs = null;

            resourceManager.CreateFallbackSoundHandler = _ => fallbackSound.Object;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loadedSound = resourceManager.LoadSound("Sounds/missing.ogg");

            Assert.Same(fallbackSound.Object, loadedSound);
            Assert.NotNull(eventArgs);
            Assert.Equal("Sounds/missing.ogg", eventArgs!.Path);
            Assert.IsType<FileNotFoundException>(eventArgs.Exception);
            Assert.Contains("Sound not found", eventArgs.ErrorMessage);
            Assert.Empty(GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache"));
        }

        [Fact]
        public void LoadSound_WhenSoundCreationThrows_ShouldRaiseEventAndReturnFallbackSound()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackSound = CreateSoundMock();
            var soundPath = Path.Combine(_customSkinRoot, "Sounds", "throws.ogg");
            ResourceLoadFailedEventArgs? eventArgs = null;

            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Sounds"));
            File.WriteAllText(soundPath, "current");

            resourceManager.CreateSoundCoreHandler = (_, _) => throw new InvalidOperationException("sound failed");
            resourceManager.CreateFallbackSoundHandler = _ => fallbackSound.Object;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loadedSound = resourceManager.LoadSound("Sounds/throws.ogg");

            Assert.Same(fallbackSound.Object, loadedSound);
            Assert.NotNull(eventArgs);
            Assert.IsType<InvalidOperationException>(eventArgs!.Exception);
            Assert.Equal("sound failed", eventArgs.Exception.Message);
            Assert.Contains("Failed to load sound", eventArgs.ErrorMessage);
        }

        [Fact]
        public void CreateTextureFromColor_WhenCachedTextureExists_ShouldAddReferenceIncrementHitsAndReturnCachedTexture()
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var cachedTexture = CreateTextureMock();
            var cacheKey = $"__Color|{Color.CornflowerBlue.PackedValue}";
            textureCache[cacheKey] = cachedTexture.Object;

            var createdTexture = resourceManager.CreateTextureFromColor(Color.CornflowerBlue);

            Assert.Same(cachedTexture.Object, createdTexture);
            cachedTexture.Verify(x => x.AddReference(), Times.Once);
            Assert.Equal(1, GetPrivateField<int>(resourceManager, "_cacheHits"));
        }

        [Fact]
        public void CreateTextureFromColor_WhenCachedTextureDisposed_ShouldReplaceCacheEntry()
        {
            var resourceManager = CreateTestableResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var disposedTexture = CreateTextureMock();
            var createdTexture = CreateTextureMock();
            var cacheKey = $"__Color|{Color.CornflowerBlue.PackedValue}";
            string? createdCacheKey = null;
            Color? createdColor = null;

            disposedTexture.Setup(x => x.AddReference()).Throws(new ObjectDisposedException("ITexture"));
            resourceManager.CreateColorTextureCoreHandler = (color, key) =>
            {
                createdColor = color;
                createdCacheKey = key;
                return createdTexture.Object;
            };
            textureCache[cacheKey] = disposedTexture.Object;

            var texture = resourceManager.CreateTextureFromColor(Color.CornflowerBlue);

            Assert.Same(createdTexture.Object, texture);
            Assert.Equal(Color.CornflowerBlue, createdColor);
            Assert.Equal(cacheKey, createdCacheKey);
            disposedTexture.Verify(x => x.AddReference(), Times.Once);
            createdTexture.Verify(x => x.AddReference(), Times.Once);
            Assert.Same(createdTexture.Object, textureCache[cacheKey]);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void ResourceExists_WithNullOrEmptyPath_ShouldReturnFalse(string? relativePath)
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);

            Assert.False(resourceManager.ResourceExists(relativePath!));
        }

        [Theory]
        [InlineData(TexturePath.DrumChips)]
        [InlineData(TexturePath.LaneStrips)]
        [InlineData(TexturePath.LongNotes)]
        [InlineData(TexturePath.PadCaps)]
        [InlineData(TexturePath.ChipWave)]
        [InlineData("Graphics/ScreenPlayDrums chip fire_RD.png")]
        [InlineData("Graphics/ScreenPlayDrums chip star_SD.png")]
        public void GameplaySheets_ResolveOnlyAgainstActiveSkinAcrossSwitches(string path)
        {
            File.WriteAllText(Path.Combine(_defaultSkinRoot, path), "bundled");
            File.WriteAllText(Path.Combine(_defaultSkinRoot, "Theme.ini"), "Arcade.Artwork=true");
            using var resources = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            resources.CreateTextureCoreHandler = (_, _, _) => CreateTextureMock().Object;
            resources.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;

            void CheckLegacy()
            {
                Assert.False(resources.ResourceExists(path));
                Assert.Null(resources.LoadOptionalTexture(path));
                var palette = Game.Lib.UI.SkinPalette.Resolve(resources.CurrentTheme);
                Assert.Equal(new Color(255, 100, 200), palette.LaneColor(9));
                Assert.Equal(new Color(160, 64, 255), palette.LaneColor(0));
            }

            CheckLegacy();
            resources.SetSkinPath(_defaultSkinRoot);
            Assert.True(resources.ResourceExists(path));
            Assert.NotNull(resources.LoadOptionalTexture(path));
            Assert.Equal(new Color(53, 245, 180), Game.Lib.UI.SkinPalette.Resolve(resources.CurrentTheme).LaneColor(9));
            resources.SetSkinPath(_customSkinRoot);
            CheckLegacy();
        }

        [Fact]
        public void PadRenderer_PrefersNxAlternatePathOverBundledSheet()
        {
            File.WriteAllText(Path.Combine(_defaultSkinRoot, TexturePath.PadCaps), "bundled");
            var local = Path.Combine(_customSkinRoot, "Graphics", "ScreenPlayDrums", "7_PadCaps.png");
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            File.WriteAllText(local, "NX");
            using var resources = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            resources.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;
            string? resolved = null;
            resources.CreateTextureCoreHandler = (path, _, _) =>
            {
                resolved = path;
                var texture = CreateTextureMock();
                texture.SetupGet(t => t.Width).Returns(384);
                texture.SetupGet(t => t.Height).Returns(288);
                return texture.Object;
            };
            var device = GetPrivateField<GraphicsDevice>(resources, "_graphicsDevice");
            using var pads = new Game.Lib.Stage.Performance.PadRenderer(device, resources);
            Assert.Equal(local, resolved);
        }

        [Fact]
        public void ResourceExists_WhenPresentInFallbackSkin_ShouldReturnTrue()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);

            var exists = resourceManager.ResourceExists("Graphics/fallback_only.png");

            Assert.True(exists);
        }

        [Fact]
        public void ResourceExists_WhenPresentInCurrentSkin_ShouldReturnTrue()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);

            var exists = resourceManager.ResourceExists("Graphics/current_only.png");

            Assert.True(exists);
        }

        [Fact]
        public void ResourceExists_WhenMissingEverywhere_ShouldReturnFalse()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);

            Assert.False(resourceManager.ResourceExists("Graphics/missing.png"));
        }

        [Theory]
        [InlineData(TexturePath.SongListHeaderPanel)]
        [InlineData(TexturePath.SongListTabAll)]
        [InlineData(TexturePath.SongListTabRecent)]
        [InlineData(TexturePath.SongListTabBookmarks)]
        [InlineData(TexturePath.SongListTabCursor)]
        public void SongListCornerArt_WhenOnlyInBundledSkin_ShouldNotResolve(string path)
        {
            // HPA-1165: the song list header and the four corner tab files ride on
            // the skin's own art (SkinLocalTextures). A pack must never be
            // completed with these files from another skin, not even the bundled
            // one — a half-authored corner-tab set would render over a foreign
            // header.
            var bundledRoot = Path.Combine(_testDataPath, "BundledCorner");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(bundledRoot, path))!);
            File.WriteAllText(Path.Combine(bundledRoot, path), "bundled");

            using var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            resourceManager.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", NormalizeDirectory(bundledRoot));

            Assert.False(resourceManager.ResourceExists(path));
            Assert.Null(resourceManager.LoadOptionalTexture(path));
        }

        [Theory]
        [InlineData(TexturePath.SongListHeaderPanel)]
        [InlineData(TexturePath.SongListTabAll)]
        [InlineData(TexturePath.SongListTabRecent)]
        [InlineData(TexturePath.SongListTabBookmarks)]
        [InlineData(TexturePath.SongListTabCursor)]
        public void SongListCornerArt_WhenOnlyInFallbackSkin_ShouldNotResolve(string path)
        {
            // HPA-1165: the fallback tier is blocked for these five paths too —
            // each file must exist in the active skin itself, so a regression
            // that completed the set from the fallback skin fails here.
            File.WriteAllText(Path.Combine(_defaultSkinRoot, path), "fallback");

            using var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            resourceManager.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;

            Assert.False(resourceManager.ResourceExists(path));
            Assert.Null(resourceManager.LoadOptionalTexture(path));
        }

        [Fact]
        public void ResourceExists_WhenMissingFromCurrentAndFallback_ShouldReturnTrueIfInBundledSystemSkin()
        {
            // Bundled read-only System skin containing an asset that exists nowhere else.
            var bundledRoot = Path.Combine(_testDataPath, "BundledSystem");
            Directory.CreateDirectory(Path.Combine(bundledRoot, "Graphics"));
            File.WriteAllText(Path.Combine(bundledRoot, "Graphics", "bundled_only.png"), "bundled");

            // Empty skin root (no matching asset) for both current and fallback tiers.
            var emptySkinRoot = Path.Combine(_testDataPath, "EmptySystem");
            CreateSkinRoot(emptySkinRoot);

            var resourceManager = CreateResourceManager(emptySkinRoot, emptySkinRoot);
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", NormalizeDirectory(bundledRoot));

            Assert.True(resourceManager.ResourceExists("Graphics/bundled_only.png"));
        }

        [Fact]
        public void LoadTexture_WhenMissingFromCurrentAndFallback_ShouldFallBackToBundledSystemSkin()
        {
            var bundledRoot = Path.Combine(_testDataPath, "BundledSystem");
            Directory.CreateDirectory(Path.Combine(bundledRoot, "Graphics"));
            File.WriteAllText(Path.Combine(bundledRoot, "Graphics", "bundled_only.png"), "bundled");

            var emptySkinRoot = Path.Combine(_testDataPath, "EmptySystem");
            CreateSkinRoot(emptySkinRoot);

            var resourceManager = CreateTestableResourceManager(emptySkinRoot, emptySkinRoot);
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", NormalizeDirectory(bundledRoot));

            string? capturedResolvedPath = null;
            resourceManager.CreateTextureCoreHandler = (resolved, orig, p) =>
            {
                capturedResolvedPath = resolved;
                return CreateTextureMock().Object;
            };
            resourceManager.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;

            resourceManager.LoadTexture("Graphics/bundled_only.png");

            Assert.NotNull(capturedResolvedPath);
            Assert.Equal(
                Path.GetFullPath(Path.Combine(bundledRoot, "Graphics", "bundled_only.png")),
                capturedResolvedPath);
        }

        [Fact]
        public void LoadSound_WhenMissingFromCurrentAndFallback_ShouldFallBackToBundledSystemSkin()
        {
            var bundledRoot = Path.Combine(_testDataPath, "BundledSystem");
            Directory.CreateDirectory(Path.Combine(bundledRoot, "Sounds"));
            File.WriteAllText(Path.Combine(bundledRoot, "Sounds", "bundled_only.wav"), "bundled");

            var emptySkinRoot = Path.Combine(_testDataPath, "EmptySystem");
            CreateSkinRoot(emptySkinRoot);

            var resourceManager = CreateTestableResourceManager(emptySkinRoot, emptySkinRoot);
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", NormalizeDirectory(bundledRoot));

            string? capturedResolvedPath = null;
            resourceManager.CreateSoundCoreHandler = (resolved, orig) =>
            {
                capturedResolvedPath = resolved;
                return CreateSoundMock().Object;
            };
            resourceManager.CreateFallbackSoundHandler = _ => CreateSoundMock().Object;

            resourceManager.LoadSound("Sounds/bundled_only.wav");

            Assert.NotNull(capturedResolvedPath);
            Assert.Equal(
                Path.GetFullPath(Path.Combine(bundledRoot, "Sounds", "bundled_only.wav")),
                capturedResolvedPath);
        }

        #region ResolveBundledSystemSkinRootFromCandidates

        [Fact]
        public void ResolveBundledSystemSkinRootFromCandidates_WithValidatingDirectory_ShouldReturnNormalizedPath()
        {
            var existingDir = Path.Combine(_testDataPath, "BundledCandidate_Exists");
            CreateSkinRoot(existingDir);

            var result = ResourceManager.ResolveBundledSystemSkinRootFromCandidates(new[] { existingDir });

            Assert.Equal(NormalizeDirectory(existingDir), result);
        }

        [Fact]
        public void ResolveBundledSystemSkinRootFromCandidates_WithAlreadyNormalizedPath_ShouldNotDoubleAppendSeparator()
        {
            var existingDir = NormalizeDirectory(Path.Combine(_testDataPath, "BundledCandidate_Normalized"));
            CreateSkinRoot(existingDir);

            var result = ResourceManager.ResolveBundledSystemSkinRootFromCandidates(new[] { existingDir });

            Assert.Equal(existingDir, result);
        }

        [Fact]
        public void ResolveBundledSystemSkinRootFromCandidates_WithNoValidatingDirectory_ShouldReturnNull()
        {
            var missingDir = Path.Combine(_testDataPath, "BundledCandidate_Missing");

            var result = ResourceManager.ResolveBundledSystemSkinRootFromCandidates(new[] { missingDir });

            Assert.Null(result);
        }

        [Fact]
        public void ResolveBundledSystemSkinRootFromCandidates_WithNonValidatingFirstCandidate_ShouldReturnValidatingCandidate()
        {
            // A candidate that exists but lacks validation files must be skipped,
            // aligning with SkinManager's ValidateSkinPath-based discovery.
            var nonValidatingDir = Path.Combine(_testDataPath, "BundledCandidate_NonValidating");
            Directory.CreateDirectory(nonValidatingDir);
            var validatingDir = Path.Combine(_testDataPath, "BundledCandidate_Validating");
            CreateSkinRoot(validatingDir);

            var result = ResourceManager.ResolveBundledSystemSkinRootFromCandidates(
                new[] { nonValidatingDir, validatingDir });

            Assert.Equal(NormalizeDirectory(validatingDir), result);
        }

        [Fact]
        public void ResolveBundledSystemSkinRootFromCandidates_WithEmptyCandidates_ShouldReturnNull()
        {
            var result = ResourceManager.ResolveBundledSystemSkinRootFromCandidates(Array.Empty<string>());

            Assert.Null(result);
        }

        [Fact]
        public void ResolveBundledSystemSkinRootFromCandidates_WithFakeInstallBaseDir_ShouldResolveInstallSystem()
        {
            // Use a temporary fake installation so the candidate list comes from
            // the AppPaths baseDir seam. This is independent of whichever real
            // bundled candidate happens to validate under AppContext.BaseDirectory
            // (on macOS a validating ../Resources/System takes precedence). The
            // no-candidate null case is covered by
            // ResolveBundledSystemSkinRootFromCandidates_WithNoValidatingDirectory.
            var installDir = Path.Combine(_testDataPath, "FakeInstall");
            var systemRoot = Path.Combine(installDir, "System");
            CreateSkinRoot(systemRoot);

            var result = ResourceManager.ResolveBundledSystemSkinRootFromCandidates(
                AppPaths.GetBundledSystemSkinRootCandidates(installDir));

            Assert.Equal(NormalizeDirectory(systemRoot), result);
        }

        #endregion

        #region TryResolveFromBundledSkin

        [Fact]
        public void TryResolveFromBundledSkin_WithNullBundledRoot_ShouldReturnNull()
        {
            var resourceManager = CreateResourceManager();
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", null);

            var result = resourceManager.TryResolveFromBundledSkin("Graphics/test.png");

            Assert.Null(result);
        }

        [Fact]
        public void TryResolveFromBundledSkin_WithEmptyBundledRoot_ShouldReturnNull()
        {
            var resourceManager = CreateResourceManager();
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", string.Empty);

            var result = resourceManager.TryResolveFromBundledSkin("Graphics/test.png");

            Assert.Null(result);
        }

        [Fact]
        public void TryResolveFromBundledSkin_WithAbsolutePath_ShouldReturnNull()
        {
            var bundledRoot = NormalizeDirectory(Path.Combine(_testDataPath, "BundledResolve_Absolute"));
            Directory.CreateDirectory(bundledRoot);
            var resourceManager = CreateResourceManager();
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", bundledRoot);

            var absolutePath = Path.GetFullPath(Path.Combine(_testDataPath, "absolute.png"));
            var result = resourceManager.TryResolveFromBundledSkin(absolutePath);

            Assert.Null(result);
        }

        [Fact]
        public void TryResolveFromBundledSkin_WithRelativePath_ShouldReturnFullPathUnderBundledRoot()
        {
            var bundledRoot = NormalizeDirectory(Path.Combine(_testDataPath, "BundledResolve_Relative"));
            Directory.CreateDirectory(bundledRoot);
            var resourceManager = CreateResourceManager();
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", bundledRoot);

            var result = resourceManager.TryResolveFromBundledSkin("Graphics/test.png");

            Assert.Equal(Path.GetFullPath(Path.Combine(bundledRoot, "Graphics", "test.png")), result);
        }

        [Fact]
        public void TryResolveFromBundledSkin_WithInvalidPathCharacters_ShouldReturnNull()
        {
            var bundledRoot = NormalizeDirectory(Path.Combine(_testDataPath, "BundledResolve_Invalid"));
            Directory.CreateDirectory(bundledRoot);
            var resourceManager = CreateResourceManager();
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", bundledRoot);

            // A path with an embedded NUL character causes Path.GetFullPath to throw,
            // exercising the exception-guard branch.
            var result = resourceManager.TryResolveFromBundledSkin("Graphics\0test.png");

            Assert.Null(result);
        }

        #endregion

        #region Bundled Skin Miss Paths

        [Fact]
        public void LoadTexture_WhenBundledRootSetButFileNotInBundled_ShouldRaiseEventAndReturnFallbackTexture()
        {
            var bundledRoot = Path.Combine(_testDataPath, "BundledMiss_Texture");
            Directory.CreateDirectory(bundledRoot);

            var emptySkinRoot = Path.Combine(_testDataPath, "EmptySystem_Texture");
            CreateSkinRoot(emptySkinRoot);

            var resourceManager = CreateTestableResourceManager(emptySkinRoot, emptySkinRoot);
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", NormalizeDirectory(bundledRoot));

            var fallbackTexture = CreateTextureMock();
            resourceManager.CreateFallbackTextureHandler = _ => fallbackTexture.Object;
            ResourceLoadFailedEventArgs? eventArgs = null;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loadedTexture = resourceManager.LoadTexture("Graphics/missing.png");

            Assert.Same(fallbackTexture.Object, loadedTexture);
            Assert.NotNull(eventArgs);
        }

        [Fact]
        public void LoadSound_WhenBundledRootSetButFileNotInBundled_ShouldRaiseEventAndReturnFallbackSound()
        {
            var bundledRoot = Path.Combine(_testDataPath, "BundledMiss_Sound");
            Directory.CreateDirectory(bundledRoot);

            var emptySkinRoot = Path.Combine(_testDataPath, "EmptySystem_Sound");
            CreateSkinRoot(emptySkinRoot);

            var resourceManager = CreateTestableResourceManager(emptySkinRoot, emptySkinRoot);
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", NormalizeDirectory(bundledRoot));

            var fallbackSound = CreateSoundMock();
            resourceManager.CreateFallbackSoundHandler = _ => fallbackSound.Object;
            ResourceLoadFailedEventArgs? eventArgs = null;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loadedSound = resourceManager.LoadSound("Sounds/missing.wav");

            Assert.Same(fallbackSound.Object, loadedSound);
            Assert.NotNull(eventArgs);
        }

        [Fact]
        public void ResourceExists_WhenBundledRootSetButFileNotInBundled_ShouldReturnFalse()
        {
            var bundledRoot = Path.Combine(_testDataPath, "BundledMiss_Exists");
            Directory.CreateDirectory(bundledRoot);

            var emptySkinRoot = Path.Combine(_testDataPath, "EmptySystem_Exists");
            CreateSkinRoot(emptySkinRoot);

            var resourceManager = CreateResourceManager(emptySkinRoot, emptySkinRoot);
            SetPrivateField(resourceManager, "_bundledSystemSkinRoot", NormalizeDirectory(bundledRoot));

            Assert.False(resourceManager.ResourceExists("Graphics/missing.png"));
        }

        #endregion

        [Fact]
        public void SetBoxDefSkinPath_WithRelativePath_ShouldPreserveRelativePath()
        {
            // Create a validating skin at a relative path so SetBoxDefSkinPath's
            // validation accepts it. The path is relative to CWD (the test
            // output directory); cleanup removes it after the test.
            var relativePath = "songs/mysong/skin";
            Directory.CreateDirectory(Path.Combine(relativePath, "Graphics"));
            File.WriteAllText(Path.Combine(relativePath, "Graphics", "1_background.jpg"), "bg");
            try
            {
                var resourceManager = CreateResourceManager();

                resourceManager.SetBoxDefSkinPath(relativePath);

                var effectivePath = resourceManager.GetCurrentEffectiveSkinPath();
                Assert.False(Path.IsPathRooted(effectivePath));
                Assert.EndsWith(Path.DirectorySeparatorChar.ToString(), effectivePath);
                Assert.Contains("songs/mysong/skin", effectivePath.Replace('\\', '/'));
            }
            finally
            {
                if (Directory.Exists("songs"))
                    Directory.Delete("songs", recursive: true);
            }
        }

        [Fact]
        public void SetBoxDefSkinPath_WithEmptyValue_ShouldClearOverride()
        {
            var resourceManager = CreateResourceManager();
            // Use the pre-created valid _boxDefSkinRoot so the initial set
            // actually takes effect (validation rejects non-existent paths).
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);

            resourceManager.SetBoxDefSkinPath(string.Empty);

            Assert.Equal(NormalizeDirectory(AppPaths.GetDefaultSystemSkinRoot()), resourceManager.GetCurrentEffectiveSkinPath());
        }

        [Fact]
        public void SetBoxDefSkinPath_WithInvalidPath_ShouldClearOverride()
        {
            // An invalid box.def path (non-existent directory) must be rejected
            // and the override cleared, mirroring SetSkinPath's all-or-nothing
            // fallback. Without this, an invalid path would take priority in
            // ResolvePath while missing files fall through individually,
            // reproducing the damaged-skin mixture SetSkinPath prevents.
            var resourceManager = CreateResourceManager();
            var defaultEffective = resourceManager.GetCurrentEffectiveSkinPath();

            resourceManager.SetBoxDefSkinPath(Path.Combine(_testDataPath, "NonExistentSkin"));

            Assert.Equal(defaultEffective, resourceManager.GetCurrentEffectiveSkinPath());
        }

        [Fact]
        public void GetUsageInfo_ShouldReportCacheCountsAndApproximateMemory()
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");

            textureCache["texture-a"] = CreateTextureMock(referenceCount: 1, memoryUsage: 10).Object;
            textureCache["texture-b"] = CreateTextureMock(referenceCount: 2, memoryUsage: 20).Object;
            fontCache["font-a"] = CreateFontMock(referenceCount: 1).Object;
            soundCache["sound-a"] = CreateSoundMock(referenceCount: 1).Object;

            SetPrivateField(resourceManager, "_cacheHits", 7);
            SetPrivateField(resourceManager, "_cacheMisses", 3);

            var usageInfo = resourceManager.GetUsageInfo();

            Assert.Equal(2, usageInfo.LoadedTextures);
            Assert.Equal(1, usageInfo.LoadedFonts);
            Assert.Equal(1, usageInfo.LoadedSounds);
            Assert.Equal(10 + 20 + 1024 + 512, usageInfo.TotalMemoryUsage);
            Assert.Equal(7, usageInfo.CacheHits);
            Assert.Equal(3, usageInfo.CacheMisses);
        }

        [Fact]
        public void UnloadByPattern_ShouldDisposeAndRemoveMatchingResources()
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");

            var matchingTexture = CreateTextureMock();
            var otherTexture = CreateTextureMock();
            var matchingFont = CreateFontMock();
            var otherFont = CreateFontMock();
            var matchingSound = CreateSoundMock();
            var otherSound = CreateSoundMock();

            textureCache["Songs/texture"] = matchingTexture.Object;
            textureCache["Graphics/texture"] = otherTexture.Object;
            fontCache["Songs/font"] = matchingFont.Object;
            fontCache["Fonts/font"] = otherFont.Object;
            soundCache["Songs/sound"] = matchingSound.Object;
            soundCache["Sounds/sound"] = otherSound.Object;

            resourceManager.UnloadByPattern("Songs");

            matchingTexture.Verify(x => x.Dispose(), Times.Once);
            matchingFont.Verify(x => x.Dispose(), Times.Once);
            matchingSound.Verify(x => x.Dispose(), Times.Once);
            otherTexture.Verify(x => x.Dispose(), Times.Never);
            otherFont.Verify(x => x.Dispose(), Times.Never);
            otherSound.Verify(x => x.Dispose(), Times.Never);
            Assert.Single(textureCache);
            Assert.Single(fontCache);
            Assert.Single(soundCache);
        }

        [Fact]
        public void CollectUnusedResources_ShouldDisposeOnlyZeroReferenceEntries()
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");

            var unusedTexture = CreateTextureMock(referenceCount: 0);
            var usedTexture = CreateTextureMock(referenceCount: 1);
            var unusedFont = CreateFontMock(referenceCount: 0);
            var usedFont = CreateFontMock(referenceCount: 1);
            var unusedSound = CreateSoundMock(referenceCount: 0);
            var usedSound = CreateSoundMock(referenceCount: 1);

            textureCache["unused-texture"] = unusedTexture.Object;
            textureCache["used-texture"] = usedTexture.Object;
            fontCache["unused-font"] = unusedFont.Object;
            fontCache["used-font"] = usedFont.Object;
            soundCache["unused-sound"] = unusedSound.Object;
            soundCache["used-sound"] = usedSound.Object;

            resourceManager.CollectUnusedResources();

            unusedTexture.Verify(x => x.Dispose(), Times.Once);
            unusedFont.Verify(x => x.Dispose(), Times.Once);
            unusedSound.Verify(x => x.Dispose(), Times.Once);
            usedTexture.Verify(x => x.Dispose(), Times.Never);
            usedFont.Verify(x => x.Dispose(), Times.Never);
            usedSound.Verify(x => x.Dispose(), Times.Never);
            Assert.Single(textureCache);
            Assert.Single(fontCache);
            Assert.Single(soundCache);
        }

        [Fact]
        public void Dispose_ShouldUnloadAllCachesAndMarkInstanceDisposed()
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");

            var texture = CreateTextureMock();
            var font = CreateFontMock();
            var sound = CreateSoundMock();

            textureCache["texture"] = texture.Object;
            fontCache["font"] = font.Object;
            soundCache["sound"] = sound.Object;

            resourceManager.Dispose();

            texture.Verify(x => x.Dispose(), Times.Once);
            font.Verify(x => x.Dispose(), Times.Once);
            sound.Verify(x => x.Dispose(), Times.Once);
            Assert.Empty(textureCache);
            Assert.Empty(fontCache);
            Assert.Empty(soundCache);
            Assert.True(GetPrivateField<bool>(resourceManager, "_disposed"));
        }

        [Fact]
        public void UnloadAll_ShouldDisposeCachesForAllResourceTypes()
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");

            var texture1 = CreateTextureMock();
            var texture2 = CreateTextureMock();
            var font1 = CreateFontMock();
            var sound1 = CreateSoundMock();

            textureCache["texture-a"] = texture1.Object;
            textureCache["texture-b"] = texture2.Object;
            fontCache["font-a"] = font1.Object;
            soundCache["sound-a"] = sound1.Object;

            resourceManager.UnloadAll();

            texture1.Verify(x => x.Dispose(), Times.Once);
            texture2.Verify(x => x.Dispose(), Times.Once);
            font1.Verify(x => x.Dispose(), Times.Once);
            sound1.Verify(x => x.Dispose(), Times.Once);
            Assert.Empty(textureCache);
            Assert.Empty(fontCache);
            Assert.Empty(soundCache);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void UnloadByPattern_WithEmptyOrNullPattern_ShouldReturnEarly(string? pathPattern)
        {
            var resourceManager = CreateResourceManager();
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            var texture = CreateTextureMock();
            textureCache["any-path"] = texture.Object;

            resourceManager.UnloadByPattern(pathPattern!);

            texture.Verify(x => x.Dispose(), Times.Never);
            Assert.Single(textureCache);
        }

        [Fact]
        public void GetCurrentEffectiveSkinPath_WithBoxDefNotSet_ShouldReturnCurrentSkinPath()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);

            var effectivePath = resourceManager.GetCurrentEffectiveSkinPath();

            Assert.Equal(NormalizeDirectory(_customSkinRoot), effectivePath);
        }

        [Fact]
        public void GetCurrentEffectiveSkinPath_WithBoxDefSetButDisabled_ShouldReturnCurrentSkinPath()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);
            resourceManager.SetUseBoxDefSkin(false);

            var effectivePath = resourceManager.GetCurrentEffectiveSkinPath();

            Assert.Equal(NormalizeDirectory(_customSkinRoot), effectivePath);
        }

        [Fact]
        public void SetSkinPath_WithInvalidSkin_ShouldFallBackToFallbackSkinAndRaiseSkinChanged()
        {
            // An invalid skin path (missing validation files) is replaced with
            // _fallbackSkinPath so all resources and the theme share the same
            // origin. SkinChanged still fires when the fallback differs from
            // the previous skin.
            var invalidSkin = Path.Combine(_testDataPath, "InvalidSkin");
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);
            SkinChangedEventArgs? eventArgs = null;

            Directory.CreateDirectory(invalidSkin);
            resourceManager.SkinChanged += (_, args) => eventArgs = args;

            resourceManager.SetSkinPath(invalidSkin);

            // Effective skin is the fallback, not the invalid path.
            Assert.Equal(NormalizeDirectory(_defaultSkinRoot),
                resourceManager.GetCurrentEffectiveSkinPath());
            Assert.NotNull(eventArgs);
            Assert.Equal(NormalizeDirectory(_customSkinRoot), eventArgs!.OldSkinPath);
            Assert.Equal(NormalizeDirectory(_defaultSkinRoot), eventArgs.NewSkinPath);
        }

        [Fact]
        public void SetSkinPath_WhenSkinChanges_ShouldEvictTextureCacheSoLiveReloadWorks()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            var firstTexture = CreateTextureMock();
            var secondTexture = CreateTextureMock();
            var customResolved = Path.GetFullPath(Path.Combine(_customSkinRoot, "Graphics", "1_background.jpg"));
            var defaultResolved = Path.GetFullPath(Path.Combine(_defaultSkinRoot, "Graphics", "1_background.jpg"));

            var loadCallCount = 0;
            resourceManager.CreateTextureCoreHandler = (resolved, _, _) =>
            {
                loadCallCount++;
                return resolved == customResolved ? firstTexture.Object : secondTexture.Object;
            };

            // First load resolves from the custom skin.
            var loaded1 = resourceManager.LoadTexture("Graphics/1_background.jpg");
            Assert.Same(firstTexture.Object, loaded1);
            Assert.Equal(1, loadCallCount);
            Assert.Single(textureCache);

            // Switch to the default skin.
            resourceManager.SetSkinPath(_defaultSkinRoot);

            // Cache must be evicted so the next load misses and resolves from the new skin.
            Assert.Empty(textureCache);

            // Second load should call CreateTextureCore again (cache miss) and return
            // the new skin's texture, not the stale cached one.
            var loaded2 = resourceManager.LoadTexture("Graphics/1_background.jpg");
            Assert.Same(secondTexture.Object, loaded2);
            Assert.Equal(2, loadCallCount);
        }

        [Fact]
        public void SetSkinPath_WhenSkinChanges_ShouldEvictSoundCache()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");

            // Create a sound file in both skin roots.
            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Sounds"));
            Directory.CreateDirectory(Path.Combine(_defaultSkinRoot, "Sounds"));
            File.WriteAllText(Path.Combine(_customSkinRoot, "Sounds", "test.wav"), "sound");
            File.WriteAllText(Path.Combine(_defaultSkinRoot, "Sounds", "test.wav"), "sound");

            var firstSound = CreateSoundMock();
            var secondSound = CreateSoundMock();
            var customResolved = Path.GetFullPath(Path.Combine(_customSkinRoot, "Sounds", "test.wav"));

            var loadCallCount = 0;
            resourceManager.CreateSoundCoreHandler = (resolved, _) =>
            {
                loadCallCount++;
                return resolved == customResolved ? firstSound.Object : secondSound.Object;
            };

            var loaded1 = resourceManager.LoadSound("Sounds/test.wav");
            Assert.Same(firstSound.Object, loaded1);
            Assert.Equal(1, loadCallCount);
            Assert.Single(soundCache);

            resourceManager.SetSkinPath(_defaultSkinRoot);

            Assert.Empty(soundCache);

            var loaded2 = resourceManager.LoadSound("Sounds/test.wav");
            Assert.Same(secondSound.Object, loaded2);
            Assert.Equal(2, loadCallCount);
        }

        [Fact]
        public void SetSkinPath_WhenSkinChanges_ShouldNotEvictFontCache()
        {
            // Fonts are not skin-specific (loaded from Fonts/, not Graphics/) so the
            // font cache should be preserved across skin switches.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fontCache = GetPrivateField<ConcurrentDictionary<string, IFont>>(resourceManager, "_fontCache");

            var mockFont = CreateFontMock();
            resourceManager.CreateFontCoreHandler = (_, _, _) => mockFont.Object;

            resourceManager.LoadFont("NotoSerifJP", 14);
            Assert.Single(fontCache);

            resourceManager.SetSkinPath(_defaultSkinRoot);

            // Font cache should still have the entry.
            Assert.Single(fontCache);
        }

        [Fact]
        public void SetSkinPath_WhenSkinChanges_ShouldNotEvictColorTextures()
        {
            // Color textures (keyed "__Color|…") are not skin-dependent — they
            // are solid-color UI primitives that should survive a skin switch,
            // same as fonts.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            var colorTexture = CreateTextureMock();
            resourceManager.CreateColorTextureCoreHandler = (_, _) => colorTexture.Object;

            var skinTexture = CreateTextureMock();
            resourceManager.CreateTextureCoreHandler = (_, _, _) => skinTexture.Object;

            // Prime the cache with one color texture and one skin-dependent texture.
            resourceManager.CreateTextureFromColor(Color.CornflowerBlue);
            resourceManager.LoadTexture("Graphics/1_background.jpg");
            Assert.Equal(2, textureCache.Count);

            resourceManager.SetSkinPath(_defaultSkinRoot);

            // The color texture must still be cached; the skin-dependent one evicted.
            var colorKey = $"__Color|{Color.CornflowerBlue.PackedValue}";
            Assert.True(textureCache.ContainsKey(colorKey));
            Assert.Single(textureCache); // only the color texture remains
        }

        [Fact]
        public void SetSkinPath_WhenSkinChanges_ShouldNotEvictAbsolutePreviewSounds()
        {
            // Song-local resources (chart previews, jacket images) are loaded with
            // absolute paths to bypass skin resolution (see SongSelectionStage.
            // LoadPreviewSound's Path.GetFullPath), and the stage holds them
            // independently of the current skin. Evicting them on a skin switch
            // would dispose an object the stage still references, silently breaking
            // preview playback — so they must be preserved while skin-relative
            // (relative-keyed) entries are still evicted.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var soundCache = GetPrivateField<ConcurrentDictionary<string, ISound>>(resourceManager, "_soundCache");

            // Absolute (song-local) preview file — must exist so LoadSound resolves it.
            var previewPath = Path.GetFullPath(Path.Combine(_testDataPath, "preview.ogg"));
            File.WriteAllText(previewPath, "preview");
            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Sounds"));
            File.WriteAllText(Path.Combine(_customSkinRoot, "Sounds", "test.wav"), "sound");

            var previewSound = CreateSoundMock();
            var skinSound = CreateSoundMock();
            resourceManager.CreateSoundCoreHandler = (resolved, _) =>
                resolved == previewPath ? previewSound.Object : skinSound.Object;

            // Load one absolute (song-local) and one relative (skin) sound.
            resourceManager.LoadSound(previewPath);
            resourceManager.LoadSound("Sounds/test.wav");
            Assert.Equal(2, soundCache.Count);

            resourceManager.SetSkinPath(_defaultSkinRoot);

            // The absolute preview survives and is not disposed; the skin-relative entry is evicted.
            Assert.Single(soundCache);
            Assert.Same(previewSound.Object, soundCache.Values.Single());
            previewSound.Verify(s => s.Dispose(), Times.Never);
            skinSound.Verify(s => s.Dispose(), Times.Once);
        }

        [Fact]
        public void SetSkinPath_WhenSkinUnchanged_ShouldNotEvictCaches()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            var mockTexture = CreateTextureMock();
            resourceManager.CreateTextureCoreHandler = (_, _, _) => mockTexture.Object;

            resourceManager.LoadTexture("Graphics/1_background.jpg");
            Assert.Single(textureCache);

            // Setting the same path (normalized) should not evict the cache.
            resourceManager.SetSkinPath(_customSkinRoot);

            Assert.Single(textureCache);
        }

        [Fact]
        public void SetSkinPath_WhenSkinChanges_ShouldEvictCacheBeforeRaisingSkinChanged()
        {
            // Invariant: EvictSkinDependentCache runs BEFORE OnSkinChanged so a
            // synchronous SkinChanged handler that reloads textures observes an
            // empty cache and resolves against the new skin, not a stale entry.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            var customTexture = CreateTextureMock();
            var defaultTexture = CreateTextureMock();
            var customResolved = Path.GetFullPath(Path.Combine(_customSkinRoot, "Graphics", "1_background.jpg"));

            resourceManager.CreateTextureCoreHandler = (resolved, _, _) =>
                resolved == customResolved ? customTexture.Object : defaultTexture.Object;

            // Prime the cache with the custom skin's texture.
            resourceManager.LoadTexture("Graphics/1_background.jpg");
            Assert.Single(textureCache);

            // Inside the SkinChanged handler, reload the same relative path. If
            // eviction ran before the event, the cache is empty and the reload
            // resolves from the new (default) skin.
            ITexture? textureObservedByHandler = null;
            int cacheCountObservedByHandler = -1;
            resourceManager.SkinChanged += (_, _) =>
            {
                cacheCountObservedByHandler = textureCache.Count;
                textureObservedByHandler = resourceManager.LoadTexture("Graphics/1_background.jpg");
            };

            resourceManager.SetSkinPath(_defaultSkinRoot);

            // The handler saw an already-evicted cache and got the new skin's texture.
            Assert.Equal(0, cacheCountObservedByHandler);
            Assert.Same(defaultTexture.Object, textureObservedByHandler);
        }

        [Fact]
        public void SetBoxDefSkinPath_WhenEffectiveSkinChanges_ShouldEvictTextureCache()
        {
            // box.def skin switches must evict the cache just like SetSkinPath,
            // because the cache is keyed by relative path and ResolvePath would
            // otherwise serve the previous skin's textures.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            var customTexture = CreateTextureMock();
            var boxTexture = CreateTextureMock();
            var customResolved = Path.GetFullPath(Path.Combine(_customSkinRoot, "Graphics", "current_only.png"));
            var boxResolved = Path.GetFullPath(Path.Combine(_boxDefSkinRoot, "Graphics", "box_only.png"));

            var loadCallCount = 0;
            resourceManager.CreateTextureCoreHandler = (resolved, _, _) =>
            {
                loadCallCount++;
                if (resolved == customResolved) return customTexture.Object;
                if (resolved == boxResolved) return boxTexture.Object;
                return CreateTextureMock().Object;
            };
            resourceManager.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;

            // Enable box.def usage first (effective skin is still custom because
            // box.def path is empty).
            resourceManager.SetUseBoxDefSkin(true);

            // Load from the current (custom) skin.
            resourceManager.LoadTexture("Graphics/current_only.png");
            Assert.Single(textureCache);
            Assert.Equal(1, loadCallCount);

            // Setting the box.def path changes the effective skin → eviction.
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);

            Assert.Empty(textureCache);

            // Next load resolves from the box.def skin.
            var loaded2 = resourceManager.LoadTexture("Graphics/box_only.png");
            Assert.Same(boxTexture.Object, loaded2);
            Assert.Equal(2, loadCallCount);
        }

        [Fact]
        public void SetUseBoxDefSkin_WhenEffectiveSkinChanges_ShouldEvictTextureCache()
        {
            // Toggling box.def usage on when a box.def path is already set must
            // evict the cache, since the effective skin switches from the
            // current skin to the box.def skin.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            var customTexture = CreateTextureMock();
            var boxTexture = CreateTextureMock();
            var customResolved = Path.GetFullPath(Path.Combine(_customSkinRoot, "Graphics", "current_only.png"));
            var boxResolved = Path.GetFullPath(Path.Combine(_boxDefSkinRoot, "Graphics", "box_only.png"));

            var loadCallCount = 0;
            resourceManager.CreateTextureCoreHandler = (resolved, _, _) =>
            {
                loadCallCount++;
                if (resolved == customResolved) return customTexture.Object;
                if (resolved == boxResolved) return boxTexture.Object;
                return CreateTextureMock().Object;
            };
            resourceManager.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;

            // Disable box.def usage first so the effective skin is the custom
            // skin (the test helper defaults _useBoxDefSkin to true).
            resourceManager.SetUseBoxDefSkin(false);

            // Set box.def path while usage is disabled (effective skin = custom).
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);
            Assert.Empty(textureCache);

            // Load from the current (custom) skin.
            resourceManager.LoadTexture("Graphics/current_only.png");
            Assert.Single(textureCache);
            Assert.Equal(1, loadCallCount);

            // Enabling box.def usage changes the effective skin → eviction.
            resourceManager.SetUseBoxDefSkin(true);

            Assert.Empty(textureCache);

            // Next load resolves from the box.def skin.
            var loaded2 = resourceManager.LoadTexture("Graphics/box_only.png");
            Assert.Same(boxTexture.Object, loaded2);
            Assert.Equal(2, loadCallCount);
        }

        [Fact]
        public void SetBoxDefSkinPath_WhenEffectiveSkinUnchanged_ShouldNotEvictCaches()
        {
            // When box.def usage is disabled, changing the box.def path does
            // not change the effective skin, so the cache should be preserved.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");

            resourceManager.CreateTextureCoreHandler = (_, _, _) => CreateTextureMock().Object;
            resourceManager.CreateFallbackTextureHandler = _ => CreateTextureMock().Object;

            // Disable box.def usage so the effective skin is the custom skin
            // (the test helper defaults _useBoxDefSkin to true).
            resourceManager.SetUseBoxDefSkin(false);

            resourceManager.LoadTexture("Graphics/current_only.png");
            Assert.Single(textureCache);

            // box.def usage is disabled, so changing the path is a no-op
            // for the effective skin.
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);

            Assert.Single(textureCache);
        }

        [Fact]
        public void SetBoxDefSkinPath_WhenEffectiveSkinChanges_ShouldNotRaiseSkinChanged()
        {
            // Regression guard for the contract documented in
            // ResourceManager.SetBoxDefSkinPath: box.def skin switches evict
            // the cache (covered by the eviction tests above) but must NOT raise
            // SkinChanged, because box.def skins are per-song-set overrides, not
            // a global skin selection. Callers that need global reload
            // notification subscribe via SetSkinPath. If SetBoxDefSkinPath ever
            // raises SkinChanged, downstream subscribers (e.g. ConfigStage) would
            // treat a per-song override as a global skin switch and persist the
            // box.def path to the config database.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var skinChangedRaised = false;
            resourceManager.SkinChanged += (_, _) => skinChangedRaised = true;

            // Enable box.def usage so the subsequent SetBoxDefSkinPath actually
            // changes the effective skin (the eviction test above confirms this
            // combination changes the effective skin — without that, the
            // non-raise assertion would be vacuously true).
            resourceManager.SetUseBoxDefSkin(true);
            Assert.False(skinChangedRaised, "SetUseBoxDefSkin must not raise SkinChanged");

            var effectiveBefore = resourceManager.GetCurrentEffectiveSkinPath();

            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);

            Assert.False(skinChangedRaised,
                "SetBoxDefSkinPath must not raise SkinChanged even when the effective skin changes. " +
                "box.def skins are per-song-set overrides; global skin switch notification is SetSkinPath's responsibility.");

            // Confirm the effective skin actually changed so the non-raise
            // assertion above isn't vacuously true (a no-op switch wouldn't
            // raise SkinChanged in any reasonable implementation).
            var effectiveAfter = resourceManager.GetCurrentEffectiveSkinPath();
            Assert.NotEqual(effectiveBefore, effectiveAfter);
        }

        [Fact]
        public void SetUseBoxDefSkin_WhenEffectiveSkinChanges_ShouldNotRaiseSkinChanged()
        {
            // Companion to SetBoxDefSkinPath_WhenEffectiveSkinChanges_ShouldNotRaiseSkinChanged:
            // SetUseBoxDefSkin shares the same eviction-without-SkinChanged
            // contract (documented in ResourceManager.SetUseBoxDefSkin). Toggling
            // box.def usage on when a box.def path is already set changes the
            // effective skin but must not notify global-skin subscribers.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var skinChangedRaised = false;
            resourceManager.SkinChanged += (_, _) => skinChangedRaised = true;

            // Disable usage first so setting the box.def path doesn't change the
            // effective skin (the test helper defaults _useBoxDefSkin to true).
            resourceManager.SetUseBoxDefSkin(false);
            Assert.False(skinChangedRaised, "SetUseBoxDefSkin(false) must not raise SkinChanged");

            // Set the box.def path while usage is disabled (effective = custom).
            resourceManager.SetBoxDefSkinPath(_boxDefSkinRoot);
            Assert.False(skinChangedRaised, "SetBoxDefSkinPath must not raise SkinChanged");

            var effectiveBefore = resourceManager.GetCurrentEffectiveSkinPath();

            // Enabling box.def usage switches the effective skin from custom to
            // the box.def skin — but must not raise SkinChanged.
            resourceManager.SetUseBoxDefSkin(true);

            Assert.False(skinChangedRaised,
                "SetUseBoxDefSkin must not raise SkinChanged even when the effective skin changes. " +
                "box.def toggles are per-song-set; global skin switch notification is SetSkinPath's responsibility.");

            var effectiveAfter = resourceManager.GetCurrentEffectiveSkinPath();
            Assert.NotEqual(effectiveBefore, effectiveAfter);
        }

        [Fact]
        public void SetSkinPath_SkinChangedSubscriberCallingBackIntoResourceManager_ShouldNotDeadlock()
        {
            // Regression guard for the production ordering documented in
            // ResourceManager.SetSkinPath (cf4ac6f): SkinChanged must be raised
            // OUTSIDE _lockObject so subscribers that call back into
            // ResourceManager (e.g. querying GetCurrentEffectiveSkinPath,
            // CurrentTheme, or reloading textures) cannot deadlock. If the raise
            // ever moves back inside the lock, this test will hang and be killed
            // by xUnit's default test timeout.
            //
            // Companion to MockResourceManager.SetSkinPath's lock + raise-outside
            // pattern: the mock mirrors the ordering so tests using the mock can
            // also catch reentrancy regressions, but this test against the real
            // ResourceManager is the authoritative guard.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            string? callbackObservedPath = null;
            resourceManager.SkinChanged += (_, _) =>
            {
                // Call back into ResourceManager during the raise. This would
                // deadlock if the raise held _lockObject, because
                // GetCurrentEffectiveSkinPath reads fields that SetSkinPath
                // mutates under the lock (the real RM's GetCurrentEffectiveSkinPath
                // is intentionally lock-free, but a regressed SetSkinPath that
                // raised inside the lock would still block any callback that
                // touched the lock, e.g. CurrentTheme's slow path).
                callbackObservedPath = resourceManager.GetCurrentEffectiveSkinPath();
            };

            // Switch to a different skin so the raise is observable. SetSkinPath
            // raises SkinChanged unconditionally (the raise is not guarded by the
            // path-change check — only eviction is), so any path works.
            resourceManager.SetSkinPath(_boxDefSkinRoot);

            Assert.Equal(NormalizeDirectory(_boxDefSkinRoot), callbackObservedPath);
        }

        [Fact]
        public void InitializeDefaultSkinPath_WhenValidationFails_ShouldStillUseDefaultPathAndCreateStructure()
        {
            var nonExistentRoot = Path.Combine(_testDataPath, "MissingSystem");
            var resourceManager = CreateResourceManagerWithoutInitialization();
            SetPrivateField(resourceManager, "_currentSkinPath", string.Empty);
            SetPrivateField(resourceManager, "_fallbackSkinPath", string.Empty);
            SetPrivateField(resourceManager, "_cachedAppDataRoot", nonExistentRoot);

            InvokePrivateMethod(resourceManager, "InitializeDefaultSkinPath");

            var currentSkinPath = GetPrivateField<string>(resourceManager, "_currentSkinPath");
            var fallbackSkinPath = GetPrivateField<string>(resourceManager, "_fallbackSkinPath");
            var expectedSystemPath = Path.Combine(nonExistentRoot, "System");
            var normalizedExpectedPath = expectedSystemPath.Replace('\\', Path.DirectorySeparatorChar)
                                                            .Replace('/', Path.DirectorySeparatorChar);
            if (!normalizedExpectedPath.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                normalizedExpectedPath += Path.DirectorySeparatorChar;
            }

            Assert.Equal(normalizedExpectedPath, currentSkinPath);
            Assert.Equal(normalizedExpectedPath, fallbackSkinPath);

            // Verify directory structure was created
            Assert.True(Directory.Exists(expectedSystemPath), "System directory should be created");
            Assert.True(Directory.Exists(Path.Combine(expectedSystemPath, "Graphics")), "Graphics subdirectory should be created");
            Assert.True(Directory.Exists(Path.Combine(expectedSystemPath, "Fonts")), "Fonts subdirectory should be created");
        }

        [Fact]
        public void InitializeDefaultSkinPath_WhenValidationSucceeds_ShouldUseValidatedSystemPath()
        {
            var appDataRoot = Path.Combine(_testDataPath, "ValidDefaultRoot");
            var systemRoot = Path.Combine(appDataRoot, "System");
            var graphicsRoot = Path.Combine(systemRoot, "Graphics");
            var resourceManager = CreateResourceManagerWithoutInitialization();

            Directory.CreateDirectory(graphicsRoot);
            File.WriteAllText(Path.Combine(graphicsRoot, "1_background.jpg"), "background");
            SetPrivateField(resourceManager, "_currentSkinPath", string.Empty);
            SetPrivateField(resourceManager, "_fallbackSkinPath", string.Empty);
            SetPrivateField(resourceManager, "_cachedAppDataRoot", appDataRoot);

            InvokePrivateMethod(resourceManager, "InitializeDefaultSkinPath");

            var expectedPath = NormalizeDirectory(systemRoot);
            Assert.Equal(expectedPath, GetPrivateField<string>(resourceManager, "_currentSkinPath"));
            Assert.Equal(expectedPath, GetPrivateField<string>(resourceManager, "_fallbackSkinPath"));
        }

        [Fact]
        public void CreateDefaultSkinStructure_WhenDirectoryCreationThrows_ShouldSwallowException()
        {
            var appDataRoot = Path.Combine(_testDataPath, "BrokenDefaultRoot");
            var resourceManager = CreateResourceManagerWithoutInitialization();
            var systemFilePath = Path.Combine(appDataRoot, "System");

            Directory.CreateDirectory(appDataRoot);
            File.WriteAllText(systemFilePath, "not a directory");
            SetPrivateField(resourceManager, "_cachedAppDataRoot", appDataRoot);

            var exception = Record.Exception(() => InvokePrivateMethod(resourceManager, "CreateDefaultSkinStructure"));

            Assert.Null(exception);
            Assert.True(File.Exists(systemFilePath));
        }

        [Fact]
        public void TryLoadTexture_WhenFileMissing_ShouldReturnFalseWithFallback()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackTexture = CreateTextureMock();
            resourceManager.CreateFallbackTextureHandler = _ => fallbackTexture.Object;

            var loaded = resourceManager.TryLoadTexture("Graphics/missing.png", out var texture);

            Assert.False(loaded);
            Assert.Same(fallbackTexture.Object, texture);
        }

        [Fact]
        public void TryLoadTexture_WhenFileValid_ShouldReturnTrueWithTexture()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var loadedTexture = CreateTextureMock();

            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Graphics"));
            File.WriteAllText(Path.Combine(_customSkinRoot, "Graphics", "present.png"), "png");

            resourceManager.CreateTextureCoreHandler = (_, _, _) => loadedTexture.Object;

            var loaded = resourceManager.TryLoadTexture("Graphics/present.png", out var texture);

            Assert.True(loaded);
            Assert.Same(loadedTexture.Object, texture);
        }

        [Fact]
        public void TryLoadTexture_WhenDecodeThrows_ShouldReturnFalseWithFallback()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackTexture = CreateTextureMock();

            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Graphics"));
            File.WriteAllText(Path.Combine(_customSkinRoot, "Graphics", "corrupt.png"), "not a png");

            resourceManager.CreateTextureCoreHandler = (_, _, _) => throw new InvalidDataException("bad image");
            resourceManager.CreateFallbackTextureHandler = _ => fallbackTexture.Object;

            var loaded = resourceManager.TryLoadTexture("Graphics/corrupt.png", out var texture);

            Assert.False(loaded);
            Assert.Same(fallbackTexture.Object, texture);
        }

        [Fact]
        public void TryLoadTexture_WhenCached_ShouldReturnTrueWithoutEvent()
        {
            var resourceManager = CreateResourceManager(_customSkinRoot, _defaultSkinRoot);
            var textureCache = GetPrivateField<ConcurrentDictionary<string, ITexture>>(resourceManager, "_textureCache");
            var cachedTexture = CreateTextureMock();
            textureCache[NormalizeFilePathForTest("Graphics/cached.png") + "|False"] = cachedTexture.Object;

            ResourceLoadFailedEventArgs? eventArgs = null;
            resourceManager.ResourceLoadFailed += (_, args) => eventArgs = args;

            var loaded = resourceManager.TryLoadTexture("Graphics/cached.png", out var texture);

            Assert.True(loaded);
            Assert.Same(cachedTexture.Object, texture);
            Assert.Null(eventArgs);
        }

        [Fact]
        public void TryLoadTexture_WhenOtherPathFails_ShouldStillReturnTrue()
        {
            // A concurrent/embedded failure for a different path must not mark
            // this load failed — the detection matches the requested path.
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var loadedTexture = CreateTextureMock();
            var fallbackSound = CreateSoundMock();

            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Graphics"));
            File.WriteAllText(Path.Combine(_customSkinRoot, "Graphics", "present.png"), "png");

            resourceManager.CreateFallbackSoundHandler = _ => fallbackSound.Object;
            resourceManager.CreateTextureCoreHandler = (_, _, _) =>
            {
                // Raises ResourceLoadFailed for a different path mid-load.
                resourceManager.LoadSound("Sounds/definitely-missing.wav");
                return loadedTexture.Object;
            };

            var loaded = resourceManager.TryLoadTexture("Graphics/present.png", out var texture);

            Assert.True(loaded);
            Assert.Same(loadedTexture.Object, texture);
        }

        [Fact]
        public void TryLoadSound_WhenFileMissing_ShouldReturnFalseWithFallback()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackSound = CreateSoundMock();
            resourceManager.CreateFallbackSoundHandler = _ => fallbackSound.Object;

            var loaded = resourceManager.TryLoadSound("Sounds/missing.ogg", out var sound);

            Assert.False(loaded);
            Assert.Same(fallbackSound.Object, sound);
        }

        [Fact]
        public void TryLoadSound_WhenFileValid_ShouldReturnTrueWithSound()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var loadedSound = CreateSoundMock();

            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Sounds"));
            File.WriteAllText(Path.Combine(_customSkinRoot, "Sounds", "present.ogg"), "ogg");

            resourceManager.CreateSoundCoreHandler = (_, _) => loadedSound.Object;

            var loaded = resourceManager.TryLoadSound("Sounds/present.ogg", out var sound);

            Assert.True(loaded);
            Assert.Same(loadedSound.Object, sound);
        }

        [Fact]
        public void TryLoadSound_WhenDecodeThrows_ShouldReturnFalseWithFallback()
        {
            var resourceManager = CreateTestableResourceManager(_customSkinRoot, _defaultSkinRoot);
            var fallbackSound = CreateSoundMock();

            Directory.CreateDirectory(Path.Combine(_customSkinRoot, "Sounds"));
            File.WriteAllText(Path.Combine(_customSkinRoot, "Sounds", "corrupt.ogg"), "not audio");

            resourceManager.CreateSoundCoreHandler = (_, _) => throw new InvalidDataException("bad audio");
            resourceManager.CreateFallbackSoundHandler = _ => fallbackSound.Object;

            var loaded = resourceManager.TryLoadSound("Sounds/corrupt.ogg", out var sound);

            Assert.False(loaded);
            Assert.Same(fallbackSound.Object, sound);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_testDataPath))
                {
                    Directory.Delete(_testDataPath, true);
                }
            }
            catch
            {
                // Best-effort cleanup for temp test directories.
            }
        }

        private static ResourceManager CreateResourceManager(string? currentSkinPath = null, string? fallbackSkinPath = null)
        {
            var resourceManager = CreateResourceManagerWithoutInitialization();
            SetPrivateField(resourceManager, "_currentSkinPath", NormalizeDirectory(currentSkinPath ?? AppPaths.GetDefaultSystemSkinRoot()));
            SetPrivateField(resourceManager, "_fallbackSkinPath", NormalizeDirectory(fallbackSkinPath ?? currentSkinPath ?? AppPaths.GetDefaultSystemSkinRoot()));
            return resourceManager;
        }

        private static ResourceManager CreateResourceManagerWithoutInitialization()
        {
#pragma warning disable SYSLIB0050
            var resourceManager = (ResourceManager)FormatterServices.GetUninitializedObject(typeof(ResourceManager));
#pragma warning restore SYSLIB0050

            SetPrivateField(resourceManager, "_textureCache", new ConcurrentDictionary<string, ITexture>());
            SetPrivateField(resourceManager, "_fontCache", new ConcurrentDictionary<string, IFont>());
            SetPrivateField(resourceManager, "_soundCache", new ConcurrentDictionary<string, ISound>());
            SetPrivateField(resourceManager, "_lockObject", new object());
            SetPrivateField(resourceManager, "_cachedAppDataRoot", AppPaths.GetAppDataRoot());
            SetPrivateField(resourceManager, "_totalLoadTime", new Stopwatch());
            SetPrivateField(resourceManager, "_boxDefSkinPath", string.Empty);
            SetPrivateField(resourceManager, "_useBoxDefSkin", true);
            SetPrivateField(resourceManager, "_disposed", false);
            SetPrivateField(resourceManager, "_logger", NullLogger<ResourceManager>.Instance);
            // HPA-1019: the uninitialized object bypasses the constructor, so the
            // mode-aware factory must be seeded like the other constructor state.
            SetPrivateField(resourceManager, "_soundFactory", LiveGameSoundFactory.Default);

            return resourceManager;
        }

        private static TestableResourceManager CreateTestableResourceManager(string? currentSkinPath = null, string? fallbackSkinPath = null)
        {
#pragma warning disable SYSLIB0050
            var resourceManager = (TestableResourceManager)FormatterServices.GetUninitializedObject(typeof(TestableResourceManager));
            var graphicsDevice = (GraphicsDevice)FormatterServices.GetUninitializedObject(typeof(GraphicsDevice));
#pragma warning restore SYSLIB0050

            SetPrivateField(resourceManager, "_graphicsDevice", graphicsDevice);
            SetPrivateField(resourceManager, "_textureCache", new ConcurrentDictionary<string, ITexture>());
            SetPrivateField(resourceManager, "_fontCache", new ConcurrentDictionary<string, IFont>());
            SetPrivateField(resourceManager, "_soundCache", new ConcurrentDictionary<string, ISound>());
            SetPrivateField(resourceManager, "_lockObject", new object());
            SetPrivateField(resourceManager, "_cachedAppDataRoot", AppPaths.GetAppDataRoot());
            SetPrivateField(resourceManager, "_totalLoadTime", new Stopwatch());
            SetPrivateField(resourceManager, "_boxDefSkinPath", string.Empty);
            SetPrivateField(resourceManager, "_useBoxDefSkin", true);
            SetPrivateField(resourceManager, "_disposed", false);
            SetPrivateField(resourceManager, "_logger", NullLogger<ResourceManager>.Instance);
            // HPA-1019: seed the mode-aware factory bypassed by GetUninitializedObject.
            SetPrivateField(resourceManager, "_soundFactory", LiveGameSoundFactory.Default);
            SetPrivateField(resourceManager, "_currentSkinPath", NormalizeDirectory(currentSkinPath ?? AppPaths.GetDefaultSystemSkinRoot()));
            SetPrivateField(resourceManager, "_fallbackSkinPath", NormalizeDirectory(fallbackSkinPath ?? currentSkinPath ?? AppPaths.GetDefaultSystemSkinRoot()));
            return resourceManager;
        }

        private static Mock<ITexture> CreateTextureMock(int referenceCount = 1, long memoryUsage = 0)
        {
            var mock = new Mock<ITexture>();
            mock.SetupGet(x => x.ReferenceCount).Returns(referenceCount);
            mock.SetupGet(x => x.MemoryUsage).Returns(memoryUsage);
            mock.SetupGet(x => x.SourcePath).Returns("mock-texture");
            return mock;
        }

        private static Mock<IFont> CreateFontMock(int referenceCount = 1)
        {
            var mock = new Mock<IFont>();
            mock.SetupGet(x => x.ReferenceCount).Returns(referenceCount);
            mock.SetupGet(x => x.SourcePath).Returns("mock-font");
            return mock;
        }

        private static Mock<ISound> CreateSoundMock(int referenceCount = 1)
        {
            var mock = new Mock<ISound>();
            mock.SetupGet(x => x.ReferenceCount).Returns(referenceCount);
            mock.SetupGet(x => x.SourcePath).Returns("mock-sound");
            return mock;
        }

        private static void CreateSkinRoot(string rootPath)
        {
            Directory.CreateDirectory(Path.Combine(rootPath, "Graphics"));
            File.WriteAllText(Path.Combine(rootPath, "Graphics", "1_background.jpg"), "background");
        }

        private static string NormalizeDirectory(string path)
        {
            var fullPath = Path.GetFullPath(path);
            return fullPath.EndsWith(Path.DirectorySeparatorChar.ToString())
                ? fullPath
                : fullPath + Path.DirectorySeparatorChar;
        }

        /// <summary>
        /// Mirrors ResourceManager.NormalizeFilePath so tests can compute the
        /// exact cache key the production code will produce for a given path.
        /// Lowercases on Windows (case-insensitive FS), preserves case elsewhere.
        /// </summary>
        private static string NormalizeFilePathForTest(string path)
        {
            var normalized = path.Replace('\\', '/');
            return OperatingSystem.IsWindows()
                ? normalized.ToLowerInvariant()
                : normalized;
        }
    }
}
