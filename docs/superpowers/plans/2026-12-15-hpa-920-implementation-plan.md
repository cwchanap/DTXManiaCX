# [HPA-920] Implementation Plan: Revisit EF Core and SQLite Major Holds

**Design spec:** [docs/superpowers/specs/2026-12-15-hpa-920-design.md](../specs/2026-12-15-hpa-920-design.md)
**Linear issue:** [HPA-920](https://linear.app/cwchanap/issue/HPA-920/maintenance-revisit-ef-core-and-sqlite-major-holds-at-the-next-net) (parent: [HPA-913](https://linear.app/cwchanap/issue/HPA-913/tracking-dependabot-major-upgrade-plan-by-project))
**Branch / PR:** `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` (single PR, opened as draft)

All work lands in **one PR**. Follow YAGNI and KISS: no dual-targeting, no legacy compatibility shims, no new migration layer or test harness, no unrelated package sweeps, and no bulk Dependabot unignores.

**Execution order:** run focused local checks → dispatch the draft trial on desktop CI → choose **Go** or **Retain** from the real macOS/Windows results → verify the final head separately and link both SHAs in `HPA-920` when they differ.

---

## 1. Baseline Audit & YAGNI Check on `Microsoft.EntityFrameworkCore.Tools`

- [ ] Record the baseline `main` commit SHA, local OS, and installed .NET SDKs (`dotnet --list-sdks`), confirming `.NET 11.0.101` (or latest `11.0.x`) is available locally or via CI.
- [ ] Inspect `.github/dependabot.yml` (`:12–23, 32–38`) and confirm the exact `version-update:semver-major` ignore entries for `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.Tools`, and `Microsoft.Data.Sqlite` (plus the four sibling ignores from commit `c4c504fd`).
- [ ] Confirm the `Microsoft.EntityFrameworkCore.Tools` YAGNI audit:
  - Only `DTXMania.Game/DTXMania.Game.Mac.csproj:47` and `DTXMania.Game/DTXMania.Game.Windows.csproj:34` reference `Microsoft.EntityFrameworkCore.Tools`, with no `Migrations/`, design-time factory, or `dotnet ef` consumer in source or scripts.
  - Re-verify before editing: if still unused, remove `Microsoft.EntityFrameworkCore.Tools` in Section 3 (and remove its ignore entry in Section 5); if a consumer is discovered, upgrade it to `11.0.1` alongside the other two packages.

## 2. Retarget Solution TFMs, Test/Smoke Constants & CI Toolchain to `.NET 11` (Commit 1)

- [ ] Update `<TargetFramework>` across all 10 projects in `DTXMania.sln`:
  - `DTXMania.Game/DTXMania.Game.Windows.csproj`: `net10.0-windows` -> `net11.0-windows`
  - `DTXMania.Game/DTXMania.Game.Mac.csproj`: `net10.0` -> `net11.0`
  - `DTXMania.E2E/DTXMania.E2E.csproj`: `net10.0-windows7.0` -> `net11.0-windows7.0`
  - `DTXMania.Test/DTXMania.Test.csproj`, `DTXMania.Automation/DTXMania.Automation.csproj`, `DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`, `DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj`, `DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj`, `MCP/MCP.csproj`, `MCP.Tests/MCP.Tests.csproj`: `net10.0` -> `net11.0`
- [ ] Update test and smoke TFM constants so generated fixtures and debug paths match `net11.0`:
  - `DTXMania.Automation.Tests/Process/GameProcessDriverTests.cs` (`ChildTargetFramework`)
  - `DTXMania.VideoRecorder.Tests/Diagnostics/RecorderPlatformPreflightTests.cs` (`MacTargetFramework`, `WindowsTargetFramework`)
  - `DTXMania.VideoRecorder.Tests/ProgramTests.cs` (`MacGameTargetFramework`)
  - `DTXMania.E2E/RenderCliSmokeTests.cs`: extract a single `VideoRecorderTargetFramework = "net11.0"` constant and replace **all three** hardcoded `dtx-video.dll` path sites (`:30`, `:117`, `:245`) so the missing-preview case and Linux CI (`.github/workflows/build-and-test.yml:753–775`) cannot drift or hit stale `net10.0` output.
- [ ] Update CI SDK pins and hardcoded `net10.0` paths:
  - `.github/workflows/build-and-test.yml`: update `dotnet-version` (`10.0.403` -> `11.0.101`), update the CI-only `global.json` pin, and update the two macOS MMTools paths (`DTXMania.Game/bin/Debug/net10.0/runtimes/osx-arm64/MMTools` and `DTXMania.Test/bin/Debug/net10.0/runtimes/osx-arm64/MMTools`) to `net11.0`.
  - `.github/workflows/release.yml`: update `dotnet-version` and CI-only `global.json` pin to `11.0.101`.
- [ ] **Local Check A:** Build cleanly on `net11.0` before touching NuGet versions (`dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj --no-incremental` / Windows equivalent).
  - If `net11.0` itself hits an upstream blocker (e.g., MonoGame `3.8.6.1` incompatibility or missing SDK), jump directly to **Section 5b (Retain Path)**.

## 3. Upgrade EF Core & SQLite Package Family Together & Run Focused Local Checks (Commit 2)

- [ ] Bump the SQLite / EF Core package family atomically to `11.0.1`:
  - `DTXMania.Game/DTXMania.Game.Windows.csproj`: `Microsoft.EntityFrameworkCore.Sqlite` -> `11.0.1`, `Microsoft.Data.Sqlite` -> `11.0.1`, and remove `Microsoft.EntityFrameworkCore.Tools` (per Section 1 audit) or bump to `11.0.1`.
  - `DTXMania.Game/DTXMania.Game.Mac.csproj`: identical change to keep Windows/Mac package graphs in lockstep.
  - `DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj`: `Microsoft.Data.Sqlite` -> `11.0.1`.
- [ ] Restore and inspect NuGet resolution for transitive alignment (`Microsoft.Extensions.Logging >= 11.0.1`, `SQLitePCLRaw.core >= 3.0.5`, `SQLitePCLRaw.bundle_e_sqlite3 >= 3.0.5`):
  - Only bump directly conflicting `Microsoft.Extensions.*` references in `MCP/MCP.csproj` if NuGet reports a direct version downgrade/conflict (`NU1605` / `NU1107`). Do not sweep unrelated packages.
- [ ] Build with `--no-incremental` and fix any direct EF Core 11 / `Microsoft.Data.Sqlite` 11 / C# 15 compiler or analyzer diagnostics cleanly without suppressions or shims.
- [ ] **Local Check B (focused DB, config-contract, and `EF.Parameter` verification):** Run focused suites before dispatching CI:
  ```sh
  dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongDatabase|FullyQualifiedName~SongDbContext|FullyQualifiedName~SongCatalogStore|FullyQualifiedName~SongScoreStore|FullyQualifiedName~SongQuery|FullyQualifiedName~GetRecentlyPlayedNodesAsync_WhenActiveRecencyRanksAcrossPageBoundary|FullyQualifiedName~SqliteConfigStore|FullyQualifiedName~ConfigManagerSqlitePersistenceTests"
  dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj
  dotnet test MCP.Tests/MCP.Tests.csproj
  ```
  Confirm explicitly:
  - `GetRecentlyPlayedNodesAsync_WhenActiveRecencyRanksAcrossPageBoundary_ShouldOrderGloballyByActiveRecency` (`SongManagerBulkEnumerationTests.cs:1358–1372, 1414–1426`) passes on real SQLite, exercising `EF.Parameter(activeChartIds).Contains(s.ChartId)` (`SongQueryService.cs:209–215`).
  - `SqliteConfigStoreTests` (`:44, 109`) and `ConfigManagerSqlitePersistenceTests` (`:672–695`) pass, confirming v1 config round-trip, loud failure on unsupported `user_version`, and preservation of newer `user_version` and rows without overwriting.
  - `SongDatabaseSchemaVersionTests` passes: if EF Core 11 changes `GenerateCreateScript()` DDL output, inspect the exact diff and update the pinned hash (and bump `CurrentSongSchemaVersion` if physical DDL changed) without adding any migration shim.
- [ ] Run `dotnet format --verify-no-changes` and full local suites (`DTXMania.Test`, `DTXMania.Automation.Tests`, `DTXMania.VideoRecorder.Tests`, `MCP.Tests`).
  - If local Check B hits a blocking provider or native runtime defect, jump to **Section 5b (Retain Path)**.

## 4. Dispatch Draft Trial CI Across Desktop & Linux (Go / Retain Decision Gate)

Do **not** modify `.github/dependabot.yml` or live docs yet — let real macOS and Windows CI results decide **Go** vs. **Retain**.

- [ ] Push the trial candidate commits (Commits 1–2) to `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` and record `trial_sha`.
- [ ] Trigger `.github/workflows/build-and-test.yml` via `workflow_dispatch` on the draft branch (`.github/workflows/build-and-test.yml:4–16`).
- [ ] Inspect all four CI jobs for `trial_sha`:
  - `build-and-test-macos` — Game.Mac build, bundled FFmpeg checks, `DTXMania.Test`, `DTXMania.Automation.Tests`, `DTXMania.VideoRecorder.Tests`.
  - `build-and-test-windows` — `dotnet format --verify-no-changes`, Windows build, `DTXMania.Test`, `DTXMania.Automation.Tests`, `DTXMania.VideoRecorder.Tests`, and `E2E-Support` (including `RecorderConfigCompatibilityTests`).
  - `gameplay-e2e-windows` — Desktop launch, `songs.db` / `config.db` initialization, selected-title assertion (`DefaultSkinFirstRunSmokeTests.cs:130–147`), persisted score rows (`GameplayAutoPlaySmokeTests.cs:539–557`), and HPA-797 screenshot tour.
  - `render-linux-ubuntu` — DesktopGL headless render smoke across all three `RenderCliSmokeTests` outcomes (`.github/workflows/build-and-test.yml:753–775`).
- [ ] **Decision Gate:**
  - If all four jobs pass (or only an actionable in-scope fix is needed and re-verified), proceed to **Section 5a (Go Path)**.
  - If macOS, Windows, or Linux hits a hard upstream blocker (e.g., Windows-only `SQLitePCLRaw` native failure, MonoGame runtime defect, or broken `.NET 11` SDK), proceed to **Section 5b (Retain Path)**.

## 5. Apply Policy Outcome Based on Desktop Results

### 5a. Go Path (Trial Passed on Both Desktops & Linux)

- [ ] Update `.github/dependabot.yml`:
  - If `Microsoft.EntityFrameworkCore.Tools` was removed in Section 3, remove its ignore entry from `.github/dependabot.yml`.
  - For still-TFM-coupled packages (`Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.Data.Sqlite`, and any remaining untouched runtime-coupled holds), **keep** their `update-types: ["version-update:semver-major"]` rules (these block future unmergeable `12.x` majors while `dotnet-minor-and-patch` already allows `11.0.x` minor/patch bumps) and update the inline revisit comment to record the validated `.NET 11` / `11.0.1` upgrade and next retarget gate (`net12.0`), unless the maintainer explicitly asks to propose future majors independently.
  - Zero bulk unignores and zero security-alert dismissals.
- [ ] Update live framework documentation references from `.NET 10` / `net10.0` to `.NET 11` / `net11.0` (leaving historical `docs/proposals/`, `docs/superpowers/`, `docs/evidence/`, and `docs/verification/` files untouched):
  - `Readme.md`, `CLAUDE.md`, `AGENTS.md`, `justfile`, `MCP/README.md`, `docs/video-recorder/macos-obs-setup.md`, `docs/video-recorder/windows-obs-setup.md`, `docs/video-recorder/linux-offline-render.md`.
- [ ] Run local final checks:
  ```sh
  dotnet format --verify-no-changes
  dotnet test DTXMania.Test/DTXMania.Test.csproj
  dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj
  dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj
  dotnet test MCP.Tests/MCP.Tests.csproj
  ```

### 5b. Retain Path (Upstream Blocker on Local or Desktop CI)

- [ ] Preserve `trial_sha` and the exact failing job URL / error diagnostic as evidence for `HPA-920`.
- [ ] Revert the **entire** `.NET 11` trial cleanly back to `.NET 10` LTS (EOS Nov 14, 2028 — identical to `.NET 11` STS):
  - All 10 `.csproj` TFMs (`net10.0` / `net10.0-windows` / `net10.0-windows7.0`)
  - All test/smoke TFM constants (`GameProcessDriverTests.cs`, `RecorderPlatformPreflightTests.cs`, `ProgramTests.cs`, and all three sites in `RenderCliSmokeTests.cs`)
  - `.github/workflows/build-and-test.yml` and `.github/workflows/release.yml` SDK pins and `net10.0` MMTools paths
  - All `11.0.1` SQLite / EF Core (and any transitive `Microsoft.Extensions.*`) package bumps
  - Any live docs or `.github/dependabot.yml` edits if any had been made
- [ ] If Section 1 proved `Microsoft.EntityFrameworkCore.Tools` is dead code on `net10.0`, remove `Microsoft.EntityFrameworkCore.Tools` from both Game `.csproj` files and remove its ignore entry from `.github/dependabot.yml` (so only the two active SQLite/EF Core packages remain held).
- [ ] Update the inline revisit comment above the retained ignore entries in `.github/dependabot.yml` to state the exact blocker, `trial_sha`, date, and concrete unblock gate (e.g., `.NET 12 LTS` or specific upstream release).
- [ ] Verify the retained head locally (`dotnet format --verify-no-changes`, `DTXMania.Test`, `DTXMania.Automation.Tests`, `DTXMania.VideoRecorder.Tests`, `MCP.Tests`).

## 6. Final-Head CI Verification & Linear Evidence Recording

Execute all checks via MCP tools (zero human QA checks):

- [ ] Push the final Go or Retain commits to `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` and record `final_sha`.
- [ ] Dispatch `.github/workflows/build-and-test.yml` (`workflow_dispatch`) on `final_sha` and verify all four jobs pass:
  - `build-and-test-macos` — PASS (Game.Mac build, FFmpeg check, `DTXMania.Test`, `Automation.Tests`, `VideoRecorder.Tests`)
  - `build-and-test-windows` — PASS (`dotnet format --verify-no-changes`, build, `DTXMania.Test`, `Automation.Tests`, `VideoRecorder.Tests`, `E2E-Support` incl. `RecorderConfigCompatibilityTests`)
  - `gameplay-e2e-windows` — PASS (primary DB hydration/persistence proof: selected-title check in `DefaultSkinFirstRunSmokeTests.cs:130–147` and persisted score rows in `GameplayAutoPlaySmokeTests.cs:539–557`)
  - `render-linux-ubuntu` — PASS (all three `RenderCliSmokeTests` outcomes)
- [ ] **Supplemental screenshot check (optional layout check; no UI mock-up on `HPA-920`):** Download `hpa-797-tour/04-song-select.png` from the `gameplay-e2e-windows` artifact via GitHub MCP and inspect for Song Select layout sanity (no clipping, overlap, or error overlay).
- [ ] Verify `git diff main -- .github/dependabot.yml` contains only scoped, justified changes (no bulk unignores and no security-alert dismissals).
- [ ] Update the draft PR description and post a concise evidence summary on Linear issue `HPA-920` (via Linear MCP) recording:
  - Both `trial_sha` (with its CI run URL) and `final_sha` (with its CI run/job URLs) whenever the SHAs differ
  - Pass/skip counts for CI suites and local `MCP.Tests`
  - Confirmed `songs.db` rebuild/reopen + `EF.Parameter` query + `config.db` round-trip/unsupported-version preservation results
  - Primary E2E DB assertions (`DefaultSkinFirstRunSmokeTests`, `GameplayAutoPlaySmokeTests`) and supplemental screenshot check result
  - Final Go or Retain decision and next retarget gate
