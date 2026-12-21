<p align="center">
  <img src="Assets/liquiddock.png" width="112" alt="LiquidDock icon" />
</p>

<h1 align="center">LiquidDock</h1>

<p align="center">
  A Liquid Glass dock &amp; launcher for Windows 11 — pinned apps with a
  liquid-glass icon pop, an all-apps launcher, and a clock, in one floating glass bar.
</p>

<p align="center">
  <strong>Overlay only.</strong> LiquidDock draws its own window above your desktop.
  It does not modify the Windows shell, taskbar, Start menu, or any system
  file or setting — and it never asks for administrator rights.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4" alt="Platform: Windows 10 | 11" />
  <img src="https://img.shields.io/badge/.NET-8-512BD4" alt=".NET 8" />
  <img src="https://img.shields.io/badge/license-MIT-green" alt="License: MIT" />
  <img src="https://img.shields.io/badge/Microsoft%20Store-coming%20soon-lightgrey" alt="Microsoft Store: coming soon" />
</p>

## Screenshots

![LiquidDock — A Liquid Glass dock for Windows](Assets/Store/Promo/01-Hero-LiquidDock.png)

|  |  |
| --- | --- |
| ![Only the icon you touch pops](Assets/Store/Promo/02-Feature-Icon-Pop.png) | ![Real blur. Real refraction.](Assets/Store/Promo/03-Feature-Blur-Refraction.png) |
| ![Knows when to disappear](Assets/Store/Promo/04-Feature-Auto-Hide.png) | ![Your running apps, beautifully](Assets/Store/Promo/05-Feature-Running-Apps-Launcher.png) |

![Beautiful in dark and light](Assets/Store/Promo/06-Dark-and-Light.png)

|  |  |
| --- | --- |
| ![Desktop dock with popped icon](Assets/Store/Screenshots/Screenshot-01-Desktop-Dock-Pop.png) | ![Glass launcher open](Assets/Store/Screenshots/Screenshot-02-Launcher-Open.png) |

![Dock over an app, blur and refraction](Assets/Store/Screenshots/Screenshot-03-Over-App-Blur-Refraction.png)

> The images above are promotional renders of the design (generic app
> icons), not screenshots. Real screenshots are captured on Windows with
> the backdrop effect toggled off — while backdrop blur is on, the dock
> excludes itself from screen capture by design. Earlier design mocks
> (`Assets/preview-v*.png`) are kept for history.

## Features

- **Glass dock** — slim borderless pill, bottom-centre of the work area,
  hidden from the taskbar and Alt-Tab. Icons shrink automatically when
  many apps would overflow the screen width, at any DPI scaling.
- **Real Liquid Glass backdrop (v0.5)** — the pill shows a live
  blurred, saturation-boosted image of what is behind it, warped at
  the rim so background content bends like a lens (Apple Control
  Center / music-pill material), under the specular rim, gloss and
  caustics. Capture is region-limited to the pill, processed in
  memory on-device only (never saved or transmitted), ~30fps max
  with frame-diff skipping, and pauses when the dock is hidden.
  Toggleable in Settings; while enabled the dock is excluded from
  screen capture, so it does not appear in screenshots/recordings —
  turn it off to screenshot the dock. Any capture failure falls back
  to clear glass automatically.
- **Never in the way** — hides completely in fullscreen games, video and
  presentations; slides away over maximized apps and Start/Search,
  revealing when the mouse reaches the bottom screen edge under the dock
  (both toggleable). After launch (and after re-launching the exe) it
  stays visible for a few seconds first, so it never looks like it
  failed to start. It never persistently covers another app's content.
- **Running apps** — unpinned running apps appear in the dock with real
  icons and running dots, macOS-style; click to focus, right-click to
  pin or close. Pinned + running are merged, never duplicated. Apps are
  identified by taskbar identity (AppUserModelID, window icon, hosted
  child / parent process), so Store apps and WebView2-hosted apps
  (e.g. Muse, WhatsApp) show their own icon and name — never identical
  generic blue windows; shell/host surfaces are filtered out.
