using System.Text.Json;
using DTXMania.Automation.Telemetry;

namespace DTXMania.Automation.Tests.Telemetry;

public sealed class GameStateSnapshotTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public void Deserialize_CamelCaseTelemetry_ShouldExposeAllConsumedFields()
    {
        const string json = """
            {
              "currentStage":"PerformanceStage",
              "customData":{
                "telemetry":{
                  "stageType":"Performance",
                  "selectedSongTitle":"Test Song",
                  "songSelectTab":"ByLevel",
                  "songSelectFolder":"Level 7.00 – 7.49",
                  "selectedChartLevel":7.35,
                  "selectedChartAuthor":"",
                  "completionReason":"Cleared",
                  "scoreSaveStatus":"Saved",
                  "scoreSaveError":null,
                  "totalNotes":200,
                  "totalJudgements":199,
                  "score":95000,
                  "maxCombo":88,
                  "missCount":1,
                  "performanceReady":true,
                  "playSpeedPercent":75,
                  "pitchSemitones":3,
                  "playbackProfileFrozen":true,
                  "audioPreparationCompleted":2,
                  "audioPreparationTotal":2,
                  "audioPreparationCacheHits":1,
                  "preparedAudioBytes":4096,
                  "autoPlayEnabled":false,
                  "currentSongTimeMs":1234.5,
                  "chartBpm":120.0,
                  "effectiveBpm":90.0,
                  "currentMeasure":3,
                  "totalMeasures":12,
                  "lastLaneHitLane":5,
                  "lastLaneHitButtonId":"MIDI.36",
                  "lastLaneHitSongTimeMs":1230.5,
                  "clearFlag":true,
                  "stageCompleted":true,
                  "resultSoundPath":"Sounds/Stage failed.ogg",
                  "newRecord":false,
                  "newRecordSoundStarted":true,
                  "configSelectedItem":"VSync",
                  "configSelectedValue":"ON",
                  "configValueEditing":true,
                  "displayWidth":1920,
                  "displayHeight":1080,
                  "displayFullscreen":true,
                  "displayVSync":false,
                  "latestSongCount":1932,
                  "selectedSongDownloaded":false
                }
              }
            }
            """;

        var state = JsonSerializer.Deserialize<GameStateSnapshot>(json, JsonOptions)!;

        Assert.Equal("PerformanceStage", state.CurrentStage);
        Assert.Equal("Performance", state.StageType);
        Assert.Equal("Test Song", state.SelectedSongTitle);
        Assert.Equal("ByLevel", state.SongSelectTab);
        Assert.Equal("Level 7.00 – 7.49", state.SongSelectFolder);
        Assert.Equal(7.35, state.SelectedChartLevel);
        Assert.Equal("", state.SelectedChartAuthor);
        Assert.Equal("Cleared", state.CompletionReason);
        Assert.Equal("Saved", state.ScoreSaveStatus);
        Assert.Null(state.ScoreSaveError);
        Assert.Equal(200, state.TotalNotes);
        Assert.Equal(199, state.TotalJudgements);
        Assert.Equal(95000, state.Score);
        Assert.Equal(88, state.MaxCombo);
        Assert.Equal(1, state.MissCount);
        Assert.True(state.PerformanceReady);
        Assert.Equal(75, state.PlaySpeedPercent);
        Assert.Equal(3, state.PitchSemitones);
        Assert.True(state.PlaybackProfileFrozen);
        Assert.Equal(2, state.AudioPreparationCompleted);
        Assert.Equal(2, state.AudioPreparationTotal);
        Assert.Equal(1, state.AudioPreparationCacheHits);
        Assert.Equal(4096L, state.PreparedAudioBytes);
        Assert.False(state.AutoPlayEnabled);
        Assert.Equal(1234.5, state.CurrentSongTimeMs);
        Assert.Equal(120.0, state.ChartBpm);
        Assert.Equal(90.0, state.EffectiveBpm);
        Assert.Equal(3, state.CurrentMeasure);
        Assert.Equal(12, state.TotalMeasures);
        Assert.Equal(5, state.LastLaneHitLane);
        Assert.Equal("MIDI.36", state.LastLaneHitButtonId);
        Assert.Equal(1230.5, state.LastLaneHitSongTimeMs);
        Assert.True(state.ClearFlag);
        Assert.True(state.StageCompleted);
        Assert.Equal("Sounds/Stage failed.ogg", state.ResultSoundPath);
        Assert.False(state.NewRecord);
        Assert.True(state.NewRecordSoundStarted);
        Assert.Equal("VSync", state.ConfigSelectedItem);
        Assert.Equal("ON", state.ConfigSelectedValue);
        Assert.True(state.ConfigValueEditing);
        Assert.Equal(1920, state.DisplayWidth);
        Assert.Equal(1080, state.DisplayHeight);
        Assert.True(state.DisplayFullscreen);
        Assert.False(state.DisplayVSync);
        Assert.Equal(1932, state.LatestSongCount);
        Assert.False(state.SelectedSongDownloaded);
    }

    [Fact]
    public void MissingTelemetry_ShouldReturnDefaultsWithoutThrowing()
    {
        var state = JsonSerializer.Deserialize<GameStateSnapshot>("{\"customData\":{}}", JsonOptions)!;

        Assert.Equal(JsonValueKind.Object, state.Telemetry.ValueKind);
        Assert.Equal(string.Empty, state.StageType);
        Assert.Null(state.SelectedSongTitle);
        Assert.Null(state.SongSelectTab);
        Assert.Null(state.SongSelectFolder);
        Assert.Null(state.SelectedChartLevel);
        Assert.Null(state.SelectedChartAuthor);
        Assert.Null(state.CompletionReason);
        Assert.Null(state.ScoreSaveStatus);
        Assert.Null(state.ScoreSaveError);
        Assert.Equal(0, state.TotalNotes);
        Assert.Equal(0, state.TotalJudgements);
        Assert.Equal(0, state.Score);
        Assert.Equal(0, state.MaxCombo);
        Assert.Equal(0, state.MissCount);
        Assert.False(state.PerformanceReady);
        Assert.Equal(100, state.PlaySpeedPercent);
        Assert.Equal(0, state.PitchSemitones);
        Assert.False(state.PlaybackProfileFrozen);
        Assert.Equal(0, state.AudioPreparationCompleted);
        Assert.Equal(0, state.AudioPreparationTotal);
        Assert.Equal(0, state.AudioPreparationCacheHits);
        Assert.Equal(0L, state.PreparedAudioBytes);
        Assert.False(state.AutoPlayEnabled);
        Assert.Equal(0.0, state.CurrentSongTimeMs);
        Assert.Null(state.ChartBpm);
        Assert.Null(state.EffectiveBpm);
        Assert.Null(state.CurrentMeasure);
        Assert.Null(state.TotalMeasures);
        Assert.Null(state.LastLaneHitLane);
        Assert.Null(state.LastLaneHitButtonId);
        Assert.Null(state.LastLaneHitSongTimeMs);
        Assert.False(state.ClearFlag);
        Assert.False(state.StageCompleted);
        Assert.Null(state.ResultSoundPath);
        Assert.Null(state.NewRecord);
        Assert.Null(state.NewRecordSoundStarted);
        Assert.Null(state.ConfigSelectedItem);
        Assert.Null(state.ConfigSelectedValue);
        Assert.Null(state.ConfigValueEditing);
        Assert.Null(state.DisplayWidth);
        Assert.Null(state.DisplayHeight);
        Assert.Null(state.DisplayFullscreen);
        Assert.Null(state.DisplayVSync);
        Assert.Null(state.LatestSongCount);
        Assert.Null(state.SelectedSongDownloaded);
    }

    [Fact]
    public void TelemetryWithoutChartPositionKeys_ShouldReturnNullChartPositionAccessors()
    {
        const string json = """
            {
              "customData":{
                "telemetry":{
                  "stageType":"Performance",
                  "score":95000,
                  "currentSongTimeMs":1234.5
                }
              }
            }
            """;

        var state = JsonSerializer.Deserialize<GameStateSnapshot>(json, JsonOptions)!;

        Assert.Equal(95000, state.Score);
        Assert.Equal(1234.5, state.CurrentSongTimeMs);
        Assert.Null(state.ChartBpm);
        Assert.Null(state.EffectiveBpm);
        Assert.Null(state.CurrentMeasure);
        Assert.Null(state.TotalMeasures);
    }

    [Fact]
    public void TelemetryWithNullOrWrongValueKinds_ShouldUseAccessorDefaults()
    {
        const string json = """
            {
              "customData":{
                "telemetry":{
                  "stageType":17,
                  "score":null,
                  "totalNotes":"200",
                  "totalJudgements":null,
                  "playSpeedPercent":null,
                  "pitchSemitones":null,
                  "playbackProfileFrozen":null,
                  "audioPreparationCompleted":null,
                  "audioPreparationTotal":null,
                  "audioPreparationCacheHits":null,
                  "preparedAudioBytes":null,
                  "autoPlayEnabled":null,
                  "currentSongTimeMs":null,
                  "chartBpm":"120",
                  "effectiveBpm":null,
                  "currentMeasure":true,
                  "totalMeasures":"12",
                  "clearFlag":null,
                  "stageCompleted":null
                }
              }
            }
            """;

        var state = JsonSerializer.Deserialize<GameStateSnapshot>(json, JsonOptions)!;

        Assert.Equal(string.Empty, state.StageType);
        Assert.Equal(0, state.Score);
        Assert.Equal(0, state.TotalNotes);
        Assert.Equal(0, state.TotalJudgements);
        Assert.Equal(100, state.PlaySpeedPercent);
        Assert.Equal(0, state.PitchSemitones);
        Assert.False(state.PlaybackProfileFrozen);
        Assert.Equal(0, state.AudioPreparationCompleted);
        Assert.Equal(0, state.AudioPreparationTotal);
        Assert.Equal(0, state.AudioPreparationCacheHits);
        Assert.Equal(0L, state.PreparedAudioBytes);
        Assert.False(state.AutoPlayEnabled);
        Assert.Equal(0.0, state.CurrentSongTimeMs);
        Assert.Null(state.ChartBpm);
        Assert.Null(state.EffectiveBpm);
        Assert.Null(state.CurrentMeasure);
        Assert.Null(state.TotalMeasures);
        Assert.False(state.ClearFlag);
        Assert.False(state.StageCompleted);
    }

    [Fact]
    public void ToString_ShouldSummarizeTheFieldsThatExplainAFailedWait()
    {
        const string json = """
            {
              "customData":{
                "telemetry":{
                  "stageType":"Performance",
                  "stagePhase":"Normal",
                  "songSelectTab":"ByArtist",
                  "songSelectFolder":"Signal Coast",
                  "selectedChartLevel":8.1,
                  "selectedChartAuthor":"approvedtx",
                  "isTransitioning":false,
                  "currentSongTimeMs":2512.46,
                  "performanceReady":true,
                  "stageCompleted":false,
                  "autoPlayEnabled":true,
                  "noteDisplayStyle":"Tab",
                  "totalNotes":160,
                  "totalJudgements":8,
                  "score":1200,
                  "perfectCount":0,
                  "greatCount":1,
                  "goodCount":0,
                  "poorCount":2,
                  "missCount":5,
                  "completionReason":"SongComplete",
                  "lastLaneHitLane":5,
                  "lastLaneHitButtonId":"MIDI.36",
                  "latestSongCount":3,
                  "selectedSongDownloaded":true
                }
              }
            }
            """;

        var summary = JsonSerializer.Deserialize<GameStateSnapshot>(json, JsonOptions)!.ToString();

        Assert.Contains("stage=Performance phase=Normal transitioning=False songMs=2512.5", summary, StringComparison.Ordinal);
        Assert.Contains("ready=True completed=False autoPlay=True style=Tab notes=160 judged=8 score=1200", summary, StringComparison.Ordinal);
        Assert.Contains("perfect/great/good/poor/miss=0/1/0/2/5", summary, StringComparison.Ordinal);
        Assert.Contains("tab=ByArtist folder=Signal Coast level=8.1 author=approvedtx", summary, StringComparison.Ordinal);
        Assert.Contains("latest=3 downloaded=True", summary, StringComparison.Ordinal);
        Assert.Contains("reason=SongComplete lastHit=lane5:MIDI.36", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ToString_WithMissingTelemetry_ShouldNotThrow()
    {
        var summary = JsonSerializer.Deserialize<GameStateSnapshot>("{\"customData\":{}}", JsonOptions)!.ToString();

        Assert.Contains("phase=- ", summary, StringComparison.Ordinal);
        Assert.EndsWith("author=- latest=- downloaded=-", summary, StringComparison.Ordinal);
    }
}
