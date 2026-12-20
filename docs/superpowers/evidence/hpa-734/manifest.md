# HPA-734 — automated verification evidence (failed runs kept out of personal bests)

All automated acceptance suites from the implementation plan's Task 6 "Automated suites" table (A1–A4), run on macOS from the repository root on the HPA-734 branch. Complete command output is kept in the git-ignored `.superpowers/sdd/2026-12-19-hpa-734-implementation-plan/` directory as `6a-*.log` files. No `ALSOFT_DRIVERS` override was needed: every game launch reached the audio device. `DTXMANIACX_ENABLE_GRAPHICS_TESTS` was never set, which is why the 63 graphics-device tests report Skipped in A4's full unit run — that is the expected opt-in behavior on macOS.

| Check | Command | Result summary | Log |
| --- | --- | --- | --- |
| A1 | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongScoreStore\|FullyQualifiedName~SongManagerUpdateScore\|FullyQualifiedName~PlaybackSpeedScorePersistence\|FullyQualifiedName~NxScoreImporter\|FullyQualifiedName~SongStatusPanel"` | `Passed!  - Failed:     0, Passed:   375, Skipped:     0, Total:   375, Duration: 1 s - DTXMania.Test.dll (net10.0)` | `6a-a1.log` |
| A2a | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ResultScreenModel\|FullyQualifiedName~ResultStage\|FullyQualifiedName~GameTelemetrySnapshot"` | `Passed!  - Failed:     0, Passed:   193, Skipped:     0, Total:   193, Duration: 989 ms - DTXMania.Test.dll (net10.0)` | `6a-a2a.log` |
| A2b | `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj` | `Passed!  - Failed:     0, Passed:    75, Skipped:     0, Total:    75, Duration: 15 s - DTXMania.Automation.Tests.dll (net10.0)` | `6a-a2b.log` |
| A3 | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~FailedRunSmokeTests" -p:EnableWindowsTargeting=true` | `Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 25 s - DTXMania.E2E.dll (net10.0)` | `6a-a3.log` |
| A4 build | `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` | `Build succeeded.` / `    0 Warning(s)` / `    0 Error(s)` | `6a-a4-build.log` |
| A4 unit (full) | `dotnet test DTXMania.Test/DTXMania.Test.csproj` | `Passed!  - Failed:     0, Passed: 11057, Skipped:    63, Total: 11120, Duration: 23 s - DTXMania.Test.dll (net10.0)` | `6a-a4-unit-full.log` |
| A4 E2E-Support | `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true` | `Passed!  - Failed:     0, Passed:    92, Skipped:     0, Total:    92, Duration: 847 ms - DTXMania.E2E.dll (net10.0)` | `6a-a4-e2e-support.log` |
| A4 gameplay smokes | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~GameplayAutoPlaySmokeTests\|FullyQualifiedName~GameplayRankSmokeTests" -p:EnableWindowsTargeting=true` | `Passed!  - Failed:     0, Passed:    17, Skipped:     0, Total:    17, Duration: 2 m 42 s - DTXMania.E2E.dll (net10.0)` | `6a-a4-smokes.log` |
| A4 sfxgen tests | `python3 -m unittest discover -s tools/sfxgen -p "test_*.py"` | `Ran 24 tests in 5.166s` / `OK` | `6a-a4-sfxgen-tests.log` |
| A4 sfxgen validate | `python3 tools/sfxgen/sfxgen.py validate` | `validate: 0 problem(s)` | `6a-a4-sfxgen-validate.log` |

No failure occurred anywhere in A1–A4; no test was re-run, and no `main` comparison was needed. The two gameplay smoke suites (A4) ran out-of-process against the real Mac game window in 2 m 42 s of wall time (21:36:30–21:39:14 MST); the A3 failure smoke launched the real game in 25 s of test time. Timings for the remaining steps: A1 ~1 s, A2a ~1 s, A2b 15 s, A4 build 1.3 s, full unit suite 23 s of test time (21:35:54–21:36:22 MST), E2E-Support 0.85 s, sfxgen tests 5.2 s.

## Branch

- Base: `271383a8`
- HEAD: `a255e3333` (`test: use null-failing Assert.False for nullable telemetry (HPA-734)`)
- Branch: `jack65786656/hpa-734-results-keep-failed-runs-out-of`

Implementation commits (11, oldest first):

