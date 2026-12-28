# DTXCX-102 Implementation Plan: CX Neon Tab gameplay

- **Plane:** [DTXCX-102](https://app.plane.so/cwchanap/browse/DTXCX-102/)
- **Spec:** [../specs/2026-12-27-dtxcx-102-design.md](../specs/2026-12-27-dtxcx-102-design.md)
- **Scope:** one PR
- **Prerequisite:** none open. DTXCX-93 is merged ([PR #309](https://github.com/cwchanap/DTXManiaCX/pull/309)).

## Single-PR checklist

Write each task's tests first. The unit suite has no graphics device, so positions, colours and texts come from pure functions, and the draw code only carries them out.

### Task 0: Before captures

- [x] Capture the NX reference for A5 from commit `77a83299`, in Lanes and in Tab, on GALAXY WAVE JPN and the default NX skin. Capture the same from the commit this work starts from, so that a difference already on `main` is not blamed on this PR.
- [x] Capture CX Neon in Lanes from the starting commit, for A6.

### Task 1: Art, fonts and options

- [x] A Tab module in `skingen` for the `7_neon_tab_*` files of spec section 7, with shapes and colours from the Tab part of `Performance-Counts.html`. The judgment words use the letter shapes of the Lanes module. Change no existing file in `System/Graphics/`.
- [x] Register the files with the other Neon gameplay files: `manifest.json`, `TexturePath`, the generator and its prompt list, and the test mock.
- [x] Four places take every `7_neon_` file for Lanes art: `NeonSkinMock`, `TexturePathTests`, `PerformanceNeonLayoutTests` and `test_skingen.py`. Separate `7_neon_tab_` there, so that Lanes and Tab each have their own list. The name keeps its prefix, because the generator's rule for new Neon files depends on it.
- [x] Add Kaushan Script with its license, and the missing Tomorrow sizes, to the content project, the Neon font table and the font list in `ManagedFont`.
- [x] The two options of spec section 6: config value, stored setting and Config row.
- [x] Update `System/README.md` and `tools/README.md`.
- [x] Tests: pack, font table and `skingen` tests. Both options survive a restart and have the right defaults. `ConfigSettingsGoldenContractTests` lists the two new rows with their place, text and description.

### Task 2: Notation geometry and ink

- [x] `NotationGeometry` as in the table of spec section 2, with today's numbers as the default and glyph size and staff step kept apart. `NotationStripLayout` and `TabHitEffects` use it.
- [x] Take `NotationInk` out of `NotationStripRenderer`, together with the check that the loaded notation font has every glyph. Engraved noteheads keep their notes, and their colour is an input.
- [x] `TabHitEffects` gets the channel of the judged note and keeps a colour per burst. One lookup by channel serves noteheads and bursts.
- [x] Tests:
  - With the default geometry, all existing notation, strip and hit effect tests pass unchanged.
  - With the Neon geometry, all ten pads and the open hi-hat sit at the mockup's staff heights, and note, legend row and burst share the same height.
  - A notehead is centred on x 220 at its own time at 50%, 100% and 400% scroll speed. In a chord of short notes with a normal, a cross and a circled head, the lowest is centred and the others are within 2 px.
  - With both geometries, stem, flag and ledger lines touch their notehead for every head shape.
  - Stems, double beams, ledger lines and triplet numbers of every pad stay inside the strip.
  - With the Neon geometry, triplets on the left cymbal, right cymbal and hi-hat, also with several beams, keep their number at y 263 or lower and clear of the beam, and the beams clear of the noteheads. With the first of three eighth-note triplets just hit at 120 BPM and ×1.0, the box of the word at 115% touches no mark, for the left and the right cymbal.
  - Notehead and burst of a note have the same colour, and for the ten pads also the legend. Left bass follows both values of the LBD Graphics option in notehead and burst. Together with a bass drum note, the notehead has the bass drum's colour and each burst its own. With white notes, only noteheads change.

### Task 3a: Shared parts

This step adds no new screen. It ends with all existing Neon Lanes and Tab tests green, so that a fault in the moved code cannot hide behind the new screen.

- [ ] Move the text line, gold title and difficulty chip out of `NeonLanesHud`, and rename `NeonLanesContent` to `NeonPlayContent`. Add measure and total from `ChartPosition` as plain numbers. `FormatPositionPanel` of `TabHudDisplay` is not used, because it writes the word MEASURE into the text.
- [ ] Take two rules out of the first Tab layout and let it use them: the hundred-combo ring with its state from `TabHudDisplay`, and the rule for which pads show a word when only some are automatic from `TabPlayfield`.
- [ ] Existing tests change only in names. Add tests for the ring (passing a hundred, a combo that breaks, the end of the ring) and for the measure texts.

### Task 3b: Screen, HUD and stage

- [ ] `TabNeonLayout`, `NeonTabHud` and `NeonTabPlayfield` as in spec sections 3 to 5: load everything or nothing, release all on dispose, and make the title texture again after a device reset. Follow `NeonLanesPlayfield` for the paused timer, the last frame kept through the fade-out, texts made only when a value changes, and `FirstHitWarmup`.
- [ ] `PerformanceStage`: the choice in spec section 1. The shutter covers the full width of the new screen. The existing tests that expect classic Lanes on CX Neon with Tab chosen change with it.
- [ ] Beat lines come from the chart's `BeatMarkers`, handed over with the notation when the chart is published. Markers that start a measure are skipped, because the barline is there.
- [ ] `NeonJacket` tells whether the picture is the chart's own or the default. Lanes and Results ignore that. Tab draws cover and fade only for the chart's own.
- [ ] Six points are easy to get wrong:
  - `CreateTabPlayfield` returns nothing without a sprite batch, and the headless test stage replaces it as a whole. Neon Tab is therefore tried before that call, not inside it, as DTXCX-93 did for Lanes. It keeps the existing checks for a song that was left while loading.
  - Background, cover, fade, video shade, strip, notes, measure numbers and legend belong to the base step, with depths around the video's 0.95. The legend must lie above the notes and measure numbers. `NeonCanvas` runs later and would paint over it.
  - The HUD step starts and ends without an open batch.
  - `NeonViewArt` checks sheet sizes only against the Lanes layout. It must also check the cells of `TabNeonLayout`, or a damaged Tab sheet gets through.
  - `ManagedFont` has its own list of baked fonts and sizes. A font missing there becomes NotoSerifJP without an error, and the screen is then refused (Task 1).
  - The five `Tab.*` effect pictures come from `TabModeArt` and stay optional. Only the Neon files are all or nothing.
- [ ] Tests, with the real activation and no device:
  - Theme and note display in all four combinations, a missing Neon Tab file, and both Tab layouts failing: the right screen plays, with one log line and nothing left held.
  - No box of the HUD overlaps another or the strip, with a combo and max combo of 9,999, a score of 1,000,000, 100% life, 100.00% rate, FAST and SLOW over 1,000 and a play time over ten minutes.
  - Counts at 0, 9, 99 and 9,999 keep their centres, and stay visible with every value of the two options, Show Combo and the timing option.
  - Timing text for early, late and zero: `FAST −22 ms`, `SLOW +22 ms` and `0 ms`.
  - Without the effect pictures the screen still starts. With a Tab sheet that is too small, or a notation font without all glyphs, it does not. `NeonSkinMock` gets a complete notation font for this, as in `NotationStripRendererDrawTests`.
  - Beat lines at 500, 1000 and 1250 ms for the chart of `FinalizeChart_InMeasureTempoChange_ShouldResolveLaterMarkersFromNewBpm`, and none at the start of the measure.
  - Jacket named and readable, not named, and named but broken, each with the default picture available: only the first draws cover and fade. The other two show the default in the record.
  - A chord shows a burst at each height and one word. A miss shows the word and the puff, but no burst, lit pad or timing text.
  - Partly automatic play follows today's rule for the word.
  - Waveform: nothing played at 0, all at the end, the same share as the time shown, and correct for a missing or zero duration.
  - Counts, word, bursts and progress stand still while the song timer is paused, go on after it resumes, and are at zero in the next run.
  - A second update with the same frame measures no text.
- [ ] One scripted chart through the real rules up to the Results summary, sharing the hits and expected judgments of the Neon Lanes script. Its chart has only pads and times, which gives an empty staff. Tab therefore plays a finalized chart with real channels and bar positions, close enough in time to keep every grade. The test first checks that a real `NeonTabPlayfield` is playing and that the opening chord is engraved. Then it covers all five grades, chords, fast repeats, misses, a pause and resume of the song timer, and a second run. After each judgment the five counts equal the script, and at the end they equal the summary.
- [ ] The last Risky miss: `RiskyFailurePoorHit_ShouldBeCountedInReentrantResultAndTelemetry` and `RiskyFailureAfterASharedCymbalHit_ShouldShowTheResultCountsInTheNeonRows` stay and run on `NeonPlayContent`. Both screens take their counts from it, so there is no second copy for Tab. The game leaves the screen before it draws that miss, so this is the place to check it.
- [ ] Device tests (`[GraphicsFact]`): the mockup's moment draws without an open batch; a device reset replaces the title; a chart video shows in header and footer and not in the strip; a measure number passes below the legend, not over it. When an environment variable is set, the test also writes PNG files: the mockup's moment in both legend states and with white notes, one frame per pad, the five words, and extreme values.

### Task 4: E2E

- [ ] `GameplayTabAutoPlay_ShouldJudgeEveryNoteInEffectiveTabModeAndComplete` already plays Tab on the bundled skin with a chart video. Add a check that the log has no "unavailable" line for the Neon gameplay screens. Its other checks stay.

### Task 5: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet format --verify-no-changes`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [ ] The Neon device tests with `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1`, on Windows or on Linux under Xvfb. CI skips them
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, then the Tab test of Task 4 and `NeonSongSelectSmokeTests`
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"`, `python3 tools/skingen/skingen.py validate` and `python3 tools/skingen/skingen.py prompts`, with no uncommitted change left in `PROMPTS.md`

## E2E acceptance criteria (agent-run through MCP, one platform)

The change is shared code, so one platform is enough: Windows, or Linux with Xvfb. macOS cannot create a graphics device inside the test process.

**Setup.** As in the [DTXCX-93 plan](2026-12-27-dtxcx-93-implementation-plan.md), which describes the sandbox, played runs through simulated MIDI, repeatable runs with AutoPlay on some lanes, window pictures at 1920x1080 and the fixed-clock render for comparing builds. `noteDisplayStyle` in the telemetry must read `Tab` in every Tab check.

**Comparing a live picture with the telemetry.** The two are read at different moments. Read the state before and after each capture, as the Tab E2E test does with `CaptureTabScreenshotAsync`. For score, combo, life and counts, capture in a gap between notes and use only captures where both states agree. For time, waveform, tempo and measure, the picture must show a value that the chart has somewhere between the two song times, rounded as the screen rounds it. The exact check after each judgment is the scripted test's job.

**Songs.** A chart with all ten pads, open hi-hat, chords and fast repeats, longer than a minute; one with 1,000+ notes; the mockup's Solar Veil (Signal Coast, Extreme 7.35) with a jacket; one with an 80-character title; one with a mixed Japanese and Latin title and no jacket; one that names a jacket file that is broken; one with tempo changes, also inside a measure; one with a chart video.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Last Risky miss | AutoPlay off, no-fail off, Risky at 5, and a chart with more notes after the fifth. Play nothing until the run ends. Then the same with shared cymbals, first hitting CY for a single RD note | Results is a failed run with 5 misses, and the telemetry agrees. In the second run the RD note counts as hit. The two automated Risky tests of Task 3b pass. The last gameplay picture may still show 4 and is not compared |
| A2 | Tab fixture through Results | The scripted test of Task 3b. In the running game, play the ten-pad chart to Results twice in a row, and the tempo chart at 100% and at 75% play speed | The test passes, including pause and resume. In each run and at both speeds, score, combo and life in the captures equal the telemetry, and tempo, measure, time and the end of the played waveform lie in the range of the capture, both as described above. The second run starts at zero |
| A3 | Live counts | Capture before the first note, during play and near the end, and on the 1,000+ note chart, in both legend states and with white notes | All five counts are visible in every capture and equal the telemetry where both states agree, and at the end Results. Nothing moves from 0 to four digits |
| A4 | Parity with the mockup | The device test's frames of the mockup's moment over `Tab-Counts.png` and `Tab-Counts-Details.png`, scaled to 1280x720. The running game at 1280x720 and its window at 1920x1080. A capture with a hit on each of the ten pads and with a chord | Parts are within 3 px of the mockup, in the same order and colours. Each pad's note, legend row and burst share one height, and a due note is centred on the marker. The ride is mint and the right cymbal blue. Timing text is readable, and no note or triplet number ahead of the marker is covered, also right after the first hit of a cymbal triplet. Not compared: demo buttons and sample values. No clipped text or overlap at either size, also with a four-digit combo and 100.00% |
| A5 | NX skins unchanged | On `77a83299` and on this build with the same library: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched in Config, in Lanes and in Tab. A repeatable run on each visit, and the fixed-clock render. Repeat with the default NX skin | Both NX visits match the old build, apart from differences `main` already had, which the PR lists. Score and the five totals are the same on NX and CX Neon. No Neon element on NX, with either new option changed |
| A6 | CX Neon Lanes unchanged | The fixed-clock render of the same chart on the starting build and this one, and `NeonSongSelectSmokeTests` | Frames without a hit are identical, and frames with a hit are identical outside the spark area. The test passes |
| A7 | Titles, jacket and video | Capture the 80-character song, the mixed-title song, the song with the broken jacket and the song with a video | No `*` or empty boxes, and the title stays clear of the chip and score. Without a readable jacket, the default picture is in the record only, and the header has neither cover nor fade. The video shows in header and footer behind readable text, and not in the strip |
| A8 | Evidence and no regression | Task 5 gates. Mockup comparisons, Results evidence and NX captures attached to the PR | All green, apart from failures that also happen on `main` in the same environment. Every row above has its evidence in the PR |
