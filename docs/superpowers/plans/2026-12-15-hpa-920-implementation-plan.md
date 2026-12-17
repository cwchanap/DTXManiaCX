# [HPA-920] Implementation Plan: Retain EF Core / SQLite Major Holds Until .NET 12 LTS and Remove Unused EF Tools

**Design spec:** [docs/superpowers/specs/2026-12-15-hpa-920-design.md](../specs/2026-12-15-hpa-920-design.md)
**Linear issue:** [HPA-920](https://linear.app/cwchanap/issue/HPA-920/maintenance-revisit-ef-core-and-sqlite-major-holds-at-the-next-net) (parent: [HPA-913](https://linear.app/cwchanap/issue/HPA-913/tracking-dependabot-major-upgrade-plan-by-project); follow-up gate: [HPA-1167](https://linear.app/cwchanap/issue/HPA-1167/maintenance-retarget-dtxmaniacx-to-net-12-lts-and-upgrade-ef-core))
**Branch / PR:** `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` (single PR)

All work lands in **one small PR (~10 lines of code/config diff)** that removes ~16 MB of dead EF Design/Roslyn runtime assemblies and their Roslyn satellite resource files from shipped outputs. No `.NET 11` retarget, no dual-targeting, no compatibility shims, no bulk Dependabot unignores, and no security-alert dismissals.

---

## 1. Remove Unused `Microsoft.EntityFrameworkCore.Tools`

- [ ] Confirm no `Migrations/`, `Migrate()`, `IDesignTimeDbContextFactory`, or `dotnet ef` consumer was introduced since baseline `057ece5` (`.config/dotnet-tools.json` lists only MonoGame `mgcb` tools).
- [ ] Remove the `<PackageReference Include="Microsoft.EntityFrameworkCore.Tools" ...>` block from:
  - `DTXMania.Game/DTXMania.Game.Mac.csproj` (`:47`)
  - `DTXMania.Game/DTXMania.Game.Windows.csproj` (`:34`)

## 2. Update `.github/dependabot.yml` with the Concrete Gate (`HPA-1167`)

- [ ] Delete the `Microsoft.EntityFrameworkCore.Tools` entry from `ignore:` in `.github/dependabot.yml`.
- [ ] Keep the `version-update:semver-major` ignores for `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.Data.Sqlite`, and the four untouched runtime-coupled sibling packages (`System.Drawing.Common`, `Microsoft.Extensions.Configuration`, `Microsoft.Extensions.Logging`, `Microsoft.Extensions.Logging.Console`).
- [ ] Keep lines 12–15 intact (they already explain why runtime-coupled majors are held); edit **only line 16** (`# Revisit when the repo moves to the next target framework.`) so it points at **`HPA-1167`** (`.NET 12` LTS retarget, which owns bumping all six held runtime-coupled packages together).

## 3. Verify Payload Removal, Tests & CI (One Dispatched Run, Automated via MCP)

- [ ] Clean and rebuild locally, then verify the ~16 MB EF Design / Roslyn runtime payload and 13 satellite resource folders are gone from the macOS Debug Game output:
  ```sh
  rm -rf DTXMania.Game/bin/Debug/net10.0
  dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj --no-incremental
  ls DTXMania.Game/bin/Debug/net10.0 | grep -E 'EntityFrameworkCore.Design|CodeAnalysis|Humanizer|TextTemplating'
  ```
  Confirm the `grep` command prints nothing (exit 1) and the 13 Roslyn resource language directories (`cs`, `de`, `es`, `fr`, `it`, `ja`, `ko`, `pl`, `pt-BR`, `ru`, `tr`, `zh-Hans`, `zh-Hant`) are absent from that macOS Debug output. For publish/release outputs, check recursively that no `Microsoft.CodeAnalysis*.resources.dll` remains (`find <publish-output> -name 'Microsoft.CodeAnalysis*.resources.dll'` prints nothing); do not require the culture directories themselves to be absent, because the self-contained Windows WinForms runtime pack can legitimately supply its own localized DLLs in directories with the same names.
- [ ] Run local tests and formatting check:
  ```sh
  dotnet test DTXMania.Test/DTXMania.Test.csproj
  dotnet format --verify-no-changes
  ```
- [ ] Confirm `git diff main -- .github/dependabot.yml` removes only `Microsoft.EntityFrameworkCore.Tools` and updates only line 16 to cite `HPA-1167`.
- [ ] Push to `jack65786656/hpa-920-maintenance-revisit-ef-core-and-sqlite` and run **one `workflow_dispatch`** of `.github/workflows/build-and-test.yml` on the final commit (normal PR CI runs 4 jobs; `workflow_dispatch` runs all **5 jobs**, including `build-artifacts` at `build-and-test.yml:802` which exercises the publish output affected by removing `Tools`):
  - `build-and-test-macos` (incl. `DTXMania.Test` and out-of-process `Category=AudioE2E` launching `Game.Mac` without the removed DLLs)
  - `build-and-test-windows` (incl. `dotnet format --verify-no-changes`, `DTXMania.Test`, Automation tests, and VideoRecorder tests)
  - `gameplay-e2e-windows` (incl. `E2E-Support` / `RecorderConfigCompatibilityTests`, selected-title and persisted score-row assertions, proving Windows launch without the removed DLLs)
  - `render-linux-ubuntu`
  - `build-artifacts`
- [ ] Note the ~16 MB dead-payload drop, the macOS Debug 13-folder removal, and recursive release-output removal of `Microsoft.CodeAnalysis*.resources.dll`; record the green `workflow_dispatch` CI run URL plus a single retain/remove line (`Microsoft.EntityFrameworkCore.Tools` removed; `Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.Data.Sqlite` retained until `HPA-1167`) in the PR description and on Linear issue `HPA-920`, then close `HPA-920` on merge.
