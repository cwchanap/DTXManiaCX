using System;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage
{
    /// <summary>
    /// The result-screen song title/artist draw at NX-absolute Y positions that
    /// cross the CX Neon jacket panel's bottom border; skins may shift them via
    /// "Result.TitleY" / "Result.ArtistY". Themeless (NX) skins keep NX values.
    /// </summary>
    [Trait("Category", "Unit")]
    public class ResultScreenRendererThemeLayoutTests
    {
        [Fact]
        public void ResolveTitlePosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.SongInfo.TitlePosition,
                ResultScreenRenderer.ResolveTitlePosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveTitlePosition_WithThemedY_ShouldShiftYOnly()
        {
            var theme = SkinTheme.Parse(new[] { "Result.TitleY=642" });

            var pos = ResultScreenRenderer.ResolveTitlePosition(theme);

            Assert.Equal(new Vector2(ResultUILayout.SongInfo.TitlePosition.X, 642f), pos);
        }

        [Fact]
        public void ResolveArtistPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.SongInfo.ArtistPosition,
                ResultScreenRenderer.ResolveArtistPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveArtistPosition_WithThemedY_ShouldShiftYOnly()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ArtistY=674" });

            var pos = ResultScreenRenderer.ResolveArtistPosition(theme);

            Assert.Equal(new Vector2(ResultUILayout.SongInfo.ArtistPosition.X, 674f), pos);
        }

        [Fact]
        public void ResolveLevelPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.SkillPanel.LevelPosition,
                ResultScreenRenderer.ResolveLevelPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveLevelPosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.LevelX=268", "Result.LevelY=516" });

            Assert.Equal(new Vector2(268f, 516f), ResultScreenRenderer.ResolveLevelPosition(theme));
        }

        [Fact]
        public void ResolvePlayingSkillPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.SkillPanel.PlayingSkillPosition,
                ResultScreenRenderer.ResolvePlayingSkillPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlayingSkillPosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PlayingSkillX=268", "Result.PlayingSkillY=546" });

            Assert.Equal(new Vector2(268f, 546f), ResultScreenRenderer.ResolvePlayingSkillPosition(theme));
        }

        [Fact]
        public void ResolveFailedTextPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.ResultPlate.FailedTextPosition,
                ResultScreenRenderer.ResolveFailedTextPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveFailedTextPosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.FailedTextX=330", "Result.FailedTextY=130" });

            Assert.Equal(new Vector2(330f, 130f), ResultScreenRenderer.ResolveFailedTextPosition(theme));
        }

        [Fact]
        public void ResolveScorePosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.Score.Position,
                ResultScreenRenderer.ResolveScorePosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveScorePosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ScoreX=268", "Result.ScoreY=263" });

            Assert.Equal(new Vector2(268f, 263f), ResultScreenRenderer.ResolveScorePosition(theme));
        }

        [Fact]
        public void ResolveRankBadgePosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.Rank.BadgePosition,
                ResultScreenRenderer.ResolveRankBadgePosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveRankBadgePosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.RankBadgeX=980", "Result.RankBadgeY=25" });

            Assert.Equal(new Vector2(980f, 25f), ResultScreenRenderer.ResolveRankBadgePosition(theme));
        }

        [Fact]
        public void ResolvePlatePosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.ResultPlate.Position,
                ResultScreenRenderer.ResolvePlatePosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlatePosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PlateX=340", "Result.PlateY=30" });

            Assert.Equal(new Vector2(340f, 30f), ResultScreenRenderer.ResolvePlatePosition(theme));
        }

        [Fact]
        public void ResolveLargeFontSize_WithEmptyTheme_ShouldKeepNxSize()
        {
            Assert.Equal(ResultUILayout.Fonts.Large,
                ResultScreenRenderer.ResolveLargeFontSize(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveLargeFontSize_WithThemedSize_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.FontLarge=24" });

            Assert.Equal(24, ResultScreenRenderer.ResolveLargeFontSize(theme));
        }

        [Fact]
        public void ResolveNormalFontSize_WithEmptyTheme_ShouldKeepNxSize()
        {
            Assert.Equal(ResultUILayout.Fonts.Normal,
                ResultScreenRenderer.ResolveNormalFontSize(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveNormalFontSize_WithThemedSize_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.FontNormal=18" });

            Assert.Equal(18, ResultScreenRenderer.ResolveNormalFontSize(theme));
        }

        [Fact]
        public void ResolveGameSkillPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.SkillPanel.GameSkillPosition,
                ResultScreenRenderer.ResolveGameSkillPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveGameSkillPosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.GameSkillX=268", "Result.GameSkillY=628" });

            Assert.Equal(new Vector2(268f, 628f), ResultScreenRenderer.ResolveGameSkillPosition(theme));
        }

        [Fact]
        public void ResolveJacketPanelPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.Jacket.PanelPosition,
                ResultScreenRenderer.ResolveJacketPanelPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveJacketPanelPosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.JacketPanelX=467", "Result.JacketPanelY=260" });

            Assert.Equal(new Vector2(467f, 260f), ResultScreenRenderer.ResolveJacketPanelPosition(theme));
        }

        [Fact]
        public void ResolveJacketPanelRightX_WithRealPanelTexture_ShouldUseTextureWidth()
        {
            var panel = new Mock<ITexture>();
            panel.SetupGet(t => t.Width).Returns(400);
            panel.SetupGet(t => t.Height).Returns(380);

            // 467 + a skin's wider 400px panel → right edge 867.
            var theme = SkinTheme.Parse(new[] { "Result.JacketPanelX=467" });
            Assert.Equal(867, ResultScreenRenderer.ResolveJacketPanelRightX(theme, panel.Object));
        }

        [Fact]
        public void ResolveJacketPanelRightX_WithFallbackOrMissingPanel_ShouldUseAuthoredWidth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.JacketPanelX=467" });

            // 467 + authored 349px panel → right edge 816, matching the real
            // bundled panel so a failed decode cannot collapse the envelope.
            Assert.Equal(816, ResultScreenRenderer.ResolveJacketPanelRightX(theme, null));

            var fallback = new Mock<ITexture>();
            fallback.SetupGet(t => t.Width).Returns(1);
            fallback.SetupGet(t => t.Height).Returns(1);
            Assert.Equal(816, ResultScreenRenderer.ResolveJacketPanelRightX(theme, fallback.Object));
        }

        [Fact]
        public void ResolveJacketPreviewPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(
                new Vector2(
                    ResultUILayout.Jacket.PreviewDestination.X,
                    ResultUILayout.Jacket.PreviewDestination.Y),
                ResultScreenRenderer.ResolveJacketPreviewPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveJacketPreviewPosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.JacketPreviewX=519", "Result.JacketPreviewY=311" });

            Assert.Equal(new Vector2(519f, 311f), ResultScreenRenderer.ResolveJacketPreviewPosition(theme));
        }

        [Fact]
        public void ResolveNewRecordPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(ResultUILayout.NewRecord.BadgePosition,
                ResultScreenRenderer.ResolveNewRecordPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveNewRecordPosition_WithThemedXY_ShouldShiftBoth()
        {
            var theme = SkinTheme.Parse(new[] { "Result.NewRecordX=340", "Result.NewRecordY=642" });

            Assert.Equal(new Vector2(340f, 642f), ResultScreenRenderer.ResolveNewRecordPosition(theme));
        }

        [Fact]
        public void ResolveTitleCenterX_WithEmptyTheme_ShouldBeDisabled()
        {
            Assert.Equal(0, ResultScreenRenderer.ResolveTitleCenterX(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveTitleCenterX_WithThemedValue_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.TitleCenterX=640" });

            Assert.Equal(640, ResultScreenRenderer.ResolveTitleCenterX(theme));
        }

        [Fact]
        public void ResolveArtistCenterX_WithEmptyTheme_ShouldBeDisabled()
        {
            Assert.Equal(0, ResultScreenRenderer.ResolveArtistCenterX(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveArtistCenterX_WithThemedValue_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ArtistCenterX=640" });

            Assert.Equal(640, ResultScreenRenderer.ResolveArtistCenterX(theme));
        }

        [Fact]
        public void ApplyCenterX_WithZeroCenter_ShouldKeepLeftAlignedX()
        {
            Assert.Equal(500f, ResultScreenRenderer.ApplyCenterX(500f, 0, 200f));
        }

        [Fact]
        public void ApplyCenterX_WithCenter_ShouldCenterTextOnAxis()
        {
            Assert.Equal(540f, ResultScreenRenderer.ApplyCenterX(500f, 640, 200f));
        }

        [Fact]
        public void ResolveNormalFontScale_WithEmptyTheme_ShouldBeUnscaled()
        {
            Assert.Equal(1.0f, ResultScreenRenderer.ResolveNormalFontScale(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveNormalFontScale_WithThemedPercent_ShouldScaleDown()
        {
            var theme = SkinTheme.Parse(new[] { "Result.FontNormalScale=75" });

            Assert.Equal(0.75f, ResultScreenRenderer.ResolveNormalFontScale(theme));
        }

        [Fact]
        public void ResolveScoreScale_WithEmptyTheme_ShouldBeUnscaled()
        {
            Assert.Equal(1.0f, ResultScreenRenderer.ResolveScoreScale(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveScoreScale_WithThemedPercent_ShouldScaleDown()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ScoreScale=75" });

            Assert.Equal(0.75f, ResultScreenRenderer.ResolveScoreScale(theme));
        }

        [Fact]
        public void ResolveScoreColor_WithEmptyTheme_ShouldKeepNxWhite()
        {
            Assert.Equal(Color.White, ResultScreenRenderer.ResolveScoreColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveScoreColor_WithThemedColor_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ScoreText=#22D3EE" });

            Assert.Equal(new Color(0x22, 0xD3, 0xEE), ResultScreenRenderer.ResolveScoreColor(theme));
        }

        [Fact]
        public void ResolveValueRightX_WithEmptyTheme_ShouldBeDisabled()
        {
            Assert.Equal(0, ResultScreenRenderer.ResolveValueRightX(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveValueRightX_WithThemedEdge_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ValueRightX=421" });

            Assert.Equal(421, ResultScreenRenderer.ResolveValueRightX(theme));
        }

        [Fact]
        public void ResolveCountRightX_WithEmptyTheme_ShouldBeDisabled()
        {
            Assert.Equal(0, ResultScreenRenderer.ResolveCountRightX(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveCountRightX_WithThemedEdge_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.CountRightX=336" });

            Assert.Equal(336, ResultScreenRenderer.ResolveCountRightX(theme));
        }

        [Fact]
        public void ResolvePercentRightX_WithEmptyTheme_ShouldBeDisabled()
        {
            Assert.Equal(0, ResultScreenRenderer.ResolvePercentRightX(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePercentRightX_WithThemedEdge_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PercentRightX=421" });

            Assert.Equal(421, ResultScreenRenderer.ResolvePercentRightX(theme));
        }

        [Fact]
        public void ApplyRightX_WithZeroEdge_ShouldKeepLeftAlignedX()
        {
            Assert.Equal(500f, ResultScreenRenderer.ApplyRightX(500f, 0, 60f));
        }

        [Fact]
        public void ApplyRightX_WithEdge_ShouldAnchorTextRightEdge()
        {
            Assert.Equal(361f, ResultScreenRenderer.ApplyRightX(500f, 421, 60f));
        }

        [Fact]
        public void ResolveCountColor_WithEmptyTheme_ShouldKeepNxWhite()
        {
            Assert.Equal(Color.White, ResultScreenRenderer.ResolveCountColor(SkinTheme.Empty, "Perfect"));
        }

        [Fact]
        public void ResolveCountColor_WithThemedJudgement_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PerfectText=#FACC15" });

            Assert.Equal(new Color(0xFA, 0xCC, 0x15), ResultScreenRenderer.ResolveCountColor(theme, "Perfect"));
        }

        [Fact]
        public void ResolveCountColor_WithThemedComboKey_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ComboText=#22D3EE" });

            Assert.Equal(new Color(0x22, 0xD3, 0xEE), ResultScreenRenderer.ResolveCountColor(theme, "Combo"));
        }

        [Fact]
        public void ResolvePercentColor_WithEmptyTheme_ShouldKeepNxWhite()
        {
            Assert.Equal(Color.White, ResultScreenRenderer.ResolvePercentColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePercentColor_WithThemedColor_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PercentText=#94A3B8" });

            Assert.Equal(new Color(0x94, 0xA3, 0xB8), ResultScreenRenderer.ResolvePercentColor(theme));
        }

        [Fact]
        public void ResolveValueColor_WithEmptyTheme_ShouldKeepHistoricalWhite()
        {
            // The code default stays white so themeless/third-party skins with
            // dark panel art keep readable digits; the NX default skin pins
            // charcoal via System/Theme.ini for its bright panel artwork.
            Assert.Equal(Color.White, ResultScreenRenderer.ResolveValueColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveValueColor_WithNxThemePin_ShouldUseCharcoal()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ValueText=#303030" });

            Assert.Equal(new Color(0x30, 0x30, 0x30), ResultScreenRenderer.ResolveValueColor(theme));
        }

        [Fact]
        public void ResolveValueColor_WithThemedColor_ShouldUseThemedValue()
        {
            // Level / play / skill were hardcoded white, which outshines a themed
            // primary step and makes them louder than the score.
            var theme = SkinTheme.Parse(new[] { "Result.ValueText=#DBEBF0" });

            Assert.Equal(new Color(0xDB, 0xEB, 0xF0), ResultScreenRenderer.ResolveValueColor(theme));
        }

        [Fact]
        public void ResolveTitleColor_WithEmptyTheme_ShouldKeepNxWhite()
        {
            Assert.Equal(Color.White, ResultScreenRenderer.ResolveTitleColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveTitleColor_WithThemedColor_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.TitleText=#F1F5F9" });

            Assert.Equal(new Color(0xF1, 0xF5, 0xF9), ResultScreenRenderer.ResolveTitleColor(theme));
        }

        [Fact]
        public void ResolveArtistColor_WithEmptyTheme_ShouldKeepNxLightGray()
        {
            Assert.Equal(Color.LightGray, ResultScreenRenderer.ResolveArtistColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveArtistColor_WithThemedColor_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ArtistText=#CBD5E1" });

            Assert.Equal(new Color(0xCB, 0xD5, 0xE1), ResultScreenRenderer.ResolveArtistColor(theme));
        }

        [Fact]
        public void ResolveValueFontFamily_WithEmptyTheme_ShouldBeDisabled()
        {
            Assert.Equal(string.Empty, ResultScreenRenderer.ResolveValueFontFamily(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveValueFontFamily_WithThemedFamily_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.FontValueFamily=Orbitron" });

            Assert.Equal("Orbitron", ResultScreenRenderer.ResolveValueFontFamily(theme));
        }

        [Fact]
        public void ResolveValueFontSize_WithEmptyTheme_ShouldDefaultTo18()
        {
            Assert.Equal(18, ResultScreenRenderer.ResolveValueFontSize(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveValueFontSize_WithThemedSize_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.FontValueSize=20" });

            Assert.Equal(20, ResultScreenRenderer.ResolveValueFontSize(theme));
        }

        [Fact]
        public void ResolveCountFontSize_WithEmptyTheme_ShouldDefaultTo14()
        {
            Assert.Equal(14, ResultScreenRenderer.ResolveCountFontSize(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveCountFontSize_WithThemedSize_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.FontValueSmallSize=13" });

            Assert.Equal(13, ResultScreenRenderer.ResolveCountFontSize(theme));
        }

        [Fact]
        public void ResolveCountYOffset_WithEmptyTheme_ShouldBeZero()
        {
            Assert.Equal(0, ResultScreenRenderer.ResolveCountYOffset(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveCountYOffset_WithThemedOffset_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.CountYOffset=3" });

            Assert.Equal(3, ResultScreenRenderer.ResolveCountYOffset(theme));
        }

        [Fact]
        public void ResolveLevelLabelRightX_WithEmptyTheme_ShouldBeHidden()
        {
            // 0 = the difficulty-tier name is not drawn (NX behavior).
            Assert.Equal(0, ResultScreenRenderer.ResolveLevelLabelRightX(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveLevelLabelRightX_WithThemedEdge_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.LevelLabelRightX=360" });

            Assert.Equal(360, ResultScreenRenderer.ResolveLevelLabelRightX(theme));
        }

        [Fact]
        public void ResolveLevelLabelColor_WithEmptyTheme_ShouldBeLightGray()
        {
            Assert.Equal(Color.LightGray,
                ResultScreenRenderer.ResolveLevelLabelColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveLevelLabelColor_WithThemedColor_ShouldUseThemedValue()
        {
            var theme = SkinTheme.Parse(new[] { "Result.LevelLabelText=#94A3B8" });

            Assert.Equal(new Color(0x94, 0xA3, 0xB8),
                ResultScreenRenderer.ResolveLevelLabelColor(theme));
        }

        [Fact]
        public void ResolveLevelColor_WithEmptyTheme_ShouldKeepHistoricalWhite()
        {
            Assert.Equal(Color.White, ResultScreenRenderer.ResolveLevelColor(SkinTheme.Empty));
        }

        [Fact]
        public void ResolveLevelColor_WithoutLevelKey_ShouldInheritValueColor()
        {
            // Skins that styled the level via Result.ValueText (e.g. CX Neon's
            // #DBEBF0) keep it — the level key is an opt-in split, not a reset.
            var theme = SkinTheme.Parse(new[] { "Result.ValueText=#DBEBF0" });

            Assert.Equal(new Color(0xDB, 0xEB, 0xF0), ResultScreenRenderer.ResolveLevelColor(theme));
        }

        [Fact]
        public void ResolveLevelColor_WithNxThemePins_ShouldUseLightLevelOnDarkBand()
        {
            // The NX skin pairs charcoal judgement values with a light level:
            // the level is drawn on the panel's dark header band, not the
            // bright bars the charcoal is tuned for.
            var theme = SkinTheme.Parse(new[] { "Result.ValueText=#303030", "Result.LevelText=#FFFFFF" });

            Assert.Equal(Color.White, ResultScreenRenderer.ResolveLevelColor(theme));
            Assert.Equal(new Color(0x30, 0x30, 0x30), ResultScreenRenderer.ResolveValueColor(theme));
        }

        [Fact]
        public void ResolvePlaybackGroupOrigin_WithEmptyTheme_ShouldKeepNxOrigin()
        {
            Assert.Equal(ResultUILayout.PlaybackPresentation.GroupOrigin,
                ResultScreenRenderer.ResolvePlaybackGroupOrigin(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlaybackGroupOrigin_WithThemedXOnly_ShouldShiftXOnly()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PlaybackInfoX=830" });

            var origin = ResultScreenRenderer.ResolvePlaybackGroupOrigin(theme);

            Assert.Equal(new Vector2(830f, ResultUILayout.PlaybackPresentation.GroupOrigin.Y), origin);
        }

        [Fact]
        public void ResolvePlaybackGroupOrigin_WithThemedYOnly_ShouldShiftYOnly()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PlaybackInfoY=310" });

            var origin = ResultScreenRenderer.ResolvePlaybackGroupOrigin(theme);

            Assert.Equal(new Vector2(ResultUILayout.PlaybackPresentation.GroupOrigin.X, 310f), origin);
        }

        [Fact]
        public void ResolvePlaybackProfilePosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(new Vector2(30f, 108f),
                ResultScreenRenderer.ResolvePlaybackProfilePosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlaybackScoreBucketPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(new Vector2(30f, 134f),
                ResultScreenRenderer.ResolvePlaybackScoreBucketPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlaybackScoreBucketPosition_WithThemedXY_ShouldShiftWholeGroup()
        {
            // CX Neon pins the legacy (830,310) group via theme keys.
            var theme = SkinTheme.Parse(new[] { "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310" });

            Assert.Equal(new Vector2(830f, 336f),
                ResultScreenRenderer.ResolvePlaybackScoreBucketPosition(theme));
        }

        [Fact]
        public void ResolvePlaybackSaveStatusPosition_WithEmptyTheme_ShouldKeepNxPosition()
        {
            Assert.Equal(new Vector2(30f, 168f),
                ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlaybackSaveGuidanceBounds_WithEmptyTheme_ShouldKeepNxBounds()
        {
            // Width is capped so wrapped glyphs stay inside the backdrop: the
            // FAILED banner clamps the backdrop at X=420, leaving 30..414 for text.
            Assert.Equal(new Rectangle(30, 195, 384, 54),
                ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(SkinTheme.Empty));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ResolvePlaybackSaveGuidanceBounds_ShouldStayInsideBackdrop(bool themedOrigin)
        {
            var theme = themedOrigin
                ? SkinTheme.Parse(new[] { "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310" })
                : SkinTheme.Empty;

            var guidance = ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(theme);
            var backdrop = ResultScreenRenderer.ResolvePlaybackBackdropBounds(theme, hasGuidance: true);
            var pad = ResultUILayout.PlaybackPresentation.BackdropPadding;

            Assert.True(guidance.Left >= backdrop.Left + pad,
                $"guidance left {guidance.Left} inside backdrop {backdrop} minus pad {pad}");
            Assert.True(guidance.Right <= backdrop.Right - pad,
                $"guidance right {guidance.Right} escapes backdrop {backdrop} minus pad {pad}");
            Assert.True(guidance.Top >= backdrop.Top + pad,
                $"guidance top {guidance.Top} inside backdrop {backdrop} minus pad {pad}");
            Assert.True(guidance.Bottom <= backdrop.Bottom - pad,
                $"guidance bottom {guidance.Bottom} escapes backdrop {backdrop} minus pad {pad}");
        }

        [Fact]
        public void ResolvePlaybackSaveGuidanceBounds_WithThemedXY_ShouldShiftWholeGroup()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310" });

            Assert.Equal(new Rectangle(830, 397, 420, 54),
                ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(theme));
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WithoutGuidance_ShouldCoverRowsOnly()
        {
            var bounds = ResultScreenRenderer.ResolvePlaybackBackdropBounds(SkinTheme.Empty, hasGuidance: false);

            // Origin (30,108) + 6px margin, capped at FAILED X=420.
            Assert.Equal(new Rectangle(24, 102, 396, 99), bounds);
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WithGuidance_ShouldCoverGuidanceBlock()
        {
            var bounds = ResultScreenRenderer.ResolvePlaybackBackdropBounds(SkinTheme.Empty, hasGuidance: true);

            // Extends over the guidance block (87 + 54) only when present.
            Assert.Equal(new Rectangle(24, 102, 396, 153), bounds);
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WithHitTimingOnly_ShouldCoverTimingRow()
        {
            var bounds = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
                SkinTheme.Empty, hasGuidance: false, hasHitTiming: true);

            // The timing row sits in the guidance slot (87) and is one row tall.
            Assert.Equal(new Vector2(30, 195), ResultScreenRenderer.ResolvePlaybackHitTimingPosition(SkinTheme.Empty));
            Assert.Equal(new Rectangle(24, 102, 396, 126), bounds);
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WithGuidanceAndHitTiming_ShouldCoverGuidanceOnly()
        {
            Assert.Equal(
                ResultScreenRenderer.ResolvePlaybackBackdropBounds(SkinTheme.Empty, hasGuidance: true),
                ResultScreenRenderer.ResolvePlaybackBackdropBounds(SkinTheme.Empty, hasGuidance: true, hasHitTiming: true));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ResolvePlaybackBackdropBounds_ShouldNotIntersectFailedBanner(bool cxNeon, bool hasGuidance)
        {
            var theme = cxNeon
                ? SkinTheme.Parse(new[] { "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310",
                    "Result.FailedTextX=601", "Result.FailedTextY=100" })
                : SkinTheme.Empty;
            var position = ResultScreenRenderer.ResolveFailedTextPosition(theme);
            var failedBanner = new Rectangle((int)position.X, (int)position.Y, 200, 60);

            var backdrop = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
                theme, hasGuidance, failedBannerHeight: failedBanner.Height);

            Assert.False(backdrop.Intersects(failedBanner), $"{backdrop} intersects FAILED {failedBanner}");
        }

        [Fact]
        public void ResolvePlaybackSaveGuidanceBounds_WhenFailedBannerClearsBackdropVertically_ShouldKeepFullWidth()
        {
            // A FAILED banner parked below the group cannot collide with the
            // plate, so its X edge must not narrow the backdrop or the guidance.
            var theme = SkinTheme.Parse(new[]
            {
                "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310",
                "Result.FailedTextX=900", "Result.FailedTextY=500"
            });
            const float bannerHeight = 60f;

            var backdrop = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
                theme, hasGuidance: true, failedBannerHeight: bannerHeight);
            var guidance = ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(
                theme, failedBannerHeight: bannerHeight);

            Assert.Equal(new Rectangle(824, 304, 432, 153), backdrop);
            Assert.Equal(new Rectangle(830, 397, 420, 54), guidance);
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WhenFailedBannerOverlapsVertically_ShouldCapAtBannerX()
        {
            // Same geometry but the banner's span crosses the plate: the cap
            // still applies so glyphs stay off the unscrimmed banner.
            var theme = SkinTheme.Parse(new[]
            {
                "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310",
                "Result.FailedTextX=900", "Result.FailedTextY=330"
            });
            const float bannerHeight = 60f;

            var backdrop = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
                theme, hasGuidance: true, failedBannerHeight: bannerHeight);
            var guidance = ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(
                theme, failedBannerHeight: bannerHeight);

            Assert.Equal(new Rectangle(824, 304, 76, 153), backdrop);
            Assert.Equal(64, guidance.Width);
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WhenResultNotFailed_ShouldNotCapAtBannerPosition()
        {
            // The FAILED banner is only drawn on failed results; on a cleared
            // result (which can still carry a failed save) its position must
            // not narrow the plate.
            var bounds = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
                SkinTheme.Empty, hasGuidance: true, plateKind: ResultPlateKind.StageCleared);

            Assert.Equal(new Rectangle(24, 102, 432, 153), bounds);
        }

        [Fact]
        public void ResolvePlaybackSaveGuidanceBounds_WhenResultNotFailed_ShouldKeepFullWidth()
        {
            // Same cleared-result case for the wrap rectangle derived from the
            // backdrop: the full 420px block is available again.
            Assert.Equal(new Rectangle(30, 195, 420, 54),
                ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(
                    SkinTheme.Empty, plateKind: ResultPlateKind.StageCleared));
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WhenResultFailed_ShouldStillCapAtBannerPosition()
        {
            // Control case: on a failed result the banner is drawn, so the NX
            // position cap stays — same geometry as the pre-parameter behavior.
            var bounds = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
                SkinTheme.Empty, hasGuidance: true, plateKind: ResultPlateKind.Failed);

            Assert.Equal(new Rectangle(24, 102, 396, 153), bounds);
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WithNxOriginAndGuidance_ShouldClearSkillPanelTop()
        {
            var bounds = ResultScreenRenderer.ResolvePlaybackBackdropBounds(SkinTheme.Empty, hasGuidance: true);

            Assert.True(bounds.Bottom < (int)ResultUILayout.SkillPanel.PanelPosition.Y,
                $"backdrop bottom {bounds.Bottom} must stay above the skill panel top " +
                $"{(int)ResultUILayout.SkillPanel.PanelPosition.Y}");
        }

        [Fact]
        public void ResolvePlaybackBackdropBounds_WithThemedOrigin_ShouldShiftWholeGroup()
        {
            var theme = SkinTheme.Parse(new[] { "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310" });

            var bounds = ResultScreenRenderer.ResolvePlaybackBackdropBounds(theme, hasGuidance: false);

            Assert.Equal(new Rectangle(824, 304, 432, 99), bounds);
        }

        [Fact]
        public void SkillPanel_DefaultValueRows_ShouldSeparateGlyphBounds()
        {
            // NX has no dedicated value font: DrawModelText uses the normal font/scale.
            var theme = SkinTheme.Empty;
            var (assetName, _, _) = ManagedFont.GetBestSpriteFontAssetName(
                theme.GetSongTitleFontFamily(), ResultScreenRenderer.ResolveNormalFontSize(theme), FontStyle.Regular);
            var lineHeight = SpriteFontXnb.ReadLineSpacing(Path.Combine(AppContext.BaseDirectory, "Content", assetName + ".xnb"))
                * ResultScreenRenderer.ResolveNormalFontScale(theme);
            var levelToSkill = ResultUILayout.SkillPanel.PlayingSkillPosition.Y
                - ResultUILayout.SkillPanel.LevelPosition.Y;
            var skillToGameSkill = ResultUILayout.SkillPanel.GameSkillPosition.Y
                - ResultUILayout.SkillPanel.PlayingSkillPosition.Y;

            Assert.True(levelToSkill >= lineHeight,
                $"level/playing-skill rows overlap glyph bounds: ΔY={levelToSkill} < {assetName} line height {lineHeight}");
            Assert.True(skillToGameSkill >= lineHeight,
                $"playing-skill/game-skill rows overlap glyph bounds: ΔY={skillToGameSkill} < {assetName} line height {lineHeight}");
        }

        [Fact]
        public void ResolveCenteredCaptionMaxWidth_WithCxGeometry_ShouldFitBetweenValueColumnAndPanelEdge()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ValueRightX=421" });

            // CX Neon jacket panel: X=467 + 349px wide → right edge 816.
            // Centered at 640 the caption may span [421, 816] → half-width
            // min(640-421, 816-640)=176 → 352px total.
            Assert.Equal(352f,
                ResultScreenRenderer.ResolveCenteredCaptionMaxWidth(theme, 640, 816));
        }

        [Fact]
        public void ResolveCenteredCaptionMaxWidth_WithoutValueColumn_ShouldBoundByPanelLeftEdge()
        {
            var theme = SkinTheme.Parse(new[] { "Result.JacketPanelX=500" });

            // No Result.ValueRightX → the panel's own left edge is the left
            // bound so the caption still stays inside its scrim:
            // min(640-500, 816-640)*2 = 280.
            Assert.Equal(280f,
                ResultScreenRenderer.ResolveCenteredCaptionMaxWidth(theme, 640, 816));
        }

        [Fact]
        public void ResolveCenteredCaptionMaxWidth_WhenCenterOutsideEnvelope_ShouldClampToZero()
        {
            var theme = SkinTheme.Parse(new[] { "Result.ValueRightX=421" });

            // A centering axis left of the value column has no room at all.
            Assert.Equal(0f,
                ResultScreenRenderer.ResolveCenteredCaptionMaxWidth(theme, 300, 816));
        }

    }
}
