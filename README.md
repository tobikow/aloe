<p align="center"><img src="docs/images/aloe.svg" alt="aloè" width="100%"></p>

aloè makes a Windows PC a good neighbor of the iPhone. It receives AirPlay video, music and screen mirroring, exchanges files over AirDrop, shares the clipboard, and lets the phone control the PC.

<p align="center"><img width="760" src="docs/images/home.png" alt="Home screen: the PC is ready for Screen Mirroring, AirDrop and the phone connection are on"></p>
<p align="center"><img width="380" src="docs/images/airdrop.png" alt="AirDrop window"> <img width="430" src="docs/images/settings.png" alt="Settings window"></p>

aloè grew out of [AirPlayServer](https://github.com/xenos1337/AirPlayServer) by xenos1337 (MIT license), which goes back to [fingergit/airplay2-win](https://github.com/fingergit/airplay2-win). It is developed on its own and takes no updates from them.

It is an unofficial, free and open source project, not made, approved or supported by Apple. AirPlay and AirDrop work here because others found out how they work, so an update from Apple can break them. Films and shows with copy protection do not play.

## Install

1. Install [Bonjour for Windows](https://support.apple.com/kb/DL999) if it is not already installed. iTunes also includes Bonjour.
2. From the [latest release](https://github.com/tobikow/aloe/releases/latest), download one of:
   - `aloe-Setup-x64.exe`: the installer. It also installs the .NET 10 Desktop Runtime if needed and allows the app through Windows Firewall.
   - `aloe-Portable-x64.zip`: extract it anywhere and run `aloe.exe`. Needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).

The app warns you at startup if Bonjour is missing. If its service is not running, the app offers to start it; Windows asks for administrator permission. If the receiver becomes unavailable later, the home screen shows a `Restart Bonjour service` button.

Only one aloè runs at a time. Starting it again brings the running window to the front.

### Updates

Release builds check GitHub daily. The update window shows the release notes. **Update now** downloads the installer or portable ZIP for this copy, verifies its SHA-256 checksum and restarts the receiver when the session and any PIN prompt have ended. **Later** waits until the next check. **Skip this version** also skips background installation of that release.

Open **Settings → Updates** to see your version and the last check. **Check for updates** offers even a skipped release. Turn off **Allow update checks** to disable all checks and background updates.

**Update automatically in the background when idle** is off by default. It waits for three minutes of receiver inactivity and checks again before installing, so a reconnect delays the update. The receiver returns to its previous window or tray state and shows the new version when you open it.

Portable copies need a writable folder. If Windows needs administrator approval for an installed copy, the app asks you to update. If an update fails, the app offers a retry and waits for your approval for that release. Newer releases remain eligible for automatic updates.

### Requirements

- Windows 10 or later, x64
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- Apple Bonjour for Windows, used for device discovery over mDNS

## Features

- Screen mirroring and audio from iOS and macOS; unsupported standalone URL/HLS playback is not advertised
- Audio-only AirPlay, such as music sent from Spotify or Apple Music, including Apple Lossless (ALAC) streams. The home screen shows the track, artist and cover art, with play/pause, previous/next and device volume buttons that control the sender. `Full screen` or `F` fills the screen with the cover, the track and its time
- The music shows up in the Windows media controls too, so media keys work while the app is in the background
- Screenshots and recordings of the mirrored screen
- AirDrop with iPhone, iPad and Mac, without an app on them, for PCs with a supported Wi-Fi card
- Photos, files, text and links from the iPhone to the PC, a shared clipboard, and the iPhone as touchpad and keyboard, all in the phone's browser
- 30 and 60 FPS quality presets
- GPU texture upload and YUV to RGB conversion
- Frame pacing for smoother playback
- Live window resizing
- Receiver resolution matched to a monitor or set manually
- Automatic Bonjour service advertisement

## Use aloè

1. Start aloè.
2. Open Control Center on an iPhone or iPad, or open the AirPlay menu on a Mac.
3. Select the Windows PC from the list.
4. Start mirroring or playback.

### Receiver resolution

Open `Settings` and use `AirPlay resolution` to control the display size advertised to macOS. `Match monitor` is the default: while the receiver is idle, move its window to the Windows monitor you want to match. The advertised size follows that monitor's current mode.

Select `Custom` to enter an exact width and height, such as `1920 x 1080` or `2560 x 1440`. Resolution changes are applied when the receiver is idle. Stop and reconnect Screen Mirroring on the Mac to negotiate the new size; an active stream is never interrupted.

### Debug logging

To collect diagnostics for playback or audio-output switching issues, start the
server with `aloe.exe --debug`. A new timestamped log is written for
each run under `%LOCALAPPDATA%\aloe\logs` (or the system temporary
directory if `LOCALAPPDATA` is unavailable). The log includes startup and
shutdown, connection/device identifiers, AirPlay protocol messages, playback
and volume callbacks, thread IDs, and unhandled exception details. Each session
also writes a per-frame timing CSV (`*-perf.csv`) next to the log. Debug mode
is opt-in and does not create log files during normal launches. Press `F1`
while connected for live diagnostics without logging.

### Settings and firewall

Settings are stored in `%APPDATA%\aloe\settings.ini`. Those of AirPlay Server
are copied there on first start.

If Windows Firewall blocks the receiver, the home screen says so and offers to
allow it on private networks (administrator permission required). On a network
set to Public it links to the network settings instead.

### Optional AirPlay PIN

Enable `Require PIN` in `Settings` to approve new connections with a temporary four-digit code. The PIN exists only in memory for the current server session and is never written to disk.

`Hide PIN from screen capture` protects the code from supported Windows recording APIs. After you accept a connection, aloè excludes the PIN window from capture and waits one second before displaying the PIN. If Windows cannot enable capture exclusion, the app does not display the PIN.

### Controls

| Key | Action |
|-----|--------|
| `H` | Toggle session controls |
| `Ctrl+Shift+H` | Toggle capture privacy |
| `P` | Toggle picture-in-picture mode |
| `F` or double-click | Toggle fullscreen, for the video and for music |
| `Space`, `Left`, `Right` | Play or pause, previous and next track while music is in fullscreen |
| `F1` | Toggle diagnostics while connected |
| `R` | Rotate video 90 degrees clockwise |
| `S` | Save a screenshot and copy it to the clipboard |
| `Ctrl+R` | Start or stop recording |
| `V` | Turn the picture filters on or off |
| Mouse wheel | Zoom from fit to 5x |
| Left-drag while zoomed | Pan the video |
| Mouse movement | Show the cursor; it hides after five seconds |

While a device is connected, the session controls are shown in a panel beside the video. Hide it with the arrow button at its top or `H`; the arrow on the right edge brings it back. Closing the window during a session ends the session and returns to the home screen. They include `Hide from captures`, which keeps the receiver visible on the local monitor, excludes its window from supported Windows capture APIs, and sends a black frame to the clean feed. Turn the switch off or press `Ctrl+Shift+H` to end it.

Select `Picture in picture` or press `P` to open a small, borderless window that stays above other apps. PiP keeps the current device's aspect ratio when resized. Drag the strip along the top to move it, and use its close button or press `P` again to restore the previous window size, position, and maximized state. PiP also closes when the device disconnects.

### Always ready to connect

Turn on `Start aloè when you sign in` and `Hide to system tray when closing the window` in `Settings`. The receiver then starts with Windows in the notification area, the close button only hides its window, and Windows starts it again if it crashes. The PC has to be awake: a device cannot connect while it sleeps. `Quit` in the tray menu still ends the app.

### Screenshots and recordings

`S` saves the picture in full size as PNG and copies it to the clipboard. `Ctrl+R` records picture and sound to an MP4 file (H.264 and AAC, encoded by the video card where possible). Both are also under `Capture` in the session controls. Filters, rotation and mirroring are included; zoom, volume and the equalizer are not. Files go to `Pictures\aloe` unless another folder is set in `Settings`.

When the picture changes size, for example because the phone is turned, the recording goes on in another file with a number at its end. Recording needs the media features of Windows, which N editions offer as the optional Media Feature Pack.

### AirDrop

`AirDrop` on the home screen or in the tray menu sends and receives files like a Mac does. It needs the open source program [NekoDrop](https://github.com/zheznanohana/nekodrop) (GPL-2.0), which has a Wi-Fi driver, a service and an AirDrop engine; this app downloads its setup, checks the checksum and runs it when you choose `Install`. It works with [the Wi-Fi cards NekoDrop supports](https://github.com/zheznanohana/nekodrop#supported-wi-fi-cards) and with Bluetooth turned on.

- **Receive:** devices see the PC in their AirDrop sheet. A window in the corner of the screen asks before anything is saved, to `Downloads\AirDrop` unless another folder is set. `Always accept from this Apple ID` is only offered if the sender's Apple ID could be checked.
- **Send:** choose files or drop them on the window, then choose the device. On an iPhone, unlock the screen and set AirDrop to `Everyone for 10 Minutes`.
- **Wi-Fi card:** `Only for AirDrop` suits PCs that are online by cable. `Also for internet` lets the card do both; Windows then shows the connection as a network adapter named `nekodrop`. Turning AirDrop off, or `Quit` in the tray menu, gives the card back to Windows.

The setup makes a certificate for the driver that this PC then trusts, and deletes its key. To remove everything, uninstall `nekodrop` in Windows Settings. NekoDrop's own app is not started; if you open it, this app leaves AirDrop to it until you quit it.

### Connect iPhone

`Connect iPhone` on the home screen or in the tray menu opens a page of this PC on the phone. No app is needed there. It works without AirPlay, as long as aloè runs and both are on the same network.

1. Open `Connect iPhone` and turn it on.
2. Scan the code with the iPhone's camera.
3. To keep the page, choose `Share`, then `Add to Home Screen` in Safari.

The page sends photos and files, puts text on the PC's clipboard, fetches the text that is there, and opens web links on the PC. Files go to `Downloads\iPhone` unless another folder is set. With `Let the phone control mouse and keyboard` turned on as well, the phone is a touchpad, a keyboard and a media remote. Programs that run as administrator do not react to it.

**Security:** both switches are off by default. The server answers only addresses of the local network, and only requests with the key that is part of the code. Anyone who has the code and is on your network can do what is turned on, and the connection is not encrypted, so others on that network could read along: use it at home, not on public Wi-Fi. `New code` locks out every phone that has the old one. Text that a password manager marks as private is not given to the phone.

If the page stops opening, the PC may have a new address. Choose the one that ends in `.local` before you scan, or set a fixed address in the router.

#### Shortcuts

The Shortcuts app can do the same without the page, for example from the share sheet. Use `Get Contents of URL` with a header named `X-Key`. Its value is the part after `#` in the link from `Copy link`.

| Request | Body | Result |
|---------|------|--------|
| `POST /api/clipboard` | Text, or JSON with `text` | Puts the text on the PC's clipboard |
| `GET /api/clipboard` | | Returns the text on the PC's clipboard |
| `POST /api/link` | Text, or JSON with `url` | Opens an `http` or `https` link on the PC |
| `POST /api/upload?name=photo.jpg` | File | Saves the file; without a name it gets the date and time |

#### iPhone app

`aloè` does the same as the page and adds typing as you go, dragging, and sending from the share menu of other apps. It needs iOS 16 and is not in the App Store: GitHub builds it, and you install it with your own Apple ID.

1. Download `aloe.ipa` from the `ios-build` branch of this repository.
2. Install the app with [Sideloadly](https://sideloadly.io/): connect the iPhone by USB, load the file, enter your Apple ID and choose `Start`. Keep the app extension (PlugIn), which is the entry in the share menu. Sideloadly needs iTunes and iCloud from Apple's website, not from the Microsoft Store.
3. On the iPhone, trust your Apple ID in `Settings > General > VPN & Device Management`, and turn on `Settings > Privacy & Security > Developer Mode`.
4. Open `aloè`, allow the local network and scan the code from `Connect iPhone`.

With a free Apple ID the app stops after 7 days and has to be installed again; Sideloadly can do that by itself. A free Apple ID also allows only three such apps at a time.

### Picture filters

Open `Picture filters` from the session controls or `Settings` to change how the mirrored video looks. Changes apply at once, also to a still picture and to the OBS clean feed.

- **Light:** brightness, contrast, gamma, shadows, highlights
- **Color:** saturation, temperature (warmer means less blue light), tint
- **Detail:** sharpness, noise reduction for compression noise on weak Wi-Fi
- **Invert colors:** all colors, or brightness only, which turns white pages dark and keeps the colors
- **Orientation:** mirror left and right, flip upside down; both also work with the filters off

Presets: Original, Vivid, Movie, Gaming, Sharp text, Weak Wi-Fi cleanup, Night, Sepia, Black and white, Dark mode. Hold `Hold to see original` to compare, double-click a slider's name to reset it, and press `V` during a session to turn the filters on or off.

### Screen Cast and the OBS clean feed

Enable `Screen Cast mode` from the session controls to create a separate video-only window named `AirPlay Receiver - Clean Feed`. The normal receiver window remains available on the local display.

To use it in OBS:

1. Add a Window Capture source and choose the Windows 10/11 capture method.
2. Select `AirPlay Receiver - Clean Feed`.
3. Turn off `Capture Cursor` in OBS.

In Discord, open `Share Your Screen`, choose `Applications`, and select `AirPlay Receiver - Clean Feed`. The window exists only while a device is connected and aloè is rendering video.

The clean feed follows rotation, zoom, pan, and receiver window resizing. `Crop clean feed to video` removes letterboxing and pillarboxing. aloè hides the clean feed between sessions and restores it after a device reconnects.

`Hide interface from captures` excludes the local receiver from supported Display Capture paths on Windows 10 version 2004 and later. It is meant to keep controls out of a presentation. It is not DRM. Use Window Capture in OBS for the clean feed.

`Output volume` is the receiver's own volume on top of the sender's. Each new connection starts it at 30% or lower so a sender at full volume does not start loud; turn it up from the session controls.

### Quality presets

You can change the preset from the session controls while video is playing.

| Preset | FPS | Scaling | Intended use |
|--------|-----|---------|--------------|
| Best | 30 | Best available | Sharpest image |
| Balanced | 60 | Best available | Default setting |
| Low latency | 60 | Linear | Fastest response |

## Troubleshooting

### The device does not appear

- Check that Bonjour is installed and that `Bonjour Service` is running in `services.msc`.
- Put both devices on the same Wi-Fi network and subnet.
- Allow aloè through Windows Firewall on private networks.

### The device connects but video or audio does not play

- If Windows is running in a virtual machine, use bridged networking instead of NAT.
- Disconnect any VPN or proxy that may be intercepting the local connection.

## Build from source

The native projects target Visual Studio 2026 with the v145 toolset and a Windows 10 SDK.
The user interface is a WPF app and needs the .NET 10 SDK.
With Visual Studio 2022, build from a Developer Command Prompt using
`msbuild AirPlay.sln /restore /p:Configuration=Release /p:Platform=x64 /p:PlatformToolset=v143 /m`.

1. Clone the repository
   ```bash
   git clone https://github.com/tobikow/aloe.git
   ```

2. Open `AirPlay.sln` in Visual Studio.
3. In Solution Explorer, right-click `AirPlayServer` and select `Set as Startup Project`.
4. Build with `Ctrl+B` or run with `F5`.

The Debug executable is written to `x64\Debug\aloe.exe`.

Local builds use version `0.0.0` and skip update checks. After building Release for x64, run `dotnet run --project tests/UpdateTests/UpdateTests.csproj -c Release -- x64/Release` to test the updater against disposable copies without installing anything. `dotnet run --project tests/PhoneLinkTests/PhoneLinkTests.csproj -c Release` tests the server and the QR codes behind `Connect iPhone`, and `tests/AirDropTests/AirDropTests.csproj` the connection to the AirDrop engine. With the path of an installed `nekodrop-engine.exe` as its argument it also sends files between two real engines.

## Project layout

```text
AirPlayServer/
|-- AirPlayServer/           # WPF app (.NET 10): windows, settings, tray
|   |-- MainWindow.xaml      # Home screen, video host, and session controls
|   |-- SettingsWindow.xaml  # Receiver, updates and security settings
|   |-- UpdateInstaller.cs   # Verified installer and portable update handoff
|   `-- Native.cs            # Interop with AirPlayCore.dll
|-- AirPlayCore/             # Native DLL: receiver, SDL2 video, and audio
|   |-- AirPlayCore.h        # C API used by the WPF app
|   |-- CSDLPlayer.cpp       # Video and audio playback on a render thread
|   |-- CAirServer.cpp       # AirPlay server wrapper
|   `-- CAirServerCallback.cpp
|-- AirPlayServerLib/        # AirPlay 2 protocol library
|   `-- lib/                 # RAOP, pairing, crypto, and codecs
|-- airplay2dll/             # DLL wrapper and FFmpeg H.264 decoder
|-- ios/                     # iPhone app for Connect iPhone
|-- MirrorSimAdapter/        # Headless JSONL adapter, see its README
|-- docs/                    # Pictures and how-it-works.md
|-- tests/                   # Codec, protocol and update smoke tests
|-- dnssd/                   # Bonjour discovery DLL
|-- external/                # SDL2, FFmpeg, and other dependencies
`-- AirPlay.sln
```

## Contributing

Bug reports, ideas and pull requests are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) says how, [SECURITY.md](SECURITY.md) where to report security problems, and [ACCESSIBILITY.md](ACCESSIBILITY.md) what works with assistive technology.

## License

Copyright (C) 2026 tobikow. aloè is free software under the [GPL-3.0](LICENSE): you may use, share, change and even sell it, as long as you pass on its complete source code under the same terms. It comes without any warranty.

[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) lists the components by others with their authors and licenses.

## Credits

- [xenos1337](https://github.com/xenos1337/AirPlayServer) and [fingergit](https://github.com/fingergit/airplay2-win), whose receivers aloè grew out of
- Juho Vähä-Herttua ([ShairPlay](https://github.com/juhovh/shairplay)), dsafa22 (AirPlay 2 mirroring) and EstebanKubata ([PlayFair](https://github.com/EstebanKubata/playfair)), who worked out how AirPlay works
- [NekoDrop](https://github.com/zheznanohana/nekodrop), which makes AirDrop possible on Windows

Apple, AirPlay, AirDrop, iPhone, iPad and Mac are trademarks of Apple Inc.
