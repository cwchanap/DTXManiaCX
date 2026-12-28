# DTXCX-91 Implementation Plan: CX Neon config screen

- **Plane:** [DTXCX-91](https://app.plane.so/cwchanap/browse/DTXCX-91/)
- **Spec:** [../specs/2026-12-28-dtxcx-91-design.md](../specs/2026-12-28-dtxcx-91-design.md)
- **Scope:** one PR. Implementer Sonnet, reviewer Opus.
- **Prerequisites:** none. DTXCX-88, 89 and 90 can be built at the same time, in any order.

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, sizes, colours and texts come from pure functions, and the draw code only carries them out.

### Task 0: Before captures

- [x] Capture Config for A3 from commit `77a83299` and from the commit this branch starts from, so that a difference already on `main` is not blamed on this PR.

### Task 1: Art and opt-in

- [x] New `skingen` module for the `4_neon_*` files in spec section 5, with shapes and colours from `Config-Edit.html` and sizes from the two pictures. Change no existing file in `System/Graphics/`.
- [x] Register them everywhere the Neon files are listed by screen (the shared file table in the spec).
- [x] `System/Theme.ini`: add `Config.Layout=neon` and keep all existing `Config.*` keys. Update `System/README.md` and `tools/README.md`.
- [x] Tests: pack and `skingen` tests; the shipped CX Neon theme selects the new layout; the layout is `classic` for an empty theme, a missing key and an unknown value.

### Task 2: Content and layout

- [x] `NeonConfigContent` and `ConfigNeonLayout` as in spec sections 2 and 3, at 1280x720.
- [x] Tests:
  - The row window for the first, fourth, a middle and the last row of 9 and 30 settings, and for wrapping past both ends. The focused row is always visible, and the position bar matches.
  - Every real setting gives a row: arrows for a value, `>` for one that opens something, and the folder count of Song Folders. Names equal the classic ones.
  - Focus on the categories: no bright row and no help line. Exit: no rows.
  - Editing changes only the value box, its arrows and the footer.
  - The longest real names and values, and an 80-character mixed Japanese and Latin skin name, stay clear of each other. The longest help text fits in two lines.
  - Status line, rows, help line and footer do not overlap.

### Task 3: View and stage

- [x] `NeonConfigView`: load everything or nothing, draw one frame of content, release all.
- [x] `ConfigStage`: choose the layout on activation and after each skin change. Pop-up panels draw on top of both layouts.
- [x] The Neon view and content reuse `NeonViewArt`, `NeonFontSet`, `NeonCanvas` and `NeonTextSlot`; nothing of them is copied.
- [x] Order of the Drums settings by layout, and Tab, as in spec section 4.
- [x] Tests, with the real activation and no device:
  - Existing Config tests pass unchanged on the classic path, including the fixed setting order. On Neon only Drum Key Mapping moves.
  - A missing `4_neon_*` or shared file, a missing font, or a font loaded at another size gives the classic layout, one log line and nothing left held.
  - Skin changes classic to Neon to classic, by direct Left/Right and during an edit: the layout follows, the focus stays on the Skin row, no value changes, and the old view's references are gone. A failed change keeps skin and layout.
  - On both layouts: raise, lower, stop at both limits, leave the edit with Enter and with Escape, toggle with one hit, direct Left/Right.
  - Tab on Neon: from System, Drums and Exit, with the focus on categories and rows; ignored during an edit, with a panel open, and when bound to a system action. On the classic layout Tab does nothing unless it is bound.
  - A skin change before the first visit to Drums leaves its list at the top; after a visit the focused setting is kept.
  - Activating and deactivating twice leaves no reference behind.
- [x] Device test (`[GraphicsFact]`): the view draws browsing, editing and Exit without leaving an open batch or a changed render target. A panel on top was checked in the running game instead (A6).

### Task 4: E2E

- [x] New `NeonConfigSmokeTests` on the bundled skin. It is a file of its own, so that the parallel tickets do not all edit the same test. From Title into Config, with keys: change and restore one System and one Drums setting, one of them through an edit; open Drum Mapping and come back; leave to Title and check the stored rows. Save a browsing and an editing picture to the artifacts, and assert that the log has no "unavailable" line for the Neon config screen.
- [x] `ConfigPadEditSmokeTests` (pads only) stays as it is and must pass.

### Task 5: Final gates

- [x] Merge the latest `main`. In the shared files keep the entries of both sides, then run `skingen` again instead of merging its output by hand.
- [x] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [x] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [x] The new device test with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips it
- [x] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, and `NeonConfigSmokeTests`, `ConfigPadEditSmokeTests` and `DefaultSkinFirstRunSmokeTests` against the running game
- [x] `python3 -m unittest discover -s tools/skingen -p "test_*.py"`, `python3 tools/skingen/skingen.py validate` and `python3 tools/skingen/skingen.py prompts`, with no uncommitted change left in `PROMPTS.md`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough.

**Setup.** Build a sandbox with `E2EFixtureBuilder` and `useBundledDefaultSkin: true`, seed the API key and port to match the MCP server, bind the pads as in `ConfigPadEditSmokeTests`, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at the sandbox and `DTXMANIA_ENABLE_SIMULATED_MIDI=1`. Check `skinPath` in `game_get_state` first. Keys go through `game_send_key`, pads through simulated MIDI on the same game API, captures through `game_screenshot`.

**Expected values.** The `telemetry` part of `game_get_state` has the focused setting, its value and whether it is being edited. They are empty while the focus is on the categories. Captures are compared with them. Saved values are read from the sandbox's `config.db` after leaving Config.

**Skins.** Put GALAXY WAVE JPN, a copy of it without its `4_*` files, and a copy of CX Neon with a long mixed Japanese and Latin folder name into the sandbox's `System/` folder, so that the Skin setting lists them.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Change, save and restore settings | On CX Neon, once with keys and once with pads: from Title open Config, visit all categories, change Input Adjust and Scroll Speed, open Drum Mapping and come back, leave to Title. Open Config again, then restore both values. Once more, switch categories with Tab. Run `NeonConfigSmokeTests` | Each capture equals the telemetry. The new values are in `config.db` after leaving and on screen after reopening, and the old ones after restoring. Drum Mapping opens from the first Drums row and Back returns to Config. The test passes |
| A2 | Visual parity with the mockups | Drums with the first row focused against `Config.png`, and System with Input Adjust being edited against `Config-Editing.png`, side by side and laid over at 1280x720, and both against `Config-Edit.html` | Header, category picture and buttons, row size and spacing, value and arrow positions, framed value, footer caps, words and bright panel are within 3 px of the mockup, in the same colours. Not compared: the setting names, values and order, the vertical place of the rows in the editing picture (it has six rows, the game nine), the top right buttons, the position bar, help and status lines, text lean. No clipped text, stretched art or overlap |
| A3 | NX skins unchanged | On the `77a83299` build and on the PR build: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched with the Skin setting. On each NX visit capture the category list, the first, a middle and the last row of System and Drums, and an edit. Repeat with the default NX skin | Both NX visits match the old build pixel for pixel, apart from differences `main` already had, which the PR lists. The Neon layout shows on CX Neon only. Each change shows the new layout at once with the focus still on Skin, and all other settings in `config.db` are the same before and after |
| A4 | Editing | On CX Neon and on GALAXY WAVE JPN: edit Input Adjust up, down and to both limits, leave with Enter and with Escape; change it with Left and Right without an edit; toggle VSync Wait with one press; edit a list setting past its end | Values and telemetry are the same on both skins. Numbers stop at the limits and lists wrap. Leaving an edit stays on the row. The Neon footer shows Increase and Decrease exactly while editing; the NX skin keeps its own look |
| A5 | Every setting is reachable | On CX Neon, step once through all System and Drums rows with a capture each, and past both ends | Telemetry names every setting of the classic list exactly once. The focused row is always fully visible, its value equals the telemetry and its help line is complete |
| A6 | Panels, import and exit | On CX Neon: open and close System Key Mapping and Song Folders. Start a song folder reload and an NX score import on a small folder. Leave with Exit and with Back | Panels are fully readable and return to the same row. The status line shows progress and result without touching the rows. Both exits return to Title |
| A7 | Japanese, mixed and long names | Select the CX Neon copy with the long mixed name. Capture the Skin row focused, while editing, and with another row focused | The Neon layout stays on. No `*` or empty boxes. The name narrows or ends in an ellipsis and does not touch the arrows or the setting's name |
| A8 | A skin with missing art gets no Neon layout | The GALAXY WAVE copy without `4_*` files, on the starting commit and on the PR build; then CX Neon with one `4_neon_*` file removed from the bundled `System` folder of the test build | The copy is identical on both builds. CX Neon shows the classic layout and logs one line |
| A9 | No regression | Task 5 gates | All green, apart from failures that also happen on `main` in the same environment |
