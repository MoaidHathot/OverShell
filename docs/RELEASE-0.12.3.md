# OverShell 0.12.3 — Working indicators and screen recovery

## See which agents are working

The open arc on tab 3 now rotates clockwise once every 2.4 seconds. Only the
arc moves. Tab 2's closed ring stays still until you answer the agent. Tab 4's
green dot marks an unread result.

![Four tabs showing an idle session, a waiting agent, ongoing work and an unread result](images/agent-indicators.png)

[Watch the animation recorded in OverShell](images/agent-indicators.gif).

The same indicator appears in the tab strip, list, rail, Herd and context bar.
Motion pauses off-screen and in minimized windows. With Windows animations off
or high contrast on, the open arc stays visible and still.

## Recover a full screen after a live upgrade

Full-screen applications such as OpenCode can update just a few rows for hours.
If the initial screen has fallen out of history, replaying those updates alone
can leave gaps. After reconnecting, OverShell briefly changes the terminal
height by one row to ask the application for a fresh frame. This works for
background tabs and with existing 0.11.0 and 0.12.2 session hosts.

To repeat the request, select the tab, press `Ctrl+Shift+P` and choose
**Terminal: Redraw screen** (`terminal.redraw`). It sends no keystrokes.
New session hosts also preserve split colour and cursor sequences at the
history boundary, so their parameters don't appear as stray text.

## Upgrade Main

Leave the workspace open and run:

```powershell
dotnet dnx OverShell@0.12.3 -- --upgrade --instance main
```

The original host keeps your shells and agents running. Hover the OverShell
logo to see the UI and host versions. [Live upgrade guide](GUIDE.md#live-instances-and-upgrades).
