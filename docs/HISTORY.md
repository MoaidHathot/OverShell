# History: reopen tabs, panels and windows

**Closed the wrong tab? Press `Ctrl+Shift+Z`.** Press it again to get the one
before it. **Looking for something specific?** Open **Workspace Hub → History**
or press `Ctrl+Shift+;`, release, then press `Shift+Z`.

**History reopens saved context in a new process.** To keep the same running
shell, choose **Workspace: Hide and keep running** in the palette before
leaving, then **Reconnect**. When a single busy terminal asks whether to
close, **Keep open** protects that process. **End terminal** stops it.

Looking for output instead? **Ctrl+Shift+L** opens [command blocks](OUTPUT.md).
**AI and client activity…** shows [recent external input](AUTOMATION.md#review-client-activity).
Both lists live in the window's memory. Neither is restored by History.

![A chronological list of closures and a preview of the four tabs in Brewday](images/history-overview.png)

## Pick what to recover

The `session.history` command also works from the command palette and the
taskbar jump list.

1. Type a title, folder, project, profile, group, agent or workspace. Multiple
   words narrow the results. Searching a terminal title also finds windows that
   contained it. **All workspaces** (or **Scope** in a narrow window) filters by source.
2. Use **Tabs** for individual closures, **Windows** for earlier sessions, or
   **Autosaves** for periodic copies of the current workspace. **Interrupted**
   identifies a session that did not close cleanly.
3. Highlight a row to inspect it. With no boxes checked, **Enter** opens the
   highlighted item. Check rows to collect several items. The selection survives
   a search or filter change. The footer counts selections hidden by filters.
4. For part of a window, check individual tabs in the details pane. **Reopen**
   adds your selection beside the tabs already open. **Clear** removes checkmarks;
   it does not delete your history.

![Two checked items in a four-tab snapshot, with Reopen 2 enabled](images/history-choose-tabs.png)

### After a host restart

The [confirmed host restart](GUIDE.md#restart-the-host-and-restore-workspaces) writes
one recovery copy per workspace under **Windows**, at the time of the restart.
If recovery stops, check `--instances` and reconnect surviving terminals first.
Select only missing tabs in History. Check the conversation ID with `Ctrl+Shift+E`
before starting a second copy of an agent. A restart copy contains the intended
conversation ID, not a pending prompt or a recorded command to replay.

### A whole window or just the missing tabs?

Choose an earlier window or autosave with no other items checked. **Reopen as a
new window** opens that complete snapshot in an independent workspace. The original
workspace keeps its name and state. A complete snapshot can include saved pane
layouts and eligible apps. This action is available for shared workspaces.
To recover several windows at once, check up to eight full snapshots and choose
**Reopen as … separate windows**. Each gets its own workspace, including any
tabs already open here. The primary **Reopen** button adds the selection here instead.

**Skip open tabs** applies when adding work here. It compares persistent tab IDs
and agent sessions in the current workspace. Two shells in the same directory
still count as two tabs. If several selected snapshots contain the same tab,
the newest selected copy wins. Turn off **Skip open tabs** for an intentional copy.
The button count reflects what will be added, up to 128 items per batch. A partial
selection, including a window with tabs skipped, adds only the chosen terminals.

![Autosaves with a terminal marked Open now and two remaining terminals to recover](images/history-autosaves.png)

## Keyboard and mouse

| Action | Shortcut or control |
|---|---|
| Reopen most recent local closure | `Ctrl+Shift+Z` (`tab.reopenClosed`), the tab overflow menu, or `overshell://reopen` |
| Show History | Workspace leader then `Shift+Z` (`session.history`), right-click the logo → **History**, tab overflow menu, command palette or `overshell://history` |
| Find a tab inside a window | `Ctrl+F`, then type. `↑` / `↓` browse without leaving search. |
| Check a row | `Ctrl+Space` from search, `Space` on a result, or the checkbox |
| Check all filtered results | `Ctrl+A` with focus on the result list. In search it selects text. |
| Inspect the highlighted row | `Ctrl+I` or **Details** when tiled. Use `Tab` and `Space` to check individual terminals. |
| Open the selected items | `Enter` or **Reopen**. Double-click a closed tab to reopen it. |
| Refresh from disk | `F5` or the refresh button |
| Go back | `Esc` backs out of compact details, clears marks, then returns to the previous Hub page or closes the Hub. |

With **Vim motions** enabled, `j` and `k` also move down and up when the results
list has focus. `Ctrl+Shift+T` creates a new tab by default. If you prefer browser
keys, swap the commands in `keybindings.jsonc`:

```jsonc
[
  { "keys": "ctrl+shift+t", "command": "tab.reopenClosed" },
  { "keys": "ctrl+shift+z", "command": "tab.new" },
  { "keys": "<leader> shift+z", "command": "session.history" }
]
```

[Check the effective mapping](GUIDE.md#4-keys-and-the-command-palette) with `Ctrl+Shift+/`.

## What survives

* **Reopen last** walks the current workspace's closures in reverse order. The
  most recent 20 eligible terminal closures survive restart in `session.json`.
  They remember position, label, group, profile, directory and available resume
  information. Reopening removes that closure from the local list. A separate
  in-memory list holds up to 20 eligible app panels; OverShell rejoins them to
  surviving panes when possible. A page's navigation stack or unsent form data
  is not a recoverable session.
* **Windows** are reusable session snapshots. Each persistent workspace keeps
  up to ten distinct archives under `sessions\`. Repeated identical clean closes
  can share an entry. A restart after a crash archives the interrupted snapshot
  before writing new state. Ending a background workspace through a host with
  History support also captures its final eligible terminals.
* **Scope.** A shared workspace can read earlier windows and the final closed-tab
  lists from other ended shared workspaces in the same host pool. Opening those
  entries copies them here. It does not modify their source. Isolated and temporary
  windows see only their own history. Default scratch tabs are excluded. Use
  **Keep this tab** to make a scratch tab persistent.
* **Autosaves** keep periodic snapshots when the layout or tabs change. The default
  interval is ten minutes. [Retention and settings](GUIDE.md#cold-restore-and-history).

If a profile disappeared, OverShell can fall back to the default profile; a
missing directory falls back to its start folder. A profile requiring elevation
is skipped rather than silently resumed in another shell.
`session.resumeAgents` and `session.resumeWithoutId` control agent recovery. In a
batch, at most one tab per harness can use its most-recent-conversation fallback.
For the original running process, shell variables and jobs, choose **Background →
Reconnect**. For notes, collections and optional transcripts, use [Saved for
later](GUIDE.md#saved-for-later).

## When a program asks to reopen

During a **cold start**, a cooperating program in a restorable terminal can
offer a single-use proposal (OSC 7577). **Start fresh** opens the usual
profile. **Run once** starts the executable shown, in the displayed folder,
with the listed arguments. Either choice consumes the proposal. No proposal
is replayed by **Ctrl+Shift+Z** or by reopening a History entry. Closing the
tab deliberately discards it. See [program resume settings and exceptions](GUIDE.md#cold-restore-and-history).

![Review of the executable and argument list with Start fresh selected](images/program-review.png)
