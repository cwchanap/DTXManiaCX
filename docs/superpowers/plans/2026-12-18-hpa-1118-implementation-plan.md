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
- [ ] Create `DTXMania.Test/Utilities/DisplayKeepAwakeTests.cs` with the OS-specific API tests:
  - Add a nested `WindowsFactAttribute : FactAttribute` that sets `Skip` when `!OperatingSystem.IsWindows()`, following `DTXMania.Test/Offline/FfmpegVideoFrameEncoderProcessTests.cs:603`. Skip reason: `"SetThreadExecutionState is a Windows API; SDL covers macOS display sleep."` Keep it nested; do not add a "unify later" TODO.
  - `[WindowsFact] [Trait("Category", "Unit")] public void SetThenClear_OnWindows_ShouldReturnHeldDisplayAndSystemRequest()`. It must be synchronous (`void`, not `async`) so both calls run on the same thread, which the per-thread API needs. Inside `try`: call `DisplayKeepAwake.Set(true)`, then `var previous = DisplayKeepAwake.Set(false)`, and assert `previous == Continuous | SystemRequired | DisplayRequired`. In `finally`: call `DisplayKeepAwake.Set(false)`.
  - Add the inverse nested `NonWindowsFactAttribute` and `[NonWindowsFact] [Trait("Category", "Unit")] public void Set_OnNonWindows_ShouldReturnZeroWithoutCallingWindowsApi()`, asserting both `DisplayKeepAwake.Set(true)` and `DisplayKeepAwake.Set(false)` return `0u` without touching `kernel32.dll`.

## 2. Wire it into `BaseGame` (`DTXMania.Game/Game1.cs`)

- [ ] Add `private bool _keepingDisplayAwake;`, `UpdateDisplayKeepAwake(bool windowActive)`, `[ExcludeFromCodeCoverage] internal virtual bool IsWindowActive => IsActive;` and `[ExcludeFromCodeCoverage] internal virtual bool ApplyDisplayKeepAwake(bool keepAwake)`, all as in the spec. `UpdateDisplayKeepAwake` calls the OS when the desired state differs from the last successfully applied one; `_keepingDisplayAwake` changes only when `ApplyDisplayKeepAwake` returns true, so a failed acquisition or release is retried later.
- [ ] In `BaseGame.Update`, call `UpdateDisplayKeepAwake(IsWindowActive);` as the last statement before `CompleteBaseUpdate(effectiveGameTime);`. Leave `CompleteBaseUpdate` as just `base.Update(gameTime);`.
- [ ] In `OnGameExiting`, call `UpdateDisplayKeepAwake(false);` before the config flush.
- [ ] Override `IsWindowActive` in the three test games that run the real `BaseGame.Update`. Without the override, `IsActive` throws `NullReferenceException` on these uninitialized games (the spec explains why):
  - `TestableBaseGame` (`DTXMania.Test/BaseGameTests.cs`): `public bool WindowActive { get; set; }` and `internal override bool IsWindowActive => WindowActive;`. It also gets the recording seam: `public List<bool> DisplayKeepAwakeCalls => _displayKeepAwakeCalls ??= new();` backed by `private List<bool>? _displayKeepAwakeCalls;`. The list is lazy because `ReflectionHelpers.CreateUninitialized` skips field initializers. Add `public Queue<bool>? DisplayKeepAwakeResults { get; set; }` and an `internal override bool ApplyDisplayKeepAwake(bool keepAwake)` that records the call, then returns the next queued result or `true` when no result is queued.
  - `DrawHarnessBaseGame` (`DTXMania.Test/BaseGameTests.cs`): `internal override bool IsWindowActive => false;`
  - `HostFrameBaseGame` (`DTXMania.Test/Stage/ResultStageTests.cs`): `internal override bool IsWindowActive => false;`
  - Then run the full suite. Any other test game whose `Update` runs fails at once with a `NullReferenceException` in `IsWindowActive`. Give it the same one-line override.
