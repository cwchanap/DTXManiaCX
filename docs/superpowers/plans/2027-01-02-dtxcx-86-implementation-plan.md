# DTXCX-86 Implementation Plan: Download a song from Latest songs

- **Plane:** [DTXCX-86](https://app.plane.so/cwchanap/browse/DTXCX-86/)
- **Spec:** [../specs/2027-01-02-dtxcx-86-design.md](../specs/2027-01-02-dtxcx-86-design.md)
- **Scope:** one PR.
- **Prerequisites:** none for building and testing; the fake server stands in for the library. Before the build starts, compare spec section 3 with what DTXWEB-33 and DTXWEB-34 say by then: the path, the size, and the single folder at the top of the ZIP.

## Single-PR checklist

Write each task's tests first. Tasks are in order; each ends with a green unit suite and its own commit.

### Task 1: The downloads folder

- [ ] `DownloadedSongs` and its path in `AppPaths`. One shared function adds downloads and bundled songs to the player's folders, used at the start and by the reload from Config (spec section 5).
- [ ] The "Downloaded" folder in All Songs, the same from a scan and from the database.
- [ ] The second rule for a downloaded song in `LatestSongsBuilder`.
- [ ] Tests:
  - One and two player folders, with and without downloads: the top level of the player's songs does not change. An empty or missing downloads folder shows nothing.
  - Search, Random, By level, By artist and By author include downloaded songs.
  - A song below `DownloadedSongs/<id>` counts as downloaded although size, level and BPM differ, and gets the list's author. The player's own author wins. An empty `<id>` folder does not count.

### Task 2: Adding one song to the library

- [ ] The new `SongLibrary` operation beside `DeleteSongAsync`, sharing its rebuild (spec section 4).
- [ ] One line in the log at every start: the library was scanned, or loaded from the database. Nothing says so today, and the checks need it.
- [ ] Tests, on real temp folders and a real database:
  - Only the new folder is read. Other songs, scores and bookmarks stay. One publication, and it is complete.
  - The next start needs no scan, with one song and with several added in a row. It does need one after a file was changed by hand.
  - Busy while a scan or a delete runs, and the other way round.
  - No chart, or an unreadable one: not added, no folder left, and the next start needs no scan.
  - A score saved during the rebuild is not lost.
  - A complete folder that was never imported is found at the next start.
- [ ] Time one adding with 5,000 songs in the library, Release build, median of ten runs, on the worker and in the update that applies it. Put the numbers in the PR next to those of a delete. A separate run, not a CI test.

### Task 3: Fetching, unpacking and the line

- [ ] The ZIP path in `OnlineLibraryClient` and `OnlineLibrary`, with its own time limit.
- [ ] `SongPackage` and the work folder, emptied at start.
- [ ] `SongDownloads`, made by the game and reached through `IStageGame`, and closed with it. Not in offline render.
- [ ] Tests, with a fake HTTP handler and a fake clock:
  - Three songs run one after the other, in order. A failed one does not stop the next. Asking twice changes nothing. A retry goes to the end.
  - Failed: 403, 404, 500, a redirect, no connection, no data for 30 seconds, too few and too many bytes, a broken ZIP, a ZIP with no folder or two at the top. Each leaves nothing behind, and a retry works.
  - A slow download that keeps sending for longer than 30 seconds is fine.
  - File times in the future are set to now. A file held open for a moment does not fail the move.
  - While adding is not allowed, finished songs wait and the next one is fetched.
  - Closing during a download ends quickly. After the next start the work folder is empty.

### Task 4: Song select

- [ ] Confirm asks for a download, by key, pad and click. Bookmark, E and Delete still do nothing on a song that is not downloaded.
- [ ] The stage allows adding under the conditions of spec section 4.
- [ ] The two values in the game state, with the contract tests and the text for failure logs.
- [ ] Tests:
  - Confirm starts, does nothing while waiting or downloading, and retries after a failure. On a downloaded song it starts the song as before.
  - When the song is added, the same row stays selected and turns into a downloaded one. Confirm then starts it.
  - Adding waits for a moving list, an open window and a stage change, and for the return from a played song.
  - After deleting a downloaded song its row shows the cloud, not 100%.

### Task 5: The look

- [ ] The icon sheet and the two frames in `tools/skingen`, and their paths.
- [ ] CX Neon row icon, caption, badge, strip and confirm button. NX icon and comment band (spec section 6).
- [ ] Positions, texts and ring steps come from pure functions with tests: 0%, 9%, 62%, 99%, 100%; 0.9, 11.2 and 120 MB; labels on and off; both footers.
- [ ] Device tests (`[GraphicsFact]`) draw the four Neon states and the three NX ones.

### Task 6: E2E

- [ ] `FakeLibraryServer` serves a generated ZIP with a playable song. Per song it can hold the answer, stop halfway, send a wrong size, a broken ZIP or another status, and it can switch while the game runs.
- [ ] `SongDownloadSmokeTests` on CX Neon: confirm on a listed song, held at about half, state and percent, release; the row is downloaded; confirm plays it to a cleared Result; delete it, and it is offered again. A second song fails first and works on retry. After a restart in the same sandbox that second song is still downloaded, and the log shows no scan.
- [ ] `LatestSongsSmokeTests`: confirm on a song that is not downloaded now starts a download, so its check changes to that.

### Task 7: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test` for `DTXMania.Test`, `DTXMania.Automation.Tests` and `DTXMania.VideoRecorder.Tests`
- [ ] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` and `python3 tools/skingen/skingen.py validate`
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, then `SongDownloadSmokeTests`, `LatestSongsSmokeTests` and `SongDeleteSmokeTests`
- [ ] Update the song system and song select parts of `CLAUDE.md`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough. Use Linux under Xvfb.

**Setup.** As for DTXCX-85: a sandbox from `E2EFixtureBuilder` with the bundled CX Neon skin, `LibraryUrl` set to the fake server, the mockups' songs in its list, and one song folder with a few local songs. The ZIPs hold real charts with sound. Checks read `game_get_state`, act with `game_send_key` and `game_click`, capture with `game_screenshot`, and read the game log, the sandbox folders and the fake server's request log. The local address must bypass the container's proxy (`NO_PROXY`).

Evidence goes into the PR, not into the repository.

| # | Criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Download and play | Confirm on a listed song while the server sends slowly. When it is done, confirm again, with AutoPlay | The percent rises to 100 and the state follows. Then `selectedSongDownloaded` is true on the same row. The song plays to Result with its notes judged, without a restart, and the log has no warning about a missing sound |
| A2 | Three in a row | Confirm on three songs quickly, then change tabs and come back | The request log shows one download at a time, in that order. The second and third are `Waiting` until their turn. All three end as downloaded |
| A3 | Browsing stays smooth | Hold Down through the list for ten seconds during a download, and again when a song is ready to be added | The selection keeps moving and the captures show no broken rows. The song is added only after the list rests |
| A4 | Finished during play | Start a download, start another song, let the download finish during it, and return | During play the library does not change. Back in song select the song is downloaded within a few seconds |
| A5 | Failures | The server stops halfway, sends a wrong size, sends a broken ZIP, answers 403. Another song waits behind each. Then the server works again, and confirm | State `Failed`, the waiting song still arrives, and neither `DownloadedSongs` nor the work folder holds anything of the failed one. Confirm downloads it |
| A6 | Closing during a download | Close the game at about half, then start it again | The game closes without delay. After the start nothing of the song is left, and it is offered again |
| A7 | Where it shows | Before and after the first download, with one song folder and with two: All Songs, By level, By artist, By author, and Search for the title | One new folder "Downloaded" on the top level of All Songs, after the player's own folders, everything else as before. The other tabs and the search find the song. Its author is the list's |
| A8 | A song like any other | Bookmark the downloaded song, play it, set another author, then delete it | Bookmark, score and author show on all tabs. After the delete its folder is gone and the same Latest row offers the download again. A new download brings it back |
| A9 | Next start | Restart twice, then once more with the server refusing | The log shows that the library was loaded without a scan. The songs are there. With the tab hidden, a downloaded song still plays from "Downloaded" |
| A10 | CX Neon visual parity | Captures in the states of `03`, `04`, `05` and the HTML mockup's `?s=waiting`, next to and laid over the mockups at 1280x720, with labels on and off and with both footers | Row icon, caption, badge, strip, bar and confirm button are within 3 px, with the same texts and colours. Not compared: jackets, the selection on the fourth row instead of the third, footer hints added since the mockups, and how the button is dimmed, which stays as DTXCX-85 made it |
| A11 | NX visual parity | GALAXY WAVE, the skin of the mockup, in the state of `07`, and also with a waiting and a failed song selected. The same three on the default NX skin | Icon and comment band match the mockup within 3 px, and the row stays dark until the song is complete. The new icons are there on both skins |
| A12 | Nothing else moved | The other six tabs on CX Neon and NX before and after this PR, without downloads | The captures are the same |
| A13 | No regression | Task 7 gates | All green, apart from failures that also happen on `main` in the same environment |

## After the merge

Not an acceptance criterion of this PR, because it needs the live library: one real download once DTXWEB-34 is live. It stays pending on DTXCX-86, like the check that DTXCX-85 is waiting for.
