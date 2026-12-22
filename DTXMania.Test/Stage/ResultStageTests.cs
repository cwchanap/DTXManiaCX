using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using DTXMania.Game;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Input.Midi;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage
{
    /// <summary>
    /// Unit tests for ResultStage focusing on pure logic methods
    /// that do not require graphics initialization.
    /// </summary>
    // TempAppDataRoot mutates the process-wide DTXMANIA_APPDATA_ROOT env var and
    // deletes directories on dispose, so this class must not run in parallel with
    // other AppPaths-touching tests (ConfigManagerTests, AppPathsTests, etc.).
    [Collection("AppPaths")]
    [Trait("Category", "Unit")]
    public class ResultStageTests
    {
        #region Constructor Tests

        [Fact]
        public void Constructor_WithNullGame_ShouldThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new ResultStage(null));
        }

        #endregion

        #region Type Property Tests

        [Fact]
        public void Type_Property_ShouldExistAndReturnStageType()
        {
            var property = typeof(ResultStage).GetProperty(
                "Type",
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
            Assert.NotNull(property);
            Assert.Equal(typeof(StageType), property!.PropertyType);
        }

        [Fact]
        public void Type_Value_ShouldBeResult()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            Assert.Equal(StageType.Result, stage.Type);
        }

        #endregion

        #region Telemetry Tests

        [Fact]
        public void PopulateTelemetry_BeforeSharedDataExtraction_ShouldUseImmutablePerformanceResultWithoutStaleState()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var selectedSong = new SongListNode { Title = "E2E AutoPlay Smoke" };
            var summary = new PerformanceSummary
            {
                Score = 1000000,
                MaxCombo = 4,
                ClearFlag = true,
                PerfectCount = 4,
                TotalNotes = 4,
                FinalLife = 100f,
                CompletionReason = CompletionReason.SongComplete,
                PlaySpeedPercent = 75,
                PitchSemitones = -4
            };

            // StageManager exposes the activating stage before OnActivate initializes the
            // new run's presentation/save state. Payload run facts may publish in that
            // window, but state left by the previous activation must not be attributed to it.
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(
                summary, selectedSong, 0, EInstrumentPart.DRUMS, 123, 45.6));
            SetPrivateField(stage, "_scoreSaveState", ResultSaveState.Failed);
            SetPrivateField(stage, "_scoreSaveError", "database busy");
            SetPrivateField(stage, "_resultSoundPath", "Sounds/previous-result.ogg");
            SetPrivateField(stage, "_newRecordSoundStarted", true);

            var telemetry = new GameTelemetrySnapshot();

            stage.PopulateTelemetry(telemetry);

            Assert.Equal("E2E AutoPlay Smoke", telemetry.SelectedSongTitle);
            Assert.Equal(0, telemetry.SelectedDifficulty);
            Assert.Equal(1000000, telemetry.Score);
            Assert.Equal(4, telemetry.MaxCombo);
            Assert.Equal(4, telemetry.PerfectCount);
            Assert.Equal(4, telemetry.TotalNotes);
            Assert.True(telemetry.ClearFlag);
            Assert.True(telemetry.StageCompleted);
            Assert.Equal("SongComplete", telemetry.CompletionReason);
            Assert.Equal(75, telemetry.PlaySpeedPercent);
            Assert.Equal(-4, telemetry.PitchSemitones);
            Assert.True(telemetry.PlaybackProfileFrozen);
            Assert.Equal(123, telemetry.PlaybackAnchorCapturedFrameCount);
            Assert.Equal(45.6, telemetry.PlaybackAnchorSongTimeMs);
            Assert.Equal("NotStarted", telemetry.ScoreSaveStatus);
            Assert.Null(telemetry.ScoreSaveError);
            Assert.Null(telemetry.ResultSoundPath);
            Assert.Null(telemetry.NewRecord);
            Assert.False(telemetry.NewRecordSoundStarted);
        }

        [Fact]
        public void PopulateTelemetry_WithNullPayload_ShouldNotReportCompletedRunMetrics()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            SetPrivateField(stage, "_transitionPayload", null);
            InvokePrivateMethod(stage, "ExtractSharedData");

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.NotNull(GetPrivateField<PerformanceSummary>(stage, "_performanceSummary"));
            Assert.Null(telemetry.SelectedSongTitle);
            Assert.Null(telemetry.StageCompleted);
            Assert.Null(telemetry.Score);
            Assert.Null(telemetry.CompletionReason);
        }

        [Fact]
        public void PopulateTelemetry_WithNullSummaryFallback_ShouldNotReportCompletedRunMetrics()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var song = new SongListNode { Title = "Fallback Song" };
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(
                null!, song, 2, EInstrumentPart.DRUMS, 123, 45.6));
            InvokePrivateMethod(stage, "ExtractSharedData");

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.NotNull(GetPrivateField<PerformanceSummary>(stage, "_performanceSummary"));
            // Identity/anchor facts still belong to the payload, but the default summary
            // created for the fallback screen is not evidence of a completed run.
            Assert.Equal("Fallback Song", telemetry.SelectedSongTitle);
            Assert.Equal(2, telemetry.SelectedDifficulty);
            Assert.Equal(123, telemetry.PlaybackAnchorCapturedFrameCount);
            Assert.Equal(45.6, telemetry.PlaybackAnchorSongTimeMs);
            Assert.Null(telemetry.StageCompleted);
            Assert.Null(telemetry.Score);
            Assert.Null(telemetry.CompletionReason);
        }

        [Fact]
        public void PopulateTelemetry_AfterDeactivate_ShouldClearPublishedState()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var selectedSong = new SongListNode { Title = "Reused Stage Song" };
            var summary = new PerformanceSummary
            {
                Score = 1000000,
                ClearFlag = true,
                CompletionReason = CompletionReason.SongComplete
            };
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(
                summary, selectedSong, 0, EInstrumentPart.DRUMS));
            SetPrivateField(stage, "_resultSoundPath", "Sounds/Stage clear.ogg");
            SetPrivateField(stage, "_newRecordSoundStarted", true);
            SetPrivateField(stage, "_scoreSaveState", ResultSaveState.Failed);
            SetPrivateField(stage, "_scoreSaveError", "database busy");
            InvokePrivateMethod(stage, "PublishTelemetry");

            var activeTelemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(activeTelemetry);
            Assert.Equal("Sounds/Stage clear.ogg", activeTelemetry.ResultSoundPath);
            Assert.Equal("Failed", activeTelemetry.ScoreSaveStatus);

            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            stage.Deactivate();

            var inactiveTelemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(inactiveTelemetry);
            Assert.Null(inactiveTelemetry.SelectedSongTitle);
            Assert.Null(inactiveTelemetry.Score);
            Assert.Null(inactiveTelemetry.ResultSoundPath);
            Assert.False(inactiveTelemetry.NewRecordSoundStarted);
            Assert.Equal("NotStarted", inactiveTelemetry.ScoreSaveStatus);
            Assert.Null(inactiveTelemetry.ScoreSaveError);
        }

        #endregion

        #region ExtractSharedData Tests

        [Fact]
        public void ExtractSharedData_WithNullPayload_ShouldCreateDefaultSummary()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            SetPrivateField(stage, "_transitionPayload", null);

            InvokePrivateMethod(stage, "ExtractSharedData");

            var summary = GetPrivateField<PerformanceSummary>(stage, "_performanceSummary");
            Assert.NotNull(summary);
            Assert.Equal(0, summary!.Score);
            Assert.Equal(0, summary.MaxCombo);
            Assert.False(summary.ClearFlag);
            Assert.Equal(CompletionReason.Unknown, summary.CompletionReason);
        }

        [Fact]
        public void ExtractSharedData_WithNonResultPayload_ShouldCreateDefaultSummary()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            SetPrivateField(stage, "_transitionPayload", new SongPlayRequest(new SongListNode { Title = "Song" }, 0));

            InvokePrivateMethod(stage, "ExtractSharedData");

            var summary = GetPrivateField<PerformanceSummary>(stage, "_performanceSummary");
            Assert.NotNull(summary);
            Assert.Equal(0, summary!.Score);
            Assert.False(summary.ClearFlag);
        }

        [Fact]
        public void ExtractSharedData_WithPerformanceResult_ShouldUseProvidedSummary()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            var expectedSummary = new PerformanceSummary
            {
                Score = 987654,
                MaxCombo = 250,
                ClearFlag = true,
                CompletionReason = CompletionReason.SongComplete
            };

            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(expectedSummary, null, 0));

            InvokePrivateMethod(stage, "ExtractSharedData");

            var summary = GetPrivateField<PerformanceSummary>(stage, "_performanceSummary");
            Assert.NotNull(summary);
            Assert.Equal(987654, summary!.Score);
            Assert.Equal(250, summary.MaxCombo);
            Assert.True(summary.ClearFlag);
            Assert.Equal(CompletionReason.SongComplete, summary.CompletionReason);
        }

        [Fact]
        public void ExtractSharedData_WithPerformanceResultWithNullSummary_ShouldUseDefaultSummary()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var song = new SongListNode { Title = "Test Song" };

            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(null!, song, 2));

            InvokePrivateMethod(stage, "ExtractSharedData");

            var summary = GetPrivateField<PerformanceSummary>(stage, "_performanceSummary");
            Assert.NotNull(summary);
            Assert.Equal(0, summary!.Score);
            Assert.False(summary.ClearFlag);
            Assert.Equal(CompletionReason.Unknown, summary.CompletionReason);
            Assert.Same(song, GetPrivateField<SongListNode>(stage, "_selectedSong"));
            Assert.Equal(2, GetPrivateField<int>(stage, "_selectedDifficulty"));
        }

        [Fact]
        public void ExtractSharedData_DefaultSummary_ShouldHaveZeroJudgementCounts()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            SetPrivateField(stage, "_transitionPayload", null);
            InvokePrivateMethod(stage, "ExtractSharedData");

            var summary = GetPrivateField<PerformanceSummary>(stage, "_performanceSummary");
            Assert.NotNull(summary);
            Assert.Equal(0, summary!.PerfectCount);
            Assert.Equal(0, summary.GreatCount);
            Assert.Equal(0, summary.GoodCount);
            Assert.Equal(0, summary.PoorCount);
            Assert.Equal(0, summary.MissCount);
        }

        [Fact]
        public void ExtractSharedData_ValidSummary_PreservesJudgementCounts()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            var expectedSummary = new PerformanceSummary
            {
                Score = 500000,
                PerfectCount = 100,
                GreatCount = 50,
                GoodCount = 20,
                PoorCount = 5,
                MissCount = 10,
                MaxCombo = 80,
                ClearFlag = false
            };

            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(expectedSummary, null, 0));

            InvokePrivateMethod(stage, "ExtractSharedData");

            var summary = GetPrivateField<PerformanceSummary>(stage, "_performanceSummary");
            Assert.NotNull(summary);
            Assert.Equal(100, summary!.PerfectCount);
            Assert.Equal(50, summary.GreatCount);
            Assert.Equal(20, summary.GoodCount);
            Assert.Equal(5, summary.PoorCount);
            Assert.Equal(10, summary.MissCount);
        }

        [Fact]
        public void ExtractSharedData_WhenResultHasNoSong_ShouldClearPreviousSelection()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var previousSong = new SongListNode { Title = "Previous" };

            SetPrivateField(stage, "_selectedSong", previousSong);
            SetPrivateField(stage, "_selectedDifficulty", 3);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary { Score = 1000 }, null, 0));

            InvokePrivateMethod(stage, "ExtractSharedData");

            Assert.Null(GetPrivateField<SongListNode>(stage, "_selectedSong"));
            Assert.Equal(0, GetPrivateField<int>(stage, "_selectedDifficulty"));
        }

        #endregion

        #region StartPerformanceSummarySave Tests

        [Fact]
        public void StartPerformanceSummarySave_WithOutstandingTaskFromTimeout_ShouldNotStartSecondSave()
        {
            // After a timeout, ObservePerformanceSummarySave retains the still-running
            // _scoreSaveTask and sets state to Failed so a late completion can reconcile
            // the UI. Pressing Activate must not replace that task with a second save,
            // which would orphan the previous write and allow two concurrent database
            // operations for the same RunId.
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            var tcs = new TaskCompletionSource<ScoreSaveResult>();
            var outstandingTask = tcs.Task;
            SetPrivateField(stage, "_scoreSaveTask", outstandingTask);
            SetPrivateField(stage, "_scoreSaveState", ResultSaveState.Failed);
            SetPrivateField(stage, "_scoreSaveTimedOut", true);
            SetPrivateField(stage, "_scoreSaveStopwatch", null);

            var chart = new SongChart { Id = 42 };
            SetPrivateField(stage, "_scoreSaveChart", chart);
            SetPrivateField(stage, "_performanceSummary", new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                CompletionReason = CompletionReason.SongComplete
            });

            InvokePrivateMethod(stage, "StartPerformanceSummarySave", chart);

            // The outstanding task must be retained (not replaced by a new save).
            Assert.Same(outstandingTask, GetPrivateField<Task<ScoreSaveResult>>(stage, "_scoreSaveTask"));
        }

        [Fact]
        public void StartPerformanceSummarySave_WithAssistedSummary_ShouldNotInvokePersistence()
        {
            // An assisted run (any automated lane) must never reach score
            // persistence: IsSavable rejects UsedAutoPlay summaries, so the
            // existing guard returns before SavePerformanceSummaryAsync runs.
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            var assisted = new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                CompletionReason = CompletionReason.SongComplete,
                UsedAutoPlay = true,
                Score = 500_000
            };
            SetPrivateField(stage, "_performanceSummary", assisted);

            InvokePrivateMethod(
                stage,
                "StartPerformanceSummarySave",
                new SongChart { Id = 42 });

            Assert.Equal(ResultSaveState.NotStarted, stage.ScoreSaveState);
            Assert.Null(GetPrivateField<System.Threading.Tasks.Task<ScoreSaveResult>>(stage, "_scoreSaveTask"));
        }

        [Fact]
        public async Task StartPerformanceSummarySave_WithCompletedPriorTask_ShouldStartNewSave()
        {
            // Once the previous task has completed (late reconciliation resolved),
            // a retry must be allowed to proceed.
            //
            // The stage runs the real save path (no SavePerformanceSummaryAsync
            // override): give it a game whose library has an initialized in-memory
            // database so UpdateScoreAsync resolves to a Failed result (no matching
            // chart) instead of faulting. We still await the replacement task so a
            // late fault cannot remain unobserved.
            {
#pragma warning disable SYSLIB0050
                var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
                var stageGame = DTXMania.Test.TestData.ReflectionHelpers.CreateGame();
                SetPrivateField(stage, "_game", stageGame);
                var (connection, library) = CreateInMemoryLibrary();
                try
                {
                    // Seed a real chart so the save transaction completes and the
                    // replacement task resolves (missing charts raise KeyNotFound).
                    var seededChart = await library.Database.SeedSongReturningChartAsync(
                        new SongEntity { Title = "Retry Song" },
                        new SongChart { FilePath = "/c/retry.dtx", HasDrumChart = true, DrumLevel = 50 });
                    SetPrivateField(stageGame, "_songLibrary", library);

                    var completedTask = Task.FromResult(ScoreSaveResult.Failed("previous"));
                    SetPrivateField(stage, "_scoreSaveTask", completedTask);
                    SetPrivateField(stage, "_scoreSaveState", ResultSaveState.Failed);
                    SetPrivateField(stage, "_scoreSaveTimedOut", false);
                    SetPrivateField(stage, "_scoreSaveStopwatch", null);

                    SetPrivateField(stage, "_scoreSaveChart", seededChart.Chart);
                    SetPrivateField(stage, "_performanceSummary", new PerformanceSummary
                    {
                        RunId = Guid.NewGuid(),
                        CompletionReason = CompletionReason.SongComplete
                    });

                    InvokePrivateMethod(stage, "StartPerformanceSummarySave", seededChart.Chart);

                    // The prior completed task was replaced (the method proceeded past the
                    // guard and started a new save).
                    var replacementTask = GetPrivateField<Task<ScoreSaveResult>>(stage, "_scoreSaveTask");
                    Assert.NotNull(replacementTask);
                    Assert.NotSame(completedTask, replacementTask);

                    // Observe the replacement task so a late fault cannot leak. Against
                    // the empty in-memory database this resolves to Failed.
                    var replacementResult = await replacementTask!;
                    Assert.NotNull(replacementResult);
                }
                finally
                {
                    library.Dispose();
                    connection.Dispose();
                }
            }
        }

        #endregion

        #region Inheritance and Interface Tests

        [Fact]
        public void ResultStage_ShouldInheritFromBaseStage()
        {
            Assert.True(typeof(BaseStage).IsAssignableFrom(typeof(ResultStage)));
        }

        [Fact]
        public void ResultStage_ShouldImplementIStage()
        {
            Assert.True(typeof(IStage).IsAssignableFrom(typeof(ResultStage)));
        }

        [Fact]
        public void HandleInput_WhenInputManagerIsNull_ShouldReturnWithoutThrowing()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "HandleInput"));

            Assert.Null(exception);
        }

        [Fact]
        public void ExecuteInputCommand_WhenTransitionIsDebounced_ShouldNotChangeStage()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var stageManager = new Mock<IStageManager>();
            var game = DTXMania.Test.TestData.ReflectionHelpers.CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);

            SetPrivateField(stage, "_game", game);
            stage.StageManager = stageManager.Object;
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new DTXMania.Game.Lib.Input.InputCommand(DTXMania.Game.Lib.Input.InputCommandType.Back, 0.0));

            stageManager.Verify(
                manager => manager.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);
            Assert.Equal(0.0, DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_WhenCommandIsNotNavigation_ShouldIgnoreIt()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var stageManager = new Mock<IStageManager>();
            var game = DTXMania.Test.TestData.ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);

            SetPrivateField(stage, "_game", game);
            stage.StageManager = stageManager.Object;
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new DTXMania.Game.Lib.Input.InputCommand(DTXMania.Game.Lib.Input.InputCommandType.MoveDown, 0.0));

            stageManager.Verify(
                manager => manager.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);
            Assert.Equal(0.0, DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_WhenActivateAndTransitionAllowed_ShouldReturnToSongSelect()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var stageManager = new Mock<IStageManager>();
            var game = DTXMania.Test.TestData.ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);

            SetPrivateField(stage, "_game", game);
            stage.StageManager = stageManager.Object;
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new DTXMania.Game.Lib.Input.InputCommand(DTXMania.Game.Lib.Input.InputCommandType.Activate, 0.0));

            stageManager.Verify(
                manager => manager.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(transition => transition is DTXManiaFadeTransition)),
                Times.Once);
            Assert.Equal(2.0, DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_WhenActivateIsDebounced_ShouldNotChangeStage()
        {
            var stage = CreateUninitializedResultStageWithStageManager(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Activate, 0.0));

            Assert.False(GetStageManagerMock(stage).Invocations.Any());
            Assert.Equal(
                0.0,
                DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<double>(
                    GetPrivateField<BaseGame>(stage, "_game")!,
                    "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_WhenBackAndTransitionAllowed_ShouldReturnToSongSelect()
        {
            var stage = CreateUninitializedResultStageWithStageManager();
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            VerifySongSelectTransition(stage);
        }

        [Theory]
        [InlineData(InputCommandType.Activate)]
        [InlineData(InputCommandType.Back)]
        public void ExecuteInputCommand_WhenRevealIncomplete_ShouldCompleteRevealWithoutNavigating(InputCommandType commandType)
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var game = DTXMania.Test.TestData.ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stageManager = new Mock<IStageManager>();
            var reveal = new ResultRevealState();

            SetPrivateField(stage, "_game", game);
            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_revealState", reveal);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(commandType, 0.0));

            Assert.True(reveal.IsComplete);
            stageManager.Verify(
                manager => manager.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);
            Assert.Equal(0.0, DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_WhenRevealAlreadyComplete_ShouldNavigate()
        {
            var stage = CreateUninitializedResultStageWithStageManager();
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Activate, 0.0));

            VerifySongSelectTransition(stage);
        }

        [Fact]
        public void HandleInput_WhenTwoNavigationCommandsQueuedAndRevealIncomplete_ShouldCompleteRevealWithoutNavigating()
        {
            var stage = CreateUninitializedResultStageWithStageManager();
            var inputManager = new TrackingInputManager();
            var reveal = new ResultRevealState();

            inputManager.Enqueue(new InputCommand(InputCommandType.Activate, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.Back, 0.0));
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_revealState", reveal);

            InvokePrivateMethod(stage, "HandleInput");

            Assert.True(reveal.IsComplete);
            Assert.False(GetStageManagerMock(stage).Invocations.Any());
        }

        [Fact]
        public void OnUpdate_WhenQueuedBackCommandExists_ShouldProcessInputAndReturnToSongSelect()
        {
            var game = DTXMania.Test.TestData.ReflectionHelpers.CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var stageManager = new Mock<IStageManager>();
            var inputManager = new TrackingInputManager();

            inputManager.Enqueue(new InputCommand(InputCommandType.Back, 0.0));
            SetPrivateField(stage, "_game", game);
            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_uiManager", new UIManager());
            SetPrivateField(stage, "_elapsedTime", 0.0);
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "OnUpdate", 0.25);

            // HPA-804: the shared manager is ticked once by BaseGame; the stage
            // must not tick it again while still consuming the queued command.
            Assert.False(inputManager.UpdateCalled);
            stageManager.Verify(
                manager => manager.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(transition => transition is DTXManiaFadeTransition)),
                Times.Once);
            Assert.Equal(2.0, DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void OnUpdate_WhenUiManagerIsNull_ShouldStillProcessQueuedInput()
        {
            var stage = CreateUninitializedResultStageWithStageManager();
            var inputManager = new TrackingInputManager();
            inputManager.Enqueue(new InputCommand(InputCommandType.Back, 0.0));

            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_uiManager", null);
            SetPrivateField(stage, "_elapsedTime", 0.0);
            CompleteReveal(stage);

            InvokePrivateMethod(stage, "OnUpdate", 0.25);

            Assert.False(inputManager.UpdateCalled);
            Assert.Equal(0.25, GetPrivateField<double>(stage, "_elapsedTime"));
            VerifySongSelectTransition(stage);
        }

        [Fact]
        public void HostFrameManagerTickProducesBack_ShouldConsumeWithSingleManagerUpdate()
        {
            // HPA-804 review: drive one real BaseGame.Update host frame — the
            // shared manager is ticked before StageManager.Update, an injected
            // Escape becomes a queued Back during that tick, and the real
            // StageManager drives Result's update which consumes it while the
            // stage timer advances by the same single frame.
            var game = CreateHostFrameGame(out var inputManager, out var stageManager, out var stage);
            using (inputManager)
            {
                inputManager.InjectButton("Key.Escape", isPressed: true);
                var elapsedBefore = GetPrivateField<double>(stage, "_elapsedTime");
                ReflectionHelpers.InvokePrivateMethod(
                    game,
                    "Update",
                    new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)));
                Assert.True(stageManager.IsTransitioning);
                Assert.Equal(
                    StageType.SongSelect,
                    ReflectionHelpers.GetPrivateField<StageType>(stageManager, "_targetStageType"));
                Assert.Equal(
                    ReflectionHelpers.GetPrivateField<double>(game, "_totalGameTime"),
                    ReflectionHelpers.GetPrivateField<double>(game, "_lastStageTransitionTime"));
                Assert.Equal(elapsedBefore + 0.016, GetPrivateField<double>(stage, "_elapsedTime"), 3);
                // Exactly one manager tick for the whole host frame — a stage-side
                // Update would resample sources and dispatch a second command batch.
                Assert.Equal(1, inputManager.UpdateCallCount);
                Assert.Empty(inputManager.GetInputCommands());
            }
        }

        [Fact]
        public void OnUpdate_WhenInputManagerIsNull_ShouldStillAdvanceElapsedTime()
        {
            var stage = CreateUninitializedResultStageWithStageManager();
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_uiManager", new UIManager());
            SetPrivateField(stage, "_elapsedTime", 0.0);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnUpdate", 0.25));

            Assert.Null(exception);
            Assert.Equal(0.25, GetPrivateField<double>(stage, "_elapsedTime"));
            Assert.False(GetStageManagerMock(stage).Invocations.Any());
        }

        [Fact]
        public void OnUpdate_WhenRevealCompletesAndNewRecordSoundExists_ShouldPlayNewRecordSoundOnce()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var sound = new Mock<ISound>();
            sound.Setup(s => s.Play()).Returns(new Mock<ISoundInstance>().Object);
            var model = ResultScreenModel.Create(
                new PerformanceSummary
                {
                    RunId = Guid.NewGuid(),
                    CompletionReason = CompletionReason.SongComplete,
                    ClearFlag = true,
                    Score = 900000,
                    GameSkill = 100.0
                },
                null,
                0,
                null,
                new SongScore { PlayCount = 1, BestScore = 100, HighSkill = 1.0 });
            var reveal = new ResultRevealState();

            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_uiManager", new UIManager());
            SetPrivateField(stage, "_elapsedTime", 0.0);
            SetPrivateField(stage, "_resultModel", model);
            SetPrivateField(stage, "_revealState", reveal);
            SetPrivateField(stage, "_newRecordSound", sound.Object);
            SetPrivateField(stage, "_newRecordSoundPlayed", false);

            var beforeReveal = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(beforeReveal);
            Assert.Equal(false, beforeReveal.NewRecordSoundStarted);

            InvokePrivateMethod(stage, "OnUpdate", ResultRevealState.TotalRevealSeconds);
            InvokePrivateMethod(stage, "OnUpdate", 0.1);

            sound.Verify(s => s.Play(), Times.Once);

            var afterReveal = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(afterReveal);
            Assert.Equal(true, afterReveal.NewRecordSoundStarted);
        }

        [Fact]
        public void OnUpdate_WhenNewRecordSoundPlayReturnsNull_ShouldNotReportStartOrRetry()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var sound = new Mock<ISound>();
            sound.Setup(s => s.Play()).Returns((ISoundInstance?)null);
            var model = ResultScreenModel.Create(
                new PerformanceSummary
                {
                    RunId = Guid.NewGuid(),
                    CompletionReason = CompletionReason.SongComplete,
                    ClearFlag = true,
                    Score = 900000,
                    GameSkill = 100.0
                },
                null,
                0,
                null,
                new SongScore { PlayCount = 1, BestScore = 100, HighSkill = 1.0 });
            var reveal = new ResultRevealState();

            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_uiManager", new UIManager());
            SetPrivateField(stage, "_elapsedTime", 0.0);
            SetPrivateField(stage, "_resultModel", model);
            SetPrivateField(stage, "_revealState", reveal);
            SetPrivateField(stage, "_newRecordSound", sound.Object);
            SetPrivateField(stage, "_newRecordSoundPlayed", false);

            InvokePrivateMethod(stage, "OnUpdate", ResultRevealState.TotalRevealSeconds);
            InvokePrivateMethod(stage, "OnUpdate", 0.1);
            InvokePrivateMethod(stage, "OnUpdate", 0.1);

            sound.Verify(s => s.Play(), Times.Once);

            var afterReveal = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(afterReveal);
            Assert.Equal(false, afterReveal.NewRecordSoundStarted);
        }

        [Fact]
        public void HandleInput_WhenQueueIsEmpty_ShouldNotChangeStage()
        {
            var stage = CreateUninitializedResultStageWithStageManager();
            var inputManager = new TrackingInputManager();
            SetPrivateField(stage, "_inputManager", inputManager);

            InvokePrivateMethod(stage, "HandleInput");

            Assert.False(GetStageManagerMock(stage).Invocations.Any());
        }

        [Fact]
        public void ReturnToSongSelect_ShouldUseFadeTransition()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "ReturnToSongSelect");

            stageManager.Verify(
                manager => manager.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(transition => transition is DTXManiaFadeTransition)),
                Times.Once);
        }

        [Fact]
        public void OnActivate_WhenInputManagerIsNotNull_ShouldClearInputQueue()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
