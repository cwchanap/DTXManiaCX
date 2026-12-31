#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using Xunit;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public sealed class SongManagerLibrarySnapshotTests : IDisposable
{
    private readonly SongLibrary _manager;

    public SongManagerLibrarySnapshotTests()
    {
        // Snapshot tests operate on published in-memory state; the database
        // path is never initialized and construction is side-effect free.
        _manager = new SongLibrary(new SongDatabase(Path.Combine(
            Path.GetTempPath(), $"snapshot_{Guid.NewGuid()}.db")));
    }

    [Fact]
    public void GetLibrarySnapshot_ShouldNotAdvancePublicationVersionOrExposeLiveRootList()
    {
        var firstNode = CreateScoreNode("First");
        _manager.PublishEnumeration(CreateBatch(["/roots/one"], [firstNode]));

        var firstSnapshot = _manager.GetLibrarySnapshot();
        var secondSnapshot = _manager.GetLibrarySnapshot();
        var rootSongsView = _manager.RootSongs;

        Assert.Equal(firstSnapshot.Version, secondSnapshot.Version);
        Assert.Equal(firstSnapshot.HierarchyVersion, secondSnapshot.HierarchyVersion);
        Assert.NotSame(firstSnapshot.RootSongs, secondSnapshot.RootSongs);
        Assert.NotSame(firstSnapshot.RootSongs, rootSongsView);
        var mutableRoots = Assert.IsAssignableFrom<IList<SongListNode>>(
            rootSongsView);
        Assert.Throws<NotSupportedException>(() =>
            mutableRoots.Add(CreateScoreNode("Mutated")));

        _manager.PublishEnumeration(CreateBatch(["/roots/two"], [CreateScoreNode("Second")]));

        Assert.Equal(
            firstSnapshot.HierarchyVersion + 1,
            _manager.GetLibrarySnapshot().HierarchyVersion);
        Assert.Equal([firstNode], firstSnapshot.RootSongs);
        Assert.Equal([firstNode], rootSongsView);
        Assert.Equal(
            [System.IO.Path.GetFullPath("/roots/one")],
            firstSnapshot.ActiveRoots);
    }

    [Fact]
    public void PublishEmptyLibrary_ShouldPublishOneNewVersionWithEmptyHierarchyAndRoots()
    {
        _manager.PublishEnumeration(CreateBatch(
            ["/roots/one"],
            [CreateScoreNode("First")]));
        var before = _manager.GetLibrarySnapshot();
        SongLibrarySnapshot? published = null;
        _manager.SongLibraryPublished += (_, args) => published = args.Snapshot;

        _manager.PublishEmptyLibrary();

        var after = _manager.GetLibrarySnapshot();
        Assert.Equal(before.Version + 1, after.Version);
        Assert.Equal(before.HierarchyVersion + 1, after.HierarchyVersion);
        Assert.Empty(after.RootSongs);
        Assert.Empty(after.ActiveRoots);
        Assert.Equal(0, after.EnumeratedFileCount);
        Assert.Equal(0, after.DiscoveredScoreCount);
        Assert.NotNull(published);
        Assert.Equal(after.Version, published!.Version);
        Assert.Empty(published.RootSongs);
        Assert.Empty(published.ActiveRoots);
    }

    [Fact]
    public void PublishEnumeration_ShouldRaiseOneCoherentVersionedSnapshot()
    {
        var rootNode = CreateScoreNode("Published");
        SongLibrarySnapshot? published = null;
        var eventCount = 0;
        _manager.SongLibraryPublished += (_, args) =>
        {
            eventCount++;
            published = args.Snapshot;
        };

        _manager.PublishEnumeration(CreateBatch(
            ["/roots/one", "/roots/two"],
            [rootNode]));

        var current = _manager.GetLibrarySnapshot();
        Assert.Equal(1, eventCount);
        Assert.NotNull(published);
        Assert.Equal(current.Version, published!.Version);
        Assert.Equal(current.HierarchyVersion, published.HierarchyVersion);
        Assert.Equal([rootNode], published.RootSongs);
        Assert.Equal(
            [
                System.IO.Path.GetFullPath("/roots/one"),
                System.IO.Path.GetFullPath("/roots/two"),
            ],
            published.ActiveRoots);
        Assert.Equal(0, published.EnumeratedFileCount);
        Assert.Equal(0, published.DiscoveredScoreCount);
    }

    [Fact]
    public void SongLibrarySnapshot_ShouldCopyAndFreezeConstructorCollections()
    {
        var rootNode = CreateScoreNode("Stable");
        var roots = new List<SongListNode> { rootNode };
        var activeRoots = new List<string> { "/roots/one" };

        var snapshot = new SongLibrarySnapshot(
            version: 42,
            rootSongs: roots,
            activeRoots: activeRoots,
            enumeratedFileCount: 3,
            discoveredScoreCount: 2);
        roots.Clear();
        activeRoots[0] = "/roots/mutated";

        Assert.Equal([rootNode], snapshot.RootSongs);
        Assert.Equal(["/roots/one"], snapshot.ActiveRoots);
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IList<string>>(snapshot.ActiveRoots)
                .Add("/roots/extra"));
    }

    [Fact]
    public async Task SnapshotIteration_ShouldRemainStableWhileAnotherThreadPublishes()
    {
        var firstNode = CreateScoreNode("First");
        _manager.PublishEnumeration(CreateBatch(["/roots/one"], [firstNode]));
        var stableSnapshot = _manager.GetLibrarySnapshot();

        using var iterationStarted = new ManualResetEventSlim(false);
        using var releaseIteration = new ManualResetEventSlim(false);
        var iterationTask = Task.Run(() =>
        {
            var titles = new List<string>();
            foreach (var node in stableSnapshot.RootSongs)
            {
                iterationStarted.Set();
                releaseIteration.Wait();
                titles.Add(node.Title);
            }

            return titles.ToArray();
        });
        try
        {
            Assert.True(
                iterationStarted.Wait(TimeSpan.FromSeconds(5)),
                "iteration task did not start within the gate timeout");
            _manager.PublishEnumeration(CreateBatch(
                ["/roots/two"],
                [CreateScoreNode("Second")]));
            releaseIteration.Set();
            var enumeratedTitles = await iterationTask;

            Assert.Equal(["First"], enumeratedTitles);
            Assert.Equal([firstNode], stableSnapshot.RootSongs);
            Assert.Equal(
                [System.IO.Path.GetFullPath("/roots/one")],
                stableSnapshot.ActiveRoots);
        }
        finally
        {
            // Join the worker before the using-scope disposes either gate,
            // including when the wait assertion or the publication failed.
            releaseIteration.Set();
            await iterationTask;
        }
    }

    [Fact]
    public void SongLibrarySnapshot_Deconstruct_ShouldExposeAllConstructorFields()
    {
        var rootNode = CreateScoreNode("Deconstructed");
        var snapshot = new SongLibrarySnapshot(
            version: 17,
            rootSongs: new List<SongListNode> { rootNode },
            activeRoots: new List<string> { "/roots/one", "/roots/two" },
            enumeratedFileCount: 9,
            discoveredScoreCount: 5,
            hierarchyVersion: 7);

        var (version, rootSongs, activeRoots, enumeratedFileCount, discoveredScoreCount, hierarchyVersion) = snapshot;

        Assert.Equal(17, version);
        Assert.Equal([rootNode], rootSongs);
        Assert.Equal(["/roots/one", "/roots/two"], activeRoots);
        Assert.Equal(9, enumeratedFileCount);
        Assert.Equal(5, discoveredScoreCount);
        Assert.Equal(7, hierarchyVersion);
    }

    [Fact]
    public void SongLibraryPublishedEventArgs_Constructor_ShouldRejectNullSnapshot()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new SongLibraryPublishedEventArgs(null!));
    }

    [Fact]
    public void SongLibraryPublishedEventArgs_ShouldExposeThePublishedSnapshot()
    {
        var snapshot = new SongLibrarySnapshot(
            version: 3,
            rootSongs: new List<SongListNode> { CreateScoreNode("Event") },
            activeRoots: new List<string> { "/roots/one" },
            enumeratedFileCount: 1,
            discoveredScoreCount: 1);

        var args = new SongLibraryPublishedEventArgs(snapshot);

        Assert.Same(snapshot, args.Snapshot);
    }

    public void Dispose()
    {
    }

    private static SongEnumerationBatch CreateBatch(
        IReadOnlyList<string> activeRoots,
        IReadOnlyList<SongListNode> rootNodes)
    {
        return new SongEnumerationBatch
        {
            ActiveRoots = activeRoots,
            DiscoveredChartPaths = new HashSet<string>(StringComparer.Ordinal),
            Candidates = new List<SongImportCandidate>(),
            RootNodes = rootNodes.ToList(),
            PendingSongs = new List<PendingSongNode>(),
            Errors = new List<SongEnumerationError>(),
            IsComplete = true,
        };
    }

    private static SongListNode CreateScoreNode(string title) => new()
    {
        Type = NodeType.Score,
        Title = title,
    };
}
