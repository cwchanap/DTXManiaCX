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
    - MoveUp → `SelectedItem.NextValue()`.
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
- [ ] Run the whole `ConfigStageLogicTests` class. Any existing test that presses **Enter** on an Integer or Dropdown item and expects `NextValue` now enters edit mode. Change that test to Enter → Up → Enter, and keep its value assertion. Tests that use Left/Right do not change.

### Task 2 — Edit-state drawing and footer

- [ ] `DTXMania.Game/Lib/UI/Layout/ConfigUILayout.cs`:
  - `public const string EditInstructionsText = "UP/DOWN or HT/LT change value   ENTER/CY or ESC/LC done";`
  - Constants: `ValueEditPadX = 12`, `ValueEditPadY = 6`, `ValueEditBorder = 2`, `ValueEditArrowHalfWidth = 8`, `ValueEditArrowHeight = 8`, `ValueEditArrowGap = 2`.
  - `public static Rectangle ValueEditBoxRect(Vector2 valuePos, Vector2 textSize)`: the text bounds grown by the pads, with the width capped at `ItemValueMaxWidth + 2 * ValueEditPadX`.
  - `UpArrowRect(Rectangle box)` and `DownArrowRect(Rectangle box)`: the triangle bounding boxes, centred, `ValueEditArrowGap` above and below the box.
- [ ] `ConfigStage.cs`:
  - In `DrawItemList`'s text pass, for the selected row while `_editingValue`, before its value text:
    - Draw a dark fill `(8, 10, 22, 230)` at `ValueEditBoxRect`, then a `ValueEditBorder` frame in `SelectedNameText` (four `DrawFilledRectangle` calls).
    - Draw the two triangles as stacked 1 px rows (row `i` is `2*i+1` wide, centred, `ValueEditArrowHeight` rows) in `SelectedNameText`.
    - Draw the value text in `SelectedNameText` instead of `ResolveValueColor`.
    - Measure the text with the same `valueFont` and truncated `displayValue` that are drawn.
  - In `DrawHeaderFooter`, pick `var hint = _editingValue ? ConfigUILayout.EditInstructionsText : ConfigUILayout.InstructionsText;` and use `hint` in place of the three `InstructionsText` references.
- [ ] Tests:
  - `DTXMania.Test/UI/ConfigUILayoutTests.cs`:
    - `ValueEditBoxRect_ShouldPadTextAndCapWidth`
    - `ValueEditBox_AndArrows_AtFocusRow_ShouldStayInsideItemListClipRect`: uses the widest value, `ItemValueMaxWidth`.
    - `EditInstructionsText_ShouldFitFooter`: mirrors the existing `InstructionsPosition_ShouldKeepDescendersInsideTheFrame` and `ResolveInstructionsDrawPosition` checks for the new string.
  - `ConfigStageLogicTests` with the existing `RenderSpyConfigStage`, which records `RectangleDrawCalls`:
    - `DrawItemList_WhileEditing_ShouldDrawEditFrameAndArrowsInHighlightColour`: rectangles in `SelectedNameText` fall inside the edit box plus arrow bounds.
    - `DrawItemList_WhenNotEditing_ShouldNotDrawEditFrame`: no `SelectedNameText` rectangles.

### Task 3 — Apply screen settings when leaving Config

- [ ] `ConfigStage.cs`: add `ApplyScreenSettings()` exactly as in the spec (§3): clone `_game.GraphicsManager.Settings`, overwrite Width, Height, IsFullscreen and VSync from `_configManager.Config`, call `ApplySettings`, and log a warning on `false`. Return early when `GraphicsManager` is null. In `ExitToTitle`, call it after `FlushPendingSaveSafely()` and before `ChangeStage`.
- [ ] Tests in `ConfigStageLogicTests`, with a `Mock<IGraphicsManager>` on the test game whose `Settings` is `{1280x720, windowed, VSync=false}`:
  - `ExitToTitle_WithFullscreenOn_ShouldApplyFullscreenKeepingOtherSettings`: `ApplySettings` is called once with `IsFullscreen=true`, 1280x720 and VSync=false.
  - `ExitToTitle_WithChangedResolutionAndVSync_ShouldApplyBothInOneCall`
  - `ExitToTitle_WhenApplyFails_ShouldStillTransitionToTitle`: the mock returns false, and the stage still changes to Title.
  - `ExitToTitle_WithoutGraphicsManager_ShouldNotThrow`
  - `OpeningDrumKeyMapping_ShouldNotApplyScreenSettings`: activating the DrumConfig navigation item never calls `ApplySettings`.

### Task 4 — Automation telemetry

- [ ] `DTXMania.Game/Lib/GameTelemetrySnapshot.cs`: add `string? ConfigSelectedItem`, `bool? ConfigValueEditing`, `int? DisplayWidth`, `int? DisplayHeight`, `bool? DisplayFullscreen` and `bool? DisplayVSync`.
- [ ] `ConfigStage : IStageTelemetryProvider`. `PopulateTelemetry` sets:
  - `ConfigSelectedItem = _focusOnMenu ? null : SelectedItem?.Name`
  - `ConfigValueEditing = _editingValue`
