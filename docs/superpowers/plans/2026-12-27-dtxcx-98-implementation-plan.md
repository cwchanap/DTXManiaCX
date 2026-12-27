# DTXCX-98 Implementation Plan: By level and By artist tabs

- **Plane:** [DTXCX-98](https://app.plane.so/cwchanap/browse/DTXCX-98/)
- **Spec:** [../specs/2026-12-27-dtxcx-98-design.md](../specs/2026-12-27-dtxcx-98-design.md)
- **Scope:** one PR.
- **Prerequisites:** DTXCX-99 and DTXCX-100, both done. DTXCX-93 (Neon gameplay) touches other files and can run in parallel.

## Single-PR checklist

Write each task's tests first. Tasks are in order; each ends with a green unit suite and its own commit.

### Task 1: Folder builder

- [ ] `SongGroupInfo` on `SongListNode`, and `SongGroupBuilder` with the level ranges, the artist rules and the view nodes (spec sections 2 and 3). One shared conversion of a chart's level to hundredths, used by `ChartLevelFormatter` too.
- [ ] Tests:
  - The 24 ranges have no gap or overlap. 2.99, 3.00, 4.99, 5.00, 7.99, 8.00, 8.99, 9.00, 9.89, 9.90, 9.95 and 10.50 each land in the right folder, in both level notations (`#DLEVEL` 73 with a decimal part, and 735).
  - A song with 2.45, 4.80, 7.35 and 9.10 is in four folders with one chart each. One with 7.05 and 7.40 is in one folder with two.
  - A view node's charts, scores at each play speed and difficulty names belong together. The library's own node is unchanged.
  - Order of folders and songs; empty folders hidden; no more than five slots; a song listed twice in the tree counted once.
  - Artists: spaces and case merged, Japanese after Latin, blank and missing names in `Unknown Artist` at the end.

### Task 2: Shared browse state

- [ ] Move All Songs navigation into `SongBrowseState` without changing behaviour. Existing song select tests pass; only their setup follows the moved fields.
- [ ] Leaving a folder selects that folder.

### Task 3: The two tabs

- [ ] `SongSelectionTab.ByLevel` and `ByArtist` with cycling and names. Split the All Songs checks into "folder tab" and "All Songs", and fix the two filter checks from spec section 4.
- [ ] Build the folders on first use, and again after a library change. Random, Back, the empty message, the preview picture and the breadcrumb work on the new tabs.
- [ ] Difficulty stepping starts from the chart shown.
- [ ] Explicit tab-to-icon mapping for the classic strip.
- [ ] Tests:
  - Tab and one floor tom go through all five tabs and back.
  - Open and leave a folder by key, pad and Back row. Escape at the top goes to the title.
  - With a filter active on All Songs: folders in the new tabs open, Back does not clear the filter, and the filter is still there on return.
  - In a level folder, Left/Right, hi-hat double hit and Random only give charts in range, also with a cursor past the last chart. The start request carries the in-range chart.
  - Passing songs with fewer charts does not change the preferred difficulty.
  - Bookmark set in a level folder shows on the other tabs, and is undone when the write fails.

### Task 4: Remember the place

- [ ] `ResetForActivation` keeps the active tab. Each tab keeps its place; Recent and Bookmarks apply their song when the rows arrive.
- [ ] Tests:
  - Leave and re-enter from each of the five tabs, inside and outside a folder.
  - Recent and Bookmarks with a slow load, a changed list, and a switch to another tab before the rows arrive.
  - A library change that removes the song, the folder, or both. A rescan that changes a level moves the song to its new folder.
  - A failed library update restores the previous place, on a new tab too.
  - Preparing a chart for the video recorder still works from any tab.

### Task 5: Game state

- [ ] `songSelectFolder` and `selectedChartLevel` in `GameTelemetrySnapshot`, `PopulateTelemetry` and `GameStateSnapshot`, with their contract tests. Add both to the text of `GameStateSnapshot` for failure logs.

### Task 6: CX Neon look

- [ ] Header for seven tabs: slots, labels under the icons, switch position and click areas. Tests: seven slots, the switch and the title do not overlap; every label fits its slot; click areas match the drawing; the highlight slides over five tabs.
- [ ] Folder rows, the folder panel, the headings and the range note (spec section 5), measured from the mockups at 1280x720. Texts, counts, colours and positions come from pure functions with tests: one song, four, five and many; a long and a Japanese artist name; no jackets; the CLEARED count at another play speed.
- [ ] Jackets for the mosaics. Test: jackets are released when a row leaves the list and when the stage closes, and a result that arrives late is dropped.
- [ ] Device tests (`[GraphicsFact]`) draw the four mockup states.

### Task 7: E2E

- [ ] Extend the tab cycle in `NeonSongSelectSmokeTests` to five tabs, by click, key and floor tom. Then open `Level 7.00 – 7.49`, start its song, check on Results that the note count is the EXTREME chart's, and return to the same tab, folder and song. The existing fixture has the charts for this.
- [ ] Update `SongSelectCornerTabsSmokeTests` for five tabs: the ring hides on the two new ones and comes back on All Songs.

### Task 8: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` and `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`
- [ ] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, and the two smoke tests of Task 7
- [ ] Update the song select part of `CLAUDE.md` for the new units

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough. Use Linux under Xvfb or Windows.

**Setup.** A sandbox from `E2EFixtureBuilder` with the bundled CX Neon skin, API key and port matching the MCP server. A script writes the library:

- The mockups' 23 songs with their levels and artists, including `新世界のα` by `蒼井ミラ` and one song without an artist. Solar Veil has BASIC 2.45, ADVANCED 4.80, EXTREME 7.35 and MASTER 9.10. Each of its charts has its own note count, so Results shows which file was played.
- Boundary songs at 2.99, 3.00 and 9.95; `Signal Coast` and ` signal coast ` as artists; an 80-character title and artist.

The mockups' jackets are not needed; plain coloured pictures do. Checks read `songSelectTab`, `songSelectFolder`, `selectedSongTitle` and `selectedChartLevel` from `game_get_state`, act with `game_send_key` and `game_click`, and capture with `game_screenshot`. Pads use simulated MIDI (`DTXMANIA_ENABLE_SIMULATED_MIDI=1`).

Evidence goes into the PR, not into the repository.

| # | Criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Tab order | Tab, one floor tom, and clicks, five times each | All Songs, Recent, Bookmarks, By level, By artist, All Songs. Each click opens the tab it hits |
| A2 | Level folders | Walk through By level and open each folder | Exactly the non-empty ranges, low to high. Every song and level equals the list the script works out. Solar Veil is in four folders with one level in each. 2.99, 3.00 and 9.95 are in 0.00–2.99, 3.00–3.99 and 9.90–9.99 |
| A3 | Only charts in range | In several level folders, including one with a two-chart song: Left, Right, hi-hat double hit, and Random ten times, inside a folder and at the top of the tab | `selectedChartLevel` never leaves the range. Every started chart's note count belongs to a chart in range |
| A4 | Artist folders | Walk through By artist | A to Z, then Japanese, then `Unknown Artist`. The two spellings of Signal Coast share one folder. Songs keep all difficulties |
| A5 | Leaving a folder | Escape, left crash and the Back row, in both tabs. Escape at the top | The folder closes and is selected. At the top the title screen opens |
| A6 | Filter only on All Songs | Set a filter on All Songs, then open both new tabs and folders in them. Backspace and floor tom twice there. Return to All Songs | The new tabs show everything and folders open. No search window opens. The filter is still active on All Songs |
| A7 | Return to the place | Play Solar Veil from Level 7.00–7.49 to Results and back. Repeat from Recent, Bookmarks, By artist, and a folder on All Songs | The same tab, folder and song are selected. The new score shows on the row's chart |
| A8 | Library reload | Change one song's level and one artist on disk, and delete the only song of a third folder. Reload from Config | Both songs are in their new folders, and the empty folder is gone. No restart needed |
| A9 | CX Neon visual parity | Captures of the four states, in keyboard mode with labels as in `01` and pad mode as in `02` to `04`, next to and laid over the mockups at 1280x720. The header is compared with `01-neon-author-tab`, without its last two tabs | Rows, badges, counts, panels, headings and note are within 3 px, in the same order and colours. Not compared: jackets, the `DEL Delete` hint, simulated scores, and the three choices listed in the spec |
| A10 | NX visual parity | GALAXY WAVE and the default NX skin in the states of `06`, `07` and `08`. All Songs, Recent and Bookmarks before and after this PR | Folder bars, Back and Random bars and the status panel match the mockups. The other three tabs are identical to before |
| A11 | Long and Japanese names | The 80-character artist and `蒼井ミラ`, as folder row, selected folder and heading, on CX Neon and one NX skin | No text leaves its box or touches its neighbour. No `*` or empty boxes |
| A12 | Large library | A generated library of 5,000 songs: open both tabs, hold Down for ten seconds | The build time is in the PR and at most 50 ms. Scrolling is as smooth as on All Songs, measured as frame times on the same machine |
| A13 | No regression | Task 8 gates | All green, apart from failures that also happen on `main` in the same environment |
