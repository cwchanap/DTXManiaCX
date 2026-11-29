# HPA-804 — Implementation plan (one PR, <=3 engineer days)

**Design:** [one runtime InputManager](../../proposals/2026-11-28-hpa-804-design.md)  
**Linear:** https://linear.app/cwchanap/issue/HPA-804/input-collapse-the-input-stack-into-one-inputmanager  
**Branch:** `plan/hpa-804-unified-input-manager`; implement on this same draft PR.  
**Baseline:** `1bd649ff4088f8789331e1a77fc08d899584456f` (2026-11-28). Recheck main before implementation.  
**Revision:** [design review 6100808124](https://github.com/cwchanap/DTXManiaCX/pull/257#pullrequestreview-6100808124).  
**Status:** planning only; all checkboxes are pending.

## Agent contract

Read the linked design, AGENTS.md/CLAUDE.md and MCP/README.md. Preserve live input, MIDI, binding persistence and external API behavior, except the intentional SongTransition refinement: held entry keys no longer skip loading; fresh mapped physical, MCP or pad Activate/Back may act after the existing debounce. Remove unused APIs rather than porting them. Keep existing source/router/backend components and ConfigManager binding policy. No new assets, settings, compatibility wrappers, framework, command-origin metadata, broad nullable sweep or external Game API changes.

Keep commits compiling and targeted tests green after each phase. Stage ownership migration precedes the manager merge. Merge classes, signatures and affected fixtures in one cutover commit; never introduce new source/device ownership while the old compatibility manager still owns those sources. The single keyboard sample is a separate subsequent commit.

| Phase | Estimate |
| --- | ---: |
| 0. Characterization and baseline screenshots | 0.25 day |
| 1. Delete dead APIs | 0.25 day |
| 2. Migrate stage ownership | 0.25 day |
| 3a. Shared test fixture and test migration | 0.90 day |
| 3b. Atomic manager/consumer cutover | 0.45 day |
| 4. Single keyboard sample | 0.35 day |
| 5. Regression, MCP smoke and evidence | 0.55 day |
| Total | 3.00 days |

Test migration is explicitly the largest item. Review inventory estimates 49 affected files, 27 handwritten fakes, 125 constructions (80 bare InputManager, 35 Compat, 10 Modular), 63 stage input reflection writes and about 11 keyboard-state writes. Recount locally before changing code; this is a sizing estimate, not a new measurement. If the actual migration or validation does not fit the budget, report the concrete blocker in this PR rather than silently weakening acceptance or opening extra PRs.

## 0. Characterize the live contracts

- [ ] Inventory all production, test and live-doc references to the three managers/interfaces, their constructors/subclasses, stage input fields, reflective injection, source/state fields, key queries, binding/command/capture APIs and Update/Dispose call sites. Distinguish actual call sites from comments, declarations and unrelated UI/MonoGame APIs.
- [ ] Run the targeted filter below on the baseline. Pin live contracts before moving ownership: physical initial press/repeat/timestamps and release/repress, held-key suppression, merged raw IsKeyPressed versus same-frame injected tap in command/capture/overlay, rapid taps, physical-held injection dedupe, pad provenance for text focus, injected-before-source lane order, release guards, config live apply and simulated MIDI. Characterize first-frame held physical keys (raw/command versus lane-edge initialization) and stage entry with held Activate and pending commands. Do not add tests for APIs being deleted. Keep timing tests deterministic (deltaTime and fake backend), not sleeps. Existing tests can characterize the old code; migrate state-reflection setup to the deterministic source seam in Phase 4.
- [ ] Capture the baseline of the single graphical MCP smoke described in Phase 5, using an isolated fixture/app-data and matching skin/resolution. Record stable SongSelect, gameplay and Result screenshots outside git; save SHA, fixture, state and commands for comparison.

## 1. Remove dead APIs first

- [ ] Search for manager IsKeyDown, IsKeyReleased, IsKeyTriggered, IsCommandDown, HasPendingCommands; no external production callers at baseline. Delete the methods/properties from the manager stack and interface, redundant ModularInputManager Back/Escape debounce and tests/fake overrides testing only those removed APIs. Keep IsKeyPressed and mapped Back. Do not delete unrelated KeyboardState or UI IInputState queries.
- [ ] Remove ModularInputManager.GetDiagnosticsInfo, LastUpdateTimeMs/Stopwatch, public AddInputSource, InputRouter reach-through, OnBindingsChanged forwarding/subscription and duplicate _inputSources tracking (keep typed keyboard source reference and real router ownership/registration). Keep the actual KeyBindings change semantics needed by ConfigManager, live reload, MIDI device scanning and name/count/availability. Remove tests for deleted diagnostics/registration APIs; retain real source/router disposal, mapping and delivery tests, including the behavior tested by old fixtures where still applicable.
- [ ] Clean up affected test declarations, not their unrelated assertions. Run targeted tests; commit with the existing runtime manager stack still functional.

## 2. Stage ownership and transition boundaries before the merge

- [ ] SongSelectionStage takes the existing shared game manager (still Compat at this phase); remove _ownsInputManager, bare fallback, stage-local Update/Dispose and fallback warning. Keep modal/search/tab/bookmark commands, pad event lifetime and text-focus filtering. Update tests to provide the shared manager, preserving meaningful stage assertions.
- [ ] SongTransitionStage takes the same shared manager; remove constructor/activation fallback, stage-local Update/Dispose and factory. Delete ConfigManager.CreateConfiguredInputManager in this phase and migrate its tests; it has no remaining production consumer. Reuse existing binding policy, no second manager or temporary device construction.
- [ ] On SongTransition.Activate clear pending commands then suppress key repeat, as in ResultStage. Test that previously queued Activate and held Enter/Back cannot skip loading; releasing and pressing again allows a new mapped action after debounce. Fresh MCP and mapped pads now work too (intended, via existing resolver). Preserve automatic delay, global debounce and payload. On transition acceptance stop draining the old batch; on departure clear stale commands and suppress held repeats without clearing legitimate next-frame actions. Add deterministic tests for automatic transition, cancellation/re-entry, new physical/remapped/MCP/pad actions and destination isolation. Keep other stage entry and modal behavior unchanged.
- [ ] Run targeted tests and existing SongTransition/recorder smoke where available. Commit independently of manager consolidation.

## 3. Shared test fixture and atomic consolidation

### 3a. Test migration work (0.90 day)

- [ ] Add one shared FakeInputManager implementing the live IInputManager contract under DTXMania.Test/Helpers/. Reuse the existing MockGameplayComponents pattern: configurable key/command states, FIFO, lane-hit raising, mapping/capture and injection observations only as tests need. Prefer existing Moq setups where adequate; do not duplicate fakes per file or emulate real repeat/MIDI algorithms in a fake. Add one real-manager construction helper accepting isolated ConfigManager (use its existing databasePath seam), TestMidiDeviceBackend or SimulatedMidiDeviceBackend, and a controllable keyboard provider to be wired in Phase 4. Real input/MIDI/API tests exercise the actual implementation, not the fake. Never open real MIDI devices or write user app-data in unit tests.
- [ ] Replace per-file compatibility subclasses, repeated direct construction and reflective event raising with shared helpers. Migrate stage injection to IStageGame mocks/fixtures and actual lane-event subscription paths instead of setting private _inputManager fields where touched. Keep existing assertions for stage transitions, judgement, scoring, bindings, API and resource behavior. Use the real helper for persistence/mapping and input timing tests, and a fake for stage-only tests. Cover Input/, Stage/, Config/, GameApi/, BaseGame and shared Helpers; recheck full inventory rather than only listed files.
- [ ] Introduce helpers incrementally where they compile against the existing contract; land interface-dependent fixture/constructor rewrites together with Phase 3b. No compatibility overload to make the tests compile. Do not land a commit that opens duplicate devices or breaks unrelated tests.

### 3b. Atomic production/fixture cutover (0.45 day)

Primary files: Lib/Input/{InputManager,IInputManager,KeyboardInputSource,InputRouter,InjectedKeyboardState}.cs, BaseGame, IStageGame, IGameContext, ConfigManager, stages/panels and gameplay/API consumers.

- [ ] Fold ModularInputManager's live source/router lifecycle, injection/capture, binding reload, MIDI and Compat's pad commands into InputManager's existing system map/repeat/FIFO. Public constructor takes ConfigManager; internal constructor adds backend and keyboard provider. One router and source set; preserve injection ordering/flags, raw edge vs overlay, thread ownership, repeat suppression, clear/reset, velocity and simulated MIDI semantics. Until Phase 4, any old state sampling still needed for characterization lives only in this manager, never a second runtime owner.
- [ ] Expose the exact live interface in the design (keep GetNextCommand for ResultStage). BaseGame owns the concrete manager and PadCommandResolver, but IStageGame/IGameContext expose IInputManager. ConfigManager's existing system-map mutation helpers keep the concrete class and policy; preserve initialization/live apply without runtime writeback. Config and Drum Mapping panels consume binding/capture snapshots/working copies via the interface; retain the pure InjectedKeyboardState merge overload and update its manager overload.
- [ ] Migrate SongSelect/SongTransition, PerformanceStage, GameplayRules, JudgementManager, Result, Title and all remaining callers to direct interface/events. Maintain existing event subscription lifecycle and lane/tab scoring and pad feedback. GameApiImplementation uses direct injection and MIDI telemetry; remove obsolete SendInputAsync TODO, preserve null handling and external JSON-RPC shapes, no MCP/recorder protocol changes.
- [ ] Delete InputManagerCompat.cs, IInputManagerCompat.cs and ModularInputManager.cs in the same cutover. Update remaining test fakes/helpers and constructors. BaseGame updates once before stages; add explicit disposal after stage teardown and API shutdown (currently missing), unsubscribe config events, and let the router alone dispose sources exactly once. Test shared ownership on stage reactivation and disposal. No stage updates or disposes the shared manager.
- [ ] Run targeted tests and compile, then commit the complete cutover. Check all old types are gone from production, no new reach-through/shim and no duplicated runtime owner.

## 4. Single keyboard sample

- [ ] Add Func<KeyboardState> to KeyboardInputSource (default Keyboard.GetState); pass it from the real-manager test helper. Keep the source's existing current/previous pair and typed manager reference. Router.Update advances keyboard once; derive physical command/repeat and injected dedupe from that pair after router.Update, with injection lane delivery still before source dispatch. Delete legacy dictionaries, duplicated manager sampling and redundant state. Preserve startup raw/command edge vs source lane behavior with the small first-update distinction if baseline tests require it.
- [ ] Derive IsKeyPressed from the physical pair and current/previous injected held state. Preserve per-press injection events and separate UI overlay/capture (same-frame press/release is not a merged held edge). Keep non-keyboard pad command provenance, physical repeat timing, no synthetic repeats and no duplicate held-physical navigation. Clear pending injected state, including simulated MIDI, without fake hardware releases.
- [ ] Replace reflection on _currentKeyboardState/_previousKeyboardState and private repeat-update methods in InputManagerStateTests and related input tests with scripted provider samples and Update(deltaTime). Assert one hardware-provider call per update (initialization separately), startup held-key behavior, repeat/release/suppression, rapid and same-frame tap, hardware/injected overlap, pad provenance and lane order. Preserve existing device/backend tests. Run targeted tests and commit.
- [ ] Inventory production and live docs again: removed classes/APIs/factory and stage-owned construction/tick/dispose are absent; current CLAUDE.md/AGENTS.md and relevant input/MIDI docs reflect the new ownership, not the legacy stack. Historical proposals need not be rewritten.

## 5. Acceptance gates

### Automated regression

Run the targeted filter after each phase, then full suites on the final code:

```sh
dotnet test DTXMania.Test/DTXMania.Test.csproj --filter 'FullyQualifiedName~Input|FullyQualifiedName~Midi|FullyQualifiedName~SystemKeyBindings|FullyQualifiedName~ConfigStage|FullyQualifiedName~DrumConfig|FullyQualifiedName~SongTransition|FullyQualifiedName~SongSelectionStage|FullyQualifiedName~JudgementManager|FullyQualifiedName~GameApiImplementation'
dotnet test DTXMania.Test/DTXMania.Test.csproj
dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj
dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj
dotnet test MCP.Tests/MCP.Tests.csproj
```

- [ ] Build local game and MCP, run E2E-Support (EnableWindowsTargeting on macOS as documented), then full Category=E2E on one supported graphical platform with DTXMANIA_E2E_GAME_PROJECT set. Existing DrumMappingStageSmokeTests cover binding/reset/relaunch; MidiGameplaySmokeTests cover real simulated backend/JSON-RPC judgement; GameplayAutoPlaySmokeTests, TabImportSmokeTests and prepared-chart smoke cover end-to-end flows. Preserve recorder automation and configured audio E2E gates. Add focused deterministic coverage for the newly intentional transition behavior and live contracts rather than repeating every E2E case in MCP.
- [ ] Existing CI build/test matrix passes. No second-platform native MCP acceptance required for this shared code. Skipped graphics tests are not visual verification.

### One actual MCP graphical smoke with screenshot check

On one supported graphical platform, use isolated app-data, the same deterministic chart/skin/resolution as the baseline, and actual MCP bridge per MCP/README.md. Use game_send_key, game_get_state, game_screenshot (or registered equivalent), not direct stage mutation or mock-only tests.

- [ ] Key-driven Title → SongSelect → SongTransition → Performance → Result, then return to SongSelect. Wait for observed stable stage/phase via MCP; confirm no duplicate navigation/accidental loading skip and that a representative gameplay run completes. Use a deterministic chart with known autoplay/NoFail config for reproducibility; judgement/MIDI specifics are verified by existing E2E and deterministic input tests. No exhaustive remapping, relaunch or second chart walkthrough in MCP.
- [ ] Capture before/after stable SongSelect, gameplay and Result screenshots at matching states. No UI mockup exists; compare visible layout, text and HUD readability, not bit-for-bit pixel equality or changing score/counters/timing. Record state snapshots and visual comparison result. Detailed config/drum-map behavior is covered by existing E2E and focused tests. No human acceptance criterion.
- [ ] Attach/link sanitized screenshots, executed commands, observed stage results, baseline/after SHA, platform and test summary (including skips/failures) in the PR body/comment or existing CI artifacts, not committed images/logs. Do not claim graphical acceptance if MCP cannot run.

## Definition of done

One implementation PR contains these two documents and the scoped refactor; one game-owned InputManager, small live IInputManager, obsolete wrappers/dead APIs and legacy key dictionaries gone. Live input, binding, judgement, MIDI/API and UI behavior preserved except the stated SongTransition improvement. Shared test fixtures replace avoidable duplication; deterministic regressions and automated suites/CI green, MCP smoke and representative screenshot comparisons evidenced. No unrelated work or new assets.
