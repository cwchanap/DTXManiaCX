using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>The icon and places of one fact in the loading screen's facts row.</summary>
    internal readonly record struct NeonFactCell(NeonIcon Icon, Rectangle IconBounds, Vector2 ValueLeft);

    /// <summary>
    /// The CX Neon loading screen layout (DTXCX-97), measured from the mockup at 1280x720.
    /// A Vector2 named ...Left, ...Center or ...Right is where that side of a text goes;
    /// its Y is the vertical centre of the capitals or digits, so faces with other line
    /// boxes still line up.
    /// </summary>
    internal static class SongTransitionNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("Transition.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        private static readonly float ProgressSkewTangent = MathF.Tan(MathHelper.ToRadians(16f));

        /// <summary>
        /// SpriteBatch transform for the unskewed progress pieces: CSS skewX(-16deg) about
        /// the bar's middle row, screen point (640, 660). A point maps to
        /// (x - tan(16) * (y - 660), y), so track, fill and stripes shear together.
        /// </summary>
        internal static Matrix ProgressSkewMatrix => Matrix.Identity with
        {
            M21 = -ProgressSkewTangent,
            M41 = 660f * ProgressSkewTangent
        };

        /// <summary>The 1280x720 game screen.</summary>
        public static readonly Rectangle Screen = new(0, 0, 1280, 720);

        /// <summary>Art: 6_neon_split.png, full-screen overlay over sky and backdrop.</summary>
        public static class Split
        {
            public static readonly Rectangle Bounds = Screen;
        }

        /// <summary>Art: 6_neon_disk.png (536x536), behind the jacket picture.</summary>
        public static class Disk
        {
            public static readonly Point Position = new(32, 52);
            public const int ArtSize = 536;
            public static readonly Vector2 Center = new(300f, 320f);

            /// <summary>One clockwise revolution takes the mockup's 22 seconds.</summary>
            public const float SpinSeconds = 22f;

            /// <summary>SpriteBatch rotation in radians for <paramref name="elapsedSeconds"/>.</summary>
            public static float Rotation(float elapsedSeconds) =>
                MathHelper.TwoPi * (elapsedSeconds / SpinSeconds);
        }

        /// <summary>Art: 6_neon_jacket_frame.png (580x580) over the 366x366 jacket picture.</summary>
        public static class Jacket
        {
            public static readonly Rectangle FrameBounds = new(110, 130, 380, 380);
            public const int FrameSize = 380;
            public static readonly Point FrameArtPosition = new(10, 30);
            public const int FrameArtSize = 580;
            public static readonly Vector2 Center = new(300f, 320f);
            public const float RotationDegrees = -6f;

            /// <summary>The inner picture box: 380 minus the 3 px border and 4 px padding on each side.</summary>
            public static readonly Rectangle PictureBounds = new(117, 137, 366, 366);

            public const int PictureSize = 366;

            /// <summary>The centred square crop of a jacket for the 366 px picture.</summary>
            public static Rectangle PictureSource(int width, int height) =>
                NeonShapes.CoverSource(width, height, PictureSize, PictureSize);

            /// <summary>The plain colour song select uses when no jacket texture loaded.</summary>
            public static Color PlaceholderColor => NeonPalette.Placeholder;
        }

        /// <summary>
        /// The blurred, dimmed jacket behind the split overlay, over 5_neon_background.png.
        /// CSS .bleed .sleeve: 1350x1350 at (-28,-320), blur 8 px, opacity 0.44.
        /// </summary>
        public static class Backdrop
        {
            public static readonly Rectangle Bounds = new(-28, -320, 1350, 1350);
            public const int Size = 1350;
            public const float Opacity = 0.44f;
            public const float BlurRadius = 8f;

            /// <summary>A final side near 1350 / 8 px of blur keeps the enlarged copy soft.</summary>
            public const int BlurTargetSide = 169;

            /// <summary>The jacket's centred square crop drawn over the 1350 px backdrop box.</summary>
            public static Rectangle Source(int width, int height) =>
                NeonShapes.CoverSource(width, height, Size, Size);

            /// <summary>
            /// The square intermediate sizes from the jacket's cover crop down to no more
            /// than <see cref="BlurTargetSide"/> px. Always non-empty, positive and
            /// non-increasing; a 1x1, square, wide or tall jacket all terminate.
            /// </summary>
            public static IReadOnlyList<Point> Steps(int width, int height)
            {
                var steps = new List<Point>();
                int side = Math.Max(1, Math.Min(width, height));
                while (true)
                {
                    steps.Add(new Point(side, side));
                    if (side <= BlurTargetSide)
                        return steps;

                    int next = Math.Max(1, side / 2);
                    if (next >= side)
                        return steps;

                    side = next;
                }
            }
        }

        /// <summary>
        /// The content panel at the left of the screen: starts at x=625, with 555 px of
        /// room for the title, artist and facts.
        /// </summary>
        public static class Content
        {
            public const float PanelLeft = 625f;
            public const int PanelWidth = 555;

            /// <summary>The shared width of the trio rules and badge row: widest child, capped at the panel.</summary>
            public static float Width(float titleWidth, float badgeWidth, float factsMinWidth) =>
                Math.Min(PanelWidth, Math.Max(titleWidth, Math.Max(badgeWidth, factsMinWidth)));

            /// <summary>Drawn width of a label including the extra pixels between its letters.</summary>
            public static float LabelWidth(NeonLabel label, float spacing = 0f) => label.Width(spacing);
        }

        /// <summary>
        /// The gold title (5_neon_title_swoosh.png) under the badge. The mockup's Brush 81 px
        /// text ink is 258.2..320.8 px (centre 289.5; its line box centre 285.5 is not the ink
        /// centre), and Marker62's 62 px capital ink centred on the anchor fills 258.5..320.5.
        /// The title turns -3 degrees about its label-box centre, like the mockup's centre
        /// transform-origin; <see cref="Left"/> reserves the overhang so the rotated corners
        /// stay inside the 555 px panel.
        /// </summary>
        public static class Title
        {
            /// <summary>
            /// Left room reserved for the -3 degree rotation overhang plus the whole-pixel
            /// rounding of the gradient texture's draw origin (the rounded top-left is 629).
            /// </summary>
            public const float RotationInset = 4f;

            /// <summary>Mockup title ink centre at 1280x720 (cap-middle anchor); 285.5 is the line-box centre.</summary>
            public const float InkCentreY = 289.5f;

            public static readonly Vector2 Left = new(Content.PanelLeft + RotationInset, InkCentreY);

            /// <summary>555 px panel less the 4 px rounded inset and the ~2.8 px rotated Marker62 overhang.</summary>
            public const int MaxWidth = 548;

            public const NeonFace LargeFace = NeonFace.Marker62;
            public const NeonFace SmallFace = NeonFace.Marker37;
            public const float RotationDegrees = -3f;
            public const float Pivot = 0.5f;

            /// <summary>The swoosh art sits 5 px left of the title's own edge.</summary>
            public const float SwooshY = 317f;
            public const int SwooshHeight = 24;
            public const int SwooshWidthExtra = 13;

            /// <summary>Large face when the title at 62 pt fits the panel, else the 37 pt face.</summary>
            public static NeonFace Face(float widthAt62) => widthAt62 <= MaxWidth ? LargeFace : SmallFace;

            /// <summary>
            /// The title's face and fitted label: line breaks and whitespace runs collapse to
            /// single spaces, then Marker62 is used when the whole title at its natural width
            /// fits <see cref="MaxWidth"/>, else Marker37; the chosen face is fitted so both
            /// its rotated label box and real glyph ink stay in the panel (narrowing to 60%
            /// and cutting with an ellipsis when needed). Null when the chosen face is not
            /// loaded or the title cannot fit the panel at any width.
            /// </summary>
            public static (NeonFace Face, NeonLabel? Label) Fit(NeonFontSet fonts, string? title)
            {
                title = SingleLine(title);
                var natural = fonts.Label(LargeFace, title);
                var face = Face(natural?.Size.X ?? float.PositiveInfinity);
                if (face == LargeFace && natural is { } large && !FitsPanel(large))
                    face = SmallFace;
                return (face, FitToPanel(fonts, face, title));
            }

            /// <summary>
            /// Axis-aligned screen bounds of the rotated label box and its real glyph ink
            /// (which can overhang the measured advance, e.g. Permanent Marker's ']' or '}'),
            /// using the rounded draw origin that <see cref="NeonGradientText.Render"/> writes.
            /// </summary>
            public static NeonInkBounds RotatedExtent(NeonLabel label)
            {
                var topLeft = label.TopLeft(Left);
                var position = NeonGradientText.MeasureTarget(new[] { (label, topLeft) }).Position;
                var drawn = NeonGradientText.DrawnOrigin(topLeft, position);
                var ink = NeonText.InkBounds(label);
                var pivot = PivotPoint(label);
                var rotation = Matrix.CreateRotationZ(MathHelper.ToRadians(RotationDegrees));
                var corners = new[]
                {
                    drawn,
                    drawn + new Vector2(label.Size.X, 0f),
                    drawn + label.Size,
                    drawn + new Vector2(0f, label.Size.Y),
                    drawn + new Vector2(ink.Left, ink.Top),
                    drawn + new Vector2(ink.Right, ink.Top),
                    drawn + new Vector2(ink.Right, ink.Bottom),
                    drawn + new Vector2(ink.Left, ink.Bottom)
                };
                float left = float.MaxValue, top = float.MaxValue;
                float right = float.MinValue, bottom = float.MinValue;
                foreach (var corner in corners)
                {
                    var rotated = pivot + Vector2.Transform(corner - pivot, rotation);
                    left = MathF.Min(left, rotated.X);
                    top = MathF.Min(top, rotated.Y);
                    right = MathF.Max(right, rotated.X);
                    bottom = MathF.Max(bottom, rotated.Y);
                }
                return new NeonInkBounds(left, top, right, bottom);
            }

            /// <summary>Whether the rotated label box and glyph ink all stay in the panel.</summary>
            public static bool FitsPanel(NeonLabel label)
            {
                var extent = RotatedExtent(label);
                const float tolerance = 0.01f;
                return extent.Left >= Content.PanelLeft - tolerance
                    && extent.Right <= Content.PanelLeft + Content.PanelWidth + tolerance
                    && extent.Top >= -tolerance
                    && extent.Bottom <= Screen.Height + tolerance;
            }

            private static string? SingleLine(string? title)
            {
                if (string.IsNullOrEmpty(title))
                    return title;
                var text = new StringBuilder(title.Length);
                bool gap = false;
                foreach (char c in title)
                {
                    if (char.IsWhiteSpace(c))
                    {
                        gap = text.Length > 0;
                        continue;
                    }
                    if (gap)
                    {
                        text.Append(' ');
                        gap = false;
                    }
                    text.Append(c);
                }
                return text.ToString();
            }

            private static NeonLabel? FitToPanel(NeonFontSet fonts, NeonFace face, string? title)
            {
                // NeonText.Fit caps the advance, not overhanging glyph ink; shrink the
                // advance cap by the rotated overflow until its narrow/cut result fits too.
                int limit = MaxWidth;
                while (limit > 0)
                {
                    if (fonts.Label(face, title, limit) is not { } label)
                        return null;
                    if (FitsPanel(label))
                        return label;

                    float overrun = RotatedExtent(label).Right -
                        (Content.PanelLeft + Content.PanelWidth);
                    if (overrun <= 0f)
                        return null;
                    limit -= Math.Max(1, (int)MathF.Ceiling(overrun) + 1);
                }
                return null;
            }

            /// <summary>
            /// The screen point the title turns about: the centre of its label box, so it
            /// includes <see cref="NeonLabel.Drop"/> (anchor.Y + Drop at <see cref="Pivot"/> 0.5,
            /// e.g. 287 for Marker62), matching the mockup's centre transform-origin.
            /// </summary>
            public static Vector2 PivotPoint(NeonLabel label) => label.TopLeft(Left) + label.Size * Pivot;

            public static Rectangle Swoosh(float titleWidth) => new(
                (int)(Content.PanelLeft - 5f), (int)SwooshY,
                (int)MathF.Round(titleWidth) + SwooshWidthExtra, SwooshHeight);
        }

        /// <summary>The artist under the title, one line inside the panel (mockup Kanit Medium 25 px).</summary>
        public static class Artist
        {
            public static readonly Vector2 Left = new(Content.PanelLeft, 368f);
            public const int MaxWidth = Content.PanelWidth;
            public const float Spacing = 1.3f;
            public const NeonFace Face = NeonFace.Medium19;
        }

        /// <summary>
        /// Art: 6_neon_chip.png (tier-tinted) and 6_neon_chip_shade.png (untinted), both
        /// 278x106 three-sliced with 48 px ends. The white box is 214x42 at local (32, 32).
        /// Draw them at <see cref="ArtBounds"/> over the box returned by <see cref="Bounds"/>
        /// only when the chart exists. The level is never narrowed; a long name fits
        /// <see cref="NameMaxWidth"/> first.
        /// </summary>
        public static class Badge
        {
            public const float BoxLeft = Content.PanelLeft;
            public const float BoxTop = 162f;
            public const float Height = 42f;
            public const float PaddingX = 19f;
            public const float Border = 1f;
            public const float Gap = 22f;
            public const float SkewDegrees = -10f;
            public const float TextCenterY = BoxTop + Height / 2f;

            /// <summary>
            /// Real baked sizing for the mockup badge (Kanit Black 21 px; Oxanium 28 px):
            /// Kanit-Black 17 pt is 15 px caps; at 0.90 it is 13.5 px caps and 99 px for the
            /// sample name. Its baked +1 px tracking is the mockup's 1 px letter-spacing, so
            /// no extra spacing is added. Oxanium 23 pt at 0.89 is 19.6 px digits and 53 px
            /// for "7.35" with the mockup's -1 px level spacing.
            /// </summary>
            public const NeonFace NameFace = NeonFace.Black17;
            public const float NameScale = 0.9f;
            public const float NameSpacing = 0f;
            public const NeonFace LevelFace = NeonFace.Oxanium23;
            public const float LevelScale = 0.89f;
            public const float LevelSpacing = -1f;

            public const int ArtWidth = 278;
            public const int ArtHeight = 106;
            public const int ArtInset = 32;
            public const int ArtSlice = 48;

            /// <summary>Box width for the drawn name and whole level widths: border, padding and gap plus both texts.</summary>
            public static float BoxWidth(float nameWidth, float levelWidth) =>
                2f * PaddingX + 2f * Border + Gap + nameWidth + levelWidth;

            public static Rectangle Bounds(float nameWidth, float levelWidth) => new(
                (int)BoxLeft, (int)BoxTop, (int)MathF.Round(BoxWidth(nameWidth, levelWidth)), (int)Height);

            /// <summary>Room left for the name beside the level, keeping the box inside the panel.</summary>
            public static int NameMaxWidth(float levelWidth) => (int)MathF.Floor(
                Math.Max(0f, Content.PanelWidth - (2f * PaddingX + 2f * Border + Gap) - levelWidth));

            /// <summary>Left anchor of the name; the centre line is not moved by the skew.</summary>
            public static Vector2 NameLeft(Rectangle box) => new(box.X + Border + PaddingX, TextCenterY);

            /// <summary>Right anchor of the level; the centre line is not moved by the skew.</summary>
            public static Vector2 LevelRight(Rectangle box) => new(box.Right - Border - PaddingX, TextCenterY);

            /// <summary>The three-slice destination of both chip textures for <paramref name="box"/>.</summary>
            public static Rectangle ArtBounds(Rectangle box) => new(
                box.X - ArtInset, box.Y - ArtInset, box.Width + 2 * ArtInset, ArtHeight);

            public static Color TierColor(int tier) => NeonPalette.Tier(tier);
        }

        /// <summary>
        /// Tempo, duration and notes icons (ui_icons.png) and values between the two rules
        /// at y 414 and 477, spaced like the mockup's flex row.
        /// </summary>
        public static class Facts
        {
            public const float RuleTopY = 414f;
            public const float RuleBottomY = 477f;
            public const int PaddingY = 13;
            public const int IconSize = 36;
            public const int IconTextGap = 7;
            public const int MinGap = 27;
            public const int IconTop = 428;
            public const float IconCenterY = 446f;
            public const float ValueCenterY = 445f;

            /// <summary>
            /// Real baked sizing for the mockup values (Oxanium 27 px, no tracking): Oxanium
            /// 23 pt at 0.87 is 27 px, 19.1 px digits and 46.98/54.81/70.47 px for the sample
            /// 176 / 3:42 / 1,186 (mockup 46.82/54.57/70.17).
            /// </summary>
            public const NeonFace ValueFace = NeonFace.Oxanium23;
            public const float ValueScale = 0.87f;

            /// <summary>
            /// Each value's equal share of the panel's value room: (555 - 3*(36+7) - 2*27) / 3
            /// = 124 px, so three fitted values never push a cell past the 555 px row.
            /// </summary>
            public const int ValueMaxWidth =
                (Content.PanelWidth - 3 * (IconSize + IconTextGap) - 2 * MinGap) / 3;

            private static readonly NeonIcon[] Icons = { NeonIcon.Tempo, NeonIcon.Duration, NeonIcon.Notes };

            /// <summary>The narrowest row that still keeps the 27 px minimum gaps.</summary>
            public static float MinWidth(float bpmWidth, float durationWidth, float notesWidth) =>
                3f * (IconSize + IconTextGap) + bpmWidth + durationWidth + notesWidth + 2f * MinGap;

            /// <summary>
            /// The three fitted value labels in tempo, duration and notes order. Each is
            /// narrowed to 60% and then cut to <see cref="ValueMaxWidth"/> by the shared
            /// <see cref="NeonText.Fit"/> rule; null only when the face is not loaded.
            /// </summary>
            public static IReadOnlyList<NeonLabel?> FitValues(
                NeonFontSet fonts, string? bpm, string? duration, string? notes) =>
                new[]
                {
                    fonts.Label(ValueFace, bpm, ValueMaxWidth, 0f, ValueScale),
                    fonts.Label(ValueFace, duration, ValueMaxWidth, 0f, ValueScale),
                    fonts.Label(ValueFace, notes, ValueMaxWidth, 0f, ValueScale)
                };

            /// <summary>
            /// The three cells across <paramref name="width"/>, with equal space to spare
            /// between them (callers pass a width from <see cref="Content.Width"/> with
            /// <see cref="MinWidth"/> and widths measured from <see cref="FitValues"/>, so the
            /// gap is never below <see cref="MinGap"/>).
            /// </summary>
            public static IReadOnlyList<NeonFactCell> Cells(
                float width, float bpmWidth, float durationWidth, float notesWidth)
            {
                var valueWidths = new[] { bpmWidth, durationWidth, notesWidth };
                float total = 0f;
                foreach (float valueWidth in valueWidths)
                    total += IconSize + IconTextGap + valueWidth;

                float gap = width > total ? (width - total) / 2f : MinGap;
                var cells = new NeonFactCell[valueWidths.Length];
                float x = Content.PanelLeft;
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = new NeonFactCell(
                        Icons[i],
                        new Rectangle((int)MathF.Round(x), IconTop, IconSize, IconSize),
                        new Vector2(x + IconSize + IconTextGap, ValueCenterY));
                    x += IconSize + IconTextGap + valueWidths[i] + gap;
                }
                return cells;
            }

            public static Rectangle TopRule(float width) => new(
                (int)Content.PanelLeft, (int)RuleTopY, (int)MathF.Round(width), 1);

            public static Rectangle BottomRule(float width) => new(
                (int)Content.PanelLeft, (int)RuleBottomY, (int)MathF.Round(width), 1);
        }

        /// <summary>
        /// The bottom status row: LOADING on the left, the percentage on the right and the
        /// playback profile centred between them when speed or pitch is off the default
        /// (CSS .loadStatus left 68, width 1144, bottom 52).
        /// </summary>
        public static class Status
        {
            /// <summary>Kanit-Black 17 pt (22.7 px, 15 px caps) matches the mockup's Kanit 900 23 px.</summary>
            public const NeonFace Face = NeonFace.Black17;

            /// <summary>No extra tracking: Kanit-Black 17 bakes the mockup's 1 px letter-spacing.</summary>
            public const float Spacing = 0f;

            public const float Left = 68f;
            public const float Width = 1144f;
            public const float Bottom = 52f;
            public const float TextCenterY = 626f;
            public const float SkewDegrees = -9f;
            public const int PlaybackMaxWidth = 900;

            public static readonly Vector2 LoadingLeft = new(Left, TextCenterY);
            public static readonly Vector2 PercentRight = new(Left + Width, TextCenterY);
            public static readonly Vector2 PlaybackCenter = new(Left + Width / 2f, TextCenterY);
        }

        /// <summary>
        /// Art: 6_neon_progress_track.png (1144x16), 6_neon_progress_fill.png (1200x60)
        /// and 6_neon_progress_stripes.png (1138x10), all drawn in pre-skew coordinates
        /// under <see cref="ProgressSkewMatrix"/> as described in System/README.md.
        /// </summary>
        public static class Progress
        {
            public static readonly Rectangle Track = new(68, 652, 1144, 16);
            public static readonly Rectangle FillContent = new(71, 655, 1138, 10);
            public static readonly Point FillTextureSize = new(1200, 60);
            public static readonly Rectangle FillTextureContent = new(31, 25, 1138, 10);
            public const int FillWidth = 1138;
            public const int FillHeight = 10;
            public const float FillDrawY = 630f;
            public static readonly Point StripesPosition = new(71, 655);

            /// <summary>Elapsed over the delay, held between 0 and 1; a zero delay is complete.</summary>
            public static float Fraction(double elapsedSeconds, double durationSeconds)
            {
                if (durationSeconds <= 0)
                    return 1f;
                if (elapsedSeconds <= 0)
                    return 0f;
                return (float)Math.Min(1.0, elapsedSeconds / durationSeconds);
            }

            /// <summary>W = clamp(round(1138 * progress), 0, 1138).</summary>
            public static int Width(float progress)
            {
                double clamped = Math.Clamp((double)progress, 0.0, 1.0);
                return Math.Clamp(
                    (int)Math.Round(FillWidth * clamped, MidpointRounding.AwayFromZero), 0, FillWidth);
            }

            /// <summary>Whole percentage shown on the strip, clamped to 0..100.</summary>
            public static int Percent(float progress)
            {
                double clamped = Math.Clamp((double)progress, 0.0, 1.0);
                return Math.Clamp(
                    (int)Math.Round(100.0 * clamped, MidpointRounding.AwayFromZero), 0, 100);
            }

            public static string PercentText(float progress) =>
                Percent(progress).ToString(CultureInfo.InvariantCulture) + "%";

            /// <summary>Horizontal scale of the fill texture for the filled width W.</summary>
            public static float FillScale(int width) => width / (float)FillWidth;

            /// <summary>Fill texture draw position for W: x = 71 - 31s, y = 630.</summary>
            public static Vector2 FillPosition(int width) => new(
                FillContent.X - FillTextureContent.X * FillScale(width), FillDrawY);

            /// <summary>Left-anchored source rectangle for the fixed stripes at width W.</summary>
            public static Rectangle StripesSource(int width) => new(
                0, 0, Math.Clamp(width, 0, FillWidth), FillHeight);
        }
    }
}
