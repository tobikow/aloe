# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build Commands

Visual Studio 2026 (v145 toolset) for the native projects, Windows 10 SDK, and the .NET 10 SDK for the WPF app.

```
# From Visual Studio
# Open AirPlay.sln, then:
Ctrl+B (Build Solution)
F5 (Run with debugging)

# From x64 Native Tools Command Prompt
msbuild AirPlay.sln /restore /p:Configuration=Debug /p:Platform=x64
```

Output: `x64\Debug\aloe.exe`

**Startup Project**: AirPlayServer (set via right-click → "Set as Startup Project")

## Name

The app is called aloè, written in lower case with the accent in everything people read, and `aloe` in file, folder and registry names. The projects, folders and namespaces keep their former name `AirPlayServer`.

## Coding Rules

- When replacing or superseding code/files, always delete the old unused code/files. Never leave dead code or replaced files behind.

**Build dependency chain**: AirPlayLib (static lib) → airplay2dll (DLL) → AirPlayCore (DLL) → AirPlayServer (WPF exe). dnssd builds independently. The C# project depends on AirPlayCore through solution dependencies, not a ProjectReference.

### Runtime files

Everything lands in `x64\<Configuration>\` (x86: `<Configuration>\`):
- `aloe.exe`, `aloe.dll`, `.runtimeconfig.json`, `.deps.json` (WPF app, needs the .NET 10 Desktop Runtime)
- `AirPlayCore.dll`, `airplay2dll.dll`, `dnssd.dll`
- `SDL2.dll`, `avcodec-62.dll`, `avutil-60.dll`, `swscale-9.dll` (minimal LGPL FFmpeg 8.1.2)

AirPlayCore's post-build step copies the SDL2 and FFmpeg DLLs.

### Releases

Pushing a `vX.Y.Z` tag makes CI build with `/p:Version=X.Y.Z`, package `aloe-Portable-x64.zip` and the Inno Setup installer `aloe-Setup-x64.exe` (`installer/aloe.iss`), attest both and publish the release together with the FFmpeg source. Untagged builds are version 0.0.0; the in-app update check (`UpdateChecker.cs`, GitHub latest-release API) skips them.

### Build Caveats

- `legacy_stdio_definitions.lib` is linked for CRT compatibility.
- The C# project uses `TreatWarningsAsErrors`.

## Architecture Overview

### Solution Structure

| Project | Type | Language | Purpose |
|---------|------|----------|---------|
| **AirPlayLib** | Static lib | C | AirPlay 2 protocol: RAOP, pairing, crypto, audio decoding (AAC via FFmpeg, ALAC via Apple's decoder in `lib/alac`, chosen by the SETUP `ct`) |
| **airplay2dll** | DLL | C++ | Wraps AirPlayLib + FFmpeg H.264 decoding, exports `fgServerStart*/Stop/Scale` |
| **AirPlayCore** | DLL | C++ | Receiver, SDL2 video renderer, audio output; flat C API in `AirPlayCore.h` |
| **AirPlayServer** | WinExe | C# / WPF (.NET 10) | All UI: windows, settings, PIN prompt, tray, fullscreen, picture in picture |
| **dnssd** | DLL | C | mDNS/Bonjour, exports `DNSService*` |
| **MirrorSimAdapter** | Console exe | C++ | Headless JSONL adapter used by CI |
| **AirPlayLibSmokeTests** | Console exe | C | AAC-ELD decoder smoke test |

### Entry Point

`AirPlayServer/App.xaml.cs` → `OnStartup`: debug log (`--debug`), Bonjour check (`ap_check_bonjour`), host name, `Settings.Load()`, `MainWindow.StartReceiver()` (calls `ap_start` with the window's HWND), then shows the window unless `--tray`. `--minimized` starts minimized.

### UI ↔ native boundary (`AirPlayCore/AirPlayCore.h`, mirrored by `AirPlayServer/Native.cs`)

- `ApConfig` (receiver name, PIN on/off, resolution, quality, screen cast, volume) is pushed with `ap_set_config` whenever a setting changes.
- `ApStats` is polled by the UI (`ap_get_stats`, 250 ms for the panel, 1 s for diagnostics). Packed to 4 bytes on both sides.
- `ApCallbacks` fire on native threads: connection changed, video size changed, PIN request/closed, key up and double-click from the video window. `NativeCallbacks` only queues them onto the WPF dispatcher; never block in them.
- `ap_set_now_playing`, `ap_get_picture` (two-call: size, then pixels), `ap_record_start`/`ap_record_stop`; `recordingFinished` reports the saved files.
- `ApAudioFx` and `ApVideoFx` (equalizer, picture filters) go through `ap_set_audio_fx` and `ap_set_video_fx`, also before `ap_start`.
- Keep the C struct and the C# struct field-for-field identical.

### Threading Model

- **WPF UI thread**: all windows, settings, tray. Calls every `ap_*` export.
- **Render thread** (AirPlayCore): owns SDL. Creates the video child window (`AirPlayCoreVideo`, parented to the WPF window, PerMonitorV2), `SDL_CreateWindowFrom`, renderer, clean feed; runs `CSDLPlayer::loopEvents`. WPF hosts the child through `VideoHost` (HwndHost).
- **Network/decoder threads** (airplay2dll): `outputVideo`, `outputAudio`, `setConnected`, `requestPinApproval`.
- **SDL audio thread**: `sdlAudioCallback`.
- **Recorder thread** (`CRecorder`, only while recording) and **media controls thread** (`CMediaControls`, WinRT MTA).

The child window and the WPF window are on different threads, so their input queues are attached. `CSDLPlayer::start`/`stop` wait with `MsgWaitForMultipleObjects(QS_SENDMESSAGE)` to keep servicing sent messages. Shutdown order matters: `VideoHost.Dispose()`, then `ap_stop()`, then close windows (see `MainWindow.Quit`).

SDL only tracks keyboard focus for foreground windows, which a child never is, so key-ups and the cursor are handled in `CSDLPlayer::videoWindowProc`.

### Key Data Flow

```
Network → raop.c/airplay.c → FgAirplayChannel (FFmpeg H.264→YUV420P)
       → CAirServerCallback → CSDLPlayer::outputVideo (copy into YUV double buffer)
       → Render thread: CVideoFx::Apply (picture filters, skipped when neutral)
       → paced SDL_UpdateYUVTexture → SDL_RenderCopyEx (mirror/flip) → present
