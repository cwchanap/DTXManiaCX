# DTXCX-88 Design: CX Neon startup screen

## Ticket

- **Plane:** [DTXCX-88 — [Startup] CX Neon · Show scan progress on the arcade startup screen](https://app.plane.so/cwchanap/browse/DTXCX-88/) (was [HPA-988](https://linear.app/cwchanap/issue/HPA-988))
- **Mockup:** `Startup.html` (press 1) and `Startup.png` (1920x1080), on the ticket. `Startup-with-scan-details.html` and `.png` are the same mockup plus the three small texts this spec adds (section 4).
- **Planned at the same time:** DTXCX-89 (Title), DTXCX-90 (drum mapping), DTXCX-91 (Config). They are built in parallel, so section 7 lists the shared files.

## Goal

While the game starts, CX Neon still shows NX's console log with other colours. After this change it shows the mockup: the chrome DTXManiaCX logo and a lit drum inside a turning ring, with the current step, a step counter and a segmented bar below. While songs are scanned it also shows which file is being read and how many charts were found, so a long first scan visibly moves. Every other skin looks exactly as before.

## Scope

In scope, as one PR:

1. A theme key that turns the new layout on. Only the bundled CX Neon theme sets it.
2. The startup screen from the mockup, driven by the real startup phase and scan reports.
3. The art for it, drawn by `skingen`.
4. Moving the loading screen's bar drawing to the shared Neon helpers, because this is the second screen with the same bar.

Non-goals:

- Any change to what startup does: phases, their order, the choice between scan and saved library, error handling, and the transition to Title.
- A percentage within the scan. On a first start the total is not known, and counting files first would make the start slower.
- Making the scan faster.
- The Title screen (DTXCX-89). It gets its logo from existing art and shares no picture with this one.
- The mockup's stage picker (the button at the top right) and its fixed 07 / 10 state.
- Removing the classic layout or its `Startup.*` theme keys. NX skins and the fallback use them.
- New fonts, sounds or image-model art.

## Design

### 1. Opt-in and fallback

`Startup.Layout=neon` in `System/Theme.ini`; the default is `classic`. The rules are those of the loading screen (DTXCX-97):

- The key is read once per activation. The skin is set before this stage starts, so an NX skin never shows a Neon frame.
- If a texture or font is missing, a font loads in another size than its baked one, or drawing fails, the stage logs one line, `CX Neon startup screen unavailable`, and uses `classic`. There is no half-drawn state, and startup goes on. The classic fonts are loaded only when that layout is used.
- Any skin falls back to CX Neon's files for art it lacks, as on the other Neon screens. A copied skin that asks for `neon` but has no `1_neon_dial.png` of its own is therefore completed with the bundled one and shows Neon. "Missing" above means missing from the bundled skin too. The same fallback is why new art gets new names (`1_neon_*`), and no existing file in `System/Graphics/` changes.

### 2. Structure

| Unit | Responsibility |
| -- | -- |
| `StartupStage` | Unchanged owner of phases, library work and the transition. Chooses the layout and keeps the last scan report as data instead of only as a finished sentence |
| `NeonStartupView` | Owns this screen's textures and fonts. Draws; decides nothing |
| `NeonStartupContent` | Plain data (status, step, bar fraction, detail, chart count) built by one pure function from phase, last scan report and library source |
| `StartupNeonLayout` | All geometry and pure functions, such as the dial's angle. In `Lib/UI/Layout/` |

View and content live in `Lib/Stage/Startup/` and use the helpers in `Lib/Stage/Neon/`. The view is updated once at the end of activation, so the first frame is already complete.

The classic background that `BaseStage` loads is left alone. It costs one unused texture for a few seconds, and leaving it keeps the NX path untouched.

### 3. Progress

The bar shows the step number over ten: step 07 is 70%, `Ready` is 100%. It never moves on its own. Today's bar creeps forward by guessed durations, which says nothing about the real work.

Only two of the ten steps take time: opening the library and the song step. The others pass in one frame each, so in practice the player sees step 03 briefly and step 07 for the rest. With 6,000 charts in a cloud container, a first start took 10 to 12 seconds until the change to Title began, and a second start with nothing to scan about 3.5. That is why the detail line matters more than the bar.

| Step | Status text |
| -- | -- |
| 01 to 06 | Loading sounds, Checking settings, Opening library, Loading songs, Loading scores, Checking files |
| 07 | `Checking songs` until the stage knows whether a scan is needed. Then `Scanning songs`, or `Loading saved songs` when the saved library is used, also after a failed scan. While the scan stores its results, the name of that operation, such as `Saving songs`; the file name then goes away and the chart count stays |
| 08 to 10 | Building playlists, Saving library, Ready |

The last two texts need one new fact: the worker that picks between scan and saved library reports its choice, either way, to the update thread through the same scope that already carries its results. The decision itself does not change.

### 4. What the screen shows

| Part | Source and rule |
| -- | -- |
| Sky | The song select sky (`5_neon_background.png`), which is the mockup's sky, under the dimming of the mockup |
| Ring, drum, logo | Fixed pictures at the mockup's places. The inner two arcs turn once in 14 seconds, by elapsed time |
| Status and step | Left and right above the bar, `07 / 10` with the first number white |
| Bar | Slanted and segmented, the same bar as on the loading screen at another size |
| Detail line (added) | Only at step 07 of a scan. Left: folder and file being read, reported before the file is parsed, so a slow chart shows its own name. Right: `3,818 charts`, the number found so far. Reports from the storing part carry other totals in the same field, so the count comes only from reports that name a file |
| Version (added) | Small, bottom right |

- **Why the added texts.** The ticket asks to keep diagnostics accessible and to check Japanese and long names, but the mockup shows neither. The detail line and version cover both in the mockup's own style. The old list of finished phases goes away on this layout, because the step counter says the same. Warnings still go to the log file, as today.
- **Charts, not songs.** The scanner's number counts chart files. Today's text calls them songs, which is wrong when a song has several charts. Classic keeps its text.
- **Long names** follow the existing rule: narrow to 60%, then an ellipsis. In `folder / file` the folder is cut first, because the files of a song often differ only in their own name. The left text ends before the chart count.
- **Japanese and other missing glyphs** use the existing whole-string fallback to BIZ UDPGothic, then NotoSerifJP.
- **Fonts.** The ticket text names Kanit and Oxanium, but also says to match the HTML, which uses Saira Condensed for these texts. The HTML wins, as in DTXCX-93 and 102. All sizes needed are already in the game.

### 5. Shared bar

The loading screen's bar drawing moves from `NeonSongTransitionView` into `NeonProgressBar` in `Lib/Stage/Neon/`. It takes the track's place and the filled width, and slants the bar about its own middle. It keeps using the three `6_neon_progress_*` pictures. The track picture is drawn in slices, so its border stays one pixel wide at the shorter width. The loading screen must look exactly as before.

### 6. Art

Drawn by a new `skingen` module, `neon_startup.py`, from the shapes in `Startup.html`, and registered in `manifest.json` and `TexturePath`:

| File (`1_neon_` + name) | Use |
| -- | -- |
| `ring.png` | full-screen overlay: dimming, outer ring with its glow and ticks, and the drum |
| `dial.png` | the two arcs that turn |
| `wordmark.png` | the chrome logo with its slash, at the mockup's size here (1.36 times the Title size) |

The logo is drawn from Kanit Black and Permanent Marker, both already in the repository. The drum is the mockup's own painting. The copy in `ui_icons.png` is too small for this size, so the drum from the mockup is kept as a source picture under `tools/skingen/source/`, as the rank badges are.

### 7. Shared files

The other three Neon tickets add to some of the same files. This PR only adds lines there. After a merge conflict, keep the entries of both sides and run `skingen` again instead of merging its output by hand:

- `TexturePath.cs`, `System/Theme.ini`, `System/README.md`, `tools/README.md`
- `tools/skingen/`: `manifest.json`, `generate_source.py` and `skingen.py` (the `1_neon_` prefix), `test_skingen.py`
- Tests: `NeonSkinMock.cs`, `TexturePathTests.cs`, `CxNeonPackTests.cs`. `NeonSongSelectSmokeTests.cs` is touched by this PR only

Existing shared code changes in one place only: the bar leaves `NeonSongTransitionView` and `SongTransitionNeonLayout` (section 5). None of the other three plans needs to wait for this one. DTXCX-89 confirmed that it needs neither the logo nor the bar.

## Affected files

- `DTXMania.Game/Lib/Stage/StartupStage.cs`, new `Lib/Stage/Startup/`, new `Lib/UI/Layout/StartupNeonLayout.cs`
- `DTXMania.Game/Lib/Stage/Neon/` (new `NeonProgressBar`), `Lib/Stage/SongTransition/NeonSongTransitionView.cs`, `Lib/UI/Layout/SongTransitionNeonLayout.cs`
- New `tools/skingen/neon_startup.py`, new `System/Graphics/1_neon_*`
- The shared files in section 7

## Trade-offs

- **A bar that stands at 70% during the scan.** It is honest and matches the mockup. The file name and chart count show that work goes on.
- **The logo exists twice**, here as a picture and on Title inside its backdrop art. Cutting it out of the backdrop would bring the drummer behind it along.
- **A shared bar instead of a copy** touches the finished loading screen. The change is small, and a pixel check covers it.
- **No Neon stage base class.** The screens still share only drawing helpers.
