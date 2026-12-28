# DTXCX-89 Implementation Plan: CX Neon title screen

- **Plane:** [DTXCX-89](https://app.plane.so/cwchanap/browse/DTXCX-89/)
- **Spec:** [../specs/2026-12-28-dtxcx-89-design.md](../specs/2026-12-28-dtxcx-89-design.md)
- **Scope:** one PR. Implementer Sonnet, reviewer Opus.
- **Prerequisites:** none. DTXCX-88, 90 and 91 can be built at the same time, in any order.

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, sizes and colours come from pure functions, and the draw code only carries them out.

### Task 0: Before captures

- [x] Capture Title for A3 from commit `77a83299` and from the commit this branch starts from, so that a difference already on `main` is not blamed on this PR.

### Task 1: Art, fonts and opt-in

- [x] New `skingen` module for the four `2_neon_*` files in spec section 4, with shapes and colours from `Title.html` and sizes from `Title.png`. Change no existing file in `System/Graphics/`.
- [x] Register them everywhere the Neon files are listed by screen (the shared file table in the spec).
- [x] Add Kanit Black at 22 and 26 pt.
- [x] `System/Theme.ini`: add `Title.Layout=neon` and keep all existing keys. Update `System/README.md` and `tools/README.md`.
- [x] Tests: pack, font mapping and `skingen` tests; the shipped CX Neon theme selects the new layout; the layout is `classic` for an empty theme, a missing key and an unknown value.

### Task 2: Layout

- [x] `TitleNeonLayout` as in spec section 3, at 1280x720.
- [x] Tests:
  - Each label fits between its icon and the chevron, focused and not.
  - Each hit area covers its button in both states, and no two overlap.
  - Buttons, footer and version overlap neither each other nor the notification banners.
  - A long prerelease version stays inside the footer's empty middle.

### Task 3: View and stage

- [x] `NeonTitleView`: load everything or nothing, draw for a focused index, release all on deactivation.
- [x] `TitleStage`: try the view on activation when the theme asks for it, otherwise or on failure take today's path. Split the drawing as in spec section 2, and let the mouse input ask one function for an entry's area. The font of the notifications is still loaded on Neon.
- [x] Tests, with the real activation and no device:
  - Existing `TitleStage*` tests pass unchanged on the classic path.
  - Each missing `2_neon_*` or shared file, a missing font, a font loaded at another size, or a pad sheet whose pixels cannot be read gives the classic menu with nothing left held.
  - On Neon, hover and click at each button select it, and the gaps and the old NX rows do nothing. On classic, today's rows do.
  - Changing the skin between two activations changes the layout both ways.
  - The quit prompt and both notifications keep their input priority on Neon.
  - Activating and deactivating twice leaves no reference behind.
- [x] Device test (`[GraphicsFact]`): the view draws each focused index without leaving an open batch or a changed render target.

### Task 4: E2E

- [x] New `NeonTitleSmokeTests` on the bundled skin. It is a file of its own, so that the parallel tickets do not all edit `NeonSongSelectSmokeTests`. It starts the game with `E2EGameLaunch` and `E2EStageHelpers`, as `ConfigPadEditSmokeTests` does. Keys, then simulated pads: CONFIG opens Config and Back returns to Title; EXIT and then cancel stays on Title; GAME START opens song select. Save a picture of Title to the artifacts, and assert that the log has no "unavailable" line for the Neon title screen.

### Task 5: Final gates

- [x] Merge the latest `main`. In the shared files keep the entries of both sides, then run `skingen` again instead of merging its output by hand.
- [x] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [x] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [x] The new device test with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips it
- [x] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, and `NeonTitleSmokeTests` against the running game
- [x] `python3 -m unittest discover -s tools/skingen -p "test_*.py"`, `python3 tools/skingen/skingen.py validate` and `python3 tools/skingen/skingen.py prompts`, with no uncommitted change left in `PROMPTS.md`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough.

**Setup.** Build a sandbox with `E2EFixtureBuilder` and `useBundledDefaultSkin: true`, seed the API key and port to match the MCP server, bind the pads as in `NeonSongSelectSmokeTests`, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at the sandbox and `DTXMANIA_ENABLE_SIMULATED_MIDI=1`. Check `skinPath` in `game_get_state` first. Keys go through `game_send_key`, pads through simulated MIDI on the same game API, captures through `game_screenshot`.

**Mouse.** Title ignores `game_click` (see the spec's non-goals). For A4 and the banner in A6, a script moves and clicks the real pointer in the game window, for example with `xdotool` under Xvfb. The old build needs this too.

**Focus.** `game_get_state` does not report the focused entry. Captures show it, and the screen that opens proves it.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Navigate all three entries | On CX Neon, once with keys and once with pads: move down and up through all entries, past both ends. Open CONFIG and go back. Open EXIT and cancel. Open GAME START. Run `NeonTitleSmokeTests` | A capture after each move shows exactly one bright button, the expected one. CONFIG opens Config and Back returns to Title. EXIT shows the quit prompt, and cancelling leaves the game running on Title. GAME START opens song select. The test passes |
| A2 | Visual parity with the mockup | Title with GAME START focused, next to and laid over `Title.png` scaled to 1280x720, and against `Title.html` (press 2). One more capture each with CONFIG and EXIT focused | Drummer crop, wordmark, buttons, labels, icons, arrows, footer line, pads and bright panel are within 3 px of the mockup, in the same colours. The right side of the picture is free. Not compared: stage picker, round-arrow button and its divider, version, text lean. With the other entries focused, the bright button has the same shape and its icon and text are easy to read. No clipped text, stretched art or overlap |
| A3 | NX skins unchanged | On the `77a83299` build and on the PR build: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched in Config. Capture Title with each entry focused, several frames each because the cursor flashes, and compare the closest pair. Repeat with the default NX skin | Backdrop, menu position, cursor and version line on both NX visits match the old build pixel for pixel, apart from differences `main` already had, which the PR lists. The Neon menu shows on CX Neon only |
| A4 | Clicks match the picture | With the real pointer, on CX Neon and on GALAXY WAVE JPN: hover and click the middle and both ends of each entry as drawn, and a gap between two Neon buttons. Repeat on CX Neon in a window that is not 16:9 | Hover focuses the entry under the pointer, and a click opens it. The gap does nothing. Mouse, keys and pads all focus the same entry in the same place |
| A5 | A skin with missing art gets no Neon layout | An NX skin copy without its `2_*` files, on the starting commit and on the PR build; then CX Neon with one `2_neon_*` file removed | The NX copy is identical on both builds. CX Neon shows the classic menu and logs one line |
| A6 | Notifications and exit behaviour | On CX Neon: a pending crash report from the sandbox, its panel opened by clicking the banner and closed with Escape. Then Escape on the menu, cancel, Escape again and QUIT. The update notification is covered by the unit tests in Task 3, because it needs a real release on Windows | Banner, panel and prompt draw on top of the menu and are fully readable. Escape closes only the panel, then opens the prompt. QUIT ends the process normally |
| A7 | Text | Inspect the captures of A2 and A6 at full size | No `*` or empty boxes, no clipped letters. The version equals the build's. Title shows no song or player text, so the ticket's check with Japanese and long names has nothing to act on here |
| A8 | No regression | Task 5 gates | All green, apart from failures that also happen on `main` in the same environment |