1. `ac50b6ffb` fix: keep failed runs out of personal bests (HPA-734)
2. `f10c939eb` test: assert every best breakdown in the fail-after-clear test (HPA-734)
3. `761d6f865` fix: never show NEW RECORD on a failed run (HPA-734)
4. `f4f1c18f6` test: assert every best in the fail-clear-fail-clear sequence (HPA-734)
5. `1412b70de` test: make attempt-3 breakdown consistent with its max combo (HPA-734)
6. `d3530c209` fix: route failed results to Stage failed.ogg + telemetry (HPA-734)
7. `372b1834f` fix: a failed run always gets the Failed plate and cue (HPA-734)
8. `e87d92af1` test: assert record-sound start through telemetry only (HPA-734)
9. `64274ed11` fix: hide the rank icon on never-cleared charts (HPA-734)
10. `028ce7746` test: add an unassisted-failure E2E smoke test (HPA-734)
11. `a255e3333` test: use null-failing Assert.False for nullable telemetry (HPA-734)

## Hygiene

- `git diff main --stat -- DTXMania.Game/Lib/Song/Entities/SongDatabase.cs DTXMania.Game/Lib/Resources/SoundPath.cs` printed nothing: no schema bump, no pack inventory change.
- All 11 commit subjects above are Conventional Commits (`fix:`/`test:`), each 52–72 characters, under the 72-character limit.
- `git status --porcelain` was empty before this manifest was added; the `6a-*.log` files live under the git-ignored `.superpowers/` directory and are not committed.

## Live run (M1–M8)

### Setup

The ticket's journey (M1–M5) ran on one chart and one database in a real game (PR build, macOS, 2026-12-19 21:43–22:00 MST). Scratch root `$S = /tmp/hpa-734-live` (`DTXMANIA_APPDATA_ROOT`); API = direct HTTP JSON-RPC, `POST http://localhost:4693/jsonrpc`, header `X-Api-Key: $K`, methods `getGameState` / `sendInput` (`{"type":2,"data":"<key>"}` press, `3` release) / `takeScreenshot` (helpers committed as `live/api.py` (reads the key from `HPA734_API_KEY` env, never a literal) and `live/burst.py N`). The API key was generated at runtime (`openssl rand -hex 24`) and seeded into `$S/config.db` (`GameApiKey` row); it is never committed — `grep -rc` of the key value over everything copied into this repo: 0 hits. Config seed: `SongRoot.0=$S/Songs`, `SkinPath=Default` (bundled CX Neon), `EnableGameApi=True`, `GameApiPort=4693`, `ScreenWidth/Height=1280x720`, `FullScreen=False`, `VSyncWait=False`, `NoFail` toggled per step, and no `AutoPlay.N` row except M5(a). Launch: `DTXMANIA_APPDATA_ROOT=/tmp/hpa-734-live dotnet run --project DTXMania.Game/DTXMania.Game.Mac.csproj` in the background; only the launched PID was stopped between steps. Chart `live/probe.dtx`: `#TITLE: HPA-734 Probe`, 128 bass-drum 16ths (125 ms apart) over bars 001–008 after an empty bar 000; unattended it misses ~8 notes/s and the 17th miss fails the run ~2 s into the stream. NX skin path for M6–M8 (pending Task 6b-2): `/Users/chanwaichan/workspace/DTXManiaNX/Runtime/System/` (not modified). Committed images are JPEG q90 at native 1280×720 (originals stay in scratch); every original PNG verified: 8-byte PNG signature + trailing `00 00 00 00 IEND` + CRC `AE 42 60 82`.

### Result-PNG → step mapping (game-written `$S/Screenshots/result-*.png`, time order = run order)

| Step | Original PNG | Bytes | Integrity | Corroboration |
| --- | --- | --- | --- | --- |
| M1 | `result-20261219-214943-678.png` | 1,322,919 | OK | DB `LastPlayedAt 2026-12-20 04:49:42 UTC` = 21:49:42 MST; PNG ts 21:49:43.678 |
| M2 | `result-20261219-215703-972.png` | 1,234,429 | OK | `LastPlayedAt 04:57:02 UTC`; PNG ts 21:57:03.972 |
| M3 | `result-20261219-215743-394.png` | 1,322,865 | OK | `LastPlayedAt 04:57:42 UTC`; PNG ts 21:57:43.394 |
| M4 | `result-20261219-215847-526.png` | 1,234,722 | OK | `LastPlayedAt 04:58:46 UTC`; PNG ts 21:58:47.526 |
| M5(a) | `result-20261219-215942-174.png` | 1,260,388 | OK | telemetry ts `2026-12-20T04:59:42Z`; PNG ts 21:59:42.174 |
| M5(b) | none (Esc mid-song) | — | — | telemetry ts `2026-12-20T05:00:14Z`, PNG count still 5 |

Song Select captures (`takeScreenshot`, 1280×720 decoded PNG → committed as q90 JPEG): `m1` 625,246 / `m2` 628,699 / `m3` 631,460 / `m4` 636,132 / `m5a` 636,132 / `m5b` 636,132 bytes; all integrity OK.

