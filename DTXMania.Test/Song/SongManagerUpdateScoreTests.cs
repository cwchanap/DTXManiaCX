using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Song;

[Trait("Category", "Unit")]
public class SongManagerUpdateScoreTests : IDisposable
{
    private readonly SongLibrary _manager;
    private readonly string _testRoot;
    private readonly string _testDbPath;

    public SongManagerUpdateScoreTests()
    {
        _testRoot = Path.Combine(
            Path.GetTempPath(),
            "DTXManiaCX_Tests",
            nameof(SongManagerUpdateScoreTests),
            Guid.NewGuid().ToString("N"));
        _testDbPath = Path.Combine(_testRoot, "songs.db");

        Directory.CreateDirectory(_testRoot);

        // The manager's own database lives inside _testRoot so Dispose's
        // recursive delete removes it (HPA-801 fix wave).
        _manager = new SongLibrary(new SongDatabase(_testDbPath));
    }

    public void Dispose()
    {
        _manager.Dispose();

        try
        {
            if (Directory.Exists(_testRoot))
            {
                Directory.Delete(_testRoot, true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public async Task UpdateScoreAsync_WithPerformanceSummary_ShouldPersistSkill()
    {
        var songsRoot = Path.Combine(_testRoot, "SkillSongs");
        var songFolder = Path.Combine(songsRoot, "Skill Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "skill.dtx"), "Skill Song", "Test Artist", "Pop", 78);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var songs = await new SongCatalogStore(db).GetSongsAsync();
        var chart = Assert.Single(songs).Charts.First();

        var summary = new PerformanceSummary
        {
            Score = 800_000,
            MaxCombo = 120,
            ClearFlag = true,
            PerfectCount = 100,
            GreatCount = 20,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 120,
            PlayingSkill = 100.0,
            GameSkill = 162.6,
            ChartLevel = 78,
            ChartLevelDec = 33
        };

        var result = await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

        Assert.True(result.IsSuccess);

        var score = await new SongScoreStore(ManagerDatabaseService!).GetScoreWithHistoryAsync(
            chart.Id, EInstrumentPart.DRUMS, PlaySpeedRange.Default);
        Assert.NotNull(score);
        Assert.Equal(chart.Id, score!.ChartId);
        Assert.Equal(800_000, score.BestScore);
        Assert.Equal(162.6, score.HighSkill, 1);
        Assert.Equal(162.6, score.SongSkill, 1);
        Assert.True(score.FullCombo);
    }

    [Fact]
    public async Task UpdateScoreAsync_GuitarLevelMetadataOnDrumChart_ShouldPublishAndHydrateDrumsScore()
    {
        var songsRoot = Path.Combine(_testRoot, "GuitarLevelDrumSongs");
        var songFolder = Path.Combine(songsRoot, "Guitar Level Drum Song");
        Directory.CreateDirectory(songFolder);
        await File.WriteAllTextAsync(Path.Combine(songFolder, "drums.dtx"), """
#TITLE: Guitar Level Drum Song
#ARTIST: Test Artist
#BPM: 120
#GLEVEL: 70
#00002:11111111
#00011:01010101
""");
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();
        Assert.True(chart.DrumNoteCount > 0);
        Assert.Equal(70, chart.GuitarLevel);

        var (scoreNode, metadata) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(scoreNode);
        Assert.NotNull(metadata);
        Assert.Equal(EInstrumentPart.DRUMS, metadata!.Instrument);
        Assert.Equal(70, metadata.DifficultyLevel);
        var difficultyIndex = Array.IndexOf(scoreNode!.Scores, metadata);

        var summary = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = 100,
            Score = 900_000,
            MaxCombo = 100,
            ClearFlag = true,
            PerfectCount = 100,
            TotalNotes = 100,
            PlayingSkill = 90.0,
            GameSkill = 140.0,
            ChartLevel = 70,
            CompletionReason = CompletionReason.SongComplete,
        };

        var result = await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

        Assert.Equal(ScoreSaveStatus.Saved, result.Status);
        var refreshed = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(refreshed);
        Assert.Equal(EInstrumentPart.DRUMS, refreshed!.Instrument);
        Assert.Equal(70, refreshed.DifficultyLevel);
        Assert.Equal(1, refreshed.PlayCount);

        await _manager.RefreshSongListFromDatabaseAsync();

        var (rehydratedNode, rehydratedMetadata) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(rehydratedNode);
        Assert.NotNull(rehydratedMetadata);
        var rehydratedIndex = Array.IndexOf(rehydratedNode!.Scores, rehydratedMetadata);
        var rehydrated = rehydratedNode.GetScore(rehydratedIndex, 100);
        Assert.NotNull(rehydrated);
        Assert.Equal(EInstrumentPart.DRUMS, rehydrated!.Instrument);
        Assert.Equal(70, rehydrated.DifficultyLevel);
        Assert.Equal(1, rehydrated.PlayCount);
        Assert.Equal(900_000, rehydrated.BestScore);
    }

    [Theory]
    [InlineData("GLEVEL", 70)]
    [InlineData("BLEVEL", 88)]
    public async Task UpdateScoreAsync_StringOnlyChart_ShouldSaveAndPublishDrumsScore(
        string levelHeader,
        int expectedLevel)
    {
        var songsRoot = Path.Combine(_testRoot, "StringOnlySongs");
        var songFolder = Path.Combine(songsRoot, "String Only Song");
        Directory.CreateDirectory(songFolder);
        await File.WriteAllTextAsync(Path.Combine(songFolder, "string-only.dtx"), $"""
#TITLE: String Only Song
#ARTIST: Test Artist
#BPM: 120
#{levelHeader}: {expectedLevel}
""");
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();
        Assert.Equal(0, chart.DrumNoteCount);

        var (scoreNode, metadata) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(scoreNode);
        Assert.NotNull(metadata);
        Assert.Equal(EInstrumentPart.DRUMS, metadata!.Instrument);
        Assert.Equal(expectedLevel, metadata.DifficultyLevel);
        var difficultyIndex = Array.IndexOf(scoreNode!.Scores, metadata);

        var summary = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = 100,
            Score = 900_000,
            MaxCombo = 100,
            ClearFlag = true,
            PerfectCount = 100,
            TotalNotes = 100,
            PlayingSkill = 90.0,
            GameSkill = 140.0,
            ChartLevel = expectedLevel,
            CompletionReason = CompletionReason.SongComplete,
        };

        var result = await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

        Assert.Equal(ScoreSaveStatus.Saved, result.Status);
        var refreshed = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(refreshed);
        Assert.Equal(EInstrumentPart.DRUMS, refreshed!.Instrument);
        Assert.Equal(expectedLevel, refreshed.DifficultyLevel);
        Assert.Equal(1, refreshed.PlayCount);
        Assert.Equal(900_000, refreshed.BestScore);

        await _manager.RefreshSongListFromDatabaseAsync();

        var (rehydratedNode, rehydratedMetadata) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(rehydratedNode);
        Assert.NotNull(rehydratedMetadata);
        var rehydratedIndex = Array.IndexOf(rehydratedNode!.Scores, rehydratedMetadata);
        var rehydrated = rehydratedNode.GetScore(rehydratedIndex, 100);
        Assert.NotNull(rehydrated);
        Assert.Equal(EInstrumentPart.DRUMS, rehydrated!.Instrument);
        Assert.Equal(expectedLevel, rehydrated.DifficultyLevel);
        Assert.Equal(1, rehydrated.PlayCount);
        Assert.Equal(900_000, rehydrated.BestScore);
    }

    [Fact]
    public async Task UpdateScoreAsync_WhenDatabaseUnavailable_ShouldReturnFailed()
    {
        // HPA-801: the database is never null, but this fixture never initializes
        // it — the save reports the pre-extraction unavailable result instead of
        // leaking CreateContext's InvalidOperationException onto the Result screen.
        var result = await _manager.Scores.UpdateScoreAsync(
            1, EInstrumentPart.DRUMS, new PerformanceSummary());

        Assert.False(result.IsSuccess);
        Assert.Equal(ScoreSaveStatus.Failed, result.Status);
        Assert.Equal(
            "The song database is unavailable, so the result could not be saved.",
            result.ErrorMessage);
    }

    [Fact]
    public async Task UpdateScoreAsync_WhenSummaryInvalid_ShouldThrowArgumentOutOfRange()
    {
        // Non-canonical play speed is rejected before any database access.
        await _manager.InitializeAsync();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _manager.Scores.UpdateScoreAsync(
                1,
                EInstrumentPart.DRUMS,
                new PerformanceSummary { PlaySpeedPercent = 123 }));
    }

    [Fact]
    public async Task UpdateScoreAsync_ShouldKeepTheBestProgressRecordAndPublishIt()
    {
        var songsRoot = Path.Combine(_testRoot, "ProgressSongs");
        var songFolder = Path.Combine(songsRoot, "Progress Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "progress.dtx"), "Progress Song", "Test Artist", "Rock", 50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();
        var (scoreNode, drumScore) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        var difficultyIndex = Array.IndexOf(scoreNode!.Scores, drumScore);

        static string Reached(int sections) => new string('2', sections) + new string('0', 64 - sections);
        async Task<string?> SaveAsync(bool cleared, double gameSkill, string record)
        {
            var result = await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, new PerformanceSummary
            {
                Score = 100_000,
                ClearFlag = cleared,
                TotalNotes = 100,
                PlayingSkill = 50.0,
                GameSkill = gameSkill,
                ChartLevel = 50,
                ProgressRecord = record
            });
            Assert.True(result.IsSuccess);
            var stored = await new SongScoreStore(db).GetScoreWithHistoryAsync(
                chart.Id, EInstrumentPart.DRUMS, PlaySpeedRange.Default);
            Assert.Equal(stored!.ProgressBar, scoreNode.GetScore(difficultyIndex, 100)!.ProgressBar);
            return stored.ProgressBar;
        }

        Assert.Equal(Reached(20), await SaveAsync(true, 30.0, Reached(20)));
        // A failed run that got less far keeps the record; one that got further takes it.
        Assert.Equal(Reached(20), await SaveAsync(false, 20.0, Reached(10)));
        Assert.Equal(Reached(30), await SaveAsync(false, 20.0, Reached(30)));
        // A clear without a new skill record keeps it; a new skill record takes it.
        Assert.Equal(Reached(30), await SaveAsync(true, 25.0, Reached(64)));
        Assert.Equal(Reached(64), await SaveAsync(true, 90.0, Reached(64)));
    }

    [Fact]
    public async Task UpdateScoreAsync_WithSummary_ShouldRefreshInMemoryPlayHistoryBadge()
    {
        // Regression: after saving a CX play, the in-memory SongListNode's
        // PlayHistoryLines cache must reflect the just-finished play so the
        // play-history badge is correct when the user returns to SongSelect
        // without a full song-database reload.
        var songsRoot = Path.Combine(_testRoot, "BadgeSongs");
        var songFolder = Path.Combine(songsRoot, "Badge Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "badge.dtx"), "Badge Song", "Test Artist", "Rock", 50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var songs = await new SongCatalogStore(db).GetSongsAsync();
        var chart = Assert.Single(songs).Charts.First();

        // Find the in-memory score node and capture a reference to its score object.
        var (scoreNode, drumScore) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(scoreNode);
        Assert.NotNull(drumScore);
        var difficultyIndex = Array.IndexOf(scoreNode!.Scores, drumScore);
        Assert.True(difficultyIndex >= 0);
        Assert.Empty(drumScore!.PlayHistoryLines);
        Assert.Equal(0, drumScore.PlayCount);

        var summary = new PerformanceSummary
        {
            Score = 950_000,
            MaxCombo = 100,
            ClearFlag = true,
            PerfectCount = 95,
            GreatCount = 5,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 100,
            PlayingSkill = 95.0,
            GameSkill = 150.0,
            ChartLevel = 50,
            ChartLevelDec = 0
        };

        var result = await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);
        Assert.True(result.IsSuccess);

        var refreshed = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(refreshed);
        Assert.NotSame(drumScore, refreshed);
        Assert.Equal(0, drumScore.PlayCount);
        Assert.Equal(1, refreshed!.PlayCount);
        Assert.NotEmpty(refreshed.PlayHistoryLines);
        Assert.Contains(refreshed.PlayHistoryLines, line => line.Contains("Cleared"));
        Assert.Equal(950_000, refreshed.BestScore);
    }

    [Fact]
    public async Task UpdateScoreAsync_WithSummary_ShouldRefreshInMemoryPlayHistoryOnSecondPlay()
    {
        // Two consecutive plays: the badge should show both, newest-first.
        var songsRoot = Path.Combine(_testRoot, "BadgeSongs2");
        var songFolder = Path.Combine(songsRoot, "Badge Song 2");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "badge2.dtx"), "Badge Song 2", "Test Artist", "Rock", 50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var songs = await new SongCatalogStore(db).GetSongsAsync();
        var chart = Assert.Single(songs).Charts.First();

        var (scoreNode, drumScore) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(scoreNode);
        Assert.NotNull(drumScore);
        var difficultyIndex = Array.IndexOf(scoreNode!.Scores, drumScore);
        Assert.True(difficultyIndex >= 0);

        var summary1 = new PerformanceSummary
        {
            Score = 800_000,
            MaxCombo = 80,
            ClearFlag = true,
            PerfectCount = 80,
            GreatCount = 20,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 100,
            PlayingSkill = 80.0,
            GameSkill = 120.0,
            ChartLevel = 50,
            ChartLevelDec = 0
        };
        await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary1);

        var firstRefresh = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(firstRefresh);
        Assert.Single(firstRefresh!.PlayHistoryLines);
        Assert.Equal(1, firstRefresh.PlayCount);

        var summary2 = new PerformanceSummary
        {
            Score = 900_000,
            MaxCombo = 90,
            ClearFlag = false,
            PerfectCount = 90,
            GreatCount = 10,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 100,
            PlayingSkill = 90.0,
            GameSkill = 135.0,
            ChartLevel = 50,
            ChartLevelDec = 0
        };
        await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary2);

