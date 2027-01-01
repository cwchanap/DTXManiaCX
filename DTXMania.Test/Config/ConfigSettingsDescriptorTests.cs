#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Config;
using DTXMania.Test.TestData;
using Xunit;

namespace DTXMania.Test.Config
{
    /// <summary>
    /// HPA-803 phase-2 permanent descriptor contracts: one typed scalar catalog
    /// (<see cref="ConfigSettings.All"/>) covers exactly the 32 live scalar
    /// ConfigData properties; the 23 ordinary edit handles are public
    /// <see cref="ConfigSetting{T}"/> instances while the nine persistence-only
    /// descriptors (SkinPath/SystemSkinRoot/UseBoxDefSkin/ScreenWidth/
    /// ScreenHeight/EnableGameApi/GameApiPort/GameApiKey/LibraryUrl) share the
    /// catalog without being assignable to the ordinary edit handle type. Reflection
    /// stays inside tests. Expected boundaries, labels and format strings are
    /// independently specified literals, not derived from the implementation.
    /// </summary>
    [Collection("AppPaths")]
    [Trait("Category", "Unit")]
    public sealed class ConfigSettingsDescriptorTests : IDisposable
    {
        private readonly string _root;
        private readonly string? _previousAppDataRoot;

        public ConfigSettingsDescriptorTests()
        {
            _root = Path.Combine(Path.GetTempPath(),
                "dtxmania-descriptor-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _root);
        }

        public void Dispose()
        {
            SqliteTestPools.ClearForDirectory(_root);
            Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _previousAppDataRoot);
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private ConfigManager CreateManager() =>
            new(Path.Combine(_root, "config.db"));

        private IReadOnlyDictionary<string, string> ReadRows() =>
            new SqliteConfigStore(Path.Combine(_root, "config.db")).Load();

        private static bool HasPendingSave(ConfigManager manager) =>
            ReflectionHelpers.GetPrivateField<bool>(manager, "_hasPendingSave");

        public static IEnumerable<object[]> AllDescriptorKeys =>
            ConfigSettings.All.Select(setting => new object[] { setting.Key });

        private static IScalarSetting Descriptor(string key) =>
            ConfigSettings.All.Single(setting => setting.Key == key);

        // ── Catalog shape ────────────────────────────────────────────────

        [Fact]
        public void All_ShouldHaveExactly32DescriptorsWithUniqueKeys()
        {
            Assert.Equal(32, ConfigSettings.All.Count);
            Assert.Equal(
                ConfigSettings.All.Count,
                ConfigSettings.All.Select(setting => setting.Key).Distinct(StringComparer.Ordinal).Count());
        }

        [Fact]
        public void All_DescriptorKeysAndTypes_ShouldMatchConfigDataProperties()
        {
            foreach (var setting in ConfigSettings.All)
            {
                var property = typeof(ConfigData).GetProperty(setting.Key);
                Assert.NotNull(property);
                Assert.Equal(property!.PropertyType, setting.ValueType);
            }
        }

        [Fact]
        public void ReflectionCoverage_ShouldRepresentEveryPublicReadWriteScalarPropertyExactlyOnce()
        {
            var scalarProperties = typeof(ConfigData)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.CanRead && property.CanWrite &&
                    (property.PropertyType.IsPrimitive ||
                     property.PropertyType.IsEnum ||
                     property.PropertyType == typeof(string)))
                .Select(property => property.Name)
                .ToArray();

            // Exactly the 32 live scalars — nothing missing, nothing extra.
            Assert.Equal(32, scalarProperties.Length);
            foreach (var name in scalarProperties)
            {
                Assert.Single(ConfigSettings.All, setting => setting.Key == name);
            }
        }