#pragma warning restore SYSLIB0050
            var inputManager = new TrackingInputManager();
            inputManager.Enqueue(new InputCommand(InputCommandType.Back, 0.0));
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_resourceManager", CreateWhitePixelResourceManager(() => stage.WhitePixelRequested = true).Object);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary { Score = 123456 }, null, 0));

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnActivate"));

            Assert.Null(exception);
            Assert.True(stage.WhitePixelRequested);
            Assert.True(inputManager.ClearPendingCommandsCalled);
            Assert.True(inputManager.ResetKeyRepeatStatesCalled);
            Assert.Empty(inputManager.GetInputCommands());
        }

        [Fact]
        public void OnActivate_WhenSelectedSongHasNoValidChart_ShouldNotPersistScore()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
#pragma warning restore SYSLIB0050
            var summary = new PerformanceSummary { Score = 750000 };
            var song = new SongListNode
            {
                DatabaseSong = new SongEntity { Charts = new List<SongChart>() }
            };
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_resourceManager", CreateWhitePixelResourceManager().Object);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(summary, song, 0));

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnActivate"));

            Assert.Null(exception);
            Assert.Same(summary, GetPrivateField<PerformanceSummary>(stage, "_performanceSummary"));
            Assert.Same(song, GetPrivateField<SongListNode>(stage, "_selectedSong"));
        }

        [Fact]
        public void InitializeComponents_WhenFontCreationThrows_ShouldLeaveResultFontNull()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
