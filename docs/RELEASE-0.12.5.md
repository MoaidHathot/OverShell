# OverShell 0.12.5 — Recover a window that stops drawing

If a font file disappears while OverShell is running, the tab strip could freeze
while the terminals underneath it kept working. Tab numbers now use a system font.
OverShell can switch interface fonts and draw the tabs again in the same window.
Your terminal profile keeps its own font.

If drawing keeps failing, the window disconnects and offers to reconnect to the
same live workspace. Choose **Yes** for system fonts and software rendering, or
**No** to leave the terminals running in the background. The recovery window
skips the skin for that run without changing your settings.

Repeated exceptions are now rate-limited. `%TEMP%\overshell-crash.log` is
recycled before it would exceed 1 MiB.

## Upgrade Main

Leave Main open and run this from a separate PowerShell window:

```powershell
dotnet dnx OverShell@0.12.5 -- --upgrade --instance main
```

The running host keeps your terminals, jobs and agent processes. If the window
is already having trouble drawing, append `--safe-ui` to that command. For a
disconnected workspace, use `--attach main --safe-ui` instead.
[Recovery guide](GUIDE.md#recover-a-window-that-stops-drawing).
