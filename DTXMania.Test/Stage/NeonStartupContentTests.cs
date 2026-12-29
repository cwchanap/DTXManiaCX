#nullable enable

using System.IO;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Startup;
using Xunit;

namespace DTXMania.Test.Stage;

/// <summary>What the CX Neon startup screen says at each step (DTXCX-88).</summary>
[Trait("Category", "Unit")]
public sealed class NeonStartupContentTests
{
    private static readonly StartupScanProgress Reading =
        default(StartupScanProgress).After(FileReport("新世界のα", "extreme.dtx", 3818));

    [Theory]
    [InlineData(StartupPhase.SystemSounds, "Loading sounds", "01", 0.1f)]
    [InlineData(StartupPhase.ConfigValidation, "Checking settings", "02", 0.2f)]
    [InlineData(StartupPhase.SongListDB, "Opening library", "03", 0.3f)]
    [InlineData(StartupPhase.SongsDB, "Loading songs", "04", 0.4f)]
    [InlineData(StartupPhase.LoadScoreCache, "Loading scores", "05", 0.5f)]
    [InlineData(StartupPhase.LoadScoreFiles, "Checking files", "06", 0.6f)]
    [InlineData(StartupPhase.EnumerateSongs, "Checking songs", "07", 0.7f)]
    [InlineData(StartupPhase.BuildSongLists, "Building playlists", "08", 0.8f)]
    [InlineData(StartupPhase.SaveSongsDB, "Saving library", "09", 0.9f)]
    [InlineData(StartupPhase.Complete, "Ready", "10", 1f)]
    public void Create_EachPhase_ShouldGiveItsStatusStepAndBar(
        StartupPhase phase, string status, string step, float bar)
    {
        var content = NeonStartupContent.Create(phase, StartupSongSource.Undecided, default);

        Assert.Equal(status, content.Status);
        Assert.Equal(step, content.StepText);
        Assert.Equal(bar, content.BarFraction);
        Assert.Equal((string.Empty, string.Empty), (content.Folder, content.File));
        Assert.Equal(string.Empty, content.Charts);
    }

    [Fact]
    public void Create_ScanBeforeItsFirstReport_ShouldSayScanningOnly()
    {
        var content = Song(StartupSongSource.Scan, default);

        Assert.Equal("Scanning songs", content.Status);
        Assert.Equal((string.Empty, string.Empty), (content.Folder, content.File));
        Assert.Equal(string.Empty, content.Charts);
    }

    [Fact]
    public void Create_WhileReadingFiles_ShouldNameFolderFileAndChartsFound()
    {
        var content = Song(StartupSongSource.Scan, Reading);

        Assert.Equal("Scanning songs", content.Status);
        Assert.Equal(("新世界のα", "extreme.dtx"), (content.Folder, content.File));
        Assert.Equal("3,818 charts", content.Charts);
    }

    [Fact]
    public void Create_OneChart_ShouldNotSayCharts()
    {
        var scan = default(StartupScanProgress).After(FileReport("Solar Veil", "bas.dtx", 1));

        Assert.Equal("1 chart", Song(StartupSongSource.Scan, scan).Charts);
    }

    [Fact]
    public void Create_WhileStoring_ShouldNameTheOperationAndKeepTheChartCount()
    {
        var storing = Reading.After(new EnumerationProgress
        {
            CurrentOperation = "Saving songs",
            ProcessedCount = 12,
            DiscoveredSongs = 5000
        });

        var content = Song(StartupSongSource.Scan, storing);

        Assert.Equal("Saving songs", content.Status);
        Assert.Equal((string.Empty, string.Empty), (content.Folder, content.File));
        Assert.Equal("3,818 charts", content.Charts);
    }

    [Fact]
    public void Create_StoringWithoutAnyFileReport_ShouldShowNoCount()
    {
        var storing = default(StartupScanProgress).After(
            new EnumerationProgress { CurrentOperation = "Matching charts", DiscoveredSongs = 5000 });

        Assert.Equal(string.Empty, Song(StartupSongSource.Scan, storing).Charts);
    }

    [Fact]
    public void Create_FromTheSavedLibrary_ShouldShowNoDetail()
    {
        var content = Song(StartupSongSource.SavedLibrary, Reading);

        Assert.Equal("Loading saved songs", content.Status);
        Assert.Equal((string.Empty, string.Empty), (content.Folder, content.File));
        Assert.Equal(string.Empty, content.Charts);
    }

    [Fact]
    public void Create_AfterTheSongStep_ShouldDropTheScanDetail()
    {
        var content = NeonStartupContent.Create(StartupPhase.BuildSongLists, StartupSongSource.Scan, Reading);

        Assert.Equal("Building playlists", content.Status);
        Assert.Equal((string.Empty, string.Empty), (content.Folder, content.File));
        Assert.Equal(string.Empty, content.Charts);
    }

    [Fact]
    public void After_FolderWithTrailingSeparatorAndFileWithPath_ShouldKeepTheNamesOnly()
    {
        var scan = default(StartupScanProgress).After(new EnumerationProgress
        {
            CurrentDirectory = Path.Combine("songs", "Solar Veil") + Path.DirectorySeparatorChar,
            CurrentFile = Path.Combine("charts", "ext.dtx"),
            DiscoveredSongs = 2
        });

        var content = Song(StartupSongSource.Scan, scan);
        Assert.Equal(("Solar Veil", "ext.dtx"), (content.Folder, content.File));
    }

    [Fact]
    public void Create_NameWithLineBreak_ShouldStayOnOneLine()
    {
        var scan = default(StartupScanProgress).After(FileReport("Solar\nVeil", "ext\r\n.dtx", 2));

        var content = Song(StartupSongSource.Scan, scan);
        Assert.Equal(("Solar Veil", "ext .dtx"), (content.Folder, content.File));
    }

    private static NeonStartupContent Song(StartupSongSource source, StartupScanProgress scan) =>
        NeonStartupContent.Create(StartupPhase.EnumerateSongs, source, scan);

    private static EnumerationProgress FileReport(string folder, string file, int charts) => new()
    {
        CurrentDirectory = Path.Combine("songs", folder),
        CurrentFile = file,
        ProcessedCount = charts,
        DiscoveredSongs = charts
    };
}
