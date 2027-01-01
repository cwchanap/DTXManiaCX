#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.Utilities;
using DTXMania.Test.Helpers;
using DTXMania.Test.Stage;
using DTXMania.Test.TestData;
using Xunit;

namespace DTXMania.Test.Config
{
    /// <summary>
    /// HPA-803 phase-0 baseline contract. The expected strings are independent
    /// literals captured from the pre-refactor UI; they must not be derived from
    /// the production item construction code.
    /// </summary>
    [Trait("Category", "Unit")]
    public class ConfigSettingsGoldenContractTests : IDisposable
    {
        private readonly string _tempBase;
        private readonly string _systemSkinRoot;

        public ConfigSettingsGoldenContractTests()
        {
            _tempBase = Path.Combine(Path.GetTempPath(), "dtx-config-golden-" + Guid.NewGuid().ToString("N"));
            _systemSkinRoot = Path.Combine(_tempBase, "System");
            CreateSkin(Path.Combine(_systemSkinRoot, "CXNeon"));
        }

        public void Dispose()
        {
            try { Directory.Delete(_tempBase, recursive: true); } catch { /* best effort */ }
        }

        private static void CreateSkin(string directory)
        {
            var startupBackground = Path.Combine(directory, TexturePath.StartupBackground);
            Directory.CreateDirectory(Path.GetDirectoryName(startupBackground)!);
            File.WriteAllBytes(startupBackground, new byte[] { 0xFF });
        }

        private (ConfigStage Stage, InputManager InputManager, ConfigManager ConfigManager, MockResourceManager ResourceManager) CreateStage(
            bool ffmpegAvailable,
            Action<ConfigData>? configure = null)
        {
            var configManager = new ConfigManager();
            configManager.Config.SystemSkinRoot = _systemSkinRoot;
            configManager.Config.SkinPath = ConfigManager.DefaultSkinPathToken;
            configManager.Config.SongRoots.Clear();
            configManager.Config.SongRoots.Add(Path.Combine(_tempBase, "DTXFiles"));
            configure?.Invoke(configManager.Config);

            var resourceManager = new MockResourceManager();
            var bundledSkinRoot = SkinManager.ResolveBundledSystemSkinRootFromCandidates(
                AppPaths.GetBundledSystemSkinRootCandidates());
            Assert.NotNull(bundledSkinRoot);
            resourceManager.SetSkinPath(bundledSkinRoot);

            var availability = new FfmpegRuntimeAvailability(
                ffmpegAvailable,
                ffmpegAvailable ? null : "controlled baseline fixture",
                BinaryFolder: null);
            var (stage, inputManager) = ConfigStageTestFactory.CreateStage(
                configManager: configManager,
                resourceManager: resourceManager,
                ffmpegAvailability: availability);
            return (stage, inputManager, configManager, resourceManager);
        }

        private static List<ConfigCategory> BuildCategories(ConfigStage stage)
        {
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            var categories = ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories");
            Assert.NotNull(categories);
            return categories!;
        }

        private static void AssertCategoryShell(IReadOnlyList<ConfigCategory> categories)
        {
            Assert.Equal(
                new[] { "System", "Drums", "Exit" },
                categories.Select(category => category.Name).ToArray());
            Assert.Equal(
                new[]
                {
                    "System settings: display, audio, skin, file paths, and system key bindings.",
                    "Drum gameplay settings and drum pad key bindings.",
                    "Save changes and return to the title screen."
                },
                categories.Select(category => category.Description).ToArray());
            Assert.Empty(categories[2].Items);
        }

        private static void AssertItemContract(
            IReadOnlyList<IConfigItem> actualItems,
            IReadOnlyList<(string DisplayText, string Description)> expectedItems)
        {
            Assert.Equal(expectedItems.Count, actualItems.Count);
            for (var index = 0; index < expectedItems.Count; index++)
            {
                Assert.Equal(expectedItems[index].DisplayText, actualItems[index].GetDisplayText());
                Assert.Equal(expectedItems[index].Description, actualItems[index].Description);
            }
        }

