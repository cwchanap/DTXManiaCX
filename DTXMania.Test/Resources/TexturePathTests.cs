using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using System.Linq;
using System.Reflection;
using Xunit;

namespace DTXMania.Test.Resources
{
    /// <summary>
    /// Tests for the TexturePath static class.
    /// Verifies constant values, helper method completeness, and
    /// that every path registered in the helper arrays is non-empty
    /// and follows the "Graphics/" prefix convention.
    /// </summary>
    [Trait("Category", "Unit")]
    public class TexturePathTests
    {
        #region Background Texture Constants (parameterized)

        [Theory]
        [InlineData("Graphics/1_background.jpg", nameof(TexturePath.StartupBackground))]
        [InlineData("Graphics/2_background.jpg", nameof(TexturePath.TitleBackground))]
        [InlineData("Graphics/5_background.jpg", nameof(TexturePath.SongSelectionBackground))]
        [InlineData("Graphics/6_background.jpg", nameof(TexturePath.SongTransitionBackground))]
        [InlineData("Graphics/7_background.jpg", nameof(TexturePath.PerformanceBackground))]
        [InlineData("Graphics/8_background.jpg", nameof(TexturePath.ResultBackground))]
        public void BackgroundTexturePath_ShouldBeCorrect(string expectedPath, string fieldName)
        {
            var field = typeof(TexturePath).GetField(fieldName, BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(field);
            Assert.Equal(expectedPath, (string?)field!.GetValue(null));
        }

        #endregion

        #region Performance Stage Texture Constants

        [Fact]
        public void PerformanceBackgroundTexture_ShouldAliasPerformanceBackground()
        {
            Assert.Equal(TexturePath.PerformanceBackground, TexturePath.PerformanceBackgroundTexture);
        }

        [Fact]
        public void PerformanceBackgroundVideo_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_background.mp4", TexturePath.PerformanceBackgroundVideo);
        }

        [Fact]
        public void StageFailed_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_stage_failed.jpg", TexturePath.StageFailed);
        }

