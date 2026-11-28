# HPA-804 — Implementation plan (one PR, <=3 engineer days)

**Design:** [one runtime InputManager](../../proposals/2026-11-28-hpa-804-design.md)  
**Linear:** https://linear.app/cwchanap/issue/HPA-804/input-collapse-the-input-stack-into-one-inputmanager  
**Branch:** `plan/hpa-804-unified-input-manager`; implement on this same draft PR.  
**Baseline:** `1bd649ff4088f8789331e1a77fc08d899584456f` (2026-11-28). Recheck main before implementation.  
**Status:** planning only; all checkboxes below are pending.

## Agent contract

Read the linked design, AGENTS.md/CLAUDE.md and MCP/README.md. Maintain player/API behavior and SQLite binding persistence. Keep InputRouter and source/backend helpers; remove three-layer manager indirection and duplicated hardware snapshots, not the useful device-specific code. No new assets, settings, compatibility wrappers, framework, broad nullable sweep or external Game API changes. Keep changes in one PR with incremental compiling commits where practical; perform the mechanical consumer/type/test cutover atomically if required.

| Phase | Estimate |
| --- | ---: |
| 0. Characterization and baseline screenshots | 0.45 day |
| 1. Unified frame owner and input contracts | 0.85 day |
| 2. Consumer/ownership migration and removal | 0.85 day |
| 3. Regression tests, MCP evidence, docs | 0.85 day |
| Total | 3.00 days |

If a concrete unexpected dependency exceeds this budget, report the blocker and affected contract in this PR instead of silently broadening scope, waiving acceptance, or opening extra PRs.

## 0. Characterize before changing ownership

- [ ] Inventory production, test and live documentation references to InputManagerCompat, IInputManagerCompat, ModularInputManager, .ModularInputManager, InputRouter, new InputManager, CreateConfiguredInputManager, IsKeyTriggered, ConsumePressedButtons, InjectedKeyboardState, ClearPendingCommands, ResetKeyRepeatStates and the input update/dispose sites. Check actual callers; distinguish live docs from historical proposals.
- [ ] Run current input/config/API/judgement tests and capture current behavior on a graphical supported platform via MCP. Use isolated app-data and deterministic bundled/fixture chart; capture Config system-key panel, Drum Mapping, Song Select (including search), transition if practical, stable gameplay/HUD and Result. Keep evidence outside git; record baseline SHA, resolution (1280x720 virtual layout), skin, chart/settings and stable screenshot checkpoints.
- [ ] Pin the existing command contracts with focused tests: physical press/release/held/repeat flags and timing, multiple commands mapped to keys as allowed today, suppression-until-release; physical key held plus injected press, same-update injection press+release, rapid repeated injections, consumed vs nonconsumed capture views, distinct raw-key held edges vs overlay short taps, Escape/Back behavior, physical-only command-down and pad provenance. Cover injection rejection, clamping, lane delivery order and existing release guards. Use a small deterministic keyboard-state seam and test MIDI backend, not real hardware or wall-clock sleeps.
- [ ] Characterize SongTransition entry (held Activate, queued navigation, fresh physical Back/Activate, injected/pad commands ignored, automatic transition/debounce) and exit, and SongSelection modal-close suppression. Preserve existing intended behavior. Do not assume forwarding the shared FIFO is automatically equivalent.

## 1. Consolidate the input owner

Primary files: `Lib/Input/{InputManager,IInputManager,KeyboardInputSource,InputRouter,InjectedKeyboardState}.cs`, existing MIDI classes as needed, and `DTXMania.Test/Input/`.