#pragma warning restore SYSLIB0050
            SetPrivateField(stage, "_game", DTXMania.Test.TestData.ReflectionHelpers.CreateGame());
#pragma warning disable SYSLIB0050
            stage.WhitePixelToReturn = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
#pragma warning restore SYSLIB0050
            GC.SuppressFinalize(stage.WhitePixelToReturn);
            SetPrivateField(stage, "_resourceManager", CreateWhitePixelResourceManager(rawPixel: stage.WhitePixelToReturn).Object);
            stage.FontExceptionToThrow = new InvalidOperationException("font load failed");

            InvokePrivateMethod(stage, "InitializeComponents");

            Assert.Same(stage.WhitePixelToReturn, GetPrivateField<Texture2D>(stage, "_whitePixel"));
            Assert.Null(GetPrivateField<IFont>(stage, "_resultFont"));
        }

        [Fact]
        public void InitializeComponents_WhenOptionalRoleFontThrows_ShouldKeepResultRenderer()
        {
            // HPA-736 fix: an optional role failing must not reach the outer
            // initialization catch — the core renderer still comes up on
            // serif fallbacks and the other roles still load.
#pragma warning disable SYSLIB0050
            var stage = (OptionalTitleFontThrowingResultStage)
                FormatterServices.GetUninitializedObject(typeof(OptionalTitleFontThrowingResultStage));
#pragma warning restore SYSLIB0050
            var artistFont = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            stage.ArtistFontToReturn = artistFont.Object;
            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            SetPrivateField(stage, "_resultModel", ResultScreenModel.Create(
                new PerformanceSummary(), null, 0, null, null));

            InvokePrivateMethod(stage, "InitializeComponents");

            Assert.NotNull(GetPrivateField<ResultScreenRenderer>(stage, "_resultRenderer"));
            Assert.Null(GetPrivateField<IFont>(stage, "_titleResultFont"));
            Assert.Same(artistFont.Object, GetPrivateField<IFont>(stage, "_artistResultFont"));
        }

        [Fact]
        public void InitializeComponents_ShouldPassSerifFallbackFontsToRenderer()
        {
            // HPA-736 merge review: the stage-owned NotoSerifJP faces are the
            // renderer's coverage-guaranteed middle tier; verify they reach
            // the constructor rather than being dropped.
#pragma warning disable SYSLIB0050
            var stage = (SerifFallbackResultStage)
                FormatterServices.GetUninitializedObject(typeof(SerifFallbackResultStage));
#pragma warning restore SYSLIB0050
            var serifNormal = new Mock<IFont>();
            var serifSmall = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            stage.SerifNormalToReturn = serifNormal.Object;
            stage.SerifSmallToReturn = serifSmall.Object;
            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            SetPrivateField(stage, "_resultModel", ResultScreenModel.Create(
                new PerformanceSummary(), null, 0, null, null));

            InvokePrivateMethod(stage, "InitializeComponents");

            var renderer = GetPrivateField<ResultScreenRenderer>(stage, "_resultRenderer");
            Assert.NotNull(renderer);
            Assert.Same(serifNormal.Object, GetPrivateField<IFont>(renderer!, "_serifNormalFont"));
            Assert.Same(serifSmall.Object, GetPrivateField<IFont>(renderer!, "_serifSmallFont"));
        }

        [Fact]
        public void DrawBackground_WhenBackgroundIsNotReady_ShouldFillNXViewportUsingWhitePixel()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
            var stubSpriteBatch = (SpriteBatch)FormatterServices.GetUninitializedObject(typeof(SpriteBatch));
            var whitePixel = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
