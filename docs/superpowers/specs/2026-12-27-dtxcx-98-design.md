# DTXCX-98 Design: By level and By artist tabs in song select

## Ticket

- **Plane:** [DTXCX-98 — [Song Select] Browse songs by level and by artist (two new tabs)](https://app.plane.so/cwchanap/browse/DTXCX-98/) (was [HPA-1101](https://linear.app/cwchanap/issue/HPA-1101))
- **Mockups:** on the ticket. CX Neon: `01-neon-level-tab`, `02-neon-level-folder`, `03-neon-artist-tab`, `04-neon-artist-folder`. NX: `06-nx-level-tab`, `07-nx-level-folder`, `08-nx-artist-tab`. HTML: `song-select-tabs-neon-mockup.html`. The narrower header is in `01-neon-author-tab` on [DTXCX-87](https://app.plane.so/cwchanap/browse/DTXCX-87/)
- **Builds on:** DTXCX-100 (CX Neon song select, [PR #302](https://github.com/cwchanap/DTXManiaCX/pull/302)) and DTXCX-99 (icons), both done
- **Blocks:** DTXCX-87 (By author) and DTXCX-85 (Latest songs)

## Goal

Players can only browse songs by the folders on disk. Two new tabs sort the same library by drum level and by artist. Inside a level folder the player sees, and can start, only the difficulties in that range. Song select also returns to the tab, folder and song the player left.

## Scope

In scope, as one PR:

1. Two tabs after Bookmarks, on CX Neon and NX skins, with folders built in memory from the loaded library.
2. Level folders that offer only their own difficulties, from the list to the started chart.
3. Every tab remembers its place while the game runs.
4. The CX Neon look from the mockups, with a header sized for seven tabs.
5. Active tab, open folder and chosen chart level in the game state, for automated checks.

Non-goals:

- By author (DTXCX-87), Latest songs (DTXCX-85) and Delete (DTXCX-96). The mockups' `DEL Delete` hint is not drawn here.
- Search & Filter in the new tabs. It stays on All Songs, and so does its footer hint.
- Changes to the song database, scanning or files on disk.
- Remembering the tab after the game is closed.
- New art. The icons are already in `ui_icons.png`. NX skins keep the tab display they have today.

## Design

### 1. Structure

| Unit | Responsibility |
| -- | -- |
| `SongGroupBuilder` (new, `Lib/Song`) | Pure function: library songs in, folder nodes out. Holds the level ranges and the artist rules. No UI, no database |
| `SongGroupInfo` (new, on `SongListNode`) | Marks a folder as built by us: kind, stable key, and for a level folder its range |
| `SongBrowseState` (new, `Lib/Stage/SongSelection`) | One folder tab's place: top-level list, open folders, current list, breadcrumb, selected row |
| `SongSelectionStage` | Uses the active tab's browse state for opening, going back, restoring and showing a list. Owns input and policy as today |
| `SongSelectionTabs` | Active tab plus the Recent and Bookmarks lists as today. Keeps the active tab between visits |

By author later adds one builder rule and one browse state. That is the only extension point; there is no plug-in system for tabs.

### 2. Folders

The builder walks all songs of the applied library snapshot, through every folder. A song that appears twice in the tree counts once. Songs without a drum-slot chart are left out.

**By level.** 24 fixed ranges, lower bound included: 0.00–2.99, 3.00–3.99, 4.00–4.99, then steps of 0.50 up to 7.99, steps of 0.20 up to 8.99, steps of 0.10 up to 9.89, and 9.90–9.99, which also takes everything above. The level is the one the game shows (`GetDrumSlotLevel` with the rules of `ChartLevelFormatter`), compared as whole hundredths, so 2.99 and 3.00 never round into the wrong folder. Formatter and builder share one conversion. Empty folders are hidden. Folders go from low to high; songs by their lowest level in the range, then by title.

**By artist.** Names are trimmed and compared without case, so `Signal Coast` and ` signal coast ` share a folder, named as its first song by title writes it. Folders are in ordinal order without case, which puts Japanese names after Latin ones. `Unknown Artist` is last. Songs are in title order and keep all difficulties.

Folders are built when a new tab is first opened during a visit, and again when the library changes. This runs on the update thread. The PR reports the time for a library of 5,000 songs. If it takes longer than 50 ms, the work moves to the stage's existing background worker.

### 3. Only the difficulties in range

A song in a level folder is a **view node**: a second `SongListNode` for the same database song that lists only the charts in range. Its score slots and difficulty names are lined up with those charts, and the score objects are shared, not copied.

Every consumer already picks its charts from the node: the CX Neon cards, the NX status panel, the clear lamp, Left/Right, the hi-hat double hit, Random, loading, gameplay and results. They stay in range without knowing about levels. Three rules go with it:

- The difficulty cursor stays the player's preference. Passing a song with fewer charts does not change it.
- Left/Right and the hi-hat step from the chart shown on the row. Today stepping back starts from the raw cursor and does nothing when that lies past the song's last chart, which short lists would make common.
- Only the five slots song select can reach are considered, as on All Songs.

Bookmarks work unchanged, because both nodes point at the same database song. Scores are read when the folders are built, so a normal return from a song shows the new score. A save that finishes after its timeout, with song select already open, appears on the next visit, as on the Recent tab.

*Rejected:* passing a "current range" to every panel, stepper and stage. It touches about ten places, and one forgotten place starts a chart outside the range.

### 4. Browsing

Opening, Back and the Back and Random rows work as in All Songs folders, on keys, pads and clicks. "Is this All Songs?" checks in the stage are split by meaning: folder browsing applies to three tabs, Search & Filter to All Songs only. Specific points:

- An active All Songs filter must not affect the new tabs. Today `HandleActivateInput` and the status panel's folder hint look at the filter without checking the tab, so Enter would not open a folder.
- Random at the top of a new tab picks from all its folders, whatever the "random from sub-boxes" setting says. In a level folder it starts a chart in range.
- Escape, left crash or the Back row leaves a folder and selects that folder in the list. At the top of a tab, Escape goes to the title screen.
- The empty-library message and the preview picture follow the All Songs rules.

**Remembering the place.** Each folder tab keeps its browse state. Recent and Bookmarks keep only the selected song, and apply it when their rows arrive, because they load in the background. On return, folder and song are found again by a stable key: the path for a disk folder, `level:700` or `artist:<name>` for ours, and the existing song identity. If the folder is gone, the tab shows its top level. If only the song is gone, the first row is selected. This also covers a library reload from Config.

The video recorder prepares a chart on All Songs, wherever the player was. That stays.

### 5. CX Neon look

**Header.** The slots become 79 px wide with 4 px between them, a pitch of 83 px. Seven of them fit from x 667 to 1244, so DTXCX-87 and DTXCX-85 only add a table entry. The width no longer changes with the labels: a label goes under its icon as one short word (ALL, RECENT, BOOKMARKS, LEVEL, ARTIST) in the condensed face that is already loaded. The drum/keyboard switch and its click areas move 40 px to the left. By level uses the difficulty bars icon (cell 14), By artist the microphone (cell 20).

**Rows.** Only folders built by us get the new parts: a level badge or a 2x2 mosaic of jackets on the left, the folder icon before the name, and the song count on the right. The selected row adds a second line: `6 songs` for a level, `Drum levels 2.30 – 9.10` for an artist. Badge and count colours follow the mockup's six level bands. With fewer than four songs the mosaic repeats jackets.

**Left panel for a selected folder.** Name, `Drum charts from 7.00 to 7.49` or `Artist folder`, the counts SONGS, CHARTS and CLEARED, a large mosaic with the folder badge, the open hint, and IN THIS FOLDER with the first four songs, their level chips and `+ 2 more songs`. CLEARED counts songs with at least one cleared chart in this folder at the current play speed. All Songs folders, Back and Random keep the panels they have.

**Inside a folder.** The heading reads `BY LEVEL › 7.00 – 7.49` or `BY ARTIST › SIGNAL COAST`. When a level folder hides charts of the selected song, the note `Only charts in 7.00 – 7.49` stands above the cards. One chart uses the existing single wide card.

Mosaics use the list's jacket loading: off the update thread, shrunk to the size drawn, and released with the row.

### 6. NX skins

Folders are ordinary BOX bars, so they need no new drawing. The status panel shows only the difficulties in range because of section 3. As today, NX skins show no tab strip unless their theme turns it on; that optional strip gets the two extra words. The classic icon strip takes its cell from the tab number, which is wrong for the new tabs, so it gets an explicit tab-to-icon mapping. GALAXY WAVE's corner ring already hides itself on a tab without an icon.

### 7. Game state

`game_get_state` telemetry gets two fields next to `songSelectTab`:

- `songSelectFolder`: the name of the open folder, or null at the top of a tab.
- `selectedChartLevel`: the level of the chart that would start, for example `7.35`. The existing `selectedDifficulty` is only a slot number, which has another meaning inside a level folder.

## Affected files

| Area | Files |
| -- | -- |
| Song model | `SongSelectionTab.cs`, `SongListNode.cs`, `ChartLevelFormatter.cs`, new `SongGroupBuilder.cs` |
| Stage | `SongSelectionStage.cs`, `SongSelectionTabs.cs`, new `SongBrowseState.cs` |
| Neon view | `SongSelectionNeonLayout.cs`, `NeonIcon*.cs`, `NeonSongSelectContent.cs`, `NeonSongSelectView.cs`, `NeonLeftPanel.cs`, `NeonListPanel.cs`, `NeonListText.cs`, `SongListDisplay.cs` |
| Game state | `GameTelemetrySnapshot.cs`, `GameStateSnapshot.cs` |
| Tests | `DTXMania.Test`, `DTXMania.Automation.Tests`, `DTXMania.E2E` |

## Trade-offs

- **View nodes cost memory:** one small object per song and range, about four per song. They share charts, scores and jackets.
- **Moving All Songs into the shared browse state** touches code with many tests, but avoids a second and third copy of folder navigation. It is done first, on its own commit, with no change in behaviour.
- **The place is not saved to disk.** A restart opens All Songs.
- **Random in By level** picks a song-in-folder entry, so a song with charts in four ranges is four times as likely as one with a single chart. All entries are equally likely, which is simple and good enough.

## Choices where the ticket and mockups leave room

1. Opening a folder selects the Back row, like All Songs today. The HTML mockup selects the first song.
2. Leaving a folder selects that folder. All Songs jumps to the first row today and gets the same improvement, because the code is shared.
3. The Back row of a new folder keeps today's simple panel. The HTML mockup shows the folder panel there.