- [ ] Move actual source/router lifecycle, binding map, MIDI status and periodic refresh, injection and capture from ModularInputManager and pad/system command forwarding from InputManagerCompat into InputManager. Keep the existing command queue/repeat logic and public behavior. One manager, one InputRouter, one registered keyboard source and one MIDI source. Expose only operations needed by callers through IInputManager; use existing KeyBindings model and snapshot/clone APIs. Keep private router and fake-source test seams internal rather than exposing a new concrete manager.
- [ ] Establish a single physical current/previous snapshot per input frame and share it with KeyboardInputSource and physical repeat/edge queries. A source capture plus cached dispatch or equivalent is fine; no independent second hardware poll, no legacy current/previous int-key dictionaries copied each frame. Preserve existing initialization semantics and injected-before-source lane event ordering. Keep raw merged held-edge queries separate from per-injection events and UI overlay.
- [ ] Keep thread-safe injection FIFO and simulated MIDI injection through the existing backend (no direct judgement bypass). Drain on update thread; use the shared hardware sample to dedupe navigation for an injected key physically held. Retain one command per accepted injection press, correct per-frame command flags, pad-specific provenance, consuming capture and read-only injected-held/pressed views. Preserve hardware repeat delay/acceleration and no artificial repeats from injected holds.
- [ ] Preserve clear/reset distinction and source lifecycle: pending commands, injected key/button state and simulated MIDI pending/accepted state clear through existing hooks; reset suppresses physically held repeats until release. Keep device scan cadence, availability/count/names and velocity filter; preserve disposal once and source-registration initialization failure behavior. Config change event subscriptions live once, reload without writing back.
- [ ] Move/rename behavior tests from InputManagerCompatTests, InputManagerCompatLiveApplyTests, InputManagerCompatSimulatedMidiEnvTests, ModularInputManagerTests and ModularInputManagerInjectionTests into the unified manager test surface, keeping meaningful existing assertions. Replace old delegation/field-shape assertions with behavioral tests; don't discard coverage merely because a class disappeared. InputManagerStateTests, InputManagerScrollSpeedKeysTests, InjectedKeyboardStateTests, KeyBindingsTests, InputRouterTests and MIDI tests remain relevant. Keep deterministic internal seams only where needed; do not use reflection into the old private dictionaries.

## 2. Migrate ownership and consumers; delete obsolete types

- [ ] BaseGame creates one InputManager with configured bindings, owns update before stage processing, pad resolver and disposal; IStageGame and IGameContext expose IInputManager. Preserve startup ordering, Game API null handling, telemetry, JSON-RPC request shape and response values. In GameApiImplementation, use direct injection and MIDI status rather than a nested manager. Keep MCP and recorder contract unchanged.
- [ ] Change ConfigManager system mapping load/save helpers to the interface or existing map operations as needed. Remove CreateConfiguredInputManager when no production consumer needs it; update test setup to use a fake backend or map-only fixtures. Preserve required mappings, explicit unbinds, multiple-key policy, drum conflicts, live apply of drum and system bindings, and no config writeback from reload. ConfigStage, SystemKeyAssignPanel and DrumConfigStage consume direct snapshot/binding/capture APIs and keep working-copy save/cancel behavior. Repoint InjectedKeyboardState.Merge to the interface; retain the pure merge overload and same-frame tap semantics.
- [ ] SongSelectionStage takes the shared interface; remove _ownsInputManager, fallback construction, extra Update/Dispose, casts and nested event subscription. Keep search/tab/bookmark raw keys, modal command filtering, pad-only navigation when text is focused, repeat suppression, queue clearing and event subscription lifecycle.
- [ ] SongTransitionStage uses the same shared manager; remove constructor/activation fallback, stage update/dispose and factory. Make stage entry/exit command boundaries explicit. Preserve existing physical-only Activate/Back policy (minimal command origin metadata only if necessary, no duplicate FIFO); exclude stale or injected/pad commands from this stage. Test held keys across entry, fresh Back/Activate, auto-delay, stage transition debounce and no stale commands on gameplay entry. Do not clear a legitimate current-stage press after it has been accepted; preserve unrelated input behavior.
- [ ] PerformanceStage, GameplayRules, JudgementManager and other live callers subscribe directly to OnLaneHit and unsubscribe at existing lifecycle boundaries. Keep lane-hit count, scoring, gates, velocity and pad feedback unchanged; stage teardown must not dispose the game-owned manager. Update Result, Title, key assignment and all remaining consumers/mocks that require the interface. Check both lane and tab playfields and stage reactivation.
- [ ] Delete InputManagerCompat.cs, IInputManagerCompat.cs and ModularInputManager.cs. Remove legacy state emulation and compatibility-only forwarding/overrides. Confirm the only runtime manager creation is BaseGame and no stage calls its Update/Dispose. No new public router reach-through or temporary production manager remains. Update test fakes/helpers, current CLAUDE.md/AGENTS.md (if linked, keep them synchronized), current architecture and input/MIDI comments; don't rewrite historical ticket evidence.
- [ ] Search the production tree and current documentation for removed names and stale construction/tick sites. Old names are allowed only as historical references or negative regression assertions, not implementation shims. Compile both platform configurations through existing CI; no new warning category or unrelated nullable cleanup.

## 3. Test and acceptance gates

### Automated tests

