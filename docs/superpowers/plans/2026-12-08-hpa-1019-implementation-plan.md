# HPA-1019 — Offline capture implementation plan

Design: [Offline gameplay video capture](../../proposals/2026-12-08-hpa-1019-design.md).
Linear: https://linear.app/cwchanap/issue/HPA-1019

Implement on this draft PR branch; do not create separate implementation PRs. Follow CLAUDE.md, use .NET 10, current MonoGame project layout, existing logging and test conventions. Target ~3 engineer days for the bounded vertical slice; the device-independent audio seam is the main schedule risk. The plan is sequenced to prove the risky seams early, not to introduce a general rendering framework.

## Step 1 — Fixed-clock and video-only vertical slice (~0.7 day)

- [ ] Reproduce normal fixture E2E and inspect current audio/clock/graphics setup (Game1, StageManager, PerformanceStage, ResourceManager, AudioLoader). Check both live/native SoundEffect and generated fallback/preview-load paths before changing types.
- [ ] Add a small game-owned offline capture service, environment switch, integer frame clock and capture-relative index. Test fixed-step rational conversions using fake wall time and the existing PerformanceStage clock seam. Keep normal path identical. Pass fixed delta through Game1 Update/Draw, disable catch-up and presentation pacing only in render mode, capture bound virtual target once per complete pair. Fail on a missing/duplicate frame rather than drifting.
- [ ] Write reusable-buffer raw RGBA to an ffmpeg process using existing FfmpegRuntime discovery. Define start/stop frame boundaries relative to DrainMainThreadActions; implement sealed capture lifecycle, stderr drain, cancellation/timeout, temporary files and cleanup. Test fake writer/process failure and frame count. Produce and ffprobe a short video-only diagnostic before expanding audio; diagnostic is not a shipped success path.
- [ ] Validate a decoded frame against a normal MCP screenshot for resolution, RGBA orientation, and HUD. Do not commit diagnostic outputs.

## Step 2 — Offline sound voices and PCM mix (~1.1 days)

- [ ] Reuse ISoundInstance/SoundInstanceWrapper for controlled voices; audit ISound, ManagedSound, ResourceManager, preview controller, AudioLoader/SongTimer, ChipSoundCache, GameplayAudioSession and skin/menu/result/transition calls (search all Play/CreateInstance/SoundEffect uses). Prefer a single narrow mode-aware construction/playback seam. Preserve original live behavior and existing mocks; update only affected contracts/call sites, no broad resource refactor.
- [ ] In offline mode keep device-independent decoded data, including generated silent fallback and worker-decoded preview; expose duration/state from simulated time. Capture actual sound decisions once per voice at the frame boundary. Cover the prepared preview's state machine and ordinary preview, scheduled BGM, chip overlaps, stop/dispose, background mute after start and volume/pan; reject unsupported modifiers and ensure the metronome is off. Verify no capture path relies on physical sound-device state.
- [ ] Reuse WAV/OGG/MP3/XA decode data, normalize WAV container (not raw PCM) and source rates/channels, cache normalized sources, and mix frame-indexed events into bounded chunks of 48 kHz stereo PCM. Exact 800 samples/channel/frame, ordered events, loop, clip and trim/pad to exclusive end. Mux without video re-encode, complete only after artifact success; no full-song raw frame accumulation. Unit-test synthetic signals, first/last-frame onset, same-frame mute, overlapping voices, gain/pan, loop/stop, silence, source identity and sample count. Add prepared-preview simulated-voice tests and regression tests for live paths.
- [ ] Run a real short fixture render and verify audible backing/preview and chip audio rather than relying on stream metadata. If device-independent fallback requires unexpected broad changes, report the scope risk instead of silently dropping any required audio.

## Step 3 — BGA and automation contract (~0.5 day)

- [ ] Add opt-in offline wait behavior to FfmpegChartVideoPlayer (existing generation queue/texture ownership). Wait for startup and enough ordered timestamps, drain incrementally, handle lookahead/EOF and bounded cancellation/failure outside generation locks. Test slow decoder, gaps, short EOF, retrigger and live nonblocking behavior.
- [ ] Extend GameApi.cs, GameApiImplementation, JsonRpcServer and JsonRpcGameClient with startCapture/stopCapture; apply game thread affinity and existing cancellation/auth conventions. Return path/frame count on finalized stop; reject live mode, illegal transition and unsupported config. Publish immutable capture snapshot through game-state telemetry. Tests exercise parsing, dispatch, cancellation, status and failure; no output path supplied by RPC callers.
- [ ] Use the existing MCP state/input/screenshot bridge for acceptance; capture commands use the typed automation client on the same endpoint. Do not introduce an MCP transport rewrite or HPA-1020 CLI.

