using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Xunit;
using Layout = DTXMania.Game.Lib.UI.Layout.SongSelectionNeonLayout;

namespace DTXMania.Test.UI
{
    [Trait("Category", "Unit")]
    public class SongSelectionNeonLayoutTests
    {
        [Theory]
        [InlineData("neon")]
        [InlineData(" Neon ")]
        public void UsesNeonLayout_NeonValue_ShouldBeTrue(string value)
        {
            var theme = SkinTheme.Parse(new[] { "[Layout]", "SongSelect.Layout=" + value });

            Assert.True(SongSelectionNeonLayout.UsesNeonLayout(theme));
        }

        [Theory]
        [InlineData("")]
        [InlineData("classic")]
        [InlineData("neon2")]
        public void UsesNeonLayout_AnyOtherValue_ShouldBeFalse(string value)
        {
            var theme = SkinTheme.Parse(new[] { "[Layout]", "SongSelect.Layout=" + value });

            Assert.False(SongSelectionNeonLayout.UsesNeonLayout(theme));
        }

        [Fact]
        public void UsesNeonLayout_EmptyTheme_ShouldBeFalse()
        {
            Assert.False(SongSelectionNeonLayout.UsesNeonLayout(SkinTheme.Empty));
        }

        [Fact]
        public void UsesNeonLayout_ThemeWithoutTheKey_ShouldBeFalse()
        {
            var theme = SkinTheme.Parse(new[] { "[Layout]", "SongSelect.TabsY=8" });

            Assert.False(SongSelectionNeonLayout.UsesNeonLayout(theme));
        }

        private static readonly Rectangle Screen = new(0, 0, 1280, 720);