- [ ] Run targeted unit regression first, then the full unified suite:
  ```sh
  dotnet test DTXMania.Test/DTXMania.Test.csproj --filter 'FullyQualifiedName~Input|FullyQualifiedName~Midi|FullyQualifiedName~SystemKeyBindings|FullyQualifiedName~ConfigStage|FullyQualifiedName~DrumConfig|FullyQualifiedName~SongTransition|FullyQualifiedName~SongSelectionStage|FullyQualifiedName~JudgementManager|FullyQualifiedName~GameApiImplementation'
  dotnet test DTXMania.Test/DTXMania.Test.csproj
  dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj
  dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj
  dotnet test MCP.Tests/MCP.Tests.csproj
  ```
  Use existing repository commands; on macOS device-required unit tests may skip per AGENTS.md. Do not count skipped graphics tests as visual evidence. Run the E2E-Support suite with EnableWindowsTargeting on macOS as documented.
- [ ] On one graphical supported platform, run the existing Category=E2E suite with DTXMANIA_E2E_GAME_PROJECT pointing at the local platform project. Include MidiGameplaySmokeTests (simulated MIDI through Game API and backend), DrumMappingStageSmokeTests (binding, reset, persistence, relaunch), GameplayAutoPlaySmokeTests, TabImportSmokeTests and prepared-chart smoke as supported by the existing harness. Add the smallest deterministic regression if existing tests do not cover a changed contract. Use existing support/fixture APIs and simulator environment; no hardware-only requirement. Preserve recorder automation coverage (including existing audio E2E gate where configured).
- [ ] Build the local game project and MCP, and require the existing CI build/test matrix to pass. Automated cross-platform builds/tests remain in CI; no second-platform native MCP acceptance is required because this is shared input code.

### Actual MCP end-to-end acceptance (not human signoff)

Launch the built game on one supported platform with isolated app-data, matching baseline skin and deterministic charts. Configure the repository's MCP bridge according to MCP/README.md; enable the Game API on the isolated instance. Drive it through the actual MCP client using game_send_key, game_get_state and game_screenshot (or current equivalent tool names verified from the MCP registration), not direct stage mutation. Poll state for stable stages, and exercise keyboard navigation rather than force-changing stages.

- [ ] Title → Config → system-key mapping: remap a non-conflicting navigation action, save, use the new binding; reopen and cancel an edit; verify the saved mapping persists after relaunch and required actions still work. Verify held/released and rapid key taps (including remapped keys) do not double-navigate. Capture Config panel evidence.
- [ ] Navigate Drum Mapping: use MCP to bind an available keyboard key to a lane, save and re-enter; verify the expected key label and MIDI status are readable; exercise cancel/reset as in existing regression fixtures. Confirm the remapped key is delivered to the expected lane through actual gameplay/API telemetry on the same isolated config. Capture a stable Drum Mapping screenshot.
- [ ] Song Select: navigate, open/close search with raw key, enter search text and switch tabs/bookmark where applicable. Check a fresh Back/Activate works exactly once after a modal closes and no queued key leaks into the underlying list. Enter a chart naturally through SongTransition (including cancel/back and re-enter); verify normal load and no accidental early/repeated stage transition. Capture list/search and loading state where reproducible.
- [ ] Play a deterministic chart with AutoPlay disabled for the lane under test; inject representative keyboard hits via MCP at known timing, verify accepted hits/score or judgement telemetry; complete a run and return to song select. Run a second chart in Tab mode or use existing imported-tab fixture to verify the same controls and lane routing. Capture stable gameplay and Result. Simulated MIDI note-on/off, velocity threshold and hotplug/device count remain covered through the real API pipeline by E2E and focused tests; do not invent a MIDI MCP tool or require physical drums.
- [ ] Compare before/after real screenshots for Config, Drum Mapping, Song Select, gameplay and Result (same baseline settings, resolution, chart/stable state; compare static regions if counters/time differ). Ticket has no UI mockup, so screenshot parity is the visual check: no unintended layout shifts, clipped text, missing bindings or altered HUDs. Agent records the comparisons and stage/API observations; no manual approval criterion.
- [ ] Attach or link sanitized screenshot evidence and test summaries in the PR body/comment or existing CI artifacts, not committed screenshots/logs. Record baseline/after commit, platform, executed commands, MCP actions and observed state transitions, failures/skips and their reasons. Never mark acceptance complete on mock-only tests or a missing graphical MCP run.

## Definition of done

One implementation PR contains the two planning documents and the scoped refactor. One game-owned InputManager implements IInputManager; the three compatibility types and duplicated legacy keyboard state are gone. Existing commands, MIDI, input timing, bindings, game API and visible UI remain behaviorally equivalent, with verified stage lifecycle and no redundant update/device ownership. Automated tests and CI pass; MCP-driven end-to-end and screenshot parity evidence are present. No new assets or unrelated change.
