using System.Text.Json;
using DTXMania.Game.Lib;
using Xunit;

namespace DTXMania.Test.GameApi
{
    [Trait("Category", "Unit")]
    public sealed class GameTelemetrySnapshotTests
    {
        [Fact]
        public void Serialization_ShouldExposeFrozenPlaybackAndAudioPreparationContract()
        {
            var snapshot = new GameTelemetrySnapshot
            {
                PlaySpeedPercent = 75,
                PitchSemitones = -3,
                PlaybackProfileFrozen = true,
                AudioPreparationCompleted = 5,
                AudioPreparationTotal = 5,
                AudioPreparationCacheHits = 2,
                PreparedAudioBytes = 4096,
                CurrentSongTimeMs = 1500.0,
                LastLaneHitLane = 3,
                LastLaneHitButtonId = "MIDI.38",
                LastLaneHitSongTimeMs = 1490.0,
                ScoreSaveStatus = "Failed",
                ScoreSaveError = "database busy",
                ResultSoundPath = "Sounds/Stage failed.ogg",
                NewRecord = true,
                NewRecordSoundStarted = true,
                LatestSongCount = 1932,
                SelectedSongDownloaded = false
            };

            var json = JsonSerializer.Serialize(
                snapshot,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            Assert.Equal(75, root.GetProperty("playSpeedPercent").GetInt32());
            Assert.Equal(-3, root.GetProperty("pitchSemitones").GetInt32());
            Assert.True(root.GetProperty("playbackProfileFrozen").GetBoolean());
            Assert.Equal(5, root.GetProperty("audioPreparationCompleted").GetInt32());
            Assert.Equal(5, root.GetProperty("audioPreparationTotal").GetInt32());
            Assert.Equal(2, root.GetProperty("audioPreparationCacheHits").GetInt32());
            Assert.Equal(4096L, root.GetProperty("preparedAudioBytes").GetInt64());
            Assert.Equal(1500.0, root.GetProperty("currentSongTimeMs").GetDouble());
            Assert.Equal(3, root.GetProperty("lastLaneHitLane").GetInt32());
            Assert.Equal(
                "MIDI.38",
                root.GetProperty("lastLaneHitButtonId").GetString());
            Assert.Equal(
                1490.0,
                root.GetProperty("lastLaneHitSongTimeMs").GetDouble());
            Assert.Equal("Failed", root.GetProperty("scoreSaveStatus").GetString());
            Assert.Equal("database busy", root.GetProperty("scoreSaveError").GetString());
            Assert.Equal("Sounds/Stage failed.ogg", root.GetProperty("resultSoundPath").GetString());
            Assert.True(root.GetProperty("newRecord").GetBoolean());
            Assert.True(root.GetProperty("newRecordSoundStarted").GetBoolean());
            Assert.Equal(1932, root.GetProperty("latestSongCount").GetInt32());
            Assert.False(root.GetProperty("selectedSongDownloaded").GetBoolean());
        }

        [Fact]
        public void Serialization_WithChartPosition_ShouldExposeCamelCaseMeasureFields()
        {
            var snapshot = new GameTelemetrySnapshot
            {
                ChartBpm = 120.0,
                EffectiveBpm = 90.0,
                CurrentMeasure = 3,
                TotalMeasures = 12
            };

            var json = JsonSerializer.Serialize(
                snapshot,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            Assert.Equal(120.0, root.GetProperty("chartBpm").GetDouble());
            Assert.Equal(90.0, root.GetProperty("effectiveBpm").GetDouble());
            Assert.Equal(3, root.GetProperty("currentMeasure").GetInt32());
            Assert.Equal(12, root.GetProperty("totalMeasures").GetInt32());
        }

        [Fact]
        public void Serialization_WithoutChartPosition_ShouldExposeNullMeasureFields()
        {
            var json = JsonSerializer.Serialize(
                new GameTelemetrySnapshot(),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            Assert.Equal(JsonValueKind.Null, root.GetProperty("chartBpm").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("effectiveBpm").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("currentMeasure").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("totalMeasures").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("resultSoundPath").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("newRecord").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("newRecordSoundStarted").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("latestSongCount").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("selectedSongDownloaded").ValueKind);
        }
    }
}
