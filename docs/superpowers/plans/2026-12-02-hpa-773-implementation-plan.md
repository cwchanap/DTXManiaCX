# HPA-773 — Implementation plan: live Tab BPM and measure

**Scope:** [Linear HPA-773](https://linear.app/cwchanap/issue/HPA-773/tab-mode-show-current-bpm-and-measure-during-gameplay) | [Design specification](../../proposals/2026-12-02-hpa-773-design.md)

**Delivery:** Implement and verify on this existing draft PR branch. One PR, estimated 2–3 engineer days including verification. Read AGENTS.md and the design first. The repo now targets .NET 10 with one shared unit-test project, not the old Mac test csproj in the Linear description. Do not implement HPA-724, generate assets, or redesign adjacent components.

## 1. Compile-time timing query and pure playback projection (0.5 day)

- [ ] Extend `DTXMania.Test/Song/ChartTimingMapTests.cs` first: test a time query before the first anchor, exactly at tick zero/tempo change/bar start, immediately before and after changes, carried-forward measure lengths, reverse-order calls, unbuilt/invalidated map, and NaN/infinity. Preserve the existing positional timing tests.
- [ ] In `DTXMania.Game/Lib/Song/Components/ChartTimingMap.cs`, add a read-only internal time lookup, e.g. `TryGetTimingAtTimeMs(double timeMs, out int bar, out double bpm)`. Binary-search the existing sorted anchors for the rightmost anchor with TimeMs <= max(0,timeMs). Return false for no anchors or non-finite input. Do not recompute timing or scan notes.
- [ ] Add GPU-free `TabPlaybackInfo` in `DTXMania.Game/Lib/Stage/Performance/`, carrying chart BPM, effective BPM, current measure, total measures and frozen speed (default unavailable). Use a small immutable value type and `Resolve(ParsedChart?, double logicalTimeMs, int playSpeedPercent)`. Require at least two compiled boundaries and valid timing; use the terminal line's exact time and a value strictly less than it for end clamping (e.g. Math.BitDecrement). Check bounds and positive finite tempo, reject invalid data without exceptions. Count real measures from the boundaries, not DurationMs. Guard effective BPM against non-finite values. Use unity for invalid speed; do not change run config.
- [ ] Add `DTXMania.Test/Stage/Performance/TabPlaybackInfoTests.cs`: assert first/last measure, empty/count-in bars, shortened/lengthened/carried bars, tick-zero and mid-bar tempo changes, exact boundaries, terminal tick-zero tempo ignored, ring-out, no chart/empty/invalidated map, non-finite time, replay/backward lookup, decimal BPM, and 75/100/150% speed. Cover imported chart numbering with a deterministic existing MusicXML/Guitar Pro fixture or converter test; no new external downloads.
- [ ] Run focused tests. Do not alter DTX parsing or existing tempo/measure generation.

### Deterministic timing oracle

Use a DTX chart with base 120 BPM; channel 08 changes to 240 BPM at bar 0/tick 96 (for example `#BPM01: 240`, `#00008: 0001`). Bar 1 length multiplier 0.75, bar 2 explicitly restores 1.0; populate notes through bar 5 or later to provide ample capture windows. Test exact boundaries with controlled times:

| Logical time | Active chart BPM | Measure | Effective BPM @75% |
| --- | ---: | ---: | ---: |
| 0 | 120 | 1 | 90 |
| just before 1000 ms | 120 | 1 | 90 |
| 1000 ms | 240 | 1 | 180 |
| 1500 ms | 240 | 2 | 180 |
| 2250 ms | 240 | 3 | 180 |
| 3250 ms | 240 | 4 | 180 |

Assert total from the fixture's explicit occupied bars, excluding the terminal sentinel. In a pure test with a tempo event at the terminal sentinel, verify that event is not reflected in the held final measure. Run at 100% and 75% (logical-time transitions identical; wall-clock duration differs). Use exact unit boundaries; real game polling samples interior windows, not timing-sensitive equality at a frame boundary.

## 2. Integrate the existing publication and render path (0.75 day)

- [ ] Extend `PerformanceFrameState.cs` with one immutable Tab playback-info value (internal property is sufficient; preserve default construction and existing public behavior). In `PerformanceStage.PublishTelemetry` project it from the same `rawMs` that feeds `GameplayRules.BuildFrameState` and the frozen `_playbackModifiers.PlaySpeedPercent`. Only when current effective playfield is Tab and the chart has been bound; not from an incoming, still-preparing chart. Pass the same frame to existing HUD/telemetry paths; do not read the clock again or modify gameplay rules, DrawHud signatures, or playback semantics.
- [ ] In the same activation, retain the last valid new display value if completion resets the clock before the instant Result transition. Do not carry the old value into a loading or retired activation, a replay, a changed chart, or Lanes. Leave existing score/progress/CurrentSongTimeMs behavior unchanged. Test using the existing stage lifecycle and deterministic/headless seams, not production-only test modes.
- [ ] Extend `GameTelemetrySnapshot.cs` and `PerformanceStage.PopulateTelemetry` with nullable chartBpm, effectiveBpm, currentMeasure and totalMeasures; project from the already published frame, no new API endpoint. Use existing JSON serialization/state path. Extend `DTXMania.Automation/Telemetry/GameStateSnapshot.cs` with nullable accessors if required for test assertions. Confirm `game_get_state` exposes these values, null or omitted outside valid Tab runs; do not use zero as a valid measure.
- [ ] Extend `PerformanceStageDeterministicTests` for publication using frozen speed and raw (not judgement-compensated) chart time, initial countdown, paused clock, resume, backward/new-run reset, retired activation, missing chart/timer, completion and effective Lanes fallback. Where there is no player pause/seek UI, exercise the existing deterministic clock seam rather than adding a control. Pin existing telemetry, playfield calls, and score/judgement behavior. Add telemetry serialization/accessor coverage in the existing tests as needed.
- [ ] Extend `PerformanceUILayout.TabHud` with panel bounds and text anchors (x=860–1264, y=96–196 proposed); cover containment, no overlap with header/hit-feedback/life/strip/progress/stats, and bounded text in `DTXMania.Test/UI/PerformanceUILayoutTests.cs`. Keep all existing region positions and the 1280×720 virtual canvas.
- [ ] Add the compact draw routine to `TabHudDisplay.Draw` using existing DrawPanel/DrawText/DrawCaption helpers and available fonts/palette/depth. Format the primary BPM and current/total measure, plus a small Chart BPM/speed line only when speed differs from 100%. Format invariantly with up to three decimals, omit trailing zeros; unavailable values are --. Cache strings and widths when displayed values change; avoid per-frame fonts, textures, repeated allocations/measurements on steady values and renderer-side timing logic. Bound text to its region; no font/asset acquisition or readiness dependency. Do not modify `TabPlayfield` unless a tiny integration adjustment is actually required.
- [ ] Extend `TabHudFeedbackTests` or the existing headless Tab HUD draw tests for formatted output (including decimal BPM, large values and unavailable), optional speed line, caching, current draw behavior and resource readiness/fallback. Assert no Tab panel when effective Lanes. Run focused tests and check no unintended edits outside the scope.

## 3. Real gameplay regression and acceptance (0.75–1 day)

- [ ] Add or extend a fixture option in `DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs` for the deterministic multi-tempo chart (isolated temp config.db, existing Default skin, NoFail, AutoPlay, fixed speed, no external media required). Do not change unrelated smoke fixtures. Ensure notes throughout capture windows, especially after tempo changes; allow sufficient trailing bars for screenshots. Reuse `GameplayAutoPlaySmokeTests` navigation, polling, screenshot and artifact paths and existing GameProcessDriver; don't build a new harness.
- [ ] In the graphical E2E harness, assert ready/effective Tab mode and poll state over the existing JSON-RPC API for 100% and 75% runs. Verify chart/effective BPM and current/total measures in sampled logical-time windows before/after tempo change and subsequent bar boundaries, final real measure during ring-out (where sampleable), Result with cleared run and expected judgement totals. Unit tests own exact boundary and sentinel checks. Verify fresh chart/replay resets and Lanes gameplay has no Tab fields/panel. Check non-default pitch/scroll changes do not affect the projection (unit tests or existing controls). Use bounded Eventually polling and failure artifacts, not sleeps or exact real-time equality.
- [ ] **MCP end-to-end acceptance:** launch the actual built game on one graphical supported desktop platform and connect the existing MCP server (`DTXMANIA_API_URL`, `DTXMANIA_API_KEY`). Navigate from Title through SongSelect to Performance using `game_send_key` / `game_click` where appropriate; use `game_get_state` for settled/effective stage, readiness, speed, logical time, new values and Result. Record state evidence for the 100% and 75% fixtures, before/after tempo and after variable-length bar transitions, plus replay/new chart and a Lanes run. Confirm same rendered values and normal score/judgements. Automated JSON-RPC E2E tests are complementary, not a substitute for the MCP acceptance pass. Do not claim MCP verification if the game or server cannot launch.
- [ ] **Screenshot visual acceptance:** no mockup attached to this ticket; capture baseline main and new gameplay screenshots at 1280×720 (bundled Default/CX Neon skin), including early/changed tempo, measure changes and non-100% subline; capture one scaled/fullscreen window too. Use the real game API screenshot or existing artifact writer during MCP-confirmed active gameplay; confirm state before/after capture belongs to the same expected tempo/measure window. Compare to the existing Tab HUD layout and proposed panel placement. No overlaps/clipping, stable alignment, consistent skin treatment and legible values with long title, hit feedback, notes, life and progress; include BGA when available. Lanes screenshot shows no new panel. Do not require separate custom/NX skin or platform-specific acceptance. Use the agent to perform the visual comparison and record findings, not a human approval step. Attach representative screenshots/state traces and results to PR or CI artifacts, not committed binary verification files.
- [ ] Run applicable build, tests, formatter and CI regression checks. On macOS (or choose Windows equivalents on the supported test machine):

  ```sh
  dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj
  dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ChartTimingMapTests|FullyQualifiedName~TabPlaybackInfoTests|FullyQualifiedName~PerformanceStageDeterministicTests|FullyQualifiedName~TabHudFeedbackTests|FullyQualifiedName~PerformanceUILayoutTests"
  dotnet test DTXMania.Test/DTXMania.Test.csproj
  dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj
  dotnet build MCP/MCP.csproj
  dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true
  DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E"
  ```

  Use repository `justfile`/CI guidance for formatter and platform flags; do not run graphics-dependent xUnit tests on unsupported headless hosts. One successful graphical platform is sufficient; do not add mandatory duplicate native acceptance. Existing CI jobs still run as configured.

## Definition of done

All scoped behavior and acceptance in the design spec is demonstrated by automated tests, real MCP gameplay and agent screenshot comparison. No layout regression or timing/score/audio behavior changes, no extra asset/config requirements, no compatibility shim, no new clock. Keep this PR as the sole implementation PR and link evidence in the PR description. Report any failed or skipped verification explicitly; if a graphical runner/MCP is unavailable, the acceptance remains incomplete. This document is planning only; none of these tests or screenshot checks are claimed as run.