- [ ] `GameApiImplementation.BuildTelemetrySnapshot`: next to the `SkinPath` assignment (after the provider runs), set the four `Display*` fields from `_game.GraphicsManager?.Settings`. Leave them null when there is no graphics manager.
- [ ] `DTXMania.Automation/Telemetry/GameStateSnapshot.cs`: add getters `ConfigSelectedItem`, `ConfigValueEditing`, `DisplayWidth`, `DisplayHeight`, `DisplayFullscreen` and `DisplayVSync`, using the existing `GetTelemetryString/Bool/Int` helpers with camelCase keys.
- [ ] Tests:
  - `ConfigStageLogicTests.PopulateTelemetry_ShouldReportSelectedItemAndEditingState`: menu focus gives null and false. Item focus on Input Adjust gives "Input Adjust" and false. After Enter it gives "Input Adjust" and true.
  - `DTXMania.Test/GameApi/GameApiImplementationTests`: `GetGameState_ShouldReportLiveDisplaySettings`. With a mocked `GraphicsManager.Settings` that differs from config, telemetry reports the graphics values.
  - `DTXMania.Automation.Tests/Telemetry/GameStateSnapshotTests`: the getters parse the new keys and return null when a key is missing.

### Task 5 — E2E pad smoke (`DTXMania.E2E/ConfigPadEditSmokeTests.cs`)

Follow `MidiGameplaySmokeTests` (simulated MIDI) and `DrumMappingStageSmokeTests` (Config navigation). Use `[Trait("Category", "E2E")]`.

- [ ] Fixture: launch with `E2EGameLaunch.CreateOptions(fixture, enableSimulatedMidi: true)`. Before launch, seed MIDI rows with `E2EConfigPersistence.SeedRows`: `MIDI.48`→HT (4), `MIDI.45`→LT (6), `MIDI.49`→CY (8), `MIDI.57`→LC (0). The fixture already seeds `InputAdjustMs=0`, `VSyncWait=False` and `FullScreen=False`.
- [ ] Test `PadsOnly_ShouldEditInputAdjustBothWaysAndApplyVSyncOnLeave`. Every pad hit is `client.SendMidiNoteAsync(note, 100, …)`, followed by an `Eventually.UntilAsync` on telemetry. No step depends on song time.
  1. Wait for Title, then `ChangeStageAsync("Config")`, then wait for Config.
  2. CY → `ConfigSelectedItem != null`.
  3. LT, at most 20 hits, until `ConfigSelectedItem == "Input Adjust"`.
  4. CY → `ConfigValueEditing == true`.
  5. HT ×3, then LT ×1.
  6. CY → `ConfigValueEditing == false`, and the selection is still "Input Adjust".
  7. CY → editing, then LC → `ConfigValueEditing == false` and `ConfigSelectedItem == "Input Adjust"`. The stage is still Config: LC while editing stays in the list.
  8. HT until `ConfigSelectedItem == "VSync Wait"`. CY flips it, and `ConfigValueEditing` stays false.
  9. LC → `ConfigSelectedItem == null` (menu). LC → wait for Title.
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
| A1 | Pads only: raise with HT, lower with LT, end with CY, saved value right. LC while editing stays in the list. | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~ConfigPadEditSmokeTests"` | Test passes (steps 1–11 of Task 5) |
| A2 | Keyboard Enter/Up/Down/Esc same as CY/HT/LT/LC; Left/Right still work | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~ConfigStageLogicTests"` | All Task 1 tests pass, plus the existing Left/Right tests |
| A3 | Keyboard path in the live game | MCP: `game_change_stage Config`. `game_send_key Enter` (menu to items). `Down` until `game_get_state` telemetry `configSelectedItem == "Input Adjust"`. `Enter` → `configValueEditing == true`. `Down` ×12. `Enter` → `configValueEditing == false`. | Telemetry matches at each step |
| A4 | The editing state matches the mockup | MCP: as in A3, but stop after `Down` ×12 while still editing, then take a `game_screenshot`. Compare it with the ticket's mockup (lower panel). Then `Escape`, take a second `game_screenshot`, and compare it with the upper panel. Afterwards reset Input Adjust: `Enter`, `Up` ×12, `Enter`. | Editing shot: the "Input Adjust" row shows `-12 ms` in yellow inside a yellow-framed dark box with ▲ above and ▼ below, and the footer reads `UP/DOWN or HT/LT change value   ENTER/CY or ESC/LC done`. Non-editing shot: no box or arrows, and the footer reads `UP/DOWN select   LEFT/RIGHT change   ENTER choose   ESC back (saves automatically)`. Both shots go in the PR as evidence. |
| A5 | Fullscreen ON applies when leaving, OFF switches back | MCP: in Config, select `Fullscreen` and press `Enter` (flips to ON). `Escape` twice → Title. Then `game_get_state`. Repeat to turn it OFF. | After ON: `displayFullscreen == true` and the stage is Title, and the `game_screenshot` is taken in fullscreen. After OFF: `displayFullscreen == false`. No restart in between. |
| A6 | Screen Resolution and VSync Wait apply on leaving | MCP: select `Screen Resolution`, `Enter`, `Up` (→ 1920x1080), `Enter`. Select `VSync Wait`, `Enter`. Leave to Title, then `game_get_state`. Restore both afterwards. | `displayWidth == 1920`, `displayHeight == 1080`, and `displayVSync` is the flipped value |
| A7 | No regression | Task 6 gates | All green |
