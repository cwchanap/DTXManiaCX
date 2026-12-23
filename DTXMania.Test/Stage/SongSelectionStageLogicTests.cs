using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Filtering;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using static DTXMania.Test.Stage.SongSelectionStageTestFactory;
using static DTXMania.Test.TestData.ReflectionHelpers;
using DTXMania.Test.TestData;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;
namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public class SongSelectionStageLogicTests
    {
        [Fact]
        public void CollectRandomCandidates_WhenDisabled_ShouldIncludeDirectScoresOnly()
        {
            var directSong = CreateScoreNode("Direct Song");
            var nestedSong = CreateScoreNode("Nested Song");
            var nodes = new List<SongListNode>
            {
                directSong,
                CreateBoxNode("Folder", nestedSong)
            };

            var candidates = SongSelectionStage.CollectRandomCandidates(nodes, includeSubBoxes: false);

            var candidate = Assert.Single(candidates);
            Assert.Same(directSong, candidate);
            Assert.DoesNotContain(nestedSong, candidates);
        }

        [Fact]
        public void CollectRandomCandidates_WhenDisabled_ShouldLookThroughSongRootBoxesOnly()
        {
            var rootSong = CreateScoreNode("Root Song");
            var nestedSong = CreateScoreNode("Nested Song");
            var songRoot = CreateBoxNode("SongsA", rootSong, CreateBoxNode("Pack", nestedSong));
            songRoot.IsSongRoot = true;
            var otherRootSong = CreateScoreNode("Other Root Song");
            var otherRoot = CreateBoxNode("SongsB", otherRootSong);
            otherRoot.IsSongRoot = true;

            var candidates = SongSelectionStage.CollectRandomCandidates(
                new List<SongListNode> { songRoot, otherRoot },
                includeSubBoxes: false);

            Assert.Equal(new[] { rootSong, otherRootSong }, candidates);
        }

        [Fact]
        public void CollectRandomCandidates_WhenEnabled_ShouldIncludeDirectAndDescendantScores()
        {
            var directSong = CreateScoreNode("Direct Song");
            var oneLevelSong = CreateScoreNode("One-Level Song");
            var deepSong = CreateScoreNode("Deep Song");
            var nestedBox = CreateBoxNode("Nested Folder", deepSong);
            var nodes = new List<SongListNode>
            {
                directSong,
                CreateBoxNode("Folder", oneLevelSong, nestedBox)
            };

            var candidates = SongSelectionStage.CollectRandomCandidates(nodes, includeSubBoxes: true);

            Assert.Equal(3, candidates.Count);
            Assert.Contains(directSong, candidates);
            Assert.Contains(oneLevelSong, candidates);
            Assert.Contains(deepSong, candidates);
        }

        [Fact]
        public void CollectRandomCandidates_ShouldIgnoreRandomAndBackBoxNodes()
        {
            var directSong = CreateScoreNode("Direct Song");
            var randomSong = CreateScoreNode("Random Child");
            var backSong = CreateScoreNode("Back Child");
            var nodes = new List<SongListNode>
            {
                new SongListNode
                {
                    Type = NodeType.Random,
                    Children = new List<SongListNode> { randomSong }
                },
                new SongListNode
                {
                    Type = NodeType.BackBox,
                    Children = new List<SongListNode> { backSong }
                },
                directSong
            };

            var candidates = SongSelectionStage.CollectRandomCandidates(nodes, includeSubBoxes: true);

            var candidate = Assert.Single(candidates);
            Assert.Same(directSong, candidate);
            Assert.DoesNotContain(randomSong, candidates);
            Assert.DoesNotContain(backSong, candidates);
        }

        [Fact]
        public void CollectRandomCandidates_WhenInputIsEmptyOrBoxOnly_ShouldReturnEmpty()
        {
            Assert.Empty(SongSelectionStage.CollectRandomCandidates(
                Array.Empty<SongListNode>(), includeSubBoxes: true));
            Assert.Empty(SongSelectionStage.CollectRandomCandidates(
                new[] { CreateBoxNode("Empty Folder") }, includeSubBoxes: true));
        }

        [Fact]
        public void CollectRandomCandidates_ShouldNotMutateTreeOrNavigationState()
        {
            var stage = CreateStage();
            var childSong = CreateScoreNode("Child Song");
            var box = CreateBoxNode("Folder", childSong);
            childSong.Parent = box;
            var nodes = new List<SongListNode> { box };
            var children = box.Children;
            var navigation = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;
            var navigationMarker = new SongListNode { Type = NodeType.BackBox, Title = "Marker" };
            navigation.Push(navigationMarker);

            var candidates = SongSelectionStage.CollectRandomCandidates(nodes, includeSubBoxes: true);
            var secondCandidates = SongSelectionStage.CollectRandomCandidates(nodes, includeSubBoxes: true);

            var candidate = Assert.Single(candidates);
            Assert.Same(childSong, candidate);
            Assert.NotSame(candidates, secondCandidates);
            Assert.Single(nodes);
            Assert.Same(box, nodes[0]);
            Assert.Same(children, box.Children);
            Assert.Same(box, childSong.Parent);
            Assert.Single(navigation);
            Assert.Same(navigationMarker, navigation.Peek());
        }

        [Fact]
        public void PopulateSongList_WhenCurrentSongListEmpty_ShouldClearDisplay()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("Existing")]
            };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>());

            InvokePrivateMethod(stage, "PopulateSongList");

            Assert.Empty(display.CurrentList);
        }

        [Fact]
        public void PopulateSongList_WhenAtRoot_ShouldAppendExactlyOneRandomEntryWithoutMutatingCurrentSongList()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var songs = new List<SongListNode>
            {
                CreateScoreNode("Song A"),
                CreateBoxNode("Folder")
            };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", songs);

            InvokePrivateMethod(stage, "PopulateSongList");

            Assert.Equal(3, display.CurrentList.Count);
            Assert.Same(songs[0], display.CurrentList[0]);
            Assert.Same(songs[1], display.CurrentList[1]);
            Assert.Equal(NodeType.Random, display.CurrentList[2].Type);
            Assert.Equal(0, display.SelectedIndex);
            Assert.Same(songs[0], display.SelectedSong);
            Assert.Same(songs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal(2, songs.Count);
            Assert.DoesNotContain(display.CurrentList[2], songs);
        }

        [Fact]
        public void PopulateSongList_WhenInSubfolder_ShouldPrependBackEntryAndKeepBackSelected()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var songs = new List<SongListNode>
            {
                CreateScoreNode("Song A"),
                CreateBoxNode("Folder")
            };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", songs);
            GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!.Push(new SongListNode { Title = "Root" });

            InvokePrivateMethod(stage, "PopulateSongList");

            Assert.Equal(4, display.CurrentList.Count);
            Assert.Equal(NodeType.BackBox, display.CurrentList[0].Type);
            Assert.Same(songs[0], display.CurrentList[1]);
            Assert.Same(songs[1], display.CurrentList[2]);
            Assert.Equal(NodeType.Random, display.CurrentList[3].Type);
            Assert.Equal(0, display.SelectedIndex);
            Assert.Equal(NodeType.BackBox, display.SelectedSong!.Type);
        }

        [Fact]
        public void InitializeSongList_WhenManagerUninitialized_ShouldKeepPlaceholderListUntilDrainApplies()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var songs = new List<SongListNode> { CreateScoreNode("Loaded Song") };
            var songManager = LibraryOf(stage);
            var rootSongs = GetPrivateField<List<SongListNode>>(songManager, "_rootSongs")!;
            var originalSongs = new List<SongListNode>(rootSongs);
            var originalActiveRoots = GetPrivateField<string[]>(songManager, "_currentSearchPaths")!;
            var originalVersion = GetPrivateField<long>(songManager, "_publicationVersion");
            var originalInitialized = GetPrivateField<bool>(songManager, "_isInitialized");

            try
            {
                AttachCoreUi(stage, display: display);
                SetPrivateField(stage, "_currentSongList", new List<SongListNode>());
                rootSongs.Clear();
                rootSongs.AddRange(songs);
                SetPrivateField(songManager, "_currentSearchPaths", Array.Empty<string>());
                SetPrivateField(songManager, "_publicationVersion", 41L);
                SetPrivateField(songManager, "_isInitialized", false);
                stage.InstallTestBackgroundScope();

                // The initializer only queues its completion into the stage scope; the
                // placeholder empty list stays visible until a drain applies the snapshot.
                InvokePrivateMethod(stage, "InitializeSongList");

                Assert.Empty(GetPrivateField<List<SongListNode>>(stage, "_currentSongList")!);
                Assert.Empty(display.CurrentList);
                Assert.False(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));

                // The worker only queues its terminal; keep draining (as the game loop does)
                // until the update thread applies it, then prove a second drain is a no-op.
                SpinWait.SpinUntil(
                    () =>
                    {
                        stage.BackgroundWork?.Drain();
                        return GetPrivateField<bool>(stage, "_libraryInitializationCompleted");
                    },
                    TimeSpan.FromSeconds(5));
                Assert.True(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));
                Assert.Single(GetPrivateField<List<SongListNode>>(stage, "_currentSongList")!);
                Assert.Same(songs[0], GetPrivateField<List<SongListNode>>(stage, "_currentSongList")![0]);
                Assert.Equal(2, display.CurrentList.Count);
                Assert.Same(songs[0], display.CurrentList[0]);
                Assert.Equal(NodeType.Random, display.CurrentList[1].Type);

                // A second drain must not re-apply or reset the projected state.
                stage.BackgroundWork!.Drain();
                Assert.Equal(2, display.CurrentList.Count);
                Assert.Same(songs[0], display.CurrentList[0]);
            }
            finally
            {
                rootSongs.Clear();
                rootSongs.AddRange(originalSongs);
                SetPrivateField(songManager, "_currentSearchPaths", originalActiveRoots);
                SetPrivateField(songManager, "_publicationVersion", originalVersion);
                SetPrivateField(songManager, "_isInitialized", originalInitialized);
            }
        }

        [Fact]
        public void InitializeSongList_WhenManagerUninitialized_AndDrainRacesPublication_ShouldNotOverwriteNewerSnapshot()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var staleNode = CreateScoreNode("Stale");
            var firstNode = CreateScoreNode("First");
            var selectedNode = CreateScoreNode("Selected");
            var songManager = LibraryOf(stage);
            var rootSongs = GetPrivateField<List<SongListNode>>(songManager, "_rootSongs")!;
            var originalSongs = new List<SongListNode>(rootSongs);
            var originalActiveRoots = GetPrivateField<string[]>(songManager, "_currentSearchPaths")!;
            var originalVersion = GetPrivateField<long>(songManager, "_publicationVersion");
            var originalInitialized = GetPrivateField<bool>(songManager, "_isInitialized");

            try
            {
                AttachCoreUi(stage, display: display);
                SetPrivateField(stage, "_currentSongList", new List<SongListNode>());
                rootSongs.Clear();
                rootSongs.Add(staleNode);
                SetPrivateField(songManager, "_currentSearchPaths", Array.Empty<string>());
                SetPrivateField(songManager, "_publicationVersion", 50L);
                SetPrivateField(songManager, "_isInitialized", false);
                stage.InstallTestBackgroundScope();
                InvokePrivateMethod(stage, "InitializeSongList");

                // A live publication reconciles a NEWER snapshot while the initializer is
                // still queued (the manager state above stays stale for the initializer).
                var newerSnapshot = new SongLibrarySnapshot(
                    version: 51,
                    rootSongs: new[] { firstNode, selectedNode },
                    activeRoots: Array.Empty<string>(),
                    enumeratedFileCount: 2,
                    discoveredScoreCount: 2);
                InvokePrivateMethod(stage, "ReconcileLibrarySnapshot", newerSnapshot);
                display.SelectedIndex = 1;

                // The initializer completion must not overwrite the newer publication that
                // already restored the user's selection. The worker only queues its
                // terminal, so keep driving Update (the real game loop) with a bounded
                // timeout until the update thread applies it — a single Drain could run
                // before the worker has posted anything.
                SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
                var applied = SpinWait.SpinUntil(
                    () =>
                    {
                        stage.Update(0.016);
                        return GetPrivateField<bool>(stage, "_libraryInitializationCompleted");
                    },
                    TimeSpan.FromSeconds(5));
                Assert.True(applied, "the initializer terminal was not applied within the timeout");

                Assert.Same(selectedNode, display.SelectedSong);
                Assert.True(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));
            }
            finally
            {
                rootSongs.Clear();
                rootSongs.AddRange(originalSongs);
                SetPrivateField(songManager, "_currentSearchPaths", originalActiveRoots);
                SetPrivateField(songManager, "_publicationVersion", originalVersion);
                SetPrivateField(songManager, "_isInitialized", originalInitialized);
            }
        }

        [Fact]
        public void OnSongSelectionChanged_ShouldRefreshFolderHintOnlyWhenScrollCompletes()
        {
            var stage = CreateStage();
            var statusPanel = new SongStatusPanel { FolderHint = "Previous / Folder" };
            var passingSong = CreateScoreNode("Song B");
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("Song A"), passingSong]
            };
            display.SelectedIndex = 1;
            AttachCoreUi(stage, display, statusPanel);
            SetPrivateField(stage, "_filteredView", new List<FilteredSongResult>
            {
                new(passingSong, "Rock / 90s")
            });

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(passingSong, 0, isScrollComplete: false));
            Assert.Equal("Previous / Folder", statusPanel.FolderHint);

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(passingSong, 0, isScrollComplete: true));
            Assert.Equal("Rock / 90s", statusPanel.FolderHint);
        }

        [Fact]
        public void OnSongSelectionChanged_WhenScoreAndScrollIncomplete_ShouldLeaveStatusAndHistoryUntilScrollCompletes()
        {
            var stage = CreateStage();
            var statusPanel = new SongStatusPanel { Visible = false };
            var previewPanel = new PreviewImagePanel();
            var breadcrumbLabel = new UILabel();
            var existingPreviewSound = new Mock<ISound>();
            var previewPath = CreateWorkspacePath("previews", $"{Guid.NewGuid():N}.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
            File.WriteAllText(previewPath, "preview");
            var resourceManager = new Mock<IResourceManager>();
            var existingPreviewSoundObj = existingPreviewSound.Object;
            resourceManager.Setup(x => x.TryLoadSound(previewPath, out existingPreviewSoundObj)).Returns(true);
            var songWithPreview = CreateScoreNode("Song A", chart: new SongChart
            {
                FilePath = Path.Combine(Path.GetDirectoryName(previewPath)!, "chart.dtx"),
                PreviewFile = Path.GetFileName(previewPath),
                HasDrumChart = true,
                DrumLevel = 35
            });
            var display = new SongListDisplay
            {
                CurrentList = [songWithPreview, CreateScoreNode("Song B")]
            };

            AttachCoreUi(stage, display, statusPanel, previewPanel, breadcrumbLabel);
            resourceManager.SetupGet(x => x.CurrentTheme).Returns(BreadcrumbTheme);
            AttachResourceManager(stage, resourceManager.Object);
            SetPrivateField(stage, "_currentBreadcrumb", "Folder A");
            // Establish a really held preview sound: the first selection's ordinary
            // preview loads once the cursor rests, before the tested scroll begins.
            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(songWithPreview, 0, isScrollComplete: true));
            RestPreview(stage);

            var historyPanel = new PlayHistoryPanel();
            SetPrivateField(stage, "_playHistoryPanel", historyPanel);
            var scores = CreateScores(2);
            scores[2]!.PlayHistoryLines = ["1.26/6/13 Cleared (A: 85.00)"];
            var selectedSong = CreateScoreNode("Selected", scores);
            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(selectedSong, 2, isScrollComplete: false));

            // Rows passing the centre move the selection and the rest-gated previews...
            existingPreviewSound.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Same(selectedSong, GetPrivateField<SongListNode>(stage, "_selectedSong"));
            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Same(selectedSong, GetPrivateField<SongListNode>(previewPanel, "_currentSong"));
            Assert.Equal("Folder A", breadcrumbLabel.Text);
            // ...but, like NX, the status and history panels wait for the list to stop.
            Assert.True(statusPanel.Visible);
            Assert.Same(songWithPreview, GetPrivateField<SongListNode>(statusPanel, "_currentSong"));
            Assert.Equal(0, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            Assert.Empty(GetPrivateField<string[]>(historyPanel, "_historyLines"));

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(selectedSong, 2, isScrollComplete: true));

            Assert.Same(selectedSong, GetPrivateField<SongListNode>(statusPanel, "_currentSong"));
            Assert.Equal(2, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            Assert.Equal(
                new[] { "1.26/6/13 Cleared (A: 85.00)" },
                GetPrivateField<string[]>(historyPanel, "_historyLines"));
        }

        [Fact]
        public void OnSongSelectionChanged_WhenScoreAndScrollComplete_ShouldUpdatePanels()
        {
            var stage = CreateStage();
            var selectedSong = CreateScoreNode("Selected");
            var display = new SongListDisplay
            {
                CurrentList = [selectedSong, CreateScoreNode("Other")]
            };
            var statusPanel = new SongStatusPanel { Visible = false };
            var previewPanel = new PreviewImagePanel();
            var breadcrumbLabel = new UILabel();

            AttachCoreUi(stage, display, statusPanel, previewPanel, breadcrumbLabel);
            ShowBreadcrumbs(stage);
            SetPrivateField(stage, "_currentBreadcrumb", "");

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(selectedSong, 1, isScrollComplete: true));

            Assert.True(statusPanel.Visible);
            Assert.Same(selectedSong, GetPrivateField<SongListNode>(statusPanel, "_currentSong"));
            Assert.Equal(1, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            Assert.Same(selectedSong, GetPrivateField<SongListNode>(previewPanel, "_currentSong"));
            Assert.Equal("Root", breadcrumbLabel.Text);
        }

        [Fact]
        public void OnSongSelectionChanged_WhenScore_ShouldUpdatePlayHistoryForSelectedDifficultyOnly()
        {
            var stage = CreateStage();
            var scores = CreateScores(0, 2);
            scores[0].PlayHistoryLines = ["1.26/6/13 Cleared (A: 80.00)"];
            scores[2].PlayHistoryLines = ["2.26/6/12 Failed (S: 92.00)"];
            var selectedSong = CreateScoreNode("Selected", scores);
            var display = new SongListDisplay
            {
                CurrentList = [selectedSong]
            };
            var statusPanel = new SongStatusPanel();
            var historyPanel = new PlayHistoryPanel();
            var previewPanel = new PreviewImagePanel();
            var breadcrumbLabel = new UILabel();

            AttachCoreUi(stage, display, statusPanel, previewPanel, breadcrumbLabel);
            SetPrivateField(stage, "_playHistoryPanel", historyPanel);

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(selectedSong, 2, isScrollComplete: true));

            Assert.True(historyPanel.Visible);
            Assert.Equal(
                new[] { "2.26/6/12 Failed (S: 92.00)" },
                GetPrivateField<string[]>(historyPanel, "_historyLines"));
        }

        [Fact]
        public void OnSongSelectionChanged_WhenNonScore_ShouldHideStatus()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var statusPanel = new SongStatusPanel { Visible = true };
            var previewPanel = new PreviewImagePanel();
            var previewTexture = new Mock<ITexture>();
            var breadcrumbLabel = new UILabel();
            var folder = CreateBoxNode("Folder");

            AttachCoreUi(stage, display, statusPanel, previewPanel, breadcrumbLabel);
            SetPrivateField(previewPanel, "_currentPreviewTexture", previewTexture.Object);

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(folder, 0, isScrollComplete: true));

            previewTexture.Verify(x => x.RemoveReference(), Times.Once);
            Assert.False(statusPanel.Visible);
            Assert.Same(folder, GetPrivateField<SongListNode>(previewPanel, "_currentSong"));
        }

        [Fact]
        public void OnSongSelectionChanged_WhenSelectedSongIsNull_ShouldHideStatusPanelAndSkipPreviewReload()
        {
            var stage = CreateStage();
            SongListDisplay display;
            var statusPanel = new SongStatusPanel { Visible = true };
            var previewPanel = new PreviewImagePanel();
            var breadcrumbLabel = new UILabel();
            var existingPreviewSound = new Mock<ISound>();
            var previewPath = CreateWorkspacePath("previews", $"{Guid.NewGuid():N}.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
            File.WriteAllText(previewPath, "preview");
            var resourceManager = new Mock<IResourceManager>();
            var existingPreviewSoundObj = existingPreviewSound.Object;
            resourceManager.Setup(x => x.TryLoadSound(previewPath, out existingPreviewSoundObj)).Returns(true);
            var songWithPreview = CreateScoreNode("Song A", chart: new SongChart
            {
                FilePath = Path.Combine(Path.GetDirectoryName(previewPath)!, "chart.dtx"),
                PreviewFile = Path.GetFileName(previewPath),
                HasDrumChart = true,
                DrumLevel = 35
            });
            display = new SongListDisplay
            {
                CurrentList = [songWithPreview, CreateScoreNode("Song B")]
            };

            AttachCoreUi(stage, display, statusPanel, previewPanel, breadcrumbLabel);
            resourceManager.SetupGet(x => x.CurrentTheme).Returns(BreadcrumbTheme);
            AttachResourceManager(stage, resourceManager.Object);
            SetPrivateField(stage, "_currentBreadcrumb", "Folder A");
            // Establish a really held preview sound: the first selection's ordinary
            // preview loads and starts once the cursor rests.
            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(songWithPreview, 0, isScrollComplete: true));
            RestPreview(stage);
            existingPreviewSound.Verify(x => x.CreateInstance(), Times.Once);

            var exception = Record.Exception(() => InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(null!, 0, isScrollComplete: true)));

            Assert.Null(exception);
            existingPreviewSound.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(GetPrivateField<SongListNode>(stage, "_selectedSong"));
            Assert.False(statusPanel.Visible);
            Assert.Null(GetPrivateField<SongListNode>(previewPanel, "_currentSong"));
            // The stop released the preview; nothing loads or starts again.
            UpdateStage(stage, 1.5d);
            existingPreviewSound.Verify(x => x.CreateInstance(), Times.Once);
            resourceManager.Verify(x => x.TryLoadSound(It.IsAny<string>(), out It.Ref<ISound?>.IsAny), Times.Once);
            Assert.Equal("Folder A", breadcrumbLabel.Text);
        }

        [Fact]
        public void OnDifficultyChanged_ShouldSyncStageAndStatusPanel()
        {
            var stage = CreateStage();
            var statusPanel = new SongStatusPanel();
            var historyPanel = new PlayHistoryPanel();
            var song = CreateScoreNode("Song", CreateScores(0, 3));
            song.Scores[0]!.PlayHistoryLines = ["1.26/6/13 Cleared (B: 70.00)"];
            song.Scores[3]!.PlayHistoryLines = ["2.26/6/12 Cleared (SS: 98.00)"];

            AttachCoreUi(stage, statusPanel: statusPanel);
            SetPrivateField(stage, "_playHistoryPanel", historyPanel);

            InvokePrivateMethod(stage, "OnDifficultyChanged", stage, new DifficultyChangedEventArgs(song, 3));

            Assert.Equal(3, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Same(song, GetPrivateField<SongListNode>(statusPanel, "_currentSong"));
            Assert.Equal(3, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            Assert.True(historyPanel.Visible);
            Assert.Equal(
                new[] { "2.26/6/12 Cleared (SS: 98.00)" },
                GetPrivateField<string[]>(historyPanel, "_historyLines"));
        }

        [Fact]
        public void NavigateIntoBox_ShouldPushCurrentStateAndPopulateChildren()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var childSongs = new List<SongListNode> { CreateScoreNode("Child Song") };
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var box = CreateBoxNode("Folder", childSongs.ToArray());

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", rootSongs);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");

            InvokePrivateMethod(stage, "NavigateIntoBox", box);

            Assert.Single(GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!);
            var currentSongList = GetPrivateField<List<SongListNode>>(stage, "_currentSongList");
            Assert.NotNull(currentSongList);
            Assert.Single(currentSongList!);
            Assert.Same(childSongs[0], currentSongList[0]);
            Assert.Equal("Root > Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Equal(NodeType.BackBox, display.CurrentList[0].Type);
            Assert.Same(childSongs[0], display.CurrentList[1]);
        }

        [Fact]
        public void NavigateIntoBox_WhenCurrentSongListMissing_ShouldThrowInvalidOperationException()
        {
            var stage = CreateStage();
            var visibleSong = CreateScoreNode("Visible Song");
            var display = new SongListDisplay
            {
                CurrentList = [visibleSong]
            };
            var box = CreateBoxNode("Folder", CreateScoreNode("Child Song"));

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", null);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");

            var exception = Assert.Throws<TargetInvocationException>(
                () => InvokePrivateMethod(stage, "NavigateIntoBox", box));

            Assert.IsType<InvalidOperationException>(exception.InnerException);
            Assert.Null(GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Empty(GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!);
            Assert.Single(display.CurrentList);
            Assert.Same(visibleSong, display.CurrentList[0]);
        }

        [Fact]
        public void NavigateIntoBox_WhenChildrenMissing_ShouldLeaveStateUnchanged()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("Root Song")]
            };
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var box = CreateBoxNode("Folder");

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", rootSongs);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");

            InvokePrivateMethod(stage, "NavigateIntoBox", box);

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Empty(GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!);
            Assert.Single(display.CurrentList);
            Assert.Equal("Root Song", display.CurrentList[0].Title);
        }

        [Fact]
        public void NavigateIntoBox_WhenBreadcrumbIsEmpty_ShouldUseBoxTitleWithoutSeparator()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var childSong = CreateScoreNode("Child Song");
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var box = CreateBoxNode("Folder", childSong);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", rootSongs);
            SetPrivateField(stage, "_currentBreadcrumb", "");

            InvokePrivateMethod(stage, "NavigateIntoBox", box);

            Assert.Equal("Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Single(GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!);
            Assert.Equal(NodeType.BackBox, display.CurrentList[0].Type);
            Assert.Same(childSong, display.CurrentList[1]);
        }

        [Fact]
        public void NavigateBack_ShouldRestorePreviousState()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child Song") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            stack.Push(new SongListNode { Children = rootSongs, Title = "Root" });

            InvokePrivateMethod(stage, "NavigateBack");

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Equal(2, display.CurrentList.Count);
            Assert.Same(rootSongs[0], display.CurrentList[0]);
            Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
            Assert.Empty(stack);
        }

        [Fact]
        public void NavigateBack_WhenStackEmpty_ShouldLeaveCurrentStateUnchanged()
        {
            var stage = CreateStage();
            var songs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var display = new SongListDisplay
            {
                CurrentList = [songs[0]]
            };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", songs);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");

            InvokePrivateMethod(stage, "NavigateBack");

            Assert.Same(songs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Empty(GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!);
            Assert.Same(songs[0], display.CurrentList[0]);
        }

        [Fact]
        public void NavigateBack_WhenPreviousBreadcrumbIsNull_ShouldResetToEmptyBreadcrumb()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child Song") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            stack.Push(new SongListNode { Children = rootSongs, Title = null });

            InvokePrivateMethod(stage, "NavigateBack");

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Equal(2, display.CurrentList.Count);
            Assert.Same(rootSongs[0], display.CurrentList[0]);
            Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
        }

        [Fact]
        public void SelectSong_WhenTransitionAllowed_ShouldGoToSongTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var song = CreateScoreNode("Song", CreateScores(0, 2), songId: 17);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentDifficulty", 2);

            InvokePrivateMethod(stage, "SelectSong", song);

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.Is<IStageTransition>(transition => transition is InstantTransition),
                    It.Is<SongPlayRequest>(request =>
                        ReferenceEquals(request.Song, song) &&
                        request.Difficulty == 2 &&
                        request.Song.DatabaseSongId == 17)),
                Times.Once);
            Assert.Equal(2.0, GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void SelectSong_WhenDebounceBlocksTransition_ShouldDoNothing()
        {
            var game = CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "SelectSong", CreateScoreNode("Song", songId: 12));

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectRandomSong_WhenSinglePlayableSongExists_ShouldSelectThatSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var song = CreateScoreNode("Only Song", songId: 45);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                CreateBoxNode("Folder"),
                song
            });

            InvokePrivateMethod(stage, "SelectRandomSong");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, song))),
                Times.Once);
        }

        [Fact]
        public void SelectRandomSong_WhenNoPlayableSongsExist_ShouldNotTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                CreateBoxNode("Folder"),
                new SongListNode { Type = NodeType.Random, Title = "Random" },
                new SongListNode { Type = NodeType.BackBox, Title = ".." }
            });

            InvokePrivateMethod(stage, "SelectRandomSong");

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void OnSongActivated_WhenSongIsNull_ShouldLeaveStageStateUnchanged()
        {
            var stage = CreateStage();
            var currentSongList = new List<SongListNode> { CreateScoreNode("Song") };
            var navigationStack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;

            SetPrivateField(stage, "_currentSongList", currentSongList);
            navigationStack.Push(new SongListNode { Title = "Root" });

            InvokePrivateMethod(stage, "OnSongActivated", stage, new SongActivatedEventArgs(null!, 0));

            Assert.Same(currentSongList, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Single(navigationStack);
        }

        [Fact]
        public void HandleSongActivation_WhenBackBoxNodeProvided_ShouldNavigateBack()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child Song") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!.Push(new SongListNode { Children = rootSongs, Title = "Root" });

            InvokePrivateMethod(stage, "HandleSongActivation", new SongListNode { Type = NodeType.BackBox, Title = ".. (Back)" });

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Same(rootSongs[0], display.CurrentList[0]);
        }

        [Fact]
        public void HandleSongActivation_WhenScoreNodeProvided_ShouldSelectSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var song = CreateScoreNode("Song", songId: 21);

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "HandleSongActivation", song);

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, song))),
                Times.Once);
        }

        [Fact]
        public void HandleSongActivation_WhenRandomNodeProvided_ShouldSelectRandomSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var display = new SongListDisplay();
            var song = CreateScoreNode("Song", songId: 22);
            var currentSongList = new List<SongListNode> { song };

            AttachCoreUi(stage, display: display);
            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", currentSongList);
            InvokePrivateMethod(stage, "PopulateSongList");

            Assert.Equal(2, display.CurrentList.Count);
            Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
            Assert.DoesNotContain(display.CurrentList[1], currentSongList);

            InvokePrivateMethod(stage, "HandleSongActivation", display.CurrentList[1]);

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, song))),
                Times.Once);
        }

        [Fact]
        public void UpdateBreadcrumb_WithoutBreadcrumbTheme_ShouldLeaveCaptionEmptyLikeNx()
        {
            var stage = CreateStage();
            var label = new UILabel("stale");

            AttachCoreUi(stage, breadcrumb: label);

            SetPrivateField(stage, "_currentBreadcrumb", "Genre > Folder");
            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            Assert.Equal(string.Empty, label.Text);
            Assert.Equal("Genre > Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));
        }

        [Fact]
        public void UpdateBreadcrumb_ShouldUseRootFallbackAndCurrentBreadcrumb()
        {
            var stage = CreateStage();
            var label = new UILabel();

            AttachCoreUi(stage, breadcrumb: label);
            ShowBreadcrumbs(stage);

            SetPrivateField(stage, "_currentBreadcrumb", "");
            InvokePrivateMethod(stage, "UpdateBreadcrumb");
            Assert.Equal("Root", label.Text);

            SetPrivateField(stage, "_currentBreadcrumb", "Genre > Folder");
            InvokePrivateMethod(stage, "UpdateBreadcrumb");
            Assert.Equal("Genre > Folder", label.Text);
        }

        [Fact]
        public void UpdatePhase_WhenFadeInDurationElapsed_ShouldEnterNormalPhase()
        {
            var stage = CreateStage();

            SetPrivateField(stage, "_selectionPhase", SongSelectionPhase.FadeIn);
            SetPrivateField(stage, "_currentPhase", StagePhase.FadeIn);
            SetPrivateField(stage, "_phaseStartTime", 0.0);
            SetPrivateField(stage, "_elapsedTime", SongSelectionUILayout.Timing.FadeInDuration);

            InvokePrivateMethod(stage, "UpdatePhase", 0.0);

            Assert.Equal(SongSelectionPhase.Normal, GetPrivateField<SongSelectionPhase>(stage, "_selectionPhase"));
            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);
            Assert.Equal(SongSelectionUILayout.Timing.FadeInDuration, GetPrivateField<double>(stage, "_phaseStartTime"));
        }

        [Fact]
        public void OnUpdate_WhenSharedInputManagerHasQueuedMoveDown_ShouldProcessInputWithoutTickingManager()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = new List<SongListNode> { CreateScoreNode("Song A"), CreateScoreNode("Song B") }
            };
            var inputManager = new UpdatingQueuedInputManager();
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_uiManager", new DTXMania.Game.Lib.UI.UIManager());
            SetPrivateField(stage, "_selectionPhase", SongSelectionPhase.FadeIn);
            SetPrivateField(stage, "_currentPhase", StagePhase.FadeIn);
            SetPrivateField(stage, "_elapsedTime", 0.0);
            SetPrivateField(stage, "_phaseStartTime", 0.0);

            InvokePrivateMethod(stage, "OnUpdate", SongSelectionUILayout.Timing.FadeInDuration);

            // The shared manager is ticked once by BaseGame; the stage must not tick it again.
            Assert.False(inputManager.UpdateCalled);
            Assert.Equal(SongSelectionPhase.Normal, GetPrivateField<SongSelectionPhase>(stage, "_selectionPhase"));
            Assert.Equal(StagePhase.Normal, stage.CurrentPhase);
            display.FinishScroll();
            Assert.Equal("Song B", display.SelectedSong!.Title);
        }

        [Fact]
        public void OnUpdate_WhenMoveStartsScrollAsPreviewWaitEnds_ShouldNotLoadLeavingSongPreview()
        {
            var stage = CreateStage();
            var previewPanel = new PreviewImagePanel();
            var previewPath = CreateWorkspacePath("previews", $"{Guid.NewGuid():N}.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
            File.WriteAllText(previewPath, "preview");
            var resourceManager = new Mock<IResourceManager>();
            var leavingSong = CreateScoreNode("Song A", chart: new SongChart
            {
                FilePath = Path.Combine(Path.GetDirectoryName(previewPath)!, "chart.dtx"),
                PreviewFile = Path.GetFileName(previewPath),
                HasDrumChart = true,
                DrumLevel = 35
            });
            var display = new SongListDisplay
            {
                CurrentList = [leavingSong, CreateScoreNode("Song B")]
            };
            var inputManager = new UpdatingQueuedInputManager();

            AttachCoreUi(stage, display: display, previewPanel: previewPanel);
            AttachResourceManager(stage, resourceManager.Object);
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_uiManager", new DTXMania.Game.Lib.UI.UIManager());
            SetPrivateField(stage, "_selectionPhase", SongSelectionPhase.Normal);
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(leavingSong, 0, isScrollComplete: true));
            GetPrivateField<SongSelectionPreviewController>(stage, "_previewController")!
                .Update(SongSelectionUILayout.Timing.PreviewSoundWaitSeconds - 0.01);

            // The key that starts the scroll lands on the frame the rest wait would end.
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));
            InvokePrivateMethod(stage, "OnUpdate", 0.05);

            Assert.True(display.IsScrolling);
            ISound? loaded;
            resourceManager.Verify(x => x.TryLoadSound(It.IsAny<string>(), out loaded), Times.Never);
            Assert.True(previewPanel.IsListMoving);
        }

        [Theory]
        [InlineData(InputCommandType.MoveDown, false, 3.5, "B")]
        [InlineData(InputCommandType.MoveUp, true, 2.5, "A")]
        public void ExecuteInputCommand_MoveNavigation_ShouldMoveSelectionAndPlayCursorSound(
            InputCommandType command,
            bool startAtSecondItem,
            double elapsedTime,
            string expectedSelectedTitle)
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var cursorSound = new Mock<ISound>();

            AttachCoreUi(stage, display: display);
            if (startAtSecondItem)
            {
                display.SelectedIndex = 1;
            }

            SetPrivateField(stage, "_elapsedTime", elapsedTime);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(command, 0.0));
            display.FinishScroll();

            Assert.Equal(expectedSelectedTitle, display.SelectedSong!.Title);
            Assert.Equal(elapsedTime, GetPrivateField<double>(stage, "_lastNavigationTime"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_MoveLeftOnSong_ShouldCycleBackwardDifficulty()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(0, 2, 4));
            song.Scores[2]!.PlayHistoryLines = ["1.26/6/13 Cleared (A: 85.00)"];
            song.Scores[4]!.PlayHistoryLines = ["2.26/6/12 Cleared (S: 92.00)"];
            var display = new SongListDisplay
            {
                CurrentList = [song]
            };
            var statusPanel = new SongStatusPanel();
            var historyPanel = new PlayHistoryPanel();
            var cursorSound = new Mock<ISound>();

            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_playHistoryPanel", historyPanel);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 4);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            display.CurrentDifficulty = 4;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveLeft, 0.0));

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal(2, display.CurrentDifficulty);
            Assert.Equal(2, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            Assert.True(historyPanel.Visible);
            Assert.Equal(
                new[] { "1.26/6/13 Cleared (A: 85.00)" },
                GetPrivateField<string[]>(historyPanel, "_historyLines"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Theory]
        [InlineData(InputCommandType.MoveLeft, 3)]
        [InlineData(InputCommandType.MoveRight, 1)]
        public void ExecuteInputCommand_MoveLeftRightWithNoSong_ShouldDoNothing(InputCommandType command, int initialDifficulty)
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentDifficulty", initialDifficulty);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(command, 0.0));

            Assert.Equal(initialDifficulty, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal("A", display.SelectedSong!.Title);
        }

        [Theory]
        [InlineData(InputCommandType.MoveLeft)]
        [InlineData(InputCommandType.MoveRight)]
        public void ExecuteInputCommand_MoveLeftRightOnABox_ShouldNotChangeDifficulty(InputCommandType command)
        {
            var stage = CreateStage();
            var box = CreateBoxNode("Folder", CreateScoreNode("Inside", CreateScores(0, 2)));
            var display = new SongListDisplay { CurrentList = [box] };
            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", box);
            SetPrivateField(stage, "_currentDifficulty", 0);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(command, 0.0));

            Assert.Equal(0, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Same(box, display.SelectedSong);
        }

        [Fact]
        public void ExecuteInputCommand_MoveRightOnSong_ShouldUseSongListDifficultyCycling()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(0, 2));
            var display = new SongListDisplay
            {
                CurrentList = [song]
            };
            var statusPanel = new SongStatusPanel();
            var cursorSound = new Mock<ISound>();

            display.DifficultyChanged += (sender, e) => InvokePrivateMethod(stage, "OnDifficultyChanged", sender!, e);

            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 0);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            display.CurrentDifficulty = 0;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveRight, 0.0));

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal(2, display.CurrentDifficulty);
            Assert.Equal(2, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_BackWithNavigationStack_ShouldRestorePreviousFolder()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child Song") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            stack.Push(new SongListNode { Children = rootSongs, Title = "Root" });

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Equal(2, display.CurrentList.Count);
            Assert.Same(rootSongs[0], display.CurrentList[0]);
            Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
        }

        [Fact]
        public void ExecuteInputCommand_BackAtRoot_ShouldReturnToTitleWhenTransitionAllowed()
        {
            var game = CreateGame(totalGameTime: 1.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Title,
                    It.Is<IStageTransition>(transition => transition is DTXManiaFadeTransition)),
                Times.Once);
            Assert.Equal(1.0, GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_BackAtRoot_WhenTransitionIsDebounced_ShouldStayOnCurrentStage()
        {
            var game = CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()),
                Times.Never);
            Assert.Equal(0.0, GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_BackAtRoot_WhenStageManagerIsNull_ShouldMarkTransitionWithoutThrowing()
        {
            var game = CreateGame(totalGameTime: 1.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0)));

            Assert.Null(exception);
            Assert.Equal(1.0, GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_Activate_ShouldDelegateToActivateHandler()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var selectedSong = CreateScoreNode("Song");

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_selectedSong", selectedSong);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Activate, 0.0));

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Once);
        }

        [Fact]
        public void HandleActivateInput_WhenSongSelected_ShouldStartTheSongInOneActivate()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var selectedSong = CreateScoreNode("Song", songId: 99);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_selectedSong", selectedSong);
            SetPrivateField(stage, "_currentDifficulty", 1);

            InvokePrivateMethod(stage, "HandleActivateInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, selectedSong))),
                Times.Once);
        }

        [Fact]
        public void HandleActivateInput_WhenSelectionIsNull_ShouldNotChangeStage()
        {
            var stage = CreateStage();
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_selectedSong", null);

            InvokePrivateMethod(stage, "HandleActivateInput");

            Assert.Null(GetPrivateField<SongListNode>(stage, "_selectedSong"));
            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void HandleActivateInput_WhenBoxSelected_ShouldNavigateIntoBox()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var childSong = CreateScoreNode("Child");
            var box = CreateBoxNode("Folder", childSong);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", box);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { box });

            InvokePrivateMethod(stage, "HandleActivateInput");

            Assert.Same(box.Children, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal(NodeType.BackBox, display.CurrentList[0].Type);
            Assert.Same(childSong, display.CurrentList[1]);
        }

        [Fact]
        public void ProcessInputCommands_ShouldDrainQueueAndExecuteCommands()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var inputManager = new QueuedInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager);
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            InvokePrivateMethod(stage, "ProcessInputCommands");
            display.FinishScroll();

            Assert.Equal("B", display.SelectedSong!.Title);
            Assert.Null(inputManager.GetNextCommand());
        }

        [Fact]
        public void ProcessInputCommands_WhenMultipleCommandsQueued_ShouldExecuteUntilQueueIsEmpty()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B"), CreateScoreNode("C")]
            };
            var inputManager = new QueuedInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager);
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveUp, 0.0));

            InvokePrivateMethod(stage, "ProcessInputCommands");
            display.FinishScroll();

            Assert.Equal("B", display.SelectedSong!.Title);
            Assert.Null(inputManager.GetNextCommand());
        }

        [Fact]
        public void ProcessInputCommands_WhenInputManagerIsNull_ShouldLeaveSelectionUnchanged()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };

            AttachCoreUi(stage, display: display);
            display.SelectedIndex = 1;
            SetPrivateField(stage, "_inputManager", null);

            InvokePrivateMethod(stage, "ProcessInputCommands");

            Assert.Equal("B", display.SelectedSong!.Title);
        }

        [Fact]
        public void LoadPreviewSound_WhenPreviewFileExists_ShouldLoadSoundAfterRest()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var previousSound = new Mock<ISound>();
            var loadedSound = new Mock<ISound>();
            var dir = CreateWorkspacePath("preview", Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(dir);

            try
            {
                var previewPath = Path.Combine(dir, "preview.ogg");
                var previousPreviewPath = Path.Combine(dir, "previous.ogg");
                File.WriteAllText(previewPath, "preview");
                File.WriteAllText(previousPreviewPath, "previous");

                AttachResourceManager(stage, resourceManager.Object);
                var previousSoundObj = previousSound.Object;
                resourceManager.Setup(x => x.TryLoadSound(previousPreviewPath, out previousSoundObj)).Returns(true);

                // Hold a really loaded previous preview first.
                var previousSong = CreateScoreNode(
                    "Previous",
                    chart: new SongChart
                    {
                        FilePath = Path.Combine(dir, "previous.dtx"),
                        PreviewFile = "previous.ogg",
                        HasDrumChart = true,
                        DrumLevel = 30
                    });
                InvokePrivateMethod(stage, "LoadPreviewSound", previousSong);
                RestPreview(stage);

                var loaded = loadedSound.Object;
                resourceManager.Setup(x => x.TryLoadSound(previewPath, out loaded)).Returns(true);

                var song = CreateScoreNode(
                    "Song",
                    chart: new SongChart
                    {
                        FilePath = Path.Combine(dir, "chart.dtx"),
                        PreviewFile = "preview.ogg",
                        HasDrumChart = true,
                        DrumLevel = 30
                    });

                InvokePrivateMethod(stage, "LoadPreviewSound", song);

                previousSound.Verify(x => x.RemoveReference(), Times.Once);
                // Nothing is read until the cursor rests on the new song.
                resourceManager.Verify(x => x.TryLoadSound(previewPath, out It.Ref<ISound?>.IsAny), Times.Never);

                UpdateStage(stage, 1.5d);
                resourceManager.Verify(x => x.TryLoadSound(previewPath, out It.Ref<ISound?>.IsAny), Times.Once);
                loadedSound.Verify(x => x.CreateInstance(), Times.Once);
                previousSound.Verify(x => x.CreateInstance(), Times.Once);
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }

        [Fact]
        public void OnSongSelectionChanged_WhenNonScoreAndScrollIncomplete_ShouldLeaveStatusPanelUntilScrollCompletes()
        {
            var stage = CreateStage();
            SongListDisplay display;
            var statusPanel = new SongStatusPanel { Visible = true };
            var previewPanel = new PreviewImagePanel();
            var previewTexture = new Mock<ITexture>();
            var breadcrumbLabel = new UILabel();
            var existingPreviewSound = new Mock<ISound>();
            var previousSong = CreateScoreNode("Previous");
            var folder = CreateBoxNode("Folder");
            var previewPath = CreateWorkspacePath("previews", $"{Guid.NewGuid():N}.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
            File.WriteAllText(previewPath, "preview");
            var resourceManager = new Mock<IResourceManager>();
            var existingPreviewSoundObj = existingPreviewSound.Object;
            resourceManager.Setup(x => x.TryLoadSound(previewPath, out existingPreviewSoundObj)).Returns(true);
            var songWithPreview = CreateScoreNode("Song A", chart: new SongChart
            {
                FilePath = Path.Combine(Path.GetDirectoryName(previewPath)!, "chart.dtx"),
                PreviewFile = Path.GetFileName(previewPath),
                HasDrumChart = true,
                DrumLevel = 35
            });
            display = new SongListDisplay
            {
                CurrentList = [songWithPreview, CreateBoxNode("Folder")]
            };

            AttachCoreUi(stage, display, statusPanel, previewPanel, breadcrumbLabel);
            resourceManager.SetupGet(x => x.CurrentTheme).Returns(BreadcrumbTheme);
            AttachResourceManager(stage, resourceManager.Object);
            SetPrivateField(stage, "_currentBreadcrumb", "Genre");
            // Hold a really loaded preview sound before the tested non-score scroll.
            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(songWithPreview, 0, isScrollComplete: true));
            RestPreview(stage);
            SetPrivateField(previewPanel, "_currentPreviewTexture", previewTexture.Object);
            SetPrivateField(statusPanel, "_currentSong", previousSong);
            SetPrivateField(statusPanel, "_currentDifficulty", 3);

            InvokePrivateMethod(
                stage,
                "OnSongSelectionChanged",
                display,
                new SongSelectionChangedEventArgs(folder, 1, isScrollComplete: false));

            existingPreviewSound.Verify(x => x.RemoveReference(), Times.Once);
            previewTexture.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Same(folder, GetPrivateField<SongListNode>(stage, "_selectedSong"));
            Assert.Equal(1, GetPrivateField<int>(stage, "_currentDifficulty"));
            // Like NX, the status panel changes only once the list stops (HPA-1222).
            Assert.True(statusPanel.Visible);
            Assert.Same(previousSong, GetPrivateField<SongListNode>(statusPanel, "_currentSong"));
            Assert.Equal(3, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            Assert.Same(folder, GetPrivateField<SongListNode>(previewPanel, "_currentSong"));
            Assert.Equal("Genre", breadcrumbLabel.Text);
        }

        [Fact]
        public void LoadUIGraphics_WhenFooterLoadFails_ShouldKeepHeaderTexture()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var header = new Mock<ITexture>().Object;

            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionHeaderPanel)).Returns(header);
            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionFooterPanel)).Throws(new InvalidOperationException("footer"));
            AttachResourceManager(stage, resourceManager.Object);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "LoadUIGraphics"));

            Assert.Null(ex);
            Assert.Same(header, GetPrivateField<ITexture>(stage, "_headerPanelTexture"));
            Assert.Null(GetPrivateField<ITexture>(stage, "_footerPanelTexture"));
        }

        [Fact]
        public void LoadUIGraphics_WhenHeaderLoadFails_ShouldStillLoadFooterTexture()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var footer = new Mock<ITexture>().Object;

            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionHeaderPanel)).Throws(new InvalidOperationException("header"));
            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionFooterPanel)).Returns(footer);
            AttachResourceManager(stage, resourceManager.Object);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "LoadUIGraphics"));

            Assert.Null(ex);
            Assert.Null(GetPrivateField<ITexture>(stage, "_headerPanelTexture"));
            Assert.Same(footer, GetPrivateField<ITexture>(stage, "_footerPanelTexture"));
        }

        [Fact]
        public void LoadUIGraphics_WhenHeaderLoadFails_ShouldPreserveExistingHeaderAndLoadFooter()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var existingHeader = new Mock<ITexture>().Object;
            var footer = new Mock<ITexture>().Object;

            SetPrivateField(stage, "_headerPanelTexture", existingHeader);
            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionHeaderPanel)).Throws(new InvalidOperationException("header"));
            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionFooterPanel)).Returns(footer);
            AttachResourceManager(stage, resourceManager.Object);

            InvokePrivateMethod(stage, "LoadUIGraphics");

            Assert.Same(existingHeader, GetPrivateField<ITexture>(stage, "_headerPanelTexture"));
            Assert.Same(footer, GetPrivateField<ITexture>(stage, "_footerPanelTexture"));
        }

        [Fact]
        public void LoadUIGraphics_WhenFooterLoadFails_ShouldPreserveExistingFooterAndKeepNewHeader()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var header = new Mock<ITexture>().Object;
            var existingFooter = new Mock<ITexture>().Object;

            SetPrivateField(stage, "_footerPanelTexture", existingFooter);
            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionHeaderPanel)).Returns(header);
            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionFooterPanel)).Throws(new InvalidOperationException("footer"));
            AttachResourceManager(stage, resourceManager.Object);

            InvokePrivateMethod(stage, "LoadUIGraphics");

            Assert.Same(header, GetPrivateField<ITexture>(stage, "_headerPanelTexture"));
            Assert.Same(existingFooter, GetPrivateField<ITexture>(stage, "_footerPanelTexture"));
        }

        [Fact]
        public void LoadUIGraphics_WhenBothLoadsSucceed_ShouldSetHeaderAndFooterTextures()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var header = new Mock<ITexture>().Object;
            var footer = new Mock<ITexture>().Object;

            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionHeaderPanel)).Returns(header);
            resourceManager.Setup(x => x.LoadTexture(TexturePath.SongSelectionFooterPanel)).Returns(footer);
            AttachResourceManager(stage, resourceManager.Object);

            InvokePrivateMethod(stage, "LoadUIGraphics");

            Assert.Same(header, GetPrivateField<ITexture>(stage, "_headerPanelTexture"));
            Assert.Same(footer, GetPrivateField<ITexture>(stage, "_footerPanelTexture"));
        }

        /// <summary>
        /// A real SpriteFont whose MeasureString works headless: real ASCII glyph metrics over a
        /// null texture (MeasureString never uploads the atlas, so no GraphicsDevice is needed).
        /// Includes a non-ASCII glyph and a combining mark so grapheme-integrity regressions
        /// measure real bounds headless ('e' + combining acute = one grapheme element).
        /// </summary>
        private static SpriteFont CreateHeadlessSpriteFont()
        {
            var characters = new List<char>();
            var glyphBounds = new List<Rectangle>();
            var cropping = new List<Rectangle>();
            var kerning = new List<Vector3>();
            for (var c = ' '; c <= '~'; c++)
            {
                characters.Add(c);
                glyphBounds.Add(new Rectangle(0, 0, 1, 1));
                cropping.Add(new Rectangle(0, 0, 1, 1));
                kerning.Add(new Vector3(0f, 1f, 1f));
            }
            foreach (var c in new[] { '\u00E9', '\u0301' })
            {
                characters.Add(c);
                glyphBounds.Add(new Rectangle(0, 0, 1, 1));
                cropping.Add(new Rectangle(0, 0, 1, 1));
                kerning.Add(new Vector3(0f, 1f, 1f));
            }
            return new SpriteFont(null!, glyphBounds, cropping, characters, 16, 0f, kerning, '?');
        }

        [Fact]
        public void InitializeUI_WhenDependenciesAreAvailable_ShouldCreateConfiguredUiHierarchy()
        {
            var game = CreateGame();
            SetPrivateField(game, "_graphicsDeviceService", new StubGraphicsDeviceService());

            var stage = CreateStage(game);
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            // A real headless SpriteFont (glyph metrics only, no GPU atlas) proves the stage
            // forwards the UI font, not just any non-null placeholder.
            var uiFontSprite = CreateHeadlessSpriteFont();
            uiFont.SetupGet(f => f.SpriteFont).Returns(uiFontSprite);

            var configData = new ConfigData
            {
                PlaySpeedPercent = 75,
                PitchSemitones = 3
            };
            configData.SongRoots[0] = "SongsRoot";
            configManager.SetupGet(x => x.Config).Returns(configData);
            resourceManager.Setup(x => x.ResourceExists(It.IsAny<string>())).Returns(false);

            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_stageRenderTarget", null);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var uiManager = GetPrivateField<DTXMania.Game.Lib.UI.UIManager>(stage, "_uiManager");
            var mainPanel = GetPrivateField<UIPanel>(stage, "_mainPanel");
            var titleLabel = GetPrivateField<UILabel>(stage, "_titleLabel");
            var breadcrumbLabel = GetPrivateField<UILabel>(stage, "_breadcrumbLabel");
            var playbackProfileLabel = GetPrivateField<UILabel>(stage, "_playbackProfileLabel");
            var songListDisplay = GetPrivateField<SongListDisplay>(stage, "_songListDisplay");
            var statusPanel = GetPrivateField<SongStatusPanel>(stage, "_statusPanel");
            var playHistoryPanel = GetPrivateField<PlayHistoryPanel>(stage, "_playHistoryPanel");
            var previewImagePanel = GetPrivateField<PreviewImagePanel>(stage, "_previewImagePanel");

            Assert.NotNull(uiManager);
            Assert.NotNull(mainPanel);
            Assert.NotNull(titleLabel);
            Assert.NotNull(breadcrumbLabel);
            Assert.NotNull(playbackProfileLabel);
            Assert.NotNull(songListDisplay);
            Assert.NotNull(statusPanel);
            Assert.NotNull(playHistoryPanel);
            Assert.NotNull(previewImagePanel);
            Assert.Equal(Vector2.Zero, mainPanel!.Position);
            Assert.Equal(new Vector2(SongSelectionUILayout.SongListDisplay.Width, SongSelectionUILayout.SongListDisplay.Height), mainPanel.Size);
            Assert.Equal(Color.Black * SongSelectionUILayout.Background.MainPanelAlpha, mainPanel.BackgroundColor);
            Assert.Equal(PanelLayoutMode.Manual, mainPanel.LayoutMode);
            Assert.Equal("Song Selection", titleLabel!.Text);
            Assert.Equal(SongSelectionUILayout.UILabels.Title.Position, titleLabel.Position);
            Assert.Equal(SongSelectionUILayout.UILabels.Title.Size, titleLabel.Size);
            Assert.Equal(Color.White, titleLabel.TextColor);
            Assert.True(titleLabel.HasShadow);
            Assert.Equal(DTXMania.Game.Lib.UI.Components.TextAlignment.Left, titleLabel.HorizontalAlignment);
            Assert.Equal(string.Empty, breadcrumbLabel!.Text);
            Assert.Equal(SongSelectionUILayout.UILabels.Breadcrumb.Position, breadcrumbLabel.Position);
            Assert.Equal(SongSelectionUILayout.UILabels.Breadcrumb.Size, breadcrumbLabel.Size);
            Assert.Equal(Color.Yellow, breadcrumbLabel.TextColor);
            Assert.True(breadcrumbLabel.HasShadow);
            Assert.Equal(DTXMania.Game.Lib.UI.Components.TextAlignment.Left, breadcrumbLabel.HorizontalAlignment);
            // UILabel.OnDraw skips null-font labels, so a missing font makes the breadcrumb invisible.
            Assert.Same(uiFontSprite, breadcrumbLabel.Font);
            Assert.Equal("PLAY 0.75x · PITCH +3 st", playbackProfileLabel!.Text);
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.Position,
                playbackProfileLabel.Position);
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.Size,
                playbackProfileLabel.Size);
            Assert.Equal(Color.LightGreen, playbackProfileLabel.TextColor);
            Assert.True(playbackProfileLabel.HasShadow);
            Assert.Equal(
                DTXMania.Game.Lib.UI.Components.TextAlignment.Left,
                playbackProfileLabel.HorizontalAlignment);
            Assert.Same(uiFont.Object, songListDisplay!.ManagedFont);
            Assert.Equal(SongSelectionUILayout.SongListDisplay.Position, songListDisplay.Position);
            Assert.Equal(SongSelectionUILayout.SongListDisplay.Size, songListDisplay.Size);
            Assert.Equal(75, songListDisplay.PlaySpeedPercent);
            Assert.False(statusPanel!.Visible);
            Assert.Equal(75, statusPanel.PlaySpeedPercent);
            Assert.False(playHistoryPanel!.Visible);
            Assert.Same(uiFont.Object, playHistoryPanel.ManagedFont);
            Assert.Equal(75, playHistoryPanel.PlaySpeedPercent);
            Assert.True(previewImagePanel!.Visible);
            Assert.Empty(previewImagePanel.ActiveSongRootPaths);
            // The NX components sit in one container, which the CX Neon view hides.
            Assert.Equal(2, mainPanel.Children.Count);
            var nxPanel = Assert.IsType<UIPanel>(mainPanel.Children[0]);
            Assert.True(nxPanel.Visible);
            Assert.Equal(7, nxPanel.Children.Count);
            Assert.Same(titleLabel, nxPanel.Children[0]);
            Assert.Same(songListDisplay, nxPanel.Children[1]);
            // The breadcrumb must draw above the full-screen song-list wash; the profile
            // label and breadcrumb both sit after the list for that reason.
            Assert.Same(breadcrumbLabel, nxPanel.Children[2]);
            Assert.Same(statusPanel, nxPanel.Children[3]);
            Assert.Same(playHistoryPanel, nxPanel.Children[4]);
            Assert.Same(previewImagePanel, nxPanel.Children[5]);
            Assert.Same(playbackProfileLabel, nxPanel.Children[6]);
            Assert.Same(GetPrivateField<QuickSettingsPopup>(stage, "_quickSettingsPopup"), mainPanel.Children[1]);
            Assert.True(mainPanel.IsActive);
            Assert.Single(uiManager.RootContainers);
            Assert.Same(mainPanel, uiManager.RootContainers[0]);
            Assert.Same(mainPanel, uiManager.FocusedContainer);
        }

        [Fact]
        public void InitializeUI_WhenTextInputSourceAvailable_ShouldCreateSearchFilterModal()
        {
            // When IStageGame.GetTextInputSource returns a live source (non-headless environment),
            // InitializeUI should enter the textInputSource != null branch, create a
            // SongSearchFilterModal, wire its events, and add it to the main panel.
            var mockGame = new Mock<IStageGame>();
            var textInputSource = new Mock<ITextInputSource>();
            mockGame.SetupGet(g => g.GraphicsDevice).Returns((GraphicsDevice?)null);
            mockGame.Setup(g => g.GetTextInputSource()).Returns(textInputSource.Object);

            var stage = new SongSelectionStage(mockGame.Object);
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();

            var configData = new ConfigData();
            configData.SongRoots[0] = "SongsRoot";
            configManager.SetupGet(x => x.Config).Returns(configData);
            resourceManager.Setup(x => x.ResourceExists(It.IsAny<string>())).Returns(false);

            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_stageRenderTarget", null);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var searchFilterModal = GetPrivateField<SongSearchFilterModal>(stage, "_searchFilterModal");
            var storedTextInputSource = GetPrivateField<ITextInputSource>(stage, "_textInputSource");
            var mainPanel = GetPrivateField<UIPanel>(stage, "_mainPanel");

            Assert.NotNull(searchFilterModal);
            Assert.Same(textInputSource.Object, storedTextInputSource);
            // The modal sits above the NX components' container, below Quick Settings.
            Assert.Equal(3, mainPanel!.Children.Count);
            Assert.IsType<UIPanel>(mainPanel.Children[0]);
            Assert.Same(searchFilterModal, mainPanel.Children[1]);
            Assert.Same(GetPrivateField<QuickSettingsPopup>(stage, "_quickSettingsPopup"), mainPanel.Children[2]);
        }

        [Theory]
        [InlineData(50, -12, "PLAY 0.50x · PITCH -12 st")]
        [InlineData(75, 3, "PLAY 0.75x · PITCH +3 st")]
        [InlineData(100, 0, "PLAY 1.00x · PITCH 0 st")]
        [InlineData(150, 12, "PLAY 1.50x · PITCH +12 st")]
        public void CreatePlaybackProfileText_ShouldUseExactInvariantFormat(
            int playSpeedPercent,
            int pitchSemitones,
            string expected)
        {
            Assert.Equal(
                expected,
                SongSelectionStage.CreatePlaybackProfileText(
                    playSpeedPercent,
                    pitchSemitones));
        }

        [Fact]
        public void CreatePlaybackProfileText_WhenCultureUsesDecimalComma_ShouldRemainInvariant()
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

                Assert.Equal(
                    "PLAY 0.75x · PITCH +3 st",
                    SongSelectionStage.CreatePlaybackProfileText(75, 3));
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Fact]
        public void SynchronizeActivePlaySpeed_WhenConfigChanges_ShouldRefreshProfileLabel()
        {
            var stage = CreateStage();
            var config = new ConfigData
            {
                PlaySpeedPercent = 75,
                PitchSemitones = 3
            };
            var configManager = new Mock<IConfigManager>();
            // The field is typed to the caption subclass (it owns CaptionScale);
            // a plain UILabel would not satisfy the field's runtime type.
            var profileLabel = new SongSelectionStage.PlaybackProfileLabel();
            configManager.SetupGet(x => x.Config).Returns(config);
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_playbackProfileLabel", profileLabel);

            InvokePrivateMethod(stage, "SynchronizeActivePlaySpeed");
            Assert.Equal("PLAY 0.75x · PITCH +3 st", profileLabel.Text);
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.Size,
                profileLabel.Size);

            config.PlaySpeedPercent = 150;
            config.PitchSemitones = -12;
            InvokePrivateMethod(stage, "SynchronizeActivePlaySpeed");

            Assert.Equal("PLAY 1.50x · PITCH -12 st", profileLabel.Text);
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.Size,
                profileLabel.Size);
        }

        // HPA-736: the playback caption prefers the theme's mono role face at
        // native scale; without one (or when it cannot cover the middle dot the
        // fixed text always contains) it keeps the shared UI font at 0.9.

        private static SongSelectionStage CreateStageForInitializeUI(
            Mock<IResourceManager> resourceManager,
            Mock<IConfigManager> configManager,
            Mock<IFont> uiFont,
            out SpriteFont uiFontSprite,
            Func<Microsoft.Xna.Framework.Input.MouseState>? mouseStateProvider = null)
        {
            var game = CreateGame();
            SetPrivateField(game, "_graphicsDeviceService", new StubGraphicsDeviceService());

            var stage = CreateStage(game, mouseStateProvider);
            uiFontSprite = CreateHeadlessSpriteFont();
            uiFont.SetupGet(f => f.SpriteFont).Returns(uiFontSprite);

            var configData = new ConfigData
            {
                PlaySpeedPercent = 75,
                PitchSemitones = 3
            };
            configData.SongRoots[0] = "SongsRoot";
            configManager.SetupGet(x => x.Config).Returns(configData);
            resourceManager.Setup(x => x.ResourceExists(It.IsAny<string>())).Returns(false);

            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_stageRenderTarget", null);
            // Activate assigns _font before calling InitializeUI; the profile
            // label's serif fallback reads the field, not the parameter.
            SetPrivateField(stage, "_font", uiFont.Object);
            return stage;
        }

        [Fact]
        public void InitializeUI_WhenPlaybackProfileFontCovers_ShouldUseMonoFaceAtNativeScale()
        {
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            var stage = CreateStageForInitializeUI(resourceManager, configManager, uiFont, out var uiFontSprite);
            var monoSprite = CreateHeadlessSpriteFont();
            var profileFont = new Mock<IFont>();
            profileFont.SetupGet(f => f.SpriteFont).Returns(monoSprite);
            profileFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            SetPrivateField(stage, "_playbackProfileFont", profileFont.Object);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var label = GetPrivateField<SongSelectionStage.PlaybackProfileLabel>(
                stage, "_playbackProfileLabel");
            Assert.NotNull(label);
            Assert.Same(monoSprite, label!.Font);
            Assert.Equal(1f, label.CaptionScale);
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.Size,
                label.Size);
        }

        [Fact]
        public void InitializeUI_WhenPlaybackProfileFontMissing_ShouldKeepSharedFontAtLegacyScale()
        {
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            var stage = CreateStageForInitializeUI(resourceManager, configManager, uiFont, out var uiFontSprite);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var label = GetPrivateField<SongSelectionStage.PlaybackProfileLabel>(
                stage, "_playbackProfileLabel");
            Assert.NotNull(label);
            Assert.Same(uiFontSprite, label!.Font);
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.TextScale,
                label.CaptionScale);
        }

        // HPA-1165: corner-tab skin art for InitializeUI tests. The header probe goes
        // through TryLoadTexture (SongListDisplay probes it for HasListHeader); the four
        // tab files load through LoadOptionalTexture (SongSelectionCornerTabs.TryLoad).
        private static readonly string[] CornerTabPaths =
        {
            TexturePath.SongListTabAll,
            TexturePath.SongListTabRecent,
            TexturePath.SongListTabBookmarks,
            TexturePath.SongListTabCursor,
        };

        private static Mock<ITexture> CreateTabTextureMock(string path)
        {
            var texture = new Mock<ITexture>();
            texture.SetupGet(t => t.SourcePath).Returns(path);
            texture.SetupGet(t => t.Width).Returns(72);
            texture.SetupGet(t => t.Height).Returns(63);
            return texture;
        }

        /// <summary>
        /// Sets up the four tab files as loadable; headerDecodes controls whether the
        /// song-list header probe succeeds (hasListHeader) or reports an undecodable
        /// file (failed probe with the 1x1 fallback in the out slot).
        /// </summary>
        private static void SetupCornerTabSkinArt(Mock<IResourceManager> resourceManager, bool headerDecodes)
        {
            var header = CreateTabTextureMock(TexturePath.SongListHeaderPanel);
            header.SetupGet(t => t.Width).Returns(1280);
            header.SetupGet(t => t.Height).Returns(500);
            ITexture headerTexture = header.Object;
            resourceManager
                .Setup(r => r.TryLoadTexture(TexturePath.SongListHeaderPanel, out It.Ref<ITexture>.IsAny))
                .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
                {
                    outTexture = headerTexture;
                }))
                .Returns(headerDecodes);
            foreach (var path in CornerTabPaths)
            {
                var texture = CreateTabTextureMock(path);
                ITexture textureObject = texture.Object;
                resourceManager.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                    .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
                    {
                        outTexture = textureObject;
                    }))
                    .Returns(true);
            }
        }

        // Moq requires a void delegate with parameter types matching the set-up method
        // (the out slot is assigned inside the callback; the return comes from Returns).
        private delegate void TryLoadTextureOut(string path, out ITexture texture);

        private static SongSelectionCornerTabs CreateLoadedCornerTabs()
        {
            var resources = new Mock<IResourceManager>();
            foreach (var path in CornerTabPaths)
            {
                var texture = CreateTabTextureMock(path);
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
        public void InitializeUI_WhenSkinShipsHeaderAndAllTabs_ShouldLoadCornerTabsAndUseDefaultCaptionPosition()
        {
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            var stage = CreateStageForInitializeUI(resourceManager, configManager, uiFont, out _);
            SetupCornerTabSkinArt(resourceManager, headerDecodes: true);
            resourceManager.SetupGet(r => r.CurrentTheme)
                .Returns(SkinTheme.Parse(new[] { "SongSelect.ShowTabs=true" }));

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var control = GetPrivateField<SongSelectionCornerTabs?>(stage, "_cornerTabs");
            Assert.NotNull(control);
            // ShowTabs=true no longer moves the playback caption onto the tab strip
            // when the corner-tab control is loaded.
            var label = GetPrivateField<SongSelectionStage.PlaybackProfileLabel>(
                stage, "_playbackProfileLabel");
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.Position,
                label!.Position);
        }

        [Fact]
        public void InitializeUI_SecondCall_ShouldReleaseThePreviousCornerTabControl()
        {
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            var stage = CreateStageForInitializeUI(resourceManager, configManager, uiFont, out _);
            var textures = CornerTabPaths.ToDictionary(
                path => path, path => CreateTabTextureMock(path));
            ITexture headerTexture = CreateTabTextureMock(TexturePath.SongListHeaderPanel).Object;
            resourceManager
                .Setup(r => r.TryLoadTexture(TexturePath.SongListHeaderPanel, out It.Ref<ITexture>.IsAny))
                .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
                {
                    outTexture = headerTexture;
                }))
                .Returns(true);
            foreach (var path in CornerTabPaths)
            {
                var texture = textures[path];
                ITexture textureObject = texture.Object;
                resourceManager.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                    .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
                    {
                        outTexture = textureObject;
                    }))
                    .Returns(true);
            }

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);
            var first = GetPrivateField<SongSelectionCornerTabs?>(stage, "_cornerTabs");
            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);
            var second = GetPrivateField<SongSelectionCornerTabs?>(stage, "_cornerTabs");

            Assert.NotSame(first, second);
            // The replaced control released every texture it held, exactly once.
            foreach (var texture in textures.Values)
                texture.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void Deactivate_WithCornerTabsLoaded_ShouldReleaseAndClearTheControl()
        {
            var stage = CreateStage();
            var resources = new Mock<IResourceManager>();
            var textures = CornerTabPaths.ToDictionary(
                path => path, path => CreateTabTextureMock(path));
            foreach (var path in CornerTabPaths)
            {
                var texture = textures[path];
                ITexture textureObject = texture.Object;
                resources.Setup(r => r.TryLoadTexture(path, out It.Ref<ITexture>.IsAny))
                    .Callback(new TryLoadTextureOut((string _, out ITexture outTexture) =>
                    {
                        outTexture = textureObject;
                    }))
                    .Returns(true);
            }
            SetPrivateField(stage, "_cornerTabs",
                SongSelectionCornerTabs.TryLoad(resources.Object, hasListHeader: true));

            stage.Deactivate();

            foreach (var texture in textures.Values)
                texture.Verify(t => t.RemoveReference(), Times.Once);
            Assert.Null(GetPrivateField<SongSelectionCornerTabs?>(stage, "_cornerTabs"));
        }

        // HPA-1165 review: with the header undecodable the control must not load, so the
        // text strip follows SongSelect.ShowTabs again and no click target exists — a
        // press over the INACTIVE Recent icon must do nothing (a press over the active
        // All icon would be a no-op even if click targets erroneously existed). Strip and
        // caption are asserted through the pure helper/position seam: a real draw needs
        // a graphics device.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void InitializeUI_WhenHeaderExistsButCannotBeDecoded_ShouldNotLoadCornerTabsOrClickTargets(
            bool showTabs)
        {
            var theme = showTabs
                ? SkinTheme.Parse(new[] { "SongSelect.ShowTabs=true", "SongSelect.TabsX=600" })
                : SkinTheme.Empty;
            var mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: false);
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            var stage = CreateStageForInitializeUI(resourceManager, configManager, uiFont, out _,
                () => mouseState);
            if (showTabs)
                resourceManager.SetupGet(r => r.CurrentTheme).Returns(theme);
            // The header file exists but cannot be decoded (failed probe, fallback in the
            // out slot); the four tab images themselves load fine.
            SetupCornerTabSkinArt(resourceManager, headerDecodes: false);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            Assert.Null(GetPrivateField<SongSelectionCornerTabs?>(stage, "_cornerTabs"));

            // Failed header means no corner-tab control: the text strip decision follows
            // SongSelect.ShowTabs again...
            Assert.Equal(showTabs, SongSelectionStage.ShouldDrawTextTabStrip(theme, hasCornerTabs: false));
            // ...and so does the playback caption position (no control to reserve the spot).
            var label = GetPrivateField<SongSelectionStage.PlaybackProfileLabel>(
                stage, "_playbackProfileLabel");
            Assert.NotNull(label);
            if (showTabs)
                Assert.True(label!.Position.X > 600f, $"caption should move onto the tab strip, was {label.Position}");
            else
                Assert.Equal(
                    SongSelectionUILayout.UILabels.PlaybackProfile.Position,
                    label!.Position);

            // No click targets: a press over the INACTIVE Recent icon does nothing.
            SetPrivateField(stage, "_inputManager", new DTXMania.Test.Helpers.FakeInputManager());
            var cursorSound = new Mock<ISound>();
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");

            var telemetry = new DTXMania.Game.Lib.GameTelemetrySnapshot();
            stage.PopulateTelemetry(telemetry);
            Assert.Equal(SongSelectionTab.AllSongs.ToString(), telemetry.SongSelectTab);
            cursorSound.Verify(
                x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume),
                Times.Never);
        }

        [Fact]
        public void InitializeUI_WhenPlaybackProfileFontCannotCover_ShouldKeepSharedFont()
        {
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            var stage = CreateStageForInitializeUI(resourceManager, configManager, uiFont, out var uiFontSprite);
            var profileFont = new Mock<IFont>();
            profileFont.SetupGet(f => f.SpriteFont).Returns(CreateHeadlessSpriteFont());
            profileFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
            SetPrivateField(stage, "_playbackProfileFont", profileFont.Object);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var label = GetPrivateField<SongSelectionStage.PlaybackProfileLabel>(
                stage, "_playbackProfileLabel");
            Assert.NotNull(label);
            Assert.Same(uiFontSprite, label!.Font);
            Assert.Equal(
                SongSelectionUILayout.UILabels.PlaybackProfile.TextScale,
                label.CaptionScale);
        }

        // HPA-736 fix: the caption's layout measurement must match the scaled
        // ink DrawText emits — auto-size, alignment and the shadow offset all
        // derive from MeasureText, which PlaybackProfileLabel scales by
        // CaptionScale.

        private sealed class RecordingPlaybackProfileLabel : SongSelectionStage.PlaybackProfileLabel
        {
            public List<(string Text, Vector2 Position, Color Color)> DrawCalls { get; } = new();

            protected override void DrawText(
                SpriteBatch spriteBatch, SpriteFont font, string text, Vector2 position, Color color)
                => DrawCalls.Add((text, position, color));
        }

        [Fact]
        public void PlaybackProfileLabel_WhenCaptionScaled_AutoSizeShouldUseScaledMeasure()
        {
            var font = CreateHeadlessSpriteFont();
            var label = new SongSelectionStage.PlaybackProfileLabel
            {
                Font = font,
                CaptionScale = 0.9f
            };
            label.Text = "PLAY 1.50x · PITCH +12 st";

            var expected = font.MeasureString(label.Text) * 0.9f;
            Assert.Equal(expected.X, label.Size.X, 3);
            Assert.Equal(expected.Y, label.Size.Y, 3);
        }

        [Fact]
        public void PlaybackProfileLabel_WhenCaptionScaled_ShouldPositionShadowAndTextFromScaledMeasure()
        {
            var font = CreateHeadlessSpriteFont();
            var label = new RecordingPlaybackProfileLabel
            {
                Font = font,
                Text = "PLAY 1.50x · PITCH +12 st",
                Position = new Vector2(130, 694),
                Size = SongSelectionUILayout.UILabels.PlaybackProfile.Size,
                HorizontalAlignment = DTXMania.Game.Lib.UI.Components.TextAlignment.Center,
                VerticalAlignment = DTXMania.Game.Lib.UI.Components.TextAlignment.Center,
                CaptionScale = 0.9f,
                HasShadow = true,
                ShadowOffset = new Vector2(2, 2),
                ShadowColor = Color.Black,
                TextColor = Color.White
            };
            label.Activate();

            label.Draw(CreateUninitializedSpriteBatch(), 0);

            // Centered on the band using the SCALED measure, not the raw one.
            var scaledSize = font.MeasureString(label.Text) * 0.9f;
            var bounds = new Rectangle(130, 694, 224, 24);
            var expected = new Vector2(
                bounds.X + (bounds.Width - scaledSize.X) / 2f,
                bounds.Y + (bounds.Height - scaledSize.Y) / 2f);

            Assert.Equal(2, label.DrawCalls.Count);
            Assert.Equal(label.Text, label.DrawCalls[0].Text);
            Assert.Equal(Color.Black, label.DrawCalls[0].Color);
            Assert.Equal(expected.X + 2f, label.DrawCalls[0].Position.X, 3);
            Assert.Equal(expected.Y + 2f, label.DrawCalls[0].Position.Y, 3);
            Assert.Equal(label.Text, label.DrawCalls[1].Text);
            Assert.Equal(Color.White, label.DrawCalls[1].Color);
            Assert.Equal(expected.X, label.DrawCalls[1].Position.X, 3);
            Assert.Equal(expected.Y, label.DrawCalls[1].Position.Y, 3);
        }

        [Fact]
        public void InitializeUI_ShouldForwardRoleFontsToSongListDisplay()
        {
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();
            var stage = CreateStageForInitializeUI(resourceManager, configManager, uiFont, out _);
            var barTitleFont = new Mock<IFont>();
            var artistFont = new Mock<IFont>();
            var songTitleFont = new Mock<IFont>();
            SetPrivateField(stage, "_barTitleFont", barTitleFont.Object);
            SetPrivateField(stage, "_artistFont", artistFont.Object);
            SetPrivateField(stage, "_songTitleFont", songTitleFont.Object);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var display = GetPrivateField<SongListDisplay>(stage, "_songListDisplay");
            Assert.NotNull(display);
            Assert.Same(barTitleFont.Object, display!.BarTitleFont);
            Assert.Same(artistFont.Object, display.ArtistFont);
            Assert.Same(songTitleFont.Object, display.SongTitleFont);
            // The shared UI font stays the managed fallback so uncovered
            // strings keep full CJK coverage.
            Assert.Same(uiFont.Object, display.ManagedFont);
        }

        [Fact]
        public void InitializeUI_WhenEnhancedRenderingInitializationSucceeds_ShouldEnableEnhancedRendering()
        {
            var game = CreateGame();
            SetPrivateField(game, "_graphicsDeviceService", new StubGraphicsDeviceService());

            var stage = CreateStage(game);
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();
            var uiFont = new Mock<IFont>();

            var configData = new ConfigData();
            configData.SongRoots[0] = "SongsRoot";
            configManager.SetupGet(x => x.Config).Returns(configData);
            resourceManager.Setup(x => x.ResourceExists(It.IsAny<string>())).Returns(false);

            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_stageRenderTarget", null);

            InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            var songListDisplay = GetPrivateField<SongListDisplay>(stage, "_songListDisplay");
            Assert.NotNull(songListDisplay);
            Assert.True(GetPrivateField<bool>(songListDisplay!, "_useEnhancedRendering"));
            Assert.Same(resourceManager.Object, GetPrivateField<IResourceManager>(songListDisplay!, "_resourceManager"));
        }

        [Fact]
        public void InitializeUI_WhenFontIsNull_ShouldStillCreateUiComponents()
        {
            var game = CreateGame();
            SetPrivateField(game, "_graphicsDeviceService", new StubGraphicsDeviceService());

            var stage = CreateStage(game);
            var resourceManager = new Mock<IResourceManager>();
            var configManager = new Mock<IConfigManager>();

            configManager.SetupGet(x => x.Config).Returns(new ConfigData());
            resourceManager.Setup(x => x.ResourceExists(It.IsAny<string>())).Returns(false);

            SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_stageRenderTarget", null);

            InvokePrivateMethod(stage, "InitializeUI", new object?[] { null! });

            Assert.Null(GetPrivateField<IFont>(GetPrivateField<SongListDisplay>(stage, "_songListDisplay")!, "_managedFont"));
            Assert.Null(GetPrivateField<object>(GetPrivateField<SongListDisplay>(stage, "_songListDisplay")!, "_font"));
            Assert.Null(GetPrivateField<object>(GetPrivateField<SongStatusPanel>(stage, "_statusPanel")!, "_managedFont"));
            Assert.Null(GetPrivateField<object>(GetPrivateField<SongStatusPanel>(stage, "_statusPanel")!, "_managedSmallFont"));
            Assert.NotNull(GetPrivateField<UIPanel>(stage, "_mainPanel"));
            Assert.True(GetPrivateField<UIPanel>(stage, "_mainPanel")!.IsActive);
        }

        [Fact]
        public void LoadNavigationSound_WhenNowLoadingFails_ShouldFallbackToDecideSound()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var cursor = new Mock<ISound>().Object;
            var fallback = new Mock<ISound>().Object;

            resourceManager.Setup(x => x.LoadSound("Sounds/Move.ogg")).Returns(cursor);
            resourceManager.Setup(x => x.LoadSound("Sounds/Now loading.ogg")).Throws(new InvalidOperationException("missing"));
            resourceManager.Setup(x => x.LoadSound("Sounds/Decide.ogg")).Returns(fallback);
            AttachResourceManager(stage, resourceManager.Object);

            InvokePrivateMethod(stage, "LoadNavigationSound");

            Assert.Same(cursor, GetPrivateField<ISound>(stage, "_cursorMoveSound"));
            Assert.Same(fallback, GetPrivateField<ISound>(stage, "_gameStartSound"));
        }

        [Fact]
        public void LoadNavigationSound_WhenAllLoadsFail_ShouldLeaveSoundsNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();

            resourceManager.Setup(x => x.LoadSound(It.IsAny<string>())).Throws(new InvalidOperationException("missing"));
            AttachResourceManager(stage, resourceManager.Object);

            InvokePrivateMethod(stage, "LoadNavigationSound");

            Assert.Null(GetPrivateField<ISound>(stage, "_cursorMoveSound"));
            Assert.Null(GetPrivateField<ISound>(stage, "_gameStartSound"));
        }

        [Fact]
        public void LoadNavigationSound_WhenCursorLoadFailsButNowLoadingSucceeds_ShouldKeepGameStartSound()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var nowLoading = new Mock<ISound>().Object;

            resourceManager.Setup(x => x.LoadSound("Sounds/Move.ogg")).Throws(new InvalidOperationException("cursor"));
            resourceManager.Setup(x => x.LoadSound("Sounds/Now loading.ogg")).Returns(nowLoading);
            AttachResourceManager(stage, resourceManager.Object);

            InvokePrivateMethod(stage, "LoadNavigationSound");

            Assert.Null(GetPrivateField<ISound>(stage, "_cursorMoveSound"));
            Assert.Same(nowLoading, GetPrivateField<ISound>(stage, "_gameStartSound"));
        }

        [Fact]
        public void LoadPreviewSound_WhenPreviewFileBlankOrMissing_ShouldNeverPlayIt()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var existingPreviewSound = new Mock<ISound>();
            var baseDir = CreateWorkspacePath("preview-load-noop");

            Directory.CreateDirectory(baseDir);
            try
            {
                AttachResourceManager(stage, resourceManager.Object);
                var armedPreviewPath = Path.Combine(baseDir, "armed.ogg");
                File.WriteAllText(armedPreviewPath, "armed");
                var existingPreviewSoundObj = existingPreviewSound.Object;
                resourceManager.Setup(x => x.TryLoadSound(armedPreviewPath, out existingPreviewSoundObj)).Returns(true);
                var armedSong = CreateScoreNode("Armed", chart: new SongChart
                {
                    FilePath = Path.Combine(baseDir, "armed.dtx"),
                    PreviewFile = "armed.ogg",
                    HasDrumChart = true,
                    DrumLevel = 20
                });
                InvokePrivateMethod(stage, "LoadPreviewSound", armedSong);
                RestPreview(stage);
                existingPreviewSound.Verify(x => x.CreateInstance(), Times.Once);

                // A blank preview reference is a no-op: the playing preview stays.
                InvokePrivateMethod(stage, "LoadPreviewSound", CreateScoreNode("Blank", chart: new SongChart
                {
                    FilePath = Path.Combine(baseDir, "blank.dtx"),
                    PreviewFile = "",
                    HasDrumChart = true,
                    DrumLevel = 20
                }));
                existingPreviewSound.Verify(x => x.RemoveReference(), Times.Never);

                // A missing file replaces the preview; its load finds nothing and stays silent.
                InvokePrivateMethod(stage, "LoadPreviewSound", CreateScoreNode("Missing", chart: new SongChart
                {
                    FilePath = Path.Combine(baseDir, "missing.dtx"),
                    PreviewFile = "missing.ogg",
                    HasDrumChart = true,
                    DrumLevel = 20
                }));

                existingPreviewSound.Verify(x => x.RemoveReference(), Times.Once);
                RestPreview(stage);
                Assert.False(GetPrivateField<SongSelectionPreviewController>(stage, "_previewController")!.HasLoadedSound);
                existingPreviewSound.Verify(x => x.CreateInstance(), Times.Once);
            }
            finally
            {
                if (Directory.Exists(baseDir))
                {
                    Directory.Delete(baseDir, true);
                }
            }
        }

        [Fact]
        public void CreateFallbackFont_WhenLoadSucceeds_ShouldReturnLoadedFont()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            var expectedFont = new Mock<IFont>().Object;

            resourceManager
                .Setup(x => x.LoadFont(
                    SongSelectionUILayout.Background.DefaultFontName,
                    SongSelectionUILayout.Background.DefaultFontSize,
                    FontStyle.Regular))
                .Returns(expectedFont);

            AttachResourceManager(stage, resourceManager.Object);

            var fallbackFont = InvokePrivateMethod<IFont?>(stage, "CreateFallbackFont");

            Assert.Same(expectedFont, fallbackFont);
        }

        [Fact]
        public void PlayCursorMoveSound_WhenPlayThrows_ShouldSwallowException()
        {
            var stage = CreateStage();
            var sound = new Mock<ISound>();
            sound.Setup(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume)).Throws(new InvalidOperationException("play"));
            SetPrivateField(stage, "_cursorMoveSound", sound.Object);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "PlayCursorMoveSound"));

            Assert.Null(ex);
        }

        [Fact]
        public void DrawTabBar_WhenFontAvailable_ShouldIterateAllTabsAndDrawEachLabel()
        {
            // Exercises the AllTabs cache + the tab-drawing loop. Uses a mock IFont so no
            // real SpriteFont/SpriteBatch graphics device is required.
            var stage = CreateStage();
            var font = new Mock<IFont>();
            font.Setup(x => x.MeasureString(It.IsAny<string>())).Returns(new Vector2(40f, 16f));
            SetPrivateField(stage, "_font", font.Object);
            var spriteBatch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));
            SetPrivateField(stage, "_spriteBatch", spriteBatch);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "DrawTabBar", spriteBatch));

            Assert.Null(ex);
            // Every tab label should have been measured and drawn exactly once.
            font.Verify(x => x.MeasureString(It.IsAny<string>()), Times.AtLeastOnce);
            font.Verify(
                x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()),
                Times.AtLeastOnce);
        }

        [Fact]
        public void PlayGameStartSound_WhenPlayThrows_ShouldSwallowException()
        {
            var stage = CreateStage();
            var sound = new Mock<ISound>();
            sound.Setup(x => x.Play(SongSelectionUILayout.Audio.GameStartSoundVolume)).Throws(new InvalidOperationException("play"));
            SetPrivateField(stage, "_gameStartSound", sound.Object);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "PlayGameStartSound"));

            Assert.Null(ex);
        }

        [Fact]
        public void CycleDifficulty_WhenNegativeAndOnlyOneDifficultyExists_ShouldKeepState()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var statusPanel = new SongStatusPanel();
            var song = CreateScoreNode("Only", CreateScores(2));

            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 2);
            display.CurrentDifficulty = 2;
            statusPanel.UpdateSongInfo(song, 2);

            InvokePrivateMethod(stage, "CycleDifficulty", -1);

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal(2, display.CurrentDifficulty);
            Assert.Equal(2, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
        }

        [Fact]
        public void LoadPreviewSound_WhenPathResolutionThrows_ShouldClearPreviewState()
        {
            var stage = CreateStage();
            var previewSound = new Mock<ISound>();
            var resourceManager = new Mock<IResourceManager>();
            var previewSoundObj = previewSound.Object;
            var armedPreviewPath = CreateWorkspacePath("armed.ogg");
            Directory.CreateDirectory(Path.GetDirectoryName(armedPreviewPath)!);
            File.WriteAllText(armedPreviewPath, "armed");
            resourceManager.Setup(x => x.TryLoadSound(armedPreviewPath, out previewSoundObj)).Returns(true);
            AttachResourceManager(stage, resourceManager.Object);
            var node = CreateScoreNode("Broken", chart: new SongChart
            {
                FilePath = CreateWorkspacePath("broken.dtx"),
                PreviewFile = "\0preview.ogg",
                HasDrumChart = true,
                DrumLevel = 20
            });

            // Hold a really loaded preview first.
            var armedSong = CreateScoreNode("Armed", chart: new SongChart
            {
                FilePath = Path.Combine(Path.GetDirectoryName(armedPreviewPath)!, "armed.dtx"),
                PreviewFile = Path.GetFileName(armedPreviewPath),
                HasDrumChart = true,
                DrumLevel = 20
            });
            InvokePrivateMethod(stage, "LoadPreviewSound", armedSong);
            RestPreview(stage);

            var ex = Record.Exception(() => InvokePrivateMethod(stage, "LoadPreviewSound", node));

            Assert.Null(ex);
            previewSound.Verify(x => x.RemoveReference(), Times.Once);

            // Nothing is pending: no further load or start afterwards.
            UpdateStage(stage, 1.5d);
            previewSound.Verify(x => x.CreateInstance(), Times.Once);
            resourceManager.Verify(x => x.TryLoadSound(It.IsAny<string>(), out It.Ref<ISound?>.IsAny), Times.Once);
        }

        [Fact]
        public void UpdatePhase_WhenFadeOutDurationElapsed_ShouldRemainInFadeOutPhase()
        {
            var stage = CreateStage();

            SetPrivateField(stage, "_selectionPhase", SongSelectionPhase.FadeOut);
            SetPrivateField(stage, "_currentPhase", StagePhase.FadeOut);
            SetPrivateField(stage, "_phaseStartTime", 0.0);
            SetPrivateField(stage, "_elapsedTime", SongSelectionUILayout.Timing.FadeOutDuration);

            InvokePrivateMethod(stage, "UpdatePhase", 0.0);

            Assert.Equal(SongSelectionPhase.FadeOut, GetPrivateField<SongSelectionPhase>(stage, "_selectionPhase"));
            Assert.Equal(StagePhase.FadeOut, stage.CurrentPhase);
            Assert.Equal(0.0, GetPrivateField<double>(stage, "_phaseStartTime"));
        }

        [Fact]
        public void Deactivate_WhenNoInitializationTask_ShouldReleaseResourcesAndDetachSharedInputManager()
        {
            var stage = CreateStage();
            var sharedInputManager = new TrackingInputManager();
            var headerTexture = new Mock<ITexture>();
            var footerTexture = new Mock<ITexture>();
            var previewSound = new Mock<ISound>();
            var cursorSound = new Mock<ISound>();
            var gameStartSound = new Mock<ISound>();

            SetPrivateField(stage, "_inputManager", sharedInputManager);
            SetPrivateField(stage, "_headerPanelTexture", headerTexture.Object);
            SetPrivateField(stage, "_footerPanelTexture", footerTexture.Object);
            // Hold a really loaded ordinary preview sound before teardown.
            var previewPath = CreateWorkspacePath("deactivate-previews", $"{Guid.NewGuid():N}.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
            File.WriteAllText(previewPath, "preview");
            var resourceManager = new Mock<IResourceManager>();
            var previewSoundObj = previewSound.Object;
            resourceManager.Setup(x => x.TryLoadSound(previewPath, out previewSoundObj)).Returns(true);
            AttachResourceManager(stage, resourceManager.Object);
            InvokePrivateMethod(stage, "LoadPreviewSound", CreateScoreNode("Song", chart: new SongChart
            {
                FilePath = Path.Combine(Path.GetDirectoryName(previewPath)!, "chart.dtx"),
                PreviewFile = Path.GetFileName(previewPath),
                HasDrumChart = true,
                DrumLevel = 20
            }));
            RestPreview(stage);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            SetPrivateField(stage, "_gameStartSound", gameStartSound.Object);
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            SetPrivateField(stage, "_selectionPhase", SongSelectionPhase.Normal);

            stage.Deactivate();

            // The shared manager is detached, never cleared or disposed by teardown.
            Assert.False(sharedInputManager.ClearPendingCommandsCalled);
            Assert.False(sharedInputManager.DisposeCalled);
            headerTexture.Verify(x => x.RemoveReference(), Times.Once);
            footerTexture.Verify(x => x.RemoveReference(), Times.Once);
            previewSound.Verify(x => x.RemoveReference(), Times.Once);
            cursorSound.Verify(x => x.RemoveReference(), Times.Once);
            gameStartSound.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(GetPrivateField<InputManager>(stage, "_inputManager"));
            Assert.Null(stage.BackgroundWork);
            Assert.Equal(StagePhase.Inactive, stage.CurrentPhase);
            Assert.Equal(SongSelectionPhase.Inactive, GetPrivateField<SongSelectionPhase>(stage, "_selectionPhase"));
        }

        // HPA-799: SongSelectionStage tears down UI, input and fonts in its Deactivate
        // override. The background scope must retire FIRST so queued callbacks drop
        // before any of those resources are disposed.
        [Fact]
        public void Deactivate_ShouldRetireBackgroundWorkBeforeTeardown()
        {
            var stage = CreateStage();
            var teardownLog = new List<string>();
            var headerTexture = new Mock<ITexture>();
            headerTexture
                .Setup(x => x.RemoveReference())
                .Callback(() => teardownLog.Add("texture-release"));
            var scope = stage.InstallTestBackgroundScope();
            var report = scope.Latest<long>(
                _ => teardownLog.Add("applied"),
                _ => teardownLog.Add("dropped"));
            report(1);

            SetPrivateField(stage, "_inputManager", new TrackingInputManager());
            SetPrivateField(stage, "_headerPanelTexture", headerTexture.Object);
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            stage.Deactivate();

            // The queued result was dropped during retirement — before the teardown
            // released stage resources — and never applied.
            Assert.Equal(new[] { "dropped", "texture-release" }, teardownLog);
            Assert.Null(stage.BackgroundWork);
        }

        [Fact]
        public void Deactivate_WhenBackgroundWorkPending_ShouldRetireScopeWithoutDisposingSharedInputManager()
        {
            var stage = CreateStage();
            var sharedInputManager = new TrackingInputManager();
            var scope = stage.InstallTestBackgroundScope();
            var applied = false;
            scope.Post(() => applied = true);

            SetPrivateField(stage, "_inputManager", sharedInputManager);
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            stage.Deactivate();

            // The shared input manager is untouched and the queued work can never apply.
            Assert.False(sharedInputManager.ClearPendingCommandsCalled);
            Assert.False(sharedInputManager.DisposeCalled);
            Assert.Null(stage.BackgroundWork);
            scope.Drain();
            Assert.False(applied);
        }

        [Fact]
        public void CreateFallbackFont_WhenFontLoadFailsAgain_ShouldReturnNull()
        {
            var stage = CreateStage();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .Setup(x => x.LoadFont(
                    SongSelectionUILayout.Background.DefaultFontName,
                    SongSelectionUILayout.Background.DefaultFontSize,
                    FontStyle.Regular))
                .Throws(new InvalidOperationException("font-failed"));

            AttachResourceManager(stage, resourceManager.Object);

            var fallbackFont = InvokePrivateMethod<IFont?>(stage, "CreateFallbackFont");

            Assert.Null(fallbackFont);
        }

        [Fact]
        public void HandleSongActivation_WhenRandomNodeProvided_ShouldSelectRandomPlayableSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var onlySong = CreateScoreNode("Only Song", songId: 55);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                CreateBoxNode("Folder"),
                onlySong
            });

            InvokePrivateMethod(stage, "HandleSongActivation", new SongListNode { Type = NodeType.Random, Title = "Random" });

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, onlySong))),
                Times.Once);
        }

        [Fact]
        public void SelectSong_WhenSongNodeIsNull_ShouldReturnWithoutTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "SelectSong", new object[] { null! });

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectSong_WhenNodeIsNotScore_ShouldReturnWithoutTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "SelectSong", new SongListNode { Type = NodeType.Box, Title = "Folder" });

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void HandleActivateInput_WhenBackBoxSelected_ShouldNavigateBack()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", new SongListNode { Type = NodeType.BackBox, Title = ".." });
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child Song") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!.Push(new SongListNode { Children = rootSongs, Title = "Root" });

            InvokePrivateMethod(stage, "HandleActivateInput");

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Same(rootSongs[0], display.CurrentList[0]);
        }

        [Fact]
        public void HandleInput_WhenInputManagerNull_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "HandleInput"));

            Assert.Null(exception);
        }

        [Fact]
        public void ProcessInputCommands_WhenInputManagerNull_ShouldReturnWithoutThrowing()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "ProcessInputCommands"));

            Assert.Null(exception);
        }

        [Fact]
        public void InitializeSongList_WhenLibraryAlreadyInitialized_ShouldPopulateCurrentAndDisplayedSongs()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var songManager = LibraryOf(stage);
            var rootSongs = GetPrivateField<List<SongListNode>>(songManager, "_rootSongs")!;
            var originalSongs = new List<SongListNode>(rootSongs);
            var originalInitialized = GetPrivateField<bool>(songManager, "_isInitialized");
            var song = CreateScoreNode("Initialized Song");

            try
            {
                AttachCoreUi(stage, display: display);
                rootSongs.Clear();
                rootSongs.Add(song);
                SetPrivateField(songManager, "_isInitialized", true);

                InvokePrivateMethod(stage, "InitializeSongList");

                Assert.Single(GetPrivateField<List<SongListNode>>(stage, "_currentSongList")!);
                Assert.Same(song, GetPrivateField<List<SongListNode>>(stage, "_currentSongList")![0]);
                Assert.Equal(2, display.CurrentList.Count);
                Assert.Same(song, display.CurrentList[0]);
                Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
                Assert.True(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));
            }
            finally
            {
                rootSongs.Clear();
                rootSongs.AddRange(originalSongs);
                SetPrivateField(songManager, "_isInitialized", originalInitialized);
            }
        }

        [Fact]
        public void InitializeSongList_WhenLibraryIsNotInitialized_ShouldKeepDisplayEmptyUntilScopeApplies()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var songManager = LibraryOf(stage);
            var rootSongs = GetPrivateField<List<SongListNode>>(songManager, "_rootSongs")!;
            var originalSongs = new List<SongListNode>(rootSongs);
            var originalInitialized = GetPrivateField<bool>(songManager, "_isInitialized");
            var song = CreateScoreNode("Deferred Song");

            try
            {
                AttachCoreUi(stage, display: display);
                rootSongs.Clear();
                rootSongs.Add(song);
                SetPrivateField(songManager, "_isInitialized", false);
                stage.InstallTestBackgroundScope();

                InvokePrivateMethod(stage, "InitializeSongList");

                // The scoped initializer defers to the next drain; the placeholder list
                // stays empty until then. The worker only queues its terminal, so keep
                // draining (as the game loop does) until the update thread applies it.
                Assert.False(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));
                Assert.Empty(GetPrivateField<List<SongListNode>>(stage, "_currentSongList")!);
                Assert.Empty(display.CurrentList);

                SpinWait.SpinUntil(
                    () =>
                    {
                        stage.BackgroundWork?.Drain();
                        return GetPrivateField<bool>(stage, "_libraryInitializationCompleted");
                    },
                    TimeSpan.FromSeconds(5));

                Assert.True(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));
                Assert.Single(GetPrivateField<List<SongListNode>>(stage, "_currentSongList")!);
            }
            finally
            {
                rootSongs.Clear();
                rootSongs.AddRange(originalSongs);
                SetPrivateField(songManager, "_isInitialized", originalInitialized);
            }
        }

        // HPA-799: normal active-stage completion flows through BaseStage.Update's scope
        // drain — exactly what the game loop does — not through a direct private call.
        [Fact]
        public void Update_WhenInitializerCompletes_ShouldApplyLibraryOnTheUpdateThread()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var songManager = LibraryOf(stage);
            var rootSongs = GetPrivateField<List<SongListNode>>(songManager, "_rootSongs")!;
            var originalSongs = new List<SongListNode>(rootSongs);
            var originalActiveRoots = GetPrivateField<string[]>(songManager, "_currentSearchPaths")!;
            var originalVersion = GetPrivateField<long>(songManager, "_publicationVersion");
            var originalInitialized = GetPrivateField<bool>(songManager, "_isInitialized");

            try
            {
                AttachCoreUi(stage, display: display);
                rootSongs.Clear();
                rootSongs.Add(CreateScoreNode("Via Update"));
                SetPrivateField(songManager, "_currentSearchPaths", Array.Empty<string>());
                SetPrivateField(songManager, "_publicationVersion", 43L);
                SetPrivateField(songManager, "_isInitialized", false);
                stage.InstallTestBackgroundScope();
                SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

                InvokePrivateMethod(stage, "InitializeSongList");
                Assert.False(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));

                // The worker only queues its terminal; keep driving Update (one pass per
                // game frame drains the scope and applies the projection) until it lands.
                SpinWait.SpinUntil(
                    () =>
                    {
                        stage.Update(0.016);
                        return GetPrivateField<bool>(stage, "_libraryInitializationCompleted");
                    },
                    TimeSpan.FromSeconds(5));

                Assert.True(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));
                Assert.Single(GetPrivateField<List<SongListNode>>(stage, "_currentSongList")!);
                Assert.Equal(2, display.CurrentList.Count);
                Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
            }
            finally
            {
                rootSongs.Clear();
                rootSongs.AddRange(originalSongs);
                SetPrivateField(songManager, "_currentSearchPaths", originalActiveRoots);
                SetPrivateField(songManager, "_publicationVersion", originalVersion);
                SetPrivateField(songManager, "_isInitialized", originalInitialized);
            }
        }

        // HPA-802 final review: drive the stage's REAL update loop instead of the
        // preview controller directly — OnUpdate forwards the same delta to the
        // controller, so the stage→controller wiring under test actually executes.
        // The BaseStage phase gate requires a live (non-Inactive) stage.
        private static void UpdateStage(SongSelectionStage stage, double deltaTime)
        {
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            stage.Update(deltaTime);
        }

        private static void AttachResourceManager(SongSelectionStage stage, IResourceManager resourceManager)
        {
            SetPrivateField(stage, "_resourceManager", resourceManager);
        }

        // No bundled skin shows the folder caption; a skin may opt in with this key.
        private static readonly ISkinTheme BreadcrumbTheme =
            SkinTheme.Parse(new[] { "SongSelect.ShowBreadcrumb=true" });

        private static void ShowBreadcrumbs(SongSelectionStage stage)
        {
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(x => x.CurrentTheme).Returns(BreadcrumbTheme);
            AttachResourceManager(stage, resourceManager.Object);
        }

        private static SongListNode CreateScoreNode(
            string title,
            SongScore[]? scores = null,
            int? songId = null,
            SongChart? chart = null)
        {
            scores ??= CreateScores(0);

            // Score slots fill contiguously from the song's slot charts, so the
            // node needs one drum chart per score position a test can select;
            // with fewer charts the effective-slot lookup (HPA-732) collapses
            // every cursor onto the final chart's slot.
            var slotCount = 1;
            for (var i = scores.Length - 1; i >= 0; i--)
            {
                if (scores[i] != null)
                {
                    slotCount = i + 1;
                    break;
                }
            }

            var charts = new List<SongChart>(slotCount)
            {
                chart ?? new SongChart
                {
                    FilePath = CreateWorkspacePath("charts", $"{Guid.NewGuid():N}.dtx"),
                    HasDrumChart = true,
                    DrumLevel = 35
                }
            };
            for (var i = 1; i < slotCount; i++)
            {
                charts.Add(new SongChart
                {
                    FilePath = CreateWorkspacePath("charts", $"{Guid.NewGuid():N}.dtx"),
                    HasDrumChart = true,
                    DrumLevel = charts[0].DrumLevel + 10 * i
                });
            }

            var song = new SongEntity
            {
                Title = title,
                Artist = "Test Artist",
                Charts = charts
            };
            foreach (var songChart in charts)
            {
                songChart.Song = song;
            }

            return new SongListNode
            {
                Type = NodeType.Score,
                Title = title,
                Scores = scores,
                DatabaseSong = song,
                DatabaseChart = charts[0],
                DatabaseSongId = songId
            };
        }

        private static SongListNode CreateBoxNode(string title, params SongListNode[] children)
        {
            return new SongListNode
            {
                Type = NodeType.Box,
                Title = title,
                Children = new List<SongListNode>(children)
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

        private static string CreateWorkspacePath(params string[] parts)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "TestResults", "song-selection-stage-logic");
            Directory.CreateDirectory(path);
            foreach (var part in parts)
            {
                path = Path.Combine(path, part);
            }

            return path;
        }

        private sealed class QueuedInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            public void Enqueue(InputCommand command)
            {
                EnqueueCommand(command);
            }
        }

        private sealed class UpdatingQueuedInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            public bool UpdateCalled { get; private set; }

            public void Enqueue(InputCommand command)
            {
                EnqueueCommand(command);
            }

            public override void Update(double deltaTime = 0)
            {
                UpdateCalled = true;
                base.Update(deltaTime);
            }
        }

        private sealed class TrackingInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            public bool ClearPendingCommandsCalled { get; private set; }

            public bool DisposeCalled { get; private set; }

            public override void ClearPendingCommands()
            {
                ClearPendingCommandsCalled = true;
                base.ClearPendingCommands();
            }

            protected override void Dispose(bool disposing)
            {
                DisposeCalled = true;
                base.Dispose(disposing);
            }
        }

        private sealed class StubGraphicsDeviceService : IGraphicsDeviceService
        {
            public GraphicsDevice GraphicsDevice { get; } = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));

            public event EventHandler<EventArgs>? DeviceCreated;
            public event EventHandler<EventArgs>? DeviceDisposing;
            public event EventHandler<EventArgs>? DeviceReset;
            public event EventHandler<EventArgs>? DeviceResetting;
        }

        [Fact]
        public void HandleInput_WithNonNullInputManager_ShouldDelegateToProcessInputCommands()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var inputManager = new QueuedInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager);
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            InvokePrivateMethod(stage, "HandleInput");
            display.FinishScroll();

            Assert.Equal("B", display.SelectedSong!.Title);
        }

        [Fact]
        public void HandleInput_WhenInputManagerNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "HandleInput"));

            Assert.Null(exception);
        }

        [Fact]
        public void ProcessInputCommands_WithQueuedCommands_ShouldExecuteAll()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B"), CreateScoreNode("C")]
            };
            var inputManager = new QueuedInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager);
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            InvokePrivateMethod(stage, "ProcessInputCommands");
            display.FinishScroll();

            Assert.Equal("C", display.SelectedSong!.Title);
            Assert.Null(inputManager.GetNextCommand());
        }

        [Fact]
        public void ProcessInputCommands_WhenInputManagerNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "ProcessInputCommands"));

            Assert.Null(exception);
        }

        [Fact]
        public void ExecuteInputCommand_MoveUp_ShouldNavigatePrevious()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var cursorSound = new Mock<ISound>();

            AttachCoreUi(stage, display: display);
            display.SelectedIndex = 1;
            SetPrivateField(stage, "_elapsedTime", 5.0);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveUp, 0.0));
            display.FinishScroll();

            Assert.Equal("A", display.SelectedSong!.Title);
            Assert.Equal(5.0, GetPrivateField<double>(stage, "_lastNavigationTime"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_MoveDown_ShouldNavigateNext()
        {
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var cursorSound = new Mock<ISound>();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_elapsedTime", 3.0);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveDown, 0.0));
            display.FinishScroll();

            Assert.Equal("B", display.SelectedSong!.Title);
            Assert.Equal(3.0, GetPrivateField<double>(stage, "_lastNavigationTime"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_MoveLeft_ShouldCycleDifficultyBackward()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(0, 2, 4));
            var display = new SongListDisplay { CurrentList = [song] };
            var statusPanel = new SongStatusPanel();
            var cursorSound = new Mock<ISound>();

            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 4);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            display.CurrentDifficulty = 4;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveLeft, 0.0));

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal(2, display.CurrentDifficulty);
            Assert.Equal(2, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_MoveRight_ShouldCycleDifficultyForward()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(0, 2));
            var display = new SongListDisplay { CurrentList = [song] };
            var statusPanel = new SongStatusPanel();
            var cursorSound = new Mock<ISound>();

            display.DifficultyChanged += (sender, e) => InvokePrivateMethod(stage, "OnDifficultyChanged", sender!, e);

            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 0);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            display.CurrentDifficulty = 0;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveRight, 0.0));

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal(2, display.CurrentDifficulty);
            Assert.Equal(2, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Theory]
        [InlineData(1.3, 2)] // two hits within 0.5 s
        [InlineData(1.6, 0)] // too far apart
        public void HandlePadLaneHit_HiHatTwice_StepsDifficulty(double secondHitTime, int expectedDifficulty)
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(0, 2));
            var display = new SongListDisplay { CurrentList = [song] };

            display.DifficultyChanged += (sender, e) => InvokePrivateMethod(stage, "OnDifficultyChanged", sender!, e);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 0);
            display.CurrentDifficulty = 0;

            SetPrivateField(stage, "_elapsedTime", 1.0);
            InvokePrivateMethod(stage, "HandlePadLaneHit", (int)PerformanceUILayout.LaneType.HH);
            Assert.Equal(0, GetPrivateField<int>(stage, "_currentDifficulty")); // one hit does nothing

            SetPrivateField(stage, "_elapsedTime", secondHitTime);
            InvokePrivateMethod(stage, "HandlePadLaneHit", (int)PerformanceUILayout.LaneType.HH);

            Assert.Equal(expectedDifficulty, GetPrivateField<int>(stage, "_currentDifficulty"));
        }

        [Fact]
        public void HandlePadLaneHit_BassDrumTwice_TogglesQuickSettings()
        {
            var stage = CreateStage();
            var popup = new QuickSettingsPopup();
            SetPrivateField(stage, "_quickSettingsPopup", popup);
            SetPrivateField(stage, "_configManager", new ConfigManager());
            int bassDrum = (int)PerformanceUILayout.LaneType.DB;

            SetPrivateField(stage, "_elapsedTime", 1.0);
            InvokePrivateMethod(stage, "HandlePadLaneHit", bassDrum);
            Assert.False(popup.IsOpen);

            SetPrivateField(stage, "_elapsedTime", 1.2);
            InvokePrivateMethod(stage, "HandlePadLaneHit", bassDrum);
            Assert.True(popup.IsOpen);

            // A third quick hit starts a new double hit instead of closing straight away.
            SetPrivateField(stage, "_elapsedTime", 1.4);
            InvokePrivateMethod(stage, "HandlePadLaneHit", bassDrum);
            Assert.True(popup.IsOpen);

            SetPrivateField(stage, "_elapsedTime", 1.6);
            InvokePrivateMethod(stage, "HandlePadLaneHit", bassDrum);
            Assert.False(popup.IsOpen);
        }

        [Fact]
        public void HandlePadLaneHit_HitFromPreviousVisit_DoesNotPairAfterClockRestart()
        {
            var stage = CreateStage();
            var popup = new QuickSettingsPopup();
            SetPrivateField(stage, "_quickSettingsPopup", popup);
            SetPrivateField(stage, "_configManager", new ConfigManager());
            int bassDrum = (int)PerformanceUILayout.LaneType.DB;

            // A bass drum hit late in the last visit, then the stage clock restarts at 0.
            SetPrivateField(stage, "_lastDoubleHitPadLane", bassDrum);
            SetPrivateField(stage, "_lastDoubleHitPadTime", 30.0);
            SetPrivateField(stage, "_elapsedTime", 1.0);

            InvokePrivateMethod(stage, "HandlePadLaneHit", bassDrum);

            Assert.False(popup.IsOpen);
        }

        [Fact]
        public void OnQuickSettingsClosed_SavesConfigAndClearsQueuedInput()
        {
            var stage = CreateStage();
            var inputManager = new QueuedInputManager();
            var config = new Mock<IConfigManager>();
            config.SetupGet(x => x.Config).Returns(new ConfigData());
            config.Setup(x => x.FlushPendingSave()).Throws(new IOException("disk full"));
            AttachCoreUi(stage);
            SetPrivateField(stage, "_configManager", config.Object);
            SetPrivateField(stage, "_inputManager", inputManager);
            inputManager.Enqueue(new InputCommand(InputCommandType.Back, 0.0));

            // A failed save is logged, never thrown into the input loop.
            InvokePrivateMethod(stage, "OnQuickSettingsClosed", null!, EventArgs.Empty);

            config.Verify(x => x.FlushPendingSave(), Times.Once);
            Assert.Null(inputManager.GetNextCommand());
        }

        [Fact]
        public void HandlePadLaneHit_BassDrumTwiceWithoutConfig_LeavesQuickSettingsClosed()
        {
            var stage = CreateStage();
            var popup = new QuickSettingsPopup();
            SetPrivateField(stage, "_quickSettingsPopup", popup);
            SetPrivateField(stage, "_configManager", null);
            int bassDrum = (int)PerformanceUILayout.LaneType.DB;

            SetPrivateField(stage, "_elapsedTime", 1.0);
            InvokePrivateMethod(stage, "HandlePadLaneHit", bassDrum);
            SetPrivateField(stage, "_elapsedTime", 1.1);
            InvokePrivateMethod(stage, "HandlePadLaneHit", bassDrum);

            Assert.False(popup.IsOpen);
        }

        // Tests that need the tabs owner build the stage through the constructor factory
        // seam and KEEP the instance — no owner-field reflection (HPA-802 review).

        [Fact]
        public void OnPadLaneHit_OnPadRelease_DoesNothing()
        {
            var (stage, tabs) = CreateStageWithTabs();
            AttachCoreUi(stage);
            tabs.SetActiveTabQuiet(SongSelectionTab.AllSongs);

            var release = new LaneHitEventArgs(7, new DTXMania.Game.Lib.Input.ButtonState("MIDI.43", false));
            InvokePrivateMethod(stage, "OnPadLaneHit", stage, release);

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
        }

        [Fact]
        public void IsOverlayOpen_TracksQuickSettings()
        {
            var stage = CreateStage();
            var popup = new QuickSettingsPopup();
            SetPrivateField(stage, "_quickSettingsPopup", popup);
            var isOverlayOpen = typeof(SongSelectionStage).GetProperty("IsOverlayOpen",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

            Assert.False((bool)isOverlayOpen.GetValue(stage)!);
            popup.Open(Array.Empty<IConfigItem>());
            Assert.True((bool)isOverlayOpen.GetValue(stage)!);
        }

        [Fact]
        public void SubscribePadLaneHits_AttachesAndDetachesFromModularInput()
        {
            var stage = CreateStage();
            using var input = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _, new TestMidiDeviceBackend());
            SetPrivateField(stage, "_inputManager", input);
            int StageHandlers() => (GetPrivateField<EventHandler<LaneHitEventArgs>>(input, "OnLaneHit")
                ?.GetInvocationList() ?? Array.Empty<Delegate>()).Count(d => ReferenceEquals(d.Target, stage));

            InvokePrivateMethod(stage, "SubscribePadLaneHits");
            InvokePrivateMethod(stage, "SubscribePadLaneHits");
            Assert.Equal(1, StageHandlers());

            InvokePrivateMethod(stage, "UnsubscribePadLaneHits");
            Assert.Equal(0, StageHandlers());
        }

        [Fact]
        public void HandleInput_WhenQuickSettingsOpen_RoutesCommandsToPopup()
        {
            var stage = CreateStage();
            var display = new SongListDisplay { CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")] };
            var popup = new QuickSettingsPopup();
            var inputManager = new QueuedInputManager();
            bool noFail = false;
            popup.Open(new IConfigItem[] { new ToggleConfigItem("No Fail", () => noFail, value => noFail = value) });

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_quickSettingsPopup", popup);
            SetPrivateField(stage, "_inputManager", inputManager);
            inputManager.Enqueue(new InputCommand(InputCommandType.Activate, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            InvokePrivateMethod(stage, "HandleInput");

            Assert.True(noFail);
            Assert.Equal(1, popup.SelectedIndex);
            Assert.False(display.IsScrolling); // the song list did not start a scroll
            Assert.Equal("A", display.SelectedSong!.Title); // the song list did not move
        }

        [Fact]
        public void ExecuteInputCommand_MoveLeftOutsideStatusPanel_ShouldDoNothing()
        {
            var stage = CreateStage();
            var display = new SongListDisplay { CurrentList = [CreateScoreNode("A")] };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentDifficulty", 3);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveLeft, 0.0));

            Assert.Equal(3, GetPrivateField<int>(stage, "_currentDifficulty"));
        }

        [Fact]
        public void ExecuteInputCommand_MoveRightWithNoSong_ShouldDoNothing()
        {
            var stage = CreateStage();
            var display = new SongListDisplay { CurrentList = [CreateScoreNode("A")] };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentDifficulty", 1);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.MoveRight, 0.0));

            Assert.Equal(1, GetPrivateField<int>(stage, "_currentDifficulty"));
        }

        [Fact]
        public void ExecuteInputCommand_BackWithNavigationStack_ShouldNavigateBack()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child Song") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            stack.Push(new SongListNode { Children = rootSongs, Title = "Root" });

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Empty(stack);
        }

        [Fact]
        public void ExecuteInputCommand_BackAtRoot_WhenTransitionAllowed_ShouldReturnToTitle()
        {
            var game = CreateGame(totalGameTime: 1.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.Title,
                    It.Is<IStageTransition>(t => t is DTXManiaFadeTransition)),
                Times.Once);
            Assert.Equal(1.0, GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_BackAtRoot_WhenTransitionDebounced_ShouldNotTransition()
        {
            var game = CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            stageManager.Verify(x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>()), Times.Never);
            Assert.Equal(0.0, GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void ExecuteInputCommand_IncreaseScrollSpeed_ShouldCallConfigManager()
        {
            var stage = CreateStage();
            var configManager = new Mock<IConfigManager>();

            SetPrivateField(stage, "_configManager", configManager.Object);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.IncreaseScrollSpeed, 0.0));

            configManager.Verify(x => x.AdjustScrollSpeed(1), Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_DecreaseScrollSpeed_ShouldCallConfigManager()
        {
            var stage = CreateStage();
            var configManager = new Mock<IConfigManager>();

            SetPrivateField(stage, "_configManager", configManager.Object);

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.DecreaseScrollSpeed, 0.0));

            configManager.Verify(x => x.AdjustScrollSpeed(-1), Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_IncreaseScrollSpeed_WhenConfigManagerNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_configManager", null);

            var exception = Record.Exception(() =>
                InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.IncreaseScrollSpeed, 0.0)));

            Assert.Null(exception);
        }

        [Fact]
        public void ExecuteInputCommand_DecreaseScrollSpeed_WhenConfigManagerNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_configManager", null);

            var exception = Record.Exception(() =>
                InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.DecreaseScrollSpeed, 0.0)));

            Assert.Null(exception);
        }

        [Fact]
        public void ExecuteInputCommand_OpenSearch_WhenModalIsNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_searchFilterModal", null);

            var exception = Record.Exception(() =>
                InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.OpenSearch, 0.0)));

            Assert.Null(exception);
        }

        [Fact]
        public void ExecuteInputCommand_OpenSearch_WhenModalIsNull_ShouldReturnTrue()
        {
            // OpenSearch returns true when the modal is unavailable (null or off-tab)
            // so remaining queued commands continue to execute normally; only an
            // actually-opened modal stops the drain.
            var stage = CreateStage();
            SetPrivateField(stage, "_searchFilterModal", null);

            var result = InvokePrivateMethod<bool>(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.OpenSearch, 0.0));

            Assert.True(result);
        }

        [Fact]
        public void ExecuteInputCommand_OpenSearch_WithModal_ShouldReturnFalse()
        {
            // When the modal exists and is opened, OpenSearch must return false
            // to stop draining queued commands that would fire against the song list
            // behind the modal.
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("S") });

            var result = InvokePrivateMethod<bool>(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.OpenSearch, 0.0));

            Assert.False(result);
        }

        [Fact]
        public void HandleActivateInput_WithScore_ShouldSelectSongAtTheSelectedDifficulty()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var selectedSong = CreateScoreNode("Song", songId: 99);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_selectedSong", selectedSong);
            SetPrivateField(stage, "_currentDifficulty", 1);

            InvokePrivateMethod(stage, "HandleActivateInput");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.Is<IStageTransition>(t => t is InstantTransition),
                    It.Is<SongPlayRequest>(request =>
                        ReferenceEquals(request.Song, selectedSong) &&
                        request.Difficulty == 1 &&
                        request.Song.DatabaseSongId == 99)),
                Times.Once);
        }

        [Fact]
        public void HandleActivateInput_RightAfterATabSwitch_ShouldNotStartTheOldTabsSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_selectedSong", CreateScoreNode("Old tab song", songId: 99));
            // Tab (or the FT pad) and Activate in one frame: the list refresh is still pending.
            InvokePrivateMethod(stage, "SwitchToNextTab");

            InvokePrivateMethod(stage, "HandleActivateInput");

            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<SongPlayRequest>()),
                Times.Never);
        }

        [Fact]
        public void HandleActivateInput_WithBox_ShouldNavigateIntoBox()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var childSong = CreateScoreNode("Child");
            var box = CreateBoxNode("Folder", childSong);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", box);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { box });

            InvokePrivateMethod(stage, "HandleActivateInput");

            Assert.Same(box.Children, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal(NodeType.BackBox, display.CurrentList[0].Type);
            Assert.Same(childSong, display.CurrentList[1]);
        }

        [Fact]
        public void HandleActivateInput_WithBackBox_ShouldNavigateBack()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var backBox = new SongListNode { Type = NodeType.BackBox, Title = ".. (Back)" };
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", backBox);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child Song") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            stack.Push(new SongListNode { Children = rootSongs, Title = "Root" });

            InvokePrivateMethod(stage, "HandleActivateInput");

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
        }

        [Fact]
        public void CycleDifficulty_Forward_ShouldCallSongListDisplay()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(0, 2));
            var display = new SongListDisplay { CurrentList = [song] };
            var cursorSound = new Mock<ISound>();

            display.DifficultyChanged += (sender, e) => InvokePrivateMethod(stage, "OnDifficultyChanged", sender!, e);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 0);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            display.CurrentDifficulty = 0;

            InvokePrivateMethod(stage, "CycleDifficulty", 1);

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal(2, display.CurrentDifficulty);
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Fact]
        public void CycleDifficulty_Backward_ShouldCycleToPreviousDifficulty()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(0, 2, 4));
            var display = new SongListDisplay { CurrentList = [song] };
            var statusPanel = new SongStatusPanel();
            var cursorSound = new Mock<ISound>();

            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 4);
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);
            display.CurrentDifficulty = 4;

            InvokePrivateMethod(stage, "CycleDifficulty", -1);

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
            Assert.Equal(2, display.CurrentDifficulty);
            Assert.Equal(2, GetPrivateField<int>(statusPanel, "_currentDifficulty"));
            cursorSound.Verify(x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume), Times.Once);
        }

        [Fact]
        public void CycleDifficulty_BackwardWithSingleDifficulty_ShouldNotChange()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song", CreateScores(2));
            var display = new SongListDisplay { CurrentList = [song] };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 2);
            display.CurrentDifficulty = 2;

            InvokePrivateMethod(stage, "CycleDifficulty", -1);

            Assert.Equal(2, GetPrivateField<int>(stage, "_currentDifficulty"));
        }

        [Fact]
        public void CycleDifficulty_BackwardWithNullSelectedSong_ShouldNotThrow()
        {
            var stage = CreateStage();
            var display = new SongListDisplay { CurrentList = [CreateScoreNode("A")] };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", null);
            SetPrivateField(stage, "_currentDifficulty", 0);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "CycleDifficulty", -1));

            Assert.Null(exception);
        }

        [Fact]
        public void CycleDifficulty_BackwardWhenCurrentDifficultyNotInAvailable_ShouldNotChange()
        {
            var stage = CreateStage();
            var scores = new SongScore[5];
            scores[0] = new SongScore { DifficultyLevel = 0, DifficultyLabel = "Basic" };
            scores[2] = new SongScore { DifficultyLevel = 2, DifficultyLabel = "Advanced" };
            var song = CreateScoreNode("Song", scores);
            var display = new SongListDisplay { CurrentList = [song] };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_selectedSong", song);
            SetPrivateField(stage, "_currentDifficulty", 1);
            display.CurrentDifficulty = 1;

            InvokePrivateMethod(stage, "CycleDifficulty", -1);

            Assert.Equal(1, GetPrivateField<int>(stage, "_currentDifficulty"));
        }

        [Fact]
        public void SelectSong_WhenTransitionAllowed_ShouldTransitionToSongTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var song = CreateScoreNode("Song", CreateScores(0, 2), songId: 17);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentDifficulty", 2);

            InvokePrivateMethod(stage, "SelectSong", song);

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.Is<IStageTransition>(t => t is InstantTransition),
                    It.Is<SongPlayRequest>(request =>
                        ReferenceEquals(request.Song, song) &&
                        request.Difficulty == 2 &&
                        request.Song.DatabaseSongId == 17)),
                Times.Once);
            Assert.Equal(2.0, GetPrivateField<double>(game, "_lastStageTransitionTime"));
        }

        [Fact]
        public void SelectSong_WhenNodeIsNull_ShouldNotTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "SelectSong", new object?[] { null });

            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectSong_WhenNodeIsNotScoreType_ShouldNotTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var box = CreateBoxNode("Folder");

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "SelectSong", box);

            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectSong_WhenDebounceBlocksTransition_ShouldNotTransition()
        {
            var game = CreateGame(totalGameTime: 0.1, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "SelectSong", CreateScoreNode("Song", songId: 12));

            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectRandomSong_WhenSinglePlayableSongExists_ShouldSelectIt()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var song = CreateScoreNode("Only Song", songId: 45);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                CreateBoxNode("Folder"),
                song
            });

            InvokePrivateMethod(stage, "SelectRandomSong");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, song))),
                Times.Once);
        }

        [Fact]
        public void SelectRandomSong_WhenConfigManagerIsMissing_ShouldUseDirectScoresOnly()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var directSong = CreateScoreNode("Direct Song");
            var nestedSong = CreateScoreNode("Nested Song");

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                directSong,
                CreateBoxNode("Folder", nestedSong)
            });

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "SelectRandomSong"));

            Assert.Null(exception);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, directSong))),
                Times.Once);
        }

        [Fact]
        public void SelectRandomSong_WhenConfigIsNull_ShouldUseDirectScoresOnly()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var configManager = new Mock<IConfigManager>();
            var directSong = CreateScoreNode("Direct Song");
            var nestedSong = CreateScoreNode("Nested Song");
            configManager.SetupGet(manager => manager.Config).Returns((ConfigData)null!);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                directSong,
                CreateBoxNode("Folder", nestedSong)
            });

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "SelectRandomSong"));

            Assert.Null(exception);
            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, directSong))),
                Times.Once);
        }

        [Fact]
        public void SelectRandomSong_WhenSubBoxSelectionIsDisabled_ShouldIgnoreNestedScores()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var configManager = new Mock<IConfigManager>();
            var nestedSong = CreateScoreNode("Nested Song");
            configManager.SetupGet(manager => manager.Config).Returns(
                new ConfigData { RandomSelectFromSubBox = false });

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                CreateBoxNode("Folder", nestedSong)
            });

            InvokePrivateMethod(stage, "SelectRandomSong");

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectRandomSong_WhenSubBoxSelectionIsEnabled_ShouldSelectNestedSongAndKeepDifficulty()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var configManager = new Mock<IConfigManager>();
            var nestedSong = CreateScoreNode("Nested Song");
            configManager.SetupGet(manager => manager.Config).Returns(
                new ConfigData { RandomSelectFromSubBox = true });

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_configManager", configManager.Object);
            SetPrivateField(stage, "_currentDifficulty", 99);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                CreateBoxNode("Folder", nestedSong)
            });

            InvokePrivateMethod(stage, "SelectRandomSong");

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request =>
                        ReferenceEquals(request.Song, nestedSong) &&
                        request.Difficulty == 99)),
                Times.Once);
        }

        [Fact]
        public void SelectRandomSong_WhenActiveTabIsNotAllSongs_ShouldNotSelectHiddenSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var (stage, tabs) = CreateStageWithTabs(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;
            tabs.SetActiveTabQuiet(SongSelectionTab.RecentPlays);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                CreateScoreNode("Hidden Song")
            });

            InvokePrivateMethod(stage, "SelectRandomSong");

            stageManager.Verify(
                x => x.ChangeStage(
                    It.IsAny<StageType>(),
                    It.IsAny<IStageTransition>(),
                    It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectRandomSong_WhenCurrentSongListIsEmpty_ShouldNotTransition()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>());

            InvokePrivateMethod(stage, "SelectRandomSong");

            stageManager.Verify(
                x => x.ChangeStage(It.IsAny<StageType>(), It.IsAny<IStageTransition>(), It.IsAny<StageTransitionPayload>()),
                Times.Never);
        }

        [Fact]
        public void SelectRandomSong_WhenCurrentSongListIsNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_currentSongList", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "SelectRandomSong"));

            Assert.Null(exception);
        }

        [Fact]
        public void OnScrollSpeedChanged_ShouldNotThrow()
        {
            var stage = CreateStage();
            var args = new ScrollSpeedChangedEventArgs(50, 75);

            var exception = Record.Exception(() =>
                InvokePrivateMethod(stage, "OnScrollSpeedChanged", stage, args));

            Assert.Null(exception);
        }

        [Fact]
        public void SongSelectionStage_ShouldNotDrawDedicatedScrollSpeedLabel()
        {
            var repositoryRoot = TryFindRepositoryRoot();
            Assert.True(repositoryRoot != null,
                "Could not locate repository root containing DTXMania.sln from AppContext.BaseDirectory.");

            var songSelectionStagePath = Path.Combine(repositoryRoot!, "DTXMania.Game", "Lib", "Stage", "SongSelectionStage.cs");
            Assert.True(File.Exists(songSelectionStagePath), $"Could not locate source file: {songSelectionStagePath}");

            var source = File.ReadAllText(songSelectionStagePath);

            Assert.DoesNotContain("\"Scroll \"", source, StringComparison.Ordinal);
        }

        [Fact]
        public void Deactivate_ShouldFlushPendingSave()
        {
            var configManager = new Mock<IConfigManager>();
            var stage = CreateStage();
            SetPrivateField(stage, "_configManager", configManager.Object);

            stage.Deactivate();

            configManager.Verify(x => x.FlushPendingSave(), Times.Once);
        }

        [Fact]
        public void Deactivate_WhenConfigManagerNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_configManager", null);

            var exception = Record.Exception(() => stage.Deactivate());

            Assert.Null(exception);
        }

        [Fact]
        public void NavigateIntoBox_ShouldPushStateAndPopulateChildren()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var childSong = CreateScoreNode("Child Song");
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root Song") };
            var box = CreateBoxNode("Folder", childSong);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", rootSongs);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");

            InvokePrivateMethod(stage, "NavigateIntoBox", box);

            Assert.Single(GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!);
            var currentList = GetPrivateField<List<SongListNode>>(stage, "_currentSongList");
            Assert.NotNull(currentList);
            Assert.Single(currentList!);
            Assert.Equal("Root > Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.Equal(NodeType.BackBox, display.CurrentList[0].Type);
            Assert.Same(childSong, display.CurrentList[1]);
        }

        [Fact]
        public void NavigateIntoBox_WhenBreadcrumbIsEmpty_ShouldUseTitleWithoutSeparator()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var childSong = CreateScoreNode("Child");
            var box = CreateBoxNode("Folder", childSong);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Root") });
            SetPrivateField(stage, "_currentBreadcrumb", "");

            InvokePrivateMethod(stage, "NavigateIntoBox", box);

            Assert.Equal("Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));
        }

        [Fact]
        public void NavigateIntoBox_WhenChildrenAreEmpty_ShouldNotNavigate()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var box = CreateBoxNode("Empty");

            AttachCoreUi(stage, display: display);
            var originalList = new List<SongListNode> { CreateScoreNode("Root") };
            SetPrivateField(stage, "_currentSongList", originalList);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");

            InvokePrivateMethod(stage, "NavigateIntoBox", box);

            Assert.Same(originalList, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
        }

        [Fact]
        public void NavigateBack_WhenStackEmpty_ShouldLeaveStateUnchanged()
        {
            var stage = CreateStage();
            var songs = new List<SongListNode> { CreateScoreNode("Root") };

            SetPrivateField(stage, "_currentSongList", songs);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");

            InvokePrivateMethod(stage, "NavigateBack");

            Assert.Same(songs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
            Assert.Equal("Root", GetPrivateField<string>(stage, "_currentBreadcrumb"));
        }

        [Fact]
        public void HandleSongActivation_BackBox_ShouldNavigateBack()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var rootSongs = new List<SongListNode> { CreateScoreNode("Root") };
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("Child") });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Child");
            stack.Push(new SongListNode { Children = rootSongs, Title = "Root" });

            InvokePrivateMethod(stage, "HandleSongActivation", new SongListNode { Type = NodeType.BackBox, Title = ".." });

            Assert.Same(rootSongs, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
        }

        [Fact]
        public void HandleSongActivation_Box_ShouldNavigateIntoBox()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var child = CreateScoreNode("Child");
            var box = CreateBoxNode("Folder", child);

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { box });

            InvokePrivateMethod(stage, "HandleSongActivation", box);

            Assert.Same(box.Children, GetPrivateField<List<SongListNode>>(stage, "_currentSongList"));
        }

        [Fact]
        public void HandleSongActivation_Score_ShouldSelectSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var song = CreateScoreNode("Song", songId: 21);

            stage.StageManager = stageManager.Object;

            InvokePrivateMethod(stage, "HandleSongActivation", song);

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, song))),
                Times.Once);
        }

        [Fact]
        public void HandleSongActivation_Random_ShouldSelectRandomSong()
        {
            var game = CreateGame(totalGameTime: 2.0, lastStageTransitionTime: 0.0);
            var stage = CreateStage(game);
            var stageManager = new Mock<IStageManager>();
            var song = CreateScoreNode("Song", songId: 22);

            stage.StageManager = stageManager.Object;
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { song });

            InvokePrivateMethod(stage, "HandleSongActivation", new SongListNode { Type = NodeType.Random, Title = "Random" });

            stageManager.Verify(
                x => x.ChangeStage(
                    StageType.SongTransition,
                    It.IsAny<IStageTransition>(),
                    It.Is<SongPlayRequest>(request => ReferenceEquals(request.Song, song))),
                Times.Once);
        }

        [Fact]
        public void ExecuteInputCommand_BackWithActiveFilteredView_ShouldCallOnFilterReset()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var filteredView = new List<FilteredSongResult> { new(CreateScoreNode("S"), "folder") };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filteredView", filteredView);
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria("test", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            InvokePrivateMethod(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            Assert.Null(GetPrivateField<System.Collections.Generic.IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            var prop = typeof(SongSelectionStage).GetField("_filterCriteria", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.True(((SongFilterCriteria)prop!.GetValue(stage)!).IsEmpty);
        }

        [Fact]
        public void OpenSearchFilterModal_WhenModalIsNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_searchFilterModal", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "OpenSearchFilterModal"));

            Assert.Null(exception);
        }

        [Fact]
        public void OpenSearchFilterModal_WhenLibraryInitializedAndSongListNotNull_ShouldSetLibraryReady()
        {
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("S") });
            SetPrivateField(stage, "_libraryInitializationCompleted", true);

            InvokePrivateMethod(stage, "OpenSearchFilterModal");

            Assert.True(modal.IsLibraryReady);
            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void OpenSearchFilterModal_WhenSongListNull_ShouldSetLibraryNotReady()
        {
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", null);
            SetPrivateField(stage, "_libraryInitializationCompleted", true);

            InvokePrivateMethod(stage, "OpenSearchFilterModal");

            Assert.False(modal.IsLibraryReady);
        }

        [Fact]
        public void OpenSearchFilterModal_WhileLibraryInitializationPending_ShouldSetLibraryNotReady()
        {
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("S") });
            SetPrivateField(stage, "_libraryInitializationCompleted", false);

            InvokePrivateMethod(stage, "OpenSearchFilterModal");

            Assert.False(modal.IsLibraryReady);
        }

        [Fact]
        public void UpdateBreadcrumb_WhenFilterActive_ShouldShowFilterSummary()
        {
            var stage = CreateStage();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Folder");
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria("hello", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            Assert.Contains("Filtered", breadcrumb.Text);
            Assert.Contains("hello", breadcrumb.Text);
        }

        [Fact]
        public void UpdateBreadcrumb_WhenFilterNotActiveAndBreadcrumbEmpty_ShouldShowRoot()
        {
            var stage = CreateStage();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            ShowBreadcrumbs(stage);
            SetPrivateField(stage, "_currentBreadcrumb", "");
            SetPrivateField(stage, "_filterCriteria", SongFilterCriteria.Default);

            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            Assert.Equal("Root", breadcrumb.Text);
        }

        [Fact]
        public void UpdateBreadcrumb_WhenFilterNotActiveAndBreadcrumbNonEmpty_ShouldShowBreadcrumb()
        {
            var stage = CreateStage();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            ShowBreadcrumbs(stage);
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Folder > Sub");
            SetPrivateField(stage, "_filterCriteria", SongFilterCriteria.Default);

            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            Assert.Equal("Root > Folder > Sub", breadcrumb.Text);
        }

        [Fact]
        public void UpdateBreadcrumb_WhenPathExceedsBreadcrumbBand_ShouldTruncateToFitClearWidth()
        {
            var stage = CreateStage();
            var font = CreateHeadlessSpriteFont();
            var breadcrumb = new UILabel("") { Font = font };
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            ShowBreadcrumbs(stage);
            // 200 chars measure ~400px in the 2px-per-char headless font, far past the
            // preview panel's left edge (x=250) which draws over the breadcrumb row.
            SetPrivateField(stage, "_currentBreadcrumb", new string('A', 200));
            SetPrivateField(stage, "_filterCriteria", SongFilterCriteria.Default);

            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            Assert.StartsWith("...", breadcrumb.Text);
            Assert.True(
                font.MeasureString(breadcrumb.Text).X <= SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth,
                $"truncated caption measured {font.MeasureString(breadcrumb.Text).X}px over the "
                + $"{SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth}px band");
            // UILabel auto-sizes from the same font, so the rendered label stays inside the band.
            Assert.True(breadcrumb.Size.X <= SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth);
            // Only the display truncates; the full path stays in state for BackBox restoration.
            Assert.Equal(new string('A', 200), GetPrivateField<string>(stage, "_currentBreadcrumb"));
        }

        [Fact]
        public void UpdateBreadcrumb_WhenFilterSummaryExceedsBreadcrumbBand_ShouldTruncateToFitClearWidth()
        {
            var stage = CreateStage();
            var font = CreateHeadlessSpriteFont();
            var breadcrumb = new UILabel("") { Font = font };
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            SetPrivateField(stage, "_currentBreadcrumb", "Root");
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria(
                new string('q', 200), null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            Assert.StartsWith("Filtered:", breadcrumb.Text);
            Assert.EndsWith("...", breadcrumb.Text);
            Assert.True(
                font.MeasureString(breadcrumb.Text).X <= SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth,
                $"truncated summary measured {font.MeasureString(breadcrumb.Text).X}px over the "
                + $"{SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth}px band");
            // The criteria are retained; only the displayed summary truncates.
            Assert.False(GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria").IsEmpty);
        }

        [Fact]
        public void UpdateBreadcrumb_WhenPathFitsBreadcrumbBand_ShouldKeepTextUntruncated()
        {
            var stage = CreateStage();
            var font = CreateHeadlessSpriteFont();
            var breadcrumb = new UILabel("") { Font = font };
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            ShowBreadcrumbs(stage);
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Folder > Sub");
            SetPrivateField(stage, "_filterCriteria", SongFilterCriteria.Default);

            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            // Clear short texts render verbatim, no ellipsis.
            Assert.Equal("Root > Folder > Sub", breadcrumb.Text);
        }

        [Fact]
        public void UpdateBreadcrumb_WithCombiningMarksAndLongPath_ShouldTruncateWithinBandWithoutSplittingGraphemes()
        {
            var stage = CreateStage();
            var font = CreateHeadlessSpriteFont();
            var breadcrumb = new UILabel("") { Font = font };
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            ShowBreadcrumbs(stage);
            // Non-ASCII caption with combining marks: "a"+U+0301 and "X"+U+0301 are single
            // grapheme elements. The 91-B tail exactly fills the band after "...", so a
            // per-UTF-16 cut can still add the bare combining mark while the whole X+mark
            // element no longer fits.
            string caption = "a\u0301" + new string('B', 89) + "X\u0301" + new string('B', 91);
            SetPrivateField(stage, "_currentBreadcrumb", caption);
            SetPrivateField(stage, "_filterCriteria", SongFilterCriteria.Default);

            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            var displayed = breadcrumb.Text;
            Assert.StartsWith("...", displayed);
            Assert.True(
                font.MeasureString(displayed).X <= SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth,
                $"truncated caption measured {font.MeasureString(displayed).X}px over the "
                + $"{SongSelectionUILayout.UILabels.Breadcrumb.MaxTextWidth}px band");
            var displayedSuffix = displayed.Substring(3);
            // The displayed text is a real suffix of the caption, so the current end of the
            // hierarchy is never truncated away.
            Assert.EndsWith(displayedSuffix, caption, StringComparison.Ordinal);
            Assert.NotEmpty(displayedSuffix);
            // The suffix begins at a text-element boundary in the ORIGINAL caption. A
            // per-UTF-16 cut can otherwise start on the combining mark after X; parsing the
            // detached suffix would hide that by merging the mark into its first element.
            int suffixStartInCaption = caption.Length - displayedSuffix.Length;
            Assert.Contains(suffixStartInCaption, StringInfo.ParseCombiningCharacters(caption));
            // No displayed grapheme element after the first ever begins with a combining mark.
            var suffixStarts = StringInfo.ParseCombiningCharacters(displayedSuffix);
            foreach (var start in suffixStarts.Skip(1))
                Assert.NotEqual(UnicodeCategory.NonSpacingMark, CharUnicodeInfo.GetUnicodeCategory(displayedSuffix, start));
        }

        [Fact]
        public void UpdateBreadcrumb_WhenActiveTabIsRecentPlays_ShouldClearCaptionAndRetainBackingState()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, breadcrumb: breadcrumb);
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Folder");
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria(
                "hello", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            tabs.SetActiveTabQuiet(SongSelectionTab.RecentPlays);
            InvokePrivateMethod(stage, "UpdateBreadcrumb");

            // The caption describes All-Songs hierarchy/filter state only, so it clears on
            // Recent/Bookmarks; the backing path and filter criteria survive untouched.
            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
            Assert.Equal(string.Empty, breadcrumb.Text);
            Assert.Equal("Root > Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));
            Assert.False(GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria").IsEmpty);
        }

        [Fact]
        public void SwitchToRecentTabWithEmptyList_ShouldClearBreadcrumbCaptionAndRestoreOnReturnToAllSongs()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, display: display, breadcrumb: breadcrumb);
            ShowBreadcrumbs(stage);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode>
            {
                new SongListNode { Type = NodeType.Score, Title = "A1" }
            });
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Folder");
            InvokePrivateMethod(stage, "UpdateBreadcrumb");
            Assert.Equal("Root > Folder", breadcrumb.Text);

            // Real stage tab-switch path: SwitchToTab marks the refresh and the update-drain
            // repopulates via RefreshSongListForActiveTab. The Recent list is EMPTY, so no
            // selection-change callback fires — the caption must still clear.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
            InvokePrivateMethod(stage, "RefreshSongListForActiveTab");

            Assert.Equal(SongSelectionTab.RecentPlays, tabs.ActiveTab);
            Assert.Empty(display.CurrentList);
            Assert.Equal(string.Empty, breadcrumb.Text);
            Assert.Equal("Root > Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));

            // Returning to All Songs restores the saved caption and the browse rows without
            // clearing navigation state.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.AllSongs);
            InvokePrivateMethod(stage, "RefreshSongListForActiveTab");

            Assert.Equal("Root > Folder", breadcrumb.Text);
            Assert.Equal(2, display.CurrentList.Count);
            Assert.Equal("A1", display.CurrentList[0].Title);
            Assert.Equal("Root > Folder", GetPrivateField<string>(stage, "_currentBreadcrumb"));
        }

        [Fact]
        public void SwitchToBookmarksTabWithEmptyList_ShouldClearFilteredCaptionAndRestoreOnReturnToAllSongs()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, display: display, breadcrumb: breadcrumb);
            SetPrivateField(stage, "_currentBreadcrumb", "Root > Folder");
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria(
                "", null, null, PlayedStatus.Played, SongSortCriteria.Title, false));
            InvokePrivateMethod(stage, "UpdateBreadcrumb");
            Assert.Equal("Filtered: Played", breadcrumb.Text);

            // Same real switch path with an EMPTY Bookmarks list and an active filter.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);
            InvokePrivateMethod(stage, "RefreshSongListForActiveTab");

            Assert.Equal(SongSelectionTab.Bookmarks, tabs.ActiveTab);
            Assert.Empty(display.CurrentList);
            Assert.Equal(string.Empty, breadcrumb.Text);

            // Back to All Songs: the filter summary is restored because the criteria survive.
            InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.AllSongs);
            InvokePrivateMethod(stage, "RefreshSongListForActiveTab");

            Assert.Equal("Filtered: Played", breadcrumb.Text);
            Assert.False(GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria").IsEmpty);
        }

        [Fact]
        public void FilterCriteria_ShouldBeInstanceScopedAndNotLeakAcrossInstances()
        {
            // Set a non-default filter on one stage instance
            var stage1 = CreateStage();
            SetPrivateField(stage1, "_filterCriteria", new SongFilterCriteria("leaked", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            // A new stage instance should start with the default (empty) filter
            var stage2 = CreateStage();
            var prop = typeof(SongSelectionStage).GetField("_filterCriteria", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var filter = (SongFilterCriteria)prop!.GetValue(stage2)!;
            Assert.True(filter.IsEmpty);
        }

        [Fact]
        public void UpdateStatusPanelFolderHint_WhenStatusPanelNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_statusPanel", null);
            SetPrivateField(stage, "_filteredView", new List<FilteredSongResult> { new(CreateScoreNode("S"), "f") });

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "UpdateStatusPanelFolderHint"));

            Assert.Null(exception);
        }

        [Fact]
        public void UpdateStatusPanelFolderHint_WhenFilteredViewNull_ShouldSetEmptyHint()
        {
            var stage = CreateStage();
            var statusPanel = new SongStatusPanel();
            AttachCoreUi(stage, statusPanel: statusPanel);
            SetPrivateField(stage, "_filteredView", null);

            InvokePrivateMethod(stage, "UpdateStatusPanelFolderHint");

            Assert.Equal("", statusPanel.FolderHint);
        }

        [Fact]
        public void UpdateStatusPanelFolderHint_WhenSelectedNodeNull_ShouldSetEmptyHint()
        {
            var stage = CreateStage();
            var statusPanel = new SongStatusPanel();
            var display = new SongListDisplay();
            var filteredView = new List<FilteredSongResult> { new(CreateScoreNode("S"), "folder") };
            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_filteredView", filteredView);

            InvokePrivateMethod(stage, "UpdateStatusPanelFolderHint");

            Assert.Equal("", statusPanel.FolderHint);
        }

        [Fact]
        public void UpdateStatusPanelFolderHint_WhenNodeFoundInFilteredView_ShouldSetFolderPath()
        {
            var stage = CreateStage();
            var statusPanel = new SongStatusPanel();
            var song = CreateScoreNode("Song");
            var display = new SongListDisplay { CurrentList = [song] };
            var filteredView = new List<FilteredSongResult> { new(song, "Rock > Hard Rock") };
            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_filteredView", filteredView);

            InvokePrivateMethod(stage, "UpdateStatusPanelFolderHint");

            Assert.Equal("Rock > Hard Rock", statusPanel.FolderHint);
        }

        [Fact]
        public void UpdateStatusPanelFolderHint_WhenNodeNotFoundInFilteredView_ShouldSetEmptyHint()
        {
            var stage = CreateStage();
            var statusPanel = new SongStatusPanel();
            var songA = CreateScoreNode("A");
            var songB = CreateScoreNode("B");
            var display = new SongListDisplay { CurrentList = [songA] };
            var filteredView = new List<FilteredSongResult> { new(songB, "Other") };
            AttachCoreUi(stage, display: display, statusPanel: statusPanel);
            SetPrivateField(stage, "_filteredView", filteredView);

            InvokePrivateMethod(stage, "UpdateStatusPanelFolderHint");

            Assert.Equal("", statusPanel.FolderHint);
        }

        [Fact]
        public void RebuildFilteredView_WhenFilterEmpty_ShouldClearFilteredView()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_filterCriteria", SongFilterCriteria.Default);
            SetPrivateField(stage, "_filteredView", new List<FilteredSongResult>());

            InvokePrivateMethod(stage, "RebuildFilteredView");

            Assert.Null(GetPrivateField<System.Collections.Generic.IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            Assert.False(GetPrivateField<bool>(stage, "_showEmptyFilterMessage"));
        }

        [Fact]
        public void ReapplyPersistedFilterIfActive_WhenFilterActive_ShouldRebuildListState()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, display: display, breadcrumb: breadcrumb);
            SetPrivateField(stage, "_filterCriteria",
                new SongFilterCriteria("missing", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            InvokePrivateMethod(stage, "ReapplyPersistedFilterIfActive");

            Assert.Empty(display.CurrentList);
            Assert.True(GetPrivateField<bool>(stage, "_showEmptyFilterMessage"));
        }

        [Fact]
        public void RebuildFilteredView_WhenFilterServiceThrows_ShouldResetFilterState()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_filterCriteria",
                new SongFilterCriteria("boom", null, null, PlayedStatus.All, SongSortCriteria.Title, false));
            SetPrivateField(stage, "_filteredView", new List<FilteredSongResult> { new(CreateScoreNode("Old"), "Old") });
            SetPrivateField(stage, "_showEmptyFilterMessage", true);
            SetPrivateField(stage, "_filterService", new ThrowingFilterService());

            InvokePrivateMethod(stage, "RebuildFilteredView");

            Assert.True(GetPrivateField<SongFilterCriteria>(stage, "_filterCriteria").IsEmpty);
            Assert.Null(GetPrivateField<System.Collections.Generic.IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            Assert.False(GetPrivateField<bool>(stage, "_showEmptyFilterMessage"));
        }

        [Fact]
        public void PopulateFilteredSongList_WithItems_ShouldPopulateDisplay()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("Song");
            var display = new SongListDisplay();
            var filteredView = new List<FilteredSongResult>
            {
                new(song, "Folder1"),
                new(CreateScoreNode("Other"), "Folder2"),
            };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filteredView", filteredView);

            InvokePrivateMethod(stage, "PopulateFilteredSongList");

            Assert.Equal(2, display.CurrentList.Count);
            Assert.Same(song, display.CurrentList[0]);
        }

        [Fact]
        public void DetectOpenSearchKey_WhenBackspacePressed_ShouldOpenModal()
        {
            var stage = CreateStage();
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            var inputManager = new BackspaceInputManager().WithBackspace();

            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "DetectOpenSearchKey");

            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void DetectOpenSearchKey_WhenInputManagerNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "DetectOpenSearchKey"));

            Assert.Null(exception);
        }

        [Fact]
        public void ProcessModalKeys_WhenInputManagerNull_ShouldNotThrow()
        {
            var stage = CreateStage();
            SetPrivateField(stage, "_inputManager", null);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "ProcessModalKeys", (SongSearchFilterModal)null!));

            Assert.Null(exception);
        }

        [Fact]
        public void OnFilterReset_ShouldClearFilterState()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria("test", null, null, PlayedStatus.All, SongSortCriteria.Title, false));
            SetPrivateField(stage, "_filteredView", new List<FilteredSongResult>());
            SetPrivateField(stage, "_showEmptyFilterMessage", true);

            InvokePrivateMethod(stage, "OnFilterReset", stage, EventArgs.Empty);

            var prop = typeof(SongSelectionStage).GetField("_filterCriteria", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var applied = (SongFilterCriteria)prop!.GetValue(stage)!;
            Assert.True(applied.IsEmpty);
            Assert.Null(GetPrivateField<System.Collections.Generic.IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            Assert.False(GetPrivateField<bool>(stage, "_showEmptyFilterMessage"));
        }

        [Fact]
        public void OnFilterCancelled_ShouldNotChangeFilterState()
        {
            var stage = CreateStage();
            var criteria = new SongFilterCriteria("kept", null, null, PlayedStatus.All, SongSortCriteria.Title, false);
            SetPrivateField(stage, "_filterCriteria", criteria);

            InvokePrivateMethod(stage, "OnFilterCancelled", stage, EventArgs.Empty);

            var prop = typeof(SongSelectionStage).GetField("_filterCriteria", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var applied = (SongFilterCriteria)prop!.GetValue(stage)!;
            Assert.Equal("kept", applied.SearchQuery);
        }

        [Fact]
        public void PopulateSongListForCurrentMode_WhenFilteredViewNotNull_ShouldCallPopulateFilteredSongList()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("S");
            var display = new SongListDisplay();
            var filteredView = new List<FilteredSongResult> { new(song, "folder") };
            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filteredView", filteredView);

            InvokePrivateMethod(stage, "PopulateSongListForCurrentMode");

            Assert.Single(display.CurrentList);
            Assert.Same(song, display.CurrentList[0]);
        }

        [Fact]
        public void PopulateSongListForCurrentMode_WhenFilteredViewNull_ShouldCallPopulateSongList()
        {
            var stage = CreateStage();
            var song = CreateScoreNode("S");
            var display = new SongListDisplay();
            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { song });
            SetPrivateField(stage, "_filteredView", null);

            InvokePrivateMethod(stage, "PopulateSongListForCurrentMode");

            Assert.Equal(2, display.CurrentList.Count);
            Assert.Same(song, display.CurrentList[0]);
            Assert.Equal(NodeType.Random, display.CurrentList[1].Type);
        }

        [Fact]
        public void HandleActivateInput_WithFilteredViewAndNonScoreNode_ShouldDoNothing()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var box = CreateBoxNode("Folder");
            var filteredView = new List<FilteredSongResult> { new(CreateScoreNode("S"), "f") };
            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filteredView", filteredView);
            SetPrivateField(stage, "_selectedSong", box);

            var exception = Record.Exception(() => InvokePrivateMethod(stage, "HandleActivateInput"));

            Assert.Null(exception);
        }

        [Fact]
        public void OnFilterApplied_WithSwappedLevels_ShouldNormalizeAndApply()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var breadcrumb = new UILabel("");
            AttachCoreUi(stage, display: display, breadcrumb: breadcrumb);
            var criteria = new SongFilterCriteria("", 50, 10, PlayedStatus.All, SongSortCriteria.Title, false);

            InvokePrivateMethod(stage, "OnFilterApplied", stage, criteria);

            var prop = typeof(SongSelectionStage).GetField("_filterCriteria", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var applied = (SongFilterCriteria)prop!.GetValue(stage)!;
            Assert.Equal(10, applied.MinLevel);
            Assert.Equal(50, applied.MaxLevel);
        }

        [Fact]
        public void InitializeSongList_WhenLoadAppliesWhileModalIsOpen_ShouldMarkLibraryReady()
        {
            var stage = CreateStage();
            var display = new SongListDisplay();
            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object)
            {
                IsLibraryReady = false
            };
            modal.Open(SongFilterCriteria.Default);
            var songManager = LibraryOf(stage);
            var rootSongs = GetPrivateField<List<SongListNode>>(songManager, "_rootSongs")!;
            var originalSongs = new List<SongListNode>(rootSongs);
            var originalInitialized = GetPrivateField<bool>(songManager, "_isInitialized");

            try
            {
                AttachCoreUi(stage, display: display);
                SetPrivateField(stage, "_searchFilterModal", modal);
                rootSongs.Clear();
                rootSongs.Add(CreateScoreNode("Loaded"));
                SetPrivateField(songManager, "_isInitialized", false);
                stage.InstallTestBackgroundScope();

                InvokePrivateMethod(stage, "InitializeSongList");

                // The worker only queues its terminal; keep draining (as the game loop
                // does) until the update thread applies it.
                SpinWait.SpinUntil(
                    () =>
                    {
                        stage.BackgroundWork?.Drain();
                        return GetPrivateField<bool>(stage, "_libraryInitializationCompleted");
                    },
                    TimeSpan.FromSeconds(5));

                Assert.True(modal.IsLibraryReady);
                Assert.True(GetPrivateField<bool>(stage, "_libraryInitializationCompleted"));
            }
            finally
            {
                rootSongs.Clear();
                rootSongs.AddRange(originalSongs);
                SetPrivateField(songManager, "_isInitialized", originalInitialized);
            }
        }








        private sealed class ThrowingFilterService : ISongListFilterService
        {
            public IReadOnlyList<FilteredSongResult> Apply(
                IEnumerable<SongListNode> roots,
                SongFilterCriteria criteria) =>
                throw new InvalidOperationException("filter failed");
        }

        /// <summary>
        /// InputManager subclass that supports both command enqueuing and simulated
        /// Backspace key press. Used to test the modal-open-frame race condition.
        /// </summary>
        private sealed class BackspaceInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            private bool _backspacePressed;

            public void Enqueue(InputCommand command)
            {
                EnqueueCommand(command);
            }

            public BackspaceInputManager WithBackspace()
            {
                _backspacePressed = true;
                return this;
            }

            public override bool IsKeyPressed(int keyCode)
            {
                if (keyCode == (int)Microsoft.Xna.Framework.Input.Keys.Back && _backspacePressed)
                {
                    // Edge-triggered: consume the flag on first check to model a one-frame key press
                    _backspacePressed = false;
                    return true;
                }
                return base.IsKeyPressed(keyCode);
            }
        }

        [Fact]
        public void HandleInput_WhenModalJustOpened_ShouldNotProcessStageCommands()
        {
            // Simulate a frame where Backspace opens the modal AND a MoveDown command
            // is already queued. The modal should block the stage command on this frame.
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var inputManager = new BackspaceInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager.WithBackspace());
            // Queue a navigation command that should NOT execute on this frame
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            // Set up the search filter modal
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "HandleInput");

            // Modal should be open
            Assert.True(modal.IsOpen);
            // Selection should NOT have moved (MoveDown was blocked): a move only
            // starts a scroll (HPA-1222), so check the list is not moving either.
            Assert.False(display.IsScrolling);
            Assert.Equal("A", display.SelectedSong!.Title);
        }

        #region ProcessModalKeys – search-box command suppression (issue 1)

        /// <summary>
        /// InputManager stub that lets tests specify which commands appear as pressed.
        /// </summary>
        private sealed class CommandSimulatingInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            private readonly HashSet<InputCommandType> _pressedCommands = new();

            public void PressCommand(InputCommandType cmd) => _pressedCommands.Add(cmd);

            public override bool IsCommandPressed(InputCommandType command) => _pressedCommands.Contains(command);
        }

        /// <summary>
        /// InputManager stub that lets tests specify which raw keys appear as pressed.
        /// </summary>
        private sealed class KeySimulatingInputManager : DTXMania.Test.Helpers.FakeInputManager
        {
            private readonly HashSet<int> _pressedKeys = new();

            public void PressRawKey(Microsoft.Xna.Framework.Input.Keys key) => _pressedKeys.Add((int)key);

            public override bool IsKeyPressed(int keyCode) => _pressedKeys.Contains(keyCode);
        }

        [Fact]
        public void ProcessModalKeys_WhenSearchBoxFocused_ShouldSuppressActivateCommand()
        {
            // If Activate is remapped to a text-producing key, the command must be
            // suppressed while the SearchBox is focused so text entry still works.
            var stage = CreateStage();
            var inputManager = new CommandSimulatingInputManager();
            inputManager.PressCommand(InputCommandType.Activate);
            SetPrivateField(stage, "_inputManager", inputManager);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            // Default focus is SearchBox
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            // Modal should still be open (Activate was suppressed)
            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void ProcessModalKeys_WhenSearchBoxFocused_ShouldSuppressBackCommand()
        {
            var stage = CreateStage();
            var inputManager = new CommandSimulatingInputManager();
            inputManager.PressCommand(InputCommandType.Back);
            SetPrivateField(stage, "_inputManager", inputManager);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            // Modal should still be open (Back was suppressed)
            Assert.True(modal.IsOpen);
        }

        [Fact]
        public void ProcessModalKeys_WhenApplyButtonFocused_ShouldProcessActivateCommand()
        {
            // Activate should still work when focus is NOT on the SearchBox.
            var stage = CreateStage();
            var inputManager = new CommandSimulatingInputManager();
            inputManager.PressCommand(InputCommandType.Activate);
            SetPrivateField(stage, "_inputManager", inputManager);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            // Move focus to ApplyButton
            for (int i = 0; i < 7; i++) modal.FocusNext();
            Assert.Equal(SongSearchFilterModal.Field.ApplyButton, modal.FocusedField);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            // Modal should have closed (Activate triggered Apply)
            Assert.False(modal.IsOpen);
        }

        [Fact]
        public void ProcessModalKeys_WhenSearchBoxFocused_ShouldSuppressDirectionalCommands()
        {
            // Directional commands (MoveUp/MoveDown/MoveLeft/MoveRight) should be
            // suppressed when the SearchBox is focused so that remapped text-producing
            // keys (e.g. W→MoveUp, S→MoveDown) don't steal focus mid-typing.
            var stage = CreateStage();
            var inputManager = new CommandSimulatingInputManager();
            inputManager.PressCommand(InputCommandType.MoveDown);
            SetPrivateField(stage, "_inputManager", inputManager);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            // Focus should NOT have moved — MoveDown was suppressed
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
        }

        [Fact]
        public void ProcessModalKeys_WhenNotSearchBoxFocused_ShouldProcessDirectionalCommands()
        {
            // Directional commands should still work when focus is on a non-text field.
            var stage = CreateStage();
            var inputManager = new CommandSimulatingInputManager();
            inputManager.PressCommand(InputCommandType.MoveDown);
            SetPrivateField(stage, "_inputManager", inputManager);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            // Move focus to MinLevel (not SearchBox)
            modal.FocusNext();
            Assert.Equal(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            // Focus should have moved (MoveDown was processed)
            Assert.NotEqual(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);
        }

        [Fact]
        public void ProcessModalKeys_WhenSearchBoxFocused_ShouldNavigateWithRawArrowKeys()
        {
            // Physical arrow keys do not produce text, so they should still work as
            // raw input even when SearchBox is focused (commands are suppressed but
            // raw arrow keys bypass the command system).
            var stage = CreateStage();
            var inputManager = new KeySimulatingInputManager();
            inputManager.PressRawKey(Microsoft.Xna.Framework.Input.Keys.Down);
            SetPrivateField(stage, "_inputManager", inputManager);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            // Focus should have moved to the next field via raw Down arrow
            Assert.NotEqual(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
        }

        [Fact]
        public void ProcessModalKeys_WhenSearchBoxFocused_ShouldNavigateUpWithRawArrowKey()
        {
            // Up arrow should wrap focus backward from SearchBox.
            var stage = CreateStage();
            var inputManager = new KeySimulatingInputManager();
            inputManager.PressRawKey(Microsoft.Xna.Framework.Input.Keys.Up);
            SetPrivateField(stage, "_inputManager", inputManager);

            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            modal.Open(SongFilterCriteria.Default);
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            // Focus should have moved (Up wraps to the last field)
            Assert.NotEqual(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
        }

        [Fact]
        public void ProcessModalKeys_WhenTabPressed_ShouldMoveFocus()
        {
            var stage = CreateStage();
            var inputManager = new KeySimulatingInputManager();
            inputManager.PressRawKey(Microsoft.Xna.Framework.Input.Keys.Tab);
            SetPrivateField(stage, "_inputManager", inputManager);

            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            modal.Open(SongFilterCriteria.Default);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "ProcessModalKeys", modal);

            Assert.Equal(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);
        }

        #endregion

        #region HandleInput – first-click mouse handling (issue 2)

        [Fact]
        public void HandleInput_WhileSearchFilterIsOpen_MousePressFrames_ShouldGiveTheModalOneClick()
        {
            // One click per update: the released frame stores the previous state, the
            // press edge gives the modal its click, a held frame gives it nothing,
            // and the release frame clears the edge. Frames run through the
            // mouseStateProvider seam — no host cursor involved.
            var mouseState = DTXMania.Test.Helpers.TestMouseStates.At(500, 295, pressed: false);
            var stage = CreateStage(mouseStateProvider: () => mouseState);
            var inputManager = new CommandSimulatingInputManager();
            SetPrivateField(stage, "_inputManager", inputManager);

            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            modal.Open(SongFilterCriteria.Default);
            SetPrivateField(stage, "_searchFilterModal", modal);

            // Released frame, pressed frame (the modal sees its click).
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(500, 295, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");

            // (500, 295) is the MinLevel input: the click focused it and the modal stays open.
            Assert.Equal(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);

            // Pressed frame (held, now over the MaxLevel input): no second click, so the
            // focus must stay on MinLevel. Released frame changes nothing either.
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(700, 295, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(700, 295, pressed: false);
            InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);
        }

        [Fact]
        public void HandleInput_WhileSearchFilterIsOpen_InjectedClick_ShouldReachTheModal()
        {
            // Injected clicks (MCP/E2E) are already in 1280x720 space; the open modal
            // must still receive them.
            var stage = CreateStage();
            var inputManager = new CommandSimulatingInputManager();
            inputManager.InjectMouseClick(500, 295);
            inputManager.Update(); // deliver this update's injected click
            SetPrivateField(stage, "_inputManager", inputManager);

            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            modal.Open(SongFilterCriteria.Default);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);
        }

        // HPA-1165 review: an INJECTED click over an inactive corner-tab icon while the
        // Search & Filter modal is open belongs to the modal branch (which returns before
        // tab routing) — it must not leak into a tab switch.
        [Fact]
        public void HandleInput_WhileSearchFilterIsOpen_InjectedClickOnInactiveCornerTab_ShouldNotSwitchTab()
        {
            var (stage, tabs) = CreateStageWithTabs();
            var inputManager = new CommandSimulatingInputManager();
            inputManager.InjectMouseClick(936, 40); // inactive Recent icon, outside the modal bounds
            inputManager.Update(); // deliver this update's injected click
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
            var cursorSound = new Mock<ISound>();
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            modal.Open(SongFilterCriteria.Default);
            SetPrivateField(stage, "_searchFilterModal", modal);

            InvokePrivateMethod(stage, "HandleInput");

            // The modal branch consumed the update (click outside its bounds: still open,
            // focus unchanged) and the tab routing never ran.
            Assert.True(modal.IsOpen);
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);
            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
            cursorSound.Verify(
                x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume),
                Times.Never);
        }

        #endregion

        #region ExecuteInputCommand – filter reset drains remaining commands (P2 fix)

        [Fact]
        public void ExecuteInputCommand_BackWithActiveFilter_ShouldReturnFalse()
        {
            // When Back clears an active filter, ExecuteInputCommand returns false
            // so ProcessInputCommands stops iterating the stale snapshot.
            var stage = CreateStage();
            var display = new SongListDisplay();
            var filteredView = new List<FilteredSongResult> { new(CreateScoreNode("S"), "folder") };

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_filteredView", filteredView);
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria("test", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            var result = InvokePrivateMethod<bool>(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            Assert.False(result);
            Assert.Null(GetPrivateField<System.Collections.Generic.IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
        }

        [Fact]
        public void ExecuteInputCommand_BackWithoutActiveFilter_ShouldReturnTrue()
        {
            // Normal Back (no filter) should return true to continue processing.
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A")]
            };

            AttachCoreUi(stage, display: display);

            var result = InvokePrivateMethod<bool>(stage, "ExecuteInputCommand", new InputCommand(InputCommandType.Back, 0.0));

            Assert.True(result);
        }

        [Fact]
        public void ProcessInputCommands_BackAfterFilterReset_ShouldDrainRemainingCommands()
        {
            // Two Back commands queued: first clears the filter, second should NOT
            // navigate away or exit the stage because remaining commands are drained.
            var stage = CreateStage();
            var display = new SongListDisplay();
            var filteredView = new List<FilteredSongResult> { new(CreateScoreNode("S"), "folder") };
            var inputManager = new QueuedInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_inputManager", inputManager);
            SetPrivateField(stage, "_filteredView", filteredView);
            SetPrivateField(stage, "_filterCriteria", new SongFilterCriteria("test", null, null, PlayedStatus.All, SongSortCriteria.Title, false));

            inputManager.Enqueue(new InputCommand(InputCommandType.Back, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.Back, 0.0));

            InvokePrivateMethod(stage, "ProcessInputCommands");

            // Filter should be cleared
            Assert.Null(GetPrivateField<System.Collections.Generic.IReadOnlyList<FilteredSongResult>?>(stage, "_filteredView"));
            // Navigation stack should still be empty (second Back was drained)
            var stack = GetPrivateField<Stack<SongListNode>>(stage, "_navigationStack")!;
            Assert.Empty(stack);
        }

        #endregion

        #region ExecuteInputCommand – OpenSearch drains remaining commands (P2 fix)

        [Fact]
        public void ProcessInputCommands_OpenSearch_ShouldDrainRemainingCommands()
        {
            // OpenSearch + MoveDown queued on All Songs: OpenSearch opens the modal and
            // stops the drain, so the queued MoveDown must NOT move the selection behind
            // the modal on the same frame.
            var stage = CreateStage();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            var inputManager = new QueuedInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("A"), CreateScoreNode("B") });
            SetPrivateField(stage, "_inputManager", inputManager);

            inputManager.Enqueue(new InputCommand(InputCommandType.OpenSearch, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            InvokePrivateMethod(stage, "ProcessInputCommands");

            // Modal should be open
            Assert.True(modal.IsOpen);
            // The queued MoveDown was drained and NOT executed: selection stays on A.
            // (ProcessInputCommands copies+clears the manager queue before dispatch, so
            // queue emptiness would not prove suppression — the selection does.)
            // A move only starts a scroll (HPA-1222), so check the list is not moving.
            Assert.False(display.IsScrolling);
            Assert.Equal("A", display.SelectedSong!.Title);
        }

        [Fact]
        public void ProcessInputCommands_OpenSearch_OnRecentPlays_ShouldContinueRemainingCommands()
        {
            // Off All Songs, OpenSearch is a no-op (there is no Search UI on Recent Plays),
            // so the drain must continue: a queued MoveDown still moves the selection.
            var (stage, tabs) = CreateStageWithTabs();
            var display = new SongListDisplay
            {
                CurrentList = [CreateScoreNode("A"), CreateScoreNode("B")]
            };
            var fakeTextSource = new Mock<ITextInputSource>();
            var modal = new SongSearchFilterModal(fakeTextSource.Object);
            var inputManager = new QueuedInputManager();

            AttachCoreUi(stage, display: display);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("A"), CreateScoreNode("B") });
            SetPrivateField(stage, "_inputManager", inputManager);
            tabs.SetActiveTabQuiet(SongSelectionTab.RecentPlays);

            inputManager.Enqueue(new InputCommand(InputCommandType.OpenSearch, 0.0));
            inputManager.Enqueue(new InputCommand(InputCommandType.MoveDown, 0.0));

            InvokePrivateMethod(stage, "ProcessInputCommands");

            // Search is unavailable off All Songs: the modal stays closed...
            Assert.False(modal.IsOpen);
            // ...and the queued MoveDown still executes: selection moves to B.
            display.FinishScroll();
            Assert.Equal("B", display.SelectedSong!.Title);
        }

        #endregion

        #region OpenSearchFilterModal – no reset, next click still registers (P3 fix)

        [Fact]
        public void OpenSearchFilterModal_WhenButtonAlreadyPressed_ShouldStillDetectTheNextClick()
        {
            // Reopening the modal no longer resets the mouse edge state: a button that
            // was already pressed when the modal opened gives it no click, and the next
            // fresh press still registers. Frames run through the mouseStateProvider.
            var mouseState = DTXMania.Test.Helpers.TestMouseStates.At(500, 295, pressed: false);
            var stage = CreateStage(mouseStateProvider: () => mouseState);
            var inputManager = new CommandSimulatingInputManager();
            SetPrivateField(stage, "_inputManager", inputManager);

            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            SetPrivateField(stage, "_searchFilterModal", modal);
            SetPrivateField(stage, "_currentSongList", new List<SongListNode> { CreateScoreNode("S") });

            // Released frame, then a press over what is (not yet) the modal — with no
            // overlay open and no corner-tab control, the click routes nowhere.
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(500, 295, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");

            // Open the modal while the button stays pressed (no reset anymore).
            InvokePrivateMethod(stage, "OpenSearchFilterModal");
            Assert.True(modal.IsOpen);

            // Held frame: no press edge, so the modal sees no click (focus stays SearchBox).
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(500, 295, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(SongSearchFilterModal.Field.SearchBox, modal.FocusedField);

            // Release frame, then a fresh press: the first click registers (MinLevel).
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(500, 295, pressed: false);
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(500, 295, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");
            Assert.Equal(SongSearchFilterModal.Field.MinLevel, modal.FocusedField);
        }

        [Fact]
        public void HandleInput_ClickThatClosesSearchFilter_ShouldNotAlsoSwitchTab()
        {
            // The frame's single click is consumed by the modal; the same update must
            // not ALSO route it to the corner tabs (the modal branch returns before
            // corner-tab routing runs). After the closing press the button stays held
            // while moving over the INACTIVE Recent icon, so a level-based (non-edge)
            // click regression would leak the switch here.
            var mouseState = DTXMania.Test.Helpers.TestMouseStates.At(600, 438, pressed: false);
            var (stage, tabs) = CreateStageWithTabs(mouseStateProvider: () => mouseState);
            SetPrivateField(stage, "_inputManager", new DTXMania.Test.Helpers.FakeInputManager());
            SetPrivateField(stage, "_cornerTabs", CreateLoadedCornerTabs());
            var cursorSound = new Mock<ISound>();
            SetPrivateField(stage, "_cursorMoveSound", cursorSound.Object);

            var modal = new SongSearchFilterModal(new Mock<ITextInputSource>().Object);
            modal.Open(SongFilterCriteria.Default);
            SetPrivateField(stage, "_searchFilterModal", modal);

            // (600, 438) is the Reset button: the press fires FilterReset and closes the modal.
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(600, 438, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");

            Assert.False(modal.IsOpen);

            // Held frames moved over the inactive Recent icon (and its release): no new
            // press edge, so the closing click must not also switch the tab.
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: true);
            InvokePrivateMethod(stage, "HandleInput");
            mouseState = DTXMania.Test.Helpers.TestMouseStates.At(936, 40, pressed: false);
            InvokePrivateMethod(stage, "HandleInput");

            Assert.Equal(SongSelectionTab.AllSongs, tabs.ActiveTab);
            cursorSound.Verify(
                x => x.Play(SongSelectionUILayout.Audio.NavigationSoundVolume),
                Times.Never);
        }

        #endregion

        private static string? TryFindRepositoryRoot()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);

            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "DTXMania.sln")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }

            return null;
        }

        #region RenderTarget Management Coverage

        [Fact]
        public void InitializeStageRenderTargets_WithGraphicsManager_ShouldCreateRenderTargetViaManager()
        {
            // Covers the refactored InitializeStageRenderTargets path that delegates directly
            // to _game.GraphicsManager.RenderTargetManager (no BaseGame cast).
            var renderTargetManager = new TestRenderTargetManager();
            var mockGraphicsManager = new Mock<IGraphicsManager>();
            mockGraphicsManager.SetupGet(g => g.RenderTargetManager).Returns(renderTargetManager);
            var mockGame = new Mock<IStageGame>();
            mockGame.SetupGet(g => g.GraphicsManager).Returns(mockGraphicsManager.Object);

            var stage = new SongSelectionStage(mockGame.Object);

            InvokePrivateMethod(stage, "InitializeStageRenderTargets");

            var stageRenderTarget = GetPrivateField<RenderTarget2D>(stage, "_stageRenderTarget");
            Assert.NotNull(stageRenderTarget);
            Assert.Same(stageRenderTarget, renderTargetManager.GetOrCreateRenderTarget("SongSelectionStage_Main", 1024, 1024));
        }

        [Fact]
        public void CleanupStageRenderTargets_WithExistingRenderTarget_ShouldRemoveViaManager()
        {
            // Covers the refactored CleanupStageRenderTargets path that delegates directly
            // to _game.GraphicsManager.RenderTargetManager (no BaseGame cast / no fallback).
            var renderTargetManager = new TestRenderTargetManager();
            var mockGraphicsManager = new Mock<IGraphicsManager>();
            mockGraphicsManager.SetupGet(g => g.RenderTargetManager).Returns(renderTargetManager);
            var mockGame = new Mock<IStageGame>();
            mockGame.SetupGet(g => g.GraphicsManager).Returns(mockGraphicsManager.Object);

            var stage = new SongSelectionStage(mockGame.Object);

            // Initialize so a render target exists in the manager and on the stage
            InvokePrivateMethod(stage, "InitializeStageRenderTargets");
            Assert.NotNull(GetPrivateField<RenderTarget2D>(stage, "_stageRenderTarget"));

            // Now clean up — should remove from the manager and null out the field
            InvokePrivateMethod(stage, "CleanupStageRenderTargets");

            Assert.Null(GetPrivateField<RenderTarget2D>(stage, "_stageRenderTarget"));
        }

        /// <summary>
        /// Test-only <see cref="RenderTargetManager"/> that overrides <see cref="RenderTargetManager.CreateRenderTarget"/>
        /// to return an uninitialized <see cref="RenderTarget2D"/> instead of calling the GraphicsDevice constructor,
        /// so render-target management paths can be exercised without a live graphics device.
        /// </summary>
        private sealed class TestRenderTargetManager : RenderTargetManager
        {
#pragma warning disable SYSLIB0050
            private static readonly GraphicsDevice _stubDevice =
                (GraphicsDevice)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GraphicsDevice));
