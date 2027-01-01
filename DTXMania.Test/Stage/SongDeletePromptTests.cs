using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>
/// The delete prompt's pure texts (DTXCX-96 spec section 5): which face the name
/// line takes, how it is cut so both names show, the line about what goes by the
/// plan's reason with singular and plural counts, and the row geometry that keeps
/// every line on its row whichever face it takes.
/// </summary>
[Trait("Category", "Unit")]
public class SongDeletePromptTests
{
    /// <summary>
    /// A per-character font mock: each char is <paramref name="charWidth"/> px wide,
    /// <paramref name="lineSpacing"/> px tall, and covers exactly the characters
    /// <paramref name="covers"/> accepts (default: everything).
    /// </summary>
    private static Mock<IFont> Font(
        float charWidth,
        Func<char, bool>? covers = null,
        float lineSpacing = 14f)
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns<string>(s => new Vector2(s.Length * charWidth, lineSpacing));
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
            .Returns((char c) => covers?.Invoke(c) ?? true);
        font.Setup(f => f.LineSpacing).Returns(lineSpacing);
        return font;
    }

    /// <summary>A display face like Orbitron: ASCII only, the CJK serif takes the rest.</summary>
    private static Mock<IFont> LatinFont(float charWidth = 8f) =>
        Font(charWidth, c => c <= 127);

    private static SongDeletionPlan Plan(SongDeletionReason reason, int charts, int files, long bytes = 0) =>
        new()
        {
            Folder = reason == SongDeletionReason.WholeFolder ? "/songs/x" : null,
            Reason = reason,
            ChartCount = charts,
            FileCount = files,
            SizeBytes = bytes,
        };

    // ---------- The name line picks the face ----------

    [Fact]
    public void ALatinName_UsesThePromptFont_AndFitsItIsUnchanged()
    {
        var prompt = LatinFont();
        var serif = Font(8f);

        var face = SongDeletePrompt.NameLineFont("Neon Drums", "The Band", prompt.Object, serif.Object);

        Assert.Same(prompt.Object, face);
        Assert.Equal(
            "Neon Drums  /  The Band",
            SongDeletePrompt.NameLine("Neon Drums", "The Band", ConfirmPrompt.TextWidth, prompt.Object, serif.Object));
    }

    [Fact]
    public void AJapaneseName_UsesTheSerifFont()
    {
        var prompt = LatinFont();
        var serif = Font(8f);

        var face = SongDeletePrompt.NameLineFont("太鼓の達人", "和バンド", prompt.Object, serif.Object);

        Assert.Same(serif.Object, face);
    }

    [Fact]
    public void AMixedName_UsesTheSerifFont()
    {
        var prompt = LatinFont();
        var serif = Font(8f);

        var face = SongDeletePrompt.NameLineFont("太鼓 MIX", "DJ", prompt.Object, serif.Object);

        Assert.Same(serif.Object, face);
    }

    // ---------- The name line is cut so it fits and both names show ----------

    [Fact]
    public void An80CharacterTitleWithAn80CharacterArtist_FitsAndBothShow()
    {
        var prompt = LatinFont();
        var title = new string('t', 80);
        var artist = new string('a', 80);

        var line = SongDeletePrompt.NameLine(
            title, artist, ConfirmPrompt.TextWidth, prompt.Object, null);

        // The line fits the box and both names show, each cut with "...": the
        // title keeps a prefix, the artist keeps a prefix and the cut mark.
        Assert.True(prompt.Object.MeasureString(line).X <= ConfirmPrompt.TextWidth);
        Assert.Contains(SongDeletePrompt.NameSeparator, line);
        Assert.StartsWith("ttt", line);
        Assert.EndsWith("aaa...", line);
        Assert.DoesNotContain(title, line);
        Assert.DoesNotContain(artist, line);
    }

    [Fact]
    public void ALongArtist_BesideAShortTitle_UsesTheRoomTheTitleDoesNotNeed()
    {
        var prompt = LatinFont();
        var title = "Short";
        var artist = new string('a', 80);

        var line = SongDeletePrompt.NameLine(
            title, artist, ConfirmPrompt.TextWidth, prompt.Object, null);

        // 80 chars at 8 px = 640 px alone: the artist is still cut, but it gets the
        // room the 5-char title does not need (51 chars plus the cut mark), not just half.
        Assert.Equal(
            title + SongDeletePrompt.NameSeparator + new string('a', 51) + SongDeletePrompt.CutMark,
            line);
        Assert.True(prompt.Object.MeasureString(line).X <= ConfirmPrompt.TextWidth);
    }

    [Fact]
    public void An80CharacterTitleWithAShortArtist_FitsAndShowsTheWholeArtist()
    {
        var prompt = LatinFont();
        var title = new string('t', 80);
        var artist = "DJ";

        var line = SongDeletePrompt.NameLine(
            title, artist, ConfirmPrompt.TextWidth, prompt.Object, null);

        // The artist is cut to at most half first, so a short artist never shrinks
        // the title: it shows whole after the separator and the title keeps far more
        // than its equal-half share (29 chars at 8 px).
        Assert.True(prompt.Object.MeasureString(line).X <= ConfirmPrompt.TextWidth);
        Assert.EndsWith(SongDeletePrompt.NameSeparator + artist, line);
        Assert.StartsWith(new string('t', 30), line);
    }

    // ---------- Line 2 by reason, singular and plural ----------

    [Theory]
    [InlineData((int)SongDeletionReason.WholeFolder, 4, 8, 18140360,
        "Deletes its folder: 4 charts, 8 files, 17.3 MB.")]
    [InlineData((int)SongDeletionReason.WholeFolder, 1, 2, 1048576,
        "Deletes its folder: 1 chart, 2 files, 1.0 MB.")]
    [InlineData((int)SongDeletionReason.FolderHasOtherCharts, 4, 4, 0,
        "Deletes 4 chart files. The folder stays: it has other charts.")]
    [InlineData((int)SongDeletionReason.FolderHasOtherCharts, 1, 1, 0,
        "Deletes 1 chart file. The folder stays: it has other charts.")]
    [InlineData((int)SongDeletionReason.FolderStays, 4, 4, 0,
        "Deletes 4 chart files. The folder stays.")]
    [InlineData((int)SongDeletionReason.FolderStays, 1, 1, 0,
        "Deletes 1 chart file. The folder stays.")]
    public void DetailLine_PicksTheTextOfTheReason_WithSingularAndPluralCounts(
        int reason, int charts, int files, long bytes, string expected)
    {
        Assert.Equal(expected, SongDeletePrompt.DetailLine(Plan((SongDeletionReason)reason, charts, files, bytes)));
    }

    // ---------- The whole message ----------

    [Fact]
    public void Message_JoinsTheNameLineTheReasonLineAndTheUndoLine()
    {
        var prompt = LatinFont();
        var message = SongDeletePrompt.Message(
            "Song", "Artist", Plan(SongDeletionReason.FolderStays, 2, 2), prompt.Object, null);

        Assert.Equal(
            "Song  /  Artist\nDeletes 2 chart files. The folder stays.\nThis can't be undone.",
            message);
    }

    [Fact]
    public void Message_WithoutFonts_StillComposesTheRawLines()
    {
        var message = SongDeletePrompt.Message(
            "曲", "歌手", Plan(SongDeletionReason.WholeFolder, 1, 1, 0), null, null);

        Assert.Equal(
            $"曲  /  歌手\nDeletes its folder: 1 chart, 1 file, 0.0 MB.\n{SongDeletePrompt.UndoLine}",
            message);
    }

    [Fact]
    public void RefreshFailedText_DoesNotClaimTheListIsCurrent()
    {
        Assert.DoesNotContain(SongDeletePrompt.ListShowsWhatIsLeft, SongDeletePrompt.RefreshFailedText);
    }
}