        [Fact]
        public void ConfigStageDefaultItems_ShouldMatchBaselineContract()
        {
            var (stage, inputManager, _, resourceManager) = CreateStage(ffmpegAvailable: true);
            using (inputManager)
            using (resourceManager)
            {
                var categories = BuildCategories(stage);

                AssertCategoryShell(categories);
                AssertItemContract(categories[0].Items, new[]
                {
                    ("Screen Resolution: 1280x720", "Sets the game window resolution."),
                    ("Fullscreen: OFF", "Toggles fullscreen display mode."),
                    ("VSync Wait: ON", "Syncs drawing to the monitor refresh rate to reduce tearing."),
                    ("Input Adjust: 0 ms", "Shifts every hit by this many ms before judging, like NX. If results show hits late, lower it."),
                    ("Skin: Default", "Switches the UI skin. Applies immediately; other screens update on entry."),
                    ("Song Folders: 1 folder", "Edit the ordered song folders. Apply saves the list and triggers one live reload."),
                    ("Random Select Sub-BOXes: OFF", "Include songs inside descendant BOXes when using RANDOM SELECT."),
                    ("> System Key Mapping", "Assign keys for menu and system commands."),
                    ("> Import NX Scores", "Import DTXManiaNX scores into the legacy 1.00x score bucket.")
                });
                AssertItemContract(categories[1].Items, new[]
                {
                    ("Scroll Speed: x1.0", "Sets how fast notes scroll down the lanes."),
                    ("Lane Display: ALL ON", "Controls drum lane background and measure line visibility. No effect when Note Display is TAB."),
                    ("Note Display: LANES", "Selects how notes are presented during gameplay."),
                    ("Tab Pad Names: OFF", "Writes each pad's name beside its picture when Note Display is TAB. CX Neon skin only."),
                    ("Tab Note Colors: ON", "Draws TAB notes in the colors of their drum pads. OFF draws them white. CX Neon skin only."),
                    ("Judge Line: ON", "Toggles the judgement line during gameplay. No effect when Note Display is TAB."),
                    ("Lane Flush: OFF", "Toggles the lane flash effect when a drum is hit. No effect when Note Display is TAB."),
                    ("Combo: ON", "Toggles the combo counter during gameplay."),
                    ("Hit Timing Feedback: OFF", "Toggles hit timing feedback during gameplay."),
                    ("Play Speed: 1.00x", "Sets gameplay tempo independently from visual scroll speed."),
                    ("Pitch: 0 st", "Shifts audio pitch without changing the selected gameplay speed."),
                    ("Metronome: OFF", "Accents each measure start and clicks later quarter-note beats during gameplay."),
                    ("Metronome Volume: 70%", "Adjusts the extra clicks when Metronome is on. Practice songs have their own fixed-volume clicks."),
                    ("Auto Play: None", "Enables or disables Auto Play for all drum lanes."),
                    ("Left Cymbal: OFF", "Toggles Auto Play for the Left Cymbal lane."),
                    ("Hi-Hat: OFF", "Toggles Auto Play for the Hi-Hat lane."),
                    ("Left Pedal: OFF", "DTX 0x1B and 0x1C share lane 2 (Left Pedal)."),
                    ("Snare: OFF", "Toggles Auto Play for the Snare lane."),
                    ("High Tom: OFF", "Toggles Auto Play for the High Tom lane."),
                    ("Bass Drum: OFF", "Toggles Auto Play for the Bass Drum lane."),
                    ("Low Tom: OFF", "Toggles Auto Play for the Low Tom lane."),
                    ("Floor Tom: OFF", "Toggles Auto Play for the Floor Tom lane."),
                    ("Cymbal: OFF", "Toggles Auto Play for the Cymbal lane."),
                    ("Ride: OFF", "Toggles Auto Play for the Ride lane."),
                    ("Auto Add Gauge: ON", "Allow Auto Play judgements to change the life gauge."),
                    ("No Fail: OFF", "Continue playing without entering a failed gauge state."),
                    ("Risky: Off", "Fail after this many Poor/Miss judgements. Off uses the life gauge."),
                    ("Damage Level: Normal", "Controls Miss damage to the life gauge."),
                    ("Cymbal Group: Separate", "Shared lets CY and RD pads hit each other's notes, like NX's CY Group."),
                    ("LBD Graphics: Type A", "Type B draws left bass chips apart from LP chips, like NX's LBDGraphics."),
                    ("> Drum Key Mapping", "Assign keys for each drum lane.")
                });
            }
        }