#pragma warning restore SYSLIB0050

            public TestRenderTargetManager() : base(_stubDevice) { }

            protected override RenderTarget2D CreateRenderTarget(
                int width, int height, SurfaceFormat format, DepthFormat depthFormat, int multiSampleCount)
            {
#pragma warning disable SYSLIB0050
                return (RenderTarget2D)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(RenderTarget2D));
#pragma warning restore SYSLIB0050
            }
        }

        #endregion

        #region HPA-1165: consolidated status message (ResolveCurrentStatusMessage)

        /// <summary>Every status text the stage can draw at the empty-message spot, or none.</summary>
        public enum StatusMessageScenario
        {
            RecentEmpty,
            RecentFailed,
            BookmarksEmpty,
            BookmarksFailed,
            NoFilterMatch,
            EmptyLibrary,
            SongsAvailable,
            OverlayOpen,
        }

        // Third column: the message's original draw layer relative to DrawTabBar —
        // filter-empty and library recovery drew BEFORE it, Recent/Bookmarks AFTER.
        public static IEnumerable<object[]> StatusMessageScenarios()
        {
            yield return new object[] { StatusMessageScenario.RecentEmpty, "No recent plays yet", false };
            yield return new object[] { StatusMessageScenario.RecentFailed, "Could not load recent plays", false };
            yield return new object[] { StatusMessageScenario.BookmarksEmpty, "No bookmarks yet", false };
            yield return new object[] { StatusMessageScenario.BookmarksFailed, "Could not load bookmarks", false };
            yield return new object[] { StatusMessageScenario.NoFilterMatch, "No songs match this filter", true };
            yield return new object[] { StatusMessageScenario.EmptyLibrary, "No usable song folder - see CONFIG > Song Folders", true };
            yield return new object[] { StatusMessageScenario.SongsAvailable, null, false };
            yield return new object[] { StatusMessageScenario.OverlayOpen, null, false };
        }

        [Theory]
        [MemberData(nameof(StatusMessageScenarios))]
        public void ResolveCurrentStatusMessage_PerScenario_ShouldReturnExpectedMessage(
            StatusMessageScenario scenario,
            string? expectedMessage,
            bool expectedDrawsBeforeTabBar)
        {
            var stage = CreateStatusScenarioStage(scenario);

            var (message, drawsBeforeTabBar) = stage.ResolveCurrentStatusMessage();
            Assert.Equal(expectedMessage, message);
            Assert.Equal(expectedDrawsBeforeTabBar, drawsBeforeTabBar);
        }

        [Fact]
        public void DrawStatusMessage_LibraryRecoveryText_ShouldBeCutToTheSongBar()
        {
            var stage = CreateStatusScenarioStage(StatusMessageScenario.EmptyLibrary);
            var font = new Mock<IFont>();
            font.Setup(value => value.MeasureString(It.IsAny<string>()))
                .Returns<string>(text => new Vector2(text.Length * 10f, 14f));
            SetPrivateField(stage, "_font", font.Object);

            InvokePrivateMethod(stage, "DrawStatusMessage",
                null!, stage.ResolveCurrentStatusMessage().Message!);

            // 41 letters of 10 px are all that fit the 410 px the song bar leaves.
            font.Verify(value => value.DrawString(
                null!, "No usable song folder - see CONFIG > S...", It.IsAny<Vector2>(), It.IsAny<Color>()),
                Times.Once);
        }

        // Headless stage with core UI attached, a measuring mock font, and a live
        // background scope so flat-tab loads can complete on the update thread.
        private static void PrepareStatusScenarioStage(SongSelectionStage stage)
        {
            AttachCoreUi(stage, new SongListDisplay());
            SetPrivateField(stage, "_uiManager", null);
            SetPrivateField(stage, "_currentPhase", StagePhase.Normal);
            SetPrivateField(stage, "_font", CreateStatusFontMock().Object);
            stage.InstallTestBackgroundScope();
        }

        private static Mock<IFont> CreateStatusFontMock()
        {
            var font = new Mock<IFont>();
            font.Setup(value => value.MeasureString(It.IsAny<string>()))
                .Returns<string>(text => new Vector2(text.Length * 8f, 14f));
            return font;
        }

        private static bool UpdateUntilStatusReady(SongSelectionStage stage, Func<bool> condition)
        {
            return SpinWait.SpinUntil(
                () =>
                {
                    stage.Update(0.016);
                    return condition();
                },
                TimeSpan.FromSeconds(5));
        }

        private static SongSelectionStage CreateStatusScenarioStage(StatusMessageScenario scenario)
        {
            switch (scenario)
            {
                case StatusMessageScenario.RecentEmpty:
                    {
                        var (stage, tabs) = CreateStageWithTabs(
                            loadRecentPlaysAsync: () => Task.FromResult(new List<SongListNode>()));
                        PrepareStatusScenarioStage(stage);
                        InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
                        Assert.True(UpdateUntilStatusReady(stage, () => tabs.ShowEmptyRecentMessage),
                            "the empty recent-plays load was not applied on the update thread");
                        return stage;
                    }

                case StatusMessageScenario.RecentFailed:
                    {
                        var (stage, tabs) = CreateStageWithTabs(
                            loadRecentPlaysAsync: () => Task.FromException<List<SongListNode>>(
                                new InvalidOperationException("recent plays unavailable")));
                        PrepareStatusScenarioStage(stage);
                        InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.RecentPlays);
                        Assert.True(UpdateUntilStatusReady(stage, () => tabs.RecentPlaysLoadFailed),
                            "the failed recent-plays load was not applied on the update thread");
                        return stage;
                    }

                case StatusMessageScenario.BookmarksEmpty:
                    {
                        var (stage, tabs) = CreateStageWithTabs(
                            loadBookmarkedNodesAsync: () => Task.FromResult(new List<SongListNode>()));
                        PrepareStatusScenarioStage(stage);
                        InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);
                        Assert.True(UpdateUntilStatusReady(stage, () => tabs.ShowEmptyBookmarksMessage),
                            "the empty bookmarks load was not applied on the update thread");
                        return stage;
                    }

                case StatusMessageScenario.BookmarksFailed:
                    {
                        var (stage, tabs) = CreateStageWithTabs(
                            loadBookmarkedNodesAsync: () => Task.FromException<List<SongListNode>>(
                                new InvalidOperationException("bookmarks unavailable")));
                        PrepareStatusScenarioStage(stage);
                        InvokePrivateMethod(stage, "SwitchToTab", SongSelectionTab.Bookmarks);
                        Assert.True(UpdateUntilStatusReady(stage, () => tabs.BookmarksLoadFailed),
                            "the failed bookmarks load was not applied on the update thread");
                        return stage;
                    }

                case StatusMessageScenario.NoFilterMatch:
                    {
                        var stage = CreateStage();
                        PrepareStatusScenarioStage(stage);
                        SetPrivateField(stage, "_filteredView", new List<FilteredSongResult>());
                        SetPrivateField(stage, "_showEmptyFilterMessage", true);
                        return stage;
                    }

                case StatusMessageScenario.EmptyLibrary:
                    {
                        var (stage, intake) = CreateStageWithIntake();
                        PrepareStatusScenarioStage(stage);
                        intake.Install(new SongLibrarySnapshot(
                            version: 1,
                            rootSongs: Array.Empty<SongListNode>(),
                            activeRoots: Array.Empty<string>(),
                            enumeratedFileCount: 0,
                            discoveredScoreCount: 0));
                        return stage;
                    }

                case StatusMessageScenario.SongsAvailable:
                    {
                        var stage = CreateStage();
                        PrepareStatusScenarioStage(stage);
                        return stage;
                    }

                case StatusMessageScenario.OverlayOpen:
                    {
                        var stage = CreateStage();
                        PrepareStatusScenarioStage(stage);
                        SetPrivateField(stage, "_filteredView", new List<FilteredSongResult>());
                        SetPrivateField(stage, "_showEmptyFilterMessage", true);
                        var popup = new QuickSettingsPopup();
                        popup.Open(Array.Empty<IConfigItem>());
                        SetPrivateField(stage, "_quickSettingsPopup", popup);
                        return stage;
                    }

                default:
                    throw new ArgumentException($"unknown scenario: {scenario}", nameof(scenario));
            }
        }

        #endregion
    }
}
