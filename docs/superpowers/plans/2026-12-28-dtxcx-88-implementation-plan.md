# DTXCX-88 Implementation Plan: CX Neon startup screen

- **Plane:** [DTXCX-88](https://app.plane.so/cwchanap/browse/DTXCX-88/)
- **Spec:** [../specs/2026-12-28-dtxcx-88-design.md](../specs/2026-12-28-dtxcx-88-design.md)
- **Scope:** one PR.
- **Prerequisites:** none open. DTXCX-89, 90 and 91 may be built at the same time; spec section 7 lists the files they share with this one.

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, texts and fractions come from pure functions, and the draw code only carries them out. Commit Task 1 on its own, so that the move can be reviewed apart from the new screen.

### Task 0: Before captures

- [x] Capture the NX reference for A4 from commit `77a83299`, and the CX Neon loading screen from the commit this branch starts from, for A6.

### Task 1: Shared progress bar

- [x] Move the bar drawing of the loading screen to `NeonProgressBar` in `Lib/Stage/Neon/` and use it there (spec section 5).
- [x] Tests: the loading screen's existing layout and view tests pass; the slant keeps the bar's own middle in place; empty, partly filled and full bars at both widths.

### Task 2: Art and opt-in

- [x] `tools/skingen/neon_startup.py` draws the three `1_neon_*` files from `Startup.html`. Keep the mockup's drum as a source picture. Treat the new prefix like the other Neon prefixes in `generate_source.py` and `skingen.py`. Change no existing file in `System/Graphics/`.
- [x] Register the files in `manifest.json`, `TexturePath`, `NeonSkinMock` and `TexturePathTests`.
- [x] `System/Theme.ini`: add `Startup.Layout=neon` and keep all existing `Startup.*` keys. Update `System/README.md` and `tools/README.md`.
- [x] Tests: pack and `skingen` tests; the shipped CX Neon theme selects the new layout; the layout is `classic` for an empty theme, a missing key and an unknown value.

### Task 3: Content and layout

- [x] `NeonStartupContent` and `StartupNeonLayout` as in spec sections 3 and 4, measured from `Startup.html` at 1280x720.
- [x] Tests:
  - Each phase gives its status text, step number and bar fraction; `Ready` is a full bar.
  - The song step before the choice is known, during a scan, while storing, and with the saved library.
  - Folder, file and chart count from a scan report; the count stays while results are stored, although those reports carry other totals; no detail line outside a scan.
  - Long and mixed Japanese and Latin names stay left of the chart count.

### Task 4: View and stage

- [x] `NeonStartupView`: load everything or nothing, release all on deactivation.
- [x] `StartupStage`: try the view on activation when the theme asks for it, otherwise or on failure take today's path. Keep the last scan report as data, and let the song worker report whether it scans or uses the saved library. Load the classic fonts only on the classic path. Phases, library work, cache fallback and the transition stay as they are.
- [x] Tests, which run the real activation and deactivation without a device:
  - Existing `StartupStage*` tests pass unchanged on the classic path.
  - Each missing `1_neon_*` or shared file, a missing font, or a font loaded at another size gives the classic layout with one log line and nothing left held. A failed draw does the same.
  - With the view active, the phases run in the same order, and Title is requested once: after a scan, with the saved library, with no songs, and when the scan fails.
  - After activation and before any update, the view already has its content.
  - Activating and deactivating twice leaves no reference behind.

### Task 5: E2E

- [x] Extend `NeonSongSelectSmokeTests`, which already starts the game cold and plays to Result: assert that the log says the Neon startup screen drew its first frame, and has no "unavailable" line for it. Do not poll for a startup step, because the test library scans too fast. The theme test in Task 2 covers that the layout is asked for.

### Task 6: Final gates

- [x] Merge the latest `main`. In the shared files keep the entries of both sides, then run `skingen` again instead of merging its output by hand.
- [x] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [x] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [x] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI and macOS skip them
- [x] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`
- [x] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` and `python3 tools/skingen/skingen.py validate`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough.

**Setup.** Build a sandbox with `E2EFixtureBuilder`, seed the API key and port to match the MCP server, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at it. A small script acts as the MCP client: from launch on, it calls `game_get_state` and `game_screenshot` in a loop until the stage is Title. It sends no input. The API answers about one second after launch, usually while step 03 is showing.

**Library.** About 3,000 generated songs with two charts each, which took 10 to 12 seconds to scan in a cloud container. Spread among them: titles, folders and files in Japanese, in mixed Japanese and Latin, and with 80 or more characters. Enough of them that several show up in the captures.

**A true second start.** Give all files and folders of the library an old change date before the first start. Otherwise the game counts freshly generated files as changed and scans everything again. With old dates, the second start took about 3.5 seconds on today's `main`.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Progress during the scan, then Title | Cold start with the library, captured from launch to Title | `Scanning songs`, `07 / 10` and a bar at 70%. File name and chart count change between captures, and the count never falls. Title appears without input |
| A2 | Second start | Start again with the same data | Clearly faster than A1. `Loading saved songs` shows, with no file name or chart count. Title appears without input, and song select has the same songs |
| A3 | Visual parity with the mockup | A scan capture next to and laid over `Startup-with-scan-details.png`, both at 1280x720 | Logo, drum, ring, status, step, bar, detail line and version are within 3 px of the mockup, in the same colours. Not compared: angle of the arcs, file name, count, stage picker button. No clipped text, stretched art or overlap |
| A4 | NX skins unchanged | On the `77a83299` build and on the PR build, with the same library and a real NX skin (GALAXY WAVE JPN): cold start to Title; then CX Neon, then NX again, chosen in Config with a restart after each | Background, log, status text and bar are at the same places in the same style on both builds, compared at the same phase; only counts, file names and the bar's timed length may differ. No capture with an NX skin shows Neon art. The Neon layout shows on CX Neon only |
| A5 | Missing art | An NX skin copy without its `1_*` files, on the starting commit and on the PR build; then the bundled CX Neon with one `1_neon_*` file removed, so that no skin has it | The NX copy looks the same on both builds. CX Neon shows the classic layout, logs one line and reaches Title. A copied skin that lacks a file is not this case: it gets the bundled file |
| A6 | Loading screen did not change | CX Neon loading screen for one song on the starting commit and on the PR build, compared at the same bar length | Bar and strip are identical |
| A7 | Long and Japanese names | The captures of A1 that show these names | Names are readable, narrowed or cut with an ellipsis, and do not touch the chart count. No `*` or empty boxes |
| A8 | No regression | Run `NeonSongSelectSmokeTests` and the Task 6 gates | All green, apart from failures that also happen on `main` in the same environment |
