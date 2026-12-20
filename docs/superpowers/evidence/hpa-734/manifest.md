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

Populated by the live-run step.