## Step 4 — End-to-end verification and evidence (~0.7 day)

- [ ] Extend DTXMania.E2E fixture builder with a deterministic short chart, isolated config/app data, generated preview/backing/chip audio with independently measurable onset and distinguishable signals, and a tiny BGA sequence with known timestamps. AutoPlay, 100% speed, zero pitch, metronome disabled. Preserve existing fixture behavior for live tests.
- [ ] Automated render E2E: launch with render output env, wait for Title/SongSelect, prepare fixture chart (stopped preview), start capture, start prepared preview, activate after sufficient simulated preview time, verify cleared Result and note count, stop capture and await artifact. Poll durable state or captured frames rather than transient real-time windows. Keep preview/result hold orchestration for HPA-1020; use minimal holds only for testing. Set bounded test/process timeouts appropriate to the fixture and emit logs/snapshots on failure.
- [ ] Probe output and count actual frames (ffprobe -count_frames; H.264/yuv420p, 1280x720, 60/1, duration N/60 within mux rounding; AAC stereo 48 kHz). Decode audio PCM and locate chip onset against independently known chart time plus captured gameplay origin (within one frame, accounting for AAC priming). Verify expected preview/backing audio and absence of duplicate muted background; exercise BGA timestamps and check no dropped frames. A nonempty MP4 or audio stream alone is not success.
- [ ] Agent-driven acceptance via repository MCP server: use game_get_state, game_send_key / relevant existing interaction and screenshot tools to verify SongSelect -> prepared preview -> Performance -> Result; use JsonRpcGameClient for the two capture commands not exposed as MCP tools. Capture visual evidence for normal and offline gameplay at matched stage/state (existing CX Neon skin, correct HUD, notes and BGA); decode corresponding MP4 frames and compare to MCP screenshots for orientation, colors, layout and stage contents. No mockup is attached to this ticket, so screenshot visual checks apply. Store screenshots, clips, ffprobe/PCM reports and logs as test/CI artifacts, not tracked files. No human acceptance gate.
- [ ] Run Windows E2E CI render test and Linux DesktopGL render smoke (Xvfb 1280x720, Mesa llvmpipe, ALSOFT_DRIVERS=null, ffmpeg/ffprobe available; set DTXMANIA_E2E_GAME_PROJECT to the Mac/DesktopGL csproj). Linux is explicitly part of this ticket's target; no additional native macOS acceptance required. If the Linux harness needs -p:EnableWindowsTargeting=true use the documented support path and confirm actual game subprocess ran. Do not claim Linux support from support-only tests.
- [ ] Regression: normal live mode with unset render env, existing gameplay smoke, existing recorder and automation tests, and focused MCP contract tests. Build touched projects and run repo formatting/checks as applicable. Record baseline vs results rather than assume test counts. Keep OBS/record behavior and ordinary screenshot capture unaffected.

## Commands (adapt to actual CI and host)

- `dotnet build DTXMania.Game/DTXMania.Game.Windows.csproj` (Windows) or `dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj` (DesktopGL).
- `dotnet test DTXMania.Test/DTXMania.Test.csproj`
- `dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj`
- `dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj`
- `dotnet build MCP/MCP.csproj`; run relevant MCP tests per CLAUDE.md.
- Existing E2E project: `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E"`; on Linux use `xvfb-run -s "-screen 0 1280x720x24" env ALSOFT_DRIVERS=null DTXMANIA_E2E_GAME_PROJECT=DTXMania.Game/DTXMania.Game.Mac.csproj dotnet test DTXMania.E2E/DTXMania.E2E.csproj -p:EnableWindowsTargeting=true --filter "Category=E2E"` (narrow to new smoke if needed). Fixture owns render output env so existing live tests don't inherit it.

## Completion gate

All acceptance criteria in the design and Linear HPA-1019 satisfied, including actual rendered MP4 with synchronized audible audio, fixed-frame BGA, MCP screenshot evidence, Windows/Linux fixture render, and unchanged live play. If a required environment is unavailable or a verification fails, report it explicitly rather than marking complete. Leave HPA-1020 blocked until implementation and tests are merged. No new CLI command, cloud infrastructure, Linux file-case work, new assets or broad audio redesign.