- [ ] Add two tests to `BaseGameTests.cs`:
  - `Update_ShouldRequestKeepAwakeOnlyWhenWindowActivationChanges`: build the game with the existing `CreateGameForUpdate(...)` helper and the same mocks the existing `Update_*` tests use. Then, for each value in `false, true, true, false, false, true`, set `game.WindowActive` and invoke the real `Update` via `ReflectionHelpers.InvokePrivateMethod(game, "Update", new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16)))`. Assert `DisplayKeepAwakeCalls == [true, false, true]`. The leading `false` covers a launch while unfocused, which makes no call.
  - `OnGameExiting_WhileKeepingDisplayAwake_ShouldReleaseRequestOnce`: on a `CreateGameForUpdate` game, set `WindowActive = true`, run one `Update`, then call `OnGameExiting` twice via `ReflectionHelpers.InvokePrivateMethod(game, "OnGameExiting", null!, EventArgs.Empty)`. Expect `[true, false]`: the second exit makes no call.
- [ ] The existing `OnGameExiting_*` tests use a plain `BaseGame` that never holds the request, so they make no OS call and need no change.

## 3. Windows E2E check (`DTXMania.E2E/DisplayKeepAwakeSmokeTests.cs`)

- [ ] `[Trait("Category", "E2E")] public sealed class DisplayKeepAwakeSmokeTests` with one test: `[ElevatedWindowsFact(Timeout = 180_000)] ActiveGameWindow_ShouldHoldDisplayAndSystemRequest_AndLeaveNoneAfterExit`. Follow the spec's section 3 steps:
  1. Follow the launch block in `MidiGameplaySmokeTests.cs:33-56`: call `E2EFixtureBuilder.Build` and `E2EGameLaunch.CreateClientBundle`, keep `var startOptions = E2EGameLaunch.CreateOptions(fixture)`, call `process.Start(startOptions)` and `WaitForStartupAsync`, then `WaitForStageAsync(client, "Title", ...)`.
  2. **Find the game's PID:** call `await client.GetHealthAsync(token)` and assert `health.LaunchToken == startOptions.LaunchToken`. Then `using var game = Process.GetProcessById(health.ProcessId!.Value)`. Do **not** use `GameProcessDriver.ProcessId`: E2E launches through `dotnet run`, so that is the launcher's PID, and the launcher has no window.
  3. Run `Eventually.UntilAsync` (timeout 30 s, interval 500 ms). Each probe calls `SetForegroundWindow(game.MainWindowHandle)` (best effort, result ignored), reads the foreground PID, runs and parses `powercfg /requests`, then reads the foreground PID again. It returns a `KeepAwakeSample(bool Foreground, bool InDisplay, bool InSystem)`, where `Foreground` is true only if both reads equal the game PID. The probe also appends each sample to a list. The predicate is `IsHeldWhileForeground(sample)`, which is `Foreground && InDisplay && InSystem`, so background samples never end the wait. Catch the `TimeoutException` and fail with `DescribeMissingEvidence(samples)`: either "the game window never became foreground on this runner" or "foreground, but the request was missing (DISPLAY=<bool>, SYSTEM=<bool>)", the latter using the last foreground sample.
  4. `Assert.True(game.CloseMainWindow())`, then bound the game exit wait to about 30 seconds (`await game.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(30), token)`), so a hung close cannot consume the whole xUnit timeout before artifacts are written. Then `await process.WaitForExitAsync(...)` for the launcher. Parse `powercfg /requests` and assert the exe is listed under neither `DISPLAY:` nor `SYSTEM:`.
  - Put the user32 P/Invokes (`GetForegroundWindow`, `GetWindowThreadProcessId`, `SetForegroundWindow`) as private members of the test class.
- [ ] Add `ElevatedWindowsFactAttribute : FactAttribute` nested in the same file. It sets `Skip` unless `OperatingSystem.IsWindows()` is true and `new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)` holds. Skip reason: `"powercfg /requests needs an elevated Windows session."`
- [ ] Add pure `internal static` helpers to the test class:
  - `ParsePowerRequests(string output, int exitCode)`: returns `IReadOnlyDictionary<string, IReadOnlyList<string>>`. It maps each header line ending in `:` (`DISPLAY`, `SYSTEM`, ...) to the non-`None.` lines that follow it. It throws `InvalidDataException` if `exitCode != 0`, or if the `DISPLAY` or `SYSTEM` header is missing. Without this, a failed or non-elevated run would read as "no request held". The parser intentionally supports only the en-US output produced by the GitHub-hosted Windows runner; localized empty-section markers fail as unproven output instead of being guessed.
  - `IsHeldWhileForeground(KeepAwakeSample)` and `DescribeMissingEvidence(IReadOnlyList<KeepAwakeSample>)`, as above.
