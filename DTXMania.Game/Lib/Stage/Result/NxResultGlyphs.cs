using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Result
{
    /// <summary>
    /// Glyph cells and advances of the NX result-panel bitmap fonts
    /// (CActResultParameterPanel / CActResultImage).
    /// </summary>
    public static class NxResultGlyphs
    {
        /// <summary>Panel offsets relative to the 7_SkillPanel.png origin (180, 260).</summary>
        public static class Offsets
        {
            // NX blits the name bitmap at (-2, 26); GDI+ pads it, so its letters start at
            // x≈190 on a y≈316 baseline. This puts CX's glyphs there.
            public static readonly Point PlayerName = new(9, 31);
            public const int CountX = 80;
            public const int PercentX = 167;
            public const int FirstRowY = 72;
            public const int RowSpacing = 30;
            public static readonly Point Achievement = new(58, 277);
            public static readonly Point AchievementPercent = new(217, 287);
            public static readonly Point SkillMax = new(127, 277);
            public static readonly Point GameSkill = new(88, 363);
            public static readonly Point DifficultyBadge = new(14, 266);
            public static readonly Point Level = new(18, 290);
            public static readonly Point ProgressPanel = new(255, 1);
            public static readonly Point FastCountRight = new(170, 335);
            public static readonly Point SlowCountRight = new(245, 335);
        }

        /// <summary>Score digits (7_score numbersGD.png) at (30 + i * 34, 58), label at (30, 30).</summary>
        public static class Score
        {
            public static readonly Point Origin = new(30, 58);
            public const int Advance = 34;
            public static readonly Point LabelPosition = new(30, 30);
            public static readonly Rectangle LabelSource = new(0, 50, 86, 28);
        }

        /// <summary>NX caption sizes in points: the title and player name at 20pt, the artist at 15pt.</summary>
        public static class SongInfo
        {
            public const int TitlePointSize = 20;
            public const int ArtistPointSize = 15;
            public const int PlayerNamePointSize = 20;
            public const int EdgeThickness = 2;
        }

        public const int SmallAdvance = 20;
        public const int LargeAdvance = 28;
        public const int LargePeriodAdvance = 12;
        public const int LevelAdvance = 16;
        public const int LevelPeriodAdvance = 5;
        public const int LagAdvance = 15;

        /// <summary>7_Ratenumber_s.png: 20x26 cells, '0'..'9' then '%'.</summary>
        public static Rectangle? SmallRateSource(char ch)
        {
            if (ch >= '0' && ch <= '9')
                return new Rectangle((ch - '0') * 20, 0, 20, 26);
            return ch == '%' ? new Rectangle(200, 0, 20, 26) : null;
        }

        /// <summary>7_Ratenumber_l.png: 28x42 cells, '0'..'9' then a 10px '.'.</summary>
        public static Rectangle? LargeRateSource(char ch)
        {
            if (ch >= '0' && ch <= '9')
                return new Rectangle((ch - '0') * 28, 0, 28, 42);
            return ch == '.' ? new Rectangle(280, 0, 10, 42) : null;
        }

        public static int LargeRateAdvance(char ch) => ch == '.' ? LargePeriodAdvance : LargeAdvance;

        /// <summary>7_LevelNumber.png: 16x32 cells, '0'..'9' then a 5px '.'.</summary>
        public static Rectangle? LevelSource(char ch)
        {
            if (ch >= '0' && ch <= '9')
                return new Rectangle((ch - '0') * 16, 0, 16, 32);
            return ch == '.' ? new Rectangle(160, 0, 5, 32) : null;
        }

        public static int LevelAdvanceFor(char ch) => ch == '.' ? LevelPeriodAdvance : LevelAdvance;

        /// <summary>7_score numbersGD.png: 36x50 digit cells along the top row.</summary>
        public static Rectangle? ScoreSource(char ch) =>
            ch >= '0' && ch <= '9' ? new Rectangle((ch - '0') * 36, 0, 36, 50) : null;

        /// <summary>
        /// 7_lag numbers.png: 15x19 digits in rows of four; the red set sits 64px right
        /// and down of the blue set.
        /// </summary>
        public static Rectangle? LagSource(char ch, bool red)
        {
            if (ch < '0' || ch > '9')
                return null;

            int digit = ch - '0';
            int x = (digit % 4) * 15 + (red ? 64 : 0);
            int y = (digit / 4) * 19 + (red ? 64 : 0);
            return new Rectangle(x, y, 15, 19);
        }
    }
}
