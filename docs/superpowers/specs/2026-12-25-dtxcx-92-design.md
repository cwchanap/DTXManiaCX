# DTXCX-92 Design: CX Neon results screen

## Ticket

- **Plane:** [DTXCX-92 — [Results] CX Neon · Build the arcade rank and judgment summary](https://app.plane.so/cwchanap/browse/DTXCX-92/) (was [HPA-1003](https://linear.app/cwchanap/issue/HPA-1003))
- **Mockups:** `Results-S.png`, `-SS.png`, `-A.png`, `-Failed.png`, `-SaveError.png` with the painted rank badges (1920x1080, on the Plane ticket), and `Results-States.html` (on the Linear ticket, still with the old badges)
- **Builds on:** HPA-1107, the CX Neon song select ([PR #302](https://github.com/cwchanap/DTXManiaCX/pull/302), merged), and DTXCX-97, the loading screen ([PR #305](https://github.com/cwchanap/DTXManiaCX/pull/305), built, not merged yet)

## Goal

After a song, CX Neon still shows a recoloured version of the old text panel. After this change it shows the mockup: a large painted rank badge with STAGE CLEAR! or FAILED and the score on the left, and the song with five judgment rows, combo, skill, notes and timing on the right. Every other skin looks exactly as before.

## Scope

In scope, as one PR:

1. A theme key that turns the new layout on. Only the bundled CX Neon theme sets it.
2. The results screen from the mockup, in all its states: seven ranks, clear and failed, new record, saving, save error.
3. The art files for it, drawn by `skingen`, and one new font family (Tomorrow).

Non-goals:

- Any change to scoring, the rank table, record rules, saving, retry, sounds, telemetry, input or the automatic screenshot.
- Removing the classic results layout or its `Result.*` theme keys. NX skins and the fallback use them.
- The mockup's stage picker (the button at the top right), sample values and simulated timing.
- A keyboard version of the footer. The mockup has only drum pads here.
- A place to set the player's name. The screen shows the name the game has today (section 3).
- New image-model art. The rank badges are already in the repository and the rest is simple shapes and lettering.

## Design

### 1. Order of work

DTXCX-97 moves the Neon drawing helpers out of song select into `Lib/Stage/Neon/` and lets each screen name the files and fonts it needs. This screen is the third user of those helpers, so **DTXCX-97 should be merged first**. Its code is ready in PR #305, and this spec uses its names.

If this ticket is built first after all, its first commit takes over the shared parts of that PR: the helper move, the chart facts, the art and test registries that know more than one screen, and the check that a font loaded at its baked size. Without that check a missing large score font would silently become a small one. Nothing is copied in either case.

### 2. Opt-in, fallback and structure

`Result.Layout=neon` in `System/Theme.ini`; the default is `classic`. The rules are those of the other two Neon screens: read once per activation, a missing texture or font means one log line and the classic layout, no half-drawn state, and new art under new names (`8_neon_*`), because NX skins fall back to CX Neon's files.

| Unit | Responsibility |
| -- | -- |
| `ResultStage` | Unchanged owner of the result data, save, retry, sounds, input, reveal timer, screenshot and telemetry. Chooses the layout and hands data to the view |
| `ResultScreenModel` | Unchanged source of rank, clear state, record status, save state and texts. Both layouts read it |
| `NeonResultView` | Owns this screen's textures, fonts and gradient texts (title, score). Draws; decides nothing |
| `NeonResultContent` | Plain data for the view, built by one pure function from the model, the played chart and the player name |
| `ResultNeonLayout` | All geometry, in `Lib/UI/Layout/` |

View and content live in `Lib/Stage/Result/`. With the view active, the stage does not load the classic fonts, renderer and white pixel.

**Content.** `NeonResultContent.Create(model, chart, playerName)`. The model alone is not enough: it has no chart tier, and its difficulty text turns every custom name into `DTX`. The stage already has the chart, and `NeonChartFacts` of DTXCX-97 gives tier, name and level from it. The player name comes from today's `ResultScreenRenderer.ResolvePlayerName`. The average and the play speed and pitch use the existing formatters.

**Font size check.** DTXCX-97 keeps this check inside its view. This screen is the second user, so the check moves to `NeonFontSet`.

**Rules for the stage:**

- The view is made during activation and updated once at the end of it, after the reveal state exists, so the first drawn frame is complete. It gets the current save state in each update, because saving ends while the screen is open.
- The view opens its own sprite batches. The stage therefore chooses the layout before it begins its own batch, and in both cases asks for the automatic screenshot after drawing.
- `BaseStage` loads the background picture before the stage's own activation, so before there is a view. The stage therefore names no background picture when the theme asks for the Neon layout. After a fallback the classic renderer still loads that picture itself.
- Title and score textures are made outside draw and again after a device reset.
- Making them can fail even when every file loaded, in the first update or after a device reset. The stage then releases the view, logs one line and loads only the classic visuals for the same run, as the loading screen does. The save, the reveal, the sounds and the one-time screenshot carry on where they are. For this the stage's visual loading is separated from its sound loading.

### 3. What the screen shows

| Part | Source and rule |
| -- | -- |
| Header | "STAGE RESULT" and the game's name, as one picture. At the right the difficulty badge: tier colour, name and level of the played chart. The level always shows in full; a long name is narrowed or cut instead. No badge when the chart is unknown |
| Rank badge | The painted badge of the earned rank, also on a failed run. Seven files, so SS never uses the S picture |
| Rays behind it | One white picture, tinted: gold for S, blue for other clears, pink for a failed run |
| Outcome | `STAGE CLEAR!` or `FAILED`, from the run's clear flag and never from the letter. A full combo reads `FULL COMBO!` and an all-perfect run `EXCELLENT!`, in the STAGE CLEAR! style |
| Score | Large, with thousands separators and no leading zeros. Gold with the trophy on a clear, pink without it on a failed run |
| Notice below the score | One slot, see section 4 |
| Song | Jacket in its tilted frame, title in the gold brush style of song select, artist |
| Player row | Player name on the left, achievement rate on the right, play speed and pitch between them only when not at the default |
| Judgment rows | Label, bar, count and percentage for PERFECT, GREAT, GOOD, POOR and MISS |
| Facts | Max combo, skill of this run, number of notes |
| Timing strip | FAST and SLOW counts with a bar split in that proportion, and the average (`AVG +12 ms`) on a small plate at its middle. Hidden when the player hit nothing. When every hit was at exactly 0 ms, both counts are 0 and the bar is split in the middle |
| Footer | Crash pad with the back arrow; the two cymbal pads with the song list icon |

- **Percentages** have one decimal, as in the mockup, and are shares of all notes in the chart. This is the rule of today's screen and of the achievement rate. The Failed mockup uses only the notes that were judged (54.3% for 355 perfects, where the game gives 29.9%). The game's rule wins, so the rows of a failed run add up to less than 100%.
- **The average timing** is not in the mockup. It stays because it is the number a player needs to set Input Adjust, and today's screen shows it.
- **Player name.** The theme may set `Result.PlayerName`. CX Neon does not, so this is `GUEST`, as on the current results screen.
- **Long texts** use the existing rule: narrow to 60%, then an ellipsis. Everything stays on one line, so nothing can push the rows or cover the badge.
- **Japanese and other missing glyphs** use the existing whole-string fallback to BIZ UDPGothic, then NotoSerifJP.
- **Jacket.** The song's picture, then the default one, as today. It is loaded as an optional texture, which reports a failed load instead of handing out a white square, so a real 1x1 picture still shows. The default is not tried twice. If neither loads, the frame holds the plain placeholder colour.

### 4. Record and save status

Clear state, rank, record and save state are four separate facts. The slot below the score shows the first that applies:

| Save state | Slot |
| -- | -- |
| Saving | `Saving score…` as small plain text. The screen cannot be left at this moment, so the player should see why |
| Failed | The red `Score could not be saved` banner of the mockup, and below it today's hint on retrying or leaving. No NEW RECORD |
| Saved, and the model reports a new record | The gold `NEW RECORD` banner |
| Anything else: no record, a failed run, autoplay | Empty |

So NEW RECORD appears only once the score is really stored, and also after a retry that works. Today's screen shows it before saving ends. The new-record sound does not change: it still plays at the end of the entrance, also when the save is still running or has failed. The error's technical text stays in telemetry, as now, and is not drawn.

### 5. Entrance

The existing 1.15 second reveal drives it: first the badge with its rays, then the outcome, score and right side. A key or pad skips it, as today. The rays turn slowly by elapsed time; nothing else moves, and the numbers do not count up.

### 6. Art and fonts

New files, drawn by a new `skingen` module and registered in `manifest.json` and `TexturePath`:

| File (`8_neon_` + name) | Use |
| -- | -- |
| `header.png`, `footer.png` | strips at the top and bottom, with the lettering and the empty pad caps |
| `rank_ss.png` to `rank_e.png` | the seven painted badges at the size of this screen, about 207x243 px, made from the originals in `tools/skingen/source/neon_ranks/`. The SS original is wider than tall and the others are taller than wide, so each is fitted into the rectangle without stretching |
| `rays.png` | sunburst and glow, white, tinted when drawn |
| `clear.png`, `full_combo.png`, `excellent.png`, `failed.png` | the outcome lettering with its outline and glow |
| `new_record.png`, `save_error.png` | the two banners, with their text |
| `jacket_frame.png` | the small tilted frame |
| `row.png` | one judgment row, tinted per judgment |
| `bar_glow.png` | the soft glow around the coloured part of a judgment bar, white, tinted, drawn in three slices so that any length keeps its ends. A bar of 0 px has no glow. On a very short bar each end is cut to at most half of the glow's width, so the middle never gets a negative width; the bar itself keeps its true length |
| `facts.png` | the panel behind combo, skill and notes |

The sky, title swoosh, icons and pad pictures are existing files. The difficulty badge is the chip of DTXCX-97. The bars themselves are flat colours in the mockup, without gradient or rounded corners. The shared `NeonCanvas` can write slanted text but not fill a slanted bar, so it gets one small new method, `SlantedFill`, with the same 8 degree lean. No existing file in `System/Graphics/` changes, including the old `8_rank*` and `8_arcade*` files.

Fonts: **Tomorrow** (Google Fonts, OFL) is new, with its license. It is used for numbers only: one large size for the score and small sizes for counts, percentages and facts. All sizes hold the same small set of digits and signs, because a test requires that the sizes of one family match. All other text uses fonts and sizes that are already in the game. Outcome and banner texts never change, so they are pictures and need no large font.

## Affected files

- `DTXMania.Game/Lib/Stage/ResultStage.cs`, new files in `Lib/Stage/Result/`
- `DTXMania.Game/Lib/Stage/Neon/`: `NeonCanvas.SlantedFill`, the font size check in `NeonFontSet`
- `DTXMania.Game/Lib/UI/Layout/`: new `ResultNeonLayout`
- `DTXMania.Game/Lib/Resources/`: `TexturePath`, `ManagedFont`; Tomorrow font file, license and `.spritefont` files, `Content.mgcb`
- `System/Theme.ini`, `System/Graphics/8_neon_*`, `System/README.md`, `tools/README.md`
- `tools/skingen/`: a results module, `generate_source.py`, `skingen.py`, `manifest.json`
- `DTXMania.Test/`, `DTXMania.E2E/NeonSongSelectSmokeTests.cs`

## Trade-offs

- **A second view beside the classic renderer**, not more switches in it. The classic renderer already serves two NX styles in 1,600 lines, and the Neon screen shares no position with them. The shared part is the model.
- **Fixed lettering as pictures.** Changing a word means running `skingen` again. In return there are no large fonts to load and no extra gradient code.
- **The automatic screenshot** is still taken when the entrance ends. If saving takes longer than that, the picture shows `Saving score…` in place of the banner. Saving normally takes a fraction of the 1.15 seconds, so the screenshot rule stays as it is.
- **No shared base class for Neon screens.** The helpers are shared; the three screens have little else in common.
