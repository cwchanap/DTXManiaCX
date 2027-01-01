# DTXCX-96 Implementation Plan: Delete a song from disk, with confirmation

- **Plane:** [DTXCX-96](https://app.plane.so/cwchanap/browse/DTXCX-96/)
- **Spec:** [../specs/2026-12-29-dtxcx-96-design.md](../specs/2026-12-29-dtxcx-96-design.md)
- **Scope:** one PR.
- **Prerequisites:** none open. DTXCX-87, 98, 99 and 100 are done.

## Single-PR checklist

Write each task's tests first. Tasks are in order; each ends with a green unit suite and its own commit.

### Task 1: What belongs to a song, and deleting it

- [ ] `SongDeletion`: the plan, the second look before the first removal, and carrying it out (spec section 2). The scanner's reading of `set.def` references and of real paths is shared, not copied. File operations can be replaced in tests.
- [ ] Tests, on real temp folders:
  - Whole folder: one chart, four charts, a `set.def` with charts beside it and in a subfolder, and extra files in subfolders. Counts and size match the disk.
  - Only the charts: two songs in one folder, another song in a subfolder, a song directly in the root, in a folder with `box.def`, and in a `DTXFiles.` folder.
  - Only the charts, for charts the library does not know: a new file, an unreadable one, and a pack folder with a stray `set.def` that names one song.
  - A stray `set.def` in the pack folder above the song, naming a missing chart, with an unrelated file beside it: only the song's charts go, and that file and the folder stay. The same with a `set.def` that names only some of the song's charts.
  - Plan, change, confirm: a new chart beside the song, and a folder of the plan replaced by a link to a folder outside the root. Nothing is deleted, and the files outside are untouched.
  - No plan: a root that is a link to the bundled folder or to a folder inside it, with every file untouched. Also a bundled song, a song outside every active root, `Pack 2` beside the root `Pack`, and a song behind a linked folder. Upper and lower case follow the platform.
  - A root that is itself behind a link still gives a plan, as on macOS.
  - A Guitar Pro or MusicXML file next to the song counts as a chart.
  - A link inside the song's folder: the link goes and its target stays.
  - Order: a failing operation on the audio leaves all charts and the `set.def`, and nothing after it is touched. The answer names the file.
  - A file held open for half a second is deleted. One held longer ends in an error after about two seconds. These two prove something only on Windows. Elsewhere they report Skipped, through a fact attribute like the existing `UnixFactAttribute`.

### Task 2: The library

- [ ] `SongLibrary.DeleteSongAsync` with the scan's slot and the rebuild, and the file check in `SongQueryService`, used both for picking the played songs and for building their rows (spec section 3).
- [ ] Tests:
  - The published library no longer has the song. Its empty box is gone, the other song of a shared folder is still there, and the version goes up once.
  - After a failure the published library, Recent and Bookmarks all offer only the charts that are left.
  - A score that is saved while the library is being rebuilt: the song is gone and the new score is there.
  - The rebuild fails after the files are gone: the delete ends, says that the list could not be refreshed, and a scan can start.
  - Recent with a limit of 1: after the latest song is deleted, the second one shows. A deleted chart that was played last no longer ranks its song first.
  - The existing Recent and Bookmarks tests that seed only paths, such as the page-boundary one in `SongManagerBulkEnumerationTests`, get real files.
  - A delete during a scan reports busy and touches no file. A scan during a delete gets the busy answer. The slot is free again after success, failure and an exception.
  - The next full scan removes the song's chart, score and bookmark rows and leaves those of the other songs.

### Task 3: The prompt

- [ ] `ConfirmPrompt`: fallback font for a line, and the single button. `SongDeletePrompt`: the texts, cut to the width of the box (spec section 5). Title and the drum mapping page look and act as before.
- [ ] Tests: the existing ones unchanged; a Latin, a Japanese and a mixed name pick the right font; an 80-character title with an 80-character artist fits and shows both; the lines stay on their rows with either font; counts of one and of several; with one button, Enter, Escape, a pad hit and a click all close it.

### Task 4: Song select

- [ ] The Delete key, the prompt as an overlay, and starting the delete with the preview stopped (spec sections 3 and 5).
- [ ] The neighbour rule for the cursor in the library refresh, as one pure function (spec section 4).
- [ ] The error box, and the running delete kept across visits (spec section 3).
- [ ] Tests:
  - A partly deleted song on Recent and on Bookmarks, with the reload held and then failed: the deleted chart cannot be selected, previewed or started, and All Songs still has the rest of the song. After a good reload it is back with its remaining charts.
  - The list could not be refreshed: the song cannot be started or previewed until a new library arrives.
  - Starting a delete stops a playing preview, and a preview that is still being loaded never starts.
  - Delete opens the prompt on a song in each of the six tabs and in a filtered list, with the full song's counts from a level folder that shows one chart.
  - It does nothing on a folder, Back, Random and a Practice song, before the library is there, while scrolling, in the same update as a tab switch, with each other overlay open, while a delete runs, and when Delete has a system command.
  - With the prompt open, the keys A, B, E, S, Tab, F2, H, `?` and Backspace, every pad and a click on a tab change nothing behind it. Pads do not answer it. After it closes, a queued command, a held arrow and an earlier floor tom hit have no effect.
  - CANCEL, Escape and a click outside delete nothing.
  - Cursor: a middle song, the last song before Random, the only song of a level folder, of an artist and of a box, two nested boxes that both become empty, the last song of the library, and a filtered list. Panels, jacket and preview follow the new row.
  - The player moves on before the refresh: the new row stays selected.
  - During the delete the song does not start by Enter or Random and its preview does not play, also in the update in which the delete ends. Other songs start.
  - Leaving song select during the delete: it finishes, the song is gone on return, and an error shows then.
  - The error waits for an open Search & Filter window.

### Task 5: The look

- [ ] The prompt drawn last on both layouts, with its fonts loaded and released with the stage.
- [ ] The `DEL` hint and the new place of "?" (spec section 6).
- [ ] Tests: hints and "?" for labels on and off, on All Songs and elsewhere, with and without E and Delete, do not overlap, and the art of "?" ends before the slanted edge of the SELECT corner. A click on "?" through `NeonSongSelectView` opens the guide in each case.
- [ ] A device test (`[GraphicsFact]`) draws the prompt on both layouts with a Japanese name.

### Task 6: E2E

- [ ] A test of its own in the E2E project, with its own small fixture, so that the row order and the time limit of the existing Neon test stay as they are. Delete and Escape on a song keep its files. Delete, Right and Enter remove its folder, and the next song is selected. The song has a preview sound. The test starts it through the prepared-preview commands and waits until the game reports it as playing before it presses Delete, as `PreparedChartRecordingSmokeTests` does. It has `Category=E2E`, so the existing Windows E2E job runs it.

### Task 7: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` and `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`
- [ ] The song select device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1` under Xvfb. CI skips them
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, and the test of Task 6. Both need `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj` on Linux and macOS
- [ ] Update `CLAUDE.md`

## E2E acceptance criteria (agent-run through MCP)

One platform is enough, except for file locks (A8). Use Linux under Xvfb.

**Setup.** A sandbox from `E2EFixtureBuilder` with the bundled CX Neon skin, API key and port matching the MCP server. A script writes a throwaway library in a temp folder, with the mockup's songs and these cases:

- a song with four charts of different levels, audio, jacket and preview,
- a plain folder with two songs,
- a box with one song,
- a song with a Japanese title and artist, and one with an 80-character title and artist.

The songs used in A2 are played once and bookmarked first. The bundled Practice songs stay in. Checks read `songSelectTab`, `songSelectFolder` and `selectedSongTitle` from `game_get_state`, act with `game_send_key` and `game_click`, and capture with `game_screenshot`. File lists with checksums of the whole temp folder are taken before and after each step. Pads use seeded `MIDI.<note>` rows and `DTXMANIA_ENABLE_SIMULATED_MIDI=1`, sent with `JsonRpcGameClient.SendMidiNoteAsync`, as in DTXCX-87.

Evidence goes into the PR, not into the repository.

| # | Criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Nothing goes without a yes | On the four-chart song: Delete, then Escape; Delete, Enter; Delete, a click on CANCEL; Delete, a click outside the box | The prompt names the song and artist, and its counts and size match the disk. Every file is unchanged |
| A2 | Whole folder | Delete the four-chart song from its level folder, which shows one of its charts | Its folder is gone and every other file is unchanged. Without a restart the song is missing on All Songs, Recent, Bookmarks, By level, By artist and By author. The next row is selected |
| A3 | Shared folder | Delete one of the two songs in the plain folder | The prompt says that the folder stays. Only that song's charts are gone. The other song is listed and plays to Results |
| A4 | Box and empty folder | Delete the only song of the box, from inside it. Then delete the only song of an artist on By artist | The box folder and its `box.def` are still on disk. The list outside the folder shows, with the row after the folder selected |
| A5 | Where Delete does nothing | A box, a level folder, Back, Random and a Practice song. Then hit every pad on a song, and every pad with the prompt open | No prompt in the captures for the first part. Pads neither open nor answer it, and no file changes |
| A6 | After a restart | Restart after A2, with the scan the game does on its own | The song is not listed, and `songs.db` has no chart or score of it. Scores and bookmarks of the other songs are the same |
| A7 | Failure | Make the folder of a song unwritable (remove its write permission as a normal user, not merely the Windows read-only attribute) so that its files cannot be deleted, then delete it. Make it writable and delete again | The error names a file. The song is still listed and its charts are there. OK closes the box. The second delete works |
| A8 | Files in use on Windows | One manual run of the existing workflow on the branch, before the PR is called done. The agent starts it with `gh workflow run`, from the user's computer if the cloud session may not. It runs the locked-file tests of Task 1 in the unit job and the test of Task 6 in the E2E job, also for a draft PR. Until it has run, the PR lists this check as open | Both are green and not skipped. The game reported the preview as playing before Delete, and the folder is gone |
| A9 | Names | The prompt on the Japanese and on the 80-character song, on CX Neon and one NX skin | No `*` or empty boxes. Title and artist both show and stay inside the box |
| A10 | CX Neon visual parity | A capture in the state of `05`, next to and laid over the mockup at 1280x720. The keyboard footer with labels on and off, on All Songs and By level | Box, lines and buttons are within 3 px, with the same texts and colours. `DEL` and the trash icon are the last hint before "?", and nothing touches the SELECT corner. Not compared: the number of tabs, jackets, the E hint, and the outline style of the mockup's footer icons |
| A11 | NX visual parity | The default NX skin in the state of `09`. All six tabs without the prompt, before and after this PR | The prompt matches the mockup. The tabs are identical to before |
| A12 | No regression | Task 7 gates | All green, apart from failures that also happen on `main` in the same environment |
