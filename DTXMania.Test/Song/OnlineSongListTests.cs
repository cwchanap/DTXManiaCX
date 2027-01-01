using System;
using System.Linq;
using DTXMania.Game.Lib.Song.Online;
using Xunit;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class OnlineSongListTests
{
    private static string SongJson(
        string? id,
        string published = "2026-12-16",
        double bpm = 134,
        int level = 100,
        string notes = "[1,2,3,4,5,6,7,8,9,10]",
        string? charts = null) =>
        $$"""
        {
          "id": {{(id == null ? "null" : "\"" + id + "\"")}},
          "title": "Title",
          "artist": "Artist",
          "author": "approvedtx",
          "published": "{{published}}",
          "bpm": {{bpm.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
          "seconds": 242,
          "bytes": 11743232,
          "image": true,
          "preview": true,
          "charts": {{charts ?? $"[{{\"label\":\"MASTER\",\"level\":{level},\"bytes\":48213,\"notes\":{notes}}}]"}}
        }
        """;

    [Fact]
    public void TryParse_WithSongs_ShouldOrderNewestFirstAndKeepSameDayAnswerOrder()
    {
        var json = $$"""
        {"songs": [
          {{SongJson("same-day-first")}},
          {{SongJson("newest", published: "2026-12-17")}},
          {{SongJson("same-day-second")}}
        ]}
        """;

        Assert.True(OnlineSongList.TryParse(json, out var list));
        Assert.NotNull(list);
        Assert.Equal(
            new[] { "newest", "same-day-first", "same-day-second" },
            list!.Songs.Select(song => song.Id).ToArray());
    }

    [Fact]
    public void TryParse_WithDecimalBpmRawLevelsAndLanes_ShouldKeepValues()
    {
        var json = $$"""
        {"songs": [
          {{SongJson("levels", bpm: 134.5, level: 73)}},
          {{SongJson("high", level: 735, notes: "[0,1,0,2,0,3,0,4,0,5]")}}
        ]}
        """;

        Assert.True(OnlineSongList.TryParse(json, out var list));
        var first = list!.Songs.Single(song => song.Id == "levels");
        Assert.Equal(134.5, first.Bpm);
        Assert.Equal(73, first.Charts[0].Level);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, first.Charts[0].Notes.ToArray());

        var second = list.Songs.Single(song => song.Id == "high");
        Assert.Equal(735, second.Charts[0].Level);
        Assert.Equal(new[] { 0, 1, 0, 2, 0, 3, 0, 4, 0, 5 }, second.Charts[0].Notes.ToArray());
    }

    [Fact]
    public void TryParse_WithIdEndingInNewline_ShouldLeaveThatSongOut()
    {
        var json = $$"""
        {"songs": [
          {{SongJson("good")}},
          {{SongJson("song\\n")}}
        ]}
        """;

        Assert.True(OnlineSongList.TryParse(json, out var list));
        Assert.Equal(new[] { "good" }, list!.Songs.Select(song => song.Id).ToArray());
    }

    [Fact]
    public void TryParse_WithoutUsableIdOrCharts_ShouldLeaveThatSongOut()
    {
        var json = $$"""
        {"songs": [
          {{SongJson("good")}},
          {{SongJson(null)}},
          {{SongJson("")}},
          {{SongJson("Bad_Case")}},
          {{SongJson("slash/path")}},
          {{SongJson("no-charts", charts: "[]")}},
          {{SongJson("null-charts", charts: "null")}},
          {{SongJson("missing-charts", charts: "{}")}}
        ]}
        """;

        Assert.True(OnlineSongList.TryParse(json, out var list));
        Assert.Equal(new[] { "good" }, list!.Songs.Select(song => song.Id).ToArray());
    }

    [Fact]
    public void TryParse_WithEmptySongs_ShouldBeValidAndEmpty()
    {
        Assert.True(OnlineSongList.TryParse("{\"songs\": []}", out var list));
        Assert.NotNull(list);
        Assert.Empty(list!.Songs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("<html>login</html>")]
    [InlineData("{}")]
    [InlineData("{\"songs\": null}")]
    [InlineData("{\"songs\": {}}")]
    [InlineData("{\"title\": \"no songs array\"}")]
    public void TryParse_WithBrokenOrSongslessAnswer_ShouldReturnFalse(string json)
    {
        Assert.False(OnlineSongList.TryParse(json, out var list));
        Assert.Null(list);
    }
}
