using DTXMania.E2E.Fixtures;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.EntityFrameworkCore;

namespace DTXMania.E2E.Support;

/// <summary>
/// Stands in for a finished unassisted run by writing its score through the production
/// <see cref="SongScoreStore"/>. The library must already be scanned and the game shut down.
/// </summary>
public static class E2EScoreSeeding
{
    /// <summary>Notes of the written run, so that a whole percent is a whole note count.</summary>
    public const int RunNotes = 100;

    /// <summary>
    /// Writes one drum run of the chart and returns the chart's id.
    /// <paramref name="rate"/> is its Playing Skill: that many notes of
    /// <see cref="RunNotes"/> are Perfect and chained, the rest are Miss.
    /// </summary>
    public static async Task<int> SaveRunAsync(
        E2EFixture fixture,
        string chartPath,
        int rate,
        bool clearFlag,
        int playSpeedPercent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var options = new DbContextOptionsBuilder<SongDbContext>()
            .UseSqlite($"Data Source={Path.Combine(fixture.AppDataRoot, "songs.db")}")
            .Options;

        var storedPath = SongPathIdentity.Normalize(chartPath);
        int chartId;
        int chartLevel;
        int chartLevelDec;
        await using (var context = new SongDbContext(options))
        {
            var chart = await context.SongCharts
                .Where(c => c.FilePath == storedPath)
                .Select(c => new { c.Id, c.DrumLevel, c.DrumLevelDec })
                .SingleAsync(cancellationToken);
            chartId = chart.Id;
            chartLevel = chart.DrumLevel;
            chartLevelDec = chart.DrumLevelDec;
        }

        var summary = new PerformanceSummary
        {
            RunId = Guid.NewGuid(),
            PlaySpeedPercent = playSpeedPercent,
            PitchSemitones = PitchRange.Default,
            Score = rate * (ScoreManager.MaxScore / RunNotes),
            ClearFlag = clearFlag,
            PerfectCount = rate,
            GreatCount = 0,
            GoodCount = 0,
            PoorCount = 0,
            MissCount = RunNotes - rate,
            MaxCombo = rate,
            TotalNotes = RunNotes,
            PlayingSkill = rate,
            GameSkill = SongScore.CalculateGameSkill(rate, chartLevel, chartLevelDec),
            ChartLevel = chartLevel,
            ChartLevelDec = chartLevelDec,
            UsedAutoPlay = false,
            CompletionReason = clearFlag ? CompletionReason.SongComplete : CompletionReason.PlayerFailed,
        };

        using var database = new SongDatabase(options);
        var result = await new SongScoreStore(database)
            .UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, summary, cancellationToken);
        Assert.True(result.IsSuccess, result.ErrorMessage);
        return chartId;
    }
}
