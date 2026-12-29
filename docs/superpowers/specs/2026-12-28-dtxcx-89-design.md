# DTXCX-89 Design: CX Neon title screen

## Ticket

- **Plane:** [DTXCX-89 — [Title] CX Neon · Bring the drummer artwork and arcade menu to Title](https://app.plane.so/cwchanap/browse/DTXCX-89/) (was [HPA-990](https://linear.app/cwchanap/issue/HPA-990))
- **Mockup:** `Title.png` (1920x1080), attached to the ticket; `Title.html` (press 2), attached to HPA-990
- **Builds on:** the CX Neon screens already merged: song select, loading, results and gameplay (PRs #302, #305, #306, #309, #311)

## Goal

On CX Neon, Title already shows the drummer and the chrome wordmark, but the menu is still NX's small strip of text rows. After this change it shows the mockup's menu: three big slanted buttons with icons, a bright focused button, and a footer with the drum pads that work here. Every other skin looks exactly as before.

## Scope

In scope, as one PR:

1. A theme key that turns the new layout on. Only the bundled CX Neon theme sets it.
2. The menu and the footer from the mockup.
3. Mouse hover and click areas that match the new buttons, and a resting pointer that no longer takes the focus.
4. Four small art files drawn by `skingen`, and two font sizes of a face the game already ships.

Non-goals:

- **New background or logo art.** `2_arcade.jpg` already holds the mockup's drummer and wordmark, in the same place and crop. At 1280x720 it differs from `Title.png` by only a few colour levels outside the menu and footer. It stays as it is, and no `[Art]` ticket is needed.
- Any other change to what the menu does: order, wrap-around, sounds, transitions, the debounce, or which keys and pads work. The one change is the resting pointer below.
- The quit prompt and the crash and update notifications. They keep their look, position and input priority, and draw on top.
- The mockup's stage picker (top right) and its footer button with the round arrow. That button restarts the preview; the game has no such action.
- Making `game_click` work on Title. Only song select reads clicks from the game API. Title reads the real mouse, on every skin.
- Removing the classic menu or its theme keys. NX skins and the fallback use them.

## Design

### 1. Opt-in and fallback

`Title.Layout=neon` in `System/Theme.ini`; the default is `classic`. The rules are those of the other Neon screens:

- The key is read once per activation, so a skin change in Config shows on return to Title.
- If a texture or font is missing, a font or the footer picture has another size, or preparing the view throws, the stage logs one line and shows the classic menu. There is no half-drawn state.
- New art gets new names (`2_neon_*`). No existing file in `System/Graphics/` changes, because NX skins fall back to those files.

`Title.MenuX`, `Title.MenuY` and `Arcade.Artwork` stay in the theme. The classic fallback uses the first two, and the backdrop is still chosen by the third.

### 2. Structure

| Unit | Responsibility |
| -- | -- |
| `TitleStage` | Unchanged owner of lifecycle, input, sounds, transitions, prompt and notifications. Picks the layout, and still draws the backdrop |
| `NeonTitleView` (new, `Lib/Stage/Title/`) | Loads and releases this screen's textures and fonts. Draws menu, footer and version for a given focused index; decides nothing |
| `TitleNeonLayout` (new, `Lib/UI/Layout/`) | All geometry as pure functions, including the hit area of each button |

The view is smaller than the other Neon views: its text never changes, so it has no render targets, no rebuild after a device reset and no content class.

Two points in the stage:

- The view opens its own sprite batches. So on Neon the stage draws the backdrop in one batch, then the view, then notifications and prompt in another.
- Mouse input asks one function for an entry's area: the layout's box on Neon, today's row otherwise. The classic drawing code does not change at all.

### 3. What the screen shows

Where picture and CSS disagree, the picture wins: the buttons are wider in `Title.png` than the CSS width.

| Part | Rule |
| -- | -- |
| Buttons | GAME START, CONFIG, EXIT, with the drum, gear and power icons and a chevron at the right end. 71 px high with 10 px between them, starting at y 326. The dark buttons are slightly see-through |
| Focused button | Bright cyan with fine lines and stripes, dark and larger text, 26 px further left. It is the same art for all three |
| Power icon | Pink on a dark button as in the mockup, dark on the focused one. The mockup never shows EXIT focused, and pink on cyan is hard to see |
| Footer | High tom with an up arrow, low tom with a down arrow, and crash or ride with the green check in the bright panel at the right. These are the pads that work on Title today |
| Version | `v` and the version number, small and dim in the footer's empty middle, in Oxanium |

- **Version line.** The mockup has none, but it is useful in bug reports. Today's long line at the top left, "DTXManiaCX v… - MonoGame Edition", stays on the classic layout.
- **Focus** moves at once, together with the existing sound. The classic slide and cursor flash are not carried over; the bright button shows the focus well enough.
- **Hit areas** are upright boxes that cover a button both focused and not. They therefore do not move when the focus does, and hovering at an edge cannot flicker. The price is a 25 px strip beside each button that also reacts.
- **Resting pointer.** On every skin, a mouse pointer that already lies on an entry when Title opens chooses nothing until it moves or clicks. Before, it took the focus from GAME START, and the bigger buttons would make that common for a drummer who uses the pads.
- **Notifications** sit at the top right (x 940 to 1264, y 16 to 136), clear of wordmark, menu and footer.
- **Japanese text.** Nothing on this screen comes from songs or the player, so there are no long names here. The font set still loads the usual BIZ UDPGothic fallback.

### 4. Art and fonts

Drawn by a new `tools/skingen/neon_title.py` with the primitives in `neon_art.py`:

| File (`2_neon_` + name) | Use |
| -- | -- |
| `row.png` | dark button with its chevron |
| `row_focused.png` | bright button with lines, stripes, glow and chevron |
| `power.png` | white power sign, tinted in the game |
| `footer.png` | footer bar, pad caps, arrows and bright panel |

Drum, gear and check come from the shared icon sheet, pad pictures from the shared pad sheet.

Fonts: Kanit Black at 22 and 26 pt, for the mockup's 29 and 35 px. The largest one today is 19 pt and would look soft when scaled up. The license is already bundled. Like the other sizes above 14 pt they are baked compressed.

## Affected files

Only this ticket's: `NeonTitleView`, `TitleNeonLayout`, `neon_title.py`, the `2_neon_*` files, two `.spritefont` files, `TitleStage.cs`, new tests and `NeonTitleSmokeTests.cs`.

**Shared with the other Neon screens.** DTXCX-88, 90 and 91 are built at the same time and touch many of the same files. This ticket only adds entries there and changes no shared behaviour:

| Shared file | Added |
| -- | -- |
| `System/Theme.ini` | `Title.Layout=neon` |
| `TexturePath.cs` | a CX Neon title group |
| `NeonFontSet.cs`, `ManagedFont.cs`, `Content.mgcb` | Kanit Black 22 and 26 |
| `tools/skingen/`: `generate_source.py`, `skingen.py`, `manifest.json`, `test_skingen.py` | the `2_neon_` files |
| `System/README.md`, `tools/README.md` | a title section |
| Tests: `TexturePathTests`, `CxNeonPackTests`, `ManagedFontAssetMappingTests`, `NeonSkinMock` | the title group and font sizes |

Not touched: `NeonCanvas`, `NeonViewArt`, `NeonPalette`, `ui_icons.png` and its icon list, `NeonSongSelectSmokeTests`, and the chrome wordmark recipe, which belongs to DTXCX-88.

## Trade-offs

- **The power sign gets its own file** instead of a cell in `ui_icons.png`. That sheet is shared and has no free cell.
- **An own footer file** instead of reusing the one of song select or results. Their pads differ, and sharing would tie the screens together for a few kB.
- **Slanted text leans 8 degrees**, the one angle all Neon screens use, where the mockup has 10. The button shapes keep the mockup's 10.