#pragma warning restore SYSLIB0050
            // Uninitialized MonoGame stubs must never be finalized (host crash).
            GC.SuppressFinalize(stubSpriteBatch);
            GC.SuppressFinalize(whitePixel);
            SetPrivateField(stage, "_spriteBatch", stubSpriteBatch);
            SetPrivateField(stage, "_whitePixel", whitePixel);
            SetPrivateField(stage, "_game", DTXMania.Test.TestData.ReflectionHelpers.CreateGame());
            stage.ViewportToReturn = new Viewport(0, 0, 640, 480);

            InvokePrivateMethod(stage, "DrawBackground", stubSpriteBatch);

            Assert.Same(whitePixel, stage.DrawTextureArgument);
            // Fallback uses NX virtual dimensions (1280x720), not real viewport dims,
            // because SpriteBatch has an active 1280x720→screen viewport transform.
            Assert.Equal(new Rectangle(0, 0, ResultUILayout.NXViewport.Width, ResultUILayout.NXViewport.Height), stage.DrawTextureRectangle);
            Assert.Equal(ResultUILayout.Background.BackgroundColor, stage.DrawTextureColor);
        }

        [Fact]
        public void CleanupComponents_ShouldDisposeTrackedResourcesAndClearFields()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var fontMock = new Mock<IFont>();
            var smallFontMock = new Mock<IFont>();
            var largeFontMock = new Mock<IFont>();
            var resultSoundMock = new Mock<ISound>();
            var newRecordSoundMock = new Mock<ISound>();
            var resourceManager = new Mock<IResourceManager>();
            var renderer = new ResultScreenRenderer(resourceManager.Object, null, null, null);
            var whitePixelResource = new Mock<ITexture>();

            SetPrivateField(stage, "_whitePixelResource", whitePixelResource.Object);
            SetPrivateField(stage, "_resultFont", fontMock.Object);
            SetPrivateField(stage, "_smallResultFont", smallFontMock.Object);
            SetPrivateField(stage, "_largeResultFont", largeFontMock.Object);
            SetPrivateField(stage, "_resultSound", resultSoundMock.Object);
            SetPrivateField(stage, "_newRecordSound", newRecordSoundMock.Object);
            SetPrivateField(stage, "_resultRenderer", renderer);

            InvokePrivateMethod(stage, "CleanupComponents");

            // HPA-796: the raw pixel is borrowed — the cached ITexture reference is released,
            // not disposed.
            whitePixelResource.Verify(r => r.RemoveReference(), Times.Once);
            whitePixelResource.Verify(r => r.Dispose(), Times.Never);
            fontMock.Verify(f => f.RemoveReference(), Times.Once);
            smallFontMock.Verify(f => f.RemoveReference(), Times.Once);
            largeFontMock.Verify(f => f.RemoveReference(), Times.Once);
            resultSoundMock.Verify(s => s.RemoveReference(), Times.Once);
            newRecordSoundMock.Verify(s => s.RemoveReference(), Times.Once);
            Assert.Throws<ObjectDisposedException>(() => renderer.Load(ResultScreenModel.Create(null, null, 0, null, null)));
            Assert.Null(GetPrivateField<ITexture>(stage, "_whitePixelResource"));
            Assert.Null(GetPrivateField<Texture2D>(stage, "_whitePixel"));
            Assert.Null(GetPrivateField<IFont>(stage, "_resultFont"));
            Assert.Null(GetPrivateField<IFont>(stage, "_smallResultFont"));
            Assert.Null(GetPrivateField<IFont>(stage, "_largeResultFont"));
            Assert.Null(GetPrivateField<ISound>(stage, "_resultSound"));
            Assert.Null(GetPrivateField<ISound>(stage, "_newRecordSound"));
            Assert.Null(GetPrivateField<ResultScreenRenderer>(stage, "_resultRenderer"));
        }

        [Fact]
        public void Dispose_WhenDisposing_ShouldReleaseSpriteBatchAndCleanupComponents()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
            var spriteBatch = (TrackingSpriteBatch)FormatterServices.GetUninitializedObject(typeof(TrackingSpriteBatch));
