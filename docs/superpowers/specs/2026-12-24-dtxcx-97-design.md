# DTXCX-97 Design: CX Neon loading screen

## Ticket

- **Plane:** [DTXCX-97 — [Song Transition] CX Neon · Carry the selected chart into the loading screen](https://app.plane.so/cwchanap/browse/DTXCX-97/) (was [HPA-1100](https://linear.app/cwchanap/issue/HPA-1100))
- **Mockup:** `Loading.html` (press 4) and `Loading.png` (1920x1080), attached to the ticket
- **Builds on:** HPA-1107, the CX Neon song select ([PR #302](https://github.com/cwchanap/DTXManiaCX/pull/302), merged)

## Goal

Between song select and gameplay, CX Neon still shows NX's loading layout with other colours. After this change it shows the mockup: the song's jacket in a tilted frame over a blurred copy of itself, an angled dark panel with difficulty, title, artist, tempo, duration and note count, and a progress strip along the bottom. Every other skin looks exactly as before.

## Scope

In scope, as one PR:

1. A theme key that turns the new layout on. Only the bundled CX Neon theme sets it.
2. The loading screen from the mockup, drawn from the selected chart.
3. Moving the Neon drawing helpers from song select to a shared place, in the game and in `skingen`, because this is the second screen that needs them.
4. Two missing font sizes. All faces and licenses are already in the game.

Non-goals:

- Any change to the loading lifecycle: the 3 second delay, Enter or a pad to skip, Back to return, the sound, telemetry, and the request handed to gameplay.
- Real loading progress. This stage loads no chart or audio; gameplay does that after it. See section 4.
- The other Neon stages (DTXCX-88 to 93 and 102). They can use the shared helpers later.
- The mockup's stage picker (the button at the top right), sample data and entry animation.
- Changing which picture counts as a song's jacket.
- Removing the classic layout or its `Transition.*` theme keys. NX skins and the fallback use them.
- Image-model art. All new pieces are simple shapes drawn by `skingen`.

## Design

### 1. Opt-in and fallback

`Transition.Layout=neon` in `System/Theme.ini`; the default is `classic`. The rules are the ones HPA-1107 set for song select:

- The key is read once per activation. A skin without the key gets `classic`.
- If a texture or font the layout needs is missing, the stage logs one line and uses `classic`. There is no half-drawn state. A font that loads in another size than its baked one counts as missing: when a size is absent, the font loader quietly hands out a smaller one of the same family. This applies to the faces of this screen, not to the Japanese fallbacks, which may step down on devices with small textures. Song select keeps its current check.
- NX skins fall back to CX Neon's files for art they lack. So new art gets new names (`6_neon_*`), and no existing file in `System/Graphics/` changes.

### 2. Structure

| Unit | Responsibility |
| -- | -- |
| `SongTransitionStage` | Unchanged owner of lifecycle, timer, input, sound, jacket lookup, telemetry and the hand-over to gameplay. Chooses the layout and passes data to the view |
| `NeonSongTransitionView` | Owns this screen's textures, fonts and rendered textures (title, backdrop). Draws; decides nothing |
| `NeonSongTransitionContent` | Plain data built by one pure function from song, difficulty and play speed / pitch text |
| `SongTransitionNeonLayout` | All geometry and pure functions, such as title size and progress width. In `Lib/UI/Layout/` |

The view and its content live in `Lib/Stage/SongTransition/`. With the view active, the stage loads only the sound and the jacket and skips the classic background, fonts and sprites.

With the view active, the last step of the jacket lookup, the skin's default picture, also reports a failed load. Today that step gets a white 1x1 texture for a missing or broken file, which the view would stretch over frame and backdrop. The search order and the classic layout stay the same.

Two small changes to `SongTransitionStage` keep the unused classic art out and make activation testable. They change nothing on screen for any skin:

- It returns no path from `GetBackgroundTexturePath`. Today `BaseStage` loads `6_background.jpg` for a second copy that this stage never draws; the classic layout has its own.
- It creates its `SpriteBatch` through a virtual method, as `PerformanceStage` does. Activation can then run in unit tests without a graphics device.

**Shared helpers** move from `Lib/Stage/SongSelection/` to `Lib/Stage/Neon/`: `NeonCanvas`, `NeonText`, `NeonFontSet`, `NeonGradientText`, `NeonShapes`, `NeonPalette`, `NeonViewArt`, and the icon cells that now sit in `SongSelectionNeonLayout`. `Lib/Stage` is chosen over `Lib/UI` because only stages use them and the pad art helper already depends on a stage class. These things change on the way:

- `NeonViewArt` and `NeonFontSet` take the list of files and faces a screen needs, and the screen's name for the log line. Today both load the full song select list. Pad pictures are only looked up when the screen loads the pad sheet, and faces are found by name instead of by position in the full list.
- What a chart shows (tier, name, level, BPM, duration, notes) becomes one small shared function, so both screens always agree. Without a chart there is no tier, name or level, and the other values are what song select shows today.
- The gold title (gradient, glow and drop shadow) moves out of `NeonLeftPanel` into a shared function, so both screens draw it from one recipe.
- Taking the play speed off a Recent song's title becomes its own shared function. Song select still puts that speed before the artist.
- Parts only song select uses (list, cards, graph and its bar shading, record, footer, drum guide) stay where they are. Nothing in `Lib/Stage/Neon/` refers back to `Lib/Stage/SongSelection/` or `SongSelectionNeonLayout`.

The same split happens in `tools/skingen/`: the drawing primitives in `neon_song_select.py` move to `neon_art.py`, which both art modules import.

Song select must look and behave exactly as before the move, and its art files must not change.

### 3. What the screen shows

| Part | Source and rule |
| -- | -- |
| Jacket | The texture the stage already loads: the song's preview image, then the common file names, then the skin's default jacket. The frame is 380x380 px, centred on (300, 320) and tilted 6 degrees anticlockwise. The picture inside is 366x366 px, because the mockup's 3 px border and 4 px padding count towards the 380. It is cropped to a square for that inner size, so the frame covers none of it. If even the default does not load, the frame holds the plain placeholder colour of song select |
| Backdrop | The same picture, large, blurred and dimmed, over the song select sky (`5_neon_background.png`). Without a jacket, only the sky |
| Difficulty badge | Tier colour, name and level of the chart from `GetCurrentDifficultyChart`, which is the chart that starts. The level always shows in full, `3.60` included; a long name is narrowed or cut instead. No badge when the song has no chart |
| Title | Permanent Marker with the gold gradient and swoosh of song select |
| Artist | Kanit Medium |
| Tempo, duration, notes | Same values and icons as song select; notes are drum notes only |
| Progress strip | `LOADING`, a percentage and a bar |
| Play speed / pitch | Only when not at the default, between `LOADING` and the percentage. The mockup has no place for it, but the player sees it on this screen today |

- **Long titles.** The title uses the large size when it fits the panel (about 555 px), otherwise the 37 pt size of song select. If that is still too wide, the existing rule applies: narrow to 60%, then an ellipsis. Artist and difficulty name use the same rule. Everything stays on one line, so nothing can push the rows below.
- **Japanese and other missing glyphs** use the existing whole-string fallback to BIZ UDPGothic, then NotoSerifJP.
- **Recent tab.** A song started from Recent carries the speed of that earlier play in its title. The loading screen drops it. Gameplay uses the current setting, so the progress strip is the only place that shows a speed.

### 4. Progress strip

The stage has a fixed 3 second delay and no real work to measure, so the bar shows the time until the song starts: elapsed time over the delay, held at 100%. This matches the mockup and the ticket's "reuse the current loading lifecycle". A skip starts the song at once, whatever the bar shows.

### 5. Blurred backdrop

Made once per activation: the jacket is scaled down in a few steps to a small texture and drawn enlarged with smooth filtering. There is no blur shader and no cost per frame. The steps come from a pure function, so odd jacket sizes can be tested without a device.

Backdrop and title are made outside draw. The stage is drawn once before its first update, because song select enters it with an instant transition. So the stage updates the view once at the end of activation, as song select does, and the first frame is already complete.

Both are made again after `IGraphicsManager.DeviceReset`. Making the backdrop restores the previous render targets and disposes the in-between textures at once, also when it fails.

### 6. Art and fonts

New files, drawn by a new `skingen` module next to `neon_song_select.py` and registered in `manifest.json` and `TexturePath`:

| File (`6_neon_` + name) | Use |
| -- | -- |
| `split.png` | full-screen overlay: angled dark panel, bright edge, fine diagonal lines |
| `disk.png` | record disk with its ring of ticks behind the jacket; turns slowly by elapsed time |
| `jacket_frame.png` | tilted frame and glow over the jacket, open in the middle for the 366 px picture |
| `chip.png`, `chip_shade.png` | difficulty badge: a white shape tinted with the tier colour, and its shading and border |
| `progress_track.png`, `progress_fill.png` | progress bar, empty and full |

The sky, title swoosh and icons are the existing song select files.

New font sizes: Permanent Marker 62 pt for the title and Kanit Medium 19 pt for the artist. The other text uses sizes that are already baked, scaled by a point or two where needed.

## Affected files

- `DTXMania.Game/Lib/Stage/SongTransitionStage.cs`, new `Lib/Stage/SongTransition/`, new `Lib/Stage/Neon/`
- `DTXMania.Game/Lib/Stage/SongSelection/` (helpers moved out, references updated)
- `DTXMania.Game/Lib/UI/Layout/`: new `SongTransitionNeonLayout`; icon cells move out of `SongSelectionNeonLayout`
- `DTXMania.Game/Lib/Resources/`: `TexturePath`, `ManagedFont`; two `.spritefont` files and `Content.mgcb`
- `System/Theme.ini`, `System/Graphics/6_neon_*`, `System/README.md`, `tools/README.md`
- `tools/skingen/`: new `neon_art.py` and the loading screen module; `neon_song_select.py`, `generate_source.py`, `skingen.py`
- `DTXMania.Test/`, `DTXMania.E2E/NeonSongSelectSmokeTests.cs`

## Trade-offs

- **A timed bar, not real progress.** Real progress would mean moving chart and audio loading out of gameplay. That is a different ticket.
- **Moving the helpers now** makes this PR's diff larger, but the change is mechanical and existing tests cover it. Copying them, or referring to song select from other stages, would cost more with each further Neon stage.
- **No general Neon stage base class.** Two screens are too few to know what it should hold.
- **No larger Japanese font.** Short Japanese titles are scaled up from the 48 pt bake and look slightly softer than Latin ones. A larger bake would cost tens of MB of memory.
- **Slanted text leans 8 degrees**, the one angle song select uses, where the mockup has 7 to 10.
