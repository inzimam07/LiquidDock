# Changelog

All notable changes to LiquidDock.


### v0.5.0 — Real backdrop blur + refraction
Real blur + refraction modelled on Apple Liquid Glass references
(dark smoked capsules, Control Center frosted panels, the music pill
bending artwork at its edges).
- **Self-excluding capture**: the dock window uses
  `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` (Windows 10 2004+)
  so the backdrop engine photographs what is behind the pill, never
  the pill itself. Older Windows / API failure = no capture, clear
  glass fallback. Side effect, disclosed in Settings: the dock is
  invisible in screenshots/recordings while the backdrop is on;
  turning the toggle off restores capture visibility.
- **Region-limited pipeline** (`Services/BackdropService.cs`): BitBlt
  of the pill rect + 30px margin in physical pixels (DPI-correct,
  CAPTUREBLT for layered windows, edge-replication off-screen),
  box downscale to 1/3, three separable box-blur passes
  (≈ gaussian, effective sigma ~15-18 physical px), saturation
  x1.25 + brightness lift, theme tint whisper, then refraction warp:
  within ~14 physical px of the rim the sample point is pulled
  inward along the rounded-rect SDF gradient (quadratic falloff,
  max pull ~9px) so content bends/compresses at the edges, with
  R/B chromatic fringe near the rim. Composited clipped to the
  capsule under the existing rim/gloss/caustics; icons/clock above.
- **Performance**: background thread, single-flight (drop, never
  queue), ~30fps cap with adaptive back-off (50/100ms) if processing
  is slow, frame-diff hash skip when the backdrop is unchanged,
  reused buffers/bitmaps, pause when hidden/fullscreen/slid-away/
  session-locked, live tracking during slide animations from the
  actual window position. Hover lens bubble keeps its specular
  material (no separate local refraction).
- **Fallbacks**: all-black capture (protected content, RDP), repeated
  capture failures (30s auto-fallback with retry), or the Settings
  toggle all return to v0.4.1 clear glass. Launcher/settings/welcome
  keep clear-frost dialog glass and remain screenshot-able.
- **Privacy/Store**: pixels processed in memory only, never saved,
  logged, or transmitted; disclosed in README, Settings, and
  `docs/STORE_SUBMISSION.md` certification + privacy text.
- **Migration** (StyleVersion 6): backdrop defaults ON for existing
  installs; theme/pins/pop/behaviour choices preserved.
- Preview mock: `Assets/preview-v0.5.png` (simulated pipeline over
  vivid content, dark + light; mock, not a screenshot).
  Note: to screenshot the dock, disable the backdrop
  toggle first (capture exclusion), or photograph the screen.

### v0.4.1 — Clear glass body, like a Windhawk liquid-glass taskbar
Clear-glass body modelled on a Windhawk liquid-glass taskbar:
wallpaper fully visible through the capsule, defined by a thin
bright rim.
- **Root cause**: Auto theme followed Windows light mode into a white
  frost body (fill alpha up to 0x99, gloss crest 0x8C). Even "Clear"
  was 0x52-0x73. Definition came from fill, not optics.
- **Clear body in every theme**: dock fill alpha now ~0x0F-0x26
  through the middle (light: faint white whisper, max 0x26; dark:
  faint neutral smoke, max 0x2E; Clear theme clearest). Auto adapts
  only glyph/clock/rim contrast — never a white body. Gloss crest
  cut to 0x30/0x28, edge band and caustics reduced, specular rim and
  inner rim strengthened: the capsule is defined by its bright
  outline, like a clear taskbar capsule.
- **Readability without fill**: clock and launcher glyph get a
  contrasting halo (duplicated offset copies, no DropShadowEffect);
  separators and running dots strengthened; hover lens bubble and
  tooltips are clear glass too (tooltip fill ~0x40-0x80, was
  0x8C-0xCC).
- **Dialogs** (launcher/settings/welcome) keep stronger frost for
  body text but reduced (light mid 0xC7 -> 0x99, dark mid 0xB3 ->
  0x94) so they feel like the same clear-glass family, not slabs.
