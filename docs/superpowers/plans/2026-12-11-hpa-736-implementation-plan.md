# HPA-736 — CX Neon text and layout implementation plan

**Design:** [2026-12-11-hpa-736-design.md](../../proposals/2026-12-11-hpa-736-design.md)  
**Ticket:** [HPA-736](https://linear.app/cwchanap/issue/HPA-736)  
**Branch:** `plan/hpa-736-cx-neon-text-layout`; continue on this same draft PR. Estimated 2–3 engineer days; do not split into additional PRs.

## 0. Reproduce and pin baseline (0.25 day)

- [ ] Build the current shared game on one available desktop platform and start the existing MCP server (`dotnet run --project MCP/MCP.csproj`; see MCP/README.md for config DB/API and launch options). Use an isolated app-data/library fixture, not the user's scores or library. Capture the four ticket surfaces on main at 1280×720; record baseline SHA and any differences from the old screenshots.
- [ ] Fixture: a valid short deterministic DTX with title `CX\u00A0export\u00A0spike`, another with a middle dot/literal star, another with Japanese title and artist. Use existing E2E fixture machinery where practical. Ensure a chart without jacket, empty recent/bookmarks, and a populated bookmark/recent case. Keep generated fixtures/screenshots outside git or use the existing test fixture convention.
- [ ] Audit actual font references in the two content build paths, all variants of the three affected families, text drawing/measurement in SongListDisplay and SongBarRenderer, SongSelectionStage/SongStatusPanel, SongTransitionStage, TabHudDisplay, ResultStage/ResultScreenRenderer and ConfigStage; check theme, font lifetimes, existing layout tests and judgement captions. Do not add parallel font/skin infrastructures. If something was already fixed on main, retain it and add regression evidence rather than refactor it.

## 1. Glyphs and text presentation (0.5–0.75 day)

Primary: `DTXMania.Game/Content/*.spritefont`, `Lib/UI/DisplayText.cs`, `Lib/Resources/ManagedFont.cs` only if needed, affected text consumers.

- [ ] Write focused tests before changes: normalizing NBSP preserves ordinary spaces, line breaks, Japanese and real '*'; repeated normalization is stable; middle dot is eligible in the covered Latin faces; Japanese/mixed text selects CJK fallback; formatter output keeps the exact middle dot and original title metadata is unchanged. Extend the existing font-selection tests rather than testing private internals.
- [ ] Add minimal glyph regions to all relevant baked size/weight variants of the three font families. Inspect actual source font glyph availability and build the content (not just XML validation). Do not change Bravura or use a broad Unicode range for Latin fonts. If a Latin face lacks a required character, select the known supporting CJK face for that whole string, not replacement punctuation. Actual rendered screenshots prove glyph presence.
- [ ] Normalize title/artist at the affected presentation entry points; feed the same normalized string through face selection, measuring/truncating and drawing, including the direct SpriteFont path in song-list bars. Reuse `DisplayText` and update duplicated ASCII detection (SongTransition) to stay consistent. Use cached/stable display text wherever the existing path already caches the title; preserve the #263/#265 no-readback and preview-at-rest behavior. Do not normalize in storage, parsing, score identity, search/sort or the underlying chart.
- [ ] Verify unit tests for profile formatting, title width, font selection and metadata retention; build the actual content.

## 2. Apply CX Neon font roles (0.5 day)

Primary: `System/Theme.ini`, `ConfigStage.cs`, `SongSelectionStage.cs`, song list/bar/status components, `TabHudDisplay.cs`, `ResultStage.cs`, `Result/ResultScreenRenderer.cs`, `SkillMeterDisplay.cs`.

- [ ] Reuse theme font family/size lookup and existing optional face pattern. Choose display title/heading vs compact mono labels, captions and values per the design. Keep CJK fallback for unsupported strings; missing optional fonts fall back using existing behavior. Config uses one deliberate body face for option/help text, and cursor/color for selection. Keep fallback roles for arbitrary skin/folder names, Japanese titles and artists. Preserve the existing result numeric font and the intentional title/artist role distinction.
- [ ] Adjust sizes/scale and bounds based on measured ink (using actual baked asset sizes, not assumed requested sizes). Preserve normal truncation, result centering, score/save labels, tab state, history styling and selected-row emphasis. Keep managed resources acquired at activation/initialization and released on deactivation/disposal; shared cached fonts are borrowed or ref-counted per current contracts. No new textures or fonts.
- [ ] Add focused selection/fallback, measure/draw role and disposal tests using existing mocks/spies. Cover absent theme keys and missing optional fonts. Check the actual screenshot for each changed role.

## 3. Empty tab preview and POOR label (0.25–0.5 day)

Primary: `SongSelectionStage.cs`, `SongSelection/SongSelectionTabs.cs` (only if needed), `PreviewImagePanel.cs`, `JudgementTextPopup.cs`, `TabHudDisplay.cs`.

- [ ] Keep the existing `ShowEmptyListMessage` stage projection and empty/error-specific text. Add only the missing preview visibility/clear policy at the stable active-list projection and selection boundaries; hide the panel for empty Recent/Bookmarks, including when no selection event fires. Preserve pending/load-failed flags and selection/version invalidation, restore on valid row and on All Songs return. Use existing preview reset/selection APIs; avoid a second state machine or removing the legitimate missing-jacket fallback.
- [ ] Extend `SongSelectionStageTabTests` and `PreviewImagePanelTests` for empty, load pending/error, populated, remove-last-bookmark and return to All Songs; assert stale previews cannot reappear and nonempty missing art still shows fallback. Retain existing asynchronous tab/preview regression tests.
- [ ] Change Poor→Poor in the shared popup text table and its dependent color branch; make Tab ledger caption POOR (audit both static caption and popup). Update affected `TabHudFeedbackTests`, popup tests and any HUD text expectation. Assert unchanged timing, Poor color, counts and all other judgement labels. Do not rename enums/storage or regenerate assets.

## 4. Config geometry (0.5 day)

Primary: `ConfigUILayout.cs`, `ConfigStage.cs`, existing Config layout/render/logic tests.

- [ ] Use a wider centered board and nonoverlapping category/list/help columns as in the design. Move their existing textures rather than change their artwork. Update divider, full cursor rectangle, text and status positions, item viewport/scissor, and description title/body bounds in the same layout coordinate system. Keep row stride, focus row, vertical scroll, headers/footers and input/navigation unchanged.
- [ ] Check intersection of full row/cursor boxes and help bounds, plus menu and viewport bounds, using pure layout tests; cover item clipping with existing render-spy seam. Ensure name/value truncation and help wrapping use the final selected face and stay within bounds (title and body separately; overlong content clipped or truncated, not spilling into footer/list). Preserve existing focus-dependent help visibility and selection/value auto-save.
- [ ] Re-run ConfigStage logic/render tests and compare actual captures of Drums / Note Display at focused row and neighboring rows, plus a long option description/value. No new render target, layout engine or generated image.

## 5. End-to-end acceptance and CI (0.5 day)

Run from clean branch checkout after implementation:

- [ ] Build the shared game and its content on one desktop platform: e.g. `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` or Windows equivalent. Run focused test filters first, then `dotnet test DTXMania.Test/DTXMania.Test.csproj`, and existing relevant MCP/Automation tests if touched. Existing CI must remain green; no new skipped tests or broad suppressions. Run standard repo formatting checks appropriate to touched files; do not fold in HPA-1365's existing analyzer debt. No new native-specific acceptance needed.
- [ ] **MCP E2E is mandatory.** Launch actual game using `game_launch` or attach to an isolated running game through the documented MCP server. Use `game_send_key`/supported UI actions for navigation and `game_get_state` for actual stage/selection/ready state; use `game_screenshot` at stable boundaries. Use the existing automation fixtures/config to set chart and mode as necessary, not new production debug controls. Complete the following:
  - Start with empty Recent/Bookmarks. Each shows exactly one specific message and no grey preview; select a real song without jacket and confirm fallback remains; bookmark, revisit, remove last bookmark, switch back to All Songs; after preview wait the correct selection art returns. Verify no stale preview from in-flight loading.
  - Enter Config → Drums → Note Display; screenshot focused row and neighboring rows; scroll to another item with long help and change Lanes/Tab value; verify persisted choice on reopening Config. Menu/list/help columns are visibly disjoint, all text stays inside intended cells and focus is clear.
  - Select the NBSP/middle-dot chart and capture Song Select and Song Transition (including playback profile). Play through actual Lanes and Tab journeys using the same fixture; use existing autoplay controls for deterministic progression and timed input if feasible to produce Poor. Capture the Tab title/artist and ledger, lane skill and ledger, and completed Result with profile/bucket/title/artist. Compare visible captions with ticket screenshots, and verify counts and stage completion from game state. Test live popup Poor mapping deterministically in existing judgement tests if live timed input cannot reliably generate Poor, but MCP visual capture of both ledger captions and Result is required.
  - Repeat affected title/artist surfaces with Japanese/mixed metadata; verify no unexpected replacement characters for supported glyphs. Use actual literal '*' fixture to prove the normalizer did not strip real punctuation. Verify glyphs are correct both when rendered with Latin faces and on the fallback path. Compare the same 1280×720 views to the four ticket screenshots and baseline; they are defect references, not new design mockups. No unrelated visual or behavior regressions.
- [ ] Report baseline/head SHAs, commands and pass/skip/fail counts, MCP calls/state and explicit before/after screenshot comparisons for each ticket observation. Put compact evidence in the PR; link screenshots from transient run artifacts rather than committing them. One shared desktop platform is sufficient. If a screenshot/tool cannot run, record exact blocker and leave the gate pending, never replace MCP acceptance with unit tests or human approval.

## Out of scope

HPA-734 failure/result difficulty layout, HPA-759 key hints, HPA-1216 art palette, new font assets/art/SFX, gameplay rules/timing, database changes, dynamic font engine, unrelated analyzer/format cleanup, full-screen redesign. Do not close the ticket until the implementation on this PR satisfies the above; the initial commit is design-only.
