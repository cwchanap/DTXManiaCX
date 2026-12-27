# DTXCX-93 Implementation Plan: CX Neon Lanes gameplay

- **Plane:** [DTXCX-93](https://app.plane.so/cwchanap/browse/DTXCX-93/)
- **Spec:** [../specs/2026-12-27-dtxcx-93-design.md](../specs/2026-12-27-dtxcx-93-design.md)
- **Scope:** one PR. Implementer Sonnet, reviewer Opus.
- **Prerequisite:** none open. DTXCX-92, DTXCX-97 and DTXCX-111 are merged.

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, colours and texts come from pure functions, and the draw code only carries them out.

### Task 0: Before captures

- [ ] Capture the NX reference for A5 from commit `77a83299`, in Lanes and in Tab, on GALAXY WAVE JPN and the default NX skin. Capture the same from the commit this branch starts from, so that a difference already on `main` is not blamed on this PR.
- [ ] Capture CX Neon in Tab from the starting commit, for A4.

### Task 1: Art, fonts and opt-in

- [ ] New `skingen` module for the `7_neon_*` files in spec section 6, with shapes, colours and lettering from `Performance-HUD.html`. Change no existing file in `System/Graphics/`.
- [ ] Register them as the gameplay group next to the other three Neon groups: `manifest.json`, `TexturePath`, the always-redrawn prefixes in `generate_source.py`, the code-drawn list of `skingen.py prompts`, `TexturePathTests` and `NeonSkinMock`.
- [ ] Add the missing sizes of Oxanium, Tomorrow and Saira Condensed.
- [ ] `System/Theme.ini`: add `Performance.Layout=neon` and keep all other `Performance.*` keys. Update `System/README.md` and `tools/README.md`.
- [ ] Tests: pack, font mapping and `skingen` tests. The bundled theme selects the new layout. An empty theme, a missing key and an unknown value give `classic`.

### Task 2: Geometry, layout and content

- [ ] The lane geometry value, and the scroll arithmetic taken out of `NoteRenderer`, as in spec section 2. `NoteRenderer`, `NxAttackEffectManager` and `HitTimingFeedbackDisplay` use it with today's numbers as the default. `NoteRenderer` keeps drawing only the classic and NX sheets.
- [ ] `ProgressSectionBar` gives out each section's state and width; its NX drawing uses the same data.
- [ ] `PerformanceNeonLayout` and `NeonLanesContent` as in spec sections 3 and 4. Reuse what the other screens use, so that the numbers cannot differ: `NeonChartFacts`, `ScrollSpeedRange.Format`, `SongScore.CalculateGameSkill`, `SkillValueFormatter.Format` for rate and skill, `SongStatusPanel.FormatDuration` with `TabHudDisplay.ToSafeSeconds` for times, `ResultScreenRenderer.ResolvePlayerName`, and `EffectiveBpm` of the frame's `Position`. Read it from the drawn frame; the frame passed with a judgment has no position.
- [ ] Tests:
  - With the default geometry and the moved arithmetic every existing note, spark, timing number and progress bar test passes unchanged.
  - With the Neon geometry each lane's chip, spark and timing number share the lane's centre. A note is on the hit line at its own time at 50%, 100% and 400% scroll speed, and is above the screen when it first appears.
  - No HUD box, count row or section strip overlaps the lanes or another box. Each judgment word stays clear of the section strip and of the combo.
  - Bounds of the word, with outline and glow, at 125% and at rest, for the picture and the written fallback: on the last lane it ends before x 1007, and words on neighbouring lanes never overlap. With timing numbers shown, a number is clear of its own word at both sizes, and of a neighbour's word at rest for four characters and at 125% for three.
  - Counts at 0, 9, 99 and 9,999 keep the same right edge and label position.
  - The counts come from the note states: with a last Risky miss, where the event count is one short, the row shows the full number.
  - A time that is not a number or absurdly long. Score 0 and the highest value; four-digit max combo; FAST and SLOW of 1,000 or more; 0.00% and 100.00%; play time over ten minutes.
  - Tempo in a chart with tempo changes and at a changed play speed.
  - Long name, title and artist stay in their boxes. A level of 3.60 stays `3.60` next to a long difficulty name.

### Task 3: Playfield, HUD and stage

- [ ] `NeonLanesPlayfield`, `NeonLanesHud` and `NeonJudgementText`: load everything or nothing, release all on dispose, and redo the title texture outside draw after a device reset. The playfield draws its chips, measure lines and lane flash itself in the base step and leaves the overlay step empty. Each of the ten word slots reuses `SpriteJudgementTextPopup` for scale, fade and end, with the heights of `SpriteJudgementTextAssets` and the colours of `NeonPalette.ResultJudgement`. The classic manager with its stacking stays as it is.
- [ ] Move the jacket code to `Lib/Stage/Neon/`: the path rule of `ResultScreenModel` and the loader of `NeonResultView`. The results tests pass unchanged.
- [ ] `PerformanceStage`: choose the playfield, call the new drawing step, place the shutter over the active lane area, and tell the playfield when the song timer is paused. Eight points are easy to get wrong:
  - The choice needs the requested note display as well as the theme key. With Tab requested, the Neon playfield is never made.
  - `CreateLanesPlayfield` returns nothing without a graphics device, and the headless test stage replaces it as a whole. The Neon choice therefore belongs in the activation path that calls it, not inside it. The Neon playfield can be made without a device, like the other Neon views.
  - The sky is drawn in the base step at a depth between 1.0 and 0.95, not through `NeonCanvas`.
  - The new step runs while no batch is open, and leaves none open.
  - A failed title texture is caught and logged in the playfield. Do not copy the other Neon views, which let it through to the stage.
  - Pads and the title texture update before the check for running play, so they also work while loading, counting down and paused.
  - A new song resets every count, word, section and pad, because the stage object is used again.
  - HUD texts are made again only when their value changes, so an unchanged frame builds no text.
- [ ] Add the new hit code to `FirstHitWarmup`.
- [ ] Tests, with the real activation and no device:
  - Each missing `7_neon_*` or shared file, a missing font, and a font at another size give classic Lanes, one log line and nothing left held. Without a device the classic factory returns nothing, and the telemetry says `Lanes` even with no playfield at all. The test therefore supplies its own classic and Tab playfields through the existing factories, and checks which factory ran, which playfield gets the next call, and that the textures and fonts Neon had already taken are released.
  - Theme and note display in all four combinations give the right playfield, checked in the same way. Tab that cannot start gives classic Lanes.
  - One word per lane: a repeat replaces it and starts its motion again, a chord shows several, and each ends after 0.45 s. The classic popups still stack.
  - A miss, a hit and a shared cymbal hit show the word over the lane of the judged note.
  - Every option listed in spec section 3, on and off.
  - The shutter covers all ten lanes in fades, and its old area on every other playfield.
  - A second update with the same frame measures no text (`NeonSkinMock.OnMeasureString`). A changed combo measures no song text again.
  - Making the title fails at the start and after a device reset: one log line, the plain title, the same playfield, no exception.
  - Counts, words, timing numbers, sparks and section strip do not change while the song timer is paused, go on after it resumes, and are at zero in the next run.
  - Section strip after a played run with misses, and on full autoplay.
  - Two activations in a row leave no reference behind.
- [ ] One scripted ten-lane chart through the real rules, up to the Results summary: all five grades, chords, fast repeats, misses, a pause and resume of the song timer, and a second run. After each judgment the five rows equal the script, and at the end they equal the summary.
- [ ] The last Risky miss, extending `RiskyFailurePoorHit_ShouldBeCountedInReentrantResultAndTelemetry`: inside its callback for the change to Results, the five HUD rows made from `CurrentFrame` equal the telemetry and the summary. This is the only place to check it, because the game leaves the screen before it draws that last miss. A second case first hits CY against a single RD note with shared cymbals, and then lets five notes time out.
- [ ] Device tests (`[GraphicsFact]`): the playfield draws the mockup's moment without an open batch or a changed render target; a device reset replaces the title texture; a disposed lettering picture gives the written word; a chart video shows over the sky and under the lanes. Only when an environment variable is set, the test also writes frames as PNG files: the mockup's moment, the five words at their largest and at rest, with and without the lettering picture, one frame per lane, and extreme values.

### Task 4: E2E

- [ ] Extend `NeonSongSelectSmokeTests`, which already plays a chart on the bundled skin. Its charts last about two seconds, too short to catch reliably. Give each of the three selectable charts a later BGM-only event, as `extraChartBars` does, so that play lasts well over 10 s with the same number of drum notes. Wait until the song is playing, save one picture, and assert that the log has no "unavailable" line for the Neon gameplay screen. The Result checks stay.

### Task 5: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [ ] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"`, `python3 tools/skingen/skingen.py validate` and `python3 tools/skingen/skingen.py prompts`, with no uncommitted change left in `PROMPTS.md`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough.

**Needed before starting.** Windows, or Linux with Xvfb. macOS cannot create a graphics device inside the test process, and A4, A6, A7 and A8 use frames from the device test. Task 0 and A5 also need a local copy of the GALAXY WAVE JPN skin and a second checkout at `77a83299`.

**Setup.** Build a sandbox with `E2EFixtureBuilder` and `useBundledDefaultSkin: true`, seed the API key and port to match the MCP server, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at it. Check `skinPath` in `game_get_state` first, and `noteDisplayStyle` in its `telemetry` once a song is playing.

**Played runs.** A small script sends simulated MIDI notes over the same game API, timed by the song clock. This needs `enableAutoPlayLanes: false`, the MIDI lane bindings as config rows (as in `MidiGameplaySmokeTests`) and `DTXMANIA_ENABLE_SIMULATED_MIDI=1` at launch.

**Window pictures.** A screenshot over the game API is taken before the picture is enlarged for the window, so it is always 1280x720. The 1920x1080 checks capture the game's window from the desktop, after checking that its inner size is 1920x1080.

**Repeatable runs.** Played runs differ a little each time. Comparisons between builds use AutoPlay on only some lanes, so the notes of the others are always missed and the totals are the same every time.

**Same moment on two builds.** The song clock runs in real time, so two live captures never show exactly the same moment. Pixel comparisons of moving play use the game's offline render mode, which steps a fixed clock, and compare the same frame numbers. `dtx-video render --skin` covers Lanes. It cannot choose Tab, so for Tab the script starts the game in that mode itself, as `OfflineRenderSmokeTests` does, with Tab set in the sandbox. These renders play all lanes automatically, so misses and totals come from the repeatable runs. Spark particles are random. Compare frames without a hit pixel for pixel, and frames with a hit outside the spark area.

**Expected values.** `telemetry` has the score, the five counts, combo, max combo, number of notes, gauge, song time and tempo. It has no rate, skill, FAST or SLOW, and this PR does not add them. The script works out rate and skill with the rules in `SongScore`. FAST and SLOW are proved by the content tests.

**Songs.** A ten-lane chart with chords and fast repeats, longer than a minute; one with 1,000+ notes; the mockup's Solar Veil (Signal Coast, Extreme 7.35) with a jacket; one with an 80-character title and artist at level 3.60; one mixed Japanese and Latin title without a jacket; one with tempo changes.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Last Risky miss | `enableAutoPlayLanes: false`, `noFail: false`, Risky at 5, and a chart with more notes after the fifth. Play nothing until the run ends. Then the same with shared cymbals: first hit CY for a single RD note, then play nothing. The rows at the last miss are the automated test of Task 3 | Results is a failed run with 5 misses, and the telemetry agrees. In the second run the RD note counts as hit. The test passes. The last gameplay picture may still show 4 and is not compared |
| A2 | Ten-lane fixture through Results | The scripted chart of Task 3 as an automated test. In the running game, play the ten-lane chart to Results twice in a row | The test passes. On both runs a gameplay capture and Results equal the telemetry of the same moment, and the second run starts at zero |
| A3 | Counters against scripted judgments | Capture before the first note, during play and near the end, and on the 1,000+ note chart. The paused case is the automated test, because the player cannot pause | All five rows are visible in every capture and equal the telemetry of the same moment. Labels and right edges do not move from 0 to four digits |
| A4 | Parity with the mockup, and Tab | The device test's frame of the mockup's moment, laid over `Lanes-HUD.png` scaled to 1280x720. The running game at 1280x720, and its window at 1920x1080. CX Neon in Tab on the starting build and this one | Columns, rows, lanes, hit line, pads and section strip are within 3 px of the mockup, in the same order and colours. Not compared: demo buttons, sample values, sky texture. No clipped text or overlap at either size. Tab is identical on both builds |
| A5 | NX skins unchanged | On `77a83299` and on this build with the same library: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched in Config, in Lanes and in Tab. A repeatable run on each visit, and the fixed-clock render. Repeat with the default NX skin, and with an NX skin copy without its `7_*` files | Both NX visits match the old build, apart from differences `main` already had, which the PR lists. Score and the five totals are the same on NX and CX Neon. No Neon element on NX |
| A6 | Extreme values and sections | Device test frames with a long player name, max combo 1,234, FAST and SLOW over 1,000 and 100.00%. In the game: section strip after a run with misses and on full autoplay, and chips on all ten lanes | Everything stays in its box. The strip shows yellow and blue sections on the played run and grey ones on autoplay. Chips are centred on their lanes, with the ride in mint |
| A7 | Hits on every lane | One hit on each lane, chords on neighbouring lanes, fast repeats and a miss, as a burst of captures. The same frames from the device test without the lettering picture | A hit: ring, star, sparks and word are centred on the lane of the judged note, with the burst on the hit line. A timeout: MISS on its lane and no burst. One word per lane at any time. No word in the combo area. The written words sit at the same place in the same colour |
| A8 | Lettering | The device test's five words at their largest and at rest, next to `Judgment-Lettering.png`. A window picture at 1920x1080 with words during a played run | Same slant, open letters, dark outline and colours. PERFECT has its cyan lower edge. The size follows spec section 5, not the mockup. Each word is readable on its lane |
| A9 | Mixed Japanese and Latin text | Capture the mixed-title song and the 80-character song | No `*` or empty boxes. Title and artist stay in the right column, and the level reads `3.60` |
| A10 | Evidence and no regression | Task 5 gates and `NeonSongSelectSmokeTests`. Captures and comparison results attached to the PR | All green, apart from failures that also happen on `main` in the same environment. Every row above has its evidence in the PR |
