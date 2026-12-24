# OverShell 0.13.1 — Windows Terminal servicing update

OverShell ships two terminal components. You can update the renderer immediately
and leave the process host running until you finish your work.

| Component | Version | What it does |
|---|---|---|
| [OverShell.Terminal.Wpf](https://www.nuget.org/packages/OverShell.Terminal.Wpf/1.26.261221.1) | `1.26.261221.1` | Windows Terminal's VT parser, text buffer and renderer, loaded by the UI. |
| [Microsoft.Windows.Console.ConPTY](https://github.com/microsoft/terminal/releases/tag/v1.25.3551.0) | `1.25.261221001` | Microsoft's pseudoconsole and OpenConsole binaries, used by the session host. |

The control follows [Windows Terminal Preview v1.26.3552.0](https://github.com/microsoft/terminal/releases/tag/v1.26.3552.0),
[23 upstream commits](https://github.com/microsoft/terminal/compare/v1.26.3133.0...v1.26.3552.0) past the previous base.
It includes December fixes for Sixel images, VT handling, international keyboard
input and text-buffer performance. The fork retains the checked Sixel palette
lookup, translucent backgrounds, read-only composition mirrors and styled snapshots.
The x64 control uses MSVC 14.51, and ConPTY comes from Microsoft's corrective
release for [processors without AVX](https://github.com/microsoft/terminal/issues/21082).
Both components are bundled. Updating the Windows Terminal app separately is unnecessary.

The browser, Markdown, YAML and SQLite providers also have updated dependencies.
OverShell continues to run on .NET 10. Lua placement still has a 40 ms UI deadline;
the test suite now checks timeouts independently of policy behavior.

## Upgrade the UI and renderer

Run from a separate PowerShell window. Main stays open and the session host keeps
your terminal processes, variables, jobs and agent conversations.

```powershell
dotnet dnx OverShell@0.13.1 -- --upgrade --instance main
dotnet dnx OverShell@0.13.1 -- --instances
```

Use `--upgrade-all` for all attached windows or `--attach NAME` for a hidden workspace.

## Upgrade the host and ConPTY

**A confirmed host restart ends the processes in the selected pool**, including
background workspaces. Finish jobs, save edits and clear pending messages first.
From PowerShell outside that pool, run the read-only check:

```powershell
dotnet dnx OverShell@0.13.1 -- --upgrade-host --preview
```

When ready, run `dotnet dnx OverShell@0.13.1 -- --upgrade-host` and review the
workspaces before confirming. The coordinator saves recovery copies in History,
opens new processes and verifies eligible conversations by ID. Running jobs,
shell variables, unsent input and scrollback do not survive the restart. Check
both versions with `--instances` after the dialog reports success.

A compatible 0.12.4 or 0.12.5 host requires manual review. On a 0.13.0 or newer
host, `--when-idle` can schedule the restart if activity reporting is available.
[Host restart and recovery guide](https://github.com/MoaidHathot/OverShell/blob/v0.13.1/docs/GUIDE.md#restart-the-host-and-restore-workspaces).

## Install

For Windows x64 (build 19041 or later), install the [.NET tool](https://www.nuget.org/packages/OverShell/0.13.1)
with `dotnet tool install -g OverShell --version 0.13.1` or update an existing
installation with `dotnet tool update -g OverShell --version 0.13.1`.
The `-win-x64.zip` requires the .NET 10 Desktop Runtime. The `-win-x64-selfcontained.zip`
includes it. Verify the downloads against `SHA256SUMS.txt`.

[Full changelog](https://github.com/MoaidHathot/OverShell/compare/v0.13.0...v0.13.1)
