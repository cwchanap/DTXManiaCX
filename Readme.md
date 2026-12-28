DTXManiaCX
===========

[![Ask DeepWiki](https://deepwiki.com/badge.svg)](https://deepwiki.com/cwchanap/DTXManiaCX)

DTXManiaCX is a drum rhythm game: notes scroll down ten drum lanes and you hit
them in time with the music, on a keyboard or an electronic drum kit. It is a
rewrite of DTXMania in .NET 10 with MonoGame, so it runs natively on Windows and Apple Silicon Macs, and it plays
existing DTXMania song packs.

- [Playing the game](#playing-the-game)
- [Developing DTXManiaCX](#developing-dtxmaniacx)

---

## Playing the game

### What you need

- **Windows:** 64-bit Windows (x64).
- **macOS:** an Apple Silicon Mac (M1 or later) running macOS 15 or later.
  Intel Macs are not supported.

Nothing else to install: the downloads include everything the game needs.

### Download and install

Get the newest build from the
[Releases page](https://github.com/cwchanap/DTXManiaCX/releases/latest).
A new release usually comes out on Monday when there have been changes.

**Windows**

1. Download `DTXMania-Setup-<version>.exe`.
2. Run it and follow the installer. It installs for your user account by
   default, so it doesn't need administrator rights.
3. Start **DTXManiaCX** from the Start menu (or the desktop shortcut if you
   ticked that box).

The installer isn't code-signed, so Windows SmartScreen may warn you the first
time. Choose **More info**, then **Run anyway**.

**macOS**

1. Download `DTXMania-<version>-arm64.dmg` and open it.
2. Drag **DTXMania** into the **Applications** folder.
3. Open it from Applications.

The app isn't notarized by Apple, so the first launch of a copy you
downloaded from the Releases page is blocked with a warning that macOS can't
check it for malicious software. Open **System Settings → Privacy & Security**,
scroll down and click **Open Anyway**.

If macOS instead says the app **is damaged** and should be moved to the Trash,
don't try to get past that warning: it can mean the copy is corrupted or was
changed. Delete it and download a fresh DMG from the
[Releases page](https://github.com/cwchanap/DTXManiaCX/releases/latest).

### Adding songs

The game ships with a small **Practice song** box (pop, jazz, punk and metal
beats) so you can play straight away. To add your own songs:

1. Get DTXMania song packs or charts. Each song is a folder holding its chart
   file and audio, exactly as DTXMania packs are distributed.
2. Copy them into the default song folder:
   - Windows: `%LOCALAPPDATA%\DTXManiaCX\DTXFiles`
   - macOS: `~/Library/Application Support/DTXManiaCX/DTXFiles`
3. Or keep them anywhere you like and point the game at them: **Config →
   System → Song Folders**, choose **Add Folder**, then **Apply**. The song
   list reloads with the new folder.

Supported chart files:

- DTXMania and related formats: `.dtx`, `.gda`, `.g2d`, `.bms`, `.bme`, `.bml`
- Guitar Pro tabs (`.gp`, `.gpx`, `.gp5`, `.gp4`, `.gp3`) and MusicXML
  (`.musicxml`, `.mxl`). The drum track is converted into a chart when the
  song list loads. These play without drum sounds, and MuseScore users should
  export to MusicXML first (`.mscz` can't be read).

Song audio can be WAV, MP3 or OGG.

### Controls

Menus use the arrow keys, **Enter** to choose and **Escape** to go back. During
a song, **Page Up** / **Page Down** change the scroll speed.

Default drum keys:

| Lane | Key |
| --- | --- |
| Left cymbal | `A` |
| Hi-hat | `J` |
| Left pedal | `G` |
| Snare | `S` |
| High tom | `K` |
| Bass drum | `Space` |
| Low tom | `L` |
| Floor tom | `F` |
| Cymbal | `D` |
| Ride | `;` |

To change them, open **Config → Drums → Drum Key Mapping**. Menu keys are under
**Config → System → System Key Mapping**.

### Playing with an electronic drum kit

Connect the kit to the computer as a MIDI device (usually over USB) before
starting the game; a kit plugged in later isn't picked up until you restart.
There are no default pad bindings, so set them once:

1. Open **Config → Drums → Drum Key Mapping**.
2. Select a lane and press **Enter**.
3. Hit the pad (or pads) you want on that lane, then press **Escape**.
4. Repeat for each lane.

On the same screen, **Left** / **Right** pick one of a lane's bindings; then
**-** and **+** adjust that pad's velocity threshold (useful if light ghost
hits register) and **Delete** removes it.

### Coming from DTXManiaNX

You can bring your DTXManiaNX scores across:

1. Add your DTXManiaNX song folders under **Config → System → Song Folders**
   (see [Adding songs](#adding-songs)) and let the song list reload.
2. Then choose **Config → System → Import NX Scores**.

The import reads the `.score.ini` file that DTXManiaNX keeps next to each
chart, and only for songs already in the list, so leave those files where they
are and add the folders first.

### Updates

- **Windows:** when a new version is out, the title screen shows **UPDATE
  AVAILABLE**. Press **F9** (or click it) and choose **UPDATE NOW**; the game
  downloads and installs it for you.
- **macOS:** download the new `.dmg` from the Releases page and drag it into
  Applications again, replacing the old copy.

### Where your data lives

Settings, scores, song folders, custom skins and crash reports are kept here:

- Windows: `%LOCALAPPDATA%\DTXManiaCX`
- macOS: `~/Library/Application Support/DTXManiaCX`

Uninstalling or replacing the app leaves this folder alone, so your scores
survive updates.

### Skins

The game comes with its own **CX Neon** look. To use a custom skin, give it its
own named folder inside the `System` folder in the data folder above (for
example `System/MySkin/`, holding the skin's `Graphics/`, `Sounds/` and so on),
then choose it under **Config → System → Skin**. Don't put a skin's `Graphics/`
or `Sounds/` folders straight into `System/`: they would hide the bundled skin
(see [Common problems](#common-problems)). See [`System/README.md`](System/README.md) for
details.

### Common problems

- **macOS can't check the app for malicious software:** use **Open Anyway**
  as described in [Download and install](#download-and-install).
- **macOS says the app is damaged:** delete that copy and download a fresh
  DMG from the Releases page.
- **My songs don't show up:** check the folder is listed under
  **Config → System → Song Folders**, and that each song folder contains a
  supported chart file. The game looks for new and changed songs each time it
  starts, so restart it after copying in new songs.
- **The game looks wrong after I used custom skin files:** switch the skin back
  to **Default** under **Config → System → Skin**. An old `System/Graphics`,
  `System/Sounds` or `System/Script` folder left in the data folder can hide
  the bundled skin; remove it by hand (the game never deletes your files).
- **The game crashed:** a report is saved in the `CrashReports` folder inside
  the data folder. Attach it when you
  [open an issue](https://github.com/cwchanap/DTXManiaCX/issues).

---

## Developing DTXManiaCX

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Git
- **macOS:** an Apple Silicon Mac and the Xcode Command Line Tools
  (`xcode-select --install`). The first Mac build downloads FFmpeg 7.0.2 and
  compiles a small audio/video runtime from it, which takes a few minutes; later
  builds reuse the copy cached in `~/Library/Caches/DTXManiaCX/ffmpeg`.
- Optional: [`just`](https://github.com/casey/just) for the shortcuts below.
- Optional, only for the asset pipelines in `tools/`: Python 3 with Pillow,
  and ffmpeg on `PATH`.

### Build and run

```bash
git clone https://github.com/cwchanap/DTXManiaCX.git
cd DTXManiaCX

# macOS
dotnet run --project DTXMania.Game/DTXMania.Game.Mac.csproj

# Windows
dotnet run --project DTXMania.Game/DTXMania.Game.Windows.csproj
```

With `just` installed, `just run` picks the right project for your OS,
`just build` builds it, and `just` on its own lists every recipe.

There are two game projects because MonoGame uses a different backend per
platform: `DTXMania.Game.Windows.csproj` (WindowsDX) and
`DTXMania.Game.Mac.csproj` (DesktopGL). Both build the same shared code.

To run the game against a throwaway data folder instead of your real one, set
`DTXMANIA_APPDATA_ROOT` to any directory before launching.

### Tests

```bash
# Unit tests (the same project on Windows and macOS)
dotnet test DTXMania.Test/DTXMania.Test.csproj        # or: just test

# With coverage, results in ./TestResults
just test-cov

# Automation library and video recorder
dotnet test DTXMania.Automation.Tests/DTXMania.Automation.Tests.csproj
dotnet test DTXMania.VideoRecorder.Tests/DTXMania.VideoRecorder.Tests.csproj

# Asset pipeline tests
python3 -m unittest discover -s tools/skingen -p "test_*.py"
python3 -m unittest discover -s tools/sfxgen -p "test_*.py"
python3 -m unittest discover -s tools/practicegen -p "test_*.py"
```

Tests that need a real graphics device are reported as **Skipped** unless you
set `DTXMANIACX_ENABLE_GRAPHICS_TESTS=1` (don't set it on macOS CI; it aborts
the run there).

The end-to-end tests launch the real game and drive it over its JSON-RPC API:

```bash
# Harness tests only, no game launch (on macOS add -p:EnableWindowsTargeting=true)
dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E-Support"
```

The full gameplay smoke test is Windows only. It also runs the `dtx-video`
render smoke, so build the recorder first and have `ffmpeg` and `ffprobe` on
`PATH`. In PowerShell:

```powershell
dotnet build DTXMania.VideoRecorder/DTXMania.VideoRecorder.csproj -c Debug
$env:DTXMANIA_E2E_GAME_PROJECT = "DTXMania.Game/DTXMania.Game.Windows.csproj"
dotnet test DTXMania.E2E/DTXMania.E2E.csproj --filter "Category=E2E"
```

### Repository layout

| Path | What's in it |
| --- | --- |
| `DTXMania.Game/` | The game. Shared code under `Lib/`, plus the two platform `.csproj` files |
| `DTXMania.Test/` | xUnit unit tests |
| `DTXMania.E2E/` | End-to-end tests that launch the game out of process |
| `DTXMania.Automation/` | Shared JSON-RPC client and process driver used by E2E and the recorder |
| `DTXMania.VideoRecorder/` | `dtx-video`, a CLI for OBS recording and offline gameplay rendering ([setup](docs/video-recorder/)) |
| `MCP/` | Model Context Protocol server that lets AI assistants drive the game |
| `System/` | The bundled CX Neon skin (generated, don't hand-edit) |
| `tools/` | Skin, sound and practice-song generators, and the macOS FFmpeg builder |
| `installer/` | Windows Inno Setup script and macOS DMG builder |
| `docs/` | Architecture notes, proposals and verification evidence |

For a deeper tour of the architecture and coding conventions, read
[`CLAUDE.md`](CLAUDE.md). Asset pipelines are covered in
[`tools/README.md`](tools/README.md) and the skin in
[`System/README.md`](System/README.md).

### Contributing

- Branch from `main` and open a pull request against it.
- CI ([`build-and-test.yml`](.github/workflows/build-and-test.yml)) runs on
  every push to `main` and on pull requests that aren't drafts. It builds and
  tests on Windows, and on Linux builds the DesktopGL project, runs the
  `Category=LinuxCase` tests and smoke-tests offline rendering under Xvfb. The
  macOS job and the gameplay E2E smoke on Windows run only on pushes to `main`
  and manual runs.
- Commit messages follow Conventional Commits (`feat:`, `fix:`, `refactor:`).
- Run `dotnet format` before pushing (`.editorconfig`: 4 spaces, LF line
  endings). CI fails the Windows job if `dotnet format --verify-no-changes`
  finds anything.

### How releases are made

Releases are built by [`release.yml`](.github/workflows/release.yml):

- Every Monday at 00:00 UTC it tags the next patch version (`v0.0.x`) if `main`
  has new commits since the last release. Nothing is released otherwise.
- It can also be run by hand from the Actions tab, either bumping the patch,
  minor or major version or rebuilding an existing `v<major>.<minor>.<patch>`
  tag.
- It publishes a self-contained Windows build and packs it with Inno Setup
  (`DTXMania-Setup-<version>.exe`), and an `osx-arm64` build packed into an
  ad-hoc-signed DMG (`DTXMania-<version>-arm64.dmg`).
- Both legs validate the bundled skin before packaging. The GitHub release
  gets generated notes plus the FFmpeg source and build provenance that the
  LGPL requires.

Windows players get the new version through the in-game updater, which reads
the latest GitHub release.