```

`CVideoFx` (`VideoFx.cpp`) filters on the CPU (SSE2, split over the thread pool) into its own planes; the staged frame stays as sent, so a settings change filters it again. The scalar and SSE2 paths must give identical results; `tests/AirPlayLibSmokeTests/VideoFxTests.cpp` checks that.

### Capture and media controls

- `CRecorder` (`Recorder.cpp`) writes MP4 with a Media Foundation sink writer. `uploadStagedFrame` pushes the filtered planes, `sdlAudioCallback` the samples before volume and equalizer; both only copy into a queue, which is large enough for the half second an encoder takes to start. Each picture size gets its own file. `mfplat.dll` and `mfreadwrite.dll` are delay-loaded because Windows N lacks them.
- `Picture.cpp` holds the conversions (orientation, BGRA, BT.709 NV12); `tests/AirPlayLibSmokeTests/PictureTests.cpp` checks them.
- `CMediaControls` (`MediaControls.cpp`, C++/WinRT, the only C++17 file) shows the track in the Windows media controls. Windows hides a player with play and pause both disabled, so they stay enabled even without remote control.
- `MainWindow.Music.cs` shows music in fullscreen (`MusicPanel` over `HomePanel`), on a dark ground taken from the cover (`FindTint`). It is always dark, so its controls use their own style and not the theme. The sender reports the track position only at a start, a seek or a new track; `CSDLPlayer` counts on with the audio that arrives (`ApStats.trackPosition`).
- C# side: `MainWindow.Capture.cs` (buttons, shortcuts, notifications) and `Capture.cs` (files, clipboard).

### Connect iPhone (C# only)

- `PhoneServer.cs`: HTTP/1.1 server on a `TcpListener` (default port 7010, `[Phone]` in the settings). `HttpListener` would need administrator rights and Kestrel another runtime. Every `/api/` request needs the key in the `X-Key` header; the link carries it after `#`, so it is never part of a request line. Keep both switches off by default, and keep links limited to http and https.
- `PhonePage.html` is embedded and has no external resources (the Content-Security-Policy forbids them). It is served over plain HTTP, so `navigator.clipboard` and other secure-context features are missing on the phone.
- `MainWindow.Phone.cs`: starts and stops the server, `PhoneHost` moves clipboard and links to the UI thread. `RemoteInput.cs`: `SendInput`, lets go of held buttons after 10 s of silence. `QrCode.cs`: encoder for versions 1 to 6, level M.
- `PhoneServer.cs` and `QrCode.cs` use nothing else of the app, because `tests/PhoneLinkTests` compiles them by themselves.