### M1 — fresh failure counts but sets no best (NoFail off, `burst.py 4`, let it fail)

Telemetry (`live/m1-telemetry.json`): `stageType: "Result"`, `completionReason: "PlayerFailed"`, `clearFlag: false`, `newRecord: false`, `newRecordSoundStarted: false`, `resultSoundPath: null`, `scoreSaveStatus: "Saved"`, `score: 11718`, `maxCombo: 2`.
Probe row (`live/m1-db.txt`, last SongScores row; header `PlayCount|ClearCount|BestScore|BestPerfect|BestGreat|BestGood|BestPoor|BestMiss|TotalNotes|MaxCombo|FullCombo|HighSkill|BestAchievementRate|LastScore|LastSkillPoint|SongSkill|LastPlayedAt|ProgressBar`): `1|0|0|0|0|0|0|0|0|0|0|0.0|0.0|11718|0.8984375|0.8984375|2026-12-20 04:49:42.333687|3333333211111111000000000000000000000000000000000000000000000000`. Newest history: `1.26/12/19 Failed (E: 0.90) [1.00x, 0 st]`.

| Clause (plan Pass condition) | Verdict |
| --- | --- |
| `completionReason == "PlayerFailed"` | pass |
| `clearFlag == false` | pass |
| `newRecord == false` | pass |
| `resultSoundPath == null` | pass |
| `newRecordSoundStarted == false` | pass |
| DB `PlayCount 1` | pass |
| DB `ClearCount 0` | pass |
| DB every best `0` | pass |
| DB `FullCombo 0` | pass |
| DB `LastScore == telemetry score > 0` (11718) | pass |
| DB `LastPlayedAt` set | pass |
| DB `ProgressBar` non-empty | pass |
| DB history `Failed` | pass |
| Result PNG: no NEW RECORD badge | visual — pending final review |
| Song Select: no rank icon, no achievement %, dimmed Failed lamp, play count 1 | visual — pending final review |

Artifacts: `live/m1-telemetry.json`, `live/m1-db.txt`, `live/m1-result.jpg`, `live/m1-songselect.jpg`.

### M2 — deliberate low clear (NoFail=True, no presses; song ends at 0 points)

Telemetry (`live/m2-telemetry.json`): `stageType: "Result"`, `completionReason: "SongComplete"`, `clearFlag: true`, `newRecord: false`, `newRecordSoundStarted: false`, `resultSoundPath: "Sounds/Stage Clear.ogg"`, `scoreSaveStatus: "Saved"`, `score: 0`, `maxCombo: 0`.
Probe row (`live/m2-db.txt`): `2|1|0|0|0|0|0|128|128|0|0|0.0|0.0|0|0.0|0.0|2026-12-20 04:57:02.663939|3333333211111111000000000000000000000000000000000000000000000000`. Newest history: `2.26/12/19 Cleared (E: 0.00) [1.00x, 0 st]`.

| Clause (plan Pass condition) | Verdict |
| --- | --- |
| `clearFlag == true` | pass |
| `resultSoundPath == "Sounds/Stage Clear.ogg"` | pass |
| `newRecord == false` (0 does not beat 0) | pass |
| DB `PlayCount 2` | pass |
| DB `ClearCount 1` | pass |
| DB `BestScore 0` | pass |
| DB zero-score first clear initialized `BestMiss == TotalNotes == 128` | pass |
| Song Select: rank icon now shows (E, a 0 % clear) | visual — pending final review |

Artifacts: `live/m2-telemetry.json`, `live/m2-db.txt`, `live/m2-result.jpg`, `live/m2-songselect.jpg`.

### M3 — fail again above the saved best; no best changes (NoFail=False, `burst.py 12`, let it fail)

Evidence-counting precondition met: printed `score: 11718` and `maxCombo: 2` both above the M2 bests (0 and 0).
Telemetry (`live/m3-telemetry.json`): `stageType: "Result"`, `completionReason: "PlayerFailed"`, `clearFlag: false`, `newRecord: false`, `newRecordSoundStarted: false`, `resultSoundPath: null`, `scoreSaveStatus: "Saved"`, `score: 11718`, `maxCombo: 2`.
Probe row (`live/m3-db.txt`): `3|1|0|0|0|0|0|128|128|0|0|0.0|0.0|11718|0.8984375|0.8984375|2026-12-20 04:57:42.094639|3333333211111111000000000000000000000000000000000000000000000000`. Newest history: `3.26/12/19 Failed (E: 0.90) [1.00x, 0 st]`.

