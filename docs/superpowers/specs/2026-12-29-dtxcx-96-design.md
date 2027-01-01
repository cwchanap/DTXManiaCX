# DTXCX-96 Design: Delete a song from disk, with confirmation

## Ticket

- **Plane:** [DTXCX-96: [Song Select] Delete a song from disk, with confirmation](https://app.plane.so/cwchanap/browse/DTXCX-96/) (was [HPA-1099](https://linear.app/cwchanap/issue/HPA-1099))
- **Mockups:** on the ticket. `05-neon-delete-prompt.png` (CX Neon), `09-nx-delete-prompt.png` (NX), `song-select-tabs-neon-mockup.html` (linked Drive folder)
- **Builds on:** DTXCX-98 (By level and By artist), DTXCX-87 (By author), DTXCX-99 (trash icon) and DTXCX-100 (CX Neon song select), all done
- **Related:** DTXCX-85 and DTXCX-86 (Latest songs) come later and are not needed here

## Goal

A player who does not want a song any more can delete it in song select. Delete opens a prompt that says exactly what will go. Confirming removes the files, and the song leaves every tab without a restart.

## Scope

In scope, as one PR:

1. The Delete key and the confirmation, on CX Neon and NX skins.
2. Working out what belongs to the song, and deleting it.
3. Refreshing the library, with the cursor on a neighbouring row.
4. A short error when a file cannot be deleted.
5. The `DEL` hint in the CX Neon keyboard footer.

Non-goals:

- Recycle Bin or Trash, undo, deleting folders or several songs at once, and deleting with pads.
- Cleaning `songs.db`. As for any song removed outside the game, the next song-folder scan drops its scores, bookmark and history. Changing the folder makes the next start scan anyway.
- Removing the song's entries from `authors.json`. They do no harm and count again if the song comes back.
- New art, a restyled prompt, a progress display, and a hint on NX skins.

## Design

### 1. Structure

| Unit | Responsibility |
| -- | -- |
| `SongDeletion` (new, `Lib/Song`) | Works out what deleting a song removes, as a plan with folder or files, counts and size. Carries the plan out. No UI |
| `SongLibrary.DeleteSongAsync` (new) | Runs a plan off the update thread, then rebuilds the library from the database. Never at the same time as a scan |
| `SongQueryService` | Recent and Bookmarks leave out charts whose files are gone, as the library's rebuild already does. Recent does so before it ranks and limits the songs |
| `ConfirmPrompt` | Gains a fallback font per line and a form with a single button for the error. It knows nothing about songs |
| `SongDeletePrompt` (new, `Lib/Stage/SongSelection`) | The prompt's texts, with title and artist cut to fit. Pure, so it is tested without a screen |
| `SongSelectionStage` | The Delete key, routing input to the prompt, stopping the preview, the running delete, and the cursor |
| `SongSelectionNeonLayout`, `NeonFooter`, `NeonSongSelectView` | The `DEL` hint, and "?" with its click area after it |

There is no general file service and no queue. One song is deleted at a time.

### 2. What gets deleted

The stage first finds the library's own song for the row, as the E key does. A row of a level folder knows only some of the charts, and a Recent or Bookmarks row can be old.

The song's folder is the one with its chart files. If a folder above has a `set.def`, it is that folder, but only when the file really names all of the song's charts. The scanner's own reading of `set.def` decides that. A stale `set.def` that was copied into a pack names other charts or none, and then only the chart files go. **The whole folder goes** unless one of these is true:

- it is a song root,
- it is a box folder (it has a `box.def`, or its name starts with `DTXFiles.`),
- it holds a chart file, at any depth, that is not one of this song's,
- the song's own charts span sibling folders (legacy database entries can group them under one song ID).

In those cases **only the song's chart files go**, and the prompt says that the folder stays.

The last rule looks at the disk, not only at the library. The library does not know charts that were added after the last scan, that it could not read, or that sit beside a `set.def` that does not name them. A stray `set.def` in a pack folder would otherwise take the whole pack with it.

**Never outside the song roots.** The song has to be under an active root and not under the bundled songs folder. Practice songs stay protected when a song root is a link into the bundled songs folder: the real location of the song's folder on disk is compared with that of the bundled folder, not only the path. If the real location cannot be read, Delete is not offered. Links are not followed: a link inside the folder is removed as a link. If the song is reached through a linked folder below its root, Delete is not offered. A root that is a link itself, or lies behind one, is fine: on macOS that is true of every temp folder.

**Same rules as the scanner.** The class takes the active roots and the bundled songs folder from the library, and uses what the scanner and the library already have: `FindContainingRoot`, `SongAuthors.ChartFilesOf`, `FindOwningSetDefDirectory` and `DTXChartParser.IsSupportedFile`, which also knows the Guitar Pro and MusicXML files.

**The scanned song, not a replacement at its path.** A chart file present at its scanned path must still have the scanned size and write time before Delete is offered. If it does not, the row can be a moved-away song whose path another chart reused; deletion is declined and the error box asks the player to restart for a rescan. This uses the scanner's own fingerprint comparison, including its timezone-tolerant write-time reading.

**Only what was confirmed.** The plan is a fixed list of files and folders, made when the prompt opens. Before the first file goes, and with the scan's slot held, it is made again and compared. If anything is different, such as a new chart or a folder that is now a link, nothing is deleted. The error box says so. Delete is offered again only while the row still matches the scan; a fingerprint mismatch needs a rescan before the path's new owner is known. Only files and folders on the list are removed, and a folder only once it is empty.

**Order.** Other files go first, then the `set.def` and the chart files, the folder last. The first file that cannot be deleted ends it. So a song that was only partly deleted normally keeps its charts, stays in the list and can be deleted again.

**Files in use.** The game reads preview sounds and jackets on worker threads, and Windows refuses to delete a file that is being read. The preview stops before the delete starts. A file that is still in use is tried again for up to two seconds.

### 3. Deleting and refreshing

`DeleteSongAsync` holds the same slot as a scan. If a scan is running, it reports that the library is busy, and a reload from Config during a delete gets the "busy" answer it already knows. It works in the library, not in the stage's background scope, so leaving song select neither stops it nor skips the refresh.

After the files, whether all of them went or not, it rebuilds the library from the database, still in the slot. That rebuild already leaves out charts whose files are gone. A score that is saved meanwhile makes the library drop such a rebuild, so that no older score is shown. `RefreshSongListFromDatabaseAsync` gives up then, and the deleted song would stay in the list. The delete builds again instead, but only for that reason. If the library cannot be built at all, the delete ends, frees the slot and reports that the list could not be refreshed. Once removal starts, a database hierarchy captured before or during it is dropped at publication, so such a failed rebuild cannot be followed by a stale pre-delete tree that merely looks newer.

The new library reaches song select the usual way and updates all six tabs. Recent and Bookmarks have rows of their own, read from the database. When a song was only partly deleted, those rows would still offer the charts that are gone. So both queries check that the file exists, and both tabs load again when a delete ends. The song's old rows leave both tabs before the song can be played again, not when the new rows arrive, because loading can be slow or fail. What is left of the song comes back with the new rows. Recent checks files only for charts that have been played, so a large library does not slow it down.

**The running delete belongs to the stage object**, which lives as long as the game, and not to one visit. Work of a visit is dropped when the player leaves, and an error with it. The stage looks at the delete in its update and shows an error when it can.

While a delete runs, the list works as normal, with three limits for that song: it cannot be started (also not by Random), its preview does not start, and Delete does nothing on any row. Starting the delete also clears the chart that was prepared for playing. The first two limits end when the new library is shown. If it could not be built, they stay for that song until one is, for example after a reload in Config.

### 4. The cursor

Today a refresh that removes the selected row puts the cursor on the first row. The new rule applies to every refresh:

1. The selected row, if it is still there.
2. Otherwise the next row that is still there, or the previous one if none follows. Back and Random do not count.
3. If the open folder is gone, the same rule in the list outside it, starting from that folder.

For this the stage keeps the rows of the open folder and of every list outside it from before the refresh. `SongBrowseState` has them. One pure function takes these old lists and the new ones and answers which row to select, so every case can be tested without a stage. It starts at the innermost list that still exists, so two nested boxes that both end up empty lead to the neighbour of the outer one. Step 2 is `FindRemainingRow` from the Chart author window. The answer also becomes the tab's remembered row. Otherwise the refresh stores the deleted song again and falls back to the first row. The row the player moved to during the delete stays selected. A hidden tab that had remembered the deleted song opens on its first row.

### 5. Key and prompt

**Opening.** Delete is read like E: injected keys count, a key that the player gave to a system command in Config only does that, and nothing opens while the list scrolls, while new rows are waiting, or while another overlay is open. Backspace stays Search & Filter, so a Mac keyboard needs fn + Delete. Nothing happens on folders, Back, Random, Practice songs, while the library is loading, or while a delete is running.

**Content.**

| Line | Text |
| -- | -- |
| Title | `DELETE THIS SONG?` |
| 1 | `<title>  /  <artist>` |
| 2, whole folder | `Deletes its folder: 4 charts, 8 files, 17.3 MB.` |
| 2, folder with other charts | `Deletes 4 chart files. The folder stays: it has other charts.` |
| 2, box folder or song root | `Deletes 4 chart files. The folder stays.` |
| 3 | `This can't be undone.` |

CANCEL has the focus, and DELETE is the other button. Singular and plural follow the count.

**Names.** Line 1 uses the prompt's own font if that can draw the whole line, and otherwise `NotoSerifJP` (`DisplayText.SelectFont`), as the loading screen does. Its smallest size in the game is 14, next to 11 for the other lines. So the line spacing stays that of the prompt's own font, and the larger line is centred in its row and does not push the others down. A long title and a long artist are each cut with `TextHelper.TruncateToWidth`, so that the artist always shows. The cut mark is `...`, as everywhere else in the game.

**Input.** It is the shared prompt with `acceptPads: false`, and it counts as an overlay everywhere the other four do. So pad hits, keys and clicks do nothing behind it. Closing it drops queued commands, key repeats and half a pad double hit, as closing the Chart author window does.

**Error.** The same box with the title `COULD NOT DELETE THE SONG`, the name of the file, `The list shows what is left.` and one OK button. The button sits where CANCEL is, with the focus and in the accent colour, and the line about moving and picking is left out. Pads can close it, because it decides nothing. Two other cases have their own text in place of the file name: the song's files changed and nothing was deleted, and the delete did not finish while the list could not be refreshed. When the files went but that refresh failed, the title is `COULD NOT REFRESH THE LIST` and the text says only that the song was deleted but the list could not be refreshed; it does not claim that the old list shows what is left. The box waits until no other overlay is open. If the player has left song select, it shows on the next visit.

**Look.** The prompt is drawn last on both layouts, in the look of the mockups: the shared prompt that Title uses. The newer Neon dialog of the drum mapping page stays there.

### 6. The footer hint

`DEL` with the trash icon (cell 21 of `ui_icons.png`), or with "Delete" when labels are on. It is the last hint before "?", after E, and "?" moves along. The place of "?" now follows from the last hint instead of its own table, for drawing and for clicks alike. With labels on, All Songs has the longest row, and the art around "?" has to end before the slanted SELECT corner, which starts at x 1015 at the bottom of the screen. The hint is hidden while Delete has a system command. It shows on every row, like the others.

## Affected files

- **New:** `SongDeletion`, `SongDeletePrompt` and their tests.
- **Library:** `SongLibrary`, `SongQueryService`.
- **Prompt:** `ConfirmPrompt`.
- **Stage:** `SongSelectionStage`, `SongBrowseState`, `SongSelectionTabs`.
- **Look:** `SongSelectionNeonLayout`, `NeonFooter`, `NeonSongSelectView`, `NeonIconCells`.
- **Tests that change on purpose:** the footer hints and the place of "?" in `SongSelectionNeonLayoutTests`, and tests that expect the first row after the selected song is gone.
- **Docs:** the song select and song system parts of `CLAUDE.md`.

The game state does not change. Checks read the selected title, the files on disk and captures.

## Trade-offs

- **Rebuilding the library after each delete.** Taking one song out of the tree in memory would be faster, but would be a second way to change the library. The rebuild also makes the list match the disk after a failure.
- **Files one by one, not one recursive delete.** It gives the order, the file name for the error and the handling of links.
- **A full scan at the next start.** Any change on disk causes one today. The cost is the same as after deleting a folder by hand.

## Risks

- **Deleting the wrong thing** is the one mistake that cannot be repaired. The rules of section 2 live in one class without UI, and most of the tests are about them.
- **File locks exist only on Windows.** The retry is covered by a unit test that holds a file open, in the Windows CI job. The game itself is checked there too: the E2E test deletes a song while its preview plays. Both jobs run on a manual run of the workflow on the branch, also for a draft PR.

## Choices where the ticket leaves room

- The folder also stays when it holds charts that the library does not know. The ticket only names other library songs.
- Songs behind a linked folder cannot be deleted in the game.
- After a failure the song stays in the list as long as one of its charts is left.
- If the files change while the prompt is open, nothing is deleted.
- After a failed delete, the song is missing on Recent and Bookmarks until they have loaded again.
- A `set.def` in a box folder stays when its charts go. The game ignores it then.
