using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.UI
{
    /// <summary>
    /// NX parity for the song select, loading and result screens: an unthemed skin
    /// (any NX skin folder) gets the NX layout, and the bundled CX Neon Theme.ini
    /// pins every value it overrides so its look is unchanged.
    /// </summary>
    [Trait("Category", "UI")]
    public class NxScreenParityTests
    {
        private static ISkinTheme Theme(params string[] lines) => SkinTheme.Parse(lines);

        private static ISkinTheme NeonTheme() =>
            SkinTheme.Load(Path.Combine(FindRepoRoot(), "System", "Theme.ini"));

        #region Song select

        [Fact]
        public void SongListBarX_WithoutTheme_ShouldUseNxColumns()
        {
            Assert.Equal(665, SongListDisplay.ResolveSelectedBarX(SkinTheme.Empty));
            Assert.Equal(673, SongListDisplay.ResolveUnselectedBarX(SkinTheme.Empty));
        }

        [Fact]
        public void SongListBackdrop_WithoutTheme_ShouldBeTransparent()
        {
            Assert.Equal(Color.Transparent, SongListDisplay.ResolveListBackdropColor(SkinTheme.Empty));
        }

        [Theory]
        [InlineData('0', 0, 0)]
        [InlineData('5', 80, 0)]
        [InlineData('6', 0, 16)]
        [InlineData('9', 48, 16)]
        [InlineData('/', 96, 0)]
        public void GetItemNumberSource_ShouldMatchNxCounterSheet(char ch, int x, int y)
        {
            Assert.Equal(new Rectangle(x, y, 16, 16), SongListDisplay.GetItemNumberSource(ch));
        }

        [Fact]
        public void GetItemNumberSource_WithUnknownCharacter_ShouldBeNull()
        {
            Assert.Null(SongListDisplay.GetItemNumberSource('x'));
        }

        [Fact]
        public void GetCommentBarText_ShouldUseNxNodeComments()
        {
            Assert.Equal("Enter into the BOX.",
                SongListDisplay.GetCommentBarText(new SongListNode { Type = NodeType.Box }, 0));
            Assert.Equal("Exit from the BOX.",
                SongListDisplay.GetCommentBarText(new SongListNode { Type = NodeType.BackBox }, 0));
            Assert.Equal(
                "Random select from the songs in this list.",
                SongListDisplay.GetCommentBarText(new SongListNode { Type = NodeType.Random }, 2));
        }

        [Fact]
        public void GetCommentBarText_ForScore_ShouldUseSongComment()
        {
            var node = new SongListNode
            {
                Type = NodeType.Score,
                DatabaseSong = new DTXMania.Game.Lib.Song.Entities.Song { Title = "T", Comment = "Hello" }
            };

            Assert.Equal("Hello", SongListDisplay.GetCommentBarText(node, 0));
        }

        [Fact]
        public void BpmPlate_WithoutTheme_ShouldUseNxPositions()
        {
            Assert.Equal(new Vector2(32, 258), SongStatusPanel.ResolveBpmPlatePosition(SkinTheme.Empty));
            Assert.Equal(100, SongStatusPanel.ResolveBpmLengthTextX(SkinTheme.Empty));
            Assert.Equal(103, SongStatusPanel.ResolveBpmValueTextX(SkinTheme.Empty));
        }

        [Fact]
        public void DifficultyLabelStyle_ShouldDefaultToNxRow()
        {
            Assert.False(SongStatusPanel.UsesCellDifficultyLabels(SkinTheme.Empty));
            Assert.True(SongStatusPanel.UsesCellDifficultyLabels(Theme("SongSelect.DifficultyLabelStyle=Cell")));
        }

        [Theory]
        [InlineData(' ', false, 0, 0)]
        [InlineData('A', false, 8, 32)]
        [InlineData('A', true, 8, 160)]
        [InlineData('~', false, 112, 80)]
        public void GetConsoleGlyphSource_ShouldMatchNxConsoleFont(char ch, bool red, int x, int y)
        {
            Assert.Equal(new Rectangle(x, y, 8, 16), SongStatusPanel.GetConsoleGlyphSource(ch, red));
        }

        [Fact]
        public void GetConsoleGlyphSource_OutsidePrintableAscii_ShouldBeNull()
        {
            Assert.Null(SongStatusPanel.GetConsoleGlyphSource('あ', false));
        }

        [Fact]
        public void GetDifficultyRowLabels_ShouldTakeEachRowsLabel()
        {
            var grid = new SongStatusPanel.ChartLevelInfo?[5, 3];
            grid[0, 0] = new SongStatusPanel.ChartLevelInfo { Chart = new SongChart { DifficultyLabel = "BASIC" } };
            grid[3, 1] = new SongStatusPanel.ChartLevelInfo { Chart = new SongChart { DifficultyLabel = " MASTER " } };

            Assert.Equal(new[] { "BASIC", "", "", "MASTER", "" }, SongStatusPanel.GetDifficultyRowLabels(grid));
        }

        [Fact]
        public void IconTabs_DefaultPositionLeavesRoomForActiveUnderline()
        {
            var theme = SkinTheme.Parse(new[] { "Arcade.Icons=true" });
            var origin = SongSelectionStage.ResolveTabStripPosition(theme);
            Assert.True(origin.Y + SongSelectionUILayout.Tabs.IconSize +
                SongSelectionUILayout.Tabs.UnderlineHeight <= 720);
        }

        [Fact]
        public void SongSelectExtras_WithoutTheme_ShouldStayHiddenLikeNx()
        {
            Assert.False(SongSelectionStage.ResolveShowBreadcrumb(SkinTheme.Empty));
            Assert.False(SongSelectionStage.ShouldShowPlaybackProfile(SkinTheme.Empty, 100, 0));
            Assert.True(SongSelectionStage.ShouldShowPlaybackProfile(SkinTheme.Empty, 75, 0));
            Assert.True(SongSelectionStage.ShouldShowPlaybackProfile(SkinTheme.Empty, 100, 2));
            Assert.True(SongSelectionStage.DrawsHeaderPanelsInFront(SkinTheme.Empty));
            Assert.Equal(new Vector2(40, 690), SongSelectionStage.ResolveTabStripPosition(SkinTheme.Empty));
            Assert.True(SongListDisplay.ResolveShowNodeComments(SkinTheme.Empty));
        }

        #endregion

        #region Loading (transition) screen

        [Fact]
        public void Transition_WithoutTheme_ShouldUseNxLayout()
        {
            Assert.Equal(102, SongTransitionStage.ResolveDifficultySpriteY(SkinTheme.Empty));
            Assert.Equal(new Vector2(190, 360), SongTransitionStage.ResolveArtistPosition(SkinTheme.Empty));
            Assert.True(SongTransitionStage.UsesEdgeTitleStyle(SkinTheme.Empty));
            Assert.True(SongTransitionStage.UsesBitmapLevelDigits(SkinTheme.Empty));
            Assert.False(SongTransitionStage.ShouldShowPlaybackProfile(SkinTheme.Empty, 100, 0));
            Assert.True(SongTransitionStage.ShouldShowPlaybackProfile(SkinTheme.Empty, 120, 0));

            var center = SongTransitionStage.ResolveJacketCenter(SkinTheme.Empty);
            Assert.Equal(819.74f, center.X, 2);
            Assert.Equal(239.64f, center.Y, 2);
        }

        [Fact]
        public void Transition_NxJacketCenter_ShouldMatchNxMatrix()
        {
            // NX: Translation(206, 66) then RotationZ(0.28) about the screen centre, y up.
            double c = Math.Cos(0.28), s = Math.Sin(0.28);
            double x = 206 * c - 66 * s;
            double y = 206 * s + 66 * c;

            var center = SongTransitionUILayout.PreviewImage.NxCenter;
            Assert.Equal(640 + x, center.X, 1);
            Assert.Equal(360 - y, center.Y, 1);
        }

        [Theory]
        [InlineData("9.60", "9", "60")]
        [InlineData("10.05", "10", "05")]
        public void SplitLevelText_ShouldSplitIntegerAndDecimals(string text, string integer, string decimals)
        {
            Assert.Equal((integer, decimals), SongTransitionStage.SplitLevelText(text));
        }

        [Fact]
        public void SplitLevelText_ForUnratedChart_ShouldBeNull()
        {
            Assert.Null(SongTransitionStage.SplitLevelText("--"));
        }

        [Fact]
        public void GetLargeDigitSource_ShouldMatchNxLevelSheet()
        {
            Assert.Equal(new Rectangle(0, 0, 100, 130), SongTransitionStage.GetLargeDigitSource('0'));
            Assert.Equal(new Rectangle(700, 0, 100, 130), SongTransitionStage.GetLargeDigitSource('7'));
            Assert.Null(SongTransitionStage.GetLargeDigitSource('.'));
        }

        #endregion

        #region Result screen

        [Fact]
        public void Result_WithoutTheme_ShouldUseNxBitmapPanel()
        {
            Assert.True(ResultScreenRenderer.UsesBitmapPanel(SkinTheme.Empty));
            Assert.False(ResultScreenRenderer.UsesBitmapPanel(Theme("Result.PanelStyle=text")));
            Assert.Equal("GUEST", ResultScreenRenderer.ResolvePlayerName(SkinTheme.Empty));
            Assert.Equal("Dana", ResultScreenRenderer.ResolvePlayerName(Theme("Result.PlayerName= Dana ")));
        }

        [Fact]
        public void FormatNxScore_ShouldPadWithBlanks()
        {
            Assert.Equal("  30000", ResultScreenRenderer.FormatNxScore(30000));
            Assert.Equal("      0", ResultScreenRenderer.FormatNxScore(0));
            Assert.Equal("9999999", ResultScreenRenderer.FormatNxScore(12_345_678));
        }

        [Fact]
        public void ShouldShowPlaybackGroup_ShouldFollowNxDisclaimerRules()
        {
            var defaultRun = ResultScreenModel.Create(new PerformanceSummary(), null, 0, null, null);
            var slowRun = ResultScreenModel.Create(new PerformanceSummary { PlaySpeedPercent = 75 }, null, 0, null, null);
            var failedSave = ResultScreenModel.Create(new PerformanceSummary(), null, 0, null, null,
                new ResultSavePresentation(ResultSaveState.Failed));

            Assert.False(ResultScreenRenderer.ShouldShowPlaybackGroup(SkinTheme.Empty, defaultRun));
            Assert.True(ResultScreenRenderer.ShouldShowPlaybackGroup(SkinTheme.Empty, slowRun));
            Assert.True(ResultScreenRenderer.ShouldShowPlaybackGroup(SkinTheme.Empty, failedSave));
            // The profile captions follow the speed on every panel style, a failed save or not.
            Assert.False(ResultScreenRenderer.ShowsPlaybackProfile(SkinTheme.Empty, failedSave));
            Assert.False(ResultScreenRenderer.ShowsPlaybackProfile(NeonTheme(), defaultRun));
            Assert.True(ResultScreenRenderer.ShowsPlaybackProfile(NeonTheme(), slowRun));
            // Input waits for the save, so its progress stays visible; a finished save hides it.
            Assert.True(ResultScreenRenderer.ShouldShowPlaybackGroup(SkinTheme.Empty,
                ResultScreenModel.Create(new PerformanceSummary(), null, 0, null, null,
                    new ResultSavePresentation(ResultSaveState.Saving))));
            Assert.False(ResultScreenRenderer.ShouldShowPlaybackGroup(SkinTheme.Empty,
                ResultScreenModel.Create(new PerformanceSummary(), null, 0, null, null,
                    new ResultSavePresentation(ResultSaveState.Saved))));
            Assert.True(ResultScreenRenderer.ShouldShowPlaybackGroup(
                Theme("Result.ShowDefaultPlaybackProfile=true"), defaultRun));
            // A saved, manually played default run keeps its average hit timing row,
            // without the default speed caption.
            var timedRun = ResultScreenModel.Create(
                new PerformanceSummary { AverageHitTimingMs = 12, FastCount = 3, SlowCount = 5 }, null, 0, null, null,
                new ResultSavePresentation(ResultSaveState.Saved));
            Assert.NotEmpty(timedRun.HitTimingText);
            Assert.True(ResultScreenRenderer.ShouldShowPlaybackGroup(SkinTheme.Empty, timedRun));
            Assert.False(ResultScreenRenderer.ShowsPlaybackProfile(SkinTheme.Empty, timedRun));
        }

        [Fact]
        public void NxResultGlyphs_ShouldMatchNxSheets()
        {
            Assert.Equal(new Rectangle(140, 0, 20, 26), NxResultGlyphs.SmallRateSource('7'));
            Assert.Equal(new Rectangle(200, 0, 20, 26), NxResultGlyphs.SmallRateSource('%'));
            Assert.Null(NxResultGlyphs.SmallRateSource(' '));

            Assert.Equal(new Rectangle(252, 0, 28, 42), NxResultGlyphs.LargeRateSource('9'));
            Assert.Equal(new Rectangle(280, 0, 10, 42), NxResultGlyphs.LargeRateSource('.'));
            Assert.Equal(12, NxResultGlyphs.LargeRateAdvance('.'));
            Assert.Equal(28, NxResultGlyphs.LargeRateAdvance('3'));

            Assert.Equal(new Rectangle(144, 0, 16, 32), NxResultGlyphs.LevelSource('9'));
            Assert.Equal(new Rectangle(160, 0, 5, 32), NxResultGlyphs.LevelSource('.'));

            Assert.Equal(new Rectangle(108, 0, 36, 50), NxResultGlyphs.ScoreSource('3'));
            Assert.Null(NxResultGlyphs.ScoreSource(' '));

            Assert.Equal(new Rectangle(15, 19, 15, 19), NxResultGlyphs.LagSource('5', red: false));
            Assert.Equal(new Rectangle(79, 102, 15, 19), NxResultGlyphs.LagSource('9', red: true));
        }

        [Fact]
        public void EdgeText_ShouldSqueezeOnlyWideCaptions()
        {
            Assert.Equal(1f, EdgeText.ComputeSqueezedScaleX(300, 320));
            Assert.Equal(0.5f, EdgeText.ComputeSqueezedScaleX(640, 320));
            Assert.Equal(1f, EdgeText.ComputeSqueezedScaleX(640, 0));
        }

        [Fact]
        public void PerformanceHud_ShouldFollowNxUnlessNeonPinsItsLook()
        {
            // NX: no LOADING/READY text, the player name and the SPEED badge.
            Assert.False(PerformanceStage.ResolveShowStateText(SkinTheme.Empty));
            Assert.Equal("GUEST", SkillPanelDisplay.ResolvePlayerName(SkinTheme.Empty));
            Assert.True(LanesPlayfield.ShowsSpeedBadge(SkinTheme.Empty));

            var neon = NeonTheme();
            Assert.False(PerformanceStage.ResolveShowStateText(neon));
            Assert.Null(SkillPanelDisplay.ResolvePlayerName(neon));
            Assert.False(LanesPlayfield.ShowsSpeedBadge(neon));
        }

        [Theory]
        [InlineData(50, 0)]
        [InlineData(100, 48)]
        [InlineData(400, 336)]
        [InlineData(2000, 720)] // past the 16-row sheet: its last row
        public void SpeedBadge_ShouldPickNxRowForScrollSpeed(int percent, int y)
        {
            Assert.Equal(new Rectangle(0, y, 42, 48), LanesPlayfield.GetSpeedBadgeSource(percent, 768));
        }

        [Fact]
        public void SongTitleFont_ShouldBeBizUdpGothicUnlessNeonPinsSerif()
        {
            Assert.Equal("BIZUDPGothic", SkinTheme.Empty.GetSongTitleFontFamily());
            Assert.Equal("NotoSerifJP", NeonTheme().GetSongTitleFontFamily());
            Assert.Equal("BIZUDPGothic",
                SkinTheme.Parse(new[] { "UI.SongTitleFontFamily=  " }).GetSongTitleFontFamily());
        }

        [Fact]
        public void Combo_ShouldUseNxFullSizeUnlessNeonPinsMeterSlot()
        {
            Assert.True(ComboDisplay.UsesNxComboLayout(SkinTheme.Empty));
            Assert.False(ComboDisplay.UsesNxComboLayout(NeonTheme()));
        }

        [Fact]
        public void Combo_NxGlyphs_ShouldMatchNxPositionsBelowFourDigits()
        {
            var glyphs = ComboDisplay.CalculateNxDrumComboGlyphs(61);

            Assert.Equal(3, glyphs.Count);
            Assert.Equal(new Rectangle(0, 320, 250, 60), glyphs[0].SourceRectangle);
            Assert.Equal(new Rectangle(985, 224, 250, 60), glyphs[0].DestinationRectangle);
            Assert.Equal(new Rectangle(120, 0, 120, 160), glyphs[1].SourceRectangle);     // '1'
            Assert.Equal(new Rectangle(1131, 62, 120, 160), glyphs[1].DestinationRectangle);
            Assert.Equal(new Rectangle(120, 160, 120, 160), glyphs[2].SourceRectangle);   // '6'
            Assert.Equal(new Rectangle(1017, 62, 120, 160), glyphs[2].DestinationRectangle);
        }

        [Fact]
        public void Combo_NxGlyphs_ShouldUseAltSheetFromFourDigits()
        {
            var glyphs = ComboDisplay.CalculateNxDrumComboGlyphs(2036);

            Assert.Equal(5, glyphs.Count);
            Assert.Equal(TexturePath.ComboDisplay, glyphs[0].TexturePath);
            Assert.All(glyphs.Skip(1), g => Assert.Equal(TexturePath.ComboDisplayAlt, g.TexturePath));
            Assert.Equal(new Rectangle(96, 128, 96, 128), glyphs[1].SourceRectangle);     // '6'
            Assert.Equal(new Rectangle(1155, 82, 96, 128), glyphs[1].DestinationRectangle);
            Assert.Equal(new Rectangle(192, 0, 96, 128), glyphs[4].SourceRectangle);      // '2'
            Assert.Equal(new Rectangle(885, 82, 96, 128), glyphs[4].DestinationRectangle);
        }

        [Fact]
        public void Combo_NxGlyphs_ForZero_ShouldBeEmpty()
        {
            Assert.Empty(ComboDisplay.CalculateNxDrumComboGlyphs(0));
        }

        [Fact]
        public void ProgressBar_ShouldUseNxSectionBarUnlessNeonPinsFill()
        {
            Assert.True(LanesPlayfield.UsesNxProgressBar(SkinTheme.Empty));
            Assert.False(LanesPlayfield.UsesNxProgressBar(NeonTheme()));
        }

        [Theory]
        [InlineData(0, 0, 532, 8, 2)]     // bottom section, no notes: one 2px block
        [InlineData(1, 2, 523, 9, 2)]     // 2 notes < 2.5 per block
        [InlineData(2, 5, 515, 8, 6)]     // 5 notes: 2 + 1 blocks
        [InlineData(63, 40, 0, 8, 20)]    // top section, capped at 10 blocks
        public void ProgressBar_SectionRect_ShouldMatchNxBlocks(int section, int chips, int y, int height, int width)
        {
            Assert.Equal(new Rectangle(0, y, width, height), ProgressSectionBar.GetSectionRect(section, chips));
        }

        [Fact]
        public void ProgressBar_Sections_ShouldTileTheBarBottomUp()
        {
            int bottom = ProgressSectionBar.Height;
            for (int i = 0; i < ProgressSectionBar.SectionCount; i++)
            {
                var rect = ProgressSectionBar.GetSectionRect(i, 0);
                Assert.Equal(bottom, rect.Bottom);
                bottom = rect.Top;
            }
            Assert.Equal(0, bottom);
        }

        [Fact]
        public void ProgressBar_SectionColor_ShouldFollowNxRules()
        {
            // 64 s of chart, so 1000 ms a section: four notes in section 1, none in 2 or 5.
            var notes = Enumerable.Range(0, 4).Select(i => new Note { Id = i, TimeMs = 1000 + i })
                .Append(new Note { Id = 4, TimeMs = 64_000 })
                .ToList();
            var bar = new ProgressSectionBar();
            bar.Bind(notes, 0);
            Color? SectionColor(int section, bool allAutoPlay) => bar.GetBlocks(4000, allAutoPlay)
                .Where(block => block.Bounds.Bottom ==
                    ProgressSectionBar.Origin.Y + ProgressSectionBar.GetSectionRect(section, 0).Bottom)
                .Select(block => (Color?)block.Color)
                .SingleOrDefault();

            // Ahead of the song position: grey, even without notes.
            Assert.Equal(ProgressSectionBar.UpcomingColor, SectionColor(5, false));
            // Played: yellow when every note was hit Good or better, blue otherwise, nothing when empty.
            for (int id = 0; id < 3; id++)
                bar.Record(id, JudgementType.Good);
            Assert.Equal(ProgressSectionBar.MissedColor, SectionColor(1, false));
            bar.Record(3, JudgementType.Good);
            Assert.Equal(ProgressSectionBar.ClearedColor, SectionColor(1, false));
            Assert.Null(SectionColor(2, false));
            // Every lane on autoplay: grey wherever there are notes.
            Assert.Equal(ProgressSectionBar.UpcomingColor, SectionColor(1, true));
            Assert.Null(SectionColor(2, true));
        }

        [Fact]
        public void ProgressBar_Record_ShouldCountGoodOrBetterOncePerNote()
        {
            var bar = new ProgressSectionBar();
            var notes = new[]
            {
                new Note { Id = 0, TimeMs = 0 },
                new Note { Id = 1, TimeMs = 10 },
                new Note { Id = 2, TimeMs = 64_000 },
            };
            bar.Record(0, JudgementType.Good);
            bar.Bind(notes, 64_500);
            bar.Record(0, JudgementType.Perfect); // already counted
            bar.Record(1, JudgementType.Poor);

            var blocks = bar.GetBlocks(32_000, false).ToList();
            Assert.Contains(blocks, b => b.Bounds.Bottom == 15 + 540 && b.Color == ProgressSectionBar.MissedColor);

            bar.Record(1, JudgementType.Great);
            blocks = bar.GetBlocks(32_000, false).ToList();
            Assert.Contains(blocks, b => b.Bounds.Bottom == 15 + 540 && b.Color == ProgressSectionBar.ClearedColor);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(32_000, 270)]
        [InlineData(70_000, 540)]
        public void ProgressBar_FillHeight_ShouldTrackSongPosition(double songMs, int height)
        {
            Assert.Equal(height, ProgressSectionBar.GetFillHeight(songMs, 64_000));
        }

        [Fact]
        public void ProgressBar_AllLanesAutoPlay_ShouldNeedEveryLane()
        {
            Assert.True(LanesPlayfield.AllLanesAutoPlay(new HashSet<int>(Enumerable.Range(0, 10))));
            Assert.False(LanesPlayfield.AllLanesAutoPlay(new HashSet<int>(Enumerable.Range(0, 9))));
            Assert.False(LanesPlayfield.AllLanesAutoPlay(new HashSet<int>()));
        }

        [Fact]
        public void ChipSheet_ShouldUseNxLayoutUnlessNeonPinsCxOrder()
        {
            Assert.True(NoteRenderer.UsesNxChipSheet(SkinTheme.Empty));
            Assert.False(NoteRenderer.UsesNxChipSheet(NeonTheme()));
        }

        [Theory]
        [InlineData(0x13, 0, 70)]   // BD
        [InlineData(0x11, 70, 56)]  // HH
        [InlineData(0x12, 126, 64)] // SD
        [InlineData(0x14, 190, 56)] // HT
        [InlineData(0x15, 246, 56)] // LT
        [InlineData(0x17, 302, 56)] // FT
        [InlineData(0x16, 358, 74)] // CY
        [InlineData(0x19, 432, 48)] // RD
        [InlineData(0x1C, 660, 58)] // LBD draws as LP (NX type A)
        [InlineData(0x1A, 538, 74)] // LC
        [InlineData(0x18, 612, 48)] // HHO
        [InlineData(0x1B, 660, 58)] // LP
        public void ChipSheet_NxCell_ShouldMatchNxChipDraws(int channel, int x, int width)
        {
            Assert.Equal(new Rectangle(x, 0, width, 64), NoteRenderer.GetNxChipCell(channel));
        }

        [Fact]
        public void ChipSheet_NxCell_ColorCodedLeftBass_ShouldUseTheLbdCellAndLeaveLpAlone()
        {
            // NX LBDGraphics type B: the LBD cell between RD and LC.
            Assert.Equal(new Rectangle(480, 0, 58, 64), NoteRenderer.GetNxChipCell(0x1C, colorCodedLeftBass: true));
            Assert.Equal(new Rectangle(660, 0, 58, 64), NoteRenderer.GetNxChipCell(0x1B, colorCodedLeftBass: true));
        }

        [Fact]
        public void ChipSheet_NxCell_ForNonDrumChannel_ShouldBeNull()
        {
            Assert.Null(NoteRenderer.GetNxChipCell(0x01));
        }

        [Theory]
        [InlineData(0, 0x1A, 293)] // LC
        [InlineData(1, 0x11, 365)] // HH
        [InlineData(1, 0x18, 366)] // open HH sits 1px right
        [InlineData(2, 0x1B, 414)] // LP
        [InlineData(3, 0x12, 465)] // SD
        [InlineData(4, 0x14, 522)] // HT
        [InlineData(5, 0x13, 577)] // BD
        [InlineData(6, 0x15, 640)] // LT
        [InlineData(7, 0x17, 689)] // FT
        [InlineData(8, 0x16, 743)] // CY
        [InlineData(9, 0x19, 810)] // RD
        public void ChipSheet_NxChipLeftX_ShouldMatchNxChipX(int lane, int channel, int x)
        {
            Assert.Equal(x, NoteRenderer.GetNxChipLeftX(lane, channel));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(69, 0)]
        [InlineData(70, 1)]
        [InlineData(7 * 70, 7)]
        [InlineData(8 * 70, 0)]
        public void ChipSheet_NxPatternFrame_ShouldStep8FramesAt70Ms(double ms, int frame)
        {
            Assert.Equal(frame, NoteRenderer.GetNxPatternFrame(ms));
        }

        [Fact]
        public void SkillMeterValue_ShouldUseGraphSheetNumeralsUnlessSkinPinsFont()
        {
            Assert.True(SkillMeterDisplay.UsesBitmapValue(SkinTheme.Empty));
            Assert.False(SkillMeterDisplay.UsesBitmapValue(NeonTheme()));
        }

        [Theory]
        [InlineData('0', 260, 8)]
        [InlineData('7', 316, 8)]
        [InlineData('.', 340, 2)]
        public void SkillMeterValue_GlyphSource_ShouldMatchNxGraphSheet(char ch, int x, int width)
        {
            Assert.Equal(new Rectangle(x, 162, width, 10), SkillMeterDisplay.GetValueGlyphSource(ch));
        }

        [Fact]
        public void SkillMeterValue_ShouldFormatAndAdvanceLikeNx()
        {
            Assert.Equal(" 7.35", SkillMeterDisplay.FormatValue(7.354));
            Assert.Equal("100.00", SkillMeterDisplay.FormatValue(120));
            Assert.Null(SkillMeterDisplay.GetValueGlyphSource(' '));
            Assert.Equal(7, SkillMeterDisplay.GetValueGlyphAdvance(' '));
            Assert.Equal(2, SkillMeterDisplay.GetValueGlyphAdvance('.'));
        }

        [Fact]
        public void EdgeText_ShouldScaleBakedPointSizeToNxPointSize()
        {
            // A 24pt SpriteFont drawn for NX's 20pt result title.
            var font = new Moq.Mock<IFont>();
            font.SetupGet(x => x.Size).Returns(24);

            float scale = EdgeText.ScaleForPointSize(font.Object, 20);

            Assert.Equal(20f / 24f * EdgeText.NxFaceScale, scale, 4);
            // A 24pt font is a 32px em; at that scale the caption's em is 22.67px and
            // GDI+'s 0.2 em left padding 4.53px.
            Assert.Equal(4.53f, EdgeText.LeftPadding(font.Object, scale), 2);
        }

        [Theory]
        [InlineData("bizudpgothic", 40, 10f)]   // loading title (53px em)
        [InlineData("BIZUDPGothic", 30, 7f)]    // loading artist
        [InlineData("BIZUDPGothic.ttf", 20, 5f)] // result title / GUEST
        [InlineData("BIZUDPGothic", 15, 4f)]    // result artist
        [InlineData("NotoSerifJP", 40, 0f)]
        [InlineData("Orbitron", 30, 0f)]
        public void EdgeText_BizUdpGothic_ShouldDropOntoNxBaseline(string sourcePath, int points, float expected)
        {
            var font = new Moq.Mock<IFont>();
            font.SetupGet(x => x.SourcePath).Returns(sourcePath);

            Assert.Equal(expected, EdgeText.BaselineOffsetY(font.Object, points));
            Assert.Equal(new Vector2(500, 630 + expected),
                EdgeText.NxPosition(font.Object, new Vector2(500, 630), points));
        }

        #endregion

        #region CX Neon keeps its look

        [Fact]
        public void CxNeonTheme_ShouldPinItsSongSelectLayout()
        {
            var theme = NeonTheme();

            Assert.Equal(701, SongListDisplay.ResolveSelectedBarX(theme));
            Assert.Equal(709, SongListDisplay.ResolveUnselectedBarX(theme));
            Assert.Equal(new Color(0, 0, 0, 0xB2), SongListDisplay.ResolveListBackdropColor(theme));
            Assert.Equal(new Vector2(32, 275), SongStatusPanel.ResolveBpmPlatePosition(theme));
            Assert.Equal(71, SongStatusPanel.ResolveBpmLengthTextX(theme));
            Assert.Equal(71, SongStatusPanel.ResolveBpmValueTextX(theme));
            Assert.True(SongStatusPanel.UsesCellDifficultyLabels(theme));
            // The folder caption and the 1.00x playback caption stay hidden on Neon too.
            Assert.False(SongSelectionStage.ResolveShowBreadcrumb(theme));
            Assert.False(SongSelectionStage.ShouldShowPlaybackProfile(theme, 100, 0));
            Assert.False(SongSelectionStage.DrawsHeaderPanelsInFront(theme));
            Assert.Equal(new Vector2(40, 8), SongSelectionStage.ResolveTabStripPosition(theme));
            Assert.False(SongListDisplay.ResolveShowNodeComments(theme));
        }

        [Fact]
        public void CxNeonTheme_ShouldPinItsTransitionLayout()
        {
            var theme = NeonTheme();

            Assert.Equal(80, SongTransitionStage.ResolveDifficultySpriteY(theme));
            Assert.Equal(new Vector2(190, 450), SongTransitionStage.ResolveArtistPosition(theme));
            Assert.False(SongTransitionStage.UsesEdgeTitleStyle(theme));
            Assert.False(SongTransitionStage.UsesBitmapLevelDigits(theme));
            Assert.False(SongTransitionStage.ShouldShowPlaybackProfile(theme, 100, 0));
            // Neon keeps CX's top-left jacket transform, so nonsquare jackets land where they did.
            Assert.True(SongTransitionStage.UsesTopLeftJacketAnchor(theme));
        }

        [Theory]
        [InlineData("BIZUDPGothic-24", "BIZUDPGothic", true)]
        [InlineData("NotoSerifJP", "BIZUDPGothic", false)] // failed load fell back to the serif
        [InlineData(null, "bizudpgothic", true)]           // no load record: trust the request
        [InlineData(null, "NotoSerifJP", false)]
        public void EdgeText_BaselineCorrection_ShouldFollowTheLoadedFace(string? asset, string source, bool expected)
        {
            Assert.Equal(expected, EdgeText.DrawsBizUdpGothic(asset, source));
        }

        [Fact]
        public void Transition_JacketAnchor_ShouldDefaultToNxCentre()
        {
            Assert.False(SongTransitionStage.UsesTopLeftJacketAnchor(SkinTheme.Empty));
            Assert.False(SongTransitionStage.UsesTopLeftJacketAnchor(Theme("Transition.JacketAnchor=center")));
            Assert.True(SongTransitionStage.UsesTopLeftJacketAnchor(Theme("Transition.JacketAnchor= TopLeft ")));
        }

        [Theory]
        [InlineData("9", 187)]
        [InlineData("10", 97)]
        [InlineData("", 187)]
        public void Transition_IntegerLevelRun_ShouldEndWhereNxsSingleDigitDoes(string integer, int x)
        {
            Assert.Equal(x, SongTransitionStage.ResolveIntegerRunX(integer));
        }

        [Fact]
        public void DifficultyLabel_OnlyPrintableAscii_ShouldUseConsoleFont()
        {
            Assert.True(SongStatusPanel.IsConsolePrintable("MASTER"));
            Assert.False(SongStatusPanel.IsConsolePrintable("あ"));
            Assert.False(SongStatusPanel.IsConsolePrintable("EXTRÊME"));
            Assert.Equal(1f, SongStatusPanel.ComputeLabelFitScale(60));
            Assert.Equal(0.5f, SongStatusPanel.ComputeLabelFitScale(204), 4);
        }

        [Fact]
        public void ResultCounts_ShouldKeepValuesAbove9999AndFitFourCells()
        {
            Assert.Equal("   5", ResultScreenRenderer.FormatResultCount(5));
            Assert.Equal("9999", ResultScreenRenderer.FormatResultCount(9999));
            Assert.Equal("10000", ResultScreenRenderer.FormatResultCount(10000));
            Assert.Equal("   0", ResultScreenRenderer.FormatResultCount(-3));
            Assert.Equal(NxResultGlyphs.SmallAdvance, ResultScreenRenderer.ResolveCountAdvance(4));
            Assert.Equal(NxResultGlyphs.SmallAdvance * 4f / 5f, ResultScreenRenderer.ResolveCountAdvance(5), 4);
            // The fast/slow lag run fits the same four cells of its 15px advance.
            Assert.Equal(12f, ResultScreenRenderer.ResolveCountAdvance(5, NxResultGlyphs.LagAdvance), 4);
            // Fallback text squeezes into four cells only when wider.
            Assert.Equal(1f, ResultScreenRenderer.ResolveCountTextScale(50));
            Assert.Equal(0.8f, ResultScreenRenderer.ResolveCountTextScale(100), 4);
            Assert.Equal(0.5f, ResultScreenRenderer.ResolveCountTextScale(120, NxResultGlyphs.LagAdvance), 4);
        }

        [Theory]
        [InlineData(40, 690, 337, 361, 694)] // NX footer: after "Bookmarks"
        [InlineData(40, 690, 90, 130, 694)]  // a short strip leaves the caption in place
        [InlineData(40, 8, 337, 130, 694)]   // CX Neon: tabs in the header band
        public void PlaybackProfile_ShouldClearFooterTabs(int tabsX, int tabsY, float tabsEnd, float x, float y)
        {
            Assert.Equal(new Vector2(x, y),
                SongSelectionStage.ResolvePlaybackProfilePosition(new Vector2(tabsX, tabsY), tabsEnd));
        }

        [Theory]
        [InlineData(40, 690, 655.5f, 28, 690, 640, 30)]  // default: down to the screen edge
        [InlineData(400, 690, 900, 388, 690, 524, 30)]   // TabsX moves the band with the labels
        [InlineData(5, 690, 600, 0, 690, 612, 30)]       // and never past the left edge
        [InlineData(40, 8, 655, 28, 8, 639, 25)]         // TabsY elsewhere: as high as the text
        public void TabBacking_ShouldFollowTheLabels(
            int tabsX, int tabsY, float tabsEnd, int x, int y, int width, int height)
        {
            Assert.Equal(new Rectangle(x, y, width, height),
                SongSelectionStage.ResolveTabBackingBounds(new Vector2(tabsX, tabsY), tabsEnd, 24.4f));
        }

        [Fact]
        public void ProgressBar_TimeZeroChart_ShouldStillBind()
        {
            var bar = new ProgressSectionBar();
            bar.Bind(new[] { new Note { Id = 0, TimeMs = 0 } }, 500);

            Assert.True(bar.IsBound);
            Assert.Contains(bar.GetBlocks(0, false), b => b.Bounds.Bottom == 15 + 540);
            Assert.Equal(ProgressSectionBar.Height, ProgressSectionBar.GetFillHeight(500, 500));
        }

        [Fact]
        public void ProgressBar_Record_ShouldMarkReachedSectionsLikeNx()
        {
            var bar = new ProgressSectionBar();
            // Span 6400 ms: section i covers [100 i, 100 i + 100).
            bar.Bind(new[]
            {
                new Note { Id = 1, TimeMs = 50 },   // section 0, hit
                new Note { Id = 2, TimeMs = 150 },  // section 1, missed
                new Note { Id = 3, TimeMs = 6400 }, // section 63, hit
            }, 6400 + ParsedChart.DurationEndBufferMs);
            bar.Record(1, JudgementType.Great);
            bar.Record(2, JudgementType.Poor);
            bar.Record(3, JudgementType.Perfect);

            var full = bar.GetRecord(double.PositiveInfinity);
            Assert.Equal("21" + new string('3', 61) + "2", full);
            // Failing at 250 ms: sections 0 and 1 ended (99 and 199 ms), section 2 did not.
            Assert.Equal("21" + new string('0', 62), bar.GetRecord(250));
            Assert.Equal(string.Empty, new ProgressSectionBar().GetRecord(0));
        }

        [Fact]
        public void ProgressBar_FirstBind_ShouldKeepHitsJudgedBeforeIt()
        {
            var chart = new ParsedChart("early.dtx");
            chart.Notes.Add(new Note { LaneIndex = 0, TimeMs = 50 });
            chart.Notes.Add(new Note { LaneIndex = 1, TimeMs = 6400 });
            var manager = new ChartManager(chart);
            var bar = new ProgressSectionBar();
            bar.Record(manager.AllNotes[0].Id, JudgementType.Perfect);

            bar.Bind(manager);
            Assert.Equal('2', bar.GetRecord(double.PositiveInfinity)[0]);

            // A different chart starts a fresh run.
            bar.Bind(new ChartManager(chart));
            Assert.Equal('1', bar.GetRecord(double.PositiveInfinity)[0]);
        }

        [Fact]
        public void ProgressRecord_ReachedLength_ShouldCountUpToTheFirstUnreachedSection()
        {
            Assert.Equal(0, NxProgressRecord.ReachedLength(null));
            Assert.Equal(0, NxProgressRecord.ReachedLength("2222"));
            Assert.Equal(0, NxProgressRecord.ReachedLength(new string('0', 64)));
            Assert.Equal(2, NxProgressRecord.ReachedLength("21" + new string('0', 62)));
            Assert.Equal(64, NxProgressRecord.ReachedLength(new string('1', 64)));
            // Only the '0'-'3' alphabet is a record.
            Assert.True(NxProgressRecord.IsValid(new string('3', 32) + new string('0', 32)));
            Assert.False(NxProgressRecord.IsValid(new string('x', 64)));
            Assert.False(NxProgressRecord.IsValid(new string('2', 63) + "4"));
            Assert.Equal(0, NxProgressRecord.ReachedLength(new string('x', 64)));
            Assert.False(NxProgressRecord.ShouldReplace(null, new string('x', 64), cleared: true, newSkillRecord: true));
            Assert.True(NxProgressRecord.ShouldReplace(new string('x', 64), "2" + new string('0', 63),
                cleared: false, newSkillRecord: false));
        }

        [Theory]
        // A cleared run takes the record on a new skill record or when none was reached.
        [InlineData(32, 64, true, true, true)]
        [InlineData(64, 64, true, false, false)]
        [InlineData(0, 64, true, false, true)]
        [InlineData(-1, 64, true, false, true)]
        // A failed run takes it when it got as far, unless the stored one is complete.
        [InlineData(-1, 10, false, false, true)]
        [InlineData(10, 10, false, false, true)]
        [InlineData(10, 9, false, false, false)]
        [InlineData(64, 40, false, true, false)]
        // A run without a record never replaces one.
        [InlineData(10, -1, true, true, false)]
        public void ProgressRecord_ShouldReplaceTheBestByNxRules(
            int bestReached, int currentReached, bool cleared, bool newSkillRecord, bool expected)
        {
            static string? Record(int reached) => reached < 0
                ? null
                : new string('2', reached) + new string('0', 64 - reached);

            Assert.Equal(expected, NxProgressRecord.ShouldReplace(
                Record(bestReached), Record(currentReached), cleared, newSkillRecord));
        }

        [Fact]
        public void CxNeonTheme_ShouldKeepTextResultPanel()
        {
            Assert.False(ResultScreenRenderer.UsesBitmapPanel(NeonTheme()));
        }

        #endregion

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
