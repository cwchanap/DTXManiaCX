# DTXCX-90 Design: CX Neon drum mapping screen

## Ticket

- **Plane:** [DTXCX-90 — [Drum Mapping] CX Neon · Connect the illustrated drum kit to the binding list](https://app.plane.so/cwchanap/browse/DTXCX-90/) (was [HPA-1001](https://linear.app/cwchanap/issue/HPA-1001))
- **Mockups (original):** `Drum-Mapping.png` and `Mapping-Listening.png` (1920x1080, on the ticket), `Mapping-States.html` (on HPA-1001, press 8)
- **Mockups (added with this plan):** `DTXCX-90-Bindings.png`, `-Listening.png`, `-Unbound.png`, `-Reset.png` (on the ticket) and [their HTML](https://drive.google.com/file/d/1OHmMcwx9FqcdhXAQMlmtcjk-OmqFXOKj/view). They keep the original look and add what the originals leave out (section 3)
- **Builds on:** the merged CX Neon screens (PRs #302, #305, #306, #309, #311) and today's drum mapping page (PRs #223, #264)

## Goal

On CX Neon, the drum mapping page still has the older look: four dark panels, small monospaced text and lane codes. After this change it shows the mockup: a large illustrated kit with a picture of each pad, a plate for the selected pad, and ten slanted rows with key caps and MIDI notes. The kit, the plate and the list always show the same selected pad. Every other skin looks and works exactly as before.

## Scope

In scope, as one PR:

1. A theme key that turns the new layout on. Only the bundled CX Neon theme sets it.
2. The page in all its states: browsing, listening, hit test, unbound pad, notices, reset prompt.
3. Everything today's page can do: several bindings per pad, velocity thresholds, removal, hit readout, MIDI device status.
4. Mouse areas that match the new picture.
5. New art files, drawn by `skingen`.

Non-goals:

- Any change to capture, reserved keys, the append and move rules, saving, reset or the pad commands. HPA-1221 settled those.
- Removing the classic page. NX skins and the fallback use it.
- The mockup's stage picker (top right), its sample values and simulated timing.
- Changes to `ConfirmPrompt`. Title uses it too.
- Making `game_click` work here. The page reads the real mouse, on every skin.
- New image-model art or fonts. Kit, pads, icons and sky are existing files, and the baked font sizes are enough. No `[Art]` ticket is needed.

## Design

### 1. Opt-in and fallback

`DrumConfig.Layout=neon` in `System/Theme.ini`; the default is `classic`. The rules are those of the other Neon screens:

- The key is read once per activation.
- A missing texture or font, or a font in another size, gives one log line and the classic page. There is no half-drawn state.
- New art gets new names. No existing file in `System/Graphics/` changes, because NX skins fall back to those files.

The screen has no text made into textures. So it needs no rebuild after a device reset, and nothing can fail after the view was made.

### 2. Structure

| Unit | Responsibility |
| -- | -- |
| `DrumConfigStage` | Unchanged owner of focus, capture, edits, flashes, notices and the prompt. Picks the layout on activation |
| `DrumConfigAreas` (new, `Lib/UI/Layout/`) | What can be clicked and where: rows, kit pieces, reset, and on Neon also the plate, its button and the gear. One instance per layout, no graphics device |
| `DrumBindingList` | Lays out binding chips, as today, but into an area and with chip sizes it is given, instead of always the classic row's |
| `NeonDrumConfigView` (new, `Lib/Stage/DrumConfig/`) | Loads and releases this screen's textures and fonts. Draws; decides nothing |
| `DrumConfigNeonLayout` (new, `Lib/UI/Layout/`) | All Neon geometry, pad names and colours |
| `DrumConfigRenderer` | Unchanged classic page |

Two points matter:

- **One source for drawing and clicking.** The stage lays out rows and chips once per frame, for the active layout, and uses the same result to draw and to hit-test. Today the stage reads the classic positions directly, so a second look without this step would have clicks in the wrong places.
- **Same frame data.** Both layouts draw from today's `DrumConfigView`. Neon adds two fields: the laid-out chips of the selected pad for the plate, and whether the left cymbal stops the current listen, for the footer.
- **The stage can be activated without a graphics device.** Today `OnActivate` always makes a real `SpriteBatch` and the classic renderer, so no unit test can cover the choice of layout. Making them moves into two small overridable methods, as `ResultStage` and `SongTransitionStage` already do for the batch.

The new view opens its own sprite batches, so the stage chooses the layout before it begins its own.

### 3. What the screen shows

The original mockup has one key and one MIDI note per pad. The ticket asks to keep several bindings, velocity and device status. The rows stay as in the mockup and work as a summary. The plate below the kit becomes the place to edit.

| Part | Rule |
| -- | -- |
| Header | "DRUM MAPPING" and the game's name. At the right the MIDI device: a dot (green when connected, grey when not) and its name, then the gear button. Long device names are narrowed, then cut |
| Kit | `drumkit_set.png` at 585x381 with all ten pad pictures, the left pedal included. The selected pad sits in a dark round badge with a white ring and a glow in the pad's colour |
| Rows | Pad picture, name, first key as a key cap, first MIDI note, pencil. `+N` beside a cell counts the further keys or notes. The selected row is bright cyan with dark text |
| Unbound pad | Only when the pad has no binding of any kind: a dark red row with `UNBOUND` and dashes. A pad with only a MIDI note shows a dash as its key and is not flagged. When selected, the row is cyan and keeps the `UNBOUND` tag |
| Plate | Pad picture, name in capitals and a pencil. Below it all bindings as chips. The focused chip has a cyan ring. A focused MIDI chip also shows its velocity and the `-`, `+` and `×` controls, a focused key chip only `×`. Chips that do not fit are counted with `+N`, and the focused chip always stays in view |
| Status line | One line below the plate: the listening prompt, notices and warnings, with today's texts. When idle: `Hit a pad to test it. Enter adds, Del removes, -/+ velocity, Esc saves and exits.` While the plate has more bindings than it shows: `Left/Right selects a binding. Enter adds, Del removes, -/+ velocity, Esc exits.` |
| Hit test | A hit lights the pad on the kit and its row in the pad's colour and fades as today. The row shows today's readout, such as `HIT MIDI 38 VEL 96`, over its right end and beside the key cap, narrowed when a wide key leaves less room. Several pads can light at once. A selected pad keeps its ring while it flashes |
| Mouse over | The pad's row and badge get a faint light edge, as today on the classic page. The selected look wins |
| Listening | The row's key cap shows `…`. The plate shows `Listening…` and a back arrow in place of the pencil. The status line has the full prompt, which says how to stop. Existing chips stay visible |
| Reset | The round arrow in the footer. Focused, it gets a red ring, no pad is selected, and the plate reads `RESET TO DEFAULTS` with a note that pads cannot reset |
| Reset prompt | `ConfirmPrompt` unchanged in text, size, buttons and input. The Neon view paints it in this screen's fonts and colours |
| Footer | Left cymbal with the back arrow, high and low tom with up and down, crash and ride with the green check |

**Differences from the original mockup, on purpose:**

- The plate is 96 px high instead of 70 and starts 8 px further up, for the chips and the status line.
- The device name takes the free space left of the gear, and the stage picker is gone.
- While listening, the footer pads that do not act as shown are darkened. That is the toms and cymbals always, and the left cymbal when it would be captured. The mockup leaves them bright, which would promise navigation that does not happen.
- Slanted text leans 8 degrees, the one angle all Neon screens use. The shapes keep the mockup's angles.

**Names.** The rows use the mockup's names, so lane 8 is `Right cymbal`. Classic calls it `Cymbal`. Status messages use the names of the active layout, so the message and the row always agree.

**Text.** Kanit for names, chips and messages, Saira Condensed for the column heads, and the Orbitron brand text is part of the header picture. Only device names can hold Japanese text here. They use the existing whole-string fallback to BIZ UDPGothic, then NotoSerifJP.

### 4. Input

Nothing changes for keys and pads. The rules to preserve:

| State | HT / LT | CY / RD | LC | Esc | Right click |
| -- | -- | -- | -- | -- | -- |
| Browsing | move | listen for one hit | back to Config | save and exit | nothing |
| Listening, started by a pad | captured, then stops | captured, then stops | cancels | cancels | cancels |
| Listening, started by Enter or a click | captured | captured | captured | stops | stops |
| Reset focused | move | explains that pads cannot reset | back to Config | save and exit | nothing |
| Reset prompt open | ignored | ignored | ignored | cancels | nothing |

The ticket says the left cymbal "binds while listening". That is true for a listen started by Enter or a click. In one started by a pad it cancels, so that a player without a keyboard can always get out. This is the shipped rule and stays.

Mouse areas on Neon:

- A row or a kit piece selects the pad and listens, as today. A click on the pad picture or the drum behind it counts.
- A key cap or MIDI number selects the pad with that binding focused and does not listen, as chips do today. The plate then edits it.
- The plate's chips and their controls work as today's chips. Its pencil starts listening, and its back arrow stops it.
- The gear does what Esc does. The round arrow opens the reset prompt.
- The footer's pad pictures are hints, not buttons, as on the other Neon screens.
- **While listening**, a click on another pad (its row, a cell in it, or its drum) moves the listen there, as today. The gear and the back arrow only stop the listen, the round arrow stops it and opens the prompt, and a click on the listening pad or on a plate chip does nothing.

### 5. Art

Drawn by a new `tools/skingen/neon_drum_mapping.py` with the primitives in `neon_art.py`. The prefix is `drumkit_neon_`, next to `drumkit_set.png`, so it cannot collide with the Config screen's files:

| File (`drumkit_neon_` + name) | Use |
| -- | -- |
| `header.png`, `footer.png` | strips with lettering, empty gear button, empty pad caps, chevrons and strike panel |
| `row.png`, `row_selected.png`, `row_unbound.png` | the three row looks |
| `row_flash.png`, `pad_flash.png` | white glows, tinted in the pad's colour |
| `plate.png`, `badge.png` | a dark part and a white part that is tinted in the pad's colour |
| `pad_halo.png` | the soft light behind each pad of the kit, white, tinted in the pad's colour |
| `chips.png` | key cap, chip, focused chip and control buttons, stretched in slices |
| `dialog.png` | the reset prompt's panel and its four button looks: plain and focused, for Cancel and for Reset |

Sky, kit, pads and icons are existing files. The round arrow and the pencil are already in `ui_icons.png`; only their names are missing from the icon list. Pad colours are the lane colours that gameplay uses with the pad pictures, with the ride in mint.

## Affected files

Only this ticket's: `DrumConfigStage.cs`, `Lib/Stage/DrumConfig/`, `DrumConfigAreas`, `DrumConfigNeonLayout`, `neon_drum_mapping.py`, the `drumkit_neon_*` files, their tests and a new `NeonDrumMappingSmokeTests.cs`.

**Shared with the other Neon screens.** DTXCX-88, 89 and 91 are built at the same time. This ticket only adds entries to shared files and changes no shared behaviour:

| Shared file | Added |
| -- | -- |
| `System/Theme.ini` | `DrumConfig.Layout=neon` |
| `TexturePath.cs` | a CX Neon drum mapping group |
| `NeonIconCells.cs` | the names `Reset` (cell 18) and `Edit` (cell 19). PR #312 adds the same `Edit` |
| `tools/skingen/`: `generate_source.py`, `skingen.py`, `manifest.json`, `test_skingen.py` | the `drumkit_neon_` files |
| `System/README.md`, `tools/README.md` | a drum mapping section |
| Tests: `TexturePathTests`, `CxNeonPackTests`, `NeonSkinMock` | the drum mapping group |

Not touched: `NeonCanvas`, `NeonViewArt`, `NeonFontSet`, `NeonPalette`, `ConfirmPrompt`, `ConfigStage`, `KeyBindings`, `ui_icons.png`, `Content.mgcb` and `NeonSongSelectSmokeTests`. This screen's colours live in its own layout class for that reason.

## Trade-offs

- **Editing on the plate, not in the rows.** Chips with velocity and controls in each row would need about 310 px and push the mockup's KEY and MIDI columns together. The plate has 460 px, more than today's rows, and the list keeps the mockup's look. The cost is that other pads show only their first key and note, with a count.
- **`DrumConfigAreas` instead of `if (neon)` at each click test.** It is one small class, and the only new abstraction. The classic instance returns today's numbers.
- **The prompt is painted by this view**, although Title could want the same look later. DTXCX-89 keeps the old look for its quit prompt, so there is one user today and nothing to share yet.
- **The footer shows pads only**, as in the mockup. The keyboard commands move to the idle status line.