        [Fact]
        public void ReflectionCoverage_ShouldLeaveOnlyTheKnownCollectionsUnrepresented()
        {
            var represented = ConfigSettings.All.Select(setting => setting.Key).ToHashSet(StringComparer.Ordinal);
            var unrepresented = typeof(ConfigData)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => property.Name)
                .Where(name => !represented.Contains(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            // Dynamic row families stay out of the scalar table by design.
            Assert.Equal(
                new[]
                {
                    "AutoPlayLanes",
                    "KeyBindings",
                    "MidiVelocityThresholds",
                    "SongRoots",
                    "SystemKeyBindings",
                    "UnboundDrumButtons",
                    "UnboundDrumLanes",
                },
                unrepresented);
        }

        [Fact]
        public void OrdinaryHandles_ShouldBeExactlyThe23ExpectedPublicStatics()
        {
            var handleProperties = typeof(ConfigSettings)
                .GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(property => property.PropertyType.IsGenericType &&
                    property.PropertyType.GetGenericTypeDefinition() == typeof(ConfigSetting<>))
                .ToArray();

            var expectedNames = new[]
            {
                "ScrollSpeed", "PlaySpeedPercent", "PitchSemitones", "Metronome", "MetronomeVolume",
                "RandomSelectFromSubBox", "NoFail", "Risky", "DamageLevel",
                "AutoAddGauge", "LaneDisplayMode", "NoteDisplayStyle", "ShowTabPadNames", "ColorTabNotes",
                "ShowJudgementLine", "EnableLaneFlush", "ShowCombo",
                "ShowHitTimingFeedback", "ShareCymbalLanes", "ColorCodeLeftBass", "InputAdjustMs",
                "FullScreen", "VSyncWait",
            };
            Assert.Equal(
                expectedNames.OrderBy(name => name, StringComparer.Ordinal),
                handleProperties.Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));

            // Every ordinary handle is registered in the shared catalog and its
            // key/type line up with the ConfigData property of the same name.
            foreach (var property in handleProperties)
            {
                var handle = property.GetValue(null);
                Assert.NotNull(handle);
                Assert.Contains(ConfigSettings.All, setting => ReferenceEquals(setting, handle));
                Assert.Equal(property.Name, ((IScalarSetting)handle!).Key);
                Assert.Equal(
                    typeof(ConfigData).GetProperty(property.Name)!.PropertyType,
                    property.PropertyType.GetGenericArguments()[0]);
            }
            Assert.Equal(23, expectedNames.Length);
        }

        [Theory]
        [InlineData("SkinPath")]
        [InlineData("SystemSkinRoot")]
        [InlineData("UseBoxDefSkin")]
        [InlineData("ScreenWidth")]
        [InlineData("ScreenHeight")]
        [InlineData("EnableGameApi")]
        [InlineData("GameApiPort")]
        [InlineData("GameApiKey")]
        [InlineData("LibraryUrl")]
        public void PersistenceOnlyDescriptors_ShouldBeInCatalogButNotOrdinaryEditHandles(string key)
        {
            var setting = Descriptor(key);

            Assert.False(
                setting.GetType().IsGenericType &&
                setting.GetType().GetGenericTypeDefinition() == typeof(ConfigSetting<>),
                $"{key} must not be assignable to ConfigSetting<T> — it is persistence-only.");
        }

        [Theory]
        [InlineData("SkinPath")]
        [InlineData("SystemSkinRoot")]
        [InlineData("UseBoxDefSkin")]
        [InlineData("ScreenWidth")]
        [InlineData("ScreenHeight")]
        [InlineData("EnableGameApi")]
        [InlineData("GameApiPort")]
        [InlineData("GameApiKey")]
        [InlineData("LibraryUrl")]
        public void PersistenceOnlyDescriptors_ShouldHaveNoPublicHandle(string key)
        {
            Assert.Null(typeof(ConfigSettings).GetProperty(key, BindingFlags.Public | BindingFlags.Static));
        }

        [Fact]
        public void KeyLookup_ShouldBeExactAndOrdinal()
        {
            Assert.True(ConfigSettings.TryGetByKey("ScrollSpeed", out var match));
            Assert.Equal("ScrollSpeed", match!.Key);

            Assert.False(ConfigSettings.TryGetByKey("scrollspeed", out _));
            Assert.False(ConfigSettings.TryGetByKey("ScrollSpeed ", out _));
            Assert.False(ConfigSettings.TryGetByKey("UnknownSetting", out _));
            Assert.False(ConfigSettings.TryGetByKey("SongRoot.0", out _));
        }

        // ── Normalization boundaries (independent literals) ──────────────

