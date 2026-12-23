# HPA-1165 Implementation Plan: GALAXY WAVE corner icons as real All / Recent / Bookmarks tabs

- **Linear:** [HPA-1165](https://linear.app/cwchanap/issue/HPA-1165/song-select-turn-the-galaxy-wave-corner-icons-into-real-all-recent)
- **Spec:** [../specs/2026-12-23-hpa-1165-design.md](../specs/2026-12-23-hpa-1165-design.md)
- **Branch:** `jack65786656/hpa-1165-song-select-turn-the-galaxy-wave`
- **Scope:** one PR. Implementer Sonnet, reviewer Opus.

## Single-PR checklist

Write the tests of each task first. Each task ends with a Mac project build and the test classes it names. Never commit GALAXY WAVE art or crops of it as test data; tests use generated images.

### Task 1: Left click through the game API

- [ ] `IInputManager` / `InputManager`: `bool InjectMouseClick(x, y)` (false after disposal) and `InjectedMouseClick`. One queued click is delivered per `Update`. `ClearInjectedState` drops the queue and the delivered click. Update the two hand-written test implementers, `FakeInputManager` and `DelegatingInputManager`.
- [ ] `GameInputValidator.TryParseMouseClickData`, next to `TryParseMidiNoteData` and with the same `JsonValueKind.Number` guards: integer `x` and `y` inside `GameConstants.Display` width and height, and `button` absent or `left` in any case. It returns the point or an error message. `MouseMove` validation does not change.
- [ ] Use that one parser in both `ValidateGameInput` and `GameApiImplementation`, which routes `MouseClick` to `InjectMouseClick`. `MouseMove` still returns false.
- [ ] `JsonRpcGameClient.ClickAsync(x, y)`.
- [ ] MCP `game_click`: say that the coordinates are the 1280x720 game screen, the same as `game_screenshot`, and that the game accepts the left button only. Add `[Description]` attributes to `GameInteractionMcpToolHandlers.ClickAsync` and its parameters, which have none today, and update the text in `GameInteractionTools.cs`.
- [ ] Tests:
  - `InputManager`: a click is visible for exactly one update, two clicks arrive in order over two updates, a clear drops both the queued and the delivered click, and injecting after disposal returns false.
  - `GameInputValidatorTests`, with a case each in `GameApiServerTests` and `JsonRpcServerValidationTests`: missing, string, fractional and out-of-range coordinates and `button: right` are rejected; edge values and `Left` pass.
  - `GameApiImplementationInputRoutingTests`: move `MouseClick` out of the unsupported theory into a routing test.
  - `DTXMania.Automation.Tests`: the `ClickAsync` payload.

### Task 2: Active tab telemetry

- [ ] `GameTelemetrySnapshot.SongSelectTab`, filled in `SongSelectionStage.PopulateTelemetry`, and read in `GameStateSnapshot`. Add `tab=` to `GameStateSnapshot.ToString()` for failure logs.
- [ ] Extend `AutomationContractTests` with the new field, and add a stage test for each of the three tabs.

### Task 3: Corner tab control

- [ ] `TexturePath`: constants for the four tab files. `ResourceManager.SkinLocalTextures`: add them and `SongListHeaderPanel`.
- [ ] `SongSelectionUILayout.CornerTabs`: slot centres, icon centre, scales, ring offset, hit size, slide time, and the status strip colour and padding.
- [ ] `SongSelectionCornerTabs` as described in spec section 2. `TryLoad` checks the header with `ResourceExists` and loads only the four tab images.
- [ ] Tests, in a new `SongSelectionCornerTabsTests` with mocked textures:
  - Each of the five files missing in turn, and one tab image failing to load: `TryLoad` returns null and every acquired reference is released.
  - Hit areas: each slot centre, the edges, the gaps between slots, and a point on FREE STAGE.
  - Slide: starts on the active tab, is on its way at 75 ms, arrives by 150 ms, ends at the same place at 60 and 165 updates per second, and turns around from its current position.
  - A tab without a slot draws the icons and no ring. Going back to a tab with a slot puts the ring there directly.
  - `ResourceManagerLogicTests`: none of the five paths resolves from the fallback or bundled skin.

### Task 4: Stage integration

- [ ] Load and release the control with the other per-activation graphics, including the activation failure path. `LoadUIGraphics` releases an existing control before it replaces it.
- [ ] Update it every frame, and draw it after the header and footer panels unless an overlay is open.
- [ ] Add the pure helper `ShouldDrawTextTabStrip(theme, hasCornerTabs)`, false when the control is loaded. Use it for the strip and for the playback caption position.
- [ ] Move mouse sampling to the start of `HandleInput`: one click per update from the mouse or the injected click, offered to Search & Filter when it is open, otherwise to the corner tabs. Map only the real mouse through `_game.MapMouseToVirtual`; the injected click is already in 1280x720 space. Seed the previous state on activation and remove the reset in `OpenSearchFilterModal`.
- [ ] Add an optional `Func<MouseState>? mouseStateProvider` to the internal `SongSelectionStage` constructor, defaulting to `Mouse.GetState`. `SongSelectionStageTestFactory` passes a released mouse by default, so no test depends on the host's cursor.
- [ ] Tests, in the existing song select test classes:
  - A click on an inactive icon switches once and plays the cursor sound. A click on the active icon does neither.
  - No switch from a click while Search & Filter or Quick Settings is open, from the click that closes Search & Filter, or from a button already held on activation.
  - Search & Filter still receives its first click, from the mouse and from an injected click. Rewrite the two tests that assert on the `_previousMouseState` reset, `ProcessModalKeys_WhenPreviousMouseStateIsNull_ShouldStillDetectClick` and `OpenSearchFilterModal_ShouldResetPreviousMouseState`, as press, hold and release frames through the mouse provider.
  - With a window size other than 1280x720, a real click is mapped and an injected click is not.
  - `ShouldDrawTextTabStrip`: a theory over the theme key and the control. `ShowTabs=true` with the control loaded draws no text strip and uses the default caption position. Without the control, the existing strip tests pass unchanged.

### Task 5: Readable status messages

- [ ] Fold the four status blocks of `OnDraw` into one draw call, with two pure `internal` helpers: the current message (or null), and the strip rectangle (null without the control). `OnDraw` needs a graphics device, so the decisions must not live in it. Skip the strip when `_whitePixel` is null.
- [ ] With the control loaded, draw the dark strip behind the text, and switch off the list's generic "No songs found" for that frame instead of hiding the list component. Without the control, keep today's behaviour.
- [ ] Tests on the helpers: a theory over every message (Recent empty and failed, Bookmarks empty and failed, no filter match, empty library, none, overlay open), and a strip rectangle only with the control loaded.

### Task 6: E2E smoke test

- [ ] New `DTXMania.E2E/SongSelectCornerTabsSmokeTests.cs` (`Category=E2E`), following `ConfigPadEditSmokeTests`: `E2EFixtureBuilder.Build`, a seeded `MIDI.<note>` row for the floor tom, simulated MIDI, and a wait on `SongSelectTab` after every input. The test writes small generated PNGs under the five file names into the fixture skin.
  - It also writes a generated `Graphics/1_background.jpg`. Without that file `ResourceManager.ValidateSkinPath` rejects the fixture skin and the game silently uses CX Neon: the full pack would never load, and the partial pack would pass for the wrong reason.
  - In both launches, assert that the reported `SkinPath` is the fixture skin before the first click.
  1. Full pack: enter song select and expect `AllSongs`. Click Recent, Bookmarks and All Songs in turn, and expect each tab.
  2. Tab three times goes through Recent and Bookmarks back to All Songs. Floor tom three times does the same, with more than the 0.5 s double-hit window between hits.
  3. Partial pack (no `5_tab cursor.png`), second launch: click the Bookmarks slot, then press Tab, and expect `RecentPlays`. If the click had worked, Tab would have gone from Bookmarks to `AllSongs`.
- [ ] Write failure artifacts with `E2EArtifactWriter`, as the other smoke tests do.

### Task 7: Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` with no new warnings, and `dotnet build MCP/MCP.csproj`
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [ ] `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj` and `dotnet test MCP.Tests/MCP.Tests.csproj`
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`

## E2E acceptance criteria (agent-run, one platform)

The change is shared code, so one platform is enough. An agent runs every check with the `dotnet` CLI and the MCP tools `game_click`, `game_send_key`, `game_get_state`, `game_change_stage` and `game_screenshot`.

**Setup for the MCP checks.** Build a sandbox with `E2EFixtureBuilder`, seed `GameApiKey` and the API port to match the MCP server, and start the game with `DTXMANIA_APPDATA_ROOT` pointing at it. This is the HPA-1120 recipe; do not use `game_launch`. Set `SkinPath` to a scratch copy of the skin under test, and check `skinPath` in `game_get_state` before each check: a skin folder without `1_background.jpg` or `2_background.jpg` silently falls back to CX Neon. The skin store copy of GALAXY WAVE JPN (`dtx-plugins`, `dvc pull`) already contains the five HPA-1161 files, so it is the opted-in skin. The unmodified skin comes from the original GALAXY WAVE JPN zip. If the store login has expired, extract the zip twice and put the five files attached to HPA-1161 over one copy. Never change the original skin folder or NX's own copy.

Drum pads have no MCP tool. Where a check needs one, start the game with `DTXMANIA_ENABLE_SIMULATED_MIDI=1`, seed the pad's `MIDI.<note>` row, and send the note through the same JSON-RPC `sendInput` endpoint that the MCP server uses.

Evidence screenshots go in the PR description or comments, not in the repository.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Mouse, Tab and floor tom switch all three lists; a partial pack falls back | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~SongSelectCornerTabsSmokeTests" -p:EnableWindowsTargeting=true` | Test passes |
| A2 | Visual parity with the mockup | Opted-in GALAXY WAVE. `game_click` at (936, 47), (1031, 47) and (841, 47), with `game_get_state` and `game_screenshot` after each. Compare the region x 760..1280, y 0..110 with the three mockup states and the HPA-1161 preview | `songSelectTab` matches each click. Ring and icons are within 2 px of the mockup. Only the active icon is full size. No leftover baked icon, and nothing touches FREE STAGE |
| A3 | Ring slides in about 150 ms | `SongSelectionCornerTabsTests` slide cases | Tests pass |
| A4 | Status messages are readable | Opted-in skin with fresh app-data: screenshot Recent and Bookmarks while empty, All Songs with a filter that matches nothing, and All Songs with an empty song folder. The load-error texts use the same draw path and are covered by the Task 5 tests | Each text sits on the dark strip, and its contrast against the strip, measured from the screenshot, is at least 4.5:1. No second "No songs found" text. Header and icons are still drawn |
| A5 | Hidden while an overlay is open | Open Search & Filter (`Backspace`), take a screenshot, `game_click` at (1031, 47), close it with `Escape`, and read the state. Repeat for Quick Settings, opened and closed with a bass drum double hit (simulated MIDI) | No icons or ring in the overlay screenshots, and `songSelectTab` is still `AllSongs` after each |
| A6 | Missing and partial packs | Six scratch copies of the opted-in skin: one without the four tab images, and one for each of the five files removed. Screenshot All Songs and click the Recent slot | No corner tabs, no CX Neon art in their place, and `songSelectTab` stays `AllSongs` |
| A7 | Other skins unchanged | Before (`main`) and after captures of All Songs and Recent, with the same songs, on unmodified GALAXY WAVE, default NX (`DTXmaniaNX/Runtime/System`), HIGH-VOLTAGE, FUZZ-UP and CX Neon. Then switch Neon, opted-in copy, unmodified GALAXY WAVE in Config within one run, entering song select after each | Before and after match apart from animated areas. Corner tabs appear only on the opted-in copy, also after switching |
| A8 | No regression | Task 7 gates | All green, apart from failures that also happen on `main` in the same environment |

HIGH-VOLTAGE and FUZZ-UP are not in the skin store. Run A7 on a machine that has them. If a skin is not available there, report that skin as not checked instead of passed.