- [ ] Add `[Trait("Category", "E2E-Support")] public sealed class DisplayKeepAwakeSmokeTestsSupport` in the same file, following `DefaultSkinFirstRunSmokeTestsSupport` (`DefaultSkinFirstRunSmokeTests.cs:262`):
  - **Parser, good listing:** canned output with the game under `DISPLAY:` and `SYSTEM:`, `None.` under the other sections, and one unrelated `[DRIVER]` entry. The game must appear in exactly those two sections.
  - **Parser, malformed:** the admin-privileges error text with exit code `1`, and output that has no `SYSTEM:` header with exit code `0`. Both must throw.
  - **Background then active:** for `[bg(held), bg(none), fg(held)]`, `IsHeldWhileForeground` is false, false, true. A background sample never passes, even when the request is listed.
  - **Background only:** `DescribeMissingEvidence([bg(none), bg(held)])` mentions "never became foreground".
  - **Foreground, request missing:** `DescribeMissingEvidence([bg(none), fg(DISPLAY only)])` mentions "DISPLAY=True, SYSTEM=False".

## 4. Local verification (macOS dev box)

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~DisplayKeepAwake|FullyQualifiedName~BaseGameTests|FullyQualifiedName~ResultStageTests"`. The wiring tests pass. The Windows API test shows **Skipped** on macOS.
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` (full suite, no new failures).
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true` (the new support tests pass).
- [ ] `dotnet format --verify-no-changes`
- [ ] Commit (`fix: keep the Windows display awake while the game is active`), push and mark the PR ready. The Windows build is compiled by CI (`build-and-test-windows`, `gameplay-e2e-windows`).

---

## E2E Acceptance Criteria (automated, agent-run)

The new game code is Windows-only, so Windows is the acceptance platform. A1 to A3 are CI gates on the PR head. A4 is agent-run through the MCP on a Windows host, and is not a CI gate. A5 is the ticket's macOS check, which involves no code. No item needs a person to look or sign off.