| Clause (plan Pass condition) | Verdict |
| --- | --- |
| `newRecord == false` | pass |
| `newRecordSoundStarted == false` | pass |
| `resultSoundPath == null` | pass |
| DB every best field unchanged from M2 (BestScore 0, BestPerfect 0, BestGreat 0, BestGood 0, BestPoor 0, BestMiss 128, TotalNotes 128, MaxCombo 0, HighSkill 0.0, BestAchievementRate 0.0) | pass |
| DB `ClearCount 1` unchanged | pass |
| DB `FullCombo 0` unchanged | pass |
| DB `PlayCount` up by one per M3 attempt (3) | pass |
| DB `LastScore` is the M3 score (11718) > `BestScore` (0) | pass |
| DB `ProgressBar` follows the fail rule (identical to M1's fail-capped string; M4's completed run extends it) | pass |
| DB newest history `Failed` | pass |
| Result PNG: no NEW badge | visual — pending final review |
| Song Select: same rank icon as after M2 | visual — pending final review |

Artifacts: `live/m3-telemetry.json`, `live/m3-db.txt`, `live/m3-result.jpg`, `live/m3-songselect.jpg`.

### M4 — later qualifying clear earns a record (NoFail=True, `burst.py 8`, song ends)

Telemetry (`live/m4-telemetry.json`, read after the PNG appeared): `stageType: "Result"`, `completionReason: "SongComplete"`, `clearFlag: true`, `newRecord: true`, `newRecordSoundStarted: true`, `resultSoundPath: "Sounds/Stage Clear.ogg"`, `scoreSaveStatus: "Saved"`, `score: 11718`, `maxCombo: 2`.
Probe row (`live/m4-db.txt`): `4|2|11718|1|0|1|0|126|128|2|0|0.8984375|0.8984375|11718|0.8984375|0.8984375|2026-12-20 04:58:46.200545|3333333211111111111111111111111111111111111111111111111111111111`. Newest history: `4.26/12/19 Cleared (E: 0.90) [1.00x, 0 st]`.

| Clause (plan Pass condition) | Verdict |
| --- | --- |
| `newRecord == true` | pass |
| `newRecordSoundStarted == true` (read after the PNG: telemetry ts 04:58:48.111Z > PNG mtime 21:58:47.5 MST) | pass |
| `resultSoundPath` is a clear cue (`"Sounds/Stage Clear.ogg"`) | pass |
| DB `ClearCount 2` | pass |
| DB `BestScore == this run's score > 0` (11718) | pass |
| DB `MaxCombo` (2), `HighSkill` (0.8984375) and `BestAchievementRate` (0.8984375) from this run | pass |
| DB `PlayCount` up by one (4) | pass |
| Result PNG: NEW RECORD badge | visual — pending final review |

Artifacts: `live/m4-telemetry.json`, `live/m4-db.txt`, `live/m4-result.jpg`, `live/m4-songselect.jpg`.

### M5 — exclusions unchanged (same `$S`; (a) `AutoPlay.5=true`, run finishes; (b) removed, run started, Esc mid-song)

M5(a) telemetry (`live/m5a-telemetry.json`): `stageType: "Result"`, `completionReason: "SongComplete"`, `clearFlag: true`, `newRecord: false`, `newRecordSoundStarted: false`, `resultSoundPath: "Sounds/Excellent.ogg"`, `scoreSaveStatus: "NotStarted"`, `score: 999936`, `maxCombo: 128`. Probe row (`live/m5a-db.txt`; score rows only — history proven unchanged by M5(b)'s capture below): byte-identical to M4's row.
M5(b) telemetry (`live/m5b-telemetry.json`): `stageType: "SongSelect"`, `completionReason: null` (no Result stage). Probe row and all 4 history lines (`live/m5b-db.txt`) byte-identical to M4's.

| Clause (plan Pass condition) | Verdict |
| --- | --- |
| (a) reaches its own end state from step 6 (`stageType == "Result"`, `scoreSaveStatus == "NotStarted"`, one new result PNG) | pass |
| (a) `PlayCount` and every other column unchanged from M4 | pass |
| (b) reaches its own end state from step 6 (`stageType == "SongSelect"` straight from Performance, no Result stage, no new PNG) | pass |
| (b) `PlayCount` and every other column unchanged from M4 (row and history identical to M4's) | pass |
| Result PNGs / Song Select captures (visual) | visual — pending final review |

Artifacts: `live/m5a-telemetry.json`, `live/m5a-db.txt`, `live/m5a-result.jpg`, `live/m5a-songselect.jpg`, `live/m5b-telemetry.json`, `live/m5b-db.txt`, `live/m5b-songselect.jpg`.

### M6 / M7 / M8 — skin comparison (baseline `main`, PR-on-NX, paired visual compare)

pending (Task 6b-2).