        [Theory]
        [InlineData("ScrollSpeed", 30, 50)]
        [InlineData("ScrollSpeed", 425, 400)]
        [InlineData("ScrollSpeed", 117, 100)]
        [InlineData("ScrollSpeed", 130, 150)]
        [InlineData("ScrollSpeed", 200, 200)]
        [InlineData("PlaySpeedPercent", 49, 50)]
        [InlineData("PlaySpeedPercent", 128, 130)]
        [InlineData("PlaySpeedPercent", 147, 145)]
        [InlineData("PlaySpeedPercent", 151, 150)]
        [InlineData("PitchSemitones", -99, -12)]
        [InlineData("PitchSemitones", 99, 12)]
        [InlineData("PitchSemitones", 3, 3)]
        [InlineData("MetronomeVolume", 0, 10)]
        [InlineData("MetronomeVolume", 74, 70)]
        [InlineData("MetronomeVolume", 75, 80)]
        [InlineData("MetronomeVolume", 201, 200)]
        [InlineData("Risky", -4, 0)]
        [InlineData("Risky", 99, 10)]
        [InlineData("Risky", 7, 7)]
        // Input Adjust clamps to NX's InputAdjustTimeDrums range.
        [InlineData("InputAdjustMs", -150, -99)]
        [InlineData("InputAdjustMs", -12, -12)]
        [InlineData("InputAdjustMs", 150, 99)]
        // No dimension/API-port clamps exist by design.
        [InlineData("ScreenWidth", 0, 0)]
        [InlineData("ScreenWidth", 99999, 99999)]
        [InlineData("ScreenHeight", -1, -1)]
        [InlineData("GameApiPort", 0, 0)]
        [InlineData("GameApiPort", 65536, 65536)]
        public void Normalize_IntegerBoundaries_ShouldMatchIndependentExpectations(string key, int input, int expected)
        {
            Assert.Equal(expected, Descriptor(key).NormalizeBoxed(input));
        }

        [Fact]
        public void Normalize_UndefinedDamageLevel_ShouldFallBackToNormalNotLow()
        {
            // Normal is the designed fallback — not default(TEnum), which is the
            // zero-valued Low. UI option order must not determine the default.
            Assert.Equal(
                GaugeDamageLevel.Normal,
                Descriptor("DamageLevel").NormalizeBoxed((GaugeDamageLevel)99));
            Assert.Equal(
                GaugeDamageLevel.Normal,
                Descriptor("DamageLevel").NormalizeBoxed((GaugeDamageLevel)(-1)));
            Assert.Equal(
                GaugeDamageLevel.Low,
                Descriptor("DamageLevel").NormalizeBoxed(GaugeDamageLevel.Low));
        }

        [Fact]
        public void Normalize_UndefinedLaneAndNoteDisplay_ShouldFallBackToExistingDefaults()
        {
            Assert.Equal(
                DrumsLaneDisplayMode.AllOn,
                Descriptor("LaneDisplayMode").NormalizeBoxed((DrumsLaneDisplayMode)99));
            Assert.Equal(
                DrumsNoteDisplayStyle.Lanes,
                Descriptor("NoteDisplayStyle").NormalizeBoxed((DrumsNoteDisplayStyle)99));
        }

        // ── Codecs ───────────────────────────────────────────────────────

        [Theory]
        [InlineData("true", true)]
        [InlineData("True", true)]
        [InlineData("TRUE", true)]
        [InlineData("1", true)]
        [InlineData("yes", true)]
        [InlineData("on", true)]
        [InlineData(" false ", false)]
        [InlineData("False", false)]
        [InlineData("0", false)]
        [InlineData("no", false)]
        [InlineData("off", false)]
        public void BoolCodec_ShouldAcceptTheDocumentedSpellings(string persisted, bool expected)
        {
            Assert.True(Descriptor("NoFail").TryParseBoxed(persisted, out var value));
            Assert.Equal(expected, value);
        }

        [Theory]
        [InlineData("invalid")]
        [InlineData("")]
        [InlineData("2")]
        [InlineData("ture")]
        [InlineData("-1")]
        public void BoolCodec_ShouldRejectUnrecognizedSpellings(string persisted)
        {
            Assert.False(Descriptor("NoFail").TryParseBoxed(persisted, out _));
        }

        [Theory]
        [InlineData("350", 350)]
        [InlineData("-12", -12)]
        [InlineData("0", 0)]
        [InlineData(" 42 ", 42)]
        public void IntCodec_ShouldParseInvariantIntegers(string persisted, int expected)
        {
            Assert.True(Descriptor("ScreenWidth").TryParseBoxed(persisted, out var value));
            Assert.Equal(expected, value);
        }

        [Theory]
        [InlineData("abc")]
        [InlineData("1.5")]
        [InlineData("")]
        [InlineData("0x10")]
        public void IntCodec_ShouldRejectNonIntegers(string persisted)
        {
            Assert.False(Descriptor("ScreenWidth").TryParseBoxed(persisted, out _));
        }

        [Theory]
        [InlineData("low", GaugeDamageLevel.Low)]
        [InlineData("NORMAL", GaugeDamageLevel.Normal)]
        [InlineData("High", GaugeDamageLevel.High)]
        public void EnumCodec_ShouldAcceptNamesCaseInsensitively(string persisted, GaugeDamageLevel expected)
        {
            Assert.True(Descriptor("DamageLevel").TryParseBoxed(persisted, out var value));
            Assert.Equal(expected, value);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("2")]
        [InlineData("LANE OFF")]
        [InlineData("garbage")]
        [InlineData("")]
        public void EnumCodec_ShouldRejectNumericStringsLabelsAndGarbage(string persisted)
        {
            Assert.False(Descriptor("DamageLevel").TryParseBoxed(persisted, out _));
            Assert.False(Descriptor("LaneDisplayMode").TryParseBoxed(persisted, out _));
        }

