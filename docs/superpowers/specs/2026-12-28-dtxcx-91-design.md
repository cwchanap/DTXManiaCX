# DTXCX-91 Design: CX Neon config screen

## Ticket

- **Plane:** [DTXCX-91 — [Config] CX Neon · Apply the arcade settings layout to System and Drums](https://app.plane.so/cwchanap/browse/DTXCX-91/) (was [HPA-1002](https://linear.app/cwchanap/issue/HPA-1002))
- **Mockups:** `Config.png` (browsing) and `Config-Editing.png` (editing a value), both 1920x1080, and `Config-Edit.html` (current; press Tab for System, select Input adjust, then press Enter and Up)
- **Builds on:** the CX Neon screens already merged (PRs #302, #305, #306, #309, #311) and the value editing of HPA-1120, which this ticket only gives a new look

## Goal

On CX Neon, Config still shows a recoloured NX screen: a small category list, a scrolling column of boxes and a description panel. After this change it shows the mockup: large System and Drums buttons under a big category picture, bright setting rows with their values in line, a framed value while editing, and a footer that shows what the drum pads do right now. Every other skin looks exactly as before.

## Scope

In scope, as one PR:

1. A theme key that turns the new layout on. Only the bundled CX Neon theme sets it.
2. The screen from the mockups for all three categories (System, Drums, Exit) and all of today's settings, not only the ones in the sample.
3. Drum Key Mapping as the first Drums row on the new layout, as in the mockup.
4. On the new layout, Tab as a shortcut between System and Drums, because the mockup's footer shows it.
5. The art files for it, drawn by `skingen`.

Non-goals:

- Any change to what a setting does, its limits, saving, applying screen settings on exit, NX score import, song folder reload or telemetry.
- The pop-up panels (System Key Mapping, Song Folders). They keep their look and draw on top of either layout. The Drum Mapping screen itself is DTXCX-90.
- Removing the classic layout or its `Config.*` theme keys. NX skins and the fallback use them.
- The home and stage picker buttons at the top right of the mockup. They are preview aids.
- Mouse support. Config has none today, on any skin.
- New image-model art or fonts. The drum, gear and back pictures are in the shared icon sheet, and the rest is simple shapes and lettering. No `[Art]` ticket is needed.

## Design

### 1. Opt-in and fallback

`Config.Layout=neon` in `System/Theme.ini`; the default is `classic`. The rules are those of the other Neon screens: a missing texture or font means one log line and the classic layout, there is no half-drawn state, and new art gets new names (`4_neon_*`), because NX skins fall back to CX Neon's files.

Config is the only screen where the skin changes **while it is open**. The key is therefore read on activation and again after each skin change. The old view is released and the new skin's layout loaded in one step, because the change also disposes the old skin's textures, and the player stays on the Skin row. A skin change that fails keeps the current skin and layout, as today.

### 2. Structure

| Unit | Responsibility |
| -- | -- |
| `ConfigStage` | Unchanged owner of the settings, focus, input, saving, panels, skin change and telemetry. Picks the layout and hands data to the view |
| `NeonConfigView` (new, in the existing `Lib/Stage/Config/`) | Loads and releases this screen's textures and fonts. Draws; decides nothing |
| `NeonConfigContent` (new, same place) | Plain data for one frame, from one pure function: category, where the focus is, visible rows with name and value, editing or not, help text, status text |
| `ConfigNeonLayout` (new, `Lib/UI/Layout/`) | All geometry and the row window, as pure functions |

- The view opens its own sprite batches, so the stage draws the view first and an open pop-up panel in its own batch after it.
- Those panels need the classic fonts and the white pixel, so the stage keeps loading them on Neon. The classic textures are only loaded for the classic layout.
- The view has no render targets, so a device reset needs no rebuild.

### 3. What the screen shows

Positions, sizes and colours come from the mockups at 1280x720. Where picture and CSS disagree, the picture wins.

| Part | Rule |
| -- | -- |
| Header | GAME CONFIG and the small brand name, as one picture |
| Category picture | Drums, gear, or back arrow for Exit, large, tilted, with a soft glow |
| Category buttons | System, Drums, Exit. The current one is bright and stands 12 px further right |
| Rows | Name on the left, value between two arrows on the right. Rows that open something show `>` instead of arrows. Song Folders keeps its count before it, and Drum Key Mapping shows five pads |
| Focused row | Bright, only while the focus is in the rows. While it is on the categories, no row is bright, so the player sees where Up and Down will act |
| Editing | The row stays bright, the value sits in a dark box with a white frame, and the arrows turn to down (left) and up (right) |
| Footer | Browsing: left cymbal with the back arrow, high tom up, low tom down, the folder icon for Tab, and crash or ride with the check. These are the pads that work here today. Editing: up and down get the words Increase and Decrease, and the folder goes away |

**More rows than fit.** The mockup shows eight Drums rows; the game has 9 System and 30 Drums settings. Eight rows are visible. The window moves by whole rows and keeps the focused one at the fourth place until the list reaches an end. A thin bar at the right edge shows the position. The classic layout's easing is not carried over.

**Names and values are the game's own** ("Screen Resolution", "VSync Wait", "ON"), not the sample wording. A value wider than its box, such as a skin name, first widens the box to the left, then narrows, then ends in an ellipsis. It never reaches the row's name.

**Two things the mockup has no place for**, but the screen needs:

- The one-line explanation of a setting, today in the description panel: a small help line under the rows, two lines at most. It shows only while the focus is in the rows, as today.
- The live status of an NX score import or song folder reload: one line above the rows.

**Text.** Kanit for names, values and actions, with the usual fallback to BIZ UDPGothic. Skin names can be Japanese, so this is where mixed text appears.

### 4. Changes to the stage's behaviour

Everything not listed here stays: Left and Right change a value directly, Enter toggles an On/Off setting with one hit, Enter edits numbers and lists, numbers stop at their limits, and Enter or Escape ends the edit on the same row.

- **Drum Key Mapping comes first** in Drums on the Neon layout, and stays last on the classic one, so that NX positions do not move. After a skin change the same settings are put in the order of the new layout, and Drums keeps the setting that the player had focused. If the player has not been in Drums yet, its list starts at the top.
- **Tab switches between System and Drums** on the Neon layout only, from Exit to System. It keeps the focus where it is (categories or rows) and each category remembers its row. It does nothing during an edit or while a panel is open, and nothing if the player has bound Tab to a system action. On the classic layout Tab does what it did before: nothing, or the system action the player bound it to.

### 5. Art

Drawn by a new `tools/skingen/neon_config.py` with the primitives in `neon_art.py`:

| File (`4_neon_` + name) | Use |
| -- | -- |
| `header.png` | header with lettering |
| `category.png`, `category_on.png` | category button, dark and bright |
| `row.png`, `row_on.png` | setting row, dark and bright |
| `value.png` | framed box of an edited value, stretched only in its plain middle |
| `picture_system.png`, `picture_drums.png`, `picture_exit.png` | the large category picture, tilted, with its shadow and glow |
| `arrows.png` | the arrow beside a value and the one inside the edit box, turned in the game |
| `footer.png`, `footer_edit.png` | the two footers, without the words |

Pads, icons and the night sky are existing files. The category pictures are baked from the 96 px cells of the shared icon sheet: tilt, shadow and glow come out sharper that way than when the game turns and tints a cell.

## Affected files

Only this ticket's: the three new classes, `neon_config.py`, the `4_neon_*` files, `ConfigStage.cs`, new tests and `NeonConfigSmokeTests.cs`.

**Shared with the other Neon screens.** DTXCX-88, 89 and 90 are built at the same time. This ticket only adds entries there and changes no shared behaviour:

| Shared file | Added |
| -- | -- |
| `System/Theme.ini` | `Config.Layout=neon` |
| `TexturePath.cs` | a CX Neon config group |
| `tools/skingen/`: `generate_source.py`, `skingen.py`, `manifest.json`, `test_skingen.py` | the `4_neon_` files |
| `System/README.md`, `tools/README.md` | a config section |
| Tests: `TexturePathTests`, `CxNeonPackTests`, `NeonSkinMock` | the config group |

Not touched: `NeonPalette` (this screen's own colours live in `ConfigNeonLayout`, as DTXCX-90 does it), `NeonCanvas`, `NeonViewArt`, `NeonIconCells`, `NeonFontSet`, `ManagedFont`, `Content.mgcb`, `ui_icons.png`, `neon_art.py`, `NeonSongSelectSmokeTests` and `DrumConfigStage`.

## Trade-offs

- **Own row and footer files**, although DTXCX-90 has similar plates. Sizes and pads differ, and sharing would make one of the two parallel PRs wait for the other. They can be merged later if they turn out the same.
- **Whole-row scrolling** instead of easing. Easing needs clipping, which the shared canvas does not offer for this. Whole rows keep the canvas unchanged.
- **Tab on Neon only.** One rule for every skin would be simpler, but the ticket keeps the NX controls unchanged.
- **Slanted text leans 8 degrees**, the one angle all Neon screens use, where the mockup has 6 and 9. The plates keep the mockup's angles.
