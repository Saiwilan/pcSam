# pcSam

**A sleek, native Windows system-tray remote control for Samsung Smart TVs (IP Remote over local Wi-Fi).**

No Electron, no Python, no Node.js, no external runtimes — compiles to a single **~775 KB** standalone native executable (`pcSam.exe`, including embedded tour screenshots) using Windows' built-in .NET Framework 4.8.

![pcSam Hero Mockup](docs/screenshots/hero-mockup.png)

---

## Features

- **Tizen-Style First-Run Onboarding Tour** — Automatically pops up on first launch with an interactive 5-step walkthrough styled like Samsung Tizen / One UI TV (embedded screenshots, live Wi-Fi TV scanner, pairing guide, and optional Windows startup toggle). Replay anytime from **Settings → Replay Setup Tour** or the tray menu.
- **Lives in the Taskbar Hidden Icons (`^`)** — Always pops open when launched manually (only Windows boot startup passes `--minimized`). Left-click the tray icon to toggle the sculpted remote flyout right above your taskbar; right-click for quick Volume, Mute, Play/Pause, Power, Scan TVs, Setup Tour, Startup, and Exit controls.
- **Physical Remote Silhouette** — Matte sculpted rounded remote body with subtle IR notch, red Power button, state-changing Mute toggle, circular D-Pad, icon-only navigation (`Back`, `Home`, `Settings`), and plush tall symmetrical `VOL` / `CH` rockers with hold-to-repeat.
- **Morphing Play / Pause Toggle** — Single center media button that switches both state and shape/size: bold **squircle** when paused (`Play ▶`) and compact **circle** when playing (`Pause ⏸`).
- **Floating External Volume Slider** — Pops out beside the `VOL` rocker whenever you adjust volume or mute. Syncs live TV volume & mute via Samsung UPnP `RenderingControl` (port `9197` / fallback `7676`) and supports click/drag to set volume directly.
- **Custom Pinned Apps & Full TV App List** — Fetches installed apps directly from your TV (`ed.installedApp.get`) with vector logos for popular services and stylized monogram badges for everything else. Right-click apps on **Keys** to pin/unpin; right-click pinned apps on **Remote** to move left/right or unpin.
- **Windows Control Center (SMTC) Integration** — Pushes active TV app / DLNA media metadata (plus album/video thumbnail when provided over UPnP) directly into the Windows 11 Quick Settings media panel with bidirectional Play/Pause/Stop/Rewind/Fast Forward sync.
- **Type to TV Keyboard** — Single inline `Send` bar using `SendInputString` + `SendInputEnd` (`Enter` submits and returns focus to TV arrow keys).
- **6 Built-In Themes & Smooth Scaling (`75%–150%`)** — Switch between `Obsidian`, `Midnight`, `Matcha`, `Neon`, `Sunset`, and light-mode `Paper` in **Settings**, and resize crisply with the slider or **`Ctrl` + Mouse Wheel**.
- **Full Keyboard Navigation** — Works on both **Remote** and **Keys** tabs (`Arrows`, `Enter`, `Esc`/`Backspace`, `Space`, `+`/`-`, `PageUp`/`PageDown`, `M`, `H`, `S`, `P`, `0–9`) with instant visual button-flash feedback.
- **Fast Themed Tooltips** — Hover any icon tab or button for a brief pill label.
- **Auto-Discovery & Wake-on-LAN** — Finds Samsung TVs via SSDP multicast + fast local `/24` subnet scan, and wakes standby TVs via Wake-on-LAN magic packets when a MAC address is configured.

---

## Screenshots

![pcSam 6 Themes Showcase](docs/screenshots/themes-showcase.png)

| Onboarding Tour | Interactive TV Pairing |
| :---: | :---: |
| ![Onboarding Tour](docs/screenshots/onboarding-tour.png) | ![Onboarding Connect TV](docs/screenshots/onboarding-connect.png) |

| Remote | Muted & Playing | Keys & Apps | Settings |
| :---: | :---: | :---: | :---: |
| ![Remote Obsidian](docs/screenshots/remote-obsidian.png) | ![Remote Active States](docs/screenshots/remote-active-states.png) | ![Keys and Apps](docs/screenshots/keys-apps.png) | ![Settings](docs/screenshots/settings.png) |

