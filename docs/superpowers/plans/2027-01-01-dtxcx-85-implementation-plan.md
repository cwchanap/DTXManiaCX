# DTXCX-85 Implementation Plan: Latest songs tab

- **Plane:** [DTXCX-85](https://app.plane.so/cwchanap/browse/DTXCX-85/)
- **Spec:** [../specs/2027-01-01-dtxcx-85-design.md](../specs/2027-01-01-dtxcx-85-design.md)
- **Scope:** one PR.
- **Prerequisites:** none for building and testing; a fake server stands in for the library. Before the build starts, compare spec sections 2 and 3 with what DTXWEB-33 and DTXWEB-34 say by then, above all the result of the sign-in check and the picture and sound types that the library sends (spec section 6).

## Single-PR checklist

Write each task's tests first. Tasks are in order; each ends with a green unit suite and its own commit that can be reviewed alone.

### Task 1: The library connection

- [ ] `OnlineSong` and `OnlineSongList`, `OnlineLibraryClient`, `OnlineLibrary` (spec sections 2 and 3), created by the game and reached through `IStageGame`. First request at game start, none in offline render.
- [ ] The `LibraryUrl` setting. `E2EFixtureBuilder` and `RecordingSandbox` write it empty; `DTXMANIA_DISABLE_ONLINE_LIBRARY` disables the library where a launch cannot seed `config.db`.
- [ ] The preview folder in `AppPaths`, emptied at start, and fetching files into it (spec section 6).
- [ ] Tests, with a fake HTTP handler:
  - A valid list gives a list; so does an empty one. 401, 403, 500, a redirect to a login page that would answer 200, an HTML page with 200, broken JSON, JSON without `songs`, no connection and no answer in time give none.
  - 304 keeps the same object. It also brings the list back after a refused request. 304 without an earlier list gives none.
  - Newest first, with two songs of one day; BPM with decimals; levels 73 and 735; lane order; a song without id or charts is left out.
  - Two requests at once send one. The last answer stays while one runs. An empty address sends nothing.
  - Files: ending by content type, a type the game cannot decode, fetched once per list for two callers, up to three pictures at a time inside four total fetches, a second preview sound that starts while the first still runs, a skipped request that is no longer wanted, a failed one that works the next time, a fetch that runs to its end and keeps its file after its caller gave up, no half-written file under the final name, and the folder is empty after a restart.
  - A changed list with the same song id while its old picture is still being fetched: the new one is fetched too, and stays the one in use when the old answer comes last. After a 304 nothing is fetched again.

### Task 2: Finding local songs, rows and authors

- [ ] `LatestSongsBuilder` with matching by file size and, as a second step, both kinds of rows (spec section 4). The list song on `SongListNode`. The cursor's key goes by library id; the key for deleting stays the local song's (spec section 4).
- [ ] Changing the difficulty counts charts instead of scores (`SongChartHelper.StepDifficulty`).
- [ ] The third set in `SongAuthors` and `authors.json` (spec section 7).
- [ ] Tests:
  - A match by any one of several charts, and none by a chart whose file is gone. No match if only size, level or BPM differs. BPM 134 and 134.004 match. Two list songs for one local song.
  - A downloaded row has the library's scores, bookmark and charts, and the library's own nodes do not change. A not-downloaded row has facts, cards and lane counts, and no path.
  - Difficulty: a song without scores steps through its charts and wraps, one with a single chart does not, and charts of the same level keep the list's order. Local songs and level folder entries step as before.
  - Two charts of the same level with different names and lane counts: two cards on CX Neon in two colours, and two cells in the NX panel, with the selection frame, name and lane graph following each step.
  - Authors: song before folder before list. "No author" beats the list on a song, and on a subfolder of a folder with an author. On a folder with nothing set above it leaves nothing behind (see the choices in the spec). A folder set later wins, and removing it brings the list's author back. Picking the list's author on a song removes its own setting. An old `authors.json` without the third map is read.
  - The third map is replaced only if it differs, and stays when there is no list. An unreadable file stays as it is.
- [ ] Time matching, making rows and saving `authors.json` for 2,000 list songs and 5,000 local songs, Release build, median of ten runs, and put the numbers in the PR. A separate run, not a CI test. Matching and saving together must stay under one 60 Hz frame (16 ms).

### Task 3: The tab

- [ ] `SongSelectionTab.LatestSongs`, the list of available tabs in `SongSelectionTabs`, and every place that walks all tabs (spec section 5), with the Neon header entry and the NX name in the same commit.
- [ ] Slot and highlight positions take the number of tabs everywhere, and the short forms are gone. `NeonSongSelectSmokeTests.ClickNeonTabAsync` changes here too, not in task 6.
- [ ] Taking over a new list: match at once, save the list's authors if they changed, make the rows when the tab is opened. The same after library and author changes. The request each time song select opens.
- [ ] The guards for confirm, bookmark, E and Delete on a song that is not downloaded.
- [ ] `latestSongCount` and `selectedSongDownloaded` in the game state, with the contract tests and the text for failure logs.
- [ ] Tests:
  - Six tabs without a list, seven with one, in order, by key, pad and click. No click area where no tab is drawn.
  - The tab appears and disappears while song select is open. If it was open, All Songs opens on its remembered row. With an overlay open or the list moving, the change waits. The Neon highlight stands on the active tab at once after the number of tabs changed.
  - By author shows a new list's authors although Latest songs was never opened.
  - The remembered row after leaving and re-entering, after Results, after a new list with songs above it, and after the selected song was removed from the list.
  - Adding and deleting a local song changes the row's state in place and keeps the selection.
  - Two list songs for one local song, with the second selected and the delete held back: neither row starts or plays its preview. After the delete the second is still selected and not downloaded. After a failed delete its preview comes back.
  - Confirm by key, pad and click, bookmark, E and Delete change nothing on a song that is not downloaded. All work on a downloaded one.
  - An empty list shows its message. There is no Random row, and Search & Filter does not open.

### Task 4: Pictures and preview sound

- [ ] The loader waits for a path before it takes a decode slot, for pictures and sounds (spec section 6).
- [ ] Row pictures, the big picture and the preview sound through it. Online rows reuse `SongListDisplay`'s visible-bar cache and ask only at rest.
- [ ] One shared place that finds the chart's own picture, used by rows, Chart author window and `PreviewImagePanel`, which takes it first.
- [ ] Tests:
  - Four fetches that hang do not hold up local pictures.
  - A fetch that already runs still puts its file into the folder after the player scrolled away or left song select, and the late picture or sound is dropped and released.
  - Nothing is asked for while the list moves. After it stops, only the rows in the visible 13-row window and the selected song, also for a row that came into the cache while the list moved. Local rows ask as before.
  - Three picture fetches held back and a fourth online row waiting: scrolling starts before a picture slot gets free. Nothing is asked for it, and the row is armed again at the next rest. A failed row does not ask at every rest; it asks again only after its bar left the cache and came back.
  - The selected song's sound starts while a full window of pictures is still waiting.
  - The sound of a song that is not downloaded, from the selection through the real loader: it plays once, in a loop, and stops when the selection moves on.
  - Silence for a song without a preview, and the default picture for one without an image or with a broken one.
  - Local songs: the picture named in the chart, then preview, jacket and banner, then the default. A named file that is missing falls through. One whose name differs only in upper and lower case is found.

### Task 5: The look

- [ ] The seven frames in `tools/skingen/neon_song_select.py`, and their paths. Both footer pictures lose their confirm plate, which becomes a frame of its own.
- [ ] CX Neon rows, selected plate, badge, strip, heading, counter and dimmed confirm (spec section 8).
- [ ] NX rows, comment band and footer band. `ui_icons.png` is loaded once and shared.
- [ ] Positions, sizes and text fitting come from pure functions with tests: short, 80-character and Japanese titles and artists; labels on and off; seven header slots clear of the hint switch; seven names and the playback caption inside the NX footer band; sizes like 0.9 MB, 11.2 MB and 120 MB; `03 / 1,932`.
- [ ] Device tests (`[GraphicsFact]`) draw the three Neon mockup states and the NX one.

### Task 6: E2E

- [ ] `FakeLibraryServer` in the E2E project: a small Kestrel server on a free loopback port, serving a generated list with pictures and sounds; its list answer can switch between the list, another status and a held answer while the game runs, and it logs every answer.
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
| A4 | Few requests | On CX Neon and the default NX skin: open the tab and rest. Hold Down past more than 100 songs, then rest. Reopen song select with an unchanged list. Once more with pictures that the server holds back, then switch to All Songs | While the list moves, no picture or sound is asked for. After it stops, only for rows on screen, at most 13 pictures on either skin, and for the selected song. Reopening gets a 304, and no file is fetched twice. Local pictures on All Songs appear while the server still holds the others |
| A5 | Pictures and sound | Rest on a song with both, one without a preview and one without a picture, then on a downloaded song. Then the server gives the first song another picture and size under the same id; reopen song select | Picture and sound of the first are fetched, the capture shows the picture, and the game log has no warning about the sound. That it is played and stopped is shown by the playback test of task 4, as a silent player writes no warning. The others fall back to silence and the default picture. The downloaded song asks for nothing. After the change the new size and the new picture show |
| A6 | Downloaded songs | On a song copied in by hand: bookmark it, then start it with AutoPlay and return | `selectedSongDownloaded` is true. The bookmark is on the Bookmarks tab. The right chart plays, and afterwards the same row is selected and shows the new score |
| A7 | Songs not downloaded | On a song with several charts: Right and Left, and hi-hat twice. Then confirm by Enter, ride and click, then B, E and Delete | `selectedSongDownloaded` is false. The difficulty steps through all charts and wraps, and level and notes follow. Nothing else changes: still in song select on the same row, no window, no bookmark. `selectedChartAuthor` is the list's |
| A8 | Changes on disk | Delete a downloaded song from the tab. Copy another listed song in and reload from Config | The first stays selected and becomes not downloaded. The second becomes downloaded. The count does not change |
| A9 | Authors | By author with two listed local songs without a setting, in different folders, one with its own author, one with "No author", and one in a folder with an author. Do not open Latest songs before this. Then set an author on the folder of the first. Restart with the server refusing | The first two have the list's author, the other three keep the player's. After the folder is set, the first follows the folder and the second keeps the list's author. After the restart nothing has changed: the second still has the list's author |
| A10 | Tab order | Tab, one floor tom and clicks on the Neon icons, seven times each | All Songs, Recent, Bookmarks, By level, By artist, By author, Latest songs, All Songs. Each click opens the tab it hits. The same with the server refusing, over six tabs |
| A11 | Temp folder | Look into the preview folder after A5, then restart with the server refusing | It holds the fetched files with the right endings, and is empty after the restart |
| A12 | CX Neon visual parity | Captures of the states `01`, `02` and `04`, next to and laid over the mockups at 1280x720. The other six tabs without a library before and after this PR, with the pad and the key footer | The other tabs look as before, the confirm button too, apart from big pictures that now follow `#PREIMAGE`. In the mockup states header, heading, counter, rows, selected plates, badge and strip are within 3 px, in the same order and colours. Not compared: jackets, the selection on the fourth row instead of the third, the confirm button's text, icon and brightness, the footer hints added since the mockups, and scores |
| A13 | NX visual parity | The default NX skin in the state of `06`. GALAXY WAVE on the same tab. The other six tabs on both skins before and after this PR | Rows, icons, shading and comment band match the mockup within 3 px. The ring is hidden. The other tabs look as before, apart from the new tab name and big pictures that now follow `#PREIMAGE` |
| A14 | Telling them apart | Captures on CX Neon and NX of a mixed list, a list with nothing downloaded, and both kinds selected, with labels on and off, and on CX Neon with both footers. Also `04` and the state `?s=old` of the HTML mockup for comparison | In every capture a row's state can be read from the row itself: icon, edge or outline, and picture brightness differ as in the spec. The CX Neon confirm button is dimmed on a song that is not downloaded and bright on a downloaded one, in both footers |
| A15 | Long and Japanese names | The 80-character song and a Japanese one, selected and not, on both skins, labels on and off | No text leaves its box or touches icon, level or neighbour. No `*` or empty boxes |
| A16 | Big picture of local songs | A local song whose `#PREIMAGE` is not called preview, jacket or banner, in All Songs on both skins | The big picture is the one the chart names |
| A17 | No regression | Task 7 gates | All green, apart from failures that also happen on `main` in the same environment |

## After the merge

Not an acceptance criterion of this PR, because it needs the live library and the owner's PC. It stays pending on DTXCX-85 until DTXWEB-34 is live: the game shows the tab with the Cloudflare One app connected, and not when it is disconnected.
