# HPA-1121 Implementation Plan: Grade results with NX's rank table

- **Linear:** [HPA-1121](https://linear.app/cwchanap/issue/HPA-1121/grade-results-with-nxs-rank-table-77percent-shows-b-nx-gives-a)
- **Spec:** [../specs/2026-12-18-hpa-1121-design.md](../specs/2026-12-18-hpa-1121-design.md)
- **Branch:** `jack65786656/hpa-1121-grade-results-with-nxs-rank-table-77`
- **Scope:** one PR. Implementer Sonnet, reviewer Opus, per the usual orchestrator flow.

## Single-PR checklist

Use TDD for each task: change or add the tests first, watch them fail, then change the code.

### Task 1 — The rank function (`DTXMania.Game/Lib/Song/Entities/SongScore.cs`)

- [ ] Add `RankIndex(double achievementRate)`, `RankString(int rankIndex)` (0–6, `"---"` otherwise) and `[NotMapped] BestRankIndex => RankIndex(BestAchievementRate)`, exactly as in the spec.
- [ ] Delete `NormalizeRankPercentage`, `ComputeRankIndex`, `RankMultiplier`, `RunRankBucket`, `RankName` and the legacy `UpdateScore`. Stop copying `BestRank` in `Clone`. Keep the `BestRank` property with the comment `Unused since HPA-1121; drop at the next songs.db schema bump.`
- [ ] `DTXMania.Test/Song/SongScoreTests.cs`: replace the bucket, `RankName` and `UpdateScore` tests with:
  - A `RankIndex` theory for every boundary, at the value and just below it: 95.00→0, 94.99→1, 80.00→1, 79.99→2, 73.00→2, 72.99→3, 63.00→3, 62.99→4, 53.00→4, 52.99→5, 45.00→5, 44.99→6. Also 77.00→2, 100→0, 0→6, -5→6, 150→0, NaN→6 and ±∞→6.
  - The display-rounding cases: 72.995 is shown as 73.00, so it is A (2). Keep the comma-culture test. Keep the binary-rounding-near-boundary test, with its values moved to the new thresholds.
  - A `RankString` theory for 0..6 plus 7 and -1 → `"---"`.
  - `BestRankIndex_ShouldRankBestAchievementRate_NotBestRank`: BestRank = 70, BestAchievementRate = 77 gives 2.
  - The `Clone` test no longer expects `BestRank` to be normalized.

### Task 2 — Result screen

- [ ] `ResultScreenModel.cs`: remove `ResultRank.F`. `ComputeRank` becomes `(ResultRank)SongScore.RankIndex(playingSkill)`. `GetRankLabel` becomes `SongScore.RankString((int)rank)`.
- [ ] `ResultScreenRenderer.cs`: drop the `ResultRank.F` cases in `GetRankTexturePath` and `GetRankBackgroundPath`.
- [ ] `TexturePath.cs`: delete `ResultRankF` and its entry in `GetAllTexturePaths`.
- [ ] Tests:
  - `ResultScreenModelTests`: rank theory on the new table, including `77.00 → A, "A"`. Rename `Create_ShouldComputeCXRankFromPlayingSkill` to say NX. The test for just below 50 becomes 44.99 → E.
  - `ResultScreenRendererTests`: delete `Load_FRankModel_ShouldLoadFBadgeAndEBackground`. The inline case `0.0 → ResultRankF` becomes `ResultRankE`.
  - `ResultScreenRendererWarningTests`: use `ResultRankE` as the missing badge.
  - `TexturePathTests`: drop the F asserts.

### Task 3 — Score writes (`SongScoreStore.UpdateScoreAsync`)

- [ ] Delete the `normalizedRunRank`/`normalizedBestRank`/`score.BestRank` block.
- [ ] Remove `score.BestAchievementRate = summary.PlayingSkill` from the `newSkillRecord` block. Add `if (summary.PlayingSkill > score.BestAchievementRate) score.BestAchievementRate = summary.PlayingSkill;` with the NX HiSkill comment from the spec. `HighSkill` and `ProgressBar` keep their current rule.
- [ ] History line: `var rank = SongScoreEntity.RankString(SongScoreEntity.RankIndex(summary.PlayingSkill));`.
- [ ] `SongScoreStoreSkillSaveTests`:
  - Turn the `BestRank` asserts into `BestAchievementRate` asserts.
  - A 77.00% run writes a history line containing `(A: 77.00)` and gives `BestRankIndex == 2`.
  - A worse run keeps the higher rate and its history line shows the run's own rank.
  - A level-0 chart run still records its rate (it used to stay 0).
  - A row seeded with BestRank = 90 and a lower rate is ranked from the rate.

### Task 4 — NX import

- [ ] `NxScoreIniParser`: `BestAchievementRate = GetDouble(hiSkill, "PlaySkill")`. Remove the `BestRankOrdinal` line.
- [ ] `NxScoreData`: delete `BestRankOrdinal`. Correct the comment on `BestAchievementRate` to `[HiSkill.Drums] PlaySkill`.
- [ ] `NxScoreImporter`: delete `MapNxRankToBucket` and the `BestRank` merge. Move `BestAchievementRate` out of the `BestScore` block to `score.BestAchievementRate = Math.Max(score.BestAchievementRate, data.BestAchievementRate);`. Update the comment there.
- [ ] Tests:
  - `NxScoreIniParserTests`: the rate comes from `[HiSkill.Drums]`. Use an inline ini where `HiScore` and `HiSkill` have different `PlaySkill` values. Drop the ordinal asserts.
  - `NxScoreImporterTests`: delete the ordinal→bucket theory. Add `Import_ShouldShowTheRankNxShowed`, which imports each fixture ini and asserts `BestRankIndex` equals that ini's `BestRankDrums` (`full` → 2/A at 77.74, `ext` → 1, `mas` → 1). Also add a test that a lower NX rate never lowers a higher CX rate.
  - `SongManagerNxImportTests` and `ConfigStageNxImportTests` keep passing unchanged. Their `BestRankDrums=` ini lines become ignored data.

### Task 5 — Song select and filter

- [ ] `SongStatusPanel.cs` (around line 1598): `int rankIndex = score.BestRankIndex;` with the comment `0–6: SS through E (NX ERANK)`.
- [ ] `SongBarRenderer.cs` (around line 363): `score.BestRankIndex <= 2 ? ClearStatus.Clear : ClearStatus.Failed`.
- [ ] `SongListFilterService.cs`: `anyCleared = scores.Any(s => s.PlayCount > 0 && s.ClearCount > 0)`. Delete `ClearedRankThreshold`.
- [ ] `SongListNode.PopulatePlayHistoryFromCharts`: stop copying `BestRank`. Update the XML summary.
- [ ] Tests:
  - `SongStatusPanelLogicTests`: seed `BestAchievementRate`. Add one test where BestRank = 70 and the rate is 77.00, and the panel draws icon column 2.
  - `SongBarRendererLogicTests` / `SongBarRendererSpeedLogicTests`: seed rates. The lamp is Clear at 73.00 and Failed at 72.99. FC still wins.
  - `SongListFilterServiceTests`: delete `PlayedStatusCleared_WithRankBasedClearAndNoClearCount_ShouldStillWork` and the sub-bucket/ordinal test. Keep the ClearCount test. Add a test that a played chart with ClearCount 0 and a 99% rate is not cleared.
  - `SongFilterCriteriaTests`, `SongListNodePlayHistoryTests`, `SongListNodeExtendedTests`: drop the asserts that `BestRank` is copied. Seed `ClearCount` where a test expects "cleared".
  - Leave tests that only round-trip the column (`SongCatalogStoreBulkImportTests`, `SongDatabaseSchemaVersionTests`, `SongDbSeeder`) as they are. The column still exists.

### Task 6 — Remove the F badge from the System pack

- [ ] `tools/skingen/generate_source.py`: remove the `8_rankF.png` row from `rank_map`.
- [ ] `tools/skingen/descriptors.json` and `tools/skingen/manifest.json`: remove the `Graphics/8_rankF.png` entries.
- [ ] `git rm tools/skingen/source/8_rankF.png System/Graphics/8_rankF.png`.
- [ ] Run `python3 tools/skingen/skingen.py prompts` to regenerate `PROMPTS.md`. Do not run `generate_source.py`.
- [ ] `rg -n "rankF|ResultRank\.F|RunRankBucket|NormalizeRankPercentage|ComputeRankIndex|MapNxRankToBucket|BestRankOrdinal" --glob '!DTXManiaNX/**' --glob '!docs/**'` returns nothing.

### Task 7 — E2E: a 77% run grades A everywhere

- [ ] `DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs`:
  - Add `BuildRankFixture(runRoot, repoRoot, apiPort)`, following the `BuildTypographyFixture` pattern.
  - Its chart has 77 BD chips (channel 13) and then 23 SN chips (channel 12), with every SN chip after the last BD chip.
  - AutoPlay is on only for the BD lane (lane 5 in the LC, HH, LP, SN, HT, BD… order; confirm against `AutoPlay.{lane}` handling).
  - `SeedConfigDatabase` takes the AutoPlay lane set. Existing `Build` callers pass all lanes or none, so their behaviour does not change.
- [ ] New `DTXMania.E2E/GameplayRankSmokeTests.cs`, `[Trait("Category", "E2E")]`, test `GameplayRank_77PercentRun_ShouldGradeAOnResultHistoryAndSongSelect`:
  1. Launch → Title → Enter → SongSelect → Enter → Performance → wait for Result with `ScoreSaveStatus == "Saved"`. Reuse the `E2EStageHelpers` / `GameplayAutoPlaySmokeTests` helpers.
  2. Assert the Result telemetry: `PerfectCount == 77`, `MissCount == 23`, `TotalNotes == 100`. If the game's judging of auto chips gives a different rate, adjust the BD/SN split so the run lands on exactly 77.00%, and record why in the fixture comment.
  3. `CaptureRequiredScreenshotAsync(..., "result-rank.png")`.
  4. Read songs.db, using the same evidence reader as the speed-bucket test. Assert one DRUMS row with `BestAchievementRate` within 0.001 of 77.00, and its newest history line contains `(A: 77.00)`.
  5. Return to SongSelect, wait until it settles, then `CaptureRequiredScreenshotAsync(..., "songselect-rank.png")`.
  6. Shut the game down. Set that row's `BestRank = 70` with `Microsoft.Data.Sqlite`, to simulate a row the old code graded B. Relaunch on the same run root (as the speed-bucket test does). Reach SongSelect with no new play, assert PlayCount is still 1, and `CaptureRequiredScreenshotAsync(..., "songselect-regraded.png")`.
  7. On failure, dump artifacts with `E2EArtifactWriter`. On success, copy `songs.db` into the artifacts.

### Task 8 — Verify and open the PR

- [ ] Run every command in the acceptance section below and fix what fails.
- [ ] `git diff main -- DTXMania.Game/Lib/Song/Entities/SongDatabase.cs` shows no change to `CurrentSongSchemaVersion`.
- [ ] Commits follow Conventional Commits, e.g. `fix: grade ranks with the NX table (HPA-1121)`.

## E2E acceptance criteria (agent-executed, macOS only)

This is shared logic, so one platform is enough. Every check is run by the agent. The E2E harness drives the game over the same GameApi JSON-RPC (`getState`, `sendKey`, `takeScreenshot`) that the `dtxmania` MCP tools use. No check needs a human.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Every boundary unit-tested | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongScoreTests\|FullyQualifiedName~ResultScreenModelTests"` | Green. The `RankIndex` theory covers 95/80/73/63/53/45, each at the value and just below. |
| A2 | 77.00% shows A on Result and in the history line | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~GameplayRankSmokeTests"` | Green: 77 Perfect / 23 Miss, rate 77.00, history line `(A: 77.00)`. |
| A3 | 77.00% shows A on Result (visual) | The agent opens `TestResults/e2e/**/result-rank.png` | The rank badge is the **A** art, and the achievement figure reads 77.00. There is no F or B badge. |
| A4 | 77.00% shows A in song select (visual) | The agent opens `songselect-rank.png` | The status panel cell for the fixture chart shows the **A** rank icon and 77.00%. The song bar shows the Clear lamp. |
| A5 | An existing row at 77% shows A without a new play; no wipe | The agent opens `songselect-regraded.png`; the A2 test asserts PlayCount stays 1 after the relaunch | After `BestRank` was forced to 70 and the game relaunched on the same songs.db, the cell still shows **A** and the play is still there. |
| A6 | Imported NX scores keep their NX rank | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~NxScore\|FullyQualifiedName~NxImport"` | Green. `Import_ShouldShowTheRankNxShowed` matches each fixture's `BestRankDrums`. |
| A7 | The "Cleared" filter is correct | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongListFilterService\|FullyQualifiedName~SongBarRenderer\|FullyQualifiedName~SongStatusPanel"` | Green. Charts with ClearCount > 0 are listed. Played charts with no clear are hidden, whatever their rate. |
| A8 | No songs.db wipe | `git diff main -- DTXMania.Game/Lib/Song/Entities/SongDatabase.cs` and the `SongDatabaseSchemaVersionTests` suite | No version change, and the suite is green. A5 also shows the row survives a relaunch. |
| A9 | No regressions; the System pack is still valid | `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj`, `dotnet test DTXMania.Test/DTXMania.Test.csproj`, `python3 -m unittest discover -s tools/skingen -p "test_*.py"`, `python3 tools/skingen/skingen.py validate`, and the existing `Category=E2E` gameplay smoke | All green. `validate` reports no missing assets. |
