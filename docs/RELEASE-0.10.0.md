# OverShell 0.10.0 — Saved for later

Put away unfinished work without having to remember which window, project or
agent conversation you were using. This release also brings a workspace picker,
version-aware launches and a choice between hiding and ending a workspace.

## Try it

1. Right-click a tab → **Save for later…** (`Ctrl+Alt+Shift+S`). Leave a note,
   add optional tags and choose what output to retain. **Save and close** is the
   default; OverShell verifies the copy before it closes the tab.
2. Open **Saved for later** (`Ctrl+Alt+Shift+L`), or type `saved #release` in
   `Ctrl+Shift+P`. Choose a row to resume, F2 to edit, or Ctrl+S to keep a search
   as a smart collection. Select several rows to resume together.
3. **Run in background** explicitly keeps a process alive. The library shows
   background work and offers **More → Close live terminals…**. Archive and
   remove affect the saved record, independently of the running process.

Closed terminals reopen as fresh processes. The original directory, profile,
notes and protected output provide context; PowerShell variables and running
jobs cannot survive termination. Agent recovery uses the exact conversation ID
when known and still available. OpenCode manages its own service. Saved output
is read-only and can contain sensitive text; choose **None** to exclude it.

## Workspaces

* `dnx OverShell` opens your preferred or sole workspace, starts Main if needed,
  or lets you choose when there are multiple candidates. A newer launcher can
  update an attached UI, keep it or try separately. Explicit options take priority.
* **X** asks whether to hide or end a persistent workspace by default. An existing
  `session.onWindowClose` preference is respected. Use **Setting: When closing a
  window** or **Workspace: Close behavior for this workspace…** to change it.
* Click the compact caption badge or press `Ctrl+Alt+Shift+Space` to switch.
  Search **Move tabs** to transfer a selection into a new or existing window.
  The original terminals keep their PIDs, agent requests and runtime shortcuts.

```powershell
dnx OverShell@0.10.0
dnx OverShell@0.10.0 -- --saved
dnx OverShell@0.10.0 -- --new-instance
dnx OverShell@0.10.0 -- --upgrade --instance main
```

Compatible 0.9.0 hosts can keep their live processes while switching to this UI.
Direct moves to new windows and background parking need a 0.10.0 host. Choose
a separate `--host` pool or let the older host finish naturally before starting
one with this version. The **Help: About** window shows both versions.

## Agent handoffs

Saved-work MCP tools are off by default. Opt in to read, write or manage access.
An agent can bookmark its task, include a structured handoff and leave the
terminal open for review. Transcript access and destructive background actions
require separate permissions. See [the guide](GUIDE.md#saved-for-later) for
settings, scopes, keyboard shortcuts and the tool list.
