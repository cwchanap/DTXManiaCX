using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>The Latest songs look (DTXCX-85): model text, fitting and row geometry.</summary>
[Trait("Category", "Unit")]
public sealed class NeonLatestLookTests
{
    private const int ChartBytes = 48213;
    private const int ChartLevel = 610;

    private static OnlineSong Online(
        string id, string title, string artist, string author, int year, int month, int day,
        long bytes = 11743232, bool hasImage = false) =>
        new(id, title, artist, author, new DateOnly(year, month, day), 134, 242, bytes, hasImage, false,
            new[] { new OnlineChart("EXTREME", ChartLevel, ChartBytes) });

    private static SongListNode Local(OnlineSong song)
    {
        var chart = new SongChart
        {
            FilePath = $"/tmp/online-{song.Id}/charts/extreme.dtx",
            FileSize = ChartBytes,
            DrumLevel = ChartLevel,
            Bpm = 134.0,
            HasDrumChart = true,
            DifficultyLevel = 3,
            DifficultyLabel = "EXTREME"
        };
        var databaseSong = new SongEntity { Title = "Local Title", Artist = "Local Artist", Charts = new List<SongChart> { chart } };
        chart.Song = databaseSong;
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = "Local Title",
            DatabaseSong = databaseSong,
            DatabaseChart = chart,
            ExistingCharts = new[] { chart }
        };
    }

    private static SongListNode Row(OnlineSong song, bool downloaded)
    {
        var roots = downloaded ? new[] { Local(song) } : Array.Empty<SongListNode>();
        var matching = LatestSongsBuilder.Match(new OnlineSongList(new[] { song }), roots);
        return Assert.Single(LatestSongsBuilder.BuildRows(matching));
    }

    private static SongListNode Filler(string title, int index, bool downloaded = false)
    {
        var song = Online($"filler-{index}", title, "Filler Artist", "filler", 2026, 12, 1);
        return Row(song, downloaded);
    }

    private static Mock<IResourceManager> ResourceMock()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string _, int size) =>
            {
                var font = new Mock<IFont>();
                font.SetupGet(f => f.Size).Returns(size);
                font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
                font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns((string text) =>
                {
                    float width = 0f;
                    foreach (char c in text)
                        width += c > 0x2E7F ? 10f : 7f;
                    return new Vector2(width, Math.Max(size, 12));
                });
                return font.Object;
            });
        return resources;
    }

    private static RowTextSnapshot[] VisibleRows(NeonListPanel panel)
    {
        var visible = GetPrivateField<IList>(panel, "_visible")!;
        var result = new List<RowTextSnapshot>();
        foreach (var item in visible)
        {
            var row = GetPrivateField<object>(item, "Item1")!;
            var node = GetPrivateField<SongListNode>(item, "Item2")!;
            var text = GetPrivateField<object>(item, "Item3")!;
            result.Add(new RowTextSnapshot(
                node,
                (bool)GetProperty(row.GetType(), "Selected")!.GetValue(row)!,
                GetPrivateField<NeonLabel?>(text, "Title"),
                GetPrivateField<NeonLabel?>(text, "SecondLine"),
                GetPrivateField<NeonLabel?>(text, "StateLabel")));
        }
        return result.ToArray();
    }

    private sealed record RowTextSnapshot(
        SongListNode Node, bool Selected, NeonLabel? Title, NeonLabel? SecondLine, NeonLabel? StateLabel);

    [Theory]
    [InlineData(true, "Local Title", "Local Artist", "ON PC")]
    [InlineData(false, "Glass Harbor", "Night Ferry", "ONLINE")]
    public void RowModel_Latest_ShouldCarryTheDateLineAndState(
        bool downloaded, string title, string artist, string state)
    {
        var song = downloaded
            ? Online("approvedtx-3", "List Title", "List Artist", "approvedtx", 2026, 12, 16)
            : Online("approvedtx-3", title, artist, "approvedtx", 2026, 12, 16);
        var node = Row(song, downloaded);

        var row = NeonRowModel.From(node, difficulty: 2);

        Assert.True(row.IsLatest);
        Assert.Equal(downloaded, row.IsDownloaded);
        Assert.Equal(title, row.Title);
        Assert.Equal(artist, row.Artist);
        Assert.Equal("2026-12-16 · " + artist, row.SecondLine);
        Assert.Equal(state, row.StateLabel);
        Assert.False(row.IsBookmarked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RowModel_Latest_BookmarkOnlyWhenDownloaded(bool downloaded)
    {
        var song = Online("approvedtx-3", "Glass Harbor", "Night Ferry", "approvedtx", 2026, 12, 16);
        var node = Row(song, downloaded);
        node.DatabaseSong!.IsBookmarked = true;

        var row = NeonRowModel.From(node, difficulty: 2);

        Assert.True(row.IsLatest);
        Assert.Equal(downloaded, row.IsDownloaded);
        Assert.Equal(downloaded, row.IsBookmarked);
    }

    [Fact]
    public void Content_LatestNotDownloaded_ShouldUseTheDownloadStripAndLeaveOutAuthorLine()
    {
        var song = Online("approvedtx-3", "Glass Harbor", "Night Ferry", "approvedtx", 2026, 12, 16);
        var node = Row(song, downloaded: false);

        var content = NeonSongSelectContent.Create(node, difficulty: 2, playSpeedPercent: 100, author: "approvedtx");

        Assert.True(content.IsLatest);
        Assert.True(content.IsNotDownloaded);
        Assert.Equal("11.2 MB", content.LatestSize);
        Assert.Equal("2026-12-16", content.LatestPublished);
        Assert.Equal("approvedtx", content.Author);
        Assert.Null(content.Record);
        Assert.False(content.IsBookmarked);
    }

    [Fact]
    public void Content_LatestDownloaded_ShouldKeepTheRecordAndBookmark()
    {
        var song = Online("approvedtx-2", "Red Line Runner", "Overpass", "jumprocks1", 2026, 12, 19);
        var node = Row(song, downloaded: true);
        node.DatabaseSong!.IsBookmarked = true;

        var content = NeonSongSelectContent.Create(node, difficulty: 2, playSpeedPercent: 100, author: "jumprocks1");

        Assert.True(content.IsLatest);
        Assert.False(content.IsNotDownloaded);
        Assert.True(content.IsBookmarked);
        Assert.NotNull(content.Record);
        Assert.Equal("2026-12-19", content.LatestPublished);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ListPanel_LatestLabels_ShouldFitShortLongAndJapaneseTitlesAndLines(bool captions)
    {
        var resources = ResourceMock();
        var fonts = NeonFontSet.TryLoad(resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!;
        var cases = new (string Title, string Artist)[]
        {
            ("Glass Harbor", "Night Ferry"),
            (new string('W', 80), new string('a', 80)),
            (new string('雨', 80), new string('灯', 80)),
            ("雨上がりの街", "灯台ミュージック")
        };

        foreach (var (title, artist) in cases)
        {
            var song = Online("approvedtx-3", title, artist, "approvedtx", 2026, 12, 16);
            var plain = Row(Online("approvedtx-4", title, artist, "approvedtx", 2026, 12, 16), downloaded: false);
            var selected = Row(song, downloaded: false);
            var filler = Enumerable.Range(0, 5)
                .Select(i => Filler($"Filler {i}", i)).ToList();
            var rows = new List<SongListNode>
            {
                filler[0], filler[1], plain, selected, filler[2], filler[3], filler[4]
            };
            var list = new SongListDisplay();
            list.ShowList(rows, 3);
            var panel = new NeonListPanel(fonts, resources.Object, list, new PreviewImagePanel());
            panel.Update(new NeonViewState(
                SongSelectionTab.LatestSongs, false, captions, false, false, "", null, null));

            var visible = VisibleRows(panel);
            foreach (var row in visible.Where(row => ReferenceEquals(row.Node, plain) || ReferenceEquals(row.Node, selected)))
            {
                Assert.NotNull(row.Title);
                Assert.NotNull(row.SecondLine);
                bool isSelected = row.Selected;
                int titleRoom = SongSelectionNeonLayout.Rows.LatestTitleMaxWidth(isSelected, captions);
                int lineRoom = SongSelectionNeonLayout.Rows.LatestSecondLineMaxWidth(isSelected, captions);
                float spacing = isSelected ? -1f : 0f;
                Assert.True(row.Title!.Value.Width(spacing) <= titleRoom + 0.01f,
                    $"'{row.Title.Value.Run.Text}' is {row.Title.Value.Width(spacing)} wide in {titleRoom}");
                Assert.True(row.SecondLine!.Value.Size.X <= lineRoom + 0.01f,
                    $"'{row.SecondLine.Value.Run.Text}' is {row.SecondLine.Value.Size.X} wide in {lineRoom}");
                Assert.False(string.IsNullOrWhiteSpace(row.Title.Value.Run.Text));
                Assert.False(string.IsNullOrWhiteSpace(row.SecondLine.Value.Run.Text));

                if (title.Length > 60)
                {
                    Assert.True(row.Title.Value.Run.Text.Length < title.Length
                        || row.Title.Value.Run.Scale.X < 0.99f,
                        "A long title must narrow or be cut to fit");
                    Assert.True(row.SecondLine.Value.Run.Text.Length < artist.Length
                        || row.SecondLine.Value.Run.Scale.X < 0.99f,
                        "A long date and artist line must narrow or be cut to fit");
                }
                else if (title == "Glass Harbor")
                {
                    Assert.Equal(title, row.Title.Value.Run.Text);
                    Assert.Equal("2026-12-16 · " + artist, row.SecondLine.Value.Run.Text);
                }

                if (captions)
                {
                    Assert.NotNull(row.StateLabel);
                    Assert.True(row.StateLabel!.Value.Size.X <= SongSelectionNeonLayout.Rows.LatestColumnWidthCaptions);
                }
                else
                {
                    Assert.Null(row.StateLabel);
                }
            }
        }
    }

    [Fact]
    public void LatestRecordLabels_ShouldFitTheirCells()
    {
        var resources = ResourceMock();
        var fonts = NeonFontSet.TryLoad(resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!;
        var cells = SongSelectionNeonLayout.LatestRecord.Cells;
        string longAuthor = new string('W', 80);
        string japaneseAuthor = new string('作', 80);
        float authorScale = SongSelectionNeonLayout.LatestRecord.AuthorScale;

        foreach (string author in new[] { "approvedtx", longAuthor, japaneseAuthor })
        {
            var label = fonts.Label(NeonFace.Bold18, author, cells[1].MaxWidth, scale: authorScale);
            Assert.NotNull(label);
            Assert.True(label!.Value.Size.X <= cells[1].MaxWidth + 0.01f);
            Assert.False(string.IsNullOrWhiteSpace(label.Value.Run.Text));
        }
        float valueScale = SongSelectionNeonLayout.LatestRecord.ValueScale;
        var date = fonts.Label(
            NeonFace.Oxanium23, "2026-12-16", cells[2].MaxWidth, scale: valueScale);
        Assert.NotNull(date);
        Assert.True(date!.Value.Size.X <= cells[2].MaxWidth + 0.01f);

        var (number, unit) = LatestSongsText.SplitSize(LatestSongsText.FormatSize(11743232));
        var unitLabel = fonts.Label(
            NeonFace.Bold15, unit, cells[0].MaxWidth, scale: SongSelectionNeonLayout.LatestRecord.UnitScale);
        int unitWidth = (int)MathF.Ceiling(unitLabel?.Size.X ?? 0f);
        var numberLabel = fonts.Label(
            NeonFace.Oxanium23, number, cells[0].MaxWidth - unitWidth - 3, scale: valueScale);
        Assert.NotNull(numberLabel);
        Assert.True(unitWidth + 3 + numberLabel!.Value.Size.X <= cells[0].MaxWidth + 0.01f);

        foreach (var cell in cells)
        {
            var caption = fonts.Label(
                NeonFace.Caps14, cell.Caption, scale: SongSelectionNeonLayout.LatestRecord.CaptionScale);
            Assert.NotNull(caption);
            Assert.True(caption!.Value.Size.X <= cell.MaxWidth + 0.01f);
        }
    }

    private static readonly ConcurrentDictionary<string, SpriteFont> BakedFonts = new();

    private static NeonFontSet RealFonts()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) => new ManagedFont(
                BakedFonts.GetOrAdd(
                    ManagedFont.GetBestSpriteFontAssetName(family, size, FontStyle.Regular).assetName,
                    name => SpriteFontXnb.ReadSpriteFont(
                        Path.Combine(AppContext.BaseDirectory, "Content", name + ".xnb"))),
                family, size));
        return NeonFontSet.TryLoad(resources.Object, null, Enum.GetValues<NeonFace>(), "song select")!;
    }

    /// <summary>Rendered ink bounds of a slanted label at its anchor, as the Neon canvas draws it.</summary>
    private static Rectangle SlantedInk(NeonLabel label, Vector2 anchor, NeonAlign align)
    {
        var ink = NeonText.InkBounds(label);
        var topLeft = label.TopLeft(anchor, align);
        float tan = MathF.Tan(MathF.PI / 180f * NeonText.SlantDegrees);
        float middle = anchor.Y - topLeft.Y;
        float left = topLeft.X + ink.Left + tan * (middle - ink.Bottom);
        float right = topLeft.X + ink.Right + tan * (middle - ink.Top);
        int l = (int)MathF.Floor(left);
        int t = (int)MathF.Floor(topLeft.Y + ink.Top);
        return new Rectangle(
            l, t,
            (int)MathF.Ceiling(right) - l,
            (int)MathF.Ceiling(topLeft.Y + ink.Bottom) - t);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LatestRecordTypography_ShouldMatchTheMockupInkBounds(bool captions)
    {
        var fonts = RealFonts();
        var cells = SongSelectionNeonLayout.LatestRecord.Cells;
        float valueScale = captions ? SongSelectionNeonLayout.LatestRecord.ValueHintsScale : SongSelectionNeonLayout.LatestRecord.ValueScale;
        float authorScale = captions ? SongSelectionNeonLayout.LatestRecord.AuthorHintsScale : SongSelectionNeonLayout.LatestRecord.AuthorScale;

        var date = fonts.Label(
            NeonFace.Oxanium23, "2026-12-16", cells[2].MaxWidth, scale: valueScale)!.Value;
        var dateBox = SlantedInk(date, SongSelectionNeonLayout.LatestRecord.ValueAnchor(2, captions), NeonAlign.Center);
        var dateReference = captions
            ? new Rectangle(508, 590, 118, 16)
            : new Rectangle(502, 598, 129, 18);
        Assert.InRange(dateBox.Left, dateReference.Left - 3, dateReference.Left + 3);
        Assert.InRange(dateBox.Right, dateReference.Right - 3, dateReference.Right + 3);
        Assert.InRange(dateBox.Top, dateReference.Top - 3, dateReference.Top + 3);
        Assert.InRange(dateBox.Bottom, dateReference.Bottom - 3, dateReference.Bottom + 3);

        var number = fonts.Label(
            NeonFace.Oxanium23, "11.2", cells[0].MaxWidth, scale: valueScale)!.Value;
        var unit = fonts.Label(
            NeonFace.Bold15, "MB", cells[0].MaxWidth, scale: SongSelectionNeonLayout.LatestRecord.UnitScale)!.Value;
        float gap = 3f;
        float left = cells[0].ValueCenterX - (number.Size.X + gap + unit.Size.X) / 2f;
        var rowY = SongSelectionNeonLayout.LatestRecord.ValueAnchor(0, captions).Y;
        var numberBox = SlantedInk(number, new Vector2(left, rowY), NeonAlign.Left);
        var unitBox = SlantedInk(
            unit,
            new Vector2(left + number.Size.X + gap, rowY + SongSelectionNeonLayout.LatestRecord.UnitOffsetY),
            NeonAlign.Left);
        var sizeBox = Rectangle.Union(numberBox, unitBox);
        var numberReference = captions ? new Rectangle(173, 590, 43, 16) : new Rectangle(168, 598, 47, 18);
        var unitReference = captions ? new Rectangle(219, 596, 21, 10) : new Rectangle(218, 606, 21, 10);
        var sizeReference = captions ? new Rectangle(173, 590, 67, 16) : new Rectangle(168, 598, 72, 18);
        Assert.InRange(numberBox.Width, numberReference.Width - 3, numberReference.Width + 3);
        Assert.InRange(numberBox.Top, numberReference.Top - 3, numberReference.Top + 3);
        Assert.InRange(numberBox.Bottom, numberReference.Bottom - 3, numberReference.Bottom + 3);
        Assert.InRange(unitBox.Width, unitReference.Width - 3, unitReference.Width + 3);
        Assert.InRange(unitBox.Top, unitReference.Top - 3, unitReference.Top + 3);
        Assert.InRange(unitBox.Bottom, unitReference.Bottom - 3, unitReference.Bottom + 3);
        Assert.InRange(sizeBox.Width, sizeReference.Width - 3, sizeReference.Width + 3);
        Assert.InRange(sizeBox.Left + sizeBox.Width / 2f, cells[0].ValueCenterX - 3, cells[0].ValueCenterX + 3);

        var author = fonts.Label(
            NeonFace.Bold18, "approvedtx", cells[1].MaxWidth, scale: authorScale)!.Value;
        var authorBox = SlantedInk(author, SongSelectionNeonLayout.LatestRecord.AuthorAnchor(captions), NeonAlign.Center);
        // Full ink bounds of the Kanit faces at the mockup's CSS size (22 px, 20 px with hints,
        // plus the mockup's 0.2 px letter spacing); the pixel-capture reference trims the
        // antialiased edge by about 2 px.
        var authorReference = captions
            ? new Rectangle(320, 593, 112, 18)
            : new Rectangle(311, 600, 123, 20);
        Assert.InRange(authorBox.Width, authorReference.Width - 3, authorReference.Width + 3);
        Assert.InRange(authorBox.Height, authorReference.Height - 3, authorReference.Height + 3);
        Assert.InRange(authorBox.Top, authorReference.Top - 3, authorReference.Top + 3);
        Assert.InRange(authorBox.Bottom, authorReference.Bottom - 3, authorReference.Bottom + 3);
        Assert.InRange(authorBox.Left + authorBox.Width / 2f, cells[1].ValueCenterX - 3, cells[1].ValueCenterX + 3);

        if (!captions)
            return;

        int[] captionWidths = { 24, 62, 62 };
        for (int i = 0; i < cells.Count; i++)
        {
            var caption = fonts.Label(
                NeonFace.Caps14, cells[i].Caption, scale: SongSelectionNeonLayout.LatestRecord.CaptionScale)!.Value;
            var box = SlantedInk(caption, SongSelectionNeonLayout.LatestRecord.CaptionAnchor(i), NeonAlign.Center);
            Assert.InRange(box.Width, captionWidths[i] - 3, captionWidths[i] + 3);
            Assert.InRange(box.Height, 10 - 3, 10 + 3);
            Assert.InRange(box.Top, 621 - 3, 621 + 3);
            Assert.InRange(box.Left + box.Width / 2f, cells[i].CaptionCenterX - 3, cells[i].CaptionCenterX + 3);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NxLatest_StateIconShouldSitBetweenPictureAndTitle(bool selected)
    {
        var bounds = selected ? new Rectangle(665, 269, 510, 48) : new Rectangle(673, 209, 510, 48);
        int pictureLeft = bounds.X + (selected ? 7 : 31);
        int pictureRight = pictureLeft + SongSelectionUILayout.SongBars.PreviewImageSize;
        var icon = SongSelectionUILayout.SongBars.Latest.StateIcon(bounds, selected);
        int titleLeft = SongSelectionUILayout.SongBars.Latest.TitleLeft(bounds, selected);

        Assert.Equal(new Rectangle(pictureRight + 2, bounds.Y + (selected ? 11 : 13), 26, 26), icon);
        Assert.Equal(pictureRight + 2, icon.X);
        Assert.Equal(SongSelectionUILayout.SongBars.Latest.TitleOffsetX(selected), titleLeft - bounds.X);
        Assert.Equal((selected ? 55 : 78) + 29, SongSelectionUILayout.SongBars.Latest.TitleOffsetX(selected));
        Assert.True(icon.Right < titleLeft);
        Assert.True(bounds.Contains(icon));
    }

    [Theory]
    [InlineData(true, "Glass Harbor", 12 * 12f)]
    [InlineData(true, "80 chars", 80 * 11f)]
    [InlineData(true, "Japanese", 30 * 20f)]
    [InlineData(false, "Glass Harbor", 12 * 12f)]
    [InlineData(false, "80 chars", 80 * 11f)]
    [InlineData(false, "Japanese", 30 * 20f)]
    public void NxLatest_TitleShouldFitTheScreenAfterItsShift(bool selected, string kind, float nativeWidth)
    {
        var bounds = selected ? new Rectangle(665, 269, 510, 48) : new Rectangle(673, 209, 510, 48);
        int titleLeft = SongSelectionUILayout.SongBars.Latest.TitleLeft(bounds, selected);
        float budget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(titleLeft);
        float scale = SongListDisplay.ResolveBasicTitleCompressX(nativeWidth, 1f, titleLeft);

        Assert.True(budget > 0f);
        Assert.True(nativeWidth * scale <= budget + 0.01f, $"{kind}: {nativeWidth * scale} > {budget}");
        Assert.InRange(scale, 0.01f, 1f);
        if (kind == "Glass Harbor")
            Assert.Equal(1f, scale);
        else
            Assert.True(scale < 1f, $"{kind} should be squeezed to fit");
    }

    [Fact]
    public void NxLatest_TitleShiftShouldNarrowTheBudgetByTheShift()
    {
        var bounds = new Rectangle(665, 269, 510, 48);
        int oldLeft = bounds.X + SongSelectionUILayout.SongBars.SelectedBarTitleOffsetX;
        int newLeft = SongSelectionUILayout.SongBars.Latest.TitleLeft(bounds, selected: true);

        Assert.Equal(29f, newLeft - oldLeft);
        Assert.Equal(
            SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(oldLeft) - 29f,
            SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(newLeft),
            3);
    }

    [Fact]
    public void NxLatest_CommentBandText_ShouldFitTheBandForShortLongAndJapaneseAuthors()
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns((string text) =>
            new Vector2(text.Sum(c => c > 0x2E7F ? 12f : 8f), 16f));

        string download = LatestSongsText.DownloadLine(11743232);
        Assert.Equal(download, TextHelper.TruncateToWidth(
            download, SongSelectionUILayout.CommentBar.CommentTextMaxWidth, font.Object));

        foreach (string author in new[]
                 {
                     "approvedtx",
                     new string('W', 80),
                     new string('作', 80)
                 })
        {
            string line = LatestSongsText.AuthorDateLine(author, new DateOnly(2026, 12, 16));
            string shown = TextHelper.TruncateToWidth(
                line, SongSelectionUILayout.CommentBar.CommentTextMaxWidth, font.Object);
            float width = font.Object.MeasureString(shown).X * SongSelectionUILayout.CommentBar.FontScale;
            Assert.True(width <= SongSelectionUILayout.CommentBar.CommentTextMaxWidth + 0.01f);
            if (author.Length > 20)
                Assert.EndsWith("...", shown);
        }

        foreach (string artist in new[] { "Night Ferry", new string('W', 80), new string('灯', 80) })
        {
            float maxWidth = SongSelectionUILayout.SongBars.ArtistNameAbsoluteRightEdge;
            string shown = TextHelper.TruncateToWidth(artist, maxWidth, font.Object);
            Assert.True(font.Object.MeasureString(shown).X <= maxWidth + 0.01f);
        }
    }

    [Theory]
    [InlineData("Night Ferry")]
    [InlineData("80 chars")]
    [InlineData("Japanese")]
    public void NxLatest_ArtistAndDownloadLine_ShouldNotOverlap(string kind)
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns((string text) =>
        {
            float width = 0f;
            foreach (char c in text)
                width += c > 0x2E7F ? 12f : 8f;
            return new Vector2(width, 16f);
        });
        string artist = kind switch
        {
            "80 chars" => new string('W', 80),
            "Japanese" => new string('灯', 80),
            _ => "Night Ferry"
        };
        const float scale = 1f;
        string download = LatestSongsText.DownloadLine(11743232);
        float downloadWidth = font.Object.MeasureString(download).X * scale;
        var downloadBounds = SongSelectionUILayout.SongBars.Latest.DownloadLineBounds(downloadWidth);
        float artistBudget = SongSelectionUILayout.SongBars.Latest.ArtistMaxWidth(downloadWidth);
        string shownArtist = TextHelper.TruncateToWidth(artist, artistBudget / scale, font.Object)!;
        float artistWidth = font.Object.MeasureString(shownArtist).X * scale;
        var artistBounds = SongSelectionUILayout.SongBars.Latest.ArtistBounds(artistWidth);
        var artistPosition = SongListDisplay.ResolveArtistNamePosition(artistWidth, SkinTheme.Empty);

        Assert.True(artistWidth <= artistBudget + 0.001f);
        Assert.True(downloadBounds.Right + SongSelectionUILayout.SongBars.Latest.CommentBandGap
            <= artistBounds.Left + 0.001f,
            $"{kind}: artist '{shownArtist}' starts at {artistBounds.Left}, download ends at {downloadBounds.Right}");
        Assert.Equal(artistBounds.Left, artistPosition.X);
        Assert.Equal(artistBounds.Right, artistPosition.X + artistWidth, 3);
        Assert.True(artistBounds.Right <= SongSelectionUILayout.SongBars.ArtistNameAbsoluteRightEdge + 0.001f);
        Assert.Equal(SongListDisplay.ResolveArtistNamePosition(0f, SkinTheme.Empty).Y, artistPosition.Y);
        if (kind != "Night Ferry")
            Assert.EndsWith("...", shownArtist);
    }

    [Fact]
    public void NxFooter_SevenNamesAndPlaybackCaption_ShouldFitTheFooterBand()
    {
        var tabs = SongSelectionTabs.AllTabs;
        Assert.Equal(7, tabs.Length);
        float labelWidth(string label) => label.Length * 8f;
        float endX = SongSelectionStage.MeasureTabStripEndX(
            tabs, SongSelectionUILayout.Tabs.X, labelWidth, iconStrip: false);
        var strip = new Vector2(SongSelectionUILayout.Tabs.X, SongSelectionUILayout.Tabs.Y);
        var caption = SongSelectionStage.ResolvePlaybackProfilePosition(strip, endX);

        Assert.True(endX > strip.X);
        Assert.True(caption.X >= endX);
        Assert.True(caption.X + SongSelectionUILayout.UILabels.PlaybackProfile.Width <= 1280f);
        // The strip starts clear of the left edge and each label fits before the next.
        float cursor = strip.X;
        foreach (SongSelectionTab tab in tabs)
        {
            cursor += labelWidth(tab.DisplayLabel());
            Assert.True(cursor < caption.X);
            cursor += SongSelectionUILayout.Tabs.Spacing;
        }
        float iconEnd = SongSelectionStage.MeasureTabStripEndX(tabs, strip.X, _ => 0f, iconStrip: true);
        Assert.True(iconEnd < caption.X);
        Assert.Equal(
            strip.X + tabs.Length * SongSelectionUILayout.Tabs.IconPitch - SongSelectionUILayout.Tabs.Spacing,
            iconEnd);
    }
}
