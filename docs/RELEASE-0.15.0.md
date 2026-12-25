# OverShell 0.15.0 · A terminal your AI knows how to use.

Start with a familiar PowerShell tab. Open a live preview, a test report or a
panel you built in Lua. **Connect your AI** gives a coding agent access to the
same tools through MCP.

[![From a PowerShell prompt to a checkout, a decision, tests and a Lua receipt](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.15.0/docs/images/brewday/tour.gif)](https://moaidhathot.github.io/OverShell/#tour)

## Connect your AI

Press **Ctrl+Shift+P**, choose **Connect your AI**, then select **OpenCode**,
**Claude Code**, **GitHub Copilot CLI** or **Codex CLI**. Review the paths and
use **Set up** to run the client's registration command or **Copy command** to
run it yourself. Setup applies across projects. Use a trusted client: the tools
can read terminal output, send commands and answer prompts.

Check the client's MCP status and ask **“Which OverShell modes can I use?”**
The [connection guide](https://moaidhathot.github.io/OverShell/mcp/) covers
manual registration, changing paths and removal. The optional activity hooks
are separate.

## Try it from a terminal tab

Run `overshell --demo` with Node.js 22+ and WebView2. The [42-second tour](https://moaidhathot.github.io/OverShell/#tour)
shows the command, the separate checkout workspace and a shipping change from
start to finish. Brewday uses a scripted MCP client and needs no model account.

The refined Orbit mark puts a clearer O over the white shell prompt. It also
appears on [OverShell.Terminal.Wpf 1.26.261221.3](https://www.nuget.org/packages/OverShell.Terminal.Wpf/1.26.261221.3).

## Install or upgrade

Windows 10 build 19041 or later, x64. Extract the self-contained ZIP, or use the
smaller ZIP with the .NET 10 Desktop Runtime. Check downloads against `SHA256SUMS.txt`.
For a .NET tool installation, run `dotnet tool install -g OverShell --version 0.15.0`
or `dotnet tool update -g OverShell --version 0.15.0`.

To replace the Main window while keeping a compatible live session host and
its processes, run from a separate PowerShell window:

```powershell
dotnet dnx OverShell@0.15.0 -- --upgrade --instance main
dotnet dnx OverShell@0.15.0 -- --instances
```

The [separate host restart](https://moaidhathot.github.io/OverShell/multiplex/)
ends running processes across its pool, including background workspaces.
