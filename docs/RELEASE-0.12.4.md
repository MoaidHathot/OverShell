# OverShell 0.12.4 — Progress lines across live upgrades

The thin progress line now follows a running terminal through UI upgrades,
reconnects and moves between windows. You don't need to start another task.

![A moving progress segment under Test checkout and a 63 percent bar under Run tests](images/agent-progress.png)

The rotating arc shows which agents are working. The line underneath shows
progress reported by the program: a moving segment when the amount is unknown,
or a filled bar when it reports a percentage. A clear removes the line without
changing the agent's working state.

OverShell restores the latest progress display without replaying old bells,
notifications or prompt events. A 0.12.4 session host remembers it even after
the original signal leaves history. With an older host such as 0.11.0, the
new UI recovers the last retained signal. If it has already expired, the next
live progress update will bring the line back.

## Upgrade Main

Leave Main open and run:

```powershell
dotnet dnx OverShell@0.12.4 -- --upgrade --instance main
```

The original session host keeps your terminals and agents running. Hover the
workspace logo to see both versions. [Live upgrade guide](GUIDE.md#live-instances-and-upgrades).