        [Fact]
        public void Formatting_ShouldBeCultureInvariant()
        {
            var previousCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("fr-FR");

                Assert.Equal("True", Descriptor("NoFail").FormatBoxed(true));
                Assert.Equal("False", Descriptor("NoFail").FormatBoxed(false));
                Assert.Equal("1080", Descriptor("ScreenHeight").FormatBoxed(1080));
                Assert.Equal("-12", Descriptor("PitchSemitones").FormatBoxed(-12));
                Assert.Equal("Normal", Descriptor("DamageLevel").FormatBoxed(GaugeDamageLevel.Normal));
                Assert.Equal("LaneOff", Descriptor("LaneDisplayMode").FormatBoxed(DrumsLaneDisplayMode.LaneOff));
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
            }
        }

        [Fact]
        public void StringCodec_ShouldFormatNullAsEmptyForNotNullStorage()
        {
            Assert.Equal(string.Empty, Descriptor("GameApiKey").FormatBoxed(null));
            Assert.Equal("probe", Descriptor("GameApiKey").FormatBoxed("probe"));
            Assert.True(Descriptor("GameApiKey").TryParseBoxed("anything at all", out var parsed));
            Assert.Equal("anything at all", parsed);
        }

        [Fact]
        public void LibraryUrl_DefaultValue_ShouldBeTheDefaultToken()
        {
            Assert.Equal("Default", new ConfigData().LibraryUrl);
        }

        [Fact]
        public void FlushPendingSave_WithNullStringProperty_ShouldPersistEmptyString()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Config.GameApiKey = null!;
            manager.Set(ConfigSettings.NoFail, true);

            manager.FlushPendingSave();

