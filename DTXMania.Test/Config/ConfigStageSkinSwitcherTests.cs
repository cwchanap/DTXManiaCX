using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.Utilities;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Moq;
using Xunit;

namespace DTXMania.Test.Config
{
    [Trait("Category", "Unit")]
    public class ConfigStageSkinSwitcherTests : IDisposable
    {
        private readonly string _tempBase;
        private readonly string _skinRoot;

        public ConfigStageSkinSwitcherTests()
        {
            _tempBase = Path.Combine(Path.GetTempPath(), "dtx-skinswitch-" + Guid.NewGuid().ToString("N"));
            // The writable skin root hosts the custom CXNeon skin, mirroring
            // app-data. The discovered "Default" is the bundled System root from
            // the test output, so the dropdown yields ["Default", "CXNeon"].
            _skinRoot = Path.Combine(_tempBase, "System");
            CreateSkin(_skinRoot);
            CreateSkin(Path.Combine(_skinRoot, "CXNeon"));
        }

        public void Dispose()
        {
            try { Directory.Delete(_tempBase, recursive: true); } catch { /* best effort */ }
        }

        private static void CreateSkin(string dir)
        {
            var graphics = Path.Combine(dir, "Graphics");
            Directory.CreateDirectory(graphics);
            // PathValidator.IsValidSkinPath requires Graphics/1_background.jpg OR 2_background.jpg.
            File.WriteAllBytes(Path.Combine(graphics, "1_background.jpg"), new byte[] { 0xFF });
        }