### AirDrop

- NekoDrop is installed separately and stays a separate program: GPL-2.0-only code cannot be linked into this app, which contains GPL-3.0 code (PlayFair). Do not copy its code either; talk to it over its interfaces.
- `AirDropEngine.cs`: child process `nekodrop-engine.exe airdrop`, one JSON object a line on stdin and stdout. It always asks (never pass `--take-all`); who is trusted is decided in `MainWindow.AirDrop.cs`, only by the checked Apple ID (`account`), never by name.
- `AirDropRadio.cs`: pipe `\\.\pipe\nekodrop` to `NekoDropService` (checks that the system owns it). Modes `dedicated`, `concurrent`, `off`; `client-quit` pauses until the next `client-open`.
- `AirDropSetup.cs` pins version, size and SHA-256 of the setup. To move to a new version, change all three and run `tests/AirDropTests` with the new engine.
- `MainWindow.UpdateAirDrop` runs every 3 s and starts whatever is missing. It stays out of the way while NekoDrop's own `nekodrop.exe` runs.
- The real engine only accepts connections on the interface `awdl0`.

### iPhone app (`ios/`)

- `aloè` (SwiftUI, iOS 16; target `PCRemote`): `App` is the app, `Share` the share extension, `Shared` is compiled into both. It is a client of `PhoneServer.cs`; change both together.
- There is no Mac here. `.github/workflows/ios.yml` generates the project with XcodeGen from `project.yml`, builds the unsigned `aloe.ipa`, runs the tests in the simulator against `PhoneLinkTests --serve` and force-pushes app, logs and screenshots to the `ios-build` branch. Mac minutes cost several times as much where they are not free, so collect changes before pushing.
- The ad-hoc signature only carries the entitlements for the tool that installs the app. That tool may rename the app group, so `PCStore` reads its name from the embedded profile; without a group the extension asks for the link itself.
- Texts are English in the code, with Polish in `pl.lproj`.

### Synchronization (CSDLPlayer)

- `m_mutexVideo`: YUV buffers and video texture
- `m_mutexAudio`: audio queue
- `m_mutexConfig`: `ApConfig` copy, read once per frame into `m_frameConfig`
- `m_mutexStats`: `ApStats` snapshot written once per frame
- `m_mutexPinApproval` + `m_eventPinApproval`: PIN states IDLE/WAITING/SHOWING_CODE with a generation counter
- Interlocked flags: `m_yuvReady`/`m_yuvReadIdx`/`m_yuvWriteIdx`, `m_rotationAngle` (UI writes, render applies), `m_zoomResetPending`, `m_capturePrivacyActive`, `m_shuttingDown`, `m_quitRequested`

