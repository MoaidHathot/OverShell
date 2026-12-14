# OverShell 0.7.6

Your tabs come back after a restart Windows forces, and OverShell now keeps autosaves of
your session, so you can go back to an earlier state.

## Tabs survive a forced restart

When Windows restarts for an update or signs you out, it ends every shell first, often
before it asks OverShell to close. OverShell 0.7.5 then saved a session with no tabs, and
the next start restored nothing. Now a tab whose program Windows ended is saved as it was
just before: its directory, label, agent and session ID. The next start brings it back and
resumes the agent. A shell you end yourself with `exit` still doesn't come back.

## Autosaves

While the window runs, OverShell keeps a copy of the session every ten minutes if your tabs
changed. It keeps every copy from the last hour, one an hour for a day, and one a day for a
week.

| Action | Result |
|---|---|
| **Session autosaves** (command palette, taskbar jump list, or `overshell://autosaves`) | Lists the copies, newest first, with each copy's tabs in a preview |
| `Enter` | Opens all of that copy's tabs next to yours and resumes their agents |
| `Shift+Enter` | Lets you choose: the tabs that aren't open now, all of them, or one tab |

Sessions in **Session history** have the same preview and `Shift+Enter`, and the last row of
the history opens the autosaves. If a start finds nothing to restore but an autosave of the
last session has tabs, the status bar says so.

To change the interval or how long autosaves are kept, use **Change a setting…** in the
command palette, or edit `settings.jsonc`. Set `autosaveMinutes` to `0` to turn autosaves off.

```jsonc
"session": { "autosaveMinutes": 10, "autosaveDays": 7 }
```

## Fixes

- `OverShell settings path` reported every folder as absent. It also lists the session
  history and autosave folders now.

## Upgrade

Close the running OverShell window, then launch `dnx OverShell@0.7.6`. To check the
resolved version without opening a window, run `dnx OverShell@0.7.6 -- version`.
For a global tool installation, run `dotnet tool update -g OverShell --version 0.7.6`.