#pragma warning restore SYSLIB0050
            var fontMock = new Mock<IFont>();
            var smallFontMock = new Mock<IFont>();
            var largeFontMock = new Mock<IFont>();
            var resultSoundMock = new Mock<ISound>();
            var newRecordSoundMock = new Mock<ISound>();
            var whitePixelResource = new Mock<ITexture>();

            SetPrivateField(stage, "_game", DTXMania.Test.TestData.ReflectionHelpers.CreateGame());
            SetPrivateField(stage, "_spriteBatch", spriteBatch);
            SetPrivateField(stage, "_uiManager", new UIManager());
            SetPrivateField(stage, "_whitePixelResource", whitePixelResource.Object);
            SetPrivateField(stage, "_resultFont", fontMock.Object);
            SetPrivateField(stage, "_smallResultFont", smallFontMock.Object);
            SetPrivateField(stage, "_largeResultFont", largeFontMock.Object);
            SetPrivateField(stage, "_resultSound", resultSoundMock.Object);
            SetPrivateField(stage, "_newRecordSound", newRecordSoundMock.Object);
            SetPrivateField(stage, "_disposed", false);

            InvokeDispose(stage, true);

            Assert.True(spriteBatch.WasDisposed);
            whitePixelResource.Verify(r => r.RemoveReference(), Times.Once);
            whitePixelResource.Verify(r => r.Dispose(), Times.Never);
            fontMock.Verify(f => f.RemoveReference(), Times.Once);
            smallFontMock.Verify(f => f.RemoveReference(), Times.Once);
            largeFontMock.Verify(f => f.RemoveReference(), Times.Once);
            resultSoundMock.Verify(s => s.RemoveReference(), Times.Once);
            newRecordSoundMock.Verify(s => s.RemoveReference(), Times.Once);
        }

        [Fact]
        public void LoadSoundForPlate_FailedPlate_ShouldLoadStageFailedSound()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var resourceManager = new Mock<IResourceManager>();
            var sound = new Mock<ISound>().Object;
            resourceManager.Setup(r => r.ResourceExists("Sounds/Stage failed.ogg")).Returns(true);
            resourceManager.Setup(r => r.TryLoadSound("Sounds/Stage failed.ogg", out sound)).Returns(true);
            SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            var result = InvokePrivateMethod<ISound>(stage, "LoadSoundForPlate", ResultPlateKind.Failed);

            Assert.NotNull(result);
            resourceManager.Verify(r => r.TryLoadSound("Sounds/Stage failed.ogg", out It.Ref<ISound?>.IsAny), Times.Once);
            resourceManager.Verify(r => r.TryLoadSound("Sounds/Stage Clear.ogg", out It.Ref<ISound?>.IsAny), Times.Never);
        }

        [Theory]
        [InlineData(ResultPlateKind.Excellent, "Sounds/Excellent.ogg")]
        [InlineData(ResultPlateKind.FullCombo, "Sounds/Full Combo.ogg")]
        [InlineData(ResultPlateKind.StageCleared, "Sounds/Stage Clear.ogg")]
        [InlineData(ResultPlateKind.Failed, "Sounds/Stage failed.ogg")]
        public void LoadSoundForPlate_ShouldMapPlateToCorrectSoundPath(ResultPlateKind plateKind, string expectedPath)
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var resourceManager = new Mock<IResourceManager>();
            var sound = new Mock<ISound>().Object;
            resourceManager.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
            resourceManager.Setup(r => r.TryLoadSound(It.IsAny<string>(), out sound)).Returns(true);
            SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            InvokePrivateMethod<ISound>(stage, "LoadSoundForPlate", plateKind);

            resourceManager.Verify(r => r.TryLoadSound(expectedPath, out It.Ref<ISound?>.IsAny), Times.Once);
        }

        [Fact]
        public void LoadSoundForPlate_FailedPlateWithoutFailSound_ShouldStaySilent()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.Setup(r => r.ResourceExists("Sounds/Stage failed.ogg")).Returns(false);
            SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            var result = InvokePrivateMethod<ISound>(stage, "LoadSoundForPlate", ResultPlateKind.Failed);

            Assert.Null(result);
            resourceManager.Verify(r => r.TryLoadSound("Sounds/Stage failed.ogg", out It.Ref<ISound?>.IsAny), Times.Never);
        }

        [Fact]
        public void ResultSoundPathFor_WithUnknownPlateKind_ShouldThrowArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => ResultStage.ResultSoundPathFor((ResultPlateKind)999));
        }

        #endregion

        #region Automatic Result Screenshot Tests (HPA-16)

        [Fact]
        public void TryScheduleResultScreenshot_WhenRevealIncomplete_ShouldNotCallCaptureQueue()
        {
            var stage = CreateScreenshotSchedulingStage(out var gameMock, completeReveal: false);

            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Never);
            Assert.Equal(0, stage.AcceptedPersistenceCalls);
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenRevealCompleteAndRequestAccepted_ShouldStartExactlyOnePersistence()
        {
            var pendingCapture = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var stage = CreateScreenshotSchedulingStage(out var gameMock, captureResult: pendingCapture.Task);

            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Once);
            Assert.Equal(1, stage.AcceptedPersistenceCalls);
            Assert.Same(pendingCapture.Task, stage.LastCaptureTask);
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenInvokedAgainAfterAcceptance_ShouldNotCallQueueOrPersistenceAgain()
        {
            var stage = CreateScreenshotSchedulingStage(out var gameMock);

            stage.TryScheduleResultScreenshot();
            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Once);
            Assert.Equal(1, stage.AcceptedPersistenceCalls);
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenBusySlotRejectsFirstDraw_ShouldAcceptOnLaterDraw()
        {
            var stage = CreateScreenshotSchedulingStage(out var gameMock, captureResult: Task.FromResult<byte[]?>(null));

            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Once);
            Assert.Equal(0, stage.AcceptedPersistenceCalls);

            var pendingCapture = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            gameMock.Setup(g => g.CaptureScreenshotAsync()).Returns(pendingCapture.Task);
            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Exactly(2));
            Assert.Equal(1, stage.AcceptedPersistenceCalls);
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenAcceptedPersistenceFails_ShouldLogWarningAndNotRetry()
        {
            var loggerFactory = new RecordingLoggerFactory();
            var stage = CreateScreenshotSchedulingStage(out var gameMock, loggerFactory: loggerFactory);
            stage.PersistenceExceptionToThrow = new IOException("disk full");

            stage.TryScheduleResultScreenshot();
            stage.TryScheduleResultScreenshot();

            Assert.Equal(1, stage.AcceptedPersistenceCalls);
            Assert.Equal(1, loggerFactory.WarningCount);
            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Once);
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenCaptureQueueThrows_ShouldConsumeOneShotAndLogWarning()
        {
            var loggerFactory = new RecordingLoggerFactory();
            var stage = CreateScreenshotSchedulingStage(out var gameMock, loggerFactory: loggerFactory);
            gameMock.Setup(g => g.CaptureScreenshotAsync())
                .Throws(new InvalidOperationException("capture queue unavailable"));

            stage.TryScheduleResultScreenshot();
            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Once);
            Assert.Equal(1, loggerFactory.WarningCount);
            Assert.Equal(0, stage.AcceptedPersistenceCalls);
        }

        [Fact]
        public async Task CaptureAndSaveResultScreenshotAsync_WhenCaptureHasBytes_ShouldWritePngUnderScreenshotsRoot()
        {
            using var appDataRoot = new TempAppDataRoot();
            var stage = CreateScreenshotSchedulingStage(out _, useRealPersistence: true);
            var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A };

            await stage.CaptureAndSaveResultScreenshotAsync(Task.FromResult<byte[]?>(pngBytes));

            var written = Directory.GetFiles(AppPaths.GetScreenshotsRoot(), "result-*.png");
            var file = Assert.Single(written);
            Assert.Equal(pngBytes, File.ReadAllBytes(file));
        }

        [Fact]
        public async Task CaptureAndSaveResultScreenshotAsync_WhenCaptureReturnsNoBytes_ShouldLogWarningAndWriteNothing()
        {
            using var appDataRoot = new TempAppDataRoot();
            var loggerFactory = new RecordingLoggerFactory();
            var stage = CreateScreenshotSchedulingStage(
                out _, useRealPersistence: true, loggerFactory: loggerFactory);

            // Both branch sides of the emptiness check (null and zero-length).
            await stage.CaptureAndSaveResultScreenshotAsync(Task.FromResult<byte[]?>(null));
            await stage.CaptureAndSaveResultScreenshotAsync(Task.FromResult<byte[]?>(Array.Empty<byte>()));

            Assert.Equal(2, loggerFactory.WarningCount);
            Assert.False(Directory.Exists(AppPaths.GetScreenshotsRoot()));
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenRealPersistenceFails_ShouldLogWarningAndNotRetry()
        {
            using var appDataRoot = new TempAppDataRoot();
            var loggerFactory = new RecordingLoggerFactory();
            var pngBytes = new byte[] { 0x89, 0x50 };
            // Blocking the Screenshots root with a file makes EnsureDirectory throw,
            // exercising the real persistence failure path through the safe wrapper.
            var blockerPath = AppPaths.GetScreenshotsRoot();
            Directory.CreateDirectory(appDataRoot.Root);
            File.WriteAllText(blockerPath, string.Empty);
            var stage = CreateScreenshotSchedulingStage(
                out var gameMock,
                captureResult: Task.FromResult<byte[]?>(pngBytes),
                useRealPersistence: true,
                loggerFactory: loggerFactory);

            stage.TryScheduleResultScreenshot();
            stage.TryScheduleResultScreenshot();

            Assert.Equal(1, stage.AcceptedPersistenceCalls);
            Assert.Equal(1, loggerFactory.WarningCount);
            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Once);
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenRevealStateMissing_ShouldNotCallCaptureQueue()
        {
            var stage = CreateScreenshotSchedulingStage(out var gameMock);
            SetPrivateField(stage, "_revealState", null);

            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Never);
            Assert.Equal(0, stage.AcceptedPersistenceCalls);
        }

        [Fact]
        public void TryScheduleResultScreenshot_WhenGameIsMissing_ShouldConsumeOneShotWithoutThrowing()
        {
            var stage = CreateScreenshotSchedulingStage(out var gameMock);
            SetPrivateField(stage, "_game", null);

            stage.TryScheduleResultScreenshot();
            stage.TryScheduleResultScreenshot();

            gameMock.Verify(g => g.CaptureScreenshotAsync(), Times.Never);
            Assert.Equal(0, stage.AcceptedPersistenceCalls);
            // One-shot consumed despite the null game (warning went to the NullLogger fallback).
            Assert.True(GetPrivateField<bool>(stage, "_resultScreenshotRequested"));
        }

        [Fact]
        public async Task CaptureAndSaveResultScreenshotAsync_WhenLoggerFactoryMissing_ShouldFallBackToNullLogger()
        {
            using var appDataRoot = new TempAppDataRoot();
            var stage = CreateScreenshotSchedulingStage(out _, useRealPersistence: true);

            var exception = await Record.ExceptionAsync(() =>
                stage.CaptureAndSaveResultScreenshotAsync(Task.FromResult<byte[]?>(null)));

            // Warning path ran against the NullLogger fallback without throwing or writing.
            Assert.Null(exception);
            Assert.False(Directory.Exists(AppPaths.GetScreenshotsRoot()));
        }

        [Fact]
        public void OnActivate_AfterPriorAcceptance_ShouldResetOneShotForNewActivation()
        {
            var stage = CreateScreenshotSchedulingStage(out _);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary { Score = 123456 }, null, 0));
            stage.TryScheduleResultScreenshot();
            Assert.Equal(1, stage.AcceptedPersistenceCalls);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnActivate"));

            Assert.Null(exception);

            // OnActivate installs a fresh (incomplete) reveal; completing it must schedule
            // a new accepted attempt, proving the one-shot flag was reset.
            GetPrivateField<ResultRevealState>(stage, "_revealState")!.Complete();
            stage.TryScheduleResultScreenshot();

            Assert.Equal(2, stage.AcceptedPersistenceCalls);
        }

        #endregion

        #region Helper Methods

        private static void InvokeDispose(ResultStage stage, bool disposing)
        {
            var method = typeof(ResultStage).GetMethod(
                "Dispose",
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(bool) },
                modifiers: null);
            Assert.NotNull(method);
            method!.Invoke(stage, new object[] { disposing });
        }

        private static ResultStage CreateUninitializedResultStageWithStageManager(double totalGameTime = 2.0, double lastStageTransitionTime = 0.0)
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var stageManager = new Mock<IStageManager>();
            var game = DTXMania.Test.TestData.ReflectionHelpers.CreateGame(totalGameTime: totalGameTime, lastStageTransitionTime: lastStageTransitionTime);

            SetPrivateField(stage, "_game", game);
            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_uiManager", new UIManager());

            return stage;
        }

        /// <summary>
        /// Wires one real host frame: an uninitialized <see cref="HostFrameBaseGame"/>
        /// whose private <c>Update(GameTime)</c> ticks the shared
        /// real shared input manager once and then runs a real
        /// <see cref="StageManager"/> whose current stage is an uninitialized
        /// <see cref="ResultStage"/> bound to the same game and manager.
        /// </summary>
        private static HostFrameBaseGame CreateHostFrameGame(
            out TickCountingInputManager inputManager,
            out StageManager stageManager,
            out ResultStage stage)
        {
#pragma warning disable SYSLIB0050
            var game = (HostFrameBaseGame)FormatterServices.GetUninitializedObject(typeof(HostFrameBaseGame));
#pragma warning restore SYSLIB0050

            inputManager = new TickCountingInputManager(
                DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager(),
                new TestMidiDeviceBackend());
            var diagnostics = new RecordingGameCrashDiagnostics();

            SetPrivateField(game, "_mainThreadActions", new ConcurrentQueue<Action>());
            SetPrivateField(game, "_pendingScreenshot", null);
            SetPrivateField(game, "_totalGameTime", 1.0);
            SetPrivateField(game, "_lastStageTransitionTime", 0.0);
            SetPrivateField(game, "_lastKnownMidiDeviceCount", 0);
            SetPrivateField(game, "_gameCrashDiagnostics", diagnostics);
            SetPrivateField(game, "_loggerFactory", diagnostics.LoggerFactory);
            SetPrivateField(game, "_logger", diagnostics.LoggerFactory.CreateLogger<BaseGame>());
            SetPrivateField(game, "<ConfigManager>k__BackingField", new ConfigManager());
            SetProperty(game, nameof(BaseGame.InputManager), inputManager);

#pragma warning disable SYSLIB0050
            stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050

            // Same instances the host exposes — the stage borrows the shared manager.
            SetPrivateField(stage, "_game", game);
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_uiManager", null);
            SetPrivateField(stage, "_elapsedTime", 0.0);
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            SetPrivateField(stage, "_isFirstUpdate", false);
            CompleteReveal(stage);

            stageManager = new StageManager(game);
            stage.StageManager = stageManager;
            var stages = GetPrivateField<Dictionary<StageType, IStage>>(stageManager, "_stages")!;
            stages[StageType.Result] = stage;
            SetPrivateField(stageManager, "_currentStage", stage);
            SetProperty(game, nameof(BaseGame.StageManager), stageManager);

            return game;
        }

        private static Mock<IStageManager> GetStageManagerMock(ResultStage stage)
        {
            return Mock.Get(stage.StageManager!);
        }

        private static void CompleteReveal(ResultStage stage)
        {
            var reveal = new ResultRevealState();
            reveal.Complete();
            SetPrivateField(stage, "_revealState", reveal);
        }

        private static void VerifySongSelectTransition(ResultStage stage, double expectedTransitionTime = 2.0)
        {
            GetStageManagerMock(stage).Verify(
                manager => manager.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(transition => transition is DTXManiaFadeTransition)),
                Times.Once);
            Assert.Equal(expectedTransitionTime, DTXMania.Test.TestData.ReflectionHelpers.GetPrivateField<double>(GetPrivateField<BaseGame>(stage, "_game")!, "_lastStageTransitionTime"));
        }

        /// <summary>
        /// Uninitialized <see cref="InspectableResultStage"/> wired to a controllable
        /// <see cref="IStageGame"/> fake whose <c>CaptureScreenshotAsync</c> returns
        /// <paramref name="captureResult"/>, with a reveal state whose completion is optional.
        /// </summary>
        private static InspectableResultStage CreateScreenshotSchedulingStage(
            out Mock<IStageGame> gameMock,
            bool completeReveal = true,
            Task<byte[]?>? captureResult = null,
            RecordingLoggerFactory? loggerFactory = null,
            bool useRealPersistence = false)
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
#pragma warning restore SYSLIB0050

            gameMock = new Mock<IStageGame>();
            gameMock.Setup(g => g.CaptureScreenshotAsync())
                .Returns(captureResult ?? new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously).Task);
            if (loggerFactory != null)
                gameMock.Setup(g => g.LoggerFactory).Returns(loggerFactory);
            SetPrivateField(stage, "_game", gameMock.Object);
            SetPrivateField(stage, "_resourceManager", CreateWhitePixelResourceManager().Object);
            stage.UseRealPersistence = useRealPersistence;

            var reveal = new ResultRevealState();
            if (completeReveal)
                reveal.Complete();
            SetPrivateField(stage, "_revealState", reveal);

            return stage;
        }

        /// <summary>
        /// Counts warning-level log records so failure-observation tests can pin that a
        /// warning was emitted without pinning the exact log text.
        /// </summary>
        /// <summary>
        /// Redirects <c>DTXMANIA_APPDATA_ROOT</c> to a unique temp directory so tests can
        /// exercise real AppPaths-based persistence without touching user app data.
        /// </summary>
        private sealed class TempAppDataRoot : IDisposable
        {
            private readonly string? _previousOverride;

            public TempAppDataRoot()
            {
                _previousOverride = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
                Root = Path.Combine(Path.GetTempPath(), $"dtx-result-screenshot-{Guid.NewGuid():N}");
                Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", Root);
            }

            public string Root { get; }

            public void Dispose()
            {
                Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _previousOverride);
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
        }

        private sealed class RecordingLoggerFactory : ILoggerFactory
        {
            public int WarningCount { get; private set; }

            public void AddProvider(ILoggerProvider provider)
            {
            }

            public ILogger CreateLogger(string categoryName) => new CountingLogger(this);

            public void Dispose()
            {
            }

            private sealed class CountingLogger : ILogger
            {
                private readonly RecordingLoggerFactory _owner;

                public CountingLogger(RecordingLoggerFactory owner)
                {
                    _owner = owner;
                }

                public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

                public bool IsEnabled(LogLevel logLevel) => true;

                public void Log<TState>(
                    LogLevel logLevel,
                    EventId eventId,
                    TState state,
                    Exception? exception,
                    Func<TState, Exception?, string> formatter)
                {
                    if (logLevel == LogLevel.Warning)
                        _owner.WarningCount++;
                }
            }
        }

        // Minimal BaseGame whose Update(GameTime) host frame can run headless:
        // CompleteBaseUpdate is the only XNA Game.Update call in the path, so it
        // is stubbed out while everything above it (time, input tick, stage
        // dispatch, action drain) executes for real.
        private sealed class HostFrameBaseGame : BaseGame
        {
            private HostFrameBaseGame()
                : base(new RecordingGameCrashDiagnostics())
            {
            }

            internal override bool IsWindowActive => false;

            internal override void CompleteBaseUpdate(GameTime gameTime)
            {
            }
        }

        /// <summary>
        /// Real <see cref="InputManager"/> that counts <see cref="Update"/> calls so
        /// host-frame tests can prove the shared manager is ticked exactly once.
        /// </summary>
        private sealed class TickCountingInputManager : InputManager
        {
            public TickCountingInputManager(ConfigManager configManager, IMidiDeviceBackend midiDeviceBackend)
                : base(configManager, midiDeviceBackend)
            {
            }

            public int UpdateCallCount { get; private set; }

            public override void Update(double deltaTime = 0)
            {
                UpdateCallCount++;
                base.Update(deltaTime);
            }
        }

        private sealed class TrackingInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            public bool UpdateCalled { get; private set; }
            public bool ClearPendingCommandsCalled { get; private set; }
            public bool ResetKeyRepeatStatesCalled { get; private set; }

            public void Enqueue(InputCommand command)
            {
                EnqueueCommand(command);
            }

            public override void Update(double deltaTime = 0)
            {
                UpdateCalled = true;
                base.Update(deltaTime);
            }

            public override void ClearPendingCommands()
            {
                ClearPendingCommandsCalled = true;
                base.ClearPendingCommands();
            }

            public override void ResetKeyRepeatStates()
            {
                ResetKeyRepeatStatesCalled = true;
                base.ResetKeyRepeatStates();
            }
        }

        private sealed class TrackingSpriteBatch : SpriteBatch
        {
            public TrackingSpriteBatch() : base(null!)
            {
            }

            public bool WasDisposed { get; private set; }

            protected override void Dispose(bool disposing)
            {
                WasDisposed = true;
            }
        }

        /// <summary>
        /// Stage whose title-role creator throws before it can load; every
        /// other role behaves normally so per-role isolation is observable.
        /// </summary>
        private sealed class OptionalTitleFontThrowingResultStage : ResultStage
        {
            public OptionalTitleFontThrowingResultStage(IStageGame game)
                : base(game)
            {
            }

            public IFont? ArtistFontToReturn { get; set; }

            internal override IFont? CreateTitleFont()
                => throw new InvalidOperationException("title font unavailable");

            internal override IFont? CreateArtistFont()
                => ArtistFontToReturn;
        }

        /// <summary>
        /// Stage whose serif fallback creators return marker fonts so the
        /// renderer wiring is observable; every other role resolves to null
        /// on the bare resource-manager mock.
        /// </summary>
        private sealed class SerifFallbackResultStage : ResultStage
        {
            public SerifFallbackResultStage(IStageGame game)
                : base(game)
            {
            }

            public IFont? SerifNormalToReturn { get; set; }

            public IFont? SerifSmallToReturn { get; set; }

            internal override IFont? CreateSerifNormalResultFont()
                => SerifNormalToReturn;

            internal override IFont? CreateSerifSmallResultFont()
                => SerifSmallToReturn;
        }

        private sealed class InspectableResultStage : ResultStage
        {
            public InspectableResultStage(IStageGame game)
                : base(game)
            {
            }

            public Viewport ViewportToReturn { get; set; }

            public Texture2D? WhitePixelToReturn { get; set; }

            public Exception? FontExceptionToThrow { get; set; }

            public bool UseRealPersistence { get; set; }

            public Exception? PersistenceExceptionToThrow { get; set; }

            public int AcceptedPersistenceCalls { get; private set; }

            public Task<byte[]?>? LastCaptureTask { get; private set; }

            public Texture2D? DrawTextureArgument { get; private set; }

            public Rectangle? DrawTextureRectangle { get; private set; }

            public Color? DrawTextureColor { get; private set; }

            public bool WhitePixelRequested { get; internal set; }

            public bool ResultFontRequested { get; private set; }

            public bool SmallResultFontRequested { get; private set; }

            public bool LargeResultFontRequested { get; private set; }

            internal override IFont CreateResultFont()
            {
                ResultFontRequested = true;
                if (FontExceptionToThrow != null)
                    throw FontExceptionToThrow;
                return null!;
            }

            internal override IFont CreateSmallResultFont()
            {
                SmallResultFontRequested = true;
                return null!;
            }

            internal override IFont CreateLargeResultFont()
            {
                LargeResultFontRequested = true;
                return null!;
            }

            internal override ResultScreenRenderer CreateResultRenderer()
            {
                return null!;
            }

            internal override Viewport GetBackgroundViewport()
            {
                return ViewportToReturn;
            }

            internal override void DrawTexture(SpriteBatch spriteBatch, Texture2D texture, Rectangle destinationRectangle, Color color)
            {
                DrawTextureArgument = texture;
                DrawTextureRectangle = destinationRectangle;
                DrawTextureColor = color;
            }

            internal override async Task CaptureAndSaveResultScreenshotAsync(Task<byte[]?> captureTask)
            {
                AcceptedPersistenceCalls++;
                LastCaptureTask = captureTask;
                if (UseRealPersistence)
                {
                    await base.CaptureAndSaveResultScreenshotAsync(captureTask);
                    return;
                }
                if (PersistenceExceptionToThrow != null)
                    throw PersistenceExceptionToThrow;
            }
        }

        #endregion

        [Fact]
        public void HandleInput_WithNullInputManager_ShouldReturn()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "HandleInput"));

            Assert.Null(exception);
        }

        [Fact]
        public void ExecuteInputCommand_Activate_ShouldTransitionToSongSelect()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            SetPrivateField(stage, "_game", game);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            CompleteReveal(stage);

            var command = new DTXMania.Game.Lib.Input.InputCommand(
                DTXMania.Game.Lib.Input.InputCommandType.Activate, 0.0);

            InvokePrivateMethod(stage, "ExecuteInputCommand", command);

            stageManager.Verify(
                m => m.ChangeStage(
                    StageType.SongSelect,
                    It.IsAny<IStageTransition>()),
                Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_Back_ShouldTransitionToSongSelect()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            SetPrivateField(stage, "_game", game);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            CompleteReveal(stage);

            var command = new DTXMania.Game.Lib.Input.InputCommand(
                DTXMania.Game.Lib.Input.InputCommandType.Back, 0.0);

            InvokePrivateMethod(stage, "ExecuteInputCommand", command);

            stageManager.Verify(
                m => m.ChangeStage(
                    StageType.SongSelect,
                    It.Is<IStageTransition>(t => t is DTXManiaFadeTransition)),
                Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_WhenCannotTransition_ShouldNotTransition()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var game = CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            SetPrivateField(stage, "_game", game);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            CompleteReveal(stage);

            var command = new DTXMania.Game.Lib.Input.InputCommand(
                DTXMania.Game.Lib.Input.InputCommandType.Activate, 0.0);

            InvokePrivateMethod(stage, "ExecuteInputCommand", command);

            stageManager.Verify(
                m => m.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>()),
                Times.Never);
        }

        [Fact]
        public void CleanupComponents_ShouldDisposeWhitePixelAndReleaseFont()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var whitePixelResource = new Mock<ITexture>();
            var font = new Mock<IFont>();
            var smallFont = new Mock<IFont>();
            var largeFont = new Mock<IFont>();
            var resultSound = new Mock<ISound>();
            var newRecordSound = new Mock<ISound>();
            var resourceManager = new Mock<IResourceManager>();
            var renderer = new ResultScreenRenderer(resourceManager.Object, null, null, null);

            SetPrivateField(stage, "_whitePixelResource", whitePixelResource.Object);
            SetPrivateField(stage, "_resultFont", font.Object);
            SetPrivateField(stage, "_smallResultFont", smallFont.Object);
            SetPrivateField(stage, "_largeResultFont", largeFont.Object);
            SetPrivateField(stage, "_resultSound", resultSound.Object);
            SetPrivateField(stage, "_newRecordSound", newRecordSound.Object);
            SetPrivateField(stage, "_resultRenderer", renderer);

            InvokePrivateMethod(stage, "CleanupComponents");

            font.Verify(f => f.RemoveReference(), Times.Once);
            smallFont.Verify(f => f.RemoveReference(), Times.Once);
            largeFont.Verify(f => f.RemoveReference(), Times.Once);
            resultSound.Verify(s => s.RemoveReference(), Times.Once);
            newRecordSound.Verify(s => s.RemoveReference(), Times.Once);
            // HPA-796: the borrowed raw pixel is released (RemoveReference), not disposed.
            whitePixelResource.Verify(t => t.RemoveReference(), Times.Once);
            whitePixelResource.Verify(t => t.Dispose(), Times.Never);
            Assert.Throws<ObjectDisposedException>(() => renderer.Load(ResultScreenModel.Create(null, null, 0, null, null)));
            Assert.Null(GetPrivateField<ITexture>(stage, "_whitePixelResource"));
            Assert.Null(GetPrivateField<Texture2D>(stage, "_whitePixel"));
            Assert.Null(GetPrivateField<IFont>(stage, "_resultFont"));
            Assert.Null(GetPrivateField<IFont>(stage, "_smallResultFont"));
            Assert.Null(GetPrivateField<IFont>(stage, "_largeResultFont"));
            Assert.Null(GetPrivateField<ISound>(stage, "_resultSound"));
            Assert.Null(GetPrivateField<ISound>(stage, "_newRecordSound"));
            Assert.Null(GetPrivateField<ResultScreenRenderer>(stage, "_resultRenderer"));
        }

        [Fact]
        public void ExtractSharedData_WithNoSong_ShouldLeaveSongNull()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary { Score = 100 }, null, 0));

            InvokePrivateMethod(stage, "ExtractSharedData");

            Assert.Null(GetPrivateField<object>(stage, "_selectedSong"));
            var summary = GetPrivateField<PerformanceSummary>(stage, "_performanceSummary");
            Assert.NotNull(summary);
            Assert.Equal(100, summary!.Score);
        }

        [Fact]
        public void OnActivate_WhenInputManagerIsNull_ShouldInitializeComponentsWithoutThrowing()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableNullInputResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableNullInputResultStage));