- **Migration** (StyleVersion 5): existing installs reset theme to
  Auto-clear once; pins, icon size, pop and behaviour choices are
  preserved. All v0.4 behaviour kept: single-icon pop, running-app
  icons, fullscreen/auto-hide, taskbar avoidance.
- Preview mock: `Assets/preview-v0.4.1.png` (mock, not a screenshot).
  

### v0.4.0 — True Liquid Glass material + single-icon pop
Modelled on Apple Liquid Glass reference imagery.
- **Single-icon pop replaces Gaussian magnification**: only the
  hovered icon scales (~1.45x default, BackEase spring overshoot,
  ~205ms) and lifts above the pill; neighbours stay exactly 1.0 and
  layout never moves (render transforms into reserved headroom).
  The full icon cell is the hit area; hysteresis (cell expanded
  upward where the popped icon now sits) prevents boundary flicker,
  while entering another cell hands off immediately. A clear glass
  lens bubble fades/scales in behind the popped icon, the tooltip
  sits above it, press compresses it slightly, and the running dot
  stays anchored to the cell. The launcher glyph pops too. Existing
  magnification settings keep working (now "Icon pop" / "Pop
  strength"; strength caps at 1.65x).
- **Liquid Glass material** (`Views/LiquidGlassPanel.cs`, painted
  layers on dock, launcher, settings, welcome): clear lens fill
  (brighter top, clearest middle so wallpaper colour shows through,
  deeper bottom), edge refraction band, faint cyan/magenta chromatic
  fringe on the side edges, feathered gloss band across the upper
  third, corner caustic glows, inner rim for glass thickness, and a
  1.2px specular rim bright along the top/bottom edges and faded at
  the sides — the reference capsule's signature. Dark/light adaptive
  with a readability frost floor; dialogs use stronger frost.
  Tooltips are matching liquid-glass capsules (dark and light).
- **Honest optics**: WPF/Store-safe APIs have no backdrop refraction
  or true lensing, so this is an optical simulation of the material,
  not real refraction of the background. Backdrop blur via
  DwmEnableBlurBehindWindow + rounded HRGN was considered and
  deliberately not used — region/DPI/size sync fragility is what
  produced the v0.3.0 black rectangle; reliability beats blur.
  No acrylic accent, no DropShadowEffect, as before.
- Preview mock: `Assets/preview-v0.4.png` (mock, not a screenshot).
  

### v0.3.2 — Running-app identity, no generic icons, taskbar-aware
Running-app identity and taskbar-aware positioning.
- **Root cause**: running apps were identified only by executable.
  Apps hosted inside `msedgewebview2` / `ApplicationFrameHost` /
  `svchost` have generic host icons and no windowed process of their
  own, so they rendered as identical generic windows or not at all.
- **Taskbar-identity resolution**: each window's AppUserModelID is read
  via `SHGetPropertyStoreForWindow` (PKEY_AppUserModel_ID) and resolved
  through `shell:AppsFolder\<AUMID>` for the real name and icon;
  hosted child process, parent process (WebView2's parent is the app
  that embedded it) and cleaned window title identify the rest.
- **Icon chain**: AppsFolder shell image → the window's own icon
  (`WM_GETICON` / class icon, what the taskbar shows) → executable
  shell image → matching Start Menu shortcut. Generic default icons
  are detected by pixel-hash comparison against the shell's generic
  exe image and rejected at every step; the fallback is a glass
  initial tile in a per-app colour, never an identical generic window.
- **Host/shell filtering**: TextInputHost, ShellHost,
  ShellExperienceHost, Start/Search hosts, LockApp, svchost,
  RuntimeBroker, dllhost and friends never appear; unresolved
  ApplicationFrameHost/WebView2 hosts are dropped. Tool, no-activate,
  cloaked, owned and tiny windows are filtered; grouping is by AUMID
  first, then executable. The Settings pin merges with running
  SystemSettings by AUMID equivalence (same for Terminal/Notepad).
- **Taskbar-aware positioning**: the dock reads the real
  `Shell_TrayWnd` rect and floats above a visible bottom taskbar —
  including floating and auto-hide-revealed taskbars that don't shrink
  the work area — gliding when the taskbar reveals/hides. New
  "Distance from bottom" setting (default 6px).
- Preview mock: `Assets/preview-v0.3.2.png` (mock, not a screenshot).
  

### v0.3.1 — First-run fixes (pre-release hardening)
Pre-release hardening:
- **Settings migration actually fires**: `StyleVersion` now defaults to
  0, so pre-v0.3 settings files (which lack the field) migrate once to
  the Auto theme, 40px icons, legacy always-auto-hide cleared, and
  fullscreen/maximized hiding + running apps enabled. v0.3.0 files
  (stamped 3, possibly still carrying old values because the v0.3.0
  migration was defeated by its own default) migrate once too. Pins are
  preserved; fresh installs are stamped current so first-session choices
  are never overwritten.
- **Launch grace**: the dock stays shown for 12s after launch (8s after
  re-launching the exe / tray show; restarted after the first-run
  welcome closes), extended while a hover begun during grace continues,
  so launching over a maximized app no longer looks like a failed start.
  Fullscreen hiding still applies immediately.
- **Discoverable reveal**: the bottom-edge reveal strip is now the
  bottom 14 logical px within the dock's horizontal span ±60px (was
  3px/±40px), and visibility polling runs at 120ms while slid away
  (500ms otherwise).
