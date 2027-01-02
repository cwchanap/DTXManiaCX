using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Game.Lib.UI.Layout
{
    internal readonly record struct NeonRow(int SongIndex, Rectangle Bounds, float Alpha, bool Selected);

    /// <summary>Where the parts of a row go. Only the selected row draws an artist.</summary>
    internal readonly record struct NeonRowParts(
        Rectangle Jacket,
        Vector2 TitleLeft,
        float TitleMaxWidth,
        Vector2 ArtistLeft,
        Rectangle Bookmark,
        Vector2 LevelRight,
        Vector2 TierTagRight);

    /// <summary>
    /// The parts of a Latest songs row (DTXCX-85). The second line is <c>date · artist</c>;
    /// the check or cloud sits before the level, with its caption below it when captions show.
    /// </summary>
    internal readonly record struct NeonLatestRowParts(
        Rectangle Jacket,
        Vector2 TitleLeft,
        float TitleMaxWidth,
        Vector2 SecondLineLeft,
        float SecondLineMaxWidth,
        Rectangle Bookmark,
        Rectangle StateIcon,
        Vector2 StateLabelCenter);

    /// <summary>
    /// The parts of a built folder's row. The level's whole part and decimals are centred
    /// together on <paramref name="LevelCenter"/>, in the row's picture.
    /// </summary>
    internal readonly record struct NeonFolderRowParts(
        Rectangle Icon,
        Vector2 TitleLeft,
        Vector2 CountRight,
        Vector2 CountCaptionRight,
        Vector2 LevelCenter,
        float DecimalsY,
        Vector2 LevelCaptionCenter);

    /// <summary>The level's whole part and decimals are centred together on <paramref name="LevelCenter"/>.</summary>
    internal readonly record struct NeonCardText(
        Vector2 NameCenter, float NameMaxWidth, Vector2 LevelCenter, float DecimalsY, Vector2 RateCenter);

    internal readonly record struct NeonGraphBar(int Lane, Rectangle Bounds, Color Color);

    internal enum NeonTargetKind { Tab, DrumHints, KeyboardHints, Search, Confirm, Help }

    internal readonly record struct NeonClickTarget(
        NeonTargetKind Kind, Rectangle Bounds, SongSelectionTab Tab = default);

    /// <summary>A keyboard footer hint. The icon shows without captions, the caption with them.</summary>
    internal readonly record struct NeonKeyHint(
        string Key, Rectangle Keycap, NeonIcon Icon, Rectangle IconBounds, string Caption, Vector2 CaptionLeft);

    /// <summary>A drum guide legend row. Without an icon it draws a chevron.</summary>
    internal readonly record struct NeonGuideRow(
        int Lane, string Name, bool Twice, string Action, NeonIcon? Icon, bool ChevronUp = false);

    /// <summary>
    /// The CX Neon song select layout (HPA-1107), measured from the mockup at 1280x720.
    /// A Vector2 named ...Left, ...Center or ...Right is where that side of a text goes;
    /// its Y is the vertical centre of the capitals or digits, so faces with other line
    /// boxes still line up.
    /// </summary>
    internal static class SongSelectionNeonLayout
    {
        /// <summary>Neon only when the skin's theme asks for it by name.</summary>
        internal static bool UsesNeonLayout(ISkinTheme theme) =>
            string.Equals(theme.GetString("SongSelect.Layout", "classic"), "neon",
                StringComparison.OrdinalIgnoreCase);

        /// <summary>Where a CSS skewX(-degrees) about the line at centreY moves a point's x.</summary>
        private static float Slanted(float x, float y, float centreY, float degrees) =>
            x + (centreY - y) * MathF.Tan(MathHelper.ToRadians(degrees));

        /// <summary>The click targets on screen. An open overlay takes every click, so it leaves none.</summary>
        public static IReadOnlyList<NeonClickTarget> ClickTargets(
            IReadOnlyList<SongSelectionTab> tabs,
            bool keyboardHints, bool captions, bool allSongs, bool overlayOpen,
            bool hasAuthorKey = true, bool hasDeleteKey = true)
        {
            ArgumentNullException.ThrowIfNull(tabs);
            var targets = new List<NeonClickTarget>();
            if (!Header.ControlsShown(overlayOpen))
                return targets;

            for (int index = 0; index < tabs.Count; index++)
                targets.Add(new(NeonTargetKind.Tab, Tabs.Slot(index, tabs.Count), tabs[index]));
            targets.Add(new(NeonTargetKind.DrumHints, Header.DrumHints));
            targets.Add(new(NeonTargetKind.KeyboardHints, Header.KeyboardHints));
            if (allSongs)
                targets.Add(new(NeonTargetKind.Search, ListHeader.SearchIcon));
            targets.Add(new(NeonTargetKind.Confirm, ConfirmBounds(keyboardHints)));
            targets.Add(new(NeonTargetKind.Help,
                Help.Ring(keyboardHints, captions, allSongs, hasAuthorKey, hasDeleteKey)));
            return targets;
        }

        public static NeonClickTarget? HitTest(
            IReadOnlyList<SongSelectionTab> tabs,
            Point point, bool keyboardHints, bool captions, bool allSongs, bool overlayOpen,
            bool hasAuthorKey = true, bool hasDeleteKey = true)
        {
            foreach (var target in ClickTargets(tabs, keyboardHints, captions, allSongs, overlayOpen, hasAuthorKey, hasDeleteKey))
            {
                if (target.Bounds.Contains(point))
                    return target;
            }
            return null;
        }

        /// <summary>
        /// The confirm button: the SELECT plate of the key footer, or the right end of the
        /// pads' strike panel. DTXCX-86 changes what stands on the plate.
        /// </summary>
        public static Rectangle ConfirmBounds(bool keyboardHints) => keyboardHints
            ? KeyFooter.ConfirmBounds
            : PadFooter.ConfirmBounds;

        /// <summary>How much a confirm plate that does nothing is dimmed.</summary>
        public const float ConfirmDim = 0.42f;

        public static class Header
        {
            /// <summary>An open overlay takes the tabs and the hint switch from sight and from clicks.</summary>
            public static bool ControlsShown(bool overlayOpen) => !overlayOpen;

            public static readonly Point SwitchArtPosition = new(524, 11);
            public static readonly Rectangle DrumHints = new(534, 21, 56, 32);
            public static readonly Rectangle KeyboardHints = new(593, 21, 56, 32);

            /// <summary>The drum icon on the switch; the art already has the keyboard glyph.</summary>
            public static readonly Rectangle DrumPicture = new(546, 21, 31, 31);
        }

        public static class Tabs
        {
            /// <summary>
            /// The tabs in slot order from the left, each with its icon, its caption and its
            /// heading over the list (All Songs has its filter there instead). A later tab is
            /// one more entry.
            /// </summary>
            public static readonly IReadOnlyList<(SongSelectionTab Tab, NeonIcon Icon, string Caption, string Heading)>
                Cells = new[]
                {
                    (SongSelectionTab.AllSongs, NeonIcon.AllSongs, "ALL", ""),
                    (SongSelectionTab.RecentPlays, NeonIcon.Recent, "RECENT", "RECENTLY PLAYED"),
                    (SongSelectionTab.Bookmarks, NeonIcon.Bookmarks, "BOOKMARKS", "SAVED SONGS"),
                    (SongSelectionTab.ByLevel, NeonIcon.Difficulty, "LEVEL", "BY LEVEL"),
                    (SongSelectionTab.ByArtist, NeonIcon.ByArtist, "ARTIST", "BY ARTIST"),
                    (SongSelectionTab.ByAuthor, NeonIcon.ByAuthor, "AUTHOR", "BY AUTHOR"),
                    (SongSelectionTab.LatestSongs, NeonIcon.Cloud, "LATEST", "LATEST SONGS")
                };

            /// <summary>The fixed ends of the slot art; the part between them is stretched.</summary>
            public const int ArtEnd = 44;

            private const int Width = 79;
            private const int Pitch = Width + 4;
            private const int Right = 1244;
            private const float CenterY = 37f;
            private const float SlantDegrees = 14f;

            public static (SongSelectionTab Tab, NeonIcon Icon, string Caption, string Heading) For(
                SongSelectionTab tab) => Cells.Single(cell => cell.Tab == tab);

            /// <summary>The slots end at the right edge. Seven of them fit beside the hint switch.</summary>
            internal static Rectangle Slot(int index, int count) =>
                new(Right - Width - (count - 1 - index) * Pitch, 0, Width, 74);

            /// <summary>The active tab's highlight on its way between slots. The position is in slots.</summary>
            public static Rectangle Highlight(float position, int count)
            {
                var slot = Slot(0, count);
                slot.X = (int)MathF.Round(slot.X + position * Pitch);
                return slot;
            }

            /// <summary>Where the slot art goes: 16 px of slant and glow beyond each side.</summary>
            public static Rectangle ArtBounds(Rectangle slot, bool active) =>
                new(slot.X - 16, 0, slot.Width + 32, active ? 100 : 74);

            public static int IconSize(bool captions, bool active) =>
                captions ? (active ? 37 : 34) : (active ? 53 : 45);

            public static Vector2 IconCenter(Rectangle slot, bool captions) =>
                OnSlant(slot, captions ? 32f : CenterY);

            /// <summary>The caption stands under the icon.</summary>
            public static Vector2 CaptionCenter(Rectangle slot, bool active) =>
                OnSlant(slot, active ? 56f : 54.5f);

            /// <summary>The middle of a slot at a height: the slots lean to the right.</summary>
            private static Vector2 OnSlant(Rectangle slot, float y) =>
                new(Slanted(slot.Center.X, y, CenterY, SlantDegrees), y);
        }

        public static class ListHeader
        {
            /// <summary>Drawn and clickable on All Songs only.</summary>
            public static readonly Rectangle SearchIcon = new(743, 87, 31, 31);
            public static readonly Vector2 TabNameLeft = new(743, 102);
            public const int TabNameMaxWidth = 380;
            public static readonly Vector2 FilterSummaryLeft = new(783, 103);
            public static readonly Vector2 PositionRight = new(1247, 102);

            /// <summary>Empty and error messages, in the list area.</summary>
            public static readonly Vector2 MessageCenter = new(992, 226);

            /// <summary>The line between what stands on the left and the position.</summary>
            public static Rectangle Rule(float leftContentRight, float positionWidth)
            {
                int left = (int)MathF.Round(leftContentRight) + 15;
                int right = (int)MathF.Round(PositionRight.X - positionWidth) - 15;
                return new Rectangle(left, 102, Math.Max(0, right - left), 1);
            }
        }

        public static class Rows
        {
            public const int Count = 7;
            public const int CenterRow = 3;
            public const float SelectedTitleRotationDegrees = -2f;

            private const int PlainHeight = 65;
            private const int Right = 1242;
            private const int NarrowestRestingWidth = 495;

            /// <summary>The selected row at rest.</summary>
            public static readonly Rectangle SelectedBounds = new(705, 338, 537, 86);

            /// <summary>Where the selected row's art goes, with its cursor and glow.</summary>
            public static readonly Point SelectedArtPosition = new(659, 311);

            // Left and top of the plain rows, from one above the list to one below it.
            private static readonly Point[] Resting =
            {
                new(749, 54), new(747, 125), new(736, 196), new(729, 267), new(727, 349),
                new(729, 430), new(736, 501), new(747, 572), new(749, 643)
            };

            /// <summary>
            /// The rows to draw, top to bottom, for the list's scroll position. A row fades
            /// as it leaves the list area; the selected plate is for the resting list only.
            /// </summary>
            public static IReadOnlyList<NeonRow> Resolve(int scrollCounter, int songCount, bool atRest)
            {
                var rows = new List<NeonRow>(Count + 1);
                for (int slot = -CenterRow; slot <= Count - CenterRow; slot++)
                {
                    if (!SongListDisplay.TryResolveSlidingBar(scrollCounter, slot, songCount,
                            out int songIndex, out float row, out float alpha, Count, CenterRow))
                        continue;

                    bool selected = atRest && slot == 0;
                    float inside = Math.Clamp(Math.Min(row + 1f, Count - row), 0f, 1f);
                    // A short list's own fade covers the same edge: take the stronger, not both.
                    rows.Add(new NeonRow(
                        songIndex, selected ? SelectedBounds : Plain(row), Math.Min(alpha, inside), selected));
                }
                return rows;
            }

            public static NeonRowParts Parts(NeonRow row, bool captions, bool bookmarked)
            {
                var bounds = row.Bounds;
                var bookmark = row.Selected
                    ? new Rectangle(bounds.Right - 151, bounds.Y + 32, 19, 23)
                    : new Rectangle(bounds.Right - 129, bounds.Y + 21, 19, 23);
                var titleLeft = new Vector2(bounds.X + (row.Selected ? 98 : 77), bounds.Y + 32.5f);
                // The title stops before the bookmark, or before the level column without one.
                float titleRight = (bookmarked ? bookmark.X : bounds.Right - 94) - 16;
                float levelY = row.Selected ? (captions ? 51f : 46.8f) : (captions ? 40f : 36.5f);

                return new NeonRowParts(
                    row.Selected
                        ? new Rectangle(bounds.X + 11, bounds.Y + 9, 68, 68)
                        : new Rectangle(bounds.X + 7, bounds.Y + 6, 53, 53),
                    titleLeft,
                    titleRight - titleLeft.X,
                    new Vector2(bounds.X + 96, bounds.Y + 62.5f),
                    bookmark,
                    new Vector2(bounds.Right - 20, bounds.Y + levelY),
                    new Vector2(bounds.Right - 21, bounds.Y + (row.Selected ? 26.3f : 17.6f)));
            }

            /// <summary>
            /// The room for a row's title and artist. Plain rows fit the narrowest resting one,
            /// so a row keeps its text while it moves; the selected plate never moves.
            /// </summary>
            public static int TitleMaxWidth(bool selected, bool bookmarked)
            {
                var bounds = selected ? SelectedBounds : new Rectangle(0, 0, NarrowestRestingWidth, PlainHeight);
                return (int)Parts(new NeonRow(0, bounds, 1f, selected), captions: false, bookmarked).TitleMaxWidth;
            }

            /// <summary>The state icon column's width: wider with its caption.</summary>
            public const int LatestColumnWidth = 34;
            public const int LatestColumnWidthCaptions = 46;

            /// <summary>Centre of the state column, measured from the row's right edge.</summary>
            public static float LatestColumnFromRight(bool selected, bool captions) =>
                (selected ? 153f : 127f) + (captions ? 6f : 0f);

            /// <summary>The state icon is larger on the selected plate, smaller with captions.</summary>
            public static int LatestStateIconSize(bool selected, bool captions) =>
                selected ? (captions ? 26 : 32) : (captions ? 24 : 27);

            /// <summary>Right edge of a Latest row's text, before the state column and its gap.</summary>
            public static float LatestTextRight(Rectangle bounds, bool selected, bool captions) =>
                bounds.Right - LatestColumnFromRight(selected, captions)
                - (captions ? LatestColumnWidthCaptions : LatestColumnWidth) / 2f - 16f;

            private const int LatestBookmarkWidth = 19;
            private const int LatestBookmarkHeight = 23;
            private const int LatestBookmarkGap = 8;

            public static NeonLatestRowParts LatestParts(NeonRow row, bool captions, bool bookmarked = false)
            {
                var bounds = row.Bounds;
                bool selected = row.Selected;
                var jacket = selected
                    ? new Rectangle(bounds.X + 11, bounds.Y + 9, 68, 68)
                    : new Rectangle(bounds.X + 7, bounds.Y + 6, 53, 53);
                var titleLeft = new Vector2(
                    bounds.X + (selected ? 98 : 77), bounds.Y + (selected ? 32.5f : 22.5f));
                var secondLineLeft = new Vector2(
                    bounds.X + (selected ? 96 : 77), bounds.Y + (selected ? 62.5f : 46.5f));
                float textRight = LatestTextRight(bounds, selected, captions);
                var bookmark = new Rectangle(
                    (int)MathF.Round(textRight - LatestBookmarkWidth),
                    bounds.Y + (selected ? 32 : 21),
                    LatestBookmarkWidth, LatestBookmarkHeight);
                if (bookmarked)
                    textRight = bookmark.X - LatestBookmarkGap;
                float columnCenter = bounds.Right - LatestColumnFromRight(selected, captions);
                int iconSize = LatestStateIconSize(selected, captions);
                float iconCenterY = bounds.Y + (selected ? (captions ? 36f : 44f) : (captions ? 26f : 33f));
                var icon = new Rectangle(
                    (int)MathF.Round(columnCenter - iconSize / 2f),
                    (int)MathF.Round(iconCenterY - iconSize / 2f),
                    iconSize, iconSize);
                var labelCenter = new Vector2(columnCenter, bounds.Y + (selected ? 59f : 46f));
                return new NeonLatestRowParts(
                    jacket, titleLeft, Math.Max(0f, textRight - titleLeft.X),
                    secondLineLeft, Math.Max(0f, textRight - secondLineLeft.X),
                    bookmark, icon, labelCenter);
            }

            /// <summary>Like <see cref="TitleMaxWidth"/>, for a Latest row's title.</summary>
            public static int LatestTitleMaxWidth(bool selected, bool captions, bool bookmarked = false) =>
                (int)MathF.Floor(LatestParts(LatestNarrowest(selected), captions, bookmarked).TitleMaxWidth);

            /// <summary>Like <see cref="TitleMaxWidth"/>, for a Latest row's date and artist line.</summary>
            public static int LatestSecondLineMaxWidth(bool selected, bool captions, bool bookmarked = false) =>
                (int)MathF.Floor(LatestParts(LatestNarrowest(selected), captions, bookmarked).SecondLineMaxWidth);

            private static NeonRow LatestNarrowest(bool selected) => new(
                0, selected ? SelectedBounds : new Rectangle(0, 0, NarrowestRestingWidth, PlainHeight),
                1f, selected);

            public static NeonFolderRowParts FolderParts(NeonRow row)
            {
                var bounds = row.Bounds;
                var jacket = Parts(row, captions: false, bookmarked: false).Jacket;
                var center = new Vector2(jacket.X + jacket.Width / 2f, jacket.Y + jacket.Height / 2f);
                return row.Selected
                    ? new NeonFolderRowParts(
                        new Rectangle(bounds.X + 96, bounds.Y + 18, 28, 28),
                        new Vector2(bounds.X + 130, bounds.Y + 32.5f),
                        new Vector2(bounds.Right - 21, bounds.Y + 37f),
                        new Vector2(bounds.Right - 23, bounds.Y + 59.5f),
                        center - new Vector2(0f, 1.7f),
                        center.Y + 1.3f,
                        center + new Vector2(0f, 23.3f))
                    : new NeonFolderRowParts(
                        new Rectangle(bounds.X + 77, bounds.Y + 20, 24, 24),
                        new Vector2(bounds.X + 107, bounds.Y + 32.5f),
                        new Vector2(bounds.Right - 20, bounds.Y + 26f),
                        new Vector2(bounds.Right - 23, bounds.Y + 45.5f),
                        center - new Vector2(0f, 2f),
                        center.Y + 0.5f,
                        center + new Vector2(0f, 18.2f));
            }

            /// <summary>As <see cref="TitleMaxWidth"/>, for a built folder's name.</summary>
            public static int FolderTitleMaxWidth(bool selected)
            {
                var bounds = selected ? SelectedBounds : new Rectangle(0, 0, NarrowestRestingWidth, PlainHeight);
                var parts = FolderParts(new NeonRow(0, bounds, 1f, selected));
                return (int)(bounds.Right - (selected ? 128 : 94) - parts.TitleLeft.X);
            }

            /// <summary>Four pictures in the place of one, with a line between them.</summary>
            public static IReadOnlyList<Rectangle> Mosaic(Rectangle place)
            {
                int size = (place.Width - 1) / 2;
                int second = place.Width - size;
                return new Rectangle[]
                {
                    new(place.X, place.Y, size, size), new(place.X + second, place.Y, size, size),
                    new(place.X, place.Y + second, size, size), new(place.X + second, place.Y + second, size, size)
                };
            }

            /// <summary>tier + 1 marks, left to right. With captions a tier tag takes their place.</summary>
            public static IReadOnlyList<Rectangle> TierMarks(NeonRow row, int tier)
            {
                var size = row.Selected ? new Point(10, 8) : new Point(8, 7);
                int y = row.Bounds.Y + (row.Selected ? 22 : 15);
                int end = row.Bounds.Right - 16;
                var marks = new Rectangle[tier + 1];
                for (int i = 0; i < marks.Length; i++)
                    marks[i] = new Rectangle(end - (marks.Length - i) * (size.X + 3), y, size.X, size.Y);
                return marks;
            }

            private static Rectangle Plain(float row)
            {
                int above = (int)MathF.Floor(row);
                var from = Resting[above + 1];
                var to = Resting[above + 2];
                int left = (int)MathF.Round(MathHelper.Lerp(from.X, to.X, row - above));
                int top = (int)MathF.Round(MathHelper.Lerp(from.Y, to.Y, row - above));
                return new Rectangle(left, top, Right - left, PlainHeight);
            }
        }

        public static class Scrollbar
        {
            public static readonly Rectangle Track = new(1253, 125, 3, 512);
            private const int MinThumbHeight = 12;

            /// <summary>The thumb for the selected song, or null while the whole list is on screen.</summary>
            public static Rectangle? Thumb(int selectedIndex, int songCount)
            {
                if (songCount <= Rows.Count)
                    return null;

                // The list wraps, so its selected index runs past both ends.
                int index = ((selectedIndex % songCount) + songCount) % songCount;
                int height = Math.Max(MinThumbHeight,
                    (int)Math.Round(Track.Height * Rows.Count / (double)songCount));
                int top = Track.Y + (int)Math.Round((Track.Height - height) * index / (double)(songCount - 1));
                return new Rectangle(Track.X, top, Track.Width, height);
            }
        }

        public static class Jacket
        {
            public static readonly Point RingPosition = new(1, 46);
            public static readonly Point FramePosition = new(-18, 35);
            public static readonly Vector2 Center = new(176.5f, 229.5f);
            public const int Size = 253;
            public const float RotationDegrees = -5f;
        }

        /// <summary>The selected song's title, artist and bookmark beside the jacket.</summary>
        public static class Featured
        {
            /// <summary>The dark plate behind the title, facts and graph.</summary>
            public static readonly Point PlatePosition = new(332, 87);

            public static readonly Vector2 TitleLeft = new(348, 120);
            public const int TitleMaxWidth = 269;

            /// <summary>Rows that cannot be bookmarked have the bookmark's place too.</summary>
            public const int PlainTitleMaxWidth = 333;

            public const float TitleRotationDegrees = -3f;

            /// <summary>The title turns about a point this far along its width.</summary>
            public const float TitlePivot = 0.4f;

            public static readonly Rectangle Bookmark = new(642, 114, 27, 27);
            public static readonly Vector2 ArtistLeft = new(380, 168);
            public const int ArtistMaxWidth = 301;

            /// <summary>The chart author with its pencil gets at most about half of the artist line.</summary>
            public const int AuthorMaxWidth = 130;

            private const int LineRight = 681;
            private const int AuthorIconSize = 23;
            private const int AuthorIconGap = 6;
            private const int AuthorGap = 14;

            /// <summary>A folder's counts stand where a song's artist does, without the bars.</summary>
            public static readonly Vector2 FolderSummaryLeft = new(348, 168);

            public static readonly IReadOnlyList<Rectangle> EqualizerBars = new Rectangle[]
            {
                new(347, 163, 3, 9), new(352, 159, 3, 16), new(357, 161, 3, 12),
                new(362, 159, 3, 16), new(367, 163, 3, 7)
            };

            /// <summary>What the chart author leaves of the artist line, or of the line of a folder's counts.</summary>
            public static int LineMaxWidth(bool isFolder, float authorWidth)
            {
                int whole = isFolder ? LineRight - (int)FolderSummaryLeft.X : ArtistMaxWidth;
                return authorWidth <= 0f
                    ? Math.Min(whole, ArtistMaxWidth)
                    : whole - AuthorGap - AuthorIconSize - AuthorIconGap - (int)MathF.Ceiling(authorWidth);
            }

            /// <summary>At the right end of a song's artist line, or right after a folder's counts.</summary>
            public static (Rectangle Icon, Vector2 TextLeft) Author(bool isFolder, float lineWidth, float authorWidth)
            {
                int left = isFolder
                    ? (int)MathF.Round(FolderSummaryLeft.X + lineWidth) + AuthorGap
                    : LineRight - (int)MathF.Ceiling(authorWidth) - AuthorIconGap - AuthorIconSize;
                var icon = new Rectangle(left, 156, AuthorIconSize, AuthorIconSize);
                return (icon, new Vector2(icon.Right + AuthorIconGap, ArtistLeft.Y));
            }

            public static Rectangle Swoosh(float titleWidth) =>
                new(343, 135, (int)MathF.Round(titleWidth) + 13, 24);
        }

        public static class Facts
        {
            public static readonly Point ArtPosition = new(342, 188);
            public static readonly IReadOnlyList<(NeonIcon Icon, string Caption, int CenterX)> Cells = new[]
            {
                (NeonIcon.Tempo, "TEMPO (BPM)", 401),
                (NeonIcon.Duration, "DURATION", 505),
                (NeonIcon.Notes, "TOTAL NOTES", 619)
            };

            public static int IconSize(bool captions) => captions ? 24 : 30;

            /// <summary>Centre of the icon and value group.</summary>
            public static Vector2 ValueCenter(int cell, bool captions) =>
                new(Cells[cell].CenterX, captions ? 210f : 216.5f);

            /// <summary>The band leans 9 degrees about y 217, and its captions with it.</summary>
            public static Vector2 CaptionCenter(int cell) =>
                new(Slanted(Cells[cell].CenterX, 233f, 217f, 9f), 233f);
        }

        /// <summary>The notes-by-lane graph.</summary>
        public static class Graph
        {
            /// <summary>Height of a bar's lighter top, and of the shortest bar.</summary>
            public const int CapHeight = 2;

            /// <summary>The heading and its rule show with captions.</summary>
            public static readonly Vector2 TitleLeft = new(347, 262);

            private const int BarWidth = 18;
            private static readonly int[] PadSizes = { 36, 36, 30, 33, 33, 30, 33, 30, 36, 34 };

            public static Rectangle Area(bool captions) =>
                captions ? new Rectangle(347, 273, 334, 59) : new Rectangle(347, 260, 334, 69);

            public static Rectangle TitleRule(float titleWidth)
            {
                int left = (int)MathF.Round(TitleLeft.X + titleWidth) + 10;
                return new Rectangle(left, (int)TitleLeft.Y, Area(true).Right - left, 1);
            }

            /// <summary>One bar per lane; NX's full-scale count fills the graph.</summary>
            public static IReadOnlyList<NeonGraphBar> Bars(IReadOnlyList<int> laneCounts, bool captions)
            {
                var area = Area(captions);
                var bars = new List<NeonGraphBar>();
                for (int lane = 0; lane < Math.Min(laneCounts.Count, PerformanceUILayout.LaneCount); lane++)
                {
                    int count = Math.Min(laneCounts[lane], SongStatusPanel.NxGraphFullScaleNotes);
                    int height = count <= 0
                        ? 0
                        : Math.Max(CapHeight, count * area.Height / SongStatusPanel.NxGraphFullScaleNotes);
                    bars.Add(new NeonGraphBar(
                        lane,
                        new Rectangle(BarX(lane), area.Bottom - height, BarWidth, height),
                        PerformanceUILayout.GetLaneColor(lane, arcade: true)));
                }
                return bars;
            }

            /// <summary>1 px lines every 16 px up from the bottom.</summary>
            public static IReadOnlyList<Rectangle> GridLines(bool captions)
            {
                var area = Area(captions);
                var lines = new List<Rectangle>();
                for (int y = area.Bottom - 1; y >= area.Top; y -= 16)
                    lines.Add(new Rectangle(area.X, y, area.Width, 1));
                return lines;
            }

            /// <summary>The pad picture under a lane's bar.</summary>
            public static Rectangle PadPicture(int lane, bool captions)
            {
                int size = PadSizes[lane];
                return new Rectangle(
                    BarX(lane) + BarWidth / 2 - size / 2,
                    (int)MathF.Round(Area(captions).Bottom + 17.5f - size / 2f),
                    size, size);
            }

            // Ten bars spread over the graph, with half a gap at each end.
            private static int BarX(int lane) => (int)MathF.Round(354.7f + lane * 33.4f);
        }

        /// <summary>The line above the cards: drum icon, captions and divider.</summary>
        public static class DifficultyHeading
        {
            public static readonly Rectangle Icon = new(31, 376, 40, 40);

            /// <summary>"DRUM DIFFICULTY", with captions.</summary>
            public static readonly Vector2 CaptionLeft = new(78, 396);

            /// <summary>The play speed caption follows the heading caption when that shows.</summary>
            public static Vector2 PlaySpeedLeft(bool captions, float captionWidth) =>
                new(captions ? CaptionLeft.X + captionWidth + 7 : CaptionLeft.X, CaptionLeft.Y);

            /// <summary>The box of a level folder's note, after what stands on the line.</summary>
            public static Rectangle RangeNote(float contentRight, float textWidth) =>
                new((int)MathF.Round(contentRight) + 5, 383, (int)MathF.Round(textWidth) + 21, 26);

            /// <summary>The divider art, starting where the icon or the last text ends.</summary>
            public static Rectangle Divider(float contentRight)
            {
                int left = (int)MathF.Round(contentRight) - 1;
                return new Rectangle(left, 382, 689 - left, 27);
            }
        }

        /// <summary>The left side for a selected folder of the By level, By artist and By author tabs.</summary>
        public static class Folder
        {
            /// <summary>In the places of <see cref="Facts.Cells"/>.</summary>
            public static readonly IReadOnlyList<(NeonIcon Icon, string Caption)> Facts = new[]
            {
                (NeonIcon.AllSongs, "SONGS"), (NeonIcon.Drums, "CHARTS"), (NeonIcon.Clear, "CLEARED")
            };

            /// <summary>Each of the four pictures. Together they fill the frame; the seams cover where they meet.</summary>
            public const int PictureSize = (Jacket.Size + 1) / 2;
            public const int SeamWidth = 2;

            /// <summary>The lines between the pictures, across and then down.</summary>
            public static readonly IReadOnlyList<(Vector2 From, Vector2 To)> Seams = new[]
            {
                (InFrame(new(-Jacket.Size / 2f, 0f)), InFrame(new(Jacket.Size / 2f, 0f))),
                (InFrame(new(0f, -Jacket.Size / 2f)), InFrame(new(0f, Jacket.Size / 2f)))
            };

            public static readonly Vector2 BadgeCenter = new(294f, 328f);
            public const float BadgeRadius = 40f;
            public const float BadgeRing = 3f;
            public static readonly Rectangle BadgeIcon = new(268, 302, 52, 52);

            public static readonly Rectangle Keycap = new(346, 268, 80, 28);
            public static readonly Vector2 HintLeft = new(437, 282);

            /// <summary>"+ 2 more songs"</summary>
            public static readonly Vector2 MoreLeft = new(45, 636);

            private const int ChipPadding = 16;
            private const int ChipGap = 6;
            private const int ChipsRight = 665;
            private const int TextGap = 12;

            /// <summary>The middle of a picture, 0 to 3 in reading order, turned with the frame.</summary>
            public static Vector2 PictureCenter(int index)
            {
                const float offset = (Jacket.Size - PictureSize) / 2f;
                return InFrame(new Vector2(index % 2 == 0 ? -offset : offset, index < 2 ? -offset : offset));
            }

            private static Vector2 InFrame(Vector2 fromMiddle) => Jacket.Center + Vector2.Transform(
                fromMiddle, Matrix.CreateRotationZ(MathHelper.ToRadians(Jacket.RotationDegrees)));

            /// <summary>The row of one of the first songs. It leans like the slanted text.</summary>
            public static Rectangle SongRow(int index) => new(31, 423 + index * 51, 650, 44);

            public static Rectangle SongJacket(int index) => new(38, SongRow(index).Y + 4, 36, 36);

            public static Vector2 SongTitleLeft(int index) => new(87, SongRow(index).Y + 22.5f);

            /// <summary>The levels of a song's charts, ending together at the right.</summary>
            public static IReadOnlyList<Rectangle> Chips(int index, IReadOnlyList<float> textWidths)
            {
                var chips = new Rectangle[textWidths.Count];
                int right = ChipsRight;
                for (int i = chips.Length - 1; i >= 0; i--)
                {
                    int width = (int)MathF.Round(textWidths[i]) + ChipPadding;
                    chips[i] = new Rectangle(right - width, SongRow(index).Y + 9, width, 27);
                    right -= width + ChipGap;
                }
                return chips;
            }

            /// <summary>The room for a song's title and artist, left of its chips.</summary>
            public static int SongTextMaxWidth(IReadOnlyList<Rectangle> chips) =>
                (chips.Count > 0 ? chips[0].X : ChipsRight) - TextGap - (int)SongTitleLeft(0).X;

            public static Vector2 SongArtistLeft(int index, float titleWidth) =>
                SongTitleLeft(index) + new Vector2(titleWidth + TextGap, 1f);
        }

        public static class Cards
        {
            /// <summary>The lone wide card fits its name to this before <see cref="SingleText"/>.</summary>
            public const int SingleNameMaxWidth = 220;

            private const int Left = 31;
            private const int Width = 650;
            private const int Gap = 9;
            private const float SelectedGrow = 1.16f;

            /// <summary>
            /// The cards left to right, filling the strip as the mockup does. The selected one
            /// is wider and taller, so a card on its own is the whole strip. With none selected
            /// they are all equal.
            /// </summary>
            public static IReadOnlyList<Rectangle> Resolve(int count, int selected)
            {
                if (count <= 0)
                    return Array.Empty<Rectangle>();

                float units = selected >= 0 && selected < count ? count - 1 + SelectedGrow : count;
                float unit = (Width - Gap * (count - 1)) / units;
                var cards = new Rectangle[count];
                float x = Left;
                for (int i = 0; i < count; i++)
                {
                    bool raised = i == selected;
                    float width = raised ? unit * SelectedGrow : unit;
                    cards[i] = new Rectangle(
                        (int)MathF.Round(x), raised ? 421 : 432, (int)MathF.Round(width), raised ? 135 : 114);
                    x += width + Gap;
                }
                return cards;
            }

            /// <summary>Where the card art goes, with its glow and shadow around the card.</summary>
            public static Rectangle ArtBounds(Rectangle card, bool selected) => selected
                ? new Rectangle(card.X - 24, card.Y - 20, card.Width + 48, 175)
                : new Rectangle(card.X - 10, card.Y - 4, card.Width + 20, 124);

            public static Rectangle PointerBounds(Rectangle selectedCard) =>
                new(selectedCard.Center.X - 18, selectedCard.Y - 27, 52, 37);

            public static NeonCardText Text(Rectangle card, bool selected)
            {
                // The card leans 6 degrees about its centre, and each line of text with it.
                Vector2 On(float y) => new(Slanted(card.Center.X, y, card.Center.Y, 6f), y);

                return new NeonCardText(
                    On(card.Y + (selected ? 19f : 15f)),
                    card.Width * 0.94f,
                    On(card.Y + (selected ? 65f : 54f)),
                    card.Y + (selected ? 69.5f : 57f),
                    On(card.Y + (selected ? 116f : 98.5f)));
            }

            /// <summary>The lone wide card puts name, level and rate side by side, evenly spaced.</summary>
            public static NeonCardText SingleText(Rectangle card, float nameWidth, float levelWidth, float rateWidth)
            {
                float gap = (card.Width - nameWidth - levelWidth - rateWidth) / 4f;
                float nameX = card.X + gap + nameWidth / 2f;
                float levelX = nameX + nameWidth / 2f + gap + levelWidth / 2f;
                float rateX = levelX + levelWidth / 2f + gap + rateWidth / 2f;
                return new NeonCardText(
                    new Vector2(nameX, card.Y + 67.5f),
                    SingleNameMaxWidth,
                    new Vector2(levelX, card.Y + 65f),
                    card.Y + 69.5f,
                    new Vector2(rateX, card.Y + 67.5f));
            }
        }

        public static class Record
        {
            public static readonly Point ArtPosition = new(31, 567);
            public static readonly Rectangle Badge = new(27, 559, 96, 96);
            public const int IconSize = 39;
            public static readonly IReadOnlyList<(NeonIcon Icon, string Caption, int CenterX)> Cells = new[]
            {
                (NeonIcon.Trophy, "BEST SCORE", 210),
                (NeonIcon.Skill, "SKILL", 368),
                (NeonIcon.Combo, "MAX COMBO", 502),
                (NeonIcon.Clear, "CLEARS", 617)
            };

            /// <summary>Centre of the icon and value group.</summary>
            public static Vector2 ValueCenter(int cell, bool captions) =>
                new(Cells[cell].CenterX, captions ? 597.5f : 606.5f);

            public static Vector2 CaptionCenter(int cell) => new(Cells[cell].CenterX, 627f);
        }

        /// <summary>One cell of the not-downloaded record strip (DTXCX-85).</summary>
        internal readonly record struct LatestRecordCell(
            string Caption, float ValueCenterX, float CaptionCenterX, int MaxWidth);

        /// <summary>
        /// The record strip of a Latest song that is not downloaded: a cloud hexagon and
        /// three columns for size, chart author and publication date.
        /// </summary>
        public static class LatestRecord
        {
            /// <summary>5_neon_record_latest.png, with the hexagon and its glow around the strip.</summary>
            public static readonly Point ArtPosition = new(31, 540);
            public static readonly Rectangle Strip = new(31, 567, 650, 79);
            public static readonly Rectangle Icon = new(55, 577, 52, 52);

            public static readonly IReadOnlyList<LatestRecordCell> Cells = new[]
            {
                new LatestRecordCell("SIZE", 206.5f, 206f, 118),
                new LatestRecordCell("CHARTS BY", 374.5f, 374.5f, 160),
                new LatestRecordCell("PUBLISHED", 567f, 574.5f, 160)
            };

            // Mockup sizes against the baked faces: Oxanium 25px (23px with hints),
            // Kanit 15px unit, Kanit 22px author (20px with hints), Saira 14px captions.
            public const float ValueScale = 0.76f;
            public const float ValueHintsScale = 0.70f;
            public const float UnitScale = 0.72f;
            public const float AuthorScale = 0.90f;
            public const float AuthorHintsScale = 0.80f;
            public const float CaptionScale = 0.72f;

            // The Oxanium digits are centred on ValueAnchor; the baseline-aligned Kanit
            // unit and the taller Kanit author line sit lower (the hints layout lifts it less).
            public const float UnitOffsetY = 4f;
            public const float AuthorOffsetY = 2f;
            public const float AuthorHintsOffsetY = 4f;

            public static Vector2 ValueAnchor(int cell, bool captions) =>
                new(Cells[cell].ValueCenterX, captions ? 597.5f : 606.5f);

            public static Vector2 AuthorAnchor(bool captions) =>
                new(Cells[1].ValueCenterX,
                    ValueAnchor(1, captions).Y + (captions ? AuthorHintsOffsetY : AuthorOffsetY));

            public static Vector2 CaptionAnchor(int cell) =>
                new(Cells[cell].CaptionCenterX, 627f);
        }

        /// <summary>The round check or cloud badge on the big picture's corner (DTXCX-85).</summary>
        public static class SongBadge
        {
            /// <summary>5_neon_badge.png: the white ring and glow, tinted by the game.</summary>
            public static readonly Point ArtPosition = new(224, 258);
            public static readonly Point ArtSize = new(140, 140);
            public static readonly Vector2 Center = new(294, 328);
            public const float RingRadius = 39f;
            public const float FillRadius = 36f;
            public static readonly Rectangle Icon = new(268, 302, 52, 52);
        }

        /// <summary>The "?" button, in either footer.</summary>
        public static class Help
        {
            /// <summary>
            /// In the keyboard footer "?" takes the place after the last hint (DTXCX-96),
            /// so it follows every hint the row gains or loses; the pad footer's is fixed.
            /// </summary>
            public static Rectangle Ring(
                bool keyboardHints, bool captions, bool allSongs,
                bool hasAuthorKey = true, bool hasDeleteKey = true)
            {
                if (!keyboardHints)
                    return new Rectangle(963, 673, 30, 30);

                return new Rectangle(
                    KeyFooter.AfterLastHint(captions, allSongs, hasAuthorKey, hasDeleteKey), 675, 30, 30);
            }

            public static Rectangle ArtBounds(Rectangle ring) => new(ring.X - 10, ring.Y - 10, 50, 50);
        }

        public static class PadFooter
        {
            public static readonly Point ArtPosition = new(0, 645);

            /// <summary>5_neon_confirm_pads.png, drawn over the bar; dimmed when confirm does nothing.</summary>
            public static readonly Point ConfirmArtPosition = new(1005, 655);
            public static readonly Rectangle ConfirmBounds = new(1005, 655, 275, 65);
            public static readonly IReadOnlyList<int> ConfirmLanes = new[] { 8, 9 };

            /// <summary>Pad pictures (7_pads.png) on the art's caps.</summary>
            public static readonly IReadOnlyList<(int Lane, Rectangle Bounds)> Pads = new (int, Rectangle)[]
            {
                (0, new(26, 660, 51, 51)), (4, new(154, 660, 51, 51)), (6, new(276, 662, 47, 47)),
                (1, new(396, 660, 51, 51)), (7, new(549, 663, 45, 45)), (3, new(685, 663, 45, 45)),
                (5, new(837, 663, 45, 45)), (8, new(1047, 660, 51, 51)), (9, new(1124, 660, 51, 51))
            };

            public static readonly IReadOnlyList<(NeonIcon Icon, Rectangle Bounds)> Icons = new (NeonIcon, Rectangle)[]
            {
                (NeonIcon.Back, new(93, 673, 30, 30)), (NeonIcon.Difficulty, new(484, 673, 30, 30)),
                (NeonIcon.Folder, new(612, 671, 33, 33)), (NeonIcon.Search, new(770, 671, 33, 33)),
                (NeonIcon.Settings, new(922, 673, 30, 30)), (NeonIcon.Confirm, new(1201, 666, 43, 43))
            };

            /// <summary>The "×2" marks of the double hits.</summary>
            public static readonly IReadOnlyList<Vector2> TimesTwoCenters = new Vector2[]
            {
                new(467, 687), new(753, 687), new(905, 687)
            };
        }

        public static class KeyFooter
        {
            public static readonly Point ArtPosition = new(0, 651);

            /// <summary>5_neon_confirm_keys.png, drawn over the bar; dimmed when confirm does nothing.</summary>
            public static readonly Point ConfirmArtPosition = new(1015, 661);
            public static readonly Rectangle ConfirmBounds = new(1015, 661, 265, 59);
            public static readonly Vector2 SongLeft = new(104, 691);
            public static readonly Vector2 DifficultyLeft = new(242, 691);
            public static readonly Vector2 EnterCenter = new(1085, 691);
            public const int EnterWidth = 52;
            public static readonly Vector2 SelectLeft = new(1122, 691.5f);

            /// <summary>The arrow key caps in the art. A rebound one is covered by a plain cap.</summary>
            public static readonly IReadOnlyList<(InputCommandType Command, Keys Key, Rectangle Keycap)> ArrowKeys =
                new[]
                {
                    (InputCommandType.MoveUp, Keys.Up, new Rectangle(32, 678, 30, 28)),
                    (InputCommandType.MoveDown, Keys.Down, new Rectangle(68, 678, 30, 28)),
                    (InputCommandType.MoveLeft, Keys.Left, new Rectangle(170, 678, 30, 28)),
                    (InputCommandType.MoveRight, Keys.Right, new Rectangle(206, 678, 30, 28))
                };

            /// <summary>Y of the text centred on a key cap.</summary>
            public const float KeyTextY = 690f;

            /// <summary>
            /// The hints after the arrow keys, whose caps are not in the art. Captions replace
            /// the icons and spread the caps; Search is for All Songs only, and Author and
            /// Delete need the E and Delete keys (DTXCX-96) — a system command on one of them
            /// hides its hint. Each hint sits after the previous one, and the place after the
            /// last is where "?" goes.
            /// </summary>
            public static IReadOnlyList<NeonKeyHint> Hints(
                bool captions, bool allSongs, bool hasAuthorKey = true, bool hasDeleteKey = true) =>
                Flow(captions, allSongs, hasAuthorKey, hasDeleteKey).Hints;

            /// <summary>The place after the last hint: where "?" goes.</summary>
            internal static int AfterLastHint(
                bool captions, bool allSongs, bool hasAuthorKey, bool hasDeleteKey) =>
                Flow(captions, allSongs, hasAuthorKey, hasDeleteKey).End;

            private static (List<NeonKeyHint> Hints, int End) Flow(
                bool captions, bool allSongs, bool hasAuthorKey, bool hasDeleteKey)
            {
                var hints = new List<NeonKeyHint>();
                int x = 339;

                // A hint is its cap, then its icon or caption 8 px after it; the next hint
                // follows the icon with the cap pitch, the caption with room to read.
                void Add(string key, int capWidth, NeonIcon icon, string caption, int captionAdvance)
                {
                    int textLeft = x + capWidth + 8;
                    hints.Add(new(key, new Rectangle(x, 678, capWidth, 28), icon,
                        new Rectangle(textLeft, 678, 24, 24), caption, new Vector2(textLeft, 691)));
                    x = captions ? textLeft + captionAdvance : textLeft + 24 + 28;
                }

                Add("TAB", 41, NeonIcon.AllSongs, "Library", 82);
                Add("B", 27, NeonIcon.Bookmarks, "Bookmark", 106);
                if (allSongs)
                    Add("BKSP", 32, NeonIcon.Search, "Search", 79);
                if (hasAuthorKey)
                    Add("E", 27, NeonIcon.Edit, "Author", 80);
                if (hasDeleteKey)
                    Add("DEL", 27, NeonIcon.Trash, "Delete", 80);
                return (hints, x);
            }
        }

        /// <summary>
        /// The Chart author window (DTXCX-87). It is as tall as its rows and stays centred, so
        /// all positions follow from its panel.
        /// </summary>
        public static class AuthorWindow
        {
            public const int IconSize = 24;
            public const int FolderPictureCount = 4;

            private const int Left = 380;
            private const int Width = 520;
            private const int ContentLeft = Left + 29;
            private const int ContentWidth = Width - 58;
            private const int ContentRight = ContentLeft + ContentWidth;
            private const int StepWidth = 38;
            private const int TargetHeight = 52;
            private const int TargetGap = 14;
            private const int RowsTop = 207;
            private const int RowHeight = 46;
            private const int RowPitch = 52;
            private const int RowNameLeft = ContentLeft + 50;
            private const int MessageHeight = 30;

            public static ChartAuthorWindowAreas GetAreas(int rows, bool hasMessage, bool hasSteps)
            {
                var panel = Panel(rows, hasMessage);
                int targetTop = panel.Y + 88;
                return new ChartAuthorWindowAreas(
                    panel,
                    new Rectangle(ContentRight - 36, panel.Y + 25, 36, 38),
                    hasSteps ? new Rectangle(ContentLeft, targetTop, StepWidth, TargetHeight) : null,
                    hasSteps
                        ? new Rectangle(ContentRight - StepWidth, targetTop, StepWidth, TargetHeight)
                        : null,
                    Enumerable.Range(0, rows)
                        .Select(row => new Rectangle(
                            ContentLeft, panel.Y + RowsTop + row * RowPitch, ContentWidth, RowHeight))
                        .ToArray());
            }

            public static Rectangle Panel(int rows, bool hasMessage)
            {
                int height = 228 + rows * RowPitch + (hasMessage ? MessageHeight : 0);
                return new Rectangle(Left, (720 - height) / 2, Width, height);
            }

            public static Rectangle HeadingIcon(Rectangle panel) => new(ContentLeft, panel.Y + 25, 36, 36);

            public static Vector2 TitleLeft(Rectangle panel) => new(ContentLeft + 46, panel.Y + 43);

            public static Vector2 CloseCenter(Rectangle panel) => new(ContentRight - 14, panel.Y + 43);

            public static Rectangle HeadingRule(Rectangle panel) =>
                new(ContentLeft, panel.Y + 74, ContentWidth, 1);

            /// <summary>The song's jacket or the folder's tile, edge included.</summary>
            public static Rectangle Picture(Rectangle panel, bool hasSteps) => new(
                hasSteps ? ContentLeft + StepWidth + TargetGap : ContentLeft, panel.Y + 88, TargetHeight,
                TargetHeight);

            /// <summary>One of the four pictures of a folder's tile, inside its edge.</summary>
            public static Rectangle TilePicture(Rectangle picture, int index) => new(
                picture.X + 1 + index % 2 * 25, picture.Y + 1 + index / 2 * 25, 25, 25);

            public static Vector2 TargetTitleLeft(Rectangle picture) =>
                new(picture.Right + TargetGap, picture.Y + 17);

            public static Vector2 TargetLineLeft(Rectangle picture) =>
                new(picture.Right + TargetGap, picture.Y + 38);

            public static Rectangle TargetFolderIcon(Rectangle picture) =>
                new(picture.Right + TargetGap, picture.Y + 28, 19, 19);

            /// <summary>Room for the target's text, up to the right step.</summary>
            public static int TargetTextMaxWidth(Rectangle picture, bool hasSteps) =>
                ContentRight - (hasSteps ? StepWidth + TargetGap : 0) - picture.Right - TargetGap;

            public static Rectangle Field(Rectangle panel) =>
                new(ContentLeft, panel.Y + 153, ContentWidth, RowHeight);

            public static Rectangle FieldIcon(Rectangle panel) =>
                new(ContentLeft + 15, panel.Y + 165, IconSize, IconSize);

            public static Vector2 FieldTextLeft(Rectangle panel) => new(ContentLeft + 47, panel.Y + 176);

            public const int FieldTextMaxWidth = ContentWidth - 47 - 16;

            public static Rectangle RowIcon(Rectangle row) =>
                new(ContentLeft + 16, row.Center.Y - IconSize / 2, IconSize, IconSize);

            public static Vector2 RowNameAt(Rectangle row) => new(RowNameLeft, row.Center.Y);

            public static Vector2 RowCountRight(Rectangle row) => new(row.Right - 17, row.Center.Y);

            /// <summary>Room for a name, up to its count.</summary>
            public static int RowNameMaxWidth(float countWidth) =>
                ContentRight - 17 - RowNameLeft - (countWidth > 0f ? (int)MathF.Ceiling(countWidth) + 12 : 0);

            public static Vector2 MessageLeft(Rectangle panel) => new(ContentLeft, panel.Bottom - 32);

            public const int MessageMaxWidth = ContentWidth;
        }

        public static class DrumGuide
        {
            public static readonly Rectangle Panel = new(93, 71, 1094, 578);
            public static readonly Rectangle HeadingIcon = new(126, 94, 42, 42);
            public static readonly Vector2 TitleLeft = new(181, 115);
            public static readonly Vector2 CloseCenter = new(1140, 115);
            public static readonly Rectangle HeadingRule = new(126, 145, 1028, 1);

            /// <summary>drumkit_set.png.</summary>
            public static readonly Rectangle Kit = new(126, 164, 550, 358);

            /// <summary>Pad pictures on the drums of the kit picture.</summary>
            public static readonly IReadOnlyList<(int Lane, Rectangle Bounds)> KitPads = new (int, Rectangle)[]
            {
                (0, new(220, 182, 55, 55)), (1, new(166, 276, 55, 55)), (3, new(262, 330, 55, 55)),
                (4, new(318, 246, 55, 55)), (6, new(422, 236, 55, 55)), (5, new(370, 376, 55, 55)), (7, new(496, 330, 55, 55)),
                (8, new(494, 174, 55, 55)), (9, new(570, 264, 55, 55))
            };

            public static readonly IReadOnlyList<NeonGuideRow> Legend = new NeonGuideRow[]
            {
                new(4, "High tom", false, "Previous song", null, ChevronUp: true),
                new(6, "Low tom", false, "Next song", null),
                new(1, "Hi-hat", true, "Next difficulty", NeonIcon.Difficulty),
                new(7, "Floor tom", false, "Next tab", NeonIcon.Folder),
                new(3, "Snare", true, "Search & Filter", NeonIcon.Search),
                new(5, "Bass drum", true, "Quick Settings", NeonIcon.Settings),
                new(0, "Left cymbal", false, "Back", NeonIcon.Back),
                new(8, "Right cymbal", false, "Select", NeonIcon.Confirm),
                new(9, "Ride", false, "Select", NeonIcon.Confirm)
            };

            public static readonly Vector2 NoteTimesLeft = new(126, 550);
            public static readonly Vector2 NoteLeft = new(158, 552);
            public static readonly Vector2 ParagraphFirstLineLeft = new(126, 580);
            public static readonly Vector2 ParagraphSecondLineLeft = new(126, 602);
            public const int ParagraphWidth = 505;

            /// <summary>A legend row; all but the last have a 1 px line along the bottom.</summary>
            public static Rectangle LegendRow(int index) => new(702, 159 + 51 * index, 452, 51);

            public static Rectangle LegendPad(int index) => new(708, LegendRow(index).Y + 5, 40, 40);

            public static Vector2 LegendNameLeft(int index) => new(764, LegendTextY(index));

            public static Vector2 LegendTimesCenter(int index) => new(913, LegendTextY(index));

            public static Vector2 LegendActionLeft(int index) => new(940, LegendTextY(index));

            public static Rectangle LegendIcon(int index) => new(1123, LegendRow(index).Y + 12, 26, 26);

            private static float LegendTextY(int index) => LegendRow(index).Y + 25.5f;
        }
    }
}