- [ ] **A1: unit tests on Windows CI.** In the `build-and-test-windows` run, the `test-results-windows` TRX (`gh run download <run-id> -n test-results-windows`) reports `SetThenClear_OnWindows_ShouldReturnHeldDisplayAndSystemRequest` with `outcome="Passed"`, not `NotExecuted`. Both `BaseGameTests` wiring tests pass on the Windows and macOS jobs.
- [ ] **A2: offline render mode and E2E smokes unchanged.** `gameplay-e2e-windows` passes `Category=E2E` (gameplay AutoPlay smoke plus the `dtx-video` offline render smoke) and `Category=E2E-Support` (including the new `DisplayKeepAwakeSmokeTestsSupport` tests), with no runtime workflow warning that a test passed only on retry. The macOS job's `Category=AudioE2E` run passes. Check with `gh pr checks <pr>`, inspect the job annotations/log for a Flaky E2E `Passed only on retry` warning (ignoring the workflow script text echoed before execution), or confirm the artifact has no `TestResults/e2e/retry` directory.
- [ ] **A3: the real request on Windows CI.** In the `gameplay-e2e-windows` TRX, `ActiveGameWindow_ShouldHoldDisplayAndSystemRequest_AndLeaveNoneAfterExit` reports `outcome="Passed"` (not skipped, which shows the runner is elevated). The test passes only after a sample where the game was in front on both reads and `DTXMania.Game.Windows.exe` was listed under `DISPLAY:` and `SYSTEM:`, and after a valid post-exit listing with neither entry. So `Passed` is itself the positive evidence, and no log line needs reading. If it fails with "never became foreground", the hosted runner cannot give the game focus. Report that on the PR and on HPA-1118; do not weaken the test or count A4 as the proof.
- [ ] **A4: real idle timeout, menus, play and deactivate on the Windows kit PC (agent-run through the MCP and an elevated PowerShell; not a CI gate).** If the kit PC is not available, leave A4 open; do not tick it from other evidence. Rules for the whole run: the agent sends **no OS keyboard or mouse input**. `game_send_key` goes through the game API's injected input, so it does not reset the Windows idle timer. Get the game PID from `processId` in `GET <DTXMANIA_API_URL>/health` (no API key needed). The MCP and `GameProcessDriver` report the `dotnet run` launcher's PID instead.
  1. **Record the settings.** Save the output of `powercfg /query SCHEME_CURRENT SUB_VIDEO VIDEOIDLE` (the display timeout T) and `powercfg /requestsoverride`. The override list must not name `DTXMania.Game.Windows.exe`. If T is longer than 2 minutes, temporarily run `powercfg /change monitor-timeout-ac 1` (so T = 60 s), and restore the recorded value in a `finally`.
  2. **Start the display-state watcher** (script below) before launching the game: `Start-Process powershell -ArgumentList '-STA','-File',"$env:TEMP\Watch-DisplayState.ps1",'-Log',"$env:TEMP\display-state.log"`. It logs one `<ISO time> display=<on|off|dimmed>` line per change, from Windows' `GUID_CONSOLE_DISPLAY_STATE` notification. It never takes focus.
  3. **Menu.** `game_launch`, wait for `Title` with `game_get_state`, read the health PID, and `AppActivate` it. `game_send_key` Enter to reach `SongSelect`. Confirm `powercfg /requests` lists the exe under `DISPLAY:` and `SYSTEM:`, and take a `game_screenshot`. Note the time, then wait T + 60 s with no input. The log must have no `display=off` or `display=dimmed` line after that time, and `game_get_state` must still answer `SongSelect`.
  4. **Play.** Before this step, turn on AutoPlay or NoFail through Config with `game_send_key`, so a chart with no hits plays to its end. Start a chart longer than T + 90 s, then confirm `Performance`, the `powercfg` listing and a screenshot. Wait T + 60 s with no input. Again the log must have no off or dimmed line after the mark, and `game_get_state` must still report `Performance`.
  5. **Deactivate.** Start `notepad` and `AppActivate` it. Within 2 s the game is no longer listed in `powercfg /requests`. `AppActivate` the game PID and confirm both entries return.
  6. **After exit.** Call `(Get-Process -Id <health PID>).CloseMainWindow()` and wait for the process to exit. `powercfg /requests` lists the exe nowhere. Note the time and wait T + 60 s with no input. The log must now show a `display=off` line (or `dimmed` then `off`) after that time, which shows normal sleep returns. Then stop the watcher and restore T.
  - Watcher script, saved as `$env:TEMP\Watch-DisplayState.ps1` (verification tooling only; not committed):
    ```powershell
    param([string]$Log)
    Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Windows.Forms;

    public sealed class DisplayStateWatcher : Form
    {
        [DllImport("user32.dll")]
        private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerBroadcastSetting { public Guid PowerSetting; public int DataLength; public int Data; }

        private static Guid _consoleDisplayState = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");
        private readonly string _log;

        public DisplayStateWatcher(string log)
        {
            _log = log;
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterPowerSettingNotification(Handle, ref _consoleDisplayState, 0);
        }

        protected override void WndProc(ref Message m)
        {
            // WM_POWERBROADCAST / PBT_POWERSETTINGCHANGE; Data: 0 off, 1 on, 2 dimmed.
            if (m.Msg == 0x0218 && m.WParam.ToInt32() == 0x8013)
            {
                var s = (PowerBroadcastSetting)Marshal.PtrToStructure(m.LParam, typeof(PowerBroadcastSetting));
                var state = s.Data == 0 ? "off" : s.Data == 1 ? "on" : "dimmed";
                File.AppendAllText(_log, DateTime.Now.ToString("o") + " display=" + state + Environment.NewLine);
            }
            base.WndProc(ref m);
        }
    }
    '@
    [System.Windows.Forms.Application]::Run([DisplayStateWatcher]::new($Log))
    ```
- [ ] **A5: macOS regression check (no code).** On the PR branch: `game_launch`, wait for `Title` with `game_get_state`, and read the game PID from `processId` in `curl -s <DTXMANIA_API_URL>/health`. Confirm `pmset -g assertions` shows `PreventUserIdleDisplaySleep named: "DTXMania.Game.Mac using SDL_DisableScreenSaver"` for that PID. End the game process. During planning `SIGTERM` did not end it within about 7 s, so `kill -9 <health PID>` is fine; the OS drops the assertion with the process. Then confirm the game's entry is gone.
- [ ] Post the A1 to A5 evidence on the PR and on HPA-1118: TRX lines, check URLs, `powercfg` excerpts (`/query` for T, `/requestsoverride`, `/requests`), the `display-state.log` lines around each mark, and `pmset` excerpts. If A4 could not run, say so.
