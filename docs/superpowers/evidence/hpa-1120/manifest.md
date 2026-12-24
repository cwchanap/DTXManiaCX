# HPA-1120 — verification evidence (Config menu: change values with pads or keyboard)

All checks below ran on macOS from the repository root on this branch. Every row was re-run after the final-review fix wave and the telemetry micro-fix, so all logs and artifacts were produced at HEAD `085106cd` with the final code. Display requirement: with VSync on, the macOS DesktopGL swap blocks until a vblank arrives, so the VSync steps need the display awake; unattended runs used `caffeinate -d -u`.

Gate logs were produced by the Task 6 gates and the Task 5/6 acceptance commands; the A3–A6 interactive checks ran against a sandboxed game launched by `E2EFixtureBuilder` (scratch app-data root, bundled CX Neon skin, keyboard-only input via JSON-RPC), one game process for the whole pass. Complete output for every row is kept in `live/`.

| Check | Command | Result summary | Log |
| --- | --- | --- | --- |
| A1 | `caffeinate -d -u -t 1800 env DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~ConfigPadEditSmokeTests" -p:EnableWindowsTargeting=true` | `Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 8 s - DTXMania.E2E.dll (net10.0)` — pads: raise with HT, lower with LT, end with CY, saved value right; LC while editing stays in the list | `live/a1-config-pads-e2e.log` |
| A2 | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ConfigStageLogicTests"` | `Passed!  - Failed:     0, Passed:   233, Skipped:     0, Total:   233, Duration: 507 ms - DTXMania.Test.dll (net10.0)` — keyboard Enter/Up/Down/Esc same as CY/HT/LT/LC; Left/Right still work | `live/a2-config-stage-unit.log` |
| A3 | Live game, seeded `Input Adjust` at `0 ms`: `Enter` (menu → items) → `Down` ×3 → `Enter` → `Down` ×12, `game_get_state` after each key | Observed telemetry sequence: `Enter` → `configValueEditing == true`; `Down` ×12 → values `-1 ms` … `-12 ms`, each verified after its key (final editing value `-12 ms`); `Escape` → `configValueEditing == false` and item stays `Input Adjust` | `live/a3-keyboard-log.json` |
| A4 | `game_screenshot` while editing, and again after `Escape` | [a4-editing.png](https://github.com/cwchanap/DTXManiaCX/blob/213f5405577e46c96178b9fd17a032545cbecdb6/docs/superpowers/evidence/hpa-1120/a4-editing.png) (224,184 bytes, captured while editing at `-12 ms`), [a4-normal.png](https://github.com/cwchanap/DTXManiaCX/blob/213f5405577e46c96178b9fd17a032545cbecdb6/docs/superpowers/evidence/hpa-1120/a4-normal.png) (224,658 bytes, item focus on `Input Adjust`), reference `mockup-reference.png`; visual comparison: PASS by two independent final reviewers — differences from the mockup are the spec-required 8/6 px padding, square 2 px frame, 8 px triangles and no glow | [a4-editing.png](https://github.com/cwchanap/DTXManiaCX/blob/213f5405577e46c96178b9fd17a032545cbecdb6/docs/superpowers/evidence/hpa-1120/a4-editing.png), [a4-normal.png](https://github.com/cwchanap/DTXManiaCX/blob/213f5405577e46c96178b9fd17a032545cbecdb6/docs/superpowers/evidence/hpa-1120/a4-normal.png) (reference `mockup-reference.png`) |
| A5 | Window probe + `game_get_state` at settled Title: baseline `(W0,H0) = 1280x748`, then Fullscreen ON → leave Config → probe, Fullscreen OFF → leave Config → probe; no restart in between | ON: largest game window bounds `0,0 1280x800` == containing `NSScreen` frame `0,0 1280x800`, `displayFullscreen == true`; OFF: bounds `116,103 1280x748` == baseline ±1 pt, `displayFullscreen == false`; `objective pass: true` for ON and OFF | `live/a5-probe-baseline.txt`, `live/a5-probe-fs-on.txt`, `live/a5-probe-fs-off.txt`, `live/a5-state-fs-on.json`, `live/a5-state-fs-off.json`, `live/objective-results.json` |
| A6 | Screen Resolution 1920x1080 + VSync Wait ON, apply on leaving, then restore | **BLOCKED BY DISPLAY — not run**; VSync-on-exit is proven live by A1; the apply path is proven by A5 and unit tests | — (see `## Notes`) |
| A7 build | `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` | `Build succeeded.` / `    2 Warning(s)` / `    0 Error(s)` — both warnings pre-existing (see `## Notes`) | `live/a7-build.log` |
| A7 unit (full) | `ALSOFT_DRIVERS=null dotnet test DTXMania.Test/DTXMania.Test.csproj` | `Passed!  - Failed:     0, Passed: 11098, Skipped:    63, Total: 11161, Duration: 27 s - DTXMania.Test.dll (net10.0)` — the 63 skips are the opt-in graphics-device tests (`DTXMANIACX_ENABLE_GRAPHICS_TESTS` unset, expected on macOS) | `live/a7-unit.log` |
| A7 Automation | `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj` | `Passed!  - Failed:     0, Passed:    75, Skipped:     0, Total:    75, Duration: 15 s - DTXMania.Automation.Tests.dll (net10.0)` | `live/a7-automation.log` |
| A7 E2E-Support | `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true` | `Passed!  - Failed:     0, Passed:    92, Skipped:     0, Total:    92, Duration: 834 ms - DTXMania.E2E.dll (net10.0)` | `live/a7-e2e-support.log` |

## Notes

- **A6 display block:** the baseline scale factor was `s = 1` (`W0 = 1280`), so a 1920x1080 window was required, but the screen frame was only `0,0 1512x982` pt — `1920 > 1512` does not fit. Per the plan, the check is reported as blocked by the display, not passed; no config change was made, so nothing needed restoring. A1 proves the VSync-on exit path live (the pad smoke runs with `VSyncWait` toggled and the display kept awake), and A5 plus the `ConfigStageLogicTests` unit tests prove the apply-on-leaving path.
- **Windows CI dependency:** the Windows `Category=E2E` CI job runs the same `ConfigPadEditSmokeTests` as A1 (the E2E project targets `net10.0-windows7.0`); this was not verified locally on macOS.
- **Pre-existing build warnings (2):** `SongSelectionTab.cs(22,24): warning CS8524` (switch expression not exhaustive over an unnamed enum value) and `SongSelectionStage.cs(1088,30): warning CS0168` (`reconciliationFailure` declared but never used). Neither is touched by this branch.
- The latest `pmset` display event before A1 shows the display awake during the run: see `live/display-log.txt`.

## Branch

- Base: `1355a4c6`
- HEAD: `085106cd` (`fix: publish Config telemetry on every active update path (HPA-1120)`) — the commit before this evidence commit
- Branch: `jack65786656/hpa-1120-config-menu-change-values-with-tom`

Docs commits (design spec/implementation plan, oldest first): `22d5b6e0d`, `58390f64c`, `4383070ac`.

Implementation/test commits (20, oldest first, `git log --oneline --reverse 4383070a..HEAD`):

1. `95c653cbb` feat: add NX-style value edit mode input to ConfigStage (HPA-1120)
2. `64d414cca` test: fix ConfigStage edit-mode tests per review round 1 (HPA-1120)
3. `d9a5bb1b6` test: make FadeOut late-Enter teeth observable (HPA-1120)
4. `8fdaa5768` test: focus item between FadeOut Enter presses (HPA-1120)
5. `566c8555b` feat: draw ConfigStage value-edit frame and footer hint (HPA-1120)
6. `7e54e6d2c` fix: derive edit-arrow bounds from the edit box in ArrowRowRects (HPA-1120)
7. `25dc6d5c9` feat: apply screen settings on leaving Config (HPA-1120)
8. `af9fe57dc` test: add teeth to Config exit apply tests (HPA-1120)
9. `ae0399714` test: isolate fade test LoadConfig from real app-data (HPA-1120)
10. `190bf4e9a` feat: expose Config selection and live display telemetry (HPA-1120)
11. `b4add3c91` test: add Config pad-edit E2E smoke test (HPA-1120)
12. `019579b45` test: note display-awake requirement in Config pad E2E (HPA-1120)
13. `31941fd03` test: write failure artifacts for Config pad E2E persistence checks (HPA-1120)
14. `9584797fe` test: keep cleanup failures from masking Config pad E2E failures (HPA-1120)
15. `c477f2b61` test: record suppressed Config pad E2E cleanup failures as artifacts (HPA-1120)
16. `307329db7` fix: keep Config edit box and arrows inside the cursor (HPA-1120)
17. `e8473ea47` fix: publish Config telemetry from the update thread (HPA-1120)
18. `333063887` test: tighten Config edit-mode test assertions (HPA-1120)
19. `43a2291cb` test: harden Config pad E2E waits and failure artifacts (HPA-1120)
20. `085106cd1` fix: publish Config telemetry on every active update path (HPA-1120)
