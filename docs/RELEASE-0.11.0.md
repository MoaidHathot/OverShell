# OverShell 0.11.0 — Workspace Hub

Find a terminal, check waiting agents, resume saved work or manage a workspace
without juggling separate windows. **Back** restores your search, filters,
selected terminal and scroll position.

## Switch or end a workspace

Click the OverShell logo or press `Ctrl+Alt+Shift+Space`. Type a name, project or
alias, then press Enter to switch or reconnect. Right-click the logo for the
application menu. **Setting: Workspace identity style** controls the number,
initials, color and name shown in the caption.

To stop a hidden workspace, choose **End…** beside **Reconnect** or press
`Ctrl+Shift+Delete`. Check the workspace address, terminals, states and process
IDs. **Cancel** has initial focus. Confirming ends every terminal in that
workspace through its session host without opening its window. If the target
changes, refresh and review it again.

## Find your way around

| Shortcut | Destination |
|---|---|
| `Ctrl+Alt+Shift+D` | **Workspace Hub → All terminals**. Search by name, project or `workspace:hint`. Choose **Inbox** or **Background** to narrow the list. |
| `Ctrl+Alt+Shift+I` | **Current workspace**. Change its appearance, choose a default or inspect the session host. |
| `Ctrl+Alt+Shift+L` | **Saved for later**. Use `Alt+C` for collections and saved searches. |
| `Ctrl+Shift+3` | **Dashboard**. Preview the current window's tabs. |

In the Hub, `Ctrl+B` opens navigation, `Ctrl+M` manages the selected terminal's
workspace and `Ctrl+I` toggles details. Choose List, Compact or Cards. Previews
are opt-in and use only local terminal surfaces. Other windows and hidden
workspaces show status and directory information without reconnecting.

## Try it

```powershell
dnx OverShell@0.11.0 -- version
dnx OverShell@0.11.0 -- --new-instance
dnx OverShell@0.11.0 -- --upgrade --instance main
```

The last command replaces Main's UI on a compatible session host (0.9.0 or
later), keeping its live terminals. For older windows, use `--new-instance`
to try the release alongside running work. See the [Workspace Hub guide](GUIDE.md#workspace-hub)
and [live upgrade notes](GUIDE.md#live-instances-and-upgrades).
