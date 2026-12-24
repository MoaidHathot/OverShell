# OverShell

**Start with a shell. Build a workspace.** OverShell is a programmable, AI-native
terminal and local multiplexer for Windows. Put a live browser beside your shell,
give a test report its own tab, or create a native panel in Lua.

![OverShell showing a live checkout alongside the command that tested it](https://raw.githubusercontent.com/MoaidHathot/OverShell/main/docs/images/brewday/04-review.png)

[First session](https://moaidhathot.github.io/OverShell/start/) · [Watch the demo](https://moaidhathot.github.io/OverShell/#tour) · [Source](https://github.com/MoaidHathot/OverShell)

## Get started

Windows x64, build 19041 or newer. The tool uses the .NET 10 Desktop Runtime.
With the .NET 10 SDK, run `dotnet dnx OverShell` or install once:

```powershell
dotnet tool install --global OverShell
overshell
```

Prefer a standalone application? The [self-contained Windows ZIP](https://github.com/MoaidHathot/OverShell/releases/latest)
includes the runtime. Release binaries are signed.

## Things to try

- **Open your usual shell.** OverShell reads Windows Terminal profiles without editing them. Press **Ctrl+Shift+P** to find a command.
- **Try a checkout.** With Node.js 22+ and WebView2, run `overshell --demo`. The separate sample workspace uses a scripted MCP client, so you can explore it without an agent account.
- **Add a live panel.** Run `overshell settings example pulse` and search for **Workspace pulse**. [Lua and JSONC recipes](https://moaidhathot.github.io/OverShell/customize/)
- **Give a tool a window.** Use `overshell mcp` as a stdio server so an agent can show a preview, ask a question or start a review. [Runnable checkout example](https://github.com/MoaidHathot/OverShell/tree/main/examples/brewday)

[Guide](https://github.com/MoaidHathot/OverShell/blob/main/docs/GUIDE.md) · [Release notes](https://github.com/MoaidHathot/OverShell/releases) · [Report an issue](https://github.com/MoaidHathot/OverShell/issues/new/choose)