#pragma warning restore SYSLIB0050
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_resourceManager", CreateWhitePixelResourceManager(() => stage.WhitePixelRequested = true).Object);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary { Score = 123456 }, null, 0));

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnActivate"));

            Assert.Null(exception);
            Assert.True(stage.WhitePixelRequested);
            Assert.True(stage.ResultFontRequested);
        }

        /// <summary>
        /// A game-style library over an initialized in-memory SQLite database
        /// (HPA-801): lets uninitialized-stage tests exercise the real save path
        /// without a shared singleton or host AppData writes. The returned
        /// connection must stay open for the lifetime of the library — :memory:
        /// databases vanish when their last connection closes.
        /// </summary>
        private static (SqliteConnection Connection, SongLibrary Library) CreateInMemoryLibrary()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            var options = new DbContextOptionsBuilder<SongDbContext>()
                .UseSqlite(connection)
                .Options;
            using (var schema = new SongDbContext(options))
                schema.Database.EnsureCreated();
            return (connection, new SongLibrary(new SongDatabase(options)));
        }

        // HPA-796: fixture-owned managed pixel — acquisition is observed through an
        // IResourceManager mock instead of the deleted CreateWhitePixel factory seam.
        private static Mock<IResourceManager> CreateWhitePixelResourceManager(
            Action? onAcquired = null,
            Texture2D? rawPixel = null)
        {
            var resource = new Mock<ITexture>();
#pragma warning disable SYSLIB0050
            var borrowedPixel = rawPixel ?? (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
#pragma warning restore SYSLIB0050
            // An uninitialized MonoGame texture reaching its finalizer crashes the test host
            // (GraphicsDevice.RemoveResourceReference(null)); stubs must never be finalized.
            GC.SuppressFinalize(borrowedPixel);
            resource.SetupGet(t => t.Texture).Returns(borrowedPixel);
            var resourceManager = new Mock<IResourceManager>();
            var setup = resourceManager.Setup(manager => manager.CreateTextureFromColor(Color.White));
            if (onAcquired != null)
                setup.Callback(onAcquired);
            setup.Returns(resource.Object);
            return resourceManager;
        }

        [Fact]
        public void OnActivate_ShouldBuildModelBeforePersistenceAndInitializeReveal()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableNullInputResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableNullInputResultStage));
