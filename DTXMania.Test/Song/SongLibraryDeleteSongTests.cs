using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DTXMania.Test.Song;

/// <summary>
/// SongLibrary.DeleteSongAsync: the scan's slot, the rebuild after the
/// files, the score-saved rebuild, and the busy and refresh reports
/// (DTXCX-96 spec section 3).
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongLibraryDeleteSongTests : IDisposable
{
    private readonly string _testRoot = Path.Combine(
        Path.GetTempPath(), "DTXManiaCX_Tests", "SongLibraryDeleteSongTests",
        Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public SongLibraryDeleteSongTests()
    {
        Directory.CreateDirectory(_testRoot);
        _dbPath = Path.Combine(_testRoot, "songs.db");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testRoot))
                Directory.Delete(_testRoot, true);
        }
        catch
        {
            // Best-effort cleanup for temp test assets.
        }
    }

    // ---------- The published library after a successful delete ----------

    [Fact]
    public async Task DeleteSongAsync_AloneInABox_ShouldDropTheSongItsEmptyBoxAndBumpTheVersionOnce()
    {
        WriteDtx("SongA", "Box", "SongA", "chart.dtx");
        File.WriteAllText(P("Box", "box.def"), "#TITLE: The Box\n");
        using var library = await ScannedLibraryAsync();
        var before = library.GetLibrarySnapshot();
        var song = ScoreNodes(before.RootSongs).Single(node => node.Title == "SongA");
        var plan = PlanFor(library, song);

        var result = await library.DeleteSongAsync(song, plan);

        Assert.Equal(SongLibraryDeleteStatus.Executed, result.Status);
        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.True(result.ListRefreshed);
        var after = library.GetLibrarySnapshot();
        Assert.Empty(ScoreNodes(after.RootSongs));
        // The box holds nothing any more, so it is gone from the list too.
        Assert.DoesNotContain(after.RootSongs, node => node.Type == NodeType.Box);
        Assert.False(Directory.Exists(Path.Combine(SongsRoot, "Box", "SongA")));
        Assert.Equal(before.Version + 1, after.Version);
        Assert.Equal(before.HierarchyVersion, result.HierarchyVersionBeforeRebuild);
        Assert.Equal(before.HierarchyVersion + 1, after.HierarchyVersion);
    }

    [Fact]
    public async Task DeleteSongAsync_InAFolderWithAnotherSong_ShouldKeepTheOtherSongAndFreeTheSlot()
    {
        WriteDtx("SongA", "Pair", "a.dtx");
        WriteDtx("SongB", "Pair", "b.dtx");
        using var library = await ScannedLibraryAsync();
        var before = library.GetLibrarySnapshot();
        var song = ScoreNodes(before.RootSongs).Single(node => node.Title == "SongA");
        var plan = PlanFor(library, song);

        var result = await library.DeleteSongAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.True(result.ListRefreshed);
        var after = library.GetLibrarySnapshot();
        var kept = Assert.Single(ScoreNodes(after.RootSongs));
        Assert.Equal("SongB", kept.Title);
        Assert.Equal(
            SongPathIdentity.Normalize(Path.Combine(SongsRoot, "Pair", "b.dtx")),
            kept.ExistingCharts!.Single().FilePath);
        Assert.False(File.Exists(Path.Combine(SongsRoot, "Pair", "a.dtx")));
        Assert.Equal(before.Version + 1, after.Version);

        // The slot is free again after a successful delete.
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
    }

    // ---------- After a failure only the charts that are left are offered ----------

    [Fact]
    public async Task DeleteSongAsync_AfterAFailedDelete_ShouldOfferOnlyTheChartsThatAreLeft()
    {
        WriteDtx("SongA", "Mix", "a.dtx");
        WriteDtx("SongA", "Mix", "b.dtx");
        WriteDtx("SongB", "Mix", "c.dtx");
        // The first removal succeeds, the second fails: a.dtx goes, b.dtx stays.
        var deletion = new SongDeletion(
            new[] { SongPathIdentity.Normalize(SongsRoot) },
            null,
            deleteFile: path =>
            {
                if (Path.GetFileName(path) == "b.dtx")
                    throw new InvalidOperationException("still playing");
                File.Delete(path);
            });
        using var library = await ScannedLibraryAsync(createSongDeletion: _ => deletion);
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs)
            .Single(node => node.Title == "SongA");
        var plan = PlanFor(library, song);
        await SeedPlayAsync(library, Path.Combine(SongsRoot, "Mix", "c.dtx"), 80000);
        await Task.Delay(50);
        await SeedPlayAsync(library, Path.Combine(SongsRoot, "Mix", "a.dtx"), 100000);
        await Task.Delay(50);
        await SeedPlayAsync(library, Path.Combine(SongsRoot, "Mix", "b.dtx"), 90000);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongA"), true);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongB"), true);

        var result = await library.DeleteSongAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Failed, result.Outcome);
        Assert.Equal(
            SongPathIdentity.Normalize(Path.Combine(SongsRoot, "Mix", "b.dtx")),
            result.FileName);
        Assert.True(result.ListRefreshed);

        // The published library, Recent and Bookmarks all offer only the
        // chart that is left.
        var songA = ScoreNodes(library.GetLibrarySnapshot().RootSongs)
            .Single(node => node.Title == "SongA");
        Assert.Equal(1, songA.AvailableDifficulties);
        Assert.Equal(
            SongPathIdentity.Normalize(Path.Combine(SongsRoot, "Mix", "b.dtx")),
            songA.ExistingCharts!.Single().FilePath);

        var recent = await library.Queries.GetRecentlyPlayedNodesAsync();
        Assert.Equal(
            new[] { "SongA", "SongB" },
            recent.Select(node => node.Title).ToArray());
        Assert.Equal(
            new[] { "b.dtx" },
            recent[0].DatabaseSong!.Charts
                .Select(chart => Path.GetFileName(chart.FilePath)).ToArray());

        var bookmarks = await library.Queries.GetBookmarkedNodesAsync();
        Assert.Equal(
            new[] { "SongA", "SongB" },
            bookmarks.Select(node => node.Title).ToArray());
        Assert.Equal(
            new[] { "b.dtx" },
            bookmarks[0].DatabaseSong!.Charts
                .Select(chart => Path.GetFileName(chart.FilePath)).ToArray());

        // The slot is free again after a failed delete.
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
    }

    // ---------- A score saved during the rebuild: build again ----------

    [Fact]
    public async Task DeleteSongAsync_WhenAScoreIsSavedDuringTheRebuild_ShouldBuildAgainAndShowIt()
    {
        WriteDtx("SongA", "Pair", "a.dtx");
        WriteDtx("SongB", "Pair", "b.dtx");
        SongLibrary library = null!;
        var prepares = 0;
        var savedDuringRebuild = false;
        var seam = new Func<string[], Task<SongDatabaseHierarchy?>>(async searchPaths =>
        {
            var hierarchy = await library.PrepareHierarchyFromDatabaseOnceAsync(searchPaths);
            prepares++;
            if (prepares == 1)
            {
                // A play of the surviving song lands while the rebuild has
                // already read the database: the save publishes a variant and
                // bumps the version, so this stale hierarchy's publication is
                // dropped.
                var chartId = ChartIdByPath(
                    library, Path.Combine(SongsRoot, "Pair", "b.dtx"));
                await library.Scores.UpdateScoreAsync(
                    chartId, EInstrumentPart.DRUMS, Summary(555000));
                savedDuringRebuild = true;
            }
            return hierarchy;
        });
        library = await ScannedLibraryAsync(prepareHierarchyFromDatabaseOnceAsync: seam);
        using var libraryDisposal = library;
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs)
            .Single(node => node.Title == "SongA");
        var plan = PlanFor(library, song);

        var result = await library.DeleteSongAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.True(result.ListRefreshed);
        Assert.True(savedDuringRebuild);
        // The rebuild ran a second time because the first publication was dropped.
        Assert.Equal(2, prepares);

        var kept = Assert.Single(ScoreNodes(library.GetLibrarySnapshot().RootSongs));
        Assert.Equal("SongB", kept.Title);
        var score = kept.GetScore(0, 100);
        Assert.NotNull(score);
        Assert.Equal(555000, score!.BestScore);
    }

    // ---------- A save inside every rebuild read: the list was never refreshed ----------

    [Fact]
    public async Task DeleteSongAsync_WhenAScoreIsSavedOnEveryPrepare_ShouldReportTheListWasNotRefreshed()
    {
        WriteDtx("SongA", "Pair", "a.dtx");
        WriteDtx("SongB", "Pair", "b.dtx");
        SongLibrary library = null!;
        var prepares = 0;
        var seam = new Func<string[], Task<SongDatabaseHierarchy?>>(async searchPaths =>
        {
            var hierarchy = await library.PrepareHierarchyFromDatabaseOnceAsync(searchPaths);
            prepares++;
            // A save lands inside every rebuild read, so both of the delete's
            // publications are dropped and the list never shows the deletion.
            var chartId = ChartIdByPath(
                library, Path.Combine(SongsRoot, "Pair", "b.dtx"));
            await library.Scores.UpdateScoreAsync(
                chartId, EInstrumentPart.DRUMS, Summary(555000 + prepares));
            return hierarchy;
        });
        library = await ScannedLibraryAsync(prepareHierarchyFromDatabaseOnceAsync: seam);
        using var libraryDisposal = library;
        var versionBefore = library.GetLibrarySnapshot().Version;
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs)
            .Single(node => node.Title == "SongA");
        var plan = PlanFor(library, song);

        var result = await library.DeleteSongAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(result.ListRefreshed);
        Assert.Equal(2, prepares);
        Assert.False(File.Exists(Path.Combine(SongsRoot, "Pair", "a.dtx")));
        // The delete itself published nothing: the version moved only with the two saves.
        Assert.Equal(versionBefore + 2, library.GetLibrarySnapshot().Version);
    }

    // ---------- A refresh prepared before the delete must not publish over it ----------

    [Fact]
    public async Task DeleteSongAsync_WhenAPreDeleteRefreshPublishesAfterRebuildFailure_ShouldDropThatStaleHierarchy()
    {
        WriteDtx("SongA", "Pair", "a.dtx");
        WriteDtx("SongB", "Pair", "b.dtx");
        SongLibrary library = null!;
        var preDeleteHierarchyReady = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePreDeleteRefresh = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var prepares = 0;
        var seam = new Func<string[], Task<SongDatabaseHierarchy?>>(async searchPaths =>
        {
            var prepare = Interlocked.Increment(ref prepares);
            if (prepare != 1)
                return null; // The delete's own rebuild fails.

            // Finish reading the pre-delete hierarchy, then hold it until the
            // delete has removed the chart and failed its own rebuild.
            var hierarchy = await library.PrepareHierarchyFromDatabaseOnceAsync(searchPaths);
            preDeleteHierarchyReady.TrySetResult();
            await releasePreDeleteRefresh.Task;
            return hierarchy;
        });
        library = await ScannedLibraryAsync(prepareHierarchyFromDatabaseOnceAsync: seam);
        using var libraryDisposal = library;
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs)
            .Single(node => node.Title == "SongA");
        var plan = PlanFor(library, song);

        var refreshTask = library.RefreshSongListFromDatabaseAsync();
        await preDeleteHierarchyReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var result = await library.DeleteSongAsync(song, plan);
        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(result.ListRefreshed);

        releasePreDeleteRefresh.TrySetResult();
        await refreshTask.WaitAsync(TimeSpan.FromSeconds(5));

        // The pre-delete hierarchy carries the chart that has just been removed:
        // publishing it must not count as the post-delete rebuild.
        Assert.Equal(
            result.HierarchyVersionBeforeRebuild,
            library.GetLibrarySnapshot().HierarchyVersion);
    }

    // ---------- The rebuild fails: report it, free the slot ----------

    [Fact]
    public async Task DeleteSongAsync_WhenTheRebuildFails_ShouldReportItAndFreeTheSlot()
    {
        WriteDtx("SongA", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync(
            prepareHierarchyFromDatabaseOnceAsync: _ =>
                Task.FromResult<SongDatabaseHierarchy?>(null));
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs).Single();
        var plan = PlanFor(library, song);

        var result = await library.DeleteSongAsync(song, plan);

        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
        Assert.False(result.ListRefreshed);
        Assert.False(Directory.Exists(Path.Combine(SongsRoot, "Solo")));

        // The slot is free again: a scan can start.
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
    }

    // ---------- The slot: busy in both directions, free after every ending ----------

    [Fact]
    public async Task DeleteSongAsync_DuringAScan_ShouldReportBusyAndTouchNoFile()
    {
        WriteDtx("SongA", "Solo", "a.dtx");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scansStarted = 0;
        SongLibrary library = null!;
        library = new SongLibrary(
            new SongDatabase(_dbPath),
            buildEnumerationBatchAsync: (paths, progress, token) =>
            {
                scansStarted++;
                if (scansStarted == 1)
                    return library.BuildEnumerationBatchAsync(paths, progress, token);
                entered.TrySetResult();
                return release.Task.ContinueWith(
                    _ => library.BuildEnumerationBatchAsync(paths, progress, token),
                    TaskScheduler.Default).Unwrap();
            });
        using var libraryDisposal = library;
        Assert.True(await library.InitializeAsync(purgeDatabaseFirst: true));
        var setupScan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, setupScan.Outcome);
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs).Single();
        var plan = PlanFor(library, song);
        var chartPath = Path.Combine(SongsRoot, "Solo", "a.dtx");

        var scanTask = library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var result = await library.DeleteSongAsync(song, plan);

        Assert.Equal(SongLibraryDeleteStatus.LibraryBusy, result.Status);
        Assert.True(File.Exists(chartPath));

        release.TrySetResult();
        var scan = await scanTask;
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
    }

    [Fact]
    public async Task EnumerateAndImportSongsAsync_DuringADelete_ShouldGetTheBusyAnswer()
    {
        WriteDtx("SongA", "Solo", "a.dtx");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletion = new SongDeletion(
            new[] { SongPathIdentity.Normalize(SongsRoot) },
            null,
            deleteFile: path =>
            {
                entered.TrySetResult();
                release.Task.Wait(TimeSpan.FromSeconds(5));
                File.Delete(path);
            });
        using var library = await ScannedLibraryAsync(createSongDeletion: _ => deletion);
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs).Single();
        var plan = PlanFor(library, song);

        // The delete runs off the test thread: its blocking seam must not
        // stall the assertions below.
        var deleteTask = Task.Run(() => library.DeleteSongAsync(song, plan));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<SongEnumerationBusyException>(
            () => library.EnumerateAndImportSongsAsync(new[] { SongsRoot }));

        release.TrySetResult();
        var result = await deleteTask;
        Assert.Equal(SongLibraryDeleteStatus.Executed, result.Status);
        Assert.Equal(SongDeletionOutcome.Deleted, result.Outcome);
    }

    [Fact]
    public async Task DeleteSongAsync_WhenItThrows_ShouldFreeTheSlot()
    {
        WriteDtx("SongA", "Solo", "a.dtx");
        using var library = await ScannedLibraryAsync(
            prepareHierarchyFromDatabaseOnceAsync: _ =>
                throw new InvalidOperationException("database gone"));
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs).Single();
        var plan = PlanFor(library, song);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => library.DeleteSongAsync(song, plan));

        // The slot is free again after the exception.
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
    }

    // ---------- The next full scan drops the deleted song's rows ----------

    [Fact]
    public async Task FullScan_AfterADelete_ShouldDropTheDeletedSongsRowsAndKeepTheOthers()
    {
        WriteDtx("SongA", "Pair", "a.dtx");
        WriteDtx("SongB", "Pair", "b.dtx");
        using var library = await ScannedLibraryAsync();
        var song = ScoreNodes(library.GetLibrarySnapshot().RootSongs)
            .Single(node => node.Title == "SongA");
        var plan = PlanFor(library, song);
        var chartB = ChartIdByPath(library, Path.Combine(SongsRoot, "Pair", "b.dtx"));
        await SeedPlayAsync(library, Path.Combine(SongsRoot, "Pair", "a.dtx"), 100000);
        await SeedPlayAsync(library, Path.Combine(SongsRoot, "Pair", "b.dtx"), 90000);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongA"), true);
        await library.Queries.SetBookmarkAsync(SongIdByTitle(library, "SongB"), true);

        await library.DeleteSongAsync(song, plan);
        await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });

        await using (var context = library.Database.CreateContext())
        {
            var charts = await context.SongCharts.ToListAsync();
            Assert.Equal(
                new[] { SongPathIdentity.Normalize(Path.Combine(SongsRoot, "Pair", "b.dtx")) },
                charts.Select(chart => chart.FilePath).ToArray());

            var scores = await context.SongScores.ToListAsync();
            Assert.NotEmpty(scores);
            Assert.All(scores, score => Assert.Equal(chartB, score.ChartId));

            var songs = await context.Songs.ToListAsync();
            var kept = Assert.Single(songs);
            Assert.Equal("SongB", kept.Title);
            Assert.True(kept.IsBookmarked);
        }
    }

    // ---------- helpers ----------

    private string SongsRoot => Path.Combine(_testRoot, "Songs");

    private async Task<SongLibrary> ScannedLibraryAsync(
        Func<string[], SongDeletion>? createSongDeletion = null,
        Func<string[], Task<SongDatabaseHierarchy?>>? prepareHierarchyFromDatabaseOnceAsync = null,
        Func<
            string[],
            IProgress<EnumerationProgress>?,
            CancellationToken,
            Task<SongEnumerationBatch>>? buildEnumerationBatchAsync = null)
    {
        var library = new SongLibrary(
            new SongDatabase(_dbPath),
            createSongDeletion: createSongDeletion,
            prepareHierarchyFromDatabaseOnceAsync: prepareHierarchyFromDatabaseOnceAsync,
            buildEnumerationBatchAsync: buildEnumerationBatchAsync);
        Assert.True(await library.InitializeAsync(purgeDatabaseFirst: true));
        var scan = await library.EnumerateAndImportSongsAsync(new[] { SongsRoot });
        Assert.Equal(SongEnumerationOutcome.ImportedAndPublished, scan.Outcome);
        return library;
    }

    private static SongDeletionPlan PlanFor(SongLibrary library, SongListNode song) =>
        new SongDeletion(library.GetLibrarySnapshot().ActiveRoots, null)
            .CreatePlan(song)!;

    private static List<SongListNode> ScoreNodes(IReadOnlyList<SongListNode> roots)
    {
        var result = new List<SongListNode>();
        void Walk(IEnumerable<SongListNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Type == NodeType.Score)
                    result.Add(node);
                if (node.Children is { Count: > 0 })
                    Walk(node.Children);
            }
        }
        Walk(roots);
        return result;
    }

    private static int SongIdByTitle(SongLibrary library, string title)
    {
        using var context = library.Database.CreateContext();
        return context.Songs.Single(song => song.Title == title).Id;
    }

    private static int ChartIdByPath(SongLibrary library, string path)
    {
        using var context = library.Database.CreateContext();
        var normalized = SongPathIdentity.Normalize(path);
        return context.SongCharts.Single(chart => chart.FilePath == normalized).Id;
    }

    private static async Task SeedPlayAsync(SongLibrary library, string chartPath, int score)
    {
        var chartId = ChartIdByPath(library, chartPath);
        await new SongScoreStore(library.Database)
            .UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, Summary(score));
    }

    private static PerformanceSummary Summary(int score) => new()
    {
        RunId = Guid.NewGuid(),
        PlaySpeedPercent = 100,
        Score = score,
        MaxCombo = 10,
        ClearFlag = true,
        PerfectCount = 10,
        TotalNotes = 10,
        PlayingSkill = 50.0,
        GameSkill = 50.0,
        ChartLevel = 50,
        CompletionReason = CompletionReason.SongComplete,
    };

    private string P(params string[] segments) =>
        Path.Combine(new[] { SongsRoot }.Concat(segments).ToArray());

    private void WriteDtx(string title, params string[] segments)
    {
        var path = P(segments);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, new[]
        {
            $"#TITLE: {title}",
            "#ARTIST: Fixture Artist",
            "#BPM: 120",
            "#DLEVEL: 50",
        });
    }
}
