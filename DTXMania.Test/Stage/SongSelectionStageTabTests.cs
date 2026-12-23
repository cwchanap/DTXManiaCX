using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using static DTXMania.Test.Stage.SongSelectionStageTestFactory;

namespace DTXMania.Test.Stage
{
    // HPA-802 task 3: tab caches, flat-tab loads and the empty/error flags moved into
    // SongSelectionTabs (covered by SongSelectionTabsTests with constructor fixtures).
    // These stage tests keep the stage-owned wiring: input/overlay policy drives
    // SwitchToTab, and the stage projects the tabs owner's rows onto SongListDisplay.
    // No owner-private-field access: tab state is asserted through the owner's public
    // API reached like the intake tests reach _intake.
    [Trait("Category", "Unit")]
    public class SongSelectionStageTabTests
    {
        private static SongListNode ScoreNode(string title) => new SongListNode
        {
            Type = NodeType.Score,
            Title = title
        };

        private static SongListNode BookmarkedScoreNode(string title, int songId, string directoryPath) => new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DirectoryPath = directoryPath,
            DatabaseSongId = songId,
            DatabaseSong = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Id = songId,
                Title = title,
                IsBookmarked = true
            }
        };

        // Tests that need the tabs owner build the stage through the constructor factory
        // seam and KEEP the instance — no owner-field reflection (HPA-802 review).

        [Fact]
        public void RefreshSongListForActiveTab_OnAllSongsTab_UsesBrowseList()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { ScoreNode("A1") });
            // Ensure no filter view is active so PopulateSongList() path runs.
            SetPrivateField(stage, "_filteredView", null);

            InvokePrivateMethod(stage, "RefreshSongListForActiveTab");

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
            Assert.Equal(2, display.CurrentList.Count);
            Assert.Equal("A1", display.CurrentList[0].Title);
            Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
        }

        [Fact]
        public void RefreshSongListForActiveTab_OnFlatTab_SuppressesGenericEmptyListMessage()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            InvokePrivateMethod(stage, "RefreshSongListForActiveTab");

            Assert.False(display.ShowEmptyListMessage);

            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.AllSongs);
            InvokePrivateMethod(stage, "RefreshSongListForActiveTab");

            Assert.True(display.ShowEmptyListMessage);
        }

        // HPA-1165: telemetry must name the active tab so automation can wait on it.

        [Fact]
        public void PopulateTelemetry_OnAllSongsTab_ShouldPublishTabName()
        {
            var (stage, _) = CreateStageWithTabs();

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Equal(SongSelectionTab.AllSongs.ToString(), telemetry.SongSelectTab);
        }

        [Fact]
        public void PopulateTelemetry_OnRecentPlaysTab_ShouldPublishTabName()
        {
            var (stage, _) = CreateStageWithTabs();
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Equal(SongSelectionTab.RecentPlays.ToString(), telemetry.SongSelectTab);
        }

        [Fact]
        public void PopulateTelemetry_OnBookmarksTab_ShouldPublishTabName()
        {
            var (stage, _) = CreateStageWithTabs();
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);

            var telemetry = new GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);

            Assert.Equal(SongSelectionTab.Bookmarks.ToString(), telemetry.SongSelectTab);
        }

        [Fact]
        public void SwitchToNextTab_TogglesActiveTabAndRequestsRepopulate()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            InvokePrivateMethod(stage, "SwitchToNextTab");

            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
            Assert.True(tabs.TabListNeedsRefresh);
        }

        [Fact]
        public void SwitchToNextTab_FromRecent_GoesToBookmarks()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);

            InvokePrivateMethod(stage, "SwitchToNextTab");

            Assert.Equal(SongSelectionTab.Bookmarks, tabs.ActiveTab);
            Assert.True(tabs.TabListNeedsRefresh);
        }

        [Fact]
        public void OpenSearchFilterModal_OnRecentTab_DoesNotOpen()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);

            // No modal is attached; method must early-return without throwing.
            InvokePrivateMethod(stage, "OpenSearchFilterModal");

            // Confirm the tab is unchanged (method early-returned).
            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
        }

        [Fact]
        public void HandlePadLaneHit_OnFloorTom_SwitchesTab()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            InvokePrivateMethod(stage, "HandlePadLaneHit", 7); // Floor Tom (FT)

            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
        }

        [Fact]
        public void HandlePadLaneHit_OnLowTom_DoesNotSwitchTab()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            InvokePrivateMethod(stage, "HandlePadLaneHit", 6); // Low Tom (LT) is now "down"

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
        }

        [Fact]
        public void DetectTabSwitchKey_WhenTabPressed_SwitchesToNextTab()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            SetPrivateField(stage, "_inputManager", new TabKeyDetectInputManager());

            InvokePrivateMethod(stage, "DetectTabSwitchKey");

            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
        }

        [Fact]
        public void DetectTabSwitchKey_WhenTabNotPressed_KeepsCurrentTab()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            SetPrivateField(stage, "_inputManager", new NoKeyPressInputManager());

            InvokePrivateMethod(stage, "DetectTabSwitchKey");

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
        }

        [Fact]
        public void DetectTabSwitchKey_WhenInputManagerNull_DoesNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_inputManager", null);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "DetectTabSwitchKey"));
            Assert.Null(ex);
        }

        [Fact]
        public void HandlePadLaneHit_OnFloorTomTwice_OpensSearchOnAllSongs()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            SetPrivateField(stage, "_searchFilterModal", modal);

            SetPrivateField(stage, "_elapsedTime", 1.0);
            InvokePrivateMethod(stage, "HandlePadLaneHit", 7);
            Assert.Equal(SongSelectionTab.Bookmarks, tabs.ActiveTab);
            Assert.False(modal.IsOpen);

            SetPrivateField(stage, "_elapsedTime", 1.3);
            InvokePrivateMethod(stage, "HandlePadLaneHit", 7);

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void HandlePadLaneHit_OnFloorTomTwiceEndingOnAllSongs_OpensSearchInPlace()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);
            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            SetPrivateField(stage, "_searchFilterModal", modal);

            SetPrivateField(stage, "_elapsedTime", 1.0);
            InvokePrivateMethod(stage, "HandlePadLaneHit", 7); // wraps to All Songs
            SetPrivateField(stage, "_elapsedTime", 1.2);
            InvokePrivateMethod(stage, "HandlePadLaneHit", 7);

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void OnPadLaneHit_WhenModalOpen_DoesNotSwitchTab()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            SetPrivateField(stage, "_searchFilterModal", modal);

            var args = new LaneHitEventArgs(7, new DTXMania.Game.Lib.Input.ButtonState("MIDI.43", true));
            InvokePrivateMethod(stage, "OnPadLaneHit", stage, args);

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
        }

        [Fact]
        public void OnPadLaneHit_WhenModalClosed_SwitchesTabOnFloorTom()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            var args = new LaneHitEventArgs(7, new DTXMania.Game.Lib.Input.ButtonState("MIDI.43", true));
            InvokePrivateMethod(stage, "OnPadLaneHit", stage, args);

            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
        }

        [Fact]
        public void OnPadLaneHit_FromKeyboardDrumKey_DoesNotSwitchTab()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);

            var args = new LaneHitEventArgs(7, new DTXMania.Game.Lib.Input.ButtonState("Key.F", true));
            InvokePrivateMethod(stage, "OnPadLaneHit", stage, args);

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
        }

        [Fact]
        public void OnPadLaneHit_OnPadRelease_ShouldDoNothing()
        {
            var (stage, tabs) = CreateStageWithTabs();
            AttachCoreUi(stage);

            var release = new LaneHitEventArgs(7, new DTXMania.Game.Lib.Input.ButtonState("MIDI.43", false));
            InvokePrivateMethod(stage, "OnPadLaneHit", stage, release);

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
        }

        [Fact]
        public void OnUpdate_WhenTabListNeedsRefresh_ResetsFlagAndPopulatesList()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            // No background scope is installed, so the tab switch itself cannot start a
            // load; the refresh request below stands in for a queued completion.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            tabs.RequestAsyncTabListRefresh();
            SetPrivateField(stage, "_uiManager", null); // Avoid NRE in _uiManager.Update
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            InvokePrivateMethod(stage, "OnUpdate", 0.016);

            // The owner projects an empty list and the consumption clears the flag exactly
            // once. No Recent load completed (there is no scope in this synthetic setup), so
            // the empty-results message stays hidden rather than masquerading as a successful load.
            Assert.False(tabs.TabListNeedsRefresh);
            Assert.Empty(display.CurrentList);
            Assert.False(tabs.ShowEmptyRecentMessage);
        }

        [Fact]
        public void OnUpdate_WhenTabListDoesNotNeedRefresh_LeavesDisplayUntouched()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay
            {
                CurrentList = new List<SongListNode> { ScoreNode("Existing") }
            };
            AttachCoreUi(stage, display);
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            tabs.RequestAsyncTabListRefresh();
            var consumed = tabs.BeginTabListRefreshConsumption();
            tabs.CompleteTabListRefreshConsumption(consumed); // consumed with no racing request
            SetPrivateField(stage, "_uiManager", null);

            InvokePrivateMethod(stage, "OnUpdate", 0.016);

            // The refresh flag stays false and the display is untouched.
            Assert.False(tabs.TabListNeedsRefresh);
            Assert.Single(display.CurrentList);
            Assert.Equal("Existing", display.CurrentList[0].Title);
        }

        // Regression guard for the stale-refresh-flag bug: Activate must clear any
        // pending refresh left over from a prior activation so the first OnUpdate
        // doesn't repopulate the All Songs list and reset the user's selection.
        [Fact]
        public void StaleTabListNeedsRefresh_OnReactivation_DoesNotResetAllSongsSelection()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay
            {
                CurrentList = new List<SongListNode> { ScoreNode("A1"), ScoreNode("A2"), ScoreNode("A3") }
            };
            AttachCoreUi(stage, display);
            // Simulate prior session: user was on All Songs, then tab-switched (which
            // flags a refresh), then backed out before OnUpdate.
            display.SelectedIndex = 2;
            InvokePrivateMethod(stage, "SwitchToNextTab");
            Assert.True(tabs.TabListNeedsRefresh);

            // Simulate re-Activate: the owner resets tab state (tab back to AllSongs,
            // refresh protocol cleared) without touching the durable write state.
            tabs.ResetForActivation();
            SetPrivateField(stage, "_uiManager", null);

            // Re-attach the display list that the prior session had at index 2.
            display.CurrentList = new List<SongListNode> { ScoreNode("A1"), ScoreNode("A2"), ScoreNode("A3") };
            display.SelectedIndex = 2;

            InvokePrivateMethod(stage, "OnUpdate", 0.016);

            // Without the reset, the pending refresh would have repopulated the list
            // and reset the user's selection. With it, the selection is preserved.
            Assert.False(tabs.TabListNeedsRefresh);
            Assert.Equal(2, display.SelectedIndex);
        }

        // Regression guard for the cache-warming bug: a recent-plays completion must not
        // flag a refresh when the active tab is All Songs, otherwise the user's position
        // in the All Songs list gets reset to index 0 once the background load completes.
        [Fact]
        public void OnUpdate_OnAllSongsTab_WhenRefreshFlagFalse_PreservesSelection()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay
            {
                CurrentList = new List<SongListNode> { ScoreNode("S1"), ScoreNode("S2"), ScoreNode("S3") }
            };
            display.SelectedIndex = 2;
            AttachCoreUi(stage, display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { ScoreNode("S1"), ScoreNode("S2"), ScoreNode("S3") });
            SetPrivateField(stage, "_filteredView", null);
            // Refresh flag stays false: the steady state after a recent-plays completion
            // on the All Songs tab (the completion must NOT request a refresh).
            SetPrivateField(stage, "_uiManager", null);

            InvokePrivateMethod(stage, "OnUpdate", 0.016);

            Assert.False(tabs.TabListNeedsRefresh);
            Assert.Equal(2, display.SelectedIndex);
            Assert.Equal("S3", display.CurrentList[display.SelectedIndex].Title);
        }

        // --- Back command on Recent tab tests ---

        [Fact]
        public void ExecuteInputCommand_BackOnRecent_WithActiveFilter_DoesNotResetFilter()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            // Simulate All-Songs filter state left over from before tab switch.
            var filterView = new List<FilteredSongResult> { new(ScoreNode("F1"), "") };
            SetPrivateField(stage, "_filteredView", filterView);

            InvokePrivateMethod<bool>(stage, "ExecuteInputCommand",
                new InputCommand(InputCommandType.Back, 0));

            // Filter state must be preserved (not cleared by OnFilterReset) because the
            // user is on the Recent tab. When they tab back to All Songs, the filter
            // should still be active.
            Assert.NotNull(GetPrivateField<IReadOnlyList<FilteredSongResult>>(stage, "_filteredView"));
        }

        [Fact]
        public void ExecuteInputCommand_BackOnRecent_WithNavigationStack_DoesNotPopStack()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            // Simulate All-Songs BOX navigation state left over from before tab switch.
            var navStack = new Stack<SongListNode>();
            navStack.Push(new SongListNode { Title = "BOX", Type = NodeType.BackBox });
            SetPrivateField(stage, "_navigationStack", navStack);
            SetPrivateField(stage, "_filteredView", null);

            InvokePrivateMethod<bool>(stage, "ExecuteInputCommand",
                new InputCommand(InputCommandType.Back, 0));

            // Navigation stack must be preserved because the user is on the Recent tab.
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack");
            Assert.Single(stack);
        }

        [Fact]
        public void ExecuteInputCommand_BackOnAllSongs_WithActiveFilter_ResetsFilter()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display);
            var filterView = new List<FilteredSongResult> { new(ScoreNode("F1"), "") };
            SetPrivateField(stage, "_filteredView", filterView);

            InvokePrivateMethod<bool>(stage, "ExecuteInputCommand",
                new InputCommand(InputCommandType.Back, 0));

            // On All Songs tab, Back should clear the filter as before.
            Assert.Null(GetPrivateField<IReadOnlyList<FilteredSongResult>>(stage, "_filteredView"));
        }

        // --- Preview panel visibility on flat tabs (HPA-736) ---
        //
        // The stage derives _previewImagePanel.Visible once per OnUpdate from the
        // projected selection: All Songs always shows it; a flat tab shows it only
        // while its list has a selected row. The assignment sits after the pending
        // tab-list refresh is applied, so the same update that projects an empty
        // list already hides the panel before the next draw — no visibility state
        // or extra event handlers are involved.

        private const double PreviewImageWait =
            DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Timing.PreviewImageWaitSeconds;

        private static (SongSelectionStage Stage, SongSelectionTabs Tabs, SongListDisplay Display, PreviewImagePanel Panel)
            CreateStageWithPreview(
                Func<Task<List<SongListNode>>>? loadRecentPlaysAsync = null,
                Func<Task<List<SongListNode>>>? loadBookmarkedNodesAsync = null,
                Func<SongLibrary, int, bool, Task>? setBookmarkAsync = null)
        {
            var (stage, tabs) = CreateStageWithTabs(
                loadRecentPlaysAsync: loadRecentPlaysAsync,
                loadBookmarkedNodesAsync: loadBookmarkedNodesAsync,
                setBookmarkAsync: setBookmarkAsync);
            var display = new SongListDisplay();
            var panel = new PreviewImagePanel { Visible = true };
            AttachCoreUi(stage, display, previewPanel: panel);
            // Production wires SelectionChanged in InitializeUI; stage-level tests
            // attach the same handler so preview content tracks the projected rows.
            display.SelectionChanged += (sender, e) =>
                InvokePrivateMethod(stage, "OnSongSelectionChanged", sender, e);
            SetPrivateField(stage, "_uiManager", null); // no headless UI work needed here
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            stage.InstallTestBackgroundScope();
            return (stage, tabs, display, panel);
        }

        private static bool UpdateUntil(SongSelectionStage stage, Func<bool> condition)
        {
            return SpinWait.SpinUntil(
                () =>
                {
                    stage.Update(0.016);
                    return condition();
                },
                TimeSpan.FromSeconds(5));
        }

        [Fact]
        public void OnUpdate_OnAllSongsTab_KeepsPreviewVisible()
        {
            var (stage, tabs, display, panel) = CreateStageWithPreview();
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { ScoreNode("A1") });
            SetPrivateField(stage, "_filteredView", null);
            tabs.RequestAsyncTabListRefresh();

            stage.Update(0.016);

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
            Assert.Equal(2, display.CurrentList.Count); // song + Random row
            Assert.NotNull(display.SelectedSong);
            Assert.True(panel.Visible);
        }

        [Fact]
        public void OnUpdate_OnPendingEmptyFlatTab_HidesPreviewInTheSameUpdate()
        {
            var gate = new TaskCompletionSource<List<SongListNode>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var (stage, tabs, display, panel) = CreateStageWithPreview(
                loadRecentPlaysAsync: () => gate.Task);

            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            stage.Update(0.016);

            // The pending load has applied nothing yet: the projection is empty, so
            // the panel hides in this same update — before any draw could show it.
            // The refresh flag is consumed and the distinct pending state (no
            // empty/error message) is preserved.
            Assert.False(tabs.TabListNeedsRefresh);
            Assert.Empty(display.CurrentList);
            Assert.Null(display.SelectedSong);
            Assert.False(panel.Visible);
            Assert.False(display.ShowEmptyListMessage);
            Assert.False(tabs.ShowEmptyRecentMessage);
            Assert.False(tabs.RecentPlaysLoadFailed);

            // The gated load still lands later: releasing it populates the row and
            // the same update shows the panel again — visibility is derived in the
            // update that applies the refresh, so it cannot lag a frame behind the
            // populated list.
            gate.SetResult(new List<SongListNode> { ScoreNode("Recent1") });
            Assert.True(UpdateUntil(stage, () => display.CurrentList.Count == 1),
                "the completed recent-plays load was not applied on the update thread");
            Assert.True(panel.Visible);
        }

        [Fact]
        public void OnUpdate_OnPopulatedFlatTab_ShowsPreviewAndKeepsMissingJacketPlaceholder()
        {
            var dir = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "dtx-preview-stage", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                var node = new SongListNode
                {
                    Type = NodeType.Score,
                    Title = "Recent1",
                    DirectoryPath = dir // real directory with no jacket/preview files
                };
                var (stage, tabs, display, panel) = CreateStageWithPreview(
                    loadRecentPlaysAsync: () => Task.FromResult(new List<SongListNode> { node }));
                var loader = new FakeBackgroundAssetLoader();
                panel.AssetLoader = loader;

                InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
                Assert.True(UpdateUntil(stage, () => display.CurrentList.Count == 1),
                    "the recent-plays load was not applied on the update thread");

                Assert.Same(node, display.SelectedSong);
                Assert.True(panel.Visible);
                Assert.False(tabs.ShowEmptyRecentMessage);

                // The selected row's missing jacket keeps the placeholder fallback:
                // the directory lookup finds no candidate and the completed empty
                // load draws the placeholder — the panel stays visible for the row.
                panel.Update(PreviewImageWait);
                var request = Assert.Single(loader.TextureRequests);
                Assert.Null(request.ResolvePath());
                Assert.True(request.Complete(null));
                Assert.False(InvokePrivateMethod<bool>(panel, "ShouldDisplayPreview"));
                Assert.True(panel.Visible);
            }
            finally
            {
                if (System.IO.Directory.Exists(dir))
                    System.IO.Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void OnUpdate_OnFailedFlatTabLoad_KeepsPreviewHiddenWithErrorState()
        {
            var (stage, tabs, display, panel) = CreateStageWithPreview(
                loadRecentPlaysAsync: () => Task.FromException<List<SongListNode>>(
                    new InvalidOperationException("db unavailable")));

            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            Assert.True(UpdateUntil(stage, () => tabs.RecentPlaysLoadFailed),
                "the failed recent-plays load was not applied on the update thread");

            // Error stays distinct from pending and from a successful empty load:
            // no rows, no selection, panel hidden, and the empty flag stays clear.
            Assert.False(panel.Visible);
            Assert.True(tabs.RecentPlaysLoadFailed);
            Assert.False(tabs.ShowEmptyRecentMessage);
            Assert.Empty(display.CurrentList);
            Assert.False(display.ShowEmptyListMessage);
        }

        [Fact]
        public void OnUpdate_OnBookmarksTab_RemovingLastBookmarkHidesThenRepopulatesPreview()
        {
            var dir = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "dtx-preview-bookmarks", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "preview.jpg"), "x");
            try
            {
                // Each bookmarks reload projects a different row, so every preview
                // load is a distinct selection carrying its own request generation.
                var first = BookmarkedScoreNode("First", 42, dir);
                var second = BookmarkedScoreNode("Second", 43, dir);
                var third = BookmarkedScoreNode("Third", 44, dir);
                var loads = new Queue<List<SongListNode>>(new[]
                {
                    new List<SongListNode> { first },
                    new List<SongListNode> { second },
                    new List<SongListNode> { third },
                });
                var (stage, tabs, display, panel) = CreateStageWithPreview(
                    loadBookmarkedNodesAsync: () => Task.FromResult(
                        loads.Count > 0 ? loads.Dequeue() : new List<SongListNode>()),
                    setBookmarkAsync: (_, _, _) => Task.CompletedTask);
                var loader = new FakeBackgroundAssetLoader();
                panel.AssetLoader = loader;
                var oldImage = new Mock<ITexture>();
                var lateImage = new Mock<ITexture>();
                var currentImage = new Mock<ITexture>();

                // Populated tab: the rested cursor loads a REAL image — the panel
                // holds the delivered texture, not the missing-jacket placeholder.
                InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);
                Assert.True(UpdateUntil(stage, () => display.CurrentList.Count == 1),
                    "the bookmarks load was not applied on the update thread");
                Assert.Same(first, display.SelectedSong);
                Assert.True(panel.Visible);
                panel.Update(PreviewImageWait);
                var firstRequest = Assert.Single(loader.TextureRequests);
                Assert.True(firstRequest.Complete(oldImage.Object));
                Assert.Same(oldImage.Object, GetPrivateField<ITexture>(panel, "_currentPreviewTexture"));
                Assert.True(InvokePrivateMethod<bool>(panel, "ShouldDisplayPreview"));

                // Un-bookmarking the only row removes it and flags a refresh; the
                // same update that projects the empty list hides the panel AND
                // releases the loaded image. The cleared state is a genuine
                // texture release — distinct from a completed missing-jacket load,
                // which would leave _loadComplete set with a null texture.
                InvokePrivateMethod(stage, "ToggleBookmarkForSelectedSong");
                stage.Update(0.016);

                Assert.False(panel.Visible);
                Assert.Empty(display.CurrentList);
                Assert.Null(display.SelectedSong);
                Assert.True(tabs.ShowEmptyBookmarksMessage);
                Assert.False(tabs.BookmarksLoadFailed);
                Assert.False(display.ShowEmptyListMessage);
                oldImage.Verify(texture => texture.RemoveReference(), Times.Once);
                Assert.Null(GetPrivateField<ITexture>(panel, "_currentPreviewTexture"));
                Assert.False(GetPrivateField<bool>(panel, "_loadComplete"));

                // The row is still bookmarked store-side, so a refresh repopulates
                // with a NEW selection: the panel reappears in the same update and
                // the fresh rest wait issues a second request — left in flight.
                tabs.RequestBookmarksRefresh();
                Assert.True(UpdateUntil(stage, () => display.CurrentList.Count == 1),
                    "the bookmarks reload was not applied on the update thread");
                Assert.Same(second, display.SelectedSong);
                Assert.True(panel.Visible);
                Assert.True(GetPrivateField<bool>(panel, "_loadPending"));
                Assert.False(GetPrivateField<bool>(panel, "_loadComplete"));
                Assert.False(GetPrivateField<bool>(panel, "_loadInFlight"));
                panel.Update(PreviewImageWait);
                Assert.Equal(2, loader.TextureRequests.Count);
                var staleRequest = loader.TextureRequests[1];

                // Removing that last bookmark hides the panel again and retires
                // the in-flight request's generation before it can deliver.
                InvokePrivateMethod(stage, "ToggleBookmarkForSelectedSong");
                stage.Update(0.016);

                Assert.False(panel.Visible);
                Assert.Empty(display.CurrentList);
                Assert.Null(display.SelectedSong);

                // Final repopulation is the visible end state: its own request
                // loads the current image while the retired request's late
                // completion is rejected by the version guard — stale content
                // cannot reappear over the fresh selection's preview.
                tabs.RequestBookmarksRefresh();
                Assert.True(UpdateUntil(stage, () => display.CurrentList.Count == 1),
                    "the second bookmarks reload was not applied on the update thread");
                Assert.Same(third, display.SelectedSong);
                Assert.True(panel.Visible);
                Assert.True(GetPrivateField<bool>(panel, "_loadPending"));
                Assert.False(GetPrivateField<bool>(panel, "_loadComplete"));
                Assert.False(GetPrivateField<bool>(panel, "_loadInFlight"));
                panel.Update(PreviewImageWait);
                Assert.Equal(3, loader.TextureRequests.Count);
                var currentRequest = loader.TextureRequests[2];

                Assert.True(currentRequest.Complete(currentImage.Object));
                Assert.Same(currentImage.Object, GetPrivateField<ITexture>(panel, "_currentPreviewTexture"));
                Assert.True(InvokePrivateMethod<bool>(panel, "ShouldDisplayPreview"));

                Assert.False(staleRequest.Complete(lateImage.Object));
                Assert.Same(currentImage.Object, GetPrivateField<ITexture>(panel, "_currentPreviewTexture"));
                Assert.True(InvokePrivateMethod<bool>(panel, "ShouldDisplayPreview"));
                lateImage.Verify(texture => texture.RemoveReference(), Times.Never);
            }
            finally
            {
                if (System.IO.Directory.Exists(dir))
                    System.IO.Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void OnUpdate_RapidTabSwitchWithLateCompletion_KeepsVisibilityOnFinalState()
        {
            var recentGate = new TaskCompletionSource<List<SongListNode>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var bookmarkGate = new TaskCompletionSource<List<SongListNode>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var recentNode = new SongListNode { Type = NodeType.Score, Title = "Recent" };
            var bookmarkNode = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Marked",
                DatabaseSongId = 7,
                DatabaseSong = new DTXMania.Game.Lib.Song.Entities.Song
                {
                    Id = 7,
                    Title = "Marked",
                    IsBookmarked = true
                }
            };
            var (stage, tabs, display, panel) = CreateStageWithPreview(
                loadRecentPlaysAsync: () => recentGate.Task,
                loadBookmarkedNodesAsync: () => bookmarkGate.Task);

            // Pending flat tabs hide the panel while their loads are in flight.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            stage.Update(0.016);
            Assert.False(panel.Visible);

            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);
            stage.Update(0.016);
            Assert.False(panel.Visible);

            // Returning to All Songs restores the panel immediately — pending
            // flat-tab loads cannot hide it.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.AllSongs);
            stage.Update(0.016);
            Assert.True(panel.Visible);

            // Both loads complete late while All Songs is active: their terminals
            // apply caches only — no refresh is requested for a non-active tab, so
            // the All Songs projection (and the panel) stay untouched.
            recentGate.SetResult(new List<SongListNode> { recentNode });
            bookmarkGate.SetResult(new List<SongListNode> { bookmarkNode });
            Assert.True(UpdateUntil(stage, () => tabs.RecentPlayNodes != null && tabs.BookmarkNodes != null),
                "the late tab loads were not applied on the update thread");
            Assert.True(panel.Visible);
            Assert.False(tabs.TabListNeedsRefresh);

            // Re-entering the populated flat tab projects its rows and the panel
            // returns in the same update that applies the refresh.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);
            Assert.True(UpdateUntil(stage, () => display.CurrentList.Count == 1),
                "the bookmarks reload was not applied on the update thread");
            Assert.True(panel.Visible);
            Assert.Same(bookmarkNode, display.SelectedSong);
        }

        // HPA-1165: corner-tab icon clicks route through HandleInput's sampled click.

        // A control loaded the way InitializeUI loads it: header present, all four
        // tab textures available from the resource manager.
        // Moq requires a void delegate with parameter types matching the set-up method
        // (the out slot is assigned inside the callback; the return comes from Returns).
        private delegate void TryLoadTextureOut(string path, out ITexture texture);

        private static SongSelectionCornerTabs CreateLoadedCornerTabs()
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

            return SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: true)!;
        }

        [Fact]
        public void HandleInput_ClickOnInactiveCornerTabIcon_ShouldSwitchOnceAndPlayCursorSound()
        {
            var mouseState = TestMouseStates.At(936, 40, pressed: false);
            var (stage, tabs) = CreateStageWithTabs(mouseStateProvider: () => mouseState);
            SetPrivateField(stage, "_inputManager", new FakeInputManager());
            SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
            var cursorSound = new Mock<ISound>();
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            // All Songs is active; the click lands on the Recent icon.

            mouseState = TestMouseStates.At(936, 40, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = TestMouseStates.At(936, 40, pressed: true); // held: no second switch
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = TestMouseStates.At(936, 40, pressed: false);
            InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
            cursorSound.Verify(
                x => x.Play(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Audio.NavigationSoundVolume),
                Times.Once);
        }

        [Fact]
        public void HandleInput_ClickOnActiveCornerTabIcon_ShouldNotSwitchAndNotPlayCursorSound()
        {
            var mouseState = TestMouseStates.At(841, 40, pressed: false);
            var (stage, tabs) = CreateStageWithTabs(mouseStateProvider: () => mouseState);
            SetPrivateField(stage, "_inputManager", new FakeInputManager());
            SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
            var cursorSound = new Mock<ISound>();
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            mouseState = TestMouseStates.At(841, 40, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = TestMouseStates.At(841, 40, pressed: false);
            InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
            cursorSound.Verify(
                x => x.Play(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.Audio.NavigationSoundVolume),
                Times.Never);
        }

        // Fake InputManager that reports Tab key pressed on the first poll.
        private sealed class TabKeyDetectInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            private bool _consumed;
            public override bool IsKeyPressed(int keyCode)
            {
                if (keyCode == (int)Keys.Tab && !_consumed)
                {
                    _consumed = true;
                    return true;
                }
                return false;
            }
        }

        // Fake InputManager that never reports a key press.
        private sealed class NoKeyPressInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            public override bool IsKeyPressed(int keyCode) => false;
        }
    }
}
