# Contributing

Thanks for your interest in LiquidDock.

- **Bugs / ideas:** open an issue with your Windows version, display
  scaling, and steps to reproduce. Screenshots help — note that with
  backdrop blur enabled the dock excludes itself from screen capture;
  turn the toggle off in Settings before screenshotting.
- **Pull requests:** keep changes focused, match the existing code
  style, and verify `dotnet build` passes with no warnings.
- **Design rule:** LiquidDock is an overlay only. Changes must not
  inject into other processes, require administrator rights, write to
  HKLM, or download/execute remote code — it is built to pass
  Microsoft Store certification.
