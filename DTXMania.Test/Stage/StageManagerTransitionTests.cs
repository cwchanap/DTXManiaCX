using System;
using System.Collections.Generic;
using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Diagnostics.CrashReporting;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public class StageManagerTransitionTests : IDisposable
    {
        private readonly StageManager _stageManager;
        private readonly TestStage _titleStage;
        private readonly TestStage _configStage;
        private readonly TestStage _resultStage;

        public StageManagerTransitionTests()
        {
            _stageManager = new StageManager(ReflectionHelpers.CreateGame());
            _titleStage = new TestStage(StageType.Title);
            _configStage = new TestStage(StageType.Config);
            _resultStage = new TestStage(StageType.Result);

            RegisterStage(_titleStage);
            RegisterStage(_configStage);
            RegisterStage(_resultStage);
        }

        public void Dispose()
        {
            _stageManager.Dispose();
        }

        [Fact]
        public void Constructor_WithNullGame_ShouldThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new StageManager(null!));
        }

        [Fact]
        public void ChangeStage_WithoutExplicitTransition_ShouldUseInstantTransition()
        {
            _stageManager.ChangeStage(StageType.Title);

            Assert.Same(_titleStage, _stageManager.CurrentStage);
            Assert.False(_stageManager.IsTransitioning);
            Assert.Equal(StagePhase.Normal, _stageManager.CurrentPhase);
            Assert.Equal(1, _titleStage.ActivateCount);
            Assert.Equal(1, _titleStage.TransitionInCount);
            Assert.Equal(1, _titleStage.TransitionCompleteCount);
        }

        [Fact]
        public void ChangeStage_ShouldRecordRequestedAndCompletedBreadcrumbs()
        {
            var breadcrumbs = new RecordingBreadcrumbSink();
            var contexts = new RecordingContextSink();
            using var manager = new StageManager(
                ReflectionHelpers.CreateGame(),
                NullLogger<StageManager>.Instance,
                breadcrumbs,
                contexts);
            var title = new TestStage(StageType.Title) { StageManager = manager };
            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(manager, "_stages");
            Assert.NotNull(stages);
            stages![StageType.Title] = title;

            manager.ChangeStage(StageType.Title);

            Assert.Contains(breadcrumbs.Events, item => item.EventName == "stage_transition_requested");
            Assert.Contains(breadcrumbs.Events, item => item.EventName == "stage_transition_completed");
            var stage = Assert.Single(contexts.Snapshots, item => item.Kind == CrashContextKind.Stage);
            Assert.Equal(StageType.Title, stage.Fields["Stage"]);
        }

        [Fact]
        public void ChangeStage_WhenRejected_ShouldUseTheFixedRejectedBreadcrumb()
        {
            var breadcrumbs = new RecordingBreadcrumbSink();
            using var manager = new StageManager(
                ReflectionHelpers.CreateGame(),
                NullLogger<StageManager>.Instance,
                breadcrumbs,
                EmptyCrashContextSink.Instance);
            manager.Dispose();

            manager.ChangeStage(StageType.Title);

            var rejected = Assert.Single(
                breadcrumbs.Events,
                item => item.EventName == "stage_transition_rejected");
            Assert.Equal(StageTransitionRejectionReason.Disposed, rejected.Properties["Reason"]);
        }

        [Fact]
        public void ChangeStage_WithInstantTransition_ShouldDeactivatePreviousStageAndPassPayload()
        {
            var payload = new SongPlayRequest(new SongListNode { Title = "Song" }, 2);
            SetCurrentStage(_titleStage);

            _stageManager.ChangeStage(StageType.Config, new InstantTransition(), payload);

            Assert.Same(_configStage, _stageManager.CurrentStage);
            Assert.False(_stageManager.IsTransitioning);
            Assert.Equal(1, _titleStage.TransitionOutCount);
            Assert.Equal(1, _titleStage.DeactivateCount);
            Assert.Equal(1, _configStage.ActivateWithPayloadCount);
            Assert.Same(payload, _configStage.LastPayload);
            Assert.Equal(1, _configStage.TransitionInCount);
            Assert.Equal(1, _configStage.TransitionCompleteCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_pendingPayload"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_currentTransition"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_previousStage"));
        }

        [Fact]
        public void ChangeStage_WhenDisposed_ShouldIgnoreRequestedTransition()
        {
            SetCurrentStage(_titleStage);
            ReflectionHelpers.SetPrivateField(_stageManager, "_disposed", true);

            _stageManager.ChangeStage(StageType.Config);

            Assert.Same(_titleStage, _stageManager.CurrentStage);
            Assert.False(_stageManager.IsTransitioning);
            Assert.Equal(0, _configStage.ActivateCount);
        }

        [Fact]
        public void ChangeStage_WhenAlreadyTransitioning_ShouldIgnoreNewRequest()
        {
            var transition = new TestTransition(isComplete: false, fadeOutAlpha: 1.0f);
            SetCurrentStage(_titleStage);

            _stageManager.ChangeStage(StageType.Config, transition);
            _stageManager.ChangeStage(StageType.Result);

            Assert.True(_stageManager.IsTransitioning);
            Assert.Equal(StageType.Config, ReflectionHelpers.GetPrivateField<StageType>(_stageManager, "_targetStageType"));
            Assert.Equal(1, _titleStage.TransitionOutCount);
            Assert.Equal(0, _resultStage.ActivateCount);
        }

        [Fact]
        public void ChangeStage_WithUnknownStageType_ShouldThrowArgumentException()
        {
            var ex = Assert.Throws<ArgumentException>(() => _stageManager.ChangeStage((StageType)999));

            Assert.Contains("Unknown stage type", ex.Message);
        }

        [Fact]
        public void Update_WhenTransitionCompletes_ShouldActivateTargetAndUpdateIt()
        {
            var transition = new TestTransition(isComplete: false, fadeOutAlpha: 1.0f)
            {
                CompleteAfterUpdate = true
            };
            SetCurrentStage(_titleStage);

            _stageManager.ChangeStage(StageType.Config, transition);
            _stageManager.Update(0.25);

            Assert.False(_stageManager.IsTransitioning);
            Assert.Same(_configStage, _stageManager.CurrentStage);
            Assert.Equal(1, _titleStage.DeactivateCount);
            Assert.Equal(1, _configStage.ActivateCount);
            Assert.Null(_configStage.LastPayload);
            Assert.Equal(1, _configStage.TransitionInCount);
            Assert.Equal(1, _configStage.TransitionCompleteCount);
            Assert.Equal(1, _configStage.UpdateCount);
        }

        [Fact]
        public void Update_WhenDisposed_ShouldNotUpdateCurrentStage()
        {
            SetCurrentStage(_titleStage);
            ReflectionHelpers.SetPrivateField(_stageManager, "_disposed", true);

            _stageManager.Update(0.25);

            Assert.Equal(0, _titleStage.UpdateCount);
        }

        [Fact]
        public void Draw_WhenNotTransitioning_ShouldDrawCurrentStage()
        {
            SetCurrentStage(_titleStage);

            _stageManager.Draw(0.1);

            Assert.Equal(1, _titleStage.DrawCount);
        }

        [Fact]
        public void Draw_WhenTransitionFadeOutAlphaPositive_ShouldDrawCurrentStage()
        {
            SetCurrentStage(_titleStage);
            _stageManager.ChangeStage(StageType.Config, new TestTransition(isComplete: false, fadeOutAlpha: 0.5f));

            _stageManager.Draw(0.1);

            Assert.Equal(1, _titleStage.DrawCount);
            Assert.Equal(0, _configStage.DrawCount);
        }

        [Fact]
        public void Draw_WhenTransitionFadeOutAlphaZero_ShouldSkipCurrentStageDraw()
        {
            SetCurrentStage(_titleStage);
            _stageManager.ChangeStage(StageType.Config, new TestTransition(isComplete: false, fadeOutAlpha: 0.0f));

            _stageManager.Draw(0.1);

            Assert.Equal(0, _titleStage.DrawCount);
        }

        [Fact]
        public void Draw_WhenDisposed_ShouldNotDrawCurrentStage()
        {
            SetCurrentStage(_titleStage);
            ReflectionHelpers.SetPrivateField(_stageManager, "_disposed", true);

            _stageManager.Draw(0.1);

            Assert.Equal(0, _titleStage.DrawCount);
        }

        [Fact]
        public void DrawTransition_WhenCurrentStageIsNull_ShouldNotThrow()
        {
            // Set up a transition state with null current stage
            ReflectionHelpers.SetPrivateField(_stageManager, "_currentStage", null);
            ReflectionHelpers.SetPrivateField(_stageManager, "_isTransitioning", true);
            ReflectionHelpers.SetPrivateField(_stageManager, "_currentTransition", new TestTransition(isComplete: false, fadeOutAlpha: 0.5f));

            // Should not throw
            var exception = Record.Exception(() => _stageManager.Draw(0.1));
            Assert.Null(exception);
        }


        [Fact]
        public void ChangeStageFromSongTransitionToPerformance_ShouldClearPendingInputBeforeStageBecomesCurrent()
        {
            var inputManager = new ClearRecordingInputManager();
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(inputManager);
            using var manager = new StageManager(game.Object);
            inputManager.CurrentStageProbe = () => manager.CurrentStage;
            var songTransition = SetCurrentStage(manager, StageType.SongTransition);
            var performance = new TestStage(StageType.Performance);
            RegisterStage(manager, performance);

            manager.ChangeStage(StageType.Performance, new InstantTransition());

            Assert.Equal(1, inputManager.ClearCount);
            Assert.Same(songTransition, inputManager.StageAtClear);
            Assert.Equal(1, performance.ActivateCount);
            Assert.Same(performance, manager.CurrentStage);
        }

        [Fact]
        public void ChangeStageToSongSelectWithHandoffMarker_ShouldClearPendingInputBeforeActivation()
        {
            // HPA-804: the accepted SongTransition→SongSelect handoff carries the
            // marker payload; StageManager runs the single input boundary clear
            // after acceptance, before the destination stage activates.
            var inputManager = new ClearRecordingInputManager();
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(inputManager);
            using var manager = new StageManager(game.Object);
            inputManager.PhaseProbe = () => manager.CurrentPhase;
            var songSelect = new TestStage(StageType.SongSelect);
            RegisterStage(manager, songSelect);

            manager.ChangeStage(
                StageType.SongSelect,
                new InstantTransition(),
                new SongSelectInputHandoff());

            Assert.Equal(1, inputManager.ClearCount);
            // The clear ran while the destination stage was still Inactive —
            // i.e. inside the completion path, not from the stage's Activate.
            Assert.Equal(StagePhase.Inactive, inputManager.PhaseAtClear);
            Assert.Equal(1, songSelect.ActivateWithPayloadCount);
            Assert.IsType<SongSelectInputHandoff>(songSelect.LastPayload);
            Assert.Equal(StagePhase.Normal, manager.CurrentPhase);
        }


        [Fact]
        public void ChangeStageToSongTransition_ShouldClearPendingInputBeforeStageBecomesCurrent()
        {
            var inputManager = new ClearRecordingInputManager();
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(inputManager);
            using var manager = new StageManager(game.Object);
            inputManager.CurrentStageProbe = () => manager.CurrentStage;
            var titleStage = SetCurrentStage(manager, StageType.Title);
            var songTransition = new TestStage(StageType.SongTransition);
            RegisterStage(manager, songTransition);

            manager.ChangeStage(StageType.SongTransition, new InstantTransition());

            Assert.Equal(1, inputManager.ClearCount);
            Assert.Same(titleStage, inputManager.StageAtClear);
            Assert.Equal(1, songTransition.ActivateCount);
            Assert.Same(songTransition, manager.CurrentStage);
        }

        [Fact]
        public void ChangeStageToSongSelectWithoutHandoffMarker_ShouldNotClearPendingInput()
        {
            // Ordinary and other-stage SongSelect routes pass no payload: the
            // boundary clear must not run — the destination stage's own entry
            // clear remains responsible for those activations.
            var inputManager = new ClearRecordingInputManager();
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(inputManager);
            using var manager = new StageManager(game.Object);
            inputManager.PhaseProbe = () => manager.CurrentPhase;
            var songSelect = new TestStage(StageType.SongSelect);
            RegisterStage(manager, songSelect);

            manager.ChangeStage(StageType.SongSelect, new InstantTransition());

            Assert.Equal(0, inputManager.ClearCount);
            Assert.Equal(1, songSelect.ActivateWithPayloadCount);
            Assert.Null(songSelect.LastPayload);
        }

        [Fact]
        public void CompleteTransition_WhenPreviousDeactivateThrows_ShouldEvictStageAndComplete()
        {
            var failure = new InvalidOperationException("teardown");
            _titleStage.DeactivateException = failure;
            SetCurrentStage(_titleStage);

            _stageManager.ChangeStage(StageType.Config, new InstantTransition());

            Assert.False(_stageManager.IsTransitioning);
            Assert.Same(_configStage, _stageManager.CurrentStage);
            Assert.Equal(1, _titleStage.DeactivateCount);
            Assert.Equal(1, _titleStage.DisposeCount);
            Assert.False(GetStages(_stageManager).ContainsKey(StageType.Title));
            Assert.Equal(1, _configStage.ActivateCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_pendingPayload"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_currentTransition"));
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_previousStage"));
        }

        [Fact]
        public void Dispose_WhenCurrentDeactivateThrows_ShouldStillDisposeAllStages()
        {
            _titleStage.DeactivateException = new InvalidOperationException("teardown");
            _configStage.DisposeException = new InvalidOperationException("dispose");
            SetCurrentStage(_titleStage);

            _stageManager.Dispose();

            Assert.Equal(1, _titleStage.DeactivateCount);
            Assert.Equal(1, _titleStage.DisposeCount);
            Assert.Equal(1, _configStage.DisposeCount);
            Assert.Equal(1, _resultStage.DisposeCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_currentStage"));
            Assert.Empty(GetStages(_stageManager));
        }

        [Fact]
        public void Dispose_ShouldDeactivateCurrentStageAndDisposeCachedStages()
        {
            SetCurrentStage(_titleStage);

            _stageManager.Dispose();

            Assert.Equal(1, _titleStage.DeactivateCount);
            Assert.Equal(1, _titleStage.DisposeCount);
            Assert.Equal(1, _configStage.DisposeCount);
            Assert.Equal(1, _resultStage.DisposeCount);
            Assert.Null(ReflectionHelpers.GetPrivateField<object>(_stageManager, "_currentStage"));

            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(_stageManager, "_stages");
            Assert.NotNull(stages);
            Assert.Empty(stages!);
        }

        private void RegisterStage(TestStage stage)
        {
            stage.StageManager = _stageManager;
            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(_stageManager, "_stages");
            Assert.NotNull(stages);
            stages![stage.Type] = stage;
        }

        [Fact]
        public void GetOrCreateStage_DrumConfig_LazilyCreatesAndCachesDrumConfigStage()
        {
            // DrumConfigStage's constructor needs a ConfigManager on the game; GetOrCreateStage
            // only constructs (it does not Activate), so this exercises the switch arm without a
            // GraphicsDevice and without triggering stage activation.
            var game = ReflectionHelpers.CreateGame();
            ReflectionHelpers.SetProperty(game, nameof(BaseGame.ConfigManager), new ConfigManager());
            using var manager = new StageManager(game);

            var stage = (IStage)ReflectionHelpers.InvokePrivateMethod(manager, "GetOrCreateStage", StageType.DrumConfig)!;

            Assert.IsType<DrumConfigStage>(stage);
            Assert.Same(manager, stage.StageManager);

            // The created stage is cached: a second lookup returns the same instance.
            var stage2 = (IStage)ReflectionHelpers.InvokePrivateMethod(manager, "GetOrCreateStage", StageType.DrumConfig)!;
            Assert.Same(stage, stage2);
        }

        [Fact]
        public void GetOrCreateStage_WhenStartupCacheMiss_ShouldConstructWireAndCacheStage()
        {
            using var manager = new StageManager(ReflectionHelpers.CreateGame());

            var stage = (IStage)ReflectionHelpers.InvokePrivateMethod(
                manager,
                "GetOrCreateStage",
                StageType.Startup)!;

            var stages = GetStages(manager);
            Assert.Same(manager, stage.StageManager);
            Assert.Same(stage, stages[StageType.Startup]);
        }

        [Fact]
        public void ChangeStage_WhenTitleCacheMiss_ShouldConstructStageAndStartTransition()
        {
            using var manager = new StageManager(ReflectionHelpers.CreateGame());
            var startupStage = SetCurrentStage(manager, StageType.Startup);

            manager.ChangeStage(
                StageType.Title,
                new TestTransition(isComplete: false, fadeOutAlpha: 1.0f));

            Assert.Equal(1, startupStage.TransitionOutCount);
            Assert.True(manager.IsTransitioning);
            Assert.True(GetStages(manager).ContainsKey(StageType.Title));
        }

        [Fact]
        public void Update_WhenTitleTransitionRuns_ShouldUpdateTransitionEachFrame()
        {
            using var manager = new StageManager(ReflectionHelpers.CreateGame());
            SetCurrentStage(manager, StageType.Startup);
            var transition = new TestTransition(isComplete: false, fadeOutAlpha: 1.0f);

            manager.ChangeStage(StageType.Title, transition);
            manager.Update(0.25);
            manager.Update(0.50);

            Assert.Equal(2, transition.UpdateCount);
            Assert.True(manager.IsTransitioning);
        }

        [Fact]
        public void CompleteTransition_ShouldDeactivateStartupAndActivateTitle()
        {
            using var manager = new StageManager(ReflectionHelpers.CreateGame());
            var startupStage = SetCurrentStage(manager, StageType.Startup);
            var transition = new TestTransition(isComplete: false, fadeOutAlpha: 1.0f)
            {
                CompleteAfterUpdate = true
            };
            var titleStage = new TestStage(StageType.Title) { StageManager = manager };

            manager.ChangeStage(StageType.Title, transition);
            GetStages(manager)[StageType.Title] = titleStage;
            manager.Update(0.25);

            Assert.Equal(1, startupStage.DeactivateCount);
            Assert.Equal(1, titleStage.ActivateCount);
            Assert.Same(titleStage, manager.CurrentStage);
        }

        [Fact]
        public void ChangeStage_WhenInitialStartup_ShouldUseInstantTransition()
        {
            using var manager = new StageManager(ReflectionHelpers.CreateGame());
            var startupStage = new TestStage(StageType.Startup);
            RegisterStage(manager, startupStage);

            manager.ChangeStage(StageType.Startup);

            Assert.False(manager.IsTransitioning);
            Assert.Same(startupStage, manager.CurrentStage);
            Assert.Equal(1, startupStage.ActivateCount);
        }

        private void SetCurrentStage(TestStage stage)
        {
            stage.StageManager = _stageManager;
            stage.Activate();
            ReflectionHelpers.SetPrivateField(_stageManager, "_currentStage", stage);
        }

        private static TestStage SetCurrentStage(
            StageManager manager,
            StageType stageType)
        {
            var stage = new TestStage(stageType)
            {
                StageManager = manager
            };
            stage.Activate();
            GetStages(manager)[stageType] = stage;
            ReflectionHelpers.SetPrivateField(manager, "_currentStage", stage);
            return stage;
        }

        private static void RegisterStage(StageManager manager, TestStage stage)
        {
            stage.StageManager = manager;
            GetStages(manager)[stage.Type] = stage;
        }

        private static Dictionary<StageType, IStage> GetStages(StageManager manager)
        {
            var stages = ReflectionHelpers.GetPrivateField<Dictionary<StageType, IStage>>(
                manager,
                "_stages");
            Assert.NotNull(stages);
            return stages!;
        }

        /// <summary>
        /// Interface-level input fake that records each clear and the stage or
        /// phase observed at that moment, so tests can prove whether a clear ran
        /// inside StageManager's completion path or later from the activated stage.
        /// </summary>
        private sealed class ClearRecordingInputManager : FakeInputManager
        {
            public int ClearCount { get; private set; }
            public StagePhase? PhaseAtClear { get; private set; }
            public IStage? StageAtClear { get; private set; }
            public Func<StagePhase>? PhaseProbe { get; set; }
            public Func<IStage?>? CurrentStageProbe { get; set; }

            public override void ClearPendingCommands()
            {
                ClearCount++;
                PhaseAtClear = PhaseProbe?.Invoke();
                StageAtClear = CurrentStageProbe?.Invoke();
                base.ClearPendingCommands();
            }
        }

        private sealed class TestStage : IStage
        {
            public TestStage(StageType type)
            {
                Type = type;
            }

            public StageType Type { get; }
            public StagePhase CurrentPhase { get; private set; } = StagePhase.Inactive;
            public IStageManager StageManager { get; set; } = null!;
            public int ActivateCount { get; private set; }
            public int ActivateWithPayloadCount { get; private set; }
            public StageTransitionPayload? LastPayload { get; private set; }
            public int DeactivateCount { get; private set; }
            public int UpdateCount { get; private set; }
            public int DrawCount { get; private set; }
            public int TransitionInCount { get; private set; }
            public int TransitionOutCount { get; private set; }
            public int TransitionCompleteCount { get; private set; }
            public int DisposeCount { get; private set; }
            public Exception? DeactivateException { get; set; }
            public Exception? DisposeException { get; set; }

            public void Activate()
            {
                ActivateCount++;
                CurrentPhase = StagePhase.Normal;
            }

            public void Activate(StageTransitionPayload? payload)
            {
                ActivateWithPayloadCount++;
                LastPayload = payload;

                Activate();
            }

            public void Deactivate()
            {
                DeactivateCount++;
                if (DeactivateException != null)
                    throw DeactivateException;
                CurrentPhase = StagePhase.Inactive;
            }

            public void Update(double deltaTime)
            {
                UpdateCount++;
            }

            public void Draw(double deltaTime)
            {
                DrawCount++;
            }

            public void OnTransitionIn(IStageTransition transition)
            {
                TransitionInCount++;
                CurrentPhase = StagePhase.FadeIn;
            }

            public void OnTransitionOut(IStageTransition transition)
            {
                TransitionOutCount++;
                CurrentPhase = StagePhase.FadeOut;
            }

            public void OnTransitionComplete()
            {
                TransitionCompleteCount++;
                CurrentPhase = StagePhase.Normal;
            }

            public void Dispose()
            {
                DisposeCount++;
                if (DisposeException != null)
                    throw DisposeException;
            }
        }

        private sealed class TestTransition : IStageTransition
        {
            private readonly float _fadeOutAlpha;

            public TestTransition(bool isComplete, float fadeOutAlpha)
            {
                IsComplete = isComplete;
                _fadeOutAlpha = fadeOutAlpha;
            }

            public bool CompleteAfterUpdate { get; set; }
            public double Duration => 1.0;
            public double Progress { get; private set; }
            public bool IsComplete { get; private set; }
            public int StartCount { get; private set; }
            public int UpdateCount { get; private set; }

            public void Start()
            {
                StartCount++;
            }

            public void Update(double deltaTime)
            {
                UpdateCount++;
                Progress += deltaTime;
                if (CompleteAfterUpdate)
                {
                    IsComplete = true;
                }
            }

            public float GetFadeOutAlpha() => _fadeOutAlpha;

            public float GetFadeInAlpha() => 1.0f - _fadeOutAlpha;

            public void Reset()
            {
                Progress = 0;
                IsComplete = false;
            }
        }
    }
}
