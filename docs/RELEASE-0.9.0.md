# OverShell 0.9.0

OverShell 0.9.0 adds live workspaces, a global dashboard and clearer terminal
previews. A session host now owns the terminal processes, so you can close a
window, reconnect later or replace a compatible UI while a job keeps running.

## Start here

On Windows x64 with the .NET 10 SDK, run `dotnet dnx OverShell@0.9.0`. To try a
disposable workspace in a separate host pool:

```powershell
dotnet dnx OverShell@0.9.0 -- --host trial --temporary
```

For a global tool installation, use `dotnet tool install -g OverShell --version 0.9.0`
or `dotnet tool update -g OverShell --version 0.9.0`.

**Upgrading from 0.8.x or earlier?** Leave any in-progress work in the old window
until it finishes. Those builds cannot transfer running processes into the new host.
Start new work in 0.9.0. If you're already on a host-backed test build, a UI-only
upgrade keeps the existing host and its capabilities. Use a fresh pool for the
new host features, including the Windows tray menu.

## What happens when you close a window

**Closing a persistent window disconnects it by default.** Shells, jobs and
agents continue running in the background. Closing an individual tab still ends
that terminal. To change the window behavior, set `session.onWindowClose` to
`"ask"` or `"terminate"` in `settings.jsonc`.

- Use **Background** in the global dashboard to reconnect or **End workspace…**
  to review and stop every terminal in a workspace.
- Right-click the Windows notification-area icon to show, reconnect, disconnect
  or end a background workspace. Check the hidden-icons arrow if needed.
- `--attach NAME` reconnects only to a live session. `--instance NAME` can start
  new processes or restore from disk if the host was lost. A host failure or
  Windows restart cannot preserve the original processes.

## Keyboard tour

| Shortcut | Action |
|---|---|
| `Ctrl+Alt+Shift+Space` | Switch or reconnect to a workspace |
| `Ctrl+Alt+Shift+D` | Search terminals across workspaces; filter by state or background status |
| `Ctrl+Alt+Shift+I` | Manage workspaces, inspect host health and customize names, icons and colors |
| `Ctrl+Shift+Space`, then `F6` | Change how the selected terminal preview fits, without resizing the shell |
| `Ctrl+Shift+P`, then `Density: Adaptive` | Simplify crowded tabs and restore their details when space returns |

You can also move a running tab or project between workspaces on the same host,
merge windows, check for UI updates and roll back to a previous compatible UI.
Runtime shortcuts and floating panels follow supported live reconnects. Disconnected
windows make input unavailable and distinguish live retry from disk recovery.

## Help us improve it

[Report an issue or share feedback](https://github.com/MoaidHathot/OverShell/issues/new).
Include the UI and host versions from **Help: About OverShell**, your Windows
version, and the steps to reproduce the behavior. For visual issues, include
display scaling and a redacted screenshot. Remove private paths, terminal text
and credentials before sharing.

[User guide](https://github.com/MoaidHathot/OverShell/blob/v0.9.0/docs/GUIDE.md) ·
[Live workspaces and upgrades](https://github.com/MoaidHathot/OverShell/blob/v0.9.0/docs/GUIDE.md#live-instances-and-upgrades)
