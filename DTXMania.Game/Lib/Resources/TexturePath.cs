using System;
using System.Collections.Generic;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Centralized constants for all texture file paths used in DTXManiaCX
    /// Follows DTXManiaNX skin system conventions
    /// </summary>
    public static class TexturePath
    {
        #region Background Textures

        /// <summary>
        /// Startup stage background texture
        /// </summary>
        public const string StartupBackground = "Graphics/1_background.jpg";

        /// <summary>
        /// Title stage background texture
        /// </summary>
        public const string TitleBackground = "Graphics/2_background.jpg";

        /// <summary>
        /// Song selection stage background texture
        /// </summary>
        public const string SongSelectionBackground = "Graphics/5_background.jpg";

        /// <summary>
        /// Song transition stage background texture
        /// </summary>
        public const string SongTransitionBackground = "Graphics/6_background.jpg";

        /// <summary>
        /// Performance stage background texture
        /// </summary>
        public const string PerformanceBackground = "Graphics/7_background.jpg";

        /// <summary>
        /// Result stage background texture
        /// </summary>
        public const string ResultBackground = "Graphics/8_background.jpg";

        /// <summary>
        /// Result stage rank-specific background textures. These are optional skin assets.
        /// </summary>
        public const string ResultBackgroundRankSS = "Graphics/8_background rankSS.png";
        public const string ResultBackgroundRankS = "Graphics/8_background rankS.png";
        public const string ResultBackgroundRankA = "Graphics/8_background rankA.png";
        public const string ResultBackgroundRankB = "Graphics/8_background rankB.png";
        public const string ResultBackgroundRankC = "Graphics/8_background rankC.png";
        public const string ResultBackgroundRankD = "Graphics/8_background rankD.png";
        public const string ResultBackgroundRankE = "Graphics/8_background rankE.png";

        /// <summary>
        /// Drum Key Mapping (DrumConfig) kit illustration: a whole kit seen from the drummer's
        /// seat on a transparent background, drawn into DrumConfigUILayout.KitArt. The page
        /// places its click areas and highlights over the pieces in this picture; if the skin
        /// lacks it, each piece falls back to a lane-colored disc.
        /// </summary>
        public const string DrumKitSet = "Graphics/drumkit_set.png";

        /// <summary>
        /// Result stage rank badge textures.
        /// </summary>
        public const string ResultRankSS = "Graphics/8_rankSS.png";
        public const string ResultRankS = "Graphics/8_rankS.png";
        public const string ResultRankA = "Graphics/8_rankA.png";
        public const string ResultRankB = "Graphics/8_rankB.png";
        public const string ResultRankC = "Graphics/8_rankC.png";
        public const string ResultRankD = "Graphics/8_rankD.png";
        public const string ResultRankE = "Graphics/8_rankE.png";

        /// <summary>
        /// Result stage clear category plate textures.
        /// </summary>
        public const string ResultPlateStageCleared = "Graphics/ScreenResult StageCleared.png";
        public const string ResultPlateFullCombo = "Graphics/ScreenResult fullcombo.png";
        public const string ResultPlateExcellent = "Graphics/ScreenResult Excellent.png";

        /// <summary>
        /// Result stage structural panel textures.
        /// </summary>
        public const string ResultJacketPanel = "Graphics/7_JacketPanel.png";
        public const string ResultSkillPanel = "Graphics/7_SkillPanel.png";

        /// <summary>
        /// Optional START/END strip beside the result panel (NX txProgressBarPanel),
        /// drawn at the panel origin + (255, 1) when the skin ships it.
        /// </summary>
        public const string ResultProgressBarPanel = "Graphics/8_progress_bar_panel.png";
        public const string ResultNewRecord = "Graphics/8_New Record.png";
        public const string ResultDefaultPreview = "Graphics/5_preimage default.png";

        #endregion

        #region UI Panel Textures

        /// <summary>
        /// Title stage menu texture
        /// </summary>
        public const string TitleMenu = "Graphics/2_menu.png";

        /// <summary>
        /// Song selection header panel texture
        /// </summary>
        public const string SongSelectionHeaderPanel = "Graphics/5_header panel.png";

        /// <summary>
        /// Song selection footer panel texture
        /// </summary>
        public const string SongSelectionFooterPanel = "Graphics/5_footer panel.png";

        /// <summary>
        /// Optional song list header (NX CActSelectSongList txTopPanel), drawn at (0, 0) over
        /// the bars. Not part of the required set: skins without it draw nothing.
        /// </summary>
        public const string SongListHeaderPanel = "Graphics/5_header song list.png";

        /// <summary>
        /// Optional song-select corner tab icons and sliding ring (HPA-1165), shown only
        /// when the skin ships the header (<see cref="SongListHeaderPanel"/>) plus all four
        /// of these files. Not part of the required set. Sizes: all 67x63, recent 72x63,
        /// bookmarks 72x63, cursor 120x93.
        /// </summary>
        public const string SongListTabAll = "Graphics/5_tab all.png";
        public const string SongListTabRecent = "Graphics/5_tab recent.png";
        public const string SongListTabBookmarks = "Graphics/5_tab bookmarks.png";
        public const string SongListTabCursor = "Graphics/5_tab cursor.png";

        /// <summary>
        /// Optional song list footer (NX txBottomPanel), drawn at the bottom over the bars.
        /// </summary>
        public const string SongListFooterPanel = "Graphics/5_footer song list.png";

        /// <summary>
        /// Optional 16x16 digit sheet for the song list item counter (NX txItemNumbers):
        /// digits 0-5 on the first row, 6-9 on the second, '/' at x=96.
        /// </summary>
        public const string SongListItemNumbers = "Graphics/5_skill number on gauge etc.png";

        /// <summary>
        /// Song status panel texture
        /// </summary>
        public const string SongStatusPanel = "Graphics/5_status panel.png";

        /// <summary>
        /// BPM background texture for status panel (187x67 natural size)
        /// </summary>
        public const string BpmBackground = "Graphics/5_BPM.png";

        /// <summary>
        /// Skill point panel background texture (187x64 natural size).
        /// NX: drawn at (32,180); skill value text at (32+60, 200).
        /// </summary>
        public const string SkillPointPanel = "Graphics/5_skill point panel.png";

        /// <summary>
        /// Play history panel background texture (458x151 natural size).
        /// NX: drawn at (700,570) on song selection.
        /// </summary>
        public const string PlayHistoryPanel = "Graphics/5_play history panel.png";

        /// <summary>Song-select popup background (360x460, NX quick config / sort menu art).</summary>
        public const string QuickSettingsBackground = "Graphics/ScreenSelect sort menu background.png";

        /// <summary>Song-select popup row cursor (32x32, drawn as 16px caps around a stretched middle).</summary>
        public const string QuickSettingsCursor = "Graphics/ScreenConfig menu cursor.png";

        /// <summary>
        /// Difficulty panel texture for song status panel
        /// </summary>
        public const string DifficultyPanel = "Graphics/5_difficulty panel.png";

        /// <summary>
        /// Difficulty frame texture for highlighting selected grid cell
        /// </summary>
        public const string DifficultyFrame = "Graphics/5_difficulty frame.png";

        /// <summary>
        /// Graph panel texture for drums mode
        /// </summary>
        public const string GraphPanelDrums = "Graphics/5_graph panel drums.png";

        /// <summary>
        /// Graph panel texture for guitar/bass mode
        /// </summary>
        public const string GraphPanelGuitarBass = "Graphics/5_graph panel guitar bass.png";

        /// <summary>
        /// Difficulty/level number bitmap font for the song-select status panel (250x28).
        /// Sprite layout: digits 0-9 at (d*20,0,20,28), '.' (200,0,10,28), '-' (210,0,20,28), '?' (230,0,20,28).
        /// NX: txDifficultyNumber. Also used for the skill-point value.
        /// </summary>
        public const string SongSelectDifficultyNumber = "Graphics/5_level number.png";

        /// <summary>
        /// Achievement-rate number bitmap font for the song-select difficulty grid (138x20).
        /// Sprite layout: digits 0-9 at (d*12,0,12,20), '.' (120,0,6,20), '%' (126,0,12,20).
        /// NX: txAchievementRateNumber.
        /// </summary>
        public const string SongSelectAchievementNumber = "Graphics/5_skill number.png";

        /// <summary>
        /// Achievement-rate MAX badge drawn instead of the number when a cell is 100% (53x20).
        /// NX: tx達成率MAX.
        /// </summary>
        public const string SongSelectAchievementMax = "Graphics/5_skill max.png";

        /// <summary>
        /// BPM/length/total-notes number bitmap font for the song-select status panel (132x20).
        /// Sprite layout: digits 0-9 at (d*12,0,12,20), ':' (123,0,6,20).
        /// NX: txBPM数字.
        /// </summary>
        public const string SongSelectBpmNumber = "Graphics/5_bpm font.png";

        /// <summary>
        /// Comment bar background texture for artist name and song comments
        /// </summary>
        public const string CommentBar = "Graphics/5_comment bar.png";

        // Song bar textures (NX-authentic skin textures)
        public const string BarScore = "Graphics/5_bar score.png";
        public const string BarScoreSelected = "Graphics/5_bar score selected.png";
        public const string BarBox = "Graphics/5_bar box.png";
        public const string BarBoxSelected = "Graphics/5_bar box selected.png";
        public const string BarOther = "Graphics/5_bar other.png";
        public const string BarOtherSelected = "Graphics/5_bar other selected.png";

        /// <summary>
        /// Preview image ornate frame panel texture
        /// </summary>
        public const string PreimagePanel = "Graphics/5_preimage panel.png";

        /// <summary>
        /// Scrollbar texture for song list
        /// </summary>
        public const string Scrollbar = "Graphics/5_scrollbar.png";

        /// <summary>Config stage background (1280x720).</summary>
        public const string ConfigBackground = "Graphics/4_background.png";

        /// <summary>Config stage vertical divider between the menu and item columns (18x720, drawn at x=400).</summary>
        public const string ConfigItemBar = "Graphics/4_item bar.png";

        /// <summary>Config stage left category-menu panel (180x172, drawn at 245,140).</summary>
        public const string ConfigMenuPanel = "Graphics/4_menu panel.png";

        /// <summary>Config stage category-menu selection cursor.</summary>
        public const string ConfigMenuCursor = "Graphics/4_menu cursor.png";

        /// <summary>Config stage header panel (1280x105, drawn at 0,0).</summary>
        public const string ConfigHeaderPanel = "Graphics/4_header panel.png";

        /// <summary>Config stage footer panel (1280x30, drawn at 0,690).</summary>
        public const string ConfigFooterPanel = "Graphics/4_footer panel.png";

        /// <summary>Config stage normal item-row box.</summary>
        public const string ConfigItemBox = "Graphics/4_itembox.png";

        /// <summary>Config stage item-row selection cursor.</summary>
        public const string ConfigItemBoxCursor = "Graphics/4_itembox cursor.png";

        /// <summary>Config stage description panel (280x360, drawn at 800,270).</summary>
        public const string ConfigDescriptionPanel = "Graphics/4_Description Panel.png";

        #endregion

        #region Font Textures

        /// <summary>
        /// Primary console font texture
        /// </summary>
        public const string ConsoleFont = "Graphics/Console font 8x16.png";

        /// <summary>
        /// Secondary console font texture
        /// </summary>
        public const string ConsoleFontSecondary = "Graphics/Console font 2 8x16.png";

        /// <summary>
        /// Level number bitmap font texture for difficulty level display
        /// </summary>
        public const string LevelNumberFont = "Graphics/6_LevelNumber.png";

        /// <summary>
        /// Difficulty sprite texture (262x600, 50px per sprite)
        /// Contains difficulty labels: Master(6th), Basic(7th), Advanced(8th), Extreme(9th), Real(12th)
        /// </summary>
        public const string DifficultySprite = "Graphics/6_Difficulty.png";

        /// <summary>
        /// Optional instrument plate for the loading screen (NX txPartPanel), 262x50 rows
        /// (drums first), drawn at (191, 52) when the skin ships it.
        /// </summary>
        public const string TransitionPartPanel = "Graphics/6_Part.png";

        /// <summary>
        /// Rank/skill icon texture (350x53) for song selection difficulty grid.
        /// 10 icons x 35px each: SS(0), S(1), A(2), B(3), C(4), D(5), E(6), F(7), FC badge(8), Excellent badge(9)
        /// Matches NX's txランク drawn at nBoxX+7, nBoxY+5 per difficulty cell.
        /// </summary>
        public const string SkillIcon = "Graphics/5_skill icon.png";

        #endregion

        #region Preview and Default Textures

        /// <summary>
        /// Default preview image for songs without preview images
        /// </summary>
        public const string DefaultPreview = "Graphics/5_default_preview.png";

        #endregion

        #region Performance Stage Textures

        /// <summary>
        /// Performance stage background texture
        /// </summary>
        public const string PerformanceBackgroundTexture = PerformanceBackground;

        /// <summary>
        /// Performance stage background video
        /// </summary>
        public const string PerformanceBackgroundVideo = "Graphics/7_background.mp4";

        /// <summary>
        /// Stage failed overlay
        /// </summary>
        public const string StageFailed = "Graphics/7_stage_failed.jpg";

        /// <summary>
        /// Full combo celebration overlay
        /// </summary>
        public const string FullCombo = "Graphics/7_FullCombo.png";

        /// <summary>
        /// Danger overlay texture (tiling)
        /// </summary>
        public const string Danger = "Graphics/7_Danger.png";

        /// <summary>
        /// Lane background strips sprite sheet (7_Paret.png)
        /// Contains individual lane background strips for the drum lanes
        /// </summary>
        public const string LaneStrips = "Graphics/7_Paret.png";

        /// <summary>
        /// Lane covers sprite sheet for hidden lanes
        /// </summary>
        public const string LaneCovers = "Graphics/7_lanes_Cover_cls.png";

        /// <summary>
        /// Shutter animation texture
        /// </summary>
        public const string Shutter = "Graphics/7_shutter.png";

        /// <summary>
        /// Hit-bar (judgement line) texture
        /// </summary>
        public const string HitBar = "Graphics/ScreenPlayDrums hit-bar.png";

        /// <summary>
        /// Drum notes sprite sheet with chip graphics for all lanes
        /// </summary>
        public const string DrumChips = "Graphics/7_chips_drums.png";

        /// <summary>
        /// Long notes texture atlas
        /// </summary>
        public const string LongNotes = "Graphics/7_longnotes.png";

        /// <summary>
        /// Explosion effects sprite sheet
        /// </summary>
        public const string Explosion = "Graphics/7_explosion.png";

        /// <summary>
        /// Score display numbers texture
        /// </summary>
        public const string ScoreNumbers = "Graphics/7_score numbersGD.png";

        /// <summary>
        /// Combo display texture
        /// </summary>
        public const string ComboDisplay = "Graphics/ScreenPlayDrums combo.png";

        /// <summary>
        /// Alternate combo display texture (for 1000+)
        /// </summary>
        public const string ComboDisplayAlt = "Graphics/ScreenPlayDrums combo_2.png";

        /// <summary>
        /// Combo bomb effect texture
        /// </summary>
        public const string ComboBomb = "Graphics/7_combobomb.png";

        /// <summary>
        /// Gauge frame texture
        /// </summary>
        public const string GaugeFrame = "Graphics/7_Gauge.png";

        /// <summary>
        /// Gauge fill texture
        /// </summary>
        public const string GaugeFill = "Graphics/7_gauge_bar.png";

        /// <summary>
        /// Gauge full overlay texture
        /// </summary>
        public const string GaugeFullOverlay = "Graphics/7_gauge_bar.jpg";

        /// <summary>
        /// Progress bar frame texture
        /// </summary>
        public const string ProgressFrame = "Graphics/7_Drum_Progress_bg.png";

        /// <summary>
        /// Progress bar fill texture
        /// </summary>
        public const string ProgressFill = "Graphics/7_progress_fill.png";

        /// <summary>
        /// Skill panel texture
        /// </summary>
        public const string SkillPanel = "Graphics/7_SkillPanel.png";

        /// <summary>
        /// Performance skill meter background graph (right-side vertical gauge frame)
        /// </summary>
        public const string PerfGraphMain = "Graphics/7_Graph_main.png";

        /// <summary>
        /// Performance skill meter filling bar (right-side vertical gauge bar)
        /// </summary>
        public const string PerfGraphGauge = "Graphics/7_Graph_Gauge.png";

        /// <summary>
        /// Panel icons texture sheet
        /// </summary>
        public const string PanelIcons = "Graphics/7_panel_icons.jpg";

        /// <summary>
        /// Level number bitmap font texture
        /// </summary>
        public const string LevelNumbers = "Graphics/7_LevelNumber.png";

        /// <summary>
        /// Performance-stage difficulty badge sprite sheet (60x720, twelve 60x60 cells).
        /// NX: tx難易度パネル. The cell is selected per difficulty label (Script/difficult.dtxs scene 7).
        /// </summary>
        public const string PerformanceDifficultyPanel = "Graphics/7_Difficulty.png";

        /// <summary>
        /// Large rate numbers texture
        /// </summary>
        public const string RateNumbersLarge = "Graphics/7_Ratenumber_l.png";

        /// <summary>
        /// Rate percent symbol texture
        /// </summary>
        public const string RatePercent = "Graphics/7_RatePercent_l.png";

        /// <summary>
        /// Skill max badge texture
        /// </summary>
        public const string SkillMax = "Graphics/7_skill max.png";

        /// <summary>
        /// Small rate numbers texture
        /// </summary>
        public const string RateNumbersSmall = "Graphics/7_Ratenumber_s.png";

        /// <summary>
        /// Lag numbers texture for timing display
        /// </summary>
        public const string LagNumbers = "Graphics/7_lag numbers.png";

        /// <summary>
        /// Judgement text sprite sheet
        /// </summary>
        public const string JudgeStrings = "Graphics/7_judge.png";

        /// <summary>
        /// Timing lag indicator texture
        /// </summary>
        public const string LagIndicator = "Graphics/7_lag.png";

        /// <summary>
        /// Pause overlay texture
        /// </summary>
        public const string PauseOverlay = "Graphics/7_pause_overlay.png";

        /// <summary>
        /// Hit spark effects - Red
        /// </summary>
        public const string HitSparkRed = "Graphics/ScreenPlayDrums chip fire_red.png";

        /// <summary>
        /// Hit spark effects - Blue
        /// </summary>
        public const string HitSparkBlue = "Graphics/ScreenPlayDrums chip fire_blue.png";

        /// <summary>
        /// Hit spark effects - Green
        /// </summary>
        public const string HitSparkGreen = "Graphics/ScreenPlayDrums chip fire_green.png";

        /// <summary>
        /// Hit spark effects - Purple
        /// </summary>
        public const string HitSparkPurple = "Graphics/ScreenPlayDrums chip fire_purple.png";

        /// <summary>
        /// Hit spark effects - Yellow
        /// </summary>
        public const string HitSparkYellow = "Graphics/ScreenPlayDrums chip fire_yellow.png";

        /// <summary>
        /// Bundled XG-style judgement text sprite sheet for performance-stage judgement words.
        /// </summary>
        public const string JudgeStringsXg = "Graphics/7_JudgeStrings_XG.png";

        /// <summary>
        /// NX judgement words as a sheet of animation frames (NX JudgeAnimeType 1). Only NX skins have it.
        /// </summary>
        public const string JudgeStringFrames = "Graphics/7_judge strings.png";

        private static readonly string[] DrumNxAssetLaneCodes =
        {
            "LC", "HH", "LP", "SD", "HT", "BD", "LT", "FT", "CY", "RD"
        };

        /// <summary>
        /// Gets the bundled per-lane chip fire asset path for a gameplay lane index.
        /// Gameplay lane SN maps to NX asset code SD; gameplay lane DB maps to NX asset code BD.
        /// </summary>
        public static string GetDrumChipFireLanePath(int laneIndex)
        {
            return $"Graphics/ScreenPlayDrums chip fire_{GetDrumNxAssetLaneCode(laneIndex)}.png";
        }

        /// <summary>
        /// Gets the bundled per-lane chip star asset path for a gameplay lane index.
        /// Gameplay lane SN maps to NX asset code SD; gameplay lane DB maps to NX asset code BD.
        /// </summary>
        public static string GetDrumChipStarLanePath(int laneIndex)
        {
            return $"Graphics/ScreenPlayDrums chip star_{GetDrumNxAssetLaneCode(laneIndex)}.png";
        }

        private static string GetDrumNxAssetLaneCode(int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= DrumNxAssetLaneCodes.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(laneIndex),
                    $"Lane index must be between 0 and {DrumNxAssetLaneCodes.Length - 1}.");
            }

            return DrumNxAssetLaneCodes[laneIndex];
        }

        /// <summary>
        /// Lane flush effects path prefix
        /// </summary>
        public const string LaneFlushPrefix = "Graphics/ScreenPlayDrums lane flush ";

        /// <summary>
        /// Wailing fire effect texture
        /// </summary>
        public const string WailingFire = "Graphics/7_WailingFire.png";

        /// <summary>
        /// Wailing flush effect texture
        /// </summary>
        public const string WailingFlush = "Graphics/7_WailingFlush.png";

        /// <summary>
        /// Chip wave effect texture
        /// </summary>
        public const string ChipWave = "Graphics/ScreenPlayDrums chip wave.png";

        /// <summary>
        /// Bonus effect texture
        /// </summary>
        public const string Bonus = "Graphics/7_Bonus.png";

        /// <summary>
        /// Bonus 100 effect texture
        /// </summary>
        public const string Bonus100 = "Graphics/7_Bonus_100.png";

        /// <summary>
        /// Pad illustrations in four columns and three rows of 96px cells.
        /// Standard path for pad caps texture - can be customized per skin
        /// </summary>
        public const string PadCaps = "Graphics/7_pads.png";

        /// <summary>
        /// The lit pads of NX skins, in the same cells as <see cref="PadCaps"/>. The bundled skin has none.
        /// </summary>
        public const string PadFlush = "Graphics/ScreenPlayDrums pads flush.png";

        public const string ArcadeTitle = "Graphics/2_arcade.jpg";
        public const string ArcadeRankS = "Graphics/8_arcadeS.png";

        /// <summary>Four columns of 96px navigation, song and action icons.</summary>
        public const string UiIcons = "Graphics/ui_icons.png";

        /// <summary>
        /// Hit effect sprite sheet shown when a note is judged
        /// </summary>
        public const string HitFx = "Graphics/hit_fx.png";

        #endregion

        #region CX Neon Title

        // Art for Title.Layout=neon, drawn by tools/skingen/neon_title.py. Positions are
        // the 1280x720 top-left a file is drawn at, 1:1.
        // 439x71 at (86, 326 + 81 per entry): a button that is not focused, with its chevron.
        public const string NeonTitleRow = "Graphics/2_neon_row.png";

        // 439x71 at (60, 326 + 81 per entry): the focused button.
        public const string NeonTitleRowFocused = "Graphics/2_neon_row_focused.png";

        // 36x36, white: EXIT's icon, tinted by the game.
        public const string NeonTitlePower = "Graphics/2_neon_power.png";

        // 1280x75 at (0, 645): bar, strike panel, pad caps and arrows; no pad pictures or check.
        public const string NeonTitleFooter = "Graphics/2_neon_footer.png";

        #endregion

        #region CX Neon Config

        // Art for Config.Layout=neon, drawn by tools/skingen/neon_config.py. Positions are in
        // ConfigNeonLayout, at 1280x720 and 1:1 unless said otherwise.
        // 1280x112 at (0, 0): "GAME CONFIG | DTXManiaCX".
        public const string NeonConfigHeader = "Graphics/4_neon_header.png";

        // 256x256: the large tilted category icon with its shadow and glow.
        public const string NeonConfigPictureSystem = "Graphics/4_neon_picture_system.png";
        public const string NeonConfigPictureDrums = "Graphics/4_neon_picture_drums.png";
        public const string NeonConfigPictureExit = "Graphics/4_neon_picture_exit.png";

        // 367x65 category button and 737x57 setting row, dark and bright: the plate's own
        // left edge, before it leans, is 6 px inside.
        public const string NeonConfigCategory = "Graphics/4_neon_category.png";
        public const string NeonConfigCategoryOn = "Graphics/4_neon_category_on.png";
        public const string NeonConfigRow = "Graphics/4_neon_row.png";
        public const string NeonConfigRowOn = "Graphics/4_neon_row_on.png";

        // 92x75 framed box of an edited value, three-slice: 42 px ends and an 8 px middle to
        // stretch. The box's own edges are 16 px inside.
        public const string NeonConfigValue = "Graphics/4_neon_value.png";

        // 48x24, two white cells to tint: the right arrow beside a value and the up arrow of an
        // edited one. Left and down are the same cells turned half around.
        public const string NeonConfigArrows = "Graphics/4_neon_arrows.png";

        // 1280x75 at (0, 645): bar, strike panel, pad caps and tom arrows while browsing and
        // while editing; no pad pictures, icons or words.
        public const string NeonConfigFooter = "Graphics/4_neon_footer.png";
        public const string NeonConfigFooterEdit = "Graphics/4_neon_footer_edit.png";

        #endregion

        #region CX Neon Song Select

        // Art for SongSelect.Layout=neon, drawn by tools/skingen/neon_song_select.py.
        public const string NeonBackground = "Graphics/5_neon_background.png";
        public const string NeonSongPlate = "Graphics/5_neon_song_plate.png";
        public const string NeonHeader = "Graphics/5_neon_header.png";
        public const string NeonFooterPads = "Graphics/5_neon_footer_pads.png";
        public const string NeonFooterKeys = "Graphics/5_neon_footer_keys.png";
        public const string NeonKeycap = "Graphics/5_neon_keycap.png";
        public const string NeonHelp = "Graphics/5_neon_help.png";
        public const string NeonHelpOn = "Graphics/5_neon_help_on.png";
        public const string NeonSwitchPads = "Graphics/5_neon_switch_pads.png";
        public const string NeonSwitchKeys = "Graphics/5_neon_switch_keys.png";
        public const string NeonTab = "Graphics/5_neon_tab.png";
        public const string NeonTabActive = "Graphics/5_neon_tab_active.png";
        public const string NeonRow = "Graphics/5_neon_row.png";
        public const string NeonRowSelected = "Graphics/5_neon_row_selected.png";
        public const string NeonRowDownloaded = "Graphics/5_neon_row_downloaded.png";
        public const string NeonRowOnline = "Graphics/5_neon_row_online.png";
        public const string NeonRowSelectedOnline = "Graphics/5_neon_row_selected_online.png";
        public const string NeonConfirmPads = "Graphics/5_neon_confirm_pads.png";
        public const string NeonConfirmKeys = "Graphics/5_neon_confirm_keys.png";
        public const string NeonBadge = "Graphics/5_neon_badge.png";
        public const string NeonJacketRing = "Graphics/5_neon_jacket_ring.png";
        public const string NeonJacketFrame = "Graphics/5_neon_jacket_frame.png";
        public const string NeonTitleSwoosh = "Graphics/5_neon_title_swoosh.png";
        public const string NeonFacts = "Graphics/5_neon_facts.png";
        public const string NeonDivider = "Graphics/5_neon_divider.png";
        public const string NeonCardBasic = "Graphics/5_neon_card_basic.png";
        public const string NeonCardBasicSelected = "Graphics/5_neon_card_basic_selected.png";
        public const string NeonCardAdvanced = "Graphics/5_neon_card_advanced.png";
        public const string NeonCardAdvancedSelected = "Graphics/5_neon_card_advanced_selected.png";
        public const string NeonCardExtreme = "Graphics/5_neon_card_extreme.png";
        public const string NeonCardExtremeSelected = "Graphics/5_neon_card_extreme_selected.png";
        public const string NeonCardMaster = "Graphics/5_neon_card_master.png";
        public const string NeonCardMasterSelected = "Graphics/5_neon_card_master_selected.png";
        public const string NeonCardEncore = "Graphics/5_neon_card_encore.png";
        public const string NeonCardEncoreSelected = "Graphics/5_neon_card_encore_selected.png";
        public const string NeonCardSingle = "Graphics/5_neon_card_single.png";
        public const string NeonCardPointer = "Graphics/5_neon_card_pointer.png";
        public const string NeonRecord = "Graphics/5_neon_record.png";
        public const string NeonRecordLatest = "Graphics/5_neon_record_latest.png";
        public const string NeonRankEmpty = "Graphics/5_neon_rank_empty.png";
        public const string NeonRankSS = "Graphics/5_neon_rank_ss.png";
        public const string NeonRankS = "Graphics/5_neon_rank_s.png";
        public const string NeonRankA = "Graphics/5_neon_rank_a.png";
        public const string NeonRankB = "Graphics/5_neon_rank_b.png";
        public const string NeonRankC = "Graphics/5_neon_rank_c.png";
        public const string NeonRankD = "Graphics/5_neon_rank_d.png";
        public const string NeonRankE = "Graphics/5_neon_rank_e.png";

        #endregion

        #region CX Neon Startup

        // Art for Startup.Layout=neon, drawn by tools/skingen/neon_startup.py.
        // 1280x720 full-screen overlay, drawn at (0, 0) above the sky: dimming, the ring with
        // its ticks and glow, and the drum.
        public const string NeonStartupRing = "Graphics/1_neon_ring.png";

        // 434x434, centred on (640, 319) and turned about that point: the ring's two arcs.
        public const string NeonStartupDial = "Graphics/1_neon_dial.png";

        // 872x272, drawn at (192, 248): the DTXManiaCX logo.
        public const string NeonStartupWordmark = "Graphics/1_neon_wordmark.png";

        #endregion

        #region CX Neon Song Transition

        // Art for Transition.Layout=neon, drawn by tools/skingen/neon_song_transition.py.
        // 1280x720 full-screen overlay: angled dark panel, bright edge and fine diagonal
        // lines, drawn at (0, 0) above the blurred backdrop and below the screen content.
        public const string NeonTransitionSplit = "Graphics/6_neon_split.png";

        // 536x536, centred on (300, 320): 455 px record disk with its tick ring, drawn
        // behind the jacket and rotated by elapsed time about its centre.
        public const string NeonTransitionDisk = "Graphics/6_neon_disk.png";

        // 580x580, centred on (300, 320) (drawn at (10, 30)): tilted -6 degrees frame,
        // 3 px border, 4 px padding and glow open in the middle for the 366x366 jacket.
        public const string NeonTransitionJacketFrame = "Graphics/6_neon_jacket_frame.png";

        // 278x106 badge pieces (214x42 box at local (32, 32), skewed -10 degrees about its
        // centre with 32 px glow margin). chip is white and tier-tinted; chip_shade adds the
        // gradient shade and border drawn untinted on top. Three-slice: keep 48 px of the
        // texture at each end and stretch the middle horizontally.
        public const string NeonTransitionChip = "Graphics/6_neon_chip.png";
        public const string NeonTransitionChipShade = "Graphics/6_neon_chip_shade.png";

        // The slanted progress bar of the startup and loading screens; NeonProgressBar places
        // the three unskewed pieces.
        // 1144x16: the empty bar with its 1 px border.
        public const string NeonTransitionProgressTrack = "Graphics/6_neon_progress_track.png";
        // 1200x60: fill gradient and glow, 1138x10 content at (31, 25), no stripes.
        public const string NeonTransitionProgressFill = "Graphics/6_neon_progress_fill.png";
        // 1138x10: stripes with a 12 px period.
        public const string NeonTransitionProgressStripes = "Graphics/6_neon_progress_stripes.png";

        #endregion

        #region CX Neon Gameplay

        // Art for Performance.Layout=neon, drawn by tools/skingen/neon_gameplay.py. Places
        // and sheet cells are in PerformanceNeonLayout.
        // 764x720: frame with glow, floor and separators.
        public const string NeonPlayLanes = "Graphics/7_neon_lanes.png";
        // 702x281: the ten lane colours fading upwards.
        public const string NeonPlayLaneTint = "Graphics/7_neon_lane_tint.png";
        // 702x111: the pad boxes and their lane-coloured edge.
        public const string NeonPlayPadStrip = "Graphics/7_neon_pad_strip.png";
        // 702x41: the hit line and its glow.
        public const string NeonPlayHitLine = "Graphics/7_neon_hit_line.png";
        // 880x33: ten lane chips and the bass-coloured left pedal chip.
        public const string NeonPlayChips = "Graphics/7_neon_chips.png";
        // 1600x184: the ten lanes' hit sparks and their stars.
        public const string NeonPlayHits = "Graphics/7_neon_hits.png";
        // 410x46: the five words, plain and glowing.
        public const string NeonPlayJudgements = "Graphics/7_neon_judgements.png";
        // 1000x272: digit glows, digits and "COMBO".
        public const string NeonPlayCombo = "Graphics/7_neon_combo.png";
        // 285x720: shade, score box with "SCORE" and count rows.
        public const string NeonPlayLeftPanel = "Graphics/7_neon_left_panel.png";
        // 285x720: shade, section strip fill and fact grid rules.
        public const string NeonPlayRightPanel = "Graphics/7_neon_right_panel.png";
        // 84x28: player, FAST / SLOW and achievement rate.
        public const string NeonPlayIcons = "Graphics/7_neon_icons.png";
        // 220x220: the tilted jacket frame.
        public const string NeonPlayJacketFrame = "Graphics/7_neon_jacket_frame.png";
        // 205x200: the pieces of the life and song time bars.
        public const string NeonPlayBars = "Graphics/7_neon_bars.png";

        // The Tab screen, drawn by tools/skingen/neon_tab.py. Positions and cells are in
        // TabNeonLayout.
        // 1280x720: the night sky behind everything.
        public const string NeonPlayTabBackground = "Graphics/7_neon_tab_background.png";
        // 1280x720: darkens a chart video around the strip, clear over the strip and cover.
        public const string NeonPlayTabShade = "Graphics/7_neon_tab_shade.png";
        // 1280x233: fades the large header cover into the sky.
        public const string NeonPlayTabCoverFade = "Graphics/7_neon_tab_cover_fade.png";
        // 160x164: the record around the jacket, with a hole in its middle.
        public const string NeonPlayTabRecord = "Graphics/7_neon_tab_record.png";
        // 1280x410: the strip with its edges, glow and five staff lines.
        public const string NeonPlayTabStrip = "Graphics/7_neon_tab_strip.png";
        // 1000x438: the pad legend without and with names, then the ten lit plates.
        public const string NeonPlayTabLegend = "Graphics/7_neon_tab_legend.png";
        // 120x402: the "now" line and its glow.
        public const string NeonPlayTabMarker = "Graphics/7_neon_tab_marker.png";
        // 995x106: the five words, plain and glowing.
        public const string NeonPlayTabJudgements = "Graphics/7_neon_tab_judgements.png";
        // 720x224: glowing digits, their faces and "COMBO".
        public const string NeonPlayTabCombo = "Graphics/7_neon_tab_combo.png";
        // 1053x151: waveform, life segments, count accents, title line, heart and playhead.
        public const string NeonPlayTabParts = "Graphics/7_neon_tab_parts.png";

        #endregion

        #region CX Neon Results

        // Art for Result.Layout=neon, drawn by tools/skingen/neon_result.py. Positions are
        // the 1280x720 top-left a file is drawn at, 1:1, unless said otherwise.
        // 1280x112 at (0, 0): "STAGE RESULT | DTXManiaCX"; the difficulty badge is not in it.
        public const string NeonResultHeader = "Graphics/8_neon_header.png";

        // 1280x75 at (0, 645): bar, strike panel and pad caps; no pad pictures or icons.
        public const string NeonResultFooter = "Graphics/8_neon_footer.png";

        // 355x355 at (100, 81): the painted badge fitted into the 243 px square at
        // (156, 137), with its glow and shadows.
        public const string NeonResultRankSS = "Graphics/8_neon_rank_ss.png";
        public const string NeonResultRankS = "Graphics/8_neon_rank_s.png";
        public const string NeonResultRankA = "Graphics/8_neon_rank_a.png";
        public const string NeonResultRankB = "Graphics/8_neon_rank_b.png";
        public const string NeonResultRankC = "Graphics/8_neon_rank_c.png";
        public const string NeonResultRankD = "Graphics/8_neon_rank_d.png";
        public const string NeonResultRankE = "Graphics/8_neon_rank_e.png";

        // 640x640 white sunburst and centre glow: centre it on (277.5, 279), turn it there
        // and tint it.
        public const string NeonResultRays = "Graphics/8_neon_rays.png";

        // 500x170 at (28, 335): the outcome lettering.
        public const string NeonResultClear = "Graphics/8_neon_clear.png";
        public const string NeonResultFullCombo = "Graphics/8_neon_full_combo.png";
        public const string NeonResultExcellent = "Graphics/8_neon_excellent.png";
        public const string NeonResultFailed = "Graphics/8_neon_failed.png";

        // 245x73 at (155, 562): the "NEW RECORD" banner.
        public const string NeonResultNewRecord = "Graphics/8_neon_new_record.png";

        // 350x90 at (103, 558): the "Score could not be saved" banner.
        public const string NeonResultSaveError = "Graphics/8_neon_save_error.png";

        // 188x188 at (520, 55): tilted -5 degrees frame and glow about (614, 149), open for
        // the 90x90 jacket, which turns about the same point.
        public const string NeonResultJacketFrame = "Graphics/8_neon_jacket_frame.png";

        // 677x102, two 677x50 pictures drawn over each other at (551, row top): source
        // (0, 0) is the neutral row and bar track, drawn as it is; source (0, 52) is the
        // white edge and tinted start, drawn with the judgment's colour.
        public const string NeonResultRow = "Graphics/8_neon_row.png";

        // 52x33 white glow of a judgment bar, three-slice: 24 px ends and a 4 px middle to
        // stretch. The bar's left edge and top are 12 px inside.
        public const string NeonResultBarGlow = "Graphics/8_neon_bar_glow.png";

        // 669x66 at (555, 535): the panel behind combo, skill and notes.
        public const string NeonResultFacts = "Graphics/8_neon_facts.png";

        // CX Neon drum mapping screen (DTXCX-90), drawn 1:1 on the 1280x720 screen by
        // tools/skingen/neon_drum_mapping.py. The cells of the sheets are in DrumConfigNeonLayout.

        // 1280x112 at (0, 0): "DRUM MAPPING", wordmark and rule, with the gear's empty button.
        public const string NeonDrumMapHeader = "Graphics/drumkit_neon_header.png";

        // 1280x75 at (0, 645): bar, strike panel, pad caps and the toms' arrows; no pad pictures or icons.
        public const string NeonDrumMapFooter = "Graphics/drumkit_neon_footer.png";

        // 561x45 at (679, row top): one pad's row in the list, and its two other looks.
        public const string NeonDrumMapRow = "Graphics/drumkit_neon_row.png";
        public const string NeonDrumMapRowSelected = "Graphics/drumkit_neon_row_selected.png";
        public const string NeonDrumMapRowUnbound = "Graphics/drumkit_neon_row_unbound.png";

        // 561x45, white: laid over a row in the pad's colour after a hit.
        public const string NeonDrumMapRowFlash = "Graphics/drumkit_neon_row_flash.png";

        // 180x180, white: the glow around a hit pad on the kit, open in the middle.
        public const string NeonDrumMapPadFlash = "Graphics/drumkit_neon_pad_flash.png";

        // 900x90, white: ten 90x90 cells in lane order, the soft light behind each pad of the kit; tint it.
        public const string NeonDrumMapPadHalo = "Graphics/drumkit_neon_pad_halo.png";

        // 530x196: the selected pad's plate as a dark half and a white one to tint.
        public const string NeonDrumMapPlate = "Graphics/drumkit_neon_plate.png";

        // 450x150: three cells: the selected pad's dark disk, its white glow to tint, the reset ring.
        public const string NeonDrumMapBadge = "Graphics/drumkit_neon_badge.png";

        // 576x56: eight 72x56 cells: key cap, chips, control buttons and the footer wash.
        public const string NeonDrumMapChips = "Graphics/drumkit_neon_chips.png";

        // 776x442: the reset prompt's panel and four 194x78 button cells below it.
        public const string NeonDrumMapDialog = "Graphics/drumkit_neon_dialog.png";

        #endregion

        #region Helper Methods

        /// <summary>
        /// Gets all texture paths used in the application
        /// Useful for preloading or validation
        /// </summary>
        public static string[] GetAllTexturePaths()
        {
            var paths = new List<string>
            {
                StartupBackground,
                TitleBackground,
                SongSelectionBackground,
                SongTransitionBackground,
                PerformanceBackground,
                ResultBackground,
                ResultRankSS,
                ResultRankS,
                ResultRankA,
                ResultRankB,
                ResultRankC,
                ResultRankD,
                ResultRankE,
                ResultPlateStageCleared,
                ResultPlateFullCombo,
                ResultPlateExcellent,
                ResultJacketPanel,
                ResultNewRecord,
                ResultDefaultPreview,
                TitleMenu,
                SongSelectionHeaderPanel,
                SongSelectionFooterPanel,
                SongStatusPanel,
                BpmBackground,
                SkillPointPanel,
                PlayHistoryPanel,
                DifficultyPanel,
                DifficultyFrame,
                GraphPanelDrums,
                GraphPanelGuitarBass,
                SongSelectDifficultyNumber,
                SongSelectAchievementNumber,
                SongSelectAchievementMax,
                SongSelectBpmNumber,
                SkillIcon,
                CommentBar,
                BarScore,
                BarScoreSelected,
                BarBox,
                BarBoxSelected,
                BarOther,
                BarOtherSelected,
                PreimagePanel,
                Scrollbar,
                DifficultySprite,
                DefaultPreview,
                PerformanceBackgroundVideo,
                StageFailed,
                FullCombo,
                Danger,
                LaneStrips,
                LaneCovers,
                Shutter,
                HitBar,
                DrumChips,
                LongNotes,
                Explosion,
                ScoreNumbers,
                ComboDisplay,
                ComboDisplayAlt,
                ComboBomb,
                GaugeFrame,
                GaugeFill,
                GaugeFullOverlay,
                ProgressFrame,
                ProgressFill,
                SkillPanel,
                PerfGraphMain,
                PerfGraphGauge,
                PanelIcons,
                LevelNumbers,
                PerformanceDifficultyPanel,
                RateNumbersLarge,
                RatePercent,
                SkillMax,
                RateNumbersSmall,
                LagNumbers,
                JudgeStrings,
                JudgeStringsXg,
                LagIndicator,
                PauseOverlay,
                HitSparkRed,
                HitSparkBlue,
                HitSparkGreen,
                HitSparkPurple,
                HitSparkYellow,
                PadCaps,
                UiIcons,
                ArcadeTitle,
                NeonTitleRow,
                NeonTitleRowFocused,
                NeonTitlePower,
                NeonTitleFooter,
                ArcadeRankS,
                WailingFire,
                WailingFlush,
                ChipWave,
                Bonus,
                Bonus100,
                HitFx,
                ConfigBackground,
                ConfigItemBar,
                ConfigMenuPanel,
                ConfigMenuCursor,
                ConfigHeaderPanel,
                ConfigFooterPanel,
                ConfigItemBox,
                ConfigItemBoxCursor,
                ConfigDescriptionPanel,
                NeonConfigHeader,
                NeonConfigPictureSystem,
                NeonConfigPictureDrums,
                NeonConfigPictureExit,
                NeonConfigCategory,
                NeonConfigCategoryOn,
                NeonConfigRow,
                NeonConfigRowOn,
                NeonConfigValue,
                NeonConfigArrows,
                NeonConfigFooter,
                NeonConfigFooterEdit,
                NeonBackground,
                NeonSongPlate,
                NeonHeader,
                NeonFooterPads,
                NeonFooterKeys,
                NeonKeycap,
                NeonHelp,
                NeonHelpOn,
                NeonSwitchPads,
                NeonSwitchKeys,
                NeonTab,
                NeonTabActive,
                NeonRow,
                NeonRowSelected,
                NeonRowDownloaded,
                NeonRowOnline,
                NeonRowSelectedOnline,
                NeonConfirmPads,
                NeonConfirmKeys,
                NeonBadge,
                NeonJacketRing,
                NeonJacketFrame,
                NeonTitleSwoosh,
                NeonFacts,
                NeonDivider,
                NeonCardBasic,
                NeonCardBasicSelected,
                NeonCardAdvanced,
                NeonCardAdvancedSelected,
                NeonCardExtreme,
                NeonCardExtremeSelected,
                NeonCardMaster,
                NeonCardMasterSelected,
                NeonCardEncore,
                NeonCardEncoreSelected,
                NeonCardSingle,
                NeonCardPointer,
                NeonRecord,
                NeonRecordLatest,
                NeonRankEmpty,
                NeonRankSS,
                NeonRankS,
                NeonRankA,
                NeonRankB,
                NeonRankC,
                NeonRankD,
                NeonRankE,
                NeonStartupRing,
                NeonStartupDial,
                NeonStartupWordmark,
                NeonTransitionSplit,
                NeonTransitionDisk,
                NeonTransitionJacketFrame,
                NeonTransitionChip,
                NeonTransitionChipShade,
                NeonTransitionProgressTrack,
                NeonTransitionProgressFill,
                NeonTransitionProgressStripes,
                NeonPlayLanes,
                NeonPlayLaneTint,
                NeonPlayPadStrip,
                NeonPlayHitLine,
                NeonPlayChips,
                NeonPlayHits,
                NeonPlayJudgements,
                NeonPlayCombo,
                NeonPlayLeftPanel,
                NeonPlayRightPanel,
                NeonPlayIcons,
                NeonPlayJacketFrame,
                NeonPlayBars,
                NeonPlayTabBackground,
                NeonPlayTabShade,
                NeonPlayTabCoverFade,
                NeonPlayTabRecord,
                NeonPlayTabStrip,
                NeonPlayTabLegend,
                NeonPlayTabMarker,
                NeonPlayTabJudgements,
                NeonPlayTabCombo,
                NeonPlayTabParts,
                NeonResultHeader,
                NeonResultFooter,
                NeonResultRankSS,
                NeonResultRankS,
                NeonResultRankA,
                NeonResultRankB,
                NeonResultRankC,
                NeonResultRankD,
                NeonResultRankE,
                NeonResultRays,
                NeonResultClear,
                NeonResultFullCombo,
                NeonResultExcellent,
                NeonResultFailed,
                NeonResultNewRecord,
                NeonResultSaveError,
                NeonResultJacketFrame,
                NeonResultRow,
                NeonResultBarGlow,
                NeonResultFacts,
                NeonDrumMapHeader,
                NeonDrumMapFooter,
                NeonDrumMapRow,
                NeonDrumMapRowSelected,
                NeonDrumMapRowUnbound,
                NeonDrumMapRowFlash,
                NeonDrumMapPadFlash,
                NeonDrumMapPadHalo,
                NeonDrumMapPlate,
                NeonDrumMapBadge,
                NeonDrumMapChips,
                NeonDrumMapDialog,
            };

            paths.AddRange(GetLaneHitEffectPaths());
            return paths.ToArray();
        }

        internal static IEnumerable<string> GetLaneHitEffectPaths()
        {
            for (var lane = 0; lane < DrumNxAssetLaneCodes.Length; lane++)
            {
                yield return GetDrumChipFireLanePath(lane);
                yield return GetDrumChipStarLanePath(lane);
            }
        }

        /// <summary>
        /// Gets optional result stage texture paths that may be provided by skins.
        /// These are not required preload or validation assets.
        /// </summary>
        public static string[] GetOptionalResultTexturePaths()
        {
            return new[]
            {
                ResultBackgroundRankSS,
                ResultBackgroundRankS,
                ResultBackgroundRankA,
                ResultBackgroundRankB,
                ResultBackgroundRankC,
                ResultBackgroundRankD,
                ResultBackgroundRankE
            };
        }

        /// <summary>
        /// Gets background textures for all stages
        /// </summary>
        public static string[] GetBackgroundTextures()
        {
            return new[]
            {
                StartupBackground,
                TitleBackground,
                SongSelectionBackground,
                SongTransitionBackground,
                PerformanceBackground,
                ResultBackground
            };
        }

        /// <summary>
        /// Gets UI panel textures
        /// </summary>
        public static string[] GetPanelTextures()
        {
            return new[]
            {
                TitleMenu,
                SongSelectionHeaderPanel,
                SongSelectionFooterPanel,
                SongStatusPanel,
                BpmBackground,
                SkillPointPanel,
                PlayHistoryPanel,
                DifficultyPanel,
                DifficultyFrame,
                GraphPanelDrums,
                GraphPanelGuitarBass,
                SongSelectDifficultyNumber,
                SongSelectAchievementNumber,
                SongSelectAchievementMax,
                SongSelectBpmNumber,
                CommentBar,
                BarScore,
                BarScoreSelected,
                BarBox,
                BarBoxSelected,
                BarOther,
                BarOtherSelected,
                PreimagePanel,
                Scrollbar,
                ConfigItemBar,
                ConfigMenuPanel,
                ConfigMenuCursor,
                ConfigHeaderPanel,
                ConfigFooterPanel,
                ConfigItemBox,
                ConfigItemBoxCursor,
                ConfigDescriptionPanel
            };
        }

        /// <summary>
        /// Gets font textures
        /// </summary>
        public static string[] GetFontTextures()
        {
            return new[]
            {
                DifficultySprite
            };
        }

        #endregion
    }
}