### Capture exclusion

`SetWindowDisplayAffinity` is applied from C# on the UI thread: the main window for capture privacy and Screen Cast "Hide interface", the PIN window for "Hide PIN". The clean feed (`CCleanFeedOutput`) is a separate SDL window kept behind the WPF window.

### Settings

`Settings.cs` reads/writes `%APPDATA%\aloe\settings.ini` through `IniFile` (UTF-8, compatible with files from the Windows profile API, unknown keys kept). The file of AirPlay Server, the former name, is copied over once, and its autostart entry moves (`MoveAutoStart`). Saves are debounced by 1 s and done on quit. Autostart is `HKCU\...\Run\aloe` = `"<exe>" --tray`. While it is on, `App.UpdateCrashRestart` registers the app with `RegisterApplicationRestart`, and unexpected errors end in `FailFast` instead of a message so that Windows starts it again.

### Audio Pipeline

- SDL audio spec: `AUDIO_S16SYS`, system device rate (queried via WASAPI), 1024 sample buffer
- Closed-loop linear resampler keeps the queue near 8 frames (max 20, ±0.5% correction)

## UI

The look is the aloe plant: `scripts/brand.py` draws plant, mark and wordmark for the app (`Brand.xaml`), the README and the iPhone app; `AirPlayServer/GenerateIcon.ps1` then renders the icons. Never edit the drawings by hand.

- `Theme.cs` lays the palette over WPF's Fluent theme (`ThemeMode="System"`, follows light/dark) and colors the title bars. New controls get their colors from the theme brushes via `DynamicResource`. Own brushes: `BrandGround`, `BrandHeading`, `BrandField`, `BrandPaper`, and `BrandLive`, the coral of the flower, only for what goes on right now (connected, recording).
- Controls have the shape of a leaf: two round corners, two sharp ones (`ControlCornerRadius` in `App.xaml`, `.leaf()` in Swift, `--leaf` in `PhonePage.html`).
- No boxes around settings: `Card` is a row with a line below it. `PageTitle`, `SectionHeader`, `Description`, `Warning`, `ToggleSwitch` and `HomeRow` are in `App.xaml`.
- The phone page and the iPhone app use the same palette (`ios/Shared/Colors.xcassets`). No gradients, no color from the Windows accent.

| Key | Action |
|-----|--------|
| H | Toggle session controls panel |
| Ctrl+Shift+H | Toggle capture privacy |
| P | Toggle picture in picture |
| F / double-click | Toggle fullscreen (Esc exits) |
| Space, Left, Right | Play/pause, previous, next (music in fullscreen) |
| F1 | Diagnostics window |
| R | Rotate 90° |
| S | Screenshot |
| Ctrl+R | Start/stop recording |
| V | Toggle picture filters |

## Key Constants

- AirPlay ports: 5001 (RAOP), 7001 (mirroring) — hardcoded in `CAirServer::start`
- Receiver restart after name/PIN/resolution changes: 1 s debounce, only while idle
- Cursor auto-hide over the video and over fullscreen music: 5000 ms

## Quality Presets

| Preset | FPS | Scaling |
|--------|-----|---------|
| 0 Best | 30 | best |
| 1 Balanced (default) | 60 | best |
| 2 Low latency | 60 | linear |

## External Dependencies

All pre-built in `external/`:
- **SDL2 2.30** — video rendering and audio output
- **FFmpeg 8.1.2** — minimal LGPL build with only AAC and H.264 decoders

Vendored source: Apple ALAC decoder (Apache-2.0) in `AirPlayServerLib/lib/alac`, unmodified; libplist (LGPL) in `AirPlayServerLib/lib/plist`, compiled into AirPlayLib.

aloè is GPL-3.0, which PlayFair requires. A new or removed component also changes `THIRD_PARTY_NOTICES.md` and the step "Collect the app and its licenses" in `build.yml`.
