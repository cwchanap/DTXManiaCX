# HPA-1365 — Implementation plan

**Design:** [2026-12-14-hpa-1365-design.md](../../proposals/2026-12-14-hpa-1365-design.md)
**Ticket:** [HPA-1365](https://linear.app/cwchanap/issue/HPA-1365)
**Branch:** `plan/hpa-1365-test-analyzer-warnings`. Allow 0.5–1 engineer day for implementation and verification on this draft PR.

## 1. Reproduce and isolate formatter changes

- [ ] From a clean checkout of the implementation base, save `base_sha=$(git rev-parse HEAD)` and record the SHA, OS and SDK (Windows CI pins .NET 10.0.403). Save output, exit codes and test results from the repository root.

  ```sh
  dotnet build DTXMania.Test/DTXMania.Test.csproj --no-incremental
  dotnet format --verify-no-changes
  dotnet test DTXMania.Test/DTXMania.Test.csproj --logger trx
  ```

- [ ] Compare unique build locations with the review's 45 xUnit1031 and 7 CA1416. Use the fresh run for discovery, pass and skip counts. The ticket's November totals are historical.
- [ ] Run `dotnet format` once. Review the diff against the six files in the design. Verify `git diff -w --ignore-blank-lines --exit-code -- DTXMania.Game` is clean and the xUnit2000 fix only swaps assertion operands. Investigate unexpected edits before staging. Commit the formatter output alone as `style: re-apply dotnet format`.

## 2. Replace blocking test observations

- [ ] In `GameUpdateServiceDownloadTests` and `GameUpdateServiceTests`, make `CreateOfferedService`, `Check` and their callers async. Await `CheckOnce` and `UpdateTask`. Keep the fake `Stream.Read` override synchronous. Preserve installer gates, retry, cleanup and pending-exit assertions, including in `WindowsUpdateInstallerLauncherTests`.
- [ ] Await screenshot tasks in `ResultStageTests` and `BaseGameTests`, retaining existing completion checks. Include the unflagged `WhenLoggerFactoryMissing` case in `ResultStageTests`. Use `await Record.ExceptionAsync(...)` with the original capture task and keep both the null-exception and no-directory assertions.
- [ ] Await the parser theory in `DTXChartParserTests` and replace `Task.WaitAll` with `await Task.WhenAll` in `CacheManagerTests`. Preserve theory inputs and resource lifetimes.
- [ ] In `StageBackgroundWorkScopeTests` and `BaseStageBackgroundWorkTests`, replace timed waits and result reads with one bounded await per task. Keep worker-side gates, retirement, drop and drain ordering. In `StartupStageLogicTests`, await disposal within five seconds before releasing the worker, retaining both `finally` releases.
- [ ] In `SongSelectionTabsTests`, await the existing drain-start signal. Race `disposeWait` against a 200 ms delay using `Task.WhenAny`. Assert the delay won by identity and `disposeWait` is still incomplete. A fault, cancellation or early completion must fail. Release the write, then `await disposeWait.WaitAsync(TimeSpan.FromSeconds(10))`. Preserve captured-library, persistence and fault rollback checks. Keep fail-safe gate releases in `finally`.
- [ ] In `WaiterSharedOperationTests.ReleaseWaiter_LastWaiterBeforeCompletion_CancelsOperation`, capture the factory token. Assert it is live before release and canceled immediately after the successful final release. Replace the 50 ms wait with these assertions, verify the external task is pending, then cancel the source and observe the canceled task with `Assert.ThrowsAnyAsync<OperationCanceledException>`.
- [ ] Run the affected classes. Repeat the five classes in the preceding three items three times each. Check for hangs, leaked gates and unexpected skips. Introduce no xUnit1031 pragmas.

## 3. Guard the seven Unix helpers

- [ ] Add the early Windows throw in all seven helpers in the design table. Preserve `UnixFact` skips, root exclusions, permission restoration and both macOS Arm64 executable checks. Run the five affected classes and report platform skips.

## 4. Enforce and verify

- [ ] In `.github/workflows/build-and-test.yml`, add this step immediately after Windows restore in `build-and-test-windows`. Keep implicit solution restore because the preceding step restores only the Windows game project.

  ```yaml
  - name: Verify repository formatting
    run: dotnet format --verify-no-changes
  ```

- [ ] Leave the Windows test command, coverage options and project settings unchanged. Repeat the three baseline commands on head with the same SDK and OS. Check the non-incremental build output for zero xUnit1031 and CA1416 diagnostics. Require formatter exit 0, identical discovered tests, unchanged skips and zero failures. Check `git diff -w --ignore-blank-lines --exit-code "$base_sha" HEAD -- DTXMania.Game` again on the complete change.
- [ ] Use GitHub MCP to confirm the Windows format step and `gameplay-e2e-windows` passed for the implementation SHA. Download that run’s `gameplay-e2e-windows` artifact and inspect `hpa-797-tour/04-song-select.png` for a readable song title and selection text without clipping or overlap. Use this existing capture for visual acceptance. Skip local desktop setup and a second playthrough.
- [ ] Record build and formatter results, test counts, repeat results, CI run and artifact links, and the agent’s visual finding in the PR. Draft pushes skip these jobs. Check a workflow dispatch on the branch or the ready-for-review run, and mark missing evidence as pending.
