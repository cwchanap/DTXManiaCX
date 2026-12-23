using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using static DTXMania.Test.Stage.SongSelectionStageTestFactory;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;
namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public class SongSelectionStageInputTests
    {
        #region ClampSelectionIndex

        [Fact]
        public void ClampSelectionIndex_PreviousAtEndOfMultiItemList_ShouldReturnLastIndex()
        {
            var node = new SongListNode { Title = "C" };
            var list = new List<SongListNode>
            {
                new SongListNode { Title = "A" },
                new SongListNode { Title = "B" },
                node
            };
            Assert.Equal(2, SongSelectionStage.ClampSelectionIndex(node, list));
        }

        [Fact]
        public void ClampSelectionIndex_SingleItemListWithMatch_ShouldReturn0()
        {
            var node = new SongListNode { Title = "Only" };
            var list = new List<SongListNode> { node };
            Assert.Equal(0, SongSelectionStage.ClampSelectionIndex(node, list));
        }

        [Fact]
        public void ClampSelectionIndex_SingleItemListWithoutMatch_ShouldReturn0()
        {
            var prev = new SongListNode { Title = "X" };
            var list = new List<SongListNode> { new SongListNode { Title = "Y" } };
            Assert.Equal(0, SongSelectionStage.ClampSelectionIndex(prev, list));
        }

        [Fact]
        public void ClampSelectionIndex_PreviousFoundAtMiddlePosition_ShouldReturnCorrectIndex()
        {
            var node = new SongListNode { Title = "Mid" };
            var list = new List<SongListNode>
            {
                new SongListNode { Title = "A" },
                new SongListNode { Title = "B" },
                node,
                new SongListNode { Title = "D" },
                new SongListNode { Title = "E" }
            };
            Assert.Equal(2, SongSelectionStage.ClampSelectionIndex(node, list));
        }

        [Fact]
        public void ClampSelectionIndex_DuplicateReferences_ShouldReturnFirstOccurrence()
        {
            var node = new SongListNode { Title = "Dup" };
            var list = new List<SongListNode>
            {
                node,
                new SongListNode { Title = "Other" },
                node
            };
            Assert.Equal(0, SongSelectionStage.ClampSelectionIndex(node, list));
        }


        [Fact]
        public void ActivateCommand_WhenItDeactivatesStage_ShouldDiscardRemainingBatch()
        {
            var input = new DTXMania.Test.Helpers.FakeInputManager();
            var config = new Mock<IConfigManager>();
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(input);
            game.Setup(g => g.ConfigManager).Returns(config.Object);
            game.Setup(g => g.CanPerformStageTransition()).Returns(true);
            var stage = new SongSelectionStage(game.Object);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            var selectedSong = CreateScoreNode("Queued transition");
            SetPrivateField(stage, "_selectedSong", selectedSong);
            SetPrivateField(stage, "_configManager", config.Object);
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            stageManager
                .Setup(m => m.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()))
                .Callback(() => stage.Deactivate());
            input.QueueCommand(InputCommandType.Activate);
            input.QueueCommand(InputCommandType.IncreaseScrollSpeed);

            InvokePrivateMethod(stage, "ProcessInputCommands");

            stageManager.Verify(
                m => m.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
            config.Verify(c => c.AdjustScrollSpeed(It.IsAny<int>()), Times.Never);
        }

        #endregion

        #region SummarizeFilter

        [Fact]
        public void SummarizeFilter_WithPlayedStatusUnplayed_ShouldContainUnplayed()
        {
            var c = SongFilterCriteria.Default with { PlayedStatus = PlayedStatus.Unplayed };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains("Unplayed", result);
        }

        [Fact]
        public void SummarizeFilter_WithPlayedStatusPlayed_ShouldContainPlayed()
        {
            var c = SongFilterCriteria.Default with { PlayedStatus = PlayedStatus.Played };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains("Played", result);
        }

        [Fact]
        public void SummarizeFilter_WithPlayedStatusOnly_ShouldStartWithFiltered()
        {
            var c = SongFilterCriteria.Default with { PlayedStatus = PlayedStatus.Cleared };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.StartsWith("Filtered:", result);
            Assert.Contains("Cleared", result);
        }

        [Fact]
        public void SummarizeFilter_WithSortDescendingOnly_ShouldStartWithFiltered()
        {
            var c = SongFilterCriteria.Default with { SortDescending = true };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.StartsWith("Filtered:", result);
            Assert.Contains("Titlev", result);
        }

        [Fact]
        public void SummarizeFilter_WithSortByArtistDescending_ShouldContainArtistv()
        {
            var c = SongFilterCriteria.Default with { SortBy = SongSortCriteria.Artist, SortDescending = true };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains("Artistv", result);
        }

        [Fact]
        public void SummarizeFilter_WithSortByGenreDescending_ShouldContainGenrev()
        {
            var c = SongFilterCriteria.Default with { SortBy = SongSortCriteria.Genre, SortDescending = true };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains("Genrev", result);
        }

        [Fact]
        public void SummarizeFilter_WithSortByLevelAscending_ShouldContainLevelUpArrow()
        {
            var c = SongFilterCriteria.Default with { SortBy = SongSortCriteria.Level, SortDescending = false };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains("Level^", result);
        }

        [Fact]
        public void SummarizeFilter_WithCombinedAllFields_ShouldContainAllParts()
        {
            var c = SongFilterCriteria.Default with
            {
                SearchQuery = "mega",
                MinLevel = 40,
                MaxLevel = 80,
                PlayedStatus = PlayedStatus.Unplayed,
                SortBy = SongSortCriteria.Artist,
                SortDescending = true
            };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.StartsWith("Filtered:", result);
            Assert.Contains("\"mega\"", result);
            Assert.Contains("Lv 40-80", result);
            Assert.Contains("Unplayed", result);
            Assert.Contains("Artistv", result);
        }

        [Fact]
        public void SummarizeFilter_WithSearchAndSortOnly_ShouldContainBothParts()
        {
            var c = SongFilterCriteria.Default with
            {
                SearchQuery = "test",
                SortBy = SongSortCriteria.Genre
            };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains("\"test\"", result);
            Assert.Contains("Genre^", result);
            Assert.DoesNotContain("Lv", result);
        }

        [Fact]
        public void SummarizeFilter_WithLevelAndSortOnly_ShouldContainLevelAndSort()
        {
            var c = SongFilterCriteria.Default with
            {
                MaxLevel = 50,
                SortBy = SongSortCriteria.Level,
                SortDescending = true
            };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains("Lv <=50", result);
            Assert.Contains("Levelv", result);
            Assert.DoesNotContain("\"", result);
        }

        [Fact]
        public void SummarizeFilter_WithPartsJoinedByPipe_ShouldUsePipeSeparator()
        {
            var c = SongFilterCriteria.Default with
            {
                SearchQuery = "x",
                MinLevel = 10
            };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.Contains(" | ", result);
        }

        [Fact]
        public void SummarizeFilter_WithSortByTitleAscending_ShouldOmitSortFromResult()
        {
            var c = SongFilterCriteria.Default with
            {
                SearchQuery = "y",
                SortBy = SongSortCriteria.Title,
                SortDescending = false
            };
            var result = SongSelectionStage.SummarizeFilter(c);
            Assert.DoesNotContain("Title", result);
        }

        #endregion

        [Fact]
        public void HandleInput_WhenModalOpen_ShouldProcessModalKeysInsteadOfStageCommands()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var inputManager = new ModalOpenInputManager();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "HandleInput");

            Assert.True(modal.IsOpen);
            Assert.Equal("A", display.SelectedSong!.Title);
        }

        [Fact]
        public void ProcessModalKeys_PadCommandsDriveModalFromSearchBox()
        {
            var stage = CreateStage();
            using var input = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            modal.Open(SongFilterCriteria.Default);
            SetPrivateField(stage, "_inputManager", input);
            SetPrivateField(stage, "_searchFilterModal", modal);

            // Low tom = down moves off the SearchBox even though keys are suppressed there.
            input.PadCommandResolver = _ => InputCommandType.MoveDown;
            input.KeyBindings.BindButton("MIDI.45", 6);
            Assert.True(input.InjectButton("MIDI.45", isPressed: true));
            input.Update(0.016);
            InvokePrivateMethod(stage, "ProcessModalKeys", modal);
            Assert.Equal(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);

            // Cymbal = enter on a value field steps the value instead of applying.
            modal.FocusNext(); // MaxLevel
            modal.FocusNext(); // PlayedStatus
            modal.FocusNext(); // SortBy
            var sortBefore = modal.CurrentDraft.SortBy;
            input.ClearPendingCommands();
            input.PadCommandResolver = _ => InputCommandType.Activate;
            input.KeyBindings.BindButton("MIDI.51", 8);
            Assert.True(input.InjectButton("MIDI.51", isPressed: true));
            input.Update(0.016);
            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            Assert.True(modal.IsOpen);
            Assert.NotEqual(sortBefore, modal.CurrentDraft.SortBy);
        }

        [Fact]
        public void DetectOpenSearchKey_WhenBackspacePressed_ShouldOpenModal()
        {
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            var inputManager = new BackspaceDetectInputManager();

            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "DetectOpenSearchKey");

            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void DetectOpenSearchKey_WhenNoBackspace_ShouldNotOpenModal()
        {
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            var inputManager = new NoKeyPressInputManager();

            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "DetectOpenSearchKey");

            Assert.False(modal.IsOpen);
        }

        [Fact]
        public void ExecuteInputCommand_WhenFilterActiveAndBackPressed_ShouldClearFilter()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var filteredView = new List<FilteredSongResult> { new(CreateScoreNode("S"), "folder") };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filteredView", filteredView);
            SetPrivateField(stage, "_filterCriteria",
                new SongFilterCriteria("active", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            Assert.Null(GetPrivateField<IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            var criteria = GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria");
            Assert.True(criteria.IsEmpty);
        }

        [Fact]
        public void OpenSearchFilterModal_ShouldSetModalIsOpen()
        {
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("S") });

            InvokePrivateMethod(stage, "OpenSearchFilterModal");

            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void OnFilterApplied_WhenLevelRangeSwapped_ShouldNormalize()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, display: display, breadcrumb: breadcrumb);
            var criteria = new SongFilterCriteria("test", 80, 20, PlayedStatus.All, SongSortCriteria.Title, false);

            InvokePrivateMethod(stage, "OnFilterApplied", stage, criteria);

            var applied = GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria");
            Assert.Equal(20, applied.MinLevel);
            Assert.Equal(80, applied.MaxLevel);
        }

        [Fact]
        public void OnFilterApplied_WhenLevelRangeNormal_ShouldNotSwap()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, display: display, breadcrumb: breadcrumb);
            var criteria = new SongFilterCriteria("", 10, 50, PlayedStatus.All, SongSortCriteria.Title, false);

            InvokePrivateMethod(stage, "OnFilterApplied", stage, criteria);

            var applied = GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria");
            Assert.Equal(10, applied.MinLevel);
            Assert.Equal(50, applied.MaxLevel);
        }

        [Fact]
        public void OnFilterReset_ShouldClearFilterCriteria()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filterCriteria",
                new SongFilterCriteria("hello", null, null, PlayedStatus.All, SongSortCriteria.Title, false));
            SetPrivateField(stage, "_filteredView", new List<FilteredSongResult>());
            SetPrivateField(stage, "_showEmptyFilterMessage", true);

            InvokePrivateMethod(stage, "OnFilterReset", stage, EventArgs.Empty);

            Assert.True(GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria").IsEmpty);
            Assert.Null(GetPrivateField<IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            Assert.False(GetPrivateField<bool>(stage, "_showEmptyFilterMessage"));
        }

        [Fact]
        public void OnFilterCancelled_ShouldClearInputCommandsAndPreserveFilter()
        {
            var stage = CreateStage();
            var criteria = new SongFilterCriteria("preserved", null, null, PlayedStatus.All, SongSortCriteria.Title, false);
            SetPrivateField(stage, "_filterCriteria", criteria);

            InvokePrivateMethod(stage, "OnFilterCancelled", stage, EventArgs.Empty);

            var applied = GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria");
            Assert.Equal("preserved", applied.SearchQuery);
        }

        [Fact]
        public void RebuildFilteredView_WhenFilterEmpty_ShouldClearView()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_filterCriteria", SongFilterCriteria.Default);
            SetPrivateField(stage, "_filteredView", new List<FilteredSongResult>());

            InvokePrivateMethod(stage, "RebuildFilteredView");

            Assert.Null(GetPrivateField<IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            Assert.False(GetPrivateField<bool>(stage, "_showEmptyFilterMessage"));
        }

        [Theory]
        [InlineData(100, 75)]   // speed changed: the played-status filter is rebuilt for 0.75x
        [InlineData(75, null)]  // unchanged: the filter is left alone
        public void OnQuickSettingsClosed_RebuildsFilterOnlyWhenPlaySpeedChanged(int speedAtOpen, int? expectedFilterSpeed)
        {
            var stage = CreateStage();
            var filterService = new PassthroughFilterService();
            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(manager => manager.Config).Returns(new ConfigData { PlaySpeedPercent = 75 });
            AttachCoreUi(stage);
            SetPrivateField(stage, "_filterCriteria",
                new SongFilterCriteria(null, null, null, PlayedStatus.Played, SongSortCriteria.Title, false));
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("TestSong") });
            SetPrivateField(stage, "_filterService", filterService);
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_quickSettingsPlaySpeedAtOpen", speedAtOpen);

            InvokePrivateMethod(stage, "OnQuickSettingsClosed", null!, EventArgs.Empty);

            Assert.Equal(expectedFilterSpeed, filterService.PlaySpeedPercent);
        }

        [Fact]
        public void RebuildFilteredView_WhenFilterHasCriteria_ShouldApplyFilter()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("TestSong");
            var filterService = new PassthroughFilterService();
            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(manager => manager.Config).Returns(
                new ConfigData { PlaySpeedPercent = 75 });
            SetPrivateField(stage, "_filterCriteria",
                new SongFilterCriteria("TestSong", null, null, PlayedStatus.All, SongSortCriteria.Title, false));
            SetPrivateField(stage, "_filteredView", null);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { song });
            SetPrivateField(stage, "_filterService", filterService);
            SetPrivateField(stage, "_configManager", configManager.Object);

            InvokePrivateMethod(stage, "RebuildFilteredView");

            Assert.NotNull(GetPrivateField<IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            Assert.Equal(75, filterService.PlaySpeedPercent);
        }

        [Fact]
        public void PopulateRecentPlaysList_WithLatestVariantSpeed_ShouldLabelVisibleRow()
        {
            // A real row loaded through the constructor loader seam: the display
            // assignment is only meaningfully wired when it projects a non-empty owner
            // cache. The speed label itself is the tabs owner's (covered by
            // SongSelectionTabsTests); this keeps the Recent-tab display assignment wired
            // through public API only — no owner-field reflection.
            var row = CreateScoreNode("Recent Song");
            row.RecentPlaySpeedPercent = 75;
            var (stage, tabs) = CreateStageWithTabs(
                loadRecentPlaysAsync: () => Task.FromResult(new List<SongListNode> { row }));
            var display = new SongListDisplay();
            AttachCoreUi(stage, display: display);
            var scope = stage.InstallTestBackgroundScope();
            tabs.SwitchToTab(SongSelectionTab.RecentPlays);

            Assert.True(
                SpinWait.SpinUntil(
                    () =>
                    {
                        scope.Drain();
                        return tabs.RecentPlayNodes != null;
                    },
                    TimeSpan.FromSeconds(5)),
                "the Recent-plays load was never applied on the update thread");

            InvokePrivateMethod(stage, "PopulateRecentPlaysList");

            var visible = Assert.Single(display.CurrentList);
            Assert.Same(row, visible);
            Assert.Equal("Recent Song [0.75x]", visible.Title);
        }

        private static void AttachCoreUi(
            SongSelectionStage stage,
            SongListDisplay? display = null,
            SongStatusPanel? statusPanel = null,
            PreviewImagePanel? previewPanel = null,
            UILabel? breadcrumb = null)
        {
            SetPrivateField(stage, "_songListDisplay", display ?? new SongListDisplay());
            SetPrivateField(stage, "_statusPanel", statusPanel ?? new SongStatusPanel());
            SetPrivateField(stage, "_previewImagePanel", previewPanel ?? new PreviewImagePanel());
            SetPrivateField(stage, "_breadcrumbLabel", breadcrumb ?? new UILabel());
        }

        private static SongSelectionStage CreateStage(BaseGame? game = null)
        {
            game ??= CreateGame();
            // HPA-801: the stage resolves the game-owned library lazily; tests
            // get a throwaway library over a never-initialized temp database.
            SetPrivateField(game, "_songLibrary", new SongLibrary(new SongDatabase(Path.Combine(
                Path.GetTempPath(), $"songselect_input_{Guid.NewGuid():N}.db"))));
            SongSelectionStageTestFactory.EnsureSharedInputManager(game);
            return new SongSelectionStage(game);
        }

        private static SongListNode CreateScoreNode(
            string title,
            SongScore[]? scores = null,
            int? songId = null)
        {
            var chart = new SongChart
            {
                FilePath = Path.Combine(AppContext.BaseDirectory, "TestResults", "input-coverage", $"{Guid.NewGuid():N}.dtx"),
                HasDrumChart = true,
                DrumLevel = 35
            };

            var song = new SongEntity
            {
                Title = title,
                Artist = "Test Artist",
                Charts = [chart]
            };
            chart.Song = song;

            return new SongListNode
            {
                Type = NodeType.Score,
                Title = title,
                Scores = scores ?? CreateScores(0),
                DatabaseSong = song,
                DatabaseChart = chart,
                DatabaseSongId = songId
            };
        }

        private static SongScore[] CreateScores(params int[] difficulties)
        {
            var scores = new SongScore[5];
            foreach (var difficulty in difficulties)
            {
                scores[difficulty] = new SongScore
                {
                    DifficultyLevel = difficulty,
                    DifficultyLabel = $"Level {difficulty}"
                };
            }

            return scores;
        }

        private sealed class ModalOpenInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            public override bool IsCommandPressed(InputCommandType command) => false;
        }

        private sealed class BackspaceDetectInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            private bool _consumed;
            public override bool IsKeyPressed(int keyCode)
            {
                if (keyCode == (int)Microsoft.Xna.Framework.Input.Keys.Back && !_consumed)
                {
                    _consumed = true;
                    return true;
                }
                return false;
            }
        }

        private sealed class NoKeyPressInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            public override bool IsKeyPressed(int keyCode) => false;
        }

        // HPA-1165: corner-tab clicks are suppressed while Quick Settings covers the stage.
        [Fact]
        public void HandleInput_WhileQuickSettingsIsOpen_ShouldNotSwitchTabOnIconClick()
        {
            var mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: false);
            var (stage, tabs) = CreateStageWithTabs(mouseStateProvider: () => mouseState);
            SetPrivateField(stage, "_inputManager", new DTXMania.Test.Helpers.FakeInputManager());
            SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
            var popup = new QuickSettingsPopup();
            popup.Open(Array.Empty<IConfigItem>());
            SetPrivateField(stage, "_quickSettingsPopup", popup);

            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
        }

        // HPA-1165 review: the seeding must run through the REAL Activate (which calls
        // SeedMouseState at its end), not a reflected direct call — otherwise removing
        // the activation call would still pass.
        [Fact]
        public void Activate_WhenButtonAlreadyHeld_ShouldNotSwitchUntilTheNextFreshPress()
        {
            var mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: true);
            var dbPath = Path.Combine(
                Path.GetTempPath(), $"songselect_input_{Guid.NewGuid():N}.db");
            DTXMania.Test.Helpers.TestTempArtifactTracker.RegisterFile(dbPath);
            using var library = new SongLibrary(new SongDatabase(dbPath));
            var inputManager = new DTXMania.Test.Helpers.FakeInputManager();
            var configManager = new Mock<IConfigManager>();
            configManager.SetupGet(c => c.Config).Returns(new ConfigData());
            var resourceManager = new Mock<IResourceManager>();
            var game = new Mock<IStageGame>();
            game.Setup(g => g.InputManager).Returns(inputManager);
            game.Setup(g => g.ConfigManager).Returns(configManager.Object);
            game.Setup(g => g.ResourceManager).Returns(resourceManager.Object);
            game.Setup(g => g.SongLibrary).Returns(library);
            game.Setup(g => g.LoggerFactory).Returns(
                Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
            game.Setup(g => g.MapMouseToVirtual(It.IsAny<Point>())).Returns<Point>(p => p);
            var stage = new HeadlessActivateSongSelectionStage(game.Object, () => mouseState);
            SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            try
            {
                // Activation seeds the previous state from the provider (button held), so
                // the first update sees no press edge. InitializeUI re-derives the corner
                // tabs (the mock manager loads no skin art), so the control under test and
                // the cursor sound are installed after activation, before any update.
                stage.Activate();
                SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
                var cursorSound = new Mock<ISound>();
                SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

                mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: true);
                InvokePrivateMethod(stage, "HandleInput");

                var telemetry = new DTXMania.Game.Lib.GameTelemetrySnapshot();
                stage.PopulateTelemetry(telemetry);
                Assert.Equal(SongSelectionTab.AllSongs.ToString(), telemetry.SongSelectTab);
                cursorSound.Verify(
                    x => x.Play(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Audio.NavigationSoundVolume),
                    Times.Never);

                // A fresh press after the release still switches: the seed suppressed only
                // the stale held button, not the route.
                mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: false);
                InvokePrivateMethod(stage, "HandleInput");
                mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: true);
                InvokePrivateMethod(stage, "HandleInput");

                telemetry = new DTXMania.Game.Lib.GameTelemetrySnapshot();
                stage.PopulateTelemetry(telemetry);
                Assert.Equal(SongSelectionTab.RecentPlays.ToString(), telemetry.SongSelectTab);
                cursorSound.Verify(
                    x => x.Play(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Audio.NavigationSoundVolume),
                    Times.Once);
            }
            finally
            {
                stage.Deactivate();
            }
        }

        /// <summary>
        /// Real <see cref="SongSelectionStage"/> for headless activation: only the
        /// already-virtual graphics/render-target initialization is a no-op, mirroring
        /// SongSelectInputHandoffTests' probe stage.
        /// </summary>
        private sealed class HeadlessActivateSongSelectionStage : SongSelectionStage
        {
            public HeadlessActivateSongSelectionStage(
                IStageGame game,
                Func<Microsoft.Xna.Framework.Input.MouseState>? mouseStateProvider)
                : base(game, createPreviewInstance: null, mouseStateProvider: mouseStateProvider)
            {
            }

            protected override void InitializeGraphicsResources()
            {
                // Headless: skip SpriteBatch/texture creation.
            }

            protected override void InitializeStageRenderTargets()
            {
                // Headless: no GraphicsDevice/RenderTargetManager.
            }
        }

        // HPA-1165: with a window size other than 1280x720 a REAL click is mapped
        // through IStageGame.MapMouseToVirtual before corner-tab hit-testing.
        [Fact]
        public void HandleInput_RealClickOnLargerWindow_ShouldMapThroughMapMouseToVirtual()
        {
            var windowClick = new Point(2400, 150);
            var game = new Mock<IStageGame>();
            game.Setup(g => g.MapMouseToVirtual(windowClick)).Returns(new Point(936, 40));
            var mouseState = DTXMania.Test.Helpers.TestMouseStates.At(2400, 150, pressed: true);
            var stage = new SongSelectionStage(game.Object, null, mouseStateProvider: () => mouseState);
            SetPrivateField(stage, "_inputManager", new DTXMania.Test.Helpers.FakeInputManager());
            SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
            var cursorSound = new Mock<ISound>();
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            InvokePrivateMethod(stage, "HandleInput");

            game.Verify(g => g.MapMouseToVirtual(windowClick), Times.Once);
            var telemetry = new DTXMania.Game.Lib.GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);
            Assert.Equal(SongSelectionTab.RecentPlays.ToString(), telemetry.SongSelectTab);
            cursorSound.Verify(
                x => x.Play(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Audio.NavigationSoundVolume),
                Times.Once);
        }

        // HPA-1165: an INJECTED click arrives already in 1280x720 space and must NOT
        // be mapped — here mapping would return null (letterbox) and eat the click.
        [Fact]
        public void HandleInput_InjectedClickOnLargerWindow_ShouldNotBeMapped()
        {
            var game = new Mock<IStageGame>();
            game.Setup(g => g.MapMouseToVirtual(It.IsAny<Point>())).Returns((Point?)null);
            var inputManager = new DTXMania.Test.Helpers.FakeInputManager();
            inputManager.InjectMouseClick(936, 40);
            inputManager.Update(); // deliver this update's injected click
            var stage = new SongSelectionStage(
                game.Object, null,
                mouseStateProvider: () => DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: false));
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
            var cursorSound = new Mock<ISound>();
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            InvokePrivateMethod(stage, "HandleInput");

            game.Verify(g => g.MapMouseToVirtual(It.IsAny<Point>()), Times.Never);
            var telemetry = new DTXMania.Game.Lib.GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);
            Assert.Equal(SongSelectionTab.RecentPlays.ToString(), telemetry.SongSelectTab);
            cursorSound.Verify(
                x => x.Play(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Audio.NavigationSoundVolume),
                Times.Once);
        }

        // HPA-1165: corner-tab control loaded the way InitializeUI loads it.
        // Moq requires a void delegate with parameter types matching the set-up method
        // (the out slot is assigned inside the callback; the return comes from Returns).
        private delegate void TryLoadTextureOut(string path, out ITexture texture);

        private static DTXMania.Game.Lib.Stage.SongSelection.SongSelectionCornerTabs CreateLoadedCornerTabs()
        {
            var resources = new Mock<IResourceManager>();
            foreach (var path in new[]
            {
                TexturePath.SongListTabAll,
                TexturePath.SongListTabRecent,
                TexturePath.SongListTabBookmarks,
                TexturePath.SongListTabCursor,
            })
            {
                var texture = new Mock<ITexture>();
                texture.SetupGet(t => t.Width).Returns(72);
                texture.SetupGet(t => t.Height).Returns(63);
                ITexture textureObject = texture.Object;
                resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                    .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
                    {
                        outTexture = textureObject;
                    }))
                    .Returns(true);
            }

            return DTXMania.Game.Lib.Stage.SongSelection.SongSelectionCornerTabs.TryLoad(
                resources.Object, hasListHeader: true)!;
        }

        private sealed class PassthroughFilterService : ISongListFilterService
        {
            public int? PlaySpeedPercent { get; private set; }

            public IReadOnlyList<FilteredSongResult> Apply(
                IEnumerable<SongListNode> roots,
                SongFilterCriteria criteria)
            {
                return roots.Select(n => new FilteredSongResult(n, "")).ToList();
            }

            public IReadOnlyList<FilteredSongResult> Apply(
                IEnumerable<SongListNode> roots,
                SongFilterCriteria criteria,
                int playSpeedPercent)
            {
                PlaySpeedPercent = playSpeedPercent;
                return Apply(roots, criteria);
            }
        }
    }
}
