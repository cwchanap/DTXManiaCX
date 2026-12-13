using DTXMania.Game.Lib.Config;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// Centralized layout configuration for Result Stage UI components
    /// Contains all positioning, sizing, and color constants for result display
    /// </summary>
    public static class ResultUILayout
    {
        #region Background

        /// <summary>
        /// Background display settings
        /// </summary>
        public static class Background
        {
            public static readonly Color BackgroundColor = Color.DarkBlue * 0.8f;
        }

        #endregion

        #region Result Display Layout

        /// <summary>
        /// Main result display positioning
        /// </summary>
        public static class ResultDisplay
        {
            public const int StartY = 100;
            public const int LineHeight = 40;
            public const int ExtraSpacing = 20; // LineHeight / 2

            // Colors for different result elements
            public static readonly Color TitleColor = Color.Yellow;
            public static readonly Color ClearedColor = Color.Green;
            public static readonly Color FailedColor = Color.Red;
            public static readonly Color NormalTextColor = Color.White;
            public static readonly Color SectionHeaderColor = Color.Cyan;
            public static readonly Color InstructionTextColor = Color.Gray;
        }

        #endregion

        #region NX Result Layout

        public static class NXViewport
        {
            public const int Width = GameConstants.Display.VirtualWidth;
            public const int Height = GameConstants.Display.VirtualHeight;
        }

        public static class Fonts
        {
            public const int Small = 16;
            public const int Normal = 20;
            public const int Large = 32;
        }

        public static class Rank
        {
            public static readonly Vector2 BadgePosition = new(480, 0);
        }

        public static class ResultPlate
        {
            public static readonly Vector2 Position = new(315, 100);
            public static readonly Vector2 FailedTextPosition = new(420, 156);
        }

        public static class Jacket
        {
            public static readonly Vector2 PanelPosition = new(467, 287);
            // Intrinsic width of the bundled 7_JacketPanel.png (349x380); the
            // renderer prefers the loaded texture's Width when present.
            public const int PanelWidth = 349;
            public static readonly Rectangle PreviewDestination = new(519, 338, 245, 245);
        }

        public static class SkillPanel
        {
            public static readonly Vector2 PanelPosition = new(180, 260);
            // Each value sits on the row its label is baked into in
            // 7_SkillPanel.png: the level goes in the empty dark-blue band at
            // the panel top (abs y~263-323), the playing skill (達成率 value)
            // right of its label at abs x~277-310 / y~525-545, and the game
            // skill beside the 曲別SKILL caption (authentic NX position,
            // mirroring PerformanceUILayout.SkillPanel.GameSkill).
            public static readonly Vector2 LevelPosition = new(198, 270);
            public static readonly Vector2 PlayingSkillPosition = new(320, 527);
            public static readonly Vector2 GameSkillPosition = new(268, 623);
            public static readonly Vector2 PerfectCountPosition = new(260, 332);
            public static readonly Vector2 GreatCountPosition = new(260, 362);
            public static readonly Vector2 GoodCountPosition = new(260, 392);
            public static readonly Vector2 PoorCountPosition = new(260, 422);
            public static readonly Vector2 MissCountPosition = new(260, 452);
            public static readonly Vector2 MaxComboCountPosition = new(260, 482);
            public static readonly Vector2 PerfectPercentPosition = new(347, 332);
            public static readonly Vector2 GreatPercentPosition = new(347, 362);
            public static readonly Vector2 GoodPercentPosition = new(347, 392);
            public static readonly Vector2 PoorPercentPosition = new(347, 422);
            public static readonly Vector2 MissPercentPosition = new(347, 452);
            public static readonly Vector2 MaxComboPercentPosition = new(347, 482);
        }

        public static class Score
        {
            public static readonly Vector2 Position = new(30, 58);
        }

        public static class SongInfo
        {
            public static readonly Vector2 TitlePosition = new(500, 630);
            public static readonly Vector2 ArtistPosition = new(500, 665);
            public const int MaxWidth = 320;
        }

        public static class NewRecord
        {
            public static readonly Vector2 BadgePosition = new(298, 582);
        }

        public static class PlaybackPresentation
        {
            // One group origin on the NX top-left truss band (below the score,
            // above the skill panel); every row derives from it by offset.
            // The bright truss art there requires the dark backdrop below.
            public static readonly Vector2 GroupOrigin = new(30, 108);
            public static readonly Vector2 ProfileOffset = new(0, 0);
            public static readonly Vector2 ScoreBucketOffset = new(0, 26);
            public static readonly Vector2 SaveStatusOffset = new(0, 60);
            public static readonly Vector2 SaveGuidanceOffset = new(0, 87);
            // The hit timing row shares the slot below the save status with the
            // retry guidance; a failed save's guidance takes it.
            public static readonly Vector2 HitTimingOffset = new(0, 87);
            // Exactly two wrapped lines at the small font's line spacing;
            // the backdrop bottom (108 + 87 + 54 + 6 = 255) stays above the
            // skill panel's top edge (260).
            public static readonly Point SaveGuidanceSize = new(420, 54);

            // Line box of the small playback font (NotoSerifJP-14,
            // LineSpacing 27); the status row's bottom (offset 60 +
            // RowHeight = 87) meets the guidance top (offset 87).
            public const int RowHeight = 27;
            // Backdrop margin around the covered rows; its bottom must stay
            // above the skill panel top edge (Y=260).
            public const int BackdropPadding = 6;
            public static readonly Color BackdropColor = Color.Black * 0.6f;

            // Sanity bound on the persisted error detail appended to the
            // FAILED status row. The renderer truncates it further to the
            // row's remaining pixel width; this only stops pathological
            // messages from being measured every frame.
            public const int MaxSaveErrorTextLength = 64;

            public static readonly Color ProfileColor = Color.LightSteelBlue;
            public static readonly Color ScoreBucketColor = Color.LightGray;
            public static readonly Color HitTimingColor = Color.LightSteelBlue;
            public static readonly Color NotStartedColor = Color.Gray;
            public static readonly Color SavingColor = Color.Yellow;
            public static readonly Color SavedColor = Color.LightGreen;
            public static readonly Color FailedColor = Color.OrangeRed;
            public static readonly Color GuidanceColor = Color.Orange;
        }

        #endregion

        #region Fallback Text Rendering

        /// <summary>
        /// Fallback text rendering settings when the font fails to load
        /// </summary>
        public static class FallbackText
        {
            public const int CharacterWidth = 8;
            public const int RectHeight = 20;
        }

        #endregion
    }
}
