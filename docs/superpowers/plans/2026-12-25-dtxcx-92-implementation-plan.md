# DTXCX-92 Implementation Plan: CX Neon results screen

- **Plane:** [DTXCX-92](https://app.plane.so/cwchanap/browse/DTXCX-92/)
- **Spec:** [../specs/2026-12-25-dtxcx-92-design.md](../specs/2026-12-25-dtxcx-92-design.md)
- **Scope:** one PR. Implementer Sonnet, reviewer Opus.
- **Prerequisite:** DTXCX-97 ([PR #305](https://github.com/cwchanap/DTXManiaCX/pull/305)) is built and merged, because it moves the shared Neon helpers. If it is not, do its Task 1 and the `neon_art.py` split first, as the first commit of this PR, and add its difficulty chip here.

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, sizes, colours and texts come from pure functions, and the draw code only carries them out.

### Task 0: Before captures

- [ ] Capture the NX reference results for A4 from commit `77a83299`: an S clear and a failed run, on GALAXY WAVE JPN and the default NX skin. Capture the same from the commit this branch starts from, so that a difference already on `main` is not blamed on this PR.

### Task 1: Art, fonts and opt-in

- [ ] New `skingen` module for the `8_neon_*` files in spec section 6. Shapes, colours and lettering come from `Results-States.html`; the badge's art, size and place from the pictures with the painted badges. Change no existing file in `System/Graphics/`.
- [ ] Register them in `manifest.json` and `TexturePath`, as the results group next to the song select and loading groups.
- [ ] Add Tomorrow with its OFL text, linked in both game projects: the score size with digits and separators only, and the small sizes. Take the weight from the mockup HTML.
- [ ] `System/Theme.ini`: add `Result.Layout=neon` and keep all existing `Result.*` keys. Update `System/README.md` and `tools/README.md`.
- [ ] Tests: pack, font mapping and `skingen` tests; the shipped CX Neon theme selects the new layout; the layout is `classic` for an empty theme, a missing key and an unknown value.

### Task 2: Content and layout

- [ ] `NeonResultContent` and `ResultNeonLayout` as in spec sections 3 and 4, measured from the mockups at 1280x720.
- [ ] Tests:
  - Each of the seven ranks gives its own badge, SS not the S one, on clears and on failed runs.
  - Clear, full combo, all perfect and failed give their own lettering. A failed run with a high rate still reads FAILED, and a cleared run with rank E does not.
  - The notice slot for every save state with and without a new record, for a failed run and for autoplay. NEW RECORD only when saved. A failed save followed by a successful retry shows it.
  - Percentages with one decimal over all notes: a full run, a failed run, no notes, and a value that rounds. Bar lengths follow the same shares.
  - Score with separators: 0, six digits and the highest value; counts above 1,000.
  - Timing strip for only fast, only slow, both and none; the average with its sign.
  - Play speed and pitch at and off the default.
  - A level of 3.60 stays `3.60` next to a very long difficulty name. Long title, artist and player name stay in their boxes. No box overlaps another.

### Task 3: View and stage

- [ ] `NeonResultView`: load everything or nothing; make the title and score textures outside draw and redo them after a device reset; release all on deactivation.
- [ ] `ResultStage`: try the view on activation when the theme asks for it, before the classic fonts are loaded; otherwise or on failure take today's path. Pass it the reveal and save state in each update, and update it once at the end of activation. Everything else in the stage stays as it is.
- [ ] Tests, with the real activation and no device:
  - Existing `ResultStage*` and `ResultScreenRenderer*` tests pass unchanged on the classic path.
  - Each missing `8_neon_*` or shared file, or a missing font, gives the classic layout with nothing left held.
  - With the view active: skip of the entrance, leaving, blocked leaving while saving, retry, sounds, telemetry and the one automatic screenshot are the same as before.
  - The view follows a save from saving to saved and to failed, and a late save that still succeeds after its timeout.
  - A jacket that comes back as the loader's white texture gives the placeholder.
  - Activating and deactivating twice leaves no reference behind.
- [ ] Device tests (`[GraphicsFact]`): the view draws the data of all five mockup states without an open batch or a changed render target; a device reset replaces the old textures; release disposes them. When asked, this test writes the five frames as PNG files for A2.

### Task 4: E2E

- [ ] Extend `NeonSongSelectSmokeTests`: after its existing run reaches Result, assert that the log has no "unavailable" line for the Neon results screen, and keep a screenshot as an artifact.

### Task 5: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [ ] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` and `python3 tools/skingen/skingen.py validate`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough.

**Setup.** Build a sandbox with `E2EFixtureBuilder`, seed the API key and port to match the MCP server, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at it. Check `skinPath` in `game_get_state` first.

**Real runs.** AutoPlay runs are never saved, so the checks on records need played runs. A small script sends simulated MIDI notes over the same game API, timed by the song clock. The fixture charts have 100 notes, far enough apart for that. The number of notes the script plays decides the rank. Failed runs come from playing none of them, with No Fail off.

**Repeatable runs.** Played runs differ a little each time, so comparisons between builds (A4, A5) use AutoPlay on only some lanes. The notes of the other lanes are always missed, which gives the same S clear and the same failed run every time.

**Songs.** The mockup's Solar Veil (Signal Coast, Extreme 7.35) with a jacket; one with an 80-character title and artist at level 3.60 and a long difficulty name; one Japanese title; one mixed Japanese and Latin title; one without a jacket.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Clear, then fail, the same chart | On CX Neon: play a chart to an S, then fail it. Play another chart to a rank below S. Return to song select after each | Counts, rank, score, combo, skill, fast and slow on each capture equal `game_get_state`. The failed run shows FAILED and no NEW RECORD. Song select still shows the S run's score and badge as the best |
| A2 | Visual parity with the mockups | The five frames of the device test (same values as the mockups) next to and laid over the five pictures scaled to 1280x720 | Header, badge, lettering, score, banner, song, rows, facts, timing strip and footer are within 3 px of the mockup, in the same order and colours. Not compared: the stage picker button, ray rotation, percentages and bars of the Failed picture, the timing average, the player's name. No clipped text, stretched art or overlap |
| A3 | All five states in the running game | Through MCP: an S with a new record, an SS, an A without a new record (a better score is stored first), a failed run, a failed save | Each state shows the badge, lettering and banner of its mockup with the live values. The SS badge is not the S badge. The A run's rate is between 73% and 80% |
| A4 | NX skins unchanged | On the `77a83299` build and on the PR build, with the same library: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched in Config. The repeatable S clear and failed run on each NX visit. Repeat with the default NX skin | Both NX visits match the old build pixel for pixel, apart from differences `main` already had, which the PR lists. Score and judgment totals are identical on NX and CX Neon. No painted badge on NX |
| A5 | A skin with missing art gets no Neon layout | An NX skin copy without its `8_*` files, on the starting commit and on the PR build; then CX Neon with one `8_neon_*` file removed | The NX copy is identical on both builds. CX Neon shows the classic layout and logs one line |
| A6 | Save failure and retry | Hold a write lock on the sandbox's `songs.db` from a script during a better run and capture the result. First time: close the game while the lock is held, start it again and look at the stored best. Second time: wait until the blocked write has given up, release the lock and press Enter | While locked: STAGE CLEAR! and the badge stay, the error banner and hint show, NEW RECORD does not. After the restart the old best is still there. After the retry NEW RECORD appears, and song select shows the new best |
| A7 | Long and Japanese names, high values, changed playback | Capture clear and failed runs of the long, Japanese and mixed songs, one at 1.25x with changed pitch, and one with a 1,000+ note chart | Difficulty name and level are both readable, `3.60` with its decimal point. Badge, score, song, rows and facts do not touch. No `*` or empty boxes. Speed and pitch are shown once; the timing strip matches the state |
| A8 | Last Risky miss | Risky at 5, play nothing until the run ends | The MISS row shows 5, so the last miss is counted once, and it matches `game_get_state` |
| A9 | Return behaviour | Leave with Enter, with Escape, and with the crash and cymbal pads of the footer; press once during the entrance | The first press completes the entrance, the next one returns to song select on the same song |
| A10 | No regression | Task 5 gates and `NeonSongSelectSmokeTests` | All green, apart from failures that also happen on `main` in the same environment |