        private (ConfigStage Stage, ConfigManager ConfigManager, MockResourceManager ResourceManager, InputManager InputManager) CreateStage(
            MockResourceManager? resourceManager = null)
        {
            var configManager = new ConfigManager();
            configManager.Config.SystemSkinRoot = _skinRoot;
            var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
            resourceManager ??= new MockResourceManager();
            // Simulate the real ResourceManager's initialized state: the
            // effective skin path is the absolute default root, not the
            // relative "System/" placeholder the mock defaults to. That root is
            // the bundled System skin (the game output ships it, and a
            // referencing test project inherits it); the fixture's own System
            // root only hosts the custom CXNeon skin, mirroring app-data.
            // Without this, the fixture root looks like an external skin and
            // the dropdown mislabels the current skin.
            var defaultSkinRoot = SkinManager.ResolveBundledSystemSkinRootFromCandidates(
                AppPaths.GetBundledSystemSkinRootCandidates());
            Assert.NotNull(defaultSkinRoot);
            resourceManager.SetSkinPath(defaultSkinRoot);
            var game = ReflectionHelpers.CreateGame();
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.ResourceManager), resourceManager);
            return (new ConfigStage(game), configManager, resourceManager, inputManager);
        }

        private static IConfigItem GetSkinItem(ConfigStage stage)
        {
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            Assert.NotNull(categories);
            // SetupConfigItems builds the System category first; the Skin item must be in it.
            var systemItems = categories![0].Items;
            return systemItems.Single(i => i.Name == "Skin");
        }

        [Fact]
        public void SetupConfigItems_ShouldAddSkinDropdownToSystemCategory()
        {
            var (stage, _, _, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

                var item = GetSkinItem(stage);
                Assert.Equal("Skin: Default", item.GetDisplayText());
            }
        }

        [Fact]
        public void SkinDropdown_NextValue_ShouldSwitchSkinAndPersistSkinPath()
        {
            var (stage, configManager, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

                var item = GetSkinItem(stage);
                item.NextValue(); // "Default" -> "CXNeon" (Default sorts first in discovery)

                var effective = resourceManager.GetCurrentEffectiveSkinPath();
                Assert.Contains("CXNeon", effective);
                Assert.Equal(effective, configManager.Config.SkinPath);
                Assert.Equal("Skin: CXNeon", item.GetDisplayText());
            }
        }

        [Fact]
        public void SwitchSkin_WithUnknownName_ShouldNotPersistOrChangeSkin()
        {
            var (stage, configManager, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                var skinBefore = resourceManager.GetCurrentEffectiveSkinPath();
                var configBefore = configManager.Config.SkinPath;

                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "DoesNotExist");

                Assert.Equal(skinBefore, resourceManager.GetCurrentEffectiveSkinPath());
                Assert.Equal(configBefore, configManager.Config.SkinPath);
            }
        }

        [Fact]
        public void SkinDropdown_NextValue_WithFailedSwitch_ShouldResyncIndexAndRetryOnNextAttempt()
        {
            // Regression guard: DropdownConfigItem.NextValue advances the
            // private index BEFORE invoking the setValue callback (SwitchSkin).
            // When the switch fails (e.g. the target skin disappeared between
            // discovery and selection), the index is left on the rejected
            // option while GetCurrentSkinName still reports the old skin. The
            // next NextValue would then wrap from the wrong index and skip the
            // retry. SwitchSkin must resync the dropdown index on failure so
            // the next attempt re-tries the rejected entry once it is valid
            // again.
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                var item = GetSkinItem(stage);

                // Delete CXNeon so the first NextValue's switch fails validation.
                Directory.Delete(Path.Combine(_skinRoot, "CXNeon"), recursive: true);

                // First NextValue: dropdown advances to CXNeon, SwitchSkin
                // fails (skin no longer validates), index resyncs to Default.
                item.NextValue();
                Assert.Contains("System", resourceManager.GetCurrentEffectiveSkinPath());
                Assert.DoesNotContain("CXNeon", resourceManager.GetCurrentEffectiveSkinPath());
                Assert.Equal("Skin: Default", item.GetDisplayText());

                // Recreate CXNeon so the next attempt can succeed.
                CreateSkin(Path.Combine(_skinRoot, "CXNeon"));

                // Second NextValue: with the resync fix the index was pinned
                // back to Default, so this advances to CXNeon again and the
                // switch now succeeds. Without the fix the index was left on
                // CXNeon, so this wraps to Default and switches to Default
                // (already active) — CXNeon would be silently skipped.
                item.NextValue();
                Assert.Contains("CXNeon", resourceManager.GetCurrentEffectiveSkinPath());
                Assert.Equal("Skin: CXNeon", item.GetDisplayText());
            }
        }

        [Fact]
        public void SkinDropdown_DisplayText_ShouldTrackEffectiveSkin()
        {
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

                resourceManager.SetSkinPath(Path.Combine(_skinRoot, "CXNeon") + Path.DirectorySeparatorChar);

                Assert.Equal("Skin: CXNeon", GetSkinItem(stage).GetDisplayText());
            }
        }

        [Fact]
        public void SwitchSkin_WithNullSkinManager_ShouldReturnEarly()
        {
            // Without SetupConfigItems, _skinManager is null. SwitchSkin should no-op
            // rather than NRE.
            var (stage, configManager, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                var skinBefore = resourceManager.GetCurrentEffectiveSkinPath();
                var configBefore = configManager.Config.SkinPath;

                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "CXNeon");

                Assert.Equal(skinBefore, resourceManager.GetCurrentEffectiveSkinPath());
                Assert.Equal(configBefore, configManager.Config.SkinPath);
            }
        }

        [Fact]
        public void SetupConfigItems_WithoutResourceManager_ShouldOmitSkinItem()
        {
            // When the game has no ResourceManager (headless reflection path), the
            // Skin dropdown is skipped entirely — the skinItem != null false branch.
            var configManager = new ConfigManager();
            configManager.Config.SystemSkinRoot = _skinRoot;
            var inputManager = new InputManager(configManager, new TestMidiDeviceBackend());
            var game = ReflectionHelpers.CreateGame();
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), configManager);
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.InputManager), inputManager);
            // ResourceManager deliberately NOT set — stays null

            var stage = new ConfigStage(game);
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

                var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
                Assert.NotNull(categories);
                var systemItems = categories![0].Items;
                Assert.DoesNotContain(systemItems, i => i.Name == "Skin");
            }
        }

        [Fact]
        public void SwitchSkin_WithResourceManagerSet_ShouldLiveReloadTextures()
        {
            // Setting the private _resourceManager field simulates InitializeGraphics having
            // run, so SwitchSkin takes the live-reload branch (ReleaseTextures + LoadSkinTextures).
            var (stage, configManager, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                // Simulate InitializeGraphics having set the resource manager field.
                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager);

                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "CXNeon");

                // Skin was switched and persisted...
                Assert.Contains("CXNeon", resourceManager.GetCurrentEffectiveSkinPath());
                Assert.Contains("CXNeon", configManager.Config.SkinPath);
                // ...and the live-reload branch ran without throwing (textures stay null
                // because MockResourceManager returns null for missing graphics device).
                Assert.Null(ReflectionHelpers.GetPrivateField<ITexture?>(stage, "_backgroundTexture"));
            }
        }

        [Fact]
        public void SwitchSkin_ShouldRouteThroughResourceManagerSetSkinPathBeforeSkinChangedFires()
        {
            // Load-bearing invariant: ConfigStage.SwitchSkin must route through
            // ResourceManager.SetSkinPath (which evicts the skin-dependent cache
            // and raises SkinChanged) BEFORE its own ReleaseTextures/LoadSkinTextures
            // reload. If the ordering ever breaks — e.g. LoadSkinTextures runs before
            // SetSkinPath — the stage would reload from the OLD skin's paths while the
            // cache still holds stale entries, silently shipping the wrong art.
            //
            // The eviction itself is unit-tested at the ResourceManager level
            // (SetSkinPath_WhenSkinChanges_ShouldEvictCacheBeforeRaisingSkinChanged).
            // This test guards the integration contract: by the time SkinChanged fires
            // (synchronously, inside SetSkinPath), the effective skin path must already
            // be the NEW skin — proving SetSkinPath ran to completion before any
            // SkinChanged subscriber (including ConfigStage's own reload) can act.
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager);

                string? effectivePathAtSkinChanged = null;
                resourceManager.SkinChanged += (_, args) =>
                {
                    effectivePathAtSkinChanged = resourceManager.GetCurrentEffectiveSkinPath();
                };

                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "CXNeon");

                // The handler ran (SetSkinPath was reached) and at that moment the
                // effective path was already CXNeon — SetSkinPath completed before
                // SkinChanged was raised, so a synchronous reload resolves new-skin paths.
                Assert.NotNull(effectivePathAtSkinChanged);
                Assert.Contains("CXNeon", effectivePathAtSkinChanged);
            }
        }

        [Fact]
        public void GetCurrentSkinName_WithUnresolvablePath_ShouldReturnDefault()
        {
            // When GetSkinName returns empty (e.g. a bare separator path), GetCurrentSkinName
            // falls back to "Default".
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                // A path of just a separator yields no segments → GetSkinName returns "".
                resourceManager.SetSkinPath(Path.DirectorySeparatorChar.ToString());

                var name = ReflectionHelpers.InvokePrivateMethod<string>(stage, "GetCurrentSkinName");
                Assert.Equal("Default", name);
            }
        }

        [Fact]
        public void TryGetDisambiguatedSkinName_WithCaseDistinctPaths_ShouldNotConflateOnCaseSensitivePlatforms()
        {
            // On case-sensitive platforms (non-Windows), two skins named "Neon"
            // and "neon" are distinct. TryGetDisambiguatedSkinName must use
            // AppPaths.SkinPathComparison (Ordinal on non-Windows) so the
            // lowercase path resolves to the lowercase label, not the
            // uppercase one. The old OrdinalIgnoreCase comparison conflated
            // them, making the dropdown show the wrong label and initialize
            // at the wrong index.
            //
            // This test sets _skinOptions directly (bypassing filesystem
            // discovery) so it runs on any platform — including macOS with a
            // case-insensitive APFS volume where two case-distinct directories
            // cannot coexist.
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                var neonUpper = Path.Combine(_skinRoot, "Neon") + Path.DirectorySeparatorChar;
                var neonLower = Path.Combine(_skinRoot, "neon") + Path.DirectorySeparatorChar;

                // Create the lowercase skin so ValidateSkinPath passes and
                // GetCurrentSkinName reaches TryGetDisambiguatedSkinName
                // instead of short-circuiting to "Default". On a
                // case-insensitive FS this also satisfies the uppercase path.
                CreateSkin(Path.Combine(_skinRoot, "neon"));

                var options = new List<SkinManager.SkinOption>
                {
                    new SkinManager.SkinOption(neonUpper, "Neon"),
                    new SkinManager.SkinOption(neonLower, "neon"),
                };
                ReflectionHelpers.SetPrivateField(stage, "_skinOptions", options);

                // Set the effective skin to the lowercase path.
                resourceManager.SetSkinPath(neonLower);

                // On non-Windows (Ordinal comparison), the lowercase path must
                // resolve to the "neon" label, not "Neon". On Windows
                // (OrdinalIgnoreCase), both paths are equivalent so either
                // label is acceptable — but the test still verifies the
                // comparison doesn't throw or misbehave.
                var name = ReflectionHelpers.InvokePrivateMethod<string>(stage, "GetCurrentSkinName");

                if (!OperatingSystem.IsWindows())
                {
                    Assert.Equal("neon", name);
                }
                else
                {
                    // On Windows, case-insensitive comparison means either
                    // label can match. Just verify it's one of them.
                    Assert.True(name == "Neon" || name == "neon",
                        $"Expected 'Neon' or 'neon', got '{name}'");
                }
            }
        }

        [Fact]
        public void OnDeactivate_AfterSetupConfigItems_ShouldDisposeSkinManager()
        {
            // OnDeactivate must dispose the SkinManager created by SetupConfigItems.
            var (stage, _, _, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                Assert.NotNull(ReflectionHelpers.GetPrivateField<SkinManager>(stage, "_skinManager"));

                ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");

                Assert.Null(ReflectionHelpers.GetPrivateField<SkinManager>(stage, "_skinManager"));
            }
        }

        [Fact]
        public void SwitchSkin_WithExternalSkin_ShouldBeReSelectableAfterSwitchingAway()
        {
            // When the active skin lives outside the discovered system skins (e.g. a
            // dev-preview checkout), SetupConfigItems inserts its leaf name into the
            // dropdown. Switching to a system skin and back must re-select the external
            // skin by its captured path, since SwitchToSystemSkin only resolves names
            // from the discovered system set.
            var externalSkinDir = Path.Combine(_tempBase, "ExternalSkins", "DevPreview");
            CreateSkin(externalSkinDir);
            var externalSkinPath = externalSkinDir + Path.DirectorySeparatorChar;

            var (stage, configManager, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                // Start on the external skin so SetupConfigItems treats it as current.
                resourceManager.SetSkinPath(externalSkinPath);
                configManager.Config.SkinPath = externalSkinPath;

                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

                // The external skin name must appear in the dropdown options.
                var item = GetSkinItem(stage);
                Assert.Contains("DevPreview", item.GetDisplayText());

                // Switch away to the discovered "Default" system skin.
                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "Default");
                Assert.Contains("System", resourceManager.GetCurrentEffectiveSkinPath());
                Assert.DoesNotContain("DevPreview", resourceManager.GetCurrentEffectiveSkinPath());

                // Switch back to the external skin by name — must resolve via the
                // captured path, not the discovered system set.
                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "DevPreview");
                var effective = resourceManager.GetCurrentEffectiveSkinPath();
                Assert.Contains("DevPreview", effective);
                Assert.Equal(effective, configManager.Config.SkinPath);
            }
        }

        [Fact]
        public void SetupConfigItems_WithExternalSkinCollidingOnExternalSuffix_ShouldProduceUniqueLabel()
        {
            // Regression: when an external skin is named "Foo" and the discovered
            // system skins include both "Foo" (which triggers the " (external)"
            // suffix) and "Foo (external)" (which collides with that suffix), the
            // old logic produced two dropdown entries both labeled "Foo (external)".
            // SwitchSkin routes every label matching _externalSkinLabel to the
            // external path, so the system skin "Foo (external)" was unreachable.
            // The external label must be disambiguated against ALL existing
            // labels, not just the bare colliding name.
            var externalSkinDir = Path.Combine(_tempBase, "ExternalSkins", "Foo");
            CreateSkin(externalSkinDir);
            var externalSkinPath = externalSkinDir + Path.DirectorySeparatorChar;
            // System skin named "Foo" (triggers the suffix) and a second system
            // skin literally named "Foo (external)" (collides with the suffix).
            CreateSkin(Path.Combine(_skinRoot, "Foo"));
            CreateSkin(Path.Combine(_skinRoot, "Foo (external)"));

            var (stage, configManager, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                // Start on the external "Foo" skin so SetupConfigItems treats it
                // as current and inserts an external entry.
                resourceManager.SetSkinPath(externalSkinPath);
                configManager.Config.SkinPath = externalSkinPath;

                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

                var item = GetSkinItem(stage) as DropdownConfigItem;
                Assert.NotNull(item);
                var options = ReflectionHelpers.GetPrivateField<string[]>(item, "_availableValues");

                // No duplicate labels allowed.
                var distinctCount = options.Select(o => o).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                Assert.Equal(options.Length, distinctCount);

                // The external entry must be disambiguated beyond "Foo (external)"
                // (which is the system skin's label) — expect "Foo (external) 2".
                Assert.Contains("Foo (external) 2", options);
                Assert.Contains("Foo (external)", options);

                // The system skin "Foo (external)" must remain reachable: its
                // label does NOT match _externalSkinLabel, so SwitchSkin falls
                // through to SwitchToSystemSkin.
                var externalLabel = ReflectionHelpers.GetPrivateField<string?>(stage, "_externalSkinLabel");
                Assert.Equal("Foo (external) 2", externalLabel);

                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "Foo (external)");
                var effective = resourceManager.GetCurrentEffectiveSkinPath();
                Assert.Contains("Foo (external)", effective);
                Assert.DoesNotContain("ExternalSkins", effective);
            }
        }

        [Fact]
        public void SetupConfigItems_WithInvalidCurrentSkinPath_ShouldNotRegisterExternalEntry()
        {
            // When the current skin path is invalid (e.g. an app-data System
            // directory that exists but lacks the validation files, while the
            // bundled System root is valid and discovered as "Default"), the
            // dropdown must NOT register the invalid path as an external
            // "System" entry. Such an entry would be unselectable —
            // SwitchToSkinPath validates on disk and rejects it — leaving the
            // player with a broken option. The effective skin is the bundled
            // fallback, so the display should read "Default".
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                // An invalid skin directory: exists on disk but has no
                // Graphics/1_background.jpg, so PathValidator rejects it.
                var invalidPath = Path.Combine(_tempBase, "InvalidSystem");
                Directory.CreateDirectory(invalidPath);
                resourceManager.SetSkinPath(invalidPath + Path.DirectorySeparatorChar);

                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");

                // No external entry should be captured for the invalid path.
                var externalPath = ReflectionHelpers.GetPrivateField<string?>(stage, "_externalSkinPath");
                Assert.Null(externalPath);

                // The displayed skin name should fall back to "Default"
                // because the current path is invalid and the effective skin
                // is the discovered default.
                Assert.Equal("Skin: Default", GetSkinItem(stage).GetDisplayText());
            }
        }

        // HPA-736: SwitchSkin's live-reload branch must reselect the themed
        // body faces from the NEW skin's theme — the baked-font cache is
        // global (not skin-evicted), so each role is a fresh LoadFont
        // reference balanced by ReleaseThemedFonts. These tests drive the
        // real private SwitchSkin path (SetupConfigItems + _resourceManager
        // set), not just the LoadThemedFonts helper.

        private static Mock<IFont> ThemedBodyFont()
        {
            var font = new Mock<IFont>();
            font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            return font;
        }

        private static void SeedFontCache(
            MockResourceManager resourceManager, string cacheKey, IFont font)
        {
            // MockResourceManager.LoadFont serves pre-seeded entries from its
            // private _fontCache using "{path}|{size}|{style}" keys; production
            // code never populates it, so tests inject faces directly.
            var fontCache = ReflectionHelpers.GetPrivateField<CacheManager<string, IFont>>(
                resourceManager, "_fontCache");
            fontCache.Add(cacheKey, font);
        }

        [Fact]
        public void SwitchSkin_WhenNewThemeHasNoFontRoles_ShouldReleaseThemedFaces()
        {
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager);

                // Faces acquired under the previous skin's theme.
                var oldBody = ThemedBodyFont();
                var oldBold = ThemedBodyFont();
                ReflectionHelpers.SetPrivateField(stage, "_bodyFont", oldBody.Object);
                ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", oldBold.Object);

                // The fixture CXNeon skin ships no Theme.ini, so SetSkinPath
                // resets CurrentTheme to Empty before LoadThemedFonts runs.
                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "CXNeon");

                oldBody.Verify(f => f.RemoveReference(), Times.Once);
                oldBold.Verify(f => f.RemoveReference(), Times.Once);
                Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
                Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyBoldFont"));
            }
        }

        [Fact]
        public void SwitchSkin_WhenNewThemeConfiguresFontRoles_ShouldAcquireFaces()
        {
            var (stage, _, resourceManager, inputManager) = CreateStage();
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager);

                var oldBody = ThemedBodyFont();
                ReflectionHelpers.SetPrivateField(stage, "_bodyFont", oldBody.Object);
                ReflectionHelpers.SetPrivateField(stage, "_bodyBoldFont", null);

                // SetSkinPath resets CurrentTheme to Empty synchronously; the
                // real ResourceManager lazily reloads Theme.ini for the new
                // skin afterwards. Mirror that by swapping in the new skin's
                // theme from the SkinChanged handler, before SwitchSkin's
                // LoadThemedFonts call.
                resourceManager.SkinChanged += (_, _) =>
                    resourceManager.CurrentTheme = SkinTheme.Parse(new[]
                    {
                        "Config.FontFamily=ShareTechMono",
                        "Config.FontSize=14",
                        "Config.BoldFontFamily=ShareTechMono",
                        "Config.BoldFontSize=15"
                    });

                var bodyFont = ThemedBodyFont();
                var boldFont = ThemedBodyFont();
                SeedFontCache(resourceManager, "ShareTechMono|14|Regular", bodyFont.Object);
                SeedFontCache(resourceManager, "ShareTechMono|15|Bold", boldFont.Object);

                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "CXNeon");

                oldBody.Verify(f => f.RemoveReference(), Times.Once);
                Assert.Same(bodyFont.Object,
                    ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyFont"));
                Assert.Same(boldFont.Object,
                    ReflectionHelpers.GetPrivateField<IFont>(stage, "_bodyBoldFont"));
            }
        }

        // HPA-736 fix round 3: the lifecycle test needs a fixture that models
        // production ResourceManager.LoadFont reference semantics — every
        // acquisition owns exactly one reference (AddReference on cache hits
        // AND first loads), the cache key is requested path + resolved baked
        // asset + resolved style, and roles whose requests resolve to the same
        // baked asset share one counted font object. MockResourceManager's
        // "{path}|{size}|{style}" cache does none of that, so this fixture
        // re-implements LoadFont on top of it.

        private sealed class FontReferenceLedger
        {
            public int Acquisitions;
            public int Releases;
            public readonly List<ReferenceCountingFont> Fonts = new();
        }

        private sealed class ReferenceCountingFont : IFont
        {
            private readonly FontReferenceLedger _ledger;
            private int _referenceCount;

            public ReferenceCountingFont(FontReferenceLedger ledger, string sourcePath, int size, FontStyle style)
            {
                _ledger = ledger;
                SourcePath = sourcePath;
                Size = size;
                Style = style;
            }

            public SpriteFont? SpriteFont => null;
            public string SourcePath { get; }
            public int Size { get; }
            public FontStyle Style { get; }
            public bool IsDisposed { get; private set; }
            public int ReferenceCount => _referenceCount;
            public float LineSpacing => 0f;
            public char DefaultCharacter { get; set; } = '?';
            public bool IsDefaultFontFallback => false;

            public bool SupportsCharacter(char character) => !IsDisposed;

            public void AddReference()
            {
                if (IsDisposed)
                    throw new ObjectDisposedException(nameof(ReferenceCountingFont));
                Interlocked.Increment(ref _referenceCount);
                _ledger.Acquisitions++;
            }

            public void RemoveReference()
            {
                var count = Interlocked.Decrement(ref _referenceCount);
                _ledger.Releases++;
                if (count <= 0)
                    Dispose();
            }

            public Vector2 MeasureString(string text) => Vector2.Zero;
            public Vector2 MeasureStringWrapped(string text, float maxWidth) => Vector2.Zero;
            public Rectangle[] GetCharacterBounds(string text) => Array.Empty<Rectangle>();

            public void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, Color color) { }
            public void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, Color color,
                float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
            { }
            public void DrawStringWithOutline(SpriteBatch spriteBatch, string text, Vector2 position,
                Color textColor, Color outlineColor, int outlineThickness = 1)
            { }
            public void DrawStringWithGradient(SpriteBatch spriteBatch, string text, Vector2 position,
                Color topColor, Color bottomColor)
            { }
            public void DrawStringWithShadow(SpriteBatch spriteBatch, string text, Vector2 position,
                Color textColor, Color shadowColor, Vector2 shadowOffset)
            { }
            public void DrawStringWrapped(SpriteBatch spriteBatch, string text, Rectangle bounds,
                Color color, TextAlignment alignment = TextAlignment.Left)
            { }

            public ITexture? CreateTextTexture(GraphicsDevice graphicsDevice, string text, Color color) => null;
            public ITexture? CreateTextTexture(GraphicsDevice graphicsDevice, string text, TextRenderOptions options) => null;
            public Vector2 GetKerning(char first, char second) => Vector2.Zero;

            public void Dispose() => IsDisposed = true;
        }

        private sealed class ReferenceCountingResourceManager : MockResourceManager, IResourceManager
        {
            private readonly Dictionary<string, ReferenceCountingFont> _fontsByKey = new(StringComparer.Ordinal);
            private readonly FontReferenceLedger _ledger = new();

            public FontReferenceLedger Ledger => _ledger;

            public new IFont? LoadFont(string path, int size) => LoadFont(path, size, FontStyle.Regular);

            // Re-declared IResourceManager so interface dispatch (which is what
            // ConfigStage calls through) reaches these counting implementations
            // instead of the base mock's cache.
            public new IFont? LoadFont(string path, int size, FontStyle style)
            {
                var cacheKey = CacheKeyFor(path, size, style, out var normalizedPath);
                if (cacheKey == null)
                    return null;

                if (_fontsByKey.TryGetValue(cacheKey, out var cached))
                {
                    if (!cached.IsDisposed)
                    {
                        // Production calls AddReference on every cache hit.
                        cached.AddReference();
                        return cached;
                    }
                    // A zero-ref font is disposed; production evicts it and
                    // reloads rather than handing out a dead object.
                    _fontsByKey.Remove(cacheKey);
                }

                var font = new ReferenceCountingFont(_ledger, normalizedPath!, size, style);
                font.AddReference(); // a successful first load owns one reference
                _fontsByKey[cacheKey] = font;
                _ledger.Fonts.Add(font);
                return font;
            }

            /// <summary>Live reference count for the font a request resolves to (0 when absent/disposed).</summary>
            public int LiveReferences(string path, int size, FontStyle style) =>
                _fontsByKey.TryGetValue(CacheKeyFor(path, size, style, out _)!, out var font)
                    ? font.ReferenceCount
                    : 0;

            /// <summary>The cached font WITHOUT acquiring a reference — inspection only.</summary>
            public IFont? PeekFont(string path, int size, FontStyle style) =>
                _fontsByKey.TryGetValue(CacheKeyFor(path, size, style, out _)!, out var font) && !font.IsDisposed
                    ? font
                    : null;

            // Mirrors ResourceManager.LoadFont's key: normalized requested path +
            // resolved baked asset + resolved style (ManagedFont.GetBestSpriteFontAssetName
            // is the same resolver production uses, so ShareTechMono Bold requests
            // that downgrade to the Regular asset land on the shared entry).
            private static string? CacheKeyFor(string path, int size, FontStyle style, out string? normalizedPath)
            {
                normalizedPath = null;
                if (string.IsNullOrEmpty(path))
                    return null;
                normalizedPath = path.Replace('\\', '/');
                if (OperatingSystem.IsWindows())
                    normalizedPath = normalizedPath.ToLowerInvariant();
                var (resolvedAsset, resolvedStyle, _) =
                    ManagedFont.GetBestSpriteFontAssetName(normalizedPath, size, style);
                return $"{normalizedPath}|{resolvedAsset}|{resolvedStyle}";
            }
        }

        [Fact]
        public void SwitchSkin_ThemedToThemeLessToThemed_ShouldBalanceAllFourFontRolesThroughDeactivation()
        {
            var resourceManager = new ReferenceCountingResourceManager();
            var (stage, _, _, inputManager) = CreateStage(resourceManager);
            using (inputManager)
            {
                ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
                ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager);

                // Phase themes mirror real skin Theme.ini values:
                //  - CX Neon phase 1: ShareTechMono body pair at 14 — the Bold
                //    request has no Bold baked variant, so GetBestSpriteFontAssetName
                //    downgrades it to the SAME "ShareTechMono-14" Regular asset:
                //    the two body roles share one counted font (refs=2).
                //  - Default phase: theme-less — only the serif pair stays.
                //  - CX Neon phase 2: NotoSerifJP body pair at 14 — body regular
                //    and bold resolve to the same baked assets as the serif
                //    roles, so each serif font is shared by two slots (refs=2).
                var shareTechTheme = SkinTheme.Parse(new[]
                {
                    "Config.FontFamily=ShareTechMono",
                    "Config.FontSize=14",
                    "Config.BoldFontFamily=ShareTechMono",
                    "Config.BoldFontSize=14"
                });
                var notoBodyTheme = SkinTheme.Parse(new[]
                {
                    "Config.FontFamily=NotoSerifJP",
                    "Config.FontSize=14",
                    "Config.BoldFontFamily=NotoSerifJP",
                    "Config.BoldFontSize=14"
                });
                var themedPhase = 0;
                var cxNeonPath = Path.Combine(_skinRoot, "CXNeon");
                resourceManager.SkinChanged += (_, e) =>
                    resourceManager.CurrentTheme =
                        e.NewSkinPath.StartsWith(cxNeonPath, StringComparison.OrdinalIgnoreCase)
                            ? (themedPhase++ == 0 ? shareTechTheme : notoBodyTheme)
                            : SkinTheme.Empty;

                IFont? Field(string name) => ReflectionHelpers.GetPrivateField<IFont>(stage, name);

                // Phase 1 — themed (CX Neon): four acquisitions; the body pair
                // shares one ShareTechMono-14 font, the serif pair is two fonts.
                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "CXNeon");
                Assert.Equal(4, resourceManager.Ledger.Acquisitions);
                Assert.Equal(0, resourceManager.Ledger.Releases);
                Assert.Equal(1, resourceManager.LiveReferences("NotoSerifJP", 14, FontStyle.Regular));
                Assert.Equal(1, resourceManager.LiveReferences("NotoSerifJP", 14, FontStyle.Bold));
                Assert.Equal(2, resourceManager.LiveReferences("ShareTechMono", 14, FontStyle.Regular));
                // The Bold body request resolved to the Regular asset — same key.
                Assert.Equal(2, resourceManager.LiveReferences("ShareTechMono", 14, FontStyle.Bold));
                Assert.NotNull(Field("_font"));
                Assert.NotNull(Field("_boldFont"));
                Assert.Same(Field("_bodyFont"), Field("_bodyBoldFont"));

                // Phase 2 — theme-less (Default): all four slots release, then
                // the serif pair re-acquires its own slots (the CJK floor never
                // goes away) while the body roles stay empty. The ShareTechMono
                // font hits zero refs and is disposed.
                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "Default");
                Assert.Equal(6, resourceManager.Ledger.Acquisitions);
                Assert.Equal(4, resourceManager.Ledger.Releases);
                Assert.Equal(0, resourceManager.LiveReferences("ShareTechMono", 14, FontStyle.Regular));
                Assert.Equal(1, resourceManager.LiveReferences("NotoSerifJP", 14, FontStyle.Regular));
                Assert.Equal(1, resourceManager.LiveReferences("NotoSerifJP", 14, FontStyle.Bold));
                Assert.NotNull(Field("_font"));
                Assert.NotNull(Field("_boldFont"));
                Assert.Null(Field("_bodyFont"));
                Assert.Null(Field("_bodyBoldFont"));

                // Phase 3 — themed again (CX Neon, NotoSerifJP body): the serif
                // slots release before all four re-acquire; body regular/bold
                // now resolve to the SAME baked assets as the serif roles, so
                // _font/_bodyFont and _boldFont/_bodyBoldFont are the same
                // counted objects (refs=2 each).
                ReflectionHelpers.InvokePrivateMethod(stage, "SwitchSkin", "CXNeon");
                Assert.Equal(10, resourceManager.Ledger.Acquisitions);
                Assert.Equal(6, resourceManager.Ledger.Releases);
                Assert.Equal(2, resourceManager.LiveReferences("NotoSerifJP", 14, FontStyle.Regular));
                Assert.Equal(2, resourceManager.LiveReferences("NotoSerifJP", 14, FontStyle.Bold));
                Assert.Same(Field("_font"), Field("_bodyFont"));
                Assert.Same(Field("_boldFont"), Field("_bodyBoldFont"));

                // Phase 4 — deactivation: ReleaseThemedFonts must balance every
                // acquisition exactly once. Every font the fixture ever created
                // ends disposed at zero references, and total releases equal
                // total acquisitions.
                ReflectionHelpers.InvokePrivateMethod(stage, "OnDeactivate");
                Assert.Equal(resourceManager.Ledger.Acquisitions, resourceManager.Ledger.Releases);
                Assert.All(resourceManager.Ledger.Fonts, f =>
                {
                    Assert.True(f.IsDisposed, $"Font {f.SourcePath}/{f.Style} was not disposed");
                    Assert.Equal(0, f.ReferenceCount);
                });
                Assert.All(new[] { "_font", "_boldFont", "_bodyFont", "_bodyBoldFont" },
                    name => Assert.Null(Field(name)));
            }
        }
    }
}
