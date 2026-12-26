using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// How one line of the results screen is written: face, colour, size, the widest it may
    /// be (0 = no limit) and where its anchor is. An anchor's Y is the vertical centre of
    /// the capitals or digits. <paramref name="Slanted"/> lines go through the slanted pass.
    /// </summary>
    internal readonly record struct ResultTextSlot(
        NeonFace Face, Color Color, Vector2 Anchor = default, NeonAlign Align = NeonAlign.Left,
        int MaxWidth = 0, float Scale = 1f, float Spacing = 0f, bool Slanted = false)
    {
        /// <summary><paramref name="text"/> in this line's face, narrowed or cut to its width.</summary>
        public NeonLabel? Fit(NeonFontSet fonts, string? text) =>
            fonts.Label(Face, text, MaxWidth, Spacing, Scale);
    }

    /// <summary>
    /// The header's difficulty badge: its box, where the chip art goes around it, the
    /// tier's tint for that art and the two texts on it.
    /// </summary>
    internal readonly record struct ResultChip(
        Rectangle Box, Rectangle ArtBounds, Color Tint,
        NeonLabel? Name, ResultTextSlot NameSlot, NeonLabel? Level, ResultTextSlot LevelSlot);

    /// <summary>Where the trophy (none on a failed run) and the left end of the score go.</summary>
    internal readonly record struct ResultScorePlacement(Rectangle? Trophy, Vector2 TextLeft);

    /// <summary>The timing strip laid out around the widths of its four side texts.</summary>
    internal readonly record struct ResultTimingPlacement(
        ResultTextSlot FastLabel, ResultTextSlot Fast, Rectangle Bar,
        ResultTextSlot SlowLabel, ResultTextSlot Slow, ResultTextSlot Average);

    /// <summary>
    /// The CX Neon results screen layout (DTXCX-92), measured from the mockup at 1280x720.
    /// A box is a part's nominal shape, without the glow or shadow its art may add.
    /// </summary>
    internal static class ResultNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("Result.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>The 1280x720 game screen; the sky fills it.</summary>
        public static readonly Rectangle Screen = new(0, 0, 1280, 720);

        /// <summary>The middle of the 555 px left column.</summary>
        private const float ColumnCentre = 277.5f;

        /// <summary>The right column: from the left one to the right margin.</summary>
        private const int RightLeft = 555;
        private const int RightEdge = 1224;
        private const int RightWidth = RightEdge - RightLeft;

        /// <summary>Art: 8_neon_header.png.</summary>
        public static class Header
        {
            public static readonly Point ArtPosition = Point.Zero;
            public static readonly Rectangle Box = new(0, 0, 1280, 74);
        }

        /// <summary>Art: 8_neon_footer.png, with the pad pictures (pad_caps) and icons on it.</summary>
        public static class Footer
        {
            public static readonly Point ArtPosition = new(0, 645);
            public static readonly Rectangle Box = new(0, 655, 1280, 65);

            /// <summary>Crash at the left, the two cymbals on the strike panel.</summary>
            public static readonly IReadOnlyList<(int Lane, Rectangle Bounds)> Pads = new (int, Rectangle)[]
            {
                (0, new(40, 660, 51, 51)), (8, new(1043, 660, 51, 51)), (9, new(1120, 660, 51, 51))
            };

            /// <summary>Back beside the crash, the song list after the cymbals.</summary>
            public static readonly IReadOnlyList<(NeonIcon Icon, Rectangle Bounds)> Icons =
                new (NeonIcon, Rectangle)[]
                {
                    (NeonIcon.Back, new(107, 673, 30, 30)), (NeonIcon.AllSongs, new(1197, 663, 48, 48))
                };
        }

        /// <summary>
        /// The difficulty badge at the header's right: the loading screen's chip art and
        /// sizes, with its right edge fixed and its width following the texts.
        /// </summary>
        public static class Chip
        {
            public const int Right = 1186;
            public const int Top = 17;

            /// <summary>The header's lettering ends just left of here.</summary>
            public const int MinLeft = 560;

            private static readonly ResultTextSlot NameText = new(
                SongTransitionNeonLayout.Badge.NameFace, Color.White,
                Scale: SongTransitionNeonLayout.Badge.NameScale,
                Spacing: SongTransitionNeonLayout.Badge.NameSpacing, Slanted: true);

            private static readonly ResultTextSlot LevelText = new(
                SongTransitionNeonLayout.Badge.LevelFace, Color.White, Align: NeonAlign.Right,
                Scale: SongTransitionNeonLayout.Badge.LevelScale,
                Spacing: SongTransitionNeonLayout.Badge.LevelSpacing, Slanted: true);

            /// <summary>The level always shows whole; a long name is narrowed, then cut.</summary>
            public static ResultChip Fit(NeonFontSet fonts, int tier, string name, string level)
            {
                const float inner = SongTransitionNeonLayout.Badge.PaddingX
                    + SongTransitionNeonLayout.Badge.Border;
                var levelLabel = LevelText.Fit(fonts, level);
                float levelWidth = levelLabel?.Width(LevelText.Spacing) ?? 0f;
                var nameText = NameText with
                {
                    MaxWidth = (int)MathF.Floor(
                        Right - MinLeft - 2f * inner - SongTransitionNeonLayout.Badge.Gap - levelWidth)
                };
                var nameLabel = nameText.Fit(fonts, name);
                float nameWidth = nameLabel?.Width(NameText.Spacing) ?? 0f;

                int width = (int)MathF.Round(SongTransitionNeonLayout.Badge.BoxWidth(nameWidth, levelWidth));
                var box = new Rectangle(Right - width, Top, width, (int)SongTransitionNeonLayout.Badge.Height);
                // The mockup stands the two on one baseline: the taller digits rise above the name.
                return new ResultChip(
                    box, SongTransitionNeonLayout.Badge.ArtBounds(box), NeonPalette.Tier(tier),
                    nameLabel, nameText with { Anchor = new Vector2(box.X + inner, box.Center.Y + 1) },
                    levelLabel, LevelText with { Anchor = new Vector2(box.Right - inner, box.Center.Y - 3) });
            }
        }

        /// <summary>Art: 8_neon_rank_*.png (355x355).</summary>
        public static class Rank
        {
            public static readonly Rectangle Box = new(156, 137, 243, 243);

            /// <summary>The room the art keeps around the badge for its glow and shadows.</summary>
            private const int ArtMargin = 56;

            public static readonly Point ArtPosition = new(Box.X - ArtMargin, Box.Y - ArtMargin);
        }

        /// <summary>Art: 8_neon_rays.png (640x640, white), tinted and turned behind the badge.</summary>
        public static class Rays
        {
            public static readonly Vector2 Center = new(ColumnCentre, 279f);
            public const int Size = 640;

            /// <summary>The art reaches further than the left column, so it is clipped.</summary>
            public static readonly Rectangle Clip = new(
                0, Header.Box.Bottom, RightLeft, Footer.Box.Top - Header.Box.Bottom);

            private const float SecondsPerTurn = 60f;

            public static float RotationDegrees(float elapsedSeconds) =>
                360f * (elapsedSeconds / SecondsPerTurn);
        }

        /// <summary>Art: 8_neon_clear/full_combo/excellent/failed.png (500x170).</summary>
        public static class Outcome
        {
            public static readonly Point ArtPosition = new(28, 335);

            /// <summary>Around the widest lettering's ink.</summary>
            public static readonly Rectangle Box = new(75, 375, 402, 94);
        }

        /// <summary>
        /// The score, with the trophy before it on a clear. Gradient text in the slanted
        /// pass, leaning about <see cref="Text"/>'s anchor row.
        /// </summary>
        public static class Score
        {
            /// <summary>The mockup's 84 px line, over which its gradient runs.</summary>
            public static readonly Rectangle Box = new(0, 487, RightLeft, 84);

            /// <summary>The trophy art's box; the picture has a thin clear margin inside it.</summary>
            public const int TrophySize = 68;
            private const int TrophyGap = 11;

            /// <summary>The trophy stands a little above the middle of the score's line.</summary>
            private const int TrophyLift = 3;

            public static readonly ResultTextSlot Text = new(
                NeonFace.Oxanium63, Color.White, new Vector2(ColumnCentre, 522f), NeonAlign.Center,
                MaxWidth: 435, Slanted: true);

            /// <summary>Centres the number, or the trophy and number together.</summary>
            public static ResultScorePlacement Place(float textWidth, bool trophy)
            {
                float lead = trophy ? TrophySize + TrophyGap : 0;
                float left = ColumnCentre - (lead + textWidth) / 2f;
                Rectangle? picture = trophy
                    ? new Rectangle(
                        (int)MathF.Round(left), Box.Center.Y - TrophySize / 2 - TrophyLift,
                        TrophySize, TrophySize)
                    : null;
                return new ResultScorePlacement(picture, new Vector2(left + lead, Text.Anchor.Y));
            }

            /// <summary>Gold on a clear, pink on a failed run.</summary>
            public static IReadOnlyList<(float At, Color Color)> Stops(bool failed) =>
                failed ? NeonPalette.ResultFailedScoreStops : NeonPalette.ResultScoreStops;

            private static readonly (Vector2, Color)[] GoldCopies =
            {
                (new(-4f, 3f), NeonPalette.ResultScoreGlow), (new(4f, 3f), NeonPalette.ResultScoreGlow),
                (new(0f, -1f), NeonPalette.ResultScoreGlow), (new(0f, 7f), NeonPalette.ResultScoreGlow),
                (new(-3f, 0f), NeonPalette.ResultScoreGlow), (new(3f, 0f), NeonPalette.ResultScoreGlow),
                (new(-3f, 6f), NeonPalette.ResultScoreGlow), (new(3f, 6f), NeonPalette.ResultScoreGlow),
                (new(0f, 3f), NeonPalette.ResultScoreDrop)
            };

            private static readonly (Vector2, Color)[] FailedCopies =
            {
                (new(0f, 3f), NeonPalette.ResultFailedScoreDrop)
            };

            /// <summary>The flat copies under the gradient: drop shadow and, on a clear, glow.</summary>
            public static IReadOnlyList<(Vector2 Offset, Color Color)> Copies(bool failed) =>
                failed ? FailedCopies : GoldCopies;
        }

        /// <summary>The one slot below the score.</summary>
        public static class Notice
        {
            /// <summary>Art: 8_neon_new_record.png (245x73).</summary>
            public static readonly Point NewRecordArtPosition = new(155, 562);
            public static readonly Rectangle NewRecordBox = new(179, 582, 197, 33);

            /// <summary>Art: 8_neon_save_error.png (350x90).</summary>
            public static readonly Point SaveErrorArtPosition = new(103, 558);
            public static readonly Rectangle SaveErrorBox = new(131, 582, 293, 42);

            public static readonly ResultTextSlot Saving = new(
                NeonFace.Medium13, NeonPalette.ResultPlayer, new Vector2(ColumnCentre, 601f), NeonAlign.Center);

            /// <summary>How to retry or leave, below the save error banner.</summary>
            public static readonly ResultTextSlot Hint = new(
                NeonFace.Medium13, NeonPalette.LoadingText, new Vector2(ColumnCentre, 639f), NeonAlign.Center,
                MaxWidth: 535);
        }

        /// <summary>The jacket picture, turned under 8_neon_jacket_frame.png (188x188).</summary>
        public static class Jacket
        {
            public static readonly Point FrameArtPosition = new(520, 55);
            public static readonly Rectangle Box = new(563, 98, 102, 102);
            public static readonly Vector2 Center = new(614f, 149f);
            public const int Size = 90;
            public const float RotationDegrees = -5f;

            /// <summary>The centred square crop of a picture.</summary>
            public static Rectangle Source(int width, int height) =>
                NeonShapes.CoverSource(width, height, Size, Size);

            public static Color PlaceholderColor => NeonPalette.Placeholder;
        }

        /// <summary>
        /// The song title in song select's gold brush style: gradient text turned about
        /// <see cref="Pivot"/>, with 5_neon_title_swoosh.png under it.
        /// </summary>
        public static class Title
        {
            /// <summary>
            /// The mockup's 58 px brush from the 62 pt bake, which is 82.7 px; one pixel more,
            /// so that the baked face spans the mockup's width.
            /// </summary>
            private const float Scale = 59f / (62f * 4f / 3f);

            public static readonly ResultTextSlot Text = new(
                NeonFace.Marker62, Color.White, new Vector2(695f, 132.5f), MaxWidth: 516, Scale: Scale);

            public const float RotationDegrees = -3f;

            /// <summary>
            /// Half the height of the capitals, over which the gradient runs; the face's own
            /// baked size would spread it too far at this scale.
            /// </summary>
            public static readonly float InkHalf = NeonFontSet.Spec(Text.Face).Size * 0.5f * Scale;

            /// <summary>
            /// A title turns about its middle, but no further along than this: a long one
            /// must not sink its left end into the swoosh and the artist.
            /// </summary>
            private const float PivotReach = 150f;

            public static Vector2 Pivot(float width) =>
                new(Text.Anchor.X + Math.Min(width / 2f, PivotReach), Text.Anchor.Y);

            /// <summary>The art has its own slant, so it is drawn upright.</summary>
            public static Rectangle Swoosh(float width) =>
                new((int)Text.Anchor.X, 150, (int)MathF.Round(width) + 13, 24);
        }

        public static class Artist
        {
            public static readonly ResultTextSlot Text = new(
                NeonFace.Medium19, NeonPalette.Artist, new Vector2(695f, 189f),
                MaxWidth: RightEdge - 695, Scale: 0.79f, Spacing: 1.3f);
        }

        /// <summary>Player at the left, rate at the right, speed and pitch between them.</summary>
        public static class PlayerRow
        {
            private const float CenterY = 229f;

            public static readonly ResultTextSlot Name = new(
                NeonFace.Bold15, NeonPalette.ResultPlayer, new Vector2(RightLeft, CenterY),
                MaxWidth: 180);

            public static readonly ResultTextSlot Profile = new(
                NeonFace.Bold15, NeonPalette.ResultPlayer, new Vector2(883.5f, CenterY), NeonAlign.Center,
                MaxWidth: 260);

            public static readonly ResultTextSlot Rate = new(
                NeonFace.Tomorrow16, NeonPalette.ResultRate, new Vector2(1212f, CenterY), NeonAlign.Right,
                MaxWidth: 150);
        }

        /// <summary>
        /// The five judgment rows. Art: 8_neon_row.png (two 677x50 pictures), the glow
        /// 8_neon_bar_glow.png, and between them the flat bar the game fills.
        /// </summary>
        public static class Rows
        {
            public const int RowCount = 5;
            private const int FirstTop = 249;
            private const int Pitch = 55;
            private const int Height = 50;

            /// <summary>The art has 4 px at each side for the row's lean.</summary>
            private const int ArtLeft = RightLeft - 4;
            private const int ArtWidth = 677;

            private const int BarLeft = 737;
            private const int BarDrop = 21;
            private const int BarTrackWidth = 250;
            private const int BarHeight = 9;

            /// <summary>Drawn untinted over the row.</summary>
            public static readonly Rectangle NeutralSource = new(0, 0, ArtWidth, Height);

            /// <summary>Drawn over that, in the judgment's colour.</summary>
            public static readonly Rectangle TintSource = new(0, 52, ArtWidth, Height);

            private static int Top(int row) => FirstTop + Pitch * row;

            public static Rectangle Box(int row) => new(RightLeft, Top(row), RightWidth, Height);

            public static Rectangle ArtBounds(int row) => new(ArtLeft, Top(row), ArtWidth, Height);

            /// <summary>The judgment's colour, for the row's tint, label, bar and glow.</summary>
            public static Color Tint(int row) => NeonPalette.ResultJudgement((JudgementType)row);

            public static ResultTextSlot Label(int row) => new(
                NeonFace.Black19, Tint(row), new Vector2(582f, Top(row) + 25), MaxWidth: 150,
                Spacing: -1f, Slanted: true);

            public static ResultTextSlot Count(int row) => new(
                NeonFace.Oxanium23, Color.White, new Vector2(1102f, Top(row) + 23),
                NeonAlign.Right, MaxWidth: 110, Scale: 28f / (23f * 4f / 3f), Slanted: true);

            public static ResultTextSlot Percent(int row) => new(
                NeonFace.Oxanium15, NeonPalette.ResultPercent, new Vector2(1202f, Top(row) + 25),
                NeonAlign.Right, MaxWidth: 95, Slanted: true);

            public static int BarWidth(double share) => (int)Math.Round(
                BarTrackWidth * Math.Clamp(share, 0.0, 1.0), MidpointRounding.AwayFromZero);

            /// <summary>The coloured part of a row's bar, before its lean.</summary>
            public static Rectangle BarFill(int row, double share) =>
                new(BarLeft, Top(row) + BarDrop, BarWidth(share), BarHeight);

            // The glow art: two 24 px ends and a middle to stretch; the bar starts 12 px in.
            private const int GlowPad = 12;
            private const int GlowEnd = 24;
            private const int GlowMiddle = 4;
            private const int GlowArtWidth = 2 * GlowEnd + GlowMiddle;
            private const int GlowArtHeight = BarHeight + 2 * GlowPad;

            /// <summary>
            /// The pieces of the glow around <paramref name="bar"/>; none for an empty bar.
            /// On a bar shorter than both ends each end is cut to half of the glow's width,
            /// keeping its soft outer side. There is no middle then, and an odd pixel goes to
            /// the left end: the art's full-strength middle would stand out between cut ends.
            /// </summary>
            public static IReadOnlyList<NeonSlice> Glow(Rectangle bar)
            {
                if (bar.Width <= 0)
                    return Array.Empty<NeonSlice>();

                int width = bar.Width + 2 * GlowPad;
                int left = Math.Min(GlowEnd, width - width / 2);
                int right = Math.Min(GlowEnd, width / 2);
                int middle = width - left - right;
                int x = bar.X - GlowPad;
                int y = bar.Y - GlowPad;

                var slices = new List<NeonSlice>
                {
                    new(new(0, 0, left, GlowArtHeight), new(x, y, left, GlowArtHeight))
                };
                if (middle > 0)
                {
                    slices.Add(new(
                        new(GlowEnd, 0, GlowMiddle, GlowArtHeight), new(x + left, y, middle, GlowArtHeight)));
                }
                slices.Add(new(
                    new(GlowArtWidth - right, 0, right, GlowArtHeight),
                    new(x + left + middle, y, right, GlowArtHeight)));
                return slices;
            }
        }

        /// <summary>Art: 8_neon_facts.png behind max combo, skill and notes.</summary>
        public static class Facts
        {
            public static readonly Rectangle Box = new(RightLeft, 535, RightWidth, 66);
            public static readonly Point ArtPosition = new(RightLeft, 535);

            private const int Padding = 17;
            private const int IconSize = 44;
            private const int IconTop = 546;
            private const int IconGap = 7;
            private const int MinGap = 20;
            private const float CenterY = 567.5f;

            private static readonly NeonIcon[] Icons = { NeonIcon.Combo, NeonIcon.Skill, NeonIcon.Notes };

            /// <summary>Each value's share of the panel, so that the three always fit.</summary>
            private const int ValueMaxWidth =
                (RightWidth - 2 * Padding - 3 * (IconSize + IconGap) - 2 * MinGap) / 3;

            /// <summary>A value; its anchor is <see cref="NeonFactCell.ValueLeft"/> of its cell.</summary>
            public static readonly ResultTextSlot Value = new(
                NeonFace.Oxanium23, NeonPalette.LoadingText, MaxWidth: ValueMaxWidth,
                Scale: 29f / (23f * 4f / 3f), Slanted: true);

            /// <summary>Combo at the left edge, notes at the right one, skill midway between.</summary>
            public static IReadOnlyList<NeonFactCell> Cells(
                float comboWidth, float skillWidth, float notesWidth)
            {
                var widths = new[] { comboWidth, skillWidth, notesWidth };
                float taken = comboWidth + skillWidth + notesWidth + 3 * (IconSize + IconGap);
                float gap = (RightWidth - 2 * Padding - taken) / 2f;
                var cells = new NeonFactCell[widths.Length];
                float x = RightLeft + Padding;
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = new NeonFactCell(
                        Icons[i],
                        new Rectangle((int)MathF.Round(x), IconTop, IconSize, IconSize),
                        new Vector2(x + IconSize + IconGap, CenterY));
                    x += IconSize + IconGap + widths[i] + gap;
                }
                return cells;
            }
        }

        /// <summary>
        /// FAST and its count, a bar split in the proportion of the two, SLOW and its count,
        /// with the average on a plate just above the bar's middle.
        /// </summary>
        public static class Timing
        {
            private const float CenterY = 630f;
            private const int CountGap = 12;
            private const int BarGap = 17;
            private const int BarTop = 626;
            private const int BarHeight = 6;
            private const int PlatePadding = 8;
            private const int PlateHeight = 16;

            /// <summary>
            /// The white mark where the two sides meet, as a share of the bar. With hits on
            /// one side only there is no meeting point, and so no mark.
            /// </summary>
            private const double MarkShare = 0.01;

            public static Color FastColor => NeonPalette.ResultFastBar;
            public static Color MarkColor => Color.White;
            public static Color SlowColor => NeonPalette.ResultSlowBar;
            public static Color PlateColor => NeonPalette.ResultPlate;
            public static Color PlateEdgeColor => NeonPalette.ResultPlateEdge;

            private static readonly ResultTextSlot Words = new(
                NeonFace.Bold13, Color.White, new Vector2(RightLeft, CenterY), Scale: 1.04f, Spacing: -1f);

            public static readonly ResultTextSlot FastLabel = Words with { Color = NeonPalette.ResultFast };

            public static readonly ResultTextSlot SlowLabel =
                Words with { Color = NeonPalette.ResultSlow, Align = NeonAlign.Right };

            /// <summary>Either count.</summary>
            public static readonly ResultTextSlot Count = Words;

            private static readonly ResultTextSlot AverageText =
                new(NeonFace.Bold11, Color.White, Align: NeonAlign.Center);

            /// <summary>
            /// Between the facts panel and the bar. On the bar the plate would hide the split
            /// of most runs.
            /// </summary>
            private static float AverageCenterY => (Facts.Box.Bottom + BarTop) / 2f;

            public static ResultTimingPlacement Arrange(
                float fastLabelWidth, float fastWidth, float slowLabelWidth, float slowWidth)
            {
                float fastX = RightLeft + fastLabelWidth + CountGap;
                float slowLabelRight = RightEdge - slowWidth - CountGap;
                int barLeft = (int)MathF.Round(fastX + fastWidth) + BarGap;
                int barRight = (int)MathF.Round(slowLabelRight - slowLabelWidth) - BarGap;
                var bar = new Rectangle(barLeft, BarTop, barRight - barLeft, BarHeight);
                return new ResultTimingPlacement(
                    FastLabel,
                    Count with { Anchor = new Vector2(fastX, CenterY) },
                    bar,
                    SlowLabel with { Anchor = new Vector2(slowLabelRight, CenterY) },
                    Count with { Anchor = new Vector2(RightEdge, CenterY), Align = NeonAlign.Right },
                    AverageText with { Anchor = new Vector2((barLeft + barRight) / 2f, AverageCenterY) });
            }

            /// <summary>
            /// The fast part, the mark and the slow part, which together are the bar. With hits
            /// on both sides each keeps at least one pixel, however few they are.
            /// </summary>
            public static (Rectangle Fast, Rectangle Mark, Rectangle Slow) Split(Rectangle bar, double fastShare)
            {
                int fast = (int)Math.Round(
                    bar.Width * Math.Clamp(fastShare, 0.0, 1.0), MidpointRounding.AwayFromZero);
                int mark = 0;
                if (fastShare is > 0.0 and < 1.0)
                {
                    mark = (int)Math.Round(bar.Width * MarkShare, MidpointRounding.AwayFromZero);
                    fast = Math.Clamp(fast, 1, bar.Width - mark - 1);
                }
                return (
                    new Rectangle(bar.X, bar.Y, fast, bar.Height),
                    new Rectangle(bar.X + fast, bar.Y, mark, bar.Height),
                    new Rectangle(bar.X + fast + mark, bar.Y, bar.Width - fast - mark, bar.Height));
            }

            /// <summary>The plate under the average, around its anchor.</summary>
            public static Rectangle Plate(Vector2 center, float textWidth)
            {
                int width = (int)MathF.Ceiling(textWidth) + 2 * PlatePadding;
                return new Rectangle(
                    (int)MathF.Round(center.X - width / 2f), (int)MathF.Round(center.Y - PlateHeight / 2f),
                    width, PlateHeight);
            }
        }
    }
}
