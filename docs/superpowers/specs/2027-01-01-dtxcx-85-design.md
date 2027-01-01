# DTXCX-85 Design: Latest songs tab

## Ticket

- **Plane:** [DTXCX-85 — [Song Select] Latest songs tab: try other authors' songs before downloading them](https://app.plane.so/cwchanap/browse/DTXCX-85/) (was HPA-935)
- **Mockups:** on the ticket. CX Neon: `01-neon-latest-tab`, `02-neon-latest-labels`, `04-neon-latest-downloaded`. NX: `06-nx-latest-tab`
- **Builds on:** DTXCX-98, DTXCX-87, DTXCX-99 (icons) and DTXCX-100, all done
- **Needs for real use:** DTXWEB-33 (weekly import) and DTXWEB-34 (the protected `/library` paths). Neither is built. This plan uses the answer format fixed in the tickets and is tested against a fake server, so the code does not have to wait. See Risks
- **Blocks:** DTXCX-86 (download)

## Goal

Other authors publish charts every week. The player wants to look at and listen to them in the game before downloading, and to see at a glance which ones are already on the PC. Only someone with Zero Trust access to the library may see that the feature exists.

## Scope

In scope, as one PR:

1. A seventh tab, Latest songs, after By author, on CX Neon and NX skins. It is there only while the library answers.
2. A flat list of every song in the library, newest first, with picture, preview sound and chart facts.
3. Two looks: downloaded and not downloaded.
4. The list's chart authors as the weakest source of a local song's author.
5. The chart's own `#PREIMAGE` in the big picture, for local songs too.
6. Two new values in the game state, for automated checks.

Non-goals:

- Downloading (DTXCX-86). Confirm does nothing on a song that is not downloaded.
- A login, key or sign-in window in the game. The Cloudflare One app on the PC signs the requests in.
- Search & Filter, Random and folders on this tab, and a setting for it on the Config screen.
- Keeping the list or the previews for the next start, retries, and a message about why the tab is missing.
- Hardening against a hostile library server. It is the owner's own.

## Design

### 1. Structure

| Unit | Responsibility |
| -- | -- |
| `OnlineSong`, `OnlineSongList` (new, `Lib/Song/Online`) | The library's answer as immutable data, newest first. Reads the JSON and says whether it is a valid list |
| `OnlineLibraryClient` (new) | The HTTP contract: list, picture, preview sound. Owns the `HttpClient`. The only unit that knows addresses, headers and status codes |
| `OnlineLibrary` (new) | Game-owned, reached through `IStageGame` like `SongAuthorStore`. Holds the current list or nothing, asks for it, and keeps the temp folder with preview files |
| `LatestSongsBuilder` (new, pure) | From the list and the applied library: finds the local song for each list song, makes the tab's rows, and gives the list's authors by chart file |
| `SongAuthors`, `SongAuthorStore` | One more, weakest set of authors |
| `SongSelectionStage` | Which tabs there are now, taking over a new list, what confirm, bookmark and the preview do on an online row |
| Neon and NX drawing | The looks (section 6) |

`OnlineLibrary.Current` is the list, or null when the tab must not show. The stage compares that reference on each update. There are no events and no status values, because nothing in the game may say why the tab is missing. DTXCX-86 adds one path to the client and one action to confirm.

### 2. Access is the list request

- The game asks for `GET {library}/library/songs` in the background when it starts, and again each time song select opens. A request that is still running is shared, not repeated.
- Only two answers count: `200` with a valid list, and `304` after an earlier valid list in this run. Redirects are not followed, because a redirect is the login page. Everything else sets `Current` to null: another status, other content, no network, or no complete answer within 10 seconds.
- While a request runs, the last answer stays. So song select never waits, and the tab comes or goes when the answer arrives.
- The last valid list stays in memory with its ETag also while the tab is hidden. An unchanged list keeps the same object, and then nothing is rebuilt.
- A failed request writes one line to the log, at information level, without the address.
- **Address.** `LibraryUrl` in `config.db`, without a place on the Config screen. Its default is the word `Default`, which stands for the built-in address `https://api.dtx.hapadona.com`, in the same way as `SkinPath`. So a saved config never pins an old address. An empty value turns the feature off. The E2E fixtures and the `dtx-video` sandbox write the empty value, and offline render never asks, so tests and recordings make no requests.

### 3. The list

```json
{"songs":[{"id":"approvedtx-4821","title":"…","artist":"…","author":"approvedtx","published":"2026-12-16",
  "bpm":134,"seconds":242,"bytes":11743232,"image":true,"preview":true,
  "charts":[{"label":"MASTER","level":780,"bytes":48213,"notes":[0,0,0,0,0,0,0,0,0,0]}]}]}
```

- Valid means: a JSON object with a `songs` array. An empty array is valid. A single song without a usable id or without charts is left out. Ids are `[a-z0-9-]` only, because they go into addresses and file names.
- `level` is the raw `#DLEVEL` (73 or 735), as in `SongChart.DrumLevel`. `notes` are the ten lanes in the game's lane order: LC, HH, LP, SN, HT, BD, LT, FT, CY, RD.
- Order: by `published`, newest first. Songs of the same day keep the order of the answer.
- Reading the answer runs on a worker. Nothing goes into `songs.db`.

### 4. Downloaded or not

A list song is downloaded if the applied library has a song with a chart of the same file size, drum level and BPM as one of its charts. BPM counts as equal within 0.01. `SongChart` has the size of every chart, so no file is read, and songs added by hand are found too.

Every row is a node of its own and carries its list song:

- **Downloaded:** a view of the library's node with all its charts, as the By level tab makes them today. So panel, best scores, bookmark, author, delete and start work without special cases. Title, artist, picture and sound are the local ones. Only the date comes from the list.
- **Not downloaded:** a node with in-memory charts that hold title, artist, BPM, length, levels and note counts, and no file path. Existing panels can draw it. It has no scores, no bookmark and no author setting.

The rows are built on the update thread when the tab is first shown, and again when the list, the applied library or the authors change. The remembered row goes by the library id. So a song keeps its place when it is added or deleted. A song deleted from this tab stays selected and turns into a not-downloaded one.

On a row that is not downloaded, confirm, bookmark, E and Delete do nothing and make no sound. Starting is refused in `CanStartSongSelection`, where every way to start a song passes.

### 5. Tabs that come and go

- The stage has one list of the tabs that are there now. Cycling, the Neon header, the NX strip and both click areas read it. `SongSelectionTab.Next` skips Latest songs while it is not available.
- A new `Current` is taken over in the update, when no overlay is open and no stage change is running. If the tab was open and is gone, All Songs opens at its remembered row, without a sound.
- The Neon header keeps its slots at the right edge, so the other six move one slot to the left when the tab appears.
- An empty list shows the tab with the message "No songs yet".

### 6. Pictures and preview sound

Files come from `/library/songs/{id}/image` and `/preview`, and only if the list says that they exist.

- **When.** Row pictures are asked for when the list has stopped, and only for rows on screen. The big picture and the sound wait as long as they do for local songs. So a scroll past a hundred songs asks for nothing in between.
- **How.** Fetching comes before today's loading and does not change it: `OnlineLibrary` gives the path of a file on disk, then `IBackgroundAssetLoader` decodes it. At most four fetches run at once, apart from the decode slots, so a slow network cannot hold up local pictures. The same file is fetched once per run. A request that is no longer wanted when its turn comes is skipped. One that already runs ends and stays for later. Its result is dropped if the player has moved on.
- **Where.** `Cache/LibraryPreviews` in the app data folder, emptied in the background at every start, before the first fetch. Files are named after the song id. The ending comes from the content type, because the sound decoder is chosen by it. An unknown type counts as no file.
- **Missing or failed.** The default picture, and silence. It is asked for again on the next visit to the row.

`PreviewImagePanel` takes the picture that the chart names first, and only then looks for files called preview, jacket or banner. Today it ignores `#PREIMAGE`, so many local songs show the default picture in the big frame although their row has the right one.

### 7. Authors from the list

`SongAuthors` gets a third set: the list's author by local chart file. The order is now

1. the song's own setting,
2. the nearest folder above it,
3. the list's author.

Any setting of the player wins, also "No author", and also one made later. For that, the folder search must tell "nothing set" from "No author", which look the same today.

- `authors.json` gets a third map, `online`. It is replaced as a whole when a list and the library are both there and the result differs. When the tab is hidden it stays as it is, so the authors stay.
- Going back works as in DTXCX-87: picking on a song what it would have anyway removes its own setting, and then it follows the list again.
- By author is rebuilt on its next use and keeps its place.
- If `authors.json` cannot be read, the list's authors are not used either.

### 8. Look

**CX Neon.** From `01`, `02` and `04`.

- Header: cloud icon (cell 22), caption LATEST, heading LATEST SONGS. The counter gets a thousands separator on every tab.
- Rows on this tab have a second line, `date · artist`, and the state icon before the level. The artist is cut first. With labels on, ON PC or ONLINE stands under the icon.
- Downloaded: solid, with a green left edge, a light green tint and the green check (cell 13). Not downloaded: see-through with a thin outline, dark picture, softer text and the cloud.
- Selected: the usual bright plate if downloaded. Dark blue glass with a bright outline and light text if not.
- Left side: a round badge with check or cloud on the corner of the big picture. For a song that is not downloaded the record strip gives way to one with cloud, size, chart author and date; with labels SIZE, CHARTS BY and PUBLISHED. There is no bookmark and no author on the artist line.
- Footer: the confirm button is dimmed on a song that is not downloaded.
- The frames (two row plates, one selected plate, the strip and the badge) are drawn by `tools/skingen/neon_song_select.py` from the mockup's CSS, like the other `5_neon_*` frames. There is no painted art.

**NX skins.** From `06`.

- Check or cloud, 26 px, between picture and title; the title moves 29 px to the right.
- Not downloaded: bar and picture at about 42% brightness, title at 84%. In the comment band "Download 11.2 MB" in the size of the artist's name, and under it a small "approvedtx, 2026-12-16". Downloaded: the song's own comment, as today.
- The name "Latest" joins the tab names in the footer band, and is not there while the tab is hidden. The GALAXY WAVE ring hides, as on the folder tabs.
- `ui_icons.png` is loaded under every skin for the two icons. The icon strip stays tied to `Arcade.Icons`.

### 9. Game state

- `latestSongCount`: songs in the tab, or null while the tab is not there.
- `selectedSongDownloaded`: true or false for a row of this tab, otherwise null.

`selectedChartAuthor` gives the list's author for a song that is not downloaded.

## Affected files

- **New:** the units in `Lib/Song/Online`, `LatestSongsBuilder`, five `5_neon_*` frames, a fake library server for the E2E project, and tests.
- **Tab:** `SongSelectionTab`, `SongSelectionStage`, `SongListNode`, `SongSelectionCursorRule`, `SongGroupBuilder` (its view of a library node is shared).
- **Pictures and sound:** `PreviewImagePanel`, `SongListDisplay`, `SongSelectionPreviewController`.
- **Look:** `SongSelectionNeonLayout`, `SongSelectionUILayout`, `NeonIconCells`, `NeonListPanel`, `NeonListText`, `NeonLeftPanel`, `NeonSongSelectContent`, `NeonFooter`, `NeonSongSelectView`, `TexturePath`, `tools/skingen`.
- **Authors:** `SongAuthors`, `SongAuthorStore`.
- **Wiring:** `AppPaths`, `ConfigData`, `ConfigSettings`, `Game1`, `IStageGame`, `GameTelemetrySnapshot`, `GameStateSnapshot`, `E2EFixtureBuilder`, `RecordingSandbox`.

## Trade-offs

- **The list request as the access check.** One request instead of a check and a list. The cost is that a broken server and missing access look the same. The log tells them apart.
- **The whole list at once.** About 1,930 songs are some hundred kilobytes, and only when something changed. Paging would complicate the counter, wrapping and the remembered row.
- **Size, level and BPM instead of a hash.** The library stores no hash, and this needs no file access. Editing a chart by hand makes it "not downloaded".
- **Previews do not outlive the game.** Simple, and the disk stays small, which was the reason for the feature.

## Risks

- **Sign-in is not proven.** DTXWEB-34 starts by checking that the Cloudflare One app signs in a plain program. If that fails, its fallback is a service token on the gaming PC. Then `OnlineLibraryClient` would send two more headers, and the token needs a place to live. Nothing else in this plan changes.
- **The answer format can still move** until DTXWEB-33 and 34 are built. It is read in one place.
- **Not covered here:** a run against the real library. It needs DTXWEB-34 and the owner's PC, and belongs to that rollout.
- **`SongSelectionStage` is large.** Matching, rows and network stay outside. The stage gets the tab list, taking over the list, and the guards.

## Choices where the ticket and mockups leave room

- "No answer in time" is 10 seconds.
- "No author" on a folder counts against the list only where it is stored. As in DTXCX-87, picking it on a folder with nothing set above leaves nothing behind, so the list's authors stay there. To remove one, set "No author" on the song. Storing it would leave no way back to the list's authors.
- A downloaded song shows its local title and artist, also if the list writes them differently.
- If two list songs match one local song, both show as downloaded, and the newer one gives the author.
- The selection stays on the fourth row, as on every tab. The mockups show it on the third.
- The mockups' DOWNLOAD button belongs to DTXCX-86. Here confirm is only dimmed.
