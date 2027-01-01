# DTXCX-85 Implementation Plan: Latest songs tab

- **Plane:** [DTXCX-85](https://app.plane.so/cwchanap/browse/DTXCX-85/)
- **Spec:** [../specs/2027-01-01-dtxcx-85-design.md](../specs/2027-01-01-dtxcx-85-design.md)
- **Scope:** one PR.
- **Prerequisites:** none for building and testing; a fake server stands in for the library. Before the build starts, compare spec sections 2 and 3 with what DTXWEB-33 and DTXWEB-34 say by then, above all the result of the sign-in check.

## Single-PR checklist

Write each task's tests first. Tasks are in order; each ends with a green unit suite and its own commit.

### Task 1: The library connection

- [ ] `OnlineSong` and `OnlineSongList`, `OnlineLibraryClient`, `OnlineLibrary` (spec sections 2 and 3), created by the game and reached through `IStageGame`. First request at game start, none in offline render.
- [ ] The `LibraryUrl` setting. `E2EFixtureBuilder` and `RecordingSandbox` write it empty.
- [ ] The preview folder in `AppPaths`, emptied at start, and fetching files into it (spec section 6).
- [ ] Tests, with a fake HTTP handler:
  - A valid list gives a list; so does an empty one. 401, 403, 500, a redirect to a login page that would answer 200, an HTML page with 200, broken JSON, JSON without `songs`, no connection and no answer in time give none.
  - 304 keeps the same object. It also brings the list back after a refused request. 304 without an earlier list gives none.
  - Newest first, with two songs of one day; BPM with decimals; levels 73 and 735; lane order; a song without id or charts is left out.
  - Two requests at once send one. The last answer stays while one runs. An empty address sends nothing.
  - Files: ending by content type, unknown type, fetched once for two callers, four at a time, a skipped request that is no longer wanted, a failed one that works the next time, and the folder is empty after a restart.

### Task 2: Finding local songs, rows and authors

- [ ] `LatestSongsBuilder` with matching and both kinds of rows (spec section 4). The list song on `SongListNode`, and the row identity by library id.
- [ ] The third set in `SongAuthors` and `authors.json` (spec section 7).
- [ ] Tests:
  - A match by any one of several charts. No match if only size, level or BPM differs. BPM 134 and 134.004 match. Two list songs for one local song.
  - A downloaded row has the library's scores, bookmark and charts, and the library's own nodes do not change. A not-downloaded row has facts, cards and lane counts, and no path.
  - Authors: song before folder before list. "No author" beats the list on a song, and on a subfolder of a folder with an author. On a folder with nothing set above it leaves nothing behind (see the choices in the spec). A folder set later wins, and removing it brings the list's author back. Picking the list's author on a song removes its own setting. An old `authors.json` without the third map is read.
  - The third map is replaced only if it differs, and stays when there is no list. An unreadable file stays as it is.
- [ ] Time matching and building for 2,000 list songs and 5,000 local songs, Release build, median of ten runs, and put the number in the PR. A separate run, not a CI test.

### Task 3: The tab

- [ ] `SongSelectionTab.LatestSongs`, the list of available tabs, and every place that walks all tabs (spec section 5), with the Neon header entry and the NX name in the same commit.
- [ ] Taking over a new list, rebuilding after library and author changes, saving the list's authors, and the request each time song select opens.
- [ ] The guards for confirm, bookmark, E and Delete on a song that is not downloaded.
- [ ] `latestSongCount` and `selectedSongDownloaded` in the game state, with the contract tests and the text for failure logs.
- [ ] Tests:
  - Six tabs without a list, seven with one, in order, by key, pad and click. No click area where no tab is drawn.
  - The tab appears and disappears while song select is open. If it was open, All Songs opens on its remembered row. With an overlay open the change waits until it closes.
  - The remembered row after leaving and re-entering, after Results, after a new list with songs above it, and after the selected song was removed from the list.
  - Adding and deleting a local song changes the row's state in place and keeps the selection.
  - Confirm by key, pad and click, bookmark, E and Delete change nothing on a song that is not downloaded. All work on a downloaded one.
  - An empty list shows its message. There is no Random row, and Search & Filter does not open.

### Task 4: Pictures and preview sound

- [ ] Row pictures, the big picture and the preview sound through the fetch step (spec section 6).
- [ ] `PreviewImagePanel` takes the chart's own picture first.
- [ ] Tests:
  - Nothing is asked for while the list moves. After it stops, only the rows on screen and the selected song. Results that come late are dropped and released.
  - Silence for a song without a preview, and the default picture for one without an image or with a broken one.
  - Local songs: the picture named in the chart, then preview, jacket and banner, then the default. A named file that is missing falls through.

### Task 5: The look

- [ ] The five frames in `tools/skingen/neon_song_select.py`, and their paths.
- [ ] CX Neon rows, selected plate, badge, strip, heading, counter and dimmed confirm (spec section 8).
- [ ] NX rows, comment band and footer band.
- [ ] Positions, sizes and text fitting come from pure functions with tests: short, 80-character and Japanese titles and artists; labels on and off; seven header slots clear of the hint switch; seven names and the playback caption inside the NX footer band; sizes like 0.9 MB, 11.2 MB and 120 MB; `03 / 1,932`.
- [ ] Device tests (`[GraphicsFact]`) draw the three Neon mockup states and the NX one.

### Task 6: E2E

- [ ] `FakeLibraryServer` in the E2E project: runs on a free local port, serves a generated list with pictures and sounds, can switch its answer (list, 304, 401, 403, login redirect, HTML, silence) while the game runs, and logs every request.
- [ ] `LatestSongsSmokeTests`: a mixed list on CX Neon; count, first title and `selectedSongDownloaded`; confirm on a song that is not downloaded stays in song select; confirm on the downloaded one plays it and returns to the same row; then the server refuses, and after the next visit the tab is gone and All Songs is open.
- [ ] The existing tab cycles stay at six, because their fixtures have no library.

### Task 7: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test` for `DTXMania.Test`, `DTXMania.Automation.Tests` and `DTXMania.VideoRecorder.Tests`
- [ ] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` and `python3 tools/skingen/skingen.py validate`
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, then `LatestSongsSmokeTests`, `NeonSongSelectSmokeTests` and `SongSelectCornerTabsSmokeTests`
- [ ] Update the song select and song system parts of `CLAUDE.md` for the new units, the setting and the temp folder

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough. Use Linux under Xvfb.

**Setup.** A sandbox from `E2EFixtureBuilder` with the bundled CX Neon skin, API key and port matching the MCP server, and `LibraryUrl` set to the fake server. A script writes:

- the fake library: the mockups' songs, filled up to 1,932 so that the counter has its real width, among them one with an 80-character title and artist, Japanese ones, one without a preview and one without a picture;
- the local library: real charts for the mockups' downloaded songs, copied in by hand under other folder names, with matching size, level and BPM in the list, and some songs that are not in the list.

The game runs from a copy of the build output without its `BundledSongs` folder, so that counts match. Checks read `game_get_state`, act with `game_send_key` and `game_click`, capture with `game_screenshot`, and read the request log of the fake server. Pads use seeded `MIDI.<note>` rows and `DTXMANIA_ENABLE_SIMULATED_MIDI=1`, with the notes sent by `JsonRpcGameClient.SendMidiNoteAsync`, as in `NeonSongSelectSmokeTests`. The local address must bypass the container's proxy (`NO_PROXY`).

Evidence goes into the PR, not into the repository.

| # | Criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | The list | Open the tab. Step through the first ten songs and five others, one reached by wrapping upwards | `latestSongCount` is 1932. Order, titles, artists, levels, BPM, length and note count are those of the fake list |
| A2 | No access, no trace | One start each with 401, 403, a redirect to a login page that answers 200, an HTML page with 200, a closed port, and a server that never answers | `latestSongCount` stays null. Captures show six tabs and no message. Tab goes through six tabs. The redirect target gets no request. Song select is ready and moves while the silent server still holds the request |
| A3 | Access comes and goes | Start refused, then allow and reopen song select. Open the tab, play a local song from it, refuse meanwhile, and return | The tab appears without a restart. After the refusal All Songs is open, the tab is gone from header and cycle, and the other tabs work |
| A4 | Few requests | Open the tab and rest. Hold Down past more than 100 songs, then rest. Reopen song select with an unchanged list | While the list moves, no picture or sound is asked for. After it stops, only for rows on screen. Reopening gets a 304, and no file is fetched twice |
| A5 | Pictures and sound | Rest on a song with both, one without a preview and one without a picture, then on a downloaded song | Picture and sound of the first are fetched, the capture shows the picture, and the game log has no warning about the sound. The others fall back to silence and the default picture. The downloaded song asks for nothing |
| A6 | Downloaded songs | On a song copied in by hand: bookmark it, then start it with AutoPlay and return | `selectedSongDownloaded` is true. The bookmark is on the Bookmarks tab. The right chart plays, and afterwards the same row is selected and shows the new score |
| A7 | Songs not downloaded | Confirm by Enter, ride and click, then B, E and Delete | `selectedSongDownloaded` is false. Still in song select on the same row, no window, no bookmark |
| A8 | Changes on disk | Delete a downloaded song from the tab. Copy another listed song in and reload from Config | The first stays selected and becomes not downloaded. The second becomes downloaded. The count does not change |
| A9 | Authors | By author with one listed local song without a setting, one with its own author, one with "No author", and one in a folder with an author. Then set an author on the folder of the first. Restart with the server refusing | The first has the list's author, the other three keep the player's. After the folder is set, the first follows the folder. After the restart nothing has changed, and By author still shows the list's authors |
| A10 | Tab order | Tab, one floor tom and clicks on the Neon icons, seven times each | All Songs, Recent, Bookmarks, By level, By artist, By author, Latest songs, All Songs. Each click opens the tab it hits |
| A11 | Temp folder | Look into the preview folder after A5, then restart with the server refusing | It holds the fetched files with the right endings, and is empty after the restart |
| A12 | CX Neon visual parity | Captures of the states `01`, `02` and `04`, next to and laid over the mockups at 1280x720 | Header, heading, counter, rows, selected plates, badge and strip are within 3 px, in the same order and colours. Not compared: jackets, the selection on the fourth row instead of the third, the confirm button's text, icon and brightness, the footer hints added since the mockups, and scores |
| A13 | NX visual parity | The default NX skin in the state of `06`. GALAXY WAVE on the same tab. The other six tabs on both skins before and after this PR | Rows, icons, shading and comment band match the mockup within 3 px. The ring is hidden. The other tabs look as before, apart from the new tab name and big pictures that now follow `#PREIMAGE` |
| A14 | Telling them apart | Captures on CX Neon and NX of a mixed list, a list with nothing downloaded, and both kinds selected, with labels on and off. Also `04` and the state `?s=old` of the HTML mockup for comparison | In every capture a row's state can be read from the row itself: icon, edge or outline, and picture brightness differ as in the spec |
| A15 | Long and Japanese names | The 80-character song and a Japanese one, selected and not, on both skins, labels on and off | No text leaves its box or touches icon, level or neighbour. No `*` or empty boxes |
| A16 | Big picture of local songs | A local song whose `#PREIMAGE` is not called preview, jacket or banner, in All Songs on both skins | The big picture is the one the chart names |
| A17 | No regression | Task 7 gates | All green, apart from failures that also happen on `main` in the same environment |
