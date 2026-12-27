# DTXCX-93 Design: CX Neon Lanes gameplay

## Ticket

- **Plane:** [DTXCX-93 — [Performance] CX Neon · Refresh Lanes with always-visible judgment counts](https://app.plane.so/cwchanap/browse/DTXCX-93/) (was [HPA-1004](https://linear.app/cwchanap/issue/HPA-1004))
- **Mockups:** `Lanes-HUD.png` (1920x1080), `Performance-HUD.html`, `Performance-HUD.mp4` (Lanes from 3.5 s) and `Judgment-Lettering.png`, all named in the ticket. The older Performance, Hits, Sharp and Counts files are history
- **Builds on:** the CX Neon song select ([PR #302](https://github.com/cwchanap/DTXManiaCX/pull/302)), loading screen ([PR #305](https://github.com/cwchanap/DTXManiaCX/pull/305)) and results screen ([PR #306](https://github.com/cwchanap/DTXManiaCX/pull/306)), and the hit sparks of DTXCX-111. All are merged

## Goal

While playing in Lanes, CX Neon still shows a recoloured NX layout with narrow uneven lanes and a crowded skill panel. After this change it shows the mockup: ten equal lanes in the middle, score, combo, five live judgment counts and life on the left, and the song and its numbers on the right. Every other skin, and Tab mode on CX Neon, look exactly as before.

## Scope

In scope, as one PR:

1. A theme key that turns the new Lanes screen on. Only the bundled CX Neon theme sets it.
2. The playfield: lanes, chips, hit line, pads and section strip.
3. The two HUD columns, with the five counts always visible.
4. The judgment lettering over each lane, and the existing hit sparks moved to the new hit line.
5. The art files for it, drawn by `skingen`.

Non-goals:

- **Pause and resume as a player feature.** The game has none: only tests call the song timer's pause. The screen must keep its counts while that timer is paused, and nothing more is built. The mockup's tab, pause, menu and trophy buttons are demo controls and are left out.
- **Drawing long notes.** The game has no long notes, in the chart or on screen. The ticket's line about them has nothing to apply to.
- Any redesign of Tab mode (DTXCX-102).
- Changes to scoring, hit ranges, input, audio timing, gameplay options, telemetry or Results.
- New spark art. DTXCX-111 made the ring, star and sparks.
- A setting for the player's name, or a higher internal resolution. The whole game is drawn at 1280x720 and enlarged.
- Removing the classic Lanes layout or its `Performance.*` theme keys. NX skins, the fallback and Tab mode use them.

## Design

### 1. Opt-in and fallback

`Performance.Layout=neon` in `System/Theme.ini`; the default is `classic`. It is read once per activation, like the keys of the other Neon screens.

- The Neon playfield is made only when the theme asks for it **and** the player's note display is Lanes. If the player chose Tab, today's path runs unchanged: classic Lanes first, then the Tab strip. If Tab then cannot start, the player gets classic Lanes.
- A missing texture or font, or a font baked at another size, means one log line and classic Lanes. Nothing is half drawn and nothing stays loaded.
- This choice is made only on activation. The two layouts have lanes in different places, so a switch during a song would move the notes under the player's hands. If a texture that the game makes itself (the title) fails later or after a device reset, that text is drawn in plain colour.
- New art gets new names (`7_neon_*`), because NX skins fall back to CX Neon's files.

### 2. Structure

| Unit | Responsibility |
| -- | -- |
| `PerformanceStage` | Unchanged owner of rules, audio, input, frame state, shutters, danger tint, messages and speed toast. Chooses the playfield |
| `LanesPlayfield`, `TabPlayfield` | Unchanged behaviour |
| `NeonLanesPlayfield` | New `IPerformancePlayfield`: sky, lanes, hit line, pads, section strip. Owns the reused parts below and the HUD |
| `NeonLanesHud` | Draws both columns with the shared `NeonCanvas` |
| `NeonLanesContent` | Plain texts for the HUD, from the song (once) and the frame state (only when a value changes) |
| `NeonJudgementText` | The word over each lane |
| `PerformanceNeonLayout` | All positions, in `Lib/UI/Layout/` |

**Lane geometry.** `NoteRenderer`, `NxAttackEffectManager` and `HitTimingFeedbackDisplay` read lane positions and the hit line from constants today. They get them from one small value instead: each lane's left edge and width, and the hit line's height. Its default is today's numbers, so the classic layout and NX skins do not move. The Neon value has ten lanes of about 70 px and the hit line at 581 instead of 561.

The time at which a note enters the screen must come from the same value, or notes would pop in below the top edge. Judging does not depend on it: a note is judged by time and only travels 20 px further.

**One new drawing step.** `IPerformancePlayfield` gets a step for the HUD columns with an empty default, called between the overlay and the UI batches while no batch is open, because `NeonCanvas` opens its own. The order on screen is then: sky, chart video, lanes and notes, HUD columns, shutters, words and timing numbers, danger tint and messages, and sparks last. All but the HUD columns stay where they are today.

**Shutter.** The stage covers the lanes with a picture while the screen fades in and out. It is placed for the old lane area (x 295 to 853) and would cover only part of the new one. It takes the lane area of the active playfield instead, so on CX Neon it is stretched from 285 to 995.

### 3. Playfield

Positions are at 1280x720, measured from the HTML mockup.

| Part | Rule |
| -- | -- |
| Sky | The CX Neon background picture, behind the chart video. The columns lie on a dark shade, so their text stays readable over a video |
| Lanes | A frame from x 285 to 995 with ten equal lanes (289 to 991), in the pad order of PR #286. Dark floor, thin separators, and a tint in the lane's colour that fades out upwards |
| Chips | 62x15 px on every lane, rounded, lane colour with a white centre stripe, no animation. The palette of PR #286, with the ride in mint `#35F5B4`. The left bass follows the existing colour option |
| Hit line | White with a cyan glow, 3 px, centred on 581 |
| Pads | The existing pad pictures in a strip from y 609 to the bottom, with an edge in the lane's colour. A hit brightens the pad and lifts it 3 px for 175 ms |
| Section strip | x 1007 to 1027, y 28 to 576, between the lanes and the right column. The same 64 sections, note density and outcome as today's NX progress bar: grey not reached, yellow when every note in it was GOOD or better, blue otherwise, and grey throughout on full autoplay. A white line marks the current place |

`ProgressSectionBar` keeps all rules for the sections and gives out each section's state and width. Its own NX drawing uses the same data, so there is one source.

The existing options still apply: lane display, measure lines, hit line, combo, lane flash, left bass colour, timing numbers, scroll speed and autoplay lanes. When the lane background is off, the floor is left out and the frame stays.

### 4. HUD columns

**Left, top to bottom**

| Part | Source and rule |
| -- | -- |
| Player | The name used by the results screen, so `GUEST` unless the theme sets one |
| Score | With thousands separators |
| Combo | Gold digits and `COMBO`. Follows the existing Show Combo option. At 0 the space stays empty, as today |
| Five counts | PERFECT cyan, GREAT pink, GOOD green, POOR amber, MISS red. Always shown, also at 0. Right-aligned, with room for four digits, so nothing shifts |
| Life | Percentage and a slanted bar |

**Right, top to bottom**

| Part | Source and rule |
| -- | -- |
| Song | Jacket in its tilted frame, title in the gold brush style, artist |
| Difficulty | The chip of the loading and results screens, with the chart's tier, name and level |
| Tempo and speed | The tempo at the current place in the chart, at the chosen play speed, and the scroll speed |
| Icon grid | Max combo, FAST / SLOW, achievement rate, skill of this run |
| Song time | Bar, time played and total time. Separate from the section strip |

**Which counts.** The frame state has two sets. One counts judgment events, the other the final state of each note, which is what Results and telemetry use. When the last Risky miss ends the run, the event set is one miss short, because the run fails before that event is counted. The new rows use the second set. They therefore match Results without any change to scoring, also for shared cymbals.

**Long and Japanese texts** use the existing rules: narrow to 60%, then an ellipsis, and the whole-string fallback to BIZ UDPGothic and then NotoSerifJP. The level always shows in full. **The jacket** is loaded as on the results screen; that loader becomes shared, because this is its second user.

### 5. Judgment words and hits

- **Place.** Centred on the lane of the judged note, at the heights of NX position A: 316 for LC and CY, 348 for HT and LT, 380 for HH, SN, FT and RD, 412 for LP and BD. The existing table already has these numbers.
- **Look.** Slanted block lettering of about 100x26 px with open letters and a solid dark outline: PERFECT white with a crisp cyan lower edge, GREAT pink, GOOD green, POOR amber, MISS red. A glow shows only at the moment of the hit.
- **Motion.** The word shrinks from 125% to 100% in 0.12 s and is gone after 0.45 s. These are the game's present values.
- **One slot per lane.** A new judgment on a lane replaces the word there, so fast repeats do not pile up, and chords show one word per lane. NX skins keep their stacking.
- **Neighbouring lanes.** PERFECT is wider than a lane and reaches about 15 px over each side. The four heights keep neighbours apart, and on the last lane the word ends just before the section strip.
- **Lost picture.** If the lettering picture is lost during a song, the word is written in Kanit at the same place and in the same colour.
- **Hits.** The existing ring, white star and fine sparks, in the lane's colour, centred on the new hit line. The timing number follows the same geometry.
- **First hit.** `FirstHitWarmup` also prepares the new code, so the first hit of a session does not stutter.

### 6. Art and fonts

New files, drawn by a new `skingen` module and registered in `manifest.json` and `TexturePath`:

| File (`7_neon_` + name) | Use |
| -- | -- |
| `lanes.png` | frame, floor and separators |
| `lane_tint.png`, `pad_strip.png` | the coloured fade in each lane, and the pad boxes |
| `hit_line.png` | the line with its glow |
| `chips.png` | one chip per lane colour, plus the bass colour for the left pedal |
| `judgements.png` | the five words at their drawn size, with and without glow |
| `combo.png` | gold digits and the `COMBO` label |
| `left_panel.png`, `right_panel.png` | rules, rows and fixed lettering of the columns |
| `icons.png` | the pictures `ui_icons.png` lacks: player, FAST / SLOW and achievement rate |
| `jacket_frame.png` | the tilted frame |
| `bars.png` | life and song time bars |

Sky, title swoosh, difficulty chip, pad pictures, the other icons and the spark art are existing files. No existing file in `System/Graphics/` changes. Following the earlier Neon screens, these are simple shapes and lettering drawn by code, so there is no separate [Art] ticket.

The combo is a digit sheet because it changes with every hit. A gradient texture made each time, as for the results score, would cost time in the middle of play.

All font families are already in the game with their licenses. The PR only adds the missing sizes of Oxanium, Tomorrow and Saira Condensed. NX skins keep their own font selection.

## Affected files

- `DTXMania.Game/Lib/Stage/PerformanceStage.cs`: choice of playfield, the new drawing step and the shutter's place
- `DTXMania.Game/Lib/Stage/Performance/`: the new units, `IPerformancePlayfield`, `NoteRenderer`, `NxAttackEffectManager`, `HitTimingFeedbackDisplay`, `ProgressSectionBar`, `FirstHitWarmup`
- `DTXMania.Game/Lib/Stage/Neon/`: new font sizes, new icons, the shared jacket loader; `Lib/Stage/Result/NeonResultView.cs` for that loader
- `DTXMania.Game/Lib/UI/Layout/`: `PerformanceNeonLayout` and the lane geometry
- `DTXMania.Game/Lib/Resources/TexturePath.cs`, `.spritefont` files and `Content.mgcb`
- `System/Theme.ini`, `System/Graphics/7_neon_*`, `System/README.md`, `tools/README.md`
- `tools/skingen/`: a gameplay module, `generate_source.py`, `skingen.py`, `manifest.json`, `PROMPTS.md`, `test_skingen.py`
- `DTXMania.Test/`, `DTXMania.E2E/NeonSongSelectSmokeTests.cs`

## Trade-offs

- **A second playfield instead of more switches in `LanesPlayfield`.** The HUD and lane art share nothing with the NX layout. What they do share (notes, sparks, timing numbers, section rules) is reused through the lane geometry and `ProgressSectionBar`.
- **Tab on CX Neon keeps its old look** until DTXCX-102. After this PR the two modes differ in style, but Tab stays identical to today and this PR stays one reviewable size.
- **No fallback to classic during a song.** A lost texture costs one element, not the player's run.
- **The mockup's sample values are not copied.** Its skill, rate and time do not belong to one real run. Numbers come from the game's own rules.
- **The old background picture is still loaded** by the stage and covered by the sky. Skipping it would add a second place that has to know about the layout.
- **1920x1080 is an enlarged 1280x720 picture**, as on every screen. Lettering is a little softer there than in the mockup.
