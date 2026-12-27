# DTXCX-98 Implementation Plan: By level and By artist tabs

- **Plane:** [DTXCX-98](https://app.plane.so/cwchanap/browse/DTXCX-98/)
- **Spec:** [../specs/2026-12-27-dtxcx-98-design.md](../specs/2026-12-27-dtxcx-98-design.md)
- **Scope:** one PR.
- **Prerequisites:** DTXCX-99 and DTXCX-100, both done. DTXCX-93 (Neon gameplay) touches other files and can run in parallel.

## Single-PR checklist

Write each task's tests first. Tasks are in order; each ends with a green unit suite and its own commit.

### Task 1: Folder builder

- [x] `SongGroupInfo` on `SongListNode`, and `SongGroupBuilder` with the level ranges, the artist rules and the view nodes (spec sections 2 and 3). One shared conversion of a chart's level to hundredths, used by `ChartLevelFormatter` too.
- [x] Tests:
  - The 24 ranges have no gap or overlap. 2.99, 3.00, 4.99, 5.00, 7.99, 8.00, 8.99, 9.00, 9.89, 9.90, 9.95 and 10.50 each land in the right folder, in both level notations (`#DLEVEL` 73 with a decimal part, and 735).
  - A song with 2.45, 4.80, 7.35 and 9.10 is in four folders with one chart each. One with 7.05 and 7.40 is in one folder with two.
  - A view node's charts, scores at each play speed and difficulty names belong together. Jacket and preview sound are those of the library's node, also when only an out-of-range chart declares them. The library's own node is unchanged.
  - Songs without a drum level stand at the level All Songs shows; a song without charts is left out.
  - Order of folders and songs; empty folders hidden; no more than five slots; a song listed twice in the tree counted once.
  - Artists: spaces and case merged, Japanese after Latin, blank and missing names in `Unknown Artist` at the end.

### Task 2: Shared browse state

Two commits, so that a regression can be told apart:

- [x] **2a:** Move All Songs navigation into `SongBrowseState` without changing behaviour. The nine test files that reach the moved fields by reflection change only how they set up and read them, through one shared helper; no expectation changes.
- [x] **2b:** Leaving a folder selects that folder, with its tests.

### Task 3: The two tabs

- [x] `SongSelectionTab.ByLevel` and `ByArtist` with cycling and names. Split the All Songs checks into "folder tab" and "All Songs", and fix the two filter checks from spec section 4.
- [x] Build the folders on first use, and again after a library change. Random, Back, the empty message, the preview picture and the breadcrumb work on the new tabs.
- [x] Header for seven tabs, in the same commit as the two tab values, because the Neon view looks up a cell for the active tab and fails without one: cells and headings, 79 px slots, labels under the icons, switch position and click areas (spec section 5).
- [x] One pure step function for both directions of the difficulty (spec section 3), used by the stage and `SongListDisplay`. `GetCurrentDifficultyChart` picks from the same slots, also without a drum level.
- [x] Renew a view node's scores when the library node has a new score map (spec section 3).
- [x] Icons: explicit cell for By artist in `NeonIcon`, six rows in `IsIconSheet` for song select (five for the other Neon screens), explicit tab-to-icon mapping for the classic strip.
- [x] Tests:
  - Tab and one floor tom go through all five tabs and back. Every `SongSelectionTab` value has a cell and a heading.
  - Header: five tabs run from x 833 to 1244; with seven, the visible edges of the first tab, the switch and the title keep apart, and so do the click areas; the middle slice of the tab art stays wider than 0; every label fits its slot; the highlight slides over five tabs. The existing overlap test stays green in this commit.
  - Open and leave a folder by key, pad and Back row. Escape at the top goes to the title.
  - With a filter active on All Songs: folders in the new tabs open, Back does not clear the filter, and the filter is still there on return.
  - Difficulty steps: cursor past the last chart, in both directions; with one chart the cursor stays, and there is no event and no sound.
  - Two charts with drum notes but no `#DLEVEL`, given in reverse file order: in both directions the step, the highlighted card, the score slot and the start request name the same file. The two existing tests that expect the first raw chart (`GetCurrentDifficultyChart_NoDrumCharts_…`, `ResolveEffectiveDifficultyIndex_NoDrumCharts_…`) change on purpose.
  - A score published after the folders are built: after moving away and back, the card, the record and the CLEARED count agree, at normal and at another play speed. The same without moving away.
  - Random at the top of a new tab, with "random from sub-boxes" off: `CollectRandomCandidates` returns exactly the entries of all folders. Inside a folder: exactly that folder's.
  - Two floor tom hits from each tab end on All Songs with the search window open, as the existing test expects. Backspace does nothing on the new tabs.
  - By level draws icon cell (192, 288), By artist (0, 480). Song select refuses a sheet with five rows; the loading and results screens accept it.
  - The GALAXY WAVE corner ring is hidden on both new tabs and is placed again on All Songs.
  - In a level folder, Left/Right and the hi-hat double hit only give charts in range, also with a cursor past the last chart. The start request carries the in-range chart.
  - Passing songs with fewer charts does not change the preferred difficulty.
  - Bookmark set in a level folder shows on the other tabs, and is undone when the write fails.

### Task 4: Remember the place

- [x] `ResetForActivation` keeps the active tab. Each folder tab keeps its place. Recent and Bookmarks follow the rule for replaced rows in spec section 4. Two existing tests that expect All Songs after a reset change.
- [x] Tests:
  - Leave and re-enter from each of the five tabs, inside and outside a folder.
  - Recent and Bookmarks, each with a held query over rows that are already shown: enter with B remembered, move to C, then release rows in a new order with C not first. C stays selected. The same with a query that fails and keeps the rows, and with rows that no longer have C, where the first row is selected. The empty list at the start of a visit does not erase the remembered song, and a tab switch during the query does not move the other tab.
  - A library change that removes the song, the folder, or both. A rescan that changes a level moves the song to its new folder.
  - A failed library update restores the previous place, on a new tab too.
  - Preparing a chart for the video recorder still works from any tab.

### Task 5: Game state

- [x] `songSelectFolder` and `selectedChartLevel` in `GameTelemetrySnapshot`, `PopulateTelemetry` and `GameStateSnapshot`, with their contract tests. Add both to the text of `GameStateSnapshot` for failure logs.

### Task 6: CX Neon look

- [x] Folder rows, the folder panel, the headings and the range note (spec section 5), measured from the mockups at 1280x720. Texts, counts, colours and positions come from pure functions with tests: one song, four, five and many; a long and a Japanese artist name; no jackets; the CLEARED count at another play speed.
- [x] Up to four jackets per folder bar in the bar cache of `SongListDisplay`; the left panel reads the selected bar. Tests: they are released when a bar leaves the cache and when the stage closes, a result that arrives late is dropped, and ordinary boxes load none.
- [x] Device tests (`[GraphicsFact]`) draw the four mockup states.

### Task 7: E2E

- [x] Extend the tab cycle in `NeonSongSelectSmokeTests` to five tabs, by click, key and floor tom. Then open `Level 7.00 – 7.49`, start its song, check on Results that the note count is the EXTREME chart's, and return to the same tab, folder and song. The existing fixture has the charts for this. It plays with AutoPlay, so it proves the chart, not the save; A7 covers that.
- [x] Update `SongSelectCornerTabsSmokeTests` for the cycle of five tabs back to All Songs. The ring itself is not in the game state, so Task 3 covers it.

### Task 8: Final gates

- [x] Measure the builder: both tabs for 5,000 generated songs with five difficulties, Release build, median of ten runs. Put the number in the PR. Above 50 ms, the build moves to the background worker (spec section 2). This is a separate run, not a CI test with a time limit, because a busy CI machine would make it fail at random.
- [x] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [x] `dotnet test DTXMania.Test/DTXMania.Test.csproj` and `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`
- [x] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [x] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, and the two smoke tests of Task 7
- [x] Update the song select part of `CLAUDE.md` for the new units

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough. Use Linux under Xvfb or Windows.

**Setup.** A sandbox from `E2EFixtureBuilder` with the bundled CX Neon skin, API key and port matching the MCP server. A script writes the library:

- The mockups' 23 songs with their levels and artists, including `新世界のα` by `蒼井ミラ` and one song without an artist. Solar Veil has BASIC 2.45, ADVANCED 4.80, EXTREME 7.35 and MASTER 9.10. Each of its charts has its own note count, so Results shows which file was played.
- A second song folder for the edge cases, left out for A10 and A11 so that the counts match the mockups: songs at 2.99, 3.00 and 9.95; `Signal Coast` and ` signal coast ` as artists; an 80-character title and artist; one song with two charts without `#DLEVEL`, in reverse file order and with different note counts.

The game runs from a copy of the build output without its `BundledSongs` folder. The game adds those practice songs to every library, and they would add levels and an artist that the script does not know.

The mockups' jackets are not needed; plain coloured pictures do. Checks read `songSelectTab`, `songSelectFolder`, `selectedSongTitle` and `selectedChartLevel` from `game_get_state`, act with `game_send_key` and `game_click`, and capture with `game_screenshot`. AutoPlay is on for all lanes, except in A7. Pads use simulated MIDI (`DTXMANIA_ENABLE_SIMULATED_MIDI=1`).

Evidence goes into the PR, not into the repository.

| # | Criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Tab order | Tab, one floor tom, and clicks, five times each | All Songs, Recent, Bookmarks, By level, By artist, All Songs. Each click opens the tab it hits |
| A2 | Level folders | Walk through By level and open each folder | Exactly the non-empty ranges, low to high. Every song and level equals the list the script works out. Solar Veil is in four folders with one level in each. 2.99, 3.00 and 9.95 are in 0.00–2.99, 3.00–3.99 and 9.90–9.99 |
| A3 | Only charts in range | In several level folders, including one with a two-chart song and the one with the song without `#DLEVEL`: Left, Right and hi-hat double hit, and start a chart. Random three times inside a folder, and once at the top of the tab | `selectedChartLevel` never leaves the range, and Results shows the note count of the highlighted card. After Random in a folder, title and note count on Results belong to that folder's list. At the top they belong to the list of all folders. The unit tests of Task 3 prove the full candidate lists |
| A4 | Artist folders | Walk through By artist | A to Z, then Japanese, then `Unknown Artist`. The two spellings of Signal Coast share one folder. Songs keep all difficulties |
| A5 | Leaving a folder | Escape, left crash and the Back row, in both tabs. Escape at the top | The folder closes and is selected. At the top the title screen opens |
| A6 | Filter only on All Songs | Set a filter on All Songs, then open both new tabs and folders in them. Press Backspace there. Then hit the floor tom twice in a level folder | The new tabs show everything and folders open. Backspace opens nothing: the next Down still moves the list. The double hit ends on All Songs with the search window open, seen in a capture, and the filter still set. By level still has its folder open |
| A7 | Return after a saved run | AutoPlay off, `NoFail` on, Solar Veil bookmarked. Play it without input from Level 7.00–7.49 to Results, wait for `Saved`, and go back. Repeat from Recent, Bookmarks, By artist and a folder on All Songs | The same tab, folder and song are selected. Every note misses, so the score is 0; the clear count in the record and the play count in `songs.db` rise by one each time, on the chart that was played |
| A8 | Return without playing | Recent and Bookmarks each hold at least three songs, seeded with `E2EScoreSeeding` after the first scan, with the game closed. Select one that is not first, go to the title and come back. Then the same by switching through the other tabs | The same tab and song are selected, not the first row |
| A9 | Library reload | Change one song's level and one artist on disk, and delete the only song of a third folder. Reload from Config | Both songs are in their new folders, and the empty folder is gone. No restart needed |
| A10 | CX Neon visual parity | Captures of the four states, in keyboard mode with labels as in `01` and pad mode as in `02` to `04`, next to and laid over the mockups at 1280x720. The header is compared with `01-neon-author-tab` in slot size, spacing, icons, labels and switch position; the tabs themselves stand further right, because there are five | Rows, badges, counts, panels, headings and note are within 3 px, in the same order and colours. The small jackets in the rows are clean, without grain or flicker while scrolling. Not compared: jackets, the `DEL Delete` hint, simulated scores, and the three choices listed in the spec |
| A11 | NX visual parity | GALAXY WAVE and the default NX skin in the states of `06`, `07` and `08`. All Songs, Recent and Bookmarks before and after this PR | Folder bars, Back and Random bars and the status panel match the mockups. The other three tabs are identical to before |
| A12 | Long and Japanese names | The 80-character artist and `蒼井ミラ`, as folder row, selected folder and heading, on CX Neon and one NX skin | No text leaves its box or touches its neighbour. No `*` or empty boxes |
| A13 | No regression | Task 8 gates | All green, apart from failures that also happen on `main` in the same environment |
