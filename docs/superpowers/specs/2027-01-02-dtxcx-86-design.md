# DTXCX-86 Design: Download a song from Latest songs

## Ticket

- **Plane:** [DTXCX-86 — [Song Select] Download a song from Latest songs and add it to the library](https://app.plane.so/cwchanap/browse/DTXCX-86/) (was HPA-936)
- **Mockups:** on the ticket. CX Neon: `03-neon-latest-downloading`, `04-neon-latest-downloaded`, `05-neon-latest-failed`. NX: `07-nx-latest-downloading`. The linked HTML mockup also has the waiting state (`?s=waiting`)
- **Builds on:** DTXCX-85 (the tab, merged in PR #324) and DTXCX-96 (delete, merged)
- **Needs for real use:** DTXWEB-33 and DTXWEB-34. Neither is built, so this is built and tested against a fake server, as DTXCX-85 was. See Risks

## Goal

The player finds a song on the Latest songs tab, presses confirm, and plays it a moment later. No browser, no unpacking by hand, no restart. Downloads go on while the player browses or plays.

## Scope

In scope, as one PR:

1. Confirm on a song that is not downloaded starts its download. One runs at a time, the others wait in line.
2. The finished song joins the library while the game runs, without a scan of the other songs.
3. The game's own folder for downloaded songs, shown as "Downloaded" in All Songs.
4. The looks for downloading, waiting and failed, on CX Neon and NX skins.
5. Download state in the game state, for automated checks.

Non-goals:

- Cancelling, pausing, resuming a half download, several downloads at once, and keeping the line for the next start.
- Updating a song that changed in the library. Delete it and download it again.
- A place on the Config screen, a check of free disk space, and a message about why a download failed. The log says why.
- Checksums and hardening against a hostile ZIP. The library is the owner's own.

## Design

### 1. Structure

| Unit | Responsibility |
| -- | -- |
| `SongDownloads` (new, `Lib/Song/Online`) | Game-owned, reached through `IStageGame` like `OnlineLibrary`. The line of downloads, one state per song, and the order of steps: fetch, unpack, add |
| `OnlineLibraryClient` | One more path: the song's ZIP. Stays the only unit that knows addresses, headers and status codes |
| `SongPackage` (new) | From a ZIP file to a complete song folder in the work folder. No network, no library |
| `DownloadedSongs` (new, next to `BundledSongs`) | Where downloaded songs live, and which folder belongs to which library id |
| `SongLibrary` | Adds one song folder to the library (section 4) |
| `LatestSongsBuilder` | A second way to recognise a downloaded song (section 5) |
| `SongSelectionStage` | Confirm asks for a download, and the stage says when a song may be added |
| Neon and NX drawing | The looks (section 6) |

The song list, the strip and the footer read a song's state from `SongDownloads` when they draw. There are no events, and nothing about downloads is stored in rows or cached row pictures, so progress never rebuilds the list.

### 2. The line

A song is in one of five states: none, waiting, downloading (with the bytes so far), failed, added.

- Confirm puts a song with the state none or failed at the end of the line. On a waiting or downloading song it does nothing. A failed song never holds up the next one.
- The line lives as long as the game. Changing tabs, playing a song, or the tab disappearing does not touch it. Closing the game ends it.
- **Added** means: in the library, but song select does not show it yet. The row keeps showing 100% until the stage has applied that library version. After that only the library counts, so a song that is deleted later shows the cloud again.

### 3. From the server to a finished folder

- `GET {library}/library/songs/{id}/download`. Only `200` counts, redirects are not followed, as for the list. The number of bytes received must be the list's `bytes`.
- The 10 second limit of the other requests would stop every larger song. A download fails instead when no data arrives for 30 seconds.
- Work happens in `Cache/LibraryDownloads` in the app data folder: same disk as the target, outside every song folder. It is emptied in the background at every start, before the first download. That is the only clean-up needed after a crash.
- The ZIP is unpacked there. It must hold exactly one folder at the top, as DTXWEB-33 writes it. That folder becomes `DownloadedSongs/<id>` in one move, so the song folder appears complete or not at all. The ZIP's own folder name is not kept, and so Delete (DTXCX-96) removes the whole `<id>` folder.
- File times from the ZIP that lie in the future are set to now. ZIP times carry no time zone, and a file from "tomorrow" would trigger a full scan at every start.
- If the move is refused because a file is in use, it is tried again for up to 2 seconds, as Delete does. On Windows a virus scanner often holds new files for a moment.
- Any error at any step means: failed, its files are removed, one line in the log, next song.

### 4. Adding one song to the library

`SongLibrary` gets one operation next to `DeleteSongAsync`. It uses the same parts and the same rules:

1. It takes the scan's slot, so a scan, a delete and an adding never overlap. If the slot is taken, the song waits and is tried again.
2. It reads and imports only the new folder, with the code of the normal scan. Other songs in the database are not touched, because the import is limited to that folder.
3. It rebuilds the list from the database and publishes it once, sharing Delete's rebuild with its second try after a score save. Song select never sees half a list.
4. It sets the "last read" time of the downloads folder to a moment after the import. A normal scan uses its start minus 5 seconds. Here that would be before the new files, and the next start would scan everything again.

If the folder has no chart, or one that the game cannot read, the song failed and its folder is removed again. Otherwise the downloads folder would count as unfinished and be scanned at every start. If the game dies between the move and the import, the next start finds a complete new folder and reads it like any other new song.

The game does not log today whether a start scanned the songs. It gets one line for that, so that step 4 can be checked.

**When.** Moving and importing happen only while song select is open, its list rests, and no window or stage change covers it. These are the conditions under which DTXCX-85 takes over a new list. So a rebuild never falls into a scroll or a song being played. Fetching and unpacking go on at any time, and a song that finishes during play joins when song select opens again.

### 5. The downloads folder

- `DownloadedSongs` in the app data folder, one folder per song, named by library id. It is made with the first finished song, so a failed first download leaves no empty song folder behind.
- It is read next to the player's song folders. The two places that add `BundledSongs` today, the start and the reload from Config, call one shared function that adds both. The order is the player's folders, downloads, bundled songs.
- All Songs shows it as one folder, "Downloaded", always. It does not count when the library decides whether the player's folders get a folder each, so with a single song folder the top level stays as it is. Without songs in it the folder is not shown.
- It is not read-only like the bundled songs. Delete, bookmarks, authors, scores, By level, By artist and By author work without special cases.
- **Downloaded or not.** DTXCX-85 compares file size, level and BPM. Now a list song is also downloaded if the applied library has a song with a chart below `DownloadedSongs/<id>`. So it stays downloaded when the library gets a newer version or the player edits the chart. This looks at the library, not at the disk. The list's author then follows through the existing matching, and the player's own setting wins as before.

### 6. Look

Everything is from the mockups. New pictures are a ring, its filling in steps, three dots and a warning triangle, on one small sheet drawn by `tools/skingen`, white and coloured in code. NX skins find it the way they find `ui_icons.png`. The failed strip and the failed badge are two more `5_neon_*` frames. There is no painted art, so no [Art] ticket.

| | Downloading | Waiting | Failed |
| -- | -- | -- | -- |
| Row icon and badge | ring that fills clockwise | three dots | red warning triangle, red badge |
| Caption with labels | `62%` | WAITING | FAILED |
| Neon strip | bar behind `62%` and `6.9 / 11.2 MB` | "Waiting" and the size | red strip, "Download failed", the size, reset icon in a red hexagon |
| Neon confirm | dimmed | dimmed | bright, reset icon, key footer RETRY |
| NX comment band | `Downloading 62%` | `Waiting` | `Download failed` in light red |

- The row keeps the look of a song that is not downloaded until it is complete. Then it gets the solid look and the check, and the strip gives way to the best score.
- With nothing started, the confirm button is now bright, with the cloud, and the key footer says DOWNLOAD.
- Percent is rounded down. 100% stands only when all bytes are there.
- Accepting a download makes the cursor sound. No new sound.

### 7. Game state

- `selectedSongDownloadState`: `None`, `Waiting`, `Downloading`, `Failed` or `Added` for a row of this tab that is not downloaded, otherwise null.
- `selectedSongDownloadPercent`: 0 to 100 while downloading, otherwise null.

## Affected files

- **New:** `SongDownloads`, `SongPackage`, `DownloadedSongs`, the icon sheet and the two frames, and tests.
- **Online:** `OnlineLibraryClient`, `OnlineLibrary`.
- **Library:** `SongLibrary`, `SongHierarchyBuilder` (the "Downloaded" folder), `LatestSongsBuilder`, `StartupStage`, `SongLibraryReloadService`.
- **Song select:** `SongSelectionStage`, `SongSelectionOnlineList`.
- **Look:** `NeonLeftPanel`, `NeonListPanel`, `NeonFooter`, `NeonSongSelectView`, `SongSelectionNeonLayout`, `SongListDisplay`, `SongSelectionUILayout`, `LatestSongsText`, `TexturePath`, `tools/skingen`.
- **Wiring:** `AppPaths`, `Game1`, `IStageGame`, the game state and its snapshot in `DTXMania.Automation`, `FakeLibraryServer`.

## Trade-offs

- **One at a time.** Songs are about 10 MB. Two at once would hardly be faster, and would need a second progress bar.
- **The line is lost when the game closes.** Keeping it needs a file and rules for a library that changed meanwhile. Pressing confirm again is one key.
- **Import only while song select rests.** A finished song may wait a moment. In return nothing of this runs during a song.
- **The whole list is rebuilt from the database for each new song,** as for a delete. Adding one row in place would be faster, but would be a second way to build the tree that has to agree with the first. The plan measures the time.
- **Recognising songs by folder name** needs no new column and no extra file, and it survives a rebuilt `songs.db`.

## Risks

- **The server does not exist yet.** The path, the size rule and the single top folder come from the tickets. Each is read in one place. Compare them with DTXWEB-33 and DTXWEB-34 before the build starts.
- **Size not stated.** A streamed answer may come without a length. The list's `bytes` is therefore the measure, also for the percent.
- **Against the real library** this can only be checked after DTXWEB-34 is live. That is part of the rollout and not of this PR.

## Choices where the ticket and mockups leave room

- 30 seconds without data count as a failed connection.
- A song with a chart that the game cannot read counts as failed, also if its other charts are fine.
- A song that finished during play, when the game is closed before song select opens again, is not kept.
- A retry goes to the end of the line.
- The folder is called `DownloadedSongs` on disk and "Downloaded" in the game.
