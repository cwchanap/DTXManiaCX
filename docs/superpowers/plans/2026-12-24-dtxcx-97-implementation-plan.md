# DTXCX-97 Implementation Plan: CX Neon loading screen

- **Plane:** [DTXCX-97](https://app.plane.so/cwchanap/browse/DTXCX-97/)
- **Spec:** [../specs/2026-12-24-dtxcx-97-design.md](../specs/2026-12-24-dtxcx-97-design.md)
- **Scope:** one PR. Implementer Sonnet, reviewer Opus.
- **Prerequisites:** none open. HPA-1107 (PR #302) is merged.

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, sizes, colours and texts come from pure functions, and the draw code only carries them out. Commit Task 1 on its own, so that the move can be reviewed apart from the new screen.

### Task 0: Before captures

- [ ] Capture the NX reference screenshots for A3 from commit `77a83299`, and the CX Neon song select from the commit this branch starts from, for A6.

### Task 1: Shared Neon helpers

- [ ] Move the helpers listed in spec section 2 to `Lib/Stage/Neon/`, with their tests.
- [ ] Let the art loader and the font set take the files, faces and screen name they need. Song select passes its current lists. A screen without the pad sheet or with only some faces must work.
- [ ] Extract the shared chart facts, including the case without a chart, and use them in song select.
- [ ] Extract the gold title recipe from `NeonLeftPanel`, and a function that takes the play speed off a Recent song's title. Song select uses both and looks the same.
- [ ] Keep the graph's bar shading in song select, so the shared folder does not refer to `SongSelectionNeonLayout`.
- [ ] Tests: existing Neon tests pass with only namespace and call changes; a font set with a few faces loads and releases only those plus the fallbacks; a screen without the pad sheet loads; a missing file or font still leaves nothing held; chart facts without a chart; the Recent speed comes off the title only when it matches the song's own.

### Task 2: Art, fonts and opt-in

- [ ] Move the drawing primitives of `neon_song_select.py` to `tools/skingen/neon_art.py`. Rebuilding the `5_neon_*` files gives the same pictures as before.
- [ ] New `skingen` module for the `6_neon_*` files, from the CSS shapes in `Loading.html`. Treat them like `5_neon_*` in both places that single those out: `generate_source.py` always redraws them, and `skingen.py` writes no image prompts for them. Change no existing file in `System/Graphics/`.
- [ ] Register them in `manifest.json` and `TexturePath`. `NeonSkinMock.ArtFiles` and `TexturePathTests` treat every `Neon*` constant as a song select file, so teach both the two file groups.
- [ ] Add Permanent Marker 62 pt and Kanit Medium 19 pt.
- [ ] `System/Theme.ini`: add `Transition.Layout=neon` and keep all existing keys, so `NxScreenParityTests.CxNeonTheme_ShouldPinItsTransitionLayout` stays green unchanged. Update `System/README.md` and `tools/README.md`.
- [ ] Tests: pack, font mapping and `skingen` tests; the shipped CX Neon theme selects the new layout, next to the same test for song select in `CxNeonPackTests`; the layout is `classic` for an empty theme, a missing key and an unknown value.

### Task 3: Content and layout

- [ ] `NeonSongTransitionContent` and `SongTransitionNeonLayout` as in spec section 3, measured from `Loading.html` at 1280x720.
- [ ] Tests:
  - Two charts of one song give their own tier, name, level, BPM, duration and notes.
  - A level of 3.60 stays `3.60`, also next to a very long difficulty name.
  - Missing artist, BPM and chart; a song from Recent loses the speed in its title and keeps its artist unchanged; no badge without a chart; play speed and pitch at and off the default.
  - Title size for short, medium and very long titles, Latin and Japanese; no text leaves the panel.
  - The picture is 366 px inside the 380 px frame, with the same centre and tilt; the crop of wide and tall jackets fits the inner size.
  - Backdrop steps for square, wide, tall, tiny and 1x1 jackets.
  - Progress at 0, halfway, at the end and beyond it.

### Task 4: View and stage

- [ ] `NeonSongTransitionView`: load everything or nothing; make title and backdrop textures outside draw; redo them after a device reset; release all on deactivation. Without a jacket, draw the placeholder and no backdrop. Refuse a face whose loaded size is not its baked size.
- [ ] `SongTransitionStage`: try the view on activation when the theme asks for it, otherwise or on failure take today's path. Update the view once at the end of activation, because the stage is drawn before its first update. Create the `SpriteBatch` through a virtual method and return no path from `GetBackgroundTexturePath` (spec section 2). With the view active, load the default jacket with `LoadOptionalTexture`, so that a failed load is seen. Timer, input, sound, jacket search order, telemetry and hand-over stay as they are.
- [ ] Tests, which run the real activation and deactivation without a device. The view then skips the two rendered textures, so the update at the end of activation works there too:
  - Existing `SongTransitionStage*` tests pass unchanged on the classic path.
  - Each missing `6_neon_*` or shared file, or a missing font, gives the classic layout with nothing left held. The same when a request for the 62 pt title font returns a 37 pt one that is not marked as the default font.
  - A default jacket that fails to load and comes back as a white texture: that texture is disposed once, and the view has the placeholder and no backdrop. A real 1x1 jacket still shows.
  - With the view active, auto start, skip and Back do the same as before, and gameplay receives the same request object.
  - After activation and before any update, the view already has its content.
  - Activating and deactivating twice leaves no reference behind.
- [ ] Device tests (`[GraphicsFact]`), modelled on the render target tests in `NeonSongSelectViewTests`: making the backdrop restores the previous target and disposes the in-between textures; a device reset replaces the old backdrop; release disposes it; a failure while drawing leaves no texture, target or open batch behind.

### Task 5: E2E

- [ ] Extend `NeonSongSelectSmokeTests`: after its existing run through Loading to Result, assert that the log has no "unavailable" line for the Neon loading screen. The stage lasts 3 seconds, too short to poll for reliably on CI, so do not wait for it. The log check alone would also pass if the theme no longer asked for the layout; the theme test in Task 2 covers that.

### Task 6: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [ ] The new device tests and `NeonSongSelectViewTests` with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI and macOS skip them, so nothing else runs them
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` and `python3 tools/skingen/skingen.py validate`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough.

**Setup.** Build a sandbox with `E2EFixtureBuilder`, seed the API key and port to match the MCP server, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at it. Check `skinPath` in `game_get_state` first.

**Capturing a 3 second screen.** One agent turn can take longer than the stage lasts. So a small script acts as the MCP client: it sends Enter with `game_send_key`, then calls `game_get_state` and `game_screenshot` in a loop until the stage is Performance. Keep the frames whose state before and after says `SongTransition`. Repeat the start when there are none.

**Library.** Generated songs with plain jackets: the mockup's Solar Veil (Signal Coast, Extreme 7.35, 176 BPM, 3:42, 1,186 notes); one song with two charts of different level, BPM and note count; one without a jacket; one at level 3.60 with an 80-character title and artist; one Japanese title; one mixed Japanese and Latin title of 40 characters; one with a wide and one with a tall jacket that carry crop marks at the edges of their centred square.

**Recent song.** AutoPlay runs are never saved, so A1 leaves Recent empty. Start the game once to scan the library and close it. Save a run at 1.25x with `E2EScoreSeeding.SaveRunAsync`, and start the game again with the play speed at 0.75x.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Metadata follows the selection, and the intended chart starts | Start both charts of the two-chart song and the song without a jacket, all on AutoPlay, and play each to Result. Run `NeonSongSelectSmokeTests` | Badge, BPM, duration and notes on each capture match the chart. The song without a jacket shows the default jacket in frame and backdrop. `totalNotes` on Result is that chart's own count. The test passes |
| A2 | Visual parity with the mockup | Solar Veil and the songs with crop marks. Solar Veil next to and laid over `Loading.png` scaled to 1280x720, and against the HTML (press 4) with the bar at the same percentage | Jacket frame, angled split, badge, title, artist, facts and progress strip are within 3 px of the mockup, in the same order and colours. The crop marks are fully visible just inside the frame, on all four sides, and the pictures are not stretched. Not compared: jacket picture, disk rotation, stage picker button. No clipped text, stretched art or overlap |
| A3 | NX skins unchanged | On the `77a83299` build and on the PR build, with the same library: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched in Config. Start a song with and one without a jacket on each NX visit. Repeat with the default NX skin (`DTXmaniaNX/Runtime/System`) | Both NX visits match the old build pixel for pixel, apart from differences `main` already had, which the PR lists. The same chart starts. The Neon layout shows on CX Neon only |
| A4 | A skin with missing art gets no Neon layout | An NX skin copy without its `6_*` files, on the starting commit and on the PR build; then CX Neon with one `6_neon_*` file removed | The NX copy is identical on both builds. CX Neon shows the classic layout and logs one line |
| A5 | Level 3.60, long and Japanese names | Capture the long, Japanese and mixed songs near the start and near the end of loading, one with changed play speed and pitch, and the Recent song, first its row in song select and then its loading screen | `3.60` with its decimal point is readable next to the tier. Title, artist, jacket and facts do not touch. No `*` or empty boxes. Speed and pitch are shown once and overlap nothing. The Recent row shows 1.25x; its loading screen shows only 0.75x |
| A6 | Song select did not change | CX Neon song select on the starting commit and on the PR build: a song, a folder, captions on, drum guide | Identical captures |
| A7 | Lifecycle | Let one song start by itself; skip one with Enter; leave one with Escape | Starts after 3 seconds, starts at once, and returns to song select on the same song |
| A8 | No regression | Task 6 gates | All green, apart from failures that also happen on `main` in the same environment |
