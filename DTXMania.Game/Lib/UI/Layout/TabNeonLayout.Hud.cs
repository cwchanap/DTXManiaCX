#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// The difficulty chip as fitted: its box without the glow, the art's place with it, and
    /// the two texts.
    /// </summary>
    internal readonly record struct TabNeonChip(
        Rectangle Box, Rectangle Art, NeonLabel? Name, NeonTextSlot NameSlot, NeonLabel? Level, NeonTextSlot LevelSlot);

    /// <summary>
    /// Pictures, sheet cells and texts around the strip. A box is a part's nominal shape,
    /// without the glow its art may add; a slot's anchor Y is the middle of the capitals or digits.
    /// </summary>
    internal static partial class TabNeonLayout
    {
        /// <summary>Every face the screen writes with.</summary>
        public static readonly IReadOnlyList<NeonFace> Faces = new[]
        {
            NeonFace.Script42, NeonFace.Tomorrow12, NeonFace.Tomorrow13, NeonFace.Tomorrow17, NeonFace.Tomorrow38,
            NeonFace.Caps11, NeonFace.Caps13, NeonFace.Caps14, NeonFace.Caps15, NeonFace.Caps20,
            NeonFace.Oxanium12
        };

        /// <summary>
        /// Every part the screen takes from one of its sheets, or none for a picture drawn whole
        /// or a sheet of another screen.
        /// </summary>
        public static IEnumerable<Rectangle> SheetCells(string path) => path switch
        {
            TexturePath.NeonPlayTabLegend => new[] { LegendSource(false), LegendSource(true) }
                .Concat(Lanes.Select(lane => LitPlateSource(lane, false)))
                .Concat(Lanes.Select(lane => LitPlateSource(lane, true))),
            TexturePath.NeonPlayTabJudgements => Enum.GetValues<JudgementType>()
                .SelectMany(word => new[] { WordCell(word, glow: false), WordCell(word, glow: true) }),
            TexturePath.NeonPlayTabCombo => Enumerable.Range(0, 10)
                .SelectMany(digit => new[] { ComboGlowCell(digit), ComboDigitCell(digit) }).Append(ComboLabelSource),
            TexturePath.NeonPlayTabParts => new[]
            {
                WavePart, LifeLitPart, LifeUnlitPart, AccentsPart, UnderlinePart, HeartPart, PlayheadPart, DividerPart
            },
            _ => Array.Empty<Rectangle>()
        };

        private static IEnumerable<int> Lanes => Enumerable.Range(0, PerformanceUILayout.LaneCount);

        #region Pictures behind the strip

        public static readonly Rectangle Screen = new(0, 0, 1280, 720);

        /// <summary>The song's own jacket behind the header; what lies outside the header is cut off.</summary>
        public static readonly Rectangle Cover = new(CoverSquare.X, 0, CoverSquare.Width, CoverFade.Height);

        private static Rectangle CoverSquare => new(342, -45, 454, 454);

        /// <summary>cover_fade.png, in the background's colour, over the cover.</summary>
        public static Rectangle CoverFade => new(0, 0, 1280, 233);

        /// <summary>The part of a jacket the header shows: its middle square, cut as <see cref="Cover"/> is.</summary>
        public static Rectangle CoverSource(int width, int height)
        {
            var square = NeonShapes.CoverSource(width, height, CoverSquare.Width, CoverSquare.Height);
            float scale = square.Height / (float)CoverSquare.Height;
            int top = (int)MathF.Round((Cover.Top - CoverSquare.Top) * scale);
            return new Rectangle(
                square.X, square.Y + top, square.Width, (int)MathF.Floor(Cover.Height * scale));
        }

        /// <summary>strip.png, with the glow of its edge lines.</summary>
        public static readonly Rectangle StripPicture = new(0, 196, 1280, 410);

        /// <summary>marker.png, centred on <see cref="MarkerX"/>.</summary>
        public static readonly Rectangle Marker = new(160, 200, 120, 402);

        #endregion

        #region Measures

        /// <summary>
        /// Barlines, beat lines and measure numbers stand this far before their time, because a
        /// note is centred on its own: no line runs through the notehead it leads to.
        /// </summary>
        public const int LineLead = 18;

        private const int BarlineGap = 3;

        /// <summary>
        /// A barline stands further ahead when the measure starts with a wide mark, such as a
        /// whole note: <paramref name="reach"/> is how far that mark starts before its time.
        /// </summary>
        public static int BarlineLead(float reach) =>
            Math.Max(LineLead, (int)MathF.Ceiling(reach) + BarlineGap + BarlineWidth);

        public const int BarlineTop = 389;
        public const int BarlineBottom = 501;
        public const int BarlineWidth = 3;
        public static readonly Color BarlineColor = new(0xe0, 0xeb, 0xff);

        /// <summary>The thin line above and below the staff.</summary>
        public static readonly IReadOnlyList<(int Top, int Bottom)> MeasureLines = new[] { (253, BarlineTop), (BarlineBottom, 545) };
        public static readonly Color MeasureLineColor = new Color(0x85, 0x9f, 0xff) * 0.48f;

        /// <summary>One beat line is a column of 3 px dashes.</summary>
        public const int BeatLineTop = 255;
        public const int BeatLineBottom = 538;
        public const int BeatDash = 3;
        public const int BeatDashPitch = 10;
        public static readonly Color BeatLineColor = new Color(0x77, 0x91, 0xef) * 0.29f;

        /// <summary>Its anchor's X is the distance from the barline.</summary>
        public static readonly NeonTextSlot MeasureNumber = new(
            NeonFace.Oxanium12, new Color(0xa7, 0xba, 0xf1), new Vector2(10f, 538.5f));

        /// <summary>Notes are written in this colour, except their heads when they are coloured.</summary>
        public static readonly Color Ink = new(0xe9, 0xf2, 0xff);

        #endregion

        #region Legend

        /// <summary>The column at the left edge, which hides the notes that have passed.</summary>
        public static readonly Rectangle Legend = new(0, 235, 195, 332);

        /// <summary>The column in legend.png, with pictures alone or room for the names.</summary>
        public static Rectangle LegendSource(bool names) => new(names ? 197 : 0, 0, Legend.Width, Legend.Height);

        private static readonly Point LitPlateSize = new(100, 52);

        /// <summary>A pad's plate as it looks while the pad is hit.</summary>
        public static Rectangle LitPlateSource(int lane, bool names) =>
            new(new Point(lane * LitPlateSize.X, names ? 386 : 334), LitPlateSize);

        public static Rectangle LitPlateBounds(int lane, bool names)
        {
            var (left, width) = (InOuterColumn(lane), names) switch
            {
                (true, true) => (16, 72),
                (false, true) => (109, 72),
                (true, false) => (34, 58),
                (false, false) => (120, 58)
            };
            return new Rectangle(
                new Point(left + width / 2 - LitPlateSize.X / 2, (int)PadY(lane) - LitPlateSize.Y / 2), LitPlateSize);
        }

        /// <summary>The square a pad's picture is fitted into.</summary>
        public static Rectangle PadBox(int lane, bool names)
        {
            int size = names ? 31 : 34;
            float middle = (InOuterColumn(lane), names) switch
            {
                (true, true) => 36f,
                (false, true) => 129f,
                (true, false) => 61.5f,
                (false, false) => 147.5f
            };
            return new Rectangle((int)MathF.Round(middle - size / 2f), (int)PadY(lane) - size / 2, size, size);
        }

        /// <summary>Pads on even staff steps stand in the outer of the two columns, so none covers its neighbour.</summary>
        private static bool InOuterColumn(int lane) => PadSteps[lane] % 2 == 0;

        #endregion

        #region Header

        /// <summary>record.png, open in the middle for the jacket.</summary>
        public static readonly Rectangle Record = new(4, -10, 160, 164);
        public static readonly Rectangle RecordBox = new(20, 8, 122, 126);
        public static readonly Vector2 JacketCentre = new(84f, 70.5f);
        public const int JacketSize = 78;
        public const float JacketDegrees = -9f;

        public static readonly Rectangle TitleBox = new(150, 0, 312, 97);

        /// <summary>Its anchor is the title's left end; the title then turns about its middle.</summary>
        public static readonly NeonTextSlot Title = new(
            NeonFace.Script42, Color.White, new Vector2(166f, 51f), MaxWidth: 278);
        public const float TitleDegrees = -4f;

        /// <summary>White over gold to pink, on a red shadow and a soft glow.</summary>
        public static readonly NeonTitleLook TitleLook = new(
            new[]
            {
                (0.28f, Color.White), (0.47f, new Color(0xff, 0xef, 0x9c)), (0.63f, new Color(0xff, 0xb0, 0x3f)),
                (0.80f, new Color(0xff, 0x61, 0x7c))
            },
            TitleGlow().Append((new Vector2(1f, 2f), new Color(0xb1, 0x1f, 0x6c))).ToArray(),
            InkHalf: 46f);

        private static IEnumerable<(Vector2 Offset, Color Color)> TitleGlow()
        {
            for (int i = 0; i < 8; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathHelper.PiOver4);
                yield return (new Vector2(6f * cos, 4f + 6f * sin), new Color(0xff, 0x20, 0x62) * 0.05f);
            }
        }

        /// <summary>The middle and the size of the line under a title of this width; it turns with the title.</summary>
        public static (Vector2 Centre, Point Size) Underline(float titleWidth)
        {
            const float below = 34f;
            float radians = MathHelper.ToRadians(TitleDegrees);
            var middle = Title.Anchor + new Vector2(titleWidth / 2f - 1f, 0f);
            return (
                middle + new Vector2(-MathF.Sin(radians), MathF.Cos(radians)) * below,
                new Point((int)MathF.Round(titleWidth) + 13, UnderlinePart.Height));
        }

        public static readonly Rectangle ArtistBox = new(168, 97, 288, 18);

        public static readonly NeonTextSlot Artist = new(
            NeonFace.Caps14, new Color(0xbb, 0xd8, 0xff), new Vector2(171f, 104.5f), MaxWidth: 280, Spacing: 2.4f);

        public static readonly Rectangle ScoreBox = new(735, 26, 307, 52);

        public static readonly NeonTextSlot Score = new(
            NeonFace.Tomorrow38, Color.White, new Vector2(1039f, 54.25f), NeonAlign.Right, MaxWidth: 300, Slanted: true);

        /// <summary>The same digits, a little lower, under the score.</summary>
        public static readonly NeonTextSlot ScoreShadow = Score with
        {
            Color = new Color(0x49, 0x63, 0xb4),
            Anchor = Score.Anchor + new Vector2(0f, 2f)
        };

        /// <summary>The widest the difficulty chip gets.</summary>
        public static readonly Rectangle ChipRoom = new(700, 91, 222, 33);

        private const float ChipPadding = 14.5f;
        private const float ChipGap = 10f;
        // How far the chip's art reaches beyond the box: its glow, and at the sides its slant.
        private const int ChipGlow = 24;
        private const int ChipGlowSides = 29;

        private static readonly NeonTextSlot ChipName = new(
            NeonFace.Caps13, Color.White, new Vector2(0f, 107f), Spacing: 1f, Slanted: true);

        private static readonly NeonTextSlot ChipLevel = new(
            NeonFace.Tomorrow13, Color.White, new Vector2(ChipRoom.Right - ChipPadding, 107f), NeonAlign.Right,
            Slanted: true);

        /// <summary>
        /// The chip keeps its right end and grows to the left with the name. The level always
        /// shows whole; a name too long for <see cref="ChipRoom"/> is narrowed, then cut.
        /// </summary>
        public static TabNeonChip Chip(NeonFontSet fonts, string name, string level)
        {
            float edges = 2f * ChipPadding + ChipGap;
            var (nameLabel, levelLabel) = NeonDifficultyChip.Fit(
                fonts, ChipRoom.Width - edges, ChipName, ChipLevel, name, level);
            int width = (int)MathF.Ceiling(
                edges + (nameLabel?.Width(ChipName.Spacing) ?? 0f) + (levelLabel?.Width() ?? 0f));
            var box = new Rectangle(ChipRoom.Right - width, ChipRoom.Y, width, ChipRoom.Height);
            var art = box;
            art.Inflate(ChipGlowSides, ChipGlow);
            return new TabNeonChip(
                box, art, nameLabel, ChipName with { Anchor = new Vector2(box.Left + ChipPadding, ChipName.Anchor.Y) },
                levelLabel, ChipLevel);
        }

        private static readonly Color HeaderFact = new(0xc1, 0xd9, 0xff);

        public static readonly Rectangle TempoBox = new(940, 96, 60, 22);
        public static readonly Rectangle TempoIcon = new(941, 96, 22, 22);
        public static readonly NeonTextSlot TempoValue = new(
            NeonFace.Caps13, HeaderFact, new Vector2(970.5f, 107f), MaxWidth: 29);

        public static readonly Rectangle HeaderRule = new(1003, 98, 2, 18);
        public static readonly Color HeaderRuleColor = new(0x40, 0x54, 0x8c);

        public static readonly Rectangle ScrollBox = new(1008, 96, 56, 22);
        public static readonly NeonTextSlot ScrollValue = new(
            NeonFace.Tomorrow13, HeaderFact, new Vector2(1019f, 107.75f), MaxWidth: 45);

        /// <summary>"x1.5" as this screen writes it, with a real multiplication sign.</summary>
        public static string ScrollText(string scrollSpeed) => "×" + scrollSpeed.TrimStart('x');

        #endregion

        #region Combo

        /// <summary>Screen y of a digit cell's top.</summary>
        public const int ComboTop = 134;
        private const int ComboPenX = 14;
        private const int ComboLabelPenX = 24;
        private const int ComboLabelTop = 160;
        private const int ComboLabelGap = 12;
        private const int ComboLabelWidth = 68;
        // Where the digits' ink starts and ends on screen.
        private const int ComboInkTop = 154;
        private const int ComboInkBottom = 199;

        /// <summary>Pen step after each digit 0 to 9.</summary>
        public static readonly IReadOnlyList<int> ComboAdvances = new[] { 39, 27, 39, 40, 40, 40, 41, 34, 40, 42 };

        /// <summary>A digit's soft glow in combo.png. Draw every glow before any digit.</summary>
        public static Rectangle ComboGlowCell(int digit) => new(digit * 72, 0, 72, 84);

        public static Rectangle ComboDigitCell(int digit) => new(digit * 72, 84, 72, 84);

        public static readonly Rectangle ComboLabelSource = new(0, 168, 120, 56);

        /// <summary>The digits of a combo and the left end of each one's cell on screen.</summary>
        public static IReadOnlyList<(int Digit, int X)> ComboDigits(int combo)
        {
            var text = Digits(combo);
            var digits = new (int, int)[text.Length];
            float pen = ComboLeft(text);
            for (int i = 0; i < digits.Length; i++)
            {
                int digit = text[i] - '0';
                digits[i] = (digit, (int)MathF.Round(pen) - ComboPenX);
                pen += ComboAdvances[digit];
            }
            return digits;
        }

        /// <summary>Where the label's cell goes, after the digits.</summary>
        public static Rectangle ComboLabel(int combo)
        {
            var text = Digits(combo);
            return new Rectangle(
                (int)MathF.Round(ComboLeft(text) + ComboNumberWidth(text)) + ComboLabelGap - ComboLabelPenX,
                ComboLabelTop, ComboLabelSource.Width, ComboLabelSource.Height);
        }

        /// <summary>Digits and label, centred over the marker.</summary>
        public static Rectangle ComboBox(int combo)
        {
            var text = Digits(combo);
            return new Rectangle(
                (int)MathF.Round(ComboLeft(text)), ComboInkTop,
                ComboNumberWidth(text) + ComboLabelGap + ComboLabelWidth, ComboInkBottom - ComboInkTop);
        }

        /// <summary>The middle of the digits, where the ring of a hundred opens.</summary>
        public static Vector2 ComboRingCentre(int combo)
        {
            var text = Digits(combo);
            return new Vector2(ComboLeft(text) + ComboNumberWidth(text) / 2f, (ComboInkTop + ComboInkBottom) / 2f);
        }

        private static string Digits(int combo) => Math.Max(0, combo).ToString(CultureInfo.InvariantCulture);

        private static int ComboNumberWidth(string digits)
        {
            int width = 0;
            foreach (char digit in digits)
                width += ComboAdvances[digit - '0'];
            return width;
        }

        private static float ComboLeft(string digits) =>
            MarkerX - (ComboNumberWidth(digits) + ComboLabelGap + ComboLabelWidth) / 2f;

        #endregion

        #region Judgment word and timing

        /// <summary>A word in judgements.png, with its glow in the second row.</summary>
        public static Rectangle WordCell(JudgementType judgement, bool glow) =>
            new(new Point((int)judgement * 199, glow ? 53 : 0), WordCellSize);

        /// <summary>The timing text beside the word; its colour comes with the text.</summary>
        public static readonly NeonTextSlot TimingLine = new(
            NeonFace.Caps11, Color.White, new Vector2(337f, 217f), Spacing: 0.1f);

        /// <summary>
        /// "FAST −22 ms", "SLOW +22 ms", or "0 ms" for a hit that rounds to zero, which the
        /// counters count as neither.
        /// </summary>
        public static (string Text, Color Color) Timing(double deltaMs)
        {
            int rounded = PerformanceUILayout.HitTimingFeedback.ProjectDelta(deltaMs).RoundedMilliseconds;
            string number = Math.Abs(rounded).ToString(CultureInfo.InvariantCulture);
            return rounded switch
            {
                0 => ("0 ms", Color.White),
                < 0 => ($"FAST −{number} ms", new Color(0x73, 0xe8, 0xff)),
                _ => ($"SLOW +{number} ms", new Color(0xff, 0x91, 0xc5))
            };
        }

        #endregion

        #region Life and measure

        // Sources in parts.png.
        public static readonly Rectangle WavePart = new(0, 0, 1053, 40);
        public static readonly Rectangle LifeLitPart = new(0, 42, 552, 34);
        public static readonly Rectangle LifeUnlitPart = new(0, 78, 552, 34);
        public static readonly Rectangle AccentsPart = new(0, 114, 365, 26);
        public static readonly Rectangle UnderlinePart = new(0, 142, 232, 9);
        public static readonly Rectangle HeartPart = new(554, 42, 56, 52);
        public static readonly Rectangle PlayheadPart = new(612, 42, 23, 58);
        public static readonly Rectangle DividerPart = new(637, 42, 14, 54);

        public static readonly Point Heart = new(439, 155);
        public static readonly Rectangle HeartBox = new(455, 169, 26, 24);

        /// <summary>The life bar's picture, with 10 px of glow round its segments.</summary>
        public static readonly Point Life = new(492, 164);
        public static readonly Rectangle LifeBox = new(500, 174, 534, 14);

        public const int LifeSegments = 48;
        private const float LifePitch = 11.076f;
        private const int LifeGlow = 10;

        /// <summary>
        /// How much of the lit bar shows: whole segments, cut in the gap after the last one. A
        /// segment that has begun counts, so only no life at all shows none.
        /// </summary>
        public static int LifeLitWidth(float share)
        {
            int segments = (int)MathF.Ceiling(share * LifeSegments);
            if (segments <= 0)
                return 0;
            return segments >= LifeSegments
                ? LifeLitPart.Width
                : (int)MathF.Round(LifeGlow + segments * LifePitch - 1.5f);
        }

        public static readonly Rectangle LifeValueBox = new(1046, 168, 72, 28);

        public static readonly NeonTextSlot LifeValue = new(
            NeonFace.Tomorrow17, Color.White, new Vector2(1050f, 181.75f), MaxWidth: 52);

        /// <summary>The smaller percent sign, after a life value of this width.</summary>
        public static NeonTextSlot LifePercent(float valueWidth) => new(
            NeonFace.Tomorrow12, new Color(0x90, 0xfa, 0xff),
            new Vector2(LifeValue.Anchor.X + valueWidth + 1f, 184.25f));

        public static readonly Rectangle MeasureBox = new(1138, 166, 136, 30);
        public static readonly Rectangle NoteIcon = new(1140, 166, 30, 30);

        public static readonly NeonTextSlot MeasureNow = new(
            NeonFace.Tomorrow17, Color.White, new Vector2(1178f, 181.75f), MaxWidth: 52);

        /// <summary>"/ 163" after the current measure of this width.</summary>
        public static NeonTextSlot MeasureTotal(float nowWidth)
        {
            float left = MeasureNow.Anchor.X + nowWidth + 8f;
            return new(
                NeonFace.Caps14, new Color(0x9f, 0xac, 0xd6), new Vector2(left, 180.75f),
                MaxWidth: (int)(MeasureBox.Right - left), Spacing: -1.6f);
        }

        #endregion

        #region Waveform

        /// <summary>258 bars, the same for every song.</summary>
        public static readonly Rectangle Wave = new(114, 581, 1053, 40);

        public const int WaveBars = 258;
        public static readonly Color WaveRest = new(0x49, 0x47, 0x78);

        private static readonly (float At, Color Color)[] WavePlayed =
        {
            (0f, new Color(0x92, 0x7f, 0xff)), (0.45f, new Color(0x35, 0xb3, 0xff)),
            (0.95f, new Color(0x60, 0xfe, 0xff)), (1f, Color.White)
        };

        /// <summary>
        /// The waveform at a share of the song: one slice for each played bar, whose colours run
        /// from violet to white over the played part, and one for the rest.
        /// </summary>
        public static IReadOnlyList<(Rectangle Source, Rectangle Bounds, Color Color)> WaveSlices(float share)
        {
            int played = WavePlayedWidth(share);
            var slices = new List<(Rectangle, Rectangle, Color)>(WaveBars + 1);
            void Add(int left, int right, Color color)
            {
                if (right > left)
                {
                    slices.Add((
                        new Rectangle(WavePart.X + left, WavePart.Y, right - left, Wave.Height),
                        new Rectangle(Wave.X + left, Wave.Y, right - left, Wave.Height), color));
                }
            }

            int start = 0;
            for (int bar = 1; bar <= WaveBars && start < played; bar++)
            {
                int end = Math.Min(played, (int)MathF.Round(bar * (float)Wave.Width / WaveBars));
                Add(start, end, WaveColor(end / (float)played));
                start = end;
            }
            Add(played, Wave.Width, WaveRest);
            return slices;
        }

        /// <summary>The played part's width in pixels; the slices change only when this does.</summary>
        public static int WavePlayedWidth(float share) => (int)MathF.Round(share * Wave.Width);

        /// <summary>Where the white line at the played end goes.</summary>
        public static Rectangle Playhead(float share) => new(
            new Point(
                Wave.X + WavePlayedWidth(share) - PlayheadPart.Width / 2, Wave.Center.Y - PlayheadPart.Height / 2),
            PlayheadPart.Size);

        private static Color WaveColor(float at)
        {
            for (int i = 1; i < WavePlayed.Length; i++)
            {
                var (from, to) = (WavePlayed[i - 1], WavePlayed[i]);
                if (at <= to.At)
                    return Color.Lerp(from.Color, to.Color, (at - from.At) / (to.At - from.At));
            }
            return WavePlayed[^1].Color;
        }

        public static readonly Rectangle ElapsedBox = new(25, 590, 87, 24);
        public static readonly Rectangle TotalBox = new(1169, 590, 87, 24);

        public static readonly NeonTextSlot ElapsedTime = new(
            NeonFace.Tomorrow13, Color.White, new Vector2(68.5f, 601.75f), NeonAlign.Center, MaxWidth: 85);

        public static readonly NeonTextSlot TotalTime = ElapsedTime with
        {
            Color = new Color(0xbf, 0xcb, 0xef),
            Anchor = new Vector2(1212.5f, ElapsedTime.Anchor.Y)
        };

        #endregion

        #region Bottom row

        private static float CountCentre(int count) => 88f + 118f * count;

        /// <summary>A judgment's name above its number, in <see cref="JudgementType"/> order.</summary>
        public static Rectangle CountBox(int count) => new((int)CountCentre(count) - 58, 640, 116, 70);

        public static NeonTextSlot CountName(int count) => new(
            NeonFace.Caps13, NeonPalette.ResultJudgement((JudgementType)count), new Vector2(CountCentre(count), 659f),
            NeonAlign.Center, Spacing: 1.55f);

        public static NeonTextSlot CountNumber(int count) => new(
            NeonFace.Caps20, count == MissCount ? MissNumberColor : Color.White,
            new Vector2(CountCentre(count), 689.25f), NeonAlign.Center, MaxWidth: 112);

        // The mockup sets the misses apart.
        private const int MissCount = 4;
        private static readonly Color MissNumberColor = new(105, 252, 255);

        /// <summary>The coloured line above a count.</summary>
        public static Rectangle Accent(int count) =>
            new(new Point((int)CountCentre(count) - 36, 618), AccentSource(count).Size);

        public static Rectangle AccentSource(int count)
        {
            int width = AccentsPart.Width / 5;
            return new Rectangle(AccentsPart.X + count * width, AccentsPart.Y, width, AccentsPart.Height);
        }

        public static readonly Point Divider = new(629, 648);

        private static readonly float[] FactCentres = { 721.3f, 858.4f, 995.4f, 1121.8f };
        private const float FactValueY = 692f;

        /// <summary>Max combo, FAST and SLOW, achievement rate and skill: icon above value.</summary>
        public static Rectangle FactBox(int fact) => new((int)FactCentres[fact] - 60, 640, 120, 70);

        public static Rectangle FactIcon(int fact) =>
            new((int)MathF.Round(FactCentres[fact] - 16f), 644, 32, 32);

        public static NeonTextSlot FactValue(int fact) => new(
            NeonFace.Caps15, Color.White, new Vector2(FactCentres[fact], FactValueY), NeonAlign.Center, MaxWidth: 116);

        private const float FastSlowGap = 5f;

        /// <summary>
        /// FAST, the slash and SLOW with their slots, centred as one group; all three shrink
        /// together when the box cannot hold them.
        /// </summary>
        public static IReadOnlyList<(NeonLabel? Label, NeonTextSlot Slot)> FastSlow(
            NeonFontSet fonts, string fast, string slow)
        {
            var slot = FactValue(1) with { Align = NeonAlign.Left, MaxWidth = 0 };
            var parts = new (string Text, NeonTextSlot Slot)[]
            {
                (fast, slot with { Color = new Color(0x7f, 0xea, 0xff) }),
                ("/", slot),
                (slow, slot with { Color = new Color(0xff, 0x93, 0xcb) })
            };
            float texts = parts.Sum(part => part.Slot.Fit(fonts, part.Text)?.Width() ?? 0f);
            float room = FactValue(1).MaxWidth - 2f * FastSlowGap;
            float scale = texts > room ? room / texts : 1f;
            float left = FactCentres[1] - (texts * scale + 2f * FastSlowGap) / 2f;
            return parts.Select(part =>
            {
                var placed = part.Slot with { Anchor = new Vector2(left, FactValueY), Scale = scale };
                var label = placed.Fit(fonts, part.Text);
                left += (label?.Width() ?? 0f) + FastSlowGap;
                return (label, placed);
            }).ToArray();
        }

        #endregion
    }
}
