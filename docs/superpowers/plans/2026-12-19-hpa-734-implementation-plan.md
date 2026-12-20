# HPA-734 Implementation Plan: Keep failed runs out of personal bests and suppress clear audio

- **Linear:** [HPA-734](https://linear.app/cwchanap/issue/HPA-734/results-keep-failed-runs-out-of-personal-bests-and-suppress-clear)
- **Spec:** [../specs/2026-12-19-hpa-734-design.md](../specs/2026-12-19-hpa-734-design.md)
- **Branch:** `jack65786656/hpa-734-results-keep-failed-runs-out-of`
- **Scope:** one PR. It touches about 7 production files and adds no files outside tests. Implementer Haiku, per-task reviewer Sonnet, final reviewer Opus (`~/.claude/agents`).

## Single-PR checklist

Use TDD for each task: change or add the tests first, watch them fail, then change the code. Each task ends with `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` and the test classes it names.

### Task 1 — Score store: failed runs never write bests

- [ ] `DTXMania.Game/Lib/Song/Entities/SongScoreStore.cs`, `SaveScoreTransactionAsync`: make the change in the spec §1 table.
  - Move the `BestScore`/`BestPerfect..BestMiss`/`TotalNotes`, `MaxCombo`, `FullCombo`, `HighSkill` and `BestAchievementRate` writes into `if (summary.ClearFlag) { ... }`, together with the existing `ClearCount++`.
  - Inside that block, replace `isFirstPlay` with `var hasNoClearedBest = score.ClearCount == 0 && score.BestScore == 0;`, read before `ClearCount++`. The breakdown is overwritten when `hasNoClearedBest || summary.Score > score.BestScore`. Drop the now-unused `wasNewlyCreated` local if nothing else reads it.
  - Use `var newSkillRecord = summary.ClearFlag && summary.GameSkill > score.HighSkill;`. Keep the `NxProgressRecord.ShouldReplace(...)` call outside the block, unchanged.
  - Keep `SongSkill`, `LastScore`, `LastSkillPoint`, `LastPlayedAt`, `PlayCount++`, the history merge and the receipt outside the block, unchanged.
  - Update the `UpdateScoreAsync` XML doc: failed runs update only play count, history, last-attempt fields and progress.
- [ ] Fix the existing tests that encode the old rule. `PerformanceSummary.ClearFlag` defaults to `false`, so a fixture that leaves it out is now a failed run. Grep every `new PerformanceSummary` in `SongScoreStore*Tests` and `SongManagerUpdateScoreTests` that asserts a best field.
  - Explicit `ClearFlag = false` where the test is really about a best-field rule: set `ClearFlag = true` and keep the assertion. This covers:
    - `SongScoreStoreHighSkillTests`: `..._LowerRate_ShouldPreserveBestAchievementRate` and `..._GameSkillNotHigher_ShouldPreserveHighSkill`;
    - `SongScoreStoreSkillSaveTests`: `UpdateScoreAsync_FirstZeroScoreRun_InitializesBestRunFields`, `..._WorseRunThanStoredBest_...` and `..._OutOfDomainPlayingSkill_...`.
  - `ClearFlag` left out (HPA-1121 tests): add `ClearFlag = true`. This covers `SongScoreStoreHighSkillTests.UpdateScoreAsync_HigherRateWithoutNewSkillRecord_ShouldOnlyRaiseBestAchievementRate` (~line 193) and `SongScoreStoreSkillSaveTests.UpdateScoreAsync_LevelZeroChart_ShouldRecordAchievementRate` (~line 486).
  - `SongManagerUpdateScoreTests.UpdateScoreAsync_ShouldKeepTheBestProgressRecordAndPublishIt` (~line 297). Its first `SaveAsync(false, 30.0, Reached(20))` used to raise `HighSkill` to 30, which made the later `SaveAsync(true, 25.0, Reached(64))` a clear without a new skill record. Change that first call to `SaveAsync(true, 30.0, Reached(20))`. The first clear seeds `HighSkill` 30 and takes the empty progress record. Keep every later line, so the test still covers both the failed-run progress rule and the "clear without a new skill record keeps the record" rule.
  - Leave these unchanged: `UpdateScoreAsync_ClearFlagFalse_DoesNotIncrementClearCount`, and the `ClearFlag = false` fixture at `SongManagerUpdateScoreTests` ~line 411, which only checks play count and history.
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
- [ ] `DTXMania.Test/Stage/ResultStageTests.cs`, `OnUpdate_WhenRevealCompletesAndNewRecordSoundExists_ShouldPlayNewRecordSoundOnce` (~line 683): its summary leaves `ClearFlag` out. Add `ClearFlag = true` so it still covers the record sound on a clear.
- [ ] Add `UpdateScoreAsync_FailClearFailClear_ShouldOnlyLetClearsSetBestsAndNewRecord` to `DTXMania.Test/Song/SongScoreStoreSkillSaveTests.cs`. It covers the ticket's full sequence in one `[Fact]`, reusing that class's SQLite setup. It lives in Task 2, not Task 1, because its NEW assertions only pass once the `IsNewRecord` guard exists.
  - **Seed:** an unplayed score row (`PlayCount 0`) for the chart, so attempt 1 has a real non-null `previousScore` instead of the null that suppresses NEW unconditionally.
  - **Each attempt:**
    - Build a summary with its own non-empty `RunId`, and a `CompletionReason` that matches its `ClearFlag` (`PlayerFailed` + `false`, or `SongComplete` + `true`).
    - Assert `summary.IsSavable`. Otherwise the model would reject the run before reaching the new guard.
    - Load the pre-save row with `new SongScoreStore(_svc).GetScoreWithHistoryAsync(chartId, DRUMS, 100)`.
    - Evaluate `ResultScreenModel.Create(summary, null, 0, null, preSaveRow).NewRecord`.
    - Save with `UpdateScoreAsync`.
    - Reload through `GetScoreWithHistoryAsync`, which includes history. The class's `LoadSavedScoreAsync` helper reads only the score.
  - **The four attempts:**
    1. Fresh failure (Score 1000). NEW false. `PlayCount 1`, zero bests, newest history line `Failed`.
    2. Clear (Score 500, below the failure). NEW true. `BestScore 500`, `ClearCount 1`, `HighSkill` set.
    3. Failure with Score 900 and a higher MaxCombo, GameSkill and PlayingSkill. NEW false. Every best unchanged. `PlayCount 3`, `LastScore 900`, `ProgressBar` follows the `ShouldReplace` fail rule.
    4. Clear (Score 600). NEW true. `BestScore 600`, `ClearCount 2`.
  - **Discrimination:** attempt 3 alone proves the guard. On the current code, a savable 900-point failure against a 500 best returns NEW.

### Task 3 — Result audio and telemetry

- [ ] `DTXMania.Game/Lib/Stage/ResultStage.cs`:
  - Add `private const string StageFailedSoundPath = "Sounds/Stage failed.ogg";`, not in `SoundPath.cs` (see the spec §3).
  - Extract `internal static string ResultSoundPathFor(ResultPlateKind)`, with an explicit arm for each of the four kinds (Failed → `StageFailedSoundPath`). `LoadSoundForPlate` becomes `TryLoadSound(ResultSoundPathFor(kind))`.
  - Rewrite the private `TryLoadSound(path)` in the `SongSelectionPreviewController.LoadStopped` style (spec §3):
    - keep the `ResourceExists` pre-check;
    - call `_resourceManager.TryLoadSound(path, out var sound)`;
    - on `false`, call `sound?.RemoveReference()` and return `null`;
    - keep the outer `catch` → `null`.
  - Add `private string? _resultSoundPath;` and `private bool _newRecordSoundStarted;`.
    - `PlayResultSound` sets `_resultSoundPath = ResultSoundPathFor(_resultModel.PlateKind)` only when `_resultSound?.Play()` returns non-null.
    - `PlayNewRecordSoundIfReady` sets `_newRecordSoundStarted = true` only when `_newRecordSound?.Play()` returns non-null. It keeps setting the existing `_newRecordSoundPlayed` "done" flag as today.
    - `OnActivate` resets both before `PlayResultSound()`, and `CleanupComponents` clears them.
  - In `PopulateTelemetry`, set:
    - `telemetry.ResultSoundPath = _resultSoundPath;`
    - `telemetry.NewRecord = _resultModel?.NewRecord;`
    - `telemetry.NewRecordSoundStarted = _newRecordSoundStarted;`
- [ ] `DTXMania.Game/Lib/GameTelemetrySnapshot.cs`: add `public string? ResultSoundPath { get; set; }`, `public bool? NewRecord { get; set; }` and `public bool? NewRecordSoundStarted { get; set; }`.
- [ ] `DTXMania.Automation/Telemetry/GameStateSnapshot.cs`: add `ResultSoundPath => GetTelemetryString("resultSoundPath")`, `public bool? NewRecord => GetTelemetryBool("newRecord");` and `public bool? NewRecordSoundStarted => GetTelemetryBool("newRecordSoundStarted");`. Keep them nullable, like `SelectedPreviewImageReady`, so missing telemetry is never read as `false`.
- [ ] Tests:
  - `DTXMania.Test/Stage/ResultStageTests.cs`: rename `LoadSoundForPlate_FailedPlate_ShouldLoadStageClearSound` to `..._ShouldLoadStageFailedSound` and verify `TryLoadSound("Sounds/Stage failed.ogg", out _)` once and no load of `"Sounds/Stage Clear.ogg"`.
  - Change the `[InlineData(ResultPlateKind.Failed, "Sounds/Stage Clear.ogg")]` row of `LoadSoundForPlate_ShouldMapPlateToCorrectSoundPath` to `"Sounds/Stage failed.ogg"`.
  - The mocks now stub `TryLoadSound(path, out sound)` instead of `LoadSound`. Update every existing `LoadSound` setup and verify in `ResultStageTests` the same way.
  - Rename `OnActivate_WhenResultFailed_ShouldLoadStageClearSound` (~line 1868) to `OnActivate_WhenResultFailed_ShouldPlayStageFailedSoundOnce`. On a failed activation with the fail cue available:
    - its `Play()` runs once and telemetry `ResultSoundPath == "Sounds/Stage failed.ogg"`;
    - `Stage Clear.ogg` and `New Record.ogg` are never loaded or played, including after the reveal completes (extend with the `OnUpdate` reveal path from ~line 683);
    - `NewRecordSoundStarted == false`.
  - Add `LoadSoundForPlate_FailedPlateWithoutFailSound_ShouldStaySilent`: `ResourceExists("Sounds/Stage failed.ogg")` is false, so the result is `null` and the loader is never called.
  - Add `OnActivate_WhenFailSoundIsSilentFallback_ShouldNotReportStart`: `TryLoadSound` returns `false` with a fallback sound, so the fallback gets `RemoveReference()` once, nothing plays and `ResultSoundPath == null`.
  - Add `OnActivate_WhenPlayReturnsNull_ShouldNotReportStart`: the sound loads but `Play()` returns `null`, so `ResultSoundPath == null`.
  - On the clear-with-NEW reveal test (~line 683), assert `NewRecordSoundStarted == true` after the reveal and `false` before it.
  - `DTXMania.Test/GameApi/GameTelemetrySnapshotTests.cs` and `DTXMania.Automation.Tests/Telemetry/GameStateSnapshotTests.cs`: extend the existing serialization/parse round-trip with the three new fields, including the missing-field → `null` case.

### Task 4 — Song Select: no rank icon on a never-cleared chart

- [ ] `DTXMania.Game/Lib/Song/Components/SongStatusPanel.cs` (spec §6):
  - Add `internal static bool HasRankToShow(SongScore score) => score.ClearCount > 0 || score.BestAchievementRate > 0;`.
  - In `DrawRankSymbol`, keep `if (score == null || score.PlayCount == 0) return;` and wrap **only** the rank-sprite draw in `if (HasRankToShow(score))`.
  - The FC badge draw (`score.FullCombo`, atlas column 8) stays outside that condition.
- [ ] Leave `SongBarRenderer.ResolveClearStatus` unchanged. A failed-only chart keeps the dimmed Failed lamp (spec, Interactions).
- [ ] `DTXMania.Test/UI/SongStatusPanelLogicTests.cs`:
  - Add a `HasRankToShow` theory with three cases:
    - failed-only (`ClearCount 0`, rate 0) → false;
    - 0 % clear (`ClearCount 1`, rate 0) → true;
    - NX-imported (`ClearCount 0`, rate 77) → true.
  - Extend the existing draw test `DrawRankSymbol_WhenScoreHasRankAndFullCombo_ShouldDrawRankAndBadge` (~line 962) with two rows, which also proves the guard is wired to the right draw:
    - an imported FC row (`PlayCount 1`, `ClearCount 0`, rate 0, `FullCombo true`) draws **only** atlas column 8;
    - a genuine failed-only row draws nothing.

### Task 5 — Out-of-process E2E: an unassisted failure through the real game

- [ ] `DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs`: add the optional `bool noFail = true` to `Build(...)` and `SeedConfigDatabase(...)` (spec §5). Extend `E2EFixtureBuilderTests` with one assertion that `noFail: false` seeds `NoFail=False`.
- [ ] New `DTXMania.E2E/FailedRunSmokeTests.cs`, `[Trait("Category", "E2E")]`, modeled on `GameplayRankSmokeTests`. Build with `Build(runRoot, repoRoot, E2EGameLaunch.ResolveApiPort(), enableAutoPlayLanes: false, useBundledDefaultSkin: true, drumNoteTailBars: 8, noFail: false)`. Then:
  - Navigate to Song Select, `StartSongAsync(client, E2EFixtureBuilder.SongTitle, ...)`, send no input, and `WaitForCompletedResultAsync`.
  - Assert `CompletionReason == "PlayerFailed"` and `ClearFlag == false`.
  - Assert `Assert.Equal(false, resultState.NewRecord)` and `Assert.Equal(false, resultState.NewRecordSoundStarted)`. Both are explicit, so missing telemetry fails.
  - Assert `ResultSoundPath == null`. The bundled CX Neon has no fail cue, and the run must not start `Stage Clear.ogg`. Read `NewRecordSoundStarted` only after `WaitForResultScreenshotAsync` below, once the reveal has completed.
  - Wait with `Eventually` for `ScoreSaveStatus == "Saved"`.
  - Wait for the game-written result PNG (`WaitForResultScreenshotAsync`, which means the reveal is complete), re-read the state for the reveal-time fields, and copy the PNG to `failed-result.png`.
  - Dispose the game, open `appdata/songs.db` with `SongDbContext`, and assert the fixture chart's row:
    - `PlayCount 1`, `ClearCount 0`;
    - `BestScore 0`, `BestPerfect 0`, `BestMiss 0`, `TotalNotes 0`;
    - `MaxCombo 0`, `HighSkill 0`, `BestAchievementRate 0`, `FullCombo false`;
    - `LastPlayedAt != null`, newest history line contains `Failed`.
  - `BestMiss` and `TotalNotes` are the fields a zero-input failure still pollutes on `main`, which writes the miss count and the note total. Asserting them makes this test fail before the fix, not only after it.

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
| A1 | Failed runs never set or replace bests; clears still do; failed-only charts show no rank | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongScoreStore\|FullyQualifiedName~SongManagerUpdateScore\|FullyQualifiedName~PlaybackSpeedScorePersistence\|FullyQualifiedName~NxScoreImporter\|FullyQualifiedName~SongStatusPanel"` | Green, including the Task 2 sequence test and the Task 4 rank/FC draw cases. |
| A2 | No NEW, record sound or clear jingle on failure; failure sound when present | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ResultScreenModel\|FullyQualifiedName~ResultStage\|FullyQualifiedName~GameTelemetrySnapshot"` and `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj` | Green. On failure the fail cue plays once when it is available. Neither clear nor record cue plays. A missing cue, a silent fallback or a null `Play()` never reports a start. |
| A3 | Real game: unassisted fresh failure | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~FailedRunSmokeTests"` | Green (Task 5 assertions). |
| A4 | No regressions | `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj`, `dotnet test DTXMania.Test/DTXMania.Test.csproj`, `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, the existing `GameplayAutoPlaySmokeTests` and `GameplayRankSmokeTests`, `python3 -m unittest discover -s tools/sfxgen -p "test_*.py"`, `python3 tools/sfxgen/sfxgen.py validate` | All green. The sfxgen inventory is unchanged. |

### Live MCP run (the ticket's journey on one database, plus a skin comparison)

The live run plays the ticket's four attempts on **one chart and one database**, in a real game and through the real Song Select score lookup (`SongLibrary` publish → `ResultStage.ResolvePreviousScore`). The SQLite test in Task 2 skips that lookup. A separate pass compares each skin with its current layout.

**Setup.** The agent does all of this. `$S` is a fresh scratch directory, `$K` is `DTXMANIA_API_KEY` from `.mcp.json`, and the API is `http://localhost:4693/jsonrpc` with header `X-Api-Key: $K`.

1. **Chart.** Write `$S/Songs/Probe/probe.dtx`:
   ```
   #TITLE: HPA-734 Probe
   #ARTIST: CI
   #BPM: 120
   #DLEVEL: 50
   ```
   Then add one line per bar 001–008: `#0NN13: 13131313131313131313131313131313`.
   - That is bass-drum 16ths 125 ms apart, after a 2 s empty bar 0. Every press lands within 62.5 ms of a chip, inside the pedal Great window (±84 ms, `HitRanges.Pedals`).
   - Unattended, the chart misses 8 notes a second. The 17th miss (life < 2) fails the run about 2 s into the stream.
2. **Config.** Seed `$S/config.db`:
   ```sql
   CREATE TABLE ConfigEntries (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
   PRAGMA user_version = 1;
   INSERT INTO ConfigEntries VALUES
     ('SongRoot.0','$S/Songs'),('SkinPath','Default'),('EnableGameApi','True'),
     ('GameApiPort','4693'),('GameApiKey','$K'),('NoFail','False'),
     ('ScreenWidth','1280'),('ScreenHeight','720'),('FullScreen','False'),('VSyncWait','False');
   ```
   Leave out every `AutoPlay.N` row, so the runs are unassisted.
3. **Burst script.** Write a scratch script, `burst.py`, using Python's standard library. MCP round trips are too slow to beat a 2 s failure window, so the script does the timing. It:
   - polls `getGameState` until the telemetry `currentSongTimeMs >= 2000`;
   - sends `N` Space presses as fast as the API allows, each a `sendInput` with `{"type":2,"data":"Space"}` then `{"type":3,"data":"Space"}`;
   - stops and prints the final telemetry `score` and `maxCombo`.

   Every other step uses the `dtxmania` MCP tools.
4. **Launch.** Run `DTXMANIA_APPDATA_ROOT=$S dotnet run --project DTXMania.Game/DTXMania.Game.Mac.csproj` in the background and record its PID. Get the `client_id` from `game_list_clients`.
5. **Start a run.** Wait for Title and press Enter. In SongSelect, press Down/Enter until `game_get_state` shows `selectedSongTitle == "HPA-734 Probe"`, then press Enter. Run `burst.py N` when the step calls for presses.
6. **Wait for the right end state.** Before pressing anything, wait for the case's own terminal condition:
   - **Saved run:** `stageType == "Result"`, `scoreSaveStatus == "Saved"`, **and** one new, complete `$S/Screenshots/result-*.png`. Track the file count across runs, and check the PNG signature and IEND, the same way as `E2EStageHelpers.WaitForResultScreenshotAsync`. The PNG appears only after the reveal completes. Use it as the result capture, and read the reveal-time telemetry (`newRecordSoundStarted`) after it appears. Only then press Enter once to return to Song Select. Before the reveal completes, Enter only finishes the reveal.
   - **AutoPlay run:** `stageType == "Result"`, `scoreSaveStatus == "NotStarted"` and a new result PNG. It never reaches `Saved`.
   - **Esc mid-song:** `stageType == "SongSelect"` straight from Performance, with no Result stage and no new PNG.
7. **Switch NoFail or skin.** Stop only the PID you started, `UPDATE ConfigEntries SET Value=...` in `$S/config.db`, and relaunch.
8. **Read the score store** after each attempt, back in Song Select:
   - `sqlite3 -header $S/songs.db "SELECT PlayCount,ClearCount,BestScore,BestPerfect,BestGreat,BestGood,BestPoor,BestMiss,TotalNotes,MaxCombo,FullCombo,HighSkill,BestAchievementRate,LastScore,LastSkillPoint,SongSkill,LastPlayedAt,ProgressBar FROM SongScores"`
   - `SELECT HistoryLine FROM PerformanceHistory ORDER BY DisplayOrder`

   Then `game_screenshot` the Song Select status panel with the probe chart selected.

**The journey (CX Neon, one `$S`, PR build):**

| # | Ticket criterion | Run | Pass condition |
| -- | -- | -- | -- |
| M1 | A fresh failure counts but sets no best, gives no clear or record feedback, and is silent without a fail cue | NoFail off, `burst.py 4`, then let it fail. | **Telemetry:** `completionReason == "PlayerFailed"`, `clearFlag == false`, `newRecord == false`, `resultSoundPath == null`, `newRecordSoundStarted == false`. **DB:** `PlayCount 1`, `ClearCount 0`, every best `0`, `FullCombo 0`, `LastScore == telemetry score > 0`, `LastPlayedAt` set, `ProgressBar` non-empty, history `Failed`. **Result PNG:** no NEW RECORD badge. **Song Select:** no rank icon and no achievement %, dimmed Failed lamp, play count 1. |
| M2 | Clear it, deliberately low | `NoFail=True`, no presses. The song ends at 0 points. | **Telemetry:** `clearFlag == true`, `resultSoundPath == "Sounds/Stage Clear.ogg"`, `newRecord == false` (0 does not beat 0). **DB:** `PlayCount 2`, `ClearCount 1`, `BestScore 0`. The zero-score first clear initialized `BestMiss == TotalNotes == 128`. **Song Select:** now shows a rank icon (E, a 0 % clear). |
| M3 | Fail again with values above the saved best; no best changes | `NoFail=False`, `burst.py 12`, then let it fail. Count the run as evidence only if the printed `score` and `maxCombo` are both above the M2 bests (0 and 0); otherwise repeat with a larger `N`. | **Telemetry:** `newRecord == false`, `newRecordSoundStarted == false`, `resultSoundPath == null`. **DB:** every best field, `ClearCount 1` and `FullCombo` are unchanged from M2. `PlayCount` is up by one per M3 attempt, `LastScore` is the M3 score (> `BestScore`), `ProgressBar` follows the fail rule, newest history `Failed`. **Result PNG:** no NEW badge. **Song Select:** same rank icon as after M2. |
| M4 | A later qualifying clear earns a record | `NoFail=True`, `burst.py 8`, let the song end. | **Telemetry:** `newRecord == true`, `newRecordSoundStarted == true` (read after the PNG), `resultSoundPath` is a clear cue. **DB:** `ClearCount 2`, `BestScore == this run's score > 0`, `MaxCombo`, `HighSkill` and `BestAchievementRate` from this run, `PlayCount` up by one. **Result PNG:** NEW RECORD badge. |
| M5 | Exclusions unchanged | Same `$S`. (a) Add `AutoPlay.5=true` and let the run finish. (b) Remove it, start a run and press Esc mid-song. | Each run reaches its own end state from step 6. `PlayCount` and every other column are unchanged from M4. |

**Skin comparison (same chart, each skin against its current layout):**

| # | Run | Pass condition |
| -- | -- | -- |
| M6 | **Baseline.** Check out `main` in a scratch worktree (`git worktree add`) and build it. With a fresh `$S` each, repeat the M1 input once on CX Neon (`SkinPath=Default`) and once on NX (`SkinPath=<repo>/DTXManiaNX/Runtime/System/`). Keep each result PNG and Song Select capture. | The `main` captures show each skin's current layout. On `main` the fresh failure shows the NEW badge, which is the bug. |
| M7 | **PR build, NX.** Fresh `$S` with the NX `SkinPath`, M1 input. | **Telemetry:** `resultSoundPath == "Sounds/Stage failed.ogg"`, `newRecord == false`, `newRecordSoundStarted == false`. DB rules as in M1. |
| M8 | **Compare.** The agent compares PR M1 against `main` M6-Neon, and PR M7 against `main` M6-NX: the result PNG and the Song Select capture for each. | On each skin the layout, plate or FAILED text, fonts and element positions match. Allowed differences: the numbers, the NEW badge (gone after the fix) and the Song Select rank icon (gone on a failed-only chart). |

NX parity needs the real NX skin: the gitignored local `DTXManiaNX/Runtime/System` checkout, which ships `Sounds/Stage failed.ogg`. If that checkout is missing, mark M6-NX and M8-NX as **blocked** in the PR, and do not substitute anything. M7's fail-cue routing can still be shown with a copy of `System/` that has any `.ogg` copied to `Sounds/Stage failed.ogg`. That copy proves routing only, never NX layout parity.

Stop only the processes you started, and remove the scratch worktree afterwards.
