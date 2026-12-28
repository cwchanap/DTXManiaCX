# DTXCX-87 Design: By author tab and setting a chart's author

## Ticket

- **Plane:** [DTXCX-87 — [Song Select] Browse songs by chart author, and set the author of a song or folder](https://app.plane.so/cwchanap/browse/DTXCX-87/) (was [HPA-937](https://linear.app/cwchanap/issue/HPA-937))
- **Mockups:** on the ticket. CX Neon: `01-neon-author-tab`, `02-neon-author-folder`, `03-neon-set-author-song`, `04-neon-set-author-folder`. NX: `05-nx-author-tab`, `06-nx-author-window`. HTML: `by-author-neon-mockup.html`
- **Builds on:** DTXCX-98 (By level and By artist, [PR #310](https://github.com/cwchanap/DTXManiaCX/pull/310)) and DTXCX-99 (icons), both done
- **Blocks:** DTXCX-85 (Latest songs)

## Goal

Players want to browse by who made the chart. DTX files have no field for that, so the game cannot read it. The player sets the author of a song or of a whole folder in a small window, the game keeps it in its own file, and a new By author tab groups the library by it.

"Author" always means the maker of the chart, not the artist of the music.

## Scope

In scope, as one PR:

1. A By author tab after By artist, on CX Neon and NX skins.
2. A Chart author window, opened with E, that sets the author of a song or of any folder above it.
3. A small file for the player's settings in the app data folder.
4. The CX Neon look from the mockups, and a plain window on NX skins.
5. The selected song's author in the game state, for automated checks.

Non-goals:

- The Latest songs tab and authors from the online library (DTXCX-85), and Delete (DTXCX-96). The LATEST tab and the `DEL Delete` hint in the mockups are not drawn here.
- New art. Both icons are already in `ui_icons.png`: By author is cell 23, the yellow pencil is cell 19.
- Restyling Search & Filter. It keeps its plain look on every skin.
- Following songs that are moved or renamed outside the game, a screen to manage authors, undo, and importing or exporting the list.
- A text caret, paste, and typing text through the game API.

## Design

### 1. Structure

| Unit | Responsibility |
| -- | -- |
| `SongAuthors` (new, `Lib/Song`) | Immutable set of the player's settings. Answers "who is the author of this song or folder" and returns a changed copy. No file access |
| `SongAuthorStore` (new, `Lib/Song`) | Loads and saves the file and holds the current `SongAuthors`. Owned by the game next to `SongLibrary` and reached through `IStageGame` |
| `SongGroupBuilder` | One more rule: author folders |
| `ChartAuthorWindow` (new, `Lib/Stage/SongSelection`) | What the window knows and does: targets, typed text, rows, highlight, result. No drawing and no file access |
| `NeonAuthorWindow` (new) | Draws it in the CX Neon look. Owned and drawn by `NeonSongSelectView`, like the drum guide |
| `NxAuthorWindow` (new) | Draws it plainly on NX skins, in the stage's UI tree like Search & Filter |
| `SongSelectionStage` | Owns the E key, routes input to the window, saves the result and refreshes the list |

There is no shared base class for windows and no general "tag" system. DTXCX-85 can add its weaker list inside `SongAuthors` without touching the other units.

### 2. Whose author counts

A setting belongs to a chart file or to a folder on disk and holds a name, or an empty text for "No author". The author of a song is the first setting found on this way:

1. one of its own chart files,
2. the folder of its chart file,
3. each folder above that.

If there is none, the song has no author. The author of a folder is found the same way from step 2 on.

- **Songs.** Setting a song writes the name for all its chart files, because one folder can hold several songs. For the folders, a song counts as being where its first chart file by path is.
- **Always the library's song.** The selected row may know only part of a song's files, or old ones. An entry of a level folder holds just the charts in range, and Recent and Bookmarks can still show a cached row after the files changed. So the stage first finds the song in the applied library, by song ID and then by chart path. `SongSelectionLibraryIntake` already walks these identities and gets this one lookup. The author shown, the targets, saving and the game state all start from its answer. A row without one has no author, and E does nothing on it.
- **Paths.** Cleaned with `SongPathIdentity.Normalize` and compared with `LegacyAliasComparer`, which ignores case on Windows and macOS. The paths in the file are cleaned and put into maps with that comparer when they are read, because the JSON reader's own maps are always case-sensitive. Folders come from the file path, never from the box a song is shown in.
- **Going back to the folder's author.** A pick that equals what the song or folder would have without a setting of its own removes that setting. So picking the folder's author on a song makes it follow the folder again, and picking "No author" where nothing above sets one leaves nothing behind. Otherwise a song once set to "No author" would silently stay out when its folder gets an author later.
- **Names.** Trimmed, at most 40 characters. A typed name that differs only in case takes the spelling already in use.

### 3. The file

`authors.json` beside `songs.db` (`AppPaths`, so `DTXMANIA_APPDATA_ROOT` moves it too):

```json
{
  "songs": { "/songs/Winter pack/Evergreen/ext.dtx": "approvedtx" },
  "folders": { "/songs/Winter pack": "drumcraft", "/songs/Winter pack/Demo": "" }
}
```

- It is not part of `songs.db`, which is purged when its schema changes, and a scan never touches it. Entries for missing files stay; they do no harm and count again when the file comes back.
- It is read once, at the start of the game. A save writes a new file and moves it over the old one, on the update thread, because it is small and only happens when the player presses Enter. Memory changes only after the save worked.
- If the file exists but cannot be read, the game goes on without authors and never writes to it. The window then says so and cannot save. If a save fails, the window stays open and says so.
- `SongAuthors` is immutable and replaced as a whole, so the game API thread can read it safely.

### 4. By author tab

It works like By artist in every respect not listed here. `SongGroupBuilder` groups the same songs by author, A to Z without regard to case, and puts "No author" last. That folder has its own key, so it cannot be mistaken for an author who happens to be called "No author". The tab gets its own `SongBrowseState` and takes part in everything the other two do: reload, failed reload, return from Results, remembered row, Random and the empty message.

The three built tabs share one table in the stage: tab, browse state, builder. Pending library, reload, failed reload and the active tab go through the table, where today each of them names every tab. All Songs keeps its own field, because preparing a chart for the video recorder swaps it.

Cycle: All Songs, Recent, Bookmarks, By level, By artist, By author, All Songs. The game state reports the tab as `ByAuthor`.

The folders are built on the update thread like those of By artist. The work is the same plus a few map lookups for each song.

### 5. The window

**Opening.** E opens it on a song in any tab, and on a folder on disk in All Songs, also while a filter is active. It does nothing on Back, on Random, on the folders the game built, before the library has loaded, and while another overlay is open. It also needs a settled row: E is ignored while the list still scrolls, and while the rows of a new tab are waiting to be shown (`TabListNeedsRefresh`, as for Enter). So it never opens on the row the player is leaving. E is read like the bookmark key B, so injected keys work. If the player gave E to a system command in Config, it only does that, as with the CX Neon keys. Pads cannot open the window.

**Targets.** The first target is the selected song or folder. Then come the folders above it up to the song root that contains it (`SongLibraryScanner.FindContainingRoot`). A folder that holds no more songs than the target before it is skipped. Counts are songs in the applied library, the same ones By author lists. Targets hold paths, so a library reload behind the open window cannot make a save go wrong.

**Rows.** Authors with at least one song in the library, with their counts, in the order of the tab; "No author" is last. The author that counts for the current target, its own or one from a folder above, has the check mark and the highlight. A check mark on "No author" says there is none. A folder's author can have no songs left, when each song in it has another author. Without typed text that author is listed all the same, with the count 0, so Enter without moving never changes a setting to something else. The tab still shows only authors with songs. Typing shows only names that contain the text. The highlight goes to an exact match if there is one, else to the first row. Unless there is an exact match, the last row is `Add "…"`. Five rows show at a time and the highlight wraps around.

**Keys.** Up, Down and Tab move. Left and Right change the target and keep the typed text. Enter saves and closes, Escape and × close without a change, Backspace deletes. The text field always has the focus, so the rule of Search & Filter applies: remapped command keys are ignored, but arrows, Enter, Escape and pads work. Pads move, pick and cancel; they have no left and right. Clicks work on the arrows, the rows and ×. All other input is swallowed.

**The opening E.** The key press and its character arrive separately, and a held key repeats. The text field therefore drops `e` and `E` until the key was up once. `IInputManager` can only report a new key press today, so it gets `IsKeyDown`, which covers real and injected keys. The stage passes that to the window on every update.

**Text source.** The window shares the stage's text source with Search & Filter and does not make a second one. The source may be missing, as in most tests. Then the window still opens and works with arrows, pads and clicks, only without typing.

**Closing** clears queued commands, key repeats and the first half of a pad double hit, as closing the drum guide does.

**After saving.** No scan and no query. The By author folders are rebuilt on next use, and the CX Neon panel follows because the author is part of what it compares for changes. Only the By author tab changes its rows. Its cursor is worked out from the old list before that is dropped, and only after the save worked. This also happens when the change was made on another tab: By author then remembers the new row for its next visit, and the visible tab does not move.

- If the row under its cursor is still there, it stays selected.
- Otherwise the next song that is still there is selected, or the previous one if none follows. A cursor that was on a song never lands on Random or Back.
- If the folder is empty or gone, the list of authors opens on the folder of the author just picked, where the songs went.

### 6. Look

**CX Neon.**

- Header: one more entry in `SongSelectionNeonLayout.Tabs.Cells` with the caption AUTHOR and the heading BY AUTHOR. Slots, spacing and switch are already sized for seven tabs, so nothing else moves.
- Folder rows and folder panel are those of By artist. The line under the folder's name is "Charts by this author".
- The author stands with the pencil at the right end of the artist line of the selected song. It gets at most about half of the line, the artist gets the rest, and both are cut with "…". A folder on disk shows only an author set on that folder itself, after its counts, so the player sees where a setting was made. The window is the place that shows what a folder gets from above. "No author" shows nothing. The view compares this shown author, for songs and for disk folders, to know when to redraw its left side.
- Keyboard footer: E with the pencil, or with "Author" when labels are on, as the last hint before "?".
- `NeonSongSelectView` draws the window last, with its own canvas, fonts and default jacket. The window shares the drum guide's panel drawing, which comes from the same mockup style. It is as tall as its rows and stays centred. The picture is the song's jacket or a tile of the folder's first four jackets. The window loads the tile's pictures itself through the stage's `IBackgroundAssetLoader`, releases them when it closes or changes target, and drops one that arrives after that. `SongListDisplay` is not changed: its loader belongs to the bars of the list.

**NX skins.** Box bars as in By artist, no tab strip, no new art, no author in the song panels. The GALAXY WAVE ring hides as on the other two folder tabs. The window looks like Search & Filter there: a gray panel with a `Song:` or `Folder:` row between `<` and `>` (a folder with its song count), the text field, and the rows with a check mark and counts. It has no picture.

Japanese names have to draw on both looks. The CX Neon fonts already fall back. Search & Filter does not, so `NxAuthorWindow` follows the song list instead: two fonts, `DisplayText.SelectFont`, and `TextHelper.TruncateToWidth` for long names.

### 7. Game state

`selectedChartAuthor`: the author of the selected song, an empty text for a song without one, and null when no song is selected. The window itself is not in the game state; checks use captures and what happens after it closes.

## Affected files

- **New:** `SongAuthors`, `SongAuthorStore`, `ChartAuthorWindow`, `NeonAuthorWindow`, `NxAuthorWindow`, and their tests.
- **Tab:** `SongSelectionTab`, `SongGroupInfo`, `SongGroupBuilder`, `SongSelectionStage`, `SongSelectionLibraryIntake` (finding the library's song).
- **Look:** `SongSelectionNeonLayout`, `SongSelectionUILayout`, `NeonIconCells`, `NeonSongSelectContent`, `NeonLeftPanel`, `NeonFooter`, `NeonSongSelectView`, `NeonDrumGuide` (panel drawing shared).
- **Input:** `IInputManager`, `InputManager` and the two test doubles, for `IsKeyDown`.
- **Wiring and state:** `AppPaths`, `Game1`, `IStageGame`, `GameTelemetrySnapshot`, `GameStateSnapshot`.
- **Tests that change on purpose:** the tab cycles in `SongSelectionTabTests`, `SongSelectionStageFolderTabTests`, `NeonSongSelectSmokeTests` and `SongSelectCornerTabsSmokeTests`, and in `SongSelectionNeonLayoutTests` the slot, highlight and footer positions.

The gameplay and Config screens are not touched, so this can run next to DTXCX-102.

## Trade-offs

- **A JSON file, not a database.** A few hundred lines at most, readable and easy to back up. The cost is that every save writes the whole file.
- **Paths, not file hashes.** Hashes would survive a move, but need every chart read and still say nothing about folders. The ticket accepts this limit.
- **Two drawing classes for one window.** The looks share no measurements. The behaviour is shared and tested once.
- **Search & Filter stays gray on CX Neon.** It will look plainer than the new window. Restyling it is a ticket of its own.

## Risks

- **Typed text only works with a real window.** The game API can press keys but not type. Unit tests cover the text field through the existing text source interface, and the acceptance run types with `xdotool`.
- **`SongSelectionStage` is large already.** The window's rules live in `ChartAuthorWindow`; the stage gets only the key, the routing and the refresh.

## Choices where the ticket and mockups leave room

- Picking what already applies from above removes the own setting (section 2).
- Typing part of an existing name and pressing Enter picks the highlighted author. To add "approve" while "approvedtx" exists, move down to `Add "approve"`. This is how the mockup works.
- When a folder empties, the cursor goes to the folder the song moved to.
- E is ignored while the list scrolls, instead of opening on the row it is heading for.
- The bundled Practice songs can be set like any other song. Their paths belong to the installed game, so an author set there is lost if the game is moved.
