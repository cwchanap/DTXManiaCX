using System;
using DTXMania.Game.Lib.Song;
using Xunit;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class LatestSongsTextTests
{
    [Theory]
    [InlineData(0L, "0.0 MB")]
    [InlineData(943718L, "0.9 MB")]
    [InlineData(11743232L, "11.2 MB")]
    [InlineData(125829120L, "120 MB")]
    [InlineData(1258291200L, "1200 MB")]
    public void FormatSize_ShouldShowDecimalSizesAndWholeLargeSizes(long bytes, string expected)
    {
        Assert.Equal(expected, LatestSongsText.FormatSize(bytes));
    }

    [Fact]
    public void FormatPublished_ShouldUseIsoDate()
    {
        Assert.Equal("2026-12-16", LatestSongsText.FormatPublished(new DateOnly(2026, 12, 16)));
    }

    [Fact]
    public void RowSecondLine_ShouldJoinDateAndArtist()
    {
        var date = new DateOnly(2026, 12, 20);

        Assert.Equal("2026-12-20 · Lumen Row", LatestSongsText.RowSecondLine(date, "Lumen Row"));
        Assert.Equal("2026-12-20 · 雨上がりの街", LatestSongsText.RowSecondLine(date, "雨上がりの街"));
        Assert.Equal("2026-12-20", LatestSongsText.RowSecondLine(date, ""));
        Assert.Equal("2026-12-20", LatestSongsText.RowSecondLine(date, null));
    }

    [Fact]
    public void RowSecondLine_WithEightyCharacterArtist_ShouldKeepTheWholeLineForThePanelToFit()
    {
        string artist = new string('a', 80);

        string line = LatestSongsText.RowSecondLine(new DateOnly(2026, 12, 20), artist);

        Assert.StartsWith("2026-12-20 · ", line);
        Assert.Contains(artist, line);
    }

    [Fact]
    public void DownloadLine_ShouldNameTheSize()
    {
        Assert.Equal("Download 11.2 MB", LatestSongsText.DownloadLine(11743232L));
        Assert.Equal("Download 0.9 MB", LatestSongsText.DownloadLine(943718L));
        Assert.Equal("Download 120 MB", LatestSongsText.DownloadLine(125829120L));
    }

    [Fact]
    public void AuthorDateLine_ShouldNameTheAuthorAndDate()
    {
        var date = new DateOnly(2026, 12, 16);

        Assert.Equal("approvedtx, 2026-12-16", LatestSongsText.AuthorDateLine("approvedtx", date));
        Assert.Equal("2026-12-16", LatestSongsText.AuthorDateLine("", date));
        Assert.Equal("2026-12-16", LatestSongsText.AuthorDateLine(null, date));
    }

    [Fact]
    public void StateLabel_ShouldSayOnPcOrOnline()
    {
        Assert.Equal("ON PC", LatestSongsText.StateLabel(downloaded: true));
        Assert.Equal("ONLINE", LatestSongsText.StateLabel(downloaded: false));
    }

    [Theory]
    [InlineData("11.2 MB", "11.2", "MB")]
    [InlineData("120 MB", "120", "MB")]
    [InlineData("0.9 MB", "0.9", "MB")]
    [InlineData("11.2", "11.2", "")]
    public void SplitSize_ShouldSeparateTheNumberAndUnit(string text, string value, string unit)
    {
        Assert.Equal((value, unit), LatestSongsText.SplitSize(text));
    }
}