        var secondRefresh = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(secondRefresh);
        Assert.NotSame(firstRefresh, secondRefresh);
        Assert.Equal(1, firstRefresh.PlayCount);
        Assert.Equal(2, secondRefresh!.PlayCount);
        Assert.Equal(2, secondRefresh.PlayHistoryLines.Count);
        // The most-recent play (DisplayOrder ascending after merger's newest-first
        // re-order) should mention "Failed" since summary2 had ClearFlag=false.
        Assert.Contains(secondRefresh.PlayHistoryLines, line => line.Contains("Failed"));
    }

    [Fact]
    public async Task UpdateScoreAsync_WithSummary_OnSetDefNode_ShouldNotUpdateDifferentSongWithSameDifficulty()
    {
        // Regression: two set.def songs share the same drum difficulty level.
        // Durable chart IDs must keep the in-memory refresh scoped to the played chart.
        var songsRoot = Path.Combine(_testRoot, "SetDefSongs");

        // Two set.def folders, each with a single chart at DLEVEL 50 (collision).
        await CreateSetDefSongAsync(songsRoot, "First SetDef Song", "first.dtx");
        await CreateSetDefSongAsync(songsRoot, "Second SetDef Song", "second.dtx");
        await InitializeAndEnumerateAsync(songsRoot);

        // Both in-memory nodes should carry their committed chart identities.
        var firstNode = FindScoreNodeByTitle(_manager.RootSongs, "First SetDef Song");
        var secondNode = FindScoreNodeByTitle(_manager.RootSongs, "Second SetDef Song");
        Assert.NotNull(firstNode);
        Assert.NotNull(secondNode);
        var firstScore = Assert.Single(firstNode!.Scores, s => s != null && s.Instrument == EInstrumentPart.DRUMS)!;
        var secondScore = Assert.Single(secondNode!.Scores, s => s != null && s.Instrument == EInstrumentPart.DRUMS)!;
        var firstDifficultyIndex = Array.IndexOf(firstNode.Scores, firstScore);
        var secondDifficultyIndex = Array.IndexOf(secondNode.Scores, secondScore);

        var db = ManagerDatabaseService!;
        var persistedSongs = await new SongCatalogStore(db).GetSongsAsync();
        var firstSong = persistedSongs.Single(
            song => song.Title == "First SetDef Song");
        var secondSong = persistedSongs.Single(
            song => song.Title == "Second SetDef Song");
        var firstChart = firstSong.Charts.First();
        var secondChart = secondSong.Charts.First();
        Assert.Equal(firstChart.Id, firstScore.ChartId);
        Assert.Equal(secondChart.Id, secondScore.ChartId);
        Assert.NotEqual(firstScore.ChartId, secondScore.ChartId);

        var summary = new PerformanceSummary
        {
            Score = 910_000,
            MaxCombo = 90,
            ClearFlag = true,
            PerfectCount = 90,
            GreatCount = 10,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 100,
            PlayingSkill = 90.0,
            GameSkill = 140.0,
            ChartLevel = 50,
            ChartLevelDec = 0
        };
        var result = await _manager.Scores.UpdateScoreAsync(secondChart.Id, EInstrumentPart.DRUMS, summary);
        Assert.True(result.IsSuccess);

        // The played song's cached score must reflect the play ...
        var refreshedSecond = secondNode.GetScore(secondDifficultyIndex, 100);
        Assert.NotNull(refreshedSecond);
        Assert.Equal(1, refreshedSecond!.PlayCount);
        Assert.Equal(910_000, refreshedSecond.BestScore);
        Assert.Equal(secondChart.Id, refreshedSecond.ChartId);

        // ... and the OTHER song's cache must remain untouched (the bug would have
        // overwritten firstScore and stamped it with secondChart.Id).
        var refreshedFirst = firstNode.GetScore(firstDifficultyIndex, 100);
        Assert.NotNull(refreshedFirst);
        Assert.Equal(0, refreshedFirst!.PlayCount);
        Assert.Equal(0, refreshedFirst.BestScore);
        Assert.Equal(firstChart.Id, refreshedFirst.ChartId);
    }

    [Fact]
    public async Task UpdateScoreAsync_NonDefaultSpeed_RefreshesAllMatchingNodesOnly()
    {
        var songsRoot = Path.Combine(_testRoot, "VariantSongs");
        var songFolder = Path.Combine(songsRoot, "Variant Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(
            Path.Combine(songFolder, "variant.dtx"),
            "Variant Song",
            "Test Artist",
            "Rock",
            50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();
        var (canonicalNode, metadata) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(canonicalNode);
        Assert.NotNull(metadata);
        var difficultyIndex = Array.IndexOf(canonicalNode!.Scores, metadata);
        var defaultBefore = canonicalNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(defaultBefore);

        var duplicateNode = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSongId = canonicalNode.DatabaseSongId,
        };
        duplicateNode.SetScore(difficultyIndex, metadata!.Clone());
        var roots = GetPrivateField<List<SongListNode>>(_manager, "_rootSongs");
        Assert.NotNull(roots);
        roots!.Add(duplicateNode);

        var summary = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = 75,
            PitchSemitones = -3,
            Score = 875_000,
            MaxCombo = 90,
            ClearFlag = true,
            PerfectCount = 90,
            GreatCount = 10,
            TotalNotes = 100,
            PlayingSkill = 90.0,
            GameSkill = 140.0,
            ChartLevel = 50,
            CompletionReason = CompletionReason.SongComplete,
        };

        var result = await _manager.Scores.UpdateScoreAsync(
            chart.Id,
            EInstrumentPart.DRUMS,
            summary);

        Assert.True(result.IsSuccess);
        var canonicalSlow = canonicalNode.GetScore(difficultyIndex, 75);
        var duplicateSlow = duplicateNode.GetScore(difficultyIndex, 75);
        Assert.NotNull(canonicalSlow);
        Assert.NotNull(duplicateSlow);
        Assert.Equal(875_000, canonicalSlow!.BestScore);
        Assert.Equal(875_000, duplicateSlow!.BestScore);
        Assert.Equal(-3, Assert.Single(canonicalSlow.PerformanceHistory).PitchSemitones);
        var defaultAfter = canonicalNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(defaultAfter);
        Assert.Equal(defaultBefore!.BestScore, defaultAfter!.BestScore);
        Assert.Equal(0, defaultBefore.PlayCount);
        Assert.Equal(0, defaultAfter.PlayCount);
        Assert.Equal(100, canonicalNode.Scores[difficultyIndex]!.PlaySpeedPercent);
    }

    /// <summary>
    /// Walks the song-list tree to find the NodeType.Score node whose Scores array
    /// contains a drum entry matching <paramref name="chartId"/>. Returns the node
    /// and the score object (by reference) so the caller can assert on in-place
    /// mutations.
    /// </summary>
    private static (SongListNode? Node, SongScore? Score) FindScoreByChartId(
        System.Collections.Generic.IReadOnlyList<SongListNode> roots, int chartId)
    {
        foreach (var root in roots)
        {
            var found = FindScoreByChartIdRecursive(root, chartId);
            if (found.Node != null)
                return found;
        }
        return (null, null);
    }

    private static (SongListNode? Node, SongScore? Score) FindScoreByChartIdRecursive(
        SongListNode node, int chartId)
    {
        if (node.Type == NodeType.Score)
        {
            foreach (var score in node.Scores)
            {
                if (score != null && score.ChartId == chartId)
                    return (node, score);
            }
        }

        if (node.Children != null)
        {
            foreach (var child in node.Children)
            {
                var found = FindScoreByChartIdRecursive(child, chartId);
                if (found.Node != null)
                    return found;
            }
        }

        return (null, null);
    }

    /// <summary>
    /// Walks the song-list tree to find the first NodeType.Score node whose Title
    /// matches. Used to locate set.def nodes by title since set.def groups are
    /// keyed by set-definition path rather than individual chart ids.
    /// </summary>
    private static SongListNode? FindScoreNodeByTitle(
        System.Collections.Generic.IReadOnlyList<SongListNode> roots, string title)
    {
        foreach (var root in roots)
        {
            var found = FindScoreNodeByTitleRecursive(root, title);
            if (found != null)
                return found;
        }
        return null;
    }

    private static SongListNode? FindScoreNodeByTitleRecursive(SongListNode node, string title)
    {
        if (node.Type == NodeType.Score && string.Equals(node.Title, title, StringComparison.Ordinal))
            return node;

        if (node.Children != null)
        {
            foreach (var child in node.Children)
            {
                var found = FindScoreNodeByTitleRecursive(child, title);
                if (found != null)
                    return found;
            }
        }
        return null;
    }

    private async Task InitializeAndEnumerateAsync(string songsRoot)
    {
        var initialized = await _manager.InitializeAsync();
        Assert.True(initialized);

        var result = await _manager.EnumerateAndImportSongsAsync(new[] { songsRoot });
        Assert.True(result.Batch.Candidates.Count >= 1);
        Assert.NotNull(ManagerDatabaseService);
    }

    /// <summary>
    /// The initialized database service is stored in a private field swapped
    /// under the manager lock; tests read it via the established reflection
    /// seam after the test-only DatabaseService accessor was removed
    /// (HPA-801 Decision 0).
    /// </summary>
    private SongDatabase ManagerDatabaseService => _manager.Database;

    private static async Task CreateDtxFileAsync(string path, string title, string artist, string genre, int drumLevel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, $"""
#TITLE: {title}
#ARTIST: {artist}
#GENRE: {genre}
#BPM: 120
#DLEVEL: {drumLevel}
#00002:11111111
#00011:01010101
""");
    }

    /// <summary>
    /// Creates a set.def-backed song folder with a single difficulty chart. The
    /// resulting in-memory node carries persisted non-zero ChartId values
    /// assigned by the database during enumeration. All such songs use the same
    /// drum level (50) so a difficulty-only fallback would collide across songs.
    /// </summary>
    private static async Task CreateSetDefSongAsync(string root, string title, string dtxFileName)
    {
        var folder = Path.Combine(root, title);
        Directory.CreateDirectory(folder);

        await File.WriteAllTextAsync(Path.Combine(folder, "set.def"), $"""
#TITLE {title}
#L1FILE {dtxFileName}
""");

        await File.WriteAllTextAsync(Path.Combine(folder, dtxFileName), $"""
#TITLE: {title}
#ARTIST: SetDef Artist
#BPM: 120
#DLEVEL: 50
#00002:11111111
#00011:01010101
""");
    }

    [Fact]
    public async Task UpdateScoreAsync_WithSummary_WhenInMemoryRefreshPublishesNoNode_ShouldReturnFailed()
    {
        // Contract (plan invariant 8): "The Result stage cannot report a save as
        // successful until the database write and matching in-memory refresh have
        // completed." When the in-memory song list has no matching node for the
        // just-saved chart (e.g. it was cleared/rebuilt between the save and the
        // refresh), the refresh publishes nothing and UpdateScoreAsync must report
        // Failed even though the database write committed. The player can retry;
        // the retry is idempotent (RunId receipt) and will surface AlreadySaved
        // once the refresh finds a matching node.
        var songsRoot = Path.Combine(_testRoot, "NoNodeSongs");
        var songFolder = Path.Combine(songsRoot, "NoNode Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "none.dtx"), "NoNode Song", "Test Artist", "Rock", 50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();

        // Simulate the in-memory list being empty (cleared/rebuilt between save
        // and refresh) so PublishNodeScoreVariant finds no matching node.
        var roots = GetPrivateField<List<SongListNode>>(_manager, "_rootSongs");
        Assert.NotNull(roots);
        var originalRoots = roots!.ToList();
        roots.Clear();

        try
        {
            var summary = new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                PlaySpeedPercent = 100,
                Score = 900_000,
                MaxCombo = 100,
                ClearFlag = true,
                PerfectCount = 100,
                TotalNotes = 100,
                PlayingSkill = 90.0,
                GameSkill = 140.0,
                ChartLevel = 50,
                CompletionReason = CompletionReason.SongComplete,
            };

            var result = await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

            // The DB write committed, but no in-memory node was refreshed.
            Assert.Equal(ScoreSaveStatus.Failed, result.Status);
            Assert.True(result.IsStored);
            Assert.Contains("could not be refreshed", result.ErrorMessage ?? string.Empty);
        }
        finally
        {
            // Restore the roots so Dispose can clean up cleanly.
            roots.AddRange(originalRoots);
        }
    }

    [Fact]
    public async Task UpdateScoreAsync_WithSummary_WhenInMemoryRefreshSucceeds_ShouldReturnSaved()
    {
        // Positive control for the refresh contract: when the in-memory list
        // contains the matching node, the save returns Saved (not Failed).
        var songsRoot = Path.Combine(_testRoot, "RefreshOkSongs");
        var songFolder = Path.Combine(songsRoot, "RefreshOk Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "ok.dtx"), "RefreshOk Song", "Test Artist", "Rock", 50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();

        var summary = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = 100,
            Score = 900_000,
            MaxCombo = 100,
            ClearFlag = true,
            PerfectCount = 100,
            TotalNotes = 100,
            PlayingSkill = 90.0,
            GameSkill = 140.0,
            ChartLevel = 50,
            CompletionReason = CompletionReason.SongComplete,
        };

        var result = await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary);

        Assert.Equal(ScoreSaveStatus.Saved, result.Status);
    }

    /// <summary>
    /// Regression: a stale score snapshot that lost the publication race must
    /// not overwrite a newer snapshot already published by a concurrent refresh.
    /// The detached DB read in RefreshInMemoryScoreForChartAsync runs outside
    /// _lockObject, so a caller that read an older snapshot (e.g. PlayCount=1)
    /// can arrive at the publication lock after a concurrent caller has already
    /// published a newer snapshot (PlayCount=2). This test simulates that exact
    /// post-race state — a node already holding PlayCount=2, and a stale
    /// PlayCount=1 snapshot presented for publication — and asserts the guard
    /// skips the stale publication (returns AlreadyCurrent) instead of
    /// regressing the live variant.
    /// </summary>
    [Fact]
    public async Task PublishNodeScoreVariant_WhenStaleSnapshotArrivesAfterNewerPublication_ShouldSkipAndReportAlreadyCurrent()
    {
        var songsRoot = Path.Combine(_testRoot, "RaceGuardSongs");
        var songFolder = Path.Combine(songsRoot, "Race Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "race.dtx"), "Race Song", "Test Artist", "Rock", 50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();

        // Two real saves so the DB and the in-memory node both reach PlayCount=2.
        // This is the state the winning concurrent caller would have published.
        var summary1 = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = 100,
            Score = 800_000,
            MaxCombo = 80,
            ClearFlag = true,
            PerfectCount = 80,
            GreatCount = 20,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 100,
            PlayingSkill = 80.0,
            GameSkill = 120.0,
            ChartLevel = 50,
            ChartLevelDec = 0,
            CompletionReason = CompletionReason.SongComplete,
        };
        var summary2 = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = 100,
            Score = 900_000,
            MaxCombo = 90,
            ClearFlag = true,
            PerfectCount = 90,
            GreatCount = 10,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 100,
            PlayingSkill = 90.0,
            GameSkill = 135.0,
            ChartLevel = 50,
            ChartLevelDec = 0,
            CompletionReason = CompletionReason.SongComplete,
        };
        await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary1);
        await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, summary2);

        var (scoreNode, drumScore) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(scoreNode);
        Assert.NotNull(drumScore);
        var difficultyIndex = Array.IndexOf(scoreNode!.Scores, drumScore);
        var liveVariant = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(liveVariant);
        Assert.Equal(2, liveVariant!.PlayCount);
        Assert.Equal(900_000, liveVariant.BestScore);

        // Build the stale snapshot the losing caller would have read: PlayCount=1,
        // BestScore=800_000, older LastPlayedAt. This is exactly what
        // GetScoreWithHistoryAsync would have returned if the read happened before
        // the second save committed.
        var staleSnapshot = new SongScore
        {
            ChartId = chart.Id,
            Instrument = EInstrumentPart.DRUMS,
            PlaySpeedPercent = 100,
            PlayCount = 1,
            BestScore = 800_000,
            LastPlayedAt = liveVariant.LastPlayedAt!.Value.AddSeconds(-30),
            Chart = liveVariant.Chart,
            DifficultyLevel = liveVariant.DifficultyLevel,
        };

        // Invoke the private static guard directly with the stale snapshot. This
        // exercises the exact code path the losing caller would hit when it
        // acquires the lock after the winner has already published.
        var outcome = SongLibrary.PublishNodeScoreVariant(
            scoreNode,
            chart.Id,
            EInstrumentPart.DRUMS,
            100,
            staleSnapshot);

        Assert.Equal(ScoreRefreshOutcome.AlreadyCurrent, outcome);

        // The live variant must be unchanged — the stale snapshot did not overwrite it.
        var afterGuard = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(afterGuard);
        Assert.Same(liveVariant, afterGuard);
        Assert.Equal(2, afterGuard!.PlayCount);
        Assert.Equal(900_000, afterGuard.BestScore);
    }

    /// <summary>
    /// Barrier-controlled concurrent regression: two UpdateScoreAsync calls for the
    /// same chart/instrument/speed released simultaneously must leave the in-memory
    /// PlayCount equal to the database PlayCount. Without the stale-snapshot guard,
    /// the caller whose detached DB read resolved first (older PlayCount) but whose
    /// lock acquisition landed last would overwrite the newer publication, leaving
    /// the in-memory PlayCount behind the database. With the guard, the older
    /// snapshot is skipped and the in-memory state stays consistent.
    /// </summary>
    [Fact]
    public async Task UpdateScoreAsync_ConcurrentSavesForSameScoreKey_ShouldNotRegressInMemoryPlayCount()
    {
        var songsRoot = Path.Combine(_testRoot, "ConcurrentRaceSongs");
        var songFolder = Path.Combine(songsRoot, "Concurrent Song");
        Directory.CreateDirectory(songFolder);

        await CreateDtxFileAsync(Path.Combine(songFolder, "concurrent.dtx"), "Concurrent Song", "Test Artist", "Rock", 50);
        await InitializeAndEnumerateAsync(songsRoot);

        var db = ManagerDatabaseService!;
        var chart = Assert.Single(await new SongCatalogStore(db).GetSongsAsync()).Charts.First();

        var barrier = new Barrier(participantCount: 2);

        PerformanceSummary MakeSummary(int score, int skill) => new()
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = 100,
            Score = score,
            MaxCombo = 90,
            ClearFlag = true,
            PerfectCount = 90,
            GreatCount = 10,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = 0,
            TotalNotes = 100,
            PlayingSkill = skill,
            GameSkill = skill * 1.5,
            ChartLevel = 50,
            ChartLevelDec = 0,
            CompletionReason = CompletionReason.SongComplete,
        };

        var callerA = Task.Run(async () =>
        {
            barrier.SignalAndWait();
            return await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, MakeSummary(810_000, 81));
        });
        var callerB = Task.Run(async () =>
        {
            barrier.SignalAndWait();
            return await _manager.Scores.UpdateScoreAsync(chart.Id, EInstrumentPart.DRUMS, MakeSummary(920_000, 92));
        });

        var results = await Task.WhenAll(callerA, callerB);
        Assert.All(results, r => Assert.True(r.IsSuccess,
            $"Both concurrent saves should succeed; saw status={r.Status} message={r.ErrorMessage}"));

        // The database must reflect both plays.
        var dbScore = await new SongScoreStore(db).GetScoreWithHistoryAsync(chart.Id, EInstrumentPart.DRUMS, 100);
        Assert.NotNull(dbScore);
        Assert.Equal(2, dbScore!.PlayCount);

        // The in-memory variant must agree with the database. Without the guard,
        // the losing caller's older snapshot (PlayCount=1) could overwrite the
        // winner's PlayCount=2, leaving the live variant behind the database.
        var (scoreNode, drumScore) = FindScoreByChartId(_manager.RootSongs, chart.Id);
        Assert.NotNull(scoreNode);
        Assert.NotNull(drumScore);
        var difficultyIndex = Array.IndexOf(scoreNode!.Scores, drumScore);
        var liveVariant = scoreNode.GetScore(difficultyIndex, 100);
        Assert.NotNull(liveVariant);
        Assert.Equal(dbScore.PlayCount, liveVariant!.PlayCount);
    }
}
