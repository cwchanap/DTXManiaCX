using System;
using DTXMania.Game.Lib.Song.Entities;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The colours of the Neon screens (HPA-1107), from their mockups' CSS.</summary>
    internal static class NeonPalette
    {
        private static readonly Color[] Tiers =
        {
            new(56, 180, 255), new(255, 204, 54), new(255, 63, 85), new(207, 101, 255), new(78, 255, 195)
        };

        /// <summary>The colour of a difficulty slot, 0 to 4.</summary>
        public static Color Tier(int tier) => Tiers[Math.Clamp(tier, 0, Tiers.Length - 1)];

        /// <summary>The colour of a level folder, by its lowest level in hundredths.</summary>
        public static Color LevelBand(int level) => level switch
        {
            < 300 => new(56, 216, 255),
            < 500 => new(63, 232, 176),
            < 650 => new(255, 204, 54),
            < 800 => new(255, 138, 61),
            < 900 => new(255, 63, 85),
            _ => new(207, 101, 255)
        };

        /// <summary>CSS color-mix: <paramref name="share"/> of the first colour, the rest of the second.</summary>
        public static Color Mix(Color first, Color second, float share) => Color.Lerp(second, first, share);

        /// <summary>A see-through colour, premultiplied for SpriteBatch.</summary>
        private static Color Clear(int r, int g, int b, int a) => new Color(r, g, b) * (a / 255f);

        /// <summary>The colour scaled in RGB only (a CSS brightness filter), alpha kept.</summary>
        public static Color Brightness(Color color, float factor) => new(
            (int)MathF.Round(color.R * factor), (int)MathF.Round(color.G * factor),
            (int)MathF.Round(color.B * factor), color.A);

        public static readonly Color Placeholder = new(16, 24, 69);

        // Title, artist and facts.
        public static readonly Color Artist = new(248, 250, 255);
        public static readonly Color ChartAuthor = new(168, 243, 255);
        public static readonly Color Gold = new(255, 218, 111);
        public static readonly Color Bookmark = new(255, 215, 98);
        public static readonly Color TitleEdge = new(255, 81, 24);
        public static readonly Color TitleDrop = new(16, 7, 36);
        public static readonly (float, Color)[] TitleStops =
        {
            (0f, Color.White), (0.35f, new Color(255, 253, 221)),
            (0.7f, new Color(255, 218, 111)), (1f, new Color(255, 132, 48))
        };
        public static readonly Color FactCaption = new(150, 237, 255);

        // Graph and difficulty heading.
        public static readonly Color GraphTitle = new(191, 214, 255);
        public static readonly Color GraphRule = Clear(80, 118, 189, 190);
        public static readonly Color GridLine = Clear(116, 163, 255, 51);
        public static readonly Color BarShade = new(9, 24, 66);
        public static readonly Color BarStripe = new(6, 19, 57);
        public const float BarStripeShare = 168f / 255f;
        public static readonly Color BarCap = new(226, 253, 255);
        public static readonly Color HeadingShadow = new(23, 68, 152);
        public static readonly Color PlaySpeed = new(127, 255, 246);

        // Cards.
        public static readonly Color CardRate = new(233, 239, 255);
        public static readonly Color CardDash = new(189, 198, 233);
        public static readonly Color SelectedCardName = new(17, 11, 39);
        public static readonly Color SelectedCardNameShadow = Clear(255, 255, 255, 69);
        public static readonly Color LevelShadow = new(5, 13, 35);
        public static readonly Color SelectedLevelShadow = Clear(24, 7, 33, 201);
        public static readonly Color SelectedLevelGlow = Clear(19, 3, 38, 151);
        public static readonly Color SelectedLevelBand = new(215, 225, 255);

        // Record strip.
        public static readonly Color BestScore = new(255, 229, 132);
        public static readonly Color Skill = new(110, 249, 255);
        public static readonly Color Combo = new(234, 223, 255);
        public static readonly Color Clears = new(177, 255, 204);
        public static readonly Color RecordCaption = new(190, 217, 254);

        // Song list.
        public static readonly Color RowTitle = new(244, 248, 255);
        public static readonly Color RowTitleShadow = new(5, 8, 41);
        public static readonly Color SelectedTitle = new(9, 16, 52);
        public static readonly Color SelectedArtist = new(16, 51, 97);
        public static readonly Color RowLevel = new(223, 234, 249);
        public static readonly Color SelectedBookmark = new(16, 35, 84);
        public static readonly Color ListIndex = new(147, 237, 255);
        public static readonly Color ListMuted = new(189, 210, 233);
        public static readonly Color FilterSummary = new(178, 246, 255);
        public static readonly Color ListRule = Clear(88, 174, 245, 112);
        public static readonly Color ScrollTrack = Clear(55, 74, 133, 128);
        public static readonly Color ScrollThumb = new(89, 249, 255);
        public static readonly Color ScrollGlow = Clear(3, 204, 255, 16);
        public static readonly Color Message = new(183, 201, 239);

        // Latest songs rows (DTXCX-85).
        public static readonly Color LatestSecond = new(189, 212, 247);
        public static readonly Color LatestSoftTitle = new(185, 200, 234);
        public static readonly Color LatestSoftSecond = new(140, 162, 210);
        public static readonly Color LatestSoftLevel = new(159, 176, 218);
        public const float LatestSoftMarks = 0.62f;
        public static readonly Color LatestGlassTitle = new(243, 252, 255);
        public static readonly Color LatestGlassSecond = new(183, 228, 255);
        public static readonly Color LatestGlassShadow = new(2, 16, 58);
        public static readonly Color LatestOnPc = new(125, 255, 180);
        public static readonly Color LatestOnline = new(169, 216, 255);
        public static readonly Color LatestSelectedOnPc = new(11, 90, 55);
        public static readonly Color LatestRecordSize = Color.White;
        public static readonly Color LatestRecordUnit = new(159, 233, 255);
        public static readonly Color BadgeOkRing = new(125, 255, 180);
        public static readonly Color BadgeOkFill = new(6, 53, 47);
        public static readonly Color BadgeOkEdge = new(15, 107, 76);
        public static readonly Color BadgeOnlineEdge = new(22, 61, 154);

        // Folders made by the By level, By artist and By author tabs.
        public static readonly Color FolderTile = new(11, 20, 64);
        public const float LevelBandShare = 0.62f;
        public static readonly Color LevelTileShadow = new(5, 7, 41);
        public static readonly Color LevelTileCaption = Clear(232, 251, 255, 217);
        public static readonly Color SelectedCountShadow = new(0, 38, 122);
        public static readonly Color FolderMosaic = new(13, 21, 73);
        public static readonly Color BadgeRing = new(127, 246, 255);
        public static readonly Color BadgeFill = new(10, 26, 85);
        public static readonly Color BadgeGlow = Clear(46, 230, 255, 26);
        public static readonly Color OpenHint = new(223, 248, 255);
        public static readonly Color FolderSongEdge = new(95, 212, 255);
        public static readonly (float, Color)[] FolderSongStops =
        {
            (0f, Clear(29, 47, 107, 221)), (0.6f, Clear(12, 20, 64, 221)), (1f, Clear(28, 29, 82, 221))
        };
        public static readonly Color FolderSongArtist = new(173, 192, 235);
        public static readonly Color JacketEdge = Clear(170, 199, 255, 136);
        public static readonly Color ChipBase = new(10, 16, 53);
        public const float ChipTierShare = 0.26f;
        public static readonly Color RangeNote = new(255, 224, 138);
        public static readonly Color RangeNoteEdge = new(122, 108, 88);
        public static readonly Color RangeNoteFill = new(36, 33, 47);

        // Header and footers.
        public static readonly Color TabCaption = new(203, 219, 255);
        public static readonly Color TabGlow = Clear(111, 250, 255, 90);
        public static readonly Color SwitchOff = new(128, 140, 170);
        public static readonly Color FooterText = new(206, 226, 255);
        public static readonly Color SelectText = new(8, 16, 58);
        public static readonly Color TimesTwo = new(255, 228, 112);
        public static readonly Color HelpText = new(173, 243, 255);
        public static readonly Color HelpOnText = new(18, 28, 54);

        // Loading screen.
        public static readonly Color LoadingText = new(242, 247, 255);
        public static readonly Color LoadingStatus = new(148, 250, 255);
        public static readonly Color LoadingRule = Clear(0x67, 0x80, 0xAF, 0x8C);

        // Results screen (DTXCX-92).
        public static readonly Color ResultRaysGold = new(255, 189, 70);
        public static readonly Color ResultRaysBlue = new(138, 213, 250);
        public static readonly Color ResultRaysPink = new(255, 154, 187);
        public static readonly (float, Color)[] ResultScoreStops =
        {
            (0.2f, Color.White), (0.4f, new Color(255, 247, 202)), (0.52f, new Color(255, 193, 51)),
            (0.73f, new Color(255, 242, 138)), (0.93f, new Color(255, 152, 9))
        };
        public static readonly (float, Color)[] ResultFailedScoreStops =
        {
            (0.2f, Color.White), (0.54f, new Color(255, 205, 221)), (1f, new Color(244, 85, 124))
        };
        public static readonly Color ResultScoreDrop = new(189, 82, 7);
        /// <summary>One of the eight copies that make the gold score's glow.</summary>
        public static readonly Color ResultScoreGlow = Clear(237, 133, 0, 14);
        public static readonly Color ResultFailedScoreDrop = new(123, 30, 62);

        /// <summary>A judgment's colour, as on DTXManiaNX's words: its word, row tint, label, bar and glow.</summary>
        public static Color ResultJudgement(JudgementType judgement) => judgement switch
        {
            JudgementType.Perfect => new Color(255, 210, 30),
            JudgementType.Great => new Color(61, 242, 82),
            JudgementType.Good => new Color(63, 180, 255),
            JudgementType.Poor => new Color(189, 92, 255),
            _ => new Color(255, 64, 87)
        };

        public static readonly Color ResultPercent = new(185, 204, 233);
        public static readonly Color ResultPlayer = new(180, 204, 255);
        public static readonly Color ResultRate = new(104, 253, 255);
        public static readonly Color ResultFast = new(105, 234, 255);
        public static readonly Color ResultSlow = new(255, 128, 159);
        public static readonly Color ResultFastBar = new(16, 190, 250);
        public static readonly Color ResultSlowBar = new(253, 86, 127);
        public static readonly Color ResultPlate = new(11, 18, 62);
        public static readonly Color ResultPlateEdge = new(66, 92, 170);

        // Drum guide.
        public static readonly Color GuideShade = Clear(3, 6, 34, 232);
        public static readonly (float, Color)[] GuideStops =
        {
            (0f, new Color(16, 31, 75)), (0.6f, new Color(10, 16, 48)), (1f, new Color(29, 21, 67))
        };
        public static readonly Color GuideBorder = new(74, 152, 232);
        public static readonly Color GuideGlow = Clear(0, 140, 255, 4);
        public static readonly Color GuideClose = new(191, 234, 255);
        public static readonly Color GuideRule = new(61, 80, 144);
        public static readonly Color GuideName = new(183, 201, 239);
        public static readonly Color GuideTwice = new(255, 223, 113);
        public static readonly Color GuideChevron = new(128, 233, 255);
        public static readonly Color GuideLine = new(43, 56, 103);
        public static readonly Color GuideParagraph = new(188, 204, 234);

        // The Chart author window.
        public static readonly Color WindowEdge = new(87, 245, 255);
        public static readonly Color WindowGlow = Clear(0, 217, 255, 5);
        public static readonly (float, Color)[] WindowStops =
        {
            (0f, new(27, 40, 101)), (1f, new(15, 11, 46))
        };
        public static readonly Color WindowLine = new(169, 196, 238);
        public static readonly Color WindowStep = new(17, 26, 60);
        public static readonly Color WindowStepEdge = new(75, 98, 165);
        public static readonly Color WindowStepArrow = new(143, 243, 255);
        public static readonly Color FieldFill = new(8, 16, 43);
        public static readonly Color FieldEdge = new(111, 244, 255);
        public static readonly Color FieldGlow = Clear(32, 213, 255, 14);
        public static readonly Color FieldHint = new(115, 135, 181);
        public static readonly Color ChoiceEdge = new(51, 68, 120);
        public static readonly Color ChoiceName = new(230, 239, 255);
        public static readonly Color ChoiceNone = new(147, 166, 207);
        public static readonly Color ChoiceCount = new(127, 233, 255);
        public static readonly (float, Color)[] ChoiceLitStops =
        {
            (0f, new(103, 250, 255)), (1f, new(22, 207, 223))
        };
        public static readonly Color ChoiceLitEdge = new(142, 255, 255);
        public static readonly Color ChoiceLitName = new(6, 22, 57);
        public static readonly Color ChoiceLitCount = new(10, 58, 99);
    }
}
