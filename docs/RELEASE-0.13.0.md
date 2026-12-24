# OverShell 0.13.0 — Programmable tabs and host upgrades

Right-click **+** to choose a position for one new tab. For a lasting preference,
press **Ctrl+Shift+P** → **Setting: New tab position**. The picker previews all
seven choices. To open beside the current tab, merge this into `settings.jsonc`:

```jsonc
{ "tabs": { "newTabPosition": "afterCurrent" } }
```

The default remains `end`. Move a complete split page by dragging its header or
choosing **Move tab to position…**. A move keeps the terminals running. Duplicates,
session restore and workspace recipes keep their own ordering.

![New tab position picker](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.13.0/docs/images/tab-position-picker.png)

## Customize with Lua

Use **Install a Lua example…** to read the source and install an editable module.
Try **Tab tools** for a sidecar shell and previous-tab navigation, **Tab flow**
for a placement policy or **Workspace pulse** for agent activity. API level 2
adds live snapshots, actions and events across tabs, panes, windows, workspaces,
agents, projects, commands, shortcuts, settings and UI. Existing SDK v1 modules
still load. [Lua guide and examples](https://github.com/MoaidHathot/OverShell/blob/v0.13.0/docs/LUA.md).

```powershell
dotnet dnx OverShell@0.13.0 -- settings example
dotnet dnx OverShell@0.13.0 -- settings sdk
dotnet dnx OverShell@0.13.0 -- doctor modes
```

Editor support fills missing files only. If you already have an older `sdk` folder,
move it aside before regenerating the types and schemas.

## Upgrade the running UI

Leave OverShell open and run the following from a separate PowerShell window.
This is enough for programmable tabs and Lua, and preserves the host, terminal PIDs,
jobs, variables and running agent conversations.

```powershell
dotnet dnx OverShell@0.13.0 -- --upgrade --instance main
dotnet dnx OverShell@0.13.0 -- --instances
```

Use `--upgrade-all` instead to replace every attached UI in the pool. Reconnect
a hidden workspace with `--attach NAME`. The UI and session host can run different
versions.

## Upgrade the session host too

**A host upgrade ends processes across the selected pool**, including background
workspaces. Finish jobs, save files and clear drafts and pending messages first.
From a PowerShell window outside OverShell, check readiness without changing anything:

```powershell
dotnet dnx OverShell@0.13.0 -- --upgrade-host --preview
```

Resolve any blockers, then run the review and confirm only when ready:

```powershell
dotnet dnx OverShell@0.13.0 -- --upgrade-host
```

The coordinator saves recovery copies in History, starts the selected host and
reopens eligible tabs with **new processes**. Agent recovery requires a specific
conversation ID and confirmation from the integration. Shell variables, running
jobs, scrollback and unsent input do not transfer. A partial recovery is reported
for review, never automatically retried. After the dialog reports success, use
`--instances` to verify both versions.

The source host must be compatible and at least 0.12.4. **Upgrading from 0.12.4
or 0.12.5 requires manual review** because those hosts lack the activity reports
for `--when-idle`. A 0.13.0 host can schedule a confirmed restart after three
consecutive idle checks where supported. Select a named pool with `--host NAME`.
[Restart and recovery guide](https://github.com/MoaidHathot/OverShell/blob/v0.13.0/docs/GUIDE.md#restart-the-host-and-restore-workspaces).

## Install

Windows x64, build 19041 or later. Install with `dotnet tool install -g OverShell
--version 0.13.0`, or use `dotnet tool update -g OverShell --version 0.13.0` for
an existing global tool. `OverShell-0.13.0-win-x64.zip` requires the .NET 10 Desktop
Runtime. `OverShell-0.13.0-win-x64-selfcontained.zip` includes it. Check downloads
against `SHA256SUMS.txt`.