- **Above your taskbar, never on it** — the dock detects the real
  taskbar rect (including floating Windhawk-style and auto-hide-revealed
  taskbars that don't shrink the work area) and floats above it with a
  clear, adjustable margin.
- **Adaptive glass** — Auto adapts glyph, clock, rim and backdrop
  tint to Windows light/dark; Clear / Glass Light / Glass Dark differ
  in tint strength. With the backdrop off, the body is the v0.4.1
  clear lens (fill alpha ~5-15%). Clock and launcher glyph carry a
  contrasting halo so they read over any background.
- **Real icons** — extracted at 256px via the shell image factory (the
  same source as Explorer/Start), shortcuts resolved to their targets,
  Store apps (Settings, Notepad, Terminal) resolved via AppsFolder.
- **Pinned apps** — sensible defaults detected at first run (File Explorer,
  Microsoft Edge, Windows Terminal/PowerShell, Notepad, Settings).
  Drag `.exe`/`.lnk` files onto the dock to pin; right-click to open,
  reveal in Explorer, or remove.
- **Single-icon pop** — only the icon under the cursor pops (~1.45x,
  spring overshoot, lifts out of the pill inside a glass lens bubble);
  neighbours never scale and the pill never resizes. The whole icon
  cell is the hit area, with hysteresis so the enlarged icon doesn't
  flicker. Adjustable strength, can be turned off.
- **Click to focus** — clicking a pinned app brings its existing window to
  the front (restoring it if minimised) instead of launching a duplicate.
  Running apps show an indicator dot.
- **Launcher panel** — searchable grid of installed apps enumerated from
  the Start Menu Programs folders; Enter launches the top match, Esc or
  clicking away closes.
- **Clock widget** — time on the dock, full date in the tooltip.
- **Tray icon** — show/hide, settings, start-with-Windows toggle, exit.
- **Settings** — icon size, icon pop, hide-in-fullscreen,
  auto-hide over maximized apps, show running apps, theme
  (Auto — the default — / Clear / Glass Light / Glass Dark),
  start with Windows, reset to defaults. Everything applies live
  and persists to `%AppData%\LiquidDock\settings.json`.
- **First-run welcome** explaining exactly what the app does and does not do.
- **Single instance** — launching again just shows the running dock.
- **Per-monitor DPI aware** (PerMonitorV2), repositions on display changes.

## Install

- **Microsoft Store:** coming soon.
- **From source:** see below. Requires Windows 10 (2004+) or Windows 11.

## Build &amp; run

Requirements: Windows 10/11, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
(or Visual Studio 2022 with the ".NET desktop development" workload).

```powershell
git clone <this-repo>
cd LiquidDock
dotnet run
```

Or open `LiquidDock.csproj` in Visual Studio 2022 and press F5.

Release build:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false
```

## Architecture

Single WPF project (.NET 8, `net8.0-windows`), no third-party packages.

| Area | Files |
| --- | --- |
| Models | `Models/AppSettings.cs` — settings + pinned-app model |
| Services | `SettingsService` (JSON in AppData), `IconService` (icon extraction + cache), `WindowService` (launch / focus via documented Win32), `BackdropService` (region capture + blur/refraction), `StartMenuService` (installed-app enumeration), `StartupService` (HKCU Run toggle), `NativeMethods` (tool-window style, capture exclusion, cursor, window enumeration) |
| Views | `DockWindow`, `LauncherWindow`, `SettingsWindow`, `WelcomeWindow` |

## Store-safety by design

LiquidDock is built to pass Microsoft Store certification:

- **No process injection or hooking** — it is a normal topmost window.
- **No administrator rights** — manifest requests `asInvoker`.
- **No HKLM writes, no services, no shell replacement.** The only registry
  write is the per-user `HKCU\...\Run` value, and only when the user turns
  on "Start with Windows".
- **No downloading or executing remote code** (Store policy 10.2.2), no
  installing secondary software (10.2.3), and Windows-experience changes
  use supported methods with user consent (10.2.8) — in fact LiquidDock
  changes no Windows settings at all.
- **Clean uninstall** — the only user data is
  `%AppData%\LiquidDock\settings.json`.
- **Backdrop capture is visual-effect only** — the pill-sized screen
  region behind the dock is blurred/refracted in memory on-device;
  pixels are never saved, logged, or transmitted, and the dock
  excludes itself from capture. It can be disabled in Settings.
- **No telemetry, no accounts, no network calls.** See
  [privacy policy](docs/PRIVACY_POLICY.md).

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## Known limitations

- **Primary monitor only** — the dock lives on the primary display;
  fullscreen detection is for the foreground window. Multi-monitor
  docks are on the roadmap.
- **Bottom dock only** — with a top/left/right taskbar the dock still
  anchors bottom-centre of the work area.
- **Backdrop limits** — real blur/refraction applies to the dock pill
  (primary monitor, bottom dock). Launcher/settings/welcome use
  clear-frost glass. While the backdrop is enabled the dock is
  excluded from screenshots/recordings (capture exclusion); disable
  the toggle to screenshot it. Protected-content/RDP regions capture
  black and fall back to clear glass. HDR tone mapping of the capture
  follows the desktop compositor and may differ from the source.
- Running-app grouping is per executable; apps that host many windows
  in one process show one dock icon (click focuses a window).
- A pinned app that was uninstalled stays pinned, greyed, with a
  remove option, until you remove it.

## Roadmap

- [ ] MSIX packaging + Microsoft Store release
- [ ] Widgets (calendar, battery, media controls, weather)
- [ ] Multi-monitor docks + dock position (left/right/bottom)
- [ ] More themes + custom accent colour
- [ ] Reorder pins by dragging; pin from the launcher
- [ ] Jump lists / recent files on right-click
- [ ] Localisation

## License

MIT — see [LICENSE](LICENSE).

Built by **Inzimam Ali** as part of an AI-builder portfolio: small,
polished, shipped tools for Windows, Android, and iOS.