            Assert.Equal(string.Empty, ReadRows()["GameApiKey"]);
        }

        // ── Codec round-trips across the whole catalog ───────────────────

        [Theory]
        [MemberData(nameof(AllDescriptorKeys))]
        public void DefaultValue_CodecRoundTrip_ShouldPreserveTheDefaultValue(string key)
        {
            var setting = Descriptor(key);
            var config = new ConfigData();
            var defaultValue = setting.GetBoxed(config);

            // Every constructed default is already a normalization fixed point.
            Assert.Equal(defaultValue, setting.NormalizeBoxed(defaultValue));

            var formatted = setting.FormatBoxed(setting.NormalizeBoxed(defaultValue));
            Assert.True(setting.TryParseBoxed(formatted, out var reparsed));
            Assert.Equal(defaultValue, reparsed);
        }

        /// <summary>
        /// Independent non-default probe per descriptor. Values are already in
        /// normalized form so the round-trip expectation is exact; normalization
        /// boundaries are pinned separately above.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, object> ProbeValues =
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["UseBoxDefSkin"] = false,
                ["ScreenWidth"] = 1920,
                ["ScreenHeight"] = 1080,
                ["FullScreen"] = true,
                ["VSyncWait"] = false,
                ["ScrollSpeed"] = 200,
                ["PlaySpeedPercent"] = 125,
                ["PitchSemitones"] = 3,
                ["Metronome"] = true,
                ["MetronomeVolume"] = 40,
                ["RandomSelectFromSubBox"] = true,
                ["NoFail"] = true,
                ["Risky"] = 7,
                ["DamageLevel"] = GaugeDamageLevel.High,
                ["AutoAddGauge"] = false,
                ["LaneDisplayMode"] = DrumsLaneDisplayMode.LaneOff,
                ["NoteDisplayStyle"] = DrumsNoteDisplayStyle.Tab,
                ["ShowTabPadNames"] = true,
                ["ColorTabNotes"] = false,
                ["ShowJudgementLine"] = false,
                ["EnableLaneFlush"] = true,
                ["ShowCombo"] = false,
                ["ShowHitTimingFeedback"] = true,
                ["ShareCymbalLanes"] = true,
                ["ColorCodeLeftBass"] = true,
                ["InputAdjustMs"] = -12,
                ["EnableGameApi"] = true,
                ["GameApiPort"] = 9090,
                ["GameApiKey"] = "probe-api-key",
                ["LibraryUrl"] = "probe-library-url",
                // SkinPath/SystemSkinRoot probes are absolute paths resolved in
                // the test body (they must exist on disk and survive lifecycle
                // normalization verbatim).
                ["SkinPath"] = "__path-probe-skin__",
                ["SystemSkinRoot"] = "__path-probe-skinroot__",
            };

        private object ResolveProbe(string key)
        {
            Assert.True(ProbeValues.ContainsKey(key), $"Missing independent probe for '{key}'.");
            var probe = ProbeValues[key];
            return probe switch
            {
                "__path-probe-skin__" => CreateDirectory("ProbeSkin"),
                "__path-probe-skinroot__" => CreateDirectory("ProbeSkinRoot"),
                _ => probe,
            };
        }

        private string CreateDirectory(string name)
        {
            var path = Path.Combine(_root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        [Fact]
        public void ProbeTable_ShouldCoverEveryDescriptor()
        {
            Assert.Equal(
                ConfigSettings.All.Select(setting => setting.Key).OrderBy(k => k, StringComparer.Ordinal),
                ProbeValues.Keys.OrderBy(k => k, StringComparer.Ordinal));
        }

        [Theory]
        [MemberData(nameof(AllDescriptorKeys))]
        public void ProbeValue_CodecRoundTrip_ShouldPreserveTheNormalizedValue(string key)
        {
            var setting = Descriptor(key);
            var probe = ResolveProbe(key);

            var normalized = setting.NormalizeBoxed(probe);
            var formatted = setting.FormatBoxed(normalized);
            Assert.True(setting.TryParseBoxed(formatted, out var reparsed));
            Assert.Equal(normalized, reparsed);
        }

        [Theory]
        [MemberData(nameof(AllDescriptorKeys))]
        public void ProbeValue_SqliteRoundTrip_ShouldPersistAndReloadTheNormalizedValue(string key)
        {
            var setting = Descriptor(key);
            var probe = ResolveProbe(key);
            var expectedNormalized = setting.NormalizeBoxed(probe);
            var property = typeof(ConfigData).GetProperty(key)!;

            var manager = CreateManager();
            manager.LoadConfig();
            property.SetValue(manager.Config, probe);
            // Arm the deferred save with an edit to a DIFFERENT bool setting so
            // the arming edit never disturbs the probe value, and always
            // constitutes a real change (the probe is never the inverse of the
            // arming setting's current value on the same key).
            if (key == "Metronome")
                manager.Set(ConfigSettings.NoFail, !manager.Config.NoFail);
            else
                manager.Set(ConfigSettings.Metronome, !manager.Config.Metronome);

            manager.FlushPendingSave();

            var rows = ReadRows();
            Assert.True(rows.ContainsKey(key), $"Row '{key}' missing from the persisted snapshot.");
            Assert.Equal(setting.FormatBoxed(expectedNormalized), rows[key]);

            var reloaded = CreateManager();
            reloaded.LoadConfig();

            Assert.Equal(expectedNormalized, setting.GetBoxed(reloaded.Config));
        }

        [Fact]
        public void FirstCreate_SqliteSnapshot_ShouldRoundTripEveryDefaultScalarRow()
        {
            // First launch creates the database and persists the default
            // snapshot: every descriptor row must be present, formatted exactly
            // as the codec writes the fresh default. SkinPath/SystemSkinRoot
            // rows are asserted for presence only — their raw default strings
            // and token/relocation behavior are pinned by the dedicated
            // lifecycle tests (ConfigManagerSkinPathTests), not assumed here.
            var manager = CreateManager();
            manager.LoadConfig();

            var rows = ReadRows();
            var defaults = new ConfigData();
            foreach (var setting in ConfigSettings.All)
            {
                Assert.True(rows.ContainsKey(setting.Key),
                    $"Row '{setting.Key}' missing from the first-create snapshot.");
                if (setting.Key is nameof(ConfigData.SkinPath) or nameof(ConfigData.SystemSkinRoot))
                    continue;
                Assert.Equal(
                    setting.FormatBoxed(setting.GetBoxed(defaults)),
                    rows[setting.Key]);
            }

            // A fresh manager reloads the snapshot: every non-path scalar comes
            // back equal to its constructed default.
            var reloaded = CreateManager();
            reloaded.LoadConfig();
            foreach (var setting in ConfigSettings.All)
            {
                if (setting.Key is nameof(ConfigData.SkinPath) or nameof(ConfigData.SystemSkinRoot))
                    continue;
                Assert.Equal(setting.GetBoxed(defaults), setting.GetBoxed(reloaded.Config));
            }
        }

        // ── UI metadata ──────────────────────────────────────────────────

        [Theory]
        [InlineData("FullScreen", "Fullscreen", "Toggles fullscreen display mode.")]
        [InlineData("VSyncWait", "VSync Wait", "Syncs drawing to the monitor refresh rate to reduce tearing.")]
        [InlineData("InputAdjustMs", "Input Adjust", "Shifts every hit by this many ms before judging, like NX. If results show hits late, lower it.")]
        [InlineData("RandomSelectFromSubBox", "Random Select Sub-BOXes", "Include songs inside descendant BOXes when using RANDOM SELECT.")]
        [InlineData("ScrollSpeed", "Scroll Speed", "Sets how fast notes scroll down the lanes.")]
        [InlineData("LaneDisplayMode", "Lane Display", "Controls drum lane background and measure line visibility. No effect when Note Display is TAB.")]
        [InlineData("NoteDisplayStyle", "Note Display", "Selects how notes are presented during gameplay.")]
        [InlineData("ShowTabPadNames", "Tab Pad Names", "Writes each pad's name beside its picture when Note Display is TAB. CX Neon skin only.")]
        [InlineData("ColorTabNotes", "Tab Note Colors", "Draws TAB notes in the colors of their drum pads. OFF draws them white. CX Neon skin only.")]
        [InlineData("ShowJudgementLine", "Judge Line", "Toggles the judgement line during gameplay. No effect when Note Display is TAB.")]
        [InlineData("EnableLaneFlush", "Lane Flush", "Toggles the lane flash effect when a drum is hit. No effect when Note Display is TAB.")]
        [InlineData("ShowCombo", "Combo", "Toggles the combo counter during gameplay.")]
        [InlineData("ShowHitTimingFeedback", "Hit Timing Feedback", "Toggles hit timing feedback during gameplay.")]
        [InlineData("PlaySpeedPercent", "Play Speed", "Sets gameplay tempo independently from visual scroll speed.")]
        [InlineData("PitchSemitones", "Pitch", "Shifts audio pitch without changing the selected gameplay speed.")]
        [InlineData("Metronome", "Metronome", "Accents each measure start and clicks later quarter-note beats during gameplay.")]
        [InlineData("MetronomeVolume", "Metronome Volume", "Adjusts the extra clicks when Metronome is on. Practice songs have their own fixed-volume clicks.")]
        [InlineData("AutoAddGauge", "Auto Add Gauge", "Allow Auto Play judgements to change the life gauge.")]
        [InlineData("NoFail", "No Fail", "Continue playing without entering a failed gauge state.")]
        [InlineData("Risky", "Risky", "Fail after this many Poor/Miss judgements. Off uses the life gauge.")]
        [InlineData("DamageLevel", "Damage Level", "Controls Miss damage to the life gauge.")]
        [InlineData("ShareCymbalLanes", "Cymbal Group", "Shared lets CY and RD pads hit each other's notes, like NX's CY Group.")]
        public void OrdinaryHandle_UiMetadata_ShouldMatchIndependentLiterals(string key, string expectedLabel, string expectedDescription)
        {
            var handle = typeof(ConfigSettings)
                .GetProperty(key, BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null) as IScalarSetting;

            Assert.NotNull(handle);
            Assert.Equal(expectedLabel, handle!.Label);
            Assert.Equal(expectedDescription, handle.BaseDescription);
        }

        [Theory]
        [InlineData("ScrollSpeed", 50, 400, 50)]
        [InlineData("PlaySpeedPercent", 50, 150, 5)]
        [InlineData("PitchSemitones", -12, 12, 1)]
        [InlineData("MetronomeVolume", 10, 200, 10)]
        [InlineData("Risky", 0, 10, 1)]
        [InlineData("InputAdjustMs", -99, 99, 1)]
        public void OrdinaryHandle_IntegerUiSpec_ShouldMatchIndependentBounds(
            string key, int expectedMin, int expectedMax, int expectedStep)
        {
            var setting = Descriptor(key);

            Assert.NotNull(setting.IntegerUi);
            Assert.Equal(expectedMin, setting.IntegerUi!.MinValue);
            Assert.Equal(expectedMax, setting.IntegerUi.MaxValue);
            Assert.Equal(expectedStep, setting.IntegerUi.Step);
        }

        [Theory]
        [InlineData("ScrollSpeed", 150, "x1.5")]
        [InlineData("ScrollSpeed", 100, "x1.0")]
        [InlineData("PlaySpeedPercent", 125, "1.25x")]
        [InlineData("PlaySpeedPercent", 100, "1.00x")]
        [InlineData("PitchSemitones", 3, "+3 st")]
        [InlineData("PitchSemitones", 0, "0 st")]
        [InlineData("PitchSemitones", -12, "-12 st")]
        [InlineData("MetronomeVolume", 70, "70%")]
        [InlineData("Risky", 0, "Off")]
        [InlineData("Risky", 7, "7")]
        [InlineData("InputAdjustMs", 12, "+12 ms")]
        [InlineData("InputAdjustMs", 0, "0 ms")]
        [InlineData("InputAdjustMs", -12, "-12 ms")]
        public void OrdinaryHandle_IntegerFormatter_ShouldMatchIndependentLiterals(
            string key, int value, string expected)
        {
            var formatter = Descriptor(key).IntegerUi?.Formatter;

            Assert.NotNull(formatter);
            Assert.Equal(expected, formatter!(value));
        }

        [Fact]
        public void EnumDropdowns_ShouldUseSharedOptionTablesWithIndependentLabels()
        {
            var laneTable = Assert.IsType<EnumOptionTable<DrumsLaneDisplayMode>>(
                Descriptor("LaneDisplayMode").EnumOptions);
            Assert.Equal(new[] { "ALL ON", "LANE OFF", "LINE OFF", "ALL OFF" }, laneTable.Labels);
            Assert.Equal(
                new[]
                {
                    DrumsLaneDisplayMode.AllOn,
                    DrumsLaneDisplayMode.LaneOff,
                    DrumsLaneDisplayMode.LineOff,
                    DrumsLaneDisplayMode.AllOff,
                },
                laneTable.Options.Select(option => option.Value).ToArray());

            var noteTable = Assert.IsType<EnumOptionTable<DrumsNoteDisplayStyle>>(
                Descriptor("NoteDisplayStyle").EnumOptions);
            Assert.Equal(new[] { "LANES", "TAB" }, noteTable.Labels);

            var damageTable = Assert.IsType<EnumOptionTable<GaugeDamageLevel>>(
                Descriptor("DamageLevel").EnumOptions);
            // Low/Normal/High labels and order — matching the pre-refactor
            // Enum.GetNames dropdown — with Normal NOT in the zero position's
            // semantic role: the normalization fallback is pinned to Normal above.
            Assert.Equal(new[] { "Low", "Normal", "High" }, damageTable.Labels);
            Assert.Equal(
                new[] { GaugeDamageLevel.Low, GaugeDamageLevel.Normal, GaugeDamageLevel.High },
                damageTable.Options.Select(option => option.Value).ToArray());
        }

        [Fact]
        public void ShareCymbalLanes_BooleanFormatter_ShouldUseSharedSeparateLabels()
        {
            var formatter = Descriptor("ShareCymbalLanes").BooleanFormatter;

            Assert.NotNull(formatter);
            Assert.Equal("Shared", formatter!(true));
            Assert.Equal("Separate", formatter(false));
        }

        [Fact]
        public void ColorCodeLeftBass_BooleanFormatter_ShouldUseNxLbdGraphicsTypeLabels()
        {
            var formatter = Descriptor("ColorCodeLeftBass").BooleanFormatter;

            Assert.NotNull(formatter);
            Assert.Equal("Type B", formatter!(true));
            Assert.Equal("Type A", formatter(false));
        }

        [Fact]
        public void OrdinaryHandles_ShouldHaveExactlyOneWidgetShape()
        {
            foreach (var key in new[]
            {
                "ScrollSpeed", "PlaySpeedPercent", "PitchSemitones", "Metronome", "MetronomeVolume",
                "RandomSelectFromSubBox", "NoFail", "Risky", "DamageLevel",
                "AutoAddGauge", "LaneDisplayMode", "NoteDisplayStyle", "ShowTabPadNames", "ColorTabNotes",
                "ShowJudgementLine", "EnableLaneFlush", "ShowCombo",
                "ShowHitTimingFeedback", "ShareCymbalLanes", "ColorCodeLeftBass", "InputAdjustMs",
                "FullScreen", "VSyncWait",
            })
            {
                var setting = Descriptor(key);
                Assert.False(string.IsNullOrEmpty(setting.Label));
                Assert.False(string.IsNullOrEmpty(setting.BaseDescription));

                var widgetKinds =
                    (setting.IntegerUi != null ? 1 : 0) +
                    (setting.EnumOptions != null ? 1 : 0) +
                    (setting.ValueType == typeof(bool) ? 1 : 0);
                Assert.True(widgetKinds == 1,
                    $"{key} must carry exactly one widget shape (toggle/integer/dropdown).");

                if (setting.ValueType == typeof(bool) && key != "ShareCymbalLanes" && key != "ColorCodeLeftBass")
                    Assert.Null(setting.BooleanFormatter);
            }
        }

        // ── Typed Set<T> mutation path ───────────────────────────────────

        [Fact]
        public void IConfigManager_ShouldExposeGenericTypedSet()
        {
            var method = typeof(IConfigManager).GetMethods()
                .SingleOrDefault(m => m.Name == "Set" && m.IsGenericMethodDefinition);

            Assert.NotNull(method);
            var parameters = method!.GetParameters();
            Assert.Equal(2, parameters.Length);
            var typeParameter = method.GetGenericArguments().Single();
            Assert.Equal(
                typeof(ConfigSetting<>).MakeGenericType(typeParameter),
                parameters[0].ParameterType);
            Assert.Equal(typeParameter, parameters[1].ParameterType);
        }

        [Fact]
        public void Set_WhenChanged_ShouldMutateNormalizeAndMarkDirty()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.Set(ConfigSettings.ScrollSpeed, 137);

            Assert.Equal(150, manager.Config.ScrollSpeed);
            Assert.True(HasPendingSave(manager));
        }

        [Fact]
        public void Set_WhenEqualAfterNormalization_ShouldBeNoOp()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.FlushPendingSave();
            manager.Config.Risky = 0;

            manager.Set(ConfigSettings.Risky, -4); // normalizes to 0 — the current value

            Assert.Equal(0, manager.Config.Risky);
            Assert.False(HasPendingSave(manager));
        }

        [Fact]
        public void Set_ScrollSpeed_ShouldRaiseChangedEventWithOldAndNew()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Config.ScrollSpeed = 100;

            ScrollSpeedChangedEventArgs? captured = null;
            manager.ScrollSpeedChanged += (_, e) => captured = e;

            manager.Set(ConfigSettings.ScrollSpeed, 200);

            Assert.NotNull(captured);
            Assert.Equal(100, captured!.OldPercent);
            Assert.Equal(200, captured.NewPercent);
        }

        [Fact]
        public void Set_NonScrollScalars_ShouldNotRaiseAnyEvent()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            var fired = false;
            manager.ScrollSpeedChanged += (_, _) => fired = true;
            manager.KeyBindingsChanged += (_, _) => fired = true;
            manager.SystemKeyBindingsChanged += (_, _) => fired = true;

            manager.Set(ConfigSettings.NoFail, true);
            manager.Set(ConfigSettings.InputAdjustMs, -12);
            manager.Set(ConfigSettings.DamageLevel, GaugeDamageLevel.High);
            manager.Set(ConfigSettings.PlaySpeedPercent, 125);
            manager.Set(ConfigSettings.FullScreen, true);
            manager.Set(ConfigSettings.VSyncWait, false);

            Assert.False(fired);
        }

        [Fact]
        public void Set_ThrowingSubscriber_ShouldNotBreakOtherSubscribersOrRollback()
        {
            var manager = CreateManager();
            var goodFired = false;
            manager.ScrollSpeedChanged += (_, _) => throw new InvalidOperationException("boom");
            manager.ScrollSpeedChanged += (_, _) => goodFired = true;

            var ex = Record.Exception(() => manager.Set(ConfigSettings.ScrollSpeed, 200));

            Assert.Null(ex);
            Assert.True(goodFired);
            Assert.Equal(200, manager.Config.ScrollSpeed);
        }

        [Fact]
        public void Set_ShouldPersistThroughFlushAndReload()
        {
            var manager = CreateManager();
            manager.LoadConfig();

            manager.Set(ConfigSettings.ScrollSpeed, 250);
            manager.Set(ConfigSettings.DamageLevel, GaugeDamageLevel.High);
            manager.Set(ConfigSettings.ShareCymbalLanes, true);
            manager.FlushPendingSave();

            var reloaded = CreateManager();
            reloaded.LoadConfig();
            Assert.Equal(250, reloaded.Config.ScrollSpeed);
            Assert.Equal(GaugeDamageLevel.High, reloaded.Config.DamageLevel);
            Assert.True(reloaded.Config.ShareCymbalLanes);
        }

        [Fact]
        public void AdjustScrollSpeed_ShouldBeThinTypedSetCall()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Config.ScrollSpeed = 100;

            ScrollSpeedChangedEventArgs? captured = null;
            manager.ScrollSpeedChanged += (_, e) => captured = e;

            manager.AdjustScrollSpeed(+1);

            Assert.Equal(150, manager.Config.ScrollSpeed);
            Assert.NotNull(captured);
            Assert.Equal(100, captured!.OldPercent);
            Assert.Equal(150, captured.NewPercent);
            Assert.True(HasPendingSave(manager));
        }

        [Fact]
        public void Set_ShouldRequireNonNullHandle()
        {
            var manager = CreateManager();

            Assert.Throws<ArgumentNullException>(() =>
                manager.Set<int>(null!, 5));
        }
    }
}
