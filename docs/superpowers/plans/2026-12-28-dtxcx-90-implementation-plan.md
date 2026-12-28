# DTXCX-90 Implementation Plan: CX Neon drum mapping screen

- **Plane:** [DTXCX-90](https://app.plane.so/cwchanap/browse/DTXCX-90/)
- **Spec:** [../specs/2026-12-28-dtxcx-90-design.md](../specs/2026-12-28-dtxcx-90-design.md)
- **Scope:** one PR, the same one that holds this plan.
- **Prerequisites:** none. DTXCX-88, 89 and 91 can be built at the same time, in any order.

## Shared files this PR touches

Entries are only added; nothing shared changes its behaviour. The details are in the spec's shared file table.

- `System/Theme.ini`, `System/README.md`, `tools/README.md`
- `TexturePath.cs`, `NeonIconCells.cs` (also in PR #312)
- `tools/skingen/`: `generate_source.py`, `skingen.py`, `manifest.json`, `test_skingen.py`
- Tests: `TexturePathTests`, `CxNeonPackTests`, `NeonSkinMock`

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, sizes, colours and texts come from pure functions, and the draw code only carries them out.

### Task 0: Before captures

- [ ] Capture the drum mapping page for A3 on the NX skins from commit `77a83299` and from the commit this branch starts from, so that a difference already on `main` is not blamed on this PR.

### Task 1: Art and opt-in

- [ ] New `skingen` module for the `drumkit_neon_*` files in spec section 5. Shapes and colours come from `Mapping-States.html` and the added mockups. Change no existing file in `System/Graphics/`.
- [ ] Register them everywhere the Neon files are listed by screen: `manifest.json`, `TexturePath`, the always-redrawn prefixes in `generate_source.py`, the code-drawn list of `skingen.py prompts`, `TexturePathTests` and `NeonSkinMock`.
- [ ] Name the `Reset` and `Edit` cells in `NeonIcon`. If PR #312 is merged first, `Edit` is already there.
- [ ] `System/Theme.ini`: add `DrumConfig.Layout=neon`. Update `System/README.md` and `tools/README.md`.
- [ ] Tests: pack and `skingen` tests; the shipped CX Neon theme selects the new layout; the layout is `classic` for an empty theme, a missing key and an unknown value.

### Task 2: Areas and layout

- [ ] `DrumConfigAreas` with the classic instance first. Move the stage's click and hover tests to it, and let `DrumBindingList` lay chips out in a given area with given chip sizes. No visible change yet: the existing `DrumConfigStage`, `DrumBindingList` and `DrumKitLayout` tests pass with their numbers unchanged.
- [ ] `DrumConfigNeonLayout` and the Neon instance, measured from the mockups at 1280x720: rows, summary cells, plate, chips, kit pieces, reset and gear.
- [ ] Tests:
  - All ten rows, the ten badges, plate, status line, header texts and footer stay on the screen and do not overlap.
  - The middle of each pad picture and of each drum on the scaled kit gives its own lane. The left pedal is one of them.
  - Row summary for no binding, only keys, only notes, one of each, several of each, and a binding that is neither key nor note. Only the first of these is unbound.
  - Plate chips: one, as many as fit, more than fit with the first, middle and last one focused. The focused chip and its controls are always inside the plate, and `+N` counts the rest.
  - The longest key name, a three-digit note with velocity 127, and a long device name stay in their boxes.
  - The longest status messages, with the longest pad names, fit on their line.

### Task 3: View and stage

- [ ] `NeonDrumConfigView`: load everything or nothing, draw one frame from `DrumConfigView`, release all on deactivation.
- [ ] `DrumConfigStage`: try the view on activation when the theme asks for it, otherwise or on failure take today's path. Choose the layout before a batch is begun. Take pad names and the idle text from the active layout. Input, capture and edits stay as they are. Make the batch and the classic renderer in overridable methods, so that the tests below can activate the stage without a device.
- [ ] Tests, with the real activation and no device:
  - Existing `DrumConfigStage*` tests pass unchanged on the classic path.
  - The input table in spec section 4, once per layout: every row and column.
  - On Neon: a click on a row and on a kit piece listens; a key cap or note selects without listening; plate chips and controls edit the right binding, also the second and third one; pencil, back arrow, gear and round arrow do their part. Clicks at the classic positions of moved controls do nothing. While listening, each of these clicks does what spec section 4 says.
  - Kit, plate and row show the same lane after each way to select one. With reset focused, none is selected.
  - A move that empties another pad flags that pad and names it in the message. Binding it again removes the flag. Losing one of two bindings does not flag it.
  - Each missing `drumkit_neon_*` or shared file, a missing font, or a font loaded at another size gives the classic page with nothing left held.
  - Changing the skin between two activations changes the layout both ways. Activating and deactivating twice leaves no reference behind.
- [ ] Device test (`[GraphicsFact]`): the view draws the two original mockup states, the four added ones, a Japanese device name and no device, without leaving an open batch or a changed render target. Only when an environment variable is set, it also writes these frames as PNG files for A2 and A4.

### Task 4: E2E

- [ ] New `NeonDrumMappingSmokeTests` on the bundled skin. It is a file of its own, so that the parallel tickets do not edit the same one. Bind a second key to a pad, go back to Config, read the binding from `config.db`, then open the page again and capture it. Then bind by simulated pads only and leave with the left cymbal. Save pictures of browsing and listening to the artifacts, and assert that the log has no "unavailable" line for the Neon drum mapping screen. The existing `DrumMappingStageSmokeTests` stay on the test skin and cover the classic page.

### Task 5: Final gates

- [ ] Merge the latest `main`. In the shared files keep the entries of both sides, then run `skingen` again instead of merging its output by hand.
- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [ ] The new device test with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips it
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, and both drum mapping smoke test classes against the running game
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"`, `python3 tools/skingen/skingen.py validate` and `python3 tools/skingen/skingen.py prompts`, with no uncommitted change left in `PROMPTS.md`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough.

**Setup.** Build a sandbox with `E2EFixtureBuilder` and `useBundledDefaultSkin: true`, seed the API key and port to match the MCP server, seed the mockup's MIDI notes as config rows (as in `MidiGameplaySmokeTests`), and start the game with `DTXMANIA_APPDATA_ROOT` pointing at the sandbox and `DTXMANIA_ENABLE_SIMULATED_MIDI=1`. Check `skinPath` in `game_get_state` first. Keys go through `game_send_key`, pads through simulated MIDI on the same game API, captures through `game_screenshot`.

**Mouse.** This page ignores `game_click` (see the spec's non-goals). A script moves and clicks the real pointer in the game window, for example with `xdotool` under Xvfb. The old build needs this too.

**What proves a state.** `game_get_state` reports the stage but not the selected pad or the bindings. Captures show the selection. Bindings are read from the sandbox's `config.db` after leaving the page.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Select, capture, cancel, hit test, persistence, reset | On CX Neon, enter from Config through its menu. Select a pad on the kit and another in the list. Add a key and a note to one pad, set the note's velocity, remove one binding. Start another listen and cancel it. Hit three bound pads, two of them together. Leave, open the page again, then restart the game and open it once more. Reset and confirm. Return to Config | After each selection kit, plate and row show the same pad. The cancelled listen changes nothing. Each hit lights its own pad and row, with the right readout. Bindings and velocity are the same after reopening and after the restart, on screen and in `config.db`. After the reset the ten default keys are back and there are no notes or thresholds. Back lands on Config |
| A2 | Visual parity with the mockups | The device test's frames, next to and laid over the two original and four added mockups scaled to 1280x720. Then the same six states captured in the running game | Header, kit, badge, rows, cells, plate, chips, status line, prompt and footer are within 3 px of the mockup, in the same order and colours. Where originals and added mockups differ, the added ones count. Not compared: stage picker and text lean. Selected row, focused chip, focused reset and focused prompt button are easy to tell from the rest. No clipped text, stretched art or overlap |
| A3 | NX skins unchanged | On the `77a83299` build and on the PR build, with the same bindings: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched in Config. On each NX visit capture browsing, a hit, listening, an unbound pad and the prompt, and click the middle of every kit piece, row and chip control. Repeat with the default NX skin | Labels, row highlights, hit colours and positions on both NX visits match the old build pixel for pixel, apart from differences `main` already had, which the PR lists. Every click has the same effect on both builds. A pad bound on one skin works on the other |
| A4 | Japanese, Latin and long names | The device test's frames with a Japanese, a mixed and an 80-character device name and with no device. In the game: a pad with a long key name, and one with more bindings than fit | No `*` or empty boxes. Long names are narrowed or cut inside their box and never touch the game's name or the gear. The focused binding is always visible, and `+N` counts the hidden ones |
| A5 | Drum input while browsing and while listening | With simulated MIDI only: move with the toms, start with a cymbal, bind one pad, leave with the left cymbal. Start again and cancel with the left cymbal. Start with Enter and hit the left cymbal. Then move a pad's only note to another pad and give it a new one. Cancel one listen with Escape and one with a right click. Focus reset and hit a cymbal; open the prompt with Enter, hit every pad, then cancel once with the keyboard and once with the mouse, and confirm once with each | Every cell of the spec's input table behaves as listed. The pad that lost its last binding turns red with `UNBOUND`, the message names it, and the flag goes when it is bound again. Pads neither open nor answer the prompt. The listening captures match `DTXCX-90-Listening.png`, and the prompt line is complete |
| A6 | Clicks match the picture | With the real pointer on CX Neon: the middle and the edges of each pad picture, row, key cap, note, plate chip and control, pencil, back arrow, gear and round arrow. Repeat a sample in a window that is not 16:9 | Each click acts on what is drawn under the pointer, and empty space does nothing |
| A7 | A skin with missing art gets no Neon layout | CX Neon with one `drumkit_neon_*` file removed, then with one shared file removed | The classic page shows and works, and the log has one line that names the file |
| A8 | No regression | Task 5 gates | All green, apart from failures that also happen on `main` in the same environment |
