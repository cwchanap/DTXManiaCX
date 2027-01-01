#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Test.TestData;
using Xunit;

namespace DTXMania.Test.Config
{
    /// <summary>
    /// HPA-803 phase-2 scalar lifecycle contracts: load never publishes edit
    /// events, serialization emits normalized values without mutating live
    /// config, equal normalized scalar edits never mark dirty, and the dead
    /// scalar surface (named per-setting setters, ResetToDefaults, the five
    /// dead ConfigData fields) stays removed. Written against API-neutral
    /// seams (LoadConfig/FlushPendingSave/direct property writes/reflection)
    /// so they pin behavior regardless of the edit-API spelling.
    /// </summary>
    [Collection("AppPaths")]
    [Trait("Category", "Unit")]
    public sealed class ConfigScalarLifecycleTests : IDisposable
    {
        private readonly string _root;
        private readonly string? _previousAppDataRoot;

        public ConfigScalarLifecycleTests()
        {
            _root = Path.Combine(Path.GetTempPath(),
                "dtxmania-scalar-lifecycle-" + Guid.NewGuid().ToString("N"));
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

        private IReadOnlyDictionary<string, string> ReadRows() =>
            new SqliteConfigStore(DbPath).Load();

        private static bool HasPendingSave(ConfigManager manager) =>
            ReflectionHelpers.GetPrivateField<bool>(manager, "_hasPendingSave");

        [Fact]
        public void LoadConfig_WithSeededScrollSpeedRow_ShouldNotRaiseScrollSpeedChanged()
        {
            // The interface contract states ScrollSpeedChanged is not raised by
            // LoadConfig: stage subscribers attach after load, so a load-time
            // event could never be observed correctly anyway. Subscribing before
            // the load must therefore capture nothing even when the seeded value
            // differs from the constructed default.
            new SqliteConfigStore(DbPath).Save(new Dictionary<string, string>
            {
                ["ScrollSpeed"] = "250",
            });
            var manager = CreateManager();
            var events = new List<(int Old, int New)>();
            manager.ScrollSpeedChanged += (_, e) => events.Add((e.OldPercent, e.NewPercent));

            manager.LoadConfig();

            Assert.Equal(250, manager.Config.ScrollSpeed);
            Assert.Empty(events);
        }

        [Fact]
        public void FlushPendingSave_WithDirectScrollSpeedWrite_ShouldPersistNormalizedValueWithoutMutatingLive()
        {
            // Direct property writes bypass normalization in memory, but the
            // save pipeline serializes Format(Normalize(value)): a raw 137 snaps
            // to the canonical 150 in the stored row while the live value stays
            // exactly what the caller wrote.
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Config.ScrollSpeed = 137;
            manager.Set(ConfigSettings.NoFail, true); // any dirty edit to arm the deferred save

            manager.FlushPendingSave();

            Assert.Equal("150", ReadRows()["ScrollSpeed"]);
            Assert.Equal(137, manager.Config.ScrollSpeed);
        }

        [Fact]
        public void FlushPendingSave_WithDirectOutOfRangeInputAdjustWrite_ShouldPersistClampedValueWithoutMutatingLive()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Config.InputAdjustMs = -120;
            manager.Set(ConfigSettings.NoFail, true);

            manager.FlushPendingSave();

            Assert.Equal("-99", ReadRows()["InputAdjustMs"]);
            Assert.Equal(-120, manager.Config.InputAdjustMs);
        }

        [Fact]
        public void FlushPendingSave_WithDirectOutOfRangeRiskyWrite_ShouldPersistClampedValueWithoutMutatingLive()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Config.Risky = 99;
            manager.Set(ConfigSettings.NoFail, true);

            manager.FlushPendingSave();

            Assert.Equal("10", ReadRows()["Risky"]);
            Assert.Equal(99, manager.Config.Risky);
        }

        [Fact]
        public void NoFailEdit_WhenValueUnchanged_ShouldNotMarkDirty()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.FlushPendingSave();
            Assert.False(manager.Config.NoFail);

            manager.Set(ConfigSettings.NoFail, false);

