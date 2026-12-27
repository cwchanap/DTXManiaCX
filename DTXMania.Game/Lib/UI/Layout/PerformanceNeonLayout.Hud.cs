#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The texts of the two columns and the judgment words. A box is a part's nominal shape,
    /// without the glow its art may add; a slot's anchor Y is the middle of the capitals or
    /// digits.
    /// </summary>
    internal static partial class PerformanceNeonLayout
    {
        /// <summary>Every face the columns and the written words use.</summary>
        public static readonly IReadOnlyList<NeonFace> Faces = new[]
        {
            NeonFace.Marker37, NeonFace.Medium13, NeonFace.Black12, NeonFace.Black17, NeonFace.Oxanium14,
            NeonFace.Oxanium15, NeonFace.Oxanium17, NeonFace.Oxanium26, NeonFace.Oxanium32,
            NeonFace.Tomorrow11, NeonFace.Tomorrow12, NeonFace.Tomorrow14, NeonFace.Tomorrow17, NeonFace.Caps14
        };

        #region Left column

        public static readonly Rectangle PlayerBox = new(20, 23, 245, 29);
        private static readonly Vector2 PlayerCentre = new(142f, 38.5f);

        public static readonly ResultTextSlot PlayerName = new(
            NeonFace.Tomorrow14, new Color(0xd2, 0xea, 0xff), MaxWidth: 205);

        /// <summary>The player icon and the left end of the name, centred as one group.</summary>
        public static (Rectangle Icon, Vector2 Name) PlayerRow(float nameWidth) =>
            NeonIconCells.CenterIconText(PlayerCentre, PlayerIcon.Width, nameWidth);

        public static readonly Rectangle ScoreBox = new(19, 82, 248, 105);

        public static readonly ResultTextSlot Score = new(
            NeonFace.Oxanium32, new Color(0xf2, 0xf7, 0xff), new Vector2(144.5f, 150f), NeonAlign.Center,
            MaxWidth: 232, Slanted: true);

        /// <summary>Digits and label; wide enough for four digits.</summary>
        public static readonly Rectangle ComboBox = new(20, ComboDigitTop, 260, 134);

        // The digits' ink inside their cells: where it starts below the cell top, and its height.
        private const int ComboInkTop = 16;
        private const int ComboNumberHeight = 89;

        /// <summary>Where the first digit's pen starts, so that the number is centred.</summary>
        public static float ComboPenStart(int combo) => ComboCentreX - ComboWidth(combo) / 2f;

        private static int ComboWidth(int combo) =>
            Math.Max(0, combo).ToString(System.Globalization.CultureInfo.InvariantCulture)
                .Sum(digit => ComboAdvances[digit - '0']);

        /// <summary>The room the digits of a combo take, without their glow.</summary>
        public static Rectangle ComboNumberBox(int combo) => new(
            (int)MathF.Floor(ComboPenStart(combo)), ComboDigitTop + ComboInkTop, ComboWidth(combo), ComboNumberHeight);

        public static readonly IReadOnlyList<string> CountLabels =
            new[] { "PERFECT", "GREAT", "GOOD", "POOR", "MISS" };

        /// <summary>Rows in <see cref="JudgementType"/> order; left_panel.png holds their boxes.</summary>
        public static Rectangle CountRow(int row) => new(31, 371 + 41 * row, 223, 37);

        public static ResultTextSlot CountLabel(int row) => new(
            NeonFace.Caps14, NeonPalette.ResultJudgement((JudgementType)row),
            new Vector2(54f, CountRow(row).Center.Y), MaxWidth: 110);

        public static ResultTextSlot CountNumber(int row) => new(
            NeonFace.Tomorrow17, Color.White, new Vector2(239f, CountRow(row).Center.Y), NeonAlign.Right,
            MaxWidth: 100, Slanted: true);

        public static readonly Rectangle LifeBox = new(31, 612, 208, 68);

        /// <summary>ui_icons.png's Skill bolt.</summary>
        public static readonly Rectangle LifeIconBounds = new(35, 615, 43, 43);

        public static readonly ResultTextSlot LifeValue = new(
            NeonFace.Oxanium26, Color.White, new Vector2(82f, 636f), MaxWidth: 110, Slanted: true);

        /// <summary>The smaller percent sign, after a life value of this width.</summary>
        public static ResultTextSlot LifePercent(float valueWidth) => new(
            NeonFace.Oxanium17, new Color(0xa9, 0xbc, 0xf0), new Vector2(LifeValue.Anchor.X + valueWidth + 2f, 637f),
            Slanted: true);

        #endregion

        #region Right column

        /// <summary>The middle of the right column, where jacket, title and artist stand.</summary>
        private const float SongCentre = 1148f;

        /// <summary>The turned jacket frame, without its glow and shadow.</summary>
        public static readonly Rectangle JacketBox = new(1068, 71, 161, 161);

        public static readonly Rectangle TitleBox = new(1029, 232, 239, 58);

        /// <summary>
        /// The mockup's 34.5 px brush from the 37 pt bake. The anchor is the title's middle;
        /// <see cref="TitleLeft"/> gives its left end once the width is known.
        /// </summary>
        public static readonly ResultTextSlot Title = new(
            NeonFace.Marker37, Color.White, new Vector2(SongCentre, 263f), NeonAlign.Center,
            MaxWidth: 224, Scale: 35f / (37f * 4f / 3f));

        /// <summary>The title turns by this about its anchor.</summary>
        public const float TitleDegrees = -3f;

        public static Vector2 TitleLeft(float width) => new(Title.Anchor.X - width / 2f, Title.Anchor.Y);

        /// <summary>5_neon_title_swoosh.png under the title; it has its own slant.</summary>
        public static Rectangle TitleSwoosh(float width) => new(
            (int)MathF.Round(SongCentre - width / 2f) - 6, 276, (int)MathF.Round(width) + 12, 13);

        public static readonly Rectangle ArtistBox = new(1032, 291, 232, 26);

        public static readonly ResultTextSlot Artist = new(
            NeonFace.Medium13, NeonPalette.Artist, new Vector2(SongCentre, 303f), NeonAlign.Center,
            MaxWidth: 228, Spacing: 0.7f);

        public static readonly Rectangle ChipBox = new(1059, 330, 179, 34);

        /// <summary>The loading screen's chip art, shrunk from its 42 px box to this 34 px one.</summary>
        public static readonly Rectangle ChipArtBounds = new(1033, 304, 231, 86);

        private const int ChipNamePadding = 19;
        private const int ChipLevelPadding = 18;
        private const int ChipGap = 10;

        public static readonly ResultTextSlot ChipName = new(
            NeonFace.Black12, Color.White, new Vector2(ChipBox.Left + ChipNamePadding, ChipBox.Center.Y + 1),
            Slanted: true);

        public static readonly ResultTextSlot ChipLevel = new(
            NeonFace.Oxanium17, Color.White, new Vector2(ChipBox.Right - ChipLevelPadding, ChipBox.Center.Y - 1),
            NeonAlign.Right, Slanted: true);

        /// <summary>The level always shows whole; a long name is narrowed, then cut.</summary>
        public static (NeonLabel? Name, NeonLabel? Level) Chip(NeonFontSet fonts, string name, string level)
        {
            var levelLabel = ChipLevel.Fit(fonts, level);
            var room = ChipBox.Width - ChipNamePadding - ChipLevelPadding - ChipGap - (levelLabel?.Width() ?? 0f);
            return ((ChipName with { MaxWidth = (int)MathF.Floor(room) }).Fit(fonts, name), levelLabel);
        }

        public static readonly Rectangle TempoBox = new(1044, 377, 210, 27);

        /// <summary>ui_icons.png's Tempo.</summary>
        public static readonly Rectangle TempoIconBounds = new(1046, 378, 24, 24);

        public static readonly ResultTextSlot TempoValue = new(
            NeonFace.Oxanium15, new Color(0xd3, 0xeb, 0xff), new Vector2(1079f, 390f), MaxWidth: 90, Slanted: true);

        public static readonly ResultTextSlot ScrollValue = new(
            NeonFace.Oxanium14, new Color(0xd3, 0xeb, 0xff), new Vector2(1251f, 390f), NeonAlign.Right, MaxWidth: 70);

        /// <summary>The 2x2 grid between the rules right_panel.png holds.</summary>
        public static readonly Rectangle FactsBox = new(1041, 419, 215, 92);

        /// <summary>ui_icons.png's Combo.</summary>
        public static readonly Rectangle MaxComboIconBounds = new(1056, 433, 26, 26);
        /// <summary><see cref="FastSlowIcon"/> of icons.png.</summary>
        public static readonly Rectangle FastSlowIconBounds = new(1160, 432, 27, 27);
        /// <summary><see cref="AchievementIcon"/> of icons.png.</summary>
        public static readonly Rectangle RateIconBounds = new(1044, 470, 28, 28);
        /// <summary>ui_icons.png's Skill.</summary>
        public static readonly Rectangle SkillIconBounds = new(1160, 470, 28, 28);

        private const float FactsTopRow = 447f;
        private const float FactsBottomRow = 484f;

        public static readonly ResultTextSlot MaxComboValue = new(
            NeonFace.Tomorrow12, Color.White, new Vector2(1089f, FactsTopRow), MaxWidth: 64);

        public static readonly ResultTextSlot RateValue = new(
            NeonFace.Tomorrow11, Color.White, new Vector2(1076f, FactsBottomRow), MaxWidth: 84);

        public static readonly ResultTextSlot SkillValue = new(
            NeonFace.Tomorrow11, Color.White, new Vector2(1190f, FactsBottomRow), MaxWidth: 64);

        private const float FastSlowLeft = 1190f;
        private const float FastSlowGap = 3f;

        private static readonly ResultTextSlot FastValue = new(
            NeonFace.Tomorrow11, new Color(0x6d, 0xea, 0xff), new Vector2(FastSlowLeft, FactsTopRow));

        /// <summary>
        /// FAST, the slash and SLOW with their slots, one after another; all three shrink
        /// together when the facts box cannot hold them.
        /// </summary>
        public static IReadOnlyList<(NeonLabel? Label, ResultTextSlot Slot)> FastSlow(
            NeonFontSet fonts, string fast, string slow)
        {
            var parts = new (string Text, ResultTextSlot Slot)[]
            {
                (fast, FastValue),
                ("/", FastValue with { Color = Color.White }),
                (slow, FastValue with { Color = new Color(0xff, 0x95, 0xc3) })
            };
            float texts = parts.Sum(part => part.Slot.Fit(fonts, part.Text)?.Width() ?? 0f);
            float room = FactsBox.Right - FastSlowLeft - 2 * FastSlowGap - 0.5f;
            float scale = texts > room ? room / texts : 1f;
            float left = FastSlowLeft;
            return parts.Select(part =>
            {
                var slot = part.Slot with { Anchor = new Vector2(left, FactsTopRow), Scale = scale };
                var label = slot.Fit(fonts, part.Text);
                left += (label?.Width() ?? 0f) + FastSlowGap;
                return (label, slot);
            }).ToArray();
        }

        public static readonly Rectangle SongTimeBox = new(1044, 527, 212, 48);

        public static readonly ResultTextSlot ElapsedTime = new(
            NeonFace.Oxanium14, Color.White, new Vector2(1046f, 561f), MaxWidth: 100, Spacing: 1f);

        public static readonly ResultTextSlot TotalTime = new(
            NeonFace.Oxanium14, Color.White, new Vector2(1251f, 561f), NeonAlign.Right, MaxWidth: 100,
            Spacing: 1f);

        #endregion

        #region Judgment words

        private static readonly Point WordSize = new(80, 21);

        /// <summary>The dark outline around a written word.</summary>
        public const int WordOutline = 2;

        private static readonly float SlantTangent = MathF.Tan(MathHelper.ToRadians(NeonText.SlantDegrees));

        /// <summary>The colour a word is written in when its picture is lost.</summary>
        public static Color WordColour(JudgementType judgement) =>
            judgement == JudgementType.Perfect ? Color.White : NeonPalette.ResultJudgement(judgement);

        private static Vector2 WordCentre(int lane) => new(
            Geometry.CentreX(lane), PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextCenterY(lane));

        /// <summary>
        /// Where a lane's word picture is drawn at a scale, outline and glow included: 80x21
        /// at rest, 100x26 at the start of its motion.
        /// </summary>
        public static Rectangle WordBounds(int lane, float scale)
        {
            var centre = WordCentre(lane);
            int width = (int)MathF.Round(WordSize.X * scale);
            int height = (int)MathF.Round(WordSize.Y * scale);
            return new Rectangle((int)centre.X - width / 2, (int)centre.Y - height / 2, width, height);
        }

        /// <summary>
        /// The word written in slanted Kanit, narrowed so that lean and outline keep to the
        /// picture's box. Draw it centred on the lane, scaled about that point.
        /// </summary>
        public static NeonLabel? WrittenWord(NeonFontSet fonts, JudgementType judgement) =>
            fonts.Label(NeonFace.Black17, CountLabels[(int)judgement], maxWidth: 70);

        /// <summary>The ink of a written word at a scale, with its lean and outline.</summary>
        public static Rectangle WrittenWordBounds(NeonLabel word, int lane, float scale)
        {
            var topLeft = word.TopLeft(Vector2.Zero, NeonAlign.Center);
            var ink = NeonText.InkBounds(word);
            // The lean is about the anchor's row, which is y = 0 here.
            float left = topLeft.X + ink.Left - SlantTangent * (topLeft.Y + ink.Bottom) - WordOutline;
            float right = topLeft.X + ink.Right - SlantTangent * (topLeft.Y + ink.Top) + WordOutline;
            float top = topLeft.Y + ink.Top - WordOutline;
            float bottom = topLeft.Y + ink.Bottom + WordOutline;

            var centre = WordCentre(lane);
            int x = (int)MathF.Floor(centre.X + left * scale);
            int y = (int)MathF.Floor(centre.Y + top * scale);
            return new Rectangle(
                x, y,
                (int)MathF.Ceiling(centre.X + right * scale) - x,
                (int)MathF.Ceiling(centre.Y + bottom * scale) - y);
        }

        #endregion
    }
}
