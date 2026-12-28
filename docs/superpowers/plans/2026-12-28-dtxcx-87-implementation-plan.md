# DTXCX-87 Implementation Plan: By author tab and setting a chart's author

- **Plane:** [DTXCX-87](https://app.plane.so/cwchanap/browse/DTXCX-87/)
- **Spec:** [../specs/2026-12-28-dtxcx-87-design.md](../specs/2026-12-28-dtxcx-87-design.md)
- **Scope:** one PR.
- **Prerequisites:** DTXCX-98 and DTXCX-99, both done. DTXCX-102 (Neon Tab gameplay) touches other files and can run in parallel.

## Single-PR checklist

Write each task's tests first. Tasks are in order; each ends with a green unit suite and its own commit.

### Task 1: The settings and their file

- [ ] `SongAuthors` with the nearest-setting rule, setting a song or folder, and removing a setting that changes nothing (spec section 2).
- [ ] `SongAuthorStore` for `authors.json`, created by the game beside `SongLibrary` and reached through `IStageGame` (spec section 3).
- [ ] Tests:
  - Song before folder before the folder above. "No author" on a song and on a subfolder stops the search. No setting at all.
  - A song with several chart files, a second song in the same folder, and a file added to a folder later.
  - Picking what applies from above removes the own setting, for songs and folders. The song then follows its folder.
  - `Pack` does not match `Pack 2`. Upper and lower case in paths follow the platform, also for paths read from the file.
  - Save and load again, with Japanese names and paths. A missing file is an empty list. A broken file stays byte for byte as it was, and saving is refused. A failed save keeps the old file and the old state.

### Task 2: The By author tab

Two commits, so that a regression can be told apart:

- [ ] **2a:** Move the browse states of By level and By artist into one table (spec section 4), without changing behaviour or a test's expectation.
- [ ] **2b:** The rest of this task.

In 2b:

- [ ] `SongSelectionTab.ByAuthor` with cycling and names, `SongGroupKind.Author`, and `SongGroupBuilder.BuildAuthorFolders`.
- [ ] One more row in the table from 2a.
- [ ] The Neon header entry in the same commit, because the Neon view looks up a cell for the active tab and fails without one. Icon cell 23 and heading. The folder subtitle chooses by kind and fails on an unknown one.
- [ ] Finding the library's song for a row in `SongSelectionLibraryIntake` (spec section 2).
- [ ] `selectedChartAuthor` in `GameTelemetrySnapshot`, `PopulateTelemetry` and `GameStateSnapshot`, with the contract tests and the text for failure logs.
- [ ] Tests:
  - Order and merging of names; "No author" last, and apart from an author with that name; songs in title order with all their charts; the library's own nodes unchanged.
  - Tab and one floor tom go through all six tabs. Six tabs run from x 750 to 1244 and stay clear of the switch and title, and so do their click areas; every caption fits its slot.
  - Leave and re-enter song select inside an author folder; a library change that removes the song or the folder; a failed update restores the place.
  - The GALAXY WAVE ring is hidden on the tab.
  - The library's song is found for an entry of a level folder, for Recent and Bookmarks rows, by song ID and by chart path; no answer for a song that is gone.
  - The game state gives the author, an empty text, and null in the right cases, on nodes of every tab.
- [ ] Time the author folders for 5,000 songs, half with a setting, Release build, median of ten runs, and put the number in the PR. A separate run, not a CI test.

### Task 3: The window's behaviour

- [ ] `ChartAuthorWindow` with targets, rows, typing, highlight and result (spec section 5).
- [ ] `IInputManager.IsKeyDown` for real and injected keys (spec section 5).
- [ ] The E key, the input routing for keys, pads and clicks, saving, and the new cursor of By author in `SongSelectionStage`. The window counts as an overlay everywhere the other three do, pad hits included.
- [ ] Tests:
  - Targets for a song in a plain folder, in a box, in nested folders, directly in the song root, and with two roots. A folder with nothing more is skipped. It never goes above the root. Same targets from By level, Recent and All Songs.
  - A song with four charts, set from a level folder that shows one of them: all four files are written, and every tab shows the new author.
  - A stale Recent and Bookmarks row: hold the tab's refresh, change the song's files from A and B to B and C, with a saved author on A. Author and targets are those of All Songs, only B and C are written, and A keeps its entry.
  - Rows: counts, order, check mark and first highlight for a song with its own author, one from its folder, and none. A folder set to Alice whose songs all belong to Bob lists Alice with 0, checked and highlighted; Enter without moving changes nothing, and a song added later is Alice's. Six and more authors scroll; the highlight wraps.
  - Typing: narrowing, exact match in other case, outer spaces, blank text, 40 characters, Backspace, no `Add` for an existing name.
  - The opening `e` and its repeats are dropped until the key was up; the next `e` is typed. The same with Shift.
  - E does nothing on Back, Random, built folders, before the library is there, with another overlay open, and when it is bound to a system command. Pads do not open the window.
  - Tab and E in the same update, and Down and then E before the list settles, also when it is heading for Back or Random: no window. E works once the row has settled.
  - While it is open: A, B, S, Tab, F2, H, `?` and pad hits change nothing behind it. Remapped command keys only type. Pads move, pick and cancel.
  - Without a text source the window opens and works with arrows, pads and clicks.
  - After closing, a queued command, a held arrow or an earlier floor tom hit has no effect.
  - After saving: the song stays; it leaves and the next song is selected; it was the last in the list and the previous song is selected, not Random; it was the only one. The same when a whole folder is set and several songs leave at once. The other tabs keep row, scroll position and preview.
  - The same from All Songs, with By author left inside a folder: after moving its middle song, and after moving its only song to an author whose folder sorts second, All Songs has not moved, and By author opens on the next song and on that second folder. A failed save leaves By author's row alone.
  - Save refused or failed: the window stays open with its message, and nothing changes.

### Task 4: The look

- [ ] `NxAuthorWindow` as in `06`, with the font fallback of the song list.
- [ ] `NeonAuthorWindow` as in `03` and `04`, inside `NeonSongSelectView`, with the drum guide's panel and its own folder tile through `IBackgroundAssetLoader`.
- [ ] The author on the artist line and beside a folder's counts, and the E hint in the keyboard footer. The shown author is part of what the Neon view compares to refresh its left side, for songs and disk folders. A test sets each and expects a redraw.
- [ ] Positions, sizes and text fitting come from pure functions with tests: window height and centre for one to five rows; click areas match what is drawn, for both looks; short, long (80-character artist, 40-character author) and Japanese names; footer hints and "?" for labels on and off, on All Songs and elsewhere, without overlap up to the ENTER key.
- [ ] Pictures are released when the window closes, changes target or the stage ends; one that arrives late is dropped.
- [ ] Device tests (`[GraphicsFact]`) draw the four mockup states.

### Task 5: E2E

- [ ] Tab cycles of six in `NeonSongSelectSmokeTests` and `SongSelectCornerTabsSmokeTests`.
- [ ] One flow in `NeonSongSelectSmokeTests` with a seeded `authors.json`, which needs no typing: E on a song, pick a listed author with a pad, check `selectedChartAuthor`, open By author and find the song in that folder, start it and return from Results to the same folder and song.

### Task 6: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` and `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`
- [ ] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, and the two smoke tests of Task 5
- [ ] Update the song select and song system parts of `CLAUDE.md` for the new units and the file

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough. Use Linux under Xvfb, where `xdotool` can type into the game window.

**Setup.** A sandbox from `E2EFixtureBuilder` with the bundled CX Neon skin, API key and port matching the MCP server. A script writes the library:

- The mockups' songs and authors, in the mockups' folders: the boxes `Club Night Pack` and `くだむの譜面`, and the plain folders `2019 pack`, `drum-game` and `Winter pack`.
- For A3 and A4, a box `Nested` with two songs and a subfolder with two more, one of which gets its own author first.
- For A11 only, a song with an 80-character title and artist.

The game runs from a copy of the build output without its `BundledSongs` folder, so that counts match. Checks read `songSelectTab`, `songSelectFolder`, `selectedSongTitle` and `selectedChartAuthor` from `game_get_state`, act with `game_send_key` and `game_click`, and capture with `game_screenshot`. Names are typed with `xdotool`. The script takes checksums of all files in the song folders at the start.

Pads need two things that MCP does not offer. The default key bindings have no MIDI notes, so the script seeds `MIDI.<note>` rows for hi-hat, high tom, low tom, floor tom, bass drum, left cymbal, right cymbal and ride, as `NeonSongSelectSmokeTests` and `ConfigPadEditSmokeTests` do. The game starts with `DTXMANIA_ENABLE_SIMULATED_MIDI=1`, and the notes are sent with `JsonRpcGameClient.SendMidiNoteAsync` to the same game that MCP reads and captures. Single floor tom hits in A10 wait for the tab to change and then one more second, or the next hit opens Search & Filter.

Evidence goes into the PR, not into the repository.

| # | Criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | New author on a song | On a song without an author: E, type a new name, Enter. Open By author | The new folder holds exactly that song, and "No author" has one less, with no restart or scan |
| A2 | Whole plain folder | On a song in `Winter pack`: E, Right, pick an author. Repeat on a song in `drum-game`, started from By level. Then set only a song with four charts from a level folder | Every song of that folder has the author, and no song of the folders next to it changed. The four-chart song has its new author on All Songs too, and all its files are in `authors.json` |
| A3 | Folder with a subfolder | On the row `Nested` in All Songs: E, pick an author. Then add a song to its subfolder on disk and reload from Config | All songs have the author except the one with its own. The new song has it too |
| A4 | "No author" and back | Set "No author" on one song of `Nested`, then pick the folder's author on it. Give the folder another author | Only that song moves to "No author". In the end it follows the folder |
| A5 | Same name | Type `" ApproveDTX "` while `approvedtx` exists, Enter | No second author; the song is in `approvedtx` |
| A6 | Settings last | Restart; full scan; close the game, delete `songs.db`, start again | The same authors every time. Checksums of the song folders are unchanged, apart from the song added in A3 |
| A7 | The window keeps input to itself | Open with a real E key press held for a second. Then type A, B and S, hit pads, and press Escape. Then pads: open with E, move, pick; open, cancel. Hit every pad with the window closed | The field starts empty. The list behind does not move, no bookmark changes, and Escape changes nothing. Pads move, pick and cancel, and never open the window |
| A8 | Where E does nothing | Back row, Random, and a folder in By level, By artist and By author | No window in the capture, and the next Down moves the list |
| A9 | Cursor and return | In an author folder with three songs, move the middle one, then the last one, then the remaining one to another author. Once more for a middle song, changed from All Songs. Then play a song from an author folder with AutoPlay and return | The cursor goes to the third song, then to the first, and then the author list opens on the song's new folder. By author opens on the right row after the change from All Songs too. After Results the same tab, folder and song are selected |
| A10 | Tab order | Tab, one floor tom, and clicks, six times each | All Songs, Recent, Bookmarks, By level, By artist, By author, All Songs. Each click opens the tab it hits |
| A11 | Long and Japanese names | A 40-character author and `くだむ`, on the 80-character song: folder row, heading, artist line and window, on CX Neon and one NX skin | No text leaves its box or touches its neighbour. No `*` or empty boxes |
| A12 | CX Neon visual parity | Captures of the states `01` to `04`, next to and laid over the mockups at 1280x720. The keyboard and drum footer with labels on and off | Folder rows, panel, heading, artist line, footer hint and window are within 3 px, in the same order and colours. No tab touches the switch and no hint is cut off. Not compared: jackets, the LATEST tab and the slot shift it causes, the `DEL Delete` hint, simulated scores, and the choices listed in the spec |
| A13 | NX visual parity | GALAXY WAVE in the state of `05`, the default NX skin in the state of `06`. The other five tabs before and after this PR | The bars and the window match the mockups. The other tabs are identical to before |
| A14 | A broken file | Put invalid text into `authors.json`, start, open the window and press Enter | The game runs without authors, the window says that it cannot save, and the file is unchanged |
| A15 | No regression | Task 6 gates | All green, apart from failures that also happen on `main` in the same environment |