        [Fact]
        public void FullCombo_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_FullCombo.png", TexturePath.FullCombo);
        }

        [Fact]
        public void Danger_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_Danger.png", TexturePath.Danger);
        }

        [Fact]
        public void DrumChips_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_chips_drums.png", TexturePath.DrumChips);
        }

        [Fact]
        public void HitBar_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/ScreenPlayDrums hit-bar.png", TexturePath.HitBar);
        }

        [Fact]
        public void GaugeFrame_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_Gauge.png", TexturePath.GaugeFrame);
        }

        [Fact]
        public void GaugeFill_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_gauge_bar.png", TexturePath.GaugeFill);
        }

        [Fact]
        public void ComboDisplay_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/ScreenPlayDrums combo.png", TexturePath.ComboDisplay);
        }

        [Fact]
        public void JudgeStrings_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_judge.png", TexturePath.JudgeStrings);
        }

        [Fact]
        public void JudgeStringsXg_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_JudgeStrings_XG.png", TexturePath.JudgeStringsXg);
        }

        [Theory]
        [InlineData(0, "Graphics/ScreenPlayDrums chip fire_LC.png")]
        [InlineData(1, "Graphics/ScreenPlayDrums chip fire_HH.png")]
        [InlineData(2, "Graphics/ScreenPlayDrums chip fire_LP.png")]
        [InlineData(3, "Graphics/ScreenPlayDrums chip fire_SD.png")]
        [InlineData(4, "Graphics/ScreenPlayDrums chip fire_HT.png")]
        [InlineData(5, "Graphics/ScreenPlayDrums chip fire_BD.png")]
        [InlineData(6, "Graphics/ScreenPlayDrums chip fire_LT.png")]
        [InlineData(7, "Graphics/ScreenPlayDrums chip fire_FT.png")]
        [InlineData(8, "Graphics/ScreenPlayDrums chip fire_CY.png")]
        [InlineData(9, "Graphics/ScreenPlayDrums chip fire_RD.png")]
        public void GetDrumChipFireLanePath_ShouldMapGameplayLaneToNxAssetName(int lane, string expected)
        {
            Assert.Equal(expected, TexturePath.GetDrumChipFireLanePath(lane));
        }

        [Theory]
        [InlineData(0, "Graphics/ScreenPlayDrums chip star_LC.png")]
        [InlineData(3, "Graphics/ScreenPlayDrums chip star_SD.png")]
        [InlineData(5, "Graphics/ScreenPlayDrums chip star_BD.png")]
        [InlineData(9, "Graphics/ScreenPlayDrums chip star_RD.png")]
        public void GetDrumChipStarLanePath_ShouldMapGameplayLaneToNxAssetName(int lane, string expected)
        {
            Assert.Equal(expected, TexturePath.GetDrumChipStarLanePath(lane));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(10)]
        public void GetDrumChipFireLanePath_WithInvalidLane_ShouldThrow(int lane)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => TexturePath.GetDrumChipFireLanePath(lane));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(10)]
        public void GetDrumChipStarLanePath_WithInvalidLane_ShouldThrow(int lane)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => TexturePath.GetDrumChipStarLanePath(lane));
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainRequiredNxJudgementCollisionTextures()
        {
            var paths = TexturePath.GetAllTexturePaths();

            Assert.Contains(TexturePath.JudgeStringsXg, paths);
            Assert.Contains(TexturePath.ChipWave, paths);
            for (var lane = 0; lane < 10; lane++)
            {
                Assert.Contains(TexturePath.GetDrumChipFireLanePath(lane), paths);
                Assert.Contains(TexturePath.GetDrumChipStarLanePath(lane), paths);
            }
        }

        [Fact]
        public void PadCaps_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_pads.png", TexturePath.PadCaps);
        }

        [Fact]
        public void ScoreNumbers_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_score numbersGD.png", TexturePath.ScoreNumbers);
        }

        [Fact]
        public void LaneStrips_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_Paret.png", TexturePath.LaneStrips);
        }

        [Fact]
        public void HitSparkRed_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/ScreenPlayDrums chip fire_red.png", TexturePath.HitSparkRed);
        }

        [Fact]
        public void HitSparkBlue_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/ScreenPlayDrums chip fire_blue.png", TexturePath.HitSparkBlue);
        }

        [Fact]
        public void HitSparkGreen_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/ScreenPlayDrums chip fire_green.png", TexturePath.HitSparkGreen);
        }

        [Fact]
        public void WailingFire_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_WailingFire.png", TexturePath.WailingFire);
        }

        [Fact]
        public void LagNumbers_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_lag numbers.png", TexturePath.LagNumbers);
        }

        [Fact]
        public void PauseOverlay_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/7_pause_overlay.png", TexturePath.PauseOverlay);
        }

        #endregion

        #region Result Stage Texture Constants

        [Fact]
        public void ResultStageAssets_ShouldUseNXPaths()
        {
            Assert.Equal("Graphics/8_background rankSS.png", TexturePath.ResultBackgroundRankSS);
            Assert.Equal("Graphics/8_background rankS.png", TexturePath.ResultBackgroundRankS);
            Assert.Equal("Graphics/8_background rankA.png", TexturePath.ResultBackgroundRankA);
            Assert.Equal("Graphics/8_background rankB.png", TexturePath.ResultBackgroundRankB);
            Assert.Equal("Graphics/8_background rankC.png", TexturePath.ResultBackgroundRankC);
            Assert.Equal("Graphics/8_background rankD.png", TexturePath.ResultBackgroundRankD);
            Assert.Equal("Graphics/8_background rankE.png", TexturePath.ResultBackgroundRankE);
            Assert.Equal("Graphics/8_rankSS.png", TexturePath.ResultRankSS);
            Assert.Equal("Graphics/8_rankS.png", TexturePath.ResultRankS);
            Assert.Equal("Graphics/8_rankA.png", TexturePath.ResultRankA);
            Assert.Equal("Graphics/8_rankB.png", TexturePath.ResultRankB);
            Assert.Equal("Graphics/8_rankC.png", TexturePath.ResultRankC);
            Assert.Equal("Graphics/8_rankD.png", TexturePath.ResultRankD);
            Assert.Equal("Graphics/8_rankE.png", TexturePath.ResultRankE);
            Assert.Equal("Graphics/ScreenResult StageCleared.png", TexturePath.ResultPlateStageCleared);
            Assert.Equal("Graphics/ScreenResult fullcombo.png", TexturePath.ResultPlateFullCombo);
            Assert.Equal("Graphics/ScreenResult Excellent.png", TexturePath.ResultPlateExcellent);
            Assert.Equal("Graphics/7_JacketPanel.png", TexturePath.ResultJacketPanel);
            Assert.Equal("Graphics/7_SkillPanel.png", TexturePath.ResultSkillPanel);
            Assert.Equal("Graphics/8_New Record.png", TexturePath.ResultNewRecord);
            Assert.Equal("Graphics/5_preimage default.png", TexturePath.ResultDefaultPreview);
        }

        [Fact]
        public void ResultStageRequiredAssets_ShouldBeIncludedInAllTexturePaths()
        {
            var paths = TexturePath.GetAllTexturePaths();

            Assert.Contains(TexturePath.ResultRankSS, paths);
            Assert.Contains(TexturePath.ResultRankS, paths);
            Assert.Contains(TexturePath.ResultRankA, paths);
            Assert.Contains(TexturePath.ResultRankB, paths);
            Assert.Contains(TexturePath.ResultRankC, paths);
            Assert.Contains(TexturePath.ResultRankD, paths);
            Assert.Contains(TexturePath.ResultRankE, paths);
            Assert.Contains(TexturePath.ResultPlateStageCleared, paths);
            Assert.Contains(TexturePath.ResultPlateFullCombo, paths);
            Assert.Contains(TexturePath.ResultPlateExcellent, paths);
            Assert.Contains(TexturePath.ResultJacketPanel, paths);
            Assert.Contains(TexturePath.ResultSkillPanel, paths);
            Assert.Contains(TexturePath.ResultNewRecord, paths);
            Assert.Contains(TexturePath.ResultDefaultPreview, paths);
        }

        [Fact]
        public void ResultStageOptionalBackgrounds_ShouldBeExcludedFromAllTexturePaths()
        {
            var paths = TexturePath.GetAllTexturePaths();

            Assert.DoesNotContain(TexturePath.ResultBackgroundRankSS, paths);
            Assert.DoesNotContain(TexturePath.ResultBackgroundRankS, paths);
            Assert.DoesNotContain(TexturePath.ResultBackgroundRankA, paths);
            Assert.DoesNotContain(TexturePath.ResultBackgroundRankB, paths);
            Assert.DoesNotContain(TexturePath.ResultBackgroundRankC, paths);
            Assert.DoesNotContain(TexturePath.ResultBackgroundRankD, paths);
            Assert.DoesNotContain(TexturePath.ResultBackgroundRankE, paths);
        }

        [Fact]
        public void GetOptionalResultTexturePaths_ShouldContainOnlyOptionalRankBackgrounds()
        {
            var paths = TexturePath.GetOptionalResultTexturePaths();

            Assert.Equal(new[]
            {
                TexturePath.ResultBackgroundRankSS,
                TexturePath.ResultBackgroundRankS,
                TexturePath.ResultBackgroundRankA,
                TexturePath.ResultBackgroundRankB,
                TexturePath.ResultBackgroundRankC,
                TexturePath.ResultBackgroundRankD,
                TexturePath.ResultBackgroundRankE
            }, paths);
        }

        #endregion

        #region Font Texture Constants

        [Fact]
        public void ConsoleFont_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/Console font 8x16.png", TexturePath.ConsoleFont);
        }

        [Fact]
        public void ConsoleFontSecondary_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/Console font 2 8x16.png", TexturePath.ConsoleFontSecondary);
        }

        [Fact]
        public void LevelNumberFont_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/6_LevelNumber.png", TexturePath.LevelNumberFont);
        }

        [Fact]
        public void DifficultySprite_ShouldBeCorrectPath()
        {
            Assert.Equal("Graphics/6_Difficulty.png", TexturePath.DifficultySprite);
        }

        #endregion

        #region Neon screens (DTXCX-97)

        private static List<string> NeonConstants(string pathPrefix)
        {
            return typeof(TexturePath)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.Name.StartsWith("Neon", StringComparison.Ordinal))
                .Select(field => (string?)field.GetRawConstantValue())
                .Where(path => path != null && path.StartsWith(pathPrefix, StringComparison.Ordinal))
                .Select(path => path!)
                .ToList();
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainEveryNeonSongSelectTexture()
        {
            var songSelect = NeonConstants("Graphics/5_neon_");
            var paths = TexturePath.GetAllTexturePaths();

            Assert.Equal(40, songSelect.Count);
            Assert.All(songSelect, path => Assert.Contains(path, paths));
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainEveryNeonStartupTexture()
        {
            var startup = NeonConstants("Graphics/1_neon_");
            var paths = TexturePath.GetAllTexturePaths();

            Assert.Equal(3, startup.Count);
            Assert.All(startup, path => Assert.Contains(path, paths));
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainEveryNeonLoadingTexture()
        {
            var loading = NeonConstants("Graphics/6_neon_");
            var paths = TexturePath.GetAllTexturePaths();

            Assert.Equal(new[]
            {
                TexturePath.NeonTransitionSplit,
                TexturePath.NeonTransitionDisk,
                TexturePath.NeonTransitionJacketFrame,
                TexturePath.NeonTransitionChip,
                TexturePath.NeonTransitionChipShade,
                TexturePath.NeonTransitionProgressTrack,
                TexturePath.NeonTransitionProgressFill,
                TexturePath.NeonTransitionProgressStripes
            }.OrderBy(path => path).ToArray(), loading.OrderBy(path => path).ToArray());
            Assert.Equal(8, loading.Count);
            Assert.All(loading, path => Assert.Contains(path, paths));
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainEveryNeonPerformanceTexture()
        {
            var gameplay = NeonConstants("Graphics/7_neon_");
            var tab = NeonConstants("Graphics/7_neon_tab_");
            var paths = TexturePath.GetAllTexturePaths();

            Assert.Equal(12, gameplay.Except(tab).Count());
            Assert.Equal(10, tab.Count);
            Assert.All(gameplay, path => Assert.Contains(path, paths));
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainEveryNeonTitleTexture()
        {
            var title = NeonConstants("Graphics/2_neon_");
            var paths = TexturePath.GetAllTexturePaths();

            Assert.Equal(4, title.Count);
            Assert.All(title, path => Assert.Contains(path, paths));
        }

        [Fact]
        public void NeonConstants_ShouldBelongToOneScreensFileGroup()
        {
            var all = typeof(TexturePath)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.Name.StartsWith("Neon", StringComparison.Ordinal))
                .Select(field => (string?)field.GetRawConstantValue())
                .Where(path => path != null)
                .Select(path => path!)
                .ToList();
            var grouped = NeonConstants("Graphics/1_neon_")
                .Concat(NeonConstants("Graphics/2_neon_"))
                .Concat(NeonConstants("Graphics/4_neon_"))
                .Concat(NeonConstants("Graphics/5_neon_"))
                .Concat(NeonConstants("Graphics/6_neon_"))
                .Concat(NeonConstants("Graphics/7_neon_"))
                .Concat(NeonConstants("Graphics/8_neon_"))
                .Concat(NeonConstants("Graphics/drumkit_neon_")).ToList();

            Assert.Equal(all.Count, grouped.Count);
            Assert.Equal(all.OrderBy(path => path), grouped.OrderBy(path => path));
        }

        #endregion

        #region GetAllTexturePaths

        [Fact]
        public void GetAllTexturePaths_ShouldReturnNonEmptyArray()
        {
            var paths = TexturePath.GetAllTexturePaths();
            Assert.NotNull(paths);
            Assert.NotEmpty(paths);
        }

        [Fact]
        public void GetAllTexturePaths_AllEntriesShouldBeNonEmpty()
        {
            var paths = TexturePath.GetAllTexturePaths();
            Assert.All(paths, path => Assert.False(string.IsNullOrWhiteSpace(path),
                $"Expected non-empty path but got: '{path}'"));
        }

        [Fact]
        public void GetAllTexturePaths_AllEntriesShouldStartWithGraphics()
        {
            var paths = TexturePath.GetAllTexturePaths();
            Assert.All(paths, path => Assert.StartsWith("Graphics/", path));
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainBackgroundTextures()
        {
            var paths = TexturePath.GetAllTexturePaths();
            Assert.Contains(TexturePath.StartupBackground, paths);
            Assert.Contains(TexturePath.TitleBackground, paths);
            Assert.Contains(TexturePath.SongSelectionBackground, paths);
            Assert.Contains(TexturePath.PerformanceBackground, paths);
            Assert.Contains(TexturePath.ResultBackground, paths);
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainPerformanceTextures()
        {
            var paths = TexturePath.GetAllTexturePaths();
            Assert.Contains(TexturePath.DrumChips, paths);
            Assert.Contains(TexturePath.HitBar, paths);
            Assert.Contains(TexturePath.GaugeFrame, paths);
            Assert.Contains(TexturePath.JudgeStrings, paths);
            Assert.Contains(TexturePath.SkillPanel, paths);
            Assert.Contains(TexturePath.PadCaps, paths);
            Assert.Contains(TexturePath.HitFx, paths);
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainFontTextures()
        {
            var paths = TexturePath.GetAllTexturePaths();
            Assert.Contains(TexturePath.DifficultySprite, paths);
        }

        [Fact]
        public void GetAllTexturePaths_ShouldNotDuplicateAnyPaths()
        {
            var paths = TexturePath.GetAllTexturePaths();
            var duplicatePaths = paths
                .GroupBy(path => path)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();

            Assert.Empty(duplicatePaths);
        }

        #endregion

        #region GetBackgroundTextures

        [Fact]
        public void GetBackgroundTextures_ShouldReturnSixPaths()
        {
            var paths = TexturePath.GetBackgroundTextures();
            Assert.Equal(6, paths.Length);
        }

        [Fact]
        public void GetBackgroundTextures_ShouldContainAllStageBackgrounds()
        {
            var paths = TexturePath.GetBackgroundTextures();
            Assert.Contains(TexturePath.StartupBackground, paths);
            Assert.Contains(TexturePath.TitleBackground, paths);
            Assert.Contains(TexturePath.SongSelectionBackground, paths);
            Assert.Contains(TexturePath.SongTransitionBackground, paths);
            Assert.Contains(TexturePath.PerformanceBackground, paths);
            Assert.Contains(TexturePath.ResultBackground, paths);
        }

        [Fact]
        public void GetBackgroundTextures_AllEntriesShouldBeNonEmpty()
        {
            var paths = TexturePath.GetBackgroundTextures();
            Assert.All(paths, p => Assert.False(string.IsNullOrWhiteSpace(p)));
        }

        #endregion

        #region GetPanelTextures

        [Fact]
        public void GetPanelTextures_ShouldReturnNonEmptyArray()
        {
            var paths = TexturePath.GetPanelTextures();
            Assert.NotEmpty(paths);
        }

        [Fact]
        public void GetPanelTextures_ShouldContainTitleMenu()
        {
            var paths = TexturePath.GetPanelTextures();
            Assert.Contains(TexturePath.TitleMenu, paths);
        }

        [Fact]
        public void GetPanelTextures_ShouldContainSongSelectionPanels()
        {
            var paths = TexturePath.GetPanelTextures();
            Assert.Contains(TexturePath.SongSelectionHeaderPanel, paths);
            Assert.Contains(TexturePath.SongSelectionFooterPanel, paths);
            Assert.Contains(TexturePath.SongStatusPanel, paths);
        }

        [Fact]
        public void PlayHistoryPanel_ShouldUseNXPathAndBeIncludedInPanelTextures()
        {
            Assert.Equal("Graphics/5_play history panel.png", TexturePath.PlayHistoryPanel);
            Assert.Contains(TexturePath.PlayHistoryPanel, TexturePath.GetAllTexturePaths());
            Assert.Contains(TexturePath.PlayHistoryPanel, TexturePath.GetPanelTextures());
        }

        [Fact]
        public void GetPanelTextures_AllEntriesShouldStartWithGraphics()
        {
            var paths = TexturePath.GetPanelTextures();
            Assert.All(paths, p => Assert.StartsWith("Graphics/", p));
        }

        #endregion

        #region GetFontTextures

        [Fact]
        public void GetFontTextures_ShouldReturnOnePath()
        {
            var paths = TexturePath.GetFontTextures();
            Assert.Single(paths);
        }

        [Fact]
        public void GetFontTextures_ShouldContainDifficultySprite()
        {
            var paths = TexturePath.GetFontTextures();
            Assert.Contains(TexturePath.DifficultySprite, paths);
        }

        [Fact]
        public void GetFontTextures_AllEntriesShouldBeNonEmpty()
        {
            var paths = TexturePath.GetFontTextures();
            Assert.All(paths, p => Assert.False(string.IsNullOrWhiteSpace(p)));
        }

        #endregion

        #region Config Stage Texture Constants

        [Fact]
        public void ConfigTexturePaths_ShouldUseExpectedSkinFiles()
        {
            Assert.Equal("Graphics/4_background.png", TexturePath.ConfigBackground);
            Assert.Equal("Graphics/4_item bar.png", TexturePath.ConfigItemBar);
            Assert.Equal("Graphics/4_menu panel.png", TexturePath.ConfigMenuPanel);
            Assert.Equal("Graphics/4_menu cursor.png", TexturePath.ConfigMenuCursor);
            Assert.Equal("Graphics/4_header panel.png", TexturePath.ConfigHeaderPanel);
            Assert.Equal("Graphics/4_footer panel.png", TexturePath.ConfigFooterPanel);
            Assert.Equal("Graphics/4_itembox.png", TexturePath.ConfigItemBox);
            Assert.Equal("Graphics/4_itembox cursor.png", TexturePath.ConfigItemBoxCursor);
            Assert.Equal("Graphics/4_Description Panel.png", TexturePath.ConfigDescriptionPanel);
        }

        [Fact]
        public void GetAllTexturePaths_ShouldContainConfigPaths()
        {
            var paths = TexturePath.GetAllTexturePaths();
            Assert.Contains(TexturePath.ConfigBackground, paths);
            Assert.Contains(TexturePath.ConfigMenuPanel, paths);
            Assert.Contains(TexturePath.ConfigDescriptionPanel, paths);
        }

        [Fact]
        public void GetPanelTextures_ShouldContainConfigPanels_ButNotBackground()
        {
            var paths = TexturePath.GetPanelTextures();
            Assert.Contains(TexturePath.ConfigMenuPanel, paths);
            Assert.Contains(TexturePath.ConfigItemBox, paths);
            Assert.DoesNotContain(TexturePath.ConfigBackground, paths);
        }

        #endregion
    }
}
