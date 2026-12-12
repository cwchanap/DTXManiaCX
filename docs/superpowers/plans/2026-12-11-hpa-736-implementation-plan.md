# HPA-736 — CX Neon text and layout implementation plan

**Design:** [2026-12-11-hpa-736-design.md](../../proposals/2026-12-11-hpa-736-design.md) (revised after [design review](https://github.com/cwchanap/DTXManiaCX/pull/273#pullrequestreview-6311609682))  
**Ticket:** [HPA-736](https://linear.app/cwchanap/issue/HPA-736)  
**Branch:** `plan/hpa-736-cx-neon-text-layout`; continue on this same draft PR. Estimated 2–3 engineer days; no additional PRs.

## 0. Reproduce and pin baseline (0.25 day)

- [ ] Build current main on one available desktop platform; start existing MCP server (`dotnet run --project MCP/MCP.csproj`; see MCP/README.md for config DB/API and launch options). Isolate app data and library; never touch the user's scores. Capture baseline views from §5 at 1280×720 and record SHA/differences from the four ticket defect screenshots.
- [ ] Extend/reuse `DTXMania.E2E/Fixtures/E2EFixtureBuilder.cs`: short valid DTX chart with actual U+00A0 in title (CX export spike), supported Latin-1/punctuation including U+00B7 and literal '*', ASCII artist; one Japanese/mixed title/artist fixture and a chart without jacket. Verify decoded metadata has the intended codepoints. Start with empty recent/bookmarks. Use deterministic autoplay for playback. Keep temporary fixtures and screenshots outside git or follow existing fixture conventions.
- [ ] Verify current content build references, title-target/direct fallback, font acquisition ownership, theme keys and exact popup/Config layout contracts; retain already-fixed behavior.

## 1. Glyphs and coverage-aware selection (0.5 day)

Primary: `DTXMania.Game/Content/*.spritefont`, `Lib/UI/DisplayText.cs`, existing font selection callers.

- [ ] Add the exact inclusive cmap-verified runs in design §1 to all 13 non-Bravura definitions: six Orbitron assets, three ShareTechMono, four NotoSerifJP (regular/bold). Keep original CJK regions and default '*', omit unsupported codepoints (especially Orbitron U+00B7), avoid duplicate regions. Add a one-line cmap provenance comment per XML. Verify both content build definitions use the updated assets; build actual content on the selected platform. No new cmap infrastructure, font files or NBSP normalizer.
- [ ] Replace `DisplayText.IsAsciiDisplayable` with `CanRender(IFont? font, string text)` using existing `IFont.SupportsCharacter` (CR/LF handled by renderer); use actual loaded face for each string. Update StartupStage, SongTransitionStage (delete the forwarding method), TabHudDisplay, DrumConfigRenderer and affected role selection sites. Prefer existing fallback when coverage is insufficient or preferred optional face unavailable. Retain missing-glyph tell for genuinely unsupported text; preserve the exact input string, including NBSP, middle dot and literal '*', in metadata, measurement and rendering.
- [ ] Add tests using mocked coverage (Orbitron-like face supports NBSP but not middle dot, mono supports both, CJK supports Japanese; null/unsupported preferred face, CR/LF). Migrate old ASCII tests. Keep original formatter/title metadata assertions and show that differing face coverage selects correctly without a hardcoded Latin repertoire. Verify real glyph rendering via §5, not mock-only coverage.

## 2. Apply existing CX Neon font roles (0.5–0.75 day)

Primary: `System/Theme.ini`, `ConfigStage.cs`, `SongSelectionStage.cs`, `SongTransitionStage.cs`, song list/bar/status components, `TabHudDisplay.cs`, `ResultStage.cs`, `Result/ResultScreenRenderer.cs`, `SkillMeterDisplay.cs`.

- [ ] Reuse optional themed role family/size and existing font-loading APIs. Orbitron for covered display headings/titles; ShareTechMono for compact UI, telemetry and labels; NotoSerifJP for unsupported metadata/default when appropriate. Preserve legacy theme-less behavior. Config uses one deliberate body face and cursor/color emphasis, with coverage-aware fallback for arbitrary folder/skin names. Keep existing result numeric, history and baked labels.
- [ ] Profile text in Song Select, Transition and Result, and Result score bucket, explicitly use the mono caption role (supporting legacy fallback if absent); do not inherit artist/title font. Transition currently reuses artistFont for playback profile, even for an ASCII artist using Orbitron. Fix that path; regression test with ASCII artist plus middle-dot profile. For arbitrary result/save text, select supporting face per string; do not lose existing layout/wrap/status behavior.
- [ ] At initialization acquire preferred candidates before checking coverage (not a guessed family repertoire). Release rejected owned fonts promptly and ensure partial failure disposes all acquired resources, particularly TabHudDisplay; borrow/ref-count shared fonts according to current contract. No per-draw font loading. Test coverage selection, missing/absent role fallback, and disposal.
- [ ] Choose song-bar title face once per existing cache entry; carry the selected face through both pooled target rendering (`SongBarRenderer.RenderTitle`) and direct fallback (`SongListDisplay`, bar info). Use actual acquired font coverage (reuse ManagedFont/IFont where possible); no new glyph table, GPU readback, render target, or per-frame scans of stable titles. Invalidate/rebuild with existing cache lifetime when the font changes. Keep original text, title compression and placement. Also apply coverage-aware title/artist roles in other affected views. Test both render paths and same-face measuring/truncating/drawing, including missing candidate. Verify sizes against actual baked assets rather than requested sizes.
- [ ] Retain Japanese fallback, current gameplay math, #263/#265 preview-at-rest and scrolling performance; measure final ink to avoid introducing clipping. No new font assets/registry.

## 3. Empty flat tabs and POOR wording (0.25–0.5 day)

Primary: `SongSelectionStage.cs`, `PreviewImagePanel.cs` (only if existing reset path needs repair), `JudgementTextPopup.cs`, `TabHudDisplay.cs`.

- [ ] Keep `ShowEmptyListMessage` and distinct pending/empty/error copy. Derive the preview panel's visibility once per update: All Songs or current list's SelectedSong non-null. Put the null-safe assignment after pending list refresh and before draw (existing IsListMoving assignment occurs *before* the refresh). Do not add visibility state or extra event handlers. Existing preview invalidation/reset/async generations own content; only change them if deterministic tests demonstrate stale behavior.
- [ ] Extend `SongSelectionStageTabTests` and `PreviewImagePanelTests` for empty pending/error, populated, removal of last bookmark, rapid switch/late completion, and All Songs return. Verify same-update visibility after refresh, no stale preview upon showing again, and missing-jacket placeholder preserved on a real row. Use deterministic existing worker seams, not black-box race timing.
- [ ] Change OK→Poor in shared `JudgementTexts`. Build five Tab stat captions from existing uppercase `JudgementWords` in explicit enum order; keep the other captions. Carry originating JudgementType in popup instances and select lane popup color by type rather than text; update both production popup constructors/callers as needed and existing popup/Tab tests. Assert wording, unchanged orange lane popup color, Tab palette color, other judgement labels/counts, animation and timing. Do not rename unrelated OK or storage/API/enum values or change art.

## 4. Config geometry (0.5 day)

Primary: `ConfigUILayout.cs`, `ConfigStage.cs`, `DTXMania.Test/UI/ConfigUILayoutTests.cs`, existing render/logic tests.

- [ ] Derive menu/item/help origins, widths, gaps, divider and board inset in layout constants. Include divider's 18 px width and item cursor's 7 px left overhang; start from illustrative design coordinates. Derive menu center/cursor, item box/cursor/viewport, name/value position/width (bounded by actual normal/selected cell), help text positions/wrap width, and status position from the origins. Keep row stride, focus row, vertical scroll, header/footer, navigation and auto-save. Move existing assets without adding art. Confine the divider to board band and item scissor to item envelope and vertical band.
- [ ] Update existing exact-coordinate tests; add pure nonoverlap/containment assertions for menu, divider, full item column envelope and help inside board. Assert menu cursor contained in menu; item cursor within item envelope and over focused row (intended intersections, not disjoint). Verify clipped visible partial rows, not raw offscreen row rectangles; existing render-spy scissor pairing must pass. Ensure selected and ordinary text fit cells, help title/body fit separately, including long content and fallback face. Reuse TextHelper.TruncateToWidth and current wrapping.
- [ ] Rerun Config layout/render/logic tests including change/reopen auto-save, focus-dependent help visibility and scrolling. Use stable actual Drums/Note Display capture (§5); no new layout engine.

## 5. End-to-end acceptance and CI (0.5 day)

- [ ] From clean branch checkout, build actual game + content on one shared desktop platform (e.g. `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` or Windows equivalent). Run focused filters then `dotnet test DTXMania.Test/DTXMania.Test.csproj`, plus relevant MCP/Automation tests if touched. CI must remain green; no new skipped tests or broad suppressions. Follow repo formatting checks for touched files; leave HPA-1365 analyzer debt separate.
- [ ] **MCP visual E2E required**: launch/attach actual game via existing MCP, drive with `game_send_key`/supported UI actions, verify stable stage/selection/completion with `game_get_state`, and take `game_screenshot` at each affected observation. Use same fixture and 1280×720 baseline/head views; compare against four Linear screenshots. One compact pass across screens, two short autoplay journeys for Lanes and Tab; no race-window polling or timed hit requirement.

| Stable capture | Acceptance |
|---|---|
| Song Select with NBSP/middle-dot fixture, no jacket | Title and PLAY/PITCH display original spacing and dot; no unintended serif; valid missing-jacket fallback remains. |
| Song Transition, ASCII artist | Middle dot renders in mono profile independent of Orbitron artist selection; title readable. |
| Lanes and Tab gameplay | Lane skill value matches HUD typography; Tab title readable; both ledgers say POOR; counts and stage progression correct. |
| Completed Result | POOR, title/artist, playback profile and score bucket readable; actual dot and NBSP preserved; no new overlap or clipped text. |
| Song Select or Tab Japanese/mixed metadata and literal-star view | Supported Japanese renders with fallback, intentional '*' remains; use fixtures and a stable metadata view rather than repeating all gameplay journeys. |
| Empty Bookmarks and Recent | Exactly one appropriate message, no grey preview in either; return to ordinary selected song normally. |
| Config → Drums → Note Display, item focused | Menu, divider, full item rows/cursor and help are distinct; focused and neighboring rows fully visible; text readable within bounds. |

- [ ] Async stale completion, remove-last-bookmark, rapid switches, exact judgement popup and long-text/config persistence cases are deterministic regression tests from §§1–4, not additional MCP race/timing scripts. Capture only stable observations while still exercising the real game end-to-end. Report baseline/head SHA, pass/skip/fail results, MCP calls/state and explicit screenshot comparisons per observation in compact PR evidence; link temporary artifacts rather than committing screenshots. No human approval gate or native-specific acceptance on a second platform. Missing MCP/screenshot evidence is an incomplete gate, never substitute unit tests.

## Out of scope

HPA-734 failed-result/difficulty layout, HPA-759 key hints, HPA-1216 palette/art, new font files/art/SFX, gameplay/scoring/timing, database or parser changes, new dynamic font engine, unrelated analyzer cleanup, full-screen redesign. Initial draft is design-only; implement and verify in the same PR before closing the ticket.
