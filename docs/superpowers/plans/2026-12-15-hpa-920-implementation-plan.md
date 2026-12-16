# [HPA-920] Implementation Plan: Revisit EF Core and SQLite Major Holds

**Design spec:** [docs/superpowers/specs/2026-12-15-hpa-920-design.md](../specs/2026-12-15-hpa-920-design.md)
**Linear issue:** [HPA-920](https://linear.app/cwchanap/issue/HPA-920/maintenance-revisit-ef-core-and-sqlite-major-holds-at-the-next-net) (parent: [HPA-913](https://linear.app/cwchanap/issue/HPA-913/tracking-dependabot-major-upgrade-plan-by-project))
**Branch / PR:** `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` (single PR, opened as draft)

All work lands in **one PR**. Follow YAGNI and KISS: no dual-targeting, no legacy compatibility shims, no unrelated package sweeps, and no bulk Dependabot unignores.

---

## 1. Baseline Audit & YAGNI Check on `Microsoft.EntityFrameworkCore.Tools`

- [ ] Record the baseline `main` commit SHA, local OS, and installed .NET SDKs (`dotnet --list-sdks`), confirming `.NET 11.0.101` (or latest `11.0.x`) is available locally or via CI.
- [ ] Inspect `.github/dependabot.yml` and confirm the exact ignore entries for `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.Tools`, and `Microsoft.Data.Sqlite` (plus the four sibling ignores from commit `c4c504fd`).
- [ ] Audit repository usage of `Microsoft.EntityFrameworkCore.Tools` and EF migrations (`dotnet ef`, `IDesignTimeDbContextFactory`, `Migrations/`, `Database.Migrate`):
  - Confirm whether any production code, script, `justfile`, or test uses `Microsoft.EntityFrameworkCore.Tools`.
  - If **unused** (expected after `HPA-795` moved `songs.db` solely to `EnsureCreatedAsync` + `PRAGMA user_version`), plan to **remove** `Microsoft.EntityFrameworkCore.Tools` from `DTXMania.Game.Windows.csproj` and `DTXMania.Game.Mac.csproj` and remove its ignore entry from `.github/dependabot.yml`.
  - If **used**, plan to upgrade it to `11.0.1` alongside `Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.Data.Sqlite` (and add `Microsoft.EntityFrameworkCore.Design` only if a CLI command requires it under EF Core 11's breaking change).

## 2. Retarget Solution TFMs & CI Toolchain to `.NET 11` (Commit 1 of Implementation)

- [ ] Update `<TargetFramework>` across all 10 projects in `DTXMania.sln`:
  - `DTXMania.Game/DTXMania.Game.Windows.csproj`: `net10.0-windows` -> `net11.0-windows`
  - `DTXMania.Game/DTXMania.Game.Mac.csproj`: `net10.0` -> `net11.0`
  - `DTXMania.E2E/DTXMania.E2E.csproj`: `net10.0-windows7.0` -> `net11.0-windows7.0`
  - `DTXMania.Test/DTXMania.Test.csproj`, `DTXMania.Automation/DTXMania.Automation.csproj`, `DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`, `DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj`, `DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj`, `MCP/MCP.csproj`, `MCP.Tests/MCP.Tests.csproj`: `net10.0` -> `net11.0`
- [ ] Update test and smoke TFM constants so generated fixtures and debug paths match `net11.0`:
  - `DTXMania.Automation.Tests/Process/GameProcessDriverTests.cs` (`ChildTargetFramework`)
  - `DTXMania.VideoRecorder.Tests/Diagnostics/RecorderPlatformPreflightTests.cs` (`MacTargetFramework`, `WindowsTargetFramework`)
  - `DTXMania.VideoRecorder.Tests/ProgramTests.cs` (`MacGameTargetFramework`)
  - `DTXMania.E2E/RenderCliSmokeTests.cs` (extract a `VideoRecorderTargetFramework = "net11.0"` constant replacing the two hardcoded `net10.0` path segments)
- [ ] Update CI SDK pins and hardcoded `net10.0` paths:
  - `.github/workflows/build-and-test.yml`: update `dotnet-version` (`10.0.403` -> `11.0.101`), update the CI-only `global.json` pin, and update the two `DTXMania.Game/bin/Debug/net10.0/runtimes/osx-arm64/MMTools` and `DTXMania.Test/bin/Debug/net10.0/runtimes/osx-arm64/MMTools` paths to `net11.0`.
  - `.github/workflows/release.yml`: update `dotnet-version` and CI-only `global.json` pin to `11.0.101`.
- [ ] Verify clean build on `net11.0` before touching NuGet package versions (`dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj --no-incremental` / Windows equivalent).
  - **Go/No-Go Check A:** If `net11.0` itself fails due to an upstream blocker (e.g., MonoGame `3.8.6.1` incompatibility or missing CI SDK), jump directly to **Section 5 (No-Go Retain Fallback)**.

## 3. Upgrade EF Core & SQLite Package Family Together (Commit 2 of Implementation)

- [ ] Bump the SQLite / EF Core package family atomically to `11.0.1`:
  - `DTXMania.Game/DTXMania.Game.Windows.csproj`: `Microsoft.EntityFrameworkCore.Sqlite` -> `11.0.1`, `Microsoft.Data.Sqlite` -> `11.0.1`, and either remove `Microsoft.EntityFrameworkCore.Tools` (per Section 1 audit) or bump to `11.0.1`.
  - `DTXMania.Game/DTXMania.Game.Mac.csproj`: identical change to keep Windows/Mac package graphs in lockstep.
  - `DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj`: `Microsoft.Data.Sqlite` -> `11.0.1`.
- [ ] Restore and inspect NuGet resolution for transitive alignment (`Microsoft.Extensions.Logging >= 11.0.1`, `SQLitePCLRaw.core >= 3.0.5`, `SQLitePCLRaw.bundle_e_sqlite3 >= 3.0.5`):
  - Only bump directly conflicting `Microsoft.Extensions.*` references in `MCP/MCP.csproj` (if any `NU1605` / downgrade error occurs). Do not sweep unrelated packages.
- [ ] Build with `--no-incremental` and fix any direct EF Core 11 / `Microsoft.Data.Sqlite` 11 / C# 15 compiler or analyzer diagnostics cleanly without suppressions or shims.
- [ ] Run targeted database and schema tests first:
  ```sh
  dotnet test DTXMania.Test/DTXMania.Test.csproj --filter "FullyQualifiedName~SongDatabase|FullyQualifiedName~SongDbContext|FullyQualifiedName~SongCatalogStore|FullyQualifiedName~SongScoreStore|FullyQualifiedName~SongQuery|FullyQualifiedName~SqliteConfigStore"
  dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj
  ```
- [ ] Inspect `SongDatabaseSchemaVersionTests`:
  - If `GenerateCreateScript()` DDL hash is unchanged under EF Core 11, no schema version change is needed.
  - If EF Core 11 changes generated DDL output, inspect the exact diff; update the pinned hash (and bump `CurrentSongSchemaVersion` if physical DDL changed) without adding any migration shim.
- [ ] **Go/No-Go Check B:** If EF Core `11.0.1` or `SQLitePCLRaw` `3.0.5+` hits a blocking native runtime or provider defect on macOS or Windows, jump to **Section 5 (No-Go Retain Fallback)**.

## 4. Scoped Dependabot Policy Update & Live Docs Sweep (Go Path)

- [ ] Update `.github/dependabot.yml`:
  - Remove **only** the ignore entries for `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.Tools`, and `Microsoft.Data.Sqlite` (plus any `Microsoft.Extensions.*` package explicitly upgraded to `11.0.1` in Section 3).
  - Leave all untouched ignore entries intact; do **not** bulk-unignore and do **not** dismiss any security alerts.
- [ ] Update live framework documentation references from `.NET 10` / `net10.0` to `.NET 11` / `net11.0` (leaving historical `docs/proposals/`, `docs/superpowers/`, `docs/evidence/`, and `docs/verification/` files untouched):
  - `Readme.md`, `CLAUDE.md`, `AGENTS.md`, `justfile`, `MCP/README.md`, `docs/video-recorder/macos-obs-setup.md`, `docs/video-recorder/windows-obs-setup.md`, `docs/video-recorder/linux-offline-render.md`.
- [ ] Run repository-wide formatting and full local suites:
  ```sh
  dotnet format --verify-no-changes
  dotnet test DTXMania.Test/DTXMania.Test.csproj
  dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj
  dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj
  dotnet test MCP.Tests/MCP.Tests.csproj
  ```

## 5. No-Go Retain Fallback (Only If Go/No-Go Check A or B Fails)

- [ ] Revert the `net11.0` TFM, CI SDK, and `11.0.1` package edits so the repository stays cleanly on `.NET 10` LTS (EOS Nov 14, 2028 — identical to `.NET 11` STS).
- [ ] If Section 1 proved `Microsoft.EntityFrameworkCore.Tools` is dead code, still remove `Microsoft.EntityFrameworkCore.Tools` and its ignore rule (or document why it stays).
- [ ] Update the inline comment above the retained ignore entries in `.github/dependabot.yml` to state the exact blocker observed, tested date/SHA, and next unblock gate (e.g., `.NET 12 LTS` or upstream release).
- [ ] Confirm `dotnet format --verify-no-changes` and full test suites pass on `net10.0`.

## 6. Automated MCP E2E Acceptance & Evidence Recording

Execute all checks via MCP tools (zero human QA checks):

- [ ] Push commits to `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` and trigger `Build and Test` (`workflow_dispatch`) via GitHub MCP.
- [ ] Verify green CI jobs for the exact head SHA across **both platforms** (required for native `SQLitePCLRaw` bundles) plus Linux render:
  - `build-and-test-macos` — PASS (build, bundled FFmpeg check, `DTXMania.Test`, `Automation.Tests`, `VideoRecorder.Tests`, `MCP.Tests`)
  - `build-and-test-windows` — PASS (`dotnet format --verify-no-changes`, build, full Windows `DTXMania.Test` suite)
  - `render-linux-ubuntu` — PASS (DesktopGL headless render smoke)
- [ ] Verify single-platform E2E gameplay & DB hydration smoke (`gameplay-e2e-windows` — PASS), proving fresh `songs.db` + `config.db` initialization, library scan/hydration, AutoPlay run, and score persistence.
- [ ] **Automated visual screenshot check (no mock-up on `HPA-920`):** Download the `gameplay-e2e-windows` artifact `hpa-797-tour/04-song-select.png` via GitHub MCP and inspect it to confirm `E2E AutoPlay Smoke`, navigation tabs, and status panel render cleanly with no overlap, clipping, missing rows, or startup error overlay.
- [ ] Verify `git diff main -- .github/dependabot.yml` contains only scoped, justified changes (no bulk unignores).
- [ ] Update the draft PR description and post a concise evidence summary on Linear issue `HPA-920` (via Linear MCP) recording: exact tested commit SHA, CI workflow/job URLs, test pass/skip counts, DB/schema verification results, screenshot inspection result, and the final Go or Retain decision.
