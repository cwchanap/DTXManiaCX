# HPA-734 Implementation Plan: Keep failed runs out of personal bests and suppress clear audio

- **Linear:** [HPA-734](https://linear.app/cwchanap/issue/HPA-734/results-keep-failed-runs-out-of-personal-bests-and-suppress-clear)
- **Spec:** [../specs/2026-12-19-hpa-734-design.md](../specs/2026-12-19-hpa-734-design.md)
- **Branch:** `jack65786656/hpa-734-results-keep-failed-runs-out-of`
- **Scope:** one PR. It touches about 6 production files and adds no files outside tests. Implementer Haiku, per-task reviewer Sonnet, final reviewer Opus (`~/.claude/agents`).

## Single-PR checklist

Use TDD for each task: change or add the tests first, watch them fail, then change the code. Each task ends with `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` and the test classes it names.

### Task 1 — Score store: failed runs never write bests

- [ ] `DTXMania.Game/Lib/Song/Entities/SongScoreStore.cs`, `SaveScoreTransactionAsync`: make the change in the spec §1 table.
  - Move the `BestScore`/`BestPerfect..BestMiss`/`TotalNotes`, `MaxCombo`, `FullCombo`, `HighSkill` and `BestAchievementRate` writes into `if (summary.ClearFlag) { ... }`, together with the existing `ClearCount++`.
  - Inside that block, replace `isFirstPlay` with `var hasNoClearedBest = score.ClearCount == 0 && score.BestScore == 0;`, read before `ClearCount++`. The breakdown is overwritten when `hasNoClearedBest || summary.Score > score.BestScore`. Drop the now-unused `wasNewlyCreated` local if nothing else reads it.
  - Use `var newSkillRecord = summary.ClearFlag && summary.GameSkill > score.HighSkill;`. Keep the `NxProgressRecord.ShouldReplace(...)` call outside the block, unchanged.
  - Keep `SongSkill`, `LastScore`, `LastSkillPoint`, `LastPlayedAt`, `PlayCount++`, the history merge and the receipt outside the block, unchanged.
  - Update the `UpdateScoreAsync` XML doc: failed runs update only play count, history, last-attempt fields and progress.
- [ ] Re-check every `SongScoreStore*Tests` fixture that uses `ClearFlag = false` (`SongScoreStoreHighSkillTests` lines ~163 and ~217, and `SongScoreStoreSkillSaveTests` lines ~196, ~266, ~575 and ~657).
  - Where the test is about a best-field rule and the `false` is incidental, change it to `ClearFlag = true` and keep the assertion. This applies to `UpdateScoreAsync_FirstZeroScoreRun_InitializesBestRunFields`, `..._GameSkillNotHigher_ShouldPreserveHighSkill`, `..._LowerRate_ShouldPreserveBestAchievementRate`, `..._WorseRunThanStoredBest_...` and `..._OutOfDomainPlayingSkill_...`.
  - `UpdateScoreAsync_ClearFlagFalse_DoesNotIncrementClearCount` stays a failed run.
- [ ] Add to `DTXMania.Test/Song/SongScoreStoreSkillSaveTests.cs`, reusing its in-memory SQLite helpers:
  - `UpdateScoreAsync_FirstPlayFailed_ShouldCountPlayWithoutAnyBest`. A failed run with Score 1000, MaxCombo 5, Perfect 5, GameSkill 5, PlayingSkill 20 and a valid 64-char progress record gives:
    - `PlayCount 1`, `ClearCount 0`;
    - `BestScore`, `BestPerfect..BestMiss`, `TotalNotes`, `MaxCombo`, `HighSkill` and `BestAchievementRate` all `0`, `FullCombo false`;
    - `LastScore 1000`, `LastSkillPoint 5`, `SongSkill 5`, `LastPlayedAt` set, `ProgressBar` equal to the run's record;
    - a history line containing `Failed`.
  - `UpdateScoreAsync_FailedAfterClear_ShouldKeepEveryBestAndClearRecord`. Seed one clean full-combo clear (Score 500, MaxCombo 50, GameSkill 40, PlayingSkill 80). Then save a failed run that beats every value (Score 900, MaxCombo 80, zero Poor/Miss, GameSkill 60, PlayingSkill 95). All best fields, `FullCombo true` and `ClearCount 1` are unchanged. `PlayCount 2` and `LastScore 900`.
  - `UpdateScoreAsync_ZeroScoreClearAfterFailure_ShouldInitializeBestBreakdown`. A failed run, then a cleared run with Score 0 and Miss 30: `BestMiss 30`, `TotalNotes` set, `ClearCount 1`.

### Task 2 — NEW RECORD never on a failed run

- [ ] `ResultScreenModel.IsNewRecord`: add `if (!summary.ClearFlag) return false;` right after the `IsSavable` guard.
- [ ] `DTXMania.Test/Stage/Result/ResultScreenModelTests.cs`: the existing NEW tests already default to `clear: true`. Add:
  - `Create_FailedRunBeatingStoredBest_ShouldNotDetectNewRecord`. The summary has `clear: false` and `CompletionReason.PlayerFailed`, and Score and GameSkill above a played previous score.
  - `Create_FailedFirstPlay_ShouldNotDetectNewRecord`. Unplayed previous score, positive failed result.

### Task 3 — Result audio and telemetry

- [ ] `DTXMania.Game/Lib/Stage/ResultStage.cs`:
  - Add `private const string StageFailedSoundPath = "Sounds/Stage failed.ogg";`, not in `SoundPath.cs` (see the spec §3).
  - In `LoadSoundForPlate`, add `ResultPlateKind.Failed => TryLoadSound(StageFailedSoundPath)`.
  - Add `private string? _resultSoundPath;`. Set it in `InitializeComponents` next to `_resultSound`, to the mapped path when the sound loaded and `null` otherwise. Clear it in `CleanupComponents`. Extract a tiny `internal static string ResultSoundPathFor(ResultPlateKind)` so the mapping and the telemetry share one switch.
  - In `PopulateTelemetry`, set `telemetry.ResultSoundPath = _resultSoundPath;` and `telemetry.NewRecord = _resultModel?.NewRecord;`.
- [ ] `DTXMania.Game/Lib/GameTelemetrySnapshot.cs`: add `public string? ResultSoundPath { get; set; }` and `public bool? NewRecord { get; set; }`.
- [ ] `DTXMania.Automation/Telemetry/GameStateSnapshot.cs`: add `ResultSoundPath => GetTelemetryString("resultSoundPath")` and `NewRecord => GetTelemetryBool("newRecord") ?? false`.
- [ ] Tests:
  - `DTXMania.Test/Stage/ResultStageTests.cs`: rename `LoadSoundForPlate_FailedPlate_ShouldLoadStageClearSound` to `..._ShouldLoadStageFailedSound` and verify `LoadSound("Sounds/Stage failed.ogg")` once and `LoadSound("Sounds/Stage Clear.ogg")` never.
  - Change the `[InlineData(ResultPlateKind.Failed, "Sounds/Stage Clear.ogg")]` row of `LoadSoundForPlate_ShouldMapPlateToCorrectSoundPath` to `"Sounds/Stage failed.ogg"`.
  - Add `LoadSoundForPlate_FailedPlateWithoutFailSound_ShouldStaySilent`: `ResourceExists("Sounds/Stage failed.ogg")` is false, so the result is `null` and `LoadSound` is never called.
  - Add a `PopulateTelemetry` test asserting that `ResultSoundPath` and `NewRecord` come through.
  - `DTXMania.Test/GameApi/GameTelemetrySnapshotTests.cs` and `DTXMania.Automation.Tests/Telemetry/GameStateSnapshotTests.cs`: extend the existing serialization/parse round-trip with the two new fields.

### Task 4 — Integration test: the full fail/clear/fail/clear sequence

- [ ] New `DTXMania.Test/Song/FailedRunScorePersistenceTests.cs`, `[Trait("Category", "Integration")]`. It uses the same in-memory SQLite `SongDatabase` setup as `SongScoreStoreSkillSaveTests`, the production `SongScoreStore`, and `ResultScreenModel.Create`. Each step's `previousScore` is the row reloaded from the database, which stands in for "return to Song Select and reopen the score store". The test runs one `[Fact]`, `FailClearFailClear_ShouldOnlyLetClearsSetBestsAndNewRecord`:
  1. Fresh failure (Score 1000). NEW is false. The row has `PlayCount 1`, zero bests and a `Failed` history line.
  2. Clear (Score 500, lower than the failure). NEW is true. `BestScore 500`, `ClearCount 1`, `HighSkill` set.
  3. Failure with Score 900 and a higher MaxCombo, GameSkill and PlayingSkill. NEW is false. Every best is unchanged. `PlayCount 3`, `LastScore 900`, `ProgressBar` follows the `ShouldReplace` fail rule.
  4. Clear (Score 600). NEW is true and `BestScore 600`.
  5. An assisted (`UsedAutoPlay`) failure and a `CompletionReason.Unknown` run have `IsSavable == false`, and their models report NEW false. `ResultStageScoreSaveTests` already covers that `ResultStage` skips the save for them; do not duplicate it.

### Task 5 — Out-of-process E2E: an unassisted failure through the real game

- [ ] `DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs`: add the optional `bool noFail = true` to `Build(...)` and `SeedConfigDatabase(...)` (spec §5). Extend `E2EFixtureBuilderTests` with one assertion that `noFail: false` seeds `NoFail=False`.
- [ ] New `DTXMania.E2E/FailedRunSmokeTests.cs`, `[Trait("Category", "E2E")]`, modeled on `GameplayRankSmokeTests`. Build with `Build(runRoot, repoRoot, E2EGameLaunch.ResolveApiPort(), enableAutoPlayLanes: false, useBundledDefaultSkin: true, drumNoteTailBars: 8, noFail: false)`. Then:
  - Navigate to Song Select, `StartSongAsync(client, E2EFixtureBuilder.SongTitle, ...)`, send no input, and `WaitForCompletedResultAsync`.
  - Assert `CompletionReason == "PlayerFailed"`, `ClearFlag == false`, `NewRecord == false`, and `ResultSoundPath == null` (the bundled CX Neon has no fail sound and must not fall back to `Stage Clear.ogg`).
  - Wait with `Eventually` for `ScoreSaveStatus == "Saved"`.
  - Copy the game-written result PNG (`WaitForResultScreenshotAsync`) to `failed-result.png`.
  - Dispose the game, open `appdata/songs.db` with `SongDbContext`, and assert the fixture chart's row: `PlayCount 1`, `ClearCount 0`, `BestScore 0`, `MaxCombo 0`, `HighSkill 0`, `BestAchievementRate 0`, `FullCombo false`, `LastPlayedAt != null`, newest history line contains `Failed`.

### Task 6 — Verify and open the PR

- [ ] Run every check in the acceptance section below and fix what fails.
- [ ] `git diff main -- DTXMania.Game/Lib/Song/Entities/SongDatabase.cs DTXMania.Game/Lib/Resources/SoundPath.cs` is empty: no schema bump and no pack inventory change.
- [ ] Commits follow Conventional Commits, e.g. `fix: keep failed runs out of personal bests (HPA-734)`.
- [ ] Attach to the PR: the MCP screenshots, the `songs.db` query output after each MCP run, the result telemetry JSON, and the test summary.

## E2E acceptance criteria (agent-executed, macOS only)

The change is shared logic, so one platform is enough. An agent runs every check. Live checks drive the game through the `dtxmania` MCP tools (`game_list_clients`, `game_get_state`, `game_send_key`, `game_screenshot`). Those tools use the same GameApi JSON-RPC as the E2E harness. No check needs a human.

### Automated suites

| # | Ticket criterion | Command | Pass condition |
| -- | -- | -- | -- |
| A1 | Failed runs never set or replace bests; clears still do | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongScoreStore\|FullyQualifiedName~FailedRunScorePersistence\|FullyQualifiedName~PlaybackSpeedScorePersistence\|FullyQualifiedName~NxScoreImporter"` | Green, including the Task 1 and Task 4 tests. |
| A2 | No NEW, record sound or clear jingle on failure; failure sound when present | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ResultScreenModel\|FullyQualifiedName~ResultStage\|FullyQualifiedName~GameTelemetrySnapshot"` and `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj` | Green. Failed maps to `Sounds/Stage failed.ogg` and is `null` without it. `Stage Clear.ogg` is never loaded for Failed. |
| A3 | Real game: unassisted fresh failure | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~FailedRunSmokeTests"` | Green (Task 5 assertions). |
| A4 | No regressions | `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj`, `dotnet test DTXMania.Test/DTXMania.Test.csproj`, `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, the existing `GameplayAutoPlaySmokeTests` and `GameplayRankSmokeTests`, `python3 -m unittest discover -s tools/sfxgen -p "test_*.py"`, `python3 tools/sfxgen/sfxgen.py validate` | All green. The sfxgen inventory is unchanged. |

### Live MCP run (fail → clear → fail, both skins)

**Setup.** The agent does all of this. `$S` is a fresh scratch directory, and `$K` is `DTXMANIA_API_KEY` from `.mcp.json`. The API is at port 4693.

1. Write `$S/Songs/Probe/probe.dtx`. Its 32nd-note bass drum stream (62.5 ms apart) means every scripted Space press lands within about 31 ms of a chip, whatever the JSON-RPC latency:
   ```
   #TITLE: HPA-734 Probe
   #ARTIST: CI
   #BPM: 120
   #DLEVEL: 50
   ```
   Then add one line per bar 001–008: `#0NN13: ` followed by `13` repeated 32 times.
2. Seed `$S/config.db`:
   ```sql
   CREATE TABLE ConfigEntries (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
   PRAGMA user_version = 1;
   INSERT INTO ConfigEntries VALUES
     ('SongRoot.0','$S/Songs'),('SkinPath','Default'),('EnableGameApi','True'),
     ('GameApiPort','4693'),('GameApiKey','$K'),('NoFail','False'),
     ('ScreenWidth','1280'),('ScreenHeight','720'),('FullScreen','False'),('VSyncWait','False');
   ```
   Leave out every `AutoPlay.N` row, so the run is unassisted.
3. Launch with `DTXMANIA_APPDATA_ROOT=$S dotnet run --project DTXMania.Game/DTXMania.Game.Mac.csproj`, in the background, recording its PID. Get the `client_id` from `game_list_clients`.
4. To start a run: wait for Title, press Enter, then in SongSelect press Down/Enter until `game_get_state` shows `selectedSongTitle == "HPA-734 Probe"`, then press Enter. A run is finished when `stageType == "Result"`, `stageCompleted == true` and `scoreSaveStatus == "Saved"`.
5. To switch skin or NoFail between runs: stop only the PID you started, `UPDATE ConfigEntries SET Value=...` in `$S/config.db`, and relaunch.
6. After each run, read the score store with `sqlite3 -header $S/songs.db "SELECT PlayCount,ClearCount,BestScore,BestPerfect,BestGreat,BestGood,BestPoor,BestMiss,TotalNotes,MaxCombo,FullCombo,HighSkill,BestAchievementRate,LastScore,LastSkillPoint,SongSkill,LastPlayedAt,ProgressBar FROM SongScores"` and `SELECT HistoryLine FROM PerformanceHistory ORDER BY DisplayOrder`.

| # | Ticket criterion | Run | Pass condition |
| -- | -- | -- | -- |
| M0 | Baseline (bug reproduction) | On a `main` build with the same setup and a new `$S`: NoFail off, CX Neon. Press Space 15 times in the first bars, then stop until the run fails. Take `game_screenshot` after the reveal. Repeat with `SkinPath=<repo>/DTXManiaNX/Runtime/System/` (the local NX checkout) in another new `$S`. | Screenshots `m0-neon.png` and `m0-nx.png` are kept as each skin's current layout. `songs.db` shows the failed run's score as `BestScore`, which is the bug. |
| M1 | Fresh failure counts but sets no best; no clear/record feedback; silent without a fail sound | PR build, new `$S`, CX Neon, NoFail off. Press Space 5 times, then stop until it fails. | Telemetry: `completionReason == "PlayerFailed"`, `clearFlag == false`, `newRecord == false`, `resultSoundPath == null`. DB: `PlayCount 1`, `ClearCount 0`, every best `0`, `FullCombo 0`, `LastScore == telemetry score > 0`, `LastPlayedAt` set, `ProgressBar` non-empty, history `Failed`. Screenshot `m1-neon.png` has no NEW RECORD badge. |
| M2 | A qualifying clear after failures earns a record | Same `$S`, `NoFail=True`. Press Space 3 times, then let the song end. | `completionReason == "SongComplete"`, `clearFlag == true`, `newRecord == true`, `resultSoundPath` is one of the Stage Clear, Full Combo or Excellent paths. DB: `PlayCount 2`, `ClearCount 1`, `BestScore == this run's score`, `MaxCombo`, `HighSkill` and `BestAchievementRate` equal this run's values. Screenshot `m2-neon.png` shows the NEW RECORD badge. |
| M3 | A failure that beats the saved best changes no best | Same `$S`, `NoFail=False`. Press Space repeatedly until telemetry `score` exceeds the M2 `BestScore`, then stop until it fails. If it failed first with a lower score, repeat the run with faster presses. | `newRecord == false`, `resultSoundPath == null`. DB: every best field, `ClearCount 1` and `FullCombo` unchanged from M2. `PlayCount` is up by one per M3 attempt, and `LastScore` is the M3 score (> `BestScore`). Newest history line is `Failed`. Screenshot `m3-neon.png`: no NEW badge. |
| M4 | Failure sound used when the skin has one | New `$S`, `SkinPath=<repo>/DTXManiaNX/Runtime/System/`, NoFail off. Repeat the M1 input. | `resultSoundPath == "Sounds/Stage failed.ogg"`, `newRecord == false`. DB rules as in M1. Screenshot `m4-nx.png`. |
| M5 | Exclusions unchanged | Same `$S` as M3. (a) Add `AutoPlay.5=true` and let the run finish. (b) Remove it, start a run, press Esc mid-song to quit. | (a) `scoreSaveStatus == "NotStarted"`. (b) No save. `PlayCount` is unchanged from M3 after both. |
| M6 | Each skin keeps its own layout | The agent compares `m1-neon.png`/`m3-neon.png` with `m0-neon.png`, and `m4-nx.png` with `m0-nx.png`. | Same layout, plate/FAILED text, fonts and element positions on each skin. Only the numbers differ, and the NEW RECORD badge is gone after the fix. |

The NX skin used in M0, M4 and M6 is the gitignored local `DTXManiaNX/Runtime/System` checkout, which ships `Sounds/Stage failed.ogg`. If it is missing, the agent uses a copy of `System/` with any `.ogg` copied to `Sounds/Stage failed.ogg` for M4, and skips the NX half of M6, saying so in the PR.
