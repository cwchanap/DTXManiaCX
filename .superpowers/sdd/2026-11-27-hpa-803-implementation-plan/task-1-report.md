# HPA-803 Phase 1 / Task 1 Report — SQLite-only configuration

## Summary

Game startup, the video-recorder sandbox, and E2E fixtures now use SQLite-only
configuration; the legacy `Config.ini` bootstrap/importer path is removed.

## Commits (on branch plan/hpa-803-declarative-config)

1. `b7c8f988` — share SqliteConfigStore with recorder, disable pooling
2. `e020d234` — seed recorder sandbox config.db instead of bootstrap INI
3. `590c58d3` — seed E2E fixture config.db directly, drop bootstrap INI
4. `77402717` — remove legacy Config.ini importer; config.db is the sole store

## Implementation details

### Shared store / recorder namespace (commit 1)
- `SqliteConfigStore` + `ConfigDbSchema` compile into `DTXMania.VideoRecorder.Config`
  when `DTXMANIA_RECORDER_CONFIG_STORE` is defined (recorder csproj only); the
  game keeps `DTXMania.Game.Lib.Config`. No CS0433 in DTXMania.E2E (build-verified).
- Both store connection builders set `Pooling=false` so disposal releases file
  handles; read-only Load, exact schema validation, transactional parameterized
  Save unchanged.
- `SourceConfigDatabase.Load` delegates to the shared store.

### Recorder sandbox (commit 2)
- `RecordingSandbox` writes its own `config.db` via the shared writer: read-only
  source rows + owned overrides (ephemeral `GameApiPort`/`GameApiKey`,
  `EnableGameApi`, `AutoPlay.0..9`, `NoFail`, 1280x720 windowed). `Config.ini`
  serialization and bridge-only trim/escaping validation removed; absolute-path
  validation, opaque-row passthrough, source-never-touched guarantees retained.
- `DeleteOnSuccessAsync` test asserts immediate deletion with no `ClearAllPools`
  before the assertion (pool clear remains only as teardown safety net).
- `ProgramTests` discovery reads sandbox `config.db` rows instead of INI text.
- `RecorderConfigCompatibilityTests`: real ConfigManager source → sandbox DB →
  real ConfigManager load; asserts no INI/wal/shm in sandbox, overrides applied,
  unowned rows preserved, source bytes unchanged, cleanup.
- RED evidence: rewrite of `RecordingSandboxTests` failed compile with
  `CS1061: 'RecordingSandbox' does not contain a definition for 'ConfigDatabasePath'`
  before implementation; GREEN: 123/123 recorder tests passed.

### E2E fixtures (commit 3)
- `E2EFixtureBuilder` seeds canonical v1 rows (`SongRoot.0`, skin/display/
  gameplay/API rows, sparse per-lane AutoPlay, no INI) through the shared writer
  before launch; writers dispose before launch. `LegacyConfigPath` removed from
  `E2ERunPaths`/`E2EFixture` and all callers.
- `E2EConfigPersistence`: docstring now states preseeded DB existence is not
  proof of saving; added `SeedRows` overlay helper + `LoadRows` raw reader.
- `E2EArtifactWriter`: bootstrap-Config.ini copy deleted.
- `GameplayAutoPlaySmokeTests`: post-Build config.db deletion and
  bootstrap-config INI snapshots removed (each Build reseeds the full snapshot).
- `MidiGameplaySmokeTests`: MIDI rows seeded into config.db instead of INI edits.
- DrumMapping reset test rewritten per spec: seeds raw `Key.Z=0`, asserts the raw
  row pre-launch, drives Reset via keyboard, flushes on exit, asserts the raw row
  absent via `SqliteConfigStore.Load` — fails if reset/flush leaves it unchanged.
  Redundant in-memory capture setup removed (positive binding smoke covers it).
- `E2EFixtureBuilderTests` assertions migrated to row-level reads.

### Importer removal (commit 4)
- `ConfigManager`: INI import branch, `_legacyIniPath` field, constructor param,
  `ImportLegacyIni`, `DTXPath` case + `LegacyDTXPath` enum + `IsLegacyDefaultSongsPath`
  + migration block, `RandomFromSubBox` alias, and bare `AutoPlay` warning branch
  all removed. `mustPersist` no longer includes `!_storeLoaded`; lower
  save-or-create branches collapsed to `SaveSnapshotToStore`; the unreachable
  correction-catch first-create rethrow removed. `_storeLoaded`,
  `SaveSnapshotToStore`/`MarkDirty` guards, early first-create failure
  propagation, correction-write dirty retry, generated-key rollback retained.
- `AppPaths.GetLegacyConfigFilePath` removed; CrashContextPublisher registration
  removed (song roots/skin/config.db/songs.db/cache/crash roots/API-key redaction
  retained). `DTXPathCompatibilityArchitectureTests.allowedFiles` emptied.
- Constructor callers mechanically migrated across 9 test/E2E files.
- INI-shaped parse fixtures migrated via `IniRowSeed.WriteAsStoreRows` (same
  importer semantics — sections ignored, first-`=` split, trimming — but rows
  land in config.db; ordering-independent). Obsolete-behavior tests deleted:
  DTXPath migration/honoring tests, `RandomFromSubBox` truthy-value test,
  obsolete-global-AutoPlay warning test, duplicate-index test, INI-only import /
  conflicting-INI-preference persistence tests.
- New tests (replacements): `LoadConfig_WithStaleIniAndNoDatabase_ShouldIgnoreIniAndCreateDefaults`
  (defaults created, INI bytes unchanged, no obsolete rows emitted) and
  `LoadConfig_WithObsoleteRowsInDatabase_ShouldIgnoreAndNotReemit` (obsolete rows
  ignored; dropped after next save).

## Verification

- Builds: game (Mac), recorder, test project, DTXMania.E2E — 0 errors.
- Focused Config/SongRoot/BaseGame/AppPaths/CrashContext/ConfigStage suite:
  1247 passed, 0 failed, 0 skipped.
- Full unified unit project / recorder / E2E-Support results: see final
  assistant message (full unit 9651 passed/0 failed/58 skipped; recorder 123/0; E2E-Support 41/0..

## TDD evidence notes

- Recorder sandbox: compile-level RED captured (CS1061 above), then GREEN.
- Importer-removal RED: the two new ignore-behavior tests were written before the
  production change but only executed after it (session budget); their RED
  character is structural — the removed importer would have produced imported
  values (ScreenWidth=1024 etc.) instead of defaults. Reported transparently.

## Known gaps / concerns

- The permanent `Category=E2E` no-DB startup test (brief item 16) was NOT added;
  graphical E2E gates (profile/reset/first-run) were not executed — per the brief
  they belong to Phase 4, but item 16's permanent test remains outstanding work.
- Docs: CLAUDE.md/MCP/tools READMEs given minimal corrections; a final scoped
  `rg` polish pass may remain for residual INI narrative.
- `ResetToDefaults`, the five dead scalar properties, and named scalar setters
  remain (correctly — Phase 2 scope).
- Test migration uses INI-shaped literals seeded as rows (IniRowSeed) rather than
  rewriting every fixture to dictionary syntax; semantics preserved exactly.
