# [HPA-734] Implementation Plan: CX Neon NX Layout, NX Chip Colours, HUD Clean-Up & Failed Result

**Design spec:** [docs/superpowers/specs/2026-12-16-hpa-734-design.md](../specs/2026-12-16-hpa-734-design.md)
**Linear issue:** [HPA-734](https://linear.app/cwchanap/issue/HPA-734/cx-neon-nx-layout-nx-chip-colours-and-hud-clean-up-incl-failed-result) (blocks: [HPA-1216](https://linear.app/cwchanap/issue/HPA-1216/art-cx-neon-drum-chips-and-hit-sparks-in-nx-lane-colors-with-sharp))
**Branch / PR:** `jack65786656/hpa-734-cx-neon-nx-layout-nx-chip-colours-and` (single PR)

All code, `Theme.ini`, procedural `skingen` art, and test updates land in **one PR**. Execution order follows the vertical slice sequence: failed-run save/Result changes & tests first, then shared player-name role + generated sheets + `Theme.ini` switch together, then dead CX branch removal, then both skin visual comparisons and E2E verification. No separate `[Art]` or `[Sound]` PRs, no legacy CX-only theme flags, and no human QA steps.

---

## Single-PR Implementation Checklist

### 1. Failed Result Semantics (Persistence, Model, Audio, Plate) & Tests

- [ ] **`DTXMania.Game/Lib/Resources/TexturePath.cs`**:
  - Add `public const string ResultPlateFailed = "Graphics/ScreenResult Failed.png";` and include both `ResultPlateFailed` and `SongListItemNumbers` in `GetAllTexturePaths()`.
  - Remove `ResultJacketPanel` from `GetAllTexturePaths()` (keeping the constant optional for external skins).
- [ ] **`DTXMania.Game/Lib/Song/Entities/SongScoreStore.cs`**:
  - Keep `normalizedRunRank = SongScoreEntity.RunRankBucket(summary.PlayingSkill)` outside `if (summary.ClearFlag)` so failed history formatting (`SongScoreStore.cs:236`) still gets the run rank bucket.
  - Keep `NxProgressRecord.ShouldReplace(score.ProgressBar, summary.ProgressRecord, summary.ClearFlag, newSkillRecord)` (with `newSkillRecord = summary.ClearFlag && summary.GameSkill > score.HighSkill`), `LastScore`, `LastSkillPoint`, `LastPlayedAt`, `PlayCount++`, and `PerformanceHistoryMerger.MergeAsync` active on failed runs.
  - Guard `BestScore`, `BestPerfect..BestMiss`, `TotalNotes`, `BestRank`, `MaxCombo`, `FullCombo`, `HighSkill`, `BestAchievementRate`, `SongSkill`, and `ClearCount++` inside `if (summary.ClearFlag)`.
  - Inside `if (summary.ClearFlag)`, use `isFirstClear = wasNewlyCreated || (score.ClearCount == 0 && score.BestScore == 0)` **only** for initializing the score breakdown (`BestScore`, `BestPerfect..BestMiss`, `TotalNotes`, including a zero-score clear). For `BestRank`, always take `Math.Max(SongScoreEntity.NormalizeRankPercentage(score.BestRank), normalizedRunRank)` so an imported NX row (`PlayCount == 1, ClearCount == 0, BestScore == 0, BestRank == S`) is never lowered by a `B` clear.
- [ ] **`DTXMania.Game/Lib/Stage/Result/ResultScreenModel.cs`**: Return `false` immediately in `IsNewRecord` when `!summary.ClearFlag`.
- [ ] **`DTXMania.Game/Lib/Stage/ResultStage.cs`**: Define `internal const string StageFailedSoundPath = "Sounds/Stage failed.ogg";` and map `ResultPlateKind.Failed => TryLoadSound(StageFailedSoundPath)` in `LoadSoundForPlate` (never `StageClearSoundPath`; silent on Neon, plays fail audio on NX skins that ship it).
- [ ] **`DTXMania.Game/Lib/Stage/Result/ResultScreenRenderer.cs`**:
  - Map `ResultPlateKind.Failed` to `TexturePath.ResultPlateFailed` in `GetPlateTexturePath`.
  - In `Load`, for `ResultPlateKind.Failed`, check the **effective skin only** via `var resolved = _resources.ResolvePath(TexturePath.ResultPlateFailed);` (`ResourceManager.cs:625–635`) and load `_plateTexture` only when `!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved)` so external skins lacking the file do not inherit Neon's bundled plate.
  - In `Draw`, guard the red `"FAILED"` fallback text with `model.PlateKind == ResultPlateKind.Failed && _plateTexture == null`.
- [ ] **Tests for Step 1:**
  - `DTXMania.Test/Song/SongScoreStoreSkillSaveTests.cs` & `SongScoreStoreHighSkillTests.cs`: failed run increments `PlayCount`, appends `Failed` history, updates `ProgressBar`, leaves bests untouched (including a positive-scoring failure against seeded bests); subsequent clear initializes score breakdown; imported-row regression alongside `SongScoreStoreSkillSaveTests.cs:372` (`PlayCount=1, ClearCount=0, BestScore=0, BestRank=S` + `B` clear keeps `BestRank=S`).
  - `DTXMania.Test/Stage/Result/ResultScreenModelTests.cs`: `IsNewRecord == false` on failed first play and repeat play, `true` on subsequent clear.
  - `DTXMania.Test/Stage/ResultStageTests.cs` (around `:969` & `:1866`): `Failed` maps to `"Sounds/Stage failed.ogg"`, returns `null` when absent (silent on Neon), and never loads `Stage Clear.ogg` or `New Record.ogg`.
  - `DTXMania.Test/Stage/Result/ResultScreenRendererTests.cs`: `Failed` loads `ResultPlateFailed` when present in the effective skin; when absent in an external skin even with bundled Neon present, `_plateTexture` is `null` and text fallback is used.

### 2. Shared Player-Name Font Role (`UI.PlayerNameFontFamily`) & Tests

- [ ] Add `GetPlayerNameFontFamily(this ISkinTheme theme)` to `DTXMania.Game/Lib/Resources/SkinThemeExtensions.cs` (reads `UI.PlayerNameFontFamily`, falls back to `theme.GetSongTitleFontFamily()`).
- [ ] **`SkillPanelDisplay.cs`**: Load `_nameFont` via `resourceManager.LoadFont(theme.GetPlayerNameFontFamily(), 24)` (released with `RemoveReference()` on dispose), select face via `DisplayText.SelectFont(_playerName, _coverageCache, _font, _font, _nameFont)` (preferred face last per `DisplayText.cs:87–110`), and use the selected face for `EdgeText.NxPosition`, `EdgeText.ScaleForPointSize`, and `DrawString`.
- [ ] **`ResultStage.cs` & `ResultScreenRenderer.cs`**: Load `_playerNameFont` via `_resourceManager.LoadFont(theme.GetPlayerNameFontFamily(), ResolveNormalFontSize(theme))` and select in `DrawNxPanel` via `DisplayText.SelectFont(playerName, _coverageCache, _serifNormalFont, _normalFont, _playerNameFont, _normalFont)`. Use the selected face for position, scale, and drawing.
- [ ] **Tests for Step 2:** Verify both `"GUEST"` (covered -> Orbitron) and a name outside Orbitron coverage (e.g., CJK -> serif fallback) on both Gameplay (`SkillPanelDisplay`) and Result (`ResultScreenRenderer`), plus default fallback to `BIZUDPGothic` when `UI.PlayerNameFontFamily` is unset.

### 3. Lane Palette, Narrow `tools/skingen/` Art Pass & `System/Theme.ini` Switch

- [ ] Update `PerformanceUILayout.LaneColors` (`DTXMania.Game/Lib/UI/Layout/PerformanceUILayout.cs`) to the HPA-734 NX palette: `LC #FF4FA8`, `HH #2F9BFF`, `LP #FF6FC0`, `SD #FFD23C`, `HT #2ED158`, `BD #9B7BFF`, `LT #FF4545`, `FT #FF9A3C`, `CY #62C8FF`, `RD #62C8FF`.
- [ ] Update `tools/skingen/generate_source.py`:
  - Extend `_ALWAYS_REGENERATE` (`generate_source.py:97–100`) with only the modified/new sheets (`Console font 8x16.png`, `Console font 2 8x16.png`, `5_skill number on gauge etc.png`, `6_LevelNumber.png`, `7_chips_drums.png`, `7_Paret.png`, `7_longnotes.png`, `7_panel_icons.jpg`, `7_Graph_main.png`, `ScreenResult Failed.png`) so regeneration runs **without global `--force`** and leaves untouched AI-polished backgrounds intact.
  - Switch `LANE_COLORS` to the 10-lane NX palette (`7_Paret.png`, `7_longnotes.png`) and reorder `CHIP_WIDTHS` / `CHIP_HUES` to NX order (`BD 70, HH 56, SD 64, HT 56, LT 56, FT 56, CY 74, RD 48, LBD 58 [#9B7BFF], LC 74, HHO 48 [#D8D8D8], LP 58`), drawing the chip bar in row 0 and 8-frame patterns in rows 2–9 of `7_chips_drums.png`.
  - Redraw `console_font()` (`Console font 8x16.png` & `Console font 2 8x16.png`, `256×256`) on NX's 16-col × 6-row printable ASCII (`0x20..0x7E`) grid: white bank at `y=0..95`, accent/red bank at `y=128..223`.
  - Redraw `6_LevelNumber.png` (`1030×130`) using bundled `Orbitron.ttf` filling `100×130` digit cells (`'0'..'9'` at `x=100*d`) with decimal dot ink inside `(1000, 92, 30, 38)`.
  - Add `5_skill number on gauge etc.png` (`128×32`, `16×16` Orbitron cells: `'0'..'5'` at `(d*16, 0)`, `'6'..'9'` at `((d-6)*16, 16)`, `'/'` at `(96, 0)`).
  - Draw `0.5x`..`8.0x` SPEED labels into the 16 `42×48` rows of `7_panel_icons.jpg` (`42×768`).
  - Draw frame `(2, 2, 251, 584)`, `"CURRENT"` vertical label `(260, 2, 30, 120)`, and `8×10` bitmap numerals `(260 + d*8, 162, 8, 10)` + `'.'` `(340, 162, 2, 10)` into `7_Graph_main.png` (`562×1024`).
  - Add `ScreenResult Failed.png` (`600×190`) via `word_plate` (`generate_source.py:406`) in Neon's plate style (`FAILED`).
  - Remove `7_SkillPanel_perf.png` and `7_JacketPanel.png` generation from `generate_source.py`.
- [ ] Update `tools/skingen/manifest.json` & `tools/skingen/descriptors.json`:
  - Replace `7_SkillPanel.png` with the single caption-free sheet reusing **only** the frame and `PERFECT..COMBO` judgement cells from `manifest.json:2463–2529` (omitting `SKILL` and `SCORE` at `2530–2545`, plus `LEVEL` and `PLAY`).
  - Delete `7_SkillPanel_perf.png` from `manifest.json`, `descriptors.json`, and `System/Graphics/`.
  - Mark `7_JacketPanel.png` as `optional: true, width: null, height: null, recipe: null`, remove from `descriptors.json`, and delete `System/Graphics/7_JacketPanel.png` & `tools/skingen/source/7_JacketPanel.png`.
  - Redraw `5_BPM.png` `sheet` recipe so `TIME`/`BPM` captions and dark wells fit NX's `X+100` / `X+103` text offsets cleanly.
  - Mark `5_skill number on gauge etc.png` (`optional: false`) and add `ScreenResult Failed.png` (`optional: false`, `600×190`) to `manifest.json` and `descriptors.json`.
- [ ] Run `python3 tools/skingen/generate_source.py` (no `--force`), `python3 tools/skingen/skingen.py compose`, `python3 tools/skingen/skingen.py prompts`, and `python3 tools/skingen/skingen.py validate`.
- [ ] Add atlas-contract tests to `tools/skingen/test_skingen.py` for `Console font 8x16.png`, `6_LevelNumber.png`, `5_skill number on gauge etc.png`, `7_Graph_main.png`, `7_panel_icons.jpg`, `7_chips_drums.png`, `7_longnotes.png` (verifying all 10 capsule colours directly from the composed atlas), `7_SkillPanel.png` (no baked `SCORE`/`LEVEL`/`PLAY`/`SKILL` ink), and `ScreenResult Failed.png`.
- [ ] Update `System/Theme.ini`:
  - Drop all legacy CX-only pins listed in the design spec.
  - Add `UI.PlayerNameFontFamily=Orbitron`.
  - Keep Neon's intentional exceptions (`SongSelect.SelectedBarX=701`, `UnselectedBarX=709`, `HeaderPanelLayer=back`, `TabsY=8`; `Transition.DifficultyPanel`, `TitleMaxWidth`; `Result.PlateX/Y`, `RankBadgeX/Y`, `NewRecordX/Y` verified on the shared panel, `FailedTextX/Y`, `PlaybackInfoX/Y`, and the 5 `Result.{Perfect,Great,Good,Poor,Miss}Text` keys read by `SkinPalette.cs`).

### 4. Delete Unused CX-Only Code Paths & Update Parity/Pack Tests

- [ ] **`SongStatusPanel.cs` & `SongSelectionUILayout.cs`**: Delete `SongSelect.DifficultyLabelStyle` (`cell` path) and `SongSelect.NoteGraphStyle` (`cx` 10-lane graph & play-count bar).
- [ ] **`SongTransitionStage.cs`**: Delete `Transition.TitleStyle=shadow` path, `Transition.JacketAnchor=topleft` path, and `UsesBitmapLevelDigits` suppression (keep `_levelNumberFont` solely as fallback when `6_LevelNumber.png` is missing).
- [ ] **`NoteRenderer.cs`**: Delete `Performance.ChipSheetLayout=cx` path and CX column/width helpers; always slice NX layout (`GetNxChipCell` already maps LBD -> LP).
- [ ] **`ComboDisplay.cs` & `PerformanceUILayout.cs`**: Delete `Performance.ComboStyle=meter` path and `CalculateDrumComboGlyphs`; re-anchor degraded font fallback to NX combo coordinates. (Only add a `Performance.ComboRightX` override if verification screenshots show overlap with Neon's right frame or skill gauge bar.)
- [ ] **`LanesPlayfield.cs`**: Delete `Performance.ProgressBarStyle=fill` (`ProgressFill` branch) and `Performance.SkillPanelTexture` override (load `TexturePath.SkillPanel` directly).
- [ ] **`SkillMeterDisplay.cs`**: Delete `Performance.SkillMeterValueStyle=font` and `Performance.SkillValueFontFamily/Size` (keep `_font` fallback only when `_backgroundTexture == null`).
- [ ] **`ResultScreenRenderer.cs` & `ResultStage.cs`**: Delete `Result.PanelStyle=text`, `DrawModelText`, `DrawPreview`, `DrawValue`, all text-panel-only `Result.*` resolvers, and unused `_titleResultFont`/`_artistResultFont` loading.
- [ ] Update `DTXMania.Test/UI/NxScreenParityTests.cs` (remove deleted CX toggle assertions; verify Neon resolves NX defaults except kept exceptions), `CxNeonPackTests.cs`, `TexturePathTests.cs`, and prune/update tests for the deleted CX paths (`SongStatusPanelLogicTests`, `SongStatusPanelNumberFontTests`, `SongTransitionStageLogicTests`, `ComboDisplayGlyphTests`, `PerformanceStageThemeResolverTests`, `LanesPlayfieldConcreteTests`, `SkillMeterDisplayLogicTests`, `ResultScreenRendererThemeLayoutTests`, `ResultScreenRendererTests`).

---

## E2E Acceptance Criteria (MCP)

All verification is automated via MCP/CLI tools on a single platform (macOS; all changes are shared MonoGame/C# + `skingen` assets), with zero manual human QA steps.

### 1. Asset Pipeline, Unit & Static Gates

- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` passes (including new atlas slicing-contract tests and direct 10-capsule colour assertions on composed `7_longnotes.png`).
- [ ] `python3 tools/skingen/skingen.py validate` passes with zero errors.
- [ ] `python3 -m unittest discover -s tools/sfxgen -p "test_*.py"` and `python3 tools/sfxgen/sfxgen.py validate` pass unchanged.
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` passes with zero failures (including `NxScreenParityTests`, `CxNeonPackTests`, imported-row rank preservation in `SongScoreStoreSkillSaveTests`, `IsNewRecord == false` in `ResultScreenModelTests`, fail-cue selection/silence in `ResultStageTests`, effective-skin `ResolvePath` isolation for `ResultPlateFailed` in `ResultScreenRendererTests`, and Orbitron + non-Orbitron fallback player-name tests on Gameplay and Result).
- [ ] `dotnet format --verify-no-changes` passes cleanly.

### 2. Visual Parity via MCP Screenshots (CX Neon vs. HPA-734 Mockup)

Launch the game in an isolated sandbox (`DTXMANIA_APPDATA_ROOT`) with the bundled CX Neon skin (`SkinPath=Default`) and drive it via the game MCP (`game_launch` / `game_send_key` / `game_change_stage` / `game_get_state` / `game_screenshot`) — or `DTXMania.E2E` `JsonRpcGameClient.TakeScreenshotBase64Async` — capturing all five screens and inspecting each against the **"CX NEON AFTER"** column of `hpa-734-neon-nx-parity-mockup.png`:

- [ ] **Song Select screenshot:** Console-font difficulty row above the panel with selected difficulty in accent colour (no in-cell difficulty names, no `"ADf ANCED"` corruption); 9-bar NX note graph with 64-section progress strip on left; BPM/TIME plate at NX position with values seated cleanly in the wells; undimmed list backdrop; white BOX/BACK/RANDOM titles with NX comment bar; bitmap `1/3` item counter; kept list x `701/709` and header band behind the list.
- [ ] **Loading (SongTransition) screenshot:** Large Orbitron `6_LevelNumber` level with visible decimal dot at NX position; plate at `y=102`; edged title; artist at `y=360`; centered tilted jacket.
- [ ] **Gameplay screenshot:** Visible chips and lane tints in the NX lane palette and NX column order; full-size NX combo right of the lanes (verify 2-, 3-, and 4-digit combos clear Neon's right frame and gauge bar); `GUEST` in Orbitron in the skill panel's top band; crisp `SPEED` badge at gauge right end; NX section progress bar; bitmap numerals on the skill meter.
- [ ] **Result, Cleared screenshot:** Shared caption-free `7_SkillPanel.png` with NX bitmap numerals, Orbitron `GUEST`, difficulty badge + level with zero caption collision, achievement/MAX badge, bare tilted jacket with title/artist below, no PLAY/SCORE SAVE box at default speed, and Neon's plate + rank badge positions.
- [ ] **Result, Failed screenshot** (captured from the reproducible failure fixture below): Neon `FAILED` plate in the plate slot (no small red serif text), rank `F`, and no `NEW` (`8_New Record.png`) badge visible. (Fail-cue silence vs. `Sounds/Stage failed.ogg` selection is asserted in `ResultStageTests`, since screenshots cannot verify audio playback.)

### 3. NX Skin Regression Check via MCP Screenshots (`GALAXY WAVE JPN`)

- [ ] Launch the game with `GALAXY WAVE JPN` in Lanes mode and capture MCP `game_screenshot` frames of **Song Select**, **Loading**, **Gameplay**, and **Cleared Result**. Compare against pre-PR baseline screenshots to confirm visual parity and zero Neon art leakage (specifically verifying Neon's removed `7_JacketPanel.png`, new `5_skill number on gauge etc.png`, and updated shared sheets do not alter `GALAXY WAVE JPN`).
- [ ] Note: cleared-only comparisons do not exercise `ResultPlateKind.Failed` fallback; external-skin isolation for `ScreenResult Failed.png` (external file absent while bundled Neon file is present -> text fallback, no Neon plate inheritance) is verified by unit test in `ResultScreenRendererTests`.

### 4. Automated Reproducible Failure & Savable Clear E2E Tests

- [ ] Run existing out-of-process E2E suites on macOS:
  ```sh
  DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj \
    dotnet test DTXMania.E2E/DTXMania.E2E.csproj \
    --filter "FullyQualifiedName~DefaultSkinFirstRunSmokeTests|FullyQualifiedName~GameplayAutoPlaySmokeTests"
  ```
- [ ] Run an automated two-run failed -> cleared E2E test reusing the `E2EFixtureBuilder` drum-note tail (`E2EFixtureBuilder.cs:447–451`) and `GameplayAutoPlaySmokeTests` `ScoreSaveStatus == "Saved"` / SQLite inspection pattern (`GameplayAutoPlaySmokeTests.cs:181–195, 519–557`):
  - **Run 1 (reproducible savable failure):** Seed enough drum-tail bars so misses deplete the gauge from 50% to 0% (`GaugeManager.cs:41–46, 185–196`, since the default 6-note chart leaves 32 life), with **AutoPlay off** (`enableAutoPlayLanes: false`, required for `PerformanceSummary.IsSavable` at `PerformanceSummary.cs:139–144`) and **`NoFail=False`**. Wait for Result + `ScoreSaveStatus == "Saved"`, capture the Failed Result screenshot, and query `songs.db` to assert `PlayCount == 1`, `ClearCount == 0`, `Failed` history entry recorded, `ProgressBar` persisted, and `BestScore`/`BestRank`/`HighSkill`/`MaxCombo` remain `0`.
  - **Run 2 (savable clear on the same row):** Reuse the **same** run root, chart, and play speed with **AutoPlay off** and **`NoFail=True`**. Wait for Result + `ScoreSaveStatus == "Saved"` and query `songs.db` to assert `PlayCount == 2`, `ClearCount == 1`, and best fields initialized cleanly.
  - Cover a **positive-scoring failure against seeded bests** in `SongScoreStoreSkillSaveTests` (and/or an E2E seeded-DB step) verifying stored `BestScore`/`BestRank`/`HighSkill`/`MaxCombo` remain unchanged while `PlayCount`, `LastScore`, `ProgressBar`, and `Failed` history update.
  - (`ResultStage` telemetry exposes `ScoreSaveStatus` and `ClearFlag` but omits `NewRecord`; `IsNewRecord == false` on failure is asserted directly in `ResultScreenModelTests` and visually verified via absence of `8_New Record.png` in the Failed Result screenshot.)