        [Fact]
        public void ResolveRows_AtRest_ShouldSitWhereTheMockupPutsThem()
        {
            var rows = Layout.Rows.Resolve(scrollCounter: 300, songCount: 9, atRest: true);

            Assert.Equal(
                new[]
                {
                    new Rectangle(747, 125, 495, 65), new Rectangle(736, 196, 506, 65),
                    new Rectangle(729, 267, 513, 65), new Rectangle(705, 338, 537, 86),
                    new Rectangle(729, 430, 513, 65), new Rectangle(736, 501, 506, 65),
                    new Rectangle(747, 572, 495, 65)
                },
                rows.Select(row => row.Bounds));
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6 }, rows.Select(row => row.SongIndex));
        }

        [Theory]
        [InlineData(true, true, 272)]
        [InlineData(true, false, 329)]
        [InlineData(false, true, 273)]
        [InlineData(false, false, 308)]
        public void TitleMaxWidth_ShouldUseTheSelectedPlateOrTheNarrowestRestingRow(
            bool selected, bool bookmarked, int expected)
        {
            Assert.Equal(expected, Layout.Rows.TitleMaxWidth(selected, bookmarked));
        }

        [Theory]
        [InlineData(0f, 750)]
        [InlineData(0.5f, 792)]
        [InlineData(1f, 833)]
        [InlineData(3.25f, 1020)]
        [InlineData(5f, 1165)]
        public void TabHighlight_ShouldSlideBetweenTheSlots(float position, int left)
        {
            Assert.Equal(new Rectangle(left, 0, 79, 74), Layout.Tabs.Highlight(position, count: 6));
        }

        [Theory]
        [InlineData(0f, 667)]
        [InlineData(6f, 1165)]
        public void TabHighlight_OfSevenTabs_ShouldSlideBetweenTheShiftedSlots(float position, int left)
        {
            Assert.Equal(new Rectangle(left, 0, 79, 74), Layout.Tabs.Highlight(position, count: 7));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HeaderControls_ShouldShowExactlyWhenTheyCanBeClicked(bool overlayOpen)
        {
            var targets = Layout.ClickTargets(
                SongSelectionTabs.TabsWithoutLatestSongs,
                keyboardHints: false, captions: false, allSongs: true, overlayOpen);

            Assert.Equal(
                Layout.Header.ControlsShown(overlayOpen),
                targets.Any(target => target.Kind is NeonTargetKind.Tab or NeonTargetKind.DrumHints));
            Assert.Equal(!overlayOpen, Layout.Header.ControlsShown(overlayOpen));
        }

        [Fact]
        public void SelectedRowArt_ShouldPutItsPlateOnTheSelectedBounds()
        {
            // 5_neon_row_selected.png holds the plate 46,27 in, inside its cursor and glow.
            Assert.Equal(
                Layout.Rows.SelectedBounds.Location,
                Layout.Rows.SelectedArtPosition + new Point(46, 27));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(12)]
        [InlineData(13)]
        [InlineData(100)]
        public void ResolveRows_AtRest_ShouldSelectTheFourthRowWithoutRepeatingSongs(int songCount)
        {
            var rows = Layout.Rows.Resolve(500, songCount, atRest: true);

            var plate = Assert.Single(rows, row => row.Selected);
            Assert.Equal(Layout.Rows.SelectedBounds, plate.Bounds);
            Assert.Equal(5 % songCount, plate.SongIndex);
            Assert.Equal(Math.Min(songCount, 7), rows.Count);
            Assert.Equal(rows.Count, rows.Select(row => row.SongIndex).Distinct().Count());
            Assert.All(rows, row => Assert.Equal(1f, row.Alpha));
            Assert.Equal(Math.Min(3, (songCount - 1) / 2), rows.Count(row => row.Bounds.Y < plate.Bounds.Y));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(12)]
        [InlineData(13)]
        [InlineData(100)]
        public void ResolveRows_HalfwayBetweenRows_ShouldFadeInsideTheListOnlyForShortLists(int songCount)
        {
            var rows = Layout.Rows.Resolve(550, songCount, atRest: false);

            Assert.DoesNotContain(rows, row => row.Selected);
            Assert.Equal(Math.Min(songCount + 1, 8), rows.Count);
            Assert.Equal(rows.OrderBy(row => row.Bounds.Y), rows);
            Assert.All(rows, row => Assert.Equal(65, row.Bounds.Height));

            // The list area runs from the first resting row to the end of the seventh.
            static bool Inside(NeonRow row) => row.Bounds.Top >= 125 && row.Bounds.Bottom <= 637;
            Assert.All(rows.Where(row => !Inside(row)), row => Assert.Equal(0.5f, row.Alpha, 3));
            if (songCount < 7)
            {
                Assert.True(Inside(rows[0]));
                Assert.Equal(0.5f, rows[0].Alpha, 3);
            }
            else
            {
                Assert.All(rows.Where(Inside), row => Assert.Equal(1f, row.Alpha));
                Assert.Equal(0.5f, rows[0].Alpha, 3);
                Assert.Equal(0.5f, rows[^1].Alpha, 3);
            }
        }

        [Fact]
        public void ResolveRows_NoSongs_ShouldBeEmpty()
        {
            Assert.Empty(Layout.Rows.Resolve(0, 0, atRest: true));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RowParts_ShouldStayInTheRowWithTheTitleClearOfTheBookmark(bool selected)
        {
            var row = Layout.Rows.Resolve(300, 9, atRest: true)[selected ? 3 : 1];

            var parts = Layout.Rows.Parts(row, captions: false, bookmarked: true);
            var marks = Layout.Rows.TierMarks(row, tier: 4);

            Assert.True(row.Bounds.Contains(parts.Jacket));
            Assert.True(row.Bounds.Contains(parts.Bookmark));
            Assert.True(parts.TitleLeft.X > parts.Jacket.Right);
            Assert.True(parts.TitleLeft.X + parts.TitleMaxWidth < parts.Bookmark.X);
            Assert.True(Layout.Rows.Parts(row, captions: false, bookmarked: false).TitleMaxWidth > parts.TitleMaxWidth);
            Assert.Equal(5, marks.Count);
            Assert.All(marks, mark => Assert.True(row.Bounds.Contains(mark)));
            AssertDisjointOnScreen(marks);
            Assert.Equal(marks.OrderBy(mark => mark.X), marks);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FolderRowParts_ShouldPutTheIconBeforeTheNameAndTheCountAfterIt(bool selected)
        {
            var row = Layout.Rows.Resolve(300, 9, atRest: true)[selected ? 3 : 1];

            var jacket = Layout.Rows.Parts(row, captions: false, bookmarked: false).Jacket;
            var parts = Layout.Rows.FolderParts(row);

            Assert.True(parts.Icon.X > jacket.Right);
            Assert.True(parts.TitleLeft.X > parts.Icon.Right);
            // The count has its own place at the end of the row.
            Assert.True(parts.TitleLeft.X + Layout.Rows.FolderTitleMaxWidth(selected) < parts.CountRight.X - 60);
            Assert.True(row.Bounds.Contains(parts.CountRight));
            Assert.True(row.Bounds.Contains(parts.CountCaptionRight));
            Assert.True(parts.CountCaptionRight.Y > parts.CountRight.Y);
            Assert.True(jacket.Contains(parts.LevelCenter));
            Assert.True(jacket.Contains(parts.LevelCaptionCenter));
        }

        [Theory]
        [InlineData(53)]
        [InlineData(68)]
        public void Mosaic_ShouldFillTheJacketPlaceWithFourEqualPictures(int size)
        {
            var place = new Rectangle(100, 200, size, size);

            var cells = Layout.Rows.Mosaic(place);

            Assert.Equal(4, cells.Count);
            Assert.Single(cells.Select(cell => cell.Size).Distinct());
            Assert.All(cells, cell => Assert.True(place.Contains(cell)));
            Assert.Equal(place, cells.Aggregate(Rectangle.Union));
            AssertDisjointOnScreen(cells);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        public void FolderChips_ShouldEndTogetherWithRoomForTheTitle(int count)
        {
            var widths = Enumerable.Repeat(40f, count).ToArray();

            var chips = Layout.Folder.Chips(1, widths);

            Assert.Equal(count, chips.Count);
            Assert.Equal(665, chips[^1].Right);
            Assert.All(chips, chip => Assert.True(Layout.Folder.SongRow(1).Contains(chip)));
            Assert.Equal(chips.OrderBy(chip => chip.X), chips);
            AssertDisjointOnScreen(chips);
            Assert.True(Layout.Folder.SongTextMaxWidth(chips) >= 200);
        }

        [Fact]
        public void FolderPanel_ShouldKeepItsPartsApartAboveTheFooter()
        {
            var rows = Enumerable.Range(0, 4).Select(Layout.Folder.SongRow).ToList();

            AssertDisjointOnScreen(rows);
            Assert.True(rows[0].Y > Layout.DifficultyHeading.Icon.Bottom);
            Assert.True(rows[3].Bottom < Layout.Folder.MoreLeft.Y);
            Assert.True(Layout.Folder.MoreLeft.Y < Layout.PadFooter.ArtPosition.Y);
            Assert.True(Layout.Folder.Keycap.Right < Layout.Folder.HintLeft.X);
        }

        [Fact]
        public void FolderPictures_ShouldFillTheFrameWithASeamOnEachEdgeBetweenThem()
        {
            var back = Matrix.CreateRotationZ(-MathHelper.ToRadians(Layout.Jacket.RotationDegrees));
            Vector2 Upright(Vector2 point) => Vector2.Transform(point - Layout.Jacket.Center, back);

            const float half = Layout.Jacket.Size / 2f;
            var centers = Enumerable.Range(0, 4).Select(i => Upright(Layout.Folder.PictureCenter(i))).ToList();
            Assert.Equal(-half, centers[0].X - Layout.Folder.PictureSize / 2f, 0.01f);
            Assert.Equal(half, centers[3].Y + Layout.Folder.PictureSize / 2f, 0.01f);
            Assert.True(centers[1].X - centers[0].X <= Layout.Folder.PictureSize);

            var seams = Layout.Folder.Seams.Select(seam => (From: Upright(seam.From), To: Upright(seam.To))).ToList();
            Assert.Equal(2, seams.Count);
            Assert.Equal(0f, seams[0].From.Y, 0.01f);
            Assert.Equal(-half, seams[0].From.X, 0.01f);
            Assert.Equal(half, seams[0].To.X, 0.01f);
            Assert.Equal(0f, seams[1].To.X, 0.01f);
            Assert.Equal(half, seams[1].To.Y, 0.01f);
        }

        [Fact]
        public void RangeNote_ShouldFollowWhatStandsBeforeItAndLeaveTheDividerRoom()
        {
            var alone = Layout.DifficultyHeading.RangeNote(Layout.DifficultyHeading.Icon.Right, 217f);
            // With both captions on: "DRUM DIFFICULTY" and a play speed.
            var last = Layout.DifficultyHeading.RangeNote(330f, 217f);

            Assert.Equal(new Rectangle(76, 383, 238, 26), alone);
            Assert.True(last.X > 330);
            // The divider art's fixed ends take 85 px.
            Assert.True(Layout.DifficultyHeading.Divider(last.Right).Width >= 85);
        }

        [Theory]
        [InlineData(false, 1219f)]
        [InlineData(true, 1218.5f)]
        public void TierMarks_ShouldEndWhereTheMockupEndsThem(bool selected, float centre)
        {
            var row = Layout.Rows.Resolve(300, 9, atRest: true)[selected ? 3 : 1];

            var last = Layout.Rows.TierMarks(row, tier: 2)[^1];

            Assert.InRange(last.X + last.Width / 2f, centre - 0.5f, centre + 0.5f);
        }

        [Fact]
        public void ScrollbarThumb_ListThatFits_ShouldBeHidden()
        {
            Assert.Null(Layout.Scrollbar.Thumb(selectedIndex: 3, songCount: 7));
        }

        [Fact]
        public void ScrollbarThumb_LongList_ShouldTravelTheTrackAndWrapWithTheList()
        {
            var track = Layout.Scrollbar.Track;
            var first = Layout.Scrollbar.Thumb(0, 9)!.Value;
            var last = Layout.Scrollbar.Thumb(8, 9)!.Value;

            Assert.Equal(track.Top, first.Top);
            Assert.Equal(track.Bottom, last.Bottom);
            Assert.Equal(first, Layout.Scrollbar.Thumb(9, 9));
            Assert.Equal(last, Layout.Scrollbar.Thumb(-1, 9));
            Assert.Equal(12, Layout.Scrollbar.Thumb(0, 1000)!.Value.Height);
        }

        [Fact]
        public void TabSlots_ShouldHoldEveryTabAndEndAtTheRightEdge()
        {
            var tabs = SongSelectionTabs.TabsWithoutLatestSongs;
            var slots = Enumerable.Range(0, tabs.Count)
                .Select(index => Layout.Tabs.Slot(index, tabs.Count))
                .ToList();

            Assert.Equal(Enum.GetValues<SongSelectionTab>(), Layout.Tabs.Cells.Select(cell => cell.Tab));
            Assert.Equal(1244, slots[^1].Right);
            AssertDisjointOnScreen(slots);
            Assert.True(Layout.Header.KeyboardHints.Right < slots[0].X);
            Assert.Equal(new[] { 750, 833, 916, 999, 1082, 1165 }, slots.Select(slot => slot.X));
        }

        [Fact]
        public void TabSlots_OfSevenTabs_ShouldKeepClearOfTheHintSwitch()
        {
            // DTXCX-85 adds the seventh tab.
            var first = Layout.Tabs.Slot(0, count: 7);

            Assert.Equal(667, first.X);
            Assert.True(Layout.Header.KeyboardHints.Right < first.X);
            // The visible switch ends at 653. The slot leans: its edge is at the lower left.
            Assert.True(653 < first.X - 9);
            // The slot art keeps a middle part between its two fixed ends.
            Assert.True(Layout.Tabs.ArtBounds(first, active: true).Width > 2 * Layout.Tabs.ArtEnd);
        }

        [Fact]
        public void TabContent_ShouldPutTheCaptionUnderTheIconAlongTheSlant()
        {
            var slot = Layout.Tabs.Slot(0, count: 6);

            Assert.Equal(new Vector2(slot.Center.X, 37), Layout.Tabs.IconCenter(slot, captions: false));
            var icon = Layout.Tabs.IconCenter(slot, captions: true);
            var caption = Layout.Tabs.CaptionCenter(slot, active: false);
            Assert.InRange(icon.X - slot.Center.X, 1f, 1.5f);
            Assert.InRange(caption.X - slot.Center.X, -4.6f, -4.2f);
            Assert.True(caption.Y - icon.Y > Layout.Tabs.IconSize(captions: true, active: true) / 2f);
        }

        [Theory]
        [InlineData(SongSelectionTab.AllSongs, NeonIcon.AllSongs, "ALL", "")]
        [InlineData(SongSelectionTab.RecentPlays, NeonIcon.Recent, "RECENT", "RECENTLY PLAYED")]
        [InlineData(SongSelectionTab.Bookmarks, NeonIcon.Bookmarks, "BOOKMARKS", "SAVED SONGS")]
        [InlineData(SongSelectionTab.ByLevel, NeonIcon.Difficulty, "LEVEL", "BY LEVEL")]
        [InlineData(SongSelectionTab.ByArtist, NeonIcon.ByArtist, "ARTIST", "BY ARTIST")]
        [InlineData(SongSelectionTab.ByAuthor, NeonIcon.ByAuthor, "AUTHOR", "BY AUTHOR")]
        [InlineData(SongSelectionTab.LatestSongs, NeonIcon.Cloud, "LATEST", "LATEST SONGS")]
        public void TabCell_ShouldHoldTheTabsOwnPictureAndWords(
            SongSelectionTab tab, object icon, string caption, string heading)
        {
            Assert.Equal((tab, (NeonIcon)icon, caption, heading), Layout.Tabs.For(tab));
        }

        [Theory]
        [InlineData(0, 398f)]
        [InlineData(1, 502f)]
        [InlineData(2, 616.5f)]
        public void FactCaption_ShouldLeanWithTheBandAsInTheMockup(int cell, float centre)
        {
            Assert.InRange(Layout.Facts.CaptionCenter(cell).X, centre - 0.6f, centre + 0.6f);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void CardsRowsAndClickTargets_ShouldStayOnScreenWithoutOverlapping(bool keyboardHints, bool captions)
        {
            var tabs = SongSelectionTabs.TabsWithoutLatestSongs;
            var rectangles = Layout.Cards.Resolve(5, 4)
                .Concat(Layout.Rows.Resolve(0, 100, atRest: true).Select(row => row.Bounds))
                .Concat(Layout.ClickTargets(tabs, keyboardHints, captions, allSongs: true, overlayOpen: false)
                    .Select(target => target.Bounds));

            AssertDisjointOnScreen(rectangles);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void HitTest_AtEachTarget_ShouldReportIt(bool keyboardHints, bool captions)
        {
            var tabs = SongSelectionTabs.TabsWithoutLatestSongs;
            var targets = Layout.ClickTargets(tabs, keyboardHints, captions, allSongs: true, overlayOpen: false);

            Assert.All(targets, target => Assert.Equal(
                target, Layout.HitTest(tabs, target.Bounds.Center, keyboardHints, captions, allSongs: true, overlayOpen: false)));
            var tabTargets = targets.Where(target => target.Kind == NeonTargetKind.Tab).ToList();
            Assert.Equal(tabs, tabTargets.Select(target => target.Tab));
            Assert.Equal(
                Enumerable.Range(0, tabTargets.Count).Select(index => Layout.Tabs.Slot(index, tabs.Count)),
                tabTargets.Select(target => target.Bounds));
            Assert.Equal(
                new[] { NeonTargetKind.DrumHints, NeonTargetKind.KeyboardHints, NeonTargetKind.Search, NeonTargetKind.Confirm, NeonTargetKind.Help },
                targets.Where(target => target.Kind != NeonTargetKind.Tab).Select(target => target.Kind));
            Assert.Null(Layout.HitTest(tabs, new Point(5, 300), keyboardHints, captions, allSongs: true, overlayOpen: false));
        }

        [Fact]
        public void ClickTargets_OfSevenTabs_ShouldHitOnlyTheDrawnSlots()
        {
            var tabs = SongSelectionTabs.AllTabs;
            var targets = Layout.ClickTargets(tabs, keyboardHints: false, captions: false, allSongs: true, overlayOpen: false);
            var tabTargets = targets.Where(target => target.Kind == NeonTargetKind.Tab).ToList();

            Assert.Equal(tabs, tabTargets.Select(target => target.Tab));
            Assert.Equal(
                Enumerable.Range(0, 7).Select(index => Layout.Tabs.Slot(index, 7)),
                tabTargets.Select(target => target.Bounds));
            Assert.Equal(
                SongSelectionTab.LatestSongs,
                Layout.HitTest(tabs, tabTargets[^1].Bounds.Center, false, false, true, false)!.Value.Tab);
        }

        [Fact]
        public void ClickTargets_OfSixTabs_ShouldHaveNoTargetForTheHiddenLatestTab()
        {
            var tabs = SongSelectionTabs.TabsWithoutLatestSongs;
            var targets = Layout.ClickTargets(tabs, keyboardHints: false, captions: false, allSongs: true, overlayOpen: false);
            var tabTargets = targets.Where(target => target.Kind == NeonTargetKind.Tab).ToList();

            Assert.Equal(6, tabTargets.Count);
            Assert.Equal(tabs, tabTargets.Select(target => target.Tab));
            Assert.DoesNotContain(tabTargets, target => target.Tab == SongSelectionTab.LatestSongs);
            Assert.Equal(
                Enumerable.Range(0, 6).Select(index => Layout.Tabs.Slot(index, 6)),
                tabTargets.Select(target => target.Bounds));
        }

        [Fact]
        public void ClickTargets_UnderAnOverlay_ShouldBeNone()
        {
            var tabs = SongSelectionTabs.TabsWithoutLatestSongs;
            var help = Layout.Help.Ring(keyboardHints: false, captions: false, allSongs: true).Center;

            Assert.Empty(Layout.ClickTargets(tabs, keyboardHints: false, captions: false, allSongs: true, overlayOpen: true));
            Assert.Null(Layout.HitTest(
                tabs, Layout.ListHeader.SearchIcon.Center, false, false, allSongs: true, overlayOpen: true));
            Assert.Null(Layout.HitTest(tabs, help, false, false, allSongs: true, overlayOpen: true));
        }

        [Theory]
        // "?" takes the place after the last hint, so it follows every hint the row
        // gains or loses: DEL (after E), and E or DEL hidden by a system command.
        [InlineData(false, true, true, true, 793)]
        [InlineData(false, true, true, false, 706)]
        [InlineData(false, true, false, true, 706)]
        [InlineData(false, true, false, false, 619)]
        [InlineData(false, false, true, true, 701)]
        [InlineData(false, false, true, false, 614)]
        [InlineData(false, false, false, true, 614)]
        [InlineData(false, false, false, false, 527)]
        [InlineData(true, true, true, true, 960)]
        [InlineData(true, true, true, false, 845)]
        [InlineData(true, true, false, true, 845)]
        [InlineData(true, true, false, false, 730)]
        [InlineData(true, false, true, true, 841)]
        [InlineData(true, false, true, false, 726)]
        [InlineData(true, false, false, true, 726)]
        [InlineData(true, false, false, false, 611)]
        public void HelpTarget_KeyboardFooter_ShouldFollowTheLastHint(
            bool captions, bool allSongs, bool hasAuthorKey, bool hasDeleteKey, int left)
        {
            var help = Assert.Single(
                Layout.ClickTargets(SongSelectionTabs.TabsWithoutLatestSongs,
                    keyboardHints: true, captions, allSongs, overlayOpen: false,
                    hasAuthorKey, hasDeleteKey),
                target => target.Kind == NeonTargetKind.Help);

            Assert.Equal(new Rectangle(left, 675, 30, 30), help.Bounds);
            Assert.Equal(help.Bounds, Layout.Help.Ring(true, captions, allSongs, hasAuthorKey, hasDeleteKey));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        // With labels on, All Songs has the longest row; the slanted SELECT corner of
        // the footer art starts at x 1015 at the bottom of the screen.
        public void HelpArt_ShouldEndBeforeTheSlantedSelectCorner(bool captions, bool allSongs)
        {
            var ring = Layout.Help.Ring(keyboardHints: true, captions, allSongs);

            Assert.True(Layout.Help.ArtBounds(ring).Right < 1015, Layout.Help.ArtBounds(ring).ToString());
        }

        [Fact]
        public void ClickTargets_OutsideAllSongs_ShouldDropSearch()
        {
            var targets = Layout.ClickTargets(SongSelectionTabs.TabsWithoutLatestSongs,
                keyboardHints: false, captions: false, allSongs: false, overlayOpen: false);

            Assert.DoesNotContain(targets, target => target.Kind == NeonTargetKind.Search);
        }

        [Fact]
        public void Cards_Four_ShouldMatchTheMockup()
        {
            Assert.Equal(
                new[]
                {
                    new Rectangle(31, 432, 150, 114), new Rectangle(190, 432, 150, 114),
                    new Rectangle(349, 421, 174, 135), new Rectangle(531, 432, 150, 114)
                },
                Layout.Cards.Resolve(4, 2));
        }

        [Fact]
        public void Cards_Five_ShouldUseTheNarrowerSet()
        {
            Assert.Equal(
                new[]
                {
                    new Rectangle(31, 421, 138, 135), new Rectangle(178, 432, 119, 114),
                    new Rectangle(306, 432, 119, 114), new Rectangle(434, 432, 119, 114),
                    new Rectangle(562, 432, 119, 114)
                },
                Layout.Cards.Resolve(5, 0));
        }

        [Fact]
        public void Cards_One_ShouldBeOneWideCard()
        {
            Assert.Equal(new Rectangle(31, 421, 650, 135), Assert.Single(Layout.Cards.Resolve(1, 0)));
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void Cards_AnySelection_ShouldFillTheStripWithTheSelectedCardRaised(int count)
        {
            for (int selected = 0; selected < count; selected++)
            {
                var cards = Layout.Cards.Resolve(count, selected);

                Assert.Equal(count, cards.Count);
                Assert.Equal(31, cards[0].X);
                Assert.InRange(cards[^1].Right, 680, 682);
                AssertDisjointOnScreen(cards);
                Assert.All(cards, card => Assert.Equal(card == cards[selected] ? 135 : 114, card.Height));
            }
        }

        // A song without a drum chart in its first five: no card is the one that plays.
        [Theory]
        [InlineData(2)]
        [InlineData(5)]
        public void Cards_NoneSelected_ShouldFillTheStripWithEqualCards(int count)
        {
            var cards = Layout.Cards.Resolve(count, -1);

            Assert.Equal(31, cards[0].X);
            Assert.InRange(cards[^1].Right, 680, 682);
            Assert.All(cards, card => Assert.InRange(card.Width, cards[0].Width - 1, cards[0].Width + 1));
        }

        [Fact]
        public void Cards_None_ShouldBeEmpty()
        {
            Assert.Empty(Layout.Cards.Resolve(0, -1));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CardText_ShouldRunDownTheSlantedMiddleOfTheCard(bool selected)
        {
            var card = Layout.Cards.Resolve(4, 2)[selected ? 2 : 0];

            var text = Layout.Cards.Text(card, selected);

            var anchors = new[] { text.NameCenter, text.LevelCenter, text.RateCenter };
            // The mockup skews the card 6 degrees about its centre, so the top sits to the right.
            float lean = MathF.Tan(MathHelper.ToRadians(6f));
            Assert.All(anchors, anchor => Assert.Equal(
                card.Center.X + (card.Center.Y - anchor.Y) * lean, anchor.X, 3));
            Assert.All(anchors, anchor => Assert.InRange(anchor.Y, card.Top, card.Bottom));
            Assert.Equal(anchors.OrderBy(anchor => anchor.Y), anchors);
            Assert.InRange(text.DecimalsY, text.LevelCenter.Y, text.RateCenter.Y);
            Assert.InRange(text.NameMaxWidth, 1, card.Width);
        }

        [Theory]
        [InlineData(2, true, 440.6f, 430.4f)]
        [InlineData(0, false, 110.4f, 101.6f)]
        public void CardText_ShouldCentreNameAndRateWhereTheMockupDoes(
            int index, bool selected, float name, float rate)
        {
            var text = Layout.Cards.Text(Layout.Cards.Resolve(4, 2)[index], selected);

            Assert.InRange(text.NameCenter.X, name - 0.6f, name + 0.6f);
            Assert.InRange(text.RateCenter.X, rate - 0.6f, rate + 0.6f);
        }

        [Fact]
        public void SingleCardText_ShouldSpaceNameLevelAndRateEvenly()
        {
            var card = Assert.Single(Layout.Cards.Resolve(1, 0));

            var text = Layout.Cards.SingleText(card, nameWidth: 100f, levelWidth: 150f, rateWidth: 80f);

            float before = text.NameCenter.X - 50f - card.Left;
            Assert.Equal(before, text.LevelCenter.X - 75f - (text.NameCenter.X + 50f), 3);
            Assert.Equal(before, text.RateCenter.X - 40f - (text.LevelCenter.X + 75f), 3);
            Assert.Equal(before, card.Right - (text.RateCenter.X + 40f), 3);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void GraphBars_ShouldScaleCountsUpToThreeHundredWithTheRideInMint(bool captions)
        {
            var counts = new[] { 0, 1, 150, 300, 301, 5000, 299, 0, 2, 7 };
            var area = Layout.Graph.Area(captions);

            var bars = Layout.Graph.Bars(counts, captions);

            Assert.Equal(
                new[] { 0, 2, area.Height / 2, area.Height, area.Height, area.Height, area.Height - 1 },
                bars.Take(7).Select(bar => bar.Bounds.Height));
            Assert.Equal(Enumerable.Range(0, 10), bars.Select(bar => bar.Lane));
            Assert.All(bars, bar => Assert.Equal(area.Bottom, bar.Bounds.Bottom));
            Assert.All(bars, bar => Assert.True(bar.Bounds.Left >= area.Left && bar.Bounds.Right <= area.Right));
            AssertDisjointOnScreen(bars.Where(bar => bar.Bounds.Height > 0).Select(bar => bar.Bounds));
            Assert.Equal(new Color(53, 245, 180), bars[9].Color);
        }

        [Fact]
        public void GraphBars_NoLaneCounts_ShouldBeEmpty()
        {
            Assert.Empty(Layout.Graph.Bars(Array.Empty<int>(), captions: false));
        }

        [Fact]
        public void PadFooter_PadsIconsAndHelp_ShouldNotOverlap()
        {
            var parts = Layout.PadFooter.Pads.Select(pad => pad.Bounds)
                .Concat(Layout.PadFooter.Icons.Select(icon => icon.Bounds))
                .Append(Layout.Help.Ring(keyboardHints: false, captions: false, allSongs: true));

            AssertDisjointOnScreen(parts);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void KeyFooter_ShouldOfferSearchOnlyOnAllSongsAndKeepItsPartsApart(bool captions)
        {
            var hints = Layout.KeyFooter.Hints(captions, allSongs: true);

            Assert.Equal(new[] { "TAB", "B", "BKSP", "E", "DEL" }, hints.Select(hint => hint.Key));
            Assert.Equal(new[] { "TAB", "B", "E", "DEL" }, Layout.KeyFooter.Hints(captions, allSongs: false).Select(hint => hint.Key));
            // The trash icon, cell 21 of ui_icons.png (DTXCX-99).
            Assert.Equal(NeonIcon.Trash, hints.Last().Icon);
            Assert.Equal(21, (int)NeonIcon.Trash);
            var parts = hints.Select(hint => hint.Keycap)
                .Append(Layout.Help.Ring(keyboardHints: true, captions, allSongs: true));
            if (captions)
                Assert.All(hints, hint => Assert.True(hint.CaptionLeft.X > hint.Keycap.Right));
            else
                parts = parts.Concat(hints.Select(hint => hint.IconBounds));
            AssertDisjointOnScreen(parts);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void KeyFooter_HintHiddenByASystemCommand_ShouldMoveTheHintsAndQuestionMarkTogether(
            bool captions, bool allSongs)
        {
            var withBoth = Layout.KeyFooter.Hints(captions, allSongs);
            var withoutDelete = Layout.KeyFooter.Hints(captions, allSongs, hasDeleteKey: false);

            // The remaining hints keep their places; the row just ends one hint earlier,
            // and "?" sits after whichever hint is last.
            Assert.Equal(
                withBoth.Take(withoutDelete.Count).Select(hint => hint.Keycap),
                withoutDelete.Select(hint => hint.Keycap));
            Assert.True(Layout.Help.Ring(true, captions, allSongs).Left
                > Layout.Help.Ring(true, captions, allSongs, hasDeleteKey: false).Left);
        }

        [Theory]
        [InlineData(1, false, 280)]
        [InlineData(4, false, 436)]
        [InlineData(5, true, 518)]
        public void AuthorWindow_ShouldBeAsTallAsItsRowsAndCentred(int rows, bool hasMessage, int height)
        {
            var panel = Layout.AuthorWindow.Panel(rows, hasMessage);

            Assert.Equal(height, panel.Height);
            Assert.Equal(new Point(640, 360), panel.Center);
        }

        [Theory]
        [InlineData(0f, 301)]
        [InlineData(90f, 168)]
        // The longest name, with the pencil and both gaps: the artist keeps 128 px.
        [InlineData(130f, 128)]
        public void ArtistLine_ShouldLeaveRoomForTheChartAuthor(float authorWidth, int artistWidth)
        {
            Assert.Equal(artistWidth, Layout.Featured.LineMaxWidth(isFolder: false, authorWidth));

            var (icon, text) = Layout.Featured.Author(isFolder: false, lineWidth: 0f, authorWidth);
            Assert.Equal(681f, text.X + authorWidth);
            if (authorWidth > 0f)
                Assert.Equal(14f, icon.X - (Layout.Featured.ArtistLeft.X + artistWidth));
        }

        [Fact]
        public void CountsLineOfAFolder_ShouldEndWithTheLineToo()
        {
            int counts = Layout.Featured.LineMaxWidth(isFolder: true, 130f);
            var (_, text) = Layout.Featured.Author(isFolder: true, counts, 130f);

            Assert.Equal(681f, text.X + 130f);
            Assert.Equal(
                Layout.Featured.FolderSummaryLeft.X + 100 + 14,
                Layout.Featured.Author(isFolder: true, 100f, 130f).Icon.X);
        }

        [Fact]
        public void DrumGuide_ShouldKeepItsLegendAndKitInsideThePanel()
        {
            var rows = Enumerable.Range(0, Layout.DrumGuide.Legend.Count)
                .Select(Layout.DrumGuide.LegendRow)
                .ToList();

            AssertDisjointOnScreen(rows);
            for (int index = 0; index < rows.Count; index++)
            {
                Assert.True(Layout.DrumGuide.Panel.Contains(rows[index]));
                Assert.True(rows[index].Contains(Layout.DrumGuide.LegendPad(index)));
                Assert.True(rows[index].Contains(Layout.DrumGuide.LegendIcon(index)));
            }
            Assert.True(Layout.DrumGuide.Panel.Contains(Layout.DrumGuide.Kit));
            Assert.All(Layout.DrumGuide.KitPads, pad => Assert.True(Layout.DrumGuide.Kit.Contains(pad.Bounds)));
            Assert.All(Layout.DrumGuide.Legend, row =>
                Assert.Contains(Layout.DrumGuide.KitPads, pad => pad.Lane == row.Lane));
        }

        [Theory]
        [InlineData(true, false, 253, 255, 32)]
        [InlineData(true, true, 241, 243, 26)]
        [InlineData(false, false, 258, 258, 27)]
        [InlineData(false, true, 246, 246, 24)]
        public void LatestRowParts_ShouldLeaveRoomForTheStateColumn(
            bool selected, bool captions, int titleWidth, int lineWidth, int iconSize)
        {
            var row = Layout.Rows.Resolve(300, 9, atRest: true)[selected ? 3 : 1];
            var parts = Layout.Rows.LatestParts(row, captions);

            Assert.Equal(titleWidth, Layout.Rows.LatestTitleMaxWidth(selected, captions));
            Assert.Equal(selected ? titleWidth : titleWidth + 11, (int)MathF.Floor(parts.TitleMaxWidth));
            Assert.Equal(lineWidth, Layout.Rows.LatestSecondLineMaxWidth(selected, captions));
            Assert.Equal(selected ? lineWidth : lineWidth + 11, (int)MathF.Floor(parts.SecondLineMaxWidth));
            Assert.Equal(iconSize, parts.StateIcon.Width);
            Assert.Equal(iconSize, parts.StateIcon.Height);
            Assert.Equal(new Vector2(row.Bounds.X + (selected ? 98 : 77), row.Bounds.Y + (selected ? 32.5f : 22.5f)),
                parts.TitleLeft);
            Assert.Equal(new Vector2(row.Bounds.X + (selected ? 96 : 77), row.Bounds.Y + (selected ? 62.5f : 46.5f)),
                parts.SecondLineLeft);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void LatestRowParts_ShouldStayInTheRowWithTheStateIconAndLabel(bool selected, bool captions)
        {
            var row = Layout.Rows.Resolve(300, 9, atRest: true)[selected ? 3 : 1];
            var parts = Layout.Rows.LatestParts(row, captions);
            var plain = Layout.Rows.Parts(row, captions, bookmarked: false);
            float columnFromRight = Layout.Rows.LatestColumnFromRight(selected, captions);
            int columnWidth = captions ? Layout.Rows.LatestColumnWidthCaptions : Layout.Rows.LatestColumnWidth;

            Assert.True(row.Bounds.Contains(parts.Jacket));
            Assert.True(row.Bounds.Contains(parts.StateIcon));
            Assert.True(row.Bounds.Contains(parts.StateLabelCenter.ToPoint()));
            Assert.True(parts.TitleLeft.X > parts.Jacket.Right);
            Assert.True(parts.TitleLeft.X + parts.TitleMaxWidth <= row.Bounds.Right - columnFromRight - columnWidth / 2f - 16f);
            Assert.True(parts.SecondLineLeft.X + parts.SecondLineMaxWidth <= row.Bounds.Right - columnFromRight - columnWidth / 2f - 16f);
            Assert.True(parts.StateIcon.Right < plain.LevelRight.X);
            Assert.InRange(parts.StateIcon.Center.X, row.Bounds.Right - columnFromRight - 1, row.Bounds.Right - columnFromRight + 1);
            Assert.InRange(parts.StateLabelCenter.X, row.Bounds.Right - columnFromRight - 0.01f, row.Bounds.Right - columnFromRight + 0.01f);
        }

        [Fact]
        public void LatestStateColumn_ShouldWidenAndShiftLeftWithCaptions()
        {
            var row = Layout.Rows.Resolve(300, 9, atRest: true)[3];
            var off = Layout.Rows.LatestParts(row, captions: false);
            var on = Layout.Rows.LatestParts(row, captions: true);

            Assert.Equal(6f, off.StateIcon.Center.X - on.StateIcon.Center.X);
            Assert.True(off.TitleMaxWidth > on.TitleMaxWidth);
            Assert.True(on.StateIcon.Size.X < off.StateIcon.Size.X);
            Assert.True(on.StateIcon.Bottom < on.StateLabelCenter.Y);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void LatestRowParts_Bookmarked_ShouldReserveTheRibbonColumn(bool selected, bool captions)
        {
            var row = Layout.Rows.Resolve(300, 9, atRest: true)[selected ? 3 : 1];
            var open = Layout.Rows.LatestParts(row, captions, bookmarked: false);
            var marked = Layout.Rows.LatestParts(row, captions, bookmarked: true);

            Assert.True(row.Bounds.Contains(marked.Bookmark));
            Assert.Equal(19, marked.Bookmark.Width);
            Assert.Equal(23, marked.Bookmark.Height);
            Assert.Equal(selected ? row.Bounds.Y + 32 : row.Bounds.Y + 21, marked.Bookmark.Y);
            Assert.True(marked.TitleLeft.X + marked.TitleMaxWidth < marked.Bookmark.X);
            Assert.True(marked.SecondLineLeft.X + marked.SecondLineMaxWidth < marked.Bookmark.X);
            Assert.True(marked.Bookmark.Right < marked.StateIcon.X);
            Assert.True(marked.TitleMaxWidth < open.TitleMaxWidth);
            Assert.True(marked.SecondLineMaxWidth < open.SecondLineMaxWidth);
            Assert.True(
                Layout.Rows.LatestTitleMaxWidth(selected, captions, bookmarked: true)
                < Layout.Rows.LatestTitleMaxWidth(selected, captions));
            Assert.True(
                Layout.Rows.LatestSecondLineMaxWidth(selected, captions, bookmarked: true)
                < Layout.Rows.LatestSecondLineMaxWidth(selected, captions));
        }

        [Fact]
        public void LatestRecord_Cells_ShouldSitInsideTheStripAndItsArt()
        {
            Assert.Equal(3, Layout.LatestRecord.Cells.Count);
            Assert.Equal(new[] { "SIZE", "CHARTS BY", "PUBLISHED" },
                Layout.LatestRecord.Cells.Select(cell => cell.Caption));
            var strip = Layout.LatestRecord.Strip;
            var art = new Rectangle(Layout.LatestRecord.ArtPosition, new Point(650, 130));
            Assert.True(art.Contains(strip));
            Assert.True(strip.Contains(Layout.LatestRecord.Icon));
            foreach (int captions in new[] { 0, 1 })
            {
                for (int cell = 0; cell < Layout.LatestRecord.Cells.Count; cell++)
                {
                    var entry = Layout.LatestRecord.Cells[cell];
                    var value = Layout.LatestRecord.ValueAnchor(cell, captions == 1);
                    var caption = Layout.LatestRecord.CaptionAnchor(cell);
                    Assert.InRange(value.Y, strip.Top, strip.Bottom);
                    Assert.InRange(caption.Y, strip.Top, strip.Bottom);
                    Assert.InRange(value.X - entry.MaxWidth / 2f, strip.Left, strip.Right);
                    Assert.InRange(value.X + entry.MaxWidth / 2f, strip.Left, strip.Right);
                    Assert.InRange(caption.X, strip.Left, strip.Right);
                    Assert.True(entry.MaxWidth > 0);
                }
            }
        }

        [Fact]
        public void SongBadge_ShouldSitOnTheBigPictureCornerWithItsIconInsideTheRing()
        {
            var art = new Rectangle(
                Layout.SongBadge.ArtPosition, new Point(Layout.SongBadge.ArtSize.X, Layout.SongBadge.ArtSize.Y));
            var icon = Layout.SongBadge.Icon;
            var center = Layout.SongBadge.Center;

            Assert.True(art.Contains((int)center.X, (int)center.Y));
            Assert.True(art.Contains((int)(center.X - Layout.SongBadge.RingRadius), (int)center.Y));
            Assert.True(art.Contains((int)(center.X + Layout.SongBadge.RingRadius), (int)center.Y));
            Assert.Equal(0f, Vector2.Distance(center, new Vector2(icon.Center.X, icon.Center.Y)));
            Assert.True(Vector2.Distance(center, new Vector2(icon.Left, icon.Top)) < Layout.SongBadge.RingRadius);
        }

        [Fact]
        public void ConfirmFrames_ShouldCoverTheirOldPlatesAndTheConfirmControls()
        {
            Assert.Equal(Layout.PadFooter.ConfirmBounds, Layout.ConfirmBounds(keyboardHints: false));
            Assert.Equal(Layout.KeyFooter.ConfirmBounds, Layout.ConfirmBounds(keyboardHints: true));
            Assert.Equal(Layout.PadFooter.ConfirmBounds.Location, Layout.PadFooter.ConfirmArtPosition);
            Assert.Equal(Layout.KeyFooter.ConfirmBounds.Location, Layout.KeyFooter.ConfirmArtPosition);
            Assert.True(Layout.PadFooter.ConfirmBounds.Contains(
                Layout.PadFooter.Icons.Single(icon => icon.Icon == NeonIcon.Confirm).Bounds));
            Assert.True(Layout.PadFooter.ConfirmBounds.Contains(1191, 700));
            Assert.True(Layout.KeyFooter.ConfirmBounds.Contains(Layout.KeyFooter.EnterCenter.ToPoint()));
            Assert.True(Layout.KeyFooter.ConfirmBounds.Contains(Layout.KeyFooter.SelectLeft.ToPoint()));
            Assert.InRange(Layout.ConfirmDim, 0f, 1f);
        }

        private static void AssertDisjointOnScreen(IEnumerable<Rectangle> rectangles)
        {
            var list = rectangles.ToList();
            Assert.All(list, rectangle => Assert.True(Screen.Contains(rectangle), rectangle.ToString()));
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                    Assert.False(list[i].Intersects(list[j]), $"{list[i]} overlaps {list[j]}");
        }
    }
}
