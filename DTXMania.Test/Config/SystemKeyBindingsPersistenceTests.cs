using System.Collections.Generic;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework.Input;

namespace DTXMania.Test.Config;

[Trait("Category", "Persistence")]
[Collection("AppPaths")]
public class SystemKeyBindingsPersistenceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "dtx-syskey-persistence-" + Guid.NewGuid().ToString("N"));
    private readonly string? _previousAppDataRoot;

    public SystemKeyBindingsPersistenceTests()
    {
        Directory.CreateDirectory(_root);
        // Sandbox the app-data root: LoadConfig normalization creates default
        // app-data directories.
        _previousAppDataRoot = Environment.GetEnvironmentVariable("DTXMANIA_APPDATA_ROOT");
        Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _root);
    }

    public void Dispose()
    {
        SqliteTestPools.ClearForFile(Path.Combine(_root, "config.db"));
        Environment.SetEnvironmentVariable("DTXMANIA_APPDATA_ROOT", _previousAppDataRoot);
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private ConfigManager CreateManager()
    {
        IniRowSeed.ConvertIniToStore(
            Path.Combine(_root, "Config.ini"), Path.Combine(_root, "config.db"));
        return new(Path.Combine(_root, "config.db"));
    }

    // ─── ParseConfigLine ──────────────────────────────────────────────────────

    [Fact]
    public void ConfigManager_LoadConfig_ShouldParseSystemKeyBindings()
    {
        var ini = """
            [SystemKeyBindings]
            SystemKey.MoveUp=W
            SystemKey.MoveDown=S
            SystemKey.Activate=Space
            """;

        IniRowSeed.WriteAsStoreRows(Path.Combine(_root, "Config.ini"),
            ini);
        var manager = CreateManager();
        manager.LoadConfig();

        Assert.Equal("W", manager.Config.SystemKeyBindings["SystemKey.MoveUp"]);
        Assert.Equal("S", manager.Config.SystemKeyBindings["SystemKey.MoveDown"]);
        Assert.Equal("Space", manager.Config.SystemKeyBindings["SystemKey.Activate"]);
    }

    [Fact]
    public void ConfigManager_LoadConfig_InvalidKeyName_ShouldSkipEntry()
    {
        IniRowSeed.WriteAsStoreRows(Path.Combine(_root, "Config.ini"),
            "SystemKey.MoveUp=NotAValidKey\n");
        var manager = CreateManager();
        manager.LoadConfig();

        // The entry is stored as-is; LoadSystemKeyBindings will silently skip it
        // when parsing enum values.
        manager.Config.SystemKeyBindings.TryGetValue("SystemKey.MoveUp", out var val);
        Assert.Equal("NotAValidKey", val);

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        // Should not throw – invalid values are skipped
        manager.LoadSystemKeyBindings(inputMgr);
        // Default Up->MoveUp should still be in place
        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.MoveUp, snapshot[Keys.Up]);
    }

    // ─── Deferred-save round-trip ────────────────────────────────────────────

    [Fact]
    public void ConfigManager_FlushPendingSave_ShouldPersistSystemKeyBindingsRows()
    {
        var manager = CreateManager();
        manager.LoadConfig();

        manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>
        {
            [Keys.W] = InputCommandType.MoveUp,
            [Keys.Escape] = InputCommandType.Back,
        });
        manager.FlushPendingSave();

        var rows = new SqliteConfigStore(Path.Combine(_root, "config.db")).Load();
        Assert.Equal("W", rows["SystemKey.MoveUp"]);
        Assert.Equal("Escape", rows["SystemKey.Back"]);
    }

    [Fact]
    public void Constructor_RoundTrip_SystemKeyBindings_ShouldRestorePersistedMap()
    {
        var manager = CreateManager();
        manager.LoadConfig();

        // Persist a full working map with a remap, two keys for one command, a drum-key
        // conflict, and no Back entry. The required Back command must therefore fall back
        // during save/load rather than being captured from an unrelated manager instance.
        var drumBindings = new KeyBindings();
        drumBindings.BindButton("Key.PageUp", 4);
        manager.SetKeyBindings(drumBindings);
        manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>
        {
            [Keys.W] = InputCommandType.MoveUp,
            [Keys.Down] = InputCommandType.MoveDown,
            [Keys.Left] = InputCommandType.MoveLeft,
            [Keys.Right] = InputCommandType.MoveRight,
            [Keys.Enter] = InputCommandType.Activate,
            [Keys.F1] = InputCommandType.Activate,
            [Keys.PageUp] = InputCommandType.IncreaseScrollSpeed,
            [Keys.PageDown] = InputCommandType.DecreaseScrollSpeed,
        });
        manager.FlushPendingSave();

        var manager2 = CreateManager();
        manager2.LoadConfig();

        // Constructor restoration is the production startup path under test: do not call
        // LoadSystemKeyBindings manually here.
        using var inputManager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateRealInputManager(
            manager2,
            new TestMidiDeviceBackend());

        var snapshot = inputManager.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.MoveUp, snapshot[Keys.W]);
        Assert.False(snapshot.TryGetValue(Keys.Up, out var upCommand) && upCommand == InputCommandType.MoveUp);
        Assert.Equal(InputCommandType.Activate, snapshot[Keys.Enter]);
        Assert.Equal(InputCommandType.Activate, snapshot[Keys.F1]);
        Assert.Equal(InputCommandType.Back, snapshot[Keys.Escape]);
        Assert.False(snapshot.TryGetValue(Keys.PageUp, out var pageUpCommand)
            && pageUpCommand == InputCommandType.IncreaseScrollSpeed);
        Assert.Equal(InputCommandType.DecreaseScrollSpeed, snapshot[Keys.PageDown]);
    }

    [Fact]
    public void ConfigManager_RoundTrip_FullSnapshotWithOpenSearch_ShouldPersistF1Binding()
    {
        // Characterization: ConfigStage submits the FULL working snapshot, so prove the
        // full-snapshot save shape (not a sparse dict) can add F1 -> OpenSearch and
        // survive a real SQLite round trip.
        var manager = CreateManager();
        manager.LoadConfig();

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);
        var fullSnapshot = new Dictionary<Keys, InputCommandType>(inputMgr.GetKeyMappingSnapshot())
        {
            [Keys.F1] = InputCommandType.OpenSearch,
        };
        manager.SetSystemKeyBindings(fullSnapshot);
        manager.FlushPendingSave();

        // Load into a fresh manager and configured InputManager
        var manager2 = CreateManager();
        manager2.LoadConfig();
        Assert.Equal("F1", manager2.Config.SystemKeyBindings["SystemKey.OpenSearch"]);

        var inputMgr2 = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager2.LoadSystemKeyBindings(inputMgr2);
        Assert.Equal(InputCommandType.OpenSearch, inputMgr2.GetKeyMappingSnapshot()[Keys.F1]);
    }

    // ─── SaveSystemKeyBindings / LoadSystemKeyBindings ────────────────────────

    [Fact]
    public void ConfigManager_SetSystemKeyBindings_ShouldPopulateConfigDict()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager();

        manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>
        {
            [Keys.W] = InputCommandType.MoveUp,
        });

        Assert.Contains("SystemKey.MoveUp", manager.Config.SystemKeyBindings.Keys);
        Assert.Equal("W", manager.Config.SystemKeyBindings["SystemKey.MoveUp"]);
    }

    [Fact]
    public void ConfigManager_SaveSystemKeyBindings_MultiKeyCommand_ShouldPersistAllKeys()
    {
        var manager = new ConfigManager();

        manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>
        {
            [Keys.Enter] = InputCommandType.Activate,
            [Keys.Space] = InputCommandType.Activate,
        });

        Assert.Equal("Enter,Space", manager.Config.SystemKeyBindings["SystemKey.Activate"]);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_ShouldApplyToInputManager()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.MoveUp"] = "W";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.MoveUp, snapshot[Keys.W]);
        Assert.False(snapshot.TryGetValue(Keys.Up, out var upCommand) && upCommand == InputCommandType.MoveUp);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_ShouldApplySavedActivateBinding()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.Activate"] = "Tab";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.Activate, snapshot[Keys.Tab]);
        Assert.DoesNotContain(snapshot, kvp => kvp.Key == Keys.Enter && kvp.Value == InputCommandType.Activate);
        Assert.DoesNotContain(snapshot, kvp => kvp.Key == Keys.Space && kvp.Value == InputCommandType.Activate);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_MultiKeyEntry_ShouldApplyAllKeys()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.Activate"] = "Tab,Q";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.Activate, snapshot[Keys.Tab]);
        Assert.Equal(InputCommandType.Activate, snapshot[Keys.Q]);
        Assert.DoesNotContain(snapshot, kvp => kvp.Key == Keys.Enter && kvp.Value == InputCommandType.Activate);
        Assert.DoesNotContain(snapshot, kvp => kvp.Key == Keys.Space && kvp.Value == InputCommandType.Activate);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_EmptyRequiredValue_ShouldPreserveFallbackBinding()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.Back"] = string.Empty;

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.True(snapshot.TryGetValue(Keys.Escape, out var backCommand));
        Assert.Equal(InputCommandType.Back, backCommand);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_EmptyMoveLeftValue_ShouldPreserveFallbackBinding()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.MoveLeft"] = string.Empty;

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.True(snapshot.TryGetValue(Keys.Left, out var moveLeftCommand));
        Assert.Equal(InputCommandType.MoveLeft, moveLeftCommand);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_DuplicatePhysicalKey_ShouldRestoreFallbackForRequiredCommand()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.MoveUp"] = "Tab";
        manager.Config.SystemKeyBindings["SystemKey.Activate"] = "Tab";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.Activate, snapshot[Keys.Tab]);
        Assert.Equal(InputCommandType.MoveUp, snapshot[Keys.Up]);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_RequiredFallbackCollision_ShouldKeepBothCommandsBound()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.MoveLeft"] = "Right";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.MoveLeft, snapshot[Keys.Left]);
        Assert.Equal(InputCommandType.MoveRight, snapshot[Keys.Right]);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_ReusedFallbackKeyWithOwnerRemapped_ShouldPreserveCustomBinding()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.MoveRight"] = "Q";
        manager.Config.SystemKeyBindings["SystemKey.MoveLeft"] = "Right";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.MoveRight, snapshot[Keys.Q]);
        Assert.Equal(InputCommandType.MoveLeft, snapshot[Keys.Right]);
        Assert.False(snapshot.TryGetValue(Keys.Left, out var moveLeftCommand) && moveLeftCommand == InputCommandType.MoveLeft);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_DrumOverlap_ShouldRejectSystemBindingAndKeepRequiredFallback()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.Back"] = "Space";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.Back, snapshot[Keys.Escape]);
        Assert.False(snapshot.TryGetValue(Keys.Space, out var spaceCommand) && spaceCommand == InputCommandType.Back);
    }

    [Fact]
    public void ConfigManager_LoadSystemKeyBindings_UnboundDrumLane_ShouldAllowFormerDefaultDrumKeyAsSystemBinding()
    {
        var manager = new ConfigManager();
        manager.Config.UnboundDrumLanes.Add(5);
        manager.Config.SystemKeyBindings["SystemKey.Back"] = "Space";

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.Back, snapshot[Keys.Space]);
        Assert.False(snapshot.TryGetValue(Keys.Escape, out var escapeCommand) && escapeCommand == InputCommandType.Back);
    }

    [Fact]
    public void ConfigManager_SetSystemKeyBindings_UnboundRequiredCommand_ShouldPersistFallbackEntry()
    {
        var manager = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedConfigManager();

        manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>());

        Assert.True(manager.Config.SystemKeyBindings.ContainsKey("SystemKey.Back"));
        Assert.Equal("Escape", manager.Config.SystemKeyBindings["SystemKey.Back"]);
    }

    [Fact]
    public void ConfigManager_SetSystemKeyBindings_RequiredCommandEvictedOntoDrumKey_ShouldNotPreserveStaleDrumKey()
    {
        // Reviewer scenario: clear snare (freeing S), bind S to MoveUp via the system panel,
        // then Reset drums in DrumConfigStage. Reset re-adds S as the default snare key and
        // evicts S from the system snapshot. ApplySystemKeyBindings must NOT preserve the
        // stale "S" entry for the required MoveUp command (S is now a drum key); it must fall
        // back to the default Up so Config.ini never holds a system binding that collides
        // with a drum key.
        var manager = new ConfigManager();

        // Pre-condition: S is the system key for MoveUp; snare lane has no drum key bound.
        manager.Config.SystemKeyBindings["SystemKey.MoveUp"] = "S";
        manager.Config.KeyBindings.Remove("Key.S");

        // Reset drums: re-load default bindings (S -> snare, lane 3) into Config.
        var defaultKb = new KeyBindings(); // LoadDefaultBindings() called in ctor
        manager.SetKeyBindings(defaultKb);
        Assert.Equal(3, manager.Config.KeyBindings["Key.S"]);

        // Eviction: the stage removes S from the system snapshot and persists the rest.
        // Here the snapshot has no key for MoveUp (S was the only one and it was evicted).
        manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>());

        // The stale drum key S must NOT survive as a system binding for the required command.
        Assert.NotEqual("S", manager.Config.SystemKeyBindings["SystemKey.MoveUp"]);
        // The required command falls back to its default key (Up) instead.
        Assert.Equal("Up", manager.Config.SystemKeyBindings["SystemKey.MoveUp"]);
    }

    [Fact]
    public void ConfigManager_SaveSystemKeyBindings_SparseBindings_ShouldPreserveExistingRequiredBinding()
    {
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.Back"] = "Tab";

        manager.SetSystemKeyBindings(new Dictionary<Keys, InputCommandType>
        {
            [Keys.Space] = InputCommandType.Activate,
        });

        Assert.Equal("Tab", manager.Config.SystemKeyBindings["SystemKey.Back"]);
        Assert.Equal("Space", manager.Config.SystemKeyBindings["SystemKey.Activate"]);
        Assert.Equal("Up", manager.Config.SystemKeyBindings["SystemKey.MoveUp"]);
        Assert.Equal("Down", manager.Config.SystemKeyBindings["SystemKey.MoveDown"]);
        Assert.Equal("Left", manager.Config.SystemKeyBindings["SystemKey.MoveLeft"]);
        Assert.Equal("Right", manager.Config.SystemKeyBindings["SystemKey.MoveRight"]);
    }

    // ─── InputManager mutation API ────────────────────────────────────────────

    [Fact]
    public void InputManager_SetKeyMapping_ShouldAddEntry()
    {
        var mgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        mgr.AddKeyMapping(Keys.W, InputCommandType.MoveUp);
        Assert.Equal(InputCommandType.MoveUp, mgr.GetKeyMappingSnapshot()[Keys.W]);
    }

    [Fact]
    public void InputManager_RemoveKeyMapping_ShouldRemoveEntry()
    {
        var mgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        mgr.RemoveKeyMapping(Keys.Up);
        Assert.False(mgr.GetKeyMappingSnapshot().ContainsKey(Keys.Up));
    }

    [Fact]
    public void InputManager_GetKeyMappingSnapshot_ShouldReturnCopy()
    {
        var mgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        var snap1 = mgr.GetKeyMappingSnapshot();
        mgr.AddKeyMapping(Keys.F1, InputCommandType.MoveUp);
        var snap2 = mgr.GetKeyMappingSnapshot();

        // snap1 must not be modified
        Assert.False(snap1.ContainsKey(Keys.F1));
        Assert.True(snap2.ContainsKey(Keys.F1));
    }

    // ─── EvictDrumKeyConflicts ─────────────────────────────────────────────

    [Fact]
    public void LoadSystemKeyBindings_DrumKeyOverlapsDefaultScrollSpeed_ShouldEvictDefaultScrollSpeedBinding()
    {
        // Scenario: player bound PageUp to a drum lane. The default PageUp -> IncreaseScrollSpeed
        // should be removed so pressing PageUp during performance doesn't change scroll speed.
        var manager = new ConfigManager();
        manager.Config.KeyBindings["Key.PageUp"] = 4; // bind PageUp to a drum lane

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        // PageUp should NOT be mapped to IncreaseScrollSpeed
        Assert.False(snapshot.TryGetValue(Keys.PageUp, out var pageUpCmd)
            && pageUpCmd == InputCommandType.IncreaseScrollSpeed);
    }

    [Fact]
    public void LoadSystemKeyBindings_DrumKeyOverlapsDefaultScrollSpeed_ShouldKeepNonConflictingDefault()
    {
        // PageDown is NOT a drum key, so its default mapping should remain
        var manager = new ConfigManager();
        manager.Config.KeyBindings["Key.PageUp"] = 4; // only PageUp is a drum key

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.DecreaseScrollSpeed, snapshot[Keys.PageDown]);
    }

    [Fact]
    public void LoadSystemKeyBindings_DrumKeyOverlapsRequiredCommand_ShouldKeepRequiredBinding()
    {
        // A required system command (e.g., Back) should NOT be evicted even if it overlaps a drum key
        var manager = new ConfigManager();
        manager.Config.KeyBindings["Key.Escape"] = 0; // bind Escape to a drum lane

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        // Escape -> Back is required and should still be present
        Assert.Equal(InputCommandType.Back, snapshot[Keys.Escape]);
    }

    [Fact]
    public void LoadSystemKeyBindings_NoDrumOverlap_ShouldKeepDefaultScrollSpeedBindings()
    {
        // When no drum keys overlap, defaults should remain
        var manager = new ConfigManager();
        // No custom drum bindings — only defaults (A, S, D, F, G, J, K, L, Space, ;)

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        Assert.Equal(InputCommandType.IncreaseScrollSpeed, snapshot[Keys.PageUp]);
        Assert.Equal(InputCommandType.DecreaseScrollSpeed, snapshot[Keys.PageDown]);
    }

    [Fact]
    public void LoadSystemKeyBindings_SavedScrollKeyFilteredByDrumKey_ShouldRemoveConstructorDefault()
    {
        // Scenario: user configured IncreaseScrollSpeed=F1, but F1 is also a drum key.
        // All configured keys are filtered out, so the command should be fully unbound —
        // the constructor default PageUp -> IncreaseScrollSpeed must NOT survive.
        var manager = new ConfigManager();
        manager.Config.SystemKeyBindings["SystemKey.IncreaseScrollSpeed"] = "F1";
        manager.Config.KeyBindings["Key.F1"] = 4; // F1 mapped to a drum lane

        var inputMgr = DTXMania.Test.Helpers.InputManagerTestFactory.CreateIsolatedRealInputManager(out _);
        manager.LoadSystemKeyBindings(inputMgr);

        var snapshot = inputMgr.GetKeyMappingSnapshot();
        // F1 should not be mapped (drum key conflict)
        Assert.False(snapshot.TryGetValue(Keys.F1, out var f1Cmd)
            && f1Cmd == InputCommandType.IncreaseScrollSpeed);
        // PageUp default should also be removed since the saved binding was fully filtered
        Assert.False(snapshot.TryGetValue(Keys.PageUp, out var pageUpCmd)
            && pageUpCmd == InputCommandType.IncreaseScrollSpeed);
    }
}
