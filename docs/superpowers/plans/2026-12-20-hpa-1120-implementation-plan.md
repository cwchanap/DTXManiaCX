# HPA-1120 Implementation Plan: Config menu — change values with tom pads, apply screen mode on exit

- **Linear:** [HPA-1120](https://linear.app/cwchanap/issue/HPA-1120/config-menu-change-values-with-tom-pads-apply-screen-mode-on-exit)
- **Spec:** [../specs/2026-12-20-hpa-1120-design.md](../specs/2026-12-20-hpa-1120-design.md)
- **Branch:** `jack65786656/hpa-1120-config-menu-change-values-with-tom`
- **Scope:** one PR. Implementer Sonnet, reviewer Opus, as the ticket says.

## Single-PR checklist

Use TDD for each task: write the tests first, watch them fail, then change the code. Each task ends with `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` and the test classes it names (`dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~<Class>"`).

No change to `ConfigItems.cs`, `NavigationConfigItem.cs`, `DrumPadSystemKeys.cs` or `GraphicsManager.cs`.

### Task 1 — Value edit mode input (`ConfigStage`)

- [ ] `ConfigStage.cs`: add `private bool _editingValue;` and `private static bool IsEditableValue(IConfigItem item) => item is IntegerConfigItem or DropdownConfigItem;`.
- [ ] Clear `_editingValue` at the three places that set `_focusOnMenu = true`: `OnActivate`, `SetupConfigItems`, and the Back branch of `HandleItemInput`.
- [ ] `HandleItemInput`: after resolving `category`, and **before** the Back and MoveUp/MoveDown handling, add the editing branch. It always `return`s:
  - When `_editingValue` is true:
    - Activate or Back → `_editingValue = false`.
    - MoveUp → `category.SelectedItem.NextValue()`. `ConfigStage` has no `SelectedItem` of its own; it lives on `ConfigCategory`.
    - MoveDown → `PreviousValue()`.
    - MoveLeft → `PreviousValue()`.
    - MoveRight → `NextValue()`.
  - If the selected item is null or not `IsEditableValue`, clear the flag. This is a defensive guard.
- [ ] In the existing Activate path, for value items: `if (IsEditableValue(item)) _editingValue = true; else item.ToggleValue();`. Toggle items still flip. The Navigation branch above does not change.
- [ ] Tests in `DTXMania.Test/Config/ConfigStageLogicTests.cs`. Use the existing `CreateStageWithConfig`, `InitializeStageMenu`, `SelectItemForEditing`, `SetKeyboardStates` and `InvokePrivateMethod(stage, "HandleInput")`. Each new test asserts `_editingValue` through `ReflectionHelpers.GetPrivateField<bool>`.
  - `EnterOnInputAdjust_ShouldStartEditingWithoutChangingValue`
  - `EditingInputAdjust_UpThenDown_ShouldRaiseAndLowerByOneStep`: 0 → Up → 1 → Down, Down → -1.
  - `EditingInputAdjust_AtMinOrMax_ShouldClampNotWrap`: theory with -99 + Down → -99 and 99 + Up → 99.
  - `EditingValue_UpDown_ShouldNotMoveSelection`
  - `EditingValue_Enter_ShouldEndEditingAndKeepItemFocus`
  - `EditingValue_Escape_ShouldEndEditingAndStayInItemList`: `_focusOnMenu` stays false, and the selection does not change.
  - `NotEditing_Escape_ShouldReturnFocusToMenu`: as today. The existing `MenuActivateOnExitCategory_ShouldFlushAndTransitionToTitle` already covers Esc on the menu.
  - `EnterOnDropdown_ShouldStartEditingAndUpShouldSelectNextEntry`: Damage Level Low → Enter → Up → Normal.
  - `EnterOnToggle_ShouldFlipWithoutEditing`: extend `ActivatePressedOnToggleItem_ShouldMutateConfigViaSetter` with `Assert.False(editing)`.
  - `OnActivate_ShouldClearEditingState`
- [ ] Existing tests that press **Enter** on a Dropdown item and expect `NextValue` now enter edit mode instead:
  - The `Keys.Enter` rows of `LaneDisplayItem_WhenAdjusted_ShouldDispatchLabelToEnumSetter` (4 rows).
  - The `Keys.Enter` rows of `NoteDisplayItem_WhenAdjusted_ShouldDispatchLabelToEnumSetter` (2 rows).

  Move those rows to a new theory that presses Enter (assert editing and an unchanged value), then Up (assert the expected next value), then Enter (assert editing is off). The Left/Right rows do not change. Then run the whole `ConfigStageLogicTests` class to catch any other Enter-on-Integer/Dropdown case.

### Task 2 — Edit-state drawing and footer

- [ ] `DTXMania.Game/Lib/UI/Layout/ConfigUILayout.cs`:
  - `public const string EditInstructionsText = "UP/DOWN or HT/LT change value   ENTER/CY or ESC/LC done";`
  - Constants: `ValueEditPadX = 8`, `ValueEditPadY = 6`, `ValueEditBorder = 2`, `ValueEditArrowHeight = 8`, `ValueEditArrowGap = 2`. There is no half-width constant: the triangle base is `2 * ValueEditArrowHeight - 1`.
    - Why 8: the value text has exactly an 8 px gutter on each side. Name text ends at x = 597, the value budget is 605–817, and `ItemCursorRect.Right` is 825. A 12 px pad would paint over long names and run 4 px past the cursor.
  - `public static Rectangle ValueEditBoxRect(Vector2 valuePos, Vector2 textSize)`: the text bounds grown by the pads, with the width capped at `ItemValueMaxWidth + 2 * ValueEditPadX`.
  - `UpArrowRect(Rectangle box)` and `DownArrowRect(Rectangle box)`: the triangle bounding boxes, centred, `ValueEditArrowGap` above and below the box.
  - `ArrowRowRects(Rectangle box, bool up)`: the 1 px rows of one triangle (row `i` is `2*i+1` wide, centred, apex away from the box). This is the only triangle formula: the drawing and the tests both use it.
- [ ] `ConfigStage.cs`:
  - In `DrawItemList`'s text pass, for the selected row while `_editingValue`, before its value text:
    - Draw a dark fill `(8, 10, 22, 230)` at `ValueEditBoxRect`.
    - Draw the frame from the existing `ChamferedBox.BorderRects(box, ConfigUILayout.ValueEditBorder)`, each rect through `DrawFilledRectangle` in `SelectedNameText`.
    - Draw every rect from `ArrowRowRects(box, up: true)` and `ArrowRowRects(box, up: false)` through `DrawFilledRectangle` in `SelectedNameText`.
    - Draw the value text in `SelectedNameText` instead of `ResolveValueColor`.
    - Measure the text with the same `valueFont` and truncated `displayValue` that are drawn.
  - In `DrawHeaderFooter`, pick `var hint = _editingValue ? ConfigUILayout.EditInstructionsText : ConfigUILayout.InstructionsText;` and use `hint` in place of the three `InstructionsText` references.
- [ ] Tests:
  - `DTXMania.Test/UI/ConfigUILayoutTests.cs`:
    - `ValueEditBoxRect_ShouldPadTextAndCapWidth`
    - `ValueEditBox_AndArrows_AtFocusRow_ShouldStayInsideCursorAndClearOfNameColumn`:
      - Uses the widest value (`ItemValueMaxWidth`) and the real NotoSerifJP line height (27 px).
      - Asserts `box.Left >= ItemListX + ItemNameOffsetX + ItemNameMaxWidth`.
      - Asserts `ItemCursorRect.Contains(...)` for the box and both arrow rects.
      - Also asserts containment in `ItemListClipRect`.
    - `ArrowRowRects_ShouldFillExactlyTheArrowBounds`: the union of the rows equals `UpArrowRect`/`DownArrowRect`, and the base row width is `2 * ValueEditArrowHeight - 1`.
    - `EditInstructionsText_ShouldFitFooter_WithRealFonts`: loads `LoadRealSpriteFont("NotoSerifJP")` and `LoadRealSpriteFont("ShareTechMono-14")`. For each, `ResolveInstructionsDrawPosition(font, EditInstructionsText)` is non-null and the measured text ends inside `FooterRect`. The existing `InstructionsPosition_ShouldKeepDescendersInsideTheFrame` only pins the position constant, so it does not cover this.
  - `ConfigStageLogicTests` with the existing `RenderSpyConfigStage`, which records `RectangleDrawCalls`:
    - `DrawItemList_WhileEditing_ShouldDrawEditFrameAndArrowsInHighlightColour`: the `SelectedNameText` rects are exactly the four `BorderRects` plus both `ArrowRowRects` sets.
    - `DrawItemList_WhenNotEditing_ShouldNotDrawEditFrame`: no `SelectedNameText` rectangles.
    - `DrawHeaderFooter_ShouldSwitchHintWhileEditing`: follow the mocked-`IFont` pattern of `DrawHeaderFooter_WhenThemedInstructionsFontCannotFitFooter_…`. `DrawString` receives `EditInstructionsText` while editing and `InstructionsText` otherwise.

### Task 3 — Apply screen settings when leaving Config

- [ ] `ConfigStage.cs`: add `ApplyScreenSettings()` exactly as in the spec (§3): clone `_game.GraphicsManager.Settings`, overwrite Width, Height, IsFullscreen and VSync from `_configManager.Config`, call `ApplySettings`, and log a warning on `false`. Return early when `GraphicsManager` is null. In `ExitToTitle`, call it after `FlushPendingSaveSafely()` and before `ChangeStage`.
- [ ] Tests in `ConfigStageLogicTests`, with a `Mock<IGraphicsManager>` on the test game whose `Settings` is `{1280x720, windowed, VSync=false}`:
  - `ExitToTitle_WithFullscreenOn_ShouldApplyFullscreenKeepingOtherSettings`: `ApplySettings` is called once with `IsFullscreen=true`, 1280x720 and VSync=false.
  - `ExitToTitle_WithChangedResolutionAndVSync_ShouldApplyBothInOneCall`
  - `ExitToTitle_WhenApplyFails_ShouldStillTransitionToTitle`: the mock returns false, and the stage still changes to Title.
  - `ExitToTitle_WithoutGraphicsManager_ShouldNotThrow`
  - `OpeningDrumKeyMapping_ShouldNotApplyScreenSettings`: activating the DrumConfig navigation item never calls `ApplySettings`.

### Task 4 — Automation telemetry

- [ ] `DTXMania.Game/Lib/GameTelemetrySnapshot.cs`: add `string? ConfigSelectedItem`, `string? ConfigSelectedValue`, `bool? ConfigValueEditing`, `int? DisplayWidth`, `int? DisplayHeight`, `bool? DisplayFullscreen` and `bool? DisplayVSync`.
- [ ] `ConfigStage : IStageTelemetryProvider`:
  - Add a private helper, `TryGetSelectedItemForTelemetry()`. It copies `_categories`, `_currentCategoryIndex` and `_focusOnMenu` into locals, returns null on menu focus or an out-of-range index, and otherwise returns `category.SelectedItem`. `PopulateTelemetry` runs on the HTTP thread, so it must never throw on a half-built stage.
  - `PopulateTelemetry` sets:
    - `ConfigSelectedItem = item?.Name`
    - `ConfigSelectedValue = item == null ? null : GetItemValueText(item)`
    - `ConfigValueEditing = _editingValue`
- [ ] `GameApiImplementation.BuildTelemetrySnapshot`: next to the `SkinPath` assignment (after the provider runs), read `var display = _game.GraphicsManager?.Settings;` **once**, then set the four `Display*` fields from `display`. Each `Settings` read clones, so separate reads could disagree across an `ApplySettings` call. Leave the fields null when there is no graphics manager.
- [ ] `DTXMania.Automation/Telemetry/GameStateSnapshot.cs`: add getters `ConfigSelectedItem`, `ConfigSelectedValue`, `ConfigValueEditing`, `DisplayWidth`, `DisplayHeight`, `DisplayFullscreen` and `DisplayVSync`, using the existing `GetTelemetryString/Bool/Int` helpers with camelCase keys.
- [ ] Tests:
  - `ConfigStageLogicTests.PopulateTelemetry_ShouldReportSelectedItemValueAndEditingState`:
    - Menu focus gives null, null and false.
    - Item focus on Input Adjust gives "Input Adjust", "0 ms" and false.
    - After Enter it gives "Input Adjust", "0 ms" and true.
    - After Up it gives "+1 ms".
  - `ConfigStageLogicTests.PopulateTelemetry_BeforeSetup_ShouldReportNullsWithoutThrowing`
  - `DTXMania.Test/GameApi/GameApiImplementationTests`: `GetGameState_ShouldReportLiveDisplaySettings`. With a mocked `GraphicsManager.Settings` that differs from config, telemetry reports the graphics values, and `Settings` is read once (`Verify(..., Times.Once)`).
  - `DTXMania.Automation.Tests/Telemetry/GameStateSnapshotTests`: the getters parse the new keys and return null when a key is missing.
  - `DTXMania.E2E/AutomationContractTests.GameTelemetrySnapshot_CamelCaseRoundTrip_ShouldExposeAllConsumedFields`: add all seven new fields to the producer-to-consumer round trip.

### Task 5 — E2E pad smoke (`DTXMania.E2E/ConfigPadEditSmokeTests.cs`)

Follow `MidiGameplaySmokeTests` (simulated MIDI) and `DrumMappingStageSmokeTests` (Config navigation). Use `[Trait("Category", "E2E")]`.

- [ ] Fixture: launch with `E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true)`. Before launch, seed MIDI rows with `E2EConfigPersistence.SeedRows`: `MIDI.48`→HT (4), `MIDI.45`→LT (6), `MIDI.49`→CY (8), `MIDI.57`→LC (0). The fixture already seeds `InputAdjustMs=0`, `VSyncWait=False` and `FullScreen=False`.
- [ ] Test `PadsOnly_ShouldEditInputAdjustBothWaysAndApplyVSyncOnLeave`. Every pad hit is `client.SendMidiNoteAsync(note, 100, …)`, then an `Eventually.UntilAsync` on a telemetry value that **that hit** changes. Never send the next hit before that wait passes.
  - Injected pad commands are a per-frame `HashSet`, so two hits processed in one frame collapse into one (or drop LT after HT) on a slow runner.
  - That is why value steps wait on `ConfigSelectedValue`, which changes on every step; the selection and editing flags do not.
  - No step depends on song time, and there are no blind delays.
  1. Wait for Title with `E2EStageHelpers.WaitForSettledStageAsync`. Call `ChangeStageAsync("Config")` (a DTXMania fade), then `WaitForSettledStageAsync(client, "Config", …)`.
  2. CY → `ConfigSelectedItem == "Screen Resolution"` (the item list gets focus on its first item).
  3. LT once per wait until `ConfigSelectedItem == "Input Adjust"`, at most 20 hits. Each hit waits for the selected item to change.
  4. CY → `ConfigValueEditing == true` and `ConfigSelectedValue == "0 ms"`.
  5. HT → `"+1 ms"`; HT → `"+2 ms"`; HT → `"+3 ms"`; LT → `"+2 ms"`. Wait on `ConfigSelectedValue` after each hit.
  6. CY → `ConfigValueEditing == false`, the selection is still "Input Adjust" and the value is still `"+2 ms"`.
  7. CY → editing, then LC → `ConfigValueEditing == false` and `ConfigSelectedItem == "Input Adjust"`. The stage is still Config: LC while editing stays in the list.
  8. HT → `ConfigSelectedItem == "VSync Wait"`. CY → `ConfigSelectedValue == "ON"`, and `ConfigValueEditing` stays false.
  9. LC → `ConfigSelectedItem == null` (menu focus). LC → `WaitForSettledStageAsync(client, "Title", …)`. `ExitToTitle` uses a 0.3 s crossfade.
  10. `Eventually` until `DisplayVSync == true`. This is the live window, applied on leaving.
  11. Dispose the game. `E2EConfigPersistence.LoadRows`: `InputAdjustMs == "2"` and `VSyncWait == "True"`.
- [ ] On failure, write artifacts with `E2EArtifactWriter` (final state JSON and a screenshot), as the other smoke tests do.
- [ ] CI runs this test on Windows only through the existing `Category=E2E` job. Fullscreen and resolution are not toggled on CI runners: the runner's desktop size makes window-geometry asserts unreliable. The MCP checks below cover them on macOS.

### Task 6 — Final gates

- [ ] `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` (0 errors, no new warnings)
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- [ ] `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`
- [ ] `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`

## E2E acceptance criteria (agent-run, macOS)

Platform: macOS only. The change is shared Config/graphics logic with no platform-specific code. Windows CI also runs the E2E test from Task 5.

All checks are automated. An agent runs them with the `dotnet` CLI and the `dtxmania` MCP tools (`game_launch`, `game_change_stage`, `game_send_key`, `game_get_state`, `game_screenshot`). Use a sandboxed app-data root (`DTXMANIA_APPDATA_ROOT`), so the player's real config.db is never changed.

| # | Ticket AC | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Pads only: raise with HT, lower with LT, end with CY, saved value right. LC while editing stays in the list. | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~ConfigPadEditSmokeTests" -p:EnableWindowsTargeting=true` (the E2E project targets `net10.0-windows7.0`) | Test passes (steps 1–11 of Task 5) |
| A2 | Keyboard Enter/Up/Down/Esc same as CY/HT/LT/LC; Left/Right still work | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ConfigStageLogicTests"` | All Task 1 tests pass, plus the existing Left/Right tests |
| A3 | Keyboard path in the live game | MCP: `game_change_stage Config`. `game_send_key Enter` (menu to items). `Down` until `game_get_state` telemetry `configSelectedItem == "Input Adjust"`. `Enter` → `configValueEditing == true`. `Down` ×12, checking `game_get_state` after each key until `configSelectedValue` reads `-1 ms` … `-12 ms`. `Enter` → `configValueEditing == false`. | Telemetry matches at each step |
| A4 | The editing state matches the mockup | MCP: as in A3, but stop once `configSelectedValue == "-12 ms"` while still editing, then take a `game_screenshot`. Compare it with the ticket's mockup (lower panel). Then `Escape`, take a second `game_screenshot`, and compare it with the upper panel. Afterwards reset Input Adjust: `Enter`, `Up` ×12, `Enter`. | Editing shot: the "Input Adjust" row shows `-12 ms` in yellow inside a yellow-framed dark box with ▲ above and ▼ below, and the footer reads `UP/DOWN or HT/LT change value   ENTER/CY or ESC/LC done`. Non-editing shot: no box or arrows, and the footer reads `UP/DOWN select   LEFT/RIGHT change   ENTER choose   ESC back (saves automatically)`. Both shots go in the PR as evidence. |
| A5 | Fullscreen ON applies when leaving, OFF switches back | MCP: in Config, select `Fullscreen` and press `Enter` (flips to ON). `Escape` twice → Title. Then `game_get_state`. Repeat to turn it OFF. | After ON: `displayFullscreen == true` and the stage is Title, and the `game_screenshot` is taken in fullscreen. After OFF: `displayFullscreen == false`. No restart in between. |
| A6 | Screen Resolution and VSync Wait apply on leaving | MCP: select `Screen Resolution`, `Enter`, `Up` (→ 1920x1080), `Enter`. Select `VSync Wait`, `Enter`. Leave to Title, then `game_get_state`. Restore both afterwards. | `displayWidth == 1920`, `displayHeight == 1080`, and `displayVSync` is the flipped value |
| A7 | No regression | Task 6 gates | All green |
