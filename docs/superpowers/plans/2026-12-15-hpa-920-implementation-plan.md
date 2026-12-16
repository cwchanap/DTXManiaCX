# [HPA-920] Implementation Plan: Retain EF Core / SQLite Major Holds Until .NET 12 LTS and Remove Unused EF Tools

**Design spec:** [docs/superpowers/specs/2026-12-15-hpa-920-design.md](../specs/2026-12-15-hpa-920-design.md)
**Linear issue:** [HPA-920](https://linear.app/cwchanap/issue/HPA-920/maintenance-revisit-ef-core-and-sqlite-major-holds-at-the-next-net) (parent: [HPA-913](https://linear.app/cwchanap/issue/HPA-913/tracking-dependabot-major-upgrade-plan-by-project); follow-up gate: [HPA-1167](https://linear.app/cwchanap/issue/HPA-1167/maintenance-retarget-dtxmaniacx-to-net-12-lts-and-upgrade-ef-core))
**Branch / PR:** `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` (single PR)

All work lands in **one small PR (~10 lines of code/config diff)**. No `.NET 11` retarget, no dual-targeting, no compatibility shims, no bulk Dependabot unignores, and no security-alert dismissals.

---

## 1. Remove Unused `Microsoft.EntityFrameworkCore.Tools`

- [ ] Confirm no `Migrations/`, `Migrate()`, `IDesignTimeDbContextFactory`, or `dotnet ef` consumer was introduced since baseline `057ece5`.
- [ ] Remove the `<PackageReference Include="Microsoft.EntityFrameworkCore.Tools" ...>` block from:
  - `DTXMania.Game/DTXMania.Game.Mac.csproj` (`:47`)
  - `DTXMania.Game/DTXMania.Game.Windows.csproj` (`:34`)

## 2. Update `.github/dependabot.yml` with the Concrete Gate (`HPA-1167`)

- [ ] Delete the `Microsoft.EntityFrameworkCore.Tools` entry from `ignore:` in `.github/dependabot.yml`.
- [ ] Keep the `version-update:semver-major` ignores for `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.Data.Sqlite`, and the four untouched runtime-coupled sibling packages (`System.Drawing.Common`, `Microsoft.Extensions.Configuration`, `Microsoft.Extensions.Logging`, `Microsoft.Extensions.Logging.Console`).
- [ ] Reword the inline comment at `.github/dependabot.yml:12-16` to name **`HPA-1167`** explicitly, e.g.:
  > `EF Core Sqlite / Data.Sqlite (and runtime-coupled sibling) majors are held while desktop targets stay on .NET 10 LTS; trial them together at the .NET 12 LTS retarget (HPA-1167). Minor/patch updates still group-update.`

## 3. Verify & Record Evidence (One CI Run, Automated via MCP)

- [ ] Run local verification on the final head:
  ```sh
  dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj --no-incremental
  dotnet test DTXMania.Test/DTXMania.Test.csproj
  dotnet format --verify-no-changes
  ```
- [ ] Confirm `git diff main -- .github/dependabot.yml` only removes `Microsoft.EntityFrameworkCore.Tools` and updates the hold comment to cite `HPA-1167`.
- [ ] Push to `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` and verify one green run of `.github/workflows/build-and-test.yml` on the final commit (via `workflow_dispatch` while draft since draft PRs skip CI at `build-and-test.yml:16`, or normal PR CI once ready) across all 5 jobs:
  - `build-and-test-macos` (incl. `DTXMania.Test` and out-of-process `Category=AudioE2E` launching `Game.Mac`)
  - `build-and-test-windows` (incl. `dotnet format --verify-no-changes`, `DTXMania.Test`, and `E2E-Support` / `RecorderConfigCompatibilityTests`)
  - `gameplay-e2e-windows` (selected-title and persisted score-row assertions)
  - `render-linux-ubuntu` and `build-artifacts`
- [ ] Record the green CI run URL and one-line decision (`Microsoft.EntityFrameworkCore.Tools` removed; `Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.Data.Sqlite` retained until `HPA-1167`) in the PR description and on Linear issue `HPA-920`, then close `HPA-920` on merge.
