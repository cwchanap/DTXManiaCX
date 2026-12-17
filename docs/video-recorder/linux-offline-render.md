# Linux offline render for the DTXManiaCX video recorder

This runbook covers rendering a chart to MP4 on a clean Ubuntu machine with
no OBS and no sound card: `dtx-video render` drives CX in a throwaway
sandbox (all AutoPlay lanes, NoFail, 1280x720 windowed, source config
ignored) under Xvfb/llvmpipe, captures the prepared-chart journey with the
game's offline encoder, and publishes a verified
1280x720 H.264/yuv420p, 60 fps, 48 kHz stereo AAC MP4. Not display-free
rendering: the DesktopGL game needs an X display, provided here by Xvfb.

The `render-linux-ubuntu` CI job (`.github/workflows/build-and-test.yml`)
runs this exact procedure on every PR: Xvfb + focused `Category=LinuxCase`
suites + the real render CLI smoke. This procedure is **CI-verified**:
first green run [48936777880](https://github.com/cwchanap/DTXManiaCX/actions/runs/48936777880/job/150511876077)
at `6e57a43`, where the `render-linux-ubuntu` job succeeded. Items below
marked **CI-verified** are covered by that job (verified on macOS unless
noted).

## Prerequisites (exact; **CI-verified**)

- Ubuntu 24.04 runner (CI image), .NET SDK **10.0.403** with the CI-only
  `global.json` pin (`{ "sdk": { "version": "10.0.403", "rollForward": "disable" } }`).
- System packages (CI installs them with `apt-get`):
  `xvfb xauth ffmpeg libgl1 libegl1 libsdl2-2.0-0 libopenal1`
  — Xvfb/xauth provide the DISPLAY the DesktopGL game runs under
  (llvmpipe software GL); FFmpeg supplies PATH `ffmpeg`/`ffprobe` for
  render preflight, artifact verification and BGA frame evidence; SDL2 +
  GL + OpenAL are the MonoGame DesktopGL runtime dependencies. Audio stays
  on the null driver via `ALSOFT_DRIVERS` (below).
- Environment for every game/CLI invocation under Xvfb (**CI-verified**):
  `ALSOFT_DRIVERS=null LIBGL_ALWAYS_SOFTWARE=1`, display `1280x720x24`
  via `xvfb-run -a -s "-screen 0 1280x720x24"`.

## Build the exact artifacts the recorder uses

Run all commands from the repository root:

```bash
dotnet build DTXMania.Game/DTXMania.Game.Mac.csproj -c Debug
dotnet build DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj -c Debug
```

On Linux the recorder launches the DesktopGL (`Mac`) project — the same
`net10.0` build already proven on macOS. `record`/`doctor` keep their
explicit Windows/macOS-only validation and refuse to launch on Linux;
`render` has its own entry point (`EvaluateForRender`) with no OBS
certification gates. Linux render requires `DISPLAY`, an executable
apphost, and FFmpeg + ffprobe on PATH; the macOS bundled-decoder
certification gates do not apply.

## Render a chart

```bash
xvfb-run -a -s "-screen 0 1280x720x24" \
  env ALSOFT_DRIVERS=null LIBGL_ALWAYS_SOFTWARE=1 \
  dotnet run --project DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj -- \
  render "/absolute/song/actual-chart.dtx" --output "/absolute/output"
```

Or invoke the built DLL directly (verified on macOS; same binaries):

```bash
xvfb-run -a -s "-screen 0 1280x720x24" \
  env ALSOFT_DRIVERS=null LIBGL_ALWAYS_SOFTWARE=1 \
  dotnet DTXMania.VideoRecorder/bin/Debug/net10.0/dtx-video.dll render \
  "/absolute/song/actual-chart.dtx" --output "/absolute/output"
```

The command normalizes the chart/output paths once, requires an existing
chart file and a writable destination, prints the published MP4 path on
success, and deletes its sandbox best-effort (see Diagnostics and
cleanup). Only the positional chart form is supported (no `--chart`
alias).

### Enclosing `--song-root` for nested SET.def libraries

```bash
... render "/absolute/library/Band/Charts/Song.DTX" \
  --output "/absolute/output" --song-root "/absolute/library"
```

Optional, retained solely because the scanner supports `SET.def` above
nested chart files. Defaults to the chart's parent; when given, the
selected chart must be under the root (lexical containment is checked).
No other libraries are scanned. Stale `SET.def`/`box.def` casing and
case-drifted chip/BGM/preview/AVI/jacket names resolve through the
exact-first lookup (unchanged behavior on case-insensitive volumes,
working fallback on case-sensitive Linux/APFS).

### `--skin` and `--scroll-speed` for the look of the video

```bash
... render "/absolute/song/actual-chart.dtx" --output "/absolute/output" \
  --skin "/absolute/DTXManiaNX/System/GALAXY WAVE JPN" --scroll-speed 400
```

Both are optional and are the only look settings a render takes.
`--skin` is a skin folder (CX or NX layout), resolved against the
invocation directory like the chart and seeded as an absolute
`SkinPath`; it must contain `Graphics/1_background.jpg` or
`Graphics/2_background.jpg`, the same check the game uses, so a wrong
folder fails before launch instead of silently rendering the bundled
skin. `--scroll-speed` is the config percent seeded as `ScrollSpeed`: 50
to 400 in steps of 50 (`400` is x4.0). Without them the render uses
`SkinPath=Default` and the game's default scroll speed.

### Default output and the ignored `renders/` directories

Default output is `./renders` relative to the invocation directory. Any
directory named exactly `renders/` is git-ignored, including in nested
checkout invocations — but prefer an explicit external `--output` outside
the repo so artifacts never sit next to source.

### Deterministic settings: source config is ignored

`render` always seeds a fixed canonical config (all AutoPlay lanes,
NoFail, 1280x720 windowed, `PlaySpeedPercent=100`, `PitchSemitones=0`,
`VSyncWait=false`, `Metronome=false`, one `SongRoot.0`, `SkinPath=Default`
unless `--skin` is given, `ScrollSpeed` only from `--scroll-speed`,
fresh API key/port) and never reads `config.ini`, the source database, or
inherited `DTXMANIA_APPDATA_ROOT`. Nothing is written to your song files
or your normal database. `record`/`doctor` keep their read-only source
contract — this canonical seeding is render-only.

### FFmpeg: Windows bundled pair vs full PATH FFmpeg on Unix

- Windows render works with the game's capable bundled encoder pair and
  only requires `ffprobe` on PATH for CLI verification.
- macOS render uses full external PATH FFmpeg for encoder preflight
  rather than requiring the bundled decoder.
- Linux render requires full FFmpeg + ffprobe on PATH (the `ffmpeg`
  apt package). `HPA-1019`'s `OfflineEncoderDiscovery` remains the sole
  authority for the libx264/aac/mp4 pair and capability probing.

### Video timeline

A render opens on 0.5 s (30 frames) of the prepared song select held
still, then plays one pass of the chart's preview sound up to 0.5 s
before its end, and at least ten seconds of it (a shorter preview loops),
then plays the chart. It closes on the
Result reveal (about 1.15 s) plus 2 s of the settled Result screen,
counted from the first frame Result drew. `record` (OBS) keeps its
ten-second preview and wall-clock Result hold.

### Diagnostics and cleanup

- Success: published MP4 in the chosen `--output` directory,
  `diagnostics/<runId>/run.json` (status, capture backend, lead/preview/Result
  checkpoints, baseline/target/observed/sealed frame counts, published
  path), the two barrier screenshots (`prepared-song-select.png`,
  `completed-result.png`), `cx-stdout.log`/`cx-stderr.log`. The sandbox is
  deleted best-effort: if deletion fails (e.g. a file is briefly locked),
  a warning names the sandbox path, the run still exits 0, and the
  verified MP4 is kept. No partial file is published
  (`*.partial.mp4` fails verification).
- Failure/cancel before publication: nonzero exit, no published MP4,
  retained `diagnostics/<runId>/run.json` with the failure, retained
  sandbox for diagnosis, and the owned game is disposed
  (kill-entire-tree-and-wait, best-effort).
- Failure/cancel after publication: cancellation around completion rolls
  the published file back, but two exceptions can leave a verified MP4 in
  place despite a nonzero exit — (a) writing diagnostics fails after
  verification (warning: `Published file kept at '<path>'`; the sandbox
  is then also retained, since cleanup was not reached), and (b) the
  rollback itself is refused, e.g. a reader holds the file without delete
  sharing (warning: `rollback could not remove published file '<path>'`).

To locate a retained sandbox or published file: the stderr warnings
above print the exact paths; stdout starts with
`Recorder sandbox ready at '<path>'` (under
`<temp>/DTXManiaCX-video/<runId>/`, with the raw capture in its `raw/`
subdirectory), and a failure's `run.json` records `publishedPath` (while
the file still exists) and `retainedSandboxPath`.

## 480p preview (optional)

The render contract is fixed at 1280x720; for a quick small check,
downscale the published MP4 (verified against a real render output):

```bash
ffmpeg -y -i "/absolute/output/<capture>.mp4" \
  -vf scale=854:480 -c:v libx264 -crf 23 -preset veryfast \
  -c:a copy "/absolute/output/<capture>-480p.mp4"
```

## Deferred external measurements (BLOCKED, not CI gates)

The Linear HPA-1020 ticket additionally asks for the authorized
State Of Slow Decay (MAS) archive + Dec-6 OBS comparison and measured
thread/upload/shared-file transfer capability. No authorized assets or
transfer environment were available in this checkout or CI, so nothing was
measured and no limits are claimed. Treat any such numbers as pending
explicit Linear evidence, not as accepted here.
