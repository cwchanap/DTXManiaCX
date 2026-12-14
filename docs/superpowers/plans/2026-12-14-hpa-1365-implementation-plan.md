# HPA-1365 — Implementation plan

**Design:** [2026-12-14-hpa-1365-design.md](../../proposals/2026-12-14-hpa-1365-design.md)
**Ticket:** [HPA-1365](https://linear.app/cwchanap/issue/HPA-1365)
**Branch:** `plan/hpa-1365-test-analyzer-warnings`. Continue on this draft PR. 1–2 engineer days, single PR, no new art or SFX.

## Task 0 — Pin baseline and inventory (0.25 day)

- [ ] Record checked-out base SHA, .NET SDK 10 and platform. Reproduce from repo root after restore (use repository-standard SDK/workload/platform prerequisites). Save full output and exit codes.
  ```sh
  dotnet format --verify-no-changes
  dotnet format analyzers DTXMania.Test/DTXMania.Test.csproj --verify-no-changes --diagnostics xUnit1031 CA1416 --severity warn
  dotnet test DTXMania.Test/DTXMania.Test.csproj
  ```
  The formatter can report unfixable diagnostics without applying fixes: inspect diagnostic output, not just exit status. If solution-wide format cannot load on your platform, record exact blocker and run the unchanged root command in the supported CI/desktop environment; the project-specific analyzer command is additional, not a substitute.
- [ ] Build inventory from current diagnostics; compare with original 48 and test counts, not exact old line numbers. Record affected methods, intent of wait, original timeout and guards. Resolve new occurrences of these two rules in the test project if present; report unrelated blockers separately.
- [ ] Capture baseline MCP game journey and screenshots described in Task 4, using temporary fixture/data. Preserve fixture settings and screenshot checkpoints for final comparison. No committed binaries or screenshots.

## Task 1 — Ordinary async tests (0.5 day)

- [ ] Update service tests in `Update/GameUpdateServiceDownloadTests.cs`, `Update/GameUpdateServiceTests.cs`, `Update/WindowsUpdateInstallerLauncherTests.cs`: await CheckOnce, UpdateTask, installer observation; convert setup/snapshot helpers and their callers instead of hiding waits. Preserve installer gates, file ownership/cleanup, digest failure/retry, pending-exit and commit assertions.
- [ ] Convert screenshot/exception assertions in `Stage/ResultStageTests.cs`, and completed screenshot-value reads in `BaseGameTests.cs` (retain IsCompletedSuccessfully assertion before awaiting); check `Song/DTXChartParserTests.cs` async parser theory, and `Utilities/CacheManagerTests.cs` Task.WhenAll. Keep original fixture lifetimes, theory inputs and worker concurrency.
- [ ] Re-run targeted classes and diagnostic command. Check original exception behavior (async assertion when applicable) and that the test count has not declined. No production edits.

## Task 2 — Race, disposal and cancellation tests (0.5 day)

- [ ] Review `Stage/StageBackgroundWorkScopeTests.cs`, `Stage/StartupStageLogicTests.cs`, `Stage/BaseStageBackgroundWorkTests.cs`, `Stage/SongSelectionTabsTests.cs` and `Resources/WaiterSharedOperationTests.cs` individually. Convert test-side waits to bounded await where equivalent; preserve any synchronous worker delegate under test and actual thread-affinity contracts. Use the existing signal/gate and original timeout. Stage scope worker completion is an enqueue/drop barrier, not an apply/drain barrier.
- [ ] In Startup disposal, require disposal to complete before releasing pending work and keep finally release on failure. In bookmark disposal preserve the negative 200 ms observation, the positive 10 s completion after release, the captured-library checks and rollback/cleanup; premature completion, fault or cancellation is a failure, not a successful negative observation.
- [ ] For the waiter cancellation test, capture the factory token or register a cancellation signal, observe its cancellation (bounded if asynchronous) while the external TCS is still pending, then settle it and retain original semantics. Don't await an intentionally incomplete TCS as a success condition.
- [ ] If same-thread/synchronous behavior actually requires a blocking wait, use the smallest pragma region with a reason and restore; prefer equivalent async observation. Audit no extra test suppression or sleep/polling introduced to mask races. Repeat focused race tests at least three times with no failures/hangs; retain all original assertions and cleanup.

## Task 3 — CA1416 and final analyzer verification (0.25 day)

- [ ] Apply accurate OS guards/annotations at the three Unix file mode helper boundaries in CrashReportInboxTests, CrashReportStoreTests and FfmpegBundledRuntimeTests. Check all call sites; the macOS Arm64 test must still check both executables and execute bits; crash permission tests must still run on supported non-root Unix and restore writable state. Keep Windows paths and existing skips intact.
- [ ] Run focused platform tests and both formatting commands from Task 0. Inspect remaining diagnostics and any scoped pragma. Re-run canonical unit suite under the same conditions as base. Compare passed/skipped/failed and list cases rather than relying on historical totals.
- [ ] Confirm existing Windows CI succeeds at final SHA and shows the affected test suite actually running. If draft skips a required workflow job, use existing workflow_dispatch or ready-for-review when appropriate; do not count skipped checks as passed. No new CI pipeline or platform-specific product code.

## Task 4 — E2E and regression acceptance (0.25 day)

- [ ] Build game and MCP with repository commands, run existing full gameplay smoke or focused existing gameplay smoke scenario in the E2E harness. On DesktopGL use `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj`, `-p:EnableWindowsTargeting=true` if required; see CLAUDE.md for existing commands and prerequisites. No new permanent E2E tests for test-only changes.
- [ ] Run the actual MCP stdio server per MCP/README.md against a graphical instance (one supported platform, Linux/Xvfb acceptable using existing DesktopGL path). Use isolated DTXMANIA_APPDATA_ROOT and E2EFixtureBuilder's deterministic short chart/AutoPlay/NoFail config, configured local API endpoint and matching key (do not log secrets). Use `game_get_state`, `game_send_key` and `game_screenshot` to verify Title → SongSelect → Performance → cleared Result; verify expected chart judgement counts/clear from telemetry. Poll state with bounded deadlines; do not substitute direct JSON-RPC for MCP. Compare head screenshots at the same resolution (1280×720), same skin and stage checkpoints to base screenshots; no mockup on this ticket. Check unchanged geometry, no new clipping/overlap, readable HUD and normal navigation; dynamic content need not be pixel-identical. Store state/screenshot logs in transient artifacts with links in PR. Single platform visual acceptance, no human acceptance criterion.
- [ ] Record both formatter exits/output (zero outstanding target diagnostics), baseline/head counts, focused repeat results, Windows CI links, existing E2E result and MCP screenshot/state evidence, SDK/OS/SHA. Ensure unchanged 85% coverage target and no test disabling. If any runtime/CI/MCP check cannot be completed, mark explicitly incomplete rather than claim success. Review final diff: only test sources and planning/verification docs; no new broad suppressions, production changes, or generated assets. Keep same PR for implementation and validation.
