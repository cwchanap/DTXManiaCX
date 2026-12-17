# [HPA-734] Implementation Plan: CX Neon NX Layout, NX Chip Colours, HUD Clean-Up & Failed Result

**Design spec:** [docs/superpowers/specs/2026-12-16-hpa-734-design.md](../specs/2026-12-16-hpa-734-design.md)
**Linear issue:** [HPA-734](https://linear.app/cwchanap/issue/HPA-734/cx-neon-nx-layout-nx-chip-colours-and-hud-clean-up-incl-failed-result) (blocks: [HPA-1216](https://linear.app/cwchanap/issue/HPA-1216/art-cx-neon-drum-chips-and-hit-sparks-in-nx-lane-colors-with-sharp))
**Branch / PR:** `jack65786656/hpa-734-cx-neon-nx-layout-nx-chip-colours-and` (single PR)

All code, `Theme.ini`, procedural `skingen` art, and test updates land in **one PR** following four ordered vertical steps (keeping pack tests green at every step) plus one failed-run E2E fact and the `GALAXY WAVE JPN` comparison. No separate `[Art]` or `[Sound]` PRs, no legacy CX-only theme flags, and no human QA steps.

---

## Single-PR Implementation Checklist

### 1. Failed Result Semantics (Constants Only, Persistence, Model, Audio, Plate) & Unit Tests

- [ ] **`DTXMania.Game/Lib/Resources/TexturePath.cs`**: Add `public const string ResultPlateFailed = "Graphics/ScreenResult Failed.png";` **constant only** (defer `GetAllTexturePaths()` additions/removals to Step 3 when the PNGs exist so `CxNeonPack_ShouldExpectEveryRequiredTexture` stays green).
- [ ] **`DTXMania.Game/Lib/Song/Entities/SongScoreStore.cs`**:
  - Keep `normalizedRunRank = SongScoreEntity.RunRankBucket(summary.PlayingSkill)` outside `if (summary.ClearFlag)` so failed history formatting (`SongScoreStore.cs:236`) still gets the run rank bucket.
  - Keep `NxProgressRecord.ShouldReplace(score.ProgressBar, summary.ProgressRecord, summary.ClearFlag, newSkillRecord)` (with `newSkillRecord = summary.ClearFlag && summary.GameSkill > score.HighSkill`), `LastScore`, `LastSkillPoint`, `SongSkill` (matching `NxScoreImporter.cs:140–141`), `LastPlayedAt`, `PlayCount++`, and `PerformanceHistoryMerger.MergeAsync` active on failed runs.
  - Guard `BestScore`, `BestPerfect..BestMiss`, `TotalNotes`, `BestRank`, `MaxCombo`, `FullCombo`, `HighSkill`, `BestAchievementRate`, and `ClearCount++` inside `if (summary.ClearFlag)`.
  - Inside `if (summary.ClearFlag)`, use `isFirstClear = wasNewlyCreated || (score.ClearCount == 0 && score.BestScore == 0)` **only** for initializing the score breakdown (`BestScore`, `BestPerfect..BestMiss`, `TotalNotes`, including a zero-score clear). For `BestRank`, always take `Math.Max(SongScoreEntity.NormalizeRankPercentage(score.BestRank), normalizedRunRank)` so an imported NX row (`PlayCount == 1, ClearCount == 0, BestScore == 0, BestRank == S`) is never lowered by a `B` clear.
- [ ] **`DTXMania.Game/Lib/Stage/Result/ResultScreenModel.cs`**: Return `false` immediately in `IsNewRecord` when `!summary.ClearFlag`.
- [ ] **`DTXMania.Game/Lib/Stage/ResultStage.cs`**: Define `internal const string StageFailedSoundPath = "Sounds/Stage failed.ogg";` and map `ResultPlateKind.Failed => TryLoadSound(StageFailedSoundPath)` in `LoadSoundForPlate` (never `StageClearSoundPath`; silent on Neon, plays fail audio on NX skins that ship it).
- [ ] **`DTXMania.Game/Lib/Stage/Result/ResultScreenRenderer.cs`**:
  - Map `ResultPlateKind.Failed` to `TexturePath.ResultPlateFailed` in `GetPlateTexturePath`.
  - In `Load`, for `ResultPlateKind.Failed`, check the **effective skin only** via `var resolved = _resources.ResolvePath(TexturePath.ResultPlateFailed);` (`ResourceManager.cs:625–635`) and load `_plateTexture` only when `!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved)` so external skins lacking the file do not inherit Neon's bundled plate.
  - In `Draw`, guard the red `"FAILED"` fallback text with `model.PlateKind == ResultPlateKind.Failed && _plateTexture == null`.
- [ ] **Tests for Step 1:**
  - `DTXMania.Test/Song/SongScoreStoreSkillSaveTests.cs` & `SongScoreStoreHighSkillTests.cs`: failed run increments `PlayCount`, updates `LastScore`/`LastSkillPoint`/`SongSkill`, appends `Failed` history, updates `ProgressBar`, leaves bests untouched (including a positive-scoring failure against seeded bests); subsequent clear initializes score breakdown; imported-row regression alongside `SongScoreStoreSkillSaveTests.cs:372` (`PlayCount=1, ClearCount=0, BestScore=0, BestRank=S` + `B` clear keeps `BestRank=S`).
  - `DTXMania.Test/Stage/Result/ResultScreenModelTests.cs`: `IsNewRecord == false` on failed first play and repeat play, `true` on subsequent clear.
  - `DTXMania.Test/Stage/ResultStageTests.cs` (around `:969` & `:1866`): `Failed` maps to `"Sounds/Stage failed.ogg"`, returns `null` when absent (silent on Neon), and never loads `Stage Clear.ogg` or `New Record.ogg`.
  - `DTXMania.Test/Stage/Result/ResultScreenRendererTests.cs`: `Failed` loads `ResultPlateFailed` when present in the effective skin; when absent in an external skin even with bundled Neon present, `_plateTexture` is `null` and text fallback is used.

### 2. Shared Player-Name Face Helper & Font Role (`UI.PlayerNameFontFamily`)

- [ ] Add `GetPlayerNameFontFamily(this ISkinTheme theme)` to `DTXMania.Game/Lib/Resources/SkinThemeExtensions.cs` (reads `UI.PlayerNameFontFamily`, falls back to `theme.GetSongTitleFontFamily()`).
- [ ] Add `internal static IFont? SelectPlayerNameFont(string? name, DisplayText.CanRenderCache cache, IFont? serif, IFont? fallback, IFont? playerNameFont)` next to `NxResultGlyphs.Offsets.PlayerName` (`DTXMania.Game/Lib/Stage/Result/NxResultGlyphs.cs`), returning `DisplayText.SelectFont(name, cache, serif, fallback, playerNameFont, fallback)`.
- [ ] **`SkillPanelDisplay.cs`**: Load `_playerNameFont` via `resourceManager.LoadFont(theme.GetPlayerNameFontFamily(), 24)` (released with `RemoveReference()` on dispose), resolve `_nameFont` once in the constructor via `NxResultGlyphs.SelectPlayerNameFont(...)`, and use `_nameFont` for `EdgeText.NxPosition`, `EdgeText.ScaleForPointSize`, and `DrawString`.
- [ ] **`ResultStage.cs` & `ResultScreenRenderer.cs`**: Load `_playerNameFont` via `_resourceManager.LoadFont(theme.GetPlayerNameFontFamily(), ResolveNormalFontSize(theme))` and call `NxResultGlyphs.SelectPlayerNameFont(playerName, _coverageCache, _serifNormalFont, _normalFont, _playerNameFont)` in `DrawNxPanel`, using the selected face for position, scale, and drawing.
- [ ] **Tests for Step 2:** Unit-test `NxResultGlyphs.SelectPlayerNameFont` directly with fake fonts (following `DisplayTextTests.cs:124`) for `"GUEST"` (Orbitron selected) and a non-Orbitron string (e.g., CJK -> serif fallback), plus `GetPlayerNameFontFamily` defaulting to `BIZUDPGothic` when unset.

### 3. Lane Palette, Manifest Sheet Recipes, `generate_source.py`, `Theme.ini` Switch & Baseline Neon Captures

- [ ] Update `PerformanceUILayout.LaneColors` (`DTXMania.Game/Lib/UI/Layout/PerformanceUILayout.cs:148–160`) to the HPA-734 NX palette: `LC #FF4FA8`, `HH #2F9BFF`, `LP #FF6FC0`, `SD #FFD23C`, `HT #2ED158`, `BD #9B7BFF`, `LT #FF4545`, `FT #FF9A3C`, `CY #62C8FF`, `RD #62C8FF`.
- [ ] Update `tools/skingen/manifest.json` & `tools/skingen/descriptors.json`:
  - Author **`6_LevelNumber.png`** (`1030×130`), **`5_skill number on gauge etc.png`** (`128×32`, `optional: false`), **`7_panel_icons.jpg`** (16 SPEED rows `0.5x`–`8.0x`, `42×768`), and **`7_Graph_main.png`** (`562×1024`: `panel` frame `(2,2,251,584)`, `"CURRENT"` label `(260,2,30,120)`, `8×10` numerals `(260+d*8,162,8,10)` + `'.'` `(340,162,2,10)`) as deterministic **`sheet` recipes** using bundled Orbitron (following `7_LevelNumber.png` at `manifest.json:1992` and `5_bpm font.png` at `manifest.json:323`).
  - Redraw **`5_BPM.png`** `sheet` recipe so `TIME`/`BPM` captions and dark wells fit NX's `X+100` / `X+103` text offsets cleanly.
  - Replace **`7_SkillPanel.png`** with the single caption-free `sheet` reusing **only** the frame and `PERFECT..COMBO` judgement cells from `manifest.json:2463–2529` (omitting `SKILL` and `SCORE` at `2530–2545`, plus `LEVEL` and `PLAY`).
  - Add **`ScreenResult Failed.png`** (`optional: false`, `600×190`) to `manifest.json` and `descriptors.json` (plus `5_skill number on gauge etc.png` in `descriptors.json`).
  - Delete **`7_SkillPanel_perf.png`** from `manifest.json`, `descriptors.json`, and `System/Graphics/`.
  - Keep **`7_JacketPanel.png`** in `manifest.json` as `optional: true, width: null, height: null, recipe: null`, remove from `descriptors.json`, and delete `System/Graphics/7_JacketPanel.png` & `tools/skingen/source/7_JacketPanel.png`.
- [ ] Update `tools/skingen/generate_source.py`:
  - Switch `LANE_COLORS` to the 10-lane NX palette and **derive `CHIP_HUES` from `LANE_COLORS`** through an NX column-to-lane map (adding only HHO `#D8D8D8` grey), with NX `CHIP_WIDTHS = [70, 56, 64, 56, 56, 56, 74, 48, 58, 74, 48, 58]` and row 0 bar + rows 2–9 8-frame patterns in `7_chips_drums.png`.
  - Redraw `console_font()` (`Console font 8x16.png` & `Console font 2 8x16.png`, `256×256`) on NX's 16-col × 6-row printable ASCII (`0x20..0x7E`) grid (`y=0..95` white bank, `y=128..223` accent/red bank), loading bundled Orbitron via `skingen._load_label_font` instead of `_font()`.
  - Add `ScreenResult Failed.png` (`600×190`) via `word_plate` (`generate_source.py:406`).
  - Remove `7_SkillPanel_perf.png`, `7_JacketPanel.png`, and any superseded source generators for the newly manifest-sheet-owned assets.
  - Extend `_ALWAYS_REGENERATE` (`generate_source.py:97–100`) with **only** the remaining `generate_source.py`-owned sheets (`Console font 8x16.png`, `Console font 2 8x16.png`, `7_chips_drums.png`, `7_Paret.png`, `7_longnotes.png`, `ScreenResult Failed.png`) and run `python3 tools/skingen/generate_source.py` **without global `--force`**, then `skingen.py compose`, `skingen.py prompts`, and `skingen.py validate`.
- [ ] Add `tools/skingen/test_skingen.py` tests:
  - Palette parity test regex-reading `new Color(...)` from `PerformanceUILayout.cs` and asserting equality with `generate_source.LANE_COLORS`.
  - Manifest-sheet tests reusing `_compose_actual_recipe` + composed-and-bundled checks (`test_skingen.py:206, 254`) for `6_LevelNumber.png`, `5_skill number on gauge etc.png`, `7_panel_icons.jpg`, `7_Graph_main.png`, and `7_SkillPanel.png` (no baked `SCORE`/`LEVEL`/`PLAY`/`SKILL` ink).
  - Source/composed atlas checks for `Console font 8x16.png`, `7_chips_drums.png`, `7_longnotes.png` (verifying all 10 capsule colours directly from the composed atlas), and `ScreenResult Failed.png`.
- [ ] Update `TexturePath.GetAllTexturePaths()` (`TexturePath.cs`): add `ResultPlateFailed` and `SongListItemNumbers`; remove `ResultJacketPanel`.
- [ ] Update `System/Theme.ini`: drop all legacy CX-only pins listed in the design spec, add `UI.PlayerNameFontFamily=Orbitron`, and keep Neon's intentional exceptions (`SongSelect.SelectedBarX=701`, `UnselectedBarX=709`, `HeaderPanelLayer=back`, `TabsY=8`; `Transition.DifficultyPanel`, `TitleMaxWidth`; `Result.PlateX/Y`, `RankBadgeX/Y`, `NewRecordX/Y` verified on the shared panel, `FailedTextX/Y`, `PlaybackInfoX/Y`, and the 5 `Result.{Perfect,Great,Good,Poor,Miss}Text` keys read by `SkinPalette.cs`).
- [ ] **Capture baseline CX Neon screenshots (all 5 screens)** at the end of Step 3 and verify visual parity against the HPA-734 mockup (`hpa-734-neon-nx-parity-mockup.png`), including 2-, 3-, and 4-digit combo clearance (only add a `Performance.ComboRightX` override if full-size digits visibly touch Neon's right frame/gauge).

### 4. Delete Unused CX-Only Code Paths & Toggles, Update Tests, and Verify Pixel-Identical Captures

- [ ] **`SongStatusPanel.cs` & `SongSelectionUILayout.cs`**: Delete `SongSelect.DifficultyLabelStyle` (`cell` path) and `SongSelect.NoteGraphStyle` (`cx` 10-lane graph & play-count bar).
- [ ] **`SongListDisplay.cs`**: Delete `SongSelect.ShowNodeComments` / `ResolveShowNodeComments` (always show NX node comments).
- [ ] **`SongTransitionStage.cs`**: Delete `Transition.TitleStyle=shadow` path, `Transition.JacketAnchor=topleft` path, and `UsesBitmapLevelDigits` suppression (keep `_levelNumberFont` solely as fallback when `6_LevelNumber.png` is missing).
- [ ] **`NoteRenderer.cs`**: Delete `Performance.ChipSheetLayout=cx` path and CX column/width helpers; always slice NX layout (`GetNxChipCell` already maps LBD -> LP).
- [ ] **`ComboDisplay.cs` & `PerformanceUILayout.cs`**: Delete `Performance.ComboStyle=meter` path and `CalculateDrumComboGlyphs`; re-anchor degraded font fallback to NX combo coordinates.
- [ ] **`LanesPlayfield.cs`**: Delete `Performance.ProgressBarStyle=fill` (`ProgressFill` branch), `Performance.ShowSpeedBadge` / `ShowsSpeedBadge` (always load optional `TexturePath.PanelIcons`), and `Performance.SkillPanelTexture` override (load `TexturePath.SkillPanel` directly).
- [ ] **`SkillPanelDisplay.cs`**: Delete `Performance.ShowPlayerName` boolean gate (always resolve `ResultScreenRenderer.ResolvePlayerName(theme)`).
- [ ] **`SkillMeterDisplay.cs`**: Delete `Performance.SkillMeterValueStyle=font` and `Performance.SkillValueFontFamily/Size` (keep `_font` fallback only when `_backgroundTexture == null`).
- [ ] **`ResultScreenRenderer.cs` & `ResultStage.cs`**: Delete `Result.PanelStyle=text`, `DrawModelText`, `DrawPreview`, `DrawValue`, all text-panel-only `Result.*` resolvers, and unused `_titleResultFont`/`_artistResultFont` loading.
- [ ] Update `DTXMania.Test/UI/NxScreenParityTests.cs` (remove deleted CX toggle assertions; verify Neon resolves NX defaults except kept exceptions), `CxNeonPackTests.cs`, `TexturePathTests.cs`, and prune/update tests for the deleted CX paths (`SongStatusPanelLogicTests`, `SongStatusPanelNumberFontTests`, `SongTransitionStageLogicTests`, `ComboDisplayGlyphTests`, `PerformanceStageThemeResolverTests`, `LanesPlayfieldConcreteTests`, `SkillMeterDisplayLogicTests`, `ResultScreenRendererThemeLayoutTests`, `ResultScreenRendererTests`).
- [ ] **Recapture all 5 CX Neon screenshots after Step 4** and assert they are **pixel-identical** to the Step 3 baseline captures (proving the dead-code deletions changed zero Neon pixels).

### 5. Failed-Run E2E Fact & `GALAXY WAVE JPN` Regression Check

- [ ] **`DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs`**: Add a `bool noFail = true` parameter to `Build` (`E2EFixtureBuilder.cs:361` currently hardcodes `NoFail = "True"`).
- [ ] **`DTXMania.E2E/GameplayAutoPlaySmokeTests.cs`**: Add **one** `[Fact]` (picked up automatically by both the existing `--filter` and the Windows `Category=E2E` job) that builds a fixture with `enableAutoPlayLanes: false`, `noFail: false`, and `drumNoteTailBars: 4` (6 base + 12 tail = 18 notes; 48 life ÷ 3 per miss = 16 misses guarantees a savable failure per `GaugeManager.cs:41–46, 185–196` and `PerformanceSummary.cs:139–144`), waits for Result + `ScoreSaveStatus == "Saved"`, captures the Failed Result screenshot, and asserts via `LoadPersistenceEvidenceAsync` (`PlayCount == 1`, `ClearCount == 0`, `Failed` history entry, `ProgressBar` persisted, and `BestScore`/`BestRank`/`HighSkill`/`MaxCombo` still `0`). *(First-clear-after-failure and positive-scoring-failure-against-seeded-bests are verified against real SQLite in Step 1's `SongScoreStoreSkillSaveTests`; multi-launch NoFail clears on a shared root are already covered by `GameplaySmoke_ShouldPersistIndependentSpeedBucketsAndReuseBucketAcrossPitches`.)*

---

## E2E Acceptance Criteria (MCP)

All verification is automated via MCP/CLI tools on a single platform (macOS; all changes are shared MonoGame/C# + `skingen` assets), with zero manual human QA steps.

### 1. Asset Pipeline, Unit & Static Gates

- [ ] `python3 -m unittest discover -s tools/skingen -p "test_*.py"` passes (including C#↔Python palette parity, manifest-sheet `_compose_actual_recipe` checks, and direct 10-capsule colour assertions on composed `7_longnotes.png`).
- [ ] `python3 tools/skingen/skingen.py validate` passes with zero errors.
- [ ] `python3 -m unittest discover -s tools/sfxgen -p "test_*.py"` and `python3 tools/sfxgen/sfxgen.py validate` pass unchanged.
- [ ] `dotnet test DTXMania.Test/DTXMania.Test.csproj` passes with zero failures (including `NxScreenParityTests`, `CxNeonPackTests`, imported-row rank preservation & positive-scoring failure in `SongScoreStoreSkillSaveTests`, `IsNewRecord == false` in `ResultScreenModelTests`, fail-cue selection/silence in `ResultStageTests`, effective-skin `ResolvePath` isolation for `ResultPlateFailed` in `ResultScreenRendererTests`, and `NxResultGlyphs.SelectPlayerNameFont` tests for Orbitron + non-Orbitron fallback).
- [ ] `dotnet format --verify-no-changes` passes cleanly.

### 2. Visual Parity & Deletion Invariance via MCP Screenshots (CX Neon vs. HPA-734 Mockup)

Launch the game in an isolated sandbox (`DTXMANIA_APPDATA_ROOT`) with the bundled CX Neon skin (`SkinPath=Default`) and drive it via the game MCP (`game_launch` / `game_send_key` / `game_change_stage` / `game_get_state` / `game_screenshot`) — or `DTXMania.E2E` `JsonRpcGameClient.TakeScreenshotBase64Async` — capturing all five screens at Step 3 (and confirming pixel-identical recaptures after Step 4) against the **"CX NEON AFTER"** column of `hpa-734-neon-nx-parity-mockup.png`:

- [ ] **Song Select screenshot:** Console-font difficulty row above the panel with selected difficulty in accent colour (no in-cell difficulty names, no `"ADf ANCED"` corruption); 9-bar NX note graph with 64-section progress strip on left; BPM/TIME plate at NX position with values seated cleanly in the wells; undimmed list backdrop; white BOX/BACK/RANDOM titles with NX comment bar; bitmap `1/3` item counter; kept list x `701/709` and header band behind the list.
- [ ] **Loading (SongTransition) screenshot:** Large Orbitron `6_LevelNumber` level with visible decimal dot at NX position; plate at `y=102`; edged title; artist at `y=360`; centered tilted jacket.
- [ ] **Gameplay screenshot:** Visible chips and lane tints in the NX lane palette and NX column order; full-size NX combo right of the lanes (verify 2-, 3-, and 4-digit combos clear Neon's right frame and gauge bar); `GUEST` in Orbitron in the skill panel's top band; crisp `SPEED` badge at gauge right end; NX section progress bar; bitmap numerals on the skill meter.
- [ ] **Result, Cleared screenshot:** Shared caption-free `7_SkillPanel.png` with NX bitmap numerals, Orbitron `GUEST`, difficulty badge + level with zero caption collision, achievement/MAX badge, bare tilted jacket with title/artist below, no PLAY/SCORE SAVE box at default speed, and Neon's plate + rank badge positions.
- [ ] **Result, Failed screenshot** (captured from Step 5's failed-run E2E fact): Neon `FAILED` plate in the plate slot (no small red serif text), rank `F`, and no `NEW` (`8_New Record.png`) badge visible. (Fail-cue silence vs. `Sounds/Stage failed.ogg` selection is asserted in `ResultStageTests`, since screenshots cannot verify audio playback.)

### 3. NX Skin Regression Check via MCP Screenshots (`GALAXY WAVE JPN`)

- [ ] Launch the game with `GALAXY WAVE JPN` in Lanes mode and capture MCP `game_screenshot` frames of **Song Select**, **Loading**, **Gameplay**, and **Cleared Result**. Compare against pre-PR baseline screenshots to confirm visual parity and zero Neon art leakage (specifically verifying Neon's removed `7_JacketPanel.png`, new `5_skill number on gauge etc.png`, and updated shared sheets do not alter `GALAXY WAVE JPN`).
- [ ] External-skin isolation for `ScreenResult Failed.png` (external file absent while bundled Neon file is present -> text fallback, no Neon plate inheritance) is verified by unit test in `ResultScreenRendererTests`.

### 4. Automated E2E Execution (Single Platform)

- [ ] Run out-of-process E2E suites on macOS (including the new failed-run `[Fact]` in `GameplayAutoPlaySmokeTests`):
  ```sh
  DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj \
    dotnet test DTXMania.E2E/DTXMania.E2E.csproj \
    --filter "FullyQualifiedName~DefaultSkinFirstRunSmokeTests|FullyQualifiedName~GameplayAutoPlaySmokeTests"
  ```