#pragma warning restore SYSLIB0050
            var summary = new PerformanceSummary
            {
                Score = 123456,
                ClearFlag = true,
                PerfectCount = 10,
                TotalNotes = 10,
                PlayingSkill = 100.0,
                GameSkill = 100.0
            };

            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_resourceManager", CreateWhitePixelResourceManager().Object);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(summary, null, 0));

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnActivate"));

            Assert.Null(exception);
            Assert.True(stage.ResultFontRequested);
            Assert.NotNull(GetPrivateField<object>(stage, "_resultModel"));
            Assert.NotNull(GetPrivateField<object>(stage, "_revealState"));
        }

        [Fact]
        public void OnActivate_WhenResultFailed_ShouldPlayStageFailedSoundOnce()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableNullInputResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableNullInputResultStage));
#pragma warning restore SYSLIB0050
            var resources = new Mock<IResourceManager>();
            var failedSound = new Mock<ISound>();
            failedSound.Setup(s => s.Play()).Returns(new Mock<ISoundInstance>().Object);
            var failedCue = failedSound.Object;
            var clearSound = new Mock<ISound>().Object;
            var newRecordSound = new Mock<ISound>().Object;
            resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
            resources.Setup(r => r.TryLoadSound("Sounds/Stage failed.ogg", out failedCue)).Returns(true);
            resources.Setup(r => r.TryLoadSound("Sounds/Stage Clear.ogg", out clearSound)).Returns(true);
            resources.Setup(r => r.TryLoadSound("Sounds/New Record.ogg", out newRecordSound)).Returns(true);

            SetPrivateField(stage, "_resourceManager", resources.Object);
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_uiManager", new UIManager());
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary
            {
                Score = 123456,
                ClearFlag = false,
                PerfectCount = 5,
                TotalNotes = 10,
                PlayingSkill = 40.0,
                GameSkill = 40.0
            }, null, 0));

            InvokePrivateMethod(stage, "OnActivate");

            // Spec: a failed run plays the fail cue, not the stage-clear or NEW RECORD cue.
            failedSound.Verify(s => s.Play(), Times.Once);
            Mock.Get(clearSound).Verify(s => s.Play(), Times.Never);
            Mock.Get(newRecordSound).Verify(s => s.Play(), Times.Never);
            resources.Verify(r => r.TryLoadSound("Sounds/Stage Clear.ogg", out It.Ref<ISound?>.IsAny), Times.Never);
            resources.Verify(r => r.TryLoadSound("Sounds/New Record.ogg", out It.Ref<ISound?>.IsAny), Times.Never);

            // Drive the same reveal path the new-record test uses: none of that may
            // change after the reveal completes, because a failed run never records.
            InvokePrivateMethod(stage, "OnUpdate", ResultRevealState.TotalRevealSeconds);
            InvokePrivateMethod(stage, "OnUpdate", 0.1);

            failedSound.Verify(s => s.Play(), Times.Once);
            Mock.Get(clearSound).Verify(s => s.Play(), Times.Never);
            Mock.Get(newRecordSound).Verify(s => s.Play(), Times.Never);
            resources.Verify(r => r.TryLoadSound("Sounds/Stage Clear.ogg", out It.Ref<ISound?>.IsAny), Times.Never);
            resources.Verify(r => r.TryLoadSound("Sounds/New Record.ogg", out It.Ref<ISound?>.IsAny), Times.Never);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Equal("Sounds/Stage failed.ogg", telemetry.ResultSoundPath);
            Assert.False(telemetry.NewRecordSoundStarted);
        }

        // HPA-734 fix round 1: the Critical regression — an all-perfect failed
        // summary must never route to the Excellent cue, fail cue or not.
        [Fact]
        public void OnActivate_WhenResultFailedAllPerfect_ShouldNeverLoadExcellentSound()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableNullInputResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableNullInputResultStage));