        [Fact]
        public void ConfigStageRepresentativeNonDefaultItems_ShouldMatchBaselineContract()
        {
            var (stage, inputManager, _, resourceManager) = CreateStage(
                ffmpegAvailable: false,
                config =>
                {
                    config.ScreenWidth = 1920;
                    config.ScreenHeight = 1080;
                    config.FullScreen = true;
                    config.VSyncWait = false;
                    config.InputAdjustMs = -12;
                    config.SongRoots.Add(Path.Combine(_tempBase, "MoreSongs"));
                    config.RandomSelectFromSubBox = true;
                    config.ScrollSpeed = 150;
                    config.LaneDisplayMode = DrumsLaneDisplayMode.LaneOff;
                    config.NoteDisplayStyle = DrumsNoteDisplayStyle.Tab;
                    config.ShowTabPadNames = true;
                    config.ColorTabNotes = false;
                    config.ShowJudgementLine = false;
                    config.EnableLaneFlush = true;
                    config.ShowCombo = false;
                    config.ShowHitTimingFeedback = true;
                    config.PlaySpeedPercent = 125;
                    config.PitchSemitones = 3;
                    config.Metronome = true;
                    config.MetronomeVolume = 40;
                    config.AutoPlayLanes.UnionWith(new[] { 0, 2, 5 });
                    config.AutoAddGauge = false;
                    config.NoFail = true;
                    config.Risky = 7;
                    config.DamageLevel = GaugeDamageLevel.High;
                    config.ShareCymbalLanes = true;
                    config.ColorCodeLeftBass = true;
                });
            using (inputManager)
            using (resourceManager)
            {
                var categories = BuildCategories(stage);

                AssertCategoryShell(categories);
                AssertItemContract(categories[0].Items, new[]
                {
                    ("Screen Resolution: 1920x1080", "Sets the game window resolution."),
                    ("Fullscreen: ON", "Toggles fullscreen display mode."),
                    ("VSync Wait: OFF", "Syncs drawing to the monitor refresh rate to reduce tearing."),
                    ("Input Adjust: -12 ms", "Shifts every hit by this many ms before judging, like NX. If results show hits late, lower it."),
                    ("Skin: Default", "Switches the UI skin. Applies immediately; other screens update on entry."),
                    ("Song Folders: 2 folders", "Edit the ordered song folders. Apply saves the list and triggers one live reload."),
                    ("Random Select Sub-BOXes: ON", "Include songs inside descendant BOXes when using RANDOM SELECT."),
                    ("> System Key Mapping", "Assign keys for menu and system commands."),
                    ("> Import NX Scores", "Import DTXManiaNX scores into the legacy 1.00x score bucket.")
                });
                AssertItemContract(categories[1].Items, new[]
                {
                    ("Scroll Speed: x1.5", "Sets how fast notes scroll down the lanes."),
                    ("Lane Display: LANE OFF", "Controls drum lane background and measure line visibility. No effect when Note Display is TAB."),
                    ("Note Display: TAB", "Selects how notes are presented during gameplay."),
                    ("Tab Pad Names: ON", "Writes each pad's name beside its picture when Note Display is TAB. CX Neon skin only."),
                    ("Tab Note Colors: OFF", "Draws TAB notes in the colors of their drum pads. OFF draws them white. CX Neon skin only."),
                    ("Judge Line: OFF", "Toggles the judgement line during gameplay. No effect when Note Display is TAB."),
                    ("Lane Flush: ON", "Toggles the lane flash effect when a drum is hit. No effect when Note Display is TAB."),
                    ("Combo: OFF", "Toggles the combo counter during gameplay."),
                    ("Hit Timing Feedback: ON", "Toggles hit timing feedback during gameplay."),
                    ("Play Speed: 1.25x", "Sets gameplay tempo independently from visual scroll speed. FFmpeg unavailable; reset Play Speed to 1.00x and Pitch to 0 st before playing."),
                    ("Pitch: +3 st", "Shifts audio pitch without changing the selected gameplay speed. FFmpeg unavailable; reset Play Speed to 1.00x and Pitch to 0 st before playing."),
                    ("Metronome: ON", "Accents each measure start and clicks later quarter-note beats during gameplay."),
                    ("Metronome Volume: 40%", "Adjusts the extra clicks when Metronome is on. Practice songs have their own fixed-volume clicks."),
                    ("Auto Play: Mixed", "Enables or disables Auto Play for all drum lanes."),
                    ("Left Cymbal: ON", "Toggles Auto Play for the Left Cymbal lane."),
                    ("Hi-Hat: OFF", "Toggles Auto Play for the Hi-Hat lane."),
                    ("Left Pedal: ON", "DTX 0x1B and 0x1C share lane 2 (Left Pedal)."),
                    ("Snare: OFF", "Toggles Auto Play for the Snare lane."),
                    ("High Tom: OFF", "Toggles Auto Play for the High Tom lane."),
                    ("Bass Drum: ON", "Toggles Auto Play for the Bass Drum lane."),
                    ("Low Tom: OFF", "Toggles Auto Play for the Low Tom lane."),
                    ("Floor Tom: OFF", "Toggles Auto Play for the Floor Tom lane."),
                    ("Cymbal: OFF", "Toggles Auto Play for the Cymbal lane."),
                    ("Ride: OFF", "Toggles Auto Play for the Ride lane."),
                    ("Auto Add Gauge: OFF", "Allow Auto Play judgements to change the life gauge."),
                    ("No Fail: ON", "Continue playing without entering a failed gauge state."),
                    ("Risky: 7", "Fail after this many Poor/Miss judgements. Off uses the life gauge."),
                    ("Damage Level: High", "Controls Miss damage to the life gauge."),
                    ("Cymbal Group: Shared", "Shared lets CY and RD pads hit each other's notes, like NX's CY Group."),
                    ("LBD Graphics: Type B", "Type B draws left bass chips apart from LP chips, like NX's LBDGraphics."),
                    ("> Drum Key Mapping", "Assign keys for each drum lane.")
                });
            }
        }

