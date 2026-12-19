# HPA-1121 Implementation Plan: Grade results with NX's rank table

- **Linear:** [HPA-1121](https://linear.app/cwchanap/issue/HPA-1121/grade-results-with-nxs-rank-table-77percent-shows-b-nx-gives-a)
- **Spec:** [../specs/2026-12-18-hpa-1121-design.md](../specs/2026-12-18-hpa-1121-design.md)
- **Branch:** `jack65786656/hpa-1121-grade-results-with-nxs-rank-table-77`
- **Scope:** one PR. Implementer Sonnet, reviewer Opus, per the usual orchestrator flow.

## Single-PR checklist

Use TDD for each task: change or add the tests first, watch them fail, then change the code. The old rank helpers stay in place until Task 6. That way the solution builds and the touched suites pass at the end of every task. Each task ends with `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` and the test classes it names.

### Task 1 — Add `SongRank` and the new helpers (old code untouched)

- [ ] `DTXMania.Game/Lib/Song/Entities/Enums.cs`: add `public enum SongRank { SS = 0, S = 1, A = 2, B = 3, C = 4, D = 5, E = 6 }`, with the doc comment from the spec.
- [ ] `SongScore.cs`: add `ComputeRank(double achievementRate) -> SongRank`, `RankString(SongRank)` and `[NotMapped] SongRank BestRankGrade`, exactly as in the spec. Keep every existing rank method for now.
- [ ] `DTXMania.Test/Song/SongScoreTests.cs`: add these tests.
  - A `ComputeRank` theory for every boundary, at the value and just below it: 95.00→SS, 94.99→S, 80.00→S, 79.99→A, 73.00→A, 72.99→B, 63.00→B, 62.99→C, 53.00→C, 52.99→D, 45.00→D, 44.99→E. Also 77.00→A, 100→SS, 0→E, -5→E, 150→SS, NaN→E and ±∞→E.
  - The display-rounding case: 72.995 is shown as 73.00, so it is A.
  - A comma-culture case, matching the existing `RunRankBucket` culture test.
  - A `RankString(SongRank)` theory for SS..E, plus `(SongRank)99` → `"---"`.
  - `BestRankGrade_ShouldRankBestAchievementRate_NotBestRank`: BestRank = 70, BestAchievementRate = 77 gives A.

### Task 2 — Result screen uses `SongRank`

- [ ] `ResultScreenModel.cs`: delete the `ResultRank` enum. `Rank` becomes a `SongRank`. `ComputeRank` returns `SongScore.ComputeRank(playingSkill)`. Delete `GetRankLabel`; set `RankLabel` from `SongScore.RankString(rank)`.
- [ ] `ResultScreenRenderer.cs`: switch on `SongRank` (SS–E). Remove the F cases.
- [ ] `TexturePath.cs`: delete `ResultRankF` and its `GetAllTexturePaths` entry. The renderer was its only user.
- [ ] Tests (rename `ResultRank` to `SongRank` throughout):
  - `ResultScreenModelTests`:
    - The rank theory uses the new table, including `77.00 → A, "A"`.
    - Rename `Create_ShouldComputeCXRankFromPlayingSkill` to say NX, and make its oracle `SongScore.RankString(SongScore.ComputeRank(skill))`.
    - The test for just below 50 becomes 44.99 → E.
    - Move the unknown-value check of `GetRankLabel_WhenGivenUnknownRank_ShouldReturnPlaceholder` into the `RankString` theory.
  - `ResultScreenRendererTests`:
    - Delete `Load_FRankModel_ShouldLoadFBadgeAndEBackground`.
    - Re-point the `Load_EachRank_ShouldLoadItsBadge` inline data to the new thresholds: `80.0` is now **S**, so A uses e.g. `77.0`, and `0.0` maps to `ResultRankE`. Keep the arcade-S case on a value of 80 or more.
    - In `Load_LoadTextureFailure_ShouldNotThrow`, `PlayingSkill = 80.0` is now S (it was A). Update anything that depends on that.
  - `ResultScreenRendererWarningTests`: use `ResultRankE` (skill 0.0) as the missing badge.
  - `TexturePathTests`: drop the F asserts.

### Task 3 — Score writes (`SongScoreStore.UpdateScoreAsync`)

- [ ] Delete the `normalizedRunRank`/`normalizedBestRank`/`score.BestRank` block.
- [ ] Remove `score.BestAchievementRate = summary.PlayingSkill` from the `newSkillRecord` block. Add `if (summary.PlayingSkill > score.BestAchievementRate) score.BestAchievementRate = summary.PlayingSkill;` with the NX HiSkill comment from the spec. `HighSkill` and `ProgressBar` keep their current rule.
- [ ] History line: `var rank = SongScoreEntity.RankString(SongScoreEntity.ComputeRank(summary.PlayingSkill));`.
- [ ] Tests:
  - `SongScoreStoreSkillSaveTests`:
    - Turn the `BestRank` asserts into `BestAchievementRate` / `BestRankGrade` asserts.
    - A 77.00% run writes a history line containing `(A: 77.00)` and gives `BestRankGrade == SongRank.A`.
    - A worse run keeps the higher rate and its history line shows the run's own rank.
    - A level-0 chart run still records its rate (it used to stay 0).
    - A row seeded with BestRank = 90 and a lower rate is ranked from the rate.
  - `SongScoreStoreHighSkillTests.UpdateScoreAsync_GameSkillNotHigher_ShouldPreserveBestAchievementRate` and `AchievementRateRoundTripTests.BuildSongListFromDatabasePublicAsync_AfterLowerGameSkill_ShouldNotOverwriteBestAchievementRate` are named after the old `GameSkill > HighSkill` gate. They only pass because their lower-game-skill runs also have a lower rate.
    - Rename them and their comments around a lower **rate**.
    - Add a case with a higher rate and an equal or lower game skill. The rate must rise and `HighSkill` must not.

### Task 4 — NX import

- [ ] `NxScoreIniParser`: `BestAchievementRate = GetDouble(hiSkill, "PlaySkill")`. Remove the `BestRankOrdinal` line.
- [ ] `NxScoreData`: delete `BestRankOrdinal`. Correct the comment on `BestAchievementRate` to `[HiSkill.Drums] PlaySkill`.
- [ ] `NxScoreImporter`: delete `MapNxRankToBucket` and the `BestRank` merge. Move `BestAchievementRate` out of the `BestScore` block to `score.BestAchievementRate = Math.Max(score.BestAchievementRate, data.BestAchievementRate);`. Update that comment; it replaces the old rule that tied the rate to the best score (see the spec).
- [ ] Tests:
  - `NxScoreIniParserTests`: the rate comes from `[HiSkill.Drums]`. Use an inline ini where `HiScore` and `HiSkill` have different `PlaySkill` values. Drop the ordinal asserts.
  - `NxScoreImporterTests`, changes that replace the old rule:
    - Delete the ordinal→bucket theory (`MapsNxRankOrdinal_ShouldMapToBucket`). Remove `BestRankOrdinal = 1` from the `Mas()` data initializer.
    - Replace `UnknownRank_ShouldLeaveRankUnchanged` with `FileRankDisagreesWithHiSkill_ShouldRankFromHiSkill`. It parses an inline ini whose `BestRankDrums=0` (SS) disagrees with `[HiSkill.Drums] PlaySkill=77.00`, imports it, and asserts `BestRankGrade == SongRank.A`.
    - `FirstImport_ShouldSeedScoreAndSnapshot`: replace `BestRank == 90` / `RankString(s.BestRank) == "S"` with asserts on `BestAchievementRate` and `BestRankGrade == SongRank.S`.
    - `CxHigherScoreWithHigherNxAchievementRate_ShouldKeepCxRate`: flip to the new rule; the higher NX rate now wins even when CX has the higher score. Rename it to match.
    - `NxHigherScore_ShouldOverwriteAchievementRateAlongsideNoteStats`: the note stats still follow the higher NX score, but a lower NX rate must not overwrite CX's rate. Rename it to match.
  - `NxScoreImporterTests`, new tests:
    - `Import_ShouldShowTheRankNxShowed` imports each fixture ini and asserts that `BestRankGrade` matches that ini's `BestRankDrums`: `full` → A at 77.74, `ext` → S, `mas` → S.
  - `SongManagerNxImportTests` and `ConfigStageNxImportTests` keep passing unchanged. Their `BestRankDrums=` ini lines become ignored data.

### Task 5 — Song select and filter

- [ ] `SongStatusPanel.cs` (around line 1598): `int rankIndex = (int)score.BestRankGrade;` with the comment `sprite-sheet column 0–6: SS through E (NX ERANK)`.
- [ ] `SongBarRenderer.cs` (around line 363): `score.BestRankGrade <= SongRank.A ? ClearStatus.Clear : ClearStatus.Failed`. Add a one-line comment saying that the lamp keeps "A or better" per HPA-1121, while the Cleared filter uses `ClearCount`.
- [ ] `SongListFilterService.cs`: `anyCleared = scores.Any(s => s.PlayCount > 0 && s.ClearCount > 0)`. Delete `ClearedRankThreshold`.
- [ ] `SongListNode.PopulatePlayHistoryFromCharts`: stop copying `BestRank`. Update the XML summary.
- [ ] Tests:
  - `SongStatusPanelLogicTests`:
    - Seed `BestAchievementRate`.
    - The expected column comes from `(int)score.BestRankGrade`.
    - Add one test where BestRank = 70 and the rate is 77.00, and the panel draws icon column 2.
  - `SongBarRendererLogicTests` / `SongBarRendererSpeedLogicTests`: seed rates. The lamp is Clear at 73.00 and Failed at 72.99. FC still wins.
  - `SongStatusPanelTests`, `SongBarRendererTests` and `UIArchitectureTests` seed `BestRank = 85..92` with no rate. Where a test depends on the rank or the lamp, seed the matching `BestAchievementRate`.
  - `SongListFilterServiceTests`:
    - Delete `PlayedStatusCleared_WithRankBasedClearAndNoClearCount_ShouldStillWork` and the sub-bucket/ordinal test.
    - Keep the ClearCount test.
    - `PlayedStatusCleared_WhenFiltering_ShouldRequirePlayCountAndNonFRank`: its expected "Cleared" row uses the helper's default `clearCount: 0`. Give it `clearCount: 1` and rename the test to `...ShouldRequirePlayCountAndClear`.
    - Add a test that a played chart with ClearCount 0 and a 99% rate is not cleared.
  - `SongFilterCriteriaTests`: flip `Cleared_ClearCountZeroButRankIndicatesClear_ShouldMatch` to `Cleared_ClearCountZeroWithHighRate_ShouldNotMatch`, with ClearCount 0 and BestAchievementRate 99 → excluded.
  - `SongListNodePlayHistoryTests`, `SongListNodeExtendedTests`: drop the asserts that `BestRank` is copied.
  - Leave tests that only round-trip the column (`SongCatalogStoreBulkImportTests`, `SongDatabaseSchemaVersionTests`, `SongDbSeeder`) as they are. The column still exists.

### Task 6 — Delete the old helpers and the F badge

- [ ] `SongScore.cs`: delete `NormalizeRankPercentage`, `ComputeRankIndex`, `RankMultiplier`, `RunRankBucket`, `RankString(int)`, `RankName` and the legacy `UpdateScore`. Stop copying `BestRank` in `Clone`. Keep the `BestRank` property with the comment `Unused since HPA-1121; drop at the next songs.db schema bump.`
- [ ] `SongScoreTests`: delete the old bucket, `RankName`, `UpdateScore`, `RunRankBucket` and `Clone_ShouldNormalizeBestRankToBucket` tests. Move the binary-rounding-near-boundary case to `ComputeRank` at the new thresholds.
- [ ] `tools/skingen/generate_source.py`: remove the `8_rankF.png` row from `rank_map`.
- [ ] `tools/skingen/descriptors.json` and `tools/skingen/manifest.json`: remove the `Graphics/8_rankF.png` entries.
- [ ] `git rm tools/skingen/source/8_rankF.png System/Graphics/8_rankF.png`.
- [ ] Run `python3 tools/skingen/skingen.py prompts` to regenerate `PROMPTS.md`. Do not run `generate_source.py`.
- [ ] `rg -n "rankF|ResultRankF|\bResultRank\b|RunRankBucket|NormalizeRankPercentage|ComputeRankIndex|RankMultiplier|MapNxRankToBucket|BestRankOrdinal|RankName\b" --glob '!DTXManiaNX/**' --glob '!docs/**'` returns nothing.

### Task 7 — E2E: a 77% run grades A everywhere

- [ ] `DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs`:
  - `SeedConfigDatabase` takes the AutoPlay lane set (`IReadOnlyCollection<int>`). Existing `Build` callers pass all lanes or none, so their behaviour does not change. `NoFail=True` is already seeded for every fixture.
  - Add `BuildRankFixture(runRoot, repoRoot, apiPort)`, following the `BuildTypographyFixture` pattern.
  - It uses the bundled default skin (the `useBundledDefaultSkin` path), so `8_rankA.png` and the song select rank icons are the real art.
  - AutoPlay is on only for lane 5 (BD).
  - The chart has 77 BD chips (channel 13) packed as 16ths, then 23 SN chips (channel 12), with every SN chip after the last BD chip. The chart finishes in about 13 s.
  - Like the typography fixture, it refuses a run root that already holds databases.
- [ ] `DTXMania.E2E/Fixtures/E2EFixtureBuilderTests.cs` (`Category=E2E-Support`): `BuildRankFixture` seeds `AutoPlay.5=true` and no other AutoPlay row, `NoFail=True` and the bundled skin token. Its chart parses to 77 BD and 23 SN chips, with every SN chip after the last BD chip.
- [ ] New `DTXMania.E2E/GameplayRankSmokeTests.cs`, `[Trait("Category", "E2E")]`, test `GameplayRank_77Percent_ShouldGradeAOnResultAndSongSelect`.

  The BD-only run is **assisted**: any AutoPlay lane sets `UsedAutoPlay`, and `PerformanceSummary.IsSavable` rejects it, so it is never saved. It proves the Result screen only. Song select is proved from an unassisted 77% row that the test writes through the production score store. Do not change the save policy.

  1. **Assisted run (Result).**
     1. Launch → Title → Enter → SongSelect → Enter.
     2. Wait directly for `StageType == "Result"` with `StageCompleted`. Use `requireAutoPlay: false` for any `E2EStageHelpers` Performance wait. `AutoPlayEnabled` is only true when all 10 lanes are on, so the default waits would time out.
     3. Assert `PerfectCount == 77`, `MissCount == 23`, `TotalNotes == 100` and `ScoreSaveStatus == "NotStarted"`.
     4. If the game's judging of auto chips gives a different rate, adjust the BD/SN split so the run lands on exactly 77.00%, and record why in the fixture comment.
  2. **Result screenshot.**
     1. `WaitForResultScreenshotAsync(fixture, ...)` waits for the PNG the game writes itself once the reveal is complete (`ResultStage.TryScheduleResultScreenshot`).
     2. `CopyValidatedPngAsync(..., "result-rank.png", ...)` copies it into the artifacts, as `DefaultSkinFirstRunSmokeTests` does.
     3. Do not use `takeScreenshot` here: saving starts before the 1.15 s reveal, so an early capture can catch a half-drawn badge.
  3. Shut the game down.
  4. **Unassisted 77% row (persistence).** Open the fixture's `songs.db` in-process with `SongDatabase`, and find the fixture chart's Id by the song title. Call `new SongScoreStore(database).UpdateScoreAsync(chartId, EInstrumentPart.DRUMS, summary)` with this summary:
     - `RunId = Guid.NewGuid()`
     - `CompletionReason = SongComplete`, `ClearFlag = true`, `UsedAutoPlay = false`
     - `TotalNotes = 100`, `PerfectCount = 77`, `MissCount = 23`, `MaxCombo = 77`
     - `PlayingSkill = 77.0` and a positive `GameSkill`

     Follow `SongScoreStoreSkillSaveTests.AssertNewRunRankAsync`.
  5. Query that DRUMS row directly with `SongDbContext`. Do not use the speed-bucket test's private reader, which leaves out the instrument and the rate. Assert:
     - `BestAchievementRate` is within 0.001 of 77.00;
     - `PlayCount == 1`;
     - the newest history line contains `(A: 77.00)`.

     Then set that row's `BestRank = 70`, to simulate a row the old code graded B.
  6. **Relaunch (song select).**
     1. Relaunch against the **same** `E2EFixture` with `E2EGameLaunch.CreateClientBundle(fixture)` / `CreateOptions(fixture)`. Do not call `BuildRankFixture` again.
     2. Reach SongSelect with no new play, and wait until it settles.
     3. `CaptureRequiredScreenshotAsync(..., "songselect-regraded.png")`.
     4. After shutdown, assert the row still has `PlayCount == 1`.
  7. On failure, dump artifacts with `E2EArtifactWriter`. On success, copy `songs.db` into the artifacts.

### Task 8 — Verify and open the PR

- [ ] Run every command in the acceptance section below and fix what fails.
- [ ] `git diff main -- DTXMania.Game/Lib/Song/Entities/SongDatabase.cs` shows no change to `CurrentSongSchemaVersion`.
- [ ] Commits follow Conventional Commits, e.g. `fix: grade ranks with the NX table (HPA-1121)`.

## E2E acceptance criteria (agent-executed, macOS only)

This is shared logic, so one platform is enough. Every check is run by the agent. The E2E harness drives the game over the same GameApi JSON-RPC (`getState`, `sendKey`, `takeScreenshot`) that the `dtxmania` MCP tools use. No check needs a human.

| # | Ticket criterion | Check | Pass condition |
| -- | -- | -- | -- |
| A1 | Every boundary unit-tested | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongScoreTests\|FullyQualifiedName~ResultScreenModelTests\|FullyQualifiedName~ResultScreenRenderer"` | Green. The `ComputeRank` theory covers 95/80/73/63/53/45, each at the value and just below. |
| A2 | 77.00% shows A on Result and in the history line | `DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "FullyQualifiedName~GameplayRankSmokeTests"` | Green. The assisted run gives 77 Perfect / 23 Miss and `ScoreSaveStatus == "NotStarted"`. The unassisted row has rate 77.00 and history line `(A: 77.00)`. After the relaunch, PlayCount is still 1. |
| A3 | 77.00% shows A on Result (visual) | The agent opens `TestResults/e2e/**/result-rank.png`, the PNG the game wrote once the reveal was complete | The rank badge is the CX Neon **A** art, and the achievement figure reads 77.00. There is no F or B badge. |
| A4 | An existing row at 77% shows A in song select without a new play; no wipe | The agent opens `songselect-regraded.png` | The row's `BestRank` was forced to 70 and the game relaunched on the same songs.db. The status panel cell for the fixture chart shows the **A** rank icon and 77.00%, and the song bar shows the Clear lamp. |
| A5 | Imported NX scores keep their NX rank | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~NxScore\|FullyQualifiedName~NxImport"` | Green. `Import_ShouldShowTheRankNxShowed` matches each fixture's `BestRankDrums`. |
| A6 | The "Cleared" filter is correct | `dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongListFilterService\|FullyQualifiedName~SongBarRenderer\|FullyQualifiedName~SongStatusPanel\|FullyQualifiedName~SongScoreStore\|FullyQualifiedName~AchievementRateRoundTrip"` | Green. Charts with ClearCount > 0 are listed. Played charts with no clear are hidden, whatever their rate. |
| A7 | No songs.db wipe | `git diff main -- DTXMania.Game/Lib/Song/Entities/SongDatabase.cs` and the `SongDatabaseSchemaVersionTests` suite | No version change, and the suite is green. A4 also shows the row survives a relaunch. |
| A8 | No regressions; the System pack is still valid | `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj`, `dotnet test DTXMania.Test/DTXMania.Test.csproj`, `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support" -p:EnableWindowsTargeting=true`, `python3 -m unittest discover -s tools/skingen -p "test_*.py"`, `python3 tools/skingen/skingen.py validate`, and the existing `Category=E2E` gameplay smoke | All green. `validate` reports no missing assets. |
