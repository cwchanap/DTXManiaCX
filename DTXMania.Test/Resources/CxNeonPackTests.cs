using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Resources
{
    /// <summary>
    /// Release-readiness gate for the original CX Neon pack, which lives at the
    /// repository root System/ directory and ships as the base skin. Every
    /// runtime texture and sound must be present: a missing file would render
    /// as a white box (textures) or fall back to silent audio (sounds) with no
    /// further fallback, so absence is always a failure (no self-skip).
    /// </summary>
    [Trait("Category", "Resources")]
    public class CxNeonPackTests
    {
        [Fact]
        public void CxNeonTheme_SelectedMenuText_ShouldUseReadableLightColor()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.Equal(Color.White, ConfigStage.ResolveSelectedMenuTextColor(theme));
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonSongSelectLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(SongSelectionNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonStartupLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(StartupNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void StartupNeonLayout_ShouldBeClassicUnlessTheThemeAsksForNeon()
        {
            Assert.False(StartupNeonLayout.UsesNeonLayout(SkinTheme.Empty));
            Assert.False(StartupNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Transition.Layout=neon" })));
            Assert.False(StartupNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Startup.Layout=classic" })));
            Assert.True(StartupNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Startup.Layout= NEON " })));
        }

        [Theory]
        [InlineData(TexturePath.NeonStartupRing)]
        [InlineData(TexturePath.NeonStartupDial)]
        [InlineData(TexturePath.NeonStartupWordmark)]
        public void CxNeonPack_ShouldShipEveryNeonStartupTexture(string rel)
        {
            var file = Path.Combine(FindRepoRoot(), "System", rel.Replace('/', Path.DirectorySeparatorChar));

            Assert.True(File.Exists(file), $"Missing CX Neon startup texture: {rel}");
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonSongTransitionLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(SongTransitionNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void SongTransitionNeonLayout_ShouldBeClassicUnlessTheThemeAsksForNeon()
        {
            Assert.False(SongTransitionNeonLayout.UsesNeonLayout(SkinTheme.Empty));
            Assert.False(SongTransitionNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Transition.TitleMaxWidth=430" })));
            Assert.False(SongTransitionNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Transition.Layout=unknown" })));
            Assert.False(SongTransitionNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Transition.Layout=classic" })));
            Assert.True(SongTransitionNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Transition.Layout= NEON " })));
        }

        public static IEnumerable<object[]> NeonLoadingTextures => new[]
        {
            new object[] { TexturePath.NeonTransitionSplit },
            new object[] { TexturePath.NeonTransitionDisk },
            new object[] { TexturePath.NeonTransitionJacketFrame },
            new object[] { TexturePath.NeonTransitionChip },
            new object[] { TexturePath.NeonTransitionChipShade },
            new object[] { TexturePath.NeonTransitionProgressTrack },
            new object[] { TexturePath.NeonTransitionProgressFill },
            new object[] { TexturePath.NeonTransitionProgressStripes }
        };

        [Theory]
        [MemberData(nameof(NeonLoadingTextures))]
        public void CxNeonPack_ShouldShipEveryNewNeonLoadingTexture(string rel)
        {
            var repoRoot = FindRepoRoot();
            var packRoot = Path.Combine(repoRoot, "System");

            Assert.Contains(rel, TexturePath.GetAllTexturePaths());
            Assert.True(File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))),
                $"Missing CX Neon loading texture: {rel}");

            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(repoRoot, "tools", "skingen", "manifest.json")));
            Assert.True(doc.RootElement.GetProperty("assets").TryGetProperty(rel, out _),
                $"CX Neon loading texture is absent from manifest.json: {rel}");
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonTitleLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(TitleNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void TitleNeonLayout_ShouldBeClassicUnlessTheThemeAsksForNeon()
        {
            Assert.False(TitleNeonLayout.UsesNeonLayout(SkinTheme.Empty));
            Assert.False(TitleNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Arcade.Artwork=true" })));
            Assert.False(TitleNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Title.Layout=unknown" })));
            Assert.False(TitleNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Title.Layout=classic" })));
            Assert.True(TitleNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Title.Layout= NEON " })));
        }

        [Theory]
        [InlineData(TexturePath.NeonTitleRow)]
        [InlineData(TexturePath.NeonTitleRowFocused)]
        [InlineData(TexturePath.NeonTitlePower)]
        [InlineData(TexturePath.NeonTitleFooter)]
        public void CxNeonPack_ShouldShipEveryNewNeonTitleTexture(string rel)
        {
            var repoRoot = FindRepoRoot();
            var packRoot = Path.Combine(repoRoot, "System");

            Assert.Contains(rel, TexturePath.GetAllTexturePaths());
            Assert.True(File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))),
                $"Missing CX Neon title texture: {rel}");

            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(repoRoot, "tools", "skingen", "manifest.json")));
            Assert.True(doc.RootElement.GetProperty("assets").TryGetProperty(rel, out _),
                $"CX Neon title texture is absent from manifest.json: {rel}");
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonConfigLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(ConfigNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void ConfigNeonLayout_ShouldBeClassicUnlessTheThemeAsksForNeon()
        {
            Assert.False(ConfigNeonLayout.UsesNeonLayout(SkinTheme.Empty));
            Assert.False(ConfigNeonLayout.UsesNeonLayout(SkinTheme.Parse(new[] { "Config.FontSize=14" })));
            Assert.False(ConfigNeonLayout.UsesNeonLayout(SkinTheme.Parse(new[] { "Config.Layout=unknown" })));
            Assert.False(ConfigNeonLayout.UsesNeonLayout(SkinTheme.Parse(new[] { "Config.Layout=classic" })));
            Assert.True(ConfigNeonLayout.UsesNeonLayout(SkinTheme.Parse(new[] { "Config.Layout= NEON " })));
        }

        public static IEnumerable<object[]> NeonConfigTextures => new[]
        {
            new object[] { TexturePath.NeonConfigHeader },
            new object[] { TexturePath.NeonConfigPictureSystem },
            new object[] { TexturePath.NeonConfigPictureDrums },
            new object[] { TexturePath.NeonConfigPictureExit },
            new object[] { TexturePath.NeonConfigCategory },
            new object[] { TexturePath.NeonConfigCategoryOn },
            new object[] { TexturePath.NeonConfigRow },
            new object[] { TexturePath.NeonConfigRowOn },
            new object[] { TexturePath.NeonConfigValue },
            new object[] { TexturePath.NeonConfigArrows },
            new object[] { TexturePath.NeonConfigFooter },
            new object[] { TexturePath.NeonConfigFooterEdit }
        };

        [Theory]
        [MemberData(nameof(NeonConfigTextures))]
        public void CxNeonPack_ShouldShipEveryNewNeonConfigTexture(string rel)
        {
            var repoRoot = FindRepoRoot();
            var packRoot = Path.Combine(repoRoot, "System");

            Assert.Contains(rel, TexturePath.GetAllTexturePaths());
            Assert.True(File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))),
                $"Missing CX Neon config texture: {rel}");

            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(repoRoot, "tools", "skingen", "manifest.json")));
            Assert.True(doc.RootElement.GetProperty("assets").TryGetProperty(rel, out _),
                $"CX Neon config texture is absent from manifest.json: {rel}");
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonResultLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(ResultNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void ResultNeonLayout_ShouldBeClassicUnlessTheThemeAsksForNeon()
        {
            Assert.False(ResultNeonLayout.UsesNeonLayout(SkinTheme.Empty));
            Assert.False(ResultNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Result.ShowRank=true" })));
            Assert.False(ResultNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Result.Layout=unknown" })));
            Assert.False(ResultNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Result.Layout=classic" })));
            Assert.True(ResultNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Result.Layout= NEON " })));
        }

        public static IEnumerable<object[]> NeonResultTextures => new[]
        {
            new object[] { TexturePath.NeonResultHeader },
            new object[] { TexturePath.NeonResultFooter },
            new object[] { TexturePath.NeonResultRankSS },
            new object[] { TexturePath.NeonResultRankS },
            new object[] { TexturePath.NeonResultRankA },
            new object[] { TexturePath.NeonResultRankB },
            new object[] { TexturePath.NeonResultRankC },
            new object[] { TexturePath.NeonResultRankD },
            new object[] { TexturePath.NeonResultRankE },
            new object[] { TexturePath.NeonResultRays },
            new object[] { TexturePath.NeonResultClear },
            new object[] { TexturePath.NeonResultFullCombo },
            new object[] { TexturePath.NeonResultExcellent },
            new object[] { TexturePath.NeonResultFailed },
            new object[] { TexturePath.NeonResultNewRecord },
            new object[] { TexturePath.NeonResultSaveError },
            new object[] { TexturePath.NeonResultJacketFrame },
            new object[] { TexturePath.NeonResultRow },
            new object[] { TexturePath.NeonResultBarGlow },
            new object[] { TexturePath.NeonResultFacts }
        };

        [Theory]
        [MemberData(nameof(NeonResultTextures))]
        public void CxNeonPack_ShouldShipEveryNewNeonResultTexture(string rel)
        {
            var repoRoot = FindRepoRoot();
            var packRoot = Path.Combine(repoRoot, "System");

            Assert.Contains(rel, TexturePath.GetAllTexturePaths());
            Assert.True(File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))),
                $"Missing CX Neon results texture: {rel}");

            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(repoRoot, "tools", "skingen", "manifest.json")));
            Assert.True(doc.RootElement.GetProperty("assets").TryGetProperty(rel, out _),
                $"CX Neon results texture is absent from manifest.json: {rel}");
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonPerformanceLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(PerformanceNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void PerformanceNeonLayout_ShouldBeClassicUnlessTheThemeAsksForNeon()
        {
            Assert.False(PerformanceNeonLayout.UsesNeonLayout(SkinTheme.Empty));
            Assert.False(PerformanceNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Performance.ComboStyle=meter" })));
            Assert.False(PerformanceNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Performance.Layout=unknown" })));
            Assert.False(PerformanceNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Performance.Layout=classic" })));
            Assert.True(PerformanceNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Performance.Layout= NEON " })));
        }

        public static IEnumerable<object[]> NeonPerformanceTextures => new[]
        {
            new object[] { TexturePath.NeonPlayLanes },
            new object[] { TexturePath.NeonPlayLaneTint },
            new object[] { TexturePath.NeonPlayPadStrip },
            new object[] { TexturePath.NeonPlayHitLine },
            new object[] { TexturePath.NeonPlayChips },
            new object[] { TexturePath.NeonPlayHits },
            new object[] { TexturePath.NeonPlayJudgements },
            new object[] { TexturePath.NeonPlayCombo },
            new object[] { TexturePath.NeonPlayLeftPanel },
            new object[] { TexturePath.NeonPlayRightPanel },
            new object[] { TexturePath.NeonPlayIcons },
            new object[] { TexturePath.NeonPlayJacketFrame },
            new object[] { TexturePath.NeonPlayBars },
            new object[] { TexturePath.NeonPlayTabBackground },
            new object[] { TexturePath.NeonPlayTabShade },
            new object[] { TexturePath.NeonPlayTabCoverFade },
            new object[] { TexturePath.NeonPlayTabRecord },
            new object[] { TexturePath.NeonPlayTabStrip },
            new object[] { TexturePath.NeonPlayTabLegend },
            new object[] { TexturePath.NeonPlayTabMarker },
            new object[] { TexturePath.NeonPlayTabJudgements },
            new object[] { TexturePath.NeonPlayTabCombo },
            new object[] { TexturePath.NeonPlayTabParts }
        };

        [Theory]
        [MemberData(nameof(NeonPerformanceTextures))]
        public void CxNeonPack_ShouldShipEveryNewNeonPerformanceTexture(string rel)
        {
            var repoRoot = FindRepoRoot();
            var packRoot = Path.Combine(repoRoot, "System");

            Assert.Contains(rel, TexturePath.GetAllTexturePaths());
            Assert.True(File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))),
                $"Missing CX Neon gameplay texture: {rel}");

            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(repoRoot, "tools", "skingen", "manifest.json")));
            Assert.True(doc.RootElement.GetProperty("assets").TryGetProperty(rel, out _),
                $"CX Neon gameplay texture is absent from manifest.json: {rel}");
        }

        [Fact]
        public void CxNeonTheme_ShouldOptIntoTheNeonDrumConfigLayout()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            Assert.True(DrumConfigNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void DrumConfigNeonLayout_ShouldBeClassicUnlessTheThemeAsksForNeon()
        {
            Assert.False(DrumConfigNeonLayout.UsesNeonLayout(SkinTheme.Empty));
            Assert.False(DrumConfigNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "Result.Layout=neon" })));
            Assert.False(DrumConfigNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "DrumConfig.Layout=unknown" })));
            Assert.False(DrumConfigNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "DrumConfig.Layout=classic" })));
            Assert.True(DrumConfigNeonLayout.UsesNeonLayout(
                SkinTheme.Parse(new[] { "DrumConfig.Layout= NEON " })));
        }

        public static IEnumerable<object[]> NeonDrumMappingTextures =>
            TexturePath.GetAllTexturePaths()
                .Where(path => path.StartsWith("Graphics/drumkit_neon_", StringComparison.Ordinal))
                .Select(path => new object[] { path });

        [Theory]
        [MemberData(nameof(NeonDrumMappingTextures))]
        public void CxNeonPack_ShouldShipEveryNewNeonDrumMappingTexture(string rel)
        {
            var repoRoot = FindRepoRoot();
            Assert.True(File.Exists(Path.Combine(
                    repoRoot, "System", rel.Replace('/', Path.DirectorySeparatorChar))),
                $"Missing CX Neon drum mapping texture: {rel}");

            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(repoRoot, "tools", "skingen", "manifest.json")));
            Assert.True(doc.RootElement.GetProperty("assets").TryGetProperty(rel, out _),
                $"CX Neon drum mapping texture is absent from manifest.json: {rel}");
        }

        /// <summary>
        /// HPA-736 contract: the shipped CX Neon theme must not carry a
        /// Config.ItemBarX override — the divider strip resolves to the derived
        /// in-board column so it actually draws between the menu and item
        /// columns. A leftover -100 would silently park it off-screen.
        /// </summary>
        [Fact]
        public void CxNeonTheme_ConfigItemBarX_ShouldResolveToDerivedDividerColumn()
        {
            var themePath = Path.Combine(FindRepoRoot(), "System", "Theme.ini");
            var theme = SkinTheme.Load(themePath);

            Assert.DoesNotContain(File.ReadLines(themePath),
                line => Regex.IsMatch(line, @"^\s*Config\.ItemBarX\s*=", RegexOptions.IgnoreCase));
            Assert.Equal(DTXMania.Game.Lib.UI.Layout.ConfigUILayout.ItemBarRect.X,
                ConfigStage.ResolveItemBarX(theme));
            Assert.Equal(309, ConfigStage.ResolveItemBarX(theme));
        }

        /// <summary>
        /// HPA-736 contract: every themed typography role the runtime resolves
        /// must be pinned in the shipped CX Neon Theme.ini. A missing key
        /// silently falls back to the shared serif (or, for Config, the old
        /// hardcoded path), so the pack test pins family AND size for each
        /// role. Families are limited to faces the pack already ships for
        /// other roles (Orbitron display, ShareTechMono telemetry).
        /// </summary>
        [Fact]
        public void CxNeonTheme_FontRoleKeys_ShouldResolveExpectedFamilyAndSize()
        {
            var theme = SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

            var expected = new (string Key, string Family, int Size)[]
            {
                // Song-select bar title / artist caption / PLAY-PITCH profile.
                ("SongSelect.TitleFontFamily", "Orbitron", 0),
                ("SongSelect.TitleFontSize", string.Empty, 18),
                ("SongSelect.ArtistFontFamily", "ShareTechMono", 0),
                ("SongSelect.ArtistFontSize", string.Empty, 14),
                ("SongSelect.PlaybackProfileFontFamily", "ShareTechMono", 0),
                // 11px is the smallest baked ShareTechMono cut; the 25-char
                // longest profile only fits the 224px band at that size.
                ("SongSelect.PlaybackProfileFontSize", string.Empty, 11),
                // Config body + bold roles.
                ("Config.FontFamily", "ShareTechMono", 0),
                ("Config.FontSize", string.Empty, 14),
                ("Config.BoldFontFamily", "ShareTechMono", 0),
                ("Config.BoldFontSize", string.Empty, 14),
                // Transition title/artist keep their pre-existing roles; the
                // playback profile caption is the new mono role.
                ("Transition.PlaybackProfileFontFamily", "ShareTechMono", 0),
                ("Transition.PlaybackProfileFontSize", string.Empty, 18),
                // Skill meter numeric overlay — fixed telemetry, mono face.
                ("Performance.SkillValueFontFamily", "ShareTechMono", 0),
                ("Performance.SkillValueFontSize", string.Empty, 14),
                // Result screen roles.
                ("Result.TitleFontFamily", "Orbitron", 0),
                ("Result.TitleFontSize", string.Empty, 18),
                ("Result.ArtistFontFamily", "ShareTechMono", 0),
                ("Result.ArtistFontSize", string.Empty, 14),
                ("Result.PlaybackFontFamily", "ShareTechMono", 0),
                ("Result.PlaybackFontSize", string.Empty, 14),
            };

            foreach (var (key, family, size) in expected)
            {
                if (family.Length > 0)
                    Assert.Equal(family, theme.GetString(key, string.Empty));
                else
                    Assert.Equal(size, theme.GetInt(key, -1));
            }
        }

        [Fact]
        public void CxNeonPack_ShouldExpectEveryRequiredTexture()
        {
            var packRoot = Path.Combine(FindRepoRoot(), "System");

            var required = TexturePath.GetAllTexturePaths()
                .Where(p => p != TexturePath.PerformanceBackgroundVideo);

            var missing = required
                .Where(rel => !File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))))
                .OrderBy(rel => rel)
                .ToList();

            Assert.True(missing.Count == 0,
                $"CX Neon pack is missing {missing.Count} required textures:\n  " +
                string.Join("\n  ", missing));
        }

        [Fact]
        public void CxNeonPack_ShouldExpectEveryRequiredSound()
        {
            var packRoot = Path.Combine(FindRepoRoot(), "System");

            var required = SoundPath.GetAllSoundPaths();

            var missing = required
                .Where(rel => !File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))))
                .OrderBy(rel => rel)
                .ToList();

            Assert.True(missing.Count == 0,
                $"CX Neon pack is missing {missing.Count} required sounds:\n  " +
                string.Join("\n  ", missing));
        }

        /// <summary>
        /// Theme.ini can reference textures that are NOT in TexturePath.cs (e.g.
        /// Performance.SkillPanelTexture=Graphics/7_SkillPanel_perf.png). These
        /// theme-only assets are invisible to the TexturePath-driven pack test
        /// above and to skingen bootstrap, so a clean generate_source.py /
        /// skingen compose rebuild can silently omit them while both this test
        /// suite and skingen validate remain green. This guard parses Theme.ini
        /// for Graphics/ references and checks both pack presence and manifest
        /// inventory so a missing theme asset is caught at CI time.
        /// </summary>
        [Fact]
        public void CxNeonPack_ShouldExpectEveryThemeReferencedTextureInPackAndManifest()
        {
            var repoRoot = FindRepoRoot();
            var packRoot = Path.Combine(repoRoot, "System");
            var themePath = Path.Combine(packRoot, "Theme.ini");

            var manifestPath = Path.Combine(repoRoot, "tools", "skingen", "manifest.json");
            var manifestKeys = new HashSet<string>(StringComparer.Ordinal);
            if (File.Exists(manifestPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (doc.RootElement.TryGetProperty("assets", out var assets))
                {
                    foreach (var prop in assets.EnumerateObject())
                        manifestKeys.Add(prop.Name);
                }
            }

            // Match key=value lines where value starts with Graphics/ and ends
            // with a known image extension. Skip comment lines (leading ;).
            var textureRefPattern = new Regex(
                @"^[A-Za-z][A-Za-z0-9.]*\s*=\s*(Graphics/[^\s;]+\.(?:png|jpg|jpeg))\s*$",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

            var referenced = new List<string>();
            foreach (var line in File.ReadAllLines(themePath))
            {
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith(";") || trimmed.StartsWith("#"))
                    continue;
                var match = textureRefPattern.Match(line);
                if (match.Success)
                    referenced.Add(match.Groups[1].Value);
            }

            // Distinct, sorted for stable failure messages.
            referenced = referenced.Distinct().OrderBy(r => r).ToList();

            var missingFromPack = referenced
                .Where(rel => !File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))))
                .ToList();
            Assert.True(missingFromPack.Count == 0,
                $"Theme.ini references textures absent from the CX Neon pack ({missingFromPack.Count} missing):\n  " +
                string.Join("\n  ", missingFromPack));

            var missingFromManifest = referenced
                .Where(rel => !manifestKeys.Contains(rel))
                .ToList();
            Assert.True(missingFromManifest.Count == 0,
                $"Theme.ini references textures absent from tools/skingen/manifest.json ({missingFromManifest.Count} missing):\n  " +
                string.Join("\n  ", missingFromManifest) +
                "\n  Run `python tools/skingen/generate_source.py` then add the asset to manifest.json.");
        }

        /// <summary>
        /// The bundled skin must reach the build output (and so every published
        /// artifact) with its full relative layout. The expected set is the
        /// <em>tracked</em> pack, not whatever happens to sit on disk: MSBuild
        /// globs also copy untracked leftovers (e.g. NX-era sounds from an old
        /// checkout), and .gitignore-hidden junk must not ship. This guard fails
        /// when a copy item regresses, a Link collapses nested directories, or
        /// the output differs from the committed pack.
        /// </summary>
        [Fact]
        public void BundledSystemSkin_ShouldBeCopiedToBuildOutputWithIntactLayoutAndNoJunk()
        {
            var repoRoot = FindRepoRoot();
            var outputPack = Path.Combine(AppContext.BaseDirectory, "System");

            Assert.True(Directory.Exists(outputPack),
                $"Bundled System skin was not copied to the build output: {outputPack}");

            var expected = TrackedPackFiles(repoRoot)
                .Where(p => p == "Theme.ini" ||
                            p.StartsWith("Graphics/", StringComparison.Ordinal) ||
                            p.StartsWith("Sounds/", StringComparison.Ordinal))
                .ToList();
            var actual = RelativeFiles(outputPack).ToList();
            Assert.NotEmpty(expected);

            var missing = expected.Except(actual, StringComparer.Ordinal).OrderBy(p => p).ToList();
            Assert.True(missing.Count == 0,
                $"Bundled System skin in {outputPack} is missing {missing.Count} files:\n  " +
                string.Join("\n  ", missing));

            var unexpected = actual.Except(expected, StringComparer.Ordinal).OrderBy(p => p).ToList();
            Assert.True(unexpected.Count == 0,
                $"Bundled System skin in {outputPack} contains {unexpected.Count} files absent from the source pack:\n  " +
                string.Join("\n  ", unexpected));
        }

        private static IEnumerable<string> RelativeFiles(string root)
        {
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'));
        }

        /// <summary>
        /// Lists the pack files Git tracks, so local leftovers cannot satisfy
        /// the expected set. Fails closed: the test project always runs inside
        /// a Git checkout (CI and local dev), so a missing Git binary is a
        /// broken environment, not a reason to skip.
        /// </summary>
        private static IReadOnlyList<string> TrackedPackFiles(string repoRoot)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo("git")
                {
                    WorkingDirectory = repoRoot,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            process.StartInfo.ArgumentList.Add("ls-files");
            process.StartInfo.ArgumentList.Add("-z");
            process.StartInfo.ArgumentList.Add("--");
            process.StartInfo.ArgumentList.Add("System");

            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException("git ls-files timed out after 30 seconds.");
            }
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"git ls-files failed ({process.ExitCode}): {stderr.GetAwaiter().GetResult()}");
            }

            const string packPrefix = "System/";
            return stdout.GetAwaiter().GetResult()
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => p.StartsWith(packPrefix, StringComparison.Ordinal))
                .Select(p => p[packPrefix.Length..])
                .ToList();
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "DTXMania.Game")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "System")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }

            throw new InvalidOperationException(
                "Could not locate repository root from " + AppContext.BaseDirectory + ".");
        }
    }
}
