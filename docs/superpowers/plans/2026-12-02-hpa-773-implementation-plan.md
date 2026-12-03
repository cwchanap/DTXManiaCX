# HPA-773 — Implementation plan: live Tab BPM and measure

**Scope:** [Linear HPA-773](https://linear.app/cwchanap/issue/HPA-773/tab-mode-show-current-bpm-and-measure-during-gameplay) | [Design specification](../../proposals/2026-12-02-hpa-773-design.md) | [Review](https://github.com/cwchanap/DTXManiaCX/pull/260#pullrequestreview-6164314656)

**Delivery:** Continue on this same draft branch (one PR, estimated 1–1.5 engineer days). Read AGENTS.md and the design first. Current main uses .NET 10 and the shared unit-test project. No HPA-724, art, new controls, compatibility shims, or unrelated timing refactor.

## 1. Compiled timing lookup and pure projection (0.25–0.5 day)

- [ ] Extend `DTXMania.Test/Song/ChartTimingMapTests.cs` first: exact tick-zero/tempo/bar boundaries, immediately before/after changes, variable/carried-forward lengths, empty bars, reverse-order calls, negative/non-finite time, unbuilt/invalidated map, no playable bars (Rebuild through bar 0), terminal-bar tempo at tick zero and later. Preserve existing inclusive positional timing tests.
- [ ] Add `ChartTimingMap.TryGetPositionAtTimeMs(double timeMs, out int bar, out double bpm, out int totalBars)` in `DTXMania.Game/Lib/Song/Components/ChartTimingMap.cs`. For this playable-position query, totalBars = `_throughBar` (FinalizeChart builds through highest occupied bar + 1). Reject non-finite time, empty/unbuilt maps and `_throughBar <= 0`. Binary-search the rightmost anchor with both `Bar < _throughBar` and `TimeMs <= Math.Max(0,timeMs)`; the terminal bar is excluded even for arbitrarily late finite time. No MeasureLines dependency, epsilon, new table or per-frame scan. Keep the existing positional lookup unchanged.
- [ ] Add internal `readonly record struct ChartPosition` in `DTXMania.Game/Lib/Stage/Performance/` with ChartBpm, EffectiveBpm, Measure (bar + 1), TotalMeasures and frozen PlaySpeedPercent. Static `ChartPosition? Resolve(ParsedChart? chart, double logicalTimeMs, int playSpeedPercent)` calls the map query and multiplies BPM by (speed / 100.0). Null for unavailable; trust the stage's already SnapAndClamp'ed speed, but reject a non-finite effective BPM product (finite input can overflow; JSON must remain serializable). Keep speed explicitly in the value for the HUD's existing formatter, not a BPM ratio or an additional telemetry field.
- [ ] Add `DTXMania.Test/Stage/Performance/ChartPositionTests.cs` for one-based numbering, empty count-in, final held measure, no chart/map, fractional BPM and 75/100/150% projection; one overflow regression for the finite-product check. Reuse the map tests for exact boundaries. Do not add tests of pitch/scroll arguments that do not exist, a separate imported-tab fixture or invalid-speed fallback. Run focused tests.

### Pure timing oracle (not the E2E chart)

Base 120 BPM, `#BPM01: 240`, `#00008: 0001` at bar 0 tick 96, `#00102: 0.75`, `#00202: 1.0`; occupied bars through bar 5. The 6 real measures exclude terminal bar 6.

| Logical time | Chart BPM | Measure | Effective BPM at 75% |
| --- | ---: | ---: | ---: |
| 0 | 120 | 1 | 90 |
| just before 1000 ms | 120 | 1 | 90 |
| 1000 ms | 240 | 1 | 180 |
| 1500 ms | 240 | 2 | 180 |
| 2250 ms | 240 | 3 | 180 |
| 3250 ms | 240 | 4 | 180 |

Assert last real tempo remains active at/after the terminal, including when tempo changes exist inside the terminal bar. Use exact unit-test boundaries, not real-time equality in graphical tests.

## 2. Frame publication, telemetry and HUD (0.5 day)

- [ ] Add internal nullable `ChartPosition? Position { get; init; }` to `PerformanceFrameState.cs`. In `PerformanceStage.PublishTelemetry`, build the existing rules frame and use a struct `with` expression to set Position when `chartManager != null` from `_parsedChart`, the existing `rawMs` and frozen `_playbackModifiers.PlaySpeedPercent`. No playfield-mode gate, no stage cache, second clock read or gameplay rules change. Preserve current activation/Volatile publication, elapsed/progress/Stop behavior, DrawHud signatures and default frame construction.
- [ ] Add nullable chartBpm, effectiveBpm, currentMeasure, totalMeasures to `GameTelemetrySnapshot.cs` and map them from the published frame in `PerformanceStage.PopulateTelemetry`. Same values in both playfields, null or omitted when position absent. Keep existing clock-readability semantics and API endpoints; add nullable accessors in `DTXMania.Automation/Telemetry/GameStateSnapshot.cs` using the existing helpers.
- [ ] In `PerformanceStageDeterministicTests`, cover bound frame projection from raw time/frozen speed (including a Lanes case; no mode-gated publication) and unavailable frame before chart bind. Check the four telemetry values match that frame. Reuse existing stage lifecycle, clock, fallback and scoring tests instead of duplicating them. No retained terminal state or new pause/seek test modes.
- [ ] In `PerformanceUILayout.TabHud`, define panel x/width using ScorePanelLeft and HeaderRight, y=96–196, and text anchors. Add a containment/non-overlap check in `PerformanceUILayoutTests`. Do not move existing regions.
- [ ] In `TabHudDisplay.Draw`, add a small panel routine using existing draw helpers, fonts, palette and depth. Primary BPM invariant `0.###`, current/total measure and null `--`; only if speed != 100 show `Chart 120 | 0.75x` with `PlaySpeedRange.Format(position.PlaySpeedPercent)`. Reserve fixed subline space. Cache strings/widths when position changes, fit values to their region, no new asset acquisition or readiness dependency. Existing TabPlayfield is already the sole caller; Lanes never draws the panel.
- [ ] Add focused headless HUD tests for formatted numbers, null, optional speed subline, text containment and steady-value caching where the existing seam supports it. Run focused tests; no new renderer abstraction.

## 3. Extend one existing E2E and perform one MCP acceptance pass (0.25–0.5 day)

- [ ] Add an opt-in tempo-tail option in `DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs` / BuildChart and enable it only in `GameplayTabAutoPlay_ShouldJudgeEveryNoteInEffectiveTabModeAndComplete`. Keep original bars 0–1, including bar-1 video retrigger at 2000ms. Use `#BPM01: 240`, `#00208: 0001` (mid-bar 2), `#00302: 0.75`, `#00402: 1.0`. Preserve drum pattern and video triggers. Increase the existing drumNoteTailBars only as needed to keep unjudged notes and generous screenshot headroom at the faster BPM; derive expected total from the explicit fixture bar count (2 + drumNoteTailBars, no extra bars for this case).
- [ ] Extend that existing Tab test, not a new graphical test or launch. In settled, ready, effective Tab gameplay assert actual position fields against fixture facts at unity speed: base tempo 120 in bar 1 or 2, at logical 4000–5000ms bar 2 (measure 3) still 120, from 5000–5500ms measure 3 at 240, from 5500–6250ms measure 4 at 240, from 6250–7250ms measure 5 at 240. Sample a base window before 5000 and a sufficiently wide post-change window (e.g. >=6250 while notes remain), assert the expected measure using the sample's own time and known tail bar starts; the pure tests pin narrow/exact boundaries. Use the existing bounded Eventually polling, not sleeps. Assert all four fields, total, effective mode, normal cleared Result and expected judgement totals. Existing 75% speed-bucket and Lanes tests stay unchanged.
- [ ] Reuse the existing guarded `07-tab-performance.png` capture, raising its minimum time for this tempo-tail fixture to after the change/short bar (at least 6250ms) without weakening settled-mode/skin/AutoPlay/BGA/unjudged-note guards or redefining the bar-1 retrigger constant. Save corresponding state evidence; inspect the rendered BPM and measure against its capture window (if a measure boundary crosses the screenshot round-trip, allow only values supported by the bracketing states or recapture within a stable interval). Keep screenshot headroom and existing artifact names. No extra baseline-main, scaled-window, duplicate skin, 75%, replay or Lanes runs.
- [ ] **MCP E2E acceptance:** one real-game run on a supported graphical desktop platform using the same fixture and MCP server (`DTXMANIA_API_URL`, `DTXMANIA_API_KEY`). Use `game_send_key` to navigate Title → SongSelect → Performance and `game_get_state` to confirm effective Tab, base and changed tempo and later measure, and normal completion. One pass, not a repeated verification matrix. CI continues to use its JSON-RPC harness. If game/MCP is unavailable, explicitly mark acceptance incomplete rather than substituting unit tests.
- [ ] **Visual acceptance:** HPA-773 has no attached mockup. Agent checks the real E2E screenshot against the specified panel layout and existing CX Neon HUD: readable BPM/measure, no overlap/clipping, existing header/score/combo/feedback/life/notation/progress/stats legible, staff and BGA visible. Verify non-unity subline through focused headless formatting/layout tests. Link state and screenshot artifacts in PR, not git. No human approval gate or second native platform run.

### Regression commands

Run focused then full shared unit tests, applicable formatter, build and relevant existing E2E. Example on macOS (use matching Windows game project/platform flags if chosen):

```sh
dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj
dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ChartTimingMapTests|FullyQualifiedName~ChartPositionTests|FullyQualifiedName~PerformanceStageDeterministicTests|FullyQualifiedName~TabHudFeedbackTests|FullyQualifiedName~PerformanceUILayoutTests"
dotnet test DTXMania.Test/DTXMania.Test.csproj
dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj
dotnet build MCP/MCP.csproj
DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~GameplayTabAutoPlay_ShouldJudgeEveryNoteInEffectiveTabModeAndComplete"
```

Use AGENTS.md/justfile/CI guidance for platform-specific build flags and formatting. Existing CI runs its normal suites, including E2E-Support; no duplicated local full graphical matrix is needed. Do not enable unsupported graphics-device xUnit tests. Record any failed/skipped checks.

## Definition of done

Single PR implements the design and passes focused/full applicable unit regression, extended existing E2E, one MCP gameplay acceptance pass and agent visual screenshot check. No gameplay timing, scoring, assets, config, Lanes rendering or clock changes. Telemetry is mode-neutral, derived from the same immutable frame and nullable when unavailable. This is a planning document, not evidence of execution.
