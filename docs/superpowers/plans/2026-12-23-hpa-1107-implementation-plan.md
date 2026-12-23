# HPA-1107 Implementation Plan: CX Neon horizontal drums-only song browser

- **Linear:** [HPA-1107](https://linear.app/cwchanap/issue/HPA-1107/song-select-cx-neon-implement-the-horizontal-drums-only-song-browser)
- **Spec:** [../specs/2026-12-23-hpa-1107-design.md](../specs/2026-12-23-hpa-1107-design.md)
- **Branch:** `claude/project-thread-sytu0z`, stacked on `claude/project-thread-doqyr4`
- **Scope:** one PR. Implementer Sonnet, reviewer Opus.
- **Prerequisite:** HPA-1165's code ([PR #301](https://github.com/cwchanap/DTXManiaCX/pull/301)). This branch is stacked on that PR, which merges first. It brings left clicks in the game API, `SongSelectTab` telemetry, one mouse sample per update in song select, the tab slide and the status message helper.

## Single-PR checklist

Write the tests of each task first. The unit suite has no graphics device, so every drawing decision (position, colour, text, visibility) goes into a pure `internal` function, and the draw code only executes it. Each task ends with a Mac project build and the test classes it touches.

### Task 0: Before captures

- [ ] Capture the NX reference screenshots for A3 from commit `77a83299` before changing any code. Also capture the commit this branch starts from, so that a difference that was already on `main` is not blamed on this PR.

### Task 1: Fonts

- [ ] Add Permanent Marker, Kanit Medium/Bold/Black, a static Oxanium ExtraBold and Saira Condensed Bold to `DTXMania.Game/Content`, with their license texts. Permanent Marker is Apache 2.0, the others OFL. Link the licenses in both game projects.
- [ ] One `.spritefont` per role and size, with character ranges limited to what the face covers, and `Content.mgcb` entries. Sizes of 14 pt and below use `TextureFormat=Color`.
- [ ] Register the families in `ManagedFont` (`TryResolveShippedFontFamily`, `GetFamilyAssets`).
- [ ] `NeonText`, stateless: whole-string fallback to BIZ UDPGothic scaled to the role's size, fit rule on top of `TextHelper.TruncateToWidth`, and the position correction for the slant.
- [ ] Tests: extend `ManagedFontAssetMappingTests`; fallback for Japanese, mixed and symbol titles, at the role's height for sizes between the baked ones; fit at, below and beyond the limit; a corrected position lands on its target at the top, middle and bottom of the screen; a missing font asset falls back instead of throwing.

### Task 2: Skin art and opt-in

- [ ] Extend `generate_source.py` with the `5_neon_*` files from spec section 7. Take shapes and colours from the mockup's CSS, and the background from its canvas code. Use the font files from Task 1 for the wordmark. Commit the seven originals from the ticket's `rank-badges-256.zip` as input and scale them to the 96x96 box.
- [ ] Register them in `manifest.json` with sizes and copy recipes, and in `TexturePath` and `GetAllTexturePaths`. Change no existing file in `System/Graphics/`.
- [ ] `System/Theme.ini`: add `SongSelect.Layout=neon` and keep every existing key. Quick Settings and the `classic` fallback use them, and `NxScreenParityTests.CxNeonTheme_ShouldPinItsSongSelectLayout` stays green unchanged. Add the new key to `CxNeonPackTests`, and the new files to the art table in `System/README.md`.
- [ ] Tests: the pack tests and `skingen` tests; the layout resolver returns `classic` for an empty theme, an unknown value and a theme without the key.

### Task 3: Content and layout, without drawing

- [ ] `SongListDisplay.TryResolveSlidingBar`: optional `visibleItems` and `centerIndex` parameters with today's values as defaults. Its existing callers and tests do not change.
- [ ] `NeonSongSelectContent` as in spec section 3, for song, folder, Back, Random and no selection. Reuse the helpers named there.
- [ ] `SongSelectionNeonLayout`: geometry constants and the functions for rows, cards by count, graph bars, scrollbar, tab slots and click targets. Measure the constants from `Song-Select-rank-badges.html` at 1280x720.
- [ ] Tests:
  - A SET.def with six drum charts, listed out of level order: five cards, and cycling the difficulty visits exactly those five.
  - Songs with one, three, four and five charts, with a gap in the tiers, and with drums, guitar and bass charts together: only drum cards, and the selected card is the chart that starts.
  - Played, failed-only and unplayed scores, at default and changed play speed.
  - Each of the seven ranks gives its own badge file, SS not the S one, and a score without a rank to show gives the ring.
  - Graph: zero, small and above-300 counts, and the ride lane in mint.
  - Rows for 1, 6, 7, 8, 12, 13 and 100 songs, at rest and halfway between rows: the selection is on the fourth row, no song repeats at rest, lists under seven songs fade at their ends, and lists of seven or more do not.
  - Cards, rows and click targets stay inside the screen and do not overlap.

### Task 4: The view

- [ ] `NeonSongSelectView`: load every texture with `LoadOptionalTexture` and check the size of the two shared sheets, or return null and release what was loaded; draw header, left side, list and footer; release on deactivation. It holds the font role table and the gradient text textures, which are built in update and rebuilt after a device reset.
- [ ] `SongListDisplay` and `PreviewImagePanel`: the other small internal additions from spec section 2. Their defaults keep today's behaviour, and the existing tests pass unchanged.
- [ ] Tab highlight, using the slide from HPA-1165's `SongSelectionCornerTabs`, which moves into a small shared type with its tests. Then the pad and keyboard footers, icon captions, and the drum guide.
- [ ] Tests: one missing texture, new or shared, gives null and leaves no reference behind, also when the resource manager offers its white fallback texture. Separately, `ui_icons.png` and `7_pads.png` that load with a wrong size do the same.

### Task 5: Stage integration

- [ ] `InitializeUI`: put the NX components into one container, create the view when the theme asks for it, and hide the container and the main panel's dark wash only when the view was created. Search & Filter and Quick Settings stay above both.
- [ ] `OnDraw`: with the view active, skip the NX background, header and footer panels, status texts and tab strip. The view gets its empty or error message from HPA-1165's helper.
- [ ] Pass content to the view where the status panel is updated today: list at rest, difficulty change in both directions, play speed change, bookmark change and library refresh.
- [ ] Clicks go to the open overlay first, otherwise to the view's targets. Add `F2`, `H` and `?` (`Keys.OemQuestion`, with or without Shift) next to the existing raw-key checks.
- [ ] Drum guide: add it to `IsOverlayOpen`, and close it at the top of both `OnPadLaneHit` and `HandleInput`, as in spec section 5. The pad path clears the pending commands and resets `_lastDoubleHitPadLane`; the key and click path clears the pending commands and key repeats.
- [ ] Keep `_tabIcons`, its drawing branch and its tests for the classic layout. Only its sheet size check moves into the function it shares with the view.
- [ ] Tests:
  - Classic layout: the existing song select tests pass unchanged, apart from the assertion in `SongSelectionStageLogicTests` that the main panel has nine children in a fixed order. That one now expects the container and the two popups.
  - CX Neon theme with a missing `5_neon_*` file and a valid icon sheet: the classic layout with its icon strip, and no Neon click targets. With a wrong-size icon sheet: the classic layout with its text strip, and no Neon click targets.
  - A click on an inactive tab switches once and plays the cursor sound; a click on the active tab does neither; no click reaches a tab under an overlay.
  - The input that closes the guide does nothing else. Checked for each of the ten pads, Enter, Escape, Tab, Backspace, `B`, `F2`, `H`, `?` and a click on a tab. A hi-hat, bass drum or floor tom hit that closes the guide does not count towards a double hit.
  - The new keys do nothing in the classic layout and while typing in Search & Filter.
  - The hint choice survives leaving and re-entering song select.

### Task 6: E2E smoke test

- [ ] New `DTXMania.E2E/NeonSongSelectSmokeTests.cs` (`Category=E2E`), following `ConfigPadEditSmokeTests`: fixture library with a folder and a song with several drum charts, each with a different number of drum notes, all lanes on AutoPlay, seeded pad notes, simulated MIDI. Both launches start on All Songs, assert the reported `SkinPath`, and click the Recent icon's position first.
  1. CX Neon: the click changes `SongSelectTab` to Recent. Click the other tabs. Cycle the tabs with Tab and with single floor-tom hits more than 0.5 s apart. Change the difficulty with a hi-hat double hit. Open the drum guide with `OemQuestion`, close it with a ride hit, and expect to be still in song select. Move with the toms. Start the song with one ride hit, and expect Loading with the title and difficulty that telemetry showed in song select. Then wait for Result and expect `TotalNotes` to be the selected chart's own count. Title and difficulty alone only repeat the request, so they cannot show that the wrong file was played.
  2. A generated skin without a `Theme.ini`: the same click changes nothing. Then press Tab and expect Recent, which shows that the click was ignored and not just late. The skin needs a generated `Graphics/1_background.jpg`. Without that file the game silently uses CX Neon.
- [ ] Move the 77% score seeding from `GameplayRankSmokeTests` into a helper that takes the chart, rate, clear flag and play speed, for A1 and A7.
- [ ] Between two taps of the same key, wait for the new state and then for two screenshots, so that the release is processed first. Write failure artifacts with `E2EArtifactWriter`.

### Task 7: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` and `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`
- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` and `python3 tools/skingen/skingen.py validate`

## E2E acceptance criteria (agent-run, one platform)

The change is shared code, so one platform is enough. An agent runs every check with the `dotnet` CLI and the MCP tools `game_click`, `game_send_key`, `game_get_state`, `game_change_stage` and `game_screenshot`.

**Setup.** Build a sandbox with `E2EFixtureBuilder`, seed the API key and port to match the MCP server, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at it. Do not use `game_launch`. Check `skinPath` in `game_get_state` and the layout in a screenshot before each check. Pads have no MCP tool: start with `DTXMANIA_ENABLE_SIMULATED_MIDI=1`, seed the `MIDI.<note>` rows, and send notes through the same JSON-RPC `sendInput` endpoint. Key names are MonoGame names, so Backspace is `Back`.

**Score library.** One song with a cleared 77% run at the default speed, one with only a failed run at the default speed but a clear at 0.75x, and one never played. Two more songs carry cleared runs at 96, 85, 65, 55, 47 and 30%, one per chart, so that together with the 77% run every rank appears. Start the game once so that it scans the songs, close it, seed the scores with the Task 6 helper, and start it again.

**Parity library.** For the mockup comparison, generate nine songs with the mockup's titles, artists, BPM, levels, bookmarks and note counts. Seed Solar Veil's scores in the disposable database, and use plain generated jackets. Jacket pictures are left out of the comparison.

Evidence goes into the PR description or comments, not into the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Browse, filter, change difficulty and start with keys and pads | `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~NeonSongSelectSmokeTests" -p:EnableWindowsTargeting=true` with `DTXMANIA_E2E_GAME_PROJECT` set to the Mac project. Then over MCP on CX Neon with the score library: set the played filter to Cleared, step through the list, and clear the filter; go into a folder and back; send each pad action (toms, left crash, crash, ride, and double hits of hi-hat, floor tom and bass drum) and one Enter | Test passes. Every action has the result the footer hint promises, read from telemetry or a screenshot. Cleared shows the 77% song and the two songs with the other ranks, but not the failed-only or the unplayed one. Clearing the filter brings all five back. One Enter, crash or ride hit reaches Loading. Two hits more than 500 ms apart do not count as a double hit |
| A2 | Visual parity with the mockup | Parity library, Solar Veil on Extreme. `game_screenshot`, compared with the ticket's rank-badge picture scaled to 1280x720, side by side and as an overlay. Repeat for the keyboard footer, captions and drum guide against the HTML in the same state | Every panel, row, card, icon and text block is within 3 px of the mockup's position and size. Same colours per tier and lane, with a mint ride. No clipped text, stretched art or overlap |
| A3 | NX skins unchanged | In one run each on the `77a83299` build and the PR build, with the same library: GALAXY WAVE JPN, CX Neon, GALAXY WAVE JPN, switched in Config. Use the original GALAXY WAVE JPN zip, not the skin store copy, which has the HPA-1161 tab files. Capture All Songs, Recent, a changed difficulty and a folder on each NX visit. Do the same with the default NX skin (`DTXmaniaNX/Runtime/System`) | Both NX visits match the old build in panels, list, difficulty selector, tab labels, graph colours and hints, apart from animated areas and differences that `main` already had before this branch, which the PR lists. The selected difficulty is the one that starts. The Neon layout and the mint ride appear on CX Neon only |
| A4 | A skin with missing art gets no Neon layout | An NX skin copy with several `5_*` files removed, on the starting commit and on the PR build | Identical captures, and no `5_neon_*` art |
| A5 | Tabs: click, keyboard, pads, motion and sound | `game_click` on each icon, then Tab and floor tom through all three. Capture each active state. Make a short recording with game audio, using the OBS setup from `docs/video-recorder/`, and extract frames and audio with ffmpeg | `songSelectTab` follows every input. The highlight sits on the icon that was clicked. It is at rest within 150 ms plus at most two recorded frames. One cursor sound per switch, none for a click on the active icon |
| A6 | Overlays hide the tabs | Open Search & Filter, Quick Settings and the drum guide in turn. Confirm each in a screenshot, then click a tab position. Close Search & Filter and Quick Settings again. The click closes the guide, so open it again and close it with a ride hit | Tabs and hint switch are not visible, and the tab does not change. Closing does nothing else, and the ride hit does not start the song |
| A7 | All states are legible | Screenshots of: every rank of the score library; folder, Back and Random rows selected; songs with one and five charts; an unplayed song; an ADVANCED card selected; changed play speed; empty Recent, empty Bookmarks, no filter match and an empty library | BPM, duration, item count, card names and messages are readable. Each chart shows the painted badge of its rank (SS, S, A, B, C, D, E), sharp and not stretched, and the unplayed song shows the empty ring. The 77% song shows rank A, 77.00% on its card and one clear. No leftover values from the previous song. For the empty library, run a copy of the build without `BundledSongs` |
| A8 | Japanese, mixed and long names | Generated songs with Japanese, mixed Japanese and Latin, `♪ ☆ α` and 80-character titles and artists, plus a long folder name. Capture each as a normal and as a selected row | No `*` or empty boxes, no clipping and no overlap. Each string is in one face |
| A9 | No regression | Task 7 gates | All green, apart from failures that also happen on `main` in the same environment |

If a skin or recorder is not available on the machine, report that row as not checked instead of passed.
