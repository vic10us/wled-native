# WLED Native

A native desktop controller for [WLED](https://kno.wled.ge) devices on **Windows, macOS and Linux**, built with
.NET 10 and [Avalonia 12](https://avaloniaui.net). It manages many WLED devices at once and talks to each one
through WLED's JSON API and WebSocket.

## Modes and finding the right look

WLED has about 180 effects and 70 palettes. The app keeps that manageable:

- **Three modes** (picked on first run, changeable from the sidebar). Nothing is removed in any mode; it's only tucked away.
  - **Beginner** starts at Home and opens a light on its looks only. A "More controls for this light" link shows the full controls for that light without changing the mode.
  - **Intermediate** starts at Home. A light's page has these tabs: Looks, Color, Effects, Presets, Segments, and Timer & Sync. Effects show speed and intensity only.
  - **Pro** opens straight onto a light. It adds a to-scale segment bar (drag the edges to resize, Ctrl+click to select several), every effect slider and option, the Info tab and Web UI.
- **Home** groups lights into rooms. Each light card shows an animated preview of what's on it, a power switch and a brightness slider. Tick several lights and a group bar appears: on/off, brightness, apply a look or a preset by name, match the open light, or save as a scene. **Scenes** remember how several lights look and apply them together.
- **Looks** are 48 curated effect + palette + settings combinations sorted into six moods: Cozy, Calm, Focus, Nature, Party and Seasonal. Rest the pointer on a look to try it on the lights; move away and the previous state comes back. Click to keep it. You can favorite a look, or save it as a device preset.
- **Smart effect picker**:
  - Effects are grouped into 13 families (for example Fire & heat, Water & sky, Sparkle & twinkle), each with a one-line description and a star or hide button.
  - "Only what works here" is on by default. It hides 2D-only effects on strips and sound-reactive effects on devices without the AudioReactive usermod.
  - Search covers every family.
  - The palette panel starts with palettes suggested for the selected effect, then lists every palette grouped by color. The groups are worked out from each palette's actual gradient. If an effect doesn't use a palette, the panel says so instead of listing palettes that do nothing.
- **Undo and Recent**: looks, effects, palettes, presets and scenes record what was on before. Ctrl+Z or the Recent rail goes back.
- **Ctrl+K** searches lights, looks, effects, palettes, presets, scenes and actions. Use ↑↓ and Enter to run one.

The curated data lives in `src/WledNative.Core/Catalog/effects.json` and `looks.json`, generated from WLED v0.15.3's `FX.cpp`. Effects the catalog doesn't know about go into a family based on their metadata (2D or audio), or into Other.

## Features (core control)

| Area | What you can do |
|---|---|
| **Devices** | Finds devices automatically (mDNS `_wled._tcp` plus each device's `/json/nodes` peer list), lets you add one by IP or hostname, and saves your list. Online, polling and offline states show live. Remove a device or open its web UI from the right-click menu. |
| **Multi-device** | Tick any devices to control them as a group: all on/off, group brightness, apply a preset **by name** on each device, and copy the selected device's look (colors, effect, palette, parameters) to the group. Effects and palettes are matched by name, so this works across firmware versions. |
| **Master** | Power, brightness, crossfade time, and a live LED preview over the WebSocket (`lv`) for both strips and 2D matrices. The preview can be off, a strip, or a **room view** that draws the lights installed in a kitchen, living room (TV backlight), bedroom, Christmas tree or house roofline, with glow and light spilling onto nearby surfaces. The setting is guessed from the light's room name and can be changed per light. Without live frames it approximates from the current colours. |
| **Try in app** | Play with looks, effects, colours and segments without changing the light: changes stay in the app and the preview runs WLED's own effect engine (the firmware's `FX.cpp`, compiled for the desktop, see `native/wledfx`). **Send to light** applies everything in one go; **Discard** goes back to what the light has. The same engine draws the preview when a light doesn't stream its LEDs. |
| **Colors** | Color wheel with hex/RGB/HSV input, three color slots (Fx/Bg/Cs, labelled by the effect's metadata), quick colors, random color, white channel (RGBW) and white balance (CCT). |
| **Effects** | Family-grouped, device-aware picker with 2D and audio badges. Speed, intensity, Custom 1-3 and Option 1-3 controls appear, hide and get their labels from `/json/fxdata`. |
| **Palettes** | Searchable list with gradient previews from `/json/palx`. Color-dependent palettes redraw when you change colors. Custom palettes are included. |
| **Segments** | Add, delete, select, power and dim segments. Edit name, start/stop (and Y for 2D), grouping, spacing and offset. Toggle reverse, mirror, freeze and the 2D-only options. Changes go to the selected segments, just as in the WLED UI. |
| **Presets & playlists** | Apply, save the current state as a new preset (with quick-load label, brightness, segment bounds and selected-only options), overwrite or delete a preset. A playlist editor covers entries, duration, fade, repeat, end preset and shuffle. Quick-load buttons sit in the header. The list reloads when the presets file on the device changes. |
| **Timer & sync** | Nightlight (duration, mode, target brightness, countdown) and UDP sync send/receive. A live-data banner appears when E1.31/DDP/etc. takes over, with the override setting. |
| **Info & maintenance** | All `/json/info` fields, including usermod readouts. Sync the device clock, reboot, and get links to every WLED settings page, OTA update and the file editor. |
| **App** | Light, dark or system theme. Live preview and auto-discovery can be turned off. Settings are stored in the per-user app data folder. |

Slider drags are merged into at most one command every 60 ms, and updates coming back from the device are held
briefly so controls don't jump while you drag. The app sends nothing to a device until it has read that device's
state, so opening the app never changes your lights.

### Next pass (planned)

These still open in the device's web UI from the Info tab:

* Native settings pages for Wi-Fi, LED hardware/buses, 2D layout, sync interfaces (E1.31/DDP/Art-Net/MQTT/Hue/Alexa), time & macros, usermods and security, all through `/json/cfg`
* OTA firmware upload, config and presets backup/restore, file manager
* Custom palette editor, pixel-art upload, 2D peek at full resolution
* System tray / menu bar quick controls, global hotkeys
* Installers: MSI/MSIX, signed and notarized macOS `.app`/DMG, AppImage/Flatpak/deb

## Project layout

```
src/WledNative.Core     Models, HTTP client, WebSocket, WledDevice (connection + throttling), mDNS discovery, settings store
src/WledNative.App      Avalonia UI (MVVM with CommunityToolkit.Mvvm)
native/wledfx           WLED's effect engine (firmware FX.cpp) built as a shared library for Try in app and simulated previews
tools/WledNative.FakeDevice  Imitation WLED device (JSON API + WebSocket + live frames) for development and tests
tests/WledNative.Core.Tests  Parsing unit tests + integration tests against the fake device
tests/WledNative.App.Tests   Headless UI tests that drive the real window against fake devices and save screenshots
```

## Build & run

Requires the .NET 10 SDK, plus a C++ compiler for WLED's effect engine (g++ or clang on Linux/macOS, MSYS2 MinGW64 on Windows).

```bash
native/wledfx/build.sh
dotnet run --project src/WledNative.App
```

Without the engine the app still runs; previews (including Try in app) then fall back to an approximation drawn from colours and palettes.

Without hardware, start one or more fake devices and add them by `127.0.0.1:<port>`:

```bash
dotnet run --project tools/WledNative.FakeDevice -- 8080 "Living Room" 60
```

Tests (the UI tests write screenshots to `tests/WledNative.App.Tests/bin/.../screenshots`, or to `$WLED_SCREENSHOT_DIR` if set):

```bash
dotnet test WledNative.slnx
```

Self-contained single-file builds:

```bash
dotnet publish src/WledNative.App -c Release -r win-x64   --self-contained -p:PublishSingleFile=true -o artifacts/win-x64
dotnet publish src/WledNative.App -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true -o artifacts/osx-arm64
dotnet publish src/WledNative.App -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o artifacts/linux-x64
```

(`osx-x64`, `win-arm64` and `linux-arm64` work too. A macOS `.app` bundle and signing are still to do.)

## Windows installer & auto-update

Installers and updates use [Velopack](https://velopack.io). An installed copy checks the update source when it
starts and every 4 hours after that. It downloads a new version in the background, then shows a **Restart now**
banner. If you ignore the banner, the update is applied the next time the app starts. Updates are small deltas
(about 80 KB for a code-only change). The sidebar shows the current version and has a **Check** button.

The update source is baked in at build time (`-p:UpdateUrl=`). It can be overridden per machine with
`"UpdateUrl"` in `%APPDATA%\WledNative\settings.json`. It accepts a GitHub repo URL, an https feed or a folder/UNC path.

**Release from CI:** push a tag such as `v0.2.0`. `.github/workflows/release-windows.yml` runs the tests, builds
`WledNative-win-x64-Setup.exe` plus the update packages, and publishes them as a GitHub release.

**Release locally** (Linux, macOS or Windows; cross-packing is built in):

```bash
build/release-windows.sh 0.2.0 --upload   # WLED_REPO_URL overrides the default vic10us/wled-native
```

Leave out `--upload` to only build into `artifacts/releases/win-x64/`. Every release needs a higher version than the last.

The installer is not code-signed yet, so Windows SmartScreen shows "Windows protected your PC". Click
**More info → Run anyway**. The app installs per-user to `%LocalAppData%\WledNative` (no admin needed), adds
Desktop and Start-menu shortcuts, and uninstalls from Settings → Apps.
