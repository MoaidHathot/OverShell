---
title: Leave a job running
description: Understand the local multiplexer, background workspaces, live reconnection and recovery.
---

The window draws your terminals. A separate local **session host** owns the
processes. You can disconnect a window and attach another to the same shells.

## Try it with one shell

1. In PowerShell inside a persistent OverShell workspace, run the following:

   ```powershell
   $marker = [guid]::NewGuid()
   $marker
   $PID
   ```

2. Choose **Run in background** when closing the window. If you've configured
   closing to end processes, use **Hide window** in Workspace Hub instead.
3. Reconnect from Workspace Hub or run `overshell --attach main` for Main.
4. Print `$marker` and `$PID` again. Both values should match.

![Workspace Hub showing live and background workspaces](/OverShell/generated/images/workspace-hub.png)

## Choose the right kind of return

| Action | What happens |
|---|---|
| Hide and reconnect | A new view of the same running shells. |
| Close a tab, then reopen it from History | A new process using saved context. |
| Replace the UI | The same host with a new window and terminal renderer. |
| Restart the host | New processes across the selected pool, including background workspaces. |

## Upgrade the window

From a separate PowerShell window, run the **new** executable:

```powershell
overshell --instances
overshell --upgrade --instance main
overshell --instances
```

Different UI and host versions are normal after a live upgrade. For a separate
host update, first inspect readiness with `overshell --upgrade-host --preview`.
Finish jobs and save work before confirming a host restart. It ends processes,
including unsaved shell variables and pending terminal input.

[Full recovery guide](https://github.com/MoaidHathot/OverShell/blob/main/docs/GUIDE.md#restart-the-host-and-restore-workspaces)