#pragma warning restore SYSLIB0050
            var resources = new Mock<IResourceManager>();
            var failedSound = new Mock<ISound>();
            failedSound.Setup(s => s.Play()).Returns(new Mock<ISoundInstance>().Object);
            var failedCue = failedSound.Object;
            var excellentSound = new Mock<ISound>().Object;
            resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
            resources.Setup(r => r.TryLoadSound("Sounds/Stage failed.ogg", out failedCue)).Returns(true);
            resources.Setup(r => r.TryLoadSound("Sounds/Excellent.ogg", out excellentSound)).Returns(true);

            SetPrivateField(stage, "_resourceManager", resources.Object);
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_uiManager", new UIManager());
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary
            {
                Score = 123456,
                ClearFlag = false,
                PerfectCount = 100,
                TotalNotes = 100,
                PlayingSkill = 40.0,
                GameSkill = 40.0
            }, null, 0));

            InvokePrivateMethod(stage, "OnActivate");

            failedSound.Verify(s => s.Play(), Times.Once);
            resources.Verify(r => r.TryLoadSound("Sounds/Stage failed.ogg", out It.Ref<ISound?>.IsAny), Times.Once);
            resources.Verify(r => r.TryLoadSound("Sounds/Excellent.ogg", out It.Ref<ISound?>.IsAny), Times.Never);
            Mock.Get(excellentSound).Verify(s => s.Play(), Times.Never);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Equal("Sounds/Stage failed.ogg", telemetry.ResultSoundPath);
        }

        [Fact]
        public void OnActivate_WhenFailSoundIsSilentFallback_ShouldNotReportStart()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableNullInputResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableNullInputResultStage));
#pragma warning restore SYSLIB0050
            var resources = new Mock<IResourceManager>();
            var fallbackSound = new Mock<ISound>().Object;
            resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
            resources.Setup(r => r.TryLoadSound(It.IsAny<string>(), out fallbackSound)).Returns(false);

            SetPrivateField(stage, "_resourceManager", resources.Object);
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary
            {
                Score = 123456,
                ClearFlag = false,
                PerfectCount = 5,
                TotalNotes = 10,
                PlayingSkill = 40.0,
                GameSkill = 40.0
            }, null, 0));

            InvokePrivateMethod(stage, "OnActivate");

            // TryLoadSound hands back a silent fallback on failure: release it, play nothing.
            Mock.Get(fallbackSound).Verify(s => s.RemoveReference(), Times.Once);
            Mock.Get(fallbackSound).Verify(s => s.Play(), Times.Never);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Null(telemetry.ResultSoundPath);
        }

        [Fact]
        public void OnActivate_WhenPlayReturnsNull_ShouldNotReportStart()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableNullInputResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableNullInputResultStage));
#pragma warning restore SYSLIB0050
            var resources = new Mock<IResourceManager>();
            var sound = new Mock<ISound>();
            sound.Setup(s => s.Play()).Returns((ISoundInstance?)null);
            var loaded = sound.Object;
            resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
            resources.Setup(r => r.TryLoadSound("Sounds/Stage failed.ogg", out loaded)).Returns(true);

            SetPrivateField(stage, "_resourceManager", resources.Object);
            SetPrivateField(stage, "_inputManager", null);
            SetPrivateField(stage, "_transitionPayload", new PerformanceResult(new PerformanceSummary
            {
                Score = 123456,
                ClearFlag = false,
                PerfectCount = 5,
                TotalNotes = 10,
                PlayingSkill = 40.0,
                GameSkill = 40.0
            }, null, 0));

            InvokePrivateMethod(stage, "OnActivate");

            sound.Verify(s => s.Play(), Times.Once);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Null(telemetry.ResultSoundPath);
        }

        [Fact]
        public void PlayResultSound_WhenResultModelIsNull_ShouldNotPlaySound()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var sound = new Mock<ISound>();
            sound.Setup(s => s.Play()).Returns(new Mock<ISoundInstance>().Object);

            SetPrivateField(stage, "_resultSound", sound.Object);
            SetPrivateField(stage, "_resultModel", null);

            InvokePrivateMethod(stage, "PlayResultSound");

            sound.Verify(s => s.Play(), Times.Never);
            Assert.Null(GetPrivateField<string>(stage, "_resultSoundPath"));
        }

        private sealed class InspectableNullInputResultStage : ResultStage
        {
            public InspectableNullInputResultStage(BaseGame game) : base(game) { }

            public bool WhitePixelRequested { get; internal set; }
            public bool ResultFontRequested { get; private set; }

            internal override IFont CreateResultFont()
            {
                ResultFontRequested = true;
                return null!;
            }

            internal override IFont CreateSmallResultFont()
            {
                return null!;
            }

            internal override IFont CreateLargeResultFont()
            {
                return null!;
            }

            internal override ResultScreenRenderer CreateResultRenderer()
            {
                return null!;
            }
        }

        [Fact]
        public void DrawFallbackBackground_WithWhitePixel_ShouldDrawTexture()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
            var whitePixel = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
#pragma warning restore SYSLIB0050
            GC.SuppressFinalize(whitePixel);
            SetPrivateField(stage, "_whitePixel", whitePixel);

            var rect = new Rectangle(0, 0, 800, 600);
            var color = Color.DarkBlue;

            stage.DrawFallbackBackground(null!, rect, color);

            Assert.Same(whitePixel, stage.DrawTextureArgument);
            Assert.Equal(rect, stage.DrawTextureRectangle);
            Assert.Equal(color, stage.DrawTextureColor);
        }

        [Fact]
        public void DrawFallbackBackground_WithoutWhitePixel_ShouldNotDraw()
        {
#pragma warning disable SYSLIB0050
            var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
#pragma warning restore SYSLIB0050
            SetPrivateField(stage, "_whitePixel", null);

            var rect = new Rectangle(0, 0, 800, 600);
            var color = Color.DarkBlue;

            stage.DrawFallbackBackground(null!, rect, color);

            Assert.Null(stage.DrawTextureArgument);
            Assert.Null(stage.DrawTextureRectangle);
            Assert.Null(stage.DrawTextureColor);
        }

        [Fact]
        public void OnActivate_WithSelectedSongAndDifficulty_ShouldExtractSharedDataAndRequestScorePersist()
        {
            {

#pragma warning disable SYSLIB0050
                var stage = (InspectableResultStage)FormatterServices.GetUninitializedObject(typeof(InspectableResultStage));
#pragma warning restore SYSLIB0050

                var summary = new PerformanceSummary
                {
                    Score = 750000,
                    MaxCombo = 120,
                    ClearFlag = true,
                    GameSkill = 124.5
                };
                var chart = new SongChart
                {
                    Id = 42,
                    HasDrumChart = true,
                    DrumLevel = 75
                };
                var song = new SongListNode
                {
                    DatabaseSong = new SongEntity
                    {
                        Charts = new List<SongChart> { chart }
                    }
                };
                SetPrivateField(stage, "_inputManager", null);
                SetPrivateField(stage, "_resourceManager", CreateWhitePixelResourceManager(() => stage.WhitePixelRequested = true).Object);
                SetPrivateField(stage, "_transitionPayload", new PerformanceResult(summary, song, 0));

                var exception = Record.Exception(() => InvokePrivateMethod(stage, "OnActivate"));

                Assert.Null(exception);
                Assert.Same(summary, GetPrivateField<PerformanceSummary>(stage, "_performanceSummary"));
                Assert.Same(song, GetPrivateField<SongListNode?>(stage, "_selectedSong"));
                Assert.Equal(0, GetPrivateField<int>(stage, "_selectedDifficulty"));
                Assert.True(stage.WhitePixelRequested);
                Assert.True(stage.ResultFontRequested);
                Assert.True(stage.SmallResultFontRequested);
                Assert.True(stage.LargeResultFontRequested);
            }
        }

        [Fact]
        public void CleanupComponents_WithDisplayFontsLoaded_ShouldReleaseAndClearBothFonts()
        {
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var valueFont = new Mock<IFont>();
            var countFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_valueResultFont", valueFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_countResultFont", countFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "CleanupComponents");

            valueFont.Verify(value => value.RemoveReference(), Times.Once);
            countFont.Verify(value => value.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_valueResultFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_countResultFont"));
        }

        [Fact]
        public void CleanupComponents_WithSerifFallbackFontsLoaded_ShouldReleaseAndClearThem()
        {
            // The explicit NotoSerifJP faces are stage-owned like every other
            // role font: deactivation must release and clear them.
#pragma warning disable SYSLIB0050
            var stage = (ResultStage)FormatterServices.GetUninitializedObject(typeof(ResultStage));
#pragma warning restore SYSLIB0050
            var serifNormalFont = new Mock<IFont>();
            var serifSmallFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_serifNormalResultFont", serifNormalFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_serifSmallResultFont", serifSmallFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "CleanupComponents");

            serifNormalFont.Verify(value => value.RemoveReference(), Times.Once);
            serifSmallFont.Verify(value => value.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_serifNormalResultFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_serifSmallResultFont"));
        }
    }
}