---

## Quick Start

1. **Enable IP Remote on your Samsung TV**:
   - **Settings → General → Network → Expert Settings → IP Remote → On**
   - *(Optional)* Enable **Power On with Mobile** for Wake-on-LAN.
2. **Run [`pcSam.exe`](pcSam.exe)** (or build it yourself below).
3. Open the **Settings** tab (gear icon) → click **Scan Wi-Fi** (or type your TV's local IP address) → click **Connect**.
4. When your TV prompts *"Allow external device?"*, tap **Allow**. Your pairing token is saved locally in `%APPDATA%\SamsungTvRemote\config.json`.

> **Note on Streaming App Metadata (Tizen 7+):** Third-party apps like YouTube, Netflix, and Prime Video sandbox their internal players and do not expose video titles, thumbnails, or live playback state over Samsung's local Wi-Fi API. pcSam displays the active app icon and name for those apps and automatically pulls full title/thumbnail/state metadata for DLNA/UPnP media streams.

---

## Keyboard Shortcuts

| Key | Action |
| --- | --- |
| `↑` `↓` `←` `→` | D-Pad navigation |
| `Enter` | OK / Select |
| `Esc` / `Backspace` / `Delete` | Back (also exits text box focus) |
| `Space` | Play / Pause toggle |
| `+` / `=` / `]` and `-` / `[` | Volume Up / Down |
| `PageUp` / `PageDown` | Channel Up / Down |
| `M` | Mute / Unmute |
| `H` / `Home` | Smart Hub / Home |
| `S` | Input Source |
| `P` | Power On (WoL) / Toggle |
| `0`–`9` | Number keys |
| `Ctrl` + Mouse Wheel | Resize / Scale remote (`75%–150%`) |

---

## Privacy & Security

- **100% Local LAN** — Communicates directly with your Samsung TV on your home Wi-Fi. No cloud servers, telemetry, or analytics.
- **Credentials Stay Local** — Your TV IP, MAC, and auth token are stored only in `%APPDATA%\SamsungTvRemote\config.json` (excluded from Git).
- **Redacted Diagnostic Logging** — `debug.log` automatically redacts auth tokens (`token=***`) and caps file size at 256 KB.
- **Scoped TLS Validation** — Self-signed certificate acceptance is strictly limited to local LAN IP addresses on port `8002` (Samsung's secure WebSocket port).
- **Safe Media Thumbnails** — Thumbnail URIs are restricted to `http://` and `https://` schemes only.

---

## Build from Source

Requires Windows 10/11 with built-in .NET Framework 4.8 (no extra SDK or NuGet packages needed):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Outputs `pcSam.exe` and `app.ico` in the repository root.

---

## Project Structure

```text
pcSam/
├── pcSam.exe                # Standalone native Windows executable (~238 KB)
├── app.ico                  # Multi-resolution embedded application icon
├── build.ps1                # Two-pass csc.exe build script
├── docs/screenshots/        # README mockups and screenshots
└── src/
    ├── Program.cs           # Single-instance tray entry point & background poller
    ├── OnboardingWindow.cs  # Tizen-style 5-step first-run tour & live TV pairing
    ├── RemoteWindow.cs      # Sculpted WPF remote UI, tabs, menus, tooltips, scaling
    ├── VolumePopupWindow.cs # Floating external UPnP volume slider popup
    ├── SamsungTvClient.cs   # Tizen WebSocket (8002/8001), app sync/launch, UPnP, WoL
    ├── TvDiscovery.cs       # SSDP multicast + local subnet auto-discovery
    ├── MediaCenterBridge.cs # Native Windows Control Center (SMTC) WinRT bridge
    ├── Themes.cs            # 6 curated color themes
    ├── AppIcons.cs          # Vector streaming app icons & monogram generator
    ├── TrayIconHelper.cs    # Dynamic GDI+ tray icon & dark context menu renderer
    └── Config.cs            # Local JSON config, pinned apps & Windows startup helper
```

## Contributors

- **[@Saiwilan](https://github.com/Saiwilan)** — Creator & maintainer
- **Antigravity (Google DeepMind)** — AI coding assistant (architecture, native Windows tray UI, Samsung IP Remote / UPnP / SMTC integration, security hardening, and documentation)

## License

MIT
