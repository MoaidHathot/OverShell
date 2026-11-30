# OverShell 0.7.3

OverShell now uses [OverShell.Terminal.Wpf 1.26.261109.1](https://www.nuget.org/packages/OverShell.Terminal.Wpf/1.26.261109.1),
built from [Windows Terminal Preview v1.26.3133.0](https://github.com/microsoft/terminal/releases/tag/v1.26.3133.0).
The update includes upstream keyboard input fixes and retains OverShell's translucent
terminal backgrounds, read-only preview mirrors, styled snapshots and Sixel image rendering.

## If you're upgrading from 0.6.0

This is the first 0.7.x release on NuGet.org. It also includes the changes previously
available from the local feed:

- [Configure a command or .NET DLL as an extension](RELEASE-0.7.0.md) in `settings.jsonc`.
- [Preview a tab and identify the running build](RELEASE-0.7.1.md): the tab picker and
  Ctrl+Tab switcher show the terminal viewport. Click the app icon and choose **Help: About
  OverShell** for the version and executable path.
- [Use the corrected herd-mode shortcuts](RELEASE-0.7.2.md): after `Ctrl+Shift+K`, `d`
  selects the next tab that finished unseen and `l` returns to the last active tab.
  `Shift+D` opens changed files; `Shift+L` opens the herd log.

## Upgrade

Close the running OverShell window, then launch `dnx OverShell@0.7.3`. To check the
resolved version and executable path without opening a window, run
`dnx OverShell@0.7.3 -- version`. For a global tool installation, run
`dotnet tool update -g OverShell --version 0.7.3`.
