using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song;

/// <summary>
/// What belongs to a song when it is deleted, and the removal itself
/// (DTXCX-96 spec section 2). Every rule runs on real temp folders.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongDeletionTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "DTXManiaCX_Tests", "SongDeletionTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, true);
        }
        catch
        {
            // Best-effort cleanup for temp test assets.
        }
    }

    // ---------- Whole folder: counts and size match the disk ----------

    [Fact]
    public async Task OneChartWithExtraFiles_ShouldDeleteTheWholeFolderWithMatchingCounts()
    {
        var folder = Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));
        Write(P("Song", "jacket.png"));

        var plan = Deletion().CreatePlan(Song(P("Song", "song.dtx")));

        Assert.NotNull(plan);
        Assert.True(plan!.DeletesWholeFolder);
        Assert.Equal(SongDeletionReason.WholeFolder, plan.Reason);
        Assert.Equal(folder, plan.Folder);
        Assert.Equal(1, plan.ChartCount);
        Assert.Equal(3, plan.FileCount);
        Assert.Equal(DiskSize(folder), plan.SizeBytes);

        var result = await Deletion().ExecuteAsync(Song(P("Song", "song.dtx")), plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task FourCharts_ShouldDeleteTheWholeFolderAndCountEveryChart()
    {
        var folder = Dir("Song");
        foreach (var name in new[] { "bas.dtx", "adv.dtx", "ext.dtx", "mas.dtx" })
            WriteDtx(P("Song", name));
        Write(P("Song", "drums.wav"));

        var song = Song(P("Song", "bas.dtx"), P("Song", "adv.dtx"), P("Song", "ext.dtx"), P("Song", "mas.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.Equal(4, plan!.ChartCount);
        Assert.Equal(5, plan.FileCount);
        Assert.Equal(DiskSize(folder), plan.SizeBytes);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task SetDefWithChartsBesideAndInSubfolder_ShouldDeleteTheWholePackAndCountTheDisk()
    {
        var pack = Dir("Pack");
        Write(P("Pack", "set.def"), """
            #TITLE: Pack Song
            #L1FILE chart1.dtx
            #L2FILE Sub/chart2.dtx
            """);
        WriteDtx(P("Pack", "chart1.dtx"));
        Write(P("Pack", "audio.wav"));
        WriteDtx(P("Pack", "Sub", "chart2.dtx"));
        Write(P("Pack", "Sub", "drum.wav"));

        var song = Song(P("Pack", "Sub", "chart2.dtx"), P("Pack", "chart1.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.True(plan!.DeletesWholeFolder);
        Assert.Equal(pack, plan.Folder);
        Assert.Equal(2, plan.ChartCount);
        Assert.Equal(5, plan.FileCount);
        Assert.Equal(DiskSize(pack), plan.SizeBytes);
        // Other files first, then the set.def, then the chart files.
        Assert.Equal(new[]
        {
            P("Pack", "Sub", "drum.wav"),
            P("Pack", "audio.wav"),
            P("Pack", "set.def"),
            P("Pack", "Sub", "chart2.dtx"),
            P("Pack", "chart1.dtx"),
        }, plan.Files);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(Directory.Exists(pack));
    }

    // ---------- Only the charts: the folder stays ----------

    [Fact]
    public async Task MissingChartWithAReplacementFolder_ShouldDeleteOnlyTheStaleChartPath()
    {
        var folder = Dir("Solo");
        Write(P("Solo", "notes.txt"), "unrelated");
        var song = Song(P("Solo", "a.dtx")); // already missing when Delete opens

        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(SongDeletionReason.FolderStays, plan.Reason);
        Assert.Equal(new[] { P("Solo", "a.dtx") }, plan.Files);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.True(Directory.Exists(folder));
        Assert.True(File.Exists(P("Solo", "notes.txt")));
    }

    [Fact]
    public void ReplacementChartWithADifferentSize_ShouldNotOfferDeletion()
    {
        Dir("Solo");
        var chart = P("Solo", "basic.dtx");
        Write(chart, "first version of the chart");
        var song = Song(chart);

        Write(chart, "a different replacement chart with more bytes");

        Assert.Null(Deletion().CreatePlan(song, out bool rescanNeeded));
        Assert.True(rescanNeeded);
        Assert.True(File.Exists(chart));
    }

    [Fact]
    public void ReplacementChartWithTheSameSizeAndADifferentWriteTime_ShouldNotOfferDeletion()
    {
        Dir("Solo");
        var chart = P("Solo", "basic.dtx");
        Write(chart, "first");
        var song = Song(chart);

        Write(chart, "other");
        File.SetLastWriteTime(chart, File.GetLastWriteTime(chart).AddMinutes(1));

        Assert.Null(Deletion().CreatePlan(song));
        Assert.True(File.Exists(chart));
    }

    [Fact]
    public void ReplacementChartInASharedFolder_ShouldNotOfferChartOnlyDeletion()
    {
        Dir("Mix");
        var chart = P("Mix", "basic.dtx");
        Write(chart, "first version of the chart");
        WriteDtx(P("Mix", "other.dtx"), "Other");
        var song = Song(chart);

        Write(chart, "a different replacement chart with more bytes");

        Assert.Null(Deletion().CreatePlan(song));
        Assert.True(File.Exists(chart));
        Assert.True(File.Exists(P("Mix", "other.dtx")));
    }

    [Fact]
    public void DirectoryAtTheChartPath_ShouldNotOfferDeletion()
    {
        Dir("Solo");
        var chart = P("Solo", "basic.dtx");
        WriteDtx(chart);
        var song = Song(chart);

        File.Delete(chart);
        Directory.CreateDirectory(chart);

        Assert.Null(Deletion().CreatePlan(song));
        Assert.True(Directory.Exists(chart));
    }

    [Fact]
    public void ChartWithoutAScannedFingerprint_ShouldNotOfferDeletion()
    {
        Dir("Solo");
        var chart = P("Solo", "basic.dtx");
        WriteDtx(chart);
        var song = Song(chart);
        song.DatabaseSong!.Charts.First().FileSize = 0;

        Assert.Null(Deletion().CreatePlan(song));
        Assert.True(File.Exists(chart));
    }

    [Fact]
    public async Task TwoSongsInOneFolder_ShouldDeleteOnlyTheChartsOfOne()
    {
        Dir("Both");
        WriteDtx(P("Both", "a.dtx"));
        WriteDtx(P("Both", "b.dtx"));
        Write(P("Both", "shared.wav"));

        var songA = Song(P("Both", "a.dtx"));
        var plan = Deletion().CreatePlan(songA);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(SongDeletionReason.FolderHasOtherCharts, plan.Reason);
        Assert.Equal(new[] { P("Both", "a.dtx") }, plan.Files);

        var result = await Deletion().ExecuteAsync(songA, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Both", "a.dtx")));
        Assert.True(File.Exists(P("Both", "b.dtx")));
        Assert.True(File.Exists(P("Both", "shared.wav")));
        Assert.True(Directory.Exists(P("Both")));
    }

    [Fact]
    public async Task AnotherSongInASubfolder_ShouldKeepTheFolderAndTheSubfolder()
    {
        Dir("Mix");
        WriteDtx(P("Mix", "a.dtx"));
        WriteDtx(P("Mix", "Sub", "b.dtx"));

        var songA = Song(P("Mix", "a.dtx"));
        var plan = Deletion().CreatePlan(songA);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(new[] { P("Mix", "a.dtx") }, plan.Files);

        var result = await Deletion().ExecuteAsync(songA, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Mix", "a.dtx")));
        Assert.True(File.Exists(P("Mix", "Sub", "b.dtx")));
        Assert.True(Directory.Exists(P("Mix")));
    }

    [Fact]
    public async Task SongDirectlyInTheRoot_ShouldDeleteOnlyItsCharts()
    {
        Dir("");
        WriteDtx(P("a.dtx"));
        WriteDtx(P("b.dtx"));

        var song = Song(P("a.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(new[] { P("a.dtx") }, plan.Files);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("a.dtx")));
        Assert.True(File.Exists(P("b.dtx")));
    }

    [Fact]
    public async Task SongInAFolderWithBoxDef_ShouldDeleteOnlyItsCharts()
    {
        Dir("Box");
        Write(P("Box", "box.def"), "#TITLE: The Box\n");
        WriteDtx(P("Box", "a.dtx"));
        WriteDtx(P("Box", "b.dtx"));

        var song = Song(P("Box", "a.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(SongDeletionReason.FolderStays, plan.Reason);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Box", "a.dtx")));
        Assert.True(File.Exists(P("Box", "box.def")));
        Assert.True(File.Exists(P("Box", "b.dtx")));
        Assert.True(Directory.Exists(P("Box")));
    }

    [Fact]
    public async Task SongInADTXFilesFolder_ShouldDeleteOnlyItsCharts()
    {
        Dir("DTXFiles.Favorites");
        WriteDtx(P("DTXFiles.Favorites", "a.dtx"));
        WriteDtx(P("DTXFiles.Favorites", "b.dtx"));

        var song = Song(P("DTXFiles.Favorites", "a.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("DTXFiles.Favorites", "a.dtx")));
        Assert.True(File.Exists(P("DTXFiles.Favorites", "b.dtx")));
        Assert.True(Directory.Exists(P("DTXFiles.Favorites")));
    }

    // ---------- Only the charts, for charts the library does not know ----------

    [Fact]
    public async Task NewFileBesideTheSong_ShouldKeepTheFolder()
    {
        Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        WriteDtx(P("Song", "new.dtx"));

        var song = Song(P("Song", "song.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Song", "song.dtx")));
        Assert.True(File.Exists(P("Song", "new.dtx")));
        Assert.True(Directory.Exists(P("Song")));
    }

    [Fact]
    public void UnreadableChartBesideTheSong_ShouldKeepTheFolder()
    {
        Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "broken.dtx"), new string(new[] { (char)0x00, (char)0x01, (char)0x02 }));

        var song = Song(P("Song", "song.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(new[] { P("Song", "song.dtx") }, plan.Files);
    }

    [Fact]
    public async Task PackWithStraySetDefNamingOneSong_ShouldDeleteOnlyThatCharts()
    {
        Dir("Pack");
        Write(P("Pack", "set.def"), """
            #TITLE: The One Song
            #L1FILE Song1/chart1.dtx
            """);
        WriteDtx(P("Pack", "Song1", "chart1.dtx"));
        Write(P("Pack", "Song1", "audio.wav"));
        WriteDtx(P("Pack", "Song2", "chart2.dtx"));

        var song = Song(P("Pack", "Song1", "chart1.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        // The pack itself holds Song2's chart, so it has other charts.
        Assert.Equal(SongDeletionReason.FolderHasOtherCharts, plan.Reason);
        Assert.Equal(new[] { P("Pack", "Song1", "chart1.dtx") }, plan.Files);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Pack", "Song1", "chart1.dtx")));
        Assert.True(File.Exists(P("Pack", "set.def")));
        Assert.True(File.Exists(P("Pack", "Song1", "audio.wav")));
        Assert.True(File.Exists(P("Pack", "Song2", "chart2.dtx")));
    }

    [Fact]
    public async Task SetDefBesideTheCharts_ShouldGoAfterTheOtherFiles()
    {
        Dir("Song");
        Write(P("Song", "set.def"), "#TITLE: The Song\n#L1FILE a.dtx\n");
        WriteDtx(P("Song", "a.dtx"));
        Write(P("Song", "zzz.wav"));

        var song = Song(P("Song", "a.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.True(plan!.DeletesWholeFolder);
        Assert.Equal(3, plan.FileCount);
        // Other files first, then the set.def beside the charts, then the
        // chart files (spec section 2's order) — the set.def is not an
        // ordinary file sorted between them.
        Assert.Equal(new[]
        {
            P("Song", "zzz.wav"),
            P("Song", "set.def"),
            P("Song", "a.dtx"),
        }, plan.Files);

        var audio = P("Song", "zzz.wav");
        var result = await Deletion(deleteFile: path =>
        {
            if (path == audio)
                throw new IOException("The audio is still being read.");
            File.Delete(path);
        }).ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Failed, result.Outcome);
        Assert.Equal(audio, result.FileName);
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(P("Song", "set.def")));
        Assert.True(File.Exists(P("Song", "a.dtx")));
        Assert.True(Directory.Exists(P("Song")));
    }

    // ---------- A stray set.def above the song ----------

    [Fact]
    public async Task StraySetDefNamingAMissingChart_ShouldKeepTheFolderAndTheUnrelatedFile()
    {
        Dir("Pack");
        Write(P("Pack", "set.def"), """
            #TITLE: Stray
            #L1FILE Missing.dtx
            """);
        Write(P("Pack", "readme.txt"));
        WriteDtx(P("Pack", "Song", "song.dtx"));
        Write(P("Pack", "Song", "audio.wav"));

        var song = Song(P("Pack", "Song", "song.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        // The stale set.def leaves the folder with no other charts to name.
        Assert.Equal(SongDeletionReason.FolderStays, plan.Reason);
        Assert.Equal(new[] { P("Pack", "Song", "song.dtx") }, plan.Files);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Pack", "Song", "song.dtx")));
        Assert.True(File.Exists(P("Pack", "Song", "audio.wav")));
        Assert.True(Directory.Exists(P("Pack", "Song")));
        Assert.True(File.Exists(P("Pack", "set.def")));
        Assert.True(File.Exists(P("Pack", "readme.txt")));
    }

    [Fact]
    public async Task StraySetDefNamingOnlySomeCharts_ShouldKeepTheFolder()
    {
        Dir("Pack");
        Write(P("Pack", "set.def"), """
            #TITLE: Stray
            #L1FILE Song/song.dtx
            """);
        WriteDtx(P("Pack", "Song", "song.dtx"));
        WriteDtx(P("Pack", "Song", "hard.dtx"));
        Write(P("Pack", "Song", "audio.wav"));

        var song = Song(P("Pack", "Song", "song.dtx"), P("Pack", "Song", "hard.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(
            new[] { P("Pack", "Song", "hard.dtx"), P("Pack", "Song", "song.dtx") },
            plan.Files);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Pack", "Song", "song.dtx")));
        Assert.False(File.Exists(P("Pack", "Song", "hard.dtx")));
        Assert.True(File.Exists(P("Pack", "Song", "audio.wav")));
        Assert.True(Directory.Exists(P("Pack", "Song")));
        Assert.True(File.Exists(P("Pack", "set.def")));
    }

    // ---------- Plan, change, confirm: nothing is deleted ----------

    [Fact]
    public async Task NewChartWhileThePromptIsOpen_ShouldChangeNothingOnDisk()
    {
        Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));

        var song = Song(P("Song", "song.dtx"));
        var confirmed = Deletion().CreatePlan(song);
        Assert.NotNull(confirmed);
        Assert.True(confirmed!.DeletesWholeFolder);

        // A chart arrives while the player reads the prompt.
        WriteDtx(P("Song", "late.dtx"));

        var result = await Deletion().ExecuteAsync(song, confirmed);

        Assert.Equal(SongDeletionOutcome.FilesChanged, result.Outcome);
        Assert.True(Directory.Exists(P("Song")));
        Assert.True(File.Exists(P("Song", "song.dtx")));
        Assert.True(File.Exists(P("Song", "audio.wav")));
        Assert.True(File.Exists(P("Song", "late.dtx")));
    }

    [Fact]
    public async Task FolderReplacedByALinkOutsideTheRoot_ShouldChangeNothingOnDisk()
    {
        var songFolder = Dir("Song");
        WriteDtx(P("Song", "song.dtx"));

        var song = Song(P("Song", "song.dtx"));
        var confirmed = Deletion().CreatePlan(song);
        Assert.NotNull(confirmed);
        Assert.True(confirmed!.DeletesWholeFolder);

        // The folder becomes a link to a folder outside the root.
        var outside = Path.Combine(Path.GetDirectoryName(_root)!, "Outside" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(outside);
        Write(Path.Combine(outside, "kept.txt"));
        File.Delete(P("Song", "song.dtx"));
        Directory.Delete(songFolder);
        Directory.CreateSymbolicLink(songFolder, outside);

        try
        {
            var result = await Deletion().ExecuteAsync(song, confirmed);

            Assert.Equal(SongDeletionOutcome.FilesChanged, result.Outcome);
            Assert.True(Directory.Exists(songFolder));
            Assert.True(File.Exists(Path.Combine(outside, "kept.txt")));
            // The link itself stays, and with it the files outside the root.
            Assert.Equal(Path.GetFullPath(outside), Directory.ResolveLinkTarget(songFolder, true)!.FullName);
        }
        finally
        {
            Directory.Delete(songFolder);
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public async Task EmptySubfolderReplacedByALinkOutsideTheRoot_ShouldChangeNothingOnDisk()
    {
        Dir("Song", "Sub");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));

        var song = Song(P("Song", "song.dtx"));
        var confirmed = Deletion().CreatePlan(song);
        Assert.NotNull(confirmed);

        // The empty subfolder becomes a link to a folder outside the root:
        // same paths, same counts, same size — only what the entries were
        // on disk tells the two plans apart.
        var outside = Path.Combine(Path.GetDirectoryName(_root)!, "Outside" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(outside);
        Write(Path.Combine(outside, "kept.txt"));
        var sub = P("Song", "Sub");
        Directory.Delete(sub);
        Directory.CreateSymbolicLink(sub, outside);

        try
        {
            var result = await Deletion().ExecuteAsync(song, confirmed!);

            Assert.Equal(SongDeletionOutcome.FilesChanged, result.Outcome);
            Assert.True(File.Exists(P("Song", "song.dtx")));
            Assert.True(File.Exists(P("Song", "audio.wav")));
            Assert.True(Directory.Exists(sub));
            Assert.True(File.Exists(Path.Combine(outside, "kept.txt")));
        }
        finally
        {
            Directory.Delete(sub);
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public async Task ChartReplacedWithEqualLengthContent_ShouldChangeNothingOnDisk()
    {
        Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));

        var song = Song(P("Song", "song.dtx"));
        var confirmed = Deletion().CreatePlan(song);
        Assert.NotNull(confirmed);

        var chart = P("Song", "song.dtx");
        var originalLastWriteUtc = File.GetLastWriteTimeUtc(chart);
        // The chart is rewritten with the same length, different content and
        // the original last write: length and ticks both match, so only the
        // content hash can tell the two plans apart — deterministically.
        File.WriteAllText(
            chart,
            "#TITLE: Song\n#ARTIST: Artist\n#DLEVEL: 50\n#00011:02020202\n");
        File.SetLastWriteTimeUtc(chart, originalLastWriteUtc);

        var result = await Deletion().ExecuteAsync(song, confirmed!);

        Assert.Equal(SongDeletionOutcome.FilesChanged, result.Outcome);
        Assert.True(File.Exists(P("Song", "song.dtx")));
        Assert.True(File.Exists(P("Song", "audio.wav")));
    }

    [Fact]
    public async Task ParentSwappedToALinkBetweenOperations_ShouldFailWithoutTouchingTheTarget()
    {
        var songFolder = Dir("Song");
        WriteDtx(P("Song", "a.dtx"));
        Write(P("Song", "one.wav"));
        Write(P("Song", "two.wav"));

        // The folder the song's folder will be linked to, with the same
        // file names: every deletion through the link would remove one of
        // these files outside the root.
        var outside = Path.Combine(Path.GetDirectoryName(_root)!, "Outside" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(outside);
        Write(Path.Combine(outside, "a.dtx"), "outside chart");
        Write(Path.Combine(outside, "one.wav"), "outside one");
        Write(Path.Combine(outside, "two.wav"), "outside two");

        var hidden = P("SongHidden");
        try
        {
            var song = Song(P("Song", "a.dtx"));
            var plan = Deletion().CreatePlan(song);
            Assert.NotNull(plan);
            Assert.True(plan!.DeletesWholeFolder);
            Assert.Equal(new[] { P("Song", "one.wav"), P("Song", "two.wav"), P("Song", "a.dtx") }, plan.Files);

            var one = P("Song", "one.wav");
            var result = await Deletion(deleteFile: path =>
            {
                if (path != one)
                {
                    File.Delete(path);
                    return;
                }
                File.Delete(path);
                // Between operations the song's folder becomes a link to
                // the folder outside the root.
                Directory.Move(songFolder, hidden);
                Directory.CreateSymbolicLink(songFolder, outside);
            }).ExecuteAsync(song, plan);

            // The deletion stops before the next path, through the link.
            Assert.Equal(SongDeletionOutcome.Failed, result.Outcome);
            Assert.Equal(P("Song", "two.wav"), result.FileName);
            Assert.True(File.Exists(Path.Combine(outside, "one.wav")));
            Assert.True(File.Exists(Path.Combine(outside, "two.wav")));
            Assert.True(File.Exists(Path.Combine(outside, "a.dtx")));
            Assert.True(File.Exists(P("SongHidden", "two.wav")));
            Assert.True(File.Exists(P("SongHidden", "a.dtx")));
            Assert.True(Directory.Exists(songFolder));
        }
        finally
        {
            if (Directory.ResolveLinkTarget(songFolder, returnFinalTarget: false) != null)
                Directory.Delete(songFolder); // the link itself
            if (Directory.Exists(hidden))
                Directory.Delete(hidden, true);
            Directory.Delete(outside, true);
        }
    }

    // ---------- No plan: nothing may ever be deleted ----------

    [Fact]
    public void RootALinkToTheBundledFolder_ShouldGiveNoPlan()
    {
        // The active root itself is the link: only the bundled real-path
        // comparison can reject the song, the ordinary below-root link
        // check sees no link between the root and the song's folder.
        var bundled = Path.Combine(Path.GetDirectoryName(_root)!, "Bundled" + Guid.NewGuid().ToString("N")[..8]);
        var rootLink = Path.Combine(Path.GetDirectoryName(_root)!, "RootLink" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            WriteDtx(Path.Combine(bundled, "Song", "song.dtx"));
            Directory.CreateSymbolicLink(rootLink, bundled);

            var deletion = new SongDeletion(
                new[] { SongPathIdentity.Normalize(rootLink) },
                SongPathIdentity.Normalize(bundled));
            var plan = deletion.CreatePlan(Song(Path.Combine(rootLink, "Song", "song.dtx")));

            Assert.Null(plan);
            Assert.True(File.Exists(Path.Combine(bundled, "Song", "song.dtx")));
        }
        finally
        {
            Directory.Delete(rootLink);
            Directory.Delete(bundled, true);
        }
    }

    [Fact]
    public void RootALinkToAFolderInsideTheBundledFolder_ShouldGiveNoPlan()
    {
        var bundled = Path.Combine(Path.GetDirectoryName(_root)!, "Bundled" + Guid.NewGuid().ToString("N")[..8]);
        var rootLink = Path.Combine(Path.GetDirectoryName(_root)!, "RootLink" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            WriteDtx(Path.Combine(bundled, "Inner", "Song", "song.dtx"));
            Directory.CreateSymbolicLink(rootLink, Path.Combine(bundled, "Inner"));

            var deletion = new SongDeletion(
                new[] { SongPathIdentity.Normalize(rootLink) },
                SongPathIdentity.Normalize(bundled));
            var plan = deletion.CreatePlan(Song(Path.Combine(rootLink, "Song", "song.dtx")));

            Assert.Null(plan);
            Assert.True(File.Exists(Path.Combine(bundled, "Inner", "Song", "song.dtx")));
        }
        finally
        {
            Directory.Delete(rootLink);
            Directory.Delete(bundled, true);
        }
    }

    [Fact]
    public void BundledSong_ShouldGiveNoPlan()
    {
        Dir("BundledSongs");
        WriteDtx(P("BundledSongs", "Pack", "song.dtx"));

        var plan = Deletion(P("BundledSongs")).CreatePlan(Song(P("BundledSongs", "Pack", "song.dtx")));

        Assert.Null(plan);
        Assert.True(File.Exists(P("BundledSongs", "Pack", "song.dtx")));
    }

    [Fact]
    public void SongOutsideEveryActiveRoot_ShouldGiveNoPlan()
    {
        var other = Path.Combine(Path.GetDirectoryName(_root)!, "Elsewhere" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            WriteDtx(Path.Combine(other, "Song", "song.dtx"));

            var plan = Deletion().CreatePlan(Song(Path.Combine(other, "Song", "song.dtx")));

            Assert.Null(plan);
            Assert.True(File.Exists(Path.Combine(other, "Song", "song.dtx")));
        }
        finally
        {
            Directory.Delete(other, true);
        }
    }

    [Fact]
    public void PackTwoBesideTheRootPack_ShouldGiveNoPlan()
    {
        Dir("Pack");
        Dir("Pack 2", "Song");
        WriteDtx(P("Pack 2", "Song", "song.dtx"));

        var deletion = new SongDeletion(new[] { SongPathIdentity.Normalize(P("Pack")) }, null);
        var plan = deletion.CreatePlan(Song(P("Pack 2", "Song", "song.dtx")));

        Assert.Null(plan);
        Assert.True(File.Exists(P("Pack 2", "Song", "song.dtx")));
    }

    [Fact]
    public void SongBehindALinkedFolder_ShouldGiveNoPlan()
    {
        Dir("Real", "Song");
        WriteDtx(P("Real", "Song", "song.dtx"));
        var link = P("Linked");
        Directory.CreateSymbolicLink(link, P("Real"));

        var plan = Deletion().CreatePlan(Song(P("Linked", "Song", "song.dtx")));

        Assert.Null(plan);
        Assert.True(File.Exists(P("Real", "Song", "song.dtx")));
    }

    // ---------- A set.def song whose charts span folders ----------

    [Fact]
    public async Task ChartsInSiblingFoldersWithoutAnOwningSetDef_ShouldUseAChartsOnlyPlan()
    {
        Dir("First");
        Dir("Second");
        WriteDtx(P("First", "a.dtx"));
        WriteDtx(P("Second", "b.dtx"));
        Write(P("First", "one.wav"));
        Write(P("Second", "two.wav"));

        var song = Song(P("First", "a.dtx"), P("Second", "b.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(SongDeletionReason.FolderStays, plan.Reason);
        Assert.Equal(new[] { P("First", "a.dtx"), P("Second", "b.dtx") }, plan.Files);
        Assert.Equal(2, plan.FileCount);
        Assert.Equal(
            new FileInfo(P("First", "a.dtx")).Length + new FileInfo(P("Second", "b.dtx")).Length,
            plan.SizeBytes);

        var result = await Deletion().ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("First", "a.dtx")));
        Assert.False(File.Exists(P("Second", "b.dtx")));
        Assert.True(File.Exists(P("First", "one.wav")));
        Assert.True(File.Exists(P("Second", "two.wav")));
        Assert.True(Directory.Exists(P("First")));
        Assert.True(Directory.Exists(P("Second")));
    }

    [Fact]
    public void ChartBehindALinkedSubfolderOutsideTheRoot_ShouldGiveNoPlan()
    {
        var outside = Dir("OutsidePack");
        WriteDtx(Path.Combine(outside, "b.dtx"));

        Dir("Pack");
        Write(P("Pack", "set.def"), """
            #TITLE: Pack Song
            #L1FILE a.dtx
            #L2FILE linked/b.dtx
            """);
        WriteDtx(P("Pack", "a.dtx"));
        Directory.CreateSymbolicLink(P("Pack", "linked"), outside);

        var song = Song(P("Pack", "a.dtx"), P("Pack", "linked", "b.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.Null(plan);
        Assert.True(File.Exists(P("Pack", "a.dtx")));
        Assert.True(File.Exists(P("Pack", "set.def")));
        Assert.True(File.Exists(Path.Combine(outside, "b.dtx")));
    }

    [Fact]
    public void ChartBehindALinkedSubfolderIntoTheBundledFolder_ShouldGiveNoPlan()
    {
        Dir("BundledSongs", "TargetPack");
        WriteDtx(P("BundledSongs", "TargetPack", "b.dtx"));

        Dir("Pack");
        Write(P("Pack", "set.def"), """
            #TITLE: Pack Song
            #L1FILE a.dtx
            #L2FILE linked/b.dtx
            """);
        WriteDtx(P("Pack", "a.dtx"));
        Directory.CreateSymbolicLink(P("Pack", "linked"), P("BundledSongs", "TargetPack"));

        var song = Song(P("Pack", "a.dtx"), P("Pack", "linked", "b.dtx"));
        var plan = Deletion(P("BundledSongs")).CreatePlan(song);

        Assert.Null(plan);
        Assert.True(File.Exists(P("Pack", "a.dtx")));
        Assert.True(File.Exists(P("Pack", "set.def")));
        Assert.True(File.Exists(P("BundledSongs", "TargetPack", "b.dtx")));
    }

    [Fact]
    public void CasingFollowsThePlatformAgainstTheBundledFolder()
    {
        var bundled = Dir("BundledSongs");
        WriteDtx(P("bundledsongs", "Pack", "song.dtx"));

        var plan = Deletion(bundled).CreatePlan(Song(P("bundledsongs", "Pack", "song.dtx")));

        if (SongPathIdentity.IsCaseSensitive)
        {
            // Linux: a different folder beside the bundled one, deletable.
            Assert.NotNull(plan);
            Assert.True(plan!.DeletesWholeFolder);
            Assert.Equal(SongPathIdentity.Normalize(P("bundledsongs", "Pack")), plan.Folder);
        }
        else
        {
            // Windows and macOS: the same folder, protected.
            Assert.Null(plan);
        }
        Assert.True(File.Exists(P("bundledsongs", "Pack", "song.dtx")));
    }

    [Fact]
    public void RootCasingDifferingFromTheLibrarysPath_FollowsThePlatform()
    {
        Dir("");
        WriteDtx(P("song.dtx"));
        Write(P("audio.wav"));

        // The library's casing of the root differs from the disk's, and
        // the song sits directly in that root.
        var song = Song(FlipCasing(P("song.dtx")));
        var plan = Deletion().CreatePlan(song);

        if (SongPathIdentity.IsCaseSensitive)
        {
            // Linux: a differently-cased root is another folder: no plan.
            Assert.Null(plan);
        }
        else
        {
            // Windows and macOS: the same folder — and the song root, the
            // whole folder of every song in it, can never go as one.
            Assert.NotNull(plan);
            Assert.False(plan!.DeletesWholeFolder);
            Assert.Equal(SongDeletionReason.FolderStays, plan.Reason);
            Assert.Equal(1, plan.FileCount);
        }
        Assert.True(File.Exists(P("song.dtx")));
        Assert.True(File.Exists(P("audio.wav")));
    }

    // ---------- Casing: the walk identifies paths like the platform does ----------

    [Fact]
    public void ChartCasingDifferingFromDisk_FollowsThePlatform()
    {
        Dir("Pack");
        Write(P("Pack", "set.def"), "#TITLE: The Song\n#L1FILE song.dtx\n");
        WriteDtx(P("Pack", "song.dtx"));
        var song = Song(P("Pack", "SONG.DTX")); // the library's casing, not the disk's

        var plan = Deletion().CreatePlan(song);

        if (SongPathIdentity.IsCaseSensitive)
        {
            // Linux: the library's SONG.DTX names nothing on disk. The
            // set.def beside it is not an ancestor owner, so the walk sees
            // the real lowercase chart as foreign: only the plan's chart path
            // goes and the folder stays because it has other charts.
            Assert.NotNull(plan);
            Assert.False(plan!.DeletesWholeFolder);
            Assert.Equal(SongDeletionReason.FolderHasOtherCharts, plan.Reason);
            Assert.Equal(new[] { P("Pack", "SONG.DTX") }, plan.Files);
            Assert.DoesNotContain(P("Pack", "song.dtx"), plan.Files);
        }
        else
        {
            // Windows and macOS: the same file; the whole folder goes.
            Assert.NotNull(plan);
            Assert.True(plan!.DeletesWholeFolder);
            Assert.Equal(2, plan.FileCount); // the set.def and the chart, each once
        }
    }

    [Fact]
    public void CaseCollisionCount_ShouldKeepOnlyTheExactLibrarySpelling()
    {
        var exactCharts = new HashSet<string>(StringComparer.Ordinal) { "/pack/a.dtx" };

        var count = SongDeletion.CountForeignCaseCollisions(
            new[] { "/pack/a.dtx", "/pack/A.DTX", "/pack/shared.wav" },
            exactCharts,
            StringComparer.OrdinalIgnoreCase);

        Assert.Equal(1, count);
    }

    [Fact]
    public void CaseCollisionCount_WhenTheSongOwnsBothSpellings_ShouldBeZero()
    {
        var exactCharts = new HashSet<string>(StringComparer.Ordinal) { "/pack/a.dtx", "/pack/A.DTX" };

        var count = SongDeletion.CountForeignCaseCollisions(
            new[] { "/pack/a.dtx", "/pack/A.DTX" },
            exactCharts,
            StringComparer.OrdinalIgnoreCase);

        Assert.Equal(0, count);
    }

    [Fact]
    public void CaseCollisionCount_WithACaseCollidingForeignSetDef_ShouldCountOnlyThatSpelling()
    {
        var exactOwned = new HashSet<string>(StringComparer.Ordinal) { "/pack/set.def" };

        var count = SongDeletion.CountForeignCaseCollisions(
            new[] { "/pack/set.def", "/pack/SET.DEF" },
            exactOwned,
            StringComparer.OrdinalIgnoreCase);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task CaseDistinctChartMatchingTheSameLibraryPath_ShouldKeepTheFolderAndItsMedia()
    {
        Dir("Pack");
        WriteDtx(P("Pack", "a.dtx"), "Mine");
        WriteDtx(P("Pack", "A.DTX"), "Other");
        Write(P("Pack", "shared.wav"));

        var chartEntries = Directory.GetFiles(P("Pack"))
            .Select(Path.GetFileName)
            .ToArray();
        if (!chartEntries.Contains("a.dtx") || !chartEntries.Contains("A.DTX"))
        {
            // The host filesystem cannot host the collision (ordinary
            // case-insensitive APFS/NTFS): there is no second on-disk entry.
            return;
        }

        var plan = Deletion().CreatePlan(Song(P("Pack", "a.dtx")));

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(SongDeletionReason.FolderHasOtherCharts, plan.Reason);
        Assert.Equal(new[] { P("Pack", "a.dtx") }, plan.Files);

        var result = await Deletion().ExecuteAsync(Song(P("Pack", "a.dtx")), plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(P("Pack", "a.dtx")));
        Assert.True(File.Exists(P("Pack", "A.DTX")));
        Assert.True(File.Exists(P("Pack", "shared.wav")));
    }

    [Fact]
    public void SetDefCasingDifferingFromDisk_IsListedOnce()
    {
        Dir("Pack");
        Write(P("Pack", "Set.def"), "#TITLE: The Song\n#L1FILE song.dtx\n");
        WriteDtx(P("Pack", "song.dtx"));

        var plan = Deletion().CreatePlan(Song(P("Pack", "song.dtx")));

        Assert.NotNull(plan);
        Assert.True(plan!.DeletesWholeFolder);
        Assert.Equal(1, plan.Files.Count(path =>
            path.EndsWith("set.def", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(2, plan.FileCount);
    }

    // ---------- A root behind a link still gives a plan ----------

    [Fact]
    public async Task RootBehindALink_ShouldStillGiveAPlan()
    {
        var realRoot = Dir("SongsReal");
        WriteDtx(P("SongsReal", "Song", "song.dtx"));
        var rootLink = P("SongsLink");
        Directory.CreateSymbolicLink(rootLink, realRoot);

        var deletion = new SongDeletion(new[] { SongPathIdentity.Normalize(rootLink) }, null);
        var song = Song(P("SongsLink", "Song", "song.dtx"));
        var plan = deletion.CreatePlan(song);

        Assert.NotNull(plan);
        Assert.True(plan!.DeletesWholeFolder);
        Assert.Equal(SongPathIdentity.Normalize(P("SongsLink", "Song")), plan.Folder);

        var result = await deletion.ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(Directory.Exists(P("SongsReal", "Song")));
        Assert.True(Directory.Exists(rootLink));
    }

    // ---------- A Guitar Pro or MusicXML file counts as a chart ----------

    [Fact]
    public void GuitarProOrMusicXmlBesideTheSong_ShouldKeepTheFolder()
    {
        Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "backing.gp5"));
        Write(P("Song", "score.musicxml"));

        var plan = Deletion().CreatePlan(Song(P("Song", "song.dtx")));

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(new[] { P("Song", "song.dtx") }, plan.Files);
    }

    // ---------- A link inside the song's folder ----------

    [Fact]
    public async Task LinksInsideTheFolder_ShouldGoWhileTheirTargetsStay()
    {
        var outside = Dir("Outside");
        Write(P("Outside", "target.wav"));
        Write(P("Outside", "TargetDir", "note.dtx"));

        Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));
        var fileLink = P("Song", "link.wav");
        File.CreateSymbolicLink(fileLink, P("Outside", "target.wav"));
        var folderLink = P("Song", "Linked");
        Directory.CreateSymbolicLink(folderLink, outside);

        var plan = Deletion().CreatePlan(Song(P("Song", "song.dtx")));

        Assert.NotNull(plan);
        Assert.True(plan!.DeletesWholeFolder);

        var result = await Deletion().ExecuteAsync(Song(P("Song", "song.dtx")), plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(Directory.Exists(P("Song")));
        Assert.True(File.Exists(P("Outside", "target.wav")));
        Assert.True(File.Exists(P("Outside", "TargetDir", "note.dtx")));
    }

    // ---------- Order: the first failing operation ends it ----------

    [Fact]
    public async Task ParentFolderVanishingAfterRevalidation_ShouldCountAsAlreadyRemovedAndContinue()
    {
        Dir("A");
        Dir("M");
        Dir("Z");
        WriteDtx(P("A", "a.dtx"));
        WriteDtx(P("M", "m.dtx"));
        WriteDtx(P("Z", "z.dtx"));

        var song = Song(P("A", "a.dtx"), P("M", "m.dtx"), P("Z", "z.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.False(plan!.DeletesWholeFolder);
        Assert.Equal(new[]
        {
            P("A", "a.dtx"),
            P("M", "m.dtx"),
            P("Z", "z.dtx"),
        }, plan.Files);

        var first = P("A", "a.dtx");
        var result = await Deletion(deleteFile: path =>
        {
            File.Delete(path);
            if (path == first)
                Directory.Delete(P("M"), recursive: true);
        }).ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(File.Exists(first));
        Assert.False(Directory.Exists(P("M")));
        Assert.False(File.Exists(P("Z", "z.dtx")));
        Assert.True(Directory.Exists(P("Z")));
    }

    [Fact]
    public async Task FailingDeleteOnTheAudio_ShouldLeaveChartsSetDefAndEverythingAfterIt()
    {
        Dir("Pack");
        Write(P("Pack", "set.def"), """
            #TITLE: The Song
            #L1FILE song.dtx
            #L2FILE Sub/hard.dtx
            """);
        WriteDtx(P("Pack", "song.dtx"));
        WriteDtx(P("Pack", "Sub", "hard.dtx"));
        Write(P("Pack", "aaa.txt"));
        Write(P("Pack", "audio.wav"));
        Write(P("Pack", "zzz.txt"));

        var song = Song(P("Pack", "Sub", "hard.dtx"), P("Pack", "song.dtx"));
        var plan = Deletion().CreatePlan(song);

        Assert.NotNull(plan);
        Assert.True(plan!.DeletesWholeFolder);

        var audio = P("Pack", "audio.wav");
        var result = await Deletion(deleteFile: path =>
        {
            if (path == audio)
                throw new IOException("The audio is still being read.");
            File.Delete(path);
        }).ExecuteAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Failed, result.Outcome);
        Assert.Equal(audio, result.FileName);
        // Files before the audio went; the audio, everything after it — the
        // set.def and both charts — and the folder stay.
        Assert.False(File.Exists(P("Pack", "aaa.txt")));
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(P("Pack", "set.def")));
        Assert.True(File.Exists(P("Pack", "song.dtx")));
        Assert.True(File.Exists(P("Pack", "Sub", "hard.dtx")));
        Assert.True(File.Exists(P("Pack", "zzz.txt")));
        Assert.True(Directory.Exists(P("Pack")));
    }

    // ---------- Plan entry content hashes and read-only attributes ----------

    [Fact]
    public void SmallMediaFiles_ShouldNotBeContentHashed()
    {
        Dir("Song");
        Write(P("Song", "set.def"), """
            #TITLE: Song
            #L1FILE song.dtx
            """);
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"), new string('x', 500 * 1024));

        var plan = Deletion().CreatePlan(Song(P("Song", "song.dtx")));

        Assert.NotNull(plan);
        var entries = plan!.Entries.ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.Null(entries[P("Song", "audio.wav")].ContentHash);
        Assert.NotNull(entries[P("Song", "song.dtx")].ContentHash);
        Assert.NotNull(entries[P("Song", "set.def")].ContentHash);
    }

    [Fact]
    public async Task ReadOnlyFileAndFolder_ShouldBeClearedBeforeRemoval()
    {
        Dir("Song", "Sub");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));
        var file = P("Song", "audio.wav");
        var folder = P("Song", "Sub");
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.ReadOnly);
        Assert.True(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(folder).HasFlag(FileAttributes.ReadOnly));

        var song = Song(P("Song", "song.dtx"));
        var plan = Deletion().CreatePlan(song);
        Assert.NotNull(plan);
        var attributesAtRemoval = new List<(string Path, FileAttributes Attributes)>();
        var result = await Deletion(
            deleteFile: path =>
            {
                attributesAtRemoval.Add((path, File.GetAttributes(path)));
                File.Delete(path);
            },
            deleteEmptyDirectory: path =>
            {
                attributesAtRemoval.Add((path, File.GetAttributes(path)));
                Directory.Delete(path, recursive: false);
            }).ExecuteAsync(song, plan!);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.Contains(attributesAtRemoval, entry => entry.Path == file);
        Assert.Contains(attributesAtRemoval, entry => entry.Path == folder);
        Assert.DoesNotContain(
            attributesAtRemoval,
            entry => entry.Attributes.HasFlag(FileAttributes.ReadOnly));
    }

    // ---------- Files in use: retried for up to two seconds ----------

    [WindowsFileLockFact]
    public async Task FileHeldOpenForHalfASecond_ShouldBeDeletedOnceReleased()
    {
        var folder = Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));

        var song = Song(P("Song", "song.dtx"));
        var plan = Deletion().CreatePlan(song);
        Assert.NotNull(plan);

        using var held = new BlockingRead(P("Song", "audio.wav"), TimeSpan.FromMilliseconds(500));
        var watch = Stopwatch.StartNew();
        var result = await Deletion().ExecuteAsync(song, plan!);
        watch.Stop();

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(Directory.Exists(folder));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2));
    }

    [WindowsFileLockFact]
    public async Task FileHeldOpenBeforeBothPlans_ShouldStillBeDeletedOnceReleased()
    {
        var folder = Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));

        var song = Song(P("Song", "song.dtx"));
        // The hold spans both plans: neither can read the chart's content hash,
        // so neither may treat the missing hash as a change and the in-use
        // retry must still run until the hold releases.
        using var held = new BlockingRead(P("Song", "song.dtx"), TimeSpan.FromMilliseconds(500));
        var plan = Deletion().CreatePlan(song);
        Assert.NotNull(plan);

        var result = await Deletion().ExecuteAsync(song, plan!);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(Directory.Exists(folder));
    }

    [WindowsFileLockFact]
    public async Task FileHeldLongerThanTheRetryBudget_ShouldFailAfterAboutTwoSeconds()
    {
        var folder = Dir("Song");
        WriteDtx(P("Song", "song.dtx"));
        Write(P("Song", "audio.wav"));

        var song = Song(P("Song", "song.dtx"));
        var plan = Deletion().CreatePlan(song);
        Assert.NotNull(plan);

        using var held = new BlockingRead(P("Song", "audio.wav"), TimeSpan.FromSeconds(4));
        var watch = Stopwatch.StartNew();
        var result = await Deletion().ExecuteAsync(song, plan!);
        watch.Stop();

        Assert.Equal(SongDeletionOutcome.Failed, result.Outcome);
        Assert.Equal(P("Song", "audio.wav"), result.FileName);
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3.5));
        Assert.True(Directory.Exists(folder));
        Assert.True(File.Exists(P("Song", "song.dtx")));
        Assert.True(File.Exists(P("Song", "audio.wav")));
    }

    /// <summary>Runs only where an open handle keeps a file from being deleted (Windows).</summary>
    public sealed class WindowsFileLockFactAttribute : FactAttribute
    {
        public WindowsFileLockFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Windows locks an open file against deletion; POSIX unlink ignores it.";
            }
        }
    }

    /// <summary>Holds one file open for a while, as a preview read would. The hold itself releases the stream.</summary>
    private sealed class BlockingRead : IDisposable
    {
        private readonly FileStream _stream;
        private readonly Task _hold;

        public BlockingRead(string path, TimeSpan duration)
        {
            // Acquisition is required: without the lock the test proves nothing.
            _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            // Release when the hold elapses, not at Dispose: the delete must
            // see the handle go while the retry is still running.
            _hold = Task.Run(async () =>
            {
                await Task.Delay(duration);
                _stream.Dispose();
            });
        }

        public void Dispose()
        {
            // Wait so no handle outlives the test's temp-folder cleanup.
            _hold.Wait();
        }
    }

    // ---------- helpers ----------

    private SongDeletion Deletion(
        string? bundled = null,
        Action<string>? deleteFile = null,
        Action<string>? deleteEmptyDirectory = null)
        => new(
            new[] { SongPathIdentity.Normalize(_root) },
            bundled,
            deleteFile: deleteFile,
            deleteEmptyDirectory: deleteEmptyDirectory);

    private static SongListNode Song(params string[] chartPaths) => new()
    {
        Type = NodeType.Score,
        DatabaseSong = new SongEntity
        {
            Title = "Song",
            Artist = "Artist",
            Charts = chartPaths.Select(path =>
            {
                var file = new FileInfo(path);
                return new SongChart
                {
                    FilePath = path,
                    FileSize = file.Exists ? file.Length : 0,
                    LastModified = file.Exists ? file.LastWriteTime : default,
                };
            }).ToList(),
        },
    };

    private string P(params string[] segments) =>
        Path.Combine(new[] { _root }.Concat(segments).ToArray());

    /// <summary>Flips the case of the path's first letter, as a differently-cased library entry would.</summary>
    private static string FlipCasing(string path)
    {
        var characters = path.ToCharArray();
        for (var i = 0; i < characters.Length; i++)
        {
            if (!char.IsLetter(characters[i]))
                continue;
            characters[i] = char.IsUpper(characters[i])
                ? char.ToLowerInvariant(characters[i])
                : char.ToUpperInvariant(characters[i]);
            return new string(characters);
        }
        return path;
    }

    private string Dir(params string[] segments)
    {
        var path = P(segments);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void WriteDtx(string path, string title = "Song")
        => Write(path, $"#TITLE: {title}\n#ARTIST: Artist\n#DLEVEL: 50\n#00011:01010101\n");

    private static void Write(string path, string content = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static long DiskSize(string folder) => new DirectoryInfo(folder)
        .EnumerateFiles("*", SearchOption.AllDirectories)
        .Sum(file => file.Length);
}
