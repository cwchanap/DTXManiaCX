# [HPA-734] Implementation Plan: CX Neon NX Layout, NX Chip Colours, HUD Clean-Up & Failed Result

**Design spec:** [docs/superpowers/specs/2026-12-16-hpa-734-design.md](../specs/2026-12-16-hpa-734-design.md)
**Linear issue:** [HPA-734](https://linear.app/cwchanap/issue/HPA-734/cx-neon-nx-layout-nx-chip-colours-and-hud-clean-up-incl-failed-result) (blocks: [HPA-1216](https://linear.app/cwchanap/issue/HPA-1216/art-cx-neon-drum-chips-and-hit-sparks-in-nx-lane-colors-with-sharp))
**Branch / PR:** `jack65786656/hpa-734-cx-neon-nx-layout-nx-chip-colours-and` (single PR)

All code, `Theme.ini`, procedural `skingen` art, and test updates land in **one PR**. No separate `[Art]` or `[Sound]` PRs, no legacy CX-only theme flags, and no human QA steps.

---

## Single-PR Implementation Checklist

### 1. Lane Palette & `tools/skingen/` Art Regeneration

- [ ] Update `PerformanceUILayout.LaneColors` (`DTXMania.Game/Lib/UI/Layout/PerformanceUILayout.cs`) to the HPA-734 NX palette: `LC #FF4FA8`, `HH #2F9BFF`, `LP #FF6FC0`, `SD #FFD23C`, `HT #2ED158`, `BD #9B7BFF`, `LT #FF4545`, `FT #FF9A3C`, `CY #62C8FF`, `RD #62C8FF`.
- [ ] Update `tools/skingen/generate_source.py`:
  - Switch `LANE_COLORS` to the same 10-lane palette (`7_Paret.png`, `7_longnotes.png`) and reorder `CHIP_WIDTHS` / `CHIP_HUES` to NX order (`BD 70, HH 56, SD 64, HT 56, LT 56, FT 56, CY 74, RD 48, LBD 58 [#9B7BFF], LC 74, HHO 48 [#D8D8D8], LP 58`). Draw chip bar in row 0 and 8-frame patterns in rows 2–9 of `7_chips_drums.png`.
  - Redraw `console_font()` (`Console font 8x16.png` & `Console font 2 8x16.png`, `256×256`) on NX's 16-column × 6-row printable ASCII (`0x20..0x7E`) grid: white bank at `y=0..95`, accent/red bank at `y=128..223`.
  - Redraw `6_LevelNumber.png` (`1030×130`) using bundled `Orbitron.ttf` filling `100×130` digit cells (`'0'..'9'` at `x=100*d`) with decimal dot ink inside `(1000, 92, 30, 38)`.
  - Add `5_skill number on gauge etc.png` (`128×32`, `16×16` Orbitron cells: `'0'..'5'` at `(d*16, 0)`, `'6'..'9'` at `((d-6)*16, 16)`, `'/'` at `(96, 0)`).
  - Draw `0.5x`..`8.0x` SPEED labels into the 16 `42×48` rows of `7_panel_icons.jpg` (`42×768`).
  - Draw frame `(2, 2, 251, 584)`, `"CURRENT"` vertical label `(260, 2, 30, 120)`, and `8×10` bitmap numerals `(260 + d*8, 162, 8, 10)` + `'.'` `(340, 162, 2, 10)` into `7_Graph_main.png` (`562×1024`).
  - Add `ScreenResult Failed.png` (`600×190`) via `word_plate` in Neon's plate style (`FAILED`).
  - Remove `7_SkillPanel_perf.png` and `7_JacketPanel.png` generation from `generate_source.py`.
- [ ] Update `tools/skingen/manifest.json` & `tools/skingen/descriptors.json`:
  - Replace `7_SkillPanel.png` with the single caption-free sheet shared by Gameplay and Result (no baked `SCORE`/`LEVEL`/`PLAY` captions).
  - Delete `7_SkillPanel_perf.png` from `manifest.json`, `descriptors.json`, and `System/Graphics/`.
  - Mark `7_JacketPanel.png` as `optional: true, width: null, height: null, recipe: null`, remove from `descriptors.json`, and delete `System/Graphics/7_JacketPanel.png` & `tools/skingen/source/7_JacketPanel.png`.
  - Redraw `5_BPM.png` `sheet` recipe so `TIME`/`BPM` captions and dark wells fit NX's `X+100` / `X+103` text offsets cleanly.
  - Mark `5_skill number on gauge etc.png` (`optional: false`) and add `ScreenResult Failed.png` (`optional: false`, `600×190`) to `manifest.json` and `descriptors.json`.
- [ ] Run `python3 tools/skingen/generate_source.py --force` (for modified/new sources), `python3 tools/skingen/skingen.py compose`, `python3 tools/skingen/skingen.py prompts`, and `python3 tools/skingen/skingen.py validate`.
- [ ] Add atlas-contract tests to `tools/skingen/test_skingen.py` for `Console font 8x16.png`, `6_LevelNumber.png`, `5_skill number on gauge etc.png`, `7_Graph_main.png`, `7_panel_icons.jpg`, `7_chips_drums.png`, and `ScreenResult Failed.png`.

### 2. Resource Paths & Shared Player-Name Font Role

- [ ] Update `DTXMania.Game/Lib/Resources/TexturePath.cs`:
  - Add `public const string ResultPlateFailed = "Graphics/ScreenResult Failed.png";` and include both `ResultPlateFailed` and `SongListItemNumbers` in `GetAllTexturePaths()`.
  - Remove `ResultJacketPanel` from `GetAllTexturePaths()` (keeping the constant optional for external skins).
- [ ] Add `GetPlayerNameFontFamily(this ISkinTheme theme)` to `DTXMania.Game/Lib/Resources/SkinThemeExtensions.cs` (reads `UI.PlayerNameFontFamily`, falls back to `theme.GetSongTitleFontFamily()`).
- [ ] Wire `GetPlayerNameFontFamily()` into `SkillPanelDisplay.cs` (loaded via `resourceManager.LoadFont` with `DisplayText.SelectFont` coverage fallback + `RemoveReference()` on dispose) and `ResultStage.cs` / `ResultScreenRenderer.cs` (`DrawNxPanel`).

### 3. Switch `System/Theme.ini` to NX Defaults

- [ ] Remove all legacy CX-only pins listed in the design spec (`SongSelect.BpmPlateY`, `BpmLengthTextX`, `BpmValueTextX`, `ListBackdrop`, `DifficultyLabelStyle`, `NoteGraphStyle`, `BoxTitleColor`, `BackTitleColor`, `RandomTitleColor`, `ShowNodeComments`; `Transition.DifficultySpriteY`, `TitleStyle`, `ArtistY`, `JacketAnchor`, `LevelFontFamily`, `LevelFontSize`; `Performance.SkillPanelTexture`, `SkillMeterValueStyle`, `SkillValueFontFamily`, `SkillValueFontSize`, `ShowPlayerName`, `ShowSpeedBadge`, `ChipSheetLayout`, `ProgressBarStyle`, `ComboStyle`; `Result.PanelStyle`, text-panel-only `Result.*` layout/font keys, `JacketPanelY`, `JacketPreviewY`, `TitleCenterX/Y`, `ArtistCenterX/Y`).
- [ ] Add `UI.PlayerNameFontFamily=Orbitron`.
- [ ] Keep Neon's intentional exceptions (`SongSelect.SelectedBarX=701`, `UnselectedBarX=709`, `HeaderPanelLayer=back`, `TabsY=8`; `Transition.DifficultyPanel`, `TitleMaxWidth`; `Result.PlateX/Y`, `RankBadgeX/Y`, `NewRecordX/Y` verified against the shared panel, `FailedTextX/Y`, `PlaybackInfoX/Y`, and the 5 `Result.{Perfect,Great,Good,Poor,Miss}Text` keys read by `SkinPalette.cs`).

### 4. Finish Failed Result Screen (UI, Audio, Persistence)

- [ ] **`ResultScreenRenderer.cs`**: Map `ResultPlateKind.Failed` to `TexturePath.ResultPlateFailed` in `GetPlateTexturePath`, load `_plateTexture` for `Failed` in `Load`, and guard the red `"FAILED"` fallback text in `Draw` with `_plateTexture == null`.
- [ ] **`ResultStage.cs`**: Define `internal const string StageFailedSoundPath = "Sounds/Stage failed.ogg";` and map `ResultPlateKind.Failed => TryLoadSound(StageFailedSoundPath)` in `LoadSoundForPlate` (never `StageClearSoundPath`; silent on Neon, plays fail audio on NX skins that ship it).
- [ ] **`ResultScreenModel.cs`**: Return `false` immediately in `IsNewRecord` when `!summary.ClearFlag`.
- [ ] **`SongScoreStore.cs`**: In `SaveScoreTransactionAsync`, keep `ProgressBar` (`NxProgressRecord.ShouldReplace`), `LastScore`, `LastSkillPoint`, `LastPlayedAt`, `PlayCount++`, and `PerformanceHistoryMerger.MergeAsync` on failed runs; move `BestScore`, `BestPerfect..BestMiss`, `TotalNotes`, `BestRank`, `MaxCombo`, `FullCombo`, `HighSkill`, `BestAchievementRate`, `SongSkill`, and `ClearCount++` inside `if (summary.ClearFlag)` using `isFirstClear = wasNewlyCreated || (score.ClearCount == 0 && score.BestScore == 0)`.

### 5. Delete Unused CX-Only Code Paths

- [ ] **`SongStatusPanel.cs` & `SongSelectionUILayout.cs`**: Delete `SongSelect.DifficultyLabelStyle` (`cell` path) and `SongSelect.NoteGraphStyle` (`cx` 10-lane graph & play-count bar).
- [ ] **`SongTransitionStage.cs`**: Delete `Transition.TitleStyle=shadow` path, `Transition.JacketAnchor=topleft` path, and `UsesBitmapLevelDigits` suppression (keep `_levelNumberFont` solely as fallback when `6_LevelNumber.png` is missing).
- [ ] **`NoteRenderer.cs`**: Delete `Performance.ChipSheetLayout=cx` path and CX column/width helpers; always slice NX layout.
- [ ] **`ComboDisplay.cs` & `PerformanceUILayout.cs`**: Delete `Performance.ComboStyle=meter` path and `CalculateDrumComboGlyphs`; re-anchor degraded font fallback to NX combo coordinates. (Add a single `Performance.ComboRightX` override only if verification screenshots show overlap with Neon's right frame or skill gauge bar.)
- [ ] **`LanesPlayfield.cs`**: Delete `Performance.ProgressBarStyle=fill` (`ProgressFill` branch) and `Performance.SkillPanelTexture` override (load `TexturePath.SkillPanel` directly).
- [ ] **`SkillMeterDisplay.cs`**: Delete `Performance.SkillMeterValueStyle=font` and `Performance.SkillValueFontFamily/Size` (keep `_font` fallback only when `_backgroundTexture == null`).
- [ ] **`ResultScreenRenderer.cs` & `ResultStage.cs`**: Delete `Result.PanelStyle=text`, `DrawModelText`, `DrawPreview`, `DrawValue`, all text-panel-only `Result.*` resolvers, and unused `_titleResultFont`/`_artistResultFont` loading.

### 6. Update & Expand Unit, Pack, and Parity Tests

- [ ] Update `DTXMania.Test/UI/NxScreenParityTests.cs` to remove deleted CX-only toggle assertions and verify CX Neon resolves NX defaults across all four screens except the kept exceptions (`SelectedBarX/UnselectedBarX`, `HeaderPanelLayer`, `TabsY`, Neon plate/rank positions, Neon palette/fonts).
- [ ] Update `DTXMania.Test/Resources/CxNeonPackTests.cs` and `TexturePathTests.cs` for `ResultPlateFailed`, required `SongListItemNumbers`, optional `ResultJacketPanel`, removed `7_SkillPanel_perf.png`, and `UI.PlayerNameFontFamily=Orbitron`.
- [ ] Update/prune tests for deleted CX-only paths (`SongStatusPanelLogicTests`, `SongStatusPanelNumberFontTests`, `SongTransitionStageLogicTests`, `ComboDisplayGlyphTests`, `PerformanceStageThemeResolverTests`, `LanesPlayfieldConcreteTests`, `SkillMeterDisplayLogicTests`, `ResultScreenRendererThemeLayoutTests`, `ResultScreenRendererTests`).
- [ ] Update & add failed-result tests in `ResultStageTests.cs` (`Failed` maps to `"Sounds/Stage failed.ogg"` and returns `null` when absent), `ResultScreenModelTests.cs` (`IsNewRecord == false` on failed first play and repeat play), `ResultScreenRendererTests.cs` (`Failed` loads `ResultPlateFailed`, falls back to text only when texture is absent), and `SongScoreStoreSkillSaveTests.cs` / `SongScoreStoreHighSkillTests.cs` (failed run increments `PlayCount`, appends history, updates `ProgressBar`, leaves all bests untouched, and a subsequent cleared run initializes bests).

---

## E2E Acceptance Criteria (MCP)

All verification is automated via MCP/CLI tools on a single platform (macOS; all changes are shared MonoGame/C# + `skingen` assets), with zero manual human QA steps.

### 1. Asset Pipeline & Static Gates

- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` passes (including new atlas slicing-contract tests).
- [ ] `python3 tools/skingen/skingen.py validate` passes with zero errors.
- [ ] `python3 -m unittest discover -s tools/sfxgen -p "test_*.py"` and `python3 tools/sfxgen/sfxgen.py validate` pass unchanged.
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` passes with zero failures.
- [ ] `dotnet format --verify-no-changes` passes cleanly.

### 2. Visual Parity via MCP Screenshots (CX Neon vs. HPA-734 Mockup)

Launch the game in an isolated sandbox (`DTXMANIA_APPDATA_ROOT`) with the bundled CX Neon skin (`SkinPath=Default`) and drive it via the game MCP (`game_launch` / `game_send_key` / `game_change_stage` / `game_get_state` / `game_screenshot`) — or `DTXMania.E2E` `JsonRpcGameClient.TakeScreenshotBase64Async` — capturing all five screens and inspecting each screenshot against the **"CX NEON AFTER"** column of `hpa-734-neon-nx-parity-mockup.png`:

- [ ] **Song Select screenshot:** Console-font difficulty row above the panel with selected difficulty in accent colour (no in-cell difficulty names, no `"ADf ANCED"` corruption); 9-bar NX note graph with 64-section progress strip on left; BPM/TIME plate at NX position with values seated cleanly in the wells; undimmed list backdrop; white BOX/BACK/RANDOM titles with NX comment bar; bitmap `1/3` item counter; kept list x `701/709` and header band behind the list.
- [ ] **Loading (SongTransition) screenshot:** Large Orbitron `6_LevelNumber` level with visible decimal dot at NX position; plate at `y=102`; edged title; artist at `y=360`; centered tilted jacket.
- [ ] **Gameplay screenshot:** Chips, lane tints, and long notes in the NX lane palette and NX column order; full-size NX combo right of the lanes (verify 2-, 3-, and 4-digit combos clear Neon's right frame and gauge bar); `GUEST` in Orbitron in the skill panel's top band; crisp `SPEED` badge at gauge right end; NX section progress bar; bitmap numerals on the skill meter.
- [ ] **Result, Cleared screenshot:** Shared caption-free `7_SkillPanel.png` with NX bitmap numerals, Orbitron `GUEST`, difficulty badge + level with zero caption collision, achievement/MAX badge, bare tilted jacket with title/artist below, no PLAY/SCORE SAVE box at default speed, and Neon's plate + rank badge positions.
- [ ] **Result, Failed screenshot** (run with AutoPlay off and NoFail off so gauge depletes): Neon `FAILED` plate in the plate slot (no small red serif text), rank `F`, no `NEW` badge, no stage-clear jingle played.

### 3. NX Skin Regression Check via MCP Screenshots (`GALAXY WAVE JPN`)

- [ ] Launch the game with `GALAXY WAVE JPN` in Lanes mode and capture MCP `game_screenshot` frames of **Song Select**, **Loading**, **Gameplay**, and **Cleared Result**. Compare against pre-PR baseline screenshots to confirm visual parity and zero Neon art leakage (specifically verifying Neon's removed `7_JacketPanel.png`, new `5_skill number on gauge etc.png`, and updated shared sheets do not alter `GALAXY WAVE JPN`).

### 4. Automated Backend & Gameplay E2E Tests

- [ ] Run out-of-process E2E suites on macOS:
  ```sh
  DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj \
    dotnet test DTXMania.E2E/DTXMania.E2E.csproj \
    --filter "FullyQualifiedName~DefaultSkinFirstRunSmokeTests|FullyQualifiedName~GameplayAutoPlaySmokeTests"
  ```
- [ ] Verify via an automated E2E/integration check of a failed run (followed by a cleared run on the same chart) that `songs.db` increments `PlayCount`, records the `Failed` history entry, updates `ProgressBar`, leaves `BestScore`/`BestRank`/`HighSkill`/`MaxCombo`/`ClearCount` unchanged, reports `NewRecord == false` on the failed Result screen, and initializes bests cleanly on the subsequent clear.
