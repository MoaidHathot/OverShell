---
title: Leave a job running
description: Understand the local multiplexer, background workspaces, live reconnection and recovery.
---

The window draws your terminals. A separate local **session host** owns the
processes. You can disconnect a window and attach another to the same shells.

## Try it with one shell

1. Use a spare persistent workspace. From a separate PowerShell prompt run
   `overshell --instance workshop`, then open PowerShell in that workspace:

   ```powershell
   $marker = [guid]::NewGuid()
   $marker
   $PID
   ```

2. Press **Ctrl+Shift+P → Workspace: Hide and keep running**. This is also
   the default choice in the window close dialog. Use the palette if you've
   previously set the close button to end the workspace.
3. Reconnect from Workspace Hub or run `overshell --attach workshop` from
   the separate prompt. `--attach` only reconnects if the workspace is live.
4. Print `$marker` and `$PID` again. Both values should match.

![Workspace Hub showing live and background workspaces](/OverShell/generated/images/workspace-hub.png)

## Choose the right kind of return

| Action | What happens |
|---|---|
| Hide and keep running | Disconnect the window. Reconnect to the same running shells. |
| Run in background in [Saved for later](/OverShell/manual/guide/#saved-for-later) | Move the selected live work to a background workspace and keep a saved entry. |
| Close a tab, then reopen it from [History](/OverShell/manual/history/) | A new process using saved context. |
| Replace the UI | The same host with a new window and terminal renderer. |
| Restart the host | New processes across the selected pool, including background workspaces. |

## Close one terminal

**Ctrl+Shift+W** asks before ending a busy terminal or discarding an unseen
result. **Keep open** has focus. **End terminal** stops the process. When this
check is on, a client can't use `overshell_close` to dismiss the warning.

![A waiting program, its folder and PID in the close review](/OverShell/generated/images/close-busy.png)

**Ctrl+Shift+Z** can reopen an eligible closed tab. To recover specific panes
from an earlier window, use **Ctrl+Shift+;**, release, then **Shift+Z** to
open History. A recovered tab has a new process ID.

## Review a program after a restart

On a cold start a cooperating local program can propose a way to reopen
itself (OSC 7577). Inspect the executable, folder and each argument.
**Start fresh** opens your normal profile and is the default. **Run once**
launches the reviewed executable directly. Either choice consumes the proposal.

![Program resume shows the executable and arguments with Start fresh selected](/OverShell/generated/images/program-review.png)

This needs a new, restorable terminal on a 0.16 or newer host. A deliberately
closed tab loses its proposal. Agent conversation recovery is a separate
setting. [Resume rules and exclusions](/OverShell/manual/guide/#cold-restore-and-history).

## Upgrade the window

From a separate PowerShell window, run the **new** executable:

```powershell
overshell --instances
overshell --upgrade --instance main
overshell --instances
```

Replace `main` with the workspace name from `--instances`. Different UI and
host versions are normal after a live upgrade. Open a fresh terminal for new
shell hooks. A live shell survives a window replacement, but the window's
command blocks, client activity and [run receipts](/OverShell/manual/automation/)
don't transfer. Collect any pending results before disconnecting or upgrading.

If the host predates the terminal automation routes, use `--instance main`
on the CLI to reach the upgraded window directly. A host from 0.16 or later
answers program status probes and handles program resume.

## Before restarting a host

Run `overshell --upgrade-host --preview` for a **read-only** check. Save work
and finish jobs in every listed workspace before confirming `--upgrade-host`.
It ends processes, including those in hidden workspaces. Shell variables and
pending input are lost. Check `--instances` afterwards and verify conversation
IDs with **Ctrl+Shift+E** before reopening any missing tabs.

[Full recovery guide](/OverShell/manual/guide/#restart-the-host-and-restore-workspaces)
