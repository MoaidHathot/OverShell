# OverShell 0.12.2 — Agent activity across live upgrades

The agent in tab 3 is working. Tab 2 needs an answer, and tab 4 has an unread result.

![Idle, waiting, working and finished agents in the tab strip](images/agent-indicators.png)

## Read activity at a glance

- An **open arc** stays around the dot throughout a turn. A **closed ring** means
  the agent needs you. Both marks work with animations off, in a narrow window,
  and in the vertical list, rail and Herd sidebar.
- The subtitle puts `working` or `needs you` before a long project or branch name.
  The working colour adapts to the selected terminal's background.
- Switching styles or resizing after a settings reload no longer tries to reopen
  a closed notification. Translucent active tabs blend into their terminal again.

## Keep status bars in sync

During a live upgrade, the old UI could clear a status bar's signals after the
new UI had already published them. OverShell now waits for the previous UI to
exit before starting its replacement [command extensions](EXTENSIONS.md#launch-and-lifecycle).
Publishers such as TajAgents receive the current state immediately, even if no
agent has sent a new report.

## Upgrade a running workspace

Leave Main open and run this in PowerShell:

```powershell
dotnet dnx OverShell@0.12.2 -- --upgrade --instance main
```

The original session host keeps the terminals and agents running. Yellow arrows
beside the logo mean the UI and host versions differ. Hover the logo to see
both versions and the agent counts, or run `dotnet dnx OverShell@0.12.2 -- --instances`.
See [live upgrades](GUIDE.md#live-instances-and-upgrades) and the [illustrated tour](GALLERY.md).
