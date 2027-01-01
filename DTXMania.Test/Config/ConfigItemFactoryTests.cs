#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Config;
using DTXMania.Test.TestData;
using Xunit;

namespace DTXMania.Test.Config
{
    /// <summary>
    /// HPA-803 phase-3 factory contracts. Widget-type expectations, post-edit
    /// values and persisted strings are independent literals; the mutation and
    /// persistence assertions run through a real ConfigManager/SQLite store so
    /// a factory that writes ConfigData directly (bypassing the typed mutation
    /// path) cannot pass.
    /// </summary>
    [Collection("AppPaths")]
    [Trait("Category", "Unit")]
    public sealed class ConfigItemFactoryTests : IDisposable
    {
        private readonly string _root;
        private readonly string? _previousAppDataRoot;

        public ConfigItemFactoryTests()
        {
            _root = Path.Combine(Path.GetTempPath(),
                "dtxmania-item-factory-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _root);
        }

        public void Dispose()
        {
            SqliteTestPools.ClearForFile(DbPath);
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _previousAppDataRoot);
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private string DbPath => Path.Combine(_root, "config.db");

        private ConfigManager CreateManager() => new(DbPath);

        public static IEnumerable<object[]> VisibleOrdinaryDescriptorKeys =>
            ConfigSettings.All
                .Where(setting => setting.Label != null)
                .Select(setting => new object[] { setting.Key });

        private static IScalarSetting Descriptor(string key) =>
            ConfigSettings.All.Single(setting => setting.Key == key);

        private static IConfigItem CreateItem(IScalarSetting setting, IConfigManager manager)
        {
            var create = typeof(ConfigItemFactory)
                .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(method => method.Name == "Create" && method.IsGenericMethodDefinition);
            return (IConfigItem)create
                .MakeGenericMethod(setting.ValueType)
                .Invoke(null, new object?[] { setting, manager, null, null })!;
        }

        private static bool HasPendingSave(ConfigManager manager) =>
            ReflectionHelpers.GetPrivateField<bool>(manager, "_hasPendingSave");

        private static readonly IReadOnlyDictionary<string, (Type WidgetType, object Value, string Persisted)> NextFromDefaultExpectations =
            new Dictionary<string, (Type WidgetType, object Value, string Persisted)>(StringComparer.Ordinal)
            {
                ["FullScreen"] = (typeof(ToggleConfigItem), true, "True"),
                ["VSyncWait"] = (typeof(ToggleConfigItem), false, "False"),
                ["InputAdjustMs"] = (typeof(IntegerConfigItem), 1, "1"),
                ["RandomSelectFromSubBox"] = (typeof(ToggleConfigItem), true, "True"),
                ["ScrollSpeed"] = (typeof(IntegerConfigItem), 150, "150"),
                ["LaneDisplayMode"] = (typeof(DropdownConfigItem), DrumsLaneDisplayMode.LaneOff, "LaneOff"),
                ["NoteDisplayStyle"] = (typeof(DropdownConfigItem), DrumsNoteDisplayStyle.Tab, "Tab"),
                ["ShowTabPadNames"] = (typeof(ToggleConfigItem), true, "True"),
                ["ColorTabNotes"] = (typeof(ToggleConfigItem), false, "False"),
                ["ShowJudgementLine"] = (typeof(ToggleConfigItem), false, "False"),
                ["EnableLaneFlush"] = (typeof(ToggleConfigItem), true, "True"),
                ["ShowCombo"] = (typeof(ToggleConfigItem), false, "False"),
                ["ShowHitTimingFeedback"] = (typeof(ToggleConfigItem), true, "True"),
                ["PlaySpeedPercent"] = (typeof(IntegerConfigItem), 105, "105"),
                ["PitchSemitones"] = (typeof(IntegerConfigItem), 1, "1"),
                ["Metronome"] = (typeof(ToggleConfigItem), true, "True"),
                ["MetronomeVolume"] = (typeof(IntegerConfigItem), 80, "80"),
                ["AutoAddGauge"] = (typeof(ToggleConfigItem), false, "False"),
                ["NoFail"] = (typeof(ToggleConfigItem), true, "True"),
                ["Risky"] = (typeof(IntegerConfigItem), 1, "1"),
                ["DamageLevel"] = (typeof(DropdownConfigItem), GaugeDamageLevel.High, "High"),
                ["ShareCymbalLanes"] = (typeof(ToggleConfigItem), true, "True"),
                ["ColorCodeLeftBass"] = (typeof(ToggleConfigItem), true, "True"),
            };

        [Fact]
        public void VisibleDescriptorKeys_ShouldBeExactlyThe23IndependentOrdinarySettings()
        {
            Assert.Equal(
                new[]
                {
                    "ScrollSpeed", "PlaySpeedPercent", "PitchSemitones", "Metronome", "MetronomeVolume",
                    "RandomSelectFromSubBox", "NoFail", "Risky", "DamageLevel",
                    "AutoAddGauge", "LaneDisplayMode", "NoteDisplayStyle", "ShowTabPadNames", "ColorTabNotes",
                    "ShowJudgementLine", "EnableLaneFlush", "ShowCombo",
                    "ShowHitTimingFeedback", "ShareCymbalLanes", "ColorCodeLeftBass", "InputAdjustMs",
                    "FullScreen", "VSyncWait",
                }.OrderBy(key => key, StringComparer.Ordinal),
                VisibleOrdinaryDescriptorKeys
                    .Select(row => (string)row[0])
                    .OrderBy(key => key, StringComparer.Ordinal));
        }

        [Theory]
        [MemberData(nameof(VisibleOrdinaryDescriptorKeys))]
        public void Create_ForEveryVisibleDescriptor_ShouldBuildTheExpectedExistingWidgetType(string key)
        {
            var setting = Descriptor(key);
            Assert.True(NextFromDefaultExpectations.ContainsKey(key),
                $"Missing independent widget expectation for '{key}'.");
            var manager = CreateManager();

            var item = CreateItem(setting, manager);

            Assert.Equal(NextFromDefaultExpectations[key].WidgetType, item.GetType());
        }

        [Theory]
        [MemberData(nameof(VisibleOrdinaryDescriptorKeys))]
        public void Create_ForEveryVisibleDescriptor_ShouldEditThroughTheRealTypedMutationPath(string key)
        {
            var setting = Descriptor(key);
            Assert.True(NextFromDefaultExpectations.ContainsKey(key),
                $"Missing independent next-value expectation for '{key}'.");
            var expected = NextFromDefaultExpectations[key];
            var manager = CreateManager();
            manager.LoadConfig();
            manager.FlushPendingSave();
            Assert.False(HasPendingSave(manager));
            var item = CreateItem(setting, manager);

            item.NextValue();

            Assert.Equal(expected.Value, setting.GetBoxed(manager.Config));
            Assert.True(HasPendingSave(manager));

            manager.FlushPendingSave();

            var rows = new SqliteConfigStore(DbPath).Load();
            Assert.Equal(expected.Persisted, rows[key]);
        }

        [Theory]
        [InlineData("ScrollSpeed", "Scroll Speed: x1.0", "Sets how fast notes scroll down the lanes.")]
        [InlineData("ShareCymbalLanes", "Cymbal Group: Separate", "Shared lets CY and RD pads hit each other's notes, like NX's CY Group.")]
        [InlineData("ColorCodeLeftBass", "LBD Graphics: Type A", "Type B draws left bass chips apart from LP chips, like NX's LBDGraphics.")]
        [InlineData("LaneDisplayMode", "Lane Display: ALL ON", "Controls drum lane background and measure line visibility. No effect when Note Display is TAB.")]
        public void Create_ShouldUseIndependentMetadataTextAndFormatters(
            string key,
            string expectedDisplayText,
            string expectedDescription)
        {
            var item = CreateItem(Descriptor(key), CreateManager());

            Assert.Equal(expectedDisplayText, item.GetDisplayText());
            Assert.Equal(expectedDescription, item.Description);
        }

        [Fact]
        public void EnumDescriptors_OptionTables_ShouldBeTypedToTheirSettingValues()
        {
            IEnumOptionTable<DrumsLaneDisplayMode> laneOptions = ConfigSettings.LaneDisplayMode.EnumOptions!;
            Assert.Equal("LANE OFF", laneOptions.ToLabel(DrumsLaneDisplayMode.LaneOff));
            Assert.Equal(DrumsLaneDisplayMode.LaneOff, laneOptions.FromLabel("LANE OFF"));

            IEnumOptionTable<DrumsNoteDisplayStyle> noteOptions = ConfigSettings.NoteDisplayStyle.EnumOptions!;
            Assert.Equal("TAB", noteOptions.ToLabel(DrumsNoteDisplayStyle.Tab));
            Assert.Equal(DrumsNoteDisplayStyle.Tab, noteOptions.FromLabel("TAB"));

            IEnumOptionTable<GaugeDamageLevel> damageOptions = ConfigSettings.DamageLevel.EnumOptions!;
            Assert.Equal("High", damageOptions.ToLabel(GaugeDamageLevel.High));
            Assert.Equal(GaugeDamageLevel.High, damageOptions.FromLabel("High"));
        }

        [Fact]
        public void Create_WithViewLocalOverrides_ShouldUseThemWithoutUnifyingScreenPolicy()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.FlushPendingSave();
            var ignoredEdits = new List<int>();
            var item = ConfigItemFactory.Create(
                ConfigSettings.PlaySpeedPercent,
                manager,
                setValueOverride: value => ignoredEdits.Add(value),
                descriptionOverride: string.Empty);

            Assert.Equal(string.Empty, item.Description);

            item.NextValue();

            Assert.Equal(new[] { 105 }, ignoredEdits);
            Assert.Equal(PlaySpeedRange.Default, manager.Config.PlaySpeedPercent);
            Assert.False(HasPendingSave(manager));
        }
    }
}
