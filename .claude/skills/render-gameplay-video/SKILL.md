---
name: render-gameplay-video
description: Render a DTX chart's AutoPlay gameplay to a 720p60 MP4 with `dtx-video render` (offline capture, no OBS), optionally in an NX skin at a chosen scroll speed, then check it and make a small preview. Use when asked to record, film, render or re-record gameplay video of a song.
---

# Render a gameplay video

`dtx-video render` launches CX in a throwaway sandbox (AutoPlay on all lanes, NoFail, 1280x720) and captures frames on a fixed 60 fps clock. The video is exact: the game's own audio is mixed in, so the volume mixer and the sound card don't matter. Never use OBS `record` for this: it depends on wall-clock timing and the system mixer.

The video timeline is fixed by the recorder:
1. 0.5 s (30 frames) of the prepared song select, still and silent. Sounds that were playing before the capture started, such as the Title voice, are not recorded.
2. One whole pass of the chart's `#PREVIEW` sound (about 12 s), or 10 s if its length is unknown.
3. The loading screen, then the chart.
4. The Result reveal (about 1.15 s), then 2 s of the settled Result screen.

Runbook and design notes: `docs/video-recorder/linux-offline-render.md`.

## Inputs to confirm

- **Chart:** the absolute path of the `.dtx` file (for example `mas.dtx` for MASTER). Never edit `.dtx` files.
- **Skin** (optional): `--skin "<absolute skin folder>"`, for example an NX skin such as `E:\Program\DTXManiaNX\System\GALAXY WAVE JPN`. Leave it out to render in the bundled CX Neon skin.
- **Scroll speed** (optional): `--scroll-speed <n>`, where 400 means 4.0x.
- **Output folder:** the user's videos folder, for example `%USERPROFILE%\Videos\DTXManiaCX\renders`.

## 1. Build

Close any running game first: the build fails while the game's exe is locked.

On Windows, use the x86 SDK host, and point MonoGame's content tool at the x64 `dotnet`:

```bash
export PATH="/c/Program Files (x86)/dotnet:$PATH"
dotnet build DTXMania.Game/DTXMania.Game.Windows.csproj -p:DotnetCommand="C:\Program Files\dotnet\dotnet.exe" -v q -nologo
dotnet build DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj -v q -nologo
```

On macOS, build `DTXMania.Game/DTXMania.Game.Mac.csproj` instead.

## 2. Render

On Windows, run this from the repository root in PowerShell, as a background command. A 4-minute song takes about 2 minutes.

```powershell
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(0,0)
$env:PATH = "C:\Program Files (x86)\dotnet;$PWD\DTXMania.Game\bin\Debug\net10.0-windows\runtimes\win-x64\MMTools;$env:PATH"
dotnet DTXMania.VideoRecorder\bin\Debug\net10.0\dtx-video.dll render "<abs chart.dtx>" --output "$env:USERPROFILE\Videos\DTXManiaCX\renders" --skin "<abs skin folder>" --scroll-speed 400
```

- Park the mouse pointer at (0,0) first. If the pointer is over the game window, a hover on Title or Song Select can change the selection.
- The `MMTools` folder supplies `ffmpeg` and `ffprobe`. Verification needs `ffprobe` on PATH.
- The last line printed is `Published output: '<path>.mp4'`. The diagnostics are written to `<output>\diagnostics\<runId>\run.json`.
- If it fails with "No prepared chart is available", run it again. This flake happens now and then, and its cause is not known yet.

## 3. Verify

Run `MMTools\ffmpeg.exe` against the published MP4. Report what you checked.

- **Timeline:** read `run.json`. Check that `status` is `Completed`, and read the `capturedFrameCount` of each step (LeadReady, PreviewReady, PerformanceReady, ResultCompleted). Also read `hold` (baseline, target and observed frames, and overshoot).
- **Silent lead:** `ffmpeg -t 0.45 -i <mp4> -af volumedetect -vn -f null NUL` should report a max_volume of about -91 dB.
- **Sound overall:** run `volumedetect` over the whole file. The mean should be well above -60 dB.
- **Visuals:** build a contact sheet and look at it. Use `-vf "select='lt(n\,48)*not(mod(n\,4))',scale=320:-1,tile=4x3"` for the lead, or crop a region over consecutive frames to check for flicker.

## 4. Share

Make a 480p preview from the scratchpad directory with two-pass x264:

```bash
ffmpeg -y -i <mp4> -vf scale=-2:480 -c:v libx264 -b:v 480k -pass 1 -an -f mp4 NUL
ffmpeg -y -i <mp4> -vf scale=-2:480 -c:v libx264 -b:v 480k -pass 2 -c:a aac -b:a 64k -movflags +faststart preview-480p.mp4
```

A 4-minute song comes to about 17 MiB. Project attachments must stay under 20 MiB. Send the 480p file and give the full path of the 720p MP4.

## Editing song assets

Only edit a song's audio, such as fading out the end of `preview.mp3`, when the user asks for it. Back up the original first as `<name>.bak` next to it. To fade the last N seconds:

```bash
ffmpeg -y -i preview.mp3.bak -af "areverse,afade=t=in:d=N,areverse" -c:a libmp3lame -b:a 192k -ar 44100 preview.mp3
```

Check the result by running `volumedetect` on 0.1 s windows through the fade.
