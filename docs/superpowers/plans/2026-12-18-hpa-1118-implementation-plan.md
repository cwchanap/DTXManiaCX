# [HPA-1118] Implementation Plan: Keep the Monitor Awake During Play, Like NX

**Design spec:** [docs/superpowers/specs/2026-12-18-hpa-1118-design.md](../specs/2026-12-18-hpa-1118-design.md)
**Linear issue:** [HPA-1118](https://linear.app/cwchanap/issue/HPA-1118/keep-the-monitor-awake-during-play-like-nx)
**Branch / PR:** `jack65786656/hpa-1118-keep-the-monitor-awake-during-play` (single PR)

This is one small PR: about 25 lines of game code and two small test additions. The new code runs on Windows only. macOS already keeps the display awake through SDL; that was checked during planning (see the spec) and is re-checked in A4 below. There is no config toggle, telemetry field, special case for render mode, or compatibility layer.

---

## 1. Add `DisplayKeepAwake` (Windows API wrapper)

- [ ] Create `DTXMania.Game/Lib/Utilities/DisplayKeepAwake.cs` exactly as sketched in the spec. Put it in the shared `Lib/` tree, not in `Platform/`, so the test project (which references `DTXMania.Game.Mac.csproj` on every OS) compiles it on Windows CI. Neither `.csproj` needs a `Compile Remove` change.
  - `internal static uint Set(bool keepAwake)`: return `0` when `!OperatingSystem.IsWindows()`. Otherwise call `SetThreadExecutionState(Continuous | SystemRequired | DisplayRequired)` when holding the request, or `SetThreadExecutionState(Continuous)` when clearing it, and return the result.
  - Make the three flag constants `internal const` so the test can use them.
  - Use `[DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint esFlags);`, the same style as `Platform/FolderPickerServiceFactory.Windows.cs`.
- [ ] Create `DTXMania.Test/Utilities/DisplayKeepAwakeTests.cs` with one test:
  - Add a nested `WindowsFactAttribute : FactAttribute` that sets `Skip` when `!OperatingSystem.IsWindows()`, following `DTXMania.Test/Offline/FfmpegVideoFrameEncoderProcessTests.cs:603`. Skip reason: `"SetThreadExecutionState is a Windows API; SDL covers macOS display sleep."`
  - `[WindowsFact] [Trait("Category", "Unit")] SetThenClear_OnWindows_ShouldReturnHeldDisplayAndSystemRequest`: call `DisplayKeepAwake.Set(true)`, then `var previous = DisplayKeepAwake.Set(false)`. Assert `previous == Continuous | SystemRequired | DisplayRequired`. Clear the request again in `finally`. Both calls run on the test thread, which is what the per-thread API needs.

## 2. Wire it into `BaseGame` (`DTXMania.Game/Game1.cs`)

- [ ] Add `private bool _keepingDisplayAwake;`, plus the `UpdateDisplayKeepAwake(bool windowActive)` and `[ExcludeFromCodeCoverage] internal virtual void ApplyDisplayKeepAwake(bool keepAwake)` methods from the spec. `UpdateDisplayKeepAwake` calls the OS only when the value changes.
- [ ] In `CompleteBaseUpdate`, call `UpdateDisplayKeepAwake(IsActive);` before `base.Update(gameTime);`. Add a one-line comment: `IsActive` reads MonoGame's `Platform`, and every headless test game overrides this method, so this is the only safe place to read it.
- [ ] In `OnGameExiting`, call `UpdateDisplayKeepAwake(false);` before the config flush.
- [ ] Do **not** read `IsActive` anywhere else in `Update`. On the uninitialized test games it throws `NullReferenceException` (the spec explains why).
- [ ] In `DTXMania.Test/BaseGameTests.cs`, add to `TestableBaseGame`:
  - `public List<bool> DisplayKeepAwakeCalls => _displayKeepAwakeCalls ??= new();` backed by `private List<bool>? _displayKeepAwakeCalls;`. The property is lazy because `ReflectionHelpers.CreateUninitialized` skips field initializers.
  - `internal override void ApplyDisplayKeepAwake(bool keepAwake) => DisplayKeepAwakeCalls.Add(keepAwake);`
- [ ] Add two tests. Build the game with `ReflectionHelpers.CreateUninitialized<TestableBaseGame>()`, `SetCrashDiagnostics(game, new TestGameCrashDiagnostics())` and the `ConfigManager` backing field, the same way `CreateGameForLifecycle` does:
  - `UpdateDisplayKeepAwake_ShouldCallOsOnlyWhenActivationChanges`: the input sequence `true, true, false, false, true` produces `DisplayKeepAwakeCalls == [true, false, true]`.
  - `OnGameExiting_WhileKeepingDisplayAwake_ShouldReleaseRequestOnce`: call `UpdateDisplayKeepAwake(true)`, then call `OnGameExiting` twice through `ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty)`. Expect `[true, false]`: the second exit makes no call.
- [ ] The existing `OnGameExiting_*` tests use a plain `BaseGame` that never holds the request, so they make no OS call and need no change.

## 3. Local verification (macOS dev box)

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~DisplayKeepAwake|FullyQualifiedName~BaseGameTests"`. The two wiring tests pass. The Windows API test shows **Skipped** on macOS.
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` (full suite, no new failures).
- [ ] `dotnet format --verify-no-changes`
- [ ] Commit (`fix: keep the Windows display awake while the game is active`), push and mark the PR ready. The Windows build is compiled by CI (`build-and-test-windows`, `gameplay-e2e-windows`).

---

## E2E Acceptance Criteria (automated, agent-run via MCP and the shell)

The new code is Windows-only, so Windows is the acceptance platform. The macOS check (A4) covers the ticket's second criterion and involves no code. No item needs a person to look or sign off.

- [ ] **A1: Windows API round trip runs on Windows CI.** In the PR's `build-and-test-windows` run, the `test-results-windows` TRX artifact (`gh run download <run-id> -n test-results-windows`) reports `SetThenClear_OnWindows_ShouldReturnHeldDisplayAndSystemRequest` with `outcome="Passed"`, not `NotExecuted`. The two `BaseGameTests` wiring tests pass on both the Windows and macOS jobs.
- [ ] **A2: Offline render mode and E2E smokes unchanged.** On the PR head, `gameplay-e2e-windows` passes `Category=E2E` (gameplay AutoPlay smoke plus the `dtx-video` offline render smoke) and `Category=E2E-Support`, with no `::warning::` that a test passed only on retry. The macOS job's `Category=AudioE2E` run passes. Check with `gh pr checks <pr>` and `gh run view <run-id> --log | grep '::warning::'` (expect no retry warning).
- [ ] **A3: Windows live check of the OS request.** Run on a Windows host that has the dtxmania MCP and an elevated PowerShell; `powercfg /requests` needs admin, and GitHub-hosted Windows runners are elevated. Build the PR branch first.
  1. `game_launch`, then poll `game_get_state` until the stage is `Title`. Bring the window to the front: `(New-Object -ComObject WScript.Shell).AppActivate((Get-Process DTXMania.Game.Windows).Id)`.
  2. In `powercfg /requests`, both the `DISPLAY:` and `SYSTEM:` sections list `[PROCESS] ...\DTXMania.Game.Windows.exe`. Take a `game_screenshot` as evidence for the stage.
  3. `game_send_key` Enter until `game_get_state` reports `SongSelect`, then repeat step 2. Do it again for `Performance`, then repeat step 2. This covers both menus and play.
  4. Deactivate: start `notepad` and `AppActivate` it. Within 2 s, `powercfg /requests` no longer lists the game. Re-activate the game window and confirm both entries return.
  5. Exit: `(Get-Process DTXMania.Game.Windows).CloseMainWindow()`, which sends WM_CLOSE so the `Exiting` path runs. Wait until the process is gone, then confirm `powercfg /requests` lists the game under neither section.
  - The check does not wait out a real monitor timeout because software has no reliable way to read whether the panel is off. `powercfg /requests` is Windows' own list of what is blocking idle display-off and system sleep, so it is the automatable proxy for "the screen stays on, and normal sleep returns after exit".
- [ ] **A4: macOS regression check (no code).** On the PR branch: `game_launch`, wait for `Title` with `game_get_state`, then confirm `pmset -g assertions` shows `PreventUserIdleDisplaySleep named: "DTXMania.Game.Mac using SDL_DisableScreenSaver"` for the game's PID. End the game process. During planning `SIGTERM` did not end it within about 7 s, so `kill -9` is fine; the OS drops the assertion with the process. Then confirm the game's entry is gone from `pmset -g assertions`.
- [ ] Post the A1 to A4 evidence on the PR and on HPA-1118: the TRX line, check URLs, `powercfg /requests` excerpts and `pmset` excerpts.
