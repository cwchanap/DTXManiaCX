# [HPA-1118] Implementation Plan: Keep the Monitor Awake During Play, Like NX

**Design spec:** [docs/superpowers/specs/2026-12-18-hpa-1118-design.md](../specs/2026-12-18-hpa-1118-design.md)
**Linear issue:** [HPA-1118](https://linear.app/cwchanap/issue/HPA-1118/keep-the-monitor-awake-during-play-like-nx)
**Branch / PR:** `jack65786656/hpa-1118-keep-the-monitor-awake-during-play` (single PR)

This is one small PR: about 25 lines of game code, unit tests, and one Windows E2E test. The new game code runs on Windows only. macOS already keeps the display awake through SDL; that was checked during planning (see the spec) and is re-checked in A5 below. There is no config toggle, telemetry field, special case for render mode, workflow change or compatibility layer.

---

## 1. Add `DisplayKeepAwake` (Windows API wrapper)

- [ ] Create `DTXMania.Game/Lib/Utilities/DisplayKeepAwake.cs` exactly as sketched in the spec. Put it in the shared `Lib/` tree, not in `Platform/`, so the test project (which references `DTXMania.Game.Mac.csproj` on every OS) compiles it on Windows CI. Neither `.csproj` needs a `Compile Remove` change.
  - `internal static uint Set(bool keepAwake)`: return `0` when `!OperatingSystem.IsWindows()`. Otherwise call `SetThreadExecutionState(Continuous | SystemRequired | DisplayRequired)` when holding the request, or `SetThreadExecutionState(Continuous)` when clearing it, and return the result.
  - Make the three flag constants `internal const` so the test can use them.
  - Use `[DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint esFlags);`. `Lib/Song/SongLibraryScanner.cs` already P/Invokes `kernel32.dll` from `Lib/`.
- [ ] Create `DTXMania.Test/Utilities/DisplayKeepAwakeTests.cs` with one test:
  - Add a nested `WindowsFactAttribute : FactAttribute` that sets `Skip` when `!OperatingSystem.IsWindows()`, following `DTXMania.Test/Offline/FfmpegVideoFrameEncoderProcessTests.cs:603`. Skip reason: `"SetThreadExecutionState is a Windows API; SDL covers macOS display sleep."` Keep it nested; do not add a "unify later" TODO.
  - `[WindowsFact] [Trait("Category", "Unit")] public void SetThenClear_OnWindows_ShouldReturnHeldDisplayAndSystemRequest()`. It must be synchronous (`void`, not `async`) so both calls run on the same thread, which the per-thread API needs. Inside `try`: call `DisplayKeepAwake.Set(true)`, then `var previous = DisplayKeepAwake.Set(false)`, and assert `previous == Continuous | SystemRequired | DisplayRequired`. In `finally`: call `DisplayKeepAwake.Set(false)`.

## 2. Wire it into `BaseGame` (`DTXMania.Game/Game1.cs`)

- [ ] Add `private bool _keepingDisplayAwake;`, `UpdateDisplayKeepAwake(bool windowActive)`, `[ExcludeFromCodeCoverage] internal virtual bool IsWindowActive => IsActive;` and `[ExcludeFromCodeCoverage] internal virtual void ApplyDisplayKeepAwake(bool keepAwake)`, all as in the spec. `UpdateDisplayKeepAwake` calls the OS only when the value changes.
- [ ] In `BaseGame.Update`, call `UpdateDisplayKeepAwake(IsWindowActive);` as the last statement before `CompleteBaseUpdate(effectiveGameTime);`. Leave `CompleteBaseUpdate` as just `base.Update(gameTime);`.
- [ ] In `OnGameExiting`, call `UpdateDisplayKeepAwake(false);` before the config flush.
- [ ] Override `IsWindowActive` in the three test games that run the real `BaseGame.Update`. Without the override, `IsActive` throws `NullReferenceException` on these uninitialized games (the spec explains why):
  - `TestableBaseGame` (`DTXMania.Test/BaseGameTests.cs`): `public bool WindowActive { get; set; }` and `internal override bool IsWindowActive => WindowActive;`. It also gets the recording seam: `public List<bool> DisplayKeepAwakeCalls => _displayKeepAwakeCalls ??= new();` backed by `private List<bool>? _displayKeepAwakeCalls;`. The list is lazy because `ReflectionHelpers.CreateUninitialized` skips field initializers. Add `internal override void ApplyDisplayKeepAwake(bool keepAwake) => DisplayKeepAwakeCalls.Add(keepAwake);`.
  - `DrawHarnessBaseGame` (`DTXMania.Test/BaseGameTests.cs`): `internal override bool IsWindowActive => false;`
  - `HostFrameBaseGame` (`DTXMania.Test/Stage/ResultStageTests.cs`): `internal override bool IsWindowActive => false;`
  - Then run the full suite. Any other test game whose `Update` runs fails at once with a `NullReferenceException` in `IsWindowActive`. Give it the same one-line override.
- [ ] Add two tests to `BaseGameTests.cs`:
  - `Update_ShouldRequestKeepAwakeOnlyWhenWindowActivationChanges`: build the game with the existing `CreateGameForUpdate(...)` helper and the same mocks the existing `Update_*` tests use. Then, for each value in `false, true, true, false, false, true`, set `game.WindowActive` and invoke the real `Update` via `ReflectionHelpers.InvokePrivateMethod(game, "Update", new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)))`. Assert `DisplayKeepAwakeCalls == [true, false, true]`. The leading `false` covers a launch while unfocused, which makes no call.
  - `OnGameExiting_WhileKeepingDisplayAwake_ShouldReleaseRequestOnce`: on a `CreateGameForUpdate` game, set `WindowActive = true`, run one `Update`, then call `OnGameExiting` twice via `ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty)`. Expect `[true, false]`: the second exit makes no call.
- [ ] The existing `OnGameExiting_*` tests use a plain `BaseGame` that never holds the request, so they make no OS call and need no change.

## 3. Windows E2E check (`DTXMania.E2E/DisplayKeepAwakeSmokeTests.cs`)

- [ ] `[Trait("Category", "E2E")] public sealed class DisplayKeepAwakeSmokeTests` with one test: `[ElevatedWindowsFact(Timeout = 180_000)] ActiveGameWindow_ShouldHoldDisplayAndSystemRequest_AndLeaveNoneAfterExit`. Follow the spec's section 3 steps:
  1. Follow the launch block in `MidiGameplaySmokeTests.cs:33-56`: call `E2EFixtureBuilder.Build`, `E2EGameLaunch.CreateClientBundle`, `process.Start(E2EGameLaunch.CreateOptions(fixture))` and `WaitForStartupAsync`, then `WaitForStageAsync(client, "Title", ...)`. Get `ITestOutputHelper` through the test class constructor; this is the first E2E test to use it.
  2. Best effort, call `SetForegroundWindow(Process.GetProcessById(pid).MainWindowHandle)`, with the PID from `GameProcessDriver.ProcessId`.
  3. Run `Eventually.UntilAsync` for up to 10 s. Each sample reads the foreground PID, parses `powercfg /requests`, then reads the foreground PID again. Accept a sample only if both reads agree, and then only if `foreground ? listedInBoth(DISPLAY, SYSTEM) : listedInNeither`. Write `foreground=<bool>` to `ITestOutputHelper`.
  4. Call `CloseMainWindow()`, then `WaitForExitAsync`, then assert `powercfg /requests` lists `DTXMania.Game.Windows.exe` under neither section.
  - Put the user32 P/Invokes (`GetForegroundWindow`, `GetWindowThreadProcessId`, `SetForegroundWindow`) as private members of the test class.
- [ ] Add `ElevatedWindowsFactAttribute : FactAttribute` nested in the same file. It sets `Skip` unless `OperatingSystem.IsWindows()` is true and `new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)` holds. Skip reason: `"powercfg /requests needs an elevated Windows session."`
- [ ] Add `internal static IReadOnlyDictionary<string, IReadOnlyList<string>> ParsePowerRequests(string output)`. It maps each header line ending in `:` (`DISPLAY`, `SYSTEM`, ...) to the non-`None.` lines that follow it. Add one `[Trait("Category", "E2E-Support")]` test of the parser, using canned output: the game listed under `DISPLAY:` and `SYSTEM:`, `None.` under the other sections, and one unrelated `[DRIVER]` entry. It must report the game in exactly those two sections.

## 4. Local verification (macOS dev box)

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~DisplayKeepAwake|FullyQualifiedName~BaseGameTests|FullyQualifiedName~ResultStageTests"`. The wiring tests pass. The Windows API test shows **Skipped** on macOS.
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` (full suite, no new failures).
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true` (the parser test passes).
- [ ] `dotnet format --verify-no-changes`
- [ ] Commit (`fix: keep the Windows display awake while the game is active`), push and mark the PR ready. The Windows build is compiled by CI (`build-and-test-windows`, `gameplay-e2e-windows`).

---

## E2E Acceptance Criteria (automated, agent-run)

The new game code is Windows-only, so Windows is the acceptance platform. A1 to A3 are CI gates on the PR head. A4 is agent-run through the MCP on a Windows host, and is not a CI gate. A5 is the ticket's macOS check, which involves no code. No item needs a person to look or sign off.

- [ ] **A1: unit tests on Windows CI.** In the `build-and-test-windows` run, the `test-results-windows` TRX (`gh run download <run-id> -n test-results-windows`) reports `SetThenClear_OnWindows_ShouldReturnHeldDisplayAndSystemRequest` with `outcome="Passed"`, not `NotExecuted`. Both `BaseGameTests` wiring tests pass on the Windows and macOS jobs.
- [ ] **A2: offline render mode and E2E smokes unchanged.** `gameplay-e2e-windows` passes `Category=E2E` (gameplay AutoPlay smoke plus the `dtx-video` offline render smoke) and `Category=E2E-Support` (including the new parser test), with no `::warning::` that a test passed only on retry. The macOS job's `Category=AudioE2E` run passes. Check with `gh pr checks <pr>` and `gh run view <run-id> --log | grep '::warning::'`.
- [ ] **A3: the real request on Windows CI.** In the `gameplay-e2e-windows` TRX, `ActiveGameWindow_ShouldHoldDisplayAndSystemRequest_AndLeaveNoneAfterExit` reports `outcome="Passed"` (not skipped, which shows the runner is elevated). Its output line reads `foreground=True`, which shows the active case ran: `powercfg /requests` listed `DTXMania.Game.Windows.exe` under `DISPLAY:` and `SYSTEM:` while the game was in front, and listed it nowhere after exit. If CI only ever shows `foreground=False`, the active case has not been proven on CI. In that case, report it on the PR and on HPA-1118, rather than counting A4 as the proof.
- [ ] **A4: menus, play and deactivate on the Windows kit PC (agent-run through the MCP; not a CI gate).** On the kit PC, with the dtxmania MCP and an elevated PowerShell:
  1. Call `game_launch`, wait for `Title` with `game_get_state`, and run `AppActivate` on the game's PID.
  2. Confirm `powercfg /requests` lists the exe under `DISPLAY:` and `SYSTEM:`. Repeat after `game_send_key` Enter reaches `SongSelect`, and again in `Performance`. Take a `game_screenshot` at each stage as evidence.
  3. Start `notepad` and `AppActivate` it. Within 2 s the game is no longer listed. Re-activate the game window and confirm the entries return.
  4. Call `CloseMainWindow()` and confirm nothing is left over in `powercfg /requests`.
- [ ] **A5: macOS regression check (no code).** On the PR branch: `game_launch`, wait for `Title` with `game_get_state`, then confirm `pmset -g assertions` shows `PreventUserIdleDisplaySleep named: "DTXMania.Game.Mac using SDL_DisableScreenSaver"` for the game's PID. End the game process. During planning `SIGTERM` did not end it within about 7 s, so `kill -9` is fine; the OS drops the assertion with the process. Then confirm the game's entry is gone.
- [ ] Post the A1 to A5 evidence on the PR and on HPA-1118: TRX lines, check URLs, the `foreground=` line, `powercfg /requests` excerpts and `pmset` excerpts.