        [Fact]
        public void QuickSettingsDefaultItems_ShouldMatchBaselineContract()
        {
            var config = new ConfigManager();
            var items = QuickSettingsPopup.CreateItems(config, () => true);

            AssertItemContract(items, new[]
            {
                ("Auto Mode: OFF", ""),
                ("Scroll Speed: x1.0", ""),
                ("Play Speed: 1.00x", ""),
                ("Risky: Off", ""),
                ("Lane Display: ALL ON", ""),
                ("Note Display: LANES", ""),
                ("No Fail: OFF", "")
            });
        }

        [Fact]
        public void QuickSettingsRepresentativeNonDefaultItems_ShouldMatchBaselineContract()
        {
            var config = new ConfigManager();
            config.Config.ScrollSpeed = 150;
            config.Config.PlaySpeedPercent = 125;
            config.Config.Risky = 7;
            config.Config.LaneDisplayMode = DrumsLaneDisplayMode.LaneOff;
            config.Config.NoteDisplayStyle = DrumsNoteDisplayStyle.Tab;
            config.Config.NoFail = true;
            config.Config.AutoPlayLanes.UnionWith(new[] { 0, 2, 5 });

            var items = QuickSettingsPopup.CreateItems(config, () => false);

            AssertItemContract(items, new[]
            {
                ("Auto Mode: Custom", ""),
                ("Scroll Speed: x1.5", ""),
                ("Play Speed: 1.25x", ""),
                ("Risky: 7", ""),
                ("Lane Display: LANE OFF", ""),
                ("Note Display: TAB", ""),
                ("No Fail: ON", "")
            });
        }
    }
}
