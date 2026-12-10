# HPA-1019 Windows MCP acceptance - verification record

> **Status: PASS.** Windows native MCP acceptance passed on PR #270 at implementation commit `3613feb3d2e04abfe0b396ac55f74b7aad672f05`; this record is a docs-only commit on top of that tested implementation.

## Recorded environment

- Host: Windows Server 2022 interactive desktop, native `WindowsDX` game project
- .NET SDK: 10.0.405
- FFmpeg/ffprobe on PATH: 9.0.2 essentials build
- Acceptance run root: `C:\Users\Administrator\repos\dtx-hpa1019-mcp-acceptance-run4`
- Evidence directory: `C:\Users\Administrator\repos\dtx-hpa1019-mcp-acceptance-run4\artifacts`
- MCP server invocation: `dotnet run --no-build --project MCP/MCP.csproj` over stdio MCP
- Game launch: out-of-process `WindowsDX` fixture process; MCP connected to the running game
- MCP tool use: `tools/list`, repeated `game_get_state`, `game_send_key` (`Enter`), and `game_screenshot`
- Typed JSON-RPC client use, as designed: `prepareVideoChart`, `startCapture`, `startPreparedPreview`, `activatePreparedChart`, `stopCapture`, and detailed state polling

## Acceptance criteria and results

| Criterion | Result |
|---|---|
| MCP server initializes over stdio and exposes the existing game tools | Pass - `game_get_state`, `game_send_key`, `game_screenshot` and the other registered tools were present |
| Render-mode fixture reaches a settled Title with capture `Ready` through MCP state | Pass - `stageType=Title`, `stagePhase=Normal`, `isTransitioning=false`, `captureState=Ready` |
| MCP keyboard input drives Title to SongSelect | Pass - one `game_send_key` Enter reached the generated `E2E AutoPlay Smoke` fixture |
| Prepared chart/preview and capture-only commands use the typed client | Pass - prepare, start capture, start prepared preview, activate and stop all succeeded |
| Capture starts in the game-chosen render directory and remains `Capturing` through preview/performance | Pass - capture frame count was positive before activation and still `Capturing` at Result |
| Gameplay journey completes as a clear with the authored note count | Pass - `SongComplete`, clear, 6 notes, 6 judgements, 6 Perfect |
| `stopCapture` finalizes exactly once and removes partial output | Pass - state `Done`, 934 frames, 840,681-byte MP4, no `*.partial.mp4` |
| MCP screenshot is a complete 1280x720 PNG and can be bracketed by capture telemetry | Pass - 685,416-byte PNG; inclusive candidate frame bracket 62-77 |
| MP4 video stream matches the render contract | Pass - H.264, yuv420p, 1280x720, 60/1 fps, 934 decoded frames, 15.566667 s duration (= 934/60) |
| MP4 audio stream matches the render contract | Pass - AAC, 48 kHz stereo, 15.566 s duration |
| Decoded audio contains distinguishable preview, BGM and chip markers in order | Pass - onsets in samples: preview 800, BGM 266400, chip 458400 |
| First chip onset matches the authored chart offset within one frame | Pass - chip-BGM = 192000 samples exactly; authored 4000 ms offset = 192000 samples; tolerance +/-800 |
| Screenshot matches a decoded frame within the documented lossy tolerance | Pass - matching frame 73; mean absolute error 1.9491 <= 3.0, 0.8796% samples above 12 <= 2%, max channel delta 41 <= 64 |

## Evidence files in the run artifact directory

- `mcp-initialize.json`, `mcp-tools.json` - MCP handshake and tool inventory
- `mcp-state-title.json`, `mcp-state-preview.json` - MCP `game_get_state` evidence
- `mcp-enter-title.json` - MCP `game_send_key` evidence
- `mcp-song-select.png` - MCP `game_screenshot` evidence
- `offline-render.mp4` - finalized capture copied from the game-chosen render output
- `artifact-validation.json` - ffprobe, audio-onset and visual-comparison measurements
- `offline-visual-frame.png` - decoded matching frame 73
- `capture-start.json`, `capture-stop.json`, `typed-result-state.json`, `typed-terminal-state.json` - typed-client capture and journey evidence
- `game-stdout.log`, `game-stderr.log` - game process logs
- `validate_artifacts.py` - repeatable local artifact validation script used for this record

Generated media, logs and frame artifacts remain test evidence and are intentionally not committed.

## Regression evidence on the same host/commit

- `dotnet build DTXMania.Game/DTXMania.Game.Windows.csproj --configuration Debug`: pass, 0 errors
- `dotnet build MCP/MCP.csproj --configuration Debug`: pass, 0 errors
- `dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E&FullyQualifiedName~OfflineRenderSmokeTests"`: pass, 1/1 in 20 s