            Assert.False(HasPendingSave(manager));
        }

        [Fact]
        public void InputAdjustEdit_WhenNormalizedValueUnchanged_ShouldNotMarkDirty()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.Set(ConfigSettings.InputAdjustMs, 99);
            manager.FlushPendingSave();

            // 150 normalizes to 99, which equals the current value: no edit happened.
            manager.Set(ConfigSettings.InputAdjustMs, 150);

            Assert.Equal(99, manager.Config.InputAdjustMs);
            Assert.False(HasPendingSave(manager));
        }

        [Fact]
        public void FullscreenEdit_WhenValueUnchanged_ShouldNotMarkDirty()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.FlushPendingSave();

            manager.Set(ConfigSettings.FullScreen, false);

            Assert.False(HasPendingSave(manager));
        }

        [Fact]
        public void VSyncEdit_WhenValueUnchanged_ShouldNotMarkDirty()
        {
            var manager = CreateManager();
            manager.LoadConfig();
            manager.FlushPendingSave();

            manager.Set(ConfigSettings.VSyncWait, true);

            Assert.False(HasPendingSave(manager));
        }

        /// <summary>
        /// The named per-scalar setters were replaced by the single typed
        /// <c>Set&lt;T&gt;(ConfigSetting&lt;T&gt;, T)</c> mutation path; this
        /// reflection guard fails if any of them is reintroduced on the
        /// interface. Unrelated graphics/note-renderer methods with similar
        /// names live on other types and are out of scope here.
        /// </summary>
        [Theory]
        [InlineData("SetScrollSpeed")]
        [InlineData("SetPlaySpeedPercent")]
        [InlineData("SetPitchSemitones")]
        [InlineData("SetMetronome")]
        [InlineData("SetRandomSelectFromSubBox")]
        [InlineData("SetNoFail")]
        [InlineData("SetRisky")]
        [InlineData("SetDamageLevel")]
        [InlineData("SetAutoAddGauge")]
        [InlineData("SetLaneDisplayMode")]
        [InlineData("SetNoteDisplayStyle")]
        [InlineData("SetShowJudgementLine")]
        [InlineData("SetEnableLaneFlush")]
        [InlineData("SetShowCombo")]
        [InlineData("SetShowHitTimingFeedback")]
        [InlineData("SetShareCymbalLanes")]
        [InlineData("SetAudioLatency")]
        [InlineData("SetFullscreen")]
        [InlineData("SetVSync")]
        [InlineData("ResetToDefaults")]
        public void IConfigManager_ShouldNotExposeRemovedScalarSurface(string methodName)
        {
            Assert.Null(typeof(IConfigManager).GetMethod(methodName));
        }

        /// <summary>
        /// The five dead scalar fields had no production reads (volumes) or were
        /// only ever persisted (version/last-used-skin). They are deleted from
        /// ConfigData; this guard fails if they reappear.
        /// </summary>
        [Theory]
        [InlineData("MasterVolume")]
        [InlineData("BGMVolume")]
        [InlineData("SEVolume")]
        [InlineData("DTXManiaVersion")]
        [InlineData("LastUsedSkin")]
        public void ConfigData_ShouldNotDeclareDeadScalarFields(string propertyName)
        {
            Assert.Null(typeof(ConfigData).GetProperty(propertyName));
        }

        [Fact]
        public void ConfigData_ShouldRetainThe32LiveScalarProperties()
        {
            var expected = new[]
            {
                "SkinPath", "UseBoxDefSkin", "SystemSkinRoot",
                "ScreenWidth", "ScreenHeight", "FullScreen", "VSyncWait",
                "ScrollSpeed", "PlaySpeedPercent", "PitchSemitones", "Metronome", "MetronomeVolume",
                "RandomSelectFromSubBox", "NoFail", "Risky", "DamageLevel",
                "AutoAddGauge", "LaneDisplayMode", "NoteDisplayStyle", "ShowTabPadNames", "ColorTabNotes",
                "ShowJudgementLine", "EnableLaneFlush", "ShowCombo",
                "ShowHitTimingFeedback", "ShareCymbalLanes", "ColorCodeLeftBass", "InputAdjustMs",
                "EnableGameApi", "GameApiPort", "GameApiKey", "LibraryUrl",
            };

            foreach (var name in expected)
            {
                Assert.NotNull(typeof(ConfigData).GetProperty(name));
            }
            Assert.Equal(32, expected.Length);
        }
    }
}