- **Repositioning fix**: held `Top` animations are cleared before
  repositioning, and the dock repositions correctly in Shown, SlidAway
  and FullyHidden states on display/size changes.
- **No harsh black rectangle**: two rectangle-filling effects are gone
  from the dock, launcher, settings and welcome windows. (1) The acrylic
  accent is no longer applied — it fills the whole window rectangle,
  including transparent margins and rounded corners. (2) The WPF
  `DropShadowEffect` is removed — on a transparent window it can render
  its rectangular bounds as a solid dark box around the pill . Glass is
  now pure WPF: translucent gradient panel, specular highlight, bright
  rim, and a fake soft shadow made of layered translucent rounded
  borders. Window margins are fully transparent, so the wallpaper
  shows around the pill with no box. Palette alpha was raised so the
  glass stays readable without live blur.
- Failed icon/shortcut loads are no longer cached for the session; they
  retry on the next dock rebuild.

### v0.3.0 — Never in the way, real icons, adaptive glass
Behaviour and icon fixes from early testing:
- **Fullscreen hiding**: dock disappears entirely in fullscreen
  games/video/presentations (shell notification state + monitor-cover
  geometry), and slides away over maximized apps and Start/Search,
  revealing at the bottom screen edge with anti-flap hysteresis.
- **Running apps section**: unpinned running apps with real icons,
  merged with pins; Store apps resolved from ApplicationFrameHost.
- **Real 256px shell icons** via IShellItemImageFactory; .lnk targets
  resolved; Settings/Notepad/Terminal get their true icons via
  shell:AppsFolder; pins de-duplicated by executable.
- **Adaptive Auto theme** following Windows light/dark with a frost
  floor: readable over near-black and white apps; neutral smoked
  glass in dark mode instead of the navy slab. Welcome, launcher and
  settings follow the same palette.
- **Responsive sizing**: slimmer pill, 40px default icons, automatic
  shrink-to-fit at 92% of work-area width, glass tooltips.
- Settings migrated once to the new defaults; new toggles for
  fullscreen hiding, maximized auto-hide and running apps.

### v0.2.0 — Clear liquid glass redesign
- Default theme is now **Clear liquid glass**: near-transparent panel over
  live acrylic blur, bright specular rim, large corner radius, soft shadow —
  a floating glass pill instead of the v0.1 opaque dark panel. Existing
  installs are migrated once from the old default.
- Glass Dark / Glass Light are now genuinely translucent smoked/frosted
  glass; acrylic tints matched to each theme.
- Welcome, launcher and settings windows restyled in the same glass
  language; welcome is smaller with the start button always visible.
- Softer icon hover highlight, subtler clock and separators.

### v0.1.0
- First MVP: dock, magnification, launcher, settings, tray, welcome.

